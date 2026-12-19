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

    /// <summary>Rejects reopened overlaps and records expired fingerprints in the private file validation transaction.</summary>
    internal static void ValidateExpiredOverlaps(
        IConfigurationSection tenant, ConfidentialTenantKeyRing history, DateTimeOffset now)
    {
        Span<byte> fingerprint = stackalloc byte[SHA256.HashSizeInBytes];
        foreach (ConfidentialTenantKeyEntryOptions entry in ReadTenantEntries(tenant))
        {
            if (entry.IsActive)
            {
                continue;
            }

            string alias = entry.KeyAliasId!.Trim();
            if (entry.ExpiresAt is not { } expiry || expiry > now)
            {
                // A sole implicit key may be active. A closed alias cannot become live again.
                if (history.GetKeyState(tenant.Key, alias, now) is not (ConfidentialKeyAliasState.Active or ConfidentialKeyAliasState.Overlap))
                {
                    throw new InvalidOperationException("A closed key alias cannot be reopened.");
                }

                continue;
            }

            byte[] decoded = Decode256BitKey(entry);
            try
            {
                if (entry.ActivatedAt >= expiry)
                {
                    throw new InvalidOperationException("Key expiration must be later than activation time.");
                }

                if (history.FindValidationAlias(tenant.Key, alias) is not { } prior)
                {
                    // Reuse the ring's duplicate-material checks without adding an expired key to the live ring.
                    history.RegisterOverlapKey(tenant.Key, alias, decoded, entry.ActivatedAt ?? DateTimeOffset.MinValue);
                    _ = history.ExpireKeyAlias(tenant.Key, alias, expiry);
                    continue;
                }

                ConfidentialTenantKeyMaterial.ComputeKeyFingerprint(tenant.Key, decoded, fingerprint);
                if (!prior.MatchesKeyFingerprint(fingerprint))
                {
                    throw new InvalidOperationException("Key material changed under an existing alias.");
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(decoded);
                CryptographicOperations.ZeroMemory(fingerprint);
            }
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

        lock (TenantLoadGate)
        {
            string? currentActiveAliasId = keyRing.GetActiveKeyAliasId(tenantId, loadedAt);
            IConfigurationSection? tenantSection = FindOrdinalTenantSection(
                configuration
                    .GetSection(ConfidentialTenantKeyRingOptions.SectionName)
                    .GetSection(ConfidentialTenantKeyRingOptions.TenantsSectionKey),
                tenantId);

            if (tenantSection is null)
            {
                return currentActiveAliasId is not null;
            }

            try
            {
                List<ConfidentialTenantKeyEntryOptions> entries = ReadTenantEntries(tenantSection);
                if (entries.Count == 0)
                {
                    return currentActiveAliasId is not null;
                }

                (ConfidentialTenantKeyEntryOptions activeEntry, List<ConfidentialTenantKeyEntryOptions> liveOverlaps, List<string> expiredOverlapAliases) =
                    PartitionActiveAndLiveOverlapEntries(entries, loadedAt);

                if (activeEntry.ExpiresAt.HasValue && activeEntry.ExpiresAt.Value <= loadedAt)
                {
                    string expiredActiveAliasId = activeEntry.KeyAliasId!.Trim();
                    _ = keyRing.ExpireKeyAlias(tenantId, expiredActiveAliasId, loadedAt);
                    return false;
                }

                string configuredActiveAliasId = activeEntry.KeyAliasId!.Trim();
                bool activeMatches = string.Equals(currentActiveAliasId, configuredActiveAliasId, StringComparison.Ordinal);
                bool activeExpirationMatches = activeMatches
                    && keyRing.GetKeyExpiresAt(tenantId, configuredActiveAliasId) == activeEntry.ExpiresAt;

                HashSet<string> configuredLiveOverlapSet = liveOverlaps
                    .Select(static overlap => overlap.KeyAliasId!.Trim())
                    .ToHashSet(StringComparer.Ordinal);
                HashSet<string> expiredOverlapSet = expiredOverlapAliases.ToHashSet(StringComparer.Ordinal);

                bool hasMissingOrChangedLiveOverlap = liveOverlaps.Any(overlap =>
                {
                    string aliasId = overlap.KeyAliasId!.Trim();
                    ConfidentialKeyAliasState? state = keyRing.GetKeyState(tenantId, aliasId, loadedAt);
                    return state is null
                        || (state == ConfidentialKeyAliasState.Overlap
                            && keyRing.GetKeyExpiresAt(tenantId, aliasId) != overlap.ExpiresAt);
                });

                IReadOnlyList<string> currentlyLiveOverlaps = keyRing.GetLiveOverlapKeyAliasIds(tenantId, loadedAt);
                bool hasStaleLiveOverlap = currentlyLiveOverlaps.Any(aliasId =>
                    !configuredLiveOverlapSet.Contains(aliasId)
                    && !string.Equals(aliasId, configuredActiveAliasId, StringComparison.Ordinal));
                bool hasLiveExpiredOverlap = expiredOverlapSet.Any(aliasId =>
                    keyRing.GetKeyState(tenantId, aliasId, loadedAt) is ConfidentialKeyAliasState.Active or ConfidentialKeyAliasState.Overlap);

                if (activeMatches && activeExpirationMatches && !hasMissingOrChangedLiveOverlap && !hasStaleLiveOverlap && !hasLiveExpiredOverlap)
                {
                    return true;
                }

                SynchronizeTenantKeysLocked(keyRing, tenantId, activeEntry, liveOverlaps, expiredOverlapAliases, loadedAt);
                return string.Equals(keyRing.GetActiveKeyAliasId(tenantId, loadedAt), configuredActiveAliasId, StringComparison.Ordinal);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Registers an ordered list of key entries for a single tenant, skipping already-expired overlap entries
    /// while preserving and activating the single live active key.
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

        (ConfidentialTenantKeyEntryOptions activeEntry, List<ConfidentialTenantKeyEntryOptions> liveOverlaps, List<string> expiredOverlapAliases) =
            PartitionActiveAndLiveOverlapEntries(entries, loadedAt);

        if (activeEntry.ExpiresAt.HasValue && activeEntry.ExpiresAt.Value <= loadedAt)
        {
            throw new ArgumentException("Active confidential tenant key is already expired.", nameof(entries));
        }

        SynchronizeTenantKeysLocked(keyRing, tenantId, activeEntry, liveOverlaps, expiredOverlapAliases, loadedAt);
    }

    private static (ConfidentialTenantKeyEntryOptions ActiveEntry, List<ConfidentialTenantKeyEntryOptions> LiveOverlaps, List<string> ExpiredOverlapAliases)
        PartitionActiveAndLiveOverlapEntries(
            IReadOnlyList<ConfidentialTenantKeyEntryOptions> entries,
            DateTimeOffset loadedAt)
    {
        HashSet<string> aliases = new(StringComparer.Ordinal);
        List<ConfidentialTenantKeyEntryOptions> overlapEntries = [];
        ConfidentialTenantKeyEntryOptions? activeEntry = null;

        foreach (ConfidentialTenantKeyEntryOptions entry in entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.KeyAliasId))
            {
                throw new InvalidOperationException("Confidential tenant key entry requires a non-empty key alias identifier.");
            }

            if (!aliases.Add(entry.KeyAliasId.Trim()))
            {
                throw new InvalidOperationException("Duplicate tenant key alias.");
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

        List<ConfidentialTenantKeyEntryOptions> liveOverlaps = [];
        List<string> expiredOverlapAliases = [];
        foreach (ConfidentialTenantKeyEntryOptions overlap in overlapEntries)
        {
            if (overlap.ExpiresAt.HasValue && overlap.ExpiresAt.Value <= loadedAt)
            {
                // Track already-expired overlap entries so live reloads can expire already-loaded keys without bricking a valid active key.
                expiredOverlapAliases.Add(overlap.KeyAliasId!.Trim());
                continue;
            }

            liveOverlaps.Add(overlap);
        }

        liveOverlaps.Sort(static (left, right) =>
        {
            DateTimeOffset leftTime = left.ActivatedAt ?? DateTimeOffset.MinValue;
            DateTimeOffset rightTime = right.ActivatedAt ?? DateTimeOffset.MinValue;
            int timeCompare = leftTime.CompareTo(rightTime);
            return timeCompare != 0
                ? timeCompare
                : string.Compare(left.KeyAliasId, right.KeyAliasId, StringComparison.Ordinal);
        });

        return (activeEntry, liveOverlaps, expiredOverlapAliases);
    }

    private static void SynchronizeTenantKeysLocked(
        ConfidentialTenantKeyRing keyRing,
        string tenantId,
        ConfidentialTenantKeyEntryOptions activeEntry,
        List<ConfidentialTenantKeyEntryOptions> liveOverlaps,
        List<string> expiredOverlapAliases,
        DateTimeOffset loadedAt)
    {
        HashSet<string> configuredLiveOverlapAliases = new(StringComparer.Ordinal);
        foreach (ConfidentialTenantKeyEntryOptions overlap in liveOverlaps)
        {
            string overlapAliasId = overlap.KeyAliasId!.Trim();
            _ = configuredLiveOverlapAliases.Add(overlapAliasId);

            ConfidentialKeyAliasState? existingState = keyRing.GetKeyState(tenantId, overlapAliasId, loadedAt);
            if (existingState is not null)
            {
                if (existingState == ConfidentialKeyAliasState.Overlap
                    && keyRing.GetKeyExpiresAt(tenantId, overlapAliasId) != overlap.ExpiresAt)
                {
                    _ = keyRing.UpdateKeyExpiration(tenantId, overlapAliasId, overlap.ExpiresAt, loadedAt);
                }

                continue;
            }

            byte[] overlapBuffer = Decode256BitKey(overlap);
            try
            {
                DateTimeOffset activatedAt = overlap.ActivatedAt ?? loadedAt;
                keyRing.RegisterOverlapKey(tenantId, overlapAliasId, overlapBuffer, activatedAt, overlap.ExpiresAt);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(overlapBuffer);
            }
        }

        string activeAliasId = activeEntry.KeyAliasId!.Trim();
        string? currentActiveAliasId = keyRing.GetActiveKeyAliasId(tenantId, loadedAt);
        if (string.Equals(currentActiveAliasId, activeAliasId, StringComparison.Ordinal))
        {
            if (keyRing.GetKeyExpiresAt(tenantId, activeAliasId) != activeEntry.ExpiresAt)
            {
                _ = keyRing.UpdateKeyExpiration(tenantId, activeAliasId, activeEntry.ExpiresAt, loadedAt);
            }
        }
        else
        {
            byte[] activeBuffer = Decode256BitKey(activeEntry);
            try
            {
                DateTimeOffset activatedAt = activeEntry.ActivatedAt ?? loadedAt;
                if (currentActiveAliasId is null)
                {
                    keyRing.RegisterInitialActiveKey(tenantId, activeAliasId, activeBuffer, activatedAt, activeEntry.ExpiresAt);
                }
                else
                {
                    keyRing.RotateActiveKey(tenantId, activeAliasId, activeBuffer, activatedAt, activeEntry.ExpiresAt);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(activeBuffer);
            }

            // If the newly rotated previous active key is now listed in liveOverlaps with an explicit ExpiresAt, sync its expiration too.
            if (currentActiveAliasId is not null)
            {
                ConfidentialTenantKeyEntryOptions? previousConfig = liveOverlaps.FirstOrDefault(entry =>
                    string.Equals(entry.KeyAliasId!.Trim(), currentActiveAliasId, StringComparison.Ordinal));
                if (previousConfig is not null
                    && keyRing.GetKeyExpiresAt(tenantId, currentActiveAliasId) != previousConfig.ExpiresAt)
                {
                    _ = keyRing.UpdateKeyExpiration(tenantId, currentActiveAliasId, previousConfig.ExpiresAt, loadedAt);
                }
            }
        }

        HashSet<string> expiredAliasSet = new(expiredOverlapAliases, StringComparer.Ordinal);
        foreach (string expiredAliasId in expiredAliasSet)
        {
            if (!string.Equals(expiredAliasId, activeAliasId, StringComparison.Ordinal))
            {
                _ = keyRing.ExpireKeyAlias(tenantId, expiredAliasId, loadedAt);
            }
        }

        foreach (string liveOverlapAliasId in keyRing.GetLiveOverlapKeyAliasIds(tenantId, loadedAt))
        {
            if (!configuredLiveOverlapAliases.Contains(liveOverlapAliasId)
                && !expiredAliasSet.Contains(liveOverlapAliasId)
                && !string.Equals(liveOverlapAliasId, activeAliasId, StringComparison.Ordinal))
            {
                _ = keyRing.RemoveKeyAlias(tenantId, liveOverlapAliasId, loadedAt);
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
