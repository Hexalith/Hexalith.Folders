using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;

using Microsoft.Win32.SafeHandles;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>
/// Windows ACL implementation of <see cref="ICredentialFilePlatform"/> providing reparse-point-safe,
/// handle-verified ACL enforcement, explicit-policy-only DACL repair, and atomic owner-only writes.
/// </summary>
internal sealed class WindowsCredentialFilePlatform : ICredentialFilePlatform
{
    private const int ReadChunkSize = 4096;

    private readonly IWindowsAclStore _aclStore;

    /// <summary>
    /// Initializes a new instance of the <see cref="WindowsCredentialFilePlatform"/> class.
    /// </summary>
    /// <param name="aclStore">The ACL store implementation (native Windows or test seam).</param>
    public WindowsCredentialFilePlatform(IWindowsAclStore aclStore)
    {
        ArgumentNullException.ThrowIfNull(aclStore);
        _aclStore = aclStore;
    }

    /// <inheritdoc />
    public byte[] ReadAllBytes(
        string path,
        CredentialFilePermissionPolicy policy,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        byte[]? bytes = ReadAllBytesInternal(path, policy, maxBytes, allowMissing: false, cancellationToken);
        return bytes ?? throw new UnsafeCredentialFileException(CredentialFileFailureReason.NotFound);
    }

    /// <inheritdoc />
    public byte[]? ReadAllBytesOrNull(
        string path,
        CredentialFilePermissionPolicy policy,
        int maxBytes,
        CancellationToken cancellationToken)
        => ReadAllBytesInternal(path, policy, maxBytes, allowMissing: true, cancellationToken);

    /// <inheritdoc />
    public void ValidateExisting(
        string path,
        CredentialFilePermissionPolicy policy,
        int maxBytes,
        bool allowMissing,
        CancellationToken cancellationToken)
    {
        EnsureNotCanceled(cancellationToken);
        string fullPath = NormalizePath(path);

        using FileStream? stream = OpenAndVerifyHandle(fullPath, policy, maxBytes, allowMissing, cancellationToken);
        if (stream is null)
        {
            return;
        }

        if (stream.Length > maxBytes)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.FileTooLarge);
        }
    }

    /// <inheritdoc />
    public void WriteAllBytesAtomic(
        string path,
        ReadOnlySpan<byte> content,
        int maxBytes,
        CancellationToken cancellationToken,
        CredentialFilePermissionPolicy policy = CredentialFilePermissionPolicy.FailClosed)
    {
        try
        {
            WriteVerified(path, content, maxBytes, cancellationToken, policy);
        }
        catch (UnsafeCredentialFileException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.Canceled);
        }
        catch (UnauthorizedAccessException)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.OwnerAccessDenied);
        }
        catch (Exception)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }
    }

    private void WriteVerified(
        string path,
        ReadOnlySpan<byte> content,
        int maxBytes,
        CancellationToken cancellationToken,
        CredentialFilePermissionPolicy policy)
    {
        EnsureNotCanceled(cancellationToken);
        if (maxBytes <= 0)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
        }

        if (content.Length > maxBytes)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.FileTooLarge);
        }

        string fullPath = NormalizePath(path);
        string parentDirectory = Path.GetDirectoryName(fullPath)
            ?? throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
        string fileName = Path.GetFileName(fullPath);

        using SafeFileHandle parent = _aclStore.OpenParent(parentDirectory, createMissing: true);
        _aclStore.VerifyStagingDirectory(parent);
        using FileStream? existing = OpenChild(parent, fileName, policy, long.MaxValue, allowMissing: true, cancellationToken);
        string tempName = $".{fileName}.{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12))}.tmp";
        using FileStream temp = _aclStore.CreateOwnerOnlyTempFile(parent, tempName);
        try
        {
            VerifyTemporary();
            EnsureNotCanceled(cancellationToken);
            temp.Write(content);
            EnsureNotCanceled(cancellationToken);
            temp.Flush(flushToDisk: true);
            VerifyTemporary();
            using FileStream? destination = OpenChild(parent, fileName, CredentialFilePermissionPolicy.FailClosed,
                long.MaxValue, allowMissing: true, cancellationToken);
            _aclStore.VerifyStagingDirectory(parent);
            EnsureNotCanceled(cancellationToken);
            _aclStore.ReplaceAtomic(temp, parent, fileName);
        }
        catch
        {
            try
            {
                _aclStore.DeleteTemporary(temp);
            }
            catch (Exception)
            {
                // Preserve the original rejection even if native cleanup also fails.
            }

            throw;
        }

        void VerifyTemporary()
        {
            if (EvaluateSnapshot(_aclStore.GetSnapshot(temp)) is { } failure)
            {
                throw new UnsafeCredentialFileException(failure);
            }
        }
    }

    /// <summary>
    /// Evaluates a Windows security snapshot in fail-closed contractual order:
    /// reparse point → existence → regular file → owner match → owner read/write access (checked BEFORE
    /// unsafe ACL so owner-denied files are never repaired) → protected owner-only ACL.
    /// </summary>
    /// <param name="snapshot">The security snapshot to evaluate.</param>
    /// <returns><see langword="null"/> when safe; otherwise the metadata-only failure classification.</returns>
    internal static CredentialFileFailureReason? EvaluateSnapshot(WindowsAclSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (snapshot.IsReparsePoint)
        {
            return CredentialFileFailureReason.SymlinkOrReparsePoint;
        }

        if (!snapshot.Exists)
        {
            return CredentialFileFailureReason.NotFound;
        }

        if (!snapshot.IsRegularFile)
        {
            return CredentialFileFailureReason.NonRegularFile;
        }

        if (string.IsNullOrWhiteSpace(snapshot.OwnerSid)
            || string.IsNullOrWhiteSpace(snapshot.CurrentUserSid)
            || !string.Equals(snapshot.OwnerSid, snapshot.CurrentUserSid, StringComparison.Ordinal))
        {
            return CredentialFileFailureReason.WrongOwner;
        }

        // CRITICAL: Check owner Deny and missing owner Allow read/write BEFORE checking UnsafeAcl
        // so owner-denied files with inherited/non-owner ACLs fail closed and are never repaired.
        bool ownerHasRead = false;
        bool ownerHasWrite = false;
        foreach (WindowsAclRule rule in snapshot.Rules)
        {
            // Never strip a possible group denial during DACL repair.
            if (rule.IsDeny && rule.DeniesReadOrWrite)
            {
                return CredentialFileFailureReason.OwnerAccessDenied;
            }

            if (!rule.IsDeny && string.Equals(rule.IdentitySid, snapshot.OwnerSid, StringComparison.Ordinal))
            {
                if (rule.AllowsRead)
                {
                    ownerHasRead = true;
                }

                if (rule.AllowsWrite)
                {
                    ownerHasWrite = true;
                }
            }
        }

        if (!ownerHasRead || !ownerHasWrite)
        {
            return CredentialFileFailureReason.OwnerAccessDenied;
        }

        if (!snapshot.AreAccessRulesProtected)
        {
            return CredentialFileFailureReason.UnsafeAcl;
        }

        foreach (WindowsAclRule rule in snapshot.Rules)
        {
            if (rule.IsInherited || !string.Equals(rule.IdentitySid, snapshot.OwnerSid, StringComparison.Ordinal))
            {
                return CredentialFileFailureReason.UnsafeAcl;
            }
        }

        return null;
    }

    private byte[]? ReadAllBytesInternal(
        string path,
        CredentialFilePermissionPolicy policy,
        int maxBytes,
        bool allowMissing,
        CancellationToken cancellationToken)
    {
        EnsureNotCanceled(cancellationToken);
        if (maxBytes <= 0)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
        }

        string fullPath = NormalizePath(path);
        using FileStream? stream = OpenAndVerifyHandle(fullPath, policy, maxBytes, allowMissing, cancellationToken);
        if (stream is null)
        {
            return null;
        }

        byte[] buffer = new byte[Math.Min(maxBytes + 1, Math.Max(ReadChunkSize, (int)Math.Min(stream.Length, maxBytes) + 1))];
        byte[] chunk = new byte[ReadChunkSize];
        int totalRead = 0;

        try
        {
            while (true)
            {
                EnsureNotCanceled(cancellationToken);
                int read = stream.Read(chunk, 0, chunk.Length);
                if (read == 0)
                {
                    break;
                }

                if (totalRead + read > maxBytes)
                {
                    throw new UnsafeCredentialFileException(CredentialFileFailureReason.FileTooLarge);
                }

                if (totalRead + read > buffer.Length)
                {
                    byte[] grown = new byte[Math.Min(maxBytes, Math.Max(buffer.Length * 2, totalRead + read))];
                    Buffer.BlockCopy(buffer, 0, grown, 0, totalRead);
                    CryptographicOperations.ZeroMemory(buffer);
                    buffer = grown;
                }

                Buffer.BlockCopy(chunk, 0, buffer, totalRead, read);
                totalRead += read;
            }

            byte[] result = new byte[totalRead];
            Buffer.BlockCopy(buffer, 0, result, 0, totalRead);
            return result;
        }
        catch (UnsafeCredentialFileException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.Canceled);
        }
        catch (Exception)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(chunk);
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    private FileStream? OpenAndVerifyHandle(
        string fullPath,
        CredentialFilePermissionPolicy policy,
        int maxBytes,
        bool allowMissing,
        CancellationToken cancellationToken)
    {
        EnsureNotCanceled(cancellationToken);

        try
        {
            using SafeFileHandle parent = _aclStore.OpenParent(Path.GetDirectoryName(fullPath)!, createMissing: false);
            return OpenChild(parent, Path.GetFileName(fullPath), policy, maxBytes, allowMissing, cancellationToken);
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            if (allowMissing)
            {
                return null;
            }

            throw new UnsafeCredentialFileException(CredentialFileFailureReason.NotFound);
        }
        catch (UnauthorizedAccessException)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.OwnerAccessDenied);
        }
    }

    private FileStream? OpenChild(SafeFileHandle parent, string name, CredentialFilePermissionPolicy policy,
        long maxBytes, bool allowMissing, CancellationToken cancellationToken)
    {
        FileStream stream;
        try
        {
            bool requestWriteDac = policy == CredentialFilePermissionPolicy.RepairUnsafePermissions;
            stream = _aclStore.OpenReadNoFollow(parent, name, requestWriteDac);
        }
        catch (UnsafeCredentialFileException)
        {
            throw;
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            if (allowMissing)
            {
                return null;
            }

            throw new UnsafeCredentialFileException(CredentialFileFailureReason.NotFound);
        }
        catch (UnauthorizedAccessException)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.OwnerAccessDenied);
        }
        catch (Exception)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }

        try
        {
            EnsureNotCanceled(cancellationToken);
            WindowsAclSnapshot handleSnapshot = _aclStore.GetSnapshot(stream);
            CredentialFileFailureReason? failure = EvaluateSnapshot(handleSnapshot);

            bool repair = failure == CredentialFileFailureReason.UnsafeAcl
                && policy == CredentialFilePermissionPolicy.RepairUnsafePermissions;
            if (failure is not null && !repair)
            {
                throw new UnsafeCredentialFileException(failure.Value);
            }

            if (stream.Length > maxBytes)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.FileTooLarge);
            }

            if (repair)
            {
                RepairAndReverify(stream, handleSnapshot.OwnerSid!, cancellationToken);
            }

            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private void RepairAndReverify(
        FileStream openStream,
        string ownerSid,
        CancellationToken cancellationToken)
    {
        try
        {
            EnsureNotCanceled(cancellationToken);
            _aclStore.ApplyOwnerOnlyDacl(openStream, ownerSid);
            EnsureNotCanceled(cancellationToken);
            WindowsAclSnapshot verified = _aclStore.GetSnapshot(openStream);
            if (EvaluateSnapshot(verified) is not null)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.RepairFailed);
            }
        }
        catch (UnsafeCredentialFileException ex) when (ex.Reason == CredentialFileFailureReason.Canceled)
        {
            throw;
        }
        catch (UnsafeCredentialFileException)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.RepairFailed);
        }
        catch (Exception)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.RepairFailed);
        }
    }

    /// <summary>Accepts only local removable, fixed or RAM drives without a substituted path.</summary>
    internal static bool IsLocalDrive(uint driveType, ReadOnlySpan<char> device)
        => driveType is 2 or 3 or 6 && !device.StartsWith(@"\??\", StringComparison.Ordinal);

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0', StringComparison.Ordinal))
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
        }

        if (path.EndsWith(Path.DirectorySeparatorChar) || path.EndsWith(Path.AltDirectorySeparatorChar)
            || (Path.IsPathRooted(path) && !Path.IsPathFullyQualified(path)))
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
        }

        try
        {
            string fullPath = Path.GetFullPath(path);
            string fileName = Path.GetFileName(fullPath);
            if (string.IsNullOrEmpty(fileName) || fileName is "." or "..")
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
            }

            return fullPath;
        }
        catch (UnsafeCredentialFileException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
        }
    }

    private static void EnsureNotCanceled(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.Canceled);
        }
    }
}
