namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Strictly token-only serializable record of an operational lease or retry window tied to a tenant key alias.
/// </summary>
/// <param name="KeyAliasId">The tenant-scoped key alias identifier referenced by the operational window.</param>
/// <param name="WindowId">An opaque identifier for the lease or retry window.</param>
/// <param name="Kind">Whether the operational window is a lease or retry window.</param>
/// <param name="OpenedAt">The deterministic UTC open timestamp.</param>
/// <param name="ExpiresAt">Optional UTC expiration timestamp.</param>
/// <param name="IsClosed">Whether the window has been explicitly closed.</param>
/// <param name="ClosedAt">Optional UTC timestamp when the window was closed.</param>
internal sealed record ConfidentialAliasWindowRecord(
    string KeyAliasId,
    string WindowId,
    ConfidentialKeyWindowKind Kind,
    DateTimeOffset OpenedAt,
    DateTimeOffset? ExpiresAt,
    bool IsClosed,
    DateTimeOffset? ClosedAt)
{
    /// <summary>
    /// Returns a metadata-only diagnostic label without window or key-alias contents.
    /// </summary>
    /// <returns>A fixed non-disclosing label.</returns>
    public override string ToString() => nameof(ConfidentialAliasWindowRecord);
}
