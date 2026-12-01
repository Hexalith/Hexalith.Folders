using System.Net;
using System.Text;
using System.Text.Json;

using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Queries.FileContext;
using Hexalith.Folders.Queries.Folders;
using Hexalith.Folders.Queries.OpsConsole;
using Hexalith.Folders.Queries.ProviderReadiness;
using Hexalith.Folders.Server.Authentication;
using Hexalith.Folders.Testing;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Server.Tests;

/// <summary>
/// Regression tests for DW-267 asserting bounded item/classification counts, bounded serialized
/// payload sizes, metadata-only redaction, and zero invocations across provider, repository,
/// file, and workspace seams across the entire bounded diagnostic read HTTP surface (both allowed
/// and denied paths).
/// </summary>
public sealed class BoundedDiagnosticReadBoundaryTests
{
    private const int MaxScalarDiagnosticPayloadBytes = 4 * 1024;
    private const int MaxDenialPayloadBytes = 2 * 1024;

    private const string ReadinessPath = "/api/v1/ops-console/readiness-diagnostics";
    private const string ProjectionFreshnessPath = "/api/v1/ops-console/projection-freshness";
    private const string LockPath = "/api/v1/folders/folder-a/workspaces/workspace-a/ops-console/lock-diagnostics";
    private const string DirtyStatePath = "/api/v1/folders/folder-a/workspaces/workspace-a/ops-console/dirty-state-diagnostics";
    private const string FailedOperationPath = "/api/v1/folders/folder-a/workspaces/workspace-a/ops-console/failed-operation-diagnostics";
    private const string SyncStatusPath = "/api/v1/folders/folder-a/workspaces/workspace-a/ops-console/sync-status-diagnostics";
    private const string ProviderStatusPath = "/api/v1/folders/folder-a/ops-console/provider-status-diagnostics";
    private const string SupportEvidencePath = "/api/v1/provider-readiness/support-evidence?limit=500";
    private const string ProviderBindingPath = "/api/v1/provider-bindings/binding-a";
    private const string TaskStatusPath = "/api/v1/tasks/task-a/status?folderId=folder-a";
    private const string EffectivePermissionsPath = "/api/v1/folders/folder-a/effective-permissions";

    private static readonly DateTimeOffset Now = new(2026, 5, 26, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Verifies that the real server DI graph resolves all ten provider, repository, file, and workspace
    /// seam interfaces to the recording spy so non-touch assertions are non-vacuous.
    /// </summary>
    [Fact]
    public async Task ServerDiGraphShouldResolveAllProtectedSeamsToRecordingSpy()
    {
        RecordingDiagnosticSeamSpy spy = new();
        await using WebApplication app = BuildApp(spy);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using IServiceScope scope = app.Services.CreateScope();
        IServiceProvider provider = scope.ServiceProvider;

        provider.GetRequiredService<IProviderCapabilityResolver>().ShouldBeSameAs(spy);
        provider.GetServices<IGitProvider>().ShouldHaveSingleItem().ShouldBeSameAs(spy);
        provider.GetRequiredService<IFolderRepository>().ShouldBeSameAs(spy);
        provider.GetRequiredService<IOrganizationProviderBindingRepository>().ShouldBeSameAs(spy);
        provider.GetRequiredService<IWorkspaceFileContextSource>().ShouldBeSameAs(spy);
        provider.GetRequiredService<IWorkspaceFileContentStore>().ShouldBeSameAs(spy);
        provider.GetRequiredService<IWorkspaceFileDeleteOperationStore>().ShouldBeSameAs(spy);
        provider.GetRequiredService<IWorkspaceCommitExecutor>().ShouldBeSameAs(spy);
        provider.GetRequiredService<IWorkspacePreparationReadinessValidator>().ShouldBeSameAs(spy);
        provider.GetRequiredService<IWorkspaceCommitReadinessValidator>().ShouldBeSameAs(spy);

        spy.AssertZeroTouches();
    }

    /// <summary>
    /// Verifies that all seven ops-console diagnostic endpoints enforce count/payload bounds,
    /// remain metadata-only, and never touch provider, repository, file, or workspace seams.
    /// </summary>
    /// <param name="path">The ops-console diagnostic endpoint path.</param>
    [Theory]
    [InlineData(ReadinessPath)]
    [InlineData(ProjectionFreshnessPath)]
    [InlineData(LockPath)]
    [InlineData(DirtyStatePath)]
    [InlineData(FailedOperationPath)]
    [InlineData(SyncStatusPath)]
    [InlineData(ProviderStatusPath)]
    public async Task AllowedOpsConsoleDiagnosticReadsShouldStayWithinBoundsAndNeverTouchProtectedSeams(string path)
    {
        RecordingDiagnosticSeamSpy spy = new();
        await using WebApplication app = BuildApp(spy);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpRequestMessage request = new(HttpMethod.Get, path);
        request.Headers.Add("X-Correlation-Id", "corr-bounded-ops");
        request.Headers.Add("X-Hexalith-Freshness", "eventually_consistent");

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        int payloadBytes = Encoding.UTF8.GetByteCount(json);
        using JsonDocument document = JsonDocument.Parse(json);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, json);
        payloadBytes.ShouldBeGreaterThan(0);
        payloadBytes.ShouldBeLessThanOrEqualTo(OpsConsoleDiagnosticBounds.MaxSerializedPayloadBytes);

        JsonElement classifications = document.RootElement.GetProperty("fieldClassifications");
        int classificationCount = classifications.GetArrayLength();
        classificationCount.ShouldBeGreaterThanOrEqualTo(1);
        classificationCount.ShouldBeLessThanOrEqualTo(OpsConsoleDiagnosticBounds.MaxFieldClassifications);

        json.ShouldNotContain("tenant-a", Case.Sensitive);
        json.ShouldNotContain("credential-ref-a", Case.Sensitive);
        spy.AssertZeroTouches();
    }

    /// <summary>
    /// Verifies that provider support-evidence, provider-binding, task-status, and effective-permissions
    /// diagnostic reads enforce item-count and payload-size bounds and never touch protected seams.
    /// </summary>
    [Fact]
    public async Task AllowedDiagnosticReadsAcrossProviderTaskAndPermissionSurfacesShouldRespectBoundsAndNeverTouchProtectedSeams()
    {
        RecordingDiagnosticSeamSpy spy = new();
        await using WebApplication app = BuildApp(spy, supportEvidenceProfileCount: 20);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();

        // 20 profiles * 7 capabilities = 140 items in store; requesting limit=500 must clamp to MaxLimit (100).
        using (HttpRequestMessage supportRequest = new(HttpMethod.Get, SupportEvidencePath))
        {
            supportRequest.Headers.Add("X-Correlation-Id", "corr-bounded-support");
            supportRequest.Headers.Add("X-Hexalith-Freshness", "eventually_consistent");
            using HttpResponseMessage response = await client.SendAsync(supportRequest, TestContext.Current.CancellationToken);
            string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            using JsonDocument document = JsonDocument.Parse(json);

            response.StatusCode.ShouldBe(HttpStatusCode.OK, json);
            int itemCount = document.RootElement.GetProperty("items").GetArrayLength();
            itemCount.ShouldBe(ProviderSupportEvidenceQueryHandler.MaxLimit);
            document.RootElement.GetProperty("page").GetProperty("limit").GetInt32().ShouldBe(ProviderSupportEvidenceQueryHandler.MaxLimit);
            document.RootElement.GetProperty("page").GetProperty("isTruncated").GetBoolean().ShouldBeTrue();
            Encoding.UTF8.GetByteCount(json).ShouldBeLessThanOrEqualTo(ProviderSupportEvidenceQueryHandler.MaxSerializedPayloadBytes);
            json.ShouldNotContain("credential-ref-a", Case.Sensitive);
        }

        using (HttpRequestMessage bindingRequest = new(HttpMethod.Get, ProviderBindingPath))
        {
            bindingRequest.Headers.Add("X-Correlation-Id", "corr-bounded-binding");
            bindingRequest.Headers.Add("X-Hexalith-Freshness", "eventually_consistent");
            using HttpResponseMessage response = await client.SendAsync(bindingRequest, TestContext.Current.CancellationToken);
            string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            response.StatusCode.ShouldBe(HttpStatusCode.OK, json);
            Encoding.UTF8.GetByteCount(json).ShouldBeLessThanOrEqualTo(MaxScalarDiagnosticPayloadBytes);
            json.ShouldContain("\"redaction\":\"credential_reference_redacted\"");
            json.ShouldNotContain("credential-ref-a", Case.Sensitive);
        }

        using (HttpRequestMessage taskRequest = new(HttpMethod.Get, TaskStatusPath))
        {
            taskRequest.Headers.Add("X-Correlation-Id", "corr-bounded-task");
            taskRequest.Headers.Add("X-Hexalith-Freshness", "eventually_consistent");
            using HttpResponseMessage response = await client.SendAsync(taskRequest, TestContext.Current.CancellationToken);
            string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            using JsonDocument document = JsonDocument.Parse(json);

            response.StatusCode.ShouldBe(HttpStatusCode.OK, json);
            document.RootElement.GetProperty("taskId").GetString().ShouldBe("task-a");
            Encoding.UTF8.GetByteCount(json).ShouldBeLessThanOrEqualTo(MaxScalarDiagnosticPayloadBytes);
            json.ShouldNotContain("tenant-a", Case.Sensitive);
        }

        using (HttpRequestMessage permissionsRequest = new(HttpMethod.Get, EffectivePermissionsPath))
        {
            permissionsRequest.Headers.Add("X-Correlation-Id", "corr-bounded-perms");
            permissionsRequest.Headers.Add("X-Hexalith-Freshness", "read_your_writes");
            using HttpResponseMessage response = await client.SendAsync(permissionsRequest, TestContext.Current.CancellationToken);
            string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            using JsonDocument document = JsonDocument.Parse(json);

            response.StatusCode.ShouldBe(HttpStatusCode.OK, json);
            document.RootElement.GetProperty("permissions").GetArrayLength().ShouldBeLessThanOrEqualTo(3);
            Encoding.UTF8.GetByteCount(json).ShouldBeLessThanOrEqualTo(MaxScalarDiagnosticPayloadBytes);
            json.ShouldNotContain("tenant-a", Case.Sensitive);
        }

        spy.AssertZeroTouches();
    }

    /// <summary>
    /// Verifies that denied bounded diagnostic reads (unauthenticated, revoked tenant, client identity
    /// mismatch, stale projection, and denied folder ACL) return bounded safe-denial envelopes and never
    /// touch provider, repository, file, or workspace seams.
    /// </summary>
    /// <param name="scenario">The denial scenario to exercise.</param>
    [Theory]
    [InlineData("unauthenticated")]
    [InlineData("tenant_revoked")]
    [InlineData("client_identity_mismatch")]
    [InlineData("stale_tenant_projection")]
    [InlineData("folder_acl_denied")]
    public async Task DeniedBoundedDiagnosticReadsShouldRemainBoundedAndNeverTouchProtectedSeams(string scenario)
    {
        RecordingDiagnosticSeamSpy spy = new();
        string? tenantId = scenario == "unauthenticated" ? null : "tenant-a";
        string? principalId = scenario == "unauthenticated" ? null : "user-a";
        bool principalEnrolled = scenario != "tenant_revoked";
        DateTimeOffset tenantLastEvent = scenario == "stale_tenant_projection" ? Now.AddHours(-2) : Now.AddMinutes(-1);
        bool grantFolderAcl = scenario != "folder_acl_denied";

        await using WebApplication app = BuildApp(
            spy,
            tenantId: tenantId,
            principalId: principalId,
            principalEnrolled: principalEnrolled,
            tenantLastEvent: tenantLastEvent,
            grantFolderAcl: grantFolderAcl);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();

        (string Path, string Freshness)[] routes = scenario == "folder_acl_denied"
            ? [
                (LockPath, "eventually_consistent"),
                (ProviderStatusPath, "eventually_consistent"),
                (TaskStatusPath, "eventually_consistent"),
                (EffectivePermissionsPath, "read_your_writes"),
            ]
            : [
                (ReadinessPath, "eventually_consistent"),
                (ProjectionFreshnessPath, "eventually_consistent"),
                (LockPath, "eventually_consistent"),
                (DirtyStatePath, "eventually_consistent"),
                (FailedOperationPath, "eventually_consistent"),
                (SyncStatusPath, "eventually_consistent"),
                (ProviderStatusPath, "eventually_consistent"),
                (SupportEvidencePath, "eventually_consistent"),
                (ProviderBindingPath, "eventually_consistent"),
                (TaskStatusPath, "eventually_consistent"),
                (EffectivePermissionsPath, "read_your_writes"),
            ];

        foreach ((string basePath, string freshness) in routes)
        {
            string requestPath = scenario == "client_identity_mismatch"
                ? AppendQuery(basePath, "principalId=spoofed-principal-secret")
                : basePath;

            using HttpRequestMessage request = new(HttpMethod.Get, requestPath);
            request.Headers.Add("X-Correlation-Id", "corr-bounded-deny");
            request.Headers.Add("X-Hexalith-Freshness", freshness);

            using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            if (scenario == "folder_acl_denied" && basePath == EffectivePermissionsPath)
            {
                // Effective-permissions reports zero-grant folders as HTTP 200 with denied_safe + empty permissions.
                response.StatusCode.ShouldBe(HttpStatusCode.OK, json);
                using JsonDocument document = JsonDocument.Parse(json);
                document.RootElement.GetProperty("authorizationOutcome").GetString().ShouldBe("denied_safe");
                document.RootElement.GetProperty("permissions").GetArrayLength().ShouldBe(0);
            }
            else
            {
                response.IsSuccessStatusCode.ShouldBeFalse($"{scenario} on {basePath} must deny; body: {json}");
            }

            Encoding.UTF8.GetByteCount(json).ShouldBeLessThanOrEqualTo(MaxDenialPayloadBytes);
            json.ShouldNotContain("credential-ref-a", Case.Sensitive);
            json.ShouldNotContain("spoofed-principal-secret", Case.Sensitive);
            json.ShouldNotContain("opaque_lock_001", Case.Sensitive);
            json.ShouldNotContain("opaque_provider_005", Case.Sensitive);
        }

        spy.AssertZeroTouches();
    }

    /// <summary>
    /// Verifies that an ops-console read model returning an unbounded classification list or oversized
    /// payload fails closed with HTTP 503 <c>read_model_unavailable</c> and never touches protected seams.
    /// </summary>
    /// <param name="path">The ops-console route to test.</param>
    /// <param name="overflowKind">Whether to violate field classification count or serialized byte size.</param>
    [Theory]
    [InlineData(ReadinessPath, "classification_count")]
    [InlineData(LockPath, "classification_count")]
    [InlineData(ReadinessPath, "payload_bytes")]
    [InlineData(LockPath, "payload_bytes")]
    public async Task OversizedOpsConsoleReadModelViewsShouldFailClosedWithoutTouchingProtectedSeams(
        string path,
        string overflowKind)
    {
        RecordingDiagnosticSeamSpy spy = new();
        InMemoryOpsConsoleDiagnosticsReadModel readModel = SeededOpsConsoleReadModel();
        DiagnosticReadFreshness freshness = new("eventually_consistent", Now, "watermark_v1", Stale: false);
        DiagnosticTrustEvidenceView trust = new("available", 420, "not_stale", "none");
        RedactionMetadataView visible = new("metadata_only", "not_redacted");

        DiagnosticFieldClassificationView[] classifications = overflowKind == "classification_count"
            ? Enumerable.Range(0, OpsConsoleDiagnosticBounds.MaxFieldClassifications + 1)
                .Select(i => new DiagnosticFieldClassificationView($"field_{i}", "operator_sanitized"))
                .ToArray()
            : [new("oversizedField", new string('x', OpsConsoleDiagnosticBounds.MaxSerializedPayloadBytes + 128))];

        readModel.Save(new ReadinessDiagnosticsView(
            "tenant-a", "authorized_operator", "degraded", "degraded_but_serving", trust,
            classifications,
            new RedactableDiagnosticIdentifierView("opaque_provider_005", "operator_sanitized", visible),
            new RedactableDiagnosticIdentifierView("opaque_folder_005", "operator_sanitized", visible),
            new RedactableDiagnosticIdentifierView("opaque_workspace_005", "operator_sanitized", visible),
            freshness));

        readModel.Save(new LockDiagnosticsView(
            "tenant-a", "folder-a", "workspace-a", "authorized_operator", "locked", "degraded_but_serving", trust,
            classifications,
            new RedactableDiagnosticIdentifierView("opaque_lock_001", "operator_sanitized", visible),
            freshness));

        await using WebApplication app = BuildApp(spy, opsConsoleReadModel: readModel);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpRequestMessage request = new(HttpMethod.Get, path);
        request.Headers.Add("X-Correlation-Id", "corr-oversized");
        request.Headers.Add("X-Hexalith-Freshness", "eventually_consistent");

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, json);
        json.ShouldContain("\"code\":\"read_model_unavailable\"");
        Encoding.UTF8.GetByteCount(json).ShouldBeLessThanOrEqualTo(MaxDenialPayloadBytes);
        json.ShouldNotContain("oversizedField", Case.Sensitive);
        spy.AssertZeroTouches();
    }

    private static WebApplication BuildApp(
        RecordingDiagnosticSeamSpy spy,
        string? tenantId = "tenant-a",
        string? principalId = "user-a",
        bool principalEnrolled = true,
        DateTimeOffset? tenantLastEvent = null,
        bool grantFolderAcl = true,
        int supportEvidenceProfileCount = 2,
        IOpsConsoleDiagnosticsReadModel? opsConsoleReadModel = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Microsoft.Extensions.Hosting.Environments.Development,
        });
        builder.WebHost.UseTestServer();

        DiagnosticBoundaryAuthStub auth = new(tenantId, principalId);
        InMemoryProviderReadinessEvidenceStore supportStore = SeededSupportEvidenceStore(supportEvidenceProfileCount);
        InMemoryProviderReadinessBindingReadModel bindingReadModel = SeededBindingReadModel();
        InMemoryTaskStatusReadModel taskReadModel = SeededTaskStatusReadModel();

        builder.Services.AddSingleton<IUtcClock>(new FixedUtcClock(Now));
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore>(TenantStore(tenantLastEvent ?? Now.AddMinutes(-1), principalEnrolled));
        builder.Services.AddSingleton<IEffectivePermissionsReadModel>(PermissionReadModel(grantFolderAcl));
        builder.Services.AddSingleton<IOpsConsoleDiagnosticsReadModel>(opsConsoleReadModel ?? SeededOpsConsoleReadModel());
        builder.Services.AddSingleton<IProviderReadinessEvidenceStore>(supportStore);
        builder.Services.AddSingleton<IProviderSupportEvidenceReadModel>(supportStore);
        builder.Services.AddSingleton<IProviderReadinessBindingReader>(bindingReadModel);
        builder.Services.AddSingleton<ITaskStatusReadModel>(taskReadModel);
        builder.Services.AddSingleton<IEventStoreAuthorizationValidator>(auth);
        builder.Services.AddSingleton<ITenantContextAccessor>(auth);
        builder.Services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(auth);

        builder.Services.AddFoldersServerTestDefaults();
        builder.Services.AddFoldersServer();

        // Replace every provider, repository, file, and workspace seam AFTER AddFoldersServer() so
        // the real DI graph routes any accidental seam touch straight into the spy.
        spy.RegisterInto(builder.Services);

        WebApplication app = builder.Build();
        app.MapFoldersServerEndpoints();
        return app;
    }

    private static string AppendQuery(string path, string extraQuery)
        => path.Contains('?', StringComparison.Ordinal)
            ? $"{path}&{extraQuery}"
            : $"{path}?{extraQuery}";

    private static InMemoryOpsConsoleDiagnosticsReadModel SeededOpsConsoleReadModel()
    {
        DiagnosticReadFreshness freshness = new("eventually_consistent", Now, "watermark_v1", Stale: false);
        DiagnosticTrustEvidenceView trust = new("available", 420, "not_stale", "none");
        RedactionMetadataView visible = new("metadata_only", "not_redacted");

        InMemoryOpsConsoleDiagnosticsReadModel readModel = new();

        readModel.Save(new ReadinessDiagnosticsView(
            "tenant-a", "authorized_operator", "degraded", "degraded_but_serving", trust,
            [new("readinessStatus", "consumer_safe")],
            new RedactableDiagnosticIdentifierView("opaque_provider_005", "operator_sanitized", visible),
            new RedactableDiagnosticIdentifierView("opaque_folder_005", "operator_sanitized", visible),
            new RedactableDiagnosticIdentifierView("opaque_workspace_005", "operator_sanitized", visible),
            freshness));

        readModel.Save(new LockDiagnosticsView(
            "tenant-a", "folder-a", "workspace-a", "authorized_operator", "locked", "degraded_but_serving", trust,
            [new("lockReference", "operator_sanitized")],
            new RedactableDiagnosticIdentifierView("opaque_lock_001", "operator_sanitized", visible),
            freshness));

        readModel.Save(new DirtyStateDiagnosticsView(
            "tenant-a", "folder-a", "workspace-a", "authorized_operator", "dirty", "awaiting_human", trust,
            [new("changedPathEvidence", "operator_sanitized")],
            new ChangedPathEvidenceView("digest", "digest_007", Reference: null, "operator_sanitized"),
            freshness));

        readModel.Save(new FailedOperationDiagnosticsView(
            "tenant-a", "folder-a", "workspace-a", "authorized_operator", "failed", "terminal_until_intervention", trust,
            [new("sanitizedErrorCategory", "consumer_safe")],
            "opaque_operation_008", "opaque_task_008", "provider_failure_known",
            new RetryEligibilityView(Eligible: false, "operator_review_required", AdvisoryOnly: true),
            freshness));

        readModel.Save(new ProviderStatusDiagnosticsView(
            "tenant-a", "folder-a", "authorized_operator", "degraded", "degraded_but_serving", trust,
            [new("providerBindingReference", "operator_sanitized")],
            new RedactableDiagnosticIdentifierView("opaque_binding_009", "operator_sanitized", visible),
            "provref_009",
            freshness));

        readModel.Save(new SyncStatusDiagnosticsView(
            "tenant-a", "folder-a", "workspace-a", "authorized_operator", "reconciliation_required", "awaiting_human", trust,
            [new("acceptedCommandState", "consumer_safe")],
            "accepted", "unknown_provider_outcome", "reconciliation_required",
            freshness));

        readModel.Save(new ProjectionFreshnessDiagnosticsView(
            "tenant-a", "authorized_operator", "folders_workspace_status", "stale", 1800, 32, "projection_lag", "none",
            "bounded_target_v1",
            [new("projectionName", "consumer_safe")],
            freshness));

        return readModel;
    }

    private static InMemoryProviderReadinessEvidenceStore SeededSupportEvidenceStore(int profileCount)
    {
        const string evidenceJson = """
        {
          "evidence": {
            "repositoryCreation": "supported",
            "existingRepositoryBinding": "supported",
            "branchRefPolicy": "supported",
            "fileOperations": "supported",
            "commitStatus": "supported",
            "providerErrors": "supported",
            "failureBehavior": "documented"
          }
        }
        """;

        InMemoryProviderReadinessEvidenceStore store = new(new FixedUtcClock(Now));
        for (int index = 0; index < profileCount; index++)
        {
            store.StoreAsync(new ProviderReadinessEvidenceRecord(
                "tenant-a",
                "organization-a",
                "binding-a",
                "github",
                "github",
                $"profile_{index:D16}",
                "ready",
                "success",
                Retryable: false,
                "none",
                Now.AddMinutes(-1),
                "tenant-a:7",
                "corr-support-seed",
                evidenceJson)).GetAwaiter().GetResult();
        }

        return store;
    }

    private static InMemoryProviderReadinessBindingReadModel SeededBindingReadModel()
    {
        InMemoryProviderReadinessBindingReadModel readModel = new();
        readModel.Save(new OrganizationProviderBinding(
            ManagedTenantId: "tenant-a",
            OrganizationId: "organization-a",
            ProviderBindingRef: "binding-a",
            ProviderKind: "github",
            CredentialReferenceId: "credential-ref-a",
            NamingPolicy: new OrganizationProviderBindingPolicy("naming-policy-a", new Dictionary<string, string>(StringComparer.Ordinal)),
            BranchPolicy: new OrganizationProviderBindingPolicy("branch-policy-a", new Dictionary<string, string>(StringComparer.Ordinal)),
            CorrelationId: "binding-corr-a",
            TaskId: "binding-task-a",
            IdempotencyKey: "binding-idempotency-a",
            IdempotencyFingerprint: "binding-fingerprint-a",
            ConfiguredStatus: "configured",
            OccurredAt: Now));
        return readModel;
    }

    private static InMemoryTaskStatusReadModel SeededTaskStatusReadModel()
    {
        InMemoryTaskStatusReadModel readModel = new(new FixedUtcClock(Now));
        readModel.Save(new TaskStatusReadModelSnapshot(
            ManagedTenantId: "tenant-a",
            TaskId: "task-a",
            CurrentState: "ready",
            TerminalState: null,
            LastOperationId: "workspace_status_operation",
            LastFailureCategory: null,
            RetryEligibility: new WorkspaceStatusRetryEligibility(Eligible: false, "not_failed"),
            RetryAfter: null,
            Freshness: new FolderLifecycleFreshness("eventually_consistent", Now, "task_status_watermark_v1", Stale: false, ReasonCode: null),
            EvidenceScope: new FolderLifecycleEvidenceScope(
                ManagedTenantId: "tenant-a",
                PrincipalId: "user-a",
                ActionToken: TaskStatusQueryHandler.ActionToken,
                TaskId: "task-a",
                CorrelationId: "corr-bounded-task",
                AuthorizationWatermark: "permission_watermark_v1"))
        {
            FolderId = "folder-a",
        });
        return readModel;
    }

    private static InMemoryFolderTenantAccessProjectionStore TenantStore(DateTimeOffset lastEvent, bool principalEnrolled)
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        store.SaveAsync(new FolderTenantAccessProjection
        {
            TenantId = "tenant-a",
            Enabled = true,
            Principals = principalEnrolled
                ? new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
                {
                    ["user-a"] = new("user-a", "Member"),
                }
                : new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal),
            Watermark = 7,
            ProjectionWatermark = "tenant-a:7",
            LastEventTimestamp = lastEvent,
        }).GetAwaiter().GetResult();
        return store;
    }

    private static InMemoryEffectivePermissionsReadModel PermissionReadModel(bool grantFolderAcl)
    {
        InMemoryEffectivePermissionsReadModel readModel = new();
        readModel.Save(new EffectivePermissionsReadModelSnapshot(
            ManagedTenantId: "tenant-a",
            OrganizationId: "organization-a",
            FolderId: "folder-a",
            LifecycleState: EffectivePermissionsFolderLifecycleState.Active,
            EvidenceRows: grantFolderAcl
                ? [
                    new(
                        EffectivePermissionEvidenceSource.OrganizationBaselineGrant,
                        EffectivePermissionPrincipal.User("user-a"),
                        "read_metadata",
                        Sequence: 1,
                        EffectiveAt: Now),
                ]
                : [],
            Freshness: new EffectivePermissionsFreshness(
                ReadConsistency: "read_your_writes",
                ObservedAt: Now,
                ProjectionWatermark: "permission_watermark_v1",
                Stale: false,
                ReasonCode: null),
            RevocationFreshnessEstablished: true,
            TaskScope: null));
        return readModel;
    }
}
