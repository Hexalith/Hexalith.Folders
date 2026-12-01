using System.Collections.Frozen;

namespace Hexalith.Folders.Aggregates.Folder;

public static class FolderStateApply
{
    // The expected stream name is the authoritative identity loaded by the caller.
    // Apply enforces that every event matches it, including the very first event, so a
    // misrouted event cannot poison `state` before the `IsCreated` guard would have fired.
    public static FolderState Apply(FolderState state, IFolderEvent folderEvent, FolderStreamName expectedStreamName)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(folderEvent);
        ArgumentNullException.ThrowIfNull(expectedStreamName);

        FolderState next = ApplyTransition(state, folderEvent, expectedStreamName, batch: null);
        return WithFingerprints(next, RecordIdempotency(null, state.IdempotencyFingerprints, folderEvent));
    }

    internal static FolderState ApplyBatch(FolderState state, IEnumerable<IFolderEvent> events, FolderStreamName expectedStreamName,
        Action<FolderState, FolderState>? observe = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(expectedStreamName);

        IReadOnlyDictionary<string, string> initialFingerprints = state.IdempotencyFingerprints;
        if (observe is not null)
        {
            Dictionary<string, string>? fingerprints = null;
            foreach (IFolderEvent folderEvent in events)
            {
                ArgumentNullException.ThrowIfNull(folderEvent);
                // Observers inspect per-transition collection snapshots and references, so keep
                // transition collections materialized while still batching idempotency fingerprints.
                FolderState next = ApplyTransition(state, folderEvent, expectedStreamName, batch: null);
                observe(state, next);
                state = next;
                fingerprints = RecordIdempotency(fingerprints, initialFingerprints, folderEvent);
            }

            return WithFingerprints(state, fingerprints);
        }

        FolderStateBatchAccumulator batch = new();
        foreach (IFolderEvent folderEvent in events)
        {
            ArgumentNullException.ThrowIfNull(folderEvent);
            // Value equality cannot distinguish a repeated delivery from a second invalid retained transition.
            state = ApplyTransition(state, folderEvent, expectedStreamName, batch);
            batch.RecordIdempotency(initialFingerprints, folderEvent);
        }

        return batch.Finish(state);
    }

    /// <summary>
    /// Applies a batch of folder events using <see cref="FolderStateBatchAccumulator"/> while notifying
    /// <paramref name="observe"/> with an O(1) <see cref="FolderStateTransitionView"/> before the first
    /// event and after each event transition.
    /// </summary>
    /// <param name="state">The initial folder state.</param>
    /// <param name="events">The ordered folder events to apply.</param>
    /// <param name="expectedStreamName">The authoritative stream identity.</param>
    /// <param name="observe">Observer invoked before the first event and after each transition.</param>
    /// <returns>The finalized immutable <see cref="FolderState"/>.</returns>
    internal static FolderState ApplyBatch(
        FolderState state,
        IEnumerable<IFolderEvent> events,
        FolderStreamName expectedStreamName,
        Action<FolderStateTransitionView> observe)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(expectedStreamName);
        ArgumentNullException.ThrowIfNull(observe);

        IReadOnlyDictionary<string, string> initialFingerprints = state.IdempotencyFingerprints;
        FolderStateBatchAccumulator batch = new();
        observe(new FolderStateTransitionView(state, batch));
        foreach (IFolderEvent folderEvent in events)
        {
            ArgumentNullException.ThrowIfNull(folderEvent);
            state = ApplyTransition(state, folderEvent, expectedStreamName, batch);
            batch.RecordIdempotency(initialFingerprints, folderEvent);
            observe(new FolderStateTransitionView(state, batch));
        }

        return batch.Finish(state);
    }

    private static FolderState ApplyTransition(
        FolderState state,
        IFolderEvent folderEvent,
        FolderStreamName expectedStreamName,
        FolderStateBatchAccumulator? batch)
    {
        FolderStreamName actual = FolderStreamName.Create(folderEvent.ManagedTenantId, folderEvent.FolderId);
        if (!string.Equals(actual.Value, expectedStreamName.Value, StringComparison.Ordinal))
        {
            // Exception message uses stable identifiers only (no event payload echo) to avoid
            // turning a corrupt-stream signal into a log-injection vector.
            throw new InvalidOperationException(
                $"Foreign folder event in Apply: result code {FolderResultCode.TenantMismatch}.");
        }

        if (folderEvent is FolderCreated && state.IsCreated
            || folderEvent is not FolderCreated && !state.IsCreated
            || folderEvent is FolderArchived && state.LifecycleState == FolderLifecycleState.Archived)
        {
            throw new InvalidOperationException("Folder event order is invalid.");
        }

        if (folderEvent is FolderCreated createdEvent
            && (createdEvent.ProvisioningReceipt is null && createdEvent.InheritOrganizationPermissions is not null
                || createdEvent.ProvisioningReceipt is not null && createdEvent.InheritOrganizationPermissions != false))
        {
            throw new InvalidOperationException("Folder creation authority is invalid.");
        }

        return folderEvent switch
        {
            WorkspaceNativeTaskChanged native => WorkspaceNativeTaskService.Apply(state, native, batch),
            FolderCreated created => state with
            {
                IsCreated = true,
                ProvisioningReceipt = created.ProvisioningReceipt,
                InheritOrganizationPermissions = created.InheritOrganizationPermissions,
                ParentFolderId = created.ParentFolderId,
                MetadataClass = created.MetadataClass,
                ManagedTenantId = created.ManagedTenantId,
                OrganizationId = created.OrganizationId,
                FolderId = created.FolderId,
                DisplayName = created.DisplayName,
                Description = created.Description,
                PathLabel = created.PathLabel,
                Tags = CanonicalizeTags(created.Tags),
                LifecycleState = created.LifecycleState,
                RepositoryBindingState = created.RepositoryBindingState,
                WorkspaceLifecycleState = null,
                WorkspaceOperatorDisposition = null,
                WorkspaceId = null,
                WorkspacePolicyRef = null,
                WorkspaceLifecycleEvent = null,
                WorkspaceOperationId = null,
                WorkspaceCorrelationId = null,
                WorkspaceTaskId = null,
                WorkspaceActorPrincipalId = null,
                WorkspaceLifecycleUpdatedAt = null,
                WorkspaceLockId = null,
                WorkspaceLockIntent = null,
                WorkspaceLockRequestedLeaseSeconds = null,
                WorkspaceLockHolderTaskId = null,
                WorkspaceLockAcquiredAt = null,
                WorkspaceLockEffectiveAt = null,
                WorkspaceLockExpiresAt = null,
                WorkspaceLockRetryEligibilityBasis = null,
                RepositoryBindingId = null,
                ProviderBindingRef = null,
                RepositoryProfileRef = null,
                ExternalRepositoryRefFingerprint = null,
                BranchRefPolicyRef = null,
                BranchRefPolicy = null,
                RepositoryBindingFailureCategory = null,
                RepositoryBindingOutcomeCategory = null,
                RepositoryBindingUpdatedAt = null,
                RepositoryBindingActorPrincipalId = null,
                RepositoryBindingCorrelationId = null,
                RepositoryBindingTaskId = null,
                RepositoryBindingIdempotencyKey = null,
                RepositoryBindingIdempotencyFingerprint = null,
                WorkspaceCommitReference = null,
                WorkspaceCommitFailureCategory = null,
                WorkspaceCommitOutcomeCategory = null,
                WorkspaceCommitAuthorMetadataReference = null,
                WorkspaceCommitBranchRefTarget = null,
                WorkspaceCommitMessageClassification = null,
                WorkspaceCommitChangedPathMetadataDigest = null,
                WorkspaceCommitReconciliationReference = null,
                WorkspaceCommitReconciliationRequired = false,
                WorkspaceCommitAuditMetadataKeys = null,
            },
            FolderAccessGranted granted => ApplyFolderAccessGranted(state, granted, batch),
            FolderAccessRevoked revoked => ApplyFolderAccessRevoked(state, revoked, batch),
            FolderArchived archived => state with
            {
                LifecycleState = FolderLifecycleState.Archived,
                ArchiveReasonCode = archived.ArchiveReasonCode,
                ArchiveActorPrincipalId = archived.ActorPrincipalId,
                ArchiveCorrelationId = archived.CorrelationId,
                ArchiveTaskId = archived.TaskId,
                ArchiveIdempotencyKey = archived.IdempotencyKey,
                ArchivedAt = archived.OccurredAt,
            },
            RepositoryBindingRequested requested => ApplyRepositoryBindingRequested(state, requested),
            ExistingRepositoryBindingRequested requested => ApplyExistingRepositoryBindingRequested(state, requested),
            RepositoryBound bound => ApplyRepositoryBound(state, bound),
            RepositoryBindingReplayed replayed => ApplyRepositoryBindingReplayed(state, replayed),
            BranchRefPolicyConfigured configured => state with
            {
                BranchRefPolicy = new BranchRefPolicyMetadata(
                    configured.RepositoryBindingId,
                    configured.PolicyRef,
                    configured.DefaultRef,
                    configured.AllowedRefPatterns.ToArray(),
                    configured.ProtectedRefPatterns.ToArray(),
                    configured.ActorPrincipalId,
                    configured.CorrelationId,
                    configured.TaskId,
                    configured.IdempotencyKey,
                    configured.IdempotencyFingerprint,
                    configured.OccurredAt),
            },
            RepositoryBindingFailed failed => ApplyRepositoryBindingFailed(state, failed),
            ProviderOutcomeUnknown unknown => ApplyProviderOutcomeUnknown(state, unknown),
            WorkspacePreparationRequested requested => ApplyWorkspacePreparationRequested(state, requested),
            FolderWorkspaceLifecycleEventRecorded recorded => ApplyWorkspaceLifecycleEvent(state, recorded, batch),
            WorkspaceLockAcquired acquired => ApplyWorkspaceLockAcquired(state, acquired),
            WorkspaceLockReleased released => ApplyWorkspaceLockReleased(state, released, batch),
            WorkspaceContentErasureAuthorized erased => ApplyWorkspaceContentErasureAuthorized(state, erased, batch),
            WorkspaceFileMutationAccepted accepted => ApplyWorkspaceFileMutationAccepted(state, accepted, batch),
            WorkspaceCommitSucceeded succeeded => ApplyWorkspaceCommitSucceeded(state, succeeded, batch),
            WorkspaceCommitFailed failed => ApplyWorkspaceCommitFailed(state, failed),
            WorkspaceCommitOutcomeUnknown unknown => ApplyWorkspaceCommitOutcomeUnknown(state, unknown),
            // Unknown event types fail loudly. Silently no-op'ing would let a future event
            // type poison the idempotency ledger on cold replay against an older code path.
            _ => throw new InvalidOperationException(
                $"Unhandled folder event type: result code {FolderResultCode.StateTransitionInvalid}."),
        };
    }

    private static FolderState ApplyRepositoryBindingRequested(FolderState state, RepositoryBindingRequested requested)
    {
        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            FolderWorkspaceLifecycleEvent.RepositoryBindingRequested);
        if (!transition.IsAccepted)
        {
            throw new InvalidOperationException("Invalid retained folder workspace transition.");
        }

        return WithWorkspaceTransition(state, requested, transition, null, requested.RepositoryBindingId) with
        {
            MetadataClass = requested.MetadataClass ?? state.MetadataClass,
            RepositoryBindingState = FolderRepositoryBindingState.BindingRequested,
            RepositoryBindingId = requested.RepositoryBindingId,
            ProviderBindingRef = requested.ProviderBindingRef,
            RepositoryProfileRef = requested.RepositoryProfileRef,
            ExternalRepositoryRefFingerprint = null,
            BranchRefPolicyRef = requested.BranchRefPolicyRef,
            BranchRefPolicy = null,
            RepositoryBindingFailureCategory = null,
            RepositoryBindingOutcomeCategory = null,
            RepositoryBindingUpdatedAt = requested.OccurredAt,
            RepositoryBindingActorPrincipalId = requested.ActorPrincipalId,
            RepositoryBindingCorrelationId = requested.CorrelationId,
            RepositoryBindingTaskId = requested.TaskId,
            RepositoryBindingIdempotencyKey = requested.IdempotencyKey,
            RepositoryBindingIdempotencyFingerprint = requested.IdempotencyFingerprint,
        };
    }

    private static FolderState ApplyExistingRepositoryBindingRequested(
        FolderState state,
        ExistingRepositoryBindingRequested requested)
    {
        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            FolderWorkspaceLifecycleEvent.RepositoryBindingRequested);
        if (!transition.IsAccepted)
        {
            throw new InvalidOperationException("Invalid retained folder workspace transition.");
        }

        return WithWorkspaceTransition(state, requested, transition, null, requested.RepositoryBindingId) with
        {
            RepositoryBindingState = FolderRepositoryBindingState.BindingRequested,
            RepositoryBindingId = requested.RepositoryBindingId,
            ProviderBindingRef = requested.ProviderBindingRef,
            RepositoryProfileRef = null,
            ExternalRepositoryRefFingerprint = requested.ExternalRepositoryRefFingerprint,
            BranchRefPolicyRef = requested.BranchRefPolicyRef,
            BranchRefPolicy = null,
            RepositoryBindingFailureCategory = null,
            RepositoryBindingOutcomeCategory = null,
            RepositoryBindingUpdatedAt = requested.OccurredAt,
            RepositoryBindingActorPrincipalId = requested.ActorPrincipalId,
            RepositoryBindingCorrelationId = requested.CorrelationId,
            RepositoryBindingTaskId = requested.TaskId,
            RepositoryBindingIdempotencyKey = requested.IdempotencyKey,
            RepositoryBindingIdempotencyFingerprint = requested.IdempotencyFingerprint,
        };
    }

    private static FolderState ApplyRepositoryBound(FolderState state, RepositoryBound bound)
    {
        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            FolderWorkspaceLifecycleEvent.RepositoryBound);
        if (!transition.IsAccepted)
        {
            throw new InvalidOperationException("Invalid retained folder workspace transition.");
        }

        return WithWorkspaceTransition(state, bound, transition, state.WorkspaceId, bound.RepositoryBindingId) with
        {
            RepositoryBindingState = FolderRepositoryBindingState.Bound,
            RepositoryBindingId = bound.RepositoryBindingId,
            ProviderBindingRef = bound.ProviderBindingRef,
            RepositoryBindingFailureCategory = null,
            RepositoryBindingOutcomeCategory = null,
            RepositoryBindingUpdatedAt = bound.OccurredAt,
            RepositoryBindingCorrelationId = bound.CorrelationId,
            RepositoryBindingTaskId = bound.TaskId,
            RepositoryBindingIdempotencyKey = bound.IdempotencyKey,
            RepositoryBindingIdempotencyFingerprint = bound.IdempotencyFingerprint,
        };
    }

    private static FolderState ApplyRepositoryBindingReplayed(FolderState state, RepositoryBindingReplayed replayed)
    {
        if (!RepositoryBindingReplayed.HasValidPriorEvidence(replayed))
        {
            throw new InvalidOperationException("Malformed repository binding replay evidence.");
        }

        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            FolderWorkspaceLifecycleEvent.RepositoryBound);
        if (!transition.IsAccepted)
        {
            throw new InvalidOperationException("Invalid retained folder workspace transition.");
        }

        return WithWorkspaceTransition(state, replayed, transition, state.WorkspaceId, replayed.RepositoryBindingId) with
        {
            RepositoryBindingState = FolderRepositoryBindingState.Bound,
            RepositoryBindingId = replayed.RepositoryBindingId,
            ProviderBindingRef = replayed.ProviderBindingRef,
            RepositoryBindingFailureCategory = null,
            RepositoryBindingOutcomeCategory = null,
            RepositoryBindingUpdatedAt = replayed.OccurredAt,
            RepositoryBindingCorrelationId = replayed.CorrelationId,
            RepositoryBindingTaskId = replayed.TaskId,
            RepositoryBindingIdempotencyKey = replayed.IdempotencyKey,
            RepositoryBindingIdempotencyFingerprint = replayed.IdempotencyFingerprint,
        };
    }

    private static FolderState ApplyRepositoryBindingFailed(FolderState state, RepositoryBindingFailed failed)
    {
        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            FolderWorkspaceLifecycleEvent.RepositoryBindingFailed);
        if (!transition.IsAccepted)
        {
            throw new InvalidOperationException("Invalid retained folder workspace transition.");
        }

        return WithWorkspaceTransition(state, failed, transition, state.WorkspaceId, failed.RepositoryBindingId) with
        {
            RepositoryBindingState = FolderRepositoryBindingState.Failed,
            RepositoryBindingId = failed.RepositoryBindingId,
            ProviderBindingRef = failed.ProviderBindingRef,
            RepositoryBindingFailureCategory = failed.FailureCategory,
            RepositoryBindingOutcomeCategory = null,
            RepositoryBindingUpdatedAt = failed.OccurredAt,
            RepositoryBindingCorrelationId = failed.CorrelationId,
            RepositoryBindingTaskId = failed.TaskId,
            RepositoryBindingIdempotencyKey = failed.IdempotencyKey,
            RepositoryBindingIdempotencyFingerprint = failed.IdempotencyFingerprint,
        };
    }

    private static FolderState ApplyProviderOutcomeUnknown(FolderState state, ProviderOutcomeUnknown unknown)
    {
        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            FolderWorkspaceLifecycleEvent.ProviderOutcomeUnknown);
        if (!transition.IsAccepted)
        {
            throw new InvalidOperationException("Invalid retained folder workspace transition.");
        }

        return WithWorkspaceTransition(state, unknown, transition, state.WorkspaceId, unknown.RepositoryBindingId) with
        {
            RepositoryBindingState = unknown.ReconciliationRequired
                ? FolderRepositoryBindingState.ReconciliationRequired
                : FolderRepositoryBindingState.UnknownProviderOutcome,
            RepositoryBindingId = unknown.RepositoryBindingId,
            ProviderBindingRef = unknown.ProviderBindingRef,
            RepositoryBindingFailureCategory = null,
            RepositoryBindingOutcomeCategory = unknown.OutcomeCategory,
            RepositoryBindingUpdatedAt = unknown.OccurredAt,
            RepositoryBindingCorrelationId = unknown.CorrelationId,
            RepositoryBindingTaskId = unknown.TaskId,
            RepositoryBindingIdempotencyKey = unknown.IdempotencyKey,
            RepositoryBindingIdempotencyFingerprint = unknown.IdempotencyFingerprint,
        };
    }

    private static FolderState ApplyWorkspaceLifecycleEvent(
        FolderState state,
        FolderWorkspaceLifecycleEventRecorded recorded,
        FolderStateBatchAccumulator? batch)
    {
        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            recorded.WorkspaceLifecycleEvent,
            recorded.DirtyResolution);
        if (!transition.IsAccepted)
        {
            throw new InvalidOperationException("Invalid retained folder workspace transition.");
        }

        FolderState next = WithWorkspaceTransition(state, recorded, transition, recorded.WorkspaceId, recorded.OperationId) with
        {
            WorkspaceActorPrincipalId = recorded.ActorPrincipalId ?? state.WorkspaceActorPrincipalId,
        };

        return transition.NextState == FolderWorkspaceLifecycleState.Committed
            ? CloseTask(next with
            {
                WorkspaceCommitOutcomeCategory = "success",
                WorkspaceCommitReconciliationRequired = false,
                WorkspaceCommitFailureCategory = null
            },
                recorded.WorkspaceId, recorded.TaskId, "committed", recorded.OperationId, recorded.CorrelationId, recorded.OccurredAt, batch)
            : next;
    }

    private static FolderState ApplyWorkspaceLockAcquired(FolderState state, WorkspaceLockAcquired acquired)
    {
        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            acquired.WorkspaceLifecycleEvent);
        if (!transition.IsAccepted)
        {
            throw new InvalidOperationException("Invalid retained folder workspace transition.");
        }

        return WithWorkspaceTransition(state, acquired, transition, acquired.WorkspaceId, acquired.LockId) with
        {
            WorkspaceLockFence = acquired.LockFence ?? checked(state.WorkspaceLockFence + 1),
            WorkspaceLockId = acquired.LockId,
            WorkspaceLockIntent = acquired.LockIntent,
            WorkspaceLockRequestedLeaseSeconds = acquired.RequestedLeaseSeconds,
            WorkspaceLockHolderTaskId = acquired.HolderTaskId,
            WorkspaceLockAcquiredAt = acquired.AcquiredAt,
            WorkspaceLockEffectiveAt = acquired.EffectiveAt,
            WorkspaceLockExpiresAt = acquired.ExpiresAt,
            WorkspaceLockRetryEligibilityBasis = acquired.RetryEligibilityBasis,
        };
    }

    private static FolderState ApplyWorkspaceLockReleased(
        FolderState state,
        WorkspaceLockReleased released,
        FolderStateBatchAccumulator? batch)
    {
        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            released.WorkspaceLifecycleEvent);
        if (!transition.IsAccepted)
        {
            throw new InvalidOperationException("Invalid retained folder workspace transition.");
        }

        FolderState next = WithWorkspaceTransition(state, released, transition, released.WorkspaceId, released.LockId) with
        {
            WorkspaceLockId = null,
            WorkspaceLockIntent = null,
            WorkspaceLockRequestedLeaseSeconds = null,
            WorkspaceLockHolderTaskId = null,
            WorkspaceLockAcquiredAt = null,
            WorkspaceLockEffectiveAt = null,
            WorkspaceLockExpiresAt = null,
            WorkspaceLockRetryEligibilityBasis = null,
        };

        return state.WorkspaceLifecycleState == FolderWorkspaceLifecycleState.Locked
            ? CloseTask(next, released.WorkspaceId, released.HolderTaskId, "ready", released.LockId,
                released.CorrelationId, released.OccurredAt, batch)
            : next;
    }

    private static FolderState ApplyWorkspaceContentErasureAuthorized(
        FolderState state,
        WorkspaceContentErasureAuthorized erased,
        FolderStateBatchAccumulator? batch)
    {
        if (batch is not null)
        {
            batch.RecordContentErasureGrant(state, erased.ReceiptId, erased.SourceGeneration);
            return state;
        }

        return state with
        {
            ContentErasureGrants = new Dictionary<string, long>(state.ContentErasureGrants, StringComparer.Ordinal)
            { [erased.ReceiptId] = erased.SourceGeneration }.ToFrozenDictionary(StringComparer.Ordinal),
        };
    }

    private static FolderState ApplyWorkspaceFileMutationAccepted(
        FolderState state,
        WorkspaceFileMutationAccepted accepted,
        FolderStateBatchAccumulator? batch)
    {
        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            accepted.WorkspaceLifecycleEvent);
        if (!transition.IsAccepted)
        {
            throw new InvalidOperationException("Invalid retained folder workspace transition.");
        }

        if (batch is not null)
        {
            RecordContentPublication(state, accepted, batch);
            batch.ApplyFileIdentity(state, accepted);
            return WithWorkspaceTransition(state, accepted, transition, accepted.WorkspaceId, accepted.OperationId) with
            {
                WorkspaceNativeProviderWork = state.WorkspaceNativeProviderWork || state.WorkspaceNativeLease && accepted.ContentBinding?.AcceptedSdkKey is null,
            };
        }

        return WithWorkspaceTransition(state, accepted, transition, accepted.WorkspaceId, accepted.OperationId) with
        {
            WorkspaceNativeProviderWork = state.WorkspaceNativeProviderWork || state.WorkspaceNativeLease && accepted.ContentBinding?.AcceptedSdkKey is null,
            ContentPublications = RecordContentPublication(state, accepted),
            FileIdentities = FolderFileIdentityState.Apply(state.FileIdentities, accepted),
        };
    }

    private static void RecordContentPublication(
        FolderState state,
        WorkspaceFileMutationAccepted accepted,
        FolderStateBatchAccumulator batch)
    {
        if (accepted.ContentBinding is not { } binding)
        {
            return;
        }

        ValidateContentBindingFields(state, accepted, binding,
            hasErasureGrant: binding.ReceiptId is not null && batch.HasContentErasureGrant(state, binding.ReceiptId),
            hasDuplicateKey: batch.ContainsContentPublication(state, accepted.IdempotencyKey));
        long previous = batch.GetMaxContentVersion(state, binding.FileId);
        if (binding.Version != previous + 1)
        {
            throw new InvalidOperationException("Invalid workspace content version.");
        }

        batch.RecordContentPublication(state, accepted.IdempotencyKey, binding);
    }

    private static IReadOnlyDictionary<string, WorkspaceContentBinding> RecordContentPublication(
        FolderState state, WorkspaceFileMutationAccepted accepted)
    {
        if (accepted.ContentBinding is not { } binding) return state.ContentPublications;
        ValidateContentBindingFields(state, accepted, binding,
            hasErasureGrant: binding.ReceiptId is not null && state.ContentErasureGrants.ContainsKey(binding.ReceiptId),
            hasDuplicateKey: state.ContentPublications.ContainsKey(accepted.IdempotencyKey));
        long previous = state.ContentPublications.Values.Where(item => item.FileId == binding.FileId)
            .Select(item => item.Version).DefaultIfEmpty(0).Max();
        if (binding.Version != previous + 1) throw new InvalidOperationException("Invalid workspace content version.");
        var next = new Dictionary<string, WorkspaceContentBinding>(state.ContentPublications, StringComparer.Ordinal)
        { [accepted.IdempotencyKey] = binding };
        return next.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static void ValidateContentBindingFields(
        FolderState state,
        WorkspaceFileMutationAccepted accepted,
        WorkspaceContentBinding binding,
        bool hasErasureGrant,
        bool hasDuplicateKey)
    {
        if (binding.ManagedTenantId != accepted.ManagedTenantId || binding.FolderId != accepted.FolderId
            || binding.WorkspaceId != accepted.WorkspaceId || binding.TaskId != accepted.TaskId
            || (binding.CommandId != accepted.IdempotencyKey && accepted.IdempotencyKey != WorkspaceContentBinding.BatchItemKey(binding.CommandId, binding.OperationId))
            || binding.FileId != accepted.OwnerFileId
            || binding.OperationId != accepted.OperationId || binding.FileOperationKind != accepted.FileOperationKind
            || binding.PathMetadataDigest != accepted.PathMetadataDigest || binding.LockFence != state.WorkspaceLockFence
            || binding.Version <= 0 || binding.ExpectedVersion < 0
            || binding.ContentHashReference != accepted.ContentHashReference || binding.ByteLength != accepted.ByteLength
            || binding.MediaType != accepted.MediaType || binding.PolicyVersion != "1.1.0"
            || string.IsNullOrWhiteSpace(binding.PolicyDigest)
            || (binding.FileOperationKind == "remove") != (binding.ReceiptId is null)
            || hasErasureGrant
            || hasDuplicateKey)
        {
            throw new InvalidOperationException("Invalid authoritative workspace content binding.");
        }
    }

    private static FolderState ApplyWorkspaceCommitSucceeded(
        FolderState state,
        WorkspaceCommitSucceeded succeeded,
        FolderStateBatchAccumulator? batch)
    {
        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            succeeded.WorkspaceLifecycleEvent);
        if (!transition.IsAccepted)
        {
            throw new InvalidOperationException("Invalid retained folder workspace transition.");
        }

        IReadOnlyDictionary<string, string> committedReferences = state.CommittedContentReferences;
        if (batch is not null)
        {
            batch.SnapshotCommittedContentReferences(state);
        }
        else
        {
            committedReferences = state.ContentPublications.Values
                .Where(binding => binding.ReceiptId is not null && state.FileIdentities.TryGetValue(binding.FileId, out var file) && file.Active)
                .GroupBy(binding => binding.FileId, StringComparer.Ordinal)
                .ToFrozenDictionary(group => group.Key, group => group.MaxBy(binding => binding.Version)!.ReceiptId!, StringComparer.Ordinal);
        }

        FolderState next = WithWorkspaceTransition(state, succeeded, transition, succeeded.WorkspaceId, succeeded.OperationId) with
        {
            CommittedContentReferences = committedReferences,
            WorkspaceCommitOperationId = succeeded.OperationId,
            WorkspaceCommitReference = succeeded.CommitReference,
            WorkspaceCommitFailureCategory = null,
            WorkspaceCommitOutcomeCategory = succeeded.ProviderOutcomeCategory,
            WorkspaceCommitAuthorMetadataReference = succeeded.AuthorMetadataReference,
            WorkspaceCommitBranchRefTarget = succeeded.BranchRefTarget,
            WorkspaceCommitMessageClassification = succeeded.CommitMessageClassification,
            WorkspaceCommitChangedPathMetadataDigest = succeeded.ChangedPathMetadataDigest,
            WorkspaceCommitReconciliationReference = null,
            WorkspaceCommitReconciliationRequired = false,
            WorkspaceCommitAuditMetadataKeys = CanonicalizeAuditMetadataKeys(succeeded.AuditMetadataKeys),
        };

        return CloseTask(next, succeeded.WorkspaceId, succeeded.TaskId, "committed", succeeded.OperationId,
            succeeded.CorrelationId, succeeded.OccurredAt, batch);
    }

    private static FolderState CloseTask(FolderState state, string workspaceId, string taskId,
        string terminalState, string operationId, string correlationId, DateTimeOffset occurredAt,
        FolderStateBatchAccumulator? batch)
    {
        string key = FolderState.TaskBindingKey(workspaceId, taskId);
        FolderTaskClosure closure = new(workspaceId, taskId, terminalState, operationId, correlationId, occurredAt);
        if (batch is not null)
        {
            batch.TryAddTaskClosure(state, key, closure);
            return state;
        }

        Dictionary<string, FolderTaskClosure> closures = new(state.TaskClosures, StringComparer.Ordinal);
        closures.TryAdd(key, closure);
        return state with { TaskClosures = closures.ToFrozenDictionary(StringComparer.Ordinal) };
    }

    private static FolderState ApplyWorkspaceCommitFailed(FolderState state, WorkspaceCommitFailed failed)
    {
        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            failed.WorkspaceLifecycleEvent);
        if (!transition.IsAccepted)
        {
            throw new InvalidOperationException("Invalid retained folder workspace transition.");
        }

        return WithWorkspaceTransition(state, failed, transition, failed.WorkspaceId, failed.OperationId) with
        {
            WorkspaceCommitOperationId = failed.OperationId,
            WorkspaceCommitReference = null,
            WorkspaceCommitFailureCategory = failed.FailureCategory,
            WorkspaceCommitOutcomeCategory = failed.ProviderOutcomeCategory,
            WorkspaceCommitAuthorMetadataReference = failed.AuthorMetadataReference,
            WorkspaceCommitBranchRefTarget = failed.BranchRefTarget,
            WorkspaceCommitMessageClassification = failed.CommitMessageClassification,
            WorkspaceCommitChangedPathMetadataDigest = failed.ChangedPathMetadataDigest,
            WorkspaceCommitReconciliationReference = null,
            WorkspaceCommitReconciliationRequired = false,
            WorkspaceCommitAuditMetadataKeys = CanonicalizeAuditMetadataKeys(failed.AuditMetadataKeys),
        };
    }

    private static FolderState ApplyWorkspaceCommitOutcomeUnknown(FolderState state, WorkspaceCommitOutcomeUnknown unknown)
    {
        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            unknown.WorkspaceLifecycleEvent);
        if (!transition.IsAccepted)
        {
            throw new InvalidOperationException("Invalid retained folder workspace transition.");
        }

        return WithWorkspaceTransition(state, unknown, transition, unknown.WorkspaceId, unknown.OperationId) with
        {
            WorkspaceCommitOperationId = unknown.OperationId,
            WorkspaceCommitReference = null,
            WorkspaceCommitFailureCategory = null,
            WorkspaceCommitOutcomeCategory = unknown.ProviderOutcomeCategory,
            WorkspaceCommitAuthorMetadataReference = unknown.AuthorMetadataReference,
            WorkspaceCommitBranchRefTarget = unknown.BranchRefTarget,
            WorkspaceCommitMessageClassification = unknown.CommitMessageClassification,
            WorkspaceCommitChangedPathMetadataDigest = unknown.ChangedPathMetadataDigest,
            WorkspaceCommitReconciliationReference = unknown.ReconciliationReference,
            WorkspaceCommitReconciliationRequired = unknown.ReconciliationRequired,
            WorkspaceCommitAuditMetadataKeys = CanonicalizeAuditMetadataKeys(unknown.AuditMetadataKeys),
        };
    }

    private static FolderState ApplyWorkspacePreparationRequested(
        FolderState state,
        WorkspacePreparationRequested requested)
    {
        FolderState next = state with
        {
            WorkspaceId = requested.WorkspaceId,
            WorkspacePolicyRef = requested.WorkspacePolicyRef,
            WorkspaceOperationId = requested.WorkspaceId,
            WorkspaceCorrelationId = requested.CorrelationId,
            WorkspaceTaskId = requested.TaskId,
            WorkspaceActorPrincipalId = requested.ActorPrincipalId,
            WorkspaceLifecycleUpdatedAt = requested.OccurredAt,
        };
        // Commit evidence belongs to the previous workspace, whose projection and task
        // closure remain retained independently. A new binding has no provider outcome.
        return state.WorkspaceId == requested.WorkspaceId ? next : next with
        {
            WorkspaceCommitOperationId = null,
            WorkspaceCommitReference = null,
            WorkspaceCommitFailureCategory = null,
            WorkspaceCommitOutcomeCategory = null,
            WorkspaceCommitAuthorMetadataReference = null,
            WorkspaceCommitBranchRefTarget = null,
            WorkspaceCommitMessageClassification = null,
            WorkspaceCommitChangedPathMetadataDigest = null,
            WorkspaceCommitReconciliationReference = null,
            WorkspaceCommitReconciliationRequired = false,
            WorkspaceCommitAuditMetadataKeys = null,
        };
    }

    private static FolderState WithWorkspaceTransition(
        FolderState state,
        IFolderEvent folderEvent,
        FolderWorkspaceTransitionResult transition,
        string? workspaceId,
        string? operationId)
        => state with
        {
            WorkspaceLifecycleState = transition.NextState,
            WorkspaceOperatorDisposition = transition.OperatorDisposition,
            WorkspaceId = string.IsNullOrWhiteSpace(workspaceId) ? state.WorkspaceId : workspaceId,
            WorkspaceLifecycleEvent = transition.AttemptedEvent,
            WorkspaceOperationId = string.IsNullOrWhiteSpace(operationId) ? state.WorkspaceOperationId : operationId,
            WorkspaceCorrelationId = folderEvent.CorrelationId,
            WorkspaceTaskId = folderEvent.TaskId,
            WorkspaceActorPrincipalId = ActorPrincipalId(folderEvent) ?? state.WorkspaceActorPrincipalId,
            WorkspaceLifecycleUpdatedAt = folderEvent.OccurredAt,
        };

    private static string? ActorPrincipalId(IFolderEvent folderEvent)
        => folderEvent switch
        {
            WorkspacePreparationRequested value => value.ActorPrincipalId,
            WorkspaceLockAcquired value => value.ActorPrincipalId,
            WorkspaceLockReleased value => value.ActorPrincipalId,
            WorkspaceContentErasureAuthorized value => value.ActorPrincipalId,
            WorkspaceFileMutationAccepted value => value.ActorPrincipalId,
            WorkspaceCommitSucceeded value => value.ActorPrincipalId,
            WorkspaceCommitFailed value => value.ActorPrincipalId,
            WorkspaceCommitOutcomeUnknown value => value.ActorPrincipalId,
            _ => null,
        };

    private static FolderState ApplyFolderAccessGranted(
        FolderState state,
        FolderAccessGranted granted,
        FolderStateBatchAccumulator? batch)
    {
        IReadOnlyDictionary<FolderAccessEntryKey, FolderAccessOverride> current =
            batch is null ? state.AccessOverrides : batch.CurrentAccessOverrides(state);
        FolderAccessEntryKey key = new(
            granted.ManagedTenantId,
            granted.FolderId,
            granted.PrincipalKind,
            granted.PrincipalId,
            granted.Action);

        // Replace the override only if the new event is at least as recent as the recorded
        // sequence. Stale or out-of-order events keep the existing override intact rather
        // than letting a smaller sequence regress per-override metadata.
        IReadOnlyDictionary<FolderAccessEntryKey, FolderAccessOverride> nextOverrides = state.AccessOverrides;
        if (!(current.TryGetValue(key, out FolderAccessOverride? existing)
            && granted.AccessSequence < existing.AccessSequence))
        {
            // Preserve prior revocation history across a grant→revoke→grant cycle so C7
            // freshness checks can still see that this tuple was revoked at a known sequence.
            IReadOnlyList<FolderAccessRevocationRecord> history = existing?.RevocationHistory ?? [];
            FolderAccessOverride replacement = new(
                key,
                IsGranted: true,
                granted.AccessSequence,
                granted.OccurredAt,
                OperationIntent: "grant",
                granted.ActorPrincipalId,
                granted.CorrelationId,
                granted.TaskId,
                granted.IdempotencyKey,
                history);
            if (batch is not null)
            {
                batch.SetAccessOverride(state, key, replacement);
            }
            else
            {
                nextOverrides = ReplaceOverride(current, key, replacement);
            }
        }

        return state with
        {
            AccessOverrides = nextOverrides,
            AccessSequence = AdvanceWatermark(state.AccessSequence, granted.AccessSequence),
        };
    }

    private static FolderState ApplyFolderAccessRevoked(
        FolderState state,
        FolderAccessRevoked revoked,
        FolderStateBatchAccumulator? batch)
    {
        IReadOnlyDictionary<FolderAccessEntryKey, FolderAccessOverride> current =
            batch is null ? state.AccessOverrides : batch.CurrentAccessOverrides(state);
        FolderAccessEntryKey key = new(
            revoked.ManagedTenantId,
            revoked.FolderId,
            revoked.PrincipalKind,
            revoked.PrincipalId,
            revoked.Action);

        IReadOnlyDictionary<FolderAccessEntryKey, FolderAccessOverride> nextOverrides = state.AccessOverrides;
        if (!(current.TryGetValue(key, out FolderAccessOverride? existing)
            && revoked.AccessSequence < existing.AccessSequence))
        {
            FolderAccessRevocationRecord record = new(
                revoked.AccessSequence,
                revoked.OccurredAt,
                revoked.ActorPrincipalId,
                revoked.CorrelationId,
                revoked.TaskId,
                revoked.IdempotencyKey);

            IReadOnlyList<FolderAccessRevocationRecord> history = existing is null
                ? [record]
                : [.. existing.RevocationHistory, record];

            FolderAccessOverride replacement = new(
                key,
                IsGranted: false,
                revoked.AccessSequence,
                revoked.OccurredAt,
                OperationIntent: "revoke",
                revoked.ActorPrincipalId,
                revoked.CorrelationId,
                revoked.TaskId,
                revoked.IdempotencyKey,
                history);
            if (batch is not null)
            {
                batch.SetAccessOverride(state, key, replacement);
            }
            else
            {
                nextOverrides = ReplaceOverride(current, key, replacement);
            }
        }

        return state with
        {
            AccessOverrides = nextOverrides,
            AccessSequence = AdvanceWatermark(state.AccessSequence, revoked.AccessSequence),
        };
    }

    // ACL overrides are part of the transition state. The next event can read what this event wrote.
    private static IReadOnlyDictionary<FolderAccessEntryKey, FolderAccessOverride> ReplaceOverride(
        IReadOnlyDictionary<FolderAccessEntryKey, FolderAccessOverride> current,
        FolderAccessEntryKey key,
        FolderAccessOverride @override)
    {
        Dictionary<FolderAccessEntryKey, FolderAccessOverride> next = new(current)
        {
            [key] = @override,
        };
        return next.ToFrozenDictionary();
    }

    private static long AdvanceWatermark(long current, long candidate)
        => candidate > current ? candidate : current;

    private static Dictionary<string, string>? RecordIdempotency(
        Dictionary<string, string>? pending,
        IReadOnlyDictionary<string, string> initial,
        IFolderEvent folderEvent)
    {
        if (!string.IsNullOrWhiteSpace(folderEvent.IdempotencyKey))
        {
            pending ??= new Dictionary<string, string>(initial, StringComparer.Ordinal);
            pending[folderEvent.IdempotencyKey] = folderEvent.IdempotencyFingerprint;
        }

        return pending;
    }

    // Publish the fingerprint map only at the fold boundary. Transitions do not inspect it.
    private static FolderState WithFingerprints(FolderState state, Dictionary<string, string>? pending)
        => pending is null ? state : state with { IdempotencyFingerprints = pending.ToFrozenDictionary(StringComparer.Ordinal) };

    // Re-canonicalize on apply so events produced by a future buggy writer with mixed-case,
    // unsorted, or duplicate tags do not propagate that drift into state.
    private static IReadOnlyList<string> CanonicalizeTags(IReadOnlyList<string> tags)
        => tags
            .Where(static tag => !string.IsNullOrWhiteSpace(tag))
            .Select(static tag => tag.Trim())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static IReadOnlyList<string>? CanonicalizeAuditMetadataKeys(IReadOnlyList<string>? auditMetadataKeys)
        => auditMetadataKeys is { Count: > 0 }
            ? auditMetadataKeys.Order(StringComparer.Ordinal).ToArray()
            : null;
}
