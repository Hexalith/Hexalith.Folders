namespace Hexalith.Folders.Aggregates.Folder;

public static class FolderAggregate
{
    public static FolderResult Handle(FolderState state, CreateFolder command, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(command);
        return Create(state, command, occurredAt, FolderCommandValidator.Validate(command));
    }

    /// <summary>Creates the Folder for an already verified create-only owner provisioning request.</summary>
    internal static FolderResult HandleProvisioning(CreateFolder command, DateTimeOffset occurredAt)
        => Create(FolderState.Empty, command, occurredAt, FolderCommandValidator.ValidateProvisioning(command));

    private static FolderResult Create(FolderState state, CreateFolder command, DateTimeOffset occurredAt,
        FolderCommandValidationResult validation)
    {
        if (!validation.IsAccepted)
        {
            return FolderResult.Rejected(command, validation.Code);
        }

        if (state.IdempotencyFingerprints.TryGetValue(command.IdempotencyKey, out string? priorFingerprint))
        {
            return string.Equals(priorFingerprint, validation.IdempotencyFingerprint, StringComparison.Ordinal)
                ? FolderResult.Replayed(command)
                : FolderResult.Rejected(command, FolderResultCode.IdempotencyConflict);
        }

        if (state.IsCreated)
        {
            return FolderResult.Rejected(command, FolderResultCode.DuplicateFolder);
        }

        FolderCreated created = new(
            command.ManagedTenantId,
            command.OrganizationId,
            command.FolderId,
            command.DisplayName.Trim(),
            string.IsNullOrWhiteSpace(command.Description) ? null : command.Description.Trim(),
            string.IsNullOrWhiteSpace(command.PathLabel) ? null : command.PathLabel.Trim(),
            validation.CanonicalTags,
            FolderLifecycleState.Active,
            FolderRepositoryBindingState.Unbound,
            command.ActorPrincipalId,
            command.CorrelationId,
            command.TaskId,
            command.IdempotencyKey,
            validation.IdempotencyFingerprint!,
            occurredAt)
        {
            ParentFolderId = command.ParentFolderId,
            MetadataClass = command.MetadataClass,
        };

        return FolderResult.Accepted(command, [created]);
    }

    public static FolderResult Handle(FolderState state, IFolderAccessCommand command, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(command);

        FolderCommandValidationResult validation = FolderCommandValidator.Validate(command);
        if (!validation.IsAccepted)
        {
            return FolderResult.Rejected(command, validation.Code);
        }

        if (state.IdempotencyFingerprints.TryGetValue(command.IdempotencyKey, out string? priorFingerprint))
        {
            return string.Equals(priorFingerprint, validation.IdempotencyFingerprint, StringComparison.Ordinal)
                ? FolderResult.Rejected(command, FolderResultCode.AlreadyApplied)
                : FolderResult.Rejected(command, FolderResultCode.IdempotencyConflict);
        }

        if (!state.IsCreated)
        {
            return FolderResult.Rejected(command, FolderResultCode.FolderNotFound);
        }

        FolderResultCode activeMutationGuard = FolderActiveMutationGuard.Evaluate(state, FolderActiveMutationCategory.FolderAcl);
        if (activeMutationGuard != FolderResultCode.Accepted)
        {
            return FolderResult.Rejected(command, activeMutationGuard);
        }

        return command switch
        {
            GrantFolderAccess => Grant(state, command, validation, occurredAt),
            RevokeFolderAccess => Revoke(state, command, validation, occurredAt),
            _ => FolderResult.Rejected(command, FolderResultCode.ValidationFailed),
        };
    }

    public static FolderResult Handle(FolderState state, ArchiveFolder command, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(command);

        FolderCommandValidationResult validation = FolderCommandValidator.Validate(command);
        if (!validation.IsAccepted)
        {
            return FolderResult.Rejected(command, validation.Code);
        }

        string idempotencyFingerprint = command.DecisionIdempotencyFingerprint ?? validation.IdempotencyFingerprint!;

        // Check folder existence before idempotency. Probing the idempotency map on an
        // uncreated folder could surface IdempotentReplay/IdempotencyConflict and leak
        // whether a prior key was ever applied for a folder the caller cannot observe.
        if (!state.IsCreated)
        {
            return FolderResult.Rejected(command, FolderResultCode.FolderNotFound);
        }

        // Idempotency check BEFORE lifecycle. Same idempotency key already recorded on this
        // stream means the prior archive command was accepted (its FolderArchived event is
        // what put the folder in Archived state), so this is a logical replay, not a new
        // attempt. Different-key archive against an already-archived folder falls through to
        // the AlreadyArchived state check below. This ordering also lets the gate's
        // ResolveAppendConflict reread surface IdempotentReplay/IdempotencyConflict correctly
        // when a racer's archive won the append race.
        if (state.IdempotencyFingerprints.TryGetValue(command.IdempotencyKey, out string? priorFingerprint))
        {
            return string.Equals(priorFingerprint, idempotencyFingerprint, StringComparison.Ordinal)
                ? FolderResult.Replayed(command)
                : FolderResult.Rejected(command, FolderResultCode.IdempotencyConflict);
        }

        if (state.LifecycleState == FolderLifecycleState.Archived)
        {
            return FolderResult.Rejected(command, FolderResultCode.AlreadyArchived);
        }

        FolderArchived archived = new(
            command.ManagedTenantId,
            command.OrganizationId,
            command.FolderId,
            validation.ArchiveReasonCode!.Value,
            command.ActorPrincipalId,
            command.CorrelationId,
            command.TaskId,
            command.IdempotencyKey,
            idempotencyFingerprint,
            occurredAt);

        return FolderResult.Accepted(command, [archived]);
    }

    public static FolderResult Handle(FolderState state, CreateRepositoryBackedFolder command, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(command);

        FolderCommandValidationResult validation = FolderCommandValidator.Validate(command);
        if (!validation.IsAccepted)
        {
            return FolderResult.Rejected(command, validation.Code);
        }

        if (!state.IsCreated)
        {
            return FolderResult.Rejected(command, FolderResultCode.FolderNotFound);
        }

        FolderResultCode activeMutationGuard = FolderActiveMutationGuard.Evaluate(state, FolderActiveMutationCategory.RepositoryBinding);
        if (activeMutationGuard != FolderResultCode.Accepted)
        {
            return FolderResult.Rejected(command, activeMutationGuard);
        }

        if (state.IdempotencyFingerprints.TryGetValue(command.IdempotencyKey, out string? priorFingerprint))
        {
            return string.Equals(priorFingerprint, validation.IdempotencyFingerprint, StringComparison.Ordinal)
                ? FolderResult.Replayed(command)
                : FolderResult.Rejected(command, FolderResultCode.IdempotencyConflict);
        }

        if (state.RepositoryBindingState is not null
            && state.RepositoryBindingState != FolderRepositoryBindingState.Unbound)
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }

        RepositoryBindingRequested requested = new(
            command.ManagedTenantId,
            command.OrganizationId,
            command.FolderId,
            command.RepositoryBindingId,
            command.ProviderBindingRef,
            command.RepositoryProfileRef,
            command.BranchRefPolicyRef,
            command.ActorPrincipalId,
            command.CorrelationId,
            command.TaskId,
            command.IdempotencyKey,
            validation.IdempotencyFingerprint!,
            occurredAt)
        {
            MetadataClass = command.MetadataClass,
        };

        return FolderResult.Accepted(command, [requested]);
    }

    public static FolderResult Handle(FolderState state, BindRepository command, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(command);

        FolderCommandValidationResult validation = FolderCommandValidator.Validate(command);
        if (!validation.IsAccepted)
        {
            return FolderResult.Rejected(command, validation.Code);
        }

        if (!state.IsCreated)
        {
            return FolderResult.Rejected(command, FolderResultCode.FolderNotFound);
        }

        if (state.IdempotencyFingerprints.TryGetValue(command.IdempotencyKey, out string? priorFingerprint))
        {
            return string.Equals(priorFingerprint, validation.IdempotencyFingerprint, StringComparison.Ordinal)
                ? FolderResult.Replayed(command)
                : FolderResult.Rejected(command, FolderResultCode.IdempotencyConflict);
        }

        FolderResultCode activeMutationGuard = FolderActiveMutationGuard.Evaluate(state, FolderActiveMutationCategory.RepositoryBinding);
        if (activeMutationGuard != FolderResultCode.Accepted)
        {
            return FolderResult.Rejected(command, activeMutationGuard);
        }

        if (state.RepositoryBindingState is not null
            && state.RepositoryBindingState != FolderRepositoryBindingState.Unbound)
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }

        ExistingRepositoryBindingRequested requested = new(
            command.ManagedTenantId,
            command.OrganizationId,
            command.FolderId,
            command.RepositoryBindingId,
            command.ProviderBindingRef,
            FolderCommandValidator.ExternalRepositoryRefFingerprint(command),
            command.BranchRefPolicyRef,
            command.ActorPrincipalId,
            command.CorrelationId,
            command.TaskId,
            command.IdempotencyKey,
            validation.IdempotencyFingerprint!,
            occurredAt);

        return FolderResult.Accepted(command, [requested]);
    }

    public static FolderResult Handle(FolderState state, ConfigureBranchRefPolicy command, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(command);

        FolderCommandValidationResult validation = FolderCommandValidator.Validate(command);
        if (!validation.IsAccepted)
        {
            return FolderResult.Rejected(command, validation.Code);
        }

        if (!state.IsCreated)
        {
            return FolderResult.Rejected(command, FolderResultCode.FolderNotFound);
        }

        FolderResultCode activeMutationGuard = FolderActiveMutationGuard.Evaluate(state, FolderActiveMutationCategory.BranchRef);
        if (activeMutationGuard != FolderResultCode.Accepted)
        {
            return FolderResult.Rejected(command, activeMutationGuard);
        }

        if (state.IdempotencyFingerprints.TryGetValue(command.IdempotencyKey, out string? priorFingerprint))
        {
            return string.Equals(priorFingerprint, validation.IdempotencyFingerprint, StringComparison.Ordinal)
                ? FolderResult.Replayed(command)
                : FolderResult.Rejected(command, FolderResultCode.IdempotencyConflict);
        }

        if (state.RepositoryBindingState != FolderRepositoryBindingState.Bound
            || string.IsNullOrWhiteSpace(state.RepositoryBindingId)
            || !string.Equals(state.RepositoryBindingId, command.RepositoryBindingId, StringComparison.Ordinal))
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }

        BranchRefPolicyConfigured configured = new(
            command.ManagedTenantId,
            command.OrganizationId,
            command.FolderId,
            command.RepositoryBindingId,
            command.PolicyRef,
            command.DefaultRef,
            command.AllowedRefPatterns.ToArray(),
            command.ProtectedRefPatterns?.ToArray() ?? [],
            command.ActorPrincipalId,
            command.CorrelationId,
            command.TaskId,
            command.IdempotencyKey,
            validation.IdempotencyFingerprint!,
            occurredAt);

        return FolderResult.Accepted(command, [configured]);
    }

    public static FolderResult Handle(FolderState state, PrepareWorkspace command, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(command);

        FolderCommandValidationResult validation = FolderCommandValidator.Validate(command);
        if (!validation.IsAccepted)
        {
            return FolderResult.Rejected(command, validation.Code);
        }

        if (!state.IsCreated)
        {
            return FolderResult.Rejected(command, FolderResultCode.FolderNotFound);
        }

        FolderResultCode activeMutationGuard = FolderActiveMutationGuard.Evaluate(state, FolderActiveMutationCategory.Workspace);
        if (activeMutationGuard != FolderResultCode.Accepted)
        {
            return FolderResult.Rejected(command, activeMutationGuard);
        }

        if (state.IdempotencyFingerprints.TryGetValue(command.IdempotencyKey, out string? priorFingerprint))
        {
            return string.Equals(priorFingerprint, validation.IdempotencyFingerprint, StringComparison.Ordinal)
                ? FolderResult.Replayed(command)
                : FolderResult.Rejected(command, FolderResultCode.IdempotencyConflict);
        }

        if (state.IsTaskClosed(command.WorkspaceId, command.TaskId))
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }

        if (state.RepositoryBindingState != FolderRepositoryBindingState.Bound
            || !string.Equals(state.RepositoryBindingId, command.RepositoryBindingId, StringComparison.Ordinal)
            || !string.Equals(state.BranchRefPolicyRef, command.BranchRefPolicyRef, StringComparison.Ordinal)
            || state.BranchRefPolicy is null
            || !string.Equals(state.BranchRefPolicy.RepositoryBindingId, command.RepositoryBindingId, StringComparison.Ordinal)
            || !string.Equals(state.BranchRefPolicy.PolicyRef, command.BranchRefPolicyRef, StringComparison.Ordinal))
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }

        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            FolderWorkspaceLifecycleEvent.WorkspacePrepared);
        if (!transition.IsAccepted)
        {
            return FolderResult.Rejected(command, transition.Code);
        }

        WorkspacePreparationRequested requested = new(
            command.ManagedTenantId,
            command.OrganizationId,
            command.FolderId,
            command.WorkspaceId,
            command.RepositoryBindingId,
            command.BranchRefPolicyRef,
            command.WorkspacePolicyRef,
            command.ActorPrincipalId,
            command.CorrelationId,
            command.TaskId,
            command.IdempotencyKey,
            validation.IdempotencyFingerprint!,
            occurredAt);

        return FolderResult.Accepted(command, [requested]);
    }

    public static FolderResult Handle(FolderState state, LockWorkspace command, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(command);

        FolderCommandValidationResult validation = FolderCommandValidator.Validate(command);
        if (!validation.IsAccepted)
        {
            return FolderResult.Rejected(command, validation.Code);
        }

        if (!state.IsCreated)
        {
            return FolderResult.Rejected(command, FolderResultCode.FolderNotFound);
        }

        FolderResultCode activeMutationGuard = FolderActiveMutationGuard.Evaluate(state, FolderActiveMutationCategory.Workspace);
        if (activeMutationGuard != FolderResultCode.Accepted)
        {
            return FolderResult.Rejected(command, activeMutationGuard);
        }

        if (state.IdempotencyFingerprints.TryGetValue(command.IdempotencyKey, out string? priorFingerprint))
        {
            return string.Equals(priorFingerprint, validation.IdempotencyFingerprint, StringComparison.Ordinal)
                ? FolderResult.Replayed(command)
                : FolderResult.Rejected(command, FolderResultCode.IdempotencyConflict);
        }

        if (state.IsTaskClosed(command.WorkspaceId, command.TaskId))
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }

        if (state.RepositoryBindingState != FolderRepositoryBindingState.Bound
            || string.IsNullOrWhiteSpace(state.WorkspaceId)
            || !string.Equals(state.WorkspaceId, command.WorkspaceId, StringComparison.Ordinal))
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }

        if (state.WorkspaceLifecycleState == FolderWorkspaceLifecycleState.Locked)
        {
            return FolderResult.Rejected(command, FolderResultCode.LockConflict);
        }

        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            FolderWorkspaceLifecycleEvent.WorkspaceLocked);
        if (!transition.IsAccepted)
        {
            return FolderResult.Rejected(command, transition.Code);
        }

        DateTimeOffset expiresAt = occurredAt.AddSeconds(command.RequestedLeaseSeconds);
        WorkspaceLockAcquired acquired = new(
            command.ManagedTenantId,
            command.OrganizationId,
            command.FolderId,
            command.WorkspaceId,
            FolderWorkspaceLifecycleEvent.WorkspaceLocked,
            FolderCommandValidator.DeriveWorkspaceLockId(command, validation.IdempotencyFingerprint!),
            command.LockIntent,
            command.RequestedLeaseSeconds,
            command.TaskId,
            AcquiredAt: occurredAt,
            EffectiveAt: occurredAt,
            ExpiresAt: expiresAt,
            RetryEligibilityBasis: "lease_until_expiry",
            command.ActorPrincipalId,
            command.CorrelationId,
            command.TaskId,
            command.IdempotencyKey,
            validation.IdempotencyFingerprint!,
            occurredAt)
        {
            LockFence = checked(state.WorkspaceLockFence + 1),
        };

        return FolderResult.Accepted(command, [acquired]);
    }

    public static FolderResult Handle(FolderState state, ReleaseWorkspaceLock command, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(command);

        FolderCommandValidationResult validation = FolderCommandValidator.Validate(command);
        if (!validation.IsAccepted)
        {
            return FolderResult.Rejected(command, validation.Code);
        }

        if (!state.IsCreated)
        {
            return FolderResult.Rejected(command, FolderResultCode.FolderNotFound);
        }

        FolderResultCode activeMutationGuard = FolderActiveMutationGuard.Evaluate(state, FolderActiveMutationCategory.Workspace);
        if (activeMutationGuard != FolderResultCode.Accepted)
        {
            return FolderResult.Rejected(command, activeMutationGuard);
        }

        if (state.IdempotencyFingerprints.TryGetValue(command.IdempotencyKey, out string? priorFingerprint))
        {
            return string.Equals(priorFingerprint, validation.IdempotencyFingerprint, StringComparison.Ordinal)
                ? FolderResult.Replayed(command)
                : FolderResult.Rejected(command, FolderResultCode.IdempotencyConflict);
        }

        if (state.IsTaskClosed(command.WorkspaceId, command.TaskId))
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }

        if (state.RepositoryBindingState != FolderRepositoryBindingState.Bound
            || string.IsNullOrWhiteSpace(state.WorkspaceId)
            || !string.Equals(state.WorkspaceId, command.WorkspaceId, StringComparison.Ordinal))
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }

        if (state.WorkspaceLifecycleState is not (FolderWorkspaceLifecycleState.Locked or FolderWorkspaceLifecycleState.Ready))
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }

        if (string.IsNullOrWhiteSpace(state.WorkspaceLockId)
            || string.IsNullOrWhiteSpace(state.WorkspaceLockHolderTaskId)
            || !string.Equals(state.WorkspaceLockId, command.LockId, StringComparison.Ordinal)
            || !string.Equals(state.WorkspaceLockHolderTaskId, command.TaskId, StringComparison.Ordinal))
        {
            return FolderResult.Rejected(command, FolderResultCode.LockNotOwned);
        }

        string expectedProof = FolderCommandValidator.DeriveWorkspaceLockOwnershipProof(
            command.ManagedTenantId,
            command.FolderId,
            command.WorkspaceId,
            command.TaskId,
            command.LockId);
        if (!string.Equals(expectedProof, command.LockOwnershipProof, StringComparison.Ordinal))
        {
            return FolderResult.Rejected(command, FolderResultCode.LockNotOwned);
        }

        if (state.WorkspaceLockExpiresAt is null
            || state.WorkspaceLockAcquiredAt is null
            || state.WorkspaceLockEffectiveAt is null)
        {
            return FolderResult.Rejected(command, FolderResultCode.LockNotOwned);
        }

        if (state.WorkspaceLockExpiresAt.Value <= occurredAt)
        {
            return FolderResult.Rejected(command, FolderResultCode.LockExpired);
        }

        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            FolderWorkspaceLifecycleEvent.WorkspaceLockReleased);
        if (!transition.IsAccepted)
        {
            return FolderResult.Rejected(command, transition.Code);
        }

        WorkspaceLockReleased released = new(
            command.ManagedTenantId,
            command.OrganizationId,
            command.FolderId,
            command.WorkspaceId,
            FolderWorkspaceLifecycleEvent.WorkspaceLockReleased,
            command.LockId,
            state.WorkspaceLockHolderTaskId,
            command.ReleaseReasonCode,
            "active",
            state.WorkspaceLockAcquiredAt.Value,
            state.WorkspaceLockEffectiveAt.Value,
            state.WorkspaceLockExpiresAt.Value,
            command.ActorPrincipalId,
            command.CorrelationId,
            command.TaskId,
            command.IdempotencyKey,
            validation.IdempotencyFingerprint!,
            occurredAt);

        return FolderResult.Accepted(command, [released]);
    }

    public static FolderResult Handle(FolderState state, MutateWorkspaceFile command, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(command);

        FolderCommandValidationResult validation = FolderCommandValidator.Validate(command);
        if (!validation.IsAccepted)
        {
            return FolderResult.Rejected(command, validation.Code);
        }

        if (!state.IsCreated)
        {
            return FolderResult.Rejected(command, FolderResultCode.FolderNotFound);
        }

        if (state.ManagedTenantId != command.ManagedTenantId || state.OrganizationId != command.OrganizationId
            || state.FolderId != command.FolderId)
        {
            return FolderResult.Rejected(command, FolderResultCode.TenantMismatch);
        }

        FolderResultCode activeMutationGuard = FolderActiveMutationGuard.Evaluate(state, FolderActiveMutationCategory.Workspace);
        if (activeMutationGuard != FolderResultCode.Accepted)
        {
            return FolderResult.Rejected(command, activeMutationGuard);
        }

        if (state.IdempotencyFingerprints.TryGetValue(command.IdempotencyKey, out string? priorFingerprint))
        {
            return string.Equals(priorFingerprint, validation.IdempotencyFingerprint, StringComparison.Ordinal)
                ? FolderResult.Replayed(command)
                : FolderResult.Rejected(command, FolderResultCode.IdempotencyConflict);
        }

        if (state.IsTaskClosed(command.WorkspaceId, command.TaskId))
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }

        if (state.RepositoryBindingState != FolderRepositoryBindingState.Bound
            || string.IsNullOrWhiteSpace(state.WorkspaceId)
            || !string.Equals(state.WorkspaceId, command.WorkspaceId, StringComparison.Ordinal))
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }

        if (state.WorkspaceLifecycleState is not (FolderWorkspaceLifecycleState.Locked or FolderWorkspaceLifecycleState.ChangesStaged))
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }

        if (string.IsNullOrWhiteSpace(state.WorkspaceLockId)
            || string.IsNullOrWhiteSpace(state.WorkspaceLockHolderTaskId)
            || !string.Equals(state.WorkspaceLockHolderTaskId, command.TaskId, StringComparison.Ordinal))
        {
            return FolderResult.Rejected(command, FolderResultCode.LockNotOwned);
        }

        if (state.WorkspaceLockExpiresAt is null || state.WorkspaceLockExpiresAt.Value <= occurredAt)
        {
            return FolderResult.Rejected(command, FolderResultCode.LockExpired);
        }

        FolderWorkspaceTransitionResult transition = FolderStateTransitions.Transition(
            state.WorkspaceLifecycleState,
            FolderWorkspaceLifecycleEvent.FileMutated);
        if (!transition.IsAccepted)
        {
            return FolderResult.Rejected(command, transition.Code);
        }

        WorkspacePathPolicyResult pathPolicy = WorkspacePathPolicyValidator.Validate(command.PathMetadata);
        if (!pathPolicy.IsAccepted)
        {
            return FolderResult.Rejected(command, FolderResultCode.PathPolicyDenied);
        }

        WorkspaceFileMutationAccepted accepted = new(
            command.ManagedTenantId,
            command.OrganizationId,
            command.FolderId,
            command.WorkspaceId,
            FolderWorkspaceLifecycleEvent.FileMutated,
            command.OperationId,
            command.FileOperationKind,
            command.TransportOperation,
            pathPolicy.PathPolicyClass!,
            pathPolicy.PathMetadataDigest!,
            command.ContentHashReference,
            command.ByteLength,
            command.MediaType,
            command.TransportEvidenceKind,
            command.ObservedByteLength,
            command.ActorPrincipalId,
            command.CorrelationId,
            command.TaskId,
            command.IdempotencyKey,
            validation.IdempotencyFingerprint!,
            occurredAt)
        {
            OwnerFileId = command.OwnerFileId,
            ProjectFileReferenceId = command.ProjectFileReferenceId,
            MutationTargetDigest = WorkspacePathPolicyValidator.ComputeMutationTargetDigest(command.WorkspaceId, command.PathMetadata),
        };
        try
        {
            _ = FolderFileIdentityState.Apply(state.FileIdentities, accepted);
        }
        catch (InvalidOperationException)
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }


        return FolderResult.Accepted(command, [accepted]);
    }

    public static FolderResult ValidateCommitPreconditions(FolderState state, CommitWorkspace command, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(command);

        FolderCommandValidationResult validation = FolderCommandValidator.Validate(command);
        if (!validation.IsAccepted)
        {
            return FolderResult.Rejected(command, validation.Code);
        }

        if (!state.IsCreated)
        {
            return FolderResult.Rejected(command, FolderResultCode.FolderNotFound);
        }

        FolderResultCode activeMutationGuard = FolderActiveMutationGuard.Evaluate(state, FolderActiveMutationCategory.Workspace);
        if (activeMutationGuard != FolderResultCode.Accepted)
        {
            return FolderResult.Rejected(command, activeMutationGuard);
        }

        if (state.IdempotencyFingerprints.TryGetValue(command.IdempotencyKey, out string? priorFingerprint))
        {
            return string.Equals(priorFingerprint, validation.IdempotencyFingerprint, StringComparison.Ordinal)
                ? FolderResult.Replayed(command)
                : FolderResult.Rejected(command, FolderResultCode.IdempotencyConflict);
        }

        if (state.IsTaskClosed(command.WorkspaceId, command.TaskId))
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }

        if (state.RepositoryBindingState != FolderRepositoryBindingState.Bound
            || string.IsNullOrWhiteSpace(state.WorkspaceId)
            || !string.Equals(state.WorkspaceId, command.WorkspaceId, StringComparison.Ordinal)
            || state.WorkspaceLifecycleState != FolderWorkspaceLifecycleState.ChangesStaged)
        {
            return FolderResult.Rejected(command, FolderResultCode.StateTransitionInvalid);
        }

        if (string.IsNullOrWhiteSpace(state.WorkspaceLockId)
            || string.IsNullOrWhiteSpace(state.WorkspaceLockHolderTaskId)
            || !string.Equals(state.WorkspaceLockHolderTaskId, command.TaskId, StringComparison.Ordinal))
        {
            return FolderResult.Rejected(command, FolderResultCode.LockNotOwned);
        }

        if (state.WorkspaceLockExpiresAt is null || state.WorkspaceLockExpiresAt.Value <= occurredAt)
        {
            return FolderResult.Rejected(command, FolderResultCode.LockExpired);
        }

        return FolderResult.Accepted(command, []);
    }

    public static FolderResult Handle(
        FolderState state,
        CommitWorkspace command,
        WorkspaceCommitExecutionResult execution,
        DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(execution);

        FolderResult preconditions = ValidateCommitPreconditions(state, command, occurredAt);
        if (preconditions.Code != FolderResultCode.Accepted)
        {
            return preconditions;
        }

        FolderCommandValidationResult validation = FolderCommandValidator.Validate(command);
        if (!IsValidCommitExecution(execution))
        {
            return FolderResult.Rejected(command, FolderResultCode.MalformedEvidence);
        }

        IReadOnlyList<string>? canonicalAuditMetadataKeys = command.AuditMetadataKeys is { Count: > 0 }
            ? command.AuditMetadataKeys.Order(StringComparer.Ordinal).ToArray()
            : null;

        IFolderEvent folderEvent = execution.Status switch
        {
            WorkspaceCommitExecutionStatus.Succeeded => new WorkspaceCommitSucceeded(
                command.ManagedTenantId,
                command.OrganizationId,
                command.FolderId,
                command.WorkspaceId,
                FolderWorkspaceLifecycleEvent.CommitSucceeded,
                command.OperationId,
                execution.CommitReference!,
                execution.ProviderOutcomeCategory,
                command.AuthorMetadataReference,
                command.BranchRefTarget,
                command.CommitMessageClassification,
                command.ChangedPathMetadataDigest,
                command.ActorPrincipalId,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey,
                validation.IdempotencyFingerprint!,
                occurredAt)
            {
                AuditMetadataKeys = canonicalAuditMetadataKeys,
            },
            WorkspaceCommitExecutionStatus.KnownFailure => new WorkspaceCommitFailed(
                command.ManagedTenantId,
                command.OrganizationId,
                command.FolderId,
                command.WorkspaceId,
                FolderWorkspaceLifecycleEvent.CommitFailed,
                command.OperationId,
                execution.FailureCategory!,
                execution.ProviderOutcomeCategory,
                command.AuthorMetadataReference,
                command.BranchRefTarget,
                command.CommitMessageClassification,
                command.ChangedPathMetadataDigest,
                command.ActorPrincipalId,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey,
                validation.IdempotencyFingerprint!,
                occurredAt)
            {
                AuditMetadataKeys = canonicalAuditMetadataKeys,
            },
            WorkspaceCommitExecutionStatus.UnknownOutcome or WorkspaceCommitExecutionStatus.ReconciliationRequired => new WorkspaceCommitOutcomeUnknown(
                command.ManagedTenantId,
                command.OrganizationId,
                command.FolderId,
                command.WorkspaceId,
                FolderWorkspaceLifecycleEvent.ProviderOutcomeUnknown,
                command.OperationId,
                execution.ProviderOutcomeCategory,
                FolderCommandValidator.DeriveCommitReconciliationReference(command),
                execution.Status == WorkspaceCommitExecutionStatus.ReconciliationRequired,
                command.AuthorMetadataReference,
                command.BranchRefTarget,
                command.CommitMessageClassification,
                command.ChangedPathMetadataDigest,
                command.ActorPrincipalId,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey,
                validation.IdempotencyFingerprint!,
                occurredAt)
            {
                AuditMetadataKeys = canonicalAuditMetadataKeys,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(execution), execution.Status, "Unknown commit execution status."),
        };

        return FolderResult.Accepted(command, [folderEvent]);
    }

    // Convenience overloads for tests that do not care about deterministic timestamps.
    // Production callers must always supply OccurredAt from the gate's TimeProvider so
    // events carry real wall-clock evidence rather than DateTimeOffset.MinValue.
    public static FolderResult Handle(FolderState state, CreateFolder command)
        => Handle(state, command, DateTimeOffset.MinValue);

    public static FolderResult Handle(FolderState state, IFolderAccessCommand command)
        => Handle(state, command, DateTimeOffset.MinValue);

    public static FolderResult Handle(FolderState state, ArchiveFolder command)
        => Handle(state, command, DateTimeOffset.MinValue);

    public static FolderResult Handle(FolderState state, CreateRepositoryBackedFolder command)
        => Handle(state, command, DateTimeOffset.MinValue);

    public static FolderResult Handle(FolderState state, BindRepository command)
        => Handle(state, command, DateTimeOffset.MinValue);

    public static FolderResult Handle(FolderState state, ConfigureBranchRefPolicy command)
        => Handle(state, command, DateTimeOffset.MinValue);

    public static FolderResult Handle(FolderState state, PrepareWorkspace command)
        => Handle(state, command, DateTimeOffset.MinValue);

    public static FolderResult Handle(FolderState state, LockWorkspace command)
        => Handle(state, command, DateTimeOffset.MinValue);

    public static FolderResult Handle(FolderState state, ReleaseWorkspaceLock command)
        => Handle(state, command, DateTimeOffset.MinValue);

    public static FolderResult Handle(FolderState state, MutateWorkspaceFile command)
        => Handle(state, command, DateTimeOffset.MinValue);

    public static FolderResult Handle(
        FolderState state,
        CommitWorkspace command,
        WorkspaceCommitExecutionResult execution)
        => Handle(state, command, execution, DateTimeOffset.MinValue);

    private static bool IsValidCommitExecution(WorkspaceCommitExecutionResult execution)
        => execution.Status switch
        {
            WorkspaceCommitExecutionStatus.Succeeded =>
                FolderCommandValidator.IsValidCommitReference(execution.CommitReference)
                && FolderCommandValidator.IsValidCommitOutcomeCategory(execution.ProviderOutcomeCategory),
            WorkspaceCommitExecutionStatus.KnownFailure =>
                FolderCommandValidator.IsValidCommitOutcomeCategory(execution.FailureCategory)
                && string.Equals(execution.FailureCategory, execution.ProviderOutcomeCategory, StringComparison.Ordinal),
            WorkspaceCommitExecutionStatus.UnknownOutcome =>
                string.Equals(execution.ProviderOutcomeCategory, "unknown_provider_outcome", StringComparison.Ordinal)
                && FolderCommandValidator.IsValidCommitReconciliationReference(execution.ReconciliationReference),
            WorkspaceCommitExecutionStatus.ReconciliationRequired =>
                string.Equals(execution.ProviderOutcomeCategory, "reconciliation_required", StringComparison.Ordinal)
                && FolderCommandValidator.IsValidCommitReconciliationReference(execution.ReconciliationReference),
            _ => false,
        };

    // Grant emits events per operation, skipping tuples that are already granted. Revoke
    // mirrors this per-op semantics: it emits revoke events for present tuples, skips
    // already-absent tuples, and only signals `MissingEntry` when every requested tuple
    // was already absent. Callers can therefore submit batch grants and batch revokes
    // against partially-stale state and observe the actual delta via the emitted events.
    private static FolderResult Grant(
        FolderState state,
        IFolderAccessCommand command,
        FolderCommandValidationResult validation,
        DateTimeOffset occurredAt)
    {
        List<IFolderEvent> events = [];
        long nextSequence = state.AccessSequence;
        foreach (FolderAccessOperation operation in validation.AccessOperations)
        {
            FolderAccessEntryKey key = KeyFor(command, operation);
            if (state.HasFolderAccess(key))
            {
                continue;
            }

            nextSequence++;
            events.Add(new FolderAccessGranted(
                command.ManagedTenantId,
                command.OrganizationId,
                command.FolderId,
                operation.PrincipalKind,
                operation.PrincipalId,
                operation.Action,
                command.ActorPrincipalId,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey,
                validation.IdempotencyFingerprint!,
                nextSequence,
                occurredAt));
        }

        return events.Count == 0
            ? FolderResult.Rejected(command, FolderResultCode.AlreadyApplied)
            : FolderResult.Accepted(command, events, DisplayOperation(validation));
    }

    private static FolderResult Revoke(
        FolderState state,
        IFolderAccessCommand command,
        FolderCommandValidationResult validation,
        DateTimeOffset occurredAt)
    {
        List<IFolderEvent> events = [];
        long nextSequence = state.AccessSequence;
        foreach (FolderAccessOperation operation in validation.AccessOperations)
        {
            FolderAccessEntryKey key = KeyFor(command, operation);
            if (!state.HasFolderAccess(key))
            {
                continue;
            }

            nextSequence++;
            events.Add(new FolderAccessRevoked(
                command.ManagedTenantId,
                command.OrganizationId,
                command.FolderId,
                operation.PrincipalKind,
                operation.PrincipalId,
                operation.Action,
                command.ActorPrincipalId,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey,
                validation.IdempotencyFingerprint!,
                nextSequence,
                occurredAt));
        }

        return events.Count == 0
            ? FolderResult.Rejected(command, FolderResultCode.MissingEntry)
            : FolderResult.Accepted(command, events, DisplayOperation(validation));
    }

    private static FolderAccessOperation? DisplayOperation(FolderCommandValidationResult validation)
        => validation.AccessOperations.Count == 1 ? validation.AccessOperations[0] : null;

    private static FolderAccessEntryKey KeyFor(IFolderAccessCommand command, FolderAccessOperation operation)
        => new(
            command.ManagedTenantId,
            command.FolderId,
            operation.PrincipalKind,
            operation.PrincipalId,
            operation.Action);
}
