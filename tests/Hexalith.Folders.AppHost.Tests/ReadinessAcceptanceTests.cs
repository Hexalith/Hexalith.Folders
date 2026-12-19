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

            _ = await RequireHealthyDeliveryAsync(ui).ConfigureAwait(true);
            await RequireTenantsFaultAsync(ui, projectionReason: null).ConfigureAwait(true);
            await RequireDelayedDeliveryAsync(ui).ConfigureAwait(true);
            OperationalStatusCheckpoint retained = await RequireHealthyDeliveryAsync(ui).ConfigureAwait(true);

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
            output.WriteLine("Store timeout reported without losing liveness.");

            var restarted = await fixture.RestartHostsAsync(() => fixture.RequireUiAsync(ui, "Unhealthy", serverStopped: true)).ConfigureAwait(true);
            restarted["folders"].Before.ShouldNotBe(restarted["folders"].After);
            restarted["folders-workers"].Before.ShouldNotBe(restarted["folders-workers"].After);
            await RequireBackendsAsync("Degraded", "projection_missing").ConfigureAwait(true);
            await fixture.RequireUiAsync(ui, "Degraded").ConfigureAwait(true);
            await RequireRetainedCheckpointAsync(retained).ConfigureAwait(true);
            _ = await RequireHealthyDeliveryAsync(ui).ConfigureAwait(true);
            output.WriteLine("Replaced hosts recovered only after new evidence.");
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // Browser diagnostics may include OIDC callback URLs and session state.
            throw new InvalidOperationException("The disposable operator session did not complete its readiness checks.");
        }
    }

    private async Task RequireProbeBoundariesAsync()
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

    private async Task<OperationalStatusCheckpoint> RequireHealthyDeliveryAsync(IPage ui)
    {
        using HttpClient server = fixture.CreateFoldersClient();
        using HttpResponseMessage validation = await server.PostAsJsonAsync("/api/v1/provider-readiness/validations",
            new { providerBindingRef = "operational-provider", requestedCapability = "existing_repository_binding" }, Token).ConfigureAwait(true);
        validation.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await validation.Content.ReadFromJsonAsync<JsonElement>(Token).ConfigureAwait(true);
        Assert.True(result.GetProperty("status").GetString() == "ready");

        string folder = await CreateFolderAsync().ConfigureAwait(true);
        OperationalStatusCheckpoint checkpoint = await DeliverAsync(folder).ConfigureAwait(true);
        await RequireBackendsAsync("Healthy", null).ConfigureAwait(true);
        await fixture.RequireUiAsync(ui, "Healthy").ConfigureAwait(true);
        return checkpoint;
    }

    private async Task<string> CreateFolderAsync()
    {
        string key = FolderDurabilityAcceptanceFixture.NewId();
        using HttpResponseMessage created = await fixture.MutateAsync("/api/v1/folders",
            new { requestSchemaVersion = "v1", folderMetadata = new { displayName = "Readiness acceptance" } }, key).ConfigureAwait(true);
        created.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        return fixture.CreatedFolderId(key);
    }

    private async Task<OperationalStatusCheckpoint> DeliverAsync(string folder)
    {
        // The broker may select a replica. Send the unchanged, retained event through both
        // authenticated production dispatchers to prove the exact processes under observation.
        StreamReadEvent item = (await fixture.ReadStreamAsync(folder).ConfigureAwait(true)).Events.Single();
        ProjectionEventDto source = new(item.EventTypeName, item.Payload, item.SerializationFormat,
            item.SequenceNumber, item.Timestamp, item.CorrelationId!, item.MessageId, item.UserId)
        {
            MetadataVersion = item.MetadataVersion,
            StoredPayloadVersion = item.PayloadVersion,
            GlobalPosition = item.GlobalPosition,
        };
        var dispatch = await fixture.NamedDeliveryAsync(folder, source).ConfigureAwait(true);
        dispatch.Status.ShouldBeOneOf(ProjectionDispatchStatus.Completed, ProjectionDispatchStatus.AlreadyCompleted);
        using HttpResponseMessage worker = await fixture.DeliverRetainedFolderEventAsync(folder, item).ConfigureAwait(true);
        worker.StatusCode.ShouldBe(HttpStatusCode.OK);
        var checkpoint = await fixture.Store.GetAsync<OperationalStatusCheckpoint>("statestore",
            OperationalStatusKeys.Checkpoint(fixture.TenantId, folder), Token).ConfigureAwait(true);
        Assert.True(checkpoint.Value?.Sequence == item.SequenceNumber);
        Assert.False(string.IsNullOrEmpty(checkpoint.Value.IntegrityDigest));
        return checkpoint.Value;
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

    private async Task RequireDelayedDeliveryAsync(IPage ui)
    {
        string folder;
        await fixture.SetBrokerPausedAsync(true).ConfigureAwait(true);
        try
        {
            folder = await CreateFolderAsync().ConfigureAwait(true);
            (await fixture.ReadStreamAsync(folder).ConfigureAwait(true)).Metadata.LatestSequence.ShouldBe(1);
            // The retained stream has advanced, but neither writer has seen that commit.
            // Even before dispatch resumes, the previous success must expire on both hosts.
            await Task.Delay(TimeSpan.FromSeconds(ReadinessAcceptanceFixture.ObservationLifetimeSeconds + 1), Token).ConfigureAwait(true);
            var held = await fixture.Store.GetAsync<OperationalStatusCheckpoint>("statestore",
                OperationalStatusKeys.Checkpoint(fixture.TenantId, folder), Token).ConfigureAwait(true);
            Assert.True(held.Value is null, "Projection already advanced during the broker stall.");
            await RequireBackendsAsync("Degraded", "projection_stale").ConfigureAwait(true);
        }
        finally
        {
            await fixture.SetBrokerPausedAsync(false).ConfigureAwait(true);
        }

        OperationalStatusCheckpoint retained = await DeliverAsync(folder).ConfigureAwait(true);
        await RequireBackendsAsync("Degraded", "projection_lag").ConfigureAwait(true);
        await RequireTenantsFaultAsync(ui, "projection_lag").ConfigureAwait(true);
        await RequireBackendsAsync("Degraded", "projection_stale").ConfigureAwait(true);
        _ = await DeliverAsync(folder).ConfigureAwait(true);
        await RequireRetainedCheckpointAsync(retained).ConfigureAwait(true);
        await RequireBackendsAsync("Degraded", "projection_stale").ConfigureAwait(true);
        output.WriteLine("Delayed commit and expiry observed on both hosts. Duplicate delivery did not renew evidence.");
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
        await RequireBackendsAsync(projectionReason is null ? "Healthy" : "Degraded", projectionReason).ConfigureAwait(true);
        output.WriteLine("Tenants failure and recovery observed on both hosts.");
    }

    private async Task RequireBackendsAsync(string expected, string? projectionReason, bool tenantsDown = false)
    {
        using HttpClient server = fixture.CreateFoldersClient();
        using HttpClient workers = await fixture.CreateWorkersClientAsync().ConfigureAwait(true);
        await Task.WhenAll(CheckAsync(server, false), CheckAsync(workers, true)).ConfigureAwait(true);

        async Task CheckAsync(HttpClient client, bool worker)
        {
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            using HttpRequestMessage request = new(HttpMethod.Get, "/ready");
            request.Headers.Accept.ParseAdd("application/json");
            using HttpResponseMessage response = await client.SendAsync(request, deadline.Token).ConfigureAwait(true);
            response.StatusCode.ShouldBe(expected == "Unhealthy" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(deadline.Token).ConfigureAwait(true);
            // Only Server has validated the binding. Workers must not borrow that observation.
            string expectedStatus = worker && expected == "Healthy" ? "Degraded" : expected;
            Assert.True(body.GetProperty("status").GetString() == expectedStatus);
            JsonElement freshness = body.GetProperty("freshness");
            Assert.True(freshness.ValueKind == JsonValueKind.Object);
            var reasons = body.GetProperty("reasons").EnumerateArray().Select(value => value.GetString()).ToArray();
            if (worker) reasons.Contains("provider_missing", StringComparer.Ordinal).ShouldBeTrue();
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
                if (projectionReason is null)
                {
                    Assert.True(freshness.GetProperty("projection").GetString() == "current");
                    reasons.Contains("projection_lag", StringComparer.Ordinal).ShouldBeFalse();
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
