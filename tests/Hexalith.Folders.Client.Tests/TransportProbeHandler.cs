namespace Hexalith.Folders.Client.Tests;

/// <summary>Counts dispatches and supplies deterministic content without a socket.</summary>
/// <param name="responseBytes">Number of bytes returned by each request.</param>
internal sealed class TransportProbeHandler(int responseBytes) : HttpMessageHandler
{
    /// <summary>Gets the number of HTTP attempts.</summary>
    internal int Calls { get; private set; }

    /// <inheritdoc/>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(new HttpResponseMessage
        {
            Content = new ByteArrayContent(new byte[responseBytes]),
        });
    }
}
