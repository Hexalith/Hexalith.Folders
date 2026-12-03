using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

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
    [InlineData("fd00:ec2::254")]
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
                    Addresses = ["10.10.0.1", "169.254.169.254", "fd00:ec2::254", "fd00:ec2::253"],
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

        foreach (string metadataAddress in new[] { "169.254.169.254", "fd00:ec2::254" })
        {
            result = IPAddress.Parse(metadataAddress);
            HttpRequestException metadataDenied = await Should.ThrowAsync<HttpRequestException>(() =>
                client.GetAsync(new Uri("https://exact.example.test:8443/"), token));
            ProviderDestinationProhibitedException.IsDenial(metadataDenied).ShouldBeTrue();
        }

        // Prove the allow-list actually accepts another matching ULA.
        result = IPAddress.Parse("fd00:ec2::253");
        HttpRequestException approvedUla = await Should.ThrowAsync<HttpRequestException>(() =>
            client.GetAsync(new Uri("https://exact.example.test:8443/"), token));
        ProviderDestinationProhibitedException.IsDenial(approvedUla).ShouldBeFalse();
        attempted.Select(static endpoint => endpoint.Address).ShouldBe([IPAddress.Parse("10.10.0.1"), result]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("another-deployment")]
    [InlineData("no-egress")]
    [InlineData("no-security")]
    [InlineData("no-architecture")]
    [InlineData("no-sponsor")]
    [InlineData("literal")]
    [InlineData("null-addresses")]
    [InlineData("null-approval")]
    [InlineData("null-list")]
    public async Task InvalidOrInactiveApprovalDoesNotAdmitPrivateResolution(string defect)
    {
        ProviderPrivateDestinationException approval = Approval("10.10.0.1");
        FoldersProviderDestinationOptions options = new() { DeploymentName = "fixture", PrivateDestinations = [approval] };
        switch (defect)
        {
            case "":
            case "another-deployment":
                options.DeploymentName = defect;
                break;
            case "no-egress":
                approval.EgressRuleReference = string.Empty;
                break;
            case "no-security":
                approval.SecurityReviewReference = string.Empty;
                break;
            case "no-architecture":
                approval.ArchitectureReviewReference = string.Empty;
                break;
            case "no-sponsor":
                approval.SponsorApprovalReference = string.Empty;
                break;
            case "literal":
                approval.Host = "10.10.0.1";
                break;
            case "null-addresses":
                approval.Addresses = null!;
                break;
            case "null-approval":
                options.PrivateDestinations = [null!];
                break;
            case "null-list":
                options.PrivateDestinations = null!;
                break;
        }

        ProviderDestinationPolicy policy = new(options, (_, _) => Task.FromResult(new[] { IPAddress.Parse("10.10.0.1") }),
            (_, _) => throw new InvalidOperationException("A private socket must not open."));
        using HttpClient client = new(policy.CreateHandler());
        string host = defect == "literal" ? approval.Host : "exact.example.test";
        HttpRequestException denied = await Should.ThrowAsync<HttpRequestException>(() =>
            client.GetAsync(new Uri($"https://{host}/"), TestContext.Current.CancellationToken));
        ProviderDestinationProhibitedException.IsDenial(denied).ShouldBeTrue();
    }

    [Fact]
    public void NullOrMalformedPortListCannotAdmitAnyConnection()
    {
        _ = Should.Throw<ArgumentNullException>(() => new ProviderDestinationPolicy(null!));
        foreach (int[]? ports in new int[]?[] { null, [], [443, 65536] })
        {
            ProviderDestinationPolicy policy = new(new() { AllowedPorts = ports! });
            policy.TryCanonicalize(new Uri("https://exact.example.test/"), out _).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task MatchingApprovalsMergeTheirExactAddresses()
    {
        IPAddress first = IPAddress.Parse("10.10.0.1");
        IPAddress second = IPAddress.Parse("10.10.0.2");
        FoldersProviderDestinationOptions options = new()
        {
            DeploymentName = "fixture",
            PrivateDestinations = [Approval(first.ToString()), Approval(second.ToString())],
        };
        List<IPAddress> attempted = [];
        ProviderDestinationPolicy policy = new(options, (_, _) => Task.FromResult(new[] { first, second }),
            (endpoint, _) =>
            {
                attempted.Add(endpoint.Address);
                throw new SocketException((int)SocketError.ConnectionRefused);
            });
        using HttpClient client = new(policy.CreateHandler());
        HttpRequestException failure = await Should.ThrowAsync<HttpRequestException>(() =>
            client.GetAsync(new Uri("https://exact.example.test/"), TestContext.Current.CancellationToken));
        ProviderDestinationProhibitedException.IsDenial(failure).ShouldBeFalse();
        attempted.ShouldBe([first, second]);
    }

    [Fact]
    public async Task GlobalUnicastIpv6LiteralReachesThePinnedAddressWithoutDns()
    {
        IPAddress ip = IPAddress.Parse("2606:4700:4700::1111");
        List<IPEndPoint> attempted = [];
        ProviderDestinationPolicy policy = new(new(), (_, _) => throw new InvalidOperationException("Literals must not use DNS."),
            (endpoint, _) =>
            {
                attempted.Add(endpoint);
                throw new SocketException((int)SocketError.ConnectionRefused);
            });
        using HttpClient client = new(policy.CreateHandler());
        HttpRequestException failure = await Should.ThrowAsync<HttpRequestException>(() =>
            client.GetAsync(new Uri($"https://[{ip}]/"), TestContext.Current.CancellationToken));
        ProviderDestinationProhibitedException.IsDenial(failure).ShouldBeFalse();
        attempted.ShouldBe([new IPEndPoint(ip, 443)]);
    }

    [Theory]
    [InlineData("handler-origin")]
    [InlineData("request-origin")]
    [InlineData("explicit-host")]
    [InlineData("raw-host")]
    [InlineData("sync")]
    public async Task UnsafeRequestDoesNotReachTheTransport(string defect)
    {
        Uri actual = new("https://exact.example.test/");
        Uri other = new("https://other.example.test/");
        using ProviderDestinationHttpHandler guard = new(ProviderDestinationPolicy.Default, defect == "handler-origin" ? other : null)
        {
            InnerHandler = new ProviderEgressTestHandler(_ => throw new InvalidOperationException("The transport must not receive the request.")),
        };
        using HttpClient client = new(guard, disposeHandler: false);
        using HttpRequestMessage request = new(HttpMethod.Get, actual);
        switch (defect)
        {
            case "request-origin":
                request.Options.Set(ProviderDestinationHttpHandler.RequestOrigin, other);
                break;
            case "explicit-host":
                request.Headers.Host = actual.Host;
                break;
            case "raw-host":
                request.Headers.TryAddWithoutValidation("Host", new[] { "bad value", "another bad value" }).ShouldBeTrue();
                break;
        }

        CancellationToken token = TestContext.Current.CancellationToken;
        if (defect == "sync")
        {
            _ = Should.Throw<ProviderDestinationProhibitedException>(() => client.Send(request, token));
        }
        else
        {
            _ = await Should.ThrowAsync<ProviderDestinationProhibitedException>(() => client.SendAsync(request, token));
        }
    }

    [Theory]
    [InlineData(3, 2)]
    [InlineData(2, 2)]
    [InlineData(1, 1)]
    public async Task HttpVersionAndCredentialAdjacentHeadersAreConstrained(int requested, int permitted)
    {
        Uri origin = new("https://exact.example.test/");
        using ProviderDestinationHttpHandler guard = new(ProviderDestinationPolicy.Default, origin)
        {
            InnerHandler = new ProviderEgressTestHandler(forwarded =>
            {
                forwarded.Version.Major.ShouldBe(permitted);
                forwarded.VersionPolicy.ShouldBe(HttpVersionPolicy.RequestVersionOrLower);
                forwarded.Headers.Contains("Cookie").ShouldBeFalse();
                forwarded.Headers.Contains("Proxy-Authorization").ShouldBeFalse();
                return new HttpResponseMessage(HttpStatusCode.OK);
            }),
        };
        using HttpClient client = new(guard, disposeHandler: false);
        using HttpRequestMessage request = new(HttpMethod.Get, origin)
        {
            Version = new Version(requested, 0),
            VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
        };
        request.Headers.TryAddWithoutValidation("Cookie", "synthetic=session");
        request.Headers.TryAddWithoutValidation("Proxy-Authorization", "Bearer synthetic");
        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.IsSuccessStatusCode.ShouldBeTrue();
    }

    [Fact]
    public async Task ReturnedResponseRetainsItsFinalRedirectRequestButDisposesIntermediateRequests()
    {
        Uri origin = new("https://exact.example.test/");
        List<HttpRequestMessage> received = [];
        using ProviderDestinationHttpHandler guard = new(ProviderDestinationPolicy.Default, origin)
        {
            InnerHandler = new ProviderEgressTestHandler(request =>
            {
                received.Add(request);
                HttpResponseMessage response = new(received.Count < 3 ? HttpStatusCode.Found : HttpStatusCode.OK);
                if (received.Count < 3)
                {
                    response.Headers.Location = new Uri("/step-" + received.Count, UriKind.Relative);
                }

                return response;
            }),
        };
        using HttpClient client = new(guard, disposeHandler: false);
        using HttpResponseMessage finalResponse = await client.GetAsync(origin, TestContext.Current.CancellationToken);
        received.Count.ShouldBe(3);
        using HttpRequestMessage final = finalResponse.RequestMessage.ShouldNotBeNull();
        final.ShouldBeSameAs(received[2]);
        final.RequestUri!.AbsolutePath.ShouldBe("/step-2");
        final.Content = null;
        _ = Should.Throw<ObjectDisposedException>(() => received[1].Content = null);
    }

    [Fact]
    public void GuardedHandlersOwnIsolatedMetersAndDisableTracePropagation()
    {
        using DelegatingHandler first = (DelegatingHandler)ProviderDestinationPolicy.Default.CreateHandler();
        using DelegatingHandler second = (DelegatingHandler)ProviderDestinationPolicy.Default.CreateHandler();
        SocketsHttpHandler sockets = first.InnerHandler.ShouldBeOfType<SocketsHttpHandler>();
        sockets.ActivityHeadersPropagator.ShouldBeNull();
        Meter meter = sockets.MeterFactory.ShouldNotBeNull().Create(new MeterOptions("System.Net.Http"));
        meter.Name.ShouldNotBe("System.Net.Http");
        second.InnerHandler.ShouldBeOfType<SocketsHttpHandler>().MeterFactory.ShouldNotBeNull()
            .Create(new MeterOptions("System.Net.Http")).ShouldNotBeSameAs(meter);
        int completed = 0;
        using MeterListener listener = new()
        {
            InstrumentPublished = (instrument, active) =>
            {
                if (ReferenceEquals(instrument.Meter, meter))
                {
                    active.EnableMeasurementEvents(instrument);
                }
            },
            MeasurementsCompleted = (_, _) => completed++,
        };
        listener.Start();
        _ = meter.CreateCounter<long>("synthetic-egress-lifetime");
        first.Dispose();
        completed.ShouldBe(1);
    }

    [Fact]
    public void DenialCanAppearAfterTheFirstAggregateBranch()
        => ProviderDestinationProhibitedException.IsDenial(new AggregateException(
            new SocketException(), new HttpRequestException("wrapped", new ProviderDestinationProhibitedException())))
            .ShouldBeTrue();

    private static ProviderPrivateDestinationException Approval(string address)
        => new()
        {
            DeploymentName = "fixture",
            Host = "exact.example.test",
            Port = 443,
            Addresses = [address],
            EgressRuleReference = "fixture-egress",
            SecurityReviewReference = "fixture-security",
            ArchitectureReviewReference = "fixture-architecture",
            SponsorApprovalReference = "fixture-sponsor",
        };

    [Fact]
    public void TlsDoesNotDownloadIssuersAndKeepsSystemTrustAndHostnameValidation()
    {
        using DelegatingHandler handler = (DelegatingHandler)ProviderDestinationPolicy.Default.CreateHandler();
        SocketsHttpHandler sockets = handler.InnerHandler.ShouldBeOfType<SocketsHttpHandler>();
        X509ChainPolicy chain = sockets.SslOptions.CertificateChainPolicy.ShouldNotBeNull();
        chain.DisableCertificateDownloads.ShouldBeTrue();
        chain.TrustMode.ShouldBe(X509ChainTrustMode.System);
        chain.RevocationMode.ShouldBe(sockets.SslOptions.CertificateRevocationCheckMode);
        sockets.SslOptions.RemoteCertificateValidationCallback.ShouldBeNull();
    }

    [Fact]
    public async Task CallerCancellationStopsAnInFlightLookupBeforeConnecting()
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int sockets = 0;
        ProviderDestinationPolicy policy = new(new(), async (_, token) =>
        {
            started.SetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                return [];
            }
            finally
            {
                stopped.SetResult();
            }
        }, (_, _) =>
        {
            sockets++;
            throw new InvalidOperationException();
        });
        using HttpClient client = new(policy.CreateHandler());
        CancellationToken testToken = TestContext.Current.CancellationToken;
        using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(testToken);
        Task<HttpResponseMessage> request = client.GetAsync(new Uri("https://pending.example.test/"), cancellation.Token);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), testToken);
        await cancellation.CancelAsync();
        _ = await Should.ThrowAsync<OperationCanceledException>(() => request);
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), testToken);
        sockets.ShouldBe(0);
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
