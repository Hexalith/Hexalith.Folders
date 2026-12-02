using System.Text.Json;

using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Projections.FolderList;
using Hexalith.Folders.Tests.Aggregates.Folder;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Projections.FolderList;

public sealed class FolderListMetadataProjectionTests
{
    private static readonly DateTimeOffset OccurredAt = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public void FolderCreatedShouldProjectParentFolderIdAndMetadataClassWhenSupplied()
    {
        FolderCreated created = Created(
            parentFolderId: "parent-folder-a",
            metadataClass: "tenant_sensitive");

        FolderListProjection projection = FolderListProjection.Empty.Apply(
            [new FolderProjectionEnvelope("tenant-a", 1, created)]);

        FolderListItem item = projection.Get("tenant-a", "folder-a").ShouldNotBeNull();
        item.ParentFolderId.ShouldBe("parent-folder-a");
        item.MetadataClass.ShouldBe("tenant_sensitive");
    }

    [Fact]
    public void FolderCreatedShouldLeaveParentFolderIdAndMetadataClassNullWhenAbsent()
    {
        FolderListProjection projection = FolderListProjection.Empty.Apply(
            [new FolderProjectionEnvelope("tenant-a", 1, Created())]);

        FolderListItem item = projection.Get("tenant-a", "folder-a").ShouldNotBeNull();
        item.ParentFolderId.ShouldBeNull();
        item.MetadataClass.ShouldBeNull();

        string webJson = JsonSerializer.Serialize(item, WebJsonOptions);
        webJson.ShouldNotContain("parentFolderId", Case.Insensitive);
        webJson.ShouldNotContain("metadataClass", Case.Insensitive);

        string defaultJson = JsonSerializer.Serialize(item);
        defaultJson.ShouldNotContain("ParentFolderId", Case.Insensitive);
        defaultJson.ShouldNotContain("MetadataClass", Case.Insensitive);
    }

    [Fact]
    public void RepositoryBindingRequestedShouldProjectMetadataClassWhenSuppliedAndPreserveParentFolderId()
    {
        FolderProjectionEnvelope[] envelopes =
        [
            new("tenant-a", 1, Created(parentFolderId: "parent-folder-a", metadataClass: null)),
            new("tenant-a", 2, Requested(metadataClass: "public_metadata")),
        ];

        FolderListItem forward = FolderListProjection.Empty.Apply(envelopes).Get("tenant-a", "folder-a").ShouldNotBeNull();
        FolderListItem reversed = FolderListProjection.Empty.Apply(envelopes.Reverse()).Get("tenant-a", "folder-a").ShouldNotBeNull();

        forward.ParentFolderId.ShouldBe("parent-folder-a");
        forward.MetadataClass.ShouldBe("public_metadata");
        forward.RepositoryBindingState.ShouldBe(FolderRepositoryBindingState.BindingRequested);
        reversed.ParentFolderId.ShouldBe(forward.ParentFolderId);
        reversed.MetadataClass.ShouldBe(forward.MetadataClass);
    }

    [Fact]
    public void RepositoryBindingRequestedShouldOverridePriorMetadataClassWhenSuppliedAndPreserveParentFolderId()
    {
        FolderProjectionEnvelope[] envelopes =
        [
            new("tenant-a", 1, Created(parentFolderId: "parent-folder-a", metadataClass: "tenant_sensitive")),
            new("tenant-a", 2, Requested(metadataClass: "public_metadata")),
        ];

        FolderListItem forward = FolderListProjection.Empty.Apply(envelopes).Get("tenant-a", "folder-a").ShouldNotBeNull();
        FolderListItem reversed = FolderListProjection.Empty.Apply(envelopes.Reverse()).Get("tenant-a", "folder-a").ShouldNotBeNull();

        forward.ParentFolderId.ShouldBe("parent-folder-a");
        forward.MetadataClass.ShouldBe("public_metadata");
        reversed.ParentFolderId.ShouldBe(forward.ParentFolderId);
        reversed.MetadataClass.ShouldBe(forward.MetadataClass);
    }

    [Fact]
    public void RepositoryBindingRequestedShouldPreservePriorMetadataClassAndParentFolderIdWhenNull()
    {
        FolderProjectionEnvelope[] envelopes =
        [
            new("tenant-a", 1, Created(parentFolderId: "parent-folder-a", metadataClass: "tenant_sensitive")),
            new("tenant-a", 2, Requested(metadataClass: null)),
        ];

        FolderListItem forward = FolderListProjection.Empty.Apply(envelopes).Get("tenant-a", "folder-a").ShouldNotBeNull();
        FolderListItem reversed = FolderListProjection.Empty.Apply(envelopes.Reverse()).Get("tenant-a", "folder-a").ShouldNotBeNull();

        forward.ParentFolderId.ShouldBe("parent-folder-a");
        forward.MetadataClass.ShouldBe("tenant_sensitive");
        reversed.ParentFolderId.ShouldBe(forward.ParentFolderId);
        reversed.MetadataClass.ShouldBe(forward.MetadataClass);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void RepositoryBindingRequestedShouldPreservePriorMetadataClassWhenBlankOrWhitespace(string blankMetadataClass)
    {
        FolderProjectionEnvelope[] envelopes =
        [
            new("tenant-a", 1, Created(parentFolderId: "parent-folder-a", metadataClass: "tenant_sensitive")),
            new("tenant-a", 2, Requested(metadataClass: blankMetadataClass)),
        ];

        FolderListItem forward = FolderListProjection.Empty.Apply(envelopes).Get("tenant-a", "folder-a").ShouldNotBeNull();
        FolderListItem reversed = FolderListProjection.Empty.Apply(envelopes.Reverse()).Get("tenant-a", "folder-a").ShouldNotBeNull();

        forward.ParentFolderId.ShouldBe("parent-folder-a");
        forward.MetadataClass.ShouldBe("tenant_sensitive");
        reversed.ParentFolderId.ShouldBe(forward.ParentFolderId);
        reversed.MetadataClass.ShouldBe(forward.MetadataClass);

        FolderListItem createdWithWhitespace = FolderListProjection.Empty
            .Apply([new FolderProjectionEnvelope("tenant-a", 1, Created(parentFolderId: "parent-folder-a", metadataClass: blankMetadataClass))])
            .Get("tenant-a", "folder-a")
            .ShouldNotBeNull();
        createdWithWhitespace.MetadataClass.ShouldBeNull();
    }

    [Fact]
    public void SubsequentLifecycleAndBindingEventsShouldPreserveParentFolderIdAndMetadataClassDeterministically()
    {
        FolderProjectionEnvelope[] boundAndArchived =
        [
            new("tenant-a", 1, Created(parentFolderId: "parent-folder-a", metadataClass: "tenant_sensitive")),
            new("tenant-a", 2, Requested(metadataClass: "public_metadata")),
            new("tenant-a", 3, Bound()),
            new("tenant-a", 4, Archived()),
        ];

        FolderListItem forwardBoundArchived = FolderListProjection.Empty.Apply(boundAndArchived)
            .Get("tenant-a", "folder-a")
            .ShouldNotBeNull();
        FolderListItem reversedBoundArchived = FolderListProjection.Empty.Apply(boundAndArchived.Reverse())
            .Get("tenant-a", "folder-a")
            .ShouldNotBeNull();

        forwardBoundArchived.ParentFolderId.ShouldBe("parent-folder-a");
        forwardBoundArchived.MetadataClass.ShouldBe("public_metadata");
        forwardBoundArchived.RepositoryBindingState.ShouldBe(FolderRepositoryBindingState.Bound);
        forwardBoundArchived.LifecycleState.ShouldBe(FolderLifecycleState.Archived);
        forwardBoundArchived.Tags.ShouldBe(reversedBoundArchived.Tags);
        (forwardBoundArchived with { Tags = [] }).ShouldBe(reversedBoundArchived with { Tags = [] });

        FolderProjectionEnvelope[] existingReplayedFailedUnknown =
        [
            new("tenant-a", 1, Created(parentFolderId: "parent-folder-b", metadataClass: "tenant_sensitive")),
            new("tenant-a", 2, ExistingRequested()),
            new("tenant-a", 3, Replayed()),
            new("tenant-a", 4, Failed()),
            new("tenant-a", 5, Unknown(reconciliationRequired: false)),
            new("tenant-a", 6, Unknown(reconciliationRequired: true)),
        ];

        FolderListItem forwardOther = FolderListProjection.Empty.Apply(existingReplayedFailedUnknown)
            .Get("tenant-a", "folder-a")
            .ShouldNotBeNull();
        FolderListItem reversedOther = FolderListProjection.Empty.Apply(existingReplayedFailedUnknown.Reverse())
            .Get("tenant-a", "folder-a")
            .ShouldNotBeNull();

        forwardOther.ParentFolderId.ShouldBe("parent-folder-b");
        forwardOther.MetadataClass.ShouldBe("tenant_sensitive");
        forwardOther.RepositoryBindingState.ShouldBe(FolderRepositoryBindingState.ReconciliationRequired);
        forwardOther.Tags.ShouldBe(reversedOther.Tags);
        (forwardOther with { Tags = [] }).ShouldBe(reversedOther with { Tags = [] });
    }

    [Fact]
    public void AggregateAndFolderListProjectionShouldAgreeOnParentFolderIdAndMetadataClass()
    {
        FolderStreamName streamName = FolderStreamName.Create("tenant-a", "folder-a");
        CreateFolder createCommand = FolderCommandFactory.Create() with
        {
            ParentFolderId = "parent-folder-a",
            MetadataClass = "tenant_sensitive",
        };
        FolderResult createResult = FolderAggregate.Handle(FolderState.Empty, createCommand, OccurredAt);
        createResult.Code.ShouldBe(FolderResultCode.Created);

        FolderState createdState = FolderState.Empty.Apply(createResult.Events, streamName);
        CreateRepositoryBackedFolder bindCommand = FolderCommandFactory.CreateRepositoryBackedFolder() with
        {
            MetadataClass = "public_metadata",
        };
        FolderResult bindResult = FolderAggregate.Handle(createdState, bindCommand, OccurredAt.AddMinutes(1));
        bindResult.Code.ShouldBe(FolderResultCode.Accepted);

        FolderState finalState = createdState.Apply(bindResult.Events, streamName);
        FolderListProjection projection = FolderListProjection.Empty.Apply(
            [
                new FolderProjectionEnvelope("tenant-a", 1, createResult.Events.Single()),
                new FolderProjectionEnvelope("tenant-a", 2, bindResult.Events.Single()),
            ]);

        FolderListItem item = projection.Get("tenant-a", "folder-a").ShouldNotBeNull();
        item.ParentFolderId.ShouldBe(finalState.ParentFolderId);
        item.MetadataClass.ShouldBe(finalState.MetadataClass);
        item.ParentFolderId.ShouldBe("parent-folder-a");
        item.MetadataClass.ShouldBe("public_metadata");
    }

    [Fact]
    public void FolderListItemJsonSerializationShouldRoundTripMetadataAndDeserializeLegacyPayloads()
    {
        FolderListItem populated = FolderListProjection.Empty.Apply(
            [
                new FolderProjectionEnvelope(
                    "tenant-a",
                    1,
                    Created(parentFolderId: "parent-folder-a", metadataClass: "tenant_sensitive")),
            ])
            .Get("tenant-a", "folder-a")
            .ShouldNotBeNull();

        string serialized = JsonSerializer.Serialize(populated, WebJsonOptions);
        serialized.ShouldContain("\"parentFolderId\":\"parent-folder-a\"");
        serialized.ShouldContain("\"metadataClass\":\"tenant_sensitive\"");

        FolderListItem roundTripped = JsonSerializer.Deserialize<FolderListItem>(serialized, WebJsonOptions)
            .ShouldNotBeNull();
        roundTripped.ParentFolderId.ShouldBe("parent-folder-a");
        roundTripped.MetadataClass.ShouldBe("tenant_sensitive");
        roundTripped.Tags.ShouldBe(populated.Tags);
        (roundTripped with { Tags = [] }).ShouldBe(populated with { Tags = [] });

        const string legacyJson = """
            {
              "managedTenantId": "tenant-a",
              "organizationId": "organization-a",
              "folderId": "folder-a",
              "displayName": "Folder A",
              "description": "safe description",
              "pathLabel": "folder-a",
              "tags": ["alpha"],
              "lifecycleState": 0,
              "repositoryBindingState": 0,
              "repositoryBindingId": null,
              "providerBindingRef": null,
              "repositoryProfileRef": null,
              "externalRepositoryRefFingerprint": null,
              "branchRefPolicyRef": null,
              "repositoryBindingFailureCategory": null,
              "repositoryBindingOutcomeCategory": null,
              "repositoryBindingUpdatedAt": null,
              "archiveReasonCode": null,
              "archiveActorPrincipalId": null,
              "archiveCorrelationId": null,
              "archiveTaskId": null,
              "archiveIdempotencyKey": null,
              "archivedAt": null,
              "sequence": 1
            }
            """;

        FolderListItem legacy = JsonSerializer.Deserialize<FolderListItem>(legacyJson, WebJsonOptions)
            .ShouldNotBeNull();
        legacy.FolderId.ShouldBe("folder-a");
        legacy.ParentFolderId.ShouldBeNull();
        legacy.MetadataClass.ShouldBeNull();
        legacy.Sequence.ShouldBe(1);
    }

    private static FolderCreated Created(
        string? parentFolderId = null,
        string? metadataClass = null)
        => new(
            "tenant-a",
            "organization-a",
            "folder-a",
            "Folder A",
            "safe description",
            "folder-a",
            ["alpha"],
            FolderLifecycleState.Active,
            FolderRepositoryBindingState.Unbound,
            "principal-a",
            "correlation-a",
            "task-a",
            "idempotency-create-a",
            "fingerprint-create-a",
            OccurredAt)
        {
            ParentFolderId = parentFolderId,
            MetadataClass = metadataClass,
        };

    private static RepositoryBindingRequested Requested(string? metadataClass = null)
        => new(
            "tenant-a",
            "organization-a",
            "folder-a",
            "repository-binding-a",
            "provider-binding-a",
            "repository-profile-a",
            "branch-ref-policy-a",
            "principal-a",
            "correlation-bind-a",
            "task-bind-a",
            "idempotency-bind-a",
            "fingerprint-bind-a",
            OccurredAt.AddMinutes(1))
        {
            MetadataClass = metadataClass,
        };

    private static ExistingRepositoryBindingRequested ExistingRequested()
        => new(
            "tenant-a",
            "organization-a",
            "folder-a",
            "repository-binding-a",
            "provider-binding-a",
            "external-ref-fingerprint-a",
            "branch-ref-policy-a",
            "principal-a",
            "correlation-existing-a",
            "task-existing-a",
            "idempotency-existing-a",
            "fingerprint-existing-a",
            OccurredAt.AddMinutes(1));

    private static RepositoryBound Bound()
        => new(
            "tenant-a",
            "organization-a",
            "folder-a",
            "repository-binding-a",
            "provider-binding-a",
            "correlation-bound-a",
            "task-bound-a",
            "idempotency-bound-a",
            "fingerprint-bound-a",
            OccurredAt.AddMinutes(2));

    private static RepositoryBindingReplayed Replayed()
        => RepositoryBindingReplayed.Create(
            "tenant-a",
            "organization-a",
            "folder-a",
            "repository-binding-a",
            "provider-binding-a",
            "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            "01JBQ8Z4R7WYVX2K5N9M3T6P0A",
            "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
            "correlation-replayed-a",
            "task-replayed-a",
            "idempotency-replayed-a",
            "fingerprint-replayed-a",
            OccurredAt.AddMinutes(2));

    private static RepositoryBindingFailed Failed()
        => new(
            "tenant-a",
            "organization-a",
            "folder-a",
            "repository-binding-a",
            "provider-binding-a",
            "provider_permission_insufficient",
            "correlation-failed-a",
            "task-failed-a",
            "idempotency-failed-a",
            "fingerprint-failed-a",
            OccurredAt.AddMinutes(3));

    private static ProviderOutcomeUnknown Unknown(bool reconciliationRequired)
        => new(
            "tenant-a",
            "organization-a",
            "folder-a",
            "repository-binding-a",
            "provider-binding-a",
            reconciliationRequired,
            reconciliationRequired ? "reconciliation_required" : "unknown_provider_outcome",
            "correlation-unknown-a",
            "task-unknown-a",
            reconciliationRequired ? "idempotency-unknown-reconcile-a" : "idempotency-unknown-a",
            reconciliationRequired ? "fingerprint-unknown-reconcile-a" : "fingerprint-unknown-a",
            OccurredAt.AddMinutes(reconciliationRequired ? 5 : 4));

    private static FolderArchived Archived()
        => new(
            "tenant-a",
            "organization-a",
            "folder-a",
            FolderArchiveReasonCode.CallerRequested,
            "principal-a",
            "correlation-archive-a",
            "task-archive-a",
            "idempotency-archive-a",
            "fingerprint-archive-a",
            OccurredAt.AddMinutes(6));
}
