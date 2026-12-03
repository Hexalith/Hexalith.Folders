using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Testing.Time;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Testing.Tests.Unit;

public sealed class FixedTimeProviderTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(330)]
    [InlineData(-480)]
    public void BothClockInterfacesReturnTheExactSuppliedInstant(int offsetMinutes)
    {
        DateTimeOffset instant = new DateTimeOffset(2026, 9, 21, 12, 34, 56, TimeSpan.FromMinutes(offsetMinutes)).AddTicks(123);
        FixedTimeProvider provider = new(instant);
        IUtcClock clock = provider;
        TimeProvider timeProvider = provider;

        clock.UtcNow.EqualsExact(instant).ShouldBeTrue();
        timeProvider.GetUtcNow().EqualsExact(instant).ShouldBeTrue();
        clock.UtcNow.EqualsExact(instant).ShouldBeTrue();
        timeProvider.GetUtcNow().EqualsExact(instant).ShouldBeTrue();
    }
}
