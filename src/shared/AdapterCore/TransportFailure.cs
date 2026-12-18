using System.Net;
using System.Net.Http.Headers;

using Hexalith.Folders.Client;
using Hexalith.Folders.Client.Generated;

namespace Hexalith.Folders.AdapterCore;

/// <summary>Safe transport outcomes shared by the compatibility adapters.</summary>
/// <param name="Category">Closed category used for exit-code and failure-kind projection.</param>
/// <param name="Code">Canonical reason code.</param>
/// <param name="Message">Content-free description.</param>
/// <param name="Retryable">Whether the caller may retry.</param>
/// <param name="ClientAction">Recommended action.</param>
/// <param name="RetryAfterSeconds">Validated server delay, if supplied.</param>
internal sealed record TransportFailure(
    CanonicalErrorCategory Category,
    string Code,
    string Message,
    bool Retryable,
    string ClientAction,
    int? RetryAfterSeconds = null)
{
    /// <summary>Maps transport failures without ever printing a response body or an exception message.</summary>
    internal static TransportFailure? Project(Exception exception, bool mutation, CancellationToken caller)
        => exception switch
        {
            FoldersTransportLimitException { IsRequest: true } => InputLimit(),
            FoldersTransportLimitException when mutation => UnknownOutcome(),
            FoldersTransportLimitException => new(CanonicalErrorCategory.Response_limit_exceeded, "response_limit_exceeded",
                "The response exceeded the permitted maximum.", false, "revise_request"),
            HexalithFoldersApiException { StatusCode: 429, ProblemDetails: null } api => RateLimited(RetryDelay(api)),
            HexalithFoldersApiException { StatusCode: 413, ProblemDetails: null } => InputLimit(),
            HexalithFoldersApiException { StatusCode: 408 } when mutation => UnknownOutcome(),
            HexalithFoldersApiException { StatusCode: 408, ProblemDetails: null } => Timeout(),
            HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => RateLimited(null),
            OperationCanceledException when mutation && AdapterInvocation.DispatchStarted => UnknownOutcome(),
            OperationCanceledException when caller.IsCancellationRequested => new(CanonicalErrorCategory.Query_timeout,
                "query_timeout", "The operation was canceled.", false, "do_not_retry"),
            InputTimeoutException => Timeout(),
            OperationCanceledException or TimeoutException or HttpRequestException or IOException when mutation => UnknownOutcome(),
            OperationCanceledException or TimeoutException => Timeout(),
            HttpRequestException or IOException => new(CanonicalErrorCategory.Provider_unavailable,
                "provider_unavailable", "The service could not be reached.", true, "retry"),
            _ => null,
        };

    private static TransportFailure InputLimit()
        => new(CanonicalErrorCategory.Input_limit_exceeded, "c4_input_limit_exceeded",
            "The request exceeded the permitted maximum.", false, "revise_request");

    private static TransportFailure UnknownOutcome()
        => new(CanonicalErrorCategory.Unknown_provider_outcome, "unknown_provider_outcome",
            "The operation outcome is unknown.", false, "wait_for_reconciliation");

    private static TransportFailure Timeout()
        => new(CanonicalErrorCategory.Query_timeout, "query_timeout", "The operation timed out.", true, "revise_request");

    private static TransportFailure RateLimited(int? seconds)
        => new(CanonicalErrorCategory.Provider_rate_limited, "provider_rate_limited",
            "The request rate limit was reached.", true, "retry", seconds);

    /// <summary>Extracts a validated Retry-After value without exposing raw response headers.</summary>
    internal static int? RetryDelay(HexalithFoldersApiException exception)
    {
        if (exception.StatusCode != 429)
        {
            return null;
        }

        string? value = exception.Headers?.FirstOrDefault(pair =>
            pair.Key.Equals("Retry-After", StringComparison.OrdinalIgnoreCase)).Value?.FirstOrDefault();
        if (!RetryConditionHeaderValue.TryParse(value, out RetryConditionHeaderValue? header))
        {
            return null;
        }

        TimeSpan delay = header.Delta ?? (header.Date!.Value - DateTimeOffset.UtcNow);
        return (int)Math.Clamp(Math.Ceiling(delay.TotalSeconds), 0, int.MaxValue);
    }
}
