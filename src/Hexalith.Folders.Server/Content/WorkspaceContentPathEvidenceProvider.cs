using Hexalith.EventStore.DomainService.Content;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Queries.FileContext;
using Hexalith.Folders.Server.Confidentiality;
using Microsoft.AspNetCore.Http;

namespace Hexalith.Folders.Server.Content;

/// <summary>Qualifies a path against immutable current policy and the SDK's authoritative virtual namespace.</summary>
internal sealed class WorkspaceContentPathEvidenceProvider(IAuthoritativeContentStore store,
    IWorkspaceFilePolicySource policies, IHttpContextAccessor http, IWorkspaceFileSensitivityClassifier sensitivities,
    ConfidentialOperationPreAdmissionGate confidentialGate) : IWorkspacePathPolicyEvidenceProvider
{
    public async Task<WorkspacePathPolicyEvidenceResult> GetEvidenceAsync(WorkspacePathPolicyEvidenceRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var policy = policies.Capture();
            var path = request.PathMetadata;
            if (path is null
                || (!(ConfidentialCorrelationToken.TryParse(path.NormalizedPath, out _)
                        && path.PathPolicyClass is "content_allowed" or "metadata_only"
                        && confidentialGate.IsFilePathConfidential(request.ManagedTenantId, policy.ProtectionMode))
                    && policy.Classify(path) is "excluded" or "restricted"))
                return new(WorkspacePathPolicyEvidenceDecision.SymlinkEscape);
            var confidentialEvaluation = await confidentialGate.EvaluateForFolderAsync(
                request.ManagedTenantId,
                FoldersServerModule.MutateFilesCommandType,
                request.FolderId,
                correlationId: http.HttpContext is not null ? FolderHttpHeaderReader.ReadHeader(http.HttpContext, "X-Correlation-Id") : null,
                workspaceFilePolicyProtectionMode: policy.ProtectionMode,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!confidentialEvaluation.IsAdmitted) return new(WorkspacePathPolicyEvidenceDecision.Unavailable);
            var sensitivity = await sensitivities.ClassifyAsync(path, cancellationToken).ConfigureAwait(false);
            if (!policies.IsCurrent(policy) || sensitivity.Decision == WorkspaceFileSensitivityDecision.Unavailable)
                return new(WorkspacePathPolicyEvidenceDecision.Unavailable);
            if (sensitivity.Decision != WorkspaceFileSensitivityDecision.Allowed)
                return new(WorkspacePathPolicyEvidenceDecision.SymlinkEscape);
            var bindings = await store.ListAsync(http.HttpContext!.User,
                new(request.ManagedTenantId, "folders", request.FolderId, request.WorkspaceId), cancellationToken).ConfigureAwait(false);
            foreach (var binding in bindings)
            {
                var other = WorkspaceContentAuthority.MetadataPath(binding.Change.ResourceMetadata ?? new Dictionary<string, string>());
                string[] requested = path.NormalizedPath.Split('/'), existing = other.NormalizedPath.Split('/');
                for (int index = 0; index < Math.Min(requested.Length, existing.Length); index++)
                {
                    if (!requested[index].Equals(existing[index], StringComparison.OrdinalIgnoreCase)) break;
                    if (requested[index] != existing[index]) return new(WorkspacePathPolicyEvidenceDecision.CaseCollision);
                }
                // This namespace admits regular files only; it has no links, mounts, reparse entries or filesystem aliases.
                if (path.NormalizedPath.StartsWith(other.NormalizedPath + "/", StringComparison.OrdinalIgnoreCase)
                    || other.NormalizedPath.StartsWith(path.NormalizedPath + "/", StringComparison.OrdinalIgnoreCase))
                    return new(WorkspacePathPolicyEvidenceDecision.CaseCollision);
            }
            return policies.IsCurrent(policy)
                ? new(WorkspacePathPolicyEvidenceDecision.NoEscape) { PolicyVersion = policy.Version, PolicyDigest = policy.Digest }
                : new(WorkspacePathPolicyEvidenceDecision.Unavailable);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (UnauthorizedAccessException) { throw; }
        catch (Exception) { return new(WorkspacePathPolicyEvidenceDecision.Unavailable); }
    }
}
