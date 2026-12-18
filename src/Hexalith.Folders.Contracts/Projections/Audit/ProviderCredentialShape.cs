using Hexalith.Folders.Contracts.SensitiveDiagnostics;


namespace Hexalith.Folders.Contracts.Projections.Audit;

/// <summary>Identifies provider credential shapes that must stay out of diagnostic identifiers.</summary>
internal static partial class ProviderCredentialShape
{
    /// <summary>Returns whether the value contains a supported provider credential shape.</summary>
    internal static bool IsPresent(string value) => ConvergedSensitiveValueFilter.ContainsSecret(value);
}
