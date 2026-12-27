using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.RateLimiting;

using Hexalith.Folders.AdapterCore;
using Hexalith.Folders.Ingress;
using Hexalith.FrontComposer.Shell.Services.Auth;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hexalith.Folders.UI.Infrastructure;

/// <summary>
/// Outermost delegating handler for UI-to-Server HTTP requests. Enforces
/// <see cref="BearerTransportPolicy.Validate"/> before any token lookup or header mutation and
/// applies the shared per-user interactive circuit <see cref="PartitionedRateLimiter{TResource}"/>
/// using FrontComposer's <see cref="CircuitServicesAccessor"/>.
/// </summary>
/// <remarks>
/// Composed ahead of <see cref="FrontComposerGatewayAuthorizationHandler"/> and
/// <see cref="HttpContextAccessTokenFallbackHandler"/> so neither token lookup nor backend egress
/// can occur over an unsafe transport URI or past an interactive circuit's rate limit.
/// </remarks>
internal sealed class BearerTokenDelegatingHandler : DelegatingHandler
{
    private readonly CircuitServicesAccessor? _circuitServicesAccessor;
    private readonly PartitionedRateLimiter<HttpContext>? _limiter;
    private readonly TimeSpan _retryAfter;

    /// <summary>
    /// Initializes a new instance of the <see cref="BearerTokenDelegatingHandler"/> class.
    /// </summary>
    /// <param name="circuitServicesAccessor">Optional FrontComposer circuit-services accessor supplying the active circuit's authentication state.</param>
    /// <param name="limiter">Optional shared identity rate limiter applied to interactive circuit reads.</param>
    /// <param name="settings">Optional ingress options supplying the fallback retry-after window.</param>
    public BearerTokenDelegatingHandler(
        CircuitServicesAccessor? circuitServicesAccessor = null,
        PartitionedRateLimiter<HttpContext>? limiter = null,
        IOptions<FoldersServerIngressOptions>? settings = null)
    {
        _circuitServicesAccessor = circuitServicesAccessor;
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
        if (_limiter is not null
            && _circuitServicesAccessor?.Services?.GetService<AuthenticationStateProvider>() is { } authenticationStateProvider)
        {
            AuthenticationState state = await authenticationStateProvider
                .GetAuthenticationStateAsync()
                .ConfigureAwait(false);
            using RateLimitLease lease = _limiter.AttemptAcquire(new DefaultHttpContext { User = state.User });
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

        return await base
            .SendAsync(request, cancellationToken)
            .ConfigureAwait(false);
    }
}
