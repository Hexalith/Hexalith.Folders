using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Hexalith.Folders.Aggregates.Folder;

namespace Hexalith.Folders.Projections.OperationalStatus;

/// <summary>Canonical metadata evidence independent of dictionary enumeration and JSON round trips.</summary>
internal static class OperationalStatusIntegrity
{
    // Schema 1 and 2 were written across these additive FolderState revisions without a
    // checkpoint version bump. Preserve these exact omissions. Later changes must preserve
    // the historical default serialization or define a separately tested compatibility shape.
    private static readonly string[] _nativeLeaseFields =
    [
        nameof(FolderState.NativeReleasedLeaseFences),
        nameof(FolderState.WorkspaceNativeLease),
        nameof(FolderState.WorkspaceNativeProviderWork),
    ];

    private static readonly string[] _contentFields =
    [
        nameof(FolderState.ContentErasureGrants),
        nameof(FolderState.CommittedContentReferences),
        nameof(FolderState.WorkspaceLockFence),
        nameof(FolderState.ContentPublications),
    ];

    private static readonly JsonSerializerOptions _beforeNativeLease = LegacyStateOptions(_nativeLeaseFields);
    private static readonly JsonSerializerOptions _beforeContent = LegacyStateOptions([.. _nativeLeaseFields, .. _contentFields]);
    private static readonly JsonSerializerOptions _beforeFileIdentity =
        LegacyStateOptions([.. _nativeLeaseFields, .. _contentFields, nameof(FolderState.FileIdentities)]);

    /// <summary>Hashes the source-derived checkpoint, excluding its own integrity field.</summary>
    internal static string Checkpoint(OperationalStatusCheckpoint value) => Checkpoint(value, options: null);

    /// <summary>Verifies current integrity or an exact historical state shape with only defaults in omitted fields.</summary>
    internal static bool MatchesCheckpoint(OperationalStatusCheckpoint value)
    {
        if (value.IntegrityDigest == Checkpoint(value))
        {
            return true;
        }

        FolderState state = value.State;
        if (value.SchemaVersion is not (1 or 2) || state.NativeReleasedLeaseFences is not { Count: 0 }
            || state.WorkspaceNativeLease || state.WorkspaceNativeProviderWork)
        {
            return false;
        }

        if (value.IntegrityDigest == Checkpoint(value, _beforeNativeLease))
        {
            return true;
        }

        if (state.ContentErasureGrants is not { Count: 0 } || state.CommittedContentReferences is not { Count: 0 }
            || state.WorkspaceLockFence != 0 || state.ContentPublications is not { Count: 0 })
        {
            return false;
        }

        return value.IntegrityDigest == Checkpoint(value, _beforeContent)
            || (state.FileIdentities is { Count: 0 } && value.IntegrityDigest == Checkpoint(value, _beforeFileIdentity));
    }

    private static string Checkpoint(OperationalStatusCheckpoint value, JsonSerializerOptions? options) => Digest(new
    {
        value.SchemaVersion,
        value.ManagedTenantId,
        value.FolderId,
        value.Sequence,
        value.SourceDigest,
        value.ObservedAt,
        value.State,
        value.EventDigests,
        value.TaskClosedSequences,
        value.MessageIds,
        value.WorkspaceEvidence,
        value.TaskEvidence,
    }, options);

    /// <summary>Hashes all fields of a materialized source-derived snapshot.</summary>
    internal static string Digest<T>(T value) => Digest(value, options: null);

    private static string Digest<T>(T value, JsonSerializerOptions? options)
    {
        using MemoryStream bytes = new();
        using (Utf8JsonWriter writer = new(bytes))
        {
            Write(writer, JsonSerializer.SerializeToElement(value, options));
        }
        return Convert.ToHexString(SHA256.HashData(bytes.ToArray()));
    }

    private static JsonSerializerOptions LegacyStateOptions(string[] omitted)
    {
        DefaultJsonTypeInfoResolver resolver = new();
        resolver.Modifiers.Add(typeInfo =>
        {
            if (typeInfo.Type != typeof(FolderState))
            {
                return;
            }

            for (int i = typeInfo.Properties.Count - 1; i >= 0; i--)
            {
                if (omitted.Contains(typeInfo.Properties[i].Name, StringComparer.Ordinal))
                {
                    typeInfo.Properties.RemoveAt(i);
                }
            }
        });
        return new JsonSerializerOptions { TypeInfoResolver = resolver };
    }

    private static void Write(Utf8JsonWriter writer, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in value.EnumerateObject().OrderBy(static item => item.Name, StringComparer.Ordinal))
            {
                writer.WritePropertyName(property.Name);
                Write(writer, property.Value);
            }
            writer.WriteEndObject();
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            writer.WriteStartArray();
            foreach (JsonElement item in value.EnumerateArray()) Write(writer, item);
            writer.WriteEndArray();
        }
        else value.WriteTo(writer);
    }
}
