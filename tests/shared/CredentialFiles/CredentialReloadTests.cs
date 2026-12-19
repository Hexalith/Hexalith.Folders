using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;

using Hexalith.Folders.CredentialFileConfiguration;
using Hexalith.Folders.CredentialFiles;
using Hexalith.Folders.Tests.Shared.AuditLeakage;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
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
        Load(config, rejected: failures.Enqueue, failed: notifications.Enqueue);
        using IDisposable registration = ((IConfiguration)config).GetReloadToken().RegisterChangeCallback(_ => throw new InvalidOperationException(Sandbox), null);
        Directory.Delete(directory, recursive: true);
        await WaitAsync(() => failures.Contains(CredentialFileFailureReason.NotFound), 10).ConfigureAwait(true);
        IsAlias(config, "first").ShouldBeTrue("Missing key directory must preserve prior configuration.");
        Write(path, Rotation("second"));
        await WaitAsync(() => !notifications.IsEmpty, 10).ConfigureAwait(true);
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
    }

    /// <summary>Checks unchanged and reordered data and rejection deduplication.</summary>
    [Fact]
    public async Task ReloadPublishesOnlyDistinctConfigurations()
    {
        string path = Path.Combine(Sandbox, "compare.json");
        Write(path, """{"a":"1","b":"2"}""");
        ConcurrentQueue<CredentialFileFailureReason> failures = new();
        using OwnerOnlyJsonConfigurationProvider provider = (OwnerOnlyJsonConfigurationProvider)new OwnerOnlyJsonConfigurationSource(
            path, onReloadRejected: failures.Enqueue).Build(new ConfigurationBuilder());
        provider.Load();
        int calls = 0;
        using IDisposable subscription = ChangeToken.OnChange(provider.GetReloadToken, () => Interlocked.Increment(ref calls));
        Write(path, """{"b":"2","a":"1"}""");
        provider.Load();
        Write(path, "{");
        provider.Load();
        provider.Load();
        failures.Count.ShouldBe(1);
        calls.ShouldBe(0);
        Write(path, """{"A":"1","b":"2"}""");
        await WaitAsync(() => Volatile.Read(ref calls) == 1, 3).ConfigureAwait(true);
        Write(path, "{");
        provider.Load();
        failures.Count.ShouldBe(2);
        calls.ShouldBe(1);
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
