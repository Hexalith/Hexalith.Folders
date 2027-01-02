using Hexalith.Folders.Server;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.EventStore.ServiceDefaults.Routing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using System.Security.Cryptography;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Hexalith.Folders.Server.Tests;

/// <summary>Creates a production-composed host with isolated, non-secret OIDC settings.</summary>
internal static class FoldersProductionTestHost
{
    /// <summary>Creates the actual production service graph without an external listener.</summary>
    /// <param name="settings">Optional non-secret settings applied before actual host registration.</param>
    /// <param name="environmentName">The environment used by the actual host.</param>
    /// <param name="useCallbackCatalog">Whether to install the immutable callback catalog for isolated component tests.</param>
    /// <param name="callbackTenant">The tenant bound to the optional callback catalog.</param>
    /// <returns>A builder ready for pipeline composition and startup.</returns>
    internal static WebApplicationBuilder CreateBuilder(IReadOnlyDictionary<string, string?>? settings = null,
        string environmentName = "Production", bool useCallbackCatalog = true, string callbackTenant = "tenant-a")
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = environmentName,
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:JwtBearer:Authority"] = "https://identity.example.test/realms/folders",
            ["Authentication:JwtBearer:Issuer"] = "https://identity.example.test/realms/folders",
            ["Authentication:JwtBearer:Audience"] = "folders",
            ["Authentication:JwtBearer:AllowedAlgorithms:0"] = "RS256",
            ["Authentication:RouteCatalogWorkload:Audience"] = "folders",
            ["Authentication:RouteCatalogWorkload:AllowedCallers:0"] = "catalog-controller",
            ["Authentication:FoldersProvisioningLookup:Audience"] = "folders",
            ["Authentication:FoldersProvisioningLookup:AllowedCallers:0"] = "folders-workers",
            [DaprAppChannelToken.ConfigurationKey] = "test-sidecar-token",
            ["Folders:Dapr:AppChannelPort"] = "8081",
        });
        if (settings is not null) builder.Configuration.AddInMemoryCollection(settings);
        builder.WebHost.UseTestServer();
        builder.Host.ConfigureHostOptions(static options => options.ShutdownTimeout = TimeSpan.FromSeconds(1));
        builder.AddFoldersServerHost();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.Configure<LoggerFilterOptions>(static options =>
        {
            string? consoleProvider = typeof(ConsoleLoggerProvider).FullName;
            options.Rules.Add(new LoggerFilterRule(consoleProvider, "Microsoft.AspNetCore", LogLevel.Warning, null));
            options.Rules.Add(new LoggerFilterRule(consoleProvider, "Microsoft.Hosting", LogLevel.Warning, null));
            options.Rules.Add(new LoggerFilterRule(consoleProvider, "Microsoft.Extensions.Hosting", LogLevel.Warning, null));
            options.Rules.Add(new LoggerFilterRule(consoleProvider, "Hexalith.EventStore.Client.Projections.DaprReadModelStore", LogLevel.Warning, null));
        });
        foreach (ServiceDescriptor hosted in builder.Services
            .Where(static descriptor => descriptor.ServiceType == typeof(IHostedService)
                && string.Equals(descriptor.ImplementationType?.Name, "DomainSharedProjectionScratchCleanupService", StringComparison.Ordinal))
            .ToArray())
        {
            builder.Services.Remove(hosted);
        }
        if (useCallbackCatalog)
        {
            builder.Services.Configure<RouteCatalogHostOptions>(options => options.Identity = new("folders", "folders",
                Convert.ToHexStringLower(SHA256.HashData("folders-source-fixture-inventory"u8)),
                Convert.ToHexStringLower(SHA256.HashData("isolated-test-server"u8)),
                Convert.ToHexStringLower(SHA256.HashData("rsa-workload-callback-fixture"u8))));
            builder.Services.AddSingleton<FoldersCallbackRouteCatalog>(services => new(services,
                () => services.GetRequiredService<EventStoreDomainServiceEndpointSource>().Endpoints!.DataSources
                    .SelectMany(source => source.Endpoints), tenant: callbackTenant));
            builder.Services.AddSingleton<IRouteCatalogAuthority>(services => services.GetRequiredService<FoldersCallbackRouteCatalog>());
        }
        return builder;
    }
}
