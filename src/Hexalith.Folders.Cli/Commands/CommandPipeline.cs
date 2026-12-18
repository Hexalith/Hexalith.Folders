using System;
using System.Threading;
using System.Threading.Tasks;

using Hexalith.Folders.AdapterCore;
using Hexalith.Folders.Cli.Composition;
using Hexalith.Folders.Cli.Errors;
using Hexalith.Folders.Cli.Rendering;
using Hexalith.Folders.Client.Convenience;
using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.CredentialFiles;

namespace Hexalith.Folders.Cli.Commands;

/// <summary>
/// Centralizes the Adapter Parity Contract behavioral flow shared by every command: per-invocation
/// correlation, fail-closed task-ID sourcing, idempotency-key sourcing, credential resolution, client
/// construction, invocation, and the canonical category→exit-code projection. Commands supply only the
/// typed <see cref="IClient"/> call; all sourcing and error mapping live here so adding commands is
/// mechanical and behaviorally uniform.
/// </summary>
internal sealed class CommandPipeline
{
    private readonly CliDependencies _dependencies;

    /// <summary>Initializes a new instance of the <see cref="CommandPipeline"/> class.</summary>
    /// <param name="dependencies">The injected collaborators.</param>
    public CommandPipeline(CliDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        _dependencies = dependencies;
    }

    /// <summary>Executes a mutating command (requires idempotency-key sourcing and a task ID).</summary>
    /// <param name="global">The resolved global options.</param>
    /// <param name="taskIdOption">The <c>--task-id</c> value.</param>
    /// <param name="idempotencyKeyOption">The <c>--idempotency-key</c> value.</param>
    /// <param name="allowAutoKey">Whether <c>--allow-auto-key</c> was supplied.</param>
    /// <param name="invoke">The typed SDK call, given the resolved sourcing values.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The canonical exit code.</returns>
    public async Task<int> ExecuteMutationAsync(
        GlobalOptions global,
        string? taskIdOption,
        string? idempotencyKeyOption,
        bool allowAutoKey,
        Func<IClient, MutationSourcing, CancellationToken, Task<object?>> invoke,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(global);
        ArgumentNullException.ThrowIfNull(invoke);

        // One fresh correlation ID per invocation, always observable to the caller (stderr).
        string correlationId = AdapterInvocation.ResolveCorrelationId(global.CorrelationId);
        EmitCorrelation(correlationId);

        // Task ID: fail-closed and pre-SDK. ResolveTaskId throws when blank; the CLI never generates one.
        if (!AdapterInvocation.TryResolveTaskId(taskIdOption, out string taskId))
        {
            return UsageError(global, correlationId, "A task ID is required for this command; supply --task-id <id>.");
        }

        // Idempotency key: explicit value, else opt-in auto-key (echoed to stderr), else pre-SDK error.
        string? idempotencyKey = AdapterInvocation.ResolveIdempotencyKey(
            idempotencyKeyOption,
            allowAutoKey ? _dependencies.IdempotencyKeyGenerator : null);
        if (idempotencyKey is null)
        {
            return UsageError(global, correlationId, "A mutating command requires --idempotency-key <key> or --allow-auto-key.");
        }

        if (string.IsNullOrWhiteSpace(idempotencyKeyOption) && allowAutoKey)
        {
            _dependencies.Console.Error.WriteLine($"idempotency-key: {MetadataOnlyJson.Redact(idempotencyKey)}");
        }

        if (!TryResolveBaseAddress(global, out Uri? baseAddress))
        {
            return UsageError(global, correlationId, BearerTransportPolicy.RejectionMessage);
        }

        if (!TryResolveToken(global, correlationId, out string? token, out int credentialFailureCode))
        {
            return credentialFailureCode;
        }

        IClient client = _dependencies.ClientFactory(baseAddress!, token!);
        MutationSourcing sourcing = new(idempotencyKey, correlationId, taskId);
        return await InvokeAndRenderAsync(global, correlationId, () => invoke(client, sourcing, cancellationToken), mutation: true, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Executes a query command (never accepts idempotency keys).</summary>
    /// <param name="global">The resolved global options.</param>
    /// <param name="taskIdOption">The <c>--task-id</c> value, when the operation requires one.</param>
    /// <param name="taskIdSupplied">Whether the caller explicitly supplied <c>--task-id</c>.</param>
    /// <param name="taskIdRequired">Whether the operation signature requires a task ID.</param>
    /// <param name="invoke">The typed SDK call, given the resolved sourcing values.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The canonical exit code.</returns>
    public async Task<int> ExecuteQueryAsync(
        GlobalOptions global,
        string? taskIdOption,
        bool taskIdSupplied,
        bool taskIdRequired,
        Func<IClient, QuerySourcing, CancellationToken, Task<object?>> invoke,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(global);
        ArgumentNullException.ThrowIfNull(invoke);

        string correlationId = AdapterInvocation.ResolveCorrelationId(global.CorrelationId);
        EmitCorrelation(correlationId);

        if (!AdapterInvocation.TryResolveQueryTaskId(taskIdOption, taskIdSupplied, taskIdRequired, out string? taskId))
        {
            return UsageError(global, correlationId, taskIdSupplied
                ? "The supplied --task-id is invalid."
                : "A task ID is required for this query; supply --task-id <id>.");
        }

        if (!TryResolveBaseAddress(global, out Uri? baseAddress))
        {
            return UsageError(global, correlationId, BearerTransportPolicy.RejectionMessage);
        }

        if (!TryResolveToken(global, correlationId, out string? token, out int credentialFailureCode))
        {
            return credentialFailureCode;
        }

        IClient client = _dependencies.ClientFactory(baseAddress!, token!);
        QuerySourcing sourcing = new(correlationId, taskId);
        return await InvokeAndRenderAsync(global, correlationId, () => invoke(client, sourcing, cancellationToken), mutation: false, cancellationToken)
            .ConfigureAwait(false);
    }

    private static bool TryResolveBaseAddress(GlobalOptions global, out Uri? baseAddress)
    {
        baseAddress = null;
        return !string.IsNullOrWhiteSpace(global.BaseAddress)
            && Uri.TryCreate(global.BaseAddress, UriKind.Absolute, out baseAddress)
            && BearerTransportPolicy.IsAllowed(baseAddress);
    }

    private async Task<int> InvokeAndRenderAsync(GlobalOptions global, string correlationId, Func<Task<object?>> invoke, bool mutation, CancellationToken cancellationToken)
    {
        try
        {
            AdapterInvocation.Begin();
            cancellationToken.ThrowIfCancellationRequested();
            object? result = await invoke().ConfigureAwait(false);
            ResultRenderer.RenderSuccess(_dependencies.Console, global.Output, result);
            return FoldersExitCodes.Success;
        }
        catch (UnsafeBearerTransportException)
        {
            return UsageError(global, correlationId, BearerTransportPolicy.RejectionMessage);
        }
        catch (UnsafeCredentialFileException)
        {
            return UsageError(global, correlationId, CredentialFileConstants.RejectionMessage);
        }
        catch (CliUsageException usage)
        {
            // Body-shape validation that runs before the HTTP call: pre-SDK usage error.
            return UsageError(global, correlationId, usage.Message);
        }
        catch (FileUploadStreamingRequiredException)
        {
            // Content exceeds the inline transport boundary. Content-safe and retryable via streamed staging;
            // mapped to the input-limit family (69). The message never discloses limits, paths, or content.
            ResultRenderer.RenderCanonicalClientError(
                _dependencies.Console,
                global.Output,
                "input_limit_exceeded",
                "d9_inline_limit_exceeded",
                "File content exceeds the inline upload limit; stage it out of band and retry via the streamed transport.",
                correlationId,
                retryable: true,
                clientAction: "revise_request");
            return FoldersExitCodes.ValidationError;
        }
        catch (FileContentLimitExceededException)
        {
            ResultRenderer.RenderCanonicalClientError(
                _dependencies.Console,
                global.Output,
                "input_limit_exceeded",
                "file_content_limit_exceeded",
                "The file content exceeds the permitted maximum.",
                correlationId,
                retryable: false,
                clientAction: "revise_request");
            return FoldersExitCodes.ValidationError;
        }
        catch (Exception exception) when (AdapterInvocation.IsRequestValidationFailure(exception))
        {
            return UsageError(global, correlationId, "The request body is not valid for this operation.");
        }
        catch (Exception exception) when (TransportFailure.Project(exception, mutation, cancellationToken) is { } failure)
        {
            ResultRenderer.RenderCanonicalClientError(
                _dependencies.Console, global.Output, failure.Category.ToString().ToLowerInvariant(), failure.Code,
                failure.Message, correlationId, failure.Retryable, failure.ClientAction, failure.RetryAfterSeconds);
            return ErrorProjection.Project(failure.Category);
        }
        catch (HexalithFoldersApiException exception) when (exception.ProblemDetails is { } problem)
        {
            // File-specific exact response DTOs produce a non-generic generated exception. The generated
            // client exposes their canonical Problem Details projection without collapsing the category.
            ResultRenderer.RenderProblem(_dependencies.Console, global.Output, problem, TransportFailure.RetryDelay(exception));
            return ErrorProjection.Project(problem.Category);
        }
        catch (HexalithFoldersApiException)
        {
            // Bare exception (unexpected/unmapped status or null typed body) → internal_error (1).
            ResultRenderer.RenderClientError(
                _dependencies.Console,
                global.Output,
                "internal_error",
                "An unexpected server response was received.",
                correlationId);
            return FoldersExitCodes.InternalError;
        }
    }

    private bool TryResolveToken(GlobalOptions global, string correlationId, out string? token, out int credentialFailureCode)
    {
        try
        {
            token = _dependencies.Credentials.ResolveToken(global.Token);
        }
        catch (UnsafeCredentialFileException)
        {
            token = null;
            credentialFailureCode = UsageError(global, correlationId, CredentialFileConstants.RejectionMessage);
            return false;
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            // Pre-SDK: no credential anywhere → 65, before any HTTP call. No path/token leaked.
            ResultRenderer.RenderClientError(
                _dependencies.Console,
                global.Output,
                "credential_missing",
                "No bearer token found (checked HEXALITH_TOKEN, ~/.hexalith/credentials.json, then --token).",
                correlationId);
            credentialFailureCode = FoldersExitCodes.CredentialMissing;
            return false;
        }

        credentialFailureCode = FoldersExitCodes.Success;
        return true;
    }

    private int UsageError(GlobalOptions global, string correlationId, string message)
    {
        ResultRenderer.RenderClientError(_dependencies.Console, global.Output, "client_configuration_error", message, correlationId);
        return FoldersExitCodes.UsageError;
    }

    private void EmitCorrelation(string correlationId)
        => _dependencies.Console.Error.WriteLine($"correlation-id: {MetadataOnlyJson.Redact(correlationId)}");

}
