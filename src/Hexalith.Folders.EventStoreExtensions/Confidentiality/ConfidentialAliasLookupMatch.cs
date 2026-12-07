using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Represents a token-only lookup alias match returned by <see cref="IConfidentialAliasStore"/>.
/// </summary>
/// <param name="KeyAliasId">The key alias identifier associated with the lookup token.</param>
/// <param name="LookupToken">The lookup correlation token evaluated under <paramref name="KeyAliasId"/>.</param>
/// <param name="CanonicalToken">The immutable canonical correlation token bound to the lookup alias.</param>
/// <param name="BindingState">The effective lifecycle state of the canonical token binding.</param>
/// <param name="IsAliasExpired">Indicates whether the lookup alias has reached or passed its expiration timestamp.</param>
/// <param name="IsAliasRemoved">Indicates whether the lookup alias was explicitly removed.</param>
internal sealed record ConfidentialAliasLookupMatch(
    string KeyAliasId,
    ConfidentialCorrelationToken LookupToken,
    ConfidentialCorrelationToken CanonicalToken,
    ConfidentialBindingLifecycleState BindingState,
    bool IsAliasExpired,
    bool IsAliasRemoved)
{
    /// <summary>
    /// Gets a value indicating whether the lookup alias is usable for live correlation.
    /// </summary>
    public bool IsUsable => BindingState == ConfidentialBindingLifecycleState.Live && !IsAliasExpired && !IsAliasRemoved;

    /// <summary>
    /// Returns a metadata-only diagnostic summary without raw token values.
    /// </summary>
    /// <returns>A non-disclosing summary string.</returns>
    public override string ToString()
        => $"{nameof(ConfidentialAliasLookupMatch)} {{ BindingState = {BindingState}, IsAliasExpired = {IsAliasExpired}, IsAliasRemoved = {IsAliasRemoved} }}";
}
