using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Testing.Paths;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Aggregates.Folder;

public sealed class WorkspacePathPolicyValidatorTests
{
    [Theory]
    [InlineData("metadata_only\n")]
    [InlineData("metadata_only\r\n")]
    public void PathPolicyClassShouldRejectTrailingControlCharacters(string pathPolicyClass)
    {
        WorkspacePathPolicyResult result = WorkspacePathPolicyValidator.Validate(
            CanonicalPathTestData.Default(pathPolicyClass));
        result.IsAccepted.ShouldBeFalse();
    }

    [Fact]
    public void CanonicalWorkspaceRelativePathShouldBeAcceptedWithDigestEvidence()
    {
        WorkspacePathPolicyResult result = WorkspacePathPolicyValidator.Validate(
            CanonicalPathTestData.Default());

        result.IsAccepted.ShouldBeTrue();
        result.Decision.ShouldBe(WorkspacePathPolicyDecision.Accepted);
        result.PathMetadataDigest.ShouldNotBeNullOrWhiteSpace();
        result.PathPolicyClass.ShouldBe("tenant_sensitive_document");
    }

    public static TheoryData<string, WorkspacePathPolicyDecision> UnsafeValidatorRows() => new(CanonicalPathTestData.UnsafeValidatorPaths);

    [Theory]
    [MemberData(nameof(UnsafeValidatorRows))]
    public void UnsafeNormalizedPathShouldBeDeniedWithoutPathEcho(
        string normalizedPath,
        WorkspacePathPolicyDecision expectedDecision)
    {
        WorkspacePathPolicyResult result = WorkspacePathPolicyValidator.Validate(
            CanonicalPathTestData.Unsafe(normalizedPath));

        result.IsAccepted.ShouldBeFalse();
        result.Decision.ShouldBe(expectedDecision);
        result.UnsafePath.ShouldBeNull();
    }

    [Theory]
    [InlineData("safe/name.txt")]
    [InlineData("safe\\name.txt")]
    [InlineData("safe\u200dname.txt")]
    public void UnsafeDisplayNameShouldBeDeniedWithoutPathEcho(string displayName)
    {
        WorkspacePathPolicyResult result = WorkspacePathPolicyValidator.Validate(
            CanonicalPathTestData.WithDisplayName("docs/readme.md", displayName));

        result.IsAccepted.ShouldBeFalse();
        result.UnsafePath.ShouldBeNull();
    }

    [Fact]
    public void NonNfcInputShouldBeDeniedAsNormalizationAmbiguity()
    {
        string nonNfc = "docs/cafe\u0301.txt";

        WorkspacePathPolicyResult result = WorkspacePathPolicyValidator.Validate(
            CanonicalPathTestData.WithDisplayName(nonNfc, "cafe.txt"));

        result.IsAccepted.ShouldBeFalse();
        result.Decision.ShouldBe(WorkspacePathPolicyDecision.UnicodeNormalizationAmbiguity);
    }

    [Fact]
    public void InvisibleFormatCharactersShouldBeDenied()
    {
        WorkspacePathPolicyResult result = WorkspacePathPolicyValidator.Validate(
            CanonicalPathTestData.WithDisplayName("docs/readme\u200b.md", "readme.md"));

        result.IsAccepted.ShouldBeFalse();
        result.Decision.ShouldBe(WorkspacePathPolicyDecision.InvisibleCharacter);
    }

    [Fact]
    public void OverLengthPathAndDisplayNameShouldBeDenied()
    {
        WorkspacePathPolicyValidator.Validate(
                CanonicalPathTestData.Unsafe(new string('a', 513)))
            .Decision
            .ShouldBe(WorkspacePathPolicyDecision.OverLength);

        WorkspacePathPolicyValidator.Validate(
                CanonicalPathTestData.WithDisplayName("docs/readme.md", new string('a', 129)))
            .Decision
            .ShouldBe(WorkspacePathPolicyDecision.InvalidDisplayName);
    }
}
