using System.Net;

namespace Hexalith.Folders.AdapterCore;

/// <summary>Limits bearer destinations to HTTPS or HTTP on a literal loopback host.</summary>
internal static class BearerTransportPolicy
{
    /// <summary>Gets the constant metadata-only transport rejection diagnostic.</summary>
    public const string RejectionMessage = "Bearer transport requires HTTPS or HTTP loopback.";

    /// <summary>Determines whether the absolute destination permits bearer transport, without DNS lookup.</summary>
    /// <param name="destination">The candidate outbound or inbound request URI.</param>
    /// <returns><see langword="true"/> when the URI is an absolute credential-free HTTPS or literal loopback HTTP address; otherwise <see langword="false"/>.</returns>
    public static bool IsAllowed(Uri? destination)
    {
        if (destination is null
            || !destination.IsAbsoluteUri
            || string.IsNullOrWhiteSpace(destination.Host)
            || destination.UserInfo.Length != 0)
        {
            return false;
        }

        if (destination.Scheme == Uri.UriSchemeHttps)
        {
            return true;
        }

        return destination.Scheme == Uri.UriSchemeHttp
            && IsLoopbackHost(destination.IdnHost);
    }

    /// <summary>Determines whether a literal host string is <c>localhost</c> or a loopback IP address accepted by <see cref="IPAddress.IsLoopback"/>.</summary>
    /// <param name="host">The candidate host string.</param>
    /// <returns><see langword="true"/> when <paramref name="host"/> is literal loopback; otherwise <see langword="false"/>.</returns>
    internal static bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string candidate = host.Length >= 2 && host[0] == '[' && host[^1] == ']'
            ? host[1..^1]
            : host;
        return IPAddress.TryParse(candidate, out IPAddress? address) && IsLoopbackAddress(address);
    }

    /// <summary>Determines whether an <see cref="IPAddress"/> is accepted as loopback under the shared bearer transport policy.</summary>
    /// <param name="address">The IP address to inspect.</param>
    /// <returns><see langword="true"/> when <paramref name="address"/> is non-null and <see cref="IPAddress.IsLoopback"/> returns <see langword="true"/>.</returns>
    internal static bool IsLoopbackAddress(IPAddress? address)
        => address is not null && IPAddress.IsLoopback(address);

    /// <summary>Rejects unsafe destinations before credentials are acquired or attached.</summary>
    /// <param name="destination">The candidate destination URI.</param>
    public static void Validate(Uri? destination)
    {
        if (!IsAllowed(destination))
        {
            throw new UnsafeBearerTransportException();
        }
    }

    /// <summary>Creates the adapters' primary transport with redirects disabled, cookies disabled, and HTTP loopback proxy bypass.</summary>
    /// <returns>A configured <see cref="SocketsHttpHandler"/>.</returns>
    public static SocketsHttpHandler CreatePrimaryHandler() => new()
    {
        ConnectTimeout = TimeSpan.FromSeconds(5),
        AllowAutoRedirect = false,
        UseCookies = false,
        Proxy = new LoopbackBypassProxy(HttpClient.DefaultProxy),
    };
}
