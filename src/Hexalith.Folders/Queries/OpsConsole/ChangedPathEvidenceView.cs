using System.Text.Json.Serialization;

using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.Queries.OpsConsole;

/// <summary>
/// Changed-path evidence for dirty-state diagnostics (<c>changedPathEvidence</c> wire object). Metadata-only:
/// only a digest, an opaque reference, or a canonical <c>pd8_v1_</c> correlation token is ever surfaced —
/// never raw paths, file contents, or diffs.
/// </summary>
/// <param name="EvidenceKind">Evidence kind (<c>digest</c>|<c>reference</c>|<c>redacted</c>|<c>unavailable</c>|<c>withheld</c>).</param>
/// <param name="Digest">Changed-path metadata digest, present only when <see cref="EvidenceKind"/> is <c>digest</c>.</param>
/// <param name="Reference">Opaque changed-path reference or canonical <c>pd8_v1_</c> token when <see cref="EvidenceKind"/> is <c>reference</c> or <c>withheld</c>.</param>
/// <param name="Classification">Field classification (<c>consumer_safe</c>|<c>operator_sanitized</c>|<c>forbidden</c>).</param>
public sealed record ChangedPathEvidenceView(
    string EvidenceKind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Digest,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reference,
    string Classification)
{
    /// <summary>
    /// Creates a PD8 <c>withheld</c> changed-path evidence view carrying only the validated canonical correlation token.
    /// </summary>
    /// <param name="canonicalToken">The validated immutable canonical correlation token.</param>
    /// <param name="classification">The diagnostic field classification.</param>
    /// <returns>A withheld changed-path evidence view.</returns>
    public static ChangedPathEvidenceView Withheld(
        ConfidentialCorrelationToken canonicalToken,
        string classification = "operator_sanitized")
    {
        ArgumentNullException.ThrowIfNull(canonicalToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(classification);
        return new(
            ConfidentialDisclosureStateExtensions.WithheldWireValue,
            Digest: null,
            Reference: canonicalToken.Value,
            Classification: classification);
    }
}
