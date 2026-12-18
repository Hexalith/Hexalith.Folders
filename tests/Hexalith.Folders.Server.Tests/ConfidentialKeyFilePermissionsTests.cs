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

using Hexalith.Folders.CredentialFileConfiguration;
using Hexalith.Folders.CredentialFiles;
using Hexalith.Folders.Tests.Shared.AuditLeakage;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Server.Tests;

/// <summary>
/// Verifies handle-verified owner-only (<c>0600</c>) initial loading, explicit repair opt-in, atomic
/// live key-rotation reload, unsafe/malformed reload fail-closed retention, and non-vacuous metadata-only
/// <see cref="ILogger"/> redaction for Server's <c>Folders:Confidentiality:KeyConfigFilePath</c>.
/// </summary>
public sealed class ConfidentialKeyFilePermissionsTests : IDisposable
{
    private const string UniquePathSentinel = "UNIQUE_PATH_SENTINEL_13_3_SERVER";

    private readonly string _sandboxDir = Path.Combine(
        Path.GetTempPath(),
        $"{UniquePathSentinel}_{Guid.NewGuid():N}");

    /// <summary>Initializes a new instance of the <see cref="ConfidentialKeyFilePermissionsTests"/> class.</summary>
    public ConfidentialKeyFilePermissionsTests()
    {
        Directory.CreateDirectory(_sandboxDir);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RelativeHostPathObservesRotationDuringInitialRead(bool polling)
    {
        string path = Path.Combine(_sandboxDir, "relative.json");
        string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        OwnerOnlyCredentialFile.WriteTextAtomic(path, BuildKeyConfigJson("tenant-a", "initial", key),
            cancellationToken: TestContext.Current.CancellationToken);
        using PhysicalFileProvider files = new(_sandboxDir)
        {
            UsePollingFileWatcher = polling,
            UseActivePolling = polling,
        };
        using ConfigurationManager configuration = new();
        IConfigurationBuilder builder = configuration.SetFileProvider(files);
        configuration["Folders:Confidentiality:KeyConfigFilePath"] = "relative.json";
        FoldersServerHostComposition.LoadConfidentialKeyConfigFile(builder, configuration,
            platform: new RotatingCredentialFilePlatform(BuildKeyConfigJson("tenant-a", "rotated", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)))));
        await WaitForConditionAsync(() => string.Equals(
            configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "rotated", StringComparison.Ordinal),
            TimeSpan.FromSeconds(polling ? 10 : 3)).ConfigureAwait(true);
    }

    [Fact]
    public async Task DeletedDirectoryAndThrowingSubscriberDoNotStopSubsequentRotations()
    {
        string directory = Path.Combine(_sandboxDir, "mount");
        string path = Path.Combine(directory, "keys.json");
        const string alias = "Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId";
        void Write(string id) => OwnerOnlyCredentialFile.WriteTextAtomic(path,
            BuildKeyConfigJson("tenant-a", id, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),
            cancellationToken: TestContext.Current.CancellationToken);
        Write("first");
        ConcurrentQueue<CredentialFileFailureReason> failures = new();
        OwnerOnlyJsonConfigurationSource source = new(path, onReloadRejected: failures.Enqueue);
        using OwnerOnlyJsonConfigurationProvider provider = (OwnerOnlyJsonConfigurationProvider)source.Build(new ConfigurationBuilder());
        provider.Load();
        using IDisposable registration = provider.GetReloadToken().RegisterChangeCallback(
            _ => throw new InvalidOperationException(UniquePathSentinel), null);
        File.Delete(path);
        await WaitForConditionAsync(() => failures.Contains(CredentialFileFailureReason.NotFound),
            TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Directory.Delete(directory);
        provider.TryGet(alias, out string? retained).ShouldBeTrue();
        string.Equals(retained, "first", StringComparison.Ordinal).ShouldBeTrue();
        Write("second");
        await WaitForConditionAsync(() => failures.Contains(CredentialFileFailureReason.NotificationFailed),
            TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        provider.TryGet(alias, out string? published).ShouldBeTrue();
        string.Equals(published, "second", StringComparison.Ordinal).ShouldBeTrue();
        Write("third");
        await WaitForConditionAsync(() => provider.TryGet(alias, out string? current)
            && string.Equals(current, "third", StringComparison.Ordinal), TimeSpan.FromSeconds(10)).ConfigureAwait(true);
    }

    [Fact]
    public async Task Safe0600ConfidentialKeyFileLoadsIntoServerHostConfiguration()
    {
        string keyFile = Path.Combine(_sandboxDir, "private", "confidential-keys.json");
        string key1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        OwnerOnlyCredentialFile.WriteTextAtomic(keyFile, BuildKeyConfigJson("tenant-a", "k1", key1), cancellationToken: TestContext.Current.CancellationToken);

        WebApplicationBuilder builder = CreateServerBuilder(keyFile);
        _ = builder.AddFoldersServerHost();
        await using WebApplication app = builder.Build();

        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "k1", StringComparison.Ordinal).ShouldBeTrue();
        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"], key1, StringComparison.Ordinal).ShouldBeTrue();
    }

    [Theory]
    [InlineData(0x01A0u)] // 0640
    [InlineData(0x01A4u)] // 0644
    [InlineData(0x01B6u)] // 0666
    [InlineData(0x01EDu)] // 0755
    [InlineData(0x0000u)] // 0000
    [InlineData(0x0080u)] // 0200
    public void UnsafeConfidentialKeyFileAbortsServerStartupWithZeroSentinelOrPathLeakage(uint modeBits)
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
            WebApplicationBuilder builder = CreateServerBuilder(keyFile);
            UnsafeCredentialFileException ex = Should.Throw<UnsafeCredentialFileException>(() =>
                builder.AddFoldersServerHost());

            string.Equals(ex.Message, CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue();
            AssertNoSentinelsOrPath(ex.ToString());
        }
        finally
        {
            SetUnixMode(keyFile, CredentialFileConstants.RequiredFileMode);
        }
    }

    [Fact]
    public void MissingMalformedOversizeSymlinkAndFifoKeyFilesAbortServerStartupFailClosed()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // 1. Missing file
        string missingFile = Path.Combine(_sandboxDir, "missing-keys.json");
        Should.Throw<UnsafeCredentialFileException>(() =>
            CreateServerBuilder(missingFile).AddFoldersServerHost())
            .Reason.ShouldBe(CredentialFileFailureReason.NotFound);

        // 2. Malformed JSON with audit sentinels -> metadata-only UnsafeCredentialFileException (zero raw parser leak).
        string malformedFile = Path.Combine(_sandboxDir, "malformed-keys.json");
        string sentinelPayload = "{ \"broken\": \"" + string.Join(" ", AuditLeakageCorpus.Samples.Select(static s => s.Value)) + "\" ";
        OwnerOnlyCredentialFile.WriteTextAtomic(malformedFile, sentinelPayload, cancellationToken: TestContext.Current.CancellationToken);
        UnsafeCredentialFileException malformedEx = Should.Throw<UnsafeCredentialFileException>(() =>
            CreateServerBuilder(malformedFile).AddFoldersServerHost());
        malformedEx.Reason.ShouldBe(CredentialFileFailureReason.InvalidFormat);
        string.Equals(malformedEx.Message, CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue();
        AssertNoSentinelsOrPath(malformedEx.ToString());

        // 3. Oversize (> 64 KiB)
        string oversizeFile = Path.Combine(_sandboxDir, "oversize-keys.json");
        File.WriteAllText(oversizeFile, "{\"pad\":\"" + new string('x', CredentialFileConstants.DefaultMaxFileSizeBytes + 32) + "\"}");
        SetUnixMode(oversizeFile, CredentialFileConstants.RequiredFileMode);
        Should.Throw<UnsafeCredentialFileException>(() =>
            CreateServerBuilder(oversizeFile).AddFoldersServerHost())
            .Reason.ShouldBe(CredentialFileFailureReason.FileTooLarge);

        // 4. Symlink
        string realFile = Path.Combine(_sandboxDir, "real-keys.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(realFile, BuildKeyConfigJson("tenant-a", "k1", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))), cancellationToken: TestContext.Current.CancellationToken);
        string linkFile = Path.Combine(_sandboxDir, "linked-keys.json");
        File.CreateSymbolicLink(linkFile, realFile);
        Should.Throw<UnsafeCredentialFileException>(() =>
            CreateServerBuilder(linkFile).AddFoldersServerHost())
            .Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);

        // 5. FIFO
        string fifoFile = Path.Combine(_sandboxDir, "keys.fifo");
        using Process mkfifo = Process.Start(new ProcessStartInfo("mkfifo", fifoFile) { UseShellExecute = false })!;
        mkfifo.WaitForExit(5000).ShouldBeTrue();
        mkfifo.ExitCode.ShouldBe(0);
        Should.Throw<UnsafeCredentialFileException>(() =>
            CreateServerBuilder(fifoFile).AddFoldersServerHost())
            .Reason.ShouldBe(CredentialFileFailureReason.NonRegularFile);

        // 6. Invalid KeyConfigPermissionPolicy values (including numeric enum values "1" and "+1") fail closed.
        foreach (string invalidPolicy in new[] { "AllowInsecure", "1", "+1", "0" })
        {
            WebApplicationBuilder badPolicyBuilder = CreateServerBuilder(realFile, invalidPolicy);
            Should.Throw<UnsafeCredentialFileException>(() => badPolicyBuilder.AddFoldersServerHost())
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

        WebApplicationBuilder builder = CreateServerBuilder(keyFile, "RepairUnsafePermissions");
        _ = builder.AddFoldersServerHost();
        await using WebApplication app = builder.Build();

        GetUnixMode(keyFile).ShouldBe(CredentialFileConstants.RequiredFileMode);
        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "k1", StringComparison.Ordinal).ShouldBeTrue();

        // Symlink must still fail closed even under RepairUnsafePermissions.
        string linkFile = Path.Combine(_sandboxDir, "repair-symlink-keys.json");
        File.CreateSymbolicLink(linkFile, keyFile);
        Should.Throw<UnsafeCredentialFileException>(() =>
            CreateServerBuilder(linkFile, "RepairUnsafePermissions").AddFoldersServerHost())
            .Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);

        // 0000 owner-denied file must still fail closed even under RepairUnsafePermissions.
        SetUnixMode(keyFile, (UnixFileMode)0x0000u);
        try
        {
            Should.Throw<UnsafeCredentialFileException>(() =>
                CreateServerBuilder(keyFile, "RepairUnsafePermissions").AddFoldersServerHost())
                .Reason.ShouldBe(CredentialFileFailureReason.OwnerAccessDenied);
        }
        finally
        {
            SetUnixMode(keyFile, CredentialFileConstants.RequiredFileMode);
        }
    }

    [Fact]
    public async Task WellFormedInvalidKeyIsRejectedBeforePublication()
    {
        string path = Path.Combine(_sandboxDir, "semantic.json");
        string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string invalid = BuildKeyConfigJson("tenant-a", "invalid", "AA==");
        OwnerOnlyCredentialFile.WriteTextAtomic(path, invalid, cancellationToken: TestContext.Current.CancellationToken);
        using ConfigurationManager config = new();
        config["Folders:Confidentiality:KeyConfigFilePath"] = path;
        Should.Throw<UnsafeCredentialFileException>(() =>
            FoldersServerHostComposition.LoadConfidentialKeyConfigFile(config, config))
            .Reason.ShouldBe(CredentialFileFailureReason.InvalidFormat);
        OwnerOnlyCredentialFile.WriteTextAtomic(path, BuildKeyConfigJson("tenant-a", "valid", key),
            cancellationToken: TestContext.Current.CancellationToken);
        using ConfigurationManager active = new();
        active["Folders:Confidentiality:KeyConfigFilePath"] = path;
        ConcurrentQueue<CredentialFileFailureReason> failures = new();
        FoldersServerHostComposition.LoadConfidentialKeyConfigFile(active, active, onReloadRejected: failures.Enqueue);
        OwnerOnlyCredentialFile.WriteTextAtomic(path, invalid, cancellationToken: TestContext.Current.CancellationToken);
        await WaitForConditionAsync(() => failures.Contains(CredentialFileFailureReason.InvalidFormat),
            TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        string.Equals(active["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"], key,
            StringComparison.Ordinal).ShouldBeTrue();
        failures.Clear();
        OwnerOnlyCredentialFile.WriteTextAtomic(path, BuildKeyConfigJson("tenant-a", "reused", key),
            cancellationToken: TestContext.Current.CancellationToken);
        await WaitForConditionAsync(() => failures.Contains(CredentialFileFailureReason.InvalidFormat),
            TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        string.Equals(active["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "valid",
            StringComparison.Ordinal).ShouldBeTrue();
        OwnerOnlyCredentialFile.WriteTextAtomic(path, BuildKeyConfigJson("Tenant-A", "valid", key),
            cancellationToken: TestContext.Current.CancellationToken);
        await WaitForConditionAsync(() => active.GetSection("Folders:Confidentiality:Tenants").GetChildren()
            .Any(tenant => string.Equals(tenant.Key, "Tenant-A", StringComparison.Ordinal)), TimeSpan.FromSeconds(10)).ConfigureAwait(true);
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
        WebApplicationBuilder builder = CreateServerBuilder(keyFile);
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Trace);
        builder.Logging.AddProvider(loggerSpy);
        _ = builder.AddFoldersServerHost();

        await using WebApplication app = builder.Build();
        _ = app.UseFoldersServerPipeline();

        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "k1", StringComparison.Ordinal).ShouldBeTrue();

        // 1. Valid atomic 0600 rotation -> live reload picks up k2!
        OwnerOnlyCredentialFile.WriteTextAtomic(keyFile, BuildKeyConfigJson("tenant-a", "k2", key2), cancellationToken: TestContext.Current.CancellationToken);
        await WaitForConditionAsync(
            () => string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "k2", StringComparison.Ordinal),
            TimeSpan.FromSeconds(5)).ConfigureAwait(true);

        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "k2", StringComparison.Ordinal).ShouldBeTrue();
        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"], key2, StringComparison.Ordinal).ShouldBeTrue();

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
            TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "k2", StringComparison.Ordinal).ShouldBeTrue();
        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"], key2, StringComparison.Ordinal).ShouldBeTrue();

        SetUnixMode(keyFile, CredentialFileConstants.RequiredFileMode);
        // 3. Malformed JSON reload on valid 0600 file containing sentinels -> fails closed, retains k2, logs metadata-only!
        OwnerOnlyCredentialFile.WriteTextAtomic(keyFile, "{ \"malformed\": \"" + joinedSentinels, cancellationToken: TestContext.Current.CancellationToken);
        await WaitForConditionAsync(
            () => loggerSpy.FormatAllEntries().Contains(nameof(CredentialFileFailureReason.InvalidFormat), StringComparison.Ordinal),
            TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "k2", StringComparison.Ordinal).ShouldBeTrue();

        // 4. Direct startup rejection via LoadConfidentialKeyConfigFile with real ILogger also logs metadata-only marker.
        ConfigurationManager directConfig = new();
        directConfig["Folders:Confidentiality:KeyConfigFilePath"] = keyFile;
        Should.Throw<UnsafeCredentialFileException>(() =>
            FoldersServerHostComposition.LoadConfidentialKeyConfigFile(
                directConfig,
                directConfig,
                loggerSpy.CreateLogger("startup-probe")));

        string recordedLogs = loggerSpy.FormatAllEntries();
        recordedLogs.Contains(CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue();
        recordedLogs.Contains(nameof(CredentialFileFailureReason.UnsafePermissions), StringComparison.Ordinal).ShouldBeTrue();
        recordedLogs.Contains(nameof(CredentialFileFailureReason.InvalidFormat), StringComparison.Ordinal).ShouldBeTrue();
        recordedLogs.Contains("k3-unsafe", StringComparison.Ordinal).ShouldBeFalse();
        recordedLogs.Contains(key1, StringComparison.Ordinal).ShouldBeFalse();
        recordedLogs.Contains(key2, StringComparison.Ordinal).ShouldBeFalse();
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

    private static WebApplicationBuilder CreateServerBuilder(string keyConfigFilePath, string? permissionPolicy = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development,
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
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
        payload.Contains(UniquePathSentinel, StringComparison.Ordinal).ShouldBeFalse();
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
