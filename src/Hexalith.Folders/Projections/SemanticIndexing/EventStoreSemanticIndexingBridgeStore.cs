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
            return [];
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

        return entries
            .OrderBy(static entry => entry.Identity.ReadModelKey, StringComparer.Ordinal)
            .ToArray();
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
        List<SemanticIndexingBridgeEntry> duplicateTombstoneMatches = [];
        List<SemanticIndexingBridgeEntry> newerTombstoneMatches = [];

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
            }
        }

        if (updated.Count == 0)
        {
            SemanticIndexingBridgeEntry entry = await ApplyFileEventAsync(envelope, accepted, cancellationToken).ConfigureAwait(false);
            updated.Add(entry);
            if (entry.Status is SemanticIndexingBridgeStatus.Tombstoned)
            {
                newlyTombstonedKeys.Add(entry.Identity.ReadModelKey);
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
            await UpdateFolderIndexTombstonesAsync(
                entry.Identity.ManagedTenantId,
                entry.Identity.FolderId,
                recentCompletedKeys: [],
                legacyCompletedKeys: entry.Retryable ? [] : [entry.Identity.ReadModelKey],
                pendingRemovalKeys: entry.Retryable ? [entry.Identity.ReadModelKey] : [],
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
        string correlationId,
        CancellationToken cancellationToken)
        => ReadModelWritePolicy.UpdateAsync<SemanticIndexingBridgeFolderIndex>(
            _store,
            StateStoreName,
            FolderIndexKey(managedTenantId, folderId),
            current => (current ?? new SemanticIndexingBridgeFolderIndex(managedTenantId, folderId, []))
                .RecordTombstoned(recentCompletedKeys, legacyCompletedKeys, pendingRemovalKeys, MaxRetainedTombstoneKeys),
            new ReadModelWriteContext(
                "folders semantic indexing bridge folder index",
                nameof(SemanticIndexingBridgeFolderIndex),
                correlationId),
            _logger,
            cancellationToken: cancellationToken);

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
        IReadOnlyList<string>? PendingRemovalEntryKeys = null)
    {
        public IReadOnlyList<string> EntryKeys { get; init; } = EntryKeys
            ?? throw new JsonException("Semantic indexing bridge folder index is missing its entry keys.");

        public IReadOnlyList<string> TombstonedEntryKeys { get; init; } = TombstonedEntryKeys ?? [];

        public IReadOnlyList<string> PendingRemovalEntryKeys { get; init; } = PendingRemovalEntryKeys ?? [];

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

            return DeduplicateRetainedTail(TombstonedEntryKeys, maxRetained);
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
            };
        }

        public SemanticIndexingBridgeFolderIndex RecordTombstoned(
            IReadOnlyCollection<string> recentCompletedKeys,
            IReadOnlyCollection<string> legacyCompletedKeys,
            IReadOnlyCollection<string> pendingRemovalKeys,
            int maxRetained)
        {
            ArgumentNullException.ThrowIfNull(recentCompletedKeys);
            ArgumentNullException.ThrowIfNull(legacyCompletedKeys);
            ArgumentNullException.ThrowIfNull(pendingRemovalKeys);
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

            string[] nextPending = nextPendingSet
                .Order(StringComparer.Ordinal)
                .ToArray();

            if (maxRetained <= 0)
            {
                return this with
                {
                    EntryKeys = nextActive,
                    TombstonedEntryKeys = [],
                    PendingRemovalEntryKeys = nextPending,
                };
            }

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

            return this with
            {
                EntryKeys = nextActive,
                TombstonedEntryKeys = DeduplicateRetainedTail(combined, maxRetained),
                PendingRemovalEntryKeys = nextPending,
            };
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

        private static string[] DeduplicateRetainedTail(IReadOnlyList<string> keys, int maxRetained)
        {
            List<string> retained = new(Math.Min(keys.Count, maxRetained));
            HashSet<string> seen = new(StringComparer.Ordinal);
            for (int i = keys.Count - 1; i >= 0 && retained.Count < maxRetained; i--)
            {
                string candidate = keys[i];
                if (!string.IsNullOrWhiteSpace(candidate) && seen.Add(candidate))
                {
                    retained.Add(candidate);
                }
            }

            retained.Reverse();
            return retained.ToArray();
        }
    }
}
