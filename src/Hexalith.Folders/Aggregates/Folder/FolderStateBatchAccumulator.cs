using System.Collections.Frozen;

namespace Hexalith.Folders.Aggregates.Folder;

/// <summary>
/// Accumulates mutable dictionary state and O(1) lookup indexes across a batch folder fold so
/// frozen dictionaries are constructed once at the fold boundary instead of once per event.
/// </summary>
internal sealed class FolderStateBatchAccumulator
{
    private Dictionary<string, string>? _fingerprints;
    private Dictionary<string, WorkspaceContentBinding>? _contentPublications;
    private Dictionary<string, long>? _maxContentVersionByFile;
    private Dictionary<string, string?>? _latestBindingReceiptByFile;
    private Dictionary<string, (long Version, string ReceiptId)>? _latestReceiptByFile;
    private Dictionary<string, string>? _liveStagedReceiptByFile;
    private Dictionary<string, int>? _liveStagedReceiptCounts;
    private HashSet<string>? _committedReceiptSet;
    private Dictionary<string, FolderFileIdentity>? _fileIdentities;
    private HashSet<string>? _activeFileIdentityIds;
    private HashSet<string>? _activeNullTargetFileIdentityIds;
    private Dictionary<string, HashSet<string>>? _activeFileIdentitiesByTarget;
    private Dictionary<string, string?>? _projectReferenceOwners;
    private Dictionary<FolderAccessEntryKey, FolderAccessOverride>? _accessOverrides;
    private Dictionary<string, long>? _contentErasureGrants;
    private Dictionary<string, FolderTaskClosure>? _taskClosures;
    private Dictionary<string, long>? _nativeReleasedLeaseFences;
    private Dictionary<string, string>? _committedContentReferences;

    /// <summary>Records an event idempotency key and fingerprint for the current batch.</summary>
    /// <param name="initial">The initial idempotency map before the batch started.</param>
    /// <param name="folderEvent">The applied folder event.</param>
    internal void RecordIdempotency(IReadOnlyDictionary<string, string> initial, IFolderEvent folderEvent)
    {
        if (!string.IsNullOrWhiteSpace(folderEvent.IdempotencyKey))
        {
            _fingerprints ??= new Dictionary<string, string>(initial, StringComparer.Ordinal);
            _fingerprints[folderEvent.IdempotencyKey] = folderEvent.IdempotencyFingerprint;
        }
    }

    /// <summary>Returns the current access override map visible to the next transition in the batch.</summary>
    /// <param name="state">The current folder state.</param>
    /// <returns>The active access override map.</returns>
    internal IReadOnlyDictionary<FolderAccessEntryKey, FolderAccessOverride> CurrentAccessOverrides(FolderState state)
        => _accessOverrides ?? state.AccessOverrides;

    /// <summary>Records an access override entry in the batch accumulator.</summary>
    /// <param name="state">The current folder state.</param>
    /// <param name="key">The access entry key.</param>
    /// <param name="value">The replacement access override.</param>
    internal void SetAccessOverride(FolderState state, FolderAccessEntryKey key, FolderAccessOverride value)
    {
        _accessOverrides ??= new Dictionary<FolderAccessEntryKey, FolderAccessOverride>(state.AccessOverrides);
        _accessOverrides[key] = value;
    }

    /// <summary>Checks whether the specified receipt has an erasure grant in the batch or initial state.</summary>
    /// <param name="state">The current folder state.</param>
    /// <param name="receiptId">The content receipt identifier.</param>
    /// <returns><see langword="true"/> if an erasure grant exists; otherwise <see langword="false"/>.</returns>
    internal bool HasContentErasureGrant(FolderState state, string receiptId)
        => (_contentErasureGrants ?? state.ContentErasureGrants).ContainsKey(receiptId);

    /// <summary>Records a content erasure grant in the batch accumulator.</summary>
    /// <param name="state">The current folder state.</param>
    /// <param name="receiptId">The content receipt identifier.</param>
    /// <param name="sourceGeneration">The authorized source generation.</param>
    internal void RecordContentErasureGrant(FolderState state, string receiptId, long sourceGeneration)
    {
        _contentErasureGrants ??= new Dictionary<string, long>(state.ContentErasureGrants, StringComparer.Ordinal);
        _contentErasureGrants[receiptId] = sourceGeneration;
    }

    /// <summary>Checks whether a publication idempotency key already exists in the batch or initial state.</summary>
    /// <param name="state">The current folder state.</param>
    /// <param name="idempotencyKey">The event idempotency key.</param>
    /// <returns><see langword="true"/> if already recorded; otherwise <see langword="false"/>.</returns>
    internal bool ContainsContentPublication(FolderState state, string idempotencyKey)
        => (_contentPublications ?? state.ContentPublications).ContainsKey(idempotencyKey);

    /// <summary>Gets the highest recorded content version for a file in O(1) amortized time.</summary>
    /// <param name="state">The current folder state.</param>
    /// <param name="fileId">The canonical file identifier.</param>
    /// <returns>The highest recorded version for <paramref name="fileId"/>, or 0 if none.</returns>
    internal long GetMaxContentVersion(FolderState state, string fileId)
    {
        EnsureContentPublications(state.ContentPublications);
        return _maxContentVersionByFile!.GetValueOrDefault(fileId, 0);
    }

    /// <summary>Records a validated workspace content publication binding and updates O(1) version/receipt indexes.</summary>
    /// <param name="state">The current folder state.</param>
    /// <param name="idempotencyKey">The event idempotency key.</param>
    /// <param name="binding">The validated content publication binding.</param>
    internal void RecordContentPublication(FolderState state, string idempotencyKey, WorkspaceContentBinding binding)
    {
        EnsureContentPublications(state.ContentPublications);
        _contentPublications![idempotencyKey] = binding;
        _maxContentVersionByFile![binding.FileId] = binding.Version;
        _latestBindingReceiptByFile![binding.FileId] = binding.ReceiptId;
        if (binding.ReceiptId is not null
            && (!_latestReceiptByFile!.TryGetValue(binding.FileId, out (long Version, string ReceiptId) latest)
                || binding.Version > latest.Version))
        {
            _latestReceiptByFile[binding.FileId] = (binding.Version, binding.ReceiptId);
        }

        SyncLiveStagedReceipt(state, binding.FileId);
    }

    /// <summary>Applies a file identity transition via the shared <see cref="FolderFileIdentityState.ApplyInto"/> core.</summary>
    /// <param name="state">The current folder state.</param>
    /// <param name="mutation">The accepted file mutation event.</param>
    internal void ApplyFileIdentity(FolderState state, WorkspaceFileMutationAccepted mutation)
    {
        EnsureFileIdentities(state.FileIdentities);
        FolderFileIdentityState.ApplyInto(_fileIdentities!, mutation, this);
    }

    /// <summary>Checks in O(1) whether a project file reference is bound (optionally excluding one owner).</summary>
    /// <param name="projectFileReferenceId">The project file reference identifier.</param>
    /// <param name="excludedOwnerId">An optional owner file identifier to exclude from the conflict check.</param>
    /// <returns><see langword="true"/> if bound to another owner; otherwise <see langword="false"/>.</returns>
    internal bool IsProjectReferenceBound(string projectFileReferenceId, string? excludedOwnerId)
        => _projectReferenceOwners!.TryGetValue(projectFileReferenceId, out string? existingOwner)
            && (excludedOwnerId is null || existingOwner != excludedOwnerId);

    /// <summary>Marks every currently active file identity inactive and clears active lookup indexes.</summary>
    internal void DeactivateAllFileIdentities()
    {
        foreach (string activeId in _activeFileIdentityIds!)
        {
            _fileIdentities![activeId] = _fileIdentities[activeId] with { Active = false };
        }

        _activeFileIdentityIds.Clear();
        _activeNullTargetFileIdentityIds!.Clear();
        _activeFileIdentitiesByTarget!.Clear();
        _liveStagedReceiptByFile?.Clear();
        _liveStagedReceiptCounts?.Clear();
    }

    /// <summary>Marks active file identities with a null or matching target digest inactive, optionally preserving one owner.</summary>
    /// <param name="targetDigest">The exact mutation target digest.</param>
    /// <param name="keepOwnerId">An optional owner file identifier to keep active on an in-place change.</param>
    internal void DeactivateMatchingFileIdentities(string targetDigest, string? keepOwnerId)
    {
        if (_activeNullTargetFileIdentityIds!.Count > 0)
        {
            foreach (string activeId in _activeNullTargetFileIdentityIds)
            {
                _fileIdentities![activeId] = _fileIdentities[activeId] with { Active = false };
                _ = _activeFileIdentityIds!.Remove(activeId);
                RemoveLiveStagedReceiptForFile(activeId);
            }

            _activeNullTargetFileIdentityIds.Clear();
        }

        if (_activeFileIdentitiesByTarget!.TryGetValue(targetDigest, out HashSet<string>? matching))
        {
            bool keepSelf = false;
            foreach (string activeId in matching)
            {
                if (keepOwnerId is not null && activeId == keepOwnerId)
                {
                    keepSelf = true;
                    continue;
                }

                _fileIdentities![activeId] = _fileIdentities[activeId] with { Active = false };
                _ = _activeFileIdentityIds!.Remove(activeId);
                RemoveLiveStagedReceiptForFile(activeId);
            }

            if (keepSelf)
            {
                matching.Clear();
                _ = matching.Add(keepOwnerId!);
            }
            else
            {
                _ = _activeFileIdentitiesByTarget.Remove(targetDigest);
            }
        }
    }

    /// <summary>Updates active, project-reference, and live-receipt indexes after adding a file identity.</summary>
    /// <param name="added">The newly added file identity.</param>
    internal void OnFileIdentityAdded(FolderFileIdentity added)
    {
        if (added.Active)
        {
            _ = _activeFileIdentityIds!.Add(added.OwnerFileId);
            if (added.MutationTargetDigest is null)
            {
                _ = _activeNullTargetFileIdentityIds!.Add(added.OwnerFileId);
            }
            else
            {
                if (!_activeFileIdentitiesByTarget!.TryGetValue(added.MutationTargetDigest, out HashSet<string>? ids))
                {
                    ids = new HashSet<string>(StringComparer.Ordinal);
                    _activeFileIdentitiesByTarget[added.MutationTargetDigest] = ids;
                }

                _ = ids.Add(added.OwnerFileId);
            }

            SyncLiveStagedReceiptForActiveFile(added.OwnerFileId);
        }

        if (added.ProjectFileReferenceId is not null)
        {
            _projectReferenceOwners![added.ProjectFileReferenceId] = added.OwnerFileId;
        }
    }

    /// <summary>Updates project-reference indexes after updating an existing active file identity.</summary>
    /// <param name="updated">The updated file identity.</param>
    internal void OnFileIdentityUpdated(FolderFileIdentity updated)
    {
        if (updated.ProjectFileReferenceId is not null)
        {
            _projectReferenceOwners![updated.ProjectFileReferenceId] = updated.OwnerFileId;
        }
    }

    /// <summary>Captures the active committed content receipts at a commit boundary without scanning historical versions.</summary>
    /// <param name="state">The current folder state.</param>
    internal void SnapshotCommittedContentReferences(FolderState state)
    {
        IReadOnlyDictionary<string, FolderFileIdentity> identities = _fileIdentities ?? state.FileIdentities;
        Dictionary<string, string> committed = new(StringComparer.Ordinal);
        if (_latestReceiptByFile is not null)
        {
            foreach ((string fileId, (_, string receiptId)) in _latestReceiptByFile)
            {
                if (identities.TryGetValue(fileId, out FolderFileIdentity? file) && file.Active)
                {
                    committed[fileId] = receiptId;
                }
            }
        }
        else
        {
            Dictionary<string, (long Version, string ReceiptId)> latestByFile = new(StringComparer.Ordinal);
            foreach (WorkspaceContentBinding binding in state.ContentPublications.Values)
            {
                if (binding.ReceiptId is not null
                    && identities.TryGetValue(binding.FileId, out FolderFileIdentity? file)
                    && file.Active
                    && (!latestByFile.TryGetValue(binding.FileId, out (long Version, string ReceiptId) latest)
                        || binding.Version > latest.Version))
                {
                    latestByFile[binding.FileId] = (binding.Version, binding.ReceiptId);
                }
            }

            foreach ((string fileId, (_, string receiptId)) in latestByFile)
            {
                committed[fileId] = receiptId;
            }
        }

        _committedContentReferences = committed;
        if (_committedReceiptSet is not null)
        {
            _committedReceiptSet = new HashSet<string>(committed.Values, StringComparer.Ordinal);
        }
    }

    /// <summary>Checks in O(1) amortized time whether a content receipt has a live committed or active staged reference.</summary>
    /// <param name="state">The current folder state.</param>
    /// <param name="receiptId">The content receipt identifier.</param>
    /// <returns><see langword="true"/> if the receipt has a live reference; otherwise <see langword="false"/>.</returns>
    internal bool HasLiveContentReference(FolderState state, string receiptId)
    {
        EnsureLiveReferenceTracking(state);
        return _committedReceiptSet!.Contains(receiptId)
            || _liveStagedReceiptCounts!.ContainsKey(receiptId);
    }

    /// <summary>Checks whether a task is closed in the batch accumulator or initial state.</summary>
    /// <param name="state">The current folder state.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="taskId">The task identifier.</param>
    /// <returns><see langword="true"/> if the task is closed; otherwise <see langword="false"/>.</returns>
    internal bool IsTaskClosed(FolderState state, string workspaceId, string taskId)
        => (_taskClosures ?? state.TaskClosures).ContainsKey(FolderState.TaskBindingKey(workspaceId, taskId));

    /// <summary>Records a task closure if not already present for the workspace/task binding.</summary>
    /// <param name="state">The current folder state.</param>
    /// <param name="key">The encoded workspace/task key.</param>
    /// <param name="closure">The task closure record.</param>
    internal void TryAddTaskClosure(FolderState state, string key, FolderTaskClosure closure)
    {
        _taskClosures ??= new Dictionary<string, FolderTaskClosure>(state.TaskClosures, StringComparer.Ordinal);
        _ = _taskClosures.TryAdd(key, closure);
    }

    /// <summary>Sets a task closure for the workspace/task binding.</summary>
    /// <param name="state">The current folder state.</param>
    /// <param name="key">The encoded workspace/task key.</param>
    /// <param name="closure">The task closure record.</param>
    internal void SetTaskClosure(FolderState state, string key, FolderTaskClosure closure)
    {
        _taskClosures ??= new Dictionary<string, FolderTaskClosure>(state.TaskClosures, StringComparer.Ordinal);
        _taskClosures[key] = closure;
    }

    /// <summary>Records a released native lease fence in the batch accumulator.</summary>
    /// <param name="state">The current folder state.</param>
    /// <param name="key">The encoded task/lock key.</param>
    /// <param name="lockFence">The released lock fence.</param>
    internal void SetNativeReleasedLeaseFence(FolderState state, string key, long lockFence)
    {
        _nativeReleasedLeaseFences ??= new Dictionary<string, long>(state.NativeReleasedLeaseFences, StringComparer.Ordinal);
        _nativeReleasedLeaseFences[key] = lockFence;
    }

    /// <summary>Freezes all dictionaries modified during the batch once and publishes them onto the resulting state.</summary>
    /// <param name="state">The folder state after applying all scalar transitions in the batch.</param>
    /// <returns>The finalized immutable <see cref="FolderState"/>.</returns>
    internal FolderState Finish(FolderState state)
    {
        if (_fingerprints is null
            && _contentPublications is null
            && _fileIdentities is null
            && _accessOverrides is null
            && _contentErasureGrants is null
            && _taskClosures is null
            && _nativeReleasedLeaseFences is null
            && _committedContentReferences is null)
        {
            return state;
        }

        return state with
        {
            IdempotencyFingerprints = _fingerprints is null
                ? state.IdempotencyFingerprints
                : _fingerprints.ToFrozenDictionary(StringComparer.Ordinal),
            ContentPublications = _contentPublications is null
                ? state.ContentPublications
                : _contentPublications.ToFrozenDictionary(StringComparer.Ordinal),
            FileIdentities = _fileIdentities is null
                ? state.FileIdentities
                : _fileIdentities.ToFrozenDictionary(StringComparer.Ordinal),
            AccessOverrides = _accessOverrides is null
                ? state.AccessOverrides
                : _accessOverrides.ToFrozenDictionary(),
            ContentErasureGrants = _contentErasureGrants is null
                ? state.ContentErasureGrants
                : _contentErasureGrants.ToFrozenDictionary(StringComparer.Ordinal),
            TaskClosures = _taskClosures is null
                ? state.TaskClosures
                : _taskClosures.ToFrozenDictionary(StringComparer.Ordinal),
            NativeReleasedLeaseFences = _nativeReleasedLeaseFences is null
                ? state.NativeReleasedLeaseFences
                : _nativeReleasedLeaseFences.ToFrozenDictionary(StringComparer.Ordinal),
            CommittedContentReferences = _committedContentReferences is null
                ? state.CommittedContentReferences
                : _committedContentReferences.ToFrozenDictionary(StringComparer.Ordinal),
        };
    }

    private void EnsureContentPublications(IReadOnlyDictionary<string, WorkspaceContentBinding> initial)
    {
        if (_contentPublications is not null)
        {
            return;
        }

        _contentPublications = new Dictionary<string, WorkspaceContentBinding>(initial, StringComparer.Ordinal);
        _maxContentVersionByFile = new Dictionary<string, long>(StringComparer.Ordinal);
        _latestBindingReceiptByFile = new Dictionary<string, string?>(StringComparer.Ordinal);
        _latestReceiptByFile = new Dictionary<string, (long Version, string ReceiptId)>(StringComparer.Ordinal);

        foreach (WorkspaceContentBinding existing in initial.Values)
        {
            if (!_maxContentVersionByFile.TryGetValue(existing.FileId, out long currentVersion)
                || existing.Version > currentVersion)
            {
                _maxContentVersionByFile[existing.FileId] = existing.Version;
                _latestBindingReceiptByFile[existing.FileId] = existing.ReceiptId;
            }

            if (existing.ReceiptId is not null
                && (!_latestReceiptByFile.TryGetValue(existing.FileId, out (long Version, string ReceiptId) latest)
                    || existing.Version > latest.Version))
            {
                _latestReceiptByFile[existing.FileId] = (existing.Version, existing.ReceiptId);
            }
        }
    }

    private void EnsureLiveReferenceTracking(FolderState state)
    {
        if (_liveStagedReceiptCounts is not null)
        {
            return;
        }

        EnsureContentPublications(state.ContentPublications);
        IReadOnlyDictionary<string, FolderFileIdentity> identities = _fileIdentities ?? state.FileIdentities;
        _liveStagedReceiptByFile = new Dictionary<string, string>(StringComparer.Ordinal);
        _liveStagedReceiptCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach ((string fileId, string? receiptId) in _latestBindingReceiptByFile!)
        {
            if (receiptId is not null
                && identities.TryGetValue(fileId, out FolderFileIdentity? file)
                && file.Active)
            {
                _liveStagedReceiptByFile[fileId] = receiptId;
                _liveStagedReceiptCounts[receiptId] = _liveStagedReceiptCounts.GetValueOrDefault(receiptId) + 1;
            }
        }

        IReadOnlyDictionary<string, string> committed = _committedContentReferences ?? state.CommittedContentReferences;
        _committedReceiptSet = new HashSet<string>(committed.Values, StringComparer.Ordinal);
    }

    private void SyncLiveStagedReceipt(FolderState state, string fileId)
    {
        if (_liveStagedReceiptCounts is null)
        {
            return;
        }

        IReadOnlyDictionary<string, FolderFileIdentity> identities = _fileIdentities ?? state.FileIdentities;
        bool isActive = identities.TryGetValue(fileId, out FolderFileIdentity? identity) && identity.Active;
        string? newReceipt = isActive
            && _latestBindingReceiptByFile is not null
            && _latestBindingReceiptByFile.TryGetValue(fileId, out string? receiptId)
            ? receiptId
            : null;
        UpdateLiveStagedReceipt(fileId, newReceipt);
    }

    private void SyncLiveStagedReceiptForActiveFile(string fileId)
    {
        if (_liveStagedReceiptCounts is null)
        {
            return;
        }

        string? newReceipt = _latestBindingReceiptByFile is not null
            && _latestBindingReceiptByFile.TryGetValue(fileId, out string? receiptId)
            ? receiptId
            : null;
        UpdateLiveStagedReceipt(fileId, newReceipt);
    }

    private void RemoveLiveStagedReceiptForFile(string fileId)
    {
        if (_liveStagedReceiptCounts is null)
        {
            return;
        }

        UpdateLiveStagedReceipt(fileId, newReceipt: null);
    }

    private void UpdateLiveStagedReceipt(string fileId, string? newReceipt)
    {
        _ = _liveStagedReceiptByFile!.TryGetValue(fileId, out string? oldReceipt);
        if (string.Equals(oldReceipt, newReceipt, StringComparison.Ordinal))
        {
            return;
        }

        if (oldReceipt is not null && _liveStagedReceiptCounts!.TryGetValue(oldReceipt, out int oldCount))
        {
            if (oldCount <= 1)
            {
                _ = _liveStagedReceiptCounts.Remove(oldReceipt);
            }
            else
            {
                _liveStagedReceiptCounts[oldReceipt] = oldCount - 1;
            }
        }

        if (newReceipt is not null)
        {
            _liveStagedReceiptByFile[fileId] = newReceipt;
            _liveStagedReceiptCounts![newReceipt] = _liveStagedReceiptCounts.GetValueOrDefault(newReceipt) + 1;
        }
        else
        {
            _ = _liveStagedReceiptByFile.Remove(fileId);
        }
    }

    private void EnsureFileIdentities(IReadOnlyDictionary<string, FolderFileIdentity> initial)
    {
        if (_fileIdentities is not null)
        {
            return;
        }

        _fileIdentities = new Dictionary<string, FolderFileIdentity>(initial, StringComparer.Ordinal);
        _activeFileIdentityIds = new HashSet<string>(StringComparer.Ordinal);
        _activeNullTargetFileIdentityIds = new HashSet<string>(StringComparer.Ordinal);
        _activeFileIdentitiesByTarget = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        _projectReferenceOwners = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (FolderFileIdentity item in initial.Values)
        {
            if (item.ProjectFileReferenceId is not null)
            {
                if (_projectReferenceOwners.TryGetValue(item.ProjectFileReferenceId, out string? existingOwner))
                {
                    if (existingOwner != item.OwnerFileId)
                    {
                        _projectReferenceOwners[item.ProjectFileReferenceId] = null;
                    }
                }
                else
                {
                    _projectReferenceOwners[item.ProjectFileReferenceId] = item.OwnerFileId;
                }
            }

            if (!item.Active)
            {
                continue;
            }

            _ = _activeFileIdentityIds.Add(item.OwnerFileId);
            if (item.MutationTargetDigest is null)
            {
                _ = _activeNullTargetFileIdentityIds.Add(item.OwnerFileId);
            }
            else
            {
                if (!_activeFileIdentitiesByTarget.TryGetValue(item.MutationTargetDigest, out HashSet<string>? ids))
                {
                    ids = new HashSet<string>(StringComparer.Ordinal);
                    _activeFileIdentitiesByTarget[item.MutationTargetDigest] = ids;
                }

                _ = ids.Add(item.OwnerFileId);
            }
        }
    }
}
