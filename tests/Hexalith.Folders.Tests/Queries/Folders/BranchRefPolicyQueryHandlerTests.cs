using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Queries.Folders;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Tests.Queries.Folders;

/// <summary>Exercises clock-skew tolerance boundaries directly on <see cref="BranchRefPolicyQueryHandler"/>.</summary>
public sealed class BranchRefPolicyQueryHandlerTests
{
    private const string ActionToken = "read_branch_ref_policy";

    /// <summary>Verifies <see cref="BranchRefPolicyQueryHandler.HandleAsync"/> accepts observations at the 5-minute tolerance and rejects observations 1 tick past it.</summary>
    /// <param name="ticksPastFiveMinutes">Ticks added beyond the shared 5-minute clock-skew tolerance.</param>
    /// <param name="allowed">Whether the handler must allow the observation.</param>
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task HandleAsyncEnforcesSharedClockSkewToleranceBoundary(long ticksPastFiveMinutes, bool allowed)
    {
        DateTimeOffset now = FolderLifecycleStatusTestSupport.Now;
        DateTimeOffset observedAt = now + EventStoreOperationalStatusReadModel.ClockSkewTolerance
            + TimeSpan.FromTicks(ticksPastFiveMinutes);
        BranchRefPolicyReadModelSnapshot snapshot = new(
            "tenant-a",
            "folder-a",
            "repository_binding_opaque_001",
            "branch_policy_v1",
            "branch_ref_main",
            ["branch_ref_feature"],
            ["branch_ref_main"],
            new FolderLifecycleFreshness("eventually_consistent", observedAt, "4", Stale: false, ReasonCode: null),
            new FolderLifecycleEvidenceScope(
                "tenant-a",
                "user-a",
                ActionToken,
                "task-a",
                "corr-a",
                FolderLifecycleStatusTestSupport.AuthorizationWatermark));
        BranchRefPolicyQueryHandler handler = CreateHandler(new StubBranchRefPolicyReadModel(
            BranchRefPolicyReadModelResult.Available(snapshot)));

        BranchRefPolicyQueryResult result = await handler.HandleAsync(
            new BranchRefPolicyQuery(
                "folder-a",
                "tenant-a",
                "user-a",
                FolderLifecycleStatusTestSupport.DefaultClaimTransformEvidence("tenant-a", "user-a", ActionToken),
                "corr-a",
                "task-a",
                ClientControlledTenantValues: null,
                ClientControlledPrincipalValues: null),
            TestContext.Current.CancellationToken);

        if (allowed)
        {
            result.Code.ShouldBe(BranchRefPolicyQueryResultCode.Allowed);
            result.PolicyRef.ShouldBe("branch_policy_v1");
            result.Freshness.ObservedAt.ShouldBe(observedAt);
            result.Freshness.Stale.ShouldBeFalse();
        }
        else
        {
            result.Code.ShouldBe(BranchRefPolicyQueryResultCode.ReadModelUnavailable);
            result.Freshness.Stale.ShouldBeTrue();
            result.Freshness.ReasonCode.ShouldBe("freshness_observed_in_future");
        }
    }

    private static BranchRefPolicyQueryHandler CreateHandler(IBranchRefPolicyReadModel readModel)
    {
        FixedUtcClock clock = new(FolderLifecycleStatusTestSupport.Now);
        CountingTenantAccessProjectionStore tenantStore = new(new FolderTenantAccessProjection
        {
            TenantId = "tenant-a",
            Enabled = true,
            Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
            {
                ["user-a"] = new("user-a", "Member"),
            },
            Watermark = 7,
            LastEventTimestamp = FolderLifecycleStatusTestSupport.Now.AddMinutes(-1),
            ProjectionWatermark = FolderLifecycleStatusTestSupport.TenantWatermark,
        });
        LayeredFolderAuthorizationService authorization = new(
            new TenantAccessAuthorizer(tenantStore, clock, new TenantAccessOptions()),
            new RecordingFolderPermissionEvidenceProvider(
                FolderPermissionEvidenceResult.Allowed(FolderLifecycleStatusTestSupport.AuthorizationWatermark)),
            new RecordingEventStoreAuthorizationValidator(
                EventStoreAuthorizationValidationResult.Allowed("validator_watermark_v1")),
            new RecordingDaprPolicyEvidenceProvider(
                DaprPolicyEvidenceResult.Allowed("folders", "dapr_policy_v1")),
            clock);

        return new BranchRefPolicyQueryHandler(authorization, readModel, clock);
    }
}
