namespace Hexalith.Folders.Readiness;

/// <summary>Collects bounded readiness evidence on demand.</summary>
internal interface IReadinessSnapshotSource
{
    /// <summary>Observes the dependencies for this request.</summary>
    Task<ReadinessSnapshotState> CaptureAsync(CancellationToken cancellationToken);
}
