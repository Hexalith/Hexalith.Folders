using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Providers.Abstractions;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Tests.Providers.Abstractions;

public sealed class ConfidentialOperationCapabilityCatalogTests
{
    private static readonly string[] MutatingProviderOperations =
    [
        ProviderOperationCatalog.RepositoryCreation,
        ProviderOperationCatalog.RepositoryBinding,
        ProviderOperationCatalog.BranchRefInspection,
        ProviderOperationCatalog.WorkspacePreparation,
        ProviderOperationCatalog.FileMutationSupport,
        ProviderOperationCatalog.CommitSupport,
    ];

    public static TheoryData<string, string, string> DefaultMutatingClassificationCases()
    {
        TheoryData<string, string, string> data = new();
        foreach (string provider in new[] { ProviderConfidentialCapabilityCatalog.GitHubProviderFamily, ProviderConfidentialCapabilityCatalog.ForgejoProviderFamily })
        {
            foreach (string operation in MutatingProviderOperations)
            {
                foreach (string field in ConfidentialOperationalFieldCatalog.CanonicalFieldIds)
                {
                    data.Add(provider, operation, field);
                }
            }
        }

        return data;
    }

    public static TheoryData<bool, bool, bool, bool, bool, string> SingleLocalPersistenceFlagCases()
        => new()
        {
            { true, false, false, false, false, ConfidentialOperationLocalPersistenceCheck.GitMetadataSurface },
            { false, true, false, false, false, ConfidentialOperationLocalPersistenceCheck.CheckoutPathSurface },
            { false, false, true, false, false, ConfidentialOperationLocalPersistenceCheck.ProcessManagerStateSurface },
            { false, false, false, true, false, ConfidentialOperationLocalPersistenceCheck.DurableRetryStateSurface },
            { false, false, false, false, true, ConfidentialOperationLocalPersistenceCheck.ScratchDiskSurface },
        };

    [Fact]
    public void WireValueRoundTripAndFailClosedParsingFollowOrdinalContract()
    {
        ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable.ToWireValue()
            .ShouldBe("opaque-handle-restartable");
        ConfidentialOperationDurabilityClassification.CleartextRequired.ToWireValue()
            .ShouldBe("cleartext-required");

        ConfidentialOperationDurabilityClassificationExtensions
            .TryParseWireValue("opaque-handle-restartable", out ConfidentialOperationDurabilityClassification parsedOpaque)
            .ShouldBeTrue();
        parsedOpaque.ShouldBe(ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable);

        ConfidentialOperationDurabilityClassificationExtensions
            .TryParseWireValue("cleartext-required", out ConfidentialOperationDurabilityClassification parsedCleartext)
            .ShouldBeTrue();
        parsedCleartext.ShouldBe(ConfidentialOperationDurabilityClassification.CleartextRequired);

        // Ordinal case-sensitivity and unknown tokens must fail closed to CleartextRequired.
        foreach (string? invalid in new[] { null, string.Empty, "OPAQUE-HANDLE-RESTARTABLE", "opaque_handle_restartable", "unknown" })
        {
            ConfidentialOperationDurabilityClassificationExtensions
                .TryParseWireValue(invalid, out ConfidentialOperationDurabilityClassification fallback)
                .ShouldBeFalse();
            fallback.ShouldBe(ConfidentialOperationDurabilityClassification.CleartextRequired);
        }

        _ = Should.Throw<ArgumentOutOfRangeException>(() => ((ConfidentialOperationDurabilityClassification)99).ToWireValue());
    }

    [Theory]
    [MemberData(nameof(DefaultMutatingClassificationCases))]
    public void DefaultProviderOperationsClassifyAsCleartextRequiredWithLocalPersistenceEvidence(
        string providerFamily,
        string operationId,
        string fieldId)
    {
        ProviderConfidentialCapabilityCatalog catalog = new();

        ConfidentialOperationCapabilityDescriptor descriptor = catalog.Classify(providerFamily, operationId, fieldId);

        descriptor.ProviderFamily.ShouldBe(providerFamily);
        descriptor.OperationId.ShouldBe(operationId);
        descriptor.FieldId.ShouldBe(fieldId);
        descriptor.Classification.ShouldBe(ConfidentialOperationDurabilityClassification.CleartextRequired);
        descriptor.Classification.ToWireValue().ShouldBe("cleartext-required");
        descriptor.HasProvenOpaqueProviderHandle.ShouldBeFalse();
        descriptor.LocalPersistenceCheck.RequiresLocalCleartextPersistence.ShouldBeTrue();
        descriptor.LocalPersistenceCheck.HasZeroLocalCleartextPersistence.ShouldBeFalse();
        descriptor.LocalPersistenceCheck.GetPersistingSurfaces().ShouldNotBeEmpty();
        descriptor.ReasonCode.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void AllCanonicalProviderOperationsAreCoveredForGitHubAndForgejo()
    {
        ProviderConfidentialCapabilityCatalog catalog = new();

        foreach (string provider in new[] { ProviderConfidentialCapabilityCatalog.GitHubProviderFamily, ProviderConfidentialCapabilityCatalog.ForgejoProviderFamily })
        {
            foreach (string operation in ProviderOperationCatalog.CanonicalOperationIds)
            {
                IReadOnlyList<ConfidentialOperationCapabilityDescriptor> results =
                    catalog.ClassifyOperation(provider, operation, ConfidentialOperationalFieldCatalog.CanonicalFieldIds);

                results.Count.ShouldBe(ConfidentialOperationalFieldCatalog.CanonicalFieldIds.Count);
                results.ShouldAllBe(d =>
                    d.Classification == ConfidentialOperationDurabilityClassification.CleartextRequired
                    && d.LocalPersistenceCheck.RequiresLocalCleartextPersistence);
            }
        }
    }

    [Theory]
    [InlineData("unknown_provider_secret_sentinel", ProviderOperationCatalog.RepositoryCreation, ConfidentialOperationalFieldCatalog.RepositoryName)]
    [InlineData("github", "unknown_operation_secret_sentinel", ConfidentialOperationalFieldCatalog.RepositoryName)]
    [InlineData("forgejo", ProviderOperationCatalog.CommitSupport, "unknown_field_secret_sentinel")]
    [InlineData(null, ProviderOperationCatalog.CommitSupport, ConfidentialOperationalFieldCatalog.CommitMessage)]
    [InlineData("github", null, ConfidentialOperationalFieldCatalog.BranchRef)]
    [InlineData("forgejo", ProviderOperationCatalog.FileMutationSupport, null)]
    public void UnknownProviderOperationOrFieldFailsClosedWithoutEchoingInput(
        string? providerFamily,
        string? operationId,
        string? fieldId)
    {
        ProviderConfidentialCapabilityCatalog catalog = new();

        ConfidentialOperationCapabilityDescriptor descriptor = catalog.Classify(providerFamily, operationId, fieldId);

        descriptor.Classification.ShouldBe(ConfidentialOperationDurabilityClassification.CleartextRequired);
        descriptor.HasProvenOpaqueProviderHandle.ShouldBeFalse();
        descriptor.LocalPersistenceCheck.RequiresLocalCleartextPersistence.ShouldBeTrue();
        descriptor.ReasonCode.ShouldBe(ConfidentialOperationCapabilityDescriptor.UnknownTupleReasonCode);

        string rendered = descriptor.ToString();
        rendered.ShouldNotContain("secret_sentinel");
        descriptor.ProviderFamily.ShouldNotContain("secret_sentinel");
        descriptor.OperationId.ShouldNotContain("secret_sentinel");
        descriptor.FieldId.ShouldNotContain("secret_sentinel");
    }

    [Theory]
    [MemberData(nameof(SingleLocalPersistenceFlagCases))]
    public void LocalPersistenceCheckOverridesRemoteOpaqueHandleProof(
        bool gitMetadata,
        bool checkoutPath,
        bool processManagerState,
        bool durableRetryState,
        bool scratchDisk,
        string expectedSurface)
    {
        ConfidentialOperationLocalPersistenceCheck localCheck = new(
            gitMetadata,
            checkoutPath,
            processManagerState,
            durableRetryState,
            scratchDisk);

        localCheck.RequiresLocalCleartextPersistence.ShouldBeTrue();
        localCheck.HasZeroLocalCleartextPersistence.ShouldBeFalse();
        localCheck.GetPersistingSurfaces().ShouldBe([expectedSurface]);

        ConfidentialOperationCapabilityDescriptor created = ConfidentialOperationCapabilityDescriptor.Create(
            ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
            ProviderOperationCatalog.RepositoryBinding,
            ConfidentialOperationalFieldCatalog.RepositoryName,
            hasProvenOpaqueProviderHandle: true,
            localCheck);

        created.Classification.ShouldBe(ConfidentialOperationDurabilityClassification.CleartextRequired);
        created.HasProvenOpaqueProviderHandle.ShouldBeTrue();
        created.LocalPersistenceCheck.ShouldBe(localCheck);
        created.ReasonCode.ShouldBe(ConfidentialOperationCapabilityDescriptor.LocalCleartextPersistenceReasonCode);

        // Attempting to construct OpaqueHandleRestartable with any local persistence flag true must throw without echoing values.
        ArgumentException factoryException = Should.Throw<ArgumentException>(() =>
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                "sentinel-provider-value",
                "sentinel-operation-value",
                "sentinel-field-value",
                localCheck));
        factoryException.Message.ShouldNotContain("sentinel-provider-value");
        factoryException.Message.ShouldNotContain("sentinel-operation-value");
        factoryException.Message.ShouldNotContain("sentinel-field-value");

        ArgumentException ctorException = Should.Throw<ArgumentException>(() =>
            new ConfidentialOperationCapabilityDescriptor(
                "sentinel-provider-value",
                "sentinel-operation-value",
                "sentinel-field-value",
                ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable,
                hasProvenOpaqueProviderHandle: true,
                localCheck,
                "proven_override"));
        ctorException.Message.ShouldNotContain("sentinel-provider-value");
        ctorException.Message.ShouldNotContain("sentinel-operation-value");
        ctorException.Message.ShouldNotContain("sentinel-field-value");
    }

    [Fact]
    public void OpaqueHandleRestartableWithoutProvenRemoteHandleThrowsArgumentException()
    {
        ArgumentException ex = Should.Throw<ArgumentException>(() =>
            new ConfidentialOperationCapabilityDescriptor(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.RepositoryBinding,
                ConfidentialOperationalFieldCatalog.RepositoryName,
                ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable,
                hasProvenOpaqueProviderHandle: false,
                ConfidentialOperationLocalPersistenceCheck.None,
                "attempted_unproven"));

        ex.Message.ShouldNotContain("attempted_unproven");
    }

    [Fact]
    public void ProvenOpaqueHandleWithZeroLocalPersistenceAdmitsCommandWhenAllConfidentialFieldsVerified()
    {
        ConfidentialOperationCapabilityDescriptor repoDescriptor =
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.RepositoryBinding,
                ConfidentialOperationalFieldCatalog.RepositoryName,
                ConfidentialOperationLocalPersistenceCheck.None);
        ConfidentialOperationCapabilityDescriptor branchDescriptor =
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.RepositoryBinding,
                ConfidentialOperationalFieldCatalog.BranchRef,
                ConfidentialOperationLocalPersistenceCheck.None);

        ProviderConfidentialCapabilityCatalog catalog = new([repoDescriptor, branchDescriptor]);
        ConfidentialOperationPolicySnapshot policy = ConfidentialOperationPolicySnapshot.WithConfidentialFields(
            "tenant-a",
            [ConfidentialOperationalFieldCatalog.RepositoryName, ConfidentialOperationalFieldCatalog.BranchRef],
            ProviderConfidentialCapabilityCatalog.GitHubProviderFamily);

        ConfidentialOperationEvaluationResult result = catalog.EvaluateCommand(
            "Hexalith.Folders.Commands.BindRepository",
            policy);

        result.IsAdmitted.ShouldBeTrue();
        result.RequiresConfidentialEnforcement.ShouldBeTrue();
        result.EffectiveClassification.ShouldBe(ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable);
        result.ReasonCode.ShouldBe(ConfidentialOperationEvaluationResult.OpaqueHandleRestartableReasonCode);
        result.EvaluatedDescriptors.Count.ShouldBe(2);
        result.BlockingDescriptors.ShouldBeEmpty();
    }

    [Fact]
    public void PartialOpaqueHandleProofStillFailsClosedWhenAnotherConfidentialFieldRequiresCleartext()
    {
        ConfidentialOperationCapabilityDescriptor repoOnlyDescriptor =
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.RepositoryBinding,
                ConfidentialOperationalFieldCatalog.RepositoryName,
                ConfidentialOperationLocalPersistenceCheck.None);

        ProviderConfidentialCapabilityCatalog catalog = new([repoOnlyDescriptor]);
        ConfidentialOperationPolicySnapshot policy = ConfidentialOperationPolicySnapshot.WithConfidentialFields(
            "tenant-a",
            [ConfidentialOperationalFieldCatalog.RepositoryName, ConfidentialOperationalFieldCatalog.BranchRef],
            ProviderConfidentialCapabilityCatalog.GitHubProviderFamily);

        ConfidentialOperationEvaluationResult result = catalog.EvaluateCommand(
            "Hexalith.Folders.Commands.BindRepository",
            policy);

        result.IsAdmitted.ShouldBeFalse();
        result.EffectiveClassification.ShouldBe(ConfidentialOperationDurabilityClassification.CleartextRequired);
        result.ReasonCode.ShouldBe(ConfidentialOperationEvaluationResult.ConfidentialOperationNotDurableReasonCode);
        result.BlockingDescriptors.ShouldHaveSingleItem().FieldId.ShouldBe(ConfidentialOperationalFieldCatalog.BranchRef);
    }

    [Theory]
    [InlineData("Hexalith.Folders.Commands.CreateFolder")]
    [InlineData("Hexalith.Folders.Commands.LockWorkspace")]
    [InlineData("Hexalith.Folders.Commands.ReleaseWorkspaceLock")]
    [InlineData("Hexalith.Folders.Commands.ArchiveFolder")]
    [InlineData("Hexalith.Folders.Commands.GrantFolderAccess")]
    [InlineData("Hexalith.Folders.Commands.RevokeFolderAccess")]
    [InlineData("UpdateFolderAclEntry")]
    public void NonProviderMetadataOnlyCommandsAdmitWhenConfidentialFieldsAreEnabled(string commandType)
    {
        ProviderConfidentialCapabilityCatalog catalog = new();
        ConfidentialOperationPolicySnapshot policy = ConfidentialOperationPolicySnapshot.AllFieldsConfidential("tenant-a");

        catalog.TryGetCommandRequirements(commandType, out _, out _).ShouldBeFalse();
        ConfidentialOperationEvaluationResult result = catalog.EvaluateCommand(commandType, policy);

        result.IsAdmitted.ShouldBeTrue();
        result.RequiresConfidentialEnforcement.ShouldBeFalse();
        result.BlockingDescriptors.ShouldBeEmpty();
    }

    [Fact]
    public void UnknownCommandAndInvalidPolicyFailClosed()
    {
        ProviderConfidentialCapabilityCatalog catalog = new();
        ConfidentialOperationPolicySnapshot activePolicy = ConfidentialOperationPolicySnapshot.AllFieldsConfidential("tenant-a");

        ConfidentialOperationEvaluationResult unknownResult = catalog.EvaluateCommand("Hexalith.Folders.Commands.UnknownFutureMutation", activePolicy);
        unknownResult.IsAdmitted.ShouldBeFalse();
        unknownResult.EffectiveClassification.ShouldBe(ConfidentialOperationDurabilityClassification.CleartextRequired);

        ConfidentialOperationPolicySnapshot invalidPolicy = ConfidentialOperationPolicySnapshot.InvalidConfiguration("tenant-a", "invalid_confidential_field_id");
        ConfidentialOperationEvaluationResult invalidResult = catalog.EvaluateCommand("Hexalith.Folders.Commands.CommitWorkspace", invalidPolicy);
        invalidResult.IsAdmitted.ShouldBeFalse();
        invalidResult.ReasonCode.ShouldBe("invalid_confidential_field_id");
        invalidResult.BlockingDescriptors.Count.ShouldBe(4);
    }

    [Fact]
    public void AdmittedOpaqueHandleThrowsArgumentExceptionWhenDescriptorListContainsNull()
    {
        ConfidentialOperationCapabilityDescriptor[] descriptors = [null!];

        _ = Should.Throw<ArgumentException>(() => ConfidentialOperationEvaluationResult.AdmittedOpaqueHandle(descriptors));
    }
}
