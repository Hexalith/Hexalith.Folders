using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.EventStoreExtensions.Confidentiality;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.EventStore.Tests;

public sealed class ConfidentialValueTokenizerTests
{
    // Fixture-only key bytes 00 through 1f and a separately computed Python hmac/struct vector.
    private static readonly byte[] _fixtureKey = [.. Enumerable.Range(0, 32).Select(static n => (byte)n)];
    private const string KnownToken = "pd8_v1_0eefebedc080bb550717ad5584077dfc0a621431c8df65649cc55b0bd7e13d4e";

    [Fact]
    public void V1KnownAnswerUsesNfcAndFullLengthSha256()
    {
        ConfidentialCorrelationToken token = Tokenize("Cafe\u0301 🔒");
        token.Value.ShouldBe(KnownToken);
        Tokenize("Caf\u00e9 🔒").ShouldBe(token);
        token.Value.Length.ShouldBe(71);
        token.ToString().ShouldBe(nameof(ConfidentialCorrelationToken));
    }

    [Fact]
    public void AsciiStillTokenizesAndUnicodeRequiresNormalizationSupport()
    {
        Tokenize("fixture").Value.ShouldBe("pd8_v1_a5a67cc1255aed05f0c7e2a610d3064d75dc5abb79bf86eba596f73047727b59");
        if ("e\u0301".IsNormalized())
        {
            const string expected = "Unicode normalization is unavailable for tokenization.";
            Should.Throw<InvalidOperationException>(() => Tokenize("Cafe\u0301 🔒")).Message.ShouldBe(expected);
            Should.Throw<InvalidOperationException>(() => Tokenize("Caf\u00e9 🔒")).Message.ShouldBe(expected);
        }
        else
        {
            Tokenize("Cafe\u0301 🔒").Value.ShouldBe(KnownToken);
        }
    }

    [Fact]
    public void NormalizationCanExpandALongValue()
    {
        string value = new('\u0344', 600);
        string equivalent = string.Concat(Enumerable.Repeat("\u0308\u0301", 600));
        Tokenize(value).ShouldBe(Tokenize(equivalent));
    }

    [Theory]
    [InlineData("tenant-b", "repository.name", "Cafe\u0301 🔒")]
    [InlineData("Tenant-a", "repository.name", "Cafe\u0301 🔒")]
    [InlineData("tenant-a", "branch.name", "Cafe\u0301 🔒")]
    [InlineData("tenant-a", "Repository.name", "Cafe\u0301 🔒")]
    [InlineData("tenant-a", "repository.name", "cafe\u0301 🔒")]
    [InlineData("tenant-a", "repository.name", "Cafe\u0301 🔒 ")]
    [InlineData("tenant-a", "repository.name", "")]
    public void TenantFieldAndNormalizedValueEachContributeToTheToken(string tenant, string field, string value)
        => Tokenize(value, tenant, field).Value.ShouldNotBe(KnownToken);

    [Fact]
    public void TheFullKeyAndFieldBoundariesContributeToTheToken()
    {
        byte[] otherKey = [.. _fixtureKey];
        otherKey[^1] ^= 1;
        ConfidentialValueTokenizer.Tokenize("tenant-a", "repository.name", "Cafe\u0301 🔒", otherKey).Value.ShouldNotBe(KnownToken);
        Tokenize("release", field: "repository|main").ShouldNotBe(Tokenize("main|release", field: "repository"));
        Tokenize("\0").ShouldNotBe(Tokenize(string.Empty));
    }

    [Fact]
    public void CanonicalTokenRoundTripsAndCannotBeReassigned()
    {
        ConfidentialCorrelationToken.TryParse(KnownToken, out ConfidentialCorrelationToken? parsed).ShouldBeTrue();
        parsed.ShouldBe(Tokenize("Caf\u00e9 🔒"));
        typeof(ConfidentialCorrelationToken).GetProperty(nameof(ConfidentialCorrelationToken.Value))!.CanWrite.ShouldBeFalse();
    }

    [Fact]
    public void ParserRejectsUnknownVersionsAndNoncanonicalEncodings()
    {
        foreach (string? malformed in new[]
        {
            null, string.Empty, KnownToken[..^1], KnownToken + "0", KnownToken + "\n", " " + KnownToken,
            "pd8_v2_" + KnownToken[7..], "PD8_v1_" + KnownToken[7..], KnownToken[..^1] + "g", KnownToken[..^1] + "E",
        })
        {
            ConfidentialCorrelationToken.TryParse(malformed, out ConfidentialCorrelationToken? token).ShouldBeFalse();
            token.ShouldBeNull();
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public void MissingOrWrongSizeTenantKeyDoesNotFallBack(int size)
        => Should.Throw<ArgumentException>(() => ConfidentialValueTokenizer.Tokenize("tenant-a", "repository.name", "fixture", new byte[size]))
            .ParamName.ShouldBe("tenantKey");

    [Fact]
    public void MalformedOrOversizedInputDoesNotExposeTheSuppliedValue()
    {
        const string sentinel = "pd8-unit-sentinel";
        string malformed = sentinel + (char)0xd800;
        ArgumentException badValue = Should.Throw<ArgumentException>(() => Tokenize(malformed));
        badValue.ParamName.ShouldBe("value");
        badValue.InnerException.ShouldBeNull();
        badValue.ToString().Contains(sentinel, StringComparison.Ordinal).ShouldBeFalse();

        ArgumentException badTenant = Should.Throw<ArgumentException>(() => Tokenize("fixture", malformed));
        badTenant.ParamName.ShouldBe("tenantId");
        badTenant.InnerException.ShouldBeNull();
        badTenant.ToString().Contains(sentinel, StringComparison.Ordinal).ShouldBeFalse();

        string maxLengthValue = sentinel.PadRight(16_384, 'x');
        Tokenize(maxLengthValue).Value.Length.ShouldBe(71);
        ArgumentException tooLarge = Should.Throw<ArgumentException>(() => Tokenize(maxLengthValue + "x"));
        tooLarge.ParamName.ShouldBe("value");
        tooLarge.ToString().Contains(sentinel, StringComparison.Ordinal).ShouldBeFalse();
    }

    [Fact]
    public void TenantAndFieldAreRequiredAndNullIsNotTheEmptyValue()
    {
        Should.Throw<ArgumentNullException>(() => Tokenize("fixture", null!)).ParamName.ShouldBe("tenantId");
        Should.Throw<ArgumentException>(() => Tokenize("fixture", field: " ")).ParamName.ShouldBe("canonicalFieldId");
        Should.Throw<ArgumentNullException>(() => Tokenize(null!)).ParamName.ShouldBe("value");
    }

    private static ConfidentialCorrelationToken Tokenize(string value, string tenant = "tenant-a", string field = "repository.name")
        => ConfidentialValueTokenizer.Tokenize(tenant, field, value, _fixtureKey);
}
