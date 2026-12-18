using System.Runtime.InteropServices;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>Native layout used for synchronous relative Windows file operations.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly struct WindowsObjectAttributes(nint parent, nint name, nint security)
{
    private readonly int _length = Marshal.SizeOf<WindowsObjectAttributes>();
    private readonly nint _rootDirectory = parent;
    private readonly nint _objectName = name;
    private readonly uint _attributes = 0x40; // OBJ_CASE_INSENSITIVE
    private readonly nint _securityDescriptor = security;
    private readonly nint _securityQualityOfService = 0;
}
