namespace Hexalith.Folders.Authorization;

/// <summary>Supplies the authoritative identity for a request.</summary>
public interface ITenantContextAccessor
{
    /// <summary>Gets the authoritative tenant identifier, if present.</summary>
    string? AuthoritativeTenantId { get; }

    /// <summary>Gets the authenticated principal identifier, if present.</summary>
    string? PrincipalId { get; }
}
