using Hexalith.Folders.CredentialFiles;

namespace Hexalith.Folders.Server.Tests;

/// <summary>Rotates a real credential after its initial read and before the provider receives the bytes.</summary>
internal sealed class RotatingCredentialFilePlatform(string replacement) : ICredentialFilePlatform
{
    private int _reads;

    /// <inheritdoc />
    public byte[] ReadAllBytes(string path, CredentialFilePermissionPolicy policy, int maxBytes, CancellationToken cancellationToken)
    {
        byte[] current = OwnerOnlyCredentialFile.ReadBytes(path, policy, maxBytes, cancellationToken: cancellationToken);
        if (Interlocked.Increment(ref _reads) == 1)
        {
            OwnerOnlyCredentialFile.WriteTextAtomic(path, replacement, cancellationToken: cancellationToken);
        }

        return current;
    }

    /// <inheritdoc />
    public byte[]? ReadAllBytesOrNull(string path, CredentialFilePermissionPolicy policy, int maxBytes, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    /// <inheritdoc />
    public void ValidateExisting(string path, CredentialFilePermissionPolicy policy, int maxBytes, bool allowMissing, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    /// <inheritdoc />
    public void WriteAllBytesAtomic(string path, ReadOnlySpan<byte> content, int maxBytes, CancellationToken cancellationToken)
        => throw new NotSupportedException();
}
