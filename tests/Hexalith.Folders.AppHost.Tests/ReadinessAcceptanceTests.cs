using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.Folders.Projections.OperationalStatus;
using Microsoft.Playwright;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.AppHost.Tests;

/// <summary>Exercises the standard hosts, disposable OIDC issuer and real retained events.</summary>
/// <param name="fixture">An isolated AppHost with independently controllable broker and store.</param>
/// <param name="output">Receives only fixed phase names.</param>
[Collection("Folder durability acceptance")]
public sealed class ReadinessAcceptanceTests(ReadinessAcceptanceFixture fixture, ITestOutputHelper output)
    : IClassFixture<ReadinessAcceptanceFixture>
{
    private static readonly TimeSpan ProjectionBudget = TimeSpan.FromMilliseconds(1000);
    private readonly List<string> _lateDeliveries = [];
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Verifies protected readiness through faults, recovery, duplicate delivery and process replacement.</summary>
    [Fact(Explicit = true)]
    public async Task HostsShouldReportRealFaultsWhileLivenessRemainsIndependent()
    {
        Assert.True(fixture.Enabled, "Run this explicit acceptance test with the disposable workload launcher and Aspire opt-in.");
        await RequireProbeBoundariesAsync().ConfigureAwait(true);
        await fixture.OrganizationCommandAsync("InitializeOrganizationAclBaseline", ["manage_organization_acl"]).ConfigureAwait(true);
        await fixture.OrganizationCommandAsync("GrantOrganizationAclPrincipal",
            ["create_folder", "read_metadata", "manage_folder_access", "configure_provider_binding", "provider_readiness_read"]).ConfigureAwait(true);
        await ConfigureProviderAsync().ConfigureAwait(true);

        try
        {
            using IPlaywright playwright = await Playwright.CreateAsync().ConfigureAwait(true);
            IBrowser browser = await playwright.Chromium.LaunchAsync().ConfigureAwait(true);
            await using var lifetime = browser.ConfigureAwait(true);
            IPage ui = await fixture.SignInAsync(browser).ConfigureAwait(true);
            await RequireBackendsAsync("Degraded", "projection_missing").ConfigureAwait(true);
            await fixture.RequireUiAsync(ui, "Degraded").ConfigureAwait(true);

            // The first real callback initializes the shared epoch. Measure the next
            // commit independently, keeping the cold observation on both hosts.
            _ = await DeliverAsync(await CreateFolderAsync().ConfigureAwait(true)).ConfigureAwait(true);
            _ = await RequireFreshDeliveryAsync(ui, "baseline").ConfigureAwait(true);
            await RequireLagAndTenantsFaultAsync(ui).ConfigureAwait(true);
            await RequireDelayedDeliveryAsync(ui).ConfigureAwait(true);
            var recovered = await RequireFreshDeliveryAsync(ui, "after replay").ConfigureAwait(true);
            await RequireTenantsFaultAsync(ui, recovered.ProjectionReason).ConfigureAwait(true);
            var retained = await RequireFreshDeliveryAsync(ui, "before storage fault").ConfigureAwait(true);

            await fixture.SetStoragePausedAsync(true).ConfigureAwait(true);
            try
            {
                await RequireBackendsAsync("Unhealthy", null).ConfigureAwait(true);
                await fixture.RequireUiAsync(ui, "Unhealthy").ConfigureAwait(true);
            }
            finally
            {
                await fixture.SetStoragePausedAsync(false).ConfigureAwait(true);
            }
            await RequireBackendsAsync(retained.Status, retained.ProjectionReason, recovering: "state_store").ConfigureAwait(true);
            await fixture.RequireUiAsync(ui, retained.Status).ConfigureAwait(true);
            await RequireRetainedCheckpointAsync(retained.Checkpoint).ConfigureAwait(true);
            output.WriteLine("Store timeout and recovery reported without losing liveness or the durable checkpoint.");

            var restarted = await fixture.RestartHostsAsync(() => fixture.RequireUiAsync(ui, "Unhealthy", serverStopped: true)).ConfigureAwait(true);
            restarted["folders"].Before.ShouldNotBe(restarted["folders"].After);
            restarted["folders-workers"].Before.ShouldNotBe(restarted["folders-workers"].After);
            await RequireBackendsAsync("Degraded", "projection_missing", recovering: "eventstore").ConfigureAwait(true);
            await RequireProbeBoundariesAsync(afterRestart: true).ConfigureAwait(true);
            await fixture.RequireUiAsync(ui, "Degraded").ConfigureAwait(true);
            await RequireRetainedCheckpointAsync(retained.Checkpoint).ConfigureAwait(true);
            output.WriteLine("Replacement preserved the checkpoint and denied foreign access before new evidence.");
            _ = await DeliverAsync(await CreateFolderAsync().ConfigureAwait(true)).ConfigureAwait(true);
            _ = await RequireFreshDeliveryAsync(ui, "after replacement").ConfigureAwait(true);
            Assert.True(_lateDeliveries.Count == 0,
                "Required healthy deliveries missed the 1000 ms checkpoint deadline during " + string.Join(", ", _lateDeliveries));
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // Browser diagnostics may include OIDC callback URLs and session state.
            throw new InvalidOperationException("The disposable operator session did not complete its readiness checks.");
        }
    }

    private async Task RequireProbeBoundariesAsync(bool afterRestart = false)
    {
        foreach (string resource in new[] { "folders", "folders-workers", "folders-ui" })
        {
            using HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false })
            {
                BaseAddress = fixture.App.GetEndpoint(resource, "http"),
            };
            using HttpResponseMessage response = await client.GetAsync("/ready", Token).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            await fixture.RequireNoDetailAsync(response).ConfigureAwait(true);
        }

        await fixture.RequireUnenrolledReadinessDeniedAsync(Token, afterRestart).ConfigureAwait(true);
        await fixture.RequireForeignDenialAsync().ConfigureAwait(true);
    }

    private async Task ConfigureProviderAsync()
    {
        using HttpResponseMessage configured = await fixture.MutateAsync("/api/v1/provider-bindings/operational-provider",
            new
            {
                requestSchemaVersion = "v1",
                providerFamilyRef = "forgejo",
                capabilityProfileRef = "operational",
                nonSecretCredentialReference = OperationalProviderFixture.CredentialReference,
            }, FolderDurabilityAcceptanceFixture.NewId(), method: HttpMethod.Put).ConfigureAwait(true);
        configured.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        using HttpClient server = fixture.CreateFoldersClient();
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/v1/provider-bindings/operational-provider");
        using HttpResponseMessage visible = await FolderDurabilityHttp.SendAsync(server, request, true, Token).ConfigureAwait(true);
        visible.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private async Task ValidateProviderAsync()
    {
        using HttpClient server = fixture.CreateFoldersClient();
        using HttpResponseMessage validation = await server.PostAsJsonAsync("/api/v1/provider-readiness/validations",
            new { providerBindingRef = "operational-provider", requestedCapability = "existing_repository_binding" }, Token).ConfigureAwait(true);
        validation.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await validation.Content.ReadFromJsonAsync<JsonElement>(Token).ConfigureAwait(true);
        Assert.True(result.GetProperty("status").GetString() == "ready");
    }

    private async Task<(OperationalStatusCheckpoint Checkpoint, string Status, string? ProjectionReason)> RequireFreshDeliveryAsync(
        IPage ui, string phase)
    {
        await ValidateProviderAsync().ConfigureAwait(true);
        string folder = await CreateFolderAsync().ConfigureAwait(true);
        var (checkpoint, late) = await DeliverAsync(folder, checkDeadline: true).ConfigureAwait(true);
        // A missing checkpoint after the deadline is already a failed C2 sample.
        // Keep checking independent faults without misclassifying the lag as healthy.
        if (late) _lateDeliveries.Add(phase);
        string status = late ? "Degraded" : "Healthy";
        string? reason = late ? "projection_lag" : null;
        await RequireBackendsAsync(status, reason).ConfigureAwait(true);
        await fixture.RequireUiAsync(ui, status).ConfigureAwait(true);
        output.WriteLine($"Readiness phase: {phase} Server and UI confirmed {status}.");
        return (checkpoint, status, reason);
    }

    private async Task<string> CreateFolderAsync()
    {
        string key = FolderDurabilityAcceptanceFixture.NewId();
        using HttpResponseMessage created = await fixture.MutateAsync("/api/v1/folders",
            new { requestSchemaVersion = "v1", folderMetadata = new { displayName = "Readiness acceptance" } }, key).ConfigureAwait(true);
        created.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        return fixture.CreatedFolderId(key);
    }

    private async Task<(OperationalStatusCheckpoint Checkpoint, bool Late)> DeliverAsync(string folder, bool checkDeadline = false)
    {
        // The broker may select a replica. Send the unchanged, retained event through both
        // authenticated production dispatchers to prove the exact processes under observation.
        StreamReadEvent item = (await fixture.ReadStreamAsync(folder).ConfigureAwait(true)).Events.Single();
        // Arm the independent observer before token renewal, catalog discovery or
        // either receiver's synchronous request setup can consume the remaining budget.
        TimeSpan ageAtRead = DateTimeOffset.UtcNow - item.Timestamp;
        var deadline = checkDeadline ? SampleCheckpointAsync(folder, item)
            : Task.FromResult<OperationalStatusCheckpoint?>(null);
        ProjectionEventDto source = new(item.EventTypeName, item.Payload, item.SerializationFormat,
            item.SequenceNumber, item.Timestamp, item.CorrelationId!, item.MessageId, item.UserId)
        {
            MetadataVersion = item.MetadataVersion,
            StoredPayloadVersion = item.PayloadVersion,
            GlobalPosition = item.GlobalPosition,
        };
        // Each subscriber receives the original retained event independently. Serial
        // delivery would charge the other receiver's full dispatch time to Workers.
        var namedDelivery = fixture.NamedDeliveryAsync(folder, source);
        var workerDelivery = fixture.DeliverRetainedFolderEventAsync(folder, item);
        var completion = OverBudgetAfterDeliveryAsync();
        try
        {
            await Task.WhenAll(completion, deadline).ConfigureAwait(true);
        }
        catch
        {
            if (workerDelivery.IsCompletedSuccessfully) (await workerDelivery.ConfigureAwait(true)).Dispose();
            throw;
        }
        using HttpResponseMessage worker = await workerDelivery.ConfigureAwait(true);
        var dispatch = await namedDelivery.ConfigureAwait(true);
        bool lateAfterDelivery = await completion.ConfigureAwait(true);
        output.WriteLine($"Readiness phase: overBudgetAtRead={ageAtRead > ProjectionBudget} overBudgetAfterBoth={lateAfterDelivery}");
        dispatch.Status.ShouldBeOneOf(ProjectionDispatchStatus.Completed, ProjectionDispatchStatus.AlreadyCompleted);
        worker.StatusCode.ShouldBe(HttpStatusCode.OK);
        var checkpoint = await fixture.Store.GetAsync<OperationalStatusCheckpoint>("statestore",
            OperationalStatusKeys.Checkpoint(fixture.TenantId, folder), Token).ConfigureAwait(true);
        Assert.True(checkpoint.Value?.Sequence == item.SequenceNumber
            && checkpoint.Value.ObservedAt == item.Timestamp
            && OperationalStatusFold.Valid(checkpoint.Value, fixture.TenantId, folder),
            "The selected checkpoint must match the retained source and pass integrity verification.");
        var sample = await deadline.ConfigureAwait(true);
        Assert.True(sample is null || string.Equals(sample.IntegrityDigest, checkpoint.Value.IntegrityDigest, StringComparison.Ordinal),
            "The selected checkpoint changed between sampling and delivery completion.");
        return (checkpoint.Value, checkDeadline && sample is null);

        async Task<bool> OverBudgetAfterDeliveryAsync()
        {
            await Task.WhenAll(namedDelivery, workerDelivery).ConfigureAwait(true);
            return DateTimeOffset.UtcNow - item.Timestamp > ProjectionBudget;
        }
    }

    private async Task<OperationalStatusCheckpoint?> SampleCheckpointAsync(string folder, StreamReadEvent item)
    {
        // A newly created stream cannot have an earlier checkpoint. Check the
        // selected generation once after C2, independently of the HTTP responses.
        TimeSpan age = DateTimeOffset.UtcNow - item.Timestamp;
        Assert.True(age >= TimeSpan.Zero, "A fresh retained event has a future timestamp.");
        // A timer can wake a fraction of a millisecond early. Wait against
        // the retained timestamp before taking the single independent sample.
        TimeSpan remaining = ProjectionBudget - age;
        while (remaining >= TimeSpan.Zero)
        {
            await Task.Delay(remaining + TimeSpan.FromMilliseconds(1), Token).ConfigureAwait(true);
            remaining = ProjectionBudget - (DateTimeOffset.UtcNow - item.Timestamp);
        }
        Assert.True(DateTimeOffset.UtcNow - item.Timestamp > ProjectionBudget, "The checkpoint sample must follow C2.");
        var selected = await fixture.Store.GetAsync<OperationalStatusCheckpoint>("statestore",
            OperationalStatusKeys.Checkpoint(fixture.TenantId, folder), Token).ConfigureAwait(true);
        output.WriteLine($"Readiness phase: checkpoint missing after C2={selected.Value is null}");
        if (selected.Value is null) return null;
        // A broker delivery can beat a slow driver. Its presence at an unscheduled
        // late read proves neither on-time delivery nor lag.
        Assert.True(age <= ProjectionBudget, "Missed C2 sample. The checkpoint was already visible when the retained read finished late.");
        Assert.True(selected.Value.Sequence == item.SequenceNumber && selected.Value.ObservedAt == item.Timestamp
            && OperationalStatusFold.Valid(selected.Value, fixture.TenantId, folder),
            "The checkpoint sampled after C2 must match the retained source and pass integrity verification.");
        return selected.Value;
    }

    private async Task RequireRetainedCheckpointAsync(OperationalStatusCheckpoint previous)
    {
        var current = await fixture.Store.GetAsync<OperationalStatusCheckpoint>("statestore",
            OperationalStatusKeys.Checkpoint(fixture.TenantId, previous.FolderId), Token).ConfigureAwait(true);
        Assert.True(current.Value?.Sequence == previous.Sequence
            && current.Value.ObservedAt == previous.ObservedAt
            && string.Equals(current.Value.IntegrityDigest, previous.IntegrityDigest, StringComparison.Ordinal),
            "The original durable checkpoint changed or was lost.");
    }

    private async Task RequireLagAndTenantsFaultAsync(IPage ui)
    {
        // Cross C2 while the evidence is still current. The longer interruption below
        // exercises expiry separately, when lag alone can no longer explain degradation.
        string folder = await HoldDeliveryAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(true);
        _ = await DeliverAsync(folder).ConfigureAwait(true);
        await RequireBackendsAsync("Degraded", "projection_lag").ConfigureAwait(true);
        await fixture.RequireUiAsync(ui, "Degraded").ConfigureAwait(true);
        await RequireTenantsFaultAsync(ui, "projection_lag").ConfigureAwait(true);
    }

    private async Task RequireDelayedDeliveryAsync(IPage ui)
    {
        string folder = await HoldDeliveryAsync(TimeSpan.FromSeconds(ReadinessAcceptanceFixture.ObservationLifetimeSeconds + 1),
            requireExpiry: true).ConfigureAwait(true);
        var (retained, _) = await DeliverAsync(folder).ConfigureAwait(true);
        await RequireBackendsAsync("Degraded", "projection_stale").ConfigureAwait(true);
        await fixture.RequireUiAsync(ui, "Degraded").ConfigureAwait(true);
        _ = await DeliverAsync(folder).ConfigureAwait(true);
        await RequireRetainedCheckpointAsync(retained).ConfigureAwait(true);
        await RequireBackendsAsync("Degraded", "projection_stale").ConfigureAwait(true);
        output.WriteLine("Delayed commit and expiry observed on both hosts. Duplicate delivery did not renew evidence.");
    }

    private async Task<string> HoldDeliveryAsync(TimeSpan duration, bool requireExpiry = false)
    {
        await fixture.SetBrokerPausedAsync(true).ConfigureAwait(true);
        try
        {
            string folder = await CreateFolderAsync().ConfigureAwait(true);
            (await fixture.ReadStreamAsync(folder).ConfigureAwait(true)).Metadata.LatestSequence.ShouldBe(1);
            await Task.Delay(duration, Token).ConfigureAwait(true);
            var held = await fixture.Store.GetAsync<OperationalStatusCheckpoint>("statestore",
                OperationalStatusKeys.Checkpoint(fixture.TenantId, folder), Token).ConfigureAwait(true);
            Assert.True(held.Value is null, "Projection already advanced during the broker stall.");
            if (requireExpiry)
            {
                await RequireBackendsAsync("Degraded", "projection_stale").ConfigureAwait(true);
            }

            return folder;
        }
        finally
        {
            await fixture.SetBrokerPausedAsync(false).ConfigureAwait(true);
        }
    }

    private async Task RequireTenantsFaultAsync(IPage ui, string? projectionReason)
    {
        await fixture.ResourceCommandAsync("tenants", KnownResourceCommands.StopCommand).ConfigureAwait(true);
        try
        {
            await RequireBackendsAsync("Degraded", projectionReason, tenantsDown: true).ConfigureAwait(true);
            await fixture.RequireUiAsync(ui, "Degraded").ConfigureAwait(true);
        }
        finally
        {
            await fixture.ResourceCommandAsync("tenants", KnownResourceCommands.StartCommand).ConfigureAwait(true);
        }
        string recovered = projectionReason is null ? "Healthy" : "Degraded";
        await RequireBackendsAsync(recovered, projectionReason, recovering: "tenants").ConfigureAwait(true);
        await fixture.RequireUiAsync(ui, recovered).ConfigureAwait(true);
        output.WriteLine("Tenants failure and recovery observed on both hosts.");
    }

    private async Task RequireBackendsAsync(string expected, string? projectionReason, bool tenantsDown = false, string? recovering = null)
    {
        using HttpClient server = fixture.CreateFoldersClient();
        using HttpClient workers = await fixture.CreateWorkersClientAsync().ConfigureAwait(true);
        await Task.WhenAll(CheckAsync(server, false), CheckAsync(workers, true)).ConfigureAwait(true);

        async Task CheckAsync(HttpClient client, bool worker)
        {
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            JsonElement body;
            while (true)
            {
                using HttpRequestMessage request = new(HttpMethod.Get, "/ready");
                request.Headers.Accept.ParseAdd("application/json");
                using HttpResponseMessage response = await client.SendAsync(request, deadline.Token).ConfigureAwait(true);
                Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.ServiceUnavailable);
                body = await response.Content.ReadFromJsonAsync<JsonElement>(deadline.Token).ConfigureAwait(true);
                // Aspire process health can precede discovery of the replacement by
                // its peers. Only the interrupted dependency may need to reconnect.
                if (recovering is null || body.GetProperty("freshness").GetProperty(recovering).GetString() is not ("timeout" or "unavailable"))
                {
                    response.StatusCode.ShouldBe(expected == "Unhealthy" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
                    break;
                }
                await Task.Delay(TimeSpan.FromMilliseconds(500), deadline.Token).ConfigureAwait(true);
            }
            // Only Server has validated the binding. Workers must not borrow that observation.
            var reasons = body.GetProperty("reasons").EnumerateArray().Select(value => value.GetString()).ToArray();
            bool lagging = reasons.Contains("projection_lag", StringComparer.Ordinal);
            string expectedStatus = worker && expected == "Healthy" ? "Degraded" : expected;
            string host = worker ? "Workers" : "Server";
            string[] known = ["projection_missing", "projection_pending", "projection_stale", "projection_future",
                "provider_missing", "provider_stale", "provider_degraded", "memories_invalid", "memories_unavailable",
                "tenants_timeout", "tenants_unavailable", "state_store_timeout", "state_store_unavailable"];
            string flags = string.Join(',', known.Where(code => reasons.Contains(code, StringComparer.Ordinal)));
            output.WriteLine($"Readiness phase: {host} expected={expectedStatus} lag={lagging} flags={flags}");
            Assert.True(body.GetProperty("status").GetString() == expectedStatus, host + " readiness status mismatch.");
            JsonElement freshness = body.GetProperty("freshness");
            Assert.True(freshness.ValueKind == JsonValueKind.Object);
            if (worker)
            {
                reasons.Contains("provider_missing", StringComparer.Ordinal).ShouldBeTrue();
                Assert.True(freshness.GetProperty("provider").GetString() == "missing");
                Assert.False(freshness.TryGetProperty("memories", out _));
            }
            if (expected == "Healthy") reasons.Length.ShouldBe(worker ? 1 : 0);
            if (projectionReason is not null) reasons.Contains(projectionReason, StringComparer.Ordinal).ShouldBeTrue();
            if (expected != "Unhealthy")
            {
                foreach (string dependency in new[] { "state_store", "dapr_sidecar", "eventstore", "catalog" })
                {
                    Assert.True(freshness.GetProperty(dependency).GetString() == "current", dependency);
                }
                Assert.True(tenantsDown ? freshness.GetProperty("tenants").GetString() is "unavailable" or "timeout"
                    : freshness.GetProperty("tenants").GetString() == "current");
                string projection = projectionReason switch
                {
                    "projection_missing" => "missing",
                    "projection_stale" => "stale",
                    _ => "current",
                };
                Assert.True(freshness.GetProperty("projection").GetString() == projection);
                if (!worker)
                {
                    Assert.True(freshness.GetProperty("memories").GetString() == "current");
                }
                if (projectionReason == "projection_missing")
                {
                    Assert.True(freshness.GetProperty("provider").GetString() == "missing");
                    reasons.Contains("provider_missing", StringComparer.Ordinal).ShouldBeTrue();
                }
                if (projection == "current")
                {
                    if (!worker)
                    {
                        Assert.True(freshness.GetProperty("provider").GetString() == "current");
                    }
                    lagging.ShouldBe(projectionReason == "projection_lag");
                    reasons.Length.ShouldBe((worker ? 1 : 0) + (tenantsDown ? 1 : 0) + (projectionReason is null ? 0 : 1));
                }
                reasons.Any(reason => reason is "tenants_unavailable" or "tenants_timeout").ShouldBe(tenantsDown);
            }
            else
            {
                reasons.Any(reason => reason is "state_store_unavailable" or "state_store_timeout").ShouldBeTrue();
            }
            client.DefaultRequestHeaders.Clear();
            using HttpResponseMessage alive = await client.GetAsync("/alive", deadline.Token).ConfigureAwait(true);
            alive.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
    }
}
