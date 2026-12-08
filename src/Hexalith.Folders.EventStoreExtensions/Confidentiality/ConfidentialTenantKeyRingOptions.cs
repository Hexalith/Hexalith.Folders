namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Configuration schema constants and options for loading per-tenant 256-bit HMAC keys into
/// <see cref="ConfidentialTenantKeyRing"/>.
/// </summary>
internal sealed class ConfidentialTenantKeyRingOptions
{
    /// <summary>
    /// Root configuration section path for confidential operational settings and per-tenant keys.
    /// </summary>
    internal const string SectionName = "Folders:Confidentiality";

    /// <summary>
    /// Configuration subsection holding per-tenant confidential configuration entries.
    /// </summary>
    internal const string TenantsSectionKey = "Tenants";

    /// <summary>
    /// Configuration key for an ordered array of tenant key entries (overlap + active).
    /// </summary>
    internal const string KeysSectionKey = "Keys";

    /// <summary>
    /// Shorthand configuration key for a tenant's active key alias identifier.
    /// </summary>
    internal const string ActiveKeyAliasIdKey = "ActiveKeyAliasId";

    /// <summary>
    /// Shorthand configuration key for a tenant's base64-encoded active 256-bit key.
    /// </summary>
    internal const string ActiveKeyBase64Key = "ActiveKeyBase64";

    /// <summary>
    /// Shorthand configuration key for a tenant's hex-encoded active 256-bit key.
    /// </summary>
    internal const string ActiveKeyHexKey = "ActiveKeyHex";

    /// <summary>
    /// Shorthand configuration key for the active key's optional UTC expiration timestamp.
    /// </summary>
    internal const string ActiveKeyExpiresAtKey = "ActiveKeyExpiresAt";

    /// <summary>
    /// Gets or sets per-tenant key lists indexed by exact ordinal tenant identifier.
    /// </summary>
    internal Dictionary<string, List<ConfidentialTenantKeyEntryOptions>> TenantKeys { get; set; } =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Returns a metadata-only diagnostic label without tenant or key material.
    /// </summary>
    /// <returns>A fixed non-disclosing label.</returns>
    public override string ToString() => nameof(ConfidentialTenantKeyRingOptions);
}
