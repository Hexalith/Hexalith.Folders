namespace Hexalith.Folders.HostSecurity;

/// <summary>Marks connections accepted on the dedicated loopback Dapr app-channel listener.</summary>
internal interface IDaprAppChannelConnectionFeature
{
    /// <summary>Gets the resolved local port of the Dapr app-channel listener.</summary>
    int BoundPort { get; }
}
