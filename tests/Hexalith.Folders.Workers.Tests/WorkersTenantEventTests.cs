using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using Dapr;

using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Server;
using Hexalith.Folders.Workers;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Client.Subscriptions;
using Hexalith.Tenants.Client.Registration;
using Hexalith.Tenants.Contracts.Enums;
using Hexalith.Tenants.Contracts.Events;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;

using NSubstitute;

using Shouldly;
using Xunit;

using ServerTenantEventHandler = Hexalith.Folders.Server.FoldersTenantEventHandler;
using WorkerTenantEventHandler = Hexalith.Folders.Workers.Tenants.TenantEventHandlers.FoldersTenantEventHandler;

namespace Hexalith.Folders.Workers.Tests;

public sealed class WorkersTenantEventTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task DomainOwnerAuthorizationUsesTheTenantsOwnerRoleToken()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        var handler = CreateWorkerHandler(store);
        await handler.HandleAsync(new TenantCreated("tenant-a", "Tenant A", null, Now), Context(1),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        await handler.HandleAsync(new UserAddedToTenant("tenant-a", "user-a", TenantRole.TenantOwner), Context(2),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        var authorizer = new TenantAccessAuthorizer(store, new FixedUtcClock(Now.AddMinutes(1)), new TenantAccessOptions());
        (await authorizer.AuthorizeOwnerMutationAsync(new("tenant-a", "user-a", "tenant-a"),
            TestContext.Current.CancellationToken).ConfigureAwait(true)).IsAllowed.ShouldBeTrue();
    }

    [Fact]
    public void WorkersModuleShouldExposeStableTenantSubscriptionMetadata()
    {
        FoldersWorkersModule.Name.ShouldBe("Hexalith.Folders.Workers");
        FoldersWorkersModule.AppId.ShouldBe("folders-workers");
        FoldersWorkersModule.TenantEventsRoute.ShouldBe("/tenants/events");
        FoldersWorkersModule.TenantEventsPubSubName.ShouldBe("pubsub");
        FoldersWorkersModule.TenantEventsTopicName.ShouldBe("tenants.events");
    }

    [Fact]
    public void AddFoldersTenantEventWorkersShouldRegisterSupportedTenantHandlersAndOptions()
    {
        ServiceCollection services = CreateServiceCollection();
        services.AddFoldersTenantEventWorkers();

        using ServiceProvider provider = services.BuildServiceProvider();

        provider.GetRequiredService<FolderTenantAccessHandler>().ShouldNotBeNull();
        provider.GetRequiredService<IFolderTenantAccessProjectionStore>().ShouldNotBeNull();
        provider.GetRequiredService<IOptions<FoldersTenantEventOptions>>().Value.ProjectionWriter.ShouldBe(FoldersTenantEventProjectionWriter.Workers);
        EventStoreDomainEventsOptions options = provider.GetRequiredService<IOptions<EventStoreDomainEventsOptions>>().Value;
        options.PubSubName.ShouldBe(FoldersWorkersModule.TenantEventsPubSubName);
        options.TopicName.ShouldBe(FoldersWorkersModule.TenantEventsTopicName);
        options.SubscriptionRoute.ShouldBe(FoldersWorkersModule.TenantEventsRoute);

        provider.GetServices<IEventStoreDomainEventHandler<TenantCreated>>().OfType<WorkerTenantEventHandler>().ShouldHaveSingleItem();
        provider.GetServices<IEventStoreDomainEventHandler<TenantUpdated>>().OfType<WorkerTenantEventHandler>().ShouldHaveSingleItem();
        provider.GetServices<IEventStoreDomainEventHandler<TenantDisabled>>().OfType<WorkerTenantEventHandler>().ShouldHaveSingleItem();
        provider.GetServices<IEventStoreDomainEventHandler<TenantEnabled>>().OfType<WorkerTenantEventHandler>().ShouldHaveSingleItem();
        provider.GetServices<IEventStoreDomainEventHandler<UserAddedToTenant>>().OfType<WorkerTenantEventHandler>().ShouldHaveSingleItem();
        provider.GetServices<IEventStoreDomainEventHandler<UserRemovedFromTenant>>().OfType<WorkerTenantEventHandler>().ShouldHaveSingleItem();
        provider.GetServices<IEventStoreDomainEventHandler<UserRoleChanged>>().OfType<WorkerTenantEventHandler>().ShouldHaveSingleItem();
        provider.GetServices<IEventStoreDomainEventHandler<TenantConfigurationSet>>().OfType<WorkerTenantEventHandler>().ShouldHaveSingleItem();
        provider.GetServices<IEventStoreDomainEventHandler<TenantConfigurationRemoved>>().OfType<WorkerTenantEventHandler>().ShouldHaveSingleItem();
    }

    [Fact]
    public void MapFoldersTenantEventWorkerEndpointsShouldRegisterOnlyTrustedSubscriptionRoute()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        { EnvironmentName = Environments.Development });
        builder.Services.AddFoldersTenantEventWorkers();
        WebApplication app = builder.Build();

        app.UseAuthentication();
        app.UseAuthorization();
        app.UseCloudEvents();
        app.MapSubscribeHandler();
        app.MapFoldersTenantEventWorkerEndpoints();

        RouteEndpoint[] endpoints = ((IEndpointRouteBuilder)app)
            .DataSources
            .SelectMany(static source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToArray();

        string[] routes = endpoints.Select(static endpoint => endpoint.RoutePattern.RawText ?? string.Empty).ToArray();
        routes.ShouldContain("/");
        routes.ShouldContain("/tenants/events");
        routes.ShouldContain("dapr/subscribe");
        routes.ShouldNotContain(route => route.Contains("raw", StringComparison.OrdinalIgnoreCase));

        RouteEndpoint tenantEndpoint = endpoints.Single(static endpoint => string.Equals(endpoint.RoutePattern.RawText, "/tenants/events", StringComparison.Ordinal));
        ITopicMetadata? topicMetadata = tenantEndpoint.Metadata.GetMetadata<ITopicMetadata>();
        topicMetadata.ShouldNotBeNull();
        topicMetadata.PubsubName.ShouldBe(FoldersWorkersModule.TenantEventsPubSubName);
        topicMetadata.Name.ShouldBe(FoldersWorkersModule.TenantEventsTopicName);
        IDeadLetterTopicMetadata? deadLetterMetadata = tenantEndpoint.Metadata.GetMetadata<IDeadLetterTopicMetadata>();
        deadLetterMetadata.ShouldNotBeNull();
        deadLetterMetadata.DeadLetterTopic.ShouldBe("deadletter.tenants.events");
    }

    [Fact]
    public async Task WorkerHandlerShouldProjectLifecycleMembershipAndFoldersConfiguration()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        WorkerTenantEventHandler subject = CreateWorkerHandler(store);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await subject.HandleAsync(new TenantCreated("tenant-a", "Tenant A", null, Now), Context(1), cancellationToken);
        await subject.HandleAsync(new UserAddedToTenant("tenant-a", "user-a", TenantRole.TenantReader), Context(2), cancellationToken);
        await subject.HandleAsync(new UserRoleChanged("tenant-a", "user-a", TenantRole.TenantReader, TenantRole.TenantOwner), Context(3), cancellationToken);
        await subject.HandleAsync(new TenantConfigurationSet("tenant-a", "billing.secret", "secret-value"), Context(4), cancellationToken);
        await subject.HandleAsync(new TenantConfigurationSet("tenant-a", "folders.create.enabled", "secret-value"), Context(5), cancellationToken);
        await subject.HandleAsync(new TenantConfigurationRemoved("tenant-a", "folders.create.enabled"), Context(6), cancellationToken);
        await subject.HandleAsync(new TenantDisabled("tenant-a", Now), Context(7), cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);

        projection.ShouldNotBeNull();
        projection.Enabled.ShouldBeFalse();
        projection.Principals["user-a"].Role.ShouldBe(nameof(TenantRole.TenantOwner));
        projection.ConfigurationKeys.ShouldNotContain("billing.secret");
        projection.ConfigurationKeys.ShouldNotContain("folders.create.enabled");
        projection.RemovedConfigurationKeys.ShouldContain("folders.create.enabled");
        projection.ProcessedMessages.Values.Select(static evidence => evidence.PayloadFingerprint).ShouldNotContain("secret-value");
    }

    [Fact]
    public async Task WorkerAndServerHandlersShouldProduceSameProjectionWhenEachOwnsWrites()
    {
        InMemoryFolderTenantAccessProjectionStore workerStore = new();
        InMemoryFolderTenantAccessProjectionStore serverStore = new();
        WorkerTenantEventHandler worker = CreateWorkerHandler(workerStore, FoldersTenantEventProjectionWriter.Workers);
        ServerTenantEventHandler server = CreateServerHandler(serverStore, FoldersTenantEventProjectionWriter.Server);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await ApplyScenarioAsync(worker, cancellationToken);
        await ApplyScenarioAsync(server, cancellationToken);

        FolderTenantAccessProjection? workerProjection = await workerStore.GetAsync("tenant-a", cancellationToken);
        FolderTenantAccessProjection? serverProjection = await serverStore.GetAsync("tenant-a", cancellationToken);

        workerProjection.ShouldNotBeNull();
        serverProjection.ShouldNotBeNull();
        workerProjection.Enabled.ShouldBe(serverProjection.Enabled);
        workerProjection.Watermark.ShouldBe(serverProjection.Watermark);
        workerProjection.Principals.Select(static item => (item.Key, item.Value.Role)).ShouldBe(serverProjection.Principals.Select(static item => (item.Key, item.Value.Role)));
        workerProjection.ConfigurationKeys.ShouldBe(serverProjection.ConfigurationKeys);
        workerProjection.RemovedConfigurationKeys.ShouldBe(serverProjection.RemovedConfigurationKeys);
        workerProjection.ProcessedMessages.ShouldBe(serverProjection.ProcessedMessages);
    }

    [Fact]
    public async Task ProjectionWriterOptionShouldDisableTheNonOwningHostBeforeMutation()
    {
        InMemoryFolderTenantAccessProjectionStore serverOwnedStore = new();
        ServerTenantEventHandler serverWriter = CreateServerHandler(serverOwnedStore, FoldersTenantEventProjectionWriter.Server);
        WorkerTenantEventHandler disabledWorker = CreateWorkerHandler(serverOwnedStore, FoldersTenantEventProjectionWriter.Server);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await disabledWorker.HandleAsync(new TenantCreated("tenant-a", "Tenant A", null, Now), Context(1), cancellationToken);
        (await serverOwnedStore.GetAsync("tenant-a", cancellationToken)).ShouldBeNull();

        await serverWriter.HandleAsync(new TenantCreated("tenant-a", "Tenant A", null, Now), Context(1), cancellationToken);
        (await serverOwnedStore.GetAsync("tenant-a", cancellationToken)).ShouldNotBeNull();

        InMemoryFolderTenantAccessProjectionStore workerOwnedStore = new();
        ServerTenantEventHandler disabledServer = CreateServerHandler(workerOwnedStore, FoldersTenantEventProjectionWriter.Workers);
        WorkerTenantEventHandler workerWriter = CreateWorkerHandler(workerOwnedStore, FoldersTenantEventProjectionWriter.Workers);

        await disabledServer.HandleAsync(new TenantCreated("tenant-b", "Tenant B", null, Now), Context(1, "tenant-b"), cancellationToken);
        (await workerOwnedStore.GetAsync("tenant-b", cancellationToken)).ShouldBeNull();

        await workerWriter.HandleAsync(new TenantCreated("tenant-b", "Tenant B", null, Now), Context(1, "tenant-b"), cancellationToken);
        (await workerOwnedStore.GetAsync("tenant-b", cancellationToken)).ShouldNotBeNull();
    }

    [Fact]
    public async Task TenantEventProcessorShouldSkipUnsupportedEventTypeWithoutMutatingProjection()
    {
        ServiceCollection services = CreateServiceCollection();
        services.AddFoldersTenantEventWorkers();
        using ServiceProvider provider = services.BuildServiceProvider();
        EventStoreDomainEventProcessor processor = provider.GetRequiredService<EventStoreDomainEventProcessor>();

        EventStoreDomainEventProcessingResult result = await processor.ProcessAsync(
            new EventStoreDomainEventEnvelope(
                "01J00000000000000000000999",
                "tenant-a",
                "system",
                "Hexalith.Tenants.Contracts.Events.UnrelatedEvent",
                1,
                Now,
                "corr-999",
                "json",
                "{}"u8.ToArray()),
            TestContext.Current.CancellationToken);

        result.ShouldBe(EventStoreDomainEventProcessingResult.SkippedUnknownEventType);
        IFolderTenantAccessProjectionStore store = provider.GetRequiredService<IFolderTenantAccessProjectionStore>();
        (await store.GetAsync("tenant-a", TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Fact]
    public void InvalidProjectionWriterOptionsShouldFailValidation()
    {
        FoldersTenantEventOptionsValidator validator = new();

        ValidateOptionsResult result = validator.Validate(null, new FoldersTenantEventOptions
        {
            ProjectionWriter = (FoldersTenantEventProjectionWriter)42,
        });

        result.Failed.ShouldBeTrue();
        result.Failures.Single().ShouldContain("ProjectionWriter");
    }

    [Fact]
    public async Task TenantCallbackRequiresConfiguredSidecarTokenBeforeProjectionWrites()
    {
        WorkerTestHost worker = await StartWorkerHostAsync().ConfigureAwait(true);
        await using var lifetime = worker.ConfigureAwait(true);
        WorkerTestHost host = worker;
        string header = Hexalith.EventStore.ServiceDefaults.Authentication.DaprAppChannelToken.HeaderName;
        var envelope = Envelope("01J00000000000000000001001", 1,
            new TenantCreated("tenant-a", "Tenant A", null, Now));
        host.Client.DefaultRequestHeaders.Remove(header);
        foreach (string? token in new string?[] { null, "wrong-sidecar-token" })
        {
            if (token is not null) host.Client.DefaultRequestHeaders.Add(header, token);
            (await host.Client.PostAsJsonAsync(FoldersWorkersModule.TenantEventsRoute, envelope,
                TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await host.Store.GetAsync("tenant-a", TestContext.Current.CancellationToken)).ShouldBeNull();
            host.Client.DefaultRequestHeaders.Remove(header);
        }
        host.Client.DefaultRequestHeaders.Add(header, "test-sidecar-token");
        (await host.Client.PostAsJsonAsync(FoldersWorkersModule.TenantEventsRoute, envelope,
            TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await host.Store.GetAsync("tenant-a", TestContext.Current.CancellationToken))!.Enabled.ShouldBeTrue();
    }

    [Fact]
    public async Task TenantSubscriptionEndpointShouldProcessKnownEventsEndToEnd()
    {
        WorkerTestHost host = await StartWorkerHostAsync().ConfigureAwait(true);
        try
        {
            CancellationToken cancellationToken = TestContext.Current.CancellationToken;

            HttpResponseMessage created = await host.Client
                .PostAsJsonAsync(
                    FoldersWorkersModule.TenantEventsRoute,
                    Envelope("01J00000000000000000001001", 1, new TenantCreated("tenant-a", "Tenant A", null, Now)),
                    cancellationToken)
                .ConfigureAwait(true);
            HttpResponseMessage added = await host.Client
                .PostAsJsonAsync(
                    FoldersWorkersModule.TenantEventsRoute,
                    Envelope("01J00000000000000000001002", 2, new UserAddedToTenant("tenant-a", "user-a", TenantRole.TenantOwner)),
                    cancellationToken)
                .ConfigureAwait(true);
            HttpResponseMessage configured = await host.Client
                .PostAsJsonAsync(
                    FoldersWorkersModule.TenantEventsRoute,
                    Envelope("01J00000000000000000001003", 3, new TenantConfigurationSet("tenant-a", "folders.audit.mode", "sentinel-secret-value")),
                    cancellationToken)
                .ConfigureAwait(true);

            created.StatusCode.ShouldBe(HttpStatusCode.OK);
            added.StatusCode.ShouldBe(HttpStatusCode.OK);
            configured.StatusCode.ShouldBe(HttpStatusCode.OK);

            FolderTenantAccessProjection? projection = await host.Store.GetAsync("tenant-a", cancellationToken).ConfigureAwait(true);

            projection.ShouldNotBeNull();
            projection.Enabled.ShouldBeTrue();
            projection.Principals["user-a"].Role.ShouldBe(nameof(TenantRole.TenantOwner));
            projection.ConfigurationKeys.ShouldContain("folders.audit.mode");
            projection.ProcessedMessages.Values
                .Select(static evidence => evidence.PayloadFingerprint)
                .ShouldNotContain("sentinel-secret-value");
        }
        finally
        {
            await host.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExhaustedConditionalWritesFailTheCallbackAndKeepTheSameRevocationRetryable(bool disableTenant)
    {
        const int attempts = 3;
        const string key = "projection:folders:tenant-access:tenant-a";
        CancellationToken token = TestContext.Current.CancellationToken;
        WorkerRouteReadModelStore writes = new();
        WorkerTestHost host = await StartWorkerHostAsync(writes).ConfigureAwait(true);
        await using var lifetime = host.ConfigureAwait(true);
        var revocation = disableTenant
            ? Envelope("01J00000000000000000001003", 3, new TenantDisabled("tenant-a", Now))
            : Envelope("01J00000000000000000001003", 3, new UserRemovedFromTenant("tenant-a", "user-a"));

        await DeliverAsync(Envelope("01J00000000000000000001001", 1, new TenantCreated("tenant-a", "Tenant A", null, Now)), HttpStatusCode.OK);
        await DeliverAsync(Envelope("01J00000000000000000001002", 2, new UserAddedToTenant("tenant-a", "user-a", TenantRole.TenantOwner)), HttpStatusCode.OK);
        var initial = await writes.GetAsync<FolderTenantAccessProjection>("statestore", key, token);
        initial.Value.ShouldNotBeNull().Watermark.ShouldBe(2);

        writes.ForcedWriteConflicts = attempts;
        await DeliverAsync(revocation, HttpStatusCode.InternalServerError);
        writes.ForcedWriteConflicts.ShouldBe(0);
        var unchanged = await writes.GetAsync<FolderTenantAccessProjection>("statestore", key, token);
        unchanged.ETag.ShouldBe(initial.ETag);
        unchanged.Value.ShouldNotBeNull().Enabled.ShouldBeTrue();
        unchanged.Value.Watermark.ShouldBe(2);
        unchanged.Value.Principals.ShouldContainKey("user-a");
        unchanged.Value.ProcessedMessages.ShouldNotContainKey(revocation.MessageId);

        await DeliverAsync(revocation, HttpStatusCode.OK);
        var applied = await writes.GetAsync<FolderTenantAccessProjection>("statestore", key, token);
        applied.ETag.ShouldNotBe(initial.ETag);
        applied.Value.ShouldNotBeNull().Watermark.ShouldBe(3);
        applied.Value.ProcessedMessages.ShouldContainKey(revocation.MessageId);
        applied.Value.Enabled.ShouldBe(!disableTenant);
        applied.Value.Principals.ContainsKey("user-a").ShouldBe(disableTenant);

        async Task DeliverAsync(EventStoreDomainEventEnvelope envelope, HttpStatusCode expected)
        {
            using HttpResponseMessage response = await host.Client.PostAsJsonAsync(FoldersWorkersModule.TenantEventsRoute,
                envelope, token).ConfigureAwait(false);
            response.StatusCode.ShouldBe(expected);
        }
    }

    [Fact]
    public void TenantAccessConcurrencyExceptionMatchesNoEffectDeliveryContract()
    {
#if HEXALITH_EVENTSTORE_NO_EFFECT_EXCEPTION
        typeof(IEventStoreNoEffectDeliveryException).IsAssignableFrom(typeof(TenantAccessConcurrencyException)).ShouldBeTrue();
        typeof(IEventStoreNoEffectDeliveryException).IsAssignableFrom(typeof(TenantAccessTransientPersistenceException)).ShouldBeFalse();
#else
        typeof(TenantAccessConcurrencyException).BaseType.ShouldBe(typeof(Exception));
#endif
    }

#if HEXALITH_EVENTSTORE_NO_EFFECT_EXCEPTION
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AmbiguousWriteFollowedByConditionalConflictsKeepsRevocationMarkerOwned(bool timeout)
    {
        const string key = "projection:folders:tenant-access:tenant-a";
        CancellationToken token = TestContext.Current.CancellationToken;
        WorkerRouteReadModelStore writes = new();
        WorkerTestHost host = await StartWorkerHostAsync(writes).ConfigureAwait(true);
        await using var lifetime = host.ConfigureAwait(true);

        await DeliverAsync(Envelope("01J00000000000000000001001", 1, new TenantCreated("tenant-a", "Tenant A", null, Now)), HttpStatusCode.OK);
        await DeliverAsync(Envelope("01J00000000000000000001002", 2, new UserAddedToTenant("tenant-a", "user-a", TenantRole.TenantOwner)), HttpStatusCode.OK);
        var initial = await writes.GetAsync<FolderTenantAccessProjection>("statestore", key, token);
        initial.Value.ShouldNotBeNull().Watermark.ShouldBe(2);

        var revocation = Envelope("01J00000000000000000001003", 3, new UserRemovedFromTenant("tenant-a", "user-a"));
        writes.NextConditionalWriteFailure = timeout
            ? new TimeoutException()
            : new TenantAccessTransientPersistenceException("tenant-a");
        writes.ForcedWriteConflicts = 2;
        await DeliverAsync(revocation, HttpStatusCode.InternalServerError);
        writes.NextConditionalWriteFailure.ShouldBeNull();
        writes.ForcedWriteConflicts.ShouldBe(0);

        await DeliverAsync(revocation, HttpStatusCode.InternalServerError);
        var unchanged = await writes.GetAsync<FolderTenantAccessProjection>("statestore", key, token);
        unchanged.ETag.ShouldBe(initial.ETag);
        unchanged.Value.ShouldNotBeNull().Watermark.ShouldBe(2);
        unchanged.Value.Principals.ShouldContainKey("user-a");
        unchanged.Value.ProcessedMessages.ShouldNotContainKey(revocation.MessageId);

        async Task DeliverAsync(EventStoreDomainEventEnvelope envelope, HttpStatusCode expected)
        {
            using HttpResponseMessage response = await host.Client.PostAsJsonAsync(FoldersWorkersModule.TenantEventsRoute,
                envelope, token).ConfigureAwait(false);
            response.StatusCode.ShouldBe(expected);
        }
    }
#endif

    [Fact]
    public async Task PreRegisteredHexalithTenantsStillOrdersFoldersHandlerFirstAndKeepsRevocationRetryable()
    {
        const int attempts = 3;
        const string key = "projection:folders:tenant-access:tenant-a";
        CancellationToken token = TestContext.Current.CancellationToken;
        WorkerRouteReadModelStore writes = new();
        WorkerTestHost host = await StartWorkerHostAsync(writes, registerTenantsFirst: true).ConfigureAwait(true);
        await using var lifetime = host.ConfigureAwait(true);

        // Verify FoldersTenantEventHandler is ordered first in both Workers (live host) and Server when AddHexalithTenants ran earlier.
        host.App.Services.GetServices<IEventStoreDomainEventHandler<UserRemovedFromTenant>>()
            .First().ShouldBeOfType<WorkerTenantEventHandler>();
        ServiceCollection serverServices = CreateServiceCollection();
        serverServices.AddHexalithTenants(options =>
        {
            options.PubSubName = FoldersServerModule.TenantEventsPubSubName;
            options.TopicName = FoldersServerModule.TenantEventsTopicName;
            options.SubscriptionRoute = FoldersServerModule.TenantEventsRoute;
        });
        serverServices.AddFoldersServer();
        using ServiceProvider serverProvider = serverServices.BuildServiceProvider();
        serverProvider.GetServices<IEventStoreDomainEventHandler<UserRemovedFromTenant>>()
            .First().ShouldBeOfType<ServerTenantEventHandler>();

        var revocation = Envelope("01J00000000000000000001099", 3, new UserRemovedFromTenant("tenant-a", "user-a"));
        await DeliverAsync(Envelope("01J00000000000000000001097", 1, new TenantCreated("tenant-a", "Tenant A", null, Now)), HttpStatusCode.OK);
        await DeliverAsync(Envelope("01J00000000000000000001098", 2, new UserAddedToTenant("tenant-a", "user-a", TenantRole.TenantOwner)), HttpStatusCode.OK);
        var initial = await writes.GetAsync<FolderTenantAccessProjection>("statestore", key, token);
        initial.Value.ShouldNotBeNull().Watermark.ShouldBe(2);

        writes.ForcedWriteConflicts = attempts;
        await DeliverAsync(revocation, HttpStatusCode.InternalServerError);
        writes.ForcedWriteConflicts.ShouldBe(0);
        var unchanged = await writes.GetAsync<FolderTenantAccessProjection>("statestore", key, token);
        unchanged.ETag.ShouldBe(initial.ETag);
        unchanged.Value.ShouldNotBeNull().Principals.ShouldContainKey("user-a");
        unchanged.Value.ProcessedMessages.ShouldNotContainKey(revocation.MessageId);

        await DeliverAsync(revocation, HttpStatusCode.OK);
        var applied = await writes.GetAsync<FolderTenantAccessProjection>("statestore", key, token);
        applied.ETag.ShouldNotBe(initial.ETag);
        applied.Value.ShouldNotBeNull().Watermark.ShouldBe(3);
        applied.Value.ProcessedMessages.ShouldContainKey(revocation.MessageId);
        applied.Value.Principals.ShouldNotContainKey("user-a");

        async Task DeliverAsync(EventStoreDomainEventEnvelope envelope, HttpStatusCode expected)
        {
            using HttpResponseMessage response = await host.Client.PostAsJsonAsync(FoldersWorkersModule.TenantEventsRoute,
                envelope, token).ConfigureAwait(false);
            response.StatusCode.ShouldBe(expected);
        }
    }

    [Fact]
    public async Task TenantSubscriptionEndpointShouldRejectInvalidPayloadWithoutMutatingProjectionOrEchoingPayload()
    {
        WorkerTestHost host = await StartWorkerHostAsync().ConfigureAwait(true);
        try
        {
            EventStoreDomainEventEnvelope envelope = new(
                "01J00000000000000000001010",
                "tenant-a",
                "system",
                typeof(TenantConfigurationSet).FullName!,
                1,
                Now,
                "corr-invalid",
                "json",
                Encoding.UTF8.GetBytes("{\"tenantId\":\"tenant-a\",\"key\":\"folders.audit.mode\",\"value\":\"sentinel-secret-value\""));

            HttpResponseMessage response = await host.Client
                .PostAsJsonAsync(FoldersWorkersModule.TenantEventsRoute, envelope, TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            string responseBody = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

            response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
            responseBody.ShouldNotContain("sentinel-secret-value");
            (await host.Store.GetAsync("tenant-a", TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeNull();
        }
        finally
        {
            await host.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TenantSubscriptionEndpointShouldAcknowledgeUnknownEventTypesWithoutMutatingProjection()
    {
        WorkerTestHost host = await StartWorkerHostAsync().ConfigureAwait(true);
        try
        {
            HttpResponseMessage response = await host.Client
                .PostAsJsonAsync(
                    FoldersWorkersModule.TenantEventsRoute,
                    new EventStoreDomainEventEnvelope(
                        "01J00000000000000000001020",
                        "tenant-a",
                        "system",
                        "Hexalith.Tenants.Contracts.Events.UnrelatedEvent",
                        1,
                        Now,
                        "corr-unknown",
                        "json",
                        "{}"u8.ToArray()),
                    TestContext.Current.CancellationToken)
                .ConfigureAwait(true);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await host.Store.GetAsync("tenant-a", TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeNull();
        }
        finally
        {
            await host.DisposeAsync().ConfigureAwait(true);
        }
    }

    private static async Task ApplyScenarioAsync(WorkerTenantEventHandler handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new TenantCreated("tenant-a", "Tenant A", null, Now), Context(1), cancellationToken).ConfigureAwait(false);
        await handler.HandleAsync(new UserAddedToTenant("tenant-a", "user-a", TenantRole.TenantReader), Context(2), cancellationToken).ConfigureAwait(false);
        await handler.HandleAsync(new UserRoleChanged("tenant-a", "user-a", TenantRole.TenantReader, TenantRole.TenantOwner), Context(3), cancellationToken).ConfigureAwait(false);
        await handler.HandleAsync(new TenantConfigurationSet("tenant-a", "folders.create.enabled", "true"), Context(4), cancellationToken).ConfigureAwait(false);
        await handler.HandleAsync(new TenantConfigurationRemoved("tenant-a", "folders.create.enabled"), Context(5), cancellationToken).ConfigureAwait(false);
    }

    private static async Task ApplyScenarioAsync(ServerTenantEventHandler handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new TenantCreated("tenant-a", "Tenant A", null, Now), Context(1), cancellationToken).ConfigureAwait(false);
        await handler.HandleAsync(new UserAddedToTenant("tenant-a", "user-a", TenantRole.TenantReader), Context(2), cancellationToken).ConfigureAwait(false);
        await handler.HandleAsync(new UserRoleChanged("tenant-a", "user-a", TenantRole.TenantReader, TenantRole.TenantOwner), Context(3), cancellationToken).ConfigureAwait(false);
        await handler.HandleAsync(new TenantConfigurationSet("tenant-a", "folders.create.enabled", "true"), Context(4), cancellationToken).ConfigureAwait(false);
        await handler.HandleAsync(new TenantConfigurationRemoved("tenant-a", "folders.create.enabled"), Context(5), cancellationToken).ConfigureAwait(false);
    }

    private static WorkerTenantEventHandler CreateWorkerHandler(
        IFolderTenantAccessProjectionStore store,
        FoldersTenantEventProjectionWriter writer = FoldersTenantEventProjectionWriter.Workers)
        => new(
            new FolderTenantAccessHandler(store, new FixedUtcClock(Now.AddMinutes(1)), new TenantAccessOptions()),
            new FoldersTenantAccessEventMapper(),
            Options.Create(new FoldersTenantEventOptions { ProjectionWriter = writer }));

    private static ServerTenantEventHandler CreateServerHandler(
        IFolderTenantAccessProjectionStore store,
        FoldersTenantEventProjectionWriter writer)
        => new(
            new FolderTenantAccessHandler(store, new FixedUtcClock(Now.AddMinutes(1)), new TenantAccessOptions()),
            new FoldersTenantAccessEventMapper(),
            Options.Create(new FoldersTenantEventOptions { ProjectionWriter = writer }));

    private static EventStoreDomainEventContext Context(long sequence, string tenantId = "tenant-a")
        => new("system", tenantId, $"01J00000000000000000000{sequence:D3}", sequence, Now, $"corr-{sequence}");

    private static ServiceCollection CreateServiceCollection()
    {
        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        IHostEnvironment environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(Environments.Development);
        services.AddSingleton(environment);
        services.AddLogging();
        return services;
    }

    private static EventStoreDomainEventEnvelope Envelope<TEvent>(string messageId, long sequenceNumber, TEvent @event)
        => new(
            messageId,
            "tenant-a",
            "system",
            typeof(TEvent).FullName!,
            sequenceNumber,
            Now,
            $"corr-{sequenceNumber}",
            "json",
            JsonSerializer.SerializeToUtf8Bytes(@event));

    private static async Task<WorkerTestHost> StartWorkerHostAsync(IReadModelStore? readModels = null, bool registerTenantsFirst = false)
    {
        IFolderTenantAccessProjectionStore store = readModels is null
            ? new InMemoryFolderTenantAccessProjectionStore()
            : new EventStoreFolderTenantAccessProjectionStore(readModels);
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Microsoft.Extensions.Hosting.Environments.Development,
        });
        builder.Configuration["urls"] = "http://127.0.0.1:0";
        builder.Configuration[Hexalith.EventStore.ServiceDefaults.Authentication.DaprAppChannelToken.ConfigurationKey]
            = "test-sidecar-token";
        if (registerTenantsFirst)
        {
            builder.Services.AddHexalithTenants(options =>
            {
                options.PubSubName = FoldersWorkersModule.TenantEventsPubSubName;
                options.TopicName = FoldersWorkersModule.TenantEventsTopicName;
                options.SubscriptionRoute = FoldersWorkersModule.TenantEventsRoute;
            });
        }

        builder.Services.AddFoldersTenantEventWorkers();
        builder.Services.RemoveAll<IUtcClock>();
        builder.Services.AddSingleton<IUtcClock>(new FixedUtcClock(Now.AddMinutes(1)));
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore>(store);

        WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseCloudEvents();
        app.MapSubscribeHandler();
        app.MapFoldersTenantEventWorkerEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

        HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };
        client.DefaultRequestHeaders.Add(Hexalith.EventStore.ServiceDefaults.Authentication.DaprAppChannelToken.HeaderName,
            "test-sidecar-token");
        return new WorkerTestHost(
            app,
            client,
            store);
    }

    private sealed record WorkerTestHost(
        WebApplication App,
        HttpClient Client,
        IFolderTenantAccessProjectionStore Store) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            await App.DisposeAsync().ConfigureAwait(true);
        }
    }
}
