using Hexalith.EventStore.Client.Attributes;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Contracts.Queries;
using Hexalith.Folders.Queries.Folders;
using Hexalith.Folders.Server;

using static Hexalith.Folders.Queries.Gateway.GatewayQueryExecutionSupport;

namespace Hexalith.Folders.Queries.Gateway;

/// <summary>Serves the authorized GetBranchRefPolicy projection through the Gateway.</summary>
[EventStoreDomain("folders")]
internal sealed class GetBranchRefPolicyGatewayQueryHandler(GatewayQueryExecutionSupport support,
    BranchRefPolicyQueryHandler handler)
    : GatewayQueryHandler<GetBranchRefPolicy>(support, EventuallyConsistent,
        "read_branch_ref_policy", static payload => payload.FolderId)
{
    /// <inheritdoc/>
    protected override async Task<QueryResult> ReadAsync(QueryEnvelope query, GetBranchRefPolicy payload,
        GatewayQueryPage page, CancellationToken token)
    {
        BranchRefPolicyQueryResult result = await handler.HandleAsync(new BranchRefPolicyQuery(
            payload.FolderId, query.TenantId, query.UserId, Evidence(query),
            query.CorrelationId, null, null, null), token).ConfigureAwait(false);
        if (result.Code != BranchRefPolicyQueryResultCode.Allowed)
        {
            return result.Code is BranchRefPolicyQueryResultCode.ProjectionStale or BranchRefPolicyQueryResultCode.ProjectionUnavailable or BranchRefPolicyQueryResultCode.ReadModelUnavailable
                ? Unavailable : Denied;
        }

        if (string.IsNullOrWhiteSpace(result.FolderId) || string.IsNullOrWhiteSpace(result.RepositoryBindingId)
            || string.IsNullOrWhiteSpace(result.PolicyRef)
            || result.DefaultRef is not { } defaultRef || !FolderCommandValidator.IsValidBranchRefToken(defaultRef)
            || !FolderCommandValidator.AreValidBranchRefPatterns(result.AllowedRefPatterns, required: true)
            || !FolderCommandValidator.AreValidBranchRefPatterns(result.ProtectedRefPatterns, required: false))
        {
            return Unavailable;
        }

        // The shared redactor must not turn a success into an incomplete branch policy.
        if (FolderSensitiveDiagnosticDetector.ContainsSecret(result.RepositoryBindingId)
            || FolderSensitiveDiagnosticDetector.ContainsSecret(result.PolicyRef)
            || FolderSensitiveDiagnosticDetector.ContainsSecret(defaultRef)
            || result.AllowedRefPatterns.Any(FolderSensitiveDiagnosticDetector.ContainsSecret)
            || result.ProtectedRefPatterns?.Any(FolderSensitiveDiagnosticDetector.ContainsSecret) == true)
        {
            return Unavailable;
        }

        bool isWithheld = ConfidentialCorrelationToken.TryParse(defaultRef, out _)
            || result.AllowedRefPatterns.Any(static pattern => ConfidentialCorrelationToken.TryParse(pattern, out _))
            || (result.ProtectedRefPatterns?.Any(static pattern => ConfidentialCorrelationToken.TryParse(pattern, out _)) == true);

        return Success(new
        {
            requestSchemaVersion = "v2",
            result.RepositoryBindingId,
            result.PolicyRef,
            result.DefaultRef,
            result.AllowedRefPatterns,
            protectedRefPatterns = result.ProtectedRefPatterns is { Count: > 0 } ? result.ProtectedRefPatterns : null,
            disclosure = isWithheld ? ConfidentialDisclosureStateExtensions.WithheldWireValue : null,
        }, result.Freshness);
    }
}
