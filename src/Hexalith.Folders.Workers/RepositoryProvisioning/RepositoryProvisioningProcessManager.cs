using System.Security.Cryptography;
using System.Text;

using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Providers.RateLimiting;

namespace Hexalith.Folders.Workers.RepositoryProvisioning;

/// <summary>
/// Orchestrates asynchronous repository provisioning against the configured provider port while enforcing
/// idempotency admission, stream-state invariants, and fail-closed confidential capability checks.
/// </summary>
public sealed class RepositoryProvisioningProcessManager
{
    /// <summary>Checks host capacity after admission, before resolving a provider or its credentials.</summary>
    internal IProviderRateLimiter? RateLimiter { get; init; }

    /// <summary>Observes the admitted provider call, with no extra dispatch on the probe path.</summary>
    internal Observability.ReadinessObservations? Observations { get; init; }

    private readonly IFolderRepository _repository;
    private readonly IProviderCapabilityResolver _providerResolver;
    private readonly TimeProvider _timeProvider;
    private readonly IConfidentialOperationPolicySource? _confidentialPolicySource;
    private readonly IConfidentialOperationCapabilityClassifier _confidentialCapabilityClassifier;

    /// <summary>
    /// Initializes a new instance of the <see cref="RepositoryProvisioningProcessManager"/> class.
    /// </summary>
    /// <param name="repository">The folder aggregate repository.</param>
    /// <param name="providerResolver">The provider capability resolver.</param>
    /// <param name="timeProvider">Optional deterministic time provider.</param>
    /// <param name="confidentialPolicySource">Optional tenant confidential operation policy source.</param>
    /// <param name="confidentialCapabilityClassifier">Optional confidential operation capability classifier.</param>
    public RepositoryProvisioningProcessManager(
        IFolderRepository repository,
        IProviderCapabilityResolver providerResolver,
        TimeProvider? timeProvider = null,
        IConfidentialOperationPolicySource? confidentialPolicySource = null,
        IConfidentialOperationCapabilityClassifier? confidentialCapabilityClassifier = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _providerResolver = providerResolver ?? throw new ArgumentNullException(nameof(providerResolver));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _confidentialPolicySource = confidentialPolicySource;
        _confidentialCapabilityClassifier = confidentialCapabilityClassifier ?? new ProviderConfidentialCapabilityCatalog();
    }

    /// <summary>
    /// Processes a <see cref="RepositoryBindingRequested"/> event, failing closed before any provider call or
    /// stream append when confidential operation durability requirements are not met.
    /// </summary>
    /// <param name="requested">The repository binding request event.</param>
    /// <param name="context">The provisioning execution context.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The metadata-only provisioning result.</returns>
    public async Task<RepositoryProvisioningResult> HandleAsync(
        RepositoryBindingRequested requested,
        RepositoryProvisioningContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (!ContextMatchesRequested(requested, context)
            || context.IdempotencyAdmission is null
            || context.IdempotencyAdmission.Disposition != ProviderIdempotencyDisposition.Execute
            || string.IsNullOrWhiteSpace(requested.IdempotencyFingerprint)
            || string.IsNullOrWhiteSpace(context.IdempotencyAdmission.IntentFingerprint)
            || !string.Equals(
                context.IdempotencyAdmission.IntentFingerprint,
                requested.IdempotencyFingerprint,
                StringComparison.Ordinal)
            || !HasNoPriorOutcomeFields(context.IdempotencyAdmission))
        {
            return Result(RepositoryProvisioningResultCode.ContextMismatch, "repository_provisioning_context_mismatch", requested, null);
        }

        FolderStreamName streamName = _repository.CreateStreamName(requested.ManagedTenantId, requested.FolderId);
        FolderState state = _repository.Load(streamName);
        if (IsAlreadyProcessed(state, requested))
        {
            return Result(RepositoryProvisioningResultCode.AlreadyProcessed, "repository_provisioning_already_processed", requested, null);
        }

        if (!IsExpectedRequestedState(state, requested))
        {
            return Result(RepositoryProvisioningResultCode.StateUnavailable, "repository_binding_request_unavailable", requested, null);
        }

        if (_confidentialPolicySource is not null)
        {
            ConfidentialOperationPolicySnapshot confidentialPolicy = _confidentialPolicySource.ResolveForTenant(requested.ManagedTenantId);
            ConfidentialOperationEvaluationResult confidentialEvaluation = _confidentialCapabilityClassifier.EvaluateCommand(
                "Hexalith.Folders.Commands.CreateRepositoryBackedFolder",
                confidentialPolicy,
                context.ProviderFamily);
            if (!confidentialEvaluation.IsAdmitted)
            {
                return Result(
                    RepositoryProvisioningResultCode.Failed,
                    ConfidentialOperationEvaluationResult.ConfidentialOperationNotDurableReasonCode,
                    requested,
                    appendOutcome: null);
            }
        }

        // The transport debits actual attempts. A dry check here avoids resolving credentials
        // while exhausted without charging a successful creation twice.
        if (RateLimiter?.HasCapacity(requested.ManagedTenantId, context.ProviderFamily) == false)
        {
            return Result(
                RepositoryProvisioningResultCode.ProviderUnavailable,
                ProviderFailureCategory.ProviderRateLimited.ToCategoryCode(),
                requested,
                appendOutcome: null);
        }

        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        IGitProvider? provider;
        try
        {
            provider = await _providerResolver.ResolveAsync(
                context.ProviderFamily,
                context.ProviderKey,
                deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return Result(RepositoryProvisioningResultCode.ProviderUnavailable, "provider_timeout", requested, null);
        }

        if (provider is null)
        {
            return AppendOutcome(
                streamName,
                requested,
                RepositoryBindingFailedEvent(
                    requested,
                    ProviderFailureCategory.UnsupportedProviderCapability.ToCategoryCode()),
                RepositoryProvisioningResultCode.Failed);
        }

        ProviderRepositoryCreationRequest providerRequest = new(
            requested.ManagedTenantId,
            requested.OrganizationId,
            requested.ProviderBindingRef,
            context.CredentialReferenceId,
            requested.RepositoryBindingId,
            context.ProviderFamily,
            context.ProviderKey,
            context.TargetEvidence,
            context.CredentialModeRequirements,
            context.AuthorizationEvidence,
            requested.CorrelationId,
            requested.IdempotencyKey,
            context.IdempotencyAdmission,
            requested.RepositoryProfileRef);

        ProviderRepositoryCreationResult providerResult;
        try
        {
            providerResult = await provider.CreateRepositoryAsync(
                providerRequest,
                deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            // An IGitProvider maps post-dispatch ambiguity to a result itself, so a cancellation that
            // escapes the port did not reach dispatch and performed no mutation. Reporting it as an
            // unknown outcome would manufacture a reconciliation requirement AC9 does not call for.
            string reason = cancellationToken.IsCancellationRequested
                ? "operation_cancelled_before_dispatch"
                : "provider_timeout";
            providerResult = ProviderRepositoryCreationResult.Failure(
                providerRequest,
                ProviderFailureCategory.ProviderTransientFailure,
                reason);
        }
        catch (Exception)
        {
            providerResult = ProviderRepositoryCreationResult.Failure(
                providerRequest,
                ProviderFailureCategory.UnknownProviderOutcome,
                ProviderFailureCategory.UnknownProviderOutcome.ToCategoryCode());
        }

        if (!providerResult.EquivalentExisting && providerResult.ReasonCode != "operation_cancelled_before_dispatch")
        {
            Queries.ProviderReadiness.ProviderReadinessValidationService.ObserveAuthorizedOutcome(Observations,
                context.AuthorizationEvidence, providerResult.FailureCategory, providerResult.IsSuccess, _timeProvider.GetUtcNow());
        }

        (IFolderEvent Outcome, RepositoryProvisioningResultCode Code) mapped = MapProviderResult(requested, providerResult);
        return AppendOutcome(streamName, requested, mapped.Outcome, mapped.Code);
    }

    private RepositoryProvisioningResult AppendOutcome(
        FolderStreamName streamName,
        RepositoryBindingRequested requested,
        IFolderEvent outcome,
        RepositoryProvisioningResultCode successCode)
    {
        FolderAppendOutcome append = _repository.AppendIfFingerprintAbsent(
            streamName,
            outcome.IdempotencyKey,
            outcome.IdempotencyFingerprint,
            [outcome]);

        return append switch
        {
            FolderAppendOutcome.Appended => Result(successCode, "repository_provisioning_outcome_recorded", requested, append),
            FolderAppendOutcome.FingerprintMatched => Result(RepositoryProvisioningResultCode.AlreadyProcessed, "repository_provisioning_already_processed", requested, append),
            _ => Result(RepositoryProvisioningResultCode.AppendConflict, "repository_provisioning_append_conflict", requested, append),
        };
    }

    private (IFolderEvent Outcome, RepositoryProvisioningResultCode Code) MapProviderResult(
        RepositoryBindingRequested requested,
        ProviderRepositoryCreationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.IsSuccess)
        {
            return result.EquivalentExisting
                ? (RepositoryBindingReplayedEvent(requested, result), RepositoryProvisioningResultCode.Bound)
                : (RepositoryBoundEvent(requested), RepositoryProvisioningResultCode.Bound);
        }

        if (result.FailureCategory == ProviderFailureCategory.ReconciliationRequired)
        {
            return (
                ProviderOutcomeUnknownEvent(
                    requested,
                    reconciliationRequired: true,
                    result.CategoryCode),
                RepositoryProvisioningResultCode.ReconciliationRequired);
        }

        if (result.FailureCategory == ProviderFailureCategory.UnknownProviderOutcome)
        {
            return (
                ProviderOutcomeUnknownEvent(
                    requested,
                    reconciliationRequired: false,
                    result.CategoryCode),
                RepositoryProvisioningResultCode.UnknownProviderOutcome);
        }

        return (RepositoryBindingFailedEvent(requested, result.CategoryCode), RepositoryProvisioningResultCode.Failed);
    }

    private RepositoryBound RepositoryBoundEvent(RepositoryBindingRequested requested)
    {
        string idempotencyKey = OutcomeIdempotencyKey(requested);
        return new RepositoryBound(
            requested.ManagedTenantId,
            requested.OrganizationId,
            requested.FolderId,
            requested.RepositoryBindingId,
            requested.ProviderBindingRef,
            requested.CorrelationId,
            requested.TaskId,
            idempotencyKey,
            OutcomeFingerprint("repository_bound", requested, ProviderFailureCategory.None.ToCategoryCode()),
            _timeProvider.GetUtcNow());
    }

    private RepositoryBindingReplayed RepositoryBindingReplayedEvent(
        RepositoryBindingRequested requested,
        ProviderRepositoryCreationResult result)
    {
        string idempotencyKey = OutcomeIdempotencyKey(requested);
        return RepositoryBindingReplayed.Create(
            requested.ManagedTenantId,
            requested.OrganizationId,
            requested.FolderId,
            requested.RepositoryBindingId,
            requested.ProviderBindingRef,
            result.PriorSafeOutcomeFingerprint,
            result.PriorOperationReference,
            result.SafeTargetFingerprint,
            requested.CorrelationId,
            requested.TaskId,
            idempotencyKey,
            // Share the logical bound outcome fingerprint with RepositoryBoundEvent so concurrent
            // at-least-once delivery (Worker A commits RepositoryBound while racing Worker B observes
            // EquivalentExisting = true) resolves as FingerprintMatched / AlreadyProcessed instead of AppendConflict.
            OutcomeFingerprint("repository_bound", requested, ProviderFailureCategory.None.ToCategoryCode()),
            _timeProvider.GetUtcNow());
    }

    private RepositoryBindingFailed RepositoryBindingFailedEvent(
        RepositoryBindingRequested requested,
        string failureCategory)
    {
        string idempotencyKey = OutcomeIdempotencyKey(requested);
        return new RepositoryBindingFailed(
            requested.ManagedTenantId,
            requested.OrganizationId,
            requested.FolderId,
            requested.RepositoryBindingId,
            requested.ProviderBindingRef,
            failureCategory,
            requested.CorrelationId,
            requested.TaskId,
            idempotencyKey,
            OutcomeFingerprint("repository_binding_failed", requested, failureCategory),
            _timeProvider.GetUtcNow());
    }

    private ProviderOutcomeUnknown ProviderOutcomeUnknownEvent(
        RepositoryBindingRequested requested,
        bool reconciliationRequired,
        string outcomeCategory)
    {
        string idempotencyKey = OutcomeIdempotencyKey(requested);
        return new ProviderOutcomeUnknown(
            requested.ManagedTenantId,
            requested.OrganizationId,
            requested.FolderId,
            requested.RepositoryBindingId,
            requested.ProviderBindingRef,
            reconciliationRequired,
            outcomeCategory,
            requested.CorrelationId,
            requested.TaskId,
            idempotencyKey,
            OutcomeFingerprint(
                reconciliationRequired ? "repository_reconciliation_required" : "provider_outcome_unknown",
                requested,
                outcomeCategory),
            _timeProvider.GetUtcNow());
    }

    private static RepositoryProvisioningResult Result(
        RepositoryProvisioningResultCode code,
        string reasonCode,
        RepositoryBindingRequested requested,
        FolderAppendOutcome? appendOutcome)
        => new(
            code,
            reasonCode,
            requested.ManagedTenantId,
            requested.FolderId,
            requested.RepositoryBindingId,
            requested.ProviderBindingRef,
            appendOutcome);

    private static bool HasNoPriorOutcomeFields(ProviderIdempotencyAdmission admission)
        => admission.PriorSafeOutcomeFingerprint is null
            && admission.PriorReconciliationReference is null
            && admission.PriorOperationReference is null
            && admission.PriorOutcomeDisposition is null
            && admission.PriorFailureCategory == ProviderFailureCategory.None
            && admission.PriorReasonCode is null
            && admission.PriorRemediationCode is null
            && !admission.PriorRetryable
            && admission.PriorRetryAfter is null
            && admission.PriorCanonicalRepositoryId is null;

    private static bool ContextMatchesRequested(RepositoryBindingRequested requested, RepositoryProvisioningContext context)
        => string.Equals(context.ManagedTenantId, requested.ManagedTenantId, StringComparison.Ordinal)
            && string.Equals(context.OrganizationId, requested.OrganizationId, StringComparison.Ordinal)
            && string.Equals(context.ProviderBindingRef, requested.ProviderBindingRef, StringComparison.Ordinal);

    private static bool IsExpectedRequestedState(FolderState state, RepositoryBindingRequested requested)
        => state.IsCreated
            && state.RepositoryBindingState == FolderRepositoryBindingState.BindingRequested
            && string.Equals(state.RepositoryBindingId, requested.RepositoryBindingId, StringComparison.Ordinal)
            && string.Equals(state.ProviderBindingRef, requested.ProviderBindingRef, StringComparison.Ordinal);

    private static bool IsAlreadyProcessed(FolderState state, RepositoryBindingRequested requested)
        => state.IsCreated
            && state.RepositoryBindingState is FolderRepositoryBindingState.Bound
                or FolderRepositoryBindingState.Failed
                or FolderRepositoryBindingState.UnknownProviderOutcome
                or FolderRepositoryBindingState.ReconciliationRequired
            && string.Equals(state.RepositoryBindingId, requested.RepositoryBindingId, StringComparison.Ordinal)
            && string.Equals(state.ProviderBindingRef, requested.ProviderBindingRef, StringComparison.Ordinal);

    private static string OutcomeIdempotencyKey(RepositoryBindingRequested requested)
        => $"provisioning-{Sha256(
            requested.ManagedTenantId,
            requested.FolderId,
            requested.RepositoryBindingId,
            requested.ProviderBindingRef,
            requested.CorrelationId,
            requested.IdempotencyKey)[..32]}";

    private static string OutcomeFingerprint(
        string outcomeType,
        RepositoryBindingRequested requested,
        string category)
        => Sha256(
            "repository_provisioning_outcome_v1",
            outcomeType,
            requested.ManagedTenantId,
            requested.OrganizationId,
            requested.FolderId,
            requested.RepositoryBindingId,
            requested.ProviderBindingRef,
            requested.CorrelationId,
            requested.TaskId,
            requested.IdempotencyKey,
            category);

    private static string Sha256(params string?[] values)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string? value in values)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            hash.AppendData(BitConverter.GetBytes(bytes.Length));
            hash.AppendData(bytes);
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
}
