using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Hexalith.Folders.AdapterCore;
using Hexalith.Folders.Cli.Commands;
using Hexalith.Folders.Cli.Commands.File;
using Hexalith.Folders.Cli.Composition;
using Hexalith.Folders.Cli.Credentials;
using Hexalith.Folders.Cli.Tests.TestSupport;
using Hexalith.Folders.Client.Convenience;
using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Tests.Shared.AuditLeakage;

using Newtonsoft.Json;

using NSubstitute;

using Shouldly;

using Xunit;

using GeneratedFoldersClient = Hexalith.Folders.Client.Generated.Client;

namespace Hexalith.Folders.Cli.Tests;

/// <summary>
/// Asserts that <c>file add</c> routes through the Story 5.1 upload convenience: small content selects the
/// inline transport, and over-boundary content surfaces the content-safe streaming-required outcome (exit 69)
/// without ever leaking file bytes.
/// </summary>
public sealed class FileUploadTransportTests : IDisposable
{
    private const string BaseAddress = "https://folders.test/";
    private const string Token = "synthetic-jwt";

    private readonly string _contentPath = Path.Combine(Path.GetTempPath(), $"hexalith-upload-{Guid.NewGuid():N}.bin");

    [Fact]
    public async Task SmallFileAddSelectsInlineTransport()
    {
        System.IO.File.WriteAllText(_contentPath, "small synthetic authorized content");
        CliTestHarness harness = new();
        CapturingHttpHandler handler = harness.UseRealClient(HttpStatusCode.Accepted, TestData.AcceptedJson());

        int exit = await harness.RunAsync(
            "file", "add", "--expected-file-version", "0", "--expected-lock-fence", "1",
            "--folder-id", "folder_1",
            "--workspace-id", "workspace_1",
            "--operation-id", "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "--file", _contentPath,
            "--path", "docs/readme.md",
            "--display-name", "readme.md",
            "--media-type", "text/plain",
            "--base-address", BaseAddress,
            "--token", Token,
            "--task-id", "task_1",
            "--idempotency-key", "key_1");

        exit.ShouldBe(0);
        handler.RequestBody.ShouldNotBeNull();
        handler.RequestBody!.ShouldContain("PutFileInline");
        handler.RequestBody.ShouldContain("\"pathPolicyClass\":\"metadata_only\"");
        handler.RequestBody.ShouldContain("\"expectedFileVersion\":0"); handler.RequestBody.ShouldContain("\"expectedLockFence\":1");
    }

    [Fact]
    public async Task DisplayTextRemainsOneJsonValueAtTheCommandBoundary()
    {
        System.IO.File.WriteAllBytes(_contentPath, [1]);
        int sent = 0;
        foreach (string value in UntrustedContentSamples.Values)
        {
            CliTestHarness harness = new();
            var handler = harness.UseRealClient(HttpStatusCode.Accepted, TestData.AcceptedJson());
            int exit = await harness.RunAsync("file", "add", "--expected-file-version", "0", "--expected-lock-fence", "1",
                "--folder-id", "folder_1", "--workspace-id", "workspace_1", "--operation-id", "01ARZ3NDEKTSV4RRFFQ69G5FAV",
                "--file", _contentPath, "--path", "docs/item.md", "--display-name", value, "--media-type", "text/plain",
                "--base-address", BaseAddress, "--token", Token, "--task-id", "task_1", "--idempotency-key", "key_1");
            if (exit == FoldersExitCodes.UsageError)
            {
                (handler.Request is null).ShouldBeTrue();
                continue;
            }

            exit.ShouldBe(FoldersExitCodes.Success);
            sent++;
            var path = Newtonsoft.Json.Linq.JObject.Parse(handler.RequestBody!)["pathMetadata"]!;
            (path["displayName"]?.ToString() == value).ShouldBeTrue();
            path["normalizedPath"]?.ToString().ShouldBe("docs/item.md");
        }

        sent.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData("--expected-file-version")]
    [InlineData("--expected-lock-fence")]
    public async Task UploadRequiresObservedStateBeforeOpeningFileOrCallingSdk(string omitted)
    {
        var harness = new CliTestHarness();
        string[] arguments = ["file", "add", "--folder-id", "folder_1", "--workspace-id", "workspace_1", "--operation-id", "operation_0123456789",
            "--file", "/missing/content-sentinel", "--path", "docs/a.md", "--display-name", "a.md", "--media-type", "text/plain",
            omitted == "--expected-lock-fence" ? "--expected-file-version" : "--expected-lock-fence", "1",
            "--base-address", BaseAddress, "--token", Token, "--task-id", "task_1", "--idempotency-key", "key_1"];
        (await harness.RunAsync(arguments)).ShouldNotBe(0);
        harness.ClientFactoryInvoked.ShouldBeFalse();
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task InvalidObservedFenceFailsSafelyBeforeOpeningContent(string fence)
    {
        var harness = new CliTestHarness();
        harness.UseRealClient(HttpStatusCode.Accepted, TestData.AcceptedJson());
        int exit = await harness.RunAsync("file", "add", "--folder-id", "folder_1", "--workspace-id", "workspace_1", "--operation-id", "operation_0123456789",
            "--expected-file-version", "0", "--expected-lock-fence", fence, "--file", "/missing/content-sentinel", "--path", "docs/a.md",
            "--display-name", "a.md", "--media-type", "text/plain", "--base-address", BaseAddress, "--token", Token, "--task-id", "task_1", "--idempotency-key", "key_1");
        exit.ShouldNotBe(0); harness.Console.StdErr.ShouldContain("positive lock fence");
        harness.Console.StdErr.ShouldNotContain("content-sentinel");
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("0")]
    public async Task InvalidPolicyClassUsesStableUsageErrorBeforeSdk(string policyClass)
    {
        System.IO.File.WriteAllText(_contentPath, "small synthetic authorized content");
        CliTestHarness harness = new();
        CapturingHttpHandler handler = harness.UseRealClient(HttpStatusCode.Accepted, TestData.AcceptedJson());

        int exit = await harness.RunAsync(
            "file", "add", "--expected-file-version", "0", "--expected-lock-fence", "1",
            "--folder-id", "folder_1",
            "--workspace-id", "workspace_1",
            "--operation-id", "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "--file", _contentPath,
            "--path", "docs/readme.md",
            "--display-name", "readme.md",
            "--media-type", "text/plain",
            "--path-policy-class", policyClass,
            "--base-address", BaseAddress,
            "--token", Token,
            "--task-id", "task_1",
            "--idempotency-key", "key_1");

        exit.ShouldBe(64);
        handler.Request.ShouldBeNull();
        harness.Console.StdErr.ShouldContain("client_configuration_error");
    }

    [Fact]
    public async Task OverBoundaryFileAddIsContentSafeStreamingOutcome()
    {
        byte[] tooLarge = new byte[FileUpload.InlineTransportBoundaryBytes + 1];
        System.IO.File.WriteAllBytes(_contentPath, tooLarge);
        CliTestHarness harness = new();
        _ = harness.UseRealClient(HttpStatusCode.Accepted, TestData.AcceptedJson());

        int exit = await harness.RunAsync(
            "file", "add", "--expected-file-version", "0", "--expected-lock-fence", "1",
            "--folder-id", "folder_1",
            "--workspace-id", "workspace_1",
            "--operation-id", "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "--file", _contentPath,
            "--path", "docs/big.bin",
            "--display-name", "big.bin",
            "--media-type", "application/octet-stream",
            "--base-address", BaseAddress,
            "--token", Token,
            "--task-id", "task_1",
            "--idempotency-key", "key_1");

        exit.ShouldBe(69);
        harness.Console.StdErr.ShouldContain("input_limit_exceeded");
        harness.Console.StdErr.ShouldContain("d9_inline_limit_exceeded");
        harness.Console.StdErr.ShouldContain("retryable: true");
        harness.Console.StdErr.ShouldContain("clientAction: revise_request");
    }

    [Fact]
    public async Task OverAbsoluteLimitUsesCanonical422WithoutCallingSdk()
    {
        System.IO.File.WriteAllBytes(_contentPath, new byte[FileUpload.MaximumFileBytes + 1]);
        CliTestHarness harness = new();
        CapturingHttpHandler handler = harness.UseRealClient(HttpStatusCode.Accepted, TestData.AcceptedJson());

        int exit = await RunAddAsync(harness, "docs/too-big.bin", "too-big.bin");

        exit.ShouldBe(69);
        handler.Request.ShouldBeNull();
        harness.Console.StdErr.ShouldContain("file_content_limit_exceeded");
        harness.Console.StdErr.ShouldContain("retryable: false");
        harness.Console.StdErr.ShouldContain("clientAction: revise_request");
    }

    [Fact]
    public async Task CallbackWrappedRequestValidationUsesStableUsageError()
    {
        System.IO.File.WriteAllText(_contentPath, "small synthetic authorized content");
        IClient client = Substitute.For<IClient>();
        client.AddFileAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<AddFileRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<AcceptedCommand>(new TargetInvocationException(new JsonSerializationException("synthetic validation"))));
        CliTestHarness harness = new() { Client = client };

        int exit = await RunAddAsync(harness, "docs/readme.md", "readme.md");

        exit.ShouldBe(64);
        harness.Console.StdErr.ShouldContain("client_configuration_error");
        harness.Console.StdErr.ShouldNotContain("synthetic validation");
    }

    [Fact]
    public async Task RemoveRequiresBodyBeforeSdkCall()
    {
        CliTestHarness harness = new();
        CapturingHttpHandler handler = harness.UseRealClient(HttpStatusCode.Accepted, TestData.AcceptedJson());

        int exit = await harness.RunAsync(
            "file", "remove",
            "--folder-id", "folder_1",
            "--workspace-id", "workspace_1",
            "--base-address", BaseAddress,
            "--token", Token,
            "--task-id", "task_1",
            "--idempotency-key", "key_1");

        exit.ShouldBe(64);
        handler.Request.ShouldBeNull();
    }

    [Fact]
    public async Task StalledInputStreamMapsToPreDispatchInputTimeoutWithoutCallingSdk()
    {
        TestCliConsole console = new();
        CapturingHttpHandler handler = new(HttpStatusCode.Accepted, TestData.AcceptedJson());
        using HttpClient httpClient = new(handler) { BaseAddress = new Uri(BaseAddress) };
        IClient client = new GeneratedFoldersClient(httpClient);
        CommandPipeline pipeline = new(new CliDependencies
        {
            Console = console,
            Credentials = new CredentialResolver(_ => Token, "/unused-credential-file"),
            ClientFactory = (_, _) => client,
        });
        GlobalOptions global = new(BaseAddress, Token, "corr_stalled", OutputMode.Json);
        using BlockingReadStream stalled = new();

        int exit = await pipeline.ExecuteMutationAsync(
            global,
            "task_1",
            "key_1",
            allowAutoKey: false,
            async (sdk, sourcing, ct) => await FileCommand.ExecuteUploadAsync(
                sdk,
                SampleDescriptor(),
                stalled,
                sourcing,
                TimeSpan.FromMilliseconds(50),
                ct).ConfigureAwait(false),
            TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        exit.ShouldBe(FoldersExitCodes.InternalError);
        console.StdErr.ShouldContain("\"code\": \"query_timeout\"");
        console.StdErr.ShouldContain("\"retryable\": true");
        console.StdErr.ShouldContain("\"clientAction\": \"revise_request\"");
        handler.Request.ShouldBeNull();
    }

    [Fact]
    public async Task LocalStreamIOExceptionMapsToCliUsageErrorWithoutCallingSdk()
    {
        TestCliConsole console = new();
        CapturingHttpHandler handler = new(HttpStatusCode.Accepted, TestData.AcceptedJson());
        using HttpClient httpClient = new(handler) { BaseAddress = new Uri(BaseAddress) };
        IClient client = new GeneratedFoldersClient(httpClient);
        CommandPipeline pipeline = new(new CliDependencies
        {
            Console = console,
            Credentials = new CredentialResolver(_ => Token, "/unused-credential-file"),
            ClientFactory = (_, _) => client,
        });
        GlobalOptions global = new(BaseAddress, Token, "corr_io_error", OutputMode.Json);
        using FaultingReadStream faulting = new();

        int exit = await pipeline.ExecuteMutationAsync(
            global,
            "task_1",
            "key_1",
            allowAutoKey: false,
            async (sdk, sourcing, ct) => await FileCommand.ExecuteUploadAsync(
                sdk,
                SampleDescriptor(),
                faulting,
                sourcing,
                FileCommand.DefaultReadTimeout,
                ct).ConfigureAwait(false),
            TestContext.Current.CancellationToken);

        exit.ShouldBe(FoldersExitCodes.UsageError);
        console.StdErr.ShouldContain("client_configuration_error");
        console.StdErr.ShouldContain("The --file content could not be read.");
        console.StdErr.ShouldNotContain("[redacted]");
        handler.Request.ShouldBeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostDispatchTimeoutAndIOExceptionWithoutSafeBearerHandlerRemainUnknownProviderOutcome(bool simulateTimeout)
    {
        System.IO.File.WriteAllText(_contentPath, "small synthetic authorized content");
        using FaultingTransportHandler handler = new(simulateTimeout
            ? () => new TaskCanceledException("HTTP timeout after dispatch")
            : () => new IOException("Connection reset after dispatch"));
        using HttpClient httpClient = new(handler) { BaseAddress = new Uri(BaseAddress) };
        CliTestHarness harness = new()
        {
            Client = new GeneratedFoldersClient(httpClient),
        };

        int exit = await RunAddAsync(harness, "docs/readme.md", "readme.md");

        exit.ShouldBe(FoldersExitCodes.UnknownProviderOutcome);
        handler.Calls.ShouldBe(1);
        harness.Console.StdErr.ShouldContain("unknown_provider_outcome");
        harness.Console.StdErr.ShouldContain("retryable: false");
        harness.Console.StdErr.ShouldContain("clientAction: wait_for_reconciliation");
        harness.Console.StdErr.ShouldNotContain("query_timeout");
        harness.Console.StdErr.ShouldNotContain("client_configuration_error");
        harness.Console.StdErr.ShouldNotContain("The --file content could not be read.");
    }

    private static FileUploadDescriptor SampleDescriptor() => new()
    {
        ExpectedFileVersion = 0,
        ExpectedLockFence = 1,
        FolderId = "folder_1",
        WorkspaceId = "workspace_1",
        OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV",
        MediaType = "text/plain",
        FileOperationKind = FileMutationRequestFileOperationKind.Add,
        PathMetadata = new PathMetadata
        {
            NormalizedPath = "docs/readme.md",
            DisplayName = "readme.md",
            PathPolicyClass = PathMetadataPathPolicyClass.Metadata_only,
            UnicodeNormalization = PathMetadataUnicodeNormalization.NFC,
        },
    };

    private async Task<int> RunAddAsync(CliTestHarness harness, string path, string displayName) => await harness.RunAsync(
        "file", "add", "--expected-file-version", "0", "--expected-lock-fence", "1",
        "--folder-id", "folder_1",
        "--workspace-id", "workspace_1",
        "--operation-id", "01ARZ3NDEKTSV4RRFFQ69G5FAV",
        "--file", _contentPath,
        "--path", path,
        "--display-name", displayName,
        "--media-type", "application/octet-stream",
        "--base-address", BaseAddress,
        "--token", Token,
        "--task-id", "task_1",
        "--idempotency-key", "key_1").ConfigureAwait(false);

    public void Dispose()
    {
        if (System.IO.File.Exists(_contentPath))
        {
            System.IO.File.Delete(_contentPath);
        }
    }

    private sealed class BlockingReadStream : Stream
    {
        private readonly TaskCompletionSource<int> _never = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => _never.Task;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => new(_never.Task);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class FaultingReadStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("Simulated stream read failure.");

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => Task.FromException<int>(new IOException("Simulated stream read failure."));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromException<int>(new IOException("Simulated stream read failure."));

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class FaultingTransportHandler(Func<Exception> exceptionFactory) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromException<HttpResponseMessage>(exceptionFactory());
        }
    }
}
