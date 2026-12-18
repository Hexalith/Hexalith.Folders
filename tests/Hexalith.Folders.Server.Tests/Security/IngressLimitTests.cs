using System.Net;
using System.Security.Claims;
using System.Text.Json;

using Hexalith.Folders.Ingress;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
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
}
