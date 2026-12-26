namespace Hexalith.Folders.Observability;

/// <summary>Process-local observation of authorized work. Never queried by tenant or persisted in a fold.</summary>
internal sealed class ReadinessObservations
{
    private const int Capacity = 4096;
    private readonly Lock _gate = new();
    private readonly Dictionary<(string Tenant, string Folder, long Sequence), DateTimeOffset> _pending = [];
    private DateTimeOffset? _committed;
    private DateTimeOffset? _visible;
    private TimeSpan _completionLag;
    private DateTimeOffset? _provider;
    private DateTimeOffset? _providerFailure;
    private DateTimeOffset? _overflow;

    /// <summary>Starts tracking before any store I/O, retaining failures until a durable retry.</summary>
    internal void Deliver(string tenant, string folder, long sequence, DateTimeOffset committed, DateTimeOffset? observedAt = null)
    {
        lock (_gate)
        {
            (string Tenant, string Folder, long Sequence) key = (tenant, folder, sequence);
            if (_pending.ContainsKey(key))
            {
                return;
            }

            if (_pending.Count >= Capacity)
            {
                DateTimeOffset overflowAt = observedAt ?? committed;
                if (_overflow is null || overflowAt > _overflow)
                {
                    _overflow = overflowAt;
                }

                return;
            }

            _pending.Add(key, committed);
        }
    }

    /// <summary>Removes a terminal non-retryable delivery so it cannot permanently pin pending lag.</summary>
    internal void Abandon(string tenant, string folder, long sequence)
    {
        lock (_gate)
        {
            _pending.Remove((tenant, folder, sequence));
        }
    }

    /// <summary>Confirms checkpoint visibility. The original persistence time fences replay and expiry.</summary>
    internal void Confirm(string tenant, string folder, long sequence, DateTimeOffset now, bool alreadyVisible = false,
        DateTimeOffset? firstVisible = null)
    {
        lock (_gate)
        {
            if (!_pending.Remove((tenant, folder, sequence), out DateTimeOffset committed))
            {
                return;
            }

            // Checkpoint durability at sequence subsumes any earlier pending deliveries on the same folder.
            List<(string Tenant, string Folder, long Sequence)>? subsumed = null;
            foreach ((string Tenant, string Folder, long Sequence) key in _pending.Keys)
            {
                if (key.Sequence < sequence
                    && string.Equals(key.Tenant, tenant, StringComparison.Ordinal)
                    && string.Equals(key.Folder, folder, StringComparison.Ordinal))
                {
                    (subsumed ??= []).Add(key);
                }
            }

            if (subsumed is not null)
            {
                foreach ((string Tenant, string Folder, long Sequence) key in subsumed)
                {
                    _pending.Remove(key);
                }
            }

            // A peer may have published a newer observation during validation.
            // Compare future evidence against the current clock, not the earlier read.
            DateTimeOffset visible = firstVisible ?? now;
            if (_committed is null || committed > _committed || _committed > now)
            {
                _committed = committed;
                _visible = visible;
                _completionLag = visible - committed;
            }
            else if (!alreadyVisible && visible - committed > _completionLag)
            {
                // A slower, older stream can finish after a newer stream. Keep its lag
                // until a newer commit is visible, without advancing the freshness clock.
                _completionLag = visible - committed;
            }
        }
    }

    /// <summary>Records only the existence and disposition of actual authorized observations.</summary>
    internal void ObserveProvider(DateTimeOffset observed, bool success)
    {
        lock (_gate)
        {
            if (_provider is null || observed > _provider)
            {
                _provider = observed;
            }

            if (!success && (_providerFailure is null || observed > _providerFailure))
            {
                _providerFailure = observed;
            }
        }
    }

    /// <summary>Returns only aggregate evidence. An unrelated success cannot hide another pending stream or recent failure.</summary>
    internal (DateTimeOffset? Commit, DateTimeOffset? Visible, DateTimeOffset? Pending,
        bool FuturePending, TimeSpan CompletionLag, DateTimeOffset? Provider, bool ProviderFailure, bool Overflow) Read(DateTimeOffset now, TimeSpan lifetime)
    {
        lock (_gate)
        {
            DateTimeOffset? oldest = null;
            bool future = false;
            foreach (DateTimeOffset pending in _pending.Values)
            {
                future |= pending > now;
                if (oldest is null || pending < oldest)
                {
                    oldest = pending;
                }
            }

            bool providerFailure = _providerFailure is { } failureAt && now >= failureAt && now - failureAt < lifetime;
            bool overflow = _overflow is { } overflowAt && now >= overflowAt && now - overflowAt < lifetime;
            return (_committed, _visible, oldest, future, _completionLag, _provider, providerFailure, overflow);
        }
    }
}
