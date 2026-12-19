using System;
using System.Buffers;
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

        uint driveType = GetDriveTypeW(root);
        if (driveType == 1) // DRIVE_NO_ROOT_DIR
        {
            throw new FileNotFoundException();
        }

        char[] device = ArrayPool<char>.Shared.Rent(32768);
        try
        {
            int length = checked((int)QueryDosDeviceW(root[..2], device, device.Length));
            if (!WindowsCredentialFilePlatform.IsLocalDrive(driveType, device.AsSpan(0, length)))
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
            }
        }
        finally
        {
            ArrayPool<char>.Shared.Return(device, clearArray: true);
        }

        // Bootstrap at a local drive root. Every subsequent open names exactly one child.
        string[] segments = directory[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        const uint traverse = ReadAttributes | 0x20;
        uint directoryAccess = traverse | (createMissing ? ReadControl : 0);
        SafeFileHandle current = CreateFileW(root, segments.Length == 0 ? directoryAccess : traverse, 7, 0, 3, 0x02200000, 0);
        try
        {
            if (current.IsInvalid)
            {
                throw Marshal.GetLastPInvokeError() switch
                {
                    2 or 3 => new FileNotFoundException(),
                    5 => new UnsafeCredentialFileException(CredentialFileFailureReason.OwnerAccessDenied),
                    _ => new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure),
                };
            }

            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.SymlinkOrReparsePoint);
            }

            for (int index = 0; index < segments.Length; index++)
            {
                SafeFileHandle next = OpenRelative(current, segments[index], index == segments.Length - 1 ? directoryAccess : traverse,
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
    public void VerifyStagingDirectory(SafeFileHandle parent)
        => VerifyStagingSecurity(ReadSecurity(parent), GetCurrentUserSidWindows());

    /// <summary>Rejects unsafe effective staging permissions on a verified parent descriptor.</summary>
    internal static void VerifyStagingSecurity(RawSecurityDescriptor security, string currentUserSid)
    {
        foreach (QualifiedAce rule in EffectiveRules(security, currentUserSid))
        {
            if (!WindowsCredentialFilePlatform.IsSafeStagingRule(currentUserSid, rule.SecurityIdentifier.Value,
                rule.AceQualifier == AceQualifier.AccessAllowed, rule.AccessMask))
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.UnsafeAcl);
            }
        }
    }

    private static IEnumerable<QualifiedAce> EffectiveRules(RawSecurityDescriptor security, string currentUserSid)
    {
        if (security.Owner is null || !string.Equals(security.Owner.Value, currentUserSid, StringComparison.Ordinal))
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.WrongOwner);
        }

        RawAcl acl = security.DiscretionaryAcl ?? throw new UnsafeCredentialFileException(CredentialFileFailureReason.UnsafeAcl);
        foreach (GenericAce ace in acl)
        {
            if (ace is not QualifiedAce rule || rule.IsCallback
                || rule.AceQualifier is not (AceQualifier.AccessAllowed or AceQualifier.AccessDenied))
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.UnsafeAcl);
            }

            if ((rule.AceFlags & AceFlags.InheritOnly) == 0)
            {
                yield return rule;
            }
        }
    }

    private static RawSecurityDescriptor ReadSecurity(SafeFileHandle parent)
    {
        const uint ownerAndDacl = 0x5;
        _ = GetKernelObjectSecurity(parent, ownerAndDacl, null, 0, out int size);
        if (size <= 0)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }

        byte[] buffer = new byte[size];
        if (!GetKernelObjectSecurity(parent, ownerAndDacl, buffer, size, out _))
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }

        return new RawSecurityDescriptor(buffer, 0);
    }

    /// <inheritdoc />
    public FileStream OpenReadNoFollow(SafeFileHandle parent, string name, bool requestWriteDac)
    {
        // DACL repair needs no data writes. EvaluateSnapshot rejects any read/write deny.
        uint access = ReadData | ReadAttributes | ReadControl | (requestWriteDac ? WriteDac : 0);
        return OpenStream(parent, name, access, OpenExisting, FileAccess.Read);
    }

    /// <inheritdoc />
    public FileStream CreateOwnerOnlyTempFile(SafeFileHandle parent, string name)
        => OpenStream(parent, name, WriteData | ReadAttributes | ReadControl | Delete, CreateNew, FileAccess.Write);

    /// <inheritdoc />
    public void ReplaceAtomic(FileStream temp, SafeFileHandle parent, string name, FileStream? destination, CancellationToken cancellationToken)
    {
        ValidateComponent(name);
        WindowsCredentialFilePlatform.RenameRelative(name, parent.DangerousGetHandle().ToInt64(), IntPtr.Size, destination,
            (buffer, informationClass) => NtSetInformationFile(temp.SafeFileHandle, out _, buffer, buffer.Length, informationClass), cancellationToken);
        GC.KeepAlive(parent);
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
        uint options = synchronous | openReparsePoint;
        if (disposition != OpenExisting)
        {
            options |= directory ? 1u : 0x40u;
        }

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
                if (disposition == OpenIf && directory && unchecked((uint)status) is 0xC0000103 or 0xC00000BA)
                {
                    return OpenRelative(parent, name, access, OpenExisting, directory);
                }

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
                FileAttributes actual = File.GetAttributes(handle);
                if ((actual & FileAttributes.ReparsePoint) != 0)
                {
                    throw new UnsafeCredentialFileException(CredentialFileFailureReason.SymlinkOrReparsePoint);
                }

                if (((actual & FileAttributes.Directory) != 0) != directory)
                {
                    throw new UnsafeCredentialFileException(CredentialFileFailureReason.NonRegularFile);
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

    /// <summary>Builds the protected descriptor supplied at file or directory creation.</summary>
    internal static byte[] OwnerOnlySecurity(bool directory)
    {
        SecurityIdentifier owner = GetCurrentUserSecurityIdentifierWindows();
        FileSystemSecurity security = directory ? new DirectorySecurity() : new FileSecurity();
        security.SetOwner(owner);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        InheritanceFlags inheritance = directory
            ? InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit
            : InheritanceFlags.None;
        security.SetAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl,
            inheritance, PropagationFlags.None, AccessControlType.Allow));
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

        return BuildSnapshotFromSecurity(ReadSecurity(openStream.SafeFileHandle), currentUserSid);
    }

    /// <summary>Normalizes an open file descriptor after verifying its owner and effective ACEs.</summary>
    internal static WindowsAclSnapshot BuildSnapshotFromSecurity(RawSecurityDescriptor security, string currentUserSid)
    {
        List<WindowsAclRule> normalized = [];
        foreach (QualifiedAce rule in EffectiveRules(security, currentUserSid))
        {
            normalized.Add(WindowsCredentialFilePlatform.NormalizeRule(rule.SecurityIdentifier.Value,
                rule.AceQualifier == AceQualifier.AccessDenied, rule.AccessMask, rule.IsInherited));
        }

        return new WindowsAclSnapshot(
            Exists: true,
            IsRegularFile: true,
            IsReparsePoint: false,
            OwnerSid: currentUserSid,
            CurrentUserSid: currentUserSid,
            AreAccessRulesProtected: (security.ControlFlags & ControlFlags.DiscretionaryAclProtected) != 0,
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

    [DllImport("advapi32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKernelObjectSecurity(SafeFileHandle handle, uint information,
        [Out] byte[]? descriptor, int length, out int needed);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetDriveTypeW(string root);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint QueryDosDeviceW(string drive, [Out] char[] device, int length);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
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
