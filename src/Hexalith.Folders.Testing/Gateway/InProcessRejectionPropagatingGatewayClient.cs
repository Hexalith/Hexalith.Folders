using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.Folders.Aggregates.Folder;

namespace Hexalith.Folders.Testing;

/// <summary>
/// Drives the test host's <c>/process</c> endpoint and propagates wire rejections through the
/// server's canonical mapper. This in-process boundary cannot prove real gateway admission,
/// actor persistence or deployed behavior. It echoes the submitted message ID and does not
/// model the production payload size limit.
/// </summary>
/// <param name="clientFactory">Creates an owned client per call.</param>
/// <param name="principalIdAccessor">Resolves the current principal per submission.</param>
/// <param name="map">The server's FolderCanonicalErrorMapper.ForDomain method.</param>
/// <param name="envelopeTenantTransform">Optional tenant override for negative tests.</param>
/// <param name="useMessageIdAsCausation">Forward the transport ID as causation for confidential commands.</param>
/// <param name="isolateCallback">Prevent the originating request context from flowing to the callback.</param>
/// <param name="observeAcceptedEvent">Optional observer for event leakage assertions.</param>
internal sealed class InProcessRejectionPropagatingGatewayClient(
    Func<HttpClient> clientFactory,
    Func<string?> principalIdAccessor,
    Func<FolderResultCode, (int StatusCode, string Category, bool Retryable, string ClientAction)> map,
    Func<string, string>? envelopeTenantTransform = null,
    bool useMessageIdAsCausation = false,
    bool isolateCallback = false,
    Action<DomainServiceWireEvent>? observeAcceptedEvent = null) : IEventStoreGatewayClient
{
    private static readonly JsonSerializerOptions WireOptions = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>Gets the target of the last submitted command.</summary>
    public string? LastAggregateId { get; private set; }

    /// <summary>Gets the number of <c>/process</c> round-trips performed (one per submitted command).</summary>
    public int ProcessCalls { get; private set; }

    /// <summary>Gets the framework-event count returned by the last <c>/process</c> round-trip.</summary>
    public int LastWireEventCount => LastWireEvents.Count;

    /// <summary>Gets the serialized events returned by the last <c>/process</c> round-trip.</summary>
    internal IReadOnlyList<DomainServiceWireEvent> LastWireEvents { get; private set; } = [];

    /// <summary>Gets the rejection code returned by the last <c>/process</c> round-trip.</summary>
    public FolderResultCode? LastWireRejectionCode { get; private set; }

    /// <summary>Gets whether the last process response carried a marked transport denial.</summary>
    public bool LastProcessReturnedMarkedDenial { get; private set; }

    /// <inheritdoc/>
    public async Task<SubmitCommandResponse> SubmitCommandAsync(
        SubmitCommandRequest request,
        CancellationToken cancellationToken = default)
    {
        string envelopeTenant = envelopeTenantTransform?.Invoke(request.Tenant) ?? request.Tenant;
        ProcessCalls++;
        LastAggregateId = request.AggregateId;
        LastWireEvents = [];
        LastWireRejectionCode = null;
        LastProcessReturnedMarkedDenial = false;
        using HttpClient client = clientFactory();
        // Without an admission store, use the opaque idempotency key as a stable execution ID.
        CommandEnvelope envelope = new(
            request.IdempotencyKey ?? request.MessageId,
            envelopeTenant,
            request.Domain,
            request.AggregateId,
            request.CommandType,
            JsonSerializer.SerializeToUtf8Bytes(request.Payload),
            request.CorrelationId ?? request.MessageId,
            CausationId: useMessageIdAsCausation ? request.MessageId : null,
            principalIdAccessor() ?? "actor-present",
            request.Extensions);

        using HttpResponseMessage response = await PostAsync(client, envelope, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            LastProcessReturnedMarkedDenial = response.StatusCode == HttpStatusCode.Forbidden
                && response.Headers.TryGetValues("X-Hexalith-Authorization-Denial", out var denialMarkers)
                && denialMarkers.SequenceEqual(["v1"], StringComparer.Ordinal);
            throw new EventStoreGatewayException((int)response.StatusCode, "Process failed", correlationId: request.CorrelationId);
        }

        DomainServiceWireResult? result;
        JsonElement? resultPayload = null;
        try
        {
            result = await response.Content.ReadFromJsonAsync<DomainServiceWireResult>(WireOptions, cancellationToken).ConfigureAwait(false);
            if (result is { IsRejection: false } && !string.IsNullOrWhiteSpace(result.ResultPayload))
            {
                resultPayload = JsonSerializer.Deserialize<JsonElement>(result.ResultPayload, WireOptions);
            }
        }
        catch (JsonException)
        {
            result = null;
        }

        LastWireEvents = result?.Events ?? [];
        if (result?.Events is null || result.IsRejection || LastWireEvents.Any(static item => item?.Payload is null))
        {
            FolderResultCode code = result is { IsRejection: true } && LastWireEvents is [{ } rejection]
                ? ParseRejectionCode(rejection.Payload)
                : FolderResultCode.MalformedEvidence;
            LastWireRejectionCode = code;
            var error = map(code);
            throw new EventStoreGatewayException(error.StatusCode, "Rejected",
                correlationId: request.CorrelationId ?? request.MessageId, reasonCode: error.Category);
        }

        foreach (DomainServiceWireEvent item in LastWireEvents)
        {
            observeAcceptedEvent?.Invoke(item);
        }

        return new SubmitCommandResponse(
            request.CorrelationId ?? request.MessageId,
            resultPayload,
            request.MessageId);
    }

    /// <inheritdoc/>
    public Task<EventStoreQueryResult> SubmitQueryAsync(
        SubmitQueryRequest request,
        string? ifNoneMatch = null,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <inheritdoc/>
    public Task<EventStoreQueryResult<T>> SubmitQueryAsync<T>(
        SubmitQueryRequest request,
        string? ifNoneMatch = null,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <inheritdoc/>
    public Task<StreamReadPage> ReadStreamAsync(
        StreamReadRequest request,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    private Task<HttpResponseMessage> PostAsync(HttpClient client, CommandEnvelope envelope, CancellationToken cancellationToken)
    {
        var request = new DomainServiceRequest(envelope, CurrentState: null);
        if (!isolateCallback)
        {
            return client.PostAsJsonAsync("/process", request, cancellationToken);
        }

        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(() => client.PostAsJsonAsync("/process", request, cancellationToken), cancellationToken);
        }
    }

    private FolderResultCode ParseRejectionCode(byte[]? payload)
    {
        if (payload is not { Length: > 0 })
        {
            return FolderResultCode.MalformedEvidence;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(payload, new JsonDocumentOptions { AllowDuplicateProperties = false });
            return ParseRejectionCode(document.RootElement);
        }
        catch (JsonException)
        {
            return FolderResultCode.MalformedEvidence;
        }
    }

    private FolderResultCode ParseRejectionCode(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return FolderResultCode.MalformedEvidence;
        }

        // Exactly one of the two accepted spellings must be present. Both absent is missing evidence;
        // both present is ambiguous evidence -- deliberately including the case where the two values
        // agree, because the boundary cannot tell an agreeing duplicate from a serializer defect.
        bool hasCamelCode = root.TryGetProperty("code", out JsonElement camelCode);
        bool hasPascalCode = root.TryGetProperty("Code", out JsonElement pascalCode);
        if (hasCamelCode == hasPascalCode)
        {
            return FolderResultCode.MalformedEvidence;
        }

        JsonElement codeElement = hasCamelCode ? camelCode : pascalCode;
        if (codeElement.ValueKind != JsonValueKind.String)
        {
            return FolderResultCode.MalformedEvidence;
        }

        // Exact ordinal name match. With ignoreCase: false, Enum.TryParse already rejects wrong casing,
        // but it still accepts numeric strings, surrounding whitespace, and comma-separated member lists.
        // Enum.IsDefined rejects undefined ordinals such as "999"; the ordinal ToString() comparison
        // rejects the remainder, including an alias name that is not the canonical name for its value.
        string? code = codeElement.GetString();
        if (code is null
            || !Enum.TryParse(code, ignoreCase: false, out FolderResultCode resultCode)
            || !Enum.IsDefined(resultCode)
            || !string.Equals(code, resultCode.ToString(), StringComparison.Ordinal))
        {
            return FolderResultCode.MalformedEvidence;
        }

        // A success code is not rejection evidence. Ask the canonical mapper which codes are successes
        // rather than restating its membership here, so a newly added success code cannot drift between
        // this boundary and the production mapper.
        return string.Equals(map(resultCode).Category, "success", StringComparison.Ordinal)
            ? FolderResultCode.MalformedEvidence
            : resultCode;
    }
}
