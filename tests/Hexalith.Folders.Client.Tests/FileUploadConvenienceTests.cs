using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Hexalith.Folders.Client.Convenience;
using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Client.Serialization;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Shouldly;

using Xunit;

using GeneratedFoldersClient = Hexalith.Folders.Client.Generated.Client;

namespace Hexalith.Folders.Client.Tests;

public sealed class FileUploadConvenienceTests
{
    // The only top-level members declared by the Contract Spine FileMutationRequest schema.
    private static readonly HashSet<string> AllowedRequestFields = new(StringComparer.Ordinal)
    {
        "requestSchemaVersion",
        "operationId",
        "pathMetadata",
        "contentHashReference",
        "fileOperationKind",
        "transportOperation",
        "byteLength",
        "inlineContent",
        "streamDescriptor",
        "ownerFileId",
        "expectedFileVersion",
        "expectedLockFence",
    };

    private static readonly HashSet<string> AllowedInlineFields = new(StringComparer.Ordinal)
    {
        "mediaType",
        "contentBytes",
        "contentMediaType",
    };

    private static PathMetadata SamplePath() => new()
    {
        NormalizedPath = "docs/readme.md",
        DisplayName = "readme.md",
        PathPolicyClass = PathMetadataPathPolicyClass.Metadata_only,
        UnicodeNormalization = PathMetadataUnicodeNormalization.NFC,
    };

    [Theory]
    [InlineData("operation")]
    [InlineData("hash")]
    [InlineData("media")]
    public void ConstructedMutationWithTrailingLfShouldFailWireSerialization(string field)
    {
        FileMutationRequest request = FileUpload.BuildInlineFileMutation(
            Encoding.UTF8.GetBytes("synthetic"), "text/plain", SamplePath(),
            "01ARZ3NDEKTSV4RRFFQ69G5FAV", expectedFileVersion: 0, expectedLockFence: 1);
        if (field == "operation") request.OperationId += "\n";
        else if (field == "hash") request.ContentHashReference += "\n";
        else request.InlineContent!.MediaType += "\n";

        System.Reflection.TargetInvocationException exception = Should.Throw<System.Reflection.TargetInvocationException>(
            () => JsonConvert.SerializeObject(request));
        exception.InnerException.ShouldBeOfType<JsonSerializationException>();
    }

    [Theory]
    [InlineData("operationId")]
    [InlineData("contentHashReference")]
    [InlineData("mediaType")]
    public void MutationWireValuesWithTrailingLfShouldFailDeserialization(string field)
    {
        FileMutationRequest request = FileUpload.BuildInlineFileMutation(
            Encoding.UTF8.GetBytes("synthetic"), "text/plain", SamplePath(),
            "01ARZ3NDEKTSV4RRFFQ69G5FAV", expectedFileVersion: 0, expectedLockFence: 1);
        JObject json = JObject.Parse(JsonConvert.SerializeObject(request));
        JObject target = field == "mediaType" ? (JObject)json["inlineContent"]! : json;
        target[field] = target[field]!.Value<string>() + "\n";

        _ = Should.Throw<JsonSerializationException>(() => JsonConvert.DeserializeObject<FileMutationRequest>(json.ToString()));
    }

    [Fact]
    public void BuildInlineSelectsInlineTransportAtOrBelowBoundary()
    {
        byte[] content = Encoding.UTF8.GetBytes("synthetic authorized request body");

        FileMutationRequest request = FileUpload.BuildInlineFileMutation(
            content,
            "text/plain",
            SamplePath(),
            "01ARZ3NDEKTSV4RRFFQ69G5FAV", expectedFileVersion: 0, expectedLockFence: 1);

        request.TransportOperation.ShouldBe(FileMutationRequestTransportOperation.PutFileInline);
        request.FileOperationKind.ShouldBe(FileMutationRequestFileOperationKind.Add);
        request.ByteLength.ShouldBe(content.Length);
        request.RequestSchemaVersion.ShouldBe("v2");

        PutFileInline inline = request.InlineContent.ShouldNotBeNull();
        Convert.FromBase64String(inline.ContentBytes).ShouldBe(content);
        inline.MediaType.ShouldBe("text/plain");
    }

    [Fact]
    public void BuildInlineAcceptsExactBoundary()
    {
        byte[] content = new byte[FileUpload.InlineTransportBoundaryBytes];

        FileMutationRequest request = FileUpload.BuildInlineFileMutation(content, "application/octet-stream", SamplePath(), "01ARZ3NDEKTSV4RRFFQ69G5FAV", expectedFileVersion: 0, expectedLockFence: 1);

        request.TransportOperation.ShouldBe(FileMutationRequestTransportOperation.PutFileInline);
        request.ByteLength.ShouldBe(FileUpload.InlineTransportBoundaryBytes);
    }

    [Fact]
    public void BuildInlineRejectsContentOverBoundaryWithStreamingSignal()
    {
        byte[] content = new byte[FileUpload.InlineTransportBoundaryBytes + 1];

        _ = Should.Throw<FileUploadStreamingRequiredException>(
            () => FileUpload.BuildInlineFileMutation(content, "application/octet-stream", SamplePath(), "01ARZ3NDEKTSV4RRFFQ69G5FAV", expectedFileVersion: 0, expectedLockFence: 1));
    }

    [Fact]
    public void BuildInlineDerivesContentHashReferenceFromContent()
    {
        byte[] content = Encoding.UTF8.GetBytes("synthetic authorized request body");

        FileMutationRequest request = FileUpload.BuildInlineFileMutation(content, "text/plain", SamplePath(), "01ARZ3NDEKTSV4RRFFQ69G5FAV", expectedFileVersion: 0, expectedLockFence: 1);

        request.ContentHashReference.ShouldNotBeNull();
        request.ContentHashReference.ShouldStartWith("hashref_");
        // hashref_ + 64 lowercase hex characters.
        request.ContentHashReference.Length.ShouldBe("hashref_".Length + 64);
        System.Text.RegularExpressions.Regex.IsMatch(request.ContentHashReference, "^hashref_[A-Za-z0-9]{32,96}$").ShouldBeTrue();
    }

    [Fact]
    public void BuildInlineRequiresExplicitContentHashReferenceToMatch()
    {
        byte[] content = Encoding.UTF8.GetBytes("synthetic");
        string explicitReference = "hashref_" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant();

        FileMutationRequest request = FileUpload.BuildInlineFileMutation(
            content, "text/plain", SamplePath(), "01ARZ3NDEKTSV4RRFFQ69G5FAV", contentHashReference: explicitReference, expectedFileVersion: 0, expectedLockFence: 1);

        request.ContentHashReference.ShouldBe(explicitReference);

        _ = Should.Throw<ArgumentException>(() => FileUpload.BuildInlineFileMutation(
            content,
            "text/plain",
            SamplePath(),
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            contentHashReference: " ", expectedFileVersion: 0, expectedLockFence: 1));
        _ = Should.Throw<ArgumentException>(() => FileUpload.BuildInlineFileMutation(
            content,
            "text/plain",
            SamplePath(),
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            contentHashReference: "hashref_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", expectedFileVersion: 0, expectedLockFence: 1));
    }

    [Fact]
    public void BuildInlineAbsoluteLimitWinsBeforeStreamingRouting()
    {
        byte[] content = new byte[FileUpload.MaximumFileBytes + 1];

        _ = Should.Throw<ArgumentOutOfRangeException>(() => FileUpload.BuildInlineFileMutation(
            content,
            "application/octet-stream",
            SamplePath(),
            "01ARZ3NDEKTSV4RRFFQ69G5FAV", expectedFileVersion: 0, expectedLockFence: 1));
    }

    [Fact]
    public void DescriptorOnlyStreamingHelpersAreUnsupported()
    {
        FileStreamStagingEvidence evidence = new()
        {
            StagingReference = "staging_01HZY7Z6N7J4Q2X8Y9V0STG001",
            ObservedContentHashReference = "hashref_01HZY7Z6N7J4Q2X8Y9V0CHG002ABCDEF",
            ObservedLength = FileUpload.InlineTransportBoundaryBytes + 1,
        };
        CapturingHandler handler = new(HttpStatusCode.Accepted, AcceptedJson(false));
        IClient client = NewClient(handler);
        Should.Throw<NotSupportedException>(() => FileUpload.BuildStreamedFileMutation(evidence, "text/plain", SamplePath(), "operation"))
            .Message.ShouldContain(nameof(WorkspaceFileStreamUploadExtensions.UploadWorkspaceFileAsync));
        Should.Throw<NotSupportedException>(() => client.UploadStreamedFileAsync(InlineDescriptor(), evidence, "key", "correlation", "task"));
        handler.Request.ShouldBeNull();
    }

    [Fact]
    public void BuildRejectsRemoveOperationKind()
    {
        byte[] content = Encoding.UTF8.GetBytes("synthetic");

        _ = Should.Throw<ArgumentOutOfRangeException>(
            () => FileUpload.BuildInlineFileMutation(content, "text/plain", SamplePath(), "01ARZ3NDEKTSV4RRFFQ69G5FAV", (FileMutationRequestFileOperationKind)2, expectedFileVersion: 0, expectedLockFence: 1));
    }

    [Fact]
    public void InlineRequestSetsNoFieldOutsideTheContractSpine()
    {
        byte[] content = Encoding.UTF8.GetBytes("synthetic authorized request body");

        FileMutationRequest request = FileUpload.BuildInlineFileMutation(
            content, "text/plain", SamplePath(), "01ARZ3NDEKTSV4RRFFQ69G5FAV", contentMediaType: "text/markdown", expectedFileVersion: 0, expectedLockFence: 1);

        JObject json = JObject.Parse(JsonConvert.SerializeObject(request));
        json.Properties().Select(p => p.Name).ShouldBeSubsetOf(AllowedRequestFields);
        json.ContainsKey("streamDescriptor").ShouldBeFalse();

        JObject inline = (JObject)json["inlineContent"]!;
        inline.Properties().Select(p => p.Name).ShouldBeSubsetOf(AllowedInlineFields);
    }

    [Fact]
    public void ComputeIdempotencyKeyMatchesGeneratedHashAndDistinguishesPayloads()
    {
        byte[] content = Encoding.UTF8.GetBytes("synthetic authorized request body");
        const string workspaceId = "workspace_01HZY7Z6N7J4Q2X8Y9V0WKS001";
        const string taskId = "task_01HZY7Z6N7J4Q2X8Y9V0TSK001";

        FileMutationRequest request = FileUpload.BuildInlineFileMutation(content, "text/plain", SamplePath(), "01ARZ3NDEKTSV4RRFFQ69G5FAV", expectedFileVersion: 0, expectedLockFence: 1);

        // The convenience never reimplements canonicalization: it returns exactly the generated hash.
        FileUpload.ComputeIdempotencyKey(request, workspaceId, taskId)
            .ShouldBe(request.ComputeIdempotencyHash(workspaceId, taskId));

        // Equivalent payload + same path => same key (replay path).
        FileMutationRequest equivalent = FileUpload.BuildInlineFileMutation(content, "text/plain", SamplePath(), "01ARZ3NDEKTSV4RRFFQ69G5FAV", expectedFileVersion: 0, expectedLockFence: 1);
        FileUpload.ComputeIdempotencyKey(equivalent, workspaceId, taskId)
            .ShouldBe(FileUpload.ComputeIdempotencyKey(request, workspaceId, taskId));

        // Different content => different content-hash reference => different key (conflict path).
        FileMutationRequest differing = FileUpload.BuildInlineFileMutation(
            Encoding.UTF8.GetBytes("a different synthetic body"), "text/plain", SamplePath(), "01ARZ3NDEKTSV4RRFFQ69G5FAV", expectedFileVersion: 0, expectedLockFence: 1);
        FileUpload.ComputeIdempotencyKey(differing, workspaceId, taskId)
            .ShouldNotBe(FileUpload.ComputeIdempotencyKey(request, workspaceId, taskId));
    }

    [Fact]
    public void FileMutationHashChangesWithVersionFenceAndExplicitOwner()
    {
        const string workspace = "workspace_01HZY7Z6N7J4Q2X8Y9V0WKS001";
        const string task = "task_01HZY7Z6N7J4Q2X8Y9V0TSK001";
        var request = FileUpload.BuildInlineFileMutation("content"u8.ToArray(), "text/plain", SamplePath(), "operation_0123456789",
            FileMutationRequestFileOperationKind.Change, expectedFileVersion: 1, expectedLockFence: 2);
        string Hash() => FileUpload.ComputeIdempotencyKey(request, workspace, task);
        string original = Hash();
        request.ExpectedFileVersion = 2;
        Hash().ShouldNotBe(original);
        request.ExpectedFileVersion = 1;
        request.ExpectedLockFence = 3;
        Hash().ShouldNotBe(original);
        request.ExpectedLockFence = 2;
        request.OwnerFileId = "file_0123456789abcdef";
        Hash().ShouldNotBe(original);
        request.FileOperationKind = FileMutationRequestFileOperationKind.Add;
        string add = Hash();
        request.OwnerFileId = null!;
        Hash().ShouldBe(add);
    }

    [Fact]
    public void LockLeaseRoundTripOmitsTheAbsentFenceAndPreservesAnObservedFence()
    {
        const string legacy = """
            {"lockId":"lock_0123456789abcdef","leaseStatus":"active","acquiredAt":"2026-05-27T12:00:00Z","effectiveAt":"2026-05-27T12:00:00Z","expiresAt":"2026-05-27T13:00:00Z"}
            """;
        var lease = JsonConvert.DeserializeObject<LockLeaseMetadata>(legacy).ShouldNotBeNull();
        JObject.Parse(JsonConvert.SerializeObject(lease)).ContainsKey("lockFence").ShouldBeFalse();
        lease.LockFence = 27;
        JObject.Parse(JsonConvert.SerializeObject(lease)).Value<long>("lockFence").ShouldBe(27);
    }

    [Fact]
    public async Task UploadFileAsyncAddsFileWithHeaderTripleAndInlineBody()
    {
        CapturingHandler handler = new(HttpStatusCode.Accepted, AcceptedJson(idempotentReplay: false));
        IClient client = NewClient(handler);

        byte[] content = Encoding.UTF8.GetBytes("synthetic authorized request body");
        FileUploadDescriptor descriptor = new()
        {
            ExpectedFileVersion = 0,
            ExpectedLockFence = 1,
            FolderId = "folder_01HZY7Z6N7J4Q2X8Y9V0FLD001",
            WorkspaceId = "workspace_01HZY7Z6N7J4Q2X8Y9V0WKS001",
            OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            PathMetadata = SamplePath(),
            MediaType = "text/plain",
        };

        AcceptedCommand result = await client.UploadFileAsync(
            descriptor, content, "idem_01HZY7Z6N7J4Q2X8Y9V0IDK001", "corr_01HZY7Z6N7J4Q2X8Y9V0COR001", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001", TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.Status.ShouldBe(AcceptedCommandStatus.Accepted);

        handler.Request.ShouldNotBeNull();
        handler.Request!.RequestUri!.AbsolutePath.ShouldEndWith("/files/add");
        handler.Request.Headers.GetValues("Idempotency-Key").Single().ShouldBe("idem_01HZY7Z6N7J4Q2X8Y9V0IDK001");
        handler.Request.Headers.GetValues("X-Correlation-Id").Single().ShouldBe("corr_01HZY7Z6N7J4Q2X8Y9V0COR001");
        handler.Request.Headers.GetValues("X-Hexalith-Task-Id").Single().ShouldBe("task_01HZY7Z6N7J4Q2X8Y9V0TSK001");

        JObject body = JObject.Parse(handler.RequestBody!);
        body["transportOperation"]!.Value<string>().ShouldBe("PutFileInline");
        body["byteLength"]!.Value<int>().ShouldBe(content.Length);
        body["expectedFileVersion"]!.Value<long>().ShouldBe(0);
        body["expectedLockFence"]!.Value<long>().ShouldBe(1);
        body["inlineContent"]!["contentBytes"].ShouldNotBeNull();
        body.Properties().Select(p => p.Name).ShouldBeSubsetOf(AllowedRequestFields);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UploadFileAsyncChangeRoutesToChangeFile(bool fromStream)
    {
        CapturingHandler handler = new(HttpStatusCode.Accepted, AcceptedJson(idempotentReplay: false));
        IClient client = NewClient(handler);

        byte[] content = Encoding.UTF8.GetBytes("synthetic");
        FileUploadDescriptor descriptor = new()
        {
            ExpectedFileVersion = 0,
            ExpectedLockFence = 1,
            FolderId = "folder_01HZY7Z6N7J4Q2X8Y9V0FLD001",
            WorkspaceId = "workspace_01HZY7Z6N7J4Q2X8Y9V0WKS001",
            OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            PathMetadata = SamplePath(),
            MediaType = "text/plain",
            FileOperationKind = FileMutationRequestFileOperationKind.Change,
            OwnerFileId = "file_01HZY7Z6N7J4Q2X8Y9V0FIL001",
        };

        using MemoryStream stream = new(content);
        Task<AcceptedCommand> upload = fromStream ? client.UploadFileAsync(descriptor, stream, "key", "correlation", "task", TestContext.Current.CancellationToken)
            : client.UploadFileAsync(descriptor, content, "idem_01HZY7Z6N7J4Q2X8Y9V0IDK001", "corr_01HZY7Z6N7J4Q2X8Y9V0COR001", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001", TestContext.Current.CancellationToken);
        await upload.ConfigureAwait(true);

        JObject.Parse(handler.RequestBody!).Value<string>("ownerFileId").ShouldBe(descriptor.OwnerFileId);
        handler.Request!.RequestUri!.AbsolutePath.ShouldEndWith("/files/change");
    }

    [Fact]
    public async Task UploadFileAsyncSurfacesReplayFromAcceptedCommand()
    {
        CapturingHandler handler = new(HttpStatusCode.Accepted, AcceptedJson(idempotentReplay: true));
        IClient client = NewClient(handler);

        AcceptedCommand result = await client.UploadFileAsync(
            InlineDescriptor(), Encoding.UTF8.GetBytes("synthetic"), "idem_01HZY7Z6N7J4Q2X8Y9V0IDK001", "corr_01HZY7Z6N7J4Q2X8Y9V0COR001", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001", TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.IdempotentReplay.ShouldBeTrue();
    }

    [Fact]
    public async Task UploadFileAsyncSurfacesIdempotencyConflictAsTypedProblem()
    {
        const string conflictJson = """
            {"type":"about:blank","title":"Conflict","status":409,"category":"idempotency_conflict","code":"idempotency_conflict","message":"Synthetic conflict.","correlationId":"corr_01HZY7Z6N7J4Q2X8Y9V0COR001","retryable":false,"clientAction":"revise_request","details":{"visibility":"metadata_only"}}
            """;
        CapturingHandler handler = new(HttpStatusCode.Conflict, conflictJson);
        IClient client = NewClient(handler);

        HexalithFoldersApiException<ProblemDetails> exception = await Should.ThrowAsync<HexalithFoldersApiException<ProblemDetails>>(
            () => client.UploadFileAsync(InlineDescriptor(), Encoding.UTF8.GetBytes("synthetic"), "idem_01HZY7Z6N7J4Q2X8Y9V0IDK001", "corr_01HZY7Z6N7J4Q2X8Y9V0COR001", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001", TestContext.Current.CancellationToken)).ConfigureAwait(true);

        exception.StatusCode.ShouldBe(409);
        CanonicalErrorCodeProjection.WireValue(exception.Result.Code).ShouldBe("idempotency_conflict");
    }

    [Fact]
    public async Task UploadFileAsyncTranslatesServer413IntoStreamingRequired()
    {
        const string payloadTooLargeJson = """
            {"type":"about:blank","title":"Inline payload too large","status":413,"category":"input_limit_exceeded","code":"d9_inline_limit_exceeded","message":"The inline payload exceeds the configured D-9 boundary.","correlationId":"corr_01HZY7Z6N7J4Q2X8Y9V0COR001","retryable":true,"clientAction":"revise_request","details":{"visibility":"metadata_only"}}
            """;
        CapturingHandler handler = new(HttpStatusCode.RequestEntityTooLarge, payloadTooLargeJson, streamingRetry: true);
        IClient client = NewClient(handler);

        _ = await Should.ThrowAsync<FileUploadStreamingRequiredException>(
            () => client.UploadFileAsync(InlineDescriptor(), Encoding.UTF8.GetBytes("synthetic"), "idem_01HZY7Z6N7J4Q2X8Y9V0IDK001", "corr_01HZY7Z6N7J4Q2X8Y9V0COR001", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001", TestContext.Current.CancellationToken)).ConfigureAwait(true);
    }

    [Fact]
    public async Task UploadFileAsyncDoesNotTranslateExact413WithoutRetryTransportEvidence()
    {
        const string payloadTooLargeJson = """
            {"type":"about:blank","title":"Inline payload too large","status":413,"category":"input_limit_exceeded","code":"d9_inline_limit_exceeded","message":"The inline payload exceeds the configured D-9 boundary.","correlationId":"corr_01HZY7Z6N7J4Q2X8Y9V0COR001","retryable":true,"clientAction":"revise_request","details":{"visibility":"metadata_only"}}
            """;
        CapturingHandler handler = new(HttpStatusCode.RequestEntityTooLarge, payloadTooLargeJson);
        IClient client = NewClient(handler);

        _ = await Should.ThrowAsync<HexalithFoldersApiException<ProblemDetails>>(
            () => client.UploadFileAsync(InlineDescriptor(), Encoding.UTF8.GetBytes("synthetic"), "idem_01HZY7Z6N7J4Q2X8Y9V0IDK001", "corr_01HZY7Z6N7J4Q2X8Y9V0COR001", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001", TestContext.Current.CancellationToken)).ConfigureAwait(true);
    }

    [Fact]
    public async Task UploadFileAsyncRecognizesRetryTransportHeaderCaseInsensitively()
    {
        const string payloadTooLargeJson = """
            {"type":"about:blank","title":"Inline payload too large","status":413,"category":"input_limit_exceeded","code":"d9_inline_limit_exceeded","message":"The inline payload exceeds the configured D-9 boundary.","correlationId":"corr_01HZY7Z6N7J4Q2X8Y9V0COR001","retryable":true,"clientAction":"revise_request","details":{"visibility":"metadata_only"}}
            """;
        CapturingHandler handler = new(HttpStatusCode.RequestEntityTooLarge, payloadTooLargeJson, streamingRetry: true, lowercaseRetryHeader: true);
        IClient client = NewClient(handler);

        _ = await Should.ThrowAsync<FileUploadStreamingRequiredException>(
            () => client.UploadFileAsync(InlineDescriptor(), Encoding.UTF8.GetBytes("synthetic"), "idem_01HZY7Z6N7J4Q2X8Y9V0IDK001", "corr_01HZY7Z6N7J4Q2X8Y9V0COR001", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001", TestContext.Current.CancellationToken)).ConfigureAwait(true);
    }

    [Fact]
    public async Task UploadFileAsyncFromStreamRejectsOverBoundaryWithoutCallingServer()
    {
        CapturingHandler handler = new(HttpStatusCode.Accepted, AcceptedJson(idempotentReplay: false));
        IClient client = NewClient(handler);

        using MemoryStream content = new(new byte[FileUpload.InlineTransportBoundaryBytes + 1]);

        _ = await Should.ThrowAsync<FileUploadStreamingRequiredException>(
            () => client.UploadFileAsync(InlineDescriptor(), content, "idem_01HZY7Z6N7J4Q2X8Y9V0IDK001", "corr_01HZY7Z6N7J4Q2X8Y9V0COR001", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001", TestContext.Current.CancellationToken)).ConfigureAwait(true);

        handler.Request.ShouldBeNull();
    }

    [Fact]
    public void BuildInlineSetsContentMediaTypeAndSupportsChangeKind()
    {
        byte[] content = Encoding.UTF8.GetBytes("synthetic authorized request body");

        FileMutationRequest request = FileUpload.BuildInlineFileMutation(
            content,
            "text/plain",
            SamplePath(),
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            FileMutationRequestFileOperationKind.Change,
            contentMediaType: "text/markdown", expectedFileVersion: 0, expectedLockFence: 1);

        request.FileOperationKind.ShouldBe(FileMutationRequestFileOperationKind.Change);
        PutFileInline inline = request.InlineContent.ShouldNotBeNull();
        inline.ContentMediaType.ShouldBe("text/markdown");
    }

    [Fact]
    public void BuildInlineAcceptsEmptyContentAtZeroLength()
    {
        FileMutationRequest request = FileUpload.BuildInlineFileMutation(
            ReadOnlyMemory<byte>.Empty, "text/plain", SamplePath(), "01ARZ3NDEKTSV4RRFFQ69G5FAV", expectedFileVersion: 0, expectedLockFence: 1);

        request.TransportOperation.ShouldBe(FileMutationRequestTransportOperation.PutFileInline);
        request.ByteLength.ShouldBe(0);
        PutFileInline inline = request.InlineContent.ShouldNotBeNull();
        inline.ContentBytes.ShouldBe(string.Empty);
    }

    [Fact]
    public void ComputeIdempotencyKeyValidatesArguments()
    {
        FileMutationRequest request = FileUpload.BuildInlineFileMutation(
            Encoding.UTF8.GetBytes("synthetic"), "text/plain", SamplePath(), "01ARZ3NDEKTSV4RRFFQ69G5FAV", expectedFileVersion: 0, expectedLockFence: 1);

        _ = Should.Throw<ArgumentNullException>(() => FileUpload.ComputeIdempotencyKey(null!, "workspace_01HZY7Z6N7J4Q2X8Y9V0WKS001", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001"));
        _ = Should.Throw<ArgumentException>(() => FileUpload.ComputeIdempotencyKey(request, "  ", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001"));
        _ = Should.Throw<ArgumentException>(() => FileUpload.ComputeIdempotencyKey(request, "workspace_01HZY7Z6N7J4Q2X8Y9V0WKS001", "  "));
    }

    [Fact]
    public async Task UploadFileAsyncFromStreamUploadsInlineWhenAtOrBelowBoundary()
    {
        CapturingHandler handler = new(HttpStatusCode.Accepted, AcceptedJson(idempotentReplay: false));
        IClient client = NewClient(handler);

        byte[] payload = Encoding.UTF8.GetBytes("synthetic authorized request body from a stream");
        using MemoryStream content = new(payload);

        AcceptedCommand result = await client.UploadFileAsync(
            InlineDescriptor(), content, "idem_01HZY7Z6N7J4Q2X8Y9V0IDK001", "corr_01HZY7Z6N7J4Q2X8Y9V0COR001", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001", TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.Status.ShouldBe(AcceptedCommandStatus.Accepted);

        JObject body = JObject.Parse(handler.RequestBody!);
        body["transportOperation"]!.Value<string>().ShouldBe("PutFileInline");
        body["byteLength"]!.Value<int>().ShouldBe(payload.Length);
        Convert.FromBase64String(body["inlineContent"]!["contentBytes"]!.Value<string>()!).ShouldBe(payload);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(FileUpload.InlineTransportBoundaryBytes)]
    [InlineData(FileUpload.InlineTransportBoundaryBytes + 1)]
    [InlineData(FileUpload.MaximumFileBytes - 2048)]
    public async Task WorkspaceStreamUploadSendsExactBytesAndObservationsOnChange(int length)
    {
        CapturingHandler handler = new(HttpStatusCode.Accepted, AcceptedJson(false));
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://folders.example/") };
        FileUploadDescriptor descriptor = InlineDescriptor() with
        {
            FileOperationKind = FileMutationRequestFileOperationKind.Change,
            OwnerFileId = "file_01HZY7Z6N7J4Q2X8Y9V0FIL001",
            ExpectedFileVersion = 4,
            ExpectedLockFence = 6,
            ContentMediaType = "text/markdown",
        };
        byte[] bytes = Enumerable.Repeat((byte)0xe7, length).ToArray();
        using MemoryStream content = new(bytes);
        using var response = await client.UploadWorkspaceFileAsync(descriptor, content, "key", "correlation", "task", TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        handler.Request!.Method.ShouldBe(HttpMethod.Put);
        handler.Request.RequestUri!.AbsolutePath.ShouldEndWith("/files/change");
        var body = JObject.Parse(handler.RequestBody!);
        body.Value<string>("ownerFileId").ShouldBe(descriptor.OwnerFileId);
        body.Value<long>("expectedFileVersion").ShouldBe(4);
        body.Value<long>("expectedLockFence").ShouldBe(6);
        body.Value<string>("contentHashReference").ShouldBe(FileUpload.ComputeContentHashReference(bytes));
        body.Properties().Select(p => p.Name).ShouldBeSubsetOf(AllowedRequestFields);
        if (length <= FileUpload.InlineTransportBoundaryBytes)
        {
            body["inlineContent"]!["contentMediaType"]!.Value<string>().ShouldBe("text/markdown");
            Convert.FromBase64String(body["inlineContent"]!["contentBytes"]!.Value<string>()!).ShouldBe(bytes);
            return;
        }
        handler.PartNames.ShouldBe(["metadata", "content"]);
        handler.MultipartBytes.ShouldBe(bytes);
        body["streamDescriptor"]!.Value<int>("declaredLength").ShouldBe(length);
        ((JObject)body["streamDescriptor"]!).ContainsKey("stagingReference").ShouldBeFalse();
    }

    [Fact]
    public async Task WorkspaceStreamUploadRejectsOverMaximumWithoutSending()
    {
        CapturingHandler handler = new(HttpStatusCode.Accepted, AcceptedJson(false));
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://folders.example/") };
        using MemoryStream content = new(new byte[FileUpload.MaximumFileBytes + 1]);
        await Should.ThrowAsync<FileContentLimitExceededException>(() => client.UploadWorkspaceFileAsync(
            InlineDescriptor(), content, "key", "correlation", "task", TestContext.Current.CancellationToken));
        handler.Request.ShouldBeNull();
    }

    [Fact]
    public async Task UploadFileAsyncDoesNotTranslateNon413ServerErrors()
    {
        const string serverErrorJson = """
            {"type":"about:blank","title":"Internal Server Error","status":500,"category":"infrastructure_error","code":"internal_error","message":"Synthetic.","correlationId":"corr_01HZY7Z6N7J4Q2X8Y9V0COR001","retryable":true}
            """;
        CapturingHandler handler = new(HttpStatusCode.InternalServerError, serverErrorJson);
        IClient client = NewClient(handler);

        // A non-413 failure must propagate as the generated API exception, never the 413-only streaming signal.
        _ = await Should.ThrowAsync<HexalithFoldersApiException>(
            () => client.UploadFileAsync(InlineDescriptor(), Encoding.UTF8.GetBytes("synthetic"), "idem_01HZY7Z6N7J4Q2X8Y9V0IDK001", "corr_01HZY7Z6N7J4Q2X8Y9V0COR001", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001", TestContext.Current.CancellationToken)).ConfigureAwait(true);
    }

    [Fact]
    public async Task UploadFileAsync413TranslationPreservesOriginatingApiException()
    {
        const string payloadTooLargeJson = """
            {"type":"about:blank","title":"Inline payload too large","status":413,"category":"input_limit_exceeded","code":"d9_inline_limit_exceeded","message":"The inline payload exceeds the configured D-9 boundary.","correlationId":"corr_01HZY7Z6N7J4Q2X8Y9V0COR001","retryable":true,"clientAction":"revise_request","details":{"visibility":"metadata_only"}}
            """;
        CapturingHandler handler = new(HttpStatusCode.RequestEntityTooLarge, payloadTooLargeJson, streamingRetry: true);
        IClient client = NewClient(handler);

        FileUploadStreamingRequiredException exception = await Should.ThrowAsync<FileUploadStreamingRequiredException>(
            () => client.UploadFileAsync(InlineDescriptor(), Encoding.UTF8.GetBytes("synthetic"), "idem_01HZY7Z6N7J4Q2X8Y9V0IDK001", "corr_01HZY7Z6N7J4Q2X8Y9V0COR001", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001", TestContext.Current.CancellationToken)).ConfigureAwait(true);

        // The streaming signal wraps the underlying 413 so diagnostics retain the cause without leaking limits.
        HexalithFoldersApiException inner = exception.InnerException.ShouldBeAssignableTo<HexalithFoldersApiException>()!;
        inner.StatusCode.ShouldBe(413);
        exception.Message.ShouldNotContain(FileUpload.InlineTransportBoundaryBytes.ToString());
    }

    [Theory]
    [InlineData("", "corr_01HZY7Z6N7J4Q2X8Y9V0COR001", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001")]
    [InlineData("idem_01HZY7Z6N7J4Q2X8Y9V0IDK001", "   ", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001")]
    [InlineData("idem_01HZY7Z6N7J4Q2X8Y9V0IDK001", "corr_01HZY7Z6N7J4Q2X8Y9V0COR001", "")]
    public async Task UploadFileAsyncRejectsBlankHeaderTripleWithoutCallingServer(string idempotencyKey, string correlationId, string taskId)
    {
        CapturingHandler handler = new(HttpStatusCode.Accepted, AcceptedJson(idempotentReplay: false));
        IClient client = NewClient(handler);

        _ = await Should.ThrowAsync<ArgumentException>(
            () => client.UploadFileAsync(InlineDescriptor(), Encoding.UTF8.GetBytes("synthetic"), idempotencyKey, correlationId, taskId, TestContext.Current.CancellationToken)).ConfigureAwait(true);

        handler.Request.ShouldBeNull();
    }

    [Theory]
    [InlineData(null, 1L)]
    [InlineData(-1L, 1L)]
    [InlineData(0L, null)]
    [InlineData(0L, 0L)]
    [InlineData(0L, -1L)]
    public async Task UploadHelpersRejectMissingOrInvalidObservationBeforeReadingOrSending(long? version, long? fence)
    {
        var handler = new CapturingHandler(HttpStatusCode.Accepted, AcceptedJson(false));
        IClient client = NewClient(handler);
        FileUploadDescriptor descriptor = InlineDescriptor() with { ExpectedFileVersion = version, ExpectedLockFence = fence };
        using var stream = new System.IO.MemoryStream([1, 2, 3]);
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => client.UploadFileAsync(descriptor, stream, "key", "correlation", "task"));
        stream.Position.ShouldBe(0);
        Should.Throw<ArgumentOutOfRangeException>(() => client.UploadFileAsync(descriptor, new byte[] { 1 }, "key", "correlation", "task"));
        using var rawClient = new HttpClient(handler);
        await Should.ThrowAsync<ArgumentException>(() => rawClient.UploadWorkspaceFileAsync(descriptor, stream, "key", "correlation", "task"));
        Should.Throw<ArgumentOutOfRangeException>(() => FileUpload.BuildInlineFileMutation(new byte[] { 1 }, "text/plain", SamplePath(), "operation", expectedFileVersion: version, expectedLockFence: fence));
        handler.Request.ShouldBeNull();
    }

    [Fact]
    public void BuildersRejectOmittedObservationRatherThanManufacturingAZeroFence()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => FileUpload.BuildInlineFileMutation(new byte[] { 1 }, "text/plain", SamplePath(), "operation"));
    }

    [Fact]
    public async Task UploadFileAsyncFromStalledStreamThrowsTimeoutExceptionBeforeDispatch()
    {
        CapturingHandler handler = new(HttpStatusCode.Accepted, AcceptedJson(idempotentReplay: false));
        IClient client = NewClient(handler);
        using BlockingReadStream stalled = new();

        TimeoutException exception = await Should.ThrowAsync<TimeoutException>(
            () => client.UploadFileWithReadTimeoutAsync(
                InlineDescriptor(),
                stalled,
                "idem_01HZY7Z6N7J4Q2X8Y9V0IDK001",
                "corr_01HZY7Z6N7J4Q2X8Y9V0COR001",
                "task_01HZY7Z6N7J4Q2X8Y9V0TSK001",
                TimeSpan.FromMilliseconds(50),
                TestContext.Current.CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).ConfigureAwait(true);

        exception.Message.ShouldBe("Timed out reading file content before upload.");
        handler.Request.ShouldBeNull();
    }

    [Fact]
    public async Task UploadFileAsyncFromStalledStreamPropagatesCallerCancellationBeforeDispatch()
    {
        CapturingHandler handler = new(HttpStatusCode.Accepted, AcceptedJson(idempotentReplay: false));
        IClient client = NewClient(handler);
        using BlockingReadStream stalled = new();
        using CancellationTokenSource callerCancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        Task<AcceptedCommand> pending = client.UploadFileWithReadTimeoutAsync(
            InlineDescriptor(),
            stalled,
            "idem_01HZY7Z6N7J4Q2X8Y9V0IDK001",
            "corr_01HZY7Z6N7J4Q2X8Y9V0COR001",
            "task_01HZY7Z6N7J4Q2X8Y9V0TSK001",
            TimeSpan.FromSeconds(30),
            callerCancellation.Token);

        await stalled.ReadStarted.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
        await callerCancellation.CancelAsync().ConfigureAwait(true);

        _ = await Should.ThrowAsync<OperationCanceledException>(
            () => pending.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).ConfigureAwait(true);
        handler.Request.ShouldBeNull();
    }

    [Fact]
    public async Task UploadFileAsyncFromFaultingStreamPropagatesIOExceptionBeforeDispatch()
    {
        CapturingHandler handler = new(HttpStatusCode.Accepted, AcceptedJson(idempotentReplay: false));
        IClient client = NewClient(handler);
        using FaultingReadStream faulting = new();

        _ = await Should.ThrowAsync<IOException>(
            () => client.UploadFileAsync(
                InlineDescriptor(),
                faulting,
                "idem_01HZY7Z6N7J4Q2X8Y9V0IDK001",
                "corr_01HZY7Z6N7J4Q2X8Y9V0COR001",
                "task_01HZY7Z6N7J4Q2X8Y9V0TSK001",
                TestContext.Current.CancellationToken)).ConfigureAwait(true);

        handler.Request.ShouldBeNull();
    }

    private static FileUploadDescriptor InlineDescriptor() => new()
    {
        ExpectedFileVersion = 0,
        ExpectedLockFence = 1,
        FolderId = "folder_01HZY7Z6N7J4Q2X8Y9V0FLD001",
        WorkspaceId = "workspace_01HZY7Z6N7J4Q2X8Y9V0WKS001",
        OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV",
        PathMetadata = SamplePath(),
        MediaType = "text/plain",
    };

    private static IClient NewClient(CapturingHandler handler)
    {
        HttpClient httpClient = new(handler) { BaseAddress = new Uri("https://folders.example/") };
        return new GeneratedFoldersClient(httpClient);
    }

    private static string AcceptedJson(bool idempotentReplay) =>
        $$"""
        {"acceptedAt":"2026-05-27T12:00:00+00:00","correlationId":"corr_01HZY7Z6N7J4Q2X8Y9V0COR001","taskId":"task_01HZY7Z6N7J4Q2X8Y9V0TSK001","status":"accepted","idempotentReplay":{{(idempotentReplay ? "true" : "false")}}}
        """;

    private sealed class CapturingHandler(HttpStatusCode statusCode, string responseJson, bool streamingRetry = false, bool lowercaseRetryHeader = false) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public string? RequestBody { get; private set; }
        public string[] PartNames { get; private set; } = [];
        public byte[]? MultipartBytes { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            if (request.Content is MultipartFormDataContent multipart)
            {
                HttpContent[] parts = multipart.ToArray();
                PartNames = parts.Select(part => part.Headers.ContentDisposition!.Name!.Trim('"')).ToArray();
                RequestBody = await parts[0].ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                MultipartBytes = await parts[1].ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            }
            else if (request.Content is not null)
            {
                RequestBody = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }

            var response = new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json"),
                RequestMessage = request,
            };
            if (streamingRetry)
            {
                response.Headers.Add(lowercaseRetryHeader ? "x-hexalith-retry-transport" : "X-Hexalith-Retry-Transport", "stream");
            }

            return response;
        }
    }

    private sealed class BlockingReadStream : Stream
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<int> _never = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task ReadStarted => _started.Task;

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
        {
            _started.TrySetResult();
            return _never.Task;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _started.TrySetResult();
            return new ValueTask<int>(_never.Task);
        }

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
}
