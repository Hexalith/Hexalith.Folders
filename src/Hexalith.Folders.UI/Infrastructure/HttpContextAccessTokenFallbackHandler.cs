using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Claims;

using Hexalith.FrontComposer.Shell.Services.Auth;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;

namespace Hexalith.Folders.UI.Infrastructure;

/// <summary>
/// Inner fallback delegating handler that attaches a non-expired <c>access_token</c> from the
/// active HTTP request's authentication properties when no <c>Authorization</c> header was attached
/// by <see cref="FrontComposerGatewayAuthorizationHandler"/>.
/// </summary>
/// <remarks>
/// Runs after <see cref="BearerTokenDelegatingHandler"/> (transport + circuit rate-limit guard) and
/// <see cref="FrontComposerGatewayAuthorizationHandler"/> (session-bound token relay). Never falls
/// back during interactive Blazor circuits or for principals carrying a
/// <see cref="FrontComposerTokenSession.ClaimType"/> claim so revoked or expired FrontComposer
/// sessions cannot resurrect cookie-stored tokens.
/// </remarks>
internal sealed class HttpContextAccessTokenFallbackHandler : DelegatingHandler
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly CircuitServicesAccessor? _circuitServicesAccessor;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="HttpContextAccessTokenFallbackHandler"/> class.
    /// </summary>
    /// <param name="httpContextAccessor">Accessor for the current HTTP request context.</param>
    /// <param name="circuitServicesAccessor">Optional FrontComposer circuit-services accessor.</param>
    /// <param name="timeProvider">Optional clock used to reject expired cookie token properties.</param>
    public HttpContextAccessTokenFallbackHandler(
        IHttpContextAccessor httpContextAccessor,
        CircuitServicesAccessor? circuitServicesAccessor = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(httpContextAccessor);
        _httpContextAccessor = httpContextAccessor;
        _circuitServicesAccessor = circuitServicesAccessor;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Headers.Authorization is null
            && _circuitServicesAccessor?.Services is null
            && _httpContextAccessor.HttpContext is { } httpContext
            && !HasFrontComposerTokenSessionClaim(httpContext.User))
        {
            AuthenticateResult result = await httpContext.AuthenticateAsync().ConfigureAwait(false);
            if (result.Succeeded
                && result.Principal?.Identity?.IsAuthenticated == true
                && !HasFrontComposerTokenSessionClaim(result.Principal)
                && !IsExpired(result.Properties, _timeProvider))
            {
                string? token = result.Properties?.GetTokenValue("access_token");
                if (!string.IsNullOrWhiteSpace(token))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                }
            }
        }

        return await base
            .SendAsync(request, cancellationToken)
            .ConfigureAwait(false);
    }

    private static bool HasFrontComposerTokenSessionClaim(ClaimsPrincipal? principal)
        => principal?.HasClaim(static c => string.Equals(c.Type, FrontComposerTokenSession.ClaimType, StringComparison.Ordinal)) == true;

    private static bool IsExpired(AuthenticationProperties? properties, TimeProvider timeProvider)
    {
        if (properties?.GetTokenValue("expires_at") is not { } expiresAt)
        {
            return false;
        }

        return !DateTimeOffset.TryParse(
                expiresAt,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset expiry)
            || expiry <= timeProvider.GetUtcNow();
    }
}
