using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

using Microsoft.Win32.SafeHandles;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>
/// Live Windows implementation of <see cref="IWindowsAclStore"/> using handle-verified
/// <see cref="FileSystemAclExtensions"/> APIs and pre-open reparse-point inspection.
/// </summary>
internal sealed class NativeWindowsAclStore : IWindowsAclStore
{
    /// <inheritdoc />
    public bool HasReparsePointInPath(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            return false;
        }

        string? current = fullPath;
        while (!string.IsNullOrEmpty(current))
        {
            if (IsPathReparsePoint(current))
            {
                return true;
            }

            string? parent = Path.GetDirectoryName(current);
            if (string.Equals(parent, current, StringComparison.Ordinal))
            {
                break;
            }

            current = parent;
        }

        return false;
    }

    /// <inheritdoc />
    public WindowsAclSnapshot GetSnapshot(string fullPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }

        return GetSnapshotWindows(fullPath);
    }

    /// <inheritdoc />
    public WindowsAclSnapshot GetSnapshot(FileStream openStream, string fullPath)
    {
        ArgumentNullException.ThrowIfNull(openStream);
        if (!OperatingSystem.IsWindows())
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }

        return GetHandleSnapshotWindows(openStream, fullPath);
    }

    /// <inheritdoc />
    public FileStream OpenReadNoFollow(string fullPath, bool requestWriteDac)
    {
        if (HasReparsePointInPath(fullPath))
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.SymlinkOrReparsePoint);
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }

        return OpenReadNoFollowWindows(fullPath, requestWriteDac);
    }

    /// <inheritdoc />
    public void ApplyOwnerOnlyDacl(FileStream openStream, string ownerSid)
    {
        ArgumentNullException.ThrowIfNull(openStream);
        if (!OperatingSystem.IsWindows())
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.RepairFailed);
        }

        ApplyOwnerOnlyDaclWindows(openStream, ownerSid);
    }

    /// <inheritdoc />
    public void EnsureOwnerOnlyDirectory(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }

        EnsureOwnerOnlyDirectoryWindows(directoryPath);
    }

    /// <inheritdoc />
    public FileStream CreateOwnerOnlyTempFile(string tempPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }

        return CreateOwnerOnlyTempFileWindows(tempPath);
    }

    /// <inheritdoc />
    public void ReplaceAtomic(string tempPath, string targetPath)
        => File.Move(tempPath, targetPath, overwrite: true);

    /// <inheritdoc />
    public void DeleteTempQuietly(string tempPath)
    {
        try
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
        catch (Exception)
        {
            // Best-effort cleanup of temp file on error.
        }
    }

    private static bool IsPathReparsePoint(string path)
    {
        try
        {
            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                return true;
            }
        }
        catch (FileNotFoundException)
        {
            // Also check LinkTarget for dangling symlinks whose target does not exist.
        }
        catch (DirectoryNotFoundException)
        {
            // Ancestor does not exist yet.
        }
        catch (IOException)
        {
            // Fall through to LinkTarget inspection for dangling/unresolvable reparse points.
        }

        try
        {
            FileInfo fileInfo = new(path);
            if (fileInfo.LinkTarget is not null)
            {
                return true;
            }

            DirectoryInfo dirInfo = new(path);
            if (dirInfo.LinkTarget is not null)
            {
                return true;
            }
        }
        catch (Exception)
        {
            // Ignore inspection errors on nonexistent paths.
        }

        return false;
    }

    [SupportedOSPlatform("windows")]
    private WindowsAclSnapshot GetSnapshotWindows(string fullPath)
    {
        string currentUserSid = GetCurrentUserSidWindows();
        if (HasReparsePointInPath(fullPath))
        {
            return new WindowsAclSnapshot(
                Exists: false,
                IsRegularFile: false,
                IsReparsePoint: true,
                OwnerSid: null,
                CurrentUserSid: currentUserSid,
                AreAccessRulesProtected: false,
                Rules: []);
        }

        if (Directory.Exists(fullPath))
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

        if (!File.Exists(fullPath))
        {
            return new WindowsAclSnapshot(
                Exists: false,
                IsRegularFile: false,
                IsReparsePoint: false,
                OwnerSid: null,
                CurrentUserSid: currentUserSid,
                AreAccessRulesProtected: false,
                Rules: []);
        }

        FileAttributes attributes = File.GetAttributes(fullPath);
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

        FileSecurity security = new FileInfo(fullPath).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
        return BuildSnapshotFromSecurity(security, currentUserSid);
    }

    [SupportedOSPlatform("windows")]
    private WindowsAclSnapshot GetHandleSnapshotWindows(FileStream openStream, string fullPath)
    {
        string currentUserSid = GetCurrentUserSidWindows();
        if (HasReparsePointInPath(fullPath))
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

    [SupportedOSPlatform("windows")]
    private static void ApplyOwnerOnlyDaclWindows(FileStream openStream, string ownerSid)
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

    [SupportedOSPlatform("windows")]
    private static void EnsureOwnerOnlyDirectoryWindows(string directoryPath)
    {
        Stack<string> missing = new();
        string? current = directoryPath;
        while (!string.IsNullOrEmpty(current) && !Directory.Exists(current))
        {
            if (IsPathReparsePoint(current))
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.SymlinkOrReparsePoint);
            }

            missing.Push(current);
            string? parent = Path.GetDirectoryName(current);
            if (string.Equals(parent, current, StringComparison.Ordinal))
            {
                break;
            }

            current = parent;
        }

        if (missing.Count == 0)
        {
            return;
        }

        SecurityIdentifier currentUser = GetCurrentUserSecurityIdentifierWindows();
        DirectorySecurity dirSecurity = new();
        dirSecurity.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        dirSecurity.SetAccessRule(new FileSystemAccessRule(
            currentUser,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));

        while (missing.Count > 0)
        {
            string dir = missing.Pop();
            _ = FileSystemAclExtensions.CreateDirectory(dirSecurity, dir);
        }
    }

    [SupportedOSPlatform("windows")]
    private static FileStream CreateOwnerOnlyTempFileWindows(string tempPath)
    {
        SecurityIdentifier currentUser = GetCurrentUserSecurityIdentifierWindows();
        FileSecurity fileSecurity = new();
        fileSecurity.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        fileSecurity.SetAccessRule(new FileSystemAccessRule(
            currentUser,
            FileSystemRights.FullControl,
            AccessControlType.Allow));

        return FileSystemAclExtensions.Create(
            new FileInfo(tempPath),
            FileMode.CreateNew,
            FileSystemRights.ReadData
                | FileSystemRights.WriteData
                | FileSystemRights.ReadAttributes
                | FileSystemRights.ReadPermissions
                | FileSystemRights.ChangePermissions,
            FileShare.None,
            bufferSize: 4096,
            FileOptions.None,
            fileSecurity);
    }

    [SupportedOSPlatform("windows")]
    private static FileStream OpenReadNoFollowWindows(string fullPath, bool requestWriteDac)
    {
        const uint fileReadData = 0x00000001u;
        const uint fileReadAttributes = 0x00000080u;
        const uint readControl = 0x00020000u;
        const uint writeDac = 0x00040000u;
        const uint fileShareRead = 0x00000001u;
        const uint fileShareDelete = 0x00000004u;
        const uint openExisting = 3u;
        const uint fileFlagOpenReparsePoint = 0x00200000u;
        const int errorFileNotFound = 2;
        const int errorPathNotFound = 3;
        const int errorAccessDenied = 5;

        uint desiredAccess = fileReadData | fileReadAttributes | readControl | (requestWriteDac ? writeDac : 0u);
        SafeFileHandle handle = NativeMethods.CreateFileW(
            fullPath,
            desiredAccess,
            fileShareRead | fileShareDelete,
            IntPtr.Zero,
            openExisting,
            fileFlagOpenReparsePoint,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            if (error == errorFileNotFound || error == errorPathNotFound)
            {
                throw new FileNotFoundException();
            }

            if (error == errorAccessDenied)
            {
                throw new UnauthorizedAccessException();
            }

            throw new IOException();
        }

        try
        {
            return new FileStream(handle, FileAccess.Read, bufferSize: 4096, isAsync: false);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    [SupportedOSPlatform("windows")]
    private static string GetCurrentUserSidWindows()
        => GetCurrentUserSecurityIdentifierWindows().Value;

    [SupportedOSPlatform("windows")]
    private static SecurityIdentifier GetCurrentUserSecurityIdentifierWindows()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return identity.User
            ?? throw new UnsafeCredentialFileException(CredentialFileFailureReason.OwnerAccessDenied);
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern SafeFileHandle CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);
    }
}
