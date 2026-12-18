namespace Hexalith.Folders.HostSecurity;

/// <summary>Default implementation of <see cref="IDaprAppChannelConnectionFeature"/>.</summary>
/// <param name="BoundPort">The resolved local port of the Dapr app-channel listener.</param>
internal sealed record DaprAppChannelConnectionFeature(int BoundPort) : IDaprAppChannelConnectionFeature;
