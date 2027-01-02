using System.Buffers;
using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hexalith.Folders.Ingress;

/// <summary>Bounds request work before any request deserializer or application handler.</summary>
internal static class FoldersIngress
{
    /// <summary>Enrolls host limits while retaining any existing platform quotas.</summary>
    /// <param name="services">The host service collection.</param>
    /// <param name="configuration">The host configuration.</param>
    /// <param name="permits">The default per-identity sliding-window permit limit.</param>
    /// <param name="windowSeconds">The default sliding-window duration in seconds.</param>
    /// <param name="concurrency">The default concurrent HTTP request limit.</param>
    /// <param name="bodyLimit">The maximum allowed request body size in bytes.</param>
    /// <param name="actorClaim">The primary actor claim type used to partition authenticated callers.</param>
    /// <param name="usePlatformIdentityQuota">Optional predicate identifying verified requests whose identity quota or exemption is owned by the chained platform limiter.</param>
    /// <param name="isPlatformExempt">Optional predicate identifying verified requests that are exempt from host concurrency and identity limits when a platform limiter is chained.</param>
    /// <param name="usePriorOnRejected">Optional predicate identifying requests that preserve a pre-existing host <see cref="RateLimiterOptions.OnRejected"/> handler.</param>
    /// <param name="isAppChannel">Optional predicate identifying loopback Dapr app-channel requests so public traffic cannot starve callback concurrency.</param>
    internal static void AddFoldersIngress(
        this IServiceCollection services,
        IConfiguration configuration,
        int permits = 1_000,
        int windowSeconds = 60,
        int concurrency = 100,
        int bodyLimit = 65_536,
        string actorClaim = ClaimTypes.NameIdentifier,
        Func<HttpContext, bool>? usePlatformIdentityQuota = null,
        Func<HttpContext, bool>? isPlatformExempt = null,
        Func<HttpContext, bool>? usePriorOnRejected = null,
        Func<HttpContext, bool>? isAppChannel = null)
    {
        services.AddOptions<FoldersServerIngressOptions>().Configure(options =>
        {
            options.PermitLimit = permits;
            options.WindowSeconds = windowSeconds;
            options.ConcurrencyLimit = concurrency;
            options.MaxRequestBodySize = bodyLimit;
            configuration.GetSection("Folders:Ingress").Bind(options);
        }).Validate(options => options.PermitLimit > 0 && options.WindowSeconds > 0 && options.ConcurrencyLimit > 0 && options.InteractiveConcurrencyLimit > 0
            && options.TimeoutSeconds > 0 && options.RequestHeadersTimeoutSeconds > 0
            && options.MaxRequestBodySize > 0 && options.MaxRequestBodySize <= bodyLimit, "Invalid ingress limits.")
            .ValidateOnStart();

        services.AddOptions<KestrelServerOptions>().Configure<IOptions<FoldersServerIngressOptions>>((server, settings) =>
        {
            server.Limits.MaxRequestBodySize = settings.Value.MaxRequestBodySize;
            server.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(settings.Value.RequestHeadersTimeoutSeconds);
            server.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(60);
            server.Limits.MinRequestBodyDataRate = new MinDataRate(240, TimeSpan.FromSeconds(5));
        });

        services.AddRequestTimeouts();
        services.AddOptions<RequestTimeoutOptions>().Configure<IOptions<FoldersServerIngressOptions>>((timeouts, settings) =>
            timeouts.DefaultPolicy = new RequestTimeoutPolicy
            {
                Timeout = TimeSpan.FromSeconds(settings.Value.TimeoutSeconds),
                TimeoutStatusCode = StatusCodes.Status408RequestTimeout,
                WriteTimeoutResponse = context => RejectAsync(context, StatusCodes.Status408RequestTimeout),
            });

        services.AddRateLimiter();
        bool hasPlatformLimiter = false;
        services.AddSingleton(sp => CreateIdentityLimiter(
            sp.GetRequiredService<IOptions<FoldersServerIngressOptions>>().Value,
            actorClaim,
            usePlatformIdentityQuota is null
                ? null
                : context => Volatile.Read(ref hasPlatformLimiter) && usePlatformIdentityQuota(context)));
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<FoldersServerIngressOptions>, PartitionedRateLimiter<HttpContext>>(
            (limiter, settings, identity) =>
        {
            FoldersServerIngressOptions limits = settings.Value;
            PartitionedRateLimiter<HttpContext>? platform = limiter.GlobalLimiter;
            bool hasPlatform = platform is not null;
            Volatile.Write(ref hasPlatformLimiter, hasPlatform);
            var global = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                IsProbe(context)
                    ? RateLimitPartition.GetNoLimiter("probe")
                    : hasPlatform && isPlatformExempt?.Invoke(context) == true
                        ? RateLimitPartition.GetNoLimiter("exempt")
                        : isAppChannel?.Invoke(context) == true
                            ? RateLimitPartition.GetConcurrencyLimiter("app-channel", _ => new ConcurrencyLimiterOptions
                            {
                                PermitLimit = limits.ConcurrencyLimit,
                                QueueLimit = 0,
                            })
                            : RateLimitPartition.GetConcurrencyLimiter(IsInteractive(context) ? "interactive" : "http", kind => new ConcurrencyLimiterOptions
                            {
                                PermitLimit = kind == "interactive" ? limits.InteractiveConcurrencyLimit : limits.ConcurrencyLimit,
                                QueueLimit = 0,
                            }));
            limiter.GlobalLimiter = platform is not null
                ? PartitionedRateLimiter.CreateChained(global, identity, platform)
                : PartitionedRateLimiter.CreateChained(global, identity);
            Func<OnRejectedContext, CancellationToken, ValueTask>? priorOnRejected = limiter.OnRejected;
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.OnRejected = (rejection, cancellationToken) =>
            {
                if (priorOnRejected is not null && usePriorOnRejected?.Invoke(rejection.HttpContext) == true)
                {
                    return priorOnRejected(rejection, cancellationToken);
                }

                double seconds = rejection.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retry)
                    ? Math.Max(1, Math.Ceiling(retry.TotalSeconds)) : limits.WindowSeconds;
                rejection.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                return new ValueTask(RejectAsync(rejection.HttpContext, StatusCodes.Status429TooManyRequests));
            };
        });
    }

    private static PartitionedRateLimiter<HttpContext> CreateIdentityLimiter(
        FoldersServerIngressOptions limits,
        string actorClaim,
        Func<HttpContext, bool>? bypassIdentity)
        => PartitionedRateLimiter.Create<HttpContext, (bool IsBypassed, bool IsAuthenticated, string? Scheme, string? Tenant, string? Actor)>(context =>
        {
            if (IsProbe(context) || bypassIdentity?.Invoke(context) == true)
            {
                return RateLimitPartition.GetNoLimiter((true, false, (string?)null, (string?)null, (string?)null));
            }

            ClaimsIdentity? verified = context.User.Identities.FirstOrDefault(static user => user.IsAuthenticated);
            string? scheme = verified?.AuthenticationType;
            string? tenant = verified?.FindFirst("eventstore:tenant")?.Value ?? verified?.FindFirst("tenant_id")?.Value;
            string? actor = verified?.FindFirst(actorClaim)?.Value
                ?? verified?.FindFirst(actorClaim == "sub" ? ClaimTypes.NameIdentifier : "sub")?.Value
                ?? verified?.FindFirst("eventstore:workload")?.Value;
            if (verified is not null)
            {
                if (context.GetEndpoint()?.Metadata.GetMetadata<FoldersSubscription>() is { } subscription)
                {
                    actor = subscription.Name;
                }

                if (string.Equals(scheme, "EventStoreSidecarChannel", StringComparison.Ordinal)
                    && verified.FindFirst("eventstore:channel")?.Value is { Length: > 0 } channel)
                {
                    tenant ??= channel;
                    actor ??= (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? channel;
                }
            }

            return RateLimitPartition.GetSlidingWindowLimiter((false, verified is not null, scheme, tenant, actor), _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = limits.PermitLimit,
                Window = TimeSpan.FromSeconds(limits.WindowSeconds),
                SegmentsPerWindow = 6,
                QueueLimit = 0,
            });
        });

    // SignalR owns transport lifetimes. Negotiation and short sends retain the ordinary request deadline.
    private static bool IsInteractive(HttpContext context)
        => (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsConnect(context.Request.Method))
            && context.GetEndpoint()?.Metadata.GetMetadata<HubMetadata>() is not null
            && context.GetEndpoint()?.Metadata.GetMetadata<NegotiateMetadata>() is null;

    /// <summary>Applies admission, deadline and body limits after authentication.</summary>
    internal static void UseFoldersIngress(this IApplicationBuilder app, Func<HttpRequest, int?>? overrideLimit = null,
        Action<HttpContext>? deferLimit = null)
    {
        app.UseRateLimiter();
        app.UseFoldersRequestLimits(overrideLimit, deferLimit);
    }

    /// <summary>Applies deadlines and body bounds where the host already enrolled the shared limiter.</summary>
    internal static void UseFoldersRequestLimits(this IApplicationBuilder app, Func<HttpRequest, int?>? overrideLimit = null,
        Action<HttpContext>? deferLimit = null)
    {
        int defaultLimit = app.ApplicationServices.GetRequiredService<IOptions<FoldersServerIngressOptions>>().Value.MaxRequestBodySize;
        app.UseWhen(static context => !IsInteractive(context), branch =>
        {
            branch.UseRequestTimeouts();
            branch.Use(async (context, next) =>
            {
                HttpRequest request = context.Request;
                int limit = overrideLimit?.Invoke(request) ?? defaultLimit;
                if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
                {
                    feature.MaxRequestBodySize = limit;
                }

                async Task TooLargeAsync()
                {
                    if (deferLimit is null)
                    {
                        await RejectAsync(context, StatusCodes.Status413PayloadTooLarge).ConfigureAwait(false);
                        return;
                    }

                    // The candidate seam must audit authorization before disclosing the limit.
                    deferLimit(context);
                    await next(context).ConfigureAwait(false);
                }

                if (request.ContentLength > limit)
                {
                    await TooLargeAsync().ConfigureAwait(false);
                    return;
                }

                if (context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == false)
                {
                    await next(context).ConfigureAwait(false);
                    return;
                }

                // Includes unknown-length HTTP/1 chunked and HTTP/2 bodies. Never spill private data to disk.
                Stream original = request.Body;
                using var buffer = new MemoryStream();
                bool fits;
                try
                {
                    fits = await CopyBoundedAsync(original, buffer, limit, context.RequestAborted).ConfigureAwait(false);
                }
                catch (Microsoft.AspNetCore.Http.BadHttpRequestException ex) when (ex.StatusCode == 413)
                {
                    fits = false;
                }
                catch (Microsoft.AspNetCore.Http.BadHttpRequestException ex) when (ex.StatusCode == 408)
                {
                    await RejectAsync(context, ex.StatusCode).ConfigureAwait(false);
                    return;
                }

                if (!fits)
                {
                    await TooLargeAsync().ConfigureAwait(false);
                    return;
                }

                buffer.Position = 0;
                request.Body = buffer;
                try
                {
                    await next(context).ConfigureAwait(false);
                }
                finally
                {
                    request.Body = original;
                }
            });
        });
    }

    private static async Task<bool> CopyBoundedAsync(Stream source, Stream destination, int remaining, CancellationToken token)
    {
        byte[] chunk = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            while (true)
            {
                int read = await source.ReadAsync(chunk.AsMemory(0, Math.Min(chunk.Length, remaining + 1)), token).ConfigureAwait(false);
                if (read == 0) return true;
                if (read > remaining) return false;
                destination.Write(chunk, 0, read);
                remaining -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk, clearArray: true);
        }
    }

    private static bool IsProbe(HttpContext context)
        => HttpMethods.IsGet(context.Request.Method)
            && context.Request.Path.Value is "/health" or "/alive" or "/ready"
            && context.Request.ContentLength is null or 0
            && !context.Request.Headers.ContainsKey("Transfer-Encoding")
            && context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != true;

    private static Task RejectAsync(HttpContext context, int status)
    {
        var problem = Problem(status);
        // Bind the safe generated response identifier to the existing request trace.
        System.Diagnostics.Activity.Current?.SetTag("folders.ingress.correlation_id", problem.Extensions["correlationId"]);
        System.Diagnostics.Activity.Current?.SetTag("folders.ingress.status", status);
        return Results.Problem(problem).ExecuteAsync(context);
    }

    /// <summary>Creates the same SDK-compatible denial for ingress and interactive UI reads.</summary>
    internal static Microsoft.AspNetCore.Mvc.ProblemDetails Problem(int status)
    {
        (string category, string code, string message) = status switch
        {
            429 => ("provider_rate_limited", "provider_rate_limited", "Request rate limited."),
            408 => ("query_timeout", "query_timeout", "Request timed out."),
            _ => ("input_limit_exceeded", "c4_input_limit_exceeded", "Request body exceeds the allowed size."),
        };
        return TypedResults.Problem(type: $"https://hexalith.dev/errors/folders/{code}", title: message, statusCode: status,
            extensions: new Dictionary<string, object?>
            {
                ["category"] = category,
                ["correlationId"] = System.Diagnostics.ActivityTraceId.CreateRandom().ToString(),
                ["code"] = code,
                ["message"] = message,
                ["retryable"] = status != 413,
                ["clientAction"] = status == 429 ? "retry" : "revise_request",
                ["details"] = new { visibility = "redacted" },
            }).ProblemDetails;
    }
}
