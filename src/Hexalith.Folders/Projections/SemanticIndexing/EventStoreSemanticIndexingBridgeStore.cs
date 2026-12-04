using System.Text.Json;

using Hexalith.EventStore.Client.Projections;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Projections.FolderList;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hexalith.Folders.Projections.SemanticIndexing;

/// <summary>
/// EventStore-backed semantic-indexing bridge over Dapr <c>statestore</c>. Persists only through
/// <see cref="IReadModelStore"/> and <see cref="ReadModelWritePolicy"/> using today's tenant-prefixed
/// keys. This is the only <see cref="ISemanticIndexingBridgeReadModel"/> implementation that reports
/// <see cref="IsAvailable"/> as <see langword="true"/>. Hosts that do not override the core
/// <c>TryAdd</c> keep <see cref="UnavailableSemanticIndexingBridgeReadModel"/>.
/// </summary>
public sealed class EventStoreSemanticIndexingBridgeStore : ISemanticIndexingBridgeReadModel, ISemanticIndexingBridgeWriter
{
    /// <summary>Dapr state-store name used for every bridge read and write.</summary>
    public const string StateStoreName = "statestore";

    /// <summary>
    /// Maximum number of recently tombstoned file-version keys retained in a folder index so
    /// <see cref="ListFolderAsync"/> preserves recent <see cref="SemanticIndexingBridgeStatus.Tombstoned"/>
    /// status visibility without unbounded N+1 reads over removed or archived history.
    /// </summary>
    public const int MaxRetainedTombstoneKeys = 64;

    private static readonly IReadOnlyDictionary<string, long> EmptyKeySequences =
        new Dictionary<string, long>(StringComparer.Ordinal);

    private readonly ILogger<EventStoreSemanticIndexingBridgeStore> _logger;
    private readonly IReadModelStore _store;

    /// <summary>
    /// Initializes a new <see cref="EventStoreSemanticIndexingBridgeStore"/> with a null logger.
    /// </summary>
    /// <param name="store">The EventStore read-model store.</param>
    public EventStoreSemanticIndexingBridgeStore(IReadModelStore store)
        : this(store, NullLogger<EventStoreSemanticIndexingBridgeStore>.Instance)
    {
    }

    /// <summary>
    /// Initializes a new <see cref="EventStoreSemanticIndexingBridgeStore"/>.
    /// </summary>
    /// <param name="store">The EventStore read-model store.</param>
    /// <param name="logger">The logger used by <see cref="ReadModelWritePolicy"/>.</param>
    public EventStoreSemanticIndexingBridgeStore(
        IReadModelStore store,
        ILogger<EventStoreSemanticIndexingBridgeStore> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(logger);

        _store = store;
        _logger = logger;
    }

    /// <inheritdoc />
    public bool IsAvailable => true;

    /// <inheritdoc />
    public async Task<SemanticIndexingBridgeEntry?> GetFileVersionAsync(
        SemanticIndexingFileVersionIdentity identity,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity);

        ReadModelEntry<SemanticIndexingBridgeEntry> result = await _store
            .GetAsync<SemanticIndexingBridgeEntry>(StateStoreName, identity.ReadModelKey, cancellationToken)
            .ConfigureAwait(false);

        return result.Value is { } entry
            && string.Equals(entry.Identity.ReadModelKey, identity.ReadModelKey, StringComparison.Ordinal)
            ? entry
            : null;
    }

    /// <inheritdoc />
    public async Task<SemanticIndexingBridgeEntry?> GetFileVersionByIdAsync(
        string managedTenantId,
        string folderId,
        string fileVersionId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(managedTenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(folderId);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileVersionId);

        ReadModelEntry<SemanticIndexingBridgeEntry> result = await _store
            .GetAsync<SemanticIndexingBridgeEntry>(
                StateStoreName,
                SemanticIndexingBridgeKeys.FileVersion(managedTenantId, folderId, fileVersionId),
                cancellationToken)
            .ConfigureAwait(false);

        return result.Value is { } entry
            && string.Equals(entry.Identity.ManagedTenantId, managedTenantId, StringComparison.Ordinal)
            && string.Equals(entry.Identity.FolderId, folderId, StringComparison.Ordinal)
            && string.Equals(entry.Identity.FileVersionId, fileVersionId, StringComparison.Ordinal)
            ? entry
            : null;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SemanticIndexingBridgeEntry>> ListFolderAsync(
        string managedTenantId,
        string folderId,
        CancellationToken cancellationToken = default)
        => (await ListFolderWithMetadataAsync(managedTenantId, folderId, cancellationToken).ConfigureAwait(false)).Entries;

    /// <inheritdoc />
    public async Task<SemanticIndexingBridgeFolderListing> ListFolderWithMetadataAsync(
        string managedTenantId,
        string folderId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(managedTenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(folderId);

        // IReadModelStore has no scan/enumerate primitive, so the tenant-prefixed folder index record is the only
        // safe enumeration mechanism: read the index, then fan out a point GetAsync per active entry key plus the
        // bounded recent-tombstone window (read-only — no ReadModelWritePolicy). The index key is tenant-prefixed
        // by construction; each loaded entry is additionally guarded against the requested (managedTenantId, folderId)
        // so a poisoned index can never surface a foreign tenant's or folder's entry (belt-and-braces, mirroring
        // IsSamePath's defense).
        ReadModelEntry<SemanticIndexingBridgeFolderIndex> index = await _store
            .GetAsync<SemanticIndexingBridgeFolderIndex>(StateStoreName, FolderIndexKey(managedTenantId, folderId), cancellationToken)
            .ConfigureAwait(false);
        if (index.Value is null)
        {
            return new SemanticIndexingBridgeFolderListing([], HasEvictedTombstones: false);
        }

        List<SemanticIndexingBridgeEntry> entries = [];
        foreach (string key in index.Value.GetEnumeratedKeys(MaxRetainedTombstoneKeys))
        {
            ReadModelEntry<SemanticIndexingBridgeEntry> current = await _store
                .GetAsync<SemanticIndexingBridgeEntry>(StateStoreName, key, cancellationToken)
                .ConfigureAwait(false);
            if (current.Value is { } entry && MatchesFolderIndexEntry(entry.Identity, key, managedTenantId, folderId))
            {
                entries.Add(entry);
            }
        }

        return new SemanticIndexingBridgeFolderListing(
            entries
                .OrderBy(static entry => entry.Identity.ReadModelKey, StringComparer.Ordinal)
                .ToArray(),
            index.Value.HasEvictedTombstones || index.Value.HasOverflowingTombstoneKeys(MaxRetainedTombstoneKeys));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SemanticIndexingBridgeEntry>> ApplyFolderEventsAsync(
        IReadOnlyCollection<FolderProjectionEnvelope> envelopes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);

        List<SemanticIndexingBridgeEntry> persisted = [];
        foreach (FolderProjectionEnvelope envelope in envelopes
            .Where(static envelope => envelope is not null)
            .OrderBy(static envelope => envelope.Sequence)
            .ThenBy(static envelope => envelope.Event?.GetType().Name, StringComparer.Ordinal))
        {
            if (!string.Equals(envelope.ManagedTenantId, envelope.Event.ManagedTenantId, StringComparison.Ordinal))
            {
                continue;
            }

            switch (envelope.Event)
            {
                case WorkspaceFileMutationAccepted accepted:
                    if (IsRemove(accepted))
                    {
                        persisted.AddRange(await ApplyRemoveFileEventAsync(envelope, accepted, cancellationToken).ConfigureAwait(false));
                    }
                    else
                    {
                        SemanticIndexingBridgeEntry entry = await ApplyFileEventAsync(envelope, accepted, cancellationToken).ConfigureAwait(false);
                        await SyncFileEntryFolderIndexAsync(entry, cancellationToken).ConfigureAwait(false);
                        persisted.Add(entry);
                    }

                    break;
                case WorkspaceCommitSucceeded succeeded:
                    persisted.AddRange(await ApplyFolderScopedEventAsync(envelope, succeeded.ManagedTenantId, succeeded.FolderId, cancellationToken).ConfigureAwait(false));
                    break;
                case WorkspaceCommitFailed failed:
                    persisted.AddRange(await ApplyFolderScopedEventAsync(envelope, failed.ManagedTenantId, failed.FolderId, cancellationToken).ConfigureAwait(false));
                    break;
                case FolderArchived archived:
                    persisted.AddRange(await ApplyFolderScopedEventAsync(envelope, archived.ManagedTenantId, archived.FolderId, cancellationToken).ConfigureAwait(false));
                    break;
                default:
                    SemanticIndexingBridgeProjection.Empty.Apply([envelope]);
                    break;
            }
        }

        return persisted;
    }

    /// <inheritdoc />
    public async Task<SemanticIndexingBridgeEntry?> RecordIndexingResultAsync(
        SemanticIndexingResultUpdate update,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        ReadModelEntry<SemanticIndexingBridgeEntry> existing = await _store
            .GetAsync<SemanticIndexingBridgeEntry>(StateStoreName, update.Identity.ReadModelKey, cancellationToken)
            .ConfigureAwait(false);
        if (existing.Value is null)
        {
            return null;
        }

        return await ReadModelWritePolicy.UpdateAsync<SemanticIndexingBridgeEntry>(
            _store,
            StateStoreName,
            update.Identity.ReadModelKey,
            current => current is null ? existing.Value : SemanticIndexingBridgeProjection.ApplyIndexingResult(current, update),
            new ReadModelWriteContext(
                "folders semantic indexing bridge",
                nameof(SemanticIndexingBridgeEntry),
                update.CorrelationId),
            _logger,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<SemanticIndexingBridgeEntry?> RecordRemovalEvidenceAsync(
        SemanticIndexingRemovalEvidenceUpdate update,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        ReadModelEntry<SemanticIndexingBridgeEntry> existing = await _store
            .GetAsync<SemanticIndexingBridgeEntry>(StateStoreName, update.Identity.ReadModelKey, cancellationToken)
            .ConfigureAwait(false);
        if (existing.Value is null)
        {
            return null;
        }

        SemanticIndexingBridgeEntry updated = await ReadModelWritePolicy.UpdateAsync<SemanticIndexingBridgeEntry>(
            _store,
            StateStoreName,
            update.Identity.ReadModelKey,
            current => current is null ? existing.Value : SemanticIndexingBridgeProjection.ApplyRemovalEvidence(current, update),
            new ReadModelWriteContext(
                "folders semantic indexing bridge removal evidence",
                nameof(SemanticIndexingBridgeEntry),
                update.CorrelationId),
            _logger,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (updated.Status is SemanticIndexingBridgeStatus.Tombstoned)
        {
            ReadModelEntry<SemanticIndexingBridgeFolderIndex> index = await _store
                .GetAsync<SemanticIndexingBridgeFolderIndex>(
                    StateStoreName,
                    FolderIndexKey(updated.Identity.ManagedTenantId, updated.Identity.FolderId),
                    cancellationToken)
                .ConfigureAwait(false);
            if (index.Value is not null)
            {
                string key = updated.Identity.ReadModelKey;
                bool inActiveIndex = index.Value.EntryKeys.Contains(key, StringComparer.Ordinal);
                bool inPendingRemovals = index.Value.PendingRemovalEntryKeys.Contains(key, StringComparer.Ordinal);
                bool inTombstones = index.Value.TombstonedEntryKeys.Contains(key, StringComparer.Ordinal);
                if (updated.Retryable)
                {
                    if (inActiveIndex || !inPendingRemovals || inTombstones)
                    {
                        await UpdateFolderIndexTombstonesAsync(
                            updated.Identity.ManagedTenantId,
                            updated.Identity.FolderId,
                            recentCompletedKeys: [],
                            legacyCompletedKeys: [],
                            pendingRemovalKeys: [key],
                            EmptyKeySequences,
                            update.CorrelationId,
                            cancellationToken).ConfigureAwait(false);
                    }
                }
                else if (inActiveIndex || inPendingRemovals)
                {
                    await UpdateFolderIndexTombstonesAsync(
                        updated.Identity.ManagedTenantId,
                        updated.Identity.FolderId,
                        recentCompletedKeys: [key],
                        legacyCompletedKeys: [],
                        pendingRemovalKeys: [],
                        new Dictionary<string, long>(StringComparer.Ordinal) { [key] = updated.Freshness.Watermark },
                        update.CorrelationId,
                        cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return updated;
    }

    private async Task<SemanticIndexingBridgeEntry> ApplyFileEventAsync(
        FolderProjectionEnvelope envelope,
        WorkspaceFileMutationAccepted accepted,
        CancellationToken cancellationToken)
    {
        SemanticIndexingFileVersionIdentity identity = SemanticIndexingFileVersionIdentity.From(accepted);
        if (!IsRemove(accepted))
        {
            // Validate an existing index before creating a row that the index could not enumerate.
            _ = await _store.GetAsync<SemanticIndexingBridgeFolderIndex>(
                StateStoreName, FolderIndexKey(identity.ManagedTenantId, identity.FolderId), cancellationToken)
                .ConfigureAwait(false);
        }

        return await ReadModelWritePolicy.UpdateAsync<SemanticIndexingBridgeEntry>(
            _store,
            StateStoreName,
            identity.ReadModelKey,
            current => Project(current, envelope, identity.ReadModelKey),
            new ReadModelWriteContext(
                "folders semantic indexing bridge",
                nameof(SemanticIndexingBridgeEntry),
                accepted.CorrelationId),
            _logger,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<SemanticIndexingBridgeEntry>> ApplyRemoveFileEventAsync(
        FolderProjectionEnvelope envelope,
        WorkspaceFileMutationAccepted accepted,
        CancellationToken cancellationToken)
    {
        SemanticIndexingFileVersionIdentity removeIdentity = SemanticIndexingFileVersionIdentity.From(accepted);
        ReadModelEntry<SemanticIndexingBridgeFolderIndex> index = await _store
            .GetAsync<SemanticIndexingBridgeFolderIndex>(StateStoreName, FolderIndexKey(removeIdentity.ManagedTenantId, removeIdentity.FolderId), cancellationToken)
            .ConfigureAwait(false);

        List<SemanticIndexingBridgeEntry> updated = [];
        List<string> legacyTombstonedKeys = [];
        List<string> legacyPendingRemovalKeys = [];
        List<string> newlyTombstonedKeys = [];
        Dictionary<string, long> completedKeySequences = new(StringComparer.Ordinal);
        List<SemanticIndexingBridgeEntry> duplicateTombstoneMatches = [];
        List<SemanticIndexingBridgeEntry> newerTombstoneMatches = [];

        bool suppressPhantomWrite = false;
        if (index.Value is not null)
        {
            foreach (string key in index.Value.GetActiveKeys())
            {
                ReadModelEntry<SemanticIndexingBridgeEntry> current = await _store
                    .GetAsync<SemanticIndexingBridgeEntry>(StateStoreName, key, cancellationToken)
                    .ConfigureAwait(false);
                if (current.Value is null
                    || !MatchesFolderIndexEntry(current.Value.Identity, key, removeIdentity.ManagedTenantId, removeIdentity.FolderId))
                {
                    continue;
                }

                if (current.Value.Status is SemanticIndexingBridgeStatus.Tombstoned)
                {
                    if (current.Value.Retryable)
                    {
                        legacyPendingRemovalKeys.Add(key);
                    }
                    else
                    {
                        legacyTombstonedKeys.Add(key);
                        RecordSequence(completedKeySequences, key, current.Value.Freshness.Watermark);
                    }

                    if (IsSamePath(current.Value.Identity, removeIdentity))
                    {
                        ClassifyTombstonedRemoveMatch(
                            current.Value,
                            envelope,
                            accepted,
                            key,
                            duplicateTombstoneMatches,
                            newerTombstoneMatches);
                    }

                    continue;
                }

                if (!IsSamePath(current.Value.Identity, removeIdentity))
                {
                    continue;
                }

                SemanticIndexingBridgeEntry entry = await UpdateRemoveMatchAsync(
                    key, current.Value, envelope, accepted, cancellationToken).ConfigureAwait(false);
                updated.Add(entry);
                if (entry.Status is SemanticIndexingBridgeStatus.Tombstoned)
                {
                    newlyTombstonedKeys.Add(key);
                    RecordSequence(completedKeySequences, key, entry.Freshness.Watermark);
                }
            }

            // If no active entry or legacy tombstone matched, inspect pending removals and the bounded
            // recent-tombstone window so a redelivered or retried remove event reuses the previously-tombstoned
            // version (preserving PublishedEventId for hard-delete retry) instead of writing a phantom
            // never-indexed tombstone row at removeIdentity.ReadModelKey.
            if (updated.Count == 0
                && duplicateTombstoneMatches.Count == 0
                && newerTombstoneMatches.Count == 0
                && (index.Value.PendingRemovalEntryKeys.Count > 0 || index.Value.TombstonedEntryKeys.Count > 0))
            {
                foreach (string key in index.Value.GetPendingAndRetainedTombstoneKeys(MaxRetainedTombstoneKeys))
                {
                    ReadModelEntry<SemanticIndexingBridgeEntry> current = await _store
                        .GetAsync<SemanticIndexingBridgeEntry>(StateStoreName, key, cancellationToken)
                        .ConfigureAwait(false);
                    if (current.Value is null
                        || !MatchesFolderIndexEntry(current.Value.Identity, key, removeIdentity.ManagedTenantId, removeIdentity.FolderId)
                        || !IsSamePath(current.Value.Identity, removeIdentity))
                    {
                        continue;
                    }

                    ClassifyTombstonedRemoveMatch(
                        current.Value,
                        envelope,
                        accepted,
                        key,
                        duplicateTombstoneMatches,
                        newerTombstoneMatches);
                }
            }

            // If this is a legacy index whose TombstonedEntryKeys exceed MaxRetainedTombstoneKeys (with omitted
            // HasEvictedTombstones/MaxEvictedTombstoneSequence), also inspect the older overflowing tombstone
            // keys so replaying an evicted remove reuses or suppresses the evicted tombstone instead of writing
            // a phantom row and churning TombstonedEntryKeys.
            long? maxOverflowingSequence = null;
            if (updated.Count == 0
                && duplicateTombstoneMatches.Count == 0
                && newerTombstoneMatches.Count == 0
                && index.Value.HasOverflowingTombstoneKeys(MaxRetainedTombstoneKeys))
            {
                foreach (string key in index.Value.GetOverflowingTombstoneKeys(MaxRetainedTombstoneKeys))
                {
                    ReadModelEntry<SemanticIndexingBridgeEntry> current = await _store
                        .GetAsync<SemanticIndexingBridgeEntry>(StateStoreName, key, cancellationToken)
                        .ConfigureAwait(false);
                    if (current.Value is null
                        || !MatchesFolderIndexEntry(current.Value.Identity, key, removeIdentity.ManagedTenantId, removeIdentity.FolderId))
                    {
                        continue;
                    }

                    maxOverflowingSequence = maxOverflowingSequence is long existingOverflowMax
                        ? Math.Max(existingOverflowMax, current.Value.Freshness.Watermark)
                        : current.Value.Freshness.Watermark;

                    if (IsSamePath(current.Value.Identity, removeIdentity))
                    {
                        ClassifyTombstonedRemoveMatch(
                            current.Value,
                            envelope,
                            accepted,
                            key,
                            duplicateTombstoneMatches,
                            newerTombstoneMatches);
                    }
                }
            }

            if (updated.Count == 0)
            {
                if (duplicateTombstoneMatches.Count > 0)
                {
                    updated.AddRange(duplicateTombstoneMatches);
                }
                else if (newerTombstoneMatches.Count > 0)
                {
                    updated.AddRange(newerTombstoneMatches);
                }
                else if (maxOverflowingSequence is long maxOverflow && envelope.Sequence <= maxOverflow)
                {
                    suppressPhantomWrite = true;
                }
            }
        }

        if (updated.Count == 0 && !suppressPhantomWrite)
        {
            // Check whether a persisted tombstone already exists at removeIdentity.ReadModelKey (for example,
            // a never-indexed remove evicted past MaxRetainedTombstoneKeys).
            ReadModelEntry<SemanticIndexingBridgeEntry> directEntry = await _store
                .GetAsync<SemanticIndexingBridgeEntry>(StateStoreName, removeIdentity.ReadModelKey, cancellationToken)
                .ConfigureAwait(false);
            if (directEntry.Value is { } existingDirect
                && MatchesFolderIndexEntry(existingDirect.Identity, removeIdentity.ReadModelKey, removeIdentity.ManagedTenantId, removeIdentity.FolderId)
                && existingDirect.Status is SemanticIndexingBridgeStatus.Tombstoned)
            {
                ClassifyTombstonedRemoveMatch(
                    existingDirect,
                    envelope,
                    accepted,
                    removeIdentity.ReadModelKey,
                    duplicateTombstoneMatches,
                    newerTombstoneMatches);
                if (duplicateTombstoneMatches.Count > 0)
                {
                    updated.AddRange(duplicateTombstoneMatches);
                    suppressPhantomWrite = true;
                }
                else if (newerTombstoneMatches.Count > 0)
                {
                    updated.AddRange(newerTombstoneMatches);
                    suppressPhantomWrite = true;
                }
            }

            // If no active entry, pending removal, retained tombstone, or direct row matched, check the bounded
            // eviction watermark: a remove at or below MaxEvictedTombstoneSequence after eviction is a duplicate
            // or stale redelivery of an already-evicted tombstone (whose persisted row lives under the earlier
            // indexed FileVersionId) and must not materialize a phantom tombstone row or churn TombstonedEntryKeys.
            if (!suppressPhantomWrite
                && index.Value is { HasEvictedTombstones: true, MaxEvictedTombstoneSequence: long maxEvictedSequence }
                && envelope.Sequence <= maxEvictedSequence)
            {
                suppressPhantomWrite = true;
            }
        }

        if (updated.Count == 0 && !suppressPhantomWrite)
        {
            SemanticIndexingBridgeEntry entry = await ApplyFileEventAsync(envelope, accepted, cancellationToken).ConfigureAwait(false);
            updated.Add(entry);
            if (entry.Status is SemanticIndexingBridgeStatus.Tombstoned)
            {
                newlyTombstonedKeys.Add(entry.Identity.ReadModelKey);
                RecordSequence(completedKeySequences, entry.Identity.ReadModelKey, entry.Freshness.Watermark);
            }
        }

        if (legacyTombstonedKeys.Count > 0 || legacyPendingRemovalKeys.Count > 0 || newlyTombstonedKeys.Count > 0)
        {
            await UpdateFolderIndexTombstonesAsync(
                removeIdentity.ManagedTenantId,
                removeIdentity.FolderId,
                recentCompletedKeys: newlyTombstonedKeys,
                legacyCompletedKeys: legacyTombstonedKeys,
                pendingRemovalKeys: legacyPendingRemovalKeys,
                completedKeySequences,
                accepted.CorrelationId,
                cancellationToken).ConfigureAwait(false);
        }

        return updated;
    }

    private static void ClassifyTombstonedRemoveMatch(
        SemanticIndexingBridgeEntry current,
        FolderProjectionEnvelope envelope,
        WorkspaceFileMutationAccepted accepted,
        string key,
        List<SemanticIndexingBridgeEntry> duplicateMatches,
        List<SemanticIndexingBridgeEntry> newerMatches)
    {
        if (string.Equals(current.Freshness.LastEventFingerprint, accepted.IdempotencyFingerprint, StringComparison.Ordinal))
        {
            duplicateMatches.Add(current);
        }
        else if (current.Freshness.Watermark > envelope.Sequence)
        {
            newerMatches.Add(current);
        }
        else if (current.Freshness.Watermark == envelope.Sequence)
        {
            _ = Project(current, envelope, key);
        }
    }

    private async Task<SemanticIndexingBridgeEntry> UpdateRemoveMatchAsync(
        string key,
        SemanticIndexingBridgeEntry current,
        FolderProjectionEnvelope envelope,
        WorkspaceFileMutationAccepted accepted,
        CancellationToken cancellationToken)
    {
        if (string.Equals(current.Freshness.LastEventFingerprint, accepted.IdempotencyFingerprint, StringComparison.Ordinal)
            || current.Freshness.Watermark > envelope.Sequence)
        {
            return current;
        }

        return await ReadModelWritePolicy.UpdateAsync<SemanticIndexingBridgeEntry>(
            _store,
            StateStoreName,
            key,
            loaded => Project(loaded ?? current, envelope, key),
            new ReadModelWriteContext(
                "folders semantic indexing bridge",
                nameof(SemanticIndexingBridgeEntry),
                accepted.CorrelationId),
            _logger,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<SemanticIndexingBridgeEntry>> ApplyFolderScopedEventAsync(
        FolderProjectionEnvelope envelope,
        string managedTenantId,
        string folderId,
        CancellationToken cancellationToken)
    {
        ReadModelEntry<SemanticIndexingBridgeFolderIndex> index = await _store
            .GetAsync<SemanticIndexingBridgeFolderIndex>(StateStoreName, FolderIndexKey(managedTenantId, folderId), cancellationToken)
            .ConfigureAwait(false);
        if (index.Value is null)
        {
            return [];
        }

        List<SemanticIndexingBridgeEntry> updated = [];
        List<string> legacyTombstonedKeys = [];
        List<string> legacyPendingRemovalKeys = [];
        List<string> newlyTombstonedKeys = [];
        Dictionary<string, long> completedKeySequences = new(StringComparer.Ordinal);
        string? indexCorrelationId = null;

        foreach (string key in index.Value.GetActiveKeys())
        {
            ReadModelEntry<SemanticIndexingBridgeEntry> current = await _store
                .GetAsync<SemanticIndexingBridgeEntry>(StateStoreName, key, cancellationToken)
                .ConfigureAwait(false);
            if (current.Value is null || !MatchesFolderIndexEntry(current.Value.Identity, key, managedTenantId, folderId))
            {
                continue;
            }

            if (current.Value.Status is SemanticIndexingBridgeStatus.Tombstoned)
            {
                if (current.Value.Retryable)
                {
                    legacyPendingRemovalKeys.Add(key);
                }
                else
                {
                    legacyTombstonedKeys.Add(key);
                    RecordSequence(completedKeySequences, key, current.Value.Freshness.Watermark);
                }

                indexCorrelationId ??= current.Value.CorrelationId;
                continue;
            }

            SemanticIndexingBridgeEntry entry = await ReadModelWritePolicy.UpdateAsync<SemanticIndexingBridgeEntry>(
                _store,
                StateStoreName,
                key,
                loaded => loaded is not null && MatchesFolderIndexEntry(loaded.Identity, key, managedTenantId, folderId)
                    ? Project(loaded, envelope, key)
                    : throw new InvalidOperationException("The semantic indexing bridge entry changed scope before the write."),
                new ReadModelWriteContext(
                    "folders semantic indexing bridge",
                    nameof(SemanticIndexingBridgeEntry),
                    current.Value.CorrelationId),
                _logger,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            updated.Add(entry);
            if (entry.Status is SemanticIndexingBridgeStatus.Tombstoned)
            {
                newlyTombstonedKeys.Add(key);
                RecordSequence(completedKeySequences, key, entry.Freshness.Watermark);
                indexCorrelationId ??= entry.CorrelationId;
            }
        }

        if (legacyTombstonedKeys.Count > 0 || legacyPendingRemovalKeys.Count > 0 || newlyTombstonedKeys.Count > 0)
        {
            await UpdateFolderIndexTombstonesAsync(
                managedTenantId,
                folderId,
                recentCompletedKeys: newlyTombstonedKeys,
                legacyCompletedKeys: legacyTombstonedKeys,
                pendingRemovalKeys: legacyPendingRemovalKeys,
                completedKeySequences,
                indexCorrelationId ?? envelope.Event.CorrelationId,
                cancellationToken).ConfigureAwait(false);
        }

        return updated;
    }

    private async Task SyncFileEntryFolderIndexAsync(
        SemanticIndexingBridgeEntry entry,
        CancellationToken cancellationToken)
    {
        if (entry.Status is not SemanticIndexingBridgeStatus.Tombstoned)
        {
            await AddToFolderIndexAsync(entry, cancellationToken).ConfigureAwait(false);
            return;
        }

        // An already-tombstoned entry returned from a non-remove event (e.g., stale or duplicate redelivery of an
        // earlier add/update) must never be re-added to EntryKeys. Only prune it if a legacy index still lists it there.
        ReadModelEntry<SemanticIndexingBridgeFolderIndex> index = await _store
            .GetAsync<SemanticIndexingBridgeFolderIndex>(
                StateStoreName,
                FolderIndexKey(entry.Identity.ManagedTenantId, entry.Identity.FolderId),
                cancellationToken)
            .ConfigureAwait(false);
        if (index.Value is not null && index.Value.EntryKeys.Contains(entry.Identity.ReadModelKey, StringComparer.Ordinal))
        {
            IReadOnlyDictionary<string, long> completedKeySequences = entry.Retryable
                ? EmptyKeySequences
                : new Dictionary<string, long>(StringComparer.Ordinal)
                {
                    [entry.Identity.ReadModelKey] = entry.Freshness.Watermark,
                };
            await UpdateFolderIndexTombstonesAsync(
                entry.Identity.ManagedTenantId,
                entry.Identity.FolderId,
                recentCompletedKeys: [],
                legacyCompletedKeys: entry.Retryable ? [] : [entry.Identity.ReadModelKey],
                pendingRemovalKeys: entry.Retryable ? [entry.Identity.ReadModelKey] : [],
                completedKeySequences,
                entry.CorrelationId,
                cancellationToken).ConfigureAwait(false);
        }
    }

    private Task<SemanticIndexingBridgeFolderIndex> AddToFolderIndexAsync(
        SemanticIndexingBridgeEntry entry,
        CancellationToken cancellationToken)
        => ReadModelWritePolicy.UpdateAsync<SemanticIndexingBridgeFolderIndex>(
            _store,
            StateStoreName,
            FolderIndexKey(entry.Identity.ManagedTenantId, entry.Identity.FolderId),
            current => (current ?? new SemanticIndexingBridgeFolderIndex(entry.Identity.ManagedTenantId, entry.Identity.FolderId, [])).AddActive(entry.Identity.ReadModelKey),
            new ReadModelWriteContext(
                "folders semantic indexing bridge folder index",
                nameof(SemanticIndexingBridgeFolderIndex),
                entry.CorrelationId),
            _logger,
            cancellationToken: cancellationToken);

    private Task<SemanticIndexingBridgeFolderIndex> UpdateFolderIndexTombstonesAsync(
        string managedTenantId,
        string folderId,
        IReadOnlyCollection<string> recentCompletedKeys,
        IReadOnlyCollection<string> legacyCompletedKeys,
        IReadOnlyCollection<string> pendingRemovalKeys,
        IReadOnlyDictionary<string, long> completedKeySequences,
        string correlationId,
        CancellationToken cancellationToken)
    {
        string indexKey = FolderIndexKey(managedTenantId, folderId);
        SemanticIndexingFolderIndexWriteStore<SemanticIndexingBridgeFolderIndex> writeStore = new(
            _store,
            StateStoreName,
            indexKey,
            async (current, attemptToken) =>
            {
                if (current is not null
                    && (!string.Equals(current.ManagedTenantId, managedTenantId, StringComparison.Ordinal)
                        || !string.Equals(current.FolderId, folderId, StringComparison.Ordinal)))
                {
                    throw new InvalidOperationException("The semantic indexing bridge folder index changed scope before the write.");
                }

                IReadOnlyDictionary<string, long> effectiveSequences = await ResolveMissingEvictedLegacySequencesAsync(
                    current,
                    recentCompletedKeys,
                    legacyCompletedKeys,
                    pendingRemovalKeys,
                    completedKeySequences,
                    attemptToken).ConfigureAwait(false);
                return (current ?? new SemanticIndexingBridgeFolderIndex(managedTenantId, folderId, []))
                    .RecordTombstoned(
                        recentCompletedKeys,
                        legacyCompletedKeys,
                        pendingRemovalKeys,
                        effectiveSequences,
                        MaxRetainedTombstoneKeys);
            });

        return ReadModelWritePolicy.UpdateAsync<SemanticIndexingBridgeFolderIndex>(
            writeStore,
            StateStoreName,
            indexKey,
            static prepared => prepared ?? throw new InvalidOperationException("The semantic indexing bridge folder index was not prepared."),
            new ReadModelWriteContext(
                "folders semantic indexing bridge folder index",
                nameof(SemanticIndexingBridgeFolderIndex),
                correlationId),
            _logger,
            cancellationToken: cancellationToken);
    }

    private async Task<IReadOnlyDictionary<string, long>> ResolveMissingEvictedLegacySequencesAsync(
        SemanticIndexingBridgeFolderIndex? knownIndex,
        IReadOnlyCollection<string> recentCompletedKeys,
        IReadOnlyCollection<string> legacyCompletedKeys,
        IReadOnlyCollection<string> pendingRemovalKeys,
        IReadOnlyDictionary<string, long> completedKeySequences,
        CancellationToken cancellationToken)
    {
        if (knownIndex is null)
        {
            return completedKeySequences;
        }

        IReadOnlyList<string> missingKeys = knownIndex.FindEvictedKeysMissingSequence(
            recentCompletedKeys,
            legacyCompletedKeys,
            pendingRemovalKeys,
            completedKeySequences,
            MaxRetainedTombstoneKeys);
        if (missingKeys.Count == 0)
        {
            return completedKeySequences;
        }

        Dictionary<string, long> enriched = new(completedKeySequences, StringComparer.Ordinal);
        foreach (string evictedKey in missingKeys)
        {
            ReadModelEntry<SemanticIndexingBridgeEntry> loaded = await _store
                .GetAsync<SemanticIndexingBridgeEntry>(StateStoreName, evictedKey, cancellationToken)
                .ConfigureAwait(false);
            if (loaded.Value is { } entry
                && MatchesFolderIndexEntry(entry.Identity, evictedKey, knownIndex.ManagedTenantId, knownIndex.FolderId))
            {
                RecordSequence(enriched, evictedKey, entry.Freshness.Watermark);
            }
        }

        return enriched;
    }

    private static void RecordSequence(Dictionary<string, long> sequences, string key, long sequence)
    {
        if (sequences.TryGetValue(key, out long existing))
        {
            if (sequence > existing)
            {
                sequences[key] = sequence;
            }
        }
        else
        {
            sequences[key] = sequence;
        }
    }

    private static SemanticIndexingBridgeEntry Project(
        SemanticIndexingBridgeEntry? current,
        FolderProjectionEnvelope envelope,
        string expectedKey)
    {
        SemanticIndexingBridgeProjection projection = SemanticIndexingBridgeProjection
            .FromEntries(current is null ? [] : [current])
            .Apply([envelope]);
        return projection.Get(expectedKey)
            ?? current
            ?? throw new InvalidOperationException(
                "Semantic indexing bridge event produced no read model.");
    }

    private static string FolderIndexKey(string managedTenantId, string folderId)
        => $"{managedTenantId}:semantic-indexing:folder:{folderId}:file-versions";

    private static bool IsRemove(WorkspaceFileMutationAccepted accepted)
        => string.Equals(accepted.FileOperationKind, "remove", StringComparison.Ordinal);

    private static bool MatchesFolderIndexEntry(
        SemanticIndexingFileVersionIdentity identity,
        string key,
        string managedTenantId,
        string folderId)
        => string.Equals(identity.ManagedTenantId, managedTenantId, StringComparison.Ordinal)
            && string.Equals(identity.FolderId, folderId, StringComparison.Ordinal)
            && string.Equals(identity.ReadModelKey, key, StringComparison.Ordinal);

    private static bool IsSamePath(
        SemanticIndexingFileVersionIdentity current,
        SemanticIndexingFileVersionIdentity candidate)
        => string.Equals(current.ManagedTenantId, candidate.ManagedTenantId, StringComparison.Ordinal)
            && string.Equals(current.OrganizationId, candidate.OrganizationId, StringComparison.Ordinal)
            && string.Equals(current.FolderId, candidate.FolderId, StringComparison.Ordinal)
            && string.Equals(current.WorkspaceId, candidate.WorkspaceId, StringComparison.Ordinal)
            && string.Equals(current.PathMetadataDigest, candidate.PathMetadataDigest, StringComparison.Ordinal);

    private sealed record SemanticIndexingBridgeFolderIndex(
        string ManagedTenantId,
        string FolderId,
        IReadOnlyList<string> EntryKeys,
        IReadOnlyList<string>? TombstonedEntryKeys = null,
        IReadOnlyList<string>? PendingRemovalEntryKeys = null,
        bool HasEvictedTombstones = false,
        long? MaxEvictedTombstoneSequence = null,
        IReadOnlyDictionary<string, long>? TombstonedEntrySequences = null)
    {
        public IReadOnlyList<string> EntryKeys { get; init; } = EntryKeys
            ?? throw new JsonException("Semantic indexing bridge folder index is missing its entry keys.");

        public IReadOnlyList<string> TombstonedEntryKeys { get; init; } = TombstonedEntryKeys ?? [];

        public IReadOnlyList<string> PendingRemovalEntryKeys { get; init; } = PendingRemovalEntryKeys ?? [];

        public IReadOnlyDictionary<string, long> TombstonedEntrySequences { get; init; } =
            TombstonedEntrySequences is null
                ? EmptyKeySequences
                : new Dictionary<string, long>(TombstonedEntrySequences, StringComparer.Ordinal);

        public IReadOnlyList<string> GetActiveKeys()
            => EntryKeys
                .Where(static key => !string.IsNullOrWhiteSpace(key))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();

        public IReadOnlyList<string> GetPendingRemovalKeys()
            => PendingRemovalEntryKeys
                .Where(static key => !string.IsNullOrWhiteSpace(key))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();

        public IReadOnlyList<string> GetRetainedTombstoneKeys(int maxRetained)
        {
            if (maxRetained <= 0 || TombstonedEntryKeys.Count == 0)
            {
                return [];
            }

            List<string> distinct = DeduplicateLatestOccurrenceOrder(TombstonedEntryKeys);
            int evictCount = Math.Max(0, distinct.Count - maxRetained);
            return evictCount == 0
                ? distinct.ToArray()
                : distinct.GetRange(evictCount, distinct.Count - evictCount).ToArray();
        }

        public bool HasOverflowingTombstoneKeys(int maxRetained)
            => GetOverflowingTombstoneKeys(maxRetained).Count > 0;

        public IReadOnlyList<string> GetOverflowingTombstoneKeys(int maxRetained)
        {
            if (TombstonedEntryKeys.Count == 0)
            {
                return [];
            }

            HashSet<string> alwaysEnumerated = new(StringComparer.Ordinal);
            foreach (string key in EntryKeys)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    _ = alwaysEnumerated.Add(key);
                }
            }

            foreach (string key in PendingRemovalEntryKeys)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    _ = alwaysEnumerated.Add(key);
                }
            }

            List<string> distinct = DeduplicateLatestOccurrenceOrder(TombstonedEntryKeys);
            int retainedCount = Math.Max(0, maxRetained);
            int overflowCount = Math.Max(0, distinct.Count - retainedCount);
            if (overflowCount == 0)
            {
                return [];
            }

            List<string> overflowing = new(overflowCount);
            for (int i = 0; i < overflowCount; i++)
            {
                if (!alwaysEnumerated.Contains(distinct[i]))
                {
                    overflowing.Add(distinct[i]);
                }
            }

            return overflowing;
        }

        public IReadOnlyList<string> GetPendingAndRetainedTombstoneKeys(int maxRetainedTombstoneKeys)
            => GetPendingRemovalKeys()
                .Concat(GetRetainedTombstoneKeys(maxRetainedTombstoneKeys))
                .Distinct(StringComparer.Ordinal)
                .ToArray();

        public IReadOnlyList<string> GetEnumeratedKeys(int maxRetainedTombstoneKeys)
            => GetActiveKeys()
                .Concat(GetPendingRemovalKeys())
                .Concat(GetRetainedTombstoneKeys(maxRetainedTombstoneKeys))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();

        public SemanticIndexingBridgeFolderIndex AddActive(string key)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);

            IReadOnlyDictionary<string, long> nextSequences = TombstonedEntrySequences;
            if (TombstonedEntrySequences.ContainsKey(key))
            {
                Dictionary<string, long> pruned = new(TombstonedEntrySequences, StringComparer.Ordinal);
                _ = pruned.Remove(key);
                nextSequences = pruned;
            }

            return this with
            {
                EntryKeys = EntryKeys
                    .Where(static existing => !string.IsNullOrWhiteSpace(existing))
                    .Append(key)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)
                    .ToArray(),
                TombstonedEntryKeys = TombstonedEntryKeys
                    .Where(existing => !string.IsNullOrWhiteSpace(existing) && !string.Equals(existing, key, StringComparison.Ordinal))
                    .ToArray(),
                PendingRemovalEntryKeys = PendingRemovalEntryKeys
                    .Where(existing => !string.IsNullOrWhiteSpace(existing) && !string.Equals(existing, key, StringComparison.Ordinal))
                    .ToArray(),
                TombstonedEntrySequences = nextSequences,
            };
        }

        public IReadOnlyList<string> FindEvictedKeysMissingSequence(
            IReadOnlyCollection<string> recentCompletedKeys,
            IReadOnlyCollection<string> legacyCompletedKeys,
            IReadOnlyCollection<string> pendingRemovalKeys,
            IReadOnlyDictionary<string, long> completedKeySequences,
            int maxRetained)
        {
            if (recentCompletedKeys.Count == 0 && legacyCompletedKeys.Count == 0 && pendingRemovalKeys.Count == 0)
            {
                return [];
            }

            HashSet<string> removedFromActive = new(StringComparer.Ordinal);
            List<string> normalizedLegacy = NormalizeKeys(legacyCompletedKeys, removedFromActive);
            List<string> normalizedRecent = NormalizeKeys(recentCompletedKeys, removedFromActive);
            List<string> normalizedPending = NormalizeKeys(pendingRemovalKeys, removedFromActive);
            HashSet<string> nextPendingSet = BuildNextPendingSet(normalizedLegacy, normalizedRecent, normalizedPending);
            List<string> distinct = DeduplicateLatestOccurrenceOrder(BuildCombinedCompletedKeys(normalizedLegacy, normalizedRecent, nextPendingSet));
            int evictCount = Math.Max(0, distinct.Count - Math.Max(0, maxRetained));
            if (evictCount == 0)
            {
                return [];
            }

            List<string> missing = [];
            for (int i = 0; i < evictCount; i++)
            {
                string key = distinct[i];
                if (!TombstonedEntrySequences.ContainsKey(key) && !completedKeySequences.ContainsKey(key))
                {
                    missing.Add(key);
                }
            }

            return missing;
        }

        public SemanticIndexingBridgeFolderIndex RecordTombstoned(
            IReadOnlyCollection<string> recentCompletedKeys,
            IReadOnlyCollection<string> legacyCompletedKeys,
            IReadOnlyCollection<string> pendingRemovalKeys,
            IReadOnlyDictionary<string, long> completedKeySequences,
            int maxRetained)
        {
            ArgumentNullException.ThrowIfNull(recentCompletedKeys);
            ArgumentNullException.ThrowIfNull(legacyCompletedKeys);
            ArgumentNullException.ThrowIfNull(pendingRemovalKeys);
            ArgumentNullException.ThrowIfNull(completedKeySequences);
            if (recentCompletedKeys.Count == 0 && legacyCompletedKeys.Count == 0 && pendingRemovalKeys.Count == 0)
            {
                return this;
            }

            HashSet<string> removedFromActive = new(StringComparer.Ordinal);
            List<string> normalizedLegacy = NormalizeKeys(legacyCompletedKeys, removedFromActive);
            List<string> normalizedRecent = NormalizeKeys(recentCompletedKeys, removedFromActive);
            List<string> normalizedPending = NormalizeKeys(pendingRemovalKeys, removedFromActive);

            string[] nextActive = EntryKeys
                .Where(existing => !string.IsNullOrWhiteSpace(existing) && !removedFromActive.Contains(existing))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();

            HashSet<string> nextPendingSet = BuildNextPendingSet(normalizedLegacy, normalizedRecent, normalizedPending);
            string[] nextPending = nextPendingSet
                .Order(StringComparer.Ordinal)
                .ToArray();

            Dictionary<string, long> sequenceByKey = new(TombstonedEntrySequences, StringComparer.Ordinal);
            foreach (KeyValuePair<string, long> pair in completedKeySequences)
            {
                if (!string.IsNullOrWhiteSpace(pair.Key))
                {
                    RecordSequence(sequenceByKey, pair.Key, pair.Value);
                }
            }

            List<string> combined = BuildCombinedCompletedKeys(normalizedLegacy, normalizedRecent, nextPendingSet);
            List<string> distinct = DeduplicateLatestOccurrenceOrder(combined);
            int effectiveMax = Math.Max(0, maxRetained);
            int evictCount = Math.Max(0, distinct.Count - effectiveMax);

            bool nextHasEvicted = HasEvictedTombstones || evictCount > 0;
            long? nextMaxEvicted = MaxEvictedTombstoneSequence;
            for (int i = 0; i < evictCount; i++)
            {
                if (sequenceByKey.TryGetValue(distinct[i], out long evictedSequence))
                {
                    nextMaxEvicted = nextMaxEvicted is long existingMax
                        ? Math.Max(existingMax, evictedSequence)
                        : evictedSequence;
                }
            }

            string[] nextRetained = evictCount == 0
                ? distinct.ToArray()
                : distinct.GetRange(evictCount, distinct.Count - evictCount).ToArray();

            Dictionary<string, long> nextSequences = new(nextRetained.Length, StringComparer.Ordinal);
            foreach (string retainedKey in nextRetained)
            {
                if (sequenceByKey.TryGetValue(retainedKey, out long retainedSequence))
                {
                    nextSequences[retainedKey] = retainedSequence;
                }
            }

            return this with
            {
                EntryKeys = nextActive,
                TombstonedEntryKeys = nextRetained,
                PendingRemovalEntryKeys = nextPending,
                HasEvictedTombstones = nextHasEvicted,
                MaxEvictedTombstoneSequence = nextMaxEvicted,
                TombstonedEntrySequences = nextSequences,
            };
        }

        private HashSet<string> BuildNextPendingSet(
            List<string> normalizedLegacy,
            List<string> normalizedRecent,
            List<string> normalizedPending)
        {
            HashSet<string> completedKeySet = new(StringComparer.Ordinal);
            foreach (string key in normalizedLegacy)
            {
                _ = completedKeySet.Add(key);
            }

            foreach (string key in normalizedRecent)
            {
                _ = completedKeySet.Add(key);
            }

            HashSet<string> nextPendingSet = new(StringComparer.Ordinal);
            foreach (string existing in PendingRemovalEntryKeys)
            {
                if (!string.IsNullOrWhiteSpace(existing) && !completedKeySet.Contains(existing))
                {
                    _ = nextPendingSet.Add(existing);
                }
            }

            foreach (string pendingKey in normalizedPending)
            {
                _ = nextPendingSet.Add(pendingKey);
            }

            return nextPendingSet;
        }

        private List<string> BuildCombinedCompletedKeys(
            List<string> normalizedLegacy,
            List<string> normalizedRecent,
            HashSet<string> nextPendingSet)
        {
            // Prepend older migrated legacy tombstones before existing tombstones so newly tombstoned
            // entries are never evicted by older migrated keys, then append newly completed tombstones
            // and deduplicate preserving latest occurrence order within the bounded retention window.
            List<string> combined = new(normalizedLegacy.Count + TombstonedEntryKeys.Count + normalizedRecent.Count);
            foreach (string key in normalizedLegacy)
            {
                if (!nextPendingSet.Contains(key))
                {
                    combined.Add(key);
                }
            }

            foreach (string existing in TombstonedEntryKeys)
            {
                if (!string.IsNullOrWhiteSpace(existing) && !nextPendingSet.Contains(existing))
                {
                    combined.Add(existing);
                }
            }

            foreach (string key in normalizedRecent)
            {
                if (!nextPendingSet.Contains(key))
                {
                    combined.Add(key);
                }
            }

            return combined;
        }

        private static List<string> NormalizeKeys(IReadOnlyCollection<string> keys, HashSet<string> allKeys)
        {
            List<string> normalized = new(keys.Count);
            HashSet<string> localSeen = new(StringComparer.Ordinal);
            foreach (string key in keys)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(key);
                _ = allKeys.Add(key);
                if (localSeen.Add(key))
                {
                    normalized.Add(key);
                }
            }

            return normalized;
        }

        private static List<string> DeduplicateLatestOccurrenceOrder(IReadOnlyList<string> keys)
        {
            List<string> distinct = new(keys.Count);
            HashSet<string> seen = new(StringComparer.Ordinal);
            for (int i = keys.Count - 1; i >= 0; i--)
            {
                string candidate = keys[i];
                if (!string.IsNullOrWhiteSpace(candidate) && seen.Add(candidate))
                {
                    distinct.Add(candidate);
                }
            }

            distinct.Reverse();
            return distinct;
        }
    }
}
