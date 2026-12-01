using System.Diagnostics;

using Hexalith.Folders.Authorization;

namespace Hexalith.Folders.Aggregates.Folder;

public sealed class FolderCreateTenantGate
{
    /// <summary>
    /// OpenTelemetry span tag emitted when an invariant-violating <see cref="TenantAccessOutcome.Allowed"/>
    /// outcome reaches the create gate denial mapper.
    /// </summary>
    internal const string AllowedInvariantViolationTag = "hexalith.folders.create_gate.allowed_invariant_violation";

    /// <summary>
    /// OpenTelemetry span tag emitted when an unrecognized <see cref="TenantAccessOutcome"/>
    /// enum value reaches the create gate denial mapper.
    /// </summary>
    internal const string UnknownOutcomeTag = "hexalith.folders.create_gate.unknown_outcome";

    /// <summary>
    /// OpenTelemetry span tag emitted when an unrecognized <see cref="FolderAppendOutcome"/>
    /// enum value reaches the create gate append-outcome mapper.
    /// </summary>
    internal const string UnknownAppendOutcomeTag = "hexalith.folders.create_gate.unknown_append_outcome";

    /// <summary>
    /// OpenTelemetry span tag emitted when an unrecognized <see cref="FolderCreateAclOutcome"/>
    /// enum value reaches the create gate ACL evaluator.
    /// </summary>
    internal const string UnknownAclOutcomeTag = "hexalith.folders.create_gate.unknown_acl_outcome";

    private readonly IFolderRepository _repository;
    private readonly TimeProvider _timeProvider;

    public FolderCreateTenantGate(IFolderRepository repository, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _repository = repository;
        _timeProvider = timeProvider;
    }

    public FolderCreateTenantGate(IFolderRepository repository)
        : this(repository, TimeProvider.System)
    {
    }

    public FolderResult Handle(
        CreateFolder command,
        TenantAccessAuthorizationResult tenantAccess,
        FolderCreateAclEvidence aclEvidence)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(tenantAccess);
        ArgumentNullException.ThrowIfNull(aclEvidence);

        if (!tenantAccess.IsAllowed)
        {
            return FolderResult.Rejected(
                Map(tenantAccess.Outcome),
                tenantAccess.TenantId,
                command.OrganizationId,
                command.FolderId,
                command.ActorPrincipalId,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey);
        }

        if (string.IsNullOrWhiteSpace(tenantAccess.TenantId))
        {
            return FolderResult.Rejected(command, FolderResultCode.MissingAuthoritativeTenant);
        }

        if (!string.IsNullOrWhiteSpace(command.PayloadTenantId)
            && !string.Equals(command.PayloadTenantId, tenantAccess.TenantId, StringComparison.Ordinal))
        {
            return FolderResult.Rejected(
                FolderResultCode.TenantMismatch,
                tenantAccess.TenantId,
                command.OrganizationId,
                command.FolderId,
                command.ActorPrincipalId,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey);
        }

        CreateFolder authoritativeCommand = (CreateFolder)command.WithManagedTenantId(tenantAccess.TenantId);

        FolderResultCode? aclRejection = EvaluateAcl(authoritativeCommand, aclEvidence);
        if (aclRejection is not null)
        {
            return FolderResult.Rejected(authoritativeCommand, aclRejection.Value);
        }

        FolderCommandValidationResult validation = FolderCommandValidator.Validate(authoritativeCommand);
        if (!validation.IsAccepted)
        {
            return FolderResult.Rejected(authoritativeCommand, validation.Code);
        }

        // Stream-name construction happens after all reject-before-construction gates
        // (tenant, payload-mismatch, ACL, metadata validation) have passed. From here on
        // the gate uses `streamName` as the single addressable identity for the ledger,
        // the state load, and the append.
        FolderStreamName streamName = _repository.CreateStreamName(
            authoritativeCommand.ManagedTenantId,
            authoritativeCommand.FolderId);

        FolderState state = _repository.Load(streamName);
        FolderResult result = FolderAggregate.Handle(state, authoritativeCommand, _timeProvider.GetUtcNow());
        if (result.Events.Count == 0)
        {
            return result;
        }

        FolderAppendOutcome outcome = _repository.AppendIfFingerprintAbsent(
            streamName,
            authoritativeCommand.IdempotencyKey,
            validation.IdempotencyFingerprint!,
            result.Events);

        return MapAppendOutcome(outcome, authoritativeCommand, result);
    }

    /// <summary>
    /// Maps a <see cref="FolderAppendOutcome"/> to the final <see cref="FolderResult"/>,
    /// stamping an OpenTelemetry trace tag when an unrecognized enum value is encountered.
    /// </summary>
    /// <param name="appendOutcome">The repository append outcome to map.</param>
    /// <param name="authoritativeCommand">The command with authoritative tenant binding applied.</param>
    /// <param name="appendedResult">The aggregate result to return when the append succeeded.</param>
    /// <returns>The final <see cref="FolderResult"/> for the create operation.</returns>
    internal static FolderResult MapAppendOutcome(
        FolderAppendOutcome appendOutcome,
        CreateFolder authoritativeCommand,
        FolderResult appendedResult)
    {
        ArgumentNullException.ThrowIfNull(authoritativeCommand);
        ArgumentNullException.ThrowIfNull(appendedResult);

        return appendOutcome switch
        {
            FolderAppendOutcome.Appended => appendedResult,
            FolderAppendOutcome.FingerprintMatched =>
                FolderResult.Replayed(authoritativeCommand),
            FolderAppendOutcome.FingerprintConflict =>
                FolderResult.Rejected(authoritativeCommand, FolderResultCode.IdempotencyConflict),
            FolderAppendOutcome.AppendConflict =>
                FolderResult.Rejected(authoritativeCommand, FolderResultCode.AppendConflict),
            // Unknown outcomes from a future adapter must fail closed without throwing,
            // so the FolderResult contract is preserved at the gate's public boundary.
            // Stamp the trace span with the unknown enum value (enum names/numeric values
            // only, no PII) so a future FolderAppendOutcome addition leaves a discoverable
            // signal instead of being silently misclassified as MalformedEvidence.
            _ => MapUnknownAppendOutcome(appendOutcome, authoritativeCommand),
        };
    }

    private static FolderResult MapUnknownAppendOutcome(
        FolderAppendOutcome appendOutcome,
        CreateFolder authoritativeCommand)
    {
        Activity.Current?.SetTag(UnknownAppendOutcomeTag, appendOutcome.ToString());
        return FolderResult.Rejected(authoritativeCommand, FolderResultCode.MalformedEvidence);
    }

    // Returns:
    //   null                        → ACL evidence permits the command
    //   AclEvidenceMismatch         → ACL outcome is Allowed but evidence is for a
    //                                 different tenant/org/principal/action (replay,
    //                                 stale cache, misrouted projection event)
    //   FolderAclDenied             → genuine deny
    //   AclEvidenceUnavailable      → unavailable, malformed, stale, or unknown outcome
    private static FolderResultCode? EvaluateAcl(CreateFolder command, FolderCreateAclEvidence aclEvidence)
    {
        if (aclEvidence.Outcome == FolderCreateAclOutcome.Allowed)
        {
            bool matches = string.Equals(aclEvidence.ManagedTenantId, command.ManagedTenantId, StringComparison.Ordinal)
                && string.Equals(aclEvidence.OrganizationId, command.OrganizationId, StringComparison.Ordinal)
                && string.Equals(aclEvidence.PrincipalId, command.ActorPrincipalId, StringComparison.Ordinal)
                && string.Equals(aclEvidence.Action, "create_folder", StringComparison.Ordinal);
            return matches ? null : FolderResultCode.AclEvidenceMismatch;
        }

        return aclEvidence.Outcome switch
        {
            FolderCreateAclOutcome.Denied => FolderResultCode.FolderAclDenied,
            FolderCreateAclOutcome.Unavailable
                or FolderCreateAclOutcome.Malformed
                or FolderCreateAclOutcome.Stale => FolderResultCode.AclEvidenceUnavailable,
            // Stamp the trace span with the unknown enum value (enum names/numeric values
            // only, no PII) so a future FolderCreateAclOutcome addition leaves a discoverable
            // signal instead of being silently misclassified as AclEvidenceUnavailable.
            _ => MapUnknownAclOutcome(aclEvidence.Outcome),
        };
    }

    private static FolderResultCode MapUnknownAclOutcome(FolderCreateAclOutcome outcome)
    {
        Activity.Current?.SetTag(UnknownAclOutcomeTag, outcome.ToString());
        return FolderResultCode.AclEvidenceUnavailable;
    }

    /// <summary>
    /// Maps a denied <see cref="TenantAccessOutcome"/> to its fail-closed <see cref="FolderResultCode"/>,
    /// stamping an OpenTelemetry trace tag when an invariant-violating <see cref="TenantAccessOutcome.Allowed"/>
    /// or unrecognized enum value is encountered.
    /// </summary>
    /// <param name="outcome">The tenant access outcome to map.</param>
    /// <returns>The corresponding fail-closed <see cref="FolderResultCode"/>.</returns>
    internal static FolderResultCode Map(TenantAccessOutcome outcome)
    {
        // An IsAllowed=false result with Outcome=Allowed is a caller invariant violation.
        // Fail closed to MalformedEvidence rather than throwing — the gate's contract is
        // to return a safe denial result, never to throw on hostile evidence shapes.
        // Tag the active trace span so the impossible-state branch leaves a metadata-only
        // signal for operators even though it returns a generic safe denial. Pass the
        // boolean `true` (not the string "true") so OTel filters like tag.IsTrue() match
        // correctly.
        if (outcome == TenantAccessOutcome.Allowed)
        {
            Activity.Current?.SetTag(AllowedInvariantViolationTag, true);
            return FolderResultCode.MalformedEvidence;
        }

        return outcome switch
        {
            TenantAccessOutcome.Denied => FolderResultCode.TenantAccessDenied,
            TenantAccessOutcome.StaleProjection => FolderResultCode.StaleProjection,
            TenantAccessOutcome.UnavailableProjection => FolderResultCode.UnavailableProjection,
            TenantAccessOutcome.UnknownTenant => FolderResultCode.UnknownTenant,
            TenantAccessOutcome.DisabledTenant => FolderResultCode.DisabledTenant,
            TenantAccessOutcome.MalformedEvidence => FolderResultCode.MalformedEvidence,
            TenantAccessOutcome.TenantMismatch => FolderResultCode.TenantMismatch,
            TenantAccessOutcome.MissingAuthoritativeTenant => FolderResultCode.MissingAuthoritativeTenant,
            TenantAccessOutcome.ReplayConflict => FolderResultCode.ReplayConflict,
            // Stamp the trace span with the unknown enum value (enum names/numeric values
            // only, no PII) so a future TenantAccessOutcome addition leaves a discoverable
            // signal instead of being silently misclassified as MalformedEvidence.
            _ => MapUnknownOutcome(outcome),
        };
    }

    private static FolderResultCode MapUnknownOutcome(TenantAccessOutcome outcome)
    {
        Activity.Current?.SetTag(UnknownOutcomeTag, outcome.ToString());
        return FolderResultCode.MalformedEvidence;
    }
}
