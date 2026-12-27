---
title: "Replace brittle governance and CI pins with behavioral gates"
ticket: 16
status: done
baseline_revision: "99171249"
review: medium
---

# Story 11.16 — Replace brittle governance and CI pins with behavioral gates

## Scope & Authorization

- **Decision (2026-12-26, `e37b4a8a`):** Jerome authorized scoped execution for Story `11.16` ahead of Story `11.11`, scoped to known brittle pins including the 3 `GATE-VACUOUS` doc-gate scripts and `ScaffoldContractTests` within `Hexalith.CiCd` ownership rules.
- **`Hexalith.CiCd` ownership preserved:** Zero edits to `.github/workflows/**`, `.github/hexalith-ci.json`, `.github/dependabot.yml`, `references/**`, delivered CI/CD instruction blocks, `.claude/settings.json`, historical approval digests, `hexalith.folders.v2.yaml`, or immutable historical PD10 manifests.

## Requirement evidence

The [batch verification table](../epic-domain-focus-platform-alignment-result.md#verification--ac-proof) records the shared checks. The results below cover this story's contribution to the [epic requirements](../epic-domain-focus-platform-alignment.md#requirements).

- **R1** — The package resolution and scaffold checks tie build inputs to the catalog and project inventory.
- **R2, R3, R4 and R5** — Generated operation counts, bijection checks and cross-adapter scenarios detect parity drift against the versioned contract. These checks do not qualify deployed McpCli operations.
- **R6, R7 and R8** — Negative controls and test discovery reject empty, incomplete and stale results. The governance, safety and redaction suites preserve the existing verification paths. Release scans and provider credential qualification remain separate.

## Closure verification, 2026-12-27

The local Release package build on `2c331c6f` passed without warnings or errors. Contracts (750), scaffolding (202), Client (481), MCP (803), transport parity (11), cross-adapter parity (590) and package guards (5) passed without skips. All eight refactored gates passed, including 15 operations audit, 19 provider error and 34 consumer documentation cases. Governance (257, 8 and 3) and safety (71 plus runtime and host checks) passed. The initiative trace passed. Closure covers the behavioral gates only, with the separate [Server probe discrepancy](../../epic-security-and-operational-hardening/tickets/story-fail-safe-fallback-authorization-policy-and-sidecar-only-app-result.md) still open.

## Implemented Changes

1. **Dynamic Behavioral Non-Vacuity Gate Engine (`tests/tools/behavioral-trx-gate-helpers.ps1` + 10 gate scripts):**
   - Replaced hardcoded `$runnerMethods` arrays (including deleted `ContractSpineWorkflowAndBaselineCiWire*` entries) with dynamic `Microsoft.Testing.Platform` `--list-tests` discovery + namespace-safe fail-closed TRX verification (`Test-BehavioralTrxGateResult`) in:
     - `tests/tools/run-operations-audit-docs-gates.ps1` (15/15)
     - `tests/tools/run-provider-error-docs-gates.ps1` (19/19; replaced stale `47`/`43` count label)
     - `tests/tools/run-consumer-docs-gates.ps1` (34/34; captured 4 previously omitted tests; replaced stale `47-tools` label)
     - `tests/tools/run-adr-runbook-docs-gates.ps1` (9/9; removed retired `.github/workflows/contract-spine.yml`; added `backup-restore.md` to manifest; refreshed `_bmad-output/gates/adr-runbook-docs/latest.json`)
     - `tests/tools/run-dapr-policy-conformance-gates.ps1` (expanded from 9 hardcoded to all 16 live tests)
     - `tests/tools/run-production-observability-gates.ps1` (9/9)
     - `tests/tools/run-security-redaction-ci-gates.ps1` (expanded from 15 pinned methods to full 338 tests across `SafetyInvariantGateTests`, `AuditOpsConsoleContractGroupTests`, and `GovernanceCompletenessGateTests`)
   - Unified `tests/tools/run-baseline-ci-gates.ps1` `Invoke-BaselineSelectedClass` onto MTP `--list-tests` + isolated per-class TRX temp directories (`test-case` multiset matching covering `[Theory]` classes cleanly without stale `.trx` reuse) and removed the 7 deleted workflow-YAML conformance classes retired in `b2a4ce7e`.
   - Removed `.github/workflows/` YAML reads/coupling from `tests/tools/run-retention-deletion-gates.ps1` and `tests/tools/run-capacity-calibration-gates.ps1` while preserving all Folders-owned behavioral gates.
2. **Lockstep Conformance Suites & Behavioral Negative Controls (`tests/Hexalith.Folders.Contracts.Tests/Deployment/`):**
   - Added `BehavioralGateVerificationTests.cs` executing `tests/tools/behavioral-trx-gate-helpers.ps1` via real `pwsh` against synthetic positive/negative TRX and `--list-tests` fixtures (zero tests `GATE-VACUOUS`, missing/dropped `[Fact]` or `[Theory]` row, unexpected class, `Failed`/`NotExecuted`/`Skipped`/`Inconclusive` outcomes, non-zero exit code, stale TRX, parser drift) plus hardened root-submodule command validation against `.gitmodules`.
   - Updated `OperationsAuditDocsConformanceTests.cs`, `ProviderErrorDocsConformanceTests.cs`, `ConsumerDocsConformanceTests.cs`, `AdrRunbookDocsConformanceTests.cs`, `ProductionObservabilityConformanceTests.cs`, `RetentionAndTenantDeletionConformanceTests.cs`, and `CapacitySmokeCiWorkflowConformanceTests.cs` to derive counts/inventories from authoritative live sources (OpenAPI spine, parity oracle, C# attributes/enums, ADR/runbook manifest, `.gitmodules`) with behavioral negative controls.
3. **`ScaffoldContractTests` & Hardcoded Parity/Dependency Pins:**
   - Refactored `tests/Hexalith.Folders.Testing.Tests/Helpers/ScaffoldProjectReferencePolicy.cs` and `tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs` to derive project inventories from `tests/fixtures/scaffold-project-references.xml` + `.slnx` + tracked/discovered projects, derive submodule paths/exclusions dynamically from `.gitmodules` cross-checked against `160000` gitlinks, enforce exact order-insensitive `<NoWarn>` token-set equality, cross-check `global.json` SDK major.minor against `Directory.Build.props` `<TargetFramework>`, enforce `alignmentRule` allowlist + real `exact-manifest` validation on `package-version-exceptions.json`, and add behavioral negative counterexamples for every refactored guard.
   - Replaced hardcoded `49` counts in `tests/shared/Parity/ParityScenarios.cs` and `tests/Hexalith.Folders.Server.Tests/TransportParityConformanceTests.cs` with `ParityOracle.Rows.Count` + duplicate-preserving `EvaluateOperationBijection` and negative counterexample tests.
   - Replaced verbatim `Octokit 14.0.0` string pin in `tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubDependencyGuardTests.cs` with `XDocument`-parsed central package resolution (handling `Include`, `Update`, `Remove`, child `<Version>`, and unconditional scoping) matched against `docs/contract/provider-compatibility-catalog.md`, plus negative counterexamples.
4. **PD10 Conformance Manifest Lockstep:**
   - Added `tests/Hexalith.Folders.Contracts.Tests/Deployment/BehavioralGateVerificationTests.cs` and `tests/tools/behavioral-trx-gate-helpers.ps1` to `scripts/pd10-v2-story-owned-paths.txt` and regenerated `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml`.

## Verification & AC Proof

| Requirement / Criterion | Command / Check | Result |
|---|---|---|
| Release full-solution build (`-warnaserror`) | `dotnet build Hexalith.Folders.CI.slnx --configuration Release -p:UseNuGetDeps=true --no-restore -warnaserror -m:4` | PASS (`0 warnings, 0 errors`) |
| PD10 manifest & all Contracts conformance + negative controls | `dotnet tests/Hexalith.Folders.Contracts.Tests/bin/Release/net11.0/Hexalith.Folders.Contracts.Tests.dll -noLogo -noColor` | PASS (`750/750`, `0` failed, `0` skipped) |
| Client & MCP generated parity-count follow-ups | `dotnet tests/Hexalith.Folders.Client.Tests/bin/Release/net11.0/Hexalith.Folders.Client.Tests.dll -noLogo -noColor` & `Mcp.Tests` | PASS (`481/481` & `801/801`, `0` failed, `0` skipped) |
| Scaffold, project-ref, build-config, submodule & litter behavioral gates | `dotnet tests/Hexalith.Folders.Testing.Tests/bin/Release/net11.0/Hexalith.Folders.Testing.Tests.dll -noLogo -noColor` | PASS (`202/202`, `0` failed, `0` skipped) |
| Generated parity denominator & bijection negative controls | `dotnet tests/Hexalith.Folders.Server.Tests/bin/Release/net11.0/Hexalith.Folders.Server.Tests.dll -noLogo -noColor -class '*TransportParityConformanceTests'` & `IntegrationTests` `*CrossAdapterBehavioralParityTests` | PASS (`11/11` & `590/590`) |
| Central Octokit package-version resolution & negative controls | `dotnet tests/Hexalith.Folders.Tests/bin/Release/net11.0/Hexalith.Folders.Tests.dll -noLogo -noColor -class '*GitHubDependencyGuardTests'` | PASS (`5/5`, `0` failed, `0` skipped) |
| All 3 previously `GATE-VACUOUS` doc-gate scripts + 5 sibling refactored gates | `pwsh -NoProfile -File tests/tools/run-{operations-audit-docs,provider-error-docs,consumer-docs,adr-runbook-docs,dapr-policy-conformance,production-observability,security-redaction-ci,retention-deletion}-gates.ps1 -SkipRestoreBuild -Configuration Release` | PASS (`15/15`, `19/19`, `34/34`, `9/9`, `16/16`, `9/9`, `338/338`, `policy_status=approved`) |
| `run-baseline-ci-gates.ps1` `Invoke-BaselineSelectedClass` across all 11 `runner_classes` (incl. `[Theory]` classes) | Live `pwsh` execution against built Release `Contracts.Tests` | PASS (`11/11` classes, incl. `ConsumerDocsConformanceTests` `34/34` & `BehavioralGateVerificationTests` `12/12`) |
| Untouched safety & governance gates un-narrowed | `pwsh -NoProfile -File tests/tools/run-governance-completeness-gates.ps1 -SkipRestoreBuild` & `run-safety-invariant-gates.ps1 -SkipRestoreBuild` | PASS (`257+8+3` & `71` + 24 runtime classes + 4 hosts + CLI/MCP stdio) |
| Whitespace & analyzer hygiene | `git diff --check`, `dotnet format whitespace --verify-no-changes`, `dotnet format analyzers --verify-no-changes` | PASS (`0` issues) |

## Review

- **Level:** `medium` (two independent file-group reviewers: Group A over gate scripts / `Contracts.Tests` / PD10 / cross-group contracts; Group B over `ScaffoldContractTests` / `ParityScenarios` / `TransportParityConformanceTests` / `GitHubDependencyGuardTests` / shared callers). Both `Checked:` lists verified complete.
- **Confirmed findings fixed (10/10) and re-verified fresh:**
  - `A1` (High): Bound `tests/tools/behavioral-trx-gate-helpers.ps1` into `scripts/pd10-v2-story-owned-paths.txt` and regenerated PD10 manifest.
  - `A2` (Medium): Hardened C# & PowerShell root-submodule command validators to inspect every `git submodule update` invocation (catching omitted `--checkout`, bare `--init`, reordered/extra flags, undeclared/nested paths).
  - `A3` (Medium): Restored exact count & filename-set equality in `AdrRunbookLatestReportStaysMetadataOnlyAndMatchesInventory` and refreshed tracked `_bmad-output/gates/adr-runbook-docs/latest.json`.
  - `A4` (High) & `A5` (Medium): Unified `run-baseline-ci-gates.ps1` `Invoke-BaselineSelectedClass` onto MTP `--list-tests` + isolated temp TRX directories (`test-case` multiset matching), fixing `[Theory]` classes and eliminating stale `.trx` reuse; removed dead xUnit assembly helpers.
  - `B1` (Medium): Restored exact order-insensitive token-set equality (`SetEquals`, rejecting extras/commas/duplicates) in `ScaffoldContractTests.ValidateAppHostNoWarnPolicy`.
  - `B2` (Medium): Cross-checked `global.json` SDK major.minor against `Directory.Build.props` `<TargetFramework>`.
  - `B3` (Medium): Restricted `alignmentRule` to `{"exact-catalog-package", "exact-manifest"}`, enforced `"exact-catalog-package"` on `apphost-sdk`, and verified real `dotnet-tools.json` tool/version matching for `"exact-manifest"`.
  - `B4` (Medium): Hardened `GitHubDependencyGuardTests.CollectPackageVersions` for `Remove`, orphan `Update`, conditional child `<Version>`, and dual/multiple version declarations.
  - `B5` (Low): Replaced residual `"references/Hexalith.Tenants"` hardcode in `CanonicalInitCommandRejectsUnsafeAndNonCanonicalVariants` with dynamic index selection.
- **Separate follow-ups included per user choice (`yes`) and verified (`medium` follow-up review: PASS, 0 defects):**
  - Replaced remaining hardcoded `49` operation counts with `ParityScenarios.ExpectedOperationCount` in `tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:1721`, `tests/Hexalith.Folders.Mcp.Tests/RegistrationTests.cs:35`, and `tests/Hexalith.Folders.Mcp.Tests/SourcingTests.cs:116`.
  - Replaced legacy 8-submodule literal in `tests/Hexalith.Folders.Contracts.Tests/Deployment/CapacityCalibrationConformanceTests.cs` with `BehavioralGateVerificationTests.AssertValidRootSubmoduleCommands` plus `RootSubmoduleCommandValidationRejectsRecursiveAndUndeclaredPaths`.
  - Synchronized `docs/contract/security-redaction-ci-gates.md` with `tests/tools/run-security-redaction-ci-gates.ps1` (3 dynamic class-level categories, flags, TRX discovery flow, and module-owned `.github/actions/after-unit-tests/action.yml`) and regenerated the PD10 manifest (`1,952/1,952` digests verified).
