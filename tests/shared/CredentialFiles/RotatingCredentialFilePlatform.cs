using Hexalith.Folders.CredentialFiles;

namespace Hexalith.Folders.Tests.Shared.Credentials;

/// <summary>Rotates a real credential after its initial read and before the provider receives the bytes.</summary>
internal sealed class RotatingCredentialFilePlatform(string? replacement, Action<int>? beforeRead = null) : ICredentialFilePlatform
{
    private readonly ICredentialFilePlatform _inner = OperatingSystem.IsWindows()
        ? new WindowsCredentialFilePlatform(new NativeWindowsAclStore()) : new UnixCredentialFilePlatform();
    private int _reads;

    /// <inheritdoc />
    public byte[] ReadAllBytes(string path, CredentialFilePermissionPolicy policy, int maxBytes, CancellationToken cancellationToken)
    {
        int read = Interlocked.Increment(ref _reads);
        beforeRead?.Invoke(read);
        byte[] current = _inner.ReadAllBytes(path, policy, maxBytes, cancellationToken);
        if (read == 1 && replacement is not null)
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(replacement);
            try
            {
                _inner.WriteAllBytesAtomic(path, bytes, maxBytes, cancellationToken);
            }
            finally
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
            }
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
    public void WriteAllBytesAtomic(string path, ReadOnlySpan<byte> content, int maxBytes, CancellationToken cancellationToken, CredentialFilePermissionPolicy policy = CredentialFilePermissionPolicy.FailClosed)
        => throw new NotSupportedException();
}
