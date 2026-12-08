namespace Hexalith.Folders.Contracts.Confidentiality;

/// <summary>
/// Classifies whether a provider operation on a confidential operational field can survive restarts
/// using only opaque provider handles or requires recoverable cleartext.
/// </summary>
public enum ConfidentialOperationDurabilityClassification
{
    /// <summary>
    /// Durable restart or execution requires recoverable cleartext (either remotely or in local D-8
    /// state); the operation must be rejected before admission with
    /// <c>confidential_operation_not_durable</c>.
    /// </summary>
    CleartextRequired = 0,

    /// <summary>
    /// Both remote execution and local state survive restart using only tenant-scoped correlation
    /// tokens, credential references, and proven opaque provider handles with zero local cleartext
    /// persistence.
    /// </summary>
    OpaqueHandleRestartable = 1,
}
