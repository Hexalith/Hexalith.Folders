using System.Globalization;
using System.Net;

using Hexalith.Folders.AdapterCore;
using Hexalith.Folders.Client;
using Hexalith.FrontComposer.Shell.Services.Auth;

using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Hexalith.Folders.UI.Infrastructure;

/// <summary>Observes the Server's protected readiness through the current operator's session.</summary>
/// <param name="clients">Factory for the bounded, non-redirecting bearer transport.</param>
/// <param name="options">The same trusted Server destination as the console's SDK client.</param>
/// <param name="accessor">The authenticated request supplying the operator session.</param>
/// <param name="tokenProvider">FrontComposer token provider resolving session-bound access tokens.</param>
/// <param name="timeProvider">Clock used to reject expired non-session cookie token properties.</param>
internal sealed class ServerReadinessCheck(
    IHttpClientFactory clients,
    IOptions<FoldersClientOptions> options,
    IHttpContextAccessor accessor,
    FrontComposerAccessTokenProvider tokenProvider,
    TimeProvider timeProvider) : IHealthCheck
{
    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (accessor.HttpContext is not { } session
                || !await HasActiveSessionTokenAsync(session, cancellationToken).ConfigureAwait(false))
            {
                return HealthCheckResult.Unhealthy("session_denied");
            }

            Uri? address = options.Value.BaseAddress;
            if (address is null
                || !BearerTransportPolicy.IsAllowed(address)
                || address.UserInfo.Length != 0
                || address.Query.Length != 0
                || address.Fragment.Length != 0)
            {
                return HealthCheckResult.Unhealthy("server_unavailable");
            }

            Uri readyUri = BuildReadinessUri(address);

            using HttpClient client = clients.CreateClient(nameof(ServerReadinessCheck));
            TimeSpan timeout = client.Timeout > TimeSpan.Zero && client.Timeout != Timeout.InfiniteTimeSpan
                ? client.Timeout
                : TimeSpan.FromSeconds(5);
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(timeout);

            using HttpRequestMessage request = new(HttpMethod.Get, readyUri);
            request.Headers.CacheControl = new() { NoCache = true, NoStore = true };
            using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return HealthCheckResult.Unhealthy("session_denied");
            }

            if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.ServiceUnavailable)
                || response.Headers.Contains("Age")
                || !string.Equals(response.Content.Headers.ContentType?.MediaType, "text/plain", StringComparison.OrdinalIgnoreCase)
                || response.Content.Headers.ContentLength > 32)
            {
                return HealthCheckResult.Unhealthy("server_invalid");
            }

            byte[]? body = await ReadBoundedBytesAsync(response.Content, maxBytes: 32, deadline.Token).ConfigureAwait(false);
            if (body is null)
            {
                return HealthCheckResult.Unhealthy("server_invalid");
            }

            return response.StatusCode switch
            {
                HttpStatusCode.OK when body.AsSpan().SequenceEqual("Healthy"u8) => HealthCheckResult.Healthy(),
                HttpStatusCode.OK when body.AsSpan().SequenceEqual("Degraded"u8) => HealthCheckResult.Degraded("server_degraded"),
                HttpStatusCode.ServiceUnavailable when body.AsSpan().SequenceEqual("Unhealthy"u8) => HealthCheckResult.Unhealthy("server_unhealthy"),
                _ => HealthCheckResult.Unhealthy("server_invalid"),
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("server_timeout");
        }
        catch (Exception ex) when (ex is HttpRequestException or OptionsValidationException or IOException or UriFormatException or UnsafeBearerTransportException)
        {
            return HealthCheckResult.Unhealthy("server_unavailable");
        }
    }

    /// <summary>Returns status text or bounded JSON without forwarding upstream response fields.</summary>
    /// <param name="context">The authorized readiness request.</param>
    /// <param name="report">The current checks selected by the Commons readiness tag.</param>
    /// <returns>The response write operation.</returns>
    internal static Task WriteResponseAsync(HttpContext context, HealthReport report)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(report);
        HealthStatus status = report.Status;
        if (!report.Entries.TryGetValue(nameof(ServerReadinessCheck), out HealthReportEntry server))
        {
            status = HealthStatus.Unhealthy;
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
        else if (server.Description == "session_denied")
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        if (context.Request.GetTypedHeaders().Accept?.Any(static type =>
            type.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) && type.Quality != 0) != true)
        {
            context.Response.ContentType = "text/plain; charset=utf-8";
            return context.Response.WriteAsync(status.ToString(), context.RequestAborted);
        }

        (string? reason, string freshness) = server.Description switch
        {
            "server_degraded" => ("server_degraded", "current"),
            "server_unhealthy" => ("server_unhealthy", "current"),
            "server_timeout" => ("server_timeout", "timeout"),
            "server_invalid" => ("server_invalid", "invalid"),
            _ when server.Status == HealthStatus.Healthy => (null, "current"),
            _ => ("server_unavailable", "unavailable"),
        };
        List<string> reasons = [];
        if (reason is not null)
        {
            reasons.Add(reason);
        }

        if (report.Entries.Any(static entry =>
            entry.Key != nameof(ServerReadinessCheck)
            && entry.Value.Status != HealthStatus.Healthy))
        {
            reasons.Add("dependency_unavailable");
        }

        return context.Response.WriteAsJsonAsync(new
        {
            status = status.ToString(),
            reasons,
            freshness = new { server = freshness },
        }, context.RequestAborted);
    }

    /// <summary>Writes a fail-fast busy response when concurrent readiness probes exceed the host cap.</summary>
    /// <param name="context">The authorized readiness request.</param>
    /// <returns>The response write operation.</returns>
    internal static Task WriteBusyResponseAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers.CacheControl = "no-store";
        if (context.Request.GetTypedHeaders().Accept?.Any(static type =>
            type.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) && type.Quality != 0) == true)
        {
            return context.Response.WriteAsJsonAsync(new
            {
                status = nameof(HealthStatus.Unhealthy),
                reasons = new[] { "probe_busy" },
                freshness = new Dictionary<string, string>(StringComparer.Ordinal),
            }, context.RequestAborted);
        }

        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync(nameof(HealthStatus.Unhealthy), context.RequestAborted);
    }

    private async Task<bool> HasActiveSessionTokenAsync(HttpContext session, CancellationToken cancellationToken)
    {
        if (session.User.HasClaim(static c => string.Equals(c.Type, FrontComposerTokenSession.ClaimType, StringComparison.Ordinal)))
        {
            try
            {
                string? sessionToken = await tokenProvider.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
                return !string.IsNullOrWhiteSpace(sessionToken);
            }
            catch (FrontComposerAuthenticationException)
            {
                return false;
            }
        }

        AuthenticateResult result = await session.AuthenticateAsync().ConfigureAwait(false);
        if (!result.Succeeded
            || result.Principal?.Identity?.IsAuthenticated != true
            || result.Principal.HasClaim(static c => string.Equals(c.Type, FrontComposerTokenSession.ClaimType, StringComparison.Ordinal)))
        {
            return false;
        }

        if (result.Properties?.GetTokenValue("expires_at") is { } expiresAt
            && (!DateTimeOffset.TryParse(
                    expiresAt,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out DateTimeOffset expiry)
                || expiry <= timeProvider.GetUtcNow()))
        {
            return false;
        }

        return !string.IsNullOrWhiteSpace(result.Properties?.GetTokenValue("access_token"));
    }

    private static Uri BuildReadinessUri(Uri baseAddress)
    {
        string normalizedPath = baseAddress.AbsolutePath.EndsWith('/')
            ? baseAddress.AbsolutePath
            : baseAddress.AbsolutePath + "/";
        UriBuilder builder = new(baseAddress)
        {
            Path = normalizedPath + "ready",
            Query = string.Empty,
            Fragment = string.Empty,
        };
        return builder.Uri;
    }

    private static async Task<byte[]?> ReadBoundedBytesAsync(HttpContent content, int maxBytes, CancellationToken cancellationToken)
    {
        Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            byte[] buffer = new byte[maxBytes + 1];
            int total = 0;
            while (total < buffer.Length)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    return buffer[..total];
                }

                total += read;
            }

            return null;
        }
    }
}
