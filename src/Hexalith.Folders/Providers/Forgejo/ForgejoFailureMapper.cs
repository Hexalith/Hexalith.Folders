using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Providers.Shared;

namespace Hexalith.Folders.Providers.Forgejo;

internal static class ForgejoFailureMapper
{
    public static IReadOnlyDictionary<string, string> KnownFailureMappings { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["success"] = ProviderFailureCategory.None.ToCategoryCode(),
            ["existing_equivalent"] = ProviderFailureCategory.None.ToCategoryCode(),
            ["validation"] = ProviderFailureCategory.ProviderValidationFailed.ToCategoryCode(),
            [ProviderDestinationProhibitedException.ReasonCode] = ProviderFailureCategory.ProviderValidationFailed.ToCategoryCode(),
            ["cancellation_before_dispatch"] = ProviderFailureCategory.ProviderFailureKnown.ToCategoryCode(),
            ["reservation_invalidated"] = ProviderFailureCategory.ProviderConflict.ToCategoryCode(),
            ["observation_cancelled"] = ProviderFailureCategory.ProviderFailureKnown.ToCategoryCode(),
            ["authentication"] = ProviderFailureCategory.ProviderAuthenticationRequired.ToCategoryCode(),
            ["permission"] = ProviderFailureCategory.ProviderPermissionInsufficient.ToCategoryCode(),
            ["contents_permission"] = ProviderFailureCategory.ProviderPermissionInsufficient.ToCategoryCode(),
            ["administration_permission"] = ProviderFailureCategory.ProviderPermissionInsufficient.ToCategoryCode(),
            ["hidden_or_missing"] = ProviderFailureCategory.ProviderPermissionInsufficient.ToCategoryCode(),
            ["missing_repository"] = ProviderFailureCategory.ProviderValidationFailed.ToCategoryCode(),
            ["missing_branch_or_path"] = ProviderFailureCategory.ProviderConflict.ToCategoryCode(),
            ["conflict"] = ProviderFailureCategory.ProviderConflict.ToCategoryCode(),
            ["default_branch_conflict"] = ProviderFailureCategory.ProviderConflict.ToCategoryCode(),
            ["ref_head_conflict"] = ProviderFailureCategory.ProviderConflict.ToCategoryCode(),
            ["repository_archived"] = ProviderFailureCategory.ProviderConflict.ToCategoryCode(),
            ["unsupported_ref"] = ProviderFailureCategory.UnsupportedProviderCapability.ToCategoryCode(),
            ["redirect_cross_origin"] = ProviderFailureCategory.ProviderReadinessFailed.ToCategoryCode(),
            ["rate_limited"] = ProviderFailureCategory.ProviderRateLimited.ToCategoryCode(),
            ["unavailable"] = ProviderFailureCategory.ProviderUnavailable.ToCategoryCode(),
            ["malformed"] = ProviderFailureCategory.ProviderFailureKnown.ToCategoryCode(),
            ["unsupported"] = ProviderFailureCategory.UnsupportedProviderCapability.ToCategoryCode(),
            ["version_incompatible"] = ProviderFailureCategory.ReconciliationRequired.ToCategoryCode(),
            ["schema_drift_breaking"] = ProviderFailureCategory.ReconciliationRequired.ToCategoryCode(),
            ["timeout_mutation"] = ProviderFailureCategory.UnknownProviderOutcome.ToCategoryCode(),
            ["cancellation_mutation"] = ProviderFailureCategory.UnknownProviderOutcome.ToCategoryCode(),
            ["ambiguous_mutation_response"] = ProviderFailureCategory.UnknownProviderOutcome.ToCategoryCode(),
            ["outcome_recording_failed"] = ProviderFailureCategory.ProviderUnavailable.ToCategoryCode(),
            ["response_limit_exceeded"] = ProviderFailureCategory.ProviderFailureKnown.ToCategoryCode(),
            ["status_evidence_conflicting"] = ProviderFailureCategory.ReconciliationRequired.ToCategoryCode(),
            ["unexpected_transport"] = ProviderFailureCategory.UnknownProviderOutcome.ToCategoryCode(),
            ["object_format_unsupported"] = ProviderFailureCategory.UnsupportedProviderCapability.ToCategoryCode(),
            ["smart_http_unsupported"] = ProviderFailureCategory.UnsupportedProviderCapability.ToCategoryCode(),
            ["native_runtime_unavailable"] = ProviderFailureCategory.UnsupportedProviderCapability.ToCategoryCode(),
            ["transfer_limit_exceeded"] = ProviderFailureCategory.ProviderFailureKnown.ToCategoryCode(),
            ["temporary_disk_limit_exceeded"] = ProviderFailureCategory.ProviderFailureKnown.ToCategoryCode(),
            ["temporary_repository_cleanup_failed"] = ProviderFailureCategory.ProviderFailureKnown.ToCategoryCode(),
            ["ambient_configuration_unsupported"] = ProviderFailureCategory.UnsupportedProviderCapability.ToCategoryCode(),
            ["operation_timed_out"] = ProviderFailureCategory.ProviderTransientFailure.ToCategoryCode(),
            ["remote_policy_rejected"] = ProviderFailureCategory.ProviderPermissionInsufficient.ToCategoryCode(),
            ["remote_rejected"] = ProviderFailureCategory.ProviderFailureKnown.ToCategoryCode(),
        };

    public static (ProviderFailureCategory Category, string ReasonCode) ToProviderOperationFailure(
        ForgejoApiFailureCondition condition)
        => condition switch
        {
            ForgejoApiFailureCondition.EndpointDestinationProhibited => (ProviderFailureCategory.ProviderValidationFailed, ProviderDestinationProhibitedException.ReasonCode),
            ForgejoApiFailureCondition.ValidationFailure => (ProviderFailureCategory.ProviderValidationFailed, "forgejo_validation_failed"),
            ForgejoApiFailureCondition.CancellationBeforeDispatch => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_operation_cancelled_before_dispatch"),
            ForgejoApiFailureCondition.ReservationInvalidated => (ProviderFailureCategory.ProviderConflict, "forgejo_operation_reservation_invalidated"),
            ForgejoApiFailureCondition.ObservationCancelled => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_observation_cancelled"),
            ForgejoApiFailureCondition.AuthenticationRequired => (ProviderFailureCategory.ProviderAuthenticationRequired, "forgejo_authentication_required"),
            ForgejoApiFailureCondition.PermissionInsufficient or ForgejoApiFailureCondition.ContentsPermissionInsufficient
                => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_permission_insufficient"),
            ForgejoApiFailureCondition.AdministrationPermissionInsufficient
                => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_administration_permission_insufficient"),
            ForgejoApiFailureCondition.NotFoundOrHidden => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_resource_hidden_or_missing"),
            ForgejoApiFailureCondition.MissingRepository or ForgejoApiFailureCondition.MissingBranchOrPath
                => (ProviderFailureCategory.ProviderConflict, "forgejo_ref_head_conflict"),
            ForgejoApiFailureCondition.RepositoryConflict or ForgejoApiFailureCondition.RefHeadConflict
                => (ProviderFailureCategory.ProviderConflict, "forgejo_ref_head_conflict"),
            ForgejoApiFailureCondition.DefaultBranchConflict or ForgejoApiFailureCondition.BranchProtectionConflict
                => (ProviderFailureCategory.ProviderConflict, "forgejo_branch_protection_conflict"),
            ForgejoApiFailureCondition.RepositoryArchived
                => (ProviderFailureCategory.ProviderConflict, "forgejo_repository_archived"),
            ForgejoApiFailureCondition.UnsupportedRefOperation or ForgejoApiFailureCondition.UnsupportedCapability
                => (ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_capability_unsupported"),
            ForgejoApiFailureCondition.RedirectCrossOrigin => (ProviderFailureCategory.ProviderReadinessFailed, "forgejo_cross_origin_redirect_rejected"),
            // The HTTP seam converts a rate limit observed after the write boundary into
            // AmbiguousMutationResponse. A remaining RateLimit is therefore a conclusive
            // pre-dispatch observation and is safe to record as a known retryable failure.
            ForgejoApiFailureCondition.RateLimit => (ProviderFailureCategory.ProviderRateLimited, "forgejo_rate_limited"),
            ForgejoApiFailureCondition.ServerUnavailable => (ProviderFailureCategory.ProviderUnavailable, "forgejo_server_unavailable"),
            ForgejoApiFailureCondition.VersionIncompatible or ForgejoApiFailureCondition.SchemaDriftBreaking
                => (ProviderFailureCategory.ReconciliationRequired, "forgejo_version_incompatible"),
            ForgejoApiFailureCondition.StatusEvidenceConflicting
                => (ProviderFailureCategory.ReconciliationRequired, "forgejo_status_evidence_conflicting"),
            ForgejoApiFailureCondition.TimeoutDuringMutation => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_commit_outcome_unknown"),
            ForgejoApiFailureCondition.CancellationDuringMutation => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_commit_outcome_unknown"),
            ForgejoApiFailureCondition.AmbiguousMutationResponse => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_commit_outcome_unknown"),
            ForgejoApiFailureCondition.OutcomeRecordingFailed => (ProviderFailureCategory.ProviderUnavailable, "forgejo_outcome_recording_failed"),
            ForgejoApiFailureCondition.ResponseLimitExceeded => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_response_limit_exceeded"),
            ForgejoApiFailureCondition.MalformedResponse => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_malformed_response"),
            ForgejoApiFailureCondition.UnexpectedTransportFailure => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_transport_outcome_unknown"),
            ForgejoApiFailureCondition.ObjectFormatUnsupported => (ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_object_format_unsupported"),
            ForgejoApiFailureCondition.SmartHttpUnsupported => (ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_smart_http_unsupported"),
            ForgejoApiFailureCondition.NativeRuntimeUnavailable => (ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_native_runtime_unavailable"),
            ForgejoApiFailureCondition.TransferLimitExceeded => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_transfer_limit_exceeded"),
            ForgejoApiFailureCondition.TemporaryDiskLimitExceeded => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_temporary_disk_limit_exceeded"),
            ForgejoApiFailureCondition.TemporaryRepositoryCleanupFailed => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_temporary_repository_cleanup_failed"),
            ForgejoApiFailureCondition.AmbientConfigurationUnsupported => (ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_ambient_configuration_unsupported"),
            ForgejoApiFailureCondition.OperationTimedOut => (ProviderFailureCategory.ProviderTransientFailure, "forgejo_operation_timed_out"),
            ForgejoApiFailureCondition.RemotePolicyRejected => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_remote_policy_rejected"),
            ForgejoApiFailureCondition.RemoteRejected => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_remote_rejected"),
            _ => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_commit_outcome_unknown"),
        };

    /// <summary>
    /// Maps a failure known to have occurred before receive-pack dispatch.
    /// </summary>
    /// <param name="condition">The Forgejo-private failure condition.</param>
    /// <returns>A conclusive metadata-safe no-dispatch failure.</returns>
    public static (ProviderFailureCategory Category, string ReasonCode) ToProviderNoDispatchFailure(
        ForgejoApiFailureCondition condition)
    {
        (ProviderFailureCategory Category, string ReasonCode) mapped = ToProviderOperationFailure(condition);
        if (mapped.Category != ProviderFailureCategory.UnknownProviderOutcome)
        {
            return mapped;
        }

        return condition switch
        {
            ForgejoApiFailureCondition.TimeoutDuringMutation
                => (ProviderFailureCategory.ProviderTransientFailure, "forgejo_operation_timed_out"),
            ForgejoApiFailureCondition.CancellationDuringMutation
                => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_operation_cancelled_before_dispatch"),
            _ => (ProviderFailureCategory.ProviderUnavailable, "forgejo_server_unavailable"),
        };
    }

    /// <summary>
    /// Gets the exact category produced by the operation mapper for an allow-listed reason.
    /// </summary>
    /// <param name="reasonCode">The metadata-safe operation reason.</param>
    /// <returns>The mapped category, or <see langword="null"/> when the reason is not produced by the operation mapper.</returns>
    public static ProviderFailureCategory? GetProviderOperationFailureCategory(string? reasonCode)
    {
        if (reasonCode is null)
        {
            return null;
        }

        foreach (ForgejoApiFailureCondition condition in Enum.GetValues<ForgejoApiFailureCondition>())
        {
            if (condition == ForgejoApiFailureCondition.None)
            {
                continue;
            }

            (ProviderFailureCategory Category, string ReasonCode) mapped = ToProviderOperationFailure(condition);
            if (string.Equals(mapped.ReasonCode, reasonCode, StringComparison.Ordinal))
            {
                return mapped.Category;
            }
        }

        return null;
    }

    public static ProviderCapabilityDiscoveryResult ToProviderFailure(
        ForgejoReadinessResult readiness,
        ProviderCapabilityDiscoveryRequest request)
    {
        ArgumentNullException.ThrowIfNull(readiness);
        ArgumentNullException.ThrowIfNull(request);

        (ProviderFailureCategory Category, string ReasonCode) mapped = readiness.FailureCondition switch
        {
            ForgejoApiFailureCondition.EndpointDestinationProhibited => (ProviderFailureCategory.ProviderValidationFailed, ProviderDestinationProhibitedException.ReasonCode),
            ForgejoApiFailureCondition.ValidationFailure => (ProviderFailureCategory.ProviderValidationFailed, "forgejo_validation_failed"),
            ForgejoApiFailureCondition.CancellationBeforeDispatch => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_cancellation_before_dispatch"),
            ForgejoApiFailureCondition.ObservationCancelled => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_observation_cancelled"),
            ForgejoApiFailureCondition.AuthenticationRequired => (ProviderFailureCategory.ProviderAuthenticationRequired, "forgejo_authentication_required"),
            ForgejoApiFailureCondition.PermissionInsufficient => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_permission_insufficient"),
            ForgejoApiFailureCondition.ContentsPermissionInsufficient => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_contents_permission_insufficient"),
            ForgejoApiFailureCondition.AdministrationPermissionInsufficient => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_administration_permission_insufficient"),
            ForgejoApiFailureCondition.NotFoundOrHidden => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_resource_hidden_or_missing"),
            ForgejoApiFailureCondition.MissingRepository => (ProviderFailureCategory.ProviderValidationFailed, "forgejo_repository_missing"),
            ForgejoApiFailureCondition.MissingBranchOrPath => (ProviderFailureCategory.ProviderValidationFailed, "forgejo_branch_or_path_missing"),
            ForgejoApiFailureCondition.RepositoryConflict => (ProviderFailureCategory.ProviderConflict, "forgejo_repository_conflict"),
            ForgejoApiFailureCondition.ExistingEquivalent => (ProviderFailureCategory.None, "forgejo_existing_equivalent"),
            ForgejoApiFailureCondition.DefaultBranchConflict => (ProviderFailureCategory.ProviderConflict, "forgejo_default_branch_conflict"),
            ForgejoApiFailureCondition.BranchProtectionConflict => (ProviderFailureCategory.ProviderConflict, "forgejo_branch_protection_conflict"),
            ForgejoApiFailureCondition.RepositoryArchived => (ProviderFailureCategory.ProviderConflict, "forgejo_repository_archived"),
            ForgejoApiFailureCondition.UnsupportedRefOperation => (ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_ref_operation_unsupported"),
            ForgejoApiFailureCondition.RedirectCrossOrigin => (ProviderFailureCategory.ProviderReadinessFailed, "forgejo_cross_origin_redirect_rejected"),
            ForgejoApiFailureCondition.RateLimit => (ProviderFailureCategory.ProviderRateLimited, "forgejo_rate_limited"),
            ForgejoApiFailureCondition.ServerUnavailable => (ProviderFailureCategory.ProviderUnavailable, "forgejo_server_unavailable"),
            ForgejoApiFailureCondition.TimeoutDuringMutation => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_mutation_outcome_unknown"),
            ForgejoApiFailureCondition.CancellationDuringMutation => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_mutation_cancellation_outcome_unknown"),
            ForgejoApiFailureCondition.AmbiguousMutationResponse => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_mutation_outcome_unknown"),
            ForgejoApiFailureCondition.MalformedResponse => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_malformed_response"),
            ForgejoApiFailureCondition.UnsupportedCapability => (ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_capability_unsupported"),
            ForgejoApiFailureCondition.ObjectFormatUnsupported => (ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_object_format_unsupported"),
            ForgejoApiFailureCondition.SmartHttpUnsupported => (ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_smart_http_unsupported"),
            ForgejoApiFailureCondition.NativeRuntimeUnavailable => (ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_native_runtime_unavailable"),
            ForgejoApiFailureCondition.VersionIncompatible => (ProviderFailureCategory.ReconciliationRequired, "forgejo_version_incompatible"),
            ForgejoApiFailureCondition.SchemaDriftBreaking => (ProviderFailureCategory.ReconciliationRequired, "forgejo_schema_drift_breaking"),
            ForgejoApiFailureCondition.UnexpectedTransportFailure => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_transport_outcome_unknown"),
            _ => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_unmapped_outcome"),
        };

        return ProviderCapabilityDiscoveryResult.Failure(
            mapped.Category,
            mapped.ReasonCode,
            request.CorrelationId,
            readiness.RetryAfter,
            safeRemediationCode: mapped.Category == ProviderFailureCategory.UnknownProviderOutcome
                ? "reconciliation_required_metadata_only"
                : $"{mapped.Category.ToCategoryCode()}_remediation");
    }

    public static ProviderRepositoryCreationResult ToProviderFailure(
        ForgejoRepositoryCreationResult result,
        ProviderRepositoryCreationRequest request,
        string safeTargetFingerprint)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(request);

        if (result.FailureCondition == ForgejoApiFailureCondition.ExistingEquivalent)
        {
            return ProviderRepositoryCreationResult.Success(
                request,
                equivalentExisting: true,
                safeTargetFingerprint,
                result.CanonicalRepositoryId);
        }

        (ProviderFailureCategory Category, string ReasonCode) mapped = result.FailureCondition switch
        {
            ForgejoApiFailureCondition.EndpointDestinationProhibited => (ProviderFailureCategory.ProviderValidationFailed, ProviderDestinationProhibitedException.ReasonCode),
            ForgejoApiFailureCondition.ValidationFailure => (ProviderFailureCategory.ProviderValidationFailed, "forgejo_validation_failed"),
            ForgejoApiFailureCondition.CancellationBeforeDispatch => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_cancellation_before_dispatch"),
            ForgejoApiFailureCondition.ObservationCancelled => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_observation_cancelled"),
            ForgejoApiFailureCondition.AuthenticationRequired => (ProviderFailureCategory.ProviderAuthenticationRequired, "forgejo_authentication_required"),
            ForgejoApiFailureCondition.PermissionInsufficient => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_permission_insufficient"),
            ForgejoApiFailureCondition.ContentsPermissionInsufficient => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_contents_permission_insufficient"),
            ForgejoApiFailureCondition.AdministrationPermissionInsufficient => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_administration_permission_insufficient"),
            ForgejoApiFailureCondition.NotFoundOrHidden => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_resource_hidden_or_missing"),
            ForgejoApiFailureCondition.MissingRepository => (ProviderFailureCategory.ProviderValidationFailed, "forgejo_repository_missing"),
            ForgejoApiFailureCondition.MissingBranchOrPath => (ProviderFailureCategory.ProviderValidationFailed, "forgejo_branch_or_path_missing"),
            ForgejoApiFailureCondition.RepositoryConflict => (ProviderFailureCategory.ProviderConflict, "forgejo_repository_conflict"),
            ForgejoApiFailureCondition.DefaultBranchConflict => (ProviderFailureCategory.ProviderConflict, "forgejo_default_branch_conflict"),
            ForgejoApiFailureCondition.BranchProtectionConflict => (ProviderFailureCategory.ProviderConflict, "forgejo_branch_protection_conflict"),
            ForgejoApiFailureCondition.RepositoryArchived => (ProviderFailureCategory.ProviderConflict, "forgejo_repository_archived"),
            ForgejoApiFailureCondition.UnsupportedRefOperation => (ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_ref_operation_unsupported"),
            ForgejoApiFailureCondition.RedirectCrossOrigin => (ProviderFailureCategory.ProviderReadinessFailed, "forgejo_cross_origin_redirect_rejected"),
            ForgejoApiFailureCondition.RateLimit => (ProviderFailureCategory.ProviderRateLimited, "forgejo_rate_limited"),
            ForgejoApiFailureCondition.ServerUnavailable => (ProviderFailureCategory.ProviderUnavailable, "forgejo_server_unavailable"),
            ForgejoApiFailureCondition.TimeoutDuringMutation => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_mutation_outcome_unknown"),
            ForgejoApiFailureCondition.CancellationDuringMutation => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_mutation_cancellation_outcome_unknown"),
            ForgejoApiFailureCondition.AmbiguousMutationResponse => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_mutation_outcome_unknown"),
            ForgejoApiFailureCondition.MalformedResponse => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_malformed_response"),
            ForgejoApiFailureCondition.UnsupportedCapability => (ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_capability_unsupported"),
            ForgejoApiFailureCondition.VersionIncompatible => (ProviderFailureCategory.ReconciliationRequired, "forgejo_version_incompatible"),
            ForgejoApiFailureCondition.SchemaDriftBreaking => (ProviderFailureCategory.ReconciliationRequired, "forgejo_schema_drift_breaking"),
            ForgejoApiFailureCondition.UnexpectedTransportFailure => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_transport_outcome_unknown"),
            _ => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_unmapped_outcome"),
        };

        bool suppressMutationRetry = result.SuppressMutationRetry
            || result.FailureCondition == ForgejoApiFailureCondition.RepositoryConflict
            || mapped.Category == ProviderFailureCategory.UnknownProviderOutcome;
        bool retryable = !suppressMutationRetry && mapped.Category.IsRetryableByDefault();
        return ProviderRepositoryCreationResult.Failure(
            request,
            mapped.Category,
            mapped.ReasonCode,
            retryable ? result.RetryAfter : null,
            safeRemediationCode: mapped.Category == ProviderFailureCategory.UnknownProviderOutcome
                ? "reconciliation_required_metadata_only"
                : $"{mapped.Category.ToCategoryCode()}_remediation",
            retryable: retryable,
            safeTargetFingerprint: safeTargetFingerprint);
    }

    public static ProviderRepositoryBindingResult ToProviderFailure(
        ForgejoRepositoryBindingResult result,
        ProviderRepositoryBindingRequest request,
        string safeTargetFingerprint)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(request);

        if (result.FailureCondition == ForgejoApiFailureCondition.ExistingEquivalent)
        {
            return ProviderRepositoryBindingResult.Success(
                request,
                equivalentExisting: true,
                safeTargetFingerprint,
                result.CanonicalRepositoryId);
        }

        (ProviderFailureCategory Category, string ReasonCode) mapped = result.FailureCondition switch
        {
            ForgejoApiFailureCondition.EndpointDestinationProhibited => (ProviderFailureCategory.ProviderValidationFailed, ProviderDestinationProhibitedException.ReasonCode),
            ForgejoApiFailureCondition.ValidationFailure => (ProviderFailureCategory.ProviderValidationFailed, "forgejo_validation_failed"),
            ForgejoApiFailureCondition.CancellationBeforeDispatch => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_cancellation_before_dispatch"),
            ForgejoApiFailureCondition.ObservationCancelled => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_observation_cancelled"),
            ForgejoApiFailureCondition.AuthenticationRequired => (ProviderFailureCategory.ProviderAuthenticationRequired, "forgejo_authentication_required"),
            ForgejoApiFailureCondition.PermissionInsufficient => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_permission_insufficient"),
            ForgejoApiFailureCondition.ContentsPermissionInsufficient => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_contents_permission_insufficient"),
            ForgejoApiFailureCondition.AdministrationPermissionInsufficient => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_administration_permission_insufficient"),
            ForgejoApiFailureCondition.NotFoundOrHidden => (ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_resource_hidden_or_missing"),
            ForgejoApiFailureCondition.MissingRepository => (ProviderFailureCategory.ProviderValidationFailed, "forgejo_repository_missing"),
            ForgejoApiFailureCondition.MissingBranchOrPath => (ProviderFailureCategory.ProviderValidationFailed, "forgejo_branch_or_path_missing"),
            ForgejoApiFailureCondition.RepositoryConflict => (ProviderFailureCategory.ProviderConflict, "forgejo_repository_conflict"),
            ForgejoApiFailureCondition.DefaultBranchConflict => (ProviderFailureCategory.ProviderConflict, "forgejo_default_branch_conflict"),
            ForgejoApiFailureCondition.BranchProtectionConflict => (ProviderFailureCategory.ProviderConflict, "forgejo_branch_protection_conflict"),
            ForgejoApiFailureCondition.RepositoryArchived => (ProviderFailureCategory.ProviderConflict, "forgejo_repository_archived"),
            ForgejoApiFailureCondition.UnsupportedRefOperation => (ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_ref_operation_unsupported"),
            ForgejoApiFailureCondition.RedirectCrossOrigin => (ProviderFailureCategory.ProviderReadinessFailed, "forgejo_cross_origin_redirect_rejected"),
            ForgejoApiFailureCondition.RateLimit => (ProviderFailureCategory.ProviderRateLimited, "forgejo_rate_limited"),
            ForgejoApiFailureCondition.ServerUnavailable => (ProviderFailureCategory.ProviderUnavailable, "forgejo_server_unavailable"),
            ForgejoApiFailureCondition.TimeoutDuringMutation => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_mutation_outcome_unknown"),
            ForgejoApiFailureCondition.CancellationDuringMutation => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_mutation_cancellation_outcome_unknown"),
            ForgejoApiFailureCondition.AmbiguousMutationResponse => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_mutation_outcome_unknown"),
            ForgejoApiFailureCondition.MalformedResponse => (ProviderFailureCategory.ProviderFailureKnown, "forgejo_malformed_response"),
            ForgejoApiFailureCondition.UnsupportedCapability => (ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_capability_unsupported"),
            ForgejoApiFailureCondition.VersionIncompatible => (ProviderFailureCategory.ReconciliationRequired, "forgejo_version_incompatible"),
            ForgejoApiFailureCondition.SchemaDriftBreaking => (ProviderFailureCategory.ReconciliationRequired, "forgejo_schema_drift_breaking"),
            ForgejoApiFailureCondition.UnexpectedTransportFailure => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_transport_outcome_unknown"),
            _ => (ProviderFailureCategory.UnknownProviderOutcome, "forgejo_unmapped_outcome"),
        };

        return ProviderRepositoryBindingResult.Failure(
            request,
            mapped.Category,
            mapped.ReasonCode,
            result.RetryAfter,
            safeRemediationCode: mapped.Category == ProviderFailureCategory.UnknownProviderOutcome
                ? "reconciliation_required_metadata_only"
                : $"{mapped.Category.ToCategoryCode()}_remediation",
            safeTargetFingerprint: safeTargetFingerprint);
    }
}
