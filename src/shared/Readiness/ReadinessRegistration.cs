using System.Globalization;
using System.Net;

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
    /// <param name="builder">The web application builder for the host.</param>
    /// <param name="includeSearch">Whether this host probes the Memories search dependency.</param>
    internal static void AddFoldersReadiness(this WebApplicationBuilder builder, bool includeSearch)
    {
        ArgumentNullException.ThrowIfNull(builder);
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

        Uri address = ResolveDaprInvokeBaseAddress(
            configuration["DAPR_HTTP_ENDPOINT"],
            configuration["DAPR_HTTP_PORT"]);
        string? daprToken = ValidateDaprApiToken(configuration["DAPR_API_TOKEN"]);

        builder.Services.AddSingleton<IReadinessSnapshotSource>(sp =>
        {
            HttpClient client = new(new SocketsHttpHandler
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
            try
            {
                if (daprToken is not null)
                {
                    client.DefaultRequestHeaders.Add("dapr-api-token", daprToken);
                }

                return new LiveReadinessSnapshotSource(sp.GetRequiredService<DaprClient>(), client,
                    sp.GetRequiredService<ReadinessObservations>(), sp.GetRequiredService<IUtcClock>(),
                    TimeSpan.FromSeconds(lifetime), tenants, eventStore, memories);
            }
            catch
            {
                client.Dispose();
                throw;
            }
        });
    }

    private static Uri ResolveDaprInvokeBaseAddress(string? configuredEndpoint, string? configuredPort)
    {
        Uri rawEndpoint;
        if (string.IsNullOrWhiteSpace(configuredEndpoint))
        {
            int port = 3500;
            if (!string.IsNullOrWhiteSpace(configuredPort)
                && (!int.TryParse(configuredPort.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port)
                    || port < 1
                    || port > IPEndPoint.MaxPort))
            {
                throw new InvalidOperationException("Readiness requires a local Dapr HTTP endpoint.");
            }

            rawEndpoint = new Uri($"http://localhost:{port.ToString(CultureInfo.InvariantCulture)}/", UriKind.Absolute);
        }
        else if (!Uri.TryCreate(configuredEndpoint.Trim(), UriKind.Absolute, out Uri? parsed)
            || !parsed.IsLoopback
            || parsed.Scheme is not ("http" or "https")
            || parsed.UserInfo.Length != 0
            || parsed.AbsolutePath is not ("/" or "")
            || parsed.Query.Length != 0
            || parsed.Fragment.Length != 0)
        {
            throw new InvalidOperationException("Readiness requires a local Dapr HTTP endpoint.");
        }
        else
        {
            rawEndpoint = parsed;
        }

        return new Uri(rawEndpoint, "/v1.0/invoke/");
    }

    private static string? ValidateDaprApiToken(string? rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return null;
        }

        string trimmed = rawToken.Trim();
        foreach (char character in trimmed)
        {
            if ((character < 0x20 && character != '\t') || character >= 0x7F)
            {
                throw new InvalidOperationException("DAPR_API_TOKEN contains invalid HTTP header characters.");
            }
        }

        return trimmed;
    }
}
