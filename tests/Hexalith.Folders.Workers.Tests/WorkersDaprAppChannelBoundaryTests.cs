using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;

using Hexalith.EventStore.Client.Subscriptions;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Workers.SemanticIndexing;
using Hexalith.Tenants.Contracts.Events;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Workers.Tests;

/// <summary>
/// Verifies loopback Kestrel Dapr app-channel listener isolation, non-Development <c>APP_API_TOKEN</c>
/// enforcement, <c>/ready</c> channel authorization, and zero token leakage for <see cref="Hexalith.Folders.Workers"/>.
/// </summary>
public sealed class WorkersDaprAppChannelBoundaryTests
{
    private const string ChannelTokenSentinel = "WORKERS_APP_API_TOKEN_SECRET_SENTINEL_13_2";

    [Fact]
    public async Task ProductionWorkers_EnforcesLoopbackAppChannelIsolationAndTokenAuth()
    {
        int appChannelPort = AllocateFreeLoopbackPort();
        InMemoryFolderTenantAccessProjectionStore store = new();
        CapturingLoggerProvider loggerProvider = new();

        WebApplicationBuilder builder = CreateProductionWorkersBuilder(appChannelPort);
        builder.Logging.AddProvider(loggerProvider);
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore>(store);

        await using WebApplication app = builder.Build();
        app.UseFoldersWorkersPipeline();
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

            // Liveness probes stay anonymous on the public listener only.
            foreach (string probe in new[] { "/alive", "/health" })
            {
                using HttpResponseMessage liveResponse = await publicClient.GetAsync(probe, TestContext.Current.CancellationToken);
                liveResponse.StatusCode.ShouldBe(HttpStatusCode.OK, probe);

                using HttpResponseMessage channelDenied = await SendWithTokenAsync(appChannelClient, HttpMethod.Get, probe, ChannelTokenSentinel);
                channelDenied.StatusCode.ShouldBe(HttpStatusCode.NotFound, probe);
            }

            // /ready, /, and /maintenance/folder-permissions/reset are confined to loopback 8081 (D1 Option 1)
            // and rejected with 404 on public port 8080 even when carrying the valid channel token.
            foreach ((HttpMethod method, string hostRoute) in new[]
            {
                (HttpMethod.Get, "/"),
                (HttpMethod.Get, "/ready"),
                (HttpMethod.Post, "/maintenance/folder-permissions/reset"),
            })
            {
                using HttpResponseMessage anonPublic = await publicClient.SendAsync(new HttpRequestMessage(method, hostRoute), TestContext.Current.CancellationToken);
                anonPublic.StatusCode.ShouldBe(HttpStatusCode.NotFound, hostRoute);

                using HttpResponseMessage validPublic = await SendWithTokenAsync(publicClient, method, hostRoute, ChannelTokenSentinel);
                validPublic.StatusCode.ShouldBe(HttpStatusCode.NotFound, hostRoute);

                using HttpResponseMessage anonChannel = await appChannelClient.SendAsync(new HttpRequestMessage(method, hostRoute), TestContext.Current.CancellationToken);
                anonChannel.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, hostRoute);

                if (method == HttpMethod.Get)
                {
                    using HttpResponseMessage validChannel = await SendWithTokenAsync(appChannelClient, method, hostRoute, ChannelTokenSentinel);
                    validChannel.StatusCode.ShouldBe(hostRoute == "/ready" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK, hostRoute);
                }
            }

            // Non-GET probes are refused by UseEventStoreHttpHostSecurity (403) / HttpMethodMetadata (405)
            // and body-bearing GET probes are rejected with 400 before handler execution.
            using (HttpResponseMessage postAlive = await publicClient.PostAsync("/alive", content: null, TestContext.Current.CancellationToken))
            {
                postAlive.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            }

            using (HttpRequestMessage bodyAlive = new(HttpMethod.Get, "/alive") { Content = new StringContent("x") })
            {
                using HttpResponseMessage rejectedBodyAlive = await publicClient.SendAsync(bodyAlive, TestContext.Current.CancellationToken);
                rejectedBodyAlive.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            }

            using (HttpRequestMessage postReady = new(HttpMethod.Post, "/ready"))
            {
                postReady.Headers.Add(DaprAppChannelToken.HeaderName, ChannelTokenSentinel);
                using HttpResponseMessage rejectedPostReady = await appChannelClient.SendAsync(postReady, TestContext.Current.CancellationToken);
                rejectedPostReady.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            }

            // Retired legacy probe aliases return 404 on both listeners regardless of channel token.
            foreach (string retiredRoute in new[] { "/health/live", "/health/ready" })
            {
                using HttpResponseMessage anonPublic = await publicClient.GetAsync(retiredRoute, TestContext.Current.CancellationToken);
                anonPublic.StatusCode.ShouldBe(HttpStatusCode.NotFound, retiredRoute);

                using HttpResponseMessage validPublic = await SendWithTokenAsync(publicClient, HttpMethod.Get, retiredRoute, ChannelTokenSentinel);
                validPublic.StatusCode.ShouldBe(HttpStatusCode.NotFound, retiredRoute);

                using HttpResponseMessage deniedChannel = await SendWithTokenAsync(appChannelClient, HttpMethod.Get, retiredRoute, ChannelTokenSentinel);
                deniedChannel.StatusCode.ShouldBe(HttpStatusCode.NotFound, retiredRoute);
            }

            // Callbacks are rejected on the public listener even when carrying the valid channel token.
            var created = new TenantCreated("workers-isolation-tenant", "Isolation", null, DateTimeOffset.UtcNow);
            EventStoreDomainEventEnvelope envelope = new(
                "01J00000000000000000000009",
                "workers-isolation-tenant",
                "system",
                typeof(TenantCreated).FullName!,
                1,
                DateTimeOffset.UtcNow,
                "workers-correlation",
                "json",
                JsonSerializer.SerializeToUtf8Bytes(created));

            foreach (string callbackRoute in new[] { "/dapr/subscribe", FoldersWorkersModule.TenantEventsRoute, FoldersSemanticIndexingDefaults.DomainEventsRoute })
            {
                HttpMethod method = callbackRoute == "/dapr/subscribe" ? HttpMethod.Get : HttpMethod.Post;
                using HttpRequestMessage publicCallback = new(method, callbackRoute);
                publicCallback.Headers.Add(DaprAppChannelToken.HeaderName, ChannelTokenSentinel);
                if (method == HttpMethod.Post)
                {
                    publicCallback.Content = JsonContent.Create(envelope);
                }

                using HttpResponseMessage rejectedPublic = await publicClient.SendAsync(publicCallback, TestContext.Current.CancellationToken);
                rejectedPublic.StatusCode.ShouldBe(HttpStatusCode.NotFound, callbackRoute);
            }

            // Loopback app-channel rejects absent, wrong, prefix, duplicate, and mixed tokens.
            foreach (string kind in new[] { "absent", "wrong", "prefix", "duplicate", "mixed", "valid" })
            {
                using HttpRequestMessage channelCallback = new(HttpMethod.Post, FoldersWorkersModule.TenantEventsRoute)
                {
                    Content = JsonContent.Create(envelope),
                };
                switch (kind)
                {
                    case "wrong":
                        channelCallback.Headers.Add(DaprAppChannelToken.HeaderName, "wrong-token");
                        break;
                    case "prefix":
                        channelCallback.Headers.Add(DaprAppChannelToken.HeaderName, ChannelTokenSentinel[..^1]);
                        break;
                    case "duplicate":
                        channelCallback.Headers.Add(DaprAppChannelToken.HeaderName, ChannelTokenSentinel);
                        channelCallback.Headers.Add(DaprAppChannelToken.HeaderName, "other-token");
                        break;
                    case "mixed":
                        channelCallback.Headers.Add(DaprAppChannelToken.HeaderName, ChannelTokenSentinel);
                        channelCallback.Headers.Add(EventStoreWorkloadAuthenticationDefaults.AssertionHeaderName, "untrusted");
                        break;
                    case "valid":
                        channelCallback.Headers.Add(DaprAppChannelToken.HeaderName, ChannelTokenSentinel);
                        break;
                }

                using HttpResponseMessage response = await appChannelClient.SendAsync(channelCallback, TestContext.Current.CancellationToken);
                response.StatusCode.ShouldBe(kind == "valid" ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, kind);
                string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                body.ShouldNotContain(ChannelTokenSentinel, Case.Sensitive);
            }

            (await store.GetAsync("workers-isolation-tenant", TestContext.Current.CancellationToken)).ShouldNotBeNull();

            foreach (string logLine in loggerProvider.Messages)
            {
                logLine.ShouldNotContain(ChannelTokenSentinel, Case.Sensitive);
            }
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Theory]
    [InlineData(null, "8081", null, "http://127.0.0.1:0", null, "APP_API_TOKEN")]
    [InlineData("", "8081", null, "http://127.0.0.1:0", null, "APP_API_TOKEN")]
    [InlineData(ChannelTokenSentinel, null, null, "http://127.0.0.1:0", null, "Folders:Dapr:AppChannelPort")]
    [InlineData(ChannelTokenSentinel, "0", null, "http://127.0.0.1:0", null, "Folders:Dapr:AppChannelPort")]
    [InlineData(ChannelTokenSentinel, "70000", null, "http://127.0.0.1:0", null, "Folders:Dapr:AppChannelPort")]
    [InlineData(ChannelTokenSentinel, "5000", null, null, "false", "Folders:Dapr:AppChannelPort")]
    [InlineData(ChannelTokenSentinel, "8080", null, null, "true", "Folders:Dapr:AppChannelPort")]
    [InlineData(ChannelTokenSentinel, "18080", null, "http://127.0.0.1:18080", null, "Folders:Dapr:AppChannelPort")]
    [InlineData(ChannelTokenSentinel, "8081", "0.0.0.0", "http://127.0.0.1:0", null, "Folders:Dapr:AppChannelAddress")]
    [InlineData(ChannelTokenSentinel, "8081", "::", "http://127.0.0.1:0", null, "Folders:Dapr:AppChannelAddress")]
    [InlineData(ChannelTokenSentinel, "8081", "10.1.2.3", "http://127.0.0.1:0", null, "Folders:Dapr:AppChannelAddress")]
    public async Task ProductionWorkers_RefusesMissingTokenOrUnsafeAppChannelBindingAtStartup(
        string? appApiToken,
        string? appChannelPort,
        string? appChannelAddress,
        string? urls,
        string? runningInContainer,
        string expectedKeyInError)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.Configuration["Folders:Workers:PubSubName"] = "folders-workers-pubsub";
        builder.Configuration[DaprAppChannelToken.ConfigurationKey] = appApiToken;
        builder.Configuration["Folders:Dapr:AppChannelPort"] = appChannelPort;
        builder.Configuration["Folders:Dapr:AppChannelAddress"] = appChannelAddress;
        if (runningInContainer is not null)
        {
            builder.Configuration["DOTNET_RUNNING_IN_CONTAINER"] = runningInContainer;
        }

        if (urls is not null)
        {
            builder.WebHost.UseUrls(urls);
        }

        builder.AddFoldersWorkersHost();

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            WebApplication app = builder.Build();
            try
            {
                app.UseFoldersWorkersPipeline();
                await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await app.DisposeAsync().ConfigureAwait(false);
            }
        });
        ex.Message.ShouldContain(expectedKeyInError, Case.Sensitive);
    }

    [Theory]
    [InlineData("http_ports", "18081", "18081", "Folders:Dapr:AppChannelPort")]
    [InlineData("https_ports", "18443", "18443", "Folders:Dapr:AppChannelPort")]
    [InlineData("http_ports", "not-a-port", "18082", "http_ports")]
    [InlineData("http_ports", "0", "18082", "http_ports")]
    [InlineData("https_ports", "70000", "18082", "https_ports")]
    [InlineData("Kestrel:Endpoints:Http:Url", "http://127.0.0.1:18083", "18083", "Folders:Dapr:AppChannelPort")]
    [InlineData("Folders:Dapr:AppChannelAddress", "localhost", "18084", "Folders:Dapr:AppChannelAddress")]
    public async Task ProductionWorkers_RejectsPortCollisionsInvalidPortTokensAndNonIpLoopbackAddress(
        string extraKey,
        string extraValue,
        string appChannelPort,
        string expectedKeyInError)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.Configuration["Folders:Workers:PubSubName"] = "folders-workers-pubsub";
        builder.Configuration[DaprAppChannelToken.ConfigurationKey] = ChannelTokenSentinel;
        builder.Configuration["Folders:Dapr:AppChannelPort"] = appChannelPort;
        builder.Configuration[extraKey] = extraValue;
        builder.AddFoldersWorkersHost();

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            WebApplication app = builder.Build();
            try
            {
                app.UseFoldersWorkersPipeline();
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
    public async Task ProductionWorkers_DelimiterOnlyUrlsFallsBackToHttpPortsCollisionCheck()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.Configuration["Folders:Workers:PubSubName"] = "folders-workers-pubsub";
        builder.Configuration[DaprAppChannelToken.ConfigurationKey] = ChannelTokenSentinel;
        builder.Configuration[WebHostDefaults.ServerUrlsKey] = ";";
        builder.Configuration["http_ports"] = "18085";
        builder.Configuration["Folders:Dapr:AppChannelPort"] = "18085";
        builder.AddFoldersWorkersHost();

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            WebApplication app = builder.Build();
            try
            {
                app.UseFoldersWorkersPipeline();
                await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await app.DisposeAsync().ConfigureAwait(false);
            }
        });
        ex.Message.ShouldContain("Folders:Dapr:AppChannelPort", Case.Sensitive);
    }

    [Theory]
    [InlineData("DAPR_HTTP_PORT", "3500/extra")]
    [InlineData("DAPR_HTTP_PORT", "0")]
    [InlineData("DAPR_HTTP_PORT", "70000")]
    [InlineData("DAPR_HTTP_ENDPOINT", "http://localhost:3500/proxy")]
    [InlineData("DAPR_HTTP_ENDPOINT", "http://localhost:3500/?a=1")]
    [InlineData("DAPR_HTTP_ENDPOINT", "http://localhost:3500/#frag")]
    [InlineData("DAPR_API_TOKEN", "bad\r\nheader")]
    public void WorkersReadinessRegistration_RejectsMalformedDaprEndpointPortOrTokenAtStartup(
        string key,
        string value)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.Configuration["Folders:Workers:PubSubName"] = "folders-workers-pubsub";
        builder.Configuration[DaprAppChannelToken.ConfigurationKey] = ChannelTokenSentinel;
        builder.Configuration["Folders:Dapr:AppChannelPort"] = "18086";
        builder.Configuration[key] = value;

        Should.Throw<InvalidOperationException>(() => builder.AddFoldersWorkersHost());
    }

    [Fact]
    public async Task ProductionWorkers_ConfigReloadDoesNotBreakAliveOrDisableBoundary_AndSupportsBracketedIpv6Loopback()
    {
        // Empty Kestrel:Endpoints child without Url must not suppress default-port collision validation
        // or cause ConfigureKestrel to drop the public listener.
        IConfiguration emptyEndpointConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DaprAppChannelToken.ConfigurationKey] = ChannelTokenSentinel,
                ["Folders:Dapr:AppChannelPort"] = "5000",
                ["DOTNET_RUNNING_IN_CONTAINER"] = "false",
                ["Kestrel:Endpoints:EmptyPlaceholder:Protocols"] = "Http1",
            })
            .Build();
        Should.Throw<InvalidOperationException>(() =>
            Hexalith.Folders.HostSecurity.DaprAppChannelBindingSettings.ValidateAndResolve(
                emptyEndpointConfig,
                new Microsoft.Extensions.Hosting.Internal.HostingEnvironment { EnvironmentName = Environments.Production },
                requireAppApiToken: true));

        int appChannelPort = AllocateFreeLoopbackPort();
        WebApplicationBuilder builder = CreateProductionWorkersBuilder(appChannelPort);
        builder.Configuration["Folders:Dapr:AppChannelAddress"] = "[::1]";
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore>(new InMemoryFolderTenantAccessProjectionStore());

        await using WebApplication app = builder.Build();
        app.UseFoldersWorkersPipeline();
        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            app.Urls.Count.ShouldBe(2);
            Uri publicUri = app.Urls.Select(static u => new Uri(u, UriKind.Absolute)).Single(u => u.Port != appChannelPort);
            Uri channelUri = app.Urls.Select(static u => new Uri(u, UriKind.Absolute)).Single(u => u.Port == appChannelPort);
            IPAddress.Parse(channelUri.Host).ShouldBe(IPAddress.IPv6Loopback);

            // Mutate configuration after startup to an invalid value: startup-cached binding must remain active.
            builder.Configuration["Folders:Dapr:AppChannelPort"] = "invalid-after-start";

            using HttpClient publicClient = new() { BaseAddress = publicUri };
            using HttpClient channelClient = new() { BaseAddress = channelUri };
            (await publicClient.GetAsync("/alive", TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await SendWithTokenAsync(publicClient, HttpMethod.Get, "/ready", ChannelTokenSentinel)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
            (await SendWithTokenAsync(channelClient, HttpMethod.Get, "/", ChannelTokenSentinel)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task ProductionWorkers_PublicBodyBearingAliveFloodDoesNotStarveLoopbackCallbacks()
    {
        int appChannelPort = AllocateFreeLoopbackPort();
        WebApplicationBuilder builder = CreateProductionWorkersBuilder(appChannelPort);
        builder.Configuration["Folders:Ingress:PermitLimit"] = "1";
        builder.Configuration["Folders:Ingress:ConcurrencyLimit"] = "1";
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore>(new InMemoryFolderTenantAccessProjectionStore());

        await using WebApplication app = builder.Build();
        app.UseFoldersWorkersPipeline();
        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            Uri publicUri = app.Urls.Select(static u => new Uri(u, UriKind.Absolute)).Single(u => u.Port != appChannelPort);
            Uri channelUri = app.Urls.Select(static u => new Uri(u, UriKind.Absolute)).Single(u => u.Port == appChannelPort);
            using HttpClient publicClient = new() { BaseAddress = publicUri };
            using HttpClient channelClient = new() { BaseAddress = channelUri };

            // Exhaust the unauthenticated public bucket with body-bearing GET /alive requests.
            using (HttpRequestMessage first = new(HttpMethod.Get, "/alive") { Content = new StringContent("body") })
            {
                using HttpResponseMessage r1 = await publicClient.SendAsync(first, TestContext.Current.CancellationToken);
                r1.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            }

            using (HttpRequestMessage second = new(HttpMethod.Get, "/alive") { Content = new StringContent("body") })
            {
                using HttpResponseMessage r2 = await publicClient.SendAsync(second, TestContext.Current.CancellationToken);
                r2.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
            }

            // Authenticated SidecarChannel loopback callback must remain unaffected.
            using HttpResponseMessage subscribe = await SendWithTokenAsync(channelClient, HttpMethod.Get, "/dapr/subscribe", ChannelTokenSentinel);
            subscribe.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    private static WebApplicationBuilder CreateProductionWorkersBuilder(int appChannelPort)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration["Folders:Workers:PubSubName"] = "folders-workers-pubsub";
        builder.Configuration[DaprAppChannelToken.ConfigurationKey] = ChannelTokenSentinel;
        builder.Configuration["Folders:Dapr:AppChannelPort"] = appChannelPort.ToString(CultureInfo.InvariantCulture);
        builder.AddFoldersWorkersHost();
        return builder;
    }

    private static async Task<HttpResponseMessage> SendWithTokenAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string token)
    {
        using HttpRequestMessage request = new(method, path);
        request.Headers.Add(DaprAppChannelToken.HeaderName, token);
        return await client.SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private static int AllocateFreeLoopbackPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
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
