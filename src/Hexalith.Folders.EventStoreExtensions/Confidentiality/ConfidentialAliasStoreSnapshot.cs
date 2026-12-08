using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Tenant-scoped, strictly token-only durable snapshot persisted via <c>IReadModelStore</c>
/// for confidential alias correlation, bindings, and key-alias lease/retry windows.
/// Contains zero cleartext operational values and zero raw HMAC key bytes.
/// </summary>
/// <param name="SchemaVersion">The snapshot schema version (must be <c>1</c>).</param>
/// <param name="TenantId">The authoritative canonical managed tenant identifier.</param>
/// <param name="Bindings">Canonical token bindings for the tenant.</param>
/// <param name="Aliases">Key-alias lookup entries for the tenant.</param>
/// <param name="Windows">Lease and retry windows for the tenant's key aliases.</param>
internal sealed record ConfidentialAliasStoreSnapshot(
    int SchemaVersion,
    string TenantId,
    IReadOnlyList<ConfidentialAliasBindingRecord> Bindings,
    IReadOnlyList<ConfidentialAliasEntryRecord> Aliases,
    IReadOnlyList<ConfidentialAliasWindowRecord> Windows)
{
    /// <summary>
    /// Current durable snapshot schema version.
    /// </summary>
    internal const int CurrentSchemaVersion = 1;

    /// <summary>
    /// Creates an empty validated snapshot for <paramref name="tenantId"/>.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical managed tenant identifier.</param>
    /// <returns>An empty snapshot.</returns>
    internal static ConfidentialAliasStoreSnapshot Empty(string tenantId)
    {
        ValidateTenantId(tenantId);
        return new(CurrentSchemaVersion, tenantId, [], [], []);
    }

    /// <summary>
    /// Validates that <paramref name="tenantId"/> is a non-empty, trimmed, non-reserved tenant identifier.
    /// </summary>
    /// <param name="tenantId">The candidate tenant identifier.</param>
    internal static void ValidateTenantId(string tenantId)
    {
        if (string.IsNullOrWhiteSpace(tenantId)
            || !string.Equals(tenantId, tenantId.Trim(), StringComparison.Ordinal)
            || string.Equals(tenantId, "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("A valid non-system managed tenant identifier is required.", nameof(tenantId));
        }

        foreach (char ch in tenantId)
        {
            if (char.IsControl(ch))
            {
                throw new ArgumentException("Tenant identifier must not contain control characters.", nameof(tenantId));
            }
        }
    }

    /// <summary>
    /// Verifies that every persisted binding, alias, and window in this snapshot belongs to
    /// <paramref name="expectedTenantId"/> and contains strictly valid canonical <c>pd8_v1_</c> tokens.
    /// </summary>
    /// <param name="expectedTenantId">The expected authoritative tenant identifier.</param>
    internal void ValidateTokenOnly(string expectedTenantId)
    {
        ValidateTenantId(expectedTenantId);

        if (SchemaVersion != CurrentSchemaVersion
            || !string.Equals(TenantId, expectedTenantId, StringComparison.Ordinal)
            || Bindings is null
            || Aliases is null
            || Windows is null)
        {
            throw new InvalidOperationException("Persisted confidential alias snapshot failed scope or schema validation.");
        }

        foreach (ConfidentialAliasBindingRecord binding in Bindings)
        {
            if (binding is null
                || string.IsNullOrWhiteSpace(binding.FieldId)
                || !ConfidentialCorrelationToken.TryParse(binding.CanonicalToken, out _)
                || !Enum.IsDefined(binding.State))
            {
                throw new InvalidOperationException("Persisted confidential alias binding failed token-only validation.");
            }
        }

        foreach (ConfidentialAliasEntryRecord alias in Aliases)
        {
            if (alias is null
                || string.IsNullOrWhiteSpace(alias.FieldId)
                || string.IsNullOrWhiteSpace(alias.KeyAliasId)
                || !ConfidentialCorrelationToken.TryParse(alias.LookupToken, out _)
                || !ConfidentialCorrelationToken.TryParse(alias.CanonicalToken, out _))
            {
                throw new InvalidOperationException("Persisted confidential alias entry failed token-only validation.");
            }
        }

        foreach (ConfidentialAliasWindowRecord window in Windows)
        {
            if (window is null
                || string.IsNullOrWhiteSpace(window.KeyAliasId)
                || string.IsNullOrWhiteSpace(window.WindowId)
                || !Enum.IsDefined(window.Kind))
            {
                throw new InvalidOperationException("Persisted confidential operational window failed validation.");
            }
        }
    }

    /// <summary>
    /// Returns a metadata-only diagnostic label without tenant identifiers or token values.
    /// </summary>
    /// <returns>A fixed non-disclosing label.</returns>
    public override string ToString() => nameof(ConfidentialAliasStoreSnapshot);
}
