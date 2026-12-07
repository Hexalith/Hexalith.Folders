namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Represents the non-disclosing result of a governed key-alias retirement attempt.
/// </summary>
/// <param name="Status">The retirement outcome.</param>
/// <param name="KeyAliasId">The targeted key alias identifier.</param>
/// <param name="UncoveredLiveBindingCount">The number of live bindings lacking active-key alias coverage.</param>
/// <param name="OpenLeaseCount">The number of open leases still referencing the targeted key alias.</param>
/// <param name="OpenRetryCount">The number of open retry windows still referencing the targeted key alias.</param>
internal sealed record ConfidentialKeyRetirementResult(
    ConfidentialKeyRetirementStatus Status,
    string KeyAliasId,
    int UncoveredLiveBindingCount,
    int OpenLeaseCount,
    int OpenRetryCount)
{
    /// <summary>
    /// Gets a value indicating whether the targeted key alias was retired by this call.
    /// </summary>
    public bool IsRetired => Status is ConfidentialKeyRetirementStatus.Retired;

    /// <summary>
    /// Returns a metadata-only diagnostic summary without key material or sensitive identifiers.
    /// </summary>
    /// <returns>A non-disclosing summary string.</returns>
    public override string ToString()
        => $"{nameof(ConfidentialKeyRetirementResult)} {{ Status = {Status}, UncoveredLiveBindingCount = {UncoveredLiveBindingCount}, OpenLeaseCount = {OpenLeaseCount}, OpenRetryCount = {OpenRetryCount} }}";
}
