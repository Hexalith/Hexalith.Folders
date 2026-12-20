using System.Net;

namespace Hexalith.Folders.Workers.Tests;

/// <summary>Simulates bounded sidecar invocation results without contacting external services.</summary>
internal sealed class ReadinessProbeHandler : HttpMessageHandler
{
    internal string? TenantsFault { get; set; }
    internal bool EventStoreUnavailable { get; set; }
    internal string SearchBody { get; set; } = """{"schemaVersion":1,"status":"Healthy","entries":{}}""";
    internal string SearchMediaType { get; set; } = "application/json";
    internal int SearchRequests;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        switch (request.RequestUri!.AbsolutePath)
        {
            case "/v1.0/invoke/eventstore/method/ready":
                if (EventStoreUnavailable)
                {
                    throw new HttpRequestException("private-payload");
                }
                break;
            case "/v1.0/invoke/tenants/method/ready":
                if (TenantsFault == "cached")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Headers = { Age = TimeSpan.Zero },
                        Content = new StringContent("Healthy"),
                    };
                }
                if (TenantsFault == "timeout")
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
                }
                if (TenantsFault is not null)
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(TenantsFault, System.Text.Encoding.UTF8,
                            TenantsFault.StartsWith('{') ? "application/json" : "text/plain"),
                    };
                }
                break;
            case "/v1.0/invoke/memories/method/api/v1/health":
                Interlocked.Increment(ref SearchRequests);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(SearchBody, System.Text.Encoding.UTF8, SearchMediaType),
                };
            default:
                throw new InvalidOperationException();
        }

        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Healthy") };
    }
}
