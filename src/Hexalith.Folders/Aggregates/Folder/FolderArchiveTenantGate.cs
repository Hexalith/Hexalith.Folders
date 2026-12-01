using System.Diagnostics;

using Hexalith.Folders.Authorization;

namespace Hexalith.Folders.Aggregates.Folder;

public sealed class FolderArchiveTenantGate(IFolderRepository repository, TimeProvider timeProvider)
{
    /// <summary>
    /// OpenTelemetry span tag emitted when an invariant-violating <see cref="TenantAccessOutcome.Allowed"/>
    /// outcome reaches the archive gate denial mapper.
    /// </summary>
    internal const string AllowedInvariantViolationTag = "hexalith.folders.archive_gate.allowed_invariant_violation";

    /// <summary>
    /// OpenTelemetry span tag emitted when an unrecognized <see cref="TenantAccessOutcome"/>
    /// enum value reaches the archive gate denial mapper.
    /// </summary>
    internal const string UnknownOutcomeTag = "hexalith.folders.archive_gate.unknown_outcome";

    /// <summary>
    /// OpenTelemetry span tag emitted when an unrecognized <see cref="FolderAppendOutcome"/>
    /// enum value reaches the archive gate append-outcome mapper.
    /// </summary>
    internal const string UnknownAppendOutcomeTag = "hexalith.folders.archive_gate.unknown_append_outcome";

    /// <summary>
    /// OpenTelemetry span tag emitted when an unrecognized <see cref="FolderArchiveAclOutcome"/>
    /// enum value reaches the archive gate ACL evaluator.
    /// </summary>
    internal const string UnknownAclOutcomeTag = "hexalith.folders.archive_gate.unknown_acl_outcome";

    /// <summary>
    /// OpenTelemetry span tag emitted when an unrecognized <see cref="FolderArchivePolicyOutcome"/>
    /// enum value reaches the archive gate policy evaluator.
    /// </summary>
    internal const string UnknownPolicyOutcomeTag = "hexalith.folders.archive_gate.unknown_policy_outcome";

    private readonly IFolderRepository _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    public FolderArchiveTenantGate(IFolderRepository repository)
        : this(repository, TimeProvider.System)
    {
    }

    public FolderResult Handle(
        ArchiveFolder command,
        TenantAccessAuthorizationResult tenantAccess,
        FolderArchiveAclEvidence aclEvidence,
        FolderArchivePolicyEvidence policyEvidence)
        => HandleCancellable(command, tenantAccess, aclEvidence, policyEvidence, CancellationToken.None);

    /// <summary>Evaluates and appends an archive decision while it remains cancellable.</summary>
    public FolderResult HandleCancellable(
        ArchiveFolder command,
        TenantAccessAuthorizationResult tenantAccess,
        FolderArchiveAclEvidence aclEvidence,
        FolderArchivePolicyEvidence policyEvidence,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(tenantAccess);
        ArgumentNullException.ThrowIfNull(aclEvidence);
        ArgumentNullException.ThrowIfNull(policyEvidence);
        cancellationToken.ThrowIfCancellationRequested();

        if (!tenantAccess.IsAllowed)
        {
            return FolderResult.Rejected(
                Map(tenantAccess.Outcome),
                managedTenantId: null,
                organizationId: null,
                folderId: null,
                principalKind: null,
                principalId: null,
                action: null,
                command.ActorPrincipalId,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey);
        }

        if (string.IsNullOrWhiteSpace(tenantAccess.TenantId))
        {
            return FolderResult.Rejected(command, FolderResultCode.MissingAuthoritativeTenant);
        }

        if (HasCompetingClientTenant(command, tenantAccess.TenantId))
        {
            return FolderResult.Rejected(
                FolderResultCode.TenantMismatch,
                tenantAccess.TenantId,
                command.OrganizationId,
                command.FolderId,
                principalKind: null,
                principalId: null,
                action: null,
                command.ActorPrincipalId,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey);
        }

        ArchiveFolder authoritativeCommand = command.WithAuthoritativeTenant(tenantAccess.TenantId);

        // Schema/envelope validation runs before ACL probing so malformed payloads
        // do not leak ACL-availability signal via differential code paths.
        FolderCommandValidationResult validation = FolderCommandValidator.Validate(authoritativeCommand);
        if (!validation.IsAccepted)
        {
            return FolderResult.Rejected(authoritativeCommand, validation.Code);
        }

        FolderResultCode? aclRejection = EvaluateAcl(authoritativeCommand, aclEvidence);
        if (aclRejection is not null)
        {
            return FolderResult.Rejected(authoritativeCommand, aclRejection.Value);
        }

        FolderResultCode? policyRejection = EvaluatePolicy(authoritativeCommand, policyEvidence);
        if (policyRejection is not null)
        {
            return FolderResult.Rejected(authoritativeCommand, policyRejection.Value);
        }

        string decisionFingerprint = FolderCommandValidator.BindArchiveDecisionFingerprint(
            authoritativeCommand,
            validation.IdempotencyFingerprint!,
            policyEvidence.PolicyVersion,
            tenantAccess.ProjectionWatermark);
        authoritativeCommand = authoritativeCommand.WithDecisionFingerprint(decisionFingerprint);

        FolderStreamName streamName = _repository.CreateStreamName(
            authoritativeCommand.ManagedTenantId,
            authoritativeCommand.FolderId);

        FolderState state = _repository.Load(streamName, cancellationToken);
        DateTimeOffset occurredAt = _timeProvider.GetUtcNow();
        FolderResult result = FolderAggregate.Handle(state, authoritativeCommand, occurredAt);
        cancellationToken.ThrowIfCancellationRequested();
        if (result.Events.Count == 0)
        {
            return result;
        }

        FolderAppendOutcome outcome = _repository.AppendIfFingerprintAbsent(
            streamName,
            authoritativeCommand.IdempotencyKey,
            decisionFingerprint,
            result.Events,
            cancellationToken);

        return outcome switch
        {
            FolderAppendOutcome.Appended => result,
            FolderAppendOutcome.FingerprintMatched =>
                FolderResult.Replayed(authoritativeCommand),
            FolderAppendOutcome.FingerprintConflict =>
                FolderResult.Rejected(authoritativeCommand, FolderResultCode.IdempotencyConflict),
            FolderAppendOutcome.AppendConflict =>
                ResolveAppendConflict(_repository, streamName, authoritativeCommand, cancellationToken),
            // Unknown outcomes from a future adapter must fail closed without throwing,
            // so the FolderResult contract is preserved at the gate's public boundary.
            // Stamp the trace span with the unknown enum value (enum names/numeric values
            // only, no PII) so a future FolderAppendOutcome addition leaves a discoverable
            // signal instead of being silently misclassified as MalformedEvidence.
            _ => MapUnknownAppendOutcome(outcome, authoritativeCommand),
        };
    }

    private static FolderResult MapUnknownAppendOutcome(
        FolderAppendOutcome appendOutcome,
        ArchiveFolder authoritativeCommand)
    {
        Activity.Current?.SetTag(UnknownAppendOutcomeTag, appendOutcome.ToString());
        return FolderResult.Rejected(authoritativeCommand, FolderResultCode.MalformedEvidence);
    }

    private FolderResult ResolveAppendConflict(
        IFolderRepository repository,
        FolderStreamName streamName,
        ArchiveFolder command,
        CancellationToken cancellationToken)
    {
        FolderState refreshed = repository.Load(streamName, cancellationToken);
        DateTimeOffset occurredAt = _timeProvider.GetUtcNow();
        FolderResult refreshedResult = FolderAggregate.Handle(refreshed, command, occurredAt);
        cancellationToken.ThrowIfCancellationRequested();
        return refreshedResult.Events.Count == 0
            ? refreshedResult
            : FolderResult.Rejected(command, FolderResultCode.AppendConflict);
    }

    private static bool HasCompetingClientTenant(ArchiveFolder command, string authoritativeTenantId)
    {
        if (!string.IsNullOrWhiteSpace(command.ManagedTenantId)
            && !string.Equals(command.ManagedTenantId, authoritativeTenantId, StringComparison.Ordinal))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(command.PayloadTenantId)
            && !string.Equals(command.PayloadTenantId, authoritativeTenantId, StringComparison.Ordinal))
        {
            return true;
        }

        foreach (KeyValuePair<string, string?> entry in command.ClientControlledTenantIds)
        {
            // Reject smuggled-key abuses (whitespace-only or reserved keys) regardless of value.
            if (string.IsNullOrWhiteSpace(entry.Key))
            {
                return true;
            }

            if (entry.Value is null)
            {
                continue;
            }

            // A whitespace-only client tenant value is a hard validation failure, not "no opinion".
            if (string.IsNullOrEmpty(entry.Value))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(entry.Value))
            {
                return true;
            }

            if (!string.Equals(entry.Value, authoritativeTenantId, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static FolderResultCode? EvaluateAcl(ArchiveFolder command, FolderArchiveAclEvidence aclEvidence)
    {
        if (aclEvidence.Outcome == FolderArchiveAclOutcome.Allowed)
        {
            bool matches = string.Equals(aclEvidence.ManagedTenantId, command.ManagedTenantId, StringComparison.Ordinal)
                && string.Equals(aclEvidence.OrganizationId, command.OrganizationId, StringComparison.Ordinal)
                && string.Equals(aclEvidence.FolderId, command.FolderId, StringComparison.Ordinal)
                && string.Equals(aclEvidence.PrincipalId, command.ActorPrincipalId, StringComparison.Ordinal)
                && string.Equals(aclEvidence.Action, FolderArchiveAclEvidence.ArchiveAction, StringComparison.Ordinal);
            return matches ? null : FolderResultCode.AclEvidenceUnavailable;
        }

        return aclEvidence.Outcome switch
        {
            FolderArchiveAclOutcome.Denied => FolderResultCode.FolderAclDenied,
            FolderArchiveAclOutcome.TenantMismatch => FolderResultCode.TenantMismatch,
            FolderArchiveAclOutcome.FolderMismatch => FolderResultCode.AclEvidenceForeignFolder,
            FolderArchiveAclOutcome.UnsupportedAction => FolderResultCode.AclEvidenceUnsupportedAction,
            FolderArchiveAclOutcome.Unavailable
                or FolderArchiveAclOutcome.Malformed
                or FolderArchiveAclOutcome.Stale => FolderResultCode.AclEvidenceUnavailable,
            // Stamp the trace span with the unknown enum value (enum names/numeric values
            // only, no PII) so a future FolderArchiveAclOutcome addition leaves a discoverable
            // signal instead of being silently misclassified as AclEvidenceUnavailable.
            _ => MapUnknownAclOutcome(aclEvidence.Outcome),
        };
    }

    private static FolderResultCode MapUnknownAclOutcome(FolderArchiveAclOutcome outcome)
    {
        Activity.Current?.SetTag(UnknownAclOutcomeTag, outcome.ToString());
        return FolderResultCode.AclEvidenceUnavailable;
    }

    private static FolderResultCode? EvaluatePolicy(ArchiveFolder command, FolderArchivePolicyEvidence policyEvidence)
    {
        if (policyEvidence.Outcome == FolderArchivePolicyOutcome.Allowed)
        {
            bool matches = string.Equals(policyEvidence.ManagedTenantId, command.ManagedTenantId, StringComparison.Ordinal)
                && string.Equals(policyEvidence.OrganizationId, command.OrganizationId, StringComparison.Ordinal)
                && string.Equals(policyEvidence.FolderId, command.FolderId, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(policyEvidence.PolicyVersion);
            return matches ? null : FolderResultCode.PolicyEvidenceMalformed;
        }

        return policyEvidence.Outcome switch
        {
            FolderArchivePolicyOutcome.Denied => FolderResultCode.ArchivePolicyDenied,
            FolderArchivePolicyOutcome.ScopeMismatch => FolderResultCode.PolicyEvidenceScopeMismatch,
            FolderArchivePolicyOutcome.Unavailable => FolderResultCode.PolicyEvidenceUnavailable,
            FolderArchivePolicyOutcome.Malformed => FolderResultCode.PolicyEvidenceMalformed,
            FolderArchivePolicyOutcome.Stale => FolderResultCode.PolicyEvidenceStale,
            // Stamp the trace span with the unknown enum value (enum names/numeric values
            // only, no PII) so a future FolderArchivePolicyOutcome addition leaves a discoverable
            // signal instead of being silently misclassified as PolicyEvidenceMalformed.
            _ => MapUnknownPolicyOutcome(policyEvidence.Outcome),
        };
    }

    private static FolderResultCode MapUnknownPolicyOutcome(FolderArchivePolicyOutcome outcome)
    {
        Activity.Current?.SetTag(UnknownPolicyOutcomeTag, outcome.ToString());
        return FolderResultCode.PolicyEvidenceMalformed;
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
