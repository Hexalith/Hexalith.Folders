using System.Runtime.InteropServices;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>Native descriptor operations for owner-only files.</summary>
internal static class UnixCredentialNativeMethods
{
    private const string LibC = "libc";

    /// <summary>Reads the extended ACL on a Darwin descriptor.</summary>
    [DllImport(LibC, EntryPoint = "acl_get_fd", ExactSpelling = true, SetLastError = true)]
    internal static extern IntPtr GetAcl(int fd);

    /// <summary>Releases a Darwin ACL.</summary>
    [DllImport(LibC, EntryPoint = "acl_free", ExactSpelling = true)]
    internal static extern int FreeAcl(IntPtr acl);

    // Linux glibc < 2.33 legacy __fxstat/__fxstatat version tag: 0 on ARM64, 1 on x64.
    private static readonly int LinuxLegacyStatVersion =
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? 0 : 1;

    /// <summary>POSIX GetEffectiveUid operation.</summary>
    public static uint GetEffectiveUid() => GetEuidNative();

    /// <summary>POSIX OpenAt operation.</summary>
    public static int OpenAt(int dirFd, string path, int flags)
        => OpenAtNoModeNative(dirFd, path, flags);

    /// <summary>POSIX OpenAtCreate operation.</summary>
    public static int OpenAtCreate(int dirFd, string path, int flags, uint mode)
    {
        if (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
        {
            return OpenAtCreateMacArm64Native(dirFd, path, flags, 0, 0, 0, 0, 0, mode);
        }

        return OpenAtCreateNative(dirFd, path, flags, mode);
    }

    /// <summary>POSIX MkdirAt operation.</summary>
    public static int MkdirAt(int dirFd, string path, uint mode)
        => MkdirAtNative(dirFd, path, mode);

    /// <summary>POSIX Fchmod operation.</summary>
    public static int Fchmod(int fd, uint mode)
        => FchmodNative(fd, mode);

    /// <summary>POSIX RenameAt operation.</summary>
    public static int RenameAt(int oldDirFd, string oldPath, int newDirFd, string newPath)
        => RenameAtNative(oldDirFd, oldPath, newDirFd, newPath);

    /// <summary>Unlinks a sibling entry, returning zero or the native error number.</summary>
    public static int UnlinkAt(int dirFd, string path)
        => UnlinkAtNative(dirFd, path, 0) == 0 ? 0 : Marshal.GetLastPInvokeError();

    /// <summary>Syncs a descriptor, returning zero or the native error number.</summary>
    public static int Fsync(int fd)
        => FsyncNative(fd) == 0 ? 0 : Marshal.GetLastPInvokeError();

    /// <summary>POSIX TryFstat operation.</summary>
    public static bool TryFstat(int fd, byte[] buffer, out int errno)
    {
        int rc;
        if (OperatingSystem.IsMacOS())
        {
            rc = RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? FstatMacX64Native(fd, buffer)
                : FstatNative(fd, buffer);
        }
        else
        {
            try
            {
                rc = FstatNative(fd, buffer);
            }
            catch (EntryPointNotFoundException)
            {
                rc = FxstatLegacyNative(LinuxLegacyStatVersion, fd, buffer);
            }
        }

        if (rc == 0)
        {
            errno = 0;
            return true;
        }

        errno = Marshal.GetLastPInvokeError();
        return false;
    }

    /// <summary>POSIX TryFstatAt operation.</summary>
    public static bool TryFstatAt(int dirFd, string path, byte[] buffer, int flags, out int errno)
    {
        int rc;
        if (OperatingSystem.IsMacOS())
        {
            rc = RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? FstatAtMacX64Native(dirFd, path, buffer, flags)
                : FstatAtNative(dirFd, path, buffer, flags);
        }
        else
        {
            try
            {
                rc = FstatAtNative(dirFd, path, buffer, flags);
            }
            catch (EntryPointNotFoundException)
            {
                rc = FxstatAtLegacyNative(LinuxLegacyStatVersion, dirFd, path, buffer, flags);
            }
        }

        if (rc == 0)
        {
            errno = 0;
            return true;
        }

        errno = Marshal.GetLastPInvokeError();
        return false;
    }

    [DllImport(LibC, EntryPoint = "geteuid", ExactSpelling = true)]
    private static extern uint GetEuidNative();

    [DllImport(LibC, EntryPoint = "openat", ExactSpelling = true, SetLastError = true)]
    private static extern int OpenAtNoModeNative(
        int dirFd,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        int flags);

    [DllImport(LibC, EntryPoint = "openat", ExactSpelling = true, SetLastError = true)]
    private static extern int OpenAtCreateNative(
        int dirFd,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        int flags,
        uint mode);

    [DllImport(LibC, EntryPoint = "openat", ExactSpelling = true, SetLastError = true)]
    private static extern int OpenAtCreateMacArm64Native(
        int dirFd,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        int flags,
        nint unused3,
        nint unused4,
        nint unused5,
        nint unused6,
        nint unused7,
        uint mode);

    [DllImport(LibC, EntryPoint = "mkdirat", ExactSpelling = true, SetLastError = true)]
    private static extern int MkdirAtNative(
        int dirFd,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        uint mode);

    [DllImport(LibC, EntryPoint = "fchmod", ExactSpelling = true, SetLastError = true)]
    private static extern int FchmodNative(int fd, uint mode);

    [DllImport(LibC, EntryPoint = "renameat", ExactSpelling = true, SetLastError = true)]
    private static extern int RenameAtNative(
        int oldDirFd,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string oldPath,
        int newDirFd,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string newPath);

    [DllImport(LibC, EntryPoint = "unlinkat", ExactSpelling = true, SetLastError = true)]
    private static extern int UnlinkAtNative(
        int dirFd,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        int flags);

    [DllImport(LibC, EntryPoint = "fsync", ExactSpelling = true, SetLastError = true)]
    private static extern int FsyncNative(int fd);

    [DllImport(LibC, EntryPoint = "fstat", ExactSpelling = true, SetLastError = true)]
    private static extern int FstatNative(int fd, [Out] byte[] buffer);

    [DllImport(LibC, EntryPoint = "fstat$INODE64", ExactSpelling = true, SetLastError = true)]
    private static extern int FstatMacX64Native(int fd, [Out] byte[] buffer);

    [DllImport(LibC, EntryPoint = "__fxstat", ExactSpelling = true, SetLastError = true)]
    private static extern int FxstatLegacyNative(int version, int fd, [Out] byte[] buffer);

    [DllImport(LibC, EntryPoint = "fstatat", ExactSpelling = true, SetLastError = true)]
    private static extern int FstatAtNative(
        int dirFd,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [Out] byte[] buffer,
        int flags);

    [DllImport(LibC, EntryPoint = "fstatat$INODE64", ExactSpelling = true, SetLastError = true)]
    private static extern int FstatAtMacX64Native(
        int dirFd,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [Out] byte[] buffer,
        int flags);

    [DllImport(LibC, EntryPoint = "__fxstatat", ExactSpelling = true, SetLastError = true)]
    private static extern int FxstatAtLegacyNative(
        int version,
        int dirFd,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [Out] byte[] buffer,
        int flags);
}
