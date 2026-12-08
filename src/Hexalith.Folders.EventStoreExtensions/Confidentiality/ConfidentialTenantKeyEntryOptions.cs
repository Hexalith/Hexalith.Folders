namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Configuration entry describing a single tenant-scoped 256-bit HMAC key alias loaded into
/// <see cref="ConfidentialTenantKeyRing"/>. Raw key text is decoded into temporary buffers and
/// zeroized immediately after ring registration.
/// </summary>
internal sealed class ConfidentialTenantKeyEntryOptions
{
    /// <summary>
    /// Gets or sets the tenant-unique key alias identifier.
    /// </summary>
    internal string? KeyAliasId { get; set; }

    /// <summary>
    /// Gets or sets the base64-encoded 256-bit HMAC key material.
    /// </summary>
    internal string? KeyBase64 { get; set; }

    /// <summary>
    /// Gets or sets the hex-encoded 256-bit HMAC key material.
    /// </summary>
    internal string? KeyHex { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC activation timestamp.
    /// </summary>
    internal DateTimeOffset? ActivatedAt { get; set; }

    /// <summary>
    /// Gets or sets the optional UTC expiration timestamp.
    /// </summary>
    internal DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>
    /// Gets or sets whether this key entry is the tenant's active key.
    /// </summary>
    internal bool IsActive { get; set; }

    /// <summary>
    /// Returns a metadata-only diagnostic label without key material.
    /// </summary>
    /// <returns>A fixed non-disclosing label.</returns>
    public override string ToString() => nameof(ConfidentialTenantKeyEntryOptions);
}
