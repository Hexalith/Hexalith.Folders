using Hexalith.EventStore;
using Hexalith.EventStore.Controllers;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.Extensions;
using Hexalith.EventStore.HealthChecks;
using Hexalith.EventStore.Middleware;
using Hexalith.EventStore.OpenApi;
using Hexalith.EventStore.Server.Configuration;
using Hexalith.EventStore.ServiceDefaults;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.EventStore.SignalRHub;
using Hexalith.Folders.EventStore;
using Hexalith.Folders.Ingress;
using Hexalith.Folders.Server;

using Microsoft.AspNetCore.Mvc.Controllers;


WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// EventStore captures and binds originating authority only for configured query wire types.
// Derive the local Gateway enrollment from the public Folders route declarations.
const string requiredFolderQueries = "Authentication:QueryAuthority:RequiredQueries:folders";
string[] folderQueryTypes = builder.Configuration.GetSection(requiredFolderQueries).GetChildren()
    .Select(child => child.Value).OfType<string>()
    .Concat(FoldersRuntimeCatalogDeclarations.Routes
        .Where(route => route is { Kind: "query", Execution.QueryKind: "projection" })
        .Select(route => route.MessageType!))
    .Distinct(StringComparer.Ordinal).ToArray();
builder.Configuration.AddInMemoryCollection(folderQueryTypes.Select((queryType, index) =>
    KeyValuePair.Create<string, string?>($"{requiredFolderQueries}:{index}", queryType)));

builder.AddServiceDefaults();
builder.Services.AddDaprClient();
builder.Services.AddHealthChecks()
    .AddEventStoreDaprHealthChecks()
    .AddEventStoreAppChannelTokenHealthCheck();
builder.Services.AddExceptionHandler<FoldersProjectionQueryUnavailableExceptionHandler>();
builder.Services.AddExceptionHandler<UnwritableDomainServiceDenialExceptionHandler>();
builder.Services.AddEventStore();
#if !HEXALITH_FOLDERS_EVENTSTORE_76
builder.Services.AddSingleton(new JwtResourceReceiver(Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme));
builder.Services.AddSingleton(new JwtResourceReceiver(Hexalith.EventStore.Authentication.DaprInternalAuthenticationOptions.SchemeName));
builder.Services.AddEventStoreJwtInventory();
#endif
builder.Services.AddEventStoreServer(builder.Configuration);
if (string.IsNullOrEmpty(builder.Configuration["EventStore:RouteCatalog:DevelopmentBootstrap:CatalogPath"]))
    builder.Services.AddFoldersIdempotencyIntentAdapters();
builder.Services.AddEventStoreDomainQueryRouting();
builder.Services.AddEventStoreSignalR(builder.Configuration);
#if PRIVATE_ORIGINAL_SOURCE_PROOF
Hexalith.EventStore.Testing.OriginalSource.SyntheticOriginalSourceServiceCollectionExtensions.AddPrivateSyntheticOriginalSource(
    builder.Services, builder.Configuration, builder.Environment);
#else
if (builder.Configuration.GetValue<bool>("EventStore:Testing:OriginalSource:Enabled"))
    throw new InvalidOperationException("Synthetic original-primary fixture requires an explicitly selected Debug source proof build.");
#endif

builder.Services.AddFoldersIngress(
    builder.Configuration,
    bodyLimit: 1_048_576,
    usePlatformIdentityQuota: static context => IsVerifiedActorCallback(context) || IsVerifiedRetiredProjectionNotification(context),
    isPlatformExempt: IsVerifiedRetiredProjectionNotification,
    usePriorOnRejected: IsAdminReadyEndpoint);
WebApplication app = builder.Build();

app.Use(static (context, next) =>
{
    if (context.Request.Headers.TryGetValue(CorrelationIdMiddleware.HeaderName, out var values)
        && values.Any(Hexalith.Folders.SensitiveDiagnostics.ConvergedSensitiveValueFilter.ContainsDiagnosticLeak))
    {
        context.Request.Headers.Remove(CorrelationIdMiddleware.HeaderName);
    }

    return next(context);
});
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseExceptionHandler();
app.MapDefaultEndpoints();
app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();

if (app.Configuration.GetValue("EventStore:OpenApi:Enabled", true))
{
    _ = app.MapOpenApi().RequireAuthorization(EventStoreHttpHostSecurityExtensions.HumanPolicy);
    _ = app.UseEventStoreHumanSurface("/swagger");
    _ = app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "Hexalith EventStore API v1");
        options.RoutePrefix = "swagger";
    });
}

app.UseEventStoreHttpHostSecurity();
app.UseAuthorization();
app.UseFoldersRequestLimits();
if (!string.IsNullOrEmpty(app.Configuration["EventStore:RouteCatalog:DevelopmentBootstrap:CatalogPath"]))
{
    Hexalith.EventStore.ServiceDefaults.Routing.FiniteRouteCatalogReceiver.UseFiniteDevelopmentRouteCatalogReceiver(app,
        Hexalith.EventStore.Server.Routing.RunScopedRouteCatalogGateway.Operation, technical: true);
}
app.UseCloudEvents();

bool declarativeSubscriptions = app.Configuration.GetValue<bool>("Dapr:DeclarativeSubscriptions");
app.MapControllers().WithEventStoreProjectionNotifications(app.Services, declarativeSubscriptions);
app.MapErrorReferences();
app.MapApiVersionFallback();
if (!declarativeSubscriptions)
{
    app.MapSubscribeHandler().RequireEventStoreChannel();
}
app.MapActorsHandlers()
    .WithMetadata(EventStoreActorCallbackEndpointMetadata.Instance)
    .RequireEventStoreChannel();
app.MapApplicationRuntimeProofEndpoints();

SignalROptions? signalROptions = app.Configuration
    .GetSection("EventStore:SignalR")
    .Get<SignalROptions>();

if (signalROptions?.Enabled == true)
{
    _ = app.MapHub<ProjectionChangedHub>(ProjectionChangedHub.HubPath)
        .RequireAuthorization(EventStoreHttpHostSecurityExtensions.HumanPolicy);
    _ = app.MapSignalRRuntimeProofEndpoints();
}

app.Run();

static bool IsVerifiedSidecarChannel(HttpContext context)
    => context.User.Identities.Any(static identity =>
        identity.IsAuthenticated
        && string.Equals(identity.AuthenticationType, EventStoreWorkloadAuthenticationDefaults.SidecarChannelScheme, StringComparison.Ordinal)
        && string.Equals(
            identity.FindFirst(EventStoreWorkloadAuthenticationDefaults.ChannelClaimType)?.Value,
            DaprSidecarChannelAuthenticationHandler.VerifiedChannel,
            StringComparison.Ordinal));

static bool IsAdminReadyEndpoint(HttpContext context)
    => context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>()
        ?.ControllerTypeInfo.AsType() == typeof(AdminReadyController);

static bool IsVerifiedRetiredProjectionNotification(HttpContext context)
    => IsVerifiedSidecarChannel(context)
        && HttpMethods.IsPost(context.Request.Method)
        && context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>() is { } action
        && action.ControllerTypeInfo.AsType() == typeof(ProjectionNotificationController)
        && string.Equals(action.MethodInfo.Name, nameof(ProjectionNotificationController.OnProjectionChanged), StringComparison.Ordinal);

static bool IsVerifiedActorCallback(HttpContext context)
    => IsVerifiedSidecarChannel(context)
        && context.GetEndpoint()?.Metadata.GetMetadata<EventStoreActorCallbackEndpointMetadata>() is not null;

/// <summary>
/// Folders EventStore command-host entry point.
/// </summary>
public partial class Program;
