---
title: "Fix hosted CI E2E doc-count drift and AppHost EventStore catalog composition"
ticket: ""
source: "_bmad-output/initiative-folders/initiative-folders.md"
status: built
interactive: true
review: medium
baseline_revision: "27e169cdfc17dc4ff7df97a322ceed0acb954de3"
---

# Hosted CI Fixes — E2E Doc-Count Drift & AppHost Catalog Composition

## Summary

Resolved the two hosted CI failures blocking conditional closure of Stories `11.17`, `11.18`, `11.19`, and `13.2` on `main` (without marking any story `done`, touching `references/Hexalith.Builds`, or changing any governance hold):

1. **UI E2E doc-count drift (`5bf26795` / runs `53124799009`, `53131574846`):** Synchronized `docs/operations/e2e-ci-gates.md`, `tests/README.md`, and `tests/Hexalith.Folders.UI.E2E.Tests/README.md` with the actual `tests/Hexalith.Folders.UI.E2E.Tests` source counts (`83` total: `30` Accessibility, `36` Responsive, `12` Smoke, `5` StateLabels; `53` non-accessibility).
2. **AppHost Release catalog composition (`cd50eea2` / run `53003782133`):** Removed the stale Dec 27 root Hexalith cohort pins (`HexalithEventStoreVersion=8.1.1` plus four now-identical pins for `Tenants`/`Memories`/`FrontComposer`/`McpCli`) from `Directory.Packages.props` so Folders and the independently built `Hexalith.Tenants` owner both resolve the shared `Hexalith.Builds` catalog (`Hexalith.EventStore` `8.2.0`).
3. **EventStore `8.2.0` Server readiness compatibility:** Updated `FoldersServerHostCompositionTests.ProductionReadinessReportsHealthyDegradedAndUnavailableDapr` to host an ephemeral loopback `/v1.0/healthz/outbound` stub sidecar for `DAPR_HTTP_ENDPOINT` so EventStore `8.2.0`'s automatic `DaprReadinessCheck` (`AddEventStoreDaprReadiness`) executes honestly across all 5 test rows without weakening any assertion, and regenerated the pending PD10 conformance manifest byte-identically (`381471320837dacba4a69d57acb8c10862d643b4f48068a1d7bdcd616b010ee5`).

- **Ruling:** Removed all five Dec 27 temporary root cohort overrides in `Directory.Packages.props` instead of passing `HexalithEventStoreVersion=8.1.1` into `BuildSelectedTenantsCatalogOwner` — aligns Folders with the Builds `v6.27.1`/`v6.27.2` catalog (`8.2.0`) across AppHost, Tenants, and runtime fixtures, matches prior `b6c34ece` precedent, and avoids drifting behind future CiCd Builds deliveries; cost if wrong: EventStore `8.2.0` behavioral deltas require follow-up (already verified across all Release suites, with the single readiness test updated cleanly).

## Verification & AC Proof

| ID | Implementation (file:line) | Executed Test / Command | Observed Result |
| --- | --- | --- | --- |
| CI-1 (E2E doc-count lockstep) | `docs/operations/e2e-ci-gates.md:4-30`, `tests/README.md:73-132`, `tests/Hexalith.Folders.UI.E2E.Tests/README.md:3-127` | `python3 -B tests/tools/run_complete_project_tests.py --project-name Hexalith.Folders.Contracts.Tests` | Passed (`750/750`, 0 errors, 0 failed, 0 skipped, 0 not run; includes `ConsumerDocsConformanceTests.UiE2eTestCountsStayInLockstepAcrossDocsAndSource` and `NegativeControlsRejectDriftedPackagePinsAndE2eCounts`) |
| CI-2 (AppHost catalog composition) | `Directory.Packages.props:3-4` | `dotnet tests/Hexalith.Folders.AppHost.Tests/bin/Release/net11.0/Hexalith.Folders.AppHost.Tests.dll -noLogo -noColor` | Passed (`213/213` non-explicit, 0 errors, 0 failed, 0 skipped, 20 explicit not run; `FoldersDevelopmentCatalogCompositionTests.SelectedOwnerCatalogBindsFinalAppIdsAndKeepsAllIntentPolicies` passed; `AppHost.Tests` and `Tenants` both resolve `Hexalith.EventStore.Contracts/8.2.0`) |
| EventStore 8.2.0 readiness compatibility | `tests/Hexalith.Folders.Server.Tests/FoldersServerHostCompositionTests.cs:419-490` | `dotnet tests/Hexalith.Folders.Server.Tests/bin/Release/net11.0/Hexalith.Folders.Server.Tests.dll -noLogo -noColor -class Hexalith.Folders.Server.Tests.FoldersServerHostCompositionTests` | Passed (`49/49`, 0 errors, 0 failed, 0 skipped, 0 not run). Prior full `Server.Tests` non-explicit run on EventStore `8.2.0` passed `2,249/2,253` with only the 4 rows of `ProductionReadinessReportsHealthyDegradedAndUnavailableDapr` failing before this test fix. |
| PD10 conformance manifest | `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` | `python3 scripts/generate-pd10-v2-conformance-set.py` (twice) + `Pd10ConformanceSetTests` (inside `Contracts.Tests`) | Byte-identical SHA-256 `381471320837dacba4a69d57acb8c10862d643b4f48068a1d7bdcd616b010ee5`; `Pd10ConformanceSetTests` passed with `production_exposure: disabled` and `approval_status: pending-a6b` preserved |
| Release package-mode build | `Hexalith.Folders.CI.slnx` | `dotnet restore Hexalith.Folders.CI.slnx -p:Configuration=Release -p:UseNuGetDeps=true -p:UseHexalithProjectReferences=false && dotnet build Hexalith.Folders.CI.slnx -c Release --no-restore -m:1 -p:UseNuGetDeps=true -p:UseHexalithProjectReferences=false` | Passed (`0` warnings, `0` errors; `Hexalith.EventStore.Aspire/8.2.0` validated) |
| Solution-wide Release regression sweep (EventStore 8.2.0) | `Hexalith.Folders.CI.slnx` | Individual Release assembly runs (`Testing`, `EventStore`, `Client`, `Folders`, `Integration`, `Workers`, `Cli`, `Mcp`, `UI`, `LoadTests`, `Sample`) + `python3 -B tests/tools/verify-ingress-hosts.py` + `python3 -m scripts.tests.test_release_packages` | All passed (`Testing` 202/202, `EventStore` 280/280, `Client` 481/481, `Folders` 3,434/3,434 + 2 explicit, `Integration` 919/919, `Workers` 372/372, `Cli` 895 passed / 7 Windows-only skipped, `Mcp` 803/803, `UI` 641/641, `LoadTests` 14/14, `Sample` 10/10; `verify-ingress-hosts.py` passed all 5 host/adapter checks; `test_release_packages` 5/5 OK) |
| Whitespace & analyzers | `src/`, `tests/`, `samples/` | `CI=true dotnet format whitespace ... --verify-no-changes --no-restore` and `CI=true dotnet format analyzers ... --verify-no-changes --no-restore --severity warn --exclude-diagnostics CA1822 CA2007` | Passed (exit `0`, zero warnings/changes) |
| Hosted CI & `check.py` / Playwright E2E / live explicit AppHost tests | — | — | `NOT VERIFIED` locally (`check.py` requires clean committed tree including `references/Hexalith.Builds`; hosted CI on pushed `HEAD`, 83-test Playwright `e2e-gates`/`accessibility-gates`, full post-edit `Server.Tests` assembly rerun, and 20 explicit AppHost tests await push/hosted CI) |

## Review

- **Level:** `medium` (independent two-pass review via `research` subagent `ec91edae-48b4-4117-9f70-5f0da60ee4b8`, session model).
- **Verdict:** Clean — zero verified defects across all 6 changed files, downstream callers/consumers, E2E source counts, PD10 manifest digests, and governance constraints.
- **Coverage gaps:** Full post-edit `Server.Tests` assembly rerun (only `FoldersServerHostCompositionTests` `49/49` ran after the single test-file edit), `check.py` + hosted CI (including Playwright `e2e-gates`), explicit live-topology AppHost readiness tests, and Debug source-mode build.
- **Rejected findings:** None.
