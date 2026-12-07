namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Represents the lifecycle state of a canonical correlation token binding.
/// </summary>
internal enum ConfidentialBindingLifecycleState
{
    /// <summary>
    /// The binding is live and requires active-key alias coverage before an older key alias may retire.
    /// </summary>
    Live = 0,

    /// <summary>
    /// The binding expired and no longer blocks retirement of older key aliases.
    /// </summary>
    Expired = 1,

    /// <summary>
    /// The binding was deleted and no longer blocks retirement of older key aliases.
    /// </summary>
    Deleted = 2,
}
