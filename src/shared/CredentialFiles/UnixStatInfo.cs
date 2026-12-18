namespace Hexalith.Folders.CredentialFiles;

/// <summary>
/// Represents the handle-verified POSIX <c>stat</c> metadata required for credential-file checks.
/// </summary>
/// <param name="Mode">The raw POSIX <c>st_mode</c> bitfield (file type plus permission and special bits).</param>
/// <param name="Uid">The owner user identifier (<c>st_uid</c>).</param>
/// <param name="Size">The file size in bytes (<c>st_size</c>).</param>
/// <param name="Device">Filesystem device identifier.</param>
/// <param name="Inode">Inode on that device.</param>
internal readonly record struct UnixStatInfo(uint Mode, uint Uid, long Size, ulong Device = 0, ulong Inode = 0)
{
    /// <summary>File type bitmask (<c>S_IFMT</c>).</summary>
    public const uint FileTypeMask = 0xF000u;

    /// <summary>Regular file type bits (<c>S_IFREG</c>).</summary>
    public const uint RegularFileType = 0x8000u;

    /// <summary>Directory file type bits (<c>S_IFDIR</c>).</summary>
    public const uint DirectoryType = 0x4000u;

    /// <summary>Symbolic link file type bits (<c>S_IFLNK</c>).</summary>
    public const uint SymlinkType = 0xA000u;

    /// <summary>Permission plus setuid/setgid/sticky bitmask (<c>07777</c>).</summary>
    public const uint PermissionMask = 0x0FFFu;

    /// <summary>Gets a value indicating whether the entry is a regular file (<c>S_ISREG</c>).</summary>
    public bool IsRegularFile => (Mode & FileTypeMask) == RegularFileType;

    /// <summary>Gets a value indicating whether the entry is a directory (<c>S_ISDIR</c>).</summary>
    public bool IsDirectory => (Mode & FileTypeMask) == DirectoryType;

    /// <summary>Gets a value indicating whether the entry is a symbolic link (<c>S_ISLNK</c>).</summary>
    public bool IsSymlink => (Mode & FileTypeMask) == SymlinkType;

    /// <summary>Gets the lower 12 permission and special mode bits (<c>07777</c>).</summary>
    public uint PermissionBits => Mode & PermissionMask;
}
