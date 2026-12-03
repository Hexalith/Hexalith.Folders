namespace Hexalith.Folders.Providers.Shared;

/// <summary>Owner-controlled settings for direct provider egress.</summary>
public sealed class FoldersProviderDestinationOptions
{
    internal const string SectionName = "Folders:Providers:Destination";

    /// <summary>Gets or sets the HTTPS ports admitted by this deployment.</summary>
    public int[] AllowedPorts { get; set; } = [443];

    /// <summary>Gets or sets the name of the deployment enforcing the matching egress rules.</summary>
    public string? DeploymentName { get; set; }

    /// <summary>Gets or sets reviewed exceptions. Empty by default.</summary>
    public ProviderPrivateDestinationException[] PrivateDestinations { get; set; } = [];
}
