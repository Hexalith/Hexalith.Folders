using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.EventStore.ServiceDefaults.Routing;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Server.Authentication;
using Hexalith.Folders.Server.Authorization;
using Hexalith.Folders.Server.Provisioning;
using Hexalith.Folders.Testing;
using Hexalith.Folders.Testing.Authentication;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Server.Tests.Security;

/// <summary>
/// Verifies Kestrel loopback Dapr app-channel listener isolation, startup binding guards, inbound bearer transport
/// rejection, PD10 v2 human-principal gating, and 503 vs 404 authority-evidence separation on Server.
/// </summary>
public sealed class DaprAppChannelAndBearerBoundaryTests
{
    private const string ChannelTokenSentinel = "SERVER_APP_API_TOKEN_SECRET_SENTINEL_13_2";
    private const string BearerTokenSentinel = "SERVER_BEARER_SECRET_SENTINEL_13_2";
    private const string Issuer = "https://identity.example.test/realms/folders";
    private const string TenantId = "tenant-boundary-0001";
    private const string PrincipalId = "user-boundary-0001";
    private const string FolderId = "folder-boundary-0001";

    [Fact]
    public async Task ProductionServer_EnforcesLoopbackAppChannelIsolationAndInboundBearerGuard()
    {
        int appChannelPort = AllocateFreeLoopbackPort();
        using RSA rsa = RSA.Create(2048);
        RsaSecurityKey key = new(rsa) { KeyId = "server-boundary" };
        CapturingLoggerProvider loggerProvider = new();

        WebApplicationBuilder builder = CreateKestrelProductionServerBuilder(key, appChannelPort);
        builder.Logging.AddProvider(loggerProvider);

        await using WebApplication app = builder.Build();
        app.UseFoldersServerPipeline();
        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            Uri[] urls = app.Urls.Select(static url => new Uri(url, UriKind.Absolute)).ToArray();
            urls.Length.ShouldBe(2);
            Uri publicUri = urls.Single(uri => uri.Port != appChannelPort);
            Uri appChannelUri = urls.Single(uri => uri.Port == appChannelPort);
            IPAddress.IsLoopback(IPAddress.Parse(appChannelUri.Host)).ShouldBeTrue();

            using HttpClient publicClient = new() { BaseAddress = publicUri };
            using HttpClient appChannelClient = new() { BaseAddress = appChannelUri };
            string humanToken = CreateToken(key, isWorkload: false);
            string workloadAssertion = CreateToken(key, isWorkload: true, operation: EventStoreWorkloadOperations.DomainServiceProcess);

            // Anonymous liveness works on public listener only; /ready requires HumanPolicy on public listener.
            foreach (string probe in new[] { "/alive", "/health" })
            {
                using HttpResponseMessage ok = await publicClient.GetAsync(probe, TestContext.Current.CancellationToken);
                ok.StatusCode.ShouldBe(HttpStatusCode.OK, probe);

                using HttpResponseMessage deniedOnAppChannel = await appChannelClient.GetAsync(probe, TestContext.Current.CancellationToken);
                deniedOnAppChannel.StatusCode.ShouldBe(HttpStatusCode.NotFound, probe);
            }

            using (HttpResponseMessage anonReady = await publicClient.GetAsync("/ready", TestContext.Current.CancellationToken))
            {
                anonReady.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            }

            using (HttpRequestMessage authReady = new(HttpMethod.Get, "/ready"))
            {
                authReady.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                using HttpResponseMessage readyOk = await publicClient.SendAsync(authReady, TestContext.Current.CancellationToken);
                readyOk.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            }

            // Insecure non-HTTPS non-loopback Bearer request carrying a valid human JWT is rejected at the guard
            // BEFORE authentication with the v1 OpenAPI ProblemDetails envelope (correlationId + details.evidenceSource).
            using (HttpRequestMessage insecureBearer = new(HttpMethod.Get, "/"))
            {
                insecureBearer.Headers.Host = "api.example.invalid";
                insecureBearer.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                using HttpResponseMessage rejectedBearer = await publicClient.SendAsync(insecureBearer, TestContext.Current.CancellationToken);
                rejectedBearer.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
                rejectedBearer.Headers.CacheControl?.NoStore.ShouldBeTrue();
                rejectedBearer.Headers.WwwAuthenticate.ToString().ShouldContain("Bearer");
                string body = await rejectedBearer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                body.ShouldNotContain(humanToken, Case.Sensitive);
                using JsonDocument problem = JsonDocument.Parse(body);
                problem.RootElement.GetProperty("code").GetString().ShouldBe("authentication_denied");
                problem.RootElement.GetProperty("correlationId").GetString().ShouldNotBeNullOrWhiteSpace();
                problem.RootElement.GetProperty("details").GetProperty("evidenceSource").GetString().ShouldBe("http_boundary");
                problem.RootElement.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
            }

            // IPv4-mapped IPv6 non-127.0.0.1 host (::ffff:127.1.2.3) is rejected consistently with BearerTransportPolicy.
            using (HttpRequestMessage mappedNonLoopbackHost = new(HttpMethod.Get, "/"))
            {
                mappedNonLoopbackHost.Headers.Host = "[::ffff:127.1.2.3]";
                mappedNonLoopbackHost.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                using HttpResponseMessage rejectedMapped = await publicClient.SendAsync(mappedNonLoopbackHost, TestContext.Current.CancellationToken);
                rejectedMapped.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            }

            // Retired legacy probe aliases return 404 on the public listener (anonymous and authenticated).
            foreach (string retiredRoute in new[] { "/health/live", "/health/ready" })
            {
                using HttpResponseMessage anonRetired = await publicClient.GetAsync(retiredRoute, TestContext.Current.CancellationToken);
                anonRetired.StatusCode.ShouldBe(HttpStatusCode.NotFound, retiredRoute);

                using HttpRequestMessage authRetired = new(HttpMethod.Get, retiredRoute);
                authRetired.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                using HttpResponseMessage authRetiredResponse = await publicClient.SendAsync(authRetired, TestContext.Current.CancellationToken);
                authRetiredResponse.StatusCode.ShouldBe(HttpStatusCode.NotFound, retiredRoute);
            }

            // Human routes and retired probe aliases reject on the loopback app-channel port even with valid credentials.
            foreach (string humanRoute in new[] { "/", "/ready", "/health/live", "/health/ready", $"/api/v1/folders/{FolderId}/acl" })
            {
                using HttpRequestMessage onChannelWithBearer = new(HttpMethod.Get, humanRoute);
                onChannelWithBearer.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                using HttpResponseMessage deniedBearer = await appChannelClient.SendAsync(onChannelWithBearer, TestContext.Current.CancellationToken);
                deniedBearer.StatusCode.ShouldBe(HttpStatusCode.NotFound, humanRoute);

                using HttpRequestMessage onChannelWithToken = new(HttpMethod.Get, humanRoute);
                onChannelWithToken.Headers.Add(DaprAppChannelToken.HeaderName, ChannelTokenSentinel);
                using HttpResponseMessage deniedToken = await appChannelClient.SendAsync(onChannelWithToken, TestContext.Current.CancellationToken);
                deniedToken.StatusCode.ShouldBe(HttpStatusCode.NotFound, humanRoute);
            }

            // Callbacks and internal workload/catalog routes reject on the public listener before channel/handler execution
            // even with valid credentials, while reaching the protected workload boundary on the loopback app-channel port.
            foreach ((HttpMethod method, string route) in new[]
            {
                (HttpMethod.Get, "/dapr/subscribe"),
                (HttpMethod.Post, FoldersServerModule.ProcessRoute),
                (HttpMethod.Post, FoldersServerModule.ProjectRoute),
                (HttpMethod.Post, "/query"),
                (HttpMethod.Post, FoldersServerModule.TenantEventsRoute),
                (HttpMethod.Post, "/folders/events"),
                (HttpMethod.Post, FolderProvisioningContract.LookupPath),
                (HttpMethod.Get, "/" + RouteCatalogEndpointExtensions.ReadbackMethod),
                (HttpMethod.Post, "/internal/routing/catalog/ready"),
            })
            {
                using HttpRequestMessage publicCallback = new(method, route);
                publicCallback.Headers.Add(DaprAppChannelToken.HeaderName, ChannelTokenSentinel);
                publicCallback.Headers.Add(EventStoreWorkloadAuthenticationDefaults.AssertionHeaderName, workloadAssertion);
                if (method == HttpMethod.Post)
                {
                    publicCallback.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                }

                using HttpResponseMessage rejectedPublic = await publicClient.SendAsync(publicCallback, TestContext.Current.CancellationToken);
                rejectedPublic.StatusCode.ShouldBe(HttpStatusCode.NotFound, route);

                using HttpRequestMessage channelCallback = new(method, route);
                if (method == HttpMethod.Post)
                {
                    channelCallback.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                }

                using HttpResponseMessage reachedChannelAuth = await appChannelClient.SendAsync(channelCallback, TestContext.Current.CancellationToken);
                // /folders/events is mapped on Workers, not Server; on Server, unmapped routes pass the channel boundary
                // and fall through to UseEventStoreHttpHostSecurity's 404 while all mapped Server callbacks return 401.
                reachedChannelAuth.StatusCode.ShouldBe(
                    route == "/folders/events" ? HttpStatusCode.NotFound : HttpStatusCode.Unauthorized,
                    route);
            }

            // Loopback app-channel enforces dapr-api-token strictly across missing, wrong, prefix, duplicate, mixed, valid.
            foreach (string kind in new[] { "absent", "wrong", "prefix", "duplicate", "mixed", "valid" })
            {
                using HttpRequestMessage subscribe = new(HttpMethod.Get, "/dapr/subscribe");
                switch (kind)
                {
                    case "wrong":
                        subscribe.Headers.Add(DaprAppChannelToken.HeaderName, "wrong-channel");
                        break;
                    case "prefix":
                        subscribe.Headers.Add(DaprAppChannelToken.HeaderName, ChannelTokenSentinel[..^1]);
                        break;
                    case "duplicate":
                        subscribe.Headers.Add(DaprAppChannelToken.HeaderName, ChannelTokenSentinel);
                        subscribe.Headers.Add(DaprAppChannelToken.HeaderName, "other-channel");
                        break;
                    case "mixed":
                        subscribe.Headers.Add(DaprAppChannelToken.HeaderName, ChannelTokenSentinel);
                        subscribe.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                        break;
                    case "valid":
                        subscribe.Headers.Add(DaprAppChannelToken.HeaderName, ChannelTokenSentinel);
                        break;
                }

                using HttpResponseMessage response = await appChannelClient.SendAsync(subscribe, TestContext.Current.CancellationToken);
                response.StatusCode.ShouldBe(kind == "valid" ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, kind);
                string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                body.ShouldNotContain(ChannelTokenSentinel, Case.Sensitive);
            }

            foreach (string line in loggerProvider.Messages)
            {
                line.ShouldNotContain(ChannelTokenSentinel, Case.Sensitive);
                line.ShouldNotContain(BearerTokenSentinel, Case.Sensitive);
            }
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Theory]
    [InlineData(null, null, "http://127.0.0.1:0", null, "Folders:Dapr:AppChannelPort")]
    [InlineData("0", null, "http://127.0.0.1:0", null, "Folders:Dapr:AppChannelPort")]
    [InlineData("70000", null, "http://127.0.0.1:0", null, "Folders:Dapr:AppChannelPort")]
    [InlineData("5000", null, null, "false", "Folders:Dapr:AppChannelPort")]
    [InlineData("8080", null, null, "true", "Folders:Dapr:AppChannelPort")]
    [InlineData("8080", null, null, "TRUE", "Folders:Dapr:AppChannelPort")]
    [InlineData("18080", null, "http://127.0.0.1:18080", null, "Folders:Dapr:AppChannelPort")]
    [InlineData("8081", "0.0.0.0", "http://127.0.0.1:0", null, "Folders:Dapr:AppChannelAddress")]
    [InlineData("8081", "::", "http://127.0.0.1:0", null, "Folders:Dapr:AppChannelAddress")]
    [InlineData("8081", "10.0.0.5", "http://127.0.0.1:0", null, "Folders:Dapr:AppChannelAddress")]
    public async Task ProductionServer_RefusesUnsafeAppChannelBindingAtStartup(
        string? appChannelPort,
        string? appChannelAddress,
        string? urls,
        string? runningInContainer,
        string expectedKeyInError)
    {
        WebApplicationBuilder builder = FoldersProductionTestHost.CreateBuilder(new Dictionary<string, string?>
        {
            ["Folders:Dapr:AppChannelPort"] = appChannelPort,
            ["Folders:Dapr:AppChannelAddress"] = appChannelAddress,
            ["DOTNET_RUNNING_IN_CONTAINER"] = runningInContainer,
            [WebHostDefaults.ServerUrlsKey] = urls,
        });

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            WebApplication app = builder.Build();
            try
            {
                app.UseFoldersServerPipeline();
                await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await app.DisposeAsync().ConfigureAwait(false);
            }
        });
        ex.Message.ShouldContain(expectedKeyInError, Case.Sensitive);
    }

    [Fact]
    public async Task ProductionServer_RefusesMissingAppApiTokenAtStartup()
    {
        WebApplicationBuilder builder = FoldersProductionTestHost.CreateBuilder(new Dictionary<string, string?>
        {
            [DaprAppChannelToken.ConfigurationKey] = null,
            ["Folders:Dapr:AppChannelPort"] = "18090",
            [WebHostDefaults.ServerUrlsKey] = "http://127.0.0.1:0",
        });

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            WebApplication app = builder.Build();
            try
            {
                app.UseFoldersServerPipeline();
                await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await app.DisposeAsync().ConfigureAwait(false);
            }
        });
        ex.Message.ShouldContain(DaprAppChannelToken.ConfigurationKey, Case.Sensitive);
    }

    [Theory]
    [InlineData(true, "api.example.invalid", "10.0.0.5", "10.0.0.1", true)]
    [InlineData(false, "api.example.invalid", "127.0.0.1", "127.0.0.1", false)]
    [InlineData(false, "127.0.0.1", "127.0.0.1", null, false)]
    [InlineData(false, "127.0.0.1", null, "127.0.0.1", false)]
    [InlineData(false, "127.0.0.1", "10.0.0.5", "127.0.0.1", false)]
    [InlineData(false, "127.0.0.1", "127.0.0.1", "10.0.0.5", false)]
    [InlineData(false, "[::ffff:127.1.2.3]", "127.0.0.1", "127.0.0.1", false)]
    [InlineData(false, "[::ffff:127.0.0.1]", "127.0.0.1", "127.0.0.1", true)]
    public async Task BearerTransportGuard_EnforcesHttpsLoopbackHostAndNonNullEndpointsOutsideTestServer(
        bool isHttps,
        string host,
        string? remoteIp,
        string? localIp,
        bool expectedAllowed)
    {
        bool reachedNext = false;
        ApplicationBuilder appBuilder = new(new ServiceCollection().BuildServiceProvider());
        Hexalith.Folders.HostSecurity.BearerTransportGuardExtensions.UseBearerTransportGuard(appBuilder);
        appBuilder.Run(context =>
        {
            reachedNext = true;
            context.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        });

        RequestDelegate pipeline = appBuilder.Build();
        DefaultHttpContext context = new()
        {
            RequestServices = new ServiceCollection().BuildServiceProvider(),
        };
        context.Request.Scheme = isHttps ? "https" : "http";
        context.Request.Host = new HostString(host);
        context.Request.Headers.Authorization = $"Bearer {BearerTokenSentinel}";
        context.Connection.RemoteIpAddress = remoteIp is null ? null : IPAddress.Parse(remoteIp);
        context.Connection.LocalIpAddress = localIp is null ? null : IPAddress.Parse(localIp);
        using MemoryStream bodyStream = new();
        context.Response.Body = bodyStream;

        await pipeline(context);

        reachedNext.ShouldBe(expectedAllowed);
        context.Response.StatusCode.ShouldBe(expectedAllowed ? StatusCodes.Status200OK : StatusCodes.Status401Unauthorized);
        if (!expectedAllowed)
        {
            bodyStream.Position = 0;
            using JsonDocument problem = await JsonDocument.ParseAsync(bodyStream, cancellationToken: TestContext.Current.CancellationToken);
            problem.RootElement.GetProperty("correlationId").GetString().ShouldNotBeNullOrWhiteSpace();
            problem.RootElement.GetProperty("details").GetProperty("evidenceSource").GetString().ShouldBe("http_boundary");
        }
    }

    [Fact]
    public async Task DevelopmentServer_PermitsSinglePortFallbackWhenAppChannelPortUnset()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development,
        });
        builder.Configuration[DaprAppChannelToken.ConfigurationKey] = ChannelTokenSentinel;
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddFoldersServerTestDefaults();
        builder.AddFoldersServerHost();

        await using WebApplication app = builder.Build();
        app.UseFoldersServerPipeline();
        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            app.Urls.Count.ShouldBe(1);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task V2Seam_EnforcesHumanPrincipalAndSeparates503From404WithSingleAudit()
    {
        using RSA rsa = RSA.Create(2048);
        RsaSecurityKey key = new(rsa) { KeyId = "v2-seam-boundary" };
        RecordingPermissionProvider permissions = new();
        RecordingValidator validator = new();
        RecordingDaprPolicy daprPolicy = new();
        RecordingAuditSink auditSink = new();
        InMemoryFolderTenantAccessProjectionStore tenants = new();

        DateTimeOffset now = DateTimeOffset.UtcNow;
        await tenants.SaveAsync(new FolderTenantAccessProjection
        {
            TenantId = TenantId,
            Enabled = true,
            Watermark = 1,
            ProjectionWatermark = "tenant:1",
            LastEventTimestamp = now,
            Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
            {
                [PrincipalId] = new(PrincipalId, "Member"),
            },
        }, TestContext.Current.CancellationToken);

        WebApplicationBuilder builder = FoldersProductionTestHost.CreateBuilder(new Dictionary<string, string?>
        {
            [FoldersApiRouting.ModeConfigurationKey] = nameof(FoldersApiRoutingMode.Coexistence),
        });
        ConfigureSigning(builder, key, JwtBearerDefaults.AuthenticationScheme);
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore>(tenants);
        builder.Services.RemoveAll<IFolderPermissionEvidenceProvider>();
        builder.Services.AddSingleton<IFolderPermissionEvidenceProvider>(permissions);
        builder.Services.RemoveAll<IEventStoreAuthorizationValidator>();
        builder.Services.AddSingleton<IEventStoreAuthorizationValidator>(validator);
        builder.Services.RemoveAll<IDaprPolicyEvidenceProvider>();
        builder.Services.AddSingleton<IDaprPolicyEvidenceProvider>(daprPolicy);
        builder.Services.RemoveAll<IPd10AuthorizationAuditSink>();
        builder.Services.AddSingleton<IPd10AuthorizationAuditSink>(auditSink);

        await using WebApplication app = builder.Build();
        app.UseFoldersServerPipeline();
        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            using HttpClient client = app.GetTestClient();
            string route = $"/api/v2/folders/{FolderId}/acl";
            string humanToken = CreateToken(key, isWorkload: false);
            string workloadToken = CreateToken(key, isWorkload: true, operation: EventStoreWorkloadOperations.DomainServiceQuery);

            // 0. Insecure non-HTTPS non-loopback Bearer on /api/v2/* emits canonical 401 envelope + single deny audit
            // and preserves security headers without leaking bearer material.
            auditSink.Records.Clear();
            permissions.Calls = 0;
            using (HttpRequestMessage insecureV2Request = new(HttpMethod.Get, route))
            {
                insecureV2Request.Headers.Host = "api.example.invalid";
                insecureV2Request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", BearerTokenSentinel);
                using HttpResponseMessage insecureV2 = await client.SendAsync(insecureV2Request, TestContext.Current.CancellationToken);
                insecureV2.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
                insecureV2.Headers.CacheControl?.NoStore.ShouldBeTrue();
                insecureV2.Headers.WwwAuthenticate.ToString().ShouldContain("Bearer");
                string rawBody = await insecureV2.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                rawBody.ShouldNotContain(BearerTokenSentinel, Case.Sensitive);
                using JsonDocument problem = JsonDocument.Parse(rawBody);
                problem.RootElement.GetProperty("category").GetString().ShouldBe("authentication_failure");
                problem.RootElement.GetProperty("code").GetString().ShouldBe("authentication_required");
                problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeFalse();
                problem.RootElement.GetProperty("clientAction").GetString().ShouldBe("check_credentials");
                problem.RootElement.GetProperty("correlationId").GetString().ShouldNotBeNullOrWhiteSpace();
                problem.RootElement.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("redacted");
                permissions.Calls.ShouldBe(0);
                auditSink.Records.Count.ShouldBe(1);
                auditSink.Records[0].Operation.ShouldBe("ListFolderAclEntries");
                auditSink.Records[0].OperationFamily.ShouldBe("folder-administration");
                auditSink.Records[0].Result.ShouldBe("deny");
            }

            // 0b. Mixed-case /API/V2/... insecure Bearer also emits canonical PD10 401 envelope + single deny audit.
            auditSink.Records.Clear();
            using (HttpRequestMessage upperCaseInsecureV2 = new(HttpMethod.Get, $"/API/V2/folders/{FolderId}/acl"))
            {
                upperCaseInsecureV2.Headers.Host = "api.example.invalid";
                upperCaseInsecureV2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                using HttpResponseMessage response = await client.SendAsync(upperCaseInsecureV2, TestContext.Current.CancellationToken);
                response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
                using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
                problem.RootElement.GetProperty("code").GetString().ShouldBe("authentication_required");
                problem.RootElement.GetProperty("correlationId").GetString().ShouldNotBeNullOrWhiteSpace();
                auditSink.Records.Count.ShouldBe(1);
                auditSink.Records[0].Result.ShouldBe("deny");
            }

            // 1. Anonymous, non-human workload, and mixed credentials -> 401 before ACL lookup, single deny audit.
            foreach (string kind in new[] { "anonymous", "workload", "mixed_assertion", "mixed_channel", "duplicate_bearer" })
            {
                auditSink.Records.Clear();
                permissions.Calls = 0;

                using HttpRequestMessage request = new(HttpMethod.Get, route);
                switch (kind)
                {
                    case "workload":
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workloadToken);
                        break;
                    case "mixed_assertion":
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                        request.Headers.Add(EventStoreWorkloadAuthenticationDefaults.AssertionHeaderName, workloadToken);
                        break;
                    case "mixed_channel":
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                        request.Headers.Add(DaprAppChannelToken.HeaderName, "test-sidecar-token");
                        break;
                    case "duplicate_bearer":
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {humanToken}");
                        break;
                }

                using HttpResponseMessage denied = await client.SendAsync(request, TestContext.Current.CancellationToken);
                denied.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, kind);
                permissions.Calls.ShouldBe(0, kind);
                auditSink.Records.Count.ShouldBe(1, kind);
                auditSink.Records[0].Result.ShouldBe("deny", kind);
            }

            // 2. Stale, unavailable, and malformed authority evidence -> 503 authority-unavailable.
            foreach (FolderPermissionEvidenceStatus status in new[]
            {
                FolderPermissionEvidenceStatus.Stale,
                FolderPermissionEvidenceStatus.Unavailable,
                FolderPermissionEvidenceStatus.Malformed,
            })
            {
                permissions.Next = FolderPermissionEvidenceResult.FromStatus(status, "acl:1");
                using HttpRequestMessage request = new(HttpMethod.Get, route);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                using HttpResponseMessage unavailable = await client.SendAsync(request, TestContext.Current.CancellationToken);
                unavailable.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, status.ToString());
                using JsonDocument problem = JsonDocument.Parse(await unavailable.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
                problem.RootElement.GetProperty("category").GetString().ShouldBe("read_model_unavailable");
                problem.RootElement.GetProperty("code").GetString().ShouldBe("projection_unavailable");
                problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeTrue();
                problem.RootElement.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("redacted");
            }

            // Malformed validator and malformed Dapr evidence also fail closed with 503 on v2.
            permissions.Next = FolderPermissionEvidenceResult.Allowed("acl:1");
            validator.Next = EventStoreAuthorizationValidationResult.Malformed();
            using (HttpRequestMessage request = new(HttpMethod.Get, route))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                using HttpResponseMessage validatorUnavailable = await client.SendAsync(request, TestContext.Current.CancellationToken);
                validatorUnavailable.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            }

            validator.Next = EventStoreAuthorizationValidationResult.Allowed("validator:1");
            daprPolicy.Next = DaprPolicyEvidenceResult.Malformed();
            using (HttpRequestMessage request = new(HttpMethod.Get, route))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                using HttpResponseMessage daprUnavailable = await client.SendAsync(request, TestContext.Current.CancellationToken);
                daprUnavailable.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            }

            daprPolicy.Next = DaprPolicyEvidenceResult.Allowed("folders", "service_invocation_v1");

            // Malformed/conflicting tenant projection evidence returns 503 without touching ACL.
            await tenants.SaveAsync(new FolderTenantAccessProjection
            {
                TenantId = TenantId,
                Enabled = true,
                ReplayConflict = true,
                Watermark = 2,
                Version = 1,
                ProjectionWatermark = "tenant:2",
                LastEventTimestamp = now,
                Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
                {
                    [PrincipalId] = new(PrincipalId, "Member"),
                },
            }, TestContext.Current.CancellationToken);
            using (HttpRequestMessage request = new(HttpMethod.Get, route))
            {
                permissions.Calls = 0;
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                using HttpResponseMessage tenantConflict = await client.SendAsync(request, TestContext.Current.CancellationToken);
                tenantConflict.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
                permissions.Calls.ShouldBe(0);
            }

            // Restore healthy tenant; fresh ACL denial and NotFoundSafe return 404 safe-denial with single audit entry.
            await tenants.SaveAsync(new FolderTenantAccessProjection
            {
                TenantId = TenantId,
                Enabled = true,
                Watermark = 3,
                Version = 2,
                ProjectionWatermark = "tenant:3",
                LastEventTimestamp = now,
                Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
                {
                    [PrincipalId] = new(PrincipalId, "Member"),
                },
            }, TestContext.Current.CancellationToken);

            // Restore clean claim token and test missing permission vs conflicting claim accessor identity.
            string limitedScopeToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Issuer,
                Audience = "folders",
                Expires = DateTime.UtcNow.AddMinutes(5),
                Claims = new Dictionary<string, object>
                {
                    ["sub"] = PrincipalId,
                    [TenantContextOptions.EventStoreTenantClaimType] = TenantId,
                    ["eventstore:permission"] = "write_something_else",
                    [RouteCatalogSurfacePolicy.ClaimType] = "ui",
                },
                SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
            });
            using (HttpRequestMessage limitedRequest = new(HttpMethod.Get, route))
            {
                limitedRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", limitedScopeToken);
                using HttpResponseMessage safeDenied = await client.SendAsync(limitedRequest, TestContext.Current.CancellationToken);
                safeDenied.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            }

            foreach (FolderPermissionEvidenceStatus status in new[] { FolderPermissionEvidenceStatus.Denied, FolderPermissionEvidenceStatus.NotFoundSafe })
            {
                auditSink.Records.Clear();
                permissions.Next = FolderPermissionEvidenceResult.FromStatus(status, "acl:1");
                using HttpRequestMessage request = new(HttpMethod.Get, route);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                using HttpResponseMessage safeDenial = await client.SendAsync(request, TestContext.Current.CancellationToken);
                safeDenial.StatusCode.ShouldBe(HttpStatusCode.NotFound, status.ToString());
                using JsonDocument problem = JsonDocument.Parse(await safeDenial.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
                problem.RootElement.GetProperty("category").GetString().ShouldBe("tenant_access_denied");
                problem.RootElement.GetProperty("code").GetString().ShouldBe("resource_unavailable");
                problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeFalse();
                auditSink.Records.Count.ShouldBe(1);
                auditSink.Records[0].Result.ShouldBe("deny");
            }
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task V2Seam_ConflictingClaimTransformIdentityReturns503AuthorityUnavailable()
    {
        using RSA rsa = RSA.Create(2048);
        RsaSecurityKey key = new(rsa) { KeyId = "v2-conflict-claim" };

        WebApplicationBuilder builder = FoldersProductionTestHost.CreateBuilder(new Dictionary<string, string?>
        {
            [FoldersApiRouting.ModeConfigurationKey] = nameof(FoldersApiRoutingMode.Coexistence),
        });
        ConfigureSigning(builder, key, JwtBearerDefaults.AuthenticationScheme);
        builder.Services.RemoveAll<IEventStoreClaimTransformEvidenceAccessor>();
        builder.Services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(
            new FixedClaimTransformEvidenceAccessor(EventStoreClaimTransformEvidence.Allowed("other_tenant_0001", PrincipalId, ["read_metadata"])));

        await using WebApplication app = builder.Build();
        app.UseFoldersServerPipeline();
        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            using HttpRequestMessage request = new(HttpMethod.Get, $"/api/v2/folders/{FolderId}/acl");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken(key, isWorkload: false));
            using HttpResponseMessage response = await app.GetTestClient().SendAsync(request, TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            problem.RootElement.GetProperty("category").GetString().ShouldBe("read_model_unavailable");
            problem.RootElement.GetProperty("code").GetString().ShouldBe("projection_unavailable");
            problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeTrue();
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task V2Seam_WorkloadAndMixedCredentialsBypassPreSeamIngressAndStillEmitCanonical401AndAudit()
    {
        using RSA rsa = RSA.Create(2048);
        RsaSecurityKey key = new(rsa) { KeyId = "v2-ingress-order" };
        RecordingAuditSink auditSink = new();

        WebApplicationBuilder builder = FoldersProductionTestHost.CreateBuilder(new Dictionary<string, string?>
        {
            [FoldersApiRouting.ModeConfigurationKey] = nameof(FoldersApiRoutingMode.Coexistence),
            ["Folders:Ingress:PermitLimit"] = "1",
        });
        ConfigureSigning(builder, key, JwtBearerDefaults.AuthenticationScheme);
        builder.Services.RemoveAll<IPd10AuthorizationAuditSink>();
        builder.Services.AddSingleton<IPd10AuthorizationAuditSink>(auditSink);

        await using WebApplication app = builder.Build();
        app.UseFoldersServerPipeline();
        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            using HttpClient client = app.GetTestClient();
            string route = $"/api/v2/folders/{FolderId}/acl";
            string humanToken = CreateToken(key, isWorkload: false);
            string workloadToken = CreateToken(key, isWorkload: true, operation: EventStoreWorkloadOperations.DomainServiceQuery);

            // Repeat more times than PermitLimit (1): non-human/mixed credentials must never be throttled with 429
            // by pre-seam UseFoldersIngress before Pd10V2CandidateCompatibilitySeam denies them with canonical 401 + audit.
            for (int attempt = 0; attempt < 3; attempt++)
            {
                auditSink.Records.Clear();
                using HttpRequestMessage workloadReq = new(HttpMethod.Get, route);
                workloadReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workloadToken);
                using HttpResponseMessage workloadResp = await client.SendAsync(workloadReq, TestContext.Current.CancellationToken);
                workloadResp.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
                auditSink.Records.Count.ShouldBe(1);

                auditSink.Records.Clear();
                using HttpRequestMessage mixedReq = new(HttpMethod.Get, route);
                mixedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", humanToken);
                mixedReq.Headers.Add(DaprAppChannelToken.HeaderName, "conflicting-channel-token");
                using HttpResponseMessage mixedResp = await client.SendAsync(mixedReq, TestContext.Current.CancellationToken);
                mixedResp.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
                auditSink.Records.Count.ShouldBe(1);
            }
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    private static WebApplicationBuilder CreateKestrelProductionServerBuilder(RsaSecurityKey key, int appChannelPort)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:JwtBearer:Authority"] = Issuer,
            ["Authentication:JwtBearer:Issuer"] = Issuer,
            ["Authentication:JwtBearer:Audience"] = "folders",
            ["Authentication:JwtBearer:AllowedAlgorithms:0"] = "RS256",
            [DaprAppChannelToken.ConfigurationKey] = ChannelTokenSentinel,
            ["Folders:Dapr:AppChannelPort"] = appChannelPort.ToString(CultureInfo.InvariantCulture),
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddFoldersServerHost();
        ConfigureSigning(builder, key, JwtBearerDefaults.AuthenticationScheme);
        builder.Services.Configure<RouteCatalogHostOptions>(options => options.Identity = new(
            "folders",
            "folders",
            Convert.ToHexStringLower(SHA256.HashData("folders-source-fixture-inventory"u8)),
            Convert.ToHexStringLower(SHA256.HashData("isolated-test-server"u8)),
            Convert.ToHexStringLower(SHA256.HashData("rsa-workload-callback-fixture"u8))));
        builder.Services.AddSingleton<FoldersCallbackRouteCatalog>(services => new(
            services,
            () => services.GetRequiredService<EventStoreDomainServiceEndpointSource>().Endpoints!.DataSources
                .SelectMany(static source => source.Endpoints),
            tenant: TenantId));
        builder.Services.AddSingleton<IRouteCatalogAuthority>(services => services.GetRequiredService<FoldersCallbackRouteCatalog>());
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore, InMemoryFolderTenantAccessProjectionStore>();
        return builder;
    }

    private static void ConfigureSigning(WebApplicationBuilder builder, RsaSecurityKey key, string scheme)
    {
        OpenIdConnectConfiguration oidc = new() { Issuer = Issuer };
        oidc.SigningKeys.Add(new RsaSecurityKey(key.Rsa!.ExportParameters(false)) { KeyId = key.KeyId });
        builder.Services.PostConfigure<JwtBearerOptions>(scheme,
            options => options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(oidc));
    }

    private static string CreateToken(RsaSecurityKey key, bool isWorkload, string? operation = null)
    {
        Dictionary<string, object> claims = new()
        {
            ["sub"] = PrincipalId,
            [TenantContextOptions.EventStoreTenantClaimType] = TenantId,
            ["eventstore:permission"] = new[] { "read_metadata", "manage_folder_access" },
            [RouteCatalogSurfacePolicy.ClaimType] = "ui",
        };
        if (isWorkload)
        {
            claims[EventStoreWorkloadAuthenticationDefaults.WorkloadClaimType] = "eventstore";
            if (!string.IsNullOrWhiteSpace(operation))
            {
                claims[EventStoreWorkloadAuthenticationDefaults.OperationClaimType] = operation;
            }
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = "folders",
            Expires = DateTime.UtcNow.AddMinutes(5),
            Claims = claims,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
        });
    }

    private static int AllocateFreeLoopbackPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class FixedClaimTransformEvidenceAccessor(EventStoreClaimTransformEvidence evidence)
        : IEventStoreClaimTransformEvidenceAccessor
    {
        public EventStoreClaimTransformEvidence GetEvidence(string actionToken) => evidence;
    }

    private sealed class RecordingPermissionProvider : IFolderPermissionEvidenceProvider
    {
        public int Calls { get; set; }

        public FolderPermissionEvidenceResult Next { get; set; } = FolderPermissionEvidenceResult.Allowed("acl:1");

        public Task<FolderPermissionEvidenceResult> GetEvidenceAsync(
            FolderPermissionEvidenceRequest request,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Next);
        }
    }

    private sealed class RecordingValidator : IEventStoreAuthorizationValidator
    {
        public EventStoreAuthorizationValidationResult Next { get; set; } = EventStoreAuthorizationValidationResult.Allowed("validator:1");

        public Task<EventStoreAuthorizationValidationResult> ValidateAsync(
            EventStoreAuthorizationValidationRequest request,
            CancellationToken cancellationToken = default) => Task.FromResult(Next);
    }

    private sealed class RecordingDaprPolicy : IDaprPolicyEvidenceProvider
    {
        public DaprPolicyEvidenceResult Next { get; set; } = DaprPolicyEvidenceResult.Allowed("folders", "service_invocation_v1");

        public Task<DaprPolicyEvidenceResult> GetEvidenceAsync(
            DaprPolicyEvidenceRequest request,
            CancellationToken cancellationToken = default) => Task.FromResult(Next);
    }

    private sealed class RecordingAuditSink : IPd10AuthorizationAuditSink
    {
        public List<Pd10AuthorizationAuditRecord> Records { get; } = [];

        public ValueTask WriteAsync(Pd10AuthorizationAuditRecord record, CancellationToken cancellationToken = default)
        {
            Records.Add(record);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Messages);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(ConcurrentQueue<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                messages.Enqueue(formatter(state, exception));
            }
        }
    }
}
