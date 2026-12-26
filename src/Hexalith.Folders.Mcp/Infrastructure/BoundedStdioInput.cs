using Hexalith.Folders.Client.Convenience;

namespace Hexalith.Folders.Mcp.Infrastructure;

/// <summary>Limits each newline-framed JSON-RPC message before the MCP transport constructs a string.</summary>
/// <param name="input">Standard input. The host retains ownership of the stream.</param>
internal sealed class BoundedStdioInput(Stream input) : Stream
{
    private int _lineBytes;

    /// <summary>Gets whether the frame was rejected before dispatch.</summary>
    internal bool LimitExceeded { get; private set; }

    /// <inheritdoc/>
    public override bool CanRead => true;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void Flush() { }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count)
        => Validate(buffer.AsSpan(offset, input.Read(buffer, offset, count)));

    /// <inheritdoc/>
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    /// <inheritdoc/>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValueTask<int> pending = input.ReadAsync(buffer, cancellationToken);
        int count = pending.IsCompletedSuccessfully
            ? pending.Result
            : await pending.AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
        return Validate(buffer.Span[..count]);
    }

    private int Validate(ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes)
        {
            if (value is (byte)'\n' or (byte)'\r')
            {
                _lineBytes = 0;
            }
            else if (++_lineBytes > FileUpload.MaximumFileBytes)
            {
                LimitExceeded = true;
                throw new InvalidDataException("MCP request exceeds the permitted maximum.");
            }
        }

        return bytes.Length;
    }
}
