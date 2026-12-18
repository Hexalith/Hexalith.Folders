using Hexalith.Folders.SensitiveDiagnostics;
namespace Hexalith.Folders.Server;

/// <summary>Applies the shared diagnostic policy at HTTP boundaries.</summary>
internal static class FolderSensitiveDiagnosticDetector
{
    /// <summary>Checks an identifier before echoing it to a diagnostic channel.</summary>
    public static bool IsSensitive(string value) => ConvergedSensitiveValueFilter.ContainsDiagnosticLeak(value);

    /// <summary>Checks authorized query data for credentials.</summary>
    internal static bool ContainsSecret(string value) => ConvergedSensitiveValueFilter.ContainsSecret(value);
}
