namespace Hexalith.Folders.Queries.ProviderReadiness;

/// <summary>
/// Write-only counting <see cref="Stream"/> that tracks UTF-8 serialized byte counts without buffering the
/// payload and aborts serialization as soon as the byte count exceeds a configured ceiling.
/// </summary>
internal sealed class BoundedByteCountingStream : Stream
{
    private readonly long _maxBytes;
    private long _bytesWritten;

    /// <summary>
    /// Initializes a new instance of the <see cref="BoundedByteCountingStream"/> class.
    /// </summary>
    /// <param name="maxBytes">The maximum number of bytes permitted before aborting writes.</param>
    internal BoundedByteCountingStream(int maxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        _maxBytes = maxBytes;
    }

    /// <summary>Gets a value indicating whether written bytes exceeded the configured limit.</summary>
    internal bool LimitExceeded { get; private set; }

    /// <inheritdoc/>
    public override bool CanRead => false;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => true;

    /// <inheritdoc/>
    public override long Length => _bytesWritten;

    /// <inheritdoc/>
    public override long Position
    {
        get => _bytesWritten;
        set => throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count)
        => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin)
        => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void SetLength(long value)
        => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (offset > buffer.Length - count)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        RecordBytes(count);
    }

    /// <inheritdoc/>
    public override void Write(ReadOnlySpan<byte> buffer)
        => RecordBytes(buffer.Length);

    /// <inheritdoc/>
    public override void WriteByte(byte value)
        => RecordBytes(1);

    /// <inheritdoc/>
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RecordBytes(buffer.Length);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Write(buffer, offset, count);
        return Task.CompletedTask;
    }

    private void RecordBytes(int count)
    {
        _bytesWritten += count;
        if (_bytesWritten > _maxBytes)
        {
            LimitExceeded = true;
            throw new InvalidOperationException("Serialized payload size exceeded the configured byte limit.");
        }
    }
}
