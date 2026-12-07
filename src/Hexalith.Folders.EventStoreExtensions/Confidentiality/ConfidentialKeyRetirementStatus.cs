namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Represents the outcome of a governed request to retire an old confidential tokenization key alias.
/// </summary>
internal enum ConfidentialKeyRetirementStatus
{
    /// <summary>
    /// All retirement prerequisites passed; the key alias was atomically retired and its key bytes were zeroized.
    /// </summary>
    Retired = 0,

    /// <summary>
    /// The key alias was already closed prior to the retirement request.
    /// </summary>
    AlreadyClosed = 1,

    /// <summary>
    /// No key alias with the requested identifier exists for the tenant.
    /// </summary>
    KeyAliasNotFound = 2,

    /// <summary>
    /// The requested key alias is currently active and cannot be retired.
    /// </summary>
    CannotRetireActiveKey = 3,

    /// <summary>
    /// The tenant currently has no live active key against which to verify active alias coverage.
    /// </summary>
    NoActiveKey = 4,

    /// <summary>
    /// Retirement failed closed because one or more live bindings still lack active-key alias coverage.
    /// </summary>
    IncompleteActiveAliasCoverage = 5,

    /// <summary>
    /// Retirement failed closed because one or more leases or retry windows remain open on the retiring key alias.
    /// </summary>
    OpenLeasesOrRetries = 6,
}
