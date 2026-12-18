using System.Net;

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

    private static readonly byte[] ProblemJsonPayload =
        """{"type":"https://hexalith.dev/errors/folders/authentication_denied","title":"Authentication required.","status":401,"category":"authentication_failure","code":"authentication_denied","message":"Bearer credentials require HTTPS or loopback transport.","retryable":false,"clientAction":"no_action","details":{"visibility":"metadata_only"}}"""u8
            .ToArray();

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

                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers[HeaderNames.CacheControl] = "no-store";
                context.Response.Headers[HeaderNames.WWWAuthenticate] = "Bearer";
                context.Response.ContentType = "application/problem+json";
                await context.Response.Body.WriteAsync(ProblemJsonPayload, context.RequestAborted).ConfigureAwait(false);
                return;
            }

            await next(context).ConfigureAwait(false);
        });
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

        if (context.Connection.RemoteIpAddress is { } remote && !IsLoopbackIp(remote))
        {
            return false;
        }

        if (context.Connection.LocalIpAddress is { } local && !IsLoopbackIp(local))
        {
            return false;
        }

        if (!context.Request.Host.HasValue || !IsLoopbackHost(context.Request.Host.Host))
        {
            return false;
        }

        if (context.Connection.RemoteIpAddress is null && context.Connection.LocalIpAddress is null)
        {
            IServer? server = context.RequestServices.GetService<IServer>();
            return string.Equals(server?.GetType().FullName, ServerTestHostTypeName, StringComparison.Ordinal);
        }

        return true;
    }

    private static bool IsLoopbackHost(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string candidate = host.Length >= 2 && host[0] == '[' && host[^1] == ']'
            ? host[1..^1]
            : host;
        return IPAddress.TryParse(candidate, out IPAddress? parsed) && IsLoopbackIp(parsed);
    }

    private static bool IsLoopbackIp(IPAddress address)
    {
        IPAddress normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return IPAddress.IsLoopback(normalized);
    }
}
