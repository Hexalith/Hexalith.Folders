using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Handlers;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.CredentialFiles;
using Hexalith.Folders.EventStoreExtensions.Confidentiality;
using Hexalith.Folders.Observability;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Queries.FileContext;
using Hexalith.Folders.Queries.ProviderReadiness;
using Hexalith.Folders.Server.Authorization;
using Hexalith.Folders.Server.Confidentiality;
using Hexalith.Folders.Testing;
using Hexalith.Folders.Testing.Authentication;
using Hexalith.Folders.Testing.Paths;
using Hexalith.Folders.Testing.Providers;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Server.Tests;

/// <summary>
/// Story 12.7-E — deterministic in-process A5/C9/PD8 safety qualification proofs covering:
/// full-surface C9 sentinel corpus + Unicode NFC equivalence, held-lock live key rotation and
/// expired-key window closure, boundary collision/ambiguity fail-closed behavior, transient-memory
/// zeroization and non-echoing on success and error paths, and commit finalization ordering with
/// merged <c>WorkspaceFilePolicy:ProtectionMode</c> telemetry withholding.
/// </summary>
public sealed class ConfidentialSafetyQualificationTests
{
    private const string TenantA = "tenant-a";
    private const string RepoSentinel = "synthetic-repository-name";
    private const string BranchSentinel = "synthetic/task-branch";
    private const string PathSentinel = "synthetic/workspace/path-metadata-only.txt";
    private const string CommitTitleSentinel = "Synthetic metadata-only commit title";

    private static readonly byte[] Key1 = Enumerable.Range(41, 32).Select(static i => (byte)i).ToArray();
    private static readonly byte[] Key2 = Enumerable.Range(81, 32).Select(static i => (byte)i).ToArray();
    private static readonly string Key1Base64 = Convert.ToBase64String(Key1);
    private static readonly string Key2Base64 = Convert.ToBase64String(Key2);
    private static readonly string Key1Hex = Convert.ToHexStringLower(Key1);
    private static readonly string Key2Hex = Convert.ToHexStringLower(Key2);
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Verifies that all corpus C9 sentinels and NFC/NFD Unicode equivalents traverse the real REST -> gateway ->
    /// <c>/process</c> -> persistence pipeline with stable canonical <c>pd8_v1_</c> tokens and zero cleartext or key leakage.
    /// </summary>
    [Fact]
    public async Task FullCorpusSentinelSweepAndNfcEquivalenceNeverLeakAcrossEventsAliasStoreAuditLogsOrErrors()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        IReadOnlyList<string> corpusSentinels = LoadAuditLeakageCorpusSentinels();
        corpusSentinels.Count.ShouldBeGreaterThanOrEqualTo(10);

        InMemoryFolderRepository folderRepository = new();
        InMemoryReadModelStoreDouble readModelStore = new();
        InMemoryProviderReadinessBindingReadModel bindings = new();
        bindings.Save(CreateProviderBinding(TenantA, "binding-github", ProviderConfidentialCapabilityCatalog.GitHubProviderFamily));
        InProcessProcessForwardingGatewayClient gateway = new();
        CapturingTelemetryEmitter telemetry = new();
        CapturingLoggerProvider logCapture = new();

        WebApplication app = await BuildTestAppAsync(
            gateway,
            readModelStore,
            folderRepository,
            bindings,
            CreateOpaqueGitHubCatalog(),
            config =>
            {
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.RepositoryName;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:1"] = ConfidentialOperationalFieldCatalog.BranchRef;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:2"] = ConfidentialOperationalFieldCatalog.FilePath;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:3"] = ConfidentialOperationalFieldCatalog.CommitMessage;
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyAliasId"] = "k1";
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyBase64"] = Key1Base64;
            },
            token,
            services =>
            {
                services.RemoveAll<IFolderTelemetryEmitter>();
                services.AddSingleton<IFolderTelemetryEmitter>(telemetry);
                services.AddLogging(logging => logging.AddProvider(logCapture));
            }).ConfigureAwait(true);

        try
        {
            using HttpClient client = app.GetTestClient();
            gateway.Attach(client);

            // 1. Verify NFC normalization equivalence across NFD ("cafe\u0301") and NFC ("caf\u00e9") with real globalization enabled.
            using (IServiceScope scope = app.Services.CreateScope())
            {
                ConfidentialEventWriteBoundary boundary = scope.ServiceProvider.GetRequiredService<ConfidentialEventWriteBoundary>();
                boundary.TryTokenizeOrVerifyField(TenantA, ConfidentialOperationalFieldCatalog.FilePath, "docs/cafe\u0301.md", out string nfdToken, out _).ShouldBeTrue("Expected credential invariant was not satisfied.");
                boundary.TryTokenizeOrVerifyField(TenantA, ConfidentialOperationalFieldCatalog.FilePath, "docs/caf\u00e9.md", out string nfcToken, out _).ShouldBeTrue("Expected credential invariant was not satisfied.");
                string.Equals(nfdToken, nfcToken, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
                ConfidentialCorrelationToken.TryParse(nfdToken, out _).ShouldBeTrue("Expected credential invariant was not satisfied.");

                // Tokenize EVERY corpus sentinel through the boundary and verify zero cleartext in alias store or logs.
                foreach (string sentinel in corpusSentinels)
                {
                    boundary.TryTokenizeOrVerifyField(TenantA, ConfidentialOperationalFieldCatalog.CommitMessage, sentinel, out string sentinelToken, out _).ShouldBeTrue("Expected credential invariant was not satisfied.");
                    ConfidentialCorrelationToken.TryParse(sentinelToken, out _).ShouldBeTrue("Expected credential invariant was not satisfied.");
                    sentinelToken.Contains(sentinel, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
                }
            }

            // 2. Drive real REST -> gateway -> /process -> persistence with C9 sentinels.
            string folderId = "folder_qual_001";
            string workspaceId = "workspace_qual_001";
            SeedCreatedFolder(folderRepository, TenantA, folderId);
            SeedFolderAcl(app.Services, TenantA, folderId);

            using (HttpRequestMessage bindReq = CreateRequest(
                HttpMethod.Post,
                $"/api/v1/folders/{folderId}/repository-bindings",
                "idem_qual_bind",
                "corr_qual_bind",
                "task_qual_bind",
                new
                {
                    requestSchemaVersion = "v1",
                    providerBindingRef = "binding-github",
                    externalRepositoryRef = RepoSentinel,
                    branchRefPolicy = new
                    {
                        requestSchemaVersion = "v1",
                        repositoryBindingId = "repo_binding_qual_1",
                        policyRef = "branch_policy_qual_1",
                        defaultRef = BranchSentinel,
                        allowedRefPatterns = new[] { BranchSentinel },
                    },
                }))
            using (HttpResponseMessage bindResp = await client.SendAsync(bindReq, token).ConfigureAwait(true))
            {
                string body = await bindResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                bindResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, $"status={(int)bindResp.StatusCode}, bodyLength={body.Length}");
                AssertZeroLeakage(body, corpusSentinels);
            }

            string bindingId = folderRepository.Load(folderRepository.CreateStreamName(TenantA, folderId)).RepositoryBindingId.ShouldNotBeNull();
            using (HttpRequestMessage branchReq = CreateRequest(
                HttpMethod.Put,
                $"/api/v1/folders/{folderId}/branch-ref-policy",
                "idem_qual_policy",
                "corr_qual_policy",
                "task_qual_policy",
                new
                {
                    requestSchemaVersion = "v1",
                    repositoryBindingId = bindingId,
                    policyRef = "branch_policy_qual_1",
                    defaultRef = BranchSentinel,
                    allowedRefPatterns = new[] { BranchSentinel },
                    protectedRefPatterns = new[] { "synthetic/protected-branch" },
                }))
            using (HttpResponseMessage branchResp = await client.SendAsync(branchReq, token).ConfigureAwait(true))
            {
                string body = await branchResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                branchResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, $"status={(int)branchResp.StatusCode}, bodyLength={body.Length}");
                AssertZeroLeakage(body, corpusSentinels);
            }

            SeedPreparedLockedWorkspace(folderRepository, TenantA, folderId, workspaceId, bindingId, "task_qual_commit");

            using (HttpRequestMessage commitReq = CreateRequest(
                HttpMethod.Post,
                $"/api/v1/folders/{folderId}/workspaces/{workspaceId}/commits",
                "idem_qual_commit",
                "corr_qual_commit",
                "task_qual_commit",
                new
                {
                    requestSchemaVersion = "v1",
                    operationId = "op_qual_commit",
                    taskId = "task_qual_commit",
                    branchRefTarget = BranchSentinel,
                    changedPathMetadataDigest = PathSentinel,
                    authorMetadataReference = "authorref_0123456789",
                    commitMessageClassification = CommitTitleSentinel,
                    auditMetadataKeys = new[] { "operation_id" },
                }))
            using (HttpResponseMessage commitResp = await client.SendAsync(commitReq, token).ConfigureAwait(true))
            {
                string body = await commitResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                commitResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, $"status={(int)commitResp.StatusCode}, bodyLength={body.Length}");
                AssertZeroLeakage(body, corpusSentinels);
            }

            // 3. Sweep ALL surfaces: emitted events, persisted FolderState, persisted alias store, telemetry, and captured logs.
            string eventsSurface = string.Join('\n', gateway.DecodedEventPayloads);
            string stateSurface = JsonSerializer.Serialize(folderRepository.Load(folderRepository.CreateStreamName(TenantA, folderId)));
            string aliasSurface = readModelStore.ReadRawJson("statestore", $"{TenantA}:folders:confidential:aliases");
            string telemetrySurface = JsonSerializer.Serialize(telemetry.Observations);
            string logsSurface = string.Join('\n', logCapture.Messages);

            foreach (string surface in new[] { eventsSurface, stateSurface, aliasSurface, telemetrySurface, logsSurface })
            {
                AssertZeroLeakage(surface, corpusSentinels);
                surface.Contains("cafe\u0301", StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
                surface.Contains("caf\u00e9", StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
            }
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Verifies live key rotation across a held workspace lock, gated key retirement succeeding post-release,
    /// and clean window closure when a key expires before release.
    /// </summary>
    [Fact]
    public async Task HeldLockLiveKeyRotationAndExpiredWindowClosurePreserveCanonicalTokenAndGateRetirement()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        MutableTimeProvider clock = new(BaseTime);
        InMemoryFolderRepository folderRepository = new();
        InMemoryReadModelStoreDouble readModelStore = new();
        InMemoryProviderReadinessBindingReadModel bindings = new();
        bindings.Save(CreateProviderBinding(TenantA, "binding-github", ProviderConfidentialCapabilityCatalog.GitHubProviderFamily));
        InProcessProcessForwardingGatewayClient gateway = new();

        string keyFilePath = Path.Combine(Path.GetTempPath(), $"folders-key-rot-{Guid.NewGuid():N}", "keys.json");
        WebApplication? app = null;
        try
        {
            await WriteKeyConfigJsonAsync(
                keyFilePath,
                new
                {
                    Folders = new
                    {
                        Confidentiality = new
                        {
                            Tenants = new Dictionary<string, object>
                            {
                                [TenantA] = new
                                {
                                    ConfidentialFields = new[]
                                    {
                                        ConfidentialOperationalFieldCatalog.RepositoryName,
                                        ConfidentialOperationalFieldCatalog.BranchRef,
                                        ConfidentialOperationalFieldCatalog.FilePath,
                                        ConfidentialOperationalFieldCatalog.CommitMessage,
                                    },
                                    Keys = new object[]
                                    {
                                        new
                                        {
                                            KeyAliasId = "k1",
                                            KeyBase64 = Key1Base64,
                                            IsActive = true,
                                        },
                                    },
                                },
                            },
                        },
                    },
                },
                token).ConfigureAwait(true);

            app = await BuildTestAppAsync(
                gateway,
                readModelStore,
                folderRepository,
                bindings,
                CreateOpaqueGitHubCatalog(),
                _ => { },
                token,
                services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(clock);
                },
                configureBuilder: builder => LoadVerifiedKeys(builder, keyFilePath, clock)).ConfigureAwait(true);

            IConfigurationRoot configRoot = (IConfigurationRoot)app.Configuration;
            using HttpClient client = app.GetTestClient();
            gateway.Attach(client);

            string folderId = "folder_rot_001";
            string workspaceId = "workspace_rot_001";
            SeedPreparedUnlockedWorkspace(folderRepository, TenantA, folderId, workspaceId);
            SeedFolderAcl(app.Services, TenantA, folderId);

            // 1. Mint canonical token under k1.
            string canonicalUnderK1;
            using (IServiceScope scope1 = app.Services.CreateScope())
            {
                ConfidentialEventWriteBoundary boundary = scope1.ServiceProvider.GetRequiredService<ConfidentialEventWriteBoundary>();
                boundary.TryTokenizeOrVerifyField(TenantA, ConfidentialOperationalFieldCatalog.BranchRef, BranchSentinel, out canonicalUnderK1, out ConfidentialEventWriteOutcome outcome).ShouldBeTrue("Expected credential invariant was not satisfied.");
                outcome.ActiveKeyAliasId.ShouldBe("k1");
            }

            // 2. Acquire workspace lock via real REST -> /process -> RecordOperationalWindows under k1.
            using (HttpRequestMessage lockReq = CreateRequest(
                HttpMethod.Post,
                $"/api/v1/folders/{folderId}/workspaces/{workspaceId}/lock",
                "idem_rot_lock",
                "corr_rot_lock",
                "task_rot_lock",
                new
                {
                    requestSchemaVersion = "v1",
                    lockIntent = "exclusive_write",
                    requestedLeaseSeconds = 1800,
                }))
            using (HttpResponseMessage lockResp = await client.SendAsync(lockReq, token).ConfigureAwait(true))
            {
                string body = await lockResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                lockResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, $"status={(int)lockResp.StatusCode}, bodyLength={body.Length}");
            }

            FolderState lockedState = folderRepository.Load(folderRepository.CreateStreamName(TenantA, folderId));
            string heldLockId = lockedState.WorkspaceLockId.ShouldNotBeNull();

            // 3. Rotate active key in config from k1 -> k2 (k1 overlap) and reload live!
            clock.Advance(TimeSpan.FromMinutes(2));
            await WriteKeyConfigJsonAsync(
                keyFilePath,
                new
                {
                    Folders = new
                    {
                        Confidentiality = new
                        {
                            Tenants = new Dictionary<string, object>
                            {
                                [TenantA] = new
                                {
                                    ConfidentialFields = new[]
                                    {
                                        ConfidentialOperationalFieldCatalog.RepositoryName,
                                        ConfidentialOperationalFieldCatalog.BranchRef,
                                        ConfidentialOperationalFieldCatalog.FilePath,
                                        ConfidentialOperationalFieldCatalog.CommitMessage,
                                    },
                                    Keys = new object[]
                                    {
                                        new
                                        {
                                            KeyAliasId = "k1",
                                            KeyBase64 = Key1Base64,
                                            IsActive = false,
                                            ExpiresAt = clock.GetUtcNow().AddMinutes(10).ToString("O", CultureInfo.InvariantCulture),
                                        },
                                        new
                                        {
                                            KeyAliasId = "k2",
                                            KeyBase64 = Key2Base64,
                                            IsActive = true,
                                        },
                                    },
                                },
                            },
                        },
                    },
                },
                token).ConfigureAwait(true);
            configRoot.Reload();

            // 4. Correlate under live-rotated k2 -> promotes active alias while preserving identical canonical token!
            using (IServiceScope scope2 = app.Services.CreateScope())
            {
                ConfidentialEventWriteBoundary boundary = scope2.ServiceProvider.GetRequiredService<ConfidentialEventWriteBoundary>();
                boundary.TryTokenizeOrVerifyField(TenantA, ConfidentialOperationalFieldCatalog.BranchRef, BranchSentinel, out string correlatedAfterRotation, out ConfidentialEventWriteOutcome outcome).ShouldBeTrue("Expected credential invariant was not satisfied.");
                string.Equals(correlatedAfterRotation, canonicalUnderK1, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
                outcome.ActiveKeyAliasId.ShouldBe("k2");
            }

            // 5. TryRetireKeyAlias("k1") MUST block with OpenLeasesOrRetries while the workspace lock is held!
            ConfidentialAliasCorrelationService correlationService = app.Services.GetRequiredService<ConfidentialAliasCorrelationService>();
            ConfidentialKeyRetirementResult blockedRetirement = correlationService.TryRetireKeyAlias(TenantA, "k1", clock.GetUtcNow());
            blockedRetirement.IsRetired.ShouldBeFalse("Unexpected credential or diagnostic state.");
            blockedRetirement.Status.ShouldBe(ConfidentialKeyRetirementStatus.OpenLeasesOrRetries);
            blockedRetirement.OpenLeaseCount.ShouldBe(1);

            // 6. Release the held k1 lock while k1 is still live overlap -> TryRetireKeyAlias("k1") MUST NOW SUCCEED (Retired + zeroized)!
            clock.Advance(TimeSpan.FromMinutes(1));
            ConfidentialTenantKeyRing keyRing = app.Services.GetRequiredService<ConfidentialTenantKeyRing>();

            using (HttpRequestMessage releaseReq = CreateRequest(
                HttpMethod.Post,
                $"/api/v1/folders/{folderId}/workspaces/{workspaceId}/lock/release",
                "idem_rot_release",
                "corr_rot_release",
                "task_rot_lock",
                new
                {
                    requestSchemaVersion = "v1",
                    lockId = heldLockId,
                    lockOwnershipProof = ComputeLockOwnershipProof(TenantA, folderId, workspaceId, "task_rot_lock", heldLockId),
                    releaseReasonCode = "caller_completed",
                }))
            using (HttpResponseMessage releaseResp = await client.SendAsync(releaseReq, token).ConfigureAwait(true))
            {
                string body = await releaseResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                releaseResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, $"status={(int)releaseResp.StatusCode}, bodyLength={body.Length}");
            }

            IConfidentialAliasStore aliasStore = app.Services.GetRequiredService<IConfidentialAliasStore>();
            ConfidentialRetirementCoverageSnapshot postRelease = aliasStore.GetRetirementCoverageSnapshot(TenantA, "k1", "k2", clock.GetUtcNow());
            postRelease.OpenLeaseCount.ShouldBe(0);
            postRelease.UncoveredLiveBindingCount.ShouldBe(0);

            ConfidentialKeyRetirementResult retiredK1 = correlationService.TryRetireKeyAlias(TenantA, "k1", clock.GetUtcNow());
            retiredK1.IsRetired.ShouldBeTrue("Expected credential invariant was not satisfied.");
            retiredK1.Status.ShouldBe(ConfidentialKeyRetirementStatus.Retired);
            retiredK1.OpenLeaseCount.ShouldBe(0);
            keyRing.IsKeyMaterialZeroed(TenantA, "k1").ShouldBeTrue("Expected credential invariant was not satisfied.");

            // 7. Acquire a second lock under k2, rotate k2 -> k3, explicitly expire k2 BEFORE releasing the second lock,
            //    and verify release STILL closes k2's tracked lease window cleanly via CloseWindowAcrossTrackedAliases!
            using (HttpRequestMessage lock2Req = CreateRequest(
                HttpMethod.Post,
                $"/api/v1/folders/{folderId}/workspaces/{workspaceId}/lock",
                "idem_rot_lock_2",
                "corr_rot_lock_2",
                "task_rot_lock_2",
                new
                {
                    requestSchemaVersion = "v1",
                    lockIntent = "exclusive_write",
                    requestedLeaseSeconds = 600,
                }))
            using (HttpResponseMessage lock2Resp = await client.SendAsync(lock2Req, token).ConfigureAwait(true))
            {
                string body = await lock2Resp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                lock2Resp.StatusCode.ShouldBe(HttpStatusCode.Accepted, $"status={(int)lock2Resp.StatusCode}, bodyLength={body.Length}");
            }

            FolderState lockedState2 = folderRepository.Load(folderRepository.CreateStreamName(TenantA, folderId));
            string heldLockId2 = lockedState2.WorkspaceLockId!;
            heldLockId2.ShouldNotBeNullOrWhiteSpace();
            heldLockId2.ShouldNotBe(heldLockId);

            byte[] key3Bytes = new byte[32];
            for (int i = 0; i < key3Bytes.Length; i++)
            {
                key3Bytes[i] = (byte)(0x70 + i);
            }

            string key3Base64 = Convert.ToBase64String(key3Bytes);
            clock.Advance(TimeSpan.FromMinutes(1));
            keyRing.RotateActiveKey(TenantA, "k3", key3Bytes, clock.GetUtcNow());
            keyRing.ExpireKeyAlias(TenantA, "k2", clock.GetUtcNow()).ShouldBeTrue("Expected credential invariant was not satisfied.");
            keyRing.IsKeyMaterialZeroed(TenantA, "k2").ShouldBeTrue("Expected credential invariant was not satisfied.");

            using (HttpRequestMessage release2Req = CreateRequest(
                HttpMethod.Post,
                $"/api/v1/folders/{folderId}/workspaces/{workspaceId}/lock/release",
                "idem_rot_release_2",
                "corr_rot_release_2",
                "task_rot_lock_2",
                new
                {
                    requestSchemaVersion = "v1",
                    lockId = heldLockId2,
                    lockOwnershipProof = ComputeLockOwnershipProof(TenantA, folderId, workspaceId, "task_rot_lock_2", heldLockId2),
                    releaseReasonCode = "caller_completed",
                }))
            using (HttpResponseMessage release2Resp = await client.SendAsync(release2Req, token).ConfigureAwait(true))
            {
                string body = await release2Resp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                release2Resp.StatusCode.ShouldBe(HttpStatusCode.Accepted, $"status={(int)release2Resp.StatusCode}, bodyLength={body.Length}");
            }

            ConfidentialRetirementCoverageSnapshot postExpiredRelease = aliasStore.GetRetirementCoverageSnapshot(TenantA, "k2", "k3", clock.GetUtcNow());
            postExpiredRelease.OpenLeaseCount.ShouldBe(0);

            // Verify alias store JSON contains zero raw sentinels and zero raw keys.
            string rawAliasJson = readModelStore.ReadRawJson("statestore", $"{TenantA}:folders:confidential:aliases");
            rawAliasJson.Contains(canonicalUnderK1, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
            rawAliasJson.Contains(BranchSentinel, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
            rawAliasJson.Contains(Key1Base64, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
            rawAliasJson.Contains(Key2Base64, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
            rawAliasJson.Contains(key3Base64, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        }
        finally
        {
            if (app is not null)
            {
                await app.DisposeAsync().ConfigureAwait(true);
            }

            string directory = Path.GetDirectoryName(keyFilePath)!;
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that alias collision and multi-key ambiguity fail closed at the write boundary with zero partial writes and zero sentinel echo.
    /// </summary>
    /// <param name="conflictMode">The injected conflict scenario identifier.</param>
    /// <param name="expectedReasonCode">The expected metadata-only failure reason code.</param>
    [Theory]
    [InlineData("active_alias_collision", "confidential_alias_collision")]
    [InlineData("multi_key_ambiguous_match", "confidential_correlation_ambiguous")]
    public async Task CollisionAndAmbiguityAtBoundaryFailClosedWithZeroPartialWritesAndZeroEcho(
        string conflictMode,
        string expectedReasonCode)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        CapturingLoggerProvider logCapture = new();
        using ILoggerFactory loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(logCapture));

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.RepositoryName,
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"] = "k1",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"] = Key1Base64,
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:IsActive"] = "false",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:KeyAliasId"] = "k2",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:KeyBase64"] = Key2Base64,
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:IsActive"] = "true",
            })
            .Build();

        using ConfidentialTenantKeyRing keyRing = new();
        ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(config, keyRing, TenantA, BaseTime).ShouldBeTrue("Expected credential invariant was not satisfied.");

        ConflictInjectingAliasStore conflictStore = new(conflictMode);
        ConfidentialAliasCorrelationService correlationService = new(keyRing, conflictStore);
        ConfigurationConfidentialOperationPolicySource policySource = new(config);
        ConfidentialOperationPreAdmissionGate gate = new(policySource, new ProviderConfidentialCapabilityCatalog());
        ConfidentialEventWriteBoundary boundary = new(
            policySource,
            gate,
            keyRing,
            conflictStore,
            correlationService,
            config,
            new MutableTimeProvider(BaseTime),
            loggerFactory.CreateLogger<ConfidentialEventWriteBoundary>());

        bool ok = boundary.TryTokenizeOrVerifyField(
            TenantA,
            ConfidentialOperationalFieldCatalog.RepositoryName,
            RepoSentinel,
            out string canonical,
            out ConfidentialEventWriteOutcome outcome);

        ok.ShouldBeFalse("Unexpected credential or diagnostic state.");
        canonical.Length.ShouldBe(0, "Failed tokenization must return an empty canonical token.");
        outcome.IsAllowed.ShouldBeFalse("Unexpected credential or diagnostic state.");
        outcome.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        outcome.ReasonCode.ShouldBe(expectedReasonCode);

        // Render Problem Details HTTP 422 and verify metadata-only/withheld with zero sentinel or key echo.
        IResult problem = ConfidentialEventWriteBoundary.ToWithheldProblem(outcome, "corr_conflict_1", "task_conflict_1");
        DefaultHttpContext httpContext = new();
        using MemoryStream bodyStream = new();
        httpContext.Response.Body = bodyStream;
        httpContext.RequestServices = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider();
        await problem.ExecuteAsync(httpContext).ConfigureAwait(true);

        httpContext.Response.StatusCode.ShouldBe(StatusCodes.Status422UnprocessableEntity);
        bodyStream.Position = 0;
        string responseJson = await new StreamReader(bodyStream, Encoding.UTF8).ReadToEndAsync(token).ConfigureAwait(true);
        responseJson.Contains("\"visibility\":\"withheld\"", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        responseJson.Contains(expectedReasonCode, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        responseJson.Contains(RepoSentinel, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        responseJson.Contains(Key1Base64, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        responseJson.Contains(Key2Base64, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");

        string logs = string.Join('\n', logCapture.Messages);
        logs.Contains(RepoSentinel, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        logs.Contains(Key1Base64, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        logs.Contains(Key2Base64, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");

        // Verify non-disclosing ToString() across every confidentiality primitive.
        foreach (string diagnosticLabel in new[]
        {
            keyRing.ToString(),
            correlationService.ToString(),
            new EventStoreConfidentialAliasStore(new InMemoryReadModelStoreDouble()).ToString(),
        })
        {
            diagnosticLabel.Contains(RepoSentinel, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
            diagnosticLabel.Contains(TenantA, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
            diagnosticLabel.Contains(Key1Base64, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
            diagnosticLabel.Contains(Key1Hex, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        }
    }

    /// <summary>
    /// Verifies that transient key and scratch buffers are zeroized and non-disclosing <c>ToString()</c> holds on both success and error paths.
    /// </summary>
    [Fact]
    public void TransientMemoryZeroizationAndNonEchoingHoldOnSuccessAndErrorPaths()
    {
        byte[] keyCopy = (byte[])Key1.Clone();
        ConfidentialCorrelationToken valid = ConfidentialValueTokenizer.Tokenize(
            TenantA,
            ConfidentialOperationalFieldCatalog.FilePath,
            PathSentinel,
            keyCopy);
        ConfidentialCorrelationToken.TryParse(valid.Value, out _).ShouldBeTrue("Expected credential invariant was not satisfied.");
        valid.Value.Contains(PathSentinel, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        string.Equals(valid.ToString(), nameof(ConfidentialCorrelationToken), StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");

        // Error path: short key throws ArgumentException without echoing key bytes or sentinel cleartext.
        byte[] shortKey = [1, 2, 3, 4];
        ArgumentException shortKeyEx = Should.Throw<ArgumentException>(() =>
            ConfidentialValueTokenizer.Tokenize(TenantA, ConfidentialOperationalFieldCatalog.FilePath, PathSentinel, shortKey));
        shortKeyEx.Message.Contains(PathSentinel, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        shortKeyEx.Message.Contains(Convert.ToBase64String(shortKey), StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");

        // Error path: empty field or invalid Unicode surrogate throws ArgumentException without echoing sentinel cleartext.
        ArgumentException fieldEx = Should.Throw<ArgumentException>(() =>
            ConfidentialValueTokenizer.Tokenize(TenantA, " ", PathSentinel, keyCopy));
        fieldEx.Message.Contains(PathSentinel, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        fieldEx.Message.Contains(Key1Base64, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");

        ArgumentException surrogateEx = Should.Throw<ArgumentException>(() =>
            ConfidentialValueTokenizer.Tokenize(TenantA, ConfidentialOperationalFieldCatalog.FilePath, PathSentinel + "\uD800", keyCopy));
        surrogateEx.Message.Contains(PathSentinel, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        surrogateEx.Message.Contains(Key1Base64, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");

        // Key ring zeroization on expire, remove, and dispose.
        using ConfidentialTenantKeyRing ring = new();
        ring.RegisterInitialActiveKey(TenantA, "k1", keyCopy, BaseTime);
        ring.RotateActiveKey(TenantA, "k2", Key2, BaseTime.AddMinutes(1));
        ring.IsKeyMaterialZeroed(TenantA, "k1").ShouldBeFalse("Unexpected credential or diagnostic state.");
        ring.IsKeyMaterialZeroed(TenantA, "k2").ShouldBeFalse("Unexpected credential or diagnostic state.");

        ring.ExpireKeyAlias(TenantA, "k1", BaseTime.AddMinutes(2)).ShouldBeTrue("Expected credential invariant was not satisfied.");
        ring.IsKeyMaterialZeroed(TenantA, "k1").ShouldBeTrue("Expected credential invariant was not satisfied.");
        ring.IsKeyMaterialZeroed(TenantA, "k2").ShouldBeFalse("Unexpected credential or diagnostic state.");

        ring.Dispose();
        ring.IsKeyMaterialZeroed(TenantA, "k2").ShouldBeTrue("Expected credential invariant was not satisfied.");
    }

    /// <summary>
    /// Verifies that commit finalization defers <c>FinalizedDomainResult</c> until after boundary guard and window recording,
    /// and honors <c>WorkspaceFilePolicy:ProtectionMode</c> for <c>Withheld</c> telemetry.
    /// </summary>
    [Fact]
    public async Task CommitFinalizationOrderNeverBypassesGuardOrWindowRecordingAndHonorsWorkspaceFilePolicyProtectionMode()
    {
        CancellationToken token = TestContext.Current.CancellationToken;

        // 1. When confidentiality comes ONLY from WorkspaceFilePolicy:ProtectionMode (not Folders:Confidentiality),
        //    commit emits FolderAuditRedactionState.Withheld AND if RecordOperationalWindows fails on unknown outcome,
        //    FinalizedDomainResult MUST record the rejected DomainResult — NEVER the unguarded/unwindowed accepted result!
        InMemoryFolderRepository folderRepository = new();
        InMemoryProviderReadinessBindingReadModel bindings = new();
        bindings.Save(CreateProviderBinding(TenantA, "binding-github", ProviderConfidentialCapabilityCatalog.GitHubProviderFamily));
        InProcessProcessForwardingGatewayClient gateway = new();
        CapturingTelemetryEmitter telemetry = new();

        WebApplication app = await BuildTestAppAsync(
            gateway,
            new InMemoryReadModelStoreDouble(),
            folderRepository,
            bindings,
            CreateOpaqueGitHubCatalog(),
            config =>
            {
                // Confidentiality enabled ONLY via OQ2 WorkspaceFilePolicy:ProtectionMode (no Folders:Confidentiality policy mode/fields).
                config["Folders:WorkspaceFilePolicy:Version"] = "1.1.0";
                config["Folders:WorkspaceFilePolicy:Includes:0"] = "**";
                config["Folders:WorkspaceFilePolicy:ProtectionMode"] = ConfidentialOperationPolicySnapshot.ConfidentialCleartextRequiredProtectionMode;
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyAliasId"] = "k1";
                config["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyBase64"] = Key1Base64;
            },
            token,
            services =>
            {
                services.RemoveAll<IFolderTelemetryEmitter>();
                services.AddSingleton<IFolderTelemetryEmitter>(telemetry);
                services.RemoveAll<IWorkspaceCommitExecutor>();
                services.AddSingleton<IWorkspaceCommitExecutor>(new UnknownOutcomeCommitExecutor());
                services.RemoveAll<IConfidentialAliasStore>();
                services.AddSingleton<IConfidentialAliasStore>(new ThrowingWindowAliasStore());
            }).ConfigureAwait(true);

        try
        {
            string folderId = "folder_fin_001";
            string workspaceId = "workspace_fin_001";

            using IServiceScope scope = app.Services.CreateScope();
            ConfidentialEventWriteBoundary boundary = scope.ServiceProvider.GetRequiredService<ConfidentialEventWriteBoundary>();
            boundary.TryTokenizeOrVerifyField(TenantA, ConfidentialOperationalFieldCatalog.BranchRef, BranchSentinel, out string validBranchToken, out _).ShouldBeTrue("Expected credential invariant was not satisfied.");
            boundary.TryTokenizeOrVerifyField(TenantA, ConfidentialOperationalFieldCatalog.FilePath, PathSentinel, out string validPathToken, out _).ShouldBeTrue("Expected credential invariant was not satisfied.");
            boundary.TryTokenizeOrVerifyField(TenantA, ConfidentialOperationalFieldCatalog.CommitMessage, CommitTitleSentinel, out string validCommitToken, out _).ShouldBeTrue("Expected credential invariant was not satisfied.");

            SeedBoundFolderForCommit(folderRepository, TenantA, folderId, "repo_binding_fin_1", validBranchToken);
            SeedPreparedLockedWorkspace(folderRepository, TenantA, folderId, workspaceId, "repo_binding_fin_1", "task_fin_001");
            SeedFolderAcl(app.Services, TenantA, folderId);

            IHttpContextAccessor accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            DefaultHttpContext httpContext = new()
            {
                RequestServices = scope.ServiceProvider,
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, "user-a"),
                    new Claim("eventstore:tenant", TenantA),
                ],
                "test")),
            };
            accessor.HttpContext = httpContext;

            ILayeredFolderAuthorizationResultAccessor authAccessor = scope.ServiceProvider.GetRequiredService<ILayeredFolderAuthorizationResultAccessor>();
            authAccessor.BeginScope(new LayeredFolderAuthorizationResult(
                IsAllowed: true,
                Decision: new LayeredFolderAuthorizationDecisionSnapshot(
                    AuthorizationLayer.DaprDenyByDefaultPolicy,
                    "allowed",
                    false,
                    "read_your_writes",
                    "wm-1",
                    "corr_fin_001",
                    "task_fin_001",
                    "user-a",
                    "mutation",
                    "fast",
                    BaseTime),
                AllowedContext: new LayeredFolderAuthorizationAllowedContext(
                    AuthoritativeTenantId: TenantA,
                    ActorSafeIdentifier: "user-a",
                    ActionToken: "commit",
                    OperationScope: folderId,
                    CorrelationId: "corr_fin_001",
                    TaskId: "task_fin_001",
                    FreshnessWatermark: "wm-1",
                    PolicyLayers: [AuthorizationLayer.DaprDenyByDefaultPolicy])
                {
                    OrganizationId = TenantA,
                    PrincipalId = "user-a",
                },
                EvaluatedLayers: [AuthorizationLayer.JwtValidation, AuthorizationLayer.DaprDenyByDefaultPolicy]));

            using FoldersDomainAdmissionScope admissionScope = new();
            admissionScope.OpenAmbientSlots();

            IAsyncDomainProcessor processor = (IAsyncDomainProcessor)scope.ServiceProvider.GetRequiredService<IDomainProcessor>();

            // Key is loaded for TenantA AND ThrowingWindowAliasStore fails window recording on WorkspaceCommitOutcomeUnknown.
            CommandEnvelope commitEnvelope = new(
                MessageId: "msg_fin_001",
                TenantId: TenantA,
                Domain: FoldersServerModule.DomainName,
                AggregateId: folderId,
                CommandType: FoldersServerModule.CommitWorkspaceCommandType,
                Payload: JsonSerializer.SerializeToUtf8Bytes(new
                {
                    requestSchemaVersion = "v1",
                    workspaceId,
                    operationId = "op_fin_001",
                    taskId = "task_fin_001",
                    branchRefTarget = validBranchToken,
                    changedPathMetadataDigest = validPathToken,
                    authorMetadataReference = "authorref_0123456789",
                    commitMessageClassification = validCommitToken,
                    auditMetadataKeys = new[] { "operation_id" },
                }),
                CorrelationId: "corr_fin_001",
                CausationId: "cause_fin_001",
                UserId: "user-a",
                Extensions: new Dictionary<string, string>(StringComparer.Ordinal) { ["taskId"] = "task_fin_001" });

            DomainResult processed = await processor
                .ProcessAsync(commitEnvelope, currentState: null, token)
                .ConfigureAwait(true);

            // Both the returned DomainResult AND FoldersDomainAdmissionScope.FinalizedDomainResult MUST be rejected (not the pre-guard accepted commit!).
            processed.IsRejection.ShouldBeTrue("Expected credential invariant was not satisfied.");
            admissionScope.FinalizedDomainResult.ShouldNotBeNull();
            admissionScope.FinalizedDomainResult.IsRejection.ShouldBeTrue("Expected credential invariant was not satisfied.");
            admissionScope.FinalizedDomainResult.ShouldBeSameAs(processed);

            // Telemetry observation MUST record Withheld when confidentiality came solely from WorkspaceFilePolicy:ProtectionMode!
            telemetry.Observations.ShouldNotBeEmpty();
            telemetry.Observations[^1].RedactionState.ShouldBe(FolderAuditRedactionState.Withheld);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Verifies that invalid merged confidential policy fails closed to <see cref="FolderAuditRedactionState.Withheld"/>
    /// in <c>EmitProcessObservationAsync</c>, and that <c>VerifiedOpaqueHandleOverrides</c> configuration fails closed on
    /// missing proof or any local cleartext persistence flag.
    /// </summary>
    [Fact]
    public async Task InvalidMergedPolicyEmitsWithheldTelemetryAndCapabilityOverridesFailClosed()
    {
        CancellationToken token = TestContext.Current.CancellationToken;

        // 1. Invalid WorkspaceFilePolicy:ProtectionMode -> IsPolicyValid == false -> EmitProcessObservationAsync MUST emit Withheld (fail-closed).
        InMemoryFolderRepository folderRepository = new();
        InMemoryProviderReadinessBindingReadModel bindings = new();
        InProcessProcessForwardingGatewayClient gateway = new();
        CapturingTelemetryEmitter telemetry = new();

        WebApplication app = await BuildTestAppAsync(
            gateway,
            new InMemoryReadModelStoreDouble(),
            folderRepository,
            bindings,
            new ProviderConfidentialCapabilityCatalog(),
            config =>
            {
                config["Folders:WorkspaceFilePolicy:Version"] = "1.1.0";
                config["Folders:WorkspaceFilePolicy:Includes:0"] = "**";
                config["Folders:WorkspaceFilePolicy:ProtectionMode"] = "corrupted_invalid_protection_mode";
            },
            token,
            services =>
            {
                services.RemoveAll<IFolderTelemetryEmitter>();
                services.AddSingleton<IFolderTelemetryEmitter>(telemetry);
            }).ConfigureAwait(true);

        try
        {
            using IServiceScope scope = app.Services.CreateScope();
            IAsyncDomainProcessor processor = (IAsyncDomainProcessor)scope.ServiceProvider.GetRequiredService<IDomainProcessor>();
            CommandEnvelope envelope = new(
                MessageId: "msg_invalid_pol_001",
                TenantId: TenantA,
                Domain: FoldersServerModule.DomainName,
                AggregateId: "folder_invalid_pol_001",
                CommandType: FoldersServerModule.CreateFolderCommandType,
                Payload: JsonSerializer.SerializeToUtf8Bytes(new
                {
                    requestSchemaVersion = "v1",
                    folderMetadata = new { displayName = "Invalid policy telemetry probe" },
                }),
                CorrelationId: "corr_invalid_pol_001",
                CausationId: "cause_invalid_pol_001",
                UserId: "user-a",
                Extensions: new Dictionary<string, string>(StringComparer.Ordinal) { ["taskId"] = "task_invalid_pol_001" });

            _ = await processor.ProcessAsync(envelope, currentState: null, token).ConfigureAwait(true);
            telemetry.Observations.ShouldNotBeEmpty();
            telemetry.Observations[^1].RedactionState.ShouldBe(FolderAuditRedactionState.Withheld);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }

        // 2. CreateConfidentialCapabilityCatalog: absent section -> default fail-closed catalog (zero overrides).
        ProviderConfidentialCapabilityCatalog defaultCatalog = FoldersServerServiceCollectionExtensions.CreateConfidentialCapabilityCatalog(
            new ConfigurationBuilder().Build());
        defaultCatalog.EvaluateCommand(
            "Hexalith.Folders.Commands.ConfigureBranchRefPolicy",
            ConfidentialOperationPolicySnapshot.WithConfidentialFields(TenantA, [ConfidentialOperationalFieldCatalog.BranchRef]),
            ProviderConfidentialCapabilityCatalog.ForgejoProviderFamily).IsAdmitted.ShouldBeFalse("Unexpected credential or diagnostic state.");

        // 3. Invalid override (missing HasProvenOpaqueProviderHandle=true) fails closed.
        IConfiguration missingProofConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:VerifiedOpaqueHandleOverrides:0:ProviderFamily"] = "forgejo",
                ["Folders:Confidentiality:VerifiedOpaqueHandleOverrides:0:OperationId"] = ProviderOperationCatalog.BranchRefInspection,
                ["Folders:Confidentiality:VerifiedOpaqueHandleOverrides:0:FieldId"] = ConfidentialOperationalFieldCatalog.BranchRef,
            })
            .Build();
        Should.Throw<InvalidOperationException>(() =>
            FoldersServerServiceCollectionExtensions.CreateConfidentialCapabilityCatalog(missingProofConfig));

        // 4. Local-persistence-claiming override fails closed.
        IConfiguration localPersistConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:VerifiedOpaqueHandleOverrides:0:ProviderFamily"] = "forgejo",
                ["Folders:Confidentiality:VerifiedOpaqueHandleOverrides:0:OperationId"] = ProviderOperationCatalog.BranchRefInspection,
                ["Folders:Confidentiality:VerifiedOpaqueHandleOverrides:0:FieldId"] = ConfidentialOperationalFieldCatalog.BranchRef,
                ["Folders:Confidentiality:VerifiedOpaqueHandleOverrides:0:HasProvenOpaqueProviderHandle"] = "true",
                ["Folders:Confidentiality:VerifiedOpaqueHandleOverrides:0:PersistsInGitMetadata"] = "true",
            })
            .Build();
        Should.Throw<InvalidOperationException>(() =>
            FoldersServerServiceCollectionExtensions.CreateConfidentialCapabilityCatalog(localPersistConfig));

        // 5. Verified zero-local-persistence override admits ONLY that configured tuple while keeping CommitWorkspace fail-closed.
        IConfiguration validOverrideConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:VerifiedOpaqueHandleOverrides:0:ProviderFamily"] = "forgejo",
                ["Folders:Confidentiality:VerifiedOpaqueHandleOverrides:0:OperationId"] = ProviderOperationCatalog.BranchRefInspection,
                ["Folders:Confidentiality:VerifiedOpaqueHandleOverrides:0:FieldId"] = ConfidentialOperationalFieldCatalog.BranchRef,
                ["Folders:Confidentiality:VerifiedOpaqueHandleOverrides:0:HasProvenOpaqueProviderHandle"] = "true",
            })
            .Build();
        ProviderConfidentialCapabilityCatalog overrideCatalog = FoldersServerServiceCollectionExtensions.CreateConfidentialCapabilityCatalog(validOverrideConfig);
        overrideCatalog.EvaluateCommand(
            "Hexalith.Folders.Commands.ConfigureBranchRefPolicy",
            ConfidentialOperationPolicySnapshot.WithConfidentialFields(TenantA, [ConfidentialOperationalFieldCatalog.BranchRef]),
            ProviderConfidentialCapabilityCatalog.ForgejoProviderFamily).IsAdmitted.ShouldBeTrue("Expected credential invariant was not satisfied.");
        overrideCatalog.EvaluateCommand(
            "Hexalith.Folders.Commands.CommitWorkspace",
            ConfidentialOperationPolicySnapshot.WithConfidentialFields(TenantA, [ConfidentialOperationalFieldCatalog.BranchRef]),
            ProviderConfidentialCapabilityCatalog.ForgejoProviderFamily).IsAdmitted.ShouldBeFalse("Unexpected credential or diagnostic state.");
    }

    /// <summary>
    /// Verifies live owner-only key configuration reload enables
    /// <c>branch_ref</c> confidentiality without restarting the host so cleartext C9 branch sentinels
    /// are accepted and tokenized on <c>PUT /api/v1/folders/{folderId}/branch-ref-policy</c>.
    /// </summary>
    [Fact]
    public async Task LiveJsonConfigReloadEnablesConfidentialBranchRefPolicyWithoutRestart()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        string tempDir = Path.Combine(Path.GetTempPath(), "folders-live-reload-" + Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows())
        {
            using var parent = new NativeWindowsAclStore().OpenParent(tempDir, createMissing: true);
        }
        else
        {
            Directory.CreateDirectory(tempDir, CredentialFileConstants.RequiredDirectoryMode);
            File.SetUnixFileMode(tempDir, CredentialFileConstants.RequiredDirectoryMode);
        }
        string keyFilePath = Path.Combine(tempDir, "confidential-keys.json");
        string key1Base64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(SHA256.HashSizeInBytes));
        WebApplication? app = null;

        try
        {
            OwnerOnlyCredentialFile.WriteTextAtomic(
                keyFilePath,
                JsonSerializer.Serialize(new
                {
                    Folders = new
                    {
                        Confidentiality = new
                        {
                            Tenants = new Dictionary<string, object>(StringComparer.Ordinal)
                            {
                                [TenantA] = new
                                {
                                    ConfidentialFields = new[] { ConfidentialOperationalFieldCatalog.CommitMessage },
                                    Keys = new[] { new { KeyAliasId = "k1", KeyBase64 = key1Base64, IsActive = true } },
                                },
                            },
                        },
                    },
                }),
                cancellationToken: token);

            InProcessProcessForwardingGatewayClient gateway = new();
            InMemoryReadModelStoreDouble readModelStore = new();
            InMemoryFolderRepository folderRepository = new();
            InMemoryProviderReadinessBindingReadModel bindings = new();
            bindings.Save(CreateProviderBinding(TenantA, "binding-github", ProviderConfidentialCapabilityCatalog.GitHubProviderFamily));

            app = await BuildTestAppAsync(
                gateway,
                readModelStore,
                folderRepository,
                bindings,
                CreateOpaqueGitHubCatalog(),
                _ => { },
                token,
                configureBuilder: builder => LoadVerifiedKeys(builder, keyFilePath)).ConfigureAwait(true);

            using HttpClient client = app.GetTestClient();
            gateway.Attach(client);

            string folderId = "folder_live_reload_001";
            SeedPreparedUnlockedWorkspace(folderRepository, TenantA, folderId, "ws_live_001");
            SeedFolderAcl(app.Services, TenantA, folderId);
            string bindingId = folderRepository.Load(folderRepository.CreateStreamName(TenantA, folderId)).RepositoryBindingId.ShouldNotBeNull();

            // Atomically update key config file to add branch_ref without restarting the host.
            OwnerOnlyCredentialFile.WriteTextAtomic(
                keyFilePath,
                JsonSerializer.Serialize(new
                {
                    Folders = new
                    {
                        Confidentiality = new
                        {
                            Tenants = new Dictionary<string, object>(StringComparer.Ordinal)
                            {
                                [TenantA] = new
                                {
                                    ConfidentialFields = new[]
                                    {
                                        ConfidentialOperationalFieldCatalog.BranchRef,
                                        ConfidentialOperationalFieldCatalog.FilePath,
                                        ConfidentialOperationalFieldCatalog.CommitMessage,
                                    },
                                    Keys = new[] { new { KeyAliasId = "k1", KeyBase64 = key1Base64, IsActive = true } },
                                },
                            },
                        },
                    },
                }),
                cancellationToken: token);

            using CancellationTokenSource rotation = CancellationTokenSource.CreateLinkedTokenSource(token);
            rotation.CancelAfter(TimeSpan.FromSeconds(12));
            while (!string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"],
                ConfidentialOperationalFieldCatalog.BranchRef, StringComparison.Ordinal))
            {
                await Task.Delay(50, rotation.Token).ConfigureAwait(true);
            }

            using (IServiceScope checkScope = app.Services.CreateScope())
            {
                ConfidentialOperationPolicySnapshot reloadedPolicy = checkScope.ServiceProvider
                    .GetRequiredService<IConfidentialOperationPolicySource>()
                    .ResolveForTenant(TenantA);
                reloadedPolicy.IsPolicyValid.ShouldBeTrue("Expected credential invariant was not satisfied.");
                reloadedPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.BranchRef).ShouldBeTrue("Expected credential invariant was not satisfied.");
            }

            using HttpRequestMessage branchReq = CreateRequest(
                HttpMethod.Put,
                $"/api/v1/folders/{folderId}/branch-ref-policy",
                "idem_live_reload_policy",
                "corr_live_reload_policy",
                "task_live_reload_policy",
                new
                {
                    requestSchemaVersion = "v1",
                    repositoryBindingId = bindingId,
                    policyRef = "confidential-branch-policy",
                    defaultRef = BranchSentinel,
                    allowedRefPatterns = new[] { BranchSentinel },
                    protectedRefPatterns = Array.Empty<string>(),
                });
            using HttpResponseMessage branchResp = await client.SendAsync(branchReq, token).ConfigureAwait(true);
            string body = await branchResp.Content.ReadAsStringAsync(token).ConfigureAwait(true);
            branchResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, $"status={(int)branchResp.StatusCode}, bodyLength={body.Length}");
        }
        finally
        {
            if (app is not null)
            {
                await app.DisposeAsync().ConfigureAwait(true);
            }

            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static IReadOnlyList<string> LoadAuditLeakageCorpusSentinels()
    {
        string corpusPath = RepositoryTestPaths.ResolveArtifactPath(Path.Combine("tests", "fixtures", "audit-leakage-corpus.json"));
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

    private static void AssertZeroLeakage(string surface, IReadOnlyList<string> sentinels)
    {
        foreach (string sentinel in sentinels)
        {
            surface.Contains(sentinel, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        }

        surface.Contains(Key1Base64, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        surface.Contains(Key2Base64, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        surface.Contains(Key1Hex, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        surface.Contains(Key2Hex, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
    }

    private static void LoadVerifiedKeys(WebApplicationBuilder builder, string path, TimeProvider? clock = null)
    {
        builder.Configuration["Folders:Confidentiality:KeyConfigFilePath"] = path;
        FoldersServerHostComposition.LoadConfidentialKeyConfigFile(builder.Configuration, builder.Configuration, timeProvider: clock);
    }

    private static Task WriteKeyConfigJsonAsync(string path, object payload, CancellationToken token)
    {
        string json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        OwnerOnlyCredentialFile.WriteTextAtomic(path, json, cancellationToken: token);
        return Task.CompletedTask;
    }

    private static ProviderConfidentialCapabilityCatalog CreateOpaqueGitHubCatalog()
    {
        List<ConfidentialOperationCapabilityDescriptor> overrides = [];
        foreach (string op in ProviderOperationCatalog.CanonicalOperationIds)
        {
            foreach (string field in ConfidentialOperationalFieldCatalog.CanonicalFieldIds)
            {
                overrides.Add(ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                    ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                    op,
                    field,
                    ConfidentialOperationLocalPersistenceCheck.None,
                    "verified_opaque_qualification"));
            }
        }

        return new ProviderConfidentialCapabilityCatalog(overrides);
    }

    private static OrganizationProviderBinding CreateProviderBinding(string tenantId, string bindingRef, string providerFamily)
        => new(
            ManagedTenantId: tenantId,
            OrganizationId: tenantId,
            ProviderBindingRef: bindingRef,
            ProviderKind: providerFamily,
            CredentialReferenceId: "cred_ref_qual_1",
            NamingPolicy: OrganizationProviderBindingPolicy.Empty,
            BranchPolicy: OrganizationProviderBindingPolicy.Empty,
            CorrelationId: "corr_seed_binding",
            TaskId: "task-seed",
            IdempotencyKey: $"idem_seed_{bindingRef}",
            IdempotencyFingerprint: $"fp_seed_{bindingRef}",
            ConfiguredStatus: "configured",
            OccurredAt: BaseTime.AddMinutes(-10));

    private static void SeedCreatedFolder(InMemoryFolderRepository repository, string tenantId, string folderId)
    {
        FolderStreamName stream = repository.CreateStreamName(tenantId, folderId);
        _ = repository.AppendIfFingerprintAbsent(
            stream,
            $"idem-seed-create-{folderId}",
            $"fp-seed-create-{folderId}",
            [
                new FolderCreated(
                    tenantId,
                    tenantId,
                    folderId,
                    "Qualification Folder",
                    null,
                    folderId,
                    [],
                    FolderLifecycleState.Active,
                    FolderRepositoryBindingState.Unbound,
                    "user-a",
                    "corr-seed-create",
                    "task-seed-create",
                    $"idem-seed-create-{folderId}",
                    $"fp-seed-create-{folderId}",
                    BaseTime.AddMinutes(-30)),
            ]);
    }

    private static void SeedBoundFolderForCommit(
        InMemoryFolderRepository repository,
        string tenantId,
        string folderId,
        string repositoryBindingId,
        string allowedBranchToken)
    {
        SeedCreatedFolder(repository, tenantId, folderId);
        FolderStreamName stream = repository.CreateStreamName(tenantId, folderId);
        _ = repository.AppendIfFingerprintAbsent(
            stream,
            $"idem-seed-bind-{folderId}",
            $"fp-seed-bind-{folderId}",
            [
                new RepositoryBindingRequested(
                    tenantId,
                    tenantId,
                    folderId,
                    repositoryBindingId,
                    "binding-github",
                    "profile_qual_1",
                    "branch_policy_qual_1",
                    "user-a",
                    "corr-seed-bindreq",
                    "task-seed-bindreq",
                    $"idem-seed-bind-{folderId}",
                    $"fp-seed-bind-{folderId}",
                    BaseTime.AddMinutes(-25)),
                new RepositoryBound(
                    tenantId,
                    tenantId,
                    folderId,
                    repositoryBindingId,
                    "binding-github",
                    "corr-seed-bound",
                    "task-seed-bound",
                    $"idem-seed-bound-{folderId}",
                    $"fp-seed-bound-{folderId}",
                    BaseTime.AddMinutes(-24)),
                new BranchRefPolicyConfigured(
                    tenantId,
                    tenantId,
                    folderId,
                    repositoryBindingId,
                    "branch_policy_qual_1",
                    allowedBranchToken,
                    [allowedBranchToken],
                    [],
                    "user-a",
                    "corr-seed-policy",
                    "task-seed-policy",
                    $"idem-seed-policy-{folderId}",
                    $"fp-seed-policy-{folderId}",
                    BaseTime.AddMinutes(-23)),
            ]);
    }

    private static void SeedPreparedUnlockedWorkspace(InMemoryFolderRepository repository, string tenantId, string folderId, string workspaceId)
    {
        SeedCreatedFolder(repository, tenantId, folderId);
        FolderStreamName stream = repository.CreateStreamName(tenantId, folderId);
        _ = repository.AppendIfFingerprintAbsent(
            stream,
            $"idem-seed-prep-{folderId}",
            $"fp-seed-prep-{folderId}",
            [
                new RepositoryBindingRequested(
                    tenantId,
                    tenantId,
                    folderId,
                    "repo_binding_seed_1",
                    "binding-github",
                    "profile_qual_1",
                    "branch_policy_qual_1",
                    "user-a",
                    "corr-seed-bindreq",
                    "task-seed-bindreq",
                    "idem-seed-bindreq",
                    "fp-seed-bindreq",
                    BaseTime.AddMinutes(-25)),
                new RepositoryBound(
                    tenantId,
                    tenantId,
                    folderId,
                    "repo_binding_seed_1",
                    "binding-github",
                    "corr-seed-bound",
                    "task-seed-bound",
                    "idem-seed-bound",
                    "fp-seed-bound",
                    BaseTime.AddMinutes(-24)),
                new WorkspacePreparationRequested(
                    tenantId,
                    tenantId,
                    folderId,
                    workspaceId,
                    "repo_binding_seed_1",
                    "branch_policy_qual_1",
                    "ws-policy-1",
                    "user-a",
                    "corr-seed-prep",
                    "task-seed-prep",
                    "idem-seed-prep",
                    "fp-seed-prep",
                    BaseTime.AddMinutes(-20)),
                new FolderWorkspaceLifecycleEventRecorded(
                    tenantId,
                    tenantId,
                    folderId,
                    workspaceId,
                    FolderWorkspaceLifecycleEvent.WorkspacePrepared,
                    null,
                    workspaceId,
                    "corr-seed-prep-done",
                    "task-seed-prep",
                    "idem-seed-prep",
                    "fp-seed-prep",
                    BaseTime.AddMinutes(-19),
                    "user-a"),
            ]);
    }

    private static void SeedPreparedLockedWorkspace(
        InMemoryFolderRepository repository,
        string tenantId,
        string folderId,
        string workspaceId,
        string repositoryBindingId,
        string taskId)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow.AddMinutes(-1);
        FolderStreamName stream = repository.CreateStreamName(tenantId, folderId);
        _ = repository.AppendIfFingerprintAbsent(
            stream,
            $"idem-seed-lock-{folderId}-{workspaceId}",
            $"fp-seed-lock-{folderId}-{workspaceId}",
            [
                new WorkspacePreparationRequested(
                    tenantId,
                    tenantId,
                    folderId,
                    workspaceId,
                    repositoryBindingId,
                    "branch_policy_qual_1",
                    "ws-policy-1",
                    "user-a",
                    "corr-seed-prep",
                    taskId,
                    $"idem-seed-lock-{folderId}-{workspaceId}",
                    $"fp-seed-lock-{folderId}-{workspaceId}",
                    now),
                new FolderWorkspaceLifecycleEventRecorded(
                    tenantId,
                    tenantId,
                    folderId,
                    workspaceId,
                    FolderWorkspaceLifecycleEvent.WorkspacePrepared,
                    null,
                    workspaceId,
                    "corr-seed-prep-done",
                    taskId,
                    $"idem-seed-lock-{folderId}-{workspaceId}",
                    $"fp-seed-lock-{folderId}-{workspaceId}",
                    now,
                    "user-a"),
                new WorkspaceLockAcquired(
                    tenantId,
                    tenantId,
                    folderId,
                    workspaceId,
                    FolderWorkspaceLifecycleEvent.WorkspaceLocked,
                    "lock_seed_001",
                    "exclusive_write",
                    1800,
                    taskId,
                    now,
                    now,
                    now.AddSeconds(1800),
                    "lease_fence",
                    "user-a",
                    "corr-seed-lock",
                    taskId,
                    $"idem-seed-lock-{folderId}-{workspaceId}",
                    $"fp-seed-lock-{folderId}-{workspaceId}",
                    now),
                new WorkspaceFileMutationAccepted(
                    tenantId,
                    tenantId,
                    folderId,
                    workspaceId,
                    FolderWorkspaceLifecycleEvent.FileMutated,
                    "op-stage-seed-1",
                    "add",
                    "inline_small_file",
                    "content_allowed",
                    "pd8_v1_" + new string('a', 64),
                    "hashref_" + new string('a', 64),
                    32,
                    "text/plain",
                    "inline_payload",
                    32,
                    "user-a",
                    "corr-seed-stage",
                    taskId,
                    $"idem-seed-lock-{folderId}-{workspaceId}",
                    $"fp-seed-lock-{folderId}-{workspaceId}",
                    now),
            ]);
    }

    private static string ComputeLockOwnershipProof(params string[] fields)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[4];
        foreach (string field in new[] { "workspace-lock-ownership-proof-v1" }.Concat(fields))
        {
            byte[] value = Encoding.UTF8.GetBytes(field);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(length, value.Length);
            hash.AppendData(length);
            hash.AppendData(value);
        }

        return "lock_proof_" + Convert.ToHexStringLower(hash.GetHashAndReset())[..32];
    }

    private static HttpRequestMessage CreateRequest(
        HttpMethod method,
        string path,
        string idempotencyKey,
        string correlationId,
        string taskId,
        object payload)
    {
        HttpRequestMessage request = new(method, path)
        {
            Content = JsonContent.Create(payload),
        };
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        request.Headers.Add("X-Correlation-Id", correlationId);
        request.Headers.Add("X-Hexalith-Task-Id", taskId);
        return request;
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
        Action<IDictionary<string, string?>> configureConfig,
        CancellationToken token,
        Action<IServiceCollection>? configureServices = null,
        Action<WebApplicationBuilder>? configureBuilder = null)
    {
        Dictionary<string, string?> configValues = new(StringComparer.Ordinal);
        configureConfig(configValues);

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Microsoft.Extensions.Hosting.Environments.Development,
        });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(configValues);
        configureBuilder?.Invoke(builder);

        builder.Services.AddSingleton<IConfiguration>(builder.Configuration);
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
        builder.Services.AddSingleton<ITenantContextAccessor>(new TestTenantContextAccessor(TenantA, "user-a"));
        builder.Services.RemoveAll<IEventStoreClaimTransformEvidenceAccessor>();
        builder.Services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(
            new TestClaimTransformEvidenceAccessor(TenantA, "user-a", requireIdentity: false, validateActionToken: false));
        configureServices?.Invoke(builder.Services);

        WebApplication app = builder.Build();
        InMemoryFolderTenantAccessProjectionStore tenantStore =
            (InMemoryFolderTenantAccessProjectionStore)app.Services.GetRequiredService<IFolderTenantAccessProjectionStore>();
        await tenantStore.SaveAsync(
            new FolderTenantAccessProjection
            {
                TenantId = TenantA,
                Enabled = true,
                Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
                {
                    ["user-a"] = new("user-a", "Administrator"),
                },
                Watermark = 1,
                LastEventTimestamp = DateTimeOffset.UtcNow.AddMinutes(-1),
                ProjectionWatermark = $"{TenantA}:1",
            },
            token).ConfigureAwait(false);

        app.Use(async (context, next) =>
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "user-a"),
                new Claim("eventstore:tenant", TenantA),
                new Claim(RouteCatalogSurfacePolicy.ClaimType, "ui"),
            ],
            "confidential-qualification-test"));
            await next(context).ConfigureAwait(false);
        });
        app.UseHistoricalMutationAuthorization();
        app.UseRouting();
        app.MapFoldersServerEndpoints();
        await app.StartAsync(token).ConfigureAwait(false);
        return app;
    }

    private sealed class MutableTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;

        public void Advance(TimeSpan delta) => _now = _now.Add(delta);

        public override DateTimeOffset GetUtcNow() => _now;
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

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Messages);

        public void Dispose() { }

        private sealed class CapturingLogger(ConcurrentQueue<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
                => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
                => messages.Enqueue(formatter(state, exception));
        }
    }

    private sealed class ConflictInjectingAliasStore(string mode) : IConfidentialAliasStore
    {
        private static readonly ConfidentialCorrelationToken CanonicalOne =
            ParseToken("pd8_v1_" + new string('1', 64));

        private static readonly ConfidentialCorrelationToken CanonicalTwo =
            ParseToken("pd8_v1_" + new string('2', 64));

        private static ConfidentialCorrelationToken ParseToken(string value)
            => ConfidentialCorrelationToken.TryParse(value, out ConfidentialCorrelationToken? parsed)
                ? parsed
                : throw new InvalidOperationException("Invalid test token.");

        public IReadOnlyList<ConfidentialAliasLookupMatch> FindLookupMatches(
            string tenantId,
            string canonicalFieldId,
            IReadOnlyCollection<(string KeyAliasId, ConfidentialCorrelationToken LookupToken)> candidates,
            DateTimeOffset asOf)
        {
            if (string.Equals(mode, "multi_key_ambiguous_match", StringComparison.Ordinal) && candidates.Count >= 2)
            {
                (string KeyAliasId, ConfidentialCorrelationToken LookupToken)[] items = candidates.ToArray();
                return
                [
                    new ConfidentialAliasLookupMatch(items[0].KeyAliasId, items[0].LookupToken, CanonicalOne, ConfidentialBindingLifecycleState.Live, false, false),
                    new ConfidentialAliasLookupMatch(items[1].KeyAliasId, items[1].LookupToken, CanonicalTwo, ConfidentialBindingLifecycleState.Live, false, false),
                ];
            }

            if (string.Equals(mode, "active_alias_collision", StringComparison.Ordinal))
            {
                return [];
            }

            return [];
        }

        public ConfidentialAliasStoreCommitOutcome TryMintBindingAndAlias(
            string tenantId,
            string canonicalFieldId,
            string activeKeyAliasId,
            ConfidentialCorrelationToken canonicalToken,
            IReadOnlySet<string> evaluatedLiveKeyAliasIds,
            DateTimeOffset createdAt,
            DateTimeOffset? bindingExpiresAt = null,
            DateTimeOffset? aliasExpiresAt = null)
            => string.Equals(mode, "active_alias_collision", StringComparison.Ordinal)
                ? ConfidentialAliasStoreCommitOutcome.AliasCollision
                : ConfidentialAliasStoreCommitOutcome.BindingConflict;

        public ConfidentialAliasStoreCommitOutcome TryPromoteActiveAlias(
            string tenantId,
            string canonicalFieldId,
            string activeKeyAliasId,
            ConfidentialCorrelationToken activeLookupToken,
            ConfidentialCorrelationToken canonicalToken,
            DateTimeOffset promotedAt,
            DateTimeOffset? aliasExpiresAt = null)
            => ConfidentialAliasStoreCommitOutcome.AliasCollision;

        public IReadOnlyList<ConfidentialAliasLookupMatch> GetAliasesForCanonicalToken(
            string tenantId,
            string canonicalFieldId,
            ConfidentialCorrelationToken canonicalToken,
            DateTimeOffset asOf,
            out ConfidentialBindingLifecycleState? bindingState)
        {
            bindingState = null;
            return [];
        }

        public bool HasUnreachableLiveBinding(string tenantId, string canonicalFieldId, IReadOnlySet<string> liveKeyAliasIds, DateTimeOffset asOf) => false;

        public bool TrySetBindingState(string tenantId, string canonicalFieldId, ConfidentialCorrelationToken canonicalToken, ConfidentialBindingLifecycleState newState, DateTimeOffset changedAt) => false;

        public bool TryExpireLookupAlias(string tenantId, string canonicalFieldId, string keyAliasId, ConfidentialCorrelationToken lookupToken, DateTimeOffset expiredAt) => false;

        public bool TryRemoveLookupAlias(string tenantId, string canonicalFieldId, string keyAliasId, ConfidentialCorrelationToken lookupToken, DateTimeOffset removedAt) => false;

        public void RegisterOpenWindow(string tenantId, string keyAliasId, string windowId, ConfidentialKeyWindowKind kind, DateTimeOffset openedAt, DateTimeOffset? expiresAt = null) { }

        public bool TryCloseWindow(string tenantId, string keyAliasId, string windowId, ConfidentialKeyWindowKind kind, DateTimeOffset closedAt) => false;

        public int CloseWindowAcrossTrackedAliases(string tenantId, string windowId, ConfidentialKeyWindowKind kind, DateTimeOffset closedAt) => 0;

        public ConfidentialRetirementCoverageSnapshot GetRetirementCoverageSnapshot(string tenantId, string retiringKeyAliasId, string activeKeyAliasId, DateTimeOffset asOf)
            => new(retiringKeyAliasId, activeKeyAliasId, 0, 0, 0, 0, 0);
    }

    private sealed class ThrowingWindowAliasStore : IConfidentialAliasStore
    {
        private readonly InMemoryConfidentialAliasStore _inner = new();

        public IReadOnlyList<ConfidentialAliasLookupMatch> FindLookupMatches(string tenantId, string canonicalFieldId, IReadOnlyCollection<(string KeyAliasId, ConfidentialCorrelationToken LookupToken)> candidates, DateTimeOffset asOf)
            => _inner.FindLookupMatches(tenantId, canonicalFieldId, candidates, asOf);

        public ConfidentialAliasStoreCommitOutcome TryMintBindingAndAlias(string tenantId, string canonicalFieldId, string activeKeyAliasId, ConfidentialCorrelationToken canonicalToken, IReadOnlySet<string> evaluatedLiveKeyAliasIds, DateTimeOffset createdAt, DateTimeOffset? bindingExpiresAt = null, DateTimeOffset? aliasExpiresAt = null)
            => _inner.TryMintBindingAndAlias(tenantId, canonicalFieldId, activeKeyAliasId, canonicalToken, evaluatedLiveKeyAliasIds, createdAt, bindingExpiresAt, aliasExpiresAt);

        public ConfidentialAliasStoreCommitOutcome TryPromoteActiveAlias(string tenantId, string canonicalFieldId, string activeKeyAliasId, ConfidentialCorrelationToken activeLookupToken, ConfidentialCorrelationToken canonicalToken, DateTimeOffset promotedAt, DateTimeOffset? aliasExpiresAt = null)
            => _inner.TryPromoteActiveAlias(tenantId, canonicalFieldId, activeKeyAliasId, activeLookupToken, canonicalToken, promotedAt, aliasExpiresAt);

        public IReadOnlyList<ConfidentialAliasLookupMatch> GetAliasesForCanonicalToken(string tenantId, string canonicalFieldId, ConfidentialCorrelationToken canonicalToken, DateTimeOffset asOf, out ConfidentialBindingLifecycleState? bindingState)
            => _inner.GetAliasesForCanonicalToken(tenantId, canonicalFieldId, canonicalToken, asOf, out bindingState);

        public bool HasUnreachableLiveBinding(string tenantId, string canonicalFieldId, IReadOnlySet<string> liveKeyAliasIds, DateTimeOffset asOf)
            => _inner.HasUnreachableLiveBinding(tenantId, canonicalFieldId, liveKeyAliasIds, asOf);

        public bool TrySetBindingState(string tenantId, string canonicalFieldId, ConfidentialCorrelationToken canonicalToken, ConfidentialBindingLifecycleState newState, DateTimeOffset changedAt)
            => _inner.TrySetBindingState(tenantId, canonicalFieldId, canonicalToken, newState, changedAt);

        public bool TryExpireLookupAlias(string tenantId, string canonicalFieldId, string keyAliasId, ConfidentialCorrelationToken lookupToken, DateTimeOffset expiredAt)
            => _inner.TryExpireLookupAlias(tenantId, canonicalFieldId, keyAliasId, lookupToken, expiredAt);

        public bool TryRemoveLookupAlias(string tenantId, string canonicalFieldId, string keyAliasId, ConfidentialCorrelationToken lookupToken, DateTimeOffset removedAt)
            => _inner.TryRemoveLookupAlias(tenantId, canonicalFieldId, keyAliasId, lookupToken, removedAt);

        public void RegisterOpenWindow(string tenantId, string keyAliasId, string windowId, ConfidentialKeyWindowKind kind, DateTimeOffset openedAt, DateTimeOffset? expiresAt = null)
            => throw new IOException("simulated alias store window failure");

        public bool TryCloseWindow(string tenantId, string keyAliasId, string windowId, ConfidentialKeyWindowKind kind, DateTimeOffset closedAt)
            => _inner.TryCloseWindow(tenantId, keyAliasId, windowId, kind, closedAt);

        public int CloseWindowAcrossTrackedAliases(string tenantId, string windowId, ConfidentialKeyWindowKind kind, DateTimeOffset closedAt)
            => _inner.CloseWindowAcrossTrackedAliases(tenantId, windowId, kind, closedAt);

        public ConfidentialRetirementCoverageSnapshot GetRetirementCoverageSnapshot(string tenantId, string retiringKeyAliasId, string activeKeyAliasId, DateTimeOffset asOf)
            => _inner.GetRetirementCoverageSnapshot(tenantId, retiringKeyAliasId, activeKeyAliasId, asOf);
    }

    private sealed class UnknownOutcomeCommitExecutor : IWorkspaceCommitExecutor
    {
        public Task<WorkspaceCommitExecutionResult> CommitAsync(
            WorkspaceCommitExecutionRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(WorkspaceCommitExecutionResult.UnknownOutcome("reconcile_fin_001"));
    }

    private sealed class AlwaysSucceedCommitExecutor : IWorkspaceCommitExecutor
    {
        public Task<WorkspaceCommitExecutionResult> CommitAsync(
            WorkspaceCommitExecutionRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(WorkspaceCommitExecutionResult.Succeeded("commitref_qual_0123456789"));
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

    private sealed class InMemoryReadModelStoreDouble : IReadModelStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
        private readonly Dictionary<string, (string Json, string ETag)> _entries = new(StringComparer.Ordinal);
        private long _etagSequence;

        public string ReadRawJson(string storeName, string key) => _entries[$"{storeName}:{key}"].Json;

        public Task<ReadModelEntry<TValue>> GetAsync<TValue>(string storeName, string key, CancellationToken cancellationToken = default)
            where TValue : class
            => _entries.TryGetValue($"{storeName}:{key}", out (string Json, string ETag) entry)
                ? Task.FromResult(new ReadModelEntry<TValue>(JsonSerializer.Deserialize<TValue>(entry.Json, JsonOptions), entry.ETag))
                : Task.FromResult(new ReadModelEntry<TValue>(null, null));

        public Task SaveAsync<TValue>(string storeName, string key, TValue value, CancellationToken cancellationToken = default)
            where TValue : class
        {
            _entries[$"{storeName}:{key}"] = (JsonSerializer.Serialize(value, JsonOptions), NextETag());
            return Task.CompletedTask;
        }

        public Task<bool> TrySaveAsync<TValue>(string storeName, string key, TValue value, string etag, CancellationToken cancellationToken = default)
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

        public List<string> DecodedEventPayloads { get; } = [];

        public void Attach(HttpClient client) => _client = client;

        public async Task<SubmitCommandResponse> SubmitCommandAsync(SubmitCommandRequest request, CancellationToken cancellationToken = default)
        {
            HttpClient client = _client ?? throw new InvalidOperationException("Test client not attached.");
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
            response.StatusCode.ShouldBe(HttpStatusCode.OK, $"status={(int)response.StatusCode}, bodyLength={body.Length}");
            DomainServiceWireResult wire = JsonSerializer.Deserialize<DomainServiceWireResult>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            wire.IsRejection.ShouldBeFalse($"wireRejected=true, bodyLength={body.Length}");
            foreach (var ev in wire.Events)
            {
                DecodedEventPayloads.Add(Encoding.UTF8.GetString(ev.Payload));
            }

            return new SubmitCommandResponse(request.CorrelationId ?? request.MessageId);
        }

        public Task<EventStoreQueryResult> SubmitQueryAsync(SubmitQueryRequest request, string? ifNoneMatch = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<EventStoreQueryResult<T>> SubmitQueryAsync<T>(SubmitQueryRequest request, string? ifNoneMatch = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<StreamReadPage> ReadStreamAsync(StreamReadRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
