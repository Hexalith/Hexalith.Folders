using System.Net;

using Dapr;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Hexalith.Folders.HostSecurity;

/// <summary>Configures dedicated loopback Kestrel binding and listener-boundary isolation for Dapr sidecar callbacks.</summary>
internal static class DaprAppChannelHostBuilderExtensions
{
    private const string ServerTestHostTypeName = "Microsoft.AspNetCore.TestHost.TestServer";
    private const string DeclarativeSidecarMetadataTypeName = "Hexalith.EventStore.DomainService.DomainRouteCatalogSidecarMetadata";

    /// <summary>Registers startup validation and loopback Kestrel listener binding for Dapr sidecar callbacks.</summary>
    /// <param name="builder">The web application builder.</param>
    /// <param name="requireAppApiToken">Whether <c>APP_API_TOKEN</c> is mandatory outside Development.</param>
    /// <param name="isCallbackPath">Classifies callback routes restricted to the loopback app-channel listener.</param>
    /// <param name="isSharedOperatorPath">Optional classifier for authenticated non-callback routes permitted on both listeners.</param>
    public static void ConfigureFoldersDaprAppChannel(
        this WebApplicationBuilder builder,
        bool requireAppApiToken,
        Func<string, bool> isCallbackPath,
        Func<string, bool>? isSharedOperatorPath = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(isCallbackPath);

        DaprAppChannelRoutePolicy policy = new(requireAppApiToken, isCallbackPath, isSharedOperatorPath);
        DaprAppChannelBindingHolder holder = new();
        builder.Services.TryAddSingleton(policy);
        builder.Services.TryAddSingleton(holder);
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, DaprAppChannelStartupValidator>());

        builder.WebHost.ConfigureKestrel((context, kestrel) =>
        {
            DaprAppChannelBindingSettings settings = holder.GetOrResolve(
                context.Configuration,
                context.HostingEnvironment,
                requireAppApiToken);
            if (!settings.DualListenerEnabled || settings.AppChannelPort is not { } appChannelPort)
            {
                return;
            }

            if (!settings.HasConfiguredKestrelEndpoints)
            {
                if (settings.PublicAddresses.Count > 0)
                {
                    foreach (BindingAddress publicAddress in settings.PublicAddresses)
                    {
                        ListenForPublicAddress(kestrel, publicAddress);
                    }
                }
                else
                {
                    kestrel.ListenAnyIP(DaprAppChannelBindingSettings.ResolveDefaultHttpPort(context.Configuration));
                }
            }

            kestrel.Listen(settings.LoopbackAddress, appChannelPort, listenOptions =>
            {
                listenOptions.Use(next => async connection =>
                {
                    int boundPort = (listenOptions.IPEndPoint ?? connection.LocalEndPoint as IPEndPoint)?.Port
                        ?? appChannelPort;
                    connection.Features.Set<IDaprAppChannelConnectionFeature>(
                        new DaprAppChannelConnectionFeature(boundPort));
                    await next(connection).ConfigureAwait(false);
                });
            });
        });
    }

    /// <summary>Enforces listener-boundary isolation so Dapr callbacks only execute on the loopback app-channel port and non-callback routes are denied there.</summary>
    /// <param name="app">The built web application.</param>
    /// <returns>The same application.</returns>
    public static WebApplication UseFoldersDaprAppChannelBoundary(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        DaprAppChannelRoutePolicy policy = app.Services.GetRequiredService<DaprAppChannelRoutePolicy>();
        DaprAppChannelBindingHolder holder = app.Services.GetRequiredService<DaprAppChannelBindingHolder>();
        bool isTestServer = string.Equals(
            app.Services.GetService<IServer>()?.GetType().FullName,
            ServerTestHostTypeName,
            StringComparison.Ordinal);

        Lazy<HashSet<string>> discoveredTopicRoutes = new(() => CollectTopicRoutes(app));

        app.Use(async (context, next) =>
        {
            DaprAppChannelBindingSettings settings = holder.GetOrResolve(
                app.Configuration,
                app.Environment,
                policy.RequireAppApiToken);
            if (!settings.DualListenerEnabled || settings.AppChannelPort is not { } configuredPort)
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            IDaprAppChannelConnectionFeature? feature = context.Features.Get<IDaprAppChannelConnectionFeature>();
            int localPort = context.Connection.LocalPort;

            if (isTestServer && feature is null && localPort == 0)
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            bool isAppChannelListener = feature is not null
                || (isTestServer && configuredPort > 0 && localPort == configuredPort);

            if (isAppChannelListener && !IsLoopbackConnection(context.Connection, isTestServer))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            string normalizedPath = NormalizePath(context.Request.PathBase.Add(context.Request.Path).Value);
            bool isShared = policy.IsSharedOperatorPath?.Invoke(normalizedPath) ?? false;
            bool isCallback = policy.IsCallbackPath(normalizedPath)
                || discoveredTopicRoutes.Value.Contains(normalizedPath);

            if (isAppChannelListener)
            {
                if (!isCallback && !isShared)
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }
            }
            else if (isCallback)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await next(context).ConfigureAwait(false);
        });

        return app;
    }

    /// <summary>Normalizes a request or route-pattern path to canonical leading-slash form without trailing slashes.</summary>
    /// <param name="path">The raw path value.</param>
    /// <returns>The normalized path.</returns>
    internal static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "/";
        }

        string trimmed = path.Trim().Trim('/');
        return trimmed.Length == 0 ? "/" : "/" + trimmed;
    }

    private static HashSet<string> CollectTopicRoutes(IEndpointRouteBuilder endpoints)
    {
        HashSet<string> routes = new(StringComparer.OrdinalIgnoreCase);
        foreach (EndpointDataSource dataSource in endpoints.DataSources)
        {
            foreach (Endpoint endpoint in dataSource.Endpoints)
            {
                if (endpoint is RouteEndpoint routeEndpoint
                    && (endpoint.Metadata.GetMetadata<ITopicMetadata>() is not null
                        || endpoint.Metadata.Any(static metadata => string.Equals(
                            metadata.GetType().FullName,
                            DeclarativeSidecarMetadataTypeName,
                            StringComparison.Ordinal))))
                {
                    routes.Add(NormalizePath(routeEndpoint.RoutePattern.RawText));
                }
            }
        }

        return routes;
    }

    private static bool IsLoopbackConnection(ConnectionInfo connection, bool isTestServer)
    {
        IPAddress? local = connection.LocalIpAddress;
        IPAddress? remote = connection.RemoteIpAddress;

        if (local is not null && !IsLoopbackIp(local))
        {
            return false;
        }

        if (remote is not null && !IsLoopbackIp(remote))
        {
            return false;
        }

        if (local is null || remote is null)
        {
            return isTestServer;
        }

        return true;
    }

    private static bool IsLoopbackIp(IPAddress address)
    {
        IPAddress normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return IPAddress.IsLoopback(normalized);
    }

    private static void ListenForPublicAddress(KestrelServerOptions kestrel, BindingAddress address)
    {
        static void ApplyScheme(ListenOptions options, string scheme)
        {
            if (string.Equals(scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                _ = options.UseHttps();
            }
        }

        if (address.IsUnixPipe)
        {
            kestrel.ListenUnixSocket(address.UnixPipePath, options => ApplyScheme(options, address.Scheme));
            return;
        }

        if (address.IsNamedPipe)
        {
            kestrel.ListenNamedPipe(address.NamedPipeName, options => ApplyScheme(options, address.Scheme));
            return;
        }

        if (address.Host is "*" or "+" or "[::]")
        {
            kestrel.ListenAnyIP(address.Port, options => ApplyScheme(options, address.Scheme));
            return;
        }

        if (string.Equals(address.Host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            kestrel.ListenLocalhost(address.Port, options => ApplyScheme(options, address.Scheme));
            return;
        }

        string hostCandidate = address.Host.Length >= 2 && address.Host[0] == '[' && address.Host[^1] == ']'
            ? address.Host[1..^1]
            : address.Host;
        if (IPAddress.TryParse(hostCandidate, out IPAddress? ip))
        {
            kestrel.Listen(ip, address.Port, options => ApplyScheme(options, address.Scheme));
            return;
        }

        kestrel.ListenAnyIP(address.Port, options => ApplyScheme(options, address.Scheme));
    }
}
