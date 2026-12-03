using System.Security.Cryptography;
using System.Text.Json;

using Hexalith.EventStore.Client.Events;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Serialization;
using Hexalith.EventStore.DomainService;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Projections.OperationalStatus;
using Hexalith.Folders.Queries.Folders;
using Hexalith.Folders.Routing;
using Hexalith.Folders.Server;
using Hexalith.Folders.Testing.Paths;

using Microsoft.Extensions.DependencyInjection;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.Server.Tests;

public sealed class FolderEventReplayTests
{
    private static readonly DateTimeOffset OccurredAt = new(2026, 10, 11, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void LargeFolderHistoryPreservesFingerprintsAndStateWithoutQuadraticCopies()
    {
        const int policyChanges = 2_500;
        FolderCreated created = Created();
        BranchRefPolicyConfigured policy = new("tenant-a", "tenant-a", "folder-a", "binding-a", "policy-a", "main",
            ["main"], [], "user-a", "correlation-a", "task-a", "Policy-0", "upper-fingerprint", OccurredAt);
        FolderStreamName stream = FolderStreamName.Create("tenant-a", "folder-a");
        FolderState snapshot = FolderStateApply.Apply(FolderStateApply.Apply(FolderState.Empty, created, stream), policy, stream);
        List<EventEnvelope> retained = [Envelope(created), Envelope(typeof(BranchRefPolicyConfigured).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(policy), 2)];
        for (int index = 0; index < policyChanges; index++)
        {
            var changed = policy with { IdempotencyKey = $"policy-{index}", IdempotencyFingerprint = $"fingerprint-{index}" };
            retained.Add(Envelope(typeof(BranchRefPolicyConfigured).FullName!, JsonSerializer.SerializeToUtf8Bytes(changed), retained.Count + 1));
        }

        var replaced = policy with { IdempotencyKey = "policy-0", IdempotencyFingerprint = "later-fingerprint", PolicyRef = "latest-policy" };
        retained.Add(Envelope(typeof(BranchRefPolicyConfigured).FullName!, JsonSerializer.SerializeToUtf8Bytes(replaced), retained.Count + 1));
        var withoutKey = replaced with { IdempotencyKey = " ", IdempotencyFingerprint = "ignored-fingerprint" };
        retained.Add(Envelope(typeof(BranchRefPolicyConfigured).FullName!, JsonSerializer.SerializeToUtf8Bytes(withoutKey), retained.Count + 1));
        ProjectionRequest request = new("tenant-a", "folders", "folder-a", retained.Select(item =>
            new ProjectionEventDto(item.Metadata.EventTypeName, item.Payload, "json", item.Metadata.SequenceNumber,
                OccurredAt, "correlation-a")
            { MetadataVersion = 1 }).ToArray());
        var tail = new DomainServiceCurrentState(snapshot, retained.Skip(2).ToArray(), 2, retained.Count);
        FolderEventReplay replay = new(new([typeof(FolderCreated), typeof(BranchRefPolicyConfigured)], []));

        long allocated = GC.GetAllocatedBytesForCurrentThread();
        FolderState actor = replay.FoldFolder(tail, "tenant-a", "folder-a");
        FolderState projection = FolderEventReplay.FoldFolder(request);
        long foldedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;

        actor.IsCreated.ShouldBeTrue();
        actor.BranchRefPolicy.ShouldNotBeNull().PolicyRef.ShouldBe("latest-policy");
        projection.BranchRefPolicy.ShouldNotBeNull().PolicyRef.ShouldBe(actor.BranchRefPolicy!.PolicyRef);
        actor.IdempotencyFingerprints.Count.ShouldBe(policyChanges + 2);
        actor.IdempotencyFingerprints["policy-0"].ShouldBe("later-fingerprint");
        actor.IdempotencyFingerprints["Policy-0"].ShouldBe("upper-fingerprint");
        actor.IdempotencyFingerprints[$"policy-{policyChanges - 1}"].ShouldBe($"fingerprint-{policyChanges - 1}");
        actor.IdempotencyFingerprints.ShouldNotContainKey(" ");
        projection.IdempotencyFingerprints.ShouldBe(actor.IdempotencyFingerprints, ignoreOrder: true);
        snapshot.IdempotencyFingerprints.Count.ShouldBe(2);
        snapshot.IdempotencyFingerprints.ShouldNotContainKey("policy-0");
        foldedBytes.ShouldBeLessThan(64L * 1024 * 1024);
    }

    [Fact]
    public void LargeContentPublicationHistoryFoldsOnceForActorAndProjectionWithoutQuadraticCopies()
    {
        const int fileCount = 1_000;
        const int versionsPerFile = 5;
        const int totalPublications = fileCount * versionsPerFile;

        FolderCreated created = Created();
        RepositoryBindingRequested bindingRequested = new("tenant-a", "tenant-a", "folder-a", "binding-a", "provider-a",
            "profile-a", "policy-a", "user-a", "correlation-a", "task-a", "binding-req", "fp-binding-req", OccurredAt);
        RepositoryBound bound = new("tenant-a", "tenant-a", "folder-a", "binding-a", "provider-a",
            "correlation-a", "task-a", "binding-done", "fp-binding-done", OccurredAt);
        FolderWorkspaceLifecycleEventRecorded prepared = new("tenant-a", "tenant-a", "folder-a", "workspace-a",
            FolderWorkspaceLifecycleEvent.WorkspacePrepared, null, "prepare-1", "correlation-a", "task-a",
            "prepared", "fp-prepared", OccurredAt);
        WorkspaceLockAcquired locked = new("tenant-a", "tenant-a", "folder-a", "workspace-a",
            FolderWorkspaceLifecycleEvent.WorkspaceLocked, "lock-1", "exclusive_write", 300, "task-a",
            OccurredAt, OccurredAt, OccurredAt.AddSeconds(300), "lease_until_expiry",
            "user-a", "correlation-a", "task-a", "lock-1", "fp-lock-1", OccurredAt)
        { LockFence = 1 };

        IFolderEvent[] bootstrap = [created, bindingRequested, bound, prepared, locked];
        FolderStreamName stream = FolderStreamName.Create("tenant-a", "folder-a");
        FolderState snapshot = FolderState.Empty.Apply(bootstrap, stream);

        List<EventEnvelope> retained = [];
        foreach (IFolderEvent item in bootstrap)
        {
            retained.Add(Envelope(item.GetType().FullName!, JsonSerializer.SerializeToUtf8Bytes(item, item.GetType()), retained.Count + 1));
        }

        for (int fileIndex = 0; fileIndex < fileCount; fileIndex++)
        {
            string fileId = $"file-{fileIndex:D4}";
            string path = $"docs/dir-{fileIndex / 100:D2}/file-{fileIndex:D4}.txt";
            PathMetadata metadata = CanonicalPathTestData.WithDisplayName(path, $"file-{fileIndex:D4}.txt", "content_allowed");
            string pathDigest = WorkspacePathPolicyValidator.ComputePathMetadataDigest(metadata);
            string targetDigest = WorkspacePathPolicyValidator.ComputeMutationTargetDigest("workspace-a", metadata);
            bool removeFinal = fileIndex % 2 == 0;
            for (int version = 1; version <= versionsPerFile; version++)
            {
                string kind = version == 1 ? "add" : version == versionsPerFile && removeFinal ? "remove" : "change";
                bool remove = kind == "remove";
                string commandId = $"pub-{fileIndex:D4}-v{version}";
                string opId = $"op-{fileIndex:D4}-v{version}";
                string? hashSeed = remove ? null : Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(commandId)));
                string? receiptId = remove ? null : "content_" + hashSeed;
                string? hashRef = remove ? null : "hashref_" + hashSeed;
                long? byteLength = remove ? null : 64;
                string? mediaType = remove ? null : "text/plain";
                WorkspaceContentBinding binding = new("tenant-a", "folder-a", "workspace-a", "task-a", commandId, opId,
                    fileId, version, version - 1, 1, receiptId, hashRef, byteLength, mediaType,
                    "1.1.0", "policy-digest", kind, pathDigest, !remove);
                WorkspaceFileMutationAccepted mutation = new("tenant-a", "tenant-a", "folder-a", "workspace-a",
                    FolderWorkspaceLifecycleEvent.FileMutated, opId, kind, remove ? "RemoveFile" : "PutFileInline",
                    "content_allowed", pathDigest, hashRef, byteLength, mediaType, remove ? null : "inline_decoded",
                    byteLength, "user-a", "correlation-a", "task-a", commandId, $"fp-{commandId}", OccurredAt)
                {
                    ContentBinding = binding,
                    OwnerFileId = fileId,
                    MutationTargetDigest = targetDigest,
                };
                retained.Add(Envelope(typeof(WorkspaceFileMutationAccepted).FullName!,
                    JsonSerializer.SerializeToUtf8Bytes(mutation), retained.Count + 1));
            }
        }

        ProjectionRequest request = new("tenant-a", "folders", "folder-a", retained.Select(item =>
            new ProjectionEventDto(item.Metadata.EventTypeName, item.Payload, "json", item.Metadata.SequenceNumber,
                OccurredAt, "correlation-a")
            { MetadataVersion = 1 }).ToArray());
        var tail = new DomainServiceCurrentState(snapshot, retained.Skip(bootstrap.Length).ToArray(), bootstrap.Length, retained.Count);
        FolderEventReplay replay = new(new([
            typeof(FolderCreated),
            typeof(RepositoryBindingRequested),
            typeof(RepositoryBound),
            typeof(FolderWorkspaceLifecycleEventRecorded),
            typeof(WorkspaceLockAcquired),
            typeof(WorkspaceFileMutationAccepted),
        ], []));

        long allocated = GC.GetAllocatedBytesForCurrentThread();
        FolderState actor = replay.FoldFolder(tail, "tenant-a", "folder-a");
        FolderState projection = FolderEventReplay.FoldFolder(request);
        long foldedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;

        actor.ContentPublications.Count.ShouldBe(totalPublications);
        projection.ContentPublications.Count.ShouldBe(totalPublications);
        actor.FileIdentities.Count.ShouldBe(fileCount);
        projection.FileIdentities.Count.ShouldBe(fileCount);
        actor.ContentPublications["pub-0000-v5"].Version.ShouldBe(5);
        actor.ContentPublications["pub-0000-v5"].ReceiptId.ShouldBeNull();
        actor.ContentPublications["pub-0001-v5"].Version.ShouldBe(5);
        actor.ContentPublications["pub-0001-v5"].ReceiptId.ShouldNotBeNull();
        projection.ContentPublications.ShouldBe(actor.ContentPublications, ignoreOrder: true);
        projection.FileIdentities.ShouldBe(actor.FileIdentities, ignoreOrder: true);
        snapshot.ContentPublications.ShouldBeEmpty();
        snapshot.FileIdentities.ShouldBeEmpty();
        // Linear fold + JSON deserialization for 5,000 events twice stays well under 128 MiB;
        // quadratic per-event FrozenDictionary copies would allocate gigabytes.
        foldedBytes.ShouldBeLessThan(128L * 1024 * 1024);
    }

    [Fact]
    public void LargeOrganizationHistoryFoldsOnceForActorAndProjectionWithoutQuadraticCopies()
    {
        const int grants = 10_000;
        List<IOrganizationEvent> history = [new OrganizationAclBaselineInitialized("tenant-a", "tenant-a",
            "corr", "task", "baseline-key", "baseline-fingerprint")];
        for (int index = 0; index < grants; index++)
        {
            history.Add(new OrganizationAclPrincipalGranted("tenant-a", "tenant-a", OrganizationAclPrincipalKind.User,
                "user-" + index, "read_metadata", "corr", "task", "key-" + index, "fingerprint-" + index));
        }
        history.Add(new OrganizationAclPrincipalRevoked("tenant-a", "tenant-a", OrganizationAclPrincipalKind.User,
            "user-0", "read_metadata", "corr", "task", "revoke-key", "revoke-fingerprint"));
        List<EventEnvelope> retained = history.Select((item, index) => Envelope(item.GetType().FullName!,
            JsonSerializer.SerializeToUtf8Bytes(item, item.GetType()), index + 1, aggregateId: "tenant-a")).ToList();
        FolderCommandRejected rejection = FolderCommandRejected.Create(nameof(FolderResultCode.ValidationFailed),
            FoldersServerModule.GrantOrganizationAclPrincipalCommandType, null, null, null, null, "correlation-a", "task", "rejected");
        retained.Insert(5000, Envelope(typeof(FolderCommandRejected).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(rejection), 5001, aggregateId: "tenant-a"));
        retained = retained.Select((item, index) => Envelope(item.Metadata.EventTypeName, item.Payload,
            index + 1, item.Metadata.PayloadVersion, item.Metadata.AggregateId)).ToList();
        ProjectionRequest request = new("tenant-a", "folders", "tenant-a", retained.Select(item =>
            new ProjectionEventDto(item.Metadata.EventTypeName, item.Payload, "json", item.Metadata.SequenceNumber,
                OccurredAt, "correlation-a")
            { MetadataVersion = 1 }).ToArray());
        FolderEventReplay replay = new(new([typeof(OrganizationAclBaselineInitialized),
            typeof(OrganizationAclPrincipalGranted), typeof(OrganizationAclPrincipalRevoked)], []));

        long allocated = GC.GetAllocatedBytesForCurrentThread();
        OrganizationState actor = replay.FoldOrganization(new DomainServiceCurrentState(null, retained, 0, retained.Count),
            "tenant-a", "tenant-a");
        OrganizationState projection = FolderEventReplay.FoldOrganization(request);
        long foldedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        actor.Grants.Count.ShouldBe(grants - 1);
        projection.Grants.ShouldBe(actor.Grants, ignoreOrder: true);
        actor.HasPermission("tenant-a", "tenant-a", OrganizationAclPrincipalKind.User, "user-0", "read_metadata").ShouldBeFalse();
        actor.IdempotencyFingerprints.Count.ShouldBe(history.Count);
        projection.IdempotencyFingerprints.Count.ShouldBe(history.Count);
        // A linear fold stays well below this generous allocation ceiling. Per-event freezing
        // repeatedly copies all earlier keys and allocates gigabytes for the same retained history.
        foldedBytes.ShouldBeLessThan(128L * 1024 * 1024);
    }

    [Fact]
    public void UnstampedVersionOneEventShouldRebuildStateAfterRepositoryRestart()
    {
        FolderCreated created = Created();
        DomainServiceCurrentState persisted = new(null, [Envelope(created)], 0, 1);
        FolderEventReplay replay = Replay();

        ActorFoldedFolderRepository firstProcess = new(replay);
        firstProcess.Begin("tenant-a", "folder-a", persisted);
        firstProcess.Load(FolderStreamName.Create("tenant-a", "folder-a")).DisplayName.ShouldBe("Folder A");

        ActorFoldedFolderRepository restartedProcess = new(replay);
        restartedProcess.Begin("tenant-a", "folder-a",
            JsonSerializer.SerializeToElement(persisted, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        FolderState recovered = restartedProcess.Load(FolderStreamName.Create("tenant-a", "folder-a"));
        recovered.IsCreated.ShouldBeTrue();
        recovered.IdempotencyFingerprints[created.IdempotencyKey].ShouldBe(created.IdempotencyFingerprint);
    }

    [Fact]
    public void JsonFolderSnapshotShouldRebuildStateAndRejectForeignIdentity()
    {
        FolderState snapshot = FolderState.Empty.Apply([Created()],
            FolderStreamName.Create("tenant-a", "folder-a"));
        DomainServiceCurrentState persisted = new(
            JsonSerializer.SerializeToElement(snapshot), [], 1, 1);
        FolderEventReplay replay = Replay();

        FolderState recovered = replay.FoldFolder(
            JsonSerializer.SerializeToElement(persisted, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            "tenant-a", "folder-a");
        recovered.DisplayName.ShouldBe("Folder A");
        recovered.IdempotencyFingerprints["idempotency-a"].ShouldBe("fingerprint-a");

        Should.Throw<InvalidOperationException>(() => replay.FoldFolder(
            persisted, "tenant-b", "folder-a"));
        Should.Throw<InvalidOperationException>(() => replay.FoldFolder(
            persisted, "tenant-a", "folder-b"));
        Should.Throw<InvalidOperationException>(() => replay.FoldFolder(
            new DomainServiceCurrentState(JsonSerializer.SerializeToElement(new { isCreated = true }), [], 1, 1),
            "tenant-a", "folder-a"));
    }

    [Fact]
    public void LegacyWorkspaceSnapshotCannotBypassSourceFoldedTaskClosureAuthority()
    {
        DateTimeOffset sourceTime = Hexalith.Folders.Tests.OperationalStatus.OperationalStatusTestData.Now;
        IFolderEvent[] history = [.. Hexalith.Folders.Tests.OperationalStatus.OperationalStatusTestData.CleanReleasedPrefix(sourceTime)];
        FolderState snapshot = FolderState.Empty.Apply(history, FolderStreamName.Create("tenant-a", "folder-a"));
        snapshot.TaskClosures.Values.ShouldHaveSingleItem().TerminalState.ShouldBe("ready");
        System.Text.Json.Nodes.JsonObject legacy = JsonSerializer.SerializeToNode(snapshot)!.AsObject();
        legacy.Remove(nameof(FolderState.TaskClosures));
        legacy.Remove("taskClosures");
        DomainServiceCurrentState persisted = new(JsonSerializer.SerializeToElement(legacy), [], 1, 1);
        Should.Throw<InvalidOperationException>(() => Replay().FoldFolder(persisted, "tenant-a", "folder-a"));
        DomainServiceCurrentState current = new(JsonSerializer.SerializeToElement(snapshot), [], history.Length, history.Length);
        FolderState recovered = Replay().FoldFolder(current, "tenant-a", "folder-a");
        recovered.WorkspaceId.ShouldBe("workspace-a");
        recovered.IsTaskClosed("workspace-a", "task-a").ShouldBeTrue();
        recovered.TaskClosures.Values.ShouldHaveSingleItem().ShouldBe(snapshot.TaskClosures.Values.Single());
    }

    [Fact]
    public void ProductionDecisionShouldNotWriteOutsideActor()
    {
        FolderEventReplay replay = Replay();
        ActorFoldedFolderRepository decision = new(replay);
        decision.Begin("tenant-a", "folder-a", null);
        FolderCreated created = Created();

        decision.AppendIfFingerprintAbsent(FolderStreamName.Create("tenant-a", "folder-a"),
            created.IdempotencyKey, created.IdempotencyFingerprint, [created])
            .ShouldBe(FolderAppendOutcome.Appended);

        ActorFoldedFolderRepository nextProcess = new(replay);
        nextProcess.Begin("tenant-a", "folder-a", null);
        nextProcess.Load(FolderStreamName.Create("tenant-a", "folder-a")).IsCreated.ShouldBeFalse();
    }

    [Fact]
    public void SameKeyShouldReplayEquivalentIntentAndConflictWithDifferentIntent()
    {
        FolderCreated created = Created();
        ActorFoldedFolderRepository repository = new(Replay());
        repository.Begin("tenant-a", "folder-a",
            new DomainServiceCurrentState(null, [Envelope(created)], 0, 1));
        FolderStreamName stream = FolderStreamName.Create("tenant-a", "folder-a");

        repository.AppendIfFingerprintAbsent(stream, created.IdempotencyKey,
            created.IdempotencyFingerprint, [created]).ShouldBe(FolderAppendOutcome.FingerprintMatched);
        repository.AppendIfFingerprintAbsent(stream, created.IdempotencyKey,
            "different-fingerprint", [created]).ShouldBe(FolderAppendOutcome.FingerprintConflict);
        repository.Load(stream).DisplayName.ShouldBe("Folder A");
    }

    [Fact]
    public void ProjectionShouldReadUnstampedVersionOneBytesAndRejectUnknownOrUnsupportedEvents()
    {
        using ServiceProvider services = new ServiceCollection()
            .AddSingleton(ReplayRegistry())
            .AddSingleton<IDomainProjectionHandler, FolderDomainProjectionHandler>()
            .BuildServiceProvider();

        FolderCreated created = Created();
        ProjectionEventDto stored = new(typeof(FolderCreated).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(created), "json", 1, OccurredAt,
            "correlation-a")
        { MetadataVersion = 1 };
        ProjectionRequest request = new("tenant-a", "folders", "folder-a", [stored]);

        ProjectionResponse? result = DomainProjectionDispatcher.Project(
            services, request, TestContext.Current.CancellationToken);
        result.ShouldNotBeNull();
        result.State.GetProperty("isCreated").GetBoolean().ShouldBeTrue();
        result.State.GetProperty("displayName").GetString().ShouldBe("Folder A");
        result.State.TryGetProperty("empty", out _).ShouldBeFalse();
        result.State.TryGetProperty("provisioningReceipt", out _).ShouldBeFalse();
        result.State.TryGetProperty("inheritOrganizationPermissions", out _).ShouldBeFalse();

        var restricted = created with
        {
            ProvisioningReceipt = new("provision-receipt", "tenant-a", "folder-a", "user-a", "task-a",
                "task-a/step/1", "test.provision@1", new string('a', 64), 3),
            InheritOrganizationPermissions = false,
        };
        ProjectionResponse? protectedResult = DomainProjectionDispatcher.Project(services, request with
        {
            Events = [stored with { Payload = JsonSerializer.SerializeToUtf8Bytes(restricted) }],
        }, TestContext.Current.CancellationToken);
        protectedResult.ShouldNotBeNull();
        protectedResult.State.GetRawText().ShouldBe(result.State.GetRawText());

        Should.Throw<InvalidOperationException>(() => DomainProjectionDispatcher.Project(
            services, request with { Events = [stored with { EventTypeName = "Hexalith.Folders.Aggregates.Folder.UnknownEvent" }] },
            TestContext.Current.CancellationToken));
        Should.Throw<EventPayloadEvolutionException>(() => DomainProjectionDispatcher.Project(
            services, request with { Events = [stored with { StoredPayloadVersion = 2 }] },
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public void RejectionOnlyProviderBindingProjectionShouldRemainOrganizationScoped()
    {
        using ServiceProvider services = new ServiceCollection()
            .AddSingleton(ReplayRegistry())
            .AddSingleton<IDomainProjectionHandler, FolderDomainProjectionHandler>()
            .BuildServiceProvider();
        FolderCommandRejected rejection = FolderCommandRejected.Create(
            FolderResultCode.ValidationFailed.ToString(),
            FoldersServerModule.ConfigureProviderBindingCommandType,
            "tenant-a", "tenant-a", null, "user-a", "correlation-a", "task-a", "idempotency-a");
        ProjectionEventDto item = new(typeof(FolderCommandRejected).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(rejection), "json", 1, OccurredAt,
            "correlation-a")
        { MetadataVersion = 1 };
        ProjectionRequest request = new("tenant-a", "folders", ProviderBindingActorId.Create("binding-a"), [item]);

        ProjectionResponse? projected = DomainProjectionDispatcher.Project(
            services, request, TestContext.Current.CancellationToken);
        projected.ShouldNotBeNull();
        projected.ProjectionType.ShouldBe("organization-provider-binding");

        FolderCommandRejected unknown = FolderCommandRejected.Create(
            FolderResultCode.UnsupportedCommandType.ToString(), "unknown_command_type",
            "tenant-a", "org-a", null, "user-a", "correlation-a", "task-a", "idempotency-a");
        Should.Throw<InvalidOperationException>(() => DomainProjectionDispatcher.Project(
            services, request with { Events = [item with { Payload = JsonSerializer.SerializeToUtf8Bytes(unknown) }] },
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public void OrganizationAclFirstEventMustMatchItsActorIdentity()
    {
        OrganizationAclBaselineInitialized foreign = new("tenant-a", "org-b", "correlation-a",
            "task-a", "idempotency-a", "fingerprint-a");
        FolderEventReplay replay = new(new EventPayloadEvolutionRegistry(
            [typeof(OrganizationAclBaselineInitialized)], []));
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(foreign);
        Should.Throw<InvalidOperationException>(() => replay.FoldOrganization(
            new DomainServiceCurrentState(null,
                [Envelope(typeof(OrganizationAclBaselineInitialized).FullName!, bytes, 1, null, "org-a")],
                0, 1), "tenant-a", "org-a"));
        Should.Throw<InvalidOperationException>(() => FolderEventReplay.FoldOrganization(
            new ProjectionRequest("tenant-a", "folders", "org-a",
                [new ProjectionEventDto(typeof(OrganizationAclBaselineInitialized).FullName!, bytes,
                    "json", 1, OccurredAt, "correlation-a") { MetadataVersion = 1 }])));
    }

    [Fact]
    public void ForeignTenantEventShouldFailBeforeStateIsReturned()
    {
        FolderCreated foreign = Created() with { ManagedTenantId = "tenant-b" };
        ActorFoldedFolderRepository repository = new(Replay());
        Should.Throw<InvalidOperationException>(() => repository.Begin("tenant-a", "folder-a",
            new DomainServiceCurrentState(null, [Envelope(foreign)], 0, 1)));
    }

    [Fact]
    public void IncompleteOrUnknownActorStreamShouldFailClosed()
    {
        FolderCreated created = Created();
        EventEnvelope stored = Envelope(created);
        FolderEventReplay replay = Replay();

        Should.Throw<InvalidOperationException>(() => replay.FoldFolder(
            new DomainServiceCurrentState(null, [stored], 0, 2), "tenant-a", "folder-a"));
        Should.Throw<InvalidOperationException>(() => replay.FoldFolder(
            new DomainServiceCurrentState(null,
                [Envelope("Hexalith.Folders.Aggregates.Folder.UnknownEvent", stored.Payload, 1)], 0, 1),
            "tenant-a", "folder-a"));
        Should.Throw<EventPayloadEvolutionException>(() => replay.FoldFolder(
            new DomainServiceCurrentState(null,
                [Envelope(typeof(FolderCreated).FullName!, stored.Payload, 1, 1025)], 0, 1),
            "tenant-a", "folder-a"));
        Should.Throw<InvalidOperationException>(() => replay.FoldFolder(
            new DomainServiceCurrentState(null, null!, 0, 0), "tenant-a", "folder-a"));
    }

    [Fact]
    public void FrozenStorageNamesShouldMatchEveryFolderEventType()
    {
        string[] frozen = File.ReadAllLines(Fixture("frozen-event-names-v1.txt"));
        string[] current = typeof(IFolderEvent).Assembly.GetTypes()
            .Where(static type => type.IsClass && !type.IsAbstract
                && (typeof(IFolderEvent).IsAssignableFrom(type)
                    || typeof(IOrganizationEvent).IsAssignableFrom(type)))
            .Concat([typeof(FolderCommandRejected), typeof(DuplicateWorkspaceLockRejected),
                typeof(WorkspaceTransitionInvalidRejected)])
            .Select(static type => type.FullName!)
            .Order(StringComparer.Ordinal)
            .ToArray();

        frozen.Append(typeof(WorkspaceContentErasureAuthorized).FullName!)
            .Append(typeof(WorkspaceNativeTaskChanged).FullName!)
            .Append(typeof(RepositoryBindingReplayed).FullName!)
            .Order(StringComparer.Ordinal)
            .ShouldBe(current);
    }

    [Fact]
    public void RetainedWrongOrganizationBytesShouldFailClosedWithoutRewrite()
    {
        byte[] bytes = File.ReadAllBytes(Fixture("folder-created-unstamped-v1.json"));
        byte[] originalDigest = SHA256.HashData(bytes);
        EventEnvelope stored = Envelope(typeof(FolderCreated).FullName!, bytes, 1, null);
        Should.Throw<InvalidOperationException>(() => Replay().FoldFolder(
            new DomainServiceCurrentState(null, [stored], 0, 1), "tenant-a", "folder-a"));
        SHA256.HashData(bytes).ShouldBe(originalDigest);
        File.ReadAllBytes(Fixture("folder-created-unstamped-v1.json")).ShouldBe(bytes);
    }

    [Fact]
    public void PersistedRejectionShouldBeSkippedButInvalidStampShouldFailClosed()
    {
        FolderCommandRejected rejection = FolderCommandRejected.Create(
            FolderResultCode.FolderAclDenied.ToString(), FoldersServerModule.CreateFolderCommandType, "tenant-a", "tenant-a",
            "folder-a", "user-a", "correlation-a", "task-a", "idempotency-b");
        EventEnvelope first = Envelope(Created());
        byte[] rejectionPayload = JsonSerializer.SerializeToUtf8Bytes(rejection);
        EventEnvelope second = Envelope(typeof(FolderCommandRejected).FullName!, rejectionPayload, 2);
        DomainServiceCurrentState retained = new(null, [first, second], 0, 2);

        Replay().FoldFolder(retained, "tenant-a", "folder-a").IsCreated.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => Replay().FoldFolder(
            retained with { Events = [first, Envelope(typeof(FolderCommandRejected).FullName!, rejectionPayload, 2, 2)] },
            "tenant-a", "folder-a"));
    }

    [Fact]
    public void OrganizationBindingShouldRebuildFromActorEventAfterRestart()
    {
        ProviderBindingConfigured configured = new("tenant-a", "tenant-a", "binding-a", "forgejo",
            "credential-reference-a", OrganizationProviderBindingPolicy.Empty,
            OrganizationProviderBindingPolicy.Empty, "correlation-a", "task-a",
            "idempotency-a", "fingerprint-a", "configured", OccurredAt);
        EventPayloadEvolutionRegistry registry = new([typeof(ProviderBindingConfigured)], []);
        FolderEventReplay replay = new(registry);
        DomainServiceCurrentState persisted = new(null,
            [Envelope(typeof(ProviderBindingConfigured).FullName!, JsonSerializer.SerializeToUtf8Bytes(configured),
                1, null, ProviderBindingActorId.Create("binding-a"))], 0, 1);

        ActorFoldedOrganizationProviderBindingRepository restarted = new(replay);
        restarted.Begin("tenant-a", ProviderBindingActorId.Create("binding-a"), persisted);
        OrganizationState state = restarted.Load(OrganizationStreamName.Create("tenant-a", "binding-a"));
        state.ProviderBindings["binding-a"].CredentialReferenceId.ShouldBe("credential-reference-a");
        state.IdempotencyFingerprints["idempotency-a"].ShouldBe("fingerprint-a");
    }

    [Fact]
    public void JsonOrganizationSnapshotShouldRebuildBindingAndRejectForeignIdentity()
    {
        ProviderBindingConfigured configured = new("tenant-a", "tenant-a", "binding-a", "forgejo",
            "credential-reference-a", OrganizationProviderBindingPolicy.Empty,
            OrganizationProviderBindingPolicy.Empty, "correlation-a", "task-a",
            "idempotency-a", "fingerprint-a", "configured", OccurredAt);
        OrganizationState snapshot = OrganizationState.Empty.Apply([configured]);
        DomainServiceCurrentState persisted = new(
            JsonSerializer.SerializeToElement(snapshot), [], 1, 1);
        FolderEventReplay replay = new(new EventPayloadEvolutionRegistry([typeof(ProviderBindingConfigured)], []));

        OrganizationState recovered = replay.FoldOrganization(
            JsonSerializer.SerializeToElement(persisted, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            "tenant-a", ProviderBindingActorId.Create("binding-a"));
        recovered.ProviderBindings["binding-a"].CredentialReferenceId.ShouldBe("credential-reference-a");
        recovered.IdempotencyFingerprints["idempotency-a"].ShouldBe("fingerprint-a");

        Should.Throw<InvalidOperationException>(() => replay.FoldOrganization(
            persisted, "tenant-b", ProviderBindingActorId.Create("binding-a")));
        Should.Throw<InvalidOperationException>(() => replay.FoldOrganization(
            persisted, "tenant-a", ProviderBindingActorId.Create("binding-b")));
        Should.Throw<InvalidOperationException>(() => replay.FoldOrganization(
            new DomainServiceCurrentState(JsonSerializer.SerializeToElement(new { isInitialized = true }), [], 1, 1),
            "tenant-a", ProviderBindingActorId.Create("binding-a")));
    }

    [Fact]
    public void OrganizationBindingShouldRejectAnotherOrganizationInTheSameActorStream()
    {
        ProviderBindingConfigured first = new("tenant-a", "tenant-a", "binding-a", "forgejo",
            "credential-reference-a", OrganizationProviderBindingPolicy.Empty,
            OrganizationProviderBindingPolicy.Empty, "correlation-a", "task-a",
            "idempotency-a", "fingerprint-a", "configured", OccurredAt);
        ProviderBindingConfigured second = first with
        {
            OrganizationId = "org-b",
            IdempotencyKey = "idempotency-b",
        };
        FolderEventReplay replay = new(new EventPayloadEvolutionRegistry([typeof(ProviderBindingConfigured)], []));
        EventEnvelope firstEnvelope = Envelope(typeof(ProviderBindingConfigured).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(first), 1, null, ProviderBindingActorId.Create("binding-a"));
        EventEnvelope secondEnvelope = Envelope(typeof(ProviderBindingConfigured).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(second), 2, null, ProviderBindingActorId.Create("binding-a"));

        Should.Throw<InvalidOperationException>(() => replay.FoldOrganization(
            new DomainServiceCurrentState(null, [firstEnvelope, secondEnvelope], 0, 2),
            "tenant-a", ProviderBindingActorId.Create("binding-a")));

        ActorFoldedOrganizationProviderBindingRepository repository = new(replay);
        repository.Begin("tenant-a", ProviderBindingActorId.Create("binding-a"),
            new DomainServiceCurrentState(null, [firstEnvelope], 0, 1));
        Should.Throw<InvalidOperationException>(() => repository.Load(
            OrganizationStreamName.Create("tenant-a", "org-b")));
    }

    [Fact]
    public void ProviderBindingActorShouldRejectCollidingRetainedFolderStream()
    {
        DomainServiceCurrentState folderHistory = new(null, [Envelope(Created())], 0, 1);
        Should.Throw<InvalidOperationException>(() => Replay().FoldOrganization(
            folderHistory, "tenant-a", "folder-a"));

        FolderCommandRejected folderRejection = FolderCommandRejected.Create(
            FolderResultCode.ValidationFailed.ToString(), FoldersServerModule.CreateFolderCommandType,
            "tenant-a", "org-a", "folder-a", "user-a", "correlation-a", "task-a", "idempotency-b");
        DomainServiceCurrentState rejectionOnly = new(null,
            [Envelope(typeof(FolderCommandRejected).FullName!,
                JsonSerializer.SerializeToUtf8Bytes(folderRejection), 1)], 0, 1);
        Should.Throw<InvalidOperationException>(() => Replay().FoldOrganization(
            rejectionOnly, "tenant-a", "folder-a"));
    }

    [Fact]
    public void SamePublicFolderAndBindingReferenceUseIndependentActorStreams()
    {
        FolderCreated folder = Created();
        ProviderBindingConfigured binding = new("tenant-a", "tenant-a", "folder-a", "github",
            "credential-a", OrganizationProviderBindingPolicy.Empty,
            OrganizationProviderBindingPolicy.Empty, "correlation-a", "task-a", "idempotency-b",
            "fingerprint-b", "configured", OccurredAt);
        FolderEventReplay replay = new(new EventPayloadEvolutionRegistry(
            [typeof(FolderCreated), typeof(ProviderBindingConfigured)], []));

        FolderState folderState = replay.FoldFolder(new DomainServiceCurrentState(null,
            [Envelope(folder)], 0, 1), "tenant-a", "folder-a");
        OrganizationState bindingState = replay.FoldOrganization(new DomainServiceCurrentState(null,
            [Envelope(typeof(ProviderBindingConfigured).FullName!, JsonSerializer.SerializeToUtf8Bytes(binding),
                1, aggregateId: ProviderBindingActorId.Create("folder-a"))], 0, 1),
            "tenant-a", ProviderBindingActorId.Create("folder-a"));

        folderState.IsCreated.ShouldBeTrue();
        bindingState.ProviderBindings["folder-a"].ProviderBindingRef.ShouldBe("folder-a");
        ProviderBindingActorId.Create("folder-a").ShouldNotBe("folder-a");
    }

    [Fact]
    public void RetainedFolderReplayRejectsSecondCreateWrongOrganizationAndInvalidWorkspaceTransition()
    {
        FolderCreated created = Created();
        FolderEventReplay replay = new(new EventPayloadEvolutionRegistry(
            [typeof(FolderCreated), typeof(FolderWorkspaceLifecycleEventRecorded)], []));
        EventEnvelope first = Envelope(created);
        EventEnvelope duplicate = Envelope(typeof(FolderCreated).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(created with { DisplayName = "Other" }), 2);
        Should.Throw<InvalidOperationException>(() => replay.FoldFolder(
            new DomainServiceCurrentState(null, [first, duplicate], 0, 2), "tenant-a", "folder-a"));

        EventEnvelope foreignOrganization = Envelope(created with { OrganizationId = "other-organization" });
        Should.Throw<InvalidOperationException>(() => replay.FoldFolder(
            new DomainServiceCurrentState(null, [foreignOrganization], 0, 1), "tenant-a", "folder-a"));

        FolderWorkspaceLifecycleEventRecorded invalid = new("tenant-a", "tenant-a", "folder-a",
            "workspace-a", FolderWorkspaceLifecycleEvent.WorkspacePrepared, null, "operation-a",
            "correlation-a", "task-a", "idempotency-b", "fingerprint-b", OccurredAt);
        EventEnvelope second = Envelope(typeof(FolderWorkspaceLifecycleEventRecorded).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(invalid), 2);
        Should.Throw<InvalidOperationException>(() => replay.FoldFolder(
            new DomainServiceCurrentState(null, [first, second], 0, 2), "tenant-a", "folder-a"));
    }

    [Fact]
    public void RepeatedOrganizationBaselineFailsClosedForActorAndProjectReplay()
    {
        OrganizationAclBaselineInitialized baseline = new("tenant-a", "tenant-a", "correlation-a",
            "task-a", "baseline-key", "baseline-fingerprint");
        EventPayloadEvolutionRegistry registry = new([typeof(OrganizationAclBaselineInitialized)], []);
        EventEnvelope[] history = [Envelope(typeof(OrganizationAclBaselineInitialized).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(baseline), 1, aggregateId: "tenant-a"),
            Envelope(typeof(OrganizationAclBaselineInitialized).FullName!,
                JsonSerializer.SerializeToUtf8Bytes(baseline with { IdempotencyKey = "other-key" }), 2,
                aggregateId: "tenant-a")];

        Should.Throw<InvalidOperationException>(() => new FolderEventReplay(registry).FoldOrganization(
            new DomainServiceCurrentState(null, history, 0, 2), "tenant-a", "tenant-a"))
            .Message.ShouldBe("Organization baseline is already initialized.");
        ProjectionRequest request = new("tenant-a", "folders", "tenant-a", history.Select(item =>
            new ProjectionEventDto(item.Metadata.EventTypeName, item.Payload, "json", item.Metadata.SequenceNumber,
                OccurredAt, "correlation-a")).ToArray());
        Should.Throw<InvalidOperationException>(() => FolderEventReplay.FoldOrganization(request))
            .Message.ShouldBe("Organization baseline is already initialized.");
    }

    [Fact]
    public void RetainedOrganizationGrantBeforeBaselineFailsClosed()
    {
        OrganizationAclPrincipalGranted granted = new("tenant-a", "tenant-a",
            OrganizationAclPrincipalKind.User, "user-a", "create_folder", "correlation-a",
            "task-a", "idempotency-a", "fingerprint-a");
        FolderEventReplay replay = new(new EventPayloadEvolutionRegistry(
            [typeof(OrganizationAclPrincipalGranted)], []));
        EventEnvelope first = Envelope(typeof(OrganizationAclPrincipalGranted).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(granted), 1, aggregateId: "tenant-a");
        Should.Throw<InvalidOperationException>(() => replay.FoldOrganization(
            new DomainServiceCurrentState(null, [first], 0, 1), "tenant-a", "tenant-a"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UninitializedOrganizationSnapshotWithGrantsFailsBeforeBaselineReplay(bool jsonSnapshot)
    {
        OrganizationAclEntryKey grant = new("tenant-a", "tenant-a", OrganizationAclPrincipalKind.User,
            "user-a", "create_folder");
        OrganizationState snapshot = OrganizationState.Empty with { Grants = new HashSet<OrganizationAclEntryKey> { grant } };
        OrganizationAclBaselineInitialized initialized = new("tenant-a", "tenant-a", "correlation-a",
            "task-a", "idempotency-a", "fingerprint-a");
        EventEnvelope envelope = Envelope(typeof(OrganizationAclBaselineInitialized).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(initialized), 2, aggregateId: "tenant-a");
        object storedSnapshot = jsonSnapshot ? JsonSerializer.SerializeToElement(snapshot) : snapshot;
        FolderEventReplay replay = new(new EventPayloadEvolutionRegistry([typeof(OrganizationAclBaselineInitialized)], []));

        Should.Throw<InvalidOperationException>(() => replay.FoldOrganization(
            new DomainServiceCurrentState(storedSnapshot, [envelope], 1, 2), "tenant-a", "tenant-a"))
            .Message.ShouldBe("Uninitialized organization snapshot contains grants.");
        snapshot.IsInitialized.ShouldBeFalse();
        snapshot.Grants.ShouldHaveSingleItem().ShouldBe(grant);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SuppliedSnapshotsRequirePositiveAnchorsAndNullSnapshotsPreserveEmptyStreams(bool jsonSnapshot)
    {
        FolderState folder = FolderState.Empty.Apply([Created()], FolderStreamName.Create("tenant-a", "folder-a"));
        OrganizationState organization = OrganizationState.Empty.Apply([
            new OrganizationAclBaselineInitialized("tenant-a", "tenant-a", "corr", "task", "key", "fingerprint")]);
        object storedFolder = jsonSnapshot ? JsonSerializer.SerializeToElement(folder) : folder;
        object storedOrganization = jsonSnapshot ? JsonSerializer.SerializeToElement(organization) : organization;
        FolderEventReplay replay = Replay();

        Should.Throw<InvalidOperationException>(() => replay.FoldFolder(
            new DomainServiceCurrentState(storedFolder, [], 0, 0), "tenant-a", "folder-a"))
            .Message.ShouldBe("Missing or invalid actor snapshot anchor.");
        Should.Throw<InvalidOperationException>(() => replay.FoldOrganization(
            new DomainServiceCurrentState(storedOrganization, [], 0, 0), "tenant-a", "tenant-a"))
            .Message.ShouldBe("Missing or invalid actor snapshot anchor.");
        replay.FoldFolder(new DomainServiceCurrentState(storedFolder, [], 1, 1), "tenant-a", "folder-a")
            .IsCreated.ShouldBeTrue();
        replay.FoldOrganization(new DomainServiceCurrentState(storedOrganization, [], 1, 1), "tenant-a", "tenant-a")
            .IsInitialized.ShouldBeTrue();
        replay.FoldFolder(new DomainServiceCurrentState(null, [], 0, 0), "tenant-a", "folder-a")
            .IsCreated.ShouldBeFalse();
        replay.FoldOrganization(new DomainServiceCurrentState(null, [], 0, 0), "tenant-a", "tenant-a")
            .IsInitialized.ShouldBeFalse();
    }

    [Fact]
    public void UnknownRawSuffixAndMissingSnapshotAnchorsFailClosed()
    {
        byte[] bytes = File.ReadAllBytes(Fixture("folder-created-valid-unstamped-v1.json"));
        foreach (string name in new[] { "Unregistered.Namespace.FolderCreated", "FolderCreated" })
        {
            Should.Throw<InvalidOperationException>(() => Replay().FoldFolder(
                new DomainServiceCurrentState(null, [Envelope(name, bytes, 1, null)], 0, 1),
                "tenant-a", "folder-a"));
        }

        DomainServiceCurrentState missing = new(null, [], 1, 1);
        Should.Throw<InvalidOperationException>(() => Replay().FoldFolder(missing, "tenant-a", "folder-a"));
        Should.Throw<InvalidOperationException>(() => Replay().FoldOrganization(missing, "tenant-a", "tenant-a"));
        Replay().FoldFolder(new DomainServiceCurrentState(null, [], 0, 0), "tenant-a", "folder-a")
            .IsCreated.ShouldBeFalse();
    }

    [Fact]
    public void ImmutableVersionOneBytesAndAllServerRejectionsRebuildActorAndProjectState()
    {
        byte[] created = File.ReadAllBytes(Fixture("folder-created-valid-unstamped-v1.json"));
        string[] names = [typeof(FolderCommandRejected).FullName!,
            typeof(DuplicateWorkspaceLockRejected).FullName!, typeof(WorkspaceTransitionInvalidRejected).FullName!];
        string[] files = ["folder-command-rejected-unstamped-v1.json",
            "duplicate-workspace-lock-rejected-unstamped-v1.json", "workspace-transition-invalid-rejected-unstamped-v1.json"];
        List<EventEnvelope> events = [Envelope(typeof(FolderCreated).FullName!, created, 1, null)];
        List<ProjectionEventDto> projection = [new(typeof(FolderCreated).FullName!, created,
            "json", 1, OccurredAt, "correlation-a") { MetadataVersion = 1 }];
        for (int i = 0; i < files.Length; i++)
        {
            byte[] bytes = File.ReadAllBytes(Fixture(files[i]));
            events.Add(Envelope(names[i], bytes, i + 2, null));
            projection.Add(new(names[i], bytes, "json", i + 2, OccurredAt, "correlation-a") { MetadataVersion = 1 });
        }

        Replay().FoldFolder(new DomainServiceCurrentState(null, events, 0, 4), "tenant-a", "folder-a")
            .DisplayName.ShouldBe("Folder A");
        using ServiceProvider services = new ServiceCollection().AddSingleton(ReplayRegistry())
            .AddSingleton<IDomainProjectionHandler, FolderDomainProjectionHandler>().BuildServiceProvider();
        DomainProjectionDispatcher.Project(services, new ProjectionRequest("tenant-a", "folders", "folder-a", [.. projection]),
            TestContext.Current.CancellationToken)!.State.GetProperty("isCreated").GetBoolean().ShouldBeTrue();
        foreach (string line in File.ReadAllLines(Fixture("retained-fixtures-sha256.txt")))
        {
            string[] entry = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Fixture(entry[1])))).ShouldBe(entry[0]);
        }
    }

    [Theory]
    [InlineData(typeof(FolderCommandRejected), "folder-command-rejected-unstamped-v1.json")]
    [InlineData(typeof(DuplicateWorkspaceLockRejected), "duplicate-workspace-lock-rejected-unstamped-v1.json")]
    [InlineData(typeof(WorkspaceTransitionInvalidRejected), "workspace-transition-invalid-rejected-unstamped-v1.json")]
    public void RetainedRejectionScopeMustMatchActorAndProjectionSource(Type rejectionType, string fixture)
    {
        ArgumentNullException.ThrowIfNull(rejectionType);
        string eventName = rejectionType.FullName!;
        byte[] bytes = File.ReadAllBytes(Fixture(fixture));
        EventEnvelope envelope = Envelope(eventName, bytes, 1, null);
        ProjectionEventDto item = new(eventName, bytes, "json", 1, OccurredAt, "different-correlation");
        ProjectionRequest request = new("tenant-a", "folders", "folder-a", [item]);
        DomainServiceCurrentState current = new(null,
            [new EventEnvelope(envelope.Metadata with { CorrelationId = item.CorrelationId }, bytes, null)], 0, 1);

        Should.Throw<InvalidOperationException>(() => Replay().FoldFolder(current, "tenant-a", "folder-a"))
            .Message.ShouldBe("Folders rejection scope differs from its source.");
        Should.Throw<InvalidOperationException>(() => FolderEventReplay.FoldFolder(request))
            .Message.ShouldBe("Folders rejection scope differs from its source.");
        Should.Throw<InvalidOperationException>(() => FolderEventReplay.IsOrganizationProjectionEvent(item, "tenant-a", "folder-a"))
            .Message.ShouldBe("Folders rejection scope differs from its source.");
    }

    [Theory]
    [InlineData("CorrelationId", "correlationId")]
    [InlineData("correlationId", "correlationId")]
    public void RejectionWithDuplicateScopeHintsIsUnreadable(string firstHint, string secondHint)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes($$"""
            {"code":"LockConflict","commandType":"Hexalith.Folders.Commands.LockWorkspace","{{firstHint}}":"foreign","{{secondHint}}":"correlation-a"}
            """);
        ProjectionEventDto item = new(typeof(DuplicateWorkspaceLockRejected).FullName!,
            bytes, "json", 1, OccurredAt, "correlation-a");
        ProjectionRequest request = new("tenant-a", "folders", "folder-a", [item]);

        Exception? failure = Record.Exception(() => FolderEventReplay.FoldFolder(request));
        (failure is InvalidOperationException or JsonException).ShouldBeTrue();
    }

    [Theory]
    [InlineData("folder-a", false)]
    [InlineData("tenant-a", true)]
    public void RejectionForUnmappedCommandReplaysWithoutChangingState(string aggregateId, bool organization)
    {
        FolderCommandRejected rejection = FolderCommandRejected.Create(nameof(FolderResultCode.UnsupportedCommandType),
            "retained_unknown_command", null, null, null, null, "correlation-a", null, null);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(rejection);
        string eventName = typeof(FolderCommandRejected).FullName!;
        DomainServiceCurrentState current = new(null, [Envelope(eventName, bytes, 1, null, aggregateId)], 0, 1);
        ProjectionEventDto item = new(eventName, bytes, "json", 1, OccurredAt, "correlation-a");
        ProjectionRequest projected = new("tenant-a", "folders", aggregateId, [item]);

        FolderEventReplay.IsOrganizationProjectionEvent(item, "tenant-a", aggregateId).ShouldBe(organization);
        if (organization)
        {
            foreach (var state in new[] { Replay().FoldOrganization(current, "tenant-a", aggregateId),
                FolderEventReplay.FoldOrganization(projected) })
            {
                state.IsInitialized.ShouldBeFalse();
                state.Grants.ShouldBeEmpty();
                state.ProviderBindings.ShouldBeEmpty();
                state.IdempotencyFingerprints.ShouldBeEmpty();
            }
        }
        else
        {
            Replay().FoldFolder(current, "tenant-a", aggregateId).ShouldBe(FolderState.Empty);
            FolderEventReplay.FoldFolder(projected).ShouldBe(FolderState.Empty);
        }
    }

    [Fact]
    public void ProductionRegistryResolvesEveryFrozenDomainEventAndRejectsUnsupportedVersions()
    {
        using ServiceProvider services = new ServiceCollection().AddFoldersDomainServices().BuildServiceProvider();
        EventPayloadEvolutionRegistry registry = services.GetRequiredService<EventPayloadEvolutionRegistry>();
        string[] names = File.ReadAllLines(Fixture("frozen-event-names-v1.txt"))
            .Where(name => !FolderEventReplay.IsKnownRejection(name)).ToArray();
        names.Length.ShouldBe(22);
        foreach (string name in names)
        {
            registry.Read(name, null, "{}"u8.ToArray(), validateDeserialization: false)
                .EventType.ShouldNotBeNull().FullName.ShouldBe(name);
            Should.Throw<EventPayloadEvolutionException>(() => registry.Read(name, 2,
                "{}"u8.ToArray(), validateDeserialization: false));
        }
    }

    [Fact]
    public void RepositoryBindingReplayedShouldBeRegisteredRoundTripAndFoldOperationalStatusWithoutMutatingOpenApiEnum()
    {
        using ServiceProvider services = new ServiceCollection().AddFoldersDomainServices().BuildServiceProvider();
        EventPayloadEvolutionRegistry registry = services.GetRequiredService<EventPayloadEvolutionRegistry>();
        FolderEventReplay replay = services.GetRequiredService<FolderEventReplay>();

        RepositoryBindingReplayed replayed = RepositoryBindingReplayed.Create(
            "tenant-a",
            "tenant-a",
            "folder-a",
            "binding-a",
            "provider-binding-a",
            "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            "01JBQ8Z4R7WYVX2K5N9M3T6P0A",
            "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
            "correlation-a",
            "task-a",
            "idempotency-replayed-a",
            "fingerprint-replayed-a",
            OccurredAt.AddMinutes(2));
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(replayed, EventStorePayloadSerialization.Options);

        ResolvedEventPayload resolved = registry.Read(typeof(RepositoryBindingReplayed).FullName!, 1, payload);
        resolved.EventType.ShouldBe(typeof(RepositoryBindingReplayed));
        RepositoryBindingReplayed restored = JsonSerializer.Deserialize<RepositoryBindingReplayed>(
            resolved.Payload,
            EventStorePayloadSerialization.Options).ShouldNotBeNull();
        restored.ShouldBe(replayed);

        Should.Throw<EventPayloadEvolutionException>(() => registry.Read(
            typeof(RepositoryBindingReplayed).FullName!,
            2,
            payload,
            validateDeserialization: false));

        ExistingRepositoryBindingRequested requested = new(
            "tenant-a",
            "tenant-a",
            "folder-a",
            "binding-a",
            "provider-binding-a",
            "external-fingerprint-a",
            "policy-a",
            "user-a",
            "correlation-a",
            "task-a",
            "idempotency-request-a",
            "fingerprint-request-a",
            OccurredAt.AddMinutes(1));
        DomainServiceCurrentState retained = new(
            null,
            [
                Envelope(Created()),
                Envelope(typeof(ExistingRepositoryBindingRequested).FullName!, JsonSerializer.SerializeToUtf8Bytes(requested, EventStorePayloadSerialization.Options), 2),
                Envelope(typeof(RepositoryBindingReplayed).FullName!, payload, 3),
            ],
            0,
            3);

        FolderState actorState = replay.FoldFolder(retained, "tenant-a", "folder-a");
        actorState.RepositoryBindingState.ShouldBe(FolderRepositoryBindingState.Bound);
        actorState.WorkspaceLifecycleState.ShouldBe(FolderWorkspaceLifecycleState.Preparing);
        actorState.WorkspaceLifecycleEvent.ShouldBe(FolderWorkspaceLifecycleEvent.RepositoryBound);

        OperationalStatusEvent[] operationalEvents =
        [
            OperationalStatusEventReader.ReadStored(new ProjectionEventDto(
                typeof(FolderCreated).FullName!,
                JsonSerializer.SerializeToUtf8Bytes(Created(), EventStorePayloadSerialization.Options),
                "json", 1, OccurredAt, "correlation-a", "msg-1", "user-a", 1) { MetadataVersion = 1, StoredPayloadVersion = 1 }),
            OperationalStatusEventReader.ReadStored(new ProjectionEventDto(
                typeof(ExistingRepositoryBindingRequested).FullName!,
                JsonSerializer.SerializeToUtf8Bytes(requested, EventStorePayloadSerialization.Options),
                "json", 2, OccurredAt.AddMinutes(1), "correlation-a", "msg-2", "user-a", 2) { MetadataVersion = 1, StoredPayloadVersion = 1 }),
            OperationalStatusEventReader.ReadStored(new ProjectionEventDto(
                typeof(RepositoryBindingReplayed).FullName!,
                payload,
                "json", 3, OccurredAt.AddMinutes(2), "correlation-a", "msg-3", "user-a", 3) { MetadataVersion = 1, StoredPayloadVersion = 1 }),
        ];

        OperationalStatusFoldResult folded = OperationalStatusFold.Apply("tenant-a", "folder-a", null, operationalEvents);
        folded.Lifecycle.BindingStatus.ShouldBe(FolderRepositoryBindingStatus.Bound);
        folded.Lifecycle.RepositoryBindingId.ShouldBe("binding-a");
        folded.Lifecycle.ProviderBindingRef.ShouldBe("provider-binding-a");
        folded.Checkpoint.State.WorkspaceLifecycleEvent.ShouldBe(FolderWorkspaceLifecycleEvent.RepositoryBound);
    }

    [Fact]
    public void EveryMappedCommandRejectionHasTheSameStreamClassificationAsAuthorization()
    {
        Hexalith.Folders.Server.Authorization.FolderCommandActionTokenMapper mapper = new();
        string[] commandTypes = typeof(FoldersServerModule).GetFields()
            .Where(field => field.IsLiteral && field.Name.EndsWith("CommandType", StringComparison.Ordinal))
            .Select(field => (string)field.GetRawConstantValue()!).ToArray();
        string[] catalogTypes = FoldersCommandCatalog.Commands.Select(command => command.Route.MessageType!).ToArray();
        catalogTypes.Order(StringComparer.Ordinal).ShouldBe(commandTypes.Order(StringComparer.Ordinal));
        string providerActor = ProviderBindingActorId.Create("binding-a");
        string[] actors = ["folder-a", "tenant-a", providerActor];

        foreach (string type in catalogTypes)
        {
            CommandEnvelope command = new("message", "tenant-a", "folders", "folder-a", type,
                [], "correlation-a", null, "user-a", null);
            Hexalith.Folders.Server.Authorization.FolderCommandActionMapping mapping = mapper.Map(command).ShouldNotBeNull();
            FolderCommandRejected rejection = FolderCommandRejected.Create(nameof(FolderResultCode.ValidationFailed),
                type, null, null, null, null, "correlation-a", "task-a", "message");
            ProjectionEventDto retained = new(typeof(FolderCommandRejected).FullName!,
                JsonSerializer.SerializeToUtf8Bytes(rejection), "json", 1, OccurredAt, "correlation-a");
            bool organization = mapping.ScopeKind == Hexalith.Folders.Server.Authorization.FolderCommandOperationScopeKind.OrganizationBaseline
                && type != FoldersServerModule.CreateFolderCommandType;
            string aggregate = type == FoldersServerModule.ConfigureProviderBindingCommandType ? providerActor
                : organization ? "tenant-a" : "folder-a";
            FoldersSourceOwnerKind expectedOwner = aggregate == providerActor ? FoldersSourceOwnerKind.ProviderBinding
                : organization ? FoldersSourceOwnerKind.Organization : FoldersSourceOwnerKind.Folder;
            FoldersRejectionSource.ReadOwner(retained.Payload, "tenant-a", aggregate, retained.CorrelationId).ShouldBe(expectedOwner);
            foreach (string wrongActor in actors.Where(actor => actor != aggregate))
            {
                Should.Throw<InvalidOperationException>(() =>
                    FoldersRejectionSource.ReadOwner(retained.Payload, "tenant-a", wrongActor, retained.CorrelationId))
                    .Message.ShouldBe("Folders rejection command or owner is invalid.");
            }
        }
    }

    private static string Fixture(string fileName)
        => Path.Combine(AppContext.BaseDirectory, "event-evolution", fileName);

    private static EventPayloadEvolutionRegistry ReplayRegistry()
        => new([typeof(FolderCreated)], []);

    private static FolderEventReplay Replay() => new(ReplayRegistry());

    private static FolderCreated Created()
        => new("tenant-a", "tenant-a", "folder-a", "Folder A", null, null, [],
            FolderLifecycleState.Active, FolderRepositoryBindingState.Unbound, "user-a",
            "correlation-a", "task-a", "idempotency-a", "fingerprint-a", OccurredAt);

    private static EventEnvelope Envelope(FolderCreated value)
        => Envelope(typeof(FolderCreated).FullName!, JsonSerializer.SerializeToUtf8Bytes(value), 1);

    private static EventEnvelope Envelope(string name, byte[] payload, long sequence,
        int? payloadVersion = 1, string aggregateId = "folder-a")
        => new(new EventMetadata("message-a", aggregateId, "folder", "tenant-a", "folders", sequence,
                1, OccurredAt, "correlation-a", "causation-a", "user-a", "v1",
                name, 1, "json")
        { PayloadVersion = payloadVersion }, payload, null);
}
