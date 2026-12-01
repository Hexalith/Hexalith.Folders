using System.Diagnostics;

using Hexalith.Folders.Authorization;

namespace Hexalith.Folders.Aggregates.Organization;

public sealed class OrganizationProviderBindingTenantGate(IOrganizationProviderBindingRepository repository)
{
    /// <summary>
    /// OpenTelemetry span tag emitted when an invariant-violating <see cref="TenantAccessOutcome.Allowed"/>
    /// outcome reaches the provider binding gate denial mapper.
    /// </summary>
    internal const string AllowedInvariantViolationTag = "hexalith.folders.provider_binding_gate.allowed_invariant_violation";

    /// <summary>
    /// OpenTelemetry span tag emitted when an unrecognized <see cref="TenantAccessOutcome"/>
    /// enum value reaches the provider binding gate denial mapper.
    /// </summary>
    internal const string UnknownOutcomeTag = "hexalith.folders.provider_binding_gate.unknown_outcome";

    /// <summary>
    /// OpenTelemetry span tag emitted when an unrecognized <see cref="OrganizationAclAppendOutcome"/>
    /// enum value reaches the provider binding gate append-outcome mapper.
    /// </summary>
    internal const string UnknownAppendOutcomeTag = "hexalith.folders.provider_binding_gate.unknown_append_outcome";

    public OrganizationProviderBindingResult Handle(
        ConfigureProviderBinding command,
        TenantAccessAuthorizationResult tenantAccess)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(tenantAccess);

        if (!tenantAccess.IsAllowed)
        {
            return OrganizationProviderBindingResult.Rejected(
                Map(tenantAccess.Outcome),
                tenantAccess.TenantId,
                command.OrganizationId,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey);
        }

        if (string.IsNullOrWhiteSpace(tenantAccess.TenantId))
        {
            return OrganizationProviderBindingResult.Rejected(command, OrganizationProviderBindingResultCode.MissingAuthoritativeTenant);
        }

        if (!string.IsNullOrWhiteSpace(command.PayloadTenantId)
            && !string.Equals(command.PayloadTenantId, tenantAccess.TenantId, StringComparison.Ordinal))
        {
            return OrganizationProviderBindingResult.Rejected(
                OrganizationProviderBindingResultCode.TenantMismatch,
                tenantAccess.TenantId,
                command.OrganizationId,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey);
        }

        if (!OrganizationStreamName.TryCreate(tenantAccess.TenantId, command.OrganizationId, out _, out _))
        {
            ConfigureProviderBinding invalidEnvelopeCommand = command.WithManagedTenantId(tenantAccess.TenantId);
            OrganizationProviderBindingCommandValidationResult invalidEnvelope =
                OrganizationProviderBindingCommandValidator.Validate(invalidEnvelopeCommand);
            return OrganizationProviderBindingResult.Rejected(invalidEnvelopeCommand, invalidEnvelope.Code);
        }

        ConfigureProviderBinding authoritativeCommand = command.WithManagedTenantId(tenantAccess.TenantId);
        OrganizationStreamName streamName = repository.CreateStreamName(authoritativeCommand.ManagedTenantId, authoritativeCommand.OrganizationId);
        OrganizationState state = repository.Load(streamName);

        if (!state.HasPermission(
            authoritativeCommand.ManagedTenantId,
            authoritativeCommand.OrganizationId,
            authoritativeCommand.ActorPrincipalKind,
            authoritativeCommand.ActorPrincipalId,
            "configure_provider_binding"))
        {
            return OrganizationProviderBindingResult.Rejected(authoritativeCommand, OrganizationProviderBindingResultCode.MissingPermission);
        }

        OrganizationProviderBindingCommandValidationResult validation =
            OrganizationProviderBindingCommandValidator.Validate(authoritativeCommand);
        if (!validation.IsAccepted)
        {
            return OrganizationProviderBindingResult.Rejected(authoritativeCommand, validation.Code);
        }

        OrganizationProviderBindingResult result = OrganizationAggregate.Handle(state, authoritativeCommand);
        if (result.Events.Count == 0)
        {
            return result;
        }

        OrganizationAclAppendOutcome outcome = repository.AppendIfFingerprintAbsent(
            streamName,
            authoritativeCommand.IdempotencyKey,
            validation.IdempotencyFingerprint,
            result.Events);

        return outcome switch
        {
            OrganizationAclAppendOutcome.Appended => result,
            OrganizationAclAppendOutcome.FingerprintMatched =>
                OrganizationProviderBindingResult.Rejected(authoritativeCommand, OrganizationProviderBindingResultCode.AlreadyApplied),
            OrganizationAclAppendOutcome.FingerprintConflict =>
                OrganizationProviderBindingResult.Rejected(authoritativeCommand, OrganizationProviderBindingResultCode.IdempotencyConflict),
            // Stamp the trace span with the unknown enum value (enum names/numeric values
            // only, no PII) before failing loud so a future OrganizationAclAppendOutcome
            // addition leaves a discoverable telemetry signal alongside the exception.
            _ => ThrowUnknownAppendOutcome(outcome),
        };
    }

    /// <summary>
    /// Maps a denied <see cref="TenantAccessOutcome"/> to its fail-closed <see cref="OrganizationProviderBindingResultCode"/>,
    /// stamping an OpenTelemetry trace tag when an invariant-violating <see cref="TenantAccessOutcome.Allowed"/>
    /// or unrecognized enum value is encountered.
    /// </summary>
    /// <param name="outcome">The tenant access outcome to map.</param>
    /// <returns>The corresponding fail-closed <see cref="OrganizationProviderBindingResultCode"/>.</returns>
    internal static OrganizationProviderBindingResultCode Map(TenantAccessOutcome outcome)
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
            return OrganizationProviderBindingResultCode.MalformedEvidence;
        }

        return outcome switch
        {
            TenantAccessOutcome.Denied => OrganizationProviderBindingResultCode.TenantAccessDenied,
            TenantAccessOutcome.StaleProjection => OrganizationProviderBindingResultCode.StaleProjection,
            TenantAccessOutcome.UnavailableProjection => OrganizationProviderBindingResultCode.UnavailableProjection,
            TenantAccessOutcome.UnknownTenant => OrganizationProviderBindingResultCode.UnknownTenant,
            TenantAccessOutcome.DisabledTenant => OrganizationProviderBindingResultCode.DisabledTenant,
            TenantAccessOutcome.MalformedEvidence => OrganizationProviderBindingResultCode.MalformedEvidence,
            TenantAccessOutcome.TenantMismatch => OrganizationProviderBindingResultCode.TenantMismatch,
            TenantAccessOutcome.MissingAuthoritativeTenant => OrganizationProviderBindingResultCode.MissingAuthoritativeTenant,
            TenantAccessOutcome.ReplayConflict => OrganizationProviderBindingResultCode.ReplayConflict,
            // Stamp the trace span with the unknown enum value (enum names/numeric values
            // only, no PII) so a future TenantAccessOutcome addition leaves a discoverable
            // signal instead of being silently misclassified as MalformedEvidence.
            _ => MapUnknownOutcome(outcome),
        };
    }

    private static OrganizationProviderBindingResult ThrowUnknownAppendOutcome(OrganizationAclAppendOutcome outcome)
    {
        Activity.Current?.SetTag(UnknownAppendOutcomeTag, outcome.ToString());
        throw new InvalidOperationException($"Unhandled OrganizationAclAppendOutcome: {outcome}.");
    }

    private static OrganizationProviderBindingResultCode MapUnknownOutcome(TenantAccessOutcome outcome)
    {
        Activity.Current?.SetTag(UnknownOutcomeTag, outcome.ToString());
        return OrganizationProviderBindingResultCode.MalformedEvidence;
    }
}
