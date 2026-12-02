namespace Hexalith.Folders.UI.E2E.Tests.Smoke;

using System.Collections.Concurrent;

using Hexalith.Folders.UI.E2E.Tests.Fixtures;
using Hexalith.Folders.UI.E2E.Tests.Routes;

using Microsoft.Playwright;

using Shouldly;

using Xunit;

/// <summary>
/// Regression suite proving that every UI E2E host fixture (<see cref="AspireConsoleHostFixture"/>,
/// <see cref="InteractiveConsoleHostFixture"/>, and the <see cref="PopulatedConsoleHostFixture"/>
/// implementations) loads the static web assets manifest in the <c>Test</c> environment, serves non-empty
/// CSS stylesheets and <c>_framework/blazor.web.js</c> (HTTP 200 with non-zero byte length), and initializes
/// <c>window.Blazor</c> on the rendered console pages.
/// </summary>
[Collection(PlaywrightCollection.Name)]
public sealed class ConsoleStaticWebAssetsRegressionTests
    : IClassFixture<AspireConsoleHostFixture>,
      IClassFixture<InteractiveConsoleHostFixture>,
      IClassFixture<AccessibilityConsoleHostFixture>,
      IClassFixture<DenseIdentifierConsoleHostFixture>
{
    private readonly PlaywrightFixture _playwright;
    private readonly AspireConsoleHostFixture _smokeHost;
    private readonly InteractiveConsoleHostFixture _interactiveHost;
    private readonly AccessibilityConsoleHostFixture _accessibilityHost;
    private readonly DenseIdentifierConsoleHostFixture _denseHost;

    public ConsoleStaticWebAssetsRegressionTests(
        PlaywrightFixture playwright,
        AspireConsoleHostFixture smokeHost,
        InteractiveConsoleHostFixture interactiveHost,
        AccessibilityConsoleHostFixture accessibilityHost,
        DenseIdentifierConsoleHostFixture denseHost)
    {
        _playwright = playwright;
        _smokeHost = smokeHost;
        _interactiveHost = interactiveHost;
        _accessibilityHost = accessibilityHost;
        _denseHost = denseHost;
    }

    [Fact]
    public async Task AspireConsoleHostFixture_ServesNonEmptyStylesheetsAndBlazorScript_AndInitializesBlazorCircuit()
    {
        await AssertHostServesStylesAndBlazorAsync(
            _smokeHost.BaseAddress,
            ConsoleRoutes.Folders,
            "console-page-folders-root",
            nameof(AspireConsoleHostFixture));
    }

    [Fact]
    public async Task InteractiveConsoleHostFixture_ServesNonEmptyStylesheetsAndBlazorScript_AndInitializesBlazorCircuit()
    {
        await AssertHostServesStylesAndBlazorAsync(
            _interactiveHost.BaseAddress,
            ConsoleRoutes.Folders,
            "console-page-folders-root",
            nameof(InteractiveConsoleHostFixture));
    }

    [Fact]
    public async Task PopulatedConsoleHostFixtures_ServeNonEmptyStylesheetsAndBlazorScript_AndInitializeBlazorCircuit()
    {
        await AssertHostServesStylesAndBlazorAsync(
            _accessibilityHost.BaseAddress,
            ConsoleRoutes.FolderDetail(ConsoleStubFixtures.FolderId),
            "console-page-folder-detail-identity",
            nameof(AccessibilityConsoleHostFixture));

        await AssertHostServesStylesAndBlazorAsync(
            _denseHost.BaseAddress,
            ConsoleRoutes.Workspace(ConsoleStubFixtures.FolderId, ConsoleStubFixtures.WorkspaceId),
            "workspace-trust-summary",
            nameof(DenseIdentifierConsoleHostFixture));
    }

    private async Task AssertHostServesStylesAndBlazorAsync(
        Uri baseAddress,
        string route,
        string visibleTestId,
        string fixtureName)
    {
        IBrowserContext context = await _playwright.CreateAuthenticatedContextAsync(baseAddress).ConfigureAwait(false);
        await using var cleanup = context.ConfigureAwait(false);
        IPage page = await context.NewPageAsync().ConfigureAwait(false);
        try
        {
            await AssertPageServesStylesAndBlazorAsync(page, baseAddress, route, visibleTestId, fixtureName)
                .ConfigureAwait(false);
        }
        finally
        {
            await page.CloseAsync().ConfigureAwait(false);
        }
    }

    private static async Task AssertPageServesStylesAndBlazorAsync(
        IPage page,
        Uri baseAddress,
        string route,
        string visibleTestId,
        string fixtureName)
    {
        ConcurrentBag<Task<(string Path, int Status, int ByteLength)?>> assetReads = [];
        void OnResponse(object? sender, IResponse response)
        {
            Uri requestUri = new(response.Url);
            string path = requestUri.AbsolutePath;
            if (path.EndsWith(".css", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
            {
                assetReads.Add(ReadAssetAsync(path, response));
            }
        }

        (string Path, int Status, int ByteLength)[] assets = [];
        page.Response += OnResponse;
        try
        {
            Uri target = new(baseAddress, route);
            IResponse? documentResponse = await BlazorCircuit.GotoAndWaitForFirstRenderAsync(
                page,
                target.ToString(),
                TestContext.Current.CancellationToken).ConfigureAwait(false);

            documentResponse.ShouldNotBeNull($"{fixtureName} must return a document response for '{route}'.");
            documentResponse.Status.ShouldBeInRange(200, 399);

            await page.Locator($"[data-testid=\"{visibleTestId}\"]")
                .WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible })
                .ConfigureAwait(false);

            await page.WaitForLoadStateAsync(LoadState.Load).ConfigureAwait(false);
        }
        finally
        {
            page.Response -= OnResponse;
            (string Path, int Status, int ByteLength)?[] completed = await Task.WhenAll(assetReads).ConfigureAwait(false);
            assets = completed
                .Where(static item => item.HasValue)
                .Select(static item => item!.Value)
                .ToArray();
        }

        assets.ShouldNotBeEmpty($"{fixtureName} must serve CSS and JS static web assets on '{route}'.");

        foreach ((string path, int status, int byteLength) in assets)
        {
            status.ShouldBe(200, $"{fixtureName} asset '{path}' must return HTTP 200.");
            byteLength.ShouldBeGreaterThan(0, $"{fixtureName} asset '{path}' must not be served as an empty 200.");
        }

        assets.ShouldContain(
            static asset => asset.Path.Equals("/_framework/blazor.web.js", StringComparison.Ordinal) && asset.ByteLength > 0,
            $"{fixtureName} must serve non-empty /_framework/blazor.web.js.");
        assets.ShouldContain(
            static asset => asset.Path.Equals("/Hexalith.Folders.UI.styles.css", StringComparison.Ordinal) && asset.ByteLength > 0,
            $"{fixtureName} must serve non-empty /Hexalith.Folders.UI.styles.css.");
        assets.ShouldContain(
            static asset => asset.Path.StartsWith("/_content/Hexalith.FrontComposer.Shell/", StringComparison.Ordinal)
                && asset.Path.EndsWith(".css", StringComparison.OrdinalIgnoreCase)
                && asset.ByteLength > 0,
            $"{fixtureName} must serve non-empty FrontComposer Shell CSS.");
        assets.ShouldContain(
            static asset => asset.Path.StartsWith("/_content/Microsoft.FluentUI.AspNetCore.Components/", StringComparison.Ordinal)
                && asset.Path.EndsWith(".css", StringComparison.OrdinalIgnoreCase)
                && asset.ByteLength > 0,
            $"{fixtureName} must serve non-empty Fluent UI V5 CSS.");

        bool blazorDefined = await page.EvaluateAsync<bool>("() => typeof window.Blazor !== 'undefined'").ConfigureAwait(false);
        blazorDefined.ShouldBeTrue($"{fixtureName} must initialize window.Blazor on '{route}'.");

        bool stylesheetsLoaded = await page.EvaluateAsync<bool>("""
            () => {
                const appStyles = [...document.styleSheets].find(
                    sheet => sheet.href && new URL(sheet.href).pathname === '/Hexalith.Folders.UI.styles.css');
                if (!appStyles) {
                    return false;
                }

                const imports = [...appStyles.cssRules].filter(rule => rule instanceof CSSImportRule);
                const hasFrontComposerRules = imports.some(rule =>
                    rule.href.startsWith('_content/Hexalith.FrontComposer.Shell/')
                    && rule.styleSheet?.cssRules.length > 0);
                const hasFluentRules = imports.some(rule =>
                    rule.href.startsWith('_content/Microsoft.FluentUI.AspNetCore.Components/')
                    && rule.styleSheet?.cssRules.length > 0);
                return hasFrontComposerRules && hasFluentRules;
            }
            """).ConfigureAwait(false);
        stylesheetsLoaded.ShouldBeTrue(
            $"{fixtureName} must apply non-empty FrontComposer Shell and Fluent UI V5 stylesheets on '{route}'.");
    }

    private static async Task<(string Path, int Status, int ByteLength)?> ReadAssetAsync(string path, IResponse response)
    {
        try
        {
            byte[] body = await response.BodyAsync().ConfigureAwait(false);
            return (path, response.Status, body.Length);
        }
        catch (Exception ex) when (ex is OperationCanceledException or PlaywrightException)
        {
            return null;
        }
    }
}
