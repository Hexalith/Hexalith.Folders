namespace Hexalith.Folders.Client;

/// <summary>Indicates that a request or response exceeded the transport's byte budget.</summary>
/// <param name="isRequest">Whether the failure occurred before request dispatch.</param>
public sealed class FoldersTransportLimitException(bool isRequest)
    : HttpRequestException(HttpRequestError.ConfigurationLimitExceeded, "The transport byte limit was exceeded.")
{
    /// <summary>Gets whether the request was rejected locally before dispatch.</summary>
    public bool IsRequest { get; } = isRequest;
}
