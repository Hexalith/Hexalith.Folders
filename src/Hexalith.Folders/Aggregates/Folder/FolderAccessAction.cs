using Hexalith.Folders.Aggregates.Organization;

namespace Hexalith.Folders.Aggregates.Folder;

public static class FolderAccessAction
{
    private static readonly HashSet<string> SupportedValues = new(StringComparer.Ordinal)
    {
        "configure_provider_binding",
        "create_repository_backed_folder",
        "bind_repository",
        "configure_branch_ref_policy",
        "manage_folder_access",
        "archive_folder",
        "prepare_workspace",
        "lock_workspace",
        "read_workspace_lock",
        "read_workspace_status",
        "read_workspace_cleanup_status",
        "read_metadata",
        "read_branch_ref_policy",
        "read_context_search",
        "read_file_content",
        "mutate_files",
        "commit",
        "query_status",
        "query_audit",
        "view_operations_console",
    };

    public static bool IsSupported(string? value)
        => !string.IsNullOrWhiteSpace(value)
            && string.Equals(value, value.Trim(), StringComparison.Ordinal)
            && SupportedValues.Contains(value);

    /// <summary>Checks an action for malformed Unicode using the same rules as organization ACLs.</summary>
    /// <param name="value">The candidate action token.</param>
    /// <returns>Whether the token contains controls, invisible formatting, unpaired surrogates, or non-ASCII separators.</returns>
    internal static bool ContainsDisallowedControlOrFormatCharacters(string? value)
        => OrganizationAclAction.ContainsDisallowedControlOrFormatCharacters(value);
}
