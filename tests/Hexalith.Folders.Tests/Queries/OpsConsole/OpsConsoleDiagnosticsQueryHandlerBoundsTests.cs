using System.Text;
using System.Text.Json;

using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Queries.OpsConsole;
using Hexalith.Folders.Tests.Queries.Folders;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Tests.Queries.OpsConsole;

/// <summary>
/// Unit tests enforcing count bounds, serialized payload-size bounds, and authorization-before-observation
/// across <see cref="TenantScopedDiagnosticsQueryHandler"/> and <see cref="FolderScopedDiagnosticsQueryHandler"/>.
/// </summary>
public sealed class OpsConsoleDiagnosticsQueryHandlerBoundsTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 27, 12, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Verifies that all seven ops-console diagnostic reads succeed at the maximum permitted classification
    /// count (<see cref="OpsConsoleDiagnosticBounds.MaxFieldClassifications"/>) while staying within the
    /// serialized payload byte ceiling.
    /// </summary>
    [Fact]
    public async Task AllSevenHandlersShouldAllowMaxBoundedClassificationsWithinPayloadSizeLimit()
    {
        DiagnosticFieldClassificationView[] maxClassifications = Classifications(OpsConsoleDiagnosticBounds.MaxFieldClassifications);
        InMemoryOpsConsoleDiagnosticsReadModel store = SeededReadModel(maxClassifications);
        CountingOpsConsoleDiagnosticsReadModel counting = new(store);

        TenantScopedDiagnosticsQueryHandler tenantHandler = CreateTenantHandler(counting);
        FolderScopedDiagnosticsQueryHandler folderHandler = CreateFolderHandler(counting);

        OpsConsoleDiagnosticReadResult<ReadinessDiagnosticsView> readiness = await tenantHandler.GetReadinessAsync(
            "tenant-a", "user-a", TenantEvidence(), "corr-a", null, TestContext.Current.CancellationToken);
        OpsConsoleDiagnosticReadResult<ProjectionFreshnessDiagnosticsView> freshness = await tenantHandler.GetProjectionFreshnessAsync(
            "tenant-a", "user-a", TenantEvidence(), "corr-a", null, TestContext.Current.CancellationToken);
        OpsConsoleDiagnosticReadResult<LockDiagnosticsView> lockDiag = await folderHandler.GetLockAsync(
            FolderRequest(), "workspace-a", TestContext.Current.CancellationToken);
        OpsConsoleDiagnosticReadResult<DirtyStateDiagnosticsView> dirtyDiag = await folderHandler.GetDirtyStateAsync(
            FolderRequest(), "workspace-a", TestContext.Current.CancellationToken);
        OpsConsoleDiagnosticReadResult<FailedOperationDiagnosticsView> failedDiag = await folderHandler.GetFailedOperationAsync(
            FolderRequest(), "workspace-a", TestContext.Current.CancellationToken);
        OpsConsoleDiagnosticReadResult<SyncStatusDiagnosticsView> syncDiag = await folderHandler.GetSyncStatusAsync(
            FolderRequest(), "workspace-a", TestContext.Current.CancellationToken);
        OpsConsoleDiagnosticReadResult<ProviderStatusDiagnosticsView> providerDiag = await folderHandler.GetProviderStatusAsync(
            FolderRequest(), TestContext.Current.CancellationToken);

        AssertAllowedWithinBounds(readiness, static view => view.FieldClassifications);
        AssertAllowedWithinBounds(freshness, static view => view.FieldClassifications);
        AssertAllowedWithinBounds(lockDiag, static view => view.FieldClassifications);
        AssertAllowedWithinBounds(dirtyDiag, static view => view.FieldClassifications);
        AssertAllowedWithinBounds(failedDiag, static view => view.FieldClassifications);
        AssertAllowedWithinBounds(syncDiag, static view => view.FieldClassifications);
        AssertAllowedWithinBounds(providerDiag, static view => view.FieldClassifications);
        counting.Calls.ShouldBe(7);
    }

    /// <summary>
    /// Verifies that all seven ops-console diagnostic reads fail closed with
    /// <see cref="DiagnosticReadResultCode.ReadModelUnavailable"/> when a view has empty classifications,
    /// exceeds <see cref="OpsConsoleDiagnosticBounds.MaxFieldClassifications"/>, or exceeds
    /// <see cref="OpsConsoleDiagnosticBounds.MaxSerializedPayloadBytes"/>.
    /// </summary>
    /// <param name="violation">The bound violation kind to inject.</param>
    [Theory]
    [InlineData("empty_classifications")]
    [InlineData("too_many_classifications")]
    [InlineData("oversized_payload")]
    public async Task AllSevenHandlersShouldFailClosedWhenViewViolatesCountOrSizeBounds(string violation)
    {
        DiagnosticFieldClassificationView[] classifications = violation switch
        {
            "empty_classifications" => [],
            "too_many_classifications" => Classifications(OpsConsoleDiagnosticBounds.MaxFieldClassifications + 1),
            _ => [new("oversizedField", new string('z', OpsConsoleDiagnosticBounds.MaxSerializedPayloadBytes + 64))],
        };

        InMemoryOpsConsoleDiagnosticsReadModel store = SeededReadModel(classifications);
        CountingOpsConsoleDiagnosticsReadModel counting = new(store);

        TenantScopedDiagnosticsQueryHandler tenantHandler = CreateTenantHandler(counting);
        FolderScopedDiagnosticsQueryHandler folderHandler = CreateFolderHandler(counting);

        OpsConsoleDiagnosticReadResult<ReadinessDiagnosticsView> readiness = await tenantHandler.GetReadinessAsync(
            "tenant-a", "user-a", TenantEvidence(), "corr-a", null, TestContext.Current.CancellationToken);
        OpsConsoleDiagnosticReadResult<ProjectionFreshnessDiagnosticsView> freshness = await tenantHandler.GetProjectionFreshnessAsync(
            "tenant-a", "user-a", TenantEvidence(), "corr-a", null, TestContext.Current.CancellationToken);
        OpsConsoleDiagnosticReadResult<LockDiagnosticsView> lockDiag = await folderHandler.GetLockAsync(
            FolderRequest(), "workspace-a", TestContext.Current.CancellationToken);
        OpsConsoleDiagnosticReadResult<DirtyStateDiagnosticsView> dirtyDiag = await folderHandler.GetDirtyStateAsync(
            FolderRequest(), "workspace-a", TestContext.Current.CancellationToken);
        OpsConsoleDiagnosticReadResult<FailedOperationDiagnosticsView> failedDiag = await folderHandler.GetFailedOperationAsync(
            FolderRequest(), "workspace-a", TestContext.Current.CancellationToken);
        OpsConsoleDiagnosticReadResult<SyncStatusDiagnosticsView> syncDiag = await folderHandler.GetSyncStatusAsync(
            FolderRequest(), "workspace-a", TestContext.Current.CancellationToken);
        OpsConsoleDiagnosticReadResult<ProviderStatusDiagnosticsView> providerDiag = await folderHandler.GetProviderStatusAsync(
            FolderRequest(), TestContext.Current.CancellationToken);

        AssertUnavailableAndBounded(readiness);
        AssertUnavailableAndBounded(freshness);
        AssertUnavailableAndBounded(lockDiag);
        AssertUnavailableAndBounded(dirtyDiag);
        AssertUnavailableAndBounded(failedDiag);
        AssertUnavailableAndBounded(syncDiag);
        AssertUnavailableAndBounded(providerDiag);
    }

    /// <summary>
    /// Verifies that pre-observation denials (unauthenticated, revoked tenant, and denied folder ACL)
    /// return bounded metadata-only denial results with zero read-model invocations.
    /// </summary>
    [Fact]
    public async Task DeniedDiagnosticReadsShouldNeverInvokeReadModelAndStayBounded()
    {
        CountingOpsConsoleDiagnosticsReadModel counting = new(SeededReadModel(Classifications(1)));
        TenantScopedDiagnosticsQueryHandler revokedTenantHandler = CreateTenantHandler(counting, principalEnrolled: false);
        FolderScopedDiagnosticsQueryHandler deniedFolderHandler = CreateFolderHandler(counting, grantFolderAcl: false);

        OpsConsoleDiagnosticReadResult<ReadinessDiagnosticsView> unauthTenant = await revokedTenantHandler.GetReadinessAsync(
            null, null, EventStoreClaimTransformEvidence.Missing(), "corr-a", null, TestContext.Current.CancellationToken);
        OpsConsoleDiagnosticReadResult<ProjectionFreshnessDiagnosticsView> revokedTenant = await revokedTenantHandler.GetProjectionFreshnessAsync(
            "tenant-a", "user-a", TenantEvidence(), "corr-a", null, TestContext.Current.CancellationToken);
        OpsConsoleDiagnosticReadResult<LockDiagnosticsView> deniedFolder = await deniedFolderHandler.GetLockAsync(
            FolderRequest(), "workspace-a", TestContext.Current.CancellationToken);
        OpsConsoleDiagnosticReadResult<ProviderStatusDiagnosticsView> deniedProvider = await deniedFolderHandler.GetProviderStatusAsync(
            FolderRequest(), TestContext.Current.CancellationToken);

        unauthTenant.Code.ShouldBe(DiagnosticReadResultCode.AuthenticationRequired);
        unauthTenant.Payload.ShouldBeNull();
        revokedTenant.Code.ShouldBe(DiagnosticReadResultCode.AuthorizationDenied);
        revokedTenant.Payload.ShouldBeNull();
        deniedFolder.Code.ShouldBe(DiagnosticReadResultCode.NotFoundSafe);
        deniedFolder.Payload.ShouldBeNull();
        deniedProvider.Code.ShouldBe(DiagnosticReadResultCode.NotFoundSafe);
        deniedProvider.Payload.ShouldBeNull();

        Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(unauthTenant, WireJson)).ShouldBeLessThanOrEqualTo(1024);
        Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(revokedTenant, WireJson)).ShouldBeLessThanOrEqualTo(1024);
        Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(deniedFolder, WireJson)).ShouldBeLessThanOrEqualTo(1024);
        Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(deniedProvider, WireJson)).ShouldBeLessThanOrEqualTo(1024);
        counting.Calls.ShouldBe(0);
    }

    private static void AssertAllowedWithinBounds<TView>(
        OpsConsoleDiagnosticReadResult<TView> result,
        Func<TView, IReadOnlyList<DiagnosticFieldClassificationView>> classifications)
        where TView : class
    {
        result.Code.ShouldBe(DiagnosticReadResultCode.Allowed);
        result.Payload.ShouldNotBeNull();
        IReadOnlyList<DiagnosticFieldClassificationView> list = classifications(result.Payload);
        list.Count.ShouldBeGreaterThanOrEqualTo(1);
        list.Count.ShouldBeLessThanOrEqualTo(OpsConsoleDiagnosticBounds.MaxFieldClassifications);
        byte[] serialized = JsonSerializer.SerializeToUtf8Bytes(result.Payload, WireJson);
        serialized.Length.ShouldBeLessThanOrEqualTo(OpsConsoleDiagnosticBounds.MaxSerializedPayloadBytes);
        string text = Encoding.UTF8.GetString(serialized);
        text.ShouldNotContain("tenant-a", Case.Sensitive);
    }

    private static void AssertUnavailableAndBounded<TView>(OpsConsoleDiagnosticReadResult<TView> result)
        where TView : class
    {
        result.Code.ShouldBe(DiagnosticReadResultCode.ReadModelUnavailable);
        result.Payload.ShouldBeNull();
        JsonSerializer.SerializeToUtf8Bytes(result, WireJson).Length.ShouldBeLessThanOrEqualTo(1024);
    }

    private static TenantScopedDiagnosticsQueryHandler CreateTenantHandler(
        IOpsConsoleDiagnosticsReadModel readModel,
        bool principalEnrolled = true)
        => new(CreateTenantAuthorizer(principalEnrolled), readModel);

    private static FolderScopedDiagnosticsQueryHandler CreateFolderHandler(
        IOpsConsoleDiagnosticsReadModel readModel,
        bool grantFolderAcl = true)
    {
        FixedUtcClock clock = new(Now);
        InMemoryEffectivePermissionsReadModel permissions = new();
        permissions.Save(new EffectivePermissionsReadModelSnapshot(
            "tenant-a",
            "organization-a",
            "folder-a",
            EffectivePermissionsFolderLifecycleState.Active,
            grantFolderAcl
                ? [
                    new(
                        EffectivePermissionEvidenceSource.OrganizationBaselineGrant,
                        EffectivePermissionPrincipal.User("user-a"),
                        FolderScopedDiagnosticsQueryHandler.ActionToken,
                        Sequence: 1,
                        EffectiveAt: Now),
                ]
                : [],
            new EffectivePermissionsFreshness("read_your_writes", Now, "perm_watermark_v1", Stale: false, ReasonCode: null),
            RevocationFreshnessEstablished: true,
            TaskScope: null));

        LayeredFolderAuthorizationService auth = new(
            CreateTenantAuthorizer(principalEnrolled: true),
            new EffectivePermissionsFolderPermissionEvidenceProvider(permissions, clock),
            new RecordingEventStoreAuthorizationValidator(EventStoreAuthorizationValidationResult.Allowed("validator_watermark_v1")),
            new RecordingDaprPolicyEvidenceProvider(DaprPolicyEvidenceResult.Allowed("folders", "dapr_policy_v1")),
            clock);

        return new FolderScopedDiagnosticsQueryHandler(auth, readModel);
    }

    private static TenantAccessAuthorizer CreateTenantAuthorizer(bool principalEnrolled)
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
            LastEventTimestamp = Now.AddMinutes(-1),
        }).GetAwaiter().GetResult();

        return new TenantAccessAuthorizer(
            store,
            new FixedUtcClock(Now),
            new TenantAccessOptions
            {
                MutationFreshnessBudget = TimeSpan.FromMinutes(5),
                DiagnosticStalenessBudget = TimeSpan.FromMinutes(30),
            });
    }

    private static EventStoreClaimTransformEvidence TenantEvidence()
        => EventStoreClaimTransformEvidence.Allowed(
            "tenant-a",
            "user-a",
            [TenantScopedDiagnosticsQueryHandler.ReadActionToken]);

    private static DiagnosticReadRequest FolderRequest()
        => new(
            "tenant-a",
            "user-a",
            EventStoreClaimTransformEvidence.Allowed("tenant-a", "user-a", [FolderScopedDiagnosticsQueryHandler.ActionToken]),
            "folder-a",
            "corr-a",
            "task-a",
            null,
            null);

    private static DiagnosticFieldClassificationView[] Classifications(int count)
        => Enumerable.Range(0, count)
            .Select(i => new DiagnosticFieldClassificationView($"field_{i}", "operator_sanitized"))
            .ToArray();

    private static InMemoryOpsConsoleDiagnosticsReadModel SeededReadModel(
        IReadOnlyList<DiagnosticFieldClassificationView> classifications)
    {
        DiagnosticReadFreshness freshness = new("eventually_consistent", Now, "watermark_v1", Stale: false);
        DiagnosticTrustEvidenceView trust = new("available", 420, "not_stale", "none");
        RedactionMetadataView visible = new("metadata_only", "not_redacted");

        InMemoryOpsConsoleDiagnosticsReadModel readModel = new();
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
        readModel.Save(new DirtyStateDiagnosticsView(
            "tenant-a", "folder-a", "workspace-a", "authorized_operator", "dirty", "awaiting_human", trust,
            classifications,
            new ChangedPathEvidenceView("digest", "digest_007", Reference: null, "operator_sanitized"),
            freshness));
        readModel.Save(new FailedOperationDiagnosticsView(
            "tenant-a", "folder-a", "workspace-a", "authorized_operator", "failed", "terminal_until_intervention", trust,
            classifications,
            "opaque_operation_008", "opaque_task_008", "provider_failure_known",
            new RetryEligibilityView(Eligible: false, "operator_review_required", AdvisoryOnly: true),
            freshness));
        readModel.Save(new ProviderStatusDiagnosticsView(
            "tenant-a", "folder-a", "authorized_operator", "degraded", "degraded_but_serving", trust,
            classifications,
            new RedactableDiagnosticIdentifierView("opaque_binding_009", "operator_sanitized", visible),
            "provref_009",
            freshness));
        readModel.Save(new SyncStatusDiagnosticsView(
            "tenant-a", "folder-a", "workspace-a", "authorized_operator", "reconciliation_required", "awaiting_human", trust,
            classifications,
            "accepted", "unknown_provider_outcome", "reconciliation_required",
            freshness));
        readModel.Save(new ProjectionFreshnessDiagnosticsView(
            "tenant-a", "authorized_operator", "folders_workspace_status", "stale", 1800, 32, "projection_lag", "none",
            "bounded_target_v1",
            classifications,
            freshness));

        return readModel;
    }
}
