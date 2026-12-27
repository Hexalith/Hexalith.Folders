using System.Security.Claims;

using Hexalith.Commons.ServiceDefaults;
using Hexalith.Folders.AdapterCore;
using Hexalith.Folders.Client;
using Hexalith.Folders.HostSecurity;
using Hexalith.Folders.Ingress;
using Hexalith.Folders.UI.Components;
using Hexalith.Folders.UI.Configuration;
using Hexalith.Folders.UI.Infrastructure;
using Hexalith.FrontComposer.Contracts.Rendering;
using Hexalith.FrontComposer.Shell.Extensions;
using Hexalith.FrontComposer.Shell.Options;
using Hexalith.FrontComposer.Shell.Services.Auth;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.FluentUI.AspNetCore.Components;

namespace Hexalith.Folders.UI;

/// <summary>
/// Service-collection composition extracted from <c>Program.cs</c> so bUnit tests can replicate the
/// host wiring deterministically without going through <c>WebApplication.CreateBuilder</c>.
/// </summary>
internal static class CompositionRoot
{
    /// <summary>
    /// The environment name used by the E2E test fixture to opt into the hermetic auth stub.
    /// Aligns with the AC #6 contract that the hermetic-test branch is permitted only when
    /// <c>ASPNETCORE_ENVIRONMENT</c> is <c>Development</c> or <c>Test</c>.
    /// </summary>
    public const string TestEnvironmentName = "Test";

    /// <summary>
    /// Static bearer token accepted by the hermetic-test auth stub. Tests stamp this on outbound
    /// requests via the <c>Authorization: Bearer</c> header; the stub maps it to
    /// <c>tenant_id=tenant-a</c>/<c>NameIdentifier=user-a</c>.
    /// </summary>
    public const string HermeticTestStaticToken = "hermetic-test-token";

    /// <summary>
    /// Tenant claim value emitted by <see cref="HermeticTestAuthenticationHandler"/>.
    /// </summary>
    public const string HermeticTestTenantId = "tenant-a";

    /// <summary>
    /// User claim value emitted by <see cref="HermeticTestAuthenticationHandler"/>.
    /// </summary>
    public const string HermeticTestUserId = "user-a";

    /// <summary>
    /// Authentication scheme name used by <see cref="HermeticTestAuthenticationHandler"/>.
    /// </summary>
    public const string HermeticTestSchemeName = "HermeticTest";

    /// <summary>
    /// Primary EventStore tenant claim name emitted by Keycloak and accepted by the Folders ingress and server boundaries.
    /// </summary>
    internal const string EventStoreTenantClaimType = "eventstore:tenant";

    /// <summary>
    /// Wire-contract tenant claim name owned by the Folders authentication boundary.
    /// </summary>
    internal const string TenantClaimType = "tenant_id";

    /// <summary>
    /// Composes the Folders UI web host with shared OpenTelemetry and default liveness health checks
    /// from <c>Hexalith.Commons.ServiceDefaults</c> without attaching standard HTTP resilience retries.
    /// </summary>
    /// <param name="builder">The web application builder.</param>
    /// <returns>The same builder for chaining.</returns>
    public static WebApplicationBuilder AddFoldersUiHost(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ConfigureHexalithOpenTelemetry();
        // Suppress Information-level ASP.NET Core framework request logs (such as Hosting.Diagnostics)
        // so raw route segments and query strings cannot leak into console or OpenTelemetry logs.
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        builder.AddHexalithDefaultHealthChecks();
        ConfigureServices(builder.Services, builder.Configuration, builder.Environment);

        return builder;
    }

    /// <summary>
    /// Configures the operations console services, FrontComposer authentication/token-relay seams,
    /// authorization policies, and protected HTTP clients.
    /// </summary>
    /// <param name="services">The target service collection.</param>
    /// <param name="configuration">The host configuration.</param>
    /// <param name="environment">The hosting environment.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection ConfigureServices(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        // Register the hosting environment before FrontComposer's eager auth validation so
        // standalone service-collection compositions (such as bUnit tests) resolve IHostEnvironment.
        services.TryAddSingleton(environment);

        services.AddFoldersIngress(configuration, permits: 300);
        services.AddRazorComponents()
            .AddInteractiveServerComponents();

        services.AddFluentUIComponents();

        // Story 6.10 / F-7 / AC #9 — the BCL System.TimeProvider (net10.0, no package) drives the
        // SkeletonState 400 ms / 2 s perceived-wait thresholds. Registered as a singleton so the same clock
        // is injected everywhere; tests substitute a controllable TimeProvider. Directory.Packages.props is
        // untouched (System.TimeProvider needs no PackageReference).
        services.AddSingleton(TimeProvider.System);

        services.AddHexalithFrontComposerQuickstart(
            o => o.ScanAssemblies(typeof(Program).Assembly));
        services.AddFrontComposerDevMode(environment);

        services.AddOptions<FoldersAuthenticationOptions>()
            .Bind(configuration.GetSection(FoldersAuthenticationOptions.SectionName));

        FoldersAuthenticationOptions authenticationOptions = new();
        configuration.GetSection(FoldersAuthenticationOptions.SectionName).Bind(authenticationOptions);

        string sessionScheme = ConfigureAuthentication(services, environment, authenticationOptions);

        AuthorizationPolicy authenticatedPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();
        services.AddAuthorization(authOptions =>
        {
            authOptions.DefaultPolicy = authenticatedPolicy;
            authOptions.FallbackPolicy = authenticatedPolicy;
            authOptions.AddPolicy(nameof(ServerReadinessCheck), policy => policy
                .AddAuthenticationSchemes(sessionScheme)
                .RequireAuthenticatedUser());
        });

        services.AddHttpContextAccessor();
        services.AddTransient<BearerTokenDelegatingHandler>();
        services.AddTransient<HttpContextAccessTokenFallbackHandler>();

        ConfigureFoldersClient(services, configuration);
        services.AddHttpClient(nameof(ServerReadinessCheck), client =>
        {
            client.Timeout = TimeSpan.FromSeconds(5);
            client.MaxResponseContentBufferSize = 32;
        })
            .RemoveAllLoggers()
            .ConfigurePrimaryHttpMessageHandler(static () =>
            {
                SocketsHttpHandler handler = BearerTransportPolicy.CreatePrimaryHandler();
                handler.UseCookies = false;
                handler.MaxConnectionsPerServer = 8;
                return handler;
            })
            .AddHttpMessageHandler<BearerTokenDelegatingHandler>()
            .AddFrontComposerGatewayAuthorization()
            .AddHttpMessageHandler<HttpContextAccessTokenFallbackHandler>();
        services.AddHealthChecks().AddCheck<ServerReadinessCheck>(
            nameof(ServerReadinessCheck), tags: [new HexalithServiceDefaultsOptions().ReadinessTag]);

        return services;
    }

    private static string ConfigureAuthentication(
        IServiceCollection services,
        IHostEnvironment environment,
        FoldersAuthenticationOptions options)
    {
        bool hermetic = string.Equals(options.Mode, FoldersAuthenticationOptions.HermeticTestMode, StringComparison.OrdinalIgnoreCase);
        if (hermetic)
        {
            // Mirrors the Counter sample's P11 guard at Counter.Web/Program.cs:91-96: the
            // non-production auth path is rejected at boot outside Development or Test.
            if (!environment.IsDevelopment() && !environment.IsEnvironment(TestEnvironmentName))
            {
                throw new InvalidOperationException(
                    $"{FoldersAuthenticationOptions.SectionName}:Mode='{FoldersAuthenticationOptions.HermeticTestMode}' is only permitted when ASPNETCORE_ENVIRONMENT is Development or Test. "
                    + "Remove the configuration entry or run with a non-production environment for hermetic E2E smoke runs.");
            }

            services
                .AddAuthentication(HermeticTestSchemeName)
                .AddScheme<AuthenticationSchemeOptions, HermeticTestAuthenticationHandler>(HermeticTestSchemeName, _ => { });
            AddFrontComposerCircuitUserAndTokenServices(services);
            return HermeticTestSchemeName;
        }

        // Production path: real OIDC. Authority MUST be present outside Development so a missing
        // env-var cannot silently disable auth in production.
        if (string.IsNullOrWhiteSpace(options.Authority))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException(
                    $"{FoldersAuthenticationOptions.SectionName}:Authority is required outside Development; refusing to start with no auth in a non-dev environment.");
            }

            // Local Development without Keycloak/Authority: avoid FrontComposer's eager OIDC provider
            // validator while keeping cookie auth, server authentication state, token-relay primitives,
            // and FrontComposer's ServerCircuitUserContextAccessor active.
            services
                .AddAuthentication(authOptions =>
                {
                    authOptions.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                    authOptions.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                })
                .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, static cookie =>
                {
                    cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                    cookie.Cookie.SameSite = SameSiteMode.Lax;
                    cookie.Cookie.HttpOnly = true;
                    cookie.SlidingExpiration = false;
                    ConfigureReadinessCookieChallenge(cookie);
                });
            AddFrontComposerCircuitUserAndTokenServices(services);
            return CookieAuthenticationDefaults.AuthenticationScheme;
        }

        string trimmedAuthority = options.Authority.Trim();
        if (!Uri.TryCreate(trimmedAuthority, UriKind.Absolute, out Uri? authorityUri)
            || string.IsNullOrWhiteSpace(authorityUri.Host))
        {
            throw new InvalidOperationException(
                $"{FoldersAuthenticationOptions.SectionName}:Authority must be an absolute URI with a non-blank host; refusing to start with invalid OIDC authority.");
        }

        if (!string.IsNullOrEmpty(authorityUri.UserInfo)
            || !string.IsNullOrEmpty(authorityUri.Query)
            || !string.IsNullOrEmpty(authorityUri.Fragment))
        {
            throw new InvalidOperationException(
                $"{FoldersAuthenticationOptions.SectionName}:Authority must not contain embedded credentials, query strings, or fragments; refusing to start with invalid OIDC authority.");
        }

        bool isHttps = string.Equals(authorityUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        bool isHttp = string.Equals(authorityUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
        if (!environment.IsDevelopment() && !isHttps)
        {
            throw new InvalidOperationException(
                $"{FoldersAuthenticationOptions.SectionName}:Authority must use https:// outside Development; refusing to start with insecure OIDC authority.");
        }

        if (environment.IsDevelopment() && !isHttps && !isHttp)
        {
            throw new InvalidOperationException(
                $"{FoldersAuthenticationOptions.SectionName}:Authority must use http:// or https:// in Development; refusing to start with invalid OIDC authority.");
        }

        if (!environment.IsDevelopment() && !options.RequireHttpsMetadata)
        {
            throw new InvalidOperationException(
                $"{FoldersAuthenticationOptions.SectionName}:RequireHttpsMetadata must be true outside Development; refusing to start with insecure OIDC metadata transport.");
        }

        // Configure OpenIdConnect directly rather than UseKeycloak(...) because Folders UI is a
        // public OIDC client with no client secret.
        services.AddHexalithFrontComposerServerSecurity(frontComposerAuth =>
        {
            ConfigureClaimAliases(frontComposerAuth);
            frontComposerAuth.OpenIdConnect.Enabled = true;
            frontComposerAuth.OpenIdConnect.Authority = authorityUri;
            frontComposerAuth.OpenIdConnect.ClientId = options.ClientId;
            frontComposerAuth.OpenIdConnect.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            frontComposerAuth.OpenIdConnect.ResponseType = "code";
            frontComposerAuth.OpenIdConnect.SaveTokens = true;
        });

        services.PostConfigure<CookieAuthenticationOptions>(
            CookieAuthenticationDefaults.AuthenticationScheme,
            ConfigureReadinessCookieChallenge);

        // Preserve explicit FoldersAuthenticationOptions.RequireHttpsMetadata (validated fail-closed
        // above outside Development/Test) and UserInfo claim retrieval alongside FrontComposer's
        // OnTicketReceived token-session capture.
        services.PostConfigure<OpenIdConnectOptions>(
            FrontComposerTokenRelayServiceExtensions.OidcChallengeScheme,
            oidc =>
            {
                oidc.RequireHttpsMetadata = options.RequireHttpsMetadata;
                oidc.GetClaimsFromUserInfoEndpoint = true;
            });

        return CookieAuthenticationDefaults.AuthenticationScheme;
    }

    private static void AddFrontComposerCircuitUserAndTokenServices(IServiceCollection services)
    {
        services.Configure<FrontComposerAuthenticationOptions>(ConfigureClaimAliases);
        services.AddHexalithFrontComposerServerAuthenticationState();
        services.AddHexalithFrontComposerTokenRelay();
        services.TryAddSingleton<FrontComposerAccessTokenProvider>();
        services.Replace(ServiceDescriptor.Scoped<IUserContextAccessor, ServerCircuitUserContextAccessor>());
    }

    private static void ConfigureClaimAliases(FrontComposerAuthenticationOptions options)
    {
        options.TenantClaimTypes.Clear();
        options.TenantClaimTypes.Add(EventStoreTenantClaimType);
        options.TenantClaimTypes.Add(TenantClaimType);
        options.UserClaimTypes.Clear();
        options.UserClaimTypes.Add(ClaimTypes.NameIdentifier);
        options.UserClaimTypes.Add("sub");
    }

    private static void ConfigureReadinessCookieChallenge(CookieAuthenticationOptions cookie)
    {
        // Only the readiness policy challenges the cookie scheme directly.
        // Interactive page challenges still use the configured DefaultChallengeScheme (OIDC).
        cookie.Events.OnRedirectToLogin = static context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
    }

    /// <summary>Configures the security guards, endpoints, static assets, and Razor components pipeline.</summary>
    /// <param name="app">The built web application.</param>
    /// <returns>The configured web application.</returns>
    public static WebApplication UseUiPipeline(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseBearerTransportGuard();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseFoldersIngress();
        app.MapStaticAssets().RequireAuthorization();
        app.UseStaticFiles();
        app.UseRequestLocalization();
        app.UseAntiforgery();
        HexalithServiceDefaultsOptions probeOptions = new();
        app.MapHealthChecks(probeOptions.LivenessEndpointPath, new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains(probeOptions.LivenessTag),
            ResultStatusCodes = HexalithServiceDefaults.CreateHealthStatusCodes(),
        }).WithMetadata(new HttpMethodMetadata([HttpMethods.Get]))
            .AllowAnonymous()
            .Add(RejectProbeRequestBody);
        IEndpointConventionBuilder readinessEndpoint = app.MapHealthChecks(probeOptions.ReadinessEndpointPath, new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains(probeOptions.ReadinessTag),
            ResultStatusCodes = HexalithServiceDefaults.CreateHealthStatusCodes(),
            ResponseWriter = ServerReadinessCheck.WriteResponseAsync,
        }).WithMetadata(new HttpMethodMetadata([HttpMethods.Get]))
            .RequireAuthorization(nameof(ServerReadinessCheck));
        readinessEndpoint.Add(RejectProbeRequestBody);
        readinessEndpoint.Add(static endpoint =>
        {
            // Bound concurrent authenticated probes because FoldersIngress exempts probe paths.
            RequestDelegate run = endpoint.RequestDelegate!;
            int active = 0;
            endpoint.RequestDelegate = async context =>
            {
                if (Interlocked.Increment(ref active) > 8)
                {
                    Interlocked.Decrement(ref active);
                    await ServerReadinessCheck.WriteBusyResponseAsync(context).ConfigureAwait(false);
                    return;
                }

                try
                {
                    await run(context).ConfigureAwait(false);
                }
                finally
                {
                    Interlocked.Decrement(ref active);
                }
            };
        });
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode()
            .RequireAuthorization();

        FrontComposerAuthenticationOptions? frontComposerAuth = app.Services
            .GetService<IOptions<FrontComposerAuthenticationOptions>>()?
            .Value;
        if (frontComposerAuth is not null
            && frontComposerAuth.SelectedProviderKind != FrontComposerAuthenticationProviderKind.None)
        {
            // FrontComposer's challenge endpoint initiates the OIDC challenge directly and must be
            // reachable before authentication so FallbackPolicy does not redirect back to LoginPath
            // in a loop; sign-out stays protected by FallbackPolicy.
            RouteGroupBuilder authEndpoints = app.MapGroup(string.Empty);
            authEndpoints.MapHexalithFrontComposerAuthenticationEndpoints();
            string loginPath = frontComposerAuth.Redirect.LoginPath.TrimStart('/');
            ((IEndpointConventionBuilder)authEndpoints).Add(endpoint =>
            {
                if (endpoint is RouteEndpointBuilder route
                    && string.Equals(route.RoutePattern.RawText?.TrimStart('/'), loginPath, StringComparison.Ordinal))
                {
                    endpoint.Metadata.Add(new AllowAnonymousAttribute());
                }
            });
        }

        return app;
    }

    private static void RejectProbeRequestBody(EndpointBuilder endpoint)
    {
        RequestDelegate run = endpoint.RequestDelegate!;
        endpoint.RequestDelegate = context =>
        {
            if (context.Request.ContentLength is > 0
                || context.Request.Headers.ContainsKey("Transfer-Encoding")
                || context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers.CacheControl = "no-store";
                return Task.CompletedTask;
            }

            return run(context);
        };
    }

    private static void ConfigureFoldersClient(IServiceCollection services, IConfiguration configuration)
    {
        string? baseAddress = configuration["Folders:Client:BaseAddress"];
        services
            .AddFoldersClient(o =>
            {
                if (!string.IsNullOrWhiteSpace(baseAddress))
                {
                    o.BaseAddress = new Uri(baseAddress, UriKind.Absolute);
                }
            })
            .ConfigurePrimaryHttpMessageHandler(BearerTransportPolicy.CreatePrimaryHandler)
            .AddHttpMessageHandler<BearerTokenDelegatingHandler>()
            .AddFrontComposerGatewayAuthorization()
            .AddHttpMessageHandler<HttpContextAccessTokenFallbackHandler>();
    }
}
