using System;
using System.IO;

using Hexalith.Folders.CredentialFiles;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;

namespace Hexalith.Folders.CredentialFileConfiguration;

/// <summary>
/// Configuration source that loads and optionally live-reloads a JSON configuration file exclusively
/// through <see cref="OwnerOnlyCredentialFile"/> handle-verified reads, failing closed without leaking
/// paths, secrets, or raw JSON parser diagnostics.
/// </summary>
internal sealed class OwnerOnlyJsonConfigurationSource : IConfigurationSource
{
    /// <summary>
    /// Initializes a new instance of the <see cref="OwnerOnlyJsonConfigurationSource"/> class.
    /// </summary>
    /// <param name="filePath">The target credential/key JSON configuration file path.</param>
    /// <param name="policy">The permission enforcement policy (defaults to <see cref="CredentialFilePermissionPolicy.FailClosed"/>).</param>
    /// <param name="reloadOnChange">Whether to watch for file changes and reload via handle-verified reads.</param>
    /// <param name="reloadDelayMilliseconds">The debounce interval in milliseconds before applying a watched reload.</param>
    /// <param name="maxBytes">The maximum permitted JSON file size in bytes.</param>
    /// <param name="platform">Optional credential-file platform seam for hermetic tests.</param>
    /// <param name="onReloadRejected">Optional metadata-only callback invoked when a live reload is rejected.</param>
    /// <param name="onNotificationFailed">Observer for subscriber failures after publication.</param>
    /// <param name="validate">Validates a changed candidate against the previous state and returns a new owned state.</param>
    /// <param name="timeProvider">Clock for candidate validation.</param>
    /// <param name="recoveryInterval">Recovery polling interval, independently adjustable in watcher tests.</param>
    public OwnerOnlyJsonConfigurationSource(
        string filePath,
        CredentialFilePermissionPolicy policy = CredentialFilePermissionPolicy.FailClosed,
        bool reloadOnChange = true,
        int reloadDelayMilliseconds = 100,
        int maxBytes = CredentialFileConstants.DefaultMaxFileSizeBytes,
        ICredentialFilePlatform? platform = null,
        Action<CredentialFileFailureReason>? onReloadRejected = null,
        Action<string>? onNotificationFailed = null,
        Func<IDisposable?, IReadOnlyDictionary<string, string?>, DateTimeOffset, IDisposable>? validate = null,
        TimeProvider? timeProvider = null,
        TimeSpan? recoveryInterval = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
        }

        FilePath = filePath;
        Policy = policy;
        ReloadOnChange = reloadOnChange;
        ReloadDelayMilliseconds = Math.Max(10, reloadDelayMilliseconds);
        MaxBytes = maxBytes;
        Platform = platform;
        OnReloadRejected = onReloadRejected;
        OnNotificationFailed = onNotificationFailed;
        Validate = validate;
        Clock = timeProvider ?? TimeProvider.System;
        RecoveryInterval = recoveryInterval ?? TimeSpan.FromSeconds(4);
        if (RecoveryInterval != Timeout.InfiniteTimeSpan
            && (RecoveryInterval < TimeSpan.FromMilliseconds(10) || RecoveryInterval > TimeSpan.FromMilliseconds(uint.MaxValue - 1)))
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
        }
    }

    /// <summary>Gets the target JSON configuration file path.</summary>
    public string FilePath { get; }

    /// <summary>Gets the permission enforcement policy applied on initial load and every reload.</summary>
    public CredentialFilePermissionPolicy Policy { get; }

    /// <summary>Gets a value indicating whether live file-change reloading is enabled.</summary>
    public bool ReloadOnChange { get; }

    /// <summary>Gets the debounce delay in milliseconds for watched reloads.</summary>
    public int ReloadDelayMilliseconds { get; }

    /// <summary>Gets the maximum permitted file size in bytes.</summary>
    public int MaxBytes { get; }

    /// <summary>Gets the optional platform seam used for credential-file reads.</summary>
    public ICredentialFilePlatform? Platform { get; }

    /// <summary>Gets the optional metadata-only callback invoked when a live reload is rejected.</summary>
    public Action<CredentialFileFailureReason>? OnReloadRejected { get; }

    /// <summary>Gets the subscriber failure observer, receiving only the exception type.</summary>
    internal Action<string>? OnNotificationFailed { get; }

    /// <summary>Gets the optional host-specific validator for changed candidates.</summary>
    internal Func<IDisposable?, IReadOnlyDictionary<string, string?>, DateTimeOffset, IDisposable>? Validate { get; }

    /// <summary>Gets the validation clock.</summary>
    internal TimeProvider Clock { get; }

    /// <summary>Gets the fallback interval for missed changes.</summary>
    internal TimeSpan RecoveryInterval { get; }

    /// <inheritdoc />
    public IConfigurationProvider Build(IConfigurationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        try
        {
            if (Path.IsPathFullyQualified(FilePath))
            {
                return new OwnerOnlyJsonConfigurationProvider(this, Path.GetFullPath(FilePath), null);
            }

            if (Path.IsPathRooted(FilePath) || (OperatingSystem.IsWindows() && WindowsCredentialFilePlatform.IsRootedRelative(FilePath)))
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
            }

            builder.Properties.TryGetValue("FileProvider", out object? existing);
            return OwnerOnlyCredentialFile.WithIoDeadline(_ =>
            {
                using PhysicalFileProvider? owned = existing is IFileProvider ? null : new PhysicalFileProvider(AppContext.BaseDirectory);
                IFileProvider provider = existing as IFileProvider ?? owned!;
                if (provider is PhysicalFileProvider physical)
                {
                    string fullPath = Path.GetFullPath(FilePath, physical.Root);
                    if (!fullPath.StartsWith(physical.Root, OperatingSystem.IsWindows()
                        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                    {
                        throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
                    }

                    return new OwnerOnlyJsonConfigurationProvider(this, fullPath, null, usePolling: physical.UsePollingFileWatcher);
                }

                string? path = provider.GetFileInfo(FilePath).PhysicalPath;
                if (path is null || !Path.IsPathFullyQualified(path))
                {
                    throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
                }

                return new OwnerOnlyJsonConfigurationProvider(this, path, provider);
            });
        }
        catch (UnsafeCredentialFileException ex) when (ex.Reason != CredentialFileFailureReason.IoFailure)
        {
            throw;
        }
        catch (Exception)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
        }
    }
}
