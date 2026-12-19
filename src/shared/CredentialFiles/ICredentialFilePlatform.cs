using System;
using System.Threading;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>
/// Platform abstraction for owner-only credential-file verification, reading, and atomic writing.
/// </summary>
internal interface ICredentialFilePlatform
{
    /// <summary>
    /// Verifies and reads all bytes from an existing credential file.
    /// </summary>
    /// <param name="path">The target credential-file path.</param>
    /// <param name="policy">The permission enforcement policy.</param>
    /// <param name="maxBytes">The maximum permitted byte length.</param>
    /// <param name="cancellationToken">A cancellation token enforcing caller cancellation or timeout.</param>
    /// <returns>The verified file contents.</returns>
    byte[] ReadAllBytes(
        string path,
        CredentialFilePermissionPolicy policy,
        int maxBytes,
        CancellationToken cancellationToken);

    /// <summary>
    /// Verifies and reads all bytes from a credential file, or returns <see langword="null"/> when absent.
    /// </summary>
    /// <param name="path">The target credential-file path.</param>
    /// <param name="policy">The permission enforcement policy.</param>
    /// <param name="maxBytes">The maximum permitted byte length.</param>
    /// <param name="cancellationToken">A cancellation token enforcing caller cancellation or timeout.</param>
    /// <returns>The verified file contents, or <see langword="null"/> if the file does not exist.</returns>
    byte[]? ReadAllBytesOrNull(
        string path,
        CredentialFilePermissionPolicy policy,
        int maxBytes,
        CancellationToken cancellationToken);

    /// <summary>
    /// Validates an existing credential file on its open handle without returning secret bytes.
    /// </summary>
    /// <param name="path">The target credential-file path.</param>
    /// <param name="policy">The permission enforcement policy.</param>
    /// <param name="maxBytes">The maximum permitted byte length.</param>
    /// <param name="allowMissing">Whether an absent file is permitted without error.</param>
    /// <param name="cancellationToken">A cancellation token enforcing caller cancellation or timeout.</param>
    void ValidateExisting(
        string path,
        CredentialFilePermissionPolicy policy,
        int maxBytes,
        bool allowMissing,
        CancellationToken cancellationToken);

    /// <summary>
    /// Creates, replaces, or restores a credential file atomically with owner-only permissions established
    /// before secret bytes are written.
    /// </summary>
    /// <param name="path">The target credential-file path.</param>
    /// <param name="content">The raw bytes to persist.</param>
    /// <param name="maxBytes">The maximum permitted byte length.</param>
    /// <param name="cancellationToken">A cancellation token enforcing caller cancellation or timeout.</param>
    /// <param name="policy">Permission policy for an existing destination.</param>
    void WriteAllBytesAtomic(
        string path,
        ReadOnlySpan<byte> content,
        int maxBytes,
        CancellationToken cancellationToken,
        CredentialFilePermissionPolicy policy = CredentialFilePermissionPolicy.FailClosed);
}
