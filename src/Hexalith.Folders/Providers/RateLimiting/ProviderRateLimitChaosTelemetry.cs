namespace Hexalith.Folders.Providers.RateLimiting;

/// <summary>Detects C12 drift for one tenant and provider, without exporting either identifier.</summary>
internal sealed class ProviderRateLimitChaosTelemetry
{
    private readonly Queue<(long Timestamp, bool Limited)> _window = new();
    private int _limited;
    private int _streak;
    private bool _signalled;

    /// <summary>Detects a threshold crossing in the trailing minute. Caller serializes observations.</summary>
    internal bool Record(TimeProvider clock, long now, bool limited)
    {
        while (_window.TryPeek(out var oldest) && clock.GetElapsedTime(oldest.Timestamp, now) >= TimeSpan.FromMinutes(1))
        {
            if (_window.Dequeue().Limited)
            {
                _limited--;
            }
        }

        // Every entry corresponds to a metered attempt. Do not retain tenant names or response data.
        _window.Enqueue((now, limited));
        _limited += limited ? 1 : 0;
        _streak = limited ? Math.Min(_streak + 1, _window.Count) : 0;
        bool drift = _streak >= 5 || (_window.Count >= 10 && _limited * 5 > _window.Count);
        bool crossed = drift && !_signalled;
        _signalled = drift;
        return crossed;
    }
}
