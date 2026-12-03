namespace Hexalith.Folders.Providers.Shared;

/// <summary>Records the reviewed scope of a private provider destination.</summary>
public sealed class ProviderPrivateDestinationException
{
    /// <summary>Gets or sets the name of the deployment enforcing the referenced network rule.</summary>
    public string DeploymentName { get; set; } = string.Empty;

    /// <summary>Gets or sets the exact DNS host, without a wildcard.</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>Gets or sets the admitted HTTPS port.</summary>
    public int Port { get; set; }

    /// <summary>Gets or sets the exact private IPs matched by the named egress rule.</summary>
    public string[] Addresses { get; set; } = [];

    /// <summary>Gets or sets the reference for the matching network egress rule.</summary>
    public string EgressRuleReference { get; set; } = string.Empty;

    /// <summary>Gets or sets the recorded Security review reference.</summary>
    public string SecurityReviewReference { get; set; } = string.Empty;

    /// <summary>Gets or sets the recorded Architecture review reference.</summary>
    public string ArchitectureReviewReference { get; set; } = string.Empty;

    /// <summary>Gets or sets the recorded sponsor approval reference.</summary>
    public string SponsorApprovalReference { get; set; } = string.Empty;
}
