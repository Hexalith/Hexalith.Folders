using System.Net;
using System.Text.Json;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Playwright;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.AppHost.Tests;

/// <summary>Uses the disposable topology's actual service IDs and a broker independent of the store.</summary>
public class ReadinessAcceptanceFixture : FolderDurabilityAcceptanceFixture
{
    /// <summary>Bounds the period without delivery before the prior observation must expire.</summary>
    internal const int ObservationLifetimeSeconds = 20;

    /// <inheritdoc />
    protected override bool UseSeparateBroker => true;

    /// <inheritdoc />
    protected override IEnumerable<string> AdditionalIdentityPermissions =>
        ["tenant-context-and-ops-console-diagnostic-read"];

    /// <summary>Rejects a foreign bearer attempting to select the fixture tenant via a header.</summary>
    internal async Task RequireForeignDenialAsync()
    {
        using HttpClient foreign = CreateFoldersClient(await ForeignTokenAsync().ConfigureAwait(true));
        foreign.DefaultRequestHeaders.Add("X-Hexalith-Tenant-Id", TenantId);
        using HttpResponseMessage denied = await foreign.GetAsync("/api/v1/ops-console/readiness-diagnostics", TestContext.Current.CancellationToken).ConfigureAwait(true);
        denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        await RequireNoDetailAsync(denied).ConfigureAwait(true);
    }

    /// <summary>Verifies denied probes disclose no tenant or dependency details.</summary>
    internal async Task RequireNoDetailAsync(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        bool hasDetail = body.Contains(TenantId, StringComparison.Ordinal)
            || body.Contains("projection_", StringComparison.Ordinal)
            || body.Contains("freshness", StringComparison.OrdinalIgnoreCase);
        hasDetail.ShouldBeFalse();
    }

    /// <summary>Obtains a real session through the disposable OIDC issuer.</summary>
    internal async Task<IPage> SignInAsync(IBrowser browser)
    {
        Uri console = App.GetEndpoint("folders-ui", "http");
        Uri authority = App.GetEndpoint("security", "http");
        Assert.True(console.IsLoopback && authority.IsLoopback);
        IPage page = await browser.NewPageAsync().ConfigureAwait(true);
        await page.GotoAsync(console.AbsoluteUri).ConfigureAwait(true);
        await page.Locator("#username").WaitForAsync().ConfigureAwait(true);
        Assert.True(new Uri(page.Url).GetLeftPart(UriPartial.Authority) == authority.GetLeftPart(UriPartial.Authority));
        await page.Locator("#username").FillAsync("tenant-a-user").ConfigureAwait(true);
        await page.Locator("#password").FillAsync("tenant-a-pass").ConfigureAwait(true);
        await page.Locator("#kc-login").ClickAsync().ConfigureAwait(true);
        await page.WaitForURLAsync(console.AbsoluteUri + "**").ConfigureAwait(true);
        return page;
    }

    /// <summary>Requires a fresh Server result through the authenticated UI session.</summary>
    internal async Task RequireUiAsync(IPage page, string expected, bool serverStopped = false)
    {
        Uri readiness = new(App.GetEndpoint("folders-ui", "http"), "/ready");
        IAPIResponse response = await page.APIRequest.GetAsync(readiness.AbsoluteUri, new()
        {
            Headers = new Dictionary<string, string> { ["Accept"] = "application/json" },
            MaxRedirects = 0,
            Timeout = 15000,
        }).ConfigureAwait(true);
        response.Status.ShouldBe(expected == "Unhealthy" ? 503 : 200);
        using JsonDocument document = JsonDocument.Parse(await response.BodyAsync().ConfigureAwait(true));
        JsonElement body = document.RootElement;
        Assert.True(body.GetProperty("status").GetString() == expected);
        JsonElement freshness = body.GetProperty("freshness");
        Assert.True(freshness.EnumerateObject().Single().Name == "server");
        string? observation = freshness.GetProperty("server").GetString();
        string?[] reasons = [.. body.GetProperty("reasons").EnumerateArray().Select(static reason => reason.GetString())];
        if (serverStopped)
        {
            // The Aspire proxy may return an error response or time out while the process is down.
            // Neither may repeat the last current Server observation, even if both statuses are 503.
            Assert.True(observation is "invalid" or "unavailable" or "timeout");
            Assert.True(reasons.Length == 1 && reasons[0] == "server_" + observation);
        }
        else
        {
            Assert.True(observation == "current");
            Assert.True(expected == "Healthy" ? reasons.Length == 0
                : reasons.Length == 1 && reasons[0] == "server_" + expected.ToLowerInvariant());
        }
        using HttpClient anonymous = App.CreateHttpClient("folders-ui", "http");
        using HttpResponseMessage alive = await anonymous.GetAsync("/alive", TestContext.Current.CancellationToken).ConfigureAwait(true);
        alive.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    /// <inheritdoc />
    protected override void ConfigureAdditionalHostEnvironment(IDistributedApplicationTestingBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        foreach (ProjectResource host in builder.Resources.OfType<ProjectResource>()
            .Where(project => project.Name is "folders" or "folders-workers" or "folders-workers-replica"))
        {
            builder.CreateResourceBuilder(host)
                .WithEnvironment("Folders__Readiness__TenantsAppId", AppId("tenants"))
                .WithEnvironment("Folders__Readiness__EventStoreAppId", AppId("eventstore"))
                .WithEnvironment("Folders__Readiness__MemoriesAppId", AppId("memories"))
                .WithEnvironment("Folders__Readiness__ObservationLifetimeSeconds",
                    ObservationLifetimeSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
