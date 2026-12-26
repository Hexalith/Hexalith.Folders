using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hexalith.EventStore.Client.Subscriptions;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Readiness;
using Hexalith.Tenants.Contracts.Events;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Workers.Tests;

/// <summary>Qualifies the actual Workers HTTP boundary with receiver-token authentication.</summary>
public sealed class WorkersHostSecurityEnrollmentTests
{
    /// <summary>Qualifies both inventories, exact probes and a persisted tenant event using actual receiver-channel authentication.</summary>
    [Fact]
    public async Task ProductionPipelineHasEmptyInventoriesExactProbesAndAuthenticatedChannelCallbacks()
    {
        using JsonDocument manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(
            Path.Combine(AppContext.BaseDirectory, "hexalith.module-manifest.v2.json"),
            TestContext.Current.CancellationToken));
        JsonElement readiness = manifest.RootElement.GetProperty("modules").EnumerateArray()
            .Single(module => module.GetProperty("identity").GetProperty("moduleId").GetString() == "folders")
            .GetProperty("lifecycle").GetProperty("readiness").EnumerateArray()
            .Single(probe => probe.GetProperty("server").GetString() == "workers");
        readiness.GetProperty("kind").GetString().ShouldBe("http");
        string readyPath = readiness.GetProperty("endpoint").GetString().ShouldNotBeNull();
        readyPath.ShouldBe("/ready");

        var store = new InMemoryFolderTenantAccessProjectionStore();
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration[DaprAppChannelToken.ConfigurationKey] = "workers-enrollment-channel";
        builder.AddFoldersWorkersHost();
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore>(store);
        await using WebApplication app = builder.Build();
        app.UseFoldersWorkersPipeline();
        await app.StartAsync(TestContext.Current.CancellationToken);
        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).ToArray();
        (await EventStoreHttpEndpointInventory.ValidateAsync(endpoints, app.Services)).ShouldBeEmpty();
        EventStoreDomainServiceEndpointInventory.Validate(endpoints, null).ShouldBeEmpty();
        using HttpClient client = new() { BaseAddress = new Uri(app.Urls.Single()) };
        foreach (string probe in new[] { "/health", "/alive" })
        {
            using HttpResponseMessage response = await client.GetAsync(probe, TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        foreach (string route in new[] { "/", readyPath, "/dapr/subscribe" })
        {
            using HttpResponseMessage denied = await client.GetAsync(route, TestContext.Current.CancellationToken);
            denied.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, route);
            using var valid = new HttpRequestMessage(HttpMethod.Get, route);
            valid.Headers.Add(DaprAppChannelToken.HeaderName, "workers-enrollment-channel");
            using HttpResponseMessage admitted = await client.SendAsync(valid, TestContext.Current.CancellationToken);
            admitted.StatusCode.ShouldBe(route == readyPath ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK, route);
        }
        foreach (string retiredRoute in new[] { "/health/live", "/health/ready" })
        {
            using HttpResponseMessage anonRetired = await client.GetAsync(retiredRoute, TestContext.Current.CancellationToken);
            anonRetired.StatusCode.ShouldBe(HttpStatusCode.NotFound, retiredRoute);
            using var validRetired = new HttpRequestMessage(HttpMethod.Get, retiredRoute);
            validRetired.Headers.Add(DaprAppChannelToken.HeaderName, "workers-enrollment-channel");
            using HttpResponseMessage admittedRetired = await client.SendAsync(validRetired, TestContext.Current.CancellationToken);
            admittedRetired.StatusCode.ShouldBe(HttpStatusCode.NotFound, retiredRoute);
        }
        var created = new TenantCreated("enrollment-tenant", "Enrollment", null, DateTimeOffset.UtcNow);
        var envelope = new EventStoreDomainEventEnvelope("01J00000000000000000000001", "enrollment-tenant", "system",
            typeof(TenantCreated).FullName!, 1, DateTimeOffset.UtcNow, "enrollment-correlation", "json", JsonSerializer.SerializeToUtf8Bytes(created));
        foreach (string kind in new[] { "absent", "wrong", "mixed", "valid" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, FoldersWorkersModule.TenantEventsRoute) { Content = JsonContent.Create(envelope) };
            if (kind != "absent") request.Headers.Add(DaprAppChannelToken.HeaderName, kind == "wrong" ? "wrong" : "workers-enrollment-channel");
            if (kind == "mixed") request.Headers.Add(EventStoreWorkloadAuthenticationDefaults.AssertionHeaderName, "untrusted");
            using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(kind == "valid" ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, kind);
            if (kind != "valid") (await store.GetAsync("enrollment-tenant", TestContext.Current.CancellationToken)).ShouldBeNull();
        }
        (await store.GetAsync("enrollment-tenant", TestContext.Current.CancellationToken)).ShouldNotBeNull();
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Verifies <c>Dapr:DeclarativeSubscriptions=true</c> omits <c>/dapr/subscribe</c> while preserving both dead-lettered subscription routes.</summary>
    [Fact]
    public async Task ProductionPipelineSkipsSubscribeHandlerWhenDeclarativeSubscriptionsEnabled()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development,
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration[DaprAppChannelToken.ConfigurationKey] = "workers-enrollment-channel";
        builder.Configuration["Dapr:DeclarativeSubscriptions"] = "true";
        builder.AddFoldersWorkersHost();
        await using WebApplication app = builder.Build();
        app.UseFoldersWorkersPipeline();
        await app.StartAsync(TestContext.Current.CancellationToken);

        RouteEndpoint[] endpoints = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(static source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToArray();

        endpoints.Any(static endpoint =>
            string.Equals(endpoint.RoutePattern.RawText, "dapr/subscribe", StringComparison.OrdinalIgnoreCase))
            .ShouldBeFalse();

        RouteEndpoint tenantEndpoint = endpoints.Single(static endpoint =>
            string.Equals(endpoint.RoutePattern.RawText, FoldersWorkersModule.TenantEventsRoute, StringComparison.Ordinal));
        Dapr.IDeadLetterTopicMetadata? tenantDeadLetter = tenantEndpoint.Metadata.GetMetadata<Dapr.IDeadLetterTopicMetadata>();
        tenantDeadLetter.ShouldNotBeNull();
        tenantDeadLetter.DeadLetterTopic.ShouldBe("deadletter.tenants.events");

        RouteEndpoint folderEndpoint = endpoints.Single(static endpoint =>
            string.Equals(endpoint.RoutePattern.RawText, SemanticIndexing.FoldersSemanticIndexingDefaults.DomainEventsRoute, StringComparison.Ordinal));
        Dapr.IDeadLetterTopicMetadata? folderDeadLetter = folderEndpoint.Metadata.GetMetadata<Dapr.IDeadLetterTopicMetadata>();
        folderDeadLetter.ShouldNotBeNull();
        folderDeadLetter.DeadLetterTopic.ShouldBe("deadletter.folders.events");

        using HttpClient client = new() { BaseAddress = new Uri(app.Urls.Single()) };
        using HttpRequestMessage subscribeRequest = new(HttpMethod.Get, "/dapr/subscribe");
        subscribeRequest.Headers.Add(DaprAppChannelToken.HeaderName, "workers-enrollment-channel");
        using HttpResponseMessage subscribeResponse = await client
            .SendAsync(subscribeRequest, TestContext.Current.CancellationToken);
        subscribeResponse.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Evaluates monitored dependency states through the actual Workers readiness route.</summary>
    /// <param name="daprHealthy">Whether the monitored sidecar is available.</param>
    /// <param name="tenantsDegraded">Whether the monitored tenant service is degraded.</param>
    /// <param name="lag">The monitored projection lag.</param>
    /// <param name="status">The required HTTP status.</param>
    /// <param name="body">The aggregate readiness classification.</param>
    [Theory]
    [InlineData(true, false, 1000L, HttpStatusCode.OK, "Healthy")]
    [InlineData(true, false, 1001L, HttpStatusCode.OK, "Degraded")]
    [InlineData(true, true, 0L, HttpStatusCode.OK, "Degraded")]
    [InlineData(false, false, 0L, HttpStatusCode.ServiceUnavailable, "Unhealthy")]
    public async Task WorkersReadinessReportsHealthyDegradedAndUnavailableDapr(
        bool daprHealthy,
        bool tenantsDegraded,
        long lag,
        HttpStatusCode status,
        string body)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development,
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration[DaprAppChannelToken.ConfigurationKey] = "workers-readiness-channel";
        builder.AddFoldersWorkersHost();
        builder.Services.AddSingleton<Dapr.Client.DaprClient>(NSubstitute.Substitute.For<Dapr.Client.DaprClient>());
        builder.Services.RemoveAll<IReadinessSnapshotSource>();
        builder.Services.AddSingleton<IReadinessSnapshotSource>(new FixedWorkersReadinessSnapshotSource(new ReadinessSnapshotState(
            daprHealthy ? ObservationState.Current : ObservationState.Unavailable, ObservationState.Current,
            tenantsDegraded ? ObservationState.Degraded : ObservationState.Current,
            null, ObservationState.Current,
            lag > MonitoredSnapshotReadinessCheck.C2ProjectionLagBudgetMilliseconds, ObservationState.Current)));

        await using WebApplication app = builder.Build();
        app.UseFoldersWorkersPipeline();
        await app.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            using HttpClient client = new() { BaseAddress = new Uri(app.Urls.Single()) };
            using HttpResponseMessage anonymous = await client.GetAsync("/ready", TestContext.Current.CancellationToken);
            anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

            using HttpRequestMessage authenticated = new(HttpMethod.Get, "/ready");
            authenticated.Headers.Add(DaprAppChannelToken.HeaderName, "workers-readiness-channel");
            using HttpResponseMessage response = await client.SendAsync(authenticated, TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(status);
            (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe(body);

            // Workers JSON readiness must return bounded schema without a memories entry.
            using HttpRequestMessage jsonRequest = new(HttpMethod.Get, "/ready");
            jsonRequest.Headers.Add(DaprAppChannelToken.HeaderName, "workers-readiness-channel");
            jsonRequest.Headers.Accept.ParseAdd("application/json");
            using HttpResponseMessage jsonResponse = await client.SendAsync(jsonRequest, TestContext.Current.CancellationToken);
            jsonResponse.StatusCode.ShouldBe(status);
            using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(
                await jsonResponse.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
            document.RootElement.EnumerateObject().Select(static p => p.Name).ShouldBe(["status", "reasons", "freshness"]);
            document.RootElement.GetProperty("status").GetString().ShouldBe(body);
            document.RootElement.GetProperty("freshness").TryGetProperty("memories", out _).ShouldBeFalse();
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    private sealed class FixedWorkersReadinessSnapshotSource(ReadinessSnapshotState snapshot) : IReadinessSnapshotSource
    {
        public Task<ReadinessSnapshotState> CaptureAsync(CancellationToken cancellationToken) => Task.FromResult(snapshot);
    }
}
