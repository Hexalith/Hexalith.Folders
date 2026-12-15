using System.Collections.Frozen;
using System.Text.Json;

using Hexalith.EventStore.Client.Events;
using Hexalith.EventStore.Client.Subscriptions;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Serialization;
using Hexalith.Folders.Aggregates.Folder;

namespace Hexalith.Folders.Projections.OperationalStatus;

/// <summary>Validates stored delivery and already-upcast SDK replay at their respective trust boundaries.</summary>
public static class OperationalStatusEventReader
{
    private static readonly Type[] Types = typeof(IFolderEvent).Assembly.GetTypes()
        .Where(static type => type.IsClass && !type.IsAbstract && typeof(IFolderEvent).IsAssignableFrom(type)).ToArray();
    private static readonly IReadOnlyDictionary<string, Type> Known = Types.ToDictionary(static type => type.FullName!, StringComparer.Ordinal);
    private static readonly EventPayloadEvolutionRegistry Evolution = new(Types,
        EventPayloadEvolutionRegistry.DiscoverUpcasters(typeof(IFolderEvent).Assembly));

    /// <summary>The closed registry of legacy v1 event types permitted when stored payload version metadata is absent.</summary>
    internal static readonly FrozenSet<string> ClosedMissingVersionTypes = new[]
    {
        typeof(BranchRefPolicyConfigured).FullName!,
        typeof(ExistingRepositoryBindingRequested).FullName!,
        typeof(FolderAccessGranted).FullName!,
        typeof(FolderAccessRevoked).FullName!,
        typeof(FolderArchived).FullName!,
        typeof(FolderCreated).FullName!,
        typeof(FolderWorkspaceLifecycleEventRecorded).FullName!,
        typeof(ProviderOutcomeUnknown).FullName!,
        typeof(RepositoryBindingFailed).FullName!,
        typeof(RepositoryBindingRequested).FullName!,
        typeof(RepositoryBound).FullName!,
        typeof(WorkspaceCommitFailed).FullName!,
        typeof(WorkspaceCommitOutcomeUnknown).FullName!,
        typeof(WorkspaceCommitSucceeded).FullName!,
        typeof(WorkspaceFileMutationAccepted).FullName!,
        typeof(WorkspaceNativeTaskChanged).FullName!,
        typeof(WorkspaceLockAcquired).FullName!,
        typeof(WorkspaceLockReleased).FullName!,
        typeof(WorkspacePreparationRequested).FullName!,
        "Hexalith.Folders.Server.DuplicateWorkspaceLockRejected",
        "Hexalith.Folders.Server.FolderCommandRejected",
        "Hexalith.Folders.Server.WorkspaceTransitionInvalidRejected",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Reads the original subscription bytes through the governed event-evolution registry.</summary>
    public static OperationalStatusEvent ReadStored(EventStoreDomainEventEnvelope source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Domain != "folders" || source.EventContractType is not null)
        {
            throw new InvalidOperationException("Unsupported operational source metadata.");
        }
        return Read(source.EventTypeName, source.PayloadVersion, source.MetadataVersion, source.SerializationFormat,
            source.SequenceNumber, source.MessageId, source.Timestamp, source.CorrelationId, source.Payload, true) with
        {
            Source = new ProjectionEventDto(source.EventTypeName, source.Payload, source.SerializationFormat,
                source.SequenceNumber, source.Timestamp, source.CorrelationId, source.MessageId, source.UserId,
                source.GlobalPosition ?? 0)
            { MetadataVersion = source.MetadataVersion, StoredPayloadVersion = source.PayloadVersion },
        };
    }

    /// <summary>Reads original full-prefix bytes supplied to the legacy protected SDK route.</summary>
    public static OperationalStatusEvent ReadStored(ProjectionEventDto source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Read(source.EventTypeName, source.StoredPayloadVersion, source.MetadataVersion, source.SerializationFormat,
            source.SequenceNumber, source.MessageId, source.Timestamp, source.CorrelationId, source.Payload, true) with
        { Source = source };
    }

    /// <summary>Reads current-semantic payloads that the SDK has already upcast.</summary>
    public static OperationalStatusEvent ReadEffective(ProjectionEventDto source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Read(source.EventTypeName, source.StoredPayloadVersion, source.MetadataVersion, source.SerializationFormat,
            source.SequenceNumber, source.MessageId, source.Timestamp, source.CorrelationId, source.Payload, false) with
        { Source = source, IsAlreadyUpcast = true };
    }

    /// <summary>Applies governed event-evolution upcasters to a stored event DTO without mutating original bytes.</summary>
    internal static ProjectionEventDto Upcast(ProjectionEventDto source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (string.IsNullOrWhiteSpace(source.EventTypeName))
        {
            throw new InvalidOperationException("Invalid operational source metadata.");
        }
        if (source.StoredPayloadVersion is null && !ClosedMissingVersionTypes.Contains(source.EventTypeName))
        {
            throw new InvalidOperationException("Missing operational payload version is not permitted for this event type.");
        }
        if (!Known.ContainsKey(source.EventTypeName))
        {
            return source;
        }
        ResolvedEventPayload effective = Evolution.Read(source.EventTypeName, source.StoredPayloadVersion, source.Payload, source.SequenceNumber);
        return source with { EventTypeName = effective.EventTypeName, Payload = effective.Payload };
    }

    private static OperationalStatusEvent Read(string name, int? version, int? metadata, string format,
        long sequence, string? message, DateTimeOffset timestamp, string correlation, byte[] bytes, bool stored)
    {
        if (string.IsNullOrWhiteSpace(name) || metadata is not null and not 1 || version is < 1 or > 1024 || sequence < 1
            || string.IsNullOrWhiteSpace(message) || string.IsNullOrWhiteSpace(correlation)
            || timestamp == default || bytes is null || bytes.Length == 0
            || !string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Invalid operational source metadata.");
        }
        if (version is null && !ClosedMissingVersionTypes.Contains(name))
        {
            throw new InvalidOperationException("Missing operational payload version is not permitted for this event type.");
        }
        IFolderEvent? value;
        if (Known.TryGetValue(name, out Type? type))
        {
            byte[] effective;
            if (stored)
            {
                effective = Evolution.Read(name, version, bytes, sequence).Payload;
            }
            else
            {
                int storedVersion = version ?? 1;
                if (storedVersion > EventPayloadVersionResolver.GetDeclaredVersion(type))
                {
                    throw new EventPayloadEvolutionException(name, storedVersion, sequence,
                        $"unsupported future version {storedVersion}");
                }
                effective = bytes;
            }
            value = JsonSerializer.Deserialize(effective, type, EventStorePayloadSerialization.Options) as IFolderEvent
                ?? throw new InvalidOperationException("Invalid operational event payload.");
            if (string.IsNullOrWhiteSpace(value.TaskId) || string.IsNullOrWhiteSpace(value.CorrelationId)
                || value.CorrelationId != correlation || value.OccurredAt == default)
            {
                throw new InvalidOperationException("Invalid operational event evidence.");
            }
        }
        else if (name is "Hexalith.Folders.Server.FolderCommandRejected"
            or "Hexalith.Folders.Server.DuplicateWorkspaceLockRejected"
            or "Hexalith.Folders.Server.WorkspaceTransitionInvalidRejected")
        {
            if (version is not null and not 1)
            {
                throw new InvalidOperationException("Unsupported operational rejection version.");
            }
            using JsonDocument json = JsonDocument.Parse(bytes);
            if (json.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException("Invalid operational rejection.");
            }
            JsonElement root = json.RootElement;
            if (!(root.TryGetProperty("Code", out JsonElement code) || root.TryGetProperty("code", out code))
                || code.ValueKind != JsonValueKind.String || !Enum.TryParse<FolderResultCode>(code.GetString(), out FolderResultCode resultCode) || !Enum.IsDefined(resultCode)
                || !FoldersRejectionSource.IsRejectionCode(resultCode)
                || !(root.TryGetProperty("CommandType", out JsonElement command) || root.TryGetProperty("commandType", out command))
                || command.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(command.GetString()))
            {
                throw new InvalidOperationException("Malformed operational rejection metadata.");
            }
            value = null;
        }
        else
        {
            throw new InvalidOperationException("Unknown operational source event.");
        }
        string digest = OperationalStatusKeys.Digest(name, (version ?? 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
            (metadata ?? 1).ToString(System.Globalization.CultureInfo.InvariantCulture), format.ToLowerInvariant(),
            sequence.ToString(System.Globalization.CultureInfo.InvariantCulture), message,
            timestamp.ToString("O", System.Globalization.CultureInfo.InvariantCulture), correlation, Convert.ToBase64String(bytes));
        return new(sequence, message, timestamp, digest, value);
    }
}
