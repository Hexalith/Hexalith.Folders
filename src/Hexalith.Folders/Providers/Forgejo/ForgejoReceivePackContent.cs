using System.Net;

namespace Hexalith.Folders.Providers.Forgejo;

/// <summary>Claims dispatch only as the pinned TLS connection starts serializing receive-pack.</summary>
internal sealed class ForgejoReceivePackContent(MemoryStream body, Action claimDispatch) : HttpContent
{
    private int _serializationStarted;

    protected override bool TryComputeLength(out long length)
    {
        length = body.Length;
        return true;
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        => SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        // Prevent even a transport-level attempt to serialize this mutation twice.
        if (Interlocked.Exchange(ref _serializationStarted, 1) != 0)
        {
            throw new IOException("Receive-pack cannot be replayed.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        claimDispatch();
        return body.CopyToAsync(stream, cancellationToken);
    }
}
