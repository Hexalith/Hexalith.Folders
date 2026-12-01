using Hexalith.Folders.Aggregates.Folder;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Aggregates.Folder;

public sealed class FolderCreationCommandValidationTests
{
    [Theory]
    [InlineData("tenant-a")]
    [InlineData("organization_baseline")]
    [InlineData("provider-binding-a")]
    public void SharedValidatorRejectsReservedActorIds(string folderId)
    {
        var validation = FolderCommandValidator.Validate(FolderCommandFactory.Create(folderId: folderId));
        validation.IsAccepted.ShouldBeFalse();
        validation.Code.ShouldBe(FolderResultCode.InvalidFolderId);
    }

    [Fact]
    public void CreateFolderShouldEmitMetadataOnlyCreatedEventForEmptyState()
    {
        CreateFolder command = FolderCommandFactory.Create();

        FolderResult result = FolderAggregate.Handle(FolderState.Empty, command);

        result.Code.ShouldBe(FolderResultCode.Created);
        result.Events.Count.ShouldBe(1);
        FolderCreated created = result.Events.OfType<FolderCreated>().Single();
        created.ManagedTenantId.ShouldBe("tenant-a");
        created.FolderId.ShouldBe("folder-a");
        created.DisplayName.ShouldBe("Folder A");
        created.LifecycleState.ShouldBe(FolderLifecycleState.Active);
        created.RepositoryBindingState.ShouldBe(FolderRepositoryBindingState.Unbound);
    }

    [Fact]
    public void CreatedFolderStateShouldReplayAsActiveLogicalFolder()
    {
        FolderResult result = FolderAggregate.Handle(FolderState.Empty, FolderCommandFactory.Create());

        FolderStreamName streamName = FolderStreamName.Create("tenant-a", "folder-a");
        FolderState state = FolderState.Empty.Apply(result.Events, streamName);

        state.IsCreated.ShouldBeTrue();
        state.LifecycleState.ShouldBe(FolderLifecycleState.Active);
        state.RepositoryBindingState.ShouldBe(FolderRepositoryBindingState.Unbound);
        state.DisplayName.ShouldBe("Folder A");
    }

    [Theory]
    [InlineData("tenant-a", "folder:a", FolderResultCode.InvalidFolderId)]
    [InlineData("system", "folder-a", FolderResultCode.ReservedTenant)]
    [InlineData("tenant-a", "Folder-A", FolderResultCode.InvalidFolderId)]
    public void InvalidIdentityShouldRejectWithoutEvents(string tenantId, string folderId, FolderResultCode expectedCode)
    {
        FolderResult result = FolderAggregate.Handle(
            FolderState.Empty,
            FolderCommandFactory.Create(managedTenantId: tenantId, folderId: folderId));

        result.Code.ShouldBe(expectedCode);
        result.Events.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("repo-secret-name")]
    [InlineData("github_pat_credential_material")]
    [InlineData("branch-main")]
    [InlineData("/tmp/raw-path")]
    [InlineData("diff --git a/file b/file")]
    [InlineData("generated context payload")]
    public void UnsafeMetadataShouldRejectBeforeEvents(string displayName)
    {
        FolderResult result = FolderAggregate.Handle(
            FolderState.Empty,
            FolderCommandFactory.Create(displayName: displayName));

        result.Code.ShouldBe(FolderResultCode.InvalidFolderMetadata);
        result.Events.ShouldBeEmpty();
    }

    [Fact]
    public void ForeignOrganizationShouldFailSharedValidationBeforeFolderCreation()
    {
        IFolderCommand[] commands =
        [
            FolderCommandFactory.Create() with { OrganizationId = "tenant-b" },
            FolderCommandFactory.GrantAccess() with { OrganizationId = "tenant-b" },
            FolderCommandFactory.RevokeAccess() with { OrganizationId = "tenant-b" },
            FolderCommandFactory.Archive() with { OrganizationId = "tenant-b" },
            FolderCommandFactory.CreateRepositoryBackedFolder() with { OrganizationId = "tenant-b" },
            FolderCommandFactory.LockWorkspace() with { OrganizationId = "tenant-b" },
            FolderCommandFactory.ReleaseWorkspaceLock() with { OrganizationId = "tenant-b" },
        ];
        foreach (IFolderCommand command in commands)
        {
            FolderCommandValidationResult validation = FolderCommandValidator.Validate(command);
            validation.IsAccepted.ShouldBeFalse();
            validation.Code.ShouldBe(FolderResultCode.TenantMismatch);
        }

        FolderResult result = FolderAggregate.Handle(FolderState.Empty, (CreateFolder)commands[0]);
        result.Code.ShouldBe(FolderResultCode.TenantMismatch);
        result.Events.ShouldBeEmpty();
    }

    [Fact]
    public void DuplicateCreateShouldReturnDuplicateEvidenceWithoutAppendingSecondEvent()
    {
        FolderResult first = FolderAggregate.Handle(FolderState.Empty, FolderCommandFactory.Create());
        FolderStreamName streamName = FolderStreamName.Create("tenant-a", "folder-a");
        FolderState state = FolderState.Empty.Apply(first.Events, streamName);

        FolderResult second = FolderAggregate.Handle(
            state,
            FolderCommandFactory.Create(idempotencyKey: "idempotency-b"));

        second.Code.ShouldBe(FolderResultCode.DuplicateFolder);
        second.Events.ShouldBeEmpty();
    }

    [Fact]
    public void AggregateLevelIdempotencyConflictShouldFireWhenSameKeyCarriesDifferentFingerprint()
    {
        // Exercises the FolderAggregate.Handle idempotency-conflict guard directly (the gate
        // catches conflicts via the repository ledger first, but the aggregate-level guard
        // is the last line of defense and was previously unreachable from the test suite).
        CreateFolder original = FolderCommandFactory.Create(idempotencyKey: "idempotency-a", displayName: "Folder A");
        FolderResult firstResult = FolderAggregate.Handle(FolderState.Empty, original);
        FolderStreamName streamName = FolderStreamName.Create("tenant-a", "folder-a");
        FolderState state = FolderState.Empty.Apply(firstResult.Events, streamName);

        FolderResult conflict = FolderAggregate.Handle(
            state,
            FolderCommandFactory.Create(
                idempotencyKey: "idempotency-a",
                folderId: "folder-b",
                displayName: "Folder B"));

        conflict.Code.ShouldBe(FolderResultCode.IdempotencyConflict);
        conflict.Events.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(129)]
    [InlineData(160)]
    public void CreateFolderShouldAcceptDisplayNameUpTo160Characters(int length)
    {
        string displayName = new('a', length);
        CreateFolder command = FolderCommandFactory.Create(displayName: displayName);

        FolderResult result = FolderAggregate.Handle(FolderState.Empty, command);

        result.Code.ShouldBe(FolderResultCode.Created);
        FolderCreated created = result.Events.ShouldHaveSingleItem().ShouldBeOfType<FolderCreated>();
        created.DisplayName.ShouldBe(displayName);
    }

    [Fact]
    public void CreateFolderShouldRejectDisplayNameExceeding160Characters()
    {
        CreateFolder command = FolderCommandFactory.Create(displayName: new string('a', 161));

        FolderResult result = FolderAggregate.Handle(FolderState.Empty, command);

        result.Code.ShouldBe(FolderResultCode.InvalidFolderMetadata);
        result.Events.ShouldBeEmpty();
    }

    [Fact]
    public void CreateFolderShouldValidatePersistAndFingerprintParentFolderIdAndMetadataClass()
    {
        CreateFolder baseline = FolderCommandFactory.Create();
        CreateFolder enriched = baseline with
        {
            ParentFolderId = "Opaque_Parent_01ARZ3NDEKTS",
            MetadataClass = "tenant_sensitive",
        };

        FolderResult result = FolderAggregate.Handle(FolderState.Empty, enriched);

        result.Code.ShouldBe(FolderResultCode.Created);
        FolderCreated created = result.Events.ShouldHaveSingleItem().ShouldBeOfType<FolderCreated>();
        created.ParentFolderId.ShouldBe("Opaque_Parent_01ARZ3NDEKTS");
        created.MetadataClass.ShouldBe("tenant_sensitive");

        FolderState state = FolderState.Empty.Apply(result.Events, FolderStreamName.Create("tenant-a", "folder-a"));
        state.ParentFolderId.ShouldBe("Opaque_Parent_01ARZ3NDEKTS");
        state.MetadataClass.ShouldBe("tenant_sensitive");

        FolderCommandValidationResult baselineValidation = FolderCommandValidator.Validate(baseline);
        FolderCommandValidationResult enrichedValidation = FolderCommandValidator.Validate(enriched);
        FolderCommandValidationResult differentParent = FolderCommandValidator.Validate(enriched with { ParentFolderId = "parent-b" });
        FolderCommandValidationResult differentClass = FolderCommandValidator.Validate(enriched with { MetadataClass = "public_metadata" });

        enrichedValidation.IdempotencyFingerprint.ShouldNotBe(baselineValidation.IdempotencyFingerprint);
        differentParent.IdempotencyFingerprint.ShouldNotBe(enrichedValidation.IdempotencyFingerprint);
        differentClass.IdempotencyFingerprint.ShouldNotBe(enrichedValidation.IdempotencyFingerprint);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("folder-a")]
    [InlineData("tenant-a")]
    [InlineData("organization_baseline")]
    [InlineData("provider-binding-a")]
    [InlineData("invalid/parent")]
    public void CreateFolderShouldRejectInvalidParentFolderIdFailClosed(string parentFolderId)
    {
        CreateFolder command = FolderCommandFactory.Create() with { ParentFolderId = parentFolderId };

        FolderResult result = FolderAggregate.Handle(FolderState.Empty, command);

        result.Code.ShouldBe(FolderResultCode.InvalidFolderId);
        result.Events.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("unknown_tier")]
    [InlineData("TENANT_SENSITIVE")]
    public void CreateFolderShouldRejectInvalidMetadataClassFailClosed(string metadataClass)
    {
        CreateFolder command = FolderCommandFactory.Create() with { MetadataClass = metadataClass };

        FolderResult result = FolderAggregate.Handle(FolderState.Empty, command);

        result.Code.ShouldBe(FolderResultCode.InvalidFolderMetadata);
        result.Events.ShouldBeEmpty();
    }
}
