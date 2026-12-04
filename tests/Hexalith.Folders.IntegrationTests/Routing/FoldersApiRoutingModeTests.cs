using System.Net;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

using Hexalith.Folders.IntegrationTests.EndToEnd;
using Hexalith.Folders.Server;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

using NSubstitute;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.IntegrationTests.Routing;

/// <summary>
/// Story 1.17 plan B route preparation: the composed server host defaults to the v1-only hold, coexistence
/// routes both versions, and the retired mode answers external v1 with the canonical 404 while the v2 seam's
/// internal historical dispatch keeps working. An empty or unknown mode fails host startup.
/// </summary>
public sealed class FoldersApiRoutingModeTests
{
    private const string V1LifecyclePath = $"/api/v1/folders/{RoutingModeTestHost.FolderId}/lifecycle-status";
    private const string V2LifecyclePath = $"/api/v2/folders/{RoutingModeTestHost.FolderId}/lifecycle-status";

    [Theory]
    [InlineData("V1Only", 200, 404)]
    [InlineData("Coexistence", 200, 200)]
    [InlineData("V2Only", 404, 200)]
    public async Task RouteTelemetryAttributesVersionConsumerAndStatusWithoutResourceIds(
        string mode,
        int expectedV1Status,
        int expectedV2Status)
    {
        List<(string Name, string Version, string Consumer, int Status)> measurements = [];
        using MeterListener listener = new();
        listener.InstrumentPublished = (instrument, observed) =>
        {
            if (instrument.Meter.Name == FoldersApiRouteTelemetry.MeterName
                && instrument.Name.StartsWith("folders.api.", StringComparison.Ordinal))
            {
                observed.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, _, tags, _) =>
        {
            string version = string.Empty;
            string consumer = string.Empty;
            int status = 0;
            List<string> tagKeys = [];
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                tagKeys.Add(tag.Key);
                switch (tag.Key)
                {
                    case "api.version": version = tag.Value?.ToString() ?? string.Empty; break;
                    case "consumer": consumer = tag.Value?.ToString() ?? string.Empty; break;
                    case "http.status_code": status = Convert.ToInt32(tag.Value, System.Globalization.CultureInfo.InvariantCulture); break;
                }
            }

            measurements.Add((instrument.Name, version, consumer, status));
            tagKeys.ShouldBe(["api.version", "consumer", "http.status_code"]);
        });
        listener.Start();

        RoutingModeTestHost host = await RoutingModeTestHost.StartAsync(mode, claimsIdentity: true).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable hostScope = host.ConfigureAwait(true);
        foreach (string path in new[] { V1LifecyclePath, V2LifecyclePath })
        {
            using HttpRequestMessage request = new(HttpMethod.Get, path);
            request.Headers.Add("X-Correlation-Id", RoutingModeTestHost.CorrelationId);
            using HttpResponseMessage response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(true);
        }

        measurements.Where(item => item.Name == "folders.api.requests")
            .Select(item => (item.Version, item.Consumer, item.Status))
            .ShouldBe([("v1", "projects", expectedV1Status), ("v2", "projects", expectedV2Status)]);
        measurements.Count(item => item.Name == "folders.api.errors")
            .ShouldBe((expectedV1Status >= 400 ? 1 : 0) + (expectedV2Status >= 400 ? 1 : 0));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("V1Only")]
    public async Task HoldModeRoutesV1AndDoesNotRouteV2(string? mode)
    {
        RoutingModeTestHost host = await RoutingModeTestHost.StartAsync(mode).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable hostScope = host.ConfigureAwait(true);

        host.Mode.ShouldBe(FoldersApiRoutingMode.V1Only);
        using HttpResponseMessage v1 = await GetAsync(host, V1LifecyclePath).ConfigureAwait(true);
        v1.StatusCode.ShouldBe(HttpStatusCode.OK);
        int lifecycleReadsAfterV1 = host.Lifecycle.Reads;
        lifecycleReadsAfterV1.ShouldBe(1);

        using HttpResponseMessage v2 = await GetAsync(host, V2LifecyclePath).ConfigureAwait(true);
        v2.StatusCode.ShouldBe(HttpStatusCode.NotFound, "the hold composes no v2 seam, so no endpoint matches /api/v2");
        (await v2.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken).ConfigureAwait(true))
            .ShouldBeEmpty("an unrouted path must not reach the seam's canonical problem writer");
        host.AuditSink.Records.ShouldBeEmpty("the v2 authorization seam is not composed in the hold");
        host.Lifecycle.Reads.ShouldBe(lifecycleReadsAfterV1);
    }

    [Fact]
    public async Task CoexistenceRoutesV1AndV2()
    {
        RoutingModeTestHost host = await RoutingModeTestHost.StartAsync("Coexistence").ConfigureAwait(true);
        await using ConfiguredAsyncDisposable hostScope = host.ConfigureAwait(true);

        host.Mode.ShouldBe(FoldersApiRoutingMode.Coexistence);
        using HttpResponseMessage v1 = await GetAsync(host, V1LifecyclePath).ConfigureAwait(true);
        v1.StatusCode.ShouldBe(HttpStatusCode.OK);
        host.AuditSink.Records.ShouldBeEmpty("a v1 request does not pass through the v2 seam");

        using HttpResponseMessage v2 = await GetAsync(host, V2LifecyclePath).ConfigureAwait(true);
        v2.StatusCode.ShouldBe(HttpStatusCode.OK);
        v2.Headers.GetValues("X-Hexalith-Freshness").ShouldBe(["eventually_consistent"]);
        host.AuditSink.Records.Select(static record => (record.Operation, record.Result))
            .ShouldBe([("GetFolderLifecycleStatus", "allow")]);
        host.Lifecycle.Reads.ShouldBe(2);
    }

    [Theory]
    [InlineData("V1Only")]
    [InlineData("Coexistence")]
    public async Task DirectHistoricalMutationDenialPrecedesGatewayAdmission(string mode)
    {
        RoutingModeTestHost host = await RoutingModeTestHost.StartAsync(mode).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable hostScope = host.ConfigureAwait(true);

        using HttpRequestMessage request = new(
            HttpMethod.Post,
            $"/api/v1/folders/{RoutingModeTestHost.FolderId}/archive")
        {
            Content = new StringContent(
                """{"requestSchemaVersion":"v1","archiveReasonCode":"caller_requested"}""",
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Add("Idempotency-Key", "idempotency_routing_0001");
        request.Headers.Add("X-Correlation-Id", RoutingModeTestHost.CorrelationId);
        request.Headers.Add("X-Hexalith-Task-Id", "task_routing_0001");

        using HttpResponseMessage response = await host.Client
            .SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using JsonDocument problem = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));
        problem.RootElement.GetProperty("category").GetString().ShouldBe("not_found_to_caller");
        host.TenantStore.Reads.ShouldBeGreaterThan(0);
        host.Gateway.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Coexistence")]
    [InlineData("V2Only")]
    public async Task AuthenticationRunsBeforeTheSeamWithTheRealClaimsBasedAccessors(string mode)
    {
        RoutingModeTestHost host = await RoutingModeTestHost.StartAsync(mode, claimsIdentity: true).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable hostScope = host.ConfigureAwait(true);

        using HttpRequestMessage request = new(HttpMethod.Get, V2LifecyclePath);
        request.Headers.Add("X-Correlation-Id", RoutingModeTestHost.CorrelationId);
        using HttpResponseMessage v2 = await host.Client
            .SendAsync(request, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        v2.StatusCode.ShouldBe(HttpStatusCode.OK, "the seam must see the principal that UseAuthentication established");
        host.AuditSink.Records.Select(static record => (record.Actor, record.Tenant, record.Operation, record.Result))
            .ShouldBe([(RoutingModeTestHost.PrincipalId, RoutingModeTestHost.TenantId, "GetFolderLifecycleStatus", "allow")]);
    }

    [Fact]
    public async Task MissingAndInvalidBearerCredentialsDenyBeforeProtectedReads()
    {
        RoutingModeTestHost host = await RoutingModeTestHost.StartAsync("Coexistence", claimsIdentity: true).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable hostScope = host.ConfigureAwait(true);
        using HttpClient unauthenticated = host.App.GetTestClient();

        foreach (string? token in new string?[] { null, "invalid-token" })
        {
            foreach (string path in new[] { V1LifecyclePath, V2LifecyclePath })
            {
                using HttpRequestMessage request = new(HttpMethod.Get, path);
                request.Headers.Add("X-Correlation-Id", RoutingModeTestHost.CorrelationId);
                if (token is not null)
                {
                    request.Headers.Authorization = new("Bearer", token);
                }

                using HttpResponseMessage response = await unauthenticated
                    .SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(true);

                response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
                host.TenantStore.Reads.ShouldBe(0);
                host.Lifecycle.Reads.ShouldBe(0);
                host.Gateway.ReceivedCalls().ShouldBeEmpty();
            }
        }
    }

    [Fact]
    public async Task RetiredModeAnswersExternalV1WithCanonical404BeforeAnyLookupAndKeepsV2Dispatch()
    {
        RoutingModeTestHost host = await RoutingModeTestHost.StartAsync("V2Only").ConfigureAwait(true);
        await using ConfiguredAsyncDisposable hostScope = host.ConfigureAwait(true);

        host.Mode.ShouldBe(FoldersApiRoutingMode.V2Only);
        foreach (string path in new[]
        {
            V1LifecyclePath,
            V1LifecyclePath.ToUpperInvariant().Replace(RoutingModeTestHost.FolderId.ToUpperInvariant(), RoutingModeTestHost.FolderId, StringComparison.Ordinal),
            "/api/v1",
        })
        {
            using HttpResponseMessage retired = await GetAsync(host, path).ConfigureAwait(true);
            await AssertCanonicalSafeDenialAsync(retired).ConfigureAwait(true);
        }

        using HttpRequestMessage mutation = new(HttpMethod.Post, "/api/v1/folders")
        {
            Content = new StringContent(
                $$"""{"folderId":"{{RoutingModeTestHost.FolderId}}","organizationId":"org-a","displayName":"Folder"}""",
                Encoding.UTF8,
                "application/json"),
        };
        mutation.Headers.Add("X-Correlation-Id", RoutingModeTestHost.CorrelationId);
        mutation.Headers.Add("Idempotency-Key", "idempotency_routing_0001");
        using HttpResponseMessage retiredMutation = await host.Client
            .SendAsync(mutation, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        await AssertCanonicalSafeDenialAsync(retiredMutation).ConfigureAwait(true);

        host.TenantStore.Reads.ShouldBe(0, "retired v1 is rejected before any authorization lookup");
        host.Lifecycle.Reads.ShouldBe(0, "retired v1 is rejected before any protected read");
        host.AuditSink.Records.ShouldBeEmpty("retired v1 never reaches an authorization decision");
        host.Gateway.ReceivedCalls().ShouldBeEmpty("retired v1 causes no command effect");

        using HttpResponseMessage v2 = await GetAsync(host, V2LifecyclePath).ConfigureAwait(true);
        v2.StatusCode.ShouldBe(HttpStatusCode.OK, "the seam's internal historical dispatch still reaches the v1 handler");
        host.Lifecycle.Reads.ShouldBe(1);
        host.AuditSink.Records.Select(static record => (record.Operation, record.Result))
            .ShouldBe([("GetFolderLifecycleStatus", "allow")]);

        using HttpClient anonymousClient = host.App.GetTestClient();
        using HttpResponseMessage liveness = await anonymousClient
            .GetAsync("/alive", TestContext.Current.CancellationToken).ConfigureAwait(true);
        liveness.StatusCode.ShouldBe(HttpStatusCode.OK, "only the historical API is retired");
    }

    [Fact]
    public async Task RetiredV1DenialIsByteEquivalentToTheSeamsUndeclaredRouteDenial()
    {
        RoutingModeTestHost host = await RoutingModeTestHost.StartAsync("V2Only").ConfigureAwait(true);
        await using ConfiguredAsyncDisposable hostScope = host.ConfigureAwait(true);

        using HttpResponseMessage retired = await GetAsync(host, V1LifecyclePath).ConfigureAwait(true);
        using HttpResponseMessage undeclared = await GetAsync(
            host,
            $"/api/v2/folders/{RoutingModeTestHost.FolderId}/not-declared").ConfigureAwait(true);

        retired.StatusCode.ShouldBe(undeclared.StatusCode);
        retired.Content.Headers.ContentType?.ToString().ShouldBe(undeclared.Content.Headers.ContentType?.ToString());
        (await retired.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken).ConfigureAwait(true))
            .ShouldBe(await undeclared.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));
    }

    [Fact]
    public async Task RetirementAuditsOnlyExternalHistoricalRequestsWithBoundedAttribution()
    {
        using RecordingPd10LoggerProvider logs = new();
        RoutingModeTestHost host = await RoutingModeTestHost.StartAsync(
            "V2Only",
            claimsIdentity: true,
            logProvider: logs).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable hostScope = host.ConfigureAwait(true);
        using HttpClient anonymousClient = host.App.GetTestClient();

        using HttpResponseMessage retired = await GetAsync(host, V1LifecyclePath).ConfigureAwait(true);
        await AssertCanonicalSafeDenialAsync(retired).ConfigureAwait(true);
        using HttpResponseMessage anonymousRetired = await anonymousClient
            .GetAsync(V1LifecyclePath, TestContext.Current.CancellationToken).ConfigureAwait(true);
        anonymousRetired.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using HttpResponseMessage undeclaredV2 = await GetAsync(host, "/api/v2/not-declared").ConfigureAwait(true);
        undeclaredV2.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using HttpResponseMessage activeV2 = await GetAsync(host, V2LifecyclePath).ConfigureAwait(true);
        activeV2.StatusCode.ShouldBe(HttpStatusCode.OK, "the internal historical dispatch must not count as retirement");

        logs.Entries.Where(entry => entry.EventId.Id == 1019).Select(entry => entry.Message).ShouldBe(
        [
            "Folders retired API route denied api_version=v1 consumer=projects status=404",
            "Folders retired API route denied api_version=v1 consumer=unattributed status=404",
        ]);
    }

    [Fact]
    public async Task OrdinaryHistoricalNotFoundDoesNotEmitRetirementAudit()
    {
        using RecordingPd10LoggerProvider logs = new();
        RoutingModeTestHost host = await RoutingModeTestHost.StartAsync("V1Only", logProvider: logs).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable hostScope = host.ConfigureAwait(true);

        using HttpResponseMessage missing = await GetAsync(host, "/api/v1/not-declared").ConfigureAwait(true);
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        logs.Entries.Where(entry => entry.EventId.Id == 1019).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" V1Only")]
    [InlineData("v2only")]
    [InlineData("1")]
    [InlineData("V1Only,V2Only")]
    [InlineData("Unknown")]
    public void InvalidModeFailsHostStartup(string mode)
    {
        WebApplicationBuilder builder = RoutingModeTestHost.CreateBuilder(mode);

        InvalidOperationException failure = Should.Throw<InvalidOperationException>(() => builder.AddFoldersServerHost());

        failure.Message.ShouldContain(FoldersApiRouting.ModeConfigurationKey, Case.Sensitive);
    }

    private static async Task<HttpResponseMessage> GetAsync(RoutingModeTestHost host, string path)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, path);
        request.Headers.Add("X-Correlation-Id", RoutingModeTestHost.CorrelationId);
        return await host.Client.SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(true);
    }

    private static async Task AssertCanonicalSafeDenialAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        using JsonDocument document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));
        JsonElement problem = document.RootElement;
        problem.EnumerateObject().Select(static property => property.Name).ShouldBe(
        [
            "type", "title", "status", "category", "code", "message", "correlationId",
            "retryable", "clientAction", "details",
        ]);
        problem.GetProperty("status").GetInt32().ShouldBe(404);
        problem.GetProperty("category").GetString().ShouldBe("tenant_access_denied");
        problem.GetProperty("code").GetString().ShouldBe("resource_unavailable");
        problem.GetProperty("correlationId").GetString().ShouldBe(RoutingModeTestHost.CorrelationId);
        problem.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        problem.GetProperty("details").EnumerateObject().Select(static property => property.Name)
            .ShouldBe(["visibility"]);
    }
}
