namespace Hexalith.Folders.Contracts.Confidentiality;

/// <summary>
/// Resolves the active tenant-scoped confidential operational policy snapshot for pre-admission evaluation.
/// </summary>
public interface IConfidentialOperationPolicySource
{
    /// <summary>
    /// Resolves the effective confidential operational policy for <paramref name="tenantId"/>.
    /// Missing or invalid configuration must fail closed without echoing raw configuration values.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <returns>The resolved immutable policy snapshot.</returns>
    ConfidentialOperationPolicySnapshot ResolveForTenant(string tenantId);
}
