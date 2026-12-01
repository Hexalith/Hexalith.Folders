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
    private Dictionary<string, (long Version, string ReceiptId)>? _latestReceiptByFile;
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
        if (binding.ReceiptId is not null
            && (!_latestReceiptByFile!.TryGetValue(binding.FileId, out (long Version, string ReceiptId) latest)
                || binding.Version > latest.Version))
        {
            _latestReceiptByFile[binding.FileId] = (binding.Version, binding.ReceiptId);
        }
    }

    /// <summary>Applies a file identity transition using O(1) amortized active-target and project-reference indexes.</summary>
    /// <param name="state">The current folder state.</param>
    /// <param name="mutation">The accepted file mutation event.</param>
    internal void ApplyFileIdentity(FolderState state, WorkspaceFileMutationAccepted mutation)
    {
        if (mutation.ManagedTenantId != mutation.OrganizationId || string.IsNullOrWhiteSpace(mutation.PathMetadataDigest))
        {
            throw new InvalidOperationException("Invalid File owner scope.");
        }

        bool identified = mutation.OwnerFileId is not null || mutation.ProjectFileReferenceId is not null;
        if (identified && (!FolderFileIdentityState.IsCanonical(mutation.OwnerFileId)
            || mutation.ProjectFileReferenceId is not null && !FolderFileIdentityState.IsProjectReference(mutation.ProjectFileReferenceId)))
        {
            throw new InvalidOperationException("Invalid File owner identity.");
        }

        EnsureFileIdentities(state.FileIdentities);

        if (mutation.FileOperationKind == "add" && identified
            && (_fileIdentities!.ContainsKey(mutation.OwnerFileId!) || _fileIdentities.Count >= FolderFileIdentityState.MaximumIdentities))
        {
            throw new InvalidOperationException("File owner identity cannot be reused or exceed its retained-history bound.");
        }

        if (mutation.FileOperationKind == "add" && identified && mutation.ProjectFileReferenceId is not null
            && _projectReferenceOwners!.ContainsKey(mutation.ProjectFileReferenceId))
        {
            throw new InvalidOperationException("Projects File reference is already bound.");
        }

        bool exactTarget = mutation.MutationTargetDigest is { Length: 64 } target
            && target.All(static character => character is >= '0' and <= '9' or >= 'a' and <= 'f');
        if (!exactTarget)
        {
            // A historic event has no exact native target. Its descriptive digest cannot establish
            // continuity; conservatively invalidate retained facts rather than guessing a path.
            foreach (string activeId in _activeFileIdentityIds!)
            {
                _fileIdentities![activeId] = _fileIdentities[activeId] with { Active = false };
            }

            _activeFileIdentityIds.Clear();
            _activeNullTargetFileIdentityIds!.Clear();
            _activeFileIdentitiesByTarget!.Clear();

            if (identified && mutation.FileOperationKind == "add")
            {
                _fileIdentities!.Add(mutation.OwnerFileId!, new(mutation.OwnerFileId!, mutation.ProjectFileReferenceId,
                    mutation.PathMetadataDigest, false)
                { NativeMutationId = mutation.IdempotencyKey });
                if (mutation.ProjectFileReferenceId is not null)
                {
                    _projectReferenceOwners![mutation.ProjectFileReferenceId] = mutation.OwnerFileId!;
                }
            }

            return;
        }

        if (identified && mutation.FileOperationKind != "add")
        {
            if (!_fileIdentities!.TryGetValue(mutation.OwnerFileId!, out FolderFileIdentity? prior) || !prior.Active
                || prior.MutationTargetDigest != mutation.MutationTargetDigest
                || prior.ProjectFileReferenceId is not null && prior.ProjectFileReferenceId != mutation.ProjectFileReferenceId)
            {
                throw new InvalidOperationException("File owner binding does not match the native mutation.");
            }
        }

        if (identified && mutation.FileOperationKind == "change" && mutation.ProjectFileReferenceId is not null
            && _projectReferenceOwners!.TryGetValue(mutation.ProjectFileReferenceId, out string? existingOwner)
            && existingOwner != mutation.OwnerFileId)
        {
            throw new InvalidOperationException("Projects File reference is already bound.");
        }

        if (_activeNullTargetFileIdentityIds!.Count > 0)
        {
            foreach (string activeId in _activeNullTargetFileIdentityIds)
            {
                _fileIdentities![activeId] = _fileIdentities[activeId] with { Active = false };
                _activeFileIdentityIds!.Remove(activeId);
            }

            _activeNullTargetFileIdentityIds.Clear();
        }

        if (_activeFileIdentitiesByTarget!.TryGetValue(mutation.MutationTargetDigest!, out HashSet<string>? matching))
        {
            bool keepSelf = false;
            foreach (string activeId in matching)
            {
                if (mutation.FileOperationKind == "change" && identified && activeId == mutation.OwnerFileId)
                {
                    keepSelf = true;
                    continue;
                }

                _fileIdentities![activeId] = _fileIdentities[activeId] with { Active = false };
                _activeFileIdentityIds!.Remove(activeId);
            }

            if (keepSelf)
            {
                matching.Clear();
                matching.Add(mutation.OwnerFileId!);
            }
            else
            {
                _activeFileIdentitiesByTarget.Remove(mutation.MutationTargetDigest!);
            }
        }

        if (mutation.FileOperationKind == "add" && identified)
        {
            _fileIdentities!.Add(mutation.OwnerFileId!, new(mutation.OwnerFileId!, mutation.ProjectFileReferenceId,
                mutation.PathMetadataDigest, true)
            {
                NativeMutationId = mutation.IdempotencyKey,
                MutationTargetDigest = mutation.MutationTargetDigest,
            });
            _activeFileIdentityIds!.Add(mutation.OwnerFileId!);
            if (!_activeFileIdentitiesByTarget.TryGetValue(mutation.MutationTargetDigest!, out HashSet<string>? ids))
            {
                ids = new HashSet<string>(StringComparer.Ordinal);
                _activeFileIdentitiesByTarget[mutation.MutationTargetDigest!] = ids;
            }

            ids.Add(mutation.OwnerFileId!);
            if (mutation.ProjectFileReferenceId is not null)
            {
                _projectReferenceOwners![mutation.ProjectFileReferenceId] = mutation.OwnerFileId!;
            }
        }

        if (identified && mutation.FileOperationKind == "change")
        {
            _fileIdentities![mutation.OwnerFileId!] = _fileIdentities[mutation.OwnerFileId!] with
            {
                ProjectFileReferenceId = mutation.ProjectFileReferenceId,
                PathMetadataDigest = mutation.PathMetadataDigest,
                NativeMutationId = mutation.IdempotencyKey,
            };
            if (mutation.ProjectFileReferenceId is not null)
            {
                _projectReferenceOwners![mutation.ProjectFileReferenceId] = mutation.OwnerFileId!;
            }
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
        _taskClosures.TryAdd(key, closure);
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
        _latestReceiptByFile = new Dictionary<string, (long Version, string ReceiptId)>(StringComparer.Ordinal);

        foreach (WorkspaceContentBinding existing in initial.Values)
        {
            if (!_maxContentVersionByFile.TryGetValue(existing.FileId, out long currentVersion)
                || existing.Version > currentVersion)
            {
                _maxContentVersionByFile[existing.FileId] = existing.Version;
            }

            if (existing.ReceiptId is not null
                && (!_latestReceiptByFile.TryGetValue(existing.FileId, out (long Version, string ReceiptId) latest)
                    || existing.Version > latest.Version))
            {
                _latestReceiptByFile[existing.FileId] = (existing.Version, existing.ReceiptId);
            }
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

            _activeFileIdentityIds.Add(item.OwnerFileId);
            if (item.MutationTargetDigest is null)
            {
                _activeNullTargetFileIdentityIds.Add(item.OwnerFileId);
            }
            else
            {
                if (!_activeFileIdentitiesByTarget.TryGetValue(item.MutationTargetDigest, out HashSet<string>? ids))
                {
                    ids = new HashSet<string>(StringComparer.Ordinal);
                    _activeFileIdentitiesByTarget[item.MutationTargetDigest] = ids;
                }

                ids.Add(item.OwnerFileId);
            }
        }
    }
}
