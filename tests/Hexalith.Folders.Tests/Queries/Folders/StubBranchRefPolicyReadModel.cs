using Hexalith.Folders.Queries.Folders;

namespace Hexalith.Folders.Tests.Queries.Folders;

/// <summary>Returns a fixed branch/ref policy read-model result for handler unit tests.</summary>
/// <param name="result">The fixed read-model result to return.</param>
internal sealed class StubBranchRefPolicyReadModel(BranchRefPolicyReadModelResult result) : IBranchRefPolicyReadModel
{
    /// <inheritdoc/>
    public Task<BranchRefPolicyReadModelResult> GetAsync(
        BranchRefPolicyReadModelRequest request,
        CancellationToken cancellationToken = default)
        => Task.FromResult(result);
}
