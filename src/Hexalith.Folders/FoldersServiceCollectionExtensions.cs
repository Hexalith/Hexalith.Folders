using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Client.Streams;
using Dapr.Client;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Observability;
using Hexalith.EventStore.Client.Registration;
using Hexalith.Folders.Projections.OperationalStatus;
using Hexalith.Folders.Projections.SemanticIndexing;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Providers.Credentials;
using Hexalith.Folders.Providers.Forgejo;
using Hexalith.Folders.Providers.GitHub;
using Hexalith.Folders.Providers.RateLimiting;
using Hexalith.Folders.Providers.Shared;
using Hexalith.Folders.Queries.Audit;
using Hexalith.Folders.Queries.ContextSearch;
using Hexalith.Folders.Queries.FileContext;
using Hexalith.Folders.Queries.FolderAccess;
using Hexalith.Folders.Queries.Folders;
using Hexalith.Folders.Queries.OpsConsole;
using Hexalith.Folders.Queries.ProviderReadiness;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexalith.Folders;

public static class FoldersServiceCollectionExtensions
{
    public static IServiceCollection AddFoldersTenantAccess(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<TenantAccessOptions>().BindConfiguration(TenantAccessOptions.SectionName);
        services.AddOptions<FoldersTenantEventOptions>().BindConfiguration(FoldersTenantEventOptions.SectionName).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<FoldersTenantEventOptions>, FoldersTenantEventOptionsValidator>());
        services.TryAddSingleton<IUtcClock, SystemUtcClock>();
        services.TryAddSingleton<IFolderTenantAccessProjectionStore, InMemoryFolderTenantAccessProjectionStore>();
        services.TryAddSingleton(static sp => sp.GetRequiredService<IOptions<TenantAccessOptions>>().Value);
        services.TryAddSingleton(static sp => sp.GetRequiredService<IOptions<FoldersTenantEventOptions>>().Value);
        services.TryAddSingleton<TenantAccessAuthorizer>();
        services.TryAddSingleton<FolderTenantAccessHandler>();
        services.TryAddSingleton<FoldersTenantAccessEventMapper>();

        return services;
    }

    // Opt-in in-memory IFolderRepository registration. Production AppHosts MUST register
    // a real EventStore-backed repository instead; isolated tests and explicit in-memory hosts call
    // this method explicitly so a production composition that forgets to register a
    // repository fails loud at startup rather than silently running on a dictionary.
    // Also ensures TimeProvider.System is available — the in-memory repository needs one
    // for projection observed-at timestamps and the constructor would otherwise resolve a
    // different default depending on whether the host registered one.
    public static IServiceCollection AddInMemoryFolderRepository(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IFolderRepository, InMemoryFolderRepository>();

        return services;
    }

    /// <summary>
    /// Registers <see cref="OrganizationAclTenantGate"/> as a scoped service over the host's
    /// registered <see cref="IOrganizationAclRepository"/>.
    /// </summary>
    /// <param name="services">The service collection to register the gate into.</param>
    /// <returns>The updated service collection.</returns>
    public static IServiceCollection AddOrganizationAclTenantGate(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddScoped<OrganizationAclTenantGate>();

        return services;
    }

    public static IServiceCollection AddFoldersEffectivePermissions(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddFoldersLayeredAuthorization();
        services.TryAddSingleton<EffectivePermissionsQueryHandler>();

        return services;
    }

    public static IServiceCollection AddFoldersLifecycleStatus(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddFoldersLayeredAuthorization();
        services.TryAddSingleton<IFolderLifecycleStatusReadModel, InMemoryFolderLifecycleStatusReadModel>();
        services.TryAddScoped<FolderLifecycleStatusQueryHandler>();
        services.TryAddSingleton<IBranchRefPolicyReadModel, InMemoryBranchRefPolicyReadModel>();
        services.TryAddSingleton<BranchRefPolicyQueryHandler>();
        services.TryAddSingleton<IWorkspaceLockStatusReadModel, InMemoryWorkspaceLockStatusReadModel>();
        services.TryAddSingleton<WorkspaceLockStatusQueryHandler>();
        services.TryAddSingleton<IWorkspaceStatusReadModel, InMemoryWorkspaceStatusReadModel>();
        services.TryAddSingleton<WorkspaceStatusQueryHandler>();
        services.TryAddSingleton<IWorkspaceTransitionEvidenceReadModel, InMemoryWorkspaceTransitionEvidenceReadModel>();
        services.TryAddSingleton<WorkspaceTransitionEvidenceQueryHandler>();
        services.TryAddSingleton<IWorkspaceCleanupStatusReadModel, InMemoryWorkspaceCleanupStatusReadModel>();
        services.TryAddSingleton<WorkspaceCleanupStatusQueryHandler>();
        services.TryAddSingleton<ITaskStatusReadModel, InMemoryTaskStatusReadModel>();
        services.TryAddSingleton<TaskStatusQueryHandler>();
        // This query reads IFolderRepository, which is request-scoped in the EventStore host.
        services.TryAddScoped<ListFolderAclEntriesQueryHandler>();

        return services;
    }

    /// <summary>Replaces process-local operational readers with EventStore-backed metadata views.</summary>
    public static IServiceCollection AddFoldersOperationalStatusPersistence(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddFoldersTenantAccess();
        services.AddEventStoreReadModelStore();
        services.TryAddSingleton(static sp => new OperationalStatusProjectionWriter(
            sp.GetRequiredService<SharedProjectionEpochCoordinator>(), sp.GetService<IUtcClock>(), sp.GetRequiredService<INativeSourceScanner>(),
            sp.GetService<Hexalith.Folders.Observability.ReadinessObservations>()));
        services.TryAddSingleton<EventStoreOperationalStatusReadModel>();
        services.RemoveAll<IFolderLifecycleStatusReadModel>();
        services.AddSingleton<IFolderLifecycleStatusReadModel>(static sp => sp.GetRequiredService<EventStoreOperationalStatusReadModel>());
        services.RemoveAll<IBranchRefPolicyReadModel>();
        services.AddSingleton<IBranchRefPolicyReadModel>(static sp => sp.GetRequiredService<EventStoreOperationalStatusReadModel>());
        services.RemoveAll<IWorkspaceLockStatusReadModel>();
        services.AddSingleton<IWorkspaceLockStatusReadModel>(static sp => sp.GetRequiredService<EventStoreOperationalStatusReadModel>());
        services.RemoveAll<IWorkspaceStatusReadModel>();
        services.AddSingleton<IWorkspaceStatusReadModel>(static sp => sp.GetRequiredService<EventStoreOperationalStatusReadModel>());
        services.RemoveAll<IWorkspaceCleanupStatusReadModel>();
        services.AddSingleton<IWorkspaceCleanupStatusReadModel>(static sp => sp.GetRequiredService<EventStoreOperationalStatusReadModel>());
        services.RemoveAll<ITaskStatusReadModel>();
        services.AddSingleton<ITaskStatusReadModel>(static sp => sp.GetRequiredService<EventStoreOperationalStatusReadModel>());
        return services;
    }

    /// <summary>Uses current EventStore-derived provider configuration and its approved target policies.</summary>
    public static IServiceCollection AddFoldersProviderBindingPersistence(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddEventStoreReadModelStore();
        services.TryAddSingleton<EventStoreProviderReadinessBindingReadModel>();
        services.TryAddSingleton<ConfiguredProviderReadinessBindingReader>();
        services.RemoveAll<IProviderReadinessBindingReader>();
        services.AddSingleton<IProviderReadinessBindingReader>(static sp => sp.GetRequiredService<ConfiguredProviderReadinessBindingReader>());
        services.RemoveAll<IProviderRepositoryTargetResolver>();
        services.AddSingleton<IProviderRepositoryTargetResolver, ConfiguredProviderRepositoryTargetResolver>();
        return services;
    }

    public static IServiceCollection AddFoldersOpsConsoleDiagnostics(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Layered authorization brings TenantAccessAuthorizer (tenant-scoped diagnostics) and
        // LayeredFolderAuthorizationService (folder/workspace-scoped diagnostics) plus IUtcClock.
        services.AddFoldersLayeredAuthorization();
        services.TryAddSingleton<IOpsConsoleDiagnosticsReadModel, InMemoryOpsConsoleDiagnosticsReadModel>();
        services.TryAddSingleton<TenantScopedDiagnosticsQueryHandler>();
        services.TryAddSingleton<FolderScopedDiagnosticsQueryHandler>();

        return services;
    }

    public static IServiceCollection AddFoldersAuditQueries(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddFoldersLayeredAuthorization();
        services.TryAddSingleton<InMemoryAuditTrailReadModel>();
        services.TryAddSingleton<IAuditTrailReadModel>(static sp => sp.GetRequiredService<InMemoryAuditTrailReadModel>());
        services.TryAddSingleton<AuditTrailQueryHandler>();
        services.TryAddSingleton<InMemoryAuditRecordReadModel>();
        services.TryAddSingleton<IAuditRecordReadModel>(static sp => sp.GetRequiredService<InMemoryAuditRecordReadModel>());
        services.TryAddSingleton<AuditRecordQueryHandler>();
        services.TryAddSingleton<InMemoryOperationTimelineReadModel>();
        services.TryAddSingleton<IOperationTimelineReadModel>(static sp => sp.GetRequiredService<InMemoryOperationTimelineReadModel>());
        services.TryAddSingleton<OperationTimelineQueryHandler>();
        services.TryAddSingleton<InMemoryOperationTimelineEntryReadModel>();
        services.TryAddSingleton<IOperationTimelineEntryReadModel>(static sp => sp.GetRequiredService<InMemoryOperationTimelineEntryReadModel>());
        services.TryAddSingleton<OperationTimelineEntryQueryHandler>();

        return services;
    }

    public static IServiceCollection AddFoldersFileContextQueries(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddFoldersLayeredAuthorization();
        services.TryAddSingleton<IWorkspaceFileSensitivityClassifier, WorkspaceFileSensitivityClassifier>();
        services.TryAddSingleton<IWorkspaceFileContextSource, UnavailableWorkspaceFileContextSource>();
        services.TryAddSingleton<WorkspaceFileContextQueryHandler>();

        return services;
    }

    /// <summary>
    /// Registers the Story 10.5 authorized context-search facade over the Memories search index. The egress source
    /// (<see cref="IFolderSearchSource"/>) and the bridge read model default to fail-safe <c>Unavailable</c>
    /// implementations; a host with a live Memories gateway (the Server) overrides <see cref="IFolderSearchSource"/>.
    /// Registered scoped so a live gateway backed by a typed HttpClient does not become a captive dependency.
    /// </summary>
    public static IServiceCollection AddFoldersContextSearchQueries(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddFoldersLayeredAuthorization();
        services.TryAddScoped<IFolderSearchSource, UnavailableFolderSearchSource>();
        services.TryAddScoped<ISemanticIndexingBridgeReadModel, UnavailableSemanticIndexingBridgeReadModel>();
        services.TryAddScoped<ContextSearchQueryHandler>();
        services.TryAddScoped<FolderIndexingStatusQueryHandler>();

        return services;
    }

    public static IServiceCollection AddFoldersSemanticIndexingBridge(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<InMemorySemanticIndexingBridgeStore>();
        services.TryAddSingleton<ISemanticIndexingBridgeReadModel>(static sp => sp.GetRequiredService<InMemorySemanticIndexingBridgeStore>());
        services.TryAddSingleton<ISemanticIndexingBridgeWriter>(static sp => sp.GetRequiredService<InMemorySemanticIndexingBridgeStore>());

        return services;
    }

    public static IServiceCollection AddFoldersProviderReadiness(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddFoldersTenantAccess();
        services.AddFoldersObservability();
        services.TryAddSingleton<IGitHubCredentialResolver, UnconfiguredGitHubCredentialResolver>();
        services.TryAddSingleton<IForgejoCredentialResolver, UnconfiguredForgejoCredentialResolver>();
        services.AddOptions<ProviderRateLimitingOptions>()
            .Configure<IServiceProvider>(static (options, provider) => provider.GetService<IConfiguration>()?
                .GetSection("Folders:Providers:RateLimiting").Bind(options))
            .Validate(static options => options.TenantLimit is > 0 and <= 30
                && options.GlobalLimit is > 0 and <= 60
                && options.MaximumRetries is >= 0 and <= 3
                && options.MaximumWait >= TimeSpan.Zero && options.MaximumWait <= TimeSpan.FromSeconds(10),
                "Provider quotas and retry budgets must remain within the I-8 limits.")
            .ValidateOnStart();
        services.TryAddSingleton<IProviderRateLimiter, TokenBucketProviderRateLimiter>();
        services.AddOptions<GitHubTransportOptions>()
            .Configure<IServiceProvider>(static (options, provider) => provider.GetService<IConfiguration>()?
                .GetSection(GitHubTransportOptions.SectionName).Bind(options))
            .Validate(static options => options.RequestTimeout >= TimeSpan.FromSeconds(1)
                && options.RequestTimeout <= TimeSpan.FromMinutes(2),
                "GitHub RequestTimeout must be between 1 and 120 seconds.")
            .ValidateOnStart();
        services.AddFoldersProviderDestinationPolicy();
        services.TryAddSingleton<IGitHubApiClientFactory, OctokitGitHubApiClientFactory>();
        services.AddHttpClient(ForgejoHttpApiClientFactory.HttpClientName).RemoveAllLoggers();
        if (!services.Any(static descriptor => descriptor.ServiceType == typeof(IHttpMessageHandlerBuilderFilter)
            && descriptor.ImplementationType == typeof(ForgejoHttpMessageHandlerBuilderFilter)))
        {
            // The first filter owns the entire Forgejo pipeline. Later host filters may wrap the primary.
            services.Insert(0, ServiceDescriptor.Singleton<IHttpMessageHandlerBuilderFilter, ForgejoHttpMessageHandlerBuilderFilter>());
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<HttpClientFactoryOptions>, ForgejoHttpClientOptionsPostConfigure>());
        services.TryAddSingleton<IForgejoApiClientFactory>(static sp => new ForgejoHttpApiClientFactory(
            sp.GetRequiredService<IHttpMessageHandlerFactory>(),
            sp.GetRequiredService<IOptionsMonitor<HttpClientFactoryOptions>>(),
            sp.GetRequiredService<IProviderRateLimiter>()));
        services.TryAddSingleton<IProviderCapabilityAuthorizer, ProviderReadinessCapabilityAuthorizer>();
        services.TryAddSingleton<IProviderRepositoryTargetResolver, UnconfiguredProviderRepositoryTargetResolver>();
        services.TryAddSingleton<IProviderOperationSourceResolver, UnconfiguredProviderOperationSourceResolver>();
        services.TryAddSingleton<IProviderOperationOutcomeStore, UnconfiguredProviderOperationOutcomeStore>();
        services.TryAddSingleton(TimeProvider.System);
        NormalizeForgejoProviderRegistration(services, preserveInstance: true);
        NormalizeGitHubProviderRegistration(services, preserveInstance: true);
        services.TryAddSingleton<IProviderCapabilityResolver, DefaultProviderCapabilityResolver>();
        services.TryAddSingleton<IProviderCapabilityEvidenceStore, InMemoryProviderCapabilityEvidenceStore>();
        services.TryAddSingleton<ProviderCapabilityDiscoveryService>();
        services.TryAddSingleton<IProviderReadinessBindingReader, InMemoryProviderReadinessBindingReadModel>();
        services.TryAddSingleton<InMemoryProviderReadinessEvidenceStore>();
        services.TryAddSingleton<IProviderReadinessEvidenceStore>(static sp => sp.GetRequiredService<InMemoryProviderReadinessEvidenceStore>());
        services.TryAddSingleton<IProviderSupportEvidenceReadModel>(static sp => sp.GetRequiredService<InMemoryProviderReadinessEvidenceStore>());
        services.TryAddSingleton(static sp => new ProviderReadinessValidationService(
            sp.GetRequiredService<TenantAccessAuthorizer>(),
            sp.GetRequiredService<IProviderReadinessBindingReader>(),
            sp.GetRequiredService<ProviderCapabilityDiscoveryService>(),
            sp.GetRequiredService<IProviderReadinessEvidenceStore>(),
            sp.GetRequiredService<IUtcClock>(),
            sp.GetService<ILogger<ProviderReadinessValidationService>>(),
            sp.GetRequiredService<ProviderDestinationPolicy>(),
            sp.GetService<Observability.ReadinessObservations>()));
        services.TryAddSingleton<ProviderSupportEvidenceQueryHandler>();
        services.TryAddSingleton<GetProviderBindingQueryHandler>();

        return services;
    }

    /// <summary>Registers the common provider egress policy once for any Folders host composition.</summary>
    internal static void AddFoldersProviderDestinationPolicy(this IServiceCollection services)
    {
        if (services.Any(static descriptor => descriptor.ServiceType == typeof(IValidateOptions<FoldersProviderDestinationOptions>)
            && descriptor.ImplementationType == typeof(ProviderDestinationOptionsValidator)))
        {
            return;
        }

        services.AddOptions<FoldersProviderDestinationOptions>()
            .Configure<IServiceProvider>(static (options, provider) =>
            {
                IConfiguration? configuration = provider.GetService<IConfiguration>();
                if (configuration is null)
                {
                    return;
                }

                IConfigurationSection section = configuration.GetSection(FoldersProviderDestinationOptions.SectionName);
                IConfigurationSection[] children = section.GetChildren().ToArray();
                IConfigurationSection? allowedPorts = children.FirstOrDefault(static child => string.Equals(
                    child.Key, nameof(FoldersProviderDestinationOptions.AllowedPorts), StringComparison.OrdinalIgnoreCase));
                IConfigurationSection? privateDestinations = children.FirstOrDefault(static child => string.Equals(
                    child.Key, nameof(FoldersProviderDestinationOptions.PrivateDestinations), StringComparison.OrdinalIgnoreCase));
                // The JSON provider represents an empty array as an empty string, while a present null key has no contents.
                string? privateDestinationsValue = null;
                bool hasDirectValue = privateDestinations is not null
                    && TryGetEffectiveCollectionValue(configuration, privateDestinations, out privateDestinationsValue);
                if (section.Value is not null || (hasDirectValue && privateDestinationsValue is not ""))
                {
                    throw InvalidSettings();
                }

                try
                {
                    if (allowedPorts is null)
                    {
                        section.Bind(options, static binder => binder.ErrorOnUnknownConfiguration = true);
                    }
                    else
                    {
                        // Bind all other fields normally, but never let the binder merge port entries
                        // across providers or append them to the HTTPS default.
                        options.AllowedPorts = [];
                        using ConfigurationManager destination = new();
                        destination.AddInMemoryCollection(section.AsEnumerable(makePathsRelative: true)
                            .Where(entry => !string.Equals(entry.Key, allowedPorts.Key, StringComparison.OrdinalIgnoreCase)
                                && !entry.Key.StartsWith(allowedPorts.Key + ConfigurationPath.KeyDelimiter, StringComparison.OrdinalIgnoreCase))
                            .Concat(WinningPortValues(configuration, allowedPorts)));
                        destination.Bind(options, static binder => binder.ErrorOnUnknownConfiguration = true);
                    }

                    if (hasDirectValue && privateDestinationsValue is "")
                    {
                        // Configuration children can survive an empty array from a higher-priority provider.
                        options.PrivateDestinations = [];
                    }
                }
                catch (InvalidOperationException)
                {
                    // Binder conversion failures can contain raw configuration values.
                    throw InvalidSettings();
                }

                static OptionsValidationException InvalidSettings()
                    => new(Options.DefaultName, typeof(FoldersProviderDestinationOptions),
                        [ProviderDestinationOptionsValidator.InvalidSettingsMessage]);

                static IEnumerable<KeyValuePair<string, string?>> WinningPortValues(
                    IConfiguration configuration, IConfigurationSection collection)
                {
                    if (configuration is IConfigurationRoot root)
                    {
                        foreach (IConfigurationProvider source in PortProvidersByPriority(root))
                        {
                            // An opaque chain can collapse a winning null into absence, even
                            // while its parent enumeration still lists the configured key.
                            if (source is ChainedConfigurationProvider
                                && source.GetChildKeys([], ConfigurationPath.GetParentPath(collection.Path))
                                    .Contains(collection.Key, StringComparer.OrdinalIgnoreCase))
                            {
                                throw InvalidSettings();
                            }

                            if (source.TryGet(collection.Path, out _))
                            {
                                // Port permissions cannot be an empty array, null, or a scalar.
                                throw InvalidSettings();
                            }

                            string[] childKeys = source.GetChildKeys([], collection.Path)
                                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                            if (childKeys.Length == 0)
                            {
                                continue;
                            }

                            foreach (string key in childKeys)
                            {
                                if (!source.TryGet(ConfigurationPath.Combine(collection.Path, key), out string? value)
                                    || value is null)
                                {
                                    throw InvalidSettings();
                                }

                                yield return new(ConfigurationPath.Combine(collection.Key, key), value);
                            }

                            yield break;
                        }
                    }
                    // A standalone section or custom IConfiguration does not prove which
                    // source owns a declared permission list. Do not bind its merged values.
                    throw InvalidSettings();
                }

                static IEnumerable<IConfigurationProvider> PortProvidersByPriority(IConfigurationRoot root)
                {
                    foreach (IConfigurationProvider source in root.Providers.Reverse())
                    {
                        // Ordinary AddConfiguration(root) layers have independent providers.
                        // Preserve the chain's position relative to the surrounding sources.
                        if (source is ChainedConfigurationProvider { Configuration: IConfigurationRoot chainedRoot })
                        {
                            foreach (IConfigurationProvider chainedSource in PortProvidersByPriority(chainedRoot))
                            {
                                yield return chainedSource;
                            }
                        }
                        else
                        {
                            // Keep opaque chains in order so an explicitly declared list can be rejected.
                            yield return source;
                        }
                    }
                }

                static bool TryGetEffectiveCollectionValue(IConfiguration configuration, IConfigurationSection collection, out string? value)
                {
                    if (configuration is IConfigurationRoot root)
                    {
                        // The highest-priority source may supply either a direct value or indexed children.
                        foreach (IConfigurationProvider source in root.Providers.Reverse())
                        {
                            if (source.TryGet(collection.Path, out value))
                            {
                                return true;
                            }

                            if (source.GetChildKeys([], collection.Path).Any())
                            {
                                break;
                            }
                        }

                        value = null;
                        return false;
                    }

                    value = collection.Value;
                    return value is not null || !collection.GetChildren().Any();
                }
            })
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<FoldersProviderDestinationOptions>, ProviderDestinationOptionsValidator>());
        services.TryAddSingleton(static sp => new ProviderDestinationPolicy(
            sp.GetRequiredService<IOptions<FoldersProviderDestinationOptions>>().Value));
    }

    public static IServiceCollection AddFoldersDaprProviderCredentialResolution(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddFoldersProviderReadiness();
        services.TryAddSingleton(static _ => new DaprClientBuilder().Build());
        services.AddOptions<FoldersProviderCredentialOptions>()
            .BindConfiguration(FoldersProviderCredentialOptions.SectionName)
            .Validate(static options => !string.IsNullOrWhiteSpace(options.SecretStoreName), "Provider credential secret store name is required.")
            .Validate(static options => !string.IsNullOrWhiteSpace(options.AccessTokenKey), "Provider credential access-token key is required.")
            .ValidateOnStart();

        services.RemoveAll<IProviderCredentialReferenceResolver>();
        services.RemoveAll<IProviderCredentialSecretStoreClient>();
        services.RemoveAll<IGitHubCredentialResolver>();
        services.RemoveAll<IForgejoCredentialResolver>();
        RemoveForgejoProviderRegistrations(services);
        RemoveGitHubProviderRegistrations(services);

        services.TryAddSingleton<IProviderCredentialSecretStoreClient, DaprProviderCredentialSecretStoreClient>();
        services.TryAddSingleton<IProviderCredentialReferenceResolver, DaprProviderCredentialReferenceResolver>();
        services.TryAddSingleton<IGitHubCredentialResolver, DaprBackedGitHubCredentialResolver>();
        services.TryAddSingleton<IForgejoCredentialResolver, DaprBackedForgejoCredentialResolver>();
        NormalizeForgejoProviderRegistration(services, preserveInstance: false);
        NormalizeGitHubProviderRegistration(services, preserveInstance: false);

        return services;
    }

    private static void NormalizeGitHubProviderRegistration(IServiceCollection services, bool preserveInstance)
    {
        GitHubProvider? preRegisteredInstance = preserveInstance
            ? services
                .Where(IsGitHubProviderDescriptor)
                .Select(static descriptor => descriptor.ImplementationInstance)
                .OfType<GitHubProvider>()
                .FirstOrDefault()
            : null;
        RemoveGitHubProviderRegistrations(services);

        if (preRegisteredInstance is not null)
        {
            services.AddSingleton(preRegisteredInstance);
        }
        else
        {
            services.AddSingleton(static sp => new GitHubProvider(
                sp.GetRequiredService<IGitHubCredentialResolver>(),
                sp.GetRequiredService<IGitHubApiClientFactory>(),
                sp.GetRequiredService<IProviderRepositoryTargetResolver>(),
                sp.GetRequiredService<IProviderOperationSourceResolver>(),
                sp.GetRequiredService<IProviderOperationOutcomeStore>(),
                sp.GetRequiredService<TimeProvider>()));
        }

        services.AddSingleton<IGitProvider>(ResolveGitHubProvider);
    }

    private static void RemoveGitHubProviderRegistrations(IServiceCollection services)
    {
        foreach (ServiceDescriptor descriptor in services.Where(IsGitHubProviderDescriptor).ToArray())
        {
            services.Remove(descriptor);
        }
    }

    private static bool IsGitHubProviderDescriptor(ServiceDescriptor descriptor)
        => descriptor.ServiceType == typeof(GitHubProvider)
            || descriptor.ServiceType == typeof(IGitProvider)
            && (descriptor.ImplementationType == typeof(GitHubProvider)
                || descriptor.ImplementationInstance is GitHubProvider
                || descriptor.ImplementationFactory?.Method == ((Func<IServiceProvider, IGitProvider>)ResolveGitHubProvider).Method
                || descriptor.ImplementationFactory?.Method.ReturnType == typeof(GitHubProvider));

    private static IGitProvider ResolveGitHubProvider(IServiceProvider serviceProvider)
        => serviceProvider.GetRequiredService<GitHubProvider>();

    private static void NormalizeForgejoProviderRegistration(IServiceCollection services, bool preserveInstance)
    {
        ForgejoProvider? preRegisteredInstance = preserveInstance
            ? services
                .Where(IsForgejoProviderDescriptor)
                .Select(static descriptor => descriptor.ImplementationInstance)
                .OfType<ForgejoProvider>()
                .FirstOrDefault()
            : null;
        RemoveForgejoProviderRegistrations(services);

        if (preRegisteredInstance is not null)
        {
            services.AddSingleton(preRegisteredInstance);
        }
        else
        {
            services.AddSingleton(static sp => new ForgejoProvider(
                sp.GetRequiredService<IForgejoCredentialResolver>(),
                sp.GetRequiredService<IForgejoApiClientFactory>(),
                sp.GetRequiredService<IProviderRepositoryTargetResolver>(),
                sp.GetRequiredService<IProviderOperationSourceResolver>(),
                sp.GetRequiredService<IProviderOperationOutcomeStore>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<ProviderDestinationPolicy>()));
        }

        services.AddSingleton<IGitProvider>(ResolveForgejoProvider);
    }

    private static void RemoveForgejoProviderRegistrations(IServiceCollection services)
    {
        foreach (ServiceDescriptor descriptor in services.Where(IsForgejoProviderDescriptor).ToArray())
        {
            services.Remove(descriptor);
        }
    }

    private static bool IsForgejoProviderDescriptor(ServiceDescriptor descriptor)
        => descriptor.ServiceType == typeof(ForgejoProvider)
            || descriptor.ServiceType == typeof(IGitProvider)
            && (descriptor.ImplementationType == typeof(ForgejoProvider)
                || descriptor.ImplementationInstance is ForgejoProvider
                || descriptor.ImplementationFactory?.Method == ((Func<IServiceProvider, IGitProvider>)ResolveForgejoProvider).Method
                || descriptor.ImplementationFactory?.Method.ReturnType == typeof(ForgejoProvider));

    private static IGitProvider ResolveForgejoProvider(IServiceProvider serviceProvider)
        => serviceProvider.GetRequiredService<ForgejoProvider>();

    public static IServiceCollection AddFoldersObservability(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddLogging();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IFolderAuditObserver, NoOpFolderAuditObserver>());
        services.TryAddSingleton<IFolderTelemetryEmitter, FolderTelemetryEmitter>();

        return services;
    }

    public static IServiceCollection AddFoldersLayeredAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddFoldersTenantAccess();
        services.AddOptions<DaprPolicyEvidenceOptions>()
            .Configure<IConfiguration>(static (options, configuration) =>
            {
                if (configuration.GetSection(DaprPolicyEvidenceOptions.SectionName).GetChildren().Any(static setting =>
                        string.Equals(setting.Key, nameof(DaprPolicyEvidenceOptions.AllowedTargetAppIds), StringComparison.OrdinalIgnoreCase)
                        || string.Equals(setting.Key, nameof(DaprPolicyEvidenceOptions.AllowedServiceInvocationClasses), StringComparison.OrdinalIgnoreCase)))
                {
                    // The binder appends to initialized arrays. An explicit policy owns both allow-lists.
                    options.AllowedTargetAppIds = [];
                    options.AllowedServiceInvocationClasses = [];
                }
            })
            .BindConfiguration(DaprPolicyEvidenceOptions.SectionName)
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<DaprPolicyEvidenceOptions>, DaprPolicyEvidenceOptionsValidator>());
        services.TryAddSingleton<IEffectivePermissionsReadModel, InMemoryEffectivePermissionsReadModel>();
        services.TryAddSingleton(static sp => sp.GetRequiredService<IOptions<DaprPolicyEvidenceOptions>>().Value);
        services.TryAddSingleton<IFolderPermissionEvidenceProvider, EffectivePermissionsFolderPermissionEvidenceProvider>();
        services.TryAddSingleton<IEventStoreAuthorizationValidator, DenyAllEventStoreAuthorizationValidator>();
        services.TryAddSingleton<IDaprPolicyEvidenceProvider, ConfigurationDaprPolicyEvidenceProvider>();
        services.TryAddSingleton<LayeredFolderAuthorizationService>();

        return services;
    }
}
