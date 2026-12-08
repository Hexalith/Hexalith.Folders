using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Strictly token-only, tenant-scoped transactional store seam for confidential correlation bindings,
/// lookup aliases, and key-alias lease/retry windows. No cleartext values or raw HMAC key bytes may cross this seam.
/// </summary>
internal interface IConfidentialAliasStore
{
    /// <summary>
    /// Looks up all existing alias entries matching the supplied tenant, field, and candidate <c>(keyAliasId, lookupToken)</c> pairs.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="canonicalFieldId">The canonical field identifier.</param>
    /// <param name="candidates">The candidate key alias and lookup token pairs evaluated by the caller.</param>
    /// <param name="asOf">The deterministic UTC evaluation timestamp.</param>
    /// <returns>All matching alias entries, including expired, removed, or non-live entries for fail-closed inspection.</returns>
    IReadOnlyList<ConfidentialAliasLookupMatch> FindLookupMatches(
        string tenantId,
        string canonicalFieldId,
        IReadOnlyCollection<(string KeyAliasId, ConfidentialCorrelationToken LookupToken)> candidates,
        DateTimeOffset asOf);

    /// <summary>
    /// Atomically creates a new live canonical binding and its active-key lookup alias when no unreachable live bindings or collisions exist.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="canonicalFieldId">The canonical field identifier.</param>
    /// <param name="activeKeyAliasId">The tenant's active key alias identifier.</param>
    /// <param name="canonicalToken">The newly minted immutable canonical correlation token.</param>
    /// <param name="evaluatedLiveKeyAliasIds">The set of live active and overlap key alias identifiers evaluated prior to minting.</param>
    /// <param name="createdAt">The deterministic UTC creation timestamp.</param>
    /// <param name="bindingExpiresAt">Optional expiration timestamp for the binding.</param>
    /// <param name="aliasExpiresAt">Optional expiration timestamp for the active lookup alias.</param>
    /// <returns>The atomic commit outcome.</returns>
    ConfidentialAliasStoreCommitOutcome TryMintBindingAndAlias(
        string tenantId,
        string canonicalFieldId,
        string activeKeyAliasId,
        ConfidentialCorrelationToken canonicalToken,
        IReadOnlySet<string> evaluatedLiveKeyAliasIds,
        DateTimeOffset createdAt,
        DateTimeOffset? bindingExpiresAt = null,
        DateTimeOffset? aliasExpiresAt = null);

    /// <summary>
    /// Atomically attaches an active-key lookup alias to an existing live canonical correlation token without rewriting the canonical token.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="canonicalFieldId">The canonical field identifier.</param>
    /// <param name="activeKeyAliasId">The tenant's active key alias identifier.</param>
    /// <param name="activeLookupToken">The lookup token derived under the active key.</param>
    /// <param name="canonicalToken">The existing immutable canonical correlation token.</param>
    /// <param name="promotedAt">The deterministic UTC promotion timestamp.</param>
    /// <param name="aliasExpiresAt">Optional expiration timestamp for the active lookup alias.</param>
    /// <returns>The atomic commit outcome.</returns>
    ConfidentialAliasStoreCommitOutcome TryPromoteActiveAlias(
        string tenantId,
        string canonicalFieldId,
        string activeKeyAliasId,
        ConfidentialCorrelationToken activeLookupToken,
        ConfidentialCorrelationToken canonicalToken,
        DateTimeOffset promotedAt,
        DateTimeOffset? aliasExpiresAt = null);

    /// <summary>
    /// Retrieves all lookup aliases associated with an immutable canonical correlation token along with its effective binding state.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="canonicalFieldId">The canonical field identifier.</param>
    /// <param name="canonicalToken">The canonical correlation token to inspect.</param>
    /// <param name="asOf">The deterministic UTC evaluation timestamp.</param>
    /// <param name="bindingState">The effective binding lifecycle state at <paramref name="asOf"/>, or <see langword="null"/> if not found.</param>
    /// <returns>All lookup alias entries pointing to <paramref name="canonicalToken"/>.</returns>
    IReadOnlyList<ConfidentialAliasLookupMatch> GetAliasesForCanonicalToken(
        string tenantId,
        string canonicalFieldId,
        ConfidentialCorrelationToken canonicalToken,
        DateTimeOffset asOf,
        out ConfidentialBindingLifecycleState? bindingState);

    /// <summary>
    /// Determines whether any live binding in <c>(tenantId, canonicalFieldId)</c> has no usable lookup alias under <paramref name="liveKeyAliasIds"/>.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="canonicalFieldId">The canonical field identifier.</param>
    /// <param name="liveKeyAliasIds">The set of currently live (active and overlap) key alias identifiers.</param>
    /// <param name="asOf">The deterministic UTC evaluation timestamp.</param>
    /// <returns><see langword="true"/> if at least one live binding is unreachable; otherwise <see langword="false"/>.</returns>
    bool HasUnreachableLiveBinding(
        string tenantId,
        string canonicalFieldId,
        IReadOnlySet<string> liveKeyAliasIds,
        DateTimeOffset asOf);

    /// <summary>
    /// Updates the lifecycle state of a canonical token binding (for example, marking it expired or deleted).
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="canonicalFieldId">The canonical field identifier.</param>
    /// <param name="canonicalToken">The canonical correlation token.</param>
    /// <param name="newState">The target lifecycle state.</param>
    /// <param name="changedAt">The deterministic UTC change timestamp.</param>
    /// <returns><see langword="true"/> if the binding existed and was updated; otherwise <see langword="false"/>.</returns>
    bool TrySetBindingState(
        string tenantId,
        string canonicalFieldId,
        ConfidentialCorrelationToken canonicalToken,
        ConfidentialBindingLifecycleState newState,
        DateTimeOffset changedAt);

    /// <summary>
    /// Explicitly expires a lookup alias at <paramref name="expiredAt"/> so subsequent lookups fail closed.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="canonicalFieldId">The canonical field identifier.</param>
    /// <param name="keyAliasId">The key alias identifier owning the lookup alias.</param>
    /// <param name="lookupToken">The lookup correlation token.</param>
    /// <param name="expiredAt">The deterministic UTC expiration timestamp.</param>
    /// <returns><see langword="true"/> if the lookup alias existed and was expired; otherwise <see langword="false"/>.</returns>
    bool TryExpireLookupAlias(
        string tenantId,
        string canonicalFieldId,
        string keyAliasId,
        ConfidentialCorrelationToken lookupToken,
        DateTimeOffset expiredAt);

    /// <summary>
    /// Explicitly marks a lookup alias removed at <paramref name="removedAt"/> so subsequent lookups fail closed.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="canonicalFieldId">The canonical field identifier.</param>
    /// <param name="keyAliasId">The key alias identifier owning the lookup alias.</param>
    /// <param name="lookupToken">The lookup correlation token.</param>
    /// <param name="removedAt">The deterministic UTC removal timestamp.</param>
    /// <returns><see langword="true"/> if the lookup alias existed and was marked removed; otherwise <see langword="false"/>.</returns>
    bool TryRemoveLookupAlias(
        string tenantId,
        string canonicalFieldId,
        string keyAliasId,
        ConfidentialCorrelationToken lookupToken,
        DateTimeOffset removedAt);

    /// <summary>
    /// Registers an open lease or retry window against a tenant key alias.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The key alias identifier referenced by the operational window.</param>
    /// <param name="windowId">An opaque identifier for the lease or retry window.</param>
    /// <param name="kind">Whether the window is a lease or retry window.</param>
    /// <param name="openedAt">The deterministic UTC open timestamp.</param>
    /// <param name="expiresAt">Optional expiration timestamp for the operational window.</param>
    void RegisterOpenWindow(
        string tenantId,
        string keyAliasId,
        string windowId,
        ConfidentialKeyWindowKind kind,
        DateTimeOffset openedAt,
        DateTimeOffset? expiresAt = null);

    /// <summary>
    /// Closes a previously registered lease or retry window against a tenant key alias.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The key alias identifier referenced by the operational window.</param>
    /// <param name="windowId">The opaque identifier for the lease or retry window.</param>
    /// <param name="kind">Whether the window is a lease or retry window.</param>
    /// <param name="closedAt">The deterministic UTC close timestamp.</param>
    /// <returns><see langword="true"/> if the window existed and was closed; otherwise <see langword="false"/>.</returns>
    bool TryCloseWindow(
        string tenantId,
        string keyAliasId,
        string windowId,
        ConfidentialKeyWindowKind kind,
        DateTimeOffset closedAt);

    /// <summary>
    /// Closes a previously registered lease or retry window across all tracked key aliases for <paramref name="tenantId"/>,
    /// including key aliases that have since rotated, expired, or been removed from the active key ring.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="windowId">The opaque identifier for the lease or retry window.</param>
    /// <param name="kind">Whether the window is a lease or retry window.</param>
    /// <param name="closedAt">The deterministic UTC close timestamp.</param>
    /// <returns>The number of open operational windows closed across tracked key aliases.</returns>
    int CloseWindowAcrossTrackedAliases(
        string tenantId,
        string windowId,
        ConfidentialKeyWindowKind kind,
        DateTimeOffset closedAt);

    /// <summary>
    /// Captures a tenant-wide active-alias coverage and open lease/retry snapshot for governed key-alias retirement.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="retiringKeyAliasId">The key alias being evaluated for retirement.</param>
    /// <param name="activeKeyAliasId">The tenant's active key alias required to cover all live bindings.</param>
    /// <param name="asOf">The deterministic UTC evaluation timestamp.</param>
    /// <returns>A coverage and operational-window snapshot for retirement gating.</returns>
    ConfidentialRetirementCoverageSnapshot GetRetirementCoverageSnapshot(
        string tenantId,
        string retiringKeyAliasId,
        string activeKeyAliasId,
        DateTimeOffset asOf);
}
