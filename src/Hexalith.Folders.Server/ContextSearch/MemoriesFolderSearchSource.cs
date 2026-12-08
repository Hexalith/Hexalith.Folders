using Hexalith.Folders.Projections.SemanticIndexing;
using Hexalith.Folders.Queries.ContextSearch;
using Hexalith.Folders.Server;

using Hexalith.Memories.Client.Rest;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using MemoriesScoredResult = Hexalith.Memories.Contracts.V1.ScoredResult;
using MemoriesSearchResult = Hexalith.Memories.Contracts.V1.SearchResult;

namespace Hexalith.Folders.Server.ContextSearch;

/// <summary>
/// The Story 10.5 Option-B search source: the single approved Folders.Server bridge to the Memories search index.
/// It calls the typed <see cref="MemoriesClient.SearchAsync"/> over the shared <c>folders-index</c> tenant,
/// constrains the query with the authoritative <c>(managedTenantId, organizationId, folderId)</c> + <c>status=active</c>
/// attribute filters, recovers each hit's identity from <c>ScoredResult.SourceUri</c> ONLY (the response carries no
/// attributes), DROPS the content snippet, and degrades to a safe unavailable result on any remote/transport failure.
/// It performs no authorization or hydration — those are the handler's authoritative responsibilities. Mirrors
/// <c>Hexalith.Tenants.UI.Services.Gateways.TenantQueryGateway</c>. It NEVER calls the [Experimental] RAG IngestAsync.
/// </summary>
internal sealed partial class MemoriesFolderSearchSource(
    MemoriesClient memoriesClient,
    ILogger<MemoriesFolderSearchSource>? logger = null) : IFolderSearchSource
{
    private const string SourceUriScheme = "folders://";
    private const string OrganizationsMarker = "organizations";
    private const string FoldersMarker = "folders";
    private const string WorkspacesMarker = "workspaces";
    private const string FileVersionsMarker = "file-versions";
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(2);

    private readonly MemoriesClient _memoriesClient = memoriesClient;
    private readonly ILogger<MemoriesFolderSearchSource> _logger =
        logger ?? NullLogger<MemoriesFolderSearchSource>.Instance;

    public async Task<FolderSearchSourceResult> SearchAsync(
        FolderSearchSourceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        MemoriesSearchResult searchResult;
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(QueryTimeout);
        try
        {
            searchResult = await _memoriesClient
                .SearchAsync(
                    new SearchRequest(
                        TenantId: FoldersSemanticIndexingAttributes.IndexTenant,
                        Axis: FoldersSemanticIndexingAttributes.SearchAxis,
                        Query: request.QueryText,
                        MaxResults: request.Limit,
                        Offset: request.Offset,
                        AttributeFilters: BuildAttributeFilters(request)),
                    timeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(
                "Memories search index timed out after {TimeoutMilliseconds} ms; degrading the context-search facade.",
                QueryTimeout.TotalMilliseconds);
            return new FolderSearchSourceResult(FolderSearchSourceStatus.Timeout, [], 0, 0);
        }
        catch (Exception ex) when (IsMemoriesUnavailable(ex, cancellationToken))
        {
            // Remote exception messages can contain response bodies, request details, or credentials.
            LogSearchUnavailable(_logger, ex.GetType().FullName);
            return FolderSearchSourceResult.Unavailable();
        }

        IReadOnlyList<MemoriesScoredResult>? results = searchResult.Results;
        if (results is null)
        {
            _logger.LogWarning("Memories search index returned a malformed success payload with no results collection.");
            return FolderSearchSourceResult.Unavailable();
        }

        // In-band degradation (syntactic axis down / partial) is reported safely, not as content.
        if (searchResult.Degraded
            || searchResult.UnavailableAxes?.Any(static axis =>
                string.Equals(axis, FoldersSemanticIndexingAttributes.SearchAxis, StringComparison.OrdinalIgnoreCase)) == true)
        {
            return new FolderSearchSourceResult(
                FolderSearchSourceStatus.Degraded,
                [],
                searchResult.TotalCount,
                results.Count);
        }

        List<FolderSearchSourceHit> hits = [];
        foreach (MemoriesScoredResult scored in results)
        {
            // Recover identity from SourceUri ONLY (never the dropped ContentSnippet or the MemoryUnitId); malformed
            // entries are skipped. The handler re-checks every component against the authorized scope.
            if (TryRecoverHit(scored, out FolderSearchSourceHit? hit))
            {
                hits.Add(hit);
            }
        }

        return new FolderSearchSourceResult(
            FolderSearchSourceStatus.Available,
            hits,
            searchResult.TotalCount,
            results.Count);
    }

    private static IReadOnlyDictionary<string, string> BuildAttributeFilters(FolderSearchSourceRequest request)
    {
        Dictionary<string, string> filters = new(StringComparer.Ordinal)
        {
            [FoldersSemanticIndexingAttributes.ManagedTenantIdAttribute] = request.ManagedTenantId,
            [FoldersSemanticIndexingAttributes.OrganizationIdAttribute] = request.OrganizationId,
            [FoldersSemanticIndexingAttributes.FolderIdAttribute] = request.FolderId,
            [FoldersSemanticIndexingAttributes.WorkspaceIdAttribute] = request.WorkspaceId,
            // Exclude archived (soft-deleted) units without re-evaluating folder state (Story 10.4 enabler).
            [FoldersSemanticIndexingAttributes.StatusAttribute] = FoldersSemanticIndexingAttributes.StatusActive,
        };

        return filters;
    }

    private static bool TryRecoverHit(MemoriesScoredResult scored, out FolderSearchSourceHit hit)
    {
        hit = default!;
        string sourceUri = scored.SourceUri;
        if (!double.IsFinite(scored.Score)
            || string.IsNullOrWhiteSpace(sourceUri)
            || !sourceUri.StartsWith(SourceUriScheme, StringComparison.Ordinal)
            || FolderSensitiveDiagnosticDetector.ContainsSecret(sourceUri))
        {
            return false;
        }

        // Shape: folders://{tenant}/organizations/{org}/folders/{folder}/workspaces/{ws}/file-versions/{fv}.
        // Parse by explicit segments rather than Uri authority (tenant ids may contain ':' which Uri reads as a port).
        string[] parts = sourceUri[SourceUriScheme.Length..].Split('/');
        if (parts.Length != 9
            || !string.Equals(parts[1], OrganizationsMarker, StringComparison.Ordinal)
            || !string.Equals(parts[3], FoldersMarker, StringComparison.Ordinal)
            || !string.Equals(parts[5], WorkspacesMarker, StringComparison.Ordinal)
            || !string.Equals(parts[7], FileVersionsMarker, StringComparison.Ordinal)
            || parts.Any(static part => part.Length == 0 || !IsSafeSourceUriSegment(part)))
        {
            return false;
        }

        hit = new FolderSearchSourceHit(
            parts[0],
            parts[2],
            parts[4],
            parts[6],
            parts[8],
            scored.Score);
        return true;
    }

    private static bool IsSafeSourceUriSegment(string segment)
    {
        if (segment.Length > 256
            || segment is "." or ".."
            || segment.Contains("..", StringComparison.Ordinal)
            || segment.Contains('\\', StringComparison.Ordinal)
            || segment.Contains("://", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char c in segment)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsMemoriesUnavailable(Exception exception, CancellationToken cancellationToken)
        => exception switch
        {
            MemoriesRemoteException => true,
            HttpRequestException => true,
            // Defensive: a malformed/misconfigured invoke endpoint surfaces as InvalidOperationException;
            // degrade to unavailable rather than 500. Post-10.5 egress correction the base address is always
            // composed (the Dapr `.../v1.0/invoke/memories/method/` sidecar URL, or an explicit
            // `Memories:BaseAddress` direct-URL override), so "unset base address" is no longer the trigger.
            InvalidOperationException => true,
            // A timeout from the client (not the caller cancelling the operation).
            TaskCanceledException or OperationCanceledException => !cancellationToken.IsCancellationRequested,
            _ => false,
        };

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Memories search index unavailable; degrading the context-search facade. Exception type: {ExceptionType}")]
    private static partial void LogSearchUnavailable(ILogger logger, string? exceptionType);
}
