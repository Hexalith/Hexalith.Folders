using System.Threading.RateLimiting;

namespace Hexalith.Folders.Providers.RateLimiting;

/// <summary>Owns an outbound slot until the transport returns or faults.</summary>
/// <param name="Slot">The acquired concurrency slot, absent when rejected.</param>
/// <param name="RetryAfter">Bounded guidance for pre-dispatch rejection.</param>
internal readonly record struct ProviderRateLimitLease(RateLimitLease? Slot, TimeSpan? RetryAfter) : IDisposable
{
    /// <summary>Gets whether dispatch is permitted.</summary>
    internal bool IsAcquired => Slot?.IsAcquired == true;

    /// <inheritdoc />
    public void Dispose() => Slot?.Dispose();
}
