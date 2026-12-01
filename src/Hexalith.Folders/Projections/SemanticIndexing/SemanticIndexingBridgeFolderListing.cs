namespace Hexalith.Folders.Projections.SemanticIndexing;

/// <summary>
/// Represents the tenant-scoped bridge entries returned for a folder along with metadata indicating whether
/// older completed tombstones were evicted past the store's bounded tombstone retention window.
/// </summary>
/// <param name="Entries">The folder's bridge entries ordered by read-model key; never null.</param>
/// <param name="HasEvictedTombstones">
/// <see langword="true"/> when at least one completed tombstone was evicted past the store's bounded retention
/// window so the listing omits older tombstoned history; otherwise, <see langword="false"/>.
/// </param>
public sealed record SemanticIndexingBridgeFolderListing(
    IReadOnlyList<SemanticIndexingBridgeEntry> Entries,
    bool HasEvictedTombstones)
{
    /// <summary>Gets the folder's bridge entries ordered by read-model key.</summary>
    public IReadOnlyList<SemanticIndexingBridgeEntry> Entries { get; init; } =
        Entries ?? throw new ArgumentNullException(nameof(Entries));
}
