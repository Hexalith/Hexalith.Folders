using System.Net;
using System.Net.Http.Json;

using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Server.Authentication;
using Hexalith.Folders.Testing;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.Server.Tests;

public sealed class FolderAclEndpointTests
{
    private static readonly string ReadAclEntryId = FolderAclContract.DeriveAclEntryId("user", "user-a", "read");

    [Fact]
    public void MapFoldersServerEndpointsShouldRegisterAclRoutes()
    {
        using WebApplication app = BuildApp(new RecordingEventStoreGatewayClient());

        string[] routes = ((IEndpointRouteBuilder)app)
            .DataSources
            .SelectMany(static source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(static endpoint => endpoint.RoutePattern.RawText ?? string.Empty)
            .ToArray();

        routes.ShouldContain("/api/v1/folders/{folderId}/acl");
        routes.ShouldContain("/api/v1/folders/{folderId}/acl/{aclEntryId}");
    }

    [Fact]
    public async Task UpdateFolderAclEntryShouldSubmitGrantCommandForGrantEffect()
    {
        RecordingEventStoreGatewayClient gateway = new();
        await using WebApplication app = BuildApp(gateway);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpRequestMessage request = CreateValidRequest("grant", "read", ReadAclEntryId);

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        SubmitCommandRequest submitted = gateway.Requests.ShouldHaveSingleItem();
        submitted.CommandType.ShouldBe(FoldersServerModule.GrantFolderAccessCommandType);
        submitted.AggregateId.ShouldBe("folder-a");
        submitted.ShouldBeKeyedUlidEnvelope("idempotency-a");
        System.Text.Json.JsonElement operation = submitted.Payload.GetProperty("operations")[0];
        operation.GetProperty("principalKind").GetString().ShouldBe("user");
        operation.GetProperty("principalId").GetString().ShouldBe("user-a");
        operation.GetProperty("action").GetString().ShouldBe("read_metadata");
    }

    [Fact]
    public async Task UpdateFolderAclEntryShouldSubmitRevokeCommandForRevokeEffect()
    {
        RecordingEventStoreGatewayClient gateway = new();
        await using WebApplication app = BuildApp(gateway);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpRequestMessage request = CreateValidRequest("revoke", "read", ReadAclEntryId);

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        SubmitCommandRequest submitted = gateway.Requests.ShouldHaveSingleItem();
        submitted.CommandType.ShouldBe(FoldersServerModule.RevokeFolderAccessCommandType);
    }

    [Fact]
    public async Task UpdateAndListFolderAclEntryShouldRoundTrip128CharOpaqueSubjectRef()
    {
        string longPrincipalId = "UserOpaque128_" + new string('A', 114);
        longPrincipalId.Length.ShouldBe(128);
        string aclEntryId = FolderAclContract.DeriveAclEntryId("user", longPrincipalId, "administer");
        aclEntryId.Length.ShouldBe(68);
        aclEntryId.StartsWith("acl_", StringComparison.Ordinal).ShouldBeTrue();

        FolderPermissionProjection projection = new(
            "tenant-a",
            "organization-a",
            "folder-a",
            2,
            IsCreated: true,
            IsArchived: false,
            DateTimeOffset.UtcNow,
            [
                new FolderPermissionOverrideEntry(
                    FolderAccessPrincipalKind.User,
                    longPrincipalId,
                    FolderAclContract.AdministerAction,
                    IsGranted: true,
                    AccessSequence: 1,
                    DateTimeOffset.UtcNow),
            ],
            []);

        RecordingEventStoreGatewayClient gateway = new();
        await using WebApplication app = BuildApp(gateway, aclReadModel: new StaticFolderAclReadModel(projection));
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();

        using HttpRequestMessage grantRequest = new(HttpMethod.Put, $"/api/v1/folders/folder-a/acl/{aclEntryId}")
        {
            Content = JsonContent.Create(new
            {
                requestSchemaVersion = "v1",
                subjectRef = $"user:{longPrincipalId}",
                permissionLevel = "administer",
                effect = "grant",
            }),
        };
        grantRequest.Headers.Add("Idempotency-Key", "idempotency-long-grant");
        grantRequest.Headers.Add("X-Correlation-Id", "correlation-a");
        grantRequest.Headers.Add("X-Hexalith-Task-Id", "task-a");

        using HttpResponseMessage grantResponse = await client.SendAsync(grantRequest, TestContext.Current.CancellationToken);
        grantResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted);

        using HttpResponseMessage listResponse = await client.GetAsync("/api/v1/folders/folder-a/acl", TestContext.Current.CancellationToken);
        string listJson = await listResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        listResponse.StatusCode.ShouldBe(HttpStatusCode.OK, listJson);

        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(listJson);
        System.Text.Json.JsonElement listedEntry = document.RootElement.GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        string listedAclEntryId = listedEntry.GetProperty("aclEntryId").GetString()!;
        listedAclEntryId.ShouldBe(aclEntryId);
        listedEntry.GetProperty("subjectRef").GetString().ShouldBe($"user:{longPrincipalId}");
        listedEntry.GetProperty("permissionLevel").GetString().ShouldBe("administer");
        listedEntry.GetProperty("effect").GetString().ShouldBe("grant");

        using HttpRequestMessage revokeRequest = new(HttpMethod.Put, $"/api/v1/folders/folder-a/acl/{listedAclEntryId}")
        {
            Content = JsonContent.Create(new
            {
                requestSchemaVersion = "v1",
                subjectRef = $"user:{longPrincipalId}",
                permissionLevel = "administer",
                effect = "revoke",
            }),
        };
        revokeRequest.Headers.Add("Idempotency-Key", "idempotency-long-revoke");
        revokeRequest.Headers.Add("X-Correlation-Id", "correlation-a");
        revokeRequest.Headers.Add("X-Hexalith-Task-Id", "task-a");

        using HttpResponseMessage revokeResponse = await client.SendAsync(revokeRequest, TestContext.Current.CancellationToken);
        revokeResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        gateway.Requests.Count.ShouldBe(2);
        gateway.Requests[0].CommandType.ShouldBe(FoldersServerModule.GrantFolderAccessCommandType);
        gateway.Requests[1].CommandType.ShouldBe(FoldersServerModule.RevokeFolderAccessCommandType);
    }

    [Fact]
    public async Task UpdateFolderAclEntryShouldRejectAclEntryIdMismatchBeforeGatewaySubmit()
    {
        RecordingEventStoreGatewayClient gateway = new();
        await using WebApplication app = BuildApp(gateway);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        // aclEntryId derived for "read" but the path uses the "administer" id => mismatch.
        using HttpRequestMessage request = CreateValidRequest("grant", "read", FolderAclContract.DeriveAclEntryId("user", "user-a", "administer"));

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        json.ShouldContain("\"code\":\"acl_entry_id_mismatch\"");
        gateway.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task UpdateFolderAclEntryShouldRejectUnsupportedSchemaVersionBeforeGatewaySubmit()
    {
        RecordingEventStoreGatewayClient gateway = new();
        await using WebApplication app = BuildApp(gateway);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpRequestMessage request = CreateValidRequest("grant", "read", ReadAclEntryId, requestSchemaVersion: "v2");

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        json.ShouldContain("\"code\":\"unsupported_request_schema_version\"");
        gateway.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task UpdateFolderAclEntryShouldRejectUnauthenticatedCaller()
    {
        RecordingEventStoreGatewayClient gateway = new();
        await using WebApplication app = BuildApp(gateway, tenantId: null, principalId: null);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpRequestMessage request = CreateValidRequest("grant", "read", ReadAclEntryId);

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        json.ShouldContain("\"category\":\"authentication_failure\"");
        json.ShouldNotContain("folder-a", Case.Sensitive);
        json.ShouldNotContain("user-a", Case.Sensitive);
        gateway.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task ListFolderAclEntriesShouldRejectIdempotencyKey()
    {
        await using WebApplication app = BuildApp(new RecordingEventStoreGatewayClient());
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/v1/folders/folder-a/acl");
        request.Headers.Add("X-Correlation-Id", "correlation-a");
        request.Headers.Add("Idempotency-Key", "idempotency-a");

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        json.ShouldContain("\"code\":\"idempotency_key_not_allowed\"");
    }

    [Fact]
    public async Task ListFolderAclEntriesShouldRejectUnsupportedFreshness()
    {
        await using WebApplication app = BuildApp(new RecordingEventStoreGatewayClient());
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/v1/folders/folder-a/acl");
        request.Headers.Add("X-Correlation-Id", "correlation-a");
        request.Headers.Add("X-Hexalith-Freshness", "read_your_writes");

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        json.ShouldContain("\"code\":\"unsupported_read_consistency\"");
    }

    [Fact]
    public async Task ListFolderAclEntriesShouldUseSafeDenialForUnauthenticatedCaller()
    {
        await using WebApplication app = BuildApp(new RecordingEventStoreGatewayClient(), tenantId: null, principalId: null);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/v1/folders/folder-a/acl");
        request.Headers.Add("X-Correlation-Id", "correlation-a");

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        json.ShouldContain("\"category\":\"authentication_failure\"");
    }

    [Fact]
    public async Task ListFolderAclEntriesShouldRejectAnyCanonicalFilterWithFilterNotYetSupported()
    {
        await using WebApplication app = BuildApp(new RecordingEventStoreGatewayClient());
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpResponseMessage response = await client.GetAsync(
            "/api/v1/folders/folder-a/acl?filter=actorreference%3Dactor-a",
            TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        json.ShouldContain("\"code\":\"filter_not_yet_supported\"");
    }

    [Fact]
    public async Task ListFolderAclEntriesShouldRejectMalformedFilterAsValidationError()
    {
        await using WebApplication app = BuildApp(new RecordingEventStoreGatewayClient());
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpResponseMessage response = await client.GetAsync(
            "/api/v1/folders/folder-a/acl?filter=1invalid",
            TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        json.ShouldContain("\"code\":\"validation_error\"");
        json.ShouldNotContain("filter_not_yet_supported");
    }

    [Fact]
    public async Task ListFolderAclEntriesShouldPageMultipleAllowedEntriesWithKnownCursor()
    {
        await using WebApplication app = BuildApp(new RecordingEventStoreGatewayClient());
        SeedAcl(app.Services.GetRequiredService<IFolderRepository>());
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpResponseMessage firstResponse = await client.GetAsync(
            "/api/v1/folders/folder-a/acl?limit=2",
            TestContext.Current.CancellationToken);
        string firstJson = await firstResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using System.Text.Json.JsonDocument first = System.Text.Json.JsonDocument.Parse(firstJson);

        firstResponse.StatusCode.ShouldBe(HttpStatusCode.OK, firstJson);
        System.Text.Json.JsonElement firstEntries = first.RootElement.GetProperty("items");
        firstEntries.GetArrayLength().ShouldBe(2);
        string cursor = first.RootElement.GetProperty("page").GetProperty("cursor").GetString()!;
        cursor.ShouldBe(firstEntries[1].GetProperty("aclEntryId").GetString());
        first.RootElement.GetProperty("page").GetProperty("isTruncated").GetBoolean().ShouldBeTrue();

        using HttpResponseMessage secondResponse = await client.GetAsync(
            $"/api/v1/folders/folder-a/acl?limit=2&cursor={Uri.EscapeDataString(cursor)}",
            TestContext.Current.CancellationToken);
        string secondJson = await secondResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using System.Text.Json.JsonDocument second = System.Text.Json.JsonDocument.Parse(secondJson);

        secondResponse.StatusCode.ShouldBe(HttpStatusCode.OK, secondJson);
        System.Text.Json.JsonElement secondEntries = second.RootElement.GetProperty("items");
        secondEntries.GetArrayLength().ShouldBe(1);
        secondEntries[0].GetProperty("aclEntryId").GetString().ShouldNotBe(cursor);
        second.RootElement.GetProperty("page").GetProperty("isTruncated").GetBoolean().ShouldBeFalse();
        second.RootElement.GetProperty("page").TryGetProperty("cursor", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task ListFolderAclEntriesShouldReadTheDurableProjectionWithoutActorRepositoryBegin()
    {
        FolderPermissionProjection projection = new("tenant-a", "organization-a", "folder-a", 3,
            IsCreated: true, IsArchived: false, DateTimeOffset.UtcNow,
            [new FolderPermissionOverrideEntry(FolderAccessPrincipalKind.User, "user-b",
                "read_metadata", IsGranted: true, AccessSequence: 1, DateTimeOffset.UtcNow),
                new FolderPermissionOverrideEntry(FolderAccessPrincipalKind.Group, "group-a",
                    "mutate_files", IsGranted: false, AccessSequence: 2, DateTimeOffset.UtcNow)], []);
        await using WebApplication app = BuildApp(new RecordingEventStoreGatewayClient(),
            aclReadModel: new StaticFolderAclReadModel(projection));
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpResponseMessage response = await client.GetAsync(
            "/api/v1/folders/folder-a/acl", TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, json);
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(json);
        System.Text.Json.JsonElement items = document.RootElement.GetProperty("items");
        items.GetArrayLength().ShouldBe(2);
        System.Text.Json.JsonElement granted = items.EnumerateArray()
            .Single(item => item.GetProperty("subjectRef").GetString() == "user:user-b");
        granted.GetProperty("subjectRef").GetString().ShouldBe("user:user-b");
        granted.GetProperty("permissionLevel").GetString().ShouldBe("read");
        granted.GetProperty("effect").GetString().ShouldBe("grant");
        System.Text.Json.JsonElement revoked = items.EnumerateArray()
            .Single(item => item.GetProperty("subjectRef").GetString() == "group:group-a");
        revoked.GetProperty("subjectRef").GetString().ShouldBe("group:group-a");
        revoked.GetProperty("permissionLevel").GetString().ShouldBe("write");
        revoked.GetProperty("effect").GetString().ShouldBe("revoke");
    }

    [Theory]
    [InlineData("organization_baseline")]
    [InlineData("tenant-a")]
    [InlineData("provider-binding-a")]
    public async Task ListFolderAclEntriesShouldNotTreatReservedScopeAsFolder(string folderId)
    {
        await using WebApplication app = BuildApp(new RecordingEventStoreGatewayClient());
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpResponseMessage response = await client.GetAsync(
            $"/api/v1/folders/{folderId}/acl", TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        json.ShouldNotContain(folderId, Case.Sensitive);
    }

    [Fact]
    public async Task ArchiveAfterAuthorizationShouldReturnSafeDenialWithoutAclEntries()
    {
        ArchivingFolderAclReadModel changing = new(new("tenant-a", "tenant-a", "folder-a", 1,
            true, false, DateTimeOffset.UtcNow.AddSeconds(-1),
            [new(FolderAccessPrincipalKind.User, "sensitive-acl-principal", "read_metadata", true, 1,
                DateTimeOffset.UtcNow.AddSeconds(-1))], []));
        await using WebApplication app = BuildApp(new RecordingEventStoreGatewayClient(),
            aclReadModel: changing, permissionReadModel: changing);
        await app.StartAsync(TestContext.Current.CancellationToken);
        using HttpClient client = app.GetTestClient();

        using HttpResponseMessage response = await client.GetAsync("/api/v1/folders/folder-a/acl",
            TestContext.Current.CancellationToken);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        body.ShouldContain("metadata_only");
        body.ShouldNotContain("items");
        body.ShouldNotContain("sensitive-acl-principal");
        body.ShouldNotContain("folder-a");
        changing.AuthorizationReads.ShouldBe(1);
        changing.AclReads.ShouldBe(1);
    }

    [Fact]
    public async Task ListFolderAclEntriesShouldRejectUnknownInRangeCursorAsTampered()
    {
        await using WebApplication app = BuildApp(new RecordingEventStoreGatewayClient());
        SeedAcl(app.Services.GetRequiredService<IFolderRepository>());
        await app.StartAsync(TestContext.Current.CancellationToken);

        string unknownCursor = FolderAclContract.DeriveAclEntryId("user", "user-z", "read");
        using HttpClient client = app.GetTestClient();
        using HttpResponseMessage response = await client.GetAsync(
            $"/api/v1/folders/folder-a/acl?cursor={Uri.EscapeDataString(unknownCursor)}",
            TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        json.ShouldContain("\"category\":\"validation_error\"");
        json.ShouldContain("\"code\":\"cursor_tampered\"");
    }

    [Fact]
    public async Task ListFolderAclEntriesShouldRejectLimitOutsideTheClosedRange()
    {
        await using WebApplication app = BuildApp(new RecordingEventStoreGatewayClient());
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpResponseMessage response = await client.GetAsync(
            "/api/v1/folders/folder-a/acl?limit=1001",
            TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        json.ShouldContain("\"code\":\"invalid_pagination\"");
    }

    [Fact]
    public async Task ListFolderAclEntriesShouldRejectAnOverlongCursorAsTampered()
    {
        await using WebApplication app = BuildApp(new RecordingEventStoreGatewayClient());
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpResponseMessage response = await client.GetAsync(
            "/api/v1/folders/folder-a/acl?cursor=" + new string('a', 257),
            TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        json.ShouldContain("\"code\":\"cursor_tampered\"");
    }

    private static HttpRequestMessage CreateValidRequest(
        string effect,
        string permissionLevel,
        string aclEntryId,
        string requestSchemaVersion = "v1")
    {
        HttpRequestMessage request = new(HttpMethod.Put, $"/api/v1/folders/folder-a/acl/{aclEntryId}")
        {
            Content = JsonContent.Create(new
            {
                requestSchemaVersion,
                subjectRef = "user:user-a",
                permissionLevel,
                effect,
            }),
        };
        request.Headers.Add("Idempotency-Key", "idempotency-a");
        request.Headers.Add("X-Correlation-Id", "correlation-a");
        request.Headers.Add("X-Hexalith-Task-Id", "task-a");
        return request;
    }

    private static void SeedAcl(IFolderRepository repository)
    {
        DateTimeOffset now = new(2026, 9, 22, 12, 0, 0, TimeSpan.Zero);
        IFolderEvent[] events =
        [
            new FolderCreated(
                "tenant-a", "organization-a", "folder-a", "Folder A", null, null, [],
                FolderLifecycleState.Active, FolderRepositoryBindingState.Unbound,
                "user-a", "correlation-seed", "task-seed", "idempotency-seed", "fingerprint-seed", now),
            new FolderAccessGranted(
                "tenant-a", "organization-a", "folder-a", FolderAccessPrincipalKind.User, "user-a", "read_metadata",
                "user-a", "correlation-seed", "task-seed", "idempotency-seed-1", "fingerprint-seed-1", 1, now),
            new FolderAccessGranted(
                "tenant-a", "organization-a", "folder-a", FolderAccessPrincipalKind.User, "user-b", "mutate_files",
                "user-a", "correlation-seed", "task-seed", "idempotency-seed-2", "fingerprint-seed-2", 2, now),
            new FolderAccessGranted(
                "tenant-a", "organization-a", "folder-a", FolderAccessPrincipalKind.Group, "group-a", "manage_folder_access",
                "user-a", "correlation-seed", "task-seed", "idempotency-seed-3", "fingerprint-seed-3", 3, now),
        ];
        FolderStreamName stream = repository.CreateStreamName("tenant-a", "folder-a");
        repository.AppendIfFingerprintAbsent(stream, "idempotency-seed", "fingerprint-seed", events)
            .ShouldBe(FolderAppendOutcome.Appended);
    }

    private static WebApplication BuildApp(
        RecordingEventStoreGatewayClient gateway,
        string? tenantId = "tenant-a",
        string? principalId = "user-a",
        IFolderAclReadModel? aclReadModel = null,
        IEffectivePermissionsReadModel? permissionReadModel = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Microsoft.Extensions.Hosting.Environments.Development,
        });
        builder.WebHost.UseTestServer();
        builder.Services.AddFoldersServerTestDefaults();
        builder.Services.AddFoldersServer();
        builder.Services.AddInMemoryFolderRepository();
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore>(TenantStore(tenantId, principalId));
        builder.Services.RemoveAll<IEffectivePermissionsReadModel>();
        builder.Services.AddSingleton<IEffectivePermissionsReadModel>(permissionReadModel ?? PermissionReadModel());
        if (aclReadModel is not null)
        {
            builder.Services.AddSingleton(aclReadModel);
        }
        builder.Services.RemoveAll<IEventStoreAuthorizationValidator>();
        builder.Services.AddSingleton<IEventStoreAuthorizationValidator, AllowingEventStoreAuthorizationValidator>();
        builder.Services.RemoveAll<IEventStoreGatewayClient>();
        builder.Services.AddSingleton<IEventStoreGatewayClient>(gateway);
        builder.Services.RemoveAll<ITenantContextAccessor>();
        builder.Services.AddSingleton<ITenantContextAccessor>(new StaticTenantContextAccessor(tenantId, principalId));
        builder.Services.RemoveAll<IEventStoreClaimTransformEvidenceAccessor>();
        builder.Services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(new StaticClaimTransformEvidenceAccessor(tenantId, principalId));
        WebApplication app = builder.Build();
        app.MapFoldersServerEndpoints();
        return app;
    }

    private static InMemoryFolderTenantAccessProjectionStore TenantStore(string? tenantId, string? principalId)
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        if (!string.IsNullOrWhiteSpace(tenantId) && !string.IsNullOrWhiteSpace(principalId))
        {
            store.SaveAsync(new FolderTenantAccessProjection
            {
                TenantId = tenantId,
                Enabled = true,
                Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
                {
                    [principalId] = new(principalId, "Member"),
                },
                Watermark = 1,
                ProjectionWatermark = $"{tenantId}:1",
                LastEventTimestamp = DateTimeOffset.UtcNow,
            }).GetAwaiter().GetResult();
        }

        return store;
    }

    private static InMemoryEffectivePermissionsReadModel PermissionReadModel()
    {
        DateTimeOffset observedAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        InMemoryEffectivePermissionsReadModel readModel = new();
        readModel.Save(new EffectivePermissionsReadModelSnapshot(
            ManagedTenantId: "tenant-a",
            OrganizationId: "organization-a",
            FolderId: "folder-a",
            LifecycleState: EffectivePermissionsFolderLifecycleState.Active,
            EvidenceRows:
            [
                new(
                    EffectivePermissionEvidenceSource.FolderOverrideGrant,
                    EffectivePermissionPrincipal.User("user-a"),
                    "read_metadata",
                    Sequence: 1,
                    EffectiveAt: observedAt),
            ],
            Freshness: new EffectivePermissionsFreshness(
                ReadConsistency: "read_your_writes",
                ObservedAt: observedAt,
                ProjectionWatermark: "permissions:1",
                Stale: false,
                ReasonCode: null),
            RevocationFreshnessEstablished: true,
            TaskScope: null));
        return readModel;
    }

    private sealed class StaticTenantContextAccessor(string? authoritativeTenantId, string? principalId) : ITenantContextAccessor
    {
        public string? AuthoritativeTenantId => authoritativeTenantId;

        public string? PrincipalId => principalId;
    }

    private sealed class StaticFolderAclReadModel(FolderPermissionProjection projection) : IFolderAclReadModel
    {
        public Task<FolderPermissionProjection?> GetCurrentAsync(string tenantId, string folderId,
            CancellationToken cancellationToken = default)
            => Task.FromResult<FolderPermissionProjection?>(tenantId == projection.TenantId
                && folderId == projection.FolderId ? projection : null);
    }

    private sealed class StaticClaimTransformEvidenceAccessor(string? tenantId, string? principalId)
        : IEventStoreClaimTransformEvidenceAccessor
    {
        public EventStoreClaimTransformEvidence GetEvidence(string actionToken)
            => string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(principalId)
                ? EventStoreClaimTransformEvidence.Missing()
                : EventStoreClaimTransformEvidence.Allowed(tenantId, principalId, [actionToken]);
    }

    private sealed class RecordingEventStoreGatewayClient : IEventStoreGatewayClient
    {
        public List<SubmitCommandRequest> Requests { get; } = [];

        public Task<SubmitCommandResponse> SubmitCommandAsync(
            SubmitCommandRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(new SubmitCommandResponse(request.CorrelationId ?? request.MessageId));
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
