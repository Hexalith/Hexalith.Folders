namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Summarizes active-key alias coverage and open operational windows for governed key-alias retirement.
/// </summary>
/// <param name="KeyAliasId">The key alias being evaluated for retirement.</param>
/// <param name="ActiveKeyAliasId">The tenant's active key alias required to cover live bindings.</param>
/// <param name="LiveBindingCount">The total number of live canonical bindings for the tenant.</param>
/// <param name="CoveredLiveBindingCount">The number of live canonical bindings with usable active-key alias coverage.</param>
/// <param name="UncoveredLiveBindingCount">The number of live canonical bindings lacking usable active-key alias coverage.</param>
/// <param name="OpenLeaseCount">The number of open lease windows referencing <paramref name="KeyAliasId"/>.</param>
/// <param name="OpenRetryCount">The number of open retry windows referencing <paramref name="KeyAliasId"/>.</param>
internal sealed record ConfidentialRetirementCoverageSnapshot(
    string KeyAliasId,
    string ActiveKeyAliasId,
    int LiveBindingCount,
    int CoveredLiveBindingCount,
    int UncoveredLiveBindingCount,
    int OpenLeaseCount,
    int OpenRetryCount)
{
    /// <summary>
    /// Gets a value indicating whether all retirement coverage and operational-window prerequisites are satisfied.
    /// </summary>
    public bool CanRetire => UncoveredLiveBindingCount == 0 && OpenLeaseCount == 0 && OpenRetryCount == 0;

    /// <summary>
    /// Returns a metadata-only diagnostic summary of retirement readiness counts.
    /// </summary>
    /// <returns>A non-disclosing summary string.</returns>
    public override string ToString()
        => $"{nameof(ConfidentialRetirementCoverageSnapshot)} {{ LiveBindingCount = {LiveBindingCount}, CoveredLiveBindingCount = {CoveredLiveBindingCount}, UncoveredLiveBindingCount = {UncoveredLiveBindingCount}, OpenLeaseCount = {OpenLeaseCount}, OpenRetryCount = {OpenRetryCount} }}";
}
