using Hexalith.Folders.Ingress;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Hexalith.Commons.ServiceDefaults;
using Hexalith.Folders.AdapterCore;
using Hexalith.Folders.Client;
using Hexalith.Folders.HostSecurity;
using Hexalith.Folders.UI.Components;
using Hexalith.Folders.UI.Configuration;
using Hexalith.Folders.UI.Infrastructure;
using Hexalith.Folders.UI.Services;
using Hexalith.FrontComposer.Contracts.Rendering;
using Hexalith.FrontComposer.Shell.Extensions;

using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Hosting;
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

    public const string HermeticTestTenantId = "tenant-a";

    public const string HermeticTestUserId = "user-a";

    public const string HermeticTestSchemeName = "HermeticTest";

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

    public static IServiceCollection ConfigureServices(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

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
        services.AddScoped<CircuitHandler, BackendCircuitIdentity>();
        services.AddTransient<BearerTokenDelegatingHandler>();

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
            .AddHttpMessageHandler<BearerTokenDelegatingHandler>();
        services.AddHealthChecks().AddCheck<ServerReadinessCheck>(
            nameof(ServerReadinessCheck), tags: [new HexalithServiceDefaultsOptions().ReadinessTag]);

        // services.Replace (rather than TryAddScoped or AddScoped) atomically swaps out
        // FrontComposer's NullUserContextAccessor (registered via TryAddScoped in AddHexalithFrontComposer
        // at Shell/Extensions/ServiceCollectionExtensions.cs:236) so the FoldersUserContextAccessor
        // wins deterministically. Decision rationale lives in the story's "Why `services.Replace`" note.
        services.Replace(new ServiceDescriptor(
            typeof(IUserContextAccessor),
            typeof(FoldersUserContextAccessor),
            ServiceLifetime.Scoped));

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
            return HermeticTestSchemeName;
        }

        // Production path: real OIDC. Authority MUST be present outside Development so a missing
        // env-var cannot silently disable auth in production.
        if (string.IsNullOrWhiteSpace(options.Authority) && !environment.IsDevelopment())
        {
            throw new InvalidOperationException(
                $"{FoldersAuthenticationOptions.SectionName}:Authority is required outside Development; refusing to start with no auth in a non-dev environment.");
        }

        if (!environment.IsDevelopment() && !environment.IsEnvironment(TestEnvironmentName))
        {
            if (!Uri.TryCreate(options.Authority, UriKind.Absolute, out Uri? authorityUri)
                || !string.Equals(authorityUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"{FoldersAuthenticationOptions.SectionName}:Authority must use https:// outside Development and Test; refusing to start with insecure OIDC authority.");
            }

            if (!options.RequireHttpsMetadata)
            {
                throw new InvalidOperationException(
                    $"{FoldersAuthenticationOptions.SectionName}:RequireHttpsMetadata must be true outside Development and Test; refusing to start with insecure OIDC metadata transport.");
            }
        }

        services
            .AddAuthentication(authOptions =>
            {
                authOptions.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                authOptions.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
            })
            .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, cookie =>
            {
                // Only the readiness policy challenges the cookie scheme directly.
                // Page challenges still use the interactive OIDC flow.
                cookie.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
            })
            .AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, oidc =>
            {
                oidc.Authority = options.Authority;
                oidc.ClientId = options.ClientId;
                oidc.RequireHttpsMetadata = options.RequireHttpsMetadata;
                oidc.ResponseType = "code";
                oidc.MapInboundClaims = false;
                // Server-side Blazor keeps tokens in the protected auth session so backend API calls can
                // attach the access token; console state, logs, and projections only use metadata claims.
                oidc.SaveTokens = true;
                oidc.GetClaimsFromUserInfoEndpoint = true;
                oidc.Scope.Add("openid");
                oidc.Scope.Add("profile");
            });
        return CookieAuthenticationDefaults.AuthenticationScheme;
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
        }).AllowAnonymous();
        app.MapHealthChecks(probeOptions.ReadinessEndpointPath, new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains(probeOptions.ReadinessTag),
            ResultStatusCodes = HexalithServiceDefaults.CreateHealthStatusCodes(),
            ResponseWriter = ServerReadinessCheck.WriteResponseAsync,
        }).WithMetadata(new HttpMethodMetadata([HttpMethods.Get]))
            .RequireAuthorization(nameof(ServerReadinessCheck))
            .Add(static endpoint =>
            {
                // Bound concurrent authenticated probes because FoldersIngress exempts probe paths.
                RequestDelegate run = endpoint.RequestDelegate!;
                int active = 0;
                endpoint.RequestDelegate = async context =>
                {
                    try
                    {
                        if (Interlocked.Increment(ref active) > 8)
                        {
                            await ServerReadinessCheck.WriteBusyResponseAsync(context).ConfigureAwait(false);
                            return;
                        }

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

        return app;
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
            .AddHttpMessageHandler<BearerTokenDelegatingHandler>();
    }

    /// <summary>
    /// Authentication handler used by the hermetic-test path. It accepts the fixed
    /// <see cref="HermeticTestStaticToken"/> bearer token and surfaces a fixed
    /// <c>tenant_id=tenant-a</c>/<c>NameIdentifier=user-a</c> principal. Strictly Development/Test only
    /// (gated above in <see cref="ConfigureAuthentication"/>).
    /// </summary>
    private sealed class HermeticTestAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public HermeticTestAuthenticationHandler(
            IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder)
            : base(options, logger, encoder)
        {
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            string? authorization = Request.Headers.Authorization;
            if (string.IsNullOrWhiteSpace(authorization))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            const string prefix = "Bearer ";
            if (!authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            string token = authorization[prefix.Length..].Trim();
            if (!string.Equals(token, HermeticTestStaticToken, StringComparison.Ordinal))
            {
                return Task.FromResult(AuthenticateResult.Fail("Hermetic-test token mismatch."));
            }

            Claim[] claims =
            [
                new Claim("tenant_id", HermeticTestTenantId),
                new Claim(ClaimTypes.NameIdentifier, HermeticTestUserId),
            ];
            ClaimsIdentity identity = new(claims, Scheme.Name);
            ClaimsPrincipal principal = new(identity);
            AuthenticationProperties properties = new();
            if (Request.Path == new HexalithServiceDefaultsOptions().ReadinessEndpointPath)
            {
                properties.StoreTokens([new AuthenticationToken { Name = "access_token", Value = token }]);
            }

            AuthenticationTicket ticket = new(principal, properties, Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
