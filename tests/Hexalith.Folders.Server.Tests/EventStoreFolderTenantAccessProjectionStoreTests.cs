using System.Text.Json;

using Hexalith.EventStore.Client.Projections;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Authorization;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.Server.Tests;

public sealed class EventStoreFolderTenantAccessProjectionStoreTests
{
    [Fact]
    public async Task SeparateHostsObserveTheSameProjectionAndRejectAStaleWrite()
    {
        MemoryReadModels readModels = new();
        EventStoreFolderTenantAccessProjectionStore worker = new(readModels);
        EventStoreFolderTenantAccessProjectionStore server = new(readModels);
        FolderTenantAccessProjection initial = new() { TenantId = "tenant-a", Enabled = true };

        await worker.SaveAsync(initial, TestContext.Current.CancellationToken);
        FolderTenantAccessProjection serverRead = (await server.GetAsync("tenant-a", TestContext.Current.CancellationToken))!;
        serverRead.ShouldNotBeNull();
        serverRead.Enabled.ShouldBeTrue();
        serverRead.Version.ShouldBe(1);

        FolderTenantAccessProjection workerRead = (await worker.GetAsync("tenant-a", TestContext.Current.CancellationToken))!;
        workerRead.Enabled = false;
        await worker.SaveAsync(workerRead, TestContext.Current.CancellationToken);

        await Should.ThrowAsync<TenantAccessConcurrencyException>(
            () => server.SaveAsync(serverRead, TestContext.Current.CancellationToken));
        (await server.GetAsync("tenant-a", TestContext.Current.CancellationToken))!.Enabled.ShouldBeFalse();
    }

    [Theory]
    [InlineData(FolderTenantAccessEventKind.TenantDisabled)]
    [InlineData(FolderTenantAccessEventKind.UserRemovedFromTenant)]
    public async Task RetryingHandlerPreservesRevocationAfterActualAdapterConditionalWriteConflict(FolderTenantAccessEventKind kind)
    {
        MemoryReadModels readModels = new();
        EventStoreFolderTenantAccessProjectionStore adapter = new(readModels);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        FolderTenantAccessProjection initial = new()
        {
            TenantId = "tenant-a",
            Enabled = true,
            Watermark = 1,
            Principals = new Dictionary<string, FolderTenantPrincipalEvidence>
            {
                ["user-a"] = new("user-a", "TenantOwner"),
            },
            LastEventTimestamp = now,
            ProjectionWatermark = "tenant-a:1",
        };
        CancellationToken ct = TestContext.Current.CancellationToken;
        await adapter.SaveAsync(initial, ct);
        FolderTenantAccessProjection competing = (await adapter.GetAsync("tenant-a", ct))!;
        competing.Principals["user-b"] = new("user-b", "TenantReader");
        competing.Watermark = 2;
        competing.ProjectionWatermark = "tenant-a:2";
        competing.Version = 2;
        readModels.BeforeConditionalWrite = () => readModels.PersistCompetingProjection(competing);
        FolderTenantAccessHandler handler = new(adapter, new FixedUtcClock(now),
            new TenantAccessOptions { ConcurrencyRetryAttempts = 2 });
        FolderTenantAccessEvent revoke = new(kind, "tenant-a", "message-revoke", 3, now,
            "correlation-a", kind == FolderTenantAccessEventKind.UserRemovedFromTenant ? "user-a" : null,
            PayloadFingerprint: "revoke-fingerprint");

        await handler.HandleAsync(revoke, ct);

        readModels.FailedConditionalWrites.ShouldBe(1);
        FolderTenantAccessProjection persisted = (await new EventStoreFolderTenantAccessProjectionStore(readModels)
            .GetAsync("tenant-a", ct))!;
        persisted.Version.ShouldBe(3);
        persisted.Watermark.ShouldBe(3);
        persisted.ProjectionWatermark.ShouldBe("tenant-a:3");
        persisted.ProcessedMessages.ShouldContainKey("message-revoke");
        persisted.Principals.ShouldContainKey("user-b");
        if (kind == FolderTenantAccessEventKind.TenantDisabled)
        {
            persisted.Enabled.ShouldBeFalse();
        }
        else
        {
            persisted.Principals.ShouldNotContainKey("user-a");
        }
    }

    [Fact]
    public async Task SequenceTrackingFieldsRoundTripThroughEventStoreProjectionStore()
    {
        MemoryReadModels readModels = new();
        EventStoreFolderTenantAccessProjectionStore writerStore = new(readModels);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        FolderTenantAccessHandler handler = new(writerStore, new FixedUtcClock(now.AddMinutes(1)), new TenantAccessOptions());
        CancellationToken ct = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            new FolderTenantAccessEvent(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "msg-3", 3, now, "corr-3"),
            ct);
        await handler.HandleAsync(
            new FolderTenantAccessEvent(FolderTenantAccessEventKind.UserRemovedFromTenant, "tenant-a", "msg-5", 5, now, "corr-5", PrincipalId: "user-revoked"),
            ct);
        await handler.HandleAsync(
            new FolderTenantAccessEvent(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "msg-2", 2, now, "corr-2", PrincipalId: "user-active", Role: "TenantOwner"),
            ct);
        await handler.HandleAsync(
            new FolderTenantAccessEvent(FolderTenantAccessEventKind.TenantConfigurationRemoved, "tenant-a", "msg-4", 4, now, "corr-4", ConfigurationKey: "folders.policy"),
            ct);

        EventStoreFolderTenantAccessProjectionStore readerStore = new(readModels);
        FolderTenantAccessProjection reloaded = (await readerStore.GetAsync("tenant-a", ct))!;

        reloaded.ShouldNotBeNull();
        reloaded.Enabled.ShouldBeTrue();
        reloaded.LifecycleSequenceNumber.ShouldBe(3);
        reloaded.PrincipalSequenceNumbers["user-active"].ShouldBe(2);
        reloaded.PrincipalSequenceNumbers["user-revoked"].ShouldBe(5);
        reloaded.ConfigurationKeySequenceNumbers["folders.policy"].ShouldBe(4);
        reloaded.Principals.ShouldContainKey("user-active");
        reloaded.Principals.ShouldNotContainKey("user-revoked");
        reloaded.RemovedConfigurationKeys.ShouldContain("folders.policy");
        reloaded.Watermark.ShouldBe(5);

        // After reload from serialized JSON, stale out-of-order events must still be superseded.
        FolderTenantAccessHandler restartedHandler = new(readerStore, new FixedUtcClock(now.AddMinutes(1)), new TenantAccessOptions());
        await restartedHandler.HandleAsync(
            new FolderTenantAccessEvent(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "msg-1", 1, now, "corr-1", PrincipalId: "user-revoked", Role: "TenantOwner"),
            ct);

        FolderTenantAccessProjection afterStale = (await readerStore.GetAsync("tenant-a", ct))!;
        afterStale.Principals.ShouldNotContainKey("user-revoked");
        afterStale.ProcessedMessages.ShouldContainKey("msg-1");
        afterStale.MalformedEvidence.ShouldBeFalse();
        afterStale.ReplayConflict.ShouldBeFalse();
    }

    [Fact]
    public async Task LegacySerializedProjectionWithoutSequenceTrackingFieldsRemainsBackwardsCompatible()
    {
        MemoryReadModels readModels = new();
        DateTimeOffset now = new(2026, 5, 18, 12, 0, 0, TimeSpan.Zero);
        CancellationToken ct = TestContext.Current.CancellationToken;

        // Persist raw legacy JSON that predates LifecycleSequenceNumber, PrincipalSequenceNumbers,
        // and ConfigurationKeySequenceNumbers.
        byte[] legacyJson = JsonSerializer.SerializeToUtf8Bytes(new
        {
            TenantId = "tenant-a",
            Enabled = true,
            Principals = new Dictionary<string, FolderTenantPrincipalEvidence>
            {
                ["user-existing"] = new("user-existing", "TenantOwner"),
            },
            ConfigurationKeys = new[] { "folders.enabled" },
            RemovedConfigurationKeys = new[] { "folders.tombstoned" },
            ProcessedMessages = new Dictionary<string, FolderTenantEventEvidence>
            {
                ["msg-5"] = new("msg-5", "tenant-a", nameof(FolderTenantAccessEventKind.TenantCreated), 5, now, "fp-5"),
                ["msg-6"] = new("msg-6", "tenant-a", nameof(FolderTenantAccessEventKind.UserAddedToTenant), 6, now, "fp-6"),
            },
            Watermark = 6L,
            ProjectionWatermark = "tenant-a:6",
            LastEventTimestamp = now,
            ReplayConflict = false,
            MalformedEvidence = false,
            Version = 2L,
        });
        readModels.SeedRawJson("projection:folders:tenant-access:tenant-a", legacyJson, version: 2);

        EventStoreFolderTenantAccessProjectionStore store = new(readModels);
        FolderTenantAccessProjection legacy = (await store.GetAsync("tenant-a", ct))!;
        legacy.ShouldNotBeNull();
        legacy.LifecycleSequenceNumber.ShouldBe(0);
        legacy.PrincipalSequenceNumbers.ShouldNotBeNull();
        legacy.PrincipalSequenceNumbers.ShouldBeEmpty();
        legacy.ConfigurationKeySequenceNumbers.ShouldNotBeNull();
        legacy.ConfigurationKeySequenceNumbers.ShouldBeEmpty();

        FolderTenantAccessHandler handler = new(store, new FixedUtcClock(now.AddMinutes(1)), new TenantAccessOptions());

        // Stale lifecycle disable (seq 1 <= legacy lifecycle seq 5) must NOT disable tenant.
        await handler.HandleAsync(
            new FolderTenantAccessEvent(FolderTenantAccessEventKind.TenantDisabled, "tenant-a", "msg-1", 1, now, "corr-1"),
            ct);
        // Stale downgrade for existing principal (seq 2 <= legacy watermark 6) must NOT downgrade role.
        await handler.HandleAsync(
            new FolderTenantAccessEvent(FolderTenantAccessEventKind.UserRoleChanged, "tenant-a", "msg-2", 2, now, "corr-2", PrincipalId: "user-existing", Role: "TenantReader"),
            ct);
        // Stale set for already-tombstoned config key (seq 3 <= legacy watermark 6) must NOT resurrect it.
        await handler.HandleAsync(
            new FolderTenantAccessEvent(FolderTenantAccessEventKind.TenantConfigurationSet, "tenant-a", "msg-3", 3, now, "corr-3", ConfigurationKey: "folders.tombstoned"),
            ct);
        // Unseen earlier grant for a new principal (seq 4 < legacy watermark 6, no legacy revocations) MUST apply.
        await handler.HandleAsync(
            new FolderTenantAccessEvent(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "msg-4", 4, now, "corr-4", PrincipalId: "user-unseen", Role: "TenantReader"),
            ct);

        FolderTenantAccessProjection afterStale = (await store.GetAsync("tenant-a", ct))!;
        afterStale.Enabled.ShouldBeTrue();
        afterStale.Principals["user-existing"].Role.ShouldBe("TenantOwner");
        afterStale.Principals.ShouldContainKey("user-unseen");
        afterStale.Principals["user-unseen"].Role.ShouldBe("TenantReader");
        afterStale.PrincipalSequenceNumbers["user-unseen"].ShouldBe(4);
        afterStale.ConfigurationKeys.ShouldNotContain("folders.tombstoned");
        afterStale.RemovedConfigurationKeys.ShouldContain("folders.tombstoned");
        afterStale.Watermark.ShouldBe(6);
        afterStale.MalformedEvidence.ShouldBeFalse();
        afterStale.ReplayConflict.ShouldBeFalse();

        // Explicit null dictionaries in JSON must deserialize safely as non-null ordinal dictionaries.
        byte[] nullMapJson = JsonSerializer.SerializeToUtf8Bytes(new
        {
            TenantId = "tenant-b",
            Enabled = true,
            PrincipalSequenceNumbers = (Dictionary<string, long>?)null,
            ConfigurationKeySequenceNumbers = (Dictionary<string, long>?)null,
            Watermark = 3L,
            ProjectionWatermark = "tenant-b:3",
            LastEventTimestamp = now,
            Version = 1L,
        });
        readModels.SeedRawJson("projection:folders:tenant-access:tenant-b", nullMapJson, version: 1);
        FolderTenantAccessProjection nullMapProjection = (await store.GetAsync("tenant-b", ct))!;
        nullMapProjection.PrincipalSequenceNumbers.ShouldNotBeNull();
        nullMapProjection.ConfigurationKeySequenceNumbers.ShouldNotBeNull();

        // Legacy projection with an untracked UserRemovedFromTenant at seq 3 must not resurrect a principal from seq 2.
        byte[] legacyRevocationJson = JsonSerializer.SerializeToUtf8Bytes(new
        {
            TenantId = "tenant-c",
            Enabled = true,
            Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(),
            ProcessedMessages = new Dictionary<string, FolderTenantEventEvidence>
            {
                ["msg-c1"] = new("msg-c1", "tenant-c", nameof(FolderTenantAccessEventKind.TenantCreated), 1, now, "fp-c1"),
                ["msg-c3"] = new("msg-c3", "tenant-c", nameof(FolderTenantAccessEventKind.UserRemovedFromTenant), 3, now, "fp-c3"),
            },
            Watermark = 3L,
            ProjectionWatermark = "tenant-c:3",
            LastEventTimestamp = now,
            Version = 2L,
        });
        readModels.SeedRawJson("projection:folders:tenant-access:tenant-c", legacyRevocationJson, version: 2);
        await handler.HandleAsync(
            new FolderTenantAccessEvent(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-c", "msg-c2", 2, now, "corr-c2", PrincipalId: "user-removed", Role: "TenantOwner"),
            ct);

        FolderTenantAccessProjection afterLegacyRevocation = (await store.GetAsync("tenant-c", ct))!;
        afterLegacyRevocation.Principals.ShouldNotContainKey("user-removed");
        afterLegacyRevocation.MalformedEvidence.ShouldBeFalse();
        afterLegacyRevocation.ReplayConflict.ShouldBeFalse();
    }

    private sealed class MemoryReadModels : IReadModelStore
    {
        private readonly Lock _lock = new();
        private readonly Dictionary<string, (byte[] Json, int Version)> _values = new(StringComparer.Ordinal);

        public Action? BeforeConditionalWrite { get; set; }

        public int FailedConditionalWrites { get; private set; }

        public void SeedRawJson(string key, byte[] json, int version)
        {
            lock (_lock)
            {
                _values[key] = (json, version);
            }
        }

        public void PersistCompetingProjection(FolderTenantAccessProjection projection)
        {
            const string key = "projection:folders:tenant-access:tenant-a";
            int version = _values[key].Version + 1;
            _values[key] = (JsonSerializer.SerializeToUtf8Bytes(projection), version);
        }

        public Task<ReadModelEntry<TValue>> GetAsync<TValue>(string storeName, string key,
            CancellationToken cancellationToken = default) where TValue : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_lock)
            {
                return Task.FromResult(_values.TryGetValue(key, out var entry)
                    ? new ReadModelEntry<TValue>(JsonSerializer.Deserialize<TValue>(entry.Json), entry.Version.ToString())
                    : new ReadModelEntry<TValue>(null, null));
            }
        }

        public Task SaveAsync<TValue>(string storeName, string key, TValue value,
            CancellationToken cancellationToken = default) where TValue : class
            => throw new NotSupportedException();

        public Task<bool> TrySaveAsync<TValue>(string storeName, string key, TValue value, string etag,
            CancellationToken cancellationToken = default) where TValue : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_lock)
            {
                Action? competingWrite = BeforeConditionalWrite;
                BeforeConditionalWrite = null;
                competingWrite?.Invoke();
                int current = _values.TryGetValue(key, out var entry) ? entry.Version : 0;
                if (!string.Equals(etag, current == 0 ? string.Empty : current.ToString(), StringComparison.Ordinal))
                {
                    FailedConditionalWrites++;
                    return Task.FromResult(false);
                }

                _values[key] = (JsonSerializer.SerializeToUtf8Bytes(value), current + 1);
                return Task.FromResult(true);
            }
        }
    }
}
