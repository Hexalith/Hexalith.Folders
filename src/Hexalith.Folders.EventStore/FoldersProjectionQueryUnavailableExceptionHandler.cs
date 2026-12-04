using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Server.Queries;
using Hexalith.Folders.Server;

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace Hexalith.Folders.EventStore;

/// <summary>Maps unavailable Folders projection queries to their existing metadata-only Gateway problem.</summary>
internal sealed class FoldersProjectionQueryUnavailableExceptionHandler : IExceptionHandler
{
    /// <inheritdoc/>
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception,
        CancellationToken cancellationToken)
    {
        // A callback HTTP 503 indicates catalog refusal. The projection failure sentinel
        // is separate and applies only to declared Folders projection queries.
        if (exception is not QueryExecutionFailedException { Domain: "folders", Detail: QueryAdapterFailureReason.ReadModelUnavailable } query
            || !FoldersRuntimeCatalogDeclarations.Routes.Any(route =>
                route is { Kind: "query", Execution.QueryKind: "projection" } && route.MessageType == query.QueryType))
        {
            return false;
        }

        if (httpContext.RequestAborted.IsCancellationRequested || httpContext.Response.HasStarted)
        {
            return true;
        }

        const string Code = "read_model_unavailable";
        await Results.Problem(
            type: $"https://hexalith.io/problems/{Code}",
            title: "Read model unavailable",
            statusCode: StatusCodes.Status503ServiceUnavailable,
            extensions: new Dictionary<string, object?>
            {
                ["category"] = Code,
                ["code"] = Code,
                ["retryable"] = true,
                ["details"] = new Dictionary<string, object?> { ["visibility"] = "metadata_only" },
            }).ExecuteAsync(httpContext).ConfigureAwait(false);
        return true;
    }
}
