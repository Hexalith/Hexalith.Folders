using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Hexalith.Folders.HostSecurity;

/// <summary>Validates loopback Dapr app-channel configuration before Kestrel binds sockets.</summary>
internal sealed class DaprAppChannelStartupValidator : IHostedLifecycleService
{
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;
    private readonly DaprAppChannelRoutePolicy _policy;

    /// <summary>Initializes a new instance of the <see cref="DaprAppChannelStartupValidator"/> class.</summary>
    /// <param name="configuration">Host configuration.</param>
    /// <param name="environment">Host environment.</param>
    /// <param name="policy">Host Dapr channel route policy.</param>
    public DaprAppChannelStartupValidator(
        IConfiguration configuration,
        IHostEnvironment environment,
        DaprAppChannelRoutePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(policy);
        _configuration = configuration;
        _environment = environment;
        _policy = policy;
    }

    /// <inheritdoc />
    public Task StartingAsync(CancellationToken cancellationToken)
    {
        _ = DaprAppChannelBindingSettings.ValidateAndResolve(_configuration, _environment, _policy.RequireAppApiToken);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
