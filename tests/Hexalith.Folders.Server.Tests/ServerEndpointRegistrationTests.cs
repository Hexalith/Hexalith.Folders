using System.Net;
using System.Text;
using System.Text.Json;

using Dapr;

using Hexalith.EventStore.Client.Subscriptions;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Providers.Shared;
using Hexalith.Folders.Server;
using Hexalith.Folders.Server.Authorization;
using Hexalith.Folders.Testing;
using Hexalith.Tenants.Contracts.Events;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.Server.Tests;

public sealed class ServerEndpointRegistrationTests
{
    [Fact]
    public void AddFoldersServerShouldRegisterLayeredAuthorizationAccessorAsScoped()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();

        builder.Services.AddFoldersServer();

        ServiceDescriptor descriptor = builder.Services
            .Single(static descriptor => descriptor.ServiceType == typeof(ILayeredFolderAuthorizationResultAccessor));
        descriptor.ImplementationType.ShouldBe(typeof(ScopedLayeredFolderAuthorizationResultAccessor));
        descriptor.Lifetime.ShouldBe(ServiceLifetime.Scoped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DomainServicesAndServerResolveTheSharedDestinationPolicy(bool wholeServer)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddFoldersServerTestDefaults();
        builder.Configuration["Folders:Providers:Destination:AllowedPorts:0"] = "8443";
        if (wholeServer)
        {
            builder.Services.AddFoldersServer();
        }
        else
        {
            builder.Services.AddFoldersEffectivePermissions();
            builder.Services.AddFoldersDomainServices();
        }

        builder.Services.Count(static descriptor => descriptor.ServiceType == typeof(ProviderDestinationPolicy)).ShouldBe(1);
        builder.Services.Count(static descriptor =>
            descriptor.ImplementationType == typeof(ProviderDestinationOptionsValidator)).ShouldBe(1);
        using WebApplication app = builder.Build();
        using IServiceScope scope = app.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ConfigureProviderBindingService>().ShouldNotBeNull();
        ProviderDestinationPolicy policy = scope.ServiceProvider.GetRequiredService<ProviderDestinationPolicy>();
        policy.ShouldBeSameAs(app.Services.GetRequiredService<ProviderDestinationPolicy>());
        policy.TryCanonicalize(new Uri("https://forgejo.example.test:8443/"), out _).ShouldBeTrue();
        policy.TryCanonicalize(new Uri("https://forgejo.example.test/"), out _).ShouldBeFalse();
    }

    [Fact]
    public void HostShouldRegisterSdkSidecarChannelPolicyForDomainCallbacks()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Microsoft.Extensions.Hosting.Environments.Development,
        });
        builder.Services.AddFoldersServerTestDefaults();
        builder.AddFoldersServerHost();
        using WebApplication app = builder.Build();
        using IServiceScope scope = app.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IFolderRepository>()
            .ShouldBeOfType<ActorFoldedFolderRepository>();
        scope.ServiceProvider.GetRequiredService<IOrganizationAclRepository>()
            .ShouldBeOfType<ActorFoldedOrganizationProviderBindingRepository>();
        scope.ServiceProvider.GetRequiredService<OrganizationAclTenantGate>()
            .ShouldBeOfType<OrganizationAclTenantGate>();
        EventStoreFolderEffectivePermissionsReadModel folderView = scope.ServiceProvider
            .GetRequiredService<EventStoreFolderEffectivePermissionsReadModel>();
        scope.ServiceProvider.GetRequiredService<IEffectivePermissionsReadModel>()
            .ShouldBeSameAs(folderView);
        scope.ServiceProvider.GetRequiredService<IFolderAclReadModel>()
            .ShouldBeSameAs(folderView);

        AuthorizationPolicy? policy = app.Services.GetRequiredService<IOptions<AuthorizationOptions>>()
            .Value.GetPolicy(EventStoreWorkloadAuthenticationDefaults.SidecarChannelPolicy);
        policy.ShouldNotBeNull();
        policy.AuthenticationSchemes.ShouldContain(EventStoreWorkloadAuthenticationDefaults.SidecarChannelScheme);

        string processPolicyName = EventStoreWorkloadAuthenticationDefaults.OperationPolicy(
            EventStoreWorkloadAuthenticationDefaults.WorkloadScheme,
            EventStoreWorkloadOperations.DomainServiceProcess);
        AuthorizationPolicy? processPolicy = app.Services.GetRequiredService<IOptions<AuthorizationOptions>>()
            .Value.GetPolicy(processPolicyName);
        processPolicy.ShouldNotBeNull();
        processPolicy.AuthenticationSchemes.ShouldContain(EventStoreWorkloadAuthenticationDefaults.WorkloadScheme);

        app.UseFoldersServerPipeline();
        RouteEndpoint processRoute = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(static source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(endpoint => endpoint.RoutePattern.RawText == FoldersServerModule.ProcessRoute);
        processRoute.Metadata.OfType<IAuthorizeData>()
            .Any(authorize => authorize.Policy == processPolicyName).ShouldBeTrue();
        string projectPolicyName = EventStoreWorkloadAuthenticationDefaults.OperationPolicy(
            EventStoreWorkloadAuthenticationDefaults.WorkloadScheme, EventStoreWorkloadOperations.DomainServiceProject);
        RouteEndpoint projectRoute = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().Single(endpoint => endpoint.RoutePattern.RawText == FoldersServerModule.ProjectRoute);
        projectRoute.Metadata.OfType<IAuthorizeData>().Any(authorize => authorize.Policy == projectPolicyName).ShouldBeTrue();
    }

    /// <summary>Requires the actual host inventory and endpoint-source capture to satisfy both SDK boundaries.</summary>
    [Fact]
    public async Task ProductionHostNamesEveryPolicyAndEnrollsTheSdkEndpointSource()
    {
        WebApplicationBuilder builder = FoldersProductionTestHost.CreateBuilder();
        await using WebApplication app = builder.Build();
        app.UseFoldersServerPipeline();
        app.Services.GetRequiredService<EventStoreDomainServiceEndpointSource>().Endpoints.ShouldBeSameAs(app);
        Endpoint[] endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).ToArray();
        (await EventStoreHttpEndpointInventory.ValidateAsync(endpoints, app.Services).ConfigureAwait(true)).ShouldBeEmpty();
        EventStoreDomainServiceEndpointInventory.Validate(endpoints,
            app.Services.GetRequiredService<IOptions<AuthorizationOptions>>().Value.FallbackPolicy).ShouldBeEmpty();
        endpoints.OfType<RouteEndpoint>().Single(endpoint => endpoint.RoutePattern.RawText == "/alive")
            .Metadata.GetMetadata<IAllowAnonymous>().ShouldNotBeNull();
        endpoints.OfType<RouteEndpoint>().Single(endpoint => endpoint.RoutePattern.RawText == "/health")
            .Metadata.GetMetadata<IAllowAnonymous>().ShouldNotBeNull();
        endpoints.OfType<RouteEndpoint>().Single(endpoint => endpoint.RoutePattern.RawText == "/ready")
            .Metadata.GetOrderedMetadata<IAuthorizeData>().ShouldContain(data => data.Policy == EventStoreHttpHostSecurityExtensions.HumanPolicy);
        endpoints.OfType<RouteEndpoint>().ShouldNotContain(endpoint => endpoint.RoutePattern.RawText == "/health/live");
        endpoints.OfType<RouteEndpoint>().ShouldNotContain(endpoint => endpoint.RoutePattern.RawText == "/health/ready");
    }

    [Fact]
    public void FoldersServerModuleShouldExposeStableDomainAndTenantRoutes()
    {
        FoldersServerModule.ProcessRoute.ShouldBe("/process");
        FoldersServerModule.ProjectRoute.ShouldBe("/project");
        FoldersServerModule.TenantEventsRoute.ShouldBe("/tenants/events");
        FoldersServerModule.TenantEventsPubSubName.ShouldBe("pubsub");
        FoldersServerModule.TenantEventsTopicName.ShouldBe("tenants.events");
        FoldersServerModule.Description.ShouldContain("server scaffold");
    }

    [Fact]
    public void MapFoldersServerEndpointsShouldRegisterDomainServiceAndTenantSubscriptionRoutes()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddFoldersServerTestDefaults();
        builder.Services.AddFoldersServer();
        builder.Services.AddInMemoryFolderRepository();
        WebApplication app = builder.Build();

        app.UseCloudEvents();
        app.MapSubscribeHandler();
        app.MapFoldersServerEndpoints();

        string[] routes = ((IEndpointRouteBuilder)app)
            .DataSources
            .SelectMany(static source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(static endpoint => endpoint.RoutePattern.RawText ?? string.Empty)
            .ToArray();

        routes.ShouldContain("/");
        routes.ShouldContain("/process");
        routes.ShouldContain("/project");
        routes.ShouldContain("/api/v1/folders/{folderId}/archive");
        routes.ShouldContain("/api/v1/folders/{folderId}/workspaces/{workspaceId}/preparation");
        routes.ShouldContain("/api/v1/folders/{folderId}/workspaces/{workspaceId}/lock");
        routes.ShouldContain("/tenants/events");
        routes.ShouldContain("dapr/subscribe");
    }

    [Fact]
    public void TenantEventsRouteShouldCarryExpectedTopicMetadata()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddFoldersServerTestDefaults();
        builder.Services.AddFoldersServer();
        builder.Services.AddInMemoryFolderRepository();
        WebApplication app = builder.Build();

        app.UseCloudEvents();
        app.MapSubscribeHandler();
        app.MapFoldersServerEndpoints();

        RouteEndpoint? tenantEndpoint = ((IEndpointRouteBuilder)app)
            .DataSources
            .SelectMany(static source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .FirstOrDefault(static endpoint => string.Equals(endpoint.RoutePattern.RawText, "/tenants/events", StringComparison.Ordinal));

        tenantEndpoint.ShouldNotBeNull();
        ITopicMetadata? topicMetadata = tenantEndpoint.Metadata.GetMetadata<ITopicMetadata>();
        topicMetadata.ShouldNotBeNull();
        topicMetadata.PubsubName.ShouldBe(FoldersServerModule.TenantEventsPubSubName);
        topicMetadata.Name.ShouldBe(FoldersServerModule.TenantEventsTopicName);
    }

    [Fact]
    public async Task ProjectRouteShouldClassifyEmptyStreamsAndReplayOrganizationBaseline()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Microsoft.Extensions.Hosting.Environments.Development,
        });
        builder.Configuration["urls"] = "http://127.0.0.1:0";
        builder.Services.AddFoldersServerTestDefaults();
        builder.Services.AddFoldersServer();
        builder.Services.AddInMemoryFolderRepository();
        WebApplication app = builder.Build();

        app.UseCloudEvents();
        app.MapSubscribeHandler();
        app.MapFoldersServerEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            using HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };
            using StringContent body = new(
                System.Text.Json.JsonSerializer.Serialize(new ProjectionRequest("tenant-a", "folders", "folder-a", [])),
                System.Text.Encoding.UTF8, "application/json");
            HttpResponseMessage response = await client.PostAsync(FoldersServerModule.ProjectRoute, body, TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
            string content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            content.ShouldContain("\"projectionType\":\"folder-state\"");

            using StringContent bindingBody = new(
                System.Text.Json.JsonSerializer.Serialize(new ProjectionRequest("tenant-a", "folders",
                    ProviderBindingActorId.Create("binding-a"), [])),
                System.Text.Encoding.UTF8, "application/json");
            HttpResponseMessage binding = await client.PostAsync(FoldersServerModule.ProjectRoute,
                bindingBody, TestContext.Current.CancellationToken);
            binding.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
            (await binding.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
                .ShouldContain("\"projectionType\":\"organization-provider-binding\"");

            using StringContent baselineBody = new(
                System.Text.Json.JsonSerializer.Serialize(new ProjectionRequest("tenant-a", "folders", "tenant-a", [])),
                System.Text.Encoding.UTF8, "application/json");
            HttpResponseMessage baseline = await client.PostAsync(FoldersServerModule.ProjectRoute,
                baselineBody, TestContext.Current.CancellationToken);
            baseline.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
            string baselineContent = await baseline.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            baselineContent.ShouldContain("\"projectionType\":\"organization-provider-binding\"");

            // An unreadable retained event must fail closed at the actual HTTP seam.
            ProjectionEventDto corrupt = new(typeof(FolderCreated).FullName!,
                System.Text.Encoding.UTF8.GetBytes("{\"confidential\":\"secret-sentinel\"}"),
                "json", 1, DateTimeOffset.UtcNow, "correlation-a")
            {
                StoredPayloadVersion = 2,
                MetadataVersion = 1,
            };
            using StringContent unreadableBody = new(
                System.Text.Json.JsonSerializer.Serialize(
                    new ProjectionRequest("tenant-a", "folders", "folder-a", [corrupt])),
                System.Text.Encoding.UTF8, "application/json");
            HttpResponseMessage unreadable = await client.PostAsync(FoldersServerModule.ProjectRoute,
                unreadableBody, TestContext.Current.CancellationToken);
            unreadable.StatusCode.ShouldBe(System.Net.HttpStatusCode.UnprocessableEntity);
            string failure = await unreadable.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            failure.ShouldContain("projection_unreadable");
            failure.ShouldNotContain("secret-sentinel");
            failure.ShouldNotContain(typeof(FolderCreated).FullName!);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public void AddFoldersServerRegistersAdmissionStageAndScopeAsScopedWithoutDuplication()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();

        builder.Services.AddFoldersServer();
        builder.Services.AddFoldersDomainServices();

        ServiceDescriptor stageDescriptor = builder.Services
            .Single(static descriptor => descriptor.ServiceType == typeof(IDomainServiceAdmissionStage));
        stageDescriptor.ImplementationType.ShouldBe(typeof(FoldersDomainAuthorizationAdmissionStage));
        stageDescriptor.Lifetime.ShouldBe(ServiceLifetime.Scoped);

        ServiceDescriptor scopeDescriptor = builder.Services
            .Single(static descriptor => descriptor.ServiceType == typeof(FoldersDomainAdmissionScope));
        scopeDescriptor.ImplementationType.ShouldBe(typeof(FoldersDomainAdmissionScope));
        scopeDescriptor.Lifetime.ShouldBe(ServiceLifetime.Scoped);
    }

    [Fact]
    public void QueryEndpointRegistersSingleDomainServicePolicyWithoutDuplication()
    {
        WebApplicationBuilder builder = FoldersProductionTestHost.CreateBuilder();
        using WebApplication app = builder.Build();
        app.UseFoldersServerPipeline();

        RouteEndpoint queryRoute = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(static source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(static endpoint => endpoint.RoutePattern.RawText == "/query");

        string queryPolicyName = EventStoreWorkloadAuthenticationDefaults.OperationPolicy(
            EventStoreWorkloadAuthenticationDefaults.WorkloadScheme,
            EventStoreWorkloadOperations.DomainServiceQuery);
        queryRoute.Metadata.OfType<IAuthorizeData>()
            .Count(authorize => authorize.Policy == queryPolicyName)
            .ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AddFoldersServerHostRegistersDurableDaprMarkerStoreOnlyOutsideDevelopment(bool development)
    {
        WebApplicationBuilder builder = FoldersProductionTestHost.CreateBuilder(
            environmentName: development ? Environments.Development : Environments.Production,
            useCallbackCatalog: false);
        using WebApplication app = builder.Build();

        IEventStoreDomainEventMarkerStore markerStore = app.Services.GetRequiredService<IEventStoreDomainEventMarkerStore>();
        if (development)
        {
            markerStore.ShouldBeOfType<InMemoryEventStoreDomainEventMarkerStore>();
        }
        else
        {
            markerStore.ShouldBeOfType<DaprEventStoreDomainEventMarkerStore>();
            markerStore.IsDurable.ShouldBeTrue();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UseFoldersServerPipelineGuardsSubscribeHandlerWithDeclarativeSubscriptions(bool declarative)
    {
        WebApplicationBuilder builder = FoldersProductionTestHost.CreateBuilder(
            settings: new Dictionary<string, string?>
            {
                ["Dapr:DeclarativeSubscriptions"] = declarative ? "true" : "false",
            },
            useCallbackCatalog: false);
        using WebApplication app = builder.Build();
        app.UseFoldersServerPipeline();

        RouteEndpoint[] endpoints = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(static source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToArray();

        bool hasSubscribeHandler = endpoints.Any(static endpoint =>
            string.Equals(endpoint.RoutePattern.RawText, "dapr/subscribe", StringComparison.OrdinalIgnoreCase));
        hasSubscribeHandler.ShouldBe(!declarative);

        RouteEndpoint tenantEndpoint = endpoints.Single(static endpoint =>
            string.Equals(endpoint.RoutePattern.RawText, FoldersServerModule.TenantEventsRoute, StringComparison.Ordinal));
        ITopicMetadata? topicMetadata = tenantEndpoint.Metadata.GetMetadata<ITopicMetadata>();
        if (declarative)
        {
            topicMetadata.ShouldBeNull();
        }
        else
        {
            topicMetadata.ShouldNotBeNull();
            topicMetadata.PubsubName.ShouldBe(FoldersServerModule.TenantEventsPubSubName);
            topicMetadata.Name.ShouldBe(FoldersServerModule.TenantEventsTopicName);
        }
    }

    [Fact]
    public async Task ProductionServerPipelineForwardsAllSixCloudEventHeadersAndRefusesMismatches()
    {
        InMemoryFolderTenantAccessProjectionStore tenantStore = new();
        WebApplicationBuilder builder = FoldersProductionTestHost.CreateBuilder(
            settings: new Dictionary<string, string?>
            {
                ["Folders:TenantEvents:ProjectionWriter"] = nameof(FoldersTenantEventProjectionWriter.Server),
            },
            environmentName: Environments.Production,
            useCallbackCatalog: false);

        // Confirm production defaults register the durable Dapr marker store before substituting
        // a durable test double that avoids requiring a live sidecar during TestServer execution.
        builder.Services.ShouldContain(static descriptor =>
            descriptor.ServiceType == typeof(IEventStoreDomainEventMarkerStore)
            && descriptor.ImplementationType == typeof(DaprEventStoreDomainEventMarkerStore));

        builder.Services.RemoveAll<IEventStoreDomainEventMarkerStore>();
        builder.Services.AddSingleton<IEventStoreDomainEventMarkerStore>(static sp =>
            new DurableTestDomainEventMarkerStore(
                sp.GetRequiredService<IOptions<EventStoreDomainEventsOptions>>().Value));
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore>(tenantStore);

        await using WebApplication app = builder.Build();
        app.UseFoldersServerPipeline();
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

        using HttpClient client = app.GetTestClient();
        client.DefaultRequestHeaders.Add(DaprAppChannelToken.HeaderName, "test-sidecar-token");

        DateTimeOffset now = DateTimeOffset.UtcNow;
        EventStoreDomainEventEnvelope envelope = new(
            "01J00000000000000000000001",
            "tenant-ce",
            "system",
            typeof(TenantCreated).FullName!,
            1,
            now,
            "corr-ce-1",
            "json",
            JsonSerializer.SerializeToUtf8Bytes(new TenantCreated("tenant-ce", "CloudEvent Tenant", null, now)))
        {
            Domain = "tenants",
            AggregateType = "tenant",
        };
        string expectedSource = $"hexalith-eventstore/{envelope.TenantId}/{envelope.Domain}";

        // 1. Spoofed Cloudevent.pubsubname header with mismatched body pubsubname must be refused (503).
        string mismatchedPubSubJson = JsonSerializer.Serialize(new
        {
            specversion = "1.0",
            id = envelope.MessageId,
            source = expectedSource,
            type = typeof(TenantCreated).FullName!,
            topic = FoldersServerModule.TenantEventsTopicName,
            pubsubname = "wrong-pubsub",
            datacontenttype = "application/json",
            data = envelope,
        });
        using (HttpRequestMessage mismatchRequest = new(HttpMethod.Post, FoldersServerModule.TenantEventsRoute)
        {
            Content = new StringContent(mismatchedPubSubJson, Encoding.UTF8, "application/cloudevents+json"),
        })
        {
            mismatchRequest.Headers.Add("Cloudevent.pubsubname", FoldersServerModule.TenantEventsPubSubName);
            using HttpResponseMessage mismatchResponse = await client
                .SendAsync(mismatchRequest, TestContext.Current.CancellationToken).ConfigureAwait(true);
            mismatchResponse.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            (await tenantStore.GetAsync("tenant-ce", TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeNull();
        }

        // 2. Missing body pubsubname with spoofed header must be refused (503).
        string missingPubSubJson = JsonSerializer.Serialize(new
        {
            specversion = "1.0",
            id = envelope.MessageId,
            source = expectedSource,
            type = typeof(TenantCreated).FullName!,
            topic = FoldersServerModule.TenantEventsTopicName,
            datacontenttype = "application/json",
            data = envelope,
        });
        using (HttpRequestMessage missingRequest = new(HttpMethod.Post, FoldersServerModule.TenantEventsRoute)
        {
            Content = new StringContent(missingPubSubJson, Encoding.UTF8, "application/cloudevents+json"),
        })
        {
            missingRequest.Headers.Add("Cloudevent.pubsubname", FoldersServerModule.TenantEventsPubSubName);
            using HttpResponseMessage missingResponse = await client
                .SendAsync(missingRequest, TestContext.Current.CancellationToken).ConfigureAwait(true);
            missingResponse.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            (await tenantStore.GetAsync("tenant-ce", TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeNull();
        }

        // 3. Valid structured CloudEvent with matching pubsubname + 5 Dapr attributes succeeds (200 OK).
        string validCloudEventJson = JsonSerializer.Serialize(new
        {
            specversion = "1.0",
            id = envelope.MessageId,
            source = expectedSource,
            type = typeof(TenantCreated).FullName!,
            topic = FoldersServerModule.TenantEventsTopicName,
            pubsubname = FoldersServerModule.TenantEventsPubSubName,
            datacontenttype = "application/json",
            data = envelope,
        });
        using (HttpRequestMessage validRequest = new(HttpMethod.Post, FoldersServerModule.TenantEventsRoute)
        {
            Content = new StringContent(validCloudEventJson, Encoding.UTF8, "application/cloudevents+json"),
        })
        {
            using HttpResponseMessage validResponse = await client
                .SendAsync(validRequest, TestContext.Current.CancellationToken).ConfigureAwait(true);
            validResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        FolderTenantAccessProjection? persisted = await tenantStore
            .GetAsync("tenant-ce", TestContext.Current.CancellationToken).ConfigureAwait(true);
        persisted.ShouldNotBeNull();
        persisted.Enabled.ShouldBeTrue();
    }

    private sealed class DurableTestDomainEventMarkerStore(EventStoreDomainEventsOptions options)
        : IEventStoreDomainEventMarkerStore
    {
        private readonly InMemoryEventStoreDomainEventMarkerStore _inner = new(options);

        public bool SupportsContentBoundAdmission => _inner.SupportsContentBoundAdmission;

        public bool IsDurable => true;

        public Task<EventStoreDomainEventMarkerAdmission> TryAcquireContentAsync(
            string messageId, string fingerprint, CancellationToken cancellationToken = default)
            => _inner.TryAcquireContentAsync(messageId, fingerprint, cancellationToken);

        public Task<bool> MarkFencedDispatchedAsync(
            EventStoreDomainEventMarkerLease lease, CancellationToken cancellationToken = default)
            => _inner.MarkFencedDispatchedAsync(lease, cancellationToken);

        public Task MarkFencedCompletedAsync(
            EventStoreDomainEventMarkerLease lease, CancellationToken cancellationToken = default)
            => _inner.MarkFencedCompletedAsync(lease, cancellationToken);

        public Task ReleaseFenceAsync(
            EventStoreDomainEventMarkerLease lease, CancellationToken cancellationToken = default)
            => _inner.ReleaseFenceAsync(lease, cancellationToken);

        public Task<EventStoreDomainEventMarkerAcquisitionResult> TryAcquireAsync(
            string messageId, CancellationToken cancellationToken = default)
            => _inner.TryAcquireAsync(messageId, cancellationToken);

        public Task<bool> MarkDispatchedAsync(string messageId, CancellationToken cancellationToken = default)
            => _inner.MarkDispatchedAsync(messageId, cancellationToken);

        public Task MarkCompletedAsync(string messageId, CancellationToken cancellationToken = default)
            => _inner.MarkCompletedAsync(messageId, cancellationToken);

        public Task ReleaseAsync(string messageId, CancellationToken cancellationToken = default)
            => _inner.ReleaseAsync(messageId, cancellationToken);
    }
}
