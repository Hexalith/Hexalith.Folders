using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.UI.Services;

/// <summary>
/// Story 6.4 / F-5 — translates every SDK redaction wire vocabulary into a <see cref="FieldDisclosure"/>.
/// Each overload is <b>total</b> over its source enum and throws <see cref="ArgumentOutOfRangeException"/>
/// (offending value included) on an unrecognized member — <b>never</b> a silent default. If the OpenAPI
/// spine adds a redaction enum value, the unhandled-value throw turns the new value into a failing test
/// rather than a silent miss, which is the correct failure mode for a redaction surface.
/// </summary>
/// <remarks>
/// There is no server-side counterpart to drift against (the server emits the wire enums; the UI's job is
/// purely render-time interpretation), so unlike Story 6.3's <c>DispositionLabelMapper</c> there is no
/// cross-side parity test here — the protection is the totality <c>[Theory]</c> over each SDK enum.
/// <c>ProjectionAvailability</c> is intentionally NOT mapped: its <c>redacted</c>/<c>unknown</c> members are
/// <c>TODO(reference-pending C5)</c> in the generated client and must not be bound to an unapproved contract.
/// </remarks>
public static class RedactionDisclosureMapper
{
    /// <summary>Maps <see cref="RedactionMetadataVisibility"/> (audit-reference visibility) to a disclosure.</summary>
    public static FieldDisclosure FromAuditVisibility(RedactionMetadataVisibility visibility)
        => visibility switch
        {
            RedactionMetadataVisibility.Metadata_only => FieldDisclosure.Visible,
            RedactionMetadataVisibility.Redacted => FieldDisclosure.Redacted,
            _ => throw new ArgumentOutOfRangeException(nameof(visibility), visibility, "Unknown redaction metadata visibility."),
        };

    /// <summary>Maps <see cref="RedactableAuditTimestampPrecision"/> to a disclosure. A bucketed timestamp is an aggregated disclosed value, not a redaction.</summary>
    public static FieldDisclosure FromTimestampPrecision(RedactableAuditTimestampPrecision precision)
        => precision switch
        {
            RedactableAuditTimestampPrecision.Exact => FieldDisclosure.Visible,
            RedactableAuditTimestampPrecision.Bucketed => FieldDisclosure.Visible,
            RedactableAuditTimestampPrecision.Redacted => FieldDisclosure.Redacted,
            _ => throw new ArgumentOutOfRangeException(nameof(precision), precision, "Unknown redactable audit timestamp precision."),
        };

    /// <summary>Maps <see cref="FileMetadataItemRedaction"/> to a disclosure. Historical excluded/binary-disallowed ordinals have no value to render.</summary>
    public static FieldDisclosure FromFileMetadataRedaction(FileMetadataItemRedaction redaction)
        => (int)redaction switch
        {
            0 => FieldDisclosure.Visible,
            1 => FieldDisclosure.Redacted,
            2 => FieldDisclosure.Missing,
            3 => FieldDisclosure.Missing,
            _ => throw new ArgumentOutOfRangeException(nameof(redaction), redaction, "Unknown file metadata item redaction."),
        };

    /// <summary>
    /// Maps <see cref="DiagnosticFieldClassification"/> to a disclosure. <c>Forbidden</c> renders as
    /// policy-hidden (F-5) regardless of value presence — must-not-appear is never rendered as missing.
    /// </summary>
    public static FieldDisclosure FromDiagnosticClassification(DiagnosticFieldClassification classification, bool hasValue)
        => classification switch
        {
            DiagnosticFieldClassification.Forbidden => FieldDisclosure.Redacted,
            DiagnosticFieldClassification.Consumer_safe => hasValue ? FieldDisclosure.Visible : FieldDisclosure.Missing,
            DiagnosticFieldClassification.Operator_sanitized => hasValue ? FieldDisclosure.Visible : FieldDisclosure.Missing,
            _ => throw new ArgumentOutOfRangeException(nameof(classification), classification, "Unknown diagnostic field classification."),
        };

    /// <summary>
    /// Maps <see cref="ConfidentialDisclosureState"/> (PD8 confidential disclosure vocabulary) to a
    /// presentation <see cref="FieldDisclosure"/>. Total over all four enum members; throws on unknown values.
    /// </summary>
    public static FieldDisclosure FromConfidentialDisclosure(ConfidentialDisclosureState state)
        => state switch
        {
            ConfidentialDisclosureState.Withheld => FieldDisclosure.Withheld,
            ConfidentialDisclosureState.Redacted => FieldDisclosure.Redacted,
            ConfidentialDisclosureState.Unavailable => FieldDisclosure.Unknown,
            ConfidentialDisclosureState.Absent => FieldDisclosure.Missing,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown confidential disclosure state."),
        };

    /// <summary>
    /// Convenience for the redactable audit references (<c>RedactableAuditActorReference</c>,
    /// <c>RedactableAuditOperationReference</c>, <c>RedactableDiagnosticIdentifier</c>) which each carry a
    /// <see cref="RedactionMetadata.Visibility"/> plus a nullable value. Redaction wins even if a value leaked in,
    /// and a <c>withheld</c> reason code or canonical <c>pd8_v1_</c> correlation token maps to
    /// <see cref="FieldDisclosure.Withheld"/>.
    /// </summary>
    public static FieldDisclosure FromAuditRedaction(RedactionMetadata redaction, string? value)
    {
        ArgumentNullException.ThrowIfNull(redaction);

        if (redaction.Visibility == RedactionMetadataVisibility.Redacted)
        {
            return FieldDisclosure.Redacted;
        }

        if (string.Equals(redaction.ReasonCode, ConfidentialDisclosureStateExtensions.WithheldWireValue, StringComparison.Ordinal)
            || ConfidentialCorrelationToken.TryParse(value, out _))
        {
            return FieldDisclosure.Withheld;
        }

        return string.IsNullOrEmpty(value) ? FieldDisclosure.Missing : FieldDisclosure.Visible;
    }

    /// <summary>
    /// Resolves a plain nullable diagnostic identifier to <see cref="FieldDisclosure.Withheld"/> when it carries
    /// a canonical <c>pd8_v1_</c> correlation token, <see cref="FieldDisclosure.Unknown"/> when blank, or
    /// <see cref="FieldDisclosure.Visible"/> otherwise.
    /// </summary>
    public static FieldDisclosure ResolveValueOrWithheld(string? value)
    {
        if (ConfidentialCorrelationToken.TryParse(value, out _))
        {
            return FieldDisclosure.Withheld;
        }

        return string.IsNullOrWhiteSpace(value) ? FieldDisclosure.Unknown : FieldDisclosure.Visible;
    }

    /// <summary>
    /// Returns the validated canonical <c>pd8_v1_</c> token scalar if <paramref name="value"/> is a valid
    /// <see cref="ConfidentialCorrelationToken"/>; otherwise <see langword="null"/>.
    /// </summary>
    public static string? ExtractValidatedCorrelationToken(string? value)
        => ConfidentialCorrelationToken.TryParse(value, out ConfidentialCorrelationToken? parsed)
            ? parsed.Value
            : null;
}
