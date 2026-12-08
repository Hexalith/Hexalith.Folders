namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Strictly token-only serializable record of a canonical confidential correlation binding.
/// Never stores cleartext values or HMAC key material.
/// </summary>
/// <param name="FieldId">The canonical C9 operational field identifier.</param>
/// <param name="CanonicalToken">The immutable canonical <c>pd8_v1_</c> correlation token.</param>
/// <param name="State">The persisted lifecycle state of the binding.</param>
/// <param name="CreatedAt">The deterministic UTC creation timestamp.</param>
/// <param name="ExpiresAt">Optional UTC expiration timestamp.</param>
/// <param name="StateChangedAt">Optional UTC timestamp of the last lifecycle state transition.</param>
internal sealed record ConfidentialAliasBindingRecord(
    string FieldId,
    string CanonicalToken,
    ConfidentialBindingLifecycleState State,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? StateChangedAt)
{
    /// <summary>
    /// Returns a metadata-only diagnostic label without token or field contents.
    /// </summary>
    /// <returns>A fixed non-disclosing label.</returns>
    public override string ToString() => nameof(ConfidentialAliasBindingRecord);
}
