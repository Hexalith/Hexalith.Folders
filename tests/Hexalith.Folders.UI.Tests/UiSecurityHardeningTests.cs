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

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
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

    [Fact]
    public async Task InteractiveClientRead429_PreservesProviderRateLimitedThroughConsoleErrorPresenter()
    {
        IDictionary<string, string?> settings = CompositionRootFactory.WithAuthority("https://keycloak.invalid/realms/hexalith");
        settings["Folders:Ingress:PermitLimit"] = "1";
        (IServiceCollection services, _, _) = CompositionRootFactory.Build(settings, Environments.Production);
        using ServiceProvider provider = services.BuildServiceProvider();

        using CapturingInnerHandler transport = new();
        BearerTokenDelegatingHandler handler = provider.GetRequiredService<BearerTokenDelegatingHandler>();
        handler.InnerHandler = transport;
        using HttpClient httpClient = new(handler, disposeHandler: false)
        {
            BaseAddress = new Uri("https://folders.invalid/"),
        };
        IClient sdkClient = new Hexalith.Folders.Client.Generated.Client(httpClient);

        AuthenticationStateProvider authentication = Substitute.For<AuthenticationStateProvider>();
        ClaimsPrincipal user = new(new ClaimsIdentity(
            [new Claim("tenant_id", "tenant-a"), new Claim(ClaimTypes.NameIdentifier, "user-429")], "verified"));
        authentication.GetAuthenticationStateAsync().Returns(new AuthenticationState(user));
        using BackendCircuitIdentity circuit = new(authentication);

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
        IHttpContextAccessor accessor = Substitute.For<IHttpContextAccessor>();
        IOptions<FoldersServerIngressOptions> options = Options.Create(new FoldersServerIngressOptions
        {
            WindowSeconds = windowSeconds,
        });
        using CapturingInnerHandler transport = new();
        using BearerTokenDelegatingHandler handler = new(accessor, limiter, options) { InnerHandler = transport };
        using HttpClient httpClient = new(handler, disposeHandler: false);

        AuthenticationStateProvider authentication = Substitute.For<AuthenticationStateProvider>();
        ClaimsPrincipal user = new(new ClaimsIdentity(
            [new Claim("tenant_id", "tenant-a"), new Claim(ClaimTypes.NameIdentifier, "user-retry")], "verified"));
        authentication.GetAuthenticationStateAsync().Returns(new AuthenticationState(user));
        using BackendCircuitIdentity circuit = new(authentication);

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
    public async Task BackendCircuitIdentity_PreservesCapturedSynchronizationContextAcrossAsyncAuthenticationState()
    {
        TaskCompletionSource<AuthenticationState> pendingAuthentication = new(TaskCreationOptions.RunContinuationsAsynchronously);
        AuthenticationStateProvider authentication = Substitute.For<AuthenticationStateProvider>();
        authentication.GetAuthenticationStateAsync().Returns(pendingAuthentication.Task);

        using BackendCircuitIdentity circuit = new(authentication);
        TrackingSynchronizationContext rendererContext = new();
        SynchronizationContext? observedBeforeYield = null;
        SynchronizationContext? observedAfterYield = null;
        ClaimsPrincipal? observedPrincipal = null;

        Func<CircuitInboundActivityContext, Task> handler = circuit.CreateInboundActivityHandler(async _ =>
        {
            observedBeforeYield = SynchronizationContext.Current;
            observedPrincipal = BackendCircuitIdentity.Current.Value;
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

        ClaimsPrincipal expectedUser = new(new ClaimsIdentity(
            [new Claim("tenant_id", "tenant-a"), new Claim(ClaimTypes.NameIdentifier, "user-sync")], "verified"));
        pendingAuthentication.SetResult(new AuthenticationState(expectedUser));

        await activityTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);

        observedBeforeYield.ShouldBeSameAs(rendererContext);
        observedAfterYield.ShouldBeSameAs(rendererContext);
        observedPrincipal.ShouldBeSameAs(expectedUser);
        rendererContext.PostCount.ShouldBeGreaterThanOrEqualTo(1);
        BackendCircuitIdentity.Current.Value.ShouldBeNull();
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
