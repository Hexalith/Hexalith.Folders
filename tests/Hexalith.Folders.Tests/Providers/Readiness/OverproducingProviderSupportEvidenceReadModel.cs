using Hexalith.Folders.Queries.ProviderReadiness;

namespace Hexalith.Folders.Tests.Providers.Readiness;

/// <summary>
/// Test read model that records the requested limit and returns a caller-configured list of items
/// (potentially exceeding <see cref="ProviderSupportEvidenceQueryHandler.MaxLimit"/> or the payload byte ceiling).
/// </summary>
internal sealed class OverproducingProviderSupportEvidenceReadModel(
    IReadOnlyList<ProviderSupportEvidenceItem> items,
    string? nextCursor = null,
    ProviderReadinessFreshness? freshness = null) : IProviderSupportEvidenceReadModel
{
    /// <summary>Gets the most recent limit passed by the query handler.</summary>
    internal int? ObservedLimit { get; private set; }

    /// <inheritdoc/>
    public Task<ProviderSupportEvidenceReadModelResult> QueryAsync(
        ProviderSupportEvidenceReadModelRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        ObservedLimit = request.Limit;
        return Task.FromResult(ProviderSupportEvidenceReadModelResult.Available(items, freshness ?? request.EmptyFreshness(), nextCursor));
    }
}
