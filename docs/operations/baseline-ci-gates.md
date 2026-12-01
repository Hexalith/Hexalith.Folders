# Baseline CI Gates

Story 7.4 defines the pull-request baseline lane for mechanical repository health. The stable Folders-specific status-check name is `folders-specialized-gates`; branch protection is configured outside this repository.

The workflow is `.github/workflows/ci.yml`. It runs for pull requests and pushes to `main`. Checkout uses `submodules: false`; the workflow then initializes only root-declared submodules and never initializes nested submodules recursively:

```text
git -c submodule.recurse=false submodule update --init --checkout
```

## Gate Categories

`tests/tools/run-baseline-ci-gates.ps1` exposes these failure categories:

- `dependency-mode`: verifies local default/Debug source mode plus explicit Release and `CI=true` package-reference modes.
- `restore`: `dotnet restore Hexalith.Folders.CI.slnx -p:Configuration=Release -p:UseNuGetDeps=true -m:1`
- `build`: `dotnet build Hexalith.Folders.CI.slnx --configuration Release -p:UseNuGetDeps=true --no-restore -warnaserror -m:1`
- `format`: `dotnet format whitespace Hexalith.Folders.CI.slnx --verify-no-changes --no-restore --include ./src/ ./tests/ ./samples/`
- `lint`: `dotnet format analyzers Hexalith.Folders.CI.slnx --verify-no-changes --no-restore --severity warn --include ./src/ ./tests/ ./samples/`
- `unit-tests`: explicit hermetic unit-test project allow-list
- `package-mode-restore`: fresh explicit Release/package restore of `Hexalith.Folders.UI.Tests`.
- `package-mode-build`: explicit Release/package build of `Hexalith.Folders.UI.Tests` without reusing source-mode assets.
- `package-mode-test`: executes the UI tests against `Hexalith.FrontComposer.Testing` from its NuGet package, including `InMemoryStorageService` consumption.

CI and Release builds resolve Hexalith dependencies from centrally pinned NuGet packages. Local default/Debug development may still use root-declared source dependencies. Those submodules are independent repositories with their own formatting standards, so the `format` and `lint` gates are deliberately scoped with `--include ./src/ ./tests/ ./samples/` to evaluate only this repository's code.

## Unit Allow-List

The baseline lane runs these projects only:

- `tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj`
- `tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj`
- `tests/Hexalith.Folders.Client.Tests/Hexalith.Folders.Client.Tests.csproj`
- `tests/Hexalith.Folders.Cli.Tests/Hexalith.Folders.Cli.Tests.csproj`
- `tests/Hexalith.Folders.Mcp.Tests/Hexalith.Folders.Mcp.Tests.csproj`
- `tests/Hexalith.Folders.Testing.Tests/Hexalith.Folders.Testing.Tests.csproj`
- `tests/Hexalith.Folders.UI.Tests/Hexalith.Folders.UI.Tests.csproj`
- `tests/Hexalith.Folders.Workers.Tests/Hexalith.Folders.Workers.Tests.csproj`
- `tests/Hexalith.Folders.IntegrationTests/Hexalith.Folders.IntegrationTests.csproj`
- `samples/Hexalith.Folders.Sample.Tests/Hexalith.Folders.Sample.Tests.csproj`

Microsoft.Testing.Platform runs full-project entries without a selector. The Contracts, Client, and Integration entries execute their built xUnit v3 assemblies directly.

- `Hexalith.Folders.Contracts.Tests.dll` uses repeated `-class` selectors for the deployment-governance allow-list.
- `Hexalith.Folders.Client.Tests.dll` uses two `-method-` exclusions for the out-of-process regeneration checks already owned by the contract/parity gate.
- `Hexalith.Folders.IntegrationTests.dll` runs the complete assembly, including archive process wiring and gateway mapping. Live runtime probes still require their existing opt-in.
- Folders, CLI, MCP, Testing, UI, Workers, and sample tests run as complete projects.

Excluded from this lane:

- `tests/Hexalith.Folders.UI.E2E.Tests`
- `tests/load/Hexalith.Folders.LoadTests`
- `tests/Hexalith.Folders.LoadTests.Tests`

Capacity smoke/calibration, retention/deletion, NFR traceability, contract/parity, security, safety, governance, accessibility, and browser checks are separate blocking steps/jobs for the same CI commit. Package sealing does not trust checked-in gate reports.

## Cache Inputs

`actions/setup-dotnet@v6.0.0` uses `global-json-file: global.json` and NuGet caching. Cache dependency paths are:

- `Directory.Packages.props`
- `global.json`
- `nuget.config`
- `references/Hexalith.Builds/Props/Directory.Packages.props`
- `**/*.csproj`

## Diagnostics

The gate writes a metadata-only report to `_bmad-output/gates/baseline-ci/latest.json`. The report may contain category names, relative project or script paths, statuses, exit codes, and a metadata-only `source_state` binding (`algorithm`, `digest`, `input_count`, `commit_sha`, `working_tree_clean`, `inputs`, `excluded_paths`). It must not contain absolute local paths, secrets, tokens, tenant data, provider payloads, raw file contents, diffs, or environment dumps.

## Source-State Binding and Staleness Invalidation

Each run binds `_bmad-output/gates/baseline-ci/latest.json` to a deterministic SHA-256 digest over the sorted relative paths and contents of the checked baseline inputs (`src/`, `tests/`, `samples/`, `.github/`, `docs/`, `deploy/`, `scripts/`, `Hexalith.Folders.CI.slnx`, `Hexalith.Folders.slnx`, `Directory.Build.props`, `Directory.Build.targets`, `Directory.Packages.props`, `global.json`, `nuget.config`, `.editorconfig`, `.gitmodules`, `references/Hexalith.Builds/Props/Directory.Packages.props`), excluding `_bmad-output/gates/**`, `**/bin/**`, `**/obj/**`, `**/TestResults/**`, `**/__pycache__/**`, `**/.pytest_cache/**`, `**/*.lscache`, `**/*.trx`, and `**/*.pyc`.

- Run `pwsh ./tests/tools/run-baseline-ci-gates.ps1 -VerifyReportFreshness` to verify whether a recorded `passed` report still matches the current checked source state without re-running the full CI suite.
- If the digest or input count diverges, `source_state` is missing or malformed, symlinks/reparse points exist inside checked inputs (`symlink-in-source-state`), or the checked inputs have a dirty working tree (including uncommitted deletions of tracked root files), freshness verification fails closed (exit code `2`) and evaluates `effective_status=stale`.
- Pass `-InvalidateStaleReport` alongside `-VerifyReportFreshness` to rewrite a stale `passed` report's `status` to `stale` with a metadata-only `invalidation` block. Passing `-InvalidateStaleReport` without `-VerifyReportFreshness` fails closed with a metadata-only argument error.
- If checked inputs mutate while a full gate run is executing, the final report is automatically marked `stale` (`reason=source-mutated-during-run`) and exits non-zero.
