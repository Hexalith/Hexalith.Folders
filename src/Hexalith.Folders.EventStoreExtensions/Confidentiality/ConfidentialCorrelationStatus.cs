namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Represents the outcome of confidential value correlation, minting, or canonical-token evaluation.
/// </summary>
internal enum ConfidentialCorrelationStatus
{
    /// <summary>
    /// A new immutable canonical token was minted under the active key and stored with its active alias.
    /// </summary>
    MintedNew = 0,

    /// <summary>
    /// The input resolved through a usable active-key lookup alias to the unchanged canonical token.
    /// </summary>
    MatchedActiveAlias = 1,

    /// <summary>
    /// The input matched an overlap key alias and transactionally attached an active-key lookup alias to the unchanged canonical token.
    /// </summary>
    MatchedPreviousKeyPromoted = 2,

    /// <summary>
    /// An existing-only correlation found no matching binding and no expired, removed, or uncovered aliases obstructed lookup.
    /// </summary>
    NotFound = 3,

    /// <summary>
    /// Resolution failed closed because a required key alias or lookup alias expired or was removed.
    /// </summary>
    AliasExpiredOrRemoved = 4,

    /// <summary>
    /// Resolution failed closed because live bindings lack active-key coverage.
    /// </summary>
    IncompleteCoverage = 5,

    /// <summary>
    /// Resolution failed closed because the presented value matched multiple distinct canonical tokens across keys.
    /// </summary>
    AmbiguousMatch = 6,

    /// <summary>
    /// Resolution failed closed because the active-key lookup alias collided with a different canonical token.
    /// </summary>
    AliasCollision = 7,

    /// <summary>
    /// Resolution failed closed because the tenant key ring has no active key configured.
    /// </summary>
    NoActiveKey = 8,
}
