using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;

using Hexalith.Folders.Observability;
using Hexalith.Folders.Providers.Abstractions;

using Microsoft.Extensions.Options;

namespace Hexalith.Folders.Providers.RateLimiting;

/// <summary>Process-wide I-8 admission. No pending queue, per-tenant timers or unbounded key cache.</summary>
internal sealed class TokenBucketProviderRateLimiter : IProviderRateLimiter, IDisposable
{
    private readonly TimeSpan _period;
    private readonly ProviderRateLimitingOptions _options;
    private readonly TimeProvider _clock;
    private readonly IFolderTelemetryEmitter _telemetry;
    private readonly Dictionary<string, (TokenBucketRateLimiter Global, ConcurrencyLimiter Slots)> _providers = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private readonly Dictionary<(string Tenant, string Provider), (TokenBucketRateLimiter Bucket, long LastUse)> _tenants = [];
    private readonly Dictionary<(string Tenant, string Provider), ProviderRateLimitChaosTelemetry> _windows = [];
    private long _lastSweep;

    /// <summary>Creates one shared set of budgets for all registered transports.</summary>
    public TokenBucketProviderRateLimiter(
        IOptions<ProviderRateLimitingOptions> options,
        TimeProvider clock,
        IFolderTelemetryEmitter telemetry)
        : this(options, clock, telemetry, TimeSpan.FromMinutes(1))
    {
    }

    internal TokenBucketProviderRateLimiter(IOptions<ProviderRateLimitingOptions> options, TimeProvider clock,
        IFolderTelemetryEmitter telemetry, TimeSpan period)
    {
        _period = period;
        _options = options.Value;
        _clock = clock;
        _lastSweep = clock.GetTimestamp();
        _telemetry = telemetry;
        foreach (string provider in new[] { "github", "forgejo" })
        {
            _providers.Add(provider, (CreateBucket(_options.GlobalLimit), new ConcurrencyLimiter(
                new ConcurrencyLimiterOptions { PermitLimit = _options.GlobalLimit, QueueLimit = 0 })));
        }
    }

    /// <inheritdoc />
    public bool HasCapacity(string tenantId, string provider)
    {
        lock (_gate)
        {
            // Unknown families are left to the provider resolver. They cannot acquire a wire permit.
            if (!_providers.TryGetValue(provider, out var budget)) return true;
            return (!_tenants.TryGetValue((tenantId, provider), out var tenant) || Available(tenant.Bucket))
                && Available(budget.Global) && budget.Slots.GetStatistics()!.CurrentAvailablePermits > 0;
        }
    }

    /// <inheritdoc />
    public int BurstLimit => Math.Min(_options.TenantLimit, _options.GlobalLimit);

    /// <inheritdoc />
    public ProviderRateLimitLease Acquire(string tenantId, string provider, bool prepaid = false)
    {
        lock (_gate)
        {
            if (!_providers.TryGetValue(provider, out var budget)) return new(null, _period);
            RateLimitLease slot = budget.Slots.AttemptAcquire();
            if (!slot.IsAcquired)
            {
                slot.Dispose();
                return new(null, TimeSpan.FromSeconds(1));
            }

            if (prepaid || TryReserve(tenantId, provider, 1)) return new(slot, null);
            slot.Dispose();
            return new(null, _period);
        }
    }

    /// <inheritdoc />
    public bool TryReserve(string tenantId, string provider, int count)
    {
        lock (_gate)
        {
            long now = _clock.GetTimestamp();
            SweepIdleTenants(now);
            if (count < 1 || count > BurstLimit || !_providers.TryGetValue(provider, out var budget)
                || !Available(budget.Global, count)) return false;

            bool exists = _tenants.TryGetValue((tenantId, provider), out var tenant);
            if (exists && !Available(tenant.Bucket, count)) return false;

            // Both balances are protected by the same lock. No other consumer can debit
            // either one between this check and the two withdrawals.
            TokenBucketRateLimiter bucket = exists ? tenant.Bucket : CreateBucket(_options.TenantLimit);
            using RateLimitLease local = bucket.AttemptAcquire(count);
            using RateLimitLease global = budget.Global.AttemptAcquire(count);
            _tenants[(tenantId, provider)] = (bucket, now);
            return local.IsAcquired && global.IsAcquired;
        }
    }

    /// <inheritdoc />
    public TimeSpan? Observe(string tenantId, string provider, HttpResponseMessage response, int attempt, TimeSpan waited)
    {
        bool limited = response.StatusCode == HttpStatusCode.TooManyRequests;
        bool crossed;
        lock (_gate)
        {
            var key = (tenantId, provider);
            if (!_windows.TryGetValue(key, out ProviderRateLimitChaosTelemetry? window))
            {
                _windows[key] = window = new();
            }

            crossed = window.Record(_clock, _clock.GetTimestamp(), limited);
        }

        if (crossed)
        {
            _telemetry.RecordProviderFailure(ProviderFailureCategory.ProviderRateLimited);
        }

        if (!limited || attempt >= _options.MaximumRetries)
        {
            return null;
        }

        TimeSpan delay = TimeSpan.FromMilliseconds((100 << attempt) + Random.Shared.Next(1, 101));
        var retry = response.Headers.RetryAfter;
        if (retry is null && response.Headers.Contains("Retry-After"))
        {
            // A malformed or overflowing hint must not become an immediate retry.
            return null;
        }

        TimeSpan? hint = retry?.Delta ?? retry?.Date - _clock.GetUtcNow();
        if (retry is null && string.Equals(provider, "github", StringComparison.Ordinal)
            && response.Headers.TryGetValues("X-RateLimit-Reset", out IEnumerable<string>? reset))
        {
            if (reset.ToArray() is not [string epoch]
                || !long.TryParse(epoch, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds)
                || seconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
            {
                // A malformed, multi-valued, or overflowing reset hint must not become an immediate retry.
                return null;
            }

            TimeSpan resetDelay = DateTimeOffset.FromUnixTimeSeconds(seconds) - _clock.GetUtcNow();
            if (resetDelay > TimeSpan.Zero)
            {
                hint = resetDelay;
            }
        }

        if (hint > delay)
        {
            delay = hint.Value;
        }

        return delay <= _options.MaximumWait - waited ? delay : null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var tenant in _tenants.Values)
            {
                tenant.Bucket.Dispose();
            }

            _tenants.Clear();
            _windows.Clear();
            foreach (var budget in _providers.Values)
            {
                budget.Global.Dispose();
                budget.Slots.Dispose();
            }
        }
    }

    private TokenBucketRateLimiter CreateBucket(int limit) => new(new TokenBucketRateLimiterOptions
    {
        TokenLimit = limit,
        TokensPerPeriod = limit,
        ReplenishmentPeriod = _period,
        QueueLimit = 0,
        AutoReplenishment = false,
    });

    private static bool Available(TokenBucketRateLimiter bucket, int count = 1)
    {
        bucket.TryReplenish();
        return bucket.GetStatistics()!.CurrentAvailablePermits >= count;
    }

    private void SweepIdleTenants(long now)
    {
        if (_clock.GetElapsedTime(_lastSweep, now) < _period)
        {
            return;
        }

        _lastSweep = now;
        foreach (var (key, tenant) in _tenants.ToArray())
        {
            if (_clock.GetElapsedTime(tenant.LastUse, now) >= _period + _period)
            {
                _tenants.Remove(key);
                tenant.Bucket.Dispose();
            }
        }

        foreach (var key in _windows.Keys.Where(key => !_tenants.ContainsKey(key)).ToArray())
        {
            _windows.Remove(key);
        }
    }
}
