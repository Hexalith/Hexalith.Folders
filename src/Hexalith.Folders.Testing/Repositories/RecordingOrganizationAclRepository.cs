using Hexalith.Folders.Aggregates.Organization;

namespace Hexalith.Folders.Testing.Repositories;

/// <summary>
/// In-memory test double for organization ACL gates. It cannot demonstrate durable persistence
/// or substitute for production actor-folded registration.
/// </summary>
internal sealed class RecordingOrganizationAclRepository : IOrganizationAclRepository
{
    private readonly Dictionary<(string Stream, string Key), string> _idempotencyFingerprints = [];
    private readonly Dictionary<string, OrganizationState> _states = new(StringComparer.Ordinal);

    /// <summary>Gets the append attempt count, including rejected attempts.</summary>
    public int AppendsAttempted { get; private set; }

    /// <summary>Gets the fingerprint lookup count.</summary>
    public int IdempotencyLookups { get; private set; }

    /// <summary>Gets the audit resource query count.</summary>
    public int AuditResourcesQueried { get; private set; }

    /// <summary>Gets the diagnostics query count.</summary>
    public int DiagnosticsQueried { get; private set; }

    /// <summary>Gets the number of events appended by the caller, excluding simulated competing writes.</summary>
    public int EventsAppended { get; private set; }

    /// <summary>Gets the stream load count.</summary>
    public int StreamsLoaded { get; private set; }

    /// <summary>Gets the stream name construction count.</summary>
    public int StreamNamesConstructed { get; private set; }

    /// <summary>Gets the most recently observed stream name.</summary>
    public string? LastStreamName { get; private set; }

    /// <summary>Gets or sets an explicit outcome that bypasses writes.</summary>
    public OrganizationAclAppendOutcome? ForcedAppendOutcome { get; set; }

    /// <inheritdoc/>
    public OrganizationState Load(OrganizationStreamName streamName)
    {
        ArgumentNullException.ThrowIfNull(streamName);
        StreamsLoaded++;
        LastStreamName = streamName.Value;
        return _states.GetValueOrDefault(streamName.Value, OrganizationState.Empty);
    }

    /// <inheritdoc/>
    public OrganizationStreamName CreateStreamName(string managedTenantId, string organizationId)
    {
        StreamNamesConstructed++;
        OrganizationStreamName streamName = OrganizationStreamName.Create(managedTenantId, organizationId);
        LastStreamName = streamName.Value;
        return streamName;
    }

    /// <inheritdoc/>
    public OrganizationAclAppendOutcome AppendIfFingerprintAbsent(
        OrganizationStreamName streamName,
        string idempotencyKey,
        string fingerprint,
        IReadOnlyList<IOrganizationAclEvent> events)
    {
        ArgumentNullException.ThrowIfNull(streamName);
        AppendsAttempted++;
        if (ForcedAppendOutcome is { } forced)
        {
            LastStreamName = streamName.Value;
            return forced;
        }

        var ledgerKey = (streamName.Value, idempotencyKey);
        if (_idempotencyFingerprints.TryGetValue(ledgerKey, out string? priorFingerprint))
        {
            return string.Equals(priorFingerprint, fingerprint, StringComparison.Ordinal)
                ? OrganizationAclAppendOutcome.FingerprintMatched
                : OrganizationAclAppendOutcome.FingerprintConflict;
        }

        EventsAppended += events.Count;
        LastStreamName = streamName.Value;
        _states[streamName.Value] = _states.GetValueOrDefault(streamName.Value, OrganizationState.Empty).Apply(events);
        _idempotencyFingerprints[ledgerKey] = fingerprint;
        return OrganizationAclAppendOutcome.Appended;
    }

    /// <inheritdoc/>
    public bool TryGetIdempotencyFingerprint(
        string managedTenantId,
        string organizationId,
        string idempotencyKey,
        out string? fingerprint)
    {
        IdempotencyLookups++;
        OrganizationStreamName streamName = OrganizationStreamName.Create(managedTenantId, organizationId);
        return _idempotencyFingerprints.TryGetValue((streamName.Value, idempotencyKey), out fingerprint);
    }

    /// <summary>Seeds the specified stream without recording any calls to the port.</summary>
    public void Seed(OrganizationStreamName streamName, OrganizationState state)
        => _states[streamName.Value] = state;

    /// <summary>Seeds a fingerprint without simulating an append.</summary>
    public void RecordIdempotency(string managedTenantId, string organizationId, string idempotencyKey, string fingerprint)
    {
        OrganizationStreamName streamName = OrganizationStreamName.Create(managedTenantId, organizationId);
        _idempotencyFingerprints[(streamName.Value, idempotencyKey)] = fingerprint;
    }
}
