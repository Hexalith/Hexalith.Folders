using Hexalith.EventStore.Client.Attributes;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Contracts.Queries;
using Hexalith.Folders.Queries.Folders;
using Hexalith.Folders.Server;
using Hexalith.Folders.Server.Confidentiality;

using static Hexalith.Folders.Queries.Gateway.GatewayQueryExecutionSupport;

namespace Hexalith.Folders.Queries.Gateway;

/// <summary>Serves the authorized GetRepositoryBinding projection through the Gateway.</summary>
[EventStoreDomain("folders")]
internal sealed class GetRepositoryBindingGatewayQueryHandler(GatewayQueryExecutionSupport support,
    FolderLifecycleStatusQueryHandler handler,
    IConfidentialOperationPolicySource? confidentialPolicySource = null)
    : GatewayQueryHandler<GetRepositoryBinding>(support, EventuallyConsistent,
        "read_metadata", static payload => payload.FolderId)
{
    /// <inheritdoc/>
    protected override string? SecondaryEntity(GetRepositoryBinding payload) => payload.RepositoryBindingId;

    /// <inheritdoc/>
    protected override async Task<QueryResult> ReadAsync(QueryEnvelope query, GetRepositoryBinding payload,
        GatewayQueryPage page, CancellationToken token)
    {
        FolderLifecycleStatusQueryResult result = await handler.HandleAsync(new FolderLifecycleStatusQuery(
            payload.FolderId, query.TenantId, query.UserId, Evidence(query),
            query.CorrelationId, null, null, null), token).ConfigureAwait(false);
        if (result.Code != FolderLifecycleStatusResultCode.Allowed)
        {
            return result.Code is FolderLifecycleStatusResultCode.ProjectionStale or FolderLifecycleStatusResultCode.ProjectionUnavailable or FolderLifecycleStatusResultCode.ReadModelUnavailable
                ? Unavailable : Denied;
        }

        string? bindingState = FoldersDomainServiceEndpoints.MapRepositoryBindingState(result.LifecycleState);
        if (result.RepositoryBindingId != payload.RepositoryBindingId
            || string.IsNullOrWhiteSpace(result.ProviderBindingRef) || bindingState is null)
        {
            return Denied;
        }

        bool isWithheld = ConfidentialCorrelationToken.TryParse(result.RepositoryBindingId, out _)
            || ConfidentialCorrelationToken.TryParse(result.ProviderBindingRef, out _);
        if (!isWithheld && confidentialPolicySource is not null)
        {
            ConfidentialOperationPolicySnapshot policy = confidentialPolicySource.ResolveForTenant(query.TenantId);
            isWithheld = policy.IsPolicyValid
                && policy.IsConfidentialModeActive
                && policy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.RepositoryName);
        }

        return Success(new
        {
            result.RepositoryBindingId,
            result.FolderId,
            result.ProviderBindingRef,
            bindingState,
            sensitiveMetadataTier = "tenant_sensitive",
            disclosure = isWithheld ? ConfidentialDisclosureStateExtensions.WithheldWireValue : null,
        }, result.Freshness);
    }
}
