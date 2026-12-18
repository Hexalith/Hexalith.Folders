using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Hexalith.Folders.Cli.Credentials;
using Hexalith.Folders.Cli.Tests.TestSupport;
using Hexalith.Folders.CredentialFiles;
using Hexalith.Folders.Tests.Shared.AuditLeakage;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Cli.Tests;

/// <summary>
/// Exercises every Story 13.3 credential-file permission, ownership, symlink/FIFO, Windows ACL seam,
/// atomic replacement/restoration, timeout/size/I/O, and secret-sentinel redaction invariant across
/// <see cref="OwnerOnlyCredentialFile"/>, <see cref="CredentialStore"/>, and the CLI pipeline.
/// </summary>
public sealed class CredentialFilePermissionsTests : IDisposable
{
    private const string UmaskChildTargetEnvVar = "HEXALITH_TEST_UMASK_WRITE_TARGET";
    private const string UmaskChildPayloadEnvVar = "HEXALITH_TEST_UMASK_WRITE_PAYLOAD";
    private const string UniquePathSentinel = "UNIQUE_PATH_SENTINEL_13_3_CLI";

    private readonly string _sandboxDir = Path.Combine(
        Path.GetTempPath(),
        $"{UniquePathSentinel}_{Guid.NewGuid():N}");

    /// <summary>Initializes a new instance of the <see cref="CredentialFilePermissionsTests"/> class.</summary>
    public CredentialFilePermissionsTests()
    {
        Directory.CreateDirectory(_sandboxDir);
    }

    /// <summary>
    /// Child-process entry probe invoked under explicit <c>umask 0000</c> and <c>umask 0022</c> shells
    /// to prove <see cref="OwnerOnlyCredentialFile.WriteTextAtomic"/> creates private <c>0700</c> parent
    /// directories and <c>0600</c> files before any secret byte is written.
    /// </summary>
    [Fact]
    public void ChildProcessUmaskWriteProbe()
    {
        string? target = Environment.GetEnvironmentVariable(UmaskChildTargetEnvVar);
        string? payload = Environment.GetEnvironmentVariable(UmaskChildPayloadEnvVar);
        if (string.IsNullOrWhiteSpace(target))
        {
            // Standalone run: still verify non-vacuous atomic 0600 creation in sandbox.
            string standalone = Path.Combine(_sandboxDir, "standalone-private", "credentials.json");
            OwnerOnlyCredentialFile.WriteTextAtomic(standalone, "{\"tenants\":{\"default\":{\"token\":\"standalone-tok\"}}}", cancellationToken: TestContext.Current.CancellationToken);
            OwnerOnlyCredentialFile.ReadText(standalone, cancellationToken: TestContext.Current.CancellationToken).Contains("standalone-tok", StringComparison.Ordinal).ShouldBeTrue();
            if (!OperatingSystem.IsWindows())
            {
                AssertUnixMode(standalone, CredentialFileConstants.RequiredFileMode);
                AssertUnixMode(Path.GetDirectoryName(standalone)!, CredentialFileConstants.RequiredDirectoryMode);
            }

            return;
        }

        if (OperatingSystem.IsWindows())
        {
            return;
        }

        bool verifiedEmpty = false;
        UnixCredentialFilePlatform platform = new(beforeFirstWrite: handle =>
        {
            verifiedEmpty = !OperatingSystem.IsWindows() && RandomAccess.GetLength(handle) == 0
                && File.GetUnixFileMode(handle) == CredentialFileConstants.RequiredFileMode;
        });
        OwnerOnlyCredentialFile.WriteTextAtomic(target, payload ?? string.Empty,
            platform: platform, cancellationToken: TestContext.Current.CancellationToken);
        verifiedEmpty.ShouldBeTrue("Staging mode or length was invalid before writing.");
    }

    [Theory]
    [InlineData("0000")]
    [InlineData("0022")]
    public async Task ChildProcessUnderPermissiveUmaskCreatesPrivate0700ParentAnd0600CredentialFile(string umaskOctal)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string privateParent = Path.Combine(_sandboxDir, $"umask-{umaskOctal}-parent");
        string targetPath = Path.Combine(privateParent, "credentials.json");
        string payload = "{\"tenants\":{\"default\":{\"token\":\"synthetic-umask-token-" + umaskOctal + "\"}}}";

        string assemblyPath = typeof(CredentialFilePermissionsTests).Assembly.Location;
        ProcessStartInfo start = new("/bin/sh")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(
            "umask \"$1\" && exec dotnet \"$2\" -noLogo -noColor -method Hexalith.Folders.Cli.Tests.CredentialFilePermissionsTests.ChildProcessUmaskWriteProbe");
        start.ArgumentList.Add("sh");
        start.ArgumentList.Add(umaskOctal);
        start.ArgumentList.Add(assemblyPath);
        start.Environment[UmaskChildTargetEnvVar] = targetPath;
        start.Environment[UmaskChildPayloadEnvVar] = payload;

        using Process process = Process.Start(start)!;
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(true);

            _ = await stdoutTask.ConfigureAwait(true);
            _ = await stderrTask.ConfigureAwait(true);
            process.ExitCode.ShouldBe(0, "Owner-only child probe failed.");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                using CancellationTokenSource cleanup = new(TimeSpan.FromSeconds(5));
                await process.WaitForExitAsync(cleanup.Token).ConfigureAwait(true);
            }
        }

        File.Exists(targetPath).ShouldBeTrue();
        AssertUnixMode(privateParent, CredentialFileConstants.RequiredDirectoryMode);
        AssertUnixMode(targetPath, CredentialFileConstants.RequiredFileMode);
        string.Equals(OwnerOnlyCredentialFile.ReadText(targetPath, cancellationToken: TestContext.Current.CancellationToken), payload, StringComparison.Ordinal).ShouldBeTrue();
        Directory.GetFiles(privateParent, "*.tmp").Length.ShouldBe(0);
    }

    [Fact]
    public void WriteReplaceAndRestorePreserve0600AndLeaveNoOrphanTempFiles()
    {
        string path = Path.Combine(_sandboxDir, "private-store", "credentials.json");
        CredentialStore store = new(path);

        store.WriteToken("default", "initial-token");
        string.Equals(store.TryReadToken("default"), "initial-token", StringComparison.Ordinal).ShouldBeTrue();
        if (!OperatingSystem.IsWindows())
        {
            AssertUnixMode(Path.GetDirectoryName(path)!, CredentialFileConstants.RequiredDirectoryMode);
            AssertUnixMode(path, CredentialFileConstants.RequiredFileMode);
        }

        string originalSnapshot = OwnerOnlyCredentialFile.ReadText(path, cancellationToken: TestContext.Current.CancellationToken);

        store.WriteToken("acme", "acme-token");
        string.Equals(store.TryReadToken("default"), "initial-token", StringComparison.Ordinal).ShouldBeTrue();
        string.Equals(store.TryReadToken("acme"), "acme-token", StringComparison.Ordinal).ShouldBeTrue();

        store.Restore(originalSnapshot);
        string.Equals(store.TryReadToken("default"), "initial-token", StringComparison.Ordinal).ShouldBeTrue();
        (store.TryReadToken("acme") is null).ShouldBeTrue();
        if (!OperatingSystem.IsWindows())
        {
            AssertUnixMode(path, CredentialFileConstants.RequiredFileMode);
        }

        Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp").Length.ShouldBe(0);
    }

    [Theory]
    [InlineData(65001)]
    [InlineData(1200)]
    [InlineData(1201)]
    [InlineData(12000)]
    [InlineData(12001)]
    public void BomCredentialPreservesFilePrecedence(int codePage)
    {
        string path = Path.Combine(_sandboxDir, "bom.json");
        Encoding encoding = Encoding.GetEncoding(codePage);
        const string json = """{"tenants":{"default":{"token":"file-value"}}}""";
        OwnerOnlyCredentialFile.WriteBytesAtomic(path, [.. encoding.GetPreamble(), .. encoding.GetBytes(json)],
            cancellationToken: TestContext.Current.CancellationToken);
        CredentialResolver resolver = new(_ => null, path);
        string.Equals(resolver.ResolveToken("fallback"), "file-value", StringComparison.Ordinal).ShouldBeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnsafeRestoreNeedsExplicitRepair(bool binary)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string path = Path.Combine(_sandboxDir, "restore.json");
        CredentialStore store = new(path);
        store.Restore("prior");
        SetUnixMode(path, CredentialFileConstants.RequiredFileMode | UnixFileMode.GroupRead);
        void Restore(CredentialStore target)
        {
            if (binary)
            {
                target.Restore("next"u8);
            }
            else
            {
                target.Restore("next");
            }
        }

        Should.Throw<UnsafeCredentialFileException>(() => Restore(store)).Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue();
        Restore(new CredentialStore(path, CredentialFilePermissionPolicy.RepairUnsafePermissions));
        AssertUnixMode(path, CredentialFileConstants.RequiredFileMode);
        string.Equals(File.ReadAllText(path), "next", StringComparison.Ordinal).ShouldBeTrue();
    }

    [Fact]
    public void UntrustedDirectoryAndSwappedStagingEntryCannotPublish()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string directory = Path.Combine(_sandboxDir, "publish");
        string path = Path.Combine(directory, "target");
        CredentialStore store = new(path);
        store.Restore("prior");
        SetUnixMode(directory, CredentialFileConstants.RequiredDirectoryMode | UnixFileMode.GroupWrite);
        Should.Throw<UnsafeCredentialFileException>(() => store.Restore("next")).Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        SetUnixMode(directory, CredentialFileConstants.RequiredDirectoryMode);
        bool swapped = false;
        UnixCredentialFilePlatform platform = new(beforeFirstWrite: _ =>
        {
            string temp = Directory.GetFiles(directory, "*.tmp").Single();
            File.Move(temp, Path.Combine(directory, "moved"));
            File.WriteAllText(temp, "swap");
            if (!OperatingSystem.IsWindows())
            {
                SetUnixMode(temp, CredentialFileConstants.RequiredFileMode);
            }
            swapped = true;
        });
        Should.Throw<UnsafeCredentialFileException>(() => OwnerOnlyCredentialFile.WriteTextAtomic(
            path, "next", platform: platform, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        swapped.ShouldBeTrue();
        string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue();
    }

    [Fact]
    public void NativeMacExtendedAccessIsRejectedEvenWithRepair()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Assert.Skip("Requires macOS extended ACLs.");
        }

        string path = Path.Combine(_sandboxDir, "acl");
        CredentialStore store = new(path, CredentialFilePermissionPolicy.RepairUnsafePermissions);
        store.Restore("prior");
        using Process chmod = Process.Start(new ProcessStartInfo("/bin/chmod")
        {
            ArgumentList = { "+a", "everyone allow read", path },
            RedirectStandardError = true,
            UseShellExecute = false,
        })!;
        chmod.WaitForExit(5000).ShouldBeTrue();
        chmod.ExitCode.ShouldBe(0);
        Should.Throw<UnsafeCredentialFileException>(() => store.TryReadToken("default")).Reason.ShouldBe(CredentialFileFailureReason.UnsafeAcl);
        Should.Throw<UnsafeCredentialFileException>(() => store.Restore("next")).Reason.ShouldBe(CredentialFileFailureReason.UnsafeAcl);
    }

    [Fact]
    public void NativeWindowsRejectsJunctionAncestorsAndDanglingLinks()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Windows NTFS.");
            return;
        }

        string directory = Path.Combine(_sandboxDir, "directory");
        string link = Path.Combine(_sandboxDir, "junction");
        new CredentialStore(Path.Combine(directory, "credential")).Restore("initial");
        using Process junction = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            WorkingDirectory = _sandboxDir,
            ArgumentList = { "/d", "/c", "mklink", "/J", "junction", "directory" },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        })!;
        junction.WaitForExit(5000).ShouldBeTrue();
        junction.ExitCode.ShouldBe(0);
        CredentialStore linked = new(Path.Combine(link, "credential"));
        Should.Throw<UnsafeCredentialFileException>(() => linked.ValidateExisting()).Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
        Should.Throw<UnsafeCredentialFileException>(() => linked.Restore("next")).Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
        Directory.Move(directory, Path.Combine(_sandboxDir, "moved"));
        Should.Throw<UnsafeCredentialFileException>(() => linked.ValidateExisting()).Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
        Directory.Delete(link);
    }

    [Fact]
    public void NativeWindowsRepairPersistsAndGroupDenialSurvivesReplacementAttempts()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Windows NTFS.");
            return;
        }

        string path = Path.Combine(_sandboxDir, "private", "credential");
        CredentialStore store = new(path);
        store.Restore("prior");
        FileInfo file = new(path);
        SecurityIdentifier everyone = new(WellKnownSidType.WorldSid, null);
        FileSecurity security = file.GetAccessControl();
        security.AddAccessRule(new FileSystemAccessRule(everyone, FileSystemRights.ReadData, AccessControlType.Allow));
        file.SetAccessControl(security);
        Should.Throw<UnsafeCredentialFileException>(() => store.Restore("next")).Reason.ShouldBe(CredentialFileFailureReason.UnsafeAcl);
        CredentialStore repair = new(path, CredentialFilePermissionPolicy.RepairUnsafePermissions);
        repair.ValidateExisting();
        file.GetAccessControl().AreAccessRulesProtected.ShouldBeTrue();
        store.ValidateExisting();
        store.Restore("next");
        store.ValidateExisting();
        string.Equals(File.ReadAllText(path), "next", StringComparison.Ordinal).ShouldBeTrue();
        // Isolate sharing errors from access checks on the denial below.
        using (FileStream held = new(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Should.Throw<UnsafeCredentialFileException>(() => store.TryReadToken("default")).Reason.ShouldBe(CredentialFileFailureReason.IoFailure);
        }

        security = file.GetAccessControl();
        security.AddAccessRule(new FileSystemAccessRule(everyone, FileSystemRights.WriteData, AccessControlType.Deny));
        file.SetAccessControl(security);
        Should.Throw<UnsafeCredentialFileException>(() => repair.Restore("denied")).Reason.ShouldBe(CredentialFileFailureReason.OwnerAccessDenied);
        file.GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>().Any(rule => OperatingSystem.IsWindows() && rule.AccessControlType == AccessControlType.Deny).ShouldBeTrue();
    }

    [Fact]
    public void PreWriteModeFailureAbortsAndUnlinksTempWithoutModifyingExistingTarget()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string path = Path.Combine(_sandboxDir, "prewrite-check.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(path, "original-safe-bytes", cancellationToken: TestContext.Current.CancellationToken);

        uint realUid = UnixCredentialFilePlatform.GetCurrentEffectiveUid();
        UnixCredentialFilePlatform faultyPlatform = new(
            fstatOverride: _ => new UnixStatInfo(UnixStatInfo.RegularFileType | 0x01A4u, realUid, 0));

        UnsafeCredentialFileException ex = Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.WriteTextAtomic(path, "replacement-secret", platform: faultyPlatform, cancellationToken: TestContext.Current.CancellationToken));

        ex.Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        string.Equals(ex.Message, CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue();
        string.Equals(OwnerOnlyCredentialFile.ReadText(path, cancellationToken: TestContext.Current.CancellationToken), "original-safe-bytes", StringComparison.Ordinal).ShouldBeTrue();
        Directory.GetFiles(_sandboxDir, "*.tmp").Length.ShouldBe(0);
    }

    [Theory]
    [InlineData(0x01A0u)] // 0640
    [InlineData(0x01A4u)] // 0644
    [InlineData(0x0184u)] // 0604
    [InlineData(0x01B0u)] // 0660
    [InlineData(0x01B6u)] // 0666
    [InlineData(0x01C0u)] // 0700
    [InlineData(0x01EDu)] // 0755
    [InlineData(0x0980u)] // 4600 (setuid)
    [InlineData(0x0580u)] // 2600 (setgid)
    [InlineData(0x0380u)] // 1600 (sticky)
    public async Task UnsafeUnixModesFailClosedPreReadAndExit64InCli(uint modeBits)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string path = Path.Combine(_sandboxDir, $"unsafe-{Convert.ToString(modeBits, 8)}.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(path, "{\"tenants\":{\"default\":{\"token\":\"secret-should-not-read\"}}}", cancellationToken: TestContext.Current.CancellationToken);
        SetUnixMode(path, (UnixFileMode)modeBits);

        // Some containers/filesystems strip setuid/setgid on non-root chmod; verify actual mode or test via seam.
        UnixFileMode actualMode = GetUnixMode(path);
        if (((uint)actualMode & UnixStatInfo.PermissionMask) != modeBits)
        {
            UnixCredentialFilePlatform seamPlatform = new(
                getEffectiveUid: () => 1000u,
                fstatOverride: _ => new UnixStatInfo(UnixStatInfo.RegularFileType | modeBits, 1000u, 32));
            UnsafeCredentialFileException seamEx = Should.Throw<UnsafeCredentialFileException>(() =>
                OwnerOnlyCredentialFile.ReadText(path, platform: seamPlatform, cancellationToken: TestContext.Current.CancellationToken));
            seamEx.Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
            string.Equals(seamEx.Message, CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue();
            return;
        }

        UnsafeCredentialFileException ex = Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(path, cancellationToken: TestContext.Current.CancellationToken));
        ex.Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        string.Equals(ex.Message, CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue();

        CliTestHarness harness = new() { CredentialsFilePath = path };
        int exit = await harness.RunAsync(
            "folder", "create-repo-backed",
            "--base-address", "https://folders.invalid/",
            "--task-id", "task_1",
            "--idempotency-key", "key_1",
            "--request", "{}",
            "--correlation-id", "corr-unsafe-mode",
            "--output", "json").ConfigureAwait(true);

        exit.ShouldBe(64);
        harness.ClientFactoryInvoked.ShouldBeFalse();
        harness.Console.StdErr.Contains("client_configuration_error", StringComparison.Ordinal).ShouldBeTrue();
        harness.Console.StdErr.Contains(CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue();
        harness.Console.StdErr.Contains("secret-should-not-read", StringComparison.Ordinal).ShouldBeFalse();
        harness.Console.StdErr.Contains(UniquePathSentinel, StringComparison.Ordinal).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0x0000u)] // 0000
    [InlineData(0x0080u)] // 0200
    public void DeniedOwnerModesFailClosedOnDiskAndUnderSimulatedRootUid0EvenWithRepairPolicy(uint modeBits)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string path = Path.Combine(_sandboxDir, $"denied-{Convert.ToString(modeBits, 8)}.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(path, "{\"tenants\":{\"default\":{\"token\":\"denied-owner-token\"}}}", cancellationToken: TestContext.Current.CancellationToken);

        // 1. Simulated UID 0 (root) where openat succeeds on a 0000/0200 file: VerifyOpenHandle MUST reject
        //    with OwnerAccessDenied BEFORE entering RepairUnsafePermissions and NEVER invoke fchmod.
        bool chmodCalled = false;
        UnixCredentialFilePlatform simulatedRootPlatform = new(
            getEffectiveUid: () => 0u,
            fstatOverride: _ => new UnixStatInfo(UnixStatInfo.RegularFileType | modeBits, 0u, 32),
            fchmodOverride: (_, _) =>
            {
                chmodCalled = true;
                return 0;
            });

        UnsafeCredentialFileException rootFailClosed = Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(path, CredentialFilePermissionPolicy.FailClosed, platform: simulatedRootPlatform, cancellationToken: TestContext.Current.CancellationToken));
        rootFailClosed.Reason.ShouldBe(CredentialFileFailureReason.OwnerAccessDenied);

        UnsafeCredentialFileException rootRepair = Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(path, CredentialFilePermissionPolicy.RepairUnsafePermissions, platform: simulatedRootPlatform, cancellationToken: TestContext.Current.CancellationToken));
        rootRepair.Reason.ShouldBe(CredentialFileFailureReason.OwnerAccessDenied);
        chmodCalled.ShouldBeFalse();

        // 2. Real filesystem 0000/0200 mode also fails closed under both policies.
        SetUnixMode(path, (UnixFileMode)modeBits);
        try
        {
            Should.Throw<UnsafeCredentialFileException>(() =>
                OwnerOnlyCredentialFile.ReadText(path, CredentialFilePermissionPolicy.FailClosed, cancellationToken: TestContext.Current.CancellationToken))
                .Reason.ShouldBe(CredentialFileFailureReason.OwnerAccessDenied);

            Should.Throw<UnsafeCredentialFileException>(() =>
                OwnerOnlyCredentialFile.ReadText(path, CredentialFilePermissionPolicy.RepairUnsafePermissions, cancellationToken: TestContext.Current.CancellationToken))
                .Reason.ShouldBe(CredentialFileFailureReason.OwnerAccessDenied);
        }
        finally
        {
            SetUnixMode(path, CredentialFileConstants.RequiredFileMode);
        }
    }

    [Fact]
    public void WrongOwnerUidFailsClosedEvenUnderRepairUnsafePermissions()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string path = Path.Combine(_sandboxDir, "wrong-owner.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(path, "owner-secret", cancellationToken: TestContext.Current.CancellationToken);
        SetUnixMode(path, (UnixFileMode)0x01A4u); // 0644

        bool chmodCalled = false;
        UnixCredentialFilePlatform wrongOwnerPlatform = new(
            getEffectiveUid: () => 424242u,
            fstatOverride: _ => new UnixStatInfo(UnixStatInfo.RegularFileType | 0x01A4u, 1000u, 12),
            fchmodOverride: (_, _) =>
            {
                chmodCalled = true;
                return 0;
            });

        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(path, CredentialFilePermissionPolicy.FailClosed, platform: wrongOwnerPlatform, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.WrongOwner);

        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(path, CredentialFilePermissionPolicy.RepairUnsafePermissions, platform: wrongOwnerPlatform, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.WrongOwner);

        chmodCalled.ShouldBeFalse();
    }

    [Fact]
    public void ExplicitRepairFixesOwnerOwnedRegular0644FileAndFailsClosedOnChmodErrors()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string path = Path.Combine(_sandboxDir, "repairable.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(path, "{\"tenants\":{\"default\":{\"token\":\"repaired-token\"}}}", cancellationToken: TestContext.Current.CancellationToken);
        SetUnixMode(path, (UnixFileMode)0x01A4u); // 0644

        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(path, CredentialFilePermissionPolicy.FailClosed, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);

        string repaired = OwnerOnlyCredentialFile.ReadText(path, CredentialFilePermissionPolicy.RepairUnsafePermissions, cancellationToken: TestContext.Current.CancellationToken);
        repaired.Contains("repaired-token", StringComparison.Ordinal).ShouldBeTrue();
        AssertUnixMode(path, CredentialFileConstants.RequiredFileMode);

        // Simulated fchmod failure -> RepairFailed.
        SetUnixMode(path, (UnixFileMode)0x01A4u);
        UnixCredentialFilePlatform failingChmod = new(fchmodOverride: (_, _) => 1);
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(path, CredentialFilePermissionPolicy.RepairUnsafePermissions, platform: failingChmod, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.RepairFailed);

        // Simulated post-repair fstat still showing 0644 -> RepairFailed.
        UnixCredentialFilePlatform stickyBadStat = new(
            getEffectiveUid: () => 1000u,
            fstatOverride: _ => new UnixStatInfo(UnixStatInfo.RegularFileType | 0x01A4u, 1000u, 20),
            fchmodOverride: (_, _) => 0);
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(path, CredentialFilePermissionPolicy.RepairUnsafePermissions, platform: stickyBadStat, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.RepairFailed);
    }

    [Fact]
    public void SymlinksDanglingSymlinksParentSymlinksAndFifosFailClosedWithoutHanging()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string realFile = Path.Combine(_sandboxDir, "real-target.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(realFile, "real-secret", cancellationToken: TestContext.Current.CancellationToken);

        // 1. File symlink
        string fileLink = Path.Combine(_sandboxDir, "file-link.json");
        File.CreateSymbolicLink(fileLink, realFile);
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(fileLink, CredentialFilePermissionPolicy.RepairUnsafePermissions, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.WriteTextAtomic(fileLink, "overwrite-attempt", cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
        string.Equals(OwnerOnlyCredentialFile.ReadText(realFile, cancellationToken: TestContext.Current.CancellationToken), "real-secret", StringComparison.Ordinal).ShouldBeTrue();

        // 2. Dangling symlink
        string danglingLink = Path.Combine(_sandboxDir, "dangling-link.json");
        File.CreateSymbolicLink(danglingLink, Path.Combine(_sandboxDir, "does-not-exist.json"));
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadTextOrNull(danglingLink, CredentialFilePermissionPolicy.RepairUnsafePermissions, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);

        // 3. Parent directory symlink
        string realParent = Path.Combine(_sandboxDir, "real-parent");
        Directory.CreateDirectory(realParent);
        string nestedFile = Path.Combine(realParent, "credentials.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(nestedFile, "nested-secret", cancellationToken: TestContext.Current.CancellationToken);
        string parentLink = Path.Combine(_sandboxDir, "parent-link");
        Directory.CreateSymbolicLink(parentLink, realParent);
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(Path.Combine(parentLink, "credentials.json"), CredentialFilePermissionPolicy.RepairUnsafePermissions, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);

        // 4. Directory target
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(realParent, CredentialFilePermissionPolicy.RepairUnsafePermissions, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.NonRegularFile);

        // 5. FIFO (named pipe) — O_NONBLOCK + S_ISREG must reject promptly without hanging!
        string fifoPath = Path.Combine(_sandboxDir, "named.fifo");
        using Process mkfifo = Process.Start(new ProcessStartInfo("mkfifo", fifoPath) { UseShellExecute = false })!;
        mkfifo.WaitForExit(5000).ShouldBeTrue();
        mkfifo.ExitCode.ShouldBe(0);

        Stopwatch sw = Stopwatch.StartNew();
        UnsafeCredentialFileException fifoEx = Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(
                fifoPath,
                CredentialFilePermissionPolicy.RepairUnsafePermissions,
                timeout: TimeSpan.FromSeconds(2), cancellationToken: TestContext.Current.CancellationToken));
        sw.Stop();

        fifoEx.Reason.ShouldBe(CredentialFileFailureReason.NonRegularFile);
        sw.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void WindowsAclSeamEnforcesProtectedOwnerOnlyAccessOrderAndDaclOnlyRepair()
    {
        const string ownerSid = "S-1-5-21-1000-1000-1000-1001";
        const string otherSid = "S-1-5-21-1000-1000-1000-2002";
        string backingFile = Path.Combine(_sandboxDir, "windows-seam-creds.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(backingFile, "{\"tenants\":{\"default\":{\"token\":\"win-token\"}}}", cancellationToken: TestContext.Current.CancellationToken);

        // 1. Protected owner-only ACL passes (and FailClosed does not request WRITE_DAC).
        FakeWindowsAclStore safeStore = new(
            backingFile,
            CreateSnapshot(ownerSid, ownerSid, protectedDacl: true,
                new WindowsAclRule(ownerSid, IsDeny: false, AllowsRead: true, AllowsWrite: true, DeniesReadOrWrite: false, IsInherited: false)));
        WindowsCredentialFilePlatform safePlatform = new(safeStore);
        OwnerOnlyCredentialFile.ReadText(backingFile, platform: safePlatform, cancellationToken: TestContext.Current.CancellationToken).Contains("win-token", StringComparison.Ordinal).ShouldBeTrue();
        safeStore.LastRequestWriteDac.ShouldBeFalse();

        // 2. Inherited ACL fails closed under FailClosed, repairs under RepairUnsafePermissions (requesting WRITE_DAC, DACL-only, no SetOwner).
        FakeWindowsAclStore inheritedStore = new(
            backingFile,
            CreateSnapshot(ownerSid, ownerSid, protectedDacl: false,
                new WindowsAclRule(ownerSid, IsDeny: false, AllowsRead: true, AllowsWrite: true, DeniesReadOrWrite: false, IsInherited: true),
                new WindowsAclRule(otherSid, IsDeny: false, AllowsRead: true, AllowsWrite: false, DeniesReadOrWrite: false, IsInherited: true)));
        WindowsCredentialFilePlatform inheritedPlatform = new(inheritedStore);

        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(backingFile, CredentialFilePermissionPolicy.FailClosed, platform: inheritedPlatform, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.UnsafeAcl);
        inheritedStore.LastRequestWriteDac.ShouldBeFalse();

        OwnerOnlyCredentialFile.ReadText(backingFile, CredentialFilePermissionPolicy.RepairUnsafePermissions, platform: inheritedPlatform, cancellationToken: TestContext.Current.CancellationToken).Contains("win-token", StringComparison.Ordinal).ShouldBeTrue();
        inheritedStore.LastRequestWriteDac.ShouldBeTrue();
        inheritedStore.DaclRepairCalls.ShouldBe(1);

        // 3. Owner-denied + inherited non-owner ACE MUST fail with OwnerAccessDenied (evaluated BEFORE UnsafeAcl) and NEVER repair!
        FakeWindowsAclStore ownerDeniedInheritedStore = new(
            backingFile,
            CreateSnapshot(ownerSid, ownerSid, protectedDacl: false,
                new WindowsAclRule(ownerSid, IsDeny: true, AllowsRead: false, AllowsWrite: false, DeniesReadOrWrite: true, IsInherited: false),
                new WindowsAclRule(otherSid, IsDeny: false, AllowsRead: true, AllowsWrite: false, DeniesReadOrWrite: false, IsInherited: true)));
        WindowsCredentialFilePlatform ownerDeniedPlatform = new(ownerDeniedInheritedStore);

        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(backingFile, CredentialFilePermissionPolicy.RepairUnsafePermissions, platform: ownerDeniedPlatform, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.OwnerAccessDenied);
        ownerDeniedInheritedStore.DaclRepairCalls.ShouldBe(0);

        FakeWindowsAclStore groupDenied = new(backingFile, CreateSnapshot(ownerSid, ownerSid, protectedDacl: true,
            new WindowsAclRule(otherSid, true, false, false, true, false),
            new WindowsAclRule(ownerSid, false, true, true, false, false)));
        Should.Throw<UnsafeCredentialFileException>(() => OwnerOnlyCredentialFile.ReadTextOrNull(
            backingFile, CredentialFilePermissionPolicy.RepairUnsafePermissions, platform: new WindowsCredentialFilePlatform(groupDenied),
            cancellationToken: TestContext.Current.CancellationToken)).Reason.ShouldBe(CredentialFileFailureReason.OwnerAccessDenied);
        groupDenied.DaclRepairCalls.ShouldBe(0);

        // 4. Wrong owner fails closed even under RepairUnsafePermissions.
        FakeWindowsAclStore wrongOwnerStore = new(
            backingFile,
            CreateSnapshot(otherSid, ownerSid, protectedDacl: true,
                new WindowsAclRule(otherSid, IsDeny: false, AllowsRead: true, AllowsWrite: true, DeniesReadOrWrite: false, IsInherited: false)));
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(backingFile, CredentialFilePermissionPolicy.RepairUnsafePermissions, platform: new WindowsCredentialFilePlatform(wrongOwnerStore), cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.WrongOwner);
        wrongOwnerStore.DaclRepairCalls.ShouldBe(0);

        // 5. Dangling reparse point fails BEFORE opening or calling handle GetSnapshot.
        FakeWindowsAclStore danglingStore = new(
            backingFile,
            new WindowsAclSnapshot(Exists: false, IsRegularFile: false, IsReparsePoint: true, OwnerSid: null, CurrentUserSid: ownerSid, AreAccessRulesProtected: false, Rules: []))
        {
            HasReparsePoint = true,
        };
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadTextOrNull(backingFile, CredentialFilePermissionPolicy.RepairUnsafePermissions, platform: new WindowsCredentialFilePlatform(danglingStore), cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
        danglingStore.OpenCalls.ShouldBe(0);

        // 6. Post-repair verification throwing -> RepairFailed.
        FakeWindowsAclStore failingVerifyStore = new(
            backingFile,
            CreateSnapshot(ownerSid, ownerSid, protectedDacl: false,
                new WindowsAclRule(ownerSid, IsDeny: false, AllowsRead: true, AllowsWrite: true, DeniesReadOrWrite: false, IsInherited: false),
                new WindowsAclRule(otherSid, IsDeny: false, AllowsRead: true, AllowsWrite: false, DeniesReadOrWrite: false, IsInherited: false)))
        {
            ThrowOnPostRepairVerify = true,
        };
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(backingFile, CredentialFilePermissionPolicy.RepairUnsafePermissions, platform: new WindowsCredentialFilePlatform(failingVerifyStore), cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.RepairFailed);

        // 7. Write failure cleans up sibling temp file.
        FakeWindowsAclStore failingWriteStore = new(
            backingFile,
            CreateSnapshot(ownerSid, ownerSid, protectedDacl: true,
                new WindowsAclRule(ownerSid, IsDeny: false, AllowsRead: true, AllowsWrite: true, DeniesReadOrWrite: false, IsInherited: false)))
        {
            ThrowOnReplace = true,
        };
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.WriteTextAtomic(backingFile, "new-secret", platform: new WindowsCredentialFilePlatform(failingWriteStore), cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.IoFailure);
        failingWriteStore.DeletedTempPaths.ShouldNotBeEmpty();
    }

    [Fact]
    public void WriteDeadlineDuringNativeStallPreservesPriorFileAndCleansUp()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string path = Path.Combine(_sandboxDir, "stalled");
        new CredentialStore(path).Restore("prior");
        using ManualResetEventSlim release = new();
        using ManualResetEventSlim entered = new();
        UnixCredentialFilePlatform platform = new(beforeFirstWrite: _ =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5), CancellationToken.None);
        });
        Stopwatch elapsed = Stopwatch.StartNew();
        try
        {
            Should.Throw<UnsafeCredentialFileException>(() => OwnerOnlyCredentialFile.WriteTextAtomic(
                path, "next", timeout: TimeSpan.FromMilliseconds(150), platform: platform,
                cancellationToken: TestContext.Current.CancellationToken)).Reason.ShouldBe(CredentialFileFailureReason.TimedOut);
            entered.IsSet.ShouldBeTrue();
            elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(1));
        }
        finally
        {
            release.Set();
        }

        SpinWait.SpinUntil(() => Directory.GetFiles(_sandboxDir, "*.tmp").Length == 0, TimeSpan.FromSeconds(2)).ShouldBeTrue();
        string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue();
    }

    [Fact]
    public void TimeoutCancellationOversizeAndIoFaultsFailClosedPromptlyWithConstantDiagnostic()
    {
        string path = Path.Combine(_sandboxDir, "oversize.json");
        string oversized = new('a', CredentialFileConstants.DefaultMaxFileSizeBytes + 1);

        // 1. Oversize write & read (> 64 KiB) with owner-only permissions established cross-platform.
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.WriteTextAtomic(path, oversized, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.FileTooLarge);

        OwnerOnlyCredentialFile.WriteTextAtomic(path, oversized, maxBytes: oversized.Length, cancellationToken: TestContext.Current.CancellationToken);

        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadBytes(path, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.FileTooLarge);

        // 2. Canceled token fails closed immediately.
        using CancellationTokenSource canceled = new();
        canceled.Cancel();
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadBytes(path, cancellationToken: canceled.Token))
            .Reason.ShouldBe(CredentialFileFailureReason.Canceled);

        // 3. Timeout fails closed promptly.
        using BlockingCredentialFilePlatform slowPlatform = new();
        Stopwatch sw = Stopwatch.StartNew();
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadBytes(path, timeout: TimeSpan.FromMilliseconds(40), platform: slowPlatform, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.TimedOut);
        sw.Stop();
        slowPlatform.Started.IsSet.ShouldBeTrue();
        slowPlatform.Release.Set();
        SpinWait.SpinUntil(() => slowPlatform.LateBytes[0] == 0, TimeSpan.FromSeconds(2)).ShouldBeTrue();
        sw.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(1));

        // 4. Raw IOException with path/secret details is collapsed to constant UnsafeCredentialFileException.
        FaultingCredentialFilePlatform ioFaultPlatform = new(new IOException($"RAW_SECRET_LEAK at {UniquePathSentinel}"));
        UnsafeCredentialFileException ioEx = Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadBytes(path, platform: ioFaultPlatform, cancellationToken: TestContext.Current.CancellationToken));
        ioEx.Reason.ShouldBe(CredentialFileFailureReason.IoFailure);
        string.Equals(ioEx.Message, CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue();
        ioEx.ToString().Contains("RAW_SECRET_LEAK", StringComparison.Ordinal).ShouldBeFalse();
        ioEx.ToString().Contains(UniquePathSentinel, StringComparison.Ordinal).ShouldBeFalse();
    }

    [Fact]
    public async Task SymlinkSwapRaceAndConcurrentAtomicReplacementNeverFollowLinkOrExposeNon0600OrTornReads()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // 1. Deterministic TOCTOU swap race: swap a valid 0600 regular file to a symlink right before openat(O_NOFOLLOW).
        string decoyTarget = Path.Combine(_sandboxDir, "swap-decoy.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(decoyTarget, "decoy-secret", cancellationToken: TestContext.Current.CancellationToken);
        string swappedPath = Path.Combine(_sandboxDir, "swap-race.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(swappedPath, "legit-secret", cancellationToken: TestContext.Current.CancellationToken);

        UnixCredentialFilePlatform swapHookPlatform = new(beforeOpenTarget: () =>
        {
            File.Delete(swappedPath);
            File.CreateSymbolicLink(swappedPath, decoyTarget);
        });

        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(
                swappedPath,
                CredentialFilePermissionPolicy.RepairUnsafePermissions,
                platform: swapHookPlatform,
                cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);

        // 2. Concurrent atomic-replacement reader/writer race: readers never observe non-0600 mode or torn JSON.
        string racePath = Path.Combine(_sandboxDir, "concurrent-race.json");
        const string payloadA = "{\"tenants\":{\"default\":{\"token\":\"token-alpha-00000000000000000000000000000001\"}}}";
        const string payloadB = "{\"tenants\":{\"default\":{\"token\":\"token-bravo-99999999999999999999999999999999\"}}}";
        OwnerOnlyCredentialFile.WriteTextAtomic(racePath, payloadA, cancellationToken: TestContext.Current.CancellationToken);

        using CancellationTokenSource raceCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        bool writerDone = false;

        Task writerTask = Task.Run(() =>
        {
            for (int i = 0; i < 60 && !raceCts.IsCancellationRequested; i++)
            {
                OwnerOnlyCredentialFile.WriteTextAtomic(
                    racePath,
                    (i & 1) == 0 ? payloadA : payloadB,
                    cancellationToken: raceCts.Token);
            }

            Volatile.Write(ref writerDone, true);
        }, raceCts.Token);

        int observedReads = 0;
        while (!Volatile.Read(ref writerDone) || observedReads < 30)
        {
            string observed = OwnerOnlyCredentialFile.ReadText(racePath, cancellationToken: raceCts.Token);
            (observed == payloadA || observed == payloadB).ShouldBeTrue("Concurrent reader observed a torn or unexpected payload.");
            GetUnixMode(racePath).ShouldBe(CredentialFileConstants.RequiredFileMode);
            observedReads++;
            if (observedReads > 500)
            {
                break;
            }
        }

        await writerTask.ConfigureAwait(true);
        observedReads.ShouldBeGreaterThanOrEqualTo(30);
    }

    [Theory]
    [InlineData("human")]
    [InlineData("json")]
    public async Task UnsafeCredentialFileNeverLeaksAuditLeakageCorpusSentinelsOrPathsInCliOutputs(string outputMode)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string path = Path.Combine(_sandboxDir, "sentinel-creds.json");
        string joinedSentinels = string.Join(" ", AuditLeakageCorpus.Samples.Select(static s => s.Value));
        OwnerOnlyCredentialFile.WriteTextAtomic(
            path,
            "{\"tenants\":{\"default\":{\"token\":\"" + joinedSentinels.Replace("\"", string.Empty, StringComparison.Ordinal) + "\"}}}", cancellationToken: TestContext.Current.CancellationToken);
        SetUnixMode(path, (UnixFileMode)0x01A4u); // 0644

        UnsafeCredentialFileException directEx = Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(path, cancellationToken: TestContext.Current.CancellationToken));
        AssertNoSentinelsOrPath(directEx.ToString());

        CliTestHarness harness = new() { CredentialsFilePath = path };
        int exit = await harness.RunAsync(
            "folder", "create-repo-backed",
            "--base-address", "https://folders.invalid/",
            "--task-id", "task_1",
            "--idempotency-key", "key_1",
            "--request", "{}",
            "--correlation-id", "corr-sentinel-check",
            "--output", outputMode).ConfigureAwait(true);

        exit.ShouldBe(64);
        harness.ClientFactoryInvoked.ShouldBeFalse();
        harness.Console.StdErr.Contains(CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue();
        AssertNoSentinelsOrPath(harness.Console.StdOut);
        AssertNoSentinelsOrPath(harness.Console.StdErr);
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
            // Best-effort temp cleanup.
        }
    }

    private static void AssertNoSentinelsOrPath(string payload)
    {
        payload.Contains(UniquePathSentinel, StringComparison.Ordinal).ShouldBeFalse();
        foreach (AuditLeakageSample sample in AuditLeakageCorpus.Samples)
        {
            AuditLeakageMatcher.Contains(payload, sample.Value).ShouldBeFalse($"Leaked audit corpus sentinel '{sample.Id}'.");
        }
    }

    private static WindowsAclSnapshot CreateSnapshot(
        string ownerSid,
        string currentUserSid,
        bool protectedDacl,
        params WindowsAclRule[] rules)
        => new(
            Exists: true,
            IsRegularFile: true,
            IsReparsePoint: false,
            OwnerSid: ownerSid,
            CurrentUserSid: currentUserSid,
            AreAccessRulesProtected: protectedDacl,
            Rules: rules);

    [UnsupportedOSPlatform("windows")]
    private static void AssertUnixMode(string path, UnixFileMode expected)
        => File.GetUnixFileMode(path).ShouldBe(expected);

    [UnsupportedOSPlatform("windows")]
    private static UnixFileMode GetUnixMode(string path) => File.GetUnixFileMode(path);

    [UnsupportedOSPlatform("windows")]
    private static void SetUnixMode(string path, UnixFileMode mode) => File.SetUnixFileMode(path, mode);
}
