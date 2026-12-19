using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.Folders.CredentialFiles;
using Hexalith.Folders.Tests.Shared.AuditLeakage;
using Hexalith.Folders.Tests.Shared.Credentials;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Workers.Tests;

/// <summary>
/// Verifies handle-verified owner-only (<c>0600</c>) initial loading, explicit repair opt-in, atomic
/// live key-rotation reload, unsafe/malformed reload fail-closed retention, and non-vacuous metadata-only
/// <see cref="ILogger"/> redaction for Workers' <c>Folders:Confidentiality:KeyConfigFilePath</c>.
/// </summary>
[Collection<CredentialWatchCollection>]
public sealed class ConfidentialKeyFilePermissionsTests : CredentialReloadTests, IDisposable
{
    private const string UniquePathSentinel = "UNIQUE_PATH_SENTINEL_13_3_WORKERS";

    private readonly string _sandboxDir = Path.Combine(
        Path.GetTempPath(),
        $"{UniquePathSentinel}_{Guid.NewGuid():N}");

    /// <summary>Initializes a new instance of the <see cref="ConfidentialKeyFilePermissionsTests"/> class.</summary>
    public ConfidentialKeyFilePermissionsTests()
    {
        if (OperatingSystem.IsWindows())
        {
            using var parent = new NativeWindowsAclStore().OpenParent(_sandboxDir, createMissing: true);
        }
        else
        {
            Directory.CreateDirectory(_sandboxDir, CredentialFileConstants.RequiredDirectoryMode);
            File.SetUnixFileMode(_sandboxDir, CredentialFileConstants.RequiredDirectoryMode);
        }
    }

    /// <inheritdoc />
    protected override string Sandbox => _sandboxDir;

    /// <inheritdoc />
    protected override string HostAssembly => typeof(FoldersWorkersHostComposition).Assembly.Location;

    /// <inheritdoc />
    private protected override void Load(ConfigurationManager config, ICredentialFilePlatform? platform = null,
        Action<CredentialFileFailureReason>? rejected = null, Action<string>? failed = null)
        => FoldersWorkersHostComposition.LoadConfidentialKeyConfigFile(config, config, platform: platform,
            onReloadRejected: rejected, onNotificationFailed: failed);

    /// <summary>Both production callbacks retain diagnostics between host registration and pipeline attachment.</summary>
    [Fact]
    public async Task PipelineDrainsPreStartupCredentialDiagnostics()
    {
        string logs = await VerifyPrePipelineDiagnosticsAsync(
            path => CreateWorkersBuilder(path), builder => builder.AddFoldersWorkersHost(), app => app.UseFoldersWorkersPipeline())
            .ConfigureAwait(true);
        AssertNoSentinelsOrPath(logs);
    }

    [Fact]
    public async Task Safe0600ConfidentialKeyFileLoadsIntoWorkersHostConfiguration()
    {
        string keyFile = Path.Combine(_sandboxDir, "private", "confidential-keys.json");
        string key1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        OwnerOnlyCredentialFile.WriteTextAtomic(keyFile, BuildKeyConfigJson("tenant-a", "k1", key1), cancellationToken: TestContext.Current.CancellationToken);

        WebApplicationBuilder builder = CreateWorkersBuilder(keyFile);
        builder.AddFoldersWorkersHost();
        await using WebApplication app = builder.Build();

        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "k1", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"], key1, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
    }

    [Theory]
    [InlineData(0x01A0u)] // 0640
    [InlineData(0x01A4u)] // 0644
    [InlineData(0x01B6u)] // 0666
    [InlineData(0x01EDu)] // 0755
    [InlineData(0x0000u)] // 0000
    [InlineData(0x0080u)] // 0200
    public void UnsafeConfidentialKeyFileAbortsWorkersStartupWithZeroSentinelOrPathLeakage(uint modeBits)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string keyFile = Path.Combine(_sandboxDir, $"unsafe-{Convert.ToString(modeBits, 8)}.json");
        string sentinelKey = string.Join(" ", AuditLeakageCorpus.Samples.Select(static s => s.Value));
        OwnerOnlyCredentialFile.WriteTextAtomic(keyFile, BuildKeyConfigJson("tenant-a", "k1", sentinelKey), cancellationToken: TestContext.Current.CancellationToken);
        SetUnixMode(keyFile, (UnixFileMode)modeBits);
        try
        {
            WebApplicationBuilder builder = CreateWorkersBuilder(keyFile);
            UnsafeCredentialFileException ex = Should.Throw<UnsafeCredentialFileException>(() =>
                builder.AddFoldersWorkersHost());

            string.Equals(ex.Message, CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
            AssertNoSentinelsOrPath(ex.ToString());
        }
        finally
        {
            SetUnixMode(keyFile, CredentialFileConstants.RequiredFileMode);
        }
    }

    [Fact]
    public void MissingMalformedOversizeSymlinkAndFifoKeyFilesAbortWorkersStartupFailClosed()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // 1. Missing file
        string missingFile = Path.Combine(_sandboxDir, "missing-keys.json");
        Should.Throw<UnsafeCredentialFileException>(() =>
            CreateWorkersBuilder(missingFile).AddFoldersWorkersHost())
            .Reason.ShouldBe(CredentialFileFailureReason.NotFound);

        // 2. Malformed JSON with audit sentinels -> metadata-only UnsafeCredentialFileException (zero raw parser leak).
        string malformedFile = Path.Combine(_sandboxDir, "malformed-keys.json");
        string sentinelPayload = "{ \"broken\": \"" + string.Join(" ", AuditLeakageCorpus.Samples.Select(static s => s.Value)) + "\" ";
        OwnerOnlyCredentialFile.WriteTextAtomic(malformedFile, sentinelPayload, cancellationToken: TestContext.Current.CancellationToken);
        UnsafeCredentialFileException malformedEx = Should.Throw<UnsafeCredentialFileException>(() =>
            CreateWorkersBuilder(malformedFile).AddFoldersWorkersHost());
        malformedEx.Reason.ShouldBe(CredentialFileFailureReason.InvalidFormat);
        string.Equals(malformedEx.Message, CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        AssertNoSentinelsOrPath(malformedEx.ToString());

        // 3. Oversize (> 64 KiB)
        string oversizeFile = Path.Combine(_sandboxDir, "oversize-keys.json");
        File.WriteAllText(oversizeFile, "{\"pad\":\"" + new string('x', CredentialFileConstants.DefaultMaxFileSizeBytes + 32) + "\"}");
        SetUnixMode(oversizeFile, CredentialFileConstants.RequiredFileMode);
        Should.Throw<UnsafeCredentialFileException>(() =>
            CreateWorkersBuilder(oversizeFile).AddFoldersWorkersHost())
            .Reason.ShouldBe(CredentialFileFailureReason.FileTooLarge);

        // 4. Symlink
        string realFile = Path.Combine(_sandboxDir, "real-keys.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(realFile, BuildKeyConfigJson("tenant-a", "k1", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))), cancellationToken: TestContext.Current.CancellationToken);
        string linkFile = Path.Combine(_sandboxDir, "linked-keys.json");
        File.CreateSymbolicLink(linkFile, realFile);
        Should.Throw<UnsafeCredentialFileException>(() =>
            CreateWorkersBuilder(linkFile).AddFoldersWorkersHost())
            .Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);

        // 5. FIFO
        string fifoFile = Path.Combine(_sandboxDir, "keys.fifo");
        using Process mkfifo = Process.Start(new ProcessStartInfo("mkfifo", fifoFile) { UseShellExecute = false })!;
        mkfifo.WaitForExit(5000).ShouldBeTrue("Expected credential invariant was not satisfied.");
        mkfifo.ExitCode.ShouldBe(0);
        Should.Throw<UnsafeCredentialFileException>(() =>
            CreateWorkersBuilder(fifoFile).AddFoldersWorkersHost())
            .Reason.ShouldBe(CredentialFileFailureReason.NonRegularFile);

        // 6. Invalid KeyConfigPermissionPolicy values (including numeric enum values "1" and "+1") fail closed.
        foreach (string invalidPolicy in new[] { "AllowInsecure", "1", "+1", "0" })
        {
            WebApplicationBuilder badPolicyBuilder = CreateWorkersBuilder(realFile, invalidPolicy);
            Should.Throw<UnsafeCredentialFileException>(() => badPolicyBuilder.AddFoldersWorkersHost())
                .Reason.ShouldBe(CredentialFileFailureReason.InvalidFormat);
        }
    }

    [Fact]
    public async Task ExplicitRepairPolicyRepairsOwnerOwned0644KeyFileAndStillRejectsSymlinksAndDeniedOwner()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string keyFile = Path.Combine(_sandboxDir, "repairable-keys.json");
        string key1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        OwnerOnlyCredentialFile.WriteTextAtomic(keyFile, BuildKeyConfigJson("tenant-a", "k1", key1), cancellationToken: TestContext.Current.CancellationToken);
        SetUnixMode(keyFile, (UnixFileMode)0x01A4u); // 0644

        WebApplicationBuilder builder = CreateWorkersBuilder(keyFile, "RepairUnsafePermissions");
        builder.AddFoldersWorkersHost();
        await using WebApplication app = builder.Build();

        GetUnixMode(keyFile).ShouldBe(CredentialFileConstants.RequiredFileMode);
        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "k1", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");

        // Symlink must still fail closed even under RepairUnsafePermissions.
        string linkFile = Path.Combine(_sandboxDir, "repair-symlink-keys.json");
        File.CreateSymbolicLink(linkFile, keyFile);
        Should.Throw<UnsafeCredentialFileException>(() =>
            CreateWorkersBuilder(linkFile, "RepairUnsafePermissions").AddFoldersWorkersHost())
            .Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);

        // 0000 owner-denied file must still fail closed even under RepairUnsafePermissions.
        SetUnixMode(keyFile, (UnixFileMode)0x0000u);
        try
        {
            Should.Throw<UnsafeCredentialFileException>(() =>
                CreateWorkersBuilder(keyFile, "RepairUnsafePermissions").AddFoldersWorkersHost())
                .Reason.ShouldBe(CredentialFileFailureReason.OwnerAccessDenied);
        }
        finally
        {
            SetUnixMode(keyFile, CredentialFileConstants.RequiredFileMode);
        }
    }

    /// <summary>Workers consumes file safety and JSON only.</summary>
    [Fact]
    public void KeySemanticsBelongToServer()
    {
        string path = Path.Combine(_sandboxDir, "generic.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(path, "{}", cancellationToken: TestContext.Current.CancellationToken);
        using ConfigurationManager config = new();
        config["Folders:Confidentiality:KeyConfigFilePath"] = path;
        Load(config);
        OwnerOnlyCredentialFile.WriteTextAtomic(path, BuildKeyConfigJson("tenant-a", "generic", "AA=="),
            cancellationToken: TestContext.Current.CancellationToken);
        ((IConfigurationRoot)config).Reload();
        string.Equals(config[Alias], "generic", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
    }

    [Fact]
    public async Task LiveReloadAppliesAtomic0600RotationAndFailsClosedRetainingPriorConfigWithNonVacuousLoggerRedaction()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string keyFile = Path.Combine(_sandboxDir, "live-reload-keys.json");
        string key1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string key2 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        OwnerOnlyCredentialFile.WriteTextAtomic(keyFile, BuildKeyConfigJson("tenant-a", "k1", key1), cancellationToken: TestContext.Current.CancellationToken);

        CredentialTestLogger loggerSpy = new();
        WebApplicationBuilder builder = CreateWorkersBuilder(keyFile);
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Trace);
        builder.Logging.AddProvider(loggerSpy);
        builder.AddFoldersWorkersHost();

        await using WebApplication app = builder.Build();
        _ = app.UseFoldersWorkersPipeline();

        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "k1", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");

        // 1. Valid atomic 0600 rotation -> live reload picks up k2!
        OwnerOnlyCredentialFile.WriteTextAtomic(keyFile, BuildKeyConfigJson("tenant-a", "k2", key2), cancellationToken: TestContext.Current.CancellationToken);
        await WaitForConditionAsync(
            () => string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "k2", StringComparison.Ordinal),
            TimeSpan.FromSeconds(3)).ConfigureAwait(true);

        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "k2", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"], key2, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");

        // 2. Unsafe 0644 reload containing all AuditLeakageCorpus sentinels -> publish pre-chmodded 0644 file
        //    so k3-unsafe is never observable as 0600; fails closed, retains k2, and real ILogger spy captures
        //    the metadata-only rejection marker with zero sentinels/paths!
        string joinedSentinels = string.Join(" ", AuditLeakageCorpus.Samples.Select(static s => s.Value));
        string unsafeTemp = Path.Combine(_sandboxDir, "unsafe-reload.tmp");
        OwnerOnlyCredentialFile.WriteTextAtomic(unsafeTemp, BuildKeyConfigJson("tenant-a", "k3-unsafe", joinedSentinels), cancellationToken: TestContext.Current.CancellationToken);
        SetUnixMode(unsafeTemp, (UnixFileMode)0x01A4u); // 0644
        File.Move(unsafeTemp, keyFile, overwrite: true);
        await WaitForConditionAsync(
            () => loggerSpy.FormatAllEntries().Contains(nameof(CredentialFileFailureReason.UnsafePermissions), StringComparison.Ordinal),
            TimeSpan.FromSeconds(3)).ConfigureAwait(true);

        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "k2", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"], key2, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");

        string malformedTemp = Path.Combine(_sandboxDir, "malformed.tmp");
        // 3. Malformed JSON reload on valid 0600 file containing sentinels -> fails closed, retains k2, logs metadata-only!
        OwnerOnlyCredentialFile.WriteTextAtomic(malformedTemp, "{ \"malformed\": \"" + joinedSentinels, cancellationToken: TestContext.Current.CancellationToken);
        File.Move(malformedTemp, keyFile, overwrite: true);
        await WaitForConditionAsync(
            () => loggerSpy.FormatAllEntries().Contains(nameof(CredentialFileFailureReason.InvalidFormat), StringComparison.Ordinal),
            TimeSpan.FromSeconds(3)).ConfigureAwait(true);

        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "k2", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");

        // 4. Direct startup rejection via LoadConfidentialKeyConfigFile with real ILogger also logs metadata-only marker.
        using ConfigurationManager directConfig = new();
        directConfig["Folders:Confidentiality:KeyConfigFilePath"] = keyFile;
        Should.Throw<UnsafeCredentialFileException>(() =>
            FoldersWorkersHostComposition.LoadConfidentialKeyConfigFile(
                directConfig,
                directConfig,
                loggerSpy.CreateLogger("startup-probe")));

        int warnings = loggerSpy.WarningCount(13302);
        warnings.ShouldBe(2);
        using IDisposable registration = app.Configuration.GetReloadToken().RegisterChangeCallback(
            _ => throw new InvalidOperationException(UniquePathSentinel + joinedSentinels), null);
        OwnerOnlyCredentialFile.WriteTextAtomic(keyFile, Rotation("k4"), cancellationToken: TestContext.Current.CancellationToken);
        await WaitForConditionAsync(() => loggerSpy.WarningCount(13305) == 1, TimeSpan.FromSeconds(3)).ConfigureAwait(true);
        string.Equals(app.Configuration[Alias], "k4", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        loggerSpy.WarningCount(13302).ShouldBe(warnings);

        string recordedLogs = loggerSpy.FormatAllEntries();
        recordedLogs.Contains("(InvalidOperationException)", StringComparison.Ordinal).ShouldBeTrue("Expected subscriber exception type.");
        recordedLogs.Contains("configuration updated", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        recordedLogs.Contains(CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        recordedLogs.Contains(nameof(CredentialFileFailureReason.UnsafePermissions), StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        recordedLogs.Contains(nameof(CredentialFileFailureReason.InvalidFormat), StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        recordedLogs.Contains("k3-unsafe", StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        recordedLogs.Contains(key1, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        recordedLogs.Contains(key2, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        AssertNoSentinelsOrPath(recordedLogs);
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

    private static WebApplicationBuilder CreateWorkersBuilder(string keyConfigFilePath, string? permissionPolicy = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development,
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration[DaprAppChannelToken.ConfigurationKey] = "workers-keyfile-test-channel";
        builder.Configuration["Folders:Confidentiality:KeyConfigFilePath"] = keyConfigFilePath;
        if (permissionPolicy is not null)
        {
            builder.Configuration["Folders:Confidentiality:KeyConfigPermissionPolicy"] = permissionPolicy;
        }

        return builder;
    }

    private static string BuildKeyConfigJson(string tenantId, string keyAliasId, string keyBase64)
        => JsonSerializer.Serialize(new
        {
            Folders = new
            {
                Confidentiality = new
                {
                    Tenants = new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        [tenantId] = new
                        {
                            Keys = new[]
                            {
                                new
                                {
                                    KeyAliasId = keyAliasId,
                                    KeyBase64 = keyBase64,
                                    IsActive = true,
                                },
                            },
                        },
                    },
                },
            },
        });

    private static async Task WaitForConditionAsync(Func<bool> predicate, TimeSpan timeout)
    {
        Stopwatch sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (predicate())
            {
                return;
            }

            await Task.Delay(50, TestContext.Current.CancellationToken).ConfigureAwait(true);
        }

        predicate().ShouldBeTrue("Timed out waiting for live configuration reload.");
    }

    private static void AssertNoSentinelsOrPath(string payload)
    {
        payload.Contains(UniquePathSentinel, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        foreach (AuditLeakageSample sample in AuditLeakageCorpus.Samples)
        {
            AuditLeakageMatcher.Contains(payload, sample.Value).ShouldBeFalse($"Leaked audit corpus sentinel '{sample.Id}'.");
        }
    }

    [UnsupportedOSPlatform("windows")]
    private static UnixFileMode GetUnixMode(string path) => File.GetUnixFileMode(path);

    [UnsupportedOSPlatform("windows")]
    private static void SetUnixMode(string path, UnixFileMode mode) => File.SetUnixFileMode(path, mode);
}
