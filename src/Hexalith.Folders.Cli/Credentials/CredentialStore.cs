using System;
using System.Collections.Generic;
using System.IO;

using Hexalith.Folders.CredentialFiles;

using Newtonsoft.Json;

namespace Hexalith.Folders.Cli.Credentials;

/// <summary>
/// Reads, writes, and restores tokens in the per-tenant credentials file (<c>~/.hexalith/credentials.json</c>)
/// using owner-only (<c>0600</c>) handle-verified storage. The store is metadata-only: it never logs, echoes,
/// or otherwise surfaces the file path or any token value.
/// </summary>
/// <remarks>
/// File shape (per-tenant sections; the selected section comes from the <c>HEXALITH_TENANT</c> environment
/// variable, defaulting to <c>default</c>):
/// <code>
/// { "tenants": { "default": { "token": "&lt;jwt&gt;" } } }
/// </code>
/// Tenant <i>authority</i> is carried by the token's claims, not by this selector — the section name only
/// chooses which stored token to present.
/// </remarks>
internal sealed class CredentialStore
{
    private readonly string _filePath;
    private readonly CredentialFilePermissionPolicy _permissionPolicy;
    private readonly ICredentialFilePlatform? _platform;

    /// <summary>Initializes a new instance of the <see cref="CredentialStore"/> class.</summary>
    /// <param name="filePath">The absolute credentials-file path. Injected by tests; production uses <see cref="DefaultFilePath"/>.</param>
    /// <param name="permissionPolicy">The permission policy applied when reading or validating existing files.</param>
    /// <param name="platform">Optional platform seam for hermetic tests.</param>
    public CredentialStore(
        string filePath,
        CredentialFilePermissionPolicy permissionPolicy = CredentialFilePermissionPolicy.FailClosed,
        ICredentialFilePlatform? platform = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
        _permissionPolicy = permissionPolicy;
        _platform = platform;
    }

    /// <summary>
    /// Computes the default credentials-file path (<c>~/.hexalith/credentials.json</c>) from the
    /// <paramref name="environment"/> reader, falling back to the user profile directory.
    /// </summary>
    /// <param name="environment">An environment-variable reader.</param>
    /// <returns>The resolved default path.</returns>
    public static string DefaultFilePath(Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        string home = environment("HOME")
            ?? environment("USERPROFILE")
            ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".hexalith", "credentials.json");
    }

    /// <summary>
    /// Validates an existing credentials file on its open handle without returning token text.
    /// </summary>
    /// <param name="allowMissing">Whether a missing credentials file is permitted.</param>
    public void ValidateExisting(bool allowMissing = true)
        => OwnerOnlyCredentialFile.ValidateExisting(
            _filePath,
            _permissionPolicy,
            allowMissing: allowMissing,
            platform: _platform);

    /// <summary>
    /// Returns the stored token for <paramref name="tenantSection"/>, or <see langword="null"/> when the
    /// file is absent, has valid owner-only permissions with malformed JSON, or has no token for that section.
    /// Unsafe permissions, symlinks, non-regular files, wrong owners, denied owner access, timeouts, or I/O
    /// errors fail closed by throwing <see cref="UnsafeCredentialFileException"/>.
    /// </summary>
    /// <param name="tenantSection">The tenant section name to read.</param>
    /// <returns>The stored token, or <see langword="null"/>.</returns>
    public string? TryReadToken(string tenantSection)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantSection);

        string? json = OwnerOnlyCredentialFile.ReadTextOrNull(
            _filePath,
            _permissionPolicy,
            platform: _platform);
        if (json is null)
        {
            return null;
        }

        try
        {
            CredentialFile? file = JsonConvert.DeserializeObject<CredentialFile>(json);
            if (file?.Tenants is null
                || !file.Tenants.TryGetValue(tenantSection, out CredentialEntry? entry)
                || entry is null
                || string.IsNullOrWhiteSpace(entry.Token))
            {
                return null;
            }

            return entry.Token;
        }
        catch (JsonException)
        {
            // Valid owner-only file with malformed JSON: preserve fallthrough to lower-priority sources.
            return null;
        }
    }

    /// <summary>
    /// Persists or replaces a tenant token atomically with owner-only (<c>0600</c>) permissions established
    /// before secret bytes are written.
    /// </summary>
    /// <param name="tenantSection">The tenant section name.</param>
    /// <param name="token">The bearer token to store.</param>
    public void WriteToken(string tenantSection, string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantSection);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        Dictionary<string, CredentialEntry> tenants = new(StringComparer.Ordinal);
        string? existingJson = OwnerOnlyCredentialFile.ReadTextOrNull(
            _filePath,
            _permissionPolicy,
            platform: _platform);
        if (existingJson is not null)
        {
            try
            {
                CredentialFile? existing = JsonConvert.DeserializeObject<CredentialFile>(existingJson);
                if (existing?.Tenants is not null)
                {
                    foreach ((string key, CredentialEntry value) in existing.Tenants)
                    {
                        tenants[key] = value;
                    }
                }
            }
            catch (JsonException)
            {
                // Replace malformed content inside an already-verified 0600 file cleanly.
            }
        }

        tenants[tenantSection] = new CredentialEntry { Token = token };
        string serialized = JsonConvert.SerializeObject(new CredentialFile { Tenants = tenants });
        OwnerOnlyCredentialFile.WriteTextAtomic(_filePath, serialized, platform: _platform);
    }

    /// <summary>
    /// Atomically restores raw credentials-file JSON with owner-only (<c>0600</c>) permissions.
    /// </summary>
    /// <param name="rawJson">The raw JSON content to restore.</param>
    public void Restore(string rawJson)
    {
        ArgumentNullException.ThrowIfNull(rawJson);
        VerifyRestoreTarget();
        OwnerOnlyCredentialFile.WriteTextAtomic(_filePath, rawJson, platform: _platform);
    }

    /// <summary>
    /// Atomically restores raw credentials-file bytes with owner-only (<c>0600</c>) permissions.
    /// </summary>
    /// <param name="rawBytes">The raw bytes to restore.</param>
    public void Restore(ReadOnlySpan<byte> rawBytes)
    {
        VerifyRestoreTarget();
        OwnerOnlyCredentialFile.WriteBytesAtomic(_filePath, rawBytes, platform: _platform);
    }

    private void VerifyRestoreTarget()
        => OwnerOnlyCredentialFile.ValidateExisting(_filePath, _permissionPolicy, allowMissing: true, platform: _platform);

    private sealed class CredentialFile
    {
        [JsonProperty("tenants")]
        public Dictionary<string, CredentialEntry>? Tenants { get; set; }
    }

    private sealed class CredentialEntry
    {
        [JsonProperty("token")]
        public string? Token { get; set; }
    }
}
