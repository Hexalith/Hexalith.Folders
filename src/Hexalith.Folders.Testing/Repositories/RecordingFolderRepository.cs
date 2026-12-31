using Hexalith.Folders.Aggregates.Folder;

namespace Hexalith.Folders.Testing.Repositories;

/// <summary>
/// In-memory test double for folder gates and workers. A single test controls append ordering.
/// It cannot demonstrate durable persistence, concurrency safety, or production registration.
/// </summary>
internal sealed class RecordingFolderRepository : IFolderRepository
{
    private readonly Dictionary<(string Stream, string Key), string> _idempotencyFingerprints = [];
    private readonly Dictionary<string, FolderState> _states = new(StringComparer.Ordinal);

    /// <summary>Gets the audit resource query count.</summary>
    public int AuditResourcesQueried { get; private set; }

    /// <summary>Gets the diagnostics query count.</summary>
    public int DiagnosticsQueried { get; private set; }

    /// <summary>Gets the number of events appended by the caller, excluding simulated competing writes.</summary>
    public int EventsAppended { get; private set; }

    /// <summary>Gets the number of simulated competing events applied.</summary>
    public int ConcurrentEventsApplied { get; private set; }

    /// <summary>Gets the provider readiness check count.</summary>
    public int ProviderReadinessChecked { get; private set; }

    /// <summary>Gets the repository creation count.</summary>
    public int RepositoriesCreated { get; private set; }

    /// <summary>Gets the stream load count.</summary>
    public int StreamsLoaded { get; private set; }

    /// <summary>Gets the stream name construction count.</summary>
    public int StreamNamesConstructed { get; private set; }

    /// <summary>Gets the fingerprint lookup count.</summary>
    public int IdempotencyLookups { get; private set; }

    /// <summary>Gets the append attempt count, including rejected attempts.</summary>
    public int AppendsAttempted { get; private set; }

    /// <summary>Gets or sets whether to report an unavailable fingerprint ledger.</summary>
    public bool IdempotencyUnavailable { get; set; }

    /// <summary>Gets or sets whether to simulate a competing append.</summary>
    public bool SimulateAppendConflict { get; set; }

    /// <summary>Gets or sets whether to reject a fresh key as conflicting.</summary>
    public bool SimulateFingerprintConflict { get; set; }

    /// <summary>Gets or sets an explicit outcome that bypasses writes.</summary>
    public FolderAppendOutcome? SimulatedAppendOutcome { get; set; }

    /// <summary>Gets or sets the competing events applied during a simulated append conflict.</summary>
    public IReadOnlyList<IFolderEvent> ConcurrentAppendEvents { get; set; } = [];

    /// <summary>Gets the synthetic stream and key label of the most recent successful append.</summary>
    public string? LastDurableKey { get; private set; }

    /// <summary>Gets the most recently observed stream name.</summary>
    public string? LastStreamName { get; private set; }

    /// <summary>Gets the most recent successful batch for in-process test assertions only.</summary>
    public IReadOnlyList<IFolderEvent> LastAppendedEvents { get; private set; } = [];

    /// <inheritdoc/>
    public FolderState Load(FolderStreamName streamName)
    {
        StreamsLoaded++;
        LastStreamName = streamName.Value;
        return _states.TryGetValue(streamName.Value, out FolderState? state) ? state : FolderState.Empty;
    }

    /// <inheritdoc/>
    public FolderStreamName CreateStreamName(string managedTenantId, string folderId)
    {
        StreamNamesConstructed++;
        FolderStreamName streamName = FolderStreamName.Create(managedTenantId, folderId);
        LastStreamName = streamName.Value;
        return streamName;
    }

    /// <inheritdoc/>
    public FolderAppendOutcome AppendIfFingerprintAbsent(
        FolderStreamName streamName,
        string idempotencyKey,
        string fingerprint,
        IReadOnlyList<IFolderEvent> events)
    {
        AppendsAttempted++;

        if (SimulatedAppendOutcome is { } simulatedOutcome)
        {
            return simulatedOutcome;
        }

        var ledgerKey = (streamName.Value, idempotencyKey);

        if (_idempotencyFingerprints.TryGetValue(ledgerKey, out string? priorFingerprint))
        {
            // Do NOT set LastDurableKey on a fingerprint mismatch/match short-circuit:
            // the assertion `LastDurableKey.ShouldBeNull()` on side-effect-rejected paths
            // is meaningful only if successful-append intent is the only thing that sets it.
            return string.Equals(priorFingerprint, fingerprint, StringComparison.Ordinal)
                ? FolderAppendOutcome.FingerprintMatched
                : FolderAppendOutcome.FingerprintConflict;
        }

        if (SimulateFingerprintConflict)
        {
            return FolderAppendOutcome.FingerprintConflict;
        }

        if (SimulateAppendConflict)
        {
            if (ConcurrentAppendEvents.Count > 0)
            {
                ConcurrentEventsApplied += ConcurrentAppendEvents.Count;
                _states[streamName.Value] = Load(streamName).Apply(ConcurrentAppendEvents, streamName);
            }

            return FolderAppendOutcome.AppendConflict;
        }

        EventsAppended += events.Count;
        LastStreamName = streamName.Value;
        LastDurableKey = $"{streamName.Value}|{idempotencyKey}";
        LastAppendedEvents = events;
        _states[streamName.Value] = Load(streamName).Apply(events, streamName);
        _idempotencyFingerprints[ledgerKey] = fingerprint;
        return FolderAppendOutcome.Appended;
    }

    /// <inheritdoc/>
    public FolderIdempotencyLookupResult TryGetIdempotencyFingerprint(
        FolderStreamName streamName,
        string idempotencyKey,
        out string? fingerprint)
    {
        IdempotencyLookups++;
        fingerprint = null;
        if (IdempotencyUnavailable)
        {
            return FolderIdempotencyLookupResult.Unavailable;
        }

        var ledgerKey = (streamName.Value, idempotencyKey);
        return _idempotencyFingerprints.TryGetValue(ledgerKey, out fingerprint)
            ? FolderIdempotencyLookupResult.Found
            : FolderIdempotencyLookupResult.Missing;
    }

    /// <summary>Sets the starting state without simulating an append.</summary>
    public void Seed(FolderStreamName streamName, IReadOnlyList<IFolderEvent> events)
        => _states[streamName.Value] = FolderState.Empty.Apply(events, streamName);

    /// <summary>Sets the starting state without simulating an append.</summary>
    public void Seed(FolderStreamName streamName, FolderState state)
        => _states[streamName.Value] = state;

    /// <summary>Seeds a fingerprint without simulating an append.</summary>
    public void RecordIdempotency(string managedTenantId, string folderId, string idempotencyKey, string fingerprint)
    {
        FolderStreamName streamName = FolderStreamName.Create(managedTenantId, folderId);
        _idempotencyFingerprints[(streamName.Value, idempotencyKey)] = fingerprint;
    }
}
