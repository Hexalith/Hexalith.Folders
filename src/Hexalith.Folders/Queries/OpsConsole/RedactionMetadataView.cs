using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.Queries.OpsConsole;

/// <summary>
/// Redaction metadata (<c>redaction</c> wire object). Redacted values are visibly distinct from withheld and missing
/// ones — a redacted identifier carries <c>visibility=redacted</c> and omits its value, while a withheld confidential
/// operational field carries <c>visibility=withheld</c> and exposes only its immutable canonical <c>pd8_v1_</c> token.
/// </summary>
/// <param name="Visibility">Redaction visibility (<c>metadata_only</c>|<c>redacted</c>|<c>withheld</c>).</param>
/// <param name="ReasonCode">Sanitized redaction reason code (<c>not_redacted</c> when visible, <c>withheld</c> when withheld).</param>
public sealed record RedactionMetadataView(
    string Visibility,
    string ReasonCode)
{
    /// <summary>
    /// Creates a PD8 <c>withheld</c> redaction metadata marker indicating no durable cleartext exists.
    /// </summary>
    /// <param name="reasonCode">The sanitized reason code (defaults to <c>withheld</c>).</param>
    /// <returns>A withheld redaction metadata view.</returns>
    public static RedactionMetadataView Withheld(string reasonCode = ConfidentialDisclosureStateExtensions.WithheldWireValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonCode);
        return new(ConfidentialDisclosureStateExtensions.WithheldWireValue, reasonCode);
    }
}
