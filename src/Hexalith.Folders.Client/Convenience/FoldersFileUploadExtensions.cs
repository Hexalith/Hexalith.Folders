using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Client.Serialization;

namespace Hexalith.Folders.Client.Convenience;

/// <summary>
/// Convenience extensions over <see cref="IClient"/> that submit file mutations without requiring callers
/// to hand-build the polymorphic <see cref="FileMutationRequest"/> transport union.
/// </summary>
/// <remarks>
/// Each method reduces 1:1 to an existing generated operation (<see cref="IClient.AddFileAsync(string, string, string, string, string, FileMutationRequest, CancellationToken)"/>
/// or <see cref="IClient.ChangeFileAsync(string, string, string, string, string, FileMutationRequest, CancellationToken)"/>)
/// and adds no lifecycle semantics beyond the Contract Spine. Header values (idempotency key, correlation ID,
/// task ID) are passed through explicitly; see <see cref="CorrelationAndTaskId"/> for parity-preserving sourcing
/// and <see cref="FileUpload.ComputeIdempotencyKey"/> for idempotency-key computation.
/// </remarks>
public static class FoldersFileUploadExtensions
{
    /// <summary>The default timeout budget for reading local stream bytes before inline upload dispatch.</summary>
    internal static readonly TimeSpan DefaultStreamReadTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Uploads in-memory file content using the inline transport, selecting it automatically because the
    /// content is at or below the inline boundary. Content above the boundary throws
    /// <see cref="FileUploadStreamingRequiredException"/> directing the caller to the streamed path.
    /// </summary>
    /// <param name="client">The typed Folders client.</param>
    /// <param name="descriptor">The file mutation descriptor.</param>
    /// <param name="content">The decoded file content.</param>
    /// <param name="idempotencyKey">The caller-sourced idempotency key (never SDK-generated).</param>
    /// <param name="correlationId">The resolved correlation ID.</param>
    /// <param name="taskId">The caller-provided task ID (required, never SDK-generated).</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The accepted-command acknowledgement.</returns>
    public static Task<AcceptedCommand> UploadFileAsync(
        this IClient client,
        FileUploadDescriptor descriptor,
        ReadOnlyMemory<byte> content,
        string idempotencyKey,
        string correlationId,
        string taskId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(descriptor);
        FileUpload.ValidateDurableObservation(descriptor.ExpectedFileVersion, descriptor.ExpectedLockFence);

        FileMutationRequest request = FileUpload.BuildInlineFileMutation(
            content,
            descriptor.MediaType,
            descriptor.PathMetadata,
            descriptor.OperationId,
            descriptor.FileOperationKind,
            descriptor.ContentMediaType,
            descriptor.ContentHashReference, descriptor.ExpectedFileVersion, descriptor.ExpectedLockFence);

        request.OwnerFileId = descriptor.OwnerFileId;
        return InvokeFileMutationAsync(client, descriptor, request, idempotencyKey, correlationId, taskId, cancellationToken);
    }

    /// <summary>
    /// Uploads file content from a stream using the inline transport. The stream is read up to one byte past
    /// the inline boundary; if more content remains the method throws <see cref="FileUploadStreamingRequiredException"/>
    /// without buffering the whole stream.
    /// </summary>
    /// <param name="client">The typed Folders client.</param>
    /// <param name="descriptor">The file mutation descriptor.</param>
    /// <param name="content">The content stream.</param>
    /// <param name="idempotencyKey">The caller-sourced idempotency key (never SDK-generated).</param>
    /// <param name="correlationId">The resolved correlation ID.</param>
    /// <param name="taskId">The caller-provided task ID (required, never SDK-generated).</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The accepted-command acknowledgement.</returns>
    public static Task<AcceptedCommand> UploadFileAsync(
        this IClient client,
        FileUploadDescriptor descriptor,
        Stream content,
        string idempotencyKey,
        string correlationId,
        string taskId,
        CancellationToken cancellationToken = default)
        => UploadFileWithReadTimeoutAsync(
            client,
            descriptor,
            content,
            idempotencyKey,
            correlationId,
            taskId,
            DefaultStreamReadTimeout,
            cancellationToken);

    /// <summary>
    /// Uploads file content from a stream using the inline transport with an explicit pre-dispatch stream read timeout.
    /// </summary>
    /// <param name="client">The typed Folders client.</param>
    /// <param name="descriptor">The file mutation descriptor.</param>
    /// <param name="content">The content stream.</param>
    /// <param name="idempotencyKey">The caller-sourced idempotency key (never SDK-generated).</param>
    /// <param name="correlationId">The resolved correlation ID.</param>
    /// <param name="taskId">The caller-provided task ID (required, never SDK-generated).</param>
    /// <param name="readTimeout">The pre-dispatch stream read timeout.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The accepted-command acknowledgement.</returns>
    internal static async Task<AcceptedCommand> UploadFileWithReadTimeoutAsync(
        this IClient client,
        FileUploadDescriptor descriptor,
        Stream content,
        string idempotencyKey,
        string correlationId,
        string taskId,
        TimeSpan readTimeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(descriptor);
        FileUpload.ValidateDurableObservation(descriptor.ExpectedFileVersion, descriptor.ExpectedLockFence);
        ArgumentNullException.ThrowIfNull(content);

        ReadOnlyMemory<byte> inlineContent = await ReadInlineCandidateAsync(content, readTimeout, cancellationToken).ConfigureAwait(false);
        return await UploadFileAsync(client, descriptor, inlineContent, idempotencyKey, correlationId, taskId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Legacy descriptor-only streaming entry point. Upload actual bytes using <see cref="WorkspaceFileStreamUploadExtensions.UploadWorkspaceFileAsync"/>.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public static Task<AcceptedCommand> UploadStreamedFileAsync(
        this IClient client,
        FileUploadDescriptor descriptor,
        FileStreamStagingEvidence stagingEvidence,
        string idempotencyKey,
        string correlationId,
        string taskId,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Descriptor-only streaming is unsupported. Use UploadWorkspaceFileAsync with the actual content stream.");

    private static async Task<AcceptedCommand> InvokeFileMutationAsync(
        IClient client,
        FileUploadDescriptor descriptor,
        FileMutationRequest request,
        string idempotencyKey,
        string correlationId,
        string taskId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);

        try
        {
            return descriptor.FileOperationKind switch
            {
                FileMutationRequestFileOperationKind.Add => await client
                    .AddFileAsync(descriptor.FolderId, descriptor.WorkspaceId, idempotencyKey, correlationId, taskId, ToAddRequest(request), cancellationToken)
                    .ConfigureAwait(false),
                FileMutationRequestFileOperationKind.Change => await client
                    .ChangeFileAsync(descriptor.FolderId, descriptor.WorkspaceId, idempotencyKey, correlationId, taskId, ToChangeRequest(request), cancellationToken)
                    .ConfigureAwait(false),
                _ => throw new ArgumentOutOfRangeException(
                    nameof(descriptor),
                    "File uploads support only Add and Change file operation kinds."),
            };
        }
        catch (HexalithFoldersApiException<FileInlineTransportRequiredProblem> apiException)
            when (IsExactStreamingRetry(apiException))
        {
            throw new FileUploadStreamingRequiredException(apiException);
        }
        catch (HexalithFoldersApiException<ProblemDetails> apiException)
            when (IsExactStreamingRetry(apiException))
        {
            throw new FileUploadStreamingRequiredException(apiException);
        }
    }

    private static bool IsExactStreamingRetry(HexalithFoldersApiException<FileInlineTransportRequiredProblem> exception) =>
        exception.StatusCode == 413
        && exception.Result is
        {
            Status: FileInlineTransportRequiredProblemStatus._413,
            Category: FileInlineTransportRequiredProblemCategory.Input_limit_exceeded,
            Code: FileInlineTransportRequiredProblemCode.D9_inline_limit_exceeded,
            Retryable: true,
            ClientAction: FileInlineTransportRequiredProblemClientAction.Revise_request,
        }
        && HasExactStreamingRetryHeader(exception.Headers);

    private static bool IsExactStreamingRetry(HexalithFoldersApiException<ProblemDetails> exception)
    {
        (ProblemDetails? problem, _) = Oq2ProblemProjection.Project(exception);
        return exception.StatusCode == 413
        && problem is
        {
            Status: 413,
            Category: CanonicalErrorCategory.Input_limit_exceeded,
            Code: CanonicalErrorCode.D9_inline_limit_exceeded,
            Retryable: true,
            ClientAction: ProblemDetailsClientAction.Revise_request,
        }
        && HasExactStreamingRetryHeader(exception.Headers);
    }

    private static bool HasExactStreamingRetryHeader(
        IReadOnlyDictionary<string, IEnumerable<string>> headers)
    {
        string[] values = headers
            .Where(static header => string.Equals(
                header.Key,
                "X-Hexalith-Retry-Transport",
                StringComparison.OrdinalIgnoreCase))
            .SelectMany(static header => header.Value)
            .ToArray();
        return values.Length == 1 && string.Equals(values[0], "stream", StringComparison.Ordinal);
    }

    private static AddFileRequest ToAddRequest(FileMutationRequest request)
    {
        AddFileRequest result = new()
        {
            RequestSchemaVersion = request.RequestSchemaVersion,
            OperationId = request.OperationId,
            PathMetadata = request.PathMetadata,
            TransportOperation = request.TransportOperation,
            ContentHashReference = request.ContentHashReference,
            ByteLength = request.ByteLength,
            InlineContent = request.InlineContent,
            StreamDescriptor = request.StreamDescriptor,
            ExpectedFileVersion = request.ExpectedFileVersion,
            ExpectedLockFence = request.ExpectedLockFence,
            OwnerFileId = request.OwnerFileId,
            FileOperationKind = AddFileRequestFileOperationKind.Add,
        };
        ((FileMutationRequest)result).FileOperationKind = FileMutationRequestFileOperationKind.Add;
        return result;
    }

    private static ChangeFileRequest ToChangeRequest(FileMutationRequest request)
    {
        ChangeFileRequest result = new()
        {
            RequestSchemaVersion = request.RequestSchemaVersion,
            OperationId = request.OperationId,
            PathMetadata = request.PathMetadata,
            TransportOperation = request.TransportOperation,
            ContentHashReference = request.ContentHashReference,
            ByteLength = request.ByteLength,
            InlineContent = request.InlineContent,
            StreamDescriptor = request.StreamDescriptor,
            ExpectedFileVersion = request.ExpectedFileVersion,
            ExpectedLockFence = request.ExpectedLockFence,
            OwnerFileId = request.OwnerFileId,
            FileOperationKind = ChangeFileRequestFileOperationKind.Change,
        };
        ((FileMutationRequest)result).FileOperationKind = FileMutationRequestFileOperationKind.Change;
        return result;
    }

    /// <summary>Reads up to one byte past the inline boundary with a bounded pre-dispatch read timeout.</summary>
    /// <param name="content">The source content stream.</param>
    /// <param name="readTimeout">The pre-dispatch read timeout budget.</param>
    /// <param name="cancellationToken">A caller cancellation token.</param>
    /// <returns>The buffered inline file bytes.</returns>
    internal static async Task<ReadOnlyMemory<byte>> ReadInlineCandidateAsync(
        Stream content,
        TimeSpan readTimeout,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (content.CanSeek && content.Length - content.Position > FileUpload.MaximumFileBytes)
        {
            throw new FileContentLimitExceededException(nameof(content));
        }

        // Read at most one byte past the boundary so an over-boundary stream is detected without buffering
        // unbounded content into memory.
        int capacity = FileUpload.InlineTransportBoundaryBytes + 1;
        byte[] buffer = new byte[capacity];
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(readTimeout);
        int total;
        try
        {
            total = await content.ReadAtLeastAsync(buffer, capacity, throwOnEndOfStream: false, deadline.Token)
                .AsTask().WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Timed out reading file content before upload.");
        }

        if (total > FileUpload.InlineTransportBoundaryBytes)
        {
            throw new FileUploadStreamingRequiredException();
        }

        return new ReadOnlyMemory<byte>(buffer, 0, total);
    }
}
