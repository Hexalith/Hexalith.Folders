using System.Security.Cryptography;

namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Manages isolated, tenant-scoped 256-bit HMAC key rings with unified read/write synchronization,
/// atomic active-key rotation, and key zeroization.
/// </summary>
internal sealed class ConfidentialTenantKeyRing : IDisposable
{
    private readonly ReaderWriterLockSlim _sync = new(LockRecursionPolicy.NoRecursion);
    private readonly Dictionary<string, Dictionary<string, ConfidentialTenantKeyMaterial>> _keysByTenant = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _activeKeyAliasByTenant = new(StringComparer.Ordinal);
    private int _disposeState;
    private bool _disposed;

    /// <summary>Looks up a fingerprint in the private, serialized validation history, including closed aliases.</summary>
    internal ConfidentialTenantKeyMaterial? FindValidationAlias(string tenant, string alias)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
        return _keysByTenant.GetValueOrDefault(tenant)?.GetValueOrDefault(alias);
    }

    /// <summary>Copies only lifecycle metadata and fingerprints for the next validation.</summary>
    internal ConfidentialTenantKeyRing CopyForValidation() => PreviewTransition(this);

    /// <summary>
    /// Creates an isolated transition preview preserving every prior alias and fingerprint.
    /// Both rings are privately owned by the serialized configuration loader.
    /// </summary>
    internal ConfidentialTenantKeyRing PreviewTransition(ConfidentialTenantKeyRing candidate)
    {
        ConfidentialTenantKeyRing preview = new();
        try
        {
            foreach ((string tenant, Dictionary<string, ConfidentialTenantKeyMaterial> existing) in _keysByTenant)
            {
                candidate._keysByTenant.TryGetValue(tenant, out Dictionary<string, ConfidentialTenantKeyMaterial>? next);
                Dictionary<string, ConfidentialTenantKeyMaterial> copies = new(StringComparer.Ordinal);
                preview._keysByTenant.Add(tenant, copies);
                foreach ((string alias, ConfidentialTenantKeyMaterial previous) in existing)
                {
                    if (next is not null && next.TryGetValue(alias, out ConfidentialTenantKeyMaterial? proposed)
                        && !proposed.MatchesMaterial(previous))
                    {
                        throw new InvalidOperationException("Key material changed under an existing alias.");
                    }

                    copies.Add(alias, previous.CopyForValidation());
                }
            }

            foreach ((string tenant, string? alias) in _activeKeyAliasByTenant)
            {
                preview._activeKeyAliasByTenant.Add(tenant, alias);
            }

            return preview;
        }
        catch
        {
            preview.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Executes an operation while holding the key ring's shared read lock so key-ring snapshots and alias-store
    /// lookups/writes remain serialized against key rotations, expirations, removals, and retirements.
    /// </summary>
    /// <typeparam name="TResult">The return type of the scoped operation.</typeparam>
    /// <param name="action">The operation to execute under the read lock.</param>
    /// <returns>The value produced by <paramref name="action"/>.</returns>
    internal TResult ExecuteWithReadScope<TResult>(Func<TResult> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);

        _sync.EnterReadLock();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return action();
        }
        finally
        {
            _sync.ExitReadLock();
        }
    }

    /// <summary>
    /// Executes an operation while holding the key ring's exclusive write lock so governed retirement checks
    /// and key-ring state transitions execute atomically with respect to all correlations and key mutations.
    /// </summary>
    /// <typeparam name="TResult">The return type of the scoped operation.</typeparam>
    /// <param name="action">The operation to execute under the write lock.</param>
    /// <returns>The value produced by <paramref name="action"/>.</returns>
    internal TResult ExecuteWithWriteScope<TResult>(Func<TResult> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);

        _sync.EnterWriteLock();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return action();
        }
        finally
        {
            _sync.ExitWriteLock();
        }
    }

    /// <summary>
    /// Registers the initial active 256-bit key for a tenant, or replaces an expired/removed prior active key.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The tenant-unique key alias identifier.</param>
    /// <param name="keyBytes">The 256-bit key bytes to copy into ring-owned storage.</param>
    /// <param name="activatedAt">The deterministic UTC activation timestamp.</param>
    /// <param name="expiresAt">Optional expiration timestamp strictly later than <paramref name="activatedAt"/>.</param>
    internal void RegisterInitialActiveKey(
        string tenantId,
        string keyAliasId,
        ReadOnlySpan<byte> keyBytes,
        DateTimeOffset activatedAt,
        DateTimeOffset? expiresAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        ValidateKeyBytesAndExpiration(keyBytes, activatedAt, expiresAt);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);

        byte[] candidateFingerprint = new byte[SHA256.HashSizeInBytes];
        try
        {
            ConfidentialTenantKeyMaterial.ComputeKeyFingerprint(tenantId, keyBytes, candidateFingerprint);

            _sync.EnterWriteLock();
            try
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (_keysByTenant.TryGetValue(tenantId, out Dictionary<string, ConfidentialTenantKeyMaterial>? existingKeys))
                {
                    if (_activeKeyAliasByTenant.TryGetValue(tenantId, out string? currentActive)
                        && currentActive is not null
                        && existingKeys.TryGetValue(currentActive, out ConfidentialTenantKeyMaterial? activeMaterial))
                    {
                        if (activeMaterial.RefreshAndGetState(activatedAt) == ConfidentialKeyAliasState.Active)
                        {
                            throw new InvalidOperationException("Tenant already has an active key; use key rotation instead.");
                        }

                        _activeKeyAliasByTenant[tenantId] = null;
                    }

                    EnsureNoDuplicateAliasOrMaterialLocked(existingKeys, keyAliasId, candidateFingerprint);
                }
                else
                {
                    existingKeys = new Dictionary<string, ConfidentialTenantKeyMaterial>(StringComparer.Ordinal);
                    _keysByTenant[tenantId] = existingKeys;
                }

                ConfidentialTenantKeyMaterial material = new(tenantId, keyAliasId, keyBytes, activatedAt, expiresAt);
                existingKeys[keyAliasId] = material;
                _activeKeyAliasByTenant[tenantId] = keyAliasId;
            }
            finally
            {
                _sync.ExitWriteLock();
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(candidateFingerprint);
        }
    }

    /// <summary>
    /// Atomically rotates a tenant's active key to a new key alias and moves the previous active key into overlap.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="newKeyAliasId">The new tenant-unique key alias identifier.</param>
    /// <param name="newKeyBytes">The new 256-bit key material.</param>
    /// <param name="rotatedAt">The deterministic UTC rotation timestamp.</param>
    /// <param name="expiresAt">Optional expiration timestamp strictly later than <paramref name="rotatedAt"/>.</param>
    internal void RotateActiveKey(
        string tenantId,
        string newKeyAliasId,
        ReadOnlySpan<byte> newKeyBytes,
        DateTimeOffset rotatedAt,
        DateTimeOffset? expiresAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(newKeyAliasId);
        ValidateKeyBytesAndExpiration(newKeyBytes, rotatedAt, expiresAt);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);

        byte[] candidateFingerprint = new byte[SHA256.HashSizeInBytes];
        try
        {
            ConfidentialTenantKeyMaterial.ComputeKeyFingerprint(tenantId, newKeyBytes, candidateFingerprint);

            _sync.EnterWriteLock();
            try
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (!_keysByTenant.TryGetValue(tenantId, out Dictionary<string, ConfidentialTenantKeyMaterial>? tenantKeys)
                    || tenantKeys.Count == 0)
                {
                    throw new InvalidOperationException("Cannot rotate key for a tenant without an initialized key ring.");
                }

                EnsureNoDuplicateAliasOrMaterialLocked(tenantKeys, newKeyAliasId, candidateFingerprint);

                ConfidentialTenantKeyMaterial newMaterial = new(tenantId, newKeyAliasId, newKeyBytes, rotatedAt, expiresAt);

                if (_activeKeyAliasByTenant.TryGetValue(tenantId, out string? previousActiveId)
                    && previousActiveId is not null
                    && tenantKeys.TryGetValue(previousActiveId, out ConfidentialTenantKeyMaterial? previousActive))
                {
                    ConfidentialKeyAliasState previousState = previousActive.RefreshAndGetState(rotatedAt);
                    if (previousState == ConfidentialKeyAliasState.Active)
                    {
                        previousActive.TransitionToOverlap();
                    }
                }

                tenantKeys[newKeyAliasId] = newMaterial;
                _activeKeyAliasByTenant[tenantId] = newKeyAliasId;
            }
            finally
            {
                _sync.ExitWriteLock();
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(candidateFingerprint);
        }
    }

    /// <summary>
    /// Registers an additional live overlap 256-bit key for a tenant without changing the current active key.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The tenant-unique overlap key alias identifier.</param>
    /// <param name="keyBytes">The 256-bit overlap key material.</param>
    /// <param name="activatedAt">The deterministic UTC activation timestamp.</param>
    /// <param name="expiresAt">Optional expiration timestamp strictly later than <paramref name="activatedAt"/>.</param>
    internal void RegisterOverlapKey(
        string tenantId,
        string keyAliasId,
        ReadOnlySpan<byte> keyBytes,
        DateTimeOffset activatedAt,
        DateTimeOffset? expiresAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        ValidateKeyBytesAndExpiration(keyBytes, activatedAt, expiresAt);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);

        byte[] candidateFingerprint = new byte[SHA256.HashSizeInBytes];
        try
        {
            ConfidentialTenantKeyMaterial.ComputeKeyFingerprint(tenantId, keyBytes, candidateFingerprint);

            _sync.EnterWriteLock();
            try
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (!_keysByTenant.TryGetValue(tenantId, out Dictionary<string, ConfidentialTenantKeyMaterial>? tenantKeys))
                {
                    tenantKeys = new Dictionary<string, ConfidentialTenantKeyMaterial>(StringComparer.Ordinal);
                    _keysByTenant[tenantId] = tenantKeys;
                }

                EnsureNoDuplicateAliasOrMaterialLocked(tenantKeys, keyAliasId, candidateFingerprint);

                ConfidentialTenantKeyMaterial overlapMaterial = new(tenantId, keyAliasId, keyBytes, activatedAt, expiresAt);
                overlapMaterial.TransitionToOverlap();
                tenantKeys[keyAliasId] = overlapMaterial;
            }
            finally
            {
                _sync.ExitWriteLock();
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(candidateFingerprint);
        }
    }

    /// <summary>
    /// Captures an atomic evaluation snapshot of a tenant's active and overlap keys as of <paramref name="asOf"/>.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="asOf">The deterministic evaluation timestamp.</param>
    /// <returns>
    /// A consistent tuple containing the active key (if any), live overlap keys, whether any key alias is expired or removed,
    /// and the exact count of active keys observed in the snapshot (always 0 or 1).
    /// </returns>
    internal (
        ConfidentialTenantKeyMaterial? ActiveKey,
        IReadOnlyList<ConfidentialTenantKeyMaterial> OverlapKeys,
        bool HasExpiredOrRemovedKeys,
        int ObservedActiveKeyCount) GetEvaluationSnapshot(string tenantId, DateTimeOffset asOf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return ExecuteWithReadScope(() => GetEvaluationSnapshotLocked(tenantId, asOf));
    }

    /// <summary>
    /// Captures an evaluation snapshot while the caller already holds the key ring's read or write scope lock.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="asOf">The deterministic evaluation timestamp.</param>
    /// <returns>A consistent evaluation snapshot tuple.</returns>
    internal (
        ConfidentialTenantKeyMaterial? ActiveKey,
        IReadOnlyList<ConfidentialTenantKeyMaterial> OverlapKeys,
        bool HasExpiredOrRemovedKeys,
        int ObservedActiveKeyCount) GetEvaluationSnapshotLocked(string tenantId, DateTimeOffset asOf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        EnsureReadOrWriteLockHeld();

        if (!_keysByTenant.TryGetValue(tenantId, out Dictionary<string, ConfidentialTenantKeyMaterial>? tenantKeys))
        {
            return (null, [], false, 0);
        }

        ConfidentialTenantKeyMaterial? activeKey = null;
        List<ConfidentialTenantKeyMaterial> overlapKeys = [];
        bool hasExpiredOrRemoved = false;
        int activeCount = 0;

        foreach (ConfidentialTenantKeyMaterial key in tenantKeys.Values)
        {
            ConfidentialKeyAliasState state = key.RefreshAndGetState(asOf);
            switch (state)
            {
                case ConfidentialKeyAliasState.Active:
                    activeKey = key;
                    activeCount++;
                    break;
                case ConfidentialKeyAliasState.Overlap:
                    overlapKeys.Add(key);
                    break;
                case ConfidentialKeyAliasState.Expired:
                case ConfidentialKeyAliasState.Removed:
                    hasExpiredOrRemoved = true;
                    break;
                case ConfidentialKeyAliasState.Retired:
                    break;
                default:
                    throw new InvalidOperationException("Unsupported key alias state.");
            }
        }

        overlapKeys.Sort(static (left, right) =>
        {
            int activatedOrder = right.ActivatedAt.CompareTo(left.ActivatedAt);
            return activatedOrder != 0
                ? activatedOrder
                : string.Compare(left.KeyAliasId, right.KeyAliasId, StringComparison.Ordinal);
        });

        return (activeKey, overlapKeys, hasExpiredOrRemoved, activeCount);
    }

    /// <summary>
    /// Gets the current active key alias identifier for a tenant at <paramref name="asOf"/>, or <see langword="null"/> if none is active.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="asOf">The deterministic evaluation timestamp.</param>
    /// <returns>The active key alias identifier, or <see langword="null"/>.</returns>
    internal string? GetActiveKeyAliasId(string tenantId, DateTimeOffset asOf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return ExecuteWithReadScope(() => GetActiveKeyAliasIdLocked(tenantId, asOf));
    }

    /// <summary>
    /// Gets the current active key alias identifier while the caller already holds the key ring's read or write scope lock.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="asOf">The deterministic evaluation timestamp.</param>
    /// <returns>The active key alias identifier, or <see langword="null"/>.</returns>
    internal string? GetActiveKeyAliasIdLocked(string tenantId, DateTimeOffset asOf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        EnsureReadOrWriteLockHeld();

        if (!_activeKeyAliasByTenant.TryGetValue(tenantId, out string? activeId)
            || activeId is null
            || !_keysByTenant.TryGetValue(tenantId, out Dictionary<string, ConfidentialTenantKeyMaterial>? tenantKeys)
            || !tenantKeys.TryGetValue(activeId, out ConfidentialTenantKeyMaterial? activeMaterial))
        {
            return null;
        }

        return activeMaterial.RefreshAndGetState(asOf) == ConfidentialKeyAliasState.Active
            ? activeId
            : null;
    }

    /// <summary>
    /// Gets the lifecycle state of a specific tenant key alias as of <paramref name="asOf"/>.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The key alias identifier.</param>
    /// <param name="asOf">The deterministic evaluation timestamp.</param>
    /// <returns>The key alias state, or <see langword="null"/> if not found.</returns>
    internal ConfidentialKeyAliasState? GetKeyState(string tenantId, string keyAliasId, DateTimeOffset asOf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        return ExecuteWithReadScope(() => GetKeyStateLocked(tenantId, keyAliasId, asOf));
    }

    /// <summary>
    /// Gets the lifecycle state of a specific tenant key alias while the caller already holds the key ring's read or write scope lock.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The key alias identifier.</param>
    /// <param name="asOf">The deterministic evaluation timestamp.</param>
    /// <returns>The key alias state, or <see langword="null"/> if not found.</returns>
    internal ConfidentialKeyAliasState? GetKeyStateLocked(string tenantId, string keyAliasId, DateTimeOffset asOf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        EnsureReadOrWriteLockHeld();

        if (!_keysByTenant.TryGetValue(tenantId, out Dictionary<string, ConfidentialTenantKeyMaterial>? tenantKeys)
            || !tenantKeys.TryGetValue(keyAliasId, out ConfidentialTenantKeyMaterial? material))
        {
            return null;
        }

        return material.RefreshAndGetState(asOf);
    }

    /// <summary>
    /// Gets the configured expiration timestamp of a specific tenant key alias, if present.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The key alias identifier.</param>
    /// <returns>The key alias expiration timestamp, or <see langword="null"/> if absent or non-expiring.</returns>
    internal DateTimeOffset? GetKeyExpiresAt(string tenantId, string keyAliasId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        return ExecuteWithReadScope(() =>
            _keysByTenant.TryGetValue(tenantId, out Dictionary<string, ConfidentialTenantKeyMaterial>? tenantKeys)
            && tenantKeys.TryGetValue(keyAliasId, out ConfidentialTenantKeyMaterial? material)
                ? material.ExpiresAt
                : null);
    }

    /// <summary>
    /// Gets the alias identifiers of all currently live overlap keys for a tenant as of <paramref name="asOf"/>.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="asOf">The deterministic evaluation timestamp.</param>
    /// <returns>The ordered list of live overlap key alias identifiers.</returns>
    internal IReadOnlyList<string> GetLiveOverlapKeyAliasIds(string tenantId, DateTimeOffset asOf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return ExecuteWithReadScope(() =>
        {
            if (!_keysByTenant.TryGetValue(tenantId, out Dictionary<string, ConfidentialTenantKeyMaterial>? tenantKeys))
            {
                return Array.Empty<string>();
            }

            List<string> overlapAliases = [];
            foreach (ConfidentialTenantKeyMaterial material in tenantKeys.Values)
            {
                if (material.RefreshAndGetState(asOf) == ConfidentialKeyAliasState.Overlap)
                {
                    overlapAliases.Add(material.KeyAliasId);
                }
            }

            overlapAliases.Sort(StringComparer.Ordinal);
            return (IReadOnlyList<string>)overlapAliases;
        });
    }

    /// <summary>
    /// Updates the optional expiration timestamp on an already-loaded live tenant key alias and evaluates expiration as of <paramref name="asOf"/>.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The key alias identifier.</param>
    /// <param name="expiresAt">The updated optional expiration timestamp.</param>
    /// <param name="asOf">The deterministic evaluation timestamp.</param>
    /// <returns><see langword="true"/> if the live key alias was updated; otherwise <see langword="false"/>.</returns>
    internal bool UpdateKeyExpiration(string tenantId, string keyAliasId, DateTimeOffset? expiresAt, DateTimeOffset asOf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        return ExecuteWithWriteScope(() =>
        {
            if (!_keysByTenant.TryGetValue(tenantId, out Dictionary<string, ConfidentialTenantKeyMaterial>? tenantKeys)
                || !tenantKeys.TryGetValue(keyAliasId, out ConfidentialTenantKeyMaterial? material))
            {
                return false;
            }

            bool updated = material.UpdateExpiresAt(expiresAt, asOf);
            if (updated
                && material.RefreshAndGetState(asOf) == ConfidentialKeyAliasState.Expired
                && _activeKeyAliasByTenant.TryGetValue(tenantId, out string? activeId)
                && string.Equals(activeId, keyAliasId, StringComparison.Ordinal))
            {
                _activeKeyAliasByTenant[tenantId] = null;
            }

            return updated;
        });
    }

    /// <summary>
    /// Sweeps all keys for a tenant against <paramref name="asOf"/> and zeroes any newly expired keys.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="asOf">The deterministic evaluation timestamp.</param>
    /// <returns>The number of keys currently in the <see cref="ConfidentialKeyAliasState.Expired"/> state for the tenant.</returns>
    internal int ExpireKeysAsOf(string tenantId, DateTimeOffset asOf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return ExecuteWithWriteScope(() =>
        {
            if (!_keysByTenant.TryGetValue(tenantId, out Dictionary<string, ConfidentialTenantKeyMaterial>? tenantKeys))
            {
                return 0;
            }

            int expiredCount = 0;
            foreach (ConfidentialTenantKeyMaterial material in tenantKeys.Values)
            {
                if (material.RefreshAndGetState(asOf) == ConfidentialKeyAliasState.Expired)
                {
                    expiredCount++;
                    if (_activeKeyAliasByTenant.TryGetValue(tenantId, out string? activeId)
                        && string.Equals(activeId, material.KeyAliasId, StringComparison.Ordinal))
                    {
                        _activeKeyAliasByTenant[tenantId] = null;
                    }
                }
            }

            return expiredCount;
        });
    }

    /// <summary>
    /// Explicitly expires a live tenant key alias and immediately zeroes its key bytes.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The key alias identifier to expire.</param>
    /// <param name="expiredAt">The expiration timestamp.</param>
    /// <returns><see langword="true"/> if the key alias transitioned to <see cref="ConfidentialKeyAliasState.Expired"/>; otherwise <see langword="false"/>.</returns>
    internal bool ExpireKeyAlias(string tenantId, string keyAliasId, DateTimeOffset expiredAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        return ExecuteWithWriteScope(() =>
        {
            if (!_keysByTenant.TryGetValue(tenantId, out Dictionary<string, ConfidentialTenantKeyMaterial>? tenantKeys)
                || !tenantKeys.TryGetValue(keyAliasId, out ConfidentialTenantKeyMaterial? material))
            {
                return false;
            }

            bool transitioned = material.MarkExpired(expiredAt);
            if (transitioned
                && _activeKeyAliasByTenant.TryGetValue(tenantId, out string? activeId)
                && string.Equals(activeId, keyAliasId, StringComparison.Ordinal))
            {
                _activeKeyAliasByTenant[tenantId] = null;
            }

            return transitioned;
        });
    }

    /// <summary>
    /// Explicitly removes a live tenant key alias and immediately zeroes its key bytes.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The key alias identifier to remove.</param>
    /// <param name="removedAt">The removal timestamp.</param>
    /// <returns><see langword="true"/> if the key alias transitioned to <see cref="ConfidentialKeyAliasState.Removed"/>; otherwise <see langword="false"/>.</returns>
    internal bool RemoveKeyAlias(string tenantId, string keyAliasId, DateTimeOffset removedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        return ExecuteWithWriteScope(() =>
        {
            if (!_keysByTenant.TryGetValue(tenantId, out Dictionary<string, ConfidentialTenantKeyMaterial>? tenantKeys)
                || !tenantKeys.TryGetValue(keyAliasId, out ConfidentialTenantKeyMaterial? material))
            {
                return false;
            }

            bool transitioned = material.MarkRemoved(removedAt);
            if (transitioned
                && _activeKeyAliasByTenant.TryGetValue(tenantId, out string? activeId)
                && string.Equals(activeId, keyAliasId, StringComparison.Ordinal))
            {
                _activeKeyAliasByTenant[tenantId] = null;
            }

            return transitioned;
        });
    }

    /// <summary>
    /// Marks an overlap key alias retired and zeroes its key material. Never overwrites active, expired, or removed keys.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The key alias identifier to retire.</param>
    /// <param name="retiredAt">The retirement timestamp.</param>
    /// <returns><see langword="true"/> if the key alias transitioned from <see cref="ConfidentialKeyAliasState.Overlap"/> to <see cref="ConfidentialKeyAliasState.Retired"/>; otherwise <see langword="false"/>.</returns>
    internal bool TryMarkKeyRetired(string tenantId, string keyAliasId, DateTimeOffset retiredAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        return ExecuteWithWriteScope(() => TryMarkKeyRetiredLocked(tenantId, keyAliasId, retiredAt));
    }

    /// <summary>
    /// Marks an overlap key alias retired while the caller already holds the key ring's exclusive write scope lock.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The key alias identifier to retire.</param>
    /// <param name="retiredAt">The retirement timestamp.</param>
    /// <returns><see langword="true"/> if the key alias transitioned from <see cref="ConfidentialKeyAliasState.Overlap"/> to <see cref="ConfidentialKeyAliasState.Retired"/>; otherwise <see langword="false"/>.</returns>
    internal bool TryMarkKeyRetiredLocked(string tenantId, string keyAliasId, DateTimeOffset retiredAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        EnsureWriteLockHeld();

        if (!_keysByTenant.TryGetValue(tenantId, out Dictionary<string, ConfidentialTenantKeyMaterial>? tenantKeys)
            || !tenantKeys.TryGetValue(keyAliasId, out ConfidentialTenantKeyMaterial? material))
        {
            return false;
        }

        return material.MarkRetired(retiredAt);
    }

    /// <summary>
    /// Checks whether the owned key buffer for a tenant key alias has been zeroized.
    /// Safe to inspect both before and after <see cref="Dispose"/>.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The key alias identifier.</param>
    /// <returns><see langword="true"/> if the key exists and its buffer is zeroized; otherwise <see langword="false"/>.</returns>
    internal bool IsKeyMaterialZeroed(string tenantId, string keyAliasId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);

        if (Volatile.Read(ref _disposed))
        {
            return _keysByTenant.TryGetValue(tenantId, out Dictionary<string, ConfidentialTenantKeyMaterial>? disposedTenantKeys)
                && disposedTenantKeys.TryGetValue(keyAliasId, out ConfidentialTenantKeyMaterial? disposedMaterial)
                && disposedMaterial.IsKeyMaterialZeroed();
        }

        _sync.EnterReadLock();
        try
        {
            return _keysByTenant.TryGetValue(tenantId, out Dictionary<string, ConfidentialTenantKeyMaterial>? tenantKeys)
                && tenantKeys.TryGetValue(keyAliasId, out ConfidentialTenantKeyMaterial? material)
                && material.IsKeyMaterialZeroed();
        }
        finally
        {
            _sync.ExitReadLock();
        }
    }

    /// <summary>
    /// Disposes all owned tenant key materials, zeroes every key buffer, and releases synchronization resources.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }

        _sync.EnterWriteLock();
        try
        {
            foreach (Dictionary<string, ConfidentialTenantKeyMaterial> tenantKeys in _keysByTenant.Values)
            {
                foreach (ConfidentialTenantKeyMaterial material in tenantKeys.Values)
                {
                    material.Dispose();
                }
            }

            Volatile.Write(ref _disposed, true);
        }
        finally
        {
            _sync.ExitWriteLock();
        }

        _sync.Dispose();
    }

    /// <summary>
    /// Returns a metadata-only diagnostic label without tenant identifiers or key bytes.
    /// </summary>
    /// <returns>A non-disclosing label.</returns>
    public override string ToString() => nameof(ConfidentialTenantKeyRing);

    private static void ValidateKeyBytesAndExpiration(
        ReadOnlySpan<byte> keyBytes,
        DateTimeOffset activatedAt,
        DateTimeOffset? expiresAt)
    {
        if (keyBytes.Length != SHA256.HashSizeInBytes)
        {
            throw new ArgumentException("A 256-bit tenant key is required.", nameof(keyBytes));
        }

        if (expiresAt.HasValue && expiresAt.Value <= activatedAt)
        {
            throw new ArgumentException("Key expiration must be later than activation time.", nameof(expiresAt));
        }
    }

    private static void EnsureNoDuplicateAliasOrMaterialLocked(
        Dictionary<string, ConfidentialTenantKeyMaterial> tenantKeys,
        string candidateKeyAliasId,
        ReadOnlySpan<byte> candidateFingerprint)
    {
        if (tenantKeys.ContainsKey(candidateKeyAliasId))
        {
            throw new InvalidOperationException("Duplicate or previously used key alias identifiers are not permitted.");
        }

        foreach (ConfidentialTenantKeyMaterial existing in tenantKeys.Values)
        {
            if (existing.MatchesKeyFingerprint(candidateFingerprint))
            {
                throw new InvalidOperationException("Duplicate or previously used tenant key material is not permitted.");
            }
        }
    }

    private void EnsureReadOrWriteLockHeld()
    {
        if (!_sync.IsReadLockHeld && !_sync.IsWriteLockHeld)
        {
            throw new InvalidOperationException("Key ring read or write scope lock must be held.");
        }
    }

    private void EnsureWriteLockHeld()
    {
        if (!_sync.IsWriteLockHeld)
        {
            throw new InvalidOperationException("Key ring exclusive write scope lock must be held.");
        }
    }
}
