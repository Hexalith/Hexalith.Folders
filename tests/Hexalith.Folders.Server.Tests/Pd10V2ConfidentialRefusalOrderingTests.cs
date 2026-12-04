using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Dapr.Client;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Tests.Projections;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Server.Authorization;
using Hexalith.Folders.Testing;
using Hexalith.Folders.Testing.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.Server.Tests;

public sealed class Pd10V2ConfidentialRefusalOrderingTests
{
    private const string FolderId = "folder_confidential_0001";

    [Theory]
    [InlineData("ArchiveFolder", "POST", "/archive", false)]
    [InlineData("ArchiveFolder", "POST", "/archive", true)]
    [InlineData("AddFile", "POST", "/workspaces/workspace_00000001/files/add", false)]
    [InlineData("AddFile", "POST", "/workspaces/workspace_00000001/files/add", true)]
    [InlineData("ChangeFile", "PUT", "/workspaces/workspace_00000001/files/change", false)]
    [InlineData("ChangeFile", "PUT", "/workspaces/workspace_00000001/files/change", true)]
    [InlineData("RemoveFile", "POST", "/workspaces/workspace_00000001/files/remove", false)]
    [InlineData("RemoveFile", "POST", "/workspaces/workspace_00000001/files/remove", true)]
    public async Task IsolatedV2AuditsAclAllowBeforeConfidentialRefusalAsync(
        string operation, string method, string suffix, bool unknownLength)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        WorkspaceContentProductionGateway gateway = new();
        Pd10V2ConfidentialRefusalAuditSink audit = new();
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development,
        });
        builder.WebHost.UseTestServer();
        builder.Services.AddFoldersServerTestDefaults();
        builder.Services.AddFoldersServer();
        builder.Services.AddInMemoryFolderRepository();
        WorkspaceContentTransportTestServices.Add(builder);
        builder.Services.RemoveAll<IEventStoreGatewayClient>();
        builder.Services.AddSingleton<IEventStoreGatewayClient>(gateway);
        builder.Services.RemoveAll<ITenantContextAccessor>();
        TestTenantContextAccessor identity = new("tenant-a", "user-a");
        builder.Services.AddSingleton<ITenantContextAccessor>(identity);
        builder.Services.RemoveAll<IEventStoreClaimTransformEvidenceAccessor>();
        builder.Services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(new TestClaimTransformEvidenceAccessor(identity));
        builder.Services.RemoveAll<IEventStoreAuthorizationValidator>();
        builder.Services.AddSingleton<IEventStoreAuthorizationValidator, HistoricalMutationAllowingValidator>();
        builder.Services.RemoveAll<IDaprPolicyEvidenceProvider>();
        builder.Services.AddSingleton<IDaprPolicyEvidenceProvider, HistoricalMutationAllowingDaprPolicy>();
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore, InMemoryFolderTenantAccessProjectionStore>();
        builder.Services.RemoveAll<IEffectivePermissionsReadModel>();
        builder.Services.AddSingleton<IEffectivePermissionsReadModel, InMemoryEffectivePermissionsReadModel>();
        builder.Services.RemoveAll<IPd10AuthorizationAuditSink>();
        builder.Services.AddSingleton<IPd10AuthorizationAuditSink>(audit);

        await using WebApplication app = builder.Build();
        await SeedFolderAuthorityAsync(app.Services, token).ConfigureAwait(true);
        WorkspaceContentTransportTestServices.Authenticate(app, ["agent"]);
        app.UsePd10V2CandidateCompatibilitySeam();
        app.UseRouting();
        List<(string? Path, int Status, int AuditCount)> historical = [];
        app.Use(async (context, next) =>
        {
            int priorDecisions = audit.Records.Count;
            await next(context).ConfigureAwait(false);
            if (Pd10V2CandidateCompatibilitySeam.IsHistoricalDispatch(context))
            {
                historical.Add((context.Request.Path.Value, context.Response.StatusCode, priorDecisions));
            }
        });
        app.MapFoldersDomainServiceEndpoints();
        await app.StartAsync(token).ConfigureAwait(true);
        using HttpClient client = app.GetTestClient();

        using HttpResponseMessage invalid = await SendAsync(client, method, suffix, "v1", unknownLength, token).ConfigureAwait(true);
        invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using JsonDocument invalidProblem = await ReadProblemAsync(invalid, token).ConfigureAwait(true);
        invalidProblem.RootElement.GetProperty("code").GetString().ShouldBe("unsupported_request_schema_version");
        historical.ShouldBeEmpty();
        audit.Records.ShouldHaveSingleItem().Operation.ShouldBe(operation);
        audit.Records.ShouldHaveSingleItem().Result.ShouldBe("allow");

        using HttpResponseMessage valid = await SendAsync(client, method, suffix, "v2", unknownLength, token).ConfigureAwait(true);
        valid.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using JsonDocument denial = await ReadProblemAsync(valid, token).ConfigureAwait(true);
        denial.RootElement.GetProperty("code").GetString().ShouldBe("resource_unavailable");
        historical.ShouldHaveSingleItem().ShouldBe((
            $"/api/v1/folders/{FolderId}{suffix}", StatusCodes.Status403Forbidden, 2));
        audit.Records.Count.ShouldBe(2);
        audit.Records.ShouldAllBe(record => record.Operation == operation && record.Result == "allow");
        gateway.Submissions.ShouldBe(0);
        RecordingDaprClient dapr = (RecordingDaprClient)app.Services.GetRequiredService<DaprClient>();
        dapr.TrySaveByteOperations.ShouldBeEmpty();
        dapr.SaveByteStateCallCount.ShouldBe(0);
        dapr.ExecuteStateTransactionCallCount.ShouldBe(0);
    }

    private static async Task SeedFolderAuthorityAsync(IServiceProvider services, CancellationToken token)
    {
        DateTimeOffset observed = DateTimeOffset.UtcNow.AddMinutes(-1);
        var tenants = (InMemoryFolderTenantAccessProjectionStore)services.GetRequiredService<IFolderTenantAccessProjectionStore>();
        await tenants.SaveAsync(new FolderTenantAccessProjection
        {
            TenantId = "tenant-a",
            Enabled = true,
            Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
            {
                ["user-a"] = new("user-a", "Administrator"),
            },
            Watermark = 1,
            ProjectionWatermark = "tenant-a:1",
            LastEventTimestamp = observed,
        }, token).ConfigureAwait(true);
        var permissions = (InMemoryEffectivePermissionsReadModel)services.GetRequiredService<IEffectivePermissionsReadModel>();
        permissions.Save(new EffectivePermissionsReadModelSnapshot(
            ManagedTenantId: "tenant-a",
            OrganizationId: "organization-a",
            FolderId: FolderId,
            LifecycleState: EffectivePermissionsFolderLifecycleState.Active,
            EvidenceRows:
            [
                new(EffectivePermissionEvidenceSource.OrganizationBaselineGrant, EffectivePermissionPrincipal.User("user-a"), "archive_folder", 1, observed),
                new(EffectivePermissionEvidenceSource.OrganizationBaselineGrant, EffectivePermissionPrincipal.User("user-a"), "mutate_files", 2, observed),
            ],
            Freshness: new("read_your_writes", observed, "permission_watermark_v1", Stale: false, ReasonCode: null),
            RevocationFreshnessEstablished: true,
            TaskScope: null));
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, string method, string suffix, string version, bool unknownLength, CancellationToken token)
    {
        string json = CreateBody(suffix, version).ToJsonString();
        using HttpRequestMessage request = new(new HttpMethod(method), $"/api/v2/folders/{FolderId}{suffix}")
        {
            Content = unknownLength
                ? new StreamContent(new Pd10NonSeekableReadStream(Encoding.UTF8.GetBytes(json)))
                : new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        (request.Content.Headers.ContentLength is null).ShouldBe(unknownLength);
        request.Headers.Add("Idempotency-Key", "key_confidential_0001");
        request.Headers.Add("X-Correlation-Id", "corr_confidential_0001");
        request.Headers.Add("X-Hexalith-Task-Id", "task_confidential_0001");
        return await client.SendAsync(request, token).ConfigureAwait(true);
    }

    private static JsonObject CreateBody(string suffix, string version)
    {
        JsonObject body = new() { ["requestSchemaVersion"] = version };
        if (suffix == "/archive")
        {
            body["archiveReasonCode"] = "caller_requested";
            return body;
        }

        string kind = suffix[(suffix.LastIndexOf('/') + 1)..];
        body["operationId"] = "operation_confidential_0001";
        body["fileOperationKind"] = kind;
        body["transportOperation"] = kind == "remove" ? "metadataOnlyRemoval" : "PutFileInline";
        body["expectedFileVersion"] = kind == "add" ? 0 : 1;
        body["expectedLockFence"] = 1;
        body["pathMetadata"] = new JsonObject
        {
            ["normalizedPath"] = "docs/rehearsal.md",
            ["displayName"] = "rehearsal.md",
            ["pathPolicyClass"] = "content_allowed",
            ["unicodeNormalization"] = "NFC",
        };
        if (kind != "remove")
        {
            byte[] content = "synthetic rehearsal content"u8.ToArray();
            body["contentHashReference"] = WorkspaceContentTransportTestServices.Hash(content);
            body["byteLength"] = content.Length;
            body["inlineContent"] = new JsonObject
            {
                ["contentBytes"] = Convert.ToBase64String(content),
                ["mediaType"] = "text/plain",
                ["contentMediaType"] = "text/plain",
            };
        }

        return body;
    }

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response, CancellationToken token)
    {
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(true));
    }
}
