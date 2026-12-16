using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

using CommunityToolkit.Aspire.Hosting.Dapr;

using System.Text.RegularExpressions;

namespace Hexalith.Folders.Aspire;

/// <summary>Composes Folders resources on a caller-owned Aspire topology.</summary>
public static partial class FoldersAspireModule
{
    public const string EventStoreAppId = "eventstore";

    public const string TenantsAppId = "tenants";

    public const string FoldersAppId = "folders";

    public const string FoldersWorkersAppId = "folders-workers";

    public const string FoldersUiAppId = "folders-ui";

    public const string StateStoreComponentName = "statestore";

    public const string PubSubComponentName = "pubsub";

    public const string MemoriesAppId = "memories";

    /// <summary>
    /// CloudEvents <c>source</c> the Epic 10 Folders worker-side producer stamps on its
    /// <c>SearchIndexEntryChanged</c> events. It is the dictionary-key segment of the Memories router's
    /// <c>SourceToTenantMap</c> routing entry (no in-repo CloudEvents-source constant exists yet, so this is its
    /// canonical home). The Tenants analog is <c>hexalith-tenants</c>.
    /// </summary>
    public const string MemoriesSourceId = "hexalith-folders";

    /// <summary>
    /// Curated Memories index tenant the <see cref="MemoriesSourceId"/>-sourced events route into. It is the
    /// value of the Memories router's <c>SourceToTenantMap</c> routing entry. The Tenants analog is
    /// <c>tenants-index</c>.
    /// </summary>
    public const string MemoriesIndexTenant = "folders-index";

    /// <summary>
    /// The single, tenant-agnostic Dapr topic the EventStore actor host publishes managed-tenant folder domain
    /// events to (via <see cref="EventStorePublisherFolderTopicOverrideKey"/>), and the topic the Folders worker
    /// semantic-indexing subscriber (<c>/folders/events</c>) listens on. Must stay in lockstep with the worker's
    /// <c>FoldersSemanticIndexingDefaults.DomainEventsTopicName</c> (a Workers-side test pins this equality).
    /// </summary>
    public const string FolderDomainEventsTopic = "folders.events";

    /// <summary>
    /// The EventStore publisher topic-override configuration key (double-underscore env form of
    /// <c>EventStore:Publisher:TopicOverrides:folders</c>) that redirects the <c>folders</c> domain's per-tenant
    /// <c>{tenantId}.folders.events</c> publish topic to the fixed <see cref="FolderDomainEventsTopic"/> so every
    /// managed tenant's folder events reach the worker on one subscription.
    /// </summary>
    public const string EventStorePublisherFolderTopicOverrideKey = "EventStore__Publisher__TopicOverrides__folders";

    /// <summary>
    /// The EventStore bound-owner-query allowlist configuration key (double-underscore env form of
    /// <c>Authentication:BoundOwnerQuery:AllowedQueries:projects</c>) that authorizes the <c>projects</c>
    /// workload to submit Story 6.1 delegated Folder owner-read queries through EventStore's
    /// <c>/api/v1/queries/owner-authority/workload</c> endpoint.
    /// </summary>
    public const string EventStoreBoundOwnerQueryProjectsAllowlistKey =
        "Authentication__BoundOwnerQuery__AllowedQueries__projects";

    /// <summary>
    /// The Story 6.1 delegated Folder owner-read query discriminator allowed for the <c>projects</c> workload
    /// via <see cref="EventStoreBoundOwnerQueryProjectsAllowlistKey"/>. Must stay in lockstep with
    /// <c>Hexalith.Folders.Contracts.FolderOwnerReadQuery.QueryType</c> (pinned by AppHost composition tests).
    /// </summary>
    public const string ProjectsBoundOwnerReadAllowedQueries =
        "Hexalith.Folders.Queries.AuthorizeFolderRead.v1";

    /// <summary>
    /// Configures source-&gt;index routing on the standalone Memories search-index server so the Folders
    /// producer's CloudEvents (source <see cref="MemoriesSourceId"/>, emitted by the Epic 10 worker) are routed
    /// into the curated <see cref="MemoriesIndexTenant"/> partition, and that index tenant is auto-provisioned at
    /// startup so it is <c>Active</c> before the first event arrives.
    /// </summary>
    /// <remarks>
    /// Sets exactly two environment variables on the Memories server resource, mirroring the canonical Tenants
    /// AppHost (<c>Hexalith.Tenants.AppHost/Program.cs</c>, which wires <c>hexalith-tenants → tenants-index</c>):
    /// <list type="bullet">
    /// <item><c>EventStoreIntegration__Routing__SourceToTenantMap__hexalith-folders = folders-index</c> — the
    /// router's longest-prefix, case-insensitive source-&gt;tenant map entry.</item>
    /// <item><c>EventStoreIntegration__Routing__AutoProvisionRoutedTenants = true</c> — makes the Memories
    /// <c>RoutedTenantProvisioningStartupService</c> provision <see cref="MemoriesIndexTenant"/> at startup and
    /// makes <c>EventStoreRoutingConfigValidator</c> defer its fail-fast "all routed tenants must exist" check so
    /// the server boots cleanly even though no producer exists yet.</item>
    /// </list>
    /// The routing is dormant until the Epic 10 worker-side producer ships; until then no event flows, but the
    /// contract is in place. The two double-underscore keys map the appsettings path
    /// <c>EventStoreIntegration:Routing:...</c> to environment variables (dictionary keys are appended after the
    /// section path; the source id is the dictionary-key segment, not colon-encoded).
    /// </remarks>
    /// <param name="memoriesServer">The Memories search-index server project resource builder
    /// (<c>HexalithMemoriesSearchIndexServerResources.Server</c>).</param>
    /// <returns>The same resource builder for chaining.</returns>
    public static IResourceBuilder<ProjectResource> WithFoldersMemoriesSourceRouting(
        this IResourceBuilder<ProjectResource> memoriesServer)
    {
        ArgumentNullException.ThrowIfNull(memoriesServer);

        return memoriesServer
            .WithEnvironment($"EventStoreIntegration__Routing__SourceToTenantMap__{MemoriesSourceId}", MemoriesIndexTenant)
            .WithEnvironment("EventStoreIntegration__Routing__AutoProvisionRoutedTenants", "true");
    }

    /// <summary>
    /// Redirects the EventStore actor host's <c>folders</c>-domain publish topic to the single, tenant-agnostic
    /// <see cref="FolderDomainEventsTopic"/> so every managed tenant's folder domain events
    /// (<c>{tenantId}.folders.events</c> by the D6 convention) reach the Folders worker semantic-indexing
    /// subscriber on one fixed <c>/folders/events</c> subscription.
    /// </summary>
    /// <remarks>
    /// Sets exactly the <see cref="EventStorePublisherFolderTopicOverrideKey"/> environment variable
    /// (<c>EventStore:Publisher:TopicOverrides:folders = folders.events</c>) on the EventStore resource;
    /// <c>EventPublisherOptions.GetPubSubTopic</c> honours it with no EventStore SDK change. Cross-tenant isolation
    /// is preserved in the worker by the bridge projection's per-tenant keys, not by per-topic separation. The
    /// production EventStore deployment must carry the same override (recorded in
    /// <c>deploy/dapr/production/sidecar-config-bindings.yaml</c> and
    /// <c>docs/operations/container-images-and-dapr-app-ids.md</c>; pinned by deployment conformance tests).
    /// </remarks>
    /// <param name="eventStore">The EventStore actor-host project resource builder (the folder-events publisher).</param>
    /// <returns>The same resource builder for chaining.</returns>
    public static IResourceBuilder<ProjectResource> WithFoldersDomainEventTopicOverride(
        this IResourceBuilder<ProjectResource> eventStore)
    {
        ArgumentNullException.ThrowIfNull(eventStore);

        return eventStore.WithEnvironment(EventStorePublisherFolderTopicOverrideKey, FolderDomainEventsTopic);
    }

    /// <summary>
    /// Configures the EventStore gateway's bound-owner-query allowlist so the <c>projects</c> workload can
    /// invoke the Story 6.1 signed Folder owner-read query (<see cref="ProjectsBoundOwnerReadAllowedQueries"/>)
    /// through <c>/api/v1/queries/owner-authority/workload</c>.
    /// </summary>
    /// <remarks>
    /// Sets <see cref="EventStoreBoundOwnerQueryProjectsAllowlistKey"/>
    /// (<c>Authentication:BoundOwnerQuery:AllowedQueries:projects = Hexalith.Folders.Queries.AuthorizeFolderRead.v1</c>)
    /// on the EventStore resource. Additive file-identity query discriminators remain separately enrolled and are
    /// intentionally excluded from this Story 6.1 allowlist.
    /// </remarks>
    /// <param name="eventStore">The EventStore gateway project resource builder.</param>
    /// <returns>The same resource builder for chaining.</returns>
    public static IResourceBuilder<ProjectResource> WithFoldersBoundOwnerQueryAllowlist(
        this IResourceBuilder<ProjectResource> eventStore)
    {
        ArgumentNullException.ThrowIfNull(eventStore);

        return eventStore.WithEnvironment(
            EventStoreBoundOwnerQueryProjectsAllowlistKey,
            ProjectsBoundOwnerReadAllowedQueries);
    }

    /// <summary>
    /// Wires the Folders-owned services (<c>folders</c>, <c>folders-workers</c>, <c>folders-ui</c>) onto the
    /// shared Hexalith platform topology.
    /// </summary>
    /// <remarks>
    /// The EventStore command gateway and the Tenants service — and the shared <c>statestore</c>/<c>pubsub</c>
    /// Dapr components — are composed upstream by the platform Aspire helpers
    /// (<c>AddHexalithEventStore</c> gateway-only + <c>AddHexalithTenantsServer</c>). This helper no longer
    /// creates any Dapr component in code (Epic 9): it reuses the platform-provided <paramref name="stateStore"/>
    /// and <paramref name="pubSub"/> components and attaches only the three Folders sidecars plus their
    /// references — <c>folders</c>/<c>folders-workers</c> invoke and wait for the EventStore gateway and Tenants;
    /// <c>folders-ui</c> invokes and waits for <c>folders</c>.
    /// </remarks>
    /// <param name="builder">The distributed application builder.</param>
    /// <param name="stateStore">The shared Dapr state-store component from the platform EventStore composition.</param>
    /// <param name="pubSub">The shared Dapr pub/sub component from the platform EventStore composition.</param>
    /// <param name="eventStore">The EventStore command-gateway project the Folders backends invoke and wait for.</param>
    /// <param name="tenants">The Tenants service project the Folders backends reference and wait for.</param>
    /// <param name="folders">The Folders REST server project.</param>
    /// <param name="foldersWorkers">The Folders workers project.</param>
    /// <param name="foldersUi">The Folders read-only operations console UI project.</param>
    /// <param name="daprConfigPath">Optional Dapr access-control configuration path applied to each Folders sidecar.</param>
    /// <returns>The composed Folders topology resources (shared components + the five platform/Folders projects).</returns>
    public static HexalithFoldersResources AddHexalithFolders(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<IDaprComponentResource> stateStore,
        IResourceBuilder<IDaprComponentResource> pubSub,
        IResourceBuilder<ProjectResource> eventStore,
        IResourceBuilder<ProjectResource> tenants,
        IResourceBuilder<ProjectResource> folders,
        IResourceBuilder<ProjectResource> foldersWorkers,
        IResourceBuilder<ProjectResource> foldersUi,
        string? daprConfigPath = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(stateStore);
        ArgumentNullException.ThrowIfNull(pubSub);
        ArgumentNullException.ThrowIfNull(eventStore);
        ArgumentNullException.ThrowIfNull(tenants);
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(foldersWorkers);
        ArgumentNullException.ThrowIfNull(foldersUi);

        var sidecar = new DaprSidecarOptions { Config = daprConfigPath };
        WireBackend(folders, eventStore, tenants, stateStore, pubSub, sidecar with { AppId = FoldersAppId });
        WireBackend(foldersWorkers, eventStore, tenants, stateStore, pubSub, sidecar with { AppId = FoldersWorkersAppId });
        WireUi(foldersUi, folders, stateStore, pubSub, sidecar with { AppId = FoldersUiAppId });

        return new HexalithFoldersResources(stateStore, pubSub, eventStore, tenants, folders, foldersWorkers, foldersUi);
    }

    /// <summary>The exact wire query the startup smoke requires the Gateway to forward with signed caller authority.</summary>
    public const string ListFolderAclEntriesQueryType = "Hexalith.Folders.Queries.ListFolderAclEntries";

    /// <summary>Composes the three immutable Folders images on an existing Gateway, Tenants and Dapr topology.</summary>
    /// <param name="builder">The distributed application builder.</param>
    /// <param name="stateStore">The caller-owned shared Dapr state store.</param>
    /// <param name="pubSub">The caller-owned shared Dapr pub/sub component.</param>
    /// <param name="eventStore">The existing EventStore Gateway with an endpoint named <c>http</c>.</param>
    /// <param name="tenants">The existing Tenants service.</param>
    /// <param name="options">The image pins, secret parameter references, and caller-selected sidecar settings.</param>
    /// <returns>The caller-owned resources and the three Folders containers.</returns>
    /// <remarks>
    /// The caller owns component scopes, Gateway routes and authority enrollment. Server and Workers must
    /// share a physical read-model store with <c>keyPrefix: none</c>. The SDK's app-level credentials
    /// and tokens are distinct from the Dapr control-plane and API access configuration.
    /// </remarks>
    public static HexalithFoldersContainerResources AddHexalithFoldersContainers(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<IDaprComponentResource> stateStore,
        IResourceBuilder<IDaprComponentResource> pubSub,
        IResourceBuilder<IResourceWithEndpoints> eventStore,
        IResourceBuilder<IResourceWithEndpoints> tenants,
        HexalithFoldersContainerOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(stateStore);
        ArgumentNullException.ThrowIfNull(pubSub);
        ArgumentNullException.ThrowIfNull(eventStore);
        ArgumentNullException.ThrowIfNull(tenants);
        ArgumentNullException.ThrowIfNull(options);
        ValidateImagePin(options.ServerImage, nameof(options.ServerImage));
        ValidateImagePin(options.WorkersImage, nameof(options.WorkersImage));
        ValidateImagePin(options.UiImage, nameof(options.UiImage));
        RequireSecret(options.ServerAppToken, nameof(options.ServerAppToken));
        RequireSecret(options.WorkersAppToken, nameof(options.WorkersAppToken));
        RequireSecret(options.HumanAuthorityReceiptSigningKey, nameof(options.HumanAuthorityReceiptSigningKey));
        if (options.DevelopmentWorkloadSigningKey is not null)
        {
            RequireSecret(options.DevelopmentWorkloadSigningKey, nameof(options.DevelopmentWorkloadSigningKey));
            ArgumentException.ThrowIfNullOrWhiteSpace(options.DevelopmentWorkloadIssuer);
        }
        else if (options.DevelopmentWorkloadIssuer is not null)
        {
            throw new ArgumentException("A Development workload issuer requires a corresponding secret signing parameter.", nameof(options));
        }

        EndpointReference gatewayHttp = eventStore.GetEndpoint("http");
        if (!gatewayHttp.Exists || !string.Equals(gatewayHttp.Scheme, "http", StringComparison.Ordinal))
        {
            throw new ArgumentException("The EventStore Gateway must have an HTTP endpoint named 'http'.", nameof(eventStore));
        }

        IResourceBuilder<ContainerResource> folders = AddPinnedContainer(builder, FoldersAppId, options.ServerImage)
            .WithEnvironment("EventStore__Gateway__BaseAddress", gatewayHttp)
            .WithEnvironment("Authentication__HumanAuthorityReceipt__SigningKey", options.HumanAuthorityReceiptSigningKey)
            .WithEnvironment("Authentication__QueryAuthority__GatewayWorkloadId", EventStoreAppId)
            .WithHttpHealthCheck("/ready", statusCode: 200, endpointName: "http");
        IResourceBuilder<ContainerResource> workers = AddPinnedContainer(builder, FoldersWorkersAppId, options.WorkersImage)
            .WithEnvironment("EventStore__Gateway__BaseAddress", gatewayHttp);
        IResourceBuilder<ContainerResource> ui = AddPinnedContainer(builder, FoldersUiAppId, options.UiImage);

        ConfigureWorkload(folders, options);
        ConfigureWorkload(workers, options);
        WireBackend(folders, eventStore, tenants, stateStore, pubSub,
            ContainerSidecar(FoldersAppId, options.ServerSidecar), options.ServerAppToken);
        WireBackend(workers, eventStore, tenants, stateStore, pubSub,
            ContainerSidecar(FoldersWorkersAppId, options.WorkersSidecar), options.WorkersAppToken);
        WireUi(ui, folders, stateStore, pubSub, ContainerSidecar(FoldersUiAppId, options.UiSidecar));

        return new HexalithFoldersContainerResources(stateStore, pubSub, eventStore, tenants, folders, workers, ui);
    }

    private static void ConfigureWorkload(IResourceBuilder<ContainerResource> app, HexalithFoldersContainerOptions options)
    {
        _ = app
            .WithEnvironment("Authentication__WorkloadIssuer__Workload", app.Resource.Name)
            .WithEnvironment("Authentication__Workload__Audience", app.Resource.Name)
            .WithEnvironment("Authentication__Workload__AllowedCallers__0", EventStoreAppId);

        if (options.DevelopmentWorkloadSigningKey is { } signingKey)
        {
            _ = app
                .WithEnvironment("Authentication__WorkloadJwtBearer__Issuer", options.DevelopmentWorkloadIssuer)
                .WithEnvironment("Authentication__WorkloadJwtBearer__Audience", app.Resource.Name)
                .WithEnvironment("Authentication__WorkloadJwtBearer__SigningKey", signingKey)
                .WithEnvironment("Authentication__WorkloadJwtBearer__AllowedAlgorithms__0", "HS256");
        }
    }

    private static IResourceBuilder<ContainerResource> AddPinnedContainer(
        IDistributedApplicationBuilder builder, string name, string pin)
        => builder.AddContainer(name, pin)
            .WithHttpEndpoint(targetPort: 8080, name: "http");

    private static DaprSidecarOptions ContainerSidecar(string appId, DaprSidecarOptions? options)
        // The Toolkit launches daprd on the AppHost side. The allocated Aspire endpoint supplies
        // the host address and mapped port, rather than the container-only port 8080.
        => (options ?? new DaprSidecarOptions()) with
        {
            AppId = appId,
            AppEndpoint = "http",
            AppProtocol = "http",
            AppChannelAddress = null,
            AppPort = null,
        };

    private static void WireBackend<T>(
        IResourceBuilder<T> app,
        IResourceBuilder<IResourceWithEndpoints> eventStore,
        IResourceBuilder<IResourceWithEndpoints> tenants,
        IResourceBuilder<IDaprComponentResource> stateStore,
        IResourceBuilder<IDaprComponentResource> pubSub,
        DaprSidecarOptions sidecar,
        IResourceBuilder<ParameterResource>? appToken = null)
        where T : IResourceWithEnvironment, IResourceWithWaitSupport
    {
        AddServiceReference(app, eventStore);
        AddServiceReference(app, tenants);
        _ = app.WaitFor(eventStore).WaitFor(tenants);
        WireSidecar(app, stateStore, pubSub, sidecar, appToken);
    }

    private static void WireUi<T>(
        IResourceBuilder<T> ui,
        IResourceBuilder<IResourceWithEndpoints> folders,
        IResourceBuilder<IDaprComponentResource> stateStore,
        IResourceBuilder<IDaprComponentResource> pubSub,
        DaprSidecarOptions sidecar)
        where T : IResourceWithEnvironment, IResourceWithEndpoints, IResourceWithWaitSupport
    {
        EndpointReference foldersHttp = folders.GetEndpoint("http");
        AddServiceReference(ui, folders);
        _ = ui.WaitFor(folders)
            .WithEnvironment("Folders__Client__BaseAddress", ReferenceExpression.Create($"{foldersHttp}"))
            .WithExternalHttpEndpoints();
        WireSidecar(ui, stateStore, pubSub, sidecar);
    }

    private static void AddServiceReference<T>(IResourceBuilder<T> target, IResourceBuilder<IResourceWithEndpoints> source)
        where T : IResourceWithEnvironment
    {
        if (source is IResourceBuilder<IResourceWithServiceDiscovery> service)
        {
            _ = target.WithReference(service);
        }
        else
        {
            _ = target.WithReference(source.GetEndpoint("http"));
        }
    }

    private static void WireSidecar<T>(
        IResourceBuilder<T> app,
        IResourceBuilder<IDaprComponentResource> stateStore,
        IResourceBuilder<IDaprComponentResource> pubSub,
        DaprSidecarOptions options,
        IResourceBuilder<ParameterResource>? appToken = null)
        where T : IResourceWithEnvironment
    {
        if (appToken is not null)
        {
            _ = app.WithEnvironment("APP_API_TOKEN", appToken);
        }

        _ = app.WithDaprSidecar(sidecar =>
        {
            _ = sidecar.WithOptions(options).WithReference(stateStore).WithReference(pubSub);
            if (appToken is not null)
            {
                sidecar.Resource.Annotations.Add(new EnvironmentCallbackAnnotation(
                    context => context.EnvironmentVariables["APP_API_TOKEN"] = appToken.Resource));
            }
        });
    }

    private static void ValidateImagePin(string pin, string parameterName)
    {
        if (pin is null || !ImagePinPattern().IsMatch(pin))
        {
            throw new ArgumentException("An image must be an untagged OCI reference ending in @sha256: followed by 64 lowercase hexadecimal digits.", parameterName);
        }
    }

    private static void RequireSecret(IResourceBuilder<ParameterResource> parameter, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(parameter, parameterName);
        if (!parameter.Resource.Secret)
        {
            throw new ArgumentException("The parameter must be declared secret.", parameterName);
        }
    }

    [GeneratedRegex(@"\A(?:(?:[a-z0-9]+(?:[.-][a-z0-9]+)*)(?::[0-9]+)?/)?(?:[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*/)*[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*@sha256:[a-f0-9]{64}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ImagePinPattern();
}
