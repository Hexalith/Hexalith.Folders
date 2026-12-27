using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;

using Hexalith.Folders.Observability;
using Hexalith.Folders.Providers.RateLimiting;
using Hexalith.Folders.Providers.Shared;
using Hexalith.Folders.Tests.Providers.GitHub;
using Hexalith.Folders.Tests.Providers.Shared;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Tests.Providers;

/// <summary>Exercises the shared, outbound-only transport without contacting a live provider.</summary>
public sealed class ProviderRateLimitChaosTests
{
    [Fact]
    public async Task ReservationsAreAtomicAcrossTenantsAndDoNotHoldConnectionSlots()
    {
        using var limiter = CreateLimiter(new() { GlobalLimit = 30 });
        var requests = Enumerable.Range(0, 10).Select(i => Task.Run(() =>
            limiter.TryReserve(i % 2 == 0 ? "tenant-a" : "tenant-b", "github", 10),
            TestContext.Current.CancellationToken));
        (await Task.WhenAll(requests)).Count(accepted => accepted).ShouldBe(3);
        limiter.TryReserve("tenant-c", "github", 1).ShouldBeFalse();
        limiter.TryReserve("tenant-c", "forgejo", 30).ShouldBeTrue();
        using var isolated = CreateLimiter();
        isolated.TryReserve("tenant-a", "github", 29).ShouldBeTrue();
        isolated.TryReserve("tenant-a", "github", 2).ShouldBeFalse();
        isolated.TryReserve("tenant-b", "github", 30).ShouldBeTrue();
        isolated.TryReserve("tenant-a", "github", 1).ShouldBeTrue();
    }

    [Fact]
    public void DriftStartsAtFifthRefusalAndResetsAfterWindow()
    {
        ProviderRateLimitChaosTelemetry window = new();
        TimeProvider clock = TimeProvider.System;
        long now = clock.GetTimestamp();
        for (int i = 1; i <= 7; i++)
        {
            window.Record(clock, now, true).ShouldBe(i == 5);
        }

        window.Record(clock, now + (61 * clock.TimestampFrequency), true).ShouldBeFalse();
    }

    [Fact]
    public async Task StreamReadHoldsSlotUntilDisposalAndHonorsIndependentDeadline()
    {
        using var slots = new System.Threading.RateLimiting.ConcurrencyLimiter(
            new System.Threading.RateLimiting.ConcurrencyLimiterOptions { PermitLimit = 1, QueueLimit = 0 });
        var pipe = new System.IO.Pipelines.Pipe();
        using var deadline = new CancellationTokenSource();
        using (var body = new MeteredContent(new StreamContent(pipe.Reader.AsStream()), new(slots.AttemptAcquire(), null), deadline))
        {
            using (Stream stream = await body.ReadAsStreamAsync(TestContext.Current.CancellationToken))
            {
                Task<int> pending = stream.ReadAsync(new byte[8], TestContext.Current.CancellationToken).AsTask();
                slots.GetStatistics()!.CurrentAvailablePermits.ShouldBe(0);
                deadline.Cancel();
                await Should.ThrowAsync<OperationCanceledException>(() => pending);
                slots.GetStatistics()!.CurrentAvailablePermits.ShouldBe(0);
            }

            slots.GetStatistics()!.CurrentAvailablePermits.ShouldBe(1);
        }

        await pipe.Writer.CompleteAsync();
        slots.GetStatistics()!.CurrentAvailablePermits.ShouldBe(1);
    }

    [Fact]
    public async Task LoadIntoBufferReleasesSlotBeforeMeteredContentDisposal()
    {
        using var slots = new System.Threading.RateLimiting.ConcurrencyLimiter(
            new System.Threading.RateLimiting.ConcurrencyLimiterOptions { PermitLimit = 1, QueueLimit = 0 });
        using var deadline = new CancellationTokenSource();
        using var body = new MeteredContent(new StringContent("{\"ok\":true}"), new(slots.AttemptAcquire(), null), deadline);
        slots.GetStatistics()!.CurrentAvailablePermits.ShouldBe(0);
        await body.LoadIntoBufferAsync(1024, TestContext.Current.CancellationToken);
        slots.GetStatistics()!.CurrentAvailablePermits.ShouldBe(1);
    }

    [Fact]
    public void TenantAndGlobalLimitsAreInclusiveAndIsolated()
    {
        using TokenBucketProviderRateLimiter limiter = CreateLimiter();
        foreach (string tenant in new[] { "tenant-a", "tenant-b" })
        {
            for (int i = 0; i < 30; i++)
            {
                limiter.HasCapacity(tenant, "github").ShouldBeTrue();
                using ProviderRateLimitLease lease = limiter.Acquire(tenant, "github");
                lease.IsAcquired.ShouldBeTrue();
            }

            limiter.HasCapacity(tenant, "github").ShouldBeFalse();
            using ProviderRateLimitLease denied = limiter.Acquire(tenant, "github");
            denied.IsAcquired.ShouldBeFalse();
            denied.RetryAfter.ShouldBe(TimeSpan.FromMinutes(1));
        }

        limiter.HasCapacity("tenant-c", "github").ShouldBeFalse();
        limiter.HasCapacity("tenant-a", "forgejo").ShouldBeTrue();
        using var isolated = limiter.Acquire("tenant-a", "forgejo");
        isolated.IsAcquired.ShouldBeTrue();
    }

    [Theory]
    [InlineData("forgejo")]
    [InlineData("github")]
    public async Task StormHasNoWaitQueueAndEmitsDriftOnFifthRefusal(string provider)
    {
        int alerts = 0;
        using MeterListener listener = new();
        listener.InstrumentPublished = (instrument, monitor) =>
        {
            if (instrument.Meter.Name == FolderTelemetryNames.MeterName
                && instrument.Name == FolderTelemetryNames.ProviderFailureCounter)
            {
                monitor.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
        {
            foreach (var tag in tags)
            {
                if (tag.Key == FolderTelemetryNames.ProviderFailureCategoryTag && tag.Value is "provider_rate_limited")
                {
                    Interlocked.Increment(ref alerts);
                }
            }
        });
        listener.Start();
        using TokenBucketProviderRateLimiter limiter = CreateLimiter(new() { TenantLimit = 5, GlobalLimit = 5 });
        TaskCompletionSource[] releases = Enumerable.Range(0, 5)
            .Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        int next = 0;
        RecordingGitHubHttpMessageHandler transport = new(async (_, token) =>
        {
            await releases[next++].Task.WaitAsync(token).ConfigureAwait(true);
            return Refusal(11);
        });
        using HttpClient client = Client(transport, limiter, provider);
        Task<HttpResponseMessage>[] requests = Enumerable.Range(0, 1000)
            .Select(_ => client.GetAsync("read", TestContext.Current.CancellationToken)).ToArray();
        try
        {
            transport.Requests.Count.ShouldBe(5);
            requests.Skip(5).All(task => task.IsCompletedSuccessfully).ShouldBeTrue();
            alerts.ShouldBe(0);
            for (int i = 0; i < releases.Length; i++)
            {
                releases[i].SetResult();
                await requests[i].ConfigureAwait(true);
                alerts.ShouldBe(i == 4 ? 1 : 0);
            }
        }
        finally
        {
            foreach (var release in releases) release.TrySetResult();
            foreach (HttpResponseMessage response in await Task.WhenAll(requests))
            {
                using (response)
                {
                    response.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
                    response.Headers.RetryAfter.ShouldNotBeNull();
                }
            }
        }

        alerts.ShouldBe(1);
        transport.Requests.Count.ShouldBe(5);
    }

    [Fact]
    public void RatioRequiresTenObservationsAndMoreThanTwentyPercent()
    {
        ProviderRateLimitChaosTelemetry window = new();
        TimeProvider clock = TimeProvider.System;
        long time = clock.GetTimestamp();
        for (int i = 1; i <= 10; i++)
        {
            window.Record(clock, time, i is 1 or 5).ShouldBeFalse();
        }

        window.Record(clock, time, true).ShouldBeTrue();
        window.Record(clock, time + (clock.TimestampFrequency * 61), true).ShouldBeFalse();
    }

    [Theory]
    [InlineData("GET", 0, 4)]
    [InlineData("GET", 11, 1)]
    [InlineData("POST", 0, 1)]
    [InlineData("PATCH", 0, 1)]
    public async Task RetriesOnlyBodylessReadsWithinBudget(string method, int seconds, int attempts)
    {
        int dispatched = 0;
        using TokenBucketProviderRateLimiter limiter = CreateLimiter();
        using HttpClient client = Client(new ProviderEgressTestHandler(_ =>
        {
            dispatched++;
            return Refusal(seconds);
        }), limiter, "github");
        using HttpRequestMessage request = new(new HttpMethod(method), "operation");
        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        dispatched.ShouldBe(attempts);
    }

    [Fact]
    public async Task HeadersOnlyResponsesKeepTheTransportDeadlineAndLease()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var limiter = CreateLimiter(new() { GlobalLimit = 1 });
        using var client = new HttpClient(new ProviderRateLimitingHandler(
            new ProviderEgressTestHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StalledGitHubResponseContent(token),
            }), limiter, "tenant-a", "forgejo", token, TimeSpan.FromMilliseconds(200)));
        using HttpResponseMessage response = await client.GetAsync("https://example.invalid/pack", HttpCompletionOption.ResponseHeadersRead, token);
        using (ProviderRateLimitLease held = limiter.Acquire("tenant-a", "forgejo", prepaid: true))
        {
            held.IsAcquired.ShouldBeFalse();
            held.RetryAfter.ShouldBe(TimeSpan.FromSeconds(1));
        }

        await Should.ThrowAsync<OperationCanceledException>(() => response.Content.LoadIntoBufferAsync(1024, token));
        using (ProviderRateLimitLease released = limiter.Acquire("tenant-a", "forgejo", prepaid: true))
        {
            released.IsAcquired.ShouldBeTrue();
        }

        token.IsCancellationRequested.ShouldBeFalse();
    }

    [Fact]
    public async Task RedirectReusesTheOnlySlotAfterTokensRefill()
    {
        TimeSpan refill = TimeSpan.FromMilliseconds(100);
        using var limiter = new TokenBucketProviderRateLimiter(
            Options.Create(new ProviderRateLimitingOptions { TenantLimit = 1, GlobalLimit = 1 }), TimeProvider.System,
            new FolderTelemetryEmitter([], NullLogger<FolderTelemetryEmitter>.Instance), refill);
        int dispatched = 0;
        using ProviderDestinationHttpHandler destination = new(ProviderDestinationPolicy.Default, null)
        {
            InnerHandler = new RecordingGitHubHttpMessageHandler(async (_, token) =>
            {
                if (++dispatched > 1) return new HttpResponseMessage(HttpStatusCode.OK);
                await Task.Delay(refill + refill, token).ConfigureAwait(false);
                limiter.HasCapacity("tenant-a", "github").ShouldBeFalse();
                return new HttpResponseMessage(HttpStatusCode.TemporaryRedirect)
                {
                    Headers = { Location = new Uri("/redirect", UriKind.Relative) },
                };
            }),
        };
        using HttpClient client = Client(destination, limiter, "github");
        using var response = await client.GetAsync("read", TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        dispatched.ShouldBe(2);
    }

    [Fact]
    public async Task SameOriginRedirectCannotBypassQuota()
    {
        using TokenBucketProviderRateLimiter limiter = CreateLimiter(new() { TenantLimit = 1 });
        int dispatched = 0;
        using ProviderDestinationHttpHandler destination = new(ProviderDestinationPolicy.Default, null)
        {
            InnerHandler = new ProviderEgressTestHandler(_ =>
            {
                dispatched++;
                return new HttpResponseMessage(HttpStatusCode.TemporaryRedirect)
                {
                    Headers = { Location = new Uri("/redirect", UriKind.Relative) },
                };
            }),
        };
        using HttpClient client = Client(destination, limiter, "github");
        using HttpResponseMessage response = await client.GetAsync("read", TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        ProviderRateLimitingHandler.IsLocalDenial(response).ShouldBeTrue();
        dispatched.ShouldBe(1);
    }

    [Fact]
    public void ExponentialJitterAndRetryHintsRespectCumulativeBudget()
    {
        using TokenBucketProviderRateLimiter limiter = CreateLimiter();
        using HttpResponseMessage refusal = Refusal(0);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            TimeSpan delay = limiter.Observe("tenant-a", "github", refusal, attempt, TimeSpan.Zero).ShouldNotBeNull();
            delay.TotalMilliseconds.ShouldBeInRange((100 << attempt) + 1, (100 << attempt) + 100);
        }

        using HttpResponseMessage reset = new(HttpStatusCode.TooManyRequests);
        reset.Headers.Add("X-RateLimit-Reset",
            DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
        limiter.Observe("tenant-a", "github", reset, 0, TimeSpan.Zero).ShouldBeNull();
        limiter.Observe("tenant-a", "forgejo", reset, 0, TimeSpan.Zero).ShouldNotBeNull();

        using HttpResponseMessage hinted = Refusal(6);
        limiter.Observe("tenant-a", "forgejo", hinted, 0, TimeSpan.Zero).ShouldBe(TimeSpan.FromSeconds(6));
        limiter.Observe("tenant-a", "forgejo", hinted, 1, TimeSpan.FromSeconds(6)).ShouldBeNull();
    }

    [Fact]
    public void MalformedMultiValuedOrOverflowingRateLimitHintsFailClosed()
    {
        using TokenBucketProviderRateLimiter limiter = CreateLimiter();

        foreach (string invalidReset in new[]
        {
            "invalid",
            "-1",
            string.Empty,
            "100, 200",
            (DateTimeOffset.MaxValue.ToUnixTimeSeconds() + 1).ToString(CultureInfo.InvariantCulture),
            "99999999999999999999999999",
        })
        {
            using HttpResponseMessage response = new(HttpStatusCode.TooManyRequests);
            response.Headers.TryAddWithoutValidation("X-RateLimit-Reset", invalidReset);
            limiter.Observe("tenant-a", "github", response, 0, TimeSpan.Zero).ShouldBeNull();
        }

        using (HttpResponseMessage multiValued = new(HttpStatusCode.TooManyRequests))
        {
            string epoch = DateTimeOffset.UtcNow.AddSeconds(2).ToUnixTimeSeconds()
                .ToString(CultureInfo.InvariantCulture);
            multiValued.Headers.TryAddWithoutValidation("X-RateLimit-Reset", new[] { epoch, epoch });
            limiter.Observe("tenant-a", "github", multiValued, 0, TimeSpan.Zero).ShouldBeNull();
        }

        foreach (string invalidRetryAfter in new[] { "not-a-delay", "-5", "99999999999999999999999999" })
        {
            using HttpResponseMessage response = new(HttpStatusCode.TooManyRequests);
            response.Headers.TryAddWithoutValidation("Retry-After", invalidRetryAfter);
            limiter.Observe("tenant-a", "github", response, 0, TimeSpan.Zero).ShouldBeNull();
            limiter.Observe("tenant-a", "forgejo", response, 0, TimeSpan.Zero).ShouldBeNull();
        }
    }

    [Fact]
    public async Task SkipsRetrySleepWhenRetryAfterMeetsOrExceedsRemainingDeadline()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        int dispatched = 0;
        using TokenBucketProviderRateLimiter limiter = CreateLimiter();
        using HttpClient client = new(new ProviderRateLimitingHandler(
            new ProviderEgressTestHandler(_ =>
            {
                dispatched++;
                return Refusal(5);
            }),
            limiter,
            "tenant-a",
            "forgejo",
            token,
            TimeSpan.FromSeconds(1)))
        {
            BaseAddress = new Uri("https://example.invalid/"),
        };

        Stopwatch elapsed = Stopwatch.StartNew();
        using HttpResponseMessage response = await client.GetAsync("read", token);
        elapsed.Stop();

        response.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter?.Delta.ShouldBe(TimeSpan.FromSeconds(5));
        dispatched.ShouldBe(1);
        elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromMilliseconds(900));
        token.IsCancellationRequested.ShouldBeFalse();
    }

    [Fact]
    public async Task CallerCancellationStopsBackoffBeforeNextAttempt()
    {
        using TokenBucketProviderRateLimiter limiter = CreateLimiter();
        using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int dispatched = 0;
        using HttpClient client = Client(new ProviderEgressTestHandler(_ =>
        {
            dispatched++;
            return Refusal(10);
        }), limiter, "forgejo");
        Task<HttpResponseMessage> pending = client.GetAsync("read", cancellation.Token);
        cancellation.Cancel();
        await Should.ThrowAsync<OperationCanceledException>(pending);
        dispatched.ShouldBe(1);
    }

    internal static TokenBucketProviderRateLimiter CreateLimiter(ProviderRateLimitingOptions? options = null)
        => new(Options.Create(options ?? new()), TimeProvider.System,
            new FolderTelemetryEmitter([], NullLogger<FolderTelemetryEmitter>.Instance));

    private static HttpResponseMessage Refusal(int seconds) => new(HttpStatusCode.TooManyRequests)
    {
        Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds)) },
    };

    private static HttpClient Client(HttpMessageHandler inner, IProviderRateLimiter limiter, string provider)
        => new(new ProviderRateLimitingHandler(inner, limiter, "tenant-a", provider, TestContext.Current.CancellationToken))
        {
            BaseAddress = new Uri("https://example.invalid/"),
        };
}
