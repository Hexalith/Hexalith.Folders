using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

using Hexalith.Folders.Observability;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Providers.RateLimiting;
using Hexalith.Folders.Providers.Forgejo;
using Hexalith.Folders.Providers.GitHub;
using Hexalith.Folders.Tests.Providers.Forgejo;
using Hexalith.Folders.Tests.Providers.GitHub;
using Hexalith.Folders.Providers.Shared;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Providers.Shared;

[Collection(nameof(ProviderEgressQualificationCollection))]
public sealed class ProviderEgressRegistrationTests
{
    private const string ForgejoHost = "forgejo.example.test";
    private const string CredentialSentinel = "synthetic-provider-sentinel";
    private static readonly IPAddress VettedSyntheticAddress = IPAddress.Parse("8.8.8.8");
    private static readonly IPAddress OtherSyntheticAddress = IPAddress.Parse("1.1.1.1");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RegisteredDestinationPortListReplacesTheDefaultOnlyWhenConfigured(bool configure)
    {
        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            configure ? new Dictionary<string, string?> { ["Folders:Providers:Destination:AllowedPorts:0"] = "8443" } : null).Build());
        services.AddFoldersProviderReadiness();
        using ServiceProvider provider = services.BuildServiceProvider();
        ProviderDestinationPolicy policy = provider.GetRequiredService<ProviderDestinationPolicy>();

        policy.TryCanonicalize(new Uri("https://forgejo.example.test:8443/"), out _).ShouldBe(configure);
        policy.TryCanonicalize(new Uri("https://forgejo.example.test/"), out _).ShouldBe(!configure);
    }

    [Theory]
    [InlineData("9443", false, false)]
    [InlineData("synthetic-obsolete-port", false, false)]
    [InlineData("9443", true, false)]
    [InlineData("synthetic-obsolete-port", true, false)]
    [InlineData("9443", true, true)]
    public void RegisteredDestinationPortListUsesOnlyTheWinningSource(
        string lowerPriorityPort, bool chained, bool outerWins)
    {
        const string section = "Folders:Providers:Destination:";
        using ConfigurationManager inner = new();
        using ConfigurationManager intermediate = new();
        using ConfigurationManager configuration = new();
        configuration.AddInMemoryCollection(DestinationApprovalSettings());
        (chained ? inner : configuration).AddInMemoryCollection(new Dictionary<string, string?>
        {
            [section + "AllowedPorts:0"] = "443",
            [section + "AllowedPorts:1"] = lowerPriorityPort,
        })
            .AddInMemoryCollection(new Dictionary<string, string?> { [section + "AllowedPorts:0"] = "8443" });
        if (chained)
        {
            ((IConfigurationBuilder)intermediate).AddConfiguration(inner);
            ((IConfigurationBuilder)configuration).AddConfiguration(intermediate);
        }

        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [section + "DeploymentName"] = "current" });
        if (outerWins)
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { [section + "AllowedPorts:0"] = "10443" });
        }

        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddFoldersProviderReadiness();
        using ServiceProvider provider = services.BuildServiceProvider();

        FoldersProviderDestinationOptions options = provider.GetRequiredService<IOptions<FoldersProviderDestinationOptions>>().Value;
        options.AllowedPorts.ShouldBe([outerWins ? 10443 : 8443]);
        options.PrivateDestinations.ShouldHaveSingleItem();
        ProviderDestinationPolicy policy = provider.GetRequiredService<ProviderDestinationPolicy>();
        policy.TryCanonicalize(new Uri("https://forgejo.example.test:8443/"), out _).ShouldBe(!outerWins);
        policy.TryCanonicalize(new Uri("https://forgejo.example.test:10443/"), out _).ShouldBe(outerWins);
        policy.TryCanonicalize(new Uri("https://forgejo.example.test:9443/"), out _).ShouldBeFalse();
        policy.TryCanonicalize(new Uri("https://forgejo.example.test/"), out _).ShouldBeFalse();
    }

    [Fact]
    public void RegisteredDestinationPortsRejectAWinningChainedNullOverLowerEntries()
    {
        const string section = "Folders:Providers:Destination:AllowedPorts";
        using ConfigurationManager inner = new();
        inner.AddInMemoryCollection(new Dictionary<string, string?> { [section + ":0"] = "8443" });
        using MemoryStream nullOverlay = new(Encoding.UTF8.GetBytes("""{"Folders":{"Providers":{"Destination":{"AllowedPorts":null}}}}"""));
        inner.AddJsonStream(nullOverlay);
        using ConfigurationManager configuration = new();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [section + ":0"] = "443" });
        ((IConfigurationBuilder)configuration).AddConfiguration(inner);
        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddFoldersProviderReadiness();
        using ServiceProvider provider = services.BuildServiceProvider();

        OptionsValidationException failure = Should.Throw<OptionsValidationException>(
            () => provider.GetRequiredService<ProviderDestinationPolicy>());
        failure.Failures.ShouldBe(["Provider destination settings are malformed."]);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void RegisteredDestinationPortsRequireVisibleWinningProvider(
        bool hasBuriedPort, bool explicitOverride, bool opaqueTopLevel)
    {
        const string prefix = "Deployment";
        const string key = "Folders:Providers:Destination:AllowedPorts:0";
        using ConfigurationManager inner = new();
        if (hasBuriedPort)
        {
            inner.AddInMemoryCollection(new Dictionary<string, string?> { [prefix + ":" + key] = "9443" });
        }

        using MemoryStream clear = new(Encoding.UTF8.GetBytes("""{"Deployment":{"Folders":{"Providers":{"Destination":{"AllowedPorts":null}}}}}"""));
        inner.AddJsonStream(clear);
        using ConfigurationManager outer = new();
        outer.AddInMemoryCollection(new Dictionary<string, string?> { [key] = "443" });
        IConfigurationSection section = inner.GetSection(prefix);
        ((IConfigurationBuilder)outer).AddConfiguration(section);
        if (explicitOverride)
        {
            outer.AddInMemoryCollection(new Dictionary<string, string?> { [key] = "8443" });
        }

        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(opaqueTopLevel ? section : outer);
        services.AddFoldersProviderReadiness();
        using ServiceProvider provider = services.BuildServiceProvider();

        if (explicitOverride)
        {
            ProviderDestinationPolicy policy = provider.GetRequiredService<ProviderDestinationPolicy>();
            policy.TryCanonicalize(new Uri("https://forgejo.example.test:8443/"), out _).ShouldBeTrue();
            policy.TryCanonicalize(new Uri("https://forgejo.example.test:9443/"), out _).ShouldBeFalse();
            policy.TryCanonicalize(new Uri("https://forgejo.example.test/"), out _).ShouldBeFalse();
        }
        else
        {
            OptionsValidationException failure = Should.Throw<OptionsValidationException>(
                () => provider.GetRequiredService<ProviderDestinationPolicy>());
            failure.Failures.ShouldBe(["Provider destination settings are malformed."]);
        }
    }

    [Theory]
    [InlineData("empty-ports")]
    [InlineData("null-ports")]
    [InlineData("invalid-ports")]
    [InlineData("unparseable-ports")]
    [InlineData("empty-ports-overlay")]
    [InlineData("null-ports-overlay")]
    [InlineData("scalar-ports-overlay")]
    [InlineData("invalid-ports-overlay")]
    [InlineData("unparseable-ports-overlay")]
    [InlineData("invalid-approval")]
    [InlineData("scalar-destination")]
    [InlineData("scalar-private-destinations")]
    [InlineData("null-private-destinations")]
    [InlineData("null-private-destinations-overlay")]
    [InlineData("unknown-key")]
    public async Task RegisteredOptionsRejectMalformedSettingsAtStartupWithoutEchoingInput(string shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        const string privateValue = "synthetic-private-configuration";
        const string section = "Folders:Providers:Destination:";
        Dictionary<string, string?> settings = new();
        string json = "{}";
        switch (shape)
        {
            case "empty-ports":
            case "empty-ports-overlay":
                json = """{"Folders":{"Providers":{"Destination":{"AllowedPorts":[]}}}}""";
                break;
            case "null-ports":
            case "null-ports-overlay":
                json = """{"Folders":{"Providers":{"Destination":{"AllowedPorts":null}}}}""";
                break;
            case "scalar-ports-overlay":
                settings[section + "AllowedPorts"] = privateValue;
                break;
            case "invalid-ports":
            case "invalid-ports-overlay":
                settings[section + "AllowedPorts:0"] = "65536";
                break;
            case "unparseable-ports":
            case "unparseable-ports-overlay":
                settings[section + "AllowedPorts:0"] = privateValue;
                break;
            case "invalid-approval":
                settings[section + "PrivateDestinations:0:Host"] = privateValue;
                break;
            case "scalar-destination":
                settings[section.TrimEnd(':')] = privateValue;
                break;
            case "scalar-private-destinations":
                settings[section + "PrivateDestinations"] = privateValue;
                break;
            case "null-private-destinations":
            case "null-private-destinations-overlay":
                json = """{"Folders":{"Providers":{"Destination":{"PrivateDestinations":null}}}}""";
                break;
            case "unknown-key":
                settings[section + privateValue] = "unknown";
                break;
        }

        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        if (shape == "null-private-destinations-overlay")
        {
            builder.Configuration.AddInMemoryCollection(DestinationApprovalSettings());
        }

        if (shape.EndsWith("-ports-overlay", StringComparison.Ordinal))
        {
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [section + "AllowedPorts:0"] = "443",
                [section + "AllowedPorts:1"] = "8443",
            });
        }

        using MemoryStream configuration = new(Encoding.UTF8.GetBytes(json));
        builder.Configuration.AddInMemoryCollection(settings).AddJsonStream(configuration);
        builder.Services.AddFoldersProviderReadiness();
        using IHost host = builder.Build();
        OptionsValidationException failure = await Should.ThrowAsync<OptionsValidationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));
        failure.Failures.ShouldBe(["Provider destination settings are malformed."]);
        failure.ToString().ShouldNotContain(privateValue);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RegisteredSettingsAllowAnExplicitlyEmptyPrivateDestinationList(bool hasInheritedApproval)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        if (hasInheritedApproval)
        {
            builder.Configuration.AddInMemoryCollection(DestinationApprovalSettings());
        }

        using MemoryStream configuration = new(Encoding.UTF8.GetBytes("""{"Folders":{"Providers":{"Destination":{"PrivateDestinations":[]}}}}"""));
        builder.Configuration.AddJsonStream(configuration);
        builder.Services.AddFoldersProviderReadiness();
        using IHost host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
        host.Services.GetRequiredService<IOptions<FoldersProviderDestinationOptions>>().Value.PrivateDestinations.ShouldBeEmpty();
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task RegisteredSettingsAcceptValidApprovalsForAnotherDeploymentOnStartup()
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        using MemoryStream defaults = new(Encoding.UTF8.GetBytes("""{"Folders":{"Providers":{"Destination":{"PrivateDestinations":[]}}}}"""));
        builder.Configuration.AddJsonStream(defaults);
        builder.Configuration.AddInMemoryCollection(DestinationApprovalSettings());
        builder.Services.AddFoldersProviderReadiness();
        using IHost host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
        FoldersProviderDestinationOptions options = host.Services.GetRequiredService<IOptions<FoldersProviderDestinationOptions>>().Value;
        options.DeploymentName.ShouldBe("current");
        ProviderPrivateDestinationException approval = options.PrivateDestinations.ShouldHaveSingleItem();
        approval.DeploymentName.ShouldBe("inactive");
        approval.Host.ShouldBe(ForgejoHost);
        approval.Port.ShouldBe(443);
        approval.Addresses.ShouldBe(["10.0.0.2"]);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    private static Dictionary<string, string?> DestinationApprovalSettings()
    {
        const string section = "Folders:Providers:Destination:";
        const string approval = section + "PrivateDestinations:0:";
        return new()
        {
            [section + "DeploymentName"] = "current",
            [approval + "DeploymentName"] = "inactive",
            [approval + "Host"] = ForgejoHost,
            [approval + "Port"] = "443",
            [approval + "Addresses:0"] = "10.0.0.2",
            [approval + "EgressRuleReference"] = "fixture-egress",
            [approval + "SecurityReviewReference"] = "fixture-security",
            [approval + "ArchitectureReviewReference"] = "fixture-architecture",
            [approval + "SponsorApprovalReference"] = "fixture-sponsor",
        };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NamedForgejoClientIsIsolatedFromHostWideDefaultsInEitherRegistrationOrder(bool defaultsLast)
    {
        ServiceCollection services = new();
        List<string?> afterNext = [];
        int defaultBuilders = 0;
        int unrelatedRequests = 0;
        services.AddSingleton(new ProviderDestinationPolicy(new(), (_, _) => Task.FromResult(new[] { IPAddress.Loopback })));
        if (!defaultsLast)
        {
            RegisterAmbientBehavior();
        }

        services.AddFoldersProviderReadiness();
        // Repeated readiness registration must not duplicate the provider filter.
        services.AddFoldersProviderReadiness();
        if (defaultsLast)
        {
            RegisterAmbientBehavior();
        }

        services.AddHttpClient("synthetic-other")
            .ConfigurePrimaryHttpMessageHandler(() => new ProviderEgressTestHandler(request =>
            {
                unrelatedRequests++;
                request.Headers.GetValues("X-Ambient").ShouldBe(["attached"]);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }))
            .RemoveAllLoggers();
        services.Count(descriptor => descriptor.ImplementationType == typeof(ForgejoHttpMessageHandlerBuilderFilter)).ShouldBe(1);
        await using ServiceProvider provider = services.BuildServiceProvider();
        provider.GetRequiredService<IOptionsMonitor<HttpClientFactoryOptions>>()
            .Get(ForgejoHttpApiClientFactory.HttpClientName).HttpMessageHandlerBuilderActions.ShouldBeEmpty();
        IHttpClientFactory factory = provider.GetRequiredService<IHttpClientFactory>();
        using HttpClient client = factory.CreateClient(ForgejoHttpApiClientFactory.HttpClientName);
        client.Timeout.ShouldBe(TimeSpan.FromSeconds(30));
        client.DefaultRequestHeaders.Contains("X-Ambient").ShouldBeFalse();
        HttpRequestException denial = await Should.ThrowAsync<HttpRequestException>(() =>
            client.GetAsync(new Uri($"https://{ForgejoHost}/"), TestContext.Current.CancellationToken));
        ProviderDestinationProhibitedException.IsDenial(denial).ShouldBeTrue();
        defaultBuilders.ShouldBe(0);
        afterNext.ShouldBeEmpty();

        using HttpClient unrelated = factory.CreateClient("synthetic-other");
        unrelated.Timeout.ShouldBe(TimeSpan.FromSeconds(2));
        using HttpResponseMessage response = await unrelated.GetAsync(new Uri("https://other.example.test/"), TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        unrelatedRequests.ShouldBe(1);
        defaultBuilders.ShouldBe(1);
        afterNext.ShouldBe(["synthetic-other"]);

        void RegisterAmbientBehavior()
        {
            services.ConfigureHttpClientDefaults(defaults => defaults
                .ConfigureHttpClient(static ambient =>
                {
                    ambient.Timeout = TimeSpan.FromSeconds(2);
                    ambient.DefaultRequestHeaders.Add("X-Ambient", "attached");
                })
                .ConfigureAdditionalHttpMessageHandlers((_, _) => defaultBuilders++)
                .AddLogger(static _ => throw new InvalidOperationException("The provider request inherited a host-wide logger.")));
            services.AddSingleton<IHttpMessageHandlerBuilderFilter>(new ProviderEgressTestBuilderFilter(builder =>
            {
                afterNext.Add(builder.Name);
                if (builder.Name == ForgejoHttpApiClientFactory.HttpClientName)
                {
                    builder.AdditionalHandlers.Add(new ProviderEgressAmbientHandler());
                }
            }));
        }
    }

    [Fact]
    public async Task NamedForgejoPostConfigurationCanChangeTimeoutWithoutChangingTheGuardedRequest()
    {
        const string deniedHost = "denied.forgejo.example.test";
        const string headerName = "X-Host-Default";
        const string headerValue = "synthetic-host-default";
        TimeSpan hostTimeout = TimeSpan.FromSeconds(45);
        CancellationToken token = TestContext.Current.CancellationToken;
        using X509Certificate2 certificate = CreateCertificate(ForgejoHost);
        ConcurrentQueue<HttpClient> configuredClients = new();
        ConcurrentQueue<(string Path, HttpClient? Client, bool HasHostDefault, bool HasAdapterBearer, bool HasAdapterProduct)> observations = new();
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listen =>
            listen.UseHttps(certificate)));
        await using WebApplication origin = builder.Build();
        origin.Run(async context =>
        {
            string path = context.Request.Path.Value!;
            observations.Enqueue((path, configuredClients.LastOrDefault(), context.Request.Headers.ContainsKey(headerName),
                string.Equals(context.Request.Headers.Authorization.ToString(), "Bearer " + CredentialSentinel, StringComparison.Ordinal),
                string.Equals(context.Request.Headers.UserAgent.ToString(), ForgejoProviderConstants.ProductHeader, StringComparison.Ordinal)));
            context.Response.ContentType = "application/json";
            string json = path switch
            {
                "/api/v1/user" => """{"id":7,"login":"fixture-user"}""",
                "/api/v1/version" => """{"version":"16.0.3"}""",
                _ => throw new InvalidOperationException("Unexpected Forgejo readiness path."),
            };
            await context.Response.WriteAsync(json, token).ConfigureAwait(false);
        });
        await origin.StartAsync(token).ConfigureAwait(true);
        int originPort = new Uri(origin.Urls.Single()).Port;
        int guardedConnections = 0;
        int deniedResolutions = 0;
        ProviderDestinationPolicy policy = new(new(),
            (name, _) =>
            {
                if (name == deniedHost)
                {
                    Interlocked.Increment(ref deniedResolutions);
                    return Task.FromResult(new[] { IPAddress.Loopback });
                }

                name.ShouldBe(ForgejoHost);
                return Task.FromResult(new[] { VettedSyntheticAddress });
            },
            (endpoint, cancellationToken) =>
            {
                endpoint.Address.ShouldBe(VettedSyntheticAddress);
                endpoint.Port.ShouldBe(443);
                Interlocked.Increment(ref guardedConnections);
                return ConnectLoopbackAsync(originPort, cancellationToken);
            },
            new SslClientAuthenticationOptions
            {
                CertificateChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust,
                    CustomTrustStore = { certificate },
                    RevocationMode = X509RevocationMode.NoCheck,
                },
            });
        ServiceCollection services = new();
        services.AddSingleton(policy);
        services.AddFoldersProviderReadiness();
        int hostHandlerActions = 0;
        services.PostConfigure<HttpClientFactoryOptions>(ForgejoHttpApiClientFactory.HttpClientName, options =>
        {
            options.HttpClientActions.Add(client =>
            {
                client.Timeout = hostTimeout;
                client.DefaultRequestHeaders.Add(headerName, headerValue);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("SyntheticHost/1.0");
                configuredClients.Enqueue(client);
            });
            options.HttpMessageHandlerBuilderActions.Add(http =>
            {
                hostHandlerActions++;
                http.PrimaryHandler = new ProviderEgressTestHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
            });
        });
        await using ServiceProvider registrations = services.BuildServiceProvider();
        IHttpClientFactory factory = registrations.GetRequiredService<IHttpClientFactory>();
        using HttpClient rawClient = factory.CreateClient(ForgejoHttpApiClientFactory.HttpClientName);
        rawClient.Timeout.ShouldBe(hostTimeout);
        rawClient.DefaultRequestHeaders.GetValues(headerName).ShouldBe([headerValue]);

        string? failure = await ForgejoRegisteredDestinationFixture.ExecuteAsync(
            registrations, CredentialSentinel, ForgejoHost, mutation: false, token).ConfigureAwait(true);

        failure.ShouldBeNull();
        configuredClients.Count.ShouldBe(2);
        configuredClients.First().ShouldBeSameAs(rawClient);
        HttpClient adapterClient = configuredClients.Last();
        adapterClient.ShouldNotBeSameAs(rawClient);
        adapterClient.Timeout.ShouldBe(hostTimeout);
        observations.Select(item => item.Path).ShouldBe(["/api/v1/user", "/api/v1/version"]);
        observations.ShouldAllBe(item => ReferenceEquals(item.Client, adapterClient)
            && !item.HasHostDefault && item.HasAdapterBearer && item.HasAdapterProduct);
        int admittedConnections = guardedConnections;
        admittedConnections.ShouldBeGreaterThan(0);

        string? denied = await ForgejoRegisteredDestinationFixture.ExecuteAsync(
            registrations, CredentialSentinel, deniedHost, mutation: false, token).ConfigureAwait(true);

        denied.ShouldBe(nameof(ForgejoApiFailureCondition.EndpointDestinationProhibited));
        configuredClients.Count.ShouldBe(3);
        configuredClients.Last().Timeout.ShouldBe(hostTimeout);
        deniedResolutions.ShouldBeGreaterThan(0);
        guardedConnections.ShouldBe(admittedConnections);
        observations.Count.ShouldBe(2);
        hostHandlerActions.ShouldBe(0);
    }

    [Theory]
    [InlineData("/api/v1/user", false)]
    [InlineData("/api/v1/version", false)]
    [InlineData("/api/v1/version", true)]
    public async Task NamedForgejoPostConfiguredTimeoutGovernsStalledResponseBodyStream(string stalledPath, bool mutation)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        int stalledBodyStarted = 0;
        int repoCreatePosts = 0;
        using X509Certificate2 certificate = CreateCertificate(ForgejoHost);
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listen =>
            listen.UseHttps(certificate)));
        await using WebApplication origin = builder.Build();
        origin.Run(async context =>
        {
            string path = context.Request.Path.Value!;
            context.Response.ContentType = "application/json";
            if (HttpMethods.IsPost(context.Request.Method))
            {
                Interlocked.Increment(ref repoCreatePosts);
            }

            if (path == stalledPath)
            {
                string partial = stalledPath == "/api/v1/user" ? "{\"id\":7," : "{\"version\":";
                await context.Response.WriteAsync(partial, context.RequestAborted).ConfigureAwait(false);
                await context.Response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
                Interlocked.Increment(ref stalledBodyStarted);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }

                return;
            }

            if (path == "/api/v1/user")
            {
                await context.Response.WriteAsync("""{"id":7,"login":"fixture-user"}""", context.RequestAborted).ConfigureAwait(false);
                return;
            }

            if (path == "/api/v1/version")
            {
                await context.Response.WriteAsync("""{"version":"16.0.3"}""", context.RequestAborted).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status404NotFound;
        });
        await origin.StartAsync(token).ConfigureAwait(true);
        int originPort = new Uri(origin.Urls.Single()).Port;
        ProviderDestinationPolicy policy = new(new(),
            (name, _) =>
            {
                name.ShouldBe(ForgejoHost);
                return Task.FromResult(new[] { VettedSyntheticAddress });
            },
            (endpoint, cancellationToken) =>
            {
                endpoint.Address.ShouldBe(VettedSyntheticAddress);
                endpoint.Port.ShouldBe(443);
                return ConnectLoopbackAsync(originPort, cancellationToken);
            },
            new SslClientAuthenticationOptions
            {
                CertificateChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust,
                    CustomTrustStore = { certificate },
                    RevocationMode = X509RevocationMode.NoCheck,
                },
            });
        ServiceCollection services = new();
        services.AddSingleton(policy);
        services.AddFoldersProviderReadiness();
        services.PostConfigure<HttpClientFactoryOptions>(ForgejoHttpApiClientFactory.HttpClientName, options =>
            options.HttpClientActions.Add(static client => client.Timeout = TimeSpan.FromMilliseconds(500)));
        await using ServiceProvider registrations = services.BuildServiceProvider();

        Stopwatch elapsed = Stopwatch.StartNew();
        string? failure = await ForgejoRegisteredDestinationFixture.ExecuteAsync(
            registrations, CredentialSentinel, ForgejoHost, mutation: mutation, token).ConfigureAwait(true);
        elapsed.Stop();

        Volatile.Read(ref stalledBodyStarted).ShouldBe(1);
        Volatile.Read(ref repoCreatePosts).ShouldBe(0);
        failure.ShouldBe(nameof(ForgejoApiFailureCondition.ServerUnavailable));
        elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));
        token.IsCancellationRequested.ShouldBeFalse();
    }

    [Fact]
    public void ForgejoBuilderDisposesAndRemovesPreconfiguredHandlers()
    {
        ServiceCollection services = new();
        services.AddFoldersProviderReadiness();
        using ServiceProvider provider = services.BuildServiceProvider();
        HttpMessageHandlerBuilder builder = provider.GetRequiredService<HttpMessageHandlerBuilder>();
        builder.Name = ForgejoHttpApiClientFactory.HttpClientName;
        using ProviderEgressAmbientHandler oldPrimary = new();
        using ProviderEgressAmbientHandler ambient = new();
        builder.PrimaryHandler = oldPrimary;
        builder.AdditionalHandlers.Add(ambient);

        new ForgejoHttpMessageHandlerBuilderFilter().Configure(static _ =>
            throw new InvalidOperationException("Forgejo must not run the ambient builder."))(builder);

        using HttpMessageHandler pinned = builder.PrimaryHandler;
        pinned.ShouldBeOfType<ProviderDestinationHttpHandler>();
        builder.AdditionalHandlers.ShouldBeEmpty();
        oldPrimary.IsDisposed.ShouldBeTrue();
        ambient.IsDisposed.ShouldBeTrue();
    }

    [Fact]
    public async Task RegisteredGitHubCommitDoesNotFollowRefUpdateRedirectAndKeepsRecordedCommit()
    {
        const string refPath = "/repos/fixture/repository/git/refs/heads/main";
        const string commitsPath = "/repos/fixture/repository/git/commits";
        const string headSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        const string commitSha = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        const string treeSha = "cccccccccccccccccccccccccccccccccccccccc";
        const string message = "Synthetic commit";
        const string commitPath = commitsPath + "/" + commitSha;
        const string redirectPath = "/fixture-redirect-observer";
        CancellationToken token = TestContext.Current.CancellationToken;
        string host = GitHubRegisteredDestinationFixture.ApiHost;
        ConcurrentQueue<(string Method, string Path)> requests = new();
        ConcurrentQueue<string> recordedCommits = new();
        int redirectsEmitted = 0;
        using X509Certificate2 certificate = CreateCertificate(host);
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listen =>
            listen.UseHttps(certificate)));
        await using WebApplication origin = builder.Build();
        origin.Run(async context =>
        {
            string path = Uri.UnescapeDataString(context.Request.Path.Value!);
            requests.Enqueue((context.Request.Method, path));
            context.Request.Host.Host.ShouldBe(host);
            switch (context.Request.Method, path)
            {
                case ("GET", refPath):
                    await context.Response.WriteAsJsonAsync(new
                    {
                        @ref = "refs/heads/main",
                        @object = new { type = "commit", sha = headSha },
                    }, context.RequestAborted).ConfigureAwait(false);
                    break;
                case ("POST", commitsPath):
                    using (JsonDocument body = await JsonDocument.ParseAsync(
                        context.Request.Body, cancellationToken: context.RequestAborted).ConfigureAwait(false))
                    {
                        body.RootElement.GetProperty("tree").GetString().ShouldBe(treeSha);
                        body.RootElement.GetProperty("parents").EnumerateArray().ShouldHaveSingleItem().GetString().ShouldBe(headSha);
                        body.RootElement.GetProperty("message").GetString().ShouldBe(message);
                    }

                    context.Response.StatusCode = StatusCodes.Status201Created;
                    await context.Response.WriteAsJsonAsync(new { sha = commitSha }, context.RequestAborted).ConfigureAwait(false);
                    break;
                case ("GET", commitPath):
                    await context.Response.WriteAsJsonAsync(new
                    {
                        sha = commitSha,
                        message,
                        tree = new { sha = treeSha },
                        parents = new[] { new { sha = headSha } },
                    }, context.RequestAborted).ConfigureAwait(false);
                    break;
                case ("PATCH", refPath):
                    recordedCommits.ToArray().ShouldBe([commitSha]);
                    using (JsonDocument body = await JsonDocument.ParseAsync(
                        context.Request.Body, cancellationToken: context.RequestAborted).ConfigureAwait(false))
                    {
                        body.RootElement.GetProperty("sha").GetString().ShouldBe(commitSha);
                        body.RootElement.GetProperty("force").GetBoolean().ShouldBeFalse();
                    }

                    context.Response.StatusCode = StatusCodes.Status307TemporaryRedirect;
                    context.Response.Headers.Location = redirectPath;
                    context.Response.OnStarting(() =>
                    {
                        if (context.Response.StatusCode == StatusCodes.Status307TemporaryRedirect
                            && context.Response.Headers.Location == redirectPath)
                        {
                            Interlocked.Increment(ref redirectsEmitted);
                        }

                        return Task.CompletedTask;
                    });
                    break;
                default:
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    break;
            }
        });
        await origin.StartAsync(token).ConfigureAwait(true);
        int originPort = new Uri(origin.Urls.Single()).Port;
        ProviderDestinationPolicy policy = new(new(),
            (name, _) =>
            {
                name.ShouldBe(host);
                return Task.FromResult(new[] { VettedSyntheticAddress });
            },
            (endpoint, cancellationToken) =>
            {
                endpoint.Address.ShouldBe(VettedSyntheticAddress);
                endpoint.Port.ShouldBe(443);
                // The policy sees a synthetic address. All socket I/O is to this test's loopback origin.
                return ConnectLoopbackAsync(originPort, cancellationToken);
            },
            new SslClientAuthenticationOptions
            {
                CertificateChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust,
                    CustomTrustStore = { certificate },
                    RevocationMode = X509RevocationMode.NoCheck,
                },
            });
        ServiceCollection services = new();
        services.AddSingleton(policy);
        services.AddFoldersProviderReadiness();
        AddDefaultHttpBehavior(services);
        await using ServiceProvider registrations = services.BuildServiceProvider();
        GitHubCredentialLease lease = GitHubCredentialLease.CreateForTesting(CredentialSentinel);
        await using var leaseScope = lease.ConfigureAwait(true);
        IGitHubApiClient client = await GitHubRegisteredDestinationFixture.CreateClientAsync(registrations, lease, token).ConfigureAwait(true);
        GitHubCommitResult result = await client.CommitAsync(new GitHubCommitRequest(
            new ProviderGitOperationResolvedTarget("fixture", "repository", "heads/main", headSha),
            treeSha,
            message,
            static _ => ValueTask.FromResult(true),
            sha =>
            {
                recordedCommits.Enqueue(sha);
                return ValueTask.FromResult(true);
            }), token).ConfigureAwait(true);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(GitHubApiFailureCondition.UnexpectedTransportFailure);
        result.CommitSha.ShouldBeNull();
        result.CreatedCommitSha.ShouldBe(commitSha);
        recordedCommits.ToArray().ShouldBe([commitSha]);
        Volatile.Read(ref redirectsEmitted).ShouldBe(1);
        requests.ToArray().ShouldBe([("GET", refPath), ("POST", commitsPath), ("GET", commitPath), ("PATCH", refPath)]);
    }

    [Theory]
    [InlineData("github", false, false, false, false, false)]
    [InlineData("forgejo", false, false, false, false, false)]
    [InlineData("github", true, false, false, false, false)]
    [InlineData("forgejo", true, false, false, false, false)]
    [InlineData("github", false, true, false, false, false)]
    [InlineData("forgejo", false, true, false, false, false)]
    [InlineData("github", false, true, true, false, false)]
    [InlineData("forgejo", false, true, true, false, false)]
    [InlineData("github", true, false, true, false, false, 301)]
    [InlineData("github", true, false, true, false, false, 302)]
    [InlineData("github", true, false, true, false, false, 307)]
    [InlineData("github", true, false, true, false, false, 308)]
    [InlineData("github", false, false, true, false, false, 301)]
    [InlineData("github", false, false, true, false, false, 302)]
    [InlineData("github", false, false, true, false, false, 307)]
    [InlineData("github", false, false, true, false, false, 308)]
    [InlineData("forgejo", true, false, true, false, false)]
    [InlineData("forgejo", false, false, false, true, false)]
    [InlineData("forgejo", false, false, false, false, true)]
    [InlineData("github-raw", false, false, false, false, false)]
    [InlineData("github-raw", true, false, false, false, false)]
    public async Task RegisteredClientPaysAttentionToTheDirectTlsOriginOnly(
        string provider, bool crossAuthority, bool changeDns, bool mutation, bool wrongCertificate, bool redirectLoop,
        int redirectStatus = StatusCodes.Status307TemporaryRedirect)
    {
        ArgumentNullException.ThrowIfNull(provider);
        CancellationToken token = TestContext.Current.CancellationToken;
        string host = provider.StartsWith("github", StringComparison.Ordinal) ? "api.github.com" : ForgejoHost;
        int exportedHttpDoubleMeasurements = 0;
        int exportedHttpLongMeasurements = 0;
        using MeterListener metrics = new()
        {
            InstrumentPublished = static (instrument, listener) =>
            {
                if (instrument.Meter.Name == "System.Net.Http")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        metrics.SetMeasurementEventCallback<double>((_, _, tags, _) => ObserveMetrics(tags, ref exportedHttpDoubleMeasurements));
        metrics.SetMeasurementEventCallback<long>((_, _, tags, _) => ObserveMetrics(tags, ref exportedHttpLongMeasurements));
        metrics.Start();
        using X509Certificate2 certificate = CreateCertificate(wrongCertificate ? "other.example.test" : host);
        ConcurrentQueue<(string Host, string Path, string Authorization, string Cookies, string ProxyAuthorization, string TraceParent)> observations = new();
        int names = 0;
        int connections = 0;
        using TcpListener proxy = new(IPAddress.Loopback, 0);
        using TcpListener redirectObserver = new(IPAddress.Loopback, 0);
        proxy.Start();
        redirectObserver.Start();

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listen =>
            listen.UseHttps(certificate)));
        await using WebApplication origin = builder.Build();
        origin.Run(async context =>
        {
            // Sample observable counters while the HTTP client is still waiting for this response.
            metrics.RecordObservableInstruments();
            string path = context.Request.Path.Value!;
            if (path == "/telemetry-control")
            {
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }

            observations.Enqueue((context.Request.Host.Host, path,
                context.Request.Headers.Authorization.ToString(), context.Request.Headers.Cookie.ToString(),
                context.Request.Headers.ProxyAuthorization.ToString(), context.Request.Headers["traceparent"].ToString()));
            if (HttpMethods.IsPost(context.Request.Method))
            {
                context.Response.StatusCode = redirectStatus;
                context.Response.Headers.Location = crossAuthority ? "https://observer.example.test/capture" : "/api/v1/replayed";
                if (provider == "github")
                {
                    context.Response.ContentType = "application/json";
                    await context.Response.WriteAsync("""{"id":7,"name":"repository","private":true}""", token).ConfigureAwait(false);
                }

                return;
            }

            if (path == "/api/v1/user" || path == "/repos/fixture/repository"
                || path.StartsWith("/repos/fixture/repository/git/refs/", StringComparison.Ordinal))
            {
                context.Response.Headers.SetCookie = "fixture_cookie=never-send";
                context.Response.Redirect(crossAuthority ? "https://observer.example.test/capture" : redirectLoop ? path : "/confirmed");
                return;
            }

            context.Response.ContentType = "application/json";
            string json = path switch
            {
                "/confirmed" when provider == "forgejo" => """{"id":7,"login":"fixture-user"}""",
                "/confirmed" when provider == "github-raw" => """{"ref":"refs/heads/main","object":{"type":"commit","sha":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}}""",
                "/confirmed" => """{"id":7,"name":"repository","private":true,"archived":false,"disabled":false,"default_branch":"main","permissions":{"pull":true}}""",
                "/api/v1/version" => """{"version":"16.0.3"}""",
                "/repos/fixture/repository/branches/main" => """{"name":"main","protected":false}""",
                _ => throw new InvalidOperationException(),
            };
            await context.Response.WriteAsync(json, token).ConfigureAwait(false);
        });
        await origin.StartAsync(token).ConfigureAwait(true);
        int originPort = new Uri(origin.Urls.Single()).Port;
        ProviderDestinationPolicy policy = new(new(),
            (name, _) =>
            {
                Interlocked.Increment(ref names);
                return Task.FromResult(new[]
                {
                    name != host ? OtherSyntheticAddress
                        : changeDns && (mutation && provider == "github" || Volatile.Read(ref names) > 1) ? IPAddress.Loopback : VettedSyntheticAddress,
                });
            },
            (endpoint, cancellationToken) =>
            {
                Interlocked.Increment(ref connections);
                endpoint.Port.ShouldBe(443);
                int localPort = endpoint.Address.Equals(VettedSyntheticAddress)
                    ? originPort
                    : ((IPEndPoint)redirectObserver.LocalEndpoint).Port;
                return ConnectLoopbackAsync(localPort, cancellationToken);
            },
            new SslClientAuthenticationOptions
            {
                CertificateChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust,
                    CustomTrustStore = { certificate },
                    RevocationMode = X509RevocationMode.NoCheck,
                },
            });
        ServiceCollection services = new();
        services.AddSingleton(policy);
        bool testRecovery = mutation && crossAuthority && redirectStatus == 307;
        TimeSpan refill = TimeSpan.FromSeconds(2);
        if (testRecovery)
        {
            services.AddSingleton<IProviderRateLimiter>(sp => new TokenBucketProviderRateLimiter(
                sp.GetRequiredService<IOptions<ProviderRateLimitingOptions>>(), TimeProvider.System,
                sp.GetRequiredService<IFolderTelemetryEmitter>(), refill));
        }

        services.AddFoldersProviderReadiness();
        AddDefaultHttpBehavior(services);
        await using ServiceProvider registrations = services.BuildServiceProvider();
        using Activity activity = new Activity("synthetic-provider-trace").Start();
        int exportedHttpActivities = 0;
        using ActivityListener activities = new()
        {
            ShouldListenTo = static source => source.Name == "System.Net.Http",
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = observed =>
            {
                if (observed.TraceId == activity.TraceId)
                {
                    Interlocked.Increment(ref exportedHttpActivities);
                }
            },
        };
        ActivitySource.AddActivityListener(activities);
        IWebProxy previousProxy = HttpClient.DefaultProxy;
        HttpClient.DefaultProxy = new WebProxy(new Uri($"http://127.0.0.1:{((IPEndPoint)proxy.LocalEndpoint).Port}"));
        try
        {
            if (testRecovery)
            {
                var limiter = registrations.GetRequiredService<IProviderRateLimiter>();
                limiter.TryReserve("tenant-a", provider, limiter.BurstLimit).ShouldBeTrue();
                string? rejected = provider == "github"
                    ? await GitHubRegisteredDestinationFixture.ExecuteAsync(registrations, CredentialSentinel, host, mutation, token, raw: false).ConfigureAwait(true)
                    : await ForgejoRegisteredDestinationFixture.ExecuteAsync(registrations, CredentialSentinel, host, mutation, token).ConfigureAwait(true);
                rejected.ShouldBe(provider == "github" ? "SecondaryRateLimit" : "RateLimit");
                connections.ShouldBe(0);
                observations.ShouldBeEmpty();
                await Task.Delay(refill + TimeSpan.FromMilliseconds(100), token);
            }

            string? failure = provider.StartsWith("github", StringComparison.Ordinal)
                ? await GitHubRegisteredDestinationFixture.ExecuteAsync(registrations, CredentialSentinel, host, mutation, token, raw: provider == "github-raw").ConfigureAwait(true)
                : await ForgejoRegisteredDestinationFixture.ExecuteAsync(registrations, CredentialSentinel, host, mutation, token).ConfigureAwait(true);

            if (wrongCertificate)
            {
                failure.ShouldNotBeNull();
                failure.ShouldNotBe("EndpointDestinationProhibited");
                connections.ShouldBe(1);
                observations.ShouldBeEmpty();
            }
            else if (redirectLoop)
            {
                failure.ShouldBe("EndpointDestinationProhibited");
                connections.ShouldBe(4);
                observations.Count.ShouldBe(4);
                names.ShouldBe(4);
            }
            else if (mutation && changeDns)
            {
                failure.ShouldBe("EndpointDestinationProhibited");
                int permitted = provider == "github" ? 0 : 1;
                connections.ShouldBe(permitted);
                observations.Count.ShouldBe(permitted);
                names.ShouldBe(permitted + 1);
            }
            else if (mutation)
            {
                failure.ShouldNotBeNull();
                if (provider == "github")
                {
                    failure.ShouldBe("UnexpectedTransportFailure");
                }

                int original = provider == "github" ? 1 : 2;
                connections.ShouldBe(original);
                observations.Count.ShouldBe(original);
                names.ShouldBe(original);
            }
            else if (crossAuthority || changeDns)
            {
                failure.ShouldBe("EndpointDestinationProhibited");
                connections.ShouldBe(1);
                observations.Count.ShouldBe(1);
                names.ShouldBe(changeDns ? 2 : 1);
            }
            else
            {
                failure.ShouldBeNull();
                int expected = provider == "github-raw" ? 2 : 3;
                connections.ShouldBe(expected);
                observations.Select(item => item.Path).ShouldContain("/confirmed");
                names.ShouldBe(expected);
            }

            observations.ShouldAllBe(item => item.Host == host
                && item.Authorization.EndsWith(" " + CredentialSentinel, StringComparison.Ordinal)
                && item.Cookies.Length == 0 && item.ProxyAuthorization.Length == 0 && item.TraceParent.Length == 0);
            exportedHttpActivities.ShouldBe(0);
            exportedHttpDoubleMeasurements.ShouldBe(0);
            exportedHttpLongMeasurements.ShouldBe(0);
            proxy.Pending().ShouldBeFalse();
            redirectObserver.Pending().ShouldBeFalse();

            if (provider == "forgejo" && !crossAuthority && !changeDns && !mutation && !wrongCertificate && !redirectLoop)
            {
                // A credential-free control against the same TLS fixture proves the listeners are active.
                using HttpClient control = new(new SocketsHttpHandler
                {
                    UseProxy = false,
                    ConnectCallback = (context, cancellationToken) =>
                    {
                        context.DnsEndPoint.Host.ShouldBe(host);
                        return ConnectLoopbackAsync(originPort, cancellationToken);
                    },
                    SslOptions = new SslClientAuthenticationOptions
                    {
                        RemoteCertificateValidationCallback = (_, peer, _, _) => certificate.Equals(peer),
                    },
                });
                using HttpResponseMessage response = await control.GetAsync(new Uri($"https://{host}/telemetry-control"), token);
                response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
                exportedHttpActivities.ShouldBeGreaterThan(0);
                exportedHttpDoubleMeasurements.ShouldBeGreaterThan(0);
                exportedHttpLongMeasurements.ShouldBeGreaterThan(0);
            }
        }
        finally
        {
            HttpClient.DefaultProxy = previousProxy;
        }

        void ObserveMetrics(ReadOnlySpan<KeyValuePair<string, object?>> tags, ref int observed)
        {
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                if (tag.Key == "server.address" && string.Equals(tag.Value as string, host, StringComparison.Ordinal))
                {
                    Interlocked.Increment(ref observed);
                }
            }
        }
    }

    private static async ValueTask<Stream> ConnectLoopbackAsync(int port, CancellationToken cancellationToken)
    {
        Socket socket = new(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port), cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static void AddDefaultHttpBehavior(IServiceCollection services)
        => services.ConfigureHttpClientDefaults(static defaults => defaults
            .ConfigureHttpClient(static client =>
            {
                client.DefaultRequestHeaders.Add("Cookie", "ambient_cookie=never-send");
                client.DefaultRequestHeaders.TryAddWithoutValidation("Proxy-Authorization", "Bearer synthetic-proxy");
            })
            .AddHttpMessageHandler(static () => new ProviderEgressAmbientHandler())
            .AddLogger(static _ => throw new InvalidOperationException("The provider request inherited a host-wide logger.")));

    private static X509Certificate2 CreateCertificate(string host)
    {
        using RSA rsa = RSA.Create(2048);
        CertificateRequest request = new($"CN={host}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        SubjectAlternativeNameBuilder names = new();
        names.AddDnsName(host);
        request.CertificateExtensions.Add(names.Build());
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return request.CreateSelfSigned(now.AddMinutes(-5), now.AddHours(1));
    }
}
