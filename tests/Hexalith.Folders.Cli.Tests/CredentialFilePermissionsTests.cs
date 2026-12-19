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
[Collection<CredentialIoCollection>]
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
            OwnerOnlyCredentialFile.ReadText(standalone, cancellationToken: TestContext.Current.CancellationToken).Contains("standalone-tok", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
            if (!OperatingSystem.IsWindows())
            {
                AssertUnixMode(standalone, CredentialFileConstants.RequiredFileMode);
                AssertUnixMode(Path.GetDirectoryName(standalone)!, CredentialFileConstants.RequiredDirectoryMode);
            }

            return;
        }

        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix permissions.");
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
            Assert.Skip("Requires Unix permissions.");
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

            string output = await stdoutTask.ConfigureAwait(true) + await stderrTask.ConfigureAwait(true);
            AssertNoSentinelsOrPath(output);
            output.Contains("synthetic-umask-token-" + umaskOctal, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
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

        File.Exists(targetPath).ShouldBeTrue("Expected credential invariant was not satisfied.");
        AssertUnixMode(privateParent, CredentialFileConstants.RequiredDirectoryMode);
        AssertUnixMode(targetPath, CredentialFileConstants.RequiredFileMode);
        string.Equals(OwnerOnlyCredentialFile.ReadText(targetPath, cancellationToken: TestContext.Current.CancellationToken), payload, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        Directory.GetFiles(privateParent, "*.tmp").Length.ShouldBe(0);
    }

    [Fact]
    public void WriteReplaceAndRestorePreserve0600AndLeaveNoOrphanTempFiles()
    {
        string path = Path.Combine(_sandboxDir, "private-store", "credentials.json");
        CredentialStore store = new(path);

        store.WriteToken("default", "initial-token");
        string.Equals(store.TryReadToken("default"), "initial-token", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        if (!OperatingSystem.IsWindows())
        {
            AssertUnixMode(Path.GetDirectoryName(path)!, CredentialFileConstants.RequiredDirectoryMode);
            AssertUnixMode(path, CredentialFileConstants.RequiredFileMode);
        }

        string originalSnapshot = OwnerOnlyCredentialFile.ReadText(path, cancellationToken: TestContext.Current.CancellationToken);

        store.WriteToken("acme", "acme-token");
        string.Equals(store.TryReadToken("default"), "initial-token", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        string.Equals(store.TryReadToken("acme"), "acme-token", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");

        store.Restore(originalSnapshot);
        string.Equals(store.TryReadToken("default"), "initial-token", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        (store.TryReadToken("acme") is null).ShouldBeTrue("Expected credential invariant was not satisfied.");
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
    public async Task BomCredentialPreservesFilePrecedence(int codePage)
    {
        string path = Path.Combine(_sandboxDir, "bom.json");
        Encoding encoding = Encoding.GetEncoding(codePage);
        const string json = """{"tenants":{"default":{"token":"file-value"}}}""";
        OwnerOnlyCredentialFile.WriteBytesAtomic(path, [.. encoding.GetPreamble(), .. encoding.GetBytes(json)],
            cancellationToken: TestContext.Current.CancellationToken);
        CredentialResolver resolver = new(_ => null, path);
        string.Equals(resolver.ResolveToken("fallback"), "file-value", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        foreach (byte[] empty in new byte[][] { [], encoding.GetPreamble(), [.. encoding.GetPreamble(), .. encoding.GetBytes("  ")] })
        {
            OwnerOnlyCredentialFile.WriteBytesAtomic(path, empty, cancellationToken: TestContext.Current.CancellationToken);
            string.Equals(resolver.ResolveToken("fallback"), "fallback", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        }

        foreach (byte[] malformed in new byte[][] { [.. encoding.GetPreamble(), 0x80], [0x80] })
        {
            OwnerOnlyCredentialFile.WriteBytesAtomic(path, malformed, cancellationToken: TestContext.Current.CancellationToken);
            Should.Throw<UnsafeCredentialFileException>(() => resolver.ResolveToken("fallback")).Reason.ShouldBe(CredentialFileFailureReason.InvalidFormat);
        }

        string.Equals(new CredentialResolver(_ => "environment", path).ResolveToken("fallback"), "environment", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        CliTestHarness harness = new() { CredentialsFilePath = path };
        int exit = await harness.RunAsync("folder", "create-repo-backed", "--base-address", "https://folders.invalid/",
            "--task-id", "task_1", "--idempotency-key", "key_1", "--request", "{}", "--token", "fallback").ConfigureAwait(true);
        exit.ShouldBe(64);
        harness.ClientFactoryInvoked.ShouldBeFalse("Unexpected credential or diagnostic state.");
        AssertNoSentinelsOrPath(harness.Console.StdErr);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnsafeRestoreNeedsExplicitRepair(bool binary)
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix permissions.");
            return;
        }

        string path = Path.Combine(_sandboxDir, "restore.json");
        CredentialStore store = new(path);
        CredentialStore repair = new(path, CredentialFilePermissionPolicy.RepairUnsafePermissions);
        store.Restore("prior");
        SetUnixMode(path, (UnixFileMode)0x01A4u); // 0644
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
        Should.Throw<UnsafeCredentialFileException>(() => store.WriteToken("default", "replacement")).Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue("Denied writes must preserve prior content.");
        Restore(repair);
        AssertUnixMode(path, CredentialFileConstants.RequiredFileMode);
        string.Equals(File.ReadAllText(path), "next", StringComparison.Ordinal).ShouldBeTrue("Explicit repair must publish the replacement.");

        string link = Path.Combine(_sandboxDir, "restore-link");
        File.CreateSymbolicLink(link, path);
        Should.Throw<UnsafeCredentialFileException>(() => Restore(new CredentialStore(link, CredentialFilePermissionPolicy.RepairUnsafePermissions)))
            .Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
        (new FileInfo(link).LinkTarget is not null).ShouldBeTrue("Restore must not replace a symbolic link.");

        uint foreignUid = UnixCredentialFilePlatform.GetCurrentEffectiveUid() + 1;
        UnixCredentialFilePlatform foreign = new(fstatOverride: handle => new UnixStatInfo(
            UnixStatInfo.RegularFileType | 0x01A4u, foreignUid, RandomAccess.GetLength(handle)));
        Should.Throw<UnsafeCredentialFileException>(() => Restore(new CredentialStore(path, CredentialFilePermissionPolicy.RepairUnsafePermissions, foreign)))
            .Reason.ShouldBe(CredentialFileFailureReason.WrongOwner);

        foreach (UnixFileMode denied in new[] { UnixFileMode.None, UnixFileMode.UserWrite })
        {
            SetUnixMode(path, denied);
            Should.Throw<UnsafeCredentialFileException>(() => Restore(repair)).Reason.ShouldBe(CredentialFileFailureReason.OwnerAccessDenied);
            AssertUnixMode(path, denied);
        }

        SetUnixMode(path, CredentialFileConstants.RequiredFileMode);
        string.Equals(File.ReadAllText(path), "next", StringComparison.Ordinal).ShouldBeTrue("Unsafe restore attempts must preserve prior content.");
    }

    /// <summary>Restores enforce the incoming byte limit before changing the target, independent of its length.</summary>
    [Fact]
    public void RestoreValidatesPayloadBeforeRepairAndCanReplaceOversizedFile()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix permissions.");
            return;
        }

        const int limit = CredentialFileConstants.DefaultMaxFileSizeBytes;
        string path = Path.Combine(_sandboxDir, "oversize.json");
        CredentialStore repair = new(path, CredentialFilePermissionPolicy.RepairUnsafePermissions);
        repair.Restore("prior");
        UnixFileMode unsafeMode = CredentialFileConstants.RequiredFileMode | UnixFileMode.GroupRead;
        SetUnixMode(path, unsafeMode);
        UnsafeCredentialFileException invalid = Should.Throw<UnsafeCredentialFileException>(() => repair.Restore("\uD800"));
        invalid.Reason.ShouldBe(CredentialFileFailureReason.InvalidFormat);
        string.Equals(invalid.Message, CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue("Expected fixed diagnostic.");
        AssertUnixMode(path, unsafeMode);
        string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue("Invalid encoding must preserve prior content.");
        Should.Throw<UnsafeCredentialFileException>(() => repair.Restore(new string('\u00e9', (limit / 2) + 1)))
            .Reason.ShouldBe(CredentialFileFailureReason.FileTooLarge);
        AssertUnixMode(path, unsafeMode);
        Should.Throw<UnsafeCredentialFileException>(() => repair.Restore(new byte[limit + 1]))
            .Reason.ShouldBe(CredentialFileFailureReason.FileTooLarge);
        AssertUnixMode(path, unsafeMode);
        string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue("Oversized input must preserve prior content.");

        SetUnixMode(path, CredentialFileConstants.RequiredFileMode);
        OwnerOnlyCredentialFile.WriteBytesAtomic(path, new byte[limit + 1], maxBytes: limit + 1, cancellationToken: TestContext.Current.CancellationToken);
        SetUnixMode(path, unsafeMode);
        Should.Throw<UnsafeCredentialFileException>(() => repair.ValidateExisting()).Reason.ShouldBe(CredentialFileFailureReason.FileTooLarge);
        AssertUnixMode(path, unsafeMode);
        SetUnixMode(path, CredentialFileConstants.RequiredFileMode);
        new CredentialStore(path).Restore("replacement"u8);
        AssertUnixMode(path, CredentialFileConstants.RequiredFileMode);
        string.Equals(File.ReadAllText(path), "replacement", StringComparison.Ordinal).ShouldBeTrue("A safe oversized target must be replaceable.");
    }

    /// <summary>The second target check must never repair a concurrent permission change.</summary>
    [Fact]
    public void RestoreRejectsConcurrentWideningAfterInitialRepair()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix permissions.");
            return;
        }

        string path = Path.Combine(_sandboxDir, "changed");
        new CredentialStore(path).Restore("prior");
        UnixFileMode wide = CredentialFileConstants.RequiredFileMode | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        SetUnixMode(path, wide);
        UnixCredentialFilePlatform platform = new(beforeFirstWrite: _ =>
        {
            if (!OperatingSystem.IsWindows())
            {
                AssertUnixMode(path, CredentialFileConstants.RequiredFileMode);
                SetUnixMode(path, wide);
            }
        });
        CredentialStore repair = new(path, CredentialFilePermissionPolicy.RepairUnsafePermissions, platform);
        Should.Throw<UnsafeCredentialFileException>(() => repair.Restore("next")).Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        AssertUnixMode(path, wide);
        string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue("Concurrent changes must abort replacement.");
        Directory.GetFiles(_sandboxDir, "*.tmp").Length.ShouldBe(0);
    }

    /// <summary>Direct write APIs reject an existing group/world-readable destination.</summary>
    [Fact]
    public void DirectWritesRejectExisting0644Target()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix permissions.");
            return;
        }

        string path = Path.Combine(_sandboxDir, "direct");
        CancellationToken token = TestContext.Current.CancellationToken;
        OwnerOnlyCredentialFile.WriteTextAtomic(path, "prior", cancellationToken: token);
        SetUnixMode(path, (UnixFileMode)0x01A4u);
        Should.Throw<UnsafeCredentialFileException>(() => OwnerOnlyCredentialFile.WriteTextAtomic(path, "text", cancellationToken: token))
            .Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        Should.Throw<UnsafeCredentialFileException>(() => OwnerOnlyCredentialFile.WriteBytesAtomic(path, "bytes"u8, cancellationToken: token))
            .Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        AssertUnixMode(path, (UnixFileMode)0x01A4u);
        string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue("Direct writes must preserve an unsafe target.");
    }

    [Fact]
    public void UntrustedDirectoryAndSwappedStagingEntryCannotPublish()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix permissions.");
            return;
        }

        string directory = Path.Combine(_sandboxDir, "publish");
        string path = Path.Combine(directory, "target");
        CredentialStore store = new(path);
        store.Restore("prior");
        foreach (UnixFileMode otherWriter in new[] { UnixFileMode.GroupWrite, UnixFileMode.OtherWrite })
        {
            SetUnixMode(directory, CredentialFileConstants.RequiredDirectoryMode | otherWriter);
            Should.Throw<UnsafeCredentialFileException>(() => store.Restore("next")).Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        }

        SetUnixMode(directory, CredentialFileConstants.RequiredDirectoryMode);
        UnixCredentialFilePlatform foreign = new(getEffectiveUid: () => UnixCredentialFilePlatform.GetCurrentEffectiveUid() + 1);
        Should.Throw<UnsafeCredentialFileException>(() => new CredentialStore(path, platform: foreign).Restore("next"))
            .Reason.ShouldBe(CredentialFileFailureReason.WrongOwner);

        UnixCredentialFilePlatform widened = new(beforeFirstWrite: _ =>
        {
            if (!OperatingSystem.IsWindows())
            {
                SetUnixMode(directory, CredentialFileConstants.RequiredDirectoryMode | UnixFileMode.OtherWrite);
            }
        });
        Should.Throw<UnsafeCredentialFileException>(() => new CredentialStore(path, platform: widened).Restore("next"))
            .Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        Directory.GetFiles(directory, "*.tmp").Length.ShouldBe(0);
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
        swapped.ShouldBeTrue("The staged entry was not swapped.");
        string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue("Staging failures must preserve prior content.");
    }

    [Fact]
    public async Task NativeMacExtendedAccessIsRejectedEvenWithRepair()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Assert.Skip("Requires macOS extended ACLs.");
        }

        string path = Path.Combine(_sandboxDir, "acl");
        CredentialStore store = new(path, CredentialFilePermissionPolicy.RepairUnsafePermissions);
        store.Restore("prior");
        await AddAclAsync(path, "everyone allow read").ConfigureAwait(true);
        Should.Throw<UnsafeCredentialFileException>(() => store.TryReadToken("default")).Reason.ShouldBe(CredentialFileFailureReason.UnsafeAcl);
        Should.Throw<UnsafeCredentialFileException>(() => store.Restore("next")).Reason.ShouldBe(CredentialFileFailureReason.UnsafeAcl);

        await AddAclAsync(_sandboxDir, "everyone allow list").ConfigureAwait(true);
        string sibling = Path.Combine(_sandboxDir, "sibling");
        Should.Throw<UnsafeCredentialFileException>(() => new CredentialStore(sibling).Restore("next"))
            .Reason.ShouldBe(CredentialFileFailureReason.UnsafeAcl);
        File.Exists(sibling).ShouldBeFalse("A directory with an extended ACL must reject staging.");

        static async Task AddAclAsync(string target, string rule)
        {
            using Process chmod = Process.Start(new ProcessStartInfo("/bin/chmod")
            {
                ArgumentList = { "+a", rule, target },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            })!;
            Task stdout = chmod.StandardOutput.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None);
            Task stderr = chmod.StandardError.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None);
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                await chmod.WaitForExitAsync(timeout.Token).ConfigureAwait(true);
            }
            finally
            {
                if (!chmod.HasExited)
                {
                    chmod.Kill(entireProcessTree: true);
                    await chmod.WaitForExitAsync(CancellationToken.None).ConfigureAwait(true);
                }

                await Task.WhenAll(stdout, stderr).ConfigureAwait(true);
            }

            chmod.ExitCode.ShouldBe(0, "Applying the synthetic extended ACL failed.");
        }
    }

    /// <summary>Only an absent extended ACL permits access. Every returned ACL is released.</summary>
    [Fact]
    public void DarwinAclProbeRequiresNoEntryAndReleasesAclOnRejection()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix descriptors.");
        }

        string path = Path.Combine(_sandboxDir, "acl-probe");
        new CredentialStore(path).Restore("prior");
        int probes = 0;
        int frees = 0;
        IntPtr acl = IntPtr.Zero;
        int error = PosixConstants.ErrnoNoEntry;
        UnixCredentialFilePlatform platform = new(aclProbe: _ =>
        {
            probes++;
            return (acl, error, handle =>
            {
                if (handle == (IntPtr)1)
                {
                    frees++;
                }
            }
            );
        });
        CredentialStore store = new(path, CredentialFilePermissionPolicy.RepairUnsafePermissions, platform);
        store.ValidateExisting(allowMissing: false);
        probes.ShouldBe(1);
        error = PosixConstants.ErrnoAccess;
        Should.Throw<UnsafeCredentialFileException>(() => store.ValidateExisting()).Reason.ShouldBe(CredentialFileFailureReason.IoFailure);
        frees.ShouldBe(0);
        acl = (IntPtr)1;
        error = 0;
        Should.Throw<UnsafeCredentialFileException>(() => store.TryReadToken("default")).Reason.ShouldBe(CredentialFileFailureReason.UnsafeAcl);
        frees.ShouldBe(1);
        Should.Throw<UnsafeCredentialFileException>(() => store.Restore("next")).Reason.ShouldBe(CredentialFileFailureReason.UnsafeAcl);
        frees.ShouldBe(2);
        probes.ShouldBe(4);
        string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue("ACL failures must preserve prior content.");
    }

    [Fact]
    public async Task NativeWindowsRejectsJunctionAncestorsAndDanglingLinks()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Windows NTFS.");
            return;
        }

        string directory = Path.Combine(_sandboxDir, "directory");
        string link = Path.Combine(_sandboxDir, "junction");
        new CredentialStore(Path.Combine(directory, "credential")).Restore("initial");
        try
        {
            (await CreateWindowsLinkAsync("/J", "junction").ConfigureAwait(true)).ShouldBe(0);
            CredentialStore linked = new(Path.Combine(link, "credential"));
            Should.Throw<UnsafeCredentialFileException>(() => linked.ValidateExisting()).Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
            Should.Throw<UnsafeCredentialFileException>(() => linked.Restore("next")).Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
            Should.Throw<UnsafeCredentialFileException>(() => new CredentialStore(link).ValidateExisting())
                .Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
            Directory.Move(directory, Path.Combine(_sandboxDir, "moved"));
            Should.Throw<UnsafeCredentialFileException>(() => linked.ValidateExisting()).Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
        }
        finally
        {
            if (Directory.Exists(link))
            {
                Directory.Delete(link);
            }
        }
    }

    /// <summary>Exercises leaf reparse points independently of the unprivileged junction check.</summary>
    [Fact]
    public async Task NativeWindowsRejectsFileAndDirectorySymlinksEvenWhenDangling()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Windows NTFS.");
            return;
        }

        string directory = Path.Combine(_sandboxDir, "directory");
        string file = Path.Combine(directory, "credential");
        new CredentialStore(file).Restore("prior");
        string leaf = Path.Combine(_sandboxDir, "leaf");
        string folder = Path.Combine(_sandboxDir, "folder");
        try
        {
            try
            {
                File.CreateSymbolicLink(leaf, file);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || (ex.HResult & 0xFFFF) == 1314)
            {
                Assert.Skip("Requires symbolic link privileges.");
                return;
            }

            (await CreateWindowsLinkAsync("/D", "folder").ConfigureAwait(true)).ShouldBe(0);
            CredentialStore linkedFile = new(leaf);
            CredentialStore linkedDirectory = new(folder);
            Should.Throw<UnsafeCredentialFileException>(() => linkedFile.ValidateExisting()).Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
            Should.Throw<UnsafeCredentialFileException>(() => linkedDirectory.ValidateExisting()).Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
            Should.Throw<UnsafeCredentialFileException>(() => new CredentialStore(Path.Combine(leaf, "child")).Restore("next"))
                .Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
            Directory.Move(directory, Path.Combine(_sandboxDir, "moved"));
            Should.Throw<UnsafeCredentialFileException>(() => linkedFile.ValidateExisting()).Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
            Should.Throw<UnsafeCredentialFileException>(() => linkedDirectory.ValidateExisting()).Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);
        }
        finally
        {
            File.Delete(leaf);
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder);
            }
        }
    }

    private async Task<int> CreateWindowsLinkAsync(string kind, string link)
    {
        return await RunWindowsCommandAsync("cmd.exe", "/d", "/c", "mklink", kind, link, "directory").ConfigureAwait(true);
    }

    private async Task<int> RunWindowsCommandAsync(string executable, params string[] arguments)
    {
        ProcessStartInfo start = new(Path.Combine(Environment.SystemDirectory, executable))
        {
            WorkingDirectory = _sandboxDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process child = Process.Start(start)!;
        Task stdout = child.StandardOutput.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None);
        Task stderr = child.StandardError.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None);
        bool finished = child.WaitForExit(5000);
        if (!finished)
        {
            child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync(CancellationToken.None).ConfigureAwait(true);
        }

        await Task.WhenAll(stdout, stderr).ConfigureAwait(true);
        finished.ShouldBeTrue("Windows filesystem operation timed out.");
        return child.ExitCode;
    }

    /// <summary>Distinguishes an absent drive from the same drive mapped by subst.</summary>
    [Fact]
    public async Task NativeWindowsRejectsSubstitutedDrive()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Windows drive mappings.");
            return;
        }

        string[] drives = Environment.GetLogicalDrives();
        string? drive = "ZYXWVUTSRQPONMLKJIHGFED".Select(letter => $"{letter}:")
            .FirstOrDefault(candidate => !drives.Contains(candidate + "\\", StringComparer.OrdinalIgnoreCase));
        if (drive is null)
        {
            Assert.Skip("No unused drive letter.");
            return;
        }

        CredentialStore store = new(drive + @"\absent.json");
        store.ValidateExisting(allowMissing: true);
        Should.Throw<UnsafeCredentialFileException>(() => store.ValidateExisting(allowMissing: false))
            .Reason.ShouldBe(CredentialFileFailureReason.NotFound);
        (await RunWindowsCommandAsync("subst.exe", drive, _sandboxDir).ConfigureAwait(true)).ShouldBe(0);
        try
        {
            Should.Throw<UnsafeCredentialFileException>(() => store.ValidateExisting())
                .Reason.ShouldBe(CredentialFileFailureReason.InvalidPath);
        }
        finally
        {
            (await RunWindowsCommandAsync("subst.exe", drive, "/D").ConfigureAwait(true)).ShouldBe(0);
        }
    }

    /// <summary>Generic grants must provide the same data rights as their mapped Windows access masks.</summary>
    [Theory]
    [InlineData(0x10000000, true, true)]
    [InlineData(unchecked((int)0x80000000), true, false)]
    [InlineData(0x40000000, false, true)]
    [InlineData(0x20000000, false, false)]
    [InlineData(3, true, true)]
    public void WindowsGenericGrantsMapToOwnerDataRights(int mask, bool read, bool write)
    {
        WindowsAclRule rule = WindowsCredentialFilePlatform.NormalizeRule("owner", false, mask, false);
        rule.AllowsRead.ShouldBe(read);
        rule.AllowsWrite.ShouldBe(write);
        rule.DeniesReadOrWrite.ShouldBeFalse("Allow entries cannot deny access.");
    }

    /// <summary>Exercises the actual creation descriptors and raw ACE checks on Windows.</summary>
    [Fact]
    public void NativeWindowsVerifiesOwnerBeforeRawDescriptorRules()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Windows security descriptors.");
            return;
        }

        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier owner = identity.User!;
        SecurityIdentifier other = new(WellKnownSidType.WorldSid, null);
        const ControlFlags flags = ControlFlags.DiscretionaryAclPresent | ControlFlags.DiscretionaryAclProtected;
        foreach (bool directory in new[] { false, true })
        {
            RawSecurityDescriptor created = new(NativeWindowsAclStore.OwnerOnlySecurity(directory), 0);
            (created.Owner is not null && owner.Equals(created.Owner)).ShouldBeTrue("Creation must set the effective user as owner.");
            (created.ControlFlags & flags).ShouldBe(flags);
            created.DiscretionaryAcl!.Count.ShouldBe(1);
            NativeWindowsAclStore.VerifyStagingSecurity(created, owner.Value);
            WindowsCredentialFilePlatform.EvaluateSnapshot(NativeWindowsAclStore.BuildSnapshotFromSecurity(created, owner.Value))
                .ShouldBeNull();
        }

        AssertDescriptorRejected(owner, new(flags, other, null, null, null), CredentialFileFailureReason.WrongOwner);
        AssertDescriptorRejected(owner, new(flags, owner, null, null, null), CredentialFileFailureReason.UnsafeAcl);
        RawAcl acl = new(GenericAcl.AclRevision, 4);
        RawSecurityDescriptor security = new(flags, owner, null, null, acl);
        acl.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, unchecked((int)0x80000000), owner, false, null));
        acl.InsertAce(1, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, 0x40000000, owner, false, null));
        acl.InsertAce(2, new CommonAce(AceFlags.InheritOnly, AceQualifier.AccessDenied, 0x10000000, other, false, null));
        acl.InsertAce(3, new CommonAce(AceFlags.InheritOnly, AceQualifier.AccessAllowed, 0x10000000, other, false, null));
        WindowsAclSnapshot snapshot = NativeWindowsAclStore.BuildSnapshotFromSecurity(security, owner.Value);
        snapshot.Rules.Count.ShouldBe(2);
        WindowsCredentialFilePlatform.EvaluateSnapshot(snapshot).ShouldBeNull();
        NativeWindowsAclStore.VerifyStagingSecurity(security, owner.Value);
        foreach (GenericAce unsupported in new GenericAce[]
        {
            new CommonAce(AceFlags.None, AceQualifier.SystemAudit, 3, owner, false, null),
            new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, 3, owner, true, null),
            new CustomAce((AceType)0x40, AceFlags.None, null),
        })
        {
            acl.InsertAce(0, unsupported);
            AssertDescriptorRejected(owner, security, CredentialFileFailureReason.UnsafeAcl);
            AssertDescriptorRejected(owner, new(flags, other, null, null, acl), CredentialFileFailureReason.WrongOwner);
            acl.RemoveAce(0);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void AssertDescriptorRejected(SecurityIdentifier owner, RawSecurityDescriptor descriptor, CredentialFileFailureReason reason)
    {
        Should.Throw<UnsafeCredentialFileException>(() => NativeWindowsAclStore.BuildSnapshotFromSecurity(descriptor, owner.Value))
            .Reason.ShouldBe(reason);
        Should.Throw<UnsafeCredentialFileException>(() => NativeWindowsAclStore.VerifyStagingSecurity(descriptor, owner.Value))
            .Reason.ShouldBe(reason);
    }

    /// <summary>Verifies native drive restrictions, staging permissions, sharing and failed publication cleanup.</summary>
    [Fact]
    public void NativeWindowsRequiresLocalPathsAndTrustedStagingAndCleansUpFailedRename()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Windows NTFS.");
            return;
        }

        foreach (string invalid in new[] { @"\\server\share\credential", @"\\?\C:\credential", "C:credential" })
        {
            Should.Throw<UnsafeCredentialFileException>(() => new CredentialStore(invalid).ValidateExisting())
                .Reason.ShouldBe(CredentialFileFailureReason.InvalidPath);
        }

        string directory = Path.Combine(_sandboxDir, "private");
        string path = Path.Combine(directory, "x");
        CredentialStore store = new(path);
        store.ValidateExisting();
        Should.Throw<UnsafeCredentialFileException>(() => store.ValidateExisting(allowMissing: false))
            .Reason.ShouldBe(CredentialFileFailureReason.NotFound);
        store.Restore("prior");
        DirectoryInfo parent = new(directory);
        DirectorySecurity unsafeSecurity = parent.GetAccessControl();
        SecurityIdentifier everyone = new(WellKnownSidType.WorldSid, null);
        FileSystemAccessRule grant = new(everyone, FileSystemRights.DeleteSubdirectoriesAndFiles, AccessControlType.Allow);
        unsafeSecurity.AddAccessRule(grant);
        parent.SetAccessControl(unsafeSecurity);
        try
        {
            Should.Throw<UnsafeCredentialFileException>(() => store.Restore("next")).Reason.ShouldBe(CredentialFileFailureReason.UnsafeAcl);
        }
        finally
        {
            unsafeSecurity.RemoveAccessRuleSpecific(grant);
            parent.SetAccessControl(unsafeSecurity);
        }

        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            CredentialStore repair = new(path, CredentialFilePermissionPolicy.RepairUnsafePermissions);
            using (FileStream held = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                repair.ValidateExisting();
            }

            Should.Throw<UnsafeCredentialFileException>(() => store.Restore("next")).Reason.ShouldBe(CredentialFileFailureReason.IoFailure);
            Directory.EnumerateFiles(directory, "*.tmp").Any().ShouldBeFalse("Failed publication left a staging file.");
            string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue("Failed rename must preserve prior content.");
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    /// <summary>Checks persisted DACL repair and that a group denial survives text and binary restore.</summary>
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
        string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue("Unsafe ACL must prevent replacement.");
        CredentialStore repair = new(path, CredentialFilePermissionPolicy.RepairUnsafePermissions);
        repair.ValidateExisting();
        file.GetAccessControl().AreAccessRulesProtected.ShouldBeTrue("Repair must protect the file DACL.");
        store.ValidateExisting();
        store.Restore("next"u8);
        store.ValidateExisting();
        string.Equals(File.ReadAllText(path), "next", StringComparison.Ordinal).ShouldBeTrue("Binary restore must publish the supplied content.");
        using (FileStream held = new(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Should.Throw<UnsafeCredentialFileException>(() => store.TryReadToken("default")).Reason.ShouldBe(CredentialFileFailureReason.IoFailure);
        }

        foreach (FileSystemRights denied in new[] { FileSystemRights.WriteData, FileSystemRights.ReadData })
        {
            security = file.GetAccessControl();
            FileSystemAccessRule deny = new(everyone, denied, AccessControlType.Deny);
            security.AddAccessRule(deny);
            file.SetAccessControl(security);
            try
            {
                AssertDenial(repair);
                file.GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier))
                    .Cast<FileSystemAccessRule>().Any(rule => OperatingSystem.IsWindows() && rule.AccessControlType == AccessControlType.Deny)
                    .ShouldBeTrue("Repair must retain denial entries.");
            }
            finally
            {
                security.RemoveAccessRuleSpecific(deny);
                file.SetAccessControl(security);
            }

            string.Equals(File.ReadAllText(path), "next", StringComparison.Ordinal).ShouldBeTrue("Denied restores must preserve prior content.");
        }

        DirectoryInfo parent = file.Directory!;
        DirectorySecurity directorySecurity = parent.GetAccessControl();
        directorySecurity.AddAccessRule(new FileSystemAccessRule(everyone, FileSystemRights.WriteData,
            InheritanceFlags.ObjectInherit, PropagationFlags.InheritOnly, AccessControlType.Deny));
        parent.SetAccessControl(directorySecurity);
        security = file.GetAccessControl();
        security.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
        file.SetAccessControl(security);
        file.GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Any(rule => OperatingSystem.IsWindows() && rule.IsInherited && rule.AccessControlType == AccessControlType.Deny)
            .ShouldBeTrue("The fixture must exercise an inherited denial.");
        AssertDenial(repair);
        string.Equals(File.ReadAllText(path), "next", StringComparison.Ordinal).ShouldBeTrue("Inherited denial must prevent replacement.");

        static void AssertDenial(CredentialStore deniedStore)
        {
            Should.Throw<UnsafeCredentialFileException>(() => deniedStore.TryReadToken("default")).Reason.ShouldBe(CredentialFileFailureReason.OwnerAccessDenied);
            Should.Throw<UnsafeCredentialFileException>(() => deniedStore.ValidateExisting()).Reason.ShouldBe(CredentialFileFailureReason.OwnerAccessDenied);
            Should.Throw<UnsafeCredentialFileException>(() => deniedStore.Restore("denied")).Reason.ShouldBe(CredentialFileFailureReason.OwnerAccessDenied);
            Should.Throw<UnsafeCredentialFileException>(() => deniedStore.Restore("denied"u8)).Reason.ShouldBe(CredentialFileFailureReason.OwnerAccessDenied);
        }
    }

    [Fact]
    public void PreWriteModeFailureAbortsAndUnlinksTempWithoutModifyingExistingTarget()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix descriptors.");
            return;
        }

        string path = Path.Combine(_sandboxDir, "prewrite-check.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(path, "original-safe-bytes", cancellationToken: TestContext.Current.CancellationToken);

        uint realUid = UnixCredentialFilePlatform.GetCurrentEffectiveUid();
        int calls = 0;
        bool observedTarget = false;
        bool observedEmptyTemp = false;
        bool writeStarted = false;
        UnixCredentialFilePlatform faultyPlatform = new(
            fstatOverride: handle =>
            {
                long length = RandomAccess.GetLength(handle);
                if (++calls == 1)
                {
                    observedTarget = length > 0;
                    return new UnixStatInfo(UnixStatInfo.RegularFileType | CredentialFileConstants.RequiredFileModeBits, realUid, length);
                }

                observedEmptyTemp = length == 0 && Directory.GetFiles(_sandboxDir, "*.tmp").Length == 1;
                return new UnixStatInfo(UnixStatInfo.RegularFileType | 0x01A4u, realUid, length);
            },
            beforeFirstWrite: _ => writeStarted = true);

        UnsafeCredentialFileException ex = Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.WriteTextAtomic(path, "replacement-secret", platform: faultyPlatform, cancellationToken: TestContext.Current.CancellationToken));

        ex.Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        calls.ShouldBe(2);
        observedTarget.ShouldBeTrue("Expected an existing target before staging.");
        observedEmptyTemp.ShouldBeTrue("Expected one empty temporary file during verification.");
        writeStarted.ShouldBeFalse("Staging mode rejection must precede the first write.");
        string.Equals(ex.Message, CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue("Expected the fixed rejection message.");
        string.Equals(OwnerOnlyCredentialFile.ReadText(path, cancellationToken: TestContext.Current.CancellationToken), "original-safe-bytes", StringComparison.Ordinal)
            .ShouldBeTrue("Staging rejection must preserve prior content.");
        Directory.GetFiles(_sandboxDir, "*.tmp").Length.ShouldBe(0);
    }

    /// <summary>Exercises the native drive decision without requiring real network or substituted drives.</summary>
    [Theory]
    [InlineData(0u, false)]
    [InlineData(1u, false)]
    [InlineData(2u, true)]
    [InlineData(3u, true)]
    [InlineData(4u, false)]
    [InlineData(5u, false)]
    [InlineData(6u, true)]
    public void WindowsDrivePolicyRejectsMappedAndSubstitutedDrives(uint type, bool supported)
    {
        WindowsCredentialFilePlatform.IsLocalDrive(type, @"\Device\Physical").ShouldBe(supported);
        WindowsCredentialFilePlatform.IsLocalDrive(type, @"\??\Substituted").ShouldBeFalse("Substituted drives must be rejected.");
    }

    /// <summary>Exercises DOS aliases, staging grants and generic deny masks independently of NTFS.</summary>
    [Fact]
    public void WindowsPathAndAccessMasksFailClosed()
    {
        foreach (string alias in new[] { "", "\0device", @"\gLoBal??\X:", @"\dOsDevices\X:", @"\??\X:" })
        {
            WindowsCredentialFilePlatform.IsLocalDrive(3, alias).ShouldBeFalse("Untrusted device alias was accepted.");
        }

        foreach (string path in new[] { "C:", "C:keys.json", @"\keys.json", "/keys.json" })
        {
            WindowsCredentialFilePlatform.IsRootedRelative(path).ShouldBeTrue("Ambiguous drive root was accepted.");
        }

        foreach (string path in new[] { "keys.json", @"C:\keys.json", @"\\host\share" })
        {
            WindowsCredentialFilePlatform.IsRootedRelative(path).ShouldBeFalse("Unexpected rooted-relative classification.");
        }

        foreach (int right in new[] { 2, 4, 16, 64, 256, 0x10000, 0x40000, 0x80000, 0x10000000, 0x40000000 })
        {
            WindowsCredentialFilePlatform.IsSafeStagingRule("owner", "other", true, right).ShouldBeFalse("Unsafe directory grant.");
            WindowsCredentialFilePlatform.IsSafeStagingRule("owner", "other", false, right).ShouldBeTrue("Denial is not a grant.");
            foreach (string trusted in new[] { "owner", "S-1-5-18", "S-1-5-32-544" })
            {
                WindowsCredentialFilePlatform.IsSafeStagingRule("owner", trusted, true, right).ShouldBeTrue("Trusted grant rejected.");
            }
        }

        WindowsCredentialFilePlatform.IsSafeStagingRule("owner", "other", true, 1).ShouldBeTrue("Read-only grant rejected.");
        foreach (int mask in new[] { 1, 2, int.MinValue, 0x40000000, 0x10000000 })
        {
            WindowsCredentialFilePlatform.DeniesFileAccess(mask).ShouldBeTrue("Denied access was overlooked.");
        }
    }

    /// <summary>Validates both native rename layouts and the exact boundary for releasing the destination.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    public void WindowsRenamePinsUntilLegacyFallback(int width)
    {
        long handle = width == 4 ? 0x11223344 : 0x1122334455667788;
        foreach (uint status in new[] { 0u, 0xC0000003u, 0xC000000Du, 0xC00000BBu, 0xC0000022u })
        {
            using MemoryStream target = new();
            int calls = 0;
            int Rename(byte[] buffer, int kind)
            {
                calls++;
                kind.ShouldBe(calls == 1 ? 65 : 10);
                target.CanRead.ShouldBe(calls == 1);
                buffer[0].ShouldBe((byte)(calls == 1 ? 3 : 1));
                buffer.Length.ShouldBe(width == 8 ? 24 : 16);
                (width == 8 ? BitConverter.ToInt64(buffer, width) : BitConverter.ToInt32(buffer, width)).ShouldBe(handle);
                BitConverter.ToInt32(buffer, 2 * width).ShouldBe(2);
                BitConverter.ToUInt16(buffer, (2 * width) + 4).ShouldBe((ushort)'x');
                return calls == 1 ? unchecked((int)status) : 0;
            }

            void Publish() => WindowsCredentialFilePlatform.RenameRelative("x", handle, width, target, Rename, TestContext.Current.CancellationToken);
            if (status == 0xC0000022)
            {
                Should.Throw<UnsafeCredentialFileException>(Publish).Reason.ShouldBe(CredentialFileFailureReason.IoFailure);
            }
            else
            {
                Publish();
            }

            calls.ShouldBe(status is 0 or 0xC0000022 ? 1 : 2);
            target.CanRead.ShouldBe(calls == 1);
        }
    }

    /// <summary>Cancellation before either native rename must prevent that publication attempt.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WindowsRenameChecksCancellationAfterDestinationDisposal(bool cancelBeforeFirst)
    {
        using CancellationTokenSource cancellation = new();
        IDisposable destination = NSubstitute.Substitute.For<IDisposable>();
        NSubstitute.SubstituteExtensions.When(destination, item => item.Dispose()).Do(_ => cancellation.Cancel());
        if (cancelBeforeFirst)
        {
            cancellation.Cancel();
        }

        int calls = 0;
        int Rename(byte[] buffer, int kind)
        {
            calls++;
            return unchecked((int)0xC00000BB);
        }

        Should.Throw<UnsafeCredentialFileException>(() =>
            WindowsCredentialFilePlatform.RenameRelative("x", 1, IntPtr.Size, destination, Rename, cancellation.Token))
            .Reason.ShouldBe(CredentialFileFailureReason.Canceled);
        calls.ShouldBe(cancelBeforeFirst ? 0 : 1);
    }

    /// <summary>Cancellation cannot abandon an interrupted temporary-file unlink.</summary>
    [Fact]
    public void CanceledWriteRetriesInterruptedCleanup()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix descriptors.");
        }

        string path = Path.Combine(_sandboxDir, "canceled");
        using CancellationTokenSource cancellation = new();
        int attempts = 0;
        UnixCredentialFilePlatform platform = new(
            beforeFirstWrite: _ => cancellation.Cancel(),
            unlinkAtOverride: (parent, name) => ++attempts == 1
                ? PosixConstants.ErrnoIntr : UnixCredentialNativeMethods.UnlinkAt(parent, name));
        Should.Throw<UnsafeCredentialFileException>(() => platform.WriteAllBytesAtomic(path, "next"u8, 64, cancellation.Token))
            .Reason.ShouldBe(CredentialFileFailureReason.Canceled);
        attempts.ShouldBe(2);
        Directory.GetFiles(_sandboxDir).Length.ShouldBe(0);

        attempts = 0;
        UnixCredentialFilePlatform interrupted = new(
            beforeFirstWrite: _ => throw new UnsafeCredentialFileException(CredentialFileFailureReason.UnsafePermissions),
            unlinkAtOverride: (_, _) => ++attempts > 64 ? PosixConstants.ErrnoAccess : PosixConstants.ErrnoIntr);
        Should.Throw<UnsafeCredentialFileException>(() => new CredentialStore(path, platform: interrupted).Restore("next"))
            .Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        attempts.ShouldBe(64);
        File.Delete(Directory.GetFiles(_sandboxDir, "*.tmp").Single());
    }

    /// <summary>A missing staging entry and subsequent cleanup failures preserve the publication error.</summary>
    [Fact]
    public void MissingTemporaryEntryAndInterruptedCleanupPreserveRejection()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix descriptors.");
        }

        string path = Path.Combine(_sandboxDir, "cleanup");
        new CredentialStore(path).Restore("prior");
        UnixCredentialFilePlatform removed = new(beforeFirstWrite: _ => File.Delete(Directory.GetFiles(_sandboxDir, "*.tmp").Single()));
        Should.Throw<UnsafeCredentialFileException>(() => new CredentialStore(path, platform: removed).Restore("next"))
            .Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        Directory.GetFiles(_sandboxDir, "*.tmp").Length.ShouldBe(0);

        int attempts = 0;
        UnixCredentialFilePlatform interrupted = new(
            beforeFirstWrite: _ => throw new UnsafeCredentialFileException(CredentialFileFailureReason.UnsafePermissions),
            unlinkAtOverride: (_, _) => ++attempts == 1 ? PosixConstants.ErrnoIntr : PosixConstants.ErrnoAccess);
        Should.Throw<UnsafeCredentialFileException>(() => new CredentialStore(path, platform: interrupted).Restore("next"))
            .Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        attempts.ShouldBe(2);
        string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue("Failed publication must preserve prior content.");
        File.Delete(Directory.GetFiles(_sandboxDir, "*.tmp").Single());
    }

    /// <summary>Directory sync retries interruptions and reports real durability failures after rename.</summary>
    [Fact]
    public void DirectorySyncRetriesInterruptionsAndDistinguishesUnsupportedOperationsFromIoErrors()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix descriptors.");
        }

        string path = Path.Combine(_sandboxDir, "sync");
        uint uid = UnixCredentialFilePlatform.GetCurrentEffectiveUid();
        int attempts = 0;
        int error = 0;
        UnixCredentialFilePlatform platform = new(
            fstatOverride: handle => new UnixStatInfo(
                UnixStatInfo.RegularFileType | CredentialFileConstants.RequiredFileModeBits, uid, RandomAccess.GetLength(handle)),
            fsyncOverride: _ => ++attempts == 1 ? PosixConstants.ErrnoIntr : error);
        CredentialStore store = new(path, platform: platform);
        store.Restore("prior");
        attempts.ShouldBe(2);
        foreach (int unsupported in new[] { PosixConstants.ErrnoInvalid, PosixConstants.ErrnoReadOnly, PosixConstants.ErrnoOperationNotSupported, PosixConstants.ErrnoNotSupported })
        {
            error = unsupported;
            store.Restore("prior");
        }

        foreach (int failure in new[] { 5, 28 }) // EIO, ENOSPC
        {
            error = failure;
            Should.Throw<UnsafeCredentialFileException>(() => store.Restore("next")).Reason.ShouldBe(CredentialFileFailureReason.IoFailure);
        }

        attempts.ShouldBe(8);
        attempts = 0;
        error = PosixConstants.ErrnoIntr;
        Should.Throw<UnsafeCredentialFileException>(() => store.Restore("next")).Reason.ShouldBe(CredentialFileFailureReason.IoFailure);
        attempts.ShouldBe(64);
        using CancellationTokenSource canceled = new();
        UnixCredentialFilePlatform interrupted = new(fsyncOverride: _ =>
        {
            canceled.Cancel();
            return PosixConstants.ErrnoIntr;
        });
        Should.Throw<UnsafeCredentialFileException>(() => interrupted.WriteAllBytesAtomic(path, "next"u8, 64, canceled.Token))
            .Reason.ShouldBe(CredentialFileFailureReason.Canceled);
        string.Equals(File.ReadAllText(path), "next", StringComparison.Ordinal).ShouldBeTrue("Directory sync runs after publication.");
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
            Assert.Skip("Requires Unix permissions.");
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
            string.Equals(seamEx.Message, CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
            return;
        }

        UnsafeCredentialFileException ex = Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(path, cancellationToken: TestContext.Current.CancellationToken));
        ex.Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);
        string.Equals(ex.Message, CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");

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
        harness.ClientFactoryInvoked.ShouldBeFalse("Unexpected credential or diagnostic state.");
        harness.Console.StdErr.Contains("client_configuration_error", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        harness.Console.StdErr.Contains(CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        harness.Console.StdErr.Contains("secret-should-not-read", StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        harness.Console.StdErr.Contains(UniquePathSentinel, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
    }

    [Theory]
    [InlineData(0x0000u)] // 0000
    [InlineData(0x0080u)] // 0200
    public void DeniedOwnerModesFailClosedOnDiskAndUnderSimulatedRootUid0EvenWithRepairPolicy(uint modeBits)
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix permissions.");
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
        chmodCalled.ShouldBeFalse("Unexpected credential or diagnostic state.");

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
            Assert.Skip("Requires Unix permissions.");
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

        chmodCalled.ShouldBeFalse("Unexpected credential or diagnostic state.");
    }

    [Fact]
    public void ExplicitRepairFixesOwnerOwnedRegular0644FileAndFailsClosedOnChmodErrors()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix permissions.");
            return;
        }

        string path = Path.Combine(_sandboxDir, "repairable.json");
        OwnerOnlyCredentialFile.WriteTextAtomic(path, "{\"tenants\":{\"default\":{\"token\":\"repaired-token\"}}}", cancellationToken: TestContext.Current.CancellationToken);
        SetUnixMode(path, (UnixFileMode)0x01A4u); // 0644

        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadText(path, CredentialFilePermissionPolicy.FailClosed, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.UnsafePermissions);

        string repaired = OwnerOnlyCredentialFile.ReadText(path, CredentialFilePermissionPolicy.RepairUnsafePermissions, cancellationToken: TestContext.Current.CancellationToken);
        repaired.Contains("repaired-token", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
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
            Assert.Skip("Requires Unix permissions.");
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
        string.Equals(OwnerOnlyCredentialFile.ReadText(realFile, cancellationToken: TestContext.Current.CancellationToken), "real-secret", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");

        // 2. Dangling symlink
        string danglingLink = Path.Combine(_sandboxDir, "dangling-link.json");
        File.CreateSymbolicLink(danglingLink, Path.Combine(_sandboxDir, "does-not-exist.json"));
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadTextOrNull(danglingLink, CredentialFilePermissionPolicy.RepairUnsafePermissions, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.SymlinkOrReparsePoint);

        // 3. Parent directory symlink
        string realParent = Path.Combine(_sandboxDir, "real-parent");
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
        mkfifo.WaitForExit(5000).ShouldBeTrue("Expected credential invariant was not satisfied.");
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
        OwnerOnlyCredentialFile.ReadText(backingFile, platform: safePlatform, cancellationToken: TestContext.Current.CancellationToken).Contains("win-token", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        safeStore.LastRequestWriteDac.ShouldBeFalse("Unexpected credential or diagnostic state.");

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
        inheritedStore.LastRequestWriteDac.ShouldBeFalse("Unexpected credential or diagnostic state.");

        OwnerOnlyCredentialFile.ReadText(backingFile, CredentialFilePermissionPolicy.RepairUnsafePermissions, platform: inheritedPlatform, cancellationToken: TestContext.Current.CancellationToken).Contains("win-token", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        inheritedStore.LastRequestWriteDac.ShouldBeTrue("Expected credential invariant was not satisfied.");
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
        failingWriteStore.DeletedTempPaths.Count.ShouldBe(1);
        File.Exists(failingWriteStore.DeletedTempPaths.Single()).ShouldBeFalse("Failed publication must unlink the temporary file.");
    }

    /// <summary>Only a missing entry can satisfy an optional Windows credential read.</summary>
    [Fact]
    public void WindowsAclSeamDistinguishesMissingEntriesFromAccessDenial()
    {
        string path = Path.Combine(_sandboxDir, "absent");
        WindowsAclSnapshot snapshot = CreateSnapshot("owner", "owner", protectedDacl: true);
        foreach (Exception error in new IOException[] { new DirectoryNotFoundException(), new FileNotFoundException() })
        {
            foreach (bool parent in new[] { true, false })
            {
                FakeWindowsAclStore acl = new(path, snapshot)
                {
                    ParentError = parent ? error : null,
                    ChildError = parent ? null : error,
                };
                CredentialStore store = new(path, platform: new WindowsCredentialFilePlatform(acl));
                store.ValidateExisting(allowMissing: true);
                (store.TryReadToken("default") is null).ShouldBeTrue("Missing credentials must be optional.");
                Should.Throw<UnsafeCredentialFileException>(() => store.ValidateExisting(allowMissing: false))
                    .Reason.ShouldBe(CredentialFileFailureReason.NotFound);
                (acl.CreateMissing == false).ShouldBeTrue("Reads must never create missing ancestors.");
            }
        }

        FakeWindowsAclStore denied = new(path, snapshot) { ChildError = new UnauthorizedAccessException(UniquePathSentinel) };
        UnsafeCredentialFileException rejected = Should.Throw<UnsafeCredentialFileException>(() =>
            new CredentialStore(path, platform: new WindowsCredentialFilePlatform(denied)).ValidateExisting());
        rejected.Reason.ShouldBe(CredentialFileFailureReason.OwnerAccessDenied);
        AssertNoSentinelsOrPath(rejected.ToString());
    }

    /// <summary>Checks normalized access, cancellation and I/O diagnostics for parent failures.</summary>
    [Fact]
    public void WindowsParentFailuresAreMetadataOnly()
    {
        string path = Path.Combine(_sandboxDir, "parent-error");
        FakeWindowsAclStore acl = new(path, CreateSnapshot("owner", "owner", protectedDacl: true))
        {
            ParentError = new UnauthorizedAccessException(UniquePathSentinel),
        };
        WindowsCredentialFilePlatform platform = new(acl);
        CredentialStore store = new(path, platform: platform);
        CancellationToken token = TestContext.Current.CancellationToken;
        void Verify(Action action, CredentialFileFailureReason expected)
        {
            UnsafeCredentialFileException error = Should.Throw<UnsafeCredentialFileException>(action);
            error.Reason.ShouldBe(expected);
            AssertNoSentinelsOrPath(error.ToString());
        }

        Verify(() => store.ValidateExisting(), CredentialFileFailureReason.OwnerAccessDenied);
        Verify(() => store.Restore("next"), CredentialFileFailureReason.OwnerAccessDenied);
        Verify(() => platform.ValidateExisting(path, CredentialFilePermissionPolicy.FailClosed, 0, true, token),
            CredentialFileFailureReason.InvalidFormat);
        foreach ((Exception error, CredentialFileFailureReason reason) in new (Exception, CredentialFileFailureReason)[]
        {
            (new UnauthorizedAccessException(UniquePathSentinel), CredentialFileFailureReason.OwnerAccessDenied),
            (new OperationCanceledException(UniquePathSentinel), CredentialFileFailureReason.Canceled),
            (new IOException(UniquePathSentinel), CredentialFileFailureReason.IoFailure),
        })
        {
            acl.ParentError = error;
            Verify(() => platform.WriteAllBytesAtomic(path, "next"u8, 64, token), reason);
            Verify(() => platform.ValidateExisting(path, CredentialFilePermissionPolicy.FailClosed, 64, true, token), reason);
            Verify(() => platform.ReadAllBytesOrNull(path, CredentialFilePermissionPolicy.FailClosed, 64, token), reason);
        }
    }

    /// <summary>A new destination has no previous handle to hold during atomic publication.</summary>
    [Fact]
    public void WindowsAclSeamPublishesFirstCredential()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        WindowsAclSnapshot safe = CreateSnapshot("owner", "owner", protectedDacl: true,
            new WindowsAclRule("owner", false, true, true, false, false));
        string absent = Path.Combine(_sandboxDir, "new-destination");
        FakeWindowsAclStore creation = new(absent, safe);
        OwnerOnlyCredentialFile.WriteTextAtomic(absent, "new", platform: new WindowsCredentialFilePlatform(creation), cancellationToken: token);
        creation.PublishedContentMatches("new").ShouldBeTrue("First publication must allow a missing destination.");
        creation.DirectoryChecks.ShouldBe(2);
        creation.DeletedTempPaths.Count.ShouldBe(0);
    }

    /// <summary>Exercises the parent handle, both directory checks, ACL validation and failed cleanup.</summary>
    [Fact]
    public void WindowsAclSeamVerifiesStagingAndDestinationBeforeAtomicPublication()
    {
        string path = Path.Combine(_sandboxDir, "destination");
        CancellationToken token = TestContext.Current.CancellationToken;
        OwnerOnlyCredentialFile.WriteTextAtomic(path, "prior", cancellationToken: token);
        WindowsAclSnapshot safe = CreateSnapshot("owner", "owner", protectedDacl: true,
            new WindowsAclRule("owner", false, true, true, false, false));
        WindowsAclSnapshot inherited = safe with { AreAccessRulesProtected = false };
        FakeWindowsAclStore unsafeTarget = new(path, inherited);
        WindowsCredentialFilePlatform platform = new(unsafeTarget);
        Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.WriteTextAtomic(path, "next", platform: platform, cancellationToken: token))
            .Reason.ShouldBe(CredentialFileFailureReason.UnsafeAcl);
        Should.Throw<UnsafeCredentialFileException>(() =>
            platform.ValidateExisting(path, CredentialFilePermissionPolicy.RepairUnsafePermissions, 1, false, token))
            .Reason.ShouldBe(CredentialFileFailureReason.FileTooLarge);
        unsafeTarget.DaclRepairCalls.ShouldBe(0);
        unsafeTarget.DeletedTempPaths.Count.ShouldBe(0);

        foreach (int check in new[] { 1, 2 })
        {
            FakeWindowsAclStore changed = new(path, safe) { RejectDirectoryAt = check };
            Should.Throw<UnsafeCredentialFileException>(() =>
                new WindowsCredentialFilePlatform(changed).WriteAllBytesAtomic(path, "next"u8, 64, token))
                .Reason.ShouldBe(CredentialFileFailureReason.UnsafeAcl);
            changed.DirectoryChecks.ShouldBe(check);
            changed.DeletedTempPaths.Count.ShouldBe(check - 1);
        }

        FakeWindowsAclStore unsafeTemporary = new(path, safe) { TemporarySnapshot = inherited, ThrowOnDelete = true };
        Should.Throw<UnsafeCredentialFileException>(() =>
            new WindowsCredentialFilePlatform(unsafeTemporary).WriteAllBytesAtomic(path, "next"u8, 64, token))
            .Reason.ShouldBe(CredentialFileFailureReason.UnsafeAcl);
        unsafeTemporary.DeletedTempPaths.Count.ShouldBe(1);
        Directory.EnumerateFiles(_sandboxDir, "*.tmp").Any().ShouldBeFalse("Rejected staging entries must be removed.");
        string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue("Rejected writes must preserve prior content.");

        FakeWindowsAclStore widened = new(path, inherited) { ReplacementSnapshot = inherited };
        CredentialStore race = new(path, CredentialFilePermissionPolicy.RepairUnsafePermissions, new WindowsCredentialFilePlatform(widened));
        Should.Throw<UnsafeCredentialFileException>(() => race.Restore("next")).Reason.ShouldBe(CredentialFileFailureReason.UnsafeAcl);
        widened.DaclRepairCalls.ShouldBe(1);
        widened.OpenCalls.ShouldBe(2);
        widened.DeletedTempPaths.Count.ShouldBe(1);
        Directory.GetFiles(_sandboxDir, "*.tmp").Length.ShouldBe(0);
        string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue("Widening must abort replacement.");

        FakeWindowsAclStore successful = new(path, inherited);
        CredentialStore repair = new(path, CredentialFilePermissionPolicy.RepairUnsafePermissions, new WindowsCredentialFilePlatform(successful));
        repair.Restore("next"u8);
        successful.DaclRepairCalls.ShouldBe(1);
        successful.DirectoryChecks.ShouldBe(2);
        (successful.CreateMissing == true).ShouldBeTrue("Writes must request private directory creation.");
        successful.Replaced.ShouldBeTrue("Replacement requires the same open temporary file, parent and destination.");
        successful.DeletedTempPaths.Count.ShouldBe(0);
        successful.PublishedContentMatches("next").ShouldBeTrue("The staged content must be selected for publication.");
    }

    [Fact]
    public void WriteDeadlineDuringNativeStallPreservesPriorFileAndCleansUp()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix permissions.");
            return;
        }

        string path = Path.Combine(_sandboxDir, "stalled");
        new CredentialStore(path).Restore("prior");
        using ManualResetEventSlim release = new();
        using ManualResetEventSlim entered = new();
        TaskCompletionSource exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        UnixCredentialFilePlatform platform = new(beforeFirstWrite: _ =>
        {
            try
            {
                entered.Set();
                release.Wait(TimeSpan.FromSeconds(5), CancellationToken.None);
            }
            finally
            {
                exited.TrySetResult();
            }
        });
        Stopwatch elapsed = Stopwatch.StartNew();
        try
        {
            Should.Throw<UnsafeCredentialFileException>(() => OwnerOnlyCredentialFile.WriteTextAtomic(
                path, "next", timeout: TimeSpan.FromMilliseconds(500), platform: platform,
                cancellationToken: TestContext.Current.CancellationToken)).Reason.ShouldBe(CredentialFileFailureReason.TimedOut);
            entered.IsSet.ShouldBeTrue("Expected credential invariant was not satisfied.");
            Directory.GetFiles(_sandboxDir, "*.tmp").Length.ShouldBe(1);
            elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(3));
        }
        finally
        {
            release.Set();
            if (entered.IsSet)
            {
                SpinWait.SpinUntil(() => exited.Task.IsCompleted, TimeSpan.FromSeconds(5)).ShouldBeTrue("Expected credential invariant was not satisfied.");
            }

            SpinWait.SpinUntil(() => Directory.GetFiles(_sandboxDir, "*.tmp").Length == 0, TimeSpan.FromSeconds(5)).ShouldBeTrue("Expected credential invariant was not satisfied.");
        }

        string.Equals(File.ReadAllText(path), "prior", StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
    }

    private static bool Erased(byte[] buffer) => Enumerable.Range(0, buffer.Length).All(i => Volatile.Read(ref buffer[i]) == 0);

    /// <summary>Verifies bounded worker admission, cancellation, and late cleanup after a throwing disposal.</summary>
    [Fact]
    public async Task NativeWorkerSlotsBoundStallsAndRecoverAfterLateCleanup()
    {
        using BlockingCredentialFilePlatform late = new();
        using ManualResetEventSlim disposed = new();
        using ManualResetEventSlim finishDisposal = new();
        TaskCompletionSource cleanupExited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IDisposable resource = NSubstitute.Substitute.For<IDisposable>();
        NSubstitute.SubstituteExtensions.When(resource, r => r.Dispose()).Do(_ =>
        {
            disposed.Set();
            finishDisposal.Wait(TimeSpan.FromSeconds(15), CancellationToken.None);
            cleanupExited.TrySetResult();
            throw new IOException(UniquePathSentinel);
        });
        Should.Throw<UnsafeCredentialFileException>(() => OwnerOnlyCredentialFile.WithIoDeadline(_ =>
        {
            late.ReadAllBytes("", default, 1, CancellationToken.None);
            return resource;
        }, TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken)).Reason.ShouldBe(CredentialFileFailureReason.TimedOut);
        late.Release.Set();
        disposed.Wait(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken).ShouldBeTrue("Expected credential invariant was not satisfied.");

        BlockingCredentialFilePlatform[] blocked = Enumerable.Range(0, 16).Select(_ => new BlockingCredentialFilePlatform()).ToArray();
        using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<CredentialFileFailureReason>[] pending = blocked.Select(platform => Task.Factory.StartNew(() =>
            Should.Throw<UnsafeCredentialFileException>(() => OwnerOnlyCredentialFile.ReadBytes("test", timeout: TimeSpan.FromSeconds(15),
                cancellationToken: cancellation.Token, platform: platform)).Reason,
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        try
        {
            SpinWait.SpinUntil(() => blocked.All(p => p.Started.IsSet), TimeSpan.FromSeconds(8)).ShouldBeTrue("Expected credential invariant was not satisfied.");
            bool entered = false;
            Should.Throw<UnsafeCredentialFileException>(() => OwnerOnlyCredentialFile.WithIoDeadline(_ => entered = true,
                TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken)).Reason.ShouldBe(CredentialFileFailureReason.TimedOut);
            entered.ShouldBeFalse("Unexpected credential or diagnostic state.");
            await cancellation.CancelAsync().ConfigureAwait(true);
            CredentialFileFailureReason[] results = await Task.WhenAll(pending).ConfigureAwait(true);
            results.All(reason => reason == CredentialFileFailureReason.Canceled).ShouldBeTrue("Expected credential invariant was not satisfied.");
        }
        finally
        {
            // All 16 slots must be available even while late resource disposal is still blocked.
            finishDisposal.Set();
            await cleanupExited.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken).ConfigureAwait(true);
            foreach (BlockingCredentialFilePlatform platform in blocked)
            {
                platform.Release.Set();
            }

            await Task.WhenAll(pending).ConfigureAwait(true);
            foreach (BlockingCredentialFilePlatform platform in blocked)
            {
                platform.Dispose();
            }
        }

        OwnerOnlyCredentialFile.WithIoDeadline(_ => true, cancellationToken: TestContext.Current.CancellationToken).ShouldBeTrue("Expected credential invariant was not satisfied.");
    }

    /// <summary>Checks late owned-buffer erasure and native deadlines across all entry points.</summary>
    [Theory]
    [InlineData("read")]
    [InlineData("check")]
    [InlineData("write")]
    public void DeadlineDiscardsLateWork(string operation)
    {
        using BlockingCredentialFilePlatform platform = new();
        TimeSpan timeout = TimeSpan.FromMilliseconds(500);
        CancellationToken token = TestContext.Current.CancellationToken;
        byte[] owned = Enumerable.Repeat((byte)45, 32).ToArray();
        Should.Throw<UnsafeCredentialFileException>(() =>
        {
            if (operation == "write")
            {
                OwnerOnlyCredentialFile.WriteOwnedBuffer("test", owned, 32, timeout, token, platform, default);
            }
            else if (operation == "read")
            {
                OwnerOnlyCredentialFile.ReadBytesOrNull("test", timeout: timeout, platform: platform, cancellationToken: token);
            }
            else
            {
                OwnerOnlyCredentialFile.ValidateExisting("test", timeout: timeout, platform: platform, cancellationToken: token);
            }
        }).Reason.ShouldBe(CredentialFileFailureReason.TimedOut);
        platform.Started.IsSet.ShouldBeTrue("Expected credential invariant was not satisfied.");
        Erased(owned).ShouldBeFalse("Unexpected credential or diagnostic state.");
        platform.Release.Set();
        if (operation != "check")
        {
            SpinWait.SpinUntil(() => Erased(operation == "write" ? owned : platform.LateBytes), TimeSpan.FromSeconds(3)).ShouldBeTrue("Expected credential invariant was not satisfied.");
        }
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
            OwnerOnlyCredentialFile.ReadBytes(path, timeout: TimeSpan.FromMilliseconds(500), platform: slowPlatform, cancellationToken: TestContext.Current.CancellationToken))
            .Reason.ShouldBe(CredentialFileFailureReason.TimedOut);
        sw.Stop();
        slowPlatform.Started.IsSet.ShouldBeTrue("Expected credential invariant was not satisfied.");
        slowPlatform.Release.Set();
        SpinWait.SpinUntil(() => Erased(slowPlatform.LateBytes), TimeSpan.FromSeconds(2)).ShouldBeTrue("Expected credential invariant was not satisfied.");
        sw.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(3));

        // 4. Raw IOException with path/secret details is collapsed to constant UnsafeCredentialFileException.
        FaultingCredentialFilePlatform ioFaultPlatform = new(new IOException($"RAW_SECRET_LEAK at {UniquePathSentinel}"));
        UnsafeCredentialFileException ioEx = Should.Throw<UnsafeCredentialFileException>(() =>
            OwnerOnlyCredentialFile.ReadBytes(path, platform: ioFaultPlatform, cancellationToken: TestContext.Current.CancellationToken));
        ioEx.Reason.ShouldBe(CredentialFileFailureReason.IoFailure);
        string.Equals(ioEx.Message, CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
        ioEx.ToString().Contains("RAW_SECRET_LEAK", StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
        ioEx.ToString().Contains(UniquePathSentinel, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
    }

    [Fact]
    public async Task SymlinkSwapRaceAndConcurrentAtomicReplacementNeverFollowLinkOrExposeNon0600OrTornReads()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix permissions.");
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
            Assert.Skip("Requires Unix permissions.");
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
        harness.ClientFactoryInvoked.ShouldBeFalse("Unexpected credential or diagnostic state.");
        harness.Console.StdErr.Contains(CredentialFileConstants.RejectionMessage, StringComparison.Ordinal).ShouldBeTrue("Expected credential invariant was not satisfied.");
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
        payload.Contains(UniquePathSentinel, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Unexpected credential or diagnostic state.");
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
