using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Represents the non-disclosing result of correlating, minting, or evaluating a confidential correlation token.
/// </summary>
/// <param name="Status">The correlation or evaluation status.</param>
/// <param name="DisclosureState">The PD8 disclosure state for surface rendering; failures fail closed to <see cref="ConfidentialDisclosureState.Withheld"/>.</param>
/// <param name="CanonicalToken">The immutable canonical correlation token when resolved, or <see langword="null"/> when unresolved.</param>
/// <param name="MatchedKeyAliasId">The key alias identifier that satisfied resolution, when applicable.</param>
/// <param name="ActiveKeyAliasId">The tenant's active key alias identifier observed during evaluation, when available.</param>
/// <param name="AliasPromoted">Indicates whether an active-key lookup alias was transactionally attached during overlap correlation.</param>
internal sealed record ConfidentialCorrelationResult(
    ConfidentialCorrelationStatus Status,
    ConfidentialDisclosureState DisclosureState,
    ConfidentialCorrelationToken? CanonicalToken,
    string? MatchedKeyAliasId,
    string? ActiveKeyAliasId,
    bool AliasPromoted)
{
    /// <summary>
    /// Gets a value indicating whether correlation or evaluation resolved successfully.
    /// </summary>
    public bool IsSuccess => Status is ConfidentialCorrelationStatus.MintedNew
        or ConfidentialCorrelationStatus.MatchedActiveAlias
        or ConfidentialCorrelationStatus.MatchedPreviousKeyPromoted;

    /// <summary>
    /// Returns a metadata-only diagnostic summary without cleartext, key material, or raw token scalars.
    /// </summary>
    /// <returns>A non-disclosing summary string.</returns>
    public override string ToString()
        => $"{nameof(ConfidentialCorrelationResult)} {{ Status = {Status}, DisclosureState = {DisclosureState}, HasCanonicalToken = {CanonicalToken is not null}, AliasPromoted = {AliasPromoted} }}";
}
