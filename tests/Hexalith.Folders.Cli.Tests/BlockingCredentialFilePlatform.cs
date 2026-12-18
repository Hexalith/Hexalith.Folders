using Hexalith.Folders.CredentialFiles;

namespace Hexalith.Folders.Cli.Tests;

/// <summary>Credential I/O test double for non-cooperative stalls.</summary>
internal sealed class BlockingCredentialFilePlatform : ICredentialFilePlatform, IDisposable
{
    /// <summary>Gets the signal that a worker has entered the blocking call.</summary>
    public ManualResetEventSlim Started { get; } = new();
    /// <summary>Gets the signal that releases the worker.</summary>
    public ManualResetEventSlim Release { get; } = new();
    /// <summary>Gets a late result for the buffer erasure assertion.</summary>
    public byte[] LateBytes { get; } = [42];

    /// <inheritdoc />
    public void Dispose()
    {
        Release.Set();
        Started.Dispose();
        Release.Dispose();
    }

    /// <inheritdoc />
    public byte[] ReadAllBytes(string path, CredentialFilePermissionPolicy policy, int maxBytes, CancellationToken cancellationToken)
    {
        Started.Set();
        Release.Wait(TimeSpan.FromSeconds(5), CancellationToken.None);
        return LateBytes;
    }

    /// <inheritdoc />
    public byte[]? ReadAllBytesOrNull(string path, CredentialFilePermissionPolicy policy, int maxBytes, CancellationToken cancellationToken)
        => ReadAllBytes(path, policy, maxBytes, cancellationToken);

    /// <inheritdoc />
    public void ValidateExisting(string path, CredentialFilePermissionPolicy policy, int maxBytes, bool allowMissing, CancellationToken cancellationToken)
        => _ = ReadAllBytes(path, policy, maxBytes, cancellationToken);

    /// <inheritdoc />
    public void WriteAllBytesAtomic(string path, ReadOnlySpan<byte> content, int maxBytes, CancellationToken cancellationToken)
        => _ = ReadAllBytes(path, CredentialFilePermissionPolicy.FailClosed, maxBytes, cancellationToken);
}
