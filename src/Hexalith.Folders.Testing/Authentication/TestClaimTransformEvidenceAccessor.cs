using Hexalith.Folders.Authorization;

namespace Hexalith.Folders.Testing.Authentication;

/// <summary>Supplies predetermined claim-transform evidence for a test identity.</summary>
/// <param name="context">The identity to read each time evidence is requested.</param>
/// <param name="permissions">Fixed permission tokens, or <see langword="null"/> to grant the requested action.</param>
/// <param name="requireIdentity">Whether blank identifiers produce missing evidence.</param>
/// <param name="validateActionToken">Whether to reject a null, empty, or whitespace action token before producing evidence.</param>
/// <param name="coalesceNullIdentity">Whether present evidence uses empty strings in place of null identifiers.</param>
public sealed class TestClaimTransformEvidenceAccessor(
    ITenantContextAccessor context,
    IReadOnlyList<string>? permissions = null,
    bool requireIdentity = true,
    bool validateActionToken = true,
    bool coalesceNullIdentity = false) : IEventStoreClaimTransformEvidenceAccessor
{
    /// <summary>Gets an accessor that always reports missing evidence and ignores the requested action.</summary>
    public static TestClaimTransformEvidenceAccessor Missing { get; } = new(tenantId: null, principalId: null, validateActionToken: false);

    /// <summary>Creates an accessor with fixed tenant and principal identifiers.</summary>
    /// <param name="tenantId">The tenant identifier to report.</param>
    /// <param name="principalId">The principal identifier to report.</param>
    /// <param name="permissions">Fixed permission tokens, or <see langword="null"/> to grant the requested action.</param>
    /// <param name="requireIdentity">Whether blank identifiers produce missing evidence.</param>
    /// <param name="validateActionToken">Whether to reject a null, empty, or whitespace action token.</param>
    public TestClaimTransformEvidenceAccessor(
        string? tenantId,
        string? principalId,
        IReadOnlyList<string>? permissions = null,
        bool requireIdentity = true,
        bool validateActionToken = true)
        : this(new TestTenantContextAccessor(tenantId, principalId), permissions, requireIdentity, validateActionToken)
    {
    }

    /// <inheritdoc />
    public EventStoreClaimTransformEvidence GetEvidence(string actionToken)
    {
        if (validateActionToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(actionToken);
        }

        string? tenantId = context.AuthoritativeTenantId;
        string? principalId = context.PrincipalId;
        return requireIdentity && (string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(principalId))
            ? EventStoreClaimTransformEvidence.Missing()
            : EventStoreClaimTransformEvidence.Allowed(
                coalesceNullIdentity ? tenantId ?? string.Empty : tenantId,
                coalesceNullIdentity ? principalId ?? string.Empty : principalId,
                permissions ?? [actionToken]);
    }
}
