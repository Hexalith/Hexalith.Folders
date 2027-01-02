using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Streams;

namespace Hexalith.Folders.Testing;

/// <summary>
/// Records request shape and order only. Responses and failures are scripted to exercise endpoint
/// translation. This double never runs admission, the domain processor or persistence and cannot
/// establish command acceptance, rejection or deployment behavior.
/// </summary>
internal sealed class RecordingEventStoreGatewayClient : IEventStoreGatewayClient
{
    private readonly List<SubmitCommandRequest> _requests = [];

    /// <summary>Gets or sets an optional delegate gateway used when reusing a shared test host.</summary>
    public RecordingEventStoreGatewayClient? Delegate { get; set; }

    /// <summary>Gets the original submissions, including attempts that failed.</summary>
    public IReadOnlyList<SubmitCommandRequest> Requests => _requests;

    /// <summary>Gets or sets the reply for the current transport scenario.</summary>
    public SubmitCommandResponse? Response { get; set; }

    /// <summary>Gets an optional request-dependent reply.</summary>
    public Func<SubmitCommandRequest, SubmitCommandResponse>? ResponseFactory { get; init; }

    /// <summary>Gets the scripted transport failure, which takes precedence over replies.</summary>
    public Exception? Exception { get; init; }

    /// <inheritdoc/>
    public Task<SubmitCommandResponse> SubmitCommandAsync(
        SubmitCommandRequest request,
        CancellationToken cancellationToken = default)
    {
        if (Delegate is not null)
        {
            return Delegate.SubmitCommandAsync(request, cancellationToken);
        }

        _requests.Add(request);
        return Exception is null
            ? Task.FromResult(ResponseFactory?.Invoke(request) ?? Response ?? new SubmitCommandResponse(request.CorrelationId ?? request.MessageId))
            : Task.FromException<SubmitCommandResponse>(Exception);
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
}
