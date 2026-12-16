using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>
/// Single-source-of-truth owner-only credential-file primitive enforcing atomic <c>0600</c> creation,
/// replacement, and restoration alongside handle-verified fail-closed startup and read checks.
/// Every failure throws <see cref="UnsafeCredentialFileException"/> with only the constant metadata-only
/// diagnostic message and never exposes secrets, tokens, keys, local paths, or raw OS error text.
/// </summary>
internal static class OwnerOnlyCredentialFile
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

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
    /// Verifies and reads UTF-8 text from an existing credential file, zeroizing intermediate byte buffers.
    /// </summary>
    /// <param name="path">The target credential-file path.</param>
    /// <param name="policy">The permission enforcement policy (defaults to <see cref="CredentialFilePermissionPolicy.FailClosed"/>).</param>
    /// <param name="maxBytes">The maximum permitted file size in bytes (defaults to 64 KiB).</param>
    /// <param name="timeout">Optional operation timeout budget (defaults to 5 seconds).</param>
    /// <param name="cancellationToken">A caller cancellation token.</param>
    /// <param name="platform">Optional platform seam for hermetic tests.</param>
    /// <returns>The decoded UTF-8 file text.</returns>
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
            return DecodeUtf8StrippingBom(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>
    /// Verifies and reads UTF-8 text from a credential file, or returns <see langword="null"/> when absent.
    /// </summary>
    /// <param name="path">The target credential-file path.</param>
    /// <param name="policy">The permission enforcement policy (defaults to <see cref="CredentialFilePermissionPolicy.FailClosed"/>).</param>
    /// <param name="maxBytes">The maximum permitted file size in bytes (defaults to 64 KiB).</param>
    /// <param name="timeout">Optional operation timeout budget (defaults to 5 seconds).</param>
    /// <param name="cancellationToken">A caller cancellation token.</param>
    /// <param name="platform">Optional platform seam for hermetic tests.</param>
    /// <returns>The decoded UTF-8 file text, or <see langword="null"/> when absent.</returns>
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
            return DecodeUtf8StrippingBom(bytes);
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
    /// <param name="platform">Optional platform seam for hermetic tests.</param>
    public static void WriteBytesAtomic(
        string path,
        ReadOnlySpan<byte> content,
        int maxBytes = CredentialFileConstants.DefaultMaxFileSizeBytes,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        ICredentialFilePlatform? platform = null)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.Canceled);
        }

        TimeSpan effectiveTimeout = timeout ?? CredentialFileConstants.DefaultTimeout;
        if (effectiveTimeout <= TimeSpan.Zero)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.TimedOut);
        }

        using CancellationTokenSource timeoutSource = new(effectiveTimeout);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutSource.Token);

        try
        {
            (platform ?? DefaultPlatform).WriteAllBytesAtomic(path, content, maxBytes, linked.Token);
        }
        catch (UnsafeCredentialFileException ex) when (ex.Reason == CredentialFileFailureReason.Canceled
            && timeoutSource.IsCancellationRequested
            && !cancellationToken.IsCancellationRequested)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.TimedOut);
        }
        catch (UnsafeCredentialFileException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new UnsafeCredentialFileException(
                cancellationToken.IsCancellationRequested
                    ? CredentialFileFailureReason.Canceled
                    : CredentialFileFailureReason.TimedOut);
        }
        catch (Exception)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }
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
    /// <param name="platform">Optional platform seam for hermetic tests.</param>
    public static void WriteTextAtomic(
        string path,
        string content,
        int maxBytes = CredentialFileConstants.DefaultMaxFileSizeBytes,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        ICredentialFilePlatform? platform = null)
    {
        if (content is null)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
        }

        byte[] encoded = Utf8NoBom.GetBytes(content);
        try
        {
            WriteBytesAtomic(path, encoded, maxBytes, timeout, cancellationToken, platform);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encoded);
        }
    }

    private static T ExecuteWithTimeout<T>(
        TimeSpan? timeout,
        CancellationToken cancellationToken,
        Func<CancellationToken, T> action)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.Canceled);
        }

        TimeSpan effectiveTimeout = timeout ?? CredentialFileConstants.DefaultTimeout;
        if (effectiveTimeout <= TimeSpan.Zero)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.TimedOut);
        }

        using CancellationTokenSource timeoutSource = new(effectiveTimeout);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutSource.Token);

        try
        {
            return action(linked.Token);
        }
        catch (UnsafeCredentialFileException ex) when (ex.Reason == CredentialFileFailureReason.Canceled
            && timeoutSource.IsCancellationRequested
            && !cancellationToken.IsCancellationRequested)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.TimedOut);
        }
        catch (UnsafeCredentialFileException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new UnsafeCredentialFileException(
                cancellationToken.IsCancellationRequested
                    ? CredentialFileFailureReason.Canceled
                    : CredentialFileFailureReason.TimedOut);
        }
        catch (Exception)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }
    }

    private static string DecodeUtf8StrippingBom(byte[] bytes)
    {
        ReadOnlySpan<byte> span = bytes;
        if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF)
        {
            span = span[3..];
        }

        return Utf8NoBom.GetString(span);
    }
}
