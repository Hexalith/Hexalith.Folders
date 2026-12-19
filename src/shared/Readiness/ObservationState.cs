namespace Hexalith.Folders.Readiness;

/// <summary>Closed vocabulary for evidence, safe to expose to an authenticated operator.</summary>
internal enum ObservationState
{
    Missing,
    Current,
    Stale,
    Future,
    Unavailable,
    Timeout,
    Invalid,
    Degraded,
    Pending,
}
