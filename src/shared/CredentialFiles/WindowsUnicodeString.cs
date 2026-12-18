using System.Runtime.InteropServices;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>Native layout used for synchronous relative Windows file operations.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly struct WindowsUnicodeString(int characters, nint buffer)
{
    private readonly ushort _length = checked((ushort)(characters * sizeof(char)));
    private readonly ushort _maximumLength = checked((ushort)((characters + 1) * sizeof(char)));
    private readonly nint _buffer = buffer;
}
