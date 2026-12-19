using System;
using System.Collections.Generic;
using System.IO;

using Hexalith.Folders.Cli.Credentials;
using Hexalith.Folders.CredentialFiles;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Cli.Tests;

/// <summary>
/// Validates the Adapter Parity Contract token precedence (HEXALITH_TOKEN → credentials file → --token) and
/// the fail-closed missing-token behavior. The credentials-file path and environment are injected so the
/// tests never read <c>~/.hexalith</c> or process environment.
/// </summary>
public sealed class CredentialResolverTests : IDisposable
{
    private readonly string _credentialsPath = Path.Combine(Path.GetTempPath(), $"hexalith-creds-{Guid.NewGuid():N}", "credentials.json");

    private static Func<string, string?> Env(params (string Name, string Value)[] entries)
    {
        Dictionary<string, string> map = new(StringComparer.Ordinal);
        foreach ((string name, string value) in entries)
        {
            map[name] = value;
        }

        return name => map.TryGetValue(name, out string? value) ? value : null;
    }

    [Fact]
    public void EnvironmentTokenWinsOverFileAndFlag()
    {
        WriteCredentials("default", "file-token");
        CredentialResolver resolver = new(Env(("HEXALITH_TOKEN", "env-token")), _credentialsPath);

        string.Equals(resolver.ResolveToken("flag-token"), "env-token", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
    }

    [Fact]
    public void FileTokenWinsOverFlagWhenNoEnvironment()
    {
        WriteCredentials("default", "file-token");
        CredentialResolver resolver = new(Env(), _credentialsPath);

        string.Equals(resolver.ResolveToken("flag-token"), "file-token", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
    }

    [Fact]
    public void FlagTokenUsedWhenNoEnvironmentOrFile()
    {
        CredentialResolver resolver = new(Env(), _credentialsPath);

        string.Equals(resolver.ResolveToken("flag-token"), "flag-token", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
    }

    [Fact]
    public void ReturnsNullWhenNoSourceProvidesToken()
    {
        CredentialResolver resolver = new(Env(), _credentialsPath);

        (resolver.ResolveToken(tokenOption: null) is null).ShouldBeTrue("Expected credential invariant was not satisfied.");
    }

    [Fact]
    public void HexalithTenantSelectsTheCredentialsSection()
    {
        WriteCredentials("acme", "acme-token");
        CredentialResolver resolver = new(Env(("HEXALITH_TENANT", "acme")), _credentialsPath);

        string.Equals(resolver.ResolveToken(tokenOption: null), "acme-token", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
    }

    [Fact]
    public void MalformedCredentialsFileFallsThroughToFlag()
    {
        OwnerOnlyCredentialFile.WriteTextAtomic(_credentialsPath, "{ not json", cancellationToken: TestContext.Current.CancellationToken);
        CredentialResolver resolver = new(Env(), _credentialsPath);

        string.Equals(resolver.ResolveToken("flag-token"), "flag-token", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
    }

    private void WriteCredentials(string section, string token)
        => new CredentialStore(_credentialsPath).WriteToken(section, token);

    public void Dispose()
    {
        string directory = Path.GetDirectoryName(_credentialsPath)!;
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
