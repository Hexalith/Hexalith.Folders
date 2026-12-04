using System.Text.Json;

using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.ErrorHandling;
using Hexalith.EventStore.Server.Queries;
using Hexalith.Folders.Contracts;

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.EventStore.Tests;

public sealed partial class FoldersEventStoreHostCompositionTests
{
    private const string ProjectionQuery = "Hexalith.Folders.Queries.GetBranchRefPolicy";

    /// <summary>Uses the unchanged Folders problem only for the exact enrolled projection sentinel.</summary>
    /// <param name="domain">The owner domain in the gateway exception.</param>
    /// <param name="queryType">The exact query discriminator.</param>
    /// <param name="detail">The downstream sentinel or private failure detail.</param>
    /// <param name="expectedHandled">Whether the custom mapping owns the exception.</param>
    [Theory]
    [InlineData("folders", ProjectionQuery, QueryAdapterFailureReason.ReadModelUnavailable, true)]
    [InlineData("folders", "unknown-query", QueryAdapterFailureReason.ReadModelUnavailable, false)]
    [InlineData("folders", FolderOwnerReadQuery.QueryType, QueryAdapterFailureReason.ReadModelUnavailable, false)]
    [InlineData("other", ProjectionQuery, QueryAdapterFailureReason.ReadModelUnavailable, false)]
    [InlineData("folders", ProjectionQuery, "private fixture details", false)]
    public async Task OnlyEnrolledFoldersUnavailableQueriesProduceRetryableProblems(
        string domain, string queryType, string detail, bool expectedHandled)
    {
        using FoldersEventStoreHostFactory factory = new();
        IExceptionHandler[] handlers = [.. factory.Services.GetServices<IExceptionHandler>()];
        var queryHandler = handlers.OfType<FoldersProjectionQueryUnavailableExceptionHandler>().ShouldHaveSingleItem();
        using MemoryStream body = new();
        DefaultHttpContext context = new() { RequestServices = factory.Services };
        context.Response.Body = body;
        QueryExecutionFailedException failure = QueryFailure(domain, queryType, detail);

        if (!expectedHandled)
        {
            bool handled = await queryHandler.TryHandleAsync(context, failure, TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            handled.ShouldBeFalse();
            body.Length.ShouldBe(0);
            return;
        }

        Array.FindIndex(handlers, static handler => handler is GlobalExceptionHandler)
            .ShouldBeGreaterThan(Array.IndexOf(handlers, queryHandler));
        IExceptionHandler? handledBy = await HandleAsync(handlers, context, failure).ConfigureAwait(true);
        handledBy.ShouldBeSameAs(queryHandler);
        context.Response.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        context.Response.ContentType.ShouldStartWith("application/problem+json");
        body.Position = 0;
        using JsonDocument document = await JsonDocument.ParseAsync(body,
            cancellationToken: TestContext.Current.CancellationToken);
        JsonElement problem = document.RootElement;
        problem.GetProperty("status").GetInt32().ShouldBe(StatusCodes.Status503ServiceUnavailable);
        problem.GetProperty("type").GetString().ShouldBe("https://hexalith.io/problems/read_model_unavailable");
        problem.GetProperty("title").GetString().ShouldBe("Read model unavailable");
        problem.GetProperty("category").GetString().ShouldBe("read_model_unavailable");
        problem.GetProperty("code").GetString().ShouldBe("read_model_unavailable");
        problem.GetProperty("retryable").GetBoolean().ShouldBeTrue();
        problem.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
        problem.TryGetProperty("detail", out _).ShouldBeFalse();
        problem.GetRawText().ShouldNotContain("fixture-");
        problem.GetRawText().ShouldNotContain(QueryAdapterFailureReason.ReadModelUnavailable);
    }

    /// <summary>Does not rewrite an aborted or already-started response to an unavailable projection query.</summary>
    /// <param name="started">Whether the response is already on the wire instead of the request having been aborted.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task QueryDenialDoesNotWriteToAnUnwritableResponse(bool started)
        => AssertDenialDoesNotWriteAsync<FoldersProjectionQueryUnavailableExceptionHandler>(started,
            QueryFailure("folders", ProjectionQuery, QueryAdapterFailureReason.ReadModelUnavailable));

    private static QueryExecutionFailedException QueryFailure(string domain, string queryType, string detail)
        => new("fixture-correlation", "fixture-tenant", domain, "fixture-aggregate",
            queryType, StatusCodes.Status500InternalServerError, detail);
}
