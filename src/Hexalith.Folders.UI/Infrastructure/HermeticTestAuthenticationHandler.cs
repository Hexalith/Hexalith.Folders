using System.Security.Claims;
using System.Text.Encodings.Web;

using Hexalith.Commons.ServiceDefaults;

using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexalith.Folders.UI.Infrastructure;

/// <summary>
/// Authentication handler used by the Development/Test-only hermetic-test path. Accepts the fixed
/// <see cref="CompositionRoot.HermeticTestStaticToken"/> bearer token and surfaces a fixed
/// <c>tenant_id=tenant-a</c>/<c>NameIdentifier=user-a</c> principal.
/// </summary>
/// <remarks>
/// Retained locally in <c>Hexalith.Folders.UI</c> as a gated Development/Test-only seam because
/// <c>HermeticTestAuthenticationHandler</c> is not yet shipped in <c>Hexalith.FrontComposer.* 6.6.1</c>
/// (tracked upstream in <c>Hexalith.FrontComposer#60</c>). Boot guards in
/// <see cref="CompositionRoot"/> reject this mode outside <c>Development</c> and <c>Test</c>.
/// </remarks>
internal sealed class HermeticTestAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="HermeticTestAuthenticationHandler"/> class.
    /// </summary>
    /// <param name="options">The authentication scheme options monitor.</param>
    /// <param name="logger">The logger factory.</param>
    /// <param name="encoder">The URL encoder.</param>
    public HermeticTestAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    /// <inheritdoc />
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? authorization = Request.Headers.Authorization;
        if (string.IsNullOrWhiteSpace(authorization))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        const string prefix = "Bearer ";
        if (!authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        string token = authorization[prefix.Length..].Trim();
        if (!string.Equals(token, CompositionRoot.HermeticTestStaticToken, StringComparison.Ordinal))
        {
            return Task.FromResult(AuthenticateResult.Fail("Hermetic-test token mismatch."));
        }

        Claim[] claims =
        [
            new Claim("tenant_id", CompositionRoot.HermeticTestTenantId),
            new Claim(ClaimTypes.NameIdentifier, CompositionRoot.HermeticTestUserId),
        ];
        ClaimsIdentity identity = new(claims, Scheme.Name);
        ClaimsPrincipal principal = new(identity);
        AuthenticationProperties properties = new();
        if (Request.Path == new HexalithServiceDefaultsOptions().ReadinessEndpointPath)
        {
            properties.StoreTokens([new AuthenticationToken { Name = "access_token", Value = token }]);
        }

        AuthenticationTicket ticket = new(principal, properties, Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
