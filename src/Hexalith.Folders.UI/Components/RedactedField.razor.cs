using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.SensitiveDiagnostics;
using Hexalith.Folders.UI.Services;

using Microsoft.AspNetCore.Components;

namespace Hexalith.Folders.UI.Components;

/// <summary>
/// Story 6.4 / F-5 and Story 12.7-D / PD8 / UX-DR34 — the disclosure affordance component. Renders each
/// <see cref="FieldDisclosure"/> state distinctly: <see cref="FieldDisclosure.Redacted"/> shows a lock icon
/// plus copy stating tenant policy hides an otherwise durable value; <see cref="FieldDisclosure.Withheld"/>
/// shows a distinct non-lock icon plus copy stating no durable cleartext exists to reveal, and renders a
/// read-only <see cref="SafeCopyId"/> only when <see cref="CorrelationToken"/> validates as a canonical
/// <c>pd8_v1_</c> token; <see cref="FieldDisclosure.Unknown"/> and <see cref="FieldDisclosure.Missing"/>
/// render distinct muted text with no icon. Text is always present, so neither redaction nor withholding
/// ever looks like a system defect (cross-cutting concern #11).
/// </summary>
public partial class RedactedField : ComponentBase
{
    /// <summary>Default redacted explanatory copy (F-5 / PD8: policy hides an otherwise durable value).</summary>
    private const string DefaultRedactedExplanation = "Hidden by tenant policy — durable value restricted for this audience";

    /// <summary>Default withheld explanatory copy (PD8 / UX-DR34: no durable cleartext exists to reveal).</summary>
    private const string DefaultWithheldExplanation = "Withheld — no durable cleartext exists to reveal";

    /// <summary>Default unknown copy.</summary>
    private const string DefaultUnknownText = "Unknown";

    /// <summary>Default missing copy.</summary>
    private const string DefaultMissingText = "Not recorded";

    private string _disclosureToken = string.Empty;
    private string _displayText = string.Empty;
    private string? _ariaLabel;
    private string? _validatedCorrelationToken;
    private string _correlationTokenColumnHeader = "Correlation token";

    /// <summary>Gets or sets the disclosure state to render (primary input).</summary>
    [Parameter]
    [EditorRequired]
    public FieldDisclosure Disclosure { get; set; }

    /// <summary>
    /// Gets or sets the value, rendered <b>only</b> when <see cref="Disclosure"/> is
    /// <see cref="FieldDisclosure.Visible"/>. A redacted field must never leak its value even if a
    /// caller mistakenly passes one.
    /// </summary>
    [Parameter]
    public string? Value { get; set; }

    /// <summary>
    /// Gets or sets an optional column-header label. When provided, the <c>aria-label</c> becomes
    /// <c>"{ColumnHeader}: {announced-text}"</c> (parallel to <c>FcStatusBadge</c>).
    /// </summary>
    [Parameter]
    public string? ColumnHeader { get; set; }

    /// <summary>Gets or sets an optional override for the redacted explanatory text; defaults to the F-5 / PD8 copy.</summary>
    [Parameter]
    public string? RedactedExplanation { get; set; }

    /// <summary>Gets or sets an optional override for the withheld explanatory text; defaults to the PD8 / UX-DR34 copy.</summary>
    [Parameter]
    public string? WithheldExplanation { get; set; }

    /// <summary>
    /// Gets or sets an optional canonical <c>pd8_v1_</c> correlation token rendered inside a read-only
    /// <see cref="SafeCopyId"/> ONLY when <see cref="Disclosure"/> is <see cref="FieldDisclosure.Withheld"/>
    /// and the token validates via <see cref="ConfidentialCorrelationToken.TryParse"/>. Non-token text is
    /// never rendered.
    /// </summary>
    [Parameter]
    public string? CorrelationToken { get; set; }

    /// <summary>Gets or sets an optional override for the unknown copy; defaults to <c>"Unknown"</c>.</summary>
    [Parameter]
    public string? UnknownText { get; set; }

    /// <summary>Gets or sets an optional override for the missing copy; defaults to <c>"Not recorded"</c>.</summary>
    [Parameter]
    public string? MissingText { get; set; }

    /// <summary>Gets or sets an optional CSS class appended to the outer wrapper.</summary>
    [Parameter]
    public string? AdditionalCssClass { get; set; }

    /// <summary>
    /// Gets or sets whether a <see cref="FieldDisclosure.Visible"/> value renders as monospace
    /// (<c>&lt;code&gt;</c>) — used for safe identifiers (UX-DR27). Defaults to <see langword="false"/>
    /// so non-identifier phrases (e.g. "Not redacted") keep body typography.
    /// </summary>
    [Parameter]
    public bool Monospace { get; set; }

    private bool IsRedacted => _disclosureToken == "redacted";

    private bool IsWithheld => Disclosure == FieldDisclosure.Withheld;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        _validatedCorrelationToken = null;
        _correlationTokenColumnHeader = string.IsNullOrWhiteSpace(ColumnHeader)
            ? "Correlation token"
            : $"{ColumnHeader} correlation token";

        FieldDisclosure effective = Disclosure == FieldDisclosure.Visible && ConvergedSensitiveValueFilter.ContainsDisclosureLeak(Value)
            ? FieldDisclosure.Redacted : Disclosure;
        switch (effective)
        {
            case FieldDisclosure.Visible:
                _disclosureToken = "visible";
                _displayText = Value ?? string.Empty;
                _ariaLabel = BuildAriaLabel(Value);
                break;
            case FieldDisclosure.Redacted:
                _disclosureToken = "redacted";
                _displayText = RedactedExplanation ?? DefaultRedactedExplanation;
                _ariaLabel = BuildAriaLabel(_displayText);
                break;
            case FieldDisclosure.Withheld:
                _disclosureToken = "withheld";
                _displayText = WithheldExplanation ?? DefaultWithheldExplanation;
                _ariaLabel = BuildAriaLabel(_displayText);
                if (ConfidentialCorrelationToken.TryParse(CorrelationToken, out ConfidentialCorrelationToken? parsed))
                {
                    _validatedCorrelationToken = parsed.Value;
                }

                break;
            case FieldDisclosure.Unknown:
                _disclosureToken = "unknown";
                _displayText = UnknownText ?? DefaultUnknownText;
                _ariaLabel = BuildAriaLabel(_displayText);
                break;
            case FieldDisclosure.Missing:
                _disclosureToken = "missing";
                _displayText = MissingText ?? DefaultMissingText;
                _ariaLabel = BuildAriaLabel(_displayText);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(Disclosure), Disclosure, "Unknown field disclosure.");
        }
    }

    private string? BuildAriaLabel(string? announcedText)
    {
        // Per AC #4: when there is no announced text (a Visible field with no value), the aria-label
        // is omitted entirely. The non-visible states always carry non-empty copy, so they always announce.
        if (string.IsNullOrEmpty(announcedText))
        {
            return null;
        }

        return string.IsNullOrEmpty(ColumnHeader)
            ? announcedText
            : $"{ColumnHeader}: {announcedText}";
    }
}
