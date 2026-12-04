using Hexalith.EventStore.Client.Projections;

namespace Hexalith.Folders.Projections.SemanticIndexing;

/// <summary>Prepares each folder-index snapshot before the SDK conditionally writes it.</summary>
/// <typeparam name="TIndex">The bridge's folder-index record type.</typeparam>
/// <param name="store">The underlying EventStore read-model store.</param>
/// <param name="indexStoreName">The one store for which reads are prepared.</param>
/// <param name="indexKey">The one key for which reads are prepared.</param>
/// <param name="prepare">The update to compute from the snapshot read on each attempt.</param>
internal sealed class SemanticIndexingFolderIndexWriteStore<TIndex>(
    IReadModelStore store,
    string indexStoreName,
    string indexKey,
    Func<TIndex?, CancellationToken, Task<TIndex>> prepare) : IReadModelStore
    where TIndex : class
{
    /// <inheritdoc />
    public async Task<ReadModelEntry<TValue>> GetAsync<TValue>(
        string storeName,
        string key,
        CancellationToken cancellationToken = default)
        where TValue : class
    {
        ReadModelEntry<TValue> entry = await store.GetAsync<TValue>(storeName, key, cancellationToken).ConfigureAwait(false);
        if (typeof(TValue) != typeof(TIndex)
            || !string.Equals(storeName, indexStoreName, StringComparison.Ordinal)
            || !string.Equals(key, indexKey, StringComparison.Ordinal))
        {
            return entry;
        }

        cancellationToken.ThrowIfCancellationRequested();
        TIndex prepared = await prepare(entry.Value as TIndex, cancellationToken).ConfigureAwait(false);
        // Keep the original snapshot's complete concurrency metadata. The SDK owns the CAS and retry.
        return entry with { Value = (TValue)(object)prepared };
    }

    /// <inheritdoc />
    public Task<ReadModelEntry<TValue>> GetCompactedAsync<TValue>(
        string storeName,
        string key,
        CancellationToken cancellationToken = default)
        where TValue : class
        => store.GetCompactedAsync<TValue>(storeName, key, cancellationToken);

    /// <inheritdoc />
    public Task SaveAsync<TValue>(
        string storeName,
        string key,
        TValue value,
        CancellationToken cancellationToken = default)
        where TValue : class
        => store.SaveAsync(storeName, key, value, cancellationToken);

    /// <inheritdoc />
    public Task<bool> TrySaveAsync<TValue>(
        string storeName,
        string key,
        TValue value,
        string etag,
        CancellationToken cancellationToken = default)
        where TValue : class
        => store.TrySaveAsync(storeName, key, value, etag, cancellationToken);
}
