using System.Security.Cryptography;
using System.Text;

using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Providers.Shared;
using Hexalith.Folders.Queries.ProviderReadiness;

namespace Hexalith.Folders.Aggregates.Folder;

public sealed class RepositoryBindingService(
    LayeredFolderAuthorizationService authorizationService,
    IRepositoryBindingReadinessValidator readinessValidator,
    IProviderReadinessBindingReader bindingReader,
    IProviderCapabilityResolver providerResolver,
    IFolderRepository repository,
    TimeProvider? timeProvider = null)
{
    public const string ActionToken = "bind_repository";

    private readonly LayeredFolderAuthorizationService _authorizationService =
        authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
    private readonly IRepositoryBindingReadinessValidator _readinessValidator =
        readinessValidator ?? throw new ArgumentNullException(nameof(readinessValidator));
    private readonly IProviderReadinessBindingReader _bindingReader =
        bindingReader ?? throw new ArgumentNullException(nameof(bindingReader));
    private readonly IProviderCapabilityResolver _providerResolver =
        providerResolver ?? throw new ArgumentNullException(nameof(providerResolver));
    private readonly IFolderRepository _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<FolderResult> BindAsync(
        BindRepositoryRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        IReadOnlyDictionary<string, string?> clientTenantValues = ClientTenantValues.WithPayloadTenant(
            request.ClientControlledTenantValues,
            request.PayloadTenantId);

        LayeredFolderAuthorizationContext authorizationContext = new(
            request.AuthoritativeTenantId,
            request.PrincipalId,
            ActorSafeIdentifier: request.PrincipalId,
            ActionToken,
            LayeredFolderOperationPolicy.Mutation(),
            request.ClaimTransformEvidence,
            OperationScope: request.FolderId,
            request.CorrelationId,
            request.TaskId,
            clientTenantValues,
            request.ClientControlledPrincipalValues);
        LayeredFolderAuthorizationResult authorization = await _authorizationService.AuthorizeAsync(
            authorizationContext,
            cancellationToken).ConfigureAwait(false);

        if (!authorization.IsAllowed || authorization.AllowedContext is null)
        {
            return FolderResult.Rejected(
                FolderAuthorizationResultMapper.Map(authorization.Decision.OutcomeCode),
                managedTenantId: null,
                organizationId: null,
                folderId: null,
                request.PrincipalId,
                request.CorrelationId,
                request.TaskId,
                request.IdempotencyKey);
        }

        LayeredFolderAuthorizationAllowedContext allowed = authorization.AllowedContext;
        if (string.IsNullOrWhiteSpace(allowed.OrganizationId))
        {
            return FolderResult.Rejected(
                FolderResultCode.MalformedEvidence,
                allowed.AuthoritativeTenantId,
                organizationId: null,
                request.FolderId,
                request.PrincipalId,
                request.CorrelationId,
                request.TaskId,
                request.IdempotencyKey);
        }

        string repositoryBindingId = FolderCommandValidator.DeriveRepositoryBindingId(
            allowed.AuthoritativeTenantId,
            request.FolderId,
            request.ProviderBindingRef,
            request.ExternalRepositoryRef,
            request.BranchRefPolicyRef);

        BindRepository command = new(
            allowed.AuthoritativeTenantId,
            allowed.OrganizationId,
            request.FolderId,
            request.RequestSchemaVersion,
            repositoryBindingId,
            request.ProviderBindingRef,
            request.ExternalRepositoryRef,
            request.BranchRefPolicyRef,
            request.CredentialScopeClass,
            allowed.ActorSafeIdentifier,
            request.CorrelationId,
            request.TaskId,
            request.IdempotencyKey,
            request.PayloadTenantId);

        FolderCommandValidationResult validation = FolderCommandValidator.Validate(command);
        if (!validation.IsAccepted)
        {
            return FolderResult.Rejected(command, validation.Code);
        }

        if (ValidateIdempotencyAdmission(request.IdempotencyAdmission, validation.IdempotencyFingerprint) is { } admissionFailure)
        {
            return FolderResult.Rejected(command, admissionFailure);
        }

        ProviderIdempotencyAdmission idempotencyAdmission = request.IdempotencyAdmission!;

        FolderStreamName streamName = _repository.CreateStreamName(command.ManagedTenantId, command.FolderId);
        FolderState state = _repository.Load(streamName);
        FolderResult aggregateResult = FolderAggregate.Handle(state, command, _timeProvider.GetUtcNow());
        if (aggregateResult.Events.Count == 0)
        {
            return aggregateResult;
        }

        ProviderReadinessValidationResult readiness = await _readinessValidator.ValidateAsync(
            new ProviderReadinessValidationRequest(
                command.ManagedTenantId,
                request.PrincipalId,
                command.ProviderBindingRef,
                ProviderReadinessRequestedCapability.ExistingRepositoryBinding,
                command.CorrelationId,
                request.ClaimTransformEvidence,
                clientTenantValues),
            cancellationToken).ConfigureAwait(false);

        if (!IsReady(readiness))
        {
            return FolderResult.Rejected(command, MapReadiness(readiness));
        }

        OrganizationProviderBinding? binding;
        IProviderReadinessBindingReader? verifiedScopeReader;
        if (readiness.TryGetResolvedBinding(out OrganizationProviderBinding? resolvedBinding, out IProviderReadinessBindingReader? resolvedReader)
            && resolvedBinding is not null
            && string.Equals(resolvedBinding.ManagedTenantId, command.ManagedTenantId, StringComparison.Ordinal)
            && string.Equals(resolvedBinding.ProviderBindingRef, command.ProviderBindingRef, StringComparison.Ordinal)
            && (resolvedReader is null || ReferenceEquals(resolvedReader, _bindingReader)))
        {
            binding = resolvedBinding;
            verifiedScopeReader = resolvedReader;
        }
        else
        {
            binding = await _bindingReader.GetAsync(
                new ProviderReadinessBindingReadRequest(command.ManagedTenantId, command.ProviderBindingRef, command.CorrelationId),
                cancellationToken).ConfigureAwait(false);
            verifiedScopeReader = _bindingReader;
        }
        if (binding is null || !string.Equals(binding.OrganizationId, command.OrganizationId, StringComparison.Ordinal))
        {
            return FolderResult.Rejected(command, FolderResultCode.ProviderReadinessFailed);
        }

        IGitProvider? provider = await _providerResolver.ResolveAsync(
            binding.ProviderKind,
            binding.ProviderKind,
            cancellationToken).ConfigureAwait(false);
        if (provider is null)
        {
            return FolderResult.Rejected(command, FolderResultCode.UnsupportedProviderCapability);
        }

        LayeredFolderAuthorizationResult providerAuthorization = await _authorizationService
            .ReauthorizeMutationAsync(authorizationContext, includeFolderAcl: true, cancellationToken)
            .ConfigureAwait(false);
        if (!providerAuthorization.IsAllowed)
        {
            return FolderResult.Rejected(command, FolderAuthorizationResultMapper.Map(providerAuthorization.Decision.OutcomeCode));
        }

        ProviderRepositoryBindingRequest providerRequest = new(
            command.ManagedTenantId,
            command.OrganizationId,
            command.ProviderBindingRef,
            binding.CredentialReferenceId,
            command.RepositoryBindingId,
            command.ExternalRepositoryRef,
            FolderCommandValidator.ExternalRepositoryRefFingerprint(command),
            command.BranchRefPolicyRef,
            binding.ProviderKind,
            binding.ProviderKind,
            BuildTargetEvidence(binding),
            CredentialModes(binding),
            new ProviderAuthorizationEvidenceSnapshot(
                SafeHash($"{command.ManagedTenantId}|{command.ProviderBindingRef}|{request.PrincipalId}"),
                _timeProvider.GetUtcNow(),
                "fresh"),
            command.CorrelationId,
            command.IdempotencyKey,
            idempotencyAdmission);

        ProviderRepositoryBindingResult providerResult;
        if (verifiedScopeReader is not null)
        {
            using (VerifiedProviderBindingScope.Enter(verifiedScopeReader, binding, command.CorrelationId))
            {
                providerResult = await provider.ValidateRepositoryBindingAsync(
                    providerRequest,
                    cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            providerResult = await provider.ValidateRepositoryBindingAsync(
                providerRequest,
                cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<IFolderEvent> events = BuildOutcomeEvents(
            command,
            validation.IdempotencyFingerprint!,
            aggregateResult.Events,
            providerResult,
            _timeProvider.GetUtcNow());
        LayeredFolderAuthorizationResult persistenceAuthorization = await _authorizationService
            .ReauthorizeMutationAsync(authorizationContext, includeFolderAcl: true, cancellationToken)
            .ConfigureAwait(false);
        if (!persistenceAuthorization.IsAllowed)
        {
            return FolderResult.Rejected(command, FolderAuthorizationResultMapper.Map(persistenceAuthorization.Decision.OutcomeCode));
        }

        FolderAppendOutcome outcome = _repository.AppendIfFingerprintAbsent(
            streamName,
            command.IdempotencyKey,
            validation.IdempotencyFingerprint!,
            events);

        if (outcome != FolderAppendOutcome.Appended)
        {
            return outcome switch
            {
                FolderAppendOutcome.FingerprintMatched => FolderResult.Replayed(command),
                FolderAppendOutcome.FingerprintConflict => FolderResult.Rejected(command, FolderResultCode.IdempotencyConflict),
                FolderAppendOutcome.AppendConflict => ResolveAppendConflict(streamName, command),
                _ => FolderResult.Rejected(command, FolderResultCode.MalformedEvidence),
            };
        }

        if (providerResult.IsSuccess)
        {
            return new FolderResult(
                FolderResultCode.Accepted,
                command.ManagedTenantId,
                command.OrganizationId,
                command.FolderId,
                null,
                null,
                null,
                command.ActorPrincipalId,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey,
                events);
        }

        // A completed provider outcome is a domain fact. Retain the request and outcome
        // events even when the caller-facing result describes failure or uncertainty.
        return FolderResult.Rejected(command, MapProvider(providerResult)) with { Events = events };
    }

    private FolderResult ResolveAppendConflict(FolderStreamName streamName, BindRepository command)
    {
        FolderState refreshed = _repository.Load(streamName);
        FolderResult refreshedResult = FolderAggregate.Handle(refreshed, command, _timeProvider.GetUtcNow());
        return refreshedResult.Events.Count == 0
            ? refreshedResult
            : FolderResult.Rejected(command, FolderResultCode.AppendConflict);
    }

    private static IReadOnlyList<IFolderEvent> BuildOutcomeEvents(
        BindRepository command,
        string fingerprint,
        IReadOnlyList<IFolderEvent> requestedEvents,
        ProviderRepositoryBindingResult providerResult,
        DateTimeOffset occurredAt)
    {
        List<IFolderEvent> events = [.. requestedEvents];
        if (providerResult.IsSuccess)
        {
            if (providerResult.EquivalentExisting)
            {
                events.Add(RepositoryBindingReplayed.Create(
                    command.ManagedTenantId,
                    command.OrganizationId,
                    command.FolderId,
                    command.RepositoryBindingId,
                    command.ProviderBindingRef,
                    providerResult.PriorSafeOutcomeFingerprint,
                    providerResult.PriorOperationReference,
                    providerResult.SafeTargetFingerprint,
                    command.CorrelationId,
                    command.TaskId,
                    command.IdempotencyKey,
                    fingerprint,
                    occurredAt));
            }
            else
            {
                events.Add(new RepositoryBound(
                    command.ManagedTenantId,
                    command.OrganizationId,
                    command.FolderId,
                    command.RepositoryBindingId,
                    command.ProviderBindingRef,
                    command.CorrelationId,
                    command.TaskId,
                    command.IdempotencyKey,
                    fingerprint,
                    occurredAt));
            }

            return events;
        }

        if (providerResult.FailureCategory is ProviderFailureCategory.UnknownProviderOutcome or ProviderFailureCategory.ReconciliationRequired)
        {
            events.Add(new ProviderOutcomeUnknown(
                command.ManagedTenantId,
                command.OrganizationId,
                command.FolderId,
                command.RepositoryBindingId,
                command.ProviderBindingRef,
                providerResult.FailureCategory == ProviderFailureCategory.ReconciliationRequired,
                providerResult.CategoryCode,
                command.CorrelationId,
                command.TaskId,
                command.IdempotencyKey,
                fingerprint,
                occurredAt));
            return events;
        }

        events.Add(new RepositoryBindingFailed(
            command.ManagedTenantId,
            command.OrganizationId,
            command.FolderId,
            command.RepositoryBindingId,
            command.ProviderBindingRef,
            providerResult.CategoryCode,
            command.CorrelationId,
            command.TaskId,
            command.IdempotencyKey,
            fingerprint,
            occurredAt));
        return events;
    }

    private static ProviderTargetEvidence BuildTargetEvidence(OrganizationProviderBinding binding)
    {
        Dictionary<string, string> metadata = new(StringComparer.Ordinal)
        {
            ["operation_scope"] = ProviderOperationCatalog.RepositoryBinding,
            ["safe_target_fingerprint"] = SafeHash($"{binding.ManagedTenantId}|{binding.ProviderBindingRef}|repository-binding"),
        };

        if (string.Equals(binding.ProviderKind, "forgejo", StringComparison.Ordinal))
        {
            metadata["operation_scope"] = "existing_repository_binding";
            metadata["authorized_base_url"] = ResolvePolicyAlias(
                binding,
                ["authorized_base_url"],
                IsSafeBaseUrl,
                "forgejo_authorized_base_url_evidence_missing",
                "forgejo_authorized_base_url_evidence_conflicting",
                "forgejo_authorized_base_url_evidence_malformed");
        }

        return new ProviderTargetEvidence(
            binding.ProviderKind,
            string.Equals(binding.ProviderKind, "forgejo", StringComparison.Ordinal)
                ? ResolvePolicyAlias(
                    binding,
                    ["provider_product_version", "product_version", "snapshot_version", "forgejo_snapshot_version"],
                    IsSafeVersionAlias,
                    "forgejo_product_version_evidence_missing",
                    "forgejo_product_version_evidence_conflicting",
                    "forgejo_product_version_evidence_malformed")
                : TryGetSafeMetadata(binding, "provider_product_version")
                    ?? TryGetSafeMetadata(binding, "product_version")
                    ?? TryGetSafeMetadata(binding, "snapshot_version")
                    ?? "provider_binding_v1",
            "provider_api_metadata_only",
            "provider_binding_v1",
            !string.Equals(binding.ConfiguredStatus, "configured", StringComparison.Ordinal),
            binding.OccurredAt,
            metadata);
    }

    private static string? TryGetSafeMetadata(OrganizationProviderBinding binding, string key)
    {
        if (binding.NamingPolicy.Metadata.TryGetValue(key, out string? naming) && IsSafeMetadataValue(key, naming))
        {
            return naming.Trim();
        }

        if (binding.BranchPolicy.Metadata.TryGetValue(key, out string? branch) && IsSafeMetadataValue(key, branch))
        {
            return branch.Trim();
        }

        return null;
    }

    private static string ResolvePolicyAlias(
        OrganizationProviderBinding binding,
        IReadOnlyList<string> keys,
        Func<string, bool> isSafe,
        string missing,
        string conflicting,
        string malformed)
    {
        List<string> values = [];
        bool sawMalformed = false;
        foreach (string key in keys)
        {
            CollectAlias(binding.NamingPolicy.Metadata, key, isSafe, values, ref sawMalformed);
            CollectAlias(binding.BranchPolicy.Metadata, key, isSafe, values, ref sawMalformed);
        }

        if (sawMalformed)
        {
            return malformed;
        }

        List<string> distinct = values
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return distinct.Count switch
        {
            0 => missing,
            1 => distinct[0],
            _ => conflicting,
        };
    }

    private static void CollectAlias(
        IReadOnlyDictionary<string, string> metadata,
        string key,
        Func<string, bool> isSafe,
        List<string> values,
        ref bool sawMalformed)
    {
        if (!metadata.TryGetValue(key, out string? value))
        {
            return;
        }

        if (value is null || !isSafe(value))
        {
            sawMalformed = true;
            return;
        }

        values.Add(value.Trim());
    }

    private static bool IsSafeVersionAlias(string value)
        => IsSafeMetadataValue("provider_product_version", value);

    private static bool IsSafeBaseUrl(string value)
        => IsSafeMetadataValue("authorized_base_url", value);

    private static bool IsSafeMetadataValue(string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 256)
        {
            return false;
        }

        return key == "authorized_base_url"
            ? Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
                && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)
                && string.IsNullOrEmpty(uri.UserInfo)
                && string.IsNullOrEmpty(uri.Query)
                && string.IsNullOrEmpty(uri.Fragment)
            : !value.Contains("://", StringComparison.Ordinal)
                && !value.Contains('@', StringComparison.Ordinal)
                && !value.Contains("secret", StringComparison.OrdinalIgnoreCase)
                && !value.Contains("token", StringComparison.OrdinalIgnoreCase)
                && !value.Contains("password", StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<ProviderCredentialMode> CredentialModes(OrganizationProviderBinding binding)
        => string.Equals(binding.ProviderKind, "forgejo", StringComparison.Ordinal)
            ? [ProviderCredentialMode.UserDelegatedReference]
            : [ProviderCredentialMode.AppInstallationReference];

    private static bool IsReady(ProviderReadinessValidationResult readiness)
        => readiness.Code == ProviderReadinessResultCode.Allowed
        && string.Equals(readiness.Status, "ready", StringComparison.Ordinal)
        && readiness.FailureCategory == ProviderFailureCategory.None;

    private static FolderResultCode MapReadiness(ProviderReadinessValidationResult readiness)
    {
        if (readiness.Code is ProviderReadinessResultCode.ProjectionStale)
        {
            return FolderResultCode.StaleProjection;
        }

        if (readiness.Code is ProviderReadinessResultCode.ProjectionUnavailable or ProviderReadinessResultCode.ReadModelUnavailable)
        {
            return FolderResultCode.UnavailableProjection;
        }

        if (readiness.Code is ProviderReadinessResultCode.AuthenticationRequired or ProviderReadinessResultCode.AuthorizationDenied)
        {
            return FolderResultCode.TenantAccessDenied;
        }

        return readiness.FailureCategory switch
        {
            ProviderFailureCategory.UnsupportedProviderCapability => FolderResultCode.UnsupportedProviderCapability,
            ProviderFailureCategory.UnknownProviderOutcome => FolderResultCode.UnknownProviderOutcome,
            ProviderFailureCategory.ReconciliationRequired => FolderResultCode.ReconciliationRequired,
            ProviderFailureCategory.ProviderRateLimited => FolderResultCode.ProviderRateLimited,
            ProviderFailureCategory.ProviderUnavailable
                or ProviderFailureCategory.ProviderTransientFailure => FolderResultCode.ProviderUnavailable,
            ProviderFailureCategory.ProviderAuthenticationRequired
                or ProviderFailureCategory.ProviderPermissionInsufficient => FolderResultCode.ProviderPermissionInsufficient,
            ProviderFailureCategory.ProviderConflict => FolderResultCode.RepositoryConflict,
            _ => FolderResultCode.ProviderReadinessFailed,
        };
    }

    private static FolderResultCode MapProvider(ProviderRepositoryBindingResult result)
        => result.FailureCategory switch
        {
            ProviderFailureCategory.UnsupportedProviderCapability => FolderResultCode.UnsupportedProviderCapability,
            ProviderFailureCategory.UnknownProviderOutcome => FolderResultCode.UnknownProviderOutcome,
            ProviderFailureCategory.ReconciliationRequired => FolderResultCode.ReconciliationRequired,
            ProviderFailureCategory.ProviderRateLimited => FolderResultCode.ProviderRateLimited,
            ProviderFailureCategory.ProviderUnavailable
                or ProviderFailureCategory.ProviderTransientFailure => FolderResultCode.ProviderUnavailable,
            ProviderFailureCategory.ProviderAuthenticationRequired
                or ProviderFailureCategory.ProviderPermissionInsufficient => FolderResultCode.ProviderPermissionInsufficient,
            ProviderFailureCategory.ProviderConflict => MapProviderConflict(result.ReasonCode),
            ProviderFailureCategory.ProviderValidationFailed => FolderResultCode.ValidationFailed,
            _ => FolderResultCode.ProviderReadinessFailed,
        };

    private static FolderResultCode MapProviderConflict(string reasonCode)
        => reasonCode switch
        {
            "idempotency_conflict" => FolderResultCode.IdempotencyConflict,
            "idempotency_key_expired" => FolderResultCode.IdempotencyKeyExpired,
            _ => FolderResultCode.RepositoryConflict,
        };

    private static FolderResultCode? ValidateIdempotencyAdmission(
        ProviderIdempotencyAdmission? admission,
        string? expectedIntentFingerprint)
    {
        if (admission is null
            || !Enum.IsDefined(admission.Disposition)
            || string.IsNullOrWhiteSpace(expectedIntentFingerprint)
            || string.IsNullOrWhiteSpace(admission.IntentFingerprint)
            || !string.Equals(admission.IntentFingerprint, expectedIntentFingerprint, StringComparison.Ordinal))
        {
            return FolderResultCode.MalformedEvidence;
        }

        if (admission.Disposition != ProviderIdempotencyDisposition.EquivalentReplay
            && !HasNoPriorOutcomeFields(admission))
        {
            return FolderResultCode.MalformedEvidence;
        }

        return admission.Disposition switch
        {
            ProviderIdempotencyDisposition.Execute => null,
            ProviderIdempotencyDisposition.EquivalentReplay =>
                IsReplayEvidenceWellFormed(admission)
                    ? null
                    : FolderResultCode.MalformedEvidence,
            ProviderIdempotencyDisposition.Expired => FolderResultCode.IdempotencyKeyExpired,
            ProviderIdempotencyDisposition.Conflict => FolderResultCode.IdempotencyConflict,
            _ => FolderResultCode.MalformedEvidence,
        };
    }

    private static bool IsReplayEvidenceWellFormed(ProviderIdempotencyAdmission admission)
    {
        if (admission.PriorOutcomeDisposition is null
            || !Enum.IsDefined(admission.PriorOutcomeDisposition.Value)
            || !ProviderAdapterGuards.IsSafeOperationReference(admission.PriorOperationReference))
        {
            return false;
        }

        return admission.PriorOutcomeDisposition.Value switch
        {
            ProviderPriorOutcomeDisposition.Success => ProviderAdapterGuards.IsSafeFingerprint(admission.PriorSafeOutcomeFingerprint)
                && IsSafeCanonicalRepositoryId(admission.PriorCanonicalRepositoryId)
                && admission.PriorReconciliationReference is null
                && admission.PriorFailureCategory == ProviderFailureCategory.None
                && admission.PriorReasonCode is null
                && admission.PriorRemediationCode is null
                && !admission.PriorRetryable
                && admission.PriorRetryAfter is null,
            ProviderPriorOutcomeDisposition.Unknown => ProviderAdapterGuards.IsSafeOperationReference(admission.PriorReconciliationReference)
                && admission.PriorCanonicalRepositoryId is null
                && (admission.PriorSafeOutcomeFingerprint is null || ProviderAdapterGuards.IsSafeFingerprint(admission.PriorSafeOutcomeFingerprint))
                && admission.PriorFailureCategory == ProviderFailureCategory.None
                && (admission.PriorReasonCode is null || ProviderAdapterGuards.IsSafeOpaqueValue(admission.PriorReasonCode))
                && admission.PriorRemediationCode is null
                && !admission.PriorRetryable
                && admission.PriorRetryAfter is null,
            ProviderPriorOutcomeDisposition.KnownFailure => admission.PriorFailureCategory != ProviderFailureCategory.None
                && Enum.IsDefined(admission.PriorFailureCategory)
                && ProviderAdapterGuards.IsSafeFingerprint(admission.PriorSafeOutcomeFingerprint)
                && admission.PriorCanonicalRepositoryId is null
                && admission.PriorReconciliationReference is null
                && ProviderAdapterGuards.IsSafeOpaqueValue(admission.PriorReasonCode)
                && (admission.PriorRemediationCode is null || ProviderAdapterGuards.IsSafeOpaqueValue(admission.PriorRemediationCode))
                && (admission.PriorRetryAfter is null
                    || (admission.PriorRetryAfter.Value >= TimeSpan.Zero
                        && admission.PriorRetryAfter.Value <= TimeSpan.FromHours(24))),
            _ => false,
        };
    }

    private static bool IsSafeCanonicalRepositoryId(string? canonicalRepositoryId)
        => canonicalRepositoryId is { Length: > 0 and <= 64 }
            && canonicalRepositoryId.All(char.IsAsciiDigit);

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

    private static string SafeHash(string value)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
