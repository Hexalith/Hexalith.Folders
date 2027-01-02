using Hexalith.Folders.UI.E2E.Tests.Fixtures;

using Xunit;

[assembly: AssemblyFixture(typeof(PlaywrightFixture))]

namespace Hexalith.Folders.UI.E2E.Tests.Fixtures;

/// <summary>
/// Registers <see cref="PlaywrightFixture"/> as an xUnit v3 assembly fixture so all read-only UI E2E test
/// classes share one browser launch while executing in parallel.
/// </summary>
public static class PlaywrightCollection
{
    public const string Name = "Playwright";
}
