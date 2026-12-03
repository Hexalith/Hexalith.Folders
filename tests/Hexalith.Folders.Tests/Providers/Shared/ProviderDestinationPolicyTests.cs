using System.Net;
using System.Net.Sockets;

using Hexalith.Folders.Providers.Shared;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Providers.Shared;

public sealed class ProviderDestinationPolicyTests
{
    [Theory]
    [InlineData("http://public.example.test/")]
    [InlineData("https://:@public.example.test/")]
    [InlineData("https://@public.example.test/")]
    [InlineData("https://public.example.test/#")]
    [InlineData("https://public.example.test:8443/")]
    [InlineData("https://127.1/")]
    [InlineData("https://2130706433/")]
    [InlineData("https://[::ffff:7f00:1]/")]
    [InlineData("https://[fe80::1%25eth0]/")]
    public void ProhibitedAuthorityFailsBeforeDns(string address)
        => ProviderDestinationPolicy.Default.TryCanonicalize(new Uri(address), out _).ShouldBeFalse();

    [Theory]
    [InlineData("https://PUBLIC.example.test.:443/a", "https://public.example.test/a")]
    [InlineData("https://bücher.example.test/", "https://xn--bcher-kva.example.test/")]
    [InlineData("https://[::ffff:8.8.8.8]/", "https://8.8.8.8/")]
    public void AuthorityNormalizesWithoutChangingItsIdentity(string input, string canonical)
    {
        ProviderDestinationPolicy.Default.TryCanonicalize(new Uri(input), out Uri result).ShouldBeTrue();
        result.AbsoluteUri.ShouldBe(canonical);
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("127.0.0.1")]
    [InlineData("10.55.0.1")]
    [InlineData("172.31.0.1")]
    [InlineData("192.168.10.1")]
    [InlineData("100.100.100.200")]
    [InlineData("169.254.169.254")]
    [InlineData("168.63.129.16")]
    [InlineData("224.0.0.1")]
    [InlineData("::")]
    [InlineData("::1")]
    [InlineData("fc00::1")]
    [InlineData("fe80::1")]
    [InlineData("ff01::1")]
    [InlineData("2002:7f00:1::1")]
    [InlineData("::ffff:169.254.169.254")]
    public async Task AProhibitedSecondAnswerPreventsAnyConnection(string prohibited)
    {
        int sockets = 0;
        ProviderDestinationPolicy policy = new(new(),
            (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8"), IPAddress.Parse(prohibited) }),
            (_, _) =>
            {
                sockets++;
                throw new InvalidOperationException();
            });
        using HttpClient client = new(policy.CreateHandler());
        HttpRequestException exception = await Should.ThrowAsync<HttpRequestException>(() =>
            client.GetAsync(new Uri("https://mixed.example.test"), TestContext.Current.CancellationToken));

        ProviderDestinationProhibitedException.IsDenial(exception).ShouldBeTrue();
        sockets.ShouldBe(0);
    }

    [Fact]
    public async Task ApprovalMustMatchDeploymentHostPortAndActualPrivateAddress()
    {
        FoldersProviderDestinationOptions options = new()
        {
            AllowedPorts = [443, 8443],
            DeploymentName = "synthetic-deployment",
            PrivateDestinations =
            [
                new()
                {
                    DeploymentName = "synthetic-deployment",
                    Host = "exact.example.test",
                    Port = 8443,
                    Addresses = ["10.10.0.1", "169.254.169.254"],
                    EgressRuleReference = "fixture-egress-rule",
                    ArchitectureReviewReference = "fixture-architecture-review",
                    SecurityReviewReference = "fixture-security-review",
                    SponsorApprovalReference = "fixture-sponsor-approval",
                },
            ],
        };
        IPAddress result = IPAddress.Parse("::ffff:10.10.0.1");
        List<IPEndPoint> attempted = [];
        ProviderDestinationPolicy policy = new(options, (_, _) => Task.FromResult(new[] { result }),
            (endpoint, _) =>
            {
                attempted.Add(endpoint);
                throw new SocketException((int)SocketError.ConnectionRefused);
            });
        using HttpClient client = new(policy.CreateHandler());
        CancellationToken token = TestContext.Current.CancellationToken;

        HttpRequestException approved = await Should.ThrowAsync<HttpRequestException>(() =>
            client.GetAsync(new Uri("https://exact.example.test:8443/"), token));
        ProviderDestinationProhibitedException.IsDenial(approved).ShouldBeFalse();
        attempted.ShouldBe([new IPEndPoint(IPAddress.Parse("10.10.0.1"), 8443)]);

        foreach (string url in new[] { "https://other.example.test:8443/", "https://exact.example.test/" })
        {
            HttpRequestException denied = await Should.ThrowAsync<HttpRequestException>(() => client.GetAsync(new Uri(url), token));
            ProviderDestinationProhibitedException.IsDenial(denied).ShouldBeTrue();
        }

        result = IPAddress.Parse("169.254.169.254");
        HttpRequestException metadataDenied = await Should.ThrowAsync<HttpRequestException>(() =>
            client.GetAsync(new Uri("https://exact.example.test:8443/"), token));
        ProviderDestinationProhibitedException.IsDenial(metadataDenied).ShouldBeTrue();
        attempted.Count.ShouldBe(1);
    }

    [Fact]
    public async Task DnsErrorsAndCancellationDoNotTurnIntoDenialsOrConnect()
    {
        int sockets = 0;
        ProviderDestinationPolicy noAnswers = new(new(), (_, _) => Task.FromResult(Array.Empty<IPAddress>()),
            (_, _) =>
            {
                sockets++;
                throw new InvalidOperationException();
            });
        using HttpClient client = new(noAnswers.CreateHandler());
        Uri target = new("https://missing.example.test/");
        HttpRequestException unavailable = await Should.ThrowAsync<HttpRequestException>(() =>
            client.GetAsync(target, TestContext.Current.CancellationToken));
        ProviderDestinationProhibitedException.IsDenial(unavailable).ShouldBeFalse();

        using CancellationTokenSource cancellation = new();
        await cancellation.CancelAsync();
        _ = await Should.ThrowAsync<OperationCanceledException>(() => client.GetAsync(target, cancellation.Token));
        sockets.ShouldBe(0);
    }
}
