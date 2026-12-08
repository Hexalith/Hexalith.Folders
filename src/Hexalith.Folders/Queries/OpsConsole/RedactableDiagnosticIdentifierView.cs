using System.Text.Json.Serialization;

using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.Queries.OpsConsole;

/// <summary>
/// Audience-gated, metadata-only diagnostic identifier (<c>RedactableDiagnosticIdentifier</c> wire object).
/// The <see cref="Value"/> is omitted when the identifier is redacted (the redacted-implies-no-value invariant),
/// and carries only the immutable canonical <c>pd8_v1_</c> correlation token when withheld.
/// </summary>
/// <param name="Value">Opaque identifier value; <c>null</c> (omitted) when redacted, or canonical <c>pd8_v1_</c> token when withheld.</param>
/// <param name="Classification">Field classification (<c>consumer_safe</c>|<c>operator_sanitized</c>|<c>forbidden</c>).</param>
/// <param name="Redaction">Redaction metadata.</param>
public sealed record RedactableDiagnosticIdentifierView(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Value,
    string Classification,
    RedactionMetadataView Redaction)
{
    /// <summary>
    /// Creates a PD8 <c>withheld</c> diagnostic identifier exposing only its validated canonical correlation token.
    /// </summary>
    /// <param name="canonicalToken">The validated immutable canonical correlation token.</param>
    /// <param name="classification">The diagnostic field classification.</param>
    /// <returns>A withheld diagnostic identifier view.</returns>
    public static RedactableDiagnosticIdentifierView Withheld(
        ConfidentialCorrelationToken canonicalToken,
        string classification = "operator_sanitized")
    {
        ArgumentNullException.ThrowIfNull(canonicalToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(classification);
        return new(canonicalToken.Value, classification, RedactionMetadataView.Withheld());
    }
}
