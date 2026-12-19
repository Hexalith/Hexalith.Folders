using System.Runtime.InteropServices;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>POSIX flags and error codes by ABI.</summary>
internal static class PosixConstants
{
    /// <summary>POSIX IsMac value.</summary>
    public static readonly bool IsMac = OperatingSystem.IsMacOS();
    /// <summary>POSIX IsLinuxArm64 value.</summary>
    public static readonly bool IsLinuxArm64 =
        OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    /// <summary>POSIX AtFdCwd value.</summary>
    public static readonly int AtFdCwd = IsMac ? -2 : -100;
    /// <summary>POSIX AtSymlinkNoFollow value.</summary>
    public static readonly int AtSymlinkNoFollow = IsMac ? 0x0020 : 0x0100;

    /// <summary>POSIX OpenReadOnly value.</summary>
    public const int OpenReadOnly = 0;
    /// <summary>POSIX OpenWriteOnly value.</summary>
    public const int OpenWriteOnly = 1;
    /// <summary>POSIX OpenCreate value.</summary>
    public static readonly int OpenCreate = IsMac ? 0x0200 : 0x0040;
    /// <summary>POSIX OpenExclusive value.</summary>
    public static readonly int OpenExclusive = IsMac ? 0x0800 : 0x0080;
    /// <summary>POSIX OpenNonBlock value.</summary>
    public static readonly int OpenNonBlock = IsMac ? 0x0004 : 0x0800;
    /// <summary>POSIX OpenDirectory value.</summary>
    public static readonly int OpenDirectory = IsMac ? 0x100000 : (IsLinuxArm64 ? 0x04000 : 0x10000);
    /// <summary>POSIX OpenNoFollow value.</summary>
    public static readonly int OpenNoFollow = IsMac ? 0x0100 : (IsLinuxArm64 ? 0x08000 : 0x20000);
    /// <summary>POSIX OpenCloseOnExec value.</summary>
    public static readonly int OpenCloseOnExec = IsMac ? 0x1000000 : 0x80000;

    /// <summary>POSIX ErrnoPerm value.</summary>
    public const int ErrnoPerm = 1;
    /// <summary>POSIX ErrnoNoEntry value.</summary>
    public const int ErrnoNoEntry = 2;
    /// <summary>POSIX ErrnoIntr value.</summary>
    public const int ErrnoIntr = 4;
    /// <summary>POSIX ErrnoNxio value.</summary>
    public const int ErrnoNxio = 6;
    /// <summary>POSIX ErrnoAccess value.</summary>
    public const int ErrnoAccess = 13;
    /// <summary>POSIX ErrnoExist value.</summary>
    public const int ErrnoExist = 17;
    /// <summary>POSIX ErrnoNotDir value.</summary>
    public const int ErrnoNotDir = 20;
    /// <summary>POSIX ErrnoIsDir value.</summary>
    public const int ErrnoIsDir = 21;
    /// <summary>Invalid argument, including a directory that cannot be synced.</summary>
    public const int ErrnoInvalid = 22;
    /// <summary>Read-only filesystem.</summary>
    public const int ErrnoReadOnly = 30;
    /// <summary>Unsupported operation (EOPNOTSUPP).</summary>
    public static readonly int ErrnoOperationNotSupported = IsMac ? 102 : 95;
    /// <summary>ENOTSUP is distinct from EOPNOTSUPP on Darwin.</summary>
    public static readonly int ErrnoNotSupported = IsMac ? 45 : 95;
    /// <summary>POSIX ErrnoLoop value.</summary>
    public static readonly int ErrnoLoop = IsMac ? 62 : 40;
}
