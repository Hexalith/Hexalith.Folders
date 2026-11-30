namespace Hexalith.Folders.Client.Convenience;

/// <summary>Legacy descriptor-only staging evidence retained for source compatibility.</summary>
/// <remarks>Use <see cref="WorkspaceFileStreamUploadExtensions.UploadWorkspaceFileAsync"/> with the actual content stream.</remarks>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public sealed record FileStreamStagingEvidence
{
    /// <summary>
    /// Gets the tenant/task-scoped authoritative opaque receipt (opaque identifier; never a local path).
    /// </summary>
    public required string StagingReference { get; init; }

    /// <summary>
    /// Gets the content-hash reference observed at the staging boundary (an opaque <c>hashref_</c> value).
    /// This becomes the request's top-level content-hash reference, which it must match by contract.
    /// </summary>
    public required string ObservedContentHashReference { get; init; }

    /// <summary>
    /// Gets the observed byte length from the staging boundary. Must exceed the inline transport boundary.
    /// </summary>
    public required int ObservedLength { get; init; }
}
