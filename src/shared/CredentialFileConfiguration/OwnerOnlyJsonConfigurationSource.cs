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
    public OwnerOnlyJsonConfigurationSource(
        string filePath,
        CredentialFilePermissionPolicy policy = CredentialFilePermissionPolicy.FailClosed,
        bool reloadOnChange = true,
        int reloadDelayMilliseconds = 100,
        int maxBytes = CredentialFileConstants.DefaultMaxFileSizeBytes,
        ICredentialFilePlatform? platform = null,
        Action<CredentialFileFailureReason>? onReloadRejected = null)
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

            IFileProvider provider = builder.GetFileProvider();
            string? path = OwnerOnlyCredentialFile.WithIoDeadline(_ => provider.GetFileInfo(FilePath).PhysicalPath);
            if (path is null || !Path.IsPathFullyQualified(path))
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidPath);
            }

            return new OwnerOnlyJsonConfigurationProvider(this, path, provider);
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
}
