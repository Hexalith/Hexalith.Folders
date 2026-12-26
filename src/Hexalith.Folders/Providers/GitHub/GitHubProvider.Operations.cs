using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Providers.Shared;

namespace Hexalith.Folders.Providers.GitHub;

public sealed partial class GitHubProvider
{
    private const int MaximumChangeCount = 100;
    private const int MaximumFileBytes = 1024 * 1024;
    private const long MaximumAggregateContentBytes = 10L * 1024 * 1024;
    private static readonly TimeSpan OutcomeRecordingTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ReconciliationWindow = TimeSpan.FromMinutes(15);
    private static readonly HashSet<string> AllowedOperationReasonCodes = new(StringComparer.Ordinal)
    {
        ProviderDestinationProhibitedException.ReasonCode,
        "existing_equivalent",
        "github_authentication_required",
        "github_branch_protection_conflict",
        "github_client_creation_unavailable",
        "github_change_set_malformed",
        "github_commit_intent_malformed",
        "github_commit_outcome_unknown",
        "github_commit_ref_policy_denied",
        "github_commit_source_malformed",
        "github_commit_source_unavailable",
        "github_content_policy_invalid",
        "github_credential_resolution_unavailable",
        "github_credential_resolver_unconfigured",
        "github_evidence_temporarily_unavailable",
        "github_file_mutation_outcome_unknown",
        "github_file_mutation_ref_policy_denied",
        "github_file_mutation_source_malformed",
        "github_file_mutation_source_unavailable",
        "github_file_policy_evidence_stale_or_malformed",
        "github_malformed_response",
        "github_mutation_evidence_ambiguous",
        "github_mutation_intent_malformed",
        "github_mutation_outcome_unknown",
        "github_operation_cancelled_before_dispatch",
        "github_operation_outcome_store_unavailable",
        "github_operation_pending",
        "github_operation_reservation_invalidated",
        "github_operation_status_source_malformed",
        "github_operation_status_source_unavailable",
        "github_outcome_recording_failed",
        "github_path_policy_invalid",
        "github_permission_insufficient",
        "github_primary_rate_limited",
        "github_reconciliation_budget_exhausted",
        "github_reconciliation_checks_exhausted",
        "github_ref_head_conflict",
        "github_resource_hidden_or_missing",
        "github_response_limit_exceeded",
        "github_secondary_rate_limited",
        "github_server_unavailable",
        "github_status_evidence_conflicting",
        "github_status_evidence_malformed",
        "github_status_evidence_unavailable",
        "github_transport_outcome_unknown",
        "github_validation_failed",
        "idempotency_conflict",
        "idempotency_key_expired",
        "idempotency_key_not_allowed",
        "provider_commit_source_unconfigured",
        "provider_credential_reference_denied",
        "provider_credential_reference_missing",
        "provider_credential_secret_malformed",
        "provider_credential_store_unavailable",
        "provider_file_mutation_source_unconfigured",
        "provider_operation_outcome_store_unconfigured",
        "provider_operation_status_source_unconfigured",
        "provider_validation_failed",
        "reconciliation_required",
        "success",
    };

    private static readonly HashSet<string> AllowedOperationRemediationCodes = new(StringComparer.Ordinal)
    {
        "none",
        "provider_authentication_required_remediation",
        "provider_configuration_missing_remediation",
        "provider_conflict_remediation",
        "provider_failure_known_remediation",
        "provider_permission_insufficient_remediation",
        "provider_rate_limited_remediation",
        "provider_transient_failure_remediation",
        "provider_unavailable_remediation",
        "provider_validation_failed_remediation",
        "reconciliation_required_metadata_only",
        "reconciliation_required_remediation",
        "unknown_provider_outcome_remediation",
        "unsupported_provider_capability_remediation",
    };
    private static readonly IReadOnlyDictionary<string, ProviderFailureCategory> AllowedCredentialFailures =
        new Dictionary<string, ProviderFailureCategory>(StringComparer.Ordinal)
        {
            ["github_credential_resolution_unavailable"] = ProviderFailureCategory.ProviderUnavailable,
            ["github_credential_resolver_unconfigured"] = ProviderFailureCategory.ProviderConfigurationMissing,
            ["github_operation_cancelled_before_dispatch"] = ProviderFailureCategory.ProviderTransientFailure,
            ["provider_credential_reference_denied"] = ProviderFailureCategory.ProviderPermissionInsufficient,
            ["provider_credential_reference_missing"] = ProviderFailureCategory.ProviderConfigurationMissing,
            ["provider_credential_secret_malformed"] = ProviderFailureCategory.ProviderValidationFailed,
            ["provider_credential_store_unavailable"] = ProviderFailureCategory.ProviderUnavailable,
        };

    public async Task<ProviderFileMutationResult> StageFileChangesAsync(
        ProviderFileMutationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
        {
            return FileMutationFailure(request, ProviderFailureCategory.ProviderTransientFailure, "github_operation_cancelled_before_dispatch");
        }

        if (!TrySnapshotDeclaredRequest(request, out ProviderFileMutationRequest requestSnapshot))
        {
            return FileMutationFailure(request, ProviderFailureCategory.ProviderValidationFailed, "github_change_set_malformed");
        }

        request = requestSnapshot;

        (ProviderFailureCategory Category, string ReasonCode)? boundaryFailure = ValidateBoundary(request);
        if (boundaryFailure is { } failure)
        {
            return FileMutationFailure(request, failure.Category, failure.ReasonCode);
        }

        if (!GitHubCredentialModeValidator.TryGetSupportedMode(request.CredentialModeRequirements, out ProviderCredentialMode credentialMode, out string? credentialFailure))
        {
            return FileMutationFailure(request, ProviderFailureCategory.ProviderValidationFailed, credentialFailure ?? "provider_validation_failed");
        }

        if (!GitHubSafeTargetFingerprint.TryCreate(request, credentialMode, out ProviderTargetEvidence? safeTargetEvidence, out string? targetFailure))
        {
            return FileMutationFailure(request, ProviderFailureCategory.ProviderValidationFailed, SafeReason(targetFailure, "provider_validation_failed"));
        }

        string safeTargetFingerprint = safeTargetEvidence.Metadata["safe_target_fingerprint"];
        ProviderFileMutationResult? admissionResult = ReplayOrReject(request, safeTargetFingerprint);
        if (admissionResult is not null)
        {
            return admissionResult;
        }

        ProviderOperationSourceResolutionResult<ProviderFileMutationResolvedSource>? sourceResolution = await ResolveFileMutationSourceAsync(request, cancellationToken).ConfigureAwait(false);
        if (sourceResolution is null || !sourceResolution.IsSuccess || sourceResolution.Source is null)
        {
            return SourceFailure(request, sourceResolution, "github_file_mutation_source_unavailable");
        }

        if (!TrySnapshotResolvedSource(request, sourceResolution.Source, out ProviderFileMutationResolvedSource source))
        {
            return FileMutationFailure(request, ProviderFailureCategory.ProviderValidationFailed, "github_file_mutation_source_malformed");
        }

        if (!TryValidateResolvedSource(request, source, out string? sourceFailure))
        {
            return FileMutationFailure(request, ProviderFailureCategory.ProviderValidationFailed, sourceFailure ?? "github_file_mutation_source_malformed");
        }

        ProviderOperationReservationResult? reservation = await ReserveAsync(
            ProviderOperationCatalog.FileMutationSupport,
            request.IdempotencyAdmission,
            request.AuthorizationEvidence.Fingerprint,
            request.CorrelationId,
            cancellationToken).ConfigureAwait(false);
        ProviderFileMutationResult? reservationResult = MapReservation(request, safeTargetFingerprint, reservation);
        if (reservationResult is not null)
        {
            return reservationResult;
        }

        string operationReference = reservation!.OperationReference!;
        long generation = reservation.Generation;
        GitHubCredentialResolutionResult? credentialResult = await ResolveCredentialSafelyAsync(
            request.ManagedTenantId,
            request.OrganizationId,
            request.ProviderBindingRef,
            request.CredentialReferenceId,
            request.AuthorizationEvidence.Fingerprint,
            request.CorrelationId,
            credentialMode,
            cancellationToken).ConfigureAwait(false);
        if (credentialResult is null || !IsCredentialResultWellFormed(credentialResult))
        {
            await DisposeCredentialSafelyAsync(credentialResult?.Credential).ConfigureAwait(false);
            bool finalized = await FinalizeNoDispatchAsync(
                operationReference,
                generation,
                ProviderFailureCategory.ProviderUnavailable,
                "github_credential_resolution_unavailable").ConfigureAwait(false);
            return finalized
                ? FileMutationFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_credential_resolution_unavailable", operationReference: operationReference)
                : FileMutationFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_outcome_recording_failed", operationReference: operationReference);
        }

        if (!credentialResult.IsSuccess)
        {
            TimeSpan? retryAfter = SafeRetryAfter(credentialResult.FailureCategory, credentialResult.RetryAfter);
            bool finalized = await FinalizeNoDispatchAsync(operationReference, generation, credentialResult.FailureCategory, credentialResult.ReasonCode, retryAfter).ConfigureAwait(false);
            return finalized
                ? FileMutationFailure(request, credentialResult.FailureCategory, SafeReason(credentialResult.ReasonCode, "github_credential_resolution_unavailable"), retryAfter, operationReference)
                : FileMutationFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_outcome_recording_failed", operationReference: operationReference);
        }

        GitHubCredentialLease credential = credentialResult.Credential.ShouldNotBeNullForProvider();
        IGitHubApiClient? client = await CreateClientSafelyAsync(request.ManagedTenantId, request.ProviderBindingRef, request.CorrelationId, credentialMode, credential, cancellationToken).ConfigureAwait(false);
        if (client is null)
        {
            await credential.DisposeAsync().ConfigureAwait(false);
            bool finalized = await FinalizeNoDispatchAsync(operationReference, generation, ProviderFailureCategory.ProviderUnavailable, "github_client_creation_unavailable").ConfigureAwait(false);
            return finalized
                ? FileMutationFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_client_creation_unavailable", operationReference: operationReference)
                : FileMutationFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_outcome_recording_failed", operationReference: operationReference);
        }

        GitHubFileMutationResult? result;
        try
        {
            result = await client.StageFileChangesAsync(
                new GitHubFileMutationRequest(
                    source.Target,
                    source.Changes,
                    token => ValidateReservationAsync(operationReference, generation, request.IdempotencyAdmission.IntentFingerprint, token)),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            result = null;
        }
        finally
        {
            await credential.DisposeAsync().ConfigureAwait(false);
        }

        if (result is null)
        {
            await RecordUnknownAsync(operationReference, generation, "github_file_mutation_outcome_unknown").ConfigureAwait(false);
            return FileMutationUnknown(request, safeTargetFingerprint, operationReference, "github_file_mutation_outcome_unknown");
        }

        if (!IsFileMutationResultWellFormed(result))
        {
            await RecordUnknownAsync(operationReference, generation, "github_mutation_evidence_ambiguous").ConfigureAwait(false);
            return FileMutationUnknown(request, safeTargetFingerprint, operationReference, "github_mutation_evidence_ambiguous");
        }

        if (!result.IsSuccess)
        {
            (ProviderFailureCategory Category, string ReasonCode) mapped = GitHubFailureMapper.ToProviderOperationFailure(result.FailureCondition);
            if (result.AdmissionDenied || result.FailureCondition is GitHubApiFailureCondition.CancellationBeforeDispatch or GitHubApiFailureCondition.ReservationInvalidated
                || (result.FailureCondition == GitHubApiFailureCondition.EndpointDestinationProhibited && !result.PriorObjectWriteConfirmed))
            {
                bool finalized = await FinalizeNoDispatchAsync(operationReference, generation, mapped.Category, mapped.ReasonCode, result.RetryAfter).ConfigureAwait(false);
                return finalized
                    ? FileMutationFailure(request, mapped.Category, mapped.ReasonCode, result.RetryAfter, operationReference)
                    : FileMutationFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_outcome_recording_failed", operationReference: operationReference);
            }

            if (mapped.Category == ProviderFailureCategory.UnknownProviderOutcome)
            {
                await RecordUnknownAsync(operationReference, generation, mapped.ReasonCode).ConfigureAwait(false);
                return FileMutationUnknown(request, safeTargetFingerprint, operationReference, mapped.ReasonCode);
            }

            string safeFailureFingerprint = CreateFailureFingerprint(
                "hxf-github:v1:mutation-failure",
                request.AuthorizationEvidence.Fingerprint,
                operationReference,
                safeTargetFingerprint,
                request.IdempotencyAdmission.IntentFingerprint,
                mapped.Category,
                mapped.ReasonCode);
            bool knownFailureRecorded = await RecordKnownFailureAsync(operationReference, generation, mapped.Category, mapped.ReasonCode, safeFailureFingerprint, result.RetryAfter).ConfigureAwait(false);
            if (!knownFailureRecorded)
            {
                await RecordUnknownAsync(operationReference, generation, "github_outcome_recording_failed").ConfigureAwait(false);
                return FileMutationUnknown(request, safeTargetFingerprint, operationReference, "github_outcome_recording_failed");
            }

            return FileMutationFailure(request, mapped.Category, mapped.ReasonCode, result.RetryAfter, operationReference, safeTargetFingerprint: safeTargetFingerprint, safeOutcomeFingerprint: safeFailureFingerprint);
        }

        if (!ProviderGitOperationResolvedTarget.IsGitObjectId(result.TreeSha))
        {
            await RecordUnknownAsync(operationReference, generation, "github_mutation_evidence_ambiguous").ConfigureAwait(false);
            return FileMutationUnknown(request, safeTargetFingerprint, operationReference, "github_mutation_evidence_ambiguous");
        }

        string safeOutcomeFingerprint = GitHubProviderSafeOperationEvidence.Create(
            "hxf-github:v1:mutation-outcome",
            request.AuthorizationEvidence.Fingerprint,
            operationReference,
            safeTargetFingerprint,
            request.IdempotencyAdmission.IntentFingerprint,
            result.TreeSha);
        bool recorded = await RecordAsync(new ProviderOperationOutcomeRecord(
            operationReference,
            generation,
            ProviderOperationOutcomeKind.StagedTree,
            result.TreeSha,
            safeOutcomeFingerprint,
            ProviderFailureCategory.None,
            "success")).ConfigureAwait(false);
        if (!recorded)
        {
            await RecordUnknownAsync(operationReference, generation, "github_outcome_recording_failed").ConfigureAwait(false);
            return FileMutationUnknown(request, safeTargetFingerprint, operationReference, "github_outcome_recording_failed");
        }

        return new ProviderFileMutationResult(
            IsSuccess: true,
            EquivalentReplay: false,
            ProviderFailureCategory.None,
            ProviderFailureCategory.None.ToCategoryCode(),
            "success",
            "none",
            Retryable: false,
            RetryAfter: null,
            request.CorrelationId,
            safeTargetFingerprint,
            safeOutcomeFingerprint,
            operationReference,
            ReconciliationReference: null);
    }

    public async Task<ProviderCommitResult> CommitAsync(
        ProviderCommitRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
        {
            return CommitFailure(request, ProviderFailureCategory.ProviderTransientFailure, "github_operation_cancelled_before_dispatch");
        }

        (ProviderFailureCategory Category, string ReasonCode)? boundaryFailure = ValidateBoundary(request);
        if (boundaryFailure is { } failure)
        {
            return CommitFailure(request, failure.Category, failure.ReasonCode);
        }

        if (!GitHubCredentialModeValidator.TryGetSupportedMode(request.CredentialModeRequirements, out ProviderCredentialMode credentialMode, out string? credentialFailure))
        {
            return CommitFailure(request, ProviderFailureCategory.ProviderValidationFailed, credentialFailure ?? "provider_validation_failed");
        }

        if (!GitHubSafeTargetFingerprint.TryCreate(request, credentialMode, out ProviderTargetEvidence? safeTargetEvidence, out string? targetFailure))
        {
            return CommitFailure(request, ProviderFailureCategory.ProviderValidationFailed, SafeReason(targetFailure, "provider_validation_failed"));
        }

        string safeTargetFingerprint = safeTargetEvidence.Metadata["safe_target_fingerprint"];
        ProviderCommitResult? admissionResult = ReplayOrReject(request, safeTargetFingerprint);
        if (admissionResult is not null)
        {
            return admissionResult;
        }

        ProviderOperationSourceResolutionResult<ProviderCommitResolvedSource>? sourceResolution = await ResolveCommitSourceAsync(request, cancellationToken).ConfigureAwait(false);
        if (sourceResolution is null || !sourceResolution.IsSuccess || sourceResolution.Source is null)
        {
            return SourceFailure(request, sourceResolution, "github_commit_source_unavailable");
        }

        ProviderCommitResolvedSource source = sourceResolution.Source;
        if (!TryValidateResolvedSource(request, source, out string? sourceFailure))
        {
            return CommitFailure(request, ProviderFailureCategory.ProviderValidationFailed, sourceFailure ?? "github_commit_source_malformed");
        }

        ProviderOperationReservationResult? reservation = await ReserveAsync(
            ProviderOperationCatalog.CommitSupport,
            request.IdempotencyAdmission,
            request.AuthorizationEvidence.Fingerprint,
            request.CorrelationId,
            cancellationToken).ConfigureAwait(false);
        ProviderCommitResult? reservationResult = MapReservation(request, safeTargetFingerprint, reservation);
        if (reservationResult is not null)
        {
            return reservationResult;
        }

        string operationReference = reservation!.OperationReference!;
        long generation = reservation.Generation;
        GitHubCredentialResolutionResult? credentialResult = await ResolveCredentialSafelyAsync(
            request.ManagedTenantId,
            request.OrganizationId,
            request.ProviderBindingRef,
            request.CredentialReferenceId,
            request.AuthorizationEvidence.Fingerprint,
            request.CorrelationId,
            credentialMode,
            cancellationToken).ConfigureAwait(false);
        if (credentialResult is null || !IsCredentialResultWellFormed(credentialResult))
        {
            await DisposeCredentialSafelyAsync(credentialResult?.Credential).ConfigureAwait(false);
            bool finalized = await FinalizeNoDispatchAsync(
                operationReference,
                generation,
                ProviderFailureCategory.ProviderUnavailable,
                "github_credential_resolution_unavailable").ConfigureAwait(false);
            return finalized
                ? CommitFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_credential_resolution_unavailable", operationReference: operationReference)
                : CommitFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_outcome_recording_failed", operationReference: operationReference);
        }

        if (!credentialResult.IsSuccess)
        {
            TimeSpan? retryAfter = SafeRetryAfter(credentialResult.FailureCategory, credentialResult.RetryAfter);
            bool finalized = await FinalizeNoDispatchAsync(operationReference, generation, credentialResult.FailureCategory, credentialResult.ReasonCode, retryAfter).ConfigureAwait(false);
            return finalized
                ? CommitFailure(request, credentialResult.FailureCategory, SafeReason(credentialResult.ReasonCode, "github_credential_resolution_unavailable"), retryAfter, operationReference)
                : CommitFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_outcome_recording_failed", operationReference: operationReference);
        }

        GitHubCredentialLease credential = credentialResult.Credential.ShouldNotBeNullForProvider();
        IGitHubApiClient? client = await CreateClientSafelyAsync(request.ManagedTenantId, request.ProviderBindingRef, request.CorrelationId, credentialMode, credential, cancellationToken).ConfigureAwait(false);
        if (client is null)
        {
            await credential.DisposeAsync().ConfigureAwait(false);
            bool finalized = await FinalizeNoDispatchAsync(operationReference, generation, ProviderFailureCategory.ProviderUnavailable, "github_client_creation_unavailable").ConfigureAwait(false);
            return finalized
                ? CommitFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_client_creation_unavailable", operationReference: operationReference)
                : CommitFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_outcome_recording_failed", operationReference: operationReference);
        }

        GitHubCommitResult? result;
        try
        {
            result = await client.CommitAsync(
                new GitHubCommitRequest(
                    source.Target,
                    source.TreeSha,
                    source.CommitMessage,
                    token => ValidateReservationAsync(operationReference, generation, request.IdempotencyAdmission.IntentFingerprint, token),
                    commitSha => RecordCreatedCommitAsync(
                        operationReference,
                        generation,
                        commitSha,
                        CreateCreatedCommitFingerprint(request, source, safeTargetFingerprint, operationReference, commitSha))),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            result = null;
        }
        finally
        {
            await credential.DisposeAsync().ConfigureAwait(false);
        }

        if (result is null)
        {
            await RecordUnknownAsync(operationReference, generation, "github_commit_outcome_unknown").ConfigureAwait(false);
            return CommitUnknown(request, safeTargetFingerprint, operationReference, "github_commit_outcome_unknown");
        }

        if (!IsCommitResultWellFormed(result, source))
        {
            await RecordUnknownAsync(operationReference, generation, "github_mutation_evidence_ambiguous").ConfigureAwait(false);
            return CommitUnknown(request, safeTargetFingerprint, operationReference, "github_mutation_evidence_ambiguous");
        }

        if (!result.IsSuccess)
        {
            (ProviderFailureCategory Category, string ReasonCode) mapped = GitHubFailureMapper.ToProviderOperationFailure(result.FailureCondition);
            if ((result.AdmissionDenied && result.CreatedCommitSha is null)
                || result.FailureCondition is GitHubApiFailureCondition.CancellationBeforeDispatch or GitHubApiFailureCondition.ReservationInvalidated
                || (result.FailureCondition == GitHubApiFailureCondition.EndpointDestinationProhibited && result.CreatedCommitSha is null))
            {
                bool finalized = await FinalizeNoDispatchAsync(operationReference, generation, mapped.Category, mapped.ReasonCode, result.RetryAfter).ConfigureAwait(false);
                return finalized
                    ? CommitFailure(request, mapped.Category, mapped.ReasonCode, result.RetryAfter, operationReference)
                    : CommitFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_outcome_recording_failed", operationReference: operationReference);
            }

            if (mapped.Category == ProviderFailureCategory.UnknownProviderOutcome)
            {
                await RecordUnknownAsync(operationReference, generation, mapped.ReasonCode, result.CreatedCommitSha).ConfigureAwait(false);
                return CommitUnknown(request, safeTargetFingerprint, operationReference, mapped.ReasonCode);
            }

            string safeFailureFingerprint = CreateFailureFingerprint(
                "hxf-github:v1:commit-failure",
                request.AuthorizationEvidence.Fingerprint,
                operationReference,
                safeTargetFingerprint,
                request.IdempotencyAdmission.IntentFingerprint,
                mapped.Category,
                mapped.ReasonCode);
            bool knownFailureRecorded = await RecordKnownFailureAsync(operationReference, generation, mapped.Category, mapped.ReasonCode, safeFailureFingerprint, result.RetryAfter, result.CreatedCommitSha).ConfigureAwait(false);
            if (!knownFailureRecorded)
            {
                await RecordUnknownAsync(operationReference, generation, "github_outcome_recording_failed", result.CreatedCommitSha).ConfigureAwait(false);
                return CommitUnknown(request, safeTargetFingerprint, operationReference, "github_outcome_recording_failed");
            }

            return CommitFailure(request, mapped.Category, mapped.ReasonCode, result.RetryAfter, operationReference, safeTargetFingerprint: safeTargetFingerprint, safeOutcomeFingerprint: safeFailureFingerprint);
        }

        if (!ProviderGitOperationResolvedTarget.IsGitObjectId(result.CommitSha))
        {
            await RecordUnknownAsync(operationReference, generation, "github_mutation_evidence_ambiguous").ConfigureAwait(false);
            return CommitUnknown(request, safeTargetFingerprint, operationReference, "github_mutation_evidence_ambiguous");
        }

        string safeCommitFingerprint = GitHubProviderSafeOperationEvidence.Create(
            "hxf-github:v1:commit-outcome",
            request.AuthorizationEvidence.Fingerprint,
            operationReference,
            safeTargetFingerprint,
            request.IdempotencyAdmission.IntentFingerprint,
            result.CommitSha);
        bool recorded = await RecordAsync(new ProviderOperationOutcomeRecord(
            operationReference,
            generation,
            ProviderOperationOutcomeKind.RefUpdateConfirmed,
            result.CommitSha,
            safeCommitFingerprint,
            ProviderFailureCategory.None,
            "success")).ConfigureAwait(false);
        if (!recorded)
        {
            await RecordUnknownAsync(operationReference, generation, "github_outcome_recording_failed").ConfigureAwait(false);
            return CommitUnknown(request, safeTargetFingerprint, operationReference, "github_outcome_recording_failed");
        }

        return new ProviderCommitResult(
            IsSuccess: true,
            EquivalentReplay: false,
            ProviderFailureCategory.None,
            ProviderFailureCategory.None.ToCategoryCode(),
            "success",
            "none",
            Retryable: false,
            RetryAfter: null,
            request.CorrelationId,
            safeTargetFingerprint,
            safeCommitFingerprint,
            operationReference,
            ReconciliationReference: null);
    }

    public async Task<ProviderOperationStatusResult> GetOperationStatusAsync(
        ProviderOperationStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
        {
            return StatusFailure(request, ProviderFailureCategory.ProviderTransientFailure, "github_operation_cancelled_before_dispatch");
        }

        (ProviderFailureCategory Category, string ReasonCode)? boundaryFailure = ValidateBoundary(request);
        if (boundaryFailure is { } failure)
        {
            return StatusFailure(request, failure.Category, failure.ReasonCode);
        }

        if (!GitHubCredentialModeValidator.TryGetSupportedMode(request.CredentialModeRequirements, out ProviderCredentialMode credentialMode, out string? credentialFailure))
        {
            return StatusFailure(request, ProviderFailureCategory.ProviderValidationFailed, credentialFailure ?? "provider_validation_failed");
        }

        if (!GitHubSafeTargetFingerprint.TryCreate(request, credentialMode, out ProviderTargetEvidence? safeTargetEvidence, out string? targetFailure))
        {
            return StatusFailure(request, ProviderFailureCategory.ProviderValidationFailed, SafeReason(targetFailure, "provider_validation_failed"));
        }

        ProviderOperationSourceResolutionResult<ProviderOperationStatusResolvedSource>? sourceResolution = await ResolveStatusSourceAsync(request, cancellationToken).ConfigureAwait(false);
        if (sourceResolution is null || !sourceResolution.IsSuccess || sourceResolution.Source is null)
        {
            return SourceFailure(request, sourceResolution, "github_operation_status_source_unavailable");
        }

        ProviderOperationStatusResolvedSource source = sourceResolution.Source;
        if (!TryValidateResolvedSource(request, source, out string? sourceFailure))
        {
            return StatusFailure(request, ProviderFailureCategory.ProviderValidationFailed, sourceFailure ?? "github_operation_status_source_malformed");
        }

        GitHubCredentialResolutionResult? credentialResult = await ResolveCredentialSafelyAsync(
            request.ManagedTenantId,
            request.OrganizationId,
            request.ProviderBindingRef,
            request.CredentialReferenceId,
            request.AuthorizationEvidence.Fingerprint,
            request.CorrelationId,
            credentialMode,
            cancellationToken).ConfigureAwait(false);
        if (credentialResult is null || !IsCredentialResultWellFormed(credentialResult))
        {
            await DisposeCredentialSafelyAsync(credentialResult?.Credential).ConfigureAwait(false);
            return StatusFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_status_evidence_unavailable");
        }

        if (!credentialResult.IsSuccess)
        {
            return StatusFailure(
                request,
                credentialResult.FailureCategory,
                SafeReason(credentialResult.ReasonCode, "github_status_evidence_unavailable"),
                SafeRetryAfter(credentialResult.FailureCategory, credentialResult.RetryAfter));
        }

        GitHubCredentialLease credential = credentialResult.Credential.ShouldNotBeNullForProvider();
        IGitHubApiClient? client = await CreateClientSafelyAsync(request.ManagedTenantId, request.ProviderBindingRef, request.CorrelationId, credentialMode, credential, cancellationToken).ConfigureAwait(false);
        if (client is null)
        {
            await credential.DisposeAsync().ConfigureAwait(false);
            return StatusFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_status_evidence_unavailable");
        }

        GitHubOperationStatusResult? result;
        try
        {
            result = await client.GetOperationStatusAsync(
                new GitHubOperationStatusRequest(source.Target, source.IntendedCommitSha!),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            result = null;
        }
        finally
        {
            await credential.DisposeAsync().ConfigureAwait(false);
        }

        bool exhausted = request.CheckNumber == 5 || _timeProvider.GetUtcNow() - request.ReconciliationStartedAt >= ReconciliationWindow;
        if (result?.FailureCondition == GitHubApiFailureCondition.EndpointDestinationProhibited
            && IsStatusResultWellFormed(result, source))
        {
            return StatusFailure(request, ProviderFailureCategory.ProviderValidationFailed, ProviderDestinationProhibitedException.ReasonCode);
        }

        if (result is null || !IsStatusResultWellFormed(result, source) || !result.IsSuccess)
        {
            TimeSpan? retryAfter = result?.RetryAfter;
            return exhausted
                ? StatusFailure(request, ProviderFailureCategory.ReconciliationRequired, "github_reconciliation_checks_exhausted")
                : StatusUnavailable(request, retryAfter);
        }

        string safeObservedFingerprint = GitHubProviderSafeOperationEvidence.Create(
            "hxf-github:v1:status-observation",
            request.AuthorizationEvidence.Fingerprint,
            request.OperationReference,
            safeTargetEvidence.Metadata["safe_target_fingerprint"],
            result.ObservedFullRef,
            result.ObservedObjectType,
            result.ObservedSha,
            result.Status.ToString());
        if (result.Status == ProviderOperationStatusKind.Conflicting)
        {
            return new ProviderOperationStatusResult(
                IsSuccess: false,
                ProviderOperationStatusKind.Conflicting,
                ProviderFailureCategory.ReconciliationRequired,
                ProviderFailureCategory.ReconciliationRequired.ToCategoryCode(),
                "github_status_evidence_conflicting",
                "reconciliation_required_metadata_only",
                Retryable: false,
                RetryAfter: null,
                request.CorrelationId,
                request.CheckNumber,
                safeObservedFingerprint,
                request.OperationReference);
        }

        if (result.Status == ProviderOperationStatusKind.NotApplied && exhausted)
        {
            return StatusFailure(request, ProviderFailureCategory.ReconciliationRequired, "github_reconciliation_checks_exhausted", safeObservedFingerprint: safeObservedFingerprint);
        }

        return new ProviderOperationStatusResult(
            IsSuccess: true,
            result.Status,
            ProviderFailureCategory.None,
            ProviderFailureCategory.None.ToCategoryCode(),
            result.Status == ProviderOperationStatusKind.Confirmed ? "confirmed" : "not_applied",
            "none",
            Retryable: result.Status == ProviderOperationStatusKind.NotApplied,
            RetryAfter: null,
            request.CorrelationId,
            request.CheckNumber,
            safeObservedFingerprint,
            request.OperationReference);
    }

    private async Task<ProviderOperationSourceResolutionResult<ProviderFileMutationResolvedSource>?> ResolveFileMutationSourceAsync(ProviderFileMutationRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await _operationSourceResolver.ResolveFileMutationAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task<ProviderOperationSourceResolutionResult<ProviderCommitResolvedSource>?> ResolveCommitSourceAsync(ProviderCommitRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await _operationSourceResolver.ResolveCommitAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task<ProviderOperationSourceResolutionResult<ProviderOperationStatusResolvedSource>?> ResolveStatusSourceAsync(ProviderOperationStatusRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await _operationSourceResolver.ResolveStatusAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task<ProviderOperationReservationResult?> ReserveAsync(
        string operationKind,
        ProviderIdempotencyAdmission admission,
        string authorizationFingerprint,
        string correlationId,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _operationOutcomeStore.ReserveAsync(
                new ProviderOperationReservationRequest(operationKind, admission.IntentFingerprint, authorizationFingerprint, correlationId),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async ValueTask<bool> ValidateReservationAsync(string operationReference, long generation, string intentFingerprint, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        try
        {
            return await _operationOutcomeStore.ValidateAsync(
                new ProviderOperationReservationValidationRequest(operationReference, generation, intentFingerprint),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async ValueTask<bool> RecordCreatedCommitAsync(
        string operationReference,
        long generation,
        string commitSha,
        string safeOutcomeFingerprint)
        => await RecordAsync(new ProviderOperationOutcomeRecord(
            operationReference,
            generation,
            ProviderOperationOutcomeKind.CreatedCommit,
            commitSha,
            safeOutcomeFingerprint,
            ProviderFailureCategory.None,
            "success")).ConfigureAwait(false);

    private async ValueTask<bool> RecordAsync(ProviderOperationOutcomeRecord record)
    {
        try
        {
            using CancellationTokenSource timeout = new(OutcomeRecordingTimeout);
            return await _operationOutcomeStore.RecordAsync(record, timeout.Token).ConfigureAwait(false) == true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task<bool> RecordKnownFailureAsync(
        string operationReference,
        long generation,
        ProviderFailureCategory category,
        string reasonCode,
        string safeOutcomeFingerprint,
        TimeSpan? retryAfter,
        string? privateObjectId = null)
        => await RecordAsync(new ProviderOperationOutcomeRecord(
            operationReference,
            generation,
            ProviderOperationOutcomeKind.KnownTerminalFailure,
            ProviderGitOperationResolvedTarget.IsGitObjectId(privateObjectId) ? privateObjectId : null,
            safeOutcomeFingerprint,
            category,
            SafeReason(reasonCode, category.ToCategoryCode()),
            SafeRemediation(null, category),
            category.IsRetryableByDefault(),
            SafeRetryAfter(retryAfter))).ConfigureAwait(false);

    private async Task<bool> RecordUnknownAsync(
        string operationReference,
        long generation,
        string reasonCode,
        string? privateObjectId = null)
        => await RecordAsync(new ProviderOperationOutcomeRecord(
            operationReference,
            generation,
            ProviderOperationOutcomeKind.Unknown,
            PrivateObjectId: ProviderGitOperationResolvedTarget.IsGitObjectId(privateObjectId) ? privateObjectId : null,
            SafeOutcomeFingerprint: null,
            ProviderFailureCategory.UnknownProviderOutcome,
            SafeReason(reasonCode, "github_mutation_outcome_unknown"),
            "reconciliation_required_metadata_only",
            Retryable: false,
            RetryAfter: null,
            ReconciliationReference: operationReference)).ConfigureAwait(false);

    private async Task<bool> FinalizeNoDispatchAsync(
        string operationReference,
        long generation,
        ProviderFailureCategory category,
        string reasonCode,
        TimeSpan? retryAfter = null)
    {
        try
        {
            ProviderFailureCategory safeCategory = Enum.IsDefined(category)
                && category is not ProviderFailureCategory.None and not ProviderFailureCategory.UnknownProviderOutcome
                    ? category
                    : ProviderFailureCategory.ProviderUnavailable;
            TimeSpan? safeRetryAfter = SafeRetryAfter(safeCategory, retryAfter);
            using CancellationTokenSource timeout = new(OutcomeRecordingTimeout);
            return await _operationOutcomeStore.FinalizeNoDispatchAsync(new ProviderOperationOutcomeRecord(
                operationReference,
                generation,
                ProviderOperationOutcomeKind.NoDispatch,
                PrivateObjectId: null,
                SafeOutcomeFingerprint: null,
                safeCategory,
                SafeReason(reasonCode, safeCategory.ToCategoryCode()),
                SafeRemediation(null, safeCategory),
                safeCategory.IsRetryableByDefault(),
                safeRetryAfter), timeout.Token).ConfigureAwait(false) == true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool IsCredentialResultWellFormed(GitHubCredentialResolutionResult? result)
    {
        if (result is null)
        {
            return false;
        }

        bool hasUsableCredential = result.Credential is { AccessToken.Length: > 0 };
        if (result.IsSuccess)
        {
            return hasUsableCredential
                && result.FailureCategory == ProviderFailureCategory.None
                && string.Equals(result.ReasonCode, "success", StringComparison.Ordinal)
                && result.RetryAfter is null;
        }

        return result.Credential is null
            && Enum.IsDefined(result.FailureCategory)
            && result.FailureCategory is not ProviderFailureCategory.None and not ProviderFailureCategory.UnknownProviderOutcome
            && AllowedCredentialFailures.TryGetValue(result.ReasonCode, out ProviderFailureCategory expectedCategory)
            && result.FailureCategory == expectedCategory
            && (result.RetryAfter is null || SafeRetryAfter(result.RetryAfter) == result.RetryAfter);
    }

    private static async ValueTask DisposeCredentialSafelyAsync(GitHubCredentialLease? credential)
    {
        if (credential is null)
        {
            return;
        }

        try
        {
            await credential.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
    }

    private async Task<GitHubCredentialResolutionResult?> ResolveCredentialSafelyAsync(
        string managedTenantId,
        string organizationId,
        string providerBindingRef,
        string credentialReferenceId,
        string authorizationFingerprint,
        string correlationId,
        ProviderCredentialMode credentialMode,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _credentialResolver.ResolveAsync(new GitHubCredentialResolutionRequest(
                managedTenantId,
                organizationId,
                providerBindingRef,
                credentialReferenceId,
                credentialMode,
                authorizationFingerprint,
                correlationId), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return GitHubCredentialResolutionResult.Failure(
                ProviderFailureCategory.ProviderTransientFailure,
                "github_operation_cancelled_before_dispatch");
        }
        catch (Exception)
        {
            return GitHubCredentialResolutionResult.Failure(ProviderFailureCategory.ProviderUnavailable, "github_credential_resolution_unavailable");
        }
    }

    private async ValueTask<IGitHubApiClient?> CreateClientSafelyAsync(
        string managedTenantId,
        string providerBindingRef,
        string correlationId,
        ProviderCredentialMode credentialMode,
        GitHubCredentialLease credential,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _apiClientFactory.CreateAsync(new GitHubApiClientRequest(
                GitHubProviderConstants.ProductHeader,
                GitHubProviderConstants.RestApiVersion,
                credentialMode,
                providerBindingRef,
                correlationId,
                managedTenantId), credential, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static (ProviderFailureCategory Category, string ReasonCode)? ValidateBoundary(ProviderFileMutationRequest request)
    {
        (ProviderFailureCategory Category, string ReasonCode)? common = ValidateOperationBoundary(
            request.ProviderFamily, request.ProviderKey, request.ManagedTenantId, request.OrganizationId, request.FolderId,
            request.DelegatedTaskId, request.ProviderBindingRef, request.CredentialReferenceId, request.RepositoryBindingId,
            request.CorrelationId, request.TargetEvidence, request.AuthorizationEvidence, request.LockEvidence, request.RefPolicyEvidence);
        if (common is not null)
        {
            return common;
        }

        if (!request.RefPolicyEvidence.AllowsFileMutation)
        {
            return (ProviderFailureCategory.ProviderPermissionInsufficient, "github_file_mutation_ref_policy_denied");
        }

        if (request.FilePolicyEvidence is null
            || !IsFresh(request.FilePolicyEvidence.FreshnessClass)
            || !ProviderAdapterGuards.IsSafeFingerprint(request.FilePolicyEvidence.Fingerprint)
            || request.FilePolicyEvidence.MaximumFileBytes is <= 0 or > MaximumFileBytes
            || request.FilePolicyEvidence.MaximumChangeCount is <= 0 or > MaximumChangeCount)
        {
            return (ProviderFailureCategory.ReconciliationRequired, "github_file_policy_evidence_stale_or_malformed");
        }

        if (!ProviderAdapterGuards.IsSafeOpaqueValue(request.IdempotencyKey)
            || !IsOperationAdmissionWellFormed(request.IdempotencyAdmission)
            || !ProviderAdapterGuards.IsSafeFingerprint(request.SafeResolvedTargetFingerprint)
            || !ProviderAdapterGuards.IsSafeOperationReference(request.ChangeSetReference)
            || !ProviderAdapterGuards.IsSafeFingerprint(request.SafeChangeSetFingerprint)
            || request.Changes is null
            || request.Changes.Count is < 1 or > MaximumChangeCount
            || request.Changes.Count > request.FilePolicyEvidence.MaximumChangeCount)
        {
            return (ProviderFailureCategory.ProviderValidationFailed, "github_change_set_malformed");
        }

        HashSet<string> opaquePaths = new(StringComparer.Ordinal);
        for (int index = 0; index < request.Changes.Count; index++)
        {
            ProviderOrderedFileChange change = request.Changes[index];
            if (change is null
                || change.Sequence != index
                || !Enum.IsDefined(change.Kind)
                || change.ContentType != ProviderFileContentType.RegularFile
                || !ProviderAdapterGuards.IsSafeOperationReference(change.PathReference)
                || !opaquePaths.Add(change.PathReference)
                || !ProviderAdapterGuards.IsSafeFingerprint(change.SafePathFingerprint)
                || (change.Kind is ProviderFileChangeKind.Add or ProviderFileChangeKind.Change
                    && (!ProviderAdapterGuards.IsSafeOperationReference(change.ContentReference) || !ProviderAdapterGuards.IsSafeFingerprint(change.SafeContentFingerprint)))
                || (change.Kind == ProviderFileChangeKind.Remove && (change.ContentReference is not null || change.SafeContentFingerprint is not null))
                || !IsAllowedByPolicy(change.Kind, request.FilePolicyEvidence))
            {
                return (ProviderFailureCategory.ProviderValidationFailed, "github_change_set_malformed");
            }
        }

        return null;
    }

    private static (ProviderFailureCategory Category, string ReasonCode)? ValidateBoundary(ProviderCommitRequest request)
    {
        (ProviderFailureCategory Category, string ReasonCode)? common = ValidateOperationBoundary(
            request.ProviderFamily, request.ProviderKey, request.ManagedTenantId, request.OrganizationId, request.FolderId,
            request.DelegatedTaskId, request.ProviderBindingRef, request.CredentialReferenceId, request.RepositoryBindingId,
            request.CorrelationId, request.TargetEvidence, request.AuthorizationEvidence, request.LockEvidence, request.RefPolicyEvidence);
        if (common is not null)
        {
            return common;
        }

        if (!request.RefPolicyEvidence.AllowsCommit || !request.RefPolicyEvidence.AllowsNonForceUpdate)
        {
            return (ProviderFailureCategory.ProviderPermissionInsufficient, "github_commit_ref_policy_denied");
        }

        if (!ProviderAdapterGuards.IsSafeOpaqueValue(request.IdempotencyKey)
            || !IsOperationAdmissionWellFormed(request.IdempotencyAdmission)
            || !ProviderAdapterGuards.IsSafeFingerprint(request.SafeResolvedTargetFingerprint)
            || !ProviderAdapterGuards.IsSafeOperationReference(request.StagedChangeSetReference)
            || !ProviderAdapterGuards.IsSafeFingerprint(request.SafeStagedChangeSetFingerprint)
            || !ProviderAdapterGuards.IsSafeOperationReference(request.CommitMessageReference)
            || !ProviderAdapterGuards.IsSafeFingerprint(request.SafeCommitMessageFingerprint)
            || !ProviderAdapterGuards.IsSafeFingerprint(request.SafeExpectedHeadFingerprint))
        {
            return (ProviderFailureCategory.ProviderValidationFailed, "github_commit_intent_malformed");
        }

        return null;
    }

    private (ProviderFailureCategory Category, string ReasonCode)? ValidateBoundary(ProviderOperationStatusRequest request)
    {
        (ProviderFailureCategory Category, string ReasonCode)? common = ValidateOperationBoundary(
            request.ProviderFamily, request.ProviderKey, request.ManagedTenantId, request.OrganizationId, request.FolderId,
            request.DelegatedTaskId, request.ProviderBindingRef, request.CredentialReferenceId, request.RepositoryBindingId,
            request.CorrelationId, request.TargetEvidence, request.AuthorizationEvidence, request.LockEvidence, request.RefPolicyEvidence);
        if (common is not null)
        {
            return common;
        }

        if (request.IdempotencyKey is not null)
        {
            return (ProviderFailureCategory.ProviderValidationFailed, "idempotency_key_not_allowed");
        }

        if (!ProviderAdapterGuards.IsSafeOperationReference(request.OperationReference)
            || !ProviderAdapterGuards.IsSafeFingerprint(request.SafeResolvedTargetFingerprint)
            || !ProviderAdapterGuards.IsSafeFingerprint(request.SafeFullRefFingerprint)
            || !ProviderAdapterGuards.IsSafeFingerprint(request.SafeExpectedHeadFingerprint)
            || !ProviderAdapterGuards.IsSafeFingerprint(request.SafeIntendedCommitFingerprint)
            || !ProviderAdapterGuards.IsSafeFingerprint(request.SafeCheckWindowFingerprint))
        {
            return (ProviderFailureCategory.ProviderValidationFailed, "github_status_evidence_malformed");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (request.CheckNumber is < 1 or > 5
            || request.ReconciliationStartedAt > now
            || request.RequestedAt < request.ReconciliationStartedAt
            || request.RequestedAt > now.AddMinutes(1)
            || now - request.ReconciliationStartedAt >= ReconciliationWindow)
        {
            return (ProviderFailureCategory.ReconciliationRequired, "github_reconciliation_budget_exhausted");
        }

        if (!GitHubProviderSafeOperationEvidence.FixedTimeEquals(request.SafeCheckWindowFingerprint, GitHubOperationSourceBindings.CheckWindow(request)))
        {
            return (ProviderFailureCategory.ProviderValidationFailed, "github_status_evidence_malformed");
        }

        return null;
    }

    private static (ProviderFailureCategory Category, string ReasonCode)? ValidateOperationBoundary(
        string providerFamily,
        string providerKey,
        string managedTenantId,
        string organizationId,
        string folderId,
        string delegatedTaskId,
        string providerBindingRef,
        string credentialReferenceId,
        string repositoryBindingId,
        string correlationId,
        ProviderTargetEvidence targetEvidence,
        ProviderAuthorizationEvidenceSnapshot authorizationEvidence,
        ProviderOperationLockEvidence lockEvidence,
        ProviderRefPolicyEvidence refPolicyEvidence)
    {
        try
        {
            if (!string.Equals(ProviderIdentityIdentifier.Normalize(providerFamily), GitHubProviderConstants.ProviderFamily, StringComparison.Ordinal)
                || !string.Equals(ProviderIdentityIdentifier.Normalize(providerKey), GitHubProviderConstants.ProviderKey, StringComparison.Ordinal))
            {
                return (ProviderFailureCategory.UnsupportedProviderCapability, "unsupported_provider_family");
            }
        }
        catch (ArgumentException)
        {
            return (ProviderFailureCategory.ProviderValidationFailed, "provider_identity_malformed");
        }

        if (!ProviderAdapterGuards.IsSafeOpaqueValue(managedTenantId)
            || IsReservedTenant(managedTenantId)
            || !ProviderAdapterGuards.IsSafeOpaqueValue(organizationId)
            || !ProviderAdapterGuards.IsSafeOpaqueValue(folderId)
            || !ProviderAdapterGuards.IsSafeOpaqueValue(delegatedTaskId)
            || !ProviderAdapterGuards.IsSafeOperationReference(providerBindingRef)
            || !ProviderAdapterGuards.IsSafeOperationReference(credentialReferenceId)
            || !ProviderAdapterGuards.IsSafeOperationReference(repositoryBindingId)
            || !IsCanonicalUlid(correlationId)
            || targetEvidence is null
            || authorizationEvidence is null
            || lockEvidence is null
            || refPolicyEvidence is null)
        {
            return (ProviderFailureCategory.ProviderValidationFailed, "github_operation_evidence_malformed");
        }

        if (!IsFresh(authorizationEvidence.FreshnessClass) || !ProviderAdapterGuards.IsSafeOpaqueValue(authorizationEvidence.Fingerprint))
        {
            return (ProviderFailureCategory.ReconciliationRequired, "authorization_evidence_stale");
        }

        if (targetEvidence.IsStale)
        {
            return (ProviderFailureCategory.ReconciliationRequired, "target_evidence_stale");
        }

        if (!IsFresh(lockEvidence.FreshnessClass)
            || !ProviderAdapterGuards.IsSafeFingerprint(lockEvidence.Fingerprint)
            || !lockEvidence.IsOwnedByDelegatedTask
            || lockEvidence.IsRevoked)
        {
            return (ProviderFailureCategory.ProviderConflict, "canonical_lock_evidence_invalid");
        }

        if (!IsFresh(refPolicyEvidence.FreshnessClass) || !ProviderAdapterGuards.IsSafeFingerprint(refPolicyEvidence.Fingerprint))
        {
            return (ProviderFailureCategory.ReconciliationRequired, "ref_policy_evidence_stale_or_malformed");
        }

        return null;
    }

    private static bool TrySnapshotResolvedSource(
        ProviderFileMutationRequest request,
        ProviderFileMutationResolvedSource source,
        out ProviderFileMutationResolvedSource snapshot)
    {
        snapshot = null!;
        try
        {
            ProviderGitOperationResolvedTarget? target = source.Target;
            IReadOnlyList<ProviderResolvedFileChange>? sourceChanges = source.Changes;
            int sourceCount = sourceChanges?.Count ?? 0;
            int requestCount = request.Changes.Count;
            if (target is null
                || sourceChanges is null
                || sourceCount != requestCount
                || sourceCount is < 1 or > MaximumChangeCount)
            {
                return false;
            }

            ProviderResolvedFileChange[] changes = new ProviderResolvedFileChange[sourceCount];
            long aggregateBytes = 0;
            for (int index = 0; index < sourceCount; index++)
            {
                ProviderResolvedFileChange? change = sourceChanges[index];
                ReadOnlyMemory<byte> content = change?.Content ?? default;
                if (change is null
                    || content.Length > request.FilePolicyEvidence.MaximumFileBytes
                    || content.Length > MaximumFileBytes
                    || aggregateBytes > MaximumAggregateContentBytes - content.Length)
                {
                    return false;
                }

                aggregateBytes += content.Length;
                changes[index] = change with { Content = content.ToArray() };
            }

            snapshot = new ProviderFileMutationResolvedSource(target, Array.AsReadOnly(changes));
            return true;
        }
        catch (Exception)
        {
            snapshot = null!;
            return false;
        }
    }

    private static bool TrySnapshotDeclaredRequest(
        ProviderFileMutationRequest request,
        out ProviderFileMutationRequest snapshot)
    {
        snapshot = request;
        try
        {
            IReadOnlyList<ProviderOrderedFileChange>? declaredChanges = request.Changes;
            int count = declaredChanges?.Count ?? 0;
            if (declaredChanges is null || count is < 1 or > MaximumChangeCount)
            {
                return false;
            }

            ProviderOrderedFileChange[] changes = new ProviderOrderedFileChange[count];
            for (int index = 0; index < count; index++)
            {
                ProviderOrderedFileChange? change = declaredChanges[index];
                if (change is null)
                {
                    return false;
                }

                changes[index] = change with { };
            }

            snapshot = request with { Changes = Array.AsReadOnly(changes) };
            return true;
        }
        catch (Exception)
        {
            snapshot = request;
            return false;
        }
    }

    private static bool TryValidateResolvedSource(ProviderFileMutationRequest request, ProviderFileMutationResolvedSource source, out string? failureReason)
    {
        failureReason = "github_file_mutation_source_malformed";
        if (source.Target is null
            || !source.Target.TryValidate(out _)
            || source.Changes is null
            || source.Changes.Count != request.Changes.Count
            || !GitHubProviderSafeOperationEvidence.FixedTimeEquals(request.SafeResolvedTargetFingerprint, GitHubOperationSourceBindings.ResolvedTarget(request, source.Target)))
        {
            return false;
        }

        HashSet<string> paths = new(StringComparer.Ordinal);
        long aggregateBytes = 0;
        for (int index = 0; index < source.Changes.Count; index++)
        {
            ProviderResolvedFileChange resolved = source.Changes[index];
            ProviderOrderedFileChange declared = request.Changes[index];
            if (resolved is null
                || resolved.Sequence != index
                || resolved.Sequence != declared.Sequence
                || resolved.Kind != declared.Kind
                || resolved.ContentType != declared.ContentType
                || !IsSafeGitPath(resolved.Path)
                || !paths.Add(resolved.Path)
                || ProviderAdapterGuards.HasAncestorConflict(paths, resolved.Path)
                || resolved.Content.Length > request.FilePolicyEvidence.MaximumFileBytes
                || resolved.Content.Length > MaximumFileBytes
                || (resolved.Kind == ProviderFileChangeKind.Remove && !resolved.Content.IsEmpty))
            {
                return false;
            }

            if (aggregateBytes > MaximumAggregateContentBytes - resolved.Content.Length)
            {
                return false;
            }

            aggregateBytes += resolved.Content.Length;
        }

        for (int index = 0; index < source.Changes.Count; index++)
        {
            ProviderResolvedFileChange resolved = source.Changes[index];
            ProviderOrderedFileChange declared = request.Changes[index];
            if (!GitHubProviderSafeOperationEvidence.FixedTimeEquals(
                    declared.SafePathFingerprint,
                    GitHubOperationSourceBindings.Path(request, declared, resolved.Path))
                || (resolved.Kind is ProviderFileChangeKind.Add or ProviderFileChangeKind.Change
                    && !GitHubProviderSafeOperationEvidence.FixedTimeEquals(
                        declared.SafeContentFingerprint,
                        GitHubOperationSourceBindings.Content(request, declared, resolved.Content))))
            {
                return false;
            }
        }

        return GitHubProviderSafeOperationEvidence.FixedTimeEquals(request.SafeChangeSetFingerprint, GitHubOperationSourceBindings.ChangeSet(request, source.Changes));
    }

    private static bool TryValidateResolvedSource(ProviderCommitRequest request, ProviderCommitResolvedSource source, out string? failureReason)
    {
        failureReason = "github_commit_source_malformed";
        return source.Target is not null
            && source.Target.TryValidate(out _)
            && ProviderGitOperationResolvedTarget.IsGitObjectId(source.TreeSha)
            && !string.IsNullOrWhiteSpace(source.CommitMessage)
            && source.CommitMessage.Length <= 65536
            && ProviderGitOperationResolvedTarget.IsCanonicalUnicode(source.CommitMessage)
            && !source.CommitMessage.Contains('\0', StringComparison.Ordinal)
            && GitHubProviderSafeOperationEvidence.FixedTimeEquals(request.SafeResolvedTargetFingerprint, GitHubOperationSourceBindings.ResolvedTarget(request, source.Target))
            && GitHubProviderSafeOperationEvidence.FixedTimeEquals(request.SafeStagedChangeSetFingerprint, GitHubOperationSourceBindings.StagedTree(request, source.TreeSha))
            && GitHubProviderSafeOperationEvidence.FixedTimeEquals(request.SafeCommitMessageFingerprint, GitHubOperationSourceBindings.CommitMessage(request, source.CommitMessage))
            && GitHubProviderSafeOperationEvidence.FixedTimeEquals(request.SafeExpectedHeadFingerprint, GitHubOperationSourceBindings.ExpectedHead(request, source.Target.ExpectedHeadSha));
    }

    private static bool TryValidateResolvedSource(ProviderOperationStatusRequest request, ProviderOperationStatusResolvedSource source, out string? failureReason)
    {
        failureReason = "github_operation_status_source_malformed";
        return source.Target is not null
            && source.Target.TryValidate(out _)
            && ProviderGitOperationResolvedTarget.IsGitObjectId(source.IntendedCommitSha)
            && !string.Equals(source.IntendedCommitSha, source.Target.ExpectedHeadSha, StringComparison.OrdinalIgnoreCase)
            && GitHubProviderSafeOperationEvidence.FixedTimeEquals(request.SafeResolvedTargetFingerprint, GitHubOperationSourceBindings.ResolvedTarget(request, source.Target))
            && GitHubProviderSafeOperationEvidence.FixedTimeEquals(request.SafeFullRefFingerprint, GitHubOperationSourceBindings.FullRef(request, source.Target.FullRef))
            && GitHubProviderSafeOperationEvidence.FixedTimeEquals(request.SafeExpectedHeadFingerprint, GitHubOperationSourceBindings.ExpectedHead(request, source.Target.ExpectedHeadSha))
            && GitHubProviderSafeOperationEvidence.FixedTimeEquals(request.SafeIntendedCommitFingerprint, GitHubOperationSourceBindings.IntendedCommit(request, source.IntendedCommitSha!));
    }

    private static bool IsFileMutationResultWellFormed(GitHubFileMutationResult result)
        => result.IsSuccess
            ? result.FailureCondition == GitHubApiFailureCondition.None
                && !result.PriorObjectWriteConfirmed && !result.AdmissionDenied
                && result.RetryAfter is null
                && ProviderGitOperationResolvedTarget.IsGitObjectId(result.TreeSha)
            : Enum.IsDefined(result.FailureCondition)
                && result.FailureCondition != GitHubApiFailureCondition.None
                && result.TreeSha is null
                && (!result.AdmissionDenied
                    || result.FailureCondition is GitHubApiFailureCondition.PrimaryRateLimit
                        or GitHubApiFailureCondition.SecondaryRateLimit
                        or GitHubApiFailureCondition.ValidationFailure)
                && (!result.PriorObjectWriteConfirmed || result.FailureCondition == GitHubApiFailureCondition.EndpointDestinationProhibited)
                && (result.RetryAfter is null || SafeRetryAfter(result.RetryAfter) == result.RetryAfter);

    private static bool IsCommitResultWellFormed(
        GitHubCommitResult result,
        ProviderCommitResolvedSource source)
    {
        if (result.IsSuccess)
        {
            return result.FailureCondition == GitHubApiFailureCondition.None
                && !result.AdmissionDenied
                && result.RetryAfter is null
                && ProviderGitOperationResolvedTarget.IsGitObjectId(result.CommitSha)
                && !string.Equals(result.CommitSha, source.Target.ExpectedHeadSha, StringComparison.OrdinalIgnoreCase)
                && string.Equals(result.CommitSha, result.CreatedCommitSha, StringComparison.OrdinalIgnoreCase);
        }

        if (!Enum.IsDefined(result.FailureCondition)
            || result.FailureCondition == GitHubApiFailureCondition.None
            || result.CommitSha is not null
            || (result.AdmissionDenied
                && (result.CreatedCommitSha is not null
                    || result.FailureCondition is not (GitHubApiFailureCondition.PrimaryRateLimit
                        or GitHubApiFailureCondition.SecondaryRateLimit
                        or GitHubApiFailureCondition.ValidationFailure)))
            || (result.RetryAfter is not null && SafeRetryAfter(result.RetryAfter) != result.RetryAfter))
        {
            return false;
        }

        if (result.CreatedCommitSha is null)
        {
            return true;
        }

        return ProviderGitOperationResolvedTarget.IsGitObjectId(result.CreatedCommitSha)
            && result.FailureCondition is GitHubApiFailureCondition.AuthenticationRequired
                or GitHubApiFailureCondition.PermissionInsufficient
                or GitHubApiFailureCondition.NotFoundOrHidden
                or GitHubApiFailureCondition.BranchProtectionConflict
                or GitHubApiFailureCondition.OutcomeRecordingFailed
                or GitHubApiFailureCondition.EndpointDestinationProhibited
                or GitHubApiFailureCondition.TimeoutDuringMutation
                or GitHubApiFailureCondition.AmbiguousMutationResponse
                or GitHubApiFailureCondition.UnexpectedTransportFailure;
    }

    private static bool IsStatusResultWellFormed(
        GitHubOperationStatusResult result,
        ProviderOperationStatusResolvedSource source)
    {
        if (!result.IsSuccess)
        {
            return result.Status == ProviderOperationStatusKind.Unavailable
                && Enum.IsDefined(result.FailureCondition)
                && result.FailureCondition != GitHubApiFailureCondition.None
                && result.ObservedSha is null
                && result.ObservedFullRef is null
                && result.ObservedObjectType is null
                && (result.RetryAfter is null || SafeRetryAfter(result.RetryAfter) == result.RetryAfter);
        }

        if (result.FailureCondition != GitHubApiFailureCondition.None
            || result.RetryAfter is not null
            || !Enum.IsDefined(result.Status)
            || result.Status == ProviderOperationStatusKind.Unavailable)
        {
            return false;
        }

        if (result.Status == ProviderOperationStatusKind.Confirmed)
        {
            return string.Equals(result.ObservedFullRef, source.Target.FullRef, StringComparison.Ordinal)
                && string.Equals(result.ObservedObjectType, "commit", StringComparison.Ordinal)
                && string.Equals(result.ObservedSha, source.IntendedCommitSha, StringComparison.OrdinalIgnoreCase);
        }

        if (result.Status == ProviderOperationStatusKind.NotApplied)
        {
            return string.Equals(result.ObservedFullRef, source.Target.FullRef, StringComparison.Ordinal)
                && string.Equals(result.ObservedObjectType, "commit", StringComparison.Ordinal)
                && string.Equals(result.ObservedSha, source.Target.ExpectedHeadSha, StringComparison.OrdinalIgnoreCase);
        }

        return result.Status == ProviderOperationStatusKind.Conflicting
            && IsSafeStatusEvidence(result.ObservedFullRef, result.ObservedObjectType, result.ObservedSha)
            && !(string.Equals(result.ObservedFullRef, source.Target.FullRef, StringComparison.Ordinal)
                && string.Equals(result.ObservedObjectType, "commit", StringComparison.Ordinal)
                && (string.Equals(result.ObservedSha, source.Target.ExpectedHeadSha, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(result.ObservedSha, source.IntendedCommitSha, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool IsSafeStatusEvidence(string? fullRef, string? objectType, string? sha)
        => (fullRef is null || fullRef is { Length: > 0 and <= 4096 } && !fullRef.Any(char.IsControl))
            && (objectType is null || objectType is { Length: > 0 and <= 32 } && objectType.All(static character => char.IsAsciiLetter(character) || character == '-'))
            && (sha is null || ProviderGitOperationResolvedTarget.IsGitObjectId(sha));

    private static string CreateCreatedCommitFingerprint(
        ProviderCommitRequest request,
        ProviderCommitResolvedSource source,
        string safeTargetFingerprint,
        string operationReference,
        string commitSha)
        => GitHubProviderSafeOperationEvidence.Create(
            "hxf-github:v1:created-commit",
            request.AuthorizationEvidence.Fingerprint,
            operationReference,
            safeTargetFingerprint,
            request.IdempotencyAdmission.IntentFingerprint,
            source.TreeSha,
            source.Target.ExpectedHeadSha,
            source.CommitMessage,
            commitSha);

    private static ProviderFileMutationResult? ReplayOrReject(ProviderFileMutationRequest request, string safeTargetFingerprint)
    {
        if (GitHubReplayAdmissionClassifier.RequiresReplay(request.IdempotencyAdmission.Disposition))
        {
            return Replay(request, safeTargetFingerprint, request.IdempotencyAdmission);
        }

        (ProviderFailureCategory Category, string ReasonCode)? rejection = GitHubReplayAdmissionClassifier.ClassifyRejection(request.IdempotencyAdmission.Disposition);
        return rejection is null ? null : FileMutationFailure(request, rejection.Value.Category, rejection.Value.ReasonCode);
    }

    private static ProviderCommitResult? ReplayOrReject(ProviderCommitRequest request, string safeTargetFingerprint)
    {
        if (GitHubReplayAdmissionClassifier.RequiresReplay(request.IdempotencyAdmission.Disposition))
        {
            return Replay(request, safeTargetFingerprint, request.IdempotencyAdmission);
        }

        (ProviderFailureCategory Category, string ReasonCode)? rejection = GitHubReplayAdmissionClassifier.ClassifyRejection(request.IdempotencyAdmission.Disposition);
        return rejection is null ? null : CommitFailure(request, rejection.Value.Category, rejection.Value.ReasonCode);
    }

    private static ProviderFileMutationResult Replay(ProviderFileMutationRequest request, string safeTargetFingerprint, ProviderIdempotencyAdmission admission)
        => admission.PriorOutcomeDisposition switch
        {
            ProviderPriorOutcomeDisposition.Success => new ProviderFileMutationResult(true, true, ProviderFailureCategory.None, ProviderFailureCategory.None.ToCategoryCode(), "existing_equivalent", "none", false, null, request.CorrelationId, safeTargetFingerprint, admission.PriorSafeOutcomeFingerprint, admission.PriorOperationReference, null),
            ProviderPriorOutcomeDisposition.Unknown => new ProviderFileMutationResult(false, true, ProviderFailureCategory.UnknownProviderOutcome, ProviderFailureCategory.UnknownProviderOutcome.ToCategoryCode(), SafeReason(admission.PriorReasonCode, "github_mutation_outcome_unknown"), "reconciliation_required_metadata_only", false, null, request.CorrelationId, safeTargetFingerprint, admission.PriorSafeOutcomeFingerprint, admission.PriorOperationReference, admission.PriorReconciliationReference),
            _ => FileMutationFailure(request, admission.PriorFailureCategory, admission.PriorReasonCode!, admission.PriorRetryAfter, admission.PriorOperationReference, true, admission.PriorRemediationCode, admission.PriorRetryable, safeTargetFingerprint, admission.PriorSafeOutcomeFingerprint),
        };

    private static ProviderCommitResult Replay(ProviderCommitRequest request, string safeTargetFingerprint, ProviderIdempotencyAdmission admission)
        => admission.PriorOutcomeDisposition switch
        {
            ProviderPriorOutcomeDisposition.Success => new ProviderCommitResult(true, true, ProviderFailureCategory.None, ProviderFailureCategory.None.ToCategoryCode(), "existing_equivalent", "none", false, null, request.CorrelationId, safeTargetFingerprint, admission.PriorSafeOutcomeFingerprint, admission.PriorOperationReference, null),
            ProviderPriorOutcomeDisposition.Unknown => new ProviderCommitResult(false, true, ProviderFailureCategory.UnknownProviderOutcome, ProviderFailureCategory.UnknownProviderOutcome.ToCategoryCode(), SafeReason(admission.PriorReasonCode, "github_commit_outcome_unknown"), "reconciliation_required_metadata_only", false, null, request.CorrelationId, safeTargetFingerprint, admission.PriorSafeOutcomeFingerprint, admission.PriorOperationReference, admission.PriorReconciliationReference),
            _ => CommitFailure(request, admission.PriorFailureCategory, admission.PriorReasonCode!, admission.PriorRetryAfter, admission.PriorOperationReference, true, admission.PriorRemediationCode, admission.PriorRetryable, safeTargetFingerprint, admission.PriorSafeOutcomeFingerprint),
        };

    private static ProviderFileMutationResult? MapReservation(ProviderFileMutationRequest request, string safeTargetFingerprint, ProviderOperationReservationResult? reservation)
    {
        if (reservation is null)
        {
            return FileMutationFailure(request, ProviderFailureCategory.ProviderConfigurationMissing, "github_operation_outcome_store_unavailable");
        }

        if (!IsReservationWellFormed(reservation))
        {
            return FileMutationFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_operation_outcome_store_unavailable");
        }

        if (reservation.Disposition == ProviderOperationReservationDisposition.Unavailable)
        {
            return FileMutationFailure(request, reservation.FailureCategory, SafeReason(reservation.ReasonCode, "github_operation_outcome_store_unavailable"));
        }

        if (reservation.Disposition == ProviderOperationReservationDisposition.Acquired
            && ProviderAdapterGuards.IsSafeOperationReference(reservation.OperationReference)
            && reservation.Generation > 0)
        {
            return null;
        }

        return reservation.Disposition switch
        {
            ProviderOperationReservationDisposition.Pending => FileMutationUnknown(request, safeTargetFingerprint, reservation.OperationReference!, "github_operation_pending"),
            ProviderOperationReservationDisposition.ReplaySuccess => new ProviderFileMutationResult(true, true, ProviderFailureCategory.None, ProviderFailureCategory.None.ToCategoryCode(), "existing_equivalent", "none", false, null, request.CorrelationId, safeTargetFingerprint, reservation.SafeOutcomeFingerprint, reservation.OperationReference, null),
            ProviderOperationReservationDisposition.ReplayUnknown => new ProviderFileMutationResult(false, true, ProviderFailureCategory.UnknownProviderOutcome, ProviderFailureCategory.UnknownProviderOutcome.ToCategoryCode(), SafeReason(reservation.ReasonCode, "github_mutation_outcome_unknown"), "reconciliation_required_metadata_only", false, null, request.CorrelationId, safeTargetFingerprint, reservation.SafeOutcomeFingerprint, reservation.OperationReference, reservation.ReconciliationReference ?? reservation.OperationReference),
            ProviderOperationReservationDisposition.ReplayKnownFailure => FileMutationFailure(request, reservation.FailureCategory, reservation.ReasonCode!, reservation.RetryAfter, reservation.OperationReference, true, reservation.RemediationCode, reservation.Retryable, safeTargetFingerprint, reservation.SafeOutcomeFingerprint),
            ProviderOperationReservationDisposition.Conflict => FileMutationFailure(request, ProviderFailureCategory.ProviderConflict, "idempotency_conflict", operationReference: reservation.OperationReference),
            _ => FileMutationFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_operation_outcome_store_unavailable"),
        };
    }

    private static ProviderCommitResult? MapReservation(ProviderCommitRequest request, string safeTargetFingerprint, ProviderOperationReservationResult? reservation)
    {
        if (reservation is null)
        {
            return CommitFailure(request, ProviderFailureCategory.ProviderConfigurationMissing, "github_operation_outcome_store_unavailable");
        }

        if (!IsReservationWellFormed(reservation))
        {
            return CommitFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_operation_outcome_store_unavailable");
        }

        if (reservation.Disposition == ProviderOperationReservationDisposition.Unavailable)
        {
            return CommitFailure(request, reservation.FailureCategory, SafeReason(reservation.ReasonCode, "github_operation_outcome_store_unavailable"));
        }

        if (reservation.Disposition == ProviderOperationReservationDisposition.Acquired
            && ProviderAdapterGuards.IsSafeOperationReference(reservation.OperationReference)
            && reservation.Generation > 0)
        {
            return null;
        }

        return reservation.Disposition switch
        {
            ProviderOperationReservationDisposition.Pending => CommitUnknown(request, safeTargetFingerprint, reservation.OperationReference!, "github_operation_pending"),
            ProviderOperationReservationDisposition.ReplaySuccess => new ProviderCommitResult(true, true, ProviderFailureCategory.None, ProviderFailureCategory.None.ToCategoryCode(), "existing_equivalent", "none", false, null, request.CorrelationId, safeTargetFingerprint, reservation.SafeOutcomeFingerprint, reservation.OperationReference, null),
            ProviderOperationReservationDisposition.ReplayUnknown => new ProviderCommitResult(false, true, ProviderFailureCategory.UnknownProviderOutcome, ProviderFailureCategory.UnknownProviderOutcome.ToCategoryCode(), SafeReason(reservation.ReasonCode, "github_commit_outcome_unknown"), "reconciliation_required_metadata_only", false, null, request.CorrelationId, safeTargetFingerprint, reservation.SafeOutcomeFingerprint, reservation.OperationReference, reservation.ReconciliationReference ?? reservation.OperationReference),
            ProviderOperationReservationDisposition.ReplayKnownFailure => CommitFailure(request, reservation.FailureCategory, reservation.ReasonCode!, reservation.RetryAfter, reservation.OperationReference, true, reservation.RemediationCode, reservation.Retryable, safeTargetFingerprint, reservation.SafeOutcomeFingerprint),
            ProviderOperationReservationDisposition.Conflict => CommitFailure(request, ProviderFailureCategory.ProviderConflict, "idempotency_conflict", operationReference: reservation.OperationReference),
            _ => CommitFailure(request, ProviderFailureCategory.ProviderUnavailable, "github_operation_outcome_store_unavailable"),
        };
    }

    private static ProviderFileMutationResult SourceFailure(ProviderFileMutationRequest request, ProviderOperationSourceResolutionResult<ProviderFileMutationResolvedSource>? resolution, string fallback)
        => FileMutationFailure(request, resolution?.GetSafeFailureCategory(ProviderFailureCategory.ProviderUnavailable) ?? ProviderFailureCategory.ProviderUnavailable, resolution?.GetSafeReasonCode(fallback) ?? fallback, resolution?.SafeRetryAfter);

    private static ProviderCommitResult SourceFailure(ProviderCommitRequest request, ProviderOperationSourceResolutionResult<ProviderCommitResolvedSource>? resolution, string fallback)
        => CommitFailure(request, resolution?.GetSafeFailureCategory(ProviderFailureCategory.ProviderUnavailable) ?? ProviderFailureCategory.ProviderUnavailable, resolution?.GetSafeReasonCode(fallback) ?? fallback, resolution?.SafeRetryAfter);

    private static ProviderOperationStatusResult SourceFailure(ProviderOperationStatusRequest request, ProviderOperationSourceResolutionResult<ProviderOperationStatusResolvedSource>? resolution, string fallback)
        => StatusFailure(request, resolution?.GetSafeFailureCategory(ProviderFailureCategory.ProviderUnavailable) ?? ProviderFailureCategory.ProviderUnavailable, resolution?.GetSafeReasonCode(fallback) ?? fallback, resolution?.SafeRetryAfter);

    private static ProviderFileMutationResult FileMutationUnknown(ProviderFileMutationRequest request, string safeTargetFingerprint, string operationReference, string reasonCode)
        => new(false, false, ProviderFailureCategory.UnknownProviderOutcome, ProviderFailureCategory.UnknownProviderOutcome.ToCategoryCode(), SafeReason(reasonCode, "github_mutation_outcome_unknown"), "reconciliation_required_metadata_only", false, null, request.CorrelationId, safeTargetFingerprint, null, ProviderAdapterGuards.IsSafeOperationReference(operationReference) ? operationReference : null, ProviderAdapterGuards.IsSafeOperationReference(operationReference) ? operationReference : null);

    private static ProviderCommitResult CommitUnknown(ProviderCommitRequest request, string safeTargetFingerprint, string operationReference, string reasonCode)
        => new(false, false, ProviderFailureCategory.UnknownProviderOutcome, ProviderFailureCategory.UnknownProviderOutcome.ToCategoryCode(), SafeReason(reasonCode, "github_commit_outcome_unknown"), "reconciliation_required_metadata_only", false, null, request.CorrelationId, safeTargetFingerprint, null, ProviderAdapterGuards.IsSafeOperationReference(operationReference) ? operationReference : null, ProviderAdapterGuards.IsSafeOperationReference(operationReference) ? operationReference : null);

    private static ProviderFileMutationResult FileMutationFailure(ProviderFileMutationRequest request, ProviderFailureCategory category, string reasonCode, TimeSpan? retryAfter = null, string? operationReference = null, bool equivalentReplay = false, string? remediationCode = null, bool? retryable = null, string? safeTargetFingerprint = null, string? safeOutcomeFingerprint = null)
        => new(false, equivalentReplay, category, category.ToCategoryCode(), SafeReason(reasonCode, category.ToCategoryCode()), SafeRemediation(remediationCode, category), retryable ?? category.IsRetryableByDefault(), SafeRetryAfter(retryAfter), request.CorrelationId, ProviderAdapterGuards.IsSafeFingerprint(safeTargetFingerprint) ? safeTargetFingerprint : null, ProviderAdapterGuards.IsSafeFingerprint(safeOutcomeFingerprint) ? safeOutcomeFingerprint : null, ProviderAdapterGuards.IsSafeOperationReference(operationReference) ? operationReference : null, null);

    private static ProviderCommitResult CommitFailure(ProviderCommitRequest request, ProviderFailureCategory category, string reasonCode, TimeSpan? retryAfter = null, string? operationReference = null, bool equivalentReplay = false, string? remediationCode = null, bool? retryable = null, string? safeTargetFingerprint = null, string? safeOutcomeFingerprint = null)
        => new(false, equivalentReplay, category, category.ToCategoryCode(), SafeReason(reasonCode, category.ToCategoryCode()), SafeRemediation(remediationCode, category), retryable ?? category.IsRetryableByDefault(), SafeRetryAfter(retryAfter), request.CorrelationId, ProviderAdapterGuards.IsSafeFingerprint(safeTargetFingerprint) ? safeTargetFingerprint : null, ProviderAdapterGuards.IsSafeFingerprint(safeOutcomeFingerprint) ? safeOutcomeFingerprint : null, ProviderAdapterGuards.IsSafeOperationReference(operationReference) ? operationReference : null, null);

    private static ProviderOperationStatusResult StatusUnavailable(ProviderOperationStatusRequest request, TimeSpan? retryAfter)
        => new(false, ProviderOperationStatusKind.Unavailable, ProviderFailureCategory.ProviderUnavailable, ProviderFailureCategory.ProviderUnavailable.ToCategoryCode(), "github_status_evidence_unavailable", ProviderFailureCategory.ProviderUnavailable.ToCategoryCode() + "_remediation", true, SafeRetryAfter(retryAfter), request.CorrelationId, request.CheckNumber, null, request.OperationReference);

    private static ProviderOperationStatusResult StatusFailure(ProviderOperationStatusRequest request, ProviderFailureCategory category, string reasonCode, TimeSpan? retryAfter = null, string? safeObservedFingerprint = null)
        => new(false, ProviderOperationStatusKind.Unavailable, category, category.ToCategoryCode(), SafeReason(reasonCode, category.ToCategoryCode()), SafeRemediation(null, category), category.IsRetryableByDefault(), SafeRetryAfter(retryAfter), request.CorrelationId, request.CheckNumber, safeObservedFingerprint, ProviderAdapterGuards.IsSafeOperationReference(request.OperationReference) ? request.OperationReference : null);

    private static bool IsOperationAdmissionWellFormed(ProviderIdempotencyAdmission? admission)
    {
        if (admission is null || !Enum.IsDefined(admission.Disposition) || !ProviderAdapterGuards.IsSafeOpaqueValue(admission.IntentFingerprint))
        {
            return false;
        }

        if (admission.Disposition != ProviderIdempotencyDisposition.EquivalentReplay)
        {
            return HasNoPriorOutcomeFields(admission);
        }

        if (admission.PriorOutcomeDisposition is null
            || !Enum.IsDefined(admission.PriorOutcomeDisposition.Value)
            || !ProviderAdapterGuards.IsSafeOperationReference(admission.PriorOperationReference))
        {
            return false;
        }

        return admission.PriorOutcomeDisposition switch
        {
            ProviderPriorOutcomeDisposition.Success => ProviderAdapterGuards.IsSafeFingerprint(admission.PriorSafeOutcomeFingerprint)
                && admission.PriorCanonicalRepositoryId is null
                && admission.PriorReconciliationReference is null
                && admission.PriorFailureCategory == ProviderFailureCategory.None
                && admission.PriorReasonCode is null
                && admission.PriorRemediationCode is null
                && !admission.PriorRetryable
                && admission.PriorRetryAfter is null,
            ProviderPriorOutcomeDisposition.Unknown => admission.PriorSafeOutcomeFingerprint is null
                && admission.PriorCanonicalRepositoryId is null
                && ProviderAdapterGuards.IsSafeOperationReference(admission.PriorReconciliationReference)
                && admission.PriorFailureCategory == ProviderFailureCategory.None
                && admission.PriorReasonCode is null
                && admission.PriorRemediationCode is null
                && !admission.PriorRetryable
                && admission.PriorRetryAfter is null,
            ProviderPriorOutcomeDisposition.KnownFailure => admission.PriorFailureCategory != ProviderFailureCategory.None
                && admission.PriorCanonicalRepositoryId is null
                && admission.PriorFailureCategory != ProviderFailureCategory.UnknownProviderOutcome
                && Enum.IsDefined(admission.PriorFailureCategory)
                && ProviderAdapterGuards.IsSafeFingerprint(admission.PriorSafeOutcomeFingerprint)
                && admission.PriorReconciliationReference is null
                && AllowedOperationReasonCodes.Contains(admission.PriorReasonCode ?? string.Empty)
                && admission.PriorRemediationCode is not null
                && AllowedOperationRemediationCodes.Contains(admission.PriorRemediationCode)
                && (admission.PriorRetryable || admission.PriorRetryAfter is null)
                && (admission.PriorRetryAfter is null || SafeRetryAfter(admission.PriorRetryAfter) == admission.PriorRetryAfter),
            _ => false,
        };
    }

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

    private static bool IsReservationWellFormed(ProviderOperationReservationResult reservation)
    {
        if (!Enum.IsDefined(reservation.Disposition))
        {
            return false;
        }

        bool hasOperationIdentity = ProviderAdapterGuards.IsSafeOperationReference(reservation.OperationReference);
        return reservation.Disposition switch
        {
            ProviderOperationReservationDisposition.Acquired or ProviderOperationReservationDisposition.Pending
                => hasOperationIdentity
                    && reservation.Generation > 0
                    && HasNoReservationOutcomeFields(reservation),
            ProviderOperationReservationDisposition.ReplaySuccess
                => hasOperationIdentity
                    && reservation.Generation == 0
                    && ProviderAdapterGuards.IsSafeFingerprint(reservation.SafeOutcomeFingerprint)
                    && reservation.ReconciliationReference is null
                    && reservation.FailureCategory == ProviderFailureCategory.None
                    && reservation.ReasonCode is null
                    && reservation.RemediationCode is null
                    && !reservation.Retryable
                    && reservation.RetryAfter is null,
            ProviderOperationReservationDisposition.ReplayUnknown
                => hasOperationIdentity
                    && reservation.Generation == 0
                    && reservation.SafeOutcomeFingerprint is null
                    && ProviderAdapterGuards.IsSafeOperationReference(reservation.ReconciliationReference)
                    && reservation.FailureCategory == ProviderFailureCategory.None
                    && reservation.ReasonCode is null
                    && reservation.RemediationCode is null
                    && !reservation.Retryable
                    && reservation.RetryAfter is null,
            ProviderOperationReservationDisposition.ReplayKnownFailure
                => hasOperationIdentity
                    && reservation.Generation == 0
                    && reservation.FailureCategory != ProviderFailureCategory.None
                    && reservation.FailureCategory != ProviderFailureCategory.UnknownProviderOutcome
                    && Enum.IsDefined(reservation.FailureCategory)
                    && ProviderAdapterGuards.IsSafeFingerprint(reservation.SafeOutcomeFingerprint)
                    && reservation.ReconciliationReference is null
                    && AllowedOperationReasonCodes.Contains(reservation.ReasonCode ?? string.Empty)
                    && reservation.RemediationCode is not null
                    && AllowedOperationRemediationCodes.Contains(reservation.RemediationCode)
                    && (reservation.Retryable || reservation.RetryAfter is null)
                    && (reservation.RetryAfter is null || SafeRetryAfter(reservation.RetryAfter) == reservation.RetryAfter),
            ProviderOperationReservationDisposition.Conflict
                => reservation.OperationReference is null
                    && reservation.Generation == 0
                    && reservation.SafeOutcomeFingerprint is null
                    && reservation.ReconciliationReference is null
                    && reservation.FailureCategory == ProviderFailureCategory.ProviderConflict
                    && string.Equals(reservation.ReasonCode, "idempotency_conflict", StringComparison.Ordinal)
                    && reservation.RemediationCode is null
                    && !reservation.Retryable
                    && reservation.RetryAfter is null,
            ProviderOperationReservationDisposition.Unavailable
                => reservation.OperationReference is null
                    && reservation.Generation == 0
                    && reservation.SafeOutcomeFingerprint is null
                    && reservation.ReconciliationReference is null
                    && reservation.FailureCategory is ProviderFailureCategory.ProviderConfigurationMissing or ProviderFailureCategory.ProviderUnavailable
                    && AllowedOperationReasonCodes.Contains(reservation.ReasonCode ?? string.Empty)
                    && reservation.RemediationCode is null
                    && !reservation.Retryable
                    && reservation.RetryAfter is null,
            _ => false,
        };
    }

    private static bool HasNoReservationOutcomeFields(ProviderOperationReservationResult reservation)
        => reservation.SafeOutcomeFingerprint is null
            && reservation.ReconciliationReference is null
            && reservation.FailureCategory == ProviderFailureCategory.None
            && reservation.ReasonCode is null
            && reservation.RemediationCode is null
            && !reservation.Retryable
            && reservation.RetryAfter is null;

    private static bool IsFresh(string? freshnessClass)
        => string.Equals(freshnessClass, "fresh", StringComparison.OrdinalIgnoreCase);

    private static bool IsAllowedByPolicy(ProviderFileChangeKind kind, ProviderFilePolicyEvidence policy)
        => kind switch
        {
            ProviderFileChangeKind.Add => policy.AllowsAdd,
            ProviderFileChangeKind.Change => policy.AllowsChange,
            ProviderFileChangeKind.Remove => policy.AllowsRemove,
            _ => false,
        };

    private static bool IsSafeGitPath(string? path)
        => !string.IsNullOrWhiteSpace(path)
            && path.Length <= 4096
            && ProviderGitOperationResolvedTarget.IsCanonicalUnicode(path)
            && path[0] != '/'
            && !path.EndsWith("/", StringComparison.Ordinal)
            && !path.Contains("\\", StringComparison.Ordinal)
            && !path.Any(char.IsControl)
            && !path.Split('/').Any(static segment => segment is "" or "." or "..");

    private static TimeSpan? SafeRetryAfter(ProviderFailureCategory category, TimeSpan? retryAfter)
        => category.IsRetryableByDefault() ? SafeRetryAfter(retryAfter) : null;

    private static bool IsCanonicalUlid(string? value)
        => value is { Length: 26 }
            && value[0] is >= '0' and <= '7'
            && value.All(static character => character is >= '0' and <= '9'
                || character is >= 'A' and <= 'H'
                || character is >= 'J' and <= 'K'
                || character is >= 'M' and <= 'N'
                || character is >= 'P' and <= 'T'
                || character is >= 'V' and <= 'Z');

    private static string SafeReason(string? reasonCode, string fallback)
        => reasonCode is not null && AllowedOperationReasonCodes.Contains(reasonCode) ? reasonCode : fallback;

    private static string SafeRemediation(string? remediationCode, ProviderFailureCategory category)
        => remediationCode is not null && AllowedOperationRemediationCodes.Contains(remediationCode)
                ? remediationCode
                : category == ProviderFailureCategory.ReconciliationRequired || category == ProviderFailureCategory.UnknownProviderOutcome
                    ? "reconciliation_required_metadata_only"
                    : category.ToCategoryCode() + "_remediation";

    private static TimeSpan? SafeRetryAfter(TimeSpan? retryAfter)
        => retryAfter is { } value && value > TimeSpan.Zero && value <= TimeSpan.FromHours(24) ? value : null;

    private static string CreateFailureFingerprint(
        string domain,
        string authorizationFingerprint,
        string operationReference,
        string safeTargetFingerprint,
        string intentFingerprint,
        ProviderFailureCategory category,
        string reasonCode)
        => GitHubProviderSafeOperationEvidence.Create(
            domain,
            authorizationFingerprint,
            operationReference,
            safeTargetFingerprint,
            intentFingerprint,
            category.ToCategoryCode(),
            SafeReason(reasonCode, category.ToCategoryCode()));
}
