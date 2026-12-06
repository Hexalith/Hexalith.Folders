---
title: 'Maintain the DCP-capable cross-repository verification lane'
type: feature
ticket: 15
created: '2026-12-06'
status: built
baseline_revision: '7f3c2c4fb9bf85a1cdcf49abfa045bcbb1a0f05d'
route: full
route_source: auto
risk: medium
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 0
context: [docs/governance/approval-policy.md, tests/Hexalith.Folders.AppHost.Tests/README.md]
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R1, R2, R3, R4, R5, R6, R7, R8

**Problem:** Live Story 11.15 verification currently depends on hand-run AppHost commands and scattered evidence. A boot, skip, or component diagnostic can be mistaken for a durable pass.

**Approach:** One local, opt-in runner executes reviewed live scenarios against a disposable root-pinned source checkout and emits a metadata-only evidence receipt. Start with the existing authenticated repository durability and fail-closed scenarios.

## Boundaries & Constraints

**Always:** Run real DCP/Dapr, Keycloak, and private broker/state. Keep test assertions and authentication intact. Record what actually ran separately from planned composition and unobserved values. Retain safe metadata only.

**Never:** Substitute a mock, a synthetic diagnostic, a prebuilt assembly, or a stale receipt. No new product behavior, package or gitlink updates, CI/CD changes, or execution against production. The baseline demonstrates the lane, not completion of Epics 4, 6, 10, or 12 or the supported production deployment profile.

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----|----------|--------------|----------------------------|----------------|
| R1, R6, R8 | Preflight | Exact source checkout, declared root owners, toolchain and component inputs | Receipt binds expected and observed pins, safe commands, and ordered results | Dirty/missing/mismatched owner or incompatible cohort blocks before runtime |
| R2, R3, R4, R5, R7 | Live verification | Both reviewed explicit tests on the fresh Debug cohort | A pass requires successful exits, exact passing xUnit selections, persisted-state assertions, and confirmed owning-host replacement | No positive evidence from missing, malformed, skipped, partial, substituted, or failed execution |
| R1, R6, R8 | Reporting | Tool failure or arbitrary test output contains private information | Receipt exposes fixed diagnostic categories and safe typed observations | Child output, XML text, local paths, and credentials are not published |

</frozen-after-approval>

## Code Map

- `.gitmodules`, `Directory.Build.props`, `Directory.Packages.props` and `global.json` define root owners, source mode, and build inputs. Discover pins from the checkout, not a copied version table. `references/Hexalith.Builds/Props/Directory.Packages.props` currently selects EventStore 6.0.0.
- `tests/Hexalith.Folders.AppHost.Tests/FolderDurabilityAcceptanceTests.cs` provides the two explicit tests and milestone labels. `FolderDurabilityAcceptanceFixture.cs` owns private Redis, app IDs, real bootstrap, lifecycle, replay, and cleanup. `AspireFoldersAppHostFixture.cs` is diagnostic-only for this purpose.
- `src/Hexalith.Folders.AppHost/Program.cs` and `DaprComponents/` define composition and safe fingerprint inputs. Platform `infrastructure/keycloak-workload-binding/run_owned.py` provides disposable enrollment and a bounded child lease.
- `tests/Hexalith.Folders.AppHost.Tests/README.md` documents the current commands and exact-one-pass XML contract. Its historical versions are not current toolchain inputs.

## Tasks & Acceptance

**Execution:**

- [x] `tests/tools/run_dcp_verification_lane.py` — validate root-declared source pins and tool availability, record the source and composition fingerprint, run the focused FrontComposer compatibility target, then perform fresh source build and Platform preparation. Build Memories separately as documented. Run each exact test via the Platform launcher and reduce its private xUnit report to metadata. Report the first blocked preparation stage accurately and complete both selected scenario attempts if preparation succeeds.
- [x] `tests/tools/test_run_dcp_verification_lane.py` — exercise source drift, unavailable prerequisites, skipped/failed/wrong/zero-test receipts, missing restart observations, positive receipt structure, and leakage using synthetic inputs that cannot generate live evidence.
- [x] `tests/Hexalith.Folders.AppHost.Tests/README.md` — replace the inline durability launch loop with the shared command. Explain disposable preparation, component boundaries, how to add a reviewed story profile, and how Epic 4/6/10/12 owners consume only their own successful live assertions.

**Acceptance Criteria:**

- R1, R6: When the lane is invoked, its receipt records the selected profile, exact owner revisions and tool values, Dapr component/config fingerprints, safe reproduction commands, and observed outcomes.
- R2, R4, R7: When the baseline passes, its receipt records real durable folder/authority checks, replay, safe denial, and changed process identities for Folders, both Workers, and EventStore while the private data services remain running.
- R1, R5, R8: When a prerequisite or scenario is unavailable or degraded, the lane exits nonzero and the receipt explicitly denies positive evidence eligibility without exposing raw diagnostics.

## Implementation Notes

- 2026-12-06 — Jerome approved this plan and continued implementation. Live execution remains conditional on passing the exact-pin prerequisites.
- The targeted suite passed all 15 regression tests. Independently ran the current runner against the exact root and all 13 owner pins. Source, composition, and .NET SDK preparation passed. The FrontComposer qualification command exited 1 against EventStore 6.0.0, leaving both scenarios `not-run` and positive evidence eligibility `false`. Neither live test ran.
- After applying the six quick-review patches, all 23 focused tests passed and the diff had no whitespace diagnostics. Re-ran the patched runner against the same 13 exact owner pins and verified the receipt's runner digest. The same FrontComposer compatibility gate blocked both live cases without starting runtime services. No findings were deferred and no positive live evidence is claimed.
- After the resumed quick-review pass and applying its five patches (native `daprd` catalog pin enforcement, signal-safe timeout teardown in `Commands.stop()`, `--rm` auto-removal race handling in `FixtureContainers`, preserving primary scenario diagnostics across cleanup failures/cancellation, and documenting Memories' fixed sidecar ports 3502/50002), all 28 focused tests passed and `git diff --check` had no whitespace errors. Re-ran the patched runner (`runnerSha256` `460dd24ee7d37ef8b4e60a4374f988b020e40c5a7ac50455669deaa45eab3f60`) against a clean disposable copy of baseline `7f3c2c4fb9bf85a1cdcf49abfa045bcbb1a0f05d` and all 13 exact owner pins; it exited 1 blocked at `frontcomposer-compatibility` (`frontcomposer-eventstore-qualification-failed`) with both scenarios `not-run` and `positiveEvidenceEligible: false`.

## Plan Change Log

## Review Triage Log

2026-12-06 — Quick review: 1 high, 5 medium, 0 low, 0 false, 0 maybe-false.

| Finding | Verdict | Route | Evidence |
|---------|---------|-------|----------|
| README receipt destination | medium | patch | Local shell creates the untracked receipt before Git validation if the runner and source use the same checkout. |
| Input checkout can switch between pin reads | high | patch | The root commit was captured once, but gitlinks and submodule declarations used `HEAD` again. The snapshot can combine revisions and still pass worktree cleanliness. |
| Incomplete composition metadata | medium | patch | The lease's Keycloak is separate from the AppHost authority. The fixture also starts Forgejo and the AppHost declares Memories graph and vector stores. |
| Restart observation granularity | medium | patch | Runtime records include managed PIDs that the reducer discarded. The fixture proves retained persisted state and targets only owning hosts, but does not independently observe uninterrupted Redis uptime. |
| Implicit Aspire bundle setup | medium | patch | `AspireUseCliBundle` enables SDK `aspire setup` when local DCP or dashboard discovery fails without an explicit bundle path. |
| Detached dependency cleanup after timeout | medium | patch | Platform reaps its child and its own lease. Redis and Forgejo are detached and only removed by managed fixture disposal, which may not finish after forced termination. |

2026-12-06 — Quick review (resumed): 2 high, 2 medium, 1 low, 0 false, 0 maybe-false.

| Finding | Verdict | Route | Evidence |
|---------|---------|-------|----------|
| Native `daprd` version not validated against Builds catalog pin | high | patch | `local_runtime()` only compared `daprdBinary.version` to `daprCliReportedRuntime` (from the same binary) and not `planned["daprControlPlaneCatalogTag"]` (`HexalithDaprRuntimeVersion`), allowing a mismatched host `daprd` (e.g. 1.19.3 vs catalog 1.19.2) to pass preflight. |
| `SIGINT`/`SIGTERM` during timeout teardown interrupts `Commands.stop()` | high | patch | `cancelling` is still `False` during `TimeoutExpired` handling, so a signal during `Commands.stop()` escaped before `SIGKILL`/reap and `record.update()`, leaving child processes alive, ledger status `"not-run"`, and running container cleanup early. |
| `FixtureContainers.remove_verified()` fails on `--rm` container auto-removal race | medium | patch | Redis and Forgejo launch with `--detach --rm` and `DisposeAsync()` calls `docker rm`; a container finishing auto-removal between `ls` and `inspect`/`rm` caused `check(...)` to fail an otherwise clean passing scenario. |
| Primary scenario diagnostic clobbered on cleanup failure or cancellation | medium | patch | `run_lane()` unconditionally overwrote `observation["diagnostic"]` in the `finally:` cleanup error handler and `if cancelled:` block, discarding primary failure diagnostics such as `command-timeout` or `xunit-test-failed`. |
| README omits fixed Memories Dapr sidecar ports | low | patch | `Program.cs` uses `AddHexalithMemoriesSearchIndexServer` defaults (`3502` HTTP, `50002` gRPC) which `FolderDurabilityAcceptanceFixture` and `DaprSelfHostedMtls` preserve, but README listed only EventStore port `3501`. |

## Design Notes

Use a named, code-reviewed scenario rather than arbitrary commands or caller-provided reports. Keep raw child output and XML private and temporary. Reconstruct the receipt from fixed labels, validated hashes and counts, and verified restart observations rather than forwarding message strings. Bind the report to the disposable checkout and fresh binaries, with the runner's version or hash separately identified.

Distinguish Aspire CLI from the SDK-selected DCP binary, Dapr CLI from the sidecar and control plane, and declared image tags from observed image IDs. Label values not observed when preparation fails. Commit `1ca75031c540d5066249b77b478a21ad086db213` records the scoped Story 11.15 authorization and accepted Story 11.2 prerequisite. Leave the historical planning manifest intact.

## Verification

**Commands:**

- `run-with-temp python3 -B -m unittest discover -s tests/tools -p test_run_dcp_verification_lane.py` — pass all targeted harness regressions.
- `run-with-temp python3 -B tests/tools/run_dcp_verification_lane.py --repo "$DCP_CHECKOUT"` — run against a clean disposable copy of the exact root and owner pins. At baseline `7f3c2c4fb9bf85a1cdcf49abfa045bcbb1a0f05d`, `ValidateFrontComposerEventStoreVersion` exited 1 because the pin does not qualify the EventStore 6.0.0 catalog. Expect a nonzero blocked receipt for that cohort. Run live assertions only when prerequisite checks succeed.
- `git diff --check` — no whitespace errors.
