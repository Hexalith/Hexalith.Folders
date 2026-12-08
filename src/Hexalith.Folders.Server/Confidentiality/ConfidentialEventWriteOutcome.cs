using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.Server.Confidentiality;

/// <summary>
/// Non-disclosing outcome produced by <see cref="ConfidentialEventWriteBoundary"/> and
/// <see cref="ConfidentialEventWriteGuard"/>. Never carries cleartext operational values or key bytes.
/// </summary>
/// <param name="IsAllowed">Whether the confidential event-write boundary allowed the operation to proceed.</param>
/// <param name="DisclosureState">The PD8 disclosure state associated with the boundary evaluation.</param>
/// <param name="ReasonCode">A safe canonical reason code.</param>
/// <param name="ActiveKeyAliasId">The active key alias identifier when tokenization succeeded under confidential mode.</param>
public sealed record ConfidentialEventWriteOutcome(
    bool IsAllowed,
    ConfidentialDisclosureState DisclosureState,
    string ReasonCode,
    string? ActiveKeyAliasId = null)
{
    /// <summary>
    /// Creates an allowed pass-through outcome for non-confidential operations.
    /// </summary>
    /// <returns>An allowed pass-through outcome.</returns>
    public static ConfidentialEventWriteOutcome PassThrough()
        => new(IsAllowed: true, ConfidentialDisclosureState.Absent, "non_confidential", ActiveKeyAliasId: null);

    /// <summary>
    /// Creates an allowed outcome indicating all confidential fields were tokenized or verified as canonical <c>pd8_v1_</c> tokens.
    /// </summary>
    /// <param name="activeKeyAliasId">The tenant's active key alias identifier used during evaluation.</param>
    /// <returns>An allowed tokenized outcome.</returns>
    public static ConfidentialEventWriteOutcome Tokenized(string? activeKeyAliasId)
        => new(IsAllowed: true, ConfidentialDisclosureState.Withheld, "tokenized", activeKeyAliasId);

    /// <summary>
    /// Creates a fail-closed rejected outcome with <see cref="ConfidentialDisclosureState.Withheld"/> visibility.
    /// </summary>
    /// <param name="reasonCode">The sanitized canonical reason code.</param>
    /// <returns>A fail-closed rejected outcome.</returns>
    public static ConfidentialEventWriteOutcome Rejected(string reasonCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonCode);
        return new(IsAllowed: false, ConfidentialDisclosureState.Withheld, reasonCode, ActiveKeyAliasId: null);
    }

    /// <summary>
    /// Returns a metadata-only diagnostic label without sensitive values.
    /// </summary>
    /// <returns>A fixed non-disclosing label.</returns>
    public override string ToString() => nameof(ConfidentialEventWriteOutcome);
}
