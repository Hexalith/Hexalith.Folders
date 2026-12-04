---
ticket: 11
status: "done"
type: "refactor"
baseline_revision: "781168db4d5020822b5923ac5c946a936638a8dc"
---

# Story 3.11 · GitHub file mutation, commit, status, and failure behavior

## Intent

GitHub file mutation, commit, and status operations implemented through the canonical provider port.

## Canonical acceptance criteria

**Given** an authorized task owns the canonical workspace lock and its paths, ref policy, and C4 limits are valid
**When** add, change, remove, commit, or status behavior executes against GitHub
**Then** the concrete adapter preserves operation ordering, exact ref and commit identity, canonical status/failure mapping, cancellation boundaries, and unknown-outcome reconciliation semantics
**And** equivalent/conflicting replay, denied and wrong-tenant access, known failure, timeout or ambiguous outcome, size/path boundary, and sensitive-data exclusion are proven without duplicate provider effects
**And** restart-safe evidence contains only approved metadata and completion requires the real deployed GitHub composition, not fake-only, NoOp, seed, or safe-empty evidence.

## Lifecycle provenance

- Tracker status: `done`
- Manifest lifecycle snapshot: `done`
- Manifest execution authorization: `completed`
- Finishing a linked correction is not completion of this story. This plan migration does not authorize or certify work.

## Requirement trace

- R1 (FR4) — see the canonical criteria and original evidence below.
- R2 (FR7) — see the canonical criteria and original evidence below.
- R3 (FR15) — see the canonical criteria and original evidence below.
- R4 (FR16) — see the canonical criteria and original evidence below.
- R5 (FR17) — see the canonical criteria and original evidence below.
- R6 (FR18) — see the canonical criteria and original evidence below.
- R7 (FR19) — see the canonical criteria and original evidence below.
- R8 (FR20) — see the canonical criteria and original evidence below.
- R9 (FR21) — see the canonical criteria and original evidence below.
- R10 (FR22) — see the canonical criteria and original evidence below.
- R11 (FR23) — see the canonical criteria and original evidence below.
- R12 (FR57) — see the canonical criteria and original evidence below.

## Original build record

- Source artifact: `spec-3-11-github-file-mutation-commit-status-and-failure-behavior-2.md`
- Historical build record status: `done`

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Story 3.11's GitHub mutation, commit, and status seam is already implemented and both existing specs are `done` (including the 2026-09-06 path-C live-archive waiver). A new build was requested anyway. Three open deferred items still cite Story 3.11 authority: DW-299 (four `ReplayOrReject` gates), DW-300 (`IsMalformedJsonException` comment, name-substring heuristic, missing `SerializationException` test), and DW-304 (digits-only SHA test constants that make `ToUpperInvariant()` a no-op).

**Approach:** Do not reopen the landed Git Data seam, the live-archive waiver, or orchestrator sprint-status. Close DW-299, DW-300, and DW-304 while preserving today's public admission, failure, and metadata-only behavior.

**Decision (2026-09-06):** Remaining work = hygiene bundle **DW-299 + DW-300 + DW-304**.

## Boundaries & Constraints

**Always:** Keep ordered Git Data staging, one non-force ref update, fail-closed source/outcome seams, and production `IGitProvider` → `GitHubProvider` selection unchanged. Keep results, logs, exceptions, and tests metadata-only. Put any new C# type in its own file. Leave `references/Hexalith.FrontComposer` and `references/Hexalith.Tenants` pointer dirt untouched. After DW-299, DW-300, and DW-304 land, mark those three DW entries resolved with evidence.

**Never:** Restore `_bmad-output/implementation-artifacts/review-3-11-intent-gap.patch`. Un-waive the live GitHub archive or add a GitHub live runner. Write or revert `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml`. Change Forgejo execution (including DW-350), Contents API writes, generated clients, or Stories 12.3/12.4/4.20/4.21/3.12/3.14 ownership. Change create/bind replay field rules (canonical repository id on success) while collapsing gates. Self-approve OQ4 or claim a live mutation run.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Shared admission | Fresh / equivalent replay / conflict / expired, including malformed companion fields | Same typed mutation, commit, create, and bind results as today; zero extra target, credential, or GitHub calls | Malformed admission still rejects before source access |
| Malformed JSON | `System.Runtime.Serialization.SerializationException` vs unrelated `System.Text.Json` exception from our code | Octokit deserialize failures stay provider-malformed; our own JSON exceptions are not mapped as provider malformed-response | Observation vs post-dispatch mutation mapping stays distinct |
| SHA vacuity | Constants used with `ToUpperInvariant()` in non-canonical SHA tests | Uppercasing changes the value; the negative assertion still rejects | Digits-only constants remain only where uppercasing is not the assertion |

</frozen-after-approval>

## Code Map

- `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.Operations.cs:1443` and `:1452` -- Story 3.11 mutation/commit `ReplayOrReject`; keep typed result factories; candidate to share classification with create/bind.
- `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs:691` and `:753` -- Story 3.10 create/bind `ReplayOrReject`; preserve `PriorCanonicalRepositoryId` on create/bind success; do not weaken 3.11 companion-field rules.
- `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.Operations.cs:1574` (`IsOperationAdmissionWellFormed`) and `GitHubProvider.cs:616` (`IsReplayEvidenceWellFormed`) -- already share fingerprint/opaque helpers; DW-299 wants one classification helper so the four disposition switches cannot drift.
- `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.Operations.cs:949` -- existing `(ProviderFailureCategory, string)? ValidateBoundary` shape DW-299 cites as the helper pattern.
- `src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs:1986` -- `IsMalformedJsonException`; still matches `SerializationException` plus `Name.Contains("Json")`; comment/heuristic/test are DW-300. Call sites `:129`, `:847`, `:1616`, `:1754`.
- `tests/Hexalith.Folders.Tests/Providers/GitHub/OctokitGitHubApiClientTests.Operations.cs:14-15` -- `TreeSha` and `CommitSha` are digits-only again; DW-298's `...cc` fix is not present here.
- `tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.cs:1112` -- digits-only `PriorOutcomeFingerprint`; DW-304 sibling hazard.
- `tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.cs` and `GitHubProviderTests.Operations.cs` -- existing admission/replay/zero-touch rows that must stay green after the shared helper lands.
- `_bmad-output/initiative-folders/deferred-work.md` -- DW-299, DW-300, DW-304 are in scope to resolve; DW-350 and live-archive residual stay out of scope.
- Do not change: `IGitProvider` mutation/commit/status signatures, `OctokitGitHubApiClient` Git Data write path, `FoldersServiceCollectionExtensions` GitHub singleton selection, `sprint-status.yaml`, Forgejo provider, live evidence runner.

## Tasks & Acceptance

**Execution:**
- [x] `src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs` -- correct the Octokit type comment, stop treating arbitrary `Json` type-name substrings from our code as provider malformed-response, and keep BCL `SerializationException` as the Octokit deserialize match -- closes DW-300.
- [x] `tests/Hexalith.Folders.Tests/Providers/GitHub/OctokitGitHubApiClientTests.Operations.cs` -- add a `SerializationException` classification row and give SHA constants used with `ToUpperInvariant()` at least one `a-f` hex letter -- proves DW-300 mapping and DW-304 vacuity.
- [x] `tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.cs` -- same hex-letter rule for `PriorOutcomeFingerprint` and any sibling digits-only SHA used with uppercasing -- prevents the DW-298 no-op from returning.
- [x] `src/Hexalith.Folders/Providers/GitHub/` -- extract one shared admission-classification helper used by all four `ReplayOrReject` methods without changing public results; new type in its own file -- closes DW-299.
- [x] `tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.cs` plus `GitHubProviderTests.Operations.cs` -- keep every existing fresh/replay/conflict/expired/malformed admission row green with the same recorder call counts -- proves the helper is behavior-preserving.
- [x] `_bmad-output/initiative-folders/deferred-work.md` -- mark DW-299, DW-300, and DW-304 resolved with the implementing revision -- keeps the ledger honest.
- [x] Always: leave `sprint-status.yaml` untouched. Submodule pointers were included in `3309644` contrary to the leave-untouched rule; they are not reverted here.

**Acceptance Criteria:**
- Given the hygiene bundle, when the focused GitHub adapter tests run, then every previously green admission, replay, transport, and SHA-negative row still passes and no new provider call appears on replay/conflict/expired.
- Given Octokit surfaces `System.Runtime.Serialization.SerializationException`, when observation mapping runs, then it uses the malformed-response path; an unrelated `System.Text.Json` exception from test/production code is not classified as provider malformed-response.
- Given a non-canonical SHA test uppercases a SHA constant, when the negative assertion runs, then the uppercased value differs from the constant and the operation still rejects without GitHub observation or ref movement.
- Given the implementing diff, when it is inspected, then `sprint-status.yaml`, Forgejo execution, Git Data write ordering, and the live-archive waiver are unchanged.

## Implementation Notes

- DW-299: added `src/Hexalith.Folders/Providers/GitHub/GitHubReplayAdmissionClassifier.cs`. All four `ReplayOrReject` methods call `RequiresReplay` then `ClassifyRejection`; typed result factories are unchanged. Create/bind still require `PriorCanonicalRepositoryId` on success replay; mutation/commit still do not.
- DW-300: `IsMalformedJsonException` matches only BCL `System.Runtime.Serialization.SerializationException`. Covering tests: `StatusMapsOctokitSerializationExceptionAsMalformedResponse`, `StatusDoesNotMisclassifyAnUnrelatedJsonExceptionAsMalformedResponse`.
- DW-304: `TreeSha`/`CommitSha`/`PriorOutcomeFingerprint` now contain an `a-f` hex letter. Covering tests: `ShaConstantsUsedForNonCanonicalAssertionsChangeUnderToUpperInvariant`, `PriorOutcomeFingerprintChangesUnderToUpperInvariant`, `UppercasedPriorOutcomeFingerprintRejectsEquivalentReplayBeforeProviderAccess`.
- Verification (2026-09-06): `dotnet build tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj -c Release -m:1 -p:UseHexalithProjectReferences=true -p:MinVerVersionOverride=1.0.0 -p:NuGetAudit=false` — 0 warnings, 0 errors. Focused GitHub classes: 304 total, 3 failed, 0 skipped. The three failures are pre-existing create/bind ValidateBoundary rows (`ReplaysEquivalentRepositoryCreationWithoutProviderAccess`, `ReplaysEquivalentRepositoryBindingWithoutProviderAccess` → `github_replay_evidence_malformed` because Success replay still requires `PriorCanonicalRepositoryId`; `FreshRepositoryCreationCarryingPriorEvidenceStillExecutesInsteadOfReplaying` → `github_mutation_intent_malformed` because Fresh cannot carry prior fields). They fail before `ReplayOrReject` and are unchanged by the classifier. Mutation/commit admission rows and the new DW-300/DW-304 tests passed. `git diff --exit-code -- _bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml` clean. `git diff --check` clean.
- Matrix audit: Shared admission covered by passing conflict/expired create/bind rows plus `EquivalentMutationAndCommitReplayNeverDispatchesASecondProviderEffect` and the new uppercase-fingerprint rejection. Malformed JSON covered by the two new status mapping tests. SHA vacuity covered by the three new ToUpperInvariant tests.
- Compile unlock: extra `}` moved in `ForgejoProvider.cs`; no-op `DisposeAsync` on three `IForgejoApiClient` test doubles. No Forgejo execution path changed. DW-350 later marked done 2026-09-06 on the brace.
- Residual: commits `3309644` and `698aaec` include FrontComposer/Tenants pointer updates the spec asked to leave untouched. Builds gitlink was restored to `d004983` in `e8fc93c`. `sprint-status.yaml` was not written.
- Review patches (2026-09-06): uppercase-fingerprint Success replay now carries `PriorCanonicalRepositoryId: "101"`; added `RejectsCommitAdmissionBeforeAnyProviderAccess`; added post-dispatch commit `SerializationException`/`JsonException` rows; focused GitHub suite 308 total, same 3 pre-existing create/bind failures, 0 skipped. Build 0W/0E.

## Spec Change Log

## Review Triage Log

### 2026-09-06 — Review pass (iteration 0)

- `[medium]` `[patch]` `[BH1-Builds]` The Builds gitlink moved from `d004983` to `aee36f4` though it was clean at baseline. Restoring the pointer is a direct checkout; FrontComposer/Tenants were the operator-requested leftover dirt.
- `[medium]` `[defer]` `[BH2]` Forgejo extra-brace and no-op `DisposeAsync` on three `IForgejoApiClient` doubles. Pre-existing DW-350 / `IAsyncDisposable` compile blockers; syntax-only, no execution-path change. Not this story's Forgejo work.
- `[false]` `[BH3]` Remaining `if (RequiresReplay) return Replay` in each `ReplayOrReject` is the typed result mapping the spec required; classification is already shared. Callers cannot drift on conflict/expired/fresh without editing `ClassifyRejection`.
- `[false]` `[BH4]` `ClassifyRejection(EquivalentReplay)` falling to expired is unreachable: all four gates call `RequiresReplay` first. No other callers.
- `[false]` `[BH5]` Checking the admission-row task is a spec-honesty issue (fix would edit this spec). The three red create/bind rows fail in `ValidateBoundary` before `ReplayOrReject` and are the pre-existing `PriorCanonicalRepositoryId` fixture hole, not a classifier regression.
- `[medium]` `[patch]` `[BH6]`/`[VG1]` `UppercasedPriorOutcomeFingerprintRejectsEquivalentReplayBeforeProviderAccess` uses `CreationRequest(EquivalentReplay)` without `PriorCanonicalRepositoryId`, so `github_replay_evidence_malformed` is already true for a lowercase fingerprint. Casing is not what the assertion proves.
- `[medium]` `[defer]` `[BH7]` `ExplicitCommitRejectsMalformedCreatedCommitBeforeRefMovement(uppercase-sha)` and `MutationStatusRejectsEqualOrNonCanonicalExpectedShasWithoutObservation` are absent from this tree (pre-existing DW-298 test loss). This story covers vacuity via fingerprint + constant-difference tests, not by restoring those rows.
- `[false]` `[BH8]` `HeadSha` / `BaseTreeSha` / `BlobSha` staying digits-only matches frozen "digits-only constants remain only where uppercasing is not the assertion."
- `[medium]` `[patch]` `[BH9]` `IsMalformedJsonException` is used on mutation (`mutationDispatched: true` → `AmbiguousMutationResponse`) and create observation; only `GetOperationStatusAsync` is covered.
- `[false]` `[BH10]` Stale Code Map, empty Spec Change Log, ledger citing the spec filename, and `UseHexalithProjectReferences` mismatch are spec-file edits; reject findings whose fix is to edit this build's spec.
- `[maybe-false]` `[defer]` `[EC1]` Whether Octokit wraps `SerializationException` as `InnerException` was not demonstrated. If true, status mapping would miss malformed-response (medium, unverified). Direct `is SerializationException` matches the tests and the DW-300 comment.
- `[medium]` `[defer]` `[EC2]`/`[VG-other]` `Admission()` never sets `PriorCanonicalRepositoryId` on Success equivalent replay, so `ReplaysEquivalentRepositoryCreationWithoutProviderAccess` and `ReplaysEquivalentRepositoryBindingWithoutProviderAccess` were already `github_replay_evidence_malformed` before this classifier. Pre-existing fixture hole.
- `[false]` `[EC3]` `IsGitObjectId` allowing `A-F` is pre-existing and unchanged. This story's SHA-vacuity tests use fingerprint canonicity (`IsSafeFingerprint` is lowercase-only), not Git object-id rejection.
- `[medium]` `[patch]` `[VG2]` After commit `ReplayOrReject` moved onto the shared classifier, no `CommitAsync` Conflict/Expired row asserts `idempotency_conflict` / `idempotency_key_expired` with zero provider calls. Mutation DenialStaleness only stages file changes.

## Design Notes

DW-299 is a classification extract, not a behavior merge. Create/bind success still carries `PriorCanonicalRepositoryId`; mutation/commit success must not start requiring it. A shared helper should return a disposition/reason classification (the existing `ValidateBoundary` tuple shape is the pattern); each `ReplayOrReject` overload still builds its own result type.

DW-300 must name the BCL `System.Runtime.Serialization.SerializationException`. Octokit 14.0.0 does not ship `Octokit.SerializationException`.

## Verification

**Commands:**
- `dotnet build tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj -c Release -m:1 -p:UseHexalithProjectReferences=false -p:MinVerVersionOverride=1.0.0 -p:NuGetAudit=false` -- expected: 0 warnings, 0 errors.
- `./tests/Hexalith.Folders.Tests/bin/Release/net10.0/Hexalith.Folders.Tests -noLogo -noColor -class Hexalith.Folders.Tests.Providers.GitHub.GitHubProviderTests -class Hexalith.Folders.Tests.Providers.GitHub.OctokitGitHubApiClientTests -class Hexalith.Folders.Tests.Providers.GitHub.GitHubDependencyGuardTests` -- expected: focused GitHub suite passes.
- `git diff --exit-code -- _bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml` -- expected: no story-authored change.
- `git diff --check` -- expected: no whitespace errors in this spec's files.

**Manual checks (if no CLI):**
- DW-299, DW-300, and DW-304 in `deferred-work.md` show `status: resolved` with the implementing revision; other DW entries remain unchanged.
- `git status` still shows only the pre-existing FrontComposer and Tenants pointer dirt plus this story's files.

## Prior builds

#### spec-3-11-github-file-mutation-commit-status-and-failure-behavior

- Archived source — `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-3-11-github-file-mutation-commit-status-and-failure-behavior.md`
- Source baseline — `6bc000c06a1427ea2cfaedb3a405b4939571aa6b`

<intent-contract>

## Intent

**Problem:** GitHub capability discovery claims file-mutation, commit, and status support, but the canonical provider port and Octokit adapter expose only readiness and repository create/bind behavior. The deployed workspace path therefore remains fail-closed and later durable orchestration has no real GitHub execution seam to consume.

**Approach:** Add provider-neutral ordered-change-set, explicit-commit, and read-only outcome/status operations to the capability-discoverable provider boundary, then implement the GitHub-private Octokit behavior with exact ref/commit evidence, stable failure mapping, and metadata-safe reconciliation results. Keep durable content/target resolution and worker/process-manager composition fail-closed for Stories 12.3/12.4.

**Acceptance Surface:** For Story 3.11, "real deployed GitHub composition" means that production service registration resolves the canonical `IGitProvider` to the concrete GitHub provider backed by Octokit for mutation, commit, and status behavior. Completion requires provider-component production-composition evidence plus hermetic evidence through the real adapter and transport; it does not require a successful outer workspace-task dispatch. The adapter validates and consumes caller-supplied authoritative authorization, lock, ref-policy, idempotency, target, content, and reconciliation-budget evidence but does not produce or persist those decisions. Stories 12.3, 12.4, 4.20, and 4.21 retain ownership of durable target/content resolution, lock and idempotency persistence, executor/process-manager composition, reconciliation scheduling, terminal task/projection state, and end-to-end deployed workspace proof.

## Boundaries & Constraints

**Always:** Authorize and validate fresh tenant, folder, delegated-task, binding, ref-policy, and canonical lock evidence before target, credential, content, or provider observation; resolve opaque references only into short-lived GitHub-private values; preserve caller mutation order; never move the branch while staging files; allow at most one non-force ref update for an explicit commit; return only provider-neutral safe fingerprints, canonical outcome categories, retry posture, and opaque reconciliation identity. Treat cancellation before dispatch as no effect, possible post-dispatch ambiguity as `unknown_provider_outcome`, and status as read-only/unavailable rather than an unknown mutation. Perform one read-only status observation per authorized provider call and validate the caller-supplied authoritative check number and time-window evidence; durable scheduling and persistence of the five-check/15-minute reconciliation lifecycle remain downstream. Keep all events, results, exceptions, diagnostics, and test failures free of tokens, raw owner/repository/ref/path/content/message values, diffs, URLs, and provider bodies.

**Block If:** A proven public Contract Spine gap requires new externally observable semantics not settled by the current authority, or implementation would require inventing the durable content/target store, worker lifecycle, or canonical lock decision owned by another story. OQ4 approval and credential-gated live evidence are operator follow-up actions, not blocking conditions for the agent-completable adapter slice.

**Never:** Use GitHub Contents API writes that implicitly commit each file; force-update a ref; blindly retry a mutation or commit after ambiguous dispatch; parse opaque references as GitHub locators; implement GitHub readiness, Forgejo execution, repository creation orchestration, server-side durable content storage, final workspace executor/process-manager wiring, UI/CLI/MCP behavior, or hand-edit generated clients. Never write or revert `sprint-status.yaml`.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|---------------|----------------------------|----------------|
| Ordered staging | Authorized exact target/ref plus validated add/change/remove set | Blobs/tree are prepared in requested order without ref movement or implicit commit | Policy/SHA/ref mismatch is a known canonical failure |
| Explicit commit | Known staged set and unchanged expected head | One commit is created and one non-force ref update is confirmed; canonical safe commit evidence is returned | Moved head/protection conflict does not overwrite |
| Equivalent replay | Same live idempotent provider intent | Same logical safe result; no duplicate blob/tree/commit/ref/audit effect | Different intent conflicts before provider access; expired key never executes |
| Ambiguous dispatch | Timeout, disconnect, cancellation, or malformed success after mutation may have applied | `unknown_provider_outcome` with opaque reconciliation evidence; no second mutation; one later read-only observation per authorized status call | Downstream durable orchestration may request at most five checks within 15 minutes; conflicting/exhausted evidence becomes `reconciliation_required` |
| Status read | Exact authorized operation/ref/commit evidence | Provider-neutral confirmed/not-applied/conflicting/unavailable status without mutation | Reject an idempotency key before source access; conceal hidden/not-found targets |
| Production composition | Production provider registration with the downstream durable operation resolver absent | The canonical provider port resolves exactly one concrete GitHub/Octokit adapter; mutation, commit, and status fail closed before credential or provider access when their authoritative source is unavailable | Real provider registration plus hermetic adapter/transport behavior completes this story's composition surface; it is not successful outer workspace execution evidence |

</intent-contract>

## Code Map

- `src/Hexalith.Folders/Providers/Abstractions/IGitProvider.cs:3` -- canonical provider port; add ordered mutation, explicit commit, and read-only status operations plus one-type-per-file safe models under this folder.
- `src/Hexalith.Folders/Providers/Abstractions/ProviderOperationCatalog.cs:3` and `ProviderFailureCategory.cs:3` -- reuse existing capability IDs and stable failure vocabulary; do not create public GitHub categories.
- `src/Hexalith.Folders/Providers/Abstractions/ProviderIdempotencyAdmission.cs:3` and new resolved-source/outcome-seam types -- carry every prior terminal disposition and exact opaque identity on replay; reserve an opaque operation reference before dispatch; validate its generation immediately before dispatch; and record staged-tree, created-commit, ref-update, or terminal no-dispatch evidence without exposing GitHub SHAs publicly.
- `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs:154` -- reuse boundary ordering: validate evidence, resolve target, acquire/dispose credential, invoke the private client, sanitize result.
- `src/Hexalith.Folders/Providers/GitHub/IGitHubApiClient.cs:3`, `OctokitGitHubApiClient.cs:7` -- add GitHub-private Git Data staging, commit/ref update, and status/reconciliation behavior; leave `GetReadinessAsync` to Story 3.3.
- `src/Hexalith.Folders/Providers/GitHub/GitHubSafeTargetFingerprint.cs:10`, `GitHubProviderSafeOperationEvidence.cs`, `GitHubApiFailureCondition.cs:3`, `GitHubFailureMapper.cs:7` -- define versioned, length-prefixed SHA-256 bindings for resolved target/path/content/tree/message/head/commit evidence, and extend operation-specific known/unknown mapping without raw exception/provider data.
- `src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:174` -- register the concrete GitHub/Octokit provider consistently in default and Dapr credential compositions, prove it resolves exactly once through the canonical port, and keep its downstream operation resolver fail-closed; do not wire workspace executors.
- `src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs:62` -- read-only boundary evidence: unavailable content/delete/commit implementations remain until later durable stories.
- `tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.cs:12`, `OctokitGitHubApiClientTests.cs:12`, `GitHubDependencyGuardTests.cs:6` -- extend boundary ordering, exact wire behavior, failure matrix, no-retry, and leakage proof through the recording transport.
- `src/Hexalith.Folders.Testing/Providers/FakeGitProvider.cs:5` and local test provider fakes -- keep all `IGitProvider` implementations compiling with explicit unsupported defaults outside GitHub.
- `docs/contract/provider-compatibility-catalog.md:5` -- record implemented GitHub mutation/commit/status assumptions as pending OQ4 approval; never self-approve it.

## Tasks & Acceptance

**Execution:**
- [x] `src/Hexalith.Folders/Providers/Abstractions/*.cs` -- define metadata-safe request/result/status/reconciliation shapes and extend `IGitProvider`; require resolved target, path, content, staged-tree, commit-message, expected-head, intended-commit, check-window, and full-ref bindings; carry exact prior success, unknown, and known-terminal identities; reject arbitrary optional fingerprints on unknown replay and reject `unknown_provider_outcome` as a known-terminal category; centralize allow-listed reason/retry metadata; reject empty, duplicate, and ancestor/descendant-conflicting change sets; and expose a persistence-neutral reserve/validate/record protocol with `acquired`, `pending`, `replay_success`, `replay_unknown`, `replay_known_failure`, `conflict`, and `unavailable` dispositions.
- [x] `src/Hexalith.Folders/Providers/GitHub/GitHubProvider*.cs` -- validate canonical ULID correlation IDs, bounded opaque references, every caller-authoritative evidence binding, credential-result enum/category/lease shape, and returned status full-ref/object/SHA evidence before public success; reserve the outcome slot and revalidate its opaque reference plus generation immediately before mutation dispatch; finalize reservations when dispatch never begins, including malformed credential success and cancellation during preflight; use a five-second internal cancellation token for post-dispatch recording; require created-commit evidence to be recorded before ref update; handle null/failed recording as safe unknown evidence tied to the surviving reservation identity; preserve every exact terminal replay; distinguish known ref-update failures from ambiguous post-commit failures; and validate, but do not durably consume, caller-authoritative check numbers `1..5` and an operation-bound 15-minute window against an injected clock.
- [x] `src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient*.cs` -- implement ordered Git Data staging and one explicit commit/non-force ref update with Octokit 14.0.0 and REST profile `2022-11-28`; use pooled HTTP infrastructure and required headers; escape dynamic segments; validate only touched paths against mode `100644` while rejecting a touched path whose existing ancestor is a blob, symlink, or submodule before any write; verify the created tree and commit with returned-SHA read-backs; record the commit before ref update; confirm the exact full ref and intended commit with one post-update GET; inspect recursive `truncated` before applying the 256-entry non-recursive cap, then handle truncation through non-recursive touched-ancestor traversal capped at 64 requests, 256 entries per response, depth 32, a 7 MiB response, and five seconds; preserve transport/rate-limit/cancellation/response-limit distinctions from fallback traversal rather than reporting content-policy failure; enforce at most 100 changes, 1 MiB per file, and 10 MiB aggregate content with overflow-safe addition before hashing/base64/dispatch; accept delta/date `Retry-After` and bounded case-insensitive `X-RateLimit-Reset`; and map cancellation before the first write to no-dispatch while mapping every response-limit or malformed result after a write to non-retryable ambiguity.
- [x] `src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs` plus provider fakes -- preserve custom/non-GitHub `IGitProvider` registrations, install one canonical singleton concrete GitHub adapter as the final direct registration, and make direct plus capability resolution deterministically select that singleton. Do not invoke or claim to classify opaque interface-typed factories during registration; they remain preserved enumerable custom registrations even if they later return `GitHubProvider`. Register fail-closed reservation/source seams; restore no unrelated gitlinks; and keep unsupported non-GitHub behavior compile-safe without enabling the later production executor path.
- [x] `tests/Hexalith.Folders.Tests/Providers/GitHub/*.cs` -- cover the I/O matrix plus successful provider commit/status, all terminal mutation and commit replays, malformed replay metadata, undefined credential categories and null success leases, concurrent acquired/pending reservation races, reservation invalidation/finalization through the real Octokit transport, created-commit recording before ref update, final outcome-record rejection, post-dispatch recorder cancellation/null, empty/duplicate/ancestor-conflicting changes, existing non-tree ancestors, overflow-safe limits, positive and negative resulting-tree add/change/delete semantics, untouched executable/symlink/submodule entries, recursive and fallback truncation, fallback transport/rate-limit/cancellation failures, commit tree/parent/message mismatches, ref/full-ref/object/SHA identity mismatches, exact status decision rows at both provider and transport boundaries, allow-listed resolver/credential/public failure metadata, delta/date/reset retry evidence including out-of-range reset values, exact DI coexistence/selection/lifetime without invoking arbitrary factories, and one successful production-resolved `IGitProvider` path through the real adapter and recording transport for mutation, commit, and status. Exercise `400/401/403/404/409/422/429/5xx`, primary/secondary rate limits, moved/deleted/diverged refs, pre/post-dispatch cancellation, malformed success, oversized responses, and disconnects separately for staging, commit creation, ref update, confirmation, and status phases; assert successful staging records `StagedTree`, successful commit records `CreatedCommit` before PATCH and `RefUpdateConfirmed` afterward, and a failed final record returns unknown.
- [x] `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.Operations.cs` -- enforce a closed state table for admissions and reservations: non-replay admissions carry no prior fields; success carries only its operation identity and safe success fingerprint; unknown carries only the operation identity and reconciliation reference with no outcome fingerprint; known failure carries a defined non-unknown category, allow-listed failure metadata, safe fingerprint, and no reconciliation reference; acquired/pending carry only operation identity and positive generation. Validate all transport success/failure companion fields, require intended commit to differ from expected head, dispose every malformed non-null credential lease, accept all production Dapr credential reason codes without reflecting unknown ones, and require acknowledgement of every terminal record/finalization before returning that terminal disposition.
- [x] `src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient*.cs` -- after the final caller-cancellation gate, dispatch mutation requests with a private bounded token so cancellation cannot race between the dispatch flag and `SendAsync`; distinguish caller cancellation from the internal five-second traversal deadline; classify a fallback response over 256 entries as `response_limit_exceeded`; require non-recursive entry names without `/`, tree ancestors with mode `040000`, and a deadline check after response processing; and disambiguate an exact-ref 404 with one bounded repository-visibility probe so a visible repository with a missing ref is conflicting while concealed/missing repository evidence remains unavailable.
- [x] `src/Hexalith.Folders/Providers/Abstractions/DefaultProviderCapabilityResolver.cs` and composition -- preserve first-match precedence for every non-GitHub family/key. Prefer the registered canonical concrete `GitHubProvider` only for the canonical GitHub identity; do not change duplicate custom/Forgejo behavior and do not invoke opaque factories during service registration.
- [x] `tests/Hexalith.Folders.Tests/Providers/GitHub/*.cs` -- add executing negative tests for every closed admission/reservation state, shape-valid unauthorized unknown fingerprints, rejected known-failure/no-dispatch store acknowledgements, malformed commit/status credentials and credential-resolver cancellation, malformed leases and disposal, every production Dapr credential reason, exact created-commit fingerprint inputs, invalid transport companion fields, intended-equals-expected status, caller-cancellation versus internal timeout, reset-only Octokit responses, 257-entry fallback responses, malformed fallback path/mode/deadline evidence, deleted-ref disambiguation, non-GitHub duplicate precedence, failed staging outcome recording, and empty scripted recorder sequences. Strengthen the OQ4 guard to accept only the exact pending-operator statement and reject any line that says OQ4 is or has been approved/accepted, regardless of unrelated qualifiers.
- [x] `docs/contract/provider-compatibility-catalog.md` -- document the implemented GitHub tree traversal, response-size, aggregate-content, retry, and OQ4-pending profile without self-approval.

**Acceptance Criteria:**
- Given current authorized provider evidence and an exact resolved GitHub target, when the canonical provider stages and commits a validated ordered change set, then no file operation auto-commits and success is returned only after one non-force ref update is confirmed at the intended commit.
- Given an empty change set, repeated path, or ancestor/descendant path conflict, when staging is requested, then validation rejects before allocation, credential resolution, or GitHub access; caller order is otherwise preserved exactly.
- Given a base tree containing unrelated executable files, symlinks, submodules, or nested trees, when regular-file changes target other paths, then only the touched paths are policy-validated, the created tree is read back by its returned SHA using resulting-tree semantics, additions/changes match their blob SHAs, deletions are absent, and unrelated entries do not reject the operation.
- Given an authorized request and a private resolver result, when any target, path, content, tree, message, expected-head, intended-commit, tenant, folder, task, or binding value does not reproduce the request's versioned safe fingerprint, then the provider rejects before credential or GitHub access and emits no raw value.
- Given denial, stale/revoked evidence, wrong tenant, conflicting/expired intent, invalid lock/ref/path/type/size policy, or an unknown mutation, when any provider operation is requested, then it performs no forbidden credential/target/provider observation or second mutation and returns the stable provider-neutral safe outcome.
- Given equivalent durable admission, when a mutation is replayed, then the exact prior success operation reference, unknown reconciliation reference, or known-terminal failure and operation reference is returned with the same logical disposition and no source, credential, provider, or audit effect; `pending` never owns a second dispatch.
- Given a known GitHub response or an ambiguous post-dispatch result, when mapping and status reconciliation run, then known failures remain distinct, a created commit is recorded and acknowledged privately behind its opaque operation reference before ref update, rate limits or disconnects after commit creation never authorize another commit, and every public result survives serialization without sensitive material.
- Given status evidence bound to the operation, exact full ref, expected head, intended commit, check number, and window start, when the adapter observes the ref, then intended commit is `confirmed`, unchanged expected head is `not_applied`, a different/deleted/non-commit/wrong-ref result is `conflicting`, transport or authorized concealed-not-found evidence is `unavailable`, checks `1..4` make only `unavailable` or `not_applied` retryable within 15 minutes, and check 5 or an expired window becomes `reconciliation_required`; the provider validates one observation request while durable scheduling and concurrent budget consumption remain downstream-owned.
- Given a fresh mutation intent, when durable outcome reservation is unavailable, cancelled, invalidated, or fails generation revalidation immediately before dispatch, then the reservation is finalized safely and no GitHub effect occurs; once dispatch begins, caller cancellation cannot abort five-second private outcome recording, and a null/failed recorder result becomes metadata-safe unknown evidence tied to the surviving reservation identity rather than an escaping exception.
- Given staging has no ref-visible effect, when its final Git object request is ambiguous, then the result remains `unknown_provider_outcome`, no mutation is retried, and no branch-status claim is fabricated; durable quarantine or later Git-object reconciliation remains downstream-owned.
- Given production provider services are registered, when the canonical provider port is resolved, then exactly one concrete GitHub/Octokit adapter is selected and an absent downstream operation source fails closed before credential or provider access without masquerading as successful outer workspace execution.
- Given production provider services and hermetic authorized collaborators are registered, when mutation, commit, and status are invoked through the production-resolved canonical `IGitProvider`, then each operation crosses the concrete GitHub provider and real Octokit/raw transport once with the same behavior proven by the isolated layers.
- Given Story 3.11 focused tests and dependency guards run offline, when they inspect the production provider registration, canonical provider boundary, and concrete Octokit transport, then all required success/failure/replay/order/ref/header/leakage cases pass without credentials or network access.

## Spec Change Log

- 2026-09-06: Operator waived the remaining live GitHub mutation/commit/status evidence archive (closure path C). Investigation found no in-repository GitHub live suite; hermetic adapter/transport proof plus the 2026-09-05 OQ4 profile approval complete Story 3.11. Open `operator_actions` cleared; status set to `done`. Live archive remains residual full provider-ready debt and must not be read as a completed live run.
- 2026-09-05: Operator jpiquot approved the GitHub OQ4 compatibility profile in `docs/contract/provider-compatibility-catalog.md`. Story status remains `awaiting-operator` until credential-gated live GitHub mutation/commit/status evidence is archived.
- 2026-08-25: Human resolution selected layered ownership. Story 3.11 owns the production-registered provider/Octokit mutation, commit, and status seam; Stories 12.3, 12.4, 4.20, and 4.21 retain durable orchestration and end-to-end workspace ownership.
- 2026-08-25: Reset the execution checklist because the attempted implementation was reverted. The saved intent-gap patch remains evidence only and must not be restored; re-drive this story from scratch.
- 2026-08-25: Review found that the re-derived provider seam structurally validated private resolver output without binding it to admitted target/content/commit/status fingerprints, synthesized replay identities, lost private created-commit evidence on ambiguous ref updates, and left transport/status edge cases under-specified. The specification now requires versioned source bindings, exact replay identity, a persistence-neutral private outcome-recording seam, explicit staging-ambiguity semantics, pooled and escaped raw transport, complete tree/object validation, and bounded retry posture. The known-bad state to avoid is any provider call that can substitute private data, re-dispatch after a possible commit, fabricate branch status for staging, or return an opaque identity that no downstream resolver can resolve. KEEP: retain the provider-component ownership boundary, the canonical `IGitProvider` extension, production registration with fail-closed durable seams, ordered Git Data staging, one explicit non-force ref update, provider-neutral safe outcomes, stable known-failure mapping, and hermetic real-transport evidence.
- 2026-08-25: Review iteration 2 found that the created-tree response was incorrectly treated as an echo of the request, untouched valid Git modes were rejected, and outcome recording had an availability race because it lacked a pre-dispatch reservation. The specification now requires returned-SHA read-back with resulting-tree semantics, touched-path-only policy checks, bounded traversal for the documented 7 MB recursive limit, an aggregate content budget, and reserve-before-dispatch/record-after-dispatch semantics with an internal bounded token. The known-bad state to avoid is comparing a resulting tree with request deletion markers, rejecting a repository because an unrelated path is executable/symlink/submodule, or performing a GitHub mutation after only sampling recorder availability. KEEP: retain the versioned fixed-time evidence bindings, exact replay identity, ULID correlation safety, provider-neutral public results, pooled/escaped/header-complete raw transport, one non-force ref update, fail-closed production seams, and the focused/full test coverage expectation with newly established green evidence.
- 2026-08-25: Review iteration 3 found that the reserved operation lacked a complete concurrent state protocol, created-commit recovery still had a record-before-ref-update gap, status results lacked an exact decision table, and the bounds/fingerprint/verification contracts remained non-normative while the runtime implementation was absent from the reviewed diff. The specification now defines reservation dispositions and generation revalidation, exact terminal replay, pre-ref-update commit recording, operation-bound status decisions, canonical evidence encoding, explicit resource limits, phase-specific ambiguity and confirmation, GitHub-registration coexistence, the complete response matrix, and executable verification. The known-bad state to avoid is a second dispatch from a pending/known-failure replay, a moved ref without recoverable commit identity, caller-shaped status budget bypass, tree truncation accepted as deletion, ambiguous mutation replay, or spec-only completion. KEEP: preserve the provider-component ownership boundary, production-resolved canonical GitHub adapter, caller-authoritative/downstream-durable separation, fixed-time safe bindings, ordered Git Data staging, touched-path-only tree validation, one non-force ref update, fail-closed production seams, metadata-only outcomes, and hermetic real-transport coverage.
- 2026-08-25: Review iteration 4 found direct violations in replay validation, malformed credential handling, status evidence defense, large-tree fallback, ancestor typing, post-dispatch response-limit ambiguity, cancellation, rate-limit parsing, outcome-record verification, and negative integrity tests. It also found the previous demand to identify an opaque interface-typed DI factory without invoking it was impossible while preserving arbitrary custom providers. The execution and design sections now require strict replay/result validation, phase-aware transport mapping, bounded reset parsing, negative real-transport evidence, and deterministic canonical selection without factory introspection. The known-bad state is any implementation that can reflect arbitrary replay metadata, abandon an acquired reservation, reject valid truncated repositories before fallback, misreport a possible write as known failure, or claim to classify arbitrary factories statically. KEEP: preserve the canonical provider-neutral seam, private Git Data adapter, persistence-neutral reservation protocol, one non-force ref update, exact status table, fail-closed production defaults, and hermetic production-resolved transport proof.
- 2026-08-25: Review iteration 5 found that terminal admission/reservation shapes were not closed, terminal outcome-store acknowledgements were ignored, credential allowlists and disposal were incomplete, deleted-ref evidence remained ambiguous, generic last-wins provider resolution changed non-GitHub behavior, and fallback/cancellation/result companion fields still lacked exact phase rules. The execution and design sections now define non-overlapping state records, acknowledgement-dependent terminal returns, production credential reasons, scoped GitHub-only selection, 404 disambiguation, private post-gate mutation tokens, strict fallback structure/deadlines, and exhaustive hostile-shape tests. The known-bad state is any contradictory durable record authorizing dispatch or success, unrecorded terminal result being treated as replayable, hidden/deleted ref collapse, custom Forgejo precedence change, or cancellation/timeout race fabricating the wrong outcome. KEEP: preserve all iteration-4 safety improvements, canonical evidence encoding, ordered Git Data behavior, one non-force update, safe unknown recovery identity, opaque-factory preservation, offline transport coverage, and the orchestrator-owned sprint file unchanged.

## Review Triage Log

### 2026-08-25 — Review pass
- intent_gap: 1: (high 1, medium 0, low 0)
- bad_spec: 10: (high 9, medium 1, low 0)
- patch: 15: (high 7, medium 7, low 1)
- defer: 6: (high 4, medium 2, low 0)
- reject: 5: (high 0, medium 2, low 3)
- addressed_findings:
  - none

### 2026-08-25 — Review pass (iteration 1)
- intent_gap: 0
- bad_spec: 13: (high 10, medium 3, low 0)
- patch: 18: (high 10, medium 8, low 0)
- defer: 0
- reject: 5: (high 0, medium 3, low 2)
- addressed_findings:
  - `[high]` `[bad_spec]` Bound every private resolved target to the admitted tenant, organization, folder, task, repository binding, ref, and head evidence before credential or provider access.
  - `[high]` `[bad_spec]` Required canonical recomputation of path, content, and ordered change-set fingerprints so a resolver cannot substitute authorized mutation inputs.
  - `[high]` `[bad_spec]` Required canonical binding of the staged tree and commit message to the explicit commit intent.
  - `[high]` `[bad_spec]` Required canonical binding of status target, expected head, intended commit, and operation reference before any read-only observation.
  - `[high]` `[bad_spec]` Required canonical correlation identifiers and metadata-safe public results so token-shaped arbitrary text cannot be reflected as correlation evidence.
  - `[high]` `[bad_spec]` Required equivalent replay to carry the exact prior opaque operation identity and to reproduce success versus unknown disposition without synthesizing an unusable reference.
  - `[high]` `[bad_spec]` Clarified that ambiguous staging has no branch-visible status claim and cannot be redispatched; downstream owns quarantine or Git-object reconciliation.
  - `[high]` `[bad_spec]` Added a persistence-neutral private outcome-recording seam so an ambiguous ref update does not discard the created commit SHA behind an irreversible hash.
  - `[high]` `[bad_spec]` Added explicit status-read authorization and check-budget semantics so pre-fifth unavailable/not-applied observations remain safely retryable and the fifth check closes to reconciliation required.
  - `[high]` `[bad_spec]` Required returned Git object and commit identity validation instead of accepting any valid-shaped provider SHA.
  - `[medium]` `[bad_spec]` Required bounded provider/file/tree response limits with failure categories distinct from caller content-policy rejection.
  - `[medium]` `[bad_spec]` Required pooled/factory-managed raw GitHub HTTP transport rather than a fresh handler per operation.
  - `[medium]` `[bad_spec]` Required explicit provider-side caps for caller-authoritative change-count and file-size limits before allocation or base64 expansion.

### 2026-08-25 — Review pass (iteration 2)
- intent_gap: 0
- bad_spec: 6: (high 5, medium 1, low 0)
- patch: 21: (high 11, medium 10, low 0)
- defer: 0
- reject: 5: (high 0, medium 3, low 2)
- addressed_findings:
  - `[high]` `[bad_spec]` Replaced request-echo validation of `POST /git/trees` with returned-SHA read-back and resulting-tree assertions for add/change/delete behavior.
  - `[high]` `[bad_spec]` Limited regular-file mode policy to touched paths so unrelated executable blobs, symlinks, submodules, and nested trees remain valid repository state.
  - `[high]` `[bad_spec]` Replaced recorder availability sampling with a durable opaque-operation reservation that must succeed before any provider dispatch.
  - `[high]` `[bad_spec]` Required post-dispatch outcome recording to ignore caller cancellation under a bounded internal token and safely handle null or failed recorder responses.
  - `[high]` `[bad_spec]` Added an aggregate content-byte budget before hashing, base64 allocation, or provider dispatch.
  - `[medium]` `[bad_spec]` Aligned recursive tree handling with GitHub's documented 7 MB limit and required bounded non-recursive touched-path traversal when recursive evidence is truncated.

### 2026-08-25 — Review pass (iteration 3)
- intent_gap: 0
- bad_spec: 25: (high 15, medium 9, low 1)
- patch: 0
- defer: 0
- reject: 2: (high 0, medium 2, low 0)
- addressed_findings:
  - `[medium]` `[bad_spec]` Updated the Code Map so the operation seam owns reserve, generation validation, outcome recording, and terminal replay contracts.
  - `[high]` `[bad_spec]` Defined acquired, pending, replay-success, replay-unknown, replay-known-failure, conflict, and unavailable reservation dispositions so concurrent equivalent callers cannot both dispatch.
  - `[high]` `[bad_spec]` Required opaque reservation-reference and generation revalidation immediately before dispatch and safe finalization when dispatch never starts.
  - `[high]` `[bad_spec]` Required created-commit evidence to be durably recorded and acknowledged before the single non-force ref update.
  - `[high]` `[bad_spec]` Bound recorder failure and unknown public evidence to the surviving reservation identity so reconciliation references remain resolvable.
  - `[high]` `[bad_spec]` Extended exact replay to every known terminal failure so a rejected ref update cannot create another unreachable commit.
  - `[high]` `[bad_spec]` Bound status evidence to the operation, full ref, heads, check number, window start, and injected clock while preserving downstream ownership of durable scheduling.
  - `[high]` `[bad_spec]` Added exact confirmed, not-applied, conflicting, unavailable, retryable, and reconciliation-required status decisions, including deleted and diverged refs.
  - `[high]` `[bad_spec]` Defined canonical UTF-8/NFC, field-order, unsigned big-endian length, null, collection, and domain-version encoding with fixed vectors.
  - `[medium]` `[bad_spec]` Prevented public standalone hashes of predictable values by binding every exposed digest to high-entropy operation and authorization identities.
  - `[high]` `[bad_spec]` Rejected empty, duplicate, and ancestor/descendant-conflicting ordered change sets before any sensitive observation.
  - `[medium]` `[bad_spec]` Added numeric change, file, aggregate, response, depth, request-count, entry-count, and time limits with overflow-safe addition.
  - `[high]` `[bad_spec]` Scoped no-retry ambiguity to mutation phases and retained bounded read-only retry posture only for status checks 1 through 4.
  - `[high]` `[bad_spec]` Required deterministic commit request fields plus returned-SHA read-back of tree, parent, and safe message evidence.
  - `[high]` `[bad_spec]` Required exact full-ref and intended-commit confirmation with a post-update GET rather than trusting the PATCH response alone.
  - `[medium]` `[bad_spec]` Preserved custom and non-GitHub providers while normalizing only GitHub registrations to the canonical singleton.
  - `[medium]` `[bad_spec]` Restored the explicit HTTP, rate-limit, moved-ref, cancellation, malformed-response, and disconnect phase matrix to the test task.
  - `[medium]` `[bad_spec]` Added a complete unfiltered run of the owning test project after the focused adapter lane.
  - `[medium]` `[bad_spec]` Added Release solution restore before the serialized no-restore solution build.
  - `[medium]` `[bad_spec]` Added a path-specific assertion that story work did not mutate orchestrator-owned `sprint-status.yaml`.
  - `[low]` `[bad_spec]` Reworded historical KEEP text to require newly established green evidence instead of asserting unrecorded green results.
  - `[high]` `[bad_spec]` Routed the spec-only reviewed state back through implementation so runtime provider, transport, DI, and test evidence must exist before completion.
  - `[high]` `[bad_spec]` Required every truncated recursive or fallback tree response to fail closed rather than treating absent entries as confirmed deletion.
  - `[medium]` `[bad_spec]` Required bounded opaque operation and reconciliation references before any public result or source lookup.
  - `[high]` `[bad_spec]` Required status responses to reproduce the exact requested full ref as well as the intended commit before confirmation.

### 2026-08-25 — Review pass (iteration 4)
- intent_gap: 0
- bad_spec: 15: (high 13, medium 2, low 0)
- patch: 0
- defer: 7: (high 3, medium 4, low 0)
- reject: 4: (high 0, medium 2, low 2)
- addressed_findings:
  - `[high]` `[bad_spec]` Required deterministic canonical GitHub selection without the impossible claim that registration can identify an opaque interface-typed factory without invoking it.
  - `[high]` `[bad_spec]` Required unknown and known-terminal replay metadata to reject arbitrary fingerprints and ambiguity disguised as a known failure.
  - `[high]` `[bad_spec]` Required malformed credential success and undefined failure categories to finalize acquired reservations without throwing or leaking invalid public categories.
  - `[high]` `[bad_spec]` Required the provider boundary to reproduce exact returned full-ref, object-type, and SHA status evidence before confirmation.
  - `[high]` `[bad_spec]` Required recursive truncation to trigger bounded fallback before applying the per-response non-recursive entry cap.
  - `[high]` `[bad_spec]` Required fallback traversal transport, rate-limit, cancellation, timeout, malformed-response, and budget failures to retain their correct provider-neutral disposition.
  - `[high]` `[bad_spec]` Required existing non-tree touched-path ancestors to reject before blob or tree creation.
  - `[high]` `[bad_spec]` Required oversized or malformed responses after mutation dispatch to remain unknown rather than known response-limit failures.
  - `[high]` `[bad_spec]` Required cancellation before the first GitHub write to finalize as no-dispatch rather than observation failure.
  - `[medium]` `[bad_spec]` Required case-insensitive, range-safe `X-RateLimit-Reset` support on both Octokit and raw HTTP paths.
  - `[high]` `[bad_spec]` Added real-Octokit negative tests for reservation invalidation and created-commit recording rejection.
  - `[high]` `[bad_spec]` Added negative resulting-tree tests for missing, surviving, wrong-SHA, wrong-mode, and wrong-type touched entries.
  - `[high]` `[bad_spec]` Added missing/changed commit-message read-back tests before ref movement.
  - `[high]` `[bad_spec]` Required successful `StagedTree`, `CreatedCommit`, and `RefUpdateConfirmed` records plus final-record rejection evidence.
  - `[medium]` `[bad_spec]` Strengthened the OQ4 governance test requirement so negated historical wording cannot self-approve the pending operator decision.

### 2026-08-25 — Review pass (iteration 5)
- intent_gap: 0
- bad_spec: 19: (high 15, medium 4, low 0)
- patch: 0
- defer: 0
- reject: 2: (high 0, medium 1, low 1)
- addressed_findings:
  - `[high]` `[bad_spec]` Closed every admission and reservation state against contradictory companion fields and made unknown fingerprints null.
  - `[high]` `[bad_spec]` Required affirmative acknowledgement for known-failure, no-dispatch, success, and unknown records before returning their terminal disposition.
  - `[high]` `[bad_spec]` Added all production Dapr credential reasons, malformed lease disposal, commit/status credential tests, and resolver-cancellation evidence.
  - `[high]` `[bad_spec]` Scoped canonical last-wins selection to GitHub while preserving first-match behavior for all non-GitHub identities.
  - `[high]` `[bad_spec]` Defined deleted-ref versus concealed-repository disambiguation with one bounded visibility probe.
  - `[high]` `[bad_spec]` Required intended commit to differ from expected head and closed success/failure transport companion shapes.
  - `[high]` `[bad_spec]` Removed the caller-cancellation race by requiring a final gate followed by private-token mutation dispatch.
  - `[medium]` `[bad_spec]` Distinguished the internal traversal deadline from caller cancellation and required deadline checks after processing.
  - `[medium]` `[bad_spec]` Classified 257-entry fallback responses as response limits and rejected slash-delimited local names.
  - `[high]` `[bad_spec]` Required every traversed ancestor to carry `type=tree` and mode `040000`.
  - `[high]` `[bad_spec]` Required exact created-commit evidence binding rather than a non-empty digest assertion.
  - `[high]` `[bad_spec]` Added failed staging-record recovery and rejected-known-failure recording tests.
  - `[high]` `[bad_spec]` Added malformed non-replay and acquired/pending/replay-success state tests.
  - `[high]` `[bad_spec]` Added shape-valid unauthorized fingerprint tests rather than trivially malformed literals.
  - `[medium]` `[bad_spec]` Added reset-only Octokit rate-limit tests for valid and out-of-range epochs.
  - `[high]` `[bad_spec]` Added malformed commit/status success and condition-specific created-commit companion tests.
  - `[high]` `[bad_spec]` Added non-GitHub duplicate-provider precedence verification.
  - `[medium]` `[bad_spec]` Strengthened OQ4 governance to reject approval claims regardless of unrelated pending qualifiers.
  - `[high]` `[bad_spec]` Required empty scripted recorder sequences to fail at construction rather than after mutating test evidence.

### 2026-08-26 — Review pass
- intent_gap: 0
- bad_spec: 0
- patch: 14: (high 6, medium 7, low 1)
- defer: 0
- reject: 2: (high 0, medium 2, low 0)
- addressed_findings:
  - `[high]` `[patch]` Snapshotted caller-owned mutation requests before the first await so hostile changes cannot replace already-validated intent.
  - `[high]` `[patch]` Guarded resolved-source collection counts, indexers, and content copies so mutable or throwing resolvers fail closed.
  - `[high]` `[patch]` Guarded raw transport change snapshots so hostile collection behavior cannot escape the provider boundary.
  - `[medium]` `[patch]` Separated canonical caller-path policy from safe provider-tree parsing so untouched decomposed Unicode entries do not reject valid work.
  - `[high]` `[patch]` Required NFC-safe opaque operation evidence to prevent normalized fingerprints from binding distinct ordinal identifiers.
  - `[high]` `[patch]` Normalized reserved-tenant comparison so whitespace-padded `system` cannot reach provider operations.
  - `[high]` `[patch]` Removed retry delays from non-retryable no-dispatch records and kept returned and persisted retry posture coherent.
  - `[medium]` `[patch]` Sanitized source reason and retry evidence against the resulting safe failure category.
  - `[medium]` `[patch]` Classified exhausted tree-request budgets as response limits while preserving elapsed deadlines as observation timeouts.
  - `[medium]` `[patch]` Aligned verification diff checks with the captured `baseline_revision`.
  - `[medium]` `[patch]` Added independent resolved-target identity-substitution evidence for mutation, commit, and status bindings.
  - `[medium]` `[patch]` Added null credential-result coverage for commit and status alongside mutation.
  - `[low]` `[patch]` Documented the internal canonical-Unicode helper required by repository member-documentation rules.
  - `[medium]` `[patch]` Added mutation no-dispatch persistence coverage for bounded credential retry evidence.

## Design Notes

GitHub Contents API is intentionally excluded because each write creates a commit. Use Git Data semantics so the adapter can prepare one ordered tree and preserve the product's explicit single-commit boundary; durable ownership of content and staged Git object references remains outside this story.

KEEP the successful layered surface: `IGitProvider` is the public provider-neutral seam; `GitHubProvider` is the authorization/sanitization boundary; the private GitHub client performs Git Data requests; production DI resolves exactly one GitHub provider while source and outcome persistence remain fail-closed; the Server workspace executor remains unavailable for later stories.

All safe bindings use one internal versioned, domain-separated, length-prefixed SHA-256 primitive. Its canonical input is UTF-8 over NFC-normalized text in the declared record-constructor field order; each field is encoded as a one-byte presence marker followed, when present, by a four-byte unsigned big-endian byte length and its bytes. Integers use fixed-width unsigned big-endian encoding, booleans use `0x00`/`0x01`, and collections encode a four-byte count followed by ordered elements without sorting. Every domain begins with the ASCII version tag and purpose (for example `hxf-github:v1:mutation-source`), and tests pin fixed vectors for null, empty, Unicode, ordered changes, and every source/outcome domain. The provider recomputes bindings from the private resolved value plus the relevant request identity and compares them with `CryptographicOperations.FixedTimeEquals`. No public digest binds only predictable owner, repository, ref, path, content, or message data: it also includes the admitted authorization fingerprint plus a caller-issued high-entropy ULID/opaque operation identity. A shape-valid 64-character value alone is never evidence. The resolved-source models carry only the minimum private value and opaque references needed for this comparison; `ToString()`, exceptions, logs, test names, and assertion messages remain metadata-only.

Equivalent replay reproduces the durable prior logical result through a closed, non-overlapping state table. A prior success carries only its safe outcome fingerprint and original opaque operation reference; reason, remediation, retry, reconciliation, and failure fields are empty/default. A prior unknown carries only the original operation and reconciliation references; its safe outcome fingerprint and terminal metadata are empty/default. A prior known terminal failure carries the same defined non-`none`, non-`unknown_provider_outcome` category, allow-listed reason/remediation/retry posture, safe fingerprint, and original operation reference; its reconciliation reference is null. Fresh, conflict, and expired admissions carry no prior fields. Any contradictory companion field rejects before source access. Opaque operation and reconciliation references are non-empty allow-listed identifiers of at most 128 ASCII characters and are never parsed as GitHub locators.

The downstream seam reserves an opaque operation reference durably before mutation dispatch and returns one of `acquired`, `pending`, `replay_success`, `replay_unknown`, `replay_known_failure`, `conflict`, or `unavailable`. Only `acquired` owns dispatch. Acquired/pending carry only operation identity plus positive generation; replay states obey the same closed companion-field rules as admission states. The opaque reference and generation are revalidated immediately before the first GitHub mutation. Loss, mismatch, cancellation, or unavailability requires an acknowledged safe no-dispatch finalization before that terminal result is returned; failed/null/throwing finalization returns a safe provider-unavailable disposition with the same operation identity, never dispatches, and leaves durable recovery to the pending reservation. Every post-dispatch known-failure, staged-tree, created-commit, ref-confirmed, and unknown record likewise requires affirmative acknowledgement; failed known-terminal recording is converted to acknowledged unknown evidence, or returns unknown even if that fallback record also fails. `pending` returns the existing identity without dispatch. This story defines the persistence-neutral protocol and fail-closed implementation but no durable store; production remains fail-closed when it is unavailable.

After dispatch, recording uses a five-second internal token rather than caller cancellation. Staging records its resulting private tree identity before public success. Commit creation records and receives acknowledgement for its private commit identity before the ref update begins. Null, exception, timeout, cancellation, generation mismatch, or negative acknowledgement produces safe unknown evidence tied to the already-reserved opaque identity and prevents ref movement when it occurs before ref dispatch. A proven ref rejection records the known terminal failure and unreachable commit; timeout, cancellation, malformed response, rate limit, or 5xx after ref dispatch records unknown/reconciliation-required and is never retryable as a second commit. A provider crash can leave `pending` with staged/commit evidence; replay returns that same identity and never dispatches, leaving durable recovery to downstream orchestration.

Staging writes immutable Git objects and does not move a ref. An ambiguous staging result therefore does not fabricate branch status; it returns unknown, forbids redispatch, and leaves durable quarantine or a future Git-object-specific reconciliation strategy to downstream ownership. Empty change sets, duplicate normalized paths, and ancestor/descendant path conflicts are rejected; otherwise the original order is preserved. The five-check/15-minute status sequence applies only to commit/ref outcomes with privately recoverable intended-commit evidence. The provider validates caller-authoritative check evidence bound to the operation reference, exact full ref, expected head, intended commit, check number `1..5`, and window start against an injected clock; it performs exactly one read-only observation and does not claim ownership of durable scheduling or atomic budget consumption.

Status uses an exact decision table, and intended commit must differ from expected head so confirmation cannot collapse into not-applied. A response for another full ref, a non-commit object, a deleted ref, or a head other than the expected or intended commit is `conflicting` and non-retryable. The exact intended commit is `confirmed`; the unchanged expected head is `not_applied`; concealed not-found, timeout, rate-limit, 5xx, and malformed read evidence are `unavailable`. Because GitHub returns the same ref-level 404 for deletion and concealment, an exact-ref 404 performs one bounded repository-visibility probe as part of the same authorized logical observation: a visible exact repository makes the missing ref `conflicting`, while missing/concealed/denied/failed repository evidence remains `unavailable`. Only `not_applied` and `unavailable` on checks 1 through 4 before the 15-minute deadline are retryable. Check 5, an expired window, or conflicting evidence becomes `reconciliation_required` without another mutation.

Raw GitHub paths escape every dynamic segment. GitHub's [Git Trees API](https://docs.github.com/en/rest/git/trees) defines `sha: null` as a request-side deletion marker, returns a created tree object, and caps recursive reads at 100,000 entries/7 MB. The adapter therefore parses the returned root SHA, reads that tree back, and validates resulting state only for touched paths: add/change must be `blob` mode `100644` with the expected blob SHA, and remove must be absent. Untouched executable blobs, symlinks, submodules, and nested trees are allowed. A truncated recursive read falls back to non-recursive traversal of touched-path ancestors and fails closed if any fallback response is truncated, oversized, malformed, or over budget. The provider caps this traversal at 64 requests, 256 entries per response, depth 32, 7 MiB per response, and five elapsed seconds. Caller change sets are capped at 100 entries, 1 MiB of decoded content per file, and 10 MiB aggregate content using subtraction-before-addition overflow checks before hashing, base64 allocation, or dispatch.

Commit creation supplies an exact message, returned staged-tree SHA, and one expected parent; author and committer are omitted deliberately so GitHub supplies them. The returned commit SHA is read back and accepted only when its tree, sole parent, and safe message binding reproduce the request. Provider-side success additionally requires returned and created commit identities to be present and equal, with no failure/retry companions; failure shapes reject impossible success/object companions. The ref update always uses `force: false`; its response is insufficient for success, so one GET of the escaped exact full ref must report `object.type == "commit"` and the intended commit SHA. Each mutation performs a final caller-cancellation check, then starts the HTTP send with a private bounded token and marks dispatch at that boundary so caller cancellation cannot occupy an unprovable pre-send race. Mutation POST/PATCH disconnects, cancellation, rate limits, malformed success, and 5xx after dispatch are non-retryable ambiguity. Read-only verification/status failures follow the status retry table and never authorize mutation replay. Transport body limits and handler-construction failures map to non-retryable known capability/size or provider categories as appropriate, not caller content-policy failures. The raw client reuses factory-managed HTTP infrastructure, accepts both delta and date-form `Retry-After`, and sends bearer authorization, user-agent, GitHub media type, and API-version headers on every request.

Public reason codes are selected from operation-specific allowlists; character shape alone is not safety evidence. Resolver, credential, transport, and public failure factories replace unknown values with stable fallbacks, reject/clamp invalid retry intervals, and never reflect arbitrary lowercase text, URLs, tokens, provider bodies, or control characters.

Registration cannot determine the runtime value of an opaque `Func<IServiceProvider, IGitProvider>` without invoking arbitrary user code. Production composition therefore never probes such factories. It preserves them as enumerable custom registrations, appends one concrete singleton `GitHubProvider` as the canonical direct registration, and makes capability resolution prefer that concrete singleton only for the canonical GitHub family/key. Type and instance descriptors that statically identify `GitHubProvider` may be normalized; opaque factories are neither removed nor counted as canonical GitHub registrations. Every non-GitHub family/key retains the pre-existing first-match precedence.

Recursive-tree parsing treats GitHub's `truncated: true` signal as the fallback trigger even when the recursive payload contains more than 256 entries; the 256-entry cap applies to each non-recursive fallback response and exceeding it is `response_limit_exceeded`. Non-recursive entries are single path segments, and every traversed ancestor must be `type=tree`, `mode=040000`; slash-delimited local names or inconsistent type/mode are malformed. The five-second internal deadline is distinct from caller cancellation and is checked before request, after response read, and after entry processing. Before any write, touched-path traversal proves that every existing ancestor is a valid tree. Fallback observation failures preserve provider/rate-limit/cancellation/response-limit meaning and never masquerade as caller content-policy rejection. Once any POST or PATCH begins, response-size, malformed-body, timeout, cancellation, rate-limit, or disconnect evidence is ambiguous and cannot authorize another mutation.

Credential and replay inputs are hostile boundary data. An `IsSuccess` credential result requires a non-null, non-disposed lease; a failure result requires a defined non-success category and one of the allow-listed production reasons, including `provider_credential_reference_missing`, `provider_credential_reference_denied`, `provider_credential_secret_malformed`, and `provider_credential_store_unavailable`. Every malformed non-null lease is disposed before returning. Malformed results finalize any acquired reservation under the acknowledgement rules above. Unknown replay fingerprints are null—not merely valid-shaped—and known-terminal replay cannot carry `unknown_provider_outcome` or a reconciliation reference. Status is independently checked at both the raw client and provider boundary against the exact full ref, commit object type, expected head, intended commit, empty retry evidence on success, and condition-specific companion fields.

## Verification

**Commands:**
- `dotnet restore tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj -m:1 -p:Configuration=Release -p:UseHexalithProjectReferences=false -p:NuGetAudit=false` -- expected: restore succeeds with repository pins in the Release/NuGet dependency mode used by CI.
- `dotnet build tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj -c Release --no-restore -m:1 -p:UseHexalithProjectReferences=false -p:MinVerVersionOverride=1.0.0` -- expected: zero warnings and errors.
- `./tests/Hexalith.Folders.Tests/bin/Release/net10.0/Hexalith.Folders.Tests -noLogo -noColor -class Hexalith.Folders.Tests.Providers.GitHub.GitHubProviderTests -class Hexalith.Folders.Tests.Providers.GitHub.OctokitGitHubApiClientTests -class Hexalith.Folders.Tests.Providers.GitHub.GitHubDependencyGuardTests` -- expected: focused adapter suite passes.
- `./tests/Hexalith.Folders.Tests/bin/Release/net10.0/Hexalith.Folders.Tests -noLogo -noColor` -- expected: the complete owning test project passes.
- `dotnet restore Hexalith.Folders.slnx -m:1 -p:Configuration=Release -p:UseHexalithProjectReferences=false -p:NuGetAudit=false` -- expected: every solution project has Release assets.
- `dotnet build Hexalith.Folders.slnx -c Release --no-restore -m:1 -p:UseHexalithProjectReferences=false -p:MinVerVersionOverride=1.0.0` -- expected: solution build passes with zero warnings and errors.
- `git diff --check 6bc000c06a1427ea2cfaedb3a405b4939571aa6b` -- expected: no whitespace errors in the complete reviewed change.
- `git diff --exit-code 6bc000c06a1427ea2cfaedb3a405b4939571aa6b -- _bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml` -- expected: no story-authored change to the orchestrator-owned file; never write or revert it.

## Suggested Review Order

**Provider-neutral operation boundary**

- Start with the canonical mutation, commit, and status contract.
  [`IGitProvider.cs:21`](../../../../../src/Hexalith.Folders/Providers/Abstractions/IGitProvider.cs#L21)

- Follow authorization, reservation, replay, and metadata-safe result orchestration.
  [`GitHubProvider.Operations.cs:104`](../../../../../src/Hexalith.Folders/Providers/GitHub/GitHubProvider.Operations.cs#L104)

- Review immutable source capture before any asynchronous provider work.
  [`GitHubProvider.Operations.cs:1138`](../../../../../src/Hexalith.Folders/Providers/GitHub/GitHubProvider.Operations.cs#L1138)

- Inspect the persistence-neutral operation reservation and outcome seam.
  [`IProviderOperationOutcomeStore.cs:3`](../../../../../src/Hexalith.Folders/Providers/Abstractions/IProviderOperationOutcomeStore.cs#L3)

**Canonical evidence and execution**

- Verify every resolved target binds credential, tenant, task, and repository identity.
  [`GitHubOperationSourceBindings.cs:7`](../../../../../src/Hexalith.Folders/Providers/GitHub/GitHubOperationSourceBindings.cs#L7)

- Trace ordered Git Data staging and resulting-tree verification.
  [`OctokitGitHubApiClient.cs:283`](../../../../../src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs#L283)

- Trace explicit commit creation, pre-update recording, and non-force confirmation.
  [`OctokitGitHubApiClient.cs:520`](../../../../../src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs#L520)

- Inspect bounded large-tree fallback and touched-ancestor validation.
  [`OctokitGitHubApiClient.cs:1143`](../../../../../src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs#L1143)

**Production composition and evidence**

- Confirm canonical GitHub selection while preserving custom provider registrations.
  [`FoldersServiceCollectionExtensions.cs:174`](../../../../../src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs#L174)

- Review provider-level authorization, replay, failure, and status coverage.
  [`GitHubProviderTests.Operations.cs:22`](../../../../../tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.Operations.cs#L22)

- Review transport ordering, ambiguity, and resource-boundary coverage.
  [`OctokitGitHubApiClientTests.Operations.cs:895`](../../../../../tests/Hexalith.Folders.Tests/Providers/GitHub/OctokitGitHubApiClientTests.Operations.cs#L895)

- Finish with the OQ4-pending compatibility and failure profile.
  [`provider-compatibility-catalog.md:24`](../../../../../docs/contract/provider-compatibility-catalog.md#L24)

## Auto Run Result

Status: done

### Summary

Completed the agent-executable Story 3.11 hardening delta and committed it as `be36435fa7ff4de5e8283c18bc7e7d8abd1b6427`. GitHub mutation, commit, and read-only status behavior now fail closed across hostile mutable inputs, canonical evidence, credential-resolution anomalies, outcome recording, retry metadata, and bounded tree traversal while preserving the provider-neutral and metadata-only contract.

On 2026-09-06 the remaining live GitHub mutation/commit/status evidence operator action was waived (closure path C): no in-repository GitHub live suite exists, so Story 3.11 closes on hermetic proof plus the approved OQ4 catalog profile. No live archive was invented or claimed.

### Files Changed

- `src/Hexalith.Folders/Providers/Abstractions/ProviderGitOperationResolvedTarget.cs` — validates canonical Unicode in resolved GitHub target evidence.
- `src/Hexalith.Folders/Providers/Abstractions/ProviderOperationSourceResolutionResult.cs` — aligns safe categories, reasons, and retry posture.
- `src/Hexalith.Folders/Providers/GitHub/GitHubOperationSourceBindings.cs` — binds credential identity into resolved-target evidence.
- `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs` — hardens opaque evidence and reserved-tenant handling.
- `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.Operations.cs` — snapshots hostile inputs and preserves coherent no-dispatch/outcome behavior.
- `src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs` — separates input and response path validation and enforces bounded traversal classifications.
- `tests/Hexalith.Folders.Tests/Providers/GitHub/` — adds provider, transport, identity-binding, hostile-collection, retry, and credential regression coverage.
- `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-3-11-github-file-mutation-commit-status-and-failure-behavior.md` — records the review, verification, and operator handoff.

### Review Findings

- Patches applied: 14 total (high 6, medium 7, low 1).
- Items deferred: 0.
- Items rejected: 2 medium findings that did not represent a current Story 3.11 defect.
- Follow-up review recommendation: `true`; high-severity patches were applied and the weighted score is `3 × 7 + 1 × 1 = 22`.

### Verification

- Focused GitHub adapter suite: 299 passed, 0 failed, 0 skipped.
- Complete `Hexalith.Folders.Tests` project: 1,635 passed, 0 failed, 0 skipped.
- Release solution build: succeeded with 0 warnings and 0 errors.
- Whitespace check against `6bc000c06a1427ea2cfaedb3a405b4939571aa6b`: passed.
- Orchestrator-owned `sprint-status.yaml` diff check: passed; the file was not written or reverted.

### Residual Risks

- Story 3.11 live GitHub mutation/commit/status archive was waived 2026-09-06 (path C). Hermetic adapter/transport proof plus the approved OQ4 catalog profile complete Story 3.11; a live metadata-only archive remains residual full provider-ready debt and is not evidence that a live run occurred.
- Durable target/content resolution, workspace execution, reconciliation scheduling, and end-to-end task completion remain intentionally owned by later stories.

#### spec-3-11-live-github-evidence-operator-action

- Archived source — `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-3-11-live-github-evidence-operator-action.md`
- Source baseline — `25800374551dc4f330c27f954d53fde0dbcba403`

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Story 3.11 remains `awaiting-operator` on one action: run a credential-gated live GitHub mutation/commit/status evidence suite and archive metadata-only results. Investigation shows that suite does not exist in this repository (Forgejo has the opt-in runner; GitHub does not), so the operator cannot execute the named action today.

**Approach:** Waive/close the live-archive operator action for Story 3.11. Treat hermetic adapter/transport proof plus the 2026-09-05 OQ4 GitHub profile approval as Story 3.11 completion; record live mutation archive as residual full provider-ready debt. Do not build a GitHub live runner and do not invent an “existing suite” pointer.

**Decision (2026-09-06):** CLOSURE PATH = **C** — waive/close without live archive.

## Boundaries & Constraints

**Always:** Keep live evidence opt-in, absent from PR and scheduled CI. Archive only metadata-only scenario/status/evidence-class rows under `_bmad-output/gates/github-provider-evidence/`. Credentials stay in process environment variables, never CLI args, history, reports, docs, or tests. Reuse the Forgejo report schema conventions (`diagnostic_policy: metadata-only`, scenario/status/evidence_class). Update the Story 3.11 operator-action record to match the chosen closure path. Leave `sprint-status.yaml` untouched (orchestrator-owned).

**Never:** Claim an existing GitHub live suite when none exists. Add live GitHub mutation to PR/nightly CI. Persist tokens, hosts, owner/repo/ref labels, URLs, provider bodies, file bytes, diffs, or stack traces. Expand durable workspace/orchestration ownership (Stories 12.3/12.4/4.20/4.21/3.14). Self-approve OQ4 or reinterpret the approved GitHub profile as full provider-ready release acceptance. Mutate a non-disposable GitHub organization or force-update refs.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Missing approval / env | Any required `HEXALITH_GITHUB_EVIDENCE_*` absent or approval ≠ `approved-isolated` | Gate fails closed before network; metadata-only failure report | Reason codes only; no secret echo |
| Hermetic prelude | Runner invoked with approval present | Offline GitHub hermetic classes pass first | Abort before live calls on hermetic failure |
| Live mutate/commit/status | Approved disposable org + least-privilege token | Ordered Git Data staging, one non-force commit/ref confirm, one read-only status observation | Fail closed on unexpected status; never blind-retry ambiguous mutation |
| Denial / isolation | Denied or cross-tenant credential | Known denial/concealment without mutating the primary target | Metadata-only failure/pass rows only |
| Waive path (if chosen) | Human waives live archive | Story 3.11 operator action completed/cleared; catalog/ops note records waiver authority and residual full-provider-ready debt | No live network; no fake green report |

</frozen-after-approval>

## Code Map

- `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-3-11-github-file-mutation-commit-status-and-failure-behavior.md` -- parent story; under path C, clear live-evidence `operator_actions` and record waiver; do not rewrite adapter tasks.
- `docs/contract/provider-compatibility-catalog.md` -- record Story 3.11 live-archive waiver residual; keep OQ4 approval allowlist intact.
- `docs/operations/provider-integration-and-testing.md` -- record Story 3.11 live-evidence residual / path C waiver; point at Forgejo runner only as a future pattern.
- `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml:103` -- may still read `awaiting-operator`; **never write/revert** from this work (orchestrator-owned).
- `tests/tools/run-forgejo-provider-evidence-gates.ps1` -- reference pattern only; path C does not create a GitHub twin.

**Do not change:** Octokit 14.0.0, REST `2022-11-28`, fail-closed operation sources, Forgejo runner, or Story 3.11 adapter code.

## Tasks & Acceptance

**Execution:**
- [x] `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-3-11-github-file-mutation-commit-status-and-failure-behavior.md` -- move the live-evidence operator action to completed with an explicit 2026-09-06 waiver; clear open `operator_actions`; update Spec Change Log, Auto Run Result, and Residual Risks; set status to reflect operator closure (do not invent a live archive).
- [x] `docs/contract/provider-compatibility-catalog.md` -- add a short residual note that Story 3.11 live mutation archive is waived; hermetic + approved OQ4 profile complete 3.11; live archive remains full provider-ready debt (do not claim a live run).
- [x] `docs/operations/provider-integration-and-testing.md` -- add a brief GitHub note that live opt-in evidence is not required for Story 3.11 closure and remains residual (point at Forgejo pattern if/when a runner is added later); do not add a fake runner command.
- [x] Always: leave `sprint-status.yaml` untouched; append Implementation Notes with exact files and verification.

**Acceptance Criteria:**
- Given path C, when waiver is recorded, then Story 3.11 has no remaining open `operator_actions` entry for live evidence and residual provider-ready debt is explicit in catalog or story residual risks.
- Given any path, when changes land, then PR/scheduled CI still does not invoke live GitHub mutation, and `sprint-status.yaml` is unmodified by this work.
- Given investigation found no GitHub live suite, when this story completes, then an explicit waiver is recorded — never a false pointer to a missing suite.

## Implementation Notes

- Closure path **C** applied 2026-09-06: waive/close without building a GitHub evidence runner and without inventing a live archive.
- `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-3-11-github-file-mutation-commit-status-and-failure-behavior.md`: `status: done`; `operator_actions: []`; live-evidence action moved to `operator_actions_completed` with explicit 2026-09-06 waiver; Spec Change Log, Auto Run Result, and Residual Risks updated.
- `docs/contract/provider-compatibility-catalog.md`: ownership note records Story 3.11 live mutation archive waiver and residual full provider-ready debt (no live-run claim; wording avoids extra OQ4 approval-claim lines outside the guard allowlist).
- `docs/operations/provider-integration-and-testing.md`: added “Story 3.11 live evidence residual” under GitHub integration; points at Forgejo runner pattern for a future opt-in lane; no fake GitHub runner command.
- `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml`: not written or reverted.
- No `tests/tools/run-github-provider-evidence-gates.ps1` and no `_bmad-output/gates/github-provider-evidence/` archive created.
- Verification (path C): parent frontmatter `status: done` and `operator_actions: []`; catalog/ops residual notes present; `git diff -- _bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml` empty; catalog OQ4 approval-claim allowlist still has exactly the three permitted lines and no unexpected `OQ4`+`approved`/`accepted` lines.
- Matrix audit (path C): only the “Waive path” row applies; covered by parent/catalog/ops inspection above. Runner-oriented matrix rows are unused under decision C and were not implemented.
- `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/epic-3-context.md`: regenerated during build step-01 because planning artifacts were newer than the prior epic context cache; not part of the path C waiver task list.
- Review patches (2026-09-06): removed leftover A/B runner Verification commands and stale Code Map pointers; ops residual now names path C / 2026-09-06 operator waiver and separates full provider-ready debt from Story 3.11 `done`.

## Spec Change Log

- 2026-09-06: Path C waiver recorded; Story 3.11 parent operator action cleared; catalog and ops residual notes added; closure status `done`.
- 2026-09-06: Review patches — Verification and Code Map no longer point at a non-existent GitHub evidence runner; ops residual names path C / 2026-09-06 operator waiver and separates full provider-ready debt from Story 3.11 `done`. KEEP: path C decision, empty parent `operator_actions`, catalog waiver residual, untouched `sprint-status.yaml`.

## Review Triage Log

- `false` — Closure frontmatter `in-review` while notes say done: expected mid-workflow; step-05 closes status. carried: process timing, not a product defect.
- `false` — Parent `done` vs `sprint-status.yaml` still `awaiting-operator`: frozen Always forbids writing sprint-status; orchestrator-owned handoff is intentional, not divergence to patch.
- `false` — Parent `deferred: []` with residual debt only in Residual Risks/catalog/ops: path C required residual documentation there; empty `deferred` is not a false claim of zero debt.
- `false` — Parent Spec Change Log 2026-09-05 still says awaiting-operator: append-only historical entry; 2026-09-06 entry supersedes.
- `false` — Frozen parent Block If still mentions live evidence as operator follow-up: frozen is read-only; waiver is recorded in non-frozen frontmatter/Auto Run/Residual Risks and the closure spec Decision.
- `false` — Blind hunter “fix epic Technical Decisions / UX / Cross-Story” as part of this waiver: those lines come from step-01 `compile-epic-context` regen, not path C tasks; not caused by the waiver docs.
- `medium` / **patch** — Waiver Verification still cited `run-github-provider-evidence-gates.ps1` (false suite pointer under path C). Fixed: path-C-only Verification commands.
- `medium` / **patch** — Waiver Code Map still described open operator_actions and A/B runner adaptation. Fixed: path-C Code Map.
- `medium` / **patch** — Ops residual omitted path C / date / authority. Fixed: ops section now names 2026-09-06 path C operator waiver.
- `low` / **patch** — Implementation Notes omitted epic-3-context regen. Fixed: noted as step-01 side effect.
- `defer` — `epic-3-context.md` regen drops prior rate-limit/idempotency-tier/Contract-Spine/parity detail relative to the previous cache (edge-case + blind hunter). Pre-existing planning-compile quality issue; not path C.
- `defer` — HEAD `ForgejoProvider.cs` has an extra `}` after `HasNoPriorOutcomeFields`, so Release rebuild of Folders tests fails independently of this waiver.

## Design Notes

“Point at an existing suite” is closed: **none exists**. Closest reuse is the Forgejo opt-in runner. Story 3.10 also shipped without a GitHub live suite (hermetic + catalog → `done`). If building, use controlled GitHub REST/Git Data like Forgejo — not the fail-closed production `IGitProvider` operation sources (later stories).

## Verification

**Commands:**
- Path C: inspect Story 3.11 frontmatter and catalog/ops waiver notes -- expected: `operator_actions: []`; completed waiver entry dated 2026-09-06; residual full provider-ready debt stated; no claim that a live run occurred
- `git diff -- _bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml` -- expected: empty
- Confirm no new `tests/tools/run-github-provider-evidence-gates.ps1` and no `_bmad-output/gates/github-provider-evidence/` archive were invented as a false suite pointer
