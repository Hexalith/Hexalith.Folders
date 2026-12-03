using Aspire.Hosting.ApplicationModel;

using CommunityToolkit.Aspire.Hosting.Dapr;

namespace Hexalith.Folders.Aspire;

/// <summary>The shared platform and Folders image-backed resources.</summary>
/// <param name="StateStore">The original state-store component.</param>
/// <param name="PubSub">The original pub/sub component.</param>
/// <param name="EventStore">The original EventStore Gateway builder.</param>
/// <param name="Tenants">The original Tenants service builder.</param>
/// <param name="Folders">The Folders Server container.</param>
/// <param name="FoldersWorkers">The Folders Workers container.</param>
/// <param name="FoldersUi">The Folders UI container.</param>
public sealed record HexalithFoldersContainerResources(
    IResourceBuilder<IDaprComponentResource> StateStore,
    IResourceBuilder<IDaprComponentResource> PubSub,
    IResourceBuilder<IResourceWithEndpoints> EventStore,
    IResourceBuilder<IResourceWithEndpoints> Tenants,
    IResourceBuilder<ContainerResource> Folders,
    IResourceBuilder<ContainerResource> FoldersWorkers,
    IResourceBuilder<ContainerResource> FoldersUi);
