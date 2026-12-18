using System.Globalization;
using System.Net;

using Hexalith.EventStore.ServiceDefaults.Authentication;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Hexalith.Folders.HostSecurity;

/// <summary>Validates and resolves public versus loopback Dapr app-channel listener bindings.</summary>
/// <param name="DualListenerEnabled">Whether a dedicated loopback Dapr app-channel listener is configured.</param>
/// <param name="AppChannelPort">The dedicated loopback Dapr app-channel port, or <see langword="null"/> in Development single-endpoint fallback mode.</param>
/// <param name="LoopbackAddress">The validated loopback IP address for the Dapr app-channel listener.</param>
/// <param name="PublicAddresses">Configured public HTTP/HTTPS listener bindings.</param>
internal sealed record DaprAppChannelBindingSettings(
    bool DualListenerEnabled,
    int? AppChannelPort,
    IPAddress LoopbackAddress,
    IReadOnlyList<BindingAddress> PublicAddresses)
{
    private const int ContainerDefaultHttpPort = 8080;
    private const int StandaloneDefaultHttpPort = 5000;

    /// <summary>Resolves Kestrel's default HTTP port when no explicit public URLs or endpoints are configured.</summary>
    /// <param name="configuration">Host configuration inspected for <c>DOTNET_RUNNING_IN_CONTAINER</c>.</param>
    /// <returns><c>8080</c> when running in a container, or <c>5000</c> otherwise.</returns>
    internal static int ResolveDefaultHttpPort(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        string? containerFlag = configuration["DOTNET_RUNNING_IN_CONTAINER"]
            ?? Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER");
        return string.Equals(containerFlag, "true", StringComparison.OrdinalIgnoreCase)
            ? ContainerDefaultHttpPort
            : StandaloneDefaultHttpPort;
    }

    /// <summary>Validates configuration and resolves listener binding settings.</summary>
    /// <param name="configuration">Host configuration.</param>
    /// <param name="environment">Host environment.</param>
    /// <param name="requireAppApiToken">Whether <c>APP_API_TOKEN</c> is mandatory outside Development.</param>
    /// <returns>The validated listener binding settings.</returns>
    /// <exception cref="InvalidOperationException">Thrown when required outside-Development settings or loopback invariants fail.</exception>
    public static DaprAppChannelBindingSettings ValidateAndResolve(
        IConfiguration configuration,
        IHostEnvironment environment,
        bool requireAppApiToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        bool isDevelopment = environment.IsDevelopment();
        if (!isDevelopment
            && requireAppApiToken
            && string.IsNullOrWhiteSpace(configuration[DaprAppChannelToken.ConfigurationKey]))
        {
            throw new InvalidOperationException(
                $"{DaprAppChannelToken.ConfigurationKey} must be configured outside Development.");
        }

        IPAddress loopbackAddress = ParseLoopbackAddress(configuration[DaprAppChannelOptions.AddressKey]);

        string? rawPort = configuration[DaprAppChannelOptions.PortKey];
        int? appChannelPort = null;
        if (string.IsNullOrWhiteSpace(rawPort))
        {
            if (!isDevelopment)
            {
                throw new InvalidOperationException(
                    $"{DaprAppChannelOptions.PortKey} must be configured outside Development so Dapr callbacks bind exclusively to a loopback listener.");
            }
        }
        else
        {
            if (!int.TryParse(rawPort.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int parsedPort)
                || parsedPort > IPEndPoint.MaxPort
                || (!isDevelopment && parsedPort == 0))
            {
                throw new InvalidOperationException(
                    $"{DaprAppChannelOptions.PortKey} must be a valid TCP port ({(isDevelopment ? "0" : "1")}..{IPEndPoint.MaxPort}).");
            }

            appChannelPort = parsedPort;
        }

        IReadOnlyList<BindingAddress> publicAddresses = ResolvePublicAddresses(configuration);
        if (appChannelPort is { } channelPort && channelPort > 0)
        {
            foreach (BindingAddress publicAddress in publicAddresses)
            {
                if (publicAddress.Port == channelPort)
                {
                    throw new InvalidOperationException(
                        $"{DaprAppChannelOptions.PortKey} ({channelPort}) must not collide with any public HTTP/HTTPS listener port.");
                }
            }

            foreach (BindingAddress endpointAddress in ResolveKestrelConfiguredEndpoints(configuration))
            {
                if (endpointAddress.Port == channelPort)
                {
                    throw new InvalidOperationException(
                        $"{DaprAppChannelOptions.PortKey} ({channelPort}) must not collide with configured Kestrel endpoint ports.");
                }
            }

            int defaultHttpPort = ResolveDefaultHttpPort(configuration);
            if (!isDevelopment
                && publicAddresses.Count == 0
                && !configuration.GetSection("Kestrel:Endpoints").GetChildren().Any()
                && channelPort == defaultHttpPort)
            {
                throw new InvalidOperationException(
                    $"{DaprAppChannelOptions.PortKey} ({defaultHttpPort}) collides with the default HTTP listener port outside Development.");
            }
        }

        return new DaprAppChannelBindingSettings(
            DualListenerEnabled: appChannelPort.HasValue,
            AppChannelPort: appChannelPort,
            LoopbackAddress: loopbackAddress,
            PublicAddresses: publicAddresses);
    }

    private static IPAddress ParseLoopbackAddress(string? rawAddress)
    {
        if (string.IsNullOrWhiteSpace(rawAddress))
        {
            return IPAddress.Loopback;
        }

        string candidate = rawAddress.Trim();
        if (candidate.Length >= 2 && candidate[0] == '[' && candidate[^1] == ']')
        {
            candidate = candidate[1..^1];
        }

        if (!IPAddress.TryParse(candidate, out IPAddress? parsed))
        {
            throw new InvalidOperationException(
                $"{DaprAppChannelOptions.AddressKey} must be a literal loopback IP address (127.0.0.1 or ::1).");
        }

        IPAddress normalized = parsed.IsIPv4MappedToIPv6 ? parsed.MapToIPv4() : parsed;
        if (!IPAddress.IsLoopback(normalized))
        {
            throw new InvalidOperationException(
                $"{DaprAppChannelOptions.AddressKey} must be a loopback IP address (127.0.0.1 or ::1); non-loopback addresses are rejected.");
        }

        return parsed;
    }

    private static List<BindingAddress> ResolvePublicAddresses(IConfiguration configuration)
    {
        List<BindingAddress> addresses = [];

        string? urls = configuration[WebHostDefaults.ServerUrlsKey];
        if (!string.IsNullOrWhiteSpace(urls))
        {
            foreach (string rawUrl in urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                addresses.Add(BindingAddress.Parse(rawUrl));
            }

            return addresses;
        }

        AddPorts(addresses, "http", configuration["http_ports"]);
        AddPorts(addresses, "https", configuration["https_ports"]);
        return addresses;
    }

    private static void AddPorts(List<BindingAddress> addresses, string scheme, string? rawPorts)
    {
        if (string.IsNullOrWhiteSpace(rawPorts))
        {
            return;
        }

        foreach (string token in rawPorts.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int port)
                && port > 0
                && port <= IPEndPoint.MaxPort)
            {
                addresses.Add(BindingAddress.Parse($"{scheme}://*:{port.ToString(CultureInfo.InvariantCulture)}"));
            }
        }
    }

    private static List<BindingAddress> ResolveKestrelConfiguredEndpoints(IConfiguration configuration)
    {
        List<BindingAddress> endpoints = [];
        foreach (IConfigurationSection child in configuration.GetSection("Kestrel:Endpoints").GetChildren())
        {
            string? url = child["Url"];
            if (!string.IsNullOrWhiteSpace(url))
            {
                endpoints.Add(BindingAddress.Parse(url));
            }
        }

        return endpoints;
    }
}
