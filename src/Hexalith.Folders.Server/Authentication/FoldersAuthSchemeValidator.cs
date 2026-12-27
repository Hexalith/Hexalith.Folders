using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Hexalith.Folders.Server.Authentication;

/// <summary>
/// Refuses to start the Folders host outside non-production environments unless the
/// production JWT bearer scheme and OIDC pins are configured before Kestrel binds sockets.
/// </summary>
/// <param name="schemeProvider">Authentication scheme provider inspected for <see cref="JwtBearerHandler"/>.</param>
/// <param name="environment">The hosting environment.</param>
/// <param name="oidcOptions">Validated Folders OIDC options monitor.</param>
/// <param name="jwtOptions">Configured JWT bearer options monitor.</param>
public sealed class FoldersAuthSchemeValidator(
    IAuthenticationSchemeProvider schemeProvider,
    IHostEnvironment environment,
    IOptionsMonitor<FoldersOidcOptions> oidcOptions,
    IOptionsMonitor<JwtBearerOptions> jwtOptions) : IHostedLifecycleService
{
    private static readonly HashSet<string> SupportedAsymmetricAlgorithms = new(StringComparer.Ordinal)
    {
        SecurityAlgorithms.RsaSha256,
        SecurityAlgorithms.RsaSha384,
        SecurityAlgorithms.RsaSha512,
        SecurityAlgorithms.RsaSsaPssSha256,
        SecurityAlgorithms.RsaSsaPssSha384,
        SecurityAlgorithms.RsaSsaPssSha512,
        SecurityAlgorithms.EcdsaSha256,
        SecurityAlgorithms.EcdsaSha384,
        SecurityAlgorithms.EcdsaSha512,
    };

    /// <inheritdoc />
    public Task StartingAsync(CancellationToken cancellationToken)
        => ValidateAsync(cancellationToken);

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
        => ValidateAsync(cancellationToken);

    /// <inheritdoc />
    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task ValidateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (environment.IsDevelopment() || environment.IsEnvironment("Test"))
        {
            return;
        }

        IEnumerable<AuthenticationScheme> schemes = await schemeProvider.GetAllSchemesAsync().ConfigureAwait(false);
        AuthenticationScheme? bearer = schemes.SingleOrDefault(static scheme =>
            string.Equals(scheme.Name, JwtBearerDefaults.AuthenticationScheme, StringComparison.Ordinal)
            && scheme.HandlerType == typeof(JwtBearerHandler));
        if (bearer is null)
        {
            throw new InvalidOperationException(
                "Hexalith.Folders.Server requires the JwtBearerDefaults.AuthenticationScheme JWT bearer scheme outside Development/Test. "
                + "Cookie, hermetic, or unrelated authentication schemes do not satisfy production readiness.");
        }

        FoldersOidcOptions oidc = oidcOptions.CurrentValue;
        JwtBearerOptions jwt = jwtOptions.Get(JwtBearerDefaults.AuthenticationScheme);
        TokenValidationParameters parameters = jwt.TokenValidationParameters;
        List<string> failures = [];

        bool hasAudiencePin = !string.IsNullOrWhiteSpace(parameters.ValidAudience)
            || (parameters.ValidAudiences?.Any(static value => !string.IsNullOrWhiteSpace(value)) ?? false);
        if (string.IsNullOrWhiteSpace(oidc.Audience) || !hasAudiencePin)
        {
            failures.Add("audience pin");
        }

        if (string.IsNullOrWhiteSpace(oidc.ValidIssuer ?? oidc.Authority) || string.IsNullOrWhiteSpace(parameters.ValidIssuer))
        {
            failures.Add("issuer pin");
        }

        bool hasAuthority = !string.IsNullOrWhiteSpace(jwt.Authority);
        bool hasMetadata = !string.IsNullOrWhiteSpace(jwt.MetadataAddress);
        if (!hasAuthority && !hasMetadata)
        {
            failures.Add("authority or metadata address");
        }

        if (hasAuthority && !FoldersAuthenticationServiceCollectionExtensions.TryValidateEndpointUri(jwt.Authority!, allowHttp: false, out _))
        {
            failures.Add("HTTPS authority URI");
        }

        if (hasMetadata && !FoldersAuthenticationServiceCollectionExtensions.TryValidateEndpointUri(jwt.MetadataAddress!, allowHttp: false, out _))
        {
            failures.Add("HTTPS metadata address URI");
        }

        if (!jwt.RequireHttpsMetadata)
        {
            failures.Add("HTTPS metadata requirement");
        }

        if (jwt.MapInboundClaims)
        {
            failures.Add("MapInboundClaims=false");
        }

        if (!parameters.ValidateIssuer
            || !parameters.ValidateAudience
            || !parameters.ValidateLifetime
            || !parameters.ValidateIssuerSigningKey
            || !parameters.RequireExpirationTime
            || !parameters.RequireSignedTokens
            || parameters.IgnoreTrailingSlashWhenValidatingAudience
            || parameters.ClockSkew != TimeSpan.FromMinutes(1))
        {
            failures.Add("frozen S-2 token validation parameters");
        }

        string[]? validAlgorithms = parameters.ValidAlgorithms?.ToArray();
        if (validAlgorithms is not { Length: > 0 }
            || validAlgorithms.Any(static algorithm => !SupportedAsymmetricAlgorithms.Contains(algorithm)))
        {
            failures.Add("asymmetric algorithm allowlist");
        }

        if (parameters.IssuerSigningKey is SymmetricSecurityKey
            || (parameters.IssuerSigningKeys?.Any(static key => key is SymmetricSecurityKey) ?? false))
        {
            failures.Add("asymmetric-only signing keys");
        }

        if (failures.Count > 0)
        {
            throw new InvalidOperationException(
                "Hexalith.Folders.Server JWT bearer production readiness is incomplete: "
                + string.Join(", ", failures)
                + ".");
        }
    }
}
