using Hexalith.Folders.Projections.TenantAccess;

namespace Hexalith.Folders.Testing.Time;

/// <summary>Provides the same supplied instant on every read.</summary>
/// <param name="utcNow">The instant to return without adjusting its offset.</param>
public sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider, IUtcClock
{
    /// <inheritdoc />
    public DateTimeOffset UtcNow => utcNow;

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => UtcNow;
}
