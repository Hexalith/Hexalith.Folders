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
using Hexalith.Folders.EventStoreExtensions.Confidentiality;
using Hexalith.Folders.Tests.Shared.AuditLeakage;
using Hexalith.Folders.Tests.Shared.Credentials;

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
[Collection<CredentialWatchCollection>]
public sealed class ConfidentialKeyFilePermissionsTests : CredentialReloadTests, IDisposable
{
    private const string UniquePathSentinel = "UNIQUE_PATH_SENTINEL_13_3_SERVER";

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
    protected override string HostAssembly => typeof(FoldersServerHostComposition).Assembly.Location;

    /// <inheritdoc />
    private protected override void Load(ConfigurationManager config, ICredentialFilePlatform? platform = null,
        Action<CredentialFileFailureReason>? rejected = null, Action<string>? failed = null)
        => FoldersServerHostComposition.LoadConfidentialKeyConfigFile(config, config, platform: platform,
            onReloadRejected: rejected, onNotificationFailed: failed);

    /// <summary>Both production callbacks retain diagnostics between host registration and pipeline attachment.</summary>
    [Fact]
    public async Task PipelineDrainsPreStartupCredentialDiagnostics()
    {
        string logs = await VerifyPrePipelineDiagnosticsAsync(
            path => CreateServerBuilder(path), builder => builder.AddFoldersServerHost(), app => app.UseFoldersServerPipeline())
            .ConfigureAwait(true);
        AssertNoSentinelsOrPath(logs);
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

            string.Equals(ex.Message, CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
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
        string.Equals(malformedEx.Message, CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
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
        mkfifo.WaitForExit(5000).ShouldBeTrue("Expected credential invariant was not satisfied.");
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
        string.Equals(app.Configuration["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"], "k1", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");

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

    /// <summary>Shorthand active material can coexist with a single inactive overlap.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShorthandActiveKeyAllowsOneInactiveOverlap(bool hex)
    {
        const string tenant = "Folders:Confidentiality:Tenants:tenant-a:";
        byte[] active = RandomNumberGenerator.GetBytes(32);
        string path = Path.Combine(_sandboxDir, "shorthand.json");
        string payload = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            [tenant + "ActiveKeyAliasId"] = "active",
            [tenant + (hex ? "ActiveKeyHex" : "ActiveKeyBase64")] = hex ? Convert.ToHexString(active) : Convert.ToBase64String(active),
            [Alias] = "overlap",
            [tenant + "Keys:0:KeyBase64"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            [tenant + "Keys:0:IsActive"] = false,
        });
        OwnerOnlyCredentialFile.WriteTextAtomic(path, payload, cancellationToken: TestContext.Current.CancellationToken);
        using ConfigurationManager config = new();
        config["Folders:Confidentiality:KeyConfigFilePath"] = path;
        Load(config);
        string.Equals(config[tenant + "ActiveKeyAliasId"], "active", StringComparison.Ordinal).ShouldBeTrue("Expected shorthand active key.");
        string.Equals(config[Alias], "overlap", StringComparison.Ordinal).ShouldBeTrue("Expected inactive overlap.");
    }

    /// <summary>Proves an invalid second tenant cannot advance the first tenant's accepted history.</summary>
    [Fact]
    public void FailedMultiTenantRotationRollsBackEveryTenant()
    {
        const string tenantB = "Folders:Confidentiality:Tenants:tenant-b:Keys:0:KeyAliasId";
        static string Material() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string first = Material();
        string second = Material();
        string b1 = Material();
        string b3 = Material();
        string path = Path.Combine(_sandboxDir, "multi.json");
        using ConfigurationManager config = new();
        config["Folders:Confidentiality:KeyConfigFilePath"] = path;
        ConcurrentQueue<CredentialFileFailureReason> failures = new();

        void WritePair(string a, string keyA, string b, string keyB)
        {
            string json = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [Alias] = a,
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"] = keyA,
                [tenantB] = b,
                ["Folders:Confidentiality:Tenants:tenant-b:Keys:0:KeyBase64"] = keyB,
            });
            OwnerOnlyCredentialFile.WriteTextAtomic(path, json, cancellationToken: TestContext.Current.CancellationToken);
        }

        void AssertPair(string a, string b) =>
            (string.Equals(config[Alias], a, StringComparison.Ordinal) && string.Equals(config[tenantB], b, StringComparison.Ordinal))
                .ShouldBeTrue("Expected both tenant aliases from the last accepted configuration.");

        WritePair("k1", first, "b1", b1);
        Load(config, rejected: failures.Enqueue);
        AssertPair("k1", "b1");
        WritePair("k2", second, "b2", b1);
        ((IConfigurationRoot)config).Reload();
        failures.Single().ShouldBe(CredentialFileFailureReason.InvalidFormat);
        AssertPair("k1", "b1");
        WritePair("k1", first, "b3", b3);
        ((IConfigurationRoot)config).Reload();
        AssertPair("k1", "b3");
        WritePair("k2", Material(), "b3", b3);
        ((IConfigurationRoot)config).Reload();
        AssertPair("k2", "b3");
        failures.Count.ShouldBe(1);
    }

    /// <summary>Expired overlaps must match the accepted fingerprint, including under shorthand active keys.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExpiredOverlapMustMatchKnownAlias(bool malformed)
    {
        const string tenant = "Folders:Confidentiality:Tenants:tenant-a:";
        string initial = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string active = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string path = Path.Combine(_sandboxDir, "expired-overlap.json");
        void Publish(string material)
        {
            string payload = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [tenant + "ActiveKeyAliasId"] = "next",
                [tenant + "ActiveKeyBase64"] = active,
                [Alias] = "prior",
                [tenant + "Keys:0:KeyBase64"] = material,
                [tenant + "Keys:0:IsActive"] = false,
                [tenant + "Keys:0:ExpiresAt"] = "2000-01-01T00:00:00Z",
            });
            OwnerOnlyCredentialFile.WriteTextAtomic(path, payload, cancellationToken: TestContext.Current.CancellationToken);
        }

        OwnerOnlyCredentialFile.WriteTextAtomic(path, BuildKeyConfigJson("tenant-a", "prior", initial),
            cancellationToken: TestContext.Current.CancellationToken);
        using ConfigurationManager config = new();
        config["Folders:Confidentiality:KeyConfigFilePath"] = path;
        ConcurrentQueue<CredentialFileFailureReason> failures = new();
        Load(config, rejected: failures.Enqueue);
        Publish(malformed ? "!" : Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        ((IConfigurationRoot)config).Reload();
        failures.Single().ShouldBe(CredentialFileFailureReason.InvalidFormat);
        (config[tenant + "ActiveKeyAliasId"] is null).ShouldBeTrue("Rejected overlap must preserve prior configuration.");
        Publish(initial);
        ((IConfigurationRoot)config).Reload();
        string.Equals(config[tenant + "ActiveKeyAliasId"], "next", StringComparison.Ordinal)
            .ShouldBeTrue("Unchanged expired alias should permit rotation.");
        failures.Count.ShouldBe(1);
    }

    /// <summary>Inspects both initial and subsequent validation snapshots for retained key bytes.</summary>
    [Fact]
    public void ValidationHistoryStoresFingerprintsOnly()
    {
        string path = Path.Combine(_sandboxDir, "history.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(path, Rotation("first"), cancellationToken: TestContext.Current.CancellationToken);
        using ConfigurationManager config = new();
        config["Folders:Confidentiality:KeyConfigFilePath"] = path;
        Load(config);
        var validate = ((IConfigurationBuilder)config).Sources.OfType<OwnerOnlyJsonConfigurationSource>().Single().Validate!;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using ConfidentialTenantKeyRing first = (ConfidentialTenantKeyRing)validate(null, config.AsEnumerable().ToDictionary(StringComparer.Ordinal), now);
        first.IsKeyMaterialZeroed("tenant-a", "first").ShouldBeTrue("Initial history retained live material.");
        OwnerOnlyCredentialFile.WriteTextAtomic(path, Rotation("next"), cancellationToken: TestContext.Current.CancellationToken);
        ((IConfigurationRoot)config).Reload();
        using ConfidentialTenantKeyRing next = (ConfidentialTenantKeyRing)validate(first, config.AsEnumerable().ToDictionary(StringComparer.Ordinal), now);
        next.IsKeyMaterialZeroed("tenant-a", "first").ShouldBeTrue("Historical alias retained live material.");
        next.IsKeyMaterialZeroed("tenant-a", "next").ShouldBeTrue("New alias retained live material.");
        next.Dispose();
        Should.Throw<ObjectDisposedException>(() => next.FindValidationAlias("tenant-a", "next"));
    }

    /// <summary>An expired alias remains reserved across subsequent rotations without retaining raw material.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExpiredAliasHistorySurvivesRotation(bool reuseMaterial)
    {
        string path = Path.Combine(_sandboxDir, "expired-history.json");
        string expired = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string active = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        OwnerOnlyCredentialFile.WriteTextAtomic(path, BuildOverlapConfig("first", active, [("old", expired, true)]),
            cancellationToken: TestContext.Current.CancellationToken);
        using ConfigurationManager config = new();
        config["Folders:Confidentiality:KeyConfigFilePath"] = path;
        ConcurrentQueue<CredentialFileFailureReason> failures = new();
        Load(config, rejected: failures.Enqueue);
        OwnerOnlyCredentialFile.WriteTextAtomic(path, Rotation("second"), cancellationToken: TestContext.Current.CancellationToken);
        ((IConfigurationRoot)config).Reload();
        string.Equals(config[Alias], "second", StringComparison.Ordinal).ShouldBeTrue("Expected intermediate rotation.");
        string newActive = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string invalid = KeyWithOverlaps(newActive, (reuseMaterial ? "another" : "old",
            reuseMaterial ? expired : Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), true));
        OwnerOnlyCredentialFile.WriteTextAtomic(path, invalid, cancellationToken: TestContext.Current.CancellationToken);
        ((IConfigurationRoot)config).Reload();
        failures.Single().ShouldBe(CredentialFileFailureReason.InvalidFormat);
        string.Equals(config[Alias], "second", StringComparison.Ordinal).ShouldBeTrue("Rejected aliases must retain prior settings.");
    }

    /// <summary>A closed alias cannot be restored as a live overlap, even with its original material.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClosedOverlapCannotBeReopenedByFileReload(bool expired)
    {
        const string expiry = "Folders:Confidentiality:Tenants:tenant-a:Keys:0:ExpiresAt";
        string path = Path.Combine(_sandboxDir, "closed-overlap.json");
        string active = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string overlap = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string live = KeyWithOverlaps(active, ("old", overlap, false));
        void Publish(string json) => OwnerOnlyCredentialFile.WriteTextAtomic(path, json, cancellationToken: TestContext.Current.CancellationToken);

        Publish(live);
        using ConfigurationManager config = new();
        config["Folders:Confidentiality:KeyConfigFilePath"] = path;
        ConcurrentQueue<CredentialFileFailureReason> failures = new();
        Load(config, rejected: failures.Enqueue);
        Publish(expired ? KeyWithOverlaps(active, ("old", overlap, true)) : KeyWithOverlaps(active));
        ((IConfigurationRoot)config).Reload();
        failures.IsEmpty.ShouldBeTrue("Closing a live overlap should succeed.");
        string? closedAlias = config[Alias];
        string? closedExpiry = config[expiry];
        (expired ? closedExpiry is not null : closedAlias is null).ShouldBeTrue("Expected a closed overlap.");

        Publish(live);
        ((IConfigurationRoot)config).Reload();
        failures.Single().ShouldBe(CredentialFileFailureReason.InvalidFormat);
        (string.Equals(config[Alias], closedAlias, StringComparison.Ordinal)
            && string.Equals(config[expiry], closedExpiry, StringComparison.Ordinal))
            .ShouldBeTrue("Rejected overlap must preserve the last valid configuration.");
    }

    private static string KeyWithOverlaps(string active, params (string Alias, string Material, bool Expired)[] overlaps)
        => BuildOverlapConfig("candidate", active, overlaps);

    private static string BuildOverlapConfig(string alias, string active, (string Alias, string Material, bool Expired)[] overlaps)
        => JsonSerializer.Serialize(new
        {
            Folders = new
            {
                Confidentiality = new
                {
                    Tenants = new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["tenant-a"] = new
                        {
                            ActiveKeyAliasId = alias,
                            ActiveKeyBase64 = active,
                            Keys = overlaps.Select(entry => new
                            {
                                KeyAliasId = entry.Alias,
                                KeyBase64 = entry.Material,
                                IsActive = false,
                                ExpiresAt = entry.Expired ? "2000-01-01T00:00:00Z" : null,
                            }),
                        },
                    },
                },
            },
        });

    /// <summary>Each case has independent initial and watched candidates and a separate rejection queue.</summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("empty")]
    [InlineData("second-empty")]
    [InlineData("short")]
    [InlineData("inactive")]
    [InlineData("expired")]
    [InlineData("expired-malformed")]
    [InlineData("expired-reuses-active")]
    [InlineData("expired-reuses-overlap")]
    [InlineData("expired-reuses-expired")]
    [InlineData("duplicate-live-alias")]
    [InlineData("duplicate-expired-alias")]
    [InlineData("duplicate-active-alias")]
    [InlineData("split-tenant")]
    [InlineData("split-tenant-flat")]
    [InlineData("changed")]
    [InlineData("reused")]
    [InlineData("historical")]
    public async Task WellFormedInvalidKeyIsRejectedBeforePublication(string scenario)
    {
        string path = Path.Combine(_sandboxDir, "semantic.json");
        string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string initial = BuildKeyConfigJson("tenant-a", "valid", key);
        string candidate = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string overlap = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string invalid = scenario switch
        {
            "missing" => "{}",
            "empty" => """{"Folders:Confidentiality:Tenants:tenant-a:Keys":[]}""",
            "second-empty" => initial.Insert(1, "\"Folders:Confidentiality:Tenants:tenant-b:Keys\":[],"),
            "short" => BuildKeyConfigJson("tenant-a", "short", "AA=="),
            "inactive" => initial.Replace("true", "false", StringComparison.Ordinal),
            "expired" => initial.Replace("\"IsActive\":true", "\"IsActive\":true,\"ExpiresAt\":\"2000-01-01T00:00:00Z\"", StringComparison.Ordinal),
            "expired-malformed" => KeyWithOverlaps(candidate, ("old", "!", true)),
            "expired-reuses-active" => KeyWithOverlaps(candidate, ("old", candidate, true)),
            "expired-reuses-overlap" => KeyWithOverlaps(candidate, ("old", overlap, true), ("other", overlap, false)),
            "expired-reuses-expired" => KeyWithOverlaps(candidate, ("old", overlap, true), ("other", overlap, true)),
            "duplicate-live-alias" => KeyWithOverlaps(candidate, ("old", overlap, false), (" old ", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), false)),
            "duplicate-expired-alias" => KeyWithOverlaps(candidate, ("old", overlap, true), ("old", overlap, true)),
            "duplicate-active-alias" => KeyWithOverlaps(candidate, ("candidate", overlap, true)),
            "split-tenant" => JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["Folders:Confidentiality:Tenants"] = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["Tenant-A"] = new { ActiveKeyAliasId = "next" },
                    ["tenant-a"] = new { ActiveKeyBase64 = candidate },
                },
            }),
            "split-tenant-flat" => JsonSerializer.Serialize(new Dictionary<string, string>
            {
                [Alias] = "next",
                ["folders:confidentiality:TENANTS:Tenant-A:Keys:0:KeyBase64"] = candidate,
            }),
            "changed" => Rotation("valid"),
            _ => BuildKeyConfigJson("tenant-a", "reused", key),
        };
        void Publish(string json) => OwnerOnlyCredentialFile.WriteTextAtomic(path, json, cancellationToken: TestContext.Current.CancellationToken);
        CredentialTestLogger logger = new();
        if (scenario is not ("changed" or "reused" or "historical"))
        {
            Publish(invalid);
            using ConfigurationManager startup = new();
            startup["Folders:Confidentiality:KeyConfigFilePath"] = path;
            Should.Throw<UnsafeCredentialFileException>(() =>
                FoldersServerHostComposition.LoadConfidentialKeyConfigFile(startup, startup, logger)).Reason.ShouldBe(CredentialFileFailureReason.InvalidFormat);
        }

        Publish(initial);
        using ConfigurationManager config = new();
        config["Folders:Confidentiality:KeyConfigFilePath"] = path;
        ConcurrentQueue<CredentialFileFailureReason> failures = new();
        FoldersServerHostComposition.LoadConfidentialKeyConfigFile(config, config, logger, failures.Enqueue);
        if (scenario == "historical")
        {
            Publish(Rotation("next"));
            ((IConfigurationRoot)config).Reload();
            string.Equals(config[Alias], "next", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        }

        string? retained = config[Alias];
        string? material = config["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"];
        Publish(invalid);
        await WaitForConditionAsync(() => failures.Contains(CredentialFileFailureReason.InvalidFormat), TimeSpan.FromSeconds(3)).ConfigureAwait(true);
        string.Equals(config[Alias], retained, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        string.Equals(config["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"], material, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        logger.WarningCount(13302).ShouldBe(1);
        failures.Clear();
        Publish(BuildKeyConfigJson("Tenant-A", "valid", key));
        await WaitForConditionAsync(() => config.GetSection("Folders:Confidentiality:Tenants").GetChildren()
            .Select(t => t.Key).SequenceEqual(["Tenant-A"], StringComparer.Ordinal), TimeSpan.FromSeconds(3)).ConfigureAwait(true);
        failures.IsEmpty.ShouldBeTrue("Expected credential invariant was not satisfied.");
        foreach (string secret in new[] { key, candidate, overlap })
        {
            logger.FormatAllEntries().Contains(secret, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        }

        AssertNoSentinelsOrPath(logger.FormatAllEntries());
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
            FoldersServerHostComposition.LoadConfidentialKeyConfigFile(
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
