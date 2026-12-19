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

        builder.Services.AddSingleton<IReadinessSnapshotSource>(sp =>
        {
            string endpoint = configuration["DAPR_HTTP_ENDPOINT"] ?? $"http://localhost:{configuration["DAPR_HTTP_PORT"] ?? "3500"}";
            var address = new Uri(endpoint.TrimEnd('/') + "/v1.0/invoke/");
            if (!address.IsLoopback || address.Scheme is not ("http" or "https") || address.UserInfo.Length != 0)
            {
                throw new InvalidOperationException("Readiness requires a local Dapr HTTP endpoint.");
            }

            var client = new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false,
                MaxConnectionsPerServer = 8,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            })
            {
                BaseAddress = address,
                MaxResponseContentBufferSize = 32768,
            };
            if (configuration["DAPR_API_TOKEN"] is { Length: > 0 } token)
            {
                client.DefaultRequestHeaders.Add("dapr-api-token", token);
            }

            return new LiveReadinessSnapshotSource(sp.GetRequiredService<DaprClient>(), client,
                sp.GetRequiredService<ReadinessObservations>(), sp.GetRequiredService<IUtcClock>(),
                TimeSpan.FromSeconds(lifetime), tenants, eventStore, memories);
        });
    }
}
