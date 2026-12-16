using System;
using System.IO;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>
/// Shared constants for owner-only credential-file storage and verification.
/// </summary>
internal static class CredentialFileConstants
{
    /// <summary>
    /// Gets the constant metadata-only rejection diagnostic emitted for every unsafe credential-file failure.
    /// </summary>
    public const string RejectionMessage = "Credential file must be an owner-only regular file (Unix mode 0600).";

    /// <summary>
    /// Gets the default maximum credential-file size in bytes (64 KiB).
    /// </summary>
    public const int DefaultMaxFileSizeBytes = 64 * 1024;

    /// <summary>
    /// Gets the default per-operation timeout budget for credential-file I/O.
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets the exact Unix file mode required for approved credential files (<c>0600</c>).
    /// </summary>
    public const UnixFileMode RequiredFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// Gets the exact Unix directory mode applied to newly created private parent directories (<c>0700</c>).
    /// </summary>
    public const UnixFileMode RequiredDirectoryMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>
    /// Gets the numeric POSIX bitmask for mode <c>0600</c>.
    /// </summary>
    public const uint RequiredFileModeBits = 0x0180u;

    /// <summary>
    /// Gets the numeric POSIX bitmask for mode <c>0700</c>.
    /// </summary>
    public const uint RequiredDirectoryModeBits = 0x01C0u;
}
