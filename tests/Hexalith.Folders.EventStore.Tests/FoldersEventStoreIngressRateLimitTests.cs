using System.Net;
using System.Text;

using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.Folders.EventStore;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.EventStore.Tests;

/// <summary>Verifies EventStore ingress limits isolate sidecar callbacks and preserve platform exemptions and AdminReady denials.</summary>
public sealed class FoldersEventStoreIngressRateLimitTests
{
    /// <summary>Proves an anonymous flood never starves verified sidecar callbacks, retired notifications, or actor config, while preserving AdminReady 429 headers.</summary>
    [Fact]
    public async Task AnonymousFloodIsolatesVerifiedSidecarCallbacksAndPreservesPlatformPolicies()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using FoldersEventStoreHostFactory factory = new();
        using WebApplicationFactory<FoldersIdempotencyIntentAdapterCatalog> limited = factory.WithWebHostBuilder(static builder =>
            builder.ConfigureAppConfiguration(static (_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Folders:Ingress:PermitLimit"] = "2",
                })));
        using HttpClient client = limited.CreateClient();

        // Exhaust the anonymous bucket on /swagger/index.html (401, 401, 429 with Retry-After).
        foreach (HttpStatusCode expected in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests })
        {
            using HttpResponseMessage response = await client.GetAsync("/swagger/index.html", token).ConfigureAwait(true);
            response.StatusCode.ShouldBe(expected);
            if (expected == HttpStatusCode.TooManyRequests)
            {
                response.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldNotBeNull().TotalSeconds.ShouldBeInRange(1d, 60d);
            }
        }

        // Verified sidecar-channel discovery callback stays isolated from the exhausted anonymous bucket.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using HttpRequestMessage subscribe = new(HttpMethod.Get, "/dapr/subscribe");
            subscribe.Headers.Add(DaprAppChannelToken.HeaderName, FoldersEventStoreHostFactory.ChannelToken);
            using HttpResponseMessage response = await client.SendAsync(subscribe, token).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (HttpRequestMessage subscribeExhausted = new(HttpMethod.Get, "/dapr/subscribe"))
        {
            subscribeExhausted.Headers.Add(DaprAppChannelToken.HeaderName, FoldersEventStoreHostFactory.ChannelToken);
            using HttpResponseMessage response = await client.SendAsync(subscribeExhausted, token).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldNotBeNull().TotalSeconds.ShouldBeInRange(1d, 60d);
        }

        // Verified retired projection notifications retain EventStore's platform exemption beyond Folders:Ingress:PermitLimit.
        for (int attempt = 0; attempt < 4; attempt++)
        {
            using HttpRequestMessage retired = new(HttpMethod.Post, "/projections/changed")
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
            retired.Headers.Add(DaprAppChannelToken.HeaderName, FoldersEventStoreHostFactory.ChannelToken);
            using HttpResponseMessage response = await client.SendAsync(retired, token).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        // Verified actor-callback metadata endpoints delegate identity quota to EventStore's platform limiter.
        for (int attempt = 0; attempt < 4; attempt++)
        {
            using HttpRequestMessage actorConfig = new(HttpMethod.Get, "/dapr/config");
            actorConfig.Headers.Add(DaprAppChannelToken.HeaderName, FoldersEventStoreHostFactory.ChannelToken);
            using HttpResponseMessage response = await client.SendAsync(actorConfig, token).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        // AdminReady 429 denials preserve EventStore's Cache-Control: no-store empty-body OnRejected contract.
        using (HttpResponseMessage adminReady = await client.GetAsync("/internal/admin/v1/ready", token).ConfigureAwait(true))
        {
            adminReady.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
            adminReady.Headers.CacheControl?.NoStore.ShouldBeTrue();
            (await adminReady.Content.ReadAsByteArrayAsync(token).ConfigureAwait(true)).ShouldBeEmpty();
        }
    }
}
