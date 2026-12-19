using Hexalith.Folders.Ingress;
using Dapr;
using Hexalith.EventStore.Client.Registration;
using Hexalith.EventStore.Client.Subscriptions;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.Folders;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Contracts;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Projections.SemanticIndexing;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Providers.RateLimiting;
using Hexalith.Folders.Workers.RepositoryProvisioning;
using Hexalith.Folders.Workers.SemanticIndexing;
using Hexalith.Folders.Workers.Tenants.TenantEventHandlers;
using Hexalith.Tenants.Client.Registration;
using Hexalith.Tenants.Contracts.Events;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexalith.Folders.Workers;

public static partial class FoldersWorkersModule
{
    public const string AppId = FoldersTenantEventSubscription.AppId;

    public const string TenantEventsRoute = FoldersTenantEventSubscription.Route;

    public const string TenantEventsPubSubName = FoldersTenantEventSubscription.PubSubName;

    public const string TenantEventsTopicName = FoldersTenantEventSubscription.TopicName;

    public static string Name => $"{FoldersContractMetadata.ModuleName}.Workers";

    public static string Description => $"{Name} tenant-event worker";

    public static IServiceCollection AddFoldersTenantEventWorkers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddDaprClient();
        services.AddAuthentication().AddEventStoreSidecarChannelScheme();
        services.AddEventStoreWorkloadPolicies(EventStoreWorkloadAuthenticationDefaults.WorkloadScheme, []);
        services.AddFoldersSemanticIndexingWorkers();

        // AddFoldersTenantAccess already binds and validate-on-start's FoldersTenantEventOptions; do not rebind here.
        services.AddFoldersTenantAccess();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<EventStoreDomainEventsOptions>, FoldersTenantEventSubscriptionOptionsValidator>());
        services.AddFoldersTenantEventProjection();
        services.AddHexalithTenants(options =>
        {
            options.PubSubName = TenantEventsPubSubName;
            options.TopicName = TenantEventsTopicName;
            options.SubscriptionRoute = TenantEventsRoute;
        });
        services.AddOptions<EventStoreDomainEventsOptions>()
            .Configure<IConfiguration>((options, configuration) =>
                options.PubSubName = SubscriptionPubSubName(configuration))
            .ValidateOnStart();
        services.AddFoldersRepositoryProvisioningWorkers();

        return services;
    }

    public static IServiceCollection AddFoldersSemanticIndexingWorkers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddDaprClient();
        services.AddFoldersSemanticIndexingBridge();
        services.AddFoldersOperationalStatusPersistence();
        services.AddFoldersProviderBindingPersistence();
        services.TryAddTransient<FoldersProviderBindingEventProcessor>();
        services.TryAddTransient<FoldersOperationalStatusEventProcessor>();

        // The fail-closed policy evaluator gates indexing on tenant-access and folder ACL/action freshness, so the
        // authorization projections must be resolvable even when this registration is used standalone.
        services.AddFoldersLayeredAuthorization();
        services.AddEventStoreReadModelStore();
        services.AddEventStoreGatewayNativeSourceMetadataReader("folders");
        services.AddEventStoreGatewayNativeSourceScanner("folders");
        services.TryAddSingleton<IOrganizationStreamSequenceReader, DaprOrganizationStreamSequenceReader>();
        services.RemoveAll<IEffectivePermissionsReadModel>();
        services.TryAddSingleton<EventStoreOrganizationEffectivePermissionsReadModel>();
        services.TryAddSingleton<EventStoreFolderEffectivePermissionsReadModel>();
        services.TryAddSingleton<IEffectivePermissionsReadModel>(static sp =>
            sp.GetRequiredService<EventStoreFolderEffectivePermissionsReadModel>());
        services.TryAddSingleton<IFolderAclReadModel>(static sp =>
            sp.GetRequiredService<EventStoreFolderEffectivePermissionsReadModel>());
        services.TryAddTransient<FoldersOrganizationAclEventProcessor>();
        services.TryAddTransient<FoldersFolderPermissionEventProcessor>();
        services.RemoveAll<ISemanticIndexingBridgeReadModel>();
        services.RemoveAll<ISemanticIndexingBridgeWriter>();
        services.TryAddSingleton<EventStoreSemanticIndexingBridgeStore>();
        services.TryAddSingleton<ISemanticIndexingBridgeReadModel>(static sp => sp.GetRequiredService<EventStoreSemanticIndexingBridgeStore>());
        services.TryAddSingleton<ISemanticIndexingBridgeWriter>(static sp => sp.GetRequiredService<EventStoreSemanticIndexingBridgeStore>());
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ISemanticIndexingPolicyEvaluator, FailClosedSemanticIndexingPolicyEvaluator>();
        services.TryAddSingleton<ISemanticIndexingContentMaterializer, MetadataDerivedSemanticIndexingContentMaterializer>();
        services.TryAddTransient<ISemanticIndexingPort, MemoriesSemanticIndexingPort>();
        services.TryAddTransient<SemanticIndexingProcessManager>();
        services.TryAddTransient<FoldersSemanticIndexingEventProcessor>();

        return services;
    }

    public static IServiceCollection AddFoldersRepositoryProvisioningWorkers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddFoldersProviderReadiness();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IConfidentialOperationCapabilityClassifier, ProviderConfidentialCapabilityCatalog>();
        services.TryAddSingleton<IConfidentialOperationPolicySource, WorkersConfidentialOperationPolicySource>();
        services.TryAddSingleton(static sp => new RepositoryProvisioningProcessManager(
            sp.GetRequiredService<IFolderRepository>(),
            sp.GetRequiredService<IProviderCapabilityResolver>(),
            sp.GetService<TimeProvider>(),
            sp.GetService<IConfidentialOperationPolicySource>(),
            sp.GetService<IConfidentialOperationCapabilityClassifier>())
        {
            RateLimiter = sp.GetRequiredService<IProviderRateLimiter>(),
            Observations = sp.GetService<Observability.ReadinessObservations>(),
        });

        return services;
    }

    public static IEndpointRouteBuilder MapFoldersTenantEventWorkerEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/", () => Description).RequireEventStoreChannel();
        endpoints.MapFoldersTenantEvents();
        endpoints.MapFoldersSemanticIndexingEvents();
        endpoints.MapFolderPermissionMaintenance();

        return endpoints;
    }

    private static IEndpointRouteBuilder MapFoldersTenantEvents(this IEndpointRouteBuilder endpoints)
    {
        EventStoreDomainEventsOptions options = endpoints.ServiceProvider
            .GetRequiredService<IOptions<EventStoreDomainEventsOptions>>().Value;

        _ = endpoints.MapPost(options.SubscriptionRoute, async (
            EventStoreDomainEventEnvelope envelope,
            EventStoreDomainEventProcessor processor,
            CancellationToken cancellationToken) =>
        {
            EventStoreDomainEventProcessingResult result = await processor
                .ProcessAsync(envelope, cancellationToken)
                .ConfigureAwait(false);

            return result switch
            {
                EventStoreDomainEventProcessingResult.Processed => Results.Ok(),
                EventStoreDomainEventProcessingResult.Duplicate => Results.Ok(),
                EventStoreDomainEventProcessingResult.SkippedUnknownEventType => Results.Ok(),
                EventStoreDomainEventProcessingResult.SkippedNoHandlers => Results.Ok(),
                EventStoreDomainEventProcessingResult.SkippedAggregateMismatch => Results.Ok(),

                // Tenant-access projection payload failures must be retryable. The processor releases
                // the message claim for this result, and the response body stays metadata-only.
                EventStoreDomainEventProcessingResult.FailedInvalidPayload => Results.Problem(statusCode: StatusCodes.Status500InternalServerError),
                _ => Results.Problem(statusCode: StatusCodes.Status500InternalServerError),
            };
        }).WithMetadata(new FoldersSubscription(options.TopicName)).WithTopic(new TopicOptions
        {
            PubsubName = options.PubSubName,
            Name = options.TopicName,
            DeadLetterTopic = "deadletter.tenants.events",
        })
            .RequireEventStoreChannel();

        return endpoints;
    }

    private static IEndpointRouteBuilder MapFoldersSemanticIndexingEvents(this IEndpointRouteBuilder endpoints)
    {
        _ = endpoints.MapPost(FoldersSemanticIndexingDefaults.DomainEventsRoute, async (
            Hexalith.EventStore.Client.Subscriptions.EventStoreDomainEventEnvelope envelope,
            FoldersSemanticIndexingEventProcessor processor,
            FoldersOrganizationAclEventProcessor organizationProcessor,
            FoldersFolderPermissionEventProcessor folderPermissionProcessor,
            FoldersOperationalStatusEventProcessor operationalStatusProcessor,
            FoldersProviderBindingEventProcessor providerBindingProcessor,
            TimeProvider timeProvider,
            ILoggerFactory loggerFactory,
            CancellationToken cancellationToken) =>
        {
            string stage = "provider_binding";
            try
            {
                await PermissionProjectionDelivery.ApplyAsync(async token =>
                {
                    await providerBindingProcessor.ProcessAsync(envelope, token).ConfigureAwait(false);
                    stage = "organization_acl";
                    await organizationProcessor.ProcessAsync(envelope, token).ConfigureAwait(false);
                    stage = "folder_permission";
                    await folderPermissionProcessor.ProcessAsync(envelope, token).ConfigureAwait(false);
                }, cancellationToken, timeProvider).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception failure)
            {
                PermissionProjectionFailure(loggerFactory.CreateLogger(typeof(FoldersWorkersModule)),
                    stage + "_failed", stage,
                    failure.GetType().FullName ?? failure.GetType().Name);
                return Results.Problem(statusCode: StatusCodes.Status500InternalServerError);
            }

            bool operationalFailed = false;
            try
            {
                await operationalStatusProcessor.ProcessAsync(envelope, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception failure)
            {
                operationalFailed = true;
                PermissionProjectionFailure(loggerFactory.CreateLogger(typeof(FoldersWorkersModule)),
                    "operational_status_failed", "operational_status",
                    failure.GetType().FullName ?? failure.GetType().Name);
            }

            FoldersSemanticIndexingEventProcessingResult result;
            try
            {
                result = await processor.ProcessAsync(envelope, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception failure)
            {
                PermissionProjectionFailure(loggerFactory.CreateLogger(typeof(FoldersWorkersModule)),
                    "semantic_indexing_failed", "semantic_indexing",
                    failure.GetType().FullName ?? failure.GetType().Name);
                return Results.Problem(statusCode: StatusCodes.Status500InternalServerError);
            }
            if (operationalFailed) return Results.Problem(statusCode: StatusCodes.Status500InternalServerError);
            return result switch
            {
                FoldersSemanticIndexingEventProcessingResult.Processed => Results.Ok(),
                FoldersSemanticIndexingEventProcessingResult.SkippedUnknownEventType => Results.Ok(),

                // Permission projection rejects malformed retained folder payloads above with a retryable
                // 500. Only a semantic-only payload failure that passed that gate is acknowledged here.
                FoldersSemanticIndexingEventProcessingResult.FailedInvalidPayload => Results.Ok(),
                _ => Results.Problem(statusCode: StatusCodes.Status500InternalServerError),
            };
        }).WithMetadata(new FoldersSubscription(FoldersSemanticIndexingDefaults.DomainEventsTopicName)).WithTopic(new TopicOptions
        {
            PubsubName = SubscriptionPubSubName(endpoints.ServiceProvider.GetRequiredService<IConfiguration>()),
            Name = FoldersSemanticIndexingDefaults.DomainEventsTopicName,
            DeadLetterTopic = "deadletter.folders.events",
        })
            .RequireEventStoreChannel();

        return endpoints;
    }

    [LoggerMessage(
        EventId = 1201,
        Level = LogLevel.Warning,
        Message = "Folder event delivery failed category={Category} stage={Stage} failure_type={FailureType}")]
    private static partial void PermissionProjectionFailure(ILogger logger, string category, string stage, string failureType);

    private static IServiceCollection AddFoldersTenantEventProjection(this IServiceCollection services)
    {
        services.TryAddSingleton<FoldersTenantEventHandler>();
        RegisterFirstTenantEventHandler<TenantCreated>(services);
        RegisterFirstTenantEventHandler<TenantUpdated>(services);
        RegisterFirstTenantEventHandler<TenantDisabled>(services);
        RegisterFirstTenantEventHandler<TenantEnabled>(services);
        RegisterFirstTenantEventHandler<UserAddedToTenant>(services);
        RegisterFirstTenantEventHandler<UserRemovedFromTenant>(services);
        RegisterFirstTenantEventHandler<UserRoleChanged>(services);
        RegisterFirstTenantEventHandler<TenantConfigurationSet>(services);
        RegisterFirstTenantEventHandler<TenantConfigurationRemoved>(services);
        return services;
    }

    private static void RegisterFirstTenantEventHandler<TEvent>(IServiceCollection services)
        where TEvent : Hexalith.EventStore.Contracts.Events.IEventPayload
    {
        Type serviceType = typeof(IEventStoreDomainEventHandler<TEvent>);
        Type implementationType = typeof(FoldersTenantEventHandler);
        int firstServiceIndex = -1;
        for (int index = 0; index < services.Count; index++)
        {
            ServiceDescriptor descriptor = services[index];
            if (descriptor.ServiceType != serviceType)
            {
                continue;
            }

            if (firstServiceIndex < 0)
            {
                firstServiceIndex = index;
            }

            if (descriptor.ImplementationType == implementationType)
            {
                return;
            }
        }

        ServiceDescriptor foldersDescriptor = ServiceDescriptor.Singleton(serviceType, implementationType);
        if (firstServiceIndex >= 0)
        {
            services.Insert(firstServiceIndex, foldersDescriptor);
        }
        else
        {
            services.Add(foldersDescriptor);
        }
    }

    /// <summary>Resolves the inbound component; validation limits the shared fallback to Development.</summary>
    internal static string SubscriptionPubSubName(IConfiguration configuration)
        => string.IsNullOrWhiteSpace(configuration["Folders:Workers:PubSubName"])
            ? TenantEventsPubSubName : configuration["Folders:Workers:PubSubName"]!;
}
