using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;

using Hexalith.Folders.AdapterCore;
using Hexalith.Folders.Client;
using Hexalith.Folders.UI.Configuration;
using Hexalith.Folders.UI.Infrastructure;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

using NSubstitute;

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
        Should.Throw<InvalidOperationException>(() => CompositionRootFactory.Build(httpAuthority, environmentName));

        Dictionary<string, string?> disabledMetadata = new()
        {
            [$"{FoldersAuthenticationOptions.SectionName}:Authority"] = "https://keycloak.invalid/realms/hexalith",
            [$"{FoldersAuthenticationOptions.SectionName}:ClientId"] = "hexalith-folders",
            [$"{FoldersAuthenticationOptions.SectionName}:RequireHttpsMetadata"] = "false",
        };
        Should.Throw<InvalidOperationException>(() => CompositionRootFactory.Build(disabledMetadata, environmentName));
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

            handlerTypes.ShouldContain(typeof(BearerTokenDelegatingHandler));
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
        using BearerTokenDelegatingHandler handler = new(accessor) { InnerHandler = inner };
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
    public async Task InteractiveReadsShareTheVerifiedUserWindowAcrossBackendRequests()
    {
        var settings = CompositionRootFactory.WithAuthority("https://keycloak.invalid/realms/hexalith");
        settings["Folders:Ingress:PermitLimit"] = "1";
        (IServiceCollection services, _, _) = CompositionRootFactory.Build(settings, Environments.Production);
        using ServiceProvider provider = services.BuildServiceProvider();
        CapturingInnerHandler transport = new();
        var handler = provider.GetRequiredService<BearerTokenDelegatingHandler>();
        handler.InnerHandler = transport;
        using HttpClient client = new(handler);
        var authentication = Substitute.For<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>();
        using var circuit = new BackendCircuitIdentity(authentication);
        foreach (var (actor, expected) in new[] { ("user-a", 200), ("user-a", 429), ("user-b", 200) })
        {
            ClaimsPrincipal user = new(new ClaimsIdentity(
                [new Claim("tenant_id", "tenant-a"), new Claim(ClaimTypes.NameIdentifier, actor)], "verified"));
            authentication.GetAuthenticationStateAsync().Returns(
                new Microsoft.AspNetCore.Components.Authorization.AuthenticationState(user));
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

    private sealed class CapturingInnerHandler : HttpMessageHandler
    {
        public List<string?> SentRequests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            SentRequests.Add(request.Headers.Authorization?.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
