using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.EventStore.Client.Attributes;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.DomainService;
using Hexalith.Folders.Projections.OperationalStatus;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hexalith.Folders.Server;

/// <summary>Named SDK operational projection with side-effect-free complete-prefix rebuild planning.</summary>
[EventStoreDomain("folders")]
public sealed class OperationalStatusProjectionHandler(OperationalStatusProjectionWriter writer,
    IHttpContextAccessor? requests = null)
    : IAsyncDomainSharedProjectionStreamingRebuildHandler
{
    private static readonly DiagnosticListener _foldDiagnostics = new("Hexalith.Folders.OperationalStatus");
    private static readonly object DispatchTargetKey = new();
    private static readonly object TrackedDeliveriesKey = new();

    /// <inheritdoc/>
    public string Domain => FoldersServerModule.DomainName;
    /// <inheritdoc/>
    public string ProjectionType => OperationalStatusKeys.ProjectionType;
    /// <inheritdoc/>
    public DomainProjectionRebuildSemantics RebuildSemantics => DomainProjectionRebuildSemantics.FullReplay;
    /// <inheritdoc/>
    public async Task<DomainProjectionHandlerResult> ProjectAsync(ProjectionRequest request, string dispatchId,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (OrganizationAclOperationalSource.IsCompletePrefix(request))
            {
                cancellationToken.ThrowIfCancellationRequested();
                return DomainProjectionHandlerResult.Completed();
            }
            OperationalStatusEvent[] events = Read(request, cancellationToken);
            var result = await writer.ApplyAsync(request.TenantId, request.AggregateId, dispatchId,
                events, cancellationToken).ConfigureAwait(false);
            return ReadModelBatchProjectionResultMapper.Map(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationalStatusUnavailableException)
        {
            return DomainProjectionHandlerResult.Indeterminate("operational_store_unavailable");
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException or System.Text.Json.JsonException or Hexalith.EventStore.Client.Events.EventPayloadEvolutionException)
        {
            return DomainProjectionHandlerResult.Failed("operational_source_invalid");
        }
        catch (Exception)
        {
            return DomainProjectionHandlerResult.Retryable("operational_store_unavailable");
        }
    }
    /// <inheritdoc/>
    public async Task<DomainProjectionRebuildPlan> PrepareRebuildAsync(ProjectionRequest request, string operationId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        cancellationToken.ThrowIfCancellationRequested();
        if (OrganizationAclOperationalSource.IsCompletePrefix(request, requireCompletePrefix: true))
            throw new InvalidOperationException("Organization ACL source has no Folder operations; use bounded shared partition transport.");
        OperationalStatusEvent[] events = Read(request, cancellationToken);
        // The SDK verifies original global positions against the sealed capture before invoking us.
        // Domain folding verifies the contiguous 1..N owner prefix, independently of later appends.
        long capturedSequence = events.LongLength;
        return new(OperationalStatusKeys.StoreName, await writer.PrepareRebuildAsync(request.TenantId,
            request.AggregateId, events, capturedSequence, cancellationToken).ConfigureAwait(false));
    }
    /// <inheritdoc/>
    public string RebuildStoreName => OperationalStatusKeys.StoreName;
    /// <inheritdoc/>
    public bool EpochEnabled => true;
    /// <inheritdoc/>
    public string OrdinaryWriterId => OperationalStatusGeneration.WriterId;

    /// <inheritdoc/>
    public string SourceStreamKey(string tenantId, string aggregateId)
    {
        // Named epoch dispatch bypasses ProjectAsync. Record the validated folder target
        // after native-source admission so the /project/v2 response observer only inspects
        // the selected generation when the SDK reports Completed or AlreadyCompleted.
        if (requests?.HttpContext is { } context
            && context.GetEndpoint() is Microsoft.AspNetCore.Routing.RouteEndpoint endpoint
            && endpoint.RoutePattern.RawText == "/project/v2"
            && Aggregates.Folder.FolderStreamName.TryCreate(tenantId, aggregateId, out _, out _))
        {
            context.Items.TryAdd(DispatchTargetKey, (tenantId, aggregateId));
        }

        return aggregateId;
    }

    /// <summary>Observes the actual /project/v2 outcome before writing the response to the caller.</summary>
    /// <param name="context">The authorized named-projection request.</param>
    /// <param name="next">The SDK endpoint delegate.</param>
    /// <returns>The completed response pipeline task.</returns>
    internal static async Task ObserveDispatchAsync(HttpContext context, RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        Stream originalBody = context.Response.Body;
        using MemoryStream buffer = new();
        context.Response.Body = buffer;
        bool completed = false;
        try
        {
            await next(context).ConfigureAwait(false);
            completed = true;
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        if (completed
            && context.Items.TryGetValue(DispatchTargetKey, out object? targetObject)
            && targetObject is (string tenantId, string folderId)
            && context.RequestServices.GetService<OperationalStatusProjectionWriter>() is { } writer)
        {
            ProjectionDispatchStatus? status = TryReadOutcomeStatus(context, buffer);
            if (status is ProjectionDispatchStatus.Completed or ProjectionDispatchStatus.AlreadyCompleted)
            {
                try
                {
                    await writer.ObserveSelectedCheckpointAsync(
                        tenantId,
                        folderId,
                        context.RequestAborted,
                        alreadyVisible: status == ProjectionDispatchStatus.AlreadyCompleted).ConfigureAwait(false);
                }
                finally
                {
                    // Safe no-op if Confirm already removed tracked entries; prevents permanent _pending leaks
                    // when readback returns early due to IsStale, IsDegraded, timeout, or transient store errors.
                    AbandonTrackedDeliveries(context, writer, tenantId, folderId);
                }
            }
            else if (status == ProjectionDispatchStatus.Failed || context.Response.StatusCode != StatusCodes.Status200OK)
            {
                AbandonTrackedDeliveries(context, writer, tenantId, folderId);
            }
        }

        if (buffer.Length > 0)
        {
            buffer.Position = 0;
            await buffer.CopyToAsync(originalBody, context.RequestAborted).ConfigureAwait(false);
        }
    }

    private static ProjectionDispatchStatus? TryReadOutcomeStatus(HttpContext context, MemoryStream buffer)
    {
        if (context.Response.StatusCode != StatusCodes.Status200OK || buffer.Length == 0)
        {
            return null;
        }

        try
        {
            buffer.Position = 0;
            JsonSerializerOptions serializerOptions = context.RequestServices
                .GetService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>()?.Value.SerializerOptions
                ?? JsonSerializerOptions.Web;
            ProjectionDispatchResponse? response = JsonSerializer.Deserialize<ProjectionDispatchResponse>(buffer, serializerOptions);
            return response?.Outcomes?.FirstOrDefault(static item =>
                string.Equals(item.ProjectionType, OperationalStatusKeys.ProjectionType, StringComparison.Ordinal))?.Status;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void AbandonTrackedDeliveries(
        HttpContext context,
        OperationalStatusProjectionWriter writer,
        string tenantId,
        string folderId)
    {
        if (context.Items.TryGetValue(TrackedDeliveriesKey, out object? trackedObject)
            && trackedObject is List<long> sequences)
        {
            foreach (long sequence in sequences)
            {
                writer.AbandonDelivery(tenantId, folderId, sequence);
            }
        }
    }

    /// <inheritdoc/>
    public SharedProjectionScope CreateScope(string tenantId) => OperationalStatusGeneration.Scope(tenantId);
    /// <inheritdoc/>
    public async Task<IReadOnlyList<ReadModelBatchOperation>> FoldCatchUpAsync(SharedProjectionDelivery delivery,
        long generation, SharedProjectionEpochCoordinator coordinator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        if (_foldDiagnostics.IsEnabled("FoldCatchUp"))
            _foldDiagnostics.Write("FoldCatchUp", new KeyValuePair<string, long>(delivery.SourceStream, delivery.EnvelopePosition));
        ProjectionRequest request = JsonSerializer.Deserialize<ProjectionRequest>(delivery.CanonicalPayload, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("Operational delivery is unreadable.");
        if (request.Domain != "folders"
            || string.IsNullOrWhiteSpace(request.TenantId)
            || request.AggregateId != delivery.SourceStream
            || request.Events is not { Length: 1 }
            || request.Events[0] is not { } dto)
            throw new InvalidOperationException("Operational delivery scope conflicts.");
        if (OrganizationAclOperationalSource.IsCompletePrefix(request))
        {
            if (dto.GlobalPosition <= 0 || delivery.EnvelopePosition <= 0
                || dto.GlobalPosition != delivery.EnvelopePosition
                || dto.SequenceNumber != delivery.OwnerSequenceNumber)
                throw new InvalidOperationException("Organization ACL delivery position differs from its source.");
            cancellationToken.ThrowIfCancellationRequested();
            return [];
        }
        bool trackedCurrentTarget = false;
        if (requests?.HttpContext is { } context
            && context.Items.TryGetValue(DispatchTargetKey, out object? targetObject)
            && targetObject is (string targetTenant, string targetFolder)
            && string.Equals(request.TenantId, targetTenant, StringComparison.Ordinal)
            && string.Equals(request.AggregateId, targetFolder, StringComparison.Ordinal)
            && dto.SequenceNumber > 0)
        {
            writer.TrackDelivery(request.TenantId, request.AggregateId, dto.SequenceNumber, dto.Timestamp);
            if (!context.Items.TryGetValue(TrackedDeliveriesKey, out object? listObject) || listObject is not List<long> tracked)
            {
                tracked = [];
                context.Items[TrackedDeliveriesKey] = tracked;
            }

            tracked.Add(dto.SequenceNumber);
            trackedCurrentTarget = true;
        }

        try
        {
            return await writer.FoldCatchUpAsync(delivery, generation, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (trackedCurrentTarget
            && failure is InvalidOperationException or ArgumentException or JsonException
                or Hexalith.EventStore.Client.Events.EventPayloadEvolutionException)
        {
            writer.AbandonDelivery(request.TenantId, request.AggregateId, dto.SequenceNumber);
            throw;
        }
    }
    /// <inheritdoc/>
    public Task<DomainSharedProjectionRebuildCandidate> CreateEmptyCandidateAsync(
        DomainSharedProjectionRebuildIdentity identity, CancellationToken cancellationToken)
        => Task.FromResult(new DomainSharedProjectionRebuildCandidate("{}"u8));
    /// <inheritdoc/>
    public Task<DomainSharedProjectionRebuildCandidate> AccumulateAsync(DomainSharedProjectionRebuildIdentity identity,
        DomainSharedProjectionRebuildCandidate candidate, ProjectionRequest aggregateHistory, CancellationToken cancellationToken)
        => throw new InvalidOperationException("Operational rebuild requires the SDK bounded partition transport.");
    /// <inheritdoc/>
    public Task<DomainProjectionRebuildPlan> FinalizeAsync(DomainSharedProjectionRebuildIdentity identity,
        DomainSharedProjectionRebuildCandidate candidate, CancellationToken cancellationToken)
        => throw new InvalidOperationException("Operational rebuild requires the SDK bounded streaming transport.");
    /// <inheritdoc/>
    public Task<ReadOnlyMemory<byte>> PreparePartitionAsync(DomainSharedProjectionRebuildIdentity identity,
        ProjectionRequest aggregateHistory, CancellationToken cancellationToken)
        => throw new InvalidOperationException("Operational owner histories require bounded chunks.");
    /// <inheritdoc/>
    public async Task<IReadOnlyList<ReadOnlyMemory<byte>>> PreparePartitionChunksAsync(DomainSharedProjectionRebuildIdentity identity,
        ProjectionRequest aggregateHistory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(aggregateHistory);
        if (aggregateHistory.TenantId != identity.TenantId || aggregateHistory.Domain != Domain)
            throw new InvalidOperationException("Operational rebuild partition scope conflicts.");
        if (OrganizationAclOperationalSource.IsCompletePrefix(aggregateHistory, requireCompletePrefix: true))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return [JsonSerializer.SerializeToUtf8Bytes(Array.Empty<SharedProjectionMutation>())];
        }
        var plan = await PrepareRebuildAsync(aggregateHistory, identity.OperationId, cancellationToken).ConfigureAwait(false);
        List<ReadOnlyMemory<byte>> chunks = [];
        List<SharedProjectionMutation> page = [];
        int bytes = 0;
        foreach (ReadModelBatchOperation operation in plan.Operations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SharedProjectionMutation mutation = SharedProjectionMutation.FromOperation(operation);
            int size = JsonSerializer.SerializeToUtf8Bytes(mutation).Length;
            cancellationToken.ThrowIfCancellationRequested();
            if (page.Count > 0 && (page.Count == 16 || bytes + size > 32 * 1024))
            {
                chunks.Add(JsonSerializer.SerializeToUtf8Bytes(page));
                page.Clear();
                bytes = 0;
            }
            page.Add(mutation);
            bytes += size;
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (page.Count > 0) chunks.Add(JsonSerializer.SerializeToUtf8Bytes(page));
        cancellationToken.ThrowIfCancellationRequested();
        return chunks;
    }
    /// <inheritdoc/>
    public Task<DomainProjectionRebuildPlan> FinalizePartitionsAsync(DomainSharedProjectionRebuildIdentity identity,
        IReadOnlyList<DomainSharedProjectionRebuildPartition> partitions, CancellationToken cancellationToken)
        => throw new InvalidOperationException("Operational partitions require SDK final-operation streaming.");
    /// <inheritdoc/>
    public async IAsyncEnumerable<ReadModelBatchOperation> StreamFinalizedOperationsAsync(
        DomainSharedProjectionRebuildIdentity identity, IDomainSharedProjectionPartitionCursor partitions,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(partitions);
        await foreach (var partition in partitions.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            SharedProjectionMutation[] operations = JsonSerializer.Deserialize<SharedProjectionMutation[]>(partition.State.Span)
                ?? throw new InvalidOperationException("Operational rebuild partition is unreadable.");
            foreach (SharedProjectionMutation operation in operations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (operation is null || string.IsNullOrWhiteSpace(operation.Key))
                    throw new InvalidOperationException("Operational rebuild operation is unreadable.");
                if (operation.Kind == ReadModelBatchOperationKind.Delete)
                {
                    if (operation.CanonicalValue is not { Length: 0 }
                        || !string.IsNullOrEmpty(operation.ValueTypeName)
                        || operation.ExpiresAtUtc is not null
                        || operation.TimeToLive is not null
                        || !IsRetirableViewKey(operation.Key))
                        throw new InvalidOperationException("Unexpected operational rebuild delete metadata.");
                    yield return ReadModelBatchOperation.Delete(operation.Key, ReadModelBatchConcurrency.IdempotentAbsent);
                    continue;
                }
                if (operation.Kind != ReadModelBatchOperationKind.Write)
                    throw new InvalidOperationException("Unexpected operational rebuild operation.");
                if (operation.CanonicalValue is null)
                    throw new InvalidOperationException("Operational rebuild write payload is missing.");
                JsonObject value = JsonNode.Parse(operation.CanonicalValue)!.AsObject();
                if (operation.ExpiresAtUtc is { } deadline)
                {
                    if (operation.TimeToLive is not null)
                        throw new InvalidOperationException("Operational rebuild retention modes cannot be combined.");
                    yield return ReadModelBatchOperation.WriteExpiring(operation.Key, value,
                        ReadModelBatchConcurrency.LastWrite, deadline);
                }
                else
                {
                    yield return ReadModelBatchOperation.Write(operation.Key, value,
                        ReadModelBatchConcurrency.LastWrite, operation.TimeToLive);
                }
            }
        }
    }
    private static bool IsRetirableViewKey(string key)
        => key.StartsWith("projection:folders:operational-status:lifecycle:", StringComparison.Ordinal)
            || key.StartsWith("projection:folders:operational-status:workspace:", StringComparison.Ordinal)
            || key.StartsWith("projection:folders:operational-status:task:", StringComparison.Ordinal)
            || key.StartsWith("projection:folders:operational-status:evidence:", StringComparison.Ordinal)
            || key.StartsWith("projection:folders:operational-status:applicability:", StringComparison.Ordinal);

    private static OperationalStatusEvent[] Read(ProjectionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Domain != FoldersServerModule.DomainName || request.Events is null || request.Events.Length == 0)
            throw new InvalidOperationException("Invalid operational projection input.");
        return request.Events.Select(item =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            OperationalStatusEvent parsed = OperationalStatusEventReader.ReadEffective(item);
            if (parsed.Event is null
                && FoldersRejectionSource.ReadOwner(item.Payload, request.TenantId, request.AggregateId,
                    item.CorrelationId) != FoldersSourceOwnerKind.Folder)
                throw new InvalidOperationException("Non-Folder rejection targets a folder operational source.");
            return parsed;
        }).ToArray();
    }
}
