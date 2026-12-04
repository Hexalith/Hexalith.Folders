# AI Assistant Instructions

This is a location-independent baseline. Its normalized text is intentionally
shared by Codex, Claude, and GitHub Copilot entry points in the superproject
and its root-declared submodules. It contains shared safeguards only; repository
documentation and configuration remain authoritative for repository-specific
rules.

## Required Hexalith LLM Baseline

Before working in a Hexalith repository, locate, read, and follow
`hexalith-llm-instructions.md`.

- If the current repository contains that file at its root, read that copy.
- Otherwise, use `git rev-parse --show-superproject-working-tree` to locate an
  enclosing superproject. When it returns no path, use the current repository
  root as the workspace. Then read
  `<workspace>/references/Hexalith.AI.Tools/hexalith-llm-instructions.md`.
- Before using that workspace copy, confirm its root `.gitmodules` declares
  `references/Hexalith.AI.Tools` as a root submodule.
- Do not initialize or update a nested submodule to locate this file. If no
  permitted location exists, stop and report the missing baseline as a blocker.

## Working in a Repository

- Work from the repository that owns the change.
- Before changing code, configuration, data, or documentation, inspect the
  relevant tracked repository guidance and configuration, including build files,
  `.editorconfig`, `.gitattributes`, tests, and architecture documentation.
- Preserve user changes. Do not revert, overwrite, clean, stage, commit, push,
  branch, or update dependencies unless the task explicitly requires it.
- Validate changes with the narrowest relevant checks and report any blocker
  with the exact command and result.

## Agent Skills

- A repository-local agent skill is a `SKILL.md` manifest and its supporting
  files.
- Never discover, load, or execute an agent skill located in a repository's
  `references/` directory. This restriction does not prevent reading ordinary
  source files or documentation in that directory when the task requires it.
- If a requested skill is available only from `references/`, explain that it is
  unavailable and use an allowed alternative.

## Git and Submodules

- Before Git work, inspect the current repository's branch, working tree,
  remotes, and recent history.
- Use Conventional Commits whenever a commit is requested. Never bypass commit
  validation.
- In an umbrella workspace, initialize or update only dependencies declared by
  the top-level workspace `.gitmodules` file.
- Never initialize or update a submodule's nested submodules unless the user
  explicitly requests that nested work. Never use recursive or remote submodule
  updates by default.
- If nested submodules were initialized accidentally, deinitialize them before
  continuing.

## Shared Entry Points

- Keep `AGENTS.md`, `CLAUDE.md`, and `.github/copilot-instructions.md`
  synchronized as normalized text when intentionally updating this shared
  baseline.
- Keep repository-specific agent instructions inside the managed
  `<!-- bmad:context -->` block below (and deeper specs in repository
  documentation), not in the shared baseline above.

<!-- bmad:context -->
<!-- Verified 2026-12-04 against 61dd7129. Managed by bmad-project-context; edits inside this block are replaced on refresh. Keep anything you want preserved outside the markers. -->

## Hexalith.Folders

Hexalith.Folders is the multi-tenant folder management domain module built on .NET 11 (`net11.0`, SDK `11.0.100`), C# latest, Dapr `1.19.1`, Aspire `17.0.0`, xUnit v3 (`Microsoft.Testing.Platform`), and Blazor / Fluent UI V5 via FrontComposer. Keep implementations infrastructure-agnostic, simple, and pragmatic; reuse `Hexalith.EventStore`, `Hexalith.Tenants`, `Hexalith.Memories`, `Hexalith.FrontComposer`, and `Hexalith.McpCli` instead of re-implementing platform features. Planning lives in `_bmad-output/planning-artifacts/`; authoritative contracts, ADRs, exit criteria, governance, and operations docs live under `docs/`.

## Policy

- Keep existing host/composition projects (`src/Hexalith.Folders.AppHost`, `src/Hexalith.Folders.Aspire`, `src/Hexalith.Folders.ServiceDefaults`, `src/Hexalith.Folders.EventStore`) thin; delegate sidecar, store, UI, and search plumbing to upstream platform helpers (`AddHexalithEventStore`, `AddHexalithTenantsServer`, `AddHexalithMemoriesSearchIndexServer`, `FrontComposer.Shell`).
- Treat `src/Hexalith.Folders.Cli` and `src/Hexalith.Folders.Mcp` as frozen legacy compatibility binaries (safety and continuity fixes only); declare new agent-callable operations in `src/Hexalith.Folders.Contracts` for `Hexalith.McpCli` instead.
- Never hand-edit `src/Hexalith.Folders.Client/Generated/*.g.cs` or generated parity/PD10 artifacts; edit the OpenAPI spine or generator inputs and regenerate.
- Never leak file contents, diffs, secrets, tokens, raw provider payloads, local paths, or unauthorized resource existence in events, logs, traces, metrics, Problem Details, docs examples, or test failures; keep all diagnostics metadata-only and render redacted values visibly distinct from unknown or missing values.
- Never touch files, workspaces, credentials, repositories, locks, commits, providers, caches, or audit data before authorization completes in contractual order: JWT validation, EventStore claim transform, tenant-access freshness, folder ACL, EventStore validator, then Dapr deny-by-default policy.
- Never trust client-supplied tenant or principal headers, query params, or payload fields as authority; derive authoritative tenant and principal exclusively from authenticated context and EventStore claim-transform evidence.
- In `src/Hexalith.Folders.UI/`: keep the MVP operations console strictly read-only — add no mutation paths, repair actions, credential reveals, file browsing/editing, or raw diffs.
- Before modifying folder provisioning (`ProvisionFolder`) or its rollback behavior, read `docs/governance/g2-folder-provisioning-scope-decision.md` — it stays disabled by default (`Folders:Provisioning:Enabled=false`) and rollback is forward-only.
- Treat `docs/governance/approval-policy.md` as authoritative for governance: Jerome is sole decision maker; never rewrite historical approval records or mark unrun checks passed.

## Where things are

- OpenAPI spines: production `/api/v1` at `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml`; PD10 v2 candidate (drives NSwag & idempotency codegen) at `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v2.yaml`; native inline endpoints at `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.native.v1.yaml`.
- Shared normative fixtures (leakage/redaction corpora, parity contract, idempotency encoding corpus, cache-key exceptions, reference policy): `tests/fixtures/` — extend these rather than forking per-project copies.
- Authoritative specs: `docs/contract/` (idempotency, parity, auth matrix, PD10, McpCli declarations), `docs/adrs/`, `docs/exit-criteria/`, `docs/operations/` (`e2e-ci-gates.md`, `dapr-policy-conformance.md`), and `docs/ci.md`.
- External references: Dapr documentation (`https://docs.dapr.io/`) and Microsoft Learn (`https://learn.microsoft.com/`).

## Running and verifying

- Required SDK: `.NET 11.0.100` (`global.json`, `rollForward: latestPatch`, `allowPrerelease: false`), `TargetFramework=net11.0`.
- For local Debug source builds, pass the explicit source-mode properties and catalog EventStore version (`5.8.0` in `references/Hexalith.Builds/Props/Directory.Packages.props`) with `-m:1`; plain `dotnet build Hexalith.Folders.slnx` mixes source and NuGet `Hexalith.Commons.UniqueIds` (`CS1704`/`MSB3243`):
  `dotnet restore Hexalith.Folders.slnx -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0`
  `dotnet build Hexalith.Folders.slnx -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0`
- Always re-run `dotnet restore` when switching between Debug source mode (`Hexalith.Folders.slnx`) and Release package mode (`Hexalith.Folders.CI.slnx`).
- Never run solution-level `dotnet test`; run individual test projects with `Microsoft.Testing.Platform` flags (`dotnet test --project <path.csproj> --filter-class ...`, never legacy `--filter` or `-warnaserror`), or invoke built xUnit v3 assemblies directly (`dotnet tests/<Proj>/bin/Release/net11.0/<Proj>.dll -noLogo -noColor -class ...`).
- Regenerate client & idempotency helpers explicitly (plain `dotnet build` does not run codegen): `dotnet msbuild src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj /t:GenerateHexalithFoldersIdempotencyHelpers /p:Configuration=Debug`.
- `python3 references/Hexalith.Builds/check.py` requires a strictly clean committed git tree and runs Stages 1–3 only; run `dotnet format whitespace` / `dotnet format analyzers` and the `.github/actions/` hook tests (`tests/tools/run_complete_project_tests.py` for `Contracts`, `Client`, `Folders`, `Server`, `AppHost`, `UI.E2E`) separately when touching those areas.
- Before running UI E2E tests, install browsers via `tests/install-playwright.ps1` (builds `Debug` to locate `playwright.ps1`; pass `-SkipBrowserInstall` to Release E2E gate scripts after installing once).

## Conventions that differ from defaults

- Keep aggregate handlers pure and deterministic (pass timestamps in, zero I/O or logging inside state transitions) and return typed domain rejection codes rather than throwing for expected business outcomes.
- Use `StringComparison.Ordinal`, `StringComparer.Ordinal`, and `CultureInfo.InvariantCulture` for identifiers, ordering, canonical hashing, and wire formatting; scope all durable and cache keys by tenant unless listed in `tests/fixtures/cache-key-exceptions.yaml`, and never use the reserved `system` tenant for managed folder streams (`{managedTenantId}:folders:{folderId}`).
- Confine `Hexalith.Memories` strictly to two projects: `src/Hexalith.Folders.Workers` publishes `SearchIndexEntryChanged` / `SearchIndexEntryRemoved` CloudEvents to `pubsub` topic `memories-events` (source `hexalith-folders`, index tenant `folders-index`), and `src/Hexalith.Folders.Server` calls `AddMemoriesClient()` / `MemoriesClient.SearchAsync` via `{DAPR_HTTP_ENDPOINT}/v1.0/invoke/memories/method/`. Never call `IngestAsync` and never reference Memories from any other project.
- Keep all external provider, Git, working-copy, reconciliation, and rate-limit side effects inside `src/Hexalith.Folders.Workers` behind provider ports; never treat Forgejo as a GitHub base-URL swap, and route ambiguous provider failures to `unknown_provider_outcome` / `reconciliation_required` rather than unsafe retries.
- Reject `Idempotency-Key` on non-mutating operations; for mutating operations, enforce canonical replay vs. `idempotency_conflict` and update command interface, validator, canonicalizer/fingerprint, aggregate dispatch, result mapping, event application, and tests together.
- In `tests/Hexalith.Folders.UI.E2E.Tests/`: use `data-testid` selectors, route constants in `Routes/ConsoleRoutes.cs`, `UseStaticWebAssets()` in `Test` host fixtures, and `BlazorCircuit.GotoAndWaitForFirstRenderAsync`.

## Known pitfalls

- Never bump `references/Hexalith.Builds` when syncing submodules — `Hexalith.CiCd` owns that gitlink (reverted 7 times in recent history).
- Every mutation-command story must include an in-process integration test driving real REST → gateway → `/process` → `IDomainProcessor` → persistence without mocking `IEventStoreGatewayClient` — green unit tests over `RecordingEventStoreGatewayClient` miss broken production wiring (2.8/2.8b trap).
- Whenever you modify runtime, test, or `.csproj` compile inputs in the PD10 closure, regenerate/refresh the PD10 conformance manifest (`Pd10ConformanceSetTests` hashes every compile input and fails on digest drift).
- Route `MemoriesClient` HTTP calls through the Dapr sidecar invoke URL and log only the exception type on transport failures — direct egress bypasses Dapr mTLS/policy and logging full exceptions leaks sensitive transport details.
- Check NSwag-generated optional numeric request properties after regeneration — `GeneratedClientPostProcessor` must keep them nullable (`int?`/`long?`) with `NullValueHandling.Ignore`, otherwise omitted fields serialize as `0`.
- Restart the running Aspire AppHost after any AppHost or Dapr component change before trusting resource wiring.

<!-- /bmad:context -->
<!-- hexalith-cicd:begin -->
CI/CD is owned by Hexalith.CiCd.

Hexalith.CiCd owns `.github/workflows/**`, `.github/hexalith-ci.json`,
`.github/dependabot.yml`, the `references/Hexalith.Builds` gitlink and its
`.gitmodules` section, the delivered CI/CD instruction blocks in `AGENTS.md`,
`CLAUDE.md` and `.github/copilot-instructions.md`, and the required
`permissions.deny` entries in `.claude/settings.json`. Do not edit those owned
files or portions from a module. Propose policy changes in Hexalith.CiCd.
Preserve instructions, settings and submodule sections outside those portions.

At the repository root, the guard forbids release configuration
(`.releaserc*`, `release.config.*`) and commitlint configuration
(`commitlint.config.*`, `.commitlintrc*`). In the root `package.json` it forbids the
top-level `release` and `commitlint` keys and dependency entries for
`semantic-release`, `@semantic-release/*` and `@commitlint/*` under
`dependencies`, `devDependencies`, `optionalDependencies` and
`peerDependencies`. It also forbids commitlint lines in `.husky/commit-msg`
and files matching `**/Directory.Build.rsp` or `**/bmad-testarch-ci/**`
throughout the repository.

When CI fails, fix the product code, tests or dependencies. If the pipeline is
defective, report the failure and run link to Hexalith.CiCd without working
around it. Before every push, run `python3 references/Hexalith.Builds/check.py`
from the module root and require success. Do not disable or suppress dependency
audits, skip or filter out test projects, weaken checks, or add CI skip markers
(including `[skip ci]` variants) or `skip-checks` commit trailers. Do not write
tests that assert workflow YAML text.

Keep product gates: compilation, tests, security and dependency scans, commit
format and package publishing. Module-specific product checks belong in custom
actions enabled through Hexalith.CiCd. Checks of CI itself, agent tooling, story
evidence or workflow YAML do not belong in module CI. Releases follow the
centrally scheduled nightly process.

Start each product branch from current `main`: fetch `origin main` immediately
before creating the branch from `origin/main`. Do not reuse an older base that
predates delivered CI/CD changes. Use the restricted module credential. Report
permission refusals without switching credentials or broadening access.
GitHub permits PR Update branch with the restricted module credential even
when it imports changed workflows. Do not use it to import owned CI/CD changes.
Fetch current `main`, create a new product branch, and reapply only product
changes instead.

Launch Claude Code from the module root. The project-local `Edit` deny rules
protect the whole-owned workflow/config files and Builds subtree while keeping
reads available. File rules cannot target JSON keys or instruction marker
ranges: these instructions and the shared guard protect the owned portions of
settings, instruction files and `.gitmodules`. Never install these denies in
machine-wide settings or work around them through another tool.
<!-- hexalith-cicd:end -->
