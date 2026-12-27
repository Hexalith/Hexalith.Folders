using Hexalith.Folders.Ingress;
using System.Text.Json;

using Dapr;

using Hexalith.EventStore.ServiceDefaults.Routing;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.Folders.Server.Authorization;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.CredentialFileConfiguration;
using Hexalith.Folders.CredentialFiles;
using Hexalith.Folders.EventStoreExtensions.Confidentiality;
using Hexalith.Folders.Server.Authentication;
using Hexalith.Folders.Server.Provisioning;
using Hexalith.Commons.ServiceDefaults;
using Hexalith.Folders.Readiness;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.EventStore.Client.Registration;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.HostSecurity;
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
public static partial class FoldersServerHostComposition
{
    private const string CloudEventPubSubNameHeader = "Cloudevent.pubsubname";
    private const string ConfidentialKeyConfigFilePathKey = "Folders:Confidentiality:KeyConfigFilePath";
    private const string ConfidentialKeyConfigPermissionPolicyKey = "Folders:Confidentiality:KeyConfigPermissionPolicy";
    private const string ConfidentialKeyReloadLoggerServiceKey = "Folders:Confidentiality:ReloadLogger";

    /// <summary>Registers the Folders server host services and validates the API routing mode.</summary>
    /// <param name="builder">The web application builder.</param>
    /// <returns>The validated API routing mode.</returns>
    /// <exception cref="InvalidOperationException">The API routing mode setting is empty or unknown.</exception>
    public static FoldersApiRoutingMode AddFoldersServerHost(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        CredentialReloadLogger reloadLoggerBox = new();
        builder.Services.AddKeyedSingleton(ConfidentialKeyReloadLoggerServiceKey, reloadLoggerBox);
        LoadConfidentialKeyConfigFile(
            builder.Configuration,
            builder.Configuration,
            logger: null,
            onReloadRejected: reloadLoggerBox.Rejected,
            onNotificationFailed: reloadLoggerBox.NotificationFailed);

        // Preserve live ConfigurationManager reload watchers if downstream registration helpers inspect IConfiguration.
        builder.Services.AddSingleton<IConfiguration>(builder.Configuration);

        // Validate before any registration so an invalid mode fails host startup.
        FoldersApiRoutingMode mode = FoldersApiRouting.ResolveMode(builder.Configuration);

        builder.Services.AddFoldersIngress(
            builder.Configuration,
            actorClaim: "sub",
            isAppChannel: static context => context.Features.Get<IDaprAppChannelConnectionFeature>() is not null);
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
        builder.AddFoldersReadiness(includeSearch: true);
        builder.AddHexalithDefaultHealthChecks(static options =>
        {
            options.RegisterDefaultSelfCheck = false;
            options.ConfigureHealthChecks.Add(healthChecks =>
                healthChecks.AddCheck<MonitoredSnapshotReadinessCheck>(
                    "monitored-snapshots",
                    tags: [options.ReadinessTag]));
        });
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
        builder.ConfigureFoldersDaprAppChannel(requireAppApiToken: false, IsServerCallbackPath);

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

        if (app.Services.GetKeyedService<CredentialReloadLogger>(ConfidentialKeyReloadLoggerServiceKey) is { } reloadLoggerBox
            && app.Services.GetService<ILoggerFactory>() is { } loggerFactory)
        {
            reloadLoggerBox.Attach(loggerFactory.CreateLogger(typeof(FoldersServerHostComposition)));
        }

        // Production must never map callbacks using the receipt-optional test composition.
        _ = app.Services.GetRequiredService<HumanAuthorityReceiptVerifier>();

        FoldersApiRoutingMode mode = FoldersApiRouting.ResolveMode(app.Configuration);

        app.UseFoldersDaprAppChannelBoundary();

        app.UseBearerTransportGuard(mode == FoldersApiRoutingMode.V1Only
            ? null
            : Pd10V2CandidateCompatibilitySeam.RejectInsecureBearerTransportAsync);
        app.UseAuthentication();
        app.UseFoldersApiRouteTelemetry();
        if (mode != FoldersApiRoutingMode.V1Only)
        {
            // The seam rewrites /api/v2 requests onto their v1 handlers, so it must run before routing
            // selects an endpoint. V1Only keeps the implicit routing position unchanged.
            // The candidate seam reads the body and can short-circuit before endpoint routing.
            // Admit authenticated requests before that work. Preserve its anonymous denial path.
            app.UseWhen(static context => Pd10V2CandidateCompatibilitySeam.IsAdmissibleHumanCandidateRequest(context)
                && Pd10V2CandidateCompatibilitySeam.IsCandidatePath(context.Request.Path.Value ?? string.Empty), branch =>
            {
                branch.UseFoldersIngress(RequestBodyLimit, Pd10V2CandidateCompatibilitySeam.DeferInputLimit);
                branch.Use(static (context, next) =>
                {
                    context.Items[typeof(FoldersServerIngressOptions)] = true;
                    return next(context);
                });
            });
            app.UsePd10V2CandidateCompatibilitySeam();
            app.UseRouting();
            if (mode == FoldersApiRoutingMode.V2Only)
            {
                app.UsePd10HistoricalRouteRetirement();
            }
        }

        app.UseEventStoreHttpHostSecurity();
        app.UseAuthorization();
        app.UseWhen(static context => !context.Items.ContainsKey(typeof(FoldersServerIngressOptions)),
            static branch => branch.UseFoldersIngress(RequestBodyLimit));
        // Dapr's CloudEvents middleware never forwards pubsubname as a header, so forward it
        // from the structured CloudEvent JSON body first for MapEventStoreDomainEvents() checks.
        app.Use(ForwardCloudEventPubSubNameAsync);
        app.UseCloudEvents(new CloudEventsMiddlewareOptions
        {
            ForwardCloudEventPropertiesAsHeaders = true,
            IncludedCloudEventPropertiesAsHeaders = ["id", "source", "topic", "pubsubname", "type", "specversion"],
        });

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
        // The Development catalog gateway invokes the SDK admission stages before
        // committing an idempotency record. This callback must never run the processor.
        if (app.Environment.IsDevelopment()
            && !string.IsNullOrWhiteSpace(app.Configuration["EventStore:RouteCatalog:DevelopmentBootstrap:Directory"]))
        {
            app.UseWhen(static context => context.GetEndpoint() is Microsoft.AspNetCore.Routing.RouteEndpoint endpoint
                && endpoint.RoutePattern.RawText == CommandPreAdmissionAuthorizationContract.Route,
                static branch => branch.Use(AuthorizeBeforeAdmissionAsync));
            app.MapEventStoreDomainCommandAuthorization();
        }
        app.UseWhen(static context => context.GetEndpoint() is Microsoft.AspNetCore.Routing.RouteEndpoint endpoint
            && endpoint.RoutePattern.RawText == "/project/v2",
            static branch => branch.Use(OperationalStatusProjectionHandler.ObserveDispatchAsync));
        app.MapEventStoreDomainProjectionEndpoints();
        app.MapEventStoreDomainProjectionMetadataEndpoint();
        app.MapEventStoreRouteCatalog();
        app.UseEventStoreDevelopmentDomainCatalog();

        return app;
    }

    /// <summary>Executes pre-admission command authorization with bounded fail-closed denial responses.</summary>
    /// <param name="context">The incoming pre-admission authorization request.</param>
    /// <param name="next">The downstream SDK pre-admission endpoint delegate.</param>
    /// <returns>The completed pre-admission middleware task.</returns>
    internal static async Task AuthorizeBeforeAdmissionAsync(HttpContext context, RequestDelegate next)
    {
        if (context.RequestServices.GetService<IConfiguration>() is { } configuration
            && FolderProvisioningService.MutationsFrozen(configuration))
        {
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                context.Response.Headers[CommandPreAdmissionAuthorizationContract.DenialHeaderName] =
                    CommandPreAdmissionAuthorizationContract.DenialHeaderValue;
                context.Response.ContentLength = 0;
            }

            return;
        }

        using var scope = context.RequestServices.GetRequiredService<FoldersDomainAdmissionScope>();
        scope.IsPreAdmission = true;
        try
        {
            await next(context).ConfigureAwait(false);
        }
        catch (FoldersDomainAdmissionDeniedException denial) when (!context.Response.HasStarted)
        {
            // The SDK recognizes only a bounded status and its exact denial marker.
            int? status = (denial.DenialResult as IStatusCodeHttpResult)?.StatusCode;
            context.Response.StatusCode = status is 401 or 403 or 404 or 503 ? status.Value : StatusCodes.Status403Forbidden;
            context.Response.Headers[CommandPreAdmissionAuthorizationContract.DenialHeaderName] =
                CommandPreAdmissionAuthorizationContract.DenialHeaderValue;
            context.Response.ContentLength = 0;
        }
    }

    private static int? RequestBodyLimit(HttpRequest request)
    {
        string path = (request.Path.Value ?? string.Empty).TrimEnd('/');
        if (IsServerCallbackPath(path)) return 1_048_576;
        if (path.EndsWith("/files/add", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/files/change", StringComparison.OrdinalIgnoreCase))
        {
            return request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) == true
                ? 1_048_576 : 524_288;
        }

        return null;
    }

    private static bool IsServerCallbackPath(string normalizedPath)
        => EventStoreDomainServiceRoutes.TryGet(normalizedPath, out _)
            || string.Equals(normalizedPath, FoldersServerModule.TenantEventsRoute, StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/folders/events", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, FolderProvisioningContract.LookupPath, StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/" + RouteCatalogEndpointExtensions.ReadbackMethod, StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/internal/routing/catalog/prepare", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/internal/routing/catalog/ready", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/internal/routing/catalog/commit", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/internal/routing/catalog/rollback", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/internal/routing/catalog/reconcile", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/dapr", StringComparison.OrdinalIgnoreCase)
            || normalizedPath.StartsWith("/dapr/", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/actors", StringComparison.OrdinalIgnoreCase)
            || normalizedPath.StartsWith("/actors/", StringComparison.OrdinalIgnoreCase);

    private static async Task ForwardCloudEventPubSubNameAsync(HttpContext context, RequestDelegate next)
    {
        HttpRequest request = context.Request;
        if (HttpMethods.IsPost(request.Method)
            && request.ContentType?.StartsWith("application/cloudevents+json", StringComparison.OrdinalIgnoreCase) == true)
        {
            _ = request.Headers.Remove(CloudEventPubSubNameHeader);
            if (context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature>()?.CanHaveBody == false)
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            // Admission has bounded and rewound the entire CloudEvent.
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

    /// <summary>
    /// Loads the optional mounted confidential key configuration file (<c>Folders:Confidentiality:KeyConfigFilePath</c>)
    /// through <see cref="OwnerOnlyJsonConfigurationSource"/> so both initial startup and live reloads are
    /// handle-verified against owner-only (<c>0600</c>) file invariants.
    /// </summary>
    /// <param name="configurationBuilder">The configuration builder to register the handle-verified JSON source on.</param>
    /// <param name="currentConfiguration">The current configuration used to read the file path and permission policy.</param>
    /// <param name="logger">Optional metadata-only logger notified if initial load or reload is rejected.</param>
    /// <param name="onReloadRejected">Optional metadata-only callback invoked when a live reload is rejected.</param>
    /// <param name="onNotificationFailed">Observer for post-publication subscriber failures.</param>
    /// <param name="timeProvider">Optional clock for validation.</param>
    /// <param name="platform">Optional credential-file platform seam for hermetic tests.</param>
    /// <exception cref="UnsafeCredentialFileException">
    /// Thrown with the constant metadata-only diagnostic when the permission policy is invalid or the initial
    /// key configuration file fails owner-only verification or JSON parsing.
    /// </exception>
    internal static void LoadConfidentialKeyConfigFile(
        IConfigurationBuilder configurationBuilder,
        IConfiguration currentConfiguration,
        ILogger? logger = null,
        Action<CredentialFileFailureReason>? onReloadRejected = null,
        ICredentialFilePlatform? platform = null,
        Action<string>? onNotificationFailed = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        ArgumentNullException.ThrowIfNull(currentConfiguration);

        string? confidentialKeysFile = currentConfiguration[ConfidentialKeyConfigFilePathKey];
        if (string.IsNullOrWhiteSpace(confidentialKeysFile))
        {
            return;
        }

        CredentialFilePermissionPolicy policy = ParseKeyConfigPermissionPolicy(
            currentConfiguration[ConfidentialKeyConfigPermissionPolicyKey],
            logger);

        Action<CredentialFileFailureReason>? combinedReloadCallback = logger is null
            ? onReloadRejected
            : reason =>
            {
                CredentialReloadDiagnostics.Rejected(logger, CredentialFileConstants.RejectionMessage, reason);
                onReloadRejected?.Invoke(reason);
            };

        try
        {
            configurationBuilder.Add(new OwnerOnlyJsonConfigurationSource(
                confidentialKeysFile,
                policy,
                reloadOnChange: true,
                platform: platform,
                onReloadRejected: combinedReloadCallback,
                onNotificationFailed: type =>
                {
                    if (logger is not null)
                    {
                        CredentialReloadDiagnostics.NotificationFailed(logger, type);
                    }

                    onNotificationFailed?.Invoke(type);
                },
                validate: ValidateKeyRotation,
                timeProvider: timeProvider));
        }
        catch (UnsafeCredentialFileException ex)
        {
            if (logger is not null)
            {
                LogConfidentialKeyLoadRejected(logger, CredentialFileConstants.RejectionMessage, ex.Reason);
            }

            throw;
        }
    }

    private static CredentialFilePermissionPolicy ParseKeyConfigPermissionPolicy(string? rawPolicy, ILogger? logger)
    {
        if (string.IsNullOrWhiteSpace(rawPolicy))
        {
            return CredentialFilePermissionPolicy.FailClosed;
        }

        string trimmed = rawPolicy.Trim();
        if (string.Equals(trimmed, nameof(CredentialFilePermissionPolicy.FailClosed), StringComparison.OrdinalIgnoreCase))
        {
            return CredentialFilePermissionPolicy.FailClosed;
        }

        if (string.Equals(trimmed, nameof(CredentialFilePermissionPolicy.RepairUnsafePermissions), StringComparison.OrdinalIgnoreCase))
        {
            return CredentialFilePermissionPolicy.RepairUnsafePermissions;
        }

        if (logger is not null)
        {
            LogConfidentialKeyLoadRejected(logger, CredentialFileConstants.RejectionMessage, CredentialFileFailureReason.InvalidFormat);
        }

        throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
    }

    [LoggerMessage(
        EventId = 13301,
        Level = LogLevel.Error,
        Message = "Confidential key configuration load rejected: {RejectionMessage} (reason: {FailureReason}).")]
    private static partial void LogConfidentialKeyLoadRejected(
        ILogger logger,
        string rejectionMessage,
        CredentialFileFailureReason failureReason);

    private static IDisposable ValidateKeyRotation(
        IDisposable? previous, IReadOnlyDictionary<string, string?> data, DateTimeOffset now)
    {
        // Configuration binding merges sections case-insensitively. Check the original flattened
        // paths first so one spelling cannot supply another tenant's missing key fields.
        const string prefix = "Folders:Confidentiality:Tenants:";
        HashSet<string> spellings = new(StringComparer.OrdinalIgnoreCase);
        foreach (string key in data.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                int end = key.IndexOf(':', prefix.Length);
                string tenant = key[prefix.Length..(end < 0 ? key.Length : end)];
                if (spellings.TryGetValue(tenant, out string? known) && !string.Equals(known, tenant, StringComparison.Ordinal))
                {
                    throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
                }

                spellings.Add(tenant);
            }
        }

        using ConfigurationManager candidate = new();
        candidate.AddInMemoryCollection(data);
        using ConfidentialTenantKeyRing fresh = ConfigurationConfidentialTenantKeyLoader.LoadKeyRing(candidate, now);
        IConfigurationSection[] tenants = candidate.GetSection("Folders:Confidentiality:Tenants").GetChildren().ToArray();
        if (tenants.Length == 0 || tenants.Any(tenant =>
            fresh.GetActiveKeyAliasId(tenant.Key, now) is null ||
            string.IsNullOrWhiteSpace(tenant[ConfidentialTenantKeyRingOptions.ActiveKeyBase64Key])
                && string.IsNullOrWhiteSpace(tenant[ConfidentialTenantKeyRingOptions.ActiveKeyHexKey])
                && tenant.GetSection("Keys").GetChildren().ToArray() is [var only]
                && bool.TryParse(only["IsActive"], out bool active) && !active))
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
        }

        using ConfidentialTenantKeyRing? preview = (previous as ConfidentialTenantKeyRing)?.PreviewTransition(fresh);
        ConfidentialTenantKeyRing transaction = preview ?? fresh;
        foreach (IConfigurationSection tenant in tenants)
        {
            if (preview is not null && !ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(candidate, preview, tenant.Key, now))
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
            }

            ConfigurationConfidentialTenantKeyLoader.ValidateExpiredOverlaps(tenant, transaction, now);
        }

        // Retain only fingerprints after every tenant has passed validation.
        return transaction.CopyForValidation();
    }
}
