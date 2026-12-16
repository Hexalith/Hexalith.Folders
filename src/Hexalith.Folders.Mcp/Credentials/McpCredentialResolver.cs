using System;

using Hexalith.Folders.AdapterCore;
using Hexalith.Folders.CredentialFiles;
using Hexalith.Folders.Mcp.Configuration;

namespace Hexalith.Folders.Mcp.Credentials;

/// <summary>
/// Resolves the bearer token from server configuration using the Adapter Parity Contract credential
/// precedence and fails closed when no token is available or when a configured token file violates
/// owner-only (<c>0600</c>) permissions, before any HTTP call. The resolver is metadata-only: it never
/// returns, logs, or otherwise exposes the token-file path, the auth section, or the token text in any
/// diagnostic.
/// </summary>
/// <remarks>
/// Precedence (AC #7): <b>(1)</b> the <c>HEXALITH_TOKEN</c> environment variable → <b>(2)</b> the inline
/// <c>folders:auth:token</c> configuration value → <b>(3)</b> a token file whose path comes from the
/// <c>HEXALITH_FOLDERS_AUTH_TOKENFILE</c> environment variable or <c>folders:auth:tokenFile</c>. The
/// environment reader and file reader are injectable so hermetic tests never read real environment state or
/// open real files. Unlike the CLI there is no auto-key/auto-token path; a missing token is a hard
/// <c>credential_missing</c> failure.
/// </remarks>
internal sealed class McpCredentialResolver
{
    private const string TokenEnvironmentVariable = "HEXALITH_TOKEN";
    private const string TokenFileEnvironmentVariable = "HEXALITH_FOLDERS_AUTH_TOKENFILE";

    private readonly FoldersMcpAuthOptions _auth;
    private readonly Func<string, string?> _environment;
    private readonly Func<string, string?> _fileReader;
    private readonly CredentialFilePermissionPolicy _permissionPolicy;
    private readonly ICredentialFilePlatform? _platform;

    /// <summary>Initializes a new instance of the <see cref="McpCredentialResolver"/> class.</summary>
    /// <param name="auth">The configured authentication options.</param>
    /// <param name="environment">An environment-variable reader (injected by tests).</param>
    /// <param name="fileReader">A path-to-contents reader returning <see langword="null"/> when the file is absent (injected by tests).</param>
    /// <param name="permissionPolicy">The permission policy applied when validating or reading token files.</param>
    /// <param name="platform">Optional platform seam for hermetic tests.</param>
    public McpCredentialResolver(
        FoldersMcpAuthOptions auth,
        Func<string, string?>? environment = null,
        Func<string, string?>? fileReader = null,
        CredentialFilePermissionPolicy permissionPolicy = CredentialFilePermissionPolicy.FailClosed,
        ICredentialFilePlatform? platform = null)
    {
        ArgumentNullException.ThrowIfNull(auth);
        _auth = auth;
        _environment = environment ?? Environment.GetEnvironmentVariable;
        _permissionPolicy = permissionPolicy;
        _platform = platform;
        _fileReader = fileReader ?? ReadFileOrNull;
    }

    /// <summary>
    /// Validates a configured token file at server startup when it exists, failing closed with
    /// <see cref="UnsafeCredentialFileException"/> if unsafe while keeping an absent token file non-fatal.
    /// </summary>
    public void ValidateConfiguredTokenFileAtStartup()
    {
        string? tokenFilePath = ResolveConfiguredTokenFilePath();
        if (string.IsNullOrWhiteSpace(tokenFilePath))
        {
            return;
        }

        OwnerOnlyCredentialFile.ValidateExisting(
            tokenFilePath,
            _permissionPolicy,
            allowMissing: true,
            platform: _platform);
    }

    /// <summary>
    /// Resolves the bearer token honoring precedence, or returns <see langword="null"/> when none is found.
    /// </summary>
    /// <returns>The resolved, non-blank bearer token, or <see langword="null"/> when no source provided one.</returns>
    public string? ResolveToken()
    {
        return CredentialSources.FirstNonBlank(
            trim: true,
            () => _environment(TokenEnvironmentVariable),
            () => _auth.Token,
            () =>
            {
                string? tokenFilePath = ResolveConfiguredTokenFilePath();
                return string.IsNullOrWhiteSpace(tokenFilePath) ? null : _fileReader(tokenFilePath);
            });
    }

    private string? ResolveConfiguredTokenFilePath()
        => _environment(TokenFileEnvironmentVariable) is { } envPath && !string.IsNullOrWhiteSpace(envPath)
            ? envPath
            : _auth.TokenFile;

    private string? ReadFileOrNull(string path)
        => OwnerOnlyCredentialFile.ReadTextOrNull(path, _permissionPolicy, platform: _platform);
}
