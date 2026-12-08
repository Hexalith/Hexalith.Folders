using System.Text.Json.Serialization;

using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.Projections.SemanticIndexing;

public sealed record SemanticIndexingEvidence
{
    public SemanticIndexingEvidence(
        string? publishedEventId = null,
        string? resultFingerprint = null,
        string? pathPolicyClass = null,
        long? byteLength = null,
        string? mediaType = null,
        string? transportEvidenceKind = null,
        long? observedByteLength = null,
        string? actorPrincipalId = null,
        string? authorizationActionToken = null,
        string? indexedText = null,
        IReadOnlyDictionary<string, string>? indexedAttributes = null,
        string? disclosureState = null,
        string? pathCorrelationToken = null)
    {
        if (byteLength < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(byteLength), byteLength, "Content length evidence must not be negative.");
        }

        if (observedByteLength < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(observedByteLength), observedByteLength, "Observed content length evidence must not be negative.");
        }

        // PublishedEventId is the SearchIndexEntryChanged CloudEvent id (= the stable source URI), recorded as the
        // post-publish traceability handle (Story 10.3 design decision (c)). It replaces the former IngestAsync
        // WorkflowId/MemoryUnitId pair; the search-index pub/sub path returns no Memories-side workflow/memory-unit id.
        PublishedEventId = SemanticIndexingBridgeValidation.RequireOptionalValue(publishedEventId, nameof(publishedEventId));
        ResultFingerprint = SemanticIndexingBridgeValidation.RequireOptionalValue(resultFingerprint, nameof(resultFingerprint));
        PathPolicyClass = SemanticIndexingBridgeValidation.RequireOptionalValue(pathPolicyClass, nameof(pathPolicyClass));
        ByteLength = byteLength;
        MediaType = SemanticIndexingBridgeValidation.RequireOptionalValue(mediaType, nameof(mediaType));
        TransportEvidenceKind = SemanticIndexingBridgeValidation.RequireOptionalValue(transportEvidenceKind, nameof(transportEvidenceKind));
        ObservedByteLength = observedByteLength;
        ActorPrincipalId = SemanticIndexingBridgeValidation.RequireOptionalValue(actorPrincipalId, nameof(actorPrincipalId));
        AuthorizationActionToken = SemanticIndexingBridgeValidation.RequireOptionalValue(authorizationActionToken, nameof(authorizationActionToken));

        // IndexedText / IndexedAttributes retain the exact metadata-only curated document that was published on the
        // SearchIndexEntryChanged upsert. The Memories upsert is a destructive full-field overwrite (Story 10.4
        // decision (A)), so the archive soft-delete must re-send the complete document with only folders.status
        // flipped to archived. These are already C9-safe (descriptor-derived text, classification attributes).
        IndexedText = SemanticIndexingBridgeValidation.RequireOptionalValue(indexedText, nameof(indexedText));
        IndexedAttributes = indexedAttributes;
        DisclosureState = SemanticIndexingBridgeValidation.RequireOptionalValue(disclosureState, nameof(disclosureState));
        PathCorrelationToken = SemanticIndexingBridgeValidation.RequireOptionalValue(pathCorrelationToken, nameof(pathCorrelationToken));
    }

    public string? PublishedEventId { get; init; }

    public string? ResultFingerprint { get; init; }

    public string? PathPolicyClass { get; init; }

    public long? ByteLength { get; init; }

    public string? MediaType { get; init; }

    public string? TransportEvidenceKind { get; init; }

    public long? ObservedByteLength { get; init; }

    public string? ActorPrincipalId { get; init; }

    public string? AuthorizationActionToken { get; init; }

    public string? IndexedText { get; init; }

    public IReadOnlyDictionary<string, string>? IndexedAttributes { get; init; }

    /// <summary>
    /// Gets the optional PD8 disclosure classification (for example <c>withheld</c>) when the source
    /// mutation carried a canonical <c>pd8_v1_</c> correlation token.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DisclosureState { get; init; }

    /// <summary>
    /// Gets the optional canonical <c>pd8_v1_</c> path correlation token carried from the durable event.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PathCorrelationToken { get; init; }

    public static SemanticIndexingEvidence FromMutation(WorkspaceFileMutationAccepted accepted)
    {
        ArgumentNullException.ThrowIfNull(accepted);

        bool isWithheld = ConfidentialCorrelationToken.TryParse(
            accepted.PathMetadataDigest,
            out ConfidentialCorrelationToken? pathToken);

        return new SemanticIndexingEvidence(
            pathPolicyClass: accepted.PathPolicyClass,
            byteLength: accepted.ByteLength,
            mediaType: accepted.MediaType,
            transportEvidenceKind: accepted.TransportEvidenceKind,
            observedByteLength: accepted.ObservedByteLength,
            actorPrincipalId: accepted.ActorPrincipalId,
            authorizationActionToken: "mutate_files",
            disclosureState: isWithheld ? ConfidentialDisclosureStateExtensions.WithheldWireValue : null,
            pathCorrelationToken: isWithheld ? pathToken!.Value : null);
    }
}
