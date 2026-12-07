namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Represents the transactional commit outcome of an alias store mutation.
/// </summary>
internal enum ConfidentialAliasStoreCommitOutcome
{
    /// <summary>
    /// The binding or lookup alias write committed atomically.
    /// </summary>
    Committed = 0,

    /// <summary>
    /// An identical live binding and lookup alias mapping already existed.
    /// </summary>
    IdempotentMatch = 1,

    /// <summary>
    /// The lookup alias was already bound to a different canonical token; the transaction rolled back without partial writes.
    /// </summary>
    AliasCollision = 2,

    /// <summary>
    /// Binding lifecycle or coverage invariants prevented commit; the transaction rolled back without partial writes.
    /// </summary>
    BindingConflict = 3,
}
