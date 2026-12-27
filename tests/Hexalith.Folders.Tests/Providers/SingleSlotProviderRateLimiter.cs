using System.Threading.RateLimiting;

using Hexalith.Folders.Providers.RateLimiting;

namespace Hexalith.Folders.Tests.Providers;

/// <summary>Enforces a strict single-slot concurrency limit without token-bucket replenishment races.</summary>
internal sealed class SingleSlotProviderRateLimiter : IProviderRateLimiter, IDisposable
{
    private readonly ConcurrencyLimiter _slots = new(new ConcurrencyLimiterOptions
    {
        PermitLimit = 1,
        QueueLimit = 0,
    });

    /// <summary>Gets the current number of available concurrency permits.</summary>
    public int AvailablePermits => (int)_slots.GetStatistics()!.CurrentAvailablePermits;

    /// <inheritdoc />
    public int BurstLimit => 30;

    /// <inheritdoc />
    public bool HasCapacity(string tenantId, string provider) => AvailablePermits > 0;

    /// <inheritdoc />
    public ProviderRateLimitLease Acquire(string tenantId, string provider, bool prepaid = false)
    {
        RateLimitLease slot = _slots.AttemptAcquire();
        if (slot.IsAcquired)
        {
            return new ProviderRateLimitLease(slot, null);
        }

        slot.Dispose();
        return new ProviderRateLimitLease(null, TimeSpan.FromSeconds(1));
    }

    /// <inheritdoc />
    public bool TryReserve(string tenantId, string provider, int count) => count > 0;

    /// <inheritdoc />
    public TimeSpan? Observe(string tenantId, string provider, HttpResponseMessage response, int attempt, TimeSpan waited)
        => null;

    /// <inheritdoc />
    public void Dispose() => _slots.Dispose();
}
