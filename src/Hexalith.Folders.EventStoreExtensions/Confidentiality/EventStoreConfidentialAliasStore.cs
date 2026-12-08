using Hexalith.EventStore.Client.Projections;
using Hexalith.Folders.Contracts.Confidentiality;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Strictly token-only, tenant-scoped durable implementation of <see cref="IConfidentialAliasStore"/>
/// backed by EventStore <see cref="IReadModelStore"/> and <see cref="ReadModelWritePolicy"/> with
/// optimistic ETag concurrency. Persists only canonical and lookup <c>pd8_v1_</c> tokens and
/// operational window metadata under tenant-prefixed keys (<c>{tenantId}:folders:confidential:aliases</c>).
/// Never persists cleartext operational values, reversible ciphertext, raw HMAC key bytes, or <c>system</c> tenant state.
/// </summary>
internal sealed class EventStoreConfidentialAliasStore : IConfidentialAliasStore
{
    /// <summary>
    /// Default Dapr state-store component name used for confidential alias persistence.
    /// </summary>
    internal const string DefaultStateStoreName = "statestore";

    private const string ReadModelKeySuffix = ":folders:confidential:aliases";

    private readonly IReadModelStore _store;
    private readonly ILogger<EventStoreConfidentialAliasStore> _logger;
    private readonly string _stateStoreName;

    /// <summary>
    /// Initializes a new instance of the <see cref="EventStoreConfidentialAliasStore"/> class.
    /// </summary>
    /// <param name="store">The EventStore read-model store.</param>
    /// <param name="logger">Optional logger passed to <see cref="ReadModelWritePolicy"/>.</param>
    /// <param name="stateStoreName">Optional state-store component name (defaults to <see cref="DefaultStateStoreName"/>).</param>
    internal EventStoreConfidentialAliasStore(
        IReadModelStore store,
        ILogger<EventStoreConfidentialAliasStore>? logger = null,
        string stateStoreName = DefaultStateStoreName)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(stateStoreName);

        _store = store;
        _logger = logger ?? NullLogger<EventStoreConfidentialAliasStore>.Instance;
        _stateStoreName = stateStoreName;
    }

    /// <summary>
    /// Builds the strictly tenant-prefixed read-model storage key for <paramref name="tenantId"/>.
    /// Rejects the reserved <c>system</c> tenant and invalid identifiers.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical managed tenant identifier.</param>
    /// <returns>The tenant-prefixed read-model key.</returns>
    internal static string BuildReadModelKey(string tenantId)
    {
        ConfidentialAliasStoreSnapshot.ValidateTenantId(tenantId);
        return string.Concat(tenantId, ReadModelKeySuffix);
    }

    /// <summary>
    /// Loads and validates the current durable token-only snapshot for <paramref name="tenantId"/>.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical managed tenant identifier.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The validated snapshot, or an empty snapshot if none has been persisted yet.</returns>
    internal async Task<ConfidentialAliasStoreSnapshot> LoadSnapshotAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        string key = BuildReadModelKey(tenantId);
        ReadModelEntry<ConfidentialAliasStoreSnapshot> entry = await _store
            .GetAsync<ConfidentialAliasStoreSnapshot>(_stateStoreName, key, cancellationToken)
            .ConfigureAwait(false);

        if (entry.Value is null)
        {
            return ConfidentialAliasStoreSnapshot.Empty(tenantId);
        }

        entry.Value.ValidateTokenOnly(tenantId);
        return entry.Value;
    }

    /// <inheritdoc />
    public IReadOnlyList<ConfidentialAliasLookupMatch> FindLookupMatches(
        string tenantId,
        string canonicalFieldId,
        IReadOnlyCollection<(string KeyAliasId, ConfidentialCorrelationToken LookupToken)> candidates,
        DateTimeOffset asOf)
    {
        ConfidentialAliasStoreSnapshot.ValidateTenantId(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentNullException.ThrowIfNull(candidates);

        if (candidates.Count == 0)
        {
            return [];
        }

        ConfidentialAliasStoreSnapshot snapshot = LoadSnapshotSync(tenantId);
        Dictionary<string, ConfidentialAliasBindingRecord> bindingsByCanonical = BuildFieldBindings(snapshot, canonicalFieldId);
        Dictionary<(string KeyAliasId, string LookupToken), ConfidentialAliasEntryRecord> aliasesByKey = BuildFieldAliases(snapshot, canonicalFieldId);

        List<ConfidentialAliasLookupMatch> matches = [];
        foreach ((string keyAliasId, ConfidentialCorrelationToken lookupToken) in candidates)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
            ArgumentNullException.ThrowIfNull(lookupToken);

            if (!aliasesByKey.TryGetValue((keyAliasId, lookupToken.Value), out ConfidentialAliasEntryRecord? entry))
            {
                continue;
            }

            ConfidentialCorrelationToken canonicalToken = ParseStoredToken(entry.CanonicalToken);
            ConfidentialBindingLifecycleState bindingState = ResolveBindingState(bindingsByCanonical, canonicalToken.Value, asOf);
            bool isAliasExpired = IsTimestampExpired(entry.ExpiresAt, asOf);
            matches.Add(new ConfidentialAliasLookupMatch(
                keyAliasId,
                lookupToken,
                canonicalToken,
                bindingState,
                isAliasExpired,
                entry.IsRemoved));
        }

        return matches;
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
        ConfidentialAliasStoreSnapshot.ValidateTenantId(tenantId);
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

        return ExecuteCommitMutation(
            tenantId,
            "mint",
            snapshot =>
            {
                Dictionary<string, ConfidentialAliasBindingRecord> fieldBindings = BuildFieldBindings(snapshot, canonicalFieldId);
                Dictionary<(string KeyAliasId, string LookupToken), ConfidentialAliasEntryRecord> fieldAliases = BuildFieldAliases(snapshot, canonicalFieldId);

                if (fieldAliases.TryGetValue((activeKeyAliasId, canonicalToken.Value), out ConfidentialAliasEntryRecord? existingAlias))
                {
                    if (!string.Equals(existingAlias.CanonicalToken, canonicalToken.Value, StringComparison.Ordinal))
                    {
                        return (ConfidentialAliasStoreCommitOutcome.AliasCollision, null);
                    }

                    ConfidentialBindingLifecycleState existingBindingState = ResolveBindingState(fieldBindings, canonicalToken.Value, createdAt);
                    bool aliasExpired = IsTimestampExpired(existingAlias.ExpiresAt, createdAt);
                    ConfidentialAliasStoreCommitOutcome existingOutcome = existingBindingState == ConfidentialBindingLifecycleState.Live
                        && !aliasExpired
                        && !existingAlias.IsRemoved
                            ? ConfidentialAliasStoreCommitOutcome.IdempotentMatch
                            : ConfidentialAliasStoreCommitOutcome.BindingConflict;
                    return (existingOutcome, null);
                }

                if (fieldBindings.ContainsKey(canonicalToken.Value))
                {
                    return (ConfidentialAliasStoreCommitOutcome.BindingConflict, null);
                }

                if (HasUnreachableLiveBindingCore(snapshot, canonicalFieldId, evaluatedLiveKeyAliasIds, createdAt))
                {
                    return (ConfidentialAliasStoreCommitOutcome.BindingConflict, null);
                }

                List<ConfidentialAliasBindingRecord> nextBindings = [.. snapshot.Bindings];
                nextBindings.Add(new ConfidentialAliasBindingRecord(
                    canonicalFieldId,
                    canonicalToken.Value,
                    ConfidentialBindingLifecycleState.Live,
                    createdAt,
                    bindingExpiresAt,
                    StateChangedAt: null));

                List<ConfidentialAliasEntryRecord> nextAliases = [.. snapshot.Aliases];
                nextAliases.Add(new ConfidentialAliasEntryRecord(
                    canonicalFieldId,
                    activeKeyAliasId,
                    canonicalToken.Value,
                    canonicalToken.Value,
                    createdAt,
                    aliasExpiresAt,
                    IsRemoved: false,
                    RemovedAt: null));

                ConfidentialAliasStoreSnapshot next = snapshot with
                {
                    Bindings = nextBindings,
                    Aliases = nextAliases,
                };
                return (ConfidentialAliasStoreCommitOutcome.Committed, next);
            });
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
        ConfidentialAliasStoreSnapshot.ValidateTenantId(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentException.ThrowIfNullOrWhiteSpace(activeKeyAliasId);
        ArgumentNullException.ThrowIfNull(activeLookupToken);
        ArgumentNullException.ThrowIfNull(canonicalToken);

        if (aliasExpiresAt.HasValue && aliasExpiresAt.Value <= promotedAt)
        {
            throw new ArgumentException("Alias expiration must be later than promotion time.", nameof(aliasExpiresAt));
        }

        return ExecuteCommitMutation(
            tenantId,
            "promote",
            snapshot =>
            {
                Dictionary<string, ConfidentialAliasBindingRecord> fieldBindings = BuildFieldBindings(snapshot, canonicalFieldId);
                if (!fieldBindings.TryGetValue(canonicalToken.Value, out ConfidentialAliasBindingRecord? binding)
                    || GetEffectiveBindingState(binding, promotedAt) != ConfidentialBindingLifecycleState.Live)
                {
                    return (ConfidentialAliasStoreCommitOutcome.BindingConflict, null);
                }

                Dictionary<(string KeyAliasId, string LookupToken), ConfidentialAliasEntryRecord> fieldAliases = BuildFieldAliases(snapshot, canonicalFieldId);
                if (fieldAliases.TryGetValue((activeKeyAliasId, activeLookupToken.Value), out ConfidentialAliasEntryRecord? existingAlias))
                {
                    if (!string.Equals(existingAlias.CanonicalToken, canonicalToken.Value, StringComparison.Ordinal))
                    {
                        return (ConfidentialAliasStoreCommitOutcome.AliasCollision, null);
                    }

                    bool aliasExpired = IsTimestampExpired(existingAlias.ExpiresAt, promotedAt);
                    ConfidentialAliasStoreCommitOutcome existingOutcome = !aliasExpired && !existingAlias.IsRemoved
                        ? ConfidentialAliasStoreCommitOutcome.IdempotentMatch
                        : ConfidentialAliasStoreCommitOutcome.BindingConflict;
                    return (existingOutcome, null);
                }

                List<ConfidentialAliasEntryRecord> nextAliases = [.. snapshot.Aliases];
                nextAliases.Add(new ConfidentialAliasEntryRecord(
                    canonicalFieldId,
                    activeKeyAliasId,
                    activeLookupToken.Value,
                    canonicalToken.Value,
                    promotedAt,
                    aliasExpiresAt,
                    IsRemoved: false,
                    RemovedAt: null));

                ConfidentialAliasStoreSnapshot next = snapshot with
                {
                    Aliases = nextAliases,
                };
                return (ConfidentialAliasStoreCommitOutcome.Committed, next);
            });
    }

    /// <inheritdoc />
    public IReadOnlyList<ConfidentialAliasLookupMatch> GetAliasesForCanonicalToken(
        string tenantId,
        string canonicalFieldId,
        ConfidentialCorrelationToken canonicalToken,
        DateTimeOffset asOf,
        out ConfidentialBindingLifecycleState? bindingState)
    {
        ConfidentialAliasStoreSnapshot.ValidateTenantId(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentNullException.ThrowIfNull(canonicalToken);

        ConfidentialAliasStoreSnapshot snapshot = LoadSnapshotSync(tenantId);
        Dictionary<string, ConfidentialAliasBindingRecord> fieldBindings = BuildFieldBindings(snapshot, canonicalFieldId);
        bindingState = fieldBindings.TryGetValue(canonicalToken.Value, out ConfidentialAliasBindingRecord? binding)
            ? GetEffectiveBindingState(binding, asOf)
            : null;

        ConfidentialBindingLifecycleState matchBindingState = bindingState ?? ConfidentialBindingLifecycleState.Deleted;
        List<ConfidentialAliasLookupMatch> results = [];

        foreach (ConfidentialAliasEntryRecord entry in snapshot.Aliases)
        {
            if (!string.Equals(entry.FieldId, canonicalFieldId, StringComparison.Ordinal)
                || !string.Equals(entry.CanonicalToken, canonicalToken.Value, StringComparison.Ordinal))
            {
                continue;
            }

            results.Add(new ConfidentialAliasLookupMatch(
                entry.KeyAliasId,
                ParseStoredToken(entry.LookupToken),
                canonicalToken,
                matchBindingState,
                IsTimestampExpired(entry.ExpiresAt, asOf),
                entry.IsRemoved));
        }

        return results;
    }

    /// <inheritdoc />
    public bool HasUnreachableLiveBinding(
        string tenantId,
        string canonicalFieldId,
        IReadOnlySet<string> liveKeyAliasIds,
        DateTimeOffset asOf)
    {
        ConfidentialAliasStoreSnapshot.ValidateTenantId(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentNullException.ThrowIfNull(liveKeyAliasIds);

        ConfidentialAliasStoreSnapshot snapshot = LoadSnapshotSync(tenantId);
        return HasUnreachableLiveBindingCore(snapshot, canonicalFieldId, liveKeyAliasIds, asOf);
    }

    /// <inheritdoc />
    public bool TrySetBindingState(
        string tenantId,
        string canonicalFieldId,
        ConfidentialCorrelationToken canonicalToken,
        ConfidentialBindingLifecycleState newState,
        DateTimeOffset changedAt)
    {
        ConfidentialAliasStoreSnapshot.ValidateTenantId(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentNullException.ThrowIfNull(canonicalToken);
        if (!Enum.IsDefined(newState))
        {
            throw new ArgumentOutOfRangeException(nameof(newState), "Unsupported binding lifecycle state.");
        }

        return ExecuteBooleanMutation(
            tenantId,
            "set-binding-state",
            snapshot =>
            {
                int index = FindBindingIndex(snapshot.Bindings, canonicalFieldId, canonicalToken.Value);
                if (index < 0)
                {
                    return (false, null);
                }

                List<ConfidentialAliasBindingRecord> nextBindings = [.. snapshot.Bindings];
                ConfidentialAliasBindingRecord existing = nextBindings[index];
                nextBindings[index] = existing with
                {
                    State = newState,
                    StateChangedAt = changedAt,
                };
                return (true, snapshot with { Bindings = nextBindings });
            });
    }

    /// <inheritdoc />
    public bool TryExpireLookupAlias(
        string tenantId,
        string canonicalFieldId,
        string keyAliasId,
        ConfidentialCorrelationToken lookupToken,
        DateTimeOffset expiredAt)
    {
        ConfidentialAliasStoreSnapshot.ValidateTenantId(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        ArgumentNullException.ThrowIfNull(lookupToken);

        return ExecuteBooleanMutation(
            tenantId,
            "expire-alias",
            snapshot =>
            {
                int index = FindAliasIndex(snapshot.Aliases, canonicalFieldId, keyAliasId, lookupToken.Value);
                if (index < 0)
                {
                    return (false, null);
                }

                List<ConfidentialAliasEntryRecord> nextAliases = [.. snapshot.Aliases];
                ConfidentialAliasEntryRecord existing = nextAliases[index];
                DateTimeOffset effectiveExpiry = existing.ExpiresAt.HasValue && existing.ExpiresAt.Value < expiredAt
                    ? existing.ExpiresAt.Value
                    : expiredAt;
                nextAliases[index] = existing with { ExpiresAt = effectiveExpiry };
                return (true, snapshot with { Aliases = nextAliases });
            });
    }

    /// <inheritdoc />
    public bool TryRemoveLookupAlias(
        string tenantId,
        string canonicalFieldId,
        string keyAliasId,
        ConfidentialCorrelationToken lookupToken,
        DateTimeOffset removedAt)
    {
        ConfidentialAliasStoreSnapshot.ValidateTenantId(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        ArgumentNullException.ThrowIfNull(lookupToken);

        return ExecuteBooleanMutation(
            tenantId,
            "remove-alias",
            snapshot =>
            {
                int index = FindAliasIndex(snapshot.Aliases, canonicalFieldId, keyAliasId, lookupToken.Value);
                if (index < 0)
                {
                    return (false, null);
                }

                List<ConfidentialAliasEntryRecord> nextAliases = [.. snapshot.Aliases];
                ConfidentialAliasEntryRecord existing = nextAliases[index];
                nextAliases[index] = existing with
                {
                    IsRemoved = true,
                    RemovedAt = existing.RemovedAt ?? removedAt,
                };
                return (true, snapshot with { Aliases = nextAliases });
            });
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
        ConfidentialAliasStoreSnapshot.ValidateTenantId(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        ArgumentException.ThrowIfNullOrWhiteSpace(windowId);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), "Unsupported operational window kind.");
        }

        if (expiresAt.HasValue && expiresAt.Value <= openedAt)
        {
            throw new ArgumentException("Window expiration must be later than open time.", nameof(expiresAt));
        }

        _ = ExecuteBooleanMutation(
            tenantId,
            "open-window",
            snapshot =>
            {
                List<ConfidentialAliasWindowRecord> nextWindows = [.. snapshot.Windows];
                int index = FindWindowIndex(nextWindows, keyAliasId, windowId, kind);
                ConfidentialAliasWindowRecord record = new(
                    keyAliasId,
                    windowId,
                    kind,
                    openedAt,
                    expiresAt,
                    IsClosed: false,
                    ClosedAt: null);
                if (index >= 0)
                {
                    nextWindows[index] = record;
                }
                else
                {
                    nextWindows.Add(record);
                }

                return (true, snapshot with { Windows = nextWindows });
            });
    }

    /// <inheritdoc />
    public bool TryCloseWindow(
        string tenantId,
        string keyAliasId,
        string windowId,
        ConfidentialKeyWindowKind kind,
        DateTimeOffset closedAt)
    {
        ConfidentialAliasStoreSnapshot.ValidateTenantId(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        ArgumentException.ThrowIfNullOrWhiteSpace(windowId);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), "Unsupported operational window kind.");
        }

        return ExecuteBooleanMutation(
            tenantId,
            "close-window",
            snapshot =>
            {
                int index = FindWindowIndex(snapshot.Windows, keyAliasId, windowId, kind);
                if (index < 0)
                {
                    return (false, null);
                }

                List<ConfidentialAliasWindowRecord> nextWindows = [.. snapshot.Windows];
                ConfidentialAliasWindowRecord existing = nextWindows[index];
                nextWindows[index] = existing with
                {
                    IsClosed = true,
                    ClosedAt = existing.ClosedAt ?? closedAt,
                };
                return (true, snapshot with { Windows = nextWindows });
            });
    }

    /// <inheritdoc />
    public int CloseWindowAcrossTrackedAliases(
        string tenantId,
        string windowId,
        ConfidentialKeyWindowKind kind,
        DateTimeOffset closedAt)
    {
        ConfidentialAliasStoreSnapshot.ValidateTenantId(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(windowId);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), "Unsupported operational window kind.");
        }

        int closedCount = 0;
        _ = ExecuteBooleanMutation(
            tenantId,
            "close-window-all-aliases",
            snapshot =>
            {
                List<ConfidentialAliasWindowRecord>? nextWindows = null;
                int localClosed = 0;

                for (int i = 0; i < snapshot.Windows.Count; i++)
                {
                    ConfidentialAliasWindowRecord existing = snapshot.Windows[i];
                    if (existing.Kind != kind
                        || !string.Equals(existing.WindowId, windowId, StringComparison.Ordinal)
                        || existing.IsClosed)
                    {
                        continue;
                    }

                    nextWindows ??= [.. snapshot.Windows];
                    nextWindows[i] = existing with
                    {
                        IsClosed = true,
                        ClosedAt = existing.ClosedAt ?? closedAt,
                    };
                    localClosed++;
                }

                closedCount = localClosed;
                return nextWindows is null
                    ? (false, null)
                    : (true, snapshot with { Windows = nextWindows });
            });

        return closedCount;
    }

    /// <inheritdoc />
    public ConfidentialRetirementCoverageSnapshot GetRetirementCoverageSnapshot(
        string tenantId,
        string retiringKeyAliasId,
        string activeKeyAliasId,
        DateTimeOffset asOf)
    {
        ConfidentialAliasStoreSnapshot.ValidateTenantId(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(retiringKeyAliasId);
        ArgumentException.ThrowIfNullOrWhiteSpace(activeKeyAliasId);

        ConfidentialAliasStoreSnapshot snapshot = LoadSnapshotSync(tenantId);

        Dictionary<string, HashSet<string>> coveredByField = new(StringComparer.Ordinal);
        foreach (ConfidentialAliasEntryRecord alias in snapshot.Aliases)
        {
            if (!string.Equals(alias.KeyAliasId, activeKeyAliasId, StringComparison.Ordinal)
                || alias.IsRemoved
                || IsTimestampExpired(alias.ExpiresAt, asOf))
            {
                continue;
            }

            if (!coveredByField.TryGetValue(alias.FieldId, out HashSet<string>? coveredTokens))
            {
                coveredTokens = new HashSet<string>(StringComparer.Ordinal);
                coveredByField[alias.FieldId] = coveredTokens;
            }

            _ = coveredTokens.Add(alias.CanonicalToken);
        }

        int liveBindings = 0;
        int coveredLiveBindings = 0;
        foreach (ConfidentialAliasBindingRecord binding in snapshot.Bindings)
        {
            if (GetEffectiveBindingState(binding, asOf) != ConfidentialBindingLifecycleState.Live)
            {
                continue;
            }

            liveBindings++;
            if (coveredByField.TryGetValue(binding.FieldId, out HashSet<string>? coveredTokens)
                && coveredTokens.Contains(binding.CanonicalToken))
            {
                coveredLiveBindings++;
            }
        }

        int openLeases = CountOpenWindows(snapshot.Windows, retiringKeyAliasId, ConfidentialKeyWindowKind.Lease, asOf);
        int openRetries = CountOpenWindows(snapshot.Windows, retiringKeyAliasId, ConfidentialKeyWindowKind.Retry, asOf);

        return new ConfidentialRetirementCoverageSnapshot(
            retiringKeyAliasId,
            activeKeyAliasId,
            liveBindings,
            coveredLiveBindings,
            liveBindings - coveredLiveBindings,
            openLeases,
            openRetries);
    }

    /// <summary>
    /// Returns a metadata-only diagnostic label without tenant identifiers, tokens, or store contents.
    /// </summary>
    /// <returns>A fixed non-disclosing label.</returns>
    public override string ToString() => nameof(EventStoreConfidentialAliasStore);

    private ConfidentialAliasStoreSnapshot LoadSnapshotSync(string tenantId)
        => LoadSnapshotAsync(tenantId, CancellationToken.None).GetAwaiter().GetResult();

    private ConfidentialAliasStoreCommitOutcome ExecuteCommitMutation(
        string tenantId,
        string operationName,
        Func<ConfidentialAliasStoreSnapshot, (ConfidentialAliasStoreCommitOutcome Outcome, ConfidentialAliasStoreSnapshot? Next)> mutate)
    {
        string key = BuildReadModelKey(tenantId);
        ConfidentialAliasStoreCommitOutcome finalOutcome = ConfidentialAliasStoreCommitOutcome.BindingConflict;

        try
        {
            _ = ReadModelWritePolicy.UpdateAsync<ConfidentialAliasStoreSnapshot>(
                _store,
                _stateStoreName,
                key,
                current =>
                {
                    ConfidentialAliasStoreSnapshot baseline = ValidateOrEmpty(current, tenantId);
                    (ConfidentialAliasStoreCommitOutcome outcome, ConfidentialAliasStoreSnapshot? next) = mutate(baseline);
                    finalOutcome = outcome;
                    if (next is null)
                    {
                        throw new SkipWriteException();
                    }

                    next.ValidateTokenOnly(tenantId);
                    return next;
                },
                new ReadModelWriteContext(
                    "folders confidential alias store",
                    nameof(ConfidentialAliasStoreSnapshot),
                    operationName),
                _logger).GetAwaiter().GetResult();
        }
        catch (SkipWriteException)
        {
            // No durable write was required (idempotent match, collision, or conflict).
        }

        return finalOutcome;
    }

    private bool ExecuteBooleanMutation(
        string tenantId,
        string operationName,
        Func<ConfidentialAliasStoreSnapshot, (bool Changed, ConfidentialAliasStoreSnapshot? Next)> mutate)
    {
        string key = BuildReadModelKey(tenantId);
        bool changed = false;

        try
        {
            _ = ReadModelWritePolicy.UpdateAsync<ConfidentialAliasStoreSnapshot>(
                _store,
                _stateStoreName,
                key,
                current =>
                {
                    ConfidentialAliasStoreSnapshot baseline = ValidateOrEmpty(current, tenantId);
                    (bool didChange, ConfidentialAliasStoreSnapshot? next) = mutate(baseline);
                    changed = didChange;
                    if (!didChange || next is null)
                    {
                        throw new SkipWriteException();
                    }

                    next.ValidateTokenOnly(tenantId);
                    return next;
                },
                new ReadModelWriteContext(
                    "folders confidential alias store",
                    nameof(ConfidentialAliasStoreSnapshot),
                    operationName),
                _logger).GetAwaiter().GetResult();
        }
        catch (SkipWriteException)
        {
            // No durable write was required.
        }

        return changed;
    }

    private static ConfidentialAliasStoreSnapshot ValidateOrEmpty(
        ConfidentialAliasStoreSnapshot? current,
        string tenantId)
    {
        if (current is null)
        {
            return ConfidentialAliasStoreSnapshot.Empty(tenantId);
        }

        current.ValidateTokenOnly(tenantId);
        return current;
    }

    private static Dictionary<string, ConfidentialAliasBindingRecord> BuildFieldBindings(
        ConfidentialAliasStoreSnapshot snapshot,
        string canonicalFieldId)
    {
        Dictionary<string, ConfidentialAliasBindingRecord> result = new(StringComparer.Ordinal);
        foreach (ConfidentialAliasBindingRecord binding in snapshot.Bindings)
        {
            if (string.Equals(binding.FieldId, canonicalFieldId, StringComparison.Ordinal))
            {
                result[binding.CanonicalToken] = binding;
            }
        }

        return result;
    }

    private static Dictionary<(string KeyAliasId, string LookupToken), ConfidentialAliasEntryRecord> BuildFieldAliases(
        ConfidentialAliasStoreSnapshot snapshot,
        string canonicalFieldId)
    {
        Dictionary<(string KeyAliasId, string LookupToken), ConfidentialAliasEntryRecord> result = [];
        foreach (ConfidentialAliasEntryRecord alias in snapshot.Aliases)
        {
            if (string.Equals(alias.FieldId, canonicalFieldId, StringComparison.Ordinal))
            {
                result[(alias.KeyAliasId, alias.LookupToken)] = alias;
            }
        }

        return result;
    }

    private static bool HasUnreachableLiveBindingCore(
        ConfidentialAliasStoreSnapshot snapshot,
        string canonicalFieldId,
        IReadOnlySet<string> liveKeyAliasIds,
        DateTimeOffset asOf)
    {
        HashSet<string> reachableCanonicalTokens = new(StringComparer.Ordinal);
        foreach (ConfidentialAliasEntryRecord alias in snapshot.Aliases)
        {
            if (string.Equals(alias.FieldId, canonicalFieldId, StringComparison.Ordinal)
                && liveKeyAliasIds.Contains(alias.KeyAliasId)
                && !alias.IsRemoved
                && !IsTimestampExpired(alias.ExpiresAt, asOf))
            {
                _ = reachableCanonicalTokens.Add(alias.CanonicalToken);
            }
        }

        foreach (ConfidentialAliasBindingRecord binding in snapshot.Bindings)
        {
            if (string.Equals(binding.FieldId, canonicalFieldId, StringComparison.Ordinal)
                && GetEffectiveBindingState(binding, asOf) == ConfidentialBindingLifecycleState.Live
                && !reachableCanonicalTokens.Contains(binding.CanonicalToken))
            {
                return true;
            }
        }

        return false;
    }

    private static ConfidentialBindingLifecycleState ResolveBindingState(
        Dictionary<string, ConfidentialAliasBindingRecord> fieldBindings,
        string canonicalTokenValue,
        DateTimeOffset asOf)
        => fieldBindings.TryGetValue(canonicalTokenValue, out ConfidentialAliasBindingRecord? binding)
            ? GetEffectiveBindingState(binding, asOf)
            : ConfidentialBindingLifecycleState.Deleted;

    private static ConfidentialBindingLifecycleState GetEffectiveBindingState(
        ConfidentialAliasBindingRecord binding,
        DateTimeOffset asOf)
        => binding.State == ConfidentialBindingLifecycleState.Live && IsTimestampExpired(binding.ExpiresAt, asOf)
            ? ConfidentialBindingLifecycleState.Expired
            : binding.State;

    private static bool IsTimestampExpired(DateTimeOffset? expiresAt, DateTimeOffset asOf)
        => expiresAt.HasValue && asOf >= expiresAt.Value;

    private static int CountOpenWindows(
        IReadOnlyList<ConfidentialAliasWindowRecord> windows,
        string keyAliasId,
        ConfidentialKeyWindowKind kind,
        DateTimeOffset asOf)
    {
        int count = 0;
        foreach (ConfidentialAliasWindowRecord window in windows)
        {
            if (window.Kind == kind
                && string.Equals(window.KeyAliasId, keyAliasId, StringComparison.Ordinal)
                && !window.IsClosed
                && !IsTimestampExpired(window.ExpiresAt, asOf))
            {
                count++;
            }
        }

        return count;
    }

    private static int FindBindingIndex(
        IReadOnlyList<ConfidentialAliasBindingRecord> bindings,
        string fieldId,
        string canonicalToken)
    {
        for (int index = 0; index < bindings.Count; index++)
        {
            if (string.Equals(bindings[index].FieldId, fieldId, StringComparison.Ordinal)
                && string.Equals(bindings[index].CanonicalToken, canonicalToken, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    private static int FindAliasIndex(
        IReadOnlyList<ConfidentialAliasEntryRecord> aliases,
        string fieldId,
        string keyAliasId,
        string lookupToken)
    {
        for (int index = 0; index < aliases.Count; index++)
        {
            if (string.Equals(aliases[index].FieldId, fieldId, StringComparison.Ordinal)
                && string.Equals(aliases[index].KeyAliasId, keyAliasId, StringComparison.Ordinal)
                && string.Equals(aliases[index].LookupToken, lookupToken, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    private static int FindWindowIndex(
        IReadOnlyList<ConfidentialAliasWindowRecord> windows,
        string keyAliasId,
        string windowId,
        ConfidentialKeyWindowKind kind)
    {
        for (int index = 0; index < windows.Count; index++)
        {
            if (windows[index].Kind == kind
                && string.Equals(windows[index].KeyAliasId, keyAliasId, StringComparison.Ordinal)
                && string.Equals(windows[index].WindowId, windowId, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    private static ConfidentialCorrelationToken ParseStoredToken(string tokenValue)
        => ConfidentialCorrelationToken.TryParse(tokenValue, out ConfidentialCorrelationToken? parsed)
            ? parsed
            : throw new InvalidOperationException("Persisted confidential alias store contains an invalid correlation token.");

    private sealed class SkipWriteException : Exception;
}
