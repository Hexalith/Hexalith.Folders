namespace Hexalith.Folders.Readiness;

/// <summary>Collects bounded readiness evidence on demand.</summary>
internal interface IReadinessSnapshotSource
{
    /// <summary>Observes the dependencies for this request.</summary>
    /// <param name="cancellationToken">Cancels the readiness observation.</param>
    /// <returns>The bounded readiness snapshot for the current request.</returns>
    Task<ReadinessSnapshotState> CaptureAsync(CancellationToken cancellationToken);
}
