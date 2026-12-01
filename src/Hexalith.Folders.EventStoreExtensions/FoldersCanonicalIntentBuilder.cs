using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.EventStore.DomainService;

namespace Hexalith.Folders.EventStore;

/// <summary>
/// Builds Contract Spine canonical intent from a trusted command payload.
/// </summary>
internal static class FoldersCanonicalIntentBuilder
{
    public const string AdapterId = "hexalith-folders";

    public const string PolicyVersion = "folders-contract-spine-v2";

    public const int DescriptorVersion = 1;

    private static readonly IReadOnlySet<string> CanonicalSetArrayPaths = new HashSet<string>(StringComparer.Ordinal)
    {
        "allowedRefPatterns",
        "protectedRefPatterns",
        "branchRefPolicy.allowedRefPatterns",
        "branchRefPolicy.protectedRefPatterns",
        "auditMetadataKeys",
    };

    // Domain payload fields are the semantic authority. In particular, file transport
    // evidence can differ between retries of the same file mutation.
    private static readonly IReadOnlySet<string> SemanticPayloadPaths = new HashSet<string>(StringComparer.Ordinal)
    {
        "requestSchemaVersion", "archiveReasonCode", "folderId", "parentFolderId",
        "folderMetadata.displayName", "folderMetadata.metadataClass",
        "operations.principalKind", "operations.principalId", "operations.action",
        "providerBindingRef", "providerFamilyRef", "capabilityProfileRef",
        "nonSecretCredentialReference", "repositoryBindingId", "repositoryProfileRef",
        "externalRepositoryRef",
        "policyRef", "defaultRef", "allowedRefPatterns", "protectedRefPatterns",
        "branchRefPolicy.requestSchemaVersion", "branchRefPolicy.repositoryBindingId",
        "branchRefPolicy.policyRef", "branchRefPolicy.defaultRef",
        "branchRefPolicy.allowedRefPatterns", "branchRefPolicy.protectedRefPatterns",
        "workspaceId", "branchRefPolicyRef", "workspacePolicyRef", "taskId",
        "lockIntent", "requestedLeaseSeconds", "lockId", "lockOwnershipProof",
        "releaseReasonCode", "operationId", "fileOperationKind",
        "pathMetadata.normalizedPath", "pathMetadata.displayName",
        "pathMetadata.pathPolicyClass", "pathMetadata.unicodeNormalization",
        "contentHashReference", "byteLength", "mediaType", "branchRefTarget",
        "changedPathMetadataDigest", "authorMetadataReference",
        "commitMessageClassification", "auditMetadataKeys",
        "ownerFileId", "expectedFileVersion", "expectedLockFence", "items",
        "receiptId", "assignedTaskId", "expectedGeneration",
    };

    public static IdempotencyCanonicalIntent Create(
        IdempotencyIntentCommand command,
        IReadOnlyDictionary<string, string?> semanticFields,
        string? delegatedTaskScope = null,
        string? credentialScope = null,
        JsonElement? canonicalGuardRoot = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(semanticFields);

        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            foreach (KeyValuePair<string, string?> pair in semanticFields.OrderBy(static field => field.Key, StringComparer.Ordinal))
            {
                writer.WritePropertyName(pair.Key);
                if (pair.Value is null)
                {
                    writer.WriteNullValue();
                }
                else
                {
                    writer.WriteStringValue(pair.Value);
                }
            }

            writer.WriteEndObject();
        }

        return new IdempotencyCanonicalIntent(
            $"{command.Tenant}/{command.Domain}/{command.AggregateId}",
            stream.ToArray(),
            SemanticOptions: canonicalGuardRoot is { } guardRoot
                ? CanonicalPayloadGuard(guardRoot)
                : CanonicalPayloadGuard(command),
            PolicyVersion,
            delegatedTaskScope,
            credentialScope);
    }

    /// <summary>Returns whether the JSON root omits <c>requestSchemaVersion</c> (decorated v2 shape).</summary>
    public static bool IsDecoratedV2Payload(JsonElement root)
        => root.ValueKind == JsonValueKind.Object
            && !root.TryGetProperty("requestSchemaVersion", out _);

    /// <summary>
    /// Verifies that an optional or required <c>folderId</c> property, when present, matches
    /// <paramref name="expectedAggregateId"/>.
    /// </summary>
    public static void VerifyMatchingFolderIdIfPresent(JsonElement root, string expectedAggregateId)
    {
        if (!root.TryGetProperty("folderId", out JsonElement folderIdElement))
        {
            return;
        }

        if (folderIdElement.ValueKind != JsonValueKind.String
            || !string.Equals(folderIdElement.GetString(), expectedAggregateId, StringComparison.Ordinal))
        {
            throw new JsonException("Payload folderId must match the command aggregate identifier.");
        }
    }

    /// <summary>
    /// Verifies that a required <c>folderId</c> property is present and matches
    /// <paramref name="expectedAggregateId"/>.
    /// </summary>
    public static void VerifyRequiredMatchingFolderId(JsonElement root, string expectedAggregateId)
    {
        if (!root.TryGetProperty("folderId", out JsonElement folderIdElement)
            || folderIdElement.ValueKind != JsonValueKind.String
            || !string.Equals(folderIdElement.GetString(), expectedAggregateId, StringComparison.Ordinal))
        {
            throw new JsonException("Payload folderId must be present and match the command aggregate identifier.");
        }
    }

    /// <summary>
    /// Normalizes a decorated v2 JSON object into its canonical v1-equivalent semantic document for
    /// deterministic <c>semantic_payload_sha256</c> hashing, excluding transport/key noise.
    /// </summary>
    public static JsonDocument BuildNormalizedV2Guard(
        JsonElement root,
        string expectedAggregateId,
        bool stripFolderId,
        bool includeNestedBranchPolicySchemaVersion = false,
        bool promoteRepositoryBindingIdFromBranchPolicy = false)
    {
        if (stripFolderId && root.TryGetProperty("idempotencyKey", out _))
        {
            VerifyRequiredMatchingFolderId(root, expectedAggregateId);
        }
        else
        {
            VerifyMatchingFolderIdIfPresent(root, expectedAggregateId);
        }

        if (promoteRepositoryBindingIdFromBranchPolicy && root.TryGetProperty("repositoryBindingId", out _))
        {
            throw new JsonException("Decorated payload must not include a root repositoryBindingId when promoted from branchRefPolicy.");
        }

        JsonObject normalized = JsonNode.Parse(root.GetRawText())?.AsObject()
            ?? throw new JsonException("Canonical intent requires an object payload.");
        _ = normalized.Remove("idempotencyKey");
        if (stripFolderId)
        {
            _ = normalized.Remove("folderId");
        }

        normalized["requestSchemaVersion"] = "v1";

        if (normalized["branchRefPolicy"] is JsonObject branchRefPolicy)
        {
            if (includeNestedBranchPolicySchemaVersion && !branchRefPolicy.ContainsKey("requestSchemaVersion"))
            {
                branchRefPolicy["requestSchemaVersion"] = "v1";
            }

            if (promoteRepositoryBindingIdFromBranchPolicy
                && branchRefPolicy["repositoryBindingId"] is JsonValue bindingValue
                && bindingValue.TryGetValue(out string? bindingId)
                && !string.IsNullOrWhiteSpace(bindingId))
            {
                normalized["repositoryBindingId"] = bindingId;
            }
        }

        return JsonDocument.Parse(normalized.ToJsonString());
    }

    public static JsonDocument ParsePayload(IdempotencyIntentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        JsonDocument document = JsonDocument.Parse(command.Payload);
        try
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException("Canonical intent requires an object payload.");
            }

            ValidateUniqueProperties(document.RootElement);
            return document;
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    public static string? ReadString(JsonElement root, params string[] path)
    {
        JsonElement current = root;
        foreach (string segment in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current))
            {
                return null;
            }
        }

        return current.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False
            ? current.ToString()
            : current.ValueKind == JsonValueKind.Null
                ? null
                : current.GetRawText();
    }

    public static string? ReadTaskScope(IdempotencyIntentCommand command, JsonElement root)
    {
        if (!root.TryGetProperty("taskId", out JsonElement task)
            || task.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(task.GetString()))
        {
            throw new JsonException("Canonical intent requires a payload task scope.");
        }

        string fromPayload = task.GetString()!;
        if (command.Extensions is not null
            && command.Extensions.TryGetValue("taskId", out string? fromExtension)
            && !string.Equals(fromPayload, fromExtension, StringComparison.Ordinal))
        {
            throw new JsonException("Envelope task scope differs from the command payload.");
        }

        return fromPayload;
    }

    /// <summary>Validates the fixed server credential scope without accepting a caller-selected scope.</summary>
    /// <param name="root">The parsed command payload root object.</param>
    /// <param name="allowExplicitFixedValue">
    /// Whether an exact-case <c>credentialScopeClass</c> property carrying the fixed server policy value
    /// (<c>"provider_binding"</c>) is permitted in the payload. Commands whose downstream payload contract does not
    /// declare <c>credentialScopeClass</c> must pass <see langword="false"/> so rejected payloads cannot consume an
    /// idempotency key or collide with valid commands.
    /// </param>
    /// <returns>The fixed server credential scope (<c>"provider_binding"</c>).</returns>
    public static string ReadCredentialScope(JsonElement root, bool allowExplicitFixedValue = true)
    {
        const string scope = "provider_binding";
        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (!string.Equals(property.Name, "credentialScopeClass", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!allowExplicitFixedValue
                || !string.Equals(property.Name, "credentialScopeClass", StringComparison.Ordinal)
                || property.Value.ValueKind != JsonValueKind.String
                || !string.Equals(property.Value.GetString(), scope, StringComparison.Ordinal))
            {
                throw new JsonException("Canonical intent does not accept a caller-selected credential scope.");
            }
        }

        return scope;
    }

    /// <summary>Rejects any case-insensitive <c>credentialScopeClass</c> property on a nested payload object.</summary>
    /// <param name="element">The nested JSON object to inspect.</param>
    public static void RejectCredentialScopeProperty(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, "credentialScopeClass", StringComparison.OrdinalIgnoreCase))
            {
                throw new JsonException("Canonical intent does not accept a caller-selected credential scope.");
            }
        }
    }

    public static string? ReadCanonicalObject(JsonElement root, params string[] path)
    {
        JsonElement current = root;
        foreach (string segment in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current))
            {
                return null;
            }
        }

        if (current.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
        {
            return current.ToString();
        }

        if (current.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = false }))
        {
            WriteCanonicalValue(writer, current);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static string? ReadCanonicalArray(JsonElement root, params string[] path)
    {
        JsonElement current = root;
        foreach (string segment in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current))
            {
                return null;
            }
        }

        if (current.ValueKind != JsonValueKind.Array)
        {
            return current.ValueKind == JsonValueKind.Null ? null : current.GetRawText();
        }

        List<string> values = [];
        foreach (JsonElement item in current.EnumerateArray())
        {
            using MemoryStream stream = new();
            using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = false }))
            {
                WriteCanonicalValue(writer, item);
            }

            values.Add(Encoding.UTF8.GetString(stream.ToArray()));
        }

        values.Sort(StringComparer.Ordinal);
        return $"[{string.Join(',', values)}]";
    }

    private static void WriteCanonicalValue(Utf8JsonWriter writer, JsonElement element)
        => WriteCanonicalValue(writer, element, sortArrays: false, path: string.Empty);

    private static void WriteCanonicalValue(Utf8JsonWriter writer, JsonElement element, bool sortArrays, string path)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (JsonProperty property in element.EnumerateObject().OrderBy(static item => item.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonicalValue(
                        writer,
                        property.Value,
                        sortArrays,
                        path.Length == 0 ? property.Name : $"{path}.{property.Name}");
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                if (sortArrays && CanonicalSetArrayPaths.Contains(path))
                {
                    List<string> items = [];
                    foreach (JsonElement item in element.EnumerateArray())
                    {
                        using MemoryStream itemStream = new();
                        using (Utf8JsonWriter itemWriter = new(itemStream))
                        {
                            WriteCanonicalValue(itemWriter, item, sortArrays: true, path: path);
                        }

                        items.Add(Encoding.UTF8.GetString(itemStream.ToArray()));
                    }

                    foreach (string item in items.Order(StringComparer.Ordinal))
                    {
                        writer.WriteRawValue(item, skipInputValidation: false);
                    }
                }
                else
                {
                    foreach (JsonElement item in element.EnumerateArray())
                    {
                        WriteCanonicalValue(writer, item, sortArrays, path);
                    }
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(element.GetString());
                break;
            case JsonValueKind.Number:
                if (element.TryGetInt64(out long integer))
                {
                    writer.WriteNumberValue(integer);
                }
                else if (element.TryGetDecimal(out decimal precise))
                {
                    writer.WriteNumberValue(precise);
                }
                else
                {
                    throw new JsonException("Canonical intent contains an unsupported numeric value.");
                }

                break;
            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;
            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;
            case JsonValueKind.Null:
                writer.WriteNullValue();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static IReadOnlyDictionary<string, string> CanonicalPayloadGuard(IdempotencyIntentCommand command)
    {
        using JsonDocument document = ParsePayload(command);
        return CanonicalPayloadGuard(document.RootElement);
    }

    private static IReadOnlyDictionary<string, string> CanonicalPayloadGuard(JsonElement root)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            WriteSemanticValue(writer, root, path: string.Empty);
        }

        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["semantic_payload_sha256"] = Convert.ToHexStringLower(SHA256.HashData(stream.ToArray())),
        };
    }

    private static void WriteSemanticValue(Utf8JsonWriter writer, JsonElement element, string path)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in element.EnumerateObject().OrderBy(static item => item.Name, StringComparer.Ordinal))
            {
                string childPath = path.Length == 0 ? property.Name : $"{path}.{property.Name}";
                string semanticPath = childPath.StartsWith("items.", StringComparison.Ordinal) ? childPath[6..] : childPath;
                if (!SemanticPayloadPaths.Contains(semanticPath)
                    && !SemanticPayloadPaths.Any(allowed => allowed.StartsWith($"{semanticPath}.", StringComparison.Ordinal)))
                {
                    continue;
                }

                writer.WritePropertyName(property.Name);
                WriteSemanticValue(writer, property.Value, childPath);
            }

            writer.WriteEndObject();
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            writer.WriteStartArray();
            if (CanonicalSetArrayPaths.Contains(path))
            {
                List<string> items = [];
                foreach (JsonElement item in element.EnumerateArray())
                {
                    using MemoryStream itemStream = new();
                    using (Utf8JsonWriter itemWriter = new(itemStream))
                    {
                        WriteSemanticValue(itemWriter, item, path);
                    }

                    items.Add(Encoding.UTF8.GetString(itemStream.ToArray()));
                }

                foreach (string item in items.Order(StringComparer.Ordinal))
                {
                    writer.WriteRawValue(item, skipInputValidation: false);
                }
            }
            else
            {
                foreach (JsonElement item in element.EnumerateArray())
                {
                    WriteSemanticValue(writer, item, path);
                }
            }

            writer.WriteEndArray();
        }
        else
        {
            WriteCanonicalValue(writer, element);
        }
    }

    private static void ValidateUniqueProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new JsonException("Canonical intent contains duplicate JSON properties.");
                }

                ValidateUniqueProperties(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                ValidateUniqueProperties(item);
            }
        }
    }
}
