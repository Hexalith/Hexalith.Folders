using Hexalith.Folders.Providers.Abstractions;

namespace Hexalith.Folders.Testing.Providers;

/// <summary>
/// Passes one test provider through unchanged, including synchronous exceptions and cancellation.
/// Provides no evidence of production provider selection or authorization.
/// </summary>
/// <param name="provider">The provider supplied by the test.</param>
internal sealed class FixedProviderResolver(IGitProvider provider) : IProviderCapabilityResolver
{
    /// <inheritdoc/>
    public Task<IGitProvider?> ResolveAsync(
        string providerFamily,
        string providerKey,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IGitProvider?>(provider);
}
