using System.Globalization;

using Dapr;
using Dapr.Client;

using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Observability;
using Hexalith.Folders.Projections.SemanticIndexing;
using Hexalith.Memories.Contracts.V1;

using Microsoft.Extensions.Configuration;

namespace Hexalith.Folders.Workers.SemanticIndexing;

/// <summary>
/// Publishes curated search-index CloudEvents for indexed units to the Memories search index via Dapr pub/sub
/// (component <c>pubsub</c>, topic <c>memories-events</c>). The create/update path publishes
/// <see cref="SearchIndexEntryChanged"/> (Memories upserts by the composite key (<c>TenantId</c>, <c>AggregateId</c>)
/// via <c>HashSetAsync</c>); the removal path publishes <see cref="SearchIndexEntryRemoved"/> (hard delete via
/// <c>KeyDeleteAsync</c>); the archive soft-delete re-publishes the full <see cref="SearchIndexEntryChanged"/> with
/// <c>folders.status = archived</c>. All three are idempotent under at-least-once delivery. This is the search-index
/// path — it deliberately does NOT call <c>MemoriesClient.IngestAsync</c> (the separate experimental RAG
/// memory-ingestion subsystem). It follows the <c>Hexalith.Tenants</c> <c>MemoriesSearchIndexEventPublisher</c>
/// precedent (soft-delete via a status attribute), extended with the Folders hybrid hard-delete for file removals.
/// </summary>
internal sealed class MemoriesSemanticIndexingPort : ISemanticIndexingPort
{
    /// <summary>The configuration key for the shared component that publishes to Memories.</summary>
    internal const string PubSubConfigurationKey = "Folders:Workers:MemoriesPubSubName";

    private readonly DaprClient _daprClient;
    private readonly string _pubSubName;

    public MemoriesSemanticIndexingPort(DaprClient daprClient, IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(daprClient);
        _daprClient = daprClient;
        string? configuredPubSub = configuration?[PubSubConfigurationKey];
        _pubSubName = string.IsNullOrWhiteSpace(configuredPubSub)
            ? FoldersSemanticIndexingDefaults.PubSubName
            : configuredPubSub;
    }

    public async ValueTask<SemanticIndexingResult> IndexFileVersionAsync(
        SemanticIndexingRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        // The CloudEvent id is the stable per-unit source URI; Memories echoes it back verbatim as
        // ScoredResult.SourceUri and it is the post-publish traceability handle (PublishedEventId).
        string cloudEventId = request.Source.ToUriString();
        string text = request.Content.CuratedText;
        Dictionary<string, string> attributes = new(request.Content.CuratedAttributes, StringComparer.Ordinal);

        if (!ValidateEgressIdentifiers(
                request.ManagedTenantId,
                request.OrganizationId,
                request.FolderId,
                request.FileVersionId,
                request.CorrelationId,
                request.TaskId,
                cloudEventId,
                out string idGuardReason))
        {
            return new SemanticIndexingResult(SemanticIndexingStatus.Failed, idGuardReason, retryable: false);
        }

        if (!ValidateMetadataOnlyEgress(text, attributes, out string guardReason))
        {
            return new SemanticIndexingResult(SemanticIndexingStatus.Failed, guardReason, retryable: false);
        }

        SearchIndexEntryChanged entry = new()
        {
            TenantId = FoldersSemanticIndexingDefaults.IndexTenant,
            AggregateId = FileVersionAggregateId(request.ManagedTenantId, request.OrganizationId, request.FolderId, request.FileVersionId),
            Text = text,
            Attributes = attributes,
            CorrelationId = request.CorrelationId,
            CausationId = request.TaskId,
        };

        Dictionary<string, string> metadata = BuildMetadata(cloudEventId, nameof(SearchIndexEntryChanged));

        try
        {
            await _daprClient.PublishEventAsync(
                _pubSubName,
                FoldersSemanticIndexingDefaults.EventsTopicName,
                entry,
                metadata,
                cancellationToken).ConfigureAwait(false);

            // Return the exact published text/attributes so the bridge can persist them as evidence; a later archive
            // soft-delete re-sends this complete document (the Memories upsert is a destructive full-field overwrite).
            return new SemanticIndexingResult(
                SemanticIndexingStatus.Accepted,
                "memories_accepted",
                retryable: false,
                publishedEventId: cloudEventId,
                indexedText: text,
                indexedAttributes: attributes);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            // A timeout not tied to the caller's token is a transient remote outage, not a rejected Folders
            // operation; record it as retryable so the bridge entry stays eligible for re-evaluation.
            return new SemanticIndexingResult(SemanticIndexingStatus.Failed, "memories_publish_error", retryable: true);
        }
        catch (DaprException)
        {
            return new SemanticIndexingResult(SemanticIndexingStatus.Failed, "memories_publish_error", retryable: true);
        }
    }

    public async ValueTask<SemanticIndexingResult> RemoveFileVersionAsync(
        SemanticIndexingRemovalRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!ValidateEgressIdentifiers(
                request.ManagedTenantId,
                request.OrganizationId,
                request.FolderId,
                request.FileVersionId,
                request.CorrelationId,
                request.TaskId,
                request.IndexedEventId,
                out string guardReason))
        {
            return new SemanticIndexingResult(SemanticIndexingStatus.Failed, guardReason, retryable: false);
        }

        // The removal targets exactly the upserted document: AggregateId is reconstructed identically to the upsert
        // and cloudevent.id is the same stable source URI the upsert used (Story 10.4 AC5). Memories KeyDeleteAsync is
        // idempotent (deleting a missing key is a no-op), so re-delivery is harmless.
        SearchIndexEntryRemoved removed = new()
        {
            TenantId = FoldersSemanticIndexingDefaults.IndexTenant,
            AggregateId = FileVersionAggregateId(request.ManagedTenantId, request.OrganizationId, request.FolderId, request.FileVersionId),
            CorrelationId = request.CorrelationId,
            CausationId = request.TaskId,
        };

        Dictionary<string, string> metadata = BuildMetadata(request.IndexedEventId, nameof(SearchIndexEntryRemoved));

        try
        {
            await _daprClient.PublishEventAsync(
                _pubSubName,
                FoldersSemanticIndexingDefaults.EventsTopicName,
                removed,
                metadata,
                cancellationToken).ConfigureAwait(false);

            return new SemanticIndexingResult(
                SemanticIndexingStatus.Accepted,
                "memories_accepted",
                retryable: false,
                publishedEventId: request.IndexedEventId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new SemanticIndexingResult(SemanticIndexingStatus.Failed, "memories_publish_error", retryable: true);
        }
        catch (DaprException)
        {
            return new SemanticIndexingResult(SemanticIndexingStatus.Failed, "memories_publish_error", retryable: true);
        }
    }

    public async ValueTask<SemanticIndexingResult> SoftDeleteFileVersionAsync(
        SemanticIndexingArchiveRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        // Re-send the COMPLETE document (the Memories upsert is a destructive full-field overwrite — decision (A)) with
        // only folders.status flipped to archived, reusing the original text/attributes/cloudevent.id so the soft
        // delete overwrites exactly the upserted document.
        string text = string.IsNullOrWhiteSpace(request.IndexedText)
            ? ArchiveFallbackText(request.FileVersionId)
            : request.IndexedText;
        Dictionary<string, string> attributes = BuildArchivedAttributes(request);

        if (!ValidateEgressIdentifiers(
                request.ManagedTenantId,
                request.OrganizationId,
                request.FolderId,
                request.FileVersionId,
                request.CorrelationId,
                request.TaskId,
                request.IndexedEventId,
                out string idGuardReason))
        {
            return new SemanticIndexingResult(SemanticIndexingStatus.Failed, idGuardReason, retryable: false);
        }

        if (!ValidateMetadataOnlyEgress(text, attributes, out string guardReason))
        {
            return new SemanticIndexingResult(SemanticIndexingStatus.Failed, guardReason, retryable: false);
        }

        SearchIndexEntryChanged entry = new()
        {
            TenantId = FoldersSemanticIndexingDefaults.IndexTenant,
            AggregateId = FileVersionAggregateId(request.ManagedTenantId, request.OrganizationId, request.FolderId, request.FileVersionId),
            Text = text,
            Attributes = attributes,
            CorrelationId = request.CorrelationId,
            CausationId = request.TaskId,
        };

        Dictionary<string, string> metadata = BuildMetadata(request.IndexedEventId, nameof(SearchIndexEntryChanged));

        try
        {
            await _daprClient.PublishEventAsync(
                _pubSubName,
                FoldersSemanticIndexingDefaults.EventsTopicName,
                entry,
                metadata,
                cancellationToken).ConfigureAwait(false);

            return new SemanticIndexingResult(
                SemanticIndexingStatus.Accepted,
                "memories_accepted",
                retryable: false,
                publishedEventId: request.IndexedEventId,
                indexedText: text,
                indexedAttributes: attributes);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new SemanticIndexingResult(SemanticIndexingStatus.Failed, "memories_publish_error", retryable: true);
        }
        catch (DaprException)
        {
            return new SemanticIndexingResult(SemanticIndexingStatus.Failed, "memories_publish_error", retryable: true);
        }
    }

    // Clone the original index-time attributes and overwrite only folders.status -> archived. When the preserved
    // evidence carries no attributes (legacy entries), reconstruct the metadata-safe subset available from identity.
    private static Dictionary<string, string> BuildArchivedAttributes(SemanticIndexingArchiveRequest request)
    {
        Dictionary<string, string> attributes = request.IndexedAttributes is { Count: > 0 }
            ? new Dictionary<string, string>(request.IndexedAttributes, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [FoldersSemanticIndexingAttributes.ManagedTenantIdAttribute] = request.ManagedTenantId,
                [FoldersSemanticIndexingAttributes.OrganizationIdAttribute] = request.OrganizationId,
                [FoldersSemanticIndexingAttributes.FolderIdAttribute] = request.FolderId,
                [FoldersSemanticIndexingAttributes.FileVersionIdAttribute] = request.FileVersionId,
            };

        attributes[FoldersSemanticIndexingDefaults.StatusAttributeKey] = FoldersSemanticIndexingDefaults.StatusArchived;
        return attributes;
    }

    // C9-safe fallback when the index-time text was not preserved (legacy entries): a stable descriptor that leaks no
    // raw path/content. The loss of the original rich searchable text is an accepted, documented archive consequence.
    private static string ArchiveFallbackText(string fileVersionId)
        => string.Create(CultureInfo.InvariantCulture, $"{FoldersSemanticIndexingDefaults.StatusArchived} {fileVersionId}");

    private static bool ValidateEgressIdentifiers(
        string managedTenantId,
        string organizationId,
        string folderId,
        string fileVersionId,
        string correlationId,
        string taskId,
        string cloudEventId,
        out string reasonCode)
    {
        if (string.Equals(managedTenantId.Trim(), "system", StringComparison.OrdinalIgnoreCase)
            || !IsSafeIdentifierSegment(managedTenantId)
            || !IsSafeIdentifierSegment(organizationId)
            || !IsSafeIdentifierSegment(folderId)
            || !IsSafeIdentifierSegment(fileVersionId)
            || !IsSafeIdentifierSegment(correlationId)
            || !IsSafeIdentifierSegment(taskId)
            || !IsSafeSourceEventId(managedTenantId, cloudEventId))
        {
            reasonCode = "confidential_egress_blocked";
            return false;
        }

        reasonCode = string.Empty;
        return true;
    }

    private static bool IsSafeIdentifierSegment(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || ContainsUnsafeEgressContent(value))
        {
            return false;
        }

        foreach (char c in value)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSafeSourceEventId(string managedTenantId, string cloudEventId)
    {
        if (string.IsNullOrWhiteSpace(managedTenantId)
            || string.Equals(managedTenantId.Trim(), "system", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(cloudEventId)
            || cloudEventId.Contains('\\', StringComparison.Ordinal)
            || cloudEventId.Contains('%', StringComparison.Ordinal)
            || cloudEventId.Contains("..", StringComparison.Ordinal)
            || cloudEventId.Contains("git@", StringComparison.OrdinalIgnoreCase)
            || cloudEventId.Contains("-----BEGIN", StringComparison.OrdinalIgnoreCase)
            || cloudEventId.Contains("Bearer ", StringComparison.OrdinalIgnoreCase)
            || FolderAuditSanitizer.ContainsProviderCredential(cloudEventId))
        {
            return false;
        }

        foreach (char c in cloudEventId)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                return false;
            }
        }

        string expectedPrefix = $"folders://{managedTenantId}/";
        if (!cloudEventId.StartsWith(expectedPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        if (!Uri.TryCreate(cloudEventId, UriKind.Absolute, out Uri? uri)
            || !string.Equals(uri.Scheme, "folders", StringComparison.Ordinal)
            || !string.Equals(uri.Authority, managedTenantId, StringComparison.Ordinal)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !uri.IsDefaultPort
            || uri.AbsolutePath.Length <= 1)
        {
            return false;
        }

        string remainder = cloudEventId[expectedPrefix.Length..];
        if (string.IsNullOrEmpty(remainder))
        {
            return false;
        }

        foreach (string segment in remainder.Split('/'))
        {
            if (string.IsNullOrEmpty(segment)
                || string.Equals(segment, ".", StringComparison.Ordinal)
                || string.Equals(segment, "..", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ValidateMetadataOnlyEgress(
        string text,
        IReadOnlyDictionary<string, string> attributes,
        out string reasonCode)
    {
        if (ContainsUnsafeEgressContent(text))
        {
            reasonCode = "confidential_egress_blocked";
            return false;
        }

        foreach ((string key, string value) in attributes)
        {
            if (string.IsNullOrWhiteSpace(key) || value is null)
            {
                reasonCode = "confidential_egress_blocked";
                return false;
            }

            if (string.Equals(key, FoldersSemanticIndexingAttributes.PathCorrelationTokenAttribute, StringComparison.Ordinal)
                && !ConfidentialCorrelationToken.TryParse(value, out _))
            {
                reasonCode = "confidential_egress_blocked";
                return false;
            }

            if (ContainsUnsafeEgressContent(value))
            {
                reasonCode = "confidential_egress_blocked";
                return false;
            }
        }

        reasonCode = string.Empty;
        return true;
    }

    private static bool ContainsUnsafeEgressContent(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (value.Contains('/', StringComparison.Ordinal)
            || value.Contains('\\', StringComparison.Ordinal)
            || value.Contains("..", StringComparison.Ordinal)
            || value.Contains("://", StringComparison.Ordinal)
            || value.Contains("git@", StringComparison.OrdinalIgnoreCase)
            || value.Contains("-----BEGIN", StringComparison.OrdinalIgnoreCase)
            || value.Contains("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return FolderAuditSanitizer.ContainsProviderCredential(value);
    }

    private static Dictionary<string, string> BuildMetadata(string cloudEventId, string cloudEventType)
        => new(StringComparer.Ordinal)
        {
            ["cloudevent.id"] = cloudEventId,
            ["cloudevent.type"] = cloudEventType,
            ["cloudevent.source"] = FoldersSemanticIndexingDefaults.CloudEventsSource,
        };

    // The per-file-version upsert key for the shared `folders-index` tenant. Memories replaces the search-index
    // entry by the composite (TenantId, AggregateId), so this MUST be unique per indexed file version — a
    // folder-level key would collapse every file version in a folder onto one entry (within-folder data loss).
    // The '/' delimiter is intentional: it is excluded from SemanticIndexingBridgeValidation segment ids (which do
    // permit ':'), so no combination of segment values can forge a colliding AggregateId across managed tenants in
    // the shared index. Reconstructed identically for upsert, hard delete, and archive so all three target the same
    // document under the composite key (Story 10.4 AC5).
    private static string FileVersionAggregateId(
        string managedTenantId,
        string organizationId,
        string folderId,
        string fileVersionId)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"{managedTenantId}/{organizationId}/{folderId}/{fileVersionId}");
}
