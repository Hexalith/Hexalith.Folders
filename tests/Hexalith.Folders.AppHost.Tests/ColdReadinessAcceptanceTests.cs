using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Playwright;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.AppHost.Tests;

/// <summary>Verifies host-level readiness without a managed tenant or a workload issuing product commands.</summary>
/// <param name="output">Receives fixed phase names and bounded probe states.</param>
[Collection("Folder durability acceptance")]
public sealed class ColdReadinessAcceptanceTests(ITestOutputHelper output) : ReadinessAcceptanceFixture
{
    /// <inheritdoc />
    protected override bool RequiresManagedTenant => false;

    /// <summary>Checks Tenants recovery while the fresh store still lacks the EventStore writer cutover.</summary>
    [Fact(Explicit = true)]
    public async Task HostsObserveAuthorityLossAndRecoveryDuringEventStoreOutage()
    {
        Assert.True(Enabled, "Use the governed Aspire launcher for cold readiness.");
        using HttpClient ui = new(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = App.GetEndpoint("folders-ui", "http"),
        };
        using HttpResponseMessage uiAlive = await ui.GetAsync("/alive", TestContext.Current.CancellationToken).ConfigureAwait(true);
        uiAlive.StatusCode.ShouldBe(HttpStatusCode.OK);
        using HttpResponseMessage uiDenied = await ui.GetAsync("/ready", TestContext.Current.CancellationToken).ConfigureAwait(true);
        uiDenied.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        Assert.True((await uiDenied.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken).ConfigureAwait(true)).Length == 0);

        using HttpClient server = CreateFoldersClient(await ForeignTokenAsync().ConfigureAwait(true));
        using HttpClient workers = await CreateWorkersClientAsync().ConfigureAwait(true);
        await CheckHostsAsync(available: true).ConfigureAwait(true);
        await RequireUnenrolledReadinessDeniedAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        output.WriteLine("Tenants, EventStore and Memories denied readiness to a distinct proof caller.");
        await RequireForeignDenialAsync().ConfigureAwait(true);
        output.WriteLine("Foreign tenant diagnostic request denied.");
        await ResourceCommandAsync("tenants", KnownResourceCommands.StopCommand).ConfigureAwait(true);
        try
        {
            await CheckHostsAsync(available: false).ConfigureAwait(true);
        }
        finally
        {
            await ResourceCommandAsync("tenants", KnownResourceCommands.StartCommand).ConfigureAwait(true);
        }

        await CheckHostsAsync(available: true).ConfigureAwait(true);

        try
        {
            using IPlaywright playwright = await Playwright.CreateAsync().ConfigureAwait(true);
            IBrowser browser = await playwright.Chromium.LaunchAsync().ConfigureAwait(true);
            await using var lifetime = browser.ConfigureAwait(true);
            IPage session = await SignInAsync(browser).ConfigureAwait(true);
            output.WriteLine("Disposable operator signed in.");
            await RequireUiAsync(session, "Unhealthy").ConfigureAwait(true);
            output.WriteLine("Readiness phase: operator observed EventStore outage");

            await SetStoragePausedAsync(true).ConfigureAwait(true);
            try
            {
                await Task.WhenAll(CheckStorageOutageAsync(server), CheckStorageOutageAsync(workers),
                    RequireUiAsync(session, "Unhealthy")).ConfigureAwait(true);
            }
            finally
            {
                await SetStoragePausedAsync(false).ConfigureAwait(true);
            }

            await CheckHostsAsync(available: true).ConfigureAwait(true);
            output.WriteLine("State store interruption and recovery observed on both hosts.");

            var restarted = await RestartHostsAsync(() => RequireUiAsync(session, "Unhealthy", serverStopped: true)).ConfigureAwait(true);
            restarted["folders"].Before.ShouldNotBe(restarted["folders"].After);
            restarted["folders-workers"].Before.ShouldNotBe(restarted["folders-workers"].After);
            await CheckHostsAsync(available: true).ConfigureAwait(true);
            await RequireUnenrolledReadinessDeniedAsync(TestContext.Current.CancellationToken, afterRestart: true).ConfigureAwait(true);
            output.WriteLine("Second independent caller denied after replacement.");
            await RequireForeignDenialAsync().ConfigureAwait(true);
            output.WriteLine("Foreign tenant diagnostic request still denied after replacement.");
            await RequireUiAsync(session, "Unhealthy").ConfigureAwait(true);
            output.WriteLine("UI detected the stopped Server and recovered a current result from its replacement.");
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            throw new InvalidOperationException("The disposable operator session did not complete its readiness checks.");
        }

        static async Task CheckStorageOutageAsync(HttpClient client)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            using HttpRequestMessage request = new(HttpMethod.Get, "/ready");
            request.Headers.Accept.ParseAdd("application/json");
            Task<HttpResponseMessage> pending = client.SendAsync(request, deadline.Token);
            using HttpResponseMessage alive = await client.GetAsync("/alive", deadline.Token).ConfigureAwait(true);
            alive.StatusCode.ShouldBe(HttpStatusCode.OK);
            using HttpResponseMessage response = await pending.ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(deadline.Token).ConfigureAwait(true);
            Assert.True(body.GetProperty("status").GetString() == "Unhealthy");
            Assert.True(body.GetProperty("freshness").GetProperty("state_store").GetString() is "unavailable" or "timeout");
            body.GetProperty("reasons").EnumerateArray().Any(static item =>
                item.GetString() is "state_store_unavailable" or "state_store_timeout").ShouldBeTrue();
        }

        async Task CheckHostsAsync(bool available)
        {
            await Task.WhenAll(CheckAsync(server, "folders"), CheckAsync(workers, "folders-workers")).ConfigureAwait(true);

            async Task CheckAsync(HttpClient client, string resource)
            {
                CancellationToken token = TestContext.Current.CancellationToken;
                using HttpClient anonymous = App.CreateHttpClient(resource, "http");
                using HttpResponseMessage denied = await anonymous.GetAsync("/ready", token).ConfigureAwait(true);
                denied.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
                using HttpResponseMessage alive = await anonymous.GetAsync("/alive", token).ConfigureAwait(true);
                alive.StatusCode.ShouldBe(HttpStatusCode.OK);

                // Sidecar health precedes route-catalog commit and first service discovery.
                // Require a real observation of the requested state within the startup budget.
                using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(60));
                JsonElement body;
                JsonElement freshness;
                string? previous = null;
                while (true)
                {
                    using HttpRequestMessage request = new(HttpMethod.Get, "/ready");
                    request.Headers.Accept.ParseAdd("application/json");
                    using HttpResponseMessage response = await client.SendAsync(request, deadline.Token).ConfigureAwait(true);
                    Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.ServiceUnavailable);
                    body = await response.Content.ReadFromJsonAsync<JsonElement>(deadline.Token).ConfigureAwait(true);
                    freshness = body.GetProperty("freshness");
                    string State(string name) => freshness.TryGetProperty(name, out JsonElement entry)
                        && entry.GetString() is "current" or "unavailable" or "timeout" or "invalid" or "degraded"
                        ? entry.GetString()! : "unknown";
                    string summary = $"{resource} sidecar={State("dapr_sidecar")} store={State("state_store")} catalog={State("catalog")} gateway={State("eventstore")} tenants={State("tenants")} memories={State("memories")}";
                    if (summary != previous)
                    {
                        output.WriteLine(summary);
                        previous = summary;
                    }

                    // On the fresh store, EventStore requires an administrator's v2 writer cutover.
                    // A real critical outage must dominate both missing and degraded observations.
                    if (response.StatusCode == HttpStatusCode.ServiceUnavailable
                        && State("state_store") == "current" && State("dapr_sidecar") == "current"
                        && State("eventstore") == "unavailable" && State("catalog") == "current"
                        && (resource != "folders" || State("memories") == "current")
                        && (available
                        ? State("tenants") == "current" : State("tenants") is "unavailable" or "timeout"))
                    {
                        break;
                    }

                    await Task.Delay(TimeSpan.FromSeconds(1), deadline.Token).ConfigureAwait(true);
                }

                Assert.True(body.GetProperty("status").GetString() == "Unhealthy");
                foreach (string dependency in new[] { "dapr_sidecar", "state_store", "catalog" })
                {
                    Assert.True(freshness.GetProperty(dependency).GetString() == "current", dependency);
                }

                Assert.True(freshness.GetProperty("projection").GetString() == "missing");
                Assert.True(freshness.GetProperty("provider").GetString() == "missing");
                string? authority = freshness.GetProperty("tenants").GetString();
                Assert.True(available ? authority == "current" : authority is "unavailable" or "timeout");
                string?[] reasons = [.. body.GetProperty("reasons").EnumerateArray().Select(static item => item.GetString())];
                if (resource == "folders")
                {
                    Assert.True(freshness.GetProperty("memories").GetString() == "current");
                    reasons.Any(static reason => reason?.StartsWith("memories_", StringComparison.Ordinal) == true).ShouldBeFalse();
                }
                else
                {
                    Assert.False(freshness.TryGetProperty("memories", out _));
                    reasons.Any(static reason => reason?.StartsWith("memories_", StringComparison.Ordinal) == true).ShouldBeFalse();
                }

                Assert.True(reasons.Contains("eventstore_unavailable", StringComparer.Ordinal));
                Assert.True(reasons.Contains("projection_missing", StringComparer.Ordinal));
                Assert.True(reasons.Contains("provider_missing", StringComparer.Ordinal));
                reasons.Any(static reason => reason is "tenants_unavailable" or "tenants_timeout").ShouldBe(!available);
            }

            output.WriteLine(available ? "Readiness phase: Tenants current" : "Readiness phase: Tenants unavailable");
        }
    }
}
