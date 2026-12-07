namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Distinguishes the kinds of open operational windows that block key alias retirement.
/// </summary>
internal enum ConfidentialKeyWindowKind
{
    /// <summary>
    /// An active operational lease referencing or relying on the key alias.
    /// </summary>
    Lease = 0,

    /// <summary>
    /// An open retry window referencing or relying on the key alias.
    /// </summary>
    Retry = 1,
}
