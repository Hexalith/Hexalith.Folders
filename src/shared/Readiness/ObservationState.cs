namespace Hexalith.Folders.Readiness;

/// <summary>Closed vocabulary for evidence, safe to expose to an authenticated operator.</summary>
internal enum ObservationState
{
    /// <summary>No observation has been recorded yet.</summary>
    Missing,

    /// <summary>The dependency or observation is current and healthy.</summary>
    Current,

    /// <summary>The observation exceeded its freshness lifetime or arrived from a cache.</summary>
    Stale,

    /// <summary>The recorded observation timestamp lies ahead of the local clock.</summary>
    Future,

    /// <summary>The dependency could not be reached or reported unhealthy.</summary>
    Unavailable,

    /// <summary>The readiness probe timed out before receiving a valid response.</summary>
    Timeout,

    /// <summary>The dependency returned an invalid or oversized readiness payload.</summary>
    Invalid,

    /// <summary>The dependency reported degraded-but-serving status.</summary>
    Degraded,

    /// <summary>A projection delivery is currently in flight.</summary>
    Pending,
}
