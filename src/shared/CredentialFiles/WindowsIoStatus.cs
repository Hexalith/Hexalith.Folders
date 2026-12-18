using System.Runtime.InteropServices;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>Native layout used for synchronous relative Windows file operations.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly struct WindowsIoStatus
{
    private readonly nint _status;
    private readonly nuint _information;
}
