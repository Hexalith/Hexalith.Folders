using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Coordinates alias-safe confidential value correlation, transactional active-key promotion,
/// atomic active-key rotation, canonical-token evaluation, and governed key-alias retirement.
/// </summary>
internal sealed class ConfidentialAliasCorrelationService
{
    private readonly ConfidentialTenantKeyRing _keyRing;
    private readonly IConfidentialAliasStore _aliasStore;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConfidentialAliasCorrelationService"/> class.
    /// </summary>
    /// <param name="keyRing">The tenant-scoped key ring owning 256-bit HMAC keys and read/write synchronization.</param>
    /// <param name="aliasStore">The strictly token-only transactional alias and binding store.</param>
    internal ConfidentialAliasCorrelationService(
        ConfidentialTenantKeyRing keyRing,
        IConfidentialAliasStore aliasStore)
    {
        ArgumentNullException.ThrowIfNull(keyRing);
        ArgumentNullException.ThrowIfNull(aliasStore);

        _keyRing = keyRing;
        _aliasStore = aliasStore;
    }

    /// <summary>
    /// Atomically rotates a tenant's active key to a new 256-bit key and transitions the previous active key to overlap.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="newKeyAliasId">The new tenant-unique key alias identifier.</param>
    /// <param name="newKeyBytes">The new 256-bit HMAC key material.</param>
    /// <param name="rotatedAt">The deterministic UTC rotation timestamp.</param>
    /// <param name="expiresAt">Optional expiration timestamp strictly later than <paramref name="rotatedAt"/>.</param>
    internal void RotateActiveKey(
        string tenantId,
        string newKeyAliasId,
        ReadOnlySpan<byte> newKeyBytes,
        DateTimeOffset rotatedAt,
        DateTimeOffset? expiresAt = null)
        => _keyRing.RotateActiveKey(tenantId, newKeyAliasId, newKeyBytes, rotatedAt, expiresAt);

    /// <summary>
    /// Explicitly expires a live tenant key alias and immediately zeroes its key bytes.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The key alias identifier to expire.</param>
    /// <param name="expiredAt">The deterministic UTC expiration timestamp.</param>
    /// <returns><see langword="true"/> if the key alias transitioned to <see cref="ConfidentialKeyAliasState.Expired"/>; otherwise <see langword="false"/>.</returns>
    internal bool ExpireKeyAlias(string tenantId, string keyAliasId, DateTimeOffset expiredAt)
        => _keyRing.ExpireKeyAlias(tenantId, keyAliasId, expiredAt);

    /// <summary>
    /// Explicitly removes a live tenant key alias and immediately zeroes its key bytes.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The key alias identifier to remove.</param>
    /// <param name="removedAt">The deterministic UTC removal timestamp.</param>
    /// <returns><see langword="true"/> if the key alias transitioned to <see cref="ConfidentialKeyAliasState.Removed"/>; otherwise <see langword="false"/>.</returns>
    internal bool RemoveKeyAlias(string tenantId, string keyAliasId, DateTimeOffset removedAt)
        => _keyRing.RemoveKeyAlias(tenantId, keyAliasId, removedAt);

    /// <summary>
    /// Sweeps all keys for a tenant against <paramref name="asOf"/> and zeroes any newly expired keys.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="asOf">The deterministic UTC evaluation timestamp.</param>
    /// <returns>The number of keys currently in the <see cref="ConfidentialKeyAliasState.Expired"/> state for the tenant.</returns>
    internal int ExpireKeysAsOf(string tenantId, DateTimeOffset asOf)
        => _keyRing.ExpireKeysAsOf(tenantId, asOf);

    /// <summary>
    /// Correlates an authorized transient confidential value under active and overlap keys,
    /// promoting overlap matches transactionally to the active key or minting a new canonical token when safe.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="canonicalFieldId">The canonical field identifier.</param>
    /// <param name="value">The transient confidential value; never stored or echoed.</param>
    /// <param name="asOf">The deterministic UTC evaluation timestamp.</param>
    /// <param name="bindingExpiresAt">Optional expiration timestamp applied only when minting a new binding.</param>
    /// <param name="aliasExpiresAt">Optional expiration timestamp applied when writing an active-key lookup alias.</param>
    /// <returns>The non-disclosing correlation result.</returns>
    internal ConfidentialCorrelationResult CorrelateOrMint(
        string tenantId,
        string canonicalFieldId,
        string value,
        DateTimeOffset asOf,
        DateTimeOffset? bindingExpiresAt = null,
        DateTimeOffset? aliasExpiresAt = null)
        => CorrelateCore(tenantId, canonicalFieldId, value, asOf, allowMint: true, bindingExpiresAt, aliasExpiresAt);

    /// <summary>
    /// Correlates an authorized transient confidential value against existing bindings without minting a new canonical token,
    /// promoting overlap matches transactionally to the active key.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="canonicalFieldId">The canonical field identifier.</param>
    /// <param name="value">The transient confidential value; never stored or echoed.</param>
    /// <param name="asOf">The deterministic UTC evaluation timestamp.</param>
    /// <param name="aliasExpiresAt">Optional expiration timestamp applied when promoting an active-key lookup alias.</param>
    /// <returns>The non-disclosing correlation result.</returns>
    internal ConfidentialCorrelationResult CorrelateExisting(
        string tenantId,
        string canonicalFieldId,
        string value,
        DateTimeOffset asOf,
        DateTimeOffset? aliasExpiresAt = null)
        => CorrelateCore(tenantId, canonicalFieldId, value, asOf, allowMint: false, bindingExpiresAt: null, aliasExpiresAt);

    /// <summary>
    /// Evaluates an immutable canonical correlation token without cleartext input,
    /// ensuring expired, removed, or uncovered aliases always fail safely as <see cref="ConfidentialDisclosureState.Withheld"/>.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="canonicalFieldId">The canonical field identifier.</param>
    /// <param name="canonicalToken">The immutable canonical correlation token to evaluate.</param>
    /// <param name="asOf">The deterministic UTC evaluation timestamp.</param>
    /// <returns>The non-disclosing evaluation result, always preserving <see cref="ConfidentialDisclosureState.Withheld"/>.</returns>
    internal ConfidentialCorrelationResult EvaluateCanonicalToken(
        string tenantId,
        string canonicalFieldId,
        ConfidentialCorrelationToken canonicalToken,
        DateTimeOffset asOf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentNullException.ThrowIfNull(canonicalToken);

        return _keyRing.ExecuteWithReadScope(() =>
        {
            (ConfidentialTenantKeyMaterial? activeKey, _, bool hasExpiredOrRemovedKeys, _) =
                _keyRing.GetEvaluationSnapshotLocked(tenantId, asOf);
            string? activeKeyAliasId = activeKey?.KeyAliasId;

            IReadOnlyList<ConfidentialAliasLookupMatch> aliases = _aliasStore.GetAliasesForCanonicalToken(
                tenantId,
                canonicalFieldId,
                canonicalToken,
                asOf,
                out ConfidentialBindingLifecycleState? bindingState);

            if (bindingState is null || bindingState != ConfidentialBindingLifecycleState.Live)
            {
                return new ConfidentialCorrelationResult(
                    ConfidentialCorrelationStatus.AliasExpiredOrRemoved,
                    ConfidentialDisclosureState.Withheld,
                    canonicalToken,
                    MatchedKeyAliasId: null,
                    ActiveKeyAliasId: activeKeyAliasId,
                    AliasPromoted: false);
            }

            if (activeKeyAliasId is not null)
            {
                foreach (ConfidentialAliasLookupMatch alias in aliases)
                {
                    if (string.Equals(alias.KeyAliasId, activeKeyAliasId, StringComparison.Ordinal) && alias.IsUsable)
                    {
                        return new ConfidentialCorrelationResult(
                            ConfidentialCorrelationStatus.MatchedActiveAlias,
                            ConfidentialDisclosureState.Withheld,
                            canonicalToken,
                            MatchedKeyAliasId: activeKeyAliasId,
                            ActiveKeyAliasId: activeKeyAliasId,
                            AliasPromoted: false);
                    }
                }
            }

            bool anyAliasExpiredOrRemoved = activeKeyAliasId is null && hasExpiredOrRemovedKeys;
            foreach (ConfidentialAliasLookupMatch alias in aliases)
            {
                if (alias.IsAliasExpired || alias.IsAliasRemoved)
                {
                    anyAliasExpiredOrRemoved = true;
                    break;
                }

                ConfidentialKeyAliasState? keyState = _keyRing.GetKeyStateLocked(tenantId, alias.KeyAliasId, asOf);
                if (keyState is null or ConfidentialKeyAliasState.Expired or ConfidentialKeyAliasState.Removed)
                {
                    anyAliasExpiredOrRemoved = true;
                    break;
                }
            }

            ConfidentialCorrelationStatus status = anyAliasExpiredOrRemoved || aliases.Count == 0
                ? ConfidentialCorrelationStatus.AliasExpiredOrRemoved
                : activeKeyAliasId is null
                    ? ConfidentialCorrelationStatus.NoActiveKey
                    : ConfidentialCorrelationStatus.IncompleteCoverage;

            return new ConfidentialCorrelationResult(
                status,
                ConfidentialDisclosureState.Withheld,
                canonicalToken,
                MatchedKeyAliasId: null,
                ActiveKeyAliasId: activeKeyAliasId,
                AliasPromoted: false);
        });
    }

    /// <summary>
    /// Attempts governed retirement of a non-active key alias, failing closed unless all live bindings
    /// have active-key alias coverage and all lease and retry windows for the key alias are closed.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The key alias identifier requested for retirement.</param>
    /// <param name="retiredAt">The deterministic UTC retirement timestamp.</param>
    /// <returns>The non-disclosing retirement outcome and blocking counts.</returns>
    internal ConfidentialKeyRetirementResult TryRetireKeyAlias(
        string tenantId,
        string keyAliasId,
        DateTimeOffset retiredAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);

        return _keyRing.ExecuteWithWriteScope(() =>
        {
            ConfidentialKeyAliasState? targetState = _keyRing.GetKeyStateLocked(tenantId, keyAliasId, retiredAt);
            if (targetState is null)
            {
                return new ConfidentialKeyRetirementResult(
                    ConfidentialKeyRetirementStatus.KeyAliasNotFound,
                    keyAliasId,
                    UncoveredLiveBindingCount: 0,
                    OpenLeaseCount: 0,
                    OpenRetryCount: 0);
            }

            if (targetState == ConfidentialKeyAliasState.Retired)
            {
                return new ConfidentialKeyRetirementResult(
                    ConfidentialKeyRetirementStatus.AlreadyClosed,
                    keyAliasId,
                    UncoveredLiveBindingCount: 0,
                    OpenLeaseCount: 0,
                    OpenRetryCount: 0);
            }

            if (targetState == ConfidentialKeyAliasState.Active)
            {
                return new ConfidentialKeyRetirementResult(
                    ConfidentialKeyRetirementStatus.CannotRetireActiveKey,
                    keyAliasId,
                    UncoveredLiveBindingCount: 0,
                    OpenLeaseCount: 0,
                    OpenRetryCount: 0);
            }

            string? activeKeyAliasId = _keyRing.GetActiveKeyAliasIdLocked(tenantId, retiredAt);
            if (activeKeyAliasId is null)
            {
                return new ConfidentialKeyRetirementResult(
                    ConfidentialKeyRetirementStatus.NoActiveKey,
                    keyAliasId,
                    UncoveredLiveBindingCount: 0,
                    OpenLeaseCount: 0,
                    OpenRetryCount: 0);
            }

            ConfidentialRetirementCoverageSnapshot snapshot = _aliasStore.GetRetirementCoverageSnapshot(
                tenantId,
                keyAliasId,
                activeKeyAliasId,
                retiredAt);

            if (snapshot.UncoveredLiveBindingCount > 0)
            {
                return new ConfidentialKeyRetirementResult(
                    ConfidentialKeyRetirementStatus.IncompleteActiveAliasCoverage,
                    keyAliasId,
                    snapshot.UncoveredLiveBindingCount,
                    snapshot.OpenLeaseCount,
                    snapshot.OpenRetryCount);
            }

            if (snapshot.OpenLeaseCount > 0 || snapshot.OpenRetryCount > 0)
            {
                return new ConfidentialKeyRetirementResult(
                    ConfidentialKeyRetirementStatus.OpenLeasesOrRetries,
                    keyAliasId,
                    snapshot.UncoveredLiveBindingCount,
                    snapshot.OpenLeaseCount,
                    snapshot.OpenRetryCount);
            }

            if (targetState is ConfidentialKeyAliasState.Expired or ConfidentialKeyAliasState.Removed)
            {
                return new ConfidentialKeyRetirementResult(
                    ConfidentialKeyRetirementStatus.AlreadyClosed,
                    keyAliasId,
                    UncoveredLiveBindingCount: 0,
                    OpenLeaseCount: 0,
                    OpenRetryCount: 0);
            }

            if (_keyRing.TryMarkKeyRetiredLocked(tenantId, keyAliasId, retiredAt))
            {
                return new ConfidentialKeyRetirementResult(
                    ConfidentialKeyRetirementStatus.Retired,
                    keyAliasId,
                    UncoveredLiveBindingCount: 0,
                    OpenLeaseCount: 0,
                    OpenRetryCount: 0);
            }

            ConfidentialKeyAliasState? observedState = _keyRing.GetKeyStateLocked(tenantId, keyAliasId, retiredAt);
            ConfidentialKeyRetirementStatus failureStatus = observedState switch
            {
                null => ConfidentialKeyRetirementStatus.KeyAliasNotFound,
                ConfidentialKeyAliasState.Active => ConfidentialKeyRetirementStatus.CannotRetireActiveKey,
                _ => ConfidentialKeyRetirementStatus.AlreadyClosed,
            };

            return new ConfidentialKeyRetirementResult(
                failureStatus,
                keyAliasId,
                UncoveredLiveBindingCount: 0,
                OpenLeaseCount: 0,
                OpenRetryCount: 0);
        });
    }

    /// <summary>
    /// Returns a metadata-only diagnostic label without sensitive values or key material.
    /// </summary>
    /// <returns>A fixed non-disclosing label.</returns>
    public override string ToString() => nameof(ConfidentialAliasCorrelationService);

    private ConfidentialCorrelationResult CorrelateCore(
        string tenantId,
        string canonicalFieldId,
        string value,
        DateTimeOffset asOf,
        bool allowMint,
        DateTimeOffset? bindingExpiresAt,
        DateTimeOffset? aliasExpiresAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentNullException.ThrowIfNull(value);

        return _keyRing.ExecuteWithReadScope(() =>
        {
            (ConfidentialTenantKeyMaterial? activeKey, IReadOnlyList<ConfidentialTenantKeyMaterial> overlapKeys, bool hasExpiredOrRemovedKeys, int activeKeyCount) =
                _keyRing.GetEvaluationSnapshotLocked(tenantId, asOf);

            if (activeKeyCount > 1)
            {
                return FailClosed(ConfidentialCorrelationStatus.AmbiguousMatch, activeKeyAliasId: null);
            }

            if (activeKey is null)
            {
                return FailClosed(
                    hasExpiredOrRemovedKeys
                        ? ConfidentialCorrelationStatus.AliasExpiredOrRemoved
                        : ConfidentialCorrelationStatus.NoActiveKey,
                    activeKeyAliasId: null);
            }

            if (!activeKey.TryTokenize(tenantId, canonicalFieldId, value, asOf, out ConfidentialCorrelationToken? activeLookupToken, out _))
            {
                return FailClosed(ConfidentialCorrelationStatus.AliasExpiredOrRemoved, activeKeyAliasId: null);
            }

            string activeKeyAliasId = activeKey.KeyAliasId;
            List<(string KeyAliasId, ConfidentialCorrelationToken LookupToken)> candidates = [(activeKeyAliasId, activeLookupToken!)];
            HashSet<string> evaluatedLiveKeyAliasIds = new(StringComparer.Ordinal) { activeKeyAliasId };
            bool encounteredExpiredOrRemovedKey = hasExpiredOrRemovedKeys;

            foreach (ConfidentialTenantKeyMaterial overlapKey in overlapKeys)
            {
                if (overlapKey.TryTokenize(tenantId, canonicalFieldId, value, asOf, out ConfidentialCorrelationToken? overlapLookupToken, out ConfidentialKeyAliasState observedState))
                {
                    candidates.Add((overlapKey.KeyAliasId, overlapLookupToken!));
                    _ = evaluatedLiveKeyAliasIds.Add(overlapKey.KeyAliasId);
                }
                else if (observedState is ConfidentialKeyAliasState.Expired or ConfidentialKeyAliasState.Removed)
                {
                    encounteredExpiredOrRemovedKey = true;
                }
            }

            IReadOnlyList<ConfidentialAliasLookupMatch> matches = _aliasStore.FindLookupMatches(
                tenantId,
                canonicalFieldId,
                candidates,
                asOf);

            List<ConfidentialAliasLookupMatch> usableMatches = [];
            List<ConfidentialAliasLookupMatch> expiredOrRemovedMatches = [];
            List<ConfidentialAliasLookupMatch> activeKeyMatches = [];

            foreach (ConfidentialAliasLookupMatch match in matches)
            {
                if (string.Equals(match.KeyAliasId, activeKeyAliasId, StringComparison.Ordinal))
                {
                    activeKeyMatches.Add(match);
                }

                if (match.IsUsable)
                {
                    usableMatches.Add(match);
                }
                else if (match.IsAliasExpired || match.IsAliasRemoved)
                {
                    expiredOrRemovedMatches.Add(match);
                }
            }

            HashSet<string> distinctUsableCanonicalTokens = new(StringComparer.Ordinal);
            foreach (ConfidentialAliasLookupMatch match in usableMatches)
            {
                _ = distinctUsableCanonicalTokens.Add(match.CanonicalToken.Value);
            }

            if (distinctUsableCanonicalTokens.Count > 1)
            {
                return FailClosed(ConfidentialCorrelationStatus.AmbiguousMatch, activeKeyAliasId);
            }

            if (usableMatches.Count > 0)
            {
                ConfidentialCorrelationToken matchedCanonicalToken = usableMatches[0].CanonicalToken;

                foreach (ConfidentialAliasLookupMatch expiredOrRemoved in expiredOrRemovedMatches)
                {
                    if (expiredOrRemoved.BindingState == ConfidentialBindingLifecycleState.Live
                        && !string.Equals(expiredOrRemoved.CanonicalToken.Value, matchedCanonicalToken.Value, StringComparison.Ordinal))
                    {
                        return FailClosed(ConfidentialCorrelationStatus.AmbiguousMatch, activeKeyAliasId);
                    }
                }

                foreach (ConfidentialAliasLookupMatch activeMatch in activeKeyMatches)
                {
                    if (!string.Equals(activeMatch.CanonicalToken.Value, matchedCanonicalToken.Value, StringComparison.Ordinal))
                    {
                        return FailClosed(ConfidentialCorrelationStatus.AliasCollision, activeKeyAliasId);
                    }
                }

                foreach (ConfidentialAliasLookupMatch match in usableMatches)
                {
                    if (string.Equals(match.KeyAliasId, activeKeyAliasId, StringComparison.Ordinal))
                    {
                        return new ConfidentialCorrelationResult(
                            ConfidentialCorrelationStatus.MatchedActiveAlias,
                            ConfidentialDisclosureState.Withheld,
                            matchedCanonicalToken,
                            MatchedKeyAliasId: activeKeyAliasId,
                            ActiveKeyAliasId: activeKeyAliasId,
                            AliasPromoted: false);
                    }
                }

                foreach (ConfidentialAliasLookupMatch activeMatch in activeKeyMatches)
                {
                    if (activeMatch.IsAliasExpired || activeMatch.IsAliasRemoved)
                    {
                        return FailClosed(ConfidentialCorrelationStatus.AliasExpiredOrRemoved, activeKeyAliasId);
                    }
                }

                ConfidentialAliasStoreCommitOutcome promotionOutcome = _aliasStore.TryPromoteActiveAlias(
                    tenantId,
                    canonicalFieldId,
                    activeKeyAliasId,
                    activeLookupToken!,
                    matchedCanonicalToken,
                    asOf,
                    aliasExpiresAt);

                return promotionOutcome switch
                {
                    ConfidentialAliasStoreCommitOutcome.Committed or ConfidentialAliasStoreCommitOutcome.IdempotentMatch =>
                        new ConfidentialCorrelationResult(
                            ConfidentialCorrelationStatus.MatchedPreviousKeyPromoted,
                            ConfidentialDisclosureState.Withheld,
                            matchedCanonicalToken,
                            MatchedKeyAliasId: usableMatches[0].KeyAliasId,
                            ActiveKeyAliasId: activeKeyAliasId,
                            AliasPromoted: true),
                    ConfidentialAliasStoreCommitOutcome.AliasCollision =>
                        FailClosed(ConfidentialCorrelationStatus.AliasCollision, activeKeyAliasId),
                    _ =>
                        FailClosed(ConfidentialCorrelationStatus.AliasExpiredOrRemoved, activeKeyAliasId),
                };
            }

            if (expiredOrRemovedMatches.Count > 0)
            {
                return FailClosed(ConfidentialCorrelationStatus.AliasExpiredOrRemoved, activeKeyAliasId);
            }

            foreach (ConfidentialAliasLookupMatch match in matches)
            {
                if (match.BindingState != ConfidentialBindingLifecycleState.Live)
                {
                    return FailClosed(ConfidentialCorrelationStatus.AliasExpiredOrRemoved, activeKeyAliasId);
                }
            }

            foreach (ConfidentialAliasLookupMatch activeMatch in activeKeyMatches)
            {
                if (!string.Equals(activeMatch.CanonicalToken.Value, activeLookupToken!.Value, StringComparison.Ordinal))
                {
                    return FailClosed(ConfidentialCorrelationStatus.AliasCollision, activeKeyAliasId);
                }
            }

            if (_aliasStore.HasUnreachableLiveBinding(tenantId, canonicalFieldId, evaluatedLiveKeyAliasIds, asOf))
            {
                return FailClosed(
                    encounteredExpiredOrRemovedKey
                        ? ConfidentialCorrelationStatus.AliasExpiredOrRemoved
                        : ConfidentialCorrelationStatus.IncompleteCoverage,
                    activeKeyAliasId);
            }

            if (!allowMint)
            {
                return new ConfidentialCorrelationResult(
                    ConfidentialCorrelationStatus.NotFound,
                    ConfidentialDisclosureState.Absent,
                    CanonicalToken: null,
                    MatchedKeyAliasId: null,
                    ActiveKeyAliasId: activeKeyAliasId,
                    AliasPromoted: false);
            }

            ConfidentialAliasStoreCommitOutcome mintOutcome = _aliasStore.TryMintBindingAndAlias(
                tenantId,
                canonicalFieldId,
                activeKeyAliasId,
                activeLookupToken!,
                evaluatedLiveKeyAliasIds,
                asOf,
                bindingExpiresAt,
                aliasExpiresAt);

            return mintOutcome switch
            {
                ConfidentialAliasStoreCommitOutcome.Committed =>
                    new ConfidentialCorrelationResult(
                        ConfidentialCorrelationStatus.MintedNew,
                        ConfidentialDisclosureState.Withheld,
                        activeLookupToken,
                        MatchedKeyAliasId: activeKeyAliasId,
                        ActiveKeyAliasId: activeKeyAliasId,
                        AliasPromoted: false),
                ConfidentialAliasStoreCommitOutcome.IdempotentMatch =>
                    new ConfidentialCorrelationResult(
                        ConfidentialCorrelationStatus.MatchedActiveAlias,
                        ConfidentialDisclosureState.Withheld,
                        activeLookupToken,
                        MatchedKeyAliasId: activeKeyAliasId,
                        ActiveKeyAliasId: activeKeyAliasId,
                        AliasPromoted: false),
                ConfidentialAliasStoreCommitOutcome.AliasCollision =>
                    FailClosed(ConfidentialCorrelationStatus.AliasCollision, activeKeyAliasId),
                _ =>
                    FailClosed(
                        encounteredExpiredOrRemovedKey
                            ? ConfidentialCorrelationStatus.AliasExpiredOrRemoved
                            : ConfidentialCorrelationStatus.IncompleteCoverage,
                        activeKeyAliasId),
            };
        });
    }

    private static ConfidentialCorrelationResult FailClosed(
        ConfidentialCorrelationStatus status,
        string? activeKeyAliasId)
        => new(
            status,
            ConfidentialDisclosureState.Withheld,
            CanonicalToken: null,
            MatchedKeyAliasId: null,
            ActiveKeyAliasId: activeKeyAliasId,
            AliasPromoted: false);
}
