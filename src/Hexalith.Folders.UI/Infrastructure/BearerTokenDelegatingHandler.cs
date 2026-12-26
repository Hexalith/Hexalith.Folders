using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.RateLimiting;

using Hexalith.Folders.AdapterCore;
using Hexalith.Folders.Ingress;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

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

    /// <summary>
    /// Initializes a new instance of the <see cref="BearerTokenDelegatingHandler"/> class.
    /// </summary>
    /// <param name="httpContextAccessor">Accessor for the current request's <see cref="HttpContext"/>.</param>
    /// <param name="limiter">Optional shared identity rate limiter applied to interactive circuit reads.</param>
    /// <param name="settings">Optional ingress options supplying the fallback retry-after window.</param>
    public BearerTokenDelegatingHandler(
        IHttpContextAccessor httpContextAccessor,
        PartitionedRateLimiter<HttpContext>? limiter = null,
        IOptions<FoldersServerIngressOptions>? settings = null)
    {
        ArgumentNullException.ThrowIfNull(httpContextAccessor);
        _httpContextAccessor = httpContextAccessor;
        _limiter = limiter;
        _retryAfter = TimeSpan.FromSeconds(settings?.Value.WindowSeconds ?? 60);
    }

    /// <inheritdoc />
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
                TimeSpan retryAfter = lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retry)
                    ? TimeSpan.FromSeconds(Math.Max(1, Math.Ceiling(retry.TotalSeconds)))
                    : _retryAfter;
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Headers = { RetryAfter = new RetryConditionHeaderValue(retryAfter) },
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
