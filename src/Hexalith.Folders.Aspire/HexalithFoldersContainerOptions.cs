using Aspire.Hosting.ApplicationModel;

using CommunityToolkit.Aspire.Hosting.Dapr;

namespace Hexalith.Folders.Aspire;

/// <summary>Caller-owned image, secret, and Dapr settings for the Folders containers.</summary>
/// <param name="ServerImage">The digest-pinned Folders Server image reference.</param>
/// <param name="WorkersImage">The digest-pinned Folders Workers image reference.</param>
/// <param name="UiImage">The digest-pinned Folders UI image reference.</param>
/// <param name="ServerAppToken">The secret application-channel token for Server and its sidecar.</param>
/// <param name="WorkersAppToken">The secret application-channel token for Workers and its sidecar.</param>
/// <param name="HumanAuthorityReceiptSigningKey">The secret receipt key shared with the Gateway.</param>
public sealed record HexalithFoldersContainerOptions(
    string ServerImage,
    string WorkersImage,
    string UiImage,
    IResourceBuilder<ParameterResource> ServerAppToken,
    IResourceBuilder<ParameterResource> WorkersAppToken,
    IResourceBuilder<ParameterResource> HumanAuthorityReceiptSigningKey)
{
    /// <summary>Gets the Server sidecar's access-control and control-plane options.</summary>
    public DaprSidecarOptions? ServerSidecar { get; init; }

    /// <summary>Gets the Workers sidecar's access-control and control-plane options.</summary>
    public DaprSidecarOptions? WorkersSidecar { get; init; }

    /// <summary>Gets the UI sidecar's access-control and control-plane options.</summary>
    public DaprSidecarOptions? UiSidecar { get; init; }

    /// <summary>Gets the Gateway's symmetric JWT issuer for the isolated Development topology.</summary>
    public string? DevelopmentWorkloadIssuer { get; init; }

    /// <summary>Gets the Gateway's symmetric workload signing parameter for the isolated Development topology.</summary>
    public IResourceBuilder<ParameterResource>? DevelopmentWorkloadSigningKey { get; init; }
}
