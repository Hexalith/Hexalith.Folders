using System.Net;
using System.Security.Claims;
using System.Text.Json;

using Hexalith.Folders.UI.Configuration;
using Hexalith.Folders.UI.Infrastructure;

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
        WebApplicationBuilder serverBuilder = WebApplication.CreateBuilder();
        serverBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication server = serverBuilder.Build();
        server.MapGet("/ready", async (HttpContext context) =>
        {
            if (context.Request.Headers.Authorization != $"Bearer {testToken}" || context.Request.Headers.Cookie.Count != 0)
            {
                return Results.Unauthorized();
            }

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
        timeoutBody.RootElement.GetProperty("freshness").GetProperty("server").GetString().ShouldBe("timeout");

        client.DefaultRequestHeaders.Accept.Clear();
        using HttpResponseMessage recovered = await client.GetAsync("/ready", cancellation);
        recovered.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await recovered.Content.ReadAsStringAsync(cancellation)).ShouldBe("Healthy");
        observations.ShouldBe(8);
        await ui.StopAsync(cancellation);
        await server.StopAsync(cancellation);
    }
}
