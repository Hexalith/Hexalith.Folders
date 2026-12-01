using System.Security.Cryptography;
using System.Text;

namespace Hexalith.Folders.Aggregates.Folder;

/// <summary>Owns the narrow native task completion lifecycle independently of provider commits.</summary>
public static class WorkspaceNativeTaskService
{
    /// <summary>Issues a task- and fence-bound ownership proof from an owner-allocated lock identity.</summary>
    public static string OwnershipProof(string tenant, string folder, string workspace, string task, string lockId, long fence)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", tenant, folder, workspace, task, lockId,
            fence.ToString(System.Globalization.CultureInfo.InvariantCulture)))));

    /// <summary>Folds only owner-admitted lease events; completion preserves all body/publication evidence.</summary>
    public static FolderState Apply(FolderState state, WorkspaceNativeTaskChanged change)
        => Apply(state, change, batch: null);

    /// <summary>Folds an owner-admitted lease event, optionally recording collection mutations into a batch accumulator.</summary>
    internal static FolderState Apply(
        FolderState state,
        WorkspaceNativeTaskChanged change,
        FolderStateBatchAccumulator? batch)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(change);
        if (state.WorkspaceId != change.WorkspaceId || change.LockFence <= 0 || state.LifecycleState != FolderLifecycleState.Active)
            throw new InvalidOperationException("Invalid native task binding.");
        state = state with
        {
            WorkspaceCorrelationId = change.CorrelationId,
            WorkspaceActorPrincipalId = change.ActorPrincipalId,
            WorkspaceTaskId = change.TaskId,
            WorkspaceOperationId = change.PublicationCommandId ?? change.LockId,
            WorkspaceLifecycleUpdatedAt = change.OccurredAt
        };
        if (change.Operation == "acquire")
        {
            bool isTaskClosed = batch is null
                ? state.IsTaskClosed(change.WorkspaceId, change.TaskId)
                : batch.IsTaskClosed(state, change.WorkspaceId, change.TaskId);
            if (state.WorkspaceLifecycleState != FolderWorkspaceLifecycleState.Ready || state.WorkspaceLockHolderTaskId is not null
                || change.LockFence != checked(state.WorkspaceLockFence + 1) || isTaskClosed)
                throw new InvalidOperationException("Invalid native lease acquisition.");
            return state with
            {
                WorkspaceLifecycleState = FolderWorkspaceLifecycleState.Locked,
                WorkspaceOperatorDisposition = FolderOperatorDisposition.DegradedButServing,
                WorkspaceLockId = change.LockId,
                WorkspaceLockFence = change.LockFence,
                WorkspaceLockIntent = "exclusive_write",
                WorkspaceLifecycleEvent = FolderWorkspaceLifecycleEvent.WorkspaceLocked,
                WorkspaceLockHolderTaskId = change.TaskId,
                WorkspaceLockAcquiredAt = change.EffectiveAt,
                WorkspaceLockEffectiveAt = change.EffectiveAt,
                WorkspaceLockExpiresAt = change.ExpiresAt,
                WorkspaceLockRequestedLeaseSeconds = change.LeaseSeconds,
                WorkspaceLockRetryEligibilityBasis = "lease_until_expiry",
                WorkspaceTaskId = change.TaskId,
                WorkspaceNativeLease = true,
                WorkspaceNativeProviderWork = false,
                WorkspaceLifecycleUpdatedAt = change.OccurredAt
            };
        }
        if (!state.WorkspaceNativeLease || state.WorkspaceLockId != change.LockId || state.WorkspaceLockFence != change.LockFence
            || state.WorkspaceLockHolderTaskId != change.TaskId) throw new InvalidOperationException("Native lease is not owned.");
        if (change.Operation == "renew")
        {
            if (state.WorkspaceLockExpiresAt <= change.OccurredAt || change.EffectiveAt < state.WorkspaceLockEffectiveAt
                || change.ExpiresAt <= change.EffectiveAt) throw new InvalidOperationException("Invalid native lease renewal.");
            return state with { WorkspaceLockEffectiveAt = change.EffectiveAt, WorkspaceLockExpiresAt = change.ExpiresAt };
        }
        if (state.WorkspaceNativeProviderWork) throw new InvalidOperationException("Native task contains provider work.");
        if (change.Operation is not ("complete" or "release")) throw new InvalidOperationException("Unknown native decision.");

        IReadOnlyDictionary<string, FolderTaskClosure> taskClosures = state.TaskClosures;
        IReadOnlyDictionary<string, long> releasedFences = state.NativeReleasedLeaseFences;
        if (change.Operation == "complete")
        {
            string closureKey = FolderState.TaskBindingKey(change.WorkspaceId, change.TaskId);
            FolderTaskClosure closure = new(change.WorkspaceId, change.TaskId, "native_completed",
                change.PublicationCommandId!, change.CorrelationId, change.OccurredAt);
            if (batch is not null)
            {
                batch.SetTaskClosure(state, closureKey, closure);
            }
            else
            {
                Dictionary<string, FolderTaskClosure> closures = new(state.TaskClosures, StringComparer.Ordinal)
                {
                    [closureKey] = closure,
                };
                taskClosures = System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary(closures, StringComparer.Ordinal);
            }
        }
        else
        {
            string releaseKey = FolderState.TaskBindingKey(change.TaskId, change.LockId);
            if (batch is not null)
            {
                batch.SetNativeReleasedLeaseFence(state, releaseKey, change.LockFence);
            }
            else
            {
                Dictionary<string, long> released = new(state.NativeReleasedLeaseFences, StringComparer.Ordinal)
                {
                    [releaseKey] = change.LockFence,
                };
                releasedFences = System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary(released, StringComparer.Ordinal);
            }
        }

        return state with
        {
            WorkspaceLifecycleState = FolderWorkspaceLifecycleState.Ready,
            WorkspaceOperatorDisposition = FolderOperatorDisposition.Available,
            WorkspaceLockId = null,
            WorkspaceLockHolderTaskId = null,
            WorkspaceLockAcquiredAt = null,
            WorkspaceLockEffectiveAt = null,
            WorkspaceLockExpiresAt = null,
            WorkspaceLockRetryEligibilityBasis = null,
            WorkspaceNativeLease = false,
            NativeReleasedLeaseFences = releasedFences,
            TaskClosures = taskClosures,
            WorkspaceLifecycleUpdatedAt = change.OccurredAt
        };
    }
}
