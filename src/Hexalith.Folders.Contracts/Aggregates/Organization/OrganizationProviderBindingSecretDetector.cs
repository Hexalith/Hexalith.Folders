using Hexalith.Folders.Contracts.SensitiveDiagnostics;

namespace Hexalith.Folders.Aggregates.Organization;

/// <summary>Checks provider binding values and metadata keys before persistence.</summary>
public static class OrganizationProviderBindingSecretDetector
{
    /// <summary>Returns whether a supplied value contains protected data.</summary>
    public static bool ContainsForbiddenValue(string? value) => ConvergedSensitiveValueFilter.ContainsForbiddenBinding(value);

    /// <summary>Returns whether a key identifies a credential.</summary>
    public static bool IsSensitiveKey(string? key) => ConvergedSensitiveValueFilter.IsSensitiveKey(key);
}
