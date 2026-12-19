using Hexalith.Folders.CredentialFiles;

namespace Hexalith.Folders.Cli.Tests;

/// <summary>Credential I/O test double for storage failures.</summary>
internal sealed class FaultingCredentialFilePlatform(Exception fault) : ICredentialFilePlatform
{
    /// <inheritdoc />
    public byte[] ReadAllBytes(string path, CredentialFilePermissionPolicy policy, int maxBytes, CancellationToken cancellationToken) => throw fault;

    /// <inheritdoc />
    public byte[]? ReadAllBytesOrNull(string path, CredentialFilePermissionPolicy policy, int maxBytes, CancellationToken cancellationToken) => throw fault;

    /// <inheritdoc />
    public void ValidateExisting(string path, CredentialFilePermissionPolicy policy, int maxBytes, bool allowMissing, CancellationToken cancellationToken) => throw fault;

    /// <inheritdoc />
    public void WriteAllBytesAtomic(string path, ReadOnlySpan<byte> content, int maxBytes, CancellationToken cancellationToken, CredentialFilePermissionPolicy policy = CredentialFilePermissionPolicy.FailClosed) => throw fault;
}
