using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

using CommunityToolkit.Aspire.Hosting.Dapr;

using Hexalith.Folders.Aspire;

const string issuer = "mcpcli-live-tests";
const string gatewayAudience = "hexalith-eventstore";
if (Environment.GetEnvironmentVariable("FOLDERS_IMAGE_SMOKE_ISOLATED") != "1")
{
    throw new InvalidOperationException("Run only in the dedicated, isolated container-smoke job.");
}

IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder(args);
string ComponentPath(string name) => Path.Combine(builder.AppHostDirectory, "DaprComponents", name);
Dictionary<string, string> pins = File.ReadLines(Path.Combine(builder.AppHostDirectory, "images.txt"))
    .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
    .ToDictionary(fields => fields[0], fields => fields[1], StringComparer.Ordinal);

IResourceBuilder<ParameterResource> Secret(string name, string variable)
    => builder.AddParameter(name,
        () => Environment.GetEnvironmentVariable(variable)
            ?? throw new InvalidOperationException($"Missing isolated secret source {variable}."),
        secret: true);

var signingKey = Secret("live-test-signing-key", "FOLDERS_SMOKE_SIGNING_KEY");
var receiptKey = Secret("human-receipt-key", "FOLDERS_SMOKE_RECEIPT_KEY");
var gatewayToken = Secret("eventstore-app-token", "FOLDERS_SMOKE_GATEWAY_TOKEN");
var tenantsToken = Secret("tenants-app-token", "FOLDERS_SMOKE_TENANTS_TOKEN");
var foldersToken = Secret("folders-app-token", "FOLDERS_SMOKE_SERVER_TOKEN");
var workersToken = Secret("folders-workers-app-token", "FOLDERS_SMOKE_WORKERS_TOKEN");
var daprApiToken = Secret("dapr-api-token", "FOLDERS_SMOKE_DAPR_API_TOKEN");
var tenantProof = Secret("tenants-source-key", "FOLDERS_SMOKE_TENANTS_SOURCE_KEY");
string tenantPublicKey = builder.Configuration["Tenants:SourcePublicKey"]
    ?? throw new InvalidOperationException("The isolated Tenants source verification key is required.");

var state = builder.AddDaprStateStore("statestore", new DaprComponentOptions { LocalPath = ComponentPath("statestore.yaml") });
var pubSub = builder.AddDaprPubSub("pubsub", new DaprComponentOptions { LocalPath = ComponentPath("pubsub.yaml") });

DaprSidecarOptions Sidecar(string appId, int httpPort, int internalPort) => new()
{
    AppId = appId,
    AppEndpoint = "http",
    AppProtocol = "http",
    Config = ComponentPath("accesscontrol.yaml"),
    DaprHttpPort = httpPort,
    DaprInternalGrpcPort = internalPort,
    DaprListenAddresses = "127.0.0.1",
    PlacementHostAddress = "127.0.0.1:6050",
    SchedulerHostAddress = "127.0.0.1:6060",
};
IResourceBuilder<ContainerResource> Platform(string appId, DaprSidecarOptions options, IResourceBuilder<ParameterResource> appToken)
{
    return builder.AddContainer(appId, pins[appId])
        .WithImagePullPolicy(ImagePullPolicy.Never)
        .WithHttpEndpoint(targetPort: 8080, name: "http")
        .WithHttpHealthCheck("/ready", statusCode: 200, endpointName: "http")
        .WithEnvironment("APP_API_TOKEN", appToken)
        .WithDaprSidecar(sidecar =>
        {
            sidecar.WithOptions(options).WithReference(state).WithReference(pubSub);
            sidecar.Resource.Annotations.Add(new EnvironmentCallbackAnnotation(context =>
                context.EnvironmentVariables["APP_API_TOKEN"] = appToken.Resource));
        });
}

void UseDevelopment(IResourceBuilder<ContainerResource> resource) => resource
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
    .WithEnvironment("DOTNET_ENVIRONMENT", "Development");

void UseTestIdentity(IResourceBuilder<ContainerResource> resource)
{
    UseDevelopment(resource);
    resource.WithEnvironment("Authentication__JwtBearer__Authority", string.Empty)
        .WithEnvironment("Authentication__JwtBearer__Issuer", issuer)
        .WithEnvironment("Authentication__JwtBearer__Audience", gatewayAudience)
        .WithEnvironment("Authentication__JwtBearer__ValidAudiences__0", gatewayAudience)
        .WithEnvironment("Authentication__JwtBearer__AllowedAlgorithms__0", "HS256")
        .WithEnvironment("Authentication__JwtBearer__SigningKey", signingKey)
        .WithEnvironment("Authentication__JwtBearer__RequireHttpsMetadata", "false")
        .WithEnvironment("Authentication__WorkloadIssuer__Workload", resource.Resource.Name)
        .WithEnvironment("Authentication__Workload__Audience", resource.Resource.Name)
        .WithEnvironment("Authentication__Workload__AllowedCallers__0", FoldersAspireModule.EventStoreAppId);
}

void SetRoute(IResourceBuilder<ContainerResource> gateway, string tenant, string domain, string receiver)
{
    string prefix = $"EventStore__DomainServices__Registrations__{tenant}|{domain}|v1__";
    gateway.WithEnvironment(prefix + "TenantId", tenant)
        .WithEnvironment(prefix + "Domain", domain)
        .WithEnvironment(prefix + "Version", "v1")
        .WithEnvironment(prefix + "AppId", receiver)
        .WithEnvironment(prefix + "MethodName", "process");
}

var gateway = Platform("eventstore", Sidecar("eventstore", 3501, 3511), gatewayToken);
var tenants = Platform("tenants", Sidecar("tenants", 3502, 3512), tenantsToken)
    .WithReference(gateway.GetEndpoint("http"))
    .WithEnvironment("EventStore__Gateway__BaseAddress", gateway.GetEndpoint("http"));

UseTestIdentity(gateway);
UseTestIdentity(tenants);

// The explicit legacy route is for startup only. It doesn't enroll Folders in the native route catalog.
SetRoute(gateway, "system", "tenants", "tenants");
SetRoute(gateway, "system", "global-administrators", "tenants");
SetRoute(gateway, "folders-handoff", "folders", "folders");
gateway
    .WithEnvironment("EventStore__Publisher__TopicOverrides__global-administrators", "tenants.events")
    .WithEnvironment(FoldersAspireModule.EventStorePublisherFolderTopicOverrideKey, FoldersAspireModule.FolderDomainEventsTopic)
    .WithEnvironment("Authentication__HumanAuthorityReceipt__SigningKey", receiptKey)
    .WithEnvironment("Authentication__QueryAuthority__GatewayWorkloadId", "eventstore")
    .WithEnvironment("Authentication__QueryAuthority__RequiredQueries__folders__0", FoldersAspireModule.ListFolderAclEntriesQueryType)
    .WithEnvironment("Authentication__BoundStreamRead__PublicKeys__tenants", tenantPublicKey)
    .WithEnvironment("Authentication__BoundStreamRead__AllowedDomains__tenants", "tenants,global-administrators")
    .WithEnvironment("Authentication__DaprInternal__Audience", "eventstore")
    .WithEnvironment("Authentication__DaprInternal__AllowedCallers__0", "tenants");
tenants
    .WithEnvironment("Authentication__BoundStreamRead__PrivateKey", tenantProof)
    .WithEnvironment("Tenants__BootstrapGlobalAdminEnabled", "true")
    .WithEnvironment("Tenants__BootstrapGlobalAdminUserId", "mcpcli-live-admin");

HexalithFoldersContainerResources folders = builder.AddHexalithFoldersContainers(state, pubSub, gateway, tenants,
    new(pins["folders"], pins["folders-workers"], pins["folders-ui"], foldersToken, workersToken, receiptKey)
    {
        ServerSidecar = Sidecar("folders", 3503, 3513),
        WorkersSidecar = Sidecar("folders-workers", 3504, 3514),
        UiSidecar = Sidecar("folders-ui", 3505, 3515),
        DevelopmentWorkloadIssuer = issuer,
        DevelopmentWorkloadSigningKey = signingKey,
    });
foreach (IResourceBuilder<ContainerResource> resource in new[] { folders.Folders, folders.FoldersWorkers, folders.FoldersUi })
{
    UseDevelopment(resource);
    resource.WithImagePullPolicy(ImagePullPolicy.Never);
}

// Dapr's API token is independent of APP_API_TOKEN. Restrict its use to this isolated process cohort.
foreach (IResourceBuilder<ContainerResource> resource in new[] { gateway, tenants, folders.Folders, folders.FoldersWorkers, folders.FoldersUi })
{
    resource.WithEnvironment("DAPR_API_TOKEN", daprApiToken);
    resource.Resource.Annotations.OfType<DaprSidecarAnnotation>().Single().Sidecar.Annotations
        .Add(new EnvironmentCallbackAnnotation(context => context.EnvironmentVariables["DAPR_API_TOKEN"] = daprApiToken.Resource));
}

await builder.Build().RunAsync();
