using System.Globalization;
using System.Text.Json;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Queries.Folders;

namespace Hexalith.Folders.Projections.OperationalStatus;

/// <summary>Publishes bounded operational records through SDK journal and generation protocols.</summary>
public sealed class OperationalStatusProjectionWriter
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);
    private readonly SharedProjectionEpochCoordinator _coordinator;
    private readonly IUtcClock _clock;
    private readonly Observability.ReadinessObservations? _observations;
    private readonly INativeSourceScanner? _scanner;

    /// <summary>Creates a writer using the platform's recoverable batch and generation services.</summary>
    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
    public OperationalStatusProjectionWriter(IReadModelStore store, IReadModelBatchStore batches,
        IReadModelPendingBatchRecoveryStore recovery, IUtcClock? clock = null)
        : this(store, batches, recovery, clock, null) { }

    /// <summary>Creates a writer with independently enrolled native identity authority.</summary>
    public OperationalStatusProjectionWriter(IReadModelStore store, IReadModelBatchStore batches,
        IReadModelPendingBatchRecoveryStore recovery, IUtcClock? clock = null, INativeSourceScanner? scanner = null)
    {
        ArgumentNullException.ThrowIfNull(recovery);
        _clock = clock ?? new SystemUtcClock();
        _scanner = scanner;
        _coordinator = new(store, batches, new OperationalStatusTimeProvider(_clock));
    }

    /// <summary>Uses the actual registered SDK coordinator and independently enrolled native scanner.</summary>
    internal OperationalStatusProjectionWriter(SharedProjectionEpochCoordinator coordinator, IUtcClock? clock, INativeSourceScanner scanner,
        Observability.ReadinessObservations? observations = null)
    {
        _observations = observations;
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _clock = clock ?? new SystemUtcClock();
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
    }

    /// <summary>Persists each source delivery before permitting acknowledgment.</summary>
    public async Task<ReadModelBatchResult> ApplyAsync(string tenantId, string folderId, string dispatchId,
        IReadOnlyList<OperationalStatusEvent> events, CancellationToken cancellationToken = default)
    {
        try { return await ApplyCoreAsync(tenantId, folderId, dispatchId, events, cancellationToken).ConfigureAwait(false); }
        catch (Exception exception) when (exception is SharedProjectionWriteUnavailableException or SharedProjectionReadUnavailableException
            or IOException or HttpRequestException or TimeoutException
            || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return ReadModelBatchResult.Indeterminate(string.Empty, "operational_store_unavailable");
        }
    }

    private async Task<ReadModelBatchResult> ApplyCoreAsync(string tenantId, string folderId, string dispatchId,
        IReadOnlyList<OperationalStatusEvent> events, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dispatchId);
        ArgumentNullException.ThrowIfNull(events);
        bool changed = false;
        SharedProjectionScope scope = OperationalStatusGeneration.Scope(tenantId);
        foreach (OperationalStatusEvent item in events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ProjectionEventDto source = item.Source ?? throw new InvalidOperationException("Original operational source metadata is missing.");
            OperationalStatusEvent verified = item.IsAlreadyUpcast
                ? OperationalStatusEventReader.ReadEffective(source)
                : OperationalStatusEventReader.ReadStored(source);
            if (verified.Event is null
                && FoldersRejectionSource.ReadOwner(source.Payload, tenantId, folderId, source.CorrelationId) != FoldersSourceOwnerKind.Folder)
                throw new InvalidOperationException("Non-Folder rejection targets a folder operational stream.");
            if (verified.Digest != item.Digest || verified.MessageId != item.MessageId || verified.Sequence != item.Sequence)
                throw new InvalidOperationException("Operational source identity conflict.");
            if (source.GlobalPosition <= 0) throw new InvalidOperationException("Original operational source position is missing.");
            _observations?.Deliver(tenantId, folderId, source.SequenceNumber, source.Timestamp, _clock.UtcNow);
            try
            {
                if (Expired(SourceTime(item, item.Timestamp)))
                {
                    try
                    {
                        var retained = await _coordinator.ReadAsync<OperationalStatusCheckpoint>(scope,
                            OperationalStatusKeys.Checkpoint(tenantId, folderId), cancellationToken).ConfigureAwait(false);
                        if (retained.IsAvailable && !retained.IsStale && !retained.IsDegraded
                            && retained.Value is { } anchor && OperationalStatusFold.Valid(anchor, tenantId, folderId)
                            && anchor.Sequence >= source.SequenceNumber)
                        {
                            RequireTailIdentity(anchor, item);
                            await RequireNativeIdentityAsync(tenantId, folderId, item, anchor, cancellationToken).ConfigureAwait(false);
                            _observations?.Confirm(tenantId, folderId, source.SequenceNumber, _clock.UtcNow, alreadyVisible: true);
                            continue; // C3-expired replay must not refresh rows, receipts, or SDK writer metadata.
                        }
                    }
                    catch (InvalidOperationException exception) when (exception.Message == "The shared projection has no epoch state.") { }
                }
                SharedProjectionLease lease = await _coordinator.RegisterWriterAsync(scope,
                    OperationalStatusGeneration.WriterId, cancellationToken).ConfigureAwait(false);
                var observed = await ObserveConcurrentDeliveryAsync(scope, folderId, source, cancellationToken).ConfigureAwait(false);
                // Resume retained SDK preparations before reading any fresh fold/CAS evidence.
                await _coordinator.CatchUpAsync(scope, (value, generation, token) => FoldCatchUpCoreAsync(value, generation, tenantId, token),
                    cancellationToken).ConfigureAwait(false);
                // Validate domain metadata before admitting any mutation into the SDK journal.
                SharedProjectionEpochStatus status = await _coordinator.GetStatusAsync(scope, cancellationToken).ConfigureAwait(false);
                (IReadOnlyList<ReadModelBatchOperation> planned, string? validatedDigest) = await PrepareDeliveryCoreAsync(
                    tenantId, folderId, item, status.ActiveGeneration, cancellationToken).ConfigureAwait(false);
                var before = await _coordinator.ReadAsync<OperationalStatusCheckpoint>(scope,
                    OperationalStatusKeys.Checkpoint(tenantId, folderId), cancellationToken).ConfigureAwait(false);
                if (before.IsAvailable && !before.IsStale && !before.IsDegraded && before.Value is { } existing && existing.Sequence >= source.SequenceNumber)
                {
                    if (planned.Count == 0 && before.Generation == status.ActiveGeneration
                        && OperationalStatusFold.Valid(existing, tenantId, folderId)
                        && validatedDigest is not null
                        && string.Equals(validatedDigest, existing.IntegrityDigest, StringComparison.Ordinal))
                    {
                        Confirm(before.Generation, existing, alreadyVisible: true);
                        continue;
                    }
                    (IReadOnlyList<ReadModelBatchOperation> rechecked, string? recheckedDigest) = await PrepareDeliveryCoreAsync(
                        tenantId, folderId, item, before.Generation, cancellationToken).ConfigureAwait(false);
                    var confirmed = await _coordinator.ReadAsync<OperationalStatusCheckpoint>(scope,
                        OperationalStatusKeys.Checkpoint(tenantId, folderId), cancellationToken).ConfigureAwait(false);
                    if (rechecked.Count == 0 && confirmed.IsAvailable && !confirmed.IsStale && !confirmed.IsDegraded
                        && confirmed.Generation == before.Generation
                        && confirmed.Value is { } confirmedCheckpoint
                        && OperationalStatusFold.Valid(confirmedCheckpoint, tenantId, folderId)
                        && recheckedDigest is not null
                        && string.Equals(recheckedDigest, confirmedCheckpoint.IntegrityDigest, StringComparison.Ordinal)
                        && string.Equals(confirmedCheckpoint.IntegrityDigest, existing.IntegrityDigest, StringComparison.Ordinal))
                    {
                        Confirm(confirmed.Generation, confirmedCheckpoint, alreadyVisible: true);
                        continue;
                    }
                    return ReadModelBatchResult.Indeterminate(string.Empty, "operational_delivery_retry");
                }
                changed = true;
                ProjectionRequest request = new(tenantId, "folders", folderId, [source]);
                SharedProjectionDelivery delivery = new(folderId, source.GlobalPosition,
                    JsonSerializer.SerializeToUtf8Bytes(request, WireJson), JsonSerializer.SerializeToUtf8Bytes(source.GlobalPosition, WireJson),
                    OwnerSequenceNumber: source.SequenceNumber);
                SharedProjectionJournalResult journal = await _coordinator.JournalAsync(scope, lease, delivery, cancellationToken).ConfigureAwait(false);
                if (journal == SharedProjectionJournalResult.IdentityConflict)
                    throw new InvalidOperationException("Operational delivery identity conflict.");
                if (journal is SharedProjectionJournalResult.StaleLease or SharedProjectionJournalResult.Backpressure
                    or SharedProjectionJournalResult.DeliveryGap or SharedProjectionJournalResult.RebuildRequired)
                    return ReadModelBatchResult.Indeterminate(string.Empty, "operational_delivery_retry");
                if (journal == SharedProjectionJournalResult.AlreadyJournaled)
                    observed ??= await ObserveConcurrentDeliveryAsync(scope, folderId, source, cancellationToken).ConfigureAwait(false);
                await _coordinator.CatchUpAsync(scope,
                    (value, generation, token) => FoldCatchUpCoreAsync(value, generation, tenantId, token), cancellationToken).ConfigureAwait(false);
                SharedProjectionReadResult<OperationalStatusCheckpoint> selected = await _coordinator.ReadAsync<OperationalStatusCheckpoint>(
                    scope, OperationalStatusKeys.Checkpoint(tenantId, folderId), cancellationToken).ConfigureAwait(false);
                if (!selected.IsAvailable || selected.IsStale
                    || selected.Value is not { } checkpoint || checkpoint.Sequence < item.Sequence
                    || !OperationalStatusFold.Valid(checkpoint, tenantId, folderId))
                    return ReadModelBatchResult.Indeterminate(string.Empty, "operational_delivery_incomplete");
                if (!selected.IsDegraded)
                {
                    Confirm(selected.Generation, checkpoint, alreadyVisible: false);
                }
                else
                {
                    // Tenant-scope degradation from another folder must not block this completed folder
                    // or leave a permanently unconfirmed entry in _pending.
                    _observations?.Abandon(tenantId, folderId, source.SequenceNumber);
                }

                void Confirm(long generation, OperationalStatusCheckpoint validated, bool alreadyVisible)
                {
                    // Activity after visibility (including checking required views) is
                    // not projection lag. Only reuse a read of this exact generation and value.
                    DateTimeOffset? visible = observed is { } first && generation == first.Generation
                        && string.Equals(first.Digest, validated.IntegrityDigest, StringComparison.Ordinal)
                        ? first.At : null;
                    _observations?.Confirm(tenantId, folderId, source.SequenceNumber, _clock.UtcNow, alreadyVisible, visible);
                }
            }
            catch (Exception failure) when (failure is InvalidOperationException or ArgumentException or JsonException
                or Hexalith.EventStore.Client.Events.EventPayloadEvolutionException)
            {
                // Terminal non-retryable source/identity failures are not redelivered; release pending slot.
                _observations?.Abandon(tenantId, folderId, source.SequenceNumber);
                throw;
            }
        }
        return changed ? ReadModelBatchResult.Completed(dispatchId) : ReadModelBatchResult.AlreadyCompleted(dispatchId);
    }

    // The named receiver and the subscription can race to install the very same
    // prepared batch. Give its first writer a bounded head start. The SDK owner
    // checkpoint proves admission only. Always resume catch-up and validate the
    // selected domain checkpoint, including when that writer disappeared.
    private async Task<(long Generation, string Digest, DateTimeOffset At)?> ObserveConcurrentDeliveryAsync(
        SharedProjectionScope scope, string folderId, ProjectionEventDto source, CancellationToken cancellationToken)
    {
        var owner = await _coordinator.GetCheckpointAsync(scope, folderId, cancellationToken).ConfigureAwait(false);
        if (owner?.Position != source.GlobalPosition || owner.OwnerSequenceNumber != source.SequenceNumber)
            return null;

        string key = OperationalStatusKeys.Checkpoint(scope.TenantId, folderId);
        for (int attempt = 0; ; attempt++)
        {
            var selected = await _coordinator.ReadAsync<OperationalStatusCheckpoint>(scope, key, cancellationToken).ConfigureAwait(false);
            if (!selected.IsAvailable || selected.IsDegraded) return null;
            if (selected.Value is { } checkpoint && checkpoint.Sequence >= source.SequenceNumber)
            {
                // Other folders can keep the family stale even after this owner committed.
                // Don't wait on them and don't count a stale read as evidence.
                return !selected.IsStale && checkpoint.Sequence == source.SequenceNumber
                    && checkpoint.ObservedAt == source.Timestamp && OperationalStatusFold.Valid(checkpoint, scope.TenantId, folderId)
                    ? (selected.Generation, checkpoint.IntegrityDigest, _clock.UtcNow)
                    : null;
            }
            if (!selected.IsStale || attempt == 10) return null;
            await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Records an admitted named-path delivery before persistence completes.</summary>
    internal void TrackDelivery(string tenantId, string folderId, long sequence, DateTimeOffset committed)
        => _observations?.Deliver(tenantId, folderId, sequence, committed, _clock.UtcNow);

    /// <summary>Releases a pending delivery after a terminal non-retryable named-path failure.</summary>
    internal void AbandonDelivery(string tenantId, string folderId, long sequence)
        => _observations?.Abandon(tenantId, folderId, sequence);

    /// <summary>Observes the SDK-owned named path without treating a dispatch or a fold as a durable write.</summary>
    internal async Task ObserveSelectedCheckpointAsync(string tenantId, string folderId, CancellationToken cancellationToken,
        bool alreadyVisible = true)
    {
        if (_observations is null || cancellationToken.IsCancellationRequested) return;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(1));
        try
        {
            var selected = await _coordinator.ReadAsync<OperationalStatusCheckpoint>(OperationalStatusGeneration.Scope(tenantId),
                OperationalStatusKeys.Checkpoint(tenantId, folderId), budget.Token).ConfigureAwait(false);
            if (!selected.IsAvailable || selected.IsStale || selected.IsDegraded || selected.Value is not { } checkpoint
                || !OperationalStatusFold.Valid(checkpoint, tenantId, folderId) || budget.IsCancellationRequested) return;

            DateTimeOffset now = _clock.UtcNow;
            _observations.Deliver(tenantId, folderId, checkpoint.Sequence, checkpoint.ObservedAt, now);
            _observations.Confirm(tenantId, folderId, checkpoint.Sequence, now, alreadyVisible: alreadyVisible);
        }
        catch (Exception)
        {
            // Observation failure cannot change the SDK acknowledgement or refresh prior evidence.
        }
    }

    /// <summary>Folds one immutable SDK journal entry into a bounded set of logical domain writes.</summary>
    public Task<IReadOnlyList<ReadModelBatchOperation>> FoldCatchUpAsync(SharedProjectionDelivery delivery,
        long generation, CancellationToken cancellationToken)
        => FoldCatchUpCoreAsync(delivery, generation, expectedTenantId: null, cancellationToken);

    private async Task<IReadOnlyList<ReadModelBatchOperation>> FoldCatchUpCoreAsync(SharedProjectionDelivery delivery,
        long generation, string? expectedTenantId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        ProjectionRequest request = JsonSerializer.Deserialize<ProjectionRequest>(delivery.CanonicalPayload, WireJson)
            ?? throw new InvalidOperationException("Operational delivery is unreadable.");
        if (request.Domain != "folders"
            || string.IsNullOrWhiteSpace(request.TenantId)
            || !Hexalith.Folders.Aggregates.Folder.FolderStreamName.TryCreate(request.TenantId, request.AggregateId, out _, out _)
            || (expectedTenantId is not null && !string.Equals(request.TenantId, expectedTenantId, StringComparison.Ordinal))
            || request.AggregateId != delivery.SourceStream
            || request.Events is not { Length: 1 }
            || request.Events[0] is not { } dto)
            throw new InvalidOperationException("Operational delivery scope conflicts.");
        if (dto.GlobalPosition <= 0 || delivery.EnvelopePosition <= 0
            || dto.GlobalPosition != delivery.EnvelopePosition
            || dto.SequenceNumber != delivery.OwnerSequenceNumber)
            throw new InvalidOperationException("Operational delivery position differs from its source.");
        OperationalStatusEvent source = OperationalStatusEventReader.ReadStored(dto);
        if (source.Event is null
            && FoldersRejectionSource.ReadOwner(dto.Payload, request.TenantId, request.AggregateId, dto.CorrelationId) != FoldersSourceOwnerKind.Folder)
            throw new InvalidOperationException("Non-Folder rejection targets a folder operational stream.");
        return await PrepareDeliveryAsync(request.TenantId, request.AggregateId, source, generation, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<ReadModelBatchOperation>> PrepareDeliveryAsync(string tenantId, string folderId,
        OperationalStatusEvent source, long generation, CancellationToken cancellationToken)
        => (await PrepareDeliveryCoreAsync(tenantId, folderId, source, generation, cancellationToken).ConfigureAwait(false)).Operations;

    private async Task<(IReadOnlyList<ReadModelBatchOperation> Operations, string? ValidatedCheckpointDigest)> PrepareDeliveryCoreAsync(
        string tenantId, string folderId, OperationalStatusEvent source, long generation, CancellationToken cancellationToken)
    {
        SharedProjectionScope scope = OperationalStatusGeneration.Scope(tenantId);
        OperationalStatusCheckpoint? current = (await ReadAsync<OperationalStatusCheckpoint>(
            scope, generation, OperationalStatusKeys.Checkpoint(tenantId, folderId), cancellationToken).ConfigureAwait(false)).Value;
        if (current is not null && !OperationalStatusFold.Valid(current, tenantId, folderId))
            throw new InvalidOperationException("Malformed operational checkpoint; complete source rebuild required.");
        OperationalStatusReceipt? receipt = (await ReadAsync<OperationalStatusReceipt>(scope, generation,
            OperationalStatusKeys.Receipt(tenantId, folderId, source.Sequence), cancellationToken).ConfigureAwait(false)).Value;
        OperationalStatusReceipt? message = (await ReadAsync<OperationalStatusReceipt>(scope, generation,
            OperationalStatusKeys.Message(tenantId, folderId, source.MessageId), cancellationToken).ConfigureAwait(false)).Value;
        if (source.Sequence <= (current?.Sequence ?? 0))
        {
            RequireTailIdentity(current!, source);
            if (Expired(SourceTime(source, source.Timestamp)))
            {
                await RequireNativeIdentityAsync(tenantId, folderId, source, current, cancellationToken).ConfigureAwait(false);
                return ([], current!.IntegrityDigest);
            }
            if (receipt is null || message != receipt || receipt.EventDigest != source.Digest
                || receipt.MessageId != source.MessageId || receipt.Sequence != source.Sequence || !receipt.Valid())
                throw new InvalidOperationException("Operational source identity conflict.");
            // A replay after view loss never acknowledges missing or damaged required views.
            await RequireCurrentViewsAsync(scope, generation, current!, receipt.RequiredViews, cancellationToken).ConfigureAwait(false);
            return ([], current!.IntegrityDigest);
        }
        if (current is { SchemaVersion: < 4 })
            throw new OperationalStatusUnavailableException(); // Old compacted anchors have no complete retained closure inventory; rebuild from source.
        if (receipt is not null || message is not null)
        {
            string digest = await RevalidateCompletionAsync(scope, folderId, generation, current, source, receipt, message, cancellationToken)
                .ConfigureAwait(false);
            return ([], digest);
        }
        await RequireNativeIdentityAsync(tenantId, folderId, source, current, cancellationToken).ConfigureAwait(false);
        // The remote scan can outlive a concurrent writer's lawful completion. Observe the selected
        // checkpoint again before combining it with current views; do not plan from the old anchor.
        OperationalStatusCheckpoint? confirmed = (await ReadAsync<OperationalStatusCheckpoint>(scope, generation,
            OperationalStatusKeys.Checkpoint(tenantId, folderId), cancellationToken).ConfigureAwait(false)).Value;
        if (confirmed?.IntegrityDigest != current?.IntegrityDigest)
        {
            if (confirmed is null || !OperationalStatusFold.Valid(confirmed, tenantId, folderId)
                || source.Sequence > confirmed.Sequence) throw new OperationalStatusUnavailableException();
            RequireTailIdentity(confirmed, source);
            if (Expired(SourceTime(source, source.Timestamp))) return ([], confirmed.IntegrityDigest);
            receipt = (await ReadAsync<OperationalStatusReceipt>(scope, generation,
                OperationalStatusKeys.Receipt(tenantId, folderId, source.Sequence), cancellationToken).ConfigureAwait(false)).Value;
            message = (await ReadAsync<OperationalStatusReceipt>(scope, generation,
                OperationalStatusKeys.Message(tenantId, folderId, source.MessageId), cancellationToken).ConfigureAwait(false)).Value;
            if (receipt is null || message != receipt || receipt.EventDigest != source.Digest
                || receipt.MessageId != source.MessageId || receipt.Sequence != source.Sequence || !receipt.Valid())
                throw new InvalidOperationException("Operational source identity conflict.");
            await RequireCurrentViewsAsync(scope, generation, confirmed, receipt.RequiredViews, cancellationToken).ConfigureAwait(false);
            return ([], confirmed.IntegrityDigest);
        }
        if ((source.Event is null || !OperationalStatusFold.AffectsWorkspaceOrTask(source.Event)) && current is not null)
            await RequireCurrentViewsAsync(scope, generation, current, null, cancellationToken).ConfigureAwait(false);
        OperationalStatusFoldResult next = OperationalStatusFold.Apply(tenantId, folderId, current, [source], bounded: true);
        Dictionary<string, string> taskEvidence = new(next.Checkpoint.TaskEvidence, StringComparer.Ordinal);
        List<ReadModelBatchOperation> operations = [];
        if (next.Lifecycle is not null) AddView(OperationalStatusKeys.Lifecycle(tenantId, folderId),
            next.Lifecycle, next.Checkpoint.Sequence, next.Checkpoint.SourceDigest, next.Lifecycle.Freshness.ObservedAt, operations);
        foreach ((string workspaceId, OperationalWorkspaceStatus workspace) in next.Workspaces)
            AddView(OperationalStatusKeys.Workspace(tenantId, folderId, workspaceId), workspace, workspace.Sequence,
                workspace.SourceDigest, workspace.Workspace.Freshness.ObservedAt, operations);
        foreach ((string taskId, TaskStatusReadModelSnapshot proposed) in next.Tasks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string key = OperationalStatusKeys.Task(tenantId, folderId, taskId);
            TaskStatusReadModelSnapshot task = proposed;
            string completionKey = OperationalStatusKeys.TaskCompletion(tenantId, folderId, taskId);
            OperationalStatusTaskCompletion? completion = (await ReadAsync<OperationalStatusTaskCompletion>(scope, generation,
                completionKey, cancellationToken).ConfigureAwait(false)).Value;
            if (completion is not null && !completion.Valid(tenantId, folderId, taskId, next.Checkpoint.Sequence))
                throw new OperationalStatusUnavailableException();
            var closed = next.Checkpoint.State.TaskClosures.Values.Where(value => value.TaskId == taskId)
                .OrderBy(value => next.Checkpoint.TaskClosedSequences[Hexalith.Folders.Aggregates.Folder.FolderState.TaskBindingKey(value.WorkspaceId, taskId)])
                .FirstOrDefault();
            if (closed is not null)
            {
                long closedSequence = next.Checkpoint.TaskClosedSequences[Hexalith.Folders.Aggregates.Folder.FolderState.TaskBindingKey(closed.WorkspaceId, taskId)];
                if (completion is null || closedSequence < completion.Sequence)
                {
                    completion = OperationalStatusTaskCompletion.Create(tenantId, folderId, closed, closedSequence, next.Checkpoint.SourceDigest);
                    operations.Add(Write(completionKey, completion));
                }
            }
            if (completion is not null) task = completion.Restore(task);
            taskEvidence[taskId] = OperationalStatusIntegrity.Digest(task);
            if (Expired(task.Freshness.ObservedAt)) continue;
            OperationalStatusViewEvidence? evidence = (await ReadAsync<OperationalStatusViewEvidence>(scope, generation,
                OperationalStatusKeys.Evidence(key), cancellationToken).ConfigureAwait(false)).Value;
            TaskStatusReadModelSnapshot? prior = (await ReadAsync<TaskStatusReadModelSnapshot>(scope, generation, key, cancellationToken).ConfigureAwait(false)).Value;
            if (evidence is not null && (prior is null || evidence.ValueDigest != OperationalStatusIntegrity.Digest(prior)))
                throw new InvalidOperationException("Operational task requires source repair.");
            if (prior?.TerminalState is "ready" or "committed" && evidence is not null)
            {
                var applicability = (await ReadAsync<OperationalStatusViewApplicability>(scope, generation,
                    OperationalStatusKeys.Applicability(key), cancellationToken).ConfigureAwait(false)).Value;
                var priorReceipt = (await ReadAsync<OperationalStatusReceipt>(scope, generation,
                    OperationalStatusKeys.Receipt(tenantId, folderId, evidence.Sequence), cancellationToken).ConfigureAwait(false)).Value;
                if (applicability is null || !applicability.Matches(key, next.Checkpoint.Sequence, evidence)
                    || priorReceipt is null || !priorReceipt.Valid() || priorReceipt.Sequence != evidence.Sequence
                    || priorReceipt.SourceDigest != evidence.SourceDigest || completion is null
                    || OperationalStatusIntegrity.Digest(prior) != OperationalStatusIntegrity.Digest(task)
                    || current?.State.WorkspaceTaskId == taskId && current.SchemaVersion >= 4
                        && (!current.TaskEvidence.TryGetValue(taskId, out string? currentDigest) || currentDigest != evidence.ValueDigest))
                    throw new OperationalStatusUnavailableException();
                task = prior;
                taskEvidence[taskId] = OperationalStatusIntegrity.Digest(task);
            }
            else if (prior?.TerminalState is "ready" or "committed" && completion is null)
                throw new OperationalStatusUnavailableException();
            long position = long.Parse(task.Freshness.ProjectionWatermark!, CultureInfo.InvariantCulture);
            string prefix = completion?.SourceDigest ?? (position == source.Sequence ? next.Checkpoint.SourceDigest : evidence!.SourceDigest);
            AddView(key, task, position, prefix, task.Freshness.ObservedAt, operations);
        }
        OperationalStatusReceipt original = OperationalStatusReceipt.Create(source.Sequence, source.MessageId, source.Digest, next.Checkpoint.SourceDigest,
            next.RequiredViews[source.Sequence]);
        AddRetained(OperationalStatusKeys.Receipt(tenantId, folderId, source.Sequence), original, SourceTime(source, next.Checkpoint.ObservedAt), operations);
        AddRetained(OperationalStatusKeys.Message(tenantId, folderId, source.MessageId), original, SourceTime(source, next.Checkpoint.ObservedAt), operations);
        operations.Add(Write(OperationalStatusKeys.Checkpoint(tenantId, folderId),
            OperationalStatusCompaction.Compact(next.Checkpoint with { TaskEvidence = taskEvidence })));
        return (operations, null);
    }

    // Receipt reads can straddle a peer's commit. Only one recheck is allowed.
    // Bind this receiver's native scan and both receipts to a stable, generation-fenced checkpoint
    // so both pre-journal ApplyCoreAsync and journaled FoldCatchUpAsync can distinguish peer commits
    // from genuine message-identity reuse while the tenant journal is nonempty.
    private async Task<string> RevalidateCompletionAsync(SharedProjectionScope scope, string folderId, long generation,
        OperationalStatusCheckpoint? current, OperationalStatusEvent source, OperationalStatusReceipt? receipt,
        OperationalStatusReceipt? message, CancellationToken cancellationToken)
    {
        string tenantId = scope.TenantId;
        cancellationToken.ThrowIfCancellationRequested();
        string key = OperationalStatusKeys.Checkpoint(tenantId, folderId);
        SharedProjectionEpochStatus beforeStatus = await _coordinator.GetStatusAsync(scope, cancellationToken).ConfigureAwait(false);
        if (beforeStatus.ActiveGeneration != generation || beforeStatus.IsDegraded)
            throw new OperationalStatusUnavailableException();
        OperationalStatusCheckpoint? anchor = (await ReadAsync<OperationalStatusCheckpoint>(scope, generation, key, cancellationToken).ConfigureAwait(false)).Value;
        if (anchor is null || anchor.Sequence < source.Sequence)
            throw new InvalidOperationException("Operational message identity is reused.");
        if (!OperationalStatusFold.Valid(anchor, tenantId, folderId))
            throw new OperationalStatusUnavailableException();
        RequireTailIdentity(anchor, source);
        await RequireNativeIdentityAsync(tenantId, folderId, source, anchor, cancellationToken).ConfigureAwait(false);
        var bySequence = (await ReadAsync<OperationalStatusReceipt>(scope, generation,
            OperationalStatusKeys.Receipt(tenantId, folderId, source.Sequence), cancellationToken).ConfigureAwait(false)).Value;
        var byMessage = (await ReadAsync<OperationalStatusReceipt>(scope, generation,
            OperationalStatusKeys.Message(tenantId, folderId, source.MessageId), cancellationToken).ConfigureAwait(false)).Value;
        string prefix = current?.SourceDigest ?? OperationalStatusKeys.Digest(tenantId, folderId);
        if (bySequence is null || bySequence != byMessage || !bySequence.Valid()
            || receipt is not null && receipt != bySequence || message is not null && message != bySequence
            || bySequence.Sequence != source.Sequence || bySequence.MessageId != source.MessageId || bySequence.EventDigest != source.Digest
            || source.Sequence == (current?.Sequence ?? 0) + 1 && bySequence.SourceDigest != OperationalStatusKeys.Digest(prefix, source.Digest)
            || anchor.Sequence == source.Sequence && bySequence.SourceDigest != anchor.SourceDigest)
            throw new InvalidOperationException("Operational source identity conflict.");
        await RequireCurrentViewsAsync(scope, generation, anchor, bySequence.RequiredViews, cancellationToken).ConfigureAwait(false);
        SharedProjectionEpochStatus afterStatus = await _coordinator.GetStatusAsync(scope, cancellationToken).ConfigureAwait(false);
        OperationalStatusCheckpoint? retained = (await ReadAsync<OperationalStatusCheckpoint>(scope, generation, key, cancellationToken).ConfigureAwait(false)).Value;
        if (afterStatus.ActiveGeneration != generation || afterStatus.IsDegraded
            || retained is null || !OperationalStatusFold.Valid(retained, tenantId, folderId)
            || retained.IntegrityDigest != anchor.IntegrityDigest)
            throw new OperationalStatusUnavailableException();
        return anchor.IntegrityDigest;
    }

    private async Task RequireNativeIdentityAsync(string tenantId, string folderId, OperationalStatusEvent source,
        OperationalStatusCheckpoint? current, CancellationToken cancellationToken)
    {
        if (_scanner is null) throw new OperationalStatusUnavailableException();
        var identity = new AggregateIdentity(tenantId, "folders", folderId);
        NativeSourceScanResult<OperationalStatusNativeSourceFacts> native = await _scanner.ScanAsync(identity,
            () => new OperationalStatusNativeSourceFold(tenantId, folderId, candidate: source, checkpointSequence: current?.Sequence), cancellationToken).ConfigureAwait(false);
        if (native.Observation is null || native.Value is not { } facts || facts.Sequence != native.Observation.Proof.HeadSequence)
            throw new OperationalStatusUnavailableException();
        if (current is not null && facts.CheckpointSourceDigest != current.SourceDigest)
            throw new InvalidOperationException("Operational checkpoint contradicts the current native prefix.");
        if (facts.MessageReused || facts.CandidateConflict) throw new InvalidOperationException("Operational message identity conflicts with its native source.");
        if (!facts.CandidateFound) throw new OperationalStatusUnavailableException();
    }

    private async Task RequireCurrentViewsAsync(SharedProjectionScope scope, long generation,
        OperationalStatusCheckpoint checkpoint, OperationalStatusViewBinding? requiredViews, CancellationToken cancellationToken)
    {
        if (!checkpoint.State.IsCreated) return;
        FolderLifecycleStatusReadModelSnapshot? lifecycle = (await ReadAsync<FolderLifecycleStatusReadModelSnapshot>(scope, generation,
            OperationalStatusKeys.Lifecycle(checkpoint.ManagedTenantId, checkpoint.FolderId), cancellationToken).ConfigureAwait(false)).Value;
        if (lifecycle is null && !Expired(checkpoint.ObservedAt)
            || lifecycle is not null && !OperationalStatusFold.MatchesLifecycle(checkpoint, lifecycle))
            throw new OperationalStatusUnavailableException();
        string? originalWorkspace = requiredViews?.WorkspaceId;
        string? originalTask = requiredViews?.TaskId;
        foreach (string key in new[]
        {
            checkpoint.State.WorkspaceId is { } workspace ? OperationalStatusKeys.Workspace(checkpoint.ManagedTenantId, checkpoint.FolderId, workspace) : null,
            checkpoint.State.WorkspaceTaskId is { } task ? OperationalStatusKeys.Task(checkpoint.ManagedTenantId, checkpoint.FolderId, task) : null,
            originalWorkspace is { } historicWorkspace ? OperationalStatusKeys.Workspace(checkpoint.ManagedTenantId, checkpoint.FolderId, historicWorkspace) : null,
            originalTask is { } historicTask ? OperationalStatusKeys.Task(checkpoint.ManagedTenantId, checkpoint.FolderId, historicTask) : null,
        }.OfType<string>().Distinct(StringComparer.Ordinal))
        {
            var value = (await ReadAsync<System.Text.Json.Nodes.JsonObject>(scope, generation, key, cancellationToken).ConfigureAwait(false)).Value;
            var proof = (await ReadAsync<OperationalStatusViewEvidence>(scope, generation,
                OperationalStatusKeys.Evidence(key), cancellationToken).ConfigureAwait(false)).Value;
            System.Text.Json.Nodes.JsonNode? applicabilityNode = (await ReadAsync<System.Text.Json.Nodes.JsonNode>(scope, generation,
                OperationalStatusKeys.Applicability(key), cancellationToken).ConfigureAwait(false)).Value;
            bool isTask = key == OperationalStatusKeys.Task(checkpoint.ManagedTenantId, checkpoint.FolderId, checkpoint.State.WorkspaceTaskId ?? "")
                || originalTask is not null && key == OperationalStatusKeys.Task(checkpoint.ManagedTenantId, checkpoint.FolderId, originalTask);
            if (value is null && proof is null)
            {
                if (applicabilityNode is not null)
                {
                    throw new OperationalStatusUnavailableException();
                }
                if (isTask)
                {
                    string taskId = key == OperationalStatusKeys.Task(checkpoint.ManagedTenantId, checkpoint.FolderId, checkpoint.State.WorkspaceTaskId ?? "")
                        ? checkpoint.State.WorkspaceTaskId!
                        : originalTask!;
                    var retainedCompletion = (await ReadAsync<OperationalStatusTaskCompletion>(scope, generation,
                        OperationalStatusKeys.TaskCompletion(checkpoint.ManagedTenantId, checkpoint.FolderId, taskId),
                        cancellationToken).ConfigureAwait(false)).Value;
                    if (retainedCompletion is not null && !retainedCompletion.Valid(checkpoint.ManagedTenantId, checkpoint.FolderId, taskId, checkpoint.Sequence))
                        throw new OperationalStatusUnavailableException();
                }
                continue; // Paired C3 expiry is safe absence.
            }
            OperationalStatusViewApplicability? applicability;
            try
            {
                applicability = applicabilityNode?.Deserialize<OperationalStatusViewApplicability>(WireJson);
            }
            catch (JsonException)
            {
                throw new OperationalStatusUnavailableException();
            }
            TaskStatusReadModelSnapshot? taskValue = isTask ? value?.Deserialize<TaskStatusReadModelSnapshot>(WireJson) : null;
            OperationalWorkspaceStatus? workspaceValue = isTask ? null : value?.Deserialize<OperationalWorkspaceStatus>(WireJson);
            string? actual = value is null ? null : isTask ? OperationalStatusIntegrity.Digest(taskValue)
                : OperationalStatusIntegrity.Digest(workspaceValue);
            OperationalStatusReceipt? receipt = proof is null ? null : (await ReadAsync<OperationalStatusReceipt>(scope,
                generation, OperationalStatusKeys.Receipt(checkpoint.ManagedTenantId, checkpoint.FolderId, proof.Sequence),
                cancellationToken).ConfigureAwait(false)).Value;
            if (value is null || proof is null || proof.ValueDigest != actual || receipt is null
                || applicability is null || !applicability.Matches(key, checkpoint.Sequence, proof)
                || !receipt.Valid() || proof.Sequence < 1 || proof.Sequence > checkpoint.Sequence || receipt.Sequence != proof.Sequence
                || receipt.SourceDigest != proof.SourceDigest)
                throw new OperationalStatusUnavailableException();
            if (checkpoint.SchemaVersion >= 4
                && (key == OperationalStatusKeys.Task(checkpoint.ManagedTenantId, checkpoint.FolderId, checkpoint.State.WorkspaceTaskId ?? "")
                    ? !checkpoint.TaskEvidence.TryGetValue(checkpoint.State.WorkspaceTaskId ?? "", out string? taskDigest) || taskDigest != actual
                    : key == OperationalStatusKeys.Workspace(checkpoint.ManagedTenantId, checkpoint.FolderId, checkpoint.State.WorkspaceId ?? "")
                        && (!checkpoint.WorkspaceEvidence.TryGetValue(checkpoint.State.WorkspaceId ?? "", out string? workspaceDigest) || workspaceDigest != actual)))
                throw new OperationalStatusUnavailableException();
            bool historical = taskValue is not null ? taskValue.TaskId != checkpoint.State.WorkspaceTaskId
                : workspaceValue is not null && workspaceValue.Workspace.WorkspaceId != checkpoint.State.WorkspaceId;
            if (historical)
            {
                if (_scanner is null) throw new OperationalStatusUnavailableException();
                var source = await _scanner.ScanAsync(new AggregateIdentity(checkpoint.ManagedTenantId, "folders", checkpoint.FolderId),
                    () => new OperationalStatusNativeSourceFold(checkpoint.ManagedTenantId, checkpoint.FolderId, key,
                        checkpointSequence: checkpoint.Sequence, viewCutSequence: checkpoint.Sequence), cancellationToken).ConfigureAwait(false);
                if (source.Observation is null || source.Value is not { } facts
                    || facts.CheckpointSourceDigest != checkpoint.SourceDigest || facts.ValueDigest != actual
                    || facts.ViewSequence != proof.Sequence || facts.ViewSourceDigest != proof.SourceDigest)
                    throw new OperationalStatusUnavailableException();
                string checkpointKey = OperationalStatusKeys.Checkpoint(checkpoint.ManagedTenantId, checkpoint.FolderId);
                string evidenceKey = OperationalStatusKeys.Evidence(key);
                string applicabilityKey = OperationalStatusKeys.Applicability(key);
                // Physical generation reads also run during SDK catch-up, when current public
                // ReadMany correctly reports stale. Fence their generation before and after.
                if ((await _coordinator.GetStatusAsync(scope, cancellationToken).ConfigureAwait(false)).ActiveGeneration != generation)
                    throw new OperationalStatusUnavailableException();
                var afterCheckpoint = (await ReadAsync<OperationalStatusCheckpoint>(scope, generation, checkpointKey, cancellationToken).ConfigureAwait(false)).Value;
                var afterValue = (await ReadAsync<System.Text.Json.Nodes.JsonObject>(scope, generation, key, cancellationToken).ConfigureAwait(false)).Value;
                var afterEvidence = (await ReadAsync<OperationalStatusViewEvidence>(scope, generation, evidenceKey, cancellationToken).ConfigureAwait(false)).Value;
                var afterApplicability = (await ReadAsync<OperationalStatusViewApplicability>(scope, generation, applicabilityKey, cancellationToken).ConfigureAwait(false)).Value;
                if ((await _coordinator.GetStatusAsync(scope, cancellationToken).ConfigureAwait(false)).ActiveGeneration != generation
                    || afterCheckpoint is null || !OperationalStatusFold.Valid(afterCheckpoint, checkpoint.ManagedTenantId, checkpoint.FolderId)
                    || afterCheckpoint?.IntegrityDigest != checkpoint.IntegrityDigest
                    || !System.Text.Json.Nodes.JsonNode.DeepEquals(value, afterValue)
                    || afterEvidence != proof || afterApplicability != applicability)
                    throw new OperationalStatusUnavailableException();
            }
            if (taskValue is not null)
            {
                var completion = (await ReadAsync<OperationalStatusTaskCompletion>(scope, generation,
                    OperationalStatusKeys.TaskCompletion(checkpoint.ManagedTenantId, checkpoint.FolderId, taskValue.TaskId),
                    cancellationToken).ConfigureAwait(false)).Value;
                if (completion is not null
                    ? !completion.Valid(checkpoint.ManagedTenantId, checkpoint.FolderId, taskValue.TaskId, checkpoint.Sequence)
                        || OperationalStatusIntegrity.Digest(completion.Restore(taskValue)) != actual
                    : taskValue.TerminalState is "ready" or "committed")
                    throw new OperationalStatusUnavailableException();
            }
            else
            {
                if (workspaceValue?.Workspace.AcceptedCommandState?.TaskId is { } taskId)
                {
                    var completion = (await ReadAsync<OperationalStatusTaskCompletion>(scope, generation,
                        OperationalStatusKeys.TaskCompletion(checkpoint.ManagedTenantId, checkpoint.FolderId, taskId),
                        cancellationToken).ConfigureAwait(false)).Value;
                    if (completion is not null && (!completion.Valid(checkpoint.ManagedTenantId, checkpoint.FolderId, taskId, checkpoint.Sequence)
                        || completion.Closure.WorkspaceId == workspaceValue.Workspace.WorkspaceId && workspaceValue.Sequence < completion.Sequence))
                        throw new OperationalStatusUnavailableException();
                }
            }
        }

    }

    private static void RequireTailIdentity(OperationalStatusCheckpoint checkpoint, OperationalStatusEvent source)
    {
        if (source.Sequence == checkpoint.Sequence && (checkpoint.MessageIds[source.Sequence] != source.MessageId
            || checkpoint.EventDigests[source.Sequence] != source.Digest))
            throw new InvalidOperationException("Operational source identity conflict.");
    }

    /// <summary>Builds logical operations from complete authoritative source, preserving valid prefix conflicts.</summary>
    public async Task<IReadOnlyList<ReadModelBatchOperation>> PrepareRebuildAsync(string tenantId, string folderId,
        IReadOnlyList<OperationalStatusEvent> events, long sourceHead, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(events);
        IEnumerable<OperationalStatusEvent> source = ObserveCancellation(events, cancellationToken);
        OperationalStatusFoldResult next = OperationalStatusFold.Apply(tenantId, folderId, null, source);
        cancellationToken.ThrowIfCancellationRequested();
        if (sourceHead != next.Checkpoint.Sequence) throw new InvalidOperationException("Incomplete operational rebuild source.");
        SharedProjectionScope scope = OperationalStatusGeneration.Scope(tenantId);
        SharedProjectionEpochStatus? status = null;
        try { status = await _coordinator.GetStatusAsync(scope, cancellationToken).ConfigureAwait(false); }
        catch (InvalidOperationException exception) when (exception.Message == "The shared projection has no epoch state.") { }
        OperationalStatusCheckpoint? current = null;
        try
        {
            current = (await ReadAsync<OperationalStatusCheckpoint>(scope, status?.ActiveGeneration ?? 0,
                OperationalStatusKeys.Checkpoint(tenantId, folderId), cancellationToken).ConfigureAwait(false)).Value;
        }
        catch (SharedProjectionReadUnavailableException exception) when (exception.InnerException is InvalidOperationException
        { Message: "A selected copy-on-write value is missing." or "An inherited copy-on-write value is missing." })
        { }
        catch (JsonException) { } // Complete source can replace unreadable derived checkpoint bytes.
        string retainedPrefix = OperationalStatusKeys.Digest(tenantId, folderId);
        foreach (OperationalStatusEvent item in source.DistinctBy(static item => item.Sequence).TakeWhile(item => item.Sequence <= current?.Sequence))
            retainedPrefix = OperationalStatusKeys.Digest(retainedPrefix, item.Digest);
        // Corrupt derived checkpoints have no authority. Only valid source anchors constrain repair.
        if (current is not null && OperationalStatusFold.Valid(current, tenantId, folderId)
            && (current.Sequence > sourceHead || !next.Checkpoint.EventDigests.TryGetValue(current.Sequence, out string? digest)
                || current.EventDigests[current.Sequence] != digest || current.SourceDigest != retainedPrefix))
            throw new InvalidOperationException("Operational rebuild contradicts a valid retained source anchor.");
        long? priorGeneration = status?.ActiveGeneration;
        List<ReadModelBatchOperation> operations = [];
        if (next.Lifecycle is not null)
            await AddRebuildViewAsync(scope, priorGeneration, OperationalStatusKeys.Lifecycle(tenantId, folderId),
                next.Lifecycle, next.Checkpoint.Sequence, next.Checkpoint.SourceDigest, next.Lifecycle.Freshness.ObservedAt,
                operations, cancellationToken).ConfigureAwait(false);
        foreach ((string id, OperationalWorkspaceStatus value) in next.Workspaces.OrderBy(static item => item.Key, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await AddRebuildViewAsync(scope, priorGeneration, OperationalStatusKeys.Workspace(tenantId, folderId, id),
                value, value.Sequence, value.SourceDigest, value.Workspace.Freshness.ObservedAt,
                operations, cancellationToken).ConfigureAwait(false);
        }
        Dictionary<long, string> prefixes = [];
        string prefix = OperationalStatusKeys.Digest(tenantId, folderId);
        DateTimeOffset observed = DateTimeOffset.UnixEpoch;
        foreach (OperationalStatusEvent item in source.DistinctBy(static item => item.Sequence))
        {
            observed = item.Timestamp > observed ? item.Timestamp : observed;
            prefix = OperationalStatusKeys.Digest(prefix, item.Digest);
            prefixes[item.Sequence] = prefix;
            OperationalStatusReceipt receipt = OperationalStatusReceipt.Create(item.Sequence, item.MessageId, item.Digest, prefix, next.RequiredViews[item.Sequence]);
            AddRetained(OperationalStatusKeys.Receipt(tenantId, folderId, item.Sequence), receipt, SourceTime(item, observed), operations);
            AddRetained(OperationalStatusKeys.Message(tenantId, folderId, item.MessageId), receipt, SourceTime(item, observed), operations);
        }
        foreach ((string id, TaskStatusReadModelSnapshot task) in next.Tasks.OrderBy(static item => item.Key, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            long position = long.Parse(task.Freshness.ProjectionWatermark!, CultureInfo.InvariantCulture);
            await AddRebuildViewAsync(scope, priorGeneration, OperationalStatusKeys.Task(tenantId, folderId, id),
                task, position, prefixes[position], task.Freshness.ObservedAt,
                operations, cancellationToken).ConfigureAwait(false);
        }
        foreach (var closed in next.Checkpoint.State.TaskClosures.Values
            .OrderBy(value => next.Checkpoint.TaskClosedSequences[Hexalith.Folders.Aggregates.Folder.FolderState.TaskBindingKey(value.WorkspaceId, value.TaskId)])
            .DistinctBy(static value => value.TaskId))
        {
            cancellationToken.ThrowIfCancellationRequested();
            long position = next.Checkpoint.TaskClosedSequences[Hexalith.Folders.Aggregates.Folder.FolderState.TaskBindingKey(closed.WorkspaceId, closed.TaskId)];
            operations.Add(Write(OperationalStatusKeys.TaskCompletion(tenantId, folderId, closed.TaskId),
                OperationalStatusTaskCompletion.Create(tenantId, folderId, closed, position, prefixes[position])));
        }
        cancellationToken.ThrowIfCancellationRequested();
        operations.Add(Write(OperationalStatusKeys.Checkpoint(tenantId, folderId), OperationalStatusCompaction.Compact(next.Checkpoint)));
        return operations;
    }

    private static IEnumerable<OperationalStatusEvent> ObserveCancellation(IEnumerable<OperationalStatusEvent> events, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        foreach (OperationalStatusEvent item in events)
        {
            token.ThrowIfCancellationRequested();
            yield return item;
        }
        token.ThrowIfCancellationRequested();
    }

    private async Task<ReadModelEntry<T>> ReadAsync<T>(SharedProjectionScope scope, long generation, string key,
        CancellationToken cancellationToken) where T : class
    {
        try { return await _coordinator.ReadGenerationAsync<T>(scope, generation, key, cancellationToken).ConfigureAwait(false); }
        catch (SharedProjectionReadUnavailableException exception) when (IsMissingValue(exception)
            && !key.Contains(":checkpoint:", StringComparison.Ordinal) && !key.Contains(":task-completion:", StringComparison.Ordinal))
        {
            return new(null, null);
        }
    }

    private static bool IsMissingValue(SharedProjectionReadUnavailableException exception)
        => exception.InnerException is InvalidOperationException
        { Message: "A selected copy-on-write value is missing." or "An inherited copy-on-write value is missing." };

    // A position's identity evidence must survive every view stamped from that original event.
    private static DateTimeOffset SourceTime(OperationalStatusEvent source, DateTimeOffset observed)
        => source.Event?.OccurredAt is { } occurred && occurred > observed ? occurred : observed;

    private bool Expired(DateTimeOffset observedAt) => _clock.UtcNow - observedAt >= OperationalStatusKeys.Retention;

    private static ReadModelBatchOperation Write<T>(string key, T value) where T : class
        => ReadModelBatchOperation.Write(key, value, ReadModelBatchConcurrency.LastWrite);

    private void AddRetained<T>(string key, T value, DateTimeOffset observedAt,
        List<ReadModelBatchOperation> operations) where T : class
    {
        DateTimeOffset deadline = observedAt + OperationalStatusKeys.Retention;
        if (deadline > _clock.UtcNow)
            operations.Add(ReadModelBatchOperation.WriteExpiring(key, value, ReadModelBatchConcurrency.LastWrite, deadline));
    }

    private async Task AddRebuildViewAsync<T>(SharedProjectionScope scope, long? priorGeneration, string key, T value,
        long position, string digest, DateTimeOffset observedAt, List<ReadModelBatchOperation> operations,
        CancellationToken cancellationToken) where T : class
    {
        if (observedAt + OperationalStatusKeys.Retention > _clock.UtcNow)
        {
            AddView(key, value, position, digest, observedAt, operations);
            return;
        }
        if (priorGeneration is not { } prior)
        {
            return;
        }
        // Under CopyOnWrite=true, omitting an expired key lets the replacement generation inherit
        // a physically live prior-generation row (such as a pre-patch restamped view). Explicitly
        // retire every expired view key that is still visible in the active generation.
        await RetireIfPresentAsync(scope, prior, key, operations, cancellationToken).ConfigureAwait(false);
        await RetireIfPresentAsync(scope, prior, OperationalStatusKeys.Evidence(key), operations, cancellationToken).ConfigureAwait(false);
        if (value is OperationalWorkspaceStatus or TaskStatusReadModelSnapshot)
        {
            await RetireIfPresentAsync(scope, prior, OperationalStatusKeys.Applicability(key), operations, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task RetireIfPresentAsync(SharedProjectionScope scope, long priorGeneration, string key,
        List<ReadModelBatchOperation> operations, CancellationToken cancellationToken)
    {
        if (await HasPriorValueAsync(scope, priorGeneration, key, cancellationToken).ConfigureAwait(false))
        {
            operations.Add(ReadModelBatchOperation.Delete(key, ReadModelBatchConcurrency.IdempotentAbsent));
        }
    }

    private async Task<bool> HasPriorValueAsync(SharedProjectionScope scope, long generation, string key,
        CancellationToken cancellationToken)
    {
        try
        {
            ReadModelEntry<System.Text.Json.Nodes.JsonNode> entry = await _coordinator.ReadGenerationJsonAsync(
                scope, generation, key, cancellationToken).ConfigureAwait(false);
            return entry.Value is not null || !string.IsNullOrEmpty(entry.ETag) || !string.IsNullOrEmpty(entry.PointerETag);
        }
        catch (SharedProjectionReadUnavailableException exception) when (IsMissingValue(exception))
        {
            return true;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    private void AddView<T>(string key, T value, long position, string digest, DateTimeOffset observedAt,
        List<ReadModelBatchOperation> operations) where T : class
    {
        OperationalStatusViewEvidence evidence = new(position, digest, OperationalStatusIntegrity.Digest(value));
        AddRetained(key, value, observedAt, operations);
        AddRetained(OperationalStatusKeys.Evidence(key), evidence, observedAt, operations);
        // Applicability is domain metadata written in the same SDK batch/generation. It expires
        // at the identical source deadline; it never extends C3 or replaces closure authority.
        if (value is OperationalWorkspaceStatus or TaskStatusReadModelSnapshot)
            AddRetained(OperationalStatusKeys.Applicability(key), OperationalStatusViewApplicability.Create(key, evidence), observedAt, operations);
    }
}
