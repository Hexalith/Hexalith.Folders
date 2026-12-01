---
title: 'Complete the next seven eligible deferred Folders items'
type: 'chore'
created: '2026-12-01'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
baseline_commit: '3f8f97d2effd48bb1ffe9deb9fc5e0ca16454dff'
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Implement seven eligible items from `_bmad-output/implementation-artifacts/deferred-work.md` in priority order (severity order, then ledger order across numbered `DW-*` and legacy `L<line>` entries at baseline `3f8f97d2effd48bb1ffe9deb9fc5e0ca16454dff`). Implement each item fully in a dedicated subagent and commit each item separately with a Conventional Commit message referencing the item. Skip blocked or no-longer-relevant items with reasons and continue in priority order so seven items are completed in total. Update the deferred-work ledger, run build and test verification, and report completed items and commit hashes, skipped items and reasons, build and test results, and the remaining open deferred-work count.

</frozen-after-approval>

## Implementation Notes

Baseline commit: `3f8f97d2effd48bb1ffe9deb9fc5e0ca16454dff`. `L` references identify legacy entries by their line number at that baseline. Priority order follows explicit severity (`high`, `medium`), then untagged ledger order across numbered `DW-*` and legacy `L<line>` entries.

### Completed Implementation Commits

| Item | Commit | Summary |
| --- | --- | --- |
| `DW-275` (`L1767`) | `12ce0c8ce5103149e64dd1e94bf092663e7a4f5d` | Emitted OTel `Activity.Current?.SetTag` tags (`hexalith.folders.archive_gate.allowed_invariant_violation`, `hexalith.folders.archive_gate.unknown_outcome`) in `FolderArchiveTenantGate.Map`, matching `FolderAccessTenantGate`, with isolated `ActivityListener` tests and refreshed pending PD10 manifest. |
| `L2576` | `d3e43205d4025ae75bfecb29dfd728d41815d15d` | Fixed drifted `ModelContextProtocol` (`2.4.0`), `System.CommandLine` (`3.0.0`), and E2E non-accessibility (`41`) literals in `docs/sdk/mcp-reference.md`, `docs/sdk/cli-reference.md`, and `docs/operations/e2e-ci-gates.md`; added central-package and UI E2E source-derived lockstep conformance guards and negative controls in `ConsumerDocsConformanceTests`; refreshed pending PD10 manifest. |
| `L2580` | `37da86751ec255e68cd8d51277b0aeef8b715eda` | Added `TrackedRepositoryInventoryContainsNoForbiddenLitter` (`git ls-files -z`) and negative controls in `ScaffoldContractTests` guarding `*.lscache`, `_tmp*` segments, and `_bmad/**/*.bak`. |
| `L2696` | `9e4ece5422a1dc58877c547613dcfec0df4acf9e` | Bound `_bmad-output/gates/baseline-ci/latest.json` in `tests/tools/run-baseline-ci-gates.ps1` to deterministic SHA-256 `source_state` with `-VerifyReportFreshness`, `-InvalidateStaleReport`, mid-run mutation detection, updated docs, end-to-end `pwsh` conformance tests, and refreshed pending PD10 manifest. |
| `L2700` | `730787b698b16d6de2726705d7f78ecaa7aabffa` | Added source-independent `Pd10RuntimeProblemVocabularyConformanceTests` verifying live server Problem Details payloads and writer inventory directly against `hexalith.folders.v2.yaml`, fixed `confidential_operation_not_durable` `clientAction`, `traceId` stripping, and closed `details.visibility` checks in `Pd10V2CandidateCompatibilitySeam`, and refreshed pending PD10 manifest. |
| `L2756` | `26b4b4919427107a0af4c14e8a15dd660576e770` | Distinguished post-advertisement-read cancellation (`ObservationCancelled`) from pre-dispatch cancellation (`CancellationBeforeDispatch`) in `ForgejoSmartHttpGitTransport`/`ForgejoNativeOperationState`, mapped caller cancellation to non-retryable `ProviderFailureKnown` in `ForgejoFailureMapper`/`ForgejoProvider.Operations` while keeping timeouts retryable, added regression tests, and refreshed pending PD10 manifest. |
| `L2760` | `4ae09963f45b72f1050a6d8530db8a40db3c8c6d` | Replaced the process-wide static `NativeOperationGate` with a per-client reference-counted `ForgejoNativeOperationGate`, replaced eager `transportInvoked` with shared `ForgejoCommitDispatchState` tracking across `ForgejoSmartHttpGitTransport.CommitAsync`, added concurrency/disposal/dispatch tests, and refreshed pending PD10 manifest. |
| Review fixes | `aba6c975d7dd2dbf28bcbc63311c4a283c06cf01` | Patched all 10 actionable Blind Hunter findings across Forgejo gate ABA race & deferred `HttpClient` disposal, Forgejo timeout-vs-cancellation disambiguation, PD10 `lock_expired` `details.leaseStatus` & expanded writer inventory/execution, baseline-CI `source_state` inputs & fail-closed checks, `ConsumerDocsConformanceTests` parser & MSBuild condition hardening, archive-gate test tag constants, and `ScaffoldContractTests` git env isolation & timeout draining; refreshed pending PD10 manifest. |

### Skipped Entries (Priority Order)

| Ledger reference | Disposition |
| --- | --- |
| `DW-329`, `DW-344` (high/medium) | Already resolved: `.github/workflows/ci.yml` and `tests/tools/run_complete_project_tests.py` run `tests/Hexalith.Folders.Server.Tests`. |
| `DW-330` (high) | Already resolved: `ProviderOperationSourceResolutionResult.cs` fixed in `5245ed9f`; `dotnet format whitespace` exits 0. |
| `DW-317` (medium) | Blocked: requires governed OpenAPI Contract Spine revision and regenerated consumers. |
| `DW-319` (medium) | Already resolved: `FolderCanonicalErrorMapper` has live callers in `FolderDomainProcessor` and `FoldersDomainServiceEndpoints`. |
| `DW-343` (medium) | Already resolved: GitHub replay fixtures include `PriorCanonicalRepositoryId` (`f3337bf0`). |
| `DW-357` (medium) | Blocked: requires cross-owner freshness policy decision with external `Hexalith.EventStore`. |
| `DW-41`, `DW-58`, `DW-233`, `DW-282`, `DW-284`, `DW-291`, `DW-292` | Already resolved in prior production wiring, safety-gate, and Story 10.7 / 12.1 landings. |
| `DW-259`, `DW-295`, `DW-297`, and 55 other untagged `DW-*` entries | Blocked or obsolete: `DW-259` superseded in Story 12.1; `DW-295` blocked on unfinished Story 12.6 injection seam; `DW-297` blocked on closed OpenAPI `WorkspaceTransitionEvidence.eventName` enum and unfinished Story 12.6 / `L2428` wiring; remaining 55 blocked on Contract Spine Do-Not-Touch (22), backlog stories 11.10/4.18/11.15/11.16/12.5 (10), external/policy/keep-open decisions (5), or conditional "revisit if..." notes (18). |
| `L2357`–`L2444`, `L2448`, `L2547`, `L2551` | Already resolved, obsolete, or blocked: `L2357`–`L2444` audited at `3f8f97d2` (`L2436`, `L2440` closed); `L2448` resolved in `05247925` (`FoldersCatalogAdapterSource.Create()`); `L2547` reconciled (`spec-11-4` and `sprint-status.yaml` both `done`); `L2551` resolved (`FolderCanonicalErrorMapper.ForDomain` called on live paths; `ToArchiveGatewayProblem` intentionally uses `TryGetStatus`). |
| `L2466`, `L2503`, `L2507`, `L2513` | Blocked or obsolete: `L2466` blocked on active-vs-tombstone retention design (`FolderIndexingStatusQueryHandler` and tests require `Tombstoned` entries); `L2503` blocked on backlog Stories 12.5/4.20/11.15; `L2507` and `L2513` obsolete historical Sep 2026 dirty-tree/Builds-gitlink notes. |
| `L2590`, `L2594`, `L2598`, `L2620`, `L2652`, `L2680`, `L2684`, `L2688`, `L2692`, `L2704`, `L2742` | Already resolved: OQ2/OQ3/OQ4 design-approved; `Oq2ProblemProjection` rejects `category: "success"` (`ClientGenerationTests:1276`); `planning-story-manifest.yaml` regenerated with uniform `accepted_terminal_references`; Sep 2026 CI/CD alignment failures fixed; `Directory.Packages.props` pins Dapr `17.0.0-preview...`; `L2742` is already a resolved preflight note (`scripts/validate-publication-preflight.sh:70-74`). |
| `L2602`, `L2606`, `L2610`, `L2630`, `L2634`, `L2638`, `L2642`, `L2662`, `L2666`, `L2670`, `L2674`, `L2708`, `L2712`, `L2716`, `L2720`, `L2724`, `L2728`, `L2732`, `L2752` | Blocked or obsolete: `L2602`/`L2606` blocked on Story 4.23 / OQ1 runtime design; `L2610` obsolete Sep 2026 EventStore gitlink move; `L2630`–`L2642` blocked on upstream `Hexalith.AI.Tools` `/pushall` skill ownership; `L2662`–`L2674` blocked on PD6 hash-pinned NFR relock and fresh OQ4 approvals; `L2708`–`L2732` blocked on Story 1.17 owner governance decisions and route telemetry; `L2752` blocked on backlog Story 11.15 DCP CI lane. |

## Review Triage Log

One context-free Blind Hunter review covered `3f8f97d2..4ae09963` (321.08 kB, floor 10) and reported 12 findings:

- **Medium, fixed (Finding 1).** Packed `ForgejoNativeOperationGate` disposed bit and reference count into one atomic `int _state`, eliminating the ABA race in `TryAddReference`; added concurrency stress test.
- **Medium, fixed (Finding 2).** Passed `_client.Dispose` as the `ForgejoNativeOperationGate` drain callback so `ForgejoHttpApiClient.DisposeAsync` disposes `_client` immediately when idle and defers disposal until active permits/waiters finish; added deferred-disposal test.
- **High, fixed (Finding 3).** Split `ForgejoHttpApiClient.GetOperationStatusAsync`'s `catch (OperationCanceledException)` on `cancellationToken.IsCancellationRequested` so HTTP timeouts map to retryable `OperationTimedOut` instead of non-retryable `ObservationCancelled`; added regression tests.
- **Medium, fixed (Finding 4).** Guarded `OperationCanceledException` catches on `cancellationToken.IsCancellationRequested` in `ForgejoProvider.Operations.cs` (`StageFileChangesAsync` and `GetOperationStatusAsync`) so non-caller timeouts map to `OperationTimedOut` and caller cancellations map consistently; added regression tests.
- **Low/Pre-existing, split fixed & deferred (Finding 5).** Replaced raw tag string literals in `FolderArchiveAuthorizationGateTests` with `FolderArchiveTenantGate.AllowedInvariantViolationTag` and `UnknownOutcomeTag`. Deferred pre-existing untagged `FolderCreateTenantGate.Map` (outside DW-275's archive-gate scope) to `deferred-work.md`.
- **Medium, fixed (Finding 6).** Normalized `details["leaseStatus"] = "expired"` for `lock_expired` in `Pd10V2CandidateCompatibilitySeam.NormalizeHistoricalProblem` and tightened `Pd10RuntimeProblemVocabularyConformanceTests` to require exact HTTP 410 `lock_expired` instead of permitting a 503 fallback.
- **Medium, fixed (Finding 7).** Expanded `Pd10RuntimeProblemVocabularyConformanceTests` server writer inventory to also scan `TypedResults.Problem(`, `new [Http][Validation]ProblemDetails`, `IProblemDetailsService`, and all `application/problem+json` sites, and added live payload execution tests for all 8 `/process`, `/project`, and v1 lifecycle `Results.Problem` sites.
- **Medium, fixed (Finding 8).** Expanded `run-baseline-ci-gates.ps1` `source_state` inputs to include `.github/`, `docs/`, `deploy/`, `scripts/`, `Hexalith.Folders.slnx`, `.gitmodules`, and `references/Hexalith.Builds/Props/Directory.Packages.props` (excluding Python caches), updated `docs/operations/baseline-ci-gates.md`, and added `docs/`/`scripts/` mutation tests.
- **Medium, fixed (Finding 9).** Passed all checked pathspecs directly to `git status --porcelain` so uncommitted root-file deletions mark `working_tree_clean: false`, failed closed on symlinks in checked inputs, guarded `[long]` `input_count > int.MaxValue` overflow, rejected `-InvalidateStaleReport` without `-VerifyReportFreshness`, aligned `_bmad-output/gates/` exclusion rules, and added regression tests.
- **Medium/External-owner, deferred (Finding 10).** Kept `_bmad-output/gates/baseline-ci/latest.json` unfalsified (now invalidated as `stale` by `-VerifyReportFreshness`) and deferred clean-run refresh plus `Hexalith.CiCd`-owned CI workflow wiring to `deferred-work.md`.
- **Medium, fixed (Finding 11).** Hardened `ConsumerDocsConformanceTests` to reject disagreeing duplicate E2E area counts, reject `Skip =` on E2E tests, handle combined attribute lists, preprocessor directives, and nested interpolated quotes, treat empty-string MSBuild properties as unset defaults, fail closed on unsupported conditional wrappers over tracked packages, and added negative controls.
- **Medium, fixed (Finding 12).** Stripped `GIT_DIR`/`GIT_WORK_TREE`/`GIT_INDEX_FILE`/`GIT_COMMON_DIR`/`GIT_OBJECT_DIRECTORY`/`GIT_ALTERNATE_OBJECT_DIRECTORIES` in `ScaffoldContractTests.ReadTrackedRepositoryPaths` and drained/observed stdout/stderr tasks on timeout.

## Verification

All checks ran on the final code commit (`aba6c975d7dd2dbf28bcbc63311c4a283c06cf01`):

- `dotnet build Hexalith.Folders.CI.slnx -c Release -p:UseNuGetDeps=true --no-restore -warnaserror -m:1 -nr:false`: **Build succeeded, 0 Warning(s), 0 Error(s)**.
- `dotnet format whitespace Hexalith.Folders.CI.slnx --verify-no-changes --no-restore --include ./src/ ./tests/ ./samples/`: **exit 0**.
- `python3 -m pytest -q scripts/tests`: **76 passed, 89 subtests passed**.
- All 15 .NET test projects passed individually (**9,525 passing tests**, 0 failed, 0 errors, 0 skipped; 29 explicit opt-in Not Run across `Hexalith.Folders.Tests` [2], `Hexalith.Folders.AppHost.Tests` [16], and `Hexalith.Folders.Server.Tests` [11]):
  - `Hexalith.Folders.Sample.Tests`: 10/10
  - `Hexalith.Folders.Cli.Tests`: 812/812
  - `Hexalith.Folders.Client.Tests`: 447/447
  - `Hexalith.Folders.Contracts.Tests`: 800/800
  - `Hexalith.Folders.EventStore.Tests`: 218/218
  - `Hexalith.Folders.IntegrationTests`: 888/888
  - `Hexalith.Folders.LoadTests.Tests`: 12/12
  - `Hexalith.Folders.Mcp.Tests`: 760/760
  - `Hexalith.Folders.Testing.Tests`: 154/154
  - `Hexalith.Folders.Tests`: 2,702 passed (2 explicit opt-in Forgejo Not Run)
  - `Hexalith.Folders.UI.Tests`: 558/558
  - `Hexalith.Folders.Workers.Tests`: 208/208
  - `Hexalith.Folders.AppHost.Tests`: 177 passed (16 explicit opt-in AppHost Not Run)
  - `Hexalith.Folders.UI.E2E.Tests`: 64/64
  - `Hexalith.Folders.Server.Tests`: 1,715 passed (11 explicit opt-in Keycloak SPI Not Run)
- After closing 7 verified items (`DW-275`, `L2576`, `L2580`, `L2696`, `L2700`, `L2756`, `L2760`) and recording 2 deferred review follow-ups, **199 strictly open deferred-work entries** remain in `_bmad-output/implementation-artifacts/deferred-work.md` (72 numbered `DW-*` entries with `status: open`, 116 structured legacy `- source_spec:` entries, and 11 freeform legacy bullets; 208 total without an explicit `status: done` line when including 9 historical `status: resolved*` entries).
