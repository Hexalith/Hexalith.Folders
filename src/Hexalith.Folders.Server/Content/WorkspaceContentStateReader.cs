using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Handlers;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.EventStore.DomainService.Content;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;

namespace Hexalith.Folders.Server.Content;

/// <summary>Uses admitted actor state during commands and authenticated retained streams during reads/recovery.</summary>
internal sealed class WorkspaceContentStateReader(IFolderRepository repository, IEventStoreGatewayClient gateway,
    FolderEventReplay replay, TimeProvider clock)
{
    internal async Task<bool> MatchesHeadAsync(ContentScope scope, long head, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (repository is ActorFoldedFolderRepository actor && actor.TryRead(scope.TenantId, scope.AggregateId, out _, out var raw))
            return (DomainStateReplay.SnapshotAware(raw)?.CurrentSequence ?? 0) == head;

        var request = new StreamReadRequest(scope.TenantId, scope.Domain, scope.AggregateId, ToSequence: 0, PageSize: 1);
        StreamReadPage page = await gateway.ReadStreamAsync(request, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        StreamReadPageValidator.ValidateAndGetNextSequence(request, page);
        return page.Events.Count == 0 && !page.Metadata.IsTruncated && page.Metadata.LatestSequence == head;
    }

    internal async Task<WorkspaceContentState> ReadAsync(ContentScope scope, CancellationToken token, ContentReceipt? dispositionReceipt = null)
    {
        if (repository is ActorFoldedFolderRepository actor && actor.TryRead(scope.TenantId, scope.AggregateId, out var state, out var raw))
        {
            if (dispositionReceipt is not null) throw new ContentUnavailableException();
            DomainServiceCurrentState? source = DomainStateReplay.SnapshotAware(raw);
            return new(state!, source?.CurrentSequence ?? 0, (source?.Events ?? []).Select(item => new StreamReadEvent(
                item.Metadata.SequenceNumber, item.Metadata.EventTypeName, item.Payload, item.Metadata.SerializationFormat,
                item.Metadata.MetadataVersion, item.Metadata.MessageId, item.Metadata.CorrelationId, item.Metadata.CausationId,
                item.Metadata.Timestamp, item.Metadata.UserId)
            { PayloadVersion = item.Metadata.PayloadVersion }).ToArray(), true);
        }
        var result = await new AuthoritativeEventStreamReader(gateway, clock, TimeSpan.FromSeconds(2))
            .ReadAsync(new AggregateIdentity(scope.TenantId, scope.Domain, scope.AggregateId), token).ConfigureAwait(false);
        var stream = result.Stream ?? throw new ContentUnavailableException();
        // The previous stored epoch was a nonnegative stream head. A separate
        // range makes every pre-migration cleanup epoch take fresh eligibility proof.
        long generation = long.MinValue;
        void ObserveDisposition(FolderState before, FolderState after)
        {
            if (WorkspaceContentErasure.DispositionChanged(before, after, scope, dispositionReceipt!))
                generation = checked(generation + 1);
        }
        var folded = FoldCommittedStream(replay, stream, scope.TenantId, scope.Domain, scope.AggregateId,
            dispositionReceipt is null ? null : ObserveDisposition);
        return new(folded, stream.Head, stream.Events, false, dispositionReceipt is null ? null : generation);
    }

    internal static FolderState FoldCommittedStream(FolderEventReplay replay, AuthoritativeEventStream stream,
        string tenantId, string domain, string folderId, Action<FolderState, FolderState>? observe = null)
    {
        EventEnvelope[] events = stream.Events.Select(item => new EventEnvelope(new EventMetadata(item.MessageId,
            folderId, "folder", tenantId, domain, item.SequenceNumber, item.GlobalPosition, item.Timestamp,
            item.CorrelationId ?? "source", item.CausationId ?? "source", item.UserId ?? "source", "source", item.EventTypeName,
            item.MetadataVersion, item.SerializationFormat)
        { PayloadVersion = item.PayloadVersion }, item.Payload, null)).ToArray();
        return replay.FoldFolder(new DomainServiceCurrentState(null, events, 0, stream.Head), tenantId, folderId, observe);
    }
}
