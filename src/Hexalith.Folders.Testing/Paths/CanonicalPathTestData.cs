using Hexalith.Folders.Aggregates.Folder;

namespace Hexalith.Folders.Testing.Paths;

/// <summary>Provides representative path metadata and the canonical unsafe-path test rows.</summary>
public static class CanonicalPathTestData
{
    private const string DefaultPolicyClass = "tenant_sensitive_document";

    /// <summary>Gets the validator inputs and their exact expected decisions.</summary>
    public static IReadOnlyList<(string Path, WorkspacePathPolicyDecision Decision)> UnsafeValidatorPaths { get; } =
        Array.AsReadOnly<(string, WorkspacePathPolicyDecision)>(
        [
            ("../secret.txt", WorkspacePathPolicyDecision.Traversal),
            ("/etc/passwd", WorkspacePathPolicyDecision.AbsolutePath),
            ("C:/temp/file.txt", WorkspacePathPolicyDecision.AbsolutePath),
            ("//server/share/file.txt", WorkspacePathPolicyDecision.AbsolutePath),
            ("docs\\readme.md", WorkspacePathPolicyDecision.MixedSeparators),
            ("docs//readme.md", WorkspacePathPolicyDecision.EmptySegment),
            ("docs/./readme.md", WorkspacePathPolicyDecision.DotSegment),
            ("docs/%2e%2e/secret.txt", WorkspacePathPolicyDecision.PercentDotSegmentSmuggling),
            ("docs/%2E/secret.txt", WorkspacePathPolicyDecision.PercentDotSegmentSmuggling),
            ("docs%2fsecret.txt", WorkspacePathPolicyDecision.WorkspaceRootEscape),
            ("docs/con.txt", WorkspacePathPolicyDecision.ReservedPlatformName),
            ("docs/NUL.md", WorkspacePathPolicyDecision.ReservedPlatformName),
            ("docs/lpt9", WorkspacePathPolicyDecision.ReservedPlatformName),
            ("docs/name .txt", WorkspacePathPolicyDecision.TrailingSpaceOrDotAmbiguity),
            ("docs/name./file.txt", WorkspacePathPolicyDecision.TrailingSpaceOrDotAmbiguity),
            ("docs/", WorkspacePathPolicyDecision.EmptySegment),
            ("docs/secret\u0001.txt", WorkspacePathPolicyDecision.ControlCharacter),
            ("docs/Ａ-folder.txt", WorkspacePathPolicyDecision.UnicodeNormalizationAmbiguity),
        ]);

    /// <summary>Gets the unsafe inputs exercised by workspace mutation tests.</summary>
    public static IReadOnlyList<string> UnsafeMutationPaths { get; } = Array.AsReadOnly<string>(
    [
        "../secret.txt",
        "/absolute.txt",
        "docs\\mixed.txt",
        "docs/%2e%2e/secret.txt",
        "docs%2fsecret.txt",
        "docs/NUL.md",
        "docs/",
        "docs/name .txt",
        "docs/readme\u200b.md",
        "docs/cafe\u0301.txt",
    ]);

    /// <summary>Gets the unsafe inputs exercised by context query tests.</summary>
    public static IReadOnlyList<string> UnsafeContextPaths { get; } = Array.AsReadOnly<string>(
    [
        "../secret.txt",
        "/absolute.txt",
        "docs\\mixed.txt",
        "docs/%2e%2e/secret.txt",
        "docs%2fsecret.txt",
        "docs/NUL.md",
        "docs/readme\u200d.md",
        "docs/cafe\u0301.txt",
    ]);

    /// <summary>Creates the default readme fixture.</summary>
    /// <param name="pathPolicyClass">The policy class stored in the metadata.</param>
    /// <returns>The default path metadata.</returns>
    public static PathMetadata Default(string pathPolicyClass = DefaultPolicyClass)
        => WithDisplayName("docs/readme.md", "readme.md", pathPolicyClass);

    /// <summary>Creates metadata with the last slash-delimited segment as the display name.</summary>
    /// <param name="path">The path to preserve verbatim.</param>
    /// <param name="pathPolicyClass">The policy class stored in the metadata.</param>
    /// <returns>The metadata with the derived display name.</returns>
    public static PathMetadata Derived(string path, string pathPolicyClass = DefaultPolicyClass)
    {
        ArgumentNullException.ThrowIfNull(path);
        return WithDisplayName(path, path.Split('/')[^1], pathPolicyClass);
    }

    /// <summary>Creates unsafe-path input with a fixed, safe display name to isolate path validation.</summary>
    /// <param name="path">The path to preserve verbatim.</param>
    /// <returns>The unsafe-path test metadata.</returns>
    public static PathMetadata Unsafe(string path)
        => WithDisplayName(path, "safe-name.txt");

    /// <summary>Creates metadata without interpreting or normalizing its path and display name.</summary>
    /// <param name="path">The path to preserve verbatim.</param>
    /// <param name="displayName">The display name to preserve verbatim.</param>
    /// <param name="pathPolicyClass">The policy class stored in the metadata.</param>
    /// <returns>The supplied metadata with the NFC declaration.</returns>
    public static PathMetadata WithDisplayName(string path, string displayName, string pathPolicyClass = DefaultPolicyClass)
        => new(path, displayName, pathPolicyClass, "NFC");
}
