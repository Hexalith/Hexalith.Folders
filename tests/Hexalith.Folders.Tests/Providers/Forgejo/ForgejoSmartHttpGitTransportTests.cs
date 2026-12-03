using System.Net;
using System.Net.Http.Headers;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Providers.Forgejo;
using Hexalith.Folders.Providers.Shared;
using LibGit2Sharp;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Providers.Forgejo;

public sealed class ForgejoSmartHttpGitTransportTests
{

    [Fact]
    public void NativeRuntimeBuildsExactOrderedTreeWithoutChangingUnrelatedPaths()
    {
        string path = CreateRepositoryPath();
        try
        {
            using Repository repository = new(path);
            Blob changedSource = Blob(repository, "old");
            Blob removedSource = Blob(repository, "remove");
            Blob untouchedSource = Blob(repository, "untouched");
            TreeDefinition original = new();
            original.Add("docs/change.txt", changedSource, Mode.NonExecutableFile);
            original.Add("docs/remove.txt", removedSource, Mode.NonExecutableFile);
            original.Add("bin/untouched.sh", untouchedSource, Mode.ExecutableFile);
            Tree originalTree = repository.ObjectDatabase.CreateTree(original);
            Commit parent = Commit(repository, originalTree);
            ProviderGitOperationResolvedTarget target = Target(parent.Id.Sha);
            ProviderResolvedFileChange[] changes =
            [
                new(0, ProviderFileChangeKind.Add, "docs/add.txt", Encoding.UTF8.GetBytes("add"), ProviderFileContentType.RegularFile),
                new(1, ProviderFileChangeKind.Change, "docs/change.txt", Encoding.UTF8.GetBytes("new"), ProviderFileContentType.RegularFile, changedSource.Id.Sha),
                new(2, ProviderFileChangeKind.Remove, "docs/remove.txt", ReadOnlyMemory<byte>.Empty, ProviderFileContentType.RegularFile, removedSource.Id.Sha),
            ];
            ForgejoNativeOperationState state = new(path, CancellationToken.None, TimeSpan.FromMinutes(1), long.MaxValue, long.MaxValue);

            bool created = ForgejoSmartHttpGitTransport.TryCreateTree(
                repository,
                target,
                changes,
                state,
                out Tree? tree,
                out ForgejoApiFailureCondition failure);

            created.ShouldBeTrue();
            failure.ShouldBe(ForgejoApiFailureCondition.None);
            tree.ShouldNotBeNull()["docs/add.txt"].Target.ShouldBeOfType<Blob>().GetContentText().ShouldBe("add");
            tree["docs/change.txt"].Target.ShouldBeOfType<Blob>().GetContentText().ShouldBe("new");
            tree["docs/remove.txt"].ShouldBeNull();
            tree["bin/untouched.sh"].Mode.ShouldBe(Mode.ExecutableFile);
            tree["bin/untouched.sh"].Target.Id.ShouldBe(untouchedSource.Id);
            GlobalSettings.Version.ShouldNotBeNull();
            GlobalSettings.Version.InformationalVersion.ShouldContain("0.32.0+libgit2-5853918");
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Theory]
    [InlineData(100755)]
    [InlineData(120000)]
    public void TouchedExecutableOrSymbolicLinkIsRejected(int rawMode)
    {
        string path = CreateRepositoryPath();
        try
        {
            using Repository repository = new(path);
            Blob source = Blob(repository, "source");
            TreeDefinition original = new();
            original.Add("target", source, rawMode == 100755 ? Mode.ExecutableFile : Mode.SymbolicLink);
            Commit parent = Commit(repository, repository.ObjectDatabase.CreateTree(original));
            ProviderResolvedFileChange[] changes =
            [
                new(0, ProviderFileChangeKind.Change, "target", Encoding.UTF8.GetBytes("replacement"), ProviderFileContentType.RegularFile, source.Id.Sha),
            ];
            ForgejoNativeOperationState state = new(path, CancellationToken.None, TimeSpan.FromMinutes(1), long.MaxValue, long.MaxValue);

            ForgejoSmartHttpGitTransport.TryCreateTree(
                repository,
                Target(parent.Id.Sha),
                changes,
                state,
                out _,
                out _).ShouldBeFalse();
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Theory]
    [InlineData(100644)]
    [InlineData(160000)]
    public void AddBelowBlobOrGitlinkAncestorIsRejected(int rawMode)
    {
        string path = CreateRepositoryPath();
        try
        {
            using Repository repository = new(path);
            TreeDefinition original = new();
            if (rawMode == 100644)
            {
                original.Add("parent", Blob(repository, "source"), Mode.NonExecutableFile);
            }
            else
            {
                Commit gitlink = Commit(repository, repository.ObjectDatabase.CreateTree(new TreeDefinition()));
                original.Add("parent", gitlink.Id, Mode.GitLink);
            }

            Commit parent = Commit(repository, repository.ObjectDatabase.CreateTree(original));
            ProviderResolvedFileChange[] changes =
            [
                new(0, ProviderFileChangeKind.Add, "parent/child.txt", "replacement"u8.ToArray(), ProviderFileContentType.RegularFile),
            ];
            ForgejoNativeOperationState state = new(path, CancellationToken.None, TimeSpan.FromMinutes(1), long.MaxValue, long.MaxValue);

            ForgejoSmartHttpGitTransport.TryCreateTree(
                repository,
                Target(parent.Id.Sha),
                changes,
                state,
                out _,
                out _).ShouldBeFalse();
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public void NativeCallbackFailureIsSticky()
    {
        string path = Path.Combine(Path.GetTempPath(), $"hxf-forgejo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        try
        {
            using CancellationTokenSource cancellation = new();
            ForgejoNativeOperationState state = new(path, cancellation.Token, TimeSpan.FromMinutes(1), 8, long.MaxValue);

            state.Check(9).ShouldBeFalse();
            state.FailureCondition.ShouldBe(ForgejoApiFailureCondition.TransferLimitExceeded);
            cancellation.Cancel();
            state.Check(0).ShouldBeFalse();
            state.FailureCondition.ShouldBe(ForgejoApiFailureCondition.TransferLimitExceeded);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public void NativeCallbackCancellationRecordsObservationCancelled()
    {
        string path = Path.Combine(Path.GetTempPath(), $"hxf-forgejo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        try
        {
            using CancellationTokenSource cancellation = new();
            ForgejoNativeOperationState state = new(path, cancellation.Token, TimeSpan.FromMinutes(1), long.MaxValue, long.MaxValue);
            cancellation.Cancel();

            state.Check(0).ShouldBeFalse();
            state.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ObservationCancelled);
            state.FailureCondition.ShouldNotBe(ForgejoApiFailureCondition.CancellationBeforeDispatch);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task UserCancelledExceptionPreservesTheCallbackSelectedCeilingAsync()
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        AdvertisementHandler handler = new(target);
        using HttpClient httpClient = new(handler);
        ForgejoSmartHttpGitTransport transport = new(
            httpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            new ForgejoAuthorizationHeader("Bearer", "token"),
            testHooks: new ForgejoSmartHttpGitTransportTestHooks
            {
                AllowAmbientConfigurationForTests = true,
                MaximumTransferBytes = 8,
                BeforeFetch = (_, state) =>
                {
                    state.Check(9).ShouldBeFalse();
                    throw new UserCancelledException();
                },
            });

        ForgejoFileMutationResult result = await transport.StageAsync(
            StageRequest(target),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.TransferLimitExceeded);
    }

    [Fact]
    public void TransferAndTemporaryDiskCeilingsFailWhileProgressIsObserved()
    {
        string path = Path.Combine(Path.GetTempPath(), $"hxf-forgejo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        try
        {
            File.WriteAllBytes(Path.Combine(path, "object"), new byte[17]);
            ForgejoNativeOperationState transfer = new(path, CancellationToken.None, TimeSpan.FromMinutes(1), 8, long.MaxValue);
            ForgejoNativeOperationState disk = new(path, CancellationToken.None, TimeSpan.FromMinutes(1), long.MaxValue, 16);

            transfer.Check(9).ShouldBeFalse();
            transfer.FailureCondition.ShouldBe(ForgejoApiFailureCondition.TransferLimitExceeded);
            disk.Check(0).ShouldBeFalse();
            disk.FailureCondition.ShouldBe(ForgejoApiFailureCondition.TemporaryDiskLimitExceeded);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommitCrossingTransportCeilingFailsBeforeDispatchAndCleansExactlyOnceAsync(bool crossDiskCeiling)
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        AdvertisementHandler handler = new(target);
        using HttpClient httpClient = new(handler);
        int cleanupAttempts = 0;
        int dispatches = 0;
        string? temporaryPath = null;
        ForgejoSmartHttpGitTransportTestHooks hooks = new()
        {
            AllowAmbientConfigurationForTests = true,
            MaximumTransferBytes = 8,
            MaximumTemporaryDiskBytes = crossDiskCeiling ? 16 : long.MaxValue,
            BeforeFetch = (path, state) =>
            {
                temporaryPath = path;
                if (crossDiskCeiling)
                {
                    File.WriteAllBytes(Path.Combine(path, "boundary"), new byte[17]);
                    state.Check(0).ShouldBeFalse();
                }
                else
                {
                    state.Check(9).ShouldBeFalse();
                }
            },
            CleanupAttempted = () => Interlocked.Increment(ref cleanupAttempts),
            ReceivePackDispatched = () => Interlocked.Increment(ref dispatches),
        };
        ForgejoSmartHttpGitTransport transport = new(
            httpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            new ForgejoAuthorizationHeader("Bearer", "token"),
            testHooks: hooks);

        ForgejoCommitResult result = await transport.CommitAsync(
            CommitRequest(target),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(
            crossDiskCeiling
                ? ForgejoApiFailureCondition.TemporaryDiskLimitExceeded
                : ForgejoApiFailureCondition.TransferLimitExceeded);
        result.MutationDispatched.ShouldBeFalse();
        dispatches.ShouldBe(0);
        cleanupAttempts.ShouldBe(1);
        temporaryPath.ShouldNotBeNull();
        Directory.Exists(temporaryPath).ShouldBeFalse();
        handler.Requests.Count(static request =>
            request.Method == HttpMethod.Post
            && request.Uri.AbsolutePath.EndsWith("/git-receive-pack", StringComparison.Ordinal)).ShouldBe(0);
    }

    [Fact]
    public async Task CleanupFailureBeforeDispatchReturnsAllowListedFailureWithoutLeakingPathAsync()
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        AdvertisementHandler handler = new(target);
        using HttpClient httpClient = new(handler);
        int cleanupAttempts = 0;
        int dispatches = 0;
        string? temporaryPath = null;
        ForgejoSmartHttpGitTransportTestHooks hooks = new()
        {
            AllowAmbientConfigurationForTests = true,
            MaximumTransferBytes = 8,
            BeforeFetch = (path, state) =>
            {
                temporaryPath = path;
                state.Check(9).ShouldBeFalse();
            },
            CleanupAttempted = () => Interlocked.Increment(ref cleanupAttempts),
            CleanupResult = static _ => false,
            ReceivePackDispatched = () => Interlocked.Increment(ref dispatches),
        };
        ForgejoSmartHttpGitTransport transport = new(
            httpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            new ForgejoAuthorizationHeader("Bearer", "token"),
            testHooks: hooks);

        ForgejoCommitResult result = await transport.CommitAsync(
            CommitRequest(target),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.TemporaryRepositoryCleanupFailed);
        result.ToString().ShouldBe(nameof(ForgejoCommitResult));
        dispatches.ShouldBe(0);
        cleanupAttempts.ShouldBe(1);
        temporaryPath.ShouldNotBeNull();
        Directory.Exists(temporaryPath).ShouldBeFalse();
        handler.Requests.ShouldNotContain(static request =>
            request.Method == HttpMethod.Post
            && request.Uri.AbsolutePath.EndsWith("/git-receive-pack", StringComparison.Ordinal));
        ForgejoFailureMapper.ToProviderOperationFailure(result.FailureCondition).ShouldBe(
            (ProviderFailureCategory.ProviderFailureKnown, "forgejo_temporary_repository_cleanup_failed"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PartialSetupAndUnexpectedExecutionFailuresCleanExactlyOnceAsync(bool failDuringSetup)
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        AdvertisementHandler handler = new(target);
        using HttpClient httpClient = new(handler);
        int cleanupAttempts = 0;
        string? temporaryPath = null;
        ForgejoSmartHttpGitTransport transport = new(
            httpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            new ForgejoAuthorizationHeader("Bearer", "token"),
            testHooks: new ForgejoSmartHttpGitTransportTestHooks
            {
                AllowAmbientConfigurationForTests = true,
                RepositoryOpened = failDuringSetup
                    ? repository =>
                    {
                        temporaryPath = repository.Info.Path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        throw new InvalidOperationException("setup failure");
                    }
                : null,
                BeforeFetch = failDuringSetup
                    ? (path, _) => temporaryPath = path
                    : (path, _) =>
                    {
                        temporaryPath = path;
                        throw new InvalidOperationException("execution failure");
                    },
                CleanupAttempted = () => Interlocked.Increment(ref cleanupAttempts),
            });

        ForgejoFileMutationResult result = await transport.StageAsync(
            StageRequest(target),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ServerUnavailable);
        cleanupAttempts.ShouldBe(1);
        temporaryPath.ShouldNotBeNull();
        Directory.Exists(temporaryPath).ShouldBeFalse();
    }

    [Fact]
    public void EffectiveGlobalXdgOrSystemConfigurationIsRejected()
    {
        string root = Path.Combine(Path.GetTempPath(), $"hxf-forgejo-config-{Guid.NewGuid():N}");
        string repositoryPath = Path.Combine(root, "repository");
        Directory.CreateDirectory(root);
        try
        {
            Repository.Init(repositoryPath, isBare: true);
            string global = Path.Combine(root, "global.config");
            string xdg = Path.Combine(root, "xdg.config");
            string system = Path.Combine(root, "system.config");
            File.WriteAllText(global, "[http]\n\tproxy = https://proxy.invalid\n");
            File.WriteAllText(xdg, string.Empty);
            File.WriteAllText(system, string.Empty);
            using Configuration configuration = Configuration.BuildFrom(repositoryPath, global, xdg, system);

            ForgejoSmartHttpGitTransport.HasForbiddenAmbientConfiguration(configuration).ShouldBeTrue();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StageAndCommitUseTheProductionAmbientConfigurationScannerBeforeFetchAsync(bool commit)
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        AdvertisementHandler handler = new(target);
        using HttpClient httpClient = new(handler);
        string root = Path.Combine(Path.GetTempPath(), $"hxf-forgejo-config-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string global = Path.Combine(root, "global.config");
        string xdg = Path.Combine(root, "xdg.config");
        string system = Path.Combine(root, "system.config");
        File.WriteAllText(global, "[http]\n\tproxy = https://proxy.invalid\n");
        File.WriteAllText(xdg, string.Empty);
        File.WriteAllText(system, string.Empty);
        int configurationSources = 0;
        int fetches = 0;
        int cleanupAttempts = 0;
        ForgejoSmartHttpGitTransport transport = new(
            httpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            new ForgejoAuthorizationHeader("Bearer", "token"),
            testHooks: new ForgejoSmartHttpGitTransportTestHooks
            {
                EffectiveConfigurationFactory = repositoryPath =>
                {
                    Interlocked.Increment(ref configurationSources);
                    return Configuration.BuildFrom(repositoryPath, global, xdg, system);
                },
                BeforeFetch = (_, _) => Interlocked.Increment(ref fetches),
                CleanupAttempted = () => Interlocked.Increment(ref cleanupAttempts),
            });

        try
        {
            if (commit)
            {
                ForgejoCommitResult result = await transport.CommitAsync(
                    CommitRequest(target),
                    TestContext.Current.CancellationToken).ConfigureAwait(true);
                result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.AmbientConfigurationUnsupported);
                result.MutationDispatched.ShouldBeFalse();
            }
            else
            {
                ForgejoFileMutationResult result = await transport.StageAsync(
                    StageRequest(target),
                    TestContext.Current.CancellationToken).ConfigureAwait(true);
                result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.AmbientConfigurationUnsupported);
            }

            configurationSources.ShouldBe(1);
            fetches.ShouldBe(0);
            cleanupAttempts.ShouldBe(1);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreExistingTemporaryPathIsNeverClaimedOrDeletedAsync(bool commit)
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        AdvertisementHandler handler = new(target);
        using HttpClient httpClient = new(handler);
        string path = Path.Combine(Path.GetTempPath(), $"hxf-forgejo-owned-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        string sentinel = Path.Combine(path, "owned-by-someone-else");
        File.WriteAllText(sentinel, "sentinel");
        int cleanupAttempts = 0;
        ForgejoSmartHttpGitTransport transport = new(
            httpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            new ForgejoAuthorizationHeader("Bearer", "token"),
            testHooks: new ForgejoSmartHttpGitTransportTestHooks
            {
                TemporaryRepositoryPathFactory = () => path,
                CleanupAttempted = () => Interlocked.Increment(ref cleanupAttempts),
            });

        try
        {
            if (commit)
            {
                ForgejoCommitResult result = await transport.CommitAsync(
                    CommitRequest(target),
                    TestContext.Current.CancellationToken).ConfigureAwait(true);
                result.IsSuccess.ShouldBeFalse();
                result.MutationDispatched.ShouldBeFalse();
            }
            else
            {
                ForgejoFileMutationResult result = await transport.StageAsync(
                    StageRequest(target),
                    TestContext.Current.CancellationToken).ConfigureAwait(true);
                result.IsSuccess.ShouldBeFalse();
            }

            cleanupAttempts.ShouldBe(0);
            File.ReadAllText(sentinel).ShouldBe("sentinel");
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task StageCreatesTheProductionTemporaryDirectoryWithCurrentUserOnlyProtectionAsync()
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        AdvertisementHandler handler = new(target);
        using HttpClient httpClient = new(handler);
        bool protectionObserved = false;
        string? temporaryPath = null;
        ForgejoSmartHttpGitTransport transport = new(
            httpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            new ForgejoAuthorizationHeader("Bearer", "token"),
            testHooks: new ForgejoSmartHttpGitTransportTestHooks
            {
                AllowAmbientConfigurationForTests = true,
                MaximumTransferBytes = 0,
                BeforeFetch = (path, state) =>
                {
                    temporaryPath = path;
                    if (OperatingSystem.IsWindows())
                    {
                        AssertWindowsDirectoryProtection(path);
                    }
                    else
                    {
                        File.GetUnixFileMode(path).ShouldBe(
                            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    }

                    protectionObserved = true;
                    state.Check(1).ShouldBeFalse();
                },
            });

        ForgejoFileMutationResult result = await transport.StageAsync(
            StageRequest(target),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.TransferLimitExceeded);
        protectionObserved.ShouldBeTrue();
        temporaryPath.ShouldNotBeNull();
        Directory.Exists(temporaryPath).ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeclaredAndStreamedAdvertisementOverflowHaveTheSameClassificationAsync(bool declaredLength)
    {
        byte[] oversized = new byte[(1024 * 1024) + 1];
        HttpContent content = declaredLength
            ? new ByteArrayContent(oversized)
            : new ForgejoUnknownLengthContent(oversized);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/x-git-upload-pack-advertisement");
        using HttpClient httpClient = new(new ForgejoStaticHttpMessageHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = content,
        }));
        ForgejoSmartHttpGitTransport transport = new(
            httpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            new ForgejoAuthorizationHeader("Bearer", "token"));

        ForgejoFileMutationResult result = await transport.StageAsync(
            StageRequest(Target(new string('a', 40))),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ResponseLimitExceeded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TimedOutOrCancelledNativeWorkerRetainsPermitUntilExactlyOnceCleanupAsync(bool cancelCaller)
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        AdvertisementHandler handler = new(target);
        using HttpClient httpClient = AuthorizedHttpClient(handler);
        using ManualResetEventSlim releaseWorker = new(initialState: false);
        TaskCompletionSource workerStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource workerCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int cleanupAttempts = 0;
        int workerStarts = 0;
        string? temporaryPath = null;
        ForgejoSmartHttpGitTransportTestHooks hooks = new()
        {
            AllowAmbientConfigurationForTests = true,
            OperationTimeout = cancelCaller ? TimeSpan.FromSeconds(5) : TimeSpan.FromMilliseconds(250),
            BeforeRepositoryOpen = path =>
            {
                int start = Interlocked.Increment(ref workerStarts);
                if (start == 1)
                {
                    temporaryPath = path;
                    workerStarted.TrySetResult();
                    releaseWorker.Wait();
                }

                throw new InvalidOperationException("controlled worker completion");
            },
            CleanupAttempted = () => Interlocked.Increment(ref cleanupAttempts),
            NativeOperationCompleted = () => workerCompleted.TrySetResult(),
        };
        ForgejoHttpApiClient client = new(
            httpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            transportTestHooks: hooks);
        using CancellationTokenSource callerCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        using CancellationTokenSource secondCallCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);

        ForgejoFileMutationResult? firstResult = null;
        ForgejoFileMutationResult? secondResult = null;
        try
        {
            Task<ForgejoFileMutationResult> firstCall = client.StageFileChangesAsync(
                StageRequest(target),
                cancelCaller ? callerCancellation.Token : TestContext.Current.CancellationToken);
            await workerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
            if (cancelCaller)
            {
                callerCancellation.Cancel();
            }

            firstResult = await firstCall.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
            if (cancelCaller)
            {
                secondCallCancellation.CancelAfter(TimeSpan.FromMilliseconds(150));
            }

            secondResult = await client.StageFileChangesAsync(
                StageRequest(target),
                cancelCaller ? secondCallCancellation.Token : TestContext.Current.CancellationToken).ConfigureAwait(true);

            workerStarts.ShouldBe(1);
            cleanupAttempts.ShouldBe(0);
            temporaryPath.ShouldNotBeNull();
            Directory.Exists(temporaryPath).ShouldBeTrue();
        }
        finally
        {
            releaseWorker.Set();
            await workerCompleted.Task.WaitAsync(
                TimeSpan.FromSeconds(5),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            await client.DisposeAsync().ConfigureAwait(true);
        }

        firstResult.ShouldNotBeNull().FailureCondition.ShouldBe(
            cancelCaller
                ? ForgejoApiFailureCondition.ObservationCancelled
                : ForgejoApiFailureCondition.OperationTimedOut);
        secondResult.ShouldNotBeNull().FailureCondition.ShouldBe(
            cancelCaller
                ? ForgejoApiFailureCondition.CancellationBeforeDispatch
                : ForgejoApiFailureCondition.OperationTimedOut);
        cleanupAttempts.ShouldBe(1);
        Directory.Exists(temporaryPath).ShouldBeFalse();
        client.IsNativeOperationGateDisposed.ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TimedOutOrCancelledCommitWorkerRetainsPermitUntilExactlyOnceCleanupAsync(bool cancelCaller)
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        ForgejoCommitRequest commitRequest = CommitRequest(target) with
        {
            Changes = StageRequest(target).Changes,
        };
        AdvertisementHandler handler = new(target);
        using HttpClient httpClient = AuthorizedHttpClient(handler);
        using ManualResetEventSlim releaseWorker = new(initialState: false);
        TaskCompletionSource workerStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource workerCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int cleanupAttempts = 0;
        int workerStarts = 0;
        string? temporaryPath = null;
        ForgejoSmartHttpGitTransportTestHooks hooks = new()
        {
            AllowAmbientConfigurationForTests = true,
            OperationTimeout = cancelCaller ? TimeSpan.FromSeconds(5) : TimeSpan.FromMilliseconds(250),
            BeforeRepositoryOpen = path =>
            {
                int start = Interlocked.Increment(ref workerStarts);
                if (start == 1)
                {
                    temporaryPath = path;
                    workerStarted.TrySetResult();
                    releaseWorker.Wait();
                }

                throw new InvalidOperationException("controlled worker completion");
            },
            CleanupAttempted = () => Interlocked.Increment(ref cleanupAttempts),
            NativeOperationCompleted = () => workerCompleted.TrySetResult(),
        };
        ForgejoHttpApiClient client = new(
            httpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            transportTestHooks: hooks);
        using CancellationTokenSource callerCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        using CancellationTokenSource secondCallCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);

        ForgejoCommitResult? firstResult = null;
        ForgejoCommitResult? secondResult = null;
        try
        {
            Task<ForgejoCommitResult> firstCall = client.CommitAsync(
                commitRequest,
                cancelCaller ? callerCancellation.Token : TestContext.Current.CancellationToken);
            await workerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
            if (cancelCaller)
            {
                callerCancellation.Cancel();
            }

            firstResult = await firstCall.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
            if (cancelCaller)
            {
                secondCallCancellation.CancelAfter(TimeSpan.FromMilliseconds(150));
            }

            secondResult = await client.CommitAsync(
                commitRequest,
                cancelCaller ? secondCallCancellation.Token : TestContext.Current.CancellationToken).ConfigureAwait(true);

            workerStarts.ShouldBe(1);
            cleanupAttempts.ShouldBe(0);
            temporaryPath.ShouldNotBeNull();
            Directory.Exists(temporaryPath).ShouldBeTrue();
        }
        finally
        {
            releaseWorker.Set();
            await workerCompleted.Task.WaitAsync(
                TimeSpan.FromSeconds(5),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            await client.DisposeAsync().ConfigureAwait(true);
        }

        firstResult.ShouldNotBeNull().FailureCondition.ShouldBe(
            cancelCaller
                ? ForgejoApiFailureCondition.ObservationCancelled
                : ForgejoApiFailureCondition.OperationTimedOut);
        firstResult.MutationDispatched.ShouldBeFalse();
        secondResult.ShouldNotBeNull().FailureCondition.ShouldBe(
            cancelCaller
                ? ForgejoApiFailureCondition.CancellationBeforeDispatch
                : ForgejoApiFailureCondition.OperationTimedOut);
        secondResult.MutationDispatched.ShouldBeFalse();
        cleanupAttempts.ShouldBe(1);
        Directory.Exists(temporaryPath).ShouldBeFalse();
        client.IsNativeOperationGateDisposed.ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndependentClientsRunNativeOperationsConcurrentlyWithoutBlockingEachOtherAsync(bool commit)
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        ForgejoCommitRequest commitRequest = CommitRequest(target) with
        {
            Changes = StageRequest(target).Changes,
        };
        AdvertisementHandler handler = new(target);
        using HttpClient firstHttpClient = AuthorizedHttpClient(handler);
        using HttpClient secondHttpClient = AuthorizedHttpClient(handler);
        using ManualResetEventSlim releaseFirstWorker = new(initialState: false);
        TaskCompletionSource firstWorkerStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource firstWorkerCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource secondWorkerCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int secondWorkerStarts = 0;
        string? firstTemporaryPath = null;
        string? secondTemporaryPath = null;
        ForgejoSmartHttpGitTransportTestHooks firstHooks = new()
        {
            AllowAmbientConfigurationForTests = true,
            OperationTimeout = TimeSpan.FromSeconds(5),
            BeforeRepositoryOpen = path =>
            {
                firstTemporaryPath = path;
                firstWorkerStarted.TrySetResult();
                releaseFirstWorker.Wait();
                throw new InvalidOperationException("controlled first worker completion");
            },
            NativeOperationCompleted = () => firstWorkerCompleted.TrySetResult(),
        };
        ForgejoSmartHttpGitTransportTestHooks secondHooks = new()
        {
            AllowAmbientConfigurationForTests = true,
            OperationTimeout = TimeSpan.FromSeconds(5),
            BeforeRepositoryOpen = path =>
            {
                secondTemporaryPath = path;
                Interlocked.Increment(ref secondWorkerStarts);
                throw new InvalidOperationException("controlled second worker completion");
            },
            NativeOperationCompleted = () => secondWorkerCompleted.TrySetResult(),
        };
        ForgejoHttpApiClient firstClient = new(
            firstHttpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            transportTestHooks: firstHooks);
        ForgejoHttpApiClient secondClient = new(
            secondHttpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            transportTestHooks: secondHooks);

        try
        {
            Task firstCall = commit
                ? firstClient.CommitAsync(commitRequest, TestContext.Current.CancellationToken)
                : firstClient.StageFileChangesAsync(StageRequest(target), TestContext.Current.CancellationToken);
            await firstWorkerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);

            if (commit)
            {
                ForgejoCommitResult secondResult = await secondClient.CommitAsync(
                    commitRequest,
                    TestContext.Current.CancellationToken).ConfigureAwait(true);
                secondResult.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ServerUnavailable);
                secondResult.MutationDispatched.ShouldBeFalse();
            }
            else
            {
                ForgejoFileMutationResult secondResult = await secondClient.StageFileChangesAsync(
                    StageRequest(target),
                    TestContext.Current.CancellationToken).ConfigureAwait(true);
                secondResult.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ServerUnavailable);
            }

            await secondWorkerCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
            secondWorkerStarts.ShouldBe(1);
            firstWorkerCompleted.Task.IsCompleted.ShouldBeFalse();

            releaseFirstWorker.Set();
            await firstCall.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
            await firstWorkerCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
        finally
        {
            releaseFirstWorker.Set();
            await firstClient.DisposeAsync().ConfigureAwait(true);
            await secondClient.DisposeAsync().ConfigureAwait(true);
        }

        firstTemporaryPath.ShouldNotBeNull();
        secondTemporaryPath.ShouldNotBeNull();
        firstTemporaryPath.ShouldNotBe(secondTemporaryPath);
        Directory.Exists(firstTemporaryPath).ShouldBeFalse();
        Directory.Exists(secondTemporaryPath).ShouldBeFalse();
        firstClient.IsNativeOperationGateDisposed.ShouldBeTrue();
        secondClient.IsNativeOperationGateDisposed.ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposeWhileTimedOutNativeWorkerHoldsPermitDefersGateDisposalUntilCleanupAsync(bool commit)
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        ForgejoCommitRequest commitRequest = CommitRequest(target) with
        {
            Changes = StageRequest(target).Changes,
        };
        AdvertisementHandler handler = new(target);
        using HttpClient httpClient = AuthorizedHttpClient(handler);
        using ManualResetEventSlim releaseWorker = new(initialState: false);
        TaskCompletionSource workerStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource workerCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int cleanupAttempts = 0;
        string? temporaryPath = null;
        ForgejoSmartHttpGitTransportTestHooks hooks = new()
        {
            AllowAmbientConfigurationForTests = true,
            OperationTimeout = TimeSpan.FromMilliseconds(250),
            BeforeRepositoryOpen = path =>
            {
                temporaryPath = path;
                workerStarted.TrySetResult();
                releaseWorker.Wait();
                throw new InvalidOperationException("controlled worker completion");
            },
            CleanupAttempted = () => Interlocked.Increment(ref cleanupAttempts),
            NativeOperationCompleted = () => workerCompleted.TrySetResult(),
        };
        ForgejoHttpApiClient client = new(
            httpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            transportTestHooks: hooks);

        try
        {
            if (commit)
            {
                Task<ForgejoCommitResult> call = client.CommitAsync(
                    commitRequest,
                    TestContext.Current.CancellationToken);
                await workerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
                ForgejoCommitResult timedOut = await call.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
                timedOut.FailureCondition.ShouldBe(ForgejoApiFailureCondition.OperationTimedOut);
                timedOut.MutationDispatched.ShouldBeFalse();
            }
            else
            {
                Task<ForgejoFileMutationResult> call = client.StageFileChangesAsync(
                    StageRequest(target),
                    TestContext.Current.CancellationToken);
                await workerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
                ForgejoFileMutationResult timedOut = await call.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
                timedOut.FailureCondition.ShouldBe(ForgejoApiFailureCondition.OperationTimedOut);
            }

            await client.DisposeAsync().ConfigureAwait(true);
            await client.DisposeAsync().ConfigureAwait(true);
            client.IsNativeOperationGateDisposed.ShouldBeFalse();

            if (commit)
            {
                ForgejoCommitResult afterDispose = await client.CommitAsync(
                    commitRequest,
                    TestContext.Current.CancellationToken).ConfigureAwait(true);
                afterDispose.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ServerUnavailable);
                afterDispose.MutationDispatched.ShouldBeFalse();
            }
            else
            {
                ForgejoFileMutationResult afterDispose = await client.StageFileChangesAsync(
                    StageRequest(target),
                    TestContext.Current.CancellationToken).ConfigureAwait(true);
                afterDispose.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ServerUnavailable);
            }
        }
        finally
        {
            releaseWorker.Set();
            await workerCompleted.Task.WaitAsync(
                TimeSpan.FromSeconds(5),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
        }

        cleanupAttempts.ShouldBe(1);
        temporaryPath.ShouldNotBeNull();
        Directory.Exists(temporaryPath).ShouldBeFalse();
        client.IsNativeOperationGateDisposed.ShouldBeTrue();
    }

    [Fact]
    public async Task ConcurrentAcquireAndDisposeNeverGrantsPermitAfterDisposalAndDrainsCleanlyAsync()
    {
        for (int iteration = 0; iteration < 100; iteration++)
        {
            int drainedCount = 0;
            ForgejoNativeOperationGate gate = new(() => Interlocked.Increment(ref drainedCount));
            using ManualResetEventSlim start = new(initialState: false);
            int permitGrantedAfterDispose = 0;
            int disposeCompleted = 0;

            Task[] tasks = new Task[8];
            tasks[0] = Task.Run(() =>
            {
                start.Wait();
                gate.Dispose();
                Volatile.Write(ref disposeCompleted, 1);
            }, TestContext.Current.CancellationToken);

            for (int index = 1; index < tasks.Length; index++)
            {
                tasks[index] = Task.Run(async () =>
                {
                    start.Wait();
                    bool disposedBeforeAttempt = Volatile.Read(ref disposeCompleted) != 0;
                    ForgejoNativeOperationPermit? permit = null;
                    try
                    {
                        permit = await gate.AcquireAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
                        if (disposedBeforeAttempt)
                        {
                            Interlocked.Increment(ref permitGrantedAfterDispose);
                        }

                        gate.IsUnderlyingSemaphoreDisposed.ShouldBeFalse();
                        Volatile.Read(ref drainedCount).ShouldBe(0);
                    }
                    catch (ObjectDisposedException)
                    {
                        // Expected once Dispose() wins the atomic state transition.
                    }
                    finally
                    {
                        permit?.ReleaseByCaller();
                    }
                }, TestContext.Current.CancellationToken);
            }

            start.Set();
            await Task.WhenAll(tasks).ConfigureAwait(true);

            permitGrantedAfterDispose.ShouldBe(0);
            gate.IsUnderlyingSemaphoreDisposed.ShouldBeTrue();
            drainedCount.ShouldBe(1);

            await Should.ThrowAsync<ObjectDisposedException>(
                () => gate.AcquireAsync(TestContext.Current.CancellationToken).AsTask()).ConfigureAwait(true);
            gate.Dispose();
            drainedCount.ShouldBe(1);
        }
    }

    [Fact]
    public async Task DisposeAsyncDefersHttpClientDisposalUntilHeldNativePermitReleasesAsync()
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));

        // Idle disposal must dispose the underlying HttpClient immediately.
        AdvertisementHandler idleHandler = new(target);
        HttpClient idleHttpClient = new(idleHandler, disposeHandler: true);
        idleHttpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "token");
        ForgejoHttpApiClient idleClient = new(
            idleHttpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute));
        await idleClient.DisposeAsync().ConfigureAwait(true);
        idleClient.IsNativeOperationGateDisposed.ShouldBeTrue();
        idleHandler.IsDisposed.ShouldBeTrue();

        // Active permit must defer HttpClient disposal until the worker releases the permit.
        AdvertisementHandler activeHandler = new(target);
        HttpClient activeHttpClient = new(activeHandler, disposeHandler: true);
        activeHttpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "token");
        using ManualResetEventSlim releaseWorker = new(initialState: false);
        TaskCompletionSource workerStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource workerCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ForgejoSmartHttpGitTransportTestHooks hooks = new()
        {
            AllowAmbientConfigurationForTests = true,
            OperationTimeout = TimeSpan.FromMilliseconds(250),
            BeforeRepositoryOpen = _ =>
            {
                workerStarted.TrySetResult();
                releaseWorker.Wait();
                throw new InvalidOperationException("controlled worker completion");
            },
            NativeOperationCompleted = () => workerCompleted.TrySetResult(),
        };
        ForgejoHttpApiClient activeClient = new(
            activeHttpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            transportTestHooks: hooks);

        try
        {
            Task<ForgejoFileMutationResult> call = activeClient.StageFileChangesAsync(
                StageRequest(target),
                TestContext.Current.CancellationToken);
            await workerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
            ForgejoFileMutationResult timedOut = await call.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
            timedOut.FailureCondition.ShouldBe(ForgejoApiFailureCondition.OperationTimedOut);

            await activeClient.DisposeAsync().ConfigureAwait(true);
            await activeClient.DisposeAsync().ConfigureAwait(true);

            activeClient.IsNativeOperationGateDisposed.ShouldBeFalse();
            activeHandler.IsDisposed.ShouldBeFalse();
            using HttpResponseMessage inFlightProbe = await activeHttpClient.GetAsync(
                new Uri("https://forgejo.invalid/api/v1/version", UriKind.Absolute),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            inFlightProbe.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        finally
        {
            releaseWorker.Set();
            await workerCompleted.Task.WaitAsync(
                TimeSpan.FromSeconds(5),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
        }

        activeClient.IsNativeOperationGateDisposed.ShouldBeTrue();
        activeHandler.IsDisposed.ShouldBeTrue();
        await Should.ThrowAsync<ObjectDisposedException>(
            () => activeHttpClient.GetAsync(
                new Uri("https://forgejo.invalid/api/v1/version", UriKind.Absolute),
                TestContext.Current.CancellationToken)).ConfigureAwait(true);
    }

    [Fact]
    public void CallerInterruptionAndReceivePackDispatchAreMutuallyExclusive()
    {
        ForgejoCommitDispatchState interruptedFirst = new();
        interruptedFirst.TryRecordCallerInterruption().ShouldBeTrue();
        interruptedFirst.TryClaimMutationDispatch().ShouldBeFalse();
        interruptedFirst.MutationDispatched.ShouldBeFalse();

        ForgejoCommitDispatchState dispatchedFirst = new();
        dispatchedFirst.TryClaimMutationDispatch().ShouldBeTrue();
        dispatchedFirst.TryRecordCallerInterruption().ShouldBeFalse();
        dispatchedFirst.MutationDispatched.ShouldBeTrue();
    }

    [Theory]
    [InlineData("stale", (int)ForgejoApiFailureCondition.RefHeadConflict)]
    [InlineData("rejected", (int)ForgejoApiFailureCondition.RemoteRejected)]
    [InlineData("unapproved", (int)ForgejoApiFailureCondition.RemoteRejected)]
    [InlineData("cancelled", (int)ForgejoApiFailureCondition.CancellationBeforeDispatch)]
    [InlineData("expired", (int)ForgejoApiFailureCondition.OperationTimedOut)]
    [InlineData("unapproved-expired", (int)ForgejoApiFailureCondition.OperationTimedOut)]
    [InlineData("interrupted", (int)ForgejoApiFailureCondition.CancellationBeforeDispatch)]
    [InlineData("already-denied", (int)ForgejoApiFailureCondition.EndpointDestinationProhibited)]
    [InlineData("allowed", (int)ForgejoApiFailureCondition.None)]
    public void ReceivePackClaimPreservesTypedPreDispatchConditions(string refusal, int expected)
    {
        using CancellationTokenSource cancellation = new();
        string path = Path.Combine(Path.GetTempPath(), $"hxf-forgejo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        try
        {
            TimeSpan deadline = refusal is "expired" or "unapproved-expired" ? TimeSpan.Zero : TimeSpan.FromMinutes(1);
            ForgejoNativeOperationState state = new(path, cancellation.Token, deadline, 32, long.MaxValue);
            ForgejoCommitDispatchState dispatch = new();
            if (refusal == "cancelled")
            {
                cancellation.Cancel();
            }
            else if (refusal == "interrupted")
            {
                dispatch.TryRecordCallerInterruption().ShouldBeTrue();
            }
            else if (refusal == "already-denied")
            {
                _ = state.Fail(ForgejoApiFailureCondition.EndpointDestinationProhibited);
            }

            bool claimed = ForgejoSmartHttpGitTransport.TryClaimReceivePackDispatch(
                refusal is not ("stale" or "rejected" or "unapproved" or "unapproved-expired"),
                refusal == "stale", refusal == "rejected", state, dispatch);
            claimed.ShouldBe(refusal == "allowed");
            dispatch.MutationDispatched.ShouldBe(claimed);
            state.FailureCondition.ShouldBe((ForgejoApiFailureCondition)expected);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task ReceivePackContentClaimsOnlyWhenSerializedAndNeverReplaysTheBody()
    {
        byte[] payload = [1, 2, 3];
        using MemoryStream data = new(payload);
        int claims = 0;
        using ForgejoReceivePackContent content = new(data, () => claims++);
        using MemoryStream first = new();
        using MemoryStream replay = new();
        content.Headers.ContentLength.ShouldBe(payload.Length);
        claims.ShouldBe(0);

        await content.CopyToAsync(first, TestContext.Current.CancellationToken);
        first.ToArray().ShouldBe(payload);
        claims.ShouldBe(1);
        _ = await Should.ThrowAsync<HttpRequestException>(() =>
            content.CopyToAsync(replay, TestContext.Current.CancellationToken));
        claims.ShouldBe(1);
        replay.Length.ShouldBe(0);
    }

    [Fact]
    public async Task ReceivePackContentNeverClaimsOrRetriesAfterCancelledSerialization()
    {
        using MemoryStream data = new([1, 2, 3]);
        int claims = 0;
        using ForgejoReceivePackContent content = new(data, () => claims++);
        _ = await Should.ThrowAsync<OperationCanceledException>(() =>
            content.CopyToAsync(Stream.Null, new CancellationToken(canceled: true)));
        _ = await Should.ThrowAsync<HttpRequestException>(() =>
            content.CopyToAsync(Stream.Null, TestContext.Current.CancellationToken));
        claims.ShouldBe(0);
    }

    [Theory]
    [InlineData("before-open")]
    [InlineData("before-claim")]
    [InlineData("after-claim")]
    [InlineData("advertisement")]
    [InlineData("fetch")]
    public void NativeCancellationDistinguishesUnsentReceivePackFromObservationsAndClaimedWrites(string boundary)
    {
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        ForgejoCommitDispatchState dispatch = new();
        Uri authority = new("https://forgejo.invalid/");
        int calls = 0;
        using HttpClient client = new(new DelegateHttpMessageHandler(async (message, token) =>
        {
            calls++;
            if (boundary == "before-claim")
            {
                caller.Cancel();
            }

            await message.Content!.CopyToAsync(Stream.Null, token).ConfigureAwait(false);
            caller.Cancel();
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException();
        }));
        string path = Path.Combine(Path.GetTempPath(), $"hxf-forgejo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        try
        {
            ForgejoNativeOperationState state = new(path, caller.Token, TimeSpan.FromMinutes(1), 8, long.MaxValue);
            using ForgejoPinnedGitSession session = new(
                client, new Uri(authority, "repo.git"), new ForgejoAuthorizationHeader("Bearer", "synthetic"), Target(new string('a', 40)),
                state, caller.Token, TimeSpan.FromMinutes(1), authority, () => dispatch.TryClaimMutationDispatch().ShouldBeTrue(), dispatch);
            GitSmartSubtransportAction action = boundary switch
            {
                "advertisement" => GitSmartSubtransportAction.ReceivePackList,
                "fetch" => GitSmartSubtransportAction.UploadPack,
                _ => GitSmartSubtransportAction.ReceivePack,
            };
            ForgejoPinnedGitStream stream = new(new ForgejoPinnedGitSubtransport(), session, action);
            if (action == GitSmartSubtransportAction.ReceivePack)
            {
                using MemoryStream payload = new([1, 2, 3]);
                stream.Write(payload, 3).ShouldBe(0);
            }

            if (boundary is "before-open" or "advertisement" or "fetch")
            {
                caller.Cancel();
            }

            stream.Read(Stream.Null, 8, out long read).ShouldBe(-1);
            read.ShouldBe(0);
            bool beforeDispatch = boundary is "before-open" or "before-claim";
            ForgejoApiFailureCondition expected = beforeDispatch
                ? ForgejoApiFailureCondition.CancellationBeforeDispatch
                : ForgejoApiFailureCondition.ObservationCancelled;
            state.FailureCondition.ShouldBe(expected);
            dispatch.CallerCancellationCondition.ShouldBe(expected);
            dispatch.MutationDispatched.ShouldBe(boundary == "after-claim");
            calls.ShouldBe(boundary is "before-claim" or "after-claim" ? 1 : 0);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NativePackFailedOpenPreservesTheConditionAndNeverSendsAgain(bool destinationDenied)
    {
        Uri authorized = new("https://forgejo.invalid/base/");
        Uri remote = new(authorized, "test/repo.git");
        int calls = 0;
        int claims = 0;
        using MemoryStream responseBody = new([0, 1, 2]);
        using HttpClient client = new(new DelegateHttpMessageHandler(async (message, token) =>
        {
            calls++;
            message.Options.TryGetValue(ProviderDestinationHttpHandler.RequestOrigin, out Uri? stamped).ShouldBeTrue();
            stamped.ShouldBe(authorized);
            if (destinationDenied)
            {
                throw new HttpRequestException("wrapped", new ProviderDestinationProhibitedException());
            }

            await message.Content!.CopyToAsync(Stream.Null, token).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.TemporaryRedirect) { Content = new StreamContent(responseBody) };
        }));
        string path = Path.Combine(Path.GetTempPath(), $"hxf-forgejo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        try
        {
            ForgejoPinnedGitSubtransport subtransport = new();
            CancellationToken token = TestContext.Current.CancellationToken;
            ForgejoNativeOperationState state = new(path, token, TimeSpan.FromMinutes(1), 8, long.MaxValue);
            using ForgejoPinnedGitSession session = new(
                client, remote, new ForgejoAuthorizationHeader("Bearer", "synthetic"), Target(new string('a', 40)), state,
                token, TimeSpan.FromMinutes(1), authorized, () => claims++);
            ForgejoPinnedGitStream stream = new(subtransport, session, GitSmartSubtransportAction.ReceivePack);
            using MemoryStream upload = new([1, 2, 3]);
            stream.Write(upload, 3).ShouldBe(0);

            stream.Read(Stream.Null, 8, out long first).ShouldBe(-1);
            stream.Read(Stream.Null, 8, out long next).ShouldBe(-1);
            first.ShouldBe(0);
            next.ShouldBe(0);
            calls.ShouldBe(1);
            claims.ShouldBe(destinationDenied ? 0 : 1);
            state.FailureCondition.ShouldBe(destinationDenied
                ? ForgejoApiFailureCondition.EndpointDestinationProhibited
                : ForgejoApiFailureCondition.RedirectCrossOrigin);
            responseBody.CanRead.ShouldBe(destinationDenied);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Theory]
    [InlineData("upload-bound", (int)ForgejoApiFailureCondition.TransferLimitExceeded)]
    [InlineData("download-bound", (int)ForgejoApiFailureCondition.TransferLimitExceeded)]
    [InlineData("disk-bound", (int)ForgejoApiFailureCondition.TemporaryDiskLimitExceeded)]
    [InlineData("negative-read", (int)ForgejoApiFailureCondition.SmartHttpUnsupported)]
    [InlineData("unknown-action", (int)ForgejoApiFailureCondition.SmartHttpUnsupported)]
    public void NativePackBoundsBothDirectionsAndRejectsUnsupportedCallbacks(string scenario, int expected)
    {
        Uri origin = new("https://forgejo.invalid/");
        int calls = 0;
        using HttpClient client = new(new DelegateHttpMessageHandler((_, _) =>
        {
            calls++;
            HttpContent payload = new ForgejoUnknownLengthContent([0, 1, 2, 3, 4]);
            payload.Headers.ContentType = new MediaTypeHeaderValue("application/x-git-upload-pack-result");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = payload });
        }));
        string path = Path.Combine(Path.GetTempPath(), $"hxf-forgejo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        try
        {
            ForgejoPinnedGitSubtransport subtransport = new();
            CancellationToken token = TestContext.Current.CancellationToken;
            ForgejoNativeOperationState state = new(path, token, TimeSpan.FromMinutes(1), 4, 4);
            using ForgejoPinnedGitSession session = new(client, new Uri(origin, "repo.git"), new ForgejoAuthorizationHeader("Bearer", "synthetic"),
                Target(new string('a', 40)), state, token, TimeSpan.FromMinutes(1), origin);
            GitSmartSubtransportAction action = scenario == "unknown-action"
                ? (GitSmartSubtransportAction)int.MaxValue
                : GitSmartSubtransportAction.UploadPack;
            ForgejoPinnedGitStream stream = new(subtransport, session, action);
            if (scenario == "upload-bound")
            {
                using MemoryStream source = new(new byte[32]);
                stream.Write(source, 2).ShouldBe(0);
                source.Position.ShouldBe(2);
                stream.Write(source, 3).ShouldBe(-1);
                source.Position.ShouldBe(2);
            }
            else if (scenario is "download-bound" or "disk-bound")
            {
                stream.Read(Stream.Null, 2, out long admitted).ShouldBe(0);
                admitted.ShouldBe(2);
                if (scenario == "disk-bound")
                {
                    File.WriteAllBytes(Path.Combine(path, "synthetic.bin"), new byte[5]);
                }

                stream.Read(Stream.Null, 8, out long refused).ShouldBe(-1);
                refused.ShouldBe(0);
            }
            else
            {
                stream.Read(Stream.Null, scenario == "negative-read" ? -1 : 8, out long refused).ShouldBe(-1);
                refused.ShouldBe(0);
            }

            state.FailureCondition.ShouldBe((ForgejoApiFailureCondition)expected);
            calls.ShouldBe(scenario is "download-bound" or "disk-bound" ? 1 : 0);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public void ReceiveAdvertisementRequiresSha1ExpectedHeadAndReportStatus()
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        byte[] valid = Advertisement("git-receive-pack", target.ExpectedHeadSha, target.FullRef, "report-status delete-refs object-format=sha1");
        byte[] noReportStatus = Advertisement("git-receive-pack", target.ExpectedHeadSha, target.FullRef, "delete-refs");
        byte[] sha256 = Advertisement("git-receive-pack", new string('b', 64), target.FullRef, "report-status object-format=sha256");

        ForgejoSmartHttpGitTransport.TryValidateAdvertisement(valid, "git-receive-pack", target, true, out _).ShouldBeTrue();
        ForgejoSmartHttpGitTransport.TryValidateAdvertisement(noReportStatus, "git-receive-pack", target, true, out _).ShouldBeFalse();
        ForgejoSmartHttpGitTransport.TryValidateAdvertisement(sha256, "git-receive-pack", target, true, out ForgejoApiFailureCondition failure).ShouldBeFalse();
        failure.ShouldBe(ForgejoApiFailureCondition.ObjectFormatUnsupported);
    }

    [Fact]
    public void AdvertisementRequiresServiceFlushAndCapabilitiesOnTheFirstAdvertisedRef()
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        string serviceLine = "# service=git-receive-pack\n";
        string targetLine = $"{target.ExpectedHeadSha} {target.FullRef}\0report-status object-format=sha1\n";
        byte[] missingServiceFlush = Encoding.UTF8.GetBytes(
            $"{serviceLine.Length + 4:x4}{serviceLine}{targetLine.Length + 4:x4}{targetLine}0000");
        string firstLine = $"{target.ExpectedHeadSha} refs/heads/other\0delete-refs object-format=sha1\n";
        string laterTargetLine = $"{target.ExpectedHeadSha} {target.FullRef}\0report-status\n";
        byte[] laterRefCapability = Encoding.UTF8.GetBytes(
            $"{serviceLine.Length + 4:x4}{serviceLine}0000{firstLine.Length + 4:x4}{firstLine}{laterTargetLine.Length + 4:x4}{laterTargetLine}0000");

        ForgejoSmartHttpGitTransport.TryValidateAdvertisement(
            missingServiceFlush,
            "git-receive-pack",
            target,
            requireReportStatus: true,
            out _).ShouldBeFalse();
        ForgejoSmartHttpGitTransport.TryValidateAdvertisement(
            laterRefCapability,
            "git-receive-pack",
            target,
            requireReportStatus: true,
            out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeFetchRateLimitPreservesBoundedRetryAfterBeforeDispatch(bool commit)
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        Uri authority = new("https://forgejo.invalid/");
        int calls = 0;
        using HttpClient httpClient = new(new DelegateHttpMessageHandler((request, _) =>
        {
            int call = ++calls;
            request.Options.TryGetValue(ProviderDestinationHttpHandler.RequestOrigin, out Uri? stamped).ShouldBeTrue();
            stamped.ShouldBe(authority);
            if (call > (commit ? 2 : 1))
            {
                HttpResponseMessage limited = new(HttpStatusCode.TooManyRequests);
                limited.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromDays(2));
                return Task.FromResult(limited);
            }

            string service = request.RequestUri!.Query.Contains("git-receive-pack", StringComparison.Ordinal)
                ? "git-receive-pack"
                : "git-upload-pack";
            ByteArrayContent content = new(Advertisement(service, target.ExpectedHeadSha, target.FullRef,
                service == "git-receive-pack" ? "report-status object-format=sha1" : "object-format=sha1"));
            content.Headers.ContentType = new MediaTypeHeaderValue($"application/x-{service}-advertisement");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }));
        ForgejoSmartHttpGitTransport transport = new(
            httpClient,
            authority,
            new ForgejoAuthorizationHeader("Bearer", "token"),
            testHooks: new ForgejoSmartHttpGitTransportTestHooks { AllowAmbientConfigurationForTests = true });
        CancellationToken token = TestContext.Current.CancellationToken;

        if (commit)
        {
            ForgejoCommitResult result = await transport.CommitAsync(CommitRequest(target), token);
            result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.RateLimit);
            result.RetryAfter.ShouldBe(TimeSpan.FromDays(1));
            result.MutationDispatched.ShouldBeFalse();
        }
        else
        {
            ForgejoFileMutationResult result = await transport.StageAsync(StageRequest(target), token);
            result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.RateLimit);
            result.RetryAfter.ShouldBe(TimeSpan.FromDays(1));
        }

        calls.ShouldBe(commit ? 3 : 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreDispatchCancellationReturnsCancellationBeforeDispatchWithoutHttpAccessAsync(bool commit)
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        AdvertisementHandler handler = new(target);
        using HttpClient httpClient = new(handler);
        ForgejoSmartHttpGitTransport transport = new(
            httpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            new ForgejoAuthorizationHeader("Bearer", "token"));
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();

        ForgejoApiFailureCondition condition;
        if (commit)
        {
            ForgejoCommitResult result = await transport.CommitAsync(
                CommitRequest(target),
                cancelled.Token).ConfigureAwait(true);
            result.IsSuccess.ShouldBeFalse();
            result.MutationDispatched.ShouldBeFalse();
            condition = result.FailureCondition;
        }
        else
        {
            ForgejoFileMutationResult result = await transport.StageAsync(
                StageRequest(target),
                cancelled.Token).ConfigureAwait(true);
            result.IsSuccess.ShouldBeFalse();
            condition = result.FailureCondition;
        }

        condition.ShouldBe(ForgejoApiFailureCondition.CancellationBeforeDispatch);
        handler.Requests.ShouldBeEmpty();
        (ProviderFailureCategory Category, string ReasonCode) mapped =
            ForgejoFailureMapper.ToProviderOperationFailure(condition);
        mapped.ShouldBe((ProviderFailureCategory.ProviderFailureKnown, "forgejo_operation_cancelled_before_dispatch"));
        mapped.Category.IsRetryableByDefault().ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationAfterAdvertisementBytesAreReadIsClassifiedAsObservationCancelledAsync(bool commit)
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        using CancellationTokenSource callerCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        byte[] prefix = Encoding.UTF8.GetBytes("001e# service=git-upload-pack\n");
        HttpResponseMessage response = new(HttpStatusCode.OK)
        {
            Content = new PartialAdvertisementHttpContent(
                prefix,
                () =>
                {
                    callerCancellation.Cancel();
                    return new OperationCanceledException("cancelled after reading advertisement bytes", callerCancellation.Token);
                }),
        };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-git-upload-pack-advertisement");
        using HttpClient httpClient = new(new ForgejoStaticHttpMessageHandler(response));
        ForgejoSmartHttpGitTransport transport = new(
            httpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            new ForgejoAuthorizationHeader("Bearer", "token"));

        ForgejoApiFailureCondition condition;
        if (commit)
        {
            ForgejoCommitResult result = await transport.CommitAsync(
                CommitRequest(target),
                callerCancellation.Token).ConfigureAwait(true);
            result.IsSuccess.ShouldBeFalse();
            result.MutationDispatched.ShouldBeFalse();
            condition = result.FailureCondition;
        }
        else
        {
            ForgejoFileMutationResult result = await transport.StageAsync(
                StageRequest(target),
                callerCancellation.Token).ConfigureAwait(true);
            result.IsSuccess.ShouldBeFalse();
            condition = result.FailureCondition;
        }

        condition.ShouldBe(ForgejoApiFailureCondition.ObservationCancelled);
        condition.ShouldNotBe(ForgejoApiFailureCondition.CancellationBeforeDispatch);
        (ProviderFailureCategory Category, string ReasonCode) mapped =
            ForgejoFailureMapper.ToProviderOperationFailure(condition);
        mapped.ShouldBe((ProviderFailureCategory.ProviderFailureKnown, "forgejo_observation_cancelled"));
        mapped.Category.IsRetryableByDefault().ShouldBeFalse();
    }

    [Fact]
    public async Task CommitCancellationDuringReceiveAdvertisementAfterUploadBytesReadIsObservationCancelledAsync()
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        using CancellationTokenSource callerCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        byte[] uploadAdvertisement = Advertisement("git-upload-pack", target.ExpectedHeadSha, target.FullRef, "object-format=sha1");
        int requestCount = 0;
        using HttpClient httpClient = new(new DelegateHttpMessageHandler((request, _) =>
        {
            requestCount++;
            if (requestCount == 1)
            {
                ByteArrayContent content = new(uploadAdvertisement);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/x-git-upload-pack-advertisement");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = content,
                    RequestMessage = request,
                });
            }

            callerCancellation.Cancel();
            throw new OperationCanceledException("cancelled during receive-pack advertisement", callerCancellation.Token);
        }));
        ForgejoSmartHttpGitTransport transport = new(
            httpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            new ForgejoAuthorizationHeader("Bearer", "token"));

        ForgejoCommitResult result = await transport.CommitAsync(
            CommitRequest(target),
            callerCancellation.Token).ConfigureAwait(true);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ObservationCancelled);
        result.FailureCondition.ShouldNotBe(ForgejoApiFailureCondition.CancellationBeforeDispatch);
        result.MutationDispatched.ShouldBeFalse();
        requestCount.ShouldBe(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdvertisementReadTimeoutWithoutCallerCancellationRemainsOperationTimedOutAsync(bool commit)
    {
        ProviderGitOperationResolvedTarget target = Target(new string('a', 40));
        byte[] prefix = Encoding.UTF8.GetBytes("001e# service=git-upload-pack\n");
        HttpResponseMessage response = new(HttpStatusCode.OK)
        {
            Content = new PartialAdvertisementHttpContent(
                prefix,
                static () => new TaskCanceledException("simulated transport read timeout")),
        };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-git-upload-pack-advertisement");
        using HttpClient httpClient = new(new ForgejoStaticHttpMessageHandler(response));
        ForgejoSmartHttpGitTransport transport = new(
            httpClient,
            new Uri("https://forgejo.invalid/", UriKind.Absolute),
            new ForgejoAuthorizationHeader("Bearer", "token"));

        ForgejoApiFailureCondition condition;
        if (commit)
        {
            ForgejoCommitResult result = await transport.CommitAsync(
                CommitRequest(target),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            result.IsSuccess.ShouldBeFalse();
            result.MutationDispatched.ShouldBeFalse();
            condition = result.FailureCondition;
        }
        else
        {
            ForgejoFileMutationResult result = await transport.StageAsync(
                StageRequest(target),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            result.IsSuccess.ShouldBeFalse();
            condition = result.FailureCondition;
        }

        condition.ShouldBe(ForgejoApiFailureCondition.OperationTimedOut);
        (ProviderFailureCategory Category, string ReasonCode) mapped =
            ForgejoFailureMapper.ToProviderOperationFailure(condition);
        mapped.ShouldBe((ProviderFailureCategory.ProviderTransientFailure, "forgejo_operation_timed_out"));
        mapped.Category.IsRetryableByDefault().ShouldBeTrue();
    }

    private static byte[] Advertisement(string service, string objectId, string fullRef, string capabilities)
    {
        string serviceLine = $"# service={service}\n";
        string refLine = $"{objectId} {fullRef}\0{capabilities}\n";
        return Encoding.UTF8.GetBytes($"{serviceLine.Length + 4:x4}{serviceLine}0000{refLine.Length + 4:x4}{refLine}0000");
    }

    [SupportedOSPlatform("windows")]
    private static void AssertWindowsDirectoryProtection(string path)
    {
        DirectorySecurity security = new DirectoryInfo(path).GetAccessControl(
            AccessControlSections.Access | AccessControlSections.Owner);
        SecurityIdentifier current = WindowsIdentity.GetCurrent().User.ShouldNotBeNull();
        security.AreAccessRulesProtected.ShouldBeTrue();
        security.GetOwner(typeof(SecurityIdentifier)).ShouldBe(current);
        security.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ShouldAllBe(rule => rule.IdentityReference == current);
    }

    private static Blob Blob(Repository repository, string content)
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(content), writable: false);
        return repository.ObjectDatabase.CreateBlob(stream);
    }

    private static Commit Commit(Repository repository, Tree tree)
    {
        Signature signature = new("Test", "test@localhost.invalid", DateTimeOffset.UnixEpoch);
        return repository.ObjectDatabase.CreateCommit(signature, signature, "base", tree, [], prettifyMessage: false);
    }

    private static string CreateRepositoryPath()
    {
        string path = Path.Combine(Path.GetTempPath(), $"hxf-forgejo-test-{Guid.NewGuid():N}");
        Repository.Init(path, isBare: true);
        return path;
    }

    private static ProviderGitOperationResolvedTarget Target(string expectedHead)
        => new("owner", "repository", "heads/main", expectedHead);

    private static ForgejoCommitRequest CommitRequest(ProviderGitOperationResolvedTarget target)
        => new(
            target,
            [],
            new string('b', 40),
            "commit",
            "16.0.3",
            static _ => ValueTask.FromResult(ForgejoReservationValidationStatus.Valid),
            static _ => ValueTask.FromResult(true));

    private static ForgejoFileMutationRequest StageRequest(ProviderGitOperationResolvedTarget target)
        => new(
            target,
            [new ProviderResolvedFileChange(0, ProviderFileChangeKind.Add, "file.txt", new byte[] { 1 }, ProviderFileContentType.RegularFile)],
            "16.0.3",
            static _ => ValueTask.FromResult(ForgejoReservationValidationStatus.Valid));

    private static HttpClient AuthorizedHttpClient(HttpMessageHandler handler)
    {
        HttpClient client = new(handler, disposeHandler: false);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "token");
        return client;
    }

    private sealed class AdvertisementHandler(ProviderGitOperationResolvedTarget target) : HttpMessageHandler
    {
        private int _disposed;

        public List<(HttpMethod Method, Uri Uri)> Requests { get; } = [];

        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        protected override void Dispose(bool disposing)
        {
            Volatile.Write(ref _disposed, 1);
            base.Dispose(disposing);
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Uri uri = request.RequestUri.ShouldNotBeNull();
            Requests.Add((request.Method, uri));
            if (uri.AbsolutePath.EndsWith("/api/v1/version", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"version\":\"16.0.3\"}", Encoding.UTF8, "application/json"),
                    RequestMessage = request,
                });
            }

            string service = uri.Query.Contains("git-receive-pack", StringComparison.Ordinal)
                ? "git-receive-pack"
                : "git-upload-pack";
            byte[] advertisement = Advertisement(
                service,
                target.ExpectedHeadSha,
                target.FullRef,
                service == "git-receive-pack" ? "report-status object-format=sha1" : "object-format=sha1");
            ByteArrayContent content = new(advertisement);
            content.Headers.ContentType = new MediaTypeHeaderValue($"application/x-{service}-advertisement");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = content,
                RequestMessage = request,
            });
        }
    }

    private sealed class DelegateHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => responder(request, cancellationToken);
    }

    private sealed class PartialAdvertisementHttpContent(
        byte[] prefix,
        Func<Exception> failureFactory) : HttpContent
    {
        protected override Task<Stream> CreateContentReadStreamAsync()
            => Task.FromResult<Stream>(new PartialReadFailingStream(prefix, failureFactory));

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => throw new NotSupportedException();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        private sealed class PartialReadFailingStream(
            byte[] prefix,
            Func<Exception> failureFactory) : Stream
        {
            private bool _prefixRead;

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Flush()
            {
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (!_prefixRead)
                {
                    _prefixRead = true;
                    int bytesToCopy = Math.Min(count, prefix.Length);
                    Buffer.BlockCopy(prefix, 0, buffer, offset, bytesToCopy);
                    return bytesToCopy;
                }

                throw failureFactory();
            }

            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                if (!_prefixRead)
                {
                    _prefixRead = true;
                    int bytesToCopy = Math.Min(buffer.Length, prefix.Length);
                    prefix.AsSpan(0, bytesToCopy).CopyTo(buffer.Span);
                    return ValueTask.FromResult(bytesToCopy);
                }

                return ValueTask.FromException<int>(failureFactory());
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
