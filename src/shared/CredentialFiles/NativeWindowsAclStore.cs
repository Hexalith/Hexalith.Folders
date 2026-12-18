using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

using Microsoft.Win32.SafeHandles;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>Windows credential I/O relative to verified directory handles.</summary>
[SupportedOSPlatform("windows")]
internal sealed class NativeWindowsAclStore : IWindowsAclStore
{
    private const uint ReadAttributes = 0x80;
    private const uint ReadControl = 0x20000;
    private const uint WriteDac = 0x40000;
    private const uint Delete = 0x10000;
    private const uint ReadData = 1;
    private const uint WriteData = 2;
    private const uint OpenExisting = 1;
    private const uint CreateNew = 2;
    private const uint OpenIf = 3;

    /// <inheritdoc />
    public SafeFileHandle OpenParent(string directory, bool createMissing)
    {
        string root = Path.GetPathRoot(directory)!;
        if (root.Length != 3 || !char.IsAsciiLetter(root[0]) || root[1] != ':')
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
        }

        // Bootstrap at a local drive root. Every subsequent open names exactly one child.
        SafeFileHandle current = CreateFileW(root, ReadAttributes | 0x20, 7, 0, 3, 0x02200000, 0);
        try
        {
            if (current.IsInvalid || (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
            }

            foreach (string segment in directory[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
            {
                SafeFileHandle next = OpenRelative(current, segment, ReadAttributes | 0x20,
                    createMissing ? OpenIf : OpenExisting, directory: true);
                current.Dispose();
                current = next;
            }

            return current;
        }
        catch
        {
            current.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public FileStream OpenReadNoFollow(SafeFileHandle parent, string name, bool requestWriteDac)
    {
        // Have the kernel evaluate the effective token, including group denies, before repair.
        uint access = ReadData | ReadAttributes | ReadControl | (requestWriteDac ? WriteData | WriteDac : 0);
        return OpenStream(parent, name, access, OpenExisting, FileAccess.Read);
    }

    /// <inheritdoc />
    public FileStream CreateOwnerOnlyTempFile(SafeFileHandle parent, string name)
        => OpenStream(parent, name, WriteData | ReadAttributes | ReadControl | Delete, CreateNew, FileAccess.Write);

    /// <inheritdoc />
    public void ReplaceAtomic(FileStream temp, SafeFileHandle parent, string name)
    {
        ValidateComponent(name);
        // FILE_RENAME_INFORMATION has a pointer-aligned RootDirectory and a counted UTF-16 name.
        byte[] fileName = System.Text.Encoding.Unicode.GetBytes(name);
        int lengthOffset = 2 * IntPtr.Size;
        byte[] info = new byte[Math.Max(3 * IntPtr.Size, lengthOffset + sizeof(int) + fileName.Length)];
        info[0] = 1; // ReplaceIfExists
        BitConverter.TryWriteBytes(info.AsSpan(IntPtr.Size), parent.DangerousGetHandle().ToInt64());
        BitConverter.TryWriteBytes(info.AsSpan(lengthOffset), fileName.Length);
        fileName.CopyTo(info, lengthOffset + sizeof(int));
        int status = NtSetInformationFile(temp.SafeFileHandle, out _, info, info.Length, 10);
        GC.KeepAlive(parent);
        if (status != 0)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }
    }

    /// <inheritdoc />
    public void DeleteTemporary(FileStream temp)
    {
        if (NtSetInformationFile(temp.SafeFileHandle, out _, [1], 1, 13) != 0) // FileDispositionInformation
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }
    }

    private static FileStream OpenStream(SafeFileHandle parent, string name, uint access, uint disposition, FileAccess mode)
    {
        SafeFileHandle handle = OpenRelative(parent, name, access, disposition, directory: false);
        try
        {
            return new FileStream(handle, mode, bufferSize: 1, isAsync: false);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static void ValidateComponent(string name)
    {
        if (name is "" or "." or ".." || name.Length > 255 || name.AsSpan().ContainsAny(':', '/', '\\'))
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
        }
    }

    private static SafeFileHandle OpenRelative(SafeFileHandle parent, string name, uint access, uint disposition, bool directory)
    {
        ValidateComponent(name);
        const uint synchronous = 0x20;
        const uint openReparsePoint = 0x200000;
        const uint synchronize = 0x100000;
        uint options = synchronous | openReparsePoint | (directory ? 1u : 0x40u);
        uint sharing = directory ? 7u : disposition == CreateNew ? 0u : 5u;
        byte[]? security = disposition == OpenExisting ? null : OwnerOnlySecurity(directory);
        GCHandle text = GCHandle.Alloc(name, GCHandleType.Pinned);
        GCHandle descriptor = default;
        GCHandle unicode = default;
        try
        {
            unicode = GCHandle.Alloc(new WindowsUnicodeString(name.Length, text.AddrOfPinnedObject()), GCHandleType.Pinned);
            descriptor = GCHandle.Alloc(security, GCHandleType.Pinned);
            WindowsObjectAttributes attributes = new(parent.DangerousGetHandle(), unicode.AddrOfPinnedObject(),
                descriptor.AddrOfPinnedObject());
            int status = NtCreateFile(out SafeFileHandle handle, access | synchronize, ref attributes, out _,
                0, 0, sharing, disposition, options, 0, 0);
            if (status != 0)
            {
                handle.Dispose();
                throw unchecked((uint)status) switch
                {
                    0xC0000034 or 0xC000003A => new FileNotFoundException(),
                    0xC0000022 => new UnsafeCredentialFileException(CredentialFileFailureReason.OwnerAccessDenied),
                    0xC00000BA or 0xC0000103 => new UnsafeCredentialFileException(CredentialFileFailureReason.NonRegularFile),
                    _ => new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure),
                };
            }

            try
            {
                if ((File.GetAttributes(handle) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new UnsafeCredentialFileException(CredentialFileFailureReason.SymlinkOrReparsePoint);
                }

                return handle;
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }
        finally
        {
            GC.KeepAlive(parent);
            if (descriptor.IsAllocated)
            {
                descriptor.Free();
            }

            if (unicode.IsAllocated)
            {
                unicode.Free();
            }

            text.Free();
        }
    }

    private static byte[] OwnerOnlySecurity(bool directory)
    {
        SecurityIdentifier owner = GetCurrentUserSecurityIdentifierWindows();
        FileSystemSecurity security = directory ? new DirectorySecurity() : new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl, AccessControlType.Allow));
        return security.GetSecurityDescriptorBinaryForm();
    }

    /// <inheritdoc />
    public WindowsAclSnapshot GetSnapshot(FileStream openStream)
    {
        string currentUserSid = GetCurrentUserSidWindows();
        FileAttributes attributes = File.GetAttributes(openStream.SafeFileHandle);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            return new WindowsAclSnapshot(
                Exists: true,
                IsRegularFile: false,
                IsReparsePoint: true,
                OwnerSid: null,
                CurrentUserSid: currentUserSid,
                AreAccessRulesProtected: false,
                Rules: []);
        }

        if ((attributes & (FileAttributes.Directory | FileAttributes.Device)) != 0)
        {
            return new WindowsAclSnapshot(
                Exists: true,
                IsRegularFile: false,
                IsReparsePoint: false,
                OwnerSid: null,
                CurrentUserSid: currentUserSid,
                AreAccessRulesProtected: false,
                Rules: []);
        }

        FileSecurity security = FileSystemAclExtensions.GetAccessControl(openStream);
        return BuildSnapshotFromSecurity(security, currentUserSid);
    }

    [SupportedOSPlatform("windows")]
    private static WindowsAclSnapshot BuildSnapshotFromSecurity(FileSecurity security, string currentUserSid)
    {
        string? ownerSid = security.GetOwner(typeof(SecurityIdentifier))?.Value;
        AuthorizationRuleCollection accessRules = security.GetAccessRules(
            includeExplicit: true,
            includeInherited: true,
            targetType: typeof(SecurityIdentifier));

        List<WindowsAclRule> normalized = new(accessRules.Count);
        foreach (AuthorizationRule rawRule in accessRules)
        {
            if (rawRule is not FileSystemAccessRule rule)
            {
                continue;
            }

            string sid = rule.IdentityReference.Value;
            FileSystemRights rights = rule.FileSystemRights;
            bool isDeny = rule.AccessControlType == AccessControlType.Deny;
            bool allowsRead = !isDeny && (rights & FileSystemRights.ReadData) == FileSystemRights.ReadData;
            bool allowsWrite = !isDeny && (rights & FileSystemRights.WriteData) == FileSystemRights.WriteData;
            bool deniesReadOrWrite = isDeny
                && ((rights & FileSystemRights.ReadData) != 0
                    || (rights & FileSystemRights.WriteData) != 0
                    || (rights & FileSystemRights.Read) != 0
                    || (rights & FileSystemRights.Write) != 0);

            normalized.Add(new WindowsAclRule(
                sid,
                isDeny,
                allowsRead,
                allowsWrite,
                deniesReadOrWrite,
                rule.IsInherited));
        }

        return new WindowsAclSnapshot(
            Exists: true,
            IsRegularFile: true,
            IsReparsePoint: false,
            OwnerSid: ownerSid,
            CurrentUserSid: currentUserSid,
            AreAccessRulesProtected: security.AreAccessRulesProtected,
            Rules: normalized);
    }

    /// <inheritdoc />
    public void ApplyOwnerOnlyDacl(FileStream openStream, string ownerSid)
    {
        // DACL-only repair: NEVER call SetOwner.
        FileSecurity security = new();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        SecurityIdentifier owner = new(ownerSid);
        security.SetAccessRule(new FileSystemAccessRule(
            owner,
            FileSystemRights.FullControl,
            AccessControlType.Allow));
        FileSystemAclExtensions.SetAccessControl(openStream, security);
    }

    private static string GetCurrentUserSidWindows()
        => GetCurrentUserSecurityIdentifierWindows().Value;

    [SupportedOSPlatform("windows")]
    private static SecurityIdentifier GetCurrentUserSecurityIdentifierWindows()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return identity.User
            ?? throw new UnsafeCredentialFileException(CredentialFileFailureReason.OwnerAccessDenied);
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security,
        uint disposition, uint flags, nint template);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtCreateFile(out SafeFileHandle file, uint access, ref WindowsObjectAttributes attributes,
        out WindowsIoStatus status, nint size, uint flags, uint share, uint disposition, uint options, nint ea, uint eaLength);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtSetInformationFile(SafeFileHandle file, out WindowsIoStatus status,
        byte[] information, int length, int informationClass);
}
