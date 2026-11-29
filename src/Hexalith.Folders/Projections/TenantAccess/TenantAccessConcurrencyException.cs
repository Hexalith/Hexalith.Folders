namespace Hexalith.Folders.Projections.TenantAccess;

/// <summary>
/// Thrown by <see cref="IFolderTenantAccessProjectionStore.SaveAsync"/> when the projection's
/// <see cref="FolderTenantAccessProjection.Version"/> does not match the currently-stored version.
/// Callers retry the read-modify-write cycle a bounded number of times.
/// </summary>
/// <remarks>
/// Exhausted conditional-write conflicts confirm that no projection mutation was persisted. When compiled
/// against EventStore source or package version <c>5.7.2+</c> (<c>HEXALITH_EVENTSTORE_NO_EFFECT_EXCEPTION</c>),
/// this exception implements <c>IEventStoreNoEffectDeliveryException</c> so EventStore releases the fenced
/// subscription marker for exact redelivery when the Folders tenant handler executes first. Transient
/// persistence and timeout exceptions intentionally remain unmarked because their write outcome is unknown.
/// </remarks>
#if HEXALITH_EVENTSTORE_NO_EFFECT_EXCEPTION
public sealed class TenantAccessConcurrencyException : Exception, Hexalith.EventStore.Client.Subscriptions.IEventStoreNoEffectDeliveryException
#else
public sealed class TenantAccessConcurrencyException : Exception
#endif
{
    public TenantAccessConcurrencyException(string tenantId, long expectedVersion, long actualVersion)
        : base($"Optimistic concurrency conflict for tenant '{tenantId}': expected version {expectedVersion}, store has {actualVersion}.")
    {
        TenantId = tenantId;
        ExpectedVersion = expectedVersion;
        ActualVersion = actualVersion;
    }

    public string TenantId { get; }

    public long ExpectedVersion { get; }

    public long ActualVersion { get; }
}
