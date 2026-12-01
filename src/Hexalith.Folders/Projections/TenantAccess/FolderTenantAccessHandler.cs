using Hexalith.Folders.Authorization;

using Microsoft.Extensions.Logging;

namespace Hexalith.Folders.Projections.TenantAccess;

public sealed class FolderTenantAccessHandler(
    IFolderTenantAccessProjectionStore store,
    IUtcClock clock,
    TenantAccessOptions options,
    ILogger<FolderTenantAccessHandler>? logger = null)
{
    public async Task HandleAsync(FolderTenantAccessEvent @event, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        if (string.IsNullOrWhiteSpace(@event.TenantId))
        {
            return;
        }

        int attempts = Math.Max(1, options.ConcurrencyRetryAttempts);
        Exception? indeterminateFailure = null;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            try
            {
                await ApplyOnceAsync(@event, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (TenantAccessConcurrencyException) when (attempt + 1 < attempts)
            {
                logger?.LogDebug(
                    "Optimistic concurrency conflict applying tenant event {EventKind} for tenant {TenantId}; retry {Attempt} of {Attempts}.",
                    @event.Kind, @event.TenantId, attempt + 2, attempts);
            }
            catch (TenantAccessConcurrencyException) when (indeterminateFailure is not null)
            {
                // The final conflict proves only that its own attempt had no effect.
                throw new TenantAccessTransientPersistenceException(@event.TenantId, indeterminateFailure);
            }
            catch (TenantAccessTransientPersistenceException exception) when (attempt + 1 < attempts)
            {
                indeterminateFailure = exception;
                logger?.LogDebug(
                    "Transient persistence failure applying tenant event {EventKind} for tenant {TenantId}; retry {Attempt} of {Attempts}.",
                    @event.Kind, @event.TenantId, attempt + 2, attempts);
            }
            catch (TimeoutException exception) when (attempt + 1 < attempts)
            {
                indeterminateFailure = exception;
                logger?.LogDebug(
                    "Timeout applying tenant event {EventKind} for tenant {TenantId}; retry {Attempt} of {Attempts}.",
                    @event.Kind, @event.TenantId, attempt + 2, attempts);
            }
        }
    }

    private async Task ApplyOnceAsync(FolderTenantAccessEvent @event, CancellationToken cancellationToken)
    {
        FolderTenantAccessProjection projection = await store.GetAsync(@event.TenantId, cancellationToken).ConfigureAwait(false)
            ?? new FolderTenantAccessProjection { TenantId = @event.TenantId };

        if (IsMalformed(@event))
        {
            projection.MalformedEvidence = true;
            await store.SaveAsync(projection, cancellationToken).ConfigureAwait(false);
            return;
        }

        FolderTenantEventEvidence evidence = CreateEvidence(@event);
        if (projection.ProcessedMessages.TryGetValue(@event.MessageId, out FolderTenantEventEvidence? existing))
        {
            if (existing != evidence)
            {
                projection.ReplayConflict = true;
                await store.SaveAsync(projection, cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        if (HasConflictingSequenceNumber(projection, @event.SequenceNumber))
        {
            projection.ReplayConflict = true;
            await store.SaveAsync(projection, cancellationToken).ConfigureAwait(false);
            return;
        }

        PreserveLegacyLifecycleFloor(projection);
        bool applied = TryApply(projection, @event);
        projection.RecordProcessedMessage(@event.MessageId, evidence);

        if (@event.SequenceNumber > projection.Watermark)
        {
            projection.Watermark = @event.SequenceNumber;
            projection.ProjectionWatermark = $"{@event.TenantId}:{@event.SequenceNumber}";
            AdvanceLastEventTimestamp(projection, @event.Timestamp);
        }
        else if (applied)
        {
            AdvanceLastEventTimestamp(projection, @event.Timestamp);
            logger?.LogDebug(
                "Applied out-of-order tenant event {EventKind} for tenant {TenantId} at sequence {Sequence} below watermark {Watermark}.",
                @event.Kind, @event.TenantId, @event.SequenceNumber, projection.Watermark);
        }
        else
        {
            // Legitimate out-of-order at-least-once delivery superseded by a newer-sequence event for the
            // same state target. Recording dedup evidence without regressing state or flagging
            // MalformedEvidence keeps the tenant healthy through normal pub/sub redelivery patterns.
            logger?.LogDebug(
                "Ignored superseded out-of-order tenant event {EventKind} for tenant {TenantId} at sequence {Sequence} <= watermark {Watermark}.",
                @event.Kind, @event.TenantId, @event.SequenceNumber, projection.Watermark);
        }

        await store.SaveAsync(projection, cancellationToken).ConfigureAwait(false);
    }

    private static bool TryApply(FolderTenantAccessProjection projection, FolderTenantAccessEvent @event)
    {
        switch (@event.Kind)
        {
            case FolderTenantAccessEventKind.TenantCreated:
            case FolderTenantAccessEventKind.TenantEnabled:
                if (@event.SequenceNumber <= GetEffectiveLifecycleSequenceNumber(projection))
                {
                    return false;
                }

                projection.Enabled = true;
                projection.LifecycleSequenceNumber = @event.SequenceNumber;
                return true;
            case FolderTenantAccessEventKind.TenantDisabled:
                if (@event.SequenceNumber <= GetEffectiveLifecycleSequenceNumber(projection))
                {
                    return false;
                }

                projection.Enabled = false;
                projection.LifecycleSequenceNumber = @event.SequenceNumber;
                return true;
            case FolderTenantAccessEventKind.UserAddedToTenant:
            case FolderTenantAccessEventKind.UserRoleChanged:
                if (string.IsNullOrWhiteSpace(@event.PrincipalId) || string.IsNullOrWhiteSpace(@event.Role))
                {
                    return false;
                }

                if (@event.SequenceNumber <= GetEffectivePrincipalSequenceNumber(projection, @event.PrincipalId))
                {
                    return false;
                }

                projection.Principals[@event.PrincipalId] = new FolderTenantPrincipalEvidence(@event.PrincipalId, @event.Role);
                projection.PrincipalSequenceNumbers[@event.PrincipalId] = @event.SequenceNumber;
                return true;
            case FolderTenantAccessEventKind.UserRemovedFromTenant:
                if (string.IsNullOrWhiteSpace(@event.PrincipalId))
                {
                    return false;
                }

                if (@event.SequenceNumber <= GetEffectivePrincipalSequenceNumber(projection, @event.PrincipalId))
                {
                    return false;
                }

                _ = projection.Principals.Remove(@event.PrincipalId);
                projection.PrincipalSequenceNumbers[@event.PrincipalId] = @event.SequenceNumber;
                return true;
            case FolderTenantAccessEventKind.TenantConfigurationSet:
                return TryAddConfigurationKey(projection, @event.ConfigurationKey, @event.SequenceNumber);
            case FolderTenantAccessEventKind.TenantConfigurationRemoved:
                return TryRemoveConfigurationKey(projection, @event.ConfigurationKey, @event.SequenceNumber);
            case FolderTenantAccessEventKind.TenantUpdated:
            default:
                return false;
        }
    }

    private static bool TryAddConfigurationKey(FolderTenantAccessProjection projection, string? key, long sequenceNumber)
    {
        if (key is null || !IsFoldersConfigurationKey(key))
        {
            return false;
        }

        if (sequenceNumber <= GetEffectiveConfigurationKeySequenceNumber(projection, key))
        {
            return false;
        }

        _ = projection.ConfigurationKeys.Add(key);
        _ = projection.RemovedConfigurationKeys.Remove(key);
        projection.ConfigurationKeySequenceNumbers[key] = sequenceNumber;
        return true;
    }

    private static bool TryRemoveConfigurationKey(FolderTenantAccessProjection projection, string? key, long sequenceNumber)
    {
        if (key is null || !IsFoldersConfigurationKey(key))
        {
            return false;
        }

        if (sequenceNumber <= GetEffectiveConfigurationKeySequenceNumber(projection, key))
        {
            return false;
        }

        _ = projection.ConfigurationKeys.Remove(key);
        _ = projection.RemovedConfigurationKeys.Add(key);
        projection.ConfigurationKeySequenceNumbers[key] = sequenceNumber;
        return true;
    }

    private static void AdvanceLastEventTimestamp(FolderTenantAccessProjection projection, DateTimeOffset timestamp)
    {
        if (projection.LastEventTimestamp is null || timestamp > projection.LastEventTimestamp.Value)
        {
            projection.LastEventTimestamp = timestamp;
        }
    }

    private static bool HasConflictingSequenceNumber(FolderTenantAccessProjection projection, long sequenceNumber)
        => projection.HasProcessedSequenceNumber(sequenceNumber);

    private static void PreserveLegacyLifecycleFloor(FolderTenantAccessProjection projection)
    {
        if (projection.LifecycleSequenceNumber == 0 && projection.Watermark > 0)
        {
            long effectiveLifecycleFloor = GetEffectiveLifecycleSequenceNumber(projection);
            if (effectiveLifecycleFloor > 0)
            {
                projection.LifecycleSequenceNumber = effectiveLifecycleFloor;
            }
        }
    }

    private static long GetEffectiveLifecycleSequenceNumber(FolderTenantAccessProjection projection)
    {
        if (projection.LifecycleSequenceNumber > 0)
        {
            return projection.LifecycleSequenceNumber;
        }

        long maxRecordedLifecycle = 0;
        long maxProcessedSequence = 0;
        foreach (FolderTenantEventEvidence item in projection.ProcessedMessages.Values)
        {
            if (item.SequenceNumber > maxProcessedSequence)
            {
                maxProcessedSequence = item.SequenceNumber;
            }

            if (IsLifecycleEventType(item.EventTypeName) && item.SequenceNumber > maxRecordedLifecycle)
            {
                maxRecordedLifecycle = item.SequenceNumber;
            }
        }

        if (maxRecordedLifecycle > 0)
        {
            return maxRecordedLifecycle;
        }

        // A seeded or legacy projection whose Watermark is not accounted for by ProcessedMessages
        // (whether Enabled is true or false), or any projection already marked Enabled=true without
        // a recorded lifecycle sequence, treats Watermark as the lifecycle floor so older out-of-order
        // lifecycle events cannot re-enable or revert it. Conversely, a brand-new projection that has
        // only processed non-lifecycle events (e.g. an out-of-order UserAddedToTenant before TenantCreated)
        // has Enabled=false and ProcessedMessages covering Watermark, so its lifecycle floor remains 0.
        return projection.Watermark > 0 && (projection.Enabled || maxProcessedSequence < projection.Watermark)
            ? projection.Watermark
            : 0;
    }

    private static long GetEffectivePrincipalSequenceNumber(FolderTenantAccessProjection projection, string principalId)
    {
        if (projection.PrincipalSequenceNumbers.TryGetValue(principalId, out long sequenceNumber))
        {
            return sequenceNumber;
        }

        if (projection.Principals.ContainsKey(principalId))
        {
            return projection.Watermark;
        }

        HashSet<long>? trackedPrincipalSequences = projection.PrincipalSequenceNumbers.Count > 0
            ? [.. projection.PrincipalSequenceNumbers.Values]
            : null;
        long maxLegacyRemoval = 0;
        foreach (FolderTenantEventEvidence item in projection.ProcessedMessages.Values)
        {
            if (string.Equals(item.EventTypeName, nameof(FolderTenantAccessEventKind.UserRemovedFromTenant), StringComparison.Ordinal)
                && (trackedPrincipalSequences is null || !trackedPrincipalSequences.Contains(item.SequenceNumber))
                && item.SequenceNumber > maxLegacyRemoval)
            {
                maxLegacyRemoval = item.SequenceNumber;
            }
        }

        return maxLegacyRemoval;
    }

    private static long GetEffectiveConfigurationKeySequenceNumber(FolderTenantAccessProjection projection, string key)
    {
        if (projection.ConfigurationKeySequenceNumbers.TryGetValue(key, out long sequenceNumber))
        {
            return sequenceNumber;
        }

        return projection.ConfigurationKeys.Contains(key) || projection.RemovedConfigurationKeys.Contains(key)
            ? projection.Watermark
            : 0;
    }

    private static bool IsLifecycleEventType(string eventTypeName)
        => string.Equals(eventTypeName, nameof(FolderTenantAccessEventKind.TenantCreated), StringComparison.Ordinal)
            || string.Equals(eventTypeName, nameof(FolderTenantAccessEventKind.TenantEnabled), StringComparison.Ordinal)
            || string.Equals(eventTypeName, nameof(FolderTenantAccessEventKind.TenantDisabled), StringComparison.Ordinal);

    private bool IsMalformed(FolderTenantAccessEvent @event)
        => string.IsNullOrWhiteSpace(@event.MessageId)
            || @event.SequenceNumber <= 0
            || @event.Timestamp - clock.UtcNow > options.ClockSkewTolerance
            || ((@event.Kind is FolderTenantAccessEventKind.UserAddedToTenant
                or FolderTenantAccessEventKind.UserRemovedFromTenant
                or FolderTenantAccessEventKind.UserRoleChanged)
                && string.IsNullOrWhiteSpace(@event.PrincipalId));

    private static bool IsFoldersConfigurationKey(string key)
        => key.StartsWith("folders.", StringComparison.Ordinal);

    private static FolderTenantEventEvidence CreateEvidence(FolderTenantAccessEvent @event)
        => new(
            @event.MessageId,
            @event.TenantId,
            @event.Kind.ToString(),
            @event.SequenceNumber,
            @event.Timestamp,
            @event.PayloadFingerprint);
}
