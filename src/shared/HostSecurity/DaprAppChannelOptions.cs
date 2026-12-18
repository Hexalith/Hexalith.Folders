namespace Hexalith.Folders.HostSecurity;

/// <summary>Configuration keys and options for the dedicated loopback Dapr sidecar app-channel listener.</summary>
internal sealed class DaprAppChannelOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Folders:Dapr";

    /// <summary>Configuration key for the loopback Dapr callback listener port.</summary>
    public const string PortKey = "Folders:Dapr:AppChannelPort";

    /// <summary>Configuration key for the optional loopback Dapr callback listener IP address.</summary>
    public const string AddressKey = "Folders:Dapr:AppChannelAddress";

    /// <summary>Gets or sets the dedicated Dapr app-channel listener port.</summary>
    public int? AppChannelPort { get; set; }

    /// <summary>Gets or sets the dedicated Dapr app-channel listener IP address.</summary>
    public string? AppChannelAddress { get; set; }
}
