using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.RateLimiting;

using Hexalith.Folders.Ingress;
using Microsoft.Extensions.Options;

using Hexalith.Folders.AdapterCore;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;

namespace Hexalith.Folders.UI.Infrastructure;

/// <summary>
/// Forwards the OIDC access token captured on the inbound circuit's <see cref="HttpContext"/>
/// onto outbound SDK requests as an <c>Authorization: Bearer &lt;token&gt;</c> header. When no
/// token is available the request is sent without an <c>Authorization</c> header — the Folders
/// server then fails-closed with a canonical 401 / safe-denial envelope, which is the desired
/// behaviour for unauthenticated calls.
/// </summary>
internal sealed class BearerTokenDelegatingHandler : DelegatingHandler
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    private readonly PartitionedRateLimiter<HttpContext>? _limiter;
    private readonly TimeSpan _retryAfter;

    public BearerTokenDelegatingHandler(IHttpContextAccessor httpContextAccessor,
        PartitionedRateLimiter<HttpContext>? limiter = null, IOptions<FoldersServerIngressOptions>? settings = null)
    {
        ArgumentNullException.ThrowIfNull(httpContextAccessor);
        _httpContextAccessor = httpContextAccessor;
        _limiter = limiter;
        _retryAfter = TimeSpan.FromSeconds(settings?.Value.WindowSeconds ?? 60);
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        BearerTransportPolicy.Validate(request.RequestUri);

        // Static rendering has already paid for the HTTP request. Interactive activity may
        // issue many backend reads over the same authenticated SignalR connection.
        if (_limiter is not null && BackendCircuitIdentity.Current.Value is { } principal)
        {
            using RateLimitLease lease = _limiter.AttemptAcquire(new DefaultHttpContext { User = principal });
            if (!lease.IsAcquired)
            {
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Headers = { RetryAfter = new RetryConditionHeaderValue(_retryAfter) },
                    RequestMessage = request,
                    Content = JsonContent.Create(FoldersIngress.Problem(429), new MediaTypeHeaderValue("application/problem+json")),
                };
            }
        }

        HttpContext? httpContext = _httpContextAccessor.HttpContext;
        if (httpContext is not null)
        {
            string? token = await httpContext
                .GetTokenAsync("access_token")
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
        }

        return await base
            .SendAsync(request, cancellationToken)
            .ConfigureAwait(false);
    }
}
