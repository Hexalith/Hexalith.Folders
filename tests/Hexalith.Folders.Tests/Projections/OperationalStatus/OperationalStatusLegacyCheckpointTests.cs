using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.EventStore.Client.Projections;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Projections.OperationalStatus;
using Hexalith.Folders.Tests.OperationalStatus;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Projections.OperationalStatus;

public sealed class OperationalStatusLegacyCheckpointTests
{
    private const string CapturedDigest = "A329E1C8F8E4E5353E3F5546ECE9D970138883882AAA1F99D66195DAE4316556";
    private const string BeforeFileIdentityDigest = "A5B753317EBE02FB55A05E6EB2A0E2ACE35259AADED2DC456C14B8EE2DC77A7E";

    [Theory]
    [InlineData(1, false, null, "9AE9A8828DCB1501601F1FDBA5AD0378DB4141B57417FFBF2BAC0FB4EEC0FBE2")]
    [InlineData(2, false, null, BeforeFileIdentityDigest)]
    [InlineData(2, true, null, CapturedDigest)]
    [InlineData(2, true, 7, "DED1ECC655D8E4CC69A845C33F4AAD7326B703F5C618924F28D1922939EE9F76")]
    public void RecognizesExactHistoricalShapes(int schema, bool fileIdentities, int? contentLockFence, string digest)
    {
        var checkpoint = ReadCheckpoint(schema, fileIdentities, contentLockFence, digest);
        checkpoint.IntegrityDigest.ShouldBe(digest);
        OperationalStatusIntegrity.Checkpoint(checkpoint).ShouldNotBe(digest);
        OperationalStatusFold.Valid(checkpoint, checkpoint.ManagedTenantId, checkpoint.FolderId).ShouldBeTrue();

        var duplicate = new OperationalStatusEvent(checkpoint.Sequence, checkpoint.MessageIds[checkpoint.Sequence],
            checkpoint.ObservedAt, checkpoint.EventDigests[checkpoint.Sequence], Event: null);
        var folded = OperationalStatusFold.Apply(checkpoint.ManagedTenantId, checkpoint.FolderId, checkpoint, [duplicate]);
        folded.Checkpoint.Sequence.ShouldBe(checkpoint.Sequence);
        folded.Checkpoint.SourceDigest.ShouldBe(checkpoint.SourceDigest);
        folded.RequiredViews.ShouldBeEmpty();
    }

    [Fact]
    public void RejectsAlteredBoundAndUnboundStateWithOldDigest()
    {
        var checkpoint = ReadCheckpoint(2, false, null, BeforeFileIdentityDigest);
        FolderState state = checkpoint.State;
        FolderState[] altered =
        [
            state with { WorkspaceNativeLease = true },
            state with { WorkspaceNativeProviderWork = true },
            state with { NativeReleasedLeaseFences = new Dictionary<string, long> { ["released"] = 1 } },
            state with { NativeReleasedLeaseFences = null! },
            state with { ContentErasureGrants = new Dictionary<string, long> { ["erasure"] = 1 } },
            state with { CommittedContentReferences = new Dictionary<string, string> { ["content"] = "value" } },
            state with { WorkspaceLockFence = 1 },
            state with { ContentPublications = new Dictionary<string, WorkspaceContentBinding>
                { ["publication"] = new(checkpoint.ManagedTenantId, checkpoint.FolderId, "workspace-a",
                    "task-a", "command-a", "operation-a", "file-a", 1, 0, 1, null, null, null, null,
                    "1.1.0", "policy", "remove", "path-digest") } },
            state with { FileIdentities = new Dictionary<string, FolderFileIdentity>
                { ["file-a"] = new("file-a", null, "path-digest", true) } },
            state with { WorkspaceCommitReference = "altered-bound-field" },
            state with { MetadataClass = "altered-new-field" },
        ];
        foreach (FolderState value in altered)
        {
            OperationalStatusFold.Valid(checkpoint with { State = value }, checkpoint.ManagedTenantId, checkpoint.FolderId)
                .ShouldBeFalse();
        }
    }

    [Theory]
    [InlineData(3, "54624D724C70F6E4EB6D8A31446D15D134EE4D1A1979BAAD1D48C9F6C6CE4F39")]
    [InlineData(4, "74DCD970F75BEE9FBA79535AE1D4C9565015DA704F9578A4E46CE98E5835F77F")]
    public void DoesNotApplyLegacyOmissionsToNewerSchemas(int schema, string digest)
    {
        var checkpoint = ReadCheckpoint(schema, true, 0, digest);
        OperationalStatusFold.Valid(checkpoint, checkpoint.ManagedTenantId, checkpoint.FolderId).ShouldBeFalse();
    }

    [Fact]
    public void RejectsDigestWithOnlyPartOfAnOlderShapeOmitted()
    {
        // Independently computed from a v2 shape containing every native-lease field except WorkspaceNativeLease.
        const string digest = "CC23B988915CB6F21849FFD133D9802BA7EBD1F0BD3D3B1EA7FC7B7AE0AD1D8B";
        var checkpoint = ReadCheckpoint(2, true, 0, digest);
        OperationalStatusFold.Valid(checkpoint, checkpoint.ManagedTenantId, checkpoint.FolderId).ShouldBeFalse();
    }

    [Fact]
    public void CurrentCheckpointDigestRemainsByteCompatible()
    {
        const string digest = "203E6D2D2E9D389BE8937B42C553C271D491A385B0987C0D5DC9D543FE3BD2E9";
        var checkpoint = ReadCheckpoint(4, true, 0, digest);
        OperationalStatusIntegrity.Checkpoint(checkpoint).ShouldBe(digest);
        OperationalStatusFold.Valid(checkpoint, checkpoint.ManagedTenantId, checkpoint.FolderId).ShouldBeTrue();
    }

    [Fact]
    public async Task AuthenticLegacyAnchorRequiresNamedRebuildBeforeNewLiveDeliveryAsync()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        JsonObject wire = ReadCapturedCheckpointWire();
        var checkpoint = wire.Deserialize<OperationalStatusCheckpoint>().ShouldNotBeNull();
        string tenant = checkpoint.ManagedTenantId;
        string folder = checkpoint.FolderId;
        DateTimeOffset now = checkpoint.ObservedAt.AddMinutes(1);
        var created = OperationalStatusTestData.Created(tenant, folder) with { OccurredAt = now };
        OperationalStatusTestStore store = new();
        OperationalStatusClock clock = new() { UtcNow = now };
        var coordinator = new SharedProjectionEpochCoordinator(store, store, clock);
        var writer = new OperationalStatusProjectionWriter(store, store, store, clock, scanner: OperationalStatusTestData.Scanner);
        (await writer.ApplyAsync(tenant, folder, "initialize", OperationalStatusTestData.Sources([created]), token))
            .IsSuccess.ShouldBeTrue();
        var scope = OperationalStatusGeneration.Scope(tenant);
        string key = OperationalStatusKeys.Checkpoint(tenant, folder);
        string physicalKey = store.PhysicalKey(key, tenant);
        var next = OperationalStatusTestData.Stored(OperationalStatusTestData.Envelope(created, checkpoint.Sequence + 1));

        JsonObject damaged = wire.DeepClone().AsObject();
        damaged["IntegrityDigest"] = new string('0', 64);
        store.Inner.SeedRaw(OperationalStatusKeys.StoreName, physicalKey, damaged);
        var malformed = await Should.ThrowAsync<InvalidOperationException>(
            () => writer.ApplyAsync(tenant, folder, "malformed-legacy", [next], token));
        malformed.Message.ShouldBe("Malformed operational checkpoint; complete source rebuild required.");

        store.Inner.SeedRaw(OperationalStatusKeys.StoreName, physicalKey, wire);
        byte[] persistedBytes = store.Inner.SnapshotRaw(OperationalStatusKeys.StoreName, physicalKey).ShouldNotBeNull();
        var selected = await coordinator.ReadAsync<OperationalStatusCheckpoint>(scope, key, token);
        selected.IsAvailable.ShouldBeTrue();
        var selectedCheckpoint = selected.Value.ShouldNotBeNull();
        selectedCheckpoint.IntegrityDigest.ShouldBe(CapturedDigest);
        selectedCheckpoint.Sequence.ShouldBe(checkpoint.Sequence);
        var journal = await coordinator.GetCheckpointAsync(scope, folder, token);
        var status = await coordinator.GetStatusAsync(scope, token);
        status.PendingDeliveryCount.ShouldBe(0);

        await Should.ThrowAsync<OperationalStatusUnavailableException>(
            () => writer.ApplyAsync(tenant, folder, "requires-rebuild", [next], token));
        var after = await coordinator.ReadAsync<OperationalStatusCheckpoint>(scope, key, token);
        JsonSerializer.Serialize(after.Value)
            .ShouldBe(JsonSerializer.Serialize(checkpoint));
        store.Inner.SnapshotRaw(OperationalStatusKeys.StoreName, physicalKey).ShouldBe(persistedBytes);
        (await coordinator.GetStatusAsync(scope, token)).PendingDeliveryCount.ShouldBe(0);
        JsonSerializer.Serialize(await coordinator.GetCheckpointAsync(scope, folder, token))
            .ShouldBe(JsonSerializer.Serialize(journal));
    }

    // Frozen v2 state and digest come from the selected_domain_checkpoint field in the
    // 2026-10-22 Story 12.2 persisted-end-state receipt. Alternate checksums were computed
    // over their historical raw JSON field sets without the production digest helper.
    private static OperationalStatusCheckpoint ReadCheckpoint(int schema, bool fileIdentities, int? contentLockFence, string digest)
    {
        JsonObject wire = ReadCapturedCheckpointWire();
        JsonObject state = wire["State"]!.AsObject();
        if (!fileIdentities)
        {
            state.Remove(nameof(FolderState.FileIdentities)).ShouldBeTrue();
        }

        if (contentLockFence is int fence)
        {
            state.Add(nameof(FolderState.ContentErasureGrants), new JsonObject());
            state.Add(nameof(FolderState.CommittedContentReferences), new JsonObject());
            state.Add(nameof(FolderState.WorkspaceLockFence), fence);
            state.Add(nameof(FolderState.ContentPublications), new JsonObject());
        }

        if (schema == 1)
        {
            wire["Sequence"] = 1;
            wire["SourceDigest"] = "6CBF2C0C08F58ABA708A5BC36DA54B436B29608F959BB4FA95129D068EB0485B";
            wire["EventDigests"] = new JsonObject { ["1"] = wire["EventDigests"]!.AsObject().Single().Value!.DeepClone() };
            wire["MessageIds"] = new JsonObject { ["1"] = wire["MessageIds"]!.AsObject().Single().Value!.DeepClone() };
        }

        wire["SchemaVersion"] = schema;
        wire["IntegrityDigest"] = digest;
        return wire.Deserialize<OperationalStatusCheckpoint>().ShouldNotBeNull();
    }

    private static JsonObject ReadCapturedCheckpointWire()
    {
        using Stream source = typeof(OperationalStatusLegacyCheckpointTests).Assembly
            .GetManifestResourceStream("OperationalStatusCheckpointV2.json").ShouldNotBeNull();
        return JsonNode.Parse(source).ShouldNotBeNull().AsObject();
    }
}
