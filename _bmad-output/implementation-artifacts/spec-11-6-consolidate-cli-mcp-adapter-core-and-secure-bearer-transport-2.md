---
title: '11.6 Re-entry: Post-2026-11-16 Adapter Safety Verification'
type: 'chore'
created: '2026-12-01'
status: 'done'
route: 'dispatch'
review_loop_iteration: 0
story_key: '11-6-consolidate-cli-mcp-adapter-core-and-secure-bearer-transport'
baseline_commit: '3b1fb2d241e631ebcf0ba91c1cc470658fee15ca'
context:
  - '{project-root}/_bmad-output/implementation-artifacts/epic-11-context.md'
  - '{project-root}/_bmad-output/implementation-artifacts/spec-11-6-consolidate-cli-mcp-adapter-core-and-secure-bearer-transport.md'
  - '{project-root}/_bmad-output/implementation-artifacts/spec-11-6-verify-current-adapter-safety-and-delivery-hold.md'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Story 11.6's bounded legacy-adapter consolidation (`4403ef17`, 2026-10-23) and its sole review deferral (B3/L3199 dictionary/`JRaw` content filtering, `d897a83d`/`bfb301d1`, 2026-11-25) are already landed, while whole-story closure stays gated behind Story 1.17 (`V1Only`, operational entry HOLD) and `execution_authorization_status: held`. Since the 2026-11-16 verification receipt (`fc302b2c`), 5 adapter/doc commits and 17 build/package commits landed against `HEAD` (`3b1fb2d2`).

**Approach:** Re-verify current `HEAD` (`3b1fb2d2`) across the Debug source-reference CLI, MCP, and cross-adapter parity suites and record a fresh hash-bound dated evidence receipt without modifying production code, documentation, dependencies, or delivery holds.

**Decision:** On 2026-12-01 the user selected **Option A**: re-verify current `HEAD` (`3b1fb2d2`) and record a fresh bounded receipt under `_bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-12-01/`, keeping production code, `docs/sdk/`, retained 2026-11-16 evidence, `sprint-status.yaml` (`backlog`), and Story 1.17 holds unchanged.

## Boundaries & Constraints

**Always:** Preserve frozen legacy-adapter policy (`Hexalith.McpCli` is the target; Story 5.15 owns retirement), existing `AdapterCore` / CLI / MCP production code and tests, `docs/sdk/`, retained 2026-11-16 evidence bytes, refreshed `epic-11-context.md`, and explicit Story 1.17 / `backlog` hold status. Keep captured evidence bytes intact across checkout via local `.gitattributes` and run builds in disposable `TMPDIR` artifacts via `run-with-temp`.

**Never:** Add adapter operations, packages, or public APIs; modify production code, tests, `docs/sdk/`, contracts, dependencies, submodules, historical approval records, or `sprint-status.yaml`; close Story 11.6; or claim local Linux component evidence satisfies Story 1.17, cross-platform, or hosted delivery gates.

</frozen-after-approval>

## Code Map

- `src/shared/AdapterCore/*.cs` (11 internal files) -- shared CLI/MCP core linked by both `.csproj` files; `MetadataOnlyContractResolver.cs` and `MetadataOnlyJson.cs` updated 2026-11-25 (`d897a83d`, `bfb301d1`) to filter content keys in dictionaries, `JToken`, and `JRaw`. Do not modify.
- `src/Hexalith.Folders.Cli/` & `src/Hexalith.Folders.Mcp/` -- frozen compatibility adapters delegating to `AdapterCore` with zero new duplication; post-Nov-16 commits `47a4653c` (`CommandOptions.RequiredId`) and `d6513d83` (`FailureKindProjection.Correct_input`). Do not modify.
- `tests/Hexalith.Folders.{Cli,Mcp}.Tests/` & `tests/Hexalith.Folders.IntegrationTests/AdapterParity/CrossAdapterBehavioralParityTests.cs` -- current `net11.0` verification suites (including `AdapterCoreCompatibilityTests`, `BearerTransportTests`, `MetadataOnlyJsonTests`, `CliReferenceDocumentationTests`, `ParityOracleConformanceTests`). Do not modify.
- `_bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-11-16/verify.sh` -- reusable verification harness (requires `run-with-temp`, takes fresh output dir as `$1`, refuses overwriting existing logs, asserts positive zero-failure/skip/not-run summaries). Reuse by invocation with a fresh 2026-12-01 directory; do not modify retained 2026-11-16 files.
- `Directory.Build.props` & `global.json` -- `.NET 11` (`11.0.100`, `net11.0`), `TreatWarningsAsErrors=true`, `ValidateFoldersDependencyMode` (`FOLDERS001`). Pass `-p:UseNuGetDeps=false` only (never pair with conflicting `UseHexalithProjectReferences`). Do not modify.
- `_bmad-output/planning-artifacts/{planning-story-manifest.yaml,epics.md}` & `_bmad-output/implementation-artifacts/{sprint-status.yaml,story-1-17-closure-owner-intake-2026-11-16.md}` -- governance/hold sources: 11.6 `backlog`/`held`, prerequisite `1.17` `backlog`/`V1Only`/HOLD. Do not modify.

## Tasks & Acceptance

**Execution:**
- [x] `_bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-12-01/.gitattributes` -- create local gitattributes (`* -text`, `.gitattributes text eol=lf`) matching the 2026-11-16 evidence convention -- preserves captured log, platform, and JSON bytes across checkout.
- [x] `_bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-12-01/platform.txt` -- capture `dotnet --info`, `uname -a`, OS/arch/RID environment snapshot -- scopes component verification honestly to this Linux environment.
- [x] `_bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-12-01/Hexalith.Folders.{Cli.Tests,Mcp.Tests,IntegrationTests}-final-{build,tests}.log` -- execute `run-with-temp bash _bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-11-16/verify.sh _bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-12-01` -- proves post-2026-11-16 `AdapterCore`, CLI, MCP, and build changes pass Debug source-reference builds and full adapter/parity suites with zero warnings, errors, failures, skips, or not-run cases.
- [x] `_bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-12-01/receipt.json` -- write receipt recording full `HEAD` SHA (`3b1fb2d241e631ebcf0ba91c1cc470658fee15ca`), initialized submodule revisions and clean states, post-Nov-16 adapter commits covered, exact commands, parsed test counts, SHA-256 digests of every artifact in the 2026-12-01 folder (plus referenced `verify.sh`), and explicit Story 1.17 / `V1Only` / Linux-component evidence limits -- provides tamper-evident auditability.
- [x] `_bmad-output/implementation-artifacts/spec-11-6-consolidate-cli-mcp-adapter-core-and-secure-bearer-transport-2.md` -- record exact verification results and untouched-tree checks in `## Implementation Notes` while keeping `sprint-status.yaml` (`backlog`) and Story 1.17 holds unchanged -- completes the bounded verification record.

**Acceptance Criteria:**
- Given `HEAD` (`3b1fb2d241e631ebcf0ba91c1cc470658fee15ca`), when the reusable verification harness runs into `evidence/story-11-6-reentry-2026-12-01`, then all three Debug `-p:UseNuGetDeps=false` builds exit 0 with 0 warnings/errors and all CLI, MCP, and `CrossAdapterBehavioralParityTests` cases pass with 0 failures, errors, skips, or not-run cases.
- Given the generated `receipt.json`, when every recorded SHA-256 digest is checked against files on disk, then every hash matches verbatim and `evidence/story-11-6-reentry-2026-11-16/` has zero modified or added files.
- Given Story 11.6's frozen-adapter and Story 1.17 hold constraints, when execution completes, then `src/`, `tests/`, `docs/`, build/dependency files, submodules, historical approvals, and `sprint-status.yaml` (`backlog`) remain completely unchanged against `HEAD`.

## Implementation Notes

- **Verified revision:** `HEAD` `3b1fb2d241e631ebcf0ba91c1cc470658fee15ca` (SDK `11.0.100`, `net11.0`, Debug `-p:UseNuGetDeps=false`, Linux `x86_64` / `linux-x64` WSL2, captured in `evidence/story-11-6-reentry-2026-12-01/platform.txt`). Covers all five post-2026-11-16 adapter/doc commits (`47a4653c`, `a6f3cd65`, `d897a83d`, `bfb301d1`, `d6513d83`).
- **Initial harness attempt (`initial-attempt/`):** Running `run-with-temp bash _bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-11-16/verify.sh _bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-12-01` exited `1`. All three Debug builds succeeded with `0` warnings and `0` errors; MCP passed `760/760`, parity passed `587/587`, and CLI passed `811/812` with only `CliReferenceDocumentationTests.ReferenceDocumentsEveryLeafCommandExactlyOnce` failing (`DirectoryNotFoundException` on `$TMPDIR/docs/sdk/cli-reference.md`). Root cause: the retained 2026-11-16 `verify.sh` links `Hexalith.Folders.slnx` and `tests/` into `$TMPDIR`, predating commit `a6f3cd65` (2026-11-24) which added `CliReferenceDocumentationTests` resolving `docs/sdk/cli-reference.md` relative to `ParityOracle.OraclePath`. The initial attempt logs are preserved verbatim under `evidence/story-11-6-reentry-2026-12-01/initial-attempt/`.
- **Final passing run:** Without modifying `tests/`, `docs/`, or the retained 2026-11-16 `verify.sh`, ran `run-with-temp bash -c 'ln -s "$PWD/docs" "$TMPDIR/docs" && exec bash _bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-11-16/verify.sh "$1"' _ _bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-12-01` (exit `0`). Results:
  - `Hexalith.Folders.Cli.Tests`: build exit `0` (`0` warnings, `0` errors), tests exit `0` — **812/812** passed (`0` errors, `0` failed, `0` skipped, `0` not run).
  - `Hexalith.Folders.Mcp.Tests`: build exit `0` (`0` warnings, `0` errors), tests exit `0` — **760/760** passed (`0` errors, `0` failed, `0` skipped, `0` not run).
  - `Hexalith.Folders.IntegrationTests` (`-class '*CrossAdapterBehavioralParityTests'`): build exit `0` (`0` warnings, `0` errors), tests exit `0` — **587/587** passed (`0` errors, `0` failed, `0` skipped, `0` not run).
  - **Total:** **2,159** passed (`+8` vs. 2026-11-16's 2,151), `0` warnings, `0` errors, `0` failures, `0` skips, `0` not run. All disposable build artifacts and symlinks in `$TMPDIR` were removed by `run-with-temp`.
- **Tamper-evident receipt & integrity:** `_bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-12-01/receipt.json` records `HEAD`, all 13 initialized submodule SHAs and clean post-run states, the 5 post-Nov-16 adapter/doc commits, both commands, parsed counts, SHA-256 digests and byte lengths for all 15 files in `evidence/story-11-6-reentry-2026-12-01/` (excluding `receipt.json`, including local `.gitattributes` and `.gitignore` with `!*.log` so root `.gitignore`'s `*.log` rule does not hide captured logs) plus referenced `evidence/story-11-6-reentry-2026-11-16/verify.sh` (`16/16` verified).
- **Untouched-tree & hold verification:** `sync-sprint-status.md` was read and intentionally not applied because the approved frozen scope preserves `sprint-status.yaml` (`backlog`) and Story 1.17 holds. `git status --short`, `git diff --check`, and per-submodule `git status --porcelain` confirmed zero changes to `src/`, `tests/`, `docs/`, build/dependency files, all 13 initialized submodules, retained `evidence/story-11-6-reentry-2026-11-16/`, historical approval/intake files, `planning-story-manifest.yaml`, and `sprint-status.yaml`. Only refreshed `epic-11-context.md`, this spec, and `evidence/story-11-6-reentry-2026-12-01/` are present. Story 11.6 remains `backlog` / `held` behind Story 1.17 (`V1Only`, operational entry HOLD), and no cross-platform, real-provider, or hosted qualification is claimed.

## Spec Change Log

## Review Triage Log

- B1 (`blind-hunter`, `spec-...-2.md:78`) — `false`, rejected: line 78 verbatim reads `_bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-12-01/`; `evidence/` is present.
- B2 (`blind-hunter`, `spec-...-2.md:48,53,69,76`) — `medium`, rejected: fix is to edit this build's spec (excluded by review rules). Exact execution wrapper and deviation are recorded in `## Implementation Notes` and `receipt.json`; replay provenance is patched under B6/B7/E2.
- B3 (`blind-hunter`, `epic-11-context.md:35`) — `medium`, patch: verified regression of 2026-11-16 R1 dropping `observation` and authenticate-before-authority-availability ordering, which risks 503-before-401 disclosure in future Epic 11 specs. Restored exact ordering and observation.
- B4 (`blind-hunter`, `epic-11-context.md:49`) — `medium`, patch: verified ambiguous wording binding `only on ... localhost or literal IP loopback addresses` to both HTTPS and HTTP and dropping explicit pre-emission rejection. Rewrote unambiguously.
- B5 (`blind-hunter`, `epic-11-context.md:37,39`) — `low`, patch: direct phrase restoration of `C9 redaction` (broader than secret filtering) and `C13` parity-contract anchor for downstream Epic 11 specs.
- B6 (`blind-hunter`, `receipt.json:205-215`) — `medium`, patch: verified gap omitting manual relocation of the six initial-attempt logs into `initial-attempt/` before `final_run` reused the output directory. Documented exact `mkdir`/`mv` relocation in `receipt.json`.
- B7 (`blind-hunter`, `receipt.json`) — `low`, patch (metadata) / rejected (new `verify.sh` + negative-control script): approved Option A reuses the retained 2026-11-16 `verify.sh` unchanged rather than authoring a new script; added `rerun_instruction`, `final_run_logs`, and per-lane `build_arguments`/`test_arguments` to `receipt.json`.
- B8 (`blind-hunter`, `spec-...-2.md:20`) — `low`, rejected: fix edits this build's frozen spec (`fc302b2c` accurately cites `source_revisions["."]` inside the 2026-11-16 receipt).
- B9 (`blind-hunter`, `spec-...-2.md:46`) — `low`, rejected: fix edits this build's spec; both `.gitattributes` (with `.gitignore text eol=lf`) and `.gitignore` (`!*.log`) are present on disk, hashed in `receipt.json`, and documented in `## Implementation Notes`.
- B10 (`blind-hunter`, `receipt.json:173-199`) — `medium`, patch: verified `a6f3cd65` and `d6513d83` also touched `Contracts.Tests` doc/catalog conformance suites not run by this adapter verification. Added explicit top-level and per-commit `coverage_scope` fields noting `Contracts.Tests`, `ScaffoldContractTests`, and Release/NuGet builds were not run.
- B11 (`blind-hunter`, `receipt.json:300-316,339-343`) — `low`, patch: refreshed `source_worktrees["."].porcelain_status` with `git status --porcelain -uall` and verified/added `story-1-17-closure-prepared-handoff-2026-11-16.json` and `deferred-work.md` to `protected_tracked_paths_unchanged_from_head`.
- B12 (`blind-hunter`, `epic-11-context.md:59` & `receipt.json:317-329`) — `medium`, patch: verified `planning-story-manifest.yaml` marks `DEC-A8-HOLD` satisfied (`general_execution_hold: false`) while `ordinary_story_execution_authorized: false` and per-story `execution_authorization_status: held` gate remaining Epic 11 stories; clarified `epic-11-context.md:59` and added `story_1_17_handoff` (`story-1-17-closure-prepared-handoff-2026-11-16.json`) to `receipt.json`.
- B13 (`blind-hunter`, `*-final-tests.log`) — `low`, rejected: ANSI sequences and missing trailing newlines are verbatim output of the unmodified retained 2026-11-16 `verify.sh`, matching 2026-11-16 log byte conventions; altering them requires modifying the immutable script or adding a new harness outside Option A.
- B14 (`blind-hunter`, `epic-11-context.md:61`) — `false`, rejected: verified `planning-story-manifest.yaml:6207-6216` and `epics.md` list Story 12.2 prerequisites as `['DEC-A8-HOLD', '12.1', 'EXT-ES-EVENT-EVOLUTION']` (not `11.15`); Story 11.15's authoritative planning consumers are `4.18–4.21, 4.23, 10.8, and 11.21`.
- E1 (`edge-case-hunter`, `spec-...-2.md:76`) — `medium`, rejected: fix edits this build's spec (same spec-edit claim as B2/V1).
- E2 (`edge-case-hunter`, `receipt.json:205-215`) — `medium`, patch: grouped with B6/B7; added explicit `rerun_instruction` in `receipt.json` with `ln -s "$PWD/docs" "$TMPDIR/docs"` targeting a fresh output directory so future verifiers reproduce exit 0 cleanly.
- V1 (`verification-gap`, `spec-...-2.md:76`) — `medium`, rejected: fix edits this build's spec (same spec-edit claim as B2/E1; verification-gap reported no test/code verification gaps).
- **Patch completion:** Re-engaged step-03 subagent (`3617633a-ea2e-4802-b475-1ae10ed2822e`) applied all verified patches in `epic-11-context.md` and `receipt.json` (B3, B4, B5, B6, B7-metadata, B10, B11, B12, E2) without touching any captured logs, `src/`, `tests/`, `docs/`, or `evidence/story-11-6-reentry-2026-11-16/`. Parent post-patch verification re-executed the exact `rerun_instruction` into a disposable `$TMPDIR/reverify` directory (exit 0; 0W/0E across all 3 builds; 812 CLI + 760 MCP + 587 parity = 2,159/2,159 passed), confirmed `verify.sh` still refuses overwriting populated `story-11-6-reentry-2026-12-01` (exit 2), verified 16/16 `receipt.json` SHA-256 digests and byte counts, verified exact `-uall` porcelain status and all 17 protected paths unchanged against `HEAD`, and verified all 13 submodules clean.

## Verification

**Commands:**
- `run-with-temp bash _bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-11-16/verify.sh _bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-12-01` -- expected: exit 0; 0 warnings/errors across all three Debug builds; positive complete zero-failure/skip/not-run summary for CLI, MCP, and `CrossAdapterBehavioralParityTests`.
- `sha256sum` verification against every path recorded in `_bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-12-01/receipt.json` -- expected: 100% match.
- `git status --short` and `git diff --check` -- expected: clean whitespace; only refreshed `epic-11-context.md`, this spec, and `_bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-12-01/` present.

**Manual checks:**
- Confirm every initialized submodule reports a clean working tree and matches its recorded revision in `receipt.json`.
- Confirm `receipt.json` states Story 11.6 remains `backlog` / `held` behind Story 1.17 (`V1Only`) and claims no hosted or cross-platform qualification.
