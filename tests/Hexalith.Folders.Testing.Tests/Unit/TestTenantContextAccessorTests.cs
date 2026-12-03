using Hexalith.Folders.Authorization;
using Hexalith.Folders.Testing.Authentication;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Testing.Tests.Unit;

public sealed class TestTenantContextAccessorTests
{
    [Theory]
    [InlineData("tenant-a", "user-a")]
    [InlineData(null, "user-a")]
    [InlineData("tenant-a", null)]
    [InlineData("", " ")]
    [InlineData(" tenant-a ", " user-a ")]
    public void ReportsIdentityWithoutNormalization(string? tenantId, string? principalId)
    {
        ITenantContextAccessor context = new TestTenantContextAccessor(tenantId, principalId);

        context.AuthoritativeTenantId.ShouldBe(tenantId);
        context.PrincipalId.ShouldBe(principalId);
    }

    [Fact]
    public void ReportsTheUpdatedIdentityAfterSwitchingCallers()
    {
        TestTenantContextAccessor context = new("tenant-a", "user-a");

        context.Set("tenant-b", "");
        context.AuthoritativeTenantId.ShouldBe("tenant-b");
        context.PrincipalId.ShouldBe("");

        context.Set(null, "user-b");
        context.AuthoritativeTenantId.ShouldBeNull();
        context.PrincipalId.ShouldBe("user-b");
    }
}
