namespace Hexalith.Folders.HostSecurity;

/// <summary>Captures the host-specific Dapr callback route classification policy.</summary>
/// <param name="RequireAppApiToken">Whether <c>APP_API_TOKEN</c> is mandatory outside Development.</param>
/// <param name="IsCallbackPath">Returns <see langword="true"/> for Dapr callback routes restricted to the loopback app-channel listener.</param>
/// <param name="IsSharedOperatorPath">Optional predicate for authenticated non-callback routes permitted on both listeners.</param>
internal sealed record DaprAppChannelRoutePolicy(
    bool RequireAppApiToken,
    Func<string, bool> IsCallbackPath,
    Func<string, bool>? IsSharedOperatorPath);
