using Hexalith.Folders.Authorization;
using Hexalith.Folders.Server.Authentication;

namespace Hexalith.Folders.Server.Tests;

/// <summary>
/// Configurable identity, claim-transform, and authorization-validator test double used by
/// <see cref="BoundedDiagnosticReadBoundaryTests"/>.
/// </summary>
/// <param name="authoritativeTenantId">Authoritative tenant identifier, or <see langword="null"/> for unauthenticated callers.</param>
/// <param name="principalId">Authoritative principal identifier, or <see langword="null"/> for unauthenticated callers.</param>
/// <param name="validatorAllowed">Whether the EventStore authorization validator allows requests.</param>
internal sealed class DiagnosticBoundaryAuthStub(
    string? authoritativeTenantId,
    string? principalId,
    bool validatorAllowed = true) :
    ITenantContextAccessor,
    IEventStoreClaimTransformEvidenceAccessor,
    IEventStoreAuthorizationValidator
{
    /// <inheritdoc/>
    public string? AuthoritativeTenantId => authoritativeTenantId;

    /// <inheritdoc/>
    public string? PrincipalId => principalId;

    /// <inheritdoc/>
    public EventStoreClaimTransformEvidence GetEvidence(string actionToken)
        => string.IsNullOrWhiteSpace(authoritativeTenantId) || string.IsNullOrWhiteSpace(principalId)
            ? EventStoreClaimTransformEvidence.Missing()
            : EventStoreClaimTransformEvidence.Allowed(authoritativeTenantId, principalId, [actionToken]);

    /// <inheritdoc/>
    public Task<EventStoreAuthorizationValidationResult> ValidateAsync(
        EventStoreAuthorizationValidationRequest request,
        CancellationToken cancellationToken = default)
        => Task.FromResult(validatorAllowed
            ? EventStoreAuthorizationValidationResult.Allowed("validator_watermark_v1")
            : EventStoreAuthorizationValidationResult.Denied());
}
