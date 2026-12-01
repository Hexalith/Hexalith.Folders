namespace Hexalith.Folders.Aggregates.Folder;

/// <summary>
/// Provides O(1) read-only access to the current transition state during an accumulator-backed
/// batch fold without materializing intermediate frozen dictionaries.
/// </summary>
internal readonly struct FolderStateTransitionView
{
    private readonly FolderState _state;
    private readonly FolderStateBatchAccumulator _batch;

    /// <summary>Initializes a transition view over the current scalar state and batch accumulator.</summary>
    /// <param name="state">The current scalar folder state.</param>
    /// <param name="batch">The active batch accumulator.</param>
    internal FolderStateTransitionView(FolderState state, FolderStateBatchAccumulator batch)
    {
        _state = state;
        _batch = batch;
    }

    /// <summary>Gets the current monotonic workspace lock fence.</summary>
    internal long WorkspaceLockFence => _state.WorkspaceLockFence;

    /// <summary>Gets the current workspace identifier, if any.</summary>
    internal string? WorkspaceId => _state.WorkspaceId;

    /// <summary>Gets the current workspace task identifier, if any.</summary>
    internal string? WorkspaceTaskId => _state.WorkspaceTaskId;

    /// <summary>Checks whether the specified workspace task is closed in the current transition state.</summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="taskId">The task identifier.</param>
    /// <returns><see langword="true"/> if the task is closed; otherwise <see langword="false"/>.</returns>
    internal bool IsTaskClosed(string workspaceId, string taskId)
        => _batch.IsTaskClosed(_state, workspaceId, taskId);

    /// <summary>Checks whether the specified content receipt currently has a live committed or active staged reference.</summary>
    /// <param name="receiptId">The content receipt identifier.</param>
    /// <returns><see langword="true"/> if the receipt has a live reference; otherwise <see langword="false"/>.</returns>
    internal bool HasLiveContentReference(string receiptId)
        => _batch.HasLiveContentReference(_state, receiptId);
}
