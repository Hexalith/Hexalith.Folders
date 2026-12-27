using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Threading.RateLimiting;

using Hexalith.Folders.AdapterCore;
using Hexalith.Folders.Client;
using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Ingress;
using Hexalith.Folders.UI.Components.Models;
using Hexalith.Folders.UI.Configuration;
using Hexalith.Folders.UI.Infrastructure;
using Hexalith.Folders.UI.Services;
using Hexalith.FrontComposer.Contracts.Rendering;
using Hexalith.FrontComposer.Shell.Extensions;
using Hexalith.FrontComposer.Shell.Options;
using Hexalith.FrontComposer.Shell.Services.Auth;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using NSubstitute;

using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.UI.Tests;

/// <summary>
/// Verifies fail-closed authorization, anonymous liveness, non-Development OIDC HTTPS enforcement,
/// inbound insecure bearer rejection, and outbound bearer transport checks in <see cref="Hexalith.Folders.UI"/>.
/// </summary>
public sealed class UiSecurityHardeningTests
{
    private const string BearerSentinel = "UI_BEARER_SECRET_SENTINEL_13_2";

    [Fact]
    public void FoldersAuthenticationOptions_DefaultsRequireHttpsMetadataToTrue()
    {
        FoldersAuthenticationOptions options = new();
        options.RequireHttpsMetadata.ShouldBeTrue();
    }

    [Fact]
    public void Composition_EnforcesFailClosedDefaultAndFallbackAuthorizationPolicies()
    {
        (IServiceCollection services, _, _) = CompositionRootFactory.Build(
            CompositionRootFactory.WithAuthority("https://keycloak.invalid/realms/hexalith"),
            Environments.Production);

        using ServiceProvider provider = services.BuildServiceProvider();
        AuthorizationOptions authOptions = provider.GetRequiredService<IOptions<AuthorizationOptions>>().Value;

        authOptions.DefaultPolicy.Requirements.ShouldNotBeEmpty();
        authOptions.FallbackPolicy.ShouldNotBeNull();
        authOptions.FallbackPolicy.Requirements.ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void NonDevelopment_RefusesHttpAuthorityAndDisabledHttpsMetadata(string environmentName)
    {
        Dictionary<string, string?> httpAuthority = new()
        {
            [$"{FoldersAuthenticationOptions.SectionName}:Authority"] = "http://keycloak.invalid/realms/hexalith",
            [$"{FoldersAuthenticationOptions.SectionName}:ClientId"] = "hexalith-folders",
        };
        InvalidOperationException httpEx = Should.Throw<InvalidOperationException>(
            () => CompositionRootFactory.Build(httpAuthority, environmentName));
        httpEx.Message.ShouldContain($"{FoldersAuthenticationOptions.SectionName}:Authority must use https:// outside Development;");

        Dictionary<string, string?> disabledMetadata = new()
        {
            [$"{FoldersAuthenticationOptions.SectionName}:Authority"] = "https://keycloak.invalid/realms/hexalith",
            [$"{FoldersAuthenticationOptions.SectionName}:ClientId"] = "hexalith-folders",
            [$"{FoldersAuthenticationOptions.SectionName}:RequireHttpsMetadata"] = "false",
        };
        Should.Throw<InvalidOperationException>(() => CompositionRootFactory.Build(disabledMetadata, environmentName));
    }

    [Fact]
    public async Task TestEnvironment_RefusesHttpOidcAuthorityAndAllowsHttpsOidcAuthority()
    {
        Dictionary<string, string?> httpAuthority = new()
        {
            [$"{FoldersAuthenticationOptions.SectionName}:Authority"] = "http://keycloak.invalid/realms/hexalith",
            [$"{FoldersAuthenticationOptions.SectionName}:ClientId"] = "hexalith-folders",
        };
        InvalidOperationException httpEx = Should.Throw<InvalidOperationException>(
            () => CompositionRootFactory.Build(httpAuthority, CompositionRoot.TestEnvironmentName));
        httpEx.Message.ShouldContain($"{FoldersAuthenticationOptions.SectionName}:Authority must use https:// outside Development;");

        IDictionary<string, string?> httpsAuthority = CompositionRootFactory.WithAuthority("https://keycloak.invalid/realms/hexalith");
        (IServiceCollection httpsServices, _, _) = CompositionRootFactory.Build(httpsAuthority, CompositionRoot.TestEnvironmentName);
        await using ServiceProvider httpsProvider = httpsServices.BuildServiceProvider(validateScopes: true);
        OpenIdConnectOptions httpsOidc = httpsProvider
            .GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(FrontComposerTokenRelayServiceExtensions.OidcChallengeScheme);
        httpsOidc.Authority.ShouldBe("https://keycloak.invalid/realms/hexalith");
        httpsOidc.RequireHttpsMetadata.ShouldBeTrue();

        IDictionary<string, string?> httpsRelaxedMetadata = CompositionRootFactory.WithAuthority("https://keycloak.invalid/realms/hexalith");
        httpsRelaxedMetadata[$"{FoldersAuthenticationOptions.SectionName}:RequireHttpsMetadata"] = "false";
        InvalidOperationException relaxedEx = Should.Throw<InvalidOperationException>(
            () => CompositionRootFactory.Build(httpsRelaxedMetadata, CompositionRoot.TestEnvironmentName));
        relaxedEx.Message.ShouldContain("RequireHttpsMetadata must be true outside Development");
    }

    [Theory]
    [InlineData("https://user:pass@keycloak.invalid/realms/hexalith")]
    [InlineData("https://keycloak.invalid/realms/hexalith?foo=bar")]
    [InlineData("https://keycloak.invalid/realms/hexalith#frag")]
    [InlineData("https:///realms/hexalith")]
    public void OidcAuthorityValidation_RejectsUserInfoQueryFragmentAndBlankHost(string invalidAuthority)
    {
        IDictionary<string, string?> config = CompositionRootFactory.WithAuthority(invalidAuthority);
        Should.Throw<InvalidOperationException>(() => CompositionRootFactory.Build(config, Environments.Production));
        Should.Throw<InvalidOperationException>(() => CompositionRootFactory.Build(config, Environments.Development));
    }

    [Fact]
    public async Task UiSdkClient_DisablesCookiesUsesLoopbackBypassProxyAndRejectsUserInfoUris()
    {
        IDictionary<string, string?> config = CompositionRootFactory.WithAuthority("https://keycloak.invalid/realms/hexalith");
        config["Folders:Client:BaseAddress"] = "https://folders.example.invalid/";
        (IServiceCollection services, _, _) = CompositionRootFactory.Build(config, Environments.Production);
        await using ServiceProvider provider = services.BuildServiceProvider(validateScopes: true);

        IHttpMessageHandlerFactory factory = provider.GetRequiredService<IHttpMessageHandlerFactory>();
        HttpMessageHandler handler = factory.CreateHandler(typeof(Hexalith.Folders.Client.Generated.IClient).Name);
        while (handler is DelegatingHandler delegating)
        {
            handler = delegating.InnerHandler!;
        }

        SocketsHttpHandler primary = handler.ShouldBeOfType<SocketsHttpHandler>();
        primary.UseCookies.ShouldBeFalse();
        primary.AllowAutoRedirect.ShouldBeFalse();
        primary.Proxy.ShouldBeOfType<Hexalith.Folders.AdapterCore.LoopbackBypassProxy>();

        Hexalith.Folders.AdapterCore.BearerTransportPolicy.IsAllowed(new Uri("https://user:pass@folders.example.invalid/")).ShouldBeFalse();
        Hexalith.Folders.AdapterCore.BearerTransportPolicy.IsAllowed(new Uri("http://user:pass@localhost:8080/")).ShouldBeFalse();
    }

    [Fact]
    public async Task UiPipeline_RequiresAuthForPagesAndStaticAssetsWhileAllowingAlive()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = CompositionRoot.TestEnvironmentName,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration[FoldersAuthenticationOptions.SectionName + ":Mode"] = FoldersAuthenticationOptions.HermeticTestMode;
        builder.Configuration["Folders:Client:BaseAddress"] = "http://127.0.0.1:1/";
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddFoldersUiHost();

        await using WebApplication app = builder.Build();
        app.UseUiPipeline();
        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            Uri baseUri = new(app.Urls.Single(), UriKind.Absolute);
            using HttpClient client = new(new SocketsHttpHandler { AllowAutoRedirect = false })
            {
                BaseAddress = baseUri,
            };

            using HttpResponseMessage alive = await client.GetAsync("/alive", TestContext.Current.CancellationToken);
            alive.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await alive.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("Healthy");

            app.Services.GetServices<TracerProvider>().ShouldHaveSingleItem();
            app.Services.GetServices<MeterProvider>().ShouldHaveSingleItem();
            app.Services.GetServices<ILoggerProvider>().OfType<OpenTelemetryLoggerProvider>().ShouldHaveSingleItem();
            app.Services.GetRequiredService<ILoggerFactory>()
                .CreateLogger("Microsoft.AspNetCore.Hosting.Diagnostics")
                .IsEnabled(LogLevel.Information)
                .ShouldBeFalse();

            HealthCheckServiceOptions healthOptions = app.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value;
            HealthCheckRegistration selfCheck = healthOptions.Registrations.Single(static registration =>
                string.Equals(registration.Name, "self", StringComparison.Ordinal));
            selfCheck.Tags.ShouldContain("live");
            healthOptions.Registrations.ShouldNotContain(static registration =>
                string.Equals(registration.Name, "live", StringComparison.Ordinal));

            HttpMessageHandler typedClientHandler = app.Services
                .GetRequiredService<IHttpMessageHandlerFactory>()
                .CreateHandler(nameof(Hexalith.Folders.Client.Generated.IClient));
            List<Type> handlerTypes = [];
            while (typedClientHandler is DelegatingHandler delegating)
            {
                handlerTypes.Add(delegating.GetType());
                typedClientHandler = delegating.InnerHandler!;
            }

            int outerIndex = handlerTypes.IndexOf(typeof(BearerTokenDelegatingHandler));
            int relayIndex = handlerTypes.IndexOf(typeof(FrontComposerGatewayAuthorizationHandler));
            int fallbackIndex = handlerTypes.IndexOf(typeof(HttpContextAccessTokenFallbackHandler));
            outerIndex.ShouldBeGreaterThanOrEqualTo(0);
            relayIndex.ShouldBeGreaterThan(outerIndex);
            fallbackIndex.ShouldBeGreaterThan(relayIndex);
            handlerTypes.ShouldAllBe(static type =>
                !(type.FullName ?? string.Empty).Contains("ResilienceHandler", StringComparison.Ordinal));

            foreach (string protectedRoute in new[] { "/", "/folders", "/_framework/blazor.web.js", "/unclassified-static.txt" })
            {
                using HttpResponseMessage denied = await client.GetAsync(protectedRoute, TestContext.Current.CancellationToken);
                denied.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, protectedRoute);
            }

            using HttpRequestMessage authenticated = new(HttpMethod.Get, "/");
            authenticated.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CompositionRoot.HermeticTestStaticToken);
            using HttpResponseMessage allowed = await client.SendAsync(authenticated, TestContext.Current.CancellationToken);
            allowed.StatusCode.ShouldBe(HttpStatusCode.OK);

            using HttpRequestMessage insecureBearer = new(HttpMethod.Get, "/");
            insecureBearer.Headers.Host = "console.example.invalid";
            insecureBearer.Headers.Authorization = new AuthenticationHeaderValue("Bearer", BearerSentinel);
            using HttpResponseMessage rejected = await client.SendAsync(insecureBearer, TestContext.Current.CancellationToken);
            rejected.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            string body = await rejected.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            body.ShouldNotContain(BearerSentinel, Case.Sensitive);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task BearerTokenDelegatingHandler_EnforcesHttpsOrLoopbackAndLeavesBaseAddressPermissive()
    {
        ServiceCollection clientServices = [];
        clientServices.AddFoldersClient(options => options.BaseAddress = new Uri("http://folders"));
        using ServiceProvider clientProvider = clientServices.BuildServiceProvider();
        IOptions<FoldersClientOptions> resolvedClientOptions = clientProvider.GetRequiredService<IOptions<FoldersClientOptions>>();
        resolvedClientOptions.Value.BaseAddress.ShouldBe(new Uri("http://folders"));

        IAuthenticationService authService = Substitute.For<IAuthenticationService>();
        AuthenticationProperties props = new();
        props.StoreTokens([new AuthenticationToken { Name = "access_token", Value = BearerSentinel }]);
        authService.AuthenticateAsync(Arg.Any<HttpContext>(), Arg.Any<string?>())
            .Returns(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity("test")), props, "test")));

        ServiceCollection requestServices = [];
        requestServices.AddSingleton(authService);
        await using ServiceProvider sp = requestServices.BuildServiceProvider();
        DefaultHttpContext httpContext = new() { RequestServices = sp };
        IHttpContextAccessor accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns(httpContext);

        CapturingInnerHandler inner = new();
        CircuitServicesAccessor circuitAccessor = new();
        FrontComposerUserTokenStore tokenStore = new();
        using HttpContextAccessTokenFallbackHandler fallbackHandler = new(accessor, circuitAccessor) { InnerHandler = inner };
        using FrontComposerGatewayAuthorizationHandler relayHandler = new(
            accessor,
            circuitAccessor,
            tokenStore,
            Options.Create(CreateClaimAliasOptions()))
        {
            InnerHandler = fallbackHandler,
        };
        using BearerTokenDelegatingHandler handler = new(circuitAccessor) { InnerHandler = relayHandler };
        using HttpMessageInvoker invoker = new(handler);

        using HttpRequestMessage unsafeRequest = new(HttpMethod.Get, "http://folders.example.invalid/api/v1/folders");
        await Should.ThrowAsync<UnsafeBearerTransportException>(
            () => invoker.SendAsync(unsafeRequest, TestContext.Current.CancellationToken));
        inner.SentRequests.ShouldBeEmpty();
        unsafeRequest.Headers.Authorization.ShouldBeNull();

        foreach (string safeUrl in new[]
        {
            "https://folders.example.invalid/api/v1/folders",
            "http://127.0.0.1:8080/api/v1/folders",
            "http://localhost:8080/api/v1/folders",
        })
        {
            using HttpRequestMessage safeRequest = new(HttpMethod.Get, safeUrl);
            using HttpResponseMessage response = await invoker.SendAsync(safeRequest, TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        inner.SentRequests.Count.ShouldBe(3);
        inner.SentRequests.ShouldAllBe(auth => auth == $"Bearer {BearerSentinel}");
    }

    [Fact]
    public async Task FrontComposerGatewayAuthorization_RelaysSessionTokenAndFailsClosedWhenRevokedOrInCircuit()
    {
        const string sessionToken = "FC_SESSION_STORE_TOKEN_11_11";
        const string staleCookieToken = "STALE_COOKIE_FALLBACK_TOKEN_11_11";
        const string sessionId = "session-11-11-active";

        IDictionary<string, string?> settings = CompositionRootFactory.WithAuthority("https://keycloak.invalid/realms/hexalith");
        (IServiceCollection services, _, _) = CompositionRootFactory.Build(settings, Environments.Production);

        AuthenticationStateProvider authentication = Substitute.For<AuthenticationStateProvider>();
        ClaimsPrincipal sessionPrincipal = new(new ClaimsIdentity(
        [
            new Claim("tenant_id", "tenant-a"),
            new Claim("sub", "user-oidc"),
            new Claim(FrontComposerTokenSession.ClaimType, sessionId),
        ],
        "Cookies"));
        authentication.GetAuthenticationStateAsync().Returns(new AuthenticationState(sessionPrincipal));
        services.Replace(ServiceDescriptor.Scoped(_ => authentication));

        IAuthenticationService authService = Substitute.For<IAuthenticationService>();
        AuthenticationProperties staleProps = new();
        staleProps.StoreTokens([new AuthenticationToken { Name = "access_token", Value = staleCookieToken }]);
        authService.AuthenticateAsync(Arg.Any<HttpContext>(), Arg.Any<string?>())
            .Returns(AuthenticateResult.Success(new AuthenticationTicket(sessionPrincipal, staleProps, "Cookies")));

        ServiceCollection requestServices = [];
        requestServices.AddSingleton(authService);
        await using ServiceProvider requestSp = requestServices.BuildServiceProvider();

        DefaultHttpContext? activeHttpContext = null;
        IHttpContextAccessor httpContextAccessor = Substitute.For<IHttpContextAccessor>();
        httpContextAccessor.HttpContext.Returns(_ => activeHttpContext);
        services.Replace(ServiceDescriptor.Singleton(httpContextAccessor));

        await using ServiceProvider provider = services.BuildServiceProvider(validateScopes: true);
        FrontComposerUserTokenStore tokenStore = provider.GetRequiredService<FrontComposerUserTokenStore>();
        FrontComposerTokenSession session = new(sessionId, "user-oidc", "tenant-a");
        tokenStore.Set(session, sessionToken, DateTimeOffset.UtcNow.AddMinutes(10));

        using CapturingInnerHandler transport = new();
        using HttpContextAccessTokenFallbackHandler fallbackHandler = provider.GetRequiredService<HttpContextAccessTokenFallbackHandler>();
        fallbackHandler.InnerHandler = transport;
        using FrontComposerGatewayAuthorizationHandler relayHandler = provider.GetRequiredService<FrontComposerGatewayAuthorizationHandler>();
        relayHandler.InnerHandler = fallbackHandler;
        using BearerTokenDelegatingHandler outerHandler = provider.GetRequiredService<BearerTokenDelegatingHandler>();
        outerHandler.InnerHandler = relayHandler;
        using HttpClient httpClient = new(outerHandler, disposeHandler: false);

        using IServiceScope circuitScope = provider.CreateScope();
        CircuitServicesAccessor circuitAccessor = provider.GetRequiredService<CircuitServicesAccessor>();
        FrontComposerCircuitServicesHandler circuitHandler = new(circuitScope.ServiceProvider, circuitAccessor);

        // 1. Active interactive circuit (HttpContext is null) relays token from FrontComposerUserTokenStore.
        await circuitHandler.CreateInboundActivityHandler(async _ =>
        {
            using HttpResponseMessage response = await httpClient
                .GetAsync("https://folders.invalid/api/v1/folders", TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        })(null!).ConfigureAwait(true);

        transport.SentRequests.ShouldHaveSingleItem().ShouldBe($"Bearer {sessionToken}");

        // 2. Revoking the FrontComposer token session fails closed even on an HTTP request with stale cookie tokens.
        tokenStore.Remove(session);
        activeHttpContext = new DefaultHttpContext { RequestServices = requestSp, User = sessionPrincipal };
        using (HttpResponseMessage revokedResponse = await httpClient
            .GetAsync("https://folders.invalid/api/v1/folders", TestContext.Current.CancellationToken))
        {
            revokedResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        transport.SentRequests.Count.ShouldBe(2);
        transport.SentRequests[1].ShouldBeNull();

        // 3. An interactive circuit without a FrontComposerTokenSession must never fall back to stale HttpContext cookies.
        ClaimsPrincipal circuitWithoutSession = new(new ClaimsIdentity(
            [new Claim("tenant_id", "tenant-a"), new Claim("sub", "user-oidc")],
            "Cookies"));
        authentication.GetAuthenticationStateAsync().Returns(new AuthenticationState(circuitWithoutSession));
        activeHttpContext = new DefaultHttpContext { RequestServices = requestSp, User = circuitWithoutSession };
        await circuitHandler.CreateInboundActivityHandler(async _ =>
        {
            using HttpResponseMessage response = await httpClient
                .GetAsync("https://folders.invalid/api/v1/folders", TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        })(null!).ConfigureAwait(true);

        transport.SentRequests.Count.ShouldBe(3);
        transport.SentRequests[2].ShouldBeNull();
    }

    [Fact]
    public async Task OidcConfiguration_PreservesRequireHttpsMetadataAndInteractiveChallengeScheme()
    {
        // Production enforces HTTPS metadata, OIDC interactive challenge scheme, and cookie 401 for readiness.
        (IServiceCollection prodServices, _, _) = CompositionRootFactory.Build(
            CompositionRootFactory.WithAuthority("https://keycloak.invalid/realms/hexalith"),
            Environments.Production);
        await using ServiceProvider prodProvider = prodServices.BuildServiceProvider(validateScopes: true);

        AuthenticationOptions prodAuth = prodProvider.GetRequiredService<IOptions<AuthenticationOptions>>().Value;
        prodAuth.DefaultScheme.ShouldBe(CookieAuthenticationDefaults.AuthenticationScheme);
        prodAuth.DefaultChallengeScheme.ShouldBe(FrontComposerTokenRelayServiceExtensions.OidcChallengeScheme);

        OpenIdConnectOptions prodOidc = prodProvider
            .GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(FrontComposerTokenRelayServiceExtensions.OidcChallengeScheme);
        prodOidc.Authority.ShouldBe("https://keycloak.invalid/realms/hexalith");
        prodOidc.ClientId.ShouldBe("hexalith-folders");
        prodOidc.SignInScheme.ShouldBe(CookieAuthenticationDefaults.AuthenticationScheme);
        prodOidc.ResponseType.ShouldBe("code");
        prodOidc.MapInboundClaims.ShouldBeFalse();
        prodOidc.SaveTokens.ShouldBeTrue();
        prodOidc.GetClaimsFromUserInfoEndpoint.ShouldBeTrue();
        prodOidc.RequireHttpsMetadata.ShouldBeTrue();

        CookieAuthenticationOptions prodCookie = prodProvider
            .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        DefaultHttpContext cookieChallengeContext = new();
        AuthenticationScheme cookieScheme = new(
            CookieAuthenticationDefaults.AuthenticationScheme,
            displayName: null,
            typeof(CookieAuthenticationHandler));
        await prodCookie.Events.OnRedirectToLogin(new RedirectContext<CookieAuthenticationOptions>(
            cookieChallengeContext,
            cookieScheme,
            prodCookie,
            new AuthenticationProperties(),
            "/authentication/challenge"));
        cookieChallengeContext.Response.StatusCode.ShouldBe(StatusCodes.Status401Unauthorized);
        cookieChallengeContext.Response.Headers.Location.ToString().ShouldBeEmpty();

        // Development honors explicit RequireHttpsMetadata (true by default, false when configured).
        IDictionary<string, string?> devDefault = CompositionRootFactory.WithAuthority("http://localhost:8080/realms/hexalith");
        (IServiceCollection devDefaultServices, _, _) = CompositionRootFactory.Build(devDefault, Environments.Development);
        await using ServiceProvider devDefaultProvider = devDefaultServices.BuildServiceProvider(validateScopes: true);
        devDefaultProvider
            .GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(FrontComposerTokenRelayServiceExtensions.OidcChallengeScheme)
            .RequireHttpsMetadata.ShouldBeTrue();

        IDictionary<string, string?> devRelaxed = CompositionRootFactory.WithAuthority("http://localhost:8080/realms/hexalith");
        devRelaxed[$"{FoldersAuthenticationOptions.SectionName}:RequireHttpsMetadata"] = "false";
        (IServiceCollection devRelaxedServices, _, _) = CompositionRootFactory.Build(devRelaxed, Environments.Development);
        await using ServiceProvider devRelaxedProvider = devRelaxedServices.BuildServiceProvider(validateScopes: true);
        devRelaxedProvider
            .GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(FrontComposerTokenRelayServiceExtensions.OidcChallengeScheme)
            .RequireHttpsMetadata.ShouldBeFalse();
    }

    [Fact]
    public async Task OidcPipeline_MapsChallengeAnonymouslyAndSignOutRequiresAuthAndRevokesTokenSession()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration[FoldersAuthenticationOptions.SectionName + ":Authority"] = "https://keycloak.invalid/realms/hexalith";
        builder.Configuration["Folders:Client:BaseAddress"] = "http://127.0.0.1:1/";
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddFoldersUiHost();

        await using WebApplication app = builder.Build();
        app.UseUiPipeline();
        await app.StartAsync(cancellation);

        try
        {
            Microsoft.AspNetCore.Routing.EndpointDataSource dataSource = app.Services
                .GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>();
            Microsoft.AspNetCore.Routing.RouteEndpoint challengeEndpoint = dataSource.Endpoints
                .OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
                .Single(static e => string.Equals(e.RoutePattern.RawText?.TrimStart('/'), "authentication/challenge", StringComparison.Ordinal));
            challengeEndpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldNotBeNull();

            Microsoft.AspNetCore.Routing.RouteEndpoint signOutEndpoint = dataSource.Endpoints
                .OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
                .Single(static e => string.Equals(e.RoutePattern.RawText?.TrimStart('/'), "authentication/sign-out", StringComparison.Ordinal));
            signOutEndpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();

            const string sessionId = "signout-session-11-11";
            FrontComposerUserTokenStore tokenStore = app.Services.GetRequiredService<FrontComposerUserTokenStore>();
            FrontComposerTokenSession tokenSession = new(sessionId, "user-signout", "tenant-a");
            tokenStore.Set(tokenSession, "active-token-11-11", DateTimeOffset.UtcNow.AddMinutes(10));
            tokenStore.TryGet(tokenSession, out _).ShouldBeTrue();

            CookieAuthenticationOptions cookies = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                .Get(CookieAuthenticationDefaults.AuthenticationScheme);
            ClaimsPrincipal principal = new(new ClaimsIdentity(
            [
                new Claim("tenant_id", "tenant-a"),
                new Claim("sub", "user-signout"),
                new Claim(FrontComposerTokenSession.ClaimType, sessionId),
            ],
            CookieAuthenticationDefaults.AuthenticationScheme));
            AuthenticationTicket ticket = new(principal, new AuthenticationProperties(), CookieAuthenticationDefaults.AuthenticationScheme);

            using HttpClient client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            {
                BaseAddress = new Uri(app.Urls.Single(), UriKind.Absolute),
            };
            client.DefaultRequestHeaders.Add("Cookie", $"{cookies.Cookie.Name}={cookies.TicketDataFormat.Protect(ticket)}");

            using HttpResponseMessage signOutResponse = await client.GetAsync("/authentication/sign-out?returnUrl=/", cancellation);
            signOutResponse.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            signOutResponse.Headers.Location?.ToString().ShouldBe("/");
            tokenStore.TryGet(tokenSession, out _).ShouldBeFalse();
        }
        finally
        {
            await app.StopAsync(cancellation);
        }
    }

    [Fact]
    public async Task OidcOnTicketReceived_KeycloakEventStoreTenantClaim_CapturesSessionRelaysBearerAndPassesReadiness()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        const string keycloakToken = "keycloak-access-token-11-11";
        int readyObservations = 0;
        List<string?> observedApiAuthorizations = [];

        WebApplicationBuilder serverBuilder = WebApplication.CreateBuilder();
        serverBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication server = serverBuilder.Build();
        server.MapGet("/ready", (HttpContext context) =>
        {
            Interlocked.Increment(ref readyObservations);
            return context.Request.Headers.Authorization == $"Bearer {keycloakToken}"
                ? Results.Text("Healthy")
                : Results.Unauthorized();
        });
        server.MapGet("/api/v1/folders", (HttpContext context) =>
        {
            observedApiAuthorizations.Add(context.Request.Headers.Authorization.ToString() is { Length: > 0 } auth ? auth : null);
            return Results.Ok();
        });
        await server.StartAsync(cancellation);

        WebApplicationBuilder uiBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        uiBuilder.Configuration[FoldersAuthenticationOptions.SectionName + ":Authority"] = "https://keycloak.invalid/realms/hexalith";
        uiBuilder.Configuration["Folders:Client:BaseAddress"] = server.Urls.Single();
        uiBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        uiBuilder.AddFoldersUiHost();

        await using WebApplication ui = uiBuilder.Build();
        ui.UseUiPipeline();
        await ui.StartAsync(cancellation);

        try
        {
            OpenIdConnectOptions oidcOptions = ui.Services
                .GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
                .Get(FrontComposerTokenRelayServiceExtensions.OidcChallengeScheme);
            DateTimeOffset expiresAt = ui.Services.GetRequiredService<TimeProvider>().GetUtcNow().AddMinutes(10);
            ClaimsPrincipal keycloakPrincipal = new(new ClaimsIdentity(
            [
                new Claim("sub", "tenant-a-user"),
                new Claim("eventstore:tenant", "tenant-a"),
            ],
            FrontComposerTokenRelayServiceExtensions.OidcChallengeScheme));
            AuthenticationProperties properties = new();
            properties.StoreTokens(
            [
                new AuthenticationToken { Name = "access_token", Value = keycloakToken },
                new AuthenticationToken { Name = "expires_at", Value = expiresAt.ToString("O", CultureInfo.InvariantCulture) },
            ]);
            AuthenticationScheme oidcScheme = new(
                FrontComposerTokenRelayServiceExtensions.OidcChallengeScheme,
                FrontComposerTokenRelayServiceExtensions.OidcChallengeScheme,
                typeof(OpenIdConnectHandler));
            TicketReceivedContext ticketContext = new(
                new DefaultHttpContext { RequestServices = ui.Services },
                oidcScheme,
                oidcOptions,
                new AuthenticationTicket(keycloakPrincipal, properties, oidcScheme.Name));

            await oidcOptions.Events.OnTicketReceived(ticketContext).ConfigureAwait(true);

            ClaimsPrincipal signedInPrincipal = ticketContext.Principal.ShouldNotBeNull();
            string? sessionId = signedInPrincipal.FindFirst(FrontComposerTokenSession.ClaimType)?.Value;
            sessionId.ShouldNotBeNullOrWhiteSpace();

            // 1. FrontComposerUserTokenStore captured the token session under the Keycloak subject + eventstore:tenant claim.
            FrontComposerUserTokenStore tokenStore = ui.Services.GetRequiredService<FrontComposerUserTokenStore>();
            tokenStore.TryGet(new FrontComposerTokenSession(sessionId, "tenant-a-user", "tenant-a"), out string storedToken)
                .ShouldBeTrue();
            storedToken.ShouldBe(keycloakToken);

            // 2 & 3. Inside an interactive circuit (no HttpContext), ServerCircuitUserContextAccessor resolves identity
            // and the real IClient handler pipeline attaches the Bearer header via FrontComposerGatewayAuthorizationHandler.
            using IServiceScope circuitScope = ui.Services.CreateScope();
            IHostEnvironmentAuthenticationStateProvider hostAuth =
                (IHostEnvironmentAuthenticationStateProvider)circuitScope.ServiceProvider.GetRequiredService<AuthenticationStateProvider>();
            hostAuth.SetAuthenticationState(Task.FromResult(new AuthenticationState(signedInPrincipal)));
            FrontComposerCircuitServicesHandler circuitHandler = circuitScope.ServiceProvider
                .GetServices<CircuitHandler>()
                .OfType<FrontComposerCircuitServicesHandler>()
                .Single();
            IUserContextAccessor userContext = circuitScope.ServiceProvider.GetRequiredService<IUserContextAccessor>();
            HttpClient sdkHttpClient = circuitScope.ServiceProvider
                .GetRequiredService<IHttpClientFactory>()
                .CreateClient(nameof(IClient));

            string? observedTenant = null;
            string? observedUser = null;
            await circuitHandler.CreateInboundActivityHandler(async _ =>
            {
                observedTenant = userContext.TenantId;
                observedUser = userContext.UserId;
                using HttpResponseMessage apiResponse = await sdkHttpClient
                    .GetAsync("/api/v1/folders", cancellation)
                    .ConfigureAwait(true);
                apiResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            })(null!).ConfigureAwait(true);

            observedTenant.ShouldBe("tenant-a");
            observedUser.ShouldBe("tenant-a-user");
            observedApiAuthorizations.ShouldHaveSingleItem().ShouldBe($"Bearer {keycloakToken}");

            // 4. ServerReadinessCheck validates the session token over real HTTP /ready and returns Healthy (not 401).
            CookieAuthenticationOptions cookies = ui.Services
                .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                .Get(CookieAuthenticationDefaults.AuthenticationScheme);
            AuthenticationTicket cookieTicket = new(
                signedInPrincipal,
                ticketContext.Properties!,
                CookieAuthenticationDefaults.AuthenticationScheme);

            using HttpClient readinessClient = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            {
                BaseAddress = new Uri(ui.Urls.Single(), UriKind.Absolute),
            };
            readinessClient.DefaultRequestHeaders.Add("Cookie", $"{cookies.Cookie.Name}={cookies.TicketDataFormat.Protect(cookieTicket)}");

            using HttpResponseMessage readinessResponse = await readinessClient.GetAsync("/ready", cancellation);
            readinessResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await readinessResponse.Content.ReadAsStringAsync(cancellation)).ShouldBe("Healthy");
            readyObservations.ShouldBe(1);
        }
        finally
        {
            await ui.StopAsync(cancellation);
            await server.StopAsync(cancellation);
        }
    }

    [Theory]
    [InlineData("conflicting-aliases")]
    [InlineData("multi-valued-eventstore-tenant")]
    public async Task OidcOnTicketReceived_ConflictingOrMultiValuedTenantClaims_FailClosedAcrossUserContextRelayAndReadiness(
        string scenario)
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        const string keycloakToken = "keycloak-denied-token-11-11";
        int readyObservations = 0;
        List<string?> observedApiAuthorizations = [];

        WebApplicationBuilder serverBuilder = WebApplication.CreateBuilder();
        serverBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication server = serverBuilder.Build();
        server.MapGet("/ready", () =>
        {
            Interlocked.Increment(ref readyObservations);
            return Results.Text("Healthy");
        });
        server.MapGet("/api/v1/folders", (HttpContext context) =>
        {
            observedApiAuthorizations.Add(context.Request.Headers.Authorization.ToString() is { Length: > 0 } auth ? auth : null);
            return Results.Ok();
        });
        await server.StartAsync(cancellation);

        WebApplicationBuilder uiBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        uiBuilder.Configuration[FoldersAuthenticationOptions.SectionName + ":Authority"] = "https://keycloak.invalid/realms/hexalith";
        uiBuilder.Configuration["Folders:Client:BaseAddress"] = server.Urls.Single();
        uiBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        uiBuilder.AddFoldersUiHost();

        await using WebApplication ui = uiBuilder.Build();
        ui.UseUiPipeline();
        await ui.StartAsync(cancellation);

        try
        {
            OpenIdConnectOptions oidcOptions = ui.Services
                .GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
                .Get(FrontComposerTokenRelayServiceExtensions.OidcChallengeScheme);
            DateTimeOffset expiresAt = ui.Services.GetRequiredService<TimeProvider>().GetUtcNow().AddMinutes(10);
            Claim[] claims = scenario switch
            {
                "conflicting-aliases" =>
                [
                    new Claim("sub", "tenant-a-user"),
                    new Claim("eventstore:tenant", "tenant-a"),
                    new Claim("tenant_id", "tenant-b"),
                ],
                "multi-valued-eventstore-tenant" =>
                [
                    new Claim("sub", "tenant-a-user"),
                    new Claim("eventstore:tenant", "tenant-a"),
                    new Claim("eventstore:tenant", "tenant-b"),
                ],
                _ => throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "Unknown scenario."),
            };
            ClaimsPrincipal principal = new(new ClaimsIdentity(claims, FrontComposerTokenRelayServiceExtensions.OidcChallengeScheme));
            AuthenticationProperties properties = new();
            properties.StoreTokens(
            [
                new AuthenticationToken { Name = "access_token", Value = keycloakToken },
                new AuthenticationToken { Name = "expires_at", Value = expiresAt.ToString("O", CultureInfo.InvariantCulture) },
            ]);
            AuthenticationScheme oidcScheme = new(
                FrontComposerTokenRelayServiceExtensions.OidcChallengeScheme,
                FrontComposerTokenRelayServiceExtensions.OidcChallengeScheme,
                typeof(OpenIdConnectHandler));
            TicketReceivedContext ticketContext = new(
                new DefaultHttpContext { RequestServices = ui.Services },
                oidcScheme,
                oidcOptions,
                new AuthenticationTicket(principal, properties, oidcScheme.Name));

            await oidcOptions.Events.OnTicketReceived(ticketContext).ConfigureAwait(true);

            ClaimsPrincipal signedInPrincipal = ticketContext.Principal.ShouldNotBeNull();
            string? sessionId = signedInPrincipal.FindFirst(FrontComposerTokenSession.ClaimType)?.Value;
            sessionId.ShouldNotBeNullOrWhiteSpace();

            // 1. OnTicketReceived must NOT store any session token for either tenant.
            FrontComposerUserTokenStore tokenStore = ui.Services.GetRequiredService<FrontComposerUserTokenStore>();
            tokenStore.TryGet(new FrontComposerTokenSession(sessionId, "tenant-a-user", "tenant-a"), out _).ShouldBeFalse();
            tokenStore.TryGet(new FrontComposerTokenSession(sessionId, "tenant-a-user", "tenant-b"), out _).ShouldBeFalse();

            // 2 & 3. ServerCircuitUserContextAccessor returns null/null and real IClient relay attaches no Bearer header.
            using IServiceScope circuitScope = ui.Services.CreateScope();
            IHostEnvironmentAuthenticationStateProvider hostAuth =
                (IHostEnvironmentAuthenticationStateProvider)circuitScope.ServiceProvider.GetRequiredService<AuthenticationStateProvider>();
            hostAuth.SetAuthenticationState(Task.FromResult(new AuthenticationState(signedInPrincipal)));
            FrontComposerCircuitServicesHandler circuitHandler = circuitScope.ServiceProvider
                .GetServices<CircuitHandler>()
                .OfType<FrontComposerCircuitServicesHandler>()
                .Single();
            IUserContextAccessor userContext = circuitScope.ServiceProvider.GetRequiredService<IUserContextAccessor>();
            HttpClient sdkHttpClient = circuitScope.ServiceProvider
                .GetRequiredService<IHttpClientFactory>()
                .CreateClient(nameof(IClient));

            string? observedTenant = "non-null-sentinel";
            string? observedUser = "non-null-sentinel";
            await circuitHandler.CreateInboundActivityHandler(async _ =>
            {
                observedTenant = userContext.TenantId;
                observedUser = userContext.UserId;
                using HttpResponseMessage apiResponse = await sdkHttpClient
                    .GetAsync("/api/v1/folders", cancellation)
                    .ConfigureAwait(true);
                apiResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            })(null!).ConfigureAwait(true);

            observedTenant.ShouldBeNull();
            observedUser.ShouldBeNull();
            observedApiAuthorizations.ShouldHaveSingleItem().ShouldBeNull();

            // 4. Readiness fails closed with 401 (without invoking backend /ready) even though the cookie holds access_token.
            CookieAuthenticationOptions cookies = ui.Services
                .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                .Get(CookieAuthenticationDefaults.AuthenticationScheme);
            AuthenticationTicket cookieTicket = new(
                signedInPrincipal,
                ticketContext.Properties!,
                CookieAuthenticationDefaults.AuthenticationScheme);

            using HttpClient readinessClient = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            {
                BaseAddress = new Uri(ui.Urls.Single(), UriKind.Absolute),
            };
            readinessClient.DefaultRequestHeaders.Add("Cookie", $"{cookies.Cookie.Name}={cookies.TicketDataFormat.Protect(cookieTicket)}");

            using HttpResponseMessage readinessResponse = await readinessClient.GetAsync("/ready", cancellation);
            readinessResponse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await readinessResponse.Content.ReadAsByteArrayAsync(cancellation)).Length.ShouldBe(0);
            readyObservations.ShouldBe(0);
        }
        finally
        {
            await ui.StopAsync(cancellation);
            await server.StopAsync(cancellation);
        }
    }

    [Fact]
    public async Task InteractiveReadsShareTheVerifiedUserWindowAcrossBackendRequests()
    {
        var settings = CompositionRootFactory.WithAuthority("https://keycloak.invalid/realms/hexalith");
        settings["Folders:Ingress:PermitLimit"] = "1";
        (IServiceCollection services, _, _) = CompositionRootFactory.Build(settings, Environments.Production);
        var authentication = Substitute.For<AuthenticationStateProvider>();
        services.Replace(ServiceDescriptor.Scoped(_ => authentication));

        using ServiceProvider provider = services.BuildServiceProvider(validateScopes: true);
        CapturingInnerHandler transport = new();
        var handler = provider.GetRequiredService<BearerTokenDelegatingHandler>();
        handler.InnerHandler = transport;
        using HttpClient client = new(handler);
        using IServiceScope circuitScope = provider.CreateScope();
        FrontComposerCircuitServicesHandler circuit = new(
            circuitScope.ServiceProvider,
            provider.GetRequiredService<CircuitServicesAccessor>());

        foreach (var (actor, expected) in new[] { ("user-a", 200), ("user-a", 429), ("user-b", 200) })
        {
            ClaimsPrincipal user = new(new ClaimsIdentity(
                [new Claim("tenant_id", "tenant-a"), new Claim(ClaimTypes.NameIdentifier, actor)], "verified"));
            authentication.GetAuthenticationStateAsync().Returns(
                new AuthenticationState(user));
            await circuit.CreateInboundActivityHandler(async _ =>
            {
                using var response = await client.GetAsync("https://folders.invalid/resource", TestContext.Current.CancellationToken).ConfigureAwait(true);
                ((int)response.StatusCode).ShouldBe(expected);
                if (expected == 429)
                {
                    response.Headers.RetryAfter.ShouldNotBeNull();
                    string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
                    body.ShouldContain("provider_rate_limited");
                    body.ShouldContain("redacted");
                }
            })(null!);
        }

        transport.SentRequests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task InteractiveClientRead429_PreservesProviderRateLimitedThroughConsoleErrorPresenter()
    {
        IDictionary<string, string?> settings = CompositionRootFactory.WithAuthority("https://keycloak.invalid/realms/hexalith");
        settings["Folders:Ingress:PermitLimit"] = "1";
        (IServiceCollection services, _, _) = CompositionRootFactory.Build(settings, Environments.Production);
        AuthenticationStateProvider authentication = Substitute.For<AuthenticationStateProvider>();
        ClaimsPrincipal user = new(new ClaimsIdentity(
            [new Claim("tenant_id", "tenant-a"), new Claim(ClaimTypes.NameIdentifier, "user-429")], "verified"));
        authentication.GetAuthenticationStateAsync().Returns(new AuthenticationState(user));
        services.Replace(ServiceDescriptor.Scoped(_ => authentication));

        using ServiceProvider provider = services.BuildServiceProvider(validateScopes: true);

        using CapturingInnerHandler transport = new();
        BearerTokenDelegatingHandler handler = provider.GetRequiredService<BearerTokenDelegatingHandler>();
        handler.InnerHandler = transport;
        using HttpClient httpClient = new(handler, disposeHandler: false)
        {
            BaseAddress = new Uri("https://folders.invalid/"),
        };
        IClient sdkClient = new Hexalith.Folders.Client.Generated.Client(httpClient);

        using IServiceScope circuitScope = provider.CreateScope();
        FrontComposerCircuitServicesHandler circuit = new(
            circuitScope.ServiceProvider,
            provider.GetRequiredService<CircuitServicesAccessor>());

        await circuit.CreateInboundActivityHandler(async _ =>
        {
            using HttpResponseMessage first = await httpClient
                .GetAsync("https://folders.invalid/warmup", TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            first.StatusCode.ShouldBe(HttpStatusCode.OK);

            HexalithFoldersApiException exception = await Should.ThrowAsync<HexalithFoldersApiException>(
                () => sdkClient.GetFolderLifecycleStatusAsync(
                    "folder-1",
                    "corr-interactive-429",
                    ReadConsistencyClass.Eventually_consistent,
                    TestContext.Current.CancellationToken)).ConfigureAwait(true);

            exception.StatusCode.ShouldBe(StatusCodes.Status429TooManyRequests);
            exception.ProblemDetails.ShouldBeNull();

            ConsoleErrorView view = ConsoleErrorPresenter.FromException(exception, "corr-interactive-429");
            view.ReasonToken.ShouldBe("provider_rate_limited");
            view.Retryable.ShouldBe(true);
            view.ClientAction.ShouldBe("retry");
            view.CorrelationId.ShouldBe("corr-interactive-429");
            view.IsCorrelationRedacted.ShouldBeFalse();
            view.SafeExplanation.ShouldBe(ConsoleStatusText.ResolveErrorExplanation("provider_rate_limited"));
            view.SafeExplanation.ShouldNotBe(ConsoleStatusText.DefaultErrorExplanation);
        })(null!).ConfigureAwait(true);

        transport.SentRequests.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData(4.2, 60, 5)]
    [InlineData(0.2, 60, 1)]
    [InlineData(0.0, 60, 1)]
    [InlineData(null, 45, 45)]
    public async Task BearerTokenDelegatingHandler_HonorsLeaseRetryAfterMetadataAndClampsToOneSecond(
        double? leaseRetryAfterSeconds,
        int windowSeconds,
        int expectedRetryAfterSeconds)
    {
        TimeSpan? leaseRetryAfter = leaseRetryAfterSeconds is double seconds
            ? TimeSpan.FromSeconds(seconds)
            : null;
        using PartitionedRateLimiter<HttpContext> limiter = PartitionedRateLimiter.Create<HttpContext, string>(_ =>
            RateLimitPartition.Get("fixed", _ => new RejectedRetryAfterRateLimiter(leaseRetryAfter)));
        IOptions<FoldersServerIngressOptions> options = Options.Create(new FoldersServerIngressOptions
        {
            WindowSeconds = windowSeconds,
        });
        CircuitServicesAccessor circuitAccessor = new();
        using CapturingInnerHandler transport = new();
        using BearerTokenDelegatingHandler handler = new(circuitAccessor, limiter, options) { InnerHandler = transport };
        using HttpClient httpClient = new(handler, disposeHandler: false);

        AuthenticationStateProvider authentication = Substitute.For<AuthenticationStateProvider>();
        ClaimsPrincipal user = new(new ClaimsIdentity(
            [new Claim("tenant_id", "tenant-a"), new Claim(ClaimTypes.NameIdentifier, "user-retry")], "verified"));
        authentication.GetAuthenticationStateAsync().Returns(new AuthenticationState(user));

        ServiceCollection circuitServices = [];
        circuitServices.AddSingleton(authentication);
        await using ServiceProvider circuitProvider = circuitServices.BuildServiceProvider();
        FrontComposerCircuitServicesHandler circuit = new(circuitProvider, circuitAccessor);

        await circuit.CreateInboundActivityHandler(async _ =>
        {
            using HttpResponseMessage response = await httpClient
                .GetAsync("https://folders.invalid/resource", TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter.ShouldNotBeNull();
            response.Headers.RetryAfter.Delta.ShouldBe(TimeSpan.FromSeconds(expectedRetryAfterSeconds));
        })(null!).ConfigureAwait(true);

        transport.SentRequests.ShouldBeEmpty();
    }

    [Fact]
    public async Task FrontComposerCircuitServicesHandler_PreservesCapturedSynchronizationContextAndClearsCircuitServices()
    {
        AuthenticationStateProvider authentication = Substitute.For<AuthenticationStateProvider>();
        ClaimsPrincipal expectedUser = new(new ClaimsIdentity(
            [new Claim("tenant_id", "tenant-a"), new Claim(ClaimTypes.NameIdentifier, "user-sync")], "verified"));
        authentication.GetAuthenticationStateAsync().Returns(Task.FromResult(new AuthenticationState(expectedUser)));

        ServiceCollection circuitServices = [];
        circuitServices.AddSingleton(authentication);
        await using ServiceProvider circuitProvider = circuitServices.BuildServiceProvider();
        CircuitServicesAccessor circuitAccessor = new();
        FrontComposerCircuitServicesHandler circuit = new(circuitProvider, circuitAccessor);

        TrackingSynchronizationContext rendererContext = new();
        SynchronizationContext? observedBeforeYield = null;
        SynchronizationContext? observedAfterYield = null;
        IServiceProvider? observedServices = null;

        Func<CircuitInboundActivityContext, Task> handler = circuit.CreateInboundActivityHandler(async _ =>
        {
            observedBeforeYield = SynchronizationContext.Current;
            observedServices = circuitAccessor.Services;
            await Task.Yield();
            observedAfterYield = SynchronizationContext.Current;
        });

        Task activityTask;
        SynchronizationContext? previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(rendererContext);
        try
        {
            activityTask = handler(null!);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        await activityTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);

        observedBeforeYield.ShouldBeSameAs(rendererContext);
        observedAfterYield.ShouldBeSameAs(rendererContext);
        observedServices.ShouldBeSameAs(circuitProvider);
        rendererContext.PostCount.ShouldBeGreaterThanOrEqualTo(1);
        circuitAccessor.Services.ShouldBeNull();
    }

    private static FrontComposerAuthenticationOptions CreateClaimAliasOptions()
    {
        FrontComposerAuthenticationOptions options = new();
        options.TenantClaimTypes.Add(CompositionRoot.EventStoreTenantClaimType);
        options.TenantClaimTypes.Add(CompositionRoot.TenantClaimType);
        options.UserClaimTypes.Add(ClaimTypes.NameIdentifier);
        options.UserClaimTypes.Add("sub");
        return options;
    }

    private sealed class CapturingInnerHandler : HttpMessageHandler
    {
        public List<string?> SentRequests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            SentRequests.Add(request.Headers.Authorization?.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private sealed class RejectedRetryAfterRateLimiter(TimeSpan? retryAfter) : RateLimiter
    {
        public override TimeSpan? IdleDuration => null;

        public override RateLimiterStatistics? GetStatistics() => null;

        protected override RateLimitLease AttemptAcquireCore(int permitCount)
            => new RejectedRetryAfterLease(retryAfter);

        protected override ValueTask<RateLimitLease> AcquireAsyncCore(int permitCount, CancellationToken cancellationToken)
            => ValueTask.FromResult<RateLimitLease>(new RejectedRetryAfterLease(retryAfter));
    }

    private sealed class RejectedRetryAfterLease(TimeSpan? retryAfter) : RateLimitLease
    {
        public override bool IsAcquired => false;

        public override IEnumerable<string> MetadataNames => retryAfter is null ? [] : [MetadataName.RetryAfter.Name];

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            if (retryAfter is TimeSpan retry && string.Equals(metadataName, MetadataName.RetryAfter.Name, StringComparison.Ordinal))
            {
                metadata = retry;
                return true;
            }

            metadata = null;
            return false;
        }
    }

    private sealed class TrackingSynchronizationContext : SynchronizationContext
    {
        private int _postCount;

        public int PostCount => Volatile.Read(ref _postCount);

        public override void Post(SendOrPostCallback d, object? state)
        {
            ArgumentNullException.ThrowIfNull(d);
            Interlocked.Increment(ref _postCount);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                SynchronizationContext? previous = Current;
                SetSynchronizationContext(this);
                try
                {
                    d(state);
                }
                finally
                {
                    SetSynchronizationContext(previous);
                }
            });
        }
    }
}
