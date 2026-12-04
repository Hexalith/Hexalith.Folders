---
title: '11.7 consolidate deterministic time context and path test helpers'
type: 'refactor'
created: '2026-09-21'
status: 'done'
route: 'dispatch'
review_loop_iteration: 0
baseline_commit: '84d5444ba4480cf8c8b78c818aadd28fff7f0d1b'
story_key: '11-7-consolidate-deterministic-time-context-and-path-test-helpers'
context:
  - '{project-root}/_bmad-output/implementation-artifacts/epic-11-context.md'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Tests repeat immutable clocks, tenant/claim accessors, path data, and root walkers. Small differences make seam changes noisy and risk weakening conformance.

**Approach:** Add configurable Testing helpers and migrate equivalent consumers. Move two context interfaces into core so published Testing avoids non-packable Server; add Contracts.Tests -> Testing.

## Boundaries & Constraints

**Always:** Preserve time, identity/evidence, path cases, fallbacks, exceptions, assertions, and conformance references. Keep full E2E/WCAG lanes blocking/unfiltered, authority bytes identical, and sprint state unchanged.

**Never:** Absorb gateway doubles (11.17), provider/repository fakes (11.18), production path policy, wire/generated artifacts, or generator root handling. Do not expose a new API version, touch either 3.14 spec, or change dependencies/versions, package inventory, submodules, authority, lifecycle, CI semantics, commits, or remotes.

**Approved exception:** Refresh only the current pending PD10 source-conformance manifest and its tracked input path list for this refactor. Historical evidence, manifests of authority, approval status, routing, and story status remain unchanged.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Fixed time | Any instant | `UtcNow`/`GetUtcNow()` return it | Mutable/timer clocks stay local |
| Context | Identity, action, permissions/mode | Existing Missing/Allowed result | Preserve validation/intentional empty IDs |
| Path fixture | Default/derived/unsafe row | Exact metadata and 18/10/8 case sets | No assertion broadening |
| Root lookup | App base/CWD/seed and lookup mode | Existing path/fallback behavior | Hard-fail callers still throw |

</frozen-after-approval>

## Code Map

- Server context interfaces -> core `Authorization`; same members, updated imports.
- `src/Hexalith.Folders.Testing/{Time,Authentication,Paths}/` -> five public helpers, one type/file.
- Affected Folders/Server/Integration/Workers/load tests -> canonical clocks/contexts; keep specialized clocks.
- Affected Contracts/Client/Integration/Server/Testing/Folders/Workers tests and shared parity -> matched root/path modes; tool/PowerShell roots and wire literals stay local.
- Contracts.Tests project plus scaffold assertion -> pin its sole new Testing reference; Testing stays core+Contracts.
- HonestGreen/E2E/Accessibility classes and gate files -> validation-only; no rename/narrowing.

## Tasks & Acceptance

**Execution:**
- [x] `src/Hexalith.Folders.Server/Authentication/{ITenantContextAccessor,IEventStoreClaimTransformEvidenceAccessor}.cs`, `src/Hexalith.Folders/Authorization/{ITenantContextAccessor,IEventStoreClaimTransformEvidenceAccessor}.cs` -- relocate interfaces and imports, preserving contracts/package direction.
- [x] `src/Hexalith.Folders.Testing/{Time,Authentication,Paths}/*.cs` -- implement five canonical helpers and behavior modes.
- [x] `tests/Hexalith.Folders.*Tests/**/*.cs`, `tests/load/**/*.cs`, `tests/shared/Parity/ParityOracle.cs` -- migrate in-scope duplicates; preserve specialized variants/conformance text.
- [x] `tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj`, `tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs` -- declare and pin the authorized reference.
- [x] `tests/Hexalith.Folders.Testing.Tests/Unit/{FixedTimeProvider,TestTenantContextAccessor,TestClaimTransformEvidenceAccessor,CanonicalPathTestData,RepositoryTestPaths}Tests.cs` -- cover time, contexts, exact path cases, roots, sentinels, fallbacks, and corpus anchors.
- [x] `scripts/pd10-v2-story-owned-paths.txt`, `evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` -- refresh the approved pending source inventory and verify its conformance.

**Acceptance Criteria:**
- Given equivalent duplicates, when migrated, then each concern has one Testing implementation and no equivalent copy.
- Given specialized behavior, when consolidated, then mutable/timer/hard-fail/tool semantics remain unchanged.
- Given governance gates, when run, then full lanes, no-filter, forbidden strings, and named references stay blocking/green.
- Given boundaries, when diffed, then excluded doubles/fakes and protected artifacts are unchanged.

## Implementation Notes

- 2026-12-03 owner decision: Jerome approved the bounded scope in this spec after the proposal identified the Server-to-core interface move, package and behavior risks, and required full unfiltered E2E and accessibility checks. Keep the 11.7 execution hold, sprint status, and authority bytes unchanged. The preserved planning baseline remains in frontmatter. The clean implementation-start revision was `884d09c8192a11a0064f80c237d60fe887577435`.
- Pre-edit runtime baseline: `aspire start --non-interactive --apphost src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj` exited 2 with Server CS1704/MSB3243 (Commons.UniqueIds source revision assembly 1.0.0 and package 3.0.5). `aspire describe --non-interactive --apphost src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj --format Json` confirmed no targeted AppHost running. No dependency changes are in scope. Use the supported dependency mode and current `net11.0` paths for verification.
- Review uses the tracked and untracked candidate delta against the actual clean start, accounting separately for the unrelated incoming fast-forward. The preserved September planning baseline predates over 13,000 changed files and is not the scope of this review. No index staging was performed.

## Spec Change Log

- 2026-12-03, Jerome approved regenerating the pending PD10 manifest after the code changes invalidated 128 listed source entries. Jerome separately approved the generator's required path-list adjustment. Seven new compile inputs replace ten removed inputs. Two generator runs were byte-identical with 1,761 entries. All non-inventory fields remain identical to the externally advanced `c26184fcc8625d2e532b16e92ac1b2b144521928` baseline, including `pending-a6b`, disabled exposure, and unrouted production. No generator, approval, decision, or lifecycle files were edited for this exception.

## Review Triage Log

| Finding | Verdict and route | Evidence |
|---|---|---|
| Blind 1: clock pairs | Low, patch | The cited Archive and candidate task-status fixtures each constructed two immutable clocks for `Now`. Reuse a single helper across both interfaces without changing clock overrides. Production `FixedUtcClock` remains appropriate where only `IUtcClock` is required. |
| Blind 2: repeated path metadata | Low, patch | Five validator cases still supplied the shared metadata shape directly. Use the helper with the same explicit paths, display names, and assertions. |
| Blind 3: story status conflict | False, reject | Spec frontmatter is the local workflow state. The governing sprint key and authorization hold did not change. |
| Blind 4: broad evidence not yet in the diff | Low, reject spec-only review edit | The reviewed snapshot preceded completion of the full runs. Current CI uses a successful Release build. Record the actual late results as run evidence. |
| Blind 5: package consumer did not call helper APIs | Low, verification | The six-package dry run verifies archive and dependency closure. Exercise the new APIs directly in a separate package-only smoke without changing any package gates. |
| Blind 6: null element in explicit seeds | Low, reject | The explicit-seed parameter declares non-null elements. Current callers supply only real paths and the null-to-default case requires violating that contract. A new defensive branch is unnecessary for the preserved call sites. |
| Blind 7: public CWD fallback not directly run | Low, verification | The matrix already exercises the exact seeded lookup used by the wrapper. The package-only test can run outside the solution ancestry and use the checkout as its working directory. |
| Blind 8: nested TMPDIR can expose the real sentinel | Low, reject | The issue requires placing temp storage inside a Folders checkout. The supported disposable lane uses external temp ancestry. Adding extra root-selection rules for this uncommon fixture setup is out of scale. |
| Blind 9: fixed permissions can reflect caller mutation | False, reject | Prior fixed-list accessors also read the caller-supplied list each call, and each returned evidence value snapshots its tokens. Cloning the input would diverge from the old behavior. |
| Blind 10: null live context | Low, reject | The constructor requires a non-null context. The migrated call sites always provide one. A constructor guard adds behavior only for deliberately invalid setup here. |
| Blind 11: path fingerprint diagnostic | Low, reject | The tests identify which ordered case set changed and already pin its exact bytes. Storing duplicate case sets just for reporting would introduce more fixture data to synchronize. |
| Edge 1: removed working directory | False, reject | The old app-base/CWD callers eagerly constructed both seeds. The helper also evaluates `Directory.GetCurrentDirectory()` before lookup, preserving the existing behavior. |
| Edge 2: rooted or parent artifact paths | False, reject | The migrated callers supply known relative artifact paths. The old code also used `Path.Combine` without containment checks, and this helper is not a production path-policy boundary. |
| Edge 3: two positional null literals | Low, reject | A raw `(null, null)` is ambiguous. `Missing` and named `tenantId`/`principalId` cover that fixture without reshaping the public overloads. No migrated caller uses the ambiguous form. |
| Edge 4: nested TMPDIR | Low, reject | Same external-temp assumption as Blind 8. The repository wrapper exercised external ancestry and neither existing caller nor CI provides a checkout-local temp location. |
| Edge 5: UI accessibility root walker | Low, reject out of scope | The bUnit accessibility sweep still has a local walker. The approved scope keeps the accessibility checks validation-only. The consolidated callers are the named non-UI projects and shared parity. |
| Verification 1: safety runner missing-assembly classification | Medium, patch | Verified by removing the new Testing DLL from a test payload. Preserve the runner's existing prerequisite check and diagnostic classification by adding the new dependency to its file list and negative case. Selection and wiring stay the same. |
| Verification 2: theory-row bindings not separately pinned | Low, verification | The canonical fingerprints pin the ordered source rows, and each `MemberData` provider passes its list directly. Execute the three individual theories and verify the 18/10/8 counts without introducing a second permanent copy of the input data. |

## Design Notes

Core ownership avoids published Testing depending on non-packable Server. Root lookup keeps explicit strict/lenient/seeded modes.

Deliberate local exceptions include mutable/timer/callback clocks, the throwing tenant sentinel, tool and generator lookups, and the authority-bound `GovernanceCompletenessGateTests.cs`. The checked-in suite names and assertions were retained. The validator, mutation, and context theories still supply the original 18/10/8 input rows in order.

## Verification

- Debug/source `dotnet restore Hexalith.Folders.slnx -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0 -m:1` and `dotnet build Hexalith.Folders.slnx -c Debug --no-restore -warnaserror` with the same mode and pin passed. An existing `CS0618` warning came from the Tenants Aspire source reference.
- `dotnet .../net11.0/Hexalith.Folders.Testing.Tests.dll -noLogo -noColor` passed 183 tests. Direct `-class` runs confirmed matrix coverage with 3 exact-clock, 6 tenant-context, 11 claim-evidence, 2 path-data, and 7 lookup cases, all passed. The focused Server `Pd10V2RequestFolderAuthorizationTests` passed both cases after a compile-time call-site correction. Direct Debug runs passed all 32 cases across `Pd10ConformanceSetTests`, `Pd10V2ContractTests`, and `Pd10V2CandidateContractTests`.
- `pwsh ./tests/tools/run-release-package-gates.ps1 -Version 0.0.0-local.1 -SourceRevisionId c26184fcc8625d2e532b16e92ac1b2b144521928 -SkipRestoreBuild` dry run passed all six packages and consumer validation. `python3 -m scripts.tests.test_release_packages` passed. No package was published.
- After Chromium provisioning from the Release Playwright installer, `pwsh ./tests/tools/run-e2e-ci-gates.ps1 -SkipRestoreBuild -SkipBrowserInstall` passed the 67-test unfiltered browser lane. `pwsh ./tests/tools/run-accessibility-ci-gates.ps1 -SkipRestoreBuild -SkipBrowserInstall` passed all 23 cases in the three accessibility classes. Neither script nor the deployed CI hook changed.
- The three legacy workflow-text assertion classes named in the September spec were retired in `b2a4ce7e7ce5dd136f187c788b5005cb655bbe0d` during CiCd adoption. No attempt was made to restore them. On the unchanged implementation-start revision, `pwsh ./tests/tools/run-baseline-ci-gates.ps1` passed the Release build and stopped at analyzers with exit 2 and pre-existing `CS0246` workspace-loading diagnostics involving Aspire and Dapr. The current CI whitespace, analyzer, and complete test lanes are checked separately.
- `git diff --check` and scoped comparisons preserved CI, release inventory, sprint tracking, both Story 3.14 specs, historical PD10 evidence, and exact authority inputs. An external fast-forward advanced `main` to `c26184fcc8625d2e532b16e92ac1b2b144521928` during the work, with no overlapping code. The resulting Builds checkout-versus-gitlink difference was not produced or changed by this story.
- After review, Release/package `dotnet restore Hexalith.Folders.CI.slnx -p:Configuration=Release -p:UseNuGetDeps=true -m:1` and `dotnet build Hexalith.Folders.CI.slnx -c Release -p:UseNuGetDeps=true --no-restore -warnaserror -m:1` passed with zero warnings and errors. Current CI whitespace and analyzers passed. Direct unfiltered `dotnet tests/<project>/bin/Release/net11.0/<project>.dll -noLogo -noColor` runs passed the revised Contracts (719), Integration (889), and core (3,045 total, two manual external-provider cases explicitly not run) suites. The earlier unfiltered Testing (183), Client (457), Workers (224), LoadTests (12), CLI (812), MCP (760), and Server (1,913 total) lanes also passed. The 11 explicit Server workload cases passed separately using the real local Keycloak component verifier.
- After the Release build, the active CI complete-project E2E hook passed all 67 tests with no omissions. The standalone accessibility lane passed all 23 cases. Package-only smoke built and ran a consumer of the packed Testing API and its core interfaces and exercised the actual app-base-miss/CWD-success fallback. Exact path theory selections passed 18, 10, and 8 rows. The new missing-Testing-DLL prerequisite case passed without running the synthetic test host. The approved re-seal changed four review-patch source digests and no decision fields or paths.
- Flaky test bug observed during verification: `OperationalStatusPersistenceTests.IndependentWritersForTheSameDeliveryConvergeWithoutDoubleAdvance` returned two unsuccessful concurrent writes in one full Release run. The test and writer are unchanged by this story. The single subsequent full core run passed with the same test selection. No gates were weakened.
- The final post-review Debug/source solution restore and build also passed with zero warnings and errors. This spec is done for the owner-approved bounded refactor only. Sprint tracking, execution holds, v2 routing, and historical approvals remain unchanged. No commit was created.
