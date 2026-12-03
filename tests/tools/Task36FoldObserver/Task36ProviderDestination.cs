using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;

using Hexalith.Folders.Providers.Shared;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Task36FoldObserver;

/// <summary>Maps only the synthetic Forgejo authority to its disposable, TLS-authenticated container socket.</summary>
internal static class Task36ProviderDestination
{
    internal const string Host = "forgejo.task36.fixture.test";
    private static readonly IPAddress SyntheticAddress = IPAddress.Parse("8.8.8.8");

    // The same observer runs in EventStore, where the Folders assembly is absent and this path is unused.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Configure(IServiceCollection services, string fixturePort)
    {
        if (!int.TryParse(fixturePort, NumberStyles.None, CultureInfo.InvariantCulture, out int port)
            || port is <= 0 or > 65535)
        {
            throw new InvalidOperationException("The disposable Forgejo TLS port is required.");
        }

        ProviderDestinationPolicy policy = new(
            new FoldersProviderDestinationOptions { AllowedPorts = [port] },
            (host, token) =>
            {
                token.ThrowIfCancellationRequested();
                return host == Host
                    ? Task.FromResult(new[] { SyntheticAddress })
                    : throw new ProviderDestinationProhibitedException();
            },
            async (endpoint, token) =>
            {
                if (!endpoint.Address.Equals(SyntheticAddress) || endpoint.Port != port)
                {
                    throw new ProviderDestinationProhibitedException();
                }

                Socket socket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port), token).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            });
        services.Replace(ServiceDescriptor.Singleton(policy));
    }
}
