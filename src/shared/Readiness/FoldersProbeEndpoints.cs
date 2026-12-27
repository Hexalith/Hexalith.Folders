using Hexalith.Commons.ServiceDefaults;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Hexalith.Folders.Readiness;

/// <summary>
/// Maps Folders liveness and readiness probe endpoints using <see cref="HexalithServiceDefaultsOptions"/>
/// and <see cref="HexalithServiceDefaults.CreateHealthStatusCodes"/> with explicit authorization policies.
/// </summary>
internal static class FoldersProbeEndpoints
{
    /// <summary>
    /// Maps anonymous <c>/alive</c> and <c>/health</c> liveness probes and a policy-protected <c>/ready</c>
    /// readiness probe. Legacy <c>/health/live</c> and <c>/health/ready</c> compatibility routes are retired.
    /// </summary>
    /// <param name="endpoints">The host endpoint route builder.</param>
    /// <param name="readinessPolicy">The named authorization policy required for the readiness probe.</param>
    /// <param name="configure">Optional overrides for <see cref="HexalithServiceDefaultsOptions"/>.</param>
    /// <returns>The same route builder for chaining.</returns>
    public static IEndpointRouteBuilder MapFoldersProbeEndpoints(
        this IEndpointRouteBuilder endpoints,
        string readinessPolicy,
        Action<HexalithServiceDefaultsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(readinessPolicy);

        HexalithServiceDefaultsOptions options = HexalithServiceDefaultsOptions.Create(configure);
        IDictionary<HealthStatus, int> statusCodes = HexalithServiceDefaults.CreateHealthStatusCodes();

        // I-7 liveness/readiness split: /alive and /health run liveness-tagged checks anonymously,
        // while /ready runs readiness-tagged checks (including MonitoredSnapshotReadinessCheck, which
        // reports HealthStatus.Degraded "degraded-but-serving" as HTTP 200 when projection lag exceeds C2)
        // behind the host's explicit authorization policy.
        endpoints.MapHealthChecks(options.LivenessEndpointPath, new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains(options.LivenessTag),
            ResultStatusCodes = statusCodes,
        }).WithMetadata(new HttpMethodMetadata([HttpMethods.Get]))
            .AllowAnonymous()
            .Add(RejectRequestBody);

        endpoints.MapHealthChecks(options.HealthEndpointPath, new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains(options.LivenessTag),
            ResultStatusCodes = statusCodes,
        }).WithMetadata(new HttpMethodMetadata([HttpMethods.Get]))
            .AllowAnonymous()
            .Add(RejectRequestBody);

        IEndpointConventionBuilder readinessEndpoint = endpoints.MapHealthChecks(options.ReadinessEndpointPath, new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains(options.ReadinessTag),
            ResultStatusCodes = statusCodes,
            ResponseWriter = WriteReadinessAsync,
        }).WithMetadata(new HttpMethodMetadata([HttpMethods.Get]))
            .RequireAuthorization(readinessPolicy);
        readinessEndpoint.Add(RejectRequestBody);
        readinessEndpoint.Add(endpoint =>
        {
            // Limit the whole request, including the independent SDK store and catalog checks.
            RequestDelegate run = endpoint.RequestDelegate!;
            int active = 0;
            endpoint.RequestDelegate = async context =>
            {
                if (Interlocked.Increment(ref active) > 8)
                {
                    Interlocked.Decrement(ref active);
                    context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                    context.Response.Headers.CacheControl = "no-store";
                    await RespondAsync(context, HealthStatus.Unhealthy, ["probe_busy"], new()).ConfigureAwait(false);
                    return;
                }

                try
                {
                    await run(context).ConfigureAwait(false);
                }
                finally
                {
                    Interlocked.Decrement(ref active);
                }
            };
        });

        return endpoints;
    }

    private static void RejectRequestBody(EndpointBuilder endpoint)
    {
        RequestDelegate run = endpoint.RequestDelegate!;
        endpoint.RequestDelegate = context =>
        {
            if (HasRequestBody(context))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers.CacheControl = "no-store";
                return Task.CompletedTask;
            }

            return run(context);
        };
    }

    private static bool HasRequestBody(HttpContext context)
        => context.Request.ContentLength is > 0
            || context.Request.Headers.ContainsKey("Transfer-Encoding")
            || context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true;

    private static Task WriteReadinessAsync(HttpContext context, HealthReport report)
    {
        List<string> reasons = [];
        Dictionary<string, string> freshness = new(StringComparer.Ordinal);
        void Add(string name, ObservationState observation)
        {
            string value = observation.ToString().ToLowerInvariant();
            freshness[name] = value;
            if (observation != ObservationState.Current)
            {
                reasons.Add($"{name}_{value}");
            }
        }

        HealthStatus status = report.Status;
        if (report.Entries.TryGetValue("monitored-snapshots", out HealthReportEntry monitored)
            && monitored.Data.TryGetValue(nameof(ReadinessSnapshotState), out object? state)
            && state is ReadinessSnapshotState snapshot)
        {
            Add("dapr_sidecar", snapshot.Dapr);
            Add("eventstore", snapshot.EventStore);
            Add("tenants", snapshot.Tenants);
            if (snapshot.Memories is { } memories)
            {
                Add("memories", memories);
            }

            Add("projection", snapshot.Projection);
            Add("provider", snapshot.Provider);
            if (snapshot.ExcessLag)
            {
                reasons.Add("projection_lag");
            }
        }
        else
        {
            status = HealthStatus.Unhealthy;
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            reasons.Add("snapshot_missing");
        }

        foreach ((string check, HealthReportEntry result) in report.Entries)
        {
            if (check is "route-catalog" or "dapr-statestore-folders")
            {
                Add(check == "route-catalog" ? "catalog" : "state_store", result.Status == HealthStatus.Healthy
                    ? ObservationState.Current
                    : result.Description == DependencyReadinessCheck.TimedOut ? ObservationState.Timeout : ObservationState.Unavailable);
            }
            else if (check != "monitored-snapshots" && result.Status != HealthStatus.Healthy)
            {
                reasons.Add("dependency_unavailable");
            }
        }

        return RespondAsync(context, status, reasons, freshness);
    }

    private static Task RespondAsync(HttpContext context, HealthStatus status, List<string> reasons, Dictionary<string, string> freshness)
    {
        if (context.Request.GetTypedHeaders().Accept?.Any(static type =>
            type.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) && type.Quality != 0) == true)
        {
            return context.Response.WriteAsJsonAsync(new { status = status.ToString(), reasons, freshness }, context.RequestAborted);
        }

        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync(status.ToString(), context.RequestAborted);
    }
}
