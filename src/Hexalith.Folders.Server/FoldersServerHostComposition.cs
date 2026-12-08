using System.Text.Json;

using Dapr;

using Hexalith.EventStore.ServiceDefaults.Routing;
using Hexalith.EventStore.DomainService;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.EventStoreExtensions.Confidentiality;
using Hexalith.Folders.Server.Authentication;
using Hexalith.Folders.Server.Provisioning;
using Hexalith.Folders.ServiceDefaults;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.EventStore.Client.Registration;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Observability;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hexalith.Folders.Server;

/// <summary>Composes the Folders server host: its services and its request pipeline.</summary>
public static class FoldersServerHostComposition
{
    private const string CloudEventPubSubNameHeader = "Cloudevent.pubsubname";
    /// <summary>Registers the Folders server host services and validates the API routing mode.</summary>
    /// <param name="builder">The web application builder.</param>
    /// <returns>The validated API routing mode.</returns>
    /// <exception cref="InvalidOperationException">The API routing mode setting is empty or unknown.</exception>
    public static FoldersApiRoutingMode AddFoldersServerHost(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        string? confidentialKeysFile = builder.Configuration["Folders:Confidentiality:KeyConfigFilePath"];
        if (!string.IsNullOrWhiteSpace(confidentialKeysFile))
        {
            builder.Configuration.AddJsonFile(confidentialKeysFile, optional: false, reloadOnChange: true);
        }

        // Preserve live ConfigurationManager reload watchers if downstream registration helpers inspect IConfiguration.
        builder.Services.AddSingleton<IConfiguration>(builder.Configuration);

        // Validate before any registration so an invalid mode fails host startup.
        FoldersApiRoutingMode mode = FoldersApiRouting.ResolveMode(builder.Configuration);

        builder.Services.AddFoldersServer();
        if (!builder.Environment.IsDevelopment())
        {
            builder.Services.AddDaprEventStoreDomainEventMarkerStore();
        }

        builder.Services.AddFoldersProvisioning();
        builder.Services.AddFoldersGatewayQueryHandlers();
        builder.AddEventStoreDomainService(typeof(FoldersModule).Assembly);
        // The SDK owns exporters, HTTP instrumentation and Dapr-partitioned resilience.
        // Enroll only Folders' module signals and monitored readiness into those defaults.
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(FolderTelemetryNames.ServiceName))
            .WithMetrics(metrics => metrics.AddMeter(FolderTelemetryNames.MeterName))
            .WithTracing(tracing => tracing.AddSource(FolderTelemetryNames.ActivitySourceName));
        builder.Services.TryAddSingleton<IReadinessSnapshotSource, HealthyReadinessSnapshotSource>();
        builder.Services.AddHealthChecks()
            .AddCheck<MonitoredSnapshotReadinessCheck>("monitored-snapshots", tags: [Hexalith.Folders.ServiceDefaults.Extensions.ReadinessTag]);
        builder.Services.AddFoldersOperationalStatusPersistence();
        builder.Services.AddEventStoreReadModelStore();
        builder.Services.RemoveAll<IConfidentialAliasStore>();
        builder.Services.AddSingleton<IConfidentialAliasStore>(static sp => new EventStoreConfidentialAliasStore(
            sp.GetRequiredService<Hexalith.EventStore.Client.Projections.IReadModelStore>(),
            sp.GetService<ILogger<EventStoreConfidentialAliasStore>>()));
        builder.Services.AddOptions<FoldersProviderBindingOptions>().BindConfiguration(FoldersProviderBindingOptions.SectionName);
        builder.Services.AddFoldersDaprProviderCredentialResolution();
        builder.Services.AddFoldersProviderBindingPersistence();
        builder.Services.AddTransient<FoldersGatewayHumanBearerHandler>();
        builder.Services.AddEventStoreGatewayClient()
            .ConfigureHttpClient(client => client.BaseAddress = new Uri(
                builder.Configuration["EventStore:Gateway:BaseAddress"] ?? "http://eventstore"))
            .AddHttpMessageHandler<FoldersGatewayHumanBearerHandler>();
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore, EventStoreFolderTenantAccessProjectionStore>();
        builder.Services.RemoveAll<IEffectivePermissionsReadModel>();
        builder.Services.AddSingleton<EventStoreOrganizationEffectivePermissionsReadModel>();
        builder.Services.AddSingleton<EventStoreFolderEffectivePermissionsReadModel>();
        builder.Services.AddSingleton<IEffectivePermissionsReadModel>(static sp =>
            sp.GetRequiredService<EventStoreFolderEffectivePermissionsReadModel>());
        builder.Services.AddSingleton<IFolderAclReadModel>(static sp =>
            sp.GetRequiredService<EventStoreFolderEffectivePermissionsReadModel>());
        builder.Services.AddFoldersProductionAuthentication(builder.Configuration, builder.Environment);
        builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationMiddlewareResultHandler,
            FoldersHumanAuthorizationResultHandler>();
        builder.Services.AddSingleton<HumanAuthorityReceiptVerifier>();
        builder.Services.RemoveAll<IEventStoreAuthorizationValidator>();
        builder.Services.AddSingleton<IEventStoreAuthorizationValidator, VerifiedReceiptEventStoreAuthorizationValidator>();

        // This host is the EventStore domain-service target in every environment. It must
        // fold actor-supplied state and return events; an in-memory writer would acknowledge
        // commands without creating a durable EventStore stream during local development.
        builder.Services.RemoveAll<IFolderRepository>();
        builder.Services.RemoveAll<IOrganizationProviderBindingRepository>();
        builder.Services.RemoveAll<IOrganizationAclRepository>();
        builder.Services.AddScoped<IFolderRepository, ActorFoldedFolderRepository>();
        builder.Services.AddScoped<ActorFoldedOrganizationProviderBindingRepository>();
        builder.Services.AddScoped<IOrganizationProviderBindingRepository>(static sp =>
            sp.GetRequiredService<ActorFoldedOrganizationProviderBindingRepository>());
        builder.Services.AddScoped<IOrganizationAclRepository>(static sp =>
            sp.GetRequiredService<ActorFoldedOrganizationProviderBindingRepository>());
        builder.Services.AddOrganizationAclTenantGate();

        builder.Services.AddSingleton(new LegacyProjectionCatalogRegistration(
            FoldersRuntimeCatalogDeclarations.Routes.Where(route => route.Kind == "projection").ToArray()));
        builder.Services.AddEventStoreDevelopmentDomainCatalog(builder.Configuration,
            typeof(FoldersRuntimeCatalogDeclarations).Assembly);
        builder.AddFoldersDevelopmentOwnerMetadata();
        builder.Services.AddHostedService<FolderRepositoryStartupAssertion>();

        // Validate scoped service lifetimes at build time so a missing or misconfigured DI
        // registration (e.g., a forgotten ILayeredFolderAuthorizationResultAccessor or a captive
        // dependency) fails at host startup rather than on the first request.
        builder.Host.UseDefaultServiceProvider(static options =>
        {
            options.ValidateOnBuild = true;
            options.ValidateScopes = true;
        });

        return mode;
    }

    /// <summary>Composes the Folders server request pipeline for the configured API routing mode.</summary>
    /// <param name="app">The built web application.</param>
    /// <returns>The same application.</returns>
    /// <exception cref="InvalidOperationException">The API routing mode is invalid or the receipt verifier is unavailable.</exception>
    public static WebApplication UseFoldersServerPipeline(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // Production must never map callbacks using the receipt-optional test composition.
        _ = app.Services.GetRequiredService<HumanAuthorityReceiptVerifier>();

        FoldersApiRoutingMode mode = FoldersApiRouting.ResolveMode(app.Configuration);

        // Dapr's CloudEvents middleware never forwards pubsubname as a header, so forward it
        // from the structured CloudEvent JSON body first for MapEventStoreDomainEvents() checks.
        app.Use(ForwardCloudEventPubSubNameAsync);
        app.UseCloudEvents(new CloudEventsMiddlewareOptions
        {
            ForwardCloudEventPropertiesAsHeaders = true,
            IncludedCloudEventPropertiesAsHeaders = ["id", "source", "topic", "pubsubname", "type", "specversion"],
        });
        app.UseAuthentication();
        app.UseFoldersApiRouteTelemetry();
        if (mode != FoldersApiRoutingMode.V1Only)
        {
            // The seam rewrites /api/v2 requests onto their v1 handlers, so it must run before routing
            // selects an endpoint. V1Only keeps the implicit routing position unchanged.
            app.UsePd10V2CandidateCompatibilitySeam();
            app.UseRouting();
            if (mode == FoldersApiRoutingMode.V2Only)
            {
                app.UsePd10HistoricalRouteRetirement();
            }
        }

        app.UseEventStoreHttpHostSecurity();
        app.UseAuthorization();
        if (mode != FoldersApiRoutingMode.V2Only)
        {
            app.UseHistoricalMutationAuthorization();
        }
        if (!app.Configuration.GetValue<bool>("Dapr:DeclarativeSubscriptions"))
        {
            app.MapSubscribeHandler().RequireEventStoreSidecarChannel();
        }
        app.MapFoldersServerEndpoints();
        app.MapFoldersProvisioning();
        app.MapEventStoreDomainProjectionEndpoints();
        app.MapEventStoreDomainProjectionMetadataEndpoint();
        app.MapEventStoreRouteCatalog();
        app.UseEventStoreDevelopmentDomainCatalog();

        return app;
    }

    private static async Task ForwardCloudEventPubSubNameAsync(HttpContext context, RequestDelegate next)
    {
        HttpRequest request = context.Request;
        if (HttpMethods.IsPost(request.Method)
            && request.ContentType?.StartsWith("application/cloudevents+json", StringComparison.OrdinalIgnoreCase) == true)
        {
            _ = request.Headers.Remove(CloudEventPubSubNameHeader);
            request.EnableBuffering();
            try
            {
                using JsonDocument document = await JsonDocument.ParseAsync(request.Body, cancellationToken: context.RequestAborted)
                    .ConfigureAwait(false);
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty("pubsubname", out JsonElement pubSubName)
                    && pubSubName.ValueKind == JsonValueKind.String)
                {
                    request.Headers[CloudEventPubSubNameHeader] = pubSubName.GetString();
                }
            }
            catch (JsonException)
            {
                // The CloudEvents middleware and the callback reject the malformed body; no header is forwarded.
            }
            finally
            {
                request.Body.Position = 0;
            }
        }

        await next(context).ConfigureAwait(false);
    }
}
