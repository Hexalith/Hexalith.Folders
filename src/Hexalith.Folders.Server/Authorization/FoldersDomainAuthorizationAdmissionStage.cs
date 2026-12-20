using System.Text.Json;

using Hexalith.EventStore.Client.Handlers;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.DomainService;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Server.Authentication;

using Microsoft.AspNetCore.Http;

namespace Hexalith.Folders.Server.Authorization;

/// <summary>
/// EventStore pre-commit admission stage enforcing human authority receipt verification,
/// process envelope validation, command mapping, disjoint actor admission, actor-sequence
/// scoping, 6-layer authorization, and scoped authorization-evidence handoff before
/// <see cref="DomainServiceRequestRouter"/> dispatches to the domain processor.
/// </summary>
public sealed class FoldersDomainAuthorizationAdmissionStage(
    LayeredFolderAuthorizationService authorizer,
    ITenantContextAccessor tenantContext,
    IEventStoreClaimTransformEvidenceAccessor claimTransformEvidenceAccessor,
    IFolderCommandActionTokenMapper actionTokenMapper,
    ILayeredFolderAuthorizationResultAccessor authorizationResultAccessor,
    FoldersDomainAdmissionScope admissionScope,
    HumanAuthorityReceiptVerifier? humanReceiptVerifier = null) : IDomainServiceAdmissionStage
{
    /// <summary>Gets the stable metadata-only stage name recorded by EventStore admission telemetry.</summary>
    public const string StageName = "folders.authorization";

    private const string OrganizationBaselineScope = FolderStreamName.ReservedOrganizationPermissionScope;

    /// <inheritdoc/>
    public string Name => StageName;

    /// <inheritdoc/>
    public async Task<DomainServiceAdmissionResult> EvaluateAsync(
        DomainServiceAdmissionContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        DomainServiceRequest request = context.Request;

        if (humanReceiptVerifier is not null)
        {
            if (!humanReceiptVerifier.TryEnter(request, out IDisposable? humanAuthorityScope))
            {
                throw new FoldersDomainAdmissionDeniedException(
                    new AuthorizationDenialTransportResult(Results.Problem(
                        statusCode: StatusCodes.Status401Unauthorized,
                        extensions: new Dictionary<string, object?>
                        {
                            ["category"] = "authentication_failure",
                            ["code"] = "authentication_failure",
                            ["retryable"] = false,
                            ["clientAction"] = "authenticate",
                            ["details"] = new Dictionary<string, object?>
                            {
                                ["visibility"] = "metadata_only",
                            },
                        })));
            }

            if (humanAuthorityScope is not null)
            {
                admissionScope.EnterHumanAuthorityScope(humanAuthorityScope);
            }
        }

        if (!TryValidateProcessEnvelope(request.Command, out string? taskId))
        {
            throw new FoldersDomainAdmissionDeniedException(Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                extensions: new Dictionary<string, object?>
                {
                    ["category"] = "validation_error",
                    ["code"] = "validation_error",
                    ["retryable"] = false,
                    ["clientAction"] = "correct_request",
                    ["details"] = new Dictionary<string, object?>
                    {
                        ["visibility"] = "metadata_only",
                    },
                }));
        }

        FolderCommandActionMapping? mapping = actionTokenMapper.Map(request.Command);
        if (mapping is null)
        {
            throw new FoldersDomainAdmissionDeniedException(
                FolderAuthorizationDenialMapper.ToHttpResult(
                    BuildUnsupportedCommandDenial(request.Command), trustedEventStoreInvocation: true));
        }

        string? operationScope = ResolveOperationScope(mapping.ScopeKind, request.Command);
        if (mapping.ScopeKind == FolderCommandOperationScopeKind.FolderAggregate && operationScope is null)
        {
            throw new FoldersDomainAdmissionDeniedException(
                FolderAuthorizationDenialMapper.ToHttpResult(
                    BuildMalformedScopeDenial(request.Command), trustedEventStoreInvocation: true));
        }

        if (!IsAdmittedActor(request.Command))
        {
            throw new FoldersDomainAdmissionDeniedException(
                FolderAuthorizationDenialMapper.ToHttpResult(
                    BuildMalformedScopeDenial(request.Command), trustedEventStoreInvocation: true));
        }

        EventStoreClaimTransformEvidence claimTransform = claimTransformEvidenceAccessor.GetEvidence(mapping.ActionToken);

        LayeredFolderAuthorizationContext authorizationContext = new(
            AuthoritativeTenantId: tenantContext.AuthoritativeTenantId,
            PrincipalId: tenantContext.PrincipalId ?? string.Empty,
            ActorSafeIdentifier: tenantContext.PrincipalId,
            ActionToken: mapping.ActionToken,
            OperationPolicy: LayeredFolderOperationPolicy.Mutation(),
            ClaimTransformEvidence: claimTransform,
            OperationScope: operationScope,
            CorrelationId: request.Command.CorrelationId,
            TaskId: taskId,
            ClientControlledTenantValues: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["eventstore_envelope_tenant"] = request.Command.TenantId,
            },
            ClientControlledPrincipalValues: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["eventstore_envelope_user"] = request.Command.UserId,
            });

        bool initializingAcl = string.Equals(request.Command.CommandType,
            FoldersServerModule.InitializeOrganizationAclBaselineCommandType, StringComparison.Ordinal);
        if (initializingAcl
            && !string.Equals(request.Command.AggregateId, tenantContext.AuthoritativeTenantId, StringComparison.Ordinal))
        {
            throw new FoldersDomainAdmissionDeniedException(
                SafeAclBootstrapDenial(StatusCodes.Status403Forbidden, "permission_denied"));
        }

        bool mutatingAcl = string.Equals(request.Command.CommandType,
            FoldersServerModule.GrantOrganizationAclPrincipalCommandType, StringComparison.Ordinal)
            || string.Equals(request.Command.CommandType,
                FoldersServerModule.RevokeOrganizationAclPrincipalCommandType, StringComparison.Ordinal);
        // Pre-admission has no actor snapshot. Leave the authoritative head reader in
        // place instead of interpreting an absent snapshot as a sequence-zero actor.
        if (!admissionScope.IsPreAdmission && mutatingAcl)
        {
            DomainServiceCurrentState? actorState;
            try
            {
                actorState = DomainStateReplay.SnapshotAware(request.CurrentState);
            }
            catch (JsonException)
            {
                throw new FoldersDomainAdmissionDeniedException(
                    SafeAclBootstrapDenial(StatusCodes.Status503ServiceUnavailable, "authorization_unavailable"));
            }

            if (actorState is not null && actorState.CurrentSequence < 0)
            {
                throw new FoldersDomainAdmissionDeniedException(
                    SafeAclBootstrapDenial(StatusCodes.Status503ServiceUnavailable, "authorization_unavailable"));
            }

            admissionScope.EnterActorSequenceScope(OrganizationActorSequenceScope.Enter(
                request.Command.TenantId,
                request.Command.AggregateId,
                actorState?.CurrentSequence ?? 0));
        }
        else if (!admissionScope.IsPreAdmission && mapping.ScopeKind == FolderCommandOperationScopeKind.FolderAggregate)
        {
            DomainServiceCurrentState? actorState;
            try
            {
                actorState = DomainStateReplay.SnapshotAware(request.CurrentState);
            }
            catch (JsonException)
            {
                throw new FoldersDomainAdmissionDeniedException(
                    SafeAclBootstrapDenial(StatusCodes.Status503ServiceUnavailable, "authorization_unavailable"));
            }

            if (actorState is not null && actorState.CurrentSequence < 0)
            {
                throw new FoldersDomainAdmissionDeniedException(
                    SafeAclBootstrapDenial(StatusCodes.Status503ServiceUnavailable, "authorization_unavailable"));
            }

            admissionScope.EnterActorSequenceScope(FolderActorSequenceScope.Enter(
                request.Command.TenantId,
                request.Command.AggregateId,
                actorState?.CurrentSequence ?? 0));
        }

        LayeredFolderAuthorizationResult authorization = initializingAcl
            ? await authorizer.ReauthorizeOrganizationAclMutationAsync(authorizationContext, initializing: true, cancellationToken).ConfigureAwait(false)
            : await authorizer.AuthorizeAsync(authorizationContext, cancellationToken).ConfigureAwait(false);

        if (!authorization.IsAllowed)
        {
            throw new FoldersDomainAdmissionDeniedException(
                FolderAuthorizationDenialMapper.ToHttpResult(authorization, trustedEventStoreInvocation: true));
        }

        if (!string.Equals(request.Command.Domain, FoldersServerModule.DomainName, StringComparison.Ordinal))
        {
            return DomainServiceAdmissionResult.Rejected(
                [FolderDomainProcessor.CreateRejectionEvent(request.Command, FolderResultCode.UnsupportedCommandType, null)]);
        }

        if (admissionScope.IsPreAdmission) return DomainServiceAdmissionResult.Accepted();

        admissionScope.BeginAuthorizationResultScope(authorizationResultAccessor, authorization);
        if (!initializingAcl
            && PreauthorizedRequestContext.Current is null
            && authorization.IsAllowed
            && authorization.AllowedContext is not null)
        {
            admissionScope.EnterInitialAuthorizationScope(
                ProcessInitialAuthorizationScope.Enter(authorizationContext, authorization));
        }

        return DomainServiceAdmissionResult.Accepted();
    }

    /// <summary>Admits commands only to their disjoint EventStore actor namespace before state lookup.</summary>
    /// <param name="command">The command envelope to evaluate.</param>
    /// <returns><c>true</c> if the target actor identifier belongs to the command's admitted namespace; otherwise <c>false</c>.</returns>
    internal static bool IsAdmittedActor(CommandEnvelope command)
        => command.CommandType switch
        {
            FoldersServerModule.ConfigureProviderBindingCommandType => ProviderBindingActorId.IsReserved(command.AggregateId)
                && !string.Equals(command.AggregateId, command.TenantId, StringComparison.Ordinal),
            FoldersServerModule.InitializeOrganizationAclBaselineCommandType
                or FoldersServerModule.GrantOrganizationAclPrincipalCommandType
                or FoldersServerModule.RevokeOrganizationAclPrincipalCommandType =>
                    string.Equals(command.AggregateId, command.TenantId, StringComparison.Ordinal)
                    && !ProviderBindingActorId.IsReserved(command.TenantId)
                    && !string.Equals(command.TenantId, OrganizationBaselineScope, StringComparison.Ordinal),
            _ => FolderStreamName.TryCreate(command.TenantId, command.AggregateId, out _, out _),
        };

    private static IResult SafeAclBootstrapDenial(int status, string code)
        => new AuthorizationDenialTransportResult(Results.Problem(statusCode: status, extensions: new Dictionary<string, object?>
        {
            ["category"] = status == StatusCodes.Status503ServiceUnavailable ? "authorization_unavailable" : "authorization_denied",
            ["code"] = code,
            ["retryable"] = status == StatusCodes.Status503ServiceUnavailable,
            ["clientAction"] = status == StatusCodes.Status503ServiceUnavailable ? "retry" : "request_access",
            ["details"] = new Dictionary<string, object?> { ["visibility"] = "metadata_only" },
        }));

    private static string? ResolveOperationScope(FolderCommandOperationScopeKind kind, CommandEnvelope command)
        => kind switch
        {
            FolderCommandOperationScopeKind.OrganizationBaseline => OrganizationBaselineScope,
            FolderCommandOperationScopeKind.FolderAggregate => ValidateFolderAggregateId(command.AggregateId),
            _ => null,
        };

    private static string? ValidateFolderAggregateId(string? aggregateId)
        => FolderCanonicalSegmentIdentifier.IsValid(aggregateId) ? aggregateId : null;

    private static bool TryValidateProcessEnvelope(CommandEnvelope command, out string? taskId)
    {
        taskId = null;
        if (!FolderCanonicalSegmentIdentifier.IsProcessEvidence(command.MessageId)
            || !FolderCanonicalSegmentIdentifier.IsProcessEvidence(command.CorrelationId)
            || !FolderCanonicalSegmentIdentifier.IsProcessEvidence(command.TenantId)
            || !FolderCanonicalSegmentIdentifier.IsProcessEvidence(command.Domain)
            || !FolderCanonicalSegmentIdentifier.IsProcessEvidence(command.AggregateId)
            || !FolderCanonicalSegmentIdentifier.IsProcessEvidence(command.UserId)
            || command.Extensions is null
            || !command.Extensions.TryGetValue("taskId", out string? extensionTaskId)
            || !FolderCanonicalSegmentIdentifier.IsProcessEvidence(extensionTaskId))
        {
            return false;
        }

        taskId = extensionTaskId;
        return true;
    }

    private static LayeredFolderAuthorizationResult BuildUnsupportedCommandDenial(CommandEnvelope command)
        => LayeredFolderAuthorizationResult.Denied(
            new LayeredFolderAuthorizationDecisionSnapshot(
                TerminalLayer: AuthorizationLayer.FolderAcl,
                OutcomeCode: LayeredAuthorizationOutcomeCodes.AuthorizationEvidenceMalformed,
                Retryable: false,
                FreshnessClass: "malformed",
                FreshnessWatermark: null,
                CorrelationId: command.CorrelationId,
                TaskId: TryReadCanonicalTaskId(command),
                ActorSafeIdentifier: "actor_present",
                OperationPolicyClass: "mutation",
                TimingBucket: "not_recorded",
                DecidedAt: DateTimeOffset.UtcNow),
            [AuthorizationLayer.JwtValidation, AuthorizationLayer.EventStoreClaimTransform, AuthorizationLayer.TenantAccessFreshness, AuthorizationLayer.FolderAcl]);

    private static LayeredFolderAuthorizationResult BuildMalformedScopeDenial(CommandEnvelope command)
        => LayeredFolderAuthorizationResult.Denied(
            new LayeredFolderAuthorizationDecisionSnapshot(
                TerminalLayer: AuthorizationLayer.FolderAcl,
                OutcomeCode: LayeredAuthorizationOutcomeCodes.AuthorizationEvidenceMalformed,
                Retryable: false,
                FreshnessClass: "malformed",
                FreshnessWatermark: null,
                CorrelationId: command.CorrelationId,
                TaskId: TryReadCanonicalTaskId(command),
                ActorSafeIdentifier: "actor_present",
                OperationPolicyClass: "mutation",
                TimingBucket: "not_recorded",
                DecidedAt: DateTimeOffset.UtcNow),
            [AuthorizationLayer.JwtValidation, AuthorizationLayer.EventStoreClaimTransform, AuthorizationLayer.TenantAccessFreshness, AuthorizationLayer.FolderAcl]);

    private static string? TryReadCanonicalTaskId(CommandEnvelope command)
        => command.Extensions is not null
        && command.Extensions.TryGetValue("taskId", out string? taskId)
        && FolderCanonicalSegmentIdentifier.IsValid(taskId)
            ? taskId
            : null;
}
