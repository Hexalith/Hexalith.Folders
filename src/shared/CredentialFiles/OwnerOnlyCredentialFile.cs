using System;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>
/// Single-source-of-truth owner-only credential-file primitive enforcing atomic <c>0600</c> creation,
/// replacement, and restoration alongside handle-verified fail-closed startup and read checks.
/// Every failure throws <see cref="UnsafeCredentialFileException"/> with only the constant metadata-only
/// diagnostic message and never exposes secrets, tokens, keys, local paths, or raw OS error text.
/// </summary>
internal static class OwnerOnlyCredentialFile
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly ICredentialFilePlatform DefaultPlatform = OperatingSystem.IsWindows()
        ? new WindowsCredentialFilePlatform(new NativeWindowsAclStore())
        : new UnixCredentialFilePlatform();

    /// <summary>
    /// Verifies and reads all bytes from an existing credential file.
    /// </summary>
    /// <param name="path">The target credential-file path.</param>
    /// <param name="policy">The permission enforcement policy (defaults to <see cref="CredentialFilePermissionPolicy.FailClosed"/>).</param>
    /// <param name="maxBytes">The maximum permitted file size in bytes (defaults to 64 KiB).</param>
    /// <param name="timeout">Optional operation timeout budget (defaults to 5 seconds).</param>
    /// <param name="cancellationToken">A caller cancellation token.</param>
    /// <param name="platform">Optional platform seam for hermetic tests.</param>
    /// <returns>The verified raw file bytes.</returns>
    public static byte[] ReadBytes(
        string path,
        CredentialFilePermissionPolicy policy = CredentialFilePermissionPolicy.FailClosed,
        int maxBytes = CredentialFileConstants.DefaultMaxFileSizeBytes,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        ICredentialFilePlatform? platform = null)
        => ExecuteWithTimeout(
            timeout,
            cancellationToken,
            token => (platform ?? DefaultPlatform).ReadAllBytes(path, policy, maxBytes, token));

    /// <summary>
    /// Verifies and reads all bytes from a credential file, or returns <see langword="null"/> when the file does not exist.
    /// </summary>
    /// <param name="path">The target credential-file path.</param>
    /// <param name="policy">The permission enforcement policy (defaults to <see cref="CredentialFilePermissionPolicy.FailClosed"/>).</param>
    /// <param name="maxBytes">The maximum permitted file size in bytes (defaults to 64 KiB).</param>
    /// <param name="timeout">Optional operation timeout budget (defaults to 5 seconds).</param>
    /// <param name="cancellationToken">A caller cancellation token.</param>
    /// <param name="platform">Optional platform seam for hermetic tests.</param>
    /// <returns>The verified raw file bytes, or <see langword="null"/> when absent.</returns>
    public static byte[]? ReadBytesOrNull(
        string path,
        CredentialFilePermissionPolicy policy = CredentialFilePermissionPolicy.FailClosed,
        int maxBytes = CredentialFileConstants.DefaultMaxFileSizeBytes,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        ICredentialFilePlatform? platform = null)
        => ExecuteWithTimeout(
            timeout,
            cancellationToken,
            token => (platform ?? DefaultPlatform).ReadAllBytesOrNull(path, policy, maxBytes, token));

    /// <summary>
    /// Verifies and reads BOM-aware text from an existing credential file, zeroizing intermediate byte buffers.
    /// </summary>
    /// <param name="path">The target credential-file path.</param>
    /// <param name="policy">The permission enforcement policy (defaults to <see cref="CredentialFilePermissionPolicy.FailClosed"/>).</param>
    /// <param name="maxBytes">The maximum permitted file size in bytes (defaults to 64 KiB).</param>
    /// <param name="timeout">Optional operation timeout budget (defaults to 5 seconds).</param>
    /// <param name="cancellationToken">A caller cancellation token.</param>
    /// <param name="platform">Optional platform seam for hermetic tests.</param>
    /// <returns>The decoded file text.</returns>
    public static string ReadText(
        string path,
        CredentialFilePermissionPolicy policy = CredentialFilePermissionPolicy.FailClosed,
        int maxBytes = CredentialFileConstants.DefaultMaxFileSizeBytes,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        ICredentialFilePlatform? platform = null)
    {
        byte[] bytes = ReadBytes(path, policy, maxBytes, timeout, cancellationToken, platform);
        try
        {
            return DecodeText(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>
    /// Verifies and reads BOM-aware text from a credential file, or returns <see langword="null"/> when absent.
    /// </summary>
    /// <param name="path">The target credential-file path.</param>
    /// <param name="policy">The permission enforcement policy (defaults to <see cref="CredentialFilePermissionPolicy.FailClosed"/>).</param>
    /// <param name="maxBytes">The maximum permitted file size in bytes (defaults to 64 KiB).</param>
    /// <param name="timeout">Optional operation timeout budget (defaults to 5 seconds).</param>
    /// <param name="cancellationToken">A caller cancellation token.</param>
    /// <param name="platform">Optional platform seam for hermetic tests.</param>
    /// <returns>The decoded file text, or <see langword="null"/> when absent.</returns>
    public static string? ReadTextOrNull(
        string path,
        CredentialFilePermissionPolicy policy = CredentialFilePermissionPolicy.FailClosed,
        int maxBytes = CredentialFileConstants.DefaultMaxFileSizeBytes,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        ICredentialFilePlatform? platform = null)
    {
        byte[]? bytes = ReadBytesOrNull(path, policy, maxBytes, timeout, cancellationToken, platform);
        if (bytes is null)
        {
            return null;
        }

        try
        {
            return DecodeText(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>
    /// Validates an existing credential file on its open handle without returning secret bytes.
    /// </summary>
    /// <param name="path">The target credential-file path.</param>
    /// <param name="policy">The permission enforcement policy (defaults to <see cref="CredentialFilePermissionPolicy.FailClosed"/>).</param>
    /// <param name="allowMissing">Whether an absent file is permitted without throwing.</param>
    /// <param name="maxBytes">The maximum permitted file size in bytes (defaults to 64 KiB).</param>
    /// <param name="timeout">Optional operation timeout budget (defaults to 5 seconds).</param>
    /// <param name="cancellationToken">A caller cancellation token.</param>
    /// <param name="platform">Optional platform seam for hermetic tests.</param>
    public static void ValidateExisting(
        string path,
        CredentialFilePermissionPolicy policy = CredentialFilePermissionPolicy.FailClosed,
        bool allowMissing = false,
        int maxBytes = CredentialFileConstants.DefaultMaxFileSizeBytes,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        ICredentialFilePlatform? platform = null)
        => ExecuteWithTimeout(
            timeout,
            cancellationToken,
            token =>
            {
                (platform ?? DefaultPlatform).ValidateExisting(path, policy, maxBytes, allowMissing, token);
                return true;
            });

    /// <summary>
    /// Creates, replaces, or restores a credential file atomically with owner-only permissions established
    /// before secret bytes are written.
    /// </summary>
    /// <param name="path">The target credential-file path.</param>
    /// <param name="content">The raw bytes to write.</param>
    /// <param name="maxBytes">The maximum permitted file size in bytes (defaults to 64 KiB).</param>
    /// <param name="timeout">Optional operation timeout budget (defaults to 5 seconds).</param>
    /// <param name="cancellationToken">A caller cancellation token.</param>
    /// <param name="policy">Permission policy for an existing destination.</param>
    /// <param name="platform">Optional platform seam for hermetic tests.</param>
    public static void WriteBytesAtomic(
        string path,
        ReadOnlySpan<byte> content,
        int maxBytes = CredentialFileConstants.DefaultMaxFileSizeBytes,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        ICredentialFilePlatform? platform = null,
        CredentialFilePermissionPolicy policy = CredentialFilePermissionPolicy.FailClosed)
    {
        ValidateWrite(maxBytes, timeout, cancellationToken);
        if (content.Length > maxBytes)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.FileTooLarge);
        }

        // A timed-out native write may still own its input after this call returns.
        WriteOwnedBuffer(path, content.ToArray(), maxBytes, timeout, cancellationToken, platform ?? DefaultPlatform, policy);
    }

    /// <summary>Takes ownership of a validated write buffer until its native write finishes, including late completion.</summary>
    internal static void WriteOwnedBuffer(string path, byte[] owned, int maxBytes, TimeSpan? timeout,
        CancellationToken cancellationToken, ICredentialFilePlatform platform, CredentialFilePermissionPolicy policy)
    {
        ExecuteWithTimeout(timeout, cancellationToken, token =>
        {
            platform.WriteAllBytesAtomic(path, owned, maxBytes, token, policy);
            return true;
        }, owned);
    }

    /// <summary>
    /// Creates, replaces, or restores a UTF-8 credential file atomically with owner-only permissions,
    /// zeroizing temporary encoded byte buffers in a <c>finally</c> block.
    /// </summary>
    /// <param name="path">The target credential-file path.</param>
    /// <param name="content">The UTF-8 text to persist.</param>
    /// <param name="maxBytes">The maximum permitted file size in bytes (defaults to 64 KiB).</param>
    /// <param name="timeout">Optional operation timeout budget (defaults to 5 seconds).</param>
    /// <param name="cancellationToken">A caller cancellation token.</param>
    /// <param name="policy">Permission policy for an existing destination.</param>
    /// <param name="platform">Optional platform seam for hermetic tests.</param>
    public static void WriteTextAtomic(
        string path,
        string content,
        int maxBytes = CredentialFileConstants.DefaultMaxFileSizeBytes,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        ICredentialFilePlatform? platform = null,
        CredentialFilePermissionPolicy policy = CredentialFilePermissionPolicy.FailClosed)
    {
        if (content is null)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
        }

        ValidateWrite(maxBytes, timeout, cancellationToken);
        byte[] encoded;
        try
        {
            if (content.Length > maxBytes || Utf8NoBom.GetByteCount(content) > maxBytes)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.FileTooLarge);
            }

            encoded = Utf8NoBom.GetBytes(content);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.FileTooLarge);
        }
        catch (EncoderFallbackException)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
        }

        WriteOwnedBuffer(path, encoded, maxBytes, timeout, cancellationToken, platform ?? DefaultPlatform, policy);
    }

    private static void ValidateWrite(int maxBytes, TimeSpan? timeout, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.Canceled);
        }

        if (timeout <= TimeSpan.Zero)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.TimedOut);
        }

        if (maxBytes <= 0)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
        }
    }

    // Bound the number of outstanding native calls even if a mount stops responding.
    private static readonly SemaphoreSlim IoSlots = new(16, 16);

    /// <summary>Bounds provider metadata and notification setup just like credential reads.</summary>
    internal static T WithIoDeadline<T>(
        Func<CancellationToken, T> operation,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        => ExecuteWithTimeout(timeout, cancellationToken, operation);

    private static T ExecuteWithTimeout<T>(
        TimeSpan? timeout,
        CancellationToken cancellationToken,
        Func<CancellationToken, T> action,
        byte[]? writeBuffer = null)
    {
        TimeSpan budget = timeout ?? CredentialFileConstants.DefaultTimeout;
        long started = Stopwatch.GetTimestamp();
        CancellationTokenSource? deadline = null;
        Task<T>? operation = null;
        bool acquired = false;
        bool accepted = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (budget <= TimeSpan.Zero || !IoSlots.Wait(budget, cancellationToken))
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.TimedOut);
            }

            acquired = true;
            deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            TimeSpan remaining = budget - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.TimedOut);
            }

            deadline.CancelAfter(remaining);
            operation = Task.Factory.StartNew(() =>
            {
                deadline.Token.ThrowIfCancellationRequested();
                return action(deadline.Token);
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            // Wait with a wall-clock bound independent of the worker or timer queue.
            remaining = budget - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero || !operation.Wait(remaining, cancellationToken)
                || Stopwatch.GetElapsedTime(started) >= budget || deadline.IsCancellationRequested)
            {
                throw new OperationCanceledException();
            }

            accepted = true;
            return operation.Result;
        }
        catch (Exception ex)
        {
            Exception cause = ex;
            while (cause is AggregateException { InnerExceptions: [var single] })
            {
                cause = single;
            }

            if (cause is UnsafeCredentialFileException { Reason: not CredentialFileFailureReason.Canceled } rejection)
            {
                throw new UnsafeCredentialFileException(rejection.Reason);
            }

            throw new UnsafeCredentialFileException(
                cancellationToken.IsCancellationRequested ? CredentialFileFailureReason.Canceled
                : Stopwatch.GetElapsedTime(started) >= budget || cause is OperationCanceledException
                    || deadline?.IsCancellationRequested == true ? CredentialFileFailureReason.TimedOut
                : cause is UnsafeCredentialFileException rejected ? rejected.Reason
                : CredentialFileFailureReason.IoFailure);
        }
        finally
        {
            void Cleanup()
            {
                if (writeBuffer is not null)
                {
                    CryptographicOperations.ZeroMemory(writeBuffer);
                }

                if (!accepted && operation?.IsCompletedSuccessfully == true && operation.Result is byte[] late)
                {
                    CryptographicOperations.ZeroMemory(late);
                }

                _ = operation?.Exception;
                try
                {
                    deadline?.Dispose();
                }
                finally
                {
                    if (acquired)
                    {
                        IoSlots.Release();
                    }
                }

                if (!accepted && operation?.IsCompletedSuccessfully == true && operation.Result is IDisposable resource)
                {
                    try
                    {
                        resource.Dispose();
                    }
                    catch (Exception)
                    {
                        // A late cleanup failure must not mask cancellation or exhaust the worker pool.
                    }
                }
            }

            if (operation is { IsCompleted: false })
            {
                Task cancel = deadline!.CancelAsync();
                _ = Task.WhenAll(operation, cancel).ContinueWith(completed =>
                {
                    _ = completed.Exception;
                    Cleanup();
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            else
            {
                Cleanup();
            }
        }
    }

    private static readonly Encoding[] BomEncodings =
    [
        new UTF32Encoding(false, true, true),
        new UTF32Encoding(true, true, true),
        new UnicodeEncoding(false, true, true),
        new UnicodeEncoding(true, true, true),
        new UTF8Encoding(true, true),
    ];

    private static string DecodeText(byte[] bytes)
    {
        try
        {
            // UTF-32 LE must precede UTF-16 LE, which shares its first two bytes.
            foreach (Encoding encoding in BomEncodings)
            {
                if (bytes.AsSpan().StartsWith(encoding.Preamble))
                {
                    return encoding.GetString(bytes.AsSpan(encoding.Preamble.Length));
                }
            }

            return Utf8NoBom.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
        }
    }
}
