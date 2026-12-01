using Hexalith.Folders.Authorization;
using Hexalith.Folders.Providers.Abstractions;

namespace Hexalith.Folders.Aggregates.Folder;

/// <summary>
/// Represents an authorized command-service request to bind an existing provider repository to a folder.
/// </summary>
/// <param name="AuthoritativeTenantId">The authoritative managed tenant identifier from authentication.</param>
/// <param name="PrincipalId">The acting principal identifier.</param>
/// <param name="ClaimTransformEvidence">The upstream claim-transform evidence.</param>
/// <param name="FolderId">The target folder identifier.</param>
/// <param name="RequestSchemaVersion">The command request schema version.</param>
/// <param name="ProviderBindingRef">The organization provider-binding reference.</param>
/// <param name="ExternalRepositoryRef">The opaque external repository reference.</param>
/// <param name="BranchRefPolicyRef">The branch-ref policy reference.</param>
/// <param name="CredentialScopeClass">The credential scope classification.</param>
/// <param name="CorrelationId">The correlation identifier.</param>
/// <param name="TaskId">The task identifier.</param>
/// <param name="IdempotencyKey">The idempotency key.</param>
/// <param name="PayloadTenantId">An optional client-supplied payload tenant identifier for mismatch detection.</param>
/// <param name="ClientControlledTenantValues">Client-controlled tenant values for mismatch checks.</param>
/// <param name="ClientControlledPrincipalValues">Client-controlled principal values for mismatch checks.</param>
/// <param name="IdempotencyAdmission">
/// The explicit durable idempotency admission for the requesting intent.
/// Must be supplied and match the canonical command intent fingerprint; <see langword="null"/> fails closed.
/// </param>
public sealed record BindRepositoryRequest(
    string? AuthoritativeTenantId,
    string PrincipalId,
    EventStoreClaimTransformEvidence ClaimTransformEvidence,
    string FolderId,
    string RequestSchemaVersion,
    string ProviderBindingRef,
    string ExternalRepositoryRef,
    string BranchRefPolicyRef,
    string CredentialScopeClass,
    string CorrelationId,
    string TaskId,
    string IdempotencyKey,
    string? PayloadTenantId,
    IReadOnlyDictionary<string, string?> ClientControlledTenantValues,
    IReadOnlyDictionary<string, string?> ClientControlledPrincipalValues,
    ProviderIdempotencyAdmission? IdempotencyAdmission = null);
