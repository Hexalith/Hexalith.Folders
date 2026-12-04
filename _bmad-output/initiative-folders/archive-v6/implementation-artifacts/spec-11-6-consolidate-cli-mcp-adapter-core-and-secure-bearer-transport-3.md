---
title: '11.6 Re-entry: Post-Verification Scope Decision'
type: 'chore'
created: '2026-12-01'
status: 'draft'
route: 'dispatch'
review_loop_iteration: 0
story_key: '11-6-consolidate-cli-mcp-adapter-core-and-secure-bearer-transport'
baseline_commit: 'f5c753251882426af2e3f498bc4cfc153c7ec985'
context:
  - '{project-root}/_bmad-output/implementation-artifacts/epic-11-context.md'
  - '{project-root}/_bmad-output/implementation-artifacts/spec-11-6-consolidate-cli-mcp-adapter-core-and-secure-bearer-transport.md'
  - '{project-root}/_bmad-output/implementation-artifacts/spec-11-6-consolidate-cli-mcp-adapter-core-and-secure-bearer-transport-2.md'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Story 11.6's bounded legacy-adapter consolidation (`4403ef17`), its sole review deferral (`d897a83d`/`bfb301d1`), and a fresh 2026-12-01 Debug adapter/parity verification receipt (`f5c75325`, 2,159/2,159 passing) are already committed on `HEAD` with zero code, test, doc, config, or submodule changes since `3b1fb2d2`, while whole-story closure remains held behind Story 1.17 (`V1Only`, 7 external operational gates) and `execution_authorization_status: held`.

**Approach:** Resolve the user's intended scope for this re-entry against `HEAD` (`f5c753251882426af2e3f498bc4cfc153c7ec985`) before executing any new verification or code work, preserving frozen legacy-adapter policy and Story 1.17 delivery holds unless explicitly renegotiated.

## Boundaries & Constraints

**Always:** Preserve `Hexalith.McpCli` as the sole target CLI/MCP surface (Story 5.15 owns legacy retirement), keep retained 2026-11-16 and 2026-12-01 evidence receipts untouched, run any disposable builds in `TMPDIR` via `run-with-temp`, and report local Linux component evidence limits honestly.

**Never:** Claim local component tests satisfy Story 1.17's 7 hosted/operational gates, silently modify `sprint-status.yaml` (`backlog`), `planning-story-manifest.yaml` (`held`), submodules, or historical approvals, or expand frozen legacy adapters without explicit user authorization.

</frozen-after-approval>

## Open Questions

- Scope of this Story 11.6 re-entry on `HEAD` (`f5c75325`) — options:
  - **Option A: Stop with no new work (Recommended if duplicate trigger / status check)** — discards this draft spec, leaves the repository clean at `f5c75325`, and keeps Story 11.6 `backlog`/`held` behind Story 1.17 until its 7 external operational gates close (you can pivot to an unblocked story instead).
  - **Option B: Run the uncovered local verification lanes omitted from the 2026-12-01 receipt** — executes and records a supplemental hash-bound receipt for what `evidence/story-11-6-reentry-2026-12-01/receipt.json` explicitly did not run: `tests/Hexalith.Folders.Contracts.Tests` (doc/catalog conformance touched by `a6f3cd65` and `d6513d83`), `tests/Hexalith.Folders.Testing.Tests` (`ScaffoldContractTests`), and/or `Release` builds of the CLI, MCP, and parity test projects, without changing production code or delivery holds.
  - **Option C: Explicitly authorize a specific open CLI/MCP deferred-work item or targeted change** — scopes this run to a user-named item currently outside Story 11.6's frozen scope (for example `spec-oq2` `HexalithFoldersApiException<ProblemDetails>` `CanonicalErrorCategory.Success` handling, or `DW-281` parity-oracle generator `AdapterExpectations()`), requiring explicit confirmation because `epics.md:3354` freezes legacy adapter-core work and Story 1.17 remains open.

## Code Map

- `src/shared/AdapterCore/*.cs` -- 11 shared internal CLI/MCP files (deduplicated in `4403ef17`, metadata filtering tightened in `d897a83d`/`bfb301d1`); frozen compatibility surface, do not modify unless Option C authorizes a change.
- `src/Hexalith.Folders.Cli/` & `src/Hexalith.Folders.Mcp/` -- frozen compatibility adapters delegating to `AdapterCore`; do not modify unless Option C authorizes a change.
- `_bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-12-01/receipt.json` (`L25-L68`) -- 2026-12-01 verification receipt for `3b1fb2d2` (2,159/2,159 Debug `-p:UseNuGetDeps=false` CLI, MCP, and `CrossAdapterBehavioralParityTests` passing); explicitly records `Contracts.Tests`, `ScaffoldContractTests`, and `Release`/NuGet builds as not run. Do not modify.
- `_bmad-output/implementation-artifacts/evidence/story-11-6-reentry-2026-11-16/verify.sh` -- immutable reusable verification script; do not modify.
- `tests/Hexalith.Folders.Contracts.Tests/` -- doc/catalog conformance suites affected by `a6f3cd65` and `d6513d83`, omitted from the 2026-12-01 Debug adapter run (candidate for Option B).
- `tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs` -- scaffold contract suite omitted from the 2026-12-01 run (candidate for Option B).
- `_bmad-output/planning-artifacts/planning-story-manifest.yaml` (`L6-L10`, `L2866-L2901`, `L5778-L5801`) & `_bmad-output/planning-artifacts/epics.md` (`L24`, `L3339-L3354`) -- authoritative governance: 11.6 `backlog`/`held`, `ordinary_story_execution_authorized: false`, prerequisite `1.17` `backlog`/`open`, no further adapter-core work planned. Do not modify.
- `_bmad-output/implementation-artifacts/story-1-17-closure-prepared-handoff-2026-11-16.json` (`L3-L8`, `L108-L208`) -- records `V1Only` hold and 7 blocked external/owner operational gates preventing Story 1.17 (and thus 11.6) closure. Do not modify.
- `_bmad-output/implementation-artifacts/deferred-work.md` (`L1176-L1184`, `L1806-L1813`, `L2616-L2619`, `L3094-L3098`) -- 0 open direct Story 11.6 / `AdapterCore` / bearer items; lists open out-of-scope CLI/MCP items (`DW-179`, `DW-281`, `spec-oq2`).

## Tasks & Acceptance

**Execution:**
- [ ] `_bmad-output/implementation-artifacts/spec-11-6-consolidate-cli-mcp-adapter-core-and-secure-bearer-transport-3.md` -- finalize concrete tasks and verification commands (or remove draft if Option A is chosen) once the Open Question is answered -- prevents unapproved or redundant work on a held, already-verified story.

**Acceptance Criteria:**
- Given `HEAD` (`f5c753251882426af2e3f498bc4cfc153c7ec985`), when the user selects Option A, B, or C, then the workflow either stops cleanly with an untouched repository (Option A) or locks an actionable, bounded spec matching the selected option before any execution begins.

## Implementation Notes

## Spec Change Log

## Review Triage Log

## Verification

**Commands:**
- `git status --short` -- expected: clean working tree if Option A is chosen and the draft spec is discarded; otherwise scoped strictly to the approved option's outputs.
