namespace Hexalith.Folders.Providers.RateLimiting;

/// <summary>Admits verified provider operations with no waiting queue.</summary>
internal interface IProviderRateLimiter
{
    /// <summary>Checks current capacity without consuming a wire attempt.</summary>
    bool HasCapacity(string tenantId, string provider);

    /// <summary>Acquires a tenant and global permit for one wire attempt.</summary>
    ProviderRateLimitLease Acquire(string tenantId, string provider, bool prepaid = false);

    /// <summary>Maximum wire attempts that fit in a fresh tenant and provider window.</summary>
    int BurstLimit { get; }

    /// <summary>Debits both buckets together without occupying an additional connection slot.</summary>
    bool TryReserve(string tenantId, string provider, int count);

    /// <summary>Records a provider response and computes any safe delay for a read.</summary>
    TimeSpan? Observe(string tenantId, string provider, HttpResponseMessage response, int attempt, TimeSpan waited);
}
