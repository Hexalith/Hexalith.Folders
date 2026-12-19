using Hexalith.Folders.CredentialFiles;

namespace Hexalith.Folders.Cli.Tests;

/// <summary>Credential I/O test double for non-cooperative stalls.</summary>
internal sealed class BlockingCredentialFilePlatform : ICredentialFilePlatform, IDisposable
{
    private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _disposed;

    /// <summary>Gets the signal that a worker has entered the blocking call.</summary>
    public ManualResetEventSlim Started { get; } = new();
    /// <summary>Gets the signal that releases the worker.</summary>
    public ManualResetEventSlim Release { get; } = new();
    /// <summary>Gets a late result for the buffer erasure assertion.</summary>
    public byte[] LateBytes { get; } = Enumerable.Repeat((byte)42, 32).ToArray();

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Release.Set();
        if (Started.IsSet)
        {
            _exited.Task.GetAwaiter().GetResult();
        }

        Started.Dispose();
        Release.Dispose();
    }

    /// <inheritdoc />
    public byte[] ReadAllBytes(string path, CredentialFilePermissionPolicy policy, int maxBytes, CancellationToken cancellationToken)
    {
        try
        {
            Started.Set();
            Release.Wait(TimeSpan.FromSeconds(20), CancellationToken.None);
            return LateBytes;
        }
        finally
        {
            _exited.TrySetResult();
        }
    }

    /// <inheritdoc />
    public byte[]? ReadAllBytesOrNull(string path, CredentialFilePermissionPolicy policy, int maxBytes, CancellationToken cancellationToken)
        => ReadAllBytes(path, policy, maxBytes, cancellationToken);

    /// <inheritdoc />
    public void ValidateExisting(string path, CredentialFilePermissionPolicy policy, int maxBytes, bool allowMissing, CancellationToken cancellationToken)
        => _ = ReadAllBytes(path, policy, maxBytes, cancellationToken);

    /// <inheritdoc />
    public void WriteAllBytesAtomic(string path, ReadOnlySpan<byte> content, int maxBytes, CancellationToken cancellationToken, CredentialFilePermissionPolicy policy = CredentialFilePermissionPolicy.FailClosed)
        => _ = ReadAllBytes(path, CredentialFilePermissionPolicy.FailClosed, maxBytes, cancellationToken);
}
