using System.Net;
using System.Security.Claims;
using System.Text.Json;

using Hexalith.Folders.Ingress;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Server.Tests.Security;

/// <summary>Proves that rejected bodies and bursts never reach the application delegate.</summary>
public sealed class IngressLimitTests
{
    [Fact]
    public async Task HubTransportsRetainIndependentSlotsWhileOrdinaryReadsComplete()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using WebApplication app = CreateHost(permits: 100);
        TaskCompletionSource active = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        app.UseRouting();
        app.UseFoldersIngress();
        app.MapGet("/transport", async (CancellationToken cancellationToken) =>
        {
            active.TrySetResult();
            await finish.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }).WithMetadata(new Microsoft.AspNetCore.SignalR.HubMetadata(typeof(Microsoft.AspNetCore.SignalR.Hub)));
        app.MapGet("/ordinary", () => Results.Ok());
        app.MapGet("/alive", () => Results.Ok());
        await app.StartAsync(token);
        using var client = app.GetTestClient();
        var pending = client.GetAsync("/transport", token);
        await active.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        try
        {
            using var refused = await client.GetAsync("/transport", token);
            await AssertProblemAsync(refused, 429, "provider_rate_limited", token);
            using var read = await client.GetAsync("/ordinary", token);
            read.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var probe = await client.GetAsync("/alive", token);
            probe.StatusCode.ShouldBe(HttpStatusCode.OK);
            await Task.Delay(TimeSpan.FromMilliseconds(1200), token);
            pending.IsCompleted.ShouldBeFalse();
        }
        finally
        {
            finish.TrySetResult();
        }

        using var completed = await pending.ConfigureAwait(true);
        completed.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var reconnected = await client.GetAsync("/transport", token);
        reconnected.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ChunkedRequestsPreserveTheEntireBodyOrRejectBeforeDispatch()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using WebApplication app = CreateHost(permits: 10);
        byte[] expected = new byte[65_536];
        expected[^1] = 42;
        int calls = 0;
        app.UseFoldersIngress();
        app.MapPost("/body", async (HttpContext context) =>
        {
            calls++;
            using var copy = new MemoryStream();
            await context.Request.Body.CopyToAsync(copy, context.RequestAborted).ConfigureAwait(false);
            copy.ToArray().AsSpan().SequenceEqual(expected).ShouldBeTrue();
        });
        await app.StartAsync(token);
        using var client = app.GetTestClient();
        foreach (byte[] bytes in new[] { expected, new byte[65_537] })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/body")
            {
                Content = new StreamContent(new Pd10NonSeekableReadStream(bytes)),
            };
            request.Headers.TransferEncodingChunked = true;
            using var response = await client.SendAsync(request, token);
            if (bytes.Length == expected.Length) response.StatusCode.ShouldBe(HttpStatusCode.OK);
            else await AssertProblemAsync(response, 413, "c4_input_limit_exceeded", token);
        }

        calls.ShouldBe(1);
    }

    [Fact]
    public async Task BodyAndIdentityLimitsAreInclusiveAndIgnoreRequestIdentifiers()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Logging.ClearProviders();
        builder.Services.AddFoldersIngress(builder.Configuration, permits: 3, actorClaim: "sub");
        await using WebApplication app = builder.Build();
        int calls = 0;
        string tenant = "tenant-a";
        TaskCompletionSource<string?> refusalId = new(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Use(async (context, next) =>
        {
            using var trace = new System.Diagnostics.Activity("request-control").Start();
            context.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("eventstore:tenant", tenant), new Claim("sub", "actor"), new Claim(ClaimTypes.NameIdentifier, context.TraceIdentifier)], "verified"));
            await next(context).ConfigureAwait(false);
            if (context.Response.StatusCode == 429)
            {
                refusalId.TrySetResult(trace.GetTagItem("folders.ingress.correlation_id") as string);
            }
        });
        app.UseFoldersIngress();
        app.MapPost("/{resource}", () => Results.Ok(++calls));
        await app.StartAsync(token);
        using HttpClient client = new() { BaseAddress = new Uri(app.Urls.Single()) };
        foreach (int size in new[] { 65_535, 65_536 })
        {
            using var body = new ByteArrayContent(new byte[size]);
            using var response = await client.PostAsync("/resource", body, token);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var tooLarge = new ByteArrayContent(new byte[65_537]);
        using var oversized = await client.PostAsync("/resource", tooLarge, token);
        await AssertProblemAsync(oversized, 413, "c4_input_limit_exceeded", token);
        client.DefaultRequestHeaders.Add("X-Tenant-Id", "spoof");
        using var exhausted = await client.PostAsync("/other?tenant=spoof", null, token);
        await AssertProblemAsync(exhausted, 429, "provider_rate_limited", token);
        exhausted.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldBe(TimeSpan.FromSeconds(60));
        using var denial = JsonDocument.Parse(await exhausted.Content.ReadAsByteArrayAsync(token));
        string? recorded = await refusalId.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        recorded.ShouldNotBeNullOrWhiteSpace();
        denial.RootElement.GetProperty("correlationId").GetString().ShouldBe(recorded);
        calls.ShouldBe(2);

        tenant = "tenant-b";
        using var isolated = await client.PostAsync("/resource", null, token);
        isolated.StatusCode.ShouldBe(HttpStatusCode.OK);
        calls.ShouldBe(3);
    }

    [Fact]
    public async Task SaturationShedsImmediatelyAndDeadlineCancelsHandler()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using WebApplication app = CreateHost(permits: 100);
        TaskCompletionSource active = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        app.UseFoldersIngress();
        app.MapGet("/operation", async (CancellationToken cancellationToken) =>
        {
            Interlocked.Increment(ref calls);
            active.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(true);
        });
        await app.StartAsync(token);
        using HttpClient client = app.GetTestClient();
        Task<HttpResponseMessage> pending = client.GetAsync("/operation", token);
        await active.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        using var excess = await client.GetAsync("/operation", token);
        await AssertProblemAsync(excess, 429, "provider_rate_limited", token);
        using var expired = await pending.ConfigureAwait(true);
        await AssertProblemAsync(expired, 408, "query_timeout", token);
        calls.ShouldBe(1);
    }

    [Fact]
    public async Task PlatformRefusalPreservesItsOwnOneSecondWindow()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddRateLimiter(options =>
            options.GlobalLimiter = System.Threading.RateLimiting.PartitionedRateLimiter.Create<HttpContext, string>(
                _ => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter("consumer", _ => new()
                {
                    PermitLimit = 1,
                    Window = TimeSpan.FromSeconds(1),
                })));
        builder.Services.AddFoldersIngress(builder.Configuration);
        await using var app = builder.Build();
        app.UseFoldersIngress();
        app.MapGet("/read", () => Results.Ok());
        var token = TestContext.Current.CancellationToken;
        await app.StartAsync(token);
        using var client = app.GetTestClient();
        using var first = await client.GetAsync("/read", token);
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var second = await client.GetAsync("/read", token);
        second.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        second.Headers.RetryAfter?.Delta.ShouldBe(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task SdkAcceptsIngressErrorsForDeclaredOperations()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using WebApplication app = CreateHost(permits: 2);
        app.UseFoldersIngress();
        app.MapPost("/{**path}", async (CancellationToken cancellationToken) =>
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(true));
        await app.StartAsync(token);
        using HttpClient http = app.GetTestClient();
        var sdk = new Client.Generated.Client(http);
        foreach (int status in new[] { 408, 413, 429 })
        {
            var failure = await Should.ThrowAsync<Client.Generated.HexalithFoldersApiException>(async () =>
            {
                if (status == 408)
                {
                    _ = await sdk.GetFolderFileMetadataAsync("folder", "workspace", "corr-a", "task-a", null,
                        new() { RequestSchemaVersion = "1" }, token).ConfigureAwait(true);
                }
                else
                {
                    _ = await sdk.CreateFolderAsync("key", "corr-a", "task-a",
                        new() { FolderMetadata = new() { DisplayName = status == 413 ? new string('a', 65_537) : "parent" } }, token).ConfigureAwait(true);
                }
            });
            failure.StatusCode.ShouldBe(status);
            failure.ProblemDetails.ShouldNotBeNull().Status.ShouldBe(status);
        }
    }

    [Fact]
    public async Task ExtendedConnectHubTransportBypassesBodyBufferingAndTimeouts()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using WebApplication app = CreateHost(permits: 10);
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseBody = new(TaskCreationOptions.RunContinuationsAsynchronously);
        UnendedRequestBodyStream openStream = new(releaseBody.Task);
        await using var openStreamScope = openStream.ConfigureAwait(false);
        app.UseRouting();
        app.UseFoldersIngress();
        app.MapMethods("/transport", new[] { HttpMethods.Connect }, async (HttpContext context) =>
        {
            ReferenceEquals(context.Request.Body, openStream).ShouldBeTrue();
            openStream.ReadCount.ShouldBe(0);
            context.Features.Get<IHttpRequestTimeoutFeature>().ShouldBeNull();
            reached.TrySetResult();
            await Task.Delay(TimeSpan.FromMilliseconds(1200), context.RequestAborted).ConfigureAwait(false);
            return Results.Ok();
        }).WithMetadata(new Microsoft.AspNetCore.SignalR.HubMetadata(typeof(Microsoft.AspNetCore.SignalR.Hub)));
        await app.StartAsync(token);

        try
        {
            HttpContext responseContext = await app.GetTestServer().SendAsync(context =>
            {
                context.Request.Method = HttpMethods.Connect;
                context.Request.Path = "/transport";
                context.Request.Protocol = HttpProtocol.Http2;
                context.Request.Body = openStream;
                context.Features.Set<IHttpRequestBodyDetectionFeature>(new StaticBodyDetectionFeature(canHaveBody: true));
            }, token).WaitAsync(TimeSpan.FromSeconds(5), token).ConfigureAwait(true);

            reached.Task.IsCompletedSuccessfully.ShouldBeTrue();
            responseContext.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
            openStream.ReadCount.ShouldBe(0);
        }
        finally
        {
            releaseBody.TrySetResult();
        }
    }

    [Fact]
    public async Task AnonymousFloodDoesNotRateLimitVerifiedSidecarChannelCallbacks()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using WebApplication app = CreateHost(permits: 2);
        app.Use(static (context, next) =>
        {
            if (string.Equals(context.Request.Headers["X-Test-Channel"].ToString(), "verified", StringComparison.Ordinal))
            {
                context.User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim("eventstore:channel", "dapr-app-channel")],
                    "EventStoreSidecarChannel"));
            }

            return next(context);
        });
        app.UseRouting();
        app.UseFoldersIngress();
        app.MapGet("/public", () => Results.Ok());
        app.MapPost("/tenants/events", () => Results.Ok());
        app.MapGet("/dapr/subscribe", () => Results.Ok());
        await app.StartAsync(token);

        using HttpClient client = app.GetTestClient();
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using HttpResponseMessage allowed = await client.GetAsync("/public", token);
            allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using HttpResponseMessage anonymousRejected = await client.GetAsync("/public", token);
        await AssertProblemAsync(anonymousRejected, 429, "provider_rate_limited", token);
        anonymousRejected.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldNotBeNull().TotalSeconds.ShouldBeInRange(1d, 60d);

        for (int attempt = 0; attempt < 2; attempt++)
        {
            using HttpRequestMessage callback = new(HttpMethod.Post, "/tenants/events");
            callback.Headers.Add("X-Test-Channel", "verified");
            using HttpResponseMessage response = await client.SendAsync(callback, token);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using HttpRequestMessage callbackExhausted = new(HttpMethod.Post, "/tenants/events");
        callbackExhausted.Headers.Add("X-Test-Channel", "verified");
        using HttpResponseMessage callbackRejected = await client.SendAsync(callbackExhausted, token);
        await AssertProblemAsync(callbackRejected, 429, "provider_rate_limited", token);
        callbackRejected.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldNotBeNull().TotalSeconds.ShouldBeInRange(1d, 60d);

        using HttpRequestMessage subscribe = new(HttpMethod.Get, "/dapr/subscribe");
        subscribe.Headers.Add("X-Test-Channel", "verified");
        using HttpResponseMessage subscribeResponse = await client.SendAsync(subscribe, token);
        subscribeResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task IdentityLimiterIsolatesAuthenticationSchemesAndRequiresSidecarSchemeForChannelClaim()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using WebApplication app = CreateHost(permits: 2);
        app.Use(static (context, next) =>
        {
            string mode = context.Request.Headers["X-Test-Auth"].ToString();
            context.User = mode switch
            {
                "dapr-internal" => new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, "workload:eventstore-admin"), new Claim("eventstore:workload", "eventstore-admin")],
                    "DaprInternal")),
                "jwt-workload-collision" => new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim("sub", "workload:eventstore-admin")],
                    "Bearer")),
                "admin-ready" => new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, "workload:eventstore-admin"), new Claim("eventstore:workload", "eventstore-admin")],
                    "EventStoreAdminReady")),
                "forged-channel-claim" => new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim("eventstore:channel", "dapr-app-channel")],
                    "Bearer")),
                "forged-channel-tenant" => new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim("eventstore:tenant", "dapr-app-channel"), new Claim("sub", "/tenants/events")],
                    "Bearer")),
                "verified-sidecar" => new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim("eventstore:channel", "dapr-app-channel")],
                    "EventStoreSidecarChannel")),
                _ => new ClaimsPrincipal(new ClaimsIdentity()),
            };

            return next(context);
        });
        app.UseRouting();
        app.UseFoldersIngress();
        app.MapGet("/internal/admin/v1/ready", () => Results.Ok());
        app.MapPost("/tenants/events", () => Results.Ok());
        await app.StartAsync(token);

        using HttpClient client = app.GetTestClient();

        // Exhaust DaprInternal and Bearer buckets matching the same textual workload subject as EventStoreAdminReady.
        foreach (string schemeHeader in new[] { "dapr-internal", "jwt-workload-collision" })
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                using HttpRequestMessage allowed = new(HttpMethod.Get, "/internal/admin/v1/ready");
                allowed.Headers.Add("X-Test-Auth", schemeHeader);
                using HttpResponseMessage response = await client.SendAsync(allowed, token);
                response.StatusCode.ShouldBe(HttpStatusCode.OK);
            }

            using HttpRequestMessage exhausted = new(HttpMethod.Get, "/internal/admin/v1/ready");
            exhausted.Headers.Add("X-Test-Auth", schemeHeader);
            using HttpResponseMessage rejected = await client.SendAsync(exhausted, token);
            await AssertProblemAsync(rejected, 429, "provider_rate_limited", token);
        }

        // Verified EventStoreAdminReady keeps its own isolated sliding-window budget.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using HttpRequestMessage ready = new(HttpMethod.Get, "/internal/admin/v1/ready");
            ready.Headers.Add("X-Test-Auth", "admin-ready");
            using HttpResponseMessage response = await client.SendAsync(ready, token);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        // Exhaust non-sidecar callers carrying eventstore:channel or matching (tenant, actor) on /tenants/events.
        foreach (string forgedHeader in new[] { "forged-channel-claim", "forged-channel-tenant" })
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                using HttpRequestMessage allowed = new(HttpMethod.Post, "/tenants/events");
                allowed.Headers.Add("X-Test-Auth", forgedHeader);
                using HttpResponseMessage response = await client.SendAsync(allowed, token);
                response.StatusCode.ShouldBe(HttpStatusCode.OK);
            }

            using HttpRequestMessage exhausted = new(HttpMethod.Post, "/tenants/events");
            exhausted.Headers.Add("X-Test-Auth", forgedHeader);
            using HttpResponseMessage rejected = await client.SendAsync(exhausted, token);
            await AssertProblemAsync(rejected, 429, "provider_rate_limited", token);
        }

        // Verified EventStoreSidecarChannel callbacks keep their isolated sliding-window budget.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using HttpRequestMessage callback = new(HttpMethod.Post, "/tenants/events");
            callback.Headers.Add("X-Test-Auth", "verified-sidecar");
            using HttpResponseMessage response = await client.SendAsync(callback, token);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task PlatformHooksPreservePerEndpointExemptionAndPriorOnRejected()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddRateLimiter(options =>
        {
            options.GlobalLimiter = System.Threading.RateLimiting.PartitionedRateLimiter.Create<HttpContext, string>(
                context => context.Request.Path == "/retired"
                    ? System.Threading.RateLimiting.RateLimitPartition.GetNoLimiter("retired")
                    : System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                        context.Request.Path.Value ?? "default",
                        static _ => new()
                        {
                            PermitLimit = 1,
                            Window = TimeSpan.FromSeconds(1),
                        }));
            options.OnRejected = static (rejection, _) =>
            {
                rejection.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                rejection.HttpContext.Response.Headers.CacheControl = "no-store";
                return ValueTask.CompletedTask;
            };
        });
        builder.Services.AddFoldersIngress(
            builder.Configuration,
            permits: 1,
            concurrency: 1,
            usePlatformIdentityQuota: static context => context.Request.Path.Value is "/actor" or "/retired",
            isPlatformExempt: static context => context.Request.Path == "/retired",
            usePriorOnRejected: static context => context.Request.Path == "/admin-ready");
        await using WebApplication app = builder.Build();
        app.UseRouting();
        app.UseFoldersIngress();
        app.MapGet("/actor", () => Results.Ok());
        app.MapPost("/retired", () => Results.NotFound());
        app.MapGet("/admin-ready", () => Results.Ok());
        app.MapGet("/ordinary", () => Results.Ok());
        await app.StartAsync(token);

        using HttpClient client = app.GetTestClient();

        // Exhaust the anonymous bucket on /ordinary first.
        using (HttpResponseMessage firstOrdinary = await client.GetAsync("/ordinary", token))
        {
            firstOrdinary.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (HttpResponseMessage rejectedOrdinary = await client.GetAsync("/ordinary", token))
        {
            await AssertProblemAsync(rejectedOrdinary, 429, "provider_rate_limited", token);
            rejectedOrdinary.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldNotBeNull().TotalSeconds.ShouldBeInRange(1d, 60d);
        }

        // /admin-ready delegates 429 rendering to the prior OnRejected handler (no-store, empty body).
        using (HttpResponseMessage adminReadyRejected = await client.GetAsync("/admin-ready", token))
        {
            adminReadyRejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
            adminReadyRejected.Headers.CacheControl?.NoStore.ShouldBeTrue();
            (await adminReadyRejected.Content.ReadAsByteArrayAsync(token)).ShouldBeEmpty();
        }

        // /actor delegates identity quota to the platform limiter and preserves its 1-second Retry-After.
        using (HttpResponseMessage actorFirst = await client.GetAsync("/actor", token))
        {
            actorFirst.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (HttpResponseMessage actorSecond = await client.GetAsync("/actor", token))
        {
            await AssertProblemAsync(actorSecond, 429, "provider_rate_limited", token);
            actorSecond.Headers.RetryAfter?.Delta.ShouldBe(TimeSpan.FromSeconds(1));
        }

        // /retired is platform-exempt and never turns into retryable 429.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            using HttpResponseMessage retired = await client.PostAsync("/retired", null, token);
            retired.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }
    }

    private static WebApplication CreateHost(int permits)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration["Folders:Ingress:TimeoutSeconds"] = "1";
        builder.Configuration["Folders:Ingress:InteractiveConcurrencyLimit"] = "1";
        builder.Services.AddFoldersIngress(builder.Configuration, permits: permits, concurrency: 1, actorClaim: "sub");
        return builder.Build();
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, int status, string code, CancellationToken token)
    {
        ((int)response.StatusCode).ShouldBe(status);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(true));
        body.RootElement.GetProperty("code").GetString().ShouldBe(code);
        body.RootElement.GetProperty("retryable").GetBoolean().ShouldBe(status != 413);
        body.RootElement.GetProperty("details").EnumerateObject().Count().ShouldBe(1);
        body.RootElement.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("redacted");
    }

    private sealed class StaticBodyDetectionFeature(bool canHaveBody) : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody { get; } = canHaveBody;
    }

    private sealed class UnendedRequestBodyStream(Task releaseTask) : Stream
    {
        private int _readCount;

        public int ReadCount => Volatile.Read(ref _readCount);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Interlocked.Increment(ref _readCount);
            releaseTask.GetAwaiter().GetResult();
            return 0;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _readCount);
            await releaseTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            return 0;
        }

        public override void Flush() => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
