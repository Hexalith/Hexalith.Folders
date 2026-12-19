using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Threading;

using Microsoft.Win32.SafeHandles;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>
/// POSIX implementation of <see cref="ICredentialFilePlatform"/> providing zero-TOCTOU handle-verified
/// reads (<c>openat(O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC)</c> + <c>fstat</c>/<c>fchmod</c>/<c>geteuid</c>)
/// and atomic pre-write <c>0600</c> file creation (<c>openat(O_CREAT | O_EXCL | O_NOFOLLOW | O_CLOEXEC, 0600)</c>
/// + <c>renameat</c> + <c>fsync</c>).
/// </summary>
internal sealed class UnixCredentialFilePlatform : ICredentialFilePlatform
{
    private const uint OwnerReadWriteBits = CredentialFileConstants.RequiredFileModeBits; // 0600 (0x0180)
    private const int StatBufferLength = 256;
    private const int ReadChunkSize = 4096;

    private readonly Func<uint> _getEffectiveUid;
    private readonly Func<SafeFileHandle, UnixStatInfo>? _fstatOverride;
    private readonly Func<SafeFileHandle, uint, int>? _fchmodOverride;
    private readonly Action? _beforeOpenTarget;
    private readonly Action<SafeFileHandle>? _beforeFirstWrite;
    private readonly Func<int, int> _fsync;
    private readonly Func<int, string, int> _unlinkAt;
    private readonly Func<int, (IntPtr Handle, int Error, Action<IntPtr> Free)>? _aclProbe;

    /// <summary>
    /// Initializes a new instance of the <see cref="UnixCredentialFilePlatform"/> class.
    /// </summary>
    /// <param name="getEffectiveUid">Optional seam overriding POSIX <c>geteuid()</c> for hermetic tests.</param>
    /// <param name="fstatOverride">Optional seam overriding handle <c>fstat</c> metadata for hermetic tests.</param>
    /// <param name="fchmodOverride">Optional seam overriding handle <c>fchmod</c> (returns 0 on success or errno on failure).</param>
    /// <param name="beforeOpenTarget">Optional hook invoked immediately before <c>openat(O_NOFOLLOW)</c> for swap-race tests.</param>
    /// <param name="beforeFirstWrite">Optional observation of the empty verified staging descriptor.</param>
    /// <param name="fsyncOverride">Optional directory sync returning zero or errno.</param>
    /// <param name="unlinkAtOverride">Optional sibling cleanup returning zero or errno.</param>
    /// <param name="aclProbe">Optional Darwin ACL lookup and matching release operation for descriptor tests.</param>
    public UnixCredentialFilePlatform(
        Func<uint>? getEffectiveUid = null,
        Func<SafeFileHandle, UnixStatInfo>? fstatOverride = null,
        Func<SafeFileHandle, uint, int>? fchmodOverride = null,
        Action? beforeOpenTarget = null,
        Action<SafeFileHandle>? beforeFirstWrite = null,
        Func<int, int>? fsyncOverride = null,
        Func<int, string, int>? unlinkAtOverride = null,
        Func<int, (IntPtr Handle, int Error, Action<IntPtr> Free)>? aclProbe = null)
    {
        _getEffectiveUid = getEffectiveUid ?? UnixCredentialNativeMethods.GetEffectiveUid;
        _fstatOverride = fstatOverride;
        _fchmodOverride = fchmodOverride;
        _beforeOpenTarget = beforeOpenTarget;
        _beforeFirstWrite = beforeFirstWrite;
        _fsync = fsyncOverride ?? UnixCredentialNativeMethods.Fsync;
        _unlinkAt = unlinkAtOverride ?? UnixCredentialNativeMethods.UnlinkAt;
        _aclProbe = aclProbe ?? (OperatingSystem.IsMacOS() ? ProbeDarwinAcl : null);
    }

    /// <summary>Gets the current process effective Unix user identifier (<c>geteuid()</c>).</summary>
    /// <returns>The effective Unix user ID.</returns>
    internal static uint GetCurrentEffectiveUid() => UnixCredentialNativeMethods.GetEffectiveUid();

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
        (string[] parentSegments, string fileName) = ParseUnixPath(path);

        using SafeFileHandle? parentDir = OpenParentDirectory(parentSegments, createMissing: false, allowMissing, cancellationToken);
        if (parentDir is null)
        {
            return;
        }

        using SafeFileHandle? fileHandle = OpenTargetForRead(parentDir, fileName, allowMissing, cancellationToken);
        if (fileHandle is null)
        {
            return;
        }

        _ = VerifyOpenHandle(fileHandle, policy, maxBytes, cancellationToken);
    }

    /// <inheritdoc />
    public void WriteAllBytesAtomic(
        string path,
        ReadOnlySpan<byte> content,
        int maxBytes,
        CancellationToken cancellationToken,
        CredentialFilePermissionPolicy policy = CredentialFilePermissionPolicy.FailClosed)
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

        (string[] parentSegments, string fileName) = ParseUnixPath(path);

        using SafeFileHandle? parentDir = OpenParentDirectory(parentSegments, createMissing: true, allowMissing: false, cancellationToken);
        if (parentDir is null)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }

        uint effectiveUid = _getEffectiveUid();
        VerifyStagingDirectory(parentDir, effectiveUid);
        ValidateTargetBeforeReplace(parentDir, fileName, policy, cancellationToken);

        string tempFileName = $".{fileName}.{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12))}.tmp";
        int tempFd = UnixCredentialNativeMethods.OpenAtCreate(
            GetDescriptor(parentDir),
            tempFileName,
            PosixConstants.OpenWriteOnly
                | PosixConstants.OpenCreate
                | PosixConstants.OpenExclusive
                | PosixConstants.OpenNoFollow
                | PosixConstants.OpenCloseOnExec,
            OwnerReadWriteBits);

        if (tempFd < 0)
        {
            int errno = Marshal.GetLastPInvokeError();
            throw new UnsafeCredentialFileException(MapOpenWriteErrno(errno));
        }

        bool renamed = false;
        try
        {
            using SafeFileHandle tempHandle = new(new IntPtr(tempFd), ownsHandle: true);
            EnsureTempHandleIsOwnerOnlyBeforeWrite(tempHandle, effectiveUid, cancellationToken);
            using FileStream stream = new(tempHandle, FileAccess.Write, bufferSize: 1, isAsync: false);
            EnsureNotCanceled(cancellationToken);
            _beforeFirstWrite?.Invoke(tempHandle);
            EnsureNotCanceled(cancellationToken);
            stream.Write(content);
            EnsureNotCanceled(cancellationToken);
            stream.Flush(flushToDisk: true);

            // The directory excludes other writers. Keep both descriptors pinned to publication.
            VerifyStagingDirectory(parentDir, effectiveUid);
            ValidateTargetBeforeReplace(parentDir, fileName, CredentialFilePermissionPolicy.FailClosed, cancellationToken);
            UnixStatInfo staged = VerifyOpenHandle(tempHandle, CredentialFilePermissionPolicy.FailClosed, maxBytes, cancellationToken);
            // Metadata doubles can omit device/inode. Always compare identities using native data.
            if (_fstatOverride is not null)
            {
                staged = ReadNativeStat(tempHandle);
            }

            if (!TryFstatAtNoFollow(parentDir, tempFileName, out UnixStatInfo named, out _)
                || named != staged || staged.Size != content.Length)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.UnsafePermissions);
            }

            EnsureNotCanceled(cancellationToken);
            if (UnixCredentialNativeMethods.RenameAt(GetDescriptor(parentDir), tempFileName, GetDescriptor(parentDir), fileName) != 0)
            {
                int errno = Marshal.GetLastPInvokeError();
                throw new UnsafeCredentialFileException(MapRenameErrno(errno));
            }

            renamed = true;

            int attempts = 0;
            int syncError;
            do
            {
                syncError = _fsync(GetDescriptor(parentDir));
            }
            while (syncError == PosixConstants.ErrnoIntr && ++attempts < 64 && !cancellationToken.IsCancellationRequested);

            if (syncError == PosixConstants.ErrnoIntr)
            {
                EnsureNotCanceled(cancellationToken);
            }

            // Some filesystems cannot sync directories. Other failures leave durability unknown.
            if (syncError is not (0 or PosixConstants.ErrnoInvalid or PosixConstants.ErrnoReadOnly)
                && syncError != PosixConstants.ErrnoOperationNotSupported && syncError != PosixConstants.ErrnoNotSupported)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
            }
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
            if (!renamed)
            {
                try
                {
                    for (int attempt = 0; attempt < 64; attempt++)
                    {
                        if (_unlinkAt(GetDescriptor(parentDir), tempFileName) != PosixConstants.ErrnoIntr)
                        {
                            break;
                        }
                    }
                }
                catch (Exception)
                {
                    // Best effort while unwinding. Preserve the originating write failure.
                }
            }
        }
    }

    /// <summary>
    /// Verifies an already-open credential-file handle for regular-file type, effective owner,
    /// owner read/write bits (checked before any repair branch even as UID 0), exact <c>0600</c> mode
    /// (with explicit-policy-only handle repair), and maximum byte size.
    /// </summary>
    /// <param name="handle">The open file handle.</param>
    /// <param name="policy">The permission enforcement policy.</param>
    /// <param name="maxBytes">The maximum permitted byte length.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The verified <see cref="UnixStatInfo"/>.</returns>
    internal UnixStatInfo VerifyOpenHandle(
        SafeFileHandle handle,
        CredentialFilePermissionPolicy policy,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        EnsureNotCanceled(cancellationToken);

        UnixStatInfo stat = GetHandleStat(handle);
        if (!stat.IsRegularFile)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.NonRegularFile);
        }

        uint effectiveUid = _getEffectiveUid();
        if (stat.Uid != effectiveUid)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.WrongOwner);
        }

        // CRITICAL: Check missing owner read/write bits (e.g. 0000, 0200, 0400) BEFORE any repair branch
        // so UID 0 (root) cannot bypass OwnerAccessDenied via RepairUnsafePermissions.
        if ((stat.PermissionBits & OwnerReadWriteBits) != OwnerReadWriteBits)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.OwnerAccessDenied);
        }

        if (stat.PermissionBits != OwnerReadWriteBits)
        {
            if (policy != CredentialFilePermissionPolicy.RepairUnsafePermissions)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.UnsafePermissions);
            }

            if (stat.Size < 0 || stat.Size > maxBytes)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.FileTooLarge);
            }

            EnsureNotCanceled(cancellationToken);
            int chmodError = ApplyHandleChmod(handle, OwnerReadWriteBits);
            if (chmodError != 0)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.RepairFailed);
            }

            EnsureNotCanceled(cancellationToken);
            stat = GetHandleStat(handle);
            if (!stat.IsRegularFile
                || stat.Uid != effectiveUid
                || stat.PermissionBits != OwnerReadWriteBits)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.RepairFailed);
            }
        }

        if (stat.Size < 0 || stat.Size > maxBytes)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.FileTooLarge);
        }

        return stat;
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

        (string[] parentSegments, string fileName) = ParseUnixPath(path);

        using SafeFileHandle? parentDir = OpenParentDirectory(parentSegments, createMissing: false, allowMissing, cancellationToken);
        if (parentDir is null)
        {
            return null;
        }

        using SafeFileHandle? fileHandle = OpenTargetForRead(parentDir, fileName, allowMissing, cancellationToken);
        if (fileHandle is null)
        {
            return null;
        }

        UnixStatInfo stat = VerifyOpenHandle(fileHandle, policy, maxBytes, cancellationToken);

        byte[] buffer = new byte[Math.Min(maxBytes + 1, Math.Max(ReadChunkSize, (int)stat.Size + 1))];
        byte[] chunk = new byte[ReadChunkSize];
        int totalRead = 0;

        try
        {
            using FileStream stream = new(fileHandle, FileAccess.Read, ReadChunkSize, isAsync: false);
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

    private void EnsureTempHandleIsOwnerOnlyBeforeWrite(
        SafeFileHandle tempHandle,
        uint effectiveUid,
        CancellationToken cancellationToken)
    {
        EnsureNotCanceled(cancellationToken);
        UnixStatInfo stat = GetHandleStat(tempHandle);
        if (!stat.IsRegularFile)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.NonRegularFile);
        }

        if (stat.Uid != effectiveUid)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.WrongOwner);
        }

        if (stat.PermissionBits != OwnerReadWriteBits)
        {
            // Never tolerate any group, world, execute, or special bit on the freshly created temp file.
            if ((stat.PermissionBits & ~OwnerReadWriteBits) != 0)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.UnsafePermissions);
            }

            // Only if an unusual restrictive umask stripped owner read/write on the empty temp fd,
            // restore 0600 on the empty fd BEFORE any secret byte is written.
            if (ApplyHandleChmod(tempHandle, OwnerReadWriteBits) != 0)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.RepairFailed);
            }

            stat = GetHandleStat(tempHandle);
            if (!stat.IsRegularFile || stat.Uid != effectiveUid || stat.PermissionBits != OwnerReadWriteBits)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.UnsafePermissions);
            }
        }
    }

    private void VerifyStagingDirectory(SafeFileHandle directory, uint uid)
    {
        UnixStatInfo stat = ReadNativeStat(directory);
        const uint otherWriters = (uint)(UnixFileMode.GroupWrite | UnixFileMode.OtherWrite);
        if (stat.Uid != uid)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.WrongOwner);
        }

        if (!stat.IsDirectory || (stat.Mode & otherWriters) != 0)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.UnsafePermissions);
        }
    }

    private void ValidateTargetBeforeReplace(
        SafeFileHandle parentDir,
        string fileName,
        CredentialFilePermissionPolicy policy,
        CancellationToken cancellationToken)
    {
        using SafeFileHandle? target = OpenTargetForRead(parentDir, fileName, allowMissing: true, cancellationToken);
        if (target is not null)
        {
            // No content is read from the destination. Only the replacement has a size limit.
            _ = VerifyOpenHandle(target, policy, long.MaxValue, cancellationToken);
        }
    }

    private SafeFileHandle? OpenParentDirectory(
        string[] parentSegments,
        bool createMissing,
        bool allowMissing,
        CancellationToken cancellationToken)
    {
        int rootFd = OpenAtRetryOnIntr(
            PosixConstants.AtFdCwd,
            "/",
            PosixConstants.OpenReadOnly | PosixConstants.OpenDirectory | PosixConstants.OpenCloseOnExec,
            cancellationToken);

        if (rootFd < 0)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }

        SafeFileHandle current = new(new IntPtr(rootFd), ownsHandle: true);
        try
        {
            for (int i = 0; i < parentSegments.Length; i++)
            {
                EnsureNotCanceled(cancellationToken);
                string segment = parentSegments[i];

                // On macOS, top-level /var, /tmp, and /etc are system symlinks to /private/{var,tmp,etc}.
                if (i == 0
                    && OperatingSystem.IsMacOS()
                    && (string.Equals(segment, "var", StringComparison.Ordinal)
                        || string.Equals(segment, "tmp", StringComparison.Ordinal)
                        || string.Equals(segment, "etc", StringComparison.Ordinal)))
                {
                    SafeFileHandle? privateDir = StepIntoDirectory(current, "private", createMissing: false, allowMissing, cancellationToken);
                    current.Dispose();
                    if (privateDir is null)
                    {
                        return null;
                    }

                    current = privateDir;
                }

                SafeFileHandle? next = StepIntoDirectory(current, segment, createMissing, allowMissing, cancellationToken);
                current.Dispose();
                if (next is null)
                {
                    return null;
                }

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

    private SafeFileHandle? StepIntoDirectory(
        SafeFileHandle parentDir,
        string segment,
        bool createMissing,
        bool allowMissing,
        CancellationToken cancellationToken)
    {
        int dirFlags = PosixConstants.OpenReadOnly
            | PosixConstants.OpenDirectory
            | PosixConstants.OpenNoFollow
            | PosixConstants.OpenCloseOnExec;

        int nextFd = OpenAtRetryOnIntr(GetDescriptor(parentDir), segment, dirFlags, cancellationToken);
        if (nextFd >= 0)
        {
            return new SafeFileHandle(new IntPtr(nextFd), ownsHandle: true);
        }

        int errno = Marshal.GetLastPInvokeError();
        if (errno == PosixConstants.ErrnoNoEntry)
        {
            if (createMissing)
            {
                return CreateAndOpenPrivateDirectory(parentDir, segment, dirFlags, cancellationToken);
            }

            if (allowMissing)
            {
                return null;
            }

            throw new UnsafeCredentialFileException(CredentialFileFailureReason.NotFound);
        }

        if (errno == PosixConstants.ErrnoLoop)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.SymlinkOrReparsePoint);
        }

        if (errno == PosixConstants.ErrnoNotDir)
        {
            if (TryFstatAtNoFollow(parentDir, segment, out UnixStatInfo entryStat, out _) && entryStat.IsSymlink)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.SymlinkOrReparsePoint);
            }

            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
        }

        if (errno == PosixConstants.ErrnoAccess || errno == PosixConstants.ErrnoPerm)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.OwnerAccessDenied);
        }

        throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
    }

    private SafeFileHandle CreateAndOpenPrivateDirectory(
        SafeFileHandle parentDir,
        string segment,
        int dirFlags,
        CancellationToken cancellationToken)
    {
        EnsureNotCanceled(cancellationToken);
        bool created = UnixCredentialNativeMethods.MkdirAt(
            GetDescriptor(parentDir),
            segment,
            CredentialFileConstants.RequiredDirectoryModeBits) == 0;

        if (!created)
        {
            int mkdirErrno = Marshal.GetLastPInvokeError();
            if (mkdirErrno != PosixConstants.ErrnoExist)
            {
                throw new UnsafeCredentialFileException(
                    mkdirErrno == PosixConstants.ErrnoAccess || mkdirErrno == PosixConstants.ErrnoPerm
                        ? CredentialFileFailureReason.OwnerAccessDenied
                        : CredentialFileFailureReason.IoFailure);
            }
        }

        int fd = OpenAtRetryOnIntr(GetDescriptor(parentDir), segment, dirFlags, cancellationToken);
        if (fd < 0)
        {
            int openErrno = Marshal.GetLastPInvokeError();
            if (openErrno == PosixConstants.ErrnoLoop)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.SymlinkOrReparsePoint);
            }

            throw new UnsafeCredentialFileException(
                openErrno == PosixConstants.ErrnoAccess || openErrno == PosixConstants.ErrnoPerm
                    ? CredentialFileFailureReason.OwnerAccessDenied
                    : CredentialFileFailureReason.IoFailure);
        }

        SafeFileHandle dirHandle = new(new IntPtr(fd), ownsHandle: true);
        if (created)
        {
            try
            {
                if (ApplyHandleChmod(dirHandle, CredentialFileConstants.RequiredDirectoryModeBits) != 0)
                {
                    throw new UnsafeCredentialFileException(CredentialFileFailureReason.RepairFailed);
                }

                UnixStatInfo dirStat = GetHandleStat(dirHandle);
                if (!dirStat.IsDirectory
                    || dirStat.Uid != _getEffectiveUid()
                    || dirStat.PermissionBits != CredentialFileConstants.RequiredDirectoryModeBits)
                {
                    throw new UnsafeCredentialFileException(CredentialFileFailureReason.UnsafePermissions);
                }
            }
            catch
            {
                dirHandle.Dispose();
                throw;
            }
        }

        return dirHandle;
    }

    private SafeFileHandle? OpenTargetForRead(
        SafeFileHandle parentDir,
        string fileName,
        bool allowMissing,
        CancellationToken cancellationToken)
    {
        int flags = PosixConstants.OpenReadOnly
            | PosixConstants.OpenNoFollow
            | PosixConstants.OpenNonBlock
            | PosixConstants.OpenCloseOnExec;

        _beforeOpenTarget?.Invoke();

        int fd = OpenAtRetryOnIntr(GetDescriptor(parentDir), fileName, flags, cancellationToken);
        if (fd >= 0)
        {
            return new SafeFileHandle(new IntPtr(fd), ownsHandle: true);
        }

        int errno = Marshal.GetLastPInvokeError();
        if (errno == PosixConstants.ErrnoNoEntry)
        {
            if (allowMissing)
            {
                return null;
            }

            throw new UnsafeCredentialFileException(CredentialFileFailureReason.NotFound);
        }

        if (errno == PosixConstants.ErrnoLoop)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.SymlinkOrReparsePoint);
        }

        if (errno == PosixConstants.ErrnoIsDir || errno == PosixConstants.ErrnoNxio)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.NonRegularFile);
        }

        if (errno == PosixConstants.ErrnoAccess || errno == PosixConstants.ErrnoPerm)
        {
            if (TryFstatAtNoFollow(parentDir, fileName, out UnixStatInfo entryStat, out _))
            {
                if (entryStat.IsSymlink)
                {
                    throw new UnsafeCredentialFileException(CredentialFileFailureReason.SymlinkOrReparsePoint);
                }

                if (!entryStat.IsRegularFile)
                {
                    throw new UnsafeCredentialFileException(CredentialFileFailureReason.NonRegularFile);
                }

                if (entryStat.Uid != _getEffectiveUid())
                {
                    throw new UnsafeCredentialFileException(CredentialFileFailureReason.WrongOwner);
                }
            }

            throw new UnsafeCredentialFileException(CredentialFileFailureReason.OwnerAccessDenied);
        }

        throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
    }

    private UnixStatInfo GetHandleStat(SafeFileHandle handle)
    {
        if (_fstatOverride is not null)
        {
            return _fstatOverride(handle);
        }

        return ReadNativeStat(handle);
    }

    private static (IntPtr Handle, int Error, Action<IntPtr> Free) ProbeDarwinAcl(int fd)
    {
        IntPtr acl = UnixCredentialNativeMethods.GetAcl(fd);
        return (acl, Marshal.GetLastPInvokeError(), static handle => UnixCredentialNativeMethods.FreeAcl(handle));
    }

    private UnixStatInfo ReadNativeStat(SafeFileHandle handle)
    {
        byte[] buffer = new byte[StatBufferLength];
        int fd = GetDescriptor(handle);
        if (_aclProbe is not null)
        {
            // Darwin extended ACLs are independent of mode. Never chmod through one.
            (IntPtr acl, int errno, Action<IntPtr> free) = _aclProbe(fd);
            if (acl != IntPtr.Zero)
            {
                free(acl);
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.UnsafeAcl);
            }

            if (errno != PosixConstants.ErrnoNoEntry)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
            }
        }

        if (!UnixCredentialNativeMethods.TryFstat(fd, buffer, out _))
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }

        UnixStatInfo stat = ParseStatBuffer(buffer);

        // Cross-check the open handle's UnixFileMode via the .NET runtime when running on Unix.
        if (!OperatingSystem.IsWindows())
        {
            UnixFileMode managedMode = GetManagedUnixFileMode(handle);
            if (((uint)managedMode & UnixStatInfo.PermissionMask) != stat.PermissionBits)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
            }
        }

        return stat;
    }

    [UnsupportedOSPlatform("windows")]
    private static UnixFileMode GetManagedUnixFileMode(SafeFileHandle handle)
        => File.GetUnixFileMode(handle);

    private int ApplyHandleChmod(SafeFileHandle handle, uint modeBits)
    {
        if (_fchmodOverride is not null)
        {
            return _fchmodOverride(handle, modeBits);
        }

        return UnixCredentialNativeMethods.Fchmod(GetDescriptor(handle), modeBits) == 0
            ? 0
            : Math.Max(1, Marshal.GetLastPInvokeError());
    }

    private static bool TryFstatAtNoFollow(
        SafeFileHandle parentDir,
        string name,
        out UnixStatInfo stat,
        out int errno)
    {
        byte[] buffer = new byte[StatBufferLength];
        if (!UnixCredentialNativeMethods.TryFstatAt(GetDescriptor(parentDir), name, buffer, PosixConstants.AtSymlinkNoFollow, out errno))
        {
            stat = default;
            return false;
        }

        stat = ParseStatBuffer(buffer);
        return true;
    }

    private static UnixStatInfo ParseStatBuffer(byte[] buffer)
    {
        ulong inode = BinaryPrimitives.ReadUInt64LittleEndian(buffer.AsSpan(8, 8));
        ulong device = BinaryPrimitives.ReadUInt64LittleEndian(buffer);
        if (OperatingSystem.IsMacOS())
        {
            uint mode = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(4, 2));
            uint uid = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(16, 4));
            long size = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(96, 8));
            return new UnixStatInfo(mode, uid, size, BinaryPrimitives.ReadUInt32LittleEndian(buffer), inode);
        }

        if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
        {
            uint mode = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(16, 4));
            uint uid = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(24, 4));
            long size = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(48, 8));
            return new UnixStatInfo(mode, uid, size, device, inode);
        }

        // Linux x86_64 struct stat layout: st_mode @ 24 (uint), st_uid @ 28 (uint), st_size @ 48 (long).
        uint x64Mode = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(24, 4));
        uint x64Uid = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(28, 4));
        long x64Size = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(48, 8));
        return new UnixStatInfo(x64Mode, x64Uid, x64Size, device, inode);
    }

    private static (string[] ParentSegments, string FileName) ParseUnixPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0', StringComparison.Ordinal))
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
        }

        if (path.EndsWith('/', StringComparison.Ordinal))
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
        }

        if (!fullPath.StartsWith('/', StringComparison.Ordinal) || fullPath.EndsWith('/', StringComparison.Ordinal))
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
        }

        string[] parts = fullPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
        }

        string fileName = parts[^1];
        if (string.IsNullOrEmpty(fileName) || fileName is "." or "..")
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
        }

        string[] parents = parts.Length > 1 ? parts[..^1] : [];
        return (parents, fileName);
    }

    private static int OpenAtRetryOnIntr(
        int dirFd,
        string name,
        int flags,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            EnsureNotCanceled(cancellationToken);
            int fd = UnixCredentialNativeMethods.OpenAt(dirFd, name, flags);
            if (fd >= 0)
            {
                return fd;
            }

            int errno = Marshal.GetLastPInvokeError();
            if (errno != PosixConstants.ErrnoIntr)
            {
                return -1;
            }
        }
    }

    private static int GetDescriptor(SafeFileHandle handle)
    {
        if (handle.IsInvalid || handle.IsClosed)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }

        return checked((int)handle.DangerousGetHandle());
    }

    private static void EnsureNotCanceled(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.Canceled);
        }
    }

    private static CredentialFileFailureReason MapOpenWriteErrno(int errno)
    {
        if (errno == PosixConstants.ErrnoLoop)
        {
            return CredentialFileFailureReason.SymlinkOrReparsePoint;
        }

        if (errno == PosixConstants.ErrnoAccess || errno == PosixConstants.ErrnoPerm)
        {
            return CredentialFileFailureReason.OwnerAccessDenied;
        }

        return CredentialFileFailureReason.IoFailure;
    }

    private static CredentialFileFailureReason MapRenameErrno(int errno)
    {
        if (errno == PosixConstants.ErrnoIsDir)
        {
            return CredentialFileFailureReason.NonRegularFile;
        }

        if (errno == PosixConstants.ErrnoAccess || errno == PosixConstants.ErrnoPerm)
        {
            return CredentialFileFailureReason.OwnerAccessDenied;
        }

        return CredentialFileFailureReason.IoFailure;
    }
}
