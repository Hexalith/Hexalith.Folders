using System.Globalization;
using System.Security.Cryptography;

using Microsoft.Extensions.Configuration;

namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Fail-closed loader that populates a <see cref="ConfidentialTenantKeyRing"/> from configuration
/// (<c>Folders:Confidentiality:Tenants:{tenantId}</c>), validating 256-bit key lengths, rejecting the
/// reserved <c>system</c> tenant, zeroizing temporary key buffers in <c>finally</c> blocks, and never
/// echoing key bytes or raw configuration values on failure.
/// </summary>
internal static class ConfigurationConfidentialTenantKeyLoader
{
    private const string DefaultActiveKeyAliasId = "k_active_v1";
    private static readonly Lock TenantLoadGate = new();

    /// <summary>
    /// Loads all configured tenant keys from <paramref name="configuration"/> into a new
    /// <see cref="ConfidentialTenantKeyRing"/>. Fails closed if any tenant key entry is malformed.
    /// </summary>
    /// <param name="configuration">The application configuration source.</param>
    /// <param name="loadedAt">The deterministic UTC load timestamp used as default activation time.</param>
    /// <returns>A populated <see cref="ConfidentialTenantKeyRing"/>.</returns>
    internal static ConfidentialTenantKeyRing LoadKeyRing(
        IConfiguration configuration,
        DateTimeOffset loadedAt)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        ConfidentialTenantKeyRing keyRing = new();
        try
        {
            IConfigurationSection tenantsSection = configuration
                .GetSection(ConfidentialTenantKeyRingOptions.SectionName)
                .GetSection(ConfidentialTenantKeyRingOptions.TenantsSectionKey);

            foreach (IConfigurationSection tenantSection in tenantsSection.GetChildren())
            {
                string tenantId = tenantSection.Key;
                List<ConfidentialTenantKeyEntryOptions> entries = ReadTenantEntries(tenantSection);
                if (entries.Count == 0)
                {
                    continue;
                }

                RegisterTenantKeys(keyRing, tenantId, entries, loadedAt);
            }

            return keyRing;
        }
        catch
        {
            keyRing.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Attempts to load configured keys for a single <paramref name="tenantId"/> into <paramref name="keyRing"/>.
    /// Returns <see langword="false"/> without mutating the ring if the tenant has invalid key configuration.
    /// </summary>
    /// <param name="configuration">The application configuration source.</param>
    /// <param name="keyRing">The target tenant key ring.</param>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <param name="loadedAt">The deterministic UTC load timestamp.</param>
    /// <returns><see langword="true"/> if at least one valid active key is present or loaded for the tenant; otherwise <see langword="false"/>.</returns>
    internal static bool TryEnsureTenantLoaded(
        IConfiguration configuration,
        ConfidentialTenantKeyRing keyRing,
        string tenantId,
        DateTimeOffset loadedAt)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(keyRing);

        if (string.IsNullOrWhiteSpace(tenantId)
            || string.Equals(tenantId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (keyRing.GetActiveKeyAliasId(tenantId, loadedAt) is not null)
        {
            return true;
        }

        lock (TenantLoadGate)
        {
            if (keyRing.GetActiveKeyAliasId(tenantId, loadedAt) is not null)
            {
                return true;
            }

            IConfigurationSection? tenantSection = FindOrdinalTenantSection(
                configuration
                    .GetSection(ConfidentialTenantKeyRingOptions.SectionName)
                    .GetSection(ConfidentialTenantKeyRingOptions.TenantsSectionKey),
                tenantId);

            if (tenantSection is null)
            {
                return false;
            }

            try
            {
                List<ConfidentialTenantKeyEntryOptions> entries = ReadTenantEntries(tenantSection);
                if (entries.Count == 0)
                {
                    return false;
                }

                RegisterTenantKeys(keyRing, tenantId, entries, loadedAt);
                return keyRing.GetActiveKeyAliasId(tenantId, loadedAt) is not null;
            }
            catch (InvalidOperationException)
            {
                return keyRing.GetActiveKeyAliasId(tenantId, loadedAt) is not null;
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Registers an ordered list of key entries for a single tenant, placing overlap keys first and
    /// ending with the single active key.
    /// </summary>
    /// <param name="keyRing">The target key ring.</param>
    /// <param name="tenantId">The authoritative canonical managed tenant identifier.</param>
    /// <param name="entries">The configured key entries for the tenant.</param>
    /// <param name="loadedAt">The default activation timestamp when omitted on an entry.</param>
    internal static void RegisterTenantKeys(
        ConfidentialTenantKeyRing keyRing,
        string tenantId,
        IReadOnlyList<ConfidentialTenantKeyEntryOptions> entries,
        DateTimeOffset loadedAt)
    {
        ArgumentNullException.ThrowIfNull(keyRing);
        ArgumentNullException.ThrowIfNull(entries);
        ConfidentialAliasStoreSnapshot.ValidateTenantId(tenantId);

        if (entries.Count == 0)
        {
            return;
        }

        List<ConfidentialTenantKeyEntryOptions> overlapEntries = [];
        ConfidentialTenantKeyEntryOptions? activeEntry = null;

        foreach (ConfidentialTenantKeyEntryOptions entry in entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.KeyAliasId))
            {
                throw new InvalidOperationException("Confidential tenant key entry requires a non-empty key alias identifier.");
            }

            if (entry.IsActive)
            {
                if (activeEntry is not null)
                {
                    throw new InvalidOperationException("Confidential tenant key configuration must specify at most one active key.");
                }

                activeEntry = entry;
            }
            else
            {
                overlapEntries.Add(entry);
            }
        }

        if (activeEntry is null)
        {
            if (overlapEntries.Count == 1)
            {
                activeEntry = overlapEntries[0];
                overlapEntries.Clear();
            }
            else
            {
                throw new InvalidOperationException("Confidential tenant key configuration with multiple keys must designate one active key.");
            }
        }

        overlapEntries.Sort(static (left, right) =>
        {
            DateTimeOffset leftTime = left.ActivatedAt ?? DateTimeOffset.MinValue;
            DateTimeOffset rightTime = right.ActivatedAt ?? DateTimeOffset.MinValue;
            int timeCompare = leftTime.CompareTo(rightTime);
            return timeCompare != 0
                ? timeCompare
                : string.Compare(left.KeyAliasId, right.KeyAliasId, StringComparison.Ordinal);
        });

        List<ConfidentialTenantKeyEntryOptions> ordered = [.. overlapEntries, activeEntry];
        bool initialized = keyRing.GetActiveKeyAliasId(tenantId, loadedAt) is not null;

        foreach (ConfidentialTenantKeyEntryOptions entry in ordered)
        {
            byte[] keyBuffer = Decode256BitKey(entry);
            try
            {
                DateTimeOffset activatedAt = entry.ActivatedAt ?? loadedAt;
                if (!initialized)
                {
                    keyRing.RegisterInitialActiveKey(tenantId, entry.KeyAliasId!.Trim(), keyBuffer, activatedAt, entry.ExpiresAt);
                    initialized = true;
                }
                else
                {
                    keyRing.RotateActiveKey(tenantId, entry.KeyAliasId!.Trim(), keyBuffer, activatedAt, entry.ExpiresAt);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(keyBuffer);
            }
        }
    }

    private static List<ConfidentialTenantKeyEntryOptions> ReadTenantEntries(IConfigurationSection tenantSection)
    {
        List<ConfidentialTenantKeyEntryOptions> entries = [];

        IConfigurationSection keysSection = tenantSection.GetSection(ConfidentialTenantKeyRingOptions.KeysSectionKey);
        if (keysSection.Exists())
        {
            foreach (IConfigurationSection child in keysSection.GetChildren())
            {
                entries.Add(new ConfidentialTenantKeyEntryOptions
                {
                    KeyAliasId = child["KeyAliasId"],
                    KeyBase64 = child["KeyBase64"],
                    KeyHex = child["KeyHex"],
                    ActivatedAt = ParseOptionalTimestamp(child["ActivatedAt"]),
                    ExpiresAt = ParseOptionalTimestamp(child["ExpiresAt"]),
                    IsActive = ParseOptionalBool(child["IsActive"]),
                });
            }
        }

        string? shorthandBase64 = tenantSection[ConfidentialTenantKeyRingOptions.ActiveKeyBase64Key];
        string? shorthandHex = tenantSection[ConfidentialTenantKeyRingOptions.ActiveKeyHexKey];
        if (!string.IsNullOrWhiteSpace(shorthandBase64) || !string.IsNullOrWhiteSpace(shorthandHex))
        {
            string aliasId = tenantSection[ConfidentialTenantKeyRingOptions.ActiveKeyAliasIdKey] ?? DefaultActiveKeyAliasId;
            entries.Add(new ConfidentialTenantKeyEntryOptions
            {
                KeyAliasId = aliasId,
                KeyBase64 = shorthandBase64,
                KeyHex = shorthandHex,
                ExpiresAt = ParseOptionalTimestamp(tenantSection[ConfidentialTenantKeyRingOptions.ActiveKeyExpiresAtKey]),
                IsActive = true,
            });
        }

        return entries;
    }

    private static byte[] Decode256BitKey(ConfidentialTenantKeyEntryOptions entry)
    {
        bool hasBase64 = !string.IsNullOrWhiteSpace(entry.KeyBase64);
        bool hasHex = !string.IsNullOrWhiteSpace(entry.KeyHex);

        if (hasBase64 == hasHex)
        {
            throw new InvalidOperationException("Confidential tenant key entry must specify exactly one of KeyBase64 or KeyHex.");
        }

        byte[] decoded;
        try
        {
            decoded = hasBase64
                ? Convert.FromBase64String(entry.KeyBase64!.Trim())
                : Convert.FromHexString(entry.KeyHex!.Trim());
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("Confidential tenant key material is not validly encoded.");
        }

        if (decoded.Length != SHA256.HashSizeInBytes)
        {
            CryptographicOperations.ZeroMemory(decoded);
            throw new InvalidOperationException("Confidential tenant key material must be exactly 256 bits.");
        }

        return decoded;
    }

    private static DateTimeOffset? ParseOptionalTimestamp(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            raw.Trim(),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out DateTimeOffset parsed)
            ? parsed
            : throw new InvalidOperationException("Confidential tenant key timestamp is invalid.");
    }

    private static bool ParseOptionalBool(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return bool.TryParse(raw.Trim(), out bool parsed)
            ? parsed
            : throw new InvalidOperationException("Confidential tenant key active flag is invalid.");
    }

    private static IConfigurationSection? FindOrdinalTenantSection(IConfigurationSection tenantsSection, string tenantId)
    {
        foreach (IConfigurationSection child in tenantsSection.GetChildren())
        {
            if (string.Equals(child.Key, tenantId, StringComparison.Ordinal))
            {
                return child;
            }
        }

        return null;
    }
}
