namespace Hexalith.Folders.Tests.Shared.AuditLeakage;

/// <summary>Inert input vectors shared by the path, indexing, display and adapter boundary tests.</summary>
internal static class UntrustedContentSamples
{
    internal static IEnumerable<string> Values =>
    [
        ";command", "name|command", "$(command)", "../outside", "file:stream:$DATA", "file\0name",
        "{{7*7}}", "${env}", "@(1+1)", "<script>", "javascript:alert(1)", "onload=alert(1)",
    ];
}
