using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.OperationalStatus;
using Hexalith.Folders.Projections.TenantAccess;

namespace Hexalith.Folders.Queries.Folders;

/// <summary>Reads committed operational metadata after the query layer has authorized the caller.</summary>
public sealed class EventStoreOperationalStatusReadModel(SharedProjectionEpochCoordinator coordinator, IUtcClock clock,
    IOrganizationStreamSequenceReader sequenceReader, INativeSourceScanner? scanner) : IFolderLifecycleStatusReadModel, IWorkspaceLockStatusReadModel,
    IWorkspaceStatusReadModel, IWorkspaceCleanupStatusReadModel, ITaskStatusReadModel, IBranchRefPolicyReadModel
{
    /// <summary>Preserves the original constructor; historical reads without independent scan authority refuse safely.</summary>
    public EventStoreOperationalStatusReadModel(SharedProjectionEpochCoordinator coordinator, IUtcClock clock,
        IOrganizationStreamSequenceReader sequenceReader) : this(coordinator, clock, sequenceReader, null) { }

    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    /// <summary>The maximum future clock skew accepted for operational projection observations.</summary>
    internal static readonly TimeSpan ClockSkewTolerance = TimeSpan.FromMinutes(5);

    /// <inheritdoc/>
    public async Task<BranchRefPolicyReadModelResult> GetAsync(BranchRefPolicyReadModelRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            (OperationalStatusCheckpoint? checkpoint, bool stale) = await ReadCurrentCheckpointAsync(
                request.ManagedTenantId, request.FolderId, cancellationToken).ConfigureAwait(false);
            FolderLifecycleFreshness freshness = new(request.ReadConsistency, checkpoint?.ObservedAt ?? clock.UtcNow,
                stale ? null : checkpoint?.Sequence.ToString(CultureInfo.InvariantCulture),
                Stale: stale, ReasonCode: stale ? "projection_stale" : null);
            if (stale)
            {
                return new(BranchRefPolicyReadModelStatus.Stale, null, freshness);
            }

            if (checkpoint?.State is not { IsCreated: true, BranchRefPolicy: { } policy })
            {
                return BranchRefPolicyReadModelResult.NotFound(freshness);
            }

            return BranchRefPolicyReadModelResult.Available(new BranchRefPolicyReadModelSnapshot(
                request.ManagedTenantId, request.FolderId, policy.RepositoryBindingId, policy.PolicyRef,
                policy.DefaultRef, policy.AllowedRefPatterns, policy.ProtectedRefPatterns, freshness,
                new(request.ManagedTenantId, request.PrincipalId, request.ActionToken, request.TaskId,
                    request.CorrelationId, request.AuthorizationWatermark)));
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return BranchRefPolicyReadModelResult.Unavailable("read_model_unavailable", clock.UtcNow);
        }
    }

    /// <summary>Checks the current workspace and, when supplied, the task and its owning principal.</summary>
    internal async Task<bool> MatchesCurrentScopeAsync(string tenantId, string folderId, string principalId,
        string? taskId, string? workspaceId, CancellationToken cancellationToken)
    {
        (OperationalStatusCheckpoint? checkpoint, bool stale) = await ReadCurrentCheckpointAsync(
            tenantId, folderId, cancellationToken).ConfigureAwait(false);
        if (stale)
        {
            throw new OperationalStatusUnavailableException();
        }

        return checkpoint?.State is { IsCreated: true, WorkspaceId: not null } state
            && (taskId is null || state.WorkspaceTaskId == taskId && state.WorkspaceActorPrincipalId == principalId)
            && (workspaceId is null || state.WorkspaceId == workspaceId);
    }

    private async Task<(OperationalStatusCheckpoint? Checkpoint, bool Stale)> ReadCurrentCheckpointAsync(string tenantId, string folderId,
        CancellationToken cancellationToken)
    {
        SharedProjectionScope scope = OperationalStatusGeneration.Scope(tenantId);
        string key = OperationalStatusKeys.Checkpoint(tenantId, folderId);
        SharedProjectionReadResult<IReadOnlyDictionary<string, JsonNode?>>? selected;
        try
        {
            selected = await ReadSelectedAsync(scope, [key], key, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException exception) when (exception.Message == "The shared projection has no epoch state.")
        {
            selected = null;
        }

        if (selected is not null && (!selected.IsAvailable || selected.IsStale || selected.IsDegraded || selected.Value is null))
        {
            throw new OperationalStatusUnavailableException();
        }

        OperationalStatusCheckpoint? checkpoint = selected?.Value?[key]?.Deserialize<OperationalStatusCheckpoint>(WireJson);
        long head = await sequenceReader.GetCurrentSequenceAsync(tenantId, folderId, cancellationToken).ConfigureAwait(false);
        if (head < 0 || (checkpoint is not null && (!OperationalStatusFold.Valid(checkpoint, tenantId, folderId)
            || head < checkpoint.Sequence || checkpoint.ObservedAt - clock.UtcNow > ClockSkewTolerance)))
        {
            throw new OperationalStatusUnavailableException();
        }

        return (checkpoint, head > (checkpoint?.Sequence ?? 0));
    }

    /// <inheritdoc/>
    public async Task<FolderLifecycleStatusReadModelResult> GetAsync(FolderLifecycleStatusReadModelRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            (var value, var freshness, string status) = await ReadAsync<FolderLifecycleStatusReadModelSnapshot>(
                OperationalStatusKeys.Lifecycle(request.ManagedTenantId, request.FolderId), request.ManagedTenantId, request.FolderId,
                value => value.ManagedTenantId == request.ManagedTenantId && value.FolderId == request.FolderId,
                value => value.FolderId!, value => value.Freshness, cancellationToken, requireView: true, requireCurrentSequence: true,
                sourceEvidence: static (value, checkpoint) => OperationalStatusFold.MatchesLifecycle(checkpoint, value)).ConfigureAwait(false);
            if (status == "missing") return FolderLifecycleStatusReadModelResult.NotFound(freshness);
            if (status == "stale") return new(FolderLifecycleStatusReadModelStatus.Stale, null, freshness);
            if (value is null) return FolderLifecycleStatusReadModelResult.Unavailable("read_model_unavailable", clock.UtcNow);
            var snapshot = value with
            {
                Freshness = freshness with { ReadConsistency = request.ReadConsistency },
                EvidenceScope = new(request.ManagedTenantId, request.PrincipalId, request.ActionToken,
                    request.TaskId, request.CorrelationId, request.AuthorizationWatermark),
            };

            if (snapshot.Freshness.Stale)
            {
                return new(FolderLifecycleStatusReadModelStatus.Stale, null, snapshot.Freshness);
            }
            return FolderLifecycleStatusReadModelResult.Available(snapshot);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return FolderLifecycleStatusReadModelResult.Unavailable("read_model_unavailable", clock.UtcNow);
        }
    }
    /// <inheritdoc/>
    public async Task<WorkspaceLockStatusReadModelResult> GetAsync(WorkspaceLockStatusReadModelRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            (var value, var freshness, string status) = await ReadAsync<OperationalWorkspaceStatus>(
                OperationalStatusKeys.Workspace(request.ManagedTenantId, request.FolderId, request.WorkspaceId), request.ManagedTenantId, request.FolderId,
                value => value.SchemaVersion == 1 && value.Workspace.ManagedTenantId == request.ManagedTenantId && value.Workspace.FolderId == request.FolderId && value.Workspace.WorkspaceId == request.WorkspaceId && value.Lock.ManagedTenantId == request.ManagedTenantId && value.Lock.FolderId == request.FolderId && value.Lock.WorkspaceId == request.WorkspaceId && value.Cleanup.ManagedTenantId == request.ManagedTenantId && value.Cleanup.FolderId == request.FolderId && value.Cleanup.WorkspaceId == request.WorkspaceId,
                value => value.Lock.FolderId!, value => value.Lock.Freshness, cancellationToken,
                requireKnownView: checkpoint => KnownWorkspace(checkpoint, request.WorkspaceId),
                sourceEvidence: WorkspaceEvidence, completionTask: value => value.Workspace.AcceptedCommandState?.TaskId).ConfigureAwait(false);
            if (status == "missing") return WorkspaceLockStatusReadModelResult.NotFound(freshness);
            if (status == "stale") return new(WorkspaceLockStatusReadModelStatus.Stale, null, freshness);
            if (value is null) return WorkspaceLockStatusReadModelResult.Unavailable("read_model_unavailable", clock.UtcNow);
            var snapshot = value.Lock with
            {
                Freshness = freshness with { ReadConsistency = request.ReadConsistency },
                EvidenceScope = new(request.ManagedTenantId, request.PrincipalId, request.ActionToken,
                    request.TaskId, request.CorrelationId, request.AuthorizationWatermark),
            };

            if (snapshot.Freshness.Stale)
            {
                return new(WorkspaceLockStatusReadModelStatus.Stale, null, snapshot.Freshness);
            }
            return WorkspaceLockStatusReadModelResult.Available(snapshot);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return WorkspaceLockStatusReadModelResult.Unavailable("read_model_unavailable", clock.UtcNow);
        }
    }
    /// <inheritdoc/>
    public async Task<WorkspaceStatusReadModelResult> GetAsync(WorkspaceStatusReadModelRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            (var value, var freshness, string status) = await ReadAsync<OperationalWorkspaceStatus>(
                OperationalStatusKeys.Workspace(request.ManagedTenantId, request.FolderId, request.WorkspaceId), request.ManagedTenantId, request.FolderId,
                value => value.SchemaVersion == 1 && value.Workspace.ManagedTenantId == request.ManagedTenantId && value.Workspace.FolderId == request.FolderId && value.Workspace.WorkspaceId == request.WorkspaceId && value.Lock.ManagedTenantId == request.ManagedTenantId && value.Lock.FolderId == request.FolderId && value.Lock.WorkspaceId == request.WorkspaceId && value.Cleanup.ManagedTenantId == request.ManagedTenantId && value.Cleanup.FolderId == request.FolderId && value.Cleanup.WorkspaceId == request.WorkspaceId,
                value => value.Workspace.FolderId!, value => value.Workspace.Freshness, cancellationToken,
                requireKnownView: checkpoint => KnownWorkspace(checkpoint, request.WorkspaceId),
                sourceEvidence: WorkspaceEvidence, completionTask: value => value.Workspace.AcceptedCommandState?.TaskId).ConfigureAwait(false);
            if (status == "missing") return WorkspaceStatusReadModelResult.NotFound(freshness);
            if (status == "stale") return new(WorkspaceStatusReadModelStatus.Stale, null, freshness);
            if (value is null) return WorkspaceStatusReadModelResult.Unavailable("read_model_unavailable", clock.UtcNow);
            var snapshot = value.Workspace with
            {
                Freshness = freshness with { ReadConsistency = request.ReadConsistency },
                EvidenceScope = new(request.ManagedTenantId, request.PrincipalId, request.ActionToken,
                    request.TaskId, request.CorrelationId, request.AuthorizationWatermark),
            };

            if (snapshot.Freshness.Stale)
            {
                return new(WorkspaceStatusReadModelStatus.Stale, null, snapshot.Freshness);
            }
            snapshot = snapshot with
            {
                ProviderOutcome = snapshot.ProviderOutcome with { Freshness = snapshot.Freshness },
                ProjectionLag = new((long)Math.Max(0, (clock.UtcNow - snapshot.Freshness.ObservedAt).TotalMilliseconds), "projection"),
            };
            return WorkspaceStatusReadModelResult.Available(snapshot);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return WorkspaceStatusReadModelResult.Unavailable("read_model_unavailable", clock.UtcNow);
        }
    }
    /// <inheritdoc/>
    public async Task<WorkspaceCleanupStatusReadModelResult> GetAsync(WorkspaceCleanupStatusReadModelRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            (var value, var freshness, string status) = await ReadAsync<OperationalWorkspaceStatus>(
                OperationalStatusKeys.Workspace(request.ManagedTenantId, request.FolderId, request.WorkspaceId), request.ManagedTenantId, request.FolderId,
                value => value.SchemaVersion == 1 && value.Workspace.ManagedTenantId == request.ManagedTenantId && value.Workspace.FolderId == request.FolderId && value.Workspace.WorkspaceId == request.WorkspaceId && value.Lock.ManagedTenantId == request.ManagedTenantId && value.Lock.FolderId == request.FolderId && value.Lock.WorkspaceId == request.WorkspaceId && value.Cleanup.ManagedTenantId == request.ManagedTenantId && value.Cleanup.FolderId == request.FolderId && value.Cleanup.WorkspaceId == request.WorkspaceId,
                value => value.Cleanup.FolderId!, value => value.Cleanup.Freshness, cancellationToken,
                requireKnownView: checkpoint => KnownWorkspace(checkpoint, request.WorkspaceId),
                sourceEvidence: WorkspaceEvidence, completionTask: value => value.Workspace.AcceptedCommandState?.TaskId).ConfigureAwait(false);
            if (status == "missing") return WorkspaceCleanupStatusReadModelResult.NotFound(freshness);
            if (status == "stale") return new(WorkspaceCleanupStatusReadModelStatus.Stale, null, freshness);
            if (value is null) return WorkspaceCleanupStatusReadModelResult.Unavailable("read_model_unavailable", clock.UtcNow);
            if (request.TaskId is not null && value.Cleanup.TaskId != request.TaskId)
                return WorkspaceCleanupStatusReadModelResult.Unavailable("task_scope_mismatch", clock.UtcNow);
            var snapshot = value.Cleanup with
            {
                TaskId = request.TaskId,
                CorrelationId = request.CorrelationId,
                Freshness = freshness with { ReadConsistency = request.ReadConsistency },
                EvidenceScope = new(request.ManagedTenantId, request.PrincipalId, request.ActionToken,
                    request.TaskId, request.CorrelationId, request.AuthorizationWatermark),
            };

            if (snapshot.Freshness.Stale)
            {
                return new(WorkspaceCleanupStatusReadModelStatus.Stale, null, snapshot.Freshness);
            }
            return WorkspaceCleanupStatusReadModelResult.Available(snapshot);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return WorkspaceCleanupStatusReadModelResult.Unavailable("read_model_unavailable", clock.UtcNow);
        }
    }
    /// <inheritdoc/>
    public async Task<TaskStatusReadModelResult> GetAsync(TaskStatusReadModelRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(request.AuthorizedFolderId) || string.IsNullOrWhiteSpace(request.AuthorizationWatermark))
        {
            return TaskStatusReadModelResult.Unavailable("task_folder_authority_unavailable", clock.UtcNow);
        }
        try
        {
            (var value, var freshness, string status) = await ReadAsync<TaskStatusReadModelSnapshot>(
                OperationalStatusKeys.Task(request.ManagedTenantId, request.AuthorizedFolderId, request.TaskId), request.ManagedTenantId, request.AuthorizedFolderId,
                value => value.ManagedTenantId == request.ManagedTenantId && value.TaskId == request.TaskId && value.FolderId == request.AuthorizedFolderId,
                value => value.FolderId!, value => value.Freshness, cancellationToken,
                requireKnownView: checkpoint => checkpoint.TaskEvidence.ContainsKey(request.TaskId),
                sourceEvidence: TaskEvidence, completionTask: value => value.TaskId).ConfigureAwait(false);
            if (status == "missing") return TaskStatusReadModelResult.NotFound(freshness);
            if (status == "stale") return new(TaskStatusReadModelStatus.Stale, null, freshness);
            if (value is null) return TaskStatusReadModelResult.Unavailable("read_model_unavailable", clock.UtcNow);
            var snapshot = value with
            {
                Freshness = freshness with { ReadConsistency = request.ReadConsistency },
                EvidenceScope = new(request.ManagedTenantId, request.PrincipalId, request.ActionToken,
                    request.TaskId, request.CorrelationId, request.AuthorizationWatermark),
            };

            if (snapshot.Freshness.Stale)
            {
                return new(TaskStatusReadModelStatus.Stale, null, snapshot.Freshness);
            }
            return TaskStatusReadModelResult.Available(snapshot);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return TaskStatusReadModelResult.Unavailable("read_model_unavailable", clock.UtcNow);
        }
    }

    private static bool KnownWorkspace(OperationalStatusCheckpoint checkpoint, string workspaceId)
        => checkpoint.WorkspaceEvidence.ContainsKey(workspaceId);

    private static bool WorkspaceEvidence(OperationalWorkspaceStatus value, OperationalStatusCheckpoint checkpoint)
    {
        if (checkpoint.SchemaVersion >= 4) return OperationalStatusFold.MatchesCurrentWorkspace(checkpoint, value);
        if (value.Sequence < 1 || value.Sequence > checkpoint.Sequence) return false;
        string watermark = value.Sequence.ToString(CultureInfo.InvariantCulture);
        if (value.Lock.Freshness.ProjectionWatermark != watermark
            || value.Workspace.Freshness.ProjectionWatermark != watermark
            || value.Cleanup.Freshness.ProjectionWatermark != watermark) return false;
        // Rejections advance the checkpoint without changing a workspace. Its original
        // materialized source prefix must still match the validated retained receipts.
        string digest = OperationalStatusKeys.Digest(checkpoint.ManagedTenantId, checkpoint.FolderId);
        for (long sequence = 1; sequence <= value.Sequence; sequence++)
            digest = OperationalStatusKeys.Digest(digest, checkpoint.EventDigests[sequence]);
        return value.SourceDigest == digest && OperationalStatusFold.MatchesCurrentWorkspace(checkpoint, value);
    }

    private static bool TaskEvidence(TaskStatusReadModelSnapshot value, OperationalStatusCheckpoint checkpoint)
        => OperationalStatusFold.MatchesTask(checkpoint, value);

    private async Task<(T? Value, FolderLifecycleFreshness Freshness, string Status)> ReadAsync<T>(string key,
        string tenantId, string? folderId, Func<T, bool> identity, Func<T, string> folder,
        Func<T, FolderLifecycleFreshness> sourceFreshness, CancellationToken cancellationToken, bool requireView = false,
        Func<OperationalStatusCheckpoint, bool>? requireKnownView = null, bool requireCurrentSequence = false,
        Func<T, OperationalStatusCheckpoint, bool>? sourceEvidence = null, Func<T, string?>? completionTask = null) where T : class
    {
        FolderLifecycleFreshness absent = new("eventually_consistent", clock.UtcNow, null, false, null);
        if (folderId is null) return (null, absent, "missing");
        SharedProjectionScope scope = OperationalStatusGeneration.Scope(tenantId);
        string checkpointKey = OperationalStatusKeys.Checkpoint(tenantId, folderId);
        string evidenceKey = OperationalStatusKeys.Evidence(key);
        string applicabilityKey = OperationalStatusKeys.Applicability(key);
        string[] keys = [key, checkpointKey, evidenceKey];
        SharedProjectionReadResult<IReadOnlyDictionary<string, JsonNode?>> first;
        try { first = await ReadSelectedAsync(scope, keys, checkpointKey, cancellationToken).ConfigureAwait(false); }
        catch (InvalidOperationException exception) when (exception.Message == "The shared projection has no epoch state.")
        {
            long emptyHead = await sequenceReader.GetCurrentSequenceAsync(tenantId, folderId, cancellationToken).ConfigureAwait(false);
            return (null, absent with { Stale = emptyHead > 0, ReasonCode = emptyHead > 0 ? "projection_stale" : null }, emptyHead > 0 ? "stale" : "missing");
        }
        if (!first.IsAvailable || first.IsStale || first.IsDegraded || first.Value is null)
            throw new OperationalStatusUnavailableException();
        OperationalStatusViewEvidence? evidence = first.Value[evidenceKey]?.Deserialize<OperationalStatusViewEvidence>(WireJson);
        // Lifecycle is verified against the checkpoint from the same SDK selection.
        string? receiptKey = requireCurrentSequence || evidence is null
            ? null : OperationalStatusKeys.Receipt(tenantId, folderId, evidence.Sequence);
        T? firstRow = first.Value[key]?.Deserialize<T>(WireJson);
        if (firstRow is not null && !identity(firstRow)) throw new InvalidOperationException("Foreign operational view.");
        bool requireApplicability = !requireCurrentSequence && firstRow is not null
            && clock.UtcNow - sourceFreshness(firstRow).ObservedAt < OperationalStatusKeys.Retention;
        string? completionTaskId = requireApplicability ? completionTask?.Invoke(firstRow!) : null;
        string? completionKey = completionTaskId is null ? null : OperationalStatusKeys.TaskCompletion(tenantId, folderId, completionTaskId);
        List<string> selectedKeys = [.. keys];
        if (receiptKey is not null)
        {
            selectedKeys.Add(receiptKey);
            if (requireApplicability) selectedKeys.Add(applicabilityKey);
            if (completionKey is not null) selectedKeys.Add(completionKey);
        }
        var selected = receiptKey is null ? first : await ReadSelectedAsync(
            scope, selectedKeys.ToArray(), checkpointKey, cancellationToken).ConfigureAwait(false);
        if (!selected.IsAvailable || selected.IsStale || selected.IsDegraded || selected.Value is null
            || selected.Generation != first.Generation
            || first.Value[checkpointKey]?.ToJsonString() != selected.Value[checkpointKey]?.ToJsonString())
            throw new OperationalStatusUnavailableException();
        T? row = selected.Value[key]?.Deserialize<T>(WireJson);
        OperationalStatusCheckpoint? anchor = selected.Value[checkpointKey]?.Deserialize<OperationalStatusCheckpoint>(WireJson);
        evidence = selected.Value[evidenceKey]?.Deserialize<OperationalStatusViewEvidence>(WireJson);
        OperationalStatusReceipt? receipt = receiptKey is null ? null : selected.Value[receiptKey]?.Deserialize<OperationalStatusReceipt>(WireJson);
        if (row is not null && !identity(row)) throw new InvalidOperationException("Foreign operational view.");
        long head = await sequenceReader.GetCurrentSequenceAsync(tenantId, folderId, cancellationToken).ConfigureAwait(false);
        if (anchor is not { } checkpoint)
        {
            if (row is not null) throw new InvalidOperationException("Operational checkpoint is missing.");
            return (null, absent with { Stale = head > 0, ReasonCode = head > 0 ? "projection_stale" : null }, head > 0 ? "stale" : "missing");
        }
        if (!OperationalStatusFold.Valid(checkpoint, tenantId, folderId)
            || head < checkpoint.Sequence || checkpoint.ObservedAt - clock.UtcNow > ClockSkewTolerance)
            throw new InvalidOperationException("Operational checkpoint is invalid.");
        if (row is null)
        {
            if (evidence is not null || requireView && checkpoint.State.IsCreated
                && clock.UtcNow - checkpoint.ObservedAt < OperationalStatusKeys.Retention)
                throw new InvalidOperationException("Known operational view is missing.");
            if (head > checkpoint.Sequence)
            {
                return (null, absent with { Stale = true, ReasonCode = "projection_stale" }, "stale");
            }
            return (null, absent, "missing");
        }
        FolderLifecycleFreshness freshness = sourceFreshness(row);
        if (freshness is null || !long.TryParse(freshness.ProjectionWatermark, NumberStyles.None, CultureInfo.InvariantCulture, out long sequence)
            || sequence < 1 || sequence > checkpoint.Sequence
            || requireCurrentSequence && sequence != checkpoint.Sequence
            || (requireCurrentSequence
                ? !OperationalStatusFold.MatchesLifecycle(checkpoint, (FolderLifecycleStatusReadModelSnapshot)(object)row)
                : evidence is null || receipt is null || !receipt.Valid() || evidence.Sequence != sequence || receipt.Sequence != sequence
                    || evidence.SourceDigest != receipt.SourceDigest || evidence.ValueDigest != OperationalStatusIntegrity.Digest(row)
                    || checkpoint.SchemaVersion == 1 && sourceEvidence is not null && !sourceEvidence(row, checkpoint))
            || freshness.ObservedAt - clock.UtcNow > ClockSkewTolerance)
            throw new InvalidOperationException("Operational view is invalid.");
        if (clock.UtcNow - freshness.ObservedAt >= OperationalStatusKeys.Retention)
            return head > checkpoint.Sequence
                ? (null, absent with { Stale = true, ReasonCode = "projection_stale" }, "stale")
                : (null, freshness, "missing");
        if (!requireCurrentSequence)
        {
            var applicability = selected.Value[applicabilityKey]?.Deserialize<OperationalStatusViewApplicability>(WireJson);
            if (evidence is null || applicability is null || !applicability.Matches(key, checkpoint.Sequence, evidence))
                throw new InvalidOperationException("Operational view applicability is unavailable.");
            bool currentView = row is OperationalWorkspaceStatus workspace && workspace.Workspace.WorkspaceId == checkpoint.State.WorkspaceId
                || row is TaskStatusReadModelSnapshot task && task.TaskId == checkpoint.State.WorkspaceTaskId;
            if (currentView && checkpoint.SchemaVersion >= 4
                && (sourceEvidence is null || !sourceEvidence(row, checkpoint)))
                throw new InvalidOperationException("Operational view contradicts the current source fold.");
            var completion = completionKey is null || !selected.Value.TryGetValue(completionKey, out JsonNode? completionNode)
                ? null : completionNode?.Deserialize<OperationalStatusTaskCompletion>(WireJson);
            if (completion is not null && (completionTask?.Invoke(row) is not { } taskId
                || !completion.Valid(tenantId, folderId, taskId, checkpoint.Sequence)))
                throw new InvalidOperationException("Operational completion authority is invalid.");
            if (row is TaskStatusReadModelSnapshot taskValue)
            {
                if (completion is not null
                    ? !completion.Valid(tenantId, folderId, taskValue.TaskId, checkpoint.Sequence)
                        || OperationalStatusIntegrity.Digest(completion.Restore(taskValue)) != OperationalStatusIntegrity.Digest(taskValue)
                    : taskValue.TerminalState is "ready" or "committed" || currentView && checkpoint.SchemaVersion is 2 or 3)
                    throw new InvalidOperationException("Operational task contradicts its source completion authority.");
            }
            else if (row is OperationalWorkspaceStatus workspaceValue)
            {
                if (currentView && checkpoint.SchemaVersion is 2 or 3
                    || completion is not null && completion.Closure.WorkspaceId == workspaceValue.Workspace.WorkspaceId
                        && workspaceValue.Sequence < completion.Sequence)
                    throw new InvalidOperationException("Operational workspace contradicts its source authority.");
            }
        }
        if (head > checkpoint.Sequence)
            return (null, absent with { Stale = true, ReasonCode = "projection_stale" }, "stale");
        bool historical = !requireCurrentSequence && (row is TaskStatusReadModelSnapshot selectedTask
            ? selectedTask.TaskId != checkpoint.State.WorkspaceTaskId
            : row is OperationalWorkspaceStatus selectedWorkspace && selectedWorkspace.Workspace.WorkspaceId != checkpoint.State.WorkspaceId);
        if (historical)
        {
            if (scanner is null || evidence is null) throw new OperationalStatusUnavailableException();
            var native = await scanner.ScanAsync(new AggregateIdentity(tenantId, "folders", folderId),
                () => new OperationalStatusNativeSourceFold(tenantId, folderId, key), cancellationToken).ConfigureAwait(false);
            if (native.Observation?.Proof.HeadSequence != checkpoint.Sequence || native.Value is not { } facts
                || facts.Sequence != checkpoint.Sequence || facts.SourceDigest != checkpoint.SourceDigest
                || facts.ValueDigest != OperationalStatusIntegrity.Digest(row)
                || facts.ViewSequence != evidence.Sequence || facts.ViewSourceDigest != evidence.SourceDigest)
                throw new OperationalStatusUnavailableException();
            if (clock.UtcNow - freshness.ObservedAt >= OperationalStatusKeys.Retention) return (null, freshness, "missing");
            var after = await ReadSelectedAsync(scope, selectedKeys.ToArray(), checkpointKey, cancellationToken).ConfigureAwait(false);
            if (!after.IsAvailable || after.IsStale || after.IsDegraded || after.Value is null
                || after.Generation != selected.Generation || selectedKeys.Any(selectedKey =>
                    selected.Value[selectedKey]?.ToJsonString() != after.Value[selectedKey]?.ToJsonString()))
                throw new OperationalStatusUnavailableException();
        }
        cancellationToken.ThrowIfCancellationRequested();
        return (row, freshness, "available");
    }

    private async Task<SharedProjectionReadResult<IReadOnlyDictionary<string, JsonNode?>>> ReadSelectedAsync(
        SharedProjectionScope scope, string[] keys, string checkpointKey, CancellationToken cancellationToken)
    {
        try { return await coordinator.ReadManyAsync<JsonNode>(scope, keys, cancellationToken).ConfigureAwait(false); }
        catch (SharedProjectionReadUnavailableException exception) when (exception.InnerException is InvalidOperationException
        { Message: "A selected copy-on-write value is missing." or "An inherited copy-on-write value is missing." })
        {
            // The SDK retains copy-on-write pointers after physical TTL expiry. Read the same selected
            // generation, preserving checkpoint and full-row evidence checks and rejecting promotion races.
            var before = await coordinator.ReadManyAsync<JsonNode>(scope, [checkpointKey], cancellationToken).ConfigureAwait(false);
            if (!before.IsAvailable || before.IsStale || before.IsDegraded || before.Value is null)
                throw new OperationalStatusUnavailableException();
            Dictionary<string, JsonNode?> values = new(StringComparer.Ordinal);
            foreach (string key in keys)
            {
                try
                {
                    values[key] = (await coordinator.ReadGenerationAsync<JsonNode>(scope, before.Generation,
                        key, cancellationToken).ConfigureAwait(false)).Value;
                }
                catch (SharedProjectionReadUnavailableException missing) when (key != checkpointKey
                    && !key.Contains(":task-completion:", StringComparison.Ordinal)
                    && missing.InnerException is InvalidOperationException
                    { Message: "A selected copy-on-write value is missing." or "An inherited copy-on-write value is missing." })
                {
                    values[key] = null;
                }
            }
            var after = await coordinator.ReadManyAsync<JsonNode>(scope, [checkpointKey], cancellationToken).ConfigureAwait(false);
            if (!after.IsAvailable || after.IsStale || after.IsDegraded || after.Value is null
                || after.Generation != before.Generation
                || before.Value[checkpointKey]?.ToJsonString() != after.Value[checkpointKey]?.ToJsonString())
                throw new OperationalStatusUnavailableException();
            return new(values, before.Generation, false, true);
        }
    }

}
