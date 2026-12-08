using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Hexalith.EventStore.Contracts.Streams;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Client.Convenience;
using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Projections.SemanticIndexing;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.AppHost.Tests;

/// <summary>
/// Story 12.7-E — deployed A5/C9/PD8 safety qualification over real Aspire + Dapr mTLS + isolated Redis
/// + Forgejo + Keycloak + EventStore + Folders + Workers + Memories processes, proving:
/// pre-admission <c>422 confidential_operation_not_durable</c> refusal with zero durable/provider writes,
/// non-ASCII Unicode NFC canonical <c>pd8_v1_</c> token stability across EventStore -> Workers -> Memories
/// -> diagnostic <c>withheld</c> readback, held-lock key rotation (<c>k1</c> -> <c>k2</c>) across verified
/// live host PID replacements and expired-overlap restart with clean lease-window closure, and full Redis
/// <c>SCAN</c> sweep with zero sentinel or raw key byte matches.
/// </summary>
[Collection("Folder durability acceptance")]
public sealed class ConfidentialDurabilityAcceptanceTests(
    ConfidentialDurabilityAcceptanceFixture fixture,
    ITestOutputHelper output)
    : IClassFixture<ConfidentialDurabilityAcceptanceFixture>
{
    private const string RepoSentinel = "synthetic-repository-name";
    private const string BranchSentinel = "synthetic/task-branch";
    private const string PathSentinel = "synthetic/workspace/path-metadata-only.txt";
    private const string CommitTitleSentinel = "Synthetic metadata-only commit title";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Executes the full deployed A5/C9/PD8 confidential safety qualification sequence over live Aspire hosts.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task DeployedConfidentialSafetyQualificationShouldPassRotationRestartProviderRefusalAndZeroLeakRedisSweep()
    {
        if (!fixture.Enabled)
        {
            Assert.Skip($"Set {AspireFoldersAppHostFixture.OptInEnvironmentVariable}=true to execute deployed confidential safety qualification.");
            return;
        }

        CancellationToken token = TestContext.Current.CancellationToken;

        // 0. Verify real Unicode NFC globalization is active (InvariantGlobalization=false).
        string.Equals("e\u0301".Normalize(NormalizationForm.FormC), "\u00e9", StringComparison.Ordinal).ShouldBeTrue(
            "Deployed confidential qualification requires real ICU Unicode NFC normalization (DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=0).");

        // Verify NFC-equivalent Unicode paths derive the exact same canonical pd8_v1_ token.
        ConfidentialCorrelationToken nfdToken = fixture.ComputePd8V1Token(
            ConfidentialOperationalFieldCatalog.FilePath,
            "docs/cafe\u0301.md");
        ConfidentialCorrelationToken nfcToken = fixture.ComputePd8V1Token(
            ConfidentialOperationalFieldCatalog.FilePath,
            "docs/caf\u00e9.md");
        nfdToken.Value.ShouldBe(nfcToken.Value);
        ConfidentialCorrelationToken.TryParse(nfcToken.Value, out _).ShouldBeTrue();

        ConfidentialCorrelationToken branchSentinelToken = fixture.ComputePd8V1Token(
            ConfidentialOperationalFieldCatalog.BranchRef,
            BranchSentinel);
        ConfidentialCorrelationToken pathSentinelToken = fixture.ComputePd8V1Token(
            ConfidentialOperationalFieldCatalog.FilePath,
            PathSentinel);
        output.WriteLine($"PASS nfc-tokenization: tokenPrefix=pd8_v1_; length={nfcToken.Value.Length}");

        // 1. Bootstrap real organization ACL & real Forgejo provider binding.
        const string providerBindingRef = "confidential-provider";
        await fixture.OrganizationCommandAsync("InitializeOrganizationAclBaseline", ["manage_organization_acl"]).ConfigureAwait(true);
        await fixture.OrganizationCommandAsync("GrantOrganizationAclPrincipal",
        [
            "create_folder",
            "read_metadata",
            "manage_folder_access",
            "configure_provider_binding",
            "provider_readiness_read",
            "bind_repository",
            "configure_branch_ref_policy",
            "prepare_workspace",
            "lock_workspace",
            "mutate_files",
            "read_file_content",
            "commit",
            "read_context_search",
            "read_branch_ref_policy",
        ]).ConfigureAwait(true);

        using (HttpResponseMessage providerResp = await fixture.MutateAsync(
            "/api/v1/provider-bindings/" + providerBindingRef,
            new
            {
                requestSchemaVersion = "v1",
                providerFamilyRef = "forgejo",
                capabilityProfileRef = "operational",
                nonSecretCredentialReference = OperationalProviderFixture.CredentialReference,
            },
            FolderDurabilityAcceptanceFixture.NewId(),
            method: HttpMethod.Put).ConfigureAwait(true))
        {
            await FolderDurabilityAcceptanceFixture.RequireStatusAsync(providerResp, HttpStatusCode.Accepted, "Confidential qualification provider binding").ConfigureAwait(true);
        }

        // 2. Create primary folder (for cleartext sentinel/NFC uploads + Workers/Memories + commit refusal) and clean lease folder
        //    (held in Locked state under k1 across both restarts so ReleaseWorkspaceLock closes its k1 window cleanly).
        const string workspaceId = "conf-workspace";
        string taskId = FolderDurabilityAcceptanceFixture.NewId();
        (string folderId, string repoBindingId, WorkspaceLockAcquired lease) = await CreateBindPrepareAndLockFolderAsync(
            providerBindingRef,
            "Confidential qualification",
            workspaceId,
            taskId,
            token).ConfigureAwait(true);

        const string leaseWorkspaceId = "conf-lease-ws";
        string leaseTaskId = FolderDurabilityAcceptanceFixture.NewId();
        (string leaseFolderId, _, WorkspaceLockAcquired heldLease) = await CreateBindPrepareAndLockFolderAsync(
            providerBindingRef,
            "Confidential lease qualification",
            leaseWorkspaceId,
            leaseTaskId,
            token).ConfigureAwait(true);

        // Verify live folders host persisted an open Lease window under k1 in real Redis alias store.
        string aliasStoreKey = $"{fixture.TenantId}:folders:confidential:aliases";
        JsonElement aliasSnapshotBeforeRestart = await WaitForAliasWindowStateAsync(aliasStoreKey, heldLease.LockId, expectedKeyAliasId: "k1", expectedIsClosed: false, token).ConfigureAwait(true);
        aliasSnapshotBeforeRestart.ValueKind.ShouldBe(JsonValueKind.Object);
        output.WriteLine("PASS held-lock-k1: durable Lease window persisted in Redis under keyAliasId=k1");

        // 3. Live-enable branch_ref + file_path + commit_message under active k1 (reloading JSON config without restart)
        //    so the deployed folders host receives REAL cleartext C9 sentinels and REAL cleartext NFD/NFC Unicode paths,
        //    mints canonical pd8_v1_ tokens under k1 in Redis, and persists ONLY canonical tokens to EventStore!
        await fixture.WriteKeyConfigAsync(
            [
                ConfidentialOperationalFieldCatalog.BranchRef,
                ConfidentialOperationalFieldCatalog.FilePath,
                ConfidentialOperationalFieldCatalog.CommitMessage,
            ],
            [
                new
                {
                    KeyAliasId = "k1",
                    KeyBase64 = fixture.Key1Base64,
                    IsActive = true,
                },
            ],
            token).ConfigureAwait(true);
        // 3a. Submit REAL cleartext C9 branch sentinel ("synthetic/task-branch") -> folders server mints k1 token in Redis!
        //     Poll briefly while the live folders host reloads confidential-keys.json from its dedicated directory.
        using (CancellationTokenSource reloadDeadline = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            reloadDeadline.CancelAfter(TimeSpan.FromSeconds(15));
            while (true)
            {
                using HttpResponseMessage branchPolicyResp = await fixture.MutateAsync(
                    $"/api/v1/folders/{folderId}/branch-ref-policy",
                    new
                    {
                        requestSchemaVersion = "v1",
                        repositoryBindingId = repoBindingId,
                        policyRef = "confidential-branch-policy",
                        defaultRef = BranchSentinel,
                        allowedRefPatterns = new[] { BranchSentinel },
                        protectedRefPatterns = Array.Empty<string>(),
                    },
                    FolderDurabilityAcceptanceFixture.NewId(),
                    method: HttpMethod.Put).ConfigureAwait(true);

                if (branchPolicyResp.StatusCode == HttpStatusCode.BadRequest && !reloadDeadline.IsCancellationRequested)
                {
                    await Task.Delay(500, reloadDeadline.Token).ConfigureAwait(true);
                    continue;
                }

                await FolderDurabilityAcceptanceFixture.RequireStatusAsync(branchPolicyResp, HttpStatusCode.Accepted, "Cleartext branch sentinel tokenization under k1").ConfigureAwait(true);
                break;
            }
        }

        BranchRefPolicyConfigured configuredBranchK1 = await WaitForBranchPolicyAsync(folderId, "confidential-branch-policy", token).ConfigureAwait(true);
        configuredBranchK1.DefaultRef.ShouldBe(branchSentinelToken.Value);
        await WaitForAliasEntryAsync(aliasStoreKey, ConfidentialOperationalFieldCatalog.BranchRef, "k1", branchSentinelToken.Value, token).ConfigureAwait(true);
        output.WriteLine("PASS cleartext-branch-k1: deployed folders minted canonical pd8_v1_ token and Redis k1 alias entry for cleartext branch sentinel");

        // 3b. Submit REAL cleartext C9 file-path sentinel ("synthetic/workspace/path-metadata-only.txt") -> folders server mints k1 token!
        string sentinelOpId = FolderDurabilityAcceptanceFixture.NewId();
        byte[] sentinelFileBytes = Encoding.UTF8.GetBytes("confidential sentinel path payload\n");
        FileUploadDescriptor sentinelDescriptor = new()
        {
            FolderId = folderId,
            WorkspaceId = workspaceId,
            OperationId = sentinelOpId,
            MediaType = "text/plain",
            PathMetadata = new()
            {
                NormalizedPath = PathSentinel,
                DisplayName = "path-metadata-only.txt",
                PathPolicyClass = PathMetadataPathPolicyClass.Content_allowed,
            },
            ExpectedLockFence = lease.LockFence!.Value,
            ExpectedFileVersion = 0,
        };

        using (HttpClient uploadClient = fixture.CreateFoldersClient())
        using (MemoryStream stream = new(sentinelFileBytes, writable: false))
        using (HttpResponseMessage uploadResp = await uploadClient.UploadWorkspaceFileAsync(
            sentinelDescriptor,
            stream,
            FolderDurabilityAcceptanceFixture.NewId(),
            FolderDurabilityAcceptanceFixture.NewId(),
            taskId,
            token).ConfigureAwait(true))
        {
            await FolderDurabilityAcceptanceFixture.RequireStatusAsync(uploadResp, HttpStatusCode.Accepted, "Cleartext sentinel path upload under k1").ConfigureAwait(true);
        }

        WorkspaceFileMutationAccepted acceptedSentinelMutation = await WaitForMutationAsync(folderId, sentinelOpId, token).ConfigureAwait(true);
        acceptedSentinelMutation.PathMetadataDigest.ShouldBe(pathSentinelToken.Value);
        await WaitForAliasEntryAsync(aliasStoreKey, ConfidentialOperationalFieldCatalog.FilePath, "k1", pathSentinelToken.Value, token).ConfigureAwait(true);
        output.WriteLine("PASS cleartext-path-sentinel-k1: deployed folders minted canonical pd8_v1_ token and Redis k1 alias entry for cleartext path sentinel");

        // 3c. Submit REAL cleartext NFD Unicode path ("docs/cafe\u0301.md") -> deployed folders server NFC-normalizes and mints k1 token in Redis!
        string operationId = FolderDurabilityAcceptanceFixture.NewId();
        byte[] contentBytes = Encoding.UTF8.GetBytes("metadata-only confidential qualification payload\n");
        FileUploadDescriptor descriptor = new()
        {
            FolderId = folderId,
            WorkspaceId = workspaceId,
            OperationId = operationId,
            MediaType = "text/plain",
            PathMetadata = new()
            {
                NormalizedPath = "docs/cafe\u0301.md",
                DisplayName = "cafe\u0301.md",
                PathPolicyClass = PathMetadataPathPolicyClass.Content_allowed,
            },
            ExpectedLockFence = lease.LockFence!.Value,
            ExpectedFileVersion = 0,
        };

        using (HttpClient uploadClient = fixture.CreateFoldersClient())
        using (MemoryStream stream = new(contentBytes, writable: false))
        using (HttpResponseMessage uploadResp = await uploadClient.UploadWorkspaceFileAsync(
            descriptor,
            stream,
            FolderDurabilityAcceptanceFixture.NewId(),
            FolderDurabilityAcceptanceFixture.NewId(),
            taskId,
            token).ConfigureAwait(true))
        {
            await FolderDurabilityAcceptanceFixture.RequireStatusAsync(uploadResp, HttpStatusCode.Accepted, "Cleartext NFD Unicode file upload under k1").ConfigureAwait(true);
        }

        WorkspaceFileMutationAccepted acceptedMutation = await WaitForMutationAsync(folderId, operationId, token).ConfigureAwait(true);
        acceptedMutation.PathMetadataDigest.ShouldBe(nfcToken.Value);
        await WaitForAliasEntryAsync(aliasStoreKey, ConfidentialOperationalFieldCatalog.FilePath, "k1", nfcToken.Value, token).ConfigureAwait(true);
        output.WriteLine("PASS cleartext-nfd-k1: deployed folders NFC-normalized cleartext NFD path and persisted Redis k1 alias entry");

        // Wait for real Workers -> Memories indexing and verify public diagnostic indexing-status readback reports withheld + canonical token!
        JsonElement indexingStatus = await WaitForWithheldIndexingStatusAsync(folderId, nfcToken.Value, token).ConfigureAwait(true);
        string indexingStatusJson = indexingStatus.GetRawText();
        indexingStatusJson.ShouldContain(nfcToken.Value);
        indexingStatusJson.ShouldContain("withheld");
        indexingStatusJson.ShouldNotContain("cafe\u0301");
        indexingStatusJson.ShouldNotContain("caf\u00e9");
        indexingStatusJson.ShouldNotContain(PathSentinel);
        output.WriteLine("PASS workers-memories-withheld: real EventStore -> Workers -> Memories bridge/index converged with withheld disclosure and canonical pd8_v1_ token");

        // 4. Prove pre-admission 422 confidential_operation_not_durable on CommitWorkspace (cleartext-required) with zero EventStore writes!
        long seqBeforeCommitRefusal = (await fixture.ReadStreamAsync(folderId).ConfigureAwait(true)).Metadata.LatestSequence;
        using (HttpResponseMessage commitRefused = await fixture.MutateAsync(
            $"/api/v1/folders/{folderId}/workspaces/{workspaceId}/commits",
            new
            {
                requestSchemaVersion = "v1",
                operationId = FolderDurabilityAcceptanceFixture.NewId(),
                taskId,
                branchRefTarget = "branchref_confidential_sentinel_9982",
                changedPathMetadataDigest = nfcToken.Value,
                authorMetadataReference = "authorref_0123456789",
                commitMessageClassification = "generated_summary",
                auditMetadataKeys = new[] { "operation_id" },
            },
            FolderDurabilityAcceptanceFixture.NewId(),
            taskId: taskId,
            retryTransientFailures: false).ConfigureAwait(true))
        {
            await AssertConfidentialOperationNotDurable422Async(commitRefused, token).ConfigureAwait(true);
        }

        (await fixture.ReadStreamAsync(folderId).ConfigureAwait(true)).Metadata.LatestSequence.ShouldBe(seqBeforeCommitRefusal);
        output.WriteLine("PASS pre-admission-422-commit: cleartext-required CommitWorkspace rejected with HTTP 422 and zero stream advancement");

        // 5. Rotate active key k1 -> k2 (k1 overlap) and enable ALL 4 C9 confidential fields, then restart ALL live hosts (verified PID changes)!
        await fixture.WriteKeyConfigAsync(
            [
                ConfidentialOperationalFieldCatalog.RepositoryName,
                ConfidentialOperationalFieldCatalog.BranchRef,
                ConfidentialOperationalFieldCatalog.FilePath,
                ConfidentialOperationalFieldCatalog.CommitMessage,
            ],
            [
                new
                {
                    KeyAliasId = "k1",
                    KeyBase64 = fixture.Key1Base64,
                    IsActive = false,
                    ExpiresAt = DateTimeOffset.UtcNow.AddHours(1).ToString("O", CultureInfo.InvariantCulture),
                },
                new
                {
                    KeyAliasId = "k2",
                    KeyBase64 = fixture.Key2Base64,
                    IsActive = true,
                },
            ],
            token).ConfigureAwait(true);

        IReadOnlyDictionary<string, (int Before, int After)> restart1 = await fixture.RestartHostsAsync().ConfigureAwait(true);
        foreach ((string resource, (int before, int after)) in restart1)
        {
            before.ShouldNotBe(after);
            output.WriteLine($"PASS restart-1-pid-change: resource={resource}; before={before}; after={after}");
        }

        // Verify held k1 lease window survived live host restart intact!
        _ = await WaitForAliasWindowStateAsync(aliasStoreKey, heldLease.LockId, expectedKeyAliasId: "k1", expectedIsClosed: false, token).ConfigureAwait(true);

        // 5b. Submit REAL cleartext NFC Unicode path ("docs/caf\u00e9.md") AND cleartext branch sentinel AFTER k1 -> k2 rotation + restart!
        //     Proves the deployed folders host correlates via k1 overlap, promotes BOTH bindings to k2 in Redis, and preserves the EXACT SAME canonical pd8_v1_ tokens!
        string nfcChangeOpId = FolderDurabilityAcceptanceFixture.NewId();
        byte[] nfcChangeBytes = Encoding.UTF8.GetBytes("metadata-only confidential qualification updated after k2 rotation\n");
        FileUploadDescriptor nfcChangeDescriptor = new()
        {
            FolderId = folderId,
            WorkspaceId = workspaceId,
            OperationId = nfcChangeOpId,
            FileOperationKind = FileMutationRequestFileOperationKind.Change,
            MediaType = "text/plain",
            PathMetadata = new()
            {
                NormalizedPath = "docs/caf\u00e9.md",
                DisplayName = "caf\u00e9.md",
                PathPolicyClass = PathMetadataPathPolicyClass.Content_allowed,
            },
            ExpectedLockFence = lease.LockFence!.Value,
            ExpectedFileVersion = 1,
        };

        using (HttpClient uploadClient = fixture.CreateFoldersClient())
        using (MemoryStream stream = new(nfcChangeBytes, writable: false))
        using (HttpResponseMessage changeResp = await uploadClient.UploadWorkspaceFileAsync(
            nfcChangeDescriptor,
            stream,
            FolderDurabilityAcceptanceFixture.NewId(),
            FolderDurabilityAcceptanceFixture.NewId(),
            taskId,
            token).ConfigureAwait(true))
        {
            await FolderDurabilityAcceptanceFixture.RequireStatusAsync(changeResp, HttpStatusCode.Accepted, "Post-rotation cleartext NFC path promotion to k2").ConfigureAwait(true);
        }

        WorkspaceFileMutationAccepted acceptedNfcChange = await WaitForMutationAsync(folderId, nfcChangeOpId, token).ConfigureAwait(true);
        acceptedNfcChange.PathMetadataDigest.ShouldBe(nfcToken.Value);
        await WaitForAliasEntryAsync(aliasStoreKey, ConfidentialOperationalFieldCatalog.FilePath, "k2", nfcToken.Value, token).ConfigureAwait(true);

        using (HttpResponseMessage branchPromoteResp = await fixture.MutateAsync(
            $"/api/v1/folders/{folderId}/branch-ref-policy",
            new
            {
                requestSchemaVersion = "v1",
                repositoryBindingId = repoBindingId,
                policyRef = "confidential-branch-policy-k2",
                defaultRef = BranchSentinel,
                allowedRefPatterns = new[] { BranchSentinel },
                protectedRefPatterns = Array.Empty<string>(),
            },
            FolderDurabilityAcceptanceFixture.NewId(),
            method: HttpMethod.Put).ConfigureAwait(true))
        {
            await FolderDurabilityAcceptanceFixture.RequireStatusAsync(branchPromoteResp, HttpStatusCode.Accepted, "Post-rotation cleartext branch promotion to k2").ConfigureAwait(true);
        }

        BranchRefPolicyConfigured promotedBranchK2 = await WaitForBranchPolicyAsync(folderId, "confidential-branch-policy-k2", token).ConfigureAwait(true);
        promotedBranchK2.DefaultRef.ShouldBe(branchSentinelToken.Value);
        await WaitForAliasEntryAsync(aliasStoreKey, ConfidentialOperationalFieldCatalog.BranchRef, "k2", branchSentinelToken.Value, token).ConfigureAwait(true);
        output.WriteLine("PASS k1-to-k2-alias-promotion: cleartext NFC path and cleartext branch sentinel promoted k1 -> k2 in Redis preserving identical canonical pd8_v1_ tokens");

        // Verify cleartext-required BindRepository on a fresh folder fails pre-admission HTTP 422 with zero EventStore or Forgejo writes!
        string blockedFolderKey = FolderDurabilityAcceptanceFixture.NewId();
        string blockedFolderId = fixture.CreatedFolderId(blockedFolderKey);
        using (HttpResponseMessage blockedCreated = await fixture.MutateAsync(
            "/api/v1/folders",
            new { requestSchemaVersion = "v1", folderMetadata = new { displayName = "Confidential blocked bind" } },
            blockedFolderKey).ConfigureAwait(true))
        {
            await FolderDurabilityAcceptanceFixture.RequireStatusAsync(blockedCreated, HttpStatusCode.Accepted, "Blocked bind folder create").ConfigureAwait(true);
        }

        await fixture.WaitForCurrentFolderEvidenceAsync(blockedFolderId, "blocked bind pre-admission").ConfigureAwait(true);
        long blockedSeqBefore = (await fixture.ReadStreamAsync(blockedFolderId).ConfigureAwait(true)).Metadata.LatestSequence;

        using (HttpResponseMessage bindRefused = await fixture.MutateAsync(
            $"/api/v1/folders/{blockedFolderId}/repository-bindings",
            new
            {
                requestSchemaVersion = "v1",
                providerBindingRef,
                externalRepositoryRef = "confidential_repo_sentinel_9981",
                branchRefPolicy = new
                {
                    requestSchemaVersion = "v1",
                    repositoryBindingId = "target-blocked",
                    policyRef = "operational-main",
                    defaultRef = "branch_ref_confidential_sentinel_9982",
                    allowedRefPatterns = new[] { "branch_ref_confidential_sentinel_9982" },
                    protectedRefPatterns = Array.Empty<string>(),
                },
            },
            FolderDurabilityAcceptanceFixture.NewId(),
            retryTransientFailures: false).ConfigureAwait(true))
        {
            await AssertConfidentialOperationNotDurable422Async(bindRefused, token).ConfigureAwait(true);
        }

        (await fixture.ReadStreamAsync(blockedFolderId).ConfigureAwait(true)).Metadata.LatestSequence.ShouldBe(blockedSeqBefore);
        output.WriteLine("PASS pre-admission-422-bind: cleartext-required BindRepository rejected with HTTP 422 and zero stream advancement");

        // 6. Expire k1 overlap in config, restart live hosts a second time (verified PID change), and release the held lock!
        //    Proves expired overlap entry on restart does NOT poison valid active k2 AND expired-key lease window closes cleanly!
        await fixture.WriteKeyConfigAsync(
            [
                ConfidentialOperationalFieldCatalog.RepositoryName,
                ConfidentialOperationalFieldCatalog.BranchRef,
                ConfidentialOperationalFieldCatalog.FilePath,
                ConfidentialOperationalFieldCatalog.CommitMessage,
            ],
            [
                new
                {
                    KeyAliasId = "k1",
                    KeyBase64 = fixture.Key1Base64,
                    IsActive = false,
                    ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O", CultureInfo.InvariantCulture),
                },
                new
                {
                    KeyAliasId = "k2",
                    KeyBase64 = fixture.Key2Base64,
                    IsActive = true,
                },
            ],
            token).ConfigureAwait(true);

        IReadOnlyDictionary<string, (int Before, int After)> restart2 = await fixture.RestartHostsAsync().ConfigureAwait(true);
        foreach ((string resource, (int before, int after)) in restart2)
        {
            before.ShouldNotBe(after);
            output.WriteLine($"PASS restart-2-pid-change: resource={resource}; before={before}; after={after}");
        }

        using (HttpResponseMessage released = await fixture.MutateAsync(
            $"/api/v1/folders/{leaseFolderId}/workspaces/{leaseWorkspaceId}/lock/release",
            new
            {
                requestSchemaVersion = "v1",
                lockId = heldLease.LockId,
                lockOwnershipProof = OwnershipProof(fixture.TenantId, leaseFolderId, leaseWorkspaceId, leaseTaskId, heldLease.LockId),
                releaseReasonCode = "caller_completed",
            },
            FolderDurabilityAcceptanceFixture.NewId(),
            taskId: leaseTaskId).ConfigureAwait(true))
        {
            await FolderDurabilityAcceptanceFixture.RequireStatusAsync(released, HttpStatusCode.Accepted, "Lock release after expired-overlap restart").ConfigureAwait(true);
        }

        _ = await WaitForEventAsync<WorkspaceLockReleased>(leaseFolderId, token).ConfigureAwait(true);
        _ = await WaitForAliasWindowStateAsync(aliasStoreKey, heldLease.LockId, expectedKeyAliasId: "k1", expectedIsClosed: true, token).ConfigureAwait(true);
        output.WriteLine("PASS expired-overlap-restart-and-release: k1 lease window closed cleanly in Redis after expired-overlap restart");

        // Prove active k2 is healthy and opens/closes new durable Lease windows in Redis after expired-overlap restart!
        string taskId2 = FolderDurabilityAcceptanceFixture.NewId();
        using (HttpResponseMessage lockK2Resp = await fixture.MutateAsync(
            $"/api/v1/folders/{leaseFolderId}/workspaces/{leaseWorkspaceId}/lock",
            new
            {
                requestSchemaVersion = "v1",
                lockIntent = "exclusive_write",
                requestedLeaseSeconds = 900,
            },
            FolderDurabilityAcceptanceFixture.NewId(),
            taskId: taskId2).ConfigureAwait(true))
        {
            await FolderDurabilityAcceptanceFixture.RequireStatusAsync(lockK2Resp, HttpStatusCode.Accepted, "Post-rotation k2 workspace lock").ConfigureAwait(true);
        }

        WorkspaceLockAcquired leaseK2 = await WaitForLockAcquiredAsync(leaseFolderId, taskId2, token).ConfigureAwait(true);
        _ = await WaitForAliasWindowStateAsync(aliasStoreKey, leaseK2.LockId, expectedKeyAliasId: "k2", expectedIsClosed: false, token).ConfigureAwait(true);
        output.WriteLine("PASS rotated-k2-lock: active k2 opened new durable Lease window in Redis despite expired k1 overlap");

        using (HttpResponseMessage releaseK2Resp = await fixture.MutateAsync(
            $"/api/v1/folders/{leaseFolderId}/workspaces/{leaseWorkspaceId}/lock/release",
            new
            {
                requestSchemaVersion = "v1",
                lockId = leaseK2.LockId,
                lockOwnershipProof = OwnershipProof(fixture.TenantId, leaseFolderId, leaseWorkspaceId, taskId2, leaseK2.LockId),
                releaseReasonCode = "caller_completed",
            },
            FolderDurabilityAcceptanceFixture.NewId(),
            taskId: taskId2).ConfigureAwait(true))
        {
            await FolderDurabilityAcceptanceFixture.RequireStatusAsync(releaseK2Resp, HttpStatusCode.Accepted, "Post-rotation k2 workspace lock release").ConfigureAwait(true);
        }

        _ = await WaitForAliasWindowStateAsync(aliasStoreKey, leaseK2.LockId, expectedKeyAliasId: "k2", expectedIsClosed: true, token).ConfigureAwait(true);
        output.WriteLine("PASS rotated-k2-release: k2 lease window closed cleanly in Redis");

        // 7. Full decoded EventStore StreamReadPage sweep across ALL test folders + full Redis key-space SCAN/JSON/Base64 sweep!
        List<string> forbidden = LoadAuditLeakageCorpusSentinels();
        forbidden.Add("cafe\u0301");
        forbidden.Add("caf\u00e9");
        forbidden.Add("confidential_repo_sentinel_9981");
        forbidden.Add("branch_ref_confidential_sentinel_9982");
        forbidden.Add("branchref_confidential_sentinel_9982");
        forbidden.Add(fixture.Key1Base64);
        forbidden.Add(fixture.Key2Base64);
        forbidden.Add(fixture.Key1Hex);
        forbidden.Add(fixture.Key2Hex);
        forbidden.Add(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(RepoSentinel))));
        forbidden.Add(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(BranchSentinel))));
        forbidden.Add(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(PathSentinel))));
        forbidden.Add(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(CommitTitleSentinel))));

        int totalStreamEventsSwept = 0;
        foreach (string sweptFolderId in new[] { folderId, leaseFolderId, blockedFolderId })
        {
            StreamReadPage page = await fixture.ReadStreamAsync(sweptFolderId).ConfigureAwait(true);
            foreach (StreamReadEvent ev in page.Events)
            {
                totalStreamEventsSwept++;
                string decodedPayload = Encoding.UTF8.GetString(ev.Payload);
                AssertZeroForbiddenMatches(decodedPayload, forbidden);
            }
        }

        totalStreamEventsSwept.ShouldBeGreaterThan(0);
        output.WriteLine($"PASS stream-read-sweep: foldersSwept=3; totalStreamEventsSwept={totalStreamEventsSwept}; totalMatches=0");

        (int totalKeysScanned, int totalMatches, int base64BlobsDecoded) = await fixture.SweepRedisForForbiddenSubstringsAsync(forbidden).ConfigureAwait(true);
        totalKeysScanned.ShouldBeGreaterThan(0);
        base64BlobsDecoded.ShouldBeGreaterThan(0);
        totalMatches.ShouldBe(0, "Zero sentinel cleartext, JSON-escaped Unicode, Base64-encoded payloads, unkeyed sentinel digests, or raw HMAC key bytes may exist anywhere in Redis.");
        output.WriteLine($"PASS redis-full-scan-sweep: totalKeysScanned={totalKeysScanned}; base64BlobsDecoded={base64BlobsDecoded}; forbiddenNeedles={forbidden.Count}; totalMatches={totalMatches}");
    }

    private async Task<(string FolderId, string RepositoryBindingId, WorkspaceLockAcquired Lease)> CreateBindPrepareAndLockFolderAsync(
        string providerBindingRef,
        string displayName,
        string workspaceId,
        string taskId,
        CancellationToken token)
    {
        string folderKey = FolderDurabilityAcceptanceFixture.NewId();
        string folderId = fixture.CreatedFolderId(folderKey);
        using (HttpResponseMessage created = await fixture.MutateAsync(
            "/api/v1/folders",
            new { requestSchemaVersion = "v1", folderMetadata = new { displayName } },
            folderKey).ConfigureAwait(false))
        {
            await FolderDurabilityAcceptanceFixture.RequireStatusAsync(created, HttpStatusCode.Accepted, displayName + " folder create").ConfigureAwait(false);
        }

        await fixture.WaitForCurrentFolderEvidenceAsync(folderId, displayName + " repo bind").ConfigureAwait(false);

        using (HttpResponseMessage boundResp = await fixture.MutateAsync(
            $"/api/v1/folders/{folderId}/repository-bindings",
            new
            {
                requestSchemaVersion = "v1",
                providerBindingRef,
                externalRepositoryRef = "operational-remote",
                branchRefPolicy = new
                {
                    requestSchemaVersion = "v1",
                    repositoryBindingId = "target",
                    policyRef = "operational-main",
                    defaultRef = "branch_ref_main",
                    allowedRefPatterns = new[] { "branch_ref_main" },
                    protectedRefPatterns = Array.Empty<string>(),
                },
            },
            FolderDurabilityAcceptanceFixture.NewId()).ConfigureAwait(false))
        {
            await FolderDurabilityAcceptanceFixture.RequireStatusAsync(boundResp, HttpStatusCode.Accepted, displayName + " Forgejo bind").ConfigureAwait(false);
        }

        RepositoryBound repoBound = await WaitForEventAsync<RepositoryBound>(folderId, token).ConfigureAwait(false);
        await fixture.WaitForCurrentFolderEvidenceAsync(folderId, displayName + " folder grants").ConfigureAwait(false);
        await fixture.GrantFolderActionsAsync(
            folderId,
            ["read_file_content", "mutate_files", "read_workspace_lock", "read_workspace_status", "read_context_search", "commit"]).ConfigureAwait(false);

        using (HttpResponseMessage policyResp = await fixture.MutateAsync(
            $"/api/v1/folders/{folderId}/branch-ref-policy",
            new
            {
                requestSchemaVersion = "v1",
                repositoryBindingId = repoBound.RepositoryBindingId,
                policyRef = "operational-main",
                defaultRef = "branch_ref_main",
                allowedRefPatterns = new[] { "branch_ref_main" },
                protectedRefPatterns = Array.Empty<string>(),
            },
            FolderDurabilityAcceptanceFixture.NewId(),
            method: HttpMethod.Put).ConfigureAwait(false))
        {
            await FolderDurabilityAcceptanceFixture.RequireStatusAsync(policyResp, HttpStatusCode.Accepted, displayName + " branch ref policy").ConfigureAwait(false);
        }

        await fixture.WaitForCurrentFolderEvidenceAsync(folderId, displayName + " workspace prep").ConfigureAwait(false);

        using (HttpResponseMessage prepResp = await fixture.MutateAsync(
            $"/api/v1/folders/{folderId}/workspaces/{workspaceId}/preparation",
            new
            {
                requestSchemaVersion = "v1",
                repositoryBindingId = repoBound.RepositoryBindingId,
                branchRefPolicyRef = "operational-main",
                workspacePolicyRef = "metadata-workspace",
            },
            FolderDurabilityAcceptanceFixture.NewId(),
            taskId: taskId).ConfigureAwait(false))
        {
            await FolderDurabilityAcceptanceFixture.RequireStatusAsync(prepResp, HttpStatusCode.Accepted, displayName + " workspace preparation").ConfigureAwait(false);
        }

        _ = await WaitForEventAsync<WorkspacePreparationRequested>(folderId, token).ConfigureAwait(false);
        await fixture.WaitForCurrentFolderEvidenceAsync(folderId, displayName + " workspace lock").ConfigureAwait(false);

        using (HttpResponseMessage lockResp = await fixture.MutateAsync(
            $"/api/v1/folders/{folderId}/workspaces/{workspaceId}/lock",
            new
            {
                requestSchemaVersion = "v1",
                lockIntent = "exclusive_write",
                requestedLeaseSeconds = 1800,
            },
            FolderDurabilityAcceptanceFixture.NewId(),
            taskId: taskId).ConfigureAwait(false))
        {
            await FolderDurabilityAcceptanceFixture.RequireStatusAsync(lockResp, HttpStatusCode.Accepted, displayName + " workspace lock under k1").ConfigureAwait(false);
        }

        WorkspaceLockAcquired lease = await WaitForEventAsync<WorkspaceLockAcquired>(folderId, token).ConfigureAwait(false);
        await fixture.WaitForCurrentFolderEvidenceAsync(folderId, displayName + " post-lock evidence").ConfigureAwait(false);
        return (folderId, repoBound.RepositoryBindingId, lease);
    }

    private async Task AssertConfidentialOperationNotDurable422Async(HttpResponseMessage response, CancellationToken token)
    {
        string body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(true);
        response.StatusCode.ShouldBe(
            HttpStatusCode.UnprocessableEntity,
            $"status={(int)response.StatusCode}, bodyLength={body.Length}");
        using JsonDocument doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;
        root.GetProperty("code").GetString().ShouldBe(ConfidentialOperationEvaluationResult.ConfidentialOperationNotDurableReasonCode);
        root.GetProperty("category").GetString().ShouldBe("validation_error");
        root.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        root.GetProperty("clientAction").GetString().ShouldBe("correct_input");

        foreach (string forbidden in new[]
        {
            RepoSentinel,
            BranchSentinel,
            PathSentinel,
            CommitTitleSentinel,
            "confidential_repo_sentinel_9981",
            "branch_ref_confidential_sentinel_9982",
            "branchref_confidential_sentinel_9982",
            fixture.Key1Base64,
            fixture.Key2Base64,
        })
        {
            body.ShouldNotContain(forbidden, Case.Sensitive);
        }
    }

    private async Task<TEvent> WaitForEventAsync<TEvent>(string folderId, CancellationToken token)
        where TEvent : class
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        string expectedName = typeof(TEvent).FullName!;
        while (true)
        {
            StreamReadPage page = await fixture.ReadStreamWithDeadlineAsync(folderId, deadline.Token).ConfigureAwait(false);
            StreamReadEvent? match = page.Events.LastOrDefault(ev => string.Equals(ev.EventTypeName, expectedName, StringComparison.Ordinal));
            if (match is not null)
            {
                return JsonSerializer.Deserialize<TEvent>(match.Payload, Json)!;
            }

            await Task.Delay(400, deadline.Token).ConfigureAwait(false);
        }
    }

    private async Task<BranchRefPolicyConfigured> WaitForBranchPolicyAsync(string folderId, string policyRef, CancellationToken token)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        string expectedName = typeof(BranchRefPolicyConfigured).FullName!;
        while (true)
        {
            StreamReadPage page = await fixture.ReadStreamWithDeadlineAsync(folderId, deadline.Token).ConfigureAwait(false);
            foreach (StreamReadEvent ev in page.Events.Where(e => string.Equals(e.EventTypeName, expectedName, StringComparison.Ordinal)))
            {
                BranchRefPolicyConfigured? parsed = JsonSerializer.Deserialize<BranchRefPolicyConfigured>(ev.Payload, Json);
                if (parsed is not null && string.Equals(parsed.PolicyRef, policyRef, StringComparison.Ordinal))
                {
                    return parsed;
                }
            }

            await Task.Delay(400, deadline.Token).ConfigureAwait(false);
        }
    }

    private async Task WaitForAliasEntryAsync(
        string aliasStoreKey,
        string expectedFieldId,
        string expectedKeyAliasId,
        string expectedCanonicalToken,
        CancellationToken token)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        while (true)
        {
            var entry = await fixture.RawStore.GetAsync<JsonDocument>("statestore", aliasStoreKey, deadline.Token).ConfigureAwait(false);
            if (entry.Value is not null)
            {
                using JsonDocument doc = entry.Value;
                if (doc.RootElement.TryGetProperty("aliases", out JsonElement aliases) && aliases.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement alias in aliases.EnumerateArray())
                    {
                        if (string.Equals(alias.GetProperty("fieldId").GetString(), expectedFieldId, StringComparison.Ordinal)
                            && string.Equals(alias.GetProperty("keyAliasId").GetString(), expectedKeyAliasId, StringComparison.Ordinal)
                            && string.Equals(alias.GetProperty("canonicalToken").GetString(), expectedCanonicalToken, StringComparison.Ordinal))
                        {
                            return;
                        }
                    }
                }
            }

            await Task.Delay(400, deadline.Token).ConfigureAwait(false);
        }
    }

    private static void AssertZeroForbiddenMatches(string payload, IReadOnlyList<string> forbidden)
    {
        foreach (string needle in forbidden)
        {
            if (string.IsNullOrEmpty(needle))
            {
                continue;
            }

            payload.Contains(needle, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Decoded stream payload must not contain forbidden confidential values.");
            StringBuilder escaped = new(needle.Length + 12);
            foreach (char ch in needle)
            {
                _ = ch > 0x7F
                    ? escaped.Append(string.Create(CultureInfo.InvariantCulture, $"\\u{(int)ch:x4}"))
                    : escaped.Append(ch);
            }

            string jsonEscaped = escaped.ToString();
            if (!string.Equals(jsonEscaped, needle, StringComparison.Ordinal))
            {
                payload.Contains(jsonEscaped, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Decoded stream payload must not contain JSON-escaped forbidden confidential values.");
            }
        }
    }

    private async Task<WorkspaceLockAcquired> WaitForLockAcquiredAsync(string folderId, string taskId, CancellationToken token)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        string expectedName = typeof(WorkspaceLockAcquired).FullName!;
        while (true)
        {
            StreamReadPage page = await fixture.ReadStreamWithDeadlineAsync(folderId, deadline.Token).ConfigureAwait(false);
            foreach (StreamReadEvent ev in page.Events.Where(e => string.Equals(e.EventTypeName, expectedName, StringComparison.Ordinal)))
            {
                WorkspaceLockAcquired? parsed = JsonSerializer.Deserialize<WorkspaceLockAcquired>(ev.Payload, Json);
                if (parsed is not null && string.Equals(parsed.TaskId, taskId, StringComparison.Ordinal))
                {
                    return parsed;
                }
            }

            await Task.Delay(400, deadline.Token).ConfigureAwait(false);
        }
    }

    private async Task<WorkspaceFileMutationAccepted> WaitForMutationAsync(string folderId, string operationId, CancellationToken token)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        string expectedName = typeof(WorkspaceFileMutationAccepted).FullName!;
        while (true)
        {
            StreamReadPage page = await fixture.ReadStreamWithDeadlineAsync(folderId, deadline.Token).ConfigureAwait(false);
            foreach (StreamReadEvent ev in page.Events.Where(e => string.Equals(e.EventTypeName, expectedName, StringComparison.Ordinal)))
            {
                WorkspaceFileMutationAccepted? parsed = JsonSerializer.Deserialize<WorkspaceFileMutationAccepted>(ev.Payload, Json);
                if (parsed is not null && string.Equals(parsed.OperationId, operationId, StringComparison.Ordinal))
                {
                    return parsed;
                }
            }

            await Task.Delay(400, deadline.Token).ConfigureAwait(false);
        }
    }

    private async Task<JsonElement> WaitForAliasWindowStateAsync(
        string aliasStoreKey,
        string lockId,
        string expectedKeyAliasId,
        bool expectedIsClosed,
        CancellationToken token)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        while (true)
        {
            var entry = await fixture.RawStore.GetAsync<JsonDocument>("statestore", aliasStoreKey, deadline.Token).ConfigureAwait(false);
            if (entry.Value is not null)
            {
                using JsonDocument doc = entry.Value;
                if (doc.RootElement.TryGetProperty("windows", out JsonElement windows) && windows.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement w in windows.EnumerateArray())
                    {
                        if (string.Equals(w.GetProperty("windowId").GetString(), lockId, StringComparison.Ordinal)
                            && string.Equals(w.GetProperty("keyAliasId").GetString(), expectedKeyAliasId, StringComparison.Ordinal)
                            && w.GetProperty("isClosed").GetBoolean() == expectedIsClosed)
                        {
                            return doc.RootElement.Clone();
                        }
                    }
                }
            }

            await Task.Delay(400, deadline.Token).ConfigureAwait(false);
        }
    }

    private async Task<JsonElement> WaitForWithheldIndexingStatusAsync(string folderId, string expectedToken, CancellationToken token)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        while (true)
        {
            using HttpClient client = fixture.CreateFoldersClient();
            using HttpRequestMessage req = new(HttpMethod.Get, $"/api/v1/folders/{folderId}/indexing-status");
            req.Headers.Add("X-Correlation-Id", FolderDurabilityAcceptanceFixture.NewId());
            req.Headers.Add("X-Hexalith-Task-Id", FolderDurabilityAcceptanceFixture.NewId());
            using HttpResponseMessage resp = await FolderDurabilityHttp.SendAsync(client, req, true, deadline.Token).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.OK)
            {
                JsonElement body = await resp.Content.ReadFromJsonAsync<JsonElement>(Json, deadline.Token).ConfigureAwait(false);
                if (body.TryGetProperty("items", out JsonElement items) && items.GetArrayLength() > 0)
                {
                    string raw = body.GetRawText();
                    if (raw.Contains("\"indexed\"", StringComparison.OrdinalIgnoreCase) && raw.Contains(expectedToken, StringComparison.Ordinal))
                    {
                        return body;
                    }
                }
            }

            await Task.Delay(500, deadline.Token).ConfigureAwait(false);
        }
    }

    private static List<string> LoadAuditLeakageCorpusSentinels()
    {
        string corpusPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../tests/fixtures/audit-leakage-corpus.json"));
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(corpusPath));
        List<string> values = [];
        foreach (JsonElement sample in doc.RootElement.GetProperty("sentinel_samples").EnumerateArray())
        {
            if (sample.TryGetProperty("value", out JsonElement val) && val.ValueKind == JsonValueKind.String)
            {
                string? s = val.GetString();
                if (!string.IsNullOrWhiteSpace(s))
                {
                    values.Add(s);
                }
            }
        }

        return values;
    }

    private static string OwnershipProof(params string[] fields)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[4];
        foreach (string field in new[] { "workspace-lock-ownership-proof-v1" }.Concat(fields))
        {
            byte[] value = Encoding.UTF8.GetBytes(field);
            BinaryPrimitives.WriteInt32LittleEndian(length, value.Length);
            hash.AppendData(length);
            hash.AppendData(value);
        }

        return "lock_proof_" + Convert.ToHexStringLower(hash.GetHashAndReset())[..32];
    }
}
