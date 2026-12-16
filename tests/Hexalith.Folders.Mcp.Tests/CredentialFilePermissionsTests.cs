using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;

using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.CredentialFiles;
using Hexalith.Folders.Mcp.Composition;
using Hexalith.Folders.Mcp.Configuration;
using Hexalith.Folders.Mcp.Credentials;
using Hexalith.Folders.Mcp.Tooling;
using Hexalith.Folders.Tests.Shared.AuditLeakage;

using NSubstitute;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Mcp.Tests;

/// <summary>
/// Verifies MCP token-file owner-only (<c>0600</c>) enforcement at server startup and per-tool resolution,
/// keeping absent token files non-fatal at startup and ensuring zero secret/path leakage across stdout,
/// stderr, and tool JSON results.
/// </summary>
public sealed class CredentialFilePermissionsTests : IDisposable
{
    private const string UniquePathSentinel = "UNIQUE_PATH_SENTINEL_13_3_MCP";

    private readonly string _sandboxDir = Path.Combine(
        Path.GetTempPath(),
        $"{UniquePathSentinel}_{Guid.NewGuid():N}");

    /// <summary>Initializes a new instance of the <see cref="CredentialFilePermissionsTests"/> class.</summary>
    public CredentialFilePermissionsTests()
    {
        Directory.CreateDirectory(_sandboxDir);
    }

    [Fact]
    public void Safe0600TokenFilePassesStartupValidationAndResolvesTrimmedToken()
    {
        string tokenPath = Path.Combine(_sandboxDir, "private", "mcp-token.txt");
        OwnerOnlyCredentialFile.WriteTextAtomic(tokenPath, "  mcp-safe-token\n", cancellationToken: TestContext.Current.CancellationToken);

        McpCredentialResolver resolver = new(new FoldersMcpAuthOptions { TokenFile = tokenPath }, environment: _ => null);

        Should.NotThrow(() => resolver.ValidateConfiguredTokenFileAtStartup());
        resolver.ResolveToken().ShouldBe("mcp-safe-token");
    }

    [Fact]
    public async Task AbsentTokenFileIsNonFatalAtStartupAndYieldsCredentialMissingPerCall()
    {
        string missingPath = Path.Combine(_sandboxDir, "nonexistent-token.txt");
        McpCredentialResolver resolver = new(new FoldersMcpAuthOptions { TokenFile = missingPath }, environment: _ => null);

        Should.NotThrow(() => resolver.ValidateConfiguredTokenFileAtStartup());

        IClient client = Substitute.For<IClient>();
        ToolPipeline pipeline = new(client, resolver);
        string result = await pipeline.ExecuteQueryAsync(
            null,
            taskIdRequired: false,
            correlationId: "corr-absent-token-file",
            (_, _, _) => throw new InvalidOperationException("SDK must not be invoked."),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        TestSupport.Kind(result).ShouldBe("credential_missing");
        TestSupport.CorrelationId(result).ShouldBe("corr-absent-token-file");

        // Real child process with absent token file must NOT exit 1 on startup validation.
        ProcessStartInfo start = CreateMcpStartInfo();
        start.Environment["HEXALITH_FOLDERS_AUTH_TOKENFILE"] = missingPath;
        using Process process = Process.Start(start)!;
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            // Close stdin cleanly so the stdio MCP server terminates gracefully after passing startup checks.
            process.StandardInput.Close();
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(true);

            process.ExitCode.ShouldBe(0);
            (await stdoutTask.ConfigureAwait(true)).ShouldBeEmpty();
            (await stderrTask.ConfigureAwait(true)).ShouldNotContain(CredentialFileConstants.RejectionMessage);
        }
        finally
        {
            await EnsureProcessStoppedAsync(process).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(0x01A0u)] // 0640
    [InlineData(0x01A4u)] // 0644
    [InlineData(0x0184u)] // 0604
    [InlineData(0x01B0u)] // 0660
    [InlineData(0x01B6u)] // 0666
    [InlineData(0x01C0u)] // 0700
    [InlineData(0x01EDu)] // 0755
    [InlineData(0x0000u)] // 0000
    [InlineData(0x0080u)] // 0200
    public async Task UnsafeTokenFileReturnsUsageErrorPerCallWithoutCallingSdkOrLeakingSentinels(uint modeBits)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string tokenPath = Path.Combine(_sandboxDir, $"mcp-unsafe-{Convert.ToString(modeBits, 8)}.txt");
        string joinedSentinels = string.Join(" ", AuditLeakageCorpus.Samples.Select(static s => s.Value));
        OwnerOnlyCredentialFile.WriteTextAtomic(tokenPath, joinedSentinels, cancellationToken: TestContext.Current.CancellationToken);
        SetUnixMode(tokenPath, (UnixFileMode)modeBits);
        try
        {
            McpCredentialResolver resolver = new(new FoldersMcpAuthOptions { TokenFile = tokenPath }, environment: _ => null);
            IClient client = Substitute.For<IClient>();
            ToolPipeline pipeline = new(client, resolver);

            string result = await pipeline.ExecuteQueryAsync(
                null,
                taskIdRequired: false,
                correlationId: "corr-mcp-unsafe",
                (_, _, _) => throw new InvalidOperationException("SDK must not be invoked."),
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            TestSupport.Kind(result).ShouldBe("usage_error");
            TestSupport.CorrelationId(result).ShouldBe("corr-mcp-unsafe");
            result.ShouldContain(CredentialFileConstants.RejectionMessage);
            AssertNoSentinelsOrPath(result);
        }
        finally
        {
            SetUnixMode(tokenPath, CredentialFileConstants.RequiredFileMode);
        }
    }

    [Fact]
    public async Task SymlinkDanglingSymlinkParentSymlinkAndFifoRejectPerCallAsUsageError()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string realToken = Path.Combine(_sandboxDir, "real-token.txt");
        OwnerOnlyCredentialFile.WriteTextAtomic(realToken, "mcp-real-secret", cancellationToken: TestContext.Current.CancellationToken);

        string symlinkToken = Path.Combine(_sandboxDir, "symlink-token.txt");
        File.CreateSymbolicLink(symlinkToken, realToken);

        string danglingToken = Path.Combine(_sandboxDir, "dangling-token.txt");
        File.CreateSymbolicLink(danglingToken, Path.Combine(_sandboxDir, "missing-target.txt"));

        string realDir = Path.Combine(_sandboxDir, "real-token-dir");
        Directory.CreateDirectory(realDir);
        OwnerOnlyCredentialFile.WriteTextAtomic(Path.Combine(realDir, "token.txt"), "nested-secret", cancellationToken: TestContext.Current.CancellationToken);
        string parentLink = Path.Combine(_sandboxDir, "linked-token-dir");
        Directory.CreateSymbolicLink(parentLink, realDir);

        string fifoPath = Path.Combine(_sandboxDir, "token.fifo");
        using Process mkfifo = Process.Start(new ProcessStartInfo("mkfifo", fifoPath) { UseShellExecute = false })!;
        mkfifo.WaitForExit(5000).ShouldBeTrue();
        mkfifo.ExitCode.ShouldBe(0);

        foreach (string unsafePath in new[] { symlinkToken, danglingToken, Path.Combine(parentLink, "token.txt"), fifoPath })
        {
            McpCredentialResolver resolver = new(new FoldersMcpAuthOptions { TokenFile = unsafePath }, environment: _ => null);
            ToolPipeline pipeline = new(Substitute.For<IClient>(), resolver);

            string result = await pipeline.ExecuteQueryAsync(
                null,
                taskIdRequired: false,
                correlationId: "corr-mcp-special",
                (_, _, _) => throw new InvalidOperationException("SDK must not be invoked."),
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            TestSupport.Kind(result).ShouldBe("usage_error");
            TestSupport.CorrelationId(result).ShouldBe("corr-mcp-special");
            result.ShouldContain(CredentialFileConstants.RejectionMessage);
            result.ShouldNotContain("mcp-real-secret");
            result.ShouldNotContain("nested-secret");
            result.ShouldNotContain(UniquePathSentinel);
        }
    }

    [Theory]
    [InlineData("HEXALITH_FOLDERS_AUTH_TOKENFILE")]
    [InlineData("folders__auth__tokenFile")]
    public async Task UnsafeExistingTokenFileAtStartupExitsOneWithConstantDiagnosticAndZeroLeakage(string envVariableName)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string tokenPath = Path.Combine(_sandboxDir, $"startup-unsafe-{envVariableName}.txt");
        string joinedSentinels = string.Join(" ", AuditLeakageCorpus.Samples.Select(static s => s.Value));
        OwnerOnlyCredentialFile.WriteTextAtomic(tokenPath, joinedSentinels, cancellationToken: TestContext.Current.CancellationToken);
        SetUnixMode(tokenPath, (UnixFileMode)0x01A4u); // 0644

        ProcessStartInfo start = CreateMcpStartInfo();
        start.Environment[envVariableName] = tokenPath;

        using Process process = Process.Start(start)!;
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(true);

            string stdout = await stdoutTask.ConfigureAwait(true);
            string stderr = await stderrTask.ConfigureAwait(true);

            process.ExitCode.ShouldBe(1);
            stdout.ShouldBeEmpty();
            stderr.Trim().ShouldBe(CredentialFileConstants.RejectionMessage);
            AssertNoSentinelsOrPath(stdout);
            AssertNoSentinelsOrPath(stderr);
        }
        finally
        {
            await EnsureProcessStoppedAsync(process).ConfigureAwait(true);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_sandboxDir))
            {
                foreach (string file in Directory.GetFiles(_sandboxDir, "*", SearchOption.AllDirectories))
                {
                    if (!OperatingSystem.IsWindows())
                    {
                        try
                        {
                            SetUnixMode(file, CredentialFileConstants.RequiredFileMode);
                        }
                        catch (Exception)
                        {
                            // Ignore symlinks/FIFOs during cleanup.
                        }
                    }
                }

                Directory.Delete(_sandboxDir, recursive: true);
            }
        }
        catch (Exception)
        {
            // Best-effort cleanup.
        }
    }

    private static ProcessStartInfo CreateMcpStartInfo()
    {
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(typeof(BearerTokenHandler).Assembly.Location);
        start.Environment["HEXALITH_FOLDERS_BASE_ADDRESS"] = "https://folders.invalid/";
        start.Environment.Remove("HEXALITH_TOKEN");
        start.Environment.Remove("HEXALITH_FOLDERS_AUTH_TOKENFILE");
        start.Environment.Remove("folders__auth__tokenFile");
        return start;
    }

    private static async Task EnsureProcessStoppedAsync(Process process)
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            using CancellationTokenSource cleanup = new(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(cleanup.Token).ConfigureAwait(true);
        }
    }

    private static void AssertNoSentinelsOrPath(string payload)
    {
        payload.ShouldNotContain(UniquePathSentinel);
        foreach (AuditLeakageSample sample in AuditLeakageCorpus.Samples)
        {
            AuditLeakageMatcher.Contains(payload, sample.Value).ShouldBeFalse($"Leaked audit corpus sentinel '{sample.Id}'.");
        }
    }

    [UnsupportedOSPlatform("windows")]
    private static void SetUnixMode(string path, UnixFileMode mode) => File.SetUnixFileMode(path, mode);
}
