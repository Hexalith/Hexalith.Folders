using Hexalith.Folders.Authorization;

namespace Hexalith.Folders.Testing.Authentication;

/// <summary>Supplies a test identity without normalizing its identifiers.</summary>
/// <param name="authoritativeTenantId">The authoritative tenant identifier, if any.</param>
/// <param name="principalId">The authenticated principal identifier, if any.</param>
public sealed class TestTenantContextAccessor(string? authoritativeTenantId, string? principalId) : ITenantContextAccessor
{
    /// <inheritdoc />
    public string? AuthoritativeTenantId { get; private set; } = authoritativeTenantId;

    /// <inheritdoc />
    public string? PrincipalId { get; private set; } = principalId;

    /// <summary>Replaces the current identity for scenarios that change callers between operations.</summary>
    /// <param name="tenantId">The next authoritative tenant identifier, if any.</param>
    /// <param name="principalId">The next authenticated principal identifier, if any.</param>
    public void Set(string? tenantId, string? principalId)
    {
        AuthoritativeTenantId = tenantId;
        PrincipalId = principalId;
    }
}
