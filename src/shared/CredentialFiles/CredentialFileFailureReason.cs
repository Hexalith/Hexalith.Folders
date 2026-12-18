namespace Hexalith.Folders.CredentialFiles;

/// <summary>
/// Metadata-only classification for credential-file validation and I/O failures.
/// </summary>
internal enum CredentialFileFailureReason
{
    /// <summary>The supplied path is null, blank, or structurally invalid.</summary>
    InvalidPath = 0,

    /// <summary>The target credential file does not exist.</summary>
    NotFound = 1,

    /// <summary>The target or an ancestor directory is a symlink or Windows reparse point.</summary>
    SymlinkOrReparsePoint = 2,

    /// <summary>The target is not a regular file (for example a directory, FIFO, socket, or device).</summary>
    NonRegularFile = 3,

    /// <summary>The target is not owned by the current effective user.</summary>
    WrongOwner = 4,

    /// <summary>The file denies required owner read/write access.</summary>
    OwnerAccessDenied = 5,

    /// <summary>The Unix file mode includes disallowed group, world, execute, or special bits.</summary>
    UnsafePermissions = 6,

    /// <summary>The Windows ACL is inherited or grants access to a non-owner identity.</summary>
    UnsafeAcl = 7,

    /// <summary>The file exceeds the configured maximum byte limit.</summary>
    FileTooLarge = 8,

    /// <summary>The operation exceeded its configured timeout budget.</summary>
    TimedOut = 9,

    /// <summary>The operation was canceled by the caller.</summary>
    Canceled = 10,

    /// <summary>Explicit permission or ACL repair failed or did not produce an owner-only state.</summary>
    RepairFailed = 11,

    /// <summary>An underlying filesystem or OS I/O error prevented safe completion.</summary>
    IoFailure = 12,

    /// <summary>The file contents or policy configuration failed format validation.</summary>
    InvalidFormat = 13,

    /// <summary>A subscriber failed after a verified rotation was published.</summary>
    NotificationFailed = 14,
}
