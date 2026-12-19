using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;

using Hexalith.Folders.CredentialFileConfiguration;
using Hexalith.Folders.CredentialFiles;
using Hexalith.Folders.Tests.Shared.AuditLeakage;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Tests.Shared.Credentials;

/// <summary>Exercises the shared credential loader through each host's configuration registration.</summary>
public abstract class CredentialReloadTests
{
    /// <summary>Configuration path identifying a published rotation.</summary>
    protected const string Alias = "Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId";

    /// <summary>Gets the test-owned directory.</summary>
    protected abstract string Sandbox { get; }

    /// <summary>Gets the executable host assembly.</summary>
    protected abstract string HostAssembly { get; }

    /// <summary>Registers the tested host's production source.</summary>
    private protected abstract void Load(ConfigurationManager config, ICredentialFilePlatform? platform = null,
        Action<CredentialFileFailureReason>? rejected = null, Action<string>? failed = null);

    /// <summary>Creates a synthetic rotation with independent material.</summary>
    protected static string Rotation(string id) => System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
    {
        [Alias] = id,
        ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:IsActive"] = true,
    });

    /// <summary>Exercises the host's registered callbacks before pipeline logging is attached.</summary>
    private protected async Task<string> VerifyPrePipelineDiagnosticsAsync(
        Func<string, WebApplicationBuilder> create, Action<WebApplicationBuilder> register, Action<WebApplication> attach)
    {
        string path = Path.Combine(Sandbox, "startup-diagnostics.json");
        Write(path, Rotation("first"));
        WebApplicationBuilder builder = create(path);
        using CredentialTestLogger logger = new();
        builder.Logging.ClearProviders().AddProvider(logger);
        register(builder);
        WebApplication app = builder.Build();
        await using var lifetime = app.ConfigureAwait(true);
        OwnerOnlyJsonConfigurationSource source = ((IConfigurationBuilder)builder.Configuration).Sources
            .OfType<OwnerOnlyJsonConfigurationSource>().Single();
        OwnerOnlyJsonConfigurationProvider provider = ((IConfigurationRoot)app.Configuration).Providers
            .OfType<OwnerOnlyJsonConfigurationProvider>().Single();
        Write(path, "{" + string.Join(" ", AuditLeakageCorpus.Samples.Select(sample => sample.Value)));
        provider.Load();
        source.OnNotificationFailed!(nameof(InvalidOperationException));
        logger.WarningCount(13302).ShouldBe(0);
        logger.WarningCount(13305).ShouldBe(0);
        attach(app);
        logger.WarningCount(13302).ShouldBe(1);
        logger.WarningCount(13305).ShouldBe(1);
        string logs = logger.FormatAllEntries();
        logs.Contains("(InvalidFormat)", StringComparison.Ordinal).ShouldBeTrue("Expected buffered rejection.");
        logs.Contains("(InvalidOperationException)", StringComparison.Ordinal).ShouldBeTrue("Expected buffered subscriber type.");
        return logs;
    }

    /// <summary>Checks stderr and process exit before the web host starts.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RejectedFileExitsWithOnlyConstantDiagnostic(bool malformed)
    {
        string path = Path.Combine(Sandbox, "startup.json");
        string sentinels = string.Join(" ", AuditLeakageCorpus.Samples.Select(sample => sample.Value));
        Write(path, malformed ? "{" + sentinels : System.Text.Json.JsonSerializer.Serialize(new { sentinels }));
        if (!malformed)
        {
            if (OperatingSystem.IsWindows())
            {
                Assert.Skip("Requires Unix permissions.");
            }
            else
            {
                File.SetUnixFileMode(path, (UnixFileMode)0x1A4);
            }
        }

        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            ArgumentList = { HostAssembly },
        };
        start.Environment["Folders__Confidentiality__KeyConfigFilePath"] = path;
        start.Environment["Folders__Confidentiality__KeyConfigPermissionPolicy"] = "FailClosed";
        using Process child = Process.Start(start)!;
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            Task<string> stdout = child.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> stderr = child.StandardError.ReadToEndAsync(timeout.Token);
            await child.WaitForExitAsync(timeout.Token).ConfigureAwait(true);
            child.ExitCode.ShouldBe(1);
            (await stdout.ConfigureAwait(true)).Length.ShouldBe(0);
            string.Equals(await stderr.ConfigureAwait(true), CredentialFileConstants.RejectionMessage + Environment.NewLine,
                StringComparison.Ordinal).ShouldBeTrue("Only the fixed rejection message may be emitted.");
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync(CancellationToken.None).ConfigureAwait(true);
            }
        }
    }

    /// <summary>Closes the first-read race and observes a provider signal even if rearming fails.</summary>
    [Fact]
    public async Task RelativeHostPathObservesRotationDuringInitialRead()
    {
        const string relative = "sub/relative.json";
        string path = Path.Combine(Sandbox, relative);
        Write(path, Rotation("first"));
        using CancellationTokenSource signal = new();
        RecordingCredentialProvider files = new(relative, path, signal.Token);
        using ConfigurationManager config = new();
        config.SetFileProvider(files);
        config["Folders:Confidentiality:KeyConfigFilePath"] = relative;
        Load(config, new RotatingCredentialFilePlatform(Rotation("second")));
        files.Calls.ShouldBe(1);
        IsAlias(config, "second").ShouldBeTrue("Rotation during initial load was missed.");
        IChangeToken token = ((IConfiguration)config).GetReloadToken();
        Write(path, Rotation("third"));
        await signal.CancelAsync().ConfigureAwait(true);
        await WaitAsync(() => token.HasChanged && IsAlias(config, "third") && files.Calls > 1, 2).ConfigureAwait(true);
    }

    /// <summary>Malformed input consumes one signal, and the next signal must recover without polling.</summary>
    [Fact]
    public async Task RejectedRotationRearmsOneShotProvider()
    {
        const string relative = "one-shot.json";
        string path = Path.Combine(Sandbox, relative);
        Write(path, Rotation("first"));
        using CancellationTokenSource rejected = new();
        using CancellationTokenSource accepted = new();
        RecordingCredentialProvider files = new(relative, path, rejected.Token, accepted.Token);
        ConcurrentQueue<CredentialFileFailureReason> failures = new();
        using OwnerOnlyJsonConfigurationProvider provider = (OwnerOnlyJsonConfigurationProvider)new OwnerOnlyJsonConfigurationSource(
            relative, onReloadRejected: failures.Enqueue, recoveryInterval: Timeout.InfiniteTimeSpan)
            .Build(new ConfigurationBuilder().SetFileProvider(files));
        provider.Load();
        IChangeToken token = provider.GetReloadToken();
        Write(path, "{");
        await rejected.CancelAsync().ConfigureAwait(true);
        await WaitAsync(() => failures.Contains(CredentialFileFailureReason.InvalidFormat), 2).ConfigureAwait(true);
        token.HasChanged.ShouldBeFalse("Malformed input must not publish.");
        files.Calls.ShouldBe(2);
        Write(path, Rotation("second"));
        await accepted.CancelAsync().ConfigureAwait(true);
        await WaitAsync(() => token.HasChanged, 2).ConfigureAwait(true);
        (provider.TryGet(Alias, out string? id) && string.Equals(id, "second", StringComparison.Ordinal))
            .ShouldBeTrue("The rearmed host signal must publish the next valid file.");
        failures.Count.ShouldBe(1);
    }

    /// <summary>Recovers a rotation made after rejection but before registration, with no second signal.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RejectionCatchesRotationDuringRearm(bool missing)
    {
        const string relative = "register.json";
        string path = Path.Combine(Sandbox, relative);
        Write(path, Rotation("first"));
        using CancellationTokenSource rejected = new();
        RecordingCredentialProvider files = new(relative, path, rejected.Token, CancellationToken.None)
        {
            BeforeRegistration = call =>
            {
                if (call == 2)
                {
                    Write(path, Rotation("second"));
                }
            },
        };
        ConcurrentQueue<CredentialFileFailureReason> failures = new();
        using OwnerOnlyJsonConfigurationProvider provider = new(
            new OwnerOnlyJsonConfigurationSource(relative, onReloadRejected: failures.Enqueue,
                recoveryInterval: Timeout.InfiniteTimeSpan), path, files);
        provider.Load();
        IChangeToken token = provider.GetReloadToken();
        if (missing)
        {
            File.Delete(path);
        }
        else
        {
            Write(path, "{");
        }

        await rejected.CancelAsync().ConfigureAwait(true);
        await WaitAsync(() => token.HasChanged, 3).ConfigureAwait(true);
        failures.Single().ShouldBe(missing ? CredentialFileFailureReason.NotFound : CredentialFileFailureReason.InvalidFormat);
        (provider.TryGet(Alias, out string? id) && string.Equals(id, "second", StringComparison.Ordinal))
            .ShouldBeTrue("Missed rotation during watch registration.");
        files.Calls.ShouldBe(2);
    }

    /// <summary>A missing-file catch-up leaves the rearmed watch intact.</summary>
    [Fact]
    public async Task PersistentAbsenceDoesNotLoopAfterRearm()
    {
        const string relative = "missing.json";
        string path = Path.Combine(Sandbox, relative);
        Write(path, Rotation("first"));
        int reads = 0;
        RecordingCredentialProvider files = new(relative, path, CancellationToken.None, CancellationToken.None);
        using OwnerOnlyJsonConfigurationProvider provider = new(
            new OwnerOnlyJsonConfigurationSource(relative, recoveryInterval: Timeout.InfiniteTimeSpan,
                platform: new RotatingCredentialFilePlatform(null, read => Volatile.Write(ref reads, read))), path, files);
        provider.Load();
        File.Delete(path);
        provider.Load();
        await WaitAsync(() => Volatile.Read(ref reads) >= 4, 3).ConfigureAwait(true);
        provider.Load(); // Serialize behind the catch-up read before inspecting registrations.
        files.Calls.ShouldBe(2);
        reads.ShouldBe(5);
    }

    /// <summary>Checks missing-directory constructor races without mistaking programming errors for absence.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingDirectoryRegistrationClassifiesFailures(bool exists)
    {
        string path = Path.Combine(Sandbox, exists ? "key" : "missing/key");
        foreach (Exception error in new Exception[]
        {
            new DirectoryNotFoundException(), new FileNotFoundException(), new ArgumentException(), new ArgumentNullException(),
        })
        {
            RecordingCredentialProvider files = new("key", path) { BeforeRegistration = _ => throw error };
            if (error is DirectoryNotFoundException || (!exists && error is not ArgumentNullException))
            {
                using CredentialFileWatch watch = new(files, "key", path, _ => { }, false);
                watch.IsArmed.ShouldBeFalse("Absent directories have no live registration.");
            }
            else
            {
                Exception? observed = Record.Exception(() =>
                {
                    using CredentialFileWatch watch = new(files, "key", path, _ => { }, false);
                });
                ReferenceEquals(observed, error).ShouldBeTrue("Unexpected registration errors must propagate.");
            }
        }
    }

    /// <summary>A malformed replacement after directory loss must restore the one-shot subscription.</summary>
    [Fact]
    public async Task RecreatedDirectoryWithMalformedFileRearmsForNextRotation()
    {
        string path = Path.Combine(Sandbox, "mount", "key");
        Write(path, Rotation("first"));
        using CancellationTokenSource restored = new();
        RecordingCredentialProvider files = new("key", path, CancellationToken.None, CancellationToken.None,
            restored.Token, CancellationToken.None)
        {
            BeforeRegistration = call =>
            {
                if (call == 2)
                {
                    throw new DirectoryNotFoundException();
                }
            },
        };
        ConcurrentQueue<CredentialFileFailureReason> failures = new();
        using OwnerOnlyJsonConfigurationProvider provider = new(
            new OwnerOnlyJsonConfigurationSource("key", onReloadRejected: failures.Enqueue,
                recoveryInterval: Timeout.InfiniteTimeSpan), path, files);
        provider.Load();
        IChangeToken token = provider.GetReloadToken();
        Directory.Move(Path.GetDirectoryName(path)!, Path.Combine(Sandbox, "old"));
        provider.Load();
        files.Calls.ShouldBe(2);
        Write(path, "{");
        provider.Load();
        files.Calls.ShouldBe(3);
        failures.ToArray().ShouldBe([CredentialFileFailureReason.NotFound, CredentialFileFailureReason.InvalidFormat]);
        token.HasChanged.ShouldBeFalse("A malformed replacement must retain the previous publication.");
        Write(path, Rotation("next"));
        await restored.CancelAsync().ConfigureAwait(true);
        await WaitAsync(() => token.HasChanged, 3).ConfigureAwait(true);
        (provider.TryGet(Alias, out string? id) && string.Equals(id, "next", StringComparison.Ordinal))
            .ShouldBeTrue("A restored directory should deliver valid rotations.");
    }

    /// <summary>Shutdown interrupts registration cleanup while reload still holds the publication lock.</summary>
    [Fact]
    public async Task ShutdownInterruptsWatchCleanupDuringReload()
    {
        string path = Path.Combine(Sandbox, "watch-cleanup");
        Write(path, Rotation("first"));
        using ManualResetEventSlim entered = new();
        using ManualResetEventSlim release = new();
        using ManualResetEventSlim exited = new();
        ThrowingCredentialRegistration registration = new()
        {
            BeforeDispose = () =>
            {
                entered.Set();
                release.Wait(TestContext.Current.CancellationToken);
                exited.Set();
            },
        };
        RecordingCredentialProvider files = new("key", path) { Registration = registration };
        using OwnerOnlyJsonConfigurationProvider provider = new(
            new OwnerOnlyJsonConfigurationSource("key", recoveryInterval: Timeout.InfiniteTimeSpan), path, files);
        provider.Load();
        File.Delete(path);
        Task reload = Task.Run(provider.Load, TestContext.Current.CancellationToken);
        try
        {
            await WaitAsync(() => entered.IsSet, 3).ConfigureAwait(true);
            Stopwatch elapsed = Stopwatch.StartNew();
            provider.Dispose();
            elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(2));
        }
        finally
        {
            release.Set();
            await reload.ConfigureAwait(true);
            await WaitAsync(() => exited.IsSet, 3).ConfigureAwait(true);
        }

        registration.Disposals.ShouldBe(1);
        files.Disposed.ShouldBeFalse("A caller-owned file provider must remain alive.");
    }

    /// <summary>A symlink consumes a signal but cannot redirect a watch to an unverified target.</summary>
    [Fact]
    public async Task SymlinkSuppressesWatchUntilVerifiedRecovery()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Requires Unix symlinks.");
            return;
        }

        const string relative = "link.json";
        string path = Path.Combine(Sandbox, relative);
        string other = Path.Combine(Sandbox, "other.json");
        Write(path, Rotation("first"));
        Write(other, Rotation("other"));
        using CancellationTokenSource rejected = new();
        using CancellationTokenSource accepted = new();
        RecordingCredentialProvider files = new(relative, path, rejected.Token, accepted.Token, CancellationToken.None);
        ConcurrentQueue<CredentialFileFailureReason> failures = new();
        using OwnerOnlyJsonConfigurationProvider provider = (OwnerOnlyJsonConfigurationProvider)new OwnerOnlyJsonConfigurationSource(
            relative, onReloadRejected: failures.Enqueue, recoveryInterval: Timeout.InfiniteTimeSpan)
            .Build(new ConfigurationBuilder().SetFileProvider(files));
        provider.Load();
        IChangeToken token = provider.GetReloadToken();
        File.Delete(path);
        File.CreateSymbolicLink(path, other);
        await rejected.CancelAsync().ConfigureAwait(true);
        await WaitAsync(() => failures.Contains(CredentialFileFailureReason.SymlinkOrReparsePoint), 3).ConfigureAwait(true);
        token.HasChanged.ShouldBeFalse("Link content must never publish.");
        files.Calls.ShouldBe(1);
        File.Delete(path);
        Write(path, Rotation("second"));
        provider.Load();
        files.Calls.ShouldBe(2);
        (provider.TryGet(Alias, out string? id) && string.Equals(id, "second", StringComparison.Ordinal))
            .ShouldBeTrue("Explicit recovery did not publish the restored file.");
        Write(path, Rotation("third"));
        await accepted.CancelAsync().ConfigureAwait(true);
        await WaitAsync(() => token.HasChanged && files.Calls == 3, 3).ConfigureAwait(true);
    }

    /// <summary>Proves recovery after deletion, callback failure and a directory rename.</summary>
    [Fact]
    public async Task DeletedDirectoryAndThrowingSubscriberDoNotStopSubsequentRotations()
    {
        string directory = Path.Combine(Sandbox, "mount");
        string path = Path.Combine(directory, "keys.json");
        Write(path, Rotation("first"));
        ConcurrentQueue<CredentialFileFailureReason> failures = new();
        ConcurrentQueue<string> notifications = new();
        using ConfigurationManager config = new();
        config["Folders:Confidentiality:KeyConfigFilePath"] = path;
        Load(config, rejected: failures.Enqueue, failed: type =>
        {
            notifications.Enqueue(type);
            throw new InvalidOperationException(Sandbox);
        });
        using IDisposable registration = ((IConfiguration)config).GetReloadToken().RegisterChangeCallback(_ => throw new InvalidOperationException(Sandbox), null);
        Directory.Delete(directory, recursive: true);
        await WaitAsync(() => failures.Contains(CredentialFileFailureReason.NotFound), 10).ConfigureAwait(true);
        IsAlias(config, "first").ShouldBeTrue("Missing key directory must preserve prior configuration.");
        Write(path, Rotation("second"));
        await WaitAsync(() => !notifications.IsEmpty, 10).ConfigureAwait(true);
        (notifications.TryDequeue(out string? type) && string.Equals(type, nameof(InvalidOperationException), StringComparison.Ordinal)
            && !type.Contains(Sandbox, StringComparison.OrdinalIgnoreCase)).ShouldBeTrue("Expected only the subscriber exception type.");
        notifications.IsEmpty.ShouldBeTrue("Expected a single delivery failure.");
        IsAlias(config, "second").ShouldBeTrue("Subscriber failure must preserve published configuration.");
        failures.Count.ShouldBe(1);
        string replacement = Path.Combine(Sandbox, "replacement");
        Write(Path.Combine(replacement, "keys.json"), Rotation("third"));
        Directory.Move(directory, Path.Combine(Sandbox, "previous"));
        await WaitAsync(() => failures.Count == 2, 10).ConfigureAwait(true);
        failures.All(reason => reason == CredentialFileFailureReason.NotFound)
            .ShouldBeTrue("Each missing mount must produce one absence diagnostic.");
        Directory.Move(replacement, directory);
        await WaitAsync(() => IsAlias(config, "third"), 10).ConfigureAwait(true);
        failures.Count.ShouldBe(2);
    }

    /// <summary>Checks provider resolution, startup failure disposal and hidden file support.</summary>
    [Fact]
    public void RelativePathsAreContainedAndValidatedBeforeSubscription()
    {
        using PhysicalFileProvider physical = new(Sandbox);
        RecordingCredentialProvider files = new("relative", "nonphysical");
        RecordingCredentialProvider throwing = new("other", Sandbox);
        foreach ((IFileProvider provider, string path) in new (IFileProvider, string)[]
        {
            (new NullFileProvider(), "x"), (physical, "../outside.json"), (files, "relative"), (throwing, "fault"),
        })
        {
            UnsafeCredentialFileException error = Should.Throw<UnsafeCredentialFileException>(() =>
                new OwnerOnlyJsonConfigurationSource(path).Build(new ConfigurationBuilder().SetFileProvider(provider)));
            error.Reason.ShouldBe(CredentialFileFailureReason.InvalidPath);
            error.ToString().Contains(Sandbox, StringComparison.OrdinalIgnoreCase).ShouldBeFalse("Path leaked in resolution diagnostics.");
        }

        if (OperatingSystem.IsWindows())
        {
            foreach (string ambiguous in new[] { "C:keys.json", @"\keys.json" })
            {
                Should.Throw<UnsafeCredentialFileException>(() =>
                    new OwnerOnlyJsonConfigurationSource(ambiguous).Build(new ConfigurationBuilder().SetFileProvider(physical)))
                    .Reason.ShouldBe(CredentialFileFailureReason.InvalidPath);
            }
        }

        Should.Throw<UnsafeCredentialFileException>(() =>
            new OwnerOnlyJsonConfigurationSource("../outside.json").Build(new ConfigurationBuilder()))
            .Reason.ShouldBe(CredentialFileFailureReason.InvalidPath);
        _ = physical.Watch("ownership-after-failure");
        string hidden = Path.Combine(Sandbox, ".hidden");
        files = new("relative", hidden);
        using OwnerOnlyJsonConfigurationProvider source = (OwnerOnlyJsonConfigurationProvider)new OwnerOnlyJsonConfigurationSource("relative")
            .Build(new ConfigurationBuilder().SetFileProvider(files));
        Should.Throw<UnsafeCredentialFileException>(source.Load).Reason.ShouldBe(CredentialFileFailureReason.NotFound);
        Should.Throw<ObjectDisposedException>(source.Load);
        files.Calls.ShouldBe(0);
        Write(hidden, Rotation("hidden"));
        using ConfigurationManager config = new();
        config.SetFileProvider(physical);
        config["Folders:Confidentiality:KeyConfigFilePath"] = ".hidden";
        Load(config);
        IsAlias(config, "hidden").ShouldBeTrue("Hidden physical paths must use the verified reader.");
        ((IDisposable)config).Dispose();
        _ = physical.Watch("ownership-after-disposal");
        files.Disposed.ShouldBeFalse("Host provider belongs to caller.");
    }

    /// <summary>Checks unchanged and reordered data and rejection deduplication.</summary>
    [Fact]
    public async Task ReloadPublishesOnlyDistinctConfigurations()
    {
        const string relative = "compare.json";
        string path = Path.Combine(Sandbox, relative);
        Write(path, """{"a":"1","b":"2"}""");
        using CancellationTokenSource identical = new();
        using CancellationTokenSource reordered = new();
        using CancellationTokenSource changed = new();
        RecordingCredentialProvider files = new(relative, path, identical.Token, reordered.Token, changed.Token, CancellationToken.None);
        ConcurrentQueue<CredentialFileFailureReason> failures = new();
        int validateCalls = 0;
        using OwnerOnlyJsonConfigurationProvider provider = (OwnerOnlyJsonConfigurationProvider)new OwnerOnlyJsonConfigurationSource(
            relative, onReloadRejected: failures.Enqueue, recoveryInterval: Timeout.InfiniteTimeSpan,
            validate: (_, _, _) =>
            {
                Interlocked.Increment(ref validateCalls);
                return new MemoryStream();
            }).Build(new ConfigurationBuilder().SetFileProvider(files));
        provider.Load();
        int calls = 0;
        using IDisposable subscription = ChangeToken.OnChange(provider.GetReloadToken, () => Interlocked.Increment(ref calls));
        await identical.CancelAsync().ConfigureAwait(true);
        await WaitAsync(() => files.Calls >= 2, 3).ConfigureAwait(true);
        Write(path, """{"b":"2","a":"1"}""");
        await reordered.CancelAsync().ConfigureAwait(true);
        await WaitAsync(() => files.Calls >= 3, 3).ConfigureAwait(true);
        calls.ShouldBe(0);
        validateCalls.ShouldBe(1);
        Write(path, """{"A":"1","b":"2"}""");
        await changed.CancelAsync().ConfigureAwait(true);
        await WaitAsync(() => Volatile.Read(ref calls) == 1, 3).ConfigureAwait(true);
        validateCalls.ShouldBe(2);
        Write(path, "{");
        provider.Load();
        provider.Load();
        await WaitAsync(() => failures.Count == 1, 3).ConfigureAwait(true);
        Write(path, "[");
        provider.Load();
        await WaitAsync(() => failures.Count == 2, 3).ConfigureAwait(true);
        calls.ShouldBe(1);
    }

    /// <summary>Confirms shutdown interrupts startup catch-up without delivering a spurious rejection.</summary>
    [Fact]
    public async Task DisposalCancelsBlockedReadAndSuppressesShutdownDiagnostics()
    {
        const string relative = "shutdown.json";
        string path = Path.Combine(Sandbox, relative);
        Write(path, Rotation("first"));
        using ManualResetEventSlim entered = new();
        using ManualResetEventSlim release = new();
        using ManualResetEventSlim exited = new();
        RotatingCredentialFilePlatform platform = new(null, read =>
        {
            if (read == 2)
            {
                entered.Set();
                release.Wait(TestContext.Current.CancellationToken);
                exited.Set();
            }
        });
        ThrowingCredentialRegistration registration = new();
        RecordingCredentialProvider files = new(relative, path) { Registration = registration };
        ConcurrentQueue<CredentialFileFailureReason> failures = new();
        using OwnerOnlyJsonConfigurationProvider provider = new(
            new OwnerOnlyJsonConfigurationSource(relative, platform: platform, onReloadRejected: failures.Enqueue),
            path, files);
        Task loading = Task.Run(provider.Load, TestContext.Current.CancellationToken);
        try
        {
            await WaitAsync(() => entered.IsSet, 3).ConfigureAwait(true);
            Stopwatch elapsed = Stopwatch.StartNew();
            provider.Dispose();
            elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(2));
            failures.IsEmpty.ShouldBeTrue("Cancellation must not report rejection.");
            registration.Disposals.ShouldBe(1);
            files.Disposed.ShouldBeFalse("Host provider belongs to caller.");
        }
        finally
        {
            release.Set();
            await loading.ConfigureAwait(true);
            await WaitAsync(() => exited.IsSet, 3).ConfigureAwait(true);
        }
    }

    /// <summary>Registration cleanup must run while every credential I/O permit is held.</summary>
    [Fact]
    public async Task DisposalRunsWhileNativeIoSlotsAreSaturated()
    {
        const string relative = "saturated.json";
        string path = Path.Combine(Sandbox, relative);
        Write(path, Rotation("first"));
        ThrowingCredentialRegistration registration = new();
        RecordingCredentialProvider files = new(relative, path) { Registration = registration };
        using OwnerOnlyJsonConfigurationProvider provider = new(
            new OwnerOnlyJsonConfigurationSource(relative, recoveryInterval: Timeout.InfiniteTimeSpan),
            path, files);
        provider.Load();
        using CountdownEvent started = new(16);
        using ManualResetEventSlim release = new();
        Task[] workers = Enumerable.Range(0, started.InitialCount).Select(_ => Task.Factory.StartNew(() =>
            OwnerOnlyCredentialFile.WithIoDeadline(token =>
            {
                started.Signal();
                release.Wait(token);
                return true;
            }, TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        try
        {
            await WaitAsync(() => started.IsSet, 8).ConfigureAwait(true);
            provider.Dispose();
            registration.Disposals.ShouldBe(1);
            files.Disposed.ShouldBeFalse("Host provider belongs to caller.");
        }
        finally
        {
            release.Set();
            await Task.WhenAll(workers).ConfigureAwait(true);
        }
    }

    /// <summary>Start-up rejection observers may re-enter from another thread and retry a failed delivery.</summary>
    [Fact]
    public async Task StartupRejectionAllowsReentryAndRetriesFailedDelivery()
    {
        string path = Path.Combine(Sandbox, "startup-catchup.json");
        Write(path, Rotation("first"));
        using CancellationTokenSource signal = new();
        RecordingCredentialProvider files = new("key", path, signal.Token);
        Task? reentry = null;
        int attempts = 0;
        bool reentered = false;
        OwnerOnlyJsonConfigurationProvider? provider = null;
        void Observe(CredentialFileFailureReason reason)
        {
            if (reason == CredentialFileFailureReason.InvalidFormat && ++attempts == 1)
            {
                reentry = Task.Run(provider!.Load, TestContext.Current.CancellationToken);
                reentered = SpinWait.SpinUntil(() => reentry.IsCompletedSuccessfully, TimeSpan.FromSeconds(2));
                throw new IOException(Sandbox);
            }
        }

        using (provider = new OwnerOnlyJsonConfigurationProvider(new OwnerOnlyJsonConfigurationSource("key",
            platform: new RotatingCredentialFilePlatform("{"), onReloadRejected: Observe, recoveryInterval: Timeout.InfiniteTimeSpan),
            path, files))
        {
            provider.Load();
            await (reentry ?? Task.CompletedTask).ConfigureAwait(true);
            reentered.ShouldBeTrue("Rejection delivery must not hold the reload lock.");
            provider.Load();
            provider.Load();
            attempts.ShouldBe(2);
            files.Calls.ShouldBe(1);
        }
    }

    /// <summary>Each failure delivery belongs to its own publication even if reason and payload are identical.</summary>
    [Fact]
    public async Task EarlierDeliveryCannotAcknowledgeARepeatedFailure()
    {
        string path = Path.Combine(Sandbox, "same-failure.json");
        Write(path, Rotation("first"));
        using ManualResetEventSlim first = new();
        using ManualResetEventSlim second = new();
        using ManualResetEventSlim releaseFirst = new();
        using ManualResetEventSlim releaseSecond = new();
        int calls = 0;
        void Observe(CredentialFileFailureReason reason)
        {
            switch (Interlocked.Increment(ref calls))
            {
                case 1:
                    first.Set();
                    releaseFirst.Wait(TestContext.Current.CancellationToken);
                    break;
                case 2:
                    second.Set();
                    releaseSecond.Wait(TestContext.Current.CancellationToken);
                    throw new IOException("Retry delivery.");
            }
        }

        using OwnerOnlyJsonConfigurationProvider provider = new(
            new OwnerOnlyJsonConfigurationSource(path, reloadOnChange: false, onReloadRejected: Observe), path, null);
        provider.Load();
        Write(path, "{");
        Task earlier = Task.Run(provider.Load, TestContext.Current.CancellationToken);
        Task later = Task.CompletedTask;
        try
        {
            await WaitAsync(() => first.IsSet, 3).ConfigureAwait(true);
            Write(path, Rotation("next"));
            provider.Load();
            Write(path, "{");
            later = Task.Run(provider.Load, TestContext.Current.CancellationToken);
            await WaitAsync(() => second.IsSet, 3).ConfigureAwait(true);
            releaseFirst.Set();
            await earlier.ConfigureAwait(true);
        }
        finally
        {
            releaseFirst.Set();
            releaseSecond.Set();
            await Task.WhenAll(earlier, later).ConfigureAwait(true);
        }

        provider.Load();
        provider.Load();
        calls.ShouldBe(3);
    }

    /// <summary>Both live callbacks must permit another thread to complete a reload while delivery is in progress.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WatchedDeliveryAllowsConcurrentReload(bool malformed)
    {
        string path = Path.Combine(Sandbox, "live-delivery.json");
        Write(path, Rotation("first"));
        using CancellationTokenSource signal = new();
        RecordingCredentialProvider files = new("key", path, signal.Token, CancellationToken.None);
        using ManualResetEventSlim entered = new();
        using ManualResetEventSlim release = new();
        using ManualResetEventSlim exited = new();
        void Observe()
        {
            entered.Set();
            release.Wait(TestContext.Current.CancellationToken);
            exited.Set();
        }

        using OwnerOnlyJsonConfigurationProvider provider = new(
            new OwnerOnlyJsonConfigurationSource("key", onReloadRejected: _ => Observe(), recoveryInterval: Timeout.InfiniteTimeSpan),
            path, files);
        provider.Load();
        using IDisposable subscription = provider.GetReloadToken().RegisterChangeCallback(_ => Observe(), null);
        Write(path, malformed ? "{" : Rotation("next"));
        await signal.CancelAsync().ConfigureAwait(true);
        await WaitAsync(() => entered.IsSet, 3).ConfigureAwait(true);
        Task reload = Task.Run(provider.Load, TestContext.Current.CancellationToken);
        try
        {
            await WaitAsync(() => reload.IsCompletedSuccessfully, 2).ConfigureAwait(true);
            (provider.TryGet(Alias, out string? id) && string.Equals(id, malformed ? "first" : "next", StringComparison.Ordinal))
                .ShouldBeTrue("Configuration must be settled before invoking a subscriber.");
        }
        finally
        {
            release.Set();
            await reload.ConfigureAwait(true);
            await WaitAsync(() => exited.IsSet, 3).ConfigureAwait(true);
        }
    }

    /// <summary>Reused validation state stays alive and cleanup failures cannot undo publication.</summary>
    [Fact]
    public void ValidationStateChangesOnlyAfterSuccessfulPublication()
    {
        string path = Path.Combine(Sandbox, "state.json");
        Write(path, Rotation("first"));
        ThrowingCredentialRegistration first = new();
        ThrowingCredentialRegistration next = new();
        int calls = 0;
        using (OwnerOnlyJsonConfigurationProvider provider = new(new OwnerOnlyJsonConfigurationSource(
            path, reloadOnChange: false, validate: (_, _, _) => ++calls < 3 ? first : next), path, null))
        {
            provider.Load();
            Write(path, Rotation("second"));
            provider.Load();
            first.Disposals.ShouldBe(0);
            Write(path, Rotation("third"));
            provider.Load();
            first.Disposals.ShouldBe(1);
            (provider.TryGet(Alias, out string? alias) && string.Equals(alias, "third", StringComparison.Ordinal))
                .ShouldBeTrue("Previous state cleanup prevented publication.");
        }

        next.Disposals.ShouldBe(1);
    }

    /// <summary>Verifies startup delivery, including distinct rejection and notification categories.</summary>
    [Fact]
    public void StartupLoggerFlushesLatestDiagnosticsOnce()
    {
        CredentialReloadLogger pending = new();
        using CredentialTestLogger logger = new();
        pending.Rejected(CredentialFileFailureReason.NotFound);
        pending.Rejected(CredentialFileFailureReason.InvalidFormat);
        pending.NotificationFailed(nameof(InvalidOperationException));
        pending.Attach(logger);
        pending.Attach(logger);
        logger.WarningCount(13302).ShouldBe(1);
        logger.WarningCount(13305).ShouldBe(1);
        logger.FormatAllEntries().Contains("(InvalidFormat)", StringComparison.Ordinal).ShouldBeTrue("Expected latest reason.");
        logger.FormatAllEntries().Contains("(InvalidOperationException)", StringComparison.Ordinal).ShouldBeTrue("Expected subscriber type.");
    }

    /// <summary>A logger failure while draining one category must not block delivery of the other.</summary>
    [Theory]
    [InlineData(13302, 13305)]
    [InlineData(13305, 13302)]
    public void StartupLoggerIsolatesDeliveryFailures(int failed, int delivered)
    {
        CredentialReloadLogger pending = new();
        pending.Rejected(CredentialFileFailureReason.InvalidFormat);
        pending.NotificationFailed(nameof(InvalidOperationException));
        Should.Throw<ArgumentNullException>(() => pending.Attach(null!));
        using CredentialTestLogger broken = new() { ThrowOnEvent = failed };
        pending.Attach(broken);
        broken.WarningCount(delivered).ShouldBe(1);
        using CredentialTestLogger recovered = new();
        pending.Attach(recovered);
        pending.Attach(recovered);
        recovered.WarningCount(failed).ShouldBe(1);
        recovered.WarningCount(delivered).ShouldBe(0);
    }

    /// <summary>Checks the full recovery interval range, including the disabled timer sentinel.</summary>
    [Fact]
    public void RecoveryIntervalsAreBounded()
    {
        foreach (TimeSpan interval in new[] { TimeSpan.Zero, TimeSpan.FromMilliseconds(9), TimeSpan.FromMilliseconds(-2),
            TimeSpan.FromMilliseconds(uint.MaxValue) })
        {
            Should.Throw<UnsafeCredentialFileException>(() => new OwnerOnlyJsonConfigurationSource("file", recoveryInterval: interval))
                .Reason.ShouldBe(CredentialFileFailureReason.InvalidFormat);
        }

        foreach (TimeSpan interval in new[] { Timeout.InfiniteTimeSpan, TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(uint.MaxValue - 1) })
        {
            new OwnerOnlyJsonConfigurationSource("file", recoveryInterval: interval).RecoveryInterval.ShouldBe(interval);
        }
    }

    /// <summary>Checks hidden relative paths and recovery after an explicit missing-file load without polling recovery.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RelativeHiddenFileRecoversWithoutRecoveryTimer(bool polling)
    {
        const string relative = ".hidden-watch";
        string path = Path.Combine(Sandbox, relative);
        Write(path, Rotation("first"));
        using PhysicalFileProvider physical = new(Sandbox) { UsePollingFileWatcher = polling };
        ConcurrentQueue<CredentialFileFailureReason> failures = new();
        using OwnerOnlyJsonConfigurationProvider provider = (OwnerOnlyJsonConfigurationProvider)new OwnerOnlyJsonConfigurationSource(
            relative, onReloadRejected: failures.Enqueue, recoveryInterval: Timeout.InfiniteTimeSpan)
            .Build(new ConfigurationBuilder().SetFileProvider(physical));
        provider.Load();
        string? setting = Environment.GetEnvironmentVariable("DOTNET_USE_POLLING_FILE_WATCHER");
        provider.UsesPolling.ShouldBe(polling || setting == "1" || string.Equals(setting, "true", StringComparison.OrdinalIgnoreCase));
        File.Move(path, Path.Combine(Sandbox, "moved"));
        provider.Load();
        failures.Contains(CredentialFileFailureReason.NotFound).ShouldBeTrue("Expected absence when the file moved.");
        IChangeToken token = provider.GetReloadToken();
        Write(path, Rotation("second"));
        await WaitAsync(() => token.HasChanged, 12).ConfigureAwait(true);
    }

    /// <summary>Observes the physical provider's polling notification with recovery polling disabled.</summary>
    [Fact]
    public async Task AbsolutePathUsesConfiguredPollingEvenForHiddenFiles()
    {
        const string setting = "DOTNET_USE_POLLING_FILE_WATCHER";
        string? previous = Environment.GetEnvironmentVariable(setting);
        try
        {
            Environment.SetEnvironmentVariable(setting, "1");
            string path = Path.Combine(Sandbox, ".keys.json");
            Write(path, Rotation("first"));
            using OwnerOnlyJsonConfigurationProvider provider = (OwnerOnlyJsonConfigurationProvider)new OwnerOnlyJsonConfigurationSource(
                path, recoveryInterval: Timeout.InfiniteTimeSpan).Build(new ConfigurationBuilder());
            provider.Load();
            IChangeToken token = provider.GetReloadToken();
            Write(path, Rotation("second"));
            await WaitAsync(() => token.HasChanged, 12).ConfigureAwait(true);
            (provider.TryGet(Alias, out string? id) && string.Equals(id, "second", StringComparison.Ordinal))
                .ShouldBeTrue("Polling did not publish the rotation.");
        }
        finally
        {
            Environment.SetEnvironmentVariable(setting, previous);
        }
    }

    private static bool IsAlias(IConfiguration config, string alias) => string.Equals(config[Alias], alias, StringComparison.Ordinal);

    private static void Write(string path, string json) =>
        OwnerOnlyCredentialFile.WriteTextAtomic(path, json, cancellationToken: TestContext.Current.CancellationToken);

    private static async Task WaitAsync(Func<bool> condition, int seconds)
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        while (!condition() && elapsed.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            await Task.Delay(25, TestContext.Current.CancellationToken).ConfigureAwait(true);
        }

        condition().ShouldBeTrue("Expected credential reload transition did not occur.");
    }
}
