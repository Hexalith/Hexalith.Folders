using System.Collections.Frozen;

using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.Providers.Abstractions;

/// <summary>
/// Default fail-closed PD8 capability classifier covering every <see cref="ProviderOperationCatalog"/>
/// operation for <c>github</c> and <c>forgejo</c> along with mutating command requirements and
/// D-8 local persistence checks.
/// </summary>
public sealed class ProviderConfidentialCapabilityCatalog : IConfidentialOperationCapabilityClassifier
{
    /// <summary>Canonical provider family identifier for GitHub.</summary>
    public const string GitHubProviderFamily = "github";

    /// <summary>Canonical provider family identifier for Forgejo.</summary>
    public const string ForgejoProviderFamily = "forgejo";

    private const string UnknownProviderToken = "unknown_provider";
    private const string UnknownOperationToken = "unknown_operation";
    private const string UnknownFieldToken = "unknown_field";

    private static readonly FrozenSet<string> CanonicalOperationSet =
        ProviderOperationCatalog.CanonicalOperationIds.ToFrozenSet(StringComparer.Ordinal);

    private static readonly ConfidentialOperationLocalPersistenceCheck RepoAndRefLocalPersistence = new(
        PersistsInGitMetadata: true,
        PersistsInCheckoutPath: false,
        PersistsInProcessManagerState: true,
        PersistsInDurableRetryState: true,
        PersistsInScratchDisk: false);

    private static readonly ConfidentialOperationLocalPersistenceCheck ProcessAndRetryLocalPersistence = new(
        PersistsInGitMetadata: false,
        PersistsInCheckoutPath: false,
        PersistsInProcessManagerState: true,
        PersistsInDurableRetryState: true,
        PersistsInScratchDisk: false);

    private static readonly FrozenDictionary<string, (string OperationId, IReadOnlyList<string> FieldIds)> CommandRequirements =
        BuildCommandRequirements();

    private static readonly FrozenSet<string> NonProviderMetadataOnlyCommands =
        BuildNonProviderMetadataOnlyCommands();

    private readonly FrozenDictionary<(string ProviderFamily, string OperationId, string FieldId), ConfidentialOperationCapabilityDescriptor> _descriptors;
    private readonly FrozenSet<string> _knownProviders;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProviderConfidentialCapabilityCatalog"/> class
    /// with default fail-closed descriptors for <c>github</c> and <c>forgejo</c> and optional verified overrides.
    /// </summary>
    /// <param name="verifiedOverrides">
    /// Optional verified capability descriptors overriding default entries (or adding a verified provider family).
    /// Any override claiming <see cref="ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable"/>
    /// must already carry a proven opaque provider handle and zero local cleartext persistence.
    /// </param>
    public ProviderConfidentialCapabilityCatalog(
        IEnumerable<ConfidentialOperationCapabilityDescriptor>? verifiedOverrides = null)
    {
        Dictionary<(string ProviderFamily, string OperationId, string FieldId), ConfidentialOperationCapabilityDescriptor> map =
            BuildDefaultDescriptors();
        HashSet<string> providers = new(StringComparer.Ordinal)
        {
            GitHubProviderFamily,
            ForgejoProviderFamily,
        };

        if (verifiedOverrides is not null)
        {
            HashSet<(string, string, string)> seenOverrides = [];
            foreach (ConfidentialOperationCapabilityDescriptor descriptor in verifiedOverrides)
            {
                ArgumentNullException.ThrowIfNull(descriptor);

                string providerFamily = ProviderIdentityIdentifier.Normalize(descriptor.ProviderFamily);
                string operationId = ProviderOperationIdentifier.Normalize(descriptor.OperationId);
                if (!CanonicalOperationSet.Contains(operationId))
                {
                    throw new ArgumentException(
                        "Capability override references an unrecognized provider operation.",
                        nameof(verifiedOverrides));
                }

                if (!ConfidentialOperationalFieldCatalog.IsCanonicalFieldId(descriptor.FieldId))
                {
                    throw new ArgumentException(
                        "Capability override references an unrecognized confidential operational field.",
                        nameof(verifiedOverrides));
                }

                (string, string, string) key = (providerFamily, operationId, descriptor.FieldId);
                if (!seenOverrides.Add(key))
                {
                    throw new ArgumentException(
                        "Duplicate capability override tuple detected.",
                        nameof(verifiedOverrides));
                }

                ConfidentialOperationCapabilityDescriptor normalized =
                    descriptor.Classification == ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable
                        ? ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                            providerFamily,
                            operationId,
                            descriptor.FieldId,
                            descriptor.LocalPersistenceCheck,
                            descriptor.ReasonCode)
                        : ConfidentialOperationCapabilityDescriptor.CleartextRequired(
                            providerFamily,
                            operationId,
                            descriptor.FieldId,
                            descriptor.HasProvenOpaqueProviderHandle,
                            descriptor.LocalPersistenceCheck,
                            descriptor.ReasonCode);

                map[key] = normalized;
                _ = providers.Add(providerFamily);
            }
        }

        _descriptors = map.ToFrozenDictionary();
        _knownProviders = providers.ToFrozenSet(StringComparer.Ordinal);
    }

    /// <inheritdoc />
    public ConfidentialOperationCapabilityDescriptor Classify(
        string? providerFamily,
        string? operationId,
        string? fieldId)
    {
        string? normalizedProvider = TryNormalizeProviderFamily(providerFamily);
        string? normalizedOperation = TryNormalizeOperationId(operationId);
        string? normalizedField = ConfidentialOperationalFieldCatalog.IsCanonicalFieldId(fieldId) ? fieldId : null;

        if (normalizedProvider is not null
            && normalizedOperation is not null
            && normalizedField is not null
            && _descriptors.TryGetValue((normalizedProvider, normalizedOperation, normalizedField), out ConfidentialOperationCapabilityDescriptor? descriptor))
        {
            return descriptor;
        }

        return ConfidentialOperationCapabilityDescriptor.CleartextRequired(
            normalizedProvider ?? UnknownProviderToken,
            normalizedOperation ?? UnknownOperationToken,
            normalizedField ?? UnknownFieldToken,
            hasProvenOpaqueProviderHandle: false,
            ConfidentialOperationLocalPersistenceCheck.All,
            ConfidentialOperationCapabilityDescriptor.UnknownTupleReasonCode);
    }

    /// <inheritdoc />
    public IReadOnlyList<ConfidentialOperationCapabilityDescriptor> ClassifyOperation(
        string? providerFamily,
        string? operationId,
        IEnumerable<string> fieldIds)
    {
        ArgumentNullException.ThrowIfNull(fieldIds);

        return fieldIds
            .OrderBy(static field => field, StringComparer.Ordinal)
            .Distinct(StringComparer.Ordinal)
            .Select(field => Classify(providerFamily, operationId, field))
            .ToArray();
    }

    /// <inheritdoc />
    public bool TryGetCommandRequirements(
        string commandType,
        out string operationId,
        out IReadOnlyList<string> operationalFieldIds)
    {
        if (!string.IsNullOrWhiteSpace(commandType)
            && CommandRequirements.TryGetValue(commandType, out (string OperationId, IReadOnlyList<string> FieldIds) requirement))
        {
            operationId = requirement.OperationId;
            operationalFieldIds = requirement.FieldIds;
            return true;
        }

        operationId = string.Empty;
        operationalFieldIds = [];
        return false;
    }

    /// <inheritdoc />
    public ConfidentialOperationEvaluationResult EvaluateCommand(
        string commandType,
        ConfidentialOperationPolicySnapshot policy,
        string? providerFamily = null)
    {
        ArgumentNullException.ThrowIfNull(policy);

        if (string.IsNullOrWhiteSpace(commandType))
        {
            ConfidentialOperationCapabilityDescriptor unknown = Classify(providerFamily ?? policy.DefaultProviderFamily, null, null);
            return ConfidentialOperationEvaluationResult.Rejected(
                ConfidentialOperationEvaluationResult.ConfidentialOperationNotDurableReasonCode,
                [unknown],
                [unknown]);
        }

        if (!TryGetCommandRequirements(commandType, out string operationId, out IReadOnlyList<string> fields))
        {
            if (NonProviderMetadataOnlyCommands.Contains(commandType))
            {
                return ConfidentialOperationEvaluationResult.AdmittedNonConfidential();
            }

            if (!policy.IsConfidentialModeActive)
            {
                return ConfidentialOperationEvaluationResult.AdmittedNonConfidential();
            }

            ConfidentialOperationCapabilityDescriptor unknownCommand = Classify(providerFamily ?? policy.DefaultProviderFamily, null, null);
            return ConfidentialOperationEvaluationResult.Rejected(
                ConfidentialOperationEvaluationResult.ConfidentialOperationNotDurableReasonCode,
                [unknownCommand],
                [unknownCommand]);
        }

        string? effectiveProvider = string.IsNullOrWhiteSpace(providerFamily)
            ? policy.DefaultProviderFamily
            : providerFamily;

        if (!policy.IsPolicyValid)
        {
            IReadOnlyList<ConfidentialOperationCapabilityDescriptor> invalidDescriptors = fields
                .Select(field => ConfidentialOperationCapabilityDescriptor.CleartextRequired(
                    TryNormalizeProviderFamily(effectiveProvider) ?? UnknownProviderToken,
                    operationId,
                    field,
                    hasProvenOpaqueProviderHandle: false,
                    ConfidentialOperationLocalPersistenceCheck.All,
                    policy.FailureReasonCode ?? "invalid_confidential_policy_configuration"))
                .ToArray();

            return ConfidentialOperationEvaluationResult.Rejected(
                policy.FailureReasonCode ?? "invalid_confidential_policy_configuration",
                invalidDescriptors,
                invalidDescriptors);
        }

        string[] confidentialFields = fields
            .Where(policy.IsFieldConfidential)
            .OrderBy(static field => field, StringComparer.Ordinal)
            .ToArray();

        if (confidentialFields.Length == 0)
        {
            return ConfidentialOperationEvaluationResult.AdmittedNonConfidential();
        }

        IReadOnlyList<ConfidentialOperationCapabilityDescriptor> evaluated = ClassifyOperation(
            effectiveProvider,
            operationId,
            confidentialFields);

        ConfidentialOperationCapabilityDescriptor[] blocking = evaluated
            .Where(static descriptor =>
                descriptor.Classification != ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable
                || !descriptor.HasProvenOpaqueProviderHandle
                || descriptor.LocalPersistenceCheck.RequiresLocalCleartextPersistence)
            .ToArray();

        return blocking.Length == 0
            ? ConfidentialOperationEvaluationResult.AdmittedOpaqueHandle(evaluated)
            : ConfidentialOperationEvaluationResult.Rejected(
                ConfidentialOperationEvaluationResult.ConfidentialOperationNotDurableReasonCode,
                evaluated,
                blocking);
    }

    private string? TryNormalizeProviderFamily(string? providerFamily)
    {
        if (string.IsNullOrWhiteSpace(providerFamily))
        {
            return null;
        }

        try
        {
            string normalized = ProviderIdentityIdentifier.Normalize(providerFamily);
            return _knownProviders.Contains(normalized) ? normalized : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string? TryNormalizeOperationId(string? operationId)
    {
        if (string.IsNullOrWhiteSpace(operationId))
        {
            return null;
        }

        try
        {
            string normalized = ProviderOperationIdentifier.Normalize(operationId);
            return CanonicalOperationSet.Contains(normalized) ? normalized : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static Dictionary<(string ProviderFamily, string OperationId, string FieldId), ConfidentialOperationCapabilityDescriptor> BuildDefaultDescriptors()
    {
        Dictionary<(string, string, string), ConfidentialOperationCapabilityDescriptor> descriptors = [];

        foreach (string providerFamily in new[] { GitHubProviderFamily, ForgejoProviderFamily })
        {
            foreach (string operationId in ProviderOperationCatalog.CanonicalOperationIds)
            {
                foreach (string fieldId in ConfidentialOperationalFieldCatalog.CanonicalFieldIds)
                {
                    ConfidentialOperationLocalPersistenceCheck localPersistence = DefaultLocalPersistenceFor(operationId, fieldId);
                    descriptors[(providerFamily, operationId, fieldId)] =
                        ConfidentialOperationCapabilityDescriptor.CleartextRequired(
                            providerFamily,
                            operationId,
                            fieldId,
                            hasProvenOpaqueProviderHandle: false,
                            localPersistence,
                            ConfidentialOperationCapabilityDescriptor.LocalCleartextPersistenceReasonCode);
                }
            }
        }

        return descriptors;
    }

    private static ConfidentialOperationLocalPersistenceCheck DefaultLocalPersistenceFor(string operationId, string fieldId)
        => operationId switch
        {
            ProviderOperationCatalog.WorkspacePreparation
                or ProviderOperationCatalog.FileMutationSupport
                or ProviderOperationCatalog.CommitSupport => ConfidentialOperationLocalPersistenceCheck.All,
            ProviderOperationCatalog.RepositoryCreation
                or ProviderOperationCatalog.RepositoryBinding
                or ProviderOperationCatalog.BranchRefInspection
                when fieldId is ConfidentialOperationalFieldCatalog.RepositoryName
                    or ConfidentialOperationalFieldCatalog.BranchRef => RepoAndRefLocalPersistence,
            _ => ProcessAndRetryLocalPersistence,
        };

    private static FrozenDictionary<string, (string OperationId, IReadOnlyList<string> FieldIds)> BuildCommandRequirements()
    {
        IReadOnlyList<string> repoAndBranch =
        [
            ConfidentialOperationalFieldCatalog.BranchRef,
            ConfidentialOperationalFieldCatalog.RepositoryName,
        ];
        IReadOnlyList<string> branchOnly =
        [
            ConfidentialOperationalFieldCatalog.BranchRef,
        ];
        IReadOnlyList<string> workspacePrepareFields =
        [
            ConfidentialOperationalFieldCatalog.BranchRef,
            ConfidentialOperationalFieldCatalog.FilePath,
            ConfidentialOperationalFieldCatalog.RepositoryName,
        ];
        IReadOnlyList<string> filePathOnly =
        [
            ConfidentialOperationalFieldCatalog.FilePath,
        ];
        IReadOnlyList<string> commitFields =
        [
            ConfidentialOperationalFieldCatalog.BranchRef,
            ConfidentialOperationalFieldCatalog.CommitMessage,
            ConfidentialOperationalFieldCatalog.FilePath,
            ConfidentialOperationalFieldCatalog.RepositoryName,
        ];

        Dictionary<string, (string OperationId, IReadOnlyList<string> FieldIds)> map = new(StringComparer.Ordinal)
        {
            ["Hexalith.Folders.Commands.CreateRepositoryBackedFolder"] = (ProviderOperationCatalog.RepositoryCreation, repoAndBranch),
            ["CreateRepositoryBackedFolder"] = (ProviderOperationCatalog.RepositoryCreation, repoAndBranch),

            ["Hexalith.Folders.Commands.BindRepository"] = (ProviderOperationCatalog.RepositoryBinding, repoAndBranch),
            ["BindRepository"] = (ProviderOperationCatalog.RepositoryBinding, repoAndBranch),

            ["Hexalith.Folders.Commands.ConfigureBranchRefPolicy"] = (ProviderOperationCatalog.BranchRefInspection, branchOnly),
            ["ConfigureBranchRefPolicy"] = (ProviderOperationCatalog.BranchRefInspection, branchOnly),

            ["Hexalith.Folders.Commands.PrepareWorkspace"] = (ProviderOperationCatalog.WorkspacePreparation, workspacePrepareFields),
            ["PrepareWorkspace"] = (ProviderOperationCatalog.WorkspacePreparation, workspacePrepareFields),

            ["Hexalith.Folders.Commands.MutateFiles"] = (ProviderOperationCatalog.FileMutationSupport, filePathOnly),
            ["Hexalith.Folders.Commands.MutateWorkspaceFile"] = (ProviderOperationCatalog.FileMutationSupport, filePathOnly),
            ["AddFile"] = (ProviderOperationCatalog.FileMutationSupport, filePathOnly),
            ["ChangeFile"] = (ProviderOperationCatalog.FileMutationSupport, filePathOnly),
            ["RemoveFile"] = (ProviderOperationCatalog.FileMutationSupport, filePathOnly),
            ["NativeAddFile"] = (ProviderOperationCatalog.FileMutationSupport, filePathOnly),
            ["Hexalith.Folders.Commands.ChangeNativeTask"] = (ProviderOperationCatalog.FileMutationSupport, filePathOnly),
            ["NativeTaskLease"] = (ProviderOperationCatalog.FileMutationSupport, filePathOnly),
            ["NativeOperationEvidence"] = (ProviderOperationCatalog.FileMutationSupport, filePathOnly),

            ["Hexalith.Folders.Commands.CommitWorkspace"] = (ProviderOperationCatalog.CommitSupport, commitFields),
            ["CommitWorkspace"] = (ProviderOperationCatalog.CommitSupport, commitFields),
        };

        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static FrozenSet<string> BuildNonProviderMetadataOnlyCommands()
        => new HashSet<string>(StringComparer.Ordinal)
        {
            "Hexalith.Folders.Commands.CreateFolder",
            "CreateFolder",
            "Hexalith.Folders.Commands.ArchiveFolder",
            "ArchiveFolder",
            "Hexalith.Folders.Commands.LockWorkspace",
            "LockWorkspace",
            "Hexalith.Folders.Commands.ReleaseWorkspaceLock",
            "ReleaseWorkspaceLock",
            "Hexalith.Folders.Commands.GrantFolderAccess",
            "GrantFolderAccess",
            "Hexalith.Folders.Commands.RevokeFolderAccess",
            "RevokeFolderAccess",
            "UpdateFolderAclEntry",
            "Hexalith.Folders.Commands.ConfigureProviderBinding",
            "ConfigureProviderBinding",
            "Hexalith.Folders.Commands.InitializeOrganizationAclBaseline",
            "InitializeOrganizationAclBaseline",
            "Hexalith.Folders.Commands.GrantOrganizationAclPrincipal",
            "GrantOrganizationAclPrincipal",
            "Hexalith.Folders.Commands.RevokeOrganizationAclPrincipal",
            "RevokeOrganizationAclPrincipal",
        }.ToFrozenSet(StringComparer.Ordinal);
}
