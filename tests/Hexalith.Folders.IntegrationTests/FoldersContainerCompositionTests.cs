using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

using CommunityToolkit.Aspire.Hosting.Dapr;

using Hexalith.Folders.Aspire;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.IntegrationTests;

/// <summary>Verifies the source-free Folders resource model without pulling or starting containers.</summary>
public sealed class FoldersContainerCompositionTests
{
    private const string ServerPin = "registry.example/folders-server@sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string WorkersPin = "registry.example/folders-workers@sha256:1123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string UiPin = "registry.example/folders-ui@sha256:2123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    /// <summary>Uses the exact images and reuses the caller's platform resource instances.</summary>
    [Fact]
    public async Task ShouldComposePinnedContainersOnTheExistingPlatformAsync()
    {
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        var (state, pubSub, gateway, tenants) = AddPlatform(builder);
        HexalithFoldersContainerOptions options = Options(builder) with
        {
            ServerSidecar = SelectSidecar("receiver.yaml", 3513),
            WorkersSidecar = SelectSidecar("worker.yaml", 3514),
            UiSidecar = SelectSidecar("ui.yaml", 3515),
        };

        HexalithFoldersContainerResources resources =
            builder.AddHexalithFoldersContainers(state, pubSub, gateway, tenants, options);

        resources.StateStore.ShouldBeSameAs(state);
        resources.PubSub.ShouldBeSameAs(pubSub);
        resources.EventStore.ShouldBeSameAs(gateway);
        resources.Tenants.ShouldBeSameAs(tenants);
        builder.Resources.OfType<IDaprComponentResource>().Count().ShouldBe(2);

        CheckImage(resources.Folders.Resource, "folders", ServerPin, external: false);
        CheckImage(resources.FoldersWorkers.Resource, "folders-workers", WorkersPin, external: false);
        CheckImage(resources.FoldersUi.Resource, "folders-ui", UiPin, external: true);

        CheckSidecar(resources.Folders.Resource, state.Resource, pubSub.Resource, options.ServerSidecar);
        CheckSidecar(resources.FoldersWorkers.Resource, state.Resource, pubSub.Resource, options.WorkersSidecar);
        CheckSidecar(resources.FoldersUi.Resource, state.Resource, pubSub.Resource, options.UiSidecar);

        CheckWaits(resources.Folders.Resource, gateway.Resource, tenants.Resource);
        CheckWaits(resources.FoldersWorkers.Resource, gateway.Resource, tenants.Resource);
        CheckWaits(resources.FoldersUi.Resource, resources.Folders.Resource);
        resources.Folders.Resource.Annotations.OfType<HealthCheckAnnotation>()
            .ShouldHaveSingleItem().Key.ShouldBe("folders_http_/ready_200_check");

        Dictionary<string, object> uiEnvironment = await GetEnvironmentAsync(builder, resources.FoldersUi.Resource);
        ReferenceExpression uiBaseAddress = uiEnvironment["Folders__Client__BaseAddress"].ShouldBeOfType<ReferenceExpression>();
        uiBaseAddress.ValueExpression.ShouldBe("{folders.bindings.http.url}");

        foreach ((ContainerResource resource, IResourceBuilder<ParameterResource> appToken) in new[]
        {
            (resources.Folders.Resource, options.ServerAppToken),
            (resources.FoldersWorkers.Resource, options.WorkersAppToken),
        })
        {
            Dictionary<string, object> appEnvironment = await GetEnvironmentAsync(builder, resource);
            Dictionary<string, object> sidecarEnvironment = await GetEnvironmentAsync(builder, Sidecar(resource));

            appEnvironment["APP_API_TOKEN"].ShouldBeSameAs(appToken.Resource);
            sidecarEnvironment["APP_API_TOKEN"].ShouldBeSameAs(appToken.Resource);
            EndpointReference gatewayAddress = appEnvironment["EventStore__Gateway__BaseAddress"].ShouldBeOfType<EndpointReference>();
            gatewayAddress.Resource.ShouldBeSameAs(gateway.Resource);
            gatewayAddress.EndpointName.ShouldBe("http");
            appEnvironment["Authentication__Workload__Audience"].ShouldBe(resource.Name);
            appEnvironment["Authentication__Workload__AllowedCallers__0"].ShouldBe("eventstore");
            appEnvironment["Authentication__WorkloadJwtBearer__Issuer"].ShouldBe("mcpcli-live-tests");
            appEnvironment["Authentication__WorkloadJwtBearer__Audience"].ShouldBe(resource.Name);
            appEnvironment["Authentication__WorkloadJwtBearer__AllowedAlgorithms__0"].ShouldBe("HS256");
            appEnvironment["Authentication__WorkloadJwtBearer__SigningKey"]
                .ShouldBeSameAs(options.DevelopmentWorkloadSigningKey!.Resource);
        }

        Dictionary<string, object> serverEnvironment = await GetEnvironmentAsync(builder, resources.Folders.Resource);
        serverEnvironment["Authentication__HumanAuthorityReceipt__SigningKey"]
            .ShouldBeSameAs(options.HumanAuthorityReceiptSigningKey.Resource);
        serverEnvironment["Authentication__QueryAuthority__GatewayWorkloadId"].ShouldBe("eventstore");
        FoldersAspireModule.ListFolderAclEntriesQueryType.ShouldBe("Hexalith.Folders.Queries.ListFolderAclEntries");
    }

    /// <summary>Rejects mutable, malformed, and ambiguous references before registering Folders resources.</summary>
    /// <param name="pin">The invalid reference.</param>
    [Theory]
    [InlineData("registry.example/folders:2.5.0")]
    [InlineData("registry.example/folders")]
    [InlineData("registry.example/folders@sha256:012345")]
    [InlineData("registry.example/folders@sha512:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("registry.example/folders@sha256:Z123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("registry.example/folders:tag@sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("https://registry.example/folders@sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("registry.example/folders@sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef\n")]
    public void ShouldRejectInvalidImagePins(string pin)
    {
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        var (state, pubSub, gateway, tenants) = AddPlatform(builder);
        HexalithFoldersContainerOptions options = Options(builder);
        int resourceCount = builder.Resources.Count;

        Should.Throw<ArgumentException>(() => builder.AddHexalithFoldersContainers(state, pubSub, gateway, tenants,
            options with { ServerImage = pin })).ParamName.ShouldBe("ServerImage");
        Should.Throw<ArgumentException>(() => builder.AddHexalithFoldersContainers(state, pubSub, gateway, tenants,
            options with { WorkersImage = pin })).ParamName.ShouldBe("WorkersImage");
        Should.Throw<ArgumentException>(() => builder.AddHexalithFoldersContainers(state, pubSub, gateway, tenants,
            options with { UiImage = pin })).ParamName.ShouldBe("UiImage");
        builder.Resources.Count.ShouldBe(resourceCount);
    }

    /// <summary>Refuses parameter values not declared secret and rejects a missing Gateway endpoint.</summary>
    [Fact]
    public void ShouldValidateSecretAndGatewayContracts()
    {
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder();
        var (state, pubSub, gateway, tenants) = AddPlatform(builder);
        HexalithFoldersContainerOptions options = Options(builder);
        IResourceBuilder<ParameterResource> notSecret = builder.AddParameter("not-secret");
        IResourceBuilder<ContainerResource> noEndpoint = builder.AddContainer("no-endpoint", "test/no-endpoint");

        Should.Throw<ArgumentException>(() => builder.AddHexalithFoldersContainers(state, pubSub, gateway, tenants,
            options with { ServerAppToken = notSecret })).ParamName.ShouldBe("ServerAppToken");
        Should.Throw<ArgumentException>(() => builder.AddHexalithFoldersContainers(state, pubSub, gateway, tenants,
            options with { DevelopmentWorkloadSigningKey = notSecret })).ParamName.ShouldBe("DevelopmentWorkloadSigningKey");
        Should.Throw<ArgumentException>(() => builder.AddHexalithFoldersContainers(state, pubSub, noEndpoint, tenants, options))
            .ParamName.ShouldBe("eventStore");
    }

    private static (
        IResourceBuilder<IDaprComponentResource> State,
        IResourceBuilder<IDaprComponentResource> PubSub,
        IResourceBuilder<ContainerResource> Gateway,
        IResourceBuilder<ContainerResource> Tenants) AddPlatform(IDistributedApplicationBuilder builder)
        => (builder.AddDaprStateStore("statestore"), builder.AddDaprPubSub("pubsub"),
            builder.AddContainer("eventstore", "test/gateway").WithHttpEndpoint(targetPort: 8080),
            builder.AddContainer("tenants", "test/tenants").WithHttpEndpoint(targetPort: 8080));

    private static HexalithFoldersContainerOptions Options(IDistributedApplicationBuilder builder)
        => new(ServerPin, WorkersPin, UiPin, builder.AddParameter("folders-token", secret: true),
            builder.AddParameter("workers-token", secret: true), builder.AddParameter("receipt-key", secret: true))
        {
            DevelopmentWorkloadSigningKey = builder.AddParameter("workload-key", secret: true),
            DevelopmentWorkloadIssuer = "mcpcli-live-tests",
        };

    private static DaprSidecarOptions SelectSidecar(string config, int grpcPort)
        => new()
        {
            Config = config,
            PlacementHostAddress = "placement:50005",
            SchedulerHostAddress = "scheduler:50006",
            DaprListenAddresses = "127.0.0.1",
            DaprInternalGrpcPort = grpcPort,
        };

    private static void CheckImage(ContainerResource resource, string name, string pin, bool external)
    {
        resource.Name.ShouldBe(name);
        resource.TryGetContainerImageName(out string? actual).ShouldBeTrue();
        actual.ShouldBe(pin);
        EndpointAnnotation endpoint = resource.Annotations.OfType<EndpointAnnotation>().ShouldHaveSingleItem();
        endpoint.Name.ShouldBe("http");
        endpoint.TargetPort.ShouldBe(8080);
        endpoint.IsExternal.ShouldBe(external);
    }

    private static IDaprSidecarResource Sidecar(IResource app)
        => app.Annotations.OfType<DaprSidecarAnnotation>().ShouldHaveSingleItem().Sidecar;

    private static void CheckSidecar(IResource app, IDaprComponentResource state, IDaprComponentResource pubSub, DaprSidecarOptions expected)
    {
        IDaprSidecarResource sidecar = Sidecar(app);
        DaprSidecarOptions options = sidecar.Annotations.OfType<DaprSidecarOptionsAnnotation>().ShouldHaveSingleItem().Options;
        options.ShouldBe(expected with { AppId = app.Name, AppEndpoint = "http", AppProtocol = "http" });
        sidecar.Annotations.OfType<DaprComponentReferenceAnnotation>().Select(static annotation => annotation.Component)
            .ShouldBe([state, pubSub]);
    }

    private static void CheckWaits(IResource app, params IResource[] dependencies)
        => app.Annotations.OfType<WaitAnnotation>().Select(static annotation => annotation.Resource).ShouldBe(dependencies);

    private static async Task<Dictionary<string, object>> GetEnvironmentAsync(IDistributedApplicationBuilder builder, IResource resource)
    {
        Dictionary<string, object> values = new(StringComparer.Ordinal);
        EnvironmentCallbackContext context = new(builder.ExecutionContext, resource, values, TestContext.Current.CancellationToken);
        foreach (EnvironmentCallbackAnnotation callback in resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await callback.Callback(context).ConfigureAwait(false);
        }

        return values;
    }
}
