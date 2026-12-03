using System.Security.Cryptography;
using System.Text;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Testing.Paths;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Testing.Tests.Unit;

public sealed class CanonicalPathTestDataTests
{
    [Fact]
    public void MetadataFixturesPreserveEveryField()
    {
        CanonicalPathTestData.Default()
            .ShouldBe(new PathMetadata("docs/readme.md", "readme.md", "tenant_sensitive_document", "NFC"));
        CanonicalPathTestData.Default("metadata_only\n")
            .ShouldBe(new PathMetadata("docs/readme.md", "readme.md", "metadata_only\n", "NFC"));
        CanonicalPathTestData.Derived("src/folder/café.txt", "content_allowed")
            .ShouldBe(new PathMetadata("src/folder/café.txt", "café.txt", "content_allowed", "NFC"));
        CanonicalPathTestData.Derived("docs/")
            .ShouldBe(new PathMetadata("docs/", "", "tenant_sensitive_document", "NFC"));
        CanonicalPathTestData.Derived("docs\\mixed.txt")
            .ShouldBe(new PathMetadata("docs\\mixed.txt", "docs\\mixed.txt", "tenant_sensitive_document", "NFC"));
        CanonicalPathTestData.Unsafe("docs/cafe\u0301.txt")
            .ShouldBe(new PathMetadata("docs/cafe\u0301.txt", "safe-name.txt", "tenant_sensitive_document", "NFC"));
        CanonicalPathTestData.WithDisplayName("../secret.txt", "readme.md")
            .ShouldBe(new PathMetadata("../secret.txt", "readme.md", "tenant_sensitive_document", "NFC"));
    }

    [Fact]
    public void UnsafeCaseSetsKeepTheirExactRowsAndValidatorDecisions()
    {
        // Fingerprints of the original ordered InlineData rows, including distinctions such as
        // U+200B in mutation vs U+200D in context, and the decision for every validator row.
        CanonicalPathTestData.UnsafeValidatorPaths.Count.ShouldBe(18);
        Fingerprint(CanonicalPathTestData.UnsafeValidatorPaths.Select(row => $"{row.Path}|{row.Decision}"))
            .ShouldBe("27EC214D23B23A535D34C681C0141C9A803B88117FCD590EAFEF8144633CF446");

        CanonicalPathTestData.UnsafeMutationPaths.Count.ShouldBe(10);
        Fingerprint(CanonicalPathTestData.UnsafeMutationPaths)
            .ShouldBe("43028705B3CB49301B8CB926A93DEDA087788CF1198063AF72E0B2FA0A32B7CB");

        CanonicalPathTestData.UnsafeContextPaths.Count.ShouldBe(8);
        Fingerprint(CanonicalPathTestData.UnsafeContextPaths)
            .ShouldBe("B6CF80ACA53478E0CB22428C67915AC12D7272B365F7608E42B30BC120316946");
    }

    private static string Fingerprint(IEnumerable<string> rows)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', rows))));
}
