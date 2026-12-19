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

            // /ready and / require dapr-api-token on the public listener and are rejected on the app-channel port.
            foreach (string hostRoute in new[] { "/", "/ready" })
            {
                using HttpResponseMessage anonPublic = await publicClient.GetAsync(hostRoute, TestContext.Current.CancellationToken);
                anonPublic.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, hostRoute);

                using HttpResponseMessage validPublic = await SendWithTokenAsync(publicClient, HttpMethod.Get, hostRoute, ChannelTokenSentinel);
                validPublic.StatusCode.ShouldBe(hostRoute == "/ready" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK, hostRoute);

                using HttpResponseMessage deniedChannel = await SendWithTokenAsync(appChannelClient, HttpMethod.Get, hostRoute, ChannelTokenSentinel);
                deniedChannel.StatusCode.ShouldBe(HttpStatusCode.NotFound, hostRoute);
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

            // Maintenance route stays protected on both listeners.
            foreach (HttpClient targetClient in new[] { publicClient, appChannelClient })
            {
                using HttpRequestMessage unauthMaintenance = new(HttpMethod.Post, "/maintenance/folder-permissions/reset");
                using HttpResponseMessage deniedMaintenance = await targetClient.SendAsync(unauthMaintenance, TestContext.Current.CancellationToken);
                deniedMaintenance.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            }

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

    private static WebApplicationBuilder CreateProductionWorkersBuilder(int appChannelPort)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
        });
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
