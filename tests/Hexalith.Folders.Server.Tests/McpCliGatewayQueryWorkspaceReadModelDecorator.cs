using Hexalith.Folders.Queries.Folders;

namespace Hexalith.Folders.Server.Tests;

/// <summary>Delegates workspace reads to the durable operational read model while overriding snapshot metadata.</summary>
internal sealed class McpCliGatewayQueryWorkspaceReadModelDecorator(
    EventStoreOperationalStatusReadModel inner,
    Func<WorkspaceLockStatusReadModelSnapshot, WorkspaceLockStatusReadModelSnapshot>? transformLock = null,
    Func<WorkspaceStatusReadModelSnapshot, WorkspaceStatusReadModelSnapshot>? transformStatus = null)
    : IWorkspaceLockStatusReadModel, IWorkspaceStatusReadModel
{
    /// <inheritdoc/>
    public async Task<WorkspaceLockStatusReadModelResult> GetAsync(
        WorkspaceLockStatusReadModelRequest request,
        CancellationToken cancellationToken = default)
    {
        WorkspaceLockStatusReadModelResult result = await inner.GetAsync(request, cancellationToken).ConfigureAwait(false);
        return result.Status == WorkspaceLockStatusReadModelStatus.Available
            && result.Snapshot is { } snapshot
            && transformLock is not null
            ? WorkspaceLockStatusReadModelResult.Available(transformLock(snapshot))
            : result;
    }

    /// <inheritdoc/>
    public async Task<WorkspaceStatusReadModelResult> GetAsync(
        WorkspaceStatusReadModelRequest request,
        CancellationToken cancellationToken = default)
    {
        WorkspaceStatusReadModelResult result = await inner.GetAsync(request, cancellationToken).ConfigureAwait(false);
        return result.Status == WorkspaceStatusReadModelStatus.Available
            && result.Snapshot is { } snapshot
            && transformStatus is not null
            ? WorkspaceStatusReadModelResult.Available(transformStatus(snapshot))
            : result;
    }
}
