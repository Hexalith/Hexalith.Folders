using Hexalith.Folders.Projections.SemanticIndexing;

namespace Hexalith.Folders.Server.Tests;

/// <summary>Delegates bridge reads to the durable store while injecting targeted hydration failures.</summary>
internal sealed class McpCliGatewayQueryBridgeDecorator(
    EventStoreSemanticIndexingBridgeStore inner,
    Func<string, Exception?> onHydrateFailure) : ISemanticIndexingBridgeReadModel
{
    /// <inheritdoc/>
    public bool IsAvailable => inner.IsAvailable;

    /// <inheritdoc/>
    public Task<SemanticIndexingBridgeEntry?> GetFileVersionAsync(
        SemanticIndexingFileVersionIdentity identity,
        CancellationToken cancellationToken = default)
        => inner.GetFileVersionAsync(identity, cancellationToken);

    /// <inheritdoc/>
    public Task<SemanticIndexingBridgeEntry?> GetFileVersionByIdAsync(
        string managedTenantId,
        string folderId,
        string fileVersionId,
        CancellationToken cancellationToken = default)
    {
        if (onHydrateFailure(fileVersionId) is { } failure)
        {
            return Task.FromException<SemanticIndexingBridgeEntry?>(failure);
        }

        return inner.GetFileVersionByIdAsync(managedTenantId, folderId, fileVersionId, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<SemanticIndexingBridgeEntry>> ListFolderAsync(
        string managedTenantId,
        string folderId,
        CancellationToken cancellationToken = default)
        => inner.ListFolderAsync(managedTenantId, folderId, cancellationToken);
}
