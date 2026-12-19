using Hexalith.Commons.ServiceDefaults;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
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
        }).AllowAnonymous();

        endpoints.MapHealthChecks(options.HealthEndpointPath, new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains(options.LivenessTag),
            ResultStatusCodes = statusCodes,
        }).AllowAnonymous();

        endpoints.MapHealthChecks(options.ReadinessEndpointPath, new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains(options.ReadinessTag),
            ResultStatusCodes = statusCodes,
        }).RequireAuthorization(readinessPolicy);

        return endpoints;
    }
}
