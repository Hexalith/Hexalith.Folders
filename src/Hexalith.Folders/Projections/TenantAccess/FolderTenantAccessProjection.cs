namespace Hexalith.Folders.Projections.TenantAccess;

public sealed class FolderTenantAccessProjection
{
    private Dictionary<string, long> _principalSequenceNumbers = new(StringComparer.Ordinal);
    private Dictionary<string, long> _configurationKeySequenceNumbers = new(StringComparer.Ordinal);
    private HashSet<long>? _processedSequenceNumbers;
    private int _processedSequenceNumbersCount;

    public string TenantId { get; init; } = string.Empty;

    public bool Enabled { get; set; }

    public Dictionary<string, FolderTenantPrincipalEvidence> Principals { get; init; } = new(StringComparer.Ordinal);

    public HashSet<string> ConfigurationKeys { get; init; } = new(StringComparer.Ordinal);

    public HashSet<string> RemovedConfigurationKeys { get; init; } = new(StringComparer.Ordinal);

    public Dictionary<string, FolderTenantEventEvidence> ProcessedMessages { get; init; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Highest event sequence number applied to tenant lifecycle state (<see cref="Enabled"/>).
    /// </summary>
    public long LifecycleSequenceNumber { get; set; }

    /// <summary>
    /// Highest event sequence number applied per principal identifier across grants, role changes, and revocations.
    /// </summary>
    public Dictionary<string, long> PrincipalSequenceNumbers
    {
        get => _principalSequenceNumbers;
        init => _principalSequenceNumbers = value is null
            ? new Dictionary<string, long>(StringComparer.Ordinal)
            : new Dictionary<string, long>(value, StringComparer.Ordinal);
    }

    /// <summary>
    /// Highest event sequence number applied per folders-scoped tenant configuration key.
    /// </summary>
    public Dictionary<string, long> ConfigurationKeySequenceNumbers
    {
        get => _configurationKeySequenceNumbers;
        init => _configurationKeySequenceNumbers = value is null
            ? new Dictionary<string, long>(StringComparer.Ordinal)
            : new Dictionary<string, long>(value, StringComparer.Ordinal);
    }

    public long Watermark { get; set; }

    public string ProjectionWatermark { get; set; } = string.Empty;

    public DateTimeOffset? LastEventTimestamp { get; set; }

    public bool ReplayConflict { get; set; }

    public bool MalformedEvidence { get; set; }

    /// <summary>
    /// Optimistic concurrency token. <see cref="IFolderTenantAccessProjectionStore.SaveAsync"/> rejects writes
    /// whose <see cref="Version"/> does not match the currently-stored version and increments the stored version
    /// on success.
    /// </summary>
    public long Version { get; set; }

    /// <summary>
    /// Checks in O(1) amortized time whether any entry in <see cref="ProcessedMessages"/> already uses
    /// <paramref name="sequenceNumber"/>.
    /// </summary>
    /// <param name="sequenceNumber">The event sequence number to test.</param>
    /// <returns><see langword="true"/> if a processed message already recorded <paramref name="sequenceNumber"/>; otherwise <see langword="false"/>.</returns>
    internal bool HasProcessedSequenceNumber(long sequenceNumber)
    {
        if (_processedSequenceNumbers is null || _processedSequenceNumbersCount != ProcessedMessages.Count)
        {
            HashSet<long> sequences = new(ProcessedMessages.Count);
            foreach (FolderTenantEventEvidence evidence in ProcessedMessages.Values)
            {
                _ = sequences.Add(evidence.SequenceNumber);
            }

            _processedSequenceNumbers = sequences;
            _processedSequenceNumbersCount = ProcessedMessages.Count;
        }

        return _processedSequenceNumbers.Contains(sequenceNumber);
    }

    /// <summary>
    /// Records processed message evidence and updates the O(1) processed sequence-number index.
    /// </summary>
    /// <param name="messageId">The message identifier.</param>
    /// <param name="evidence">The processed message evidence.</param>
    internal void RecordProcessedMessage(string messageId, FolderTenantEventEvidence evidence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        ArgumentNullException.ThrowIfNull(evidence);

        if (_processedSequenceNumbers is not null)
        {
            if (_processedSequenceNumbersCount == ProcessedMessages.Count)
            {
                if (ProcessedMessages.TryGetValue(messageId, out FolderTenantEventEvidence? previous))
                {
                    if (previous.SequenceNumber != evidence.SequenceNumber)
                    {
                        _processedSequenceNumbers = null;
                        _processedSequenceNumbersCount = 0;
                    }
                }
                else
                {
                    _ = _processedSequenceNumbers.Add(evidence.SequenceNumber);
                    _processedSequenceNumbersCount++;
                }
            }
            else
            {
                _processedSequenceNumbers = null;
                _processedSequenceNumbersCount = 0;
            }
        }

        ProcessedMessages[messageId] = evidence;
    }

    public FolderTenantAccessProjection Clone()
    {
        FolderTenantAccessProjection clone = new()
        {
            TenantId = TenantId,
            Enabled = Enabled,
            Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(Principals, StringComparer.Ordinal),
            ConfigurationKeys = new HashSet<string>(ConfigurationKeys, StringComparer.Ordinal),
            RemovedConfigurationKeys = new HashSet<string>(RemovedConfigurationKeys, StringComparer.Ordinal),
            ProcessedMessages = new Dictionary<string, FolderTenantEventEvidence>(ProcessedMessages, StringComparer.Ordinal),
            LifecycleSequenceNumber = LifecycleSequenceNumber,
            PrincipalSequenceNumbers = new Dictionary<string, long>(PrincipalSequenceNumbers, StringComparer.Ordinal),
            ConfigurationKeySequenceNumbers = new Dictionary<string, long>(ConfigurationKeySequenceNumbers, StringComparer.Ordinal),
            Watermark = Watermark,
            ProjectionWatermark = ProjectionWatermark,
            LastEventTimestamp = LastEventTimestamp,
            ReplayConflict = ReplayConflict,
            MalformedEvidence = MalformedEvidence,
            Version = Version,
        };

        if (_processedSequenceNumbers is not null && _processedSequenceNumbersCount == ProcessedMessages.Count)
        {
            clone._processedSequenceNumbers = new HashSet<long>(_processedSequenceNumbers);
            clone._processedSequenceNumbersCount = _processedSequenceNumbersCount;
        }

        return clone;
    }
}
