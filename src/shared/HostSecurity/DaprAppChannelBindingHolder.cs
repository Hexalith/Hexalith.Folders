using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Hexalith.Folders.HostSecurity;

/// <summary>Caches the startup-validated Dapr app-channel listener binding settings for the lifetime of the host.</summary>
internal sealed class DaprAppChannelBindingHolder
{
    private readonly Lock _gate = new();
    private DaprAppChannelBindingSettings? _resolved;

    /// <summary>Validates and captures the listener binding settings once at startup, returning the cached instance thereafter.</summary>
    /// <param name="configuration">Host configuration.</param>
    /// <param name="environment">Host environment.</param>
    /// <param name="requireAppApiToken">Whether <c>APP_API_TOKEN</c> is mandatory outside Development.</param>
    /// <returns>The startup-validated listener binding settings.</returns>
    public DaprAppChannelBindingSettings GetOrResolve(
        IConfiguration configuration,
        IHostEnvironment environment,
        bool requireAppApiToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        DaprAppChannelBindingSettings? current = Volatile.Read(ref _resolved);
        if (current is not null)
        {
            return current;
        }

        lock (_gate)
        {
            current = _resolved;
            if (current is not null)
            {
                return current;
            }

            current = DaprAppChannelBindingSettings.ValidateAndResolve(configuration, environment, requireAppApiToken);
            Volatile.Write(ref _resolved, current);
            return current;
        }
    }
}
