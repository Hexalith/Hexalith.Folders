using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Queries.ProviderReadiness;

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
    ILogger<ConfidentialOperationPreAdmissionGate>? logger = null,
    IProviderReadinessBindingReader? bindingReader = null,
    IFolderRepository? folderRepository = null)
{
    private const string UnresolvedProviderBindingToken = "unresolved_provider_binding";

    private readonly IConfidentialOperationPolicySource _policySource =
        policySource ?? throw new ArgumentNullException(nameof(policySource));

    private readonly IConfidentialOperationCapabilityClassifier _classifier =
        classifier ?? throw new ArgumentNullException(nameof(classifier));

    /// <summary>
    /// Returns <see langword="true"/> when confidential mode is active for <paramref name="tenantId"/>
    /// and the canonical <c>file_path</c> field requires token-only persistence.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <param name="workspaceFilePolicyProtectionMode">Optional workspace file policy protection mode.</param>
    /// <returns><see langword="true"/> when file paths are confidential; otherwise <see langword="false"/>.</returns>
    internal bool IsFilePathConfidential(string tenantId, string? workspaceFilePolicyProtectionMode = null)
    {
        ConfidentialOperationPolicySnapshot policy = MergeWorkspaceFilePolicyProtectionMode(
            _policySource.ResolveForTenant(tenantId),
            workspaceFilePolicyProtectionMode);
        return policy.IsPolicyValid
            && policy.IsConfidentialModeActive
            && policy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.FilePath);
    }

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

        return ToProblemOrNull(result, correlationId, taskId, native);
    }

    /// <summary>
    /// Evaluates a folder-scoped or binding-scoped operation by resolving the target binding's actual
    /// provider family through <see cref="IFolderRepository"/> and <see cref="IProviderReadinessBindingReader"/>.
    /// Fails closed without substituting <see cref="ConfidentialOperationPolicySnapshot.DefaultProviderFamily"/>
    /// whenever a binding reference is present and cannot be resolved.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <param name="commandType">The canonical command type or operation identifier.</param>
    /// <param name="folderId">Optional target folder identifier used to locate a bound <c>ProviderBindingRef</c>.</param>
    /// <param name="correlationId">Optional request correlation identifier.</param>
    /// <param name="providerBindingRef">Optional explicit provider binding reference from the request or folded state.</param>
    /// <param name="workspaceFilePolicyProtectionMode">Optional OQ2 protection mode captured on content/native routes.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The fail-closed evaluation result.</returns>
    internal async Task<ConfidentialOperationEvaluationResult> EvaluateForFolderAsync(
        string tenantId,
        string commandType,
        string? folderId,
        string? correlationId,
        string? providerBindingRef = null,
        string? workspaceFilePolicyProtectionMode = null,
        CancellationToken cancellationToken = default)
    {
        ConfidentialOperationPolicySnapshot policy = _policySource.ResolveForTenant(tenantId);
        policy = MergeWorkspaceFilePolicyProtectionMode(policy, workspaceFilePolicyProtectionMode);

        if (!policy.IsConfidentialModeActive)
        {
            return _classifier.EvaluateCommand(commandType, policy);
        }

        string? resolvedProviderFamily = await ResolveProviderFamilyAsync(
            tenantId,
            folderId,
            providerBindingRef,
            correlationId,
            cancellationToken).ConfigureAwait(false);

        ConfidentialOperationEvaluationResult result = _classifier.EvaluateCommand(commandType, policy, resolvedProviderFamily);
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
    /// Enforces pre-admission capability classification for a command carrying an explicit
    /// <paramref name="providerBindingRef"/>, resolving the binding's actual provider family.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <param name="commandType">The canonical command type.</param>
    /// <param name="providerBindingRef">The target provider binding reference.</param>
    /// <param name="correlationId">The request correlation identifier.</param>
    /// <param name="taskId">Optional task identifier.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>An HTTP 422 Problem Details result on rejection, or <see langword="null"/> if admitted.</returns>
    internal async Task<IResult?> EnforceForBindingOrProblemAsync(
        string tenantId,
        string commandType,
        string? providerBindingRef,
        string? correlationId,
        string? taskId = null,
        CancellationToken cancellationToken = default)
    {
        ConfidentialOperationEvaluationResult result = await EvaluateForFolderAsync(
            tenantId,
            commandType,
            folderId: null,
            correlationId,
            providerBindingRef: providerBindingRef,
            workspaceFilePolicyProtectionMode: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ToProblemOrNull(result, correlationId, taskId, native: false);
    }

    /// <summary>
    /// Enforces pre-admission capability classification for a folder-scoped command by looking up
    /// the folder's bound <c>ProviderBindingRef</c> and resolving its actual provider family.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <param name="commandType">The canonical command type.</param>
    /// <param name="folderId">The target folder identifier.</param>
    /// <param name="correlationId">The request correlation identifier.</param>
    /// <param name="taskId">Optional task identifier.</param>
    /// <param name="native">Whether the request originates from a native workspace endpoint.</param>
    /// <param name="workspaceFilePolicyProtectionMode">Optional OQ2 protection mode captured on content/native routes.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>An HTTP 422 Problem Details result on rejection, or <see langword="null"/> if admitted.</returns>
    internal async Task<IResult?> EnforceForFolderOrProblemAsync(
        string tenantId,
        string commandType,
        string? folderId,
        string? correlationId,
        string? taskId = null,
        bool native = false,
        string? workspaceFilePolicyProtectionMode = null,
        CancellationToken cancellationToken = default)
    {
        ConfidentialOperationEvaluationResult result = await EvaluateForFolderAsync(
            tenantId,
            commandType,
            folderId,
            correlationId,
            providerBindingRef: null,
            workspaceFilePolicyProtectionMode: workspaceFilePolicyProtectionMode,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ToProblemOrNull(result, correlationId, taskId, native);
    }

    private async Task<string?> ResolveProviderFamilyAsync(
        string tenantId,
        string? folderId,
        string? explicitBindingRef,
        string? correlationId,
        CancellationToken cancellationToken)
    {
        string? bindingRef = explicitBindingRef;
        if (string.IsNullOrWhiteSpace(bindingRef) && !string.IsNullOrWhiteSpace(folderId) && folderRepository is not null)
        {
            bindingRef = TryReadFolderProviderBindingRef(tenantId, folderId, cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(bindingRef))
        {
            return null;
        }

        if (bindingReader is null)
        {
            return UnresolvedProviderBindingToken;
        }

        try
        {
            OrganizationProviderBinding? binding = await bindingReader
                .GetAsync(
                    new ProviderReadinessBindingReadRequest(
                        tenantId,
                        bindingRef,
                        string.IsNullOrWhiteSpace(correlationId) ? "confidential_binding_lookup" : correlationId),
                    cancellationToken)
                .ConfigureAwait(false);

            return binding is not null && !string.IsNullOrWhiteSpace(binding.ProviderKind)
                ? binding.ProviderKind
                : UnresolvedProviderBindingToken;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return UnresolvedProviderBindingToken;
        }
    }

    private string? TryReadFolderProviderBindingRef(string tenantId, string folderId, CancellationToken cancellationToken)
    {
        if (folderRepository is ActorFoldedFolderRepository actorRepository)
        {
            return actorRepository.TryRead(tenantId, folderId, out FolderState? actorState, out _)
                ? actorState?.ProviderBindingRef
                : null;
        }

        try
        {
            FolderStreamName streamName = folderRepository!.CreateStreamName(tenantId, folderId);
            FolderState state = folderRepository.Load(streamName, cancellationToken);
            return state?.ProviderBindingRef;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static IResult? ToProblemOrNull(
        ConfidentialOperationEvaluationResult result,
        string? correlationId,
        string? taskId,
        bool native)
    {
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

    internal static ConfidentialOperationPolicySnapshot MergeWorkspaceFilePolicyProtectionMode(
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
