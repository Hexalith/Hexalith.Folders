using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.EventStore.ServiceDefaults.Routing;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Contracts;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Server.Queries;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Server.Tests;

/// <summary>
/// Exercises the Story 6.1 signed delegated owner-read route through the real production
/// <see cref="FoldersServerHostComposition"/> HTTP <c>/query</c> pipeline and <see cref="FolderOwnerReadQueryHandler"/>.
/// </summary>
public sealed class FolderOwnerReadProductionRouteTests
{
    private const string Issuer = "https://identity.example.test/realms/folders";
    private const string ChannelToken = "owner-read-production-sidecar-token";

    /// <summary>Verifies a valid signed <c>projects</c> delegated owner query returns <c>Allowed</c> with exact native evidence.</summary>
    [Fact]
    public async Task ValidSignedProjectsDelegatedOwnerQueryReturnsAllowedWithExactNativeEvidence()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using RSA rsa = RSA.Create(2048);
        RsaSecurityKey key = new(rsa) { KeyId = "owner-read-route" };
        FolderFilePermissionEvidenceProvider evidence = new();
        WebApplication app = await BuildAppAsync(key, evidence, cancellationToken).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appScope = app.ConfigureAwait(true);

        using (IServiceScope scope = app.Services.CreateScope())
        {
            scope.ServiceProvider.GetServices<IDomainQueryHandler>()
                .Where(static handler => handler.Domain == "folders" && handler.QueryType == FolderOwnerReadQuery.QueryType)
                .ShouldHaveSingleItem()
                .ShouldBeOfType<FolderOwnerReadQueryHandler>();
        }

        using HttpClient client = app.GetTestClient();
        QueryEnvelope query = CreateValidProjectsQuery();
        using HttpRequestMessage request = CreateSignedRequest(app, query, key);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        QueryResult result = (await response.Content.ReadFromJsonAsync<QueryResult>(cancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
        result.Success.ShouldBeTrue();
        result.ErrorMessage.ShouldBeNull();
        result.PayloadBytes.ShouldNotBeNull();

        FolderOwnerReadResult payload = JsonSerializer.Deserialize<FolderOwnerReadResult>(result.PayloadBytes, JsonSerializerOptions.Web).ShouldNotBeNull();
        payload.Outcome.ShouldBe(FolderOwnerReadOutcome.Allowed);
        FolderOwnerReadEvidence ownerEvidence = payload.Evidence.ShouldNotBeNull();
        ownerEvidence.ResourceVersion.ShouldBe("5");
        ownerEvidence.ResourceWatermark.ShouldBe("5");
        ownerEvidence.PermissionVersion.ShouldBe(JsonSerializer.Serialize(new[] { "[5,1]", "synthetic-native-tenant-7" }));
        ownerEvidence.LastVerifiedAt.ShouldBe(FolderFileOwnerReadFixture.Now);
        ownerEvidence.AuthorizedAt.ShouldBe(FolderFileOwnerReadFixture.Now);
        evidence.Checks.ShouldBe(2);
    }

    /// <summary>Verifies stale authorization evidence returns HTTP 200 with <c>Stale</c> and null evidence.</summary>
    [Fact]
    public async Task StaleAuthorizationEvidenceReturnsStaleOutcomeWithoutEvidence()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using RSA rsa = RSA.Create(2048);
        RsaSecurityKey key = new(rsa) { KeyId = "owner-read-route" };
        FolderFilePermissionEvidenceProvider evidence = new()
        {
            Evidence = static _ => FolderPermissionEvidenceResult.FromStatus(FolderPermissionEvidenceStatus.Stale, "folder-a:5"),
        };
        WebApplication app = await BuildAppAsync(key, evidence, cancellationToken).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appScope = app.ConfigureAwait(true);
        using HttpClient client = app.GetTestClient();

        QueryEnvelope query = CreateValidProjectsQuery();
        using HttpRequestMessage request = CreateSignedRequest(app, query, key);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        QueryResult result = (await response.Content.ReadFromJsonAsync<QueryResult>(cancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
        result.Success.ShouldBeTrue();
        FolderOwnerReadResult payload = JsonSerializer.Deserialize<FolderOwnerReadResult>(result.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        payload.Outcome.ShouldBe(FolderOwnerReadOutcome.Stale);
        payload.Evidence.ShouldBeNull();
        evidence.Checks.ShouldBe(1);
    }

    /// <summary>Verifies retryable unavailable evidence, pass-2 staleness, and revision drift return HTTP 200 with <c>Unavailable</c> and null evidence.</summary>
    [Theory]
    [InlineData("unavailable", 1)]
    [InlineData("revision-drift", 2)]
    [InlineData("pass-2-stale", 2)]
    public async Task RetryableUnavailableAuthorizationEvidenceAndRevisionDriftReturnUnavailableWithoutEvidence(
        string scenario,
        int expectedChecks)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using RSA rsa = RSA.Create(2048);
        RsaSecurityKey key = new(rsa) { KeyId = "owner-read-route" };
        FolderFilePermissionEvidenceProvider evidence = new()
        {
            Evidence = scenario switch
            {
                "revision-drift" => static attempt => attempt == 1
                    ? FolderFilePermissionEvidenceProvider.Current()
                    : FolderFilePermissionEvidenceProvider.Current() with { PermissionVersion = "[6,1]" },
                "pass-2-stale" => static attempt => attempt == 1
                    ? FolderFilePermissionEvidenceProvider.Current()
                    : FolderPermissionEvidenceResult.FromStatus(FolderPermissionEvidenceStatus.Stale, "folder-a:5"),
                _ => static _ => FolderPermissionEvidenceResult.FromStatus(FolderPermissionEvidenceStatus.Unavailable, "folder-a:5"),
            },
        };
        WebApplication app = await BuildAppAsync(key, evidence, cancellationToken).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appScope = app.ConfigureAwait(true);
        using HttpClient client = app.GetTestClient();

        QueryEnvelope query = CreateValidProjectsQuery();
        using HttpRequestMessage request = CreateSignedRequest(app, query, key);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        QueryResult result = (await response.Content.ReadFromJsonAsync<QueryResult>(cancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
        result.Success.ShouldBeTrue();
        FolderOwnerReadResult payload = JsonSerializer.Deserialize<FolderOwnerReadResult>(result.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        payload.Outcome.ShouldBe(FolderOwnerReadOutcome.Unavailable);
        payload.Evidence.ShouldBeNull();
        evidence.Checks.ShouldBe(expectedChecks);
    }

    /// <summary>Verifies non-retryable authorization denial maps to HTTP 404 nondisclosing <c>safe-denial</c>.</summary>
    [Theory]
    [InlineData("denied-acl", 1)]
    [InlineData("not-found-safe", 1)]
    [InlineData("missing-permission", 0)]
    [InlineData("pass-2-denied-acl", 2)]
    public async Task NonRetryableDenialReturnsNondisclosingSafeDenial(string scenario, int expectedChecks)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using RSA rsa = RSA.Create(2048);
        RsaSecurityKey key = new(rsa) { KeyId = "owner-read-route" };
        FolderFilePermissionEvidenceProvider evidence = new()
        {
            Evidence = scenario switch
            {
                "denied-acl" => static _ => FolderPermissionEvidenceResult.FromStatus(FolderPermissionEvidenceStatus.Denied, "folder-a:5"),
                "not-found-safe" => static _ => FolderPermissionEvidenceResult.FromStatus(FolderPermissionEvidenceStatus.NotFoundSafe, "folder-a:5"),
                "pass-2-denied-acl" => static attempt => attempt == 1
                    ? FolderFilePermissionEvidenceProvider.Current()
                    : FolderPermissionEvidenceResult.FromStatus(FolderPermissionEvidenceStatus.Denied, "folder-a:5"),
                _ => static _ => FolderFilePermissionEvidenceProvider.Current(),
            },
        };
        WebApplication app = await BuildAppAsync(key, evidence, cancellationToken).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appScope = app.ConfigureAwait(true);
        using HttpClient client = app.GetTestClient();

        QueryEnvelope query = CreateValidProjectsQuery();
        if (scenario == "missing-permission")
        {
            query = query with
            {
                CallerAuthority = query.CallerAuthority! with { Permissions = ["read_content"] },
            };
        }

        using HttpRequestMessage request = CreateSignedRequest(app, query, key);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        QueryResult result = (await response.Content.ReadFromJsonAsync<QueryResult>(cancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
        result.ShouldBe(QueryResult.Failure("safe-denial"));
        result.PayloadBytes.ShouldBeNull();
        evidence.Checks.ShouldBe(expectedChecks);
    }

    /// <summary>Verifies malformed payload or envelope shapes return HTTP 400 <c>InvalidEnvelope</c> with zero evidence calls.</summary>
    [Theory]
    [InlineData("malformed-json")]
    [InlineData("empty-payload")]
    [InlineData("non-object")]
    [InlineData("nonempty-object")]
    [InlineData("mismatched-entity")]
    [InlineData("missing-entity")]
    [InlineData("paging")]
    public async Task MalformedPayloadOrEnvelopeShapeReturnsBadRequestBeforeReadingEvidence(string shape)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using RSA rsa = RSA.Create(2048);
        RsaSecurityKey key = new(rsa) { KeyId = "owner-read-route" };
        FolderFilePermissionEvidenceProvider evidence = new();
        WebApplication app = await BuildAppAsync(key, evidence, cancellationToken).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appScope = app.ConfigureAwait(true);
        using HttpClient client = app.GetTestClient();

        QueryEnvelope valid = CreateValidProjectsQuery();
        QueryEnvelope malformed = shape switch
        {
            "malformed-json" => valid with { Payload = "{"u8.ToArray() },
            "empty-payload" => valid with { Payload = [] },
            "non-object" => valid with { Payload = "[]"u8.ToArray() },
            "nonempty-object" => valid with { Payload = "{\"unexpected\":true}"u8.ToArray() },
            "mismatched-entity" => valid with { EntityId = "other-folder" },
            "missing-entity" => valid with { EntityId = null },
            "paging" => valid with { Paging = new QueryPagingOptions(PageSize: 1) },
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        using HttpRequestMessage request = CreateSignedRequest(app, malformed, key);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        QueryResult result = (await response.Content.ReadFromJsonAsync<QueryResult>(cancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
        result.ShouldBe(QueryResult.Failure(QueryAdapterFailureReason.InvalidEnvelope));
        result.PayloadBytes.ShouldBeNull();
        evidence.Checks.ShouldBe(0);
    }

    /// <summary>Verifies missing/wrong authority origin or unverified caller bindings return HTTP 404 <c>safe-denial</c> with zero evidence calls.</summary>
    [Theory]
    [InlineData("missing-authority")]
    [InlineData("wrong-origin-authenticated-caller")]
    [InlineData("wrong-origin-bound-owner-query")]
    [InlineData("missing-binding-claims")]
    [InlineData("tampered-binding-digest")]
    public async Task MissingWrongOriginOrUnverifiedCallerReturnsSafeDenialBeforeReadingEvidence(string scenario)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using RSA rsa = RSA.Create(2048);
        RsaSecurityKey key = new(rsa) { KeyId = "owner-read-route" };
        FolderFilePermissionEvidenceProvider evidence = new();
        WebApplication app = await BuildAppAsync(key, evidence, cancellationToken).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appScope = app.ConfigureAwait(true);
        using HttpClient client = app.GetTestClient();

        QueryEnvelope query = CreateValidProjectsQuery();
        bool includeBindings = true;
        QueryEnvelope? boundForDigest = null;

        if (scenario == "missing-authority")
        {
            query = query with { CallerAuthority = null };
            includeBindings = false;
        }
        else if (scenario == "wrong-origin-authenticated-caller")
        {
            query = query with
            {
                IsDelegated = false,
                CallerAuthority = new("authenticated-caller", [], ["read_metadata"]),
            };
        }
        else if (scenario == "wrong-origin-bound-owner-query")
        {
            query = query with
            {
                CallerAuthority = new("bound-owner-query", [], []),
            };
        }
        else if (scenario == "missing-binding-claims")
        {
            includeBindings = false;
        }
        else if (scenario == "tampered-binding-digest")
        {
            boundForDigest = query with { CorrelationId = "different-correlation" };
        }

        using HttpRequestMessage request = CreateSignedRequest(
            app,
            query,
            key,
            includeQueryBindings: includeBindings,
            bindingTarget: boundForDigest);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        QueryResult result = (await response.Content.ReadFromJsonAsync<QueryResult>(cancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
        result.ShouldBe(QueryResult.Failure("safe-denial"));
        result.PayloadBytes.ShouldBeNull();
        evidence.Checks.ShouldBe(0);
    }

    /// <summary>
    /// Verifies exact <see cref="FolderOwnerReadQueryHandler"/> behavior when a signed <c>delegated-owner-query</c>
    /// does not satisfy <c>FolderOwnerQueryBinding</c>: v1 <c>Allowed</c> outcome is preserved while native owner
    /// evidence is withheld (<c>Evidence == null</c>).
    /// </summary>
    [Theory]
    [InlineData("wrong-workload")]
    [InlineData("missing-originating-context")]
    public async Task NonProjectsWorkloadOrMissingOriginatingContextWithholdsOwnerEvidence(string scenario)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using RSA rsa = RSA.Create(2048);
        RsaSecurityKey key = new(rsa) { KeyId = "owner-read-route" };
        FolderFilePermissionEvidenceProvider evidence = new();
        WebApplication app = await BuildAppAsync(key, evidence, cancellationToken).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appScope = app.ConfigureAwait(true);
        using HttpClient client = app.GetTestClient();

        QueryEnvelope query = CreateValidProjectsQuery();
        query = scenario == "wrong-workload"
            ? query with { AuthenticatedWorkloadId = "other-workload" }
            : query with { CallerAuthority = query.CallerAuthority! with { OriginatingContext = null } };

        using HttpRequestMessage request = CreateSignedRequest(app, query, key);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        QueryResult result = (await response.Content.ReadFromJsonAsync<QueryResult>(cancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
        result.Success.ShouldBeTrue();
        FolderOwnerReadResult payload = JsonSerializer.Deserialize<FolderOwnerReadResult>(result.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        payload.Outcome.ShouldBe(FolderOwnerReadOutcome.Allowed);
        payload.Evidence.ShouldBeNull();
        evidence.Checks.ShouldBe(2);
    }

    /// <summary>Verifies missing or invalid workload assertions and app-channel tokens fail at middleware with HTTP 401/403 before handler execution.</summary>
    [Theory]
    [InlineData("absent", HttpStatusCode.Unauthorized)]
    [InlineData("channel-only", HttpStatusCode.Unauthorized)]
    [InlineData("assertion-only", HttpStatusCode.Unauthorized)]
    [InlineData("wrong-channel", HttpStatusCode.Unauthorized)]
    [InlineData("wrong-signature", HttpStatusCode.Unauthorized)]
    [InlineData("wrong-caller", HttpStatusCode.Unauthorized)]
    [InlineData("wrong-operation", HttpStatusCode.Forbidden)]
    public async Task InvalidOrMissingWorkloadAssertionOrChannelTokenIsRejectedBeforeHandlerExecution(
        string credential,
        HttpStatusCode expectedStatus)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using RSA rsa = RSA.Create(2048);
        using RSA wrongRsa = RSA.Create(2048);
        RsaSecurityKey key = new(rsa) { KeyId = "owner-read-route" };
        FolderFilePermissionEvidenceProvider evidence = new();
        WebApplication app = await BuildAppAsync(key, evidence, cancellationToken).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable appScope = app.ConfigureAwait(true);
        using HttpClient client = app.GetTestClient();

        QueryEnvelope query = CreateValidProjectsQuery();
        string operation = credential == "wrong-operation"
            ? EventStoreWorkloadOperations.DomainServiceProcess
            : EventStoreWorkloadOperations.DomainServiceQuery;
        string caller = credential == "wrong-caller" ? "unauthorized-workload" : "eventstore";
        RsaSecurityKey signingKey = credential == "wrong-signature"
            ? new RsaSecurityKey(wrongRsa) { KeyId = key.KeyId }
            : key;

        using HttpRequestMessage request = CreateSignedRequest(app, query, signingKey, operation: operation, caller: caller);
        if (credential is "absent" or "channel-only")
        {
            request.Headers.Remove(EventStoreWorkloadAuthenticationDefaults.AssertionHeaderName);
        }

        if (credential is "absent" or "assertion-only")
        {
            request.Headers.Remove(DaprAppChannelToken.HeaderName);
        }

        if (credential == "wrong-channel")
        {
            request.Headers.Remove(DaprAppChannelToken.HeaderName);
            request.Headers.Add(DaprAppChannelToken.HeaderName, "wrong-sidecar-token");
        }

        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(true);

        response.StatusCode.ShouldBe(expectedStatus);
        evidence.Checks.ShouldBe(0);
    }

    private static async Task<WebApplication> BuildAppAsync(
        RsaSecurityKey key,
        IFolderPermissionEvidenceProvider permissionEvidence,
        CancellationToken cancellationToken)
    {
        WebApplicationBuilder builder = FoldersProductionTestHost.CreateBuilder();
        OpenIdConnectConfiguration oidc = new() { Issuer = Issuer };
        oidc.SigningKeys.Add(new RsaSecurityKey(key.Rsa.ExportParameters(false)) { KeyId = key.KeyId });
        builder.Configuration[DaprAppChannelToken.ConfigurationKey] = ChannelToken;
        builder.Configuration["Authentication:JwtBearer:AllowedAlgorithms:0"] = SecurityAlgorithms.RsaSha256;
        builder.Services.PostConfigure<JwtBearerOptions>(
            EventStoreWorkloadAuthenticationDefaults.WorkloadScheme,
            options => options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(oidc));

        FixedUtcClock clock = new(FolderFileOwnerReadFixture.Now);
        WorkspaceContentProductionClock timeProvider = new() { Now = FolderFileOwnerReadFixture.Now };
        InMemoryFolderTenantAccessProjectionStore tenants = new();
        FolderTenantAccessProjection tenant = new()
        {
            TenantId = "tenant-a",
            Enabled = true,
            Watermark = 7,
            ProjectionWatermark = "tenant-a:7",
            LastEventTimestamp = clock.UtcNow,
        };
        tenant.Principals["actor"] = new("actor", "TenantOwner");
        await tenants.SaveAsync(tenant, cancellationToken).ConfigureAwait(true);

        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore>(tenants);
        builder.Services.RemoveAll<IFolderPermissionEvidenceProvider>();
        builder.Services.AddSingleton(permissionEvidence);
        builder.Services.RemoveAll<IUtcClock>();
        builder.Services.AddSingleton<IUtcClock>(clock);
        builder.Services.RemoveAll<TimeProvider>();
        builder.Services.AddSingleton<TimeProvider>(timeProvider);

        WebApplication app = builder.Build();
        app.UseFoldersServerPipeline();
        await app.StartAsync(cancellationToken).ConfigureAwait(true);
        return app;
    }

    private static QueryEnvelope CreateValidProjectsQuery() => new(
        "tenant-a",
        "folders",
        "folder-a",
        FolderOwnerReadQuery.QueryType,
        "{}"u8.ToArray(),
        "corr-owner-read-1",
        "actor")
    {
        EntityId = "folder-a",
        OriginalActorId = "actor",
        AuthenticatedWorkloadId = "projects",
        IsDelegated = true,
        CallerAuthority = new("delegated-owner-query", [], ["read_metadata"])
        {
            OriginatingContext = new("actor", "original-client", false, null, ["projects.read"], ["hexalith-eventstore"]),
        },
    };

    private static HttpRequestMessage CreateSignedRequest(
        WebApplication app,
        QueryEnvelope query,
        RsaSecurityKey key,
        string operation = EventStoreWorkloadOperations.DomainServiceQuery,
        string caller = "eventstore",
        bool includeQueryBindings = true,
        QueryEnvelope? bindingTarget = null)
    {
        HttpRequestMessage request = new(HttpMethod.Post, "/query")
        {
            Content = JsonContent.Create(query),
        };
        CommittedRouteCatalogSnapshot catalog = app.Services.GetRequiredService<FoldersCallbackRouteCatalog>().Snapshot;
        request.Headers.Add(RouteCatalogInvocationHandler.RootHeader, catalog.RootDigest);
        request.Headers.Add(RouteCatalogInvocationHandler.EpochHeader, catalog.Epoch.ToString(CultureInfo.InvariantCulture));
        request.Headers.Add(DaprAppChannelToken.HeaderName, ChannelToken);
        request.Headers.Add(
            EventStoreWorkloadAuthenticationDefaults.AssertionHeaderName,
            CreateAssertion(key, operation, caller, includeQueryBindings ? bindingTarget ?? query : null));
        return request;
    }

    private static string CreateAssertion(
        RsaSecurityKey key,
        string operation,
        string caller,
        QueryEnvelope? boundQuery)
    {
        DateTime issued = DateTime.UtcNow;
        Dictionary<string, object> claims = new(StringComparer.Ordinal)
        {
            [RouteCatalogSurfacePolicy.ClaimType] = "service",
            [EventStoreWorkloadAuthenticationDefaults.CallerClaimType] = caller,
            [EventStoreWorkloadAuthenticationDefaults.OperationClaimType] = operation,
        };
        if (boundQuery is not null)
        {
            foreach (KeyValuePair<string, string> pair in QueryCallerAuthorityBinding.Bind(boundQuery))
            {
                claims[pair.Key] = pair.Value;
            }
        }

        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = "folders",
            IssuedAt = issued,
            NotBefore = issued,
            Expires = issued.AddMinutes(2),
            Claims = claims,
            SigningCredentials = new(key, SecurityAlgorithms.RsaSha256),
        });
    }
}
