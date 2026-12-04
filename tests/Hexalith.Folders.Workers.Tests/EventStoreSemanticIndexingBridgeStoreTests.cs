using System.Text.Json;

using Hexalith.EventStore.Client.Projections;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Projections.FolderList;
using Hexalith.Folders.Projections.SemanticIndexing;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.Workers.Tests;

public sealed class EventStoreSemanticIndexingBridgeStoreTests
{
    private const string StoreName = EventStoreSemanticIndexingBridgeStore.StateStoreName;
    private const string FolderIndexKey = "tenant-a:semantic-indexing:folder:folder-a:file-versions";
    private static readonly DateTimeOffset OccurredAt = new(2026, 6, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ApplyFolderEventsAsyncShouldPersistTenantPrefixedFileVersionAndFolderIndexKeys()
    {
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        WorkspaceFileMutationAccepted mutation = Mutation();
        SemanticIndexingFileVersionIdentity identity = SemanticIndexingFileVersionIdentity.From(mutation);

        IReadOnlyList<SemanticIndexingBridgeEntry> persisted = await bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", 1, mutation)],
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        SemanticIndexingBridgeEntry entry = persisted.ShouldHaveSingleItem();
        entry.Identity.ReadModelKey.ShouldBe(identity.ReadModelKey);
        entry.Status.ShouldBe(SemanticIndexingBridgeStatus.Stale);
        entry.ReasonCode.ShouldBe("folders_file_version_changed");

        SemanticIndexingBridgeEntry? reloaded = await bridgeStore.GetFileVersionAsync(
            identity,
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        reloaded.ShouldBe(entry);
        readModelStore.Keys.ShouldAllBe(key => key.StartsWith("statestore:", StringComparison.Ordinal));
        readModelStore.Keys.ShouldContain($"statestore:{identity.ReadModelKey}");
        readModelStore.Keys.ShouldContain("statestore:tenant-a:semantic-indexing:folder:folder-a:file-versions");
    }

    [Fact]
    public async Task ApplyFolderEventsAsyncShouldDropTenantMismatchedFileEventsWithoutWriting()
    {
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);

        IReadOnlyList<SemanticIndexingBridgeEntry> persisted = await bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-b", 1, Mutation())],
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        persisted.ShouldBeEmpty();
        readModelStore.Keys.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetFileVersionAsyncShouldReturnNullWhenStoredIdentityReadModelKeyDoesNotMatchLookup()
    {
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        SemanticIndexingFileVersionIdentity lookup = LookupIdentity();
        await readModelStore.SaveAsync(
            StoreName,
            lookup.ReadModelKey,
            SwappedIdentityEntry(),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        SemanticIndexingBridgeEntry? loaded = await bridgeStore.GetFileVersionAsync(
            lookup,
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        loaded.ShouldBeNull();
    }

    [Fact]
    public async Task GetFileVersionByIdAsyncShouldReturnNullWhenStoredIdentityDoesNotMatchLookup()
    {
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        SemanticIndexingFileVersionIdentity lookup = LookupIdentity();
        await readModelStore.SaveAsync(
            StoreName,
            lookup.ReadModelKey,
            SwappedIdentityEntry(),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        SemanticIndexingBridgeEntry? loaded = await bridgeStore.GetFileVersionByIdAsync(
            lookup.ManagedTenantId,
            lookup.FolderId,
            lookup.FileVersionId,
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        loaded.ShouldBeNull();
    }

    [Fact]
    public async Task ApplyFolderEventsAsyncShouldReloadVersionStatusAndRemovalOnNewInstanceOverSameStore()
    {
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore writer = new(readModelStore);
        WorkspaceFileMutationAccepted mutation = Mutation();
        SemanticIndexingFileVersionIdentity identity = SemanticIndexingFileVersionIdentity.From(mutation);

        IReadOnlyList<SemanticIndexingBridgeEntry> emptyCheckpoint = await writer.ApplyFolderEventsAsync(
            [
                new FolderProjectionEnvelope("tenant-a", 1, mutation),
                new FolderProjectionEnvelope("tenant-a", 2, Archived()),
            ],
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        SemanticIndexingBridgeEntry archived = emptyCheckpoint.Last();
        archived.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        archived.ReasonCode.ShouldBe("folder_archived");

        SemanticIndexingBridgeEntry? recorded = await writer.RecordRemovalEvidenceAsync(
            new SemanticIndexingRemovalEvidenceUpdate(
                archived.Identity,
                "memories_accepted",
                retryable: false,
                "correlation-removal-restart",
                "task-removal-restart",
                "folders://tenant-a/published-restart",
                "result-fingerprint-removal-restart",
                archived.Freshness.Watermark,
                OccurredAt.AddMinutes(3)),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        recorded.ShouldNotBeNull();
        recorded.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        recorded.ReasonCode.ShouldBe("memories_accepted");

        string[] persistedKeys = readModelStore.Keys.Order(StringComparer.Ordinal).ToArray();
        persistedKeys.ShouldContain($"statestore:{identity.ReadModelKey}");
        persistedKeys.ShouldContain("statestore:tenant-a:semantic-indexing:folder:folder-a:file-versions");

        EventStoreSemanticIndexingBridgeStore reloaded = new(readModelStore);
        SemanticIndexingBridgeEntry version = (await reloaded.GetFileVersionAsync(
            identity,
            TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
        version.Identity.ReadModelKey.ShouldBe(identity.ReadModelKey);
        version.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        version.ReasonCode.ShouldBe("memories_accepted");
        version.Evidence.PublishedEventId.ShouldBe("folders://tenant-a/published-restart");
        version.Freshness.Watermark.ShouldBe(2);

        SemanticIndexingBridgeEntry listed = (await reloaded.ListFolderAsync(
            "tenant-a",
            "folder-a",
            TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldHaveSingleItem();
        listed.ShouldBe(version);
        readModelStore.Keys.Order(StringComparer.Ordinal).ToArray().ShouldBe(persistedKeys);
    }

    [Fact]
    public async Task ApplyFolderEventsAsyncShouldBeEquivalentUnderDuplicateDelivery()
    {
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        FolderProjectionEnvelope[] envelopes =
        [
            new FolderProjectionEnvelope("tenant-a", 1, Mutation()),
            new FolderProjectionEnvelope("tenant-a", 2, Archived()),
        ];

        await bridgeStore.ApplyFolderEventsAsync(envelopes, TestContext.Current.CancellationToken).ConfigureAwait(true);
        string[] firstKeys = readModelStore.Keys.Order(StringComparer.Ordinal).ToArray();
        SemanticIndexingBridgeEntry first = (await bridgeStore.GetFileVersionByIdAsync(
            "tenant-a",
            "folder-a",
            SemanticIndexingFileVersionIdentity.From(Mutation()).FileVersionId,
            TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();

        IReadOnlyList<SemanticIndexingBridgeEntry> secondApply = await bridgeStore.ApplyFolderEventsAsync(
            envelopes,
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        SemanticIndexingBridgeEntry second = (await bridgeStore.GetFileVersionAsync(
            first.Identity,
            TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();

        readModelStore.Keys.Order(StringComparer.Ordinal).ToArray().ShouldBe(firstKeys);
        secondApply.Select(static entry => entry.Identity.ReadModelKey).Distinct(StringComparer.Ordinal)
            .ShouldBe([first.Identity.ReadModelKey]);
        second.Identity.ReadModelKey.ShouldBe(first.Identity.ReadModelKey);
        second.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        second.ReasonCode.ShouldBe("folder_archived");
        second.Freshness.Watermark.ShouldBe(first.Freshness.Watermark);
    }

    [Fact]
    public async Task ApplyFolderEventsAsyncShouldApplyFolderScopedArchiveThroughPersistedIndex()
    {
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        WorkspaceFileMutationAccepted mutation = Mutation();
        SemanticIndexingFileVersionIdentity identity = SemanticIndexingFileVersionIdentity.From(mutation);

        await bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", 1, mutation)],
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        IReadOnlyList<SemanticIndexingBridgeEntry> updated = await bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", 2, Archived())],
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        SemanticIndexingBridgeEntry archived = updated.ShouldHaveSingleItem();
        archived.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        archived.ReasonCode.ShouldBe("folder_archived");

        SemanticIndexingBridgeEntry? reloaded = await bridgeStore.GetFileVersionAsync(
            identity,
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        reloaded.ShouldNotBeNull();
        reloaded.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        reloaded.Freshness.Watermark.ShouldBe(2);
    }

    [Theory]
    [InlineData("tenant-b", "folder-a")]
    [InlineData("tenant-a", "folder-b")]
    [InlineData("tenant-a", "folder-a")]
    public async Task FolderScopedArchiveShouldIgnoreIndexedRowsOutsideItsFolder(string managedTenantId, string folderId)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        WorkspaceFileMutationAccepted mutation = Mutation();
        string key = SemanticIndexingFileVersionIdentity.From(mutation).ReadModelKey;
        await bridgeStore.ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 1, mutation)], cancellationToken)
            .ConfigureAwait(true);
        await readModelStore.SaveAsync(StoreName, key, SwappedIdentityEntry(managedTenantId, folderId), cancellationToken)
            .ConfigureAwait(true);
        ReadModelEntry<SemanticIndexingBridgeEntry> before = await readModelStore
            .GetAsync<SemanticIndexingBridgeEntry>(StoreName, key, cancellationToken).ConfigureAwait(true);

        IReadOnlyList<SemanticIndexingBridgeEntry> updated = await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 2, Archived())], cancellationToken)
            .ConfigureAwait(true);

        updated.ShouldBeEmpty();
        ReadModelEntry<SemanticIndexingBridgeEntry> after = await readModelStore
            .GetAsync<SemanticIndexingBridgeEntry>(StoreName, key, cancellationToken).ConfigureAwait(true);
        after.Value.ShouldBe(before.Value);
        after.ETag.ShouldBe(before.ETag);
    }

    [Theory]
    [InlineData("""{"managedTenantId":"tenant-a","folderId":"folder-a"}""")]
    [InlineData("""{"managedTenantId":"tenant-a","folderId":"folder-a","entryKeys":null}""")]
    public async Task PersistedFolderIndexWithoutEntryKeysShouldFailClosed(string indexJson)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        using JsonDocument index = JsonDocument.Parse(indexJson);
        await readModelStore.SaveAsync<object>(StoreName, FolderIndexKey, index.RootElement.Clone(), cancellationToken)
            .ConfigureAwait(true);

        await Should.ThrowAsync<JsonException>(() => bridgeStore.ListFolderAsync("tenant-a", "folder-a", cancellationToken));
        await Should.ThrowAsync<JsonException>(() => bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", 2, Archived())], cancellationToken));
        await Should.ThrowAsync<JsonException>(() => bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", 3, Mutation("remove", null))], cancellationToken));
        await Should.ThrowAsync<JsonException>(() => bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", 4, Mutation())], cancellationToken));
        readModelStore.Keys.ShouldBe([$"{StoreName}:{FolderIndexKey}"]);
    }

    [Fact]
    public async Task ConflictingProjectionEvidenceShouldReportSequenceWithoutTheStateKey()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        WorkspaceFileMutationAccepted first = Mutation();
        WorkspaceFileMutationAccepted conflicting = first with { IdempotencyFingerprint = "fingerprint-conflict-a" };
        await bridgeStore.ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 1, first)], cancellationToken)
            .ConfigureAwait(true);

        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(() => bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", 1, conflicting)], cancellationToken));

        exception.Message.ShouldBe("Semantic indexing bridge received conflicting event evidence at sequence 1.");
    }

    [Fact]
    public async Task PersistedEmptyEntryKeysShouldRoundTripAndAllowIndexing()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        using JsonDocument index = JsonDocument.Parse("""{"managedTenantId":"tenant-a","folderId":"folder-a","entryKeys":[]}""");
        await readModelStore.SaveAsync<object>(StoreName, FolderIndexKey, index.RootElement.Clone(), cancellationToken)
            .ConfigureAwait(true);

        (await bridgeStore.ListFolderAsync("tenant-a", "folder-a", cancellationToken).ConfigureAwait(true)).ShouldBeEmpty();
        IReadOnlyList<SemanticIndexingBridgeEntry> persisted = await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 1, Mutation())], cancellationToken)
            .ConfigureAwait(true);
        readModelStore.RoundTripJson(StoreName, FolderIndexKey);
        EventStoreSemanticIndexingBridgeStore reloaded = new(readModelStore);
        (await reloaded.ListFolderAsync("tenant-a", "folder-a", cancellationToken).ConfigureAwait(true))
            .ShouldBe(persisted);
        persisted.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ApplyFolderEventsAsyncShouldTombstoneKnownFileVersionWhenRemoveHasNoContentHash()
    {
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        WorkspaceFileMutationAccepted mutation = Mutation();
        SemanticIndexingFileVersionIdentity identity = SemanticIndexingFileVersionIdentity.From(mutation);

        await bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", 1, mutation)],
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        IReadOnlyList<SemanticIndexingBridgeEntry> updated = await bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", 2, Mutation(fileOperationKind: "remove", contentHashReference: null))],
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        SemanticIndexingBridgeEntry tombstoned = updated.ShouldHaveSingleItem();
        tombstoned.Identity.ReadModelKey.ShouldBe(identity.ReadModelKey);
        tombstoned.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        tombstoned.ReasonCode.ShouldBe("folder_file_removed");
        tombstoned.Identity.ContentHashReference.ShouldBe("sha256:a");

        SemanticIndexingBridgeEntry? reloaded = await bridgeStore.GetFileVersionAsync(
            identity,
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        reloaded.ShouldNotBeNull();
        reloaded.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        reloaded.Freshness.Watermark.ShouldBe(2);
    }

    [Fact]
    public async Task RecordIndexingResultAsyncShouldProtectNewerPersistedFileVersionFromStaleResult()
    {
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        WorkspaceFileMutationAccepted mutation = Mutation();
        SemanticIndexingFileVersionIdentity currentIdentity = SemanticIndexingFileVersionIdentity.From(mutation);
        SemanticIndexingFileVersionIdentity staleIdentity = SemanticIndexingFileVersionIdentity.From(Mutation(contentHashReference: "sha256:older"));

        await bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", 1, mutation)],
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        SemanticIndexingBridgeEntry? staleResult = await bridgeStore.RecordIndexingResultAsync(
            new SemanticIndexingResultUpdate(
                staleIdentity,
                SemanticIndexingBridgeStatus.Indexed,
                "memories_accepted",
                retryable: false,
                "correlation-result-stale",
                "task-result-stale",
                "folders://tenant-a/published-stale",
                "result-fingerprint-stale",
                OccurredAt.AddMinutes(5)),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        staleResult.ShouldBeNull();
        SemanticIndexingBridgeEntry current = (await bridgeStore.GetFileVersionAsync(
            currentIdentity,
            TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
        current.Status.ShouldBe(SemanticIndexingBridgeStatus.Stale);
        current.Evidence.PublishedEventId.ShouldBeNull();
    }

    [Fact]
    public async Task RecordRemovalEvidenceAsyncShouldRecordOutcomeOnTombstonedEntryWithoutStatusRegression()
    {
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        WorkspaceFileMutationAccepted mutation = Mutation();
        SemanticIndexingFileVersionIdentity identity = SemanticIndexingFileVersionIdentity.From(mutation);

        // Index the file version (records PublishedEventId evidence), then remove it (tombstone preserving evidence).
        await bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", 1, mutation)],
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        await bridgeStore.RecordIndexingResultAsync(
            new SemanticIndexingResultUpdate(
                identity,
                SemanticIndexingBridgeStatus.Indexed,
                "memories_accepted",
                retryable: false,
                "correlation-index-a",
                "task-index-a",
                "folders://tenant-a/published-a",
                "result-fingerprint-a",
                OccurredAt.AddMinutes(1)),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        IReadOnlyList<SemanticIndexingBridgeEntry> removed = await bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", 2, Mutation(fileOperationKind: "remove", contentHashReference: null))],
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        SemanticIndexingBridgeEntry tombstoned = removed.ShouldHaveSingleItem();
        tombstoned.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        tombstoned.Evidence.PublishedEventId.ShouldBe("folders://tenant-a/published-a");

        SemanticIndexingBridgeEntry? recorded = await bridgeStore.RecordRemovalEvidenceAsync(
            new SemanticIndexingRemovalEvidenceUpdate(
                tombstoned.Identity,
                "memories_accepted",
                retryable: false,
                "correlation-removal-a",
                "task-removal-a",
                "folders://tenant-a/published-a",
                "result-fingerprint-removal-a",
                tombstoned.Freshness.Watermark,
                OccurredAt.AddMinutes(3)),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        recorded.ShouldNotBeNull();
        recorded.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        recorded.ReasonCode.ShouldBe("memories_accepted");

        SemanticIndexingBridgeEntry? reloaded = await bridgeStore.GetFileVersionAsync(
            identity,
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        reloaded.ShouldNotBeNull();
        reloaded.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        reloaded.Evidence.PublishedEventId.ShouldBe("folders://tenant-a/published-a");
        readModelStore.Keys.ShouldContain($"statestore:{identity.ReadModelKey}");
    }

    [Fact]
    public async Task RemovedFileVersionsShouldBePrunedFromActiveIndexAndBoundedInListFolderAsync()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        long sequence = 0;

        WorkspaceFileMutationAccepted activeZero = MutationForPath("active-0", "op-active-0", "sha256:active-0");
        WorkspaceFileMutationAccepted activeOne = MutationForPath("active-1", "op-active-1", "sha256:active-1");
        string activeZeroKey = SemanticIndexingFileVersionIdentity.From(activeZero).ReadModelKey;
        string activeOneKey = SemanticIndexingFileVersionIdentity.From(activeOne).ReadModelKey;
        await bridgeStore.ApplyFolderEventsAsync(
            [
                new FolderProjectionEnvelope("tenant-a", ++sequence, activeZero),
                new FolderProjectionEnvelope("tenant-a", ++sequence, activeOne),
            ],
            cancellationToken).ConfigureAwait(true);

        int firstBatchCount = EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys + 30;
        List<SemanticIndexingFileVersionIdentity> removedIdentities = [];
        for (int i = 0; i < firstBatchCount; i++)
        {
            WorkspaceFileMutationAccepted add = MutationForPath($"removed-{i:D3}", $"op-add-{i:D3}", $"sha256:rem-{i:D3}");
            WorkspaceFileMutationAccepted remove = MutationForPath($"removed-{i:D3}", $"op-rem-{i:D3}", contentHashReference: null, fileOperationKind: "remove");
            removedIdentities.Add(SemanticIndexingFileVersionIdentity.From(add));
            await bridgeStore.ApplyFolderEventsAsync(
                [
                    new FolderProjectionEnvelope("tenant-a", ++sequence, add),
                    new FolderProjectionEnvelope("tenant-a", ++sequence, remove),
                ],
                cancellationToken).ConfigureAwait(true);
        }

        JsonElement persistedIndex = readModelStore.ReadRawJson(StoreName, FolderIndexKey);
        string[] activeKeys = ReadStringArray(persistedIndex, "entryKeys");
        string[] tombstonedKeys = ReadStringArray(persistedIndex, "tombstonedEntryKeys");
        activeKeys.ShouldBe(new[] { activeZeroKey, activeOneKey }.Order(StringComparer.Ordinal).ToArray());
        tombstonedKeys.Length.ShouldBe(EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);
        tombstonedKeys.ShouldBe(removedIdentities
            .Skip(firstBatchCount - EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys)
            .Select(static id => id.ReadModelKey)
            .ToArray());

        readModelStore.ResetGetCallCount();
        IReadOnlyList<SemanticIndexingBridgeEntry> listed = await bridgeStore
            .ListFolderAsync("tenant-a", "folder-a", cancellationToken)
            .ConfigureAwait(true);
        int expectedListReads = 1 + 2 + EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys;
        readModelStore.GetCallCount.ShouldBe(expectedListReads);
        listed.Count.ShouldBe(2 + EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);
        listed.Count(static entry => entry.Status == SemanticIndexingBridgeStatus.Stale).ShouldBe(2);
        listed.Count(static entry => entry.Status == SemanticIndexingBridgeStatus.Tombstoned)
            .ShouldBe(EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);

        // Removing another wave must keep ListFolderAsync reads strictly bounded rather than growing monotonically.
        for (int i = firstBatchCount; i < firstBatchCount + 40; i++)
        {
            WorkspaceFileMutationAccepted add = MutationForPath($"removed-{i:D3}", $"op-add-{i:D3}", $"sha256:rem-{i:D3}");
            WorkspaceFileMutationAccepted remove = MutationForPath($"removed-{i:D3}", $"op-rem-{i:D3}", contentHashReference: null, fileOperationKind: "remove");
            await bridgeStore.ApplyFolderEventsAsync(
                [
                    new FolderProjectionEnvelope("tenant-a", ++sequence, add),
                    new FolderProjectionEnvelope("tenant-a", ++sequence, remove),
                ],
                cancellationToken).ConfigureAwait(true);
        }

        readModelStore.ResetGetCallCount();
        IReadOnlyList<SemanticIndexingBridgeEntry> listedAfterSecondWave = await bridgeStore
            .ListFolderAsync("tenant-a", "folder-a", cancellationToken)
            .ConfigureAwait(true);
        readModelStore.GetCallCount.ShouldBe(expectedListReads);
        listedAfterSecondWave.Count.ShouldBe(2 + EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);

        // Evicted tombstones remain authoritatively readable by point-get for ContextSearchQueryHandler hydration.
        SemanticIndexingFileVersionIdentity evictedIdentity = removedIdentities[0];
        SemanticIndexingBridgeEntry? byIdentity = await bridgeStore
            .GetFileVersionAsync(evictedIdentity, cancellationToken)
            .ConfigureAwait(true);
        SemanticIndexingBridgeEntry? byId = await bridgeStore
            .GetFileVersionByIdAsync(evictedIdentity.ManagedTenantId, evictedIdentity.FolderId, evictedIdentity.FileVersionId, cancellationToken)
            .ConfigureAwait(true);
        byIdentity.ShouldNotBeNull().Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        byId.ShouldBe(byIdentity);

        // Folder-scoped commit events only scan active EntryKeys (1 index + 2 active = 3 reads, plus 2 UpdateAsync reads).
        readModelStore.ResetGetCallCount();
        long commitSequence = ++sequence;
        IReadOnlyList<SemanticIndexingBridgeEntry> committed = await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", commitSequence, CommitSucceeded(commitSequence))], cancellationToken)
            .ConfigureAwait(true);
        committed.Count.ShouldBe(2);
        readModelStore.GetCallCount.ShouldBe(1 + 2 + 2);
    }

    [Fact]
    public async Task FolderArchiveShouldPruneActiveKeysAndBoundListFolderLoads()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        int fileCount = EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys + 20;
        List<SemanticIndexingFileVersionIdentity> identities = [];
        List<FolderProjectionEnvelope> addEnvelopes = [];

        for (int i = 0; i < fileCount; i++)
        {
            WorkspaceFileMutationAccepted add = MutationForPath($"archive-file-{i:D3}", $"op-arch-{i:D3}", $"sha256:arch-{i:D3}");
            identities.Add(SemanticIndexingFileVersionIdentity.From(add));
            addEnvelopes.Add(new FolderProjectionEnvelope("tenant-a", i + 1, add));
        }

        await bridgeStore.ApplyFolderEventsAsync(addEnvelopes, cancellationToken).ConfigureAwait(true);

        IReadOnlyList<SemanticIndexingBridgeEntry> archived = await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", fileCount + 1, Archived())], cancellationToken)
            .ConfigureAwait(true);
        archived.Count.ShouldBe(fileCount);
        archived.ShouldAllBe(static entry => entry.Status == SemanticIndexingBridgeStatus.Tombstoned
            && entry.ReasonCode == "folder_archived");

        JsonElement persistedIndex = readModelStore.ReadRawJson(StoreName, FolderIndexKey);
        ReadStringArray(persistedIndex, "entryKeys").ShouldBeEmpty();
        ReadStringArray(persistedIndex, "tombstonedEntryKeys").Length
            .ShouldBe(EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);

        readModelStore.RoundTripJson(StoreName, FolderIndexKey);
        EventStoreSemanticIndexingBridgeStore reloaded = new(readModelStore);
        readModelStore.ResetGetCallCount();
        IReadOnlyList<SemanticIndexingBridgeEntry> listed = await reloaded
            .ListFolderAsync("tenant-a", "folder-a", cancellationToken)
            .ConfigureAwait(true);
        readModelStore.GetCallCount.ShouldBe(1 + EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);
        listed.Count.ShouldBe(EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);
        listed.ShouldAllBe(static entry => entry.Status == SemanticIndexingBridgeStatus.Tombstoned);

        // Even an archived entry evicted from the bounded listing window remains readable by point-get.
        SemanticIndexingBridgeEntry? evicted = await reloaded
            .GetFileVersionAsync(identities[0], cancellationToken)
            .ConfigureAwait(true);
        evicted.ShouldNotBeNull().Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);

        // Duplicate archive delivery does zero entry loads because EntryKeys is empty.
        readModelStore.ResetGetCallCount();
        IReadOnlyList<SemanticIndexingBridgeEntry> duplicateArchive = await reloaded
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", fileCount + 1, Archived())], cancellationToken)
            .ConfigureAwait(true);
        duplicateArchive.ShouldBeEmpty();
        readModelStore.GetCallCount.ShouldBe(1);
    }

    [Fact]
    public async Task RedeliveredRemoveAndReAddShouldPreserveIdempotencyWithoutPhantomKeys()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        WorkspaceFileMutationAccepted addV1 = MutationForPath("shared-path", "op-add-1", "sha256:v1");
        SemanticIndexingFileVersionIdentity v1Identity = SemanticIndexingFileVersionIdentity.From(addV1);
        WorkspaceFileMutationAccepted removeV1 = MutationForPath("shared-path", "op-remove-1", contentHashReference: null, fileOperationKind: "remove");

        await bridgeStore.ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 1, addV1)], cancellationToken).ConfigureAwait(true);
        await bridgeStore.RecordIndexingResultAsync(
            new SemanticIndexingResultUpdate(
                v1Identity,
                SemanticIndexingBridgeStatus.Indexed,
                "memories_accepted",
                retryable: false,
                "corr-index-1",
                "task-index-1",
                "folders://tenant-a/published-v1",
                "result-fp-v1",
                OccurredAt.AddMinutes(1)),
            cancellationToken).ConfigureAwait(true);

        SemanticIndexingBridgeEntry firstRemove = (await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 2, removeV1)], cancellationToken)
            .ConfigureAwait(true)).ShouldHaveSingleItem();
        firstRemove.Identity.ReadModelKey.ShouldBe(v1Identity.ReadModelKey);
        firstRemove.Evidence.PublishedEventId.ShouldBe("folders://tenant-a/published-v1");
        string[] keysAfterFirstRemove = readModelStore.Keys.ToArray();

        // Redelivering the exact same remove must reuse the tombstoned v1 entry (preserving PublishedEventId for retry)
        // and must not write a phantom never-indexed tombstone row at removeV1's identity key.
        SemanticIndexingBridgeEntry redeliveredRemove = (await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 2, removeV1)], cancellationToken)
            .ConfigureAwait(true)).ShouldHaveSingleItem();
        redeliveredRemove.ShouldBe(firstRemove);
        readModelStore.Keys.ToArray().ShouldBe(keysAfterFirstRemove);

        // Stale redelivery of addV1 after tombstone must not re-add v1 to active EntryKeys.
        SemanticIndexingBridgeEntry staleAdd = (await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 1, addV1)], cancellationToken)
            .ConfigureAwait(true)).ShouldHaveSingleItem();
        staleAdd.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        ReadStringArray(readModelStore.ReadRawJson(StoreName, FolderIndexKey), "entryKeys").ShouldBeEmpty();

        // Re-adding the same path at a higher sequence creates a live v2 entry; an out-of-order stale remove must leave v2 active.
        WorkspaceFileMutationAccepted addV2 = MutationForPath("shared-path", "op-add-2", "sha256:v2");
        string v2Key = SemanticIndexingFileVersionIdentity.From(addV2).ReadModelKey;
        await bridgeStore.ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 3, addV2)], cancellationToken).ConfigureAwait(true);
        SemanticIndexingBridgeEntry afterStaleRemove = (await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 2, removeV1)], cancellationToken)
            .ConfigureAwait(true)).ShouldHaveSingleItem();
        afterStaleRemove.Identity.ReadModelKey.ShouldBe(v2Key);
        afterStaleRemove.Status.ShouldBe(SemanticIndexingBridgeStatus.Stale);
        ReadStringArray(readModelStore.ReadRawJson(StoreName, FolderIndexKey), "entryKeys").ShouldBe([v2Key]);

        // Removing v2 at sequence 4 prunes v2 from EntryKeys without overwriting v1's prior tombstone.
        WorkspaceFileMutationAccepted removeV2 = MutationForPath("shared-path", "op-remove-2", contentHashReference: null, fileOperationKind: "remove");
        SemanticIndexingBridgeEntry removedV2 = (await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 4, removeV2)], cancellationToken)
            .ConfigureAwait(true)).ShouldHaveSingleItem();
        removedV2.Identity.ReadModelKey.ShouldBe(v2Key);
        removedV2.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        ReadStringArray(readModelStore.ReadRawJson(StoreName, FolderIndexKey), "entryKeys").ShouldBeEmpty();
        ReadStringArray(readModelStore.ReadRawJson(StoreName, FolderIndexKey), "tombstonedEntryKeys")
            .ShouldBe([v1Identity.ReadModelKey, v2Key]);
    }

    [Fact]
    public async Task LegacyFolderIndexWithoutTombstonedFieldShouldMigrateAndPromoteRetryableRemovals()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);

        WorkspaceFileMutationAccepted activeMutation = MutationForPath("legacy-active", "op-leg-1", "sha256:leg-1");
        WorkspaceFileMutationAccepted tombstonedMutation = MutationForPath("legacy-tomb", "op-leg-2", "sha256:leg-2");
        SemanticIndexingFileVersionIdentity activeIdentity = SemanticIndexingFileVersionIdentity.From(activeMutation);
        SemanticIndexingFileVersionIdentity tombstonedIdentity = SemanticIndexingFileVersionIdentity.From(tombstonedMutation);

        SemanticIndexingBridgeEntry activeEntry = new(
            activeIdentity,
            SemanticIndexingBridgeStatus.Indexed,
            "memories_accepted",
            retryable: false,
            "corr-leg-1",
            "task-leg-1",
            OccurredAt,
            freshness: new SemanticIndexingProjectionFreshness(1, nameof(WorkspaceFileMutationAccepted), "fp-leg-1", OccurredAt));
        SemanticIndexingBridgeEntry tombstonedEntry = new(
            tombstonedIdentity,
            SemanticIndexingBridgeStatus.Tombstoned,
            "folder_file_removed",
            retryable: false,
            "corr-leg-2",
            "task-leg-2",
            OccurredAt,
            evidence: new SemanticIndexingEvidence(publishedEventId: "folders://tenant-a/published-leg-2"),
            freshness: new SemanticIndexingProjectionFreshness(2, nameof(WorkspaceFileMutationAccepted), "fp-leg-2", OccurredAt));

        await readModelStore.SaveAsync(StoreName, activeIdentity.ReadModelKey, activeEntry, cancellationToken).ConfigureAwait(true);
        await readModelStore.SaveAsync(StoreName, tombstonedIdentity.ReadModelKey, tombstonedEntry, cancellationToken).ConfigureAwait(true);

        string legacyJson = JsonSerializer.Serialize(new
        {
            managedTenantId = "tenant-a",
            folderId = "folder-a",
            entryKeys = new[] { activeIdentity.ReadModelKey, tombstonedIdentity.ReadModelKey },
        });
        using JsonDocument legacyDocument = JsonDocument.Parse(legacyJson);
        await readModelStore.SaveAsync<object>(StoreName, FolderIndexKey, legacyDocument.RootElement.Clone(), cancellationToken).ConfigureAwait(true);

        // Legacy JSON without tombstonedEntryKeys deserializes and lists both entries cleanly.
        IReadOnlyList<SemanticIndexingBridgeEntry> beforeMigration = await bridgeStore
            .ListFolderAsync("tenant-a", "folder-a", cancellationToken)
            .ConfigureAwait(true);
        beforeMigration.Count.ShouldBe(2);

        // Next folder-scoped event migrates the legacy tombstoned key out of EntryKeys into TombstonedEntryKeys.
        IReadOnlyList<SemanticIndexingBridgeEntry> committed = await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 3, CommitSucceeded(3))], cancellationToken)
            .ConfigureAwait(true);
        committed.ShouldHaveSingleItem().Identity.ReadModelKey.ShouldBe(activeIdentity.ReadModelKey);

        JsonElement migratedIndex = readModelStore.ReadRawJson(StoreName, FolderIndexKey);
        ReadStringArray(migratedIndex, "entryKeys").ShouldBe([activeIdentity.ReadModelKey]);
        ReadStringArray(migratedIndex, "tombstonedEntryKeys").ShouldBe([tombstonedIdentity.ReadModelKey]);

        // After filling the tombstone window with other removals, recording a retryable removal failure promotes
        // the failed tombstone back into the retained window so operators continue to see it.
        long sequence = 3;
        for (int i = 0; i < EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys + 5; i++)
        {
            WorkspaceFileMutationAccepted remove = MutationForPath($"other-rem-{i:D3}", $"op-orem-{i:D3}", contentHashReference: null, fileOperationKind: "remove");
            await bridgeStore.ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", ++sequence, remove)], cancellationToken).ConfigureAwait(true);
        }

        ReadStringArray(readModelStore.ReadRawJson(StoreName, FolderIndexKey), "tombstonedEntryKeys")
            .ShouldNotContain(tombstonedIdentity.ReadModelKey);

        SemanticIndexingBridgeEntry? retried = await bridgeStore.RecordRemovalEvidenceAsync(
            new SemanticIndexingRemovalEvidenceUpdate(
                tombstonedIdentity,
                "memories_publish_error",
                retryable: true,
                "corr-retry-leg-2",
                "task-retry-leg-2",
                "folders://tenant-a/published-leg-2",
                "result-fp-retry-leg-2",
                tombstonedEntry.Freshness.Watermark,
                OccurredAt.AddMinutes(5)),
            cancellationToken).ConfigureAwait(true);
        retried.ShouldNotBeNull().Retryable.ShouldBeTrue();
        ReadStringArray(readModelStore.ReadRawJson(StoreName, FolderIndexKey), "pendingRemovalEntryKeys")
            .ShouldContain(tombstonedIdentity.ReadModelKey);
        (await bridgeStore.ListFolderAsync("tenant-a", "folder-a", cancellationToken).ConfigureAwait(true))
            .ShouldContain(entry => entry.Identity.ReadModelKey == tombstonedIdentity.ReadModelKey);
    }

    [Fact]
    public async Task RetryableRemovalFailureShouldSurviveOverCapCompletedRemovalsAndPruneWhenCompleted()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);

        WorkspaceFileMutationAccepted addTarget = MutationForPath("retry-target", "op-retry-add", "sha256:retry-target");
        SemanticIndexingFileVersionIdentity targetIdentity = SemanticIndexingFileVersionIdentity.From(addTarget);
        WorkspaceFileMutationAccepted removeTarget = MutationForPath("retry-target", "op-retry-remove", contentHashReference: null, fileOperationKind: "remove");

        await bridgeStore.ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 1, addTarget)], cancellationToken).ConfigureAwait(true);
        await bridgeStore.RecordIndexingResultAsync(
            new SemanticIndexingResultUpdate(
                targetIdentity,
                SemanticIndexingBridgeStatus.Indexed,
                "memories_accepted",
                retryable: false,
                "corr-idx-retry",
                "task-idx-retry",
                "folders://tenant-a/published-retry-target",
                "fp-idx-retry",
                OccurredAt.AddMinutes(1)),
            cancellationToken).ConfigureAwait(true);

        await bridgeStore.ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 2, removeTarget)], cancellationToken).ConfigureAwait(true);

        // Record a retryable removal failure; key moves into PendingRemovalEntryKeys so it is protected from FIFO cap eviction.
        SemanticIndexingBridgeEntry? retryableEntry = await bridgeStore.RecordRemovalEvidenceAsync(
            new SemanticIndexingRemovalEvidenceUpdate(
                targetIdentity,
                "memories_publish_error",
                retryable: true,
                "corr-rem-retry",
                "task-rem-retry",
                "folders://tenant-a/published-retry-target",
                "fp-rem-retry",
                watermark: 2,
                OccurredAt.AddMinutes(2)),
            cancellationToken).ConfigureAwait(true);
        retryableEntry.ShouldNotBeNull().Retryable.ShouldBeTrue();

        // Process 70 (> MaxRetainedTombstoneKeys) subsequent completed removals.
        long sequence = 2;
        for (int i = 0; i < EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys + 6; i++)
        {
            WorkspaceFileMutationAccepted addOther = MutationForPath($"other-{i:D3}", $"op-add-other-{i:D3}", $"sha256:other-{i:D3}");
            WorkspaceFileMutationAccepted removeOther = MutationForPath($"other-{i:D3}", $"op-rem-other-{i:D3}", contentHashReference: null, fileOperationKind: "remove");
            await bridgeStore.ApplyFolderEventsAsync(
                [
                    new FolderProjectionEnvelope("tenant-a", ++sequence, addOther),
                    new FolderProjectionEnvelope("tenant-a", ++sequence, removeOther),
                ],
                cancellationToken).ConfigureAwait(true);
        }

        JsonElement indexWhileRetryable = readModelStore.ReadRawJson(StoreName, FolderIndexKey);
        ReadStringArray(indexWhileRetryable, "entryKeys").ShouldBeEmpty();
        ReadStringArray(indexWhileRetryable, "pendingRemovalEntryKeys").ShouldContain(targetIdentity.ReadModelKey);
        ReadStringArray(indexWhileRetryable, "tombstonedEntryKeys").Length
            .ShouldBe(EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);
        ReadStringArray(indexWhileRetryable, "tombstonedEntryKeys").ShouldNotContain(targetIdentity.ReadModelKey);

        // Protected pending removal remains visible in ListFolderAsync and redelivered remove reuses it without phantom keys.
        IReadOnlyList<SemanticIndexingBridgeEntry> listedWhileRetryable = await bridgeStore
            .ListFolderAsync("tenant-a", "folder-a", cancellationToken)
            .ConfigureAwait(true);
        listedWhileRetryable.ShouldContain(entry => entry.Identity.ReadModelKey == targetIdentity.ReadModelKey && entry.Retryable);

        string[] keysBeforeRedelivery = readModelStore.Keys.ToArray();
        SemanticIndexingBridgeEntry redelivered = (await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 2, removeTarget)], cancellationToken)
            .ConfigureAwait(true)).ShouldHaveSingleItem();
        redelivered.Identity.ReadModelKey.ShouldBe(targetIdentity.ReadModelKey);
        redelivered.Evidence.PublishedEventId.ShouldBe("folders://tenant-a/published-retry-target");
        readModelStore.Keys.ToArray().ShouldBe(keysBeforeRedelivery);

        // Once the removal succeeds (Retryable == false), move it out of PendingRemovalEntryKeys into the capped window.
        SemanticIndexingBridgeEntry? completedEntry = await bridgeStore.RecordRemovalEvidenceAsync(
            new SemanticIndexingRemovalEvidenceUpdate(
                targetIdentity,
                "memories_removed",
                retryable: false,
                "corr-rem-done",
                "task-rem-done",
                "folders://tenant-a/published-retry-target",
                "fp-rem-done",
                watermark: 2,
                OccurredAt.AddMinutes(3)),
            cancellationToken).ConfigureAwait(true);
        completedEntry.ShouldNotBeNull().Retryable.ShouldBeFalse();

        JsonElement indexAfterCompleted = readModelStore.ReadRawJson(StoreName, FolderIndexKey);
        ReadStringArray(indexAfterCompleted, "pendingRemovalEntryKeys").ShouldBeEmpty();
        ReadStringArray(indexAfterCompleted, "tombstonedEntryKeys").Last().ShouldBe(targetIdentity.ReadModelKey);

        // Subsequent completed removals beyond the cap now naturally evict the completed tombstone.
        for (int i = 0; i < EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys + 2; i++)
        {
            WorkspaceFileMutationAccepted removeExtra = MutationForPath($"extra-{i:D3}", $"op-rem-extra-{i:D3}", contentHashReference: null, fileOperationKind: "remove");
            await bridgeStore.ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", ++sequence, removeExtra)], cancellationToken).ConfigureAwait(true);
        }

        JsonElement indexAfterEviction = readModelStore.ReadRawJson(StoreName, FolderIndexKey);
        ReadStringArray(indexAfterEviction, "pendingRemovalEntryKeys").ShouldBeEmpty();
        ReadStringArray(indexAfterEviction, "tombstonedEntryKeys").ShouldNotContain(targetIdentity.ReadModelKey);
    }

    [Fact]
    public async Task LegacyMigrationOrderingTombstoneDeduplicationAndMatchedLegacyRemoveGuardShouldHold()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);

        // (a) Migrated legacy tombstones are prepended before existing tombstones so they never evict newer ones.
        WorkspaceFileMutationAccepted legacyAdd = MutationForPath("legacy-old", "op-legacy-old", "sha256:legacy-old");
        SemanticIndexingFileVersionIdentity legacyIdentity = SemanticIndexingFileVersionIdentity.From(legacyAdd);
        SemanticIndexingBridgeEntry legacyEntry = new(
            legacyIdentity,
            SemanticIndexingBridgeStatus.Tombstoned,
            "folder_file_removed",
            retryable: false,
            "corr-legacy-old",
            "task-legacy-old",
            OccurredAt,
            freshness: new SemanticIndexingProjectionFreshness(1, nameof(WorkspaceFileMutationAccepted), "fp-legacy-old", OccurredAt));
        await readModelStore.SaveAsync(StoreName, legacyIdentity.ReadModelKey, legacyEntry, cancellationToken).ConfigureAwait(true);

        List<string> newerTombstoneKeys = [];
        for (int i = 0; i < EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys; i++)
        {
            WorkspaceFileMutationAccepted m = MutationForPath($"newer-{i:D3}", $"op-newer-{i:D3}", $"sha256:newer-{i:D3}");
            newerTombstoneKeys.Add(SemanticIndexingFileVersionIdentity.From(m).ReadModelKey);
        }

        string fullWindowLegacyJson = JsonSerializer.Serialize(new
        {
            managedTenantId = "tenant-a",
            folderId = "folder-a",
            entryKeys = new[] { legacyIdentity.ReadModelKey },
            tombstonedEntryKeys = newerTombstoneKeys,
        });
        using (JsonDocument doc = JsonDocument.Parse(fullWindowLegacyJson))
        {
            await readModelStore.SaveAsync<object>(StoreName, FolderIndexKey, doc.RootElement.Clone(), cancellationToken).ConfigureAwait(true);
        }

        await bridgeStore.ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 100, CommitSucceeded(100))], cancellationToken).ConfigureAwait(true);
        JsonElement afterFullMigration = readModelStore.ReadRawJson(StoreName, FolderIndexKey);
        ReadStringArray(afterFullMigration, "entryKeys").ShouldBeEmpty();
        ReadStringArray(afterFullMigration, "tombstonedEntryKeys").ShouldBe(newerTombstoneKeys.ToArray());

        // (b) Pre-existing duplicate TombstonedEntryKeys are deduplicated preserving latest occurrence order on both reads and writes.
        WorkspaceFileMutationAccepted dupA = MutationForPath("dup-a", "op-dup-a", "sha256:dup-a");
        WorkspaceFileMutationAccepted dupB = MutationForPath("dup-b", "op-dup-b", "sha256:dup-b");
        WorkspaceFileMutationAccepted dupC = MutationForPath("dup-c", "op-dup-c", "sha256:dup-c");
        SemanticIndexingFileVersionIdentity dupAId = SemanticIndexingFileVersionIdentity.From(dupA);
        SemanticIndexingFileVersionIdentity dupBId = SemanticIndexingFileVersionIdentity.From(dupB);
        SemanticIndexingFileVersionIdentity dupCId = SemanticIndexingFileVersionIdentity.From(dupC);
        foreach (SemanticIndexingFileVersionIdentity id in new[] { dupAId, dupBId, dupCId })
        {
            await readModelStore.SaveAsync(
                StoreName,
                id.ReadModelKey,
                new SemanticIndexingBridgeEntry(
                    id,
                    SemanticIndexingBridgeStatus.Tombstoned,
                    "folder_file_removed",
                    retryable: false,
                    "corr-dup",
                    "task-dup",
                    OccurredAt,
                    freshness: new SemanticIndexingProjectionFreshness(2, nameof(WorkspaceFileMutationAccepted), $"fp-{id.FileVersionId}", OccurredAt)),
                cancellationToken).ConfigureAwait(true);
        }

        string duplicatedIndexJson = JsonSerializer.Serialize(new
        {
            managedTenantId = "tenant-a",
            folderId = "folder-a",
            entryKeys = new[] { legacyIdentity.ReadModelKey },
            tombstonedEntryKeys = new[] { dupAId.ReadModelKey, dupBId.ReadModelKey, dupAId.ReadModelKey, dupCId.ReadModelKey },
        });
        using (JsonDocument doc = JsonDocument.Parse(duplicatedIndexJson))
        {
            await readModelStore.SaveAsync<object>(StoreName, FolderIndexKey, doc.RootElement.Clone(), cancellationToken).ConfigureAwait(true);
        }

        // Trigger migration of legacyIdentity alongside duplicated existing TombstonedEntryKeys:
        // legacyIdentity is prepended before [dupB, dupA, dupC] (preserving latest occurrence order of dupA).
        await bridgeStore.ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 101, CommitSucceeded(101))], cancellationToken).ConfigureAwait(true);
        ReadStringArray(readModelStore.ReadRawJson(StoreName, FolderIndexKey), "tombstonedEntryKeys")
            .ShouldBe([legacyIdentity.ReadModelKey, dupBId.ReadModelKey, dupAId.ReadModelKey, dupCId.ReadModelKey]);

        // (c) When a legacy tombstone in EntryKeys matches a redelivered remove event, ApplyRemoveFileEventAsync skips the fallback TombstonedEntryKeys scan.
        WorkspaceFileMutationAccepted removeLegacy = MutationForPath("legacy-old", "op-legacy-rem", contentHashReference: null, fileOperationKind: "remove");
        SemanticIndexingBridgeEntry matchedLegacyEntry = legacyEntry with
        {
            Freshness = new SemanticIndexingProjectionFreshness(10, nameof(WorkspaceFileMutationAccepted), removeLegacy.IdempotencyFingerprint, OccurredAt),
        };
        await readModelStore.SaveAsync(StoreName, legacyIdentity.ReadModelKey, matchedLegacyEntry, cancellationToken).ConfigureAwait(true);

        string legacyMatchWithManyTombstonesJson = JsonSerializer.Serialize(new
        {
            managedTenantId = "tenant-a",
            folderId = "folder-a",
            entryKeys = new[] { legacyIdentity.ReadModelKey },
            tombstonedEntryKeys = newerTombstoneKeys.Take(10).ToArray(),
        });
        using (JsonDocument doc = JsonDocument.Parse(legacyMatchWithManyTombstonesJson))
        {
            await readModelStore.SaveAsync<object>(StoreName, FolderIndexKey, doc.RootElement.Clone(), cancellationToken).ConfigureAwait(true);
        }

        readModelStore.ResetGetCallCount();
        SemanticIndexingBridgeEntry matched = (await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 10, removeLegacy)], cancellationToken)
            .ConfigureAwait(true)).ShouldHaveSingleItem();
        matched.Identity.ReadModelKey.ShouldBe(legacyIdentity.ReadModelKey);
        // 1 index read + 1 active EntryKeys read + 1 index read inside UpdateFolderIndexTombstonesAsync = 3 (no 10-key tombstone fan-out).
        readModelStore.GetCallCount.ShouldBe(3);
    }

    [Fact]
    public async Task EvictingTombstonesPastCapShouldSetHasEvictedTombstonesAndPersistAcrossReloads()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        long sequence = 0;

        long firstRemovedSequence = 0;
        for (int i = 0; i < EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys; i++)
        {
            WorkspaceFileMutationAccepted add = MutationForPath($"cap-file-{i:D3}", $"op-cap-add-{i:D3}", $"sha256:cap-{i:D3}");
            WorkspaceFileMutationAccepted remove = MutationForPath($"cap-file-{i:D3}", $"op-cap-rem-{i:D3}", contentHashReference: null, fileOperationKind: "remove");
            long addSeq = ++sequence;
            long remSeq = ++sequence;
            if (i == 0)
            {
                firstRemovedSequence = remSeq;
            }

            await bridgeStore.ApplyFolderEventsAsync(
                [
                    new FolderProjectionEnvelope("tenant-a", addSeq, add),
                    new FolderProjectionEnvelope("tenant-a", remSeq, remove),
                ],
                cancellationToken).ConfigureAwait(true);
        }

        SemanticIndexingBridgeFolderListing atCap = await bridgeStore
            .ListFolderWithMetadataAsync("tenant-a", "folder-a", cancellationToken)
            .ConfigureAwait(true);
        atCap.HasEvictedTombstones.ShouldBeFalse();
        atCap.Entries.Count.ShouldBe(EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);

        WorkspaceFileMutationAccepted overflowAdd = MutationForPath("cap-file-overflow", "op-cap-add-overflow", "sha256:cap-overflow");
        WorkspaceFileMutationAccepted overflowRemove = MutationForPath("cap-file-overflow", "op-cap-rem-overflow", contentHashReference: null, fileOperationKind: "remove");
        await bridgeStore.ApplyFolderEventsAsync(
            [
                new FolderProjectionEnvelope("tenant-a", ++sequence, overflowAdd),
                new FolderProjectionEnvelope("tenant-a", ++sequence, overflowRemove),
            ],
            cancellationToken).ConfigureAwait(true);

        JsonElement persistedIndex = readModelStore.ReadRawJson(StoreName, FolderIndexKey);
        persistedIndex.GetProperty("hasEvictedTombstones").GetBoolean().ShouldBeTrue();
        persistedIndex.GetProperty("maxEvictedTombstoneSequence").GetInt64().ShouldBe(firstRemovedSequence);
        persistedIndex.GetProperty("tombstonedEntrySequences").EnumerateObject().Count()
            .ShouldBe(EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);

        readModelStore.RoundTripJson(StoreName, FolderIndexKey);
        EventStoreSemanticIndexingBridgeStore reloaded = new(readModelStore);
        SemanticIndexingBridgeFolderListing afterEviction = await reloaded
            .ListFolderWithMetadataAsync("tenant-a", "folder-a", cancellationToken)
            .ConfigureAwait(true);
        afterEviction.HasEvictedTombstones.ShouldBeTrue();
        afterEviction.Entries.Count.ShouldBe(EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);
    }

    [Fact]
    public async Task DuplicateRemoveRedeliveryBeyondRetainedWindowShouldNotWritePhantomTombstoneOrChurnIndex()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        long sequence = 0;

        // Case A: previously indexed file removed under its add key and then evicted past the 64-entry window.
        WorkspaceFileMutationAccepted addEvicted = MutationForPath("evicted-indexed", "op-evict-add", "sha256:evict-indexed");
        WorkspaceFileMutationAccepted removeEvicted = MutationForPath("evicted-indexed", "op-evict-rem", contentHashReference: null, fileOperationKind: "remove");
        SemanticIndexingFileVersionIdentity addEvictedId = SemanticIndexingFileVersionIdentity.From(addEvicted);
        SemanticIndexingFileVersionIdentity removeEvictedId = SemanticIndexingFileVersionIdentity.From(removeEvicted);
        long evictedIndexedRemoveSeq = 2;
        await bridgeStore.ApplyFolderEventsAsync(
            [
                new FolderProjectionEnvelope("tenant-a", ++sequence, addEvicted),
                new FolderProjectionEnvelope("tenant-a", ++sequence, removeEvicted),
            ],
            cancellationToken).ConfigureAwait(true);
        sequence.ShouldBe(evictedIndexedRemoveSeq);

        // Case B: never-indexed file removed under its remove key and then evicted past the 64-entry window.
        WorkspaceFileMutationAccepted removeNeverIndexed = MutationForPath("evicted-never-indexed", "op-evict-never", contentHashReference: null, fileOperationKind: "remove");
        SemanticIndexingFileVersionIdentity removeNeverIndexedId = SemanticIndexingFileVersionIdentity.From(removeNeverIndexed);
        long evictedNeverIndexedRemoveSeq = ++sequence;
        await bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", evictedNeverIndexedRemoveSeq, removeNeverIndexed)],
            cancellationToken).ConfigureAwait(true);

        // Push > MaxRetainedTombstoneKeys newer removals so both Case A and Case B tombstones are evicted.
        for (int i = 0; i < EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys + 5; i++)
        {
            WorkspaceFileMutationAccepted add = MutationForPath($"newer-rem-{i:D3}", $"op-nadd-{i:D3}", $"sha256:nrem-{i:D3}");
            WorkspaceFileMutationAccepted remove = MutationForPath($"newer-rem-{i:D3}", $"op-nrem-{i:D3}", contentHashReference: null, fileOperationKind: "remove");
            await bridgeStore.ApplyFolderEventsAsync(
                [
                    new FolderProjectionEnvelope("tenant-a", ++sequence, add),
                    new FolderProjectionEnvelope("tenant-a", ++sequence, remove),
                ],
                cancellationToken).ConfigureAwait(true);
        }

        string[] keysBefore = readModelStore.Keys.ToArray();
        string[] tombstonesBefore = ReadStringArray(readModelStore.ReadRawJson(StoreName, FolderIndexKey), "tombstonedEntryKeys");
        tombstonesBefore.ShouldNotContain(addEvictedId.ReadModelKey);
        tombstonesBefore.ShouldNotContain(removeNeverIndexedId.ReadModelKey);
        keysBefore.ShouldNotContain($"{StoreName}:{removeEvictedId.ReadModelKey}");

        ReadModelEntry<SemanticIndexingBridgeEntry> neverIndexedBefore = await readModelStore
            .GetAsync<SemanticIndexingBridgeEntry>(StoreName, removeNeverIndexedId.ReadModelKey, cancellationToken)
            .ConfigureAwait(true);

        // Redeliver Case A (evicted indexed remove): must not materialize a phantom row or mutate TombstonedEntryKeys.
        IReadOnlyList<SemanticIndexingBridgeEntry> redeliveredIndexed = await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", evictedIndexedRemoveSeq, removeEvicted)], cancellationToken)
            .ConfigureAwait(true);
        redeliveredIndexed.ShouldBeEmpty();
        readModelStore.Keys.ToArray().ShouldBe(keysBefore);
        ReadStringArray(readModelStore.ReadRawJson(StoreName, FolderIndexKey), "tombstonedEntryKeys").ShouldBe(tombstonesBefore);

        // Redeliver Case B (evicted never-indexed remove): returns the matched tombstone entry without
        // overwriting the row or re-inserting into TombstonedEntryKeys (return-value parity with retained window).
        IReadOnlyList<SemanticIndexingBridgeEntry> redeliveredNeverIndexed = await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", evictedNeverIndexedRemoveSeq, removeNeverIndexed)], cancellationToken)
            .ConfigureAwait(true);
        SemanticIndexingBridgeEntry matchedNeverIndexed = redeliveredNeverIndexed.ShouldHaveSingleItem();
        matchedNeverIndexed.Identity.ReadModelKey.ShouldBe(removeNeverIndexedId.ReadModelKey);
        matchedNeverIndexed.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        readModelStore.Keys.ToArray().ShouldBe(keysBefore);
        ReadStringArray(readModelStore.ReadRawJson(StoreName, FolderIndexKey), "tombstonedEntryKeys").ShouldBe(tombstonesBefore);
        ReadModelEntry<SemanticIndexingBridgeEntry> neverIndexedAfter = await readModelStore
            .GetAsync<SemanticIndexingBridgeEntry>(StoreName, removeNeverIndexedId.ReadModelKey, cancellationToken)
            .ConfigureAwait(true);
        neverIndexedAfter.ETag.ShouldBe(neverIndexedBefore.ETag);

        // Conflicting fingerprint at the same sequence for the persisted direct tombstone still fails closed.
        WorkspaceFileMutationAccepted conflictingNeverIndexed = removeNeverIndexed with { IdempotencyFingerprint = "fingerprint-conflict-evicted" };
        await Should.ThrowAsync<InvalidOperationException>(() => bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", evictedNeverIndexedRemoveSeq, conflictingNeverIndexed)],
            cancellationToken));
    }

    [Fact]
    public async Task LegitimateNewerRemoveAndOutOfOrderActiveFileRemoveShouldStillSucceedAfterEviction()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);

        // Add an active file at sequence 1.
        WorkspaceFileMutationAccepted activeEarly = MutationForPath("active-early", "op-early-add", "sha256:early");
        SemanticIndexingFileVersionIdentity activeEarlyId = SemanticIndexingFileVersionIdentity.From(activeEarly);
        await bridgeStore.ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 1, activeEarly)], cancellationToken)
            .ConfigureAwait(true);

        // Evict > 64 tombstones starting at sequence 10 so MaxEvictedTombstoneSequence >= 11.
        long sequence = 9;
        for (int i = 0; i < EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys + 5; i++)
        {
            WorkspaceFileMutationAccepted add = MutationForPath($"evict-other-{i:D3}", $"op-eo-add-{i:D3}", $"sha256:eo-{i:D3}");
            WorkspaceFileMutationAccepted remove = MutationForPath($"evict-other-{i:D3}", $"op-eo-rem-{i:D3}", contentHashReference: null, fileOperationKind: "remove");
            await bridgeStore.ApplyFolderEventsAsync(
                [
                    new FolderProjectionEnvelope("tenant-a", ++sequence, add),
                    new FolderProjectionEnvelope("tenant-a", ++sequence, remove),
                ],
                cancellationToken).ConfigureAwait(true);
        }

        JsonElement indexBefore = readModelStore.ReadRawJson(StoreName, FolderIndexKey);
        indexBefore.GetProperty("hasEvictedTombstones").GetBoolean().ShouldBeTrue();
        long maxEvicted = indexBefore.GetProperty("maxEvictedTombstoneSequence").GetInt64();
        maxEvicted.ShouldBeGreaterThan(5);

        // Out-of-order remove for the still-active file at sequence 5 (below MaxEvictedTombstoneSequence) must still tombstone it.
        WorkspaceFileMutationAccepted removeActiveEarly = MutationForPath("active-early", "op-early-rem", contentHashReference: null, fileOperationKind: "remove");
        SemanticIndexingBridgeEntry tombstonedEarly = (await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 5, removeActiveEarly)], cancellationToken)
            .ConfigureAwait(true)).ShouldHaveSingleItem();
        tombstonedEarly.Identity.ReadModelKey.ShouldBe(activeEarlyId.ReadModelKey);
        tombstonedEarly.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        ReadStringArray(readModelStore.ReadRawJson(StoreName, FolderIndexKey), "entryKeys").ShouldBeEmpty();

        // Brand-new remove at a sequence above MaxEvictedTombstoneSequence must still persist normally.
        WorkspaceFileMutationAccepted freshRemove = MutationForPath("brand-new-never-indexed", "op-fresh-rem", contentHashReference: null, fileOperationKind: "remove");
        SemanticIndexingFileVersionIdentity freshRemoveId = SemanticIndexingFileVersionIdentity.From(freshRemove);
        SemanticIndexingBridgeEntry persistedFresh = (await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", ++sequence, freshRemove)], cancellationToken)
            .ConfigureAwait(true)).ShouldHaveSingleItem();
        persistedFresh.Identity.ReadModelKey.ShouldBe(freshRemoveId.ReadModelKey);
        persistedFresh.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        ReadStringArray(readModelStore.ReadRawJson(StoreName, FolderIndexKey), "tombstonedEntryKeys")
            .Last().ShouldBe(freshRemoveId.ReadModelKey);
    }

    [Fact]
    public async Task LegacyFolderIndexWithoutEvictionFieldsShouldDeserializeCleanlyAndTrackSubsequentEviction()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);

        // Seed 64 legacy tombstoned entries with a legacy folder-index JSON that omits the new eviction fields.
        List<string> legacyKeys = [];
        WorkspaceFileMutationAccepted firstLegacyAdd = MutationForPath("legacy-evict-000", "op-le-add-000", "sha256:le-000");
        WorkspaceFileMutationAccepted firstLegacyRemove = MutationForPath("legacy-evict-000", "op-le-rem-000", contentHashReference: null, fileOperationKind: "remove");
        SemanticIndexingFileVersionIdentity firstLegacyRemoveId = SemanticIndexingFileVersionIdentity.From(firstLegacyRemove);
        for (int i = 0; i < EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys; i++)
        {
            WorkspaceFileMutationAccepted add = i == 0
                ? firstLegacyAdd
                : MutationForPath($"legacy-evict-{i:D3}", $"op-le-add-{i:D3}", $"sha256:le-{i:D3}");
            SemanticIndexingFileVersionIdentity id = SemanticIndexingFileVersionIdentity.From(add);
            legacyKeys.Add(id.ReadModelKey);
            await readModelStore.SaveAsync(
                StoreName,
                id.ReadModelKey,
                new SemanticIndexingBridgeEntry(
                    id,
                    SemanticIndexingBridgeStatus.Tombstoned,
                    "folder_file_removed",
                    retryable: false,
                    $"corr-le-{i:D3}",
                    $"task-le-{i:D3}",
                    OccurredAt,
                    freshness: new SemanticIndexingProjectionFreshness(i + 10, nameof(WorkspaceFileMutationAccepted), $"fp-le-{i:D3}", OccurredAt)),
                cancellationToken).ConfigureAwait(true);
        }

        string legacyIndexJson = JsonSerializer.Serialize(new
        {
            managedTenantId = "tenant-a",
            folderId = "folder-a",
            entryKeys = Array.Empty<string>(),
            tombstonedEntryKeys = legacyKeys,
        });
        using (JsonDocument doc = JsonDocument.Parse(legacyIndexJson))
        {
            await readModelStore.SaveAsync<object>(StoreName, FolderIndexKey, doc.RootElement.Clone(), cancellationToken).ConfigureAwait(true);
        }

        // Legacy index at cap (64) without eviction fields deserializes with HasEvictedTombstones == false.
        SemanticIndexingBridgeFolderListing atCap = await bridgeStore
            .ListFolderWithMetadataAsync("tenant-a", "folder-a", cancellationToken)
            .ConfigureAwait(true);
        atCap.HasEvictedTombstones.ShouldBeFalse();
        atCap.Entries.Count.ShouldBe(EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);

        // Recording a 65th removal evicts legacyKeys[0] (watermark 10), resolving its watermark from storage.
        WorkspaceFileMutationAccepted extraRemove = MutationForPath("legacy-evict-extra", "op-le-extra", contentHashReference: null, fileOperationKind: "remove");
        await bridgeStore.ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 200, extraRemove)], cancellationToken)
            .ConfigureAwait(true);

        JsonElement updatedIndex = readModelStore.ReadRawJson(StoreName, FolderIndexKey);
        updatedIndex.GetProperty("hasEvictedTombstones").GetBoolean().ShouldBeTrue();
        updatedIndex.GetProperty("maxEvictedTombstoneSequence").GetInt64().ShouldBe(10);

        // Duplicate redelivery of the evicted legacy remove at sequence 10 must not write a phantom row.
        string[] keysAfterEviction = readModelStore.Keys.ToArray();
        IReadOnlyList<SemanticIndexingBridgeEntry> redelivered = await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 10, firstLegacyRemove)], cancellationToken)
            .ConfigureAwait(true);
        redelivered.ShouldBeEmpty();
        readModelStore.Keys.ToArray().ShouldBe(keysAfterEviction);
        readModelStore.Keys.ShouldNotContain($"{StoreName}:{firstLegacyRemoveId.ReadModelKey}");

        // Legacy index with > 64 tombstonedEntryKeys and omitted hasEvictedTombstones reports HasEvictedTombstones == true on read.
        string overflowingLegacyJson = JsonSerializer.Serialize(new
        {
            managedTenantId = "tenant-a",
            folderId = "folder-a",
            entryKeys = Array.Empty<string>(),
            tombstonedEntryKeys = legacyKeys.Append(SemanticIndexingFileVersionIdentity.From(extraRemove).ReadModelKey).ToArray(),
        });
        using (JsonDocument doc = JsonDocument.Parse(overflowingLegacyJson))
        {
            await readModelStore.SaveAsync<object>(StoreName, FolderIndexKey, doc.RootElement.Clone(), cancellationToken).ConfigureAwait(true);
        }

        SemanticIndexingBridgeFolderListing overflowing = await bridgeStore
            .ListFolderWithMetadataAsync("tenant-a", "folder-a", cancellationToken)
            .ConfigureAwait(true);
        overflowing.HasEvictedTombstones.ShouldBeTrue();
        overflowing.Entries.Count.ShouldBe(EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);

        // Replaying an evicted remove against overflowingLegacyJson (omitted hasEvictedTombstones/maxEvictedTombstoneSequence)
        // must match the overflowing tombstone instead of writing a phantom row or churning TombstonedEntryKeys.
        string[] keysBeforeOverflowReplay = readModelStore.Keys.ToArray();
        string[] tombstonesBeforeOverflowReplay = ReadStringArray(readModelStore.ReadRawJson(StoreName, FolderIndexKey), "tombstonedEntryKeys");
        WorkspaceFileMutationAccepted duplicateFirstLegacyRemove = firstLegacyRemove with { IdempotencyFingerprint = "fp-le-000" };
        SemanticIndexingBridgeEntry overflowMatched = (await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 10, duplicateFirstLegacyRemove)], cancellationToken)
            .ConfigureAwait(true)).ShouldHaveSingleItem();
        overflowMatched.Identity.ReadModelKey.ShouldBe(legacyKeys[0]);
        overflowMatched.Status.ShouldBe(SemanticIndexingBridgeStatus.Tombstoned);
        readModelStore.Keys.ToArray().ShouldBe(keysBeforeOverflowReplay);
        readModelStore.Keys.ShouldNotContain($"{StoreName}:{SemanticIndexingFileVersionIdentity.From(duplicateFirstLegacyRemove).ReadModelKey}");
        ReadStringArray(readModelStore.ReadRawJson(StoreName, FolderIndexKey), "tombstonedEntryKeys")
            .ShouldBe(tombstonesBeforeOverflowReplay);

        // An earlier-sequence remove for an already-evicted path below the overflowing watermark also suppresses phantom writes.
        WorkspaceFileMutationAccepted olderEvictedRemove = MutationForPath("legacy-evicted-earlier", "op-le-earlier", contentHashReference: null, fileOperationKind: "remove");
        IReadOnlyList<SemanticIndexingBridgeEntry> olderSuppressed = await bridgeStore
            .ApplyFolderEventsAsync([new FolderProjectionEnvelope("tenant-a", 9, olderEvictedRemove)], cancellationToken)
            .ConfigureAwait(true);
        olderSuppressed.ShouldBeEmpty();
        readModelStore.Keys.ToArray().ShouldBe(keysBeforeOverflowReplay);
        ReadStringArray(readModelStore.ReadRawJson(StoreName, FolderIndexKey), "tombstonedEntryKeys")
            .ShouldBe(tombstonesBeforeOverflowReplay);
    }

    [Fact]
    public async Task TombstoneRetryShouldResolveLegacySequenceFromCompetingIndexSnapshot()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        const long legacySequence = 90;
        const long newSequence = 200;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        await readModelStore.SaveAsync<object>(StoreName, FolderIndexKey, EmptyFolderIndex(), cancellationToken).ConfigureAwait(true);

        List<string> competingKeys = [];
        for (int i = 0; i < EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys; i++)
        {
            WorkspaceFileMutationAccepted add = MutationForPath($"concurrent-legacy-{i}", $"op-concurrent-add-{i}");
            SemanticIndexingFileVersionIdentity identity = SemanticIndexingFileVersionIdentity.From(add);
            competingKeys.Add(identity.ReadModelKey);
            await readModelStore.SaveAsync(
                StoreName,
                identity.ReadModelKey,
                new SemanticIndexingBridgeEntry(
                    identity,
                    SemanticIndexingBridgeStatus.Tombstoned,
                    "folder_file_removed",
                    retryable: false,
                    $"corr-concurrent-{i}",
                    $"task-concurrent-{i}",
                    OccurredAt,
                    freshness: new SemanticIndexingProjectionFreshness(
                        legacySequence + i, nameof(WorkspaceFileMutationAccepted), $"fp-concurrent-{i}", OccurredAt)),
                cancellationToken).ConfigureAwait(true);
        }

        readModelStore.CompetingFolderIndexWrite = JsonSerializer.SerializeToElement(new
        {
            managedTenantId = "tenant-a",
            folderId = "folder-a",
            entryKeys = Array.Empty<string>(),
            tombstonedEntryKeys = competingKeys,
        });

        WorkspaceFileMutationAccepted newRemove = MutationForPath(
            "concurrent-new", "op-concurrent-new-remove", contentHashReference: null, fileOperationKind: "remove");
        SemanticIndexingBridgeEntry written = (await bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", newSequence, newRemove)], cancellationToken).ConfigureAwait(true))
            .ShouldHaveSingleItem();

        readModelStore.CompetingFolderIndexWrite.ShouldBeNull();
        JsonElement persisted = readModelStore.ReadRawJson(StoreName, FolderIndexKey);
        persisted.GetProperty("hasEvictedTombstones").GetBoolean().ShouldBeTrue();
        persisted.GetProperty("maxEvictedTombstoneSequence").GetInt64().ShouldBe(legacySequence);
        ReadStringArray(persisted, "tombstonedEntryKeys")
            .ShouldBe(competingKeys.Skip(1).Append(written.Identity.ReadModelKey).ToArray());
        string? mergedETag = (await readModelStore.GetAsync<object>(StoreName, FolderIndexKey, cancellationToken).ConfigureAwait(true)).ETag;

        WorkspaceFileMutationAccepted redelivery = MutationForPath(
            "concurrent-legacy-0", "op-concurrent-legacy-remove", contentHashReference: null, fileOperationKind: "remove");
        string phantomKey = SemanticIndexingFileVersionIdentity.From(redelivery).ReadModelKey;
        phantomKey.ShouldNotBe(competingKeys[0]);
        (await bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", legacySequence, redelivery)], cancellationToken).ConfigureAwait(true))
            .ShouldBeEmpty();

        readModelStore.Keys.ShouldNotContain($"{StoreName}:{phantomKey}");
        (await readModelStore.GetAsync<object>(StoreName, FolderIndexKey, cancellationToken).ConfigureAwait(true)).ETag
            .ShouldBe(mergedETag);
        readModelStore.ReadRawJson(StoreName, FolderIndexKey).GetRawText().ShouldBe(persisted.GetRawText());
    }

    [Theory]
    [InlineData("tenant-b", "folder-a")]
    [InlineData("tenant-a", "folder-b")]
    public async Task TombstoneRetryShouldNotOverwriteCompetingIndexFromAnotherScope(string tenantId, string folderId)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStoreDouble readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridgeStore = new(readModelStore);
        await readModelStore.SaveAsync<object>(StoreName, FolderIndexKey, EmptyFolderIndex(), cancellationToken).ConfigureAwait(true);
        JsonElement competingIndex = EmptyFolderIndex(tenantId, folderId);
        readModelStore.CompetingFolderIndexWrite = competingIndex;

        WorkspaceFileMutationAccepted remove = MutationForPath(
            "concurrent-new", "op-concurrent-new-remove", contentHashReference: null, fileOperationKind: "remove");
        InvalidOperationException error = await Should.ThrowAsync<InvalidOperationException>(() => bridgeStore.ApplyFolderEventsAsync(
            [new FolderProjectionEnvelope("tenant-a", 200, remove)], cancellationToken)).ConfigureAwait(true);

        error.Message.ShouldBe("The semantic indexing bridge folder index changed scope before the write.");
        readModelStore.CompetingFolderIndexWrite.ShouldBeNull();
        readModelStore.ReadRawJson(StoreName, FolderIndexKey).GetRawText().ShouldBe(competingIndex.GetRawText());
    }

    private static JsonElement EmptyFolderIndex(string tenantId = "tenant-a", string folderId = "folder-a")
        => JsonSerializer.SerializeToElement(new
        {
            managedTenantId = tenantId,
            folderId,
            entryKeys = Array.Empty<string>(),
        });

    private static string[] ReadStringArray(JsonElement root, string propertyName)
        => root.GetProperty(propertyName)
            .EnumerateArray()
            .Select(static item => item.GetString()!)
            .ToArray();

    private static WorkspaceFileMutationAccepted MutationForPath(
        string pathMetadataDigest,
        string operationId,
        string? contentHashReference = "sha256:a",
        string fileOperationKind = "add")
        => new(
            "tenant-a",
            "organization-a",
            "folder-a",
            "workspace-a",
            FolderWorkspaceLifecycleEvent.FileMutated,
            operationId,
            fileOperationKind,
            fileOperationKind == "remove" ? "metadataOnlyRemoval" : "PutFileInline",
            "tenant-sensitive",
            pathMetadataDigest,
            contentHashReference,
            fileOperationKind == "remove" ? null : 128,
            fileOperationKind == "remove" ? null : "text/plain",
            fileOperationKind == "remove" ? null : "inline_decoded",
            fileOperationKind == "remove" ? null : 128,
            "principal-a",
            $"correlation-{operationId}",
            $"task-{operationId}",
            $"idempotency-{operationId}",
            $"fingerprint-{operationId}",
            OccurredAt);

    private static WorkspaceCommitSucceeded CommitSucceeded(long sequence)
        => new(
            "tenant-a",
            "organization-a",
            "folder-a",
            "workspace-a",
            FolderWorkspaceLifecycleEvent.CommitSucceeded,
            $"commit-op-{sequence}",
            $"commit-ref-{sequence}",
            "provider_commit_accepted",
            "author-ref-a",
            "main",
            "commit-message-safe",
            "path-digest-commit",
            "principal-a",
            $"correlation-commit-{sequence}",
            $"task-commit-{sequence}",
            $"idempotency-commit-{sequence}",
            $"fingerprint-commit-{sequence}",
            OccurredAt.AddMinutes(2));

    private static SemanticIndexingFileVersionIdentity LookupIdentity()
        => new(
            "tenant-a",
            "organization-a",
            "folder-a",
            "workspace-a",
            "operation-a",
            "path-digest-a",
            "fv-lookup",
            "sha256:a",
            "folders://tenant-a/organizations/organization-a/folders/folder-a/workspaces/workspace-a/file-versions/fv-lookup");

    private static SemanticIndexingBridgeEntry SwappedIdentityEntry(string managedTenantId = "tenant-b", string folderId = "folder-b")
        => new(
            new SemanticIndexingFileVersionIdentity(
                managedTenantId,
                "organization-b",
                folderId,
                "workspace-b",
                "operation-b",
                "path-digest-b",
                "fv-foreign",
                "sha256:b",
                $"folders://{managedTenantId}/organizations/organization-b/folders/{folderId}/workspaces/workspace-b/file-versions/fv-foreign"),
            SemanticIndexingBridgeStatus.Indexed,
            "poisoned_identity",
            retryable: false,
            "correlation-poisoned",
            "task-poisoned",
            OccurredAt);

    private static WorkspaceFileMutationAccepted Mutation(
        string fileOperationKind = "add",
        string? contentHashReference = "sha256:a")
        => new(
            "tenant-a",
            "organization-a",
            "folder-a",
            "workspace-a",
            FolderWorkspaceLifecycleEvent.FileMutated,
            fileOperationKind == "remove" ? "operation-remove-a" : "operation-a",
            fileOperationKind,
            fileOperationKind == "remove" ? "metadataOnlyRemoval" : "PutFileInline",
            "tenant-sensitive",
            "path-digest-a",
            contentHashReference,
            fileOperationKind == "remove" ? null : 128,
            fileOperationKind == "remove" ? null : "text/plain",
            fileOperationKind == "remove" ? null : "inline_decoded",
            fileOperationKind == "remove" ? null : 128,
            "principal-a",
            "correlation-a",
            "task-a",
            fileOperationKind == "remove" ? "idempotency-remove-a" : "idempotency-a",
            fileOperationKind == "remove" ? "fingerprint-remove-a" : "fingerprint-a",
            OccurredAt);

    private static FolderArchived Archived()
        => new(
            "tenant-a",
            "organization-a",
            "folder-a",
            FolderArchiveReasonCode.CallerRequested,
            "principal-a",
            "correlation-archive-a",
            "task-archive-a",
            "idempotency-archive-a",
            "fingerprint-archive-a",
            OccurredAt.AddMinutes(1));

    private sealed class InMemoryReadModelStoreDouble : IReadModelStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
        private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
        private long _etagSequence;
        private int _getCallCount;

        public IReadOnlyCollection<string> Keys => _entries.Keys.Order(StringComparer.Ordinal).ToArray();

        public int GetCallCount => Volatile.Read(ref _getCallCount);

        public JsonElement? CompetingFolderIndexWrite { get; set; }

        public void ResetGetCallCount() => Interlocked.Exchange(ref _getCallCount, 0);

        public JsonElement ReadRawJson(string storeName, string key)
        {
            Entry entry = _entries[Compose(storeName, key)];
            return entry.Value is JsonElement json
                ? json.Clone()
                : JsonSerializer.SerializeToElement(entry.Value, JsonOptions);
        }

        public void RoundTripJson(string storeName, string key)
        {
            string composite = Compose(storeName, key);
            Entry entry = _entries[composite];
            _entries[composite] = entry with { Value = JsonSerializer.SerializeToElement(entry.Value, JsonOptions) };
        }

        public Task<ReadModelEntry<TValue>> GetAsync<TValue>(
            string storeName,
            string key,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(storeName);
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _getCallCount);

            if (!_entries.TryGetValue(Compose(storeName, key), out Entry? entry))
            {
                return Task.FromResult(new ReadModelEntry<TValue>(null, null));
            }

            TValue? value = entry.Value is JsonElement json ? json.Deserialize<TValue>(JsonOptions) : (TValue)entry.Value;
            return Task.FromResult(new ReadModelEntry<TValue>(value, entry.ETag));
        }

        public Task SaveAsync<TValue>(
            string storeName,
            string key,
            TValue value,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(storeName);
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            ArgumentNullException.ThrowIfNull(value);
            cancellationToken.ThrowIfCancellationRequested();

            _entries[Compose(storeName, key)] = new Entry(value, NextETag());
            return Task.CompletedTask;
        }

        public Task<bool> TrySaveAsync<TValue>(
            string storeName,
            string key,
            TValue value,
            string etag,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(storeName);
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            ArgumentNullException.ThrowIfNull(value);
            ArgumentNullException.ThrowIfNull(etag);
            cancellationToken.ThrowIfCancellationRequested();

            string composite = Compose(storeName, key);
            if (storeName == StoreName && key == FolderIndexKey && CompetingFolderIndexWrite is { } competingIndex)
            {
                CompetingFolderIndexWrite = null;
                _entries[composite] = new Entry(competingIndex, NextETag());
            }

            bool exists = _entries.TryGetValue(composite, out Entry? current);
            bool matches = exists
                ? string.Equals(current!.ETag, etag, StringComparison.Ordinal)
                : etag.Length == 0;
            if (!matches)
            {
                return Task.FromResult(false);
            }

            _entries[composite] = new Entry(value, NextETag());
            return Task.FromResult(true);
        }

        private static string Compose(string storeName, string key) => $"{storeName}:{key}";

        private string NextETag() => Interlocked.Increment(ref _etagSequence).ToString(System.Globalization.CultureInfo.InvariantCulture);

        private sealed record Entry(object Value, string ETag);
    }
}
