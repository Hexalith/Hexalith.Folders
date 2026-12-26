using Dapr.Client;

using Hexalith.EventStore.DomainService;
using Hexalith.Folders.Observability;
using Hexalith.Folders.Projections.TenantAccess;

using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Hexalith.Folders.Readiness;

/// <summary>Registers active probes with a bounded transport independent of product traffic.</summary>
internal static class ReadinessRegistration
{
    /// <summary>Registers only the invocation routes available to this host.</summary>
    internal static void AddFoldersReadiness(this WebApplicationBuilder builder, bool includeSearch)
    {
        IConfiguration configuration = builder.Configuration;
        int lifetime = configuration.GetValue("Folders:Readiness:ObservationLifetimeSeconds", 30);
        if (lifetime is < 1 or > 3600)
        {
            throw new InvalidOperationException("Readiness observation lifetime must be between 1 and 3600 seconds.");
        }

        string AppId(string name, string stable)
        {
            string target = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Test")
                ? configuration[$"Folders:Readiness:{name}AppId"] ?? stable : stable;
            if (target != stable && (!target.StartsWith(stable + "-", StringComparison.Ordinal)
                || target.Length > 63 || target.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')))
            {
                throw new InvalidOperationException("Invalid isolated readiness app ID.");
            }

            return target;
        }

        string tenants = AppId("Tenants", "tenants");
        string eventStore = AppId("EventStore", "eventstore");
        string? memories = includeSearch ? AppId("Memories", "memories") : null;
        builder.Services.AddSingleton<ReadinessObservations>();
        builder.Services.AddHealthChecks().AddEventStoreDomainStateStoreHealthCheck("folders", tags: ["ready"]);
        builder.Services.PostConfigure<HealthCheckServiceOptions>(options =>
        {
            foreach (HealthCheckRegistration check in options.Registrations.Where(x => x.Tags.Contains("ready")))
            {
                if (check.Name is "route-catalog" or "dapr-statestore-folders")
                {
                    var create = check.Factory;
                    check.Factory = services => new DependencyReadinessCheck(create(services));
                }

                if (check.Timeout == Timeout.InfiniteTimeSpan || check.Timeout > TimeSpan.FromSeconds(3))
                {
                    check.Timeout = TimeSpan.FromSeconds(3);
                }
            }
        });

        string? configuredEndpoint = configuration["DAPR_HTTP_ENDPOINT"];
        string? configuredPort = configuration["DAPR_HTTP_PORT"];
        string endpoint = string.IsNullOrWhiteSpace(configuredEndpoint)
            ? $"http://localhost:{(string.IsNullOrWhiteSpace(configuredPort) ? "3500" : configuredPort.Trim())}"
            : configuredEndpoint.Trim();
        if (!Uri.TryCreate(endpoint.TrimEnd('/') + "/v1.0/invoke/", UriKind.Absolute, out Uri? address)
            || !address.IsLoopback || address.Scheme is not ("http" or "https") || address.UserInfo.Length != 0)
        {
            throw new InvalidOperationException("Readiness requires a local Dapr HTTP endpoint.");
        }

        string? daprToken = configuration["DAPR_API_TOKEN"];
        builder.Services.AddSingleton<IReadinessSnapshotSource>(sp =>
        {
            var client = new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false,
                // 8 concurrent /ready requests fan out to up to 3 upstream probes each (24 total).
                // Keep enough loopback connections so a stalled optional probe cannot starve EventStore.
                MaxConnectionsPerServer = 32,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            })
            {
                BaseAddress = address,
                MaxResponseContentBufferSize = 32768,
            };
            if (daprToken is { Length: > 0 })
            {
                client.DefaultRequestHeaders.Add("dapr-api-token", daprToken);
            }

            return new LiveReadinessSnapshotSource(sp.GetRequiredService<DaprClient>(), client,
                sp.GetRequiredService<ReadinessObservations>(), sp.GetRequiredService<IUtcClock>(),
                TimeSpan.FromSeconds(lifetime), tenants, eventStore, memories);
        });
    }
}
