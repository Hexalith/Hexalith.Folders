using Hexalith.Folders.Contracts.Confidentiality;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Hexalith.Folders.Server.Confidentiality;

/// <summary>
/// Server-wide pre-admission PD8 capability gate executed after authorization and strictly before
/// content upload, EventStore admission, or any durable write. Emits canonical HTTP 422
/// <c>confidential_operation_not_durable</c> Problem Details with metadata-only diagnostics.
/// </summary>
public sealed partial class ConfidentialOperationPreAdmissionGate(
    IConfidentialOperationPolicySource policySource,
    IConfidentialOperationCapabilityClassifier classifier,
    ILogger<ConfidentialOperationPreAdmissionGate>? logger = null)
{
    private readonly IConfidentialOperationPolicySource _policySource =
        policySource ?? throw new ArgumentNullException(nameof(policySource));

    private readonly IConfidentialOperationCapabilityClassifier _classifier =
        classifier ?? throw new ArgumentNullException(nameof(classifier));

    /// <summary>
    /// Evaluates whether <paramref name="commandType"/> may proceed to admission for <paramref name="tenantId"/>.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <param name="commandType">The canonical command type or operation identifier.</param>
    /// <param name="providerFamily">Optional provider family override.</param>
    /// <param name="workspaceFilePolicyProtectionMode">
    /// Optional OQ2 <c>WorkspaceFilePolicySnapshot.ProtectionMode</c> captured on content/native routes.
    /// </param>
    /// <returns>The fail-closed pre-admission evaluation decision.</returns>
    public ConfidentialOperationEvaluationResult Evaluate(
        string tenantId,
        string commandType,
        string? providerFamily = null,
        string? workspaceFilePolicyProtectionMode = null)
    {
        ConfidentialOperationPolicySnapshot policy = _policySource.ResolveForTenant(tenantId);
        policy = MergeWorkspaceFilePolicyProtectionMode(policy, workspaceFilePolicyProtectionMode);

        ConfidentialOperationEvaluationResult result = _classifier.EvaluateCommand(commandType, policy, providerFamily);
        if (!result.IsAdmitted && logger is not null)
        {
            LogPreAdmissionRefusal(
                logger,
                commandType,
                result.EffectiveClassification.ToWireValue(),
                result.ReasonCode,
                result.BlockingDescriptors.Count);
        }

        return result;
    }

    /// <summary>
    /// Evaluates the capability gate and returns canonical HTTP 422 <c>confidential_operation_not_durable</c>
    /// Problem Details when the operation must be rejected before admission, or <see langword="null"/> when admitted.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <param name="commandType">The canonical command type or operation identifier.</param>
    /// <param name="correlationId">The request correlation identifier.</param>
    /// <param name="taskId">Optional request task identifier (included only on native content problem envelopes).</param>
    /// <param name="native">Whether the request originates from a native workspace endpoint.</param>
    /// <param name="providerFamily">Optional provider family override.</param>
    /// <param name="workspaceFilePolicyProtectionMode">
    /// Optional OQ2 <c>WorkspaceFilePolicySnapshot.ProtectionMode</c> captured on content/native routes.
    /// </param>
    /// <returns>An HTTP 422 Problem Details result on rejection, or <see langword="null"/> if admitted.</returns>
    public IResult? EnforceOrProblem(
        string tenantId,
        string commandType,
        string? correlationId,
        string? taskId = null,
        bool native = false,
        string? providerFamily = null,
        string? workspaceFilePolicyProtectionMode = null)
    {
        ConfidentialOperationEvaluationResult result = Evaluate(
            tenantId,
            commandType,
            providerFamily,
            workspaceFilePolicyProtectionMode);

        if (result.IsAdmitted)
        {
            return null;
        }

        return native
            ? FoldersDomainServiceEndpoints.PrivateContentProblem(
                ConfidentialOperationEvaluationResult.ConfidentialOperationNotDurableReasonCode,
                correlationId,
                taskId)
            : FoldersDomainServiceEndpoints.ContentProblem(
                ConfidentialOperationEvaluationResult.ConfidentialOperationNotDurableReasonCode,
                correlationId);
    }

    private static ConfidentialOperationPolicySnapshot MergeWorkspaceFilePolicyProtectionMode(
        ConfidentialOperationPolicySnapshot policy,
        string? workspaceFilePolicyProtectionMode)
    {
        if (!policy.IsPolicyValid || string.IsNullOrEmpty(workspaceFilePolicyProtectionMode))
        {
            return policy;
        }

        if (string.Equals(
            workspaceFilePolicyProtectionMode,
            ConfidentialOperationPolicySnapshot.NonConfidentialProtectionMode,
            StringComparison.Ordinal))
        {
            return policy;
        }

        if (string.Equals(
            workspaceFilePolicyProtectionMode,
            ConfidentialOperationPolicySnapshot.ConfidentialCleartextRequiredProtectionMode,
            StringComparison.Ordinal))
        {
            return ConfidentialOperationPolicySnapshot.AllFieldsConfidential(
                policy.TenantId,
                policy.DefaultProviderFamily);
        }

        return ConfidentialOperationPolicySnapshot.InvalidConfiguration(
            policy.TenantId,
            "invalid_workspace_protection_mode");
    }

    [LoggerMessage(
        EventId = 12731,
        Level = LogLevel.Warning,
        Message = "Confidential operation rejected before admission. CommandType={CommandType}; Classification={Classification}; ReasonCode={ReasonCode}; BlockingDescriptorCount={BlockingDescriptorCount}.")]
    private static partial void LogPreAdmissionRefusal(
        ILogger logger,
        string commandType,
        string classification,
        string reasonCode,
        int blockingDescriptorCount);
}
