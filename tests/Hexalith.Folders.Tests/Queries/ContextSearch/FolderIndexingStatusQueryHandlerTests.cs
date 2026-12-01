using Hexalith.EventStore.Testing.Fakes;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.FolderList;
using Hexalith.Folders.Projections.SemanticIndexing;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Queries.ContextSearch;
using Hexalith.Folders.Tests.Queries.Folders;

using System.Text.Json;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Tests.Queries.ContextSearch;

public sealed class FolderIndexingStatusQueryHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 24, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task MissingAuthenticationShouldReturnSafe()
    {
        FolderIndexingStatusQueryHandler handler = Handler(new StubBridge([]));

        FolderIndexingStatusQueryResult result = await handler.HandleAsync(Query(tenantId: null), TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderIndexingStatusResultCode.AuthenticationRequired);
        result.Items.ShouldBeEmpty();
        result.Freshness.Stale.ShouldBeTrue();
    }

    [Fact]
    public async Task MissingFolderShouldReturnNotFoundSafe()
    {
        FolderIndexingStatusQueryHandler handler = Handler(new StubBridge([]));

        FolderIndexingStatusQueryResult result = await handler.HandleAsync(Query(folderId: null), TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderIndexingStatusResultCode.NotFoundSafe);
    }

    [Fact]
    public async Task TenantDenialShouldReturnAuthorizationDenied()
    {
        FolderIndexingStatusQueryHandler handler = Handler(
            new StubBridge([]),
            tenantStore: new CountingTenantAccessProjectionStore(TenantProjection(principals: ["other"])));

        FolderIndexingStatusQueryResult result = await handler.HandleAsync(Query(), TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderIndexingStatusResultCode.AuthorizationDenied);
        result.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task AuthorizedReadShouldMapEveryFolderEntryIncludingNonLiveStatuses()
    {
        // Unlike search, the status projection surfaces ALL statuses (the operator must see failed/tombstoned too).
        StubBridge bridge = new(
        [
            Entry("fv-1", SemanticIndexingBridgeStatus.Indexed),
            Entry("fv-2", SemanticIndexingBridgeStatus.Failed),
            Entry("fv-3", SemanticIndexingBridgeStatus.Tombstoned, pathPolicyClass: "tenant_secret_document"),
        ]);
        FolderIndexingStatusQueryHandler handler = Handler(bridge);

        FolderIndexingStatusQueryResult result = await handler.HandleAsync(Query(), TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderIndexingStatusResultCode.Allowed);
        result.Items.Count.ShouldBe(3);
        result.Items.ShouldContain(i => i.FileVersionReference == "fv-2" && i.IndexingStatus == "failed");
        result.Items.ShouldContain(i => i.FileVersionReference == "fv-3" && i.IndexingStatus == "tombstoned" && i.Redaction == "redacted");
        bridge.Requests.ShouldHaveSingleItem().ShouldBe(("tenant-a", "folder-a"));
        result.Freshness.ReadConsistency.ShouldBe("eventually_consistent");
    }

    [Fact]
    public async Task UnavailableBridgeShouldReturnReadModelUnavailable()
    {
        StubBridge bridge = new([], isAvailable: false);
        FolderIndexingStatusQueryHandler handler = Handler(bridge);

        FolderIndexingStatusQueryResult result = await handler.HandleAsync(Query(), TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderIndexingStatusResultCode.ReadModelUnavailable);
        result.Items.ShouldBeEmpty();
        result.Freshness.Stale.ShouldBeTrue();
        bridge.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task ThrowingBridgeShouldReturnReadModelUnavailable()
    {
        FolderIndexingStatusQueryHandler handler = Handler(new ThrowingBridge());

        FolderIndexingStatusQueryResult result = await handler.HandleAsync(Query(), TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderIndexingStatusResultCode.ReadModelUnavailable);
        result.Items.ShouldBeEmpty();
        result.Freshness.Stale.ShouldBeTrue();
    }

    [Fact]
    public async Task TruncationShouldPrioritizeFailuresBeforeKeyOrder()
    {
        List<SemanticIndexingBridgeEntry> entries =
        [
            .. Enumerable.Range(0, 500)
                .Select(i => Entry($"fv-{i:D3}", SemanticIndexingBridgeStatus.Indexed)),
            Entry("fv-critical", SemanticIndexingBridgeStatus.Failed),
        ];
        FolderIndexingStatusQueryHandler handler = Handler(new StubBridge(entries));

        FolderIndexingStatusQueryResult result = await handler.HandleAsync(Query(), TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderIndexingStatusResultCode.Allowed);
        result.IsTruncated.ShouldBeTrue();
        result.Items.Count.ShouldBe(500);
        result.Items.ShouldContain(i => i.FileVersionReference == "fv-critical" && i.IndexingStatus == "failed");
    }

    [Fact]
    public async Task UnsafeReasonCodeShouldBeScrubbed()
    {
        FolderIndexingStatusQueryHandler handler = Handler(new StubBridge(
        [
            Entry("fv-1", SemanticIndexingBridgeStatus.Failed, reasonCode: "<script>alert(1)</script>"),
        ]));

        FolderIndexingStatusQueryResult result = await handler.HandleAsync(Query(), TestContext.Current.CancellationToken);

        FolderIndexingStatusItem item = result.Items.ShouldHaveSingleItem();
        item.ReasonCode.ShouldBe("unknown");
    }

    [Fact]
    public async Task ResultShouldBeMetadataOnlyWithNoPathOrSnippetOrSourceUri()
    {
        FolderIndexingStatusQueryHandler handler = Handler(new StubBridge(
        [
            Entry("fv-1", SemanticIndexingBridgeStatus.Indexed, pathPolicyClass: "tenant_secret_document"),
        ]));

        FolderIndexingStatusQueryResult result = await handler.HandleAsync(Query(), TestContext.Current.CancellationToken);

        string serialized = JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("folders://", Case.Sensitive);
        serialized.ShouldNotContain("snippet", Case.Insensitive);
        serialized.ShouldNotContain("sourceUri", Case.Insensitive);
        serialized.ShouldNotContain("normalizedPath", Case.Insensitive);
    }

    [Fact]
    public async Task EventStoreBridgeShouldSurfaceActiveAndBoundedRecentTombstonedStatusesAfterManyRemovals()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStore readModelStore = new();
        EventStoreSemanticIndexingBridgeStore bridge = new(readModelStore);
        long sequence = 0;

        WorkspaceFileMutationAccepted activeIndexed = FileMutation("active-indexed", "op-active-1", "sha256:active-1");
        WorkspaceFileMutationAccepted activeFailed = FileMutation("active-failed", "op-active-2", "sha256:active-2");
        SemanticIndexingFileVersionIdentity indexedIdentity = SemanticIndexingFileVersionIdentity.From(activeIndexed);
        SemanticIndexingFileVersionIdentity failedIdentity = SemanticIndexingFileVersionIdentity.From(activeFailed);

        await bridge.ApplyFolderEventsAsync(
            [
                new FolderProjectionEnvelope("tenant-a", ++sequence, activeIndexed),
                new FolderProjectionEnvelope("tenant-a", ++sequence, activeFailed),
            ],
            cancellationToken);
        await bridge.RecordIndexingResultAsync(
            new SemanticIndexingResultUpdate(
                indexedIdentity,
                SemanticIndexingBridgeStatus.Indexed,
                "memories_accepted",
                retryable: false,
                "corr-idx",
                "task-idx",
                "folders://tenant-a/published-idx",
                "fp-idx",
                Now),
            cancellationToken);
        await bridge.RecordIndexingResultAsync(
            new SemanticIndexingResultUpdate(
                failedIdentity,
                SemanticIndexingBridgeStatus.Failed,
                "memories_rejected",
                retryable: true,
                "corr-fail",
                "task-fail",
                null,
                "fp-fail",
                Now),
            cancellationToken);

        int removedCount = EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys + 20;
        SemanticIndexingFileVersionIdentity? lastRemoved = null;
        for (int i = 0; i < removedCount; i++)
        {
            WorkspaceFileMutationAccepted add = FileMutation($"removed-{i:D3}", $"op-rem-add-{i:D3}", $"sha256:rem-{i:D3}");
            WorkspaceFileMutationAccepted remove = FileMutation($"removed-{i:D3}", $"op-rem-del-{i:D3}", contentHashReference: null, fileOperationKind: "remove");
            lastRemoved = SemanticIndexingFileVersionIdentity.From(add);
            await bridge.ApplyFolderEventsAsync(
                [
                    new FolderProjectionEnvelope("tenant-a", ++sequence, add),
                    new FolderProjectionEnvelope("tenant-a", ++sequence, remove),
                ],
                cancellationToken);
        }

        FolderIndexingStatusQueryHandler handler = Handler(bridge);
        FolderIndexingStatusQueryResult result = await handler.HandleAsync(Query(), cancellationToken);

        result.Code.ShouldBe(FolderIndexingStatusResultCode.Allowed);
        result.IsTruncated.ShouldBeTrue();
        result.Items.Count.ShouldBe(2 + EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);
        result.Items.ShouldContain(item => item.FileVersionReference == failedIdentity.FileVersionId && item.IndexingStatus == "failed");
        result.Items.ShouldContain(item => item.FileVersionReference == indexedIdentity.FileVersionId && item.IndexingStatus == "indexed");
        result.Items.ShouldContain(item => item.FileVersionReference == lastRemoved!.FileVersionId && item.IndexingStatus == "tombstoned");
        result.Items.Count(static item => item.IndexingStatus == "tombstoned")
            .ShouldBe(EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EvictedTombstoneListingMetadataShouldSurfaceAsTruncatedEvenWithinMaxItems(bool hasEvictedTombstones)
    {
        StubBridge bridge = new(
        [
            Entry("fv-1", SemanticIndexingBridgeStatus.Indexed),
            Entry("fv-2", SemanticIndexingBridgeStatus.Tombstoned),
        ],
        hasEvictedTombstones: hasEvictedTombstones);
        FolderIndexingStatusQueryHandler handler = Handler(bridge);

        FolderIndexingStatusQueryResult result = await handler.HandleAsync(Query(), TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderIndexingStatusResultCode.Allowed);
        result.Items.Count.ShouldBe(2);
        result.IsTruncated.ShouldBe(hasEvictedTombstones);
        bridge.Requests.ShouldHaveSingleItem().ShouldBe(("tenant-a", "folder-a"));
    }

    private static WorkspaceFileMutationAccepted FileMutation(
        string pathMetadataDigest,
        string operationId,
        string? contentHashReference,
        string fileOperationKind = "add")
        => new(
            "tenant-a",
            "org-a",
            "folder-a",
            "workspace-a",
            FolderWorkspaceLifecycleEvent.FileMutated,
            operationId,
            fileOperationKind,
            fileOperationKind == "remove" ? "metadataOnlyRemoval" : "PutFileInline",
            "tenant_sensitive_document",
            pathMetadataDigest,
            contentHashReference,
            fileOperationKind == "remove" ? null : 64,
            fileOperationKind == "remove" ? null : "text/plain",
            fileOperationKind == "remove" ? null : "inline_decoded",
            fileOperationKind == "remove" ? null : 64,
            "user-a",
            $"corr-{operationId}",
            $"task-{operationId}",
            $"idemp-{operationId}",
            $"fp-{operationId}",
            Now);

    private static FolderIndexingStatusQueryHandler Handler(
        ISemanticIndexingBridgeReadModel bridge,
        IFolderTenantAccessProjectionStore? tenantStore = null)
    {
        FixedUtcClock clock = new(Now);
        LayeredFolderAuthorizationService authorization = new(
            new TenantAccessAuthorizer(
                tenantStore ?? new CountingTenantAccessProjectionStore(TenantProjection(principals: ["user-a"])),
                clock,
                new TenantAccessOptions()),
            new RecordingFolderPermissionEvidenceProvider(
                FolderPermissionEvidenceResult.Allowed("permission_watermark_v1", organizationId: "org-a")),
            new RecordingEventStoreAuthorizationValidator(EventStoreAuthorizationValidationResult.Allowed("validator_watermark_v1")),
            new RecordingDaprPolicyEvidenceProvider(DaprPolicyEvidenceResult.Allowed("folders", "dapr_policy_v1")),
            clock);

        return new FolderIndexingStatusQueryHandler(authorization, bridge, clock);
    }

    private static FolderIndexingStatusQuery Query(
        string? folderId = "folder-a",
        string? tenantId = "tenant-a",
        string? principalId = "user-a")
        => new(
            folderId,
            tenantId,
            principalId,
            EventStoreClaimTransformEvidence.Allowed(tenantId, principalId, [ContextSearchQueryHandler.ActionToken]),
            "correlation-a",
            "task-a",
            ClientControlledTenantValues: null,
            ClientControlledPrincipalValues: null);

    private static SemanticIndexingBridgeEntry Entry(
        string fileVersionId,
        SemanticIndexingBridgeStatus status,
        string? pathPolicyClass = "tenant_sensitive_document",
        string reasonCode = "memories_accepted")
        => new(
            new SemanticIndexingFileVersionIdentity(
                "tenant-a",
                "org-a",
                "folder-a",
                "workspace-a",
                "op-a",
                "digest-" + fileVersionId,
                fileVersionId,
                "hash-" + fileVersionId,
                $"folders://tenant-a/organizations/org-a/folders/folder-a/workspaces/workspace-a/file-versions/{fileVersionId}"),
            status,
            reasonCode,
            retryable: false,
            "correlation-a",
            "task-a",
            Now,
            new SemanticIndexingEvidence(pathPolicyClass: pathPolicyClass));

    private static FolderTenantAccessProjection TenantProjection(string tenantId = "tenant-a", params string[] principals)
        => new()
        {
            TenantId = tenantId,
            Enabled = true,
            Principals = principals.ToDictionary(
                static principal => principal,
                static principal => new FolderTenantPrincipalEvidence(principal, "Member"),
                StringComparer.Ordinal),
            Watermark = 7,
            LastEventTimestamp = Now.AddMinutes(-1),
            ProjectionWatermark = "tenant_watermark_v1",
        };

    private sealed class StubBridge(
        IReadOnlyList<SemanticIndexingBridgeEntry> entries,
        bool isAvailable = true,
        bool hasEvictedTombstones = false) : ISemanticIndexingBridgeReadModel
    {
        public List<(string Tenant, string Folder)> Requests { get; } = [];

        public bool IsAvailable => isAvailable;

        public Task<SemanticIndexingBridgeEntry?> GetFileVersionAsync(
            SemanticIndexingFileVersionIdentity identity,
            CancellationToken cancellationToken = default)
            => Task.FromResult(entries.FirstOrDefault(e => e.Identity.ReadModelKey == identity.ReadModelKey));

        public Task<SemanticIndexingBridgeEntry?> GetFileVersionByIdAsync(
            string managedTenantId,
            string folderId,
            string fileVersionId,
            CancellationToken cancellationToken = default)
            => Task.FromResult(entries.FirstOrDefault(e =>
                string.Equals(e.Identity.ManagedTenantId, managedTenantId, StringComparison.Ordinal)
                && string.Equals(e.Identity.FolderId, folderId, StringComparison.Ordinal)
                && string.Equals(e.Identity.FileVersionId, fileVersionId, StringComparison.Ordinal)));

        public Task<IReadOnlyList<SemanticIndexingBridgeEntry>> ListFolderAsync(
            string managedTenantId,
            string folderId,
            CancellationToken cancellationToken = default)
        {
            Requests.Add((managedTenantId, folderId));
            return Task.FromResult(entries);
        }

        public Task<SemanticIndexingBridgeFolderListing> ListFolderWithMetadataAsync(
            string managedTenantId,
            string folderId,
            CancellationToken cancellationToken = default)
        {
            Requests.Add((managedTenantId, folderId));
            return Task.FromResult(new SemanticIndexingBridgeFolderListing(entries, hasEvictedTombstones));
        }
    }

    private sealed class ThrowingBridge : ISemanticIndexingBridgeReadModel
    {
        public bool IsAvailable => true;

        public Task<SemanticIndexingBridgeEntry?> GetFileVersionAsync(
            SemanticIndexingFileVersionIdentity identity,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("bridge unavailable");

        public Task<SemanticIndexingBridgeEntry?> GetFileVersionByIdAsync(
            string managedTenantId,
            string folderId,
            string fileVersionId,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("bridge unavailable");

        public Task<IReadOnlyList<SemanticIndexingBridgeEntry>> ListFolderAsync(
            string managedTenantId,
            string folderId,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("bridge unavailable");
    }
}
