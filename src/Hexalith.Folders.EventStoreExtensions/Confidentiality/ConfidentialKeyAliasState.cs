namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Represents the lifecycle state of a tenant confidential tokenization key alias.
/// </summary>
internal enum ConfidentialKeyAliasState
{
    /// <summary>
    /// The single active key alias used to mint new canonical tokens and attach active lookup aliases.
    /// </summary>
    Active = 0,

    /// <summary>
    /// A previous key alias retained during a rotation overlap window for alias promotion.
    /// </summary>
    Overlap = 1,

    /// <summary>
    /// A key alias that completed governed retirement and had its key material zeroized.
    /// </summary>
    Retired = 2,

    /// <summary>
    /// A key alias that reached its expiration time and had its key material zeroized.
    /// </summary>
    Expired = 3,

    /// <summary>
    /// A key alias that was explicitly removed and had its key material zeroized.
    /// </summary>
    Removed = 4,
}
