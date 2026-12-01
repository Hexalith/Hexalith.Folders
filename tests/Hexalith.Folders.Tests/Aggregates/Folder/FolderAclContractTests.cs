using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Contracts.Commands.Models;

using Shouldly;

using Xunit;

using ContractsGrantFolderAccess = Hexalith.Folders.Contracts.Commands.GrantFolderAccess;
using ContractsRevokeFolderAccess = Hexalith.Folders.Contracts.Commands.RevokeFolderAccess;

namespace Hexalith.Folders.Tests.Aggregates.Folder;

/// <summary>
/// Verifies <see cref="FolderAclContract.DeriveAclEntryId"/> legacy backward compatibility,
/// exact 128-character boundary handling, bounded overflow digest fallback, contract regex/length
/// conformance, and provable disjointness from Base64Url outputs.
/// </summary>
public sealed partial class FolderAclContractTests
{
    private const string ValidFolderId = "Opaque_Folder_01ARZ3NDEKTS";
    private const string ValidIdempotencyKey = "01ARZ3NDEKTSV4RRFFQ69G5FCX";

    /// <summary>Short inputs preserve the exact legacy unpadded Base64Url encoding.</summary>
    /// <param name="principalKindToken">The principal-kind token.</param>
    /// <param name="principalId">The principal identifier.</param>
    /// <param name="permissionLevel">The REST permission level.</param>
    [Theory]
    [InlineData("user", "user-a", "read")]
    [InlineData("user", "User_Opaque_01ARZ3NDEKTSV4", "write")]
    [InlineData("group", "Group_Opaque_01ARZ3NDEKTSV", "read")]
    [InlineData("role", "Role_Opaque_01ARZ3NDEKTSV4", "administer")]
    [InlineData("delegated_service_agent", "Agent_Opaque_01ARZ3NDEKTSV", "administer")]
    public void DeriveAclEntryIdPreservesLegacyBase64UrlForShortInputs(
        string principalKindToken,
        string principalId,
        string permissionLevel)
    {
        string expected = LegacyBase64Url($"{principalKindToken}|{principalId}|{permissionLevel}");
        expected.Length.ShouldBeLessThanOrEqualTo(FolderAclContract.MaxAclEntryIdLength);

        string actual = FolderAclContract.DeriveAclEntryId(principalKindToken, principalId, permissionLevel);

        actual.ShouldBe(expected);
        actual.StartsWith("acl_", StringComparison.Ordinal).ShouldBeFalse();
    }

    /// <summary>
    /// A 96-byte UTF-8 tuple encodes to exactly 128 Base64Url characters and stays Base64Url;
    /// adding 1 byte (97 bytes -> 130 Base64Url characters) switches cleanly to the 68-character
    /// <c>acl_{sha256_lower_hex}</c> fallback.
    /// </summary>
    [Fact]
    public void DeriveAclEntryIdPreservesExact128CharBase64UrlBoundaryAndFallsBackOnOverflow()
    {
        // "user|" (5) + principalId (86) + "|read" (5) = 96 UTF-8 bytes => 128 Base64Url chars.
        string exactBoundaryPrincipal = "U" + new string('a', 85);
        string exactRaw = $"user|{exactBoundaryPrincipal}|read";
        Encoding.UTF8.GetByteCount(exactRaw).ShouldBe(96);

        string expectedBoundary = LegacyBase64Url(exactRaw);
        expectedBoundary.Length.ShouldBe(FolderAclContract.MaxAclEntryIdLength);

        string actualBoundary = FolderAclContract.DeriveAclEntryId("user", exactBoundaryPrincipal, "read");
        actualBoundary.ShouldBe(expectedBoundary);
        actualBoundary.Length.ShouldBe(128);
        OpaqueIdentifierPattern().IsMatch(actualBoundary).ShouldBeTrue();

        // "user|" (5) + principalId (87) + "|read" (5) = 97 UTF-8 bytes => 130 Base64Url chars (> 128).
        string overflowPrincipal = "U" + new string('a', 86);
        string overflowRaw = $"user|{overflowPrincipal}|read";
        Encoding.UTF8.GetByteCount(overflowRaw).ShouldBe(97);
        LegacyBase64Url(overflowRaw).Length.ShouldBe(130);

        string actualOverflow = FolderAclContract.DeriveAclEntryId("user", overflowPrincipal, "read");
        string expectedOverflow = $"acl_{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(overflowRaw)))}";

        actualOverflow.ShouldBe(expectedOverflow);
        actualOverflow.Length.ShouldBe(68);
        OpaqueIdentifierPattern().IsMatch(actualOverflow).ShouldBeTrue();
        LowerHexOverflowPattern().IsMatch(actualOverflow).ShouldBeTrue();
    }

    /// <summary>
    /// Across all principal kinds, permission levels, and subject lengths from 16 through 128 characters
    /// (including 80–128 character opaque subjects), every derived ACL entry ID satisfies the
    /// <c>GrantFolderAccess</c> and <c>RevokeFolderAccess</c> contract bounds and regex, is deterministic,
    /// and is distinct across distinct inputs.
    /// </summary>
    [Fact]
    public void DeriveAclEntryIdSatisfiesContractBoundsAndUniquenessAcrossAllKindsPermissionsAndLongSubjectRefs()
    {
        string[] kinds = ["user", "group", "role", "delegated_service_agent"];
        (string Level, FolderPermissionLevel EnumValue)[] permissions =
        [
            ("read", FolderPermissionLevel.Read),
            ("write", FolderPermissionLevel.Write),
            ("administer", FolderPermissionLevel.Administer),
        ];
        int[] subjectLengths = [16, 61, 62, 80, 81, 86, 87, 96, 100, 127, 128];

        HashSet<string> seen = new(StringComparer.Ordinal);
        int overflowCount = 0;
        int legacyCount = 0;

        foreach (string kind in kinds)
        {
            foreach ((string level, FolderPermissionLevel enumLevel) in permissions)
            {
                foreach (int length in subjectLengths)
                {
                    string subjectRef = BuildOpaqueSubject(length);
                    string raw = $"{kind}|{subjectRef}|{level}";
                    string legacy = LegacyBase64Url(raw);

                    string derived = FolderAclContract.DeriveAclEntryId(kind, subjectRef, level);
                    string derivedAgain = FolderAclContract.DeriveAclEntryId(kind, subjectRef, level);

                    derived.ShouldBe(derivedAgain);
                    seen.Add(derived).ShouldBeTrue($"Collision detected for ({kind}, len={length}, {level}).");

                    derived.Length.ShouldBeInRange(16, FolderAclContract.MaxAclEntryIdLength);
                    OpaqueIdentifierPattern().IsMatch(derived).ShouldBeTrue();

                    if (legacy.Length <= FolderAclContract.MaxAclEntryIdLength)
                    {
                        derived.ShouldBe(legacy);
                        derived.StartsWith("acl_", StringComparison.Ordinal).ShouldBeFalse();
                        legacyCount++;
                    }
                    else
                    {
                        derived.Length.ShouldBe(68);
                        LowerHexOverflowPattern().IsMatch(derived).ShouldBeTrue();
                        derived.ShouldBe($"acl_{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))}");
                        overflowCount++;
                    }

                    ContractsGrantFolderAccess grant = new(subjectRef, enumLevel, ValidFolderId, derived, ValidIdempotencyKey);
                    ContractsRevokeFolderAccess revoke = new(subjectRef, enumLevel, ValidFolderId, derived, ValidIdempotencyKey);
                    ValidateContract(grant).ShouldBeTrue();
                    ValidateContract(revoke).ShouldBeTrue();
                }
            }
        }

        legacyCount.ShouldBeGreaterThan(0);
        overflowCount.ShouldBeGreaterThan(0);
    }

    /// <summary>
    /// Proves the <c>acl_</c> fallback prefix can never be produced by Base64Url-encoding any valid UTF-8 string
    /// (and byte 0 <c>'i'</c> matches none of the valid principal-kind tokens).
    /// </summary>
    [Fact]
    public void DeriveAclEntryIdOverflowPrefixIsProvablyDisjointFromAnyUtf8Base64UrlOutput()
    {
        byte[] decodedPrefix = Convert.FromBase64String("acl/");
        decodedPrefix.ShouldBe([0x69, 0xC9, 0x7F]);

        UTF8Encoding strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        _ = Should.Throw<DecoderFallbackException>(() => strictUtf8.GetString(decodedPrefix));

        char firstByteAscii = (char)decodedPrefix[0];
        firstByteAscii.ShouldBe('i');
        foreach (FolderAccessPrincipalKind kind in Enum.GetValues<FolderAccessPrincipalKind>())
        {
            FolderAclContract.PrincipalKindToken(kind)[0].ShouldNotBe(firstByteAscii);
        }
    }

    /// <summary>
    /// Verifies that <see cref="FolderAclContract.DeriveAclEntryId"/> rejects null, empty, whitespace,
    /// and delimiter-injecting <c>'|'</c> inputs in every parameter instead of silently encoding or colliding.
    /// </summary>
    /// <param name="principalKindToken">The candidate principal-kind token.</param>
    /// <param name="principalId">The candidate principal identifier.</param>
    /// <param name="permissionLevel">The candidate permission level.</param>
    [Theory]
    [InlineData(null, "user-a", "read")]
    [InlineData("", "user-a", "read")]
    [InlineData("   ", "user-a", "read")]
    [InlineData("user", null, "read")]
    [InlineData("user", "", "read")]
    [InlineData("user", "   ", "read")]
    [InlineData("user", "user-a", null)]
    [InlineData("user", "user-a", "")]
    [InlineData("user", "user-a", "   ")]
    [InlineData("user|extra", "user-a", "read")]
    [InlineData("user", "user-a|read", "write")]
    [InlineData("user", "user-a", "read|write")]
    public void DeriveAclEntryIdRejectsNullWhitespaceAndDelimiterInjection(
        string? principalKindToken,
        string? principalId,
        string? permissionLevel)
    {
        _ = Should.Throw<ArgumentException>(() =>
            FolderAclContract.DeriveAclEntryId(principalKindToken!, principalId!, permissionLevel!));
    }

    private static string BuildOpaqueSubject(int length)
        => "Subj_" + new string('A', length - 5);

    private static string LegacyBase64Url(string value)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(value))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static bool ValidateContract(object instance)
    {
        List<ValidationResult> results = [];
        return Validator.TryValidateObject(instance, new ValidationContext(instance), results, validateAllProperties: true);
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_-]{15,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex OpaqueIdentifierPattern();

    [GeneratedRegex("^acl_[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex LowerHexOverflowPattern();
}
