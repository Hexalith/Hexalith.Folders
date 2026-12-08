namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Strictly token-only serializable record of a key-alias lookup entry mapping a lookup token
/// to its immutable canonical correlation token.
/// </summary>
/// <param name="FieldId">The canonical C9 operational field identifier.</param>
/// <param name="KeyAliasId">The tenant-scoped key alias identifier.</param>
/// <param name="LookupToken">The lookup <c>pd8_v1_</c> correlation token derived under <paramref name="KeyAliasId"/>.</param>
/// <param name="CanonicalToken">The immutable canonical <c>pd8_v1_</c> correlation token.</param>
/// <param name="CreatedAt">The deterministic UTC creation or promotion timestamp.</param>
/// <param name="ExpiresAt">Optional UTC expiration timestamp for the lookup alias.</param>
/// <param name="IsRemoved">Whether the lookup alias has been explicitly removed.</param>
/// <param name="RemovedAt">Optional UTC timestamp when the lookup alias was removed.</param>
internal sealed record ConfidentialAliasEntryRecord(
    string FieldId,
    string KeyAliasId,
    string LookupToken,
    string CanonicalToken,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    bool IsRemoved,
    DateTimeOffset? RemovedAt)
{
    /// <summary>
    /// Returns a metadata-only diagnostic label without token or key-alias contents.
    /// </summary>
    /// <returns>A fixed non-disclosing label.</returns>
    public override string ToString() => nameof(ConfidentialAliasEntryRecord);
}
