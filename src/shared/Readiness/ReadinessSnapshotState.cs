namespace Hexalith.Folders.Readiness;

/// <summary>Bounded outcomes, without tenant, payload or timing data.</summary>
/// <param name="Dapr">Sidecar health.</param>
/// <param name="EventStore">Gateway readiness.</param>
/// <param name="Tenants">Tenant authority readiness.</param>
/// <param name="Memories">Search dependency on Server only.</param>
/// <param name="Projection">Freshness of confirmed visibility.</param>
/// <param name="ExcessLag">Oldest delivery or completed visibility exceeds C2.</param>
/// <param name="Provider">Freshness of authorized observations, independent of global provider health.</param>
internal sealed record ReadinessSnapshotState(
    ObservationState Dapr,
    ObservationState EventStore,
    ObservationState Tenants,
    ObservationState? Memories,
    ObservationState Projection,
    bool ExcessLag,
    ObservationState Provider);
