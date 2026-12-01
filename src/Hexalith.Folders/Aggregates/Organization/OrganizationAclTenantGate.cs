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

        if (!string.IsNullOrWhiteSpace(command.PayloadTenantId)
            && !string.Equals(command.PayloadTenantId, tenantAccess.TenantId, StringComparison.Ordinal))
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
            _ => throw new InvalidOperationException($"Unhandled OrganizationAclAppendOutcome: {outcome}."),
        };

    private static OrganizationAclResultCode Map(TenantAccessOutcome outcome)
        => outcome switch
        {
            TenantAccessOutcome.Allowed => OrganizationAclResultCode.MalformedEvidence,
            TenantAccessOutcome.Denied => OrganizationAclResultCode.TenantAccessDenied,
            TenantAccessOutcome.StaleProjection => OrganizationAclResultCode.StaleProjection,
            TenantAccessOutcome.UnavailableProjection => OrganizationAclResultCode.UnavailableProjection,
            TenantAccessOutcome.UnknownTenant => OrganizationAclResultCode.UnknownTenant,
            TenantAccessOutcome.DisabledTenant => OrganizationAclResultCode.DisabledTenant,
            TenantAccessOutcome.MalformedEvidence => OrganizationAclResultCode.MalformedEvidence,
            TenantAccessOutcome.TenantMismatch => OrganizationAclResultCode.TenantMismatch,
            TenantAccessOutcome.MissingAuthoritativeTenant => OrganizationAclResultCode.MissingAuthoritativeTenant,
            TenantAccessOutcome.ReplayConflict => OrganizationAclResultCode.ReplayConflict,
            _ => OrganizationAclResultCode.MalformedEvidence,
        };
}
