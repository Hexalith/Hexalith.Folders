namespace Hexalith.Folders.Projections.TenantAccess;

public sealed class FolderTenantAccessProjection
{
    private Dictionary<string, long> _principalSequenceNumbers = new(StringComparer.Ordinal);
    private Dictionary<string, long> _configurationKeySequenceNumbers = new(StringComparer.Ordinal);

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

    public FolderTenantAccessProjection Clone()
        => new()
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
}
