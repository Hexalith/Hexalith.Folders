# Hexalith.Folders Test Framework

Hexalith.Folders uses a .NET-first test framework: xUnit v3 for execution, Shouldly for assertions, NSubstitute for focused unit-test doubles, Testcontainers/Aspire test host patterns for integration boundaries, and shared helpers in `src/Hexalith.Folders.Testing`.

## Setup

1. Install the .NET SDK version from `global.json`.
2. Initialize only repository-declared submodules under `references/` when needed.
   The explicit `--checkout` override includes cyclic source roots that default
   automatic checkout skips through `update = none`:

   ```powershell
   git submodule update --init --checkout references/Hexalith.AI.Tools references/Hexalith.Builds references/Hexalith.CiCd references/Hexalith.Commons references/Hexalith.EventStore references/Hexalith.FrontComposer references/Hexalith.McpCli references/Hexalith.Memories references/Hexalith.Platform references/Hexalith.Parties references/Hexalith.PolymorphicSerializations references/Hexalith.Projects references/Hexalith.Tenants
   ```

3. Restore from the repository root:

   ```powershell
   dotnet restore Hexalith.Folders.slnx
   ```

Do not run recursive submodule initialization unless nested submodule work is explicitly requested.

## Running Tests

Run the full scaffold lane through the project-by-project runner. `All` and `Coverage` include the UI E2E project. Provision its Playwright browser using the bootstrap command in the UI End-to-End Lane section first.

```powershell
pwsh tests/run-tests.ps1 -Mode All
```

Run the shared testing infrastructure lane:

```powershell
dotnet test --project tests/Hexalith.Folders.Testing.Tests/Hexalith.Folders.Testing.Tests.csproj
```

Run with Microsoft.Testing.Platform coverage collection. The runner writes a Cobertura report for each project under `TestResults`.

```powershell
pwsh tests/run-tests.ps1 -Mode Coverage
```

Run through the helper script:

```powershell
.\tests\run-tests.ps1 -Mode All
.\tests\run-tests.ps1 -Mode Coverage
.\tests\run-tests.ps1 -Mode Integration
.\tests\run-tests.ps1 -Mode Testing
.\tests\run-tests.ps1 -Mode UiE2E
```

## Debugging Tests

The HTTP fixture helper emits the canonical `X-Hexalith-Task-Id` header. Rebuild test projects that use
`TestRequestHeaders.TaskId` directly so the compiler embeds the new constant value.

Use `--project` with the SDK pinned in `global.json` to run the core or server project independently.

```powershell
dotnet test --project tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj
dotnet test --project tests/Hexalith.Folders.Server.Tests/Hexalith.Folders.Server.Tests.csproj
```

Run one test class with detailed output.

```powershell
dotnet test --project tests/Hexalith.Folders.Testing.Tests/Hexalith.Folders.Testing.Tests.csproj `
    --filter-class Hexalith.Folders.Testing.Tests.Integration.EventuallyTests --output Detailed
```

For integration failures, prefer inspecting the failing request, headers, correlation ID, idempotency key, and generated test artifacts before widening to the whole solution. Browser headed/debug mode is intentionally not part of the default lane; the UI E2E lane (`tests/Hexalith.Folders.UI.E2E.Tests`) is the live 67-test Playwright lane, blocking in CI as `e2e-gates` and `accessibility-gates`.

## Architecture

- `tests/Hexalith.Folders.*.Tests` mirrors the production project boundaries.
- `tests/fixtures` stores normative cross-project data such as parity, idempotency, and redaction corpora.
- `tests/fixtures/scaffold-project-references.xml` records approved direct project references for projects under `samples/`, `src/`, and `tests/`. Update the fixture explicitly when approving a project, reference, or reference condition change. When adding or removing a project, also update the applicable solution and root-policy inventories. The scaffold test discovers projects independently and does not regenerate the reference policy from project files.
- `src/Hexalith.Folders.Testing/Factories` provides override-based data factories for tenant, folder, task, correlation, idempotency, and authorization contexts.
- `src/Hexalith.Folders.Testing/Http` centralizes test request headers for correlation, idempotency, and task context.
- `src/Hexalith.Folders.Testing/Polling` provides bounded polling for eventual consistency without hard waits.

## Best Practices

- Prefer unit tests for pure domain rules, state transitions, and input validation.
- Use integration tests for EventStore, Dapr, Aspire, provider, and REST boundary behavior.
- Keep browser tests thin and reserve the UI E2E lane (`tests/Hexalith.Folders.UI.E2E.Tests`) for the live, blocking 67-test read-only operations-console smoke and accessibility coverage. See that project's `README.md` for the route and selector contract.
- Use factories with explicit overrides instead of static fixture objects when creating scenario data.
- Keep assertions visible in test bodies; helpers should arrange, extract, poll, or normalize.
- Every test that creates external state must own cleanup or use a fixture that does.
- No test may require production secrets, provider credentials, tenant seed data, running sidecars, or nested submodule initialization unless clearly marked outside the blocking lane.

## CI Notes

The blocking lane should start with:

```powershell
dotnet restore Hexalith.Folders.slnx
dotnet build Hexalith.Folders.slnx
pwsh tests/run-tests.ps1 -Mode Coverage
```

Future CI gates should add focused jobs for the parity contract schema, C6 state-transition matrix coverage, redaction sentinel corpus, cache-key tenant prefix enforcement, and provider contract drift checks.

Run the focused safety invariant gate locally:

```powershell
.\tests\tools\run-safety-invariant-gates.ps1 -SkipRestoreBuild
```

This gate validates the synthetic sentinel corpus, channel inventory, quarantined negative controls, OpenAPI and Problem Details examples, generated artifact leakage scope, safe diagnostics, and CI wiring without requiring sidecars, provider credentials, production secrets, network calls, or nested submodule initialization.

Run the focused governance and completeness gate locally:

```powershell
.\tests\tools\run-governance-completeness-gates.ps1 -SkipRestoreBuild
```

This gate validates C0-C13 evidence presence, idempotency corpus consumption, opt-in pattern examples, tenant-prefixed cache-key exception metadata, parity completeness, and metadata-only diagnostics through the same command used by CI.

Run the contract spine gate locally:

```powershell
.\tests\tools\run-contract-spine-gates.ps1 -SkipRestoreBuild
```

This gate validates OpenAPI 3.1 contract-spine alignment between `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml` and server-generated artifacts, enforcing the parity-oracle outputs as a blocking gate.

## UI End-to-End Lane

`tests/Hexalith.Folders.UI.E2E.Tests` is the Playwright-on-.NET lane for the read-only operations console. It runs 67 tests (Accessibility 23, Responsive 28, Smoke 12, StateLabels 4) against an in-process console host. CI blocks on `e2e-gates` (full lane) and `accessibility-gates` (the 23-test Accessibility subset). See `docs/operations/e2e-ci-gates.md`.

Bootstrap (once per machine):

```powershell
pwsh .\tests\install-playwright.ps1
```

Run the lane locally:

```powershell
.\tests\run-tests.ps1 -Mode UiE2E
```

The route and selector contract lives in `tests/Hexalith.Folders.UI.E2E.Tests/README.md`. Treat it as the source of truth before adding any UI test.

## Knowledge References

- BMAD TEA fragments: fixture architecture, data factories, test levels, test quality, Playwright configuration, API request, polling, logging, and contract testing.
- Microsoft Learn: ASP.NET Core integration testing guidance with xUnit and test host patterns.
- xUnit v3 docs: fixture support, async tests, and .NET runner integration.
- Playwright docs: trace/artifact/retry guidance for the UI E2E lane.
