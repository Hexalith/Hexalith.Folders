using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;

using Hexalith.Folders.AdapterCore;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Hexalith.Folders.HostSecurity;

/// <summary>Rejects inbound Bearer credentials received over non-HTTPS, non-loopback HTTP transport before authentication runs.</summary>
internal static class BearerTransportGuardExtensions
{
    private const string ServerTestHostTypeName = "Microsoft.AspNetCore.TestHost.TestServer";

    /// <summary>Rejects inbound requests carrying a <c>Bearer</c> authorization credential on non-HTTPS non-loopback transport.</summary>
    /// <param name="app">The application pipeline builder.</param>
    /// <param name="onRejected">Optional canonical handler invoked before falling back to the default metadata-only problem response; returns <see langword="true"/> when a response was written.</param>
    /// <returns>The same builder for chaining.</returns>
    public static IApplicationBuilder UseBearerTransportGuard(
        this IApplicationBuilder app,
        Func<HttpContext, Task<bool>>? onRejected = null)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.Use(async (context, next) =>
        {
            if (HasBearerAuthorization(context.Request.Headers.Authorization)
                && !IsAllowedBearerTransport(context))
            {
                if (onRejected is not null && await onRejected(context).ConfigureAwait(false))
                {
                    return;
                }

                await WriteDefaultUnauthorizedProblemAsync(context).ConfigureAwait(false);
                return;
            }

            await next(context).ConfigureAwait(false);
        });
    }

    private static Task WriteDefaultUnauthorizedProblemAsync(HttpContext context)
    {
        string correlationId = ActivityTraceId.CreateRandom().ToString();
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers[HeaderNames.CacheControl] = "no-store";
        context.Response.Headers[HeaderNames.WWWAuthenticate] = "Bearer";
        context.Response.ContentType = "application/problem+json";

        var payload = new
        {
            type = "https://hexalith.dev/errors/folders/authentication_denied",
            title = "Authentication required.",
            status = StatusCodes.Status401Unauthorized,
            category = "authentication_failure",
            code = "authentication_denied",
            message = "Bearer credentials require HTTPS or loopback transport.",
            correlationId,
            retryable = false,
            clientAction = "no_action",
            details = new
            {
                visibility = "metadata_only",
                retryReasonCode = "authentication_denied",
                reasonCategory = "authentication_failure",
                evidenceSource = "http_boundary",
            },
        };

        return JsonSerializer.SerializeAsync(context.Response.Body, payload, cancellationToken: context.RequestAborted);
    }

    private static bool HasBearerAuthorization(StringValues authorizationHeaders)
    {
        for (int index = 0; index < authorizationHeaders.Count; index++)
        {
            string? raw = authorizationHeaders[index];
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            foreach (string segment in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                ReadOnlySpan<char> trimmed = segment.AsSpan().TrimStart();
                if (trimmed.Equals("Bearer", StringComparison.OrdinalIgnoreCase)
                    || (trimmed.StartsWith("Bearer", StringComparison.OrdinalIgnoreCase)
                        && trimmed.Length > 6
                        && char.IsWhiteSpace(trimmed[6])))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsAllowedBearerTransport(HttpContext context)
    {
        if (context.Request.IsHttps)
        {
            return true;
        }

        if (!context.Request.Host.HasValue)
        {
            return false;
        }

        string host = context.Request.Host.Host;
        int? port = context.Request.Host.Port;
        string formattedHost = host.Contains(':', StringComparison.Ordinal) && !host.StartsWith('[')
            ? $"[{host}]"
            : host;
        string candidateUriString = port.HasValue
            ? $"http://{formattedHost}:{port.Value.ToString(CultureInfo.InvariantCulture)}/"
            : $"http://{formattedHost}/";
        if (!Uri.TryCreate(candidateUriString, UriKind.Absolute, out Uri? candidateUri)
            || !BearerTransportPolicy.IsAllowed(candidateUri))
        {
            return false;
        }

        IPAddress? remote = context.Connection.RemoteIpAddress;
        IPAddress? local = context.Connection.LocalIpAddress;

        if (remote is not null && !BearerTransportPolicy.IsLoopbackAddress(remote))
        {
            return false;
        }

        if (local is not null && !BearerTransportPolicy.IsLoopbackAddress(local))
        {
            return false;
        }

        if (remote is null || local is null)
        {
            IServer? server = context.RequestServices.GetService<IServer>();
            return string.Equals(server?.GetType().FullName, ServerTestHostTypeName, StringComparison.Ordinal);
        }

        return true;
    }
}
