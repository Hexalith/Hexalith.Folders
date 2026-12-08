using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.DomainService.Content;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Contracts.Projections.Audit;
using Hexalith.Folders.Contracts.Queries;
using Hexalith.Folders.EventStoreExtensions.Confidentiality;
using Hexalith.Folders.Observability;
using Hexalith.Folders.Projections.OperationalStatus;
using Hexalith.Folders.Projections.SemanticIndexing;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Queries.Audit;
using Hexalith.Folders.Queries.FileContext;
using Hexalith.Folders.Queries.Folders;
using Hexalith.Folders.Queries.Gateway;
using Hexalith.Folders.Queries.ProviderReadiness;
using Hexalith.Folders.Server.Authentication;
using Hexalith.Folders.Server.Authorization;
using Hexalith.Folders.Server.Confidentiality;
using Hexalith.Folders.Testing;
using Hexalith.Folders.Testing.Authentication;
using Hexalith.Folders.Testing.Providers;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Server.Tests;

/// <summary>
/// Story 12.7-D — end-to-end in-process REST -> gateway -> <c>POST /process</c> ->
/// <see cref="FolderDomainProcessor"/> -> <see cref="InMemoryFolderRepository"/> +
/// <see cref="EventStoreConfidentialAliasStore"/> proofs for the token-only event-write boundary,
/// direct <c>/process</c> bypass enforcement, emitted-event guard, double-tokenization prevention,
/// missing/expired key fail-closed behavior, diagnostic read surface withheld disclosure, and
/// non-confidential backward compatibility.
/// </summary>
public sealed class ConfidentialEventWriteBoundaryTests
{
    private const string TenantA = "tenant-a";
    private const string TenantPlain = "tenant-plain";
    private const string RepoSentinel = "synthetic-repository-name";
    private const string BranchSentinel = "synthetic/task-branch";
    private const string PathSentinel = "synthetic/workspace/path-metadata-only.txt";
    private const string CommitTitleSentinel = "Synthetic metadata-only commit title";

    private static readonly byte[] TenantKey1 = Enumerable.Range(1, 32).Select(static i => (byte)i).ToArray();
    private static readonly string TenantKey1Base64 = Convert.ToBase64String(TenantKey1);
    private static readonly string UnkeyedRepoSha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(RepoSentinel)));
    private static readonly string UnkeyedBranchSha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(BranchSentinel)));
    private static readonly string UnkeyedPathSha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(PathSentinel)));
    private static readonly string UnkeyedCommitSha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(CommitTitleSentinel)));

    [Fact]
    public async Task InProcessRestToProcessPersistsOnlyCanonicalPd8TokensAcrossBindBranchCommitAndDurableAliasStore()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryFolderRepository folderRepository = new();
        InMemoryReadModelStoreDouble readModelStore = new();
        InMemoryProviderReadinessBindingReadModel bindings = new();
        bindings.Save(CreateProviderBinding(TenantA, "binding-github", ProviderConfidentialCapabilityCatalog.GitHubProviderFamily));

        ProviderConfidentialCapabilityCatalog verifiedCatalog = CreateOpaqueGitHubCatalog();
        InProcessProcessForwardingGatewayClient inProcessGateway = new();

        CapturingTelemetryEmitter telemetry = new();
        InMemorySemanticIndexingBridgeStore bridgeStore = new();
        WebApplication app = await BuildTestAppAsync(
            inProcessGateway,
            readModelStore,
            folderRepository,
            bindings,
            verifiedCatalog,
            tenantId: TenantA,
            configureConfig: config =>
            {
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.RepositoryName;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:1"] = ConfidentialOperationalFieldCatalog.BranchRef;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:2"] = ConfidentialOperationalFieldCatalog.FilePath;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:3"] = ConfidentialOperationalFieldCatalog.CommitMessage;
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyAliasId"] = "k1";
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyBase64"] = TenantKey1Base64;
            },
            token: token,
            configureServices: services =>
            {
                services.RemoveAll<IFolderTelemetryEmitter>();
                services.AddSingleton<IFolderTelemetryEmitter>(telemetry);
                services.RemoveAll<ISemanticIndexingBridgeReadModel>();
                services.AddSingleton<ISemanticIndexingBridgeReadModel>(bridgeStore);
            }).ConfigureAwait(true);

        try
        {
            using HttpClient client = app.GetTestClient();
            inProcessGateway.Attach(client);

            string folderId = "folder_000000101";
            string workspaceId = "workspace_000000101";
            SeedCreatedFolder(folderRepository, TenantA, folderId);
            SeedFolderAcl(app.Services, TenantA, folderId);

            // 1. BindRepository with C9 repo sentinel -> tokenized before EventStore admission & verified at /process without double-tokenization.
            using (HttpRequestMessage bindReq = CreateV2Request(
                HttpMethod.Post,
                $"/api/v1/folders/{folderId}/repository-bindings",
                "idem_bind_101",
                "corr_bind_101",
                "task_bind_101",
                new
                {
                    requestSchemaVersion = "v1",
                    providerBindingRef = "binding-github",
                    externalRepositoryRef = RepoSentinel,
                    branchRefPolicy = new
                    {
                        requestSchemaVersion = "v1",
                        repositoryBindingId = "repo_binding_101",
                        policyRef = "branch_policy_101",
                        defaultRef = BranchSentinel,
                        allowedRefPatterns = new[] { BranchSentinel },
                    },
                }))
            using (HttpResponseMessage bindResp = await client.SendAsync(bindReq, token).ConfigureAwait(true))
            {
                string bindBody = await bindResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                bindResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, bindBody);
                AssertZeroSentinels(bindBody);
            }

            string boundRepositoryBindingId = folderRepository
                .Load(folderRepository.CreateStreamName(TenantA, folderId))
                .RepositoryBindingId
                .ShouldNotBeNull();

            // 2. ConfigureBranchRefPolicy with C9 branch sentinel -> tokenized before admission & verified at /process.
            using (HttpRequestMessage branchReq = CreateV2Request(
                HttpMethod.Put,
                $"/api/v1/folders/{folderId}/branch-ref-policy",
                "idem_policy_101",
                "corr_policy_101",
                "task_policy_101",
                new
                {
                    requestSchemaVersion = "v1",
                    repositoryBindingId = boundRepositoryBindingId,
                    policyRef = "branch_policy_101",
                    defaultRef = BranchSentinel,
                    allowedRefPatterns = new[] { BranchSentinel },
                    protectedRefPatterns = new[] { "synthetic/protected-branch" },
                }))
            using (HttpResponseMessage branchResp = await client.SendAsync(branchReq, token).ConfigureAwait(true))
            {
                string branchBody = await branchResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                branchResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, $"{branchBody} | LastRejection={inProcessGateway.LastRejection}");
                AssertZeroSentinels(branchBody);
            }

            // 3. Seed prepared & locked workspace, then CommitWorkspace with C9 branch + path + commit title sentinels.
            SeedPreparedLockedWorkspace(folderRepository, TenantA, folderId, workspaceId, boundRepositoryBindingId, "task_commit_101");
            using (HttpRequestMessage commitReq = CreateV2Request(
                HttpMethod.Post,
                $"/api/v1/folders/{folderId}/workspaces/{workspaceId}/commits",
                "idem_commit_101",
                "corr_commit_101",
                "task_commit_101",
                new
                {
                    requestSchemaVersion = "v1",
                    operationId = "op_commit_101",
                    taskId = "task_commit_101",
                    branchRefTarget = BranchSentinel,
                    changedPathMetadataDigest = PathSentinel,
                    authorMetadataReference = "authorref_0123456789",
                    commitMessageClassification = CommitTitleSentinel,
                    auditMetadataKeys = new[] { "operation_id" },
                }))
            using (HttpResponseMessage commitResp = await client.SendAsync(commitReq, token).ConfigureAwait(true))
            {
                string commitBody = await commitResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                commitResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, $"{commitBody} | LastRejection={inProcessGateway.LastRejection}");
                AssertZeroSentinels(commitBody);
            }

            // Verify single-tokenization via ConfidentialEventWriteBoundary (matches exact persisted tokens).
            using IServiceScope verifyScope = app.Services.CreateScope();
            ConfidentialEventWriteBoundary boundary = verifyScope.ServiceProvider.GetRequiredService<ConfidentialEventWriteBoundary>();
            boundary.TryTokenizeOrVerifyField(TenantA, ConfidentialOperationalFieldCatalog.RepositoryName, RepoSentinel, out string expectedRepoToken, out _).ShouldBeTrue();
            boundary.TryTokenizeOrVerifyField(TenantA, ConfidentialOperationalFieldCatalog.BranchRef, BranchSentinel, out string expectedBranchToken, out _).ShouldBeTrue();
            boundary.TryTokenizeOrVerifyField(TenantA, ConfidentialOperationalFieldCatalog.FilePath, PathSentinel, out string expectedPathToken, out _).ShouldBeTrue();
            boundary.TryTokenizeOrVerifyField(TenantA, ConfidentialOperationalFieldCatalog.CommitMessage, CommitTitleSentinel, out string expectedCommitToken, out _).ShouldBeTrue();

            ConfidentialCorrelationToken.TryParse(expectedRepoToken, out _).ShouldBeTrue();
            ConfidentialCorrelationToken.TryParse(expectedBranchToken, out _).ShouldBeTrue();
            ConfidentialCorrelationToken.TryParse(expectedPathToken, out _).ShouldBeTrue();
            ConfidentialCorrelationToken.TryParse(expectedCommitToken, out _).ShouldBeTrue();

            // Inspect EVERY emitted event captured across all 3 /process calls: zero sentinels, zero unkeyed SHA-256!
            string allEmittedJson = string.Join('\n', inProcessGateway.DecodedEventPayloads);
            AssertZeroSentinels(allEmittedJson);
            AssertZeroUnkeyedHashes(allEmittedJson);
            allEmittedJson.ShouldContain(expectedRepoToken);
            allEmittedJson.ShouldContain(expectedBranchToken);
            allEmittedJson.ShouldContain(expectedPathToken);
            allEmittedJson.ShouldContain(expectedCommitToken);

            // Inspect persisted FolderState: holds canonical tokens and zero cleartext!
            FolderState persistedState = folderRepository.Load(folderRepository.CreateStreamName(TenantA, folderId));
            string stateJson = JsonSerializer.Serialize(persistedState, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            AssertZeroSentinels(stateJson);
            AssertZeroUnkeyedHashes(stateJson);
            stateJson.ShouldContain(expectedBranchToken);
            stateJson.ShouldContain(expectedPathToken);

            // Inspect persisted durable alias store JSON under tenant-prefixed key ({tenantId}:folders:confidential:aliases).
            string aliasKey = $"{TenantA}:folders:confidential:aliases";
            string aliasJson = readModelStore.ReadRawJson("statestore", aliasKey);
            aliasJson.ShouldContain(expectedRepoToken);
            aliasJson.ShouldContain(expectedBranchToken);
            aliasJson.ShouldContain(expectedPathToken);
            aliasJson.ShouldContain(expectedCommitToken);
            AssertZeroSentinels(aliasJson);
            aliasJson.ShouldNotContain(TenantKey1Base64);

            // Verify Server gateway query handlers emit withheld disclosure + canonical tokens without cleartext!
            DateTimeOffset observed = DateTimeOffset.UtcNow.AddSeconds(-5);
            FolderLifecycleFreshness freshness = new("eventually_consistent", observed, "wm-1", false, null);
            FolderLifecycleFreshness wsFreshness = new("read_your_writes", observed, "wm-1", false, null);
            FolderLifecycleEvidenceScope branchScope = new(TenantA, "user-a", "read_branch_ref_policy", "task_commit_101", "corr_query_1", "permission_watermark_v1");
            FolderLifecycleEvidenceScope workspaceScope = new(TenantA, "user-a", "read_workspace_status", "task_commit_101", "corr_query_1", "permission_watermark_v1");
            FolderLifecycleEvidenceScope lifecycleScope = new(TenantA, "user-a", "read_metadata", "task_commit_101", null, "permission_watermark_v1");

            ((InMemoryBranchRefPolicyReadModel)app.Services.GetRequiredService<IBranchRefPolicyReadModel>()).Save(
                new BranchRefPolicyReadModelSnapshot(
                    TenantA,
                    folderId,
                    "repo_binding_101",
                    "branch_policy_101",
                    expectedBranchToken,
                    [expectedBranchToken],
                    [],
                    freshness,
                    branchScope));
            WorkspaceStatusRetryEligibility retryEligibility = new(false, "terminal_success");
            ((InMemoryWorkspaceStatusReadModel)app.Services.GetRequiredService<IWorkspaceStatusReadModel>()).Save(
                new WorkspaceStatusReadModelSnapshot(
                    TenantA,
                    folderId,
                    workspaceId,
                    "committed",
                    AcceptedCommandState: null,
                    ProjectedState: new WorkspaceProjectedState("committed", "projection", observed),
                    ProviderOutcome: new WorkspaceProviderOutcome(
                        "op_commit_101",
                        "known_success",
                        "success",
                        ProviderCorrelationReference: "provref_0123456789",
                        retryEligibility,
                        RetryAfter: null,
                        Freshness: wsFreshness,
                        CommitReferenceClassification: "withheld",
                        ChangedPathMetadataDigest: expectedPathToken)
                    {
                        DisclosureState = ConfidentialDisclosureStateExtensions.WithheldWireValue,
                    },
                    RetryEligibility: retryEligibility,
                    RetryAfter: null,
                    Freshness: wsFreshness,
                    ProjectionLag: new WorkspaceProjectionLag(0, "projection"),
                    LastFailureCategory: null,
                    EvidenceScope: workspaceScope));
            ((InMemoryFolderLifecycleStatusReadModel)app.Services.GetRequiredService<IFolderLifecycleStatusReadModel>()).Save(
                new FolderLifecycleStatusReadModelSnapshot(
                    TenantA,
                    folderId,
                    FolderLifecycleProjectionState.Active,
                    FolderRepositoryBindingStatus.Bound,
                    "repo_binding_101",
                    "binding-github",
                    freshness,
                    lifecycleScope,
                    []));

            // Verify HTTP diagnostic read endpoints preserve canonical tokens with withheld disclosure and zero cleartext leakage!
            using (HttpRequestMessage branchReadReq = new(HttpMethod.Get, $"/api/v1/folders/{folderId}/branch-ref-policy"))
            {
                branchReadReq.Headers.Add("X-Correlation-Id", "corr_read_1");
                branchReadReq.Headers.Add("X-Hexalith-Task-Id", "task_commit_101");
                using HttpResponseMessage branchReadResp = await client.SendAsync(branchReadReq, token).ConfigureAwait(true);
                string branchReadBody = await branchReadResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                branchReadResp.StatusCode.ShouldBe(HttpStatusCode.OK, branchReadBody);
                branchReadBody.ShouldContain(expectedBranchToken);
                branchReadBody.ShouldContain("\"disclosure\":\"withheld\"");
                AssertZeroSentinels(branchReadBody);
            }

            using (HttpRequestMessage repoReadReq = new(HttpMethod.Get, $"/api/v1/folders/{folderId}/repository-bindings/repo_binding_101"))
            {
                repoReadReq.Headers.Add("X-Correlation-Id", "corr_read_repo");
                repoReadReq.Headers.Add("X-Hexalith-Task-Id", "task_commit_101");
                using HttpResponseMessage repoReadResp = await client.SendAsync(repoReadReq, token).ConfigureAwait(true);
                string repoReadBody = await repoReadResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                repoReadResp.StatusCode.ShouldBe(HttpStatusCode.OK, repoReadBody);
                repoReadBody.ShouldContain("\"sensitiveMetadataTier\":\"tenant_sensitive\"");
                repoReadBody.ShouldContain("\"disclosure\":\"withheld\"");
                AssertZeroSentinels(repoReadBody);
            }

            using (HttpRequestMessage commitReadReq = new(HttpMethod.Get, $"/api/v1/folders/{folderId}/workspaces/{workspaceId}/commits/op_commit_101/evidence"))
            {
                commitReadReq.Headers.Add("X-Correlation-Id", "corr_read_commit");
                commitReadReq.Headers.Add("X-Hexalith-Task-Id", "task_commit_101");
                using HttpResponseMessage commitReadResp = await client.SendAsync(commitReadReq, token).ConfigureAwait(true);
                string commitReadBody = await commitReadResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                commitReadResp.StatusCode.ShouldBe(HttpStatusCode.OK, commitReadBody);
                commitReadBody.ShouldContain("\"commitReferenceClassification\":\"opaque_reference\"");
                commitReadBody.ShouldContain("\"reasonCode\":\"withheld\"");
                commitReadBody.ShouldContain("\"disclosure\":\"withheld\"");
                commitReadBody.ShouldContain(expectedPathToken);
                AssertZeroSentinels(commitReadBody);
            }

            // Seed confidential semantic-indexing bridge entry and verify GET /indexing-status includes correlationToken!
            WorkspaceFileMutationAccepted indexedMutation = new(
                TenantA, TenantA, folderId, workspaceId, FolderWorkspaceLifecycleEvent.FileMutated,
                "op_idx_101", "add", "inline_small_file", "content_allowed", expectedPathToken,
                "hashref_" + new string('b', 64), 64, "text/plain",
                "inline_payload", 64, "user-a", "corr_idx_101", "task_commit_101", "idem_idx_101", "fp_idx_101", observed);
            _ = await bridgeStore.ApplyFolderEventsAsync(
                [new Hexalith.Folders.Projections.FolderList.FolderProjectionEnvelope(TenantA, 1, indexedMutation)],
                token).ConfigureAwait(true);
            using (HttpRequestMessage idxReq = new(HttpMethod.Get, $"/api/v1/folders/{folderId}/indexing-status"))
            {
                idxReq.Headers.Add("X-Correlation-Id", "corr_read_idx");
                idxReq.Headers.Add("X-Hexalith-Task-Id", "task_commit_101");
                using HttpResponseMessage idxResp = await client.SendAsync(idxReq, token).ConfigureAwait(true);
                string idxBody = await idxResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                idxResp.StatusCode.ShouldBe(HttpStatusCode.OK, idxBody);
                idxBody.ShouldContain("\"sensitivity\":\"withheld\"");
                idxBody.ShouldContain($"\"correlationToken\":\"{expectedPathToken}\"");
                AssertZeroSentinels(idxBody);
            }

            // Seed confidential audit record and verify AuditEndpoints normalizes ChangedPathEvidenceKind.Withheld!
            InMemoryAuditRecordReadModel auditRecordReadModel = app.Services.GetRequiredService<InMemoryAuditRecordReadModel>();
            auditRecordReadModel.Save(new AuditRecordReadModelSnapshot(
                TenantA,
                folderId,
                new AuditRecord(
                    "audit_rec_101",
                    new RedactableAuditActorReference(DiagnosticFieldClassification.OperatorSanitized, new RedactionMetadata(RedactionVisibility.MetadataOnly, "not_redacted"), "actor_a"),
                    new RedactableAuditOperationReference(DiagnosticFieldClassification.OperatorSanitized, new RedactionMetadata(RedactionVisibility.MetadataOnly, "not_redacted"), "op_commit_101"),
                    "corr_audit_101",
                    "succeeded",
                    "none",
                    Retryable: false,
                    DurationMilliseconds: 12,
                    new RedactableAuditTimestamp(RedactableAuditTimestampPrecision.Exact, new RedactionMetadata(RedactionVisibility.MetadataOnly, "not_redacted"), observed),
                    new RedactionMetadata(RedactionVisibility.MetadataOnly, "not_redacted"),
                    new FreshnessMetadata("eventually_consistent", observed, "wm_audit_1", false, null),
                    "task_commit_101",
                    new ChangedPathEvidence(ChangedPathEvidenceKind.Digest, DiagnosticFieldClassification.OperatorSanitized, expectedPathToken, null)),
                new AuditFreshness("eventually_consistent", observed, "wm_audit_1", false, null)));
            using (HttpRequestMessage auditReq = new(HttpMethod.Get, $"/api/v1/folders/{folderId}/audit-trail/audit_rec_101"))
            {
                auditReq.Headers.Add("X-Correlation-Id", "corr_read_audit");
                auditReq.Headers.Add("X-Hexalith-Task-Id", "task_commit_101");
                using HttpResponseMessage auditResp = await client.SendAsync(auditReq, token).ConfigureAwait(true);
                string auditBody = await auditResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                auditResp.StatusCode.ShouldBe(HttpStatusCode.OK, auditBody);
                AuditRecord? parsedAudit = JsonSerializer.Deserialize<AuditRecord>(auditBody, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                parsedAudit.ShouldNotBeNull();
                parsedAudit.ChangedPathEvidence.ShouldNotBeNull();
                parsedAudit.ChangedPathEvidence.EvidenceKind.ShouldBe(ChangedPathEvidenceKind.Withheld);
                parsedAudit.ChangedPathEvidence.Digest.ShouldBeNull();
                parsedAudit.ChangedPathEvidence.Reference.ShouldBe(expectedPathToken);
                AssertZeroSentinels(auditBody);
            }

            // Verify FolderAuditEndpointFilter emitted FolderAuditRedactionState.Withheld on confidential REST operations!
            telemetry.Observations
                .Where(static o => o.OperationKind == FolderAuditOperationKind.RestMutation && o.Result == FolderAuditResult.Success)
                .ShouldNotBeEmpty();
            telemetry.Observations
                .Where(static o => o.OperationKind == FolderAuditOperationKind.RestMutation && o.Result == FolderAuditResult.Success)
                .ShouldAllBe(static o => o.RedactionState == FolderAuditRedactionState.Withheld);

            using (HttpRequestMessage wsReadReq = new(HttpMethod.Get, $"/api/v1/folders/{folderId}/workspaces/{workspaceId}/status"))
            {
                wsReadReq.Headers.Add("X-Correlation-Id", "corr_read_2");
                wsReadReq.Headers.Add("X-Hexalith-Task-Id", "task_commit_101");
                using HttpResponseMessage wsReadResp = await client.SendAsync(wsReadReq, token).ConfigureAwait(true);
                string wsReadBody = await wsReadResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                wsReadResp.StatusCode.ShouldBe(HttpStatusCode.OK, wsReadBody);
                wsReadBody.ShouldContain("\"currentState\":\"committed\"");
                wsReadBody.ShouldContain("op_commit_101");
                AssertZeroSentinels(wsReadBody);
            }
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task DirectProcessSingleFileMutationRejectsRestrictedCleartextPathBeforeTokenization()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryFolderRepository folderRepository = new();
        InMemoryReadModelStoreDouble readModelStore = new();
        InMemoryProviderReadinessBindingReadModel bindings = new();
        bindings.Save(CreateProviderBinding(TenantA, "binding-github", ProviderConfidentialCapabilityCatalog.GitHubProviderFamily));

        ProviderConfidentialCapabilityCatalog verifiedCatalog = CreateOpaqueGitHubCatalog();
        InProcessProcessForwardingGatewayClient gateway = new();

        WebApplication app = await BuildTestAppAsync(
            gateway,
            readModelStore,
            folderRepository,
            bindings,
            verifiedCatalog,
            tenantId: TenantA,
            configureConfig: config =>
            {
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.FilePath;
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyAliasId"] = "k1";
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyBase64"] = TenantKey1Base64;
                config["Folders:WorkspaceFilePolicy:Version"] = "1.1.0";
                config["Folders:WorkspaceFilePolicy:Includes:0"] = "docs/**";
                config["Folders:WorkspaceFilePolicy:Restricted:0"] = "secrets/**";
                config["Folders:WorkspaceFilePolicy:ProtectionMode"] = "non_confidential";
            },
            token: token).ConfigureAwait(true);

        try
        {
            using HttpClient client = app.GetTestClient();
            string folderId = "folder_000000501";
            string workspaceId = "workspace_000000501";
            SeedCreatedFolder(folderRepository, TenantA, folderId);
            DateTimeOffset bindNow = DateTimeOffset.UtcNow.AddMinutes(-2);
            _ = folderRepository.AppendIfFingerprintAbsent(
                folderRepository.CreateStreamName(TenantA, folderId),
                "idem_bind_501",
                "fp_bind_501",
                [
                    new RepositoryBindingRequested(TenantA, TenantA, folderId, "repo_binding_501", "binding-github", "profile-1", "branch_policy_501", "user-a", "corr-seed-b501", "task_file_501", "idem_bind_501", "fp_bind_501", bindNow),
                    new RepositoryBound(TenantA, TenantA, folderId, "repo_binding_501", "binding-github", "corr-seed-b501", "task_file_501", "idem_bind_501", "fp_bind_501", bindNow),
                ]);
            SeedPreparedLockedWorkspace(folderRepository, TenantA, folderId, workspaceId, "repo_binding_501", "task_file_501");
            SeedFolderAcl(app.Services, TenantA, folderId);

            long eventsBefore = folderRepository.EventsAppended;
            CommandEnvelope directFileEnvelope = new(
                MessageId: "msg_restricted_501",
                TenantId: TenantA,
                Domain: FoldersServerModule.DomainName,
                AggregateId: folderId,
                CommandType: FoldersServerModule.MutateFilesCommandType,
                Payload: JsonSerializer.SerializeToUtf8Bytes(new
                {
                    requestSchemaVersion = "v1",
                    workspaceId,
                    operationId = "op_restricted_501",
                    fileOperationKind = "add",
                    transportOperation = "inline_small_file",
                    pathMetadata = new
                    {
                        normalizedPath = "secrets/restricted-key.env",
                        displayName = "restricted-key.env",
                        pathPolicyClass = "content_allowed",
                        unicodeNormalization = "NFC",
                    },
                    contentHashReference = "hashref_" + new string('c', 64),
                    byteLength = 16,
                    mediaType = "text/plain",
                    transportEvidenceKind = "inline_payload",
                    observedByteLength = 16,
                }),
                CorrelationId: "corr_restricted_501",
                CausationId: "cause_501",
                UserId: "user-a",
                Extensions: new Dictionary<string, string> { ["taskId"] = "task_file_501" });

            using HttpResponseMessage resp = await client.PostAsJsonAsync(
                FoldersServerModule.ProcessRoute,
                new DomainServiceRequest(directFileEnvelope, CurrentState: null),
                token).ConfigureAwait(true);
            string body = await resp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
            resp.StatusCode.ShouldBe(HttpStatusCode.OK, body);
            DomainServiceWireResult wire = JsonSerializer.Deserialize<DomainServiceWireResult>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            wire.IsRejection.ShouldBeTrue(body);
            string decodedRejection = string.Join('\n', wire.Events.Select(static e => Encoding.UTF8.GetString(e.Payload)));
            decodedRejection.ShouldContain("PathPolicyDenied");
            decodedRejection.ShouldNotContain("restricted-key.env");

            folderRepository.EventsAppended.ShouldBe(eventsBefore);
            readModelStore.Keys.ShouldNotContain($"statestore:{TenantA}:folders:confidential:aliases");
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task RestFileMutationAllowsAlreadyTokenizedPd8RetryUnderPathScopedIncludesAndRejectsUnregisteredToken()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryFolderRepository folderRepository = new();
        InMemoryReadModelStoreDouble readModelStore = new();
        InMemoryProviderReadinessBindingReadModel bindings = new();
        bindings.Save(CreateProviderBinding(TenantA, "binding-github", ProviderConfidentialCapabilityCatalog.GitHubProviderFamily));

        ProviderConfidentialCapabilityCatalog verifiedCatalog = CreateOpaqueGitHubCatalog();
        InProcessProcessForwardingGatewayClient gateway = new();

        WebApplication app = await BuildTestAppAsync(
            gateway,
            readModelStore,
            folderRepository,
            bindings,
            verifiedCatalog,
            tenantId: TenantA,
            configureConfig: config =>
            {
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.FilePath;
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyAliasId"] = "k1";
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyBase64"] = TenantKey1Base64;
                config["Folders:WorkspaceFilePolicy:Version"] = "1.1.0";
                config["Folders:WorkspaceFilePolicy:Includes:0"] = "docs/**";
                config["Folders:WorkspaceFilePolicy:ProtectionMode"] = "non_confidential";
            },
            token: token,
            configureServices: services =>
            {
                services.RemoveAll<IContentAuthority>();
                services.AddSingleton<IContentAuthority>(new WorkspaceContentProductionSeedAuthority());
                services.RemoveAll<IAuthoritativeContentStore>();
                services.AddSingleton<IAuthoritativeContentStore, EmptyContentStore>();
            }).ConfigureAwait(true);

        try
        {
            using HttpClient client = app.GetTestClient();
            string folderId = "folder_000000601";
            string workspaceId = "workspace_000000601";
            SeedCreatedFolder(folderRepository, TenantA, folderId);
            DateTimeOffset bindNow601 = DateTimeOffset.UtcNow.AddMinutes(-2);
            _ = folderRepository.AppendIfFingerprintAbsent(
                folderRepository.CreateStreamName(TenantA, folderId),
                "idem_bind_601",
                "fp_bind_601",
                [
                    new RepositoryBindingRequested(TenantA, TenantA, folderId, "repo_binding_601", "binding-github", "profile-1", "branch_policy_601", "user-a", "corr-seed-b601", "task_file_601", "idem_bind_601", "fp_bind_601", bindNow601),
                    new RepositoryBound(TenantA, TenantA, folderId, "repo_binding_601", "binding-github", "corr-seed-b601", "task_file_601", "idem_bind_601", "fp_bind_601", bindNow601),
                ]);
            SeedPreparedLockedWorkspace(folderRepository, TenantA, folderId, workspaceId, "repo_binding_601", "task_file_601");
            SeedFolderAcl(app.Services, TenantA, folderId);

            // Seed a valid registered pd8_v1_ token for "docs/notes.txt" via ConfidentialEventWriteBoundary.
            string registeredToken;
            using (IServiceScope scope = app.Services.CreateScope())
            {
                ConfidentialEventWriteBoundary boundary = scope.ServiceProvider.GetRequiredService<ConfidentialEventWriteBoundary>();
                boundary.TryTokenizeOrVerifyField(TenantA, ConfidentialOperationalFieldCatalog.FilePath, "docs/notes.txt", out registeredToken, out _)
                    .ShouldBeTrue();
            }

            string unregisteredToken = "pd8_v1_" + new string('f', 64);
            byte[] contentBytes = Encoding.UTF8.GetBytes("hello");
            string contentHash = "hashref_" + Convert.ToHexStringLower(SHA256.HashData(contentBytes));

            // 1. Unregistered pd8_v1_ token passes path-scoped Includes check only to fail closed at EvaluateCanonicalToken (HTTP 422)!
            using (HttpRequestMessage unregReq = CreateV2Request(
                HttpMethod.Post,
                $"/api/v1/folders/{folderId}/workspaces/{workspaceId}/files/add",
                "idem_unreg_601",
                "corr_unreg_601",
                "task_file_601",
                new
                {
                    requestSchemaVersion = "v1",
                    operationId = "op_unreg_601",
                    fileOperationKind = "add",
                    transportOperation = "PutFileInline",
                    expectedLockFence = 1,
                    expectedFileVersion = 0,
                    pathMetadata = new
                    {
                        normalizedPath = unregisteredToken,
                        displayName = unregisteredToken,
                        pathPolicyClass = "content_allowed",
                        unicodeNormalization = "NFC",
                    },
                    contentHashReference = contentHash,
                    byteLength = contentBytes.Length,
                    inlineContent = new
                    {
                        mediaType = "text/plain",
                        contentBytes = Convert.ToBase64String(contentBytes),
                    },
                }))
            using (HttpResponseMessage unregResp = await client.SendAsync(unregReq, token).ConfigureAwait(true))
            {
                string unregBody = await unregResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                unregResp.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity, unregBody);
                unregBody.ShouldContain("\"visibility\":\"withheld\"");
            }

            // 2. Registered pd8_v1_ token under path-scoped Includes ("docs/**") is NOT rejected with 404 resource_unavailable!
            using (HttpRequestMessage regReq = CreateV2Request(
                HttpMethod.Post,
                $"/api/v1/folders/{folderId}/workspaces/{workspaceId}/files/add",
                "idem_reg_601",
                "corr_reg_601",
                "task_file_601",
                new
                {
                    requestSchemaVersion = "v1",
                    operationId = "op_reg_601",
                    fileOperationKind = "add",
                    transportOperation = "PutFileInline",
                    expectedLockFence = 1,
                    expectedFileVersion = 0,
                    pathMetadata = new
                    {
                        normalizedPath = registeredToken,
                        displayName = registeredToken,
                        pathPolicyClass = "content_allowed",
                        unicodeNormalization = "NFC",
                    },
                    contentHashReference = contentHash,
                    byteLength = contentBytes.Length,
                    inlineContent = new
                    {
                        mediaType = "text/plain",
                        contentBytes = Convert.ToBase64String(contentBytes),
                    },
                }))
            using (HttpResponseMessage regResp = await client.SendAsync(regReq, token).ConfigureAwait(true))
            {
                string regBody = await regResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                regResp.StatusCode.ShouldNotBe(HttpStatusCode.NotFound, regBody);
                regResp.StatusCode.ShouldNotBe(HttpStatusCode.UnprocessableEntity, regBody);
            }
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task BoundaryHandlesNativeLeaseWindowsStoreFailuresAndWorkspaceFilePolicyProtectionMode()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        InMemoryFolderRepository folderRepository = new();
        InMemoryReadModelStoreDouble readModelStore = new();
        InMemoryProviderReadinessBindingReadModel bindings = new();
        bindings.Save(CreateProviderBinding(TenantA, "binding-github", ProviderConfidentialCapabilityCatalog.GitHubProviderFamily));
        InProcessProcessForwardingGatewayClient gateway = new();

        WebApplication app = await BuildTestAppAsync(
            gateway,
            readModelStore,
            folderRepository,
            bindings,
            CreateOpaqueGitHubCatalog(),
            tenantId: TenantA,
            configureConfig: config =>
            {
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.FilePath;
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyAliasId"] = "k1";
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyBase64"] = TenantKey1Base64;
            },
            token: token,
            configureServices: services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new FixedTimeProvider(t0));
            }).ConfigureAwait(true);

        try
        {
            using IServiceScope scope = app.Services.CreateScope();
            ConfidentialEventWriteBoundary boundary = scope.ServiceProvider.GetRequiredService<ConfidentialEventWriteBoundary>();

            // 1. Native lease acquire opens a durable Lease window, release closes it in the durable alias store.
            WorkspaceNativeTaskChanged acquireEvent = new(
                TenantA, TenantA, "folder_1", "ws_1", "acquire", "native_lock_1", 1, 300,
                t0, t0.AddSeconds(300), null, "user-a", "corr_1", "task_1", "idem_1", "fp_1", t0);
            boundary.RecordOperationalWindows(TenantA, [acquireEvent]).ShouldBeTrue();
            string openSnapshotJson = readModelStore.ReadRawJson("statestore", $"{TenantA}:folders:confidential:aliases");
            openSnapshotJson.ShouldContain("\"windowId\":\"native_lock_1\"");
            openSnapshotJson.ShouldContain("\"closedAt\":null");

            WorkspaceNativeTaskChanged releaseEvent = acquireEvent with
            {
                Operation = "release",
                OccurredAt = t0.AddSeconds(20),
            };
            boundary.RecordOperationalWindows(TenantA, [releaseEvent]).ShouldBeTrue();
            string closedSnapshotJson = readModelStore.ReadRawJson("statestore", $"{TenantA}:folders:confidential:aliases");
            closedSnapshotJson.ShouldContain("\"windowId\":\"native_lock_1\"");
            closedSnapshotJson.ShouldNotContain("\"closedAt\":null");

            // 2. GuardEmittedEvents merges workspaceFilePolicyProtectionMode even when tenant config alone is non-confidential!
            WorkspaceFileMutationAccepted rawPathEvent = new(
                TenantPlain, TenantPlain, "folder_1", "ws_1", FolderWorkspaceLifecycleEvent.FileMutated,
                "op_1", "add", "inline_small_file", "content_allowed", PathSentinel,
                "hashref_" + new string('a', 64), 32, "text/plain",
                "inline_payload", 32, "user-a", "corr_1", "task_1", "idem_1", "fp_1", t0);

            boundary.GuardEmittedEvents(TenantPlain, [rawPathEvent]).IsAllowed.ShouldBeTrue();
            ConfidentialEventWriteOutcome mergedOutcome = boundary.GuardEmittedEvents(
                TenantPlain,
                [rawPathEvent],
                ConfidentialOperationPolicySnapshot.ConfidentialCleartextRequiredProtectionMode);
            mergedOutcome.IsAllowed.ShouldBeFalse();
            mergedOutcome.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }

        // 3. Store outage in EventStoreConfidentialAliasStore fails closed in TryTokenizeOrVerifyField & RecordOperationalWindows!
        WebApplication throwingApp = await BuildTestAppAsync(
            new InProcessProcessForwardingGatewayClient(),
            new InMemoryReadModelStoreDouble(),
            new InMemoryFolderRepository(),
            bindings,
            CreateOpaqueGitHubCatalog(),
            tenantId: TenantA,
            configureConfig: config =>
            {
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.FilePath;
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyAliasId"] = "k1";
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyBase64"] = TenantKey1Base64;
            },
            token: token,
            configureServices: services =>
            {
                services.RemoveAll<IReadModelStore>();
                services.AddSingleton<IReadModelStore, ThrowingReadModelStore>();
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new FixedTimeProvider(t0));
            }).ConfigureAwait(true);

        try
        {
            using IServiceScope scope = throwingApp.Services.CreateScope();
            ConfidentialEventWriteBoundary throwingBoundary = scope.ServiceProvider.GetRequiredService<ConfidentialEventWriteBoundary>();

            throwingBoundary.TryTokenizeOrVerifyField(
                TenantA,
                ConfidentialOperationalFieldCatalog.FilePath,
                PathSentinel,
                out _,
                out ConfidentialEventWriteOutcome tokenizeFailure).ShouldBeFalse();
            tokenizeFailure.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
            tokenizeFailure.ReasonCode.ShouldBe("confidential_tokenization_failed");

            WorkspaceNativeTaskChanged acquireEvent = new(
                TenantA, TenantA, "folder_1", "ws_1", "acquire", "native_lock_fail", 1, 300,
                t0, t0.AddSeconds(300), null, "user-a", "corr_1", "task_1", "idem_1", "fp_1", t0);
            WorkspaceNativeTaskChanged releaseEvent = acquireEvent with { Operation = "release", OccurredAt = t0.AddSeconds(20) };

            throwingBoundary.RecordOperationalWindows(TenantA, [acquireEvent]).ShouldBeFalse();
            throwingBoundary.RecordOperationalWindows(TenantA, [releaseEvent]).ShouldBeTrue();
        }
        finally
        {
            await throwingApp.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SignedGatewayQueryCallbacksEmitWithheldDisclosureAndPreserveCanonicalTokens()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        string canonicalBranchToken = "pd8_v1_" + new string('b', 64);
        McpCliGatewayQueryFixture fixture = await McpCliGatewayQueryFixture.CreateAsync(
            token,
            configure: builder =>
            {
                builder.Services.RemoveAll<IConfidentialOperationPolicySource>();
                builder.Services.AddSingleton<IConfidentialOperationPolicySource>(new StaticConfidentialPolicySource(
                    McpCliGatewayQueryFixture.Tenant,
                    [
                        ConfidentialOperationalFieldCatalog.RepositoryName,
                        ConfidentialOperationalFieldCatalog.BranchRef,
                        ConfidentialOperationalFieldCatalog.FilePath,
                    ]));
            },
            configureBranchPolicy: policy => policy with
            {
                DefaultRef = canonicalBranchToken,
                AllowedRefPatterns = [canonicalBranchToken],
                ProtectedRefPatterns = [],
            }).ConfigureAwait(true);

        await using var fixtureLifetime = fixture.ConfigureAwait(true);

        // 1. GetBranchRefPolicy emits additive disclosure="withheld" and preserves canonical pd8_v1_ tokens.
        QueryEnvelope branchQuery = McpCliGatewayQueryFixture.Query(
            "GetBranchRefPolicy",
            "read_branch_ref_policy",
            new { folderId = McpCliGatewayQueryFixture.Folder });
        using (HttpResponseMessage resp = await fixture.PostAsync(branchQuery, token).ConfigureAwait(true))
        {
            string body = await resp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
            resp.StatusCode.ShouldBe(HttpStatusCode.OK, body);
            QueryResult wire = JsonSerializer.Deserialize<QueryResult>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            wire.Success.ShouldBeTrue(wire.ErrorMessage);
            string payloadJson = wire.GetPayload().GetRawText();
            payloadJson.ShouldContain("\"disclosure\":\"withheld\"");
            payloadJson.ShouldContain(canonicalBranchToken);
            AssertZeroSentinels(payloadJson);
        }

        // 2. GetRepositoryBinding emits additive disclosure="withheld" when repository_name is confidential.
        QueryEnvelope repoQuery = McpCliGatewayQueryFixture.Query(
            "GetRepositoryBinding",
            "read_metadata",
            new { folderId = McpCliGatewayQueryFixture.Folder, repositoryBindingId = McpCliGatewayQueryFixture.Binding })
            with
        {
            EntityId = McpCliGatewayQueryFixture.Binding,
        };
        using (HttpResponseMessage resp = await fixture.PostAsync(repoQuery, token).ConfigureAwait(true))
        {
            string body = await resp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
            resp.StatusCode.ShouldBe(HttpStatusCode.OK, body);
            QueryResult wire = JsonSerializer.Deserialize<QueryResult>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            wire.Success.ShouldBeTrue(wire.ErrorMessage);
            string payloadJson = wire.GetPayload().GetRawText();
            payloadJson.ShouldContain("\"disclosure\":\"withheld\"");
            payloadJson.ShouldContain("\"sensitiveMetadataTier\":\"tenant_sensitive\"");
            AssertZeroSentinels(payloadJson);
        }
    }

    [Fact]
    public async Task DirectProcessBypassEnforcesCapabilityGateAndTokenizesRawCleartextAtProcessBoundary()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryFolderRepository folderRepository = new();
        InMemoryReadModelStoreDouble readModelStore = new();
        InMemoryProviderReadinessBindingReadModel bindings = new();
        bindings.Save(CreateProviderBinding(TenantA, "binding-github", ProviderConfidentialCapabilityCatalog.GitHubProviderFamily));
        bindings.Save(CreateProviderBinding(TenantA, "binding-forgejo", ProviderConfidentialCapabilityCatalog.ForgejoProviderFamily));

        ProviderConfidentialCapabilityCatalog verifiedCatalog = CreateOpaqueGitHubCatalog();
        InProcessProcessForwardingGatewayClient gateway = new();

        WebApplication app = await BuildTestAppAsync(
            gateway,
            readModelStore,
            folderRepository,
            bindings,
            verifiedCatalog,
            tenantId: TenantA,
            configureConfig: config =>
            {
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.RepositoryName;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:1"] = ConfidentialOperationalFieldCatalog.BranchRef;
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyAliasId"] = "k1";
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyBase64"] = TenantKey1Base64;
            },
            token: token).ConfigureAwait(true);

        try
        {
            using HttpClient client = app.GetTestClient();
            string forgejoFolder = "folder_000000201";
            string githubFolder = "folder_000000202";
            SeedCreatedFolder(folderRepository, TenantA, forgejoFolder);
            SeedCreatedFolder(folderRepository, TenantA, githubFolder);
            SeedFolderAcl(app.Services, TenantA, forgejoFolder);
            SeedFolderAcl(app.Services, TenantA, githubFolder);

            long eventsBefore = folderRepository.EventsAppended;

            // 1. Direct POST /process for Forgejo (cleartext-required) MUST reject before event emission.
            CommandEnvelope forgejoEnvelope = new(
                MessageId: "msg_direct_forgejo_1",
                TenantId: TenantA,
                Domain: FoldersServerModule.DomainName,
                AggregateId: forgejoFolder,
                CommandType: FoldersServerModule.BindRepositoryCommandType,
                Payload: JsonSerializer.SerializeToUtf8Bytes(new
                {
                    requestSchemaVersion = "v1",
                    providerBindingRef = "binding-forgejo",
                    externalRepositoryRef = RepoSentinel,
                    branchRefPolicy = new
                    {
                        requestSchemaVersion = "v1",
                        repositoryBindingId = "repo_binding_forgejo",
                        policyRef = "branch_policy_forgejo",
                        defaultRef = BranchSentinel,
                        allowedRefPatterns = new[] { BranchSentinel },
                    },
                }),
                CorrelationId: "corr_direct_forgejo_1",
                CausationId: "cause_1",
                UserId: "user-a",
                Extensions: new Dictionary<string, string> { ["taskId"] = "task_direct_1" });

            using (HttpResponseMessage resp = await client.PostAsJsonAsync(
                FoldersServerModule.ProcessRoute,
                new DomainServiceRequest(forgejoEnvelope, CurrentState: null),
                token).ConfigureAwait(true))
            {
                string body = await resp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                resp.StatusCode.ShouldBe(HttpStatusCode.OK, body);
                DomainServiceWireResult wire = JsonSerializer.Deserialize<DomainServiceWireResult>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                wire.IsRejection.ShouldBeTrue();
                AssertZeroSentinels(body);
            }

            folderRepository.EventsAppended.ShouldBe(eventsBefore);

            // 2. Direct POST /process for admitted GitHub with raw cleartext MUST tokenize at /process boundary before persistence.
            CommandEnvelope githubEnvelope = new(
                MessageId: "msg_direct_github_1",
                TenantId: TenantA,
                Domain: FoldersServerModule.DomainName,
                AggregateId: githubFolder,
                CommandType: FoldersServerModule.BindRepositoryCommandType,
                Payload: JsonSerializer.SerializeToUtf8Bytes(new
                {
                    requestSchemaVersion = "v1",
                    providerBindingRef = "binding-github",
                    externalRepositoryRef = RepoSentinel,
                    branchRefPolicy = new
                    {
                        requestSchemaVersion = "v1",
                        repositoryBindingId = "repo_binding_github",
                        policyRef = "branch_policy_github",
                        defaultRef = BranchSentinel,
                        allowedRefPatterns = new[] { BranchSentinel },
                    },
                }),
                CorrelationId: "corr_direct_github_1",
                CausationId: "cause_2",
                UserId: "user-a",
                Extensions: new Dictionary<string, string> { ["taskId"] = "task_direct_2" });

            using (HttpResponseMessage resp = await client.PostAsJsonAsync(
                FoldersServerModule.ProcessRoute,
                new DomainServiceRequest(githubEnvelope, CurrentState: null),
                token).ConfigureAwait(true))
            {
                string body = await resp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                resp.StatusCode.ShouldBe(HttpStatusCode.OK, body);
                DomainServiceWireResult wire = JsonSerializer.Deserialize<DomainServiceWireResult>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                wire.IsRejection.ShouldBeFalse(body);
                string decodedEvents = string.Join('\n', wire.Events.Select(static e => Encoding.UTF8.GetString(e.Payload)));
                AssertZeroSentinels(decodedEvents);
                AssertZeroUnkeyedHashes(decodedEvents);
                decodedEvents.ShouldContain("pd8_v1_");
            }
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task MissingTenantKeyFailsClosedWith422WithheldAndZeroCleartextEchoed()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryFolderRepository folderRepository = new();
        InMemoryReadModelStoreDouble readModelStore = new();
        InMemoryProviderReadinessBindingReadModel bindings = new();
        bindings.Save(CreateProviderBinding(TenantA, "binding-github", ProviderConfidentialCapabilityCatalog.GitHubProviderFamily));
        ProviderConfidentialCapabilityCatalog verifiedCatalog = CreateOpaqueGitHubCatalog();
        InProcessProcessForwardingGatewayClient gateway = new();

        WebApplication app = await BuildTestAppAsync(
            gateway,
            readModelStore,
            folderRepository,
            bindings,
            verifiedCatalog,
            tenantId: TenantA,
            configureConfig: config =>
            {
                // Confidential mode active, capability proven, but NO tenant key configured -> MUST fail closed!
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.RepositoryName;
            },
            token: token).ConfigureAwait(true);

        try
        {
            using HttpClient client = app.GetTestClient();
            gateway.Attach(client);
            string folderId = "folder_000000301";
            SeedCreatedFolder(folderRepository, TenantA, folderId);
            SeedFolderAcl(app.Services, TenantA, folderId);

            using HttpRequestMessage bindReq = CreateV2Request(
                HttpMethod.Post,
                $"/api/v1/folders/{folderId}/repository-bindings",
                "idem_nokey_301",
                "corr_nokey_301",
                "task_nokey_301",
                new
                {
                    requestSchemaVersion = "v1",
                    providerBindingRef = "binding-github",
                    externalRepositoryRef = RepoSentinel,
                    branchRefPolicy = new
                    {
                        requestSchemaVersion = "v1",
                        repositoryBindingId = "repo_binding_301",
                        policyRef = "branch_policy_301",
                        defaultRef = "branch_ref_main",
                        allowedRefPatterns = new[] { "branch_ref_main" },
                    },
                });
            using HttpResponseMessage response = await client.SendAsync(bindReq, token).ConfigureAwait(true);

            response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            string body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(true);
            using JsonDocument doc = JsonDocument.Parse(body);
            doc.RootElement.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("withheld");
            doc.RootElement.GetProperty("clientAction").GetString().ShouldBe("correct_input");
            AssertZeroSentinels(body);
            gateway.ProcessCalls.ShouldBe(0);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public void EmittedEventGuardRejectsNonTokenConfidentialEventPayloadsFailClosed()
    {
        ConfidentialOperationPolicySnapshot confidentialPolicy = ConfidentialOperationPolicySnapshot.AllFieldsConfidential(
            TenantA,
            ProviderConfidentialCapabilityCatalog.GitHubProviderFamily);

        ExistingRepositoryBindingRequested unsafeRepoEvent = new(
            TenantA, TenantA, "folder-a", "repo-1", "binding-1", "extrepo_unkeyed_hash", "policy-1",
            "actor-1", "corr-1", "task-1", "msg-1", "fp-1", DateTimeOffset.UtcNow);
        ConfidentialEventWriteGuard.ValidateEmittedEvents(confidentialPolicy, [unsafeRepoEvent]).IsAllowed.ShouldBeFalse();

        BranchRefPolicyConfigured unsafeBranchEvent = new(
            TenantA, TenantA, "folder-a", "repo-1", "policy-1", BranchSentinel, [BranchSentinel], [],
            "actor-1", "corr-1", "task-1", "msg-1", "fp-1", DateTimeOffset.UtcNow);
        ConfidentialEventWriteGuard.ValidateEmittedEvents(confidentialPolicy, [unsafeBranchEvent]).IsAllowed.ShouldBeFalse();

        WorkspaceFileMutationAccepted unsafeFileEvent = new(
            TenantA, TenantA, "folder-a", "ws-1", FolderWorkspaceLifecycleEvent.FileMutated,
            "op-1", "add", "inline_small_file", "content_allowed",
            UnkeyedPathSha256, "hashref_" + new string('a', 64), 10, "text/plain",
            "inline_payload", 10, "actor-1", "corr-1", "task-1", "msg-1", "fp-1", DateTimeOffset.UtcNow);
        ConfidentialEventWriteGuard.ValidateEmittedEvents(confidentialPolicy, [unsafeFileEvent]).IsAllowed.ShouldBeFalse();

        // Non-confidential policy passes through unchanged!
        ConfidentialOperationPolicySnapshot plainPolicy = ConfidentialOperationPolicySnapshot.NonConfidential(TenantPlain);
        ConfidentialEventWriteGuard.ValidateEmittedEvents(plainPolicy, [unsafeRepoEvent, unsafeBranchEvent, unsafeFileEvent])
            .IsAllowed.ShouldBeTrue();
    }

    [Fact]
    public async Task NonConfidentialTenantPreservesLegacyBehaviorWithoutTokensOrWithheldDisclosure()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryFolderRepository folderRepository = new();
        InMemoryReadModelStoreDouble readModelStore = new();
        InMemoryProviderReadinessBindingReadModel bindings = new();
        bindings.Save(CreateProviderBinding(TenantPlain, "binding-github", ProviderConfidentialCapabilityCatalog.GitHubProviderFamily));
        InProcessProcessForwardingGatewayClient gateway = new();

        WebApplication app = await BuildTestAppAsync(
            gateway,
            readModelStore,
            folderRepository,
            bindings,
            new ProviderConfidentialCapabilityCatalog(),
            tenantId: TenantPlain,
            configureConfig: _ => { },
            token: token).ConfigureAwait(true);

        try
        {
            using HttpClient client = app.GetTestClient();
            gateway.Attach(client);
            string folderId = "folder_000000401";
            SeedCreatedFolder(folderRepository, TenantPlain, folderId);
            SeedFolderAcl(app.Services, TenantPlain, folderId);

            using HttpRequestMessage bindReq = CreateV2Request(
                HttpMethod.Post,
                $"/api/v1/folders/{folderId}/repository-bindings",
                "idem_plain_401",
                "corr_plain_401",
                "task_plain_401",
                new
                {
                    requestSchemaVersion = "v1",
                    providerBindingRef = "binding-github",
                    externalRepositoryRef = "plain_repo_a",
                    branchRefPolicy = new
                    {
                        requestSchemaVersion = "v1",
                        repositoryBindingId = "repo_binding_401",
                        policyRef = "branch_policy_401",
                        defaultRef = "branch_ref_main",
                        allowedRefPatterns = new[] { "branch_ref_main" },
                    },
                });
            using HttpResponseMessage response = await client.SendAsync(bindReq, token).ConfigureAwait(true);
            string body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.Accepted, body);

            string emitted = string.Join('\n', gateway.DecodedEventPayloads);
            emitted.ShouldNotContain("pd8_v1_");
            emitted.ShouldContain("externalRepositoryRefFingerprint");
            readModelStore.Keys.ShouldBeEmpty();
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    private static void AssertZeroSentinels(string text)
    {
        text.ShouldNotContain(RepoSentinel);
        text.ShouldNotContain(BranchSentinel);
        text.ShouldNotContain(PathSentinel);
        text.ShouldNotContain(CommitTitleSentinel);
    }

    private static void AssertZeroUnkeyedHashes(string text)
    {
        text.ShouldNotContain(UnkeyedRepoSha256);
        text.ShouldNotContain(UnkeyedBranchSha256);
        text.ShouldNotContain(UnkeyedPathSha256);
        text.ShouldNotContain(UnkeyedCommitSha256);
    }

    private static ProviderConfidentialCapabilityCatalog CreateOpaqueGitHubCatalog()
        => new(
        [
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.RepositoryBinding,
                ConfidentialOperationalFieldCatalog.RepositoryName,
                ConfidentialOperationLocalPersistenceCheck.None),
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.RepositoryBinding,
                ConfidentialOperationalFieldCatalog.BranchRef,
                ConfidentialOperationLocalPersistenceCheck.None),
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.BranchRefInspection,
                ConfidentialOperationalFieldCatalog.BranchRef,
                ConfidentialOperationLocalPersistenceCheck.None),
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.FileMutationSupport,
                ConfidentialOperationalFieldCatalog.FilePath,
                ConfidentialOperationLocalPersistenceCheck.None),
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.CommitSupport,
                ConfidentialOperationalFieldCatalog.RepositoryName,
                ConfidentialOperationLocalPersistenceCheck.None),
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.CommitSupport,
                ConfidentialOperationalFieldCatalog.BranchRef,
                ConfidentialOperationLocalPersistenceCheck.None),
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.CommitSupport,
                ConfidentialOperationalFieldCatalog.FilePath,
                ConfidentialOperationLocalPersistenceCheck.None),
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.CommitSupport,
                ConfidentialOperationalFieldCatalog.CommitMessage,
                ConfidentialOperationLocalPersistenceCheck.None),
        ]);

    private static HttpRequestMessage CreateV2Request(
        HttpMethod method,
        string path,
        string idempotencyKey,
        string correlationId,
        string taskId,
        object body)
    {
        HttpRequestMessage request = new(method, path)
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        request.Headers.Add("X-Correlation-Id", correlationId);
        request.Headers.Add("X-Hexalith-Task-Id", taskId);
        return request;
    }

    private static OrganizationProviderBinding CreateProviderBinding(string tenantId, string bindingRef, string providerKind)
        => new(
            ManagedTenantId: tenantId,
            OrganizationId: tenantId,
            ProviderBindingRef: bindingRef,
            ProviderKind: providerKind,
            CredentialReferenceId: "cred-ref-1",
            NamingPolicy: OrganizationProviderBindingPolicy.Empty,
            BranchPolicy: OrganizationProviderBindingPolicy.Empty,
            CorrelationId: "corr_seed_binding",
            TaskId: "task-seed",
            IdempotencyKey: $"idem_seed_{bindingRef}",
            IdempotencyFingerprint: $"fp_seed_{bindingRef}",
            ConfiguredStatus: "configured",
            OccurredAt: DateTimeOffset.UtcNow.AddMinutes(-5));

    private static void SeedCreatedFolder(
        InMemoryFolderRepository repo,
        string tenantId,
        string folderId)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow.AddMinutes(-5);
        FolderStreamName stream = repo.CreateStreamName(tenantId, folderId);
        _ = repo.AppendIfFingerprintAbsent(
            stream,
            $"idem_create_{folderId}",
            $"fp_create_{folderId}",
            [
                new FolderCreated(
                    tenantId, tenantId, folderId, "Folder", null, folderId, [],
                    FolderLifecycleState.Active, FolderRepositoryBindingState.Unbound,
                    "user-a", "corr-seed-1", "task-seed-1", $"idem_create_{folderId}", $"fp_create_{folderId}", now),
            ]);
    }

    private static void SeedPreparedLockedWorkspace(
        InMemoryFolderRepository repo,
        string tenantId,
        string folderId,
        string workspaceId,
        string repositoryBindingId,
        string taskId)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow.AddMinutes(-1);
        FolderStreamName stream = repo.CreateStreamName(tenantId, folderId);
        _ = repo.AppendIfFingerprintAbsent(
            stream,
            $"idem_prep_{folderId}_{workspaceId}",
            $"fp_prep_{folderId}_{workspaceId}",
            [
                new WorkspacePreparationRequested(
                    tenantId, tenantId, folderId, workspaceId, repositoryBindingId, "branch_policy_101", "ws-policy-1",
                    "user-a", "corr-seed-2a", taskId, $"idem_prep_{folderId}_{workspaceId}", $"fp_prep_{folderId}_{workspaceId}", now),
                new FolderWorkspaceLifecycleEventRecorded(
                    tenantId, tenantId, folderId, workspaceId, FolderWorkspaceLifecycleEvent.WorkspacePrepared,
                    null, workspaceId, "corr-seed-2b", taskId, $"idem_prep_{folderId}_{workspaceId}", $"fp_prep_{folderId}_{workspaceId}", now, "user-a"),
                new WorkspaceLockAcquired(
                    tenantId, tenantId, folderId, workspaceId, FolderWorkspaceLifecycleEvent.WorkspaceLocked,
                    "lock_101", "exclusive_write", 600, taskId, now, now, now.AddSeconds(600),
                    "lease_fence", "user-a", "corr-seed-3", taskId, $"idem_prep_{folderId}_{workspaceId}", $"fp_prep_{folderId}_{workspaceId}", now),
                new WorkspaceFileMutationAccepted(
                    tenantId, tenantId, folderId, workspaceId, FolderWorkspaceLifecycleEvent.FileMutated,
                    "op-stage-1", "add", "inline_small_file", "content_allowed",
                    "pd8_v1_" + new string('a', 64), "hashref_" + new string('a', 64), 32, "text/plain",
                    "inline_payload", 32, "user-a", "corr-seed-4", taskId, $"idem_prep_{folderId}_{workspaceId}", $"fp_prep_{folderId}_{workspaceId}", now),
            ]);
    }

    private static void SeedFolderAcl(IServiceProvider services, string tenantId, string folderId)
    {
        DateTimeOffset observed = DateTimeOffset.UtcNow.AddMinutes(-1);
        InMemoryEffectivePermissionsReadModel permissions =
            (InMemoryEffectivePermissionsReadModel)services.GetRequiredService<IEffectivePermissionsReadModel>();
        string[] actions =
        [
            "create_folder",
            "bind_repository",
            "configure_branch_ref_policy",
            "prepare_workspace",
            "lock_workspace",
            "release_workspace_lock",
            "mutate_files",
            "commit",
            "read_metadata",
            "read_branch_ref_policy",
            "read_workspace_status",
            "read_context_search",
            "query_status",
            "query_audit",
        ];
        permissions.Save(new EffectivePermissionsReadModelSnapshot(
            ManagedTenantId: tenantId,
            OrganizationId: tenantId,
            FolderId: folderId,
            LifecycleState: EffectivePermissionsFolderLifecycleState.Active,
            EvidenceRows: actions
                .Select((action, index) => new EffectivePermissionEvidenceRow(
                    EffectivePermissionEvidenceSource.OrganizationBaselineGrant,
                    EffectivePermissionPrincipal.User("user-a"),
                    action,
                    index + 1,
                    observed))
                .ToArray(),
            Freshness: new("read_your_writes", observed, "permission_watermark_v1", Stale: false, ReasonCode: null),
            RevocationFreshnessEstablished: true,
            TaskScope: null));
    }

    private static async Task<WebApplication> BuildTestAppAsync(
        InProcessProcessForwardingGatewayClient gateway,
        InMemoryReadModelStoreDouble readModelStore,
        InMemoryFolderRepository folderRepository,
        InMemoryProviderReadinessBindingReadModel bindings,
        IConfidentialOperationCapabilityClassifier classifier,
        string tenantId,
        Action<IDictionary<string, string?>> configureConfig,
        CancellationToken token,
        Action<IServiceCollection>? configureServices = null)
    {
        Dictionary<string, string?> configValues = new(StringComparer.Ordinal);
        configureConfig(configValues);

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Microsoft.Extensions.Hosting.Environments.Development,
        });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(configValues);

        builder.Services.AddSingleton<IReadModelStore>(readModelStore);
        builder.Services.AddFoldersServerTestDefaults();
        builder.Services.AddFoldersServer();

        builder.Services.RemoveAll<IEventStoreGatewayClient>();
        builder.Services.AddSingleton<IEventStoreGatewayClient>(gateway);
        builder.Services.RemoveAll<IFolderRepository>();
        builder.Services.AddSingleton<IFolderRepository>(folderRepository);
        builder.Services.RemoveAll<IConfidentialOperationCapabilityClassifier>();
        builder.Services.AddSingleton(classifier);
        builder.Services.RemoveAll<IProviderReadinessBindingReader>();
        builder.Services.AddSingleton<IProviderReadinessBindingReader>(bindings);
        builder.Services.RemoveAll<IRepositoryBindingReadinessValidator>();
        builder.Services.AddSingleton<IRepositoryBindingReadinessValidator, AlwaysReadyValidator>();
        builder.Services.RemoveAll<IBranchRefPolicyReadinessValidator>();
        builder.Services.AddSingleton<IBranchRefPolicyReadinessValidator, AlwaysReadyValidator>();
        builder.Services.RemoveAll<IWorkspaceCommitReadinessValidator>();
        builder.Services.AddSingleton<IWorkspaceCommitReadinessValidator, AlwaysReadyValidator>();
        builder.Services.RemoveAll<IProviderCapabilityResolver>();
        builder.Services.AddSingleton<IProviderCapabilityResolver>(new StaticGitHubProviderResolver());
        builder.Services.RemoveAll<IWorkspaceCommitExecutor>();
        builder.Services.AddSingleton<IWorkspaceCommitExecutor, AlwaysSucceedCommitExecutor>();
        builder.Services.RemoveAll<IEventStoreAuthorizationValidator>();
        builder.Services.AddSingleton<IEventStoreAuthorizationValidator, AlwaysAllowedValidator>();
        builder.Services.RemoveAll<IDaprPolicyEvidenceProvider>();
        builder.Services.AddSingleton<IDaprPolicyEvidenceProvider, AlwaysAllowedDaprPolicy>();
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore, InMemoryFolderTenantAccessProjectionStore>();
        builder.Services.RemoveAll<IEffectivePermissionsReadModel>();
        builder.Services.AddSingleton<IEffectivePermissionsReadModel, InMemoryEffectivePermissionsReadModel>();
        builder.Services.RemoveAll<ITenantContextAccessor>();
        builder.Services.AddSingleton<ITenantContextAccessor>(new TestTenantContextAccessor(tenantId, "user-a"));
        builder.Services.RemoveAll<IEventStoreClaimTransformEvidenceAccessor>();
        builder.Services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(
            new TestClaimTransformEvidenceAccessor(tenantId, "user-a", requireIdentity: false, validateActionToken: false));
        configureServices?.Invoke(builder.Services);

        WebApplication app = builder.Build();
        InMemoryFolderTenantAccessProjectionStore tenantStore =
            (InMemoryFolderTenantAccessProjectionStore)app.Services.GetRequiredService<IFolderTenantAccessProjectionStore>();
        await tenantStore.SaveAsync(
            new FolderTenantAccessProjection
            {
                TenantId = tenantId,
                Enabled = true,
                Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
                {
                    ["user-a"] = new("user-a", "Administrator"),
                },
                Watermark = 1,
                LastEventTimestamp = DateTimeOffset.UtcNow.AddMinutes(-1),
                ProjectionWatermark = $"{tenantId}:1",
            },
            token).ConfigureAwait(false);

        app.Use(async (context, next) =>
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, "user-a"),
                    new Claim("eventstore:tenant", tenantId),
                    new Claim(RouteCatalogSurfacePolicy.ClaimType, "ui"),
                ],
                "confidential-boundary-test"));
            await next(context).ConfigureAwait(false);
        });
        app.UseHistoricalMutationAuthorization();
        app.UseRouting();
        app.MapFoldersServerEndpoints();
        await app.StartAsync(token).ConfigureAwait(false);
        return app;
    }

    private sealed class CapturingTelemetryEmitter : IFolderTelemetryEmitter
    {
        public List<FolderAuditObservation> Observations { get; } = [];

        public ValueTask EmitAsync(FolderAuditObservation observation, CancellationToken cancellationToken = default)
        {
            Observations.Add(observation);
            return ValueTask.CompletedTask;
        }

        public void RecordProjectionLag(long ageMilliseconds, string? stateSource) { }

        public void RecordDeadLetterDepth(string? domain, long depth) { }

        public void RecordProviderFailure(ProviderFailureCategory category) { }

        public void RecordStaleLock(string? lockState) { }

        public void RecordCleanupFailure(string? cleanupStatus, string? reasonCode, bool retryEligible) { }
    }

    private sealed class EmptyContentStore : IAuthoritativeContentStore
    {
        public Task<ContentReceipt> UploadAsync(ClaimsPrincipal principal, ContentUploadRequest request, Stream bytes, CancellationToken cancellationToken = default)
            => Task.FromResult(new ContentReceipt("receipt_1", request.ExpectedSha256, request.ExpectedLength, request.MediaType, request.TaskId));

        public Task<ContentReceipt> VerifyUploadAsync(ClaimsPrincipal principal, ContentUploadVerification request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ContentReadResult> InspectUploadAsync(ClaimsPrincipal principal, ContentUploadVerification request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task PrepareAsync(ClaimsPrincipal principal, ContentPublicationRequest request, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<ContentPublicationOutcome> RecoverAsync(ClaimsPrincipal principal, ContentScope scope, string commandId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ContentReadResult> ReadAsync(ClaimsPrincipal principal, ContentReadRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<ContentBinding>> ListAsync(ClaimsPrincipal principal, ContentScope scope, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ContentBinding>>([]);

        public Task<IReadOnlyList<ContentUploadStatus>> ListUploadsAsync(ClaimsPrincipal principal, ContentScope scope, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ContentUploadStatus>>([]);

        public Task SetHoldAsync(ClaimsPrincipal principal, ContentScope scope, string receiptId, bool legalHold, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task AbandonUploadAsync(ClaimsPrincipal principal, ContentScope scope, string receiptId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> ApplyDispositionAsync(ClaimsPrincipal principal, ContentScope scope, string receiptId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class ThrowingReadModelStore : IReadModelStore
    {
        public Task<ReadModelEntry<TValue>> GetAsync<TValue>(string storeName, string key, CancellationToken cancellationToken = default)
            where TValue : class
            => throw new IOException("simulated dapr store outage");

        public Task SaveAsync<TValue>(string storeName, string key, TValue value, CancellationToken cancellationToken = default)
            where TValue : class
            => throw new IOException("simulated dapr store outage");

        public Task<bool> TrySaveAsync<TValue>(string storeName, string key, TValue value, string etag, CancellationToken cancellationToken = default)
            where TValue : class
            => throw new IOException("simulated dapr store outage");
    }

    private sealed class StaticConfidentialPolicySource(
        string tenantId,
        IReadOnlyList<string> confidentialFields) : IConfidentialOperationPolicySource
    {
        public ConfidentialOperationPolicySnapshot ResolveForTenant(string? requestedTenantId)
            => string.Equals(requestedTenantId, tenantId, StringComparison.Ordinal)
                ? ConfidentialOperationPolicySnapshot.WithConfidentialFields(tenantId, confidentialFields)
                : ConfidentialOperationPolicySnapshot.NonConfidential(requestedTenantId ?? string.Empty);
    }

    private sealed class AlwaysAllowedValidator : IEventStoreAuthorizationValidator
    {
        public Task<EventStoreAuthorizationValidationResult> ValidateAsync(
            EventStoreAuthorizationValidationRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(EventStoreAuthorizationValidationResult.Allowed("validator-1"));
    }

    private sealed class AlwaysAllowedDaprPolicy : IDaprPolicyEvidenceProvider
    {
        public Task<DaprPolicyEvidenceResult> GetEvidenceAsync(
            DaprPolicyEvidenceRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(DaprPolicyEvidenceResult.Allowed("folders", "service_invocation_v1"));
    }

    private sealed class AlwaysReadyValidator : IRepositoryBindingReadinessValidator, IBranchRefPolicyReadinessValidator, IWorkspaceCommitReadinessValidator
    {
        public Task<ProviderReadinessValidationResult> ValidateAsync(
            ProviderReadinessValidationRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ProviderReadinessValidationResult(
                ProviderReadinessResultCode.Allowed,
                "ready",
                "success",
                "none",
                false,
                null,
                "none",
                request.CorrelationId ?? "corr-1",
                request.ProviderBindingRef,
                request.ProviderBindingRef,
                "profile-a",
                null,
                new("snapshot_per_task", DateTimeOffset.UtcNow, "wm-1", false),
                ProviderFailureCategory.None,
                "success"));
    }

    private sealed class StaticGitHubProviderResolver : IProviderCapabilityResolver
    {
        private readonly FakeGitProvider _provider = FakeGitProvider.GitHubLike();

        public Task<IGitProvider?> ResolveAsync(
            string managedTenantId,
            string providerBindingRef,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IGitProvider?>(_provider);
    }

    private sealed class AlwaysSucceedCommitExecutor : IWorkspaceCommitExecutor
    {
        public Task<WorkspaceCommitExecutionResult> CommitAsync(
            WorkspaceCommitExecutionRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(WorkspaceCommitExecutionResult.Succeeded("commitref_0123456789"));
    }

    private sealed class InMemoryReadModelStoreDouble : IReadModelStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
        private readonly Dictionary<string, (string Json, string ETag)> _entries = new(StringComparer.Ordinal);
        private long _etagSequence;

        public IReadOnlyCollection<string> Keys => _entries.Keys.Order(StringComparer.Ordinal).ToArray();

        public string ReadRawJson(string storeName, string key) => _entries[$"{storeName}:{key}"].Json;

        public Task<ReadModelEntry<TValue>> GetAsync<TValue>(
            string storeName,
            string key,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            if (!_entries.TryGetValue($"{storeName}:{key}", out (string Json, string ETag) entry))
            {
                return Task.FromResult(new ReadModelEntry<TValue>(null, null));
            }

            return Task.FromResult(new ReadModelEntry<TValue>(JsonSerializer.Deserialize<TValue>(entry.Json, JsonOptions), entry.ETag));
        }

        public Task SaveAsync<TValue>(
            string storeName,
            string key,
            TValue value,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            _entries[$"{storeName}:{key}"] = (JsonSerializer.Serialize(value, JsonOptions), NextETag());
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
            string composite = $"{storeName}:{key}";
            bool exists = _entries.TryGetValue(composite, out (string Json, string ETag) current);
            bool matches = exists ? string.Equals(current.ETag, etag, StringComparison.Ordinal) : etag.Length == 0;
            if (!matches)
            {
                return Task.FromResult(false);
            }

            _entries[composite] = (JsonSerializer.Serialize(value, JsonOptions), NextETag());
            return Task.FromResult(true);
        }

        private string NextETag() => Interlocked.Increment(ref _etagSequence).ToString(CultureInfo.InvariantCulture);
    }

    private sealed class InProcessProcessForwardingGatewayClient : IEventStoreGatewayClient
    {
        private HttpClient? _client;

        public int ProcessCalls { get; private set; }

        public List<string> DecodedEventPayloads { get; } = [];

        public string? LastRejection { get; private set; }

        public void Attach(HttpClient client) => _client = client;

        public async Task<SubmitCommandResponse> SubmitCommandAsync(
            SubmitCommandRequest request,
            CancellationToken cancellationToken = default)
        {
            HttpClient client = _client ?? throw new InvalidOperationException("Test client not attached.");
            ProcessCalls++;

            CommandEnvelope envelope = new(
                MessageId: request.IdempotencyKey ?? request.MessageId,
                TenantId: request.Tenant,
                Domain: request.Domain,
                AggregateId: request.AggregateId,
                CommandType: request.CommandType,
                Payload: JsonSerializer.SerializeToUtf8Bytes(request.Payload),
                CorrelationId: request.CorrelationId ?? request.MessageId,
                CausationId: request.MessageId,
                UserId: "user-a",
                Extensions: request.Extensions);

            Task<HttpResponseMessage> processTask;
            using (ExecutionContext.SuppressFlow())
            {
                processTask = Task.Run(
                    () => client.PostAsJsonAsync(
                        FoldersServerModule.ProcessRoute,
                        new DomainServiceRequest(envelope, CurrentState: null),
                        cancellationToken),
                    cancellationToken);
            }

            using HttpResponseMessage response = await processTask.ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, body);

            DomainServiceWireResult wire = JsonSerializer.Deserialize<DomainServiceWireResult>(
                body,
                new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            if (wire.IsRejection)
            {
                LastRejection = string.Join(" | ", wire.Events.Select(static e => Encoding.UTF8.GetString(e.Payload)));
            }

            wire.IsRejection.ShouldBeFalse(LastRejection ?? body);
            foreach (var ev in wire.Events)
            {
                DecodedEventPayloads.Add(Encoding.UTF8.GetString(ev.Payload));
            }

            return new SubmitCommandResponse(request.CorrelationId ?? request.MessageId);
        }

        public Task<EventStoreQueryResult> SubmitQueryAsync(
            SubmitQueryRequest request,
            string? ifNoneMatch = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<EventStoreQueryResult<T>> SubmitQueryAsync<T>(
            SubmitQueryRequest request,
            string? ifNoneMatch = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<StreamReadPage> ReadStreamAsync(
            StreamReadRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
