using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

using Hexalith.EventStore.Client.Handlers;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Observability;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Queries.FileContext;
using Hexalith.Folders.Queries.ProviderReadiness;
using Hexalith.Folders.Server.Authorization;
using Hexalith.Folders.Server.Confidentiality;
using Hexalith.Folders.Server.Provisioning;

namespace Hexalith.Folders.Server;

public sealed partial class FolderDomainProcessor(
    FolderArchiveTenantGate archiveGate,
    FolderCreationService folderCreationService,
    FolderAccessMutationService folderAccessMutationService,
    ConfigureProviderBindingService configureProviderBindingService,
    RepositoryBackedFolderCreationService repositoryBackedCreationService,
    RepositoryBindingService repositoryBindingService,
    BranchRefPolicyConfigurationService branchRefPolicyConfigurationService,
    WorkspacePreparationService workspacePreparationService,
    WorkspaceLockAcquisitionService workspaceLockAcquisitionService,
    WorkspaceLockReleaseService workspaceLockReleaseService,
    WorkspaceFileMutationService workspaceFileMutationService,
    WorkspaceCommitService workspaceCommitService,
    LayeredFolderAuthorizationService authorizationService,
    ILayeredFolderAuthorizationResultAccessor authorizationAccessor,
    IFolderArchiveAclEvidenceProvider archiveAclEvidenceProvider,
    IFolderArchivePolicyEvidenceProvider archivePolicyEvidenceProvider,
    IFolderTelemetryEmitter telemetryEmitter,
    IFolderRepository? actorFolderRepository = null,
    IOrganizationProviderBindingRepository? actorOrganizationRepository = null,
    IOrganizationAclRepository? actorOrganizationAclRepository = null,
    Microsoft.AspNetCore.Http.IHttpContextAccessor? httpContextAccessor = null,
    Content.WorkspaceContentBatch? contentBatch = null,
    Hexalith.EventStore.DomainService.Content.IAuthoritativeContentStore? authoritativeContent = null,
    OrganizationAclTenantGate? organizationAclGate = null,
    IRepositoryBindingIdempotencyAdmissionResolver? repositoryBindingAdmissionResolver = null,
    ConfidentialEventWriteBoundary? confidentialBoundary = null) : IDomainProcessor, IAsyncDomainProcessor, Hexalith.EventStore.DomainService.IDomainCommandPayloadInventory
{
    /// <inheritdoc/>
    public IReadOnlyList<Type> CommandPayloadTypes => CatalogPayloadTypes;

    /// <summary>Gets the exact payload sequence enforced by the existing command dispatch branches.</summary>
    internal static IReadOnlyList<Type> CatalogPayloadTypes { get; } =
    [
        typeof(CreateFolderPayload), typeof(ArchiveFolderPayload),
        typeof(FolderAccessMutationPayload), typeof(FolderAccessMutationPayload),
        typeof(OrganizationAclMutationPayload), typeof(OrganizationAclMutationPayload), typeof(OrganizationAclMutationPayload),
        typeof(ConfigureProviderBindingPayload), typeof(CreateRepositoryBackedFolderPayload), typeof(BindRepositoryPayload),
        typeof(BranchRefPolicyPayload), typeof(PrepareWorkspacePayload), typeof(LockWorkspacePayload),
        typeof(Content.WorkspaceNativeTaskCommand), typeof(ReleaseWorkspaceLockPayload), typeof(FileMutationPayload),
        typeof(Content.WorkspaceContentErasureRequest), typeof(CommitWorkspacePayload), typeof(FolderProvisioningRequest),
    ];

    private static readonly JsonSerializerOptions PayloadJsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private readonly FolderArchiveTenantGate _archiveGate = archiveGate ?? throw new ArgumentNullException(nameof(archiveGate));
    private readonly FolderCreationService _folderCreationService =
        folderCreationService ?? throw new ArgumentNullException(nameof(folderCreationService));
    private readonly FolderAccessMutationService _folderAccessMutationService =
        folderAccessMutationService ?? throw new ArgumentNullException(nameof(folderAccessMutationService));
    private readonly ConfigureProviderBindingService _configureProviderBindingService =
        configureProviderBindingService ?? throw new ArgumentNullException(nameof(configureProviderBindingService));
    private readonly RepositoryBackedFolderCreationService _repositoryBackedCreationService =
        repositoryBackedCreationService ?? throw new ArgumentNullException(nameof(repositoryBackedCreationService));
    private readonly RepositoryBindingService _repositoryBindingService =
        repositoryBindingService ?? throw new ArgumentNullException(nameof(repositoryBindingService));
    private readonly BranchRefPolicyConfigurationService _branchRefPolicyConfigurationService =
        branchRefPolicyConfigurationService ?? throw new ArgumentNullException(nameof(branchRefPolicyConfigurationService));
    private readonly WorkspacePreparationService _workspacePreparationService =
        workspacePreparationService ?? throw new ArgumentNullException(nameof(workspacePreparationService));
    private readonly WorkspaceLockAcquisitionService _workspaceLockAcquisitionService =
        workspaceLockAcquisitionService ?? throw new ArgumentNullException(nameof(workspaceLockAcquisitionService));
    private readonly WorkspaceLockReleaseService _workspaceLockReleaseService =
        workspaceLockReleaseService ?? throw new ArgumentNullException(nameof(workspaceLockReleaseService));
    private readonly WorkspaceFileMutationService _workspaceFileMutationService =
        workspaceFileMutationService ?? throw new ArgumentNullException(nameof(workspaceFileMutationService));
    private readonly WorkspaceCommitService _workspaceCommitService =
        workspaceCommitService ?? throw new ArgumentNullException(nameof(workspaceCommitService));
    private readonly LayeredFolderAuthorizationService _authorizationService =
        authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
    private readonly ILayeredFolderAuthorizationResultAccessor _authorizationAccessor =
        authorizationAccessor ?? throw new ArgumentNullException(nameof(authorizationAccessor));
    private readonly IFolderArchiveAclEvidenceProvider _archiveAclEvidenceProvider =
        archiveAclEvidenceProvider ?? throw new ArgumentNullException(nameof(archiveAclEvidenceProvider));
    private readonly IFolderArchivePolicyEvidenceProvider _archivePolicyEvidenceProvider =
        archivePolicyEvidenceProvider ?? throw new ArgumentNullException(nameof(archivePolicyEvidenceProvider));
    private readonly IFolderTelemetryEmitter _telemetryEmitter =
        telemetryEmitter ?? throw new ArgumentNullException(nameof(telemetryEmitter));
    private readonly IFolderRepository? _actorFolderRepository = actorFolderRepository;
    private readonly IOrganizationProviderBindingRepository? _actorOrganizationRepository = actorOrganizationRepository;
    private readonly IOrganizationAclRepository? _actorOrganizationAclRepository = actorOrganizationAclRepository;
    private readonly OrganizationAclTenantGate? _organizationAclGate = organizationAclGate
        ?? (actorOrganizationAclRepository is not null ? new OrganizationAclTenantGate(actorOrganizationAclRepository) : null);
    private readonly ConfidentialEventWriteBoundary? _confidentialBoundary = confidentialBoundary;

    public Task<DomainResult> ProcessAsync(CommandEnvelope command, object? currentState)
    {
        ArgumentNullException.ThrowIfNull(command);
        return ProcessWithObservationAsync(command, currentState, CancellationToken.None);
    }

    Task<DomainResult> IAsyncDomainProcessor.ProcessAsync(
        CommandEnvelope command,
        object? currentState,
        CancellationToken cancellationToken)
        => ProcessWithObservationAsync(command, currentState, cancellationToken);

    private async Task<DomainResult> ProcessWithObservationAsync(
        CommandEnvelope command,
        object? currentState,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Stopwatch stopwatch = Stopwatch.StartNew();
        StrongBox<bool> finalizationStarted = new(false);
        DomainResult result = await ProcessCoreAsync(command, currentState, finalizationStarted, cancellationToken).ConfigureAwait(false);
        string authoritativeTenantId = _authorizationAccessor.Current?.AllowedContext?.AuthoritativeTenantId ?? command.TenantId;
        string? workspaceFilePolicyProtectionMode = TryCaptureWorkspaceFilePolicyProtectionMode();
        if (_confidentialBoundary is not null && !result.IsRejection && result.Events.Count > 0)
        {
            ConfidentialEventWriteOutcome guardOutcome = _confidentialBoundary.GuardEmittedEvents(
                authoritativeTenantId,
                result.Events,
                workspaceFilePolicyProtectionMode);
            if (!guardOutcome.IsAllowed)
            {
                result = Rejection(command, FolderResultCode.PolicyEvidenceUnavailable, null);
            }
            else if (!_confidentialBoundary.RecordOperationalWindows(
                authoritativeTenantId,
                result.Events,
                workspaceFilePolicyProtectionMode))
            {
                result = Rejection(command, FolderResultCode.PolicyEvidenceUnavailable, null);
            }
        }

        if (finalizationStarted.Value)
        {
            FoldersDomainAdmissionScope.RecordCurrentFinalizedResult(result);
        }

        stopwatch.Stop();

        await EmitProcessObservationAsync(
            command,
            authoritativeTenantId,
            workspaceFilePolicyProtectionMode,
            result,
            stopwatch.Elapsed).ConfigureAwait(false);

        return result;
    }

    private async Task<DomainResult> ProcessCoreAsync(
        CommandEnvelope command,
        object? currentState,
        StrongBox<bool> finalizationStarted,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!string.Equals(command.Domain, FoldersServerModule.DomainName, StringComparison.Ordinal))
        {
            return Rejection(command, FolderResultCode.UnsupportedCommandType, null);
        }

        if (!IsValidProcessEnvelope(command))
        {
            return Rejection(command, FolderResultCode.ValidationFailed, null);
        }

        // The request handler has completed the A6b authorization gate before the actor
        // event sequence is inspected. Production repositories only read this supplied state;
        // the EventStore aggregate actor performs the transactional append after /process.
        if (string.Equals(command.CommandType, FoldersServerModule.ConfigureProviderBindingCommandType, StringComparison.Ordinal)
            || IsOrganizationAclCommand(command.CommandType))
        {
            if (((object?)_actorOrganizationAclRepository ?? _actorOrganizationRepository)
                is ActorFoldedOrganizationProviderBindingRepository organization)
            {
                organization.Begin(command.TenantId, command.AggregateId, currentState);
            }
        }
        else if (_actorFolderRepository is ActorFoldedFolderRepository folder)
        {
            folder.Begin(command.TenantId, command.AggregateId, currentState);
        }

        if (string.Equals(command.CommandType, FoldersServerModule.CreateFolderCommandType, StringComparison.Ordinal))
        {
            return await ProcessCreateFolderAsync(command, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(command.CommandType, FoldersServerModule.GrantFolderAccessCommandType, StringComparison.Ordinal))
        {
            return await ProcessFolderAccessAsync(command, FolderAccessOperationIntent.Grant, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(command.CommandType, FoldersServerModule.RevokeFolderAccessCommandType, StringComparison.Ordinal))
        {
            return await ProcessFolderAccessAsync(command, FolderAccessOperationIntent.Revoke, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(command.CommandType, FoldersServerModule.ConfigureProviderBindingCommandType, StringComparison.Ordinal))
        {
            return await ProcessConfigureProviderBindingAsync(command, cancellationToken).ConfigureAwait(false);
        }

        if (IsOrganizationAclCommand(command.CommandType))
        {
            return await ProcessOrganizationAclAsync(command, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(command.CommandType, FoldersServerModule.ArchiveFolderCommandType, StringComparison.Ordinal))
        {
            return await ProcessArchiveAsync(command, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(command.CommandType, FoldersServerModule.CreateRepositoryBackedFolderCommandType, StringComparison.Ordinal))
        {
            return await ProcessCreateRepositoryBackedFolderAsync(command, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(command.CommandType, FoldersServerModule.BindRepositoryCommandType, StringComparison.Ordinal))
        {
            return await ProcessBindRepositoryAsync(command, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(command.CommandType, FoldersServerModule.ConfigureBranchRefPolicyCommandType, StringComparison.Ordinal))
        {
            return await ProcessConfigureBranchRefPolicyAsync(command, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(command.CommandType, FoldersServerModule.PrepareWorkspaceCommandType, StringComparison.Ordinal))
        {
            return await ProcessPrepareWorkspaceAsync(command, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(command.CommandType, FoldersServerModule.LockWorkspaceCommandType, StringComparison.Ordinal))
        {
            return await ProcessLockWorkspaceAsync(command, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(command.CommandType, FoldersServerModule.ReleaseWorkspaceLockCommandType, StringComparison.Ordinal))
        {
            return await ProcessReleaseWorkspaceLockAsync(command, cancellationToken).ConfigureAwait(false);
        }

        if (command.CommandType == FoldersServerModule.NativeTaskCommandType)
            return await ProcessNativeTaskAsync(command, finalizationStarted, cancellationToken).ConfigureAwait(false);

        if (command.CommandType == FoldersServerModule.AuthorizeContentErasureCommandType)
            return ProcessContentErasure(command);

        if (string.Equals(command.CommandType, FoldersServerModule.MutateFilesCommandType, StringComparison.Ordinal))
        {
            if (httpContextAccessor?.HttpContext is { } context) context.Items["Folders:WorkspaceContentCommand"] = command.MessageId;
            return await ProcessMutateFilesAsync(command, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(command.CommandType, FoldersServerModule.CommitWorkspaceCommandType, StringComparison.Ordinal))
        {
            return await ProcessCommitWorkspaceAsync(command, finalizationStarted, cancellationToken).ConfigureAwait(false);
        }

        return Rejection(command, FolderResultCode.UnsupportedCommandType, null);
    }

    /// <summary>Reads the private workload command through the strict owner wire contract.</summary>
    internal static FolderProvisioningRequest? ReadProvisioningCommand(CommandEnvelope command)
        => JsonSerializer.Deserialize<FolderProvisioningRequest>(command.Payload, FolderProvisioningService.WireJson);

    private static bool IsOrganizationAclCommand(string commandType)
        => commandType is FoldersServerModule.InitializeOrganizationAclBaselineCommandType
            or FoldersServerModule.GrantOrganizationAclPrincipalCommandType
            or FoldersServerModule.RevokeOrganizationAclPrincipalCommandType;

    private async Task<DomainResult> ProcessOrganizationAclAsync(
        CommandEnvelope envelope,
        CancellationToken cancellationToken)
    {
        if (_organizationAclGate is null)
        {
            return Rejection(envelope, FolderResultCode.UnavailableProjection, null);
        }

        LayeredFolderAuthorizationAllowedContext? allowed = _authorizationAccessor.Current?.AllowedContext;
        if (allowed is null
            || !string.Equals(allowed.AuthoritativeTenantId, envelope.TenantId, StringComparison.Ordinal)
            || !string.Equals(envelope.AggregateId, envelope.TenantId, StringComparison.Ordinal))
        {
            return Rejection(envelope, FolderResultCode.TenantMismatch, null);
        }

        OrganizationAclMutationPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<OrganizationAclMutationPayload>(envelope.Payload, PayloadJsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return Rejection(envelope, FolderResultCode.MalformedJsonPayload, null);
        }

        if (payload is null || payload.Operations is null || payload.Operations.Count == 0)
        {
            return Rejection(envelope, FolderResultCode.ValidationFailed, null);
        }

        bool initializing = envelope.CommandType == FoldersServerModule.InitializeOrganizationAclBaselineCommandType;
        if (!initializing && payload.Operations.Count != 1)
        {
            return Rejection(envelope, FolderResultCode.ValidationFailed, null);
        }

        List<OrganizationAclOperation> operations = [];
        foreach (OrganizationAclOperationPayload operation in payload.Operations)
        {
            if (operation is null
                || !OrganizationAclPrincipalKindParser.TryParse(operation.PrincipalKind, out OrganizationAclPrincipalKind kind)
                || string.IsNullOrWhiteSpace(operation.PrincipalId)
                || string.IsNullOrWhiteSpace(operation.Action))
            {
                return Rejection(envelope, FolderResultCode.ValidationFailed, null);
            }

            OrganizationAclOperationIntent intent = envelope.CommandType
                == FoldersServerModule.RevokeOrganizationAclPrincipalCommandType
                    ? OrganizationAclOperationIntent.Revoke : OrganizationAclOperationIntent.Grant;
            operations.Add(new OrganizationAclOperation(intent, kind, operation.PrincipalId, operation.Action));
        }

        string taskId = ReadRequiredTaskId(envelope);
        IOrganizationAclCommand command = initializing
            ? new InitializeOrganizationAclBaseline(allowed.AuthoritativeTenantId, envelope.AggregateId,
                operations, envelope.CorrelationId, taskId, envelope.MessageId, envelope.TenantId)
            : envelope.CommandType == FoldersServerModule.GrantOrganizationAclPrincipalCommandType
                ? new GrantOrganizationAclPrincipal(allowed.AuthoritativeTenantId, envelope.AggregateId,
                    operations[0].PrincipalKind, operations[0].PrincipalId, operations[0].Action,
                    envelope.CorrelationId, taskId, envelope.MessageId, envelope.TenantId)
                : new RevokeOrganizationAclPrincipal(allowed.AuthoritativeTenantId, envelope.AggregateId,
                    operations[0].PrincipalKind, operations[0].PrincipalId, operations[0].Action,
                    envelope.CorrelationId, taskId, envelope.MessageId, envelope.TenantId);

        TenantAccessAuthorizationResult tenantAccess = BuildTenantAccess(allowed);
        bool uninitializedBaselineDenied = false;
        OrganizationAclResult result = await _organizationAclGate.HandleAsync(
            command,
            tenantAccess,
            beforeHandle: (state, authoritativeCommand) =>
            {
                if (initializing && state.IsInitialized
                    && !state.IdempotencyFingerprints.ContainsKey(authoritativeCommand.IdempotencyKey))
                {
                    return OrganizationAclResult.Rejected(authoritativeCommand, OrganizationAclResultCode.DuplicateEntry);
                }

                if (!initializing && !state.IsInitialized)
                {
                    uninitializedBaselineDenied = true;
                    return OrganizationAclResult.Rejected(authoritativeCommand, OrganizationAclResultCode.TenantAccessDenied);
                }

                return null;
            },
            beforeAppendAsync: async (_, _, ct) =>
            {
                LayeredFolderAuthorizationResult finalAuthorization = await _authorizationService
                    .ReauthorizeOrganizationAclMutationAsync(new LayeredFolderAuthorizationContext(
                        allowed.AuthoritativeTenantId, allowed.PrincipalId, allowed.ActorSafeIdentifier,
                        "manage_organization_acl", LayeredFolderOperationPolicy.Mutation(),
                        EventStoreClaimTransformEvidence.Allowed(allowed.AuthoritativeTenantId,
                            allowed.PrincipalId, ["manage_organization_acl"]),
                        FolderStreamName.ReservedOrganizationPermissionScope, envelope.CorrelationId, taskId, null, null), initializing, ct)
                    .ConfigureAwait(false);
                if (!finalAuthorization.IsAllowed)
                {
                    throw new OrganizationAclAuthorizationDeniedException(finalAuthorization);
                }

                return null;
            },
            cancellationToken).ConfigureAwait(false);

        if (uninitializedBaselineDenied)
        {
            return Rejection(envelope, FolderResultCode.FolderAclDenied, null);
        }

        if (result.Code is OrganizationAclResultCode.AlreadyApplied)
        {
            return new PayloadDomainResult(JsonSerializer.Serialize(new FolderProcessResultPayload(
                "accepted", true, envelope.CorrelationId, taskId, envelope.MessageId), PayloadJsonOptions), []);
        }

        if (result.Code != OrganizationAclResultCode.Accepted)
        {
            return RejectOrganizationAcl(envelope, result.Code);
        }

        return new PayloadDomainResult(JsonSerializer.Serialize(new FolderProcessResultPayload(
            "accepted", false, envelope.CorrelationId, taskId, envelope.MessageId), PayloadJsonOptions),
            [.. result.Events.Cast<IEventPayload>()]);
    }

    /// <summary>
    /// OpenTelemetry span tag recorded when <see cref="MapOrganizationAclResultCode"/> encounters an
    /// unrecognized <see cref="OrganizationAclResultCode"/> value.
    /// </summary>
    internal const string UnknownOrganizationAclResultCodeTag = "hexalith.folders.organization_acl.unknown_result_code";

    /// <summary>
    /// Creates a domain rejection result for an organization ACL failure code, preserving the mapped
    /// <see cref="FolderResultCode"/> on <see cref="FolderCommandRejected"/> and the active trace span.
    /// </summary>
    /// <param name="envelope">The command envelope being rejected.</param>
    /// <param name="code">The organization ACL result code.</param>
    /// <returns>A rejection <see cref="DomainResult"/> carrying the mapped <see cref="FolderCommandRejected"/> event.</returns>
    internal static DomainResult RejectOrganizationAcl(CommandEnvelope envelope, OrganizationAclResultCode code)
        => Rejection(envelope, MapOrganizationAclResultCode(code), null);

    /// <summary>
    /// Maps an <see cref="OrganizationAclResultCode"/> failure to its distinct <see cref="FolderResultCode"/>
    /// counterpart without collapsing <see cref="OrganizationAclResultCode.ReplayConflict"/>,
    /// <see cref="OrganizationAclResultCode.DisabledTenant"/>, <see cref="OrganizationAclResultCode.UnknownTenant"/>,
    /// <see cref="OrganizationAclResultCode.InvalidTenant"/>, or <see cref="OrganizationAclResultCode.ReservedTenant"/>.
    /// </summary>
    /// <param name="code">The organization ACL result code to map.</param>
    /// <returns>The corresponding <see cref="FolderResultCode"/>.</returns>
    internal static FolderResultCode MapOrganizationAclResultCode(OrganizationAclResultCode code)
        => code switch
        {
            OrganizationAclResultCode.IdempotencyConflict => FolderResultCode.IdempotencyConflict,
            OrganizationAclResultCode.ReplayConflict => FolderResultCode.ReplayConflict,
            OrganizationAclResultCode.MissingEntry => FolderResultCode.MissingEntry,
            OrganizationAclResultCode.DuplicateEntry => FolderResultCode.DuplicateEntry,
            OrganizationAclResultCode.UnsupportedAction => FolderResultCode.UnsupportedAction,
            OrganizationAclResultCode.InvalidPrincipal => FolderResultCode.InvalidPrincipal,
            OrganizationAclResultCode.InvalidOrganization => FolderResultCode.ValidationFailed,
            OrganizationAclResultCode.InvalidTenant => FolderResultCode.InvalidTenant,
            OrganizationAclResultCode.ReservedTenant => FolderResultCode.ReservedTenant,
            OrganizationAclResultCode.StaleProjection => FolderResultCode.StaleProjection,
            OrganizationAclResultCode.UnavailableProjection => FolderResultCode.UnavailableProjection,
            OrganizationAclResultCode.TenantAccessDenied => FolderResultCode.TenantAccessDenied,
            OrganizationAclResultCode.DisabledTenant => FolderResultCode.DisabledTenant,
            OrganizationAclResultCode.UnknownTenant => FolderResultCode.UnknownTenant,
            OrganizationAclResultCode.TenantMismatch => FolderResultCode.TenantMismatch,
            OrganizationAclResultCode.MissingAuthoritativeTenant => FolderResultCode.MissingAuthoritativeTenant,
            OrganizationAclResultCode.MalformedEvidence => FolderResultCode.MalformedEvidence,
            _ => MapUnknownOrganizationAclResultCode(code),
        };

    private static FolderResultCode MapUnknownOrganizationAclResultCode(OrganizationAclResultCode code)
    {
        _ = Activity.Current?.SetTag(UnknownOrganizationAclResultCodeTag, code.ToString());
        return FolderResultCode.ValidationFailed;
    }

    private async Task<DomainResult> ProcessCreateFolderAsync(CommandEnvelope envelope, CancellationToken cancellationToken)
    {
        CreateFolderPayload? payload;
        if (GatewayCommandPayloadTranslator.IsDecoratedV2Payload(envelope.Payload))
        {
            if (!GatewayCommandPayloadTranslator.TryTranslateCreateFolder(envelope, out payload, out FolderResultCode translationFailure))
            {
                return Rejection(envelope, translationFailure, null);
            }
        }
        else
        {
            try
            {
                payload = JsonSerializer.Deserialize<CreateFolderPayload>(envelope.Payload, PayloadJsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                return Rejection(envelope, FolderResultCode.MalformedJsonPayload, null);
            }
        }

        if (payload is null
            || payload.FolderMetadata is null
            || string.IsNullOrWhiteSpace(payload.FolderId)
            || string.Equals(payload.FolderId, envelope.TenantId, StringComparison.Ordinal)
            || ProviderBindingActorId.IsReserved(payload.FolderId)
            || string.Equals(payload.FolderId, FolderStreamName.ReservedOrganizationPermissionScope, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(payload.FolderMetadata.DisplayName)
            || !string.Equals(payload.FolderId, envelope.AggregateId, StringComparison.Ordinal))
        {
            return Rejection(envelope, FolderResultCode.ValidationFailed, null);
        }

        LayeredFolderAuthorizationAllowedContext? allowed = _authorizationAccessor.Current?.AllowedContext;
        if (allowed is null
            || string.IsNullOrWhiteSpace(allowed.OrganizationId)
            || string.IsNullOrWhiteSpace(allowed.AuthoritativeTenantId)
            || string.IsNullOrWhiteSpace(allowed.ActorSafeIdentifier))
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        string taskId = ReadRequiredTaskId(envelope);
        Dictionary<string, string?> principalValues = new(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(envelope.UserId))
        {
            principalValues["eventstore_envelope_user"] = envelope.UserId;
        }

        FolderCreationRequest request = new(
            allowed.AuthoritativeTenantId,
            allowed.ActorSafeIdentifier,
            EventStoreClaimTransformEvidence.Allowed(
                allowed.AuthoritativeTenantId,
                allowed.ActorSafeIdentifier,
                [FolderCreationService.ActionToken]),
            payload.FolderId,
            payload.FolderMetadata.DisplayName,
            envelope.CorrelationId,
            taskId,
            envelope.MessageId,
            PayloadTenantId: null,
            ClientControlledTenantValues: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["eventstore_envelope_tenant"] = envelope.TenantId,
            },
            ClientControlledPrincipalValues: principalValues,
            ParentFolderId: payload.ParentFolderId,
            MetadataClass: payload.FolderMetadata.MetadataClass);

        FolderResult result;
        try
        {
            result = await _folderCreationService.CreateAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        return ToDomainResult(envelope, result);
    }

    private async Task<DomainResult> ProcessFolderAccessAsync(CommandEnvelope envelope, FolderAccessOperationIntent intent, CancellationToken cancellationToken)
    {
        FolderAccessMutationPayload? payload;
        if (GatewayCommandPayloadTranslator.IsDecoratedV2FolderAccessPayload(envelope.Payload))
        {
            if (!GatewayCommandPayloadTranslator.TryTranslateFolderAccess(envelope, out payload, out FolderResultCode translationFailure))
            {
                return Rejection(envelope, translationFailure, null);
            }
        }
        else
        {
            try
            {
                payload = JsonSerializer.Deserialize<FolderAccessMutationPayload>(envelope.Payload, PayloadJsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                return Rejection(envelope, FolderResultCode.MalformedJsonPayload, null);
            }
        }

        if (payload is null || payload.Operations is null || payload.Operations.Count == 0)
        {
            return Rejection(envelope, FolderResultCode.ValidationFailed, null);
        }

        List<FolderAccessOperation> operations = new(payload.Operations.Count);
        foreach (FolderAccessOperationPayload operation in payload.Operations)
        {
            if (string.IsNullOrWhiteSpace(operation.PrincipalId)
                || string.IsNullOrWhiteSpace(operation.Action)
                || !TryParsePrincipalKind(operation.PrincipalKind, out FolderAccessPrincipalKind principalKind))
            {
                return Rejection(envelope, FolderResultCode.ValidationFailed, null);
            }

            operations.Add(new FolderAccessOperation(intent, principalKind, operation.PrincipalId, operation.Action));
        }

        LayeredFolderAuthorizationAllowedContext? allowed = _authorizationAccessor.Current?.AllowedContext;
        if (allowed is null
            || string.IsNullOrWhiteSpace(allowed.OrganizationId)
            || string.IsNullOrWhiteSpace(allowed.AuthoritativeTenantId)
            || string.IsNullOrWhiteSpace(allowed.ActorSafeIdentifier))
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        string taskId = ReadRequiredTaskId(envelope);
        Dictionary<string, string?> principalValues = new(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(envelope.UserId))
        {
            principalValues["eventstore_envelope_user"] = envelope.UserId;
        }

        FolderAccessMutationRequest request = new(
            allowed.AuthoritativeTenantId,
            allowed.ActorSafeIdentifier,
            EventStoreClaimTransformEvidence.Allowed(
                allowed.AuthoritativeTenantId,
                allowed.ActorSafeIdentifier,
                [FolderAccessMutationService.ActionToken]),
            envelope.AggregateId,
            intent,
            operations,
            envelope.CorrelationId,
            taskId,
            envelope.MessageId,
            PayloadTenantId: null,
            ClientControlledTenantValues: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["eventstore_envelope_tenant"] = envelope.TenantId,
            },
            ClientControlledPrincipalValues: principalValues);

        FolderResult result;
        try
        {
            result = await _folderAccessMutationService.MutateAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        return ToDomainResult(envelope, result);
    }

    private async Task<DomainResult> ProcessConfigureProviderBindingAsync(CommandEnvelope envelope, CancellationToken cancellationToken)
    {
        ConfigureProviderBindingPayload? payload;
        if (GatewayCommandPayloadTranslator.IsDecoratedV2Payload(envelope.Payload))
        {
            if (!GatewayCommandPayloadTranslator.TryTranslateConfigureProviderBinding(envelope, out payload, out FolderResultCode translationFailure))
            {
                return Rejection(envelope, translationFailure, null);
            }
        }
        else
        {
            try
            {
                payload = JsonSerializer.Deserialize<ConfigureProviderBindingPayload>(envelope.Payload, PayloadJsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                return Rejection(envelope, FolderResultCode.MalformedJsonPayload, null);
            }
        }

        if (payload is null
            || string.IsNullOrWhiteSpace(payload.ProviderBindingRef)
            || string.IsNullOrWhiteSpace(payload.ProviderFamilyRef)
            || string.IsNullOrWhiteSpace(payload.NonSecretCredentialReference)
            || string.Equals(envelope.AggregateId, envelope.TenantId, StringComparison.Ordinal)
            || !string.Equals(ProviderBindingActorId.Create(payload.ProviderBindingRef), envelope.AggregateId, StringComparison.Ordinal))
        {
            return Rejection(envelope, FolderResultCode.ValidationFailed, null);
        }

        LayeredFolderAuthorizationAllowedContext? allowed = _authorizationAccessor.Current?.AllowedContext;
        if (allowed is null
            || string.IsNullOrWhiteSpace(allowed.OrganizationId)
            || string.IsNullOrWhiteSpace(allowed.AuthoritativeTenantId)
            || string.IsNullOrWhiteSpace(allowed.ActorSafeIdentifier))
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        string taskId = ReadRequiredTaskId(envelope);
        Dictionary<string, string?> principalValues = new(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(envelope.UserId))
        {
            principalValues["eventstore_envelope_user"] = envelope.UserId;
        }

        ConfigureProviderBindingServiceRequest request = new(
            allowed.AuthoritativeTenantId,
            allowed.ActorSafeIdentifier,
            EventStoreClaimTransformEvidence.Allowed(
                allowed.AuthoritativeTenantId,
                allowed.ActorSafeIdentifier,
                [ConfigureProviderBindingService.ActionToken]),
            payload.ProviderBindingRef,
            payload.ProviderFamilyRef,
            payload.NonSecretCredentialReference,
            envelope.CorrelationId,
            taskId,
            envelope.MessageId,
            PayloadTenantId: null,
            ClientControlledTenantValues: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["eventstore_envelope_tenant"] = envelope.TenantId,
            },
            ClientControlledPrincipalValues: principalValues,
            CapabilityProfileRef: payload.CapabilityProfileRef);

        OrganizationProviderBindingResult result;
        try
        {
            result = await _configureProviderBindingService.ConfigureAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        return ToOrganizationDomainResult(envelope, result);
    }

    private static DomainResult ToOrganizationDomainResult(CommandEnvelope envelope, OrganizationProviderBindingResult result)
        => result.Code switch
        {
            OrganizationProviderBindingResultCode.Accepted
                or OrganizationProviderBindingResultCode.AlreadyApplied => OrganizationAcceptedResult(envelope, result),
            _ => RejectOrganizationProviderBinding(envelope, result.Code),
        };

    private static DomainResult OrganizationAcceptedResult(CommandEnvelope envelope, OrganizationProviderBindingResult result)
    {
        FolderProcessResultPayload payload = new(
            Status: "accepted",
            IdempotentReplay: result.Code == OrganizationProviderBindingResultCode.AlreadyApplied,
            CorrelationId: FolderCanonicalSegmentIdentifier.IsValid(result.CorrelationId) ? result.CorrelationId : null,
            TaskId: FolderCanonicalSegmentIdentifier.IsValid(result.TaskId) ? result.TaskId : null,
            IdempotencyKey: ResultIdempotencyKey(envelope, result.IdempotencyKey));

        return new PayloadDomainResult(JsonSerializer.Serialize(payload, PayloadJsonOptions),
            [.. result.Events.Cast<IEventPayload>()]);
    }

    /// <summary>
    /// OpenTelemetry span tag recorded when <see cref="MapOrganizationResultCode"/> encounters an
    /// unrecognized <see cref="OrganizationProviderBindingResultCode"/> value.
    /// </summary>
    internal const string OrganizationProviderBindingUnknownResultCodeTag = "hexalith.folders.organization_provider_binding.unknown_result_code";

    /// <summary>
    /// Creates a domain rejection result for an organization provider-binding failure code, preserving the mapped
    /// <see cref="FolderResultCode"/> on <see cref="FolderCommandRejected"/> and the active trace span.
    /// </summary>
    /// <param name="envelope">The command envelope being rejected.</param>
    /// <param name="code">The organization provider-binding result code.</param>
    /// <returns>A rejection <see cref="DomainResult"/> carrying the mapped <see cref="FolderCommandRejected"/> event.</returns>
    internal static DomainResult RejectOrganizationProviderBinding(
        CommandEnvelope envelope,
        OrganizationProviderBindingResultCode code)
        => Rejection(envelope, MapOrganizationResultCode(code), null);

    /// <summary>
    /// Maps an <see cref="OrganizationProviderBindingResultCode"/> failure to its <see cref="FolderResultCode"/>
    /// counterpart without collapsing <see cref="OrganizationProviderBindingResultCode.ReplayConflict"/>,
    /// <see cref="OrganizationProviderBindingResultCode.InvalidTenant"/>,
    /// <see cref="OrganizationProviderBindingResultCode.ReservedTenant"/>,
    /// <see cref="OrganizationProviderBindingResultCode.UnknownTenant"/>,
    /// <see cref="OrganizationProviderBindingResultCode.DisabledTenant"/>,
    /// <see cref="OrganizationProviderBindingResultCode.TenantMismatch"/>, or
    /// <see cref="OrganizationProviderBindingResultCode.TenantAccessDenied"/>.
    /// </summary>
    /// <param name="code">The organization provider-binding result code to map.</param>
    /// <returns>The corresponding <see cref="FolderResultCode"/>.</returns>
    internal static FolderResultCode MapOrganizationResultCode(OrganizationProviderBindingResultCode code)
        => code switch
        {
            OrganizationProviderBindingResultCode.IdempotencyConflict
                or OrganizationProviderBindingResultCode.DuplicateConflict => FolderResultCode.IdempotencyConflict,
            OrganizationProviderBindingResultCode.ReplayConflict => FolderResultCode.ReplayConflict,
            OrganizationProviderBindingResultCode.UnsupportedProviderKind
                or OrganizationProviderBindingResultCode.InvalidProviderBindingReference
                or OrganizationProviderBindingResultCode.InvalidCredentialReference
                or OrganizationProviderBindingResultCode.InvalidPolicy
                or OrganizationProviderBindingResultCode.InvalidOrganization
                or OrganizationProviderBindingResultCode.ForbiddenCredentialMaterial => FolderResultCode.ValidationFailed,
            OrganizationProviderBindingResultCode.InvalidTenant => FolderResultCode.InvalidTenant,
            OrganizationProviderBindingResultCode.ReservedTenant => FolderResultCode.ReservedTenant,
            OrganizationProviderBindingResultCode.StaleProjection => FolderResultCode.StaleProjection,
            OrganizationProviderBindingResultCode.UnavailableProjection => FolderResultCode.UnavailableProjection,
            OrganizationProviderBindingResultCode.MissingAuthoritativeTenant => FolderResultCode.MissingAuthoritativeTenant,
            OrganizationProviderBindingResultCode.MalformedEvidence => FolderResultCode.MalformedEvidence,
            OrganizationProviderBindingResultCode.MissingPermission => FolderResultCode.FolderAclDenied,
            OrganizationProviderBindingResultCode.TenantAccessDenied => FolderResultCode.TenantAccessDenied,
            OrganizationProviderBindingResultCode.TenantMismatch => FolderResultCode.TenantMismatch,
            OrganizationProviderBindingResultCode.UnknownTenant => FolderResultCode.UnknownTenant,
            OrganizationProviderBindingResultCode.DisabledTenant => FolderResultCode.DisabledTenant,
            _ => MapUnknownOrganizationResultCode(code),
        };

    private static FolderResultCode MapUnknownOrganizationResultCode(OrganizationProviderBindingResultCode code)
    {
        _ = Activity.Current?.SetTag(OrganizationProviderBindingUnknownResultCodeTag, code.ToString());
        return FolderResultCode.TenantAccessDenied;
    }

    private static bool TryParsePrincipalKind(string? value, out FolderAccessPrincipalKind principalKind)
    {
        principalKind = value switch
        {
            "user" => FolderAccessPrincipalKind.User,
            "group" => FolderAccessPrincipalKind.Group,
            "role" => FolderAccessPrincipalKind.Role,
            "delegated_service_agent" => FolderAccessPrincipalKind.DelegatedServiceAgent,
            _ => FolderAccessPrincipalKind.User,
        };

        return value is "user" or "group" or "role" or "delegated_service_agent";
    }

    private async Task<DomainResult> ProcessArchiveAsync(
        CommandEnvelope envelope,
        CancellationToken cancellationToken)
    {
        ArchiveFolderPayload? payload;
        if (GatewayCommandPayloadTranslator.IsDecoratedV2Payload(envelope.Payload))
        {
            if (!GatewayCommandPayloadTranslator.TryTranslateArchiveFolder(envelope, out payload, out FolderResultCode translationFailure))
            {
                return Rejection(envelope, translationFailure, null);
            }
        }
        else
        {
            try
            {
                payload = JsonSerializer.Deserialize<ArchiveFolderPayload>(envelope.Payload, PayloadJsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                // JsonException = malformed JSON / missing required field; NotSupportedException
                // = type-system mismatch. Both fail closed to the same safe 400 category.
                return Rejection(envelope, FolderResultCode.MalformedJsonPayload, null);
            }
        }

        if (payload is null)
        {
            return Rejection(envelope, FolderResultCode.ValidationFailed, null);
        }

        // Layered authorization must have run upstream in the request handler and pinned the
        // authoritative tenant/actor/organization onto the scoped accessor. If it didn't, the
        // request should never have reached the processor — but fail closed to a malformed
        // evidence rejection if the contract is somehow violated.
        LayeredFolderAuthorizationAllowedContext? allowed = _authorizationAccessor.Current?.AllowedContext;
        if (allowed is null
            || string.IsNullOrWhiteSpace(allowed.OrganizationId)
            || string.IsNullOrWhiteSpace(allowed.AuthoritativeTenantId)
            || string.IsNullOrWhiteSpace(allowed.ActorSafeIdentifier)
            || string.IsNullOrWhiteSpace(allowed.PrincipalId)
            || !string.Equals(allowed.ActorSafeIdentifier, allowed.PrincipalId, StringComparison.Ordinal))
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        // taskId is a /process extension; sanitize the bytes that came over the wire before
        // they end up in command/event metadata or audit subjects.
        string taskId = ReadRequiredTaskId(envelope);

        ArchiveFolder command = new(
            // Source tenant/actor/organization from the verified layered-auth context, not the
            // raw envelope. Layered auth already compared envelope.TenantId against the
            // authenticated tenant; keep the envelope value only as a client-controlled
            // comparison input on ClientTenantIds.
            allowed.AuthoritativeTenantId,
            allowed.OrganizationId,
            envelope.AggregateId,
            payload.RequestSchemaVersion ?? string.Empty,
            payload.ArchiveReasonCode ?? string.Empty,
            allowed.ActorSafeIdentifier,
            envelope.CorrelationId,
            taskId,
            envelope.MessageId,
            PayloadTenantId: null,
            ClientTenantIds: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["eventstore_envelope_tenant"] = envelope.TenantId,
            });

        TenantAccessAuthorizationResult tenantAccess = BuildTenantAccess(allowed);
        FolderArchiveAclEvidence aclEvidence = await _archiveAclEvidenceProvider
            .GetEvidenceAsync(command, cancellationToken)
            .ConfigureAwait(false);
        FolderArchivePolicyEvidence policyEvidence = await _archivePolicyEvidenceProvider
            .GetEvidenceAsync(command, cancellationToken)
            .ConfigureAwait(false);

        LayeredFolderAuthorizationResult finalAuthorization = await _authorizationService
            .ReauthorizeMutationAsync(
                new LayeredFolderAuthorizationContext(
                    allowed.AuthoritativeTenantId,
                    allowed.PrincipalId,
                    allowed.ActorSafeIdentifier,
                    FolderArchiveAclEvidence.ArchiveAction,
                    LayeredFolderOperationPolicy.Mutation(),
                    EventStoreClaimTransformEvidence.Allowed(
                        allowed.AuthoritativeTenantId,
                        allowed.PrincipalId,
                        [FolderArchiveAclEvidence.ArchiveAction]),
                    command.FolderId,
                    command.CorrelationId,
                    command.TaskId,
                    command.ClientTenantIds,
                    ClientControlledPrincipalValues: null),
                includeFolderAcl: true,
                cancellationToken)
            .ConfigureAwait(false);
        if (!finalAuthorization.IsAllowed)
        {
            return ToDomainResult(
                envelope,
                FolderResult.Rejected(command, FolderAuthorizationResultMapper.Map(finalAuthorization.Decision.OutcomeCode)));
        }

        cancellationToken.ThrowIfCancellationRequested();
        FolderResult result;
        try
        {
            result = _archiveGate.HandleCancellable(command, tenantAccess, aclEvidence, policyEvidence, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Any unexpected exception from the gate (e.g. an evidence constructor invariant
            // violation) must fail closed without leaking type/stack metadata through the
            // gateway response or framework 500 path. Cancellation propagates to EventStore.
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        return ToDomainResult(envelope, result);
    }

    private async Task<DomainResult> ProcessCreateRepositoryBackedFolderAsync(CommandEnvelope envelope, CancellationToken cancellationToken)
    {
        CreateRepositoryBackedFolderPayload? payload;
        if (GatewayCommandPayloadTranslator.IsDecoratedV2Payload(envelope.Payload))
        {
            if (!GatewayCommandPayloadTranslator.TryTranslateCreateRepositoryBackedFolder(envelope, out payload, out FolderResultCode translationFailure))
            {
                return Rejection(envelope, translationFailure, null);
            }
        }
        else
        {
            try
            {
                payload = JsonSerializer.Deserialize<CreateRepositoryBackedFolderPayload>(envelope.Payload, PayloadJsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                return Rejection(envelope, FolderResultCode.MalformedJsonPayload, null);
            }
        }

        if (payload is null
            || payload.FolderMetadata is null
            || payload.BranchRefPolicy is null
            || string.IsNullOrWhiteSpace(payload.FolderId)
            || string.Equals(payload.FolderId, envelope.TenantId, StringComparison.Ordinal)
            || ProviderBindingActorId.IsReserved(payload.FolderId)
            || string.Equals(payload.FolderId, FolderStreamName.ReservedOrganizationPermissionScope, StringComparison.Ordinal)
            || !string.Equals(payload.FolderId, envelope.AggregateId, StringComparison.Ordinal))
        {
            return Rejection(envelope, FolderResultCode.ValidationFailed, null);
        }

        LayeredFolderAuthorizationAllowedContext? allowed = _authorizationAccessor.Current?.AllowedContext;
        if (allowed is null
            || string.IsNullOrWhiteSpace(allowed.OrganizationId)
            || string.IsNullOrWhiteSpace(allowed.AuthoritativeTenantId)
            || string.IsNullOrWhiteSpace(allowed.ActorSafeIdentifier))
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        if (_confidentialBoundary is not null)
        {
            ConfidentialOperationEvaluationResult admission = await _confidentialBoundary
                .EvaluateProcessAdmissionAsync(
                    allowed.AuthoritativeTenantId,
                    FoldersServerModule.CreateRepositoryBackedFolderCommandType,
                    folderId: null,
                    providerBindingRef: payload.ProviderBindingRef,
                    correlationId: envelope.CorrelationId,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (!admission.IsAdmitted)
            {
                return Rejection(envelope, FolderResultCode.PolicyEvidenceUnavailable, null);
            }
        }

        string taskId = ReadRequiredTaskId(envelope);
        Dictionary<string, string?> principalValues = new(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(envelope.UserId))
        {
            principalValues["eventstore_envelope_user"] = envelope.UserId;
        }

        RepositoryBackedFolderCreationRequest request = new(
            allowed.AuthoritativeTenantId,
            allowed.ActorSafeIdentifier,
            EventStoreClaimTransformEvidence.Allowed(
                allowed.AuthoritativeTenantId,
                allowed.ActorSafeIdentifier,
                [
                    RepositoryBackedFolderCreationService.ActionToken,
                    ProviderReadinessValidationService.ReadActionToken,
                ]),
            payload.FolderId,
            payload.RequestSchemaVersion ?? string.Empty,
            payload.RepositoryBindingId ?? payload.BranchRefPolicy.RepositoryBindingId ?? string.Empty,
            payload.ProviderBindingRef ?? string.Empty,
            payload.RepositoryProfileRef ?? string.Empty,
            payload.BranchRefPolicy.PolicyRef ?? string.Empty,
            payload.FolderMetadata.DisplayName ?? string.Empty,
            payload.CredentialScopeClass ?? "provider_binding",
            envelope.CorrelationId,
            taskId,
            envelope.MessageId,
            PayloadTenantId: null,
            ClientControlledTenantValues: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["eventstore_envelope_tenant"] = envelope.TenantId,
            },
            ClientControlledPrincipalValues: principalValues,
            MetadataClass: payload.FolderMetadata.MetadataClass);

        FolderResult result;
        try
        {
            result = await _repositoryBackedCreationService.CreateAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        return ToDomainResult(envelope, result);
    }

    private async Task<DomainResult> ProcessBindRepositoryAsync(
        CommandEnvelope envelope,
        CancellationToken cancellationToken)
    {
        BindRepositoryPayload? payload;
        if (GatewayCommandPayloadTranslator.IsDecoratedV2Payload(envelope.Payload))
        {
            if (!GatewayCommandPayloadTranslator.TryTranslateBindRepository(envelope, out payload, out FolderResultCode translationFailure))
            {
                return Rejection(envelope, translationFailure, null);
            }
        }
        else
        {
            try
            {
                payload = JsonSerializer.Deserialize<BindRepositoryPayload>(envelope.Payload, PayloadJsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                return Rejection(envelope, FolderResultCode.MalformedJsonPayload, null);
            }
        }

        if (payload is null
            || payload.BranchRefPolicy is null
            || string.IsNullOrWhiteSpace(envelope.AggregateId))
        {
            return Rejection(envelope, FolderResultCode.ValidationFailed, null);
        }

        LayeredFolderAuthorizationAllowedContext? allowed = _authorizationAccessor.Current?.AllowedContext;
        if (allowed is null
            || string.IsNullOrWhiteSpace(allowed.OrganizationId)
            || string.IsNullOrWhiteSpace(allowed.AuthoritativeTenantId)
            || string.IsNullOrWhiteSpace(allowed.ActorSafeIdentifier))
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        string taskId = ReadRequiredTaskId(envelope);
        Dictionary<string, string?> principalValues = new(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(envelope.UserId))
        {
            principalValues["eventstore_envelope_user"] = envelope.UserId;
        }

        string requestSchemaVersion = payload.RequestSchemaVersion ?? string.Empty;
        string providerBindingRef = payload.ProviderBindingRef ?? string.Empty;
        string externalRepositoryRef = payload.ExternalRepositoryRef ?? string.Empty;
        string branchRefPolicyRef = payload.BranchRefPolicy.PolicyRef ?? string.Empty;
        const string credentialScopeClass = "provider_binding";

        if (_confidentialBoundary is not null)
        {
            ConfidentialOperationEvaluationResult admission = await _confidentialBoundary
                .EvaluateProcessAdmissionAsync(
                    allowed.AuthoritativeTenantId,
                    FoldersServerModule.BindRepositoryCommandType,
                    folderId: null,
                    providerBindingRef: providerBindingRef,
                    correlationId: envelope.CorrelationId,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (!admission.IsAdmitted)
            {
                return Rejection(envelope, FolderResultCode.PolicyEvidenceUnavailable, null);
            }

            ConfidentialOperationPolicySnapshot confidentialPolicy = _confidentialBoundary.ResolvePolicy(allowed.AuthoritativeTenantId);
            if (confidentialPolicy.IsPolicyValid
                && confidentialPolicy.IsConfidentialModeActive
                && confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.RepositoryName))
            {
                if (!_confidentialBoundary.TryTokenizeOrVerifyField(
                    allowed.AuthoritativeTenantId,
                    ConfidentialOperationalFieldCatalog.RepositoryName,
                    externalRepositoryRef,
                    out string tokenizedRepoRef,
                    out _))
                {
                    return Rejection(envelope, FolderResultCode.PolicyEvidenceUnavailable, null);
                }

                externalRepositoryRef = tokenizedRepoRef;
            }
        }

        ProviderIdempotencyAdmission? idempotencyAdmission;
        try
        {
            idempotencyAdmission = await ResolveBindRepositoryIdempotencyAdmissionAsync(
                allowed,
                envelope,
                requestSchemaVersion,
                providerBindingRef,
                externalRepositoryRef,
                branchRefPolicyRef,
                credentialScopeClass,
                taskId,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Rejection(envelope, FolderResultCode.IdempotencyUnavailable, null);
        }

        FolderResult result;
        try
        {
            BindRepositoryRequest request = new(
                allowed.AuthoritativeTenantId,
                allowed.ActorSafeIdentifier,
                EventStoreClaimTransformEvidence.Allowed(
                    allowed.AuthoritativeTenantId,
                    allowed.ActorSafeIdentifier,
                    [
                        RepositoryBindingService.ActionToken,
                        ProviderReadinessValidationService.ReadActionToken,
                    ]),
                envelope.AggregateId,
                requestSchemaVersion,
                providerBindingRef,
                externalRepositoryRef,
                branchRefPolicyRef,
                credentialScopeClass,
                envelope.CorrelationId,
                taskId,
                envelope.MessageId,
                PayloadTenantId: null,
                ClientControlledTenantValues: new Dictionary<string, string?>(StringComparer.Ordinal)
                {
                    ["eventstore_envelope_tenant"] = envelope.TenantId,
                },
                ClientControlledPrincipalValues: principalValues,
                IdempotencyAdmission: idempotencyAdmission);

            result = await _repositoryBindingService.BindAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        return ToDomainResult(envelope, result);
    }

    private ValueTask<ProviderIdempotencyAdmission?> ResolveBindRepositoryIdempotencyAdmissionAsync(
        LayeredFolderAuthorizationAllowedContext allowed,
        CommandEnvelope envelope,
        string requestSchemaVersion,
        string providerBindingRef,
        string externalRepositoryRef,
        string branchRefPolicyRef,
        string credentialScopeClass,
        string taskId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(allowed.OrganizationId))
        {
            return ValueTask.FromResult<ProviderIdempotencyAdmission?>(null);
        }

        string repositoryBindingId = FolderCommandValidator.DeriveRepositoryBindingId(
            allowed.AuthoritativeTenantId,
            envelope.AggregateId,
            providerBindingRef,
            externalRepositoryRef,
            branchRefPolicyRef);

        BindRepository candidate = new(
            allowed.AuthoritativeTenantId,
            allowed.OrganizationId,
            envelope.AggregateId,
            requestSchemaVersion,
            repositoryBindingId,
            providerBindingRef,
            externalRepositoryRef,
            branchRefPolicyRef,
            credentialScopeClass,
            allowed.ActorSafeIdentifier,
            envelope.CorrelationId,
            taskId,
            envelope.MessageId,
            PayloadTenantId: null);

        FolderCommandValidationResult validation = FolderCommandValidator.Validate(candidate);
        if (!validation.IsAccepted || string.IsNullOrWhiteSpace(validation.IdempotencyFingerprint))
        {
            return ValueTask.FromResult<ProviderIdempotencyAdmission?>(null);
        }

        return repositoryBindingAdmissionResolver is not null
            ? repositoryBindingAdmissionResolver.ResolveAsync(
                envelope,
                candidate,
                validation.IdempotencyFingerprint,
                cancellationToken)
            : ValueTask.FromResult<ProviderIdempotencyAdmission?>(new ProviderIdempotencyAdmission(
                ProviderIdempotencyDisposition.Execute,
                validation.IdempotencyFingerprint));
    }

    private async Task<DomainResult> ProcessConfigureBranchRefPolicyAsync(CommandEnvelope envelope, CancellationToken cancellationToken)
    {
        BranchRefPolicyPayload? payload;
        if (GatewayCommandPayloadTranslator.IsDecoratedV2Payload(envelope.Payload))
        {
            if (!GatewayCommandPayloadTranslator.TryTranslateConfigureBranchRefPolicy(envelope, out payload, out FolderResultCode translationFailure))
            {
                return Rejection(envelope, translationFailure, null);
            }
        }
        else
        {
            try
            {
                payload = JsonSerializer.Deserialize<BranchRefPolicyPayload>(envelope.Payload, PayloadJsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                return Rejection(envelope, FolderResultCode.MalformedJsonPayload, null);
            }
        }

        if (payload is null || string.IsNullOrWhiteSpace(envelope.AggregateId))
        {
            return Rejection(envelope, FolderResultCode.ValidationFailed, null);
        }

        LayeredFolderAuthorizationAllowedContext? allowed = _authorizationAccessor.Current?.AllowedContext;
        if (allowed is null
            || string.IsNullOrWhiteSpace(allowed.OrganizationId)
            || string.IsNullOrWhiteSpace(allowed.AuthoritativeTenantId)
            || string.IsNullOrWhiteSpace(allowed.ActorSafeIdentifier))
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        string taskId = ReadRequiredTaskId(envelope);
        Dictionary<string, string?> principalValues = new(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(envelope.UserId))
        {
            principalValues["eventstore_envelope_user"] = envelope.UserId;
        }

        string defaultRef = payload.DefaultRef ?? string.Empty;
        IReadOnlyList<string> allowedRefPatterns = payload.AllowedRefPatterns ?? [];
        IReadOnlyList<string>? protectedRefPatterns = payload.ProtectedRefPatterns;

        if (_confidentialBoundary is not null)
        {
            ConfidentialOperationEvaluationResult admission = await _confidentialBoundary
                .EvaluateProcessAdmissionAsync(
                    allowed.AuthoritativeTenantId,
                    FoldersServerModule.ConfigureBranchRefPolicyCommandType,
                    folderId: envelope.AggregateId,
                    providerBindingRef: null,
                    correlationId: envelope.CorrelationId,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (!admission.IsAdmitted)
            {
                return Rejection(envelope, FolderResultCode.PolicyEvidenceUnavailable, null);
            }

            ConfidentialOperationPolicySnapshot confidentialPolicy = _confidentialBoundary.ResolvePolicy(allowed.AuthoritativeTenantId);
            if (confidentialPolicy.IsPolicyValid
                && confidentialPolicy.IsConfidentialModeActive
                && confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.BranchRef))
            {
                if (!_confidentialBoundary.TryTokenizeOrVerifyField(
                        allowed.AuthoritativeTenantId,
                        ConfidentialOperationalFieldCatalog.BranchRef,
                        defaultRef,
                        out string tokenizedDefaultRef,
                        out _)
                    || !_confidentialBoundary.TryTokenizeOrVerifyList(
                        allowed.AuthoritativeTenantId,
                        ConfidentialOperationalFieldCatalog.BranchRef,
                        allowedRefPatterns,
                        out IReadOnlyList<string>? tokenizedAllowed,
                        out _)
                    || !_confidentialBoundary.TryTokenizeOrVerifyList(
                        allowed.AuthoritativeTenantId,
                        ConfidentialOperationalFieldCatalog.BranchRef,
                        protectedRefPatterns,
                        out IReadOnlyList<string>? tokenizedProtected,
                        out _))
                {
                    return Rejection(envelope, FolderResultCode.PolicyEvidenceUnavailable, null);
                }

                defaultRef = tokenizedDefaultRef;
                allowedRefPatterns = tokenizedAllowed ?? [];
                protectedRefPatterns = tokenizedProtected;
            }
        }

        BranchRefPolicyConfigurationRequest request = new(
            allowed.AuthoritativeTenantId,
            allowed.ActorSafeIdentifier,
            EventStoreClaimTransformEvidence.Allowed(
                allowed.AuthoritativeTenantId,
                allowed.ActorSafeIdentifier,
                [
                    BranchRefPolicyConfigurationService.ActionToken,
                    ProviderReadinessValidationService.ReadActionToken,
                ]),
            envelope.AggregateId,
            payload.RequestSchemaVersion ?? string.Empty,
            payload.RepositoryBindingId ?? string.Empty,
            payload.PolicyRef ?? string.Empty,
            defaultRef,
            allowedRefPatterns,
            protectedRefPatterns,
            envelope.CorrelationId,
            taskId,
            envelope.MessageId,
            PayloadTenantId: null,
            ClientControlledTenantValues: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["eventstore_envelope_tenant"] = envelope.TenantId,
            },
            ClientControlledPrincipalValues: principalValues);

        FolderResult result;
        try
        {
            result = await _branchRefPolicyConfigurationService.ConfigureAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        return ToDomainResult(envelope, result);
    }

    private async Task<DomainResult> ProcessPrepareWorkspaceAsync(CommandEnvelope envelope, CancellationToken cancellationToken)
    {
        string taskId = ReadRequiredTaskId(envelope);
        PrepareWorkspacePayload? payload;
        if (GatewayCommandPayloadTranslator.IsDecoratedV2Payload(envelope.Payload))
        {
            if (!GatewayCommandPayloadTranslator.TryTranslatePrepareWorkspace(envelope, taskId, out payload, out FolderResultCode translationFailure))
            {
                return Rejection(envelope, translationFailure, null);
            }
        }
        else
        {
            try
            {
                payload = JsonSerializer.Deserialize<PrepareWorkspacePayload>(envelope.Payload, PayloadJsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                return Rejection(envelope, FolderResultCode.MalformedJsonPayload, null);
            }
        }

        if (payload is null
            || string.IsNullOrWhiteSpace(envelope.AggregateId)
            || string.IsNullOrWhiteSpace(payload.WorkspaceId)
            || (payload.TaskId is not null && !string.Equals(payload.TaskId, taskId, StringComparison.Ordinal)))
        {
            return Rejection(envelope, FolderResultCode.ValidationFailed, null);
        }

        LayeredFolderAuthorizationAllowedContext? allowed = _authorizationAccessor.Current?.AllowedContext;
        if (allowed is null
            || string.IsNullOrWhiteSpace(allowed.OrganizationId)
            || string.IsNullOrWhiteSpace(allowed.AuthoritativeTenantId)
            || string.IsNullOrWhiteSpace(allowed.ActorSafeIdentifier))
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        Dictionary<string, string?> principalValues = new(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(envelope.UserId))
        {
            principalValues["eventstore_envelope_user"] = envelope.UserId;
        }

        if (_confidentialBoundary is not null)
        {
            ConfidentialOperationEvaluationResult admission = await _confidentialBoundary
                .EvaluateProcessAdmissionAsync(
                    allowed.AuthoritativeTenantId,
                    FoldersServerModule.PrepareWorkspaceCommandType,
                    folderId: envelope.AggregateId,
                    providerBindingRef: null,
                    correlationId: envelope.CorrelationId,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (!admission.IsAdmitted)
            {
                return Rejection(envelope, FolderResultCode.PolicyEvidenceUnavailable, null);
            }
        }

        WorkspacePreparationRequest request = new(
            allowed.AuthoritativeTenantId,
            allowed.ActorSafeIdentifier,
            EventStoreClaimTransformEvidence.Allowed(
                allowed.AuthoritativeTenantId,
                allowed.ActorSafeIdentifier,
                [
                    WorkspacePreparationService.ActionToken,
                    ProviderReadinessValidationService.ReadActionToken,
                ]),
            envelope.AggregateId,
            payload.RequestSchemaVersion ?? string.Empty,
            payload.WorkspaceId ?? string.Empty,
            payload.RepositoryBindingId ?? string.Empty,
            payload.BranchRefPolicyRef ?? string.Empty,
            payload.WorkspacePolicyRef ?? string.Empty,
            envelope.CorrelationId,
            taskId,
            envelope.MessageId,
            PayloadTenantId: null,
            ClientControlledTenantValues: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["eventstore_envelope_tenant"] = envelope.TenantId,
            },
            ClientControlledPrincipalValues: principalValues);

        FolderResult result;
        try
        {
            result = await _workspacePreparationService.PrepareAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        return ToDomainResult(envelope, result);
    }

    private async Task<DomainResult> ProcessLockWorkspaceAsync(CommandEnvelope envelope, CancellationToken cancellationToken)
    {
        string taskId = ReadRequiredTaskId(envelope);
        LockWorkspacePayload? payload;
        if (GatewayCommandPayloadTranslator.IsDecoratedV2Payload(envelope.Payload))
        {
            if (!GatewayCommandPayloadTranslator.TryTranslateLockWorkspace(envelope, taskId, out payload, out FolderResultCode translationFailure))
            {
                return Rejection(envelope, translationFailure, null);
            }
        }
        else
        {
            try
            {
                payload = JsonSerializer.Deserialize<LockWorkspacePayload>(envelope.Payload, PayloadJsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                return Rejection(envelope, FolderResultCode.MalformedJsonPayload, null);
            }
        }

        if (payload is null
            || string.IsNullOrWhiteSpace(envelope.AggregateId)
            || string.IsNullOrWhiteSpace(payload.WorkspaceId)
            || (payload.TaskId is not null && !string.Equals(payload.TaskId, taskId, StringComparison.Ordinal)))
        {
            return Rejection(envelope, FolderResultCode.ValidationFailed, null);
        }

        LayeredFolderAuthorizationAllowedContext? allowed = _authorizationAccessor.Current?.AllowedContext;
        if (allowed is null
            || string.IsNullOrWhiteSpace(allowed.OrganizationId)
            || string.IsNullOrWhiteSpace(allowed.AuthoritativeTenantId)
            || string.IsNullOrWhiteSpace(allowed.ActorSafeIdentifier))
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        Dictionary<string, string?> principalValues = new(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(envelope.UserId))
        {
            principalValues["eventstore_envelope_user"] = envelope.UserId;
        }

        WorkspaceLockAcquisitionRequest request = new(
            allowed.AuthoritativeTenantId,
            allowed.ActorSafeIdentifier,
            EventStoreClaimTransformEvidence.Allowed(
                allowed.AuthoritativeTenantId,
                allowed.ActorSafeIdentifier,
                [WorkspaceLockAcquisitionService.ActionToken]),
            envelope.AggregateId,
            payload.RequestSchemaVersion ?? string.Empty,
            payload.WorkspaceId ?? string.Empty,
            payload.LockIntent ?? string.Empty,
            payload.RequestedLeaseSeconds ?? 0,
            envelope.CorrelationId,
            taskId,
            envelope.MessageId,
            PayloadTenantId: null,
            ClientControlledTenantValues: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["eventstore_envelope_tenant"] = envelope.TenantId,
            },
            ClientControlledPrincipalValues: principalValues);

        FolderResult result;
        try
        {
            result = await _workspaceLockAcquisitionService.AcquireAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        return ToDomainResult(envelope, result);
    }

    private async Task<DomainResult> ProcessReleaseWorkspaceLockAsync(CommandEnvelope envelope, CancellationToken cancellationToken)
    {
        string taskId = ReadRequiredTaskId(envelope);
        ReleaseWorkspaceLockPayload? payload;
        if (GatewayCommandPayloadTranslator.IsDecoratedV2Payload(envelope.Payload))
        {
            if (!GatewayCommandPayloadTranslator.TryTranslateReleaseWorkspaceLock(envelope, taskId, out payload, out FolderResultCode translationFailure))
            {
                return Rejection(envelope, translationFailure, null);
            }
        }
        else
        {
            try
            {
                payload = JsonSerializer.Deserialize<ReleaseWorkspaceLockPayload>(envelope.Payload, PayloadJsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                return Rejection(envelope, FolderResultCode.MalformedJsonPayload, null);
            }
        }

        if (payload is null
            || string.IsNullOrWhiteSpace(envelope.AggregateId)
            || string.IsNullOrWhiteSpace(payload.WorkspaceId)
            || string.IsNullOrWhiteSpace(payload.LockId)
            || string.IsNullOrWhiteSpace(payload.LockOwnershipProof)
            || (payload.TaskId is not null && !string.Equals(payload.TaskId, taskId, StringComparison.Ordinal)))
        {
            return Rejection(envelope, FolderResultCode.ValidationFailed, null);
        }

        LayeredFolderAuthorizationAllowedContext? allowed = _authorizationAccessor.Current?.AllowedContext;
        if (allowed is null
            || string.IsNullOrWhiteSpace(allowed.OrganizationId)
            || string.IsNullOrWhiteSpace(allowed.AuthoritativeTenantId)
            || string.IsNullOrWhiteSpace(allowed.ActorSafeIdentifier))
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        Dictionary<string, string?> principalValues = new(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(envelope.UserId))
        {
            principalValues["eventstore_envelope_user"] = envelope.UserId;
        }

        WorkspaceLockReleaseRequest request = new(
            allowed.AuthoritativeTenantId,
            allowed.ActorSafeIdentifier,
            EventStoreClaimTransformEvidence.Allowed(
                allowed.AuthoritativeTenantId,
                allowed.ActorSafeIdentifier,
                [WorkspaceLockReleaseService.ActionToken]),
            envelope.AggregateId,
            payload.RequestSchemaVersion ?? string.Empty,
            payload.WorkspaceId ?? string.Empty,
            payload.LockId ?? string.Empty,
            payload.LockOwnershipProof ?? string.Empty,
            payload.ReleaseReasonCode ?? string.Empty,
            envelope.CorrelationId,
            taskId,
            envelope.MessageId,
            PayloadTenantId: null,
            ClientControlledTenantValues: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["eventstore_envelope_tenant"] = envelope.TenantId,
            },
            ClientControlledPrincipalValues: principalValues);

        FolderResult result;
        try
        {
            result = await _workspaceLockReleaseService.ReleaseAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        return ToDomainResult(envelope, result);
    }

    private async Task<DomainResult> ProcessMutateFilesAsync(CommandEnvelope envelope, CancellationToken cancellationToken)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(envelope.Payload);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return Rejection(envelope, FolderResultCode.ValidationFailed, null);
            if (document.RootElement.TryGetProperty("items", out JsonElement items))
                return await ProcessContentBatchAsync(envelope, document.RootElement, items, cancellationToken).ConfigureAwait(false);
            if (!document.RootElement.TryGetProperty("requestSchemaVersion", out _))
                return await ProcessDecoratedContentBatchAsync(envelope, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException) { return Rejection(envelope, FolderResultCode.MalformedJsonPayload, null); }
        return await ProcessSingleFileMutationAsync(envelope, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DomainResult> ProcessSingleFileMutationAsync(
        CommandEnvelope envelope,
        CancellationToken cancellationToken,
        string? callerIdempotencyKey = null)
    {
        string taskId = ReadRequiredTaskId(envelope);
        FileMutationPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<FileMutationPayload>(envelope.Payload, PayloadJsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return Rejection(envelope, FolderResultCode.MalformedJsonPayload, null, callerIdempotencyKey);
        }

        if (payload is null
            || payload.PathMetadata is null
            || string.IsNullOrWhiteSpace(envelope.AggregateId)
            || string.IsNullOrWhiteSpace(payload.WorkspaceId)
            || (payload.TaskId is not null && !string.Equals(payload.TaskId, taskId, StringComparison.Ordinal)))
        {
            return Rejection(envelope, FolderResultCode.ValidationFailed, null, callerIdempotencyKey);
        }

        LayeredFolderAuthorizationAllowedContext? allowed = _authorizationAccessor.Current?.AllowedContext;
        if (allowed is null
            || string.IsNullOrWhiteSpace(allowed.OrganizationId)
            || string.IsNullOrWhiteSpace(allowed.AuthoritativeTenantId)
            || string.IsNullOrWhiteSpace(allowed.ActorSafeIdentifier))
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null, callerIdempotencyKey);
        }

        if (payload.AcceptedSdkKey is { } sdkKey && httpContextAccessor?.HttpContext is { } nativeContext)
            nativeContext.Items["Folders:AcceptedSdkKey"] = sdkKey;

        Dictionary<string, string?> principalValues = new(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(envelope.UserId))
        {
            principalValues["eventstore_envelope_user"] = envelope.UserId;
        }

        PathMetadata effectivePathMetadata = new(
            payload.PathMetadata.NormalizedPath ?? string.Empty,
            payload.PathMetadata.DisplayName ?? string.Empty,
            payload.PathMetadata.PathPolicyClass ?? string.Empty,
            payload.PathMetadata.UnicodeNormalization ?? string.Empty);

        if (_confidentialBoundary is not null)
        {
            WorkspaceFilePolicySnapshot? capturedPolicy = null;
            IWorkspaceFilePolicySource? policySource = httpContextAccessor?.HttpContext?.RequestServices.GetService<IWorkspaceFilePolicySource>();
            if (policySource is not null)
            {
                try
                {
                    capturedPolicy = policySource.Capture();
                }
                catch (Exception ex) when (ex is InvalidOperationException or Content.WorkspaceContentPolicyException)
                {
                    return Rejection(envelope, FolderResultCode.PolicyEvidenceUnavailable, null, callerIdempotencyKey);
                }
            }

            string? workspaceProtectionMode = capturedPolicy?.ProtectionMode;
            ConfidentialOperationEvaluationResult admission = await _confidentialBoundary
                .EvaluateProcessAdmissionAsync(
                    allowed.AuthoritativeTenantId,
                    FoldersServerModule.MutateFilesCommandType,
                    folderId: envelope.AggregateId,
                    providerBindingRef: null,
                    correlationId: envelope.CorrelationId,
                    workspaceFilePolicyProtectionMode: workspaceProtectionMode,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (!admission.IsAdmitted)
            {
                return Rejection(envelope, FolderResultCode.PolicyEvidenceUnavailable, null, callerIdempotencyKey);
            }

            ConfidentialOperationPolicySnapshot confidentialPolicy = _confidentialBoundary.ResolvePolicy(allowed.AuthoritativeTenantId);
            bool workspaceConfidentialActive = string.Equals(
                workspaceProtectionMode,
                ConfidentialOperationPolicySnapshot.ConfidentialCleartextRequiredProtectionMode,
                StringComparison.Ordinal);
            if ((confidentialPolicy.IsPolicyValid
                && confidentialPolicy.IsConfidentialModeActive
                && confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.FilePath))
                || workspaceConfidentialActive)
            {
                if (!ConfidentialCorrelationToken.TryParse(effectivePathMetadata.NormalizedPath, out _))
                {
                    if (capturedPolicy is not null && capturedPolicy.Classify(effectivePathMetadata) is "excluded" or "restricted")
                    {
                        return Rejection(envelope, FolderResultCode.PathPolicyDenied, null, callerIdempotencyKey);
                    }

                    IWorkspacePathPolicyEvidenceProvider? pathEvidence = httpContextAccessor?.HttpContext?.RequestServices
                        .GetService<IWorkspacePathPolicyEvidenceProvider>();
                    if (pathEvidence is not null)
                    {
                        WorkspacePathPolicyEvidenceResult evidence = await pathEvidence.GetEvidenceAsync(
                            new WorkspacePathPolicyEvidenceRequest(
                                allowed.AuthoritativeTenantId,
                                envelope.AggregateId,
                                payload.WorkspaceId ?? string.Empty,
                                taskId,
                                payload.OperationId ?? string.Empty,
                                WorkspacePathPolicyValidator.ComputePathMetadataDigest(effectivePathMetadata),
                                effectivePathMetadata.PathPolicyClass)
                            {
                                PathMetadata = effectivePathMetadata,
                            },
                            cancellationToken).ConfigureAwait(false);
                        if (evidence.Decision != WorkspacePathPolicyEvidenceDecision.NoEscape)
                        {
                            return Rejection(
                                envelope,
                                evidence.Decision == WorkspacePathPolicyEvidenceDecision.Unavailable
                                    ? FolderResultCode.PolicyEvidenceUnavailable
                                    : FolderResultCode.PathPolicyDenied,
                                null,
                                callerIdempotencyKey);
                        }
                    }
                }

                if (!_confidentialBoundary.TryTokenizeOrVerifyField(
                    allowed.AuthoritativeTenantId,
                    ConfidentialOperationalFieldCatalog.FilePath,
                    effectivePathMetadata.NormalizedPath,
                    out string tokenizedPath,
                    out _))
                {
                    return Rejection(envelope, FolderResultCode.PolicyEvidenceUnavailable, null, callerIdempotencyKey);
                }

                effectivePathMetadata = new PathMetadata(
                    tokenizedPath,
                    tokenizedPath,
                    effectivePathMetadata.PathPolicyClass,
                    "NFC");
            }
        }

        WorkspaceFileMutationRequest request = new(
            allowed.AuthoritativeTenantId,
            allowed.ActorSafeIdentifier,
            EventStoreClaimTransformEvidence.Allowed(
                allowed.AuthoritativeTenantId,
                allowed.ActorSafeIdentifier,
                [WorkspaceFileMutationService.ActionToken]),
            envelope.AggregateId,
            payload.RequestSchemaVersion ?? string.Empty,
            payload.WorkspaceId ?? string.Empty,
            payload.OperationId ?? string.Empty,
            payload.FileOperationKind ?? string.Empty,
            payload.TransportOperation ?? string.Empty,
            effectivePathMetadata,
            payload.ContentHashReference,
            payload.ByteLength,
            payload.MediaType,
            payload.TransportEvidenceKind,
            payload.ObservedByteLength,
            envelope.CorrelationId,
            taskId,
            envelope.MessageId,
            PayloadTenantId: null,
            ClientControlledTenantValues: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["eventstore_envelope_tenant"] = envelope.TenantId,
            },
            ClientControlledPrincipalValues: principalValues)
        {
            OwnerFileId = payload.OwnerFileId,
            ProjectFileReferenceId = payload.ProjectFileReferenceId,
            ContentReceiptId = payload.ContentReceiptId,
            ExpectedFileVersion = payload.ExpectedFileVersion,
            ExpectedLockFence = payload.ExpectedLockFence,
        };


        FolderResult result;
        try
        {
            result = await _workspaceFileMutationService.MutateAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (UnauthorizedAccessException)
        {
            return Rejection(envelope, FolderResultCode.FolderAclDenied, null, callerIdempotencyKey);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null, callerIdempotencyKey);
        }

        return ToDomainResult(envelope, result, callerIdempotencyKey);
    }

    private DomainResult ProcessContentErasure(CommandEnvelope command)
    {
        Content.WorkspaceContentErasureRequest? request;
        try { request = JsonSerializer.Deserialize<Content.WorkspaceContentErasureRequest>(command.Payload, PayloadJsonOptions); }
        catch (JsonException) { return Rejection(command, FolderResultCode.ValidationFailed, null); }
        if (request is null || !Content.WorkspaceContentErasure.IsCanonicalRequest(request)
            || _actorFolderRepository is null) return Rejection(command, FolderResultCode.ValidationFailed, null);
        var state = _actorFolderRepository.Load(FolderStreamName.Create(command.TenantId, command.AggregateId));
        if (!state.IsCreated || string.IsNullOrWhiteSpace(state.OrganizationId))
        {
            return Rejection(command, FolderResultCode.FolderNotFound, null);
        }

        if (Content.WorkspaceContentErasure.HasActiveTask(state)
            || request.AssignedTaskId is { } task && !state.IsTaskClosed(request.WorkspaceId, task)
            || Content.WorkspaceContentErasure.HasLiveReference(state, request.ReceiptId))
            return Rejection(command, FolderResultCode.AppendConflict, null);
        if (state.ContentErasureGrants.TryGetValue(request.ReceiptId, out long grant) && grant >= request.ExpectedGeneration)
            return grant == request.ExpectedGeneration ? new PayloadDomainResult("{\"status\":\"accepted\"}", [])
                : Rejection(command, FolderResultCode.AppendConflict, null);
        if (!FolderActorSequenceScope.TryGet(command.TenantId, command.AggregateId, out long head) || head != request.ExpectedGeneration)
            return Rejection(command, FolderResultCode.AppendConflict, null);
        string fingerprint = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(request.ReceiptId + ":" + head.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        var accepted = new WorkspaceContentErasureAuthorized(command.TenantId, state.OrganizationId, command.AggregateId,
            request.WorkspaceId, request.ReceiptId, head, command.UserId, command.CorrelationId, ReadRequiredTaskId(command),
            command.MessageId, fingerprint, DateTimeOffset.UtcNow);
        return new PayloadDomainResult("{\"status\":\"accepted\"}", [accepted]);
    }

    private async Task<DomainResult> ProcessCommitWorkspaceAsync(
        CommandEnvelope envelope,
        StrongBox<bool> finalizationStarted,
        CancellationToken cancellationToken)
    {
        string taskId = ReadRequiredTaskId(envelope);
        CommitWorkspacePayload? payload;
        bool isDecoratedV2 = GatewayCommandPayloadTranslator.IsDecoratedV2Payload(envelope.Payload);
        if (isDecoratedV2)
        {
            if (!GatewayCommandPayloadTranslator.TryTranslateCommitWorkspace(envelope, taskId, out payload, out FolderResultCode translationFailure))
            {
                return Rejection(envelope, translationFailure, null);
            }
        }
        else
        {
            try
            {
                payload = JsonSerializer.Deserialize<CommitWorkspacePayload>(envelope.Payload, PayloadJsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                return Rejection(envelope, FolderResultCode.MalformedJsonPayload, null);
            }
        }

        if (payload is null
            || string.IsNullOrWhiteSpace(envelope.AggregateId)
            || string.IsNullOrWhiteSpace(payload.WorkspaceId)
            || (!isDecoratedV2 && (payload.AuditMetadataKeys is not { Count: <= 24 } legacyKeys
                || legacyKeys.Distinct(StringComparer.Ordinal).Count() != legacyKeys.Count
                || !legacyKeys.All(FoldersDomainServiceEndpoints.IsCommitMessageClassification))))
        {
            return Rejection(envelope, FolderResultCode.ValidationFailed, null);
        }

        LayeredFolderAuthorizationAllowedContext? allowed = _authorizationAccessor.Current?.AllowedContext;
        if (allowed is null
            || string.IsNullOrWhiteSpace(allowed.OrganizationId)
            || string.IsNullOrWhiteSpace(allowed.AuthoritativeTenantId)
            || string.IsNullOrWhiteSpace(allowed.ActorSafeIdentifier))
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        if (!string.Equals(payload.TaskId, taskId, StringComparison.Ordinal))
        {
            return Rejection(envelope, FolderResultCode.ValidationFailed, null);
        }

        Dictionary<string, string?> principalValues = new(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(envelope.UserId))
        {
            principalValues["eventstore_envelope_user"] = envelope.UserId;
        }

        string branchRefTarget = payload.BranchRefTarget ?? string.Empty;
        string commitMessageClassification = payload.CommitMessageClassification ?? string.Empty;
        string changedPathMetadataDigest = payload.ChangedPathMetadataDigest ?? string.Empty;

        if (_confidentialBoundary is not null)
        {
            ConfidentialOperationEvaluationResult admission = await _confidentialBoundary
                .EvaluateProcessAdmissionAsync(
                    allowed.AuthoritativeTenantId,
                    FoldersServerModule.CommitWorkspaceCommandType,
                    folderId: envelope.AggregateId,
                    providerBindingRef: null,
                    correlationId: envelope.CorrelationId,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (!admission.IsAdmitted)
            {
                return Rejection(envelope, FolderResultCode.PolicyEvidenceUnavailable, null);
            }

            ConfidentialOperationPolicySnapshot confidentialPolicy = _confidentialBoundary.ResolvePolicy(allowed.AuthoritativeTenantId);
            if (confidentialPolicy.IsPolicyValid && confidentialPolicy.IsConfidentialModeActive)
            {
                if (confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.BranchRef))
                {
                    if (!_confidentialBoundary.TryTokenizeOrVerifyField(
                        allowed.AuthoritativeTenantId,
                        ConfidentialOperationalFieldCatalog.BranchRef,
                        branchRefTarget,
                        out string tokenizedBranch,
                        out _))
                    {
                        return Rejection(envelope, FolderResultCode.PolicyEvidenceUnavailable, null);
                    }

                    branchRefTarget = tokenizedBranch;
                }

                if (confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.CommitMessage))
                {
                    if (!_confidentialBoundary.TryTokenizeOrVerifyField(
                        allowed.AuthoritativeTenantId,
                        ConfidentialOperationalFieldCatalog.CommitMessage,
                        commitMessageClassification,
                        out string tokenizedMessage,
                        out _))
                    {
                        return Rejection(envelope, FolderResultCode.PolicyEvidenceUnavailable, null);
                    }

                    commitMessageClassification = tokenizedMessage;
                }

                if (confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.FilePath))
                {
                    if (!_confidentialBoundary.TryTokenizeOrVerifyField(
                        allowed.AuthoritativeTenantId,
                        ConfidentialOperationalFieldCatalog.FilePath,
                        changedPathMetadataDigest,
                        out string tokenizedDigest,
                        out _))
                    {
                        return Rejection(envelope, FolderResultCode.PolicyEvidenceUnavailable, null);
                    }

                    changedPathMetadataDigest = tokenizedDigest;
                }
            }
        }

        WorkspaceCommitRequest request = new(
            allowed.AuthoritativeTenantId,
            allowed.ActorSafeIdentifier,
            EventStoreClaimTransformEvidence.Allowed(
                allowed.AuthoritativeTenantId,
                allowed.ActorSafeIdentifier,
                [WorkspaceCommitService.ActionToken]),
            envelope.AggregateId,
            payload.RequestSchemaVersion ?? string.Empty,
            payload.WorkspaceId ?? string.Empty,
            payload.OperationId ?? string.Empty,
            payload.AuthorMetadataReference ?? string.Empty,
            branchRefTarget,
            commitMessageClassification,
            changedPathMetadataDigest,
            envelope.CorrelationId,
            taskId,
            envelope.MessageId,
            PayloadTenantId: null,
            ClientControlledTenantValues: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["eventstore_envelope_tenant"] = envelope.TenantId,
            },
            ClientControlledPrincipalValues: principalValues,
            AuditMetadataKeys: payload.AuditMetadataKeys);

        FolderResult result;
        try
        {
            result = await _workspaceCommitService.CommitAsync(request, cancellationToken, executionCancellationToken: CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Rejection(envelope, FolderResultCode.MalformedEvidence, null);
        }

        DomainResult domainResult = ToDomainResult(envelope, result);
        finalizationStarted.Value = true;
        return domainResult;
    }

    private static string ReadRequiredTaskId(CommandEnvelope envelope)
        => TryReadCanonicalExtension(envelope.Extensions, "taskId")!;

    private static bool IsValidProcessEnvelope(CommandEnvelope envelope)
        => FolderCanonicalSegmentIdentifier.IsProcessEvidence(envelope.MessageId)
        && FolderCanonicalSegmentIdentifier.IsProcessEvidence(envelope.CorrelationId)
        && FolderCanonicalSegmentIdentifier.IsProcessEvidence(envelope.TenantId)
        && FolderCanonicalSegmentIdentifier.IsProcessEvidence(envelope.AggregateId)
        && FolderCanonicalSegmentIdentifier.IsProcessEvidence(envelope.UserId)
        && TryReadCanonicalExtension(envelope.Extensions, "taskId") is not null;

    // Extension values arriving on the /process boundary are not validated by the REST endpoint, so the
    // processor re-validates them before propagating them into command and event metadata.
    private static string? TryReadCanonicalExtension(IReadOnlyDictionary<string, string>? extensions, string key)
    {
        if (extensions is null
            || !extensions.TryGetValue(key, out string? value)
            || !FolderCanonicalSegmentIdentifier.IsProcessEvidence(value))
        {
            return null;
        }

        return value;
    }

    private async ValueTask EmitProcessObservationAsync(
        CommandEnvelope command,
        string authoritativeTenantId,
        string? workspaceFilePolicyProtectionMode,
        DomainResult result,
        TimeSpan duration)
    {
        bool replay = IsIdempotentReplay(result.ResultPayload);
        FolderResultCode? failureCode = ReadFailureCode(result.ResultPayload);
        string? taskId = TryReadCanonicalExtension(command.Extensions, "taskId");
        ConfidentialOperationPolicySnapshot? mergedPolicy = _confidentialBoundary is not null
            ? ConfidentialOperationPreAdmissionGate.MergeWorkspaceFilePolicyProtectionMode(
                _confidentialBoundary.ResolvePolicy(authoritativeTenantId),
                workspaceFilePolicyProtectionMode)
            : null;
        bool withholdTelemetry = mergedPolicy is not null
            && (!mergedPolicy.IsPolicyValid || mergedPolicy.IsConfidentialModeActive);
        FolderAuditObservationBuilder observationBuilder = new()
        {
            OperationKind = FolderAuditOperationKind.ProcessCommand,
            Result = result.IsRejection
                ? FolderAuditResult.Rejected
                : replay ? FolderAuditResult.Replayed
                    : failureCode is not null ? FolderAuditResult.Failed : FolderAuditResult.Success,
            TenantId = command.TenantId,
            ActorReference = command.UserId,
            TaskId = taskId,
            OperationId = command.MessageId,
            CorrelationId = command.CorrelationId,
            FolderId = command.AggregateId,
            Timestamp = DateTimeOffset.UtcNow,
            Duration = duration,
            RedactionState = withholdTelemetry ? FolderAuditRedactionState.Withheld : FolderAuditRedactionState.MetadataOnly,
            SanitizedCategory = result.IsRejection
                ? "domain_rejection"
                : replay ? "idempotent_replay"
                    : failureCode is { } failure ? FolderCanonicalErrorMapper.CategoryFor(failure) : "accepted",
            IsRetry = false,
            IsIdempotentReplay = replay,
            IsDuplicate = false,
        };
        observationBuilder.AddClassification("command.type", CommandTypeClassification(command.CommandType));
        if (!result.IsRejection && !replay && failureCode is null)
        {
            if (result.Events.OfType<RepositoryBindingReplayed>().Any())
            {
                observationBuilder.AddClassification("binding.outcome", "equivalent_replay");
            }
            else if (result.Events.OfType<RepositoryBound>().Any())
            {
                observationBuilder.AddClassification("binding.outcome", "fresh_bind");
            }
        }

        FolderAuditObservation observation = observationBuilder.Build();

        await _telemetryEmitter.EmitAsync(observation).ConfigureAwait(false);
    }

    private static bool IsIdempotentReplay(string? resultPayload)
    {
        if (string.IsNullOrWhiteSpace(resultPayload))
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(resultPayload);
            return document.RootElement.TryGetProperty("idempotentReplay", out JsonElement replay)
                && replay.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string CommandTypeClassification(string? commandType)
        => commandType switch
        {
            FoldersServerModule.InitializeOrganizationAclBaselineCommandType => "initialize_organization_acl_baseline",
            FoldersServerModule.GrantOrganizationAclPrincipalCommandType => "grant_organization_acl_principal",
            FoldersServerModule.RevokeOrganizationAclPrincipalCommandType => "revoke_organization_acl_principal",
            FoldersServerModule.ArchiveFolderCommandType => "archive_folder",
            FoldersServerModule.ConfigureProviderBindingCommandType => "configure_provider_binding",
            FoldersServerModule.CreateFolderCommandType => "create_folder",
            FoldersServerModule.CreateRepositoryBackedFolderCommandType => "create_repository_backed_folder",
            FoldersServerModule.GrantFolderAccessCommandType => "grant_folder_access",
            FoldersServerModule.RevokeFolderAccessCommandType => "revoke_folder_access",
            FoldersServerModule.BindRepositoryCommandType => "bind_repository",
            FoldersServerModule.ConfigureBranchRefPolicyCommandType => "configure_branch_ref_policy",
            FoldersServerModule.PrepareWorkspaceCommandType => "prepare_workspace",
            FoldersServerModule.LockWorkspaceCommandType => "lock_workspace",
            FoldersServerModule.ReleaseWorkspaceLockCommandType => "release_workspace_lock",
            FoldersServerModule.MutateFilesCommandType => "mutate_files",
            FoldersServerModule.CommitWorkspaceCommandType => "commit_workspace",
            _ => "unsupported_command",
        };

    private static FolderResultCode? ReadFailureCode(string? resultPayload)
    {
        if (string.IsNullOrWhiteSpace(resultPayload))
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(resultPayload);
            if (document.RootElement.TryGetProperty("failureCode", out JsonElement failure)
                && failure.ValueKind == JsonValueKind.String
                && Enum.TryParse(failure.GetString(), out FolderResultCode code)
                && Enum.IsDefined(code)
                && string.Equals(code.ToString(), failure.GetString(), StringComparison.Ordinal)
                && !FolderResult.IsAcceptedCode(code))
            {
                return code;
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    // Caller (ProcessArchiveAsync) already guards against null `allowed` before calling this
    // method, so the parameter is non-nullable. The dead null arm was removed to avoid
    // misleading readers into thinking the path can fire.
    private static TenantAccessAuthorizationResult BuildTenantAccess(LayeredFolderAuthorizationAllowedContext allowed)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        return new(
            TenantAccessOutcome.Allowed,
            "allowed",
            allowed.AuthoritativeTenantId,
            allowed.FreshnessWatermark,
            null,
            null,
            MapFreshness(allowed),
            "layered-authorization");
    }

    private static TenantProjectionFreshnessStatus MapFreshness(LayeredFolderAuthorizationAllowedContext allowed)
        => string.IsNullOrWhiteSpace(allowed.FreshnessWatermark)
            ? TenantProjectionFreshnessStatus.Unknown
            : TenantProjectionFreshnessStatus.Fresh;

    private static DomainResult ToDomainResult(CommandEnvelope envelope, FolderResult result, string? callerIdempotencyKey = null)
        => result.Events.Count > 0 || result.IsAccepted
            ? AcceptedResult(result, callerIdempotencyKey ?? ResultIdempotencyKey(envelope, result.IdempotencyKey))
            : Rejection(envelope, result.Code, result, callerIdempotencyKey);

    private static string? ResultIdempotencyKey(CommandEnvelope envelope, string? executionKey)
    {
        if (GatewayCommandPayloadTranslator.TryReadDecoratedCallerKey(envelope.Payload, out string? callerKey))
        {
            return callerKey;
        }

        return FolderCanonicalSegmentIdentifier.IsProcessEvidence(executionKey) ? executionKey : null;
    }

    private static DomainResult AcceptedResult(FolderResult result, string? idempotencyKey)
    {
        FolderProcessResultPayload payload = new(
            Status: "accepted",
            IdempotentReplay: result.Code == FolderResultCode.IdempotentReplay,
            CorrelationId: FolderCanonicalSegmentIdentifier.IsValid(result.CorrelationId) ? result.CorrelationId : null,
            TaskId: FolderCanonicalSegmentIdentifier.IsValid(result.TaskId) ? result.TaskId : null,
            IdempotencyKey: idempotencyKey,
            FailureCode: result.IsAccepted ? null : result.Code.ToString());

        return new PayloadDomainResult(JsonSerializer.Serialize(payload, PayloadJsonOptions),
            [.. result.Events.Cast<IEventPayload>()]);
    }

    private static DomainResult Rejection(
        CommandEnvelope envelope,
        FolderResultCode code,
        FolderResult? result,
        string? callerIdempotencyKey = null)
    {
        if (Enum.IsDefined(code)) Activity.Current?.SetTag("hexalith.folders.rejection.result_code", code.ToString());
        // FolderCommandRejected.Create canonicalizes correlation/idempotency identifiers
        // before they enter the rejection event so that an internal /process caller cannot
        // smuggle CR/LF or oversized values into downstream log/trace surfaces. Values that
        // fail the canonical filter are dropped to null and a metadata-only trace tag is
        // stamped so operators can correlate the dropped-value case without identifier text
        // leaking through the payload.
        IRejectionEvent rejection = CreateRejectionEvent(envelope, code, result, callerIdempotencyKey);

        return DomainResult.Rejection([rejection]);
    }

    internal static IRejectionEvent CreateRejectionEvent(
        CommandEnvelope envelope,
        FolderResultCode code,
        FolderResult? result,
        string? callerIdempotencyKey = null)
    {
        string correlationId = result?.CorrelationId ?? envelope.CorrelationId;
        string? taskId = result?.TaskId ?? TryReadCanonicalExtension(envelope.Extensions, "taskId");
        string? idempotencyKey = callerIdempotencyKey ?? ResultIdempotencyKey(envelope, result?.IdempotencyKey ?? envelope.MessageId);

        if (code == FolderResultCode.LockConflict
            && string.Equals(envelope.CommandType, FoldersServerModule.LockWorkspaceCommandType, StringComparison.Ordinal))
        {
            return DuplicateWorkspaceLockRejected.Create(envelope.CommandType, correlationId, taskId, idempotencyKey);
        }

        if ((code is FolderResultCode.LockNotOwned or FolderResultCode.LockExpired)
            && string.Equals(envelope.CommandType, FoldersServerModule.ReleaseWorkspaceLockCommandType, StringComparison.Ordinal))
        {
            return FolderCommandRejected.Create(
                code: code.ToString(),
                commandType: envelope.CommandType,
                managedTenantId: result?.ManagedTenantId,
                organizationId: result?.OrganizationId,
                folderId: result?.FolderId,
                actorPrincipalId: result?.ActorPrincipalId,
                correlationId: correlationId,
                taskId: taskId,
                idempotencyKey: idempotencyKey);
        }

        if (code == FolderResultCode.StateTransitionInvalid
            && (string.Equals(envelope.CommandType, FoldersServerModule.PrepareWorkspaceCommandType, StringComparison.Ordinal)
                || string.Equals(envelope.CommandType, FoldersServerModule.LockWorkspaceCommandType, StringComparison.Ordinal)
                || string.Equals(envelope.CommandType, FoldersServerModule.ReleaseWorkspaceLockCommandType, StringComparison.Ordinal)
                || string.Equals(envelope.CommandType, FoldersServerModule.CommitWorkspaceCommandType, StringComparison.Ordinal)))
        {
            return WorkspaceTransitionInvalidRejected.Create(envelope.CommandType, correlationId, taskId, idempotencyKey);
        }

        return FolderCommandRejected.Create(
            code: code.ToString(),
            commandType: envelope.CommandType,
            managedTenantId: result?.ManagedTenantId,
            organizationId: result?.OrganizationId,
            folderId: result?.FolderId,
            actorPrincipalId: result?.ActorPrincipalId,
            correlationId: correlationId,
            taskId: taskId,
            idempotencyKey: idempotencyKey);
    }

    private string? TryCaptureWorkspaceFilePolicyProtectionMode()
    {
        IWorkspaceFilePolicySource? policySource = httpContextAccessor?.HttpContext?.RequestServices
            .GetService<IWorkspaceFilePolicySource>();
        if (policySource is null)
        {
            return null;
        }

        try
        {
            return policySource.Capture().ProtectionMode;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Content.WorkspaceContentPolicyException)
        {
            return null;
        }
    }

    private sealed record PayloadDomainResult(string Payload, IReadOnlyList<IEventPayload> ProducedEvents)
        : DomainResult(ProducedEvents)
    {
        public override string? ResultPayload => Payload;
    }

    private sealed record FolderProcessResultPayload(
        string Status,
        bool IdempotentReplay,
        string? CorrelationId,
        string? TaskId,
        string? IdempotencyKey,
        string? FailureCode = null);
}
