using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using Hexalith.Folders.Authorization;

namespace Hexalith.Folders.Aggregates.Organization;

/// <summary>
/// Enforces authoritative tenant evidence, payload tenant matching, command validation,
/// aggregate evaluation, and idempotent append for organization ACL commands.
/// </summary>
/// <param name="repository">The organization ACL repository.</param>
public sealed class OrganizationAclTenantGate(IOrganizationAclRepository repository)
{
    /// <summary>
    /// OpenTelemetry span tag emitted when an invariant-violating <see cref="TenantAccessOutcome.Allowed"/>
    /// outcome reaches the organization ACL gate denial mapper.
    /// </summary>
    internal const string AllowedInvariantViolationTag = "hexalith.folders.organization_acl_gate.allowed_invariant_violation";

    /// <summary>
    /// OpenTelemetry span tag emitted when an unrecognized <see cref="TenantAccessOutcome"/>
    /// enum value reaches the organization ACL gate denial mapper.
    /// </summary>
    internal const string UnknownOutcomeTag = "hexalith.folders.organization_acl_gate.unknown_outcome";

    /// <summary>
    /// OpenTelemetry span tag emitted when an unrecognized <see cref="OrganizationAclAppendOutcome"/>
    /// enum value reaches the organization ACL gate append-outcome mapper.
    /// </summary>
    internal const string UnknownAppendOutcomeTag = "hexalith.folders.organization_acl_gate.unknown_append_outcome";

    private readonly IOrganizationAclRepository _repository =
        repository ?? throw new ArgumentNullException(nameof(repository));

    /// <summary>
    /// Evaluates and appends an organization ACL command synchronously under the supplied tenant access evidence.
    /// </summary>
    /// <param name="command">The organization ACL command to evaluate.</param>
    /// <param name="tenantAccess">The authoritative tenant access decision.</param>
    /// <returns>The accepted or rejected organization ACL result.</returns>
    public OrganizationAclResult Handle(
        IOrganizationAclCommand command,
        TenantAccessAuthorizationResult tenantAccess)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(tenantAccess);

        if (!TryValidateIngress(
                command,
                tenantAccess,
                out IOrganizationAclCommand? authoritativeCommand,
                out OrganizationAclCommandValidationResult? validation,
                out OrganizationAclResult? rejection))
        {
            return rejection;
        }

        OrganizationStreamName streamName = _repository.CreateStreamName(authoritativeCommand.ManagedTenantId, authoritativeCommand.OrganizationId);
        OrganizationState state = _repository.Load(streamName);
        OrganizationAclResult result = OrganizationAggregate.Handle(state, authoritativeCommand);
        if (result.Events.Count == 0)
        {
            return result;
        }

        OrganizationAclAppendOutcome outcome = _repository.AppendIfFingerprintAbsent(
            streamName,
            authoritativeCommand.IdempotencyKey,
            validation.IdempotencyFingerprint,
            result.Events);

        return MapAppendOutcome(outcome, authoritativeCommand, result);
    }

    /// <summary>
    /// Evaluates and appends an organization ACL command asynchronously under the supplied tenant access evidence,
    /// supporting optional post-load state validation and pre-append authorization hooks.
    /// </summary>
    /// <param name="command">The organization ACL command to evaluate.</param>
    /// <param name="tenantAccess">The authoritative tenant access decision.</param>
    /// <param name="beforeHandle">
    /// Optional guard evaluated after loading aggregate state and before invoking <see cref="OrganizationAggregate.Handle(OrganizationState, IOrganizationAclCommand)"/>.
    /// Returning a non-null <see cref="OrganizationAclResult"/> rejects the command without invoking the aggregate or appending events.
    /// </param>
    /// <param name="beforeAppendAsync">
    /// Optional asynchronous hook evaluated after the aggregate produces events and before appending to the repository.
    /// Returning a non-null <see cref="OrganizationAclResult"/> or throwing aborts the append.
    /// </param>
    /// <param name="cancellationToken">A token to observe while awaiting asynchronous work.</param>
    /// <returns>The accepted or rejected organization ACL result.</returns>
    public async Task<OrganizationAclResult> HandleAsync(
        IOrganizationAclCommand command,
        TenantAccessAuthorizationResult tenantAccess,
        Func<OrganizationState, IOrganizationAclCommand, OrganizationAclResult?>? beforeHandle = null,
        Func<IOrganizationAclCommand, OrganizationAclResult, CancellationToken, ValueTask<OrganizationAclResult?>>? beforeAppendAsync = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(tenantAccess);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryValidateIngress(
                command,
                tenantAccess,
                out IOrganizationAclCommand? authoritativeCommand,
                out OrganizationAclCommandValidationResult? validation,
                out OrganizationAclResult? rejection))
        {
            return rejection;
        }

        OrganizationStreamName streamName = _repository.CreateStreamName(authoritativeCommand.ManagedTenantId, authoritativeCommand.OrganizationId);
        OrganizationState state = _repository.Load(streamName);
        if (beforeHandle is not null)
        {
            OrganizationAclResult? stateRejection = beforeHandle(state, authoritativeCommand);
            if (stateRejection is not null)
            {
                if (stateRejection.Code == OrganizationAclResultCode.Accepted)
                {
                    throw new InvalidOperationException(
                        "The beforeHandle hook must return null to continue or a non-Accepted OrganizationAclResult to reject.");
                }

                return stateRejection;
            }
        }

        OrganizationAclResult result = OrganizationAggregate.Handle(state, authoritativeCommand);
        if (result.Events.Count == 0)
        {
            return result;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (beforeAppendAsync is not null)
        {
            OrganizationAclResult? preAppendRejection = await beforeAppendAsync(authoritativeCommand, result, cancellationToken)
                .ConfigureAwait(false);
            if (preAppendRejection is not null)
            {
                if (preAppendRejection.Code == OrganizationAclResultCode.Accepted)
                {
                    throw new InvalidOperationException(
                        "The beforeAppendAsync hook must return null to continue or a non-Accepted OrganizationAclResult to reject.");
                }

                return preAppendRejection;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        OrganizationAclAppendOutcome outcome = _repository.AppendIfFingerprintAbsent(
            streamName,
            authoritativeCommand.IdempotencyKey,
            validation.IdempotencyFingerprint,
            result.Events);

        return MapAppendOutcome(outcome, authoritativeCommand, result);
    }

    private static bool TryValidateIngress(
        IOrganizationAclCommand command,
        TenantAccessAuthorizationResult tenantAccess,
        [NotNullWhen(true)] out IOrganizationAclCommand? authoritativeCommand,
        [NotNullWhen(true)] out OrganizationAclCommandValidationResult? validation,
        [NotNullWhen(false)] out OrganizationAclResult? rejection)
    {
        authoritativeCommand = null;
        validation = null;

        if (!tenantAccess.IsAllowed)
        {
            rejection = OrganizationAclResult.Rejected(
                Map(tenantAccess.Outcome),
                managedTenantId: null,
                organizationId: null,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey);
            return false;
        }

        if (string.IsNullOrWhiteSpace(tenantAccess.TenantId))
        {
            rejection = OrganizationAclResult.Rejected(
                OrganizationAclResultCode.MissingAuthoritativeTenant,
                managedTenantId: null,
                organizationId: null,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey);
            return false;
        }

        if ((!string.IsNullOrWhiteSpace(command.ManagedTenantId)
                && !string.Equals(command.ManagedTenantId, tenantAccess.TenantId, StringComparison.Ordinal))
            || (!string.IsNullOrWhiteSpace(command.PayloadTenantId)
                && !string.Equals(command.PayloadTenantId, tenantAccess.TenantId, StringComparison.Ordinal)))
        {
            rejection = OrganizationAclResult.Rejected(
                OrganizationAclResultCode.TenantMismatch,
                tenantAccess.TenantId,
                organizationId: null,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey);
            return false;
        }

        IOrganizationAclCommand reboundCommand = command.WithManagedTenantId(tenantAccess.TenantId);
        OrganizationAclCommandValidationResult validationResult = OrganizationAclCommandValidator.Validate(reboundCommand);
        if (!validationResult.IsAccepted)
        {
            rejection = OrganizationAclResult.Rejected(reboundCommand, validationResult.Code, validationResult.FailingOperation);
            return false;
        }

        authoritativeCommand = reboundCommand;
        validation = validationResult;
        rejection = null;
        return true;
    }

    private static OrganizationAclResult MapAppendOutcome(
        OrganizationAclAppendOutcome outcome,
        IOrganizationAclCommand authoritativeCommand,
        OrganizationAclResult acceptedResult)
        => outcome switch
        {
            OrganizationAclAppendOutcome.Appended => acceptedResult,
            OrganizationAclAppendOutcome.FingerprintMatched =>
                OrganizationAclResult.Rejected(authoritativeCommand, OrganizationAclResultCode.AlreadyApplied),
            OrganizationAclAppendOutcome.FingerprintConflict =>
                OrganizationAclResult.Rejected(authoritativeCommand, OrganizationAclResultCode.IdempotencyConflict),
            // Stamp the trace span with the unknown enum value (enum names/numeric values
            // only, no PII) before failing loud so a future OrganizationAclAppendOutcome
            // addition leaves a discoverable telemetry signal alongside the exception.
            _ => ThrowUnknownAppendOutcome(outcome),
        };

    /// <summary>
    /// Maps a denied <see cref="TenantAccessOutcome"/> to its fail-closed <see cref="OrganizationAclResultCode"/>,
    /// stamping an OpenTelemetry trace tag when an invariant-violating <see cref="TenantAccessOutcome.Allowed"/>
    /// or unrecognized enum value is encountered.
    /// </summary>
    /// <param name="outcome">The tenant access outcome to map.</param>
    /// <returns>The corresponding fail-closed <see cref="OrganizationAclResultCode"/>.</returns>
    internal static OrganizationAclResultCode Map(TenantAccessOutcome outcome)
    {
        if (outcome == TenantAccessOutcome.Allowed)
        {
            Activity.Current?.SetTag(AllowedInvariantViolationTag, true);
            return OrganizationAclResultCode.MalformedEvidence;
        }

        return outcome switch
        {
            TenantAccessOutcome.Denied => OrganizationAclResultCode.TenantAccessDenied,
            TenantAccessOutcome.StaleProjection => OrganizationAclResultCode.StaleProjection,
            TenantAccessOutcome.UnavailableProjection => OrganizationAclResultCode.UnavailableProjection,
            TenantAccessOutcome.UnknownTenant => OrganizationAclResultCode.UnknownTenant,
            TenantAccessOutcome.DisabledTenant => OrganizationAclResultCode.DisabledTenant,
            TenantAccessOutcome.MalformedEvidence => OrganizationAclResultCode.MalformedEvidence,
            TenantAccessOutcome.TenantMismatch => OrganizationAclResultCode.TenantMismatch,
            TenantAccessOutcome.MissingAuthoritativeTenant => OrganizationAclResultCode.MissingAuthoritativeTenant,
            TenantAccessOutcome.ReplayConflict => OrganizationAclResultCode.ReplayConflict,
            _ => MapUnknownOutcome(outcome),
        };
    }

    private static OrganizationAclResult ThrowUnknownAppendOutcome(OrganizationAclAppendOutcome outcome)
    {
        Activity.Current?.SetTag(UnknownAppendOutcomeTag, outcome.ToString());
        throw new InvalidOperationException($"Unhandled OrganizationAclAppendOutcome: {outcome}.");
    }

    private static OrganizationAclResultCode MapUnknownOutcome(TenantAccessOutcome outcome)
    {
        Activity.Current?.SetTag(UnknownOutcomeTag, outcome.ToString());
        return OrganizationAclResultCode.MalformedEvidence;
    }
}
