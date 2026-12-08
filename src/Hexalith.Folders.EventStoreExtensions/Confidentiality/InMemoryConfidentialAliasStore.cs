using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Thread-safe, atomic, token-only reference implementation of <see cref="IConfidentialAliasStore"/>.
/// </summary>
internal sealed class InMemoryConfidentialAliasStore : IConfidentialAliasStore
{
    private readonly Lock _sync = new();

    private readonly Dictionary<string, Dictionary<string, Dictionary<string, (
        ConfidentialCorrelationToken CanonicalToken,
        ConfidentialBindingLifecycleState State,
        DateTimeOffset CreatedAt,
        DateTimeOffset? ExpiresAt,
        DateTimeOffset? StateChangedAt)>>> _bindingsByTenant = new(StringComparer.Ordinal);

    private readonly Dictionary<string, Dictionary<string, Dictionary<string, Dictionary<string, (
        ConfidentialCorrelationToken LookupToken,
        ConfidentialCorrelationToken CanonicalToken,
        DateTimeOffset CreatedAt,
        DateTimeOffset? ExpiresAt,
        bool IsRemoved,
        DateTimeOffset? RemovedAt)>>>> _aliasesByTenant = new(StringComparer.Ordinal);

    private readonly Dictionary<string, Dictionary<string, Dictionary<string, (
        DateTimeOffset OpenedAt,
        DateTimeOffset? ExpiresAt,
        bool IsClosed,
        DateTimeOffset? ClosedAt)>>> _leasesByTenant = new(StringComparer.Ordinal);

    private readonly Dictionary<string, Dictionary<string, Dictionary<string, (
        DateTimeOffset OpenedAt,
        DateTimeOffset? ExpiresAt,
        bool IsClosed,
        DateTimeOffset? ClosedAt)>>> _retriesByTenant = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public IReadOnlyList<ConfidentialAliasLookupMatch> FindLookupMatches(
        string tenantId,
        string canonicalFieldId,
        IReadOnlyCollection<(string KeyAliasId, ConfidentialCorrelationToken LookupToken)> candidates,
        DateTimeOffset asOf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentNullException.ThrowIfNull(candidates);

        if (candidates.Count == 0)
        {
            return [];
        }

        lock (_sync)
        {
            if (!_aliasesByTenant.TryGetValue(tenantId, out Dictionary<string, Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>>? tenantAliases)
                || !tenantAliases.TryGetValue(canonicalFieldId, out Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>? fieldAliases))
            {
                return [];
            }

            Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>? fieldBindings =
                _bindingsByTenant.TryGetValue(tenantId, out Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>>? tenantBindings)
                && tenantBindings.TryGetValue(canonicalFieldId, out Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>? foundBindings)
                    ? foundBindings
                    : null;

            List<ConfidentialAliasLookupMatch> matches = [];
            foreach ((string keyAliasId, ConfidentialCorrelationToken lookupToken) in candidates)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
                ArgumentNullException.ThrowIfNull(lookupToken);

                if (!fieldAliases.TryGetValue(keyAliasId, out Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>? keyAliases)
                    || !keyAliases.TryGetValue(lookupToken.Value, out (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt) entry))
                {
                    continue;
                }

                ConfidentialBindingLifecycleState bindingState = ResolveBindingState(fieldBindings, entry.CanonicalToken.Value, asOf);
                bool isAliasExpired = IsTimestampExpired(entry.ExpiresAt, asOf);
                matches.Add(new ConfidentialAliasLookupMatch(
                    keyAliasId,
                    entry.LookupToken,
                    entry.CanonicalToken,
                    bindingState,
                    isAliasExpired,
                    entry.IsRemoved));
            }

            return matches;
        }
    }

    /// <inheritdoc />
    public ConfidentialAliasStoreCommitOutcome TryMintBindingAndAlias(
        string tenantId,
        string canonicalFieldId,
        string activeKeyAliasId,
        ConfidentialCorrelationToken canonicalToken,
        IReadOnlySet<string> evaluatedLiveKeyAliasIds,
        DateTimeOffset createdAt,
        DateTimeOffset? bindingExpiresAt = null,
        DateTimeOffset? aliasExpiresAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentException.ThrowIfNullOrWhiteSpace(activeKeyAliasId);
        ArgumentNullException.ThrowIfNull(canonicalToken);
        ArgumentNullException.ThrowIfNull(evaluatedLiveKeyAliasIds);

        if (bindingExpiresAt.HasValue && bindingExpiresAt.Value <= createdAt)
        {
            throw new ArgumentException("Binding expiration must be later than creation time.", nameof(bindingExpiresAt));
        }

        if (aliasExpiresAt.HasValue && aliasExpiresAt.Value <= createdAt)
        {
            throw new ArgumentException("Alias expiration must be later than creation time.", nameof(aliasExpiresAt));
        }

        lock (_sync)
        {
            Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>? fieldBindings =
                TryGetFieldBindingsLocked(tenantId, canonicalFieldId);
            Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>? fieldAliases =
                TryGetFieldAliasesLocked(tenantId, canonicalFieldId);

            if (fieldAliases is not null
                && fieldAliases.TryGetValue(activeKeyAliasId, out Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>? activeAliases)
                && activeAliases.TryGetValue(canonicalToken.Value, out (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt) existingAlias))
            {
                if (!string.Equals(existingAlias.CanonicalToken.Value, canonicalToken.Value, StringComparison.Ordinal))
                {
                    return ConfidentialAliasStoreCommitOutcome.AliasCollision;
                }

                ConfidentialBindingLifecycleState existingBindingState = ResolveBindingState(fieldBindings, canonicalToken.Value, createdAt);
                bool aliasExpired = IsTimestampExpired(existingAlias.ExpiresAt, createdAt);
                return existingBindingState == ConfidentialBindingLifecycleState.Live && !aliasExpired && !existingAlias.IsRemoved
                    ? ConfidentialAliasStoreCommitOutcome.IdempotentMatch
                    : ConfidentialAliasStoreCommitOutcome.BindingConflict;
            }

            if (fieldBindings is not null && fieldBindings.ContainsKey(canonicalToken.Value))
            {
                return ConfidentialAliasStoreCommitOutcome.BindingConflict;
            }

            if (HasUnreachableLiveBindingLocked(tenantId, canonicalFieldId, evaluatedLiveKeyAliasIds, createdAt))
            {
                return ConfidentialAliasStoreCommitOutcome.BindingConflict;
            }

            Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)> targetBindings =
                GetOrCreateFieldBindingsLocked(tenantId, canonicalFieldId);
            Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)> targetAliases =
                GetOrCreateKeyAliasesLocked(tenantId, canonicalFieldId, activeKeyAliasId);

            targetBindings[canonicalToken.Value] = (canonicalToken, ConfidentialBindingLifecycleState.Live, createdAt, bindingExpiresAt, null);
            targetAliases[canonicalToken.Value] = (canonicalToken, canonicalToken, createdAt, aliasExpiresAt, false, null);
            return ConfidentialAliasStoreCommitOutcome.Committed;
        }
    }

    /// <inheritdoc />
    public ConfidentialAliasStoreCommitOutcome TryPromoteActiveAlias(
        string tenantId,
        string canonicalFieldId,
        string activeKeyAliasId,
        ConfidentialCorrelationToken activeLookupToken,
        ConfidentialCorrelationToken canonicalToken,
        DateTimeOffset promotedAt,
        DateTimeOffset? aliasExpiresAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentException.ThrowIfNullOrWhiteSpace(activeKeyAliasId);
        ArgumentNullException.ThrowIfNull(activeLookupToken);
        ArgumentNullException.ThrowIfNull(canonicalToken);

        if (aliasExpiresAt.HasValue && aliasExpiresAt.Value <= promotedAt)
        {
            throw new ArgumentException("Alias expiration must be later than promotion time.", nameof(aliasExpiresAt));
        }

        lock (_sync)
        {
            Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>? fieldBindings =
                TryGetFieldBindingsLocked(tenantId, canonicalFieldId);

            if (fieldBindings is null
                || !fieldBindings.TryGetValue(canonicalToken.Value, out (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt) binding)
                || GetEffectiveBindingState(binding, promotedAt) != ConfidentialBindingLifecycleState.Live)
            {
                return ConfidentialAliasStoreCommitOutcome.BindingConflict;
            }

            Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>? fieldAliases =
                TryGetFieldAliasesLocked(tenantId, canonicalFieldId);

            if (fieldAliases is not null
                && fieldAliases.TryGetValue(activeKeyAliasId, out Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>? activeAliases)
                && activeAliases.TryGetValue(activeLookupToken.Value, out (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt) existingAlias))
            {
                if (!string.Equals(existingAlias.CanonicalToken.Value, canonicalToken.Value, StringComparison.Ordinal))
                {
                    return ConfidentialAliasStoreCommitOutcome.AliasCollision;
                }

                bool aliasExpired = IsTimestampExpired(existingAlias.ExpiresAt, promotedAt);
                return !aliasExpired && !existingAlias.IsRemoved
                    ? ConfidentialAliasStoreCommitOutcome.IdempotentMatch
                    : ConfidentialAliasStoreCommitOutcome.BindingConflict;
            }

            Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)> targetAliases =
                GetOrCreateKeyAliasesLocked(tenantId, canonicalFieldId, activeKeyAliasId);
            targetAliases[activeLookupToken.Value] = (activeLookupToken, canonicalToken, promotedAt, aliasExpiresAt, false, null);
            return ConfidentialAliasStoreCommitOutcome.Committed;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<ConfidentialAliasLookupMatch> GetAliasesForCanonicalToken(
        string tenantId,
        string canonicalFieldId,
        ConfidentialCorrelationToken canonicalToken,
        DateTimeOffset asOf,
        out ConfidentialBindingLifecycleState? bindingState)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentNullException.ThrowIfNull(canonicalToken);

        lock (_sync)
        {
            Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>? fieldBindings =
                TryGetFieldBindingsLocked(tenantId, canonicalFieldId);

            if (fieldBindings is not null
                && fieldBindings.TryGetValue(canonicalToken.Value, out (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt) binding))
            {
                bindingState = GetEffectiveBindingState(binding, asOf);
            }
            else
            {
                bindingState = null;
            }

            Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>? fieldAliases =
                TryGetFieldAliasesLocked(tenantId, canonicalFieldId);
            if (fieldAliases is null)
            {
                return [];
            }

            ConfidentialBindingLifecycleState matchBindingState = bindingState ?? ConfidentialBindingLifecycleState.Deleted;
            List<ConfidentialAliasLookupMatch> results = [];

            foreach ((string keyAliasId, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)> aliases) in fieldAliases)
            {
                foreach ((ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt) entry in aliases.Values)
                {
                    if (!string.Equals(entry.CanonicalToken.Value, canonicalToken.Value, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    results.Add(new ConfidentialAliasLookupMatch(
                        keyAliasId,
                        entry.LookupToken,
                        entry.CanonicalToken,
                        matchBindingState,
                        IsTimestampExpired(entry.ExpiresAt, asOf),
                        entry.IsRemoved));
                }
            }

            return results;
        }
    }

    /// <inheritdoc />
    public bool HasUnreachableLiveBinding(
        string tenantId,
        string canonicalFieldId,
        IReadOnlySet<string> liveKeyAliasIds,
        DateTimeOffset asOf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentNullException.ThrowIfNull(liveKeyAliasIds);

        lock (_sync)
        {
            return HasUnreachableLiveBindingLocked(tenantId, canonicalFieldId, liveKeyAliasIds, asOf);
        }
    }

    /// <inheritdoc />
    public bool TrySetBindingState(
        string tenantId,
        string canonicalFieldId,
        ConfidentialCorrelationToken canonicalToken,
        ConfidentialBindingLifecycleState newState,
        DateTimeOffset changedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentNullException.ThrowIfNull(canonicalToken);
        if (!Enum.IsDefined(newState))
        {
            throw new ArgumentOutOfRangeException(nameof(newState), "Unsupported binding lifecycle state.");
        }

        lock (_sync)
        {
            Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>? fieldBindings =
                TryGetFieldBindingsLocked(tenantId, canonicalFieldId);

            if (fieldBindings is null
                || !fieldBindings.TryGetValue(canonicalToken.Value, out (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt) existing))
            {
                return false;
            }

            fieldBindings[canonicalToken.Value] = (existing.CanonicalToken, newState, existing.CreatedAt, existing.ExpiresAt, changedAt);
            return true;
        }
    }

    /// <inheritdoc />
    public bool TryExpireLookupAlias(
        string tenantId,
        string canonicalFieldId,
        string keyAliasId,
        ConfidentialCorrelationToken lookupToken,
        DateTimeOffset expiredAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        ArgumentNullException.ThrowIfNull(lookupToken);

        lock (_sync)
        {
            Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>? fieldAliases =
                TryGetFieldAliasesLocked(tenantId, canonicalFieldId);

            if (fieldAliases is null
                || !fieldAliases.TryGetValue(keyAliasId, out Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>? keyAliases)
                || !keyAliases.TryGetValue(lookupToken.Value, out (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt) entry))
            {
                return false;
            }

            DateTimeOffset effectiveExpiry = entry.ExpiresAt.HasValue && entry.ExpiresAt.Value < expiredAt
                ? entry.ExpiresAt.Value
                : expiredAt;
            keyAliases[lookupToken.Value] = (entry.LookupToken, entry.CanonicalToken, entry.CreatedAt, effectiveExpiry, entry.IsRemoved, entry.RemovedAt);
            return true;
        }
    }

    /// <inheritdoc />
    public bool TryRemoveLookupAlias(
        string tenantId,
        string canonicalFieldId,
        string keyAliasId,
        ConfidentialCorrelationToken lookupToken,
        DateTimeOffset removedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        ArgumentNullException.ThrowIfNull(lookupToken);

        lock (_sync)
        {
            Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>? fieldAliases =
                TryGetFieldAliasesLocked(tenantId, canonicalFieldId);

            if (fieldAliases is null
                || !fieldAliases.TryGetValue(keyAliasId, out Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>? keyAliases)
                || !keyAliases.TryGetValue(lookupToken.Value, out (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt) entry))
            {
                return false;
            }

            keyAliases[lookupToken.Value] = (entry.LookupToken, entry.CanonicalToken, entry.CreatedAt, entry.ExpiresAt, true, entry.RemovedAt ?? removedAt);
            return true;
        }
    }

    /// <inheritdoc />
    public void RegisterOpenWindow(
        string tenantId,
        string keyAliasId,
        string windowId,
        ConfidentialKeyWindowKind kind,
        DateTimeOffset openedAt,
        DateTimeOffset? expiresAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        ArgumentException.ThrowIfNullOrWhiteSpace(windowId);

        if (expiresAt.HasValue && expiresAt.Value <= openedAt)
        {
            throw new ArgumentException("Window expiration must be later than open time.", nameof(expiresAt));
        }

        lock (_sync)
        {
            Dictionary<string, Dictionary<string, Dictionary<string, (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt)>>> store =
                SelectWindowStore(kind);

            if (!store.TryGetValue(tenantId, out Dictionary<string, Dictionary<string, (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt)>>? tenantWindows))
            {
                tenantWindows = new Dictionary<string, Dictionary<string, (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt)>>(StringComparer.Ordinal);
                store[tenantId] = tenantWindows;
            }

            if (!tenantWindows.TryGetValue(keyAliasId, out Dictionary<string, (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt)>? keyWindows))
            {
                keyWindows = new Dictionary<string, (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt)>(StringComparer.Ordinal);
                tenantWindows[keyAliasId] = keyWindows;
            }

            keyWindows[windowId] = (openedAt, expiresAt, false, null);
        }
    }

    /// <inheritdoc />
    public bool TryCloseWindow(
        string tenantId,
        string keyAliasId,
        string windowId,
        ConfidentialKeyWindowKind kind,
        DateTimeOffset closedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        ArgumentException.ThrowIfNullOrWhiteSpace(windowId);

        lock (_sync)
        {
            Dictionary<string, Dictionary<string, Dictionary<string, (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt)>>> store =
                SelectWindowStore(kind);

            if (!store.TryGetValue(tenantId, out Dictionary<string, Dictionary<string, (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt)>>? tenantWindows)
                || !tenantWindows.TryGetValue(keyAliasId, out Dictionary<string, (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt)>? keyWindows)
                || !keyWindows.TryGetValue(windowId, out (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt) window))
            {
                return false;
            }

            keyWindows[windowId] = (window.OpenedAt, window.ExpiresAt, true, window.ClosedAt ?? closedAt);
            return true;
        }
    }

    /// <inheritdoc />
    public int CloseWindowAcrossTrackedAliases(
        string tenantId,
        string windowId,
        ConfidentialKeyWindowKind kind,
        DateTimeOffset closedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(windowId);

        lock (_sync)
        {
            Dictionary<string, Dictionary<string, Dictionary<string, (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt)>>> store =
                SelectWindowStore(kind);

            if (!store.TryGetValue(tenantId, out Dictionary<string, Dictionary<string, (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt)>>? tenantWindows))
            {
                return 0;
            }

            int closedCount = 0;
            foreach (Dictionary<string, (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt)> keyWindows in tenantWindows.Values)
            {
                if (!keyWindows.TryGetValue(windowId, out (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt) window)
                    || window.IsClosed)
                {
                    continue;
                }

                keyWindows[windowId] = (window.OpenedAt, window.ExpiresAt, true, window.ClosedAt ?? closedAt);
                closedCount++;
            }

            return closedCount;
        }
    }

    /// <inheritdoc />
    public ConfidentialRetirementCoverageSnapshot GetRetirementCoverageSnapshot(
        string tenantId,
        string retiringKeyAliasId,
        string activeKeyAliasId,
        DateTimeOffset asOf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(retiringKeyAliasId);
        ArgumentException.ThrowIfNullOrWhiteSpace(activeKeyAliasId);

        lock (_sync)
        {
            int liveBindings = 0;
            int coveredLiveBindings = 0;

            if (_bindingsByTenant.TryGetValue(tenantId, out Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>>? tenantBindings))
            {
                _ = _aliasesByTenant.TryGetValue(tenantId, out Dictionary<string, Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>>? tenantAliases);

                foreach ((string fieldId, Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)> fieldBindings) in tenantBindings)
                {
                    Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>? activeKeyAliases =
                        tenantAliases is not null
                        && tenantAliases.TryGetValue(fieldId, out Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>? fieldAliases)
                        && fieldAliases.TryGetValue(activeKeyAliasId, out Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>? foundActiveAliases)
                            ? foundActiveAliases
                            : null;

                    HashSet<string>? coveredCanonicalTokens = null;
                    if (activeKeyAliases is not null)
                    {
                        coveredCanonicalTokens = new HashSet<string>(StringComparer.Ordinal);
                        foreach ((ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt) alias in activeKeyAliases.Values)
                        {
                            if (!alias.IsRemoved && !IsTimestampExpired(alias.ExpiresAt, asOf))
                            {
                                _ = coveredCanonicalTokens.Add(alias.CanonicalToken.Value);
                            }
                        }
                    }

                    foreach ((ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt) binding in fieldBindings.Values)
                    {
                        if (GetEffectiveBindingState(binding, asOf) != ConfidentialBindingLifecycleState.Live)
                        {
                            continue;
                        }

                        liveBindings++;
                        if (coveredCanonicalTokens is not null && coveredCanonicalTokens.Contains(binding.CanonicalToken.Value))
                        {
                            coveredLiveBindings++;
                        }
                    }
                }
            }

            int openLeases = CountOpenWindowsLocked(_leasesByTenant, tenantId, retiringKeyAliasId, asOf);
            int openRetries = CountOpenWindowsLocked(_retriesByTenant, tenantId, retiringKeyAliasId, asOf);

            return new ConfidentialRetirementCoverageSnapshot(
                retiringKeyAliasId,
                activeKeyAliasId,
                liveBindings,
                coveredLiveBindings,
                liveBindings - coveredLiveBindings,
                openLeases,
                openRetries);
        }
    }

    /// <summary>
    /// Returns a metadata-only diagnostic label without tokens or tenant identifiers.
    /// </summary>
    /// <returns>A fixed non-disclosing label.</returns>
    public override string ToString() => nameof(InMemoryConfidentialAliasStore);

    private static ConfidentialBindingLifecycleState ResolveBindingState(
        Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>? fieldBindings,
        string canonicalTokenValue,
        DateTimeOffset asOf)
        => fieldBindings is not null
            && fieldBindings.TryGetValue(canonicalTokenValue, out (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt) binding)
                ? GetEffectiveBindingState(binding, asOf)
                : ConfidentialBindingLifecycleState.Deleted;

    private static ConfidentialBindingLifecycleState GetEffectiveBindingState(
        (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt) binding,
        DateTimeOffset asOf)
        => binding.State == ConfidentialBindingLifecycleState.Live && IsTimestampExpired(binding.ExpiresAt, asOf)
            ? ConfidentialBindingLifecycleState.Expired
            : binding.State;

    private static bool IsTimestampExpired(DateTimeOffset? expiresAt, DateTimeOffset asOf)
        => expiresAt.HasValue && asOf >= expiresAt.Value;

    private static int CountOpenWindowsLocked(
        Dictionary<string, Dictionary<string, Dictionary<string, (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt)>>> store,
        string tenantId,
        string keyAliasId,
        DateTimeOffset asOf)
    {
        if (!store.TryGetValue(tenantId, out Dictionary<string, Dictionary<string, (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt)>>? tenantWindows)
            || !tenantWindows.TryGetValue(keyAliasId, out Dictionary<string, (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt)>? keyWindows))
        {
            return 0;
        }

        int count = 0;
        foreach ((DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt) window in keyWindows.Values)
        {
            if (!window.IsClosed && !IsTimestampExpired(window.ExpiresAt, asOf))
            {
                count++;
            }
        }

        return count;
    }

    private Dictionary<string, Dictionary<string, Dictionary<string, (DateTimeOffset OpenedAt, DateTimeOffset? ExpiresAt, bool IsClosed, DateTimeOffset? ClosedAt)>>> SelectWindowStore(
        ConfidentialKeyWindowKind kind)
        => kind switch
        {
            ConfidentialKeyWindowKind.Lease => _leasesByTenant,
            ConfidentialKeyWindowKind.Retry => _retriesByTenant,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), "Unsupported operational window kind."),
        };

    private Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>? TryGetFieldBindingsLocked(
        string tenantId,
        string canonicalFieldId)
        => _bindingsByTenant.TryGetValue(tenantId, out Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>>? tenantBindings)
            && tenantBindings.TryGetValue(canonicalFieldId, out Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>? fieldBindings)
                ? fieldBindings
                : null;

    private Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)> GetOrCreateFieldBindingsLocked(
        string tenantId,
        string canonicalFieldId)
    {
        if (!_bindingsByTenant.TryGetValue(tenantId, out Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>>? tenantBindings))
        {
            tenantBindings = new Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>>(StringComparer.Ordinal);
            _bindingsByTenant[tenantId] = tenantBindings;
        }

        if (!tenantBindings.TryGetValue(canonicalFieldId, out Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>? fieldBindings))
        {
            fieldBindings = new Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>(StringComparer.Ordinal);
            tenantBindings[canonicalFieldId] = fieldBindings;
        }

        return fieldBindings;
    }

    private Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>? TryGetFieldAliasesLocked(
        string tenantId,
        string canonicalFieldId)
        => _aliasesByTenant.TryGetValue(tenantId, out Dictionary<string, Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>>? tenantAliases)
            && tenantAliases.TryGetValue(canonicalFieldId, out Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>? fieldAliases)
                ? fieldAliases
                : null;

    private Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)> GetOrCreateKeyAliasesLocked(
        string tenantId,
        string canonicalFieldId,
        string keyAliasId)
    {
        if (!_aliasesByTenant.TryGetValue(tenantId, out Dictionary<string, Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>>? tenantAliases))
        {
            tenantAliases = new Dictionary<string, Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>>(StringComparer.Ordinal);
            _aliasesByTenant[tenantId] = tenantAliases;
        }

        if (!tenantAliases.TryGetValue(canonicalFieldId, out Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>? fieldAliases))
        {
            fieldAliases = new Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>(StringComparer.Ordinal);
            tenantAliases[canonicalFieldId] = fieldAliases;
        }

        if (!fieldAliases.TryGetValue(keyAliasId, out Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>? keyAliases))
        {
            keyAliases = new Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>(StringComparer.Ordinal);
            fieldAliases[keyAliasId] = keyAliases;
        }

        return keyAliases;
    }

    private bool HasUnreachableLiveBindingLocked(
        string tenantId,
        string canonicalFieldId,
        IReadOnlySet<string> liveKeyAliasIds,
        DateTimeOffset asOf)
    {
        Dictionary<string, (ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt)>? fieldBindings =
            TryGetFieldBindingsLocked(tenantId, canonicalFieldId);
        if (fieldBindings is null || fieldBindings.Count == 0)
        {
            return false;
        }

        HashSet<string> reachableCanonicalTokens = new(StringComparer.Ordinal);
        Dictionary<string, Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>>? fieldAliases =
            TryGetFieldAliasesLocked(tenantId, canonicalFieldId);

        if (fieldAliases is not null)
        {
            foreach (string liveKeyAliasId in liveKeyAliasIds)
            {
                if (!fieldAliases.TryGetValue(liveKeyAliasId, out Dictionary<string, (ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt)>? keyAliases))
                {
                    continue;
                }

                foreach ((ConfidentialCorrelationToken LookupToken, ConfidentialCorrelationToken CanonicalToken, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, bool IsRemoved, DateTimeOffset? RemovedAt) alias in keyAliases.Values)
                {
                    if (!alias.IsRemoved && !IsTimestampExpired(alias.ExpiresAt, asOf))
                    {
                        _ = reachableCanonicalTokens.Add(alias.CanonicalToken.Value);
                    }
                }
            }
        }

        foreach ((ConfidentialCorrelationToken CanonicalToken, ConfidentialBindingLifecycleState State, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? StateChangedAt) binding in fieldBindings.Values)
        {
            if (GetEffectiveBindingState(binding, asOf) == ConfidentialBindingLifecycleState.Live
                && !reachableCanonicalTokens.Contains(binding.CanonicalToken.Value))
            {
                return true;
            }
        }

        return false;
    }
}
