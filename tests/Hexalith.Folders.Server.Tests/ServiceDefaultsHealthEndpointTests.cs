using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

using Hexalith.Commons.ServiceDefaults;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.Folders.Readiness;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.Server.Tests;

public sealed class ServiceDefaultsHealthEndpointTests
{
    private static readonly ReadinessSnapshotState Current = new(ObservationState.Current, ObservationState.Current,
        ObservationState.Current, ObservationState.Current, ObservationState.Current, false, ObservationState.Current);

    [Fact]
    public async Task ReadinessCheckShouldReportHealthyWhenSnapshotsStayInsideC2Budget()
    {
        HealthCheckResult result = await CheckAsync(Current with
        {
            ExcessLag = false,
        }).ConfigureAwait(true);

        result.Status.ShouldBe(HealthStatus.Healthy);
        result.Description.ShouldBe("ready");
        result.Data[MonitoredSnapshotReadinessCheck.DaprSidecarSnapshot].ShouldBe(true);
        result.Data[MonitoredSnapshotReadinessCheck.TenantsAvailabilitySnapshot].ShouldBe(false);
        result.Data[MonitoredSnapshotReadinessCheck.ProjectionLagSnapshot].ShouldBe(true);
    }

    [Fact]
    public async Task ReadinessCheckShouldReportDegradedButServingWhenProjectionLagExceedsC2Budget()
    {
        MonitoredSnapshotReadinessCheck.C2ProjectionLagBudgetMilliseconds.ShouldBe(1000);
        HealthCheckResult result = await CheckAsync(Current with
        {
            ExcessLag = true,
        }).ConfigureAwait(true);

        result.Status.ShouldBe(HealthStatus.Degraded);
        result.Description.ShouldBe(MonitoredSnapshotReadinessCheck.DegradedButServingDescription);
        result.Data[MonitoredSnapshotReadinessCheck.DaprSidecarSnapshot].ShouldBe(true);
        result.Data[MonitoredSnapshotReadinessCheck.TenantsAvailabilitySnapshot].ShouldBe(false);
        result.Data[MonitoredSnapshotReadinessCheck.ProjectionLagSnapshot].ShouldBe(false);
    }

    [Fact]
    public async Task ReadinessCheckShouldReportDegradedButServingWhenTenantsAvailabilityIsDegraded()
    {
        HealthCheckResult result = await CheckAsync(Current with
        {
            Tenants = ObservationState.Degraded,
        }).ConfigureAwait(true);

        result.Status.ShouldBe(HealthStatus.Degraded);
        result.Description.ShouldBe(MonitoredSnapshotReadinessCheck.DegradedButServingDescription);
        result.Data[MonitoredSnapshotReadinessCheck.DaprSidecarSnapshot].ShouldBe(true);
        result.Data[MonitoredSnapshotReadinessCheck.TenantsAvailabilitySnapshot].ShouldBe(true);
        result.Data[MonitoredSnapshotReadinessCheck.ProjectionLagSnapshot].ShouldBe(true);
    }

    [Fact]
    public async Task ReadinessCheckShouldReportUnhealthyWhenDaprSidecarIsUnavailable()
    {
        HealthCheckResult result = await CheckAsync(Current with
        {
            Dapr = ObservationState.Unavailable,
        }).ConfigureAwait(true);

        result.Status.ShouldBe(HealthStatus.Unhealthy);
        result.Description.ShouldBe("dapr_sidecar_unavailable");
        result.Data[MonitoredSnapshotReadinessCheck.DaprSidecarSnapshot].ShouldBe(false);
        result.Data[MonitoredSnapshotReadinessCheck.TenantsAvailabilitySnapshot].ShouldBe(false);
        result.Data[MonitoredSnapshotReadinessCheck.ProjectionLagSnapshot].ShouldBe(true);
    }

    [Fact]
    public async Task CommonsServiceDefaultsShouldWireAllThreeOtelSignalsAndCanonicalProbeDefaults()
    {
        HexalithServiceDefaultsOptions defaults = new();
        defaults.HealthEndpointPath.ShouldBe("/health");
        defaults.LivenessEndpointPath.ShouldBe("/alive");
        defaults.ReadinessEndpointPath.ShouldBe("/ready");
        defaults.LivenessTag.ShouldBe("live");
        defaults.ReadinessTag.ShouldBe("ready");
        defaults.UseOtlpExporterWhenConfigured.ShouldBeTrue();

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://127.0.0.1:4317",
        });
        builder.AddHexalithServiceDefaults();

        await using WebApplication app = builder.Build();
        app.Services.GetServices<TracerProvider>().ShouldHaveSingleItem();
        app.Services.GetServices<MeterProvider>().ShouldHaveSingleItem();
        app.Services.GetServices<ILoggerProvider>().OfType<OpenTelemetryLoggerProvider>().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task DefaultHealthEndpointsShouldExposeLivenessReadinessAndCompatibilityAlias()
    {
        using RSA rsa = RSA.Create(2048);
        using WebApplication app = await StartAppAsync(new FixedReadinessSnapshotSource(Current), rsa)
            .ConfigureAwait(true);
        HttpClient client = app.GetTestClient();

        HttpResponseMessage live = await client
            .GetAsync("/alive", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        HttpResponseMessage alias = await client
            .GetAsync("/health", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        HttpResponseMessage anonymousReady = await client
            .GetAsync("/ready", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        using HttpRequestMessage authenticatedReadyRequest = new(HttpMethod.Get, "/ready");
        authenticatedReadyRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateHumanToken(rsa));
        HttpResponseMessage ready = await client
            .SendAsync(authenticatedReadyRequest, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        live.StatusCode.ShouldBe(HttpStatusCode.OK);
        alias.StatusCode.ShouldBe(HttpStatusCode.OK);
        anonymousReady.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        ready.StatusCode.ShouldBe(HttpStatusCode.OK);

        // Retired legacy probe aliases must return 404 for both anonymous and authenticated callers.
        foreach (string retiredRoute in new[] { "/health/live", "/health/ready" })
        {
            using HttpResponseMessage anonRetired = await client
                .GetAsync(retiredRoute, TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            anonRetired.StatusCode.ShouldBe(HttpStatusCode.NotFound, retiredRoute);

            using HttpRequestMessage authRetiredRequest = new(HttpMethod.Get, retiredRoute);
            authRetiredRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateHumanToken(rsa));
            using HttpResponseMessage authRetired = await client
                .SendAsync(authRetiredRequest, TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            authRetired.StatusCode.ShouldBe(HttpStatusCode.NotFound, retiredRoute);
        }
    }

    [Fact]
    public async Task ReadinessEndpointShouldReturnOkForDegradedButServingSnapshots()
    {
        using RSA rsa = RSA.Create(2048);
        using WebApplication app = await StartAppAsync(new FixedReadinessSnapshotSource(Current with
        {
            ExcessLag = true,
        }), rsa).ConfigureAwait(true);

        HttpClient client = app.GetTestClient();
        using HttpResponseMessage anonymous = await client
            .GetAsync("/ready", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        using HttpRequestMessage authenticated = new(HttpMethod.Get, "/ready");
        authenticated.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateHumanToken(rsa));
        HttpResponseMessage response = await client
            .SendAsync(authenticated, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ReadinessEndpointShouldReturnUnavailableWhenDaprSidecarIsUnavailable()
    {
        using RSA rsa = RSA.Create(2048);
        using WebApplication app = await StartAppAsync(new FixedReadinessSnapshotSource(Current with
        {
            Dapr = ObservationState.Unavailable,
        }), rsa).ConfigureAwait(true);

        HttpClient client = app.GetTestClient();
        using HttpResponseMessage anonymous = await client
            .GetAsync("/ready", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        using HttpRequestMessage authenticated = new(HttpMethod.Get, "/ready");
        authenticated.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateHumanToken(rsa));
        HttpResponseMessage response = await client
            .SendAsync(authenticated, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task AuthenticatedProbeConcurrencyIsBoundedAndCancellationReleasesCapacity()
    {
        using RSA rsa = RSA.Create(2048);
        var source = new BlockingReadinessSnapshotSource(Current);
        using WebApplication app = await StartAppAsync(source, rsa).ConfigureAwait(true);
        using HttpClient client = app.GetTestClient();
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateHumanToken(rsa));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        using var first = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        Task<HttpResponseMessage> cancelled = client.GetAsync("/ready", first.Token);
        Task<HttpResponseMessage>[] other = [.. Enumerable.Range(0, 7).Select(_ => client.GetAsync("/ready", deadline.Token))];
        try
        {
            await source.Full.WaitAsync(deadline.Token).ConfigureAwait(true);
            using var busy = await client.GetAsync("/ready", deadline.Token).ConfigureAwait(true);
            busy.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            busy.Headers.CacheControl?.NoStore.ShouldBeTrue();
            (await busy.Content.ReadAsStringAsync(deadline.Token).ConfigureAwait(true)).ShouldContain("probe_busy");
            using var alive = await client.GetAsync("/alive", deadline.Token).ConfigureAwait(true);
            alive.StatusCode.ShouldBe(HttpStatusCode.OK);
            source.Calls.ShouldBe(8);
            await first.CancelAsync().ConfigureAwait(true);
            await Should.ThrowAsync<OperationCanceledException>(cancelled).ConfigureAwait(true);

            // The other seven probes are still blocked. Only cancellation can free a slot.
            Task<HttpResponseMessage> replacement = client.GetAsync("/ready", deadline.Token);
            try
            {
                await source.Replacement.WaitAsync(deadline.Token).ConfigureAwait(true);
            }
            finally
            {
                source.Release();
                using var resumed = await replacement.ConfigureAwait(true);
                resumed.StatusCode.ShouldBe(HttpStatusCode.OK);
            }
        }
        finally
        {
            source.Release();
            foreach (HttpResponseMessage response in await Task.WhenAll(other).ConfigureAwait(true))
            {
                response.Dispose();
            }
        }

        source.Calls.ShouldBe(9);
    }

    [Fact]
    public async Task ProtectedJsonShouldCombineFaultsWithoutUpstreamDetails()
    {
        using RSA rsa = RSA.Create(2048);
        using WebApplication app = await StartAppAsync(new FixedReadinessSnapshotSource(Current with
        {
            EventStore = ObservationState.Unavailable,
            Tenants = ObservationState.Timeout,
            Memories = ObservationState.Invalid,
            Provider = ObservationState.Stale,
            Projection = ObservationState.Pending,
            ExcessLag = true,
        }), rsa).ConfigureAwait(true);
        using HttpClient client = app.GetTestClient();
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        using var denied = await client.GetAsync("/ready", TestContext.Current.CancellationToken).ConfigureAwait(true);
        denied.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await denied.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotContain("projection");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateHumanToken(rsa));
        using var response = await client.GetAsync("/ready", TestContext.Current.CancellationToken).ConfigureAwait(true);
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        using var document = System.Text.Json.JsonDocument.Parse(
            await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));
        var body = document.RootElement;
        body.EnumerateObject().Select(field => field.Name).ShouldBe(["status", "reasons", "freshness"]);
        body.GetProperty("status").GetString().ShouldBe("Unhealthy");
        body.GetProperty("reasons").EnumerateArray().Select(value => value.GetString()).ShouldBe(
            ["eventstore_unavailable", "tenants_timeout", "memories_invalid", "projection_pending", "provider_stale", "projection_lag"]);
        body.GetProperty("freshness").EnumerateObject().Select(field => field.Value.GetString()).ShouldBe(
            ["current", "unavailable", "timeout", "invalid", "pending", "stale"]);

        // Accept: application/json;q=0 must fall back to plain text status.
        using HttpRequestMessage zeroQuality = new(HttpMethod.Get, "/ready");
        zeroQuality.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateHumanToken(rsa));
        zeroQuality.Headers.Accept.ParseAdd("application/json;q=0");
        using HttpResponseMessage plain = await client.SendAsync(zeroQuality, TestContext.Current.CancellationToken).ConfigureAwait(true);
        plain.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        plain.Content.Headers.ContentType?.MediaType.ShouldBe("text/plain");
        (await plain.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBe("Unhealthy");
    }

    [Fact]
    public async Task ReadinessEndpointReportsSnapshotMissingTimeoutReasonsAndUnknownDependencyFailures()
    {
        using RSA rsa = RSA.Create(2048);
        RsaSecurityKey key = new(rsa) { KeyId = "health-test-key" };
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development",
        });
        builder.WebHost.UseTestServer();
        builder.AddHexalithDefaultHealthChecks(static options =>
        {
            options.ConfigureHealthChecks.Add(healthChecks =>
            {
                // Intentionally omit monitored-snapshots to verify fail-closed snapshot_missing behavior.
                healthChecks.AddCheck("dapr-statestore-folders", () => HealthCheckResult.Unhealthy(DependencyReadinessCheck.TimedOut), tags: [options.ReadinessTag]);
                healthChecks.AddCheck("route-catalog", () => HealthCheckResult.Unhealthy(DependencyReadinessCheck.TimedOut), tags: [options.ReadinessTag]);
                healthChecks.AddCheck("extra-dependency", () => HealthCheckResult.Unhealthy("raw-secret-description"), tags: [options.ReadinessTag]);
            });
        });
        builder.Services.AddAuthentication("Bearer").AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = false,
                ValidateAudience = false,
                ValidateLifetime = true,
                IssuerSigningKey = key,
            };
        });
        builder.Services.AddEventStoreHttpHostSecurity();

        await using WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseEventStoreHttpHostSecurity();
        app.UseAuthorization();
        app.MapFoldersProbeEndpoints(EventStoreHttpHostSecurityExtensions.HumanPolicy);
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        try
        {
            using HttpClient client = app.GetTestClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateHumanToken(rsa));
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            using HttpResponseMessage response = await client.GetAsync("/ready", TestContext.Current.CancellationToken).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            string raw = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            raw.ShouldNotContain("raw-secret-description");
            using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(raw);
            var body = document.RootElement;
            body.GetProperty("status").GetString().ShouldBe("Unhealthy");
            string?[] reasons = [.. body.GetProperty("reasons").EnumerateArray().Select(static v => v.GetString())];
            reasons.ShouldContain("snapshot_missing");
            reasons.ShouldContain("state_store_timeout");
            reasons.ShouldContain("catalog_timeout");
            reasons.ShouldContain("dependency_unavailable");
            body.GetProperty("freshness").GetProperty("state_store").GetString().ShouldBe("timeout");
            body.GetProperty("freshness").GetProperty("catalog").GetString().ShouldBe("timeout");
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
    }

    private static async Task<HealthCheckResult> CheckAsync(ReadinessSnapshotState snapshot)
    {
        MonitoredSnapshotReadinessCheck check = new(new FixedReadinessSnapshotSource(snapshot));
        return await check
            .CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
    }

    private static async Task<WebApplication> StartAppAsync(IReadinessSnapshotSource source, RSA rsa)
    {
        RsaSecurityKey key = new(rsa) { KeyId = "health-test-key" };
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development",
        });
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(source);
        builder.AddHexalithDefaultHealthChecks(static options =>
        {
            options.ConfigureHealthChecks.Add(healthChecks =>
                healthChecks.AddCheck<MonitoredSnapshotReadinessCheck>(
                    "monitored-snapshots",
                    tags: [options.ReadinessTag]));
        });
        builder.Services.AddAuthentication("Bearer").AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = false,
                ValidateAudience = false,
                ValidateLifetime = true,
                IssuerSigningKey = key,
            };
        });
        builder.Services.AddEventStoreHttpHostSecurity();

        WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseEventStoreHttpHostSecurity();
        app.UseAuthorization();
        app.MapFoldersProbeEndpoints(EventStoreHttpHostSecurityExtensions.HumanPolicy);
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        return app;
    }

    private static string CreateHumanToken(RSA rsa)
    {
        RsaSecurityKey key = new(rsa) { KeyId = "health-test-key" };
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://identity.example.test",
            Audience = "folders",
            Expires = DateTime.UtcNow.AddMinutes(5),
            Claims = new Dictionary<string, object> { ["sub"] = "user-a" },
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
        });
    }

    private sealed class FixedReadinessSnapshotSource(ReadinessSnapshotState snapshot) : IReadinessSnapshotSource
    {
        public Task<ReadinessSnapshotState> CaptureAsync(CancellationToken cancellationToken) => Task.FromResult(snapshot);
    }
}
