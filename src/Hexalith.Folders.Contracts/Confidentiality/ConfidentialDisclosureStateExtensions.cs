using Hexalith.Folders.Contracts.Projections.Audit;

namespace Hexalith.Folders.Contracts.Confidentiality;

/// <summary>
/// Canonical wire-value conversion helpers for <see cref="ConfidentialDisclosureState"/>.
/// </summary>
public static class ConfidentialDisclosureStateExtensions
{
    /// <summary>
    /// Canonical wire string for <see cref="ConfidentialDisclosureState.Withheld"/>.
    /// </summary>
    public const string WithheldWireValue = "withheld";

    /// <summary>
    /// Canonical wire string for <see cref="ConfidentialDisclosureState.Redacted"/>.
    /// </summary>
    public const string RedactedWireValue = "redacted";

    /// <summary>
    /// Canonical wire string for <see cref="ConfidentialDisclosureState.Unavailable"/>.
    /// </summary>
    public const string UnavailableWireValue = "unavailable";

    /// <summary>
    /// Canonical wire string for <see cref="ConfidentialDisclosureState.Absent"/>.
    /// </summary>
    public const string AbsentWireValue = "absent";

    /// <summary>
    /// Converts a <see cref="ConfidentialDisclosureState"/> to its canonical lowercase wire token.
    /// </summary>
    /// <param name="state">The disclosure state to convert.</param>
    /// <returns>The canonical wire token.</returns>
    public static string ToWireValue(this ConfidentialDisclosureState state)
        => state switch
        {
            ConfidentialDisclosureState.Withheld => WithheldWireValue,
            ConfidentialDisclosureState.Redacted => RedactedWireValue,
            ConfidentialDisclosureState.Unavailable => UnavailableWireValue,
            ConfidentialDisclosureState.Absent => AbsentWireValue,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unsupported confidential disclosure state."),
        };

    /// <summary>
    /// Parses a canonical wire token into a <see cref="ConfidentialDisclosureState"/> using ordinal matching.
    /// </summary>
    /// <param name="value">The candidate wire token.</param>
    /// <param name="state">The parsed disclosure state when recognized.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> matches a canonical wire token; otherwise <see langword="false"/>.</returns>
    public static bool TryParseWireValue(string? value, out ConfidentialDisclosureState state)
    {
        switch (value)
        {
            case WithheldWireValue:
                state = ConfidentialDisclosureState.Withheld;
                return true;
            case RedactedWireValue:
                state = ConfidentialDisclosureState.Redacted;
                return true;
            case UnavailableWireValue:
                state = ConfidentialDisclosureState.Unavailable;
                return true;
            case AbsentWireValue:
                state = ConfidentialDisclosureState.Absent;
                return true;
            default:
                state = default;
                return false;
        }
    }

    /// <summary>
    /// Maps a <see cref="ConfidentialDisclosureState"/> to a hand-authored audit <see cref="RedactionVisibility"/>.
    /// </summary>
    /// <param name="state">The disclosure state to map.</param>
    /// <returns>The corresponding audit redaction visibility.</returns>
    public static RedactionVisibility ToRedactionVisibility(this ConfidentialDisclosureState state)
        => state switch
        {
            ConfidentialDisclosureState.Withheld => RedactionVisibility.Withheld,
            ConfidentialDisclosureState.Redacted => RedactionVisibility.Redacted,
            ConfidentialDisclosureState.Unavailable or ConfidentialDisclosureState.Absent => RedactionVisibility.MetadataOnly,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unsupported confidential disclosure state."),
        };
}
