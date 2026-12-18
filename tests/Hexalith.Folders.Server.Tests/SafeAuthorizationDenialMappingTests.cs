using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Server;
using Hexalith.Folders.Server.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Server.Tests;

public sealed class SafeAuthorizationDenialMappingTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 19, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("authentication_denied", 401, "authentication_failure", "no_action", false)]
    [InlineData("claim_transform_denied", 403, "authorization_denied", "no_action", false)]
    [InlineData("tenant_access_denied", 403, "tenant_access_denied", "no_action", false)]
    [InlineData("eventstore_validator_denied", 403, "authorization_denied", "no_action", false)]
    [InlineData("authorization_evidence_malformed", 403, "authorization_denied", "no_action", false)]
    [InlineData("authorization_evidence_malformed", 503, "read_model_unavailable", "retry", true)]
    [InlineData("safe_not_found", 404, "not_found_to_caller", "no_action", false)]
    [InlineData("folder_acl_denied", 404, "not_found_to_caller", "no_action", false)]
    [InlineData("folder_acl_unavailable", 503, "read_model_unavailable", "retry", true)]
    [InlineData("tenant_projection_unavailable", 503, "read_model_unavailable", "retry", true)]
    [InlineData("dapr_policy_denied", 503, "policy_evidence_unavailable", "retry", true)]
    [InlineData("dapr_policy_denied", 403, "policy_denied", "no_action", false)]
    public void MapperShouldReturnSafeProblemDetailsFromDecisionSnapshot(
        string outcomeCode,
        int expectedStatusCode,
        string expectedCategory,
        string expectedClientAction,
        bool retryable)
    {
        LayeredFolderAuthorizationResult result = LayeredFolderAuthorizationResult.Denied(new LayeredFolderAuthorizationDecisionSnapshot(
            TerminalLayer: AuthorizationLayer.FolderAcl,
            OutcomeCode: outcomeCode,
            Retryable: retryable,
            FreshnessClass: "unknown",
            FreshnessWatermark: null,
            CorrelationId: "corr-safe",
            TaskId: "task-safe",
            ActorSafeIdentifier: "actor-safe",
            OperationPolicyClass: "mutation",
            TimingBucket: "not_recorded",
            DecidedAt: Now));

        IResult mapped = FolderAuthorizationDenialMapper.ToHttpResult(result);

        ProblemHttpResult problem = mapped.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(expectedStatusCode);
        problem.ProblemDetails.Extensions["category"].ShouldBe(expectedCategory);
        problem.ProblemDetails.Extensions["code"].ShouldBe(outcomeCode);
        problem.ProblemDetails.Extensions["clientAction"].ShouldBe(expectedClientAction);
        problem.ProblemDetails.Extensions["retryable"].ShouldBe(retryable);
        problem.ProblemDetails.Extensions["correlationId"].ShouldBe("corr-safe");
        problem.ProblemDetails.Extensions["taskId"].ShouldBe("task-safe");
        problem.ProblemDetails.Extensions.ShouldNotContainKey("tenantId");
        problem.ProblemDetails.Extensions.ShouldNotContainKey("folderId");
        problem.ProblemDetails.Extensions.ShouldNotContainKey("exception");
    }

    [Fact]
    public void MapperShouldNotLeakProtectedIdentifiersInBodyExtensions()
    {
        LayeredFolderAuthorizationResult result = LayeredFolderAuthorizationResult.Denied(new LayeredFolderAuthorizationDecisionSnapshot(
            TerminalLayer: AuthorizationLayer.FolderAcl,
            OutcomeCode: LayeredAuthorizationOutcomeCodes.FolderAclDenied,
            Retryable: false,
            FreshnessClass: "fresh",
            FreshnessWatermark: "folder-secret-watermark",
            CorrelationId: "corr-safe",
            TaskId: "task-safe",
            ActorSafeIdentifier: "actor-safe",
            OperationPolicyClass: "mutation",
            TimingBucket: "not_recorded",
            DecidedAt: Now));

        ProblemHttpResult problem = FolderAuthorizationDenialMapper.ToHttpResult(result)
            .ShouldBeOfType<ProblemHttpResult>();
        string body = string.Join("|", problem.ProblemDetails.Extensions.Select(static pair => $"{pair.Key}:{pair.Value}"));

        body.ShouldNotContain("folder-secret-watermark", Case.Sensitive);
        body.ShouldNotContain("tenant-secret", Case.Sensitive);
        body.ShouldNotContain("folder-secret", Case.Sensitive);
    }

    [Fact]
    public async Task Layer4MalformedFolderEvidenceMapsToRetryable503Problem()
    {
        ServiceCollection services = [];
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddFoldersLayeredAuthorization();
        services.RemoveAll<IUtcClock>();
        services.AddSingleton<IUtcClock>(new FixedClock(Now));
        services.RemoveAll<IFolderPermissionEvidenceProvider>();
        services.AddSingleton<IFolderPermissionEvidenceProvider>(new MalformedFolderEvidenceProvider());
        await using ServiceProvider provider = services.BuildServiceProvider();

        IFolderTenantAccessProjectionStore tenants = provider.GetRequiredService<IFolderTenantAccessProjectionStore>();
        await tenants.SaveAsync(new FolderTenantAccessProjection
        {
            TenantId = "tenant-a",
            Enabled = true,
            Watermark = 1,
            ProjectionWatermark = "tenant:1",
            LastEventTimestamp = Now.AddSeconds(-10),
            Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
            {
                ["user-a"] = new("user-a", "Member"),
            },
        }, TestContext.Current.CancellationToken);

        LayeredFolderAuthorizationService service = provider.GetRequiredService<LayeredFolderAuthorizationService>();
        LayeredFolderAuthorizationResult decision = await service.AuthorizeAsync(
            new LayeredFolderAuthorizationContext(
                "tenant-a",
                "user-a",
                "actor-user-a",
                "read_metadata",
                LayeredFolderOperationPolicy.Mutation(),
                EventStoreClaimTransformEvidence.Allowed("tenant-a", "user-a", ["read_metadata"]),
                "folder-a",
                "corr-safe",
                "task-safe",
                new Dictionary<string, string?>(),
                new Dictionary<string, string?>()),
            TestContext.Current.CancellationToken);

        decision.IsAllowed.ShouldBeFalse();
        decision.Decision.TerminalLayer.ShouldBe(AuthorizationLayer.FolderAcl);
        decision.Decision.OutcomeCode.ShouldBe(LayeredAuthorizationOutcomeCodes.AuthorizationEvidenceMalformed);
        decision.Decision.Retryable.ShouldBeTrue();

        ProblemHttpResult problem = FolderAuthorizationDenialMapper.ToHttpResult(decision)
            .ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        problem.ProblemDetails.Extensions["category"].ShouldBe("read_model_unavailable");
        problem.ProblemDetails.Extensions["code"].ShouldBe(LayeredAuthorizationOutcomeCodes.AuthorizationEvidenceMalformed);
        problem.ProblemDetails.Extensions["retryable"].ShouldBe(true);
        problem.ProblemDetails.Extensions["clientAction"].ShouldBe("retry");
    }

    private sealed class FixedClock(DateTimeOffset now) : IUtcClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class MalformedFolderEvidenceProvider : IFolderPermissionEvidenceProvider
    {
        public Task<FolderPermissionEvidenceResult> GetEvidenceAsync(
            FolderPermissionEvidenceRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(FolderPermissionEvidenceResult.FromStatus(FolderPermissionEvidenceStatus.Malformed, "acl:1"));
    }
}
