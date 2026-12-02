using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Hexalith.Folders.Aggregates.Organization;

/// <summary>Validates canonical organization ACL action tokens.</summary>
public static partial class OrganizationAclAction
{
    private static readonly HashSet<string> SupportedValues = new(StringComparer.Ordinal)
    {
        "create_folder",
        "create_repository_backed_folder",
        "bind_repository",
        "configure_branch_ref_policy",
        "configure_provider_binding",
        "provider_readiness_read",
        "manage_folder_access",
        "manage_organization_acl",
        "prepare_workspace",
        "lock_workspace",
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

    /// <summary>
    /// Determines whether <paramref name="value"/> is a supported canonical organization ACL action.
    /// </summary>
    /// <param name="value">The candidate action token.</param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="value"/> satisfies canonical lower-snake-case syntax
    /// and is in the supported organization ACL action catalog; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool IsSupported(string? value)
        => HasValidSyntax(value)
            && SupportedValues.Contains(value!);

    /// <summary>
    /// Determines whether <paramref name="value"/> conforms to the canonical lower-snake-case action grammar
    /// (<c>\A[a-z][a-z0-9_]*\z</c>) without surrounding whitespace, control characters, or invisible format characters.
    /// </summary>
    /// <param name="value">The candidate action token.</param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="value"/> has valid canonical syntax; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool HasValidSyntax(string? value)
        => value is not null
            && CanonicalActionPattern().IsMatch(value);

    /// <summary>
    /// Determines whether <paramref name="value"/> contains any Unicode control character, invisible format
    /// character (such as ZWSP <c>U+200B</c>, ZWNJ <c>U+200C</c>, ZWJ <c>U+200D</c>, or BOM <c>U+FEFF</c>),
    /// unpaired UTF-16 surrogate, Unicode line or paragraph separator (<c>U+2028</c>, <c>U+2029</c>), or
    /// non-ASCII space separator (such as NBSP <c>U+00A0</c>).
    /// </summary>
    /// <param name="value">The candidate action token.</param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="value"/> is non-empty and contains a disallowed control,
    /// invisible format, unpaired surrogate, or non-ASCII separator character; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool ContainsDisallowedControlOrFormatCharacters(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        for (int index = 0; index < value.Length;)
        {
            if (!Rune.TryGetRuneAt(value, index, out Rune rune))
            {
                return true;
            }

            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            if (Rune.IsControl(rune)
                || category is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                || (category == UnicodeCategory.SpaceSeparator && rune.Value != 0x20)
                || rune.Value is 0x200B or 0x200C or 0x200D or 0xFEFF)
            {
                return true;
            }

            index += rune.Utf16SequenceLength;
        }

        return false;
    }

    [GeneratedRegex("\\A[a-z][a-z0-9_]*\\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex CanonicalActionPattern();
}
