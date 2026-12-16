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

    /// <summary>
    /// Initializes a new instance of the <see cref="UnixCredentialFilePlatform"/> class.
    /// </summary>
    /// <param name="getEffectiveUid">Optional seam overriding POSIX <c>geteuid()</c> for hermetic tests.</param>
    /// <param name="fstatOverride">Optional seam overriding handle <c>fstat</c> metadata for hermetic tests.</param>
    /// <param name="fchmodOverride">Optional seam overriding handle <c>fchmod</c> (returns 0 on success or errno on failure).</param>
    /// <param name="beforeOpenTarget">Optional hook invoked immediately before <c>openat(O_NOFOLLOW)</c> for swap-race tests.</param>
    public UnixCredentialFilePlatform(
        Func<uint>? getEffectiveUid = null,
        Func<SafeFileHandle, UnixStatInfo>? fstatOverride = null,
        Func<SafeFileHandle, uint, int>? fchmodOverride = null,
        Action? beforeOpenTarget = null)
    {
        _getEffectiveUid = getEffectiveUid ?? NativeMethods.GetEffectiveUid;
        _fstatOverride = fstatOverride;
        _fchmodOverride = fchmodOverride;
        _beforeOpenTarget = beforeOpenTarget;
    }

    /// <summary>Gets the current process effective Unix user identifier (<c>geteuid()</c>).</summary>
    /// <returns>The effective Unix user ID.</returns>
    internal static uint GetCurrentEffectiveUid() => NativeMethods.GetEffectiveUid();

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
        CancellationToken cancellationToken)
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
        ValidateTargetBeforeReplace(parentDir, fileName, effectiveUid);

        string tempFileName = $".{fileName}.{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12))}.tmp";
        int tempFd = NativeMethods.OpenAtCreate(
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
            using (SafeFileHandle tempHandle = new(new IntPtr(tempFd), ownsHandle: true))
            {
                EnsureTempHandleIsOwnerOnlyBeforeWrite(tempHandle, effectiveUid, cancellationToken);

                using FileStream stream = new(tempHandle, FileAccess.Write, ReadChunkSize, isAsync: false);
                byte[] chunkBuffer = new byte[Math.Min(ReadChunkSize, Math.Max(1, content.Length))];
                try
                {
                    int offset = 0;
                    while (offset < content.Length)
                    {
                        EnsureNotCanceled(cancellationToken);
                        int count = Math.Min(chunkBuffer.Length, content.Length - offset);
                        content.Slice(offset, count).CopyTo(chunkBuffer);
                        stream.Write(chunkBuffer, 0, count);
                        offset += count;
                    }

                    EnsureNotCanceled(cancellationToken);
                    stream.Flush(flushToDisk: true);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(chunkBuffer);
                }

                // Re-verify the handle still satisfies 0600 regular owner-only invariants before publishing.
                UnixStatInfo postWriteStat = GetHandleStat(tempHandle);
                if (!postWriteStat.IsRegularFile
                    || postWriteStat.Uid != effectiveUid
                    || postWriteStat.PermissionBits != OwnerReadWriteBits)
                {
                    throw new UnsafeCredentialFileException(CredentialFileFailureReason.UnsafePermissions);
                }
            }

            EnsureNotCanceled(cancellationToken);
            ValidateTargetBeforeReplace(parentDir, fileName, effectiveUid);

            if (NativeMethods.RenameAt(GetDescriptor(parentDir), tempFileName, GetDescriptor(parentDir), fileName) != 0)
            {
                int errno = Marshal.GetLastPInvokeError();
                throw new UnsafeCredentialFileException(MapRenameErrno(errno));
            }

            renamed = true;

            // Best-effort directory fsync so the atomic rename is durable.
            _ = NativeMethods.Fsync(GetDescriptor(parentDir));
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
                _ = NativeMethods.UnlinkAt(GetDescriptor(parentDir), tempFileName, 0);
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
        int maxBytes,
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

    private static void ValidateTargetBeforeReplace(SafeFileHandle parentDir, string fileName, uint effectiveUid)
    {
        if (TryFstatAtNoFollow(parentDir, fileName, out UnixStatInfo targetStat, out int errno))
        {
            if (targetStat.IsSymlink)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.SymlinkOrReparsePoint);
            }

            if (!targetStat.IsRegularFile)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.NonRegularFile);
            }

            if (targetStat.Uid != effectiveUid)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.WrongOwner);
            }

            return;
        }

        if (errno == PosixConstants.ErrnoNoEntry)
        {
            return;
        }

        if (errno == PosixConstants.ErrnoLoop)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.SymlinkOrReparsePoint);
        }

        if (errno == PosixConstants.ErrnoAccess || errno == PosixConstants.ErrnoPerm)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.OwnerAccessDenied);
        }

        throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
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
        bool created = NativeMethods.MkdirAt(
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

        byte[] buffer = new byte[StatBufferLength];
        int fd = GetDescriptor(handle);
        if (!NativeMethods.TryFstat(fd, buffer, out _))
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

        return NativeMethods.Fchmod(GetDescriptor(handle), modeBits) == 0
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
        if (!NativeMethods.TryFstatAt(GetDescriptor(parentDir), name, buffer, PosixConstants.AtSymlinkNoFollow, out errno))
        {
            stat = default;
            return false;
        }

        stat = ParseStatBuffer(buffer);
        return true;
    }

    private static UnixStatInfo ParseStatBuffer(byte[] buffer)
    {
        if (OperatingSystem.IsMacOS())
        {
            uint mode = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(4, 2));
            uint uid = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(16, 4));
            long size = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(96, 8));
            return new UnixStatInfo(mode, uid, size);
        }

        if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
        {
            uint mode = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(16, 4));
            uint uid = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(24, 4));
            long size = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(48, 8));
            return new UnixStatInfo(mode, uid, size);
        }

        // Linux x86_64 struct stat layout: st_mode @ 24 (uint), st_uid @ 28 (uint), st_size @ 48 (long).
        uint x64Mode = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(24, 4));
        uint x64Uid = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(28, 4));
        long x64Size = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(48, 8));
        return new UnixStatInfo(x64Mode, x64Uid, x64Size);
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
            int fd = NativeMethods.OpenAt(dirFd, name, flags);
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

    private static class PosixConstants
    {
        public static readonly bool IsMac = OperatingSystem.IsMacOS();
        public static readonly bool IsLinuxArm64 =
            OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

        public static readonly int AtFdCwd = IsMac ? -2 : -100;
        public static readonly int AtSymlinkNoFollow = IsMac ? 0x0020 : 0x0100;

        public const int OpenReadOnly = 0;
        public const int OpenWriteOnly = 1;
        public static readonly int OpenCreate = IsMac ? 0x0200 : 0x0040;
        public static readonly int OpenExclusive = IsMac ? 0x0800 : 0x0080;
        public static readonly int OpenNonBlock = IsMac ? 0x0004 : 0x0800;
        public static readonly int OpenDirectory = IsMac ? 0x100000 : (IsLinuxArm64 ? 0x04000 : 0x10000);
        public static readonly int OpenNoFollow = IsMac ? 0x0100 : (IsLinuxArm64 ? 0x08000 : 0x20000);
        public static readonly int OpenCloseOnExec = IsMac ? 0x1000000 : 0x80000;

        public const int ErrnoPerm = 1;
        public const int ErrnoNoEntry = 2;
        public const int ErrnoIntr = 4;
        public const int ErrnoNxio = 6;
        public const int ErrnoAccess = 13;
        public const int ErrnoExist = 17;
        public const int ErrnoNotDir = 20;
        public const int ErrnoIsDir = 21;
        public static readonly int ErrnoLoop = IsMac ? 62 : 40;
    }

    private static class NativeMethods
    {
        private const string LibC = "libc";

        // Linux glibc < 2.33 legacy __fxstat/__fxstatat version tag: 0 on ARM64, 1 on x64.
        private static readonly int LinuxLegacyStatVersion =
            RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? 0 : 1;

        public static uint GetEffectiveUid() => GetEuidNative();

        public static int OpenAt(int dirFd, string path, int flags)
            => OpenAtNoModeNative(dirFd, path, flags);

        public static int OpenAtCreate(int dirFd, string path, int flags, uint mode)
        {
            if (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
            {
                return OpenAtCreateMacArm64Native(dirFd, path, flags, 0, 0, 0, 0, 0, mode);
            }

            return OpenAtCreateNative(dirFd, path, flags, mode);
        }

        public static int MkdirAt(int dirFd, string path, uint mode)
            => MkdirAtNative(dirFd, path, mode);

        public static int Fchmod(int fd, uint mode)
            => FchmodNative(fd, mode);

        public static int RenameAt(int oldDirFd, string oldPath, int newDirFd, string newPath)
            => RenameAtNative(oldDirFd, oldPath, newDirFd, newPath);

        public static int UnlinkAt(int dirFd, string path, int flags)
            => UnlinkAtNative(dirFd, path, flags);

        public static int Fsync(int fd)
            => FsyncNative(fd);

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
}
