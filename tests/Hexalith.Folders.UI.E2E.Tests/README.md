# Hexalith.Folders UI End-to-End Tests

This project hosts the **Playwright-on-.NET** lane for the read-only operations console. It is the live 67-test blocking lane documented in `docs/operations/e2e-ci-gates.md`.

## Status

- **Lane:** live and blocking. 67 Playwright tests across Accessibility (23), Responsive (28), Smoke (12), and StateLabels (4).
- **CI:** required as `e2e-gates` (full lane) and `accessibility-gates` (the 23-test Accessibility subset). See `docs/operations/e2e-ci-gates.md`.
- **Host:** in-process console host on localhost with `UseStaticWebAssets()` enabled so every fixture serves Fluent UI V5 + FrontComposer Shell stylesheets and `_framework/blazor.web.js` and runs a live Blazor Server circuit; provision Chromium with `tests/install-playwright.ps1`. There is no external network, provider, secret, or Dapr dependency.

## What the lane covers

The full `Hexalith.Folders.UI.E2E.Tests` surface — all 67 tests across the four namespaces:

1. **Accessibility** (23 tests) — the axe-core / WCAG 2.2 AA scan, keyboard / visible-focus, and zoom / reflow assertions over styled, interactive pages (also covered by the focused `accessibility-gates` job; re-run in `e2e-gates` so the full lane is a single honest green).
2. **Responsive** (28 cases) — viewport / responsive-layout smoke over the read-only console routes.
3. **Smoke** (12 tests) — 8 route smoke tests asserting the console, folder, provider, audit, and incident routes load and render their page roots against the hermetic backend-less host, 3 static-web-assets/circuit regression tests proving all four concrete host fixtures (`AspireConsoleHostFixture`, `InteractiveConsoleHostFixture`, `AccessibilityConsoleHostFixture`, and `DenseIdentifierConsoleHostFixture`) serve non-empty stylesheets and `_framework/blazor.web.js` and initialize `window.Blazor`, plus 1 test that opens a folder through a live Blazor Server circuit.
4. **StateLabels** (4 tests) — operator disposition-label gallery rendering.

Each test drives a real Playwright browser (Chromium by default) against an in-process console host bound to localhost.

## Route and Selector Contract

E2E tests under this project must follow the contract below. Any deviation is a contract bug and should be fixed in the UI, not worked around in the test.

### Selectors

- **`data-testid` only** for E2E-targeted elements. CSS classes, nth-child, and text content are forbidden as primary selectors.
- `data-testid` values are kebab-case, scoped by region: `console-nav-{area}`, `console-page-{name}-root`, `console-action-{verb}-{noun}`, `console-status-{kind}`, `console-table-{entity}-row`, `console-table-{entity}-cell-{column}`.
- Selectors are part of the UI contract. Removing or renaming one requires a paired test update in the same change.

### Routes

- No route may be hardcoded in tests except through the host fixture's `BaseAddress` plus a path constant defined in this project.
- Path constants live in `Routes/ConsoleRoutes.cs`.
- Tests must not rely on undocumented redirects, default landing pages, or environment-specific routing tables.

### Hosting

- A host fixture must stand the console up deterministically. No test may target a hand-started `dotnet run` process.
- Both `AspireConsoleHostFixture` and `PopulatedConsoleHostFixture` (`AccessibilityConsoleHostFixture`, `DenseIdentifierConsoleHostFixture`) boot in the `Test` environment and call `builder.WebHost.UseStaticWebAssets()` explicitly, so every fixture loads the static web assets manifest, serves real Fluent UI V5 + FrontComposer Shell stylesheets and `_framework/blazor.web.js` (non-empty HTTP 200), and starts a live Blazor Server circuit. `InteractiveConsoleHostFixture` is retained as a semantic alias for `AspireConsoleHostFixture`. Tests navigate with `BlazorCircuit.GotoAndWaitForFirstRenderAsync` so assertions run against styled, hydrated interactive pages (SignalR automatically falls back to long polling when headless Chromium refuses the loopback WebSocket with `ERR_BLOCKED_BY_LOCAL_NETWORK_ACCESS_CHECKS`).
- Create browser contexts through `PlaywrightFixture.CreateAuthenticatedContextAsync` with the fixture's `BaseAddress`. It supplies the existing hermetic bearer token and blocks requests outside that loopback origin, so both prerender and the Blazor circuit carry the test tenant/user without weakening FrontComposer's tenant boundary. Redirects are rejected because these hermetic routes have no redirects and a redirect chain could escape the origin guard.

### Network discipline

- **Intercept-before-navigate** for any request the test asserts on. Use `IBrowserContext.RouteAsync` before `IPage.GotoAsync` — never after.
- The operations console is **read-only** in MVP. Tests must not exercise mutation paths; if a test appears to mutate, it is testing the wrong thing.
- Capture HAR for failed runs only. Long-running HAR captures inflate flake debt and leak metadata.

### Wait discipline

- Use Playwright's built-in auto-waiting through locators and `expect(...).ToBeVisibleAsync()` style assertions.
- Never use `Task.Delay`, `Thread.Sleep`, or arbitrary timeouts.
- Before a server-handled interaction, wait for the circuit with `BlazorCircuit.GotoAndWaitForFirstRenderAsync`. It waits for the browser's first `OnRenderCompleted` acknowledgement, sent over the circuit WebSocket or its long-polling fallback. Its 30-second bound only stops a broken circuit from hanging the run.
- For eventual-consistency assertions across the backend, prefer the existing `Hexalith.Folders.Testing.Polling.Eventually` helper over Playwright-level waits.

### Accessibility

- The console journeys carry an axe-core / WCAG 2.2 AA scan (`Deque.AxeCore.Playwright`, Story 8.4) under the `Accessibility/` namespace, run against a populated stub-`IClient` host.
- axe is filtered to the cumulative WCAG AA tag set (`wcag2a, wcag2aa, wcag21a, wcag21aa, wcag22aa`) and the test fails on **any** AA-tagged violation (Story 8.4 AD3 — stricter than the earlier `serious`/`critical` intent). Failure output is metadata-only (rule id + target selector + helpUrl, never raw HTML).
- The gate is a union: the axe scan plus explicit Playwright keyboard-operability / visible-focus and zoom / no-clipping assertions, complemented by the bUnit `AccessibilityContractSweepTests` not-color-alone sweeps.

### Redaction

- Tests must never assert on raw credentials, tokens, file contents, diffs, or generated context payloads. The operations console is metadata-only by design; if such content is visible in any page, that is a redaction bug — open a story, do not encode the leak in a test.

## Bootstrap

Run once per developer machine after first build:

```powershell
pwsh tests\install-playwright.ps1
```

The script builds this project to materialize the Playwright runtime, then invokes the generated `playwright.ps1` to install Chromium, the default browser used by CI.

For local environments where Chromium's canvas API stalls the axe color-contrast scan, select Firefox without changing the test suite or its WCAG rules:

```powershell
$env:FOLDERS_PLAYWRIGHT_BROWSER = 'firefox'
pwsh tests/install-playwright.ps1
```

The installer honors the same variable as `PlaywrightFixture`; an explicit `-Browser` argument overrides it. Remove the variable to restore the default Chromium lane. A Firefox result is evidence for Firefox; CI continues to validate Chromium.

## Local execution

```powershell
.\tests\run-tests.ps1 -Mode UiE2E
```

Or directly:

```powershell
dotnet test --project tests/Hexalith.Folders.UI.E2E.Tests/Hexalith.Folders.UI.E2E.Tests.csproj
```

CI-equivalent local gates (from the repository root, once Bootstrap above has provisioned Chromium). Both
CI jobs have a script; run both to reproduce the blocking lane:

```powershell
pwsh tests\tools\run-e2e-ci-gates.ps1 -SkipBrowserInstall
pwsh tests\tools\run-accessibility-ci-gates.ps1 -SkipBrowserInstall
```

## CI posture

- This lane is **blocking**. `.github/workflows/ci.yml` runs `e2e-gates` (all 67 tests) and `accessibility-gates` (the 23-test Accessibility subset). Both jobs provision Playwright Chromium. See `docs/operations/e2e-ci-gates.md`.
- Tests run against an in-process console host and headless Chromium, under the same hermetic posture as the Status section above.
- A failing UI E2E test must never be silently retried more than the Playwright default (typically 2 in CI). Retries hide flake; flake is critical technical debt.

## Project layout

```text
tests/Hexalith.Folders.UI.E2E.Tests/
├── Accessibility/                       # 23-test WCAG / keyboard / zoom subset
├── Fixtures/
│   ├── AccessibilityConsoleHostFixture.cs
│   ├── AspireConsoleHostFixture.cs      # smoke host with static web assets and a live circuit
│   ├── BlazorCircuit.cs                 # waits for a circuit's first render
│   ├── ConsoleStubFixtures.cs
│   ├── DenseIdentifierConsoleHostFixture.cs
│   ├── InteractiveConsoleHostFixture.cs # semantic alias for AspireConsoleHostFixture
│   ├── PlaywrightCollection.cs          # xUnit collection definition
│   ├── PlaywrightFixture.cs             # IPlaywright + IBrowser lifecycle
│   └── PopulatedConsoleHostFixture.cs   # populated host base with static web assets and a live circuit
├── Responsive/                          # 28 viewport / layout cases
├── Routes/
│   └── ConsoleRoutes.cs                 # path constants for the operations console
├── Smoke/                               # 8 route-root smoke tests, 3 static-asset/circuit tests, and 1 circuit interaction test
├── StateLabels/                         # 4 disposition-label gallery tests
└── README.md                            # this file
```

Do not create empty placeholder folders; add a directory when the first real test in that area lands.

## Knowledge references

- BMAD TEA fragments: `selector-resilience`, `network-first`, `playwright-config`, `visual-debugging`, `webhook-testing-fundamentals` (for any future asynchronous event-driven panels), `test-quality`, `risk-governance`, `confidence-gate`.
- Microsoft Learn: Playwright for .NET documentation (current).
- Project context: `AGENTS.md` (`<!-- bmad:context -->`) — operations console is read-only in MVP; redacted fields must be visibly distinct from unknown/missing fields; never assert on sensitive payloads.
