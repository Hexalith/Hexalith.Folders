using System.Collections.Frozen;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Projections.OperationalStatus;
using Hexalith.Folders.Testing.Paths;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Tests.Aggregates.Folder;

/// <summary>Verifies parity, invariants, and O(n) scaling of <see cref="FolderStateApply.ApplyBatch"/>.</summary>
public sealed class FolderStateBatchApplyTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly FolderStreamName StreamName = FolderStreamName.Create("tenant-a", "folder-a");

    /// <summary>Verifies batch folding produces exact parity with sequential single-event folding across all folder collections.</summary>
    [Fact]
    public void ApplyBatchMatchesSequentialApplyAcrossContentPublicationsIdentitiesCommitsAccessAndNativeTasks()
    {
        List<IFolderEvent> events = CreateWorkspaceBootstrapEvents();

        // ACL grant -> revoke -> out-of-order stale grant -> newer grant preserving revocation history.
        events.Add(new FolderAccessGranted("tenant-a", "tenant-a", "folder-a", FolderAccessPrincipalKind.User,
            "user-b", "read_metadata", "admin-a", "corr-1", "task-acl", "acl-1", "fp-acl-1", 10, BaseTime));
        events.Add(new FolderAccessRevoked("tenant-a", "tenant-a", "folder-a", FolderAccessPrincipalKind.User,
            "user-b", "read_metadata", "admin-a", "corr-1", "task-acl", "acl-2", "fp-acl-2", 20, BaseTime.AddSeconds(1)));
        events.Add(new FolderAccessGranted("tenant-a", "tenant-a", "folder-a", FolderAccessPrincipalKind.User,
            "user-b", "read_metadata", "admin-a", "corr-1", "task-acl", "acl-stale", "fp-acl-stale", 15, BaseTime.AddSeconds(2)));
        events.Add(new FolderAccessGranted("tenant-a", "tenant-a", "folder-a", FolderAccessPrincipalKind.User,
            "user-b", "read_metadata", "admin-a", "corr-1", "task-acl", "acl-3", "fp-acl-3", 30, BaseTime.AddSeconds(3)));

        // Content publications across multiple paths: add/update/update, add/remove/re-add at same path, and metadata-only mutation.
        events.Add(CreateContentMutation("docs/a.txt", "file-a", "op-a-1", "cmd-a-1", "add", 1, 1, "task-a", "receipt-a-1"));
        events.Add(CreateContentMutation("docs/a.txt", "file-a", "op-a-2", "cmd-a-2", "change", 2, 1, "task-a", "receipt-a-2"));
        events.Add(CreateContentMutation("docs/a.txt", "file-a", "op-a-3", "cmd-a-3", "change", 3, 1, "task-a", "receipt-a-3"));
        events.Add(CreateContentMutation("docs/b.txt", "file-b", "op-b-1", "cmd-b-1", "add", 1, 1, "task-a", "receipt-b-1", projectRef: "proj-ref-1"));
        events.Add(CreateContentMutation("docs/b.txt", "file-b", "op-b-2", "cmd-b-2", "remove", 2, 1, "task-a", null, projectRef: "proj-ref-1"));
        events.Add(CreateContentMutation("docs/b.txt", "file-c", "op-c-1", "cmd-c-1", "add", 1, 1, "task-a", "receipt-c-1"));
        events.Add(CreateMetadataOnlyMutation("docs/legacy.txt", "file-d", "op-d-1", "cmd-d-1", "task-a"));

        // Commit snapshots active file receipts (file-a -> receipt-a-3, file-c -> receipt-c-1; file-b inactive).
        events.Add(new WorkspaceCommitSucceeded("tenant-a", "tenant-a", "folder-a", "workspace-a",
            FolderWorkspaceLifecycleEvent.CommitSucceeded, "commit-1", "sha-commit-1", "success",
            "author-ref", "main", "standard", "digest-commit-1", "user-a", "corr-1", "task-a",
            "commit-key-1", "fp-commit-1", BaseTime.AddSeconds(10)));

        // Release commit lock to Ready, acquire second lock fence, stage v4 of file-a (CommittedContentReferences must still hold receipt-a-3), close lifecycle, then release.
        events.Add(new WorkspaceLockReleased("tenant-a", "tenant-a", "folder-a", "workspace-a",
            FolderWorkspaceLifecycleEvent.WorkspaceLockReleased, "lock-1", "task-a", "caller_completed", "lease_until_expiry",
            BaseTime, BaseTime, BaseTime.AddSeconds(120),
            "user-a", "corr-1", "task-a", "release-key-1", "fp-release-1", BaseTime.AddSeconds(11)));
        events.Add(CreateLockAcquired("task-b", 2, "lock-2", BaseTime.AddSeconds(12)));
        events.Add(CreateContentMutation("docs/a.txt", "file-a", "op-a-4", "cmd-a-4", "change", 4, 2, "task-b", "receipt-a-4"));
        events.Add(new FolderWorkspaceLifecycleEventRecorded("tenant-a", "tenant-a", "folder-a", "workspace-a",
            FolderWorkspaceLifecycleEvent.CommitSucceeded, null, "close-2", "corr-2", "task-b",
            "close-key-2", "fp-close-2", BaseTime.AddSeconds(14)));
        events.Add(new WorkspaceLockReleased("tenant-a", "tenant-a", "folder-a", "workspace-a",
            FolderWorkspaceLifecycleEvent.WorkspaceLockReleased, "lock-2", "task-b", "completed", "active",
            BaseTime.AddSeconds(12), BaseTime.AddSeconds(12), BaseTime.AddSeconds(132),
            "user-a", "corr-2", "task-b", "release-key-2", "fp-release-2", BaseTime.AddSeconds(15)));

        // Erasure authorization + native task acquire/renew/complete + native task acquire/release.
        events.Add(new WorkspaceContentErasureAuthorized("tenant-a", "tenant-a", "folder-a", "workspace-a",
            ReceiptId("erased-1"), 12, "user-a", "corr-3", "task-erase", "erase-key-1", "fp-erase-1", BaseTime.AddSeconds(16)));
        events.Add(new WorkspaceNativeTaskChanged("tenant-a", "tenant-a", "folder-a", "workspace-a",
            "acquire", "native-lock-1", 3, 60, BaseTime.AddSeconds(20), BaseTime.AddSeconds(80), null,
            "user-a", "corr-4", "task-native-1", "native-acq-1", "fp-native-acq-1", BaseTime.AddSeconds(20)));
        events.Add(new WorkspaceNativeTaskChanged("tenant-a", "tenant-a", "folder-a", "workspace-a",
            "renew", "native-lock-1", 3, 60, BaseTime.AddSeconds(25), BaseTime.AddSeconds(85), null,
            "user-a", "corr-4", "task-native-1", "native-ren-1", "fp-native-ren-1", BaseTime.AddSeconds(25)));
        events.Add(new WorkspaceNativeTaskChanged("tenant-a", "tenant-a", "folder-a", "workspace-a",
            "complete", "native-lock-1", 3, 60, BaseTime.AddSeconds(25), BaseTime.AddSeconds(85), "pub-native-1",
            "user-a", "corr-4", "task-native-1", "native-cmp-1", "fp-native-cmp-1", BaseTime.AddSeconds(30)));
        events.Add(new WorkspaceNativeTaskChanged("tenant-a", "tenant-a", "folder-a", "workspace-a",
            "acquire", "native-lock-2", 4, 60, BaseTime.AddSeconds(40), BaseTime.AddSeconds(100), null,
            "user-a", "corr-5", "task-native-2", "native-acq-2", "fp-native-acq-2", BaseTime.AddSeconds(40)));
        events.Add(new WorkspaceNativeTaskChanged("tenant-a", "tenant-a", "folder-a", "workspace-a",
            "release", "native-lock-2", 4, 60, BaseTime.AddSeconds(40), BaseTime.AddSeconds(40), null,
            "user-a", "corr-5", "task-native-2", "native-rel-2", "fp-native-rel-2", BaseTime.AddSeconds(45)));

        FolderState sequential = FolderState.Empty;
        foreach (IFolderEvent folderEvent in events)
        {
            sequential = FolderStateApply.Apply(sequential, folderEvent, StreamName);
        }

        FolderState batched = FolderState.Empty.Apply(events, StreamName);

        int splitIndex = 12;
        FolderState snapshot = FolderState.Empty.Apply(events.Take(splitIndex), StreamName);
        int snapshotPublicationsBefore = snapshot.ContentPublications.Count;
        int snapshotIdentitiesBefore = snapshot.FileIdentities.Count;
        FolderState fromSnapshot = snapshot.Apply(events.Skip(splitIndex), StreamName);

        int observedCount = 0;
        int publicationReferenceChanges = 0;
        FolderState observed = FolderStateApply.ApplyBatch(FolderState.Empty, events, StreamName, (before, after) =>
        {
            observedCount++;
            if (!ReferenceEquals(before.ContentPublications, after.ContentPublications))
            {
                publicationReferenceChanges++;
            }
        });

        AssertStatesEquivalent(sequential, batched);
        AssertStatesEquivalent(sequential, fromSnapshot);
        AssertStatesEquivalent(sequential, observed);

        observedCount.ShouldBe(events.Count);
        publicationReferenceChanges.ShouldBe(7);
        snapshot.ContentPublications.Count.ShouldBe(snapshotPublicationsBefore);
        snapshot.FileIdentities.Count.ShouldBe(snapshotIdentitiesBefore);
        batched.ContentPublications.Count.ShouldBe(7);
        batched.CommittedContentReferences.Count.ShouldBe(2);
        batched.CommittedContentReferences["file-a"].ShouldBe(ReceiptId("receipt-a-3"));
        batched.CommittedContentReferences["file-c"].ShouldBe(ReceiptId("receipt-c-1"));
        batched.FileIdentities["file-b"].Active.ShouldBeFalse();
        batched.FileIdentities["file-c"].Active.ShouldBeTrue();
        batched.NativeReleasedLeaseFences.Count.ShouldBe(1);
        batched.TaskClosures.Count.ShouldBe(3);
    }

    /// <summary>Verifies batch folding rejects duplicate keys, version gaps, erased receipts, closed native tasks, and duplicate project refs.</summary>
    [Fact]
    public void ApplyBatchEnforcesContentPublicationAndIdentityInvariantsAcrossBatchEvents()
    {
        List<IFolderEvent> duplicateKey =
        [
            .. CreateWorkspaceBootstrapEvents(),
            CreateContentMutation("docs/a.txt", "file-a", "op-1", "same-key", "add", 1, 1, "task-a", "receipt-1"),
            CreateContentMutation("docs/a.txt", "file-a", "op-2", "same-key", "change", 2, 1, "task-a", "receipt-2"),
        ];
        Should.Throw<InvalidOperationException>(() => FolderState.Empty.Apply(duplicateKey, StreamName))
            .Message.ShouldBe("Invalid authoritative workspace content binding.");

        List<IFolderEvent> versionGap =
        [
            .. CreateWorkspaceBootstrapEvents(),
            CreateContentMutation("docs/a.txt", "file-a", "op-1", "cmd-1", "add", 1, 1, "task-a", "receipt-1"),
            CreateContentMutation("docs/a.txt", "file-a", "op-2", "cmd-2", "change", 3, 1, "task-a", "receipt-2"),
        ];
        Should.Throw<InvalidOperationException>(() => FolderState.Empty.Apply(versionGap, StreamName))
            .Message.ShouldBe("Invalid workspace content version.");

        List<IFolderEvent> erasedReceipt =
        [
            .. CreateWorkspaceBootstrapEvents(),
            new WorkspaceContentErasureAuthorized("tenant-a", "tenant-a", "folder-a", "workspace-a",
                ReceiptId("receipt-erased"), 5, "user-a", "corr-1", "task-erase", "erase-1", "fp-erase-1", BaseTime),
            CreateContentMutation("docs/a.txt", "file-a", "op-1", "cmd-1", "add", 1, 1, "task-a", "receipt-erased"),
        ];
        Should.Throw<InvalidOperationException>(() => FolderState.Empty.Apply(erasedReceipt, StreamName))
            .Message.ShouldBe("Invalid authoritative workspace content binding.");

        List<IFolderEvent> duplicateProjectRef =
        [
            .. CreateWorkspaceBootstrapEvents(),
            CreateContentMutation("docs/a.txt", "file-a", "op-1", "cmd-1", "add", 1, 1, "task-a", "receipt-1", projectRef: "proj-dup"),
            CreateContentMutation("docs/b.txt", "file-b", "op-2", "cmd-2", "add", 1, 1, "task-a", "receipt-2", projectRef: "proj-dup"),
        ];
        Should.Throw<InvalidOperationException>(() => FolderState.Empty.Apply(duplicateProjectRef, StreamName))
            .Message.ShouldBe("Projects File reference is already bound.");

        List<IFolderEvent> closedNativeTask =
        [
            .. CreateWorkspaceBootstrapEvents(),
            new WorkspaceLockReleased("tenant-a", "tenant-a", "folder-a", "workspace-a",
                FolderWorkspaceLifecycleEvent.WorkspaceLockReleased, "lock-1", "task-a", "completed", "active",
                BaseTime, BaseTime, BaseTime.AddSeconds(120),
                "user-a", "corr-1", "task-a", "rel-1", "fp-rel-1", BaseTime.AddSeconds(1)),
            new WorkspaceNativeTaskChanged("tenant-a", "tenant-a", "folder-a", "workspace-a",
                "acquire", "native-1", 2, 60, BaseTime.AddSeconds(2), BaseTime.AddSeconds(62), null,
                "user-a", "corr-2", "task-n", "n-acq-1", "fp-n-acq-1", BaseTime.AddSeconds(2)),
            new WorkspaceNativeTaskChanged("tenant-a", "tenant-a", "folder-a", "workspace-a",
                "complete", "native-1", 2, 60, BaseTime.AddSeconds(2), BaseTime.AddSeconds(62), "pub-n",
                "user-a", "corr-2", "task-n", "n-cmp-1", "fp-n-cmp-1", BaseTime.AddSeconds(3)),
            new WorkspaceNativeTaskChanged("tenant-a", "tenant-a", "folder-a", "workspace-a",
                "acquire", "native-2", 3, 60, BaseTime.AddSeconds(4), BaseTime.AddSeconds(64), null,
                "user-a", "corr-3", "task-n", "n-acq-2", "fp-n-acq-2", BaseTime.AddSeconds(4)),
        ];
        Should.Throw<InvalidOperationException>(() => FolderState.Empty.Apply(closedNativeTask, StreamName))
            .Message.ShouldBe("Invalid native lease acquisition.");
    }

    /// <summary>Verifies folding 5,000+ content publications across paths, updates, and removals scales linearly in allocations.</summary>
    [Fact]
    public void ApplyBatchFoldsLargeContentPublicationHistoryInLinearTimeAndMemory()
    {
        const int smallFileCount = 200;
        const int largeFileCount = 1_000;
        const int versionsPerFile = 5;
        const int totalPublications = largeFileCount * versionsPerFile;

        List<IFolderEvent> smallEvents = CreateLargeContentPublicationHistory(smallFileCount, versionsPerFile);
        List<IFolderEvent> largeEvents = CreateLargeContentPublicationHistory(largeFileCount, versionsPerFile);

        // Warm JIT before measuring allocations.
        _ = FolderState.Empty.Apply(smallEvents.Take(15), StreamName);

        long smallBeforeBytes = GC.GetAllocatedBytesForCurrentThread();
        _ = FolderState.Empty.Apply(smallEvents, StreamName);
        long smallAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - smallBeforeBytes;

        long largeBeforeBytes = GC.GetAllocatedBytesForCurrentThread();
        FolderState folded = FolderState.Empty.Apply(largeEvents, StreamName);
        long largeAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - largeBeforeBytes;

        folded.ContentPublications.Count.ShouldBe(totalPublications);
        folded.FileIdentities.Count.ShouldBe(largeFileCount);
        folded.FileIdentities.Values.Count(static item => item.Active).ShouldBe(largeFileCount / 2);
        folded.CommittedContentReferences.Count.ShouldBe(largeFileCount / 2);
        folded.ContentPublications["cmd-0000-v5"].Version.ShouldBe(5);
        folded.ContentPublications["cmd-0000-v5"].ReceiptId.ShouldBeNull();
        folded.ContentPublications["cmd-0001-v5"].Version.ShouldBe(5);
        folded.ContentPublications["cmd-0001-v5"].ReceiptId.ShouldBe(ReceiptId("r-0001-v5"));
        folded.CommittedContentReferences["file-0001"].ShouldBe(ReceiptId("r-0001-v5"));
        folded.CommittedContentReferences.ShouldNotContainKey("file-0000");

        // 5x input scale (1,000 vs 5,000 publications): O(n) scales ~5x whereas O(n²) scales ~25x.
        smallAllocatedBytes.ShouldBeGreaterThan(0);
        double allocationScalingRatio = (double)largeAllocatedBytes / smallAllocatedBytes;
        allocationScalingRatio.ShouldBeLessThan(10.0);
        largeAllocatedBytes.ShouldBeLessThan(64L * 1024 * 1024);
    }

    private static List<IFolderEvent> CreateLargeContentPublicationHistory(int fileCount, int versionsPerFile)
    {
        List<IFolderEvent> events = CreateWorkspaceBootstrapEvents();
        for (int fileIndex = 0; fileIndex < fileCount; fileIndex++)
        {
            string fileId = $"file-{fileIndex:D4}";
            string path = $"docs/dir-{fileIndex / 100:D2}/file-{fileIndex:D4}.txt";
            bool removeAtEnd = fileIndex % 2 == 0;
            for (int version = 1; version <= versionsPerFile; version++)
            {
                string kind = version == 1
                    ? "add"
                    : version == versionsPerFile && removeAtEnd
                        ? "remove"
                        : "change";
                string? receiptSeed = kind == "remove" ? null : $"r-{fileIndex:D4}-v{version}";
                events.Add(CreateContentMutation(
                    path,
                    fileId,
                    $"op-{fileIndex:D4}-v{version}",
                    $"cmd-{fileIndex:D4}-v{version}",
                    kind,
                    version,
                    lockFence: 1,
                    taskId: "task-a",
                    receiptSeed: receiptSeed));
            }
        }

        events.Add(new WorkspaceCommitSucceeded("tenant-a", "tenant-a", "folder-a", "workspace-a",
            FolderWorkspaceLifecycleEvent.CommitSucceeded, "commit-large", "sha-commit-large", "success",
            "author-ref", "main", "standard", "digest-commit-large", "user-a", "corr-1", "task-a",
            "commit-large-key", "fp-commit-large", BaseTime.AddMinutes(5)));
        return events;
    }

    private static void AssertStatesEquivalent(FolderState expected, FolderState actual)
    {
        OperationalStatusIntegrity.Digest(actual with { AccessOverrides = FrozenDictionary<FolderAccessEntryKey, FolderAccessOverride>.Empty })
            .ShouldBe(OperationalStatusIntegrity.Digest(expected with { AccessOverrides = FrozenDictionary<FolderAccessEntryKey, FolderAccessOverride>.Empty }));
        actual.ContentPublications.ShouldBe(expected.ContentPublications, ignoreOrder: true);
        actual.FileIdentities.ShouldBe(expected.FileIdentities, ignoreOrder: true);
        actual.CommittedContentReferences.ShouldBe(expected.CommittedContentReferences, ignoreOrder: true);
        actual.IdempotencyFingerprints.ShouldBe(expected.IdempotencyFingerprints, ignoreOrder: true);
        actual.AccessOverrides.Count.ShouldBe(expected.AccessOverrides.Count);
        foreach ((FolderAccessEntryKey key, FolderAccessOverride expectedOverride) in expected.AccessOverrides)
        {
            actual.AccessOverrides.TryGetValue(key, out FolderAccessOverride? actualOverride).ShouldBeTrue();
            actualOverride.ShouldNotBeNull();
            actualOverride.IsGranted.ShouldBe(expectedOverride.IsGranted);
            actualOverride.AccessSequence.ShouldBe(expectedOverride.AccessSequence);
            actualOverride.OperationIntent.ShouldBe(expectedOverride.OperationIntent);
            actualOverride.IdempotencyKey.ShouldBe(expectedOverride.IdempotencyKey);
            actualOverride.RevocationHistory.ShouldBe(expectedOverride.RevocationHistory);
        }

        actual.ContentErasureGrants.ShouldBe(expected.ContentErasureGrants, ignoreOrder: true);
        actual.TaskClosures.ShouldBe(expected.TaskClosures, ignoreOrder: true);
        actual.NativeReleasedLeaseFences.ShouldBe(expected.NativeReleasedLeaseFences, ignoreOrder: true);
    }

    private static List<IFolderEvent> CreateWorkspaceBootstrapEvents()
        =>
        [
            new FolderCreated("tenant-a", "tenant-a", "folder-a", "Batch Folder", null, null, ["alpha"],
                FolderLifecycleState.Active, FolderRepositoryBindingState.Unbound,
                "user-a", "corr-1", "task-a", "created", "fp-created", BaseTime),
            new RepositoryBindingRequested("tenant-a", "tenant-a", "folder-a", "binding-a", "provider-a", "profile-a",
                "policy-a", "user-a", "corr-1", "task-a", "binding-req", "fp-binding-req", BaseTime),
            new RepositoryBound("tenant-a", "tenant-a", "folder-a", "binding-a", "provider-a",
                "corr-1", "task-a", "binding-done", "fp-binding-done", BaseTime),
            new FolderWorkspaceLifecycleEventRecorded("tenant-a", "tenant-a", "folder-a", "workspace-a",
                FolderWorkspaceLifecycleEvent.WorkspacePrepared, null, "prepare-1", "corr-1", "task-a",
                "prepared", "fp-prepared", BaseTime),
            CreateLockAcquired("task-a", 1, "lock-1", BaseTime),
        ];

    private static WorkspaceLockAcquired CreateLockAcquired(string taskId, long lockFence, string lockId, DateTimeOffset at)
        => new("tenant-a", "tenant-a", "folder-a", "workspace-a", FolderWorkspaceLifecycleEvent.WorkspaceLocked,
            lockId, "exclusive_write", 120, taskId, at, at, at.AddSeconds(120), "lease_until_expiry",
            "user-a", "corr-1", taskId, $"lock-key-{lockFence.ToString(CultureInfo.InvariantCulture)}",
            $"fp-lock-{lockFence.ToString(CultureInfo.InvariantCulture)}", at)
        { LockFence = lockFence };

    private static WorkspaceFileMutationAccepted CreateContentMutation(
        string path,
        string fileId,
        string operationId,
        string commandId,
        string kind,
        long version,
        long lockFence,
        string taskId,
        string? receiptSeed,
        string? projectRef = null)
    {
        PathMetadata metadata = CanonicalPathTestData.Derived(path, "content_allowed");
        string pathDigest = WorkspacePathPolicyValidator.ComputePathMetadataDigest(metadata);
        string targetDigest = WorkspacePathPolicyValidator.ComputeMutationTargetDigest("workspace-a", metadata);
        bool remove = kind == "remove";
        string? receiptId = remove ? null : ReceiptId(receiptSeed!);
        string? hashRef = remove ? null : "hashref_" + Sha256Hex(receiptSeed!);
        long? byteLength = remove ? null : 42;
        string? mediaType = remove ? null : "text/plain";
        WorkspaceContentBinding binding = new(
            "tenant-a",
            "folder-a",
            "workspace-a",
            taskId,
            commandId,
            operationId,
            fileId,
            version,
            ExpectedVersion: version - 1,
            lockFence,
            receiptId,
            hashRef,
            byteLength,
            mediaType,
            PolicyVersion: "1.1.0",
            PolicyDigest: "policy-digest-1",
            kind,
            pathDigest,
            ContentReadable: !remove);

        return new WorkspaceFileMutationAccepted(
            "tenant-a",
            "tenant-a",
            "folder-a",
            "workspace-a",
            FolderWorkspaceLifecycleEvent.FileMutated,
            operationId,
            kind,
            remove ? "RemoveFile" : "PutFileInline",
            "content_allowed",
            pathDigest,
            hashRef,
            byteLength,
            mediaType,
            remove ? null : "inline_decoded",
            byteLength,
            "user-a",
            "corr-1",
            taskId,
            commandId,
            $"fp-{commandId}",
            BaseTime.AddSeconds(version))
        {
            ContentBinding = binding,
            OwnerFileId = fileId,
            ProjectFileReferenceId = projectRef,
            MutationTargetDigest = targetDigest,
        };
    }

    private static WorkspaceFileMutationAccepted CreateMetadataOnlyMutation(
        string path,
        string fileId,
        string operationId,
        string commandId,
        string taskId)
    {
        PathMetadata metadata = CanonicalPathTestData.Derived(path, "content_allowed");
        string pathDigest = WorkspacePathPolicyValidator.ComputePathMetadataDigest(metadata);
        string targetDigest = WorkspacePathPolicyValidator.ComputeMutationTargetDigest("workspace-a", metadata);
        return new WorkspaceFileMutationAccepted(
            "tenant-a",
            "tenant-a",
            "folder-a",
            "workspace-a",
            FolderWorkspaceLifecycleEvent.FileMutated,
            operationId,
            "add",
            "PutFileInline",
            "content_allowed",
            pathDigest,
            "hashref_" + Sha256Hex(commandId),
            12,
            "text/plain",
            "inline_decoded",
            12,
            "user-a",
            "corr-1",
            taskId,
            commandId,
            $"fp-{commandId}",
            BaseTime.AddSeconds(5))
        {
            OwnerFileId = fileId,
            MutationTargetDigest = targetDigest,
        };
    }

    private static string ReceiptId(string seed) => "content_" + Sha256Hex(seed);

    private static string Sha256Hex(string seed) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(seed)));
}
