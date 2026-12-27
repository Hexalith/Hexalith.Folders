using Hexalith.Folders.Ingress;

using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.Folders.CredentialFileConfiguration;
using Hexalith.Folders.CredentialFiles;
using Hexalith.Folders.HostSecurity;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Commons.ServiceDefaults;
using Hexalith.Folders.Observability;
using Hexalith.Folders.Readiness;
using Hexalith.Folders.Workers.SemanticIndexing;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Hexalith.Folders.Workers;

/// <summary>Composes the actual Workers host with shared durable tenant authority.</summary>
public static partial class FoldersWorkersHostComposition
{
    private const string ConfidentialKeyConfigFilePathKey = "Folders:Confidentiality:KeyConfigFilePath";
    private const string ConfidentialKeyConfigPermissionPolicyKey = "Folders:Confidentiality:KeyConfigPermissionPolicy";
    private const string ConfidentialKeyReloadLoggerServiceKey = "Folders:Confidentiality:ReloadLogger";

    /// <summary>Registers observability, callbacks, and the EventStore tenant projection store.</summary>
    /// <param name="builder">The Workers application builder.</param>
    public static void AddFoldersWorkersHost(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        CredentialReloadLogger reloadLoggerBox = new();
        builder.Services.AddKeyedSingleton(ConfidentialKeyReloadLoggerServiceKey, reloadLoggerBox);
        LoadConfidentialKeyConfigFile(
            builder.Configuration,
            builder.Configuration,
            logger: null,
            onReloadRejected: reloadLoggerBox.Rejected,
            onNotificationFailed: reloadLoggerBox.NotificationFailed);

        // Preserve live ConfigurationManager reload watchers if downstream registration helpers inspect IConfiguration.
        builder.Services.AddSingleton<IConfiguration>(builder.Configuration);

        builder.AddFoldersReadiness(includeSearch: false);
        builder.AddHexalithServiceDefaults(static options =>
        {
            options.ServiceName = FolderTelemetryNames.ServiceName;
            options.ActivitySourceNames.Add(FolderTelemetryNames.ActivitySourceName);
            options.MeterNames.Add(FolderTelemetryNames.MeterName);
            options.ConfigureHealthChecks.Add(healthChecks =>
                healthChecks.AddCheck<MonitoredSnapshotReadinessCheck>(
                    "monitored-snapshots",
                    tags: [options.ReadinessTag]));
        });
        builder.Services.AddFoldersIngress(
            builder.Configuration,
            permits: 200,
            windowSeconds: 10,
            concurrency: 32,
            bodyLimit: 1_048_576,
            isAppChannel: static context => context.Features.Get<IDaprAppChannelConnectionFeature>() is not null);
        builder.Services.AddFoldersTenantEventWorkers();
        builder.Services.AddEventStoreHttpHostSecurity();
        Hexalith.EventStore.ServiceDefaults.Routing.DevelopmentRouteCatalogBootstrap.AddEventStoreDevelopmentRouteCatalogBootstrap(
            builder.Services, builder.Configuration, async (_, token) =>
            {
                var actual = await Hexalith.EventStore.ServiceDefaults.Routing.DevelopmentRouteCatalogInputs.CaptureAsync(builder.Configuration,
                    builder.Configuration["EventStore:DomainService:AppId"] ?? FoldersWorkersModule.AppId,
                    [], [], [], [], [], token).ConfigureAwait(false);
                var executable = typeof(FoldersWorkersHostComposition).Assembly;
                return actual with
                {
                    ExecutableOwners = new Dictionary<string, string>
                    {
                        [executable.FullName!] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(executable.Location))),
                    }
                };
            });
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore, EventStoreFolderTenantAccessProjectionStore>();
        builder.ConfigureFoldersDaprAppChannel(requireAppApiToken: true, IsWorkersCallbackPath);
    }

    /// <summary>Composes the Workers HTTP boundary, channel callbacks and exact probes.</summary>
    /// <param name="app">The built Workers host.</param>
    /// <returns>The same host.</returns>
    public static WebApplication UseFoldersWorkersPipeline(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (app.Services.GetKeyedService<CredentialReloadLogger>(ConfidentialKeyReloadLoggerServiceKey) is { } reloadLoggerBox
            && app.Services.GetService<ILoggerFactory>() is { } loggerFactory)
        {
            reloadLoggerBox.Attach(loggerFactory.CreateLogger(typeof(FoldersWorkersHostComposition)));
        }

        app.UseFoldersDaprAppChannelBoundary();
        app.UseAuthentication();
        app.UseEventStoreHttpHostSecurity();
        app.UseAuthorization();
        app.UseFoldersIngress();
        app.UseCloudEvents();
        if (!app.Configuration.GetValue<bool>("Dapr:DeclarativeSubscriptions"))
        {
            app.MapSubscribeHandler().RequireEventStoreChannel();
        }
        app.MapFoldersTenantEventWorkerEndpoints();
        app.MapFoldersProbeEndpoints(EventStoreWorkloadAuthenticationDefaults.SidecarChannelPolicy);
        return app;
    }

    private static bool IsWorkersCallbackPath(string normalizedPath)
        => string.Equals(normalizedPath, FoldersWorkersModule.TenantEventsRoute, StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, FoldersSemanticIndexingDefaults.DomainEventsRoute, StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/maintenance/folder-permissions/reset", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/ready", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/dapr", StringComparison.OrdinalIgnoreCase)
            || normalizedPath.StartsWith("/dapr/", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/actors", StringComparison.OrdinalIgnoreCase)
            || normalizedPath.StartsWith("/actors/", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Loads the optional mounted confidential key configuration file (<c>Folders:Confidentiality:KeyConfigFilePath</c>)
    /// through <see cref="OwnerOnlyJsonConfigurationSource"/> so both initial startup and live reloads are
    /// handle-verified against owner-only (<c>0600</c>) file invariants.
    /// </summary>
    /// <param name="configurationBuilder">The configuration builder to register the handle-verified JSON source on.</param>
    /// <param name="currentConfiguration">The current configuration used to read the file path and permission policy.</param>
    /// <param name="logger">Optional metadata-only logger notified if initial load or reload is rejected.</param>
    /// <param name="onReloadRejected">Optional metadata-only callback invoked when a live reload is rejected.</param>
    /// <param name="onNotificationFailed">Observer for post-publication subscriber failures.</param>
    /// <param name="platform">Optional credential-file platform seam for hermetic tests.</param>
    /// <exception cref="UnsafeCredentialFileException">
    /// Thrown with the constant metadata-only diagnostic when the permission policy is invalid or the initial
    /// key configuration file fails owner-only verification or JSON parsing.
    /// </exception>
    internal static void LoadConfidentialKeyConfigFile(
        IConfigurationBuilder configurationBuilder,
        IConfiguration currentConfiguration,
        ILogger? logger = null,
        Action<CredentialFileFailureReason>? onReloadRejected = null,
        ICredentialFilePlatform? platform = null,
        Action<string>? onNotificationFailed = null)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        ArgumentNullException.ThrowIfNull(currentConfiguration);

        string? confidentialKeysFile = currentConfiguration[ConfidentialKeyConfigFilePathKey];
        if (string.IsNullOrWhiteSpace(confidentialKeysFile))
        {
            return;
        }

        CredentialFilePermissionPolicy policy = ParseKeyConfigPermissionPolicy(
            currentConfiguration[ConfidentialKeyConfigPermissionPolicyKey],
            logger);

        Action<CredentialFileFailureReason>? combinedReloadCallback = logger is null
            ? onReloadRejected
            : reason =>
            {
                CredentialReloadDiagnostics.Rejected(logger, CredentialFileConstants.RejectionMessage, reason);
                onReloadRejected?.Invoke(reason);
            };

        try
        {
            configurationBuilder.Add(new OwnerOnlyJsonConfigurationSource(
                confidentialKeysFile,
                policy,
                reloadOnChange: true,
                platform: platform,
                onReloadRejected: combinedReloadCallback,
                onNotificationFailed: type =>
                {
                    if (logger is not null)
                    {
                        CredentialReloadDiagnostics.NotificationFailed(logger, type);
                    }

                    onNotificationFailed?.Invoke(type);
                }));
        }
        catch (UnsafeCredentialFileException ex)
        {
            if (logger is not null)
            {
                LogConfidentialKeyLoadRejected(logger, CredentialFileConstants.RejectionMessage, ex.Reason);
            }

            throw;
        }
    }

    private static CredentialFilePermissionPolicy ParseKeyConfigPermissionPolicy(string? rawPolicy, ILogger? logger)
    {
        if (string.IsNullOrWhiteSpace(rawPolicy))
        {
            return CredentialFilePermissionPolicy.FailClosed;
        }

        string trimmed = rawPolicy.Trim();
        if (string.Equals(trimmed, nameof(CredentialFilePermissionPolicy.FailClosed), StringComparison.OrdinalIgnoreCase))
        {
            return CredentialFilePermissionPolicy.FailClosed;
        }

        if (string.Equals(trimmed, nameof(CredentialFilePermissionPolicy.RepairUnsafePermissions), StringComparison.OrdinalIgnoreCase))
        {
            return CredentialFilePermissionPolicy.RepairUnsafePermissions;
        }

        if (logger is not null)
        {
            LogConfidentialKeyLoadRejected(logger, CredentialFileConstants.RejectionMessage, CredentialFileFailureReason.InvalidFormat);
        }

        throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
    }

    [LoggerMessage(
        EventId = 13301,
        Level = LogLevel.Error,
        Message = "Confidential key configuration load rejected: {RejectionMessage} (reason: {FailureReason}).")]
    private static partial void LogConfidentialKeyLoadRejected(
        ILogger logger,
        string rejectionMessage,
        CredentialFileFailureReason failureReason);
}
