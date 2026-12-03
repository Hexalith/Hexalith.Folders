using Hexalith.Folders.Authorization;
using Hexalith.Folders.Testing.Authentication;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Testing.Tests.Unit;

public sealed class TestClaimTransformEvidenceAccessorTests
{
    [Fact]
    public void GrantsOnlyEachRequestedActionWithTheSuppliedIdentity()
    {
        IEventStoreClaimTransformEvidenceAccessor accessor = new TestClaimTransformEvidenceAccessor("tenant-a", "user-a");

        EventStoreClaimTransformEvidence first = accessor.GetEvidence(" read_metadata ");
        first.IsPresent.ShouldBeTrue();
        first.Malformed.ShouldBeFalse();
        first.TenantId.ShouldBe("tenant-a");
        first.PrincipalId.ShouldBe("user-a");
        first.PermissionTokens.ShouldBe(["read_metadata"]);

        accessor.GetEvidence("READ_METADATA").PermissionTokens.ShouldBe(["READ_METADATA"]);
        first.PermissionTokens.ShouldBe(["read_metadata"]);
    }

    [Theory]
    [InlineData(null, "user-a")]
    [InlineData("", "user-a")]
    [InlineData(" ", "user-a")]
    [InlineData("tenant-a", null)]
    [InlineData("tenant-a", "")]
    [InlineData("tenant-a", " ")]
    public void RequiresBothIdentifiersForDefaultEvidence(string? tenantId, string? principalId)
    {
        var evidence = new TestClaimTransformEvidenceAccessor(tenantId, principalId).GetEvidence("read_metadata");

        evidence.IsPresent.ShouldBeFalse();
        evidence.Malformed.ShouldBeFalse();
        evidence.TenantId.ShouldBeNull();
        evidence.PrincipalId.ShouldBeNull();
        evidence.PermissionTokens.ShouldBeEmpty();
    }

    [Fact]
    public void ValidatesActionBeforeReturningMissingEvidence()
    {
        var accessor = new TestClaimTransformEvidenceAccessor(tenantId: null, principalId: null);

        Should.Throw<ArgumentNullException>(() => accessor.GetEvidence(null!)).ParamName.ShouldBe("actionToken");
        Should.Throw<ArgumentException>(() => accessor.GetEvidence(" ")).ParamName.ShouldBe("actionToken");
        Should.Throw<ArgumentException>(() => accessor.GetEvidence("")).ParamName.ShouldBe("actionToken");
        TestClaimTransformEvidenceAccessor.Missing.GetEvidence(null!).IsPresent.ShouldBeFalse();
    }

    [Fact]
    public void FixedPermissionEvidenceIgnoresTheRequestedActionWhenValidationIsDisabled()
    {
        var accessor = new TestClaimTransformEvidenceAccessor(
            "tenant-a", "user-a", [" read_metadata ", "", "read_metadata"], validateActionToken: false);

        EventStoreClaimTransformEvidence evidence = accessor.GetEvidence(null!);
        evidence.IsPresent.ShouldBeTrue();
        evidence.PermissionTokens.ShouldBe(["read_metadata"]);
        evidence.HasPermissionFor("mutate_files").ShouldBeFalse();

        new TestClaimTransformEvidenceAccessor("tenant-a", "user-a", [])
            .GetEvidence("mutate_files").PermissionTokens.ShouldBeEmpty();
    }

    [Fact]
    public void UnguardedEvidencePreservesTheIntentionalEmptyAndNullIdentifiers()
    {
        var accessor = new TestClaimTransformEvidenceAccessor("", null, requireIdentity: false, validateActionToken: false);

        EventStoreClaimTransformEvidence evidence = accessor.GetEvidence("");
        evidence.IsPresent.ShouldBeTrue();
        evidence.Malformed.ShouldBeFalse();
        evidence.TenantId.ShouldBe("");
        evidence.PrincipalId.ShouldBeNull();
        evidence.PermissionTokens.ShouldBeEmpty();
    }

    [Fact]
    public void LiveEvidenceReadsTheCurrentContextAndCanReplaceNullsWithEmptyIdentifiers()
    {
        TestTenantContextAccessor context = new(null, "user-a");
        var accessor = new TestClaimTransformEvidenceAccessor(
            context, requireIdentity: false, validateActionToken: false, coalesceNullIdentity: true);

        EventStoreClaimTransformEvidence first = accessor.GetEvidence("read_metadata");
        first.IsPresent.ShouldBeTrue();
        first.TenantId.ShouldBe("");
        first.PrincipalId.ShouldBe("user-a");

        context.Set("tenant-b", null);
        EventStoreClaimTransformEvidence second = accessor.GetEvidence("read_metadata");
        second.IsPresent.ShouldBeTrue();
        second.TenantId.ShouldBe("tenant-b");
        second.PrincipalId.ShouldBe("");
        second.PermissionTokens.ShouldBe(["read_metadata"]);
    }
}
