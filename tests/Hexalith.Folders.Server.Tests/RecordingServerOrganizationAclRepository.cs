using Hexalith.Folders.Aggregates.Organization;

namespace Hexalith.Folders.Server.Tests;

/// <summary>
/// Recording <see cref="IOrganizationAclRepository"/> test double that counts stream-name constructions,
/// loads, idempotency lookups, and append attempts to prove no-touch denial guarantees.
/// </summary>
internal sealed class RecordingServerOrganizationAclRepository : IOrganizationAclRepository
{
    private readonly Dictionary<string, string> _idempotencyFingerprints = new(StringComparer.Ordinal);
    private OrganizationState _state;

    /// <summary>
    /// Initializes a new instance of the <see cref="RecordingServerOrganizationAclRepository"/> class.
    /// </summary>
    /// <param name="initialState">Optional initial organization state; defaults to <see cref="OrganizationState.Empty"/>.</param>
    public RecordingServerOrganizationAclRepository(OrganizationState? initialState = null)
    {
        _state = initialState ?? OrganizationState.Empty;
    }

    /// <summary>Gets the number of times <see cref="CreateStreamName"/> was called.</summary>
    public int StreamNamesConstructed { get; private set; }

    /// <summary>Gets the number of times <see cref="Load"/> was called.</summary>
    public int StreamsLoaded { get; private set; }

    /// <summary>Gets the number of times <see cref="AppendIfFingerprintAbsent"/> was called.</summary>
    public int AppendsAttempted { get; private set; }

    /// <summary>Gets the total number of events appended.</summary>
    public int EventsAppended { get; private set; }

    /// <summary>Gets the number of times <see cref="TryGetIdempotencyFingerprint"/> was called.</summary>
    public int IdempotencyLookups { get; private set; }

    /// <summary>Gets or sets a forced append outcome for race-condition tests.</summary>
    public OrganizationAclAppendOutcome? ForcedAppendOutcome { get; set; }

    /// <summary>Gets the current in-memory organization state.</summary>
    public OrganizationState State => _state;

    /// <inheritdoc/>
    public OrganizationStreamName CreateStreamName(string managedTenantId, string organizationId)
    {
        StreamNamesConstructed++;
        return OrganizationStreamName.Create(managedTenantId, organizationId);
    }

    /// <inheritdoc/>
    public OrganizationState Load(OrganizationStreamName streamName)
    {
        ArgumentNullException.ThrowIfNull(streamName);
        StreamsLoaded++;
        return _state;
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
            return forced;
        }

        string ledgerKey = $"{streamName.Value}|{idempotencyKey}";
        if (_idempotencyFingerprints.TryGetValue(ledgerKey, out string? existing))
        {
            return string.Equals(existing, fingerprint, StringComparison.Ordinal)
                ? OrganizationAclAppendOutcome.FingerprintMatched
                : OrganizationAclAppendOutcome.FingerprintConflict;
        }

        _state = _state.Apply(events);
        _idempotencyFingerprints[ledgerKey] = fingerprint;
        EventsAppended += events.Count;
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
        return _idempotencyFingerprints.TryGetValue($"{streamName.Value}|{idempotencyKey}", out fingerprint);
    }
}
