using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using Hexalith.Folders.Tests.Providers.Forgejo;
using Hexalith.Folders.Tests.Providers.GitHub;
using Hexalith.Folders.Providers.Shared;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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

    [Fact]
    public void RegisteredDestinationConfigurationReplacesTheDefaultPort()
    {
        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Folders:Providers:Destination:AllowedPorts:0"] = "8443" }).Build());
        services.AddFoldersProviderReadiness();
        using ServiceProvider provider = services.BuildServiceProvider();
        ProviderDestinationPolicy policy = provider.GetRequiredService<ProviderDestinationPolicy>();

        policy.TryCanonicalize(new Uri("https://forgejo.example.test:8443/"), out _).ShouldBeTrue();
        policy.TryCanonicalize(new Uri("https://forgejo.example.test/"), out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("empty-ports")]
    [InlineData("invalid-ports")]
    [InlineData("unparseable-ports")]
    [InlineData("invalid-approval")]
    public async Task RegisteredOptionsRejectMalformedSettingsAtStartupWithoutEchoingInput(string shape)
    {
        const string privateValue = "synthetic-private-configuration";
        const string section = "Folders:Providers:Destination:";
        Dictionary<string, string?> settings = new();
        switch (shape)
        {
            case "empty-ports":
                settings[section + "AllowedPorts"] = string.Empty;
                break;
            case "invalid-ports":
                settings[section + "AllowedPorts:0"] = "65536";
                break;
            case "unparseable-ports":
                settings[section + "AllowedPorts:0"] = privateValue;
                break;
            case "invalid-approval":
                settings[section + "PrivateDestinations:0:Host"] = privateValue;
                break;
        }

        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddFoldersProviderReadiness();
        using IHost host = builder.Build();
        OptionsValidationException failure = await Should.ThrowAsync<OptionsValidationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));
        failure.Failures.ShouldBe(["Provider destination settings are malformed."]);
        failure.ToString().ShouldNotContain(privateValue);
    }

    [Fact]
    public async Task RegisteredSettingsAcceptValidApprovalsForAnotherDeploymentOnStartup()
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Services.AddFoldersProviderReadiness();
        builder.Services.Configure<FoldersProviderDestinationOptions>(static options =>
        {
            options.DeploymentName = "current";
            options.PrivateDestinations =
            [
                new()
                {
                    DeploymentName = "inactive",
                    Host = "forgejo.example.test",
                    Port = 443,
                    Addresses = ["10.0.0.2"],
                    EgressRuleReference = "fixture-egress",
                    SecurityReviewReference = "fixture-security",
                    ArchitectureReviewReference = "fixture-architecture",
                    SponsorApprovalReference = "fixture-sponsor",
                },
            ];
        });
        using IHost host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NamedForgejoClientIgnoresDefaultHandlersAndLoggersInEitherRegistrationOrder(bool defaultsLast)
    {
        ServiceCollection services = new();
        services.AddSingleton(new ProviderDestinationPolicy(new(), (_, _) => Task.FromResult(new[] { IPAddress.Loopback })));
        if (!defaultsLast)
        {
            AddDefaultHttpBehavior(services);
        }

        services.AddFoldersProviderReadiness();
        // Repeated readiness registration must not duplicate the final options action.
        services.AddFoldersProviderReadiness();
        if (defaultsLast)
        {
            AddDefaultHttpBehavior(services);
        }

        await using ServiceProvider provider = services.BuildServiceProvider();
        using HttpClient client = provider.GetRequiredService<IHttpClientFactory>().CreateClient("Hexalith.Folders.Forgejo");
        HttpRequestException denial = await Should.ThrowAsync<HttpRequestException>(() =>
            client.GetAsync(new Uri($"https://{ForgejoHost}/"), TestContext.Current.CancellationToken));
        ProviderDestinationProhibitedException.IsDenial(denial).ShouldBeTrue();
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
            string path = context.Request.Path.Value!;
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
            async (endpoint, cancellationToken) =>
            {
                Interlocked.Increment(ref connections);
                endpoint.Port.ShouldBe(443);
                int localPort = endpoint.Address.Equals(VettedSyntheticAddress)
                    ? originPort
                    : ((IPEndPoint)redirectObserver.LocalEndpoint).Port;
                Socket socket = new(SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, localPort), cancellationToken).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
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
        int exportedHttpMeasurements = 0;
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
        metrics.SetMeasurementEventCallback<double>((_, _, tags, _) =>
        {
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                if (tag.Key == "server.address" && string.Equals(tag.Value as string, host, StringComparison.Ordinal))
                {
                    Interlocked.Increment(ref exportedHttpMeasurements);
                }
            }
        });
        metrics.Start();
        IWebProxy previousProxy = HttpClient.DefaultProxy;
        HttpClient.DefaultProxy = new WebProxy(new Uri($"http://127.0.0.1:{((IPEndPoint)proxy.LocalEndpoint).Port}"));
        try
        {
            using Activity activity = new Activity("synthetic-provider-trace").Start();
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
            exportedHttpMeasurements.ShouldBe(0);
            proxy.Pending().ShouldBeFalse();
            redirectObserver.Pending().ShouldBeFalse();
        }
        finally
        {
            HttpClient.DefaultProxy = previousProxy;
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
