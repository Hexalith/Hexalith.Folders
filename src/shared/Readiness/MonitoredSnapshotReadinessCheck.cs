using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Hexalith.Folders.Readiness;

/// <summary>
/// I-7 readiness health check aggregating the monitored snapshots: Dapr sidecar health, the
/// Tenants-availability degraded-mode active flag, and projection lag versus the pinned C2 target.
/// Reports <see cref="HealthStatus.Degraded"/> ("degraded-but-serving", HTTP 200) when projection
/// lag exceeds C2 rather than failing readiness outright. Observe-only: it never mutates state.
/// </summary>
/// <param name="source">The monitored readiness snapshot source.</param>
internal sealed class MonitoredSnapshotReadinessCheck(IReadinessSnapshotSource source) : IHealthCheck
{
    /// <summary>
    /// C2 status-freshness ceiling in milliseconds, pinned in <c>docs/exit-criteria/c2-freshness.md</c>.
    /// Projection lag above this threshold reports degraded-but-serving, not unhealthy.
    /// </summary>
    public const int C2ProjectionLagBudgetMilliseconds = 1000;

    /// <summary>Monitored-snapshot key: Dapr sidecar health.</summary>
    public const string DaprSidecarSnapshot = "dapr_sidecar_health";

    /// <summary>Monitored-snapshot key: Tenants-availability degraded-mode active flag.</summary>
    public const string TenantsAvailabilitySnapshot = "tenants_availability_degraded_mode";

    /// <summary>Monitored-snapshot key: projection lag versus the C2 target.</summary>
    public const string ProjectionLagSnapshot = "projection_lag";

    /// <summary>Readiness description emitted when projection lag exceeds C2 but the service still serves.</summary>
    public const string DegradedButServingDescription = "degraded-but-serving";

    private readonly IReadinessSnapshotSource _source = source ?? throw new ArgumentNullException(nameof(source));

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        ReadinessSnapshotState snapshot = await _source.CaptureAsync(cancellationToken).ConfigureAwait(false);
        bool sidecarHealthy = snapshot.Dapr == ObservationState.Current;
        bool tenantsDegraded = snapshot.Tenants != ObservationState.Current;
        var data = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [DaprSidecarSnapshot] = sidecarHealthy,
            [TenantsAvailabilitySnapshot] = tenantsDegraded,
            [ProjectionLagSnapshot] = !snapshot.ExcessLag,
            [nameof(ReadinessSnapshotState)] = snapshot,
        };

        if (!sidecarHealthy || snapshot.EventStore != ObservationState.Current)
        {
            return HealthCheckResult.Unhealthy(!sidecarHealthy ? "dapr_sidecar_unavailable" : "eventstore_unavailable", data: data);
        }

        if (tenantsDegraded || snapshot.ExcessLag || snapshot.Projection != ObservationState.Current
            || snapshot.Provider != ObservationState.Current || snapshot.Memories is not (null or ObservationState.Current))
        {
            return new HealthCheckResult(HealthStatus.Degraded, DegradedButServingDescription, data: data);
        }

        return HealthCheckResult.Healthy("ready", data);
    }
}
