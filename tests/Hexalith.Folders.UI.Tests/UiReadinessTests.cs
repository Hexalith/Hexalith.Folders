using System.Net;
using System.Security.Claims;
using System.Text.Json;

using Hexalith.Folders.UI.Configuration;
using Hexalith.Folders.UI.Infrastructure;
using Hexalith.FrontComposer.Shell.Services.Auth;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.UI.Tests;

/// <summary>Exercises the UI probe over Kestrel with the production session and bearer transport.</summary>
public sealed class UiReadinessTests
{
    /// <summary>Verifies session admission, bounded responses, timeouts and recovery without affecting process liveness.</summary>
    [Fact]
    public async Task ReadinessRequiresAnOperatorAndFollowsTheProtectedServer()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        const string testToken = "synthetic-operator";
        int observations = 0;
        int redirects = 0;
        bool sawNoCacheHeader = true;
        WebApplicationBuilder serverBuilder = WebApplication.CreateBuilder();
        serverBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication server = serverBuilder.Build();
        server.MapGet("/ready", async (HttpContext context) =>
        {
            if (context.Request.Headers.Authorization != $"Bearer {testToken}" || context.Request.Headers.Cookie.Count != 0)
            {
                return Results.Unauthorized();
            }

            string cacheControl = context.Request.Headers.CacheControl.ToString();
            sawNoCacheHeader &= cacheControl.Contains("no-cache", StringComparison.OrdinalIgnoreCase)
                && cacheControl.Contains("no-store", StringComparison.OrdinalIgnoreCase);

            int observation = Interlocked.Increment(ref observations);
            if (observation == 5)
            {
                context.Response.Headers.Age = "0";
            }
            if (observation == 7)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted).ConfigureAwait(false);
            }

            return observation switch
            {
                1 => Results.Text("Degraded"),
                2 => Results.Text("Unhealthy", statusCode: 503),
                3 => Results.Redirect("/unexpected"),
                4 => Results.Text("Healthy-secret-sentinel"),
                6 => Results.Unauthorized(),
                8 => Results.Problem(title: "Session rejected with a detailed RFC 7807 payload exceeding thirty-two bytes.", statusCode: 401),
                9 => Results.Problem(title: "Forbidden with a detailed RFC 7807 payload exceeding thirty-two bytes.", statusCode: 403),
                10 => Results.Text("<html><body>This unexpected redirect or HTML error page is longer than 32 bytes.</body></html>", "text/html", statusCode: 302),
                11 => Results.Json(new { status = "Healthy", detail = "oversized-json-body-over-32-bytes" }),
                12 => Results.Text("Unhealthy", statusCode: 200),
                13 => Results.Text("Healthy", statusCode: 503),
                14 => Results.Text(new string('H', 64), "text/plain", statusCode: 200),
                _ => Results.Text("Healthy"),
            };
        });
        server.MapGet("/unexpected", () =>
        {
            Interlocked.Increment(ref redirects);
            return Results.Text("Healthy");
        });
        await server.StartAsync(cancellation);

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration[FoldersAuthenticationOptions.SectionName + ":Authority"] = "https://issuer.invalid";
        builder.Configuration["Folders:Client:BaseAddress"] = server.Urls.Single();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddFoldersUiHost();
        builder.Services.AddHttpClient(nameof(ServerReadinessCheck), client => client.Timeout = TimeSpan.FromSeconds(1));
        await using WebApplication ui = builder.Build();
        ui.UseUiPipeline();
        await ui.StartAsync(cancellation);
        using HttpClient client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = new Uri(ui.Urls.Single(), UriKind.Absolute),
        };
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        using HttpResponseMessage anonymous = await client.GetAsync("/ready", cancellation);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        anonymous.Headers.Location.ShouldBeNull();
        using HttpResponseMessage alive = await client.GetAsync("/alive", cancellation);
        alive.StatusCode.ShouldBe(HttpStatusCode.OK);
        observations.ShouldBe(0);

        CookieAuthenticationOptions cookies = ui.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        ClaimsPrincipal principal = new(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "operator")], CookieAuthenticationDefaults.AuthenticationScheme));
        AuthenticationProperties properties = new();
        AuthenticationTicket session = new(principal, properties, CookieAuthenticationDefaults.AuthenticationScheme);
        string SessionCookie() => $"{cookies.Cookie.Name}={cookies.TicketDataFormat.Protect(session)}";
        client.DefaultRequestHeaders.Add("Cookie", SessionCookie());
        using HttpResponseMessage missingToken = await client.GetAsync("/ready", cancellation);
        missingToken.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        observations.ShouldBe(0);

        properties.StoreTokens([new AuthenticationToken { Name = "access_token", Value = testToken }]);
        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.Add("Cookie", SessionCookie());

        // Non-GET probes must be refused without invoking Server readiness.
        using HttpResponseMessage postNotAllowed = await client.PostAsync("/ready", content: null, cancellation);
        postNotAllowed.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
        observations.ShouldBe(0);

        foreach ((string reason, string freshness) in new[]
        {
            ("server_degraded", "current"),
            ("server_unhealthy", "current"),
            ("server_invalid", "invalid"),
            ("server_invalid", "invalid"),
            ("server_invalid", "invalid"),
        })
        {
            using HttpResponseMessage response = await client.GetAsync("/ready", cancellation);
            response.StatusCode.ShouldBe(reason == "server_degraded" ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable);
            byte[] body = await response.Content.ReadAsByteArrayAsync(cancellation);
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            root.GetProperty("status").GetString().ShouldBe(reason == "server_degraded" ? "Degraded" : "Unhealthy");
            root.GetProperty("reasons").EnumerateArray().Single().GetString().ShouldBe(reason);
            root.GetProperty("freshness").GetProperty("server").GetString().ShouldBe(freshness);
            root.EnumerateObject().Count().ShouldBe(3);
        }

        redirects.ShouldBe(0);
        using HttpResponseMessage denied = await client.GetAsync("/ready", cancellation);
        denied.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await denied.Content.ReadAsByteArrayAsync(cancellation)).Length.ShouldBe(0);

        Task<HttpResponseMessage> stalled = client.GetAsync("/ready", cancellation);
        using HttpResponseMessage independent = await client.GetAsync("/alive", cancellation);
        independent.StatusCode.ShouldBe(HttpStatusCode.OK);
        using HttpResponseMessage timeout = await stalled.ConfigureAwait(true);
        timeout.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        using JsonDocument timeoutBody = JsonDocument.Parse(await timeout.Content.ReadAsByteArrayAsync(cancellation));
        timeoutBody.RootElement.GetProperty("status").GetString().ShouldBe("Unhealthy");
        timeoutBody.RootElement.GetProperty("reasons").EnumerateArray().Single().GetString().ShouldBe("server_timeout");
        timeoutBody.RootElement.GetProperty("freshness").GetProperty("server").GetString().ShouldBe("timeout");

        // Oversized (>32-byte) 401 and 403 ProblemDetails bodies must still map to HTTP 401 empty body, not 503.
        foreach (int expectedDenial in new[] { 8, 9 })
        {
            using HttpResponseMessage largeDenied = await client.GetAsync("/ready", cancellation);
            largeDenied.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, $"observation {expectedDenial}");
            (await largeDenied.Content.ReadAsByteArrayAsync(cancellation)).Length.ShouldBe(0);
        }

        // Oversized 302, wrong Content-Type (JSON), status/body mismatches, and >32-byte text/plain must map to server_invalid.
        for (int invalidObservation = 10; invalidObservation <= 14; invalidObservation++)
        {
            using HttpResponseMessage invalid = await client.GetAsync("/ready", cancellation);
            invalid.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, $"observation {invalidObservation}");
            using JsonDocument doc = JsonDocument.Parse(await invalid.Content.ReadAsByteArrayAsync(cancellation));
            doc.RootElement.GetProperty("status").GetString().ShouldBe("Unhealthy");
            doc.RootElement.GetProperty("reasons").EnumerateArray().Single().GetString().ShouldBe("server_invalid");
            doc.RootElement.GetProperty("freshness").GetProperty("server").GetString().ShouldBe("invalid");
        }

        client.DefaultRequestHeaders.Accept.Clear();
        using HttpResponseMessage recovered = await client.GetAsync("/ready", cancellation);
        recovered.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await recovered.Content.ReadAsStringAsync(cancellation)).ShouldBe("Healthy");
        observations.ShouldBe(15);
        sawNoCacheHeader.ShouldBeTrue();

        // Stopping Server must produce server_unavailable without leaking details while UI /alive remains 200.
        await server.StopAsync(cancellation);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        using HttpResponseMessage unavailable = await client.GetAsync("/ready", cancellation);
        unavailable.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        using JsonDocument unavailableDoc = JsonDocument.Parse(await unavailable.Content.ReadAsByteArrayAsync(cancellation));
        unavailableDoc.RootElement.GetProperty("status").GetString().ShouldBe("Unhealthy");
        unavailableDoc.RootElement.GetProperty("reasons").EnumerateArray().Single().GetString().ShouldBe("server_unavailable");
        unavailableDoc.RootElement.GetProperty("freshness").GetProperty("server").GetString().ShouldBe("unavailable");
        using HttpResponseMessage stillAlive = await client.GetAsync("/alive", cancellation);
        stillAlive.StatusCode.ShouldBe(HttpStatusCode.OK);
        await ui.StopAsync(cancellation);
    }

    /// <summary>Rejects missing, malformed, non-HTTPS remote, and credential-bearing Server base addresses without sending bearer tokens.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("not-a-valid-uri")]
    [InlineData("http://remote.invalid")]
    [InlineData("https://user:pass@localhost:8443")]
    public async Task ReadinessRejectsUnsafeOrMissingServerBaseAddress(string? baseAddress)
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration[FoldersAuthenticationOptions.SectionName + ":Authority"] = "https://issuer.invalid";
        if (baseAddress is not null)
        {
            builder.Configuration["Folders:Client:BaseAddress"] = baseAddress;
        }

        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddFoldersUiHost();
        await using WebApplication ui = builder.Build();
        ui.UseUiPipeline();
        await ui.StartAsync(cancellation);
        try
        {
            // Missing session token must return 401 BEFORE BaseAddress is inspected even when BaseAddress is missing/malformed.
            CookieAuthenticationOptions cookies = ui.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                .Get(CookieAuthenticationDefaults.AuthenticationScheme);
            ClaimsPrincipal principal = new(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, "operator")], CookieAuthenticationDefaults.AuthenticationScheme));
            AuthenticationTicket noTokenTicket = new(principal, new AuthenticationProperties(), CookieAuthenticationDefaults.AuthenticationScheme);
            using (HttpClient noTokenClient = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            {
                BaseAddress = new Uri(ui.Urls.Single(), UriKind.Absolute),
            })
            {
                noTokenClient.DefaultRequestHeaders.Add("Cookie", $"{cookies.Cookie.Name}={cookies.TicketDataFormat.Protect(noTokenTicket)}");
                using HttpResponseMessage denied = await noTokenClient.GetAsync("/ready", cancellation);
                denied.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            }

            using HttpClient client = CreateAuthenticatedClient(ui, "synthetic-operator-secret");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            using HttpResponseMessage response = await client.GetAsync("/ready", cancellation);
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            string raw = await response.Content.ReadAsStringAsync(cancellation);
            raw.ShouldNotContain("synthetic-operator-secret");
            raw.ShouldNotContain("pass");
            using JsonDocument doc = JsonDocument.Parse(raw);
            doc.RootElement.GetProperty("status").GetString().ShouldBe("Unhealthy");
            doc.RootElement.GetProperty("reasons").EnumerateArray().Single().GetString().ShouldBe("server_unavailable");
            doc.RootElement.GetProperty("freshness").GetProperty("server").GetString().ShouldBe("unavailable");
        }
        finally
        {
            await ui.StopAsync(cancellation);
        }
    }

    /// <summary>Rejects UserInfo on a live listening loopback Server before any HTTP request or bearer token is sent.</summary>
    [Fact]
    public async Task ReadinessRejectsUserInfoAgainstLiveListeningLoopbackServerWithoutSendingBytes()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        int observations = 0;
        WebApplicationBuilder serverBuilder = WebApplication.CreateBuilder();
        serverBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication server = serverBuilder.Build();
        server.MapGet("/ready", () =>
        {
            Interlocked.Increment(ref observations);
            return Results.Text("Healthy");
        });
        await server.StartAsync(cancellation);

        Uri listeningUri = new(server.Urls.Single(), UriKind.Absolute);
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration[FoldersAuthenticationOptions.SectionName + ":Authority"] = "https://issuer.invalid";
        builder.Configuration["Folders:Client:BaseAddress"] = $"http://user:pass@127.0.0.1:{listeningUri.Port}/";
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddFoldersUiHost();
        await using WebApplication ui = builder.Build();
        ui.UseUiPipeline();
        await ui.StartAsync(cancellation);
        try
        {
            using HttpClient client = CreateAuthenticatedClient(ui, "synthetic-operator-secret");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            using HttpResponseMessage response = await client.GetAsync("/ready", cancellation);
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            observations.ShouldBe(0);
        }
        finally
        {
            await ui.StopAsync(cancellation);
            await server.StopAsync(cancellation);
        }
    }

    /// <summary>Preserves BaseAddress path prefixes when probing Server readiness and reports dependency_unavailable on secondary check failure.</summary>
    [Fact]
    public async Task ReadinessPreservesBaseAddressPathPrefixAndReportsSecondaryCheckFailure()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        int rootCalls = 0;
        int prefixedCalls = 0;
        WebApplicationBuilder serverBuilder = WebApplication.CreateBuilder();
        serverBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication server = serverBuilder.Build();
        server.MapGet("/ready", () =>
        {
            Interlocked.Increment(ref rootCalls);
            return Results.Text("Healthy");
        });
        server.MapGet("/folders-api/ready", () =>
        {
            Interlocked.Increment(ref prefixedCalls);
            return Results.Text("Healthy");
        });
        await server.StartAsync(cancellation);

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration[FoldersAuthenticationOptions.SectionName + ":Authority"] = "https://issuer.invalid";
        builder.Configuration["Folders:Client:BaseAddress"] = server.Urls.Single() + "/folders-api";
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddFoldersUiHost();
        builder.Services.AddHealthChecks().AddCheck(
            "secondary-failing-check",
            () => Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy("secondary"),
            tags: [new Hexalith.Commons.ServiceDefaults.HexalithServiceDefaultsOptions().ReadinessTag]);
        await using WebApplication ui = builder.Build();
        ui.UseUiPipeline();
        await ui.StartAsync(cancellation);
        try
        {
            using HttpClient client = CreateAuthenticatedClient(ui, "synthetic-operator");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            using HttpResponseMessage response = await client.GetAsync("/ready", cancellation);
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
            doc.RootElement.GetProperty("status").GetString().ShouldBe("Unhealthy");
            doc.RootElement.GetProperty("reasons").EnumerateArray().Select(static e => e.GetString()).ShouldContain("dependency_unavailable");
            prefixedCalls.ShouldBe(1);
            rootCalls.ShouldBe(0);
        }
        finally
        {
            await ui.StopAsync(cancellation);
            await server.StopAsync(cancellation);
        }
    }

    /// <summary>Bounds concurrent UI readiness probes to eight in flight and frees slots on cancellation.</summary>
    [Fact]
    public async Task ReadinessBoundsConcurrencyAndPropagatesCallerCancellation()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        const string testToken = "synthetic-operator";
        TaskCompletionSource eightReached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource firstAborted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource ninthEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int entered = 0;

        WebApplicationBuilder serverBuilder = WebApplication.CreateBuilder();
        serverBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication server = serverBuilder.Build();
        server.MapGet("/ready", async (HttpContext context) =>
        {
            int count = Interlocked.Increment(ref entered);
            if (count == 8)
            {
                eightReached.TrySetResult();
            }
            else if (count == 9)
            {
                ninthEntered.TrySetResult();
            }

            try
            {
                await release.Task.WaitAsync(context.RequestAborted).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                firstAborted.TrySetResult();
                throw;
            }

            return Results.Text("Healthy");
        });
        await server.StartAsync(cancellation);

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration[FoldersAuthenticationOptions.SectionName + ":Authority"] = "https://issuer.invalid";
        builder.Configuration["Folders:Client:BaseAddress"] = server.Urls.Single();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddFoldersUiHost();
        builder.Services.AddHttpClient(nameof(ServerReadinessCheck), client => client.Timeout = TimeSpan.FromSeconds(15));
        await using WebApplication ui = builder.Build();
        ui.UseUiPipeline();
        await ui.StartAsync(cancellation);

        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        using HttpClient client = CreateAuthenticatedClient(ui, testToken);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        using CancellationTokenSource first = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        Task<HttpResponseMessage> cancelled = client.GetAsync("/ready", first.Token);
        Task<HttpResponseMessage>[] others = [.. Enumerable.Range(0, 7).Select(_ => client.GetAsync("/ready", deadline.Token))];
        try
        {
            await eightReached.Task.WaitAsync(deadline.Token).ConfigureAwait(true);
            using HttpResponseMessage busy = await client.GetAsync("/ready", deadline.Token).ConfigureAwait(true);
            busy.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            busy.Headers.CacheControl?.NoStore.ShouldBeTrue();
            using JsonDocument busyDoc = JsonDocument.Parse(await busy.Content.ReadAsByteArrayAsync(deadline.Token).ConfigureAwait(true));
            busyDoc.RootElement.GetProperty("status").GetString().ShouldBe("Unhealthy");
            busyDoc.RootElement.GetProperty("reasons").EnumerateArray().Single().GetString().ShouldBe("probe_busy");

            await first.CancelAsync().ConfigureAwait(true);
            await Should.ThrowAsync<OperationCanceledException>(cancelled).ConfigureAwait(true);
            await firstAborted.Task.WaitAsync(deadline.Token).ConfigureAwait(true);

            Task<HttpResponseMessage>? replacement = null;
            while (replacement is null)
            {
                Task<HttpResponseMessage> attempt = client.GetAsync("/ready", deadline.Token);
                Task completed = await Task.WhenAny(ninthEntered.Task, attempt).ConfigureAwait(true);
                if (ReferenceEquals(completed, ninthEntered.Task))
                {
                    replacement = attempt;
                    break;
                }

                using HttpResponseMessage stillBusy = await attempt.ConfigureAwait(true);
                stillBusy.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
                await Task.Delay(10, deadline.Token).ConfigureAwait(true);
            }

            try
            {
                await ninthEntered.Task.WaitAsync(deadline.Token).ConfigureAwait(true);
            }
            finally
            {
                release.TrySetResult();
                using HttpResponseMessage resumed = await replacement.ConfigureAwait(true);
                resumed.StatusCode.ShouldBe(HttpStatusCode.OK);
            }
        }
        finally
        {
            release.TrySetResult();
            foreach (HttpResponseMessage response in await Task.WhenAll(others).ConfigureAwait(true))
            {
                response.Dispose();
            }

            await ui.StopAsync(cancellation);
            await server.StopAsync(cancellation);
        }

        Volatile.Read(ref entered).ShouldBe(9);
    }

    /// <summary>Bounds body download under ResponseHeadersRead so a stalled body after flushed 200 headers yields server_timeout.</summary>
    [Fact]
    public async Task ReadinessTimesOutWhenServerFlushesHeadersAndStallsBody()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        WebApplicationBuilder serverBuilder = WebApplication.CreateBuilder();
        serverBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication server = serverBuilder.Build();
        server.MapGet("/ready", async (HttpContext context) =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.StartAsync(context.RequestAborted).ConfigureAwait(false);
            await context.Response.Body.WriteAsync("Hea"u8.ToArray(), context.RequestAborted).ConfigureAwait(false);
            await context.Response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
            await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted).ConfigureAwait(false);
        });
        await server.StartAsync(cancellation);

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration[FoldersAuthenticationOptions.SectionName + ":Authority"] = "https://issuer.invalid";
        builder.Configuration["Folders:Client:BaseAddress"] = server.Urls.Single();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddFoldersUiHost();
        builder.Services.AddHttpClient(nameof(ServerReadinessCheck), client => client.Timeout = TimeSpan.FromSeconds(1));
        await using WebApplication ui = builder.Build();
        ui.UseUiPipeline();
        await ui.StartAsync(cancellation);
        try
        {
            using HttpClient client = CreateAuthenticatedClient(ui, "synthetic-operator");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            using CancellationTokenSource guard = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            guard.CancelAfter(TimeSpan.FromSeconds(10));
            using HttpResponseMessage response = await client.GetAsync("/ready", guard.Token).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(guard.Token).ConfigureAwait(true));
            doc.RootElement.GetProperty("status").GetString().ShouldBe("Unhealthy");
            doc.RootElement.GetProperty("reasons").EnumerateArray().Single().GetString().ShouldBe("server_timeout");
            doc.RootElement.GetProperty("freshness").GetProperty("server").GetString().ShouldBe("timeout");
        }
        finally
        {
            await ui.StopAsync(cancellation);
            await server.StopAsync(cancellation);
        }
    }

    /// <summary>Verifies FrontComposer session-store tokens drive readiness and fail closed once revoked.</summary>
    [Fact]
    public async Task ReadinessRelaysFrontComposerTokenSessionAndFailsClosedWhenSessionRevoked()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        const string sessionToken = "frontcomposer-session-operator-token";
        const string staleCookieToken = "stale-cookie-token-must-not-be-used";
        const string sessionId = "readiness-session-11-11";
        int observations = 0;

        WebApplicationBuilder serverBuilder = WebApplication.CreateBuilder();
        serverBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication server = serverBuilder.Build();
        server.MapGet("/ready", (HttpContext context) =>
        {
            Interlocked.Increment(ref observations);
            return context.Request.Headers.Authorization == $"Bearer {sessionToken}"
                ? Results.Text("Healthy")
                : Results.Unauthorized();
        });
        await server.StartAsync(cancellation);

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration[FoldersAuthenticationOptions.SectionName + ":Authority"] = "https://issuer.invalid";
        builder.Configuration["Folders:Client:BaseAddress"] = server.Urls.Single();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddFoldersUiHost();
        await using WebApplication ui = builder.Build();
        ui.UseUiPipeline();
        await ui.StartAsync(cancellation);

        try
        {
            FrontComposerUserTokenStore tokenStore = ui.Services.GetRequiredService<FrontComposerUserTokenStore>();
            FrontComposerTokenSession tokenSession = new(sessionId, "operator-sub", "tenant-a");
            tokenStore.Set(tokenSession, sessionToken, DateTimeOffset.UtcNow.AddMinutes(10));

            CookieAuthenticationOptions cookies = ui.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                .Get(CookieAuthenticationDefaults.AuthenticationScheme);
            ClaimsPrincipal principal = new(new ClaimsIdentity(
            [
                new Claim("tenant_id", "tenant-a"),
                new Claim("sub", "operator-sub"),
                new Claim(FrontComposerTokenSession.ClaimType, sessionId),
            ],
            CookieAuthenticationDefaults.AuthenticationScheme));
            AuthenticationProperties properties = new();
            // Even if a stale cookie access_token is present, FrontComposerUserTokenStore must remain authoritative.
            properties.StoreTokens([new AuthenticationToken { Name = "access_token", Value = staleCookieToken }]);
            AuthenticationTicket ticket = new(principal, properties, CookieAuthenticationDefaults.AuthenticationScheme);

            using HttpClient client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            {
                BaseAddress = new Uri(ui.Urls.Single(), UriKind.Absolute),
            };
            client.DefaultRequestHeaders.Add("Cookie", $"{cookies.Cookie.Name}={cookies.TicketDataFormat.Protect(ticket)}");

            using HttpResponseMessage healthy = await client.GetAsync("/ready", cancellation);
            healthy.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await healthy.Content.ReadAsStringAsync(cancellation)).ShouldBe("Healthy");
            observations.ShouldBe(1);

            tokenStore.Remove(tokenSession);
            using HttpResponseMessage revoked = await client.GetAsync("/ready", cancellation);
            revoked.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await revoked.Content.ReadAsByteArrayAsync(cancellation)).Length.ShouldBe(0);
            observations.ShouldBe(1);
        }
        finally
        {
            await ui.StopAsync(cancellation);
            await server.StopAsync(cancellation);
        }
    }

    private static HttpClient CreateAuthenticatedClient(WebApplication ui, string accessToken)
    {
        CookieAuthenticationOptions cookies = ui.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        ClaimsPrincipal principal = new(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "operator")], CookieAuthenticationDefaults.AuthenticationScheme));
        AuthenticationProperties properties = new();
        properties.StoreTokens([new AuthenticationToken { Name = "access_token", Value = accessToken }]);
        AuthenticationTicket session = new(principal, properties, CookieAuthenticationDefaults.AuthenticationScheme);
        HttpClient client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = new Uri(ui.Urls.Single(), UriKind.Absolute),
        };
        client.DefaultRequestHeaders.Add("Cookie", $"{cookies.Cookie.Name}={cookies.TicketDataFormat.Protect(session)}");
        return client;
    }
}
