using Hexalith.EventStore.ServiceDefaults.Authentication;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Hexalith.Folders.Server.Authentication;

/// <summary>Registers production JWT bearer authentication and startup OIDC validation for Folders Server.</summary>
public static class FoldersAuthenticationServiceCollectionExtensions
{
    private const string LegacyJwtBearerSectionName = "Authentication:JwtBearer";

    /// <summary>Registers <see cref="FoldersOidcOptions"/>, fail-closed JWT bearer validation, and tenant context claim mappings.</summary>
    /// <param name="services">The target service collection.</param>
    /// <param name="configuration">Host configuration containing <c>Folders:Authentication</c> or legacy fallback keys.</param>
    /// <param name="environment">The hosting environment.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddFoldersProductionAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddOptions<FoldersOidcOptions>()
            .Configure(options => BindOidcOptions(configuration, options))
            .ValidateOnStart();

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<FoldersOidcOptions>>(
            new FoldersOidcOptionsValidator(configuration, environment)));

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                FoldersOidcOptions oidc = ResolveOidcOptions(configuration);
                ApplyJwtBearerOptions(options, oidc, configuration, environment);
            });

        services.Configure<TenantContextOptions>(static options =>
        {
            options.TenantClaimType = TenantContextOptions.EventStoreTenantClaimType;
            options.PrincipalClaimType = TenantContextOptions.SubjectClaimType;
        });

        return services;
    }

    private static void BindOidcOptions(IConfiguration configuration, FoldersOidcOptions options)
    {
        configuration.GetSection(FoldersOidcOptions.SectionName).Bind(options);

        // Aspire local hosts already emit these non-secret keys. Keep them as a compatibility
        // fallback while the production contract moves to Folders:Authentication.
        IConfigurationSection fallback = configuration.GetSection(LegacyJwtBearerSectionName);
        options.Authority ??= fallback["Authority"];
        options.MetadataAddress ??= fallback["MetadataAddress"];
        options.Audience ??= fallback["Audience"];
        options.ValidIssuer ??= fallback["Issuer"] ?? fallback["ValidIssuer"];

        if (fallback["RequireHttpsMetadata"] is { Length: > 0 } requireHttps
            && !configuration.GetSection(FoldersOidcOptions.SectionName).GetChildren().Any(static c => c.Key == nameof(FoldersOidcOptions.RequireHttpsMetadata)))
        {
            options.RequireHttpsMetadata = bool.Parse(requireHttps);
        }
    }

    private static FoldersOidcOptions ResolveOidcOptions(IConfiguration configuration)
    {
        FoldersOidcOptions options = new();
        BindOidcOptions(configuration, options);
        return options;
    }

    private static void ApplyJwtBearerOptions(
        JwtBearerOptions options,
        FoldersOidcOptions oidc,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        string? authority = BlankToNull(oidc.Authority);
        string? metadataAddress = BlankToNull(oidc.MetadataAddress);
        JwtBearerAuthenticationOptions contract = BuildJwtContractOptions(oidc, configuration);
        IHostEnvironment validationEnvironment = environment.IsEnvironment("Test")
            ? new DevelopmentValidationEnvironment(environment)
            : environment;

        bool metadataValid = metadataAddress is null
            || TryValidateEndpointUri(metadataAddress, validationEnvironment.IsDevelopment(), out _);

        if (metadataValid
            && JwtBearerAuthenticationContract.Validate(contract, validationEnvironment, FoldersOidcOptions.SectionName).Succeeded)
        {
            JwtBearerAuthenticationContract.Configure(options, contract);
            if (authority is null && metadataAddress is not null)
            {
                options.Authority = null;
                options.MetadataAddress = metadataAddress;
            }
            else if (metadataAddress is not null)
            {
                options.MetadataAddress = metadataAddress;
            }

            options.AutomaticRefreshInterval = TimeSpan.FromMinutes(10);
            options.RefreshInterval = TimeSpan.FromMinutes(1);
            options.TokenValidationParameters.NameClaimType = TenantContextOptions.SubjectClaimType;
#if HEXALITH_FOLDERS_EVENTSTORE_76
            options.TokenValidationParameters.IgnoreTrailingSlashWhenValidatingAudience = false;
#endif
            return;
        }

        DisableOptionalReceiverFailClosed(options);
#if !HEXALITH_FOLDERS_EVENTSTORE_76
        JwtBearerAuthenticationContract.DisableOptionalReceiver(options);
#endif
    }

    private static void DisableOptionalReceiverFailClosed(JwtBearerOptions options)
    {
        options.Authority = null;
        options.MetadataAddress = string.Empty;
        options.Audience = null;
        options.RequireHttpsMetadata = true;
        options.MapInboundClaims = false;
        options.AutomaticRefreshInterval = TimeSpan.FromMinutes(10);
        options.RefreshInterval = TimeSpan.FromMinutes(1);
        options.Configuration = new OpenIdConnectConfiguration();
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ClockSkew = TimeSpan.FromMinutes(1),
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidateIssuer = true,
            IssuerValidator = static (_, _, _) => throw new SecurityTokenInvalidIssuerException(
                "JWT bearer authentication receiver is disabled."),
            ValidateAudience = true,
            ValidAudiences = [],
            IgnoreTrailingSlashWhenValidatingAudience = false,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidAlgorithms = [],
            NameClaimType = TenantContextOptions.SubjectClaimType,
        };
    }

    /// <summary>Builds the shared EventStore JWT bearer authentication contract options from Folders OIDC configuration.</summary>
    /// <param name="oidc">The resolved Folders OIDC options.</param>
    /// <param name="configuration">Host configuration inspected for algorithms, audiences, and legacy fallbacks.</param>
    /// <returns>The normalized <see cref="JwtBearerAuthenticationOptions"/> contract.</returns>
    internal static JwtBearerAuthenticationOptions BuildJwtContractOptions(
        FoldersOidcOptions oidc,
        IConfiguration configuration)
    {
        IConfigurationSection primary = configuration.GetSection(FoldersOidcOptions.SectionName);
        IConfigurationSection fallback = configuration.GetSection(LegacyJwtBearerSectionName);
        string? authority = BlankToNull(oidc.Authority);
        string? metadataAddress = BlankToNull(oidc.MetadataAddress);
        string? effectiveDiscoveryEndpoint = authority ?? metadataAddress;
        bool primarySetsOidc = BlankToNull(primary["Authority"]) is not null
            || BlankToNull(primary["MetadataAddress"]) is not null;
        string? signingKey = BlankToNull(primary["SigningKey"] ?? (primarySetsOidc ? null : fallback["SigningKey"]));

        string[]? configuredAlgorithms = primary.GetSection("AllowedAlgorithms").Get<string[]>();
        if (configuredAlgorithms is not { Length: > 0 })
        {
            configuredAlgorithms = fallback.GetSection("AllowedAlgorithms").Get<string[]>();
        }

        string[] algorithms = configuredAlgorithms is { Length: > 0 }
            ? configuredAlgorithms
            : effectiveDiscoveryEndpoint is not null && signingKey is null
                ? [SecurityAlgorithms.RsaSha256]
                : [];

        string[]? validAudiences = primary.GetSection("ValidAudiences").Get<string[]>();
        if (validAudiences is not { Length: > 0 })
        {
            validAudiences = fallback.GetSection("ValidAudiences").Get<string[]>();
        }

        bool allowInsecureSymmetric = primary.GetValue<bool?>("AllowInsecureSymmetricKey")
            ?? fallback.GetValue<bool?>("AllowInsecureSymmetricKey")
            ?? false;

        return new JwtBearerAuthenticationOptions
        {
            Authority = effectiveDiscoveryEndpoint,
            Issuer = BlankToNull(oidc.ValidIssuer) ?? authority ?? string.Empty,
            Audience = BlankToNull(oidc.Audience) ?? string.Empty,
            ValidAudiences = validAudiences ?? [],
            AllowedAlgorithms = algorithms,
            SigningKey = signingKey,
            RequireHttpsMetadata = oidc.RequireHttpsMetadata,
            AllowInsecureSymmetricKey = allowInsecureSymmetric,
        };
    }

    /// <summary>Validates that an OIDC authority or metadata address is an absolute URI with a non-blank host, allowed scheme, and no embedded credentials, query string, or fragment.</summary>
    /// <param name="value">The raw URI string to validate.</param>
    /// <param name="allowHttp">Whether <c>http://</c> is permitted alongside <c>https://</c> (Development/Test only).</param>
    /// <param name="failure">Receives a metadata-only validation failure description when invalid; otherwise empty.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> satisfies the endpoint URI contract; otherwise <see langword="false"/>.</returns>
    internal static bool TryValidateEndpointUri(string value, bool allowHttp, out string failure)
    {
        string trimmed = value.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) || string.IsNullOrWhiteSpace(uri.Host))
        {
            failure = "must be an absolute HTTPS URI outside Development/Test.";
            return false;
        }

        bool isHttps = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        bool isHttp = string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
        if (!isHttps && !(allowHttp && isHttp))
        {
            failure = "must be an absolute HTTPS URI outside Development/Test.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            failure = "must not contain embedded credentials (UserInfo).";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.Query))
        {
            failure = "must not contain a query string.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.Fragment))
        {
            failure = "must not contain a fragment.";
            return false;
        }

        failure = string.Empty;
        return true;
    }

    private static string? BlankToNull(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed class DevelopmentValidationEnvironment(IHostEnvironment inner) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;

        public string ApplicationName
        {
            get => inner.ApplicationName;
            set => inner.ApplicationName = value;
        }

        public string ContentRootPath
        {
            get => inner.ContentRootPath;
            set => inner.ContentRootPath = value;
        }

        public IFileProvider ContentRootFileProvider
        {
            get => inner.ContentRootFileProvider;
            set => inner.ContentRootFileProvider = value;
        }
    }

    private sealed class FoldersOidcOptionsValidator(
        IConfiguration configuration,
        IHostEnvironment environment) : IValidateOptions<FoldersOidcOptions>
    {
        public ValidateOptionsResult Validate(string? name, FoldersOidcOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);

            if (environment.IsDevelopment() || environment.IsEnvironment("Test"))
            {
                return ValidateOptionsResult.Success;
            }

            List<string> failures = [];
            Require(nameof(options.Audience), options.Audience, failures);
            Require(nameof(options.ValidIssuer), options.ValidIssuer ?? options.Authority, failures);

            if (string.IsNullOrWhiteSpace(options.Authority) && string.IsNullOrWhiteSpace(options.MetadataAddress))
            {
                failures.Add($"{FoldersOidcOptions.SectionName}:Authority or MetadataAddress is required outside Development/Test.");
            }

            if (!options.RequireHttpsMetadata)
            {
                failures.Add($"{FoldersOidcOptions.SectionName}:RequireHttpsMetadata must be true outside Development/Test.");
            }

            ValidateHttps(nameof(options.Authority), options.Authority, failures);
            ValidateHttps(nameof(options.MetadataAddress), options.MetadataAddress, failures);

            JwtBearerAuthenticationOptions contract = BuildJwtContractOptions(options, configuration);
            ValidateOptionsResult contractResult = JwtBearerAuthenticationContract.Validate(
                contract,
                environment,
                FoldersOidcOptions.SectionName);
            if (contractResult.Failed && contractResult.Failures is not null)
            {
                foreach (string failure in contractResult.Failures)
                {
                    if (!failures.Contains(failure, StringComparer.Ordinal))
                    {
                        failures.Add(failure);
                    }
                }
            }

            return failures.Count == 0
                ? ValidateOptionsResult.Success
                : ValidateOptionsResult.Fail(failures);
        }

        private static void Require(string key, string? value, List<string> failures)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                failures.Add($"{FoldersOidcOptions.SectionName}:{key} is required outside Development/Test.");
            }
        }

        private static void ValidateHttps(string key, string? value, List<string> failures)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            if (!TryValidateEndpointUri(value, allowHttp: false, out string failure))
            {
                failures.Add($"{FoldersOidcOptions.SectionName}:{key} {failure}");
            }
        }
    }
}
