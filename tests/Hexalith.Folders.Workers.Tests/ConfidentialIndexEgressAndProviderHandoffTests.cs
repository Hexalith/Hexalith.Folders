using System.Text;

using Dapr.Client;

using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Projections.FolderList;
using Hexalith.Folders.Projections.SemanticIndexing;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Providers.RateLimiting;
using Hexalith.Folders.Testing.Time;
using Hexalith.Folders.Tests.Shared.AuditLeakage;
using Hexalith.Folders.Workers.RepositoryProvisioning;
using Hexalith.Folders.Workers.SemanticIndexing;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using SearchIndexEntryRemoved = Hexalith.Memories.Contracts.V1.SearchIndexEntryRemoved;

using Shouldly;

using Xunit;

#pragma warning disable xUnit1051

namespace Hexalith.Folders.Workers.Tests;

/// <summary>
/// Story 12.7-E — verifies worker-side fail-closed confidential provider provisioning handoff,
/// strict Memories single-segment cleartext rejection, and <c>RemoveFileVersionAsync</c>
/// identifier validation before durable writes or Memories CloudEvent publish.
/// </summary>
public sealed class ConfidentialIndexEgressAndProviderHandoffTests
{
    private const string TenantId = "tenant-a";
    private const string OrganizationId = "org-a";
    private const string FolderId = "folder-a";
    private const string WorkspaceId = "workspace-a";
    private const string FileVersionId = "fv-12-7-e";
    private const string ValidToken = "pd8_v1_0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly string ValidBareSha256 = new('a', 64);
    private static readonly string ValidPathMetaSha256 = "pathmeta_" + new string('b', 64);
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Verifies that cleartext-required repository provisioning fails closed before provider resolution or EventStore writes.
    /// </summary>
    /// <param name="providerFamily">The target provider family.</param>
    [Theory]
    [InlineData(ProviderConfidentialCapabilityCatalog.GitHubProviderFamily)]
    [InlineData(ProviderConfidentialCapabilityCatalog.ForgejoProviderFamily)]
    [InlineData("unknown-provider")]
    public async Task RepositoryProvisioningProcessManagerRejectsCleartextRequiredBeforeProviderOrEventStoreWrite(
        string providerFamily)
    {
        RecordingFolderRepository repository = SeedRequestedFolder();
        IGitProvider provider = Substitute.For<IGitProvider>();
        IProviderCapabilityResolver resolver = Substitute.For<IProviderCapabilityResolver>();
        resolver.ResolveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(provider);

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"Folders:Confidentiality:Tenants:{TenantId}:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.RepositoryName,
                [$"Folders:Confidentiality:Tenants:{TenantId}:ConfidentialFields:1"] = ConfidentialOperationalFieldCatalog.BranchRef,
            })
            .Build();

        WorkersConfidentialOperationPolicySource policySource = new(configuration);
        ProviderConfidentialCapabilityCatalog classifier = new();
        RepositoryProvisioningProcessManager manager = new(
            repository,
            resolver,
            new FixedTimeProvider(Now),
            policySource,
            classifier);

        int eventsBefore = repository.EventsAppended;

        RepositoryProvisioningResult result = await manager.HandleAsync(
            CreateRequestedEvent(),
            CreateProvisioningContext(providerFamily),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.Failed);
        result.ReasonCode.ShouldBe(ConfidentialOperationEvaluationResult.ConfidentialOperationNotDurableReasonCode);
        result.AppendOutcome.ShouldBeNull();

        await resolver.DidNotReceiveWithAnyArgs().ResolveAsync(default!, default!, default).ConfigureAwait(true);
        await provider.DidNotReceiveWithAnyArgs().CreateRepositoryAsync(default!, default).ConfigureAwait(true);
        repository.EventsAppended.ShouldBe(eventsBefore);
    }

    [Fact]
    public async Task ProvisioningQuotaDenialDoesNotResolveOrAppend()
    {
        const string family = ProviderConfidentialCapabilityCatalog.ForgejoProviderFamily;
        var repository = SeedRequestedFolder();
        int before = repository.EventsAppended;
        var resolver = Substitute.For<IProviderCapabilityResolver>();
        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton<IFolderRepository>(repository);
        services.AddSingleton(resolver);
        services.AddFoldersRepositoryProvisioningWorkers();
        using var provider = services.BuildServiceProvider();
        var limiter = provider.GetRequiredService<IProviderRateLimiter>();
        limiter.TryReserve(TenantId, family, limiter.BurstLimit).ShouldBeTrue();

        var result = await provider.GetRequiredService<RepositoryProvisioningProcessManager>()
            .HandleAsync(CreateRequestedEvent(), CreateProvisioningContext(family), TestContext.Current.CancellationToken);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.ProviderUnavailable);
        result.ReasonCode.ShouldBe("provider_rate_limited");
        result.AppendOutcome.ShouldBeNull();
        await resolver.DidNotReceiveWithAnyArgs().ResolveAsync(default!, default!, default);
        repository.EventsAppended.ShouldBe(before);
    }

    /// <summary>
    /// Verifies that Workers DI registration enforces confidential capability checks and admits only verified opaque-handle overrides.
    /// </summary>
    [Fact]
    public async Task RepositoryProvisioningDiRegistrationEnforcesConfidentialPolicyAndAdmitsVerifiedOpaqueOverride()
    {
        RecordingFolderRepository repository = SeedRequestedFolder();
        IGitProvider provider = Substitute.For<IGitProvider>();
        provider.CreateRepositoryAsync(Arg.Any<ProviderRepositoryCreationRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => ProviderRepositoryCreationResult.Success(
                call.Arg<ProviderRepositoryCreationRequest>(),
                equivalentExisting: false,
                safeTargetFingerprint: "target-opaque-1",
                canonicalRepositoryId: "repo-opaque-1"));

        IProviderCapabilityResolver resolver = Substitute.For<IProviderCapabilityResolver>();
        resolver.ResolveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(provider);

        // 1. Default DI wiring fails closed on invalid confidential policy configuration.
        ServiceCollection invalidServices = new();
        invalidServices.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:WorkspaceFilePolicy:ProtectionMode"] = "corrupted_mode_value",
            })
            .Build());
        invalidServices.AddSingleton<IFolderRepository>(repository);
        invalidServices.AddSingleton(resolver);
        invalidServices.AddFoldersRepositoryProvisioningWorkers();

        using (ServiceProvider sp = invalidServices.BuildServiceProvider())
        {
            RepositoryProvisioningProcessManager manager = sp.GetRequiredService<RepositoryProvisioningProcessManager>();
            RepositoryProvisioningResult rejected = await manager.HandleAsync(
                CreateRequestedEvent(),
                CreateProvisioningContext(ProviderConfidentialCapabilityCatalog.ForgejoProviderFamily),
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            rejected.Code.ShouldBe(RepositoryProvisioningResultCode.Failed);
            rejected.ReasonCode.ShouldBe(ConfidentialOperationEvaluationResult.ConfidentialOperationNotDurableReasonCode);
            rejected.AppendOutcome.ShouldBeNull();
            await provider.DidNotReceiveWithAnyArgs().CreateRepositoryAsync(default!, default).ConfigureAwait(true);
        }

        // 2. Verified opaque-handle override admits provisioning cleanly.
        IConfiguration validConfidentialConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"Folders:Confidentiality:Tenants:{TenantId}:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.RepositoryName,
                [$"Folders:Confidentiality:Tenants:{TenantId}:ConfidentialFields:1"] = ConfidentialOperationalFieldCatalog.BranchRef,
            })
            .Build();
        ProviderConfidentialCapabilityCatalog opaqueCatalog = new(
        [
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.ForgejoProviderFamily,
                ProviderOperationCatalog.RepositoryCreation,
                ConfidentialOperationalFieldCatalog.RepositoryName,
                ConfidentialOperationLocalPersistenceCheck.None,
                "verified_opaque"),
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.ForgejoProviderFamily,
                ProviderOperationCatalog.RepositoryCreation,
                ConfidentialOperationalFieldCatalog.BranchRef,
                ConfidentialOperationLocalPersistenceCheck.None,
                "verified_opaque"),
        ]);

        RepositoryProvisioningProcessManager opaqueManager = new(
            repository,
            resolver,
            new FixedTimeProvider(Now),
            new WorkersConfidentialOperationPolicySource(validConfidentialConfig),
            opaqueCatalog);

        RepositoryProvisioningResult admitted = await opaqueManager.HandleAsync(
            CreateRequestedEvent(),
            CreateProvisioningContext(ProviderConfidentialCapabilityCatalog.ForgejoProviderFamily),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        admitted.Code.ShouldBe(RepositoryProvisioningResultCode.Bound);
        await provider.Received(1).CreateRepositoryAsync(Arg.Any<ProviderRepositoryCreationRequest>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    /// <summary>
    /// Verifies that single-segment cleartext filenames are blocked by both the semantic indexing process manager and policy evaluator.
    /// </summary>
    /// <param name="unsafeSingleSegment">The unsafe single-segment cleartext value.</param>
    [Theory]
    [InlineData("secret.env")]
    [InlineData("synthetic-repository-name")]
    [InlineData("passwords.txt")]
    [InlineData("path-digest-a")]
    [InlineData("gggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggg")]
    [InlineData("pathmeta_not64hex")]
    public async Task SingleSegmentCleartextFilenamesBlockedInProcessManagerAndPolicyEvaluator(string unsafeSingleSegment)
    {
        // 1. SemanticIndexingProcessManager must block before durable bridge persistence or Memories publish.
        InMemorySemanticIndexingBridgeStore bridgeStore = new();
        ISemanticIndexingPolicyEvaluator policyEvaluator = Substitute.For<ISemanticIndexingPolicyEvaluator>();
        ISemanticIndexingContentMaterializer materializer = Substitute.For<ISemanticIndexingContentMaterializer>();
        ISemanticIndexingPort port = Substitute.For<ISemanticIndexingPort>();

        SemanticIndexingProcessManager manager = new(
            bridgeStore,
            policyEvaluator,
            materializer,
            port,
            new FixedTimeProvider(Now));

        FolderProjectionEnvelope envelope = new(
            TenantId,
            Sequence: 1,
            Event: CreateFileMutation(unsafeSingleSegment));

        IReadOnlyList<SemanticIndexingBridgeEntry> recorded = await manager
            .ProcessFolderEventsAsync([envelope], TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        recorded.ShouldBeEmpty();
        (await bridgeStore.ListFolderAsync(TenantId, FolderId, TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeEmpty();
        await port.DidNotReceiveWithAnyArgs().IndexFileVersionAsync(default!, default).ConfigureAwait(true);

        // 2. FailClosedSemanticIndexingPolicyEvaluator must also reject single-segment cleartext directly.
        InMemoryFolderTenantAccessProjectionStore tenantStore = await CreateEnabledTenantStoreAsync().ConfigureAwait(true);
        FailClosedSemanticIndexingPolicyEvaluator evaluator = new(tenantStore, new AllowingPermissionProvider(OrganizationId));

        SemanticIndexingPolicyEvaluationResult evaluated = await evaluator
            .EvaluateAsync(CreateBridgeEntry(unsafeSingleSegment), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        evaluated.IsAllowed.ShouldBeFalse();
        evaluated.Status.ShouldBe(SemanticIndexingPolicyEvaluationStatus.Skipped);
        evaluated.ReasonCode.ShouldBe("path_evidence_unsafe");
        evaluated.Retryable.ShouldBeFalse();
    }

    /// <summary>
    /// Verifies that the policy evaluator accepts validated canonical PD8 tokens and strict SHA-256 digests.
    /// </summary>
    [Fact]
    public async Task PolicyEvaluatorAcceptsCanonicalPd8TokenAndStrictSha256Digests()
    {
        InMemoryFolderTenantAccessProjectionStore tenantStore = await CreateEnabledTenantStoreAsync().ConfigureAwait(true);
        FailClosedSemanticIndexingPolicyEvaluator evaluator = new(tenantStore, new AllowingPermissionProvider(OrganizationId));

        foreach (string validDigest in new[] { ValidToken, ValidBareSha256, ValidPathMetaSha256 })
        {
            SemanticIndexingPolicyEvaluationResult result = await evaluator
                .EvaluateAsync(CreateBridgeEntry(validDigest), TestContext.Current.CancellationToken)
                .ConfigureAwait(true);

            result.IsAllowed.ShouldBeTrue();
        }
    }

    /// <summary>
    /// Verifies that <see cref="MemoriesSemanticIndexingPort.RemoveFileVersionAsync"/> rejects unsafe identifiers,
    /// system/cross-tenant URIs, userinfo/query/fragment/non-default-port URIs, and percent-encoded or dot traversal before publish.
    /// </summary>
    /// <param name="managedTenantId">The managed tenant identifier.</param>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="folderId">The folder identifier.</param>
    /// <param name="fileVersionId">The file version identifier.</param>
    /// <param name="indexedEventId">The source event identifier URI.</param>
    /// <param name="correlationId">The correlation identifier.</param>
    /// <param name="taskId">The task identifier.</param>
    [Theory]
    [InlineData("system", OrganizationId, FolderId, FileVersionId, "folders://tenant-a/organizations/org-a/folders/folder-a/versions/fv-1", "corr-1", "task-1")]
    [InlineData("tenant/a", OrganizationId, FolderId, FileVersionId, "folders://tenant-a/organizations/org-a/folders/folder-a/versions/fv-1", "corr-1", "task-1")]
    [InlineData(TenantId, OrganizationId, "folder/../escape", FileVersionId, "folders://tenant-a/organizations/org-a/folders/folder-a/versions/fv-1", "corr-1", "task-1")]
    [InlineData(TenantId, OrganizationId, FolderId, "secret/path.txt", "folders://tenant-a/organizations/org-a/folders/folder-a/versions/fv-1", "corr-1", "task-1")]
    [InlineData(TenantId, OrganizationId, FolderId, FileVersionId, "file:///etc/passwd", "corr-1", "task-1")]
    [InlineData(TenantId, OrganizationId, FolderId, FileVersionId, "https://github.com/acme/synthetic-repository-name", "corr-1", "task-1")]
    [InlineData(TenantId, OrganizationId, FolderId, FileVersionId, "folders://system/organizations/org-a/folders/folder-a/versions/fv-1", "corr-1", "task-1")]
    [InlineData(TenantId, OrganizationId, FolderId, FileVersionId, "folders://tenant-other/organizations/org-a/folders/folder-a/versions/fv-1", "corr-1", "task-1")]
    [InlineData(TenantId, OrganizationId, FolderId, FileVersionId, "folders://user@tenant-a/organizations/org-a/folders/folder-a/versions/fv-1", "corr-1", "task-1")]
    [InlineData(TenantId, OrganizationId, FolderId, FileVersionId, "folders://tenant-a/organizations/org-a/folders/folder-a/versions/fv-1?leak=1", "corr-1", "task-1")]
    [InlineData(TenantId, OrganizationId, FolderId, FileVersionId, "folders://tenant-a/organizations/org-a/folders/folder-a/versions/fv-1#frag", "corr-1", "task-1")]
    [InlineData(TenantId, OrganizationId, FolderId, FileVersionId, "folders://tenant-a:8080/organizations/org-a/folders/folder-a/versions/fv-1", "corr-1", "task-1")]
    [InlineData(TenantId, OrganizationId, FolderId, FileVersionId, "folders://tenant-a/%2e%2e/secret.env", "corr-1", "task-1")]
    [InlineData(TenantId, OrganizationId, FolderId, FileVersionId, "folders://tenant-a/./organizations/org-a", "corr-1", "task-1")]
    [InlineData(TenantId, OrganizationId, FolderId, FileVersionId, "folders://tenant-a/../../secret.env", "corr-1", "task-1")]
    [InlineData(TenantId, OrganizationId, FolderId, FileVersionId, "folders://tenant-a/organizations/org-a/folders/folder-a/versions/fv-1", "Bearer synthetic-secret", "task-1")]
    [InlineData(TenantId, OrganizationId, FolderId, FileVersionId, "folders://tenant-a/organizations/org-a/folders/folder-a/versions/fv-1", "corr-1", "ghp_0123456789abcdefghijklmnopqrstuvwxyz")]
    public async Task RemoveFileVersionAsyncBlocksUnsafeIdentifiersBeforeMemoriesPublish(
        string managedTenantId,
        string organizationId,
        string folderId,
        string fileVersionId,
        string indexedEventId,
        string correlationId,
        string taskId)
    {
        DaprClient daprClient = Substitute.For<DaprClient>();
        MemoriesSemanticIndexingPort port = new(daprClient);

        SemanticIndexingRemovalRequest request = new(
            managedTenantId,
            organizationId,
            folderId,
            fileVersionId,
            indexedEventId,
            correlationId,
            taskId);

        SemanticIndexingResult result = await port
            .RemoveFileVersionAsync(request, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        result.Status.ShouldBe(SemanticIndexingStatus.Failed);
        result.ReasonCode.ShouldBe("confidential_egress_blocked");
        result.Retryable.ShouldBeFalse();
        await daprClient.DidNotReceiveWithAnyArgs().PublishEventAsync<SearchIndexEntryRemoved>(
            default!, default!, default!, default(Dictionary<string, string>)!, default).ConfigureAwait(true);
    }

    /// <summary>Unsafe diagnostic identifiers must never reach an indexing subscription.</summary>
    [Fact]
    public async Task RemovalBlocksEntireLeakageCorpusBeforeDaprPublish()
    {
        DaprClient daprClient = Substitute.For<DaprClient>();
        MemoriesSemanticIndexingPort port = new(daprClient);
        string validEventId = $"folders://{TenantId}/organizations/{OrganizationId}/folders/{FolderId}/workspaces/{WorkspaceId}/file-versions/{FileVersionId}";
        foreach (AuditLeakageSample sample in AuditLeakageCorpus.Samples)
        {
            foreach (string value in new[] { sample.Value, Convert.ToBase64String(Encoding.UTF8.GetBytes(sample.Value)) })
            {
                SemanticIndexingResult result = await port.RemoveFileVersionAsync(
                    new SemanticIndexingRemovalRequest(TenantId, OrganizationId, FolderId, FileVersionId, validEventId, value, "task-1"),
                    TestContext.Current.CancellationToken).ConfigureAwait(true);
                result.Status.ShouldBe(SemanticIndexingStatus.Failed, sample.Id);
            }
        }

        foreach (string value in UntrustedContentSamples.Values)
        {
            SemanticIndexingResult result = await port.RemoveFileVersionAsync(
                new SemanticIndexingRemovalRequest(TenantId, OrganizationId, FolderId, FileVersionId, validEventId, value, "task-1"),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            result.Status.ShouldBe(SemanticIndexingStatus.Failed);
        }

        daprClient.ReceivedCalls().Any().ShouldBeFalse();
    }

    /// <summary>
    /// Verifies that <see cref="MemoriesSemanticIndexingPort.RemoveFileVersionAsync"/> publishes when all identifiers and the tenant-bound URI are valid.
    /// </summary>
    [Fact]
    public async Task RemoveFileVersionAsyncPublishesWhenAllIdentifiersAndFoldersUriAreValid()
    {
        DaprClient daprClient = Substitute.For<DaprClient>();
        MemoriesSemanticIndexingPort port = new(daprClient);
        string validEventId = $"folders://{TenantId}/organizations/{OrganizationId}/folders/{FolderId}/workspaces/{WorkspaceId}/file-versions/{FileVersionId}";

        SemanticIndexingResult result = await port.RemoveFileVersionAsync(
            new SemanticIndexingRemovalRequest(TenantId, OrganizationId, FolderId, FileVersionId, validEventId, "corr-1", "task-1"),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.Status.ShouldBe(SemanticIndexingStatus.Accepted);
        result.PublishedEventId.ShouldBe(validEventId);
        await daprClient.Received(1).PublishEventAsync(
            FoldersSemanticIndexingDefaults.PubSubName,
            FoldersSemanticIndexingDefaults.EventsTopicName,
            Arg.Is<SearchIndexEntryRemoved>(removed =>
                removed.TenantId == FoldersSemanticIndexingDefaults.IndexTenant
                && removed.AggregateId == $"{TenantId}/{OrganizationId}/{FolderId}/{FileVersionId}"),
            Arg.Is<Dictionary<string, string>>(meta => meta["cloudevent.id"] == validEventId),
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private static RecordingFolderRepository SeedRequestedFolder()
    {
        RecordingFolderRepository repository = new();
        FolderStreamName stream = repository.CreateStreamName(TenantId, FolderId);
        repository.Seed(
            stream,
            [
                new FolderCreated(
                    TenantId,
                    OrganizationId,
                    FolderId,
                    "Folder A",
                    null,
                    null,
                    [],
                    FolderLifecycleState.Active,
                    FolderRepositoryBindingState.Unbound,
                    "user-1",
                    "corr-create",
                    "task-create",
                    "idem-create",
                    "fp-create",
                    Now.AddMinutes(-5)),
                CreateRequestedEvent(),
            ]);
        return repository;
    }

    private static RepositoryBindingRequested CreateRequestedEvent()
        => new(
            TenantId,
            OrganizationId,
            FolderId,
            "binding-a",
            "provider-binding-a",
            "profile-a",
            "policy-a",
            "user-1",
            "corr-prov",
            "task-prov",
            "idem-prov",
            "fp-prov",
            Now.AddMinutes(-1));

    private static RepositoryProvisioningContext CreateProvisioningContext(string providerFamily)
        => new(
            TenantId,
            OrganizationId,
            "provider-binding-a",
            "cred-ref-1",
            providerFamily,
            "provider-key-1",
            new ProviderTargetEvidence(
                Product: providerFamily,
                ProductVersion: "rest-v1",
                ApiSurfaceVersion: "2022-11-28",
                EvidenceVersion: "target-v1",
                IsStale: false,
                ObservedAt: Now,
                Metadata: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["safe_target_fingerprint"] = "safe-target-a",
                    ["operation_scope"] = ProviderOperationCatalog.RepositoryCreation,
                }),
            [ProviderCredentialMode.AppInstallationReference],
            new ProviderAuthorizationEvidenceSnapshot("authz-fp-1", Now, "fresh"),
            new ProviderIdempotencyAdmission(ProviderIdempotencyDisposition.Execute, "fp-prov"));

    private static WorkspaceFileMutationAccepted CreateFileMutation(string pathMetadataDigest)
        => new(
            TenantId,
            OrganizationId,
            FolderId,
            WorkspaceId,
            FolderWorkspaceLifecycleEvent.FileMutated,
            "op-1",
            "add",
            "PutFileInline",
            "content_allowed",
            pathMetadataDigest,
            "hashref_" + new string('a', 64),
            128,
            "text/plain",
            "inline_decoded",
            128,
            "user-1",
            "corr-1",
            "task-1",
            "idem-1",
            "fp-1",
            Now);

    private static SemanticIndexingBridgeEntry CreateBridgeEntry(string pathMetadataDigest)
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
            Now,
            new SemanticIndexingEvidence(
                pathPolicyClass: "content_allowed",
                byteLength: 128,
                mediaType: "text/plain",
                actorPrincipalId: "user-1",
                authorizationActionToken: "mutate_files"));
    }

    private static async Task<InMemoryFolderTenantAccessProjectionStore> CreateEnabledTenantStoreAsync()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(
            new FolderTenantAccessProjection
            {
                TenantId = TenantId,
                Enabled = true,
                Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
                {
                    ["user-1"] = new FolderTenantPrincipalEvidence("user-1", "Member"),
                },
                Watermark = 1,
                LastEventTimestamp = Now,
                ProjectionWatermark = "wm-1",
            },
            TestContext.Current.CancellationToken).ConfigureAwait(false);
        return store;
    }

    private sealed class AllowingPermissionProvider(string organizationId) : IFolderPermissionEvidenceProvider
    {
        public Task<FolderPermissionEvidenceResult> GetEvidenceAsync(
            FolderPermissionEvidenceRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(FolderPermissionEvidenceResult.Allowed("wm-1", organizationId));
    }

    private sealed class RecordingFolderRepository : IFolderRepository
    {
        private readonly Dictionary<string, FolderState> _states = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _fingerprints = new(StringComparer.Ordinal);

        public int EventsAppended { get; private set; }

        public FolderStreamName CreateStreamName(string managedTenantId, string folderId)
            => FolderStreamName.Create(managedTenantId, folderId);

        public FolderState Load(FolderStreamName streamName)
            => _states.TryGetValue(streamName.Value, out FolderState? state) ? state : FolderState.Empty;

        public FolderAppendOutcome AppendIfFingerprintAbsent(
            FolderStreamName streamName,
            string idempotencyKey,
            string fingerprint,
            IReadOnlyList<IFolderEvent> events)
        {
            string ledgerKey = $"{streamName.Value}|{idempotencyKey}";
            if (_fingerprints.TryGetValue(ledgerKey, out string? existing))
            {
                return string.Equals(existing, fingerprint, StringComparison.Ordinal)
                    ? FolderAppendOutcome.FingerprintMatched
                    : FolderAppendOutcome.FingerprintConflict;
            }

            EventsAppended += events.Count;
            _states[streamName.Value] = Load(streamName).Apply(events, streamName);
            _fingerprints[ledgerKey] = fingerprint;
            return FolderAppendOutcome.Appended;
        }

        public FolderIdempotencyLookupResult TryGetIdempotencyFingerprint(
            FolderStreamName streamName,
            string idempotencyKey,
            out string? fingerprint)
        {
            string ledgerKey = $"{streamName.Value}|{idempotencyKey}";
            return _fingerprints.TryGetValue(ledgerKey, out fingerprint)
                ? FolderIdempotencyLookupResult.Found
                : FolderIdempotencyLookupResult.Missing;
        }

        public void Seed(FolderStreamName streamName, IReadOnlyList<IFolderEvent> events)
            => _states[streamName.Value] = FolderState.Empty.Apply(events, streamName);
    }
}
