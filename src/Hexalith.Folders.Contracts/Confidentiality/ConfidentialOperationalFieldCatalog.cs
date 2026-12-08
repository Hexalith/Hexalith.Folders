using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace Hexalith.Folders.Contracts.Confidentiality;

/// <summary>
/// Defines the closed C9/PD8 catalog of canonical operational field identifiers eligible for
/// confidential classification.
/// </summary>
public static class ConfidentialOperationalFieldCatalog
{
    /// <summary>
    /// Canonical field identifier for repository names.
    /// </summary>
    public const string RepositoryName = "repository_name";

    /// <summary>
    /// Canonical field identifier for Git branch and ref names.
    /// </summary>
    public const string BranchRef = "branch_ref";

    /// <summary>
    /// Canonical field identifier for workspace and repository file paths.
    /// </summary>
    public const string FilePath = "file_path";

    /// <summary>
    /// Canonical field identifier for Git commit messages.
    /// </summary>
    public const string CommitMessage = "commit_message";

    /// <summary>
    /// Gets the canonical operational field identifiers in deterministic ordinal order.
    /// </summary>
    public static IReadOnlyList<string> CanonicalFieldIds { get; } =
    [
        BranchRef,
        CommitMessage,
        FilePath,
        RepositoryName,
    ];

    /// <summary>
    /// Gets the ordinal set of canonical operational field identifiers.
    /// </summary>
    public static IReadOnlySet<string> CanonicalFieldIdSet { get; } =
        CanonicalFieldIds.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Determines whether <paramref name="fieldId"/> is an exact canonical C9 operational field identifier.
    /// </summary>
    /// <param name="fieldId">The candidate field identifier.</param>
    /// <returns><see langword="true"/> if <paramref name="fieldId"/> is a canonical field identifier; otherwise <see langword="false"/>.</returns>
    public static bool IsCanonicalFieldId([NotNullWhen(true)] string? fieldId)
        => !string.IsNullOrEmpty(fieldId) && CanonicalFieldIdSet.Contains(fieldId);
}
