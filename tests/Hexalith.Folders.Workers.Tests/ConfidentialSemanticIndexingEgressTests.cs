using Dapr.Client;

using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.FolderList;
using Hexalith.Folders.Projections.SemanticIndexing;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Workers.SemanticIndexing;

using NSubstitute;

using SearchIndexEntryChanged = Hexalith.Memories.Contracts.V1.SearchIndexEntryChanged;

using Shouldly;

using Xunit;

#pragma warning disable xUnit1051

namespace Hexalith.Folders.Workers.Tests;

/// <summary>
/// Story 12.7-D — verifies the SemanticIndexing worker pipeline preserves canonical <c>pd8_v1_</c>
/// correlation tokens and <c>folders.disclosure = withheld</c> metadata-only attributes without leaking
/// cleartext paths, and verifies fail-closed egress guards block unsafe raw paths, URI schemes, or
/// secret patterns before Memories CloudEvent publish or bridge progression.
/// </summary>
public sealed class ConfidentialSemanticIndexingEgressTests
{
    private const string TenantId = "tenant-a";
    private const string OrganizationId = "org-a";
    private const string FolderId = "folder-a";
    private const string WorkspaceId = "workspace-a";
    private const string FileVersionId = "fv-confidential-1";
    private const string PathSentinel = "synthetic/workspace/path-metadata-only.txt";
    private const string ValidToken = "pd8_v1_0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 9, 45, 0, TimeSpan.Zero);

    [Fact]
    public async Task MaterializerPropagatesWithheldDisclosureAndCanonicalTokenWithoutRawPath()
    {
        MetadataDerivedSemanticIndexingContentMaterializer materializer = new();
        SemanticIndexingFileVersionIdentity identity = new(
            TenantId,
            OrganizationId,
            FolderId,
            WorkspaceId,
            "op-1",
            ValidToken,
            FileVersionId,
            "hashref_" + new string('a', 64),
            $"folders://{TenantId}/organizations/{OrganizationId}/folders/{FolderId}/workspaces/{WorkspaceId}/file-versions/{FileVersionId}");

        SemanticIndexingContentMaterializationResult result = await materializer.MaterializeAsync(
            new SemanticIndexingContentMaterializationRequest(
                identity,
                identity.ContentHashReference!,
                "content_allowed",
                256,
                "text/markdown",
                "inline_payload",
                256,
                "tenant_sensitive",
                "accepted_mutation_authorized",
                "corr-1",
                "task-1"),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.Status.ShouldBe(SemanticIndexingContentMaterializationStatus.Available);
        IReadOnlyDictionary<string, string> attrs = result.CuratedAttributes.ShouldNotBeNull();
        attrs[FoldersSemanticIndexingAttributes.DisclosureAttribute].ShouldBe(FoldersSemanticIndexingAttributes.DisclosureWithheld);
        attrs[FoldersSemanticIndexingAttributes.PathCorrelationTokenAttribute].ShouldBe(ValidToken);
        string curatedText = result.CuratedText.ShouldNotBeNull();
        curatedText.ShouldNotContain(PathSentinel);
        curatedText.ShouldNotContain("/");
    }

    [Fact]
    public async Task PolicyEvaluatorAcceptsCanonicalPd8TokenAndRejectsRawPathFailClosed()
    {
        InMemoryFolderTenantAccessProjectionStore tenantStore = new();
        await tenantStore.SaveAsync(
            new FolderTenantAccessProjection
            {
                TenantId = TenantId,
                Enabled = true,
                Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
                {
                    ["user-1"] = new FolderTenantPrincipalEvidence("user-1", "Member"),
                },
                Watermark = 1,
                LastEventTimestamp = T0,
                ProjectionWatermark = "wm-1",
            },
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        StubPermissionProvider permissions = new(OrganizationId);
        FailClosedSemanticIndexingPolicyEvaluator evaluator = new(tenantStore, permissions);

        // 1. Canonical pd8_v1_ token passes.
        SemanticIndexingPolicyEvaluationResult allowed = await evaluator.EvaluateAsync(
            CreateEntry(ValidToken),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        allowed.IsAllowed.ShouldBeTrue();

        // 2. Raw cleartext path is rejected at bridge identity construction before evaluation.
        _ = Should.Throw<ArgumentException>(() => CreateEntry(PathSentinel));

        // 3. Non-path unsafe digest characters still fail closed in the evaluator as Skipped("path_evidence_unsafe").
        SemanticIndexingPolicyEvaluationResult blocked = await evaluator.EvaluateAsync(
            CreateEntry("unsafe digest with spaces"),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        blocked.IsAllowed.ShouldBeFalse();
        blocked.Status.ShouldBe(SemanticIndexingPolicyEvaluationStatus.Skipped);
        blocked.ReasonCode.ShouldBe("path_evidence_unsafe");
        blocked.Retryable.ShouldBeFalse();
    }

    [Theory]
    [InlineData("synthetic/workspace/path-metadata-only.txt", "folders.contentDescriptor", "metadata-derived")]
    [InlineData("text fv-1 org-a folder-a small", FoldersSemanticIndexingAttributes.PathCorrelationTokenAttribute, "not-a-valid-pd8-token")]
    [InlineData("text fv-1 org-a folder-a small", "folders.custom", "https://github.com/acme/synthetic-repository-name")]
    [InlineData("text fv-1 org-a folder-a small", "folders.custom", "ghp_0123456789abcdefghijklmnopqrstuvwxyz")]
    public async Task MemoriesPortBlocksUnsafeCleartextOrNonTokenPayloadBeforePublish(
        string curatedText,
        string attrKey,
        string attrValue)
    {
        DaprClient daprClient = Substitute.For<DaprClient>();
        MemoriesSemanticIndexingPort port = new(daprClient);

        SemanticIndexingRequest request = new(
            TenantId,
            OrganizationId,
            FolderId,
            WorkspaceId,
            FileVersionId,
            "hashref_" + new string('a', 64),
            new SemanticIndexingSourceIdentity("folders", TenantId, $"organizations/{OrganizationId}/folders/{FolderId}/workspaces/{WorkspaceId}/file-versions/{FileVersionId}"),
            new SemanticIndexingContentDescriptor(
                "metadata-derived",
                128,
                "text/plain",
                "small",
                "text",
                curatedText,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    [FoldersSemanticIndexingAttributes.ManagedTenantIdAttribute] = TenantId,
                    [attrKey] = attrValue,
                }),
            new SemanticIndexingPolicyOutcome(true, "tenant_sensitive", "accepted_mutation_authorized"),
            "corr-egress-1",
            "task-egress-1");

        SemanticIndexingResult indexResult = await port
            .IndexFileVersionAsync(request, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        indexResult.Status.ShouldBe(SemanticIndexingStatus.Failed);
        indexResult.ReasonCode.ShouldBe("confidential_egress_blocked");
        indexResult.Retryable.ShouldBeFalse();

        // Also guard archive soft-delete re-publish path.
        SemanticIndexingArchiveRequest archiveRequest = new(
            TenantId,
            OrganizationId,
            FolderId,
            FileVersionId,
            request.Source.ToUriString(),
            curatedText,
            request.Content.CuratedAttributes,
            "corr-egress-2",
            "task-egress-2");
        SemanticIndexingResult archiveResult = await port
            .SoftDeleteFileVersionAsync(archiveRequest, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        archiveResult.Status.ShouldBe(SemanticIndexingStatus.Failed);
        archiveResult.ReasonCode.ShouldBe("confidential_egress_blocked");
        archiveResult.Retryable.ShouldBeFalse();

        await daprClient.DidNotReceiveWithAnyArgs().PublishEventAsync<SearchIndexEntryChanged>(
            default!, default!, default!, default(Dictionary<string, string>)!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task ProcessManagerBlocksUnsafeRawPathBeforeDurableBridgePersistence()
    {
        // SemanticIndexingFileVersionIdentity validation rejects raw paths, traversal, and URI payloads.
        Should.Throw<ArgumentException>(() => CreateEntry(PathSentinel));
        Should.Throw<ArgumentException>(() => CreateEntry("folder\\secret.txt"));
        Should.Throw<ArgumentException>(() => CreateEntry("..secret"));
        Should.Throw<ArgumentException>(() => CreateEntry("https://example.test/file"));
        CreateEntry(ValidToken).Identity.PathMetadataDigest.ShouldBe(ValidToken);

        // Using real InMemorySemanticIndexingBridgeStore, ProcessFolderEventsAsync must never persist a raw path!
        InMemorySemanticIndexingBridgeStore bridgeStore = new();
        ISemanticIndexingPolicyEvaluator policyEvaluator = Substitute.For<ISemanticIndexingPolicyEvaluator>();
        ISemanticIndexingContentMaterializer materializer = Substitute.For<ISemanticIndexingContentMaterializer>();
        ISemanticIndexingPort port = Substitute.For<ISemanticIndexingPort>();

        SemanticIndexingProcessManager manager = new(
            bridgeStore,
            policyEvaluator,
            materializer,
            port,
            TimeProvider.System);

        WorkspaceFileMutationAccepted unsafeMutation = new(
            TenantId,
            OrganizationId,
            FolderId,
            WorkspaceId,
            FolderWorkspaceLifecycleEvent.FileMutated,
            "op-unsafe-1",
            "add",
            "inline_small_file",
            "content_allowed",
            PathSentinel,
            "hashref_" + new string('a', 64),
            128,
            "text/plain",
            "inline_payload",
            128,
            "user-1",
            "corr-unsafe-1",
            "task-unsafe-1",
            "idem-unsafe-1",
            "fp-unsafe-1",
            T0);

        FolderProjectionEnvelope unsafeEnvelope = new(
            TenantId,
            Sequence: 1,
            Event: unsafeMutation);

        IReadOnlyList<SemanticIndexingBridgeEntry> recorded = await manager
            .ProcessFolderEventsAsync([unsafeEnvelope], TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        recorded.ShouldBeEmpty();
        IReadOnlyList<SemanticIndexingBridgeEntry> persisted = await bridgeStore
            .ListFolderAsync(TenantId, FolderId, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        persisted.ShouldBeEmpty();

        await port.DidNotReceiveWithAnyArgs().IndexFileVersionAsync(default!, default).ConfigureAwait(true);
    }

    private static SemanticIndexingBridgeEntry CreateEntry(string pathMetadataDigest)
    {
        SemanticIndexingFileVersionIdentity identity = new(
            TenantId,
            OrganizationId,
            FolderId,
            WorkspaceId,
            "op-1",
            pathMetadataDigest,
            FileVersionId,
            "hashref_" + new string('a', 64),
            $"folders://{TenantId}/organizations/{OrganizationId}/folders/{FolderId}/workspaces/{WorkspaceId}/file-versions/{FileVersionId}");
        return new SemanticIndexingBridgeEntry(
            identity,
            SemanticIndexingBridgeStatus.Stale,
            "mutation_accepted",
            retryable: false,
            "corr-1",
            "task-1",
            T0,
            new SemanticIndexingEvidence(
                pathPolicyClass: "content_allowed",
                byteLength: 128,
                mediaType: "text/plain",
                actorPrincipalId: "user-1",
                authorizationActionToken: "mutate_files"));
    }

    private sealed class StubPermissionProvider(string organizationId) : IFolderPermissionEvidenceProvider
    {
        public Task<FolderPermissionEvidenceResult> GetEvidenceAsync(
            FolderPermissionEvidenceRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(FolderPermissionEvidenceResult.Allowed("wm-1", organizationId));
    }
}
