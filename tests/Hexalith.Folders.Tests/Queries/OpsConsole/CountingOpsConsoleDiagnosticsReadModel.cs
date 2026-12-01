using Hexalith.Folders.Queries.OpsConsole;

namespace Hexalith.Folders.Tests.Queries.OpsConsole;

/// <summary>
/// Counting wrapper around <see cref="InMemoryOpsConsoleDiagnosticsReadModel"/> used to verify
/// authorization-before-observation and bounded diagnostic read behavior.
/// </summary>
internal sealed class CountingOpsConsoleDiagnosticsReadModel(InMemoryOpsConsoleDiagnosticsReadModel inner) : IOpsConsoleDiagnosticsReadModel
{
    private int _calls;

    /// <summary>Gets the total number of read-model invocations observed.</summary>
    internal int Calls => Volatile.Read(ref _calls);

    /// <inheritdoc/>
    public Task<ReadinessDiagnosticsView?> GetReadinessAsync(string managedTenantId, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        return inner.GetReadinessAsync(managedTenantId, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<LockDiagnosticsView?> GetLockAsync(string managedTenantId, string folderId, string workspaceId, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        return inner.GetLockAsync(managedTenantId, folderId, workspaceId, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<DirtyStateDiagnosticsView?> GetDirtyStateAsync(string managedTenantId, string folderId, string workspaceId, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        return inner.GetDirtyStateAsync(managedTenantId, folderId, workspaceId, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<FailedOperationDiagnosticsView?> GetFailedOperationAsync(string managedTenantId, string folderId, string workspaceId, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        return inner.GetFailedOperationAsync(managedTenantId, folderId, workspaceId, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<ProviderStatusDiagnosticsView?> GetProviderStatusAsync(string managedTenantId, string folderId, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        return inner.GetProviderStatusAsync(managedTenantId, folderId, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<SyncStatusDiagnosticsView?> GetSyncStatusAsync(string managedTenantId, string folderId, string workspaceId, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        return inner.GetSyncStatusAsync(managedTenantId, folderId, workspaceId, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<ProjectionFreshnessDiagnosticsView?> GetProjectionFreshnessAsync(string managedTenantId, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        return inner.GetProjectionFreshnessAsync(managedTenantId, cancellationToken);
    }
}
