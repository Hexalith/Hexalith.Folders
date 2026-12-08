namespace Hexalith.Folders.UI.E2E.Tests.StateLabels;

using Hexalith.Folders.UI.E2E.Tests.Fixtures;
using Hexalith.Folders.UI.E2E.Tests.Routes;

using Microsoft.Playwright;

using Shouldly;

using Xunit;

/// <summary>
/// Story 12.7-E — verifies real Chromium rendering of <c>/dev/redaction-gallery</c> so
/// <c>withheld</c> is visually, semantically, and accessibly distinct from <c>redacted</c>,
/// <c>unknown</c>, <c>missing</c>, and <c>visible</c>, renders a non-lock icon, exposes only
/// the validated canonical <c>pd8_v1_</c> correlation token via <c>SafeCopyId</c>, never leaks
/// raw <c>Value</c> text, and contains zero reveal promises or mutation controls.
/// </summary>
[Collection(PlaywrightCollection.Name)]
public sealed class RedactionGalleryE2ETests : IClassFixture<AspireConsoleHostFixture>, IAsyncLifetime
{
    private const string ExpectedSampleToken =
        "pd8_v1_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private readonly PlaywrightFixture _playwright;
    private readonly AspireConsoleHostFixture _host;
    private IBrowserContext? _context;
    private IPage? _page;

    /// <summary>
    /// Initializes a new instance of the <see cref="RedactionGalleryE2ETests"/> class.
    /// </summary>
    /// <param name="playwright">The shared Playwright Chromium fixture.</param>
    /// <param name="host">The console test host fixture.</param>
    public RedactionGalleryE2ETests(PlaywrightFixture playwright, AspireConsoleHostFixture host)
    {
        _playwright = playwright;
        _host = host;
    }

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _context = await _playwright.CreateAuthenticatedContextAsync(_host.BaseAddress).ConfigureAwait(false);
        _page = await _context.NewPageAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_page is not null)
        {
            await _page.CloseAsync().ConfigureAwait(false);
        }

        if (_context is not null)
        {
            await _context.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies that <c>/dev/redaction-gallery</c> renders <c>withheld</c> distinctly from <c>redacted</c>,
    /// <c>unknown</c>, <c>missing</c>, and <c>visible</c>, with a non-lock icon, PD8 non-reveal copy, and
    /// validated <c>SafeCopyId</c> correlation token.
    /// </summary>
    [Fact]
    public async Task RedactionGallery_RendersWithheldDistinctlyFromRedactedUnknownAndMissing_WithNonLockIconAndSafeCopyToken()
    {
        IPage page = Page;

        Uri target = new(_host.BaseAddress, ConsoleRoutes.RedactionGallery);
        IResponse? response = await BlazorCircuit.GotoAndWaitForFirstRenderAsync(
            page,
            target.ToString(),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        response.ShouldNotBeNull();
        response.Status.ShouldBeInRange(200, 399);

        ILocator pageRoot = page.Locator("[data-testid=\"console-page-redaction-gallery-root\"]");
        await pageRoot.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(true);

        // Verify all 5 disclosure states are rendered distinctly.
        ILocator visibleField = page.Locator("[data-testid=\"redacted-field\"][data-fc-disclosure=\"visible\"]");
        ILocator redactedField = page.Locator("[data-testid=\"redacted-field\"][data-fc-disclosure=\"redacted\"]");
        ILocator withheldField = page.Locator("[data-testid=\"redacted-field\"][data-fc-disclosure=\"withheld\"]");
        ILocator unknownField = page.Locator("[data-testid=\"redacted-field\"][data-fc-disclosure=\"unknown\"]");
        ILocator missingField = page.Locator("[data-testid=\"redacted-field\"][data-fc-disclosure=\"missing\"]");

        await withheldField.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible }).ConfigureAwait(true);

        (await visibleField.CountAsync().ConfigureAwait(true)).ShouldBe(1);
        (await redactedField.CountAsync().ConfigureAwait(true)).ShouldBe(1);
        (await withheldField.CountAsync().ConfigureAwait(true)).ShouldBe(1);
        (await unknownField.CountAsync().ConfigureAwait(true)).ShouldBe(1);
        (await missingField.CountAsync().ConfigureAwait(true)).ShouldBe(1);

        // Withheld uses a distinct non-lock icon, PD8 non-reveal copy, distinct aria-label, and SafeCopyId canonical token.
        (await withheldField.Locator("[data-fc-icon=\"withheld\"]").CountAsync().ConfigureAwait(true)).ShouldBe(1);
        (await withheldField.Locator("[data-fc-icon=\"lock\"]").CountAsync().ConfigureAwait(true)).ShouldBe(0);

        string withheldText = await withheldField.InnerTextAsync().ConfigureAwait(true);
        withheldText.ShouldContain("Withheld — no durable cleartext exists to reveal");
        withheldText.ShouldNotContain("example/value");

        string? withheldAria = await withheldField.GetAttributeAsync("aria-label").ConfigureAwait(true);
        withheldAria.ShouldBe("Example: Withheld — no durable cleartext exists to reveal");

        ILocator tokenCode = withheldField.Locator("[data-testid=\"redacted-field-correlation-token\"]");
        (await tokenCode.CountAsync().ConfigureAwait(true)).ShouldBe(1);
        (await tokenCode.InnerTextAsync().ConfigureAwait(true)).Trim().ShouldBe(ExpectedSampleToken);

        // Redacted uses lock icon, distinct policy-hiding copy, distinct aria-label, and no correlation token.
        (await redactedField.Locator("[data-fc-icon=\"lock\"]").CountAsync().ConfigureAwait(true)).ShouldBe(1);
        (await redactedField.Locator("[data-fc-icon=\"withheld\"]").CountAsync().ConfigureAwait(true)).ShouldBe(0);
        (await redactedField.Locator("[data-testid=\"redacted-field-correlation-token\"]").CountAsync().ConfigureAwait(true)).ShouldBe(0);

        string redactedText = await redactedField.InnerTextAsync().ConfigureAwait(true);
        redactedText.ShouldContain("Hidden by tenant policy — durable value restricted for this audience");
        redactedText.ShouldNotContain("example/value");

        string? redactedAria = await redactedField.GetAttributeAsync("aria-label").ConfigureAwait(true);
        redactedAria.ShouldBe("Example: Hidden by tenant policy — durable value restricted for this audience");
        redactedAria.ShouldNotBe(withheldAria);

        // Unknown and Missing have zero icons, distinct text/aria-labels, and never leak raw Value.
        (await unknownField.Locator("[data-fc-icon]").CountAsync().ConfigureAwait(true)).ShouldBe(0);
        (await missingField.Locator("[data-fc-icon]").CountAsync().ConfigureAwait(true)).ShouldBe(0);

        string unknownText = await unknownField.InnerTextAsync().ConfigureAwait(true);
        string missingText = await missingField.InnerTextAsync().ConfigureAwait(true);
        unknownText.ShouldContain("Unknown");
        unknownText.ShouldNotContain("example/value");
        missingText.ShouldContain("Not recorded");
        missingText.ShouldNotContain("example/value");

        string? unknownAria = await unknownField.GetAttributeAsync("aria-label").ConfigureAwait(true);
        string? missingAria = await missingField.GetAttributeAsync("aria-label").ConfigureAwait(true);
        unknownAria.ShouldNotBe(withheldAria);
        missingAria.ShouldNotBe(withheldAria);
        unknownAria.ShouldNotBe(missingAria);

        // Visible displays its disclosed value.
        (await visibleField.InnerTextAsync().ConfigureAwait(true)).ShouldContain("acme/widgets");

        // Zero reveal promises and strictly read-only console (zero forms, dialogs, or mutation affordances).
        string rootText = await pageRoot.InnerTextAsync().ConfigureAwait(true);
        rootText.ShouldNotContain("can reveal", Case.Insensitive);
        rootText.ShouldNotContain("unseal", Case.Insensitive);
        rootText.ShouldNotContain("example/value", Case.Sensitive);

        (await page.Locator("form").CountAsync().ConfigureAwait(true)).ShouldBe(0);
        (await page.Locator("fluent-dialog").CountAsync().ConfigureAwait(true)).ShouldBe(0);
        (await page.Locator("[data-fc-command]").CountAsync().ConfigureAwait(true)).ShouldBe(0);
        (await page.Locator("[data-fc-mutation]").CountAsync().ConfigureAwait(true)).ShouldBe(0);
    }

    private IPage Page => _page
        ?? throw new InvalidOperationException("The Playwright page has not completed InitializeAsync.");
}
