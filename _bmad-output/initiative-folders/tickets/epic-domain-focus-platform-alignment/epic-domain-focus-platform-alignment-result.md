---
title: "Domain-Focus Platform Alignment (Authorized Batch: Stories 11.16 and 11.11)"
epic: "epic-domain-focus-platform-alignment"
status: built
interactive: false
review: medium
baseline_revision: "99171249"
branch: "refactor/stories-11-16-11-11"
---

# Domain-Focus Platform Alignment — Execution Record (Stories 11.16 & 11.11)

- **Authorization:** 2026-12-26 Jerome board authorization (`e37b4a8a`) under `docs/governance/approval-policy.md`.
- **Integration branch:** `refactor/stories-11-16-11-11` (cut from `main` at `e37b4a8a`; `main` untouched; local commits only, not pushed).
- **Preceding review closures on this branch:**
  - `031a034d` — Story `13.2` full multi-lens (`high`) review findings & resolutions recorded in `story-fail-safe-fallback-authorization-policy-and-sidecar-only-app-plan.md` (28 patches left as action items per user decision).
  - `99171249` — Story `13.6` post-fix review findings recorded & all 21 confirmed patches (`F1–F21`) applied and verified on Release (`Hexalith.Folders.CI.slnx`, `Contracts.Tests`, `EventStore.Tests`, `Client.Tests`, `Cli.Tests`, `Mcp.Tests`, `UI.Tests`, `Workers.Tests`, `Tests`, `Server.Tests`, `run-safety-invariant-gates.ps1`, `run-security-redaction-ci-gates.ps1`).
- **Review depth:** `medium` (independent two-pass review scaled by risk and subsystem) executed per story, with all confirmed defects fixed and re-verified fresh on Release.

## Story Status

| Story | Title | Result File | Status | Baseline | Landed Commit |
|---|---|---|---|---|---|
| 11.16 | Replace brittle governance and CI pins with behavioral gates | [`story-replace-brittle-governance-and-ci-pins-with-behavioral-gates-result.md`](tickets/story-replace-brittle-governance-and-ci-pins-with-behavioral-gates-result.md) | built | `99171249` | `3296e1c7` |
| 11.11 | Adopt FrontComposer user-context, token, OIDC, and shared-shell helpers | [`story-adopt-frontcomposer-user-context-token-oidc-and-shared-shell-result.md`](tickets/story-adopt-frontcomposer-user-context-token-oidc-and-shared-shell-result.md) | built | `3296e1c7` | `2ff647ca` |

## Verification & AC Proof

| Requirement / Criterion | Scope | Evidence / Executed Check | Result |
|---|---|---|---|
| R1 (NFR12) — Traceable build, dependency, package, & generated SDK artifacts with zero secrets/tenant data | 11.16, 11.11 | `dotnet build Hexalith.Folders.CI.slnx -c Release -p:UseNuGetDeps=true --no-restore -warnaserror -m:4`, `ScaffoldContractTests` (`Testing.Tests` `202/202`), `Pd10ConformanceSetTests` (`Contracts.Tests` `749/749`), `GitHubDependencyGuardTests` (`5/5`) | PASS (`0 warnings, 0 errors`) |
| R2–R5 (NFR42, NFR43, NFR45, NFR46) — Cross-surface parity & Contract Spine single source of truth | 11.16 | `TransportParityConformanceTests` (`11/11`) using generated `ParityOracle.Rows.Count` bijection + negative controls, `CrossAdapterBehavioralParityTests` (`590/590`), `ConsumerDocsConformanceTests` (`34/34`) | PASS |
| R6–R8 (NFR70, NFR71, NFR73) — Automated behavioral gates, non-vacuity, security & dependency scanning | 11.16, 11.11 | Refactored PowerShell gates (`operations-audit-docs` `15/15`, `provider-error-docs` `19/19`, `consumer-docs` `34/34`, `adr-runbook-docs` `9/9`, `dapr-policy-conformance` `16/16`, `production-observability` `9/9`, `security-redaction-ci` `338/338`, `retention-deletion` `approved`, `baseline-ci` `11/11` classes incl. `[Theory]`), untouched `run-governance-completeness-gates.ps1` (`257+8+3`), `run-safety-invariant-gates.ps1` (`71` + 24 runtime classes + 4 live hosts + CLI/MCP stdio) | PASS |
| Story 11.11 UI auth, user context, token relay, `FrontComposerShell`, read-only console & full browser E2E/WCAG | 11.11 | `Hexalith.Folders.UI.Tests` (`626/626` incl. real `OnTicketReceived` Keycloak `eventstore:tenant` + `Test` `http://` OIDC tests), unfiltered `run-e2e-ci-gates.ps1` (`68/68`), blocking `run-accessibility-ci-gates.ps1` (`23/23`: `8 + 8 + 7`), `run-safety-invariant-gates.ps1` live UI host | PASS |
| Epic `Done when` — Module consumes approved platform seams preserving conformance, runtime consumers, and product-projection ownership | 11.16, 11.11 | Verified across `3296e1c7` & `2ff647ca` for the two authorized stories; remaining Epic 11 stories remain held pending authorization (`tickets.toml`). | PASS (for authorized batch) |
| Live Aspire AppHost + Keycloak OIDC browser round-trip | 11.11 | External Aspire DCP/Keycloak realm not launched in this session (mitigated by real `OnTicketReceived` + Kestrel integration tests with exact `hexalith-realm.json` `"eventstore:tenant"` claim shape) | `NOT VERIFIED` |
| Debug source-reference full build (`Hexalith.Folders.slnx -p:UseNuGetDeps=false`) | 11.16, 11.11 | Pre-existing upstream EventStore/FrontComposer cohort mismatch (`deferred-work.md`); `references/Hexalith.FrontComposer` `v6.6.1..HEAD` confirmed identical across C# auth/shell/options sources | `NOT VERIFIED` |

## Review

- **Story 11.16 (`medium`, 2 parallel independent reviewers):** 10 confirmed findings (`2` high, `7` medium, `1` low) — all 10 fixed, PD10 manifest refreshed with `behavioral-trx-gate-helpers.ps1` and `BehavioralGateVerificationTests.cs`, `_bmad-output/gates/adr-runbook-docs/latest.json` refreshed, and all checks re-verified green before commit `3296e1c7`.
- **Story 11.11 (`medium`, 1 independent reviewer):** 2 confirmed findings (`1` high: missing `"eventstore:tenant"` claim alias breaking AppHost Keycloak `OnTicketReceived` token capture, relay, and `/ready`; `1` medium: dead `Test` `http://` OIDC authority carve-out vs `FrontComposer 6.6.1` `HFC2011`) — both fixed with red→green behavioral tests, PD10 manifest refreshed, and full Release `UI.Tests`, `Contracts.Tests`, `Testing.Tests`, `run-e2e-ci-gates.ps1`, `run-accessibility-ci-gates.ps1`, and `run-safety-invariant-gates.ps1` re-verified green before commit `2ff647ca`.

## Rulings & Friction Notes

- **Ruling (`11.16`):** `Hexalith.CiCd` ownership strictly preserved (zero edits to `.github/workflows/**`, `.github/hexalith-ci.json`, `.github/dependabot.yml`, `references/Hexalith.Builds`, delivered CI/CD blocks, or `.claude/settings.json`).
- **Ruling (`11.11`):** `HermeticTestAuthenticationHandler` remains a documented Development/Test-only seam in `src/Hexalith.Folders.UI/Infrastructure/HermeticTestAuthenticationHandler.cs` because it is absent in `Hexalith.FrontComposer.* 6.6.1` (upstream `Hexalith.FrontComposer#60`). Below-shell Fluent UI primitives remain untouched for Story `11.19`.
- **Separate untouched observations (non-blocking, reported to user for disposition):**
  1. Hardcoded `49` operation counts still exist outside Story `11.16`'s diff in `tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:1720`, `tests/Hexalith.Folders.Mcp.Tests/RegistrationTests.cs:35`, and `tests/Hexalith.Folders.Mcp.Tests/SourcingTests.cs:115`.
  2. `tests/Hexalith.Folders.Contracts.Tests/Deployment/CapacityCalibrationConformanceTests.cs:156` still asserts a hardcoded 8-submodule string literal.
  3. `docs/contract/security-redaction-ci-gates.md:17-20` still documents the legacy 4 category names rather than the 3 class-level categories emitted by `tests/tools/run-security-redaction-ci-gates.ps1`.
