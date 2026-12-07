using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Providers.Abstractions;

using Microsoft.Extensions.Configuration;

namespace Hexalith.Folders.Server.Confidentiality;

/// <summary>
/// Resolves tenant-scoped confidential operational policy from <c>Folders:WorkspaceFilePolicy:ProtectionMode</c>
/// and <c>Folders:Confidentiality:*</c>, failing closed on any invalid protection mode, provider family, or
/// operational field identifier without echoing raw configuration values.
/// </summary>
public sealed class ConfigurationConfidentialOperationPolicySource(IConfiguration configuration)
    : IConfidentialOperationPolicySource
{
    private const string WorkspaceFilePolicyProtectionModeKey = "Folders:WorkspaceFilePolicy:ProtectionMode";
    private const string ConfidentialitySectionKey = "Folders:Confidentiality";
    private const string ProtectionModeKey = "ProtectionMode";
    private const string ConfidentialFieldsKey = "ConfidentialFields";
    private const string DefaultProviderFamilyKey = "DefaultProviderFamily";
    private const string ProviderFamilyKey = "ProviderFamily";
    private const string TenantsKey = "Tenants";

    private readonly IConfiguration _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));

    /// <inheritdoc />
    public ConfidentialOperationPolicySnapshot ResolveForTenant(string tenantId)
    {
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            return ConfidentialOperationPolicySnapshot.InvalidConfiguration(
                tenantId: null,
                failureReasonCode: "missing_authoritative_tenant");
        }

        HashSet<string> confidentialFields = new(StringComparer.Ordinal);
        string? defaultProviderFamily = null;

        // 1. Honor deployment-wide OQ2 WorkspaceFilePolicy:ProtectionMode when configured.
        // Missing Folders:WorkspaceFilePolicy defaults to non_confidential here so non-content
        // endpoints remain functional while content/native routes retain their OQ2 fail-closed check.
        IConfigurationSection workspaceProtectionModeSection = _configuration.GetSection(WorkspaceFilePolicyProtectionModeKey);
        if (workspaceProtectionModeSection.Exists())
        {
            if (!TryApplyProtectionMode(workspaceProtectionModeSection.Value, confidentialFields))
            {
                return ConfidentialOperationPolicySnapshot.InvalidConfiguration(
                    tenantId,
                    "invalid_workspace_protection_mode");
            }
        }

        IConfigurationSection confidentialitySection = _configuration.GetSection(ConfidentialitySectionKey);

        // 2. Global Folders:Confidentiality:ProtectionMode.
        IConfigurationSection globalProtectionModeSection = confidentialitySection.GetSection(ProtectionModeKey);
        if (globalProtectionModeSection.Exists())
        {
            if (!TryApplyProtectionMode(globalProtectionModeSection.Value, confidentialFields))
            {
                return ConfidentialOperationPolicySnapshot.InvalidConfiguration(
                    tenantId,
                    "invalid_confidential_protection_mode");
            }
        }

        // 3. Global Folders:Confidentiality:ConfidentialFields.
        IConfigurationSection globalFieldsSection = confidentialitySection.GetSection(ConfidentialFieldsKey);
        if (globalFieldsSection.Exists() && !TryApplyFieldList(globalFieldsSection, confidentialFields))
        {
            return ConfidentialOperationPolicySnapshot.InvalidConfiguration(
                tenantId,
                "invalid_confidential_field_id");
        }

        // 4. Optional global default provider family.
        IConfigurationSection globalProviderSection = confidentialitySection.GetSection(DefaultProviderFamilyKey);
        if (globalProviderSection.Exists())
        {
            if (!TryNormalizeProviderFamily(globalProviderSection.Value, out string? normalizedGlobalProvider))
            {
                return ConfidentialOperationPolicySnapshot.InvalidConfiguration(
                    tenantId,
                    "invalid_provider_family");
            }

            defaultProviderFamily = normalizedGlobalProvider;
        }

        // 5. Tenant-scoped Folders:Confidentiality:Tenants:{tenantId} matched with exact ordinal key comparison.
        IConfigurationSection? tenantSection = FindOrdinalTenantSection(confidentialitySection.GetSection(TenantsKey), tenantId);
        if (tenantSection is not null)
        {
            IConfigurationSection tenantProtectionModeSection = tenantSection.GetSection(ProtectionModeKey);
            if (tenantProtectionModeSection.Exists())
            {
                if (!TryApplyProtectionMode(tenantProtectionModeSection.Value, confidentialFields))
                {
                    return ConfidentialOperationPolicySnapshot.InvalidConfiguration(
                        tenantId,
                        "invalid_tenant_protection_mode");
                }
            }

            IConfigurationSection tenantFieldsSection = tenantSection.GetSection(ConfidentialFieldsKey);
            if (tenantFieldsSection.Exists() && !TryApplyFieldList(tenantFieldsSection, confidentialFields))
            {
                return ConfidentialOperationPolicySnapshot.InvalidConfiguration(
                    tenantId,
                    "invalid_tenant_confidential_field_id");
            }

            IConfigurationSection tenantProviderSection = tenantSection.GetSection(ProviderFamilyKey);
            if (tenantProviderSection.Exists())
            {
                if (!TryNormalizeProviderFamily(tenantProviderSection.Value, out string? normalizedTenantProvider))
                {
                    return ConfidentialOperationPolicySnapshot.InvalidConfiguration(
                        tenantId,
                        "invalid_tenant_provider_family");
                }

                defaultProviderFamily = normalizedTenantProvider;
            }
        }

        return confidentialFields.Count == 0
            ? ConfidentialOperationPolicySnapshot.NonConfidential(tenantId, defaultProviderFamily)
            : ConfidentialOperationPolicySnapshot.WithConfidentialFields(tenantId, confidentialFields, defaultProviderFamily);
    }

    private static IConfigurationSection? FindOrdinalTenantSection(IConfigurationSection tenantsSection, string tenantId)
    {
        foreach (IConfigurationSection child in tenantsSection.GetChildren())
        {
            if (string.Equals(child.Key, tenantId, StringComparison.Ordinal))
            {
                return child;
            }
        }

        return null;
    }

    private static bool TryApplyProtectionMode(string? mode, HashSet<string> confidentialFields)
    {
        if (string.Equals(mode, ConfidentialOperationPolicySnapshot.NonConfidentialProtectionMode, StringComparison.Ordinal))
        {
            return true;
        }

        if (string.Equals(mode, ConfidentialOperationPolicySnapshot.ConfidentialCleartextRequiredProtectionMode, StringComparison.Ordinal))
        {
            foreach (string fieldId in ConfidentialOperationalFieldCatalog.CanonicalFieldIds)
            {
                _ = confidentialFields.Add(fieldId);
            }

            return true;
        }

        return false;
    }

    private static bool TryApplyFieldList(IConfigurationSection fieldsSection, HashSet<string> confidentialFields)
    {
        IConfigurationSection[] children = fieldsSection.GetChildren().ToArray();
        if (children.Length == 0)
        {
            if (fieldsSection.Value is null)
            {
                return true;
            }

            if (!ConfidentialOperationalFieldCatalog.IsCanonicalFieldId(fieldsSection.Value))
            {
                return false;
            }

            _ = confidentialFields.Add(fieldsSection.Value);
            return true;
        }

        foreach (IConfigurationSection child in children)
        {
            if (!ConfidentialOperationalFieldCatalog.IsCanonicalFieldId(child.Value))
            {
                return false;
            }

            _ = confidentialFields.Add(child.Value);
        }

        return true;
    }

    private static bool TryNormalizeProviderFamily(string? value, out string? normalized)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            normalized = null;
            return false;
        }

        try
        {
            normalized = ProviderIdentityIdentifier.Normalize(value);
            return true;
        }
        catch (ArgumentException)
        {
            normalized = null;
            return false;
        }
    }
}
