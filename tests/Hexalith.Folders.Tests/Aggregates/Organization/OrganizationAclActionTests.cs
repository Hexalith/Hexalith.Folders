using Hexalith.Folders.Aggregates.Organization;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Aggregates.Organization;

/// <summary>Unit tests for <see cref="OrganizationAclAction"/> syntax, format-character, and catalog guards.</summary>
public sealed class OrganizationAclActionTests
{
    /// <summary>Verifies every supported canonical action passes syntax, character, and catalog checks.</summary>
    /// <param name="action">The supported canonical action token.</param>
    [Theory]
    [InlineData("create_folder")]
    [InlineData("create_repository_backed_folder")]
    [InlineData("bind_repository")]
    [InlineData("configure_branch_ref_policy")]
    [InlineData("configure_provider_binding")]
    [InlineData("provider_readiness_read")]
    [InlineData("manage_folder_access")]
    [InlineData("manage_organization_acl")]
    [InlineData("prepare_workspace")]
    [InlineData("lock_workspace")]
    [InlineData("read_metadata")]
    [InlineData("read_branch_ref_policy")]
    [InlineData("read_context_search")]
    [InlineData("read_file_content")]
    [InlineData("mutate_files")]
    [InlineData("commit")]
    [InlineData("query_status")]
    [InlineData("query_audit")]
    [InlineData("view_operations_console")]
    public void SupportedCanonicalActionsShouldBeAccepted(string action)
    {
        OrganizationAclAction.ContainsDisallowedControlOrFormatCharacters(action).ShouldBeFalse();
        OrganizationAclAction.HasValidSyntax(action).ShouldBeTrue();
        OrganizationAclAction.IsSupported(action).ShouldBeTrue();
    }

    /// <summary>Verifies well-formed unknown canonical actions satisfy syntax checks but fail catalog lookup.</summary>
    /// <param name="action">The well-formed unknown canonical action token.</param>
    [Theory]
    [InlineData("delete_repository")]
    [InlineData("unknown_action")]
    [InlineData("action_v2")]
    public void UnknownWellFormedCanonicalActionsShouldHaveValidSyntaxButNotBeSupported(string action)
    {
        OrganizationAclAction.ContainsDisallowedControlOrFormatCharacters(action).ShouldBeFalse();
        OrganizationAclAction.HasValidSyntax(action).ShouldBeTrue();
        OrganizationAclAction.IsSupported(action).ShouldBeFalse();
    }

    /// <summary>Verifies invisible Unicode format characters and control characters are flagged as disallowed.</summary>
    /// <param name="action">The malformed action token containing control or invisible format characters.</param>
    [Theory]
    [InlineData("create_folder\u200B")]
    [InlineData("\u200Bcreate_folder")]
    [InlineData("create\u200B_folder")]
    [InlineData("\uFEFFcreate_folder")]
    [InlineData("create_folder\uFEFF")]
    [InlineData("create_folder\u200C")]
    [InlineData("create_folder\u200D")]
    [InlineData("create_folder\u200E")]
    [InlineData("\u202Ecreate_folder")]
    [InlineData("create_folder\u0000")]
    [InlineData("create_folder\u0001")]
    [InlineData("create_folder\n")]
    [InlineData("create_folder\r\n")]
    [InlineData("create_folder\t")]
    [InlineData("create_folder\u007F")]
    [InlineData("create_folder\U000E0001")]
    [InlineData("create_folder\u2028")]
    [InlineData("create_folder\u2029")]
    [InlineData("create_folder\u00A0")]
    [InlineData("create_folder\u202F")]
    [InlineData("create_folder\u3000")]
    public void ActionsWithControlOrInvisibleFormatCharactersShouldBeRejectedByGuards(string action)
    {
        OrganizationAclAction.ContainsDisallowedControlOrFormatCharacters(action).ShouldBeTrue();
        OrganizationAclAction.HasValidSyntax(action).ShouldBeFalse();
        OrganizationAclAction.IsSupported(action).ShouldBeFalse();
    }

    /// <summary>Verifies unpaired UTF-16 high and low surrogates are rejected as disallowed characters.</summary>
    [Fact]
    public void ActionsWithUnpairedSurrogatesShouldBeRejectedByGuards()
    {
        // Construct unpaired surrogates in IL (UTF-16) rather than [InlineData] attribute metadata (UTF-8).
        string[] actions =
        [
            "\uD800",
            "\uDC00",
            "create_folder\uD800",
            "create_folder\uDC00",
            "\uDC00\uD800",
        ];

        foreach (string action in actions)
        {
            action.Any(char.IsSurrogate).ShouldBeTrue();
            OrganizationAclAction.ContainsDisallowedControlOrFormatCharacters(action).ShouldBeTrue();
            OrganizationAclAction.HasValidSyntax(action).ShouldBeFalse();
            OrganizationAclAction.IsSupported(action).ShouldBeFalse();
        }
    }

    /// <summary>Verifies printable non-canonical, empty, whitespace, and null inputs fail syntax without triggering control/format flags.</summary>
    /// <param name="action">The non-canonical or blank action token.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" create_folder")]
    [InlineData("create_folder ")]
    [InlineData("read file content")]
    [InlineData("Read_File_Content")]
    [InlineData("read-file-content")]
    [InlineData("1_create_folder")]
    [InlineData("_create_folder")]
    public void NonCanonicalOrBlankPrintableActionsShouldFailSyntaxWithoutControlOrFormatFlag(string? action)
    {
        OrganizationAclAction.ContainsDisallowedControlOrFormatCharacters(action).ShouldBeFalse();
        OrganizationAclAction.HasValidSyntax(action).ShouldBeFalse();
        OrganizationAclAction.IsSupported(action).ShouldBeFalse();
    }
}
