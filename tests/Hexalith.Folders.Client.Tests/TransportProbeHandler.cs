namespace Hexalith.Folders.Client.Tests;

/// <summary>Counts dispatches and supplies deterministic content without a socket.</summary>
/// <param name="responseBytes">Number of bytes returned by each request.</param>
/// <param name="unknownLength">Whether to return a non-seekable <see cref="StreamContent"/> without a Content-Length header.</param>
internal sealed class TransportProbeHandler(int responseBytes, bool unknownLength = false) : HttpMessageHandler
{
    /// <summary>Gets the number of HTTP attempts.</summary>
    internal int Calls { get; private set; }

    /// <summary>Gets the <c>Content-Length</c> header value present when the response content was created.</summary>
    internal long? CreatedContentLength { get; private set; }

    /// <summary>Gets the byte count of the most recently dispatched request body, when present.</summary>
    internal int? LastRequestBytes { get; private set; }

    /// <inheritdoc/>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        if (request.Content is not null)
        {
            byte[] requestBytes = await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            LastRequestBytes = requestBytes.Length;
        }

        HttpContent content = unknownLength
            ? new StreamContent(new NonSeekableZeroStream(responseBytes))
            : new ByteArrayContent(new byte[responseBytes]);
        CreatedContentLength = content.Headers.ContentLength;
        return new HttpResponseMessage
        {
            Content = content,
        };
    }

    private sealed class NonSeekableZeroStream(int remaining) : Stream
    {
        private int _remaining = remaining;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            int toRead = Math.Min(count, _remaining);
            if (toRead > 0)
            {
                Array.Clear(buffer, offset, toRead);
                _remaining -= toRead;
            }

            return toRead;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int toRead = Math.Min(buffer.Length, _remaining);
            if (toRead > 0)
            {
                buffer.Span[..toRead].Clear();
                _remaining -= toRead;
            }

            return ValueTask.FromResult(toRead);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
