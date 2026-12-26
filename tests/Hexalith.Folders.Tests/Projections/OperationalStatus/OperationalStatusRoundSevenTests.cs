using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.EventStore.Client.Events;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Projections.OperationalStatus;
using Hexalith.Folders.Queries.Folders;
using Hexalith.Folders.Tests.Aggregates.Folder;
using Hexalith.Folders.Tests.OperationalStatus;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Projections.OperationalStatus;

/// <summary>Checks retained source authority before duplicate delivery acknowledgment.</summary>
public sealed class OperationalStatusRoundSevenTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CompletionBetweenAnchorAndReceiptsRequiresIndependentSourceProofAsync(bool afterReceipt, bool hasPrefix)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new();
        var sources = OperationalStatusTestData.Sources(OperationalStatusTestData.LockedPrefix(OperationalStatusTestData.Now));
        OperationalStatusEvent item = sources[hasPrefix ? 1 : 0];
        OperationalStatusProjectionWriter peer = new(store, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        if (hasPrefix)
            (await peer.ApplyAsync("tenant-a", "folder-a", "prefix", [sources[0]], token)).IsSuccess.ShouldBeTrue();

        string checkpointKey = OperationalStatusKeys.Checkpoint("tenant-a", "folder-a");
        string receiptKey = OperationalStatusKeys.Receipt("tenant-a", "folder-a", item.Sequence);
        string trigger = store.PhysicalKey(afterReceipt ? receiptKey : checkpointKey);
        OperationalStatusCheckpoint? committed = null;
        int independentReads = 0;
        OperationalStatusReadObserver observer = new(store, afterRead: async key =>
        {
            if (key != trigger || committed is not null) return;
            (await peer.ApplyAsync("tenant-a", "folder-a", "peer", [item], token).ConfigureAwait(true)).IsSuccess.ShouldBeTrue();
            committed = store.Snapshot<OperationalStatusCheckpoint>("statestore", checkpointKey).ShouldNotBeNull();
            OperationalStatusTestData.NativeSource.OnRead = () => independentReads++;
        });
        OperationalStatusProjectionWriter writer = new(observer, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        ReadModelBatchResult result = await writer.ApplyAsync("tenant-a", "folder-a", "late", [item], token);

        result.Status.ShouldBe(ReadModelBatchStatus.AlreadyCompleted);
        independentReads.ShouldBeGreaterThan(0);
        committed.ShouldNotBeNull().Sequence.ShouldBe(item.Sequence);
        store.Snapshot<OperationalStatusCheckpoint>("statestore", checkpointKey)!.IntegrityDigest.ShouldBe(committed.IntegrityDigest);
        var receipt = store.Snapshot<OperationalStatusReceipt>("statestore", receiptKey).ShouldNotBeNull();
        receipt.Valid().ShouldBeTrue();
        receipt.SourceDigest.ShouldBe(committed.SourceDigest);
        store.Snapshot<OperationalStatusReceipt>("statestore", OperationalStatusKeys.Message("tenant-a", "folder-a", item.MessageId))
            .ShouldBe(receipt);
    }

    [Theory]
    [InlineData("receipt")]
    [InlineData("lifecycle")]
    [InlineData("native")]
    [InlineData("cancel")]
    public async Task RacedCompletionCannotAcknowledgeMissingProofAsync(string loss)
    {
        using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new();
        OperationalStatusEvent item = OperationalStatusTestData.Sources([OperationalStatusTestData.Created()]).Single();
        OperationalStatusProjectionWriter peer = new(store, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        string receipt = OperationalStatusKeys.Receipt("tenant-a", "folder-a", item.Sequence);
        string trigger = store.PhysicalKey(receipt);
        bool interleaved = false;
        OperationalStatusReadObserver observer = new(store, afterRead: async key =>
        {
            if (key != trigger || interleaved) return;
            interleaved = true;
            (await peer.ApplyAsync("tenant-a", "folder-a", "peer", [item], cancellation.Token).ConfigureAwait(true)).IsSuccess.ShouldBeTrue();
            if (loss == "cancel") cancellation.Cancel();
            else if (loss == "native") OperationalStatusTestData.NativeSource.Unavailable = true;
            else
            {
                string erased = loss == "receipt" ? receipt : OperationalStatusKeys.Lifecycle("tenant-a", "folder-a");
                var row = await store.TryReadEtagAsync("statestore", erased, cancellation.Token).ConfigureAwait(true);
                (await store.TryEraseAsync("statestore", erased, row.Etag, cancellation.Token).ConfigureAwait(true)).ShouldBeTrue();
            }
        });
        OperationalStatusProjectionWriter writer = new(observer, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        Task<ReadModelBatchResult> DeliverAsync() => writer.ApplyAsync("tenant-a", "folder-a", "late", [item], cancellation.Token);

        if (loss == "cancel") await Should.ThrowAsync<OperationCanceledException>(DeliverAsync);
        else if (loss == "receipt") await Should.ThrowAsync<InvalidOperationException>(DeliverAsync);
        else await Should.ThrowAsync<OperationalStatusUnavailableException>(DeliverAsync);
        interleaved.ShouldBeTrue();
        store.Snapshot<OperationalStatusCheckpoint>("statestore", OperationalStatusKeys.Checkpoint("tenant-a", "folder-a"))!
            .Sequence.ShouldBe(item.Sequence);
    }

    [Fact]
    public async Task FoldCatchUpRejectsReusedMessageIdAndRevalidatesPeerCommitWhileJournalIsNonEmptyAsync()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new();
        SharedProjectionScope scope = OperationalStatusGeneration.Scope("tenant-a");
        var sources = OperationalStatusTestData.Sources(OperationalStatusTestData.LockedPrefix(OperationalStatusTestData.Now));
        OperationalStatusProjectionWriter peer = new(store, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        (await peer.ApplyAsync("tenant-a", "folder-a", "seq-1", [sources[0]], token)).IsSuccess.ShouldBeTrue();

        // Keep an active journal entry in the tenant scope so public coordinator.ReadAsync().IsStale is true,
        // matching real FoldCatchUpAsync execution inside SharedProjectionEpochCoordinator.CatchUpAsync.
        SharedProjectionEpochCoordinator coordinator = new(store, store, clock);
        SharedProjectionLease lease = await coordinator.RegisterWriterAsync(scope, OperationalStatusGeneration.WriterId, token);
        ProjectionEventDto reusedDto = sources[1].Source! with { MessageId = sources[0].MessageId };
        ProjectionRequest reusedRequest = new("tenant-a", "folders", "folder-a", [reusedDto]);
        SharedProjectionDelivery reusedDelivery = new(
            "folder-a",
            reusedDto.GlobalPosition,
            JsonSerializer.SerializeToUtf8Bytes(reusedRequest, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            JsonSerializer.SerializeToUtf8Bytes(reusedDto.GlobalPosition, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            OwnerSequenceNumber: reusedDto.SequenceNumber);
        (await coordinator.JournalAsync(scope, lease, reusedDelivery, token)).ShouldBe(SharedProjectionJournalResult.Journaled);

        OperationalStatusProjectionWriter catchUpWriter = new(store, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        SharedProjectionEpochStatus status = await coordinator.GetStatusAsync(scope, token);
        // Genuine reused MessageId during journaled catch-up must throw terminal InvalidOperationException,
        // never OperationalStatusUnavailableException caused by the active journal entry's IsStale flag.
        InvalidOperationException conflict = await Should.ThrowAsync<InvalidOperationException>(() =>
            catchUpWriter.FoldCatchUpAsync(reusedDelivery, status.ActiveGeneration, token));
        conflict.Message.ShouldContain("Operational message identity is reused.");

        // Now verify peer-commit revalidation during FoldCatchUpAsync when another folder keeps the tenant journal nonempty.
        OperationalStatusTestStore peerStore = new();
        OperationalStatusProjectionWriter peerWriter = new(peerStore, peerStore, peerStore, clock, scanner: OperationalStatusTestData.Scanner);
        SharedProjectionEpochCoordinator peerCoordinator = new(peerStore, peerStore, clock);
        SharedProjectionLease peerLease = await peerCoordinator.RegisterWriterAsync(scope, OperationalStatusGeneration.WriterId, token);
        ProjectionEventDto secondDto = sources[0].Source!;
        ProjectionRequest secondRequest = new("tenant-a", "folders", "folder-a", [secondDto]);
        SharedProjectionDelivery secondDelivery = new(
            "folder-a",
            secondDto.GlobalPosition,
            JsonSerializer.SerializeToUtf8Bytes(secondRequest, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            JsonSerializer.SerializeToUtf8Bytes(secondDto.GlobalPosition, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            OwnerSequenceNumber: secondDto.SequenceNumber);
        (await peerCoordinator.JournalAsync(scope, peerLease, secondDelivery, token)).ShouldBe(SharedProjectionJournalResult.Journaled);
        string checkpointTrigger = peerStore.PhysicalKey(OperationalStatusKeys.Checkpoint("tenant-a", "folder-a"));
        bool committedPeer = false;
        OperationalStatusReadObserver observer = new(peerStore, afterRead: async key =>
        {
            if (key != checkpointTrigger || committedPeer) return;
            committedPeer = true;
            (await peerWriter.ApplyAsync("tenant-a", "folder-a", "peer-win", [sources[0]], token).ConfigureAwait(true)).IsSuccess.ShouldBeTrue();
            // Re-journal a sibling folder so state.Journal.Length > 0 (IsStale == true) during RevalidateCompletionAsync.
            ProjectionEventDto sibling = OperationalStatusTestData.Sources([OperationalStatusTestData.Created(folder: "folder-b")])[0].Source!;
            ProjectionRequest siblingRequest = new("tenant-a", "folders", "folder-b", [sibling]);
            SharedProjectionDelivery siblingDelivery = new(
                "folder-b",
                sibling.GlobalPosition + 100,
                JsonSerializer.SerializeToUtf8Bytes(siblingRequest, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                JsonSerializer.SerializeToUtf8Bytes(sibling.GlobalPosition + 100, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                OwnerSequenceNumber: sibling.SequenceNumber);
            SharedProjectionLease freshLease = await peerCoordinator.RegisterWriterAsync(scope, OperationalStatusGeneration.WriterId, token).ConfigureAwait(true);
            (await peerCoordinator.JournalAsync(scope, freshLease, siblingDelivery, token).ConfigureAwait(true))
                .ShouldBe(SharedProjectionJournalResult.Journaled);
        });
        OperationalStatusProjectionWriter racedCatchUpWriter = new(observer, peerStore, peerStore, clock, scanner: OperationalStatusTestData.Scanner);
        SharedProjectionEpochStatus peerStatus = await peerCoordinator.GetStatusAsync(scope, token);
        IReadOnlyList<ReadModelBatchOperation> ops = await racedCatchUpWriter.FoldCatchUpAsync(secondDelivery, peerStatus.ActiveGeneration, token);
        committedPeer.ShouldBeTrue();
        ops.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoricalDuplicateCannotAcknowledgeCoherentPreclosureViewsAsync(bool workspace)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new();
        OperationalStatusProjectionWriter writer = new(store, store, store, clock, scanner: Hexalith.Folders.Tests.OperationalStatus.OperationalStatusTestData.Scanner);
        List<IFolderEvent> history = [.. OperationalStatusTestData.CleanReleasedPrefix(OperationalStatusTestData.Now)];
        var source = OperationalStatusTestData.Sources(history);
        (await writer.ApplyAsync("tenant-a", "folder-a", "locked", source[..^1], token)).IsSuccess.ShouldBeTrue();
        string key = workspace ? OperationalStatusKeys.Workspace("tenant-a", "folder-a", "workspace-a")
            : OperationalStatusKeys.Task("tenant-a", "folder-a", "task-a");
        string[] keys = [key, OperationalStatusKeys.Evidence(key), OperationalStatusKeys.Applicability(key)];
        var old = keys.ToDictionary(value => value, value => store.Snapshot<JsonNode>("statestore", value)!);
        (await writer.ApplyAsync("tenant-a", "folder-a", "closed", source[^1..], token)).IsSuccess.ShouldBeTrue();
        history.Add(history.OfType<WorkspacePreparationRequested>().Single() with
        { WorkspaceId = "workspace-b", TaskId = "task-b", OccurredAt = OperationalStatusTestData.Now.AddSeconds(1) });
        source = OperationalStatusTestData.Sources(history);
        (await writer.ApplyAsync("tenant-a", "folder-a", "next-task", source[^1..], token)).IsSuccess.ShouldBeTrue();
        foreach (var pair in old) store.SeedRaw("statestore", pair.Key, pair.Value);
        await Should.ThrowAsync<OperationalStatusUnavailableException>(() =>
            writer.ApplyAsync("tenant-a", "folder-a", "original-acquisition", [source[6]], token));
        store.Snapshot<OperationalStatusCheckpoint>("statestore", OperationalStatusKeys.Checkpoint("tenant-a", "folder-a"))!
            .Sequence.ShouldBe(source.Length);
        (await NamedOperationalStatusRebuildFixture.RebuildAsync(store, "tenant-a", "folder-a", "repair-original-authority",
            source, source.Length, token, clock: clock)).IsSuccess.ShouldBeTrue();
        (await writer.ApplyAsync("tenant-a", "folder-a", "repaired-duplicate", [source[6]], token)).IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExpiredTailReplayStillRequiresItsRetainedIdentityAsync(bool changedPayload)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new();
        OperationalStatusProjectionWriter writer = new(store, store, store, clock, scanner: Hexalith.Folders.Tests.OperationalStatus.OperationalStatusTestData.Scanner);
        var original = OperationalStatusTestData.Sources([OperationalStatusTestData.Created()])[0];
        (await writer.ApplyAsync("tenant-a", "folder-a", "original", [original], token)).IsSuccess.ShouldBeTrue();
        clock.UtcNow += OperationalStatusKeys.Retention + TimeSpan.FromDays(1);
        var retained = original.Source!;
        var conflict = OperationalStatusTestData.Stored(changedPayload
            ? retained with { Payload = JsonSerializer.SerializeToUtf8Bytes(OperationalStatusTestData.Created() with { DisplayName = "Changed" }) }
            : retained with { MessageId = "different-tail-message" });
        await Should.ThrowAsync<InvalidOperationException>(() => writer.ApplyAsync("tenant-a", "folder-a", "conflict", [conflict], token));
        (await writer.ApplyAsync("tenant-a", "folder-a", "same-expired-tail", [original], token)).IsSuccess.ShouldBeTrue();
        store.Snapshot<OperationalStatusCheckpoint>("statestore", OperationalStatusKeys.Checkpoint("tenant-a", "folder-a"))!
            .MessageIds[1].ShouldBe(original.MessageId);
    }

    [Theory]
    [InlineData("Accepted")]
    [InlineData("Created")]
    [InlineData("IdempotentReplay")]
    [InlineData("AlreadyApplied")]
    public async Task SuccessCodesNeverAdvanceRejectionReceiptsAsync(string code)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new { CommandType = "future_command", Code = code });
        Should.Throw<InvalidOperationException>(() => FoldersRejectionSource.ReadOwner(bytes, "tenant-a", "folder-a", "correlation-a"));
        var source = OperationalStatusTestData.Sources([OperationalStatusTestData.Created()])[0].Source! with
        { EventTypeName = "Hexalith.Folders.Server.FolderCommandRejected", Payload = bytes };
        await Should.ThrowAsync<InvalidOperationException>(async () =>
            await new OperationalStatusProjectionWriter(store, store, store, scanner: Hexalith.Folders.Tests.OperationalStatus.OperationalStatusTestData.Scanner).ApplyAsync("tenant-a", "folder-a", "invalid",
                [OperationalStatusTestData.Stored(source)], token).ConfigureAwait(true));
        store.Snapshot<OperationalStatusCheckpoint>("statestore", OperationalStatusKeys.Checkpoint("tenant-a", "folder-a")).ShouldBeNull();
    }

    [Theory]
    [InlineData(false, nameof(FolderAccessGranted))]
    [InlineData(false, nameof(FolderAccessRevoked))]
    [InlineData(false, nameof(FolderArchived))]
    [InlineData(false, nameof(BranchRefPolicyConfigured))]
    [InlineData(false, nameof(WorkspaceContentErasureAuthorized))]
    [InlineData(true, nameof(FolderAccessGranted))]
    [InlineData(true, nameof(FolderAccessRevoked))]
    [InlineData(true, nameof(FolderArchived))]
    [InlineData(true, nameof(BranchRefPolicyConfigured))]
    [InlineData(true, nameof(WorkspaceContentErasureAuthorized))]
    public async Task UnrelatedFolderEventDoesNotResurrectExpiredWorkspaceOrFailedTaskViewsAsync(bool failedTask, string eventKind)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new();
        OperationalStatusProjectionWriter writer = new(store, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        List<IFolderEvent> history = failedTask
            ? [.. FolderLifecycleReplayFixture.CommitFailureLifecycle()]
            : [.. OperationalStatusTestData.CleanReleasedPrefix(OperationalStatusTestData.Now)];
        var initial = OperationalStatusTestData.Sources(history);
        (await writer.ApplyAsync("tenant-a", "folder-a", "initial", initial, token)).IsSuccess.ShouldBeTrue();
        string workspaceKey = OperationalStatusKeys.Workspace("tenant-a", "folder-a", "workspace-a");
        string taskKey = OperationalStatusKeys.Task("tenant-a", "folder-a", "task-a");
        foreach (string key in new[]
        {
            workspaceKey, OperationalStatusKeys.Evidence(workspaceKey), OperationalStatusKeys.Applicability(workspaceKey),
            taskKey, OperationalStatusKeys.Evidence(taskKey), OperationalStatusKeys.Applicability(taskKey),
        })
        {
            var row = await store.TryReadEtagAsync("statestore", key, token);
            (await store.TryEraseAsync("statestore", key, row.Etag, token)).ShouldBeTrue();
        }
        clock.UtcNow = initial[^1].Timestamp + OperationalStatusKeys.Retention + TimeSpan.FromDays(1);
        IFolderEvent unrelated = CreatePostWorkspaceUnrelatedEvent(eventKind, clock.UtcNow, initial.Length);
        OperationalStatusEvent unrelatedSource = CreateStampedSource(unrelated, initial.Length + 1);
        OperationalStatusEvent[] grown = [.. initial, unrelatedSource];
        (await writer.ApplyAsync("tenant-a", "folder-a", "unrelated-" + eventKind, [unrelatedSource], token)).IsSuccess.ShouldBeTrue();
        store.Snapshot<OperationalWorkspaceStatus>("statestore", workspaceKey).ShouldBeNull();
        store.Snapshot<TaskStatusReadModelSnapshot>("statestore", taskKey).ShouldBeNull();
        var rebuilt = await writer.PrepareRebuildAsync("tenant-a", "folder-a", grown, grown.Length, token);
        rebuilt.Where(static item => item.Kind == ReadModelBatchOperationKind.Write)
            .ShouldNotContain(item => item.Key == workspaceKey || item.Key == taskKey);
        var reader = new EventStoreOperationalStatusReadModel(new SharedProjectionEpochCoordinator(store, store, clock),
            clock, new OperationalStatusSequenceReader { Head = grown.Length }, scanner: OperationalStatusTestData.Scanner);
        (await reader.GetAsync(new WorkspaceStatusReadModelRequest("tenant-a", "folder-a", "workspace-a",
            "reader", "read_workspace_status", null, "correlation", "authority", "eventually_consistent"), token))
            .Status.ShouldBe(WorkspaceStatusReadModelStatus.NotFound);
        (await reader.GetAsync(new TaskStatusReadModelRequest("tenant-a", "task-a",
            "reader", "read_task_status", "correlation", "eventually_consistent")
        { AuthorizedFolderId = "folder-a", AuthorizationWatermark = "authority" }, token))
            .Status.ShouldBe(TaskStatusReadModelStatus.NotFound);
    }

    [Theory]
    [InlineData(nameof(FolderAccessGranted))]
    [InlineData(nameof(FolderAccessRevoked))]
    [InlineData(nameof(FolderArchived))]
    [InlineData(nameof(BranchRefPolicyConfigured))]
    [InlineData(nameof(WorkspaceContentErasureAuthorized))]
    public async Task UnrelatedFolderEventDoesNotExtendWorkspaceOrTaskRetentionDeadlineAsync(string eventKind)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new() { UtcNow = OperationalStatusTestData.Now.AddDays(10) };
        OperationalStatusProjectionWriter writer = new(store, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        var initial = OperationalStatusTestData.Sources(OperationalStatusTestData.CleanReleasedPrefix(OperationalStatusTestData.Now));
        (await writer.ApplyAsync("tenant-a", "folder-a", "initial", initial, token)).IsSuccess.ShouldBeTrue();
        string workspaceKey = OperationalStatusKeys.Workspace("tenant-a", "folder-a", "workspace-a");
        string taskKey = OperationalStatusKeys.Task("tenant-a", "folder-a", "task-a");
        var originalWorkspace = store.Snapshot<OperationalWorkspaceStatus>("statestore", workspaceKey)!;
        var originalTask = store.Snapshot<TaskStatusReadModelSnapshot>("statestore", taskKey)!;

        IFolderEvent unrelated = CreatePostWorkspaceUnrelatedEvent(eventKind, clock.UtcNow, initial.Length);
        OperationalStatusEvent unrelatedSource = CreateStampedSource(unrelated, initial.Length + 1);
        OperationalStatusEvent[] grown = [.. initial, unrelatedSource];
        (await writer.ApplyAsync("tenant-a", "folder-a", "unrelated-before-expiry-" + eventKind, [unrelatedSource], token)).IsSuccess.ShouldBeTrue();

        store.Snapshot<OperationalWorkspaceStatus>("statestore", workspaceKey).ShouldBe(originalWorkspace);
        store.Snapshot<TaskStatusReadModelSnapshot>("statestore", taskKey).ShouldBe(originalTask);
        DateTimeOffset expectedDeadline = OperationalStatusTestData.Now + OperationalStatusKeys.Retention;
        var rebuildOps = await writer.PrepareRebuildAsync("tenant-a", "folder-a", grown, grown.Length, token);
        rebuildOps.Single(op => op.Key == workspaceKey).ExpiresAtUtc.ShouldBe(expectedDeadline);
        rebuildOps.Single(op => op.Key == taskKey).ExpiresAtUtc.ShouldBe(expectedDeadline);
    }

    [Fact]
    public void AffectsWorkspaceOrTaskAllowlistPartitionsAllConcreteFolderEvents()
    {
        string[] actualTypes = typeof(IFolderEvent).Assembly.GetTypes()
            .Where(static type => type.IsClass && !type.IsAbstract && typeof(IFolderEvent).IsAssignableFrom(type))
            .Select(static type => type.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] affecting =
        [
            nameof(ExistingRepositoryBindingRequested),
            nameof(FolderWorkspaceLifecycleEventRecorded),
            nameof(ProviderOutcomeUnknown),
            nameof(RepositoryBindingFailed),
            nameof(RepositoryBindingReplayed),
            nameof(RepositoryBindingRequested),
            nameof(RepositoryBound),
            nameof(WorkspaceCommitFailed),
            nameof(WorkspaceCommitOutcomeUnknown),
            nameof(WorkspaceCommitSucceeded),
            nameof(WorkspaceFileMutationAccepted),
            nameof(WorkspaceLockAcquired),
            nameof(WorkspaceLockReleased),
            nameof(WorkspaceNativeTaskChanged),
            nameof(WorkspacePreparationRequested),
        ];
        string[] nonAffecting =
        [
            nameof(BranchRefPolicyConfigured),
            nameof(FolderAccessGranted),
            nameof(FolderAccessRevoked),
            nameof(FolderArchived),
            nameof(FolderCreated),
            nameof(WorkspaceContentErasureAuthorized),
        ];
        affecting.Concat(nonAffecting).Order(StringComparer.Ordinal).ShouldBe(actualTypes);
        OperationalStatusFold.AffectsWorkspaceOrTask(OperationalStatusTestData.Created()).ShouldBeFalse();
        foreach (string eventKind in new[]
        {
            nameof(FolderAccessGranted),
            nameof(FolderAccessRevoked),
            nameof(FolderArchived),
            nameof(BranchRefPolicyConfigured),
            nameof(WorkspaceContentErasureAuthorized),
        })
        {
            OperationalStatusFold.AffectsWorkspaceOrTask(CreatePostWorkspaceUnrelatedEvent(eventKind, OperationalStatusTestData.Now, 1))
                .ShouldBeFalse();
        }
        OperationalStatusFold.AffectsWorkspaceOrTask(
            OperationalStatusTestData.CleanReleasedPrefix(OperationalStatusTestData.Now).OfType<WorkspaceLockReleased>().Single())
            .ShouldBeTrue();
    }

    [Fact]
    public async Task FoldCatchUpValidatesEnvelopePositionsEvolutionAndRejectionOwnerAsync()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusProjectionWriter writer = new(store, store, store, scanner: OperationalStatusTestData.Scanner);
        ProjectionEventDto created = OperationalStatusTestData.Sources([OperationalStatusTestData.Created()])[0].Source!;
        ProjectionRequest validRequest = new("tenant-a", "folders", "folder-a", [created]);
        SharedProjectionDelivery wrongGlobal = new("folder-a", created.GlobalPosition + 1,
            JsonSerializer.SerializeToUtf8Bytes(validRequest, JsonSerializerOptions.Web),
            JsonSerializer.SerializeToUtf8Bytes(created.GlobalPosition + 1, JsonSerializerOptions.Web),
            OwnerSequenceNumber: created.SequenceNumber);
        await Should.ThrowAsync<InvalidOperationException>(() => writer.FoldCatchUpAsync(wrongGlobal, 0, token));

        SharedProjectionDelivery wrongOwnerSequence = new("folder-a", created.GlobalPosition,
            JsonSerializer.SerializeToUtf8Bytes(validRequest, JsonSerializerOptions.Web),
            JsonSerializer.SerializeToUtf8Bytes(created.GlobalPosition, JsonSerializerOptions.Web),
            OwnerSequenceNumber: created.SequenceNumber + 1);
        await Should.ThrowAsync<InvalidOperationException>(() => writer.FoldCatchUpAsync(wrongOwnerSequence, 0, token));

        SharedProjectionDelivery nullEvents = new("folder-a", created.GlobalPosition,
            JsonSerializer.SerializeToUtf8Bytes(new { tenantId = "tenant-a", domain = "folders", aggregateId = "folder-a", events = (object?)null }, JsonSerializerOptions.Web),
            JsonSerializer.SerializeToUtf8Bytes(created.GlobalPosition, JsonSerializerOptions.Web),
            OwnerSequenceNumber: created.SequenceNumber);
        await Should.ThrowAsync<InvalidOperationException>(() => writer.FoldCatchUpAsync(nullEvents, 0, token));

        SharedProjectionDelivery nullEventElement = new("folder-a", created.GlobalPosition,
            JsonSerializer.SerializeToUtf8Bytes(new { tenantId = "tenant-a", domain = "folders", aggregateId = "folder-a", events = new object?[] { null } }, JsonSerializerOptions.Web),
            JsonSerializer.SerializeToUtf8Bytes(created.GlobalPosition, JsonSerializerOptions.Web),
            OwnerSequenceNumber: created.SequenceNumber);
        await Should.ThrowAsync<InvalidOperationException>(() => writer.FoldCatchUpAsync(nullEventElement, 0, token));

        ProjectionRequest nonPositiveRequest = new("tenant-a", "folders", "folder-a", [created with { GlobalPosition = 0L }]);
        SharedProjectionDelivery nonPositiveDelivery = new("folder-a", 0L,
            JsonSerializer.SerializeToUtf8Bytes(nonPositiveRequest, JsonSerializerOptions.Web),
            JsonSerializer.SerializeToUtf8Bytes(0L, JsonSerializerOptions.Web),
            OwnerSequenceNumber: created.SequenceNumber);
        await Should.ThrowAsync<InvalidOperationException>(() => writer.FoldCatchUpAsync(nonPositiveDelivery, 0, token));

        foreach (string invalidTenant in new[] { "", " ", "system" })
        {
            ProjectionRequest invalidTenantRequest = new(invalidTenant, "folders", "folder-a", [created]);
            SharedProjectionDelivery invalidTenantDelivery = new("folder-a", created.GlobalPosition,
                JsonSerializer.SerializeToUtf8Bytes(invalidTenantRequest, JsonSerializerOptions.Web),
                JsonSerializer.SerializeToUtf8Bytes(created.GlobalPosition, JsonSerializerOptions.Web),
                OwnerSequenceNumber: created.SequenceNumber);
            await Should.ThrowAsync<InvalidOperationException>(() => writer.FoldCatchUpAsync(invalidTenantDelivery, 0, token));
        }

        // Cross-tenant journal entry in tenant-a's scope must be rejected during ApplyAsync catch-up.
        SharedProjectionEpochCoordinator coordinator = new(store, store);
        SharedProjectionScope scopeA = OperationalStatusGeneration.Scope("tenant-a");
        SharedProjectionLease leaseA = await coordinator.RegisterWriterAsync(scopeA, OperationalStatusGeneration.WriterId, token);
        ProjectionRequest foreignTenantRequest = new("tenant-b", "folders", "folder-a", [created]);
        SharedProjectionDelivery foreignTenantDelivery = new("folder-a", created.GlobalPosition,
            JsonSerializer.SerializeToUtf8Bytes(foreignTenantRequest, JsonSerializerOptions.Web),
            JsonSerializer.SerializeToUtf8Bytes(created.GlobalPosition, JsonSerializerOptions.Web),
            OwnerSequenceNumber: created.SequenceNumber);
        (await coordinator.JournalAsync(scopeA, leaseA, foreignTenantDelivery, token)).ShouldBe(SharedProjectionJournalResult.Journaled);
        await Should.ThrowAsync<InvalidOperationException>(() => writer.ApplyAsync("tenant-a", "folder-a", "cross-tenant-catchup",
            OperationalStatusTestData.Sources([OperationalStatusTestData.Created()]), token));

        ProjectionRequest unsupportedVersion = new("tenant-a", "folders", "folder-a", [created with { StoredPayloadVersion = 2 }]);
        SharedProjectionDelivery unsupportedDelivery = new("folder-a", created.GlobalPosition,
            JsonSerializer.SerializeToUtf8Bytes(unsupportedVersion, JsonSerializerOptions.Web),
            JsonSerializer.SerializeToUtf8Bytes(created.GlobalPosition, JsonSerializerOptions.Web),
            OwnerSequenceNumber: created.SequenceNumber);
        await Should.ThrowAsync<EventPayloadEvolutionException>(() => writer.FoldCatchUpAsync(unsupportedDelivery, 0, token));

        ProjectionEventDto nonFolderRejection = created with
        {
            EventTypeName = "Hexalith.Folders.Server.FolderCommandRejected",
            Payload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                CommandType = "InitializeOrganizationAclBaseline",
                Code = "StateTransitionInvalid",
            }),
        };
        ProjectionRequest foreignRejection = new("tenant-a", "folders", "folder-a", [nonFolderRejection]);
        SharedProjectionDelivery foreignDelivery = new("folder-a", created.GlobalPosition,
            JsonSerializer.SerializeToUtf8Bytes(foreignRejection, JsonSerializerOptions.Web),
            JsonSerializer.SerializeToUtf8Bytes(created.GlobalPosition, JsonSerializerOptions.Web),
            OwnerSequenceNumber: created.SequenceNumber);
        await Should.ThrowAsync<InvalidOperationException>(() => writer.FoldCatchUpAsync(foreignDelivery, 0, token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PositiveSourceHeadLagPrecedesExpiredLifecycleAndRowNotFoundAsync(bool physicallyErased)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new();
        OperationalStatusProjectionWriter writer = new(store, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        var sources = OperationalStatusTestData.Sources(OperationalStatusTestData.CleanReleasedPrefix(OperationalStatusTestData.Now));
        (await writer.ApplyAsync("tenant-a", "folder-a", "initial", sources, token)).IsSuccess.ShouldBeTrue();
        if (physicallyErased)
        {
            string lifecycleKey = OperationalStatusKeys.Lifecycle("tenant-a", "folder-a");
            string workspaceKey = OperationalStatusKeys.Workspace("tenant-a", "folder-a", "workspace-a");
            string taskKey = OperationalStatusKeys.Task("tenant-a", "folder-a", "task-a");
            foreach (string key in new[]
            {
                lifecycleKey, OperationalStatusKeys.Evidence(lifecycleKey),
                workspaceKey, OperationalStatusKeys.Evidence(workspaceKey), OperationalStatusKeys.Applicability(workspaceKey),
                taskKey, OperationalStatusKeys.Evidence(taskKey), OperationalStatusKeys.Applicability(taskKey),
            })
            {
                var row = await store.TryReadEtagAsync("statestore", key, token);
                (await store.TryEraseAsync("statestore", key, row.Etag, token)).ShouldBeTrue();
            }
        }
        clock.UtcNow = OperationalStatusTestData.Now + OperationalStatusKeys.Retention;
        var currentReader = new EventStoreOperationalStatusReadModel(new SharedProjectionEpochCoordinator(store, store, clock),
            clock, new OperationalStatusSequenceReader { Head = sources.Length }, scanner: OperationalStatusTestData.Scanner);
        var laggingReader = new EventStoreOperationalStatusReadModel(new SharedProjectionEpochCoordinator(store, store, clock),
            clock, new OperationalStatusSequenceReader { Head = sources.Length + 1 }, scanner: OperationalStatusTestData.Scanner);
        var lifecycleRequest = new FolderLifecycleStatusReadModelRequest("tenant-a", "folder-a", "reader", "read_metadata",
            null, "correlation", "authority", "eventually_consistent");
        var workspaceRequest = new WorkspaceStatusReadModelRequest("tenant-a", "folder-a", "workspace-a", "reader",
            "read_workspace_status", null, "correlation", "authority", "eventually_consistent");
        var lockRequest = new WorkspaceLockStatusReadModelRequest("tenant-a", "folder-a", "workspace-a", "reader",
            "read_lock_status", null, "correlation", "authority", "eventually_consistent");
        var cleanupRequest = new WorkspaceCleanupStatusReadModelRequest("tenant-a", "folder-a", "workspace-a", "reader",
            "read_cleanup_status", null, "correlation", "authority", "eventually_consistent");
        var taskRequest = new TaskStatusReadModelRequest("tenant-a", "task-a", "reader", "read_task_status",
            "correlation", "eventually_consistent")
        { AuthorizedFolderId = "folder-a", AuthorizationWatermark = "authority" };

        (await currentReader.GetAsync(lifecycleRequest, token)).Status.ShouldBe(FolderLifecycleStatusReadModelStatus.NotFound);
        (await laggingReader.GetAsync(lifecycleRequest, token)).Status.ShouldBe(FolderLifecycleStatusReadModelStatus.Stale);
        (await currentReader.GetAsync(workspaceRequest, token)).Status.ShouldBe(WorkspaceStatusReadModelStatus.NotFound);
        (await laggingReader.GetAsync(workspaceRequest, token)).Status.ShouldBe(WorkspaceStatusReadModelStatus.Stale);
        (await currentReader.GetAsync(lockRequest, token)).Status.ShouldBe(WorkspaceLockStatusReadModelStatus.NotFound);
        (await laggingReader.GetAsync(lockRequest, token)).Status.ShouldBe(WorkspaceLockStatusReadModelStatus.Stale);
        (await currentReader.GetAsync(cleanupRequest, token)).Status.ShouldBe(WorkspaceCleanupStatusReadModelStatus.NotFound);
        (await laggingReader.GetAsync(cleanupRequest, token)).Status.ShouldBe(WorkspaceCleanupStatusReadModelStatus.Stale);
        (await currentReader.GetAsync(taskRequest, token)).Status.ShouldBe(TaskStatusReadModelStatus.NotFound);
        (await laggingReader.GetAsync(taskRequest, token)).Status.ShouldBe(TaskStatusReadModelStatus.Stale);
    }

    [Fact]
    public async Task ConcurrentAdvanceWithDamagedViewsAfterPrepareCannotAcknowledgeAlreadyCompletedAsync()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new();
        OperationalStatusProjectionWriter baseline = new(store, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        var sources = OperationalStatusTestData.Sources(OperationalStatusTestData.CleanReleasedPrefix(OperationalStatusTestData.Now));
        (await baseline.ApplyAsync("tenant-a", "folder-a", "prefix", sources[..^1], token)).IsSuccess.ShouldBeTrue();
        string checkpointKey = store.PhysicalKey(OperationalStatusKeys.Checkpoint("tenant-a", "folder-a"));
        int checkpointReads = 0;
        bool interleaved = false;
        OperationalStatusReadObserver racingStore = new(store, beforeRead: async key =>
        {
            if (key != checkpointKey) return;
            checkpointReads++;
            // Trigger on the post-PrepareDeliveryAsync read of checkpoint in ApplyCoreAsync.
            if (!interleaved && checkpointReads == 3)
            {
                interleaved = true;
                (await baseline.ApplyAsync("tenant-a", "folder-a", "competing", [sources[^1]], token).ConfigureAwait(true)).IsSuccess.ShouldBeTrue();
                string workspaceKey = OperationalStatusKeys.Workspace("tenant-a", "folder-a", "workspace-a");
                var row = await store.TryReadEtagAsync("statestore", workspaceKey, token).ConfigureAwait(true);
                (await store.TryEraseAsync("statestore", workspaceKey, row.Etag, token).ConfigureAwait(true)).ShouldBeTrue();
            }
        });
        OperationalStatusProjectionWriter writer = new(racingStore, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        await Should.ThrowAsync<OperationalStatusUnavailableException>(() =>
            writer.ApplyAsync("tenant-a", "folder-a", "raced", [sources[^1]], token));
        interleaved.ShouldBeTrue();
    }

    [Fact]
    public async Task NonCallerTaskCanceledExceptionMapsToUnavailableAndIndeterminateWhileCallerCancelPropagatesAsync()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new();
        OperationalStatusReadObserver timeoutStore = new(store, beforeRead: _ => throw new TaskCanceledException("internal transport timeout"));
        var reader = new EventStoreOperationalStatusReadModel(new SharedProjectionEpochCoordinator(timeoutStore, store, clock),
            clock, new OperationalStatusSequenceReader { Head = 1 }, scanner: OperationalStatusTestData.Scanner);
        var lifecycleRequest = new FolderLifecycleStatusReadModelRequest("tenant-a", "folder-a", "reader", "read_metadata",
            null, "correlation", "authority", "eventually_consistent");
        var lockRequest = new WorkspaceLockStatusReadModelRequest("tenant-a", "folder-a", "workspace-a", "reader",
            "read_lock_status", null, "correlation", "authority", "eventually_consistent");
        var workspaceRequest = new WorkspaceStatusReadModelRequest("tenant-a", "folder-a", "workspace-a", "reader",
            "read_workspace_status", null, "correlation", "authority", "eventually_consistent");
        var cleanupRequest = new WorkspaceCleanupStatusReadModelRequest("tenant-a", "folder-a", "workspace-a", "reader",
            "read_cleanup_status", null, "correlation", "authority", "eventually_consistent");
        var taskRequest = new TaskStatusReadModelRequest("tenant-a", "task-a", "reader", "read_task_status",
            "correlation", "eventually_consistent")
        { AuthorizedFolderId = "folder-a", AuthorizationWatermark = "authority" };
        var branchRefRequest = new BranchRefPolicyReadModelRequest("tenant-a", "folder-a", "reader", "read_branch_ref_policy",
            null, "correlation", "authority", "eventually_consistent");

        (await reader.GetAsync(lifecycleRequest, token)).Status.ShouldBe(FolderLifecycleStatusReadModelStatus.Unavailable);
        (await reader.GetAsync(lockRequest, token)).Status.ShouldBe(WorkspaceLockStatusReadModelStatus.Unavailable);
        (await reader.GetAsync(workspaceRequest, token)).Status.ShouldBe(WorkspaceStatusReadModelStatus.Unavailable);
        (await reader.GetAsync(cleanupRequest, token)).Status.ShouldBe(WorkspaceCleanupStatusReadModelStatus.Unavailable);
        (await reader.GetAsync(taskRequest, token)).Status.ShouldBe(TaskStatusReadModelStatus.Unavailable);
        (await reader.GetAsync(branchRefRequest, token)).Status.ShouldBe(BranchRefPolicyReadModelStatus.Unavailable);
        var writer = new OperationalStatusProjectionWriter(timeoutStore, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        var result = await writer.ApplyAsync("tenant-a", "folder-a", "timeout",
            OperationalStatusTestData.Sources([OperationalStatusTestData.Created()]), token);
        result.Status.ShouldBe(ReadModelBatchStatus.Indeterminate);
        result.RecoveryReason.ShouldBe("operational_store_unavailable");

        using CancellationTokenSource caller = new();
        caller.Cancel();
        await Should.ThrowAsync<OperationCanceledException>(() => reader.GetAsync(lifecycleRequest, caller.Token));
        await Should.ThrowAsync<OperationCanceledException>(() => reader.GetAsync(lockRequest, caller.Token));
        await Should.ThrowAsync<OperationCanceledException>(() => reader.GetAsync(workspaceRequest, caller.Token));
        await Should.ThrowAsync<OperationCanceledException>(() => reader.GetAsync(cleanupRequest, caller.Token));
        await Should.ThrowAsync<OperationCanceledException>(() => reader.GetAsync(taskRequest, caller.Token));
        await Should.ThrowAsync<OperationCanceledException>(() => reader.GetAsync(branchRefRequest, caller.Token));
        await Should.ThrowAsync<OperationCanceledException>(() => writer.ApplyAsync("tenant-a", "folder-a", "canceled",
            OperationalStatusTestData.Sources([OperationalStatusTestData.Created()]), caller.Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EmptyPlanFollowedByLaterSameGenerationCheckpointRevalidatesRequiredViewsAsync(bool damageView)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new();
        OperationalStatusProjectionWriter baseline = new(store, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        List<IFolderEvent> history = [.. OperationalStatusTestData.CleanReleasedPrefix(OperationalStatusTestData.Now)];
        var initial = OperationalStatusTestData.Sources(history);
        (await baseline.ApplyAsync("tenant-a", "folder-a", "initial", initial, token)).IsSuccess.ShouldBeTrue();
        history.Add(RoundFiveOperationalHistory.Grant(OperationalStatusTestData.Now.AddSeconds(10)));
        var grown = OperationalStatusTestData.Sources(history);
        string checkpointKey = store.PhysicalKey(OperationalStatusKeys.Checkpoint("tenant-a", "folder-a"));
        int checkpointReads = 0;
        bool interleaved = false;
        OperationalStatusReadObserver racingStore = new(store, beforeRead: async key =>
        {
            if (key != checkpointKey) return;
            checkpointReads++;
            // Read 1 observes the already admitted duplicate.
            // Read 2 is inside PrepareDeliveryCoreAsync (which sees seq == initial.Length and returns an empty plan).
            // Read 3 is the post-PrepareDeliveryCoreAsync read of `before` in ApplyCoreAsync.
            if (!interleaved && checkpointReads == 3)
            {
                interleaved = true;
                (await baseline.ApplyAsync("tenant-a", "folder-a", "competing-same-gen", [grown[^1]], token).ConfigureAwait(true)).IsSuccess.ShouldBeTrue();
                if (damageView)
                {
                    string workspaceKey = OperationalStatusKeys.Workspace("tenant-a", "folder-a", "workspace-a");
                    var row = await store.TryReadEtagAsync("statestore", workspaceKey, token).ConfigureAwait(true);
                    (await store.TryEraseAsync("statestore", workspaceKey, row.Etag, token).ConfigureAwait(true)).ShouldBeTrue();
                }
            }
        });
        OperationalStatusProjectionWriter writer = new(racingStore, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        if (damageView)
        {
            await Should.ThrowAsync<OperationalStatusUnavailableException>(() =>
                writer.ApplyAsync("tenant-a", "folder-a", "duplicate-raced-damaged", [initial[^1]], token));
        }
        else
        {
            var result = await writer.ApplyAsync("tenant-a", "folder-a", "duplicate-raced-healthy", [initial[^1]], token);
            result.Status.ShouldBe(ReadModelBatchStatus.AlreadyCompleted);
        }
        interleaved.ShouldBeTrue();
    }

    [Fact]
    public async Task PostDeadlineNamedRebuildAndRepairRetireRestampedGenerationZeroViewsAsync()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new() { UtcNow = OperationalStatusTestData.Now.AddSeconds(60) };
        store.BatchOptions.TimeProvider = clock;
        OperationalStatusProjectionWriter writer = new(store, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        List<IFolderEvent> history = [.. OperationalStatusTestData.CleanReleasedPrefix(OperationalStatusTestData.Now)];
        history.Add(RoundFiveOperationalHistory.Grant(OperationalStatusTestData.Now.AddSeconds(53)));
        var sources = OperationalStatusTestData.Sources(history);
        (await writer.ApplyAsync("tenant-a", "folder-a", "initial", sources, token)).IsSuccess.ShouldBeTrue();

        // Simulate a pre-patch Generation 0 restamp of workspace-a and task-a with seq 9 (+53s deadline),
        // including the extended CopyOnWrite pointer deadlines written by the pre-patch writer.
        string workspaceKey = OperationalStatusKeys.Workspace("tenant-a", "folder-a", "workspace-a");
        string taskKey = OperationalStatusKeys.Task("tenant-a", "folder-a", "task-a");
        DateTimeOffset restampedTime = OperationalStatusTestData.Now.AddSeconds(53);
        DateTimeOffset restampedDeadline = restampedTime + OperationalStatusKeys.Retention;
        var originalWorkspace = store.Snapshot<OperationalWorkspaceStatus>("statestore", workspaceKey)!;
        var restampedWorkspace = originalWorkspace with
        {
            Sequence = sources.Length,
            Workspace = originalWorkspace.Workspace with
            {
                Freshness = originalWorkspace.Workspace.Freshness with { ObservedAt = restampedTime, ProjectionWatermark = sources.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            },
            Lock = originalWorkspace.Lock with
            {
                Freshness = originalWorkspace.Lock.Freshness with { ObservedAt = restampedTime, ProjectionWatermark = sources.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            },
            Cleanup = originalWorkspace.Cleanup with
            {
                Freshness = originalWorkspace.Cleanup.Freshness with { ObservedAt = restampedTime, ProjectionWatermark = sources.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            },
        };
        var originalTask = store.Snapshot<TaskStatusReadModelSnapshot>("statestore", taskKey)!;
        var restampedTask = originalTask with
        {
            Freshness = originalTask.Freshness with { ObservedAt = restampedTime, ProjectionWatermark = sources.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) },
        };
        SharedProjectionScope scope = OperationalStatusGeneration.Scope("tenant-a");
        string scopeHash = scope.ComputeHash();
        static string CowPointerKey(string hash, string logicalKey)
            => "shared-cow-pointer:" + hash + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(logicalKey)));
        store.SeedRaw("statestore", workspaceKey, restampedWorkspace);
        store.SeedRaw("statestore", taskKey, restampedTask);
        foreach (string restampedKey in new[]
        {
            workspaceKey, OperationalStatusKeys.Evidence(workspaceKey), OperationalStatusKeys.Applicability(workspaceKey),
            taskKey, OperationalStatusKeys.Evidence(taskKey), OperationalStatusKeys.Applicability(taskKey),
        })
        {
            string pointerKey = CowPointerKey(scopeHash, restampedKey);
            JsonObject pointer = store.Inner.Snapshot<JsonObject>("statestore", pointerKey)!.DeepClone().AsObject();
            pointer["latestExpiresAtUtc"] = restampedDeadline;
            store.Inner.SeedRaw("statestore", pointerKey, pointer);
        }

        // Advance clock past the original 400-day deadline (+5s), while still before the restamped deadline (+53s).
        clock.UtcNow = OperationalStatusTestData.Now + OperationalStatusKeys.Retention + TimeSpan.FromSeconds(5);

        // Verify PrepareRebuildAsync explicitly retires every restamped expired key instead of omitting them.
        var rebuildOps = await writer.PrepareRebuildAsync("tenant-a", "folder-a", sources, sources.Length, token);
        rebuildOps.Where(static op => op.Kind == ReadModelBatchOperationKind.Delete).Select(static op => op.Key)
            .Order(StringComparer.Ordinal).ShouldBe(new[]
            {
                workspaceKey, OperationalStatusKeys.Evidence(workspaceKey), OperationalStatusKeys.Applicability(workspaceKey),
                taskKey, OperationalStatusKeys.Evidence(taskKey), OperationalStatusKeys.Applicability(taskKey),
            }.Order(StringComparer.Ordinal));
        rebuildOps.Where(static op => op.Kind == ReadModelBatchOperationKind.Write)
            .ShouldNotContain(op => op.Key == workspaceKey || op.Key == taskKey);

        (await NamedOperationalStatusRebuildFixture.RebuildAsync(store, "tenant-a", "folder-a", "post-deadline-cutover",
            sources, sources.Length, token, clock: clock)).IsSuccess.ShouldBeTrue();
        var reader = new EventStoreOperationalStatusReadModel(new SharedProjectionEpochCoordinator(store, store, clock),
            clock, new OperationalStatusSequenceReader { Head = sources.Length }, scanner: OperationalStatusTestData.Scanner);
        var workspaceRequest = new WorkspaceStatusReadModelRequest("tenant-a", "folder-a", "workspace-a",
            "reader", "read_workspace_status", null, "correlation", "authority", "eventually_consistent");
        var taskRequest = new TaskStatusReadModelRequest("tenant-a", "task-a",
            "reader", "read_task_status", "correlation", "eventually_consistent")
        { AuthorizedFolderId = "folder-a", AuthorizationWatermark = "authority" };
        var lifecycleRequest = new FolderLifecycleStatusReadModelRequest("tenant-a", "folder-a",
            "reader", "read_metadata", null, "correlation", "authority", "eventually_consistent");

        (await reader.GetAsync(workspaceRequest, token)).Status.ShouldBe(WorkspaceStatusReadModelStatus.NotFound);
        (await reader.GetAsync(taskRequest, token)).Status.ShouldBe(TaskStatusReadModelStatus.NotFound);
        (await reader.GetAsync(lifecycleRequest, token)).Status.ShouldBe(FolderLifecycleStatusReadModelStatus.Available);

        // Fresh repair rebuild (Generation 2) must likewise never inherit the restamped Generation 0 rows.
        (await NamedOperationalStatusRebuildFixture.RebuildAsync(store, "tenant-a", "folder-a", "post-deadline-repair",
            sources, sources.Length, token, clock: clock)).IsSuccess.ShouldBeTrue();
        (await reader.GetAsync(workspaceRequest, token)).Status.ShouldBe(WorkspaceStatusReadModelStatus.NotFound);
        (await reader.GetAsync(taskRequest, token)).Status.ShouldBe(TaskStatusReadModelStatus.NotFound);
        (await reader.GetAsync(lifecycleRequest, token)).Status.ShouldBe(FolderLifecycleStatusReadModelStatus.Available);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostRecheckConfirmedStabilityFenceAndTamperedConfirmedCheckpointReturnRetryAsync(bool tamperConfirmed)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new();
        OperationalStatusProjectionWriter baseline = new(store, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        List<IFolderEvent> history = [.. OperationalStatusTestData.CleanReleasedPrefix(OperationalStatusTestData.Now)];
        var initial = OperationalStatusTestData.Sources(history);
        (await baseline.ApplyAsync("tenant-a", "folder-a", "initial", initial, token)).IsSuccess.ShouldBeTrue();
        history.Add(RoundFiveOperationalHistory.Grant(OperationalStatusTestData.Now.AddSeconds(10)));
        history.Add(CreatePostWorkspaceUnrelatedEvent(nameof(FolderAccessRevoked), OperationalStatusTestData.Now.AddSeconds(20), initial.Length + 1));
        var grown = OperationalStatusTestData.Sources(history);
        string checkpointKey = store.PhysicalKey(OperationalStatusKeys.Checkpoint("tenant-a", "folder-a"));
        int checkpointReads = 0;
        bool triggeredBefore = false;
        bool triggeredConfirmed = false;
        OperationalStatusReadObserver racingStore = new(store, beforeRead: async key =>
        {
            if (key != checkpointKey) return;
            checkpointReads++;
            // Read 1 observes the already admitted duplicate.
            // Read 2: initial PrepareDeliveryCoreAsync (seq 8, returns empty plan).
            // Read 3: `before` attempt 1 in ApplyCoreAsync -> advance to seq 9 (epoch ETag changes so ReadAsync retries at Read 4).
            if (!triggeredBefore && checkpointReads == 3)
            {
                triggeredBefore = true;
                (await baseline.ApplyAsync("tenant-a", "folder-a", "advance-to-9", [grown[^2]], token).ConfigureAwait(true)).IsSuccess.ShouldBeTrue();
            }
            // Read 5: recheck PrepareDeliveryCoreAsync (seq 9, returns empty plan).
            // Read 6: `confirmed` read in ApplyCoreAsync -> either advance to seq 10 or tamper confirmed fields while keeping the same IntegrityDigest.
            else if (!triggeredConfirmed && checkpointReads == 6)
            {
                triggeredConfirmed = true;
                if (tamperConfirmed)
                {
                    OperationalStatusCheckpoint current = store.Snapshot<OperationalStatusCheckpoint>("statestore",
                        OperationalStatusKeys.Checkpoint("tenant-a", "folder-a"))!;
                    store.SeedRaw("statestore", OperationalStatusKeys.Checkpoint("tenant-a", "folder-a"),
                        current with { ObservedAt = current.ObservedAt.AddMinutes(1) });
                }
                else
                {
                    (await baseline.ApplyAsync("tenant-a", "folder-a", "advance-to-10", [grown[^1]], token).ConfigureAwait(true)).IsSuccess.ShouldBeTrue();
                }
            }
        });
        OperationalStatusProjectionWriter writer = new(racingStore, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        ReadModelBatchResult result = await writer.ApplyAsync("tenant-a", "folder-a", "post-recheck-race", [initial[^1]], token);
        triggeredBefore.ShouldBeTrue();
        triggeredConfirmed.ShouldBeTrue();
        result.Status.ShouldBe(ReadModelBatchStatus.Indeterminate);
        result.RecoveryReason.ShouldBe("operational_delivery_retry");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RequireCurrentViewsRejectsSurvivingApplicabilityWhenValueAndEvidenceAreAbsentAsync(bool malformedApplicability)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new();
        OperationalStatusProjectionWriter writer = new(store, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        List<IFolderEvent> history = [.. OperationalStatusTestData.CleanReleasedPrefix(OperationalStatusTestData.Now)];
        var initial = OperationalStatusTestData.Sources(history);
        (await writer.ApplyAsync("tenant-a", "folder-a", "initial", initial, token)).IsSuccess.ShouldBeTrue();

        string workspaceKey = OperationalStatusKeys.Workspace("tenant-a", "folder-a", "workspace-a");
        foreach (string key in new[] { workspaceKey, OperationalStatusKeys.Evidence(workspaceKey) })
        {
            var row = await store.TryReadEtagAsync("statestore", key, token);
            (await store.TryEraseAsync("statestore", key, row.Etag, token)).ShouldBeTrue();
        }
        if (malformedApplicability)
        {
            store.SeedRaw("statestore", OperationalStatusKeys.Applicability(workspaceKey), JsonNode.Parse("{\"sequence\":\"corrupt\"}")!);
        }

        history.Add(RoundFiveOperationalHistory.Grant(OperationalStatusTestData.Now.AddSeconds(5)));
        var grown = OperationalStatusTestData.Sources(history);
        await Should.ThrowAsync<OperationalStatusUnavailableException>(() =>
            writer.ApplyAsync("tenant-a", "folder-a", "unrelated-with-surviving-applicability", [grown[^1]], token));
        store.Snapshot<OperationalStatusCheckpoint>("statestore", OperationalStatusKeys.Checkpoint("tenant-a", "folder-a"))!
            .Sequence.ShouldBe(initial.Length);
    }

    [Fact]
    public async Task CrossHostClockSkewPostDeadlineRebuildRetiresPriorCowPointerAsync()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusClock writerClock = new() { UtcNow = OperationalStatusTestData.Now };
        store.BatchOptions.TimeProvider = writerClock;
        OperationalStatusProjectionWriter writer = new(store, store, store, writerClock, scanner: OperationalStatusTestData.Scanner);
        var sources = OperationalStatusTestData.Sources(OperationalStatusTestData.CleanReleasedPrefix(OperationalStatusTestData.Now));
        (await writer.ApplyAsync("tenant-a", "folder-a", "initial", sources, token)).IsSuccess.ShouldBeTrue();

        // Advance rebuild host clock 1 second past the 400-day deadline so ReadGenerationJsonAsync returns
        // Value=null, ETag=null, PointerETag!=null, while a skewed reader host is still 1 minute before deadline.
        writerClock.UtcNow = OperationalStatusTestData.Now + OperationalStatusKeys.Retention + TimeSpan.FromSeconds(1);
        string workspaceKey = OperationalStatusKeys.Workspace("tenant-a", "folder-a", "workspace-a");
        string taskKey = OperationalStatusKeys.Task("tenant-a", "folder-a", "task-a");
        string lifecycleKey = OperationalStatusKeys.Lifecycle("tenant-a", "folder-a");
        var rebuildOps = await writer.PrepareRebuildAsync("tenant-a", "folder-a", sources, sources.Length, token);
        rebuildOps.Where(static op => op.Kind == ReadModelBatchOperationKind.Delete).Select(static op => op.Key)
            .Order(StringComparer.Ordinal).ShouldBe(new[]
            {
                lifecycleKey, OperationalStatusKeys.Evidence(lifecycleKey),
                workspaceKey, OperationalStatusKeys.Evidence(workspaceKey), OperationalStatusKeys.Applicability(workspaceKey),
                taskKey, OperationalStatusKeys.Evidence(taskKey), OperationalStatusKeys.Applicability(taskKey),
            }.Order(StringComparer.Ordinal));

        (await NamedOperationalStatusRebuildFixture.RebuildAsync(store, "tenant-a", "folder-a", "skewed-host-cutover",
            sources, sources.Length, token, clock: writerClock)).IsSuccess.ShouldBeTrue();

        OperationalStatusClock skewedReaderClock = new() { UtcNow = OperationalStatusTestData.Now + OperationalStatusKeys.Retention - TimeSpan.FromMinutes(1) };
        var skewedReader = new EventStoreOperationalStatusReadModel(new SharedProjectionEpochCoordinator(store, store, skewedReaderClock),
            skewedReaderClock, new OperationalStatusSequenceReader { Head = sources.Length }, scanner: OperationalStatusTestData.Scanner);
        (await skewedReader.GetAsync(new WorkspaceStatusReadModelRequest("tenant-a", "folder-a", "workspace-a",
            "reader", "read_workspace_status", null, "correlation", "authority", "eventually_consistent"), token))
            .Status.ShouldBe(WorkspaceStatusReadModelStatus.NotFound);
        (await skewedReader.GetAsync(new TaskStatusReadModelRequest("tenant-a", "task-a",
            "reader", "read_task_status", "correlation", "eventually_consistent")
        { AuthorizedFolderId = "folder-a", AuthorizationWatermark = "authority" }, token))
            .Status.ShouldBe(TaskStatusReadModelStatus.NotFound);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostDeadlineRebuildRetiresKeysWhenPriorProbeThrowsMissingValueOrJsonExceptionAsync(bool throwJsonException)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new() { UtcNow = OperationalStatusTestData.Now.AddSeconds(60) };
        store.BatchOptions.TimeProvider = clock;
        OperationalStatusProjectionWriter baseline = new(store, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        List<IFolderEvent> history = [.. OperationalStatusTestData.CleanReleasedPrefix(OperationalStatusTestData.Now)];
        history.Add(RoundFiveOperationalHistory.Grant(OperationalStatusTestData.Now.AddSeconds(53)));
        var sources = OperationalStatusTestData.Sources(history);
        (await baseline.ApplyAsync("tenant-a", "folder-a", "initial", sources, token)).IsSuccess.ShouldBeTrue();

        string workspaceKey = OperationalStatusKeys.Workspace("tenant-a", "folder-a", "workspace-a");
        SharedProjectionScope scope = OperationalStatusGeneration.Scope("tenant-a");
        string scopeHash = scope.ComputeHash();
        string pointerKey = "shared-cow-pointer:" + scopeHash + ":"
            + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(workspaceKey)));
        JsonObject pointer = store.Inner.Snapshot<JsonObject>("statestore", pointerKey)!.DeepClone().AsObject();
        pointer["latestExpiresAtUtc"] = OperationalStatusTestData.Now.AddSeconds(53) + OperationalStatusKeys.Retention;
        store.Inner.SeedRaw("statestore", pointerKey, pointer);

        if (!throwJsonException)
        {
            // Physically erase the Gen 0 data key before advancing past the original deadline while keeping
            // the unexpired CoW pointer so ReadGenerationJsonAsync throws SharedProjectionReadUnavailableException
            // ("A selected copy-on-write value is missing.").
            var row = await store.TryReadEtagAsync("statestore", workspaceKey, token);
            (await store.TryEraseAsync("statestore", workspaceKey, row.Etag, token)).ShouldBeTrue();
        }

        clock.UtcNow = OperationalStatusTestData.Now + OperationalStatusKeys.Retention + TimeSpan.FromSeconds(5);

        if (throwJsonException)
        {
            string physicalWorkspaceKey = store.PhysicalKey(workspaceKey);
            bool injected = false;
            OperationalStatusReadObserver corruptStore = new(store, beforeRead: key =>
            {
                if (key == physicalWorkspaceKey)
                {
                    injected = true;
                    throw new JsonException("corrupt prior view bytes");
                }
                return Task.CompletedTask;
            });
            OperationalStatusProjectionWriter corruptWriter = new(corruptStore, store, store, clock, scanner: OperationalStatusTestData.Scanner);
            var ops = await corruptWriter.PrepareRebuildAsync("tenant-a", "folder-a", sources, sources.Length, token);
            injected.ShouldBeTrue();
            ops.ShouldContain(op => op.Kind == ReadModelBatchOperationKind.Delete && op.Key == workspaceKey);
        }
        else
        {
            var ops = await baseline.PrepareRebuildAsync("tenant-a", "folder-a", sources, sources.Length, token);
            ops.ShouldContain(op => op.Kind == ReadModelBatchOperationKind.Delete && op.Key == workspaceKey);
            (await NamedOperationalStatusRebuildFixture.RebuildAsync(store, "tenant-a", "folder-a", "missing-value-retire",
                sources, sources.Length, token, clock: clock)).IsSuccess.ShouldBeTrue();
            var reader = new EventStoreOperationalStatusReadModel(new SharedProjectionEpochCoordinator(store, store, clock),
                clock, new OperationalStatusSequenceReader { Head = sources.Length }, scanner: OperationalStatusTestData.Scanner);
            (await reader.GetAsync(new WorkspaceStatusReadModelRequest("tenant-a", "folder-a", "workspace-a",
                "reader", "read_workspace_status", null, "correlation", "authority", "eventually_consistent"), token))
                .Status.ShouldBe(WorkspaceStatusReadModelStatus.NotFound);
        }
    }

    private static IFolderEvent CreatePostWorkspaceUnrelatedEvent(string eventKind, DateTimeOffset occurredAt, long sourceGeneration)
        => eventKind switch
        {
            nameof(FolderAccessGranted) => RoundFiveOperationalHistory.Grant(occurredAt),
            nameof(FolderAccessRevoked) => new FolderAccessRevoked(
                "tenant-a", "tenant-a", "folder-a", FolderAccessPrincipalKind.User, "principal-a", "read_metadata",
                "principal-a", "revoke-correlation", "revoke-task", "revoke-key", "revoke-fingerprint", 2, occurredAt),
            nameof(FolderArchived) => new FolderArchived(
                "tenant-a", "tenant-a", "folder-a", FolderArchiveReasonCode.CallerRequested,
                "principal-a", "archive-correlation", "archive-task", "archive-key", "archive-fingerprint", occurredAt),
            nameof(BranchRefPolicyConfigured) => new BranchRefPolicyConfigured(
                "tenant-a", "tenant-a", "folder-a", "binding-a", "branch-policy-b", "branch_ref_primary", [], [],
                "principal-a", "policy-correlation", "policy-task", "policy-key-2", "policy-fingerprint-2", occurredAt),
            nameof(WorkspaceContentErasureAuthorized) => new WorkspaceContentErasureAuthorized(
                "tenant-a", "tenant-a", "folder-a", "workspace-a", "erasure-receipt-a", sourceGeneration,
                "principal-a", "erasure-correlation", "erasure-task", "erasure-key", "erasure-fingerprint", occurredAt),
            _ => throw new ArgumentOutOfRangeException(nameof(eventKind), eventKind, "Unsupported test event kind."),
        };

    private static OperationalStatusEvent CreateStampedSource(IFolderEvent value, long sequence)
    {
        var envelope = OperationalStatusTestData.Envelope(value, sequence) with { PayloadVersion = 1 };
        var dto = new ProjectionEventDto(envelope.EventTypeName, envelope.Payload, envelope.SerializationFormat,
            sequence, envelope.Timestamp, envelope.CorrelationId, envelope.MessageId)
        { MetadataVersion = 1, StoredPayloadVersion = 1, GlobalPosition = sequence };
        OperationalStatusTestData.NativeSource.Remember(value.ManagedTenantId, value.FolderId, dto);
        return OperationalStatusEventReader.ReadStored(envelope);
    }
}
