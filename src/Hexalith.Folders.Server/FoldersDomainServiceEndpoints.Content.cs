using System.Text.Json;
using Hexalith.Folders.Server.Content;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace Hexalith.Folders.Server;

public static partial class FoldersDomainServiceEndpoints
{
    internal static IResult ContentDomainProblem(Hexalith.Folders.Aggregates.Folder.FolderResultCode code, string correlation, string task, bool native = false)
    {
        var mapped = FolderCanonicalErrorMapper.ForDomain(code);
        if (code is Hexalith.Folders.Aggregates.Folder.FolderResultCode.AppendConflict
            or Hexalith.Folders.Aggregates.Folder.FolderResultCode.ReplayConflict)
            return FileProblem("concurrency_conflict", correlation, task, native);
        if (code is Hexalith.Folders.Aggregates.Folder.FolderResultCode.PathPolicyDenied || mapped.StatusCode is 403 or 404)
            return FileProblem("resource_unavailable", correlation, task, native);
        if (mapped.StatusCode == 503) return FileProblem("file_policy_unavailable", correlation, task, native);
        if (!native && mapped.Category is "lock_expired" or "lock_not_owned")
            return ContentProblem(mapped.Category, correlation);
        return FolderProblemDetailsFactory.ForDomain(mapped.StatusCode, mapped.Category, mapped.Category, mapped.Retryable, correlation, task);
    }
    private static async Task<(FileMutationHttpRequest? Request, byte[]? StreamedBytes)> ReadFileMutationBodyAsync(HttpRequest request, CancellationToken token)
    {
        if (request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) == true)
        {
            if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
                || !type.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)) throw new JsonException();
            string boundary = HeaderUtilities.RemoveQuotes(type.Boundary).Value ?? throw new JsonException();
            if (boundary.Length is < 1 or > 128) throw new JsonException();
            var reader = new MultipartReader(boundary, request.Body) { BodyLengthLimit = 1100000, HeadersLengthLimit = 16384 };
            var metadata = await reader.ReadNextSectionAsync(token).ConfigureAwait(false) ?? throw new JsonException();
            if (!ContentDispositionHeaderValue.TryParse(metadata.ContentDisposition, out var disposition)
                || !disposition.DispositionType.Equals("form-data", StringComparison.OrdinalIgnoreCase)
                || HeaderUtilities.RemoveQuotes(disposition.Name).Value != "metadata") throw new JsonException();
            byte[] json;
            try { json = await ReadBoundedContentAsync(metadata.Body, 16384, token).ConfigureAwait(false); }
            catch (WorkspaceContentPolicyException) { throw new JsonException(); }
            var body = JsonSerializer.Deserialize<FileMutationHttpRequest>(json, RequestJsonOptions);
            var content = await reader.ReadNextSectionAsync(token).ConfigureAwait(false) ?? throw new JsonException();
            if (!ContentDispositionHeaderValue.TryParse(content.ContentDisposition, out disposition)
                || !disposition.DispositionType.Equals("form-data", StringComparison.OrdinalIgnoreCase)
                || HeaderUtilities.RemoveQuotes(disposition.Name).Value != "content") throw new JsonException();
            byte[] bytes = await ReadBoundedContentAsync(content.Body, 1048576, token).ConfigureAwait(false);
            if (await reader.ReadNextSectionAsync(token).ConfigureAwait(false) is not null) throw new JsonException();
            return (body, bytes);
        }
        byte[] document = await ReadBoundedContentAsync(request.Body, 1500000, token).ConfigureAwait(false);
        return (JsonSerializer.Deserialize<FileMutationHttpRequest>(document, RequestJsonOptions), null);
    }
    internal static async Task<byte[]> ReadBoundedContentAsync(Stream stream, int maximum, CancellationToken token)
    {
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[8192];
        while (true)
        {
            int count = await stream.ReadAsync(chunk, token).ConfigureAwait(false);
            if (count == 0) return buffer.ToArray();
            if (buffer.Length + count > maximum) throw new WorkspaceContentPolicyException("file_content_limit_exceeded");
            await buffer.WriteAsync(chunk.AsMemory(0, count), token).ConfigureAwait(false);
        }
    }
    private static IResult FileProblem(string code, string? correlationId, string? taskId, bool native)
        => native
            ? PrivateContentProblem(code is "lock_not_owned" or "lock_expired" ? "concurrency_conflict" : code, correlationId, taskId)
            : ContentProblem(code, correlationId);

    internal static IResult ContentProblem(string code, string? correlationId)
    {
        (int status, string category, bool retryable, string action, string title, string message) = code switch
        {
            "resource_unavailable" => (404, "tenant_access_denied", false, "no_action", "Access unavailable", "The requested resource is unavailable."),
            "file_policy_unavailable" => (503, code, true, "retry", "File policy unavailable", "The file policy cannot be verified for this request."),
            "range_unsatisfiable" => (416, code, false, "revise_request", "Range unsatisfiable", "The requested byte range cannot be satisfied."),
            "file_content_limit_exceeded" => (422, "input_limit_exceeded", false, "revise_request", "File content limit exceeded", "The file content exceeds the permitted maximum."),
            "d9_inline_limit_exceeded" => (413, "input_limit_exceeded", true, "revise_request", "Inline payload too large", "The inline payload exceeds the configured D-9 boundary."),
            "path_validation_failed" => (400, code, false, "revise_request", "Path validation failed", "The supplied path metadata is invalid."),
            "confidential_operation_not_durable" => (422, "validation_error", false, "correct_input", "Confidential operation cannot be persisted", "This confidential operation cannot be performed durably."),
            "concurrency_conflict" => (409, code, false, "revise_request", "Concurrency conflict", "The file mutation conflicts with current workspace evidence."),
            "lock_not_owned" => (409, code, false, "revise_request", "Workspace lock not owned", "The task does not own the workspace lock."),
            "lock_expired" => (410, code, true, "retry", "Lock expired", "The workspace lock lease is no longer active."),
            "validation_error" => (400, code, false, "revise_request", "Validation failed", "The supplied file mutation is invalid."),
            _ => (400, "validation_error", false, "revise_request", "Content evidence invalid", "The supplied content evidence is not valid."),
        };
        return Results.Problem(type: "https://hexalith.dev/errors/folders/" + code,
            title: title, statusCode: status,
            extensions: new Dictionary<string, object?>
            {
                ["category"] = category,
                ["code"] = code,
                ["message"] = message,
                ["correlationId"] = correlationId is { Length: >= 16 } && IsSafeGatewayCorrelationId(correlationId)
                    && !FolderSensitiveDiagnosticDetector.IsSensitive(correlationId)
                    && !correlationId.Contains('.') && char.IsAsciiLetterOrDigit(correlationId[0])
                    ? correlationId : GenerateCanonicalMessageId(),
                ["retryable"] = retryable,
                ["clientAction"] = action,
                ["details"] = new Dictionary<string, object?> { ["visibility"] = status is 404 or 503 ? "redacted" : "metadata_only" },
            });
    }

    internal static IResult PrivateContentProblem(string code, string? correlationId, string? taskId)
    {
        (int status, string category, bool retryable, string action) = code switch
        {
            "resource_unavailable" => (404, "tenant_access_denied", false, "no_action"),
            "file_policy_unavailable" => (503, "file_policy_unavailable", true, "retry"),
            "file_content_limit_exceeded" => (422, "input_limit_exceeded", false, "revise_request"),
            "d9_inline_limit_exceeded" => (413, "input_limit_exceeded", true, "revise_request"),
            "path_validation_failed" => (400, "path_validation_failed", false, "revise_request"),
            "confidential_operation_not_durable" => (422, "validation_error", false, "correct_input"),
            "native_evidence_changed" or "native_contention" => (409, "concurrency_conflict", true, "retry"),
            "idempotency_conflict" => (409, "idempotency_conflict", false, "revise_request"),
            "target_conflict" => (409, "concurrency_conflict", false, "revise_request"),
            "concurrency_conflict" => (409, "concurrency_conflict", false, "revise_request"),
            _ => (400, "validation_error", false, "revise_request"),
        };
        return Results.Problem(type: "https://hexalith.dev/errors/folders/" + code,
            title: status == 404 ? "Resource not available." : "Workspace content operation unavailable.", statusCode: status,
            extensions: new Dictionary<string, object?>
            {
                ["category"] = category,
                ["code"] = code,
                ["message"] = status == 404 ? "The requested resource is not available to the caller." : "The workspace content operation could not be completed.",
                ["correlationId"] = FolderCanonicalPathIdentifier.IsSafeDiagnosticId(correlationId) ? correlationId : GenerateCanonicalMessageId(),
                ["taskId"] = FolderCanonicalPathIdentifier.IsSafeDiagnosticId(taskId) ? taskId : null,
                ["retryable"] = retryable,
                ["clientAction"] = action,
                ["details"] = new Dictionary<string, object?> { ["visibility"] = "metadata_only" },
            });
    }
}
