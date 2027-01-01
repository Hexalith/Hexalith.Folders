namespace Hexalith.Folders.UI.E2E.Tests.Smoke;

using Hexalith.Folders.UI.E2E.Tests.Fixtures;
using Hexalith.Folders.UI.E2E.Tests.Routes;

using Microsoft.Playwright;

using Shouldly;

using Xunit;

/// <summary>
/// Drives a server-handled interaction on the folder discovery page after the Blazor Server circuit has connected.
/// Proves the live circuit receives the input and the click and performs the server-side navigation to the folder
/// detail route.
/// </summary>
[Collection(PlaywrightCollection.Name)]
public sealed class FolderNavigationInteractionTests : IClassFixture<InteractiveConsoleHostFixture>, IAsyncLifetime
{
    private const string FolderId = "folder-e2e-1";

    private readonly PlaywrightFixture _playwright;
    private readonly InteractiveConsoleHostFixture _host;
    private IBrowserContext? _context;
    private IPage? _page;

    public FolderNavigationInteractionTests(PlaywrightFixture playwright, InteractiveConsoleHostFixture host)
    {
        _playwright = playwright;
        _host = host;
    }

    public async ValueTask InitializeAsync()
    {
        _context = await _playwright.CreateAuthenticatedContextAsync(_host.BaseAddress).ConfigureAwait(false);
        _page = await _context.NewPageAsync().ConfigureAwait(false);
    }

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

    [Fact]
    public async Task OpenFolder_AfterTheCircuitConnects_NavigatesToTheFolderDetail()
    {
        _page.ShouldNotBeNull();

        IResponse? response = await BlazorCircuit.GotoAndWaitForFirstRenderAsync(
            _page,
            new Uri(_host.BaseAddress, ConsoleRoutes.Folders).ToString(),
            TestContext.Current.CancellationToken);
        response.ShouldNotBeNull();
        response.Status.ShouldBeInRange(200, 399);

        bool shellStylesLoaded = await _page.EvaluateAsync<bool>("""
            () => {
                const appStyles = [...document.styleSheets].find(
                    sheet => sheet.href && new URL(sheet.href).pathname === '/Hexalith.Folders.UI.styles.css');
                return !!appStyles && [...appStyles.cssRules].some(rule =>
                    rule instanceof CSSImportRule &&
                    rule.href.startsWith('_content/Hexalith.FrontComposer.Shell/') &&
                    rule.styleSheet?.cssRules.length > 0);
            }
            """);
        shellStylesLoaded.ShouldBeTrue("the console stylesheet must load the FrontComposer Shell rules");

        ILocator folderId = _page.GetByTestId("console-page-folders-id-input").GetByRole(AriaRole.Textbox);
        ILocator openFolder = _page.GetByTestId("console-page-folders-open");
        // Wait for the controls on this page to become interactive before sending Tab.
        await Assertions.Expect(folderId).ToBeEnabledAsync();
        await Assertions.Expect(openFolder).ToHaveJSPropertyAsync("tabIndex", 0);
        (await openFolder.GetAttributeAsync("disabled")).ShouldBeNull();
        await Assertions.Expect(openFolder).ToBeDisabledAsync();
        await folderId.PressAsync("Tab");
        await Assertions.Expect(openFolder).ToBeFocusedAsync();
        await folderId.FillAsync(FolderId);
        await Assertions.Expect(openFolder).ToBeEnabledAsync();
        await openFolder.ClickAsync();

        // Blazor updates the DOM and address in the existing document, without requiring another page load.
        await _page.GetByTestId("console-page-folder-detail-root")
            .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
        await Assertions.Expect(_page).ToHaveURLAsync(new Uri(_host.BaseAddress, ConsoleRoutes.FolderDetail(FolderId)).ToString());
        (await _page.Locator("h1").CountAsync()).ShouldBe(1);
    }
}
