using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapr.Client;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.EventStore.DomainService.Content;
using Hexalith.EventStore.Client.Tests.Projections;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Queries.FileContext;
using Hexalith.Folders.Server.Content;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using JsonSerializer = System.Text.Json.JsonSerializer;
using Shouldly;
using Xunit;
using PathMetadata = Hexalith.Folders.Aggregates.Folder.PathMetadata;

namespace Hexalith.Folders.Server.Tests;

internal sealed class WorkspaceContentProductionGateway : IEventStoreGatewayClient
{
    internal readonly List<IFolderEvent> Events = []; internal int Submissions;
    internal readonly Dictionary<string, CommandStatusQueryResponse> Statuses = new(StringComparer.Ordinal);
    internal SubmitCommandRequest? LastSubmission;
    internal EventStoreGatewayException? SubmissionFailure;
    internal readonly List<StreamReadEvent> RetainedRejections = [];
    internal int EventPageReads;
    internal Func<StreamReadPage, StreamReadPage>? ObserveHead;
    public Task<SubmitCommandResponse> SubmitCommandAsync(SubmitCommandRequest request, CancellationToken cancellationToken = default)
    {
        Submissions++;
        LastSubmission = request;
        if (SubmissionFailure is not null) throw SubmissionFailure;
        if (request.CommandType == FoldersServerModule.AuthorizeContentErasureCommandType)
            Events.Add(new WorkspaceContentErasureAuthorized("tenant-a", "tenant-a", "folder-a", "workspace-a",
                request.Payload.GetProperty("receiptId").GetString()!, request.Payload.GetProperty("expectedGeneration").GetInt64(), "user-a",
                request.CorrelationId!, request.Extensions!["taskId"], request.MessageId, "erasure-fp", DateTimeOffset.UtcNow));
        return Task.FromResult(new SubmitCommandResponse(request.CorrelationId!, JsonSerializer.SerializeToElement(new { status = "accepted", idempotentReplay = true })));
    }
    public Task<CommandStatusQueryResponse?> GetCommandStatusAsync(string messageId, CancellationToken cancellationToken = default)
        => Task.FromResult(Statuses.GetValueOrDefault(messageId));
    public Task<EventStoreQueryResult> SubmitQueryAsync(SubmitQueryRequest request, string? ifNoneMatch = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<EventStoreQueryResult<T>> SubmitQueryAsync<T>(SubmitQueryRequest request, string? ifNoneMatch = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<StreamReadPage> ReadStreamAsync(StreamReadRequest request, CancellationToken cancellationToken = default)
    {
        long head = Events.Count + RetainedRejections.Count;
        long effectiveTo = request.ToSequence ?? head;
        List<StreamReadEvent> selected = [];
        if (effectiveTo > request.FromSequence)
        {
            int startIndex = (int)Math.Min(request.FromSequence, Events.Count);
            int endIndex = (int)Math.Min(effectiveTo, Events.Count);
            for (int index = startIndex; index < endIndex && selected.Count < request.PageSize; index++)
            {
                IFolderEvent item = Events[index];
                selected.Add(new StreamReadEvent(index + 1, item.GetType().FullName!,
                    JsonSerializer.SerializeToUtf8Bytes(item, item.GetType()), "json", 1,
                    item.IdempotencyKey, item.CorrelationId, item.IdempotencyKey, item.OccurredAt, "user-a"));
            }

            foreach (StreamReadEvent rejection in RetainedRejections)
            {
                if (selected.Count >= request.PageSize)
                {
                    break;
                }

                if (rejection.SequenceNumber > request.FromSequence && rejection.SequenceNumber <= effectiveTo)
                {
                    selected.Add(rejection);
                }
            }
        }

        StreamReadEvent[] events = selected.ToArray();
        long? lastSequence = events.Length == 0 ? null : events[^1].SequenceNumber;
        bool isTruncated = lastSequence is not null && lastSequence.Value < effectiveTo && lastSequence.Value < head;
        var page = new StreamReadPage(request.Tenant, request.Domain, request.AggregateId, events,
            new(request.FromSequence, request.ToSequence, lastSequence, head, events.Length, isTruncated, null));
        if (request.ToSequence != 0) EventPageReads++;
        else if (ObserveHead is { } observe) page = observe(page);
        return Task.FromResult(page);
    }
}
