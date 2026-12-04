---
ticket: 10
status: "done"
type: "feature"
baseline_revision: "5edccc3d3fed4f5fc239415e50268fb789a80c32"
---

# Story 3.10 · GitHub repository provisioning, binding, and branch/ref behavior

## Intent

GitHub repository provisioning, existing-repository binding, and branch/ref behavior to execute through the canonical provider port.

## Canonical acceptance criteria

**Given** a tenant administrator has configured an approved GitHub binding, opaque credential reference, repository policy, and current readiness evidence
**When** an authorized create or bind operation executes through the real Octokit-backed provider seam
**Then** authorization and evidence freshness are checked before credential or target resolution, exactly one eligible mutation occurs, and canonical identity plus exact branch/ref compatibility determine success, equivalent existing, or safe conflict
**And** equivalent replay, conflicting replay, known provider failures, timeout or ambiguous post-dispatch outcomes, and cancellation boundaries return canonical results without blind mutation retry
**And** durable handoff evidence is provider-neutral, restart-safe, metadata-only, and excludes credentials, raw repository/ref locators, URLs, response bodies, and hidden existence
**And** completion requires real deployed composition plus positive, denial, conflict, failure, timeout/unknown, tenant-isolation, and boundary evidence; fake-only or unavailable behavior is not completion.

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

- Source artifact: `3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md`
- Historical build record status: `not recorded`

# Story 3.10: GitHub repository provisioning, binding, and branch/ref behavior

Status: done

<!-- Note: Validation is optional. Run validate-create-story for quality check before dev-story. -->

## Story

As an authorized actor,
I want GitHub repository provisioning, existing-repository binding, and branch/ref behavior to execute through the canonical provider port,
so that a tenant folder can use GitHub without provider-specific leakage, duplicate bindings, or ambiguous retry behavior.

## Terms and Authority

- Story 3.10 is introduced by the approved 2026-07-14 implementation-readiness structural correction and amended by the 2026-07-15 authority reconciliation. The current `epics.md` ends Epic 3 at Story 3.9, so this dedicated story file becomes the authoritative Story 3.10 definition until the planning manifest and epics inventory are reconciled. Split stories do not inherit the historical `done` status of Story 3.3.
- An **opaque reference** such as `repositoryProfileRef`, `externalRepositoryRef`, or `branchRefPolicyRef` is an authorization-scoped identifier. It is never a GitHub owner, repository name, URL, branch, tag, ref, or other provider locator.
- A **resolved target** is the short-lived, internal result of resolving authorized opaque references and approved tenant naming/ref policy after authorization succeeds. Raw owner, repository, endpoint, default-branch, selected-ref, and protection values remain in memory only for the provider call and must not be stored in events, durable process state, public results, logs, traces, metrics, fingerprints, or exceptions.
- **Equivalent existing** means the canonical GitHub repository identity and the originating operation or separately authorized binding intent both prove that the existing provider state is the exact intended state. Name similarity, case folding, redirect/rename behavior, or a GitHub `already exists` response alone is insufficient.
- **Known failure** means GitHub supplied enough trustworthy evidence to select a stable canonical failure category. **Unknown provider outcome** means a mutation may have applied but its result is not proven; it requires reconciliation and must never trigger a blind second mutation.
- Story 3.10 owns the GitHub provider-side create, bind, canonical-identity, duplicate/alias, and branch/ref validation slice. Story 3.8 owns tenant-admin policy configuration, Story 3.11 owns GitHub file/commit/status behavior, and Story 3.14 owns runtime subscription, durable asynchronous orchestration, and the final folder binding transition.

## Acceptance Criteria

1. Given a tenant administrator has configured an approved GitHub binding, opaque credential reference, repository naming/default-ref/capability policy, current readiness evidence, and the caller has create or bind authority, when a Story 3.10 operation begins, then authentication, managed-tenant/organization/folder/provider-binding authorization, evidence scope/freshness, and input validation complete before target resolution, credential resolution, client construction, repository/ref lookup, GitHub observation, or audit side effects; every denied, stale, malformed, reserved-tenant, or tenant-mismatched path proves zero provider and secret-store calls.
2. Given authorization succeeds, when repository or branch/ref input is needed, then a focused internal resolver converts only authorized opaque references and approved policy into a typed GitHub target after authorization; `repositoryProfileRef`, `externalRepositoryRef`, and `branchRefPolicyRef` are never parsed or forwarded as owner/repository/ref values, raw target material is bounded to the provider call, and returned/persisted evidence contains only canonical provider-neutral identifiers and safe fingerprints.
3. Given an authorized creation request resolves to an approved organization, repository name, visibility, and default-ref policy and GitHub accepts the operation, when `IGitProvider.CreateRepositoryAsync` executes through the real Octokit-backed seam, then exactly one repository-creation mutation is sent with the pinned product/API profile, the returned GitHub identity is normalized to a canonical safe fingerprint/result, no provider DTO escapes `Providers/GitHub`, and provider success remains a non-terminal handoff for Story 3.14. The adapter must not implicitly create a README, license, `.gitignore`, initial commit, or alternate default branch unless the approved OQ4 profile explicitly requires that behavior.
4. Given an authorized existing-repository target, when `IGitProvider.ValidateRepositoryBindingAsync` executes, then the adapter verifies access, immutable/canonical GitHub repository identity, required permission posture, default branch, selected branch/ref, and configured policy compatibility before returning a canonical binding result; missing and access-hidden repositories remain externally indistinguishable, and raw owner/repository/ref or GitHub response data is not returned.
5. Given a repository already exists, redirects after rename, differs only by a provider alias/case rule, or is already bound, when provisioning or binding evaluates it, then canonical GitHub identity is used to distinguish equivalent replay/authorized alias from duplicate or conflicting intent; only proven equivalent state returns `EquivalentExisting`, while every unproven or differently bound target returns a stable safe conflict without exposing protected identity or attaching to it implicitly.
6. Given Story 3.8's resolved tenant-admin-owned branch/ref policy, when GitHub compatibility is evaluated, then the adapter checks the exact default and selected branch/ref, required capability, and protection posture using explicit branch/ref semantics; it distinguishes missing ref, unsupported operation, insufficient contents permission, insufficient administration permission, policy conflict, and temporarily unavailable evidence without treating a policy reference as a raw branch name or using a prefix match as an exact ref match.
7. Given an idempotency key is unexpired, when equivalent intent is replayed, then the same logical result is returned without a second GitHub mutation; conflicting intent returns the canonical idempotency conflict before provider access and without prior-intent disclosure; an expired key returns `idempotency_key_expired` without execution. A provider-side existing repository is accepted as replay success only when canonical identity and operation-ownership/binding-intent evidence prove equivalence.
8. Given GitHub proves invalid input, invalid credentials, insufficient permissions, concealed/not-found target, duplicate/validation conflict, branch/ref or protection conflict, primary rate limit, secondary/abuse rate limit, service unavailability, or another known condition, when the adapter maps the response, then it selects the existing stable `ProviderFailureCategory`, preserves only safe retry-after/remediation evidence, keeps authentication/authorization/concealment semantics distinct where the public boundary permits, and excludes provider response bodies, URLs, identities, and raw exception text from every output channel.
9. Given a mutating GitHub call is cancelled, times out, disconnects, or produces malformed/ambiguous evidence after dispatch may have occurred, when the adapter cannot prove application or non-application, then it returns `unknown_provider_outcome` with a safe operation identity and reconciliation requirement, does not automatically retry or issue a second create, and documents the Octokit cancellation limitation rather than claiming upstream cancellation. Cancellation before dispatch performs no mutation.
10. Given a provider operation can outlive a worker process, when Story 3.10 returns success, known failure, equivalent existing, conflict, or unknown outcome, then provider-neutral operation identity, result category, retryability, and sanitized reconciliation evidence can be represented in durable/restart-safe models without credentials, raw targets, Octokit objects, or provider payloads; restart does not cause a blind mutation. Story 3.14 remains responsible for subscribing, persisting the full process lifecycle, reconciliation scheduling, and publishing the final folder binding status.
11. Given any authorized success, denial, replay, conflict, known failure, or unknown outcome, when audit, support, readiness, or diagnostic evidence is emitted, then it is C9-safe and metadata-only: tenant, actor, task/operation/correlation, provider/binding safe references, capability/result category, timing, retryability, and sanitized reason may be present; token/credential values, owner/repository/ref labels, URLs, response bodies, file content, and hidden existence are absent. Story 3.9 remains a stored-evidence query and must not be changed to make live provider calls.
12. Given GitHub behavior assumptions are used, when this story is implemented, then the Octokit `14.0.0` and REST `2022-11-28` profiles, explicit `X-GitHub-Api-Version` header, accepted credential modes, permission/capability assumptions, creation defaults, alias semantics, and reconciliation policy are pinned and testable. The absent `docs/contract/provider-compatibility-catalog.md` and unresolved OQ4 remain release/provider-ready acceptance blockers; this story must not self-approve the catalog or advertise full GitHub readiness, and an API-version upgrade is a deliberate compatibility change rather than incidental work.
13. Given implementation exposes the canonical provider port, when a public contract gap is found, then the OpenAPI Contract Spine, current C13 inventory, parity and previous-spine fixtures, generated SDK, docs, and tests change together through the generation workflow; otherwise public contracts remain unchanged. Octokit types, GitHub endpoint shapes, raw target data, and provider-specific failure payloads never cross the core/public boundary.
14. Given Story 3.10 tests run in the PR gate, then focused hermetic tests cover authorized real-path creation/binding/ref success, denied no-touch behavior, secure target resolution, safe 404/concealment, duplicate and alias handling, equivalent/conflicting/expired replay, default/protected/missing refs, 400/401/403/404/409/422/429/5xx and both rate-limit postures, cancellation before dispatch, timeout/ambiguity after dispatch, restart-safe result evidence, no blind retry, explicit headers, and sensitive-sentinel exclusion. Tests exercise the concrete Octokit adapter through a fake `IConnection`/transport or equivalent network-free seam; optional live/nightly drift checks are credential-gated, non-secret-leaking, and non-mutating unless their environment is explicitly provisioned for mutation. Full provider-ready status also requires Story 3.11 and OQ4 acceptance.

## Tasks / Subtasks

- [ ] Reconcile Story 3.10 authority, compatibility assumptions, and public-contract impact before implementation. (AC: 12, 13)
  - [x] Record that the 2026-07-14 structural correction as amended by 2026-07-15 is the source for this split story; do not infer completion from historical Story 3.3.
  - [ ] Confirm the narrowed Story 3.3 production readiness path is operational before claiming Story 3.10 real-path acceptance. `OctokitGitHubApiClient.GetReadinessAsync` is also currently a stub, but must be fixed under Story 3.3 or an explicitly approved scope change rather than silently absorbed here.
  - [x] Confirm the current Contract Spine can carry the provider-neutral creation/binding outcomes. If a public gap is proven, update the OpenAPI source, generation inputs/outputs, C13 inventory, parity/previous-spine fixtures, docs, examples, and tests as one change; do not hand-edit generated SDK files.
  - [x] Create or update `docs/contract/provider-compatibility-catalog.md` only as evidence for human OQ4 acceptance. Pin the supported GitHub product/API profile, credential modes, permissions, creation defaults, branch/ref/protection capabilities, rate-limit behavior, alias rules, and reconciliation policy without declaring OQ4 approved.
  - [x] Keep Octokit at the centrally pinned `14.0.0` and explicitly send `X-GitHub-Api-Version: 2022-11-28`; do not opportunistically adopt the newer REST profile.

- [x] Add the minimum authorized target and policy-resolution seam. (AC: 1, 2, 11)
  - [x] Introduce one-public-type-per-file provider-neutral request/result models and a focused resolver interface for creation targets, binding targets, and resolved branch/ref policy. Resolve opaque references only after the existing authorization/evidence gates succeed.
  - [x] Extend `ProviderRepositoryCreationRequest`, `ProviderRepositoryBindingRequest`, or an adjacent internal model only enough to convey resolved authorized intent to the provider without making raw GitHub locators public or durable.
  - [x] Keep raw organization, repository, endpoint, default-branch, selected-ref, and protection values in a short-lived in-memory object; never add them to `ProviderTargetEvidence`, safe fingerprints, aggregate events, read models, process state, telemetry, audit, exception messages, or public results.
  - [x] Preserve credential lease disposal and ensure target resolution, credential resolution, client construction, and provider access all remain after authentication/tenant/action authorization and current evidence validation.

- [x] Implement real GitHub repository creation through the existing provider seam. (AC: 3, 7, 8, 9, 10, 12)
  - [x] Retain the supplied `GitHubClient` in `OctokitGitHubApiClient`; construct the exact organization/name/visibility request from the resolved target and approved policy, with no implicit initialization side effects unless OQ4 explicitly approves them.
  - [x] Extend `GitHubRepositoryCreationRequest`/`Result` and `IGitHubApiClient` only as needed to express provider-internal target intent, canonical identity, equivalent-existing evidence, known failure, retry evidence, and unknown outcome without raw provider DTO leakage.
  - [x] Reconcile `already exists` with a read-only canonical-identity check. Return equivalent existing only with operation/binding-intent proof; otherwise return a safe repository conflict.
  - [x] Distinguish cancellation before dispatch from timeout/cancellation/disconnect after possible dispatch. Do not wrap a non-cancellable high-level Octokit call as though upstream cancellation were guaranteed, and never blindly retry ambiguous creation.
  - [x] Preserve the provider-neutral result categories consumed by `RepositoryProvisioningProcessManager`; do not wire its missing runtime trigger or final aggregate transition in this story.

- [x] Implement real GitHub binding, canonical identity, alias, and branch/ref validation. (AC: 4, 5, 6, 8, 11, 12)
  - [x] Use repository lookup to obtain canonical immutable identity and safe permission/default-branch evidence. Treat redirects, renames, case variants, and aliases by canonical identity rather than input spelling.
  - [x] Validate the exact selected branch/ref and default-ref policy. Keep branch existence/contents-read capability separate from branch-protection/administration-read capability, and never use matching-prefix results as proof of an exact ref.
  - [x] Return only provider-neutral binding validity, canonical safe fingerprint, capability/policy status, and safe remediation/retry metadata. Conceal missing/private/inaccessible targets consistently.
  - [x] Preserve Story 3.8 as the policy-configuration owner and Story 3.7 as the product binding-workflow owner; do not add an alternate GitHub-specific product port or endpoint.

- [x] Complete canonical failure, replay, reconciliation, and restart-safe evidence behavior. (AC: 7-11)
  - [x] Extend `GitHubFailureMapper`/condition models for the exact concrete-client evidence required to distinguish validation/conflict, credentials, permissions, concealment, branch policy, primary rate limit, secondary rate limit, unavailable, and unknown outcome while retaining existing canonical categories.
  - [x] Preserve bounded retry-after metadata for proven retryable failures. A retry recommendation is never authorization to retry an ambiguous mutation.
  - [x] Ensure replay/conflict/expiry checks occur before target, credential, client, or provider observation and do not reveal prior intent.
  - [x] Ensure provider-neutral operation/reconciliation evidence can survive serialization/restart and contains no Octokit type, credential, raw target, or response payload; leave durable orchestration and terminal status transitions to Story 3.14.
  - [x] Audit all success/failure/result `ToString`, exception, logging, metric, trace, and diagnostic paths with sentinel values for owner, repository, branch/ref, URL, token, and provider body leakage.

- [x] Add focused hermetic tests around both the boundary and the concrete Octokit transport. (AC: 1-14)
  - [x] Extend `GitHubProviderTests` for authorization/evidence/target/credential ordering, denied zero-touch behavior, target-resolution failure, credential disposal, canonical result mapping, idempotency, alias/duplicate behavior, safe evidence, and unknown-outcome no-retry behavior.
  - [x] Add `OctokitGitHubApiClientTests` using a fake Octokit `IConnection`, HTTP transport, or equivalent deterministic seam to prove request method/path/body, product/accept/auth/API-version headers, organization/name construction, success parsing, canonical identity, exact branch/ref/protection behavior, and no real network access.
  - [x] Cover 400, 401, ordinary 403, primary-limit 403/429, secondary-limit 403/429, 404 concealment, 409/422, 5xx, malformed response, cancellation before dispatch, timeout/disconnect after dispatch, equivalent-existing reconciliation, conflicting-existing, and sensitive sentinels.
  - [x] Add restart/round-trip tests for provider-neutral operation/reconciliation evidence and prove no second mutation occurs after equivalent replay or ambiguous outcome.
  - [x] Run the narrow GitHub provider/core/worker/contract tests first, then the relevant solution gates. Keep default PR validation offline; document any optional live drift evidence separately.

### Review Findings

Source: `bmad-code-review` 2026-08-25, four layers (blind-hunter, edge-case-hunter, verification-gap, acceptance-auditor) over the exact Story 3.10 change (`fd6ba61` + `95b6b3a` + `19f40f2`, src/tests only). Every item below was re-verified against the working tree before rating; 11 further layer findings were dismissed as false at HEAD or non-issues.

- [x] [Review][Decision] Canonical GitHub repository identity is computed and then discarded — `GitHubRepositoryCreationResult.CanonicalRepositoryId` / `GitHubRepositoryBindingResult.CanonicalRepositoryId` are populated by `OctokitGitHubApiClient` (`:89`, `:169`, `:751`) and read by nothing in `src/`. `GitHubProvider.cs:322` and `:483` map success through `ProviderRepositoryCreationResult.Success(request, equivalentExisting, safeTargetFingerprint)`, which has no canonical-identity parameter, so the observed provider identity never crosses the provider boundary. Nothing downstream can persist it, and therefore nothing can ever populate a future `ExpectedCanonicalRepositoryId` — the canonical-identity equivalence path that AC3/AC4/AC5/AC10 rest on is unreachable end-to-end. Widening the two provider-neutral result records was declared out of scope in the Dev Agent Record; Story 3.14 owns persistence. Decision: widen the records here, or record the gap as an explicit 3.14 prerequisite. **RESOLVED 2026-08-25 (Jerome): widen the records now.** `ProviderRepositoryCreationResult` and `ProviderRepositoryBindingResult` gained `CanonicalRepositoryId` (plus `PriorSafeOutcomeFingerprint` / `PriorOperationReference` / `PriorReconciliationReference` for replay evidence); `GitHubProvider` propagates the observed identity through `SafeCanonicalRepositoryId`, which admits only a bounded numeric token.
- [x] [Review][Decision] AC7's `idempotency_key_expired` is unreachable in production — `RepositoryBindingService.cs:190-195` hard-codes `ProviderIdempotencyDisposition.Fresh` with no injection seam at all, and `RepositoryProvisioningProcessManager.cs:82-85` falls back to `Fresh` when the context admission is null. The gate is proven only by boundary unit tests. DW-295 records the worker fail-open; the binding service having no seam whatever is not recorded anywhere. Decision: does AC7 count as closed at the provider boundary (current claim), or does closure require a reachable non-`Fresh` path? **RESOLVED 2026-08-25 (Jerome): closed at the boundary; extend DW-295.** The adapter enforces the admission correctly and Story 12.6 owns producing a real one. DW-295 now names `RepositoryBindingService`'s missing seam, which it previously omitted.
- [x] [Review][Decision] Four submodule pointers were bumped inside the story commit — `git show fd6ba61 -- references/` advances `Hexalith.Builds` `9ec0a03→a3d5608`, `Hexalith.EventStore` `91327eb→539dca2`, `Hexalith.FrontComposer` `600f4c7→c585073`, `Hexalith.Memories` `e6164c8→6779f7c`. None appears in the story File List. Dev Notes "Do Not Touch" forbids dependency updates, and `Hexalith.Builds` carries the central package pins that AC12 requires to hold Octokit at `14.0.0`. Decision: accept and document, or revert and re-land separately. **RESOLVED 2026-08-25 (Jerome): accept and document.** Recorded as a Do Not Touch deviation below. AC12 verified to still hold: `references/Hexalith.Builds/Props/Directory.Packages.props:262` pins `Octokit` at `14.0.0` at the current submodule revision.
- [x] [Review][Decision] Creation fingerprint changed under an unchanged version label — `GitHubSafeTargetFingerprint.cs:363` folds `request.RepositoryProfileRef` into the creation fingerprint while `target_fingerprint_version` stays `"github-target-v1"` (`:55`, `:103`, `:151`, `:318`) and `EvidenceVersion` stays `"github-target-evidence-v1"` (`:283`). Every previously computed creation fingerprint changes value under the same label. Blast radius is currently nil — `SafeTargetFingerprint` is carried on the result records but read by no worker, aggregate, or emitted event — so this is only a hazard once anything durable consumes it. Decision: bump the version label now, or record explicitly that no fingerprint is durable yet. **RESOLVED 2026-08-25 (Jerome): record that no fingerprint is durable yet.** Documented in `docs/contract/provider-compatibility-catalog.md`, including the rule that whoever first persists a fingerprint owes a version-label bump.
- [x] [Review][Decision] Repository creation is organization-only and user-owned targets cannot be expressed — `OctokitGitHubApiClient.CreateRepositoryAsync` always calls `_client.Repository.Create(owner, repository)`, pinned to `/orgs/{owner}/repos` by `CreateRepositorySendsPinnedHermeticRequestAndReturnsCanonicalIdentity`. `ProviderRepositoryResolvedTarget` carries no owner-kind discriminator, so a user-account target 404s and is mapped to `NotFoundOrHidden` ("hidden or missing") rather than an actionable configuration failure. Decision: is user-owned creation in scope for Epic 3, or is org-only an accepted, documented constraint? **RESOLVED 2026-08-25 (Jerome): accepted constraint, documented.** Pinned in the catalog as an owner-kind constraint under OQ4, so the concealed-or-missing observation is a known consequence rather than a silent gap.

- [x] [Review][Patch] `EquivalentReplay` collapses every prior disposition into success, erasing unknown and known-failure outcomes [src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs:575-611]
- [x] [Review][Patch] Admission well-formedness diverges from the Story 3.11 sibling — DW-299 drift already realized, not hypothetical [src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs:540-552]
- [x] [Review][Patch] The create-request body assertion never pins `visibility`/`private`, the most security-relevant field of the call [tests/Hexalith.Folders.Tests/Providers/GitHub/OctokitGitHubApiClientTests.cs:36-39]
- [x] [Review][Patch] The canonical-ID *mismatch* branch has no test; both fixtures set expected and observed to `101`, making the comparison a tautology [tests/Hexalith.Folders.Tests/Providers/GitHub/OctokitGitHubApiClientTests.cs:43-69, 266-290]
- [x] [Review][Patch] Resolver-supplied `ReasonCode`, `RetryAfter`, and `FailureCategory` reach the public result with no allow-list, no bound, and no `Enum.IsDefined` [src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs:250-255]
- [x] [Review][Patch] No tenant, reserved-tenant, or tenant-mismatch validation at the repository boundary, though AC1 names reserved-tenant explicitly [src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs:613-690]
- [x] [Review][Patch] The worker maps pre-dispatch `OperationCanceledException` to `UnknownProviderOutcome`, contradicting the adapter's `CancellationBeforeDispatch` and manufacturing a reconciliation requirement where no mutation was sent [src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningProcessManager.cs:94-99]
- [x] [Review][Patch] `IsBoundedValue` permits `/`, `\`, `..`, and `%` in `Owner`, `RepositoryName`, and `SelectedRef`, which are interpolated unescaped into Octokit URL paths [src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryResolvedTarget.cs:36-40]
- [x] [Review][Patch] `RateLimitExceededException` derives from `ForbiddenException`, so a rate limit during `GetBranchProtection` is reported as permanent `AdministrationPermissionInsufficient` and the retry-after is lost [src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs:240-245]
- [x] [Review][Patch] Rate-limit evidence handling: header lookup is case-sensitive, `Retry-After` parses delta-seconds only, and `X-RateLimit-Reset` is ignored as a primary-limit backoff signal [src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs:IsSecondaryRateLimit, RetryAfter]
- [x] [Review][Patch] `ReconcileExistingRepositoryAsync` takes no `CancellationToken`, so post-conflict reconciliation cannot be interrupted [src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs:~700]
- [x] [Review][Patch] `RepositoryProfileRef` forwarding is unasserted at the process-manager hop and the record parameter defaults to `""`, so deleting the argument compiles and leaves the suite green [src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningProcessManager.cs:85]
- [x] [Review][Patch] Binding never compares the observed repository's visibility against `ProviderRepositoryResolvedTarget.Visibility`; the fixture always emits `"private": true` so it would not surface [src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs:160-200]
- [x] [Review][Patch] The created repository is never re-verified against `DefaultBranch`/`SelectedRef`; with `AutoInit = false` the repo has no branch, and that asymmetry is recorded nowhere [src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs:74-90]
- [x] [Review][Patch] A throwing target resolver maps to retryable `ProviderUnavailable`, so a deterministic resolver bug retries forever; no test drives the throwing path [src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs:240-249]
- [x] [Review][Patch] AC9's Octokit cancellation limitation is never documented despite the checked subtask — the catalog nowhere states that `Repository.Create`, `Repository.Get`, and `Branch.Get` accept no `CancellationToken` [docs/contract/provider-compatibility-catalog.md:18]
- [x] [Review][Patch] `ShouldNotBeNullForProvider` throws `InvalidOperationException` out of `CreateRepositoryAsync`, breaking the map-never-throw contract when a resolver returns success with a null target [src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs:260]
- [x] [Review][Patch] The visibility `switch`'s `_ => throw new ArgumentOutOfRangeException` sits outside the `try`, so an undefined enum escapes unmapped [src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs:77-83]
- [x] [Review][Patch] `CredentialIsDisposed` is a vacuous proxy — it returns `true` whenever `Credential` is null, so the disposal assertion can pass without any disposal occurring [tests/Hexalith.Folders.Tests/Providers/GitHub/RecordingGitHubCredentialResolver.cs:20]
- [x] [Review][Patch] The catalog gate's negative assertion does not deliver what its name promises — `ShouldNotContain("OQ4 status: approved")` is satisfied by any rewording, and thirteen raw case-sensitive `ShouldContain` prose assertions break on reflow [tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubDependencyGuardTests.cs]

- [x] [Review][Defer] Forgejo silently ignores the now-required provider idempotency admission [src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs] — deferred, pre-existing (DW-294, Story 3.12 owns)
- [x] [Review][Defer] The repository provisioning admission seam fails open and is never checked against the requesting intent [src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningProcessManager.cs:79-84] — deferred, pre-existing (DW-295, Story 12.6 owns)
- [x] [Review][Defer] `IsMalformedJsonException` cites a nonexistent `Octokit.SerializationException`, keeps a type-name substring heuristic, and ships untested [src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs:907] — deferred, Story 3.11 slice (DW-300)
- [x] [Review][Defer] `services.AddLogging()` in the guard test turns a real composition signal green by editing the test [tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubDependencyGuardTests.cs] — deferred, Story 3.11 slice (DW-301)
- [x] [Review][Defer] An archived or disabled repository binds successfully; every later write then fails [src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs:160-200] — deferred, not named by AC4 (DW-302)
- [x] [Review][Defer] No bounded per-request deadline — `SetRequestTimeout` is delegated but never called [src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClientFactory.cs] — deferred, Octokit default applies (DW-303)
- [x] [Review][Defer] Sibling digits-only SHA constants carry the same `ToUpperInvariant()` vacuity hazard that DW-298 fixed once [tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.cs] — deferred, Story 3.11 slice (DW-304)


## Dev Notes

### Source Context and Scope

- Epic 3's product outcome is provider configuration/readiness, repository-backed folder creation or binding, branch/ref policy, and safe capability evidence. PRD FR15 gives tenant administrators ownership of provider binding, credential reference, naming/default-ref, and capability policy. FR18-FR20 require authorized create/bind/ref behavior after readiness, access, duplicate/alias, and policy checks; FR21-FR23 require safe metadata and explicit provider differences/evidence. FR41-FR42 apply replay/conflict/expiry behavior to every mutation. [Source: `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md#Epic 3: Provider Readiness And Repository Binding`; `_bmad-output/initiative-folders/prd-folders/prd-folders.md#Provider Readiness and Repository Binding`; `_bmad-output/initiative-folders/prd-folders/prd-folders.md#Functional Requirements`]
- The approved structural correction narrows historical Story 3.3 to GitHub discovery/readiness and assigns GitHub creation/binding/ref behavior to 3.10, GitHub file/commit/status behavior to 3.11, Forgejo equivalents to 3.12/3.13, and terminal asynchronous completion to 3.14. Its mutation-story matrix requires real-path success, denial, equivalent/conflicting replay, known failure, unknown/reconciliation, restart state, terminal/retryability, metadata-only audit, and sensitive-data exclusion. [Source: `_bmad-output/initiative-folders/sprint-change-proposal-2026-07-14-implementation-readiness-structural-correction/sprint-change-proposal-2026-07-14-implementation-readiness-structural-correction.md#5.11 Epic 3 — provider execution and asynchronous creation completion`; `_bmad-output/initiative-folders/sprint-change-proposal-2026-07-14-implementation-readiness-structural-correction/sprint-change-proposal-2026-07-14-implementation-readiness-structural-correction.md#Acceptance requirements for mutation stories`]
- The 2026-07-15 proposal amends that correction with duplicate/alias binding behavior and tenant-admin policy authority. Its reconciliation report treats OQ1-OQ4 as bounded release blockers rather than a blanket work-start prohibition. OQ4 therefore constrains acceptance/provider-ready claims while implementation may proceed against explicitly pinned assumptions. [Source: `_bmad-output/initiative-folders/sprint-change-proposal-2026-07-15/sprint-change-proposal-2026-07-15.md#4.2 Provider Configuration, Binding, and Readiness — Approved`; `_bmad-output/initiative-folders/reconcile-implementation-readiness-report-2026-07-15.md`]

### Current Implementation State

- `GitHubProvider` already enforces the canonical provider boundary, credential lease, safe target fingerprinting, and failure wrapping around `IGitHubApiClient`. Preserve that architecture rather than bypassing it with direct Octokit use in aggregates, workers, or endpoints.
- `OctokitGitHubApiClient.GetReadinessAsync`, `CreateRepositoryAsync`, and `ValidateRepositoryBindingAsync` currently throw `NotImplementedException`; the constructor also fails to retain the supplied `GitHubClient`. Story 3.10 implements create and bind/ref only. Readiness remains the narrowed Story 3.3 responsibility and must not be silently absorbed.
- `ProviderRepositoryCreationRequest` and `GitHubRepositoryCreationRequest` do not carry an authorized organization, repository name, visibility, default branch, or resolved ref policy. `ProviderRepositoryBindingRequest` carries `ExternalRepositoryRef` and `BranchRefPolicyRef`, but both are opaque references. This is a required modeling fix: do not reinterpret those identifiers or smuggle raw names through `ProviderTargetEvidence`.
- `ConfigureProviderBindingService` currently records `OrganizationProviderBindingPolicy.Empty` for both naming and branch policy. The implementation must establish an authoritative configured-policy source or explicitly record the upstream prerequisite; it must not invent target values in the adapter.
- `GitHubSafeTargetFingerprint` intentionally rejects owner/repository/branch/ref labels, URLs, and similar raw target data. Keep this invariant. Fingerprints should derive from canonical safe identifiers/evidence, not from a reversible concatenation of GitHub names.
- `OctokitGitHubApiClientFactory` currently applies product and credentials but does not apply the `GitHubProviderConstants.RestApiVersion` header. Story 3.10 closes that gap for the calls it owns.
- `RepositoryProvisioningProcessManager` already calls `IGitProvider.CreateRepositoryAsync` and maps provider-neutral success/failure/unknown results, but its runtime trigger is missing. Do not wire the trigger or claim a terminal folder binding in this provider story; those are Story 3.14.
- Normal creation/binding flows require current readiness, while the production Octokit readiness method is still a Story 3.3 stub. Story 3.10 cannot claim an end-to-end production-path success until that prerequisite is corrected; keep the ownership gap visible rather than weakening or bypassing the gate.
- There are boundary tests using recording GitHub clients, but no concrete `OctokitGitHubApiClient` transport tests. Fake-only boundary evidence cannot prove request construction, headers, response/error classification, or mutation ambiguity in the production adapter.

### Required Architecture Patterns

- Keep provider adapters behind the single provider-neutral `IGitProvider` port. GitHub and Forgejo are separate adapters, not base-URL substitutions. Octokit stays confined to `src/Hexalith.Folders/Providers/GitHub/` and provider tests.
- Preserve authorization-before-observation and metadata-only diagnostics. Never place secrets, credential values, raw references, raw owner/repository/ref labels, endpoint URLs, response bodies, file content, diffs, or provider exceptions in events, results, logs, traces, metrics, audit, diagnostics, snapshots, or test output.
- Keep provider failures in the known-versus-unknown taxonomy. A timeout, disconnect, or cancellation after mutation dispatch is an ambiguous outcome unless reconciliation proves state; no blind retry is allowed.
- Use one public type per file, file-scoped namespaces, nullable-aware C#, ordinal/invariant comparisons, deterministic mappings, async APIs with `CancellationToken`, and centralized package versions. Do not add package versions directly to project files.
- Keep public contracts behavior-free and provider-neutral. Public changes start in the OpenAPI Contract Spine and flow through the repository generation/parity process.
- Keep PR tests hermetic. Provider contract tests may use an in-memory/fake transport; live provider drift belongs in separately gated workflows and must not require secrets for the default gate.

### Library and API Intelligence

- The repository currently pins .NET `net10.0`, SDK `10.0.302`, and Octokit `14.0.0`; repository configuration is authoritative over stale version notes in earlier story files. [Source: `Directory.Build.props`; `global.json`; `references/Hexalith.Builds/Props/Directory.Packages.props`]
- Octokit 14 exposes organization repository creation via `IRepositoriesClient.Create(string organizationLogin, NewRepository)`, repository lookup via `IRepositoriesClient.Get(string owner, string name)`, and exact branch lookup via `IRepositoryBranchesClient.Get(string owner, string name, string branch)`. `Repository` exposes canonical `Id`, `DefaultBranch`, and permission evidence; `Branch` exposes name, commit, and protection posture. Use `dotnet-inspect` again while implementing if a less common overload or exact return type is needed.
- Those high-level Octokit repository/branch methods do not accept `CancellationToken`. Code must not claim cancellation of an already dispatched request; use the lower-level `IConnection`/transport only when necessary and map ambiguous post-dispatch outcomes safely.
- GitHub repository creation requires a name and supports organization-scoped creation. `auto_init` defaults false; leave it false unless the accepted compatibility profile says otherwise. Exact branch/ref checks should use exact lookup semantics rather than matching-ref prefix semantics. [Source: https://docs.github.com/en/rest/repos/repos?apiVersion=2022-11-28; https://docs.github.com/en/rest/git/refs?apiVersion=2022-11-28]
- GitHub currently supports REST `2022-11-28` and `2026-03-10`; the existing `2022-11-28` pin remains supported until 2028-03-10. Explicitly send the version header and treat any upgrade as compatibility work because the newer profile contains breaking changes. [Source: https://docs.github.com/en/rest/about-the-rest-api/api-versions?apiVersion=2026-03-10; https://github.blog/changelog/2026-03-12-rest-api-version-2026-03-10-is-now-available/]
- Fine-grained token permissions differ by operation: repository creation requires administration write, repository metadata lookup requires metadata read, branch/ref lookup requires contents read, and branch-protection inspection requires administration read. Primary and secondary rate limits can use 403 or 429 and different retry evidence. Pin and test these distinctions in the compatibility catalog. [Source: https://docs.github.com/en/rest/repos/repos?apiVersion=2026-03-10; https://docs.github.com/en/rest/branches/branches?apiVersion=2026-03-10; https://docs.github.com/en/rest/branches/branch-protection?apiVersion=2026-03-10; https://docs.github.com/en/rest/using-the-rest-api/rate-limits-for-the-rest-api]

### Previous Story and Git Intelligence

- Story 3.3 established `IGitProvider`, the internal `IGitHubApiClient` seam, credential leases, canonical failure mapping, Octokit confinement, and safe fingerprints. Its review deliberately kept missing live methods loud. Reuse those seams and do not treat the old `done` label as production evidence.
- Story 3.6 owns the authorized asynchronous creation request. It currently appends `RepositoryBindingRequested`; provider exceptions become metadata-only unknown outcomes and must not be retried automatically.
- Story 3.7 owns the product flow for an authorized existing-repository binding. Its review fixed the provider seam so the opaque external target reaches the provider after authorization; 3.10 must now resolve that reference securely and validate the real provider target.
- Story 3.8 owns safe branch/ref policy configuration/read models. Its policy reference is an opaque token, not a branch name, and its review separated branch/ref readiness from repository-creation capability.
- Story 3.9 owns deterministic metadata-only support evidence and must never probe a live provider while serving a read. Do not introduce provider calls into that endpoint or projection.
- Relevant implementation history is `a357545` (Story 3.3 GitHub adapter), `2d17011` (Story 3.6 creation process), `3956209` (Story 3.7 binding workflow), and `ea60698` (Story 3.8 branch/ref policy). The latest workspace commit at story creation is `5edccc3`; recent commits do not implement the live GitHub create/bind path.

### Likely Files to Update

- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryCreationRequest.cs`
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryBindingRequest.cs`
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryCreationResult.cs`
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryBindingResult.cs`
- `src/Hexalith.Folders/Providers/Abstractions/*ProviderRepositoryTarget*.cs` (new focused resolver/models as required)
- `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubRepositoryCreationRequest.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubRepositoryCreationResult.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubRepositoryBindingRequest.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubRepositoryBindingResult.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubApiClientRequest.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubApiFailureCondition.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubFailureMapper.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubSafeTargetFingerprint.cs`
- `src/Hexalith.Folders/Providers/GitHub/IGitHubApiClient.cs`
- `src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs`
- `src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClientFactory.cs`
- `src/Hexalith.Folders/Aggregates/Organization/ConfigureProviderBindingService.cs` and adjacent binding-policy models only if they become the authoritative target/policy source
- `src/Hexalith.Folders/Aggregates/Folder/RepositoryBackedFolderCreationService.cs`
- `src/Hexalith.Folders/Aggregates/Folder/RepositoryBindingService.cs`
- `src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningContext.cs` only for safe provider-neutral handoff evidence
- `src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningProcessManager.cs` only for safe provider-neutral handoff evidence, not runtime trigger wiring
- `src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs` only if a resolver registration is needed
- `tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.cs`
- `tests/Hexalith.Folders.Tests/Providers/GitHub/OctokitGitHubApiClientTests.cs` (new)
- `tests/Hexalith.Folders.Workers.Tests/RepositoryProvisioningProcessManagerTests.cs`
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryBindingRequest.cs`
- `src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningContext.cs`
- `src/Hexalith.Folders/Aggregates/Folder/RepositoryBindingService.cs`
- `tests/Hexalith.Folders.Tests/Providers/Forgejo/ForgejoProviderTests.cs`
- `tests/Hexalith.Folders.Tests/Providers/GitHub/OctokitGitHubApiClientTests.cs`
- `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md`
- `src/Hexalith.Folders.Testing/Providers/RecordingProviderCapabilityResolver.cs`
- `tests/Hexalith.Folders.Tests/Aggregates/Folder/FolderRepositoryBindingGateTests.cs`
- `_bmad-output/initiative-folders/deferred-work.md`
- `src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs`
- `tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubDependencyGuardTests.cs` only for provider-neutral handoff/restart evidence, not runtime trigger wiring
- `docs/contract/provider-compatibility-catalog.md` (currently absent; human acceptance remains required)
- `docs/operations/provider-integration-and-testing.md` to replace any live-support claim that is not backed by the completed production path
- Contract Spine/generated/parity/inventory artifacts only if Task 0 proves a public contract gap.

### Do Not Touch

- Do not implement or absorb `OctokitGitHubApiClient.GetReadinessAsync`; narrowed Story 3.3 owns live GitHub discovery/readiness closure.
- Do not implement file reads/writes/deletes, commits, commit status, content SHA behavior, or their GitHub failure matrix; Story 3.11 owns them.
- Do not implement Forgejo create/bind/ref or file/commit behavior; Stories 3.12 and 3.13 own them.
- Do not wire the provisioning worker subscription, invent automatic reconciliation scheduling, publish final folder-binding completion, or claim the end-to-end asynchronous workflow is complete; Story 3.14 owns those behaviors.
- Do not change Story 3.8's policy ownership, make scoped platform engineers policy administrators, or expose a GitHub-specific public endpoint/port.
- Do not initialize nested submodules, use recursive submodule operations, update dependencies, or modify unrelated user work.

### Testing

- Use xUnit v3 and Shouldly. Prefer explicit recording fakes and deterministic fake transport over broad mocks. Current shared pins are authoritative.
- Separate boundary tests (`GitHubProvider`) from concrete transport tests (`OctokitGitHubApiClient`) so authorization/credentials/evidence ordering and wire behavior both have proof.
- Hermetic request tests must assert method, path, headers, body defaults, exact owner/name/ref routing, response normalization, error/rate-limit mapping, and absence of a second mutation.
- Add sentinel scans across results, provider evidence, exceptions, logs/test sink, audit, metrics/traces where observable, and serialized restart evidence. Include realistic token, owner, repository, URL, branch/ref, and provider-body sentinels.
- Run focused tests for GitHub provider and provisioning handoff first. If public/provider-neutral models change, also run contract/parity/architecture guards and worker tests. Run `git diff --check` and the narrow build before broader solution checks.

### Project Structure Notes

- The implementation belongs in `src/Hexalith.Folders/Providers/Abstractions/` and `src/Hexalith.Folders/Providers/GitHub/`; product orchestration remains in aggregate/worker code that consumes the provider-neutral port.
- The secure target resolver is a new internal seam required by the mismatch between opaque public references and GitHub's raw owner/name/ref API. Keep it provider-neutral where policy resolution is shared, then translate to GitHub-private DTOs inside the adapter.
- No UI change is expected. UX evidence remains metadata-only, non-enumerating, and explicit about unknown/stale/unavailable states.
- At story creation time the tracked worktree was clean; this story file and sprint-status transition are the only intended changes.

### References

- `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md#Epic 3: Provider Readiness And Repository Binding`
- `_bmad-output/initiative-folders/prd-folders/prd-folders.md#Provider Readiness and Repository Binding`
- `_bmad-output/initiative-folders/prd-folders/prd-folders.md#Security and Tenant Isolation`
- `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md#Authentication & Security`
- `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md#Implementation Patterns & Consistency Rules`
- `_bmad-output/initiative-folders/sprint-change-proposal-2026-07-14-implementation-readiness-structural-correction/sprint-change-proposal-2026-07-14-implementation-readiness-structural-correction.md#5.11 Epic 3 — provider execution and asynchronous creation completion`
- `_bmad-output/initiative-folders/sprint-change-proposal-2026-07-15/sprint-change-proposal-2026-07-15.md#4.2 Provider Configuration, Binding, and Readiness — Approved`
- `_bmad-output/initiative-folders/reconcile-implementation-readiness-report-2026-07-15.md`
- `_bmad-output/project-context.md#Critical Don't-Miss Rules`
- `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-3-github-capability-discovery-and-safe-readiness-plan.md`
- `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-6-request-asynchronous-creation-of-a-repository-backed-folder-plan.md`
- `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-7-bind-an-existing-repository-to-a-folder-plan.md`
- `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-8-define-branch-and-ref-policy-plan.md`
- `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-9-inspect-tenant-and-per-provider-readiness-evidence-plan.md`
- `src/Hexalith.Folders/Providers/Abstractions/IGitProvider.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs`
- `src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs`
- `src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClientFactory.cs`
- `src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningProcessManager.cs`
- `tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.cs`
- `tests/Hexalith.Folders.Workers.Tests/RepositoryProvisioningProcessManagerTests.cs`
- `references/Hexalith.Builds/Props/Directory.Packages.props`
- https://docs.github.com/en/rest/repos/repos?apiVersion=2022-11-28
- https://docs.github.com/en/rest/git/refs?apiVersion=2022-11-28
- https://docs.github.com/en/rest/about-the-rest-api/api-versions?apiVersion=2026-03-10
- https://docs.github.com/en/rest/using-the-rest-api/rate-limits-for-the-rest-api
- https://github.com/octokit/octokit.net/releases

## Change Log

| Date | Change | Author |
|---|---|---|
| 2026-07-19 | Created Story 3.10 with the approved GitHub provisioning/binding/ref split, secure target-resolution boundary, duplicate/alias equivalence, unknown-outcome safety, OQ4 acceptance gate, and hermetic concrete-transport verification plan. | Codex |
| 2026-07-19 | Implemented the GitHub create/bind transport slice, secure target resolver seam, compatibility catalog, canonical failure/reconciliation behavior, and hermetic boundary/transport/restart tests. Kept the story in progress because OQ8 expired-key authority and two pre-existing contract traceability failures prevent the completion gates from passing. | Codex |
| 2026-08-25 | Code review (`bmad-code-review`, four layers). Applied 24 patches: the equivalent-replay gate now returns the exact prior terminal outcome instead of collapsing every disposition to success; replay-evidence rules were aligned with the Story 3.11 gate so one durable admission satisfies both (DW-299 drift closed on this side); canonical repository identity now crosses the provider boundary; untrusted resolver reason/category/retry-after are allow-listed before reaching a public result; reserved-tenant denial added; pre-dispatch cancellation no longer manufactures a reconciliation requirement; owner/repository/ref grammar hardened against path injection; rate limits during branch-protection inspection are no longer reported as permission failures; and the create-visibility, canonical-identity-mismatch, and profile-ref forwarding paths gained the tests that were missing. | Claude Opus 5 |
| 2026-08-25 | Closed AC7 by adopting the Story 3.11 caller-supplied `ProviderIdempotencyAdmission` seam for repository creation and binding: replay, conflict, and expiry are now rejected before target, credential, client, or GitHub access. Repaired the pre-existing `CS8122` that made `Hexalith.Folders.Tests` unbuildable. Both prior HALT blockers are resolved — the contract gate is green at 284/284. | Claude Opus 5 |

## Dev Agent Record

### Implementation Plan

- Reconcile the split-story authority, Contract Spine impact, Octokit/API pins, readiness ownership, and OQ4 limits before touching runtime code.
- Add a fail-closed, post-authorization resolver seam that converts opaque repository/policy references into a short-lived provider target without adding raw locators to public or durable models.
- Implement organization repository creation and existing-repository reconciliation through the retained Octokit client, with canonical identity proof and no blind retry after ambiguous dispatch.
- Implement canonical binding, exact default/selected branch, permissions, branch protection, alias/duplicate, concealment, and unsupported-ref behavior through read-only Octokit calls.
- Extend canonical failure mapping, bounded retry evidence, restart-safe results, leakage guards, and deterministic fake-transport coverage before broader repository validation.

### Agent Model Used

GPT-5 Codex

### Debug Log References

- 2026-07-19: Resolved `bmad-create-story` customization; no activation prepend/append or completion steps were configured. Loaded `_bmad/bmm/config.yaml`, sprint status, all discovered planning inputs, project context, repository baseline, relevant tracked configuration, prior Epic 3 stories, current provider/worker source and tests, and Git history.
- 2026-07-19: Canonical `epics.md` has no Story 3.10 rows. Used the approved 2026-07-14 structural correction as amended by the 2026-07-15 authority reconciliation; recorded the missing planning manifest/epics synchronization without treating it as a story-creation blocker.
- 2026-07-19: Parallel requirements, architecture/code, and history/technical analyses were used because the skill requires independent analysis. Findings were reconciled into the acceptance criteria, scope boundaries, task plan, regression traps, and file guidance.
- 2026-07-19: `dotnet-inspect` verified the locally pinned Octokit 14 repository/branch APIs and the absence of high-level cancellation-token overloads. Official GitHub REST sources were checked for the current supported API profiles, creation defaults, permissions, ref behavior, and rate-limit evidence.
- 2026-07-19: Identified the critical model mismatch: creation lacks a GitHub target, while existing repository/policy references are deliberately opaque and `ProviderTargetEvidence` forbids raw target labels. Added a post-authorization, memory-only target/policy resolver as an explicit prerequisite.
- 2026-07-19: The provider compatibility catalog required by OQ4 is absent. Story 3.10 may implement against pinned assumptions but cannot self-approve OQ4 or claim full GitHub provider readiness.
- 2026-07-19: Red/green implementation added the internal authorized-target resolver seam, fail-closed production registration, repository-profile handoff, explicit REST-version header transport, real Octokit create/bind calls, canonical repository identity checks, exact branch/protection validation, rate-limit distinction, bounded retry evidence, and ambiguous-mutation classification.
- 2026-07-19: Concrete fake-transport tests cover request method/path/body/product/accept/auth/version headers, no implicit initialization, equivalent/conflicting existing repositories, canonical aliases, branch/default/protection/permission behavior, 400/401/ordinary 403/404/409/422/429/5xx responses, primary and secondary 403/429 limits, malformed responses, cancellation before dispatch, timeout/disconnect after dispatch, and sentinel exclusion.
- 2026-07-19: Leakage review found the synthesized record `ToString()` exposed raw resolved target values. A failing sentinel test reproduced it; `ProviderRepositoryResolvedTarget.ToString()` is now opaque and the test passes.
- 2026-07-19: Focused GitHub provider/transport tests passed 113/113; full `Hexalith.Folders.Tests` passed 1432/1432; full worker tests passed 80/80; focused provider docs/contract tests passed 20/20; `dotnet build Hexalith.Folders.slnx --no-restore` passed with 0 warnings and 0 errors; `git diff --check` passed.
- 2026-07-19: HALT blocker — AC7 and the replay/expiry subtasks require `idempotency_key_expired` before provider access, but the current authoritative folder ledger exposes only `Missing`, `Found`, and `Unavailable`; no retention tier, expiry timestamp, or consumed-key tombstone exists. OQ8 explicitly owns that unresolved cross-contract/storage decision, so this story cannot safely invent expiry behavior.
- 2026-07-19: HALT blocker — full `Hexalith.Folders.Contracts.Tests` ran 283 tests with 281 passing and two pre-existing traceability failures: `PrdAndEpicsNfrInventoriesAlignOneForOne` expects 70 PRD NFR bullets but finds 73, and `TraceabilityTableHasSeventyRowsMatchingPrdHashes` reports an NFR1 hash mismatch. The failing planning/traceability files are unchanged by this implementation.
- 2026-07-19: `dotnet format Hexalith.Folders.slnx --no-restore --verify-no-changes --verbosity minimal` is not a usable clean gate on the current baseline: it reports extensive pre-existing whitespace/end-of-line/naming diagnostics across root projects and root-declared submodules. Formatting was applied only to the owned changed files; the solution build remains warning-free.
- 2026-07-19: Resume audit at `6dd0b9d` confirmed the OQ8 blocker remains authoritative. The approved 2026-07-15 change fixes expired-key precedence and approves a metadata-only consumed-key tombstone concept, but the PRD still lists OQ8 open until canonical storage/retention evidence and all-mutation tests exist. `IFolderRepository` still exposes only `Missing`, `Found`, and `Unavailable`; adding production expiry now would be an unapproved cross-cutting scope expansion beyond Story 3.10.
- 2026-07-20: Resume audit at `6d392d7` preserved the unrelated dirty HXF-OPS-001 files and advanced `references/Hexalith.EventStore` checkout. Story 12.6 is still `ready-for-dev` with every task unchecked; its Dev Agent Record says execution halted at the OQ8 governance entry gate before production code, so it did not resolve Story 3.10 AC7.
- 2026-07-20: Current focused validation is green: `Hexalith.Folders.Tests` Debug build passed with 0 warnings/errors; `GitHubProviderTests` passed 86/86, `OctokitGitHubApiClientTests` 27/27, and `GitHubDependencyGuardTests` 3/3. `Hexalith.Folders.Workers.Tests` Debug build passed with 0 warnings/errors and `RepositoryProvisioningProcessManagerTests` passed 13/13. `Hexalith.Folders.Contracts.Tests` Debug build passed with 0 warnings/errors; provider docs tests passed 20/20 and provider contract-group tests passed 7/7.
- 2026-07-20: HALT blocker reconfirmed by the full contract assembly: 284 tests ran, 281 passed, and 3 failed. The two prior NFR traceability failures remain (`PrdAndEpicsNfrInventoriesAlignOneForOne`, `TraceabilityTableHasSeventyRowsMatchingPrdHashes`), and `GovernanceCompletenessGateTests.Oq8DesignPackageBindsApprovedDecisionsAndExactDigest` now fails because the canonical OQ8 design decision document does not exist. AC7 expiry/no-provider-touch and the story completion gates cannot be marked complete until Story 12.6 supplies the approved durable admission path and evidence.
- 2026-07-20: Concurrent user-owned OQ8 work appeared after the broad gate ran. The new design document resolves the previously undefined design parameters, but the focused governance test still fails because `docs/exit-criteria/oq8-idempotency-evidence.yaml` is absent. The current EventStore implementation also still removes an expired idempotency record in `IdempotencyChecker.ClassifyAsync`, and `AggregateActor` does not terminate on `IdempotencyCheckOutcome.Expired`, so old-key reuse can still continue toward execution. The implementation/evidence blocker therefore remains even though the design decision is now present.

- 2026-08-25: Resume audit at `4fd2526`. The baseline was RED for a reason unrelated to the recorded blockers: `tests/Hexalith.Folders.Tests/Providers/GitHub/OctokitGitHubApiClientTests.cs:623` carried a `CS8122` (an `is` pattern inside a `ShouldNotContain` expression tree, introduced with the Story 3.11 landing at `a69dd84`), so the entire `Hexalith.Folders.Tests` project failed to compile and no Folders test had run since. Repaired with `!= null`.
- 2026-08-25: The OQ8 blocker is dissolved without Folders owning durable storage. Story 3.11 landed `ProviderIdempotencyAdmission` (`Fresh` / `EquivalentReplay` / `Conflict` / `Expired`) and `GitHubProvider.Mutations.ReplayOrReject`, a caller-supplied admission the adapter merely enforces. Story 3.10 now mirrors it: `ProviderRepositoryCreationRequest` and `ProviderRepositoryBindingRequest` carry the admission, and `GitHubProvider` gates on it after the safe-target fingerprint and strictly before `_targetResolver`, `_credentialResolver`, `_apiClientFactory`, and every GitHub call. Producing the durable decision remains Story 12.6 / EventStore work.
- 2026-08-25: `RepositoryProvisioningContext` gained an optional `IdempotencyAdmission` so Story 12.6 can inject the durable decision; absent one, the process manager forwards `Fresh` with `requested.IdempotencyFingerprint`, preserving today's ledger-based dedup exactly. `RepositoryBindingService` supplies `Fresh` with `validation.IdempotencyFingerprint`.
- 2026-08-25: The second recorded HALT blocker is also gone. `Hexalith.Folders.Contracts.Tests` is now 284/284 green — the `PrdAndEpicsNfrInventoriesAlignOneForOne` and `TraceabilityTableHasSeventyRowsMatchingPrdHashes` rows were repaired upstream at `57ec786`, and the OQ8 governance digest gate was satisfied by Story 12.6 Task 0.
- 2026-08-25: Verification. `dotnet build Hexalith.Folders.slnx` 0 errors / 0 warnings. `Hexalith.Folders.Tests` 1526 passed, 4 failed; `Hexalith.Folders.Workers.Tests` 81/81; `Hexalith.Folders.Contracts.Tests` 284/284; `GitHubProviderTests` 134/134 including all 12 new admission tests; `git diff --check` clean.
- 2026-08-25: The 4 red rows are pre-existing Story 3.11 defects that the compile break had been masking, not regressions. Proven by attribution run: reverting every Story 3.10 change and keeping only the one-line `CS8122` repair reproduces exactly the same 4 failures (1514 passed / 4 failed), and the Story 3.10 work adds 12 tests with zero failures. They are `GitHubDependencyGuardTests.ProviderReadinessCompositionResolvesGitHubAndForgejoExactlyOnce`, `OctokitGitHubApiClientTests.MutationStatusTransportFailuresUseOneReadAndNoMutation(malformed)`, `OctokitGitHubApiClientTests.ExplicitCommitRejectsMalformedCreatedCommitBeforeRefMovement(uppercase-sha)`, and `OctokitGitHubApiClientTests.MutationStatusRejectsEqualOrNonCanonicalExpectedShasWithoutObservation`. They belong to the Story 3.11 slice, whose spec frontmatter reads `in-review` while `sprint-status.yaml:105` still reads `backlog` — that inconsistency needs a human decision. Tracked as DW-298.
### Completion Notes List

- Ultimate context engine analysis completed - comprehensive developer guide created.
- Story 3.10 file created at `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-10-github-repository-provisioning-binding-and-branch-ref-behavi-plan.md`.
- Sprint status updated to mark `3-10-github-repository-provisioning-binding-and-branch-ref-behavior` as `ready-for-dev`.
- Validation checklist applied against the authority chain, complete planning inputs, current implementation, previous story learnings, Git history, locally pinned Octokit surface, official GitHub behavior, scope boundaries, and sensitive-data/retry regression traps.
- The story keeps GitHub provider execution in 3.10, policy configuration in 3.8, file/commit/status in 3.11, Forgejo behavior in 3.12/3.13, and terminal asynchronous completion in 3.14.
- Implemented the concrete Story 3.10 provider slice without absorbing Story 3.3 readiness, Story 3.8 policy ownership, Story 3.11 content operations, or Story 3.14 runtime subscription/final transition.
- Added restart/round-trip evidence proving equivalent-existing and ambiguous outcomes do not trigger a second provider mutation after process-manager reconstruction.
- Created the compatibility catalog as pending human evidence only; production target resolution remains intentionally fail-closed until the authoritative Story 3.8 policy source exists.
- Story completion is intentionally withheld: expired-key behavior cannot be implemented until OQ8 defines and exposes canonical retention/tombstone evidence, and the repository-wide contract regression gate is not green.
- The 2026-07-20 resume revalidated the implemented provider slice successfully but made no runtime changes: OQ8 remains an explicit upstream governance/platform blocker, and the broad contract gate remains red outside this story's authorized scope.
- AC7 is closed at the provider boundary: an expired key returns `idempotency_key_expired`, a conflicting key returns `idempotency_conflict`, and an equivalent replay returns the prior safe outcome — each with zero target, credential, client, and provider calls, proven by recorder call counts rather than result mapping alone.
- Denial still precedes admission: stale authorization evidence returns `authorization_evidence_stale` even when the admission says `Expired`.
- Folders did NOT take ownership of durable idempotency storage, retention, or tombstones. The admission is carried in, exactly as Story 3.11 does. Story 12.6 and the EventStore prerequisite still own producing it.
- Still open and NOT claimed by this story: `OctokitGitHubApiClient.GetReadinessAsync` remains a deliberate Story 3.3 stub, OQ4 acceptance of `docs/contract/provider-compatibility-catalog.md` remains a human gate, and live deployed GitHub evidence remains outstanding for full provider-ready status.
- Four Story 3.11 test failures became visible in `Hexalith.Folders.Tests` for the first time once the `CS8122` was repaired. They were not regressions. Diagnosed and then fixed at the user's explicit request (DW-298, resolved): three were test defects — a `ValidateOnBuild` container missing `AddLogging()`, and two "non-canonical SHA" scenarios whose `CommitSha` constant was digits-only, making `ToUpperInvariant()` a no-op — and one was a real production defect: `IsMalformedJsonException` detected malformed bodies by testing whether the exception type name contains "Json", which Octokit 14's `System.Runtime.Serialization.SerializationException` does not, so garbled provider responses were misclassified as `UnexpectedTransportFailure` instead of `MalformedResponse` on observation paths.
- `Hexalith.Folders.Tests` is now 1535/1535, green for the first time since Story 3.11 landed at `a69dd84`. Those four fixes touch Story 3.11's slice and should be confirmed by its review.
- Reviewed 2026-08-25 by three independent review layers (blind, edge-case, verification-gap). All three independently found the same defect: the new gate mirrored the Story 3.11 switch but not the malformed-admission boundary checks that precede it. Fixed by adding `IsAdmissionWellFormed` / `IsReplayEvidenceWellFormed` to both `ValidateBoundary` overloads, reusing the existing `github_mutation_intent_malformed` and `github_replay_evidence_malformed` reason codes instead of the invented `idempotency_replay_evidence_missing`.
- Review also closed a real verification gap: `RepositoryBindingService` is the only production caller that can reach the new gate today, and nothing asserted the admission it forwards, so a wrong disposition there would have disabled GitHub binding with the suite still green. `RecordingProviderCapabilityResolver` now captures the forwarded request and `FolderRepositoryBindingGateTests` asserts its disposition and intent fingerprint.
- Recorded deviation: on an equivalent replay the result carries the deterministically recomputed safe target fingerprint, not the admission's `PriorSafeOutcomeFingerprint`, and `PriorReconciliationReference` is dropped. `ProviderRepositoryCreationResult` / `ProviderRepositoryBindingResult` have no field for either, unlike their Story 3.11 counterparts. Widening those records was out of scope; the replay evidence is still validated before it is trusted.
- Six review findings were deferred rather than fixed here: DW-294 (Forgejo ignores the admission), DW-295 (worker seam fails open, no intent-fingerprint check), DW-296 (idempotency conflict maps to repository conflict at the API boundary), DW-297 (replay indistinguishable in the event stream), DW-298 (the four unmasked Story 3.11 reds), DW-299 (four near-identical gates can drift).

### File List

- `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-10-github-repository-provisioning-binding-and-branch-ref-behavi-plan.md`
- `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml`
- `docs/contract/provider-compatibility-catalog.md`
- `docs/operations/provider-integration-and-testing.md`
- `src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningProcessManager.cs`
- `src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs`
- `src/Hexalith.Folders/Providers/Abstractions/IProviderRepositoryTargetResolver.cs`
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryBindingTargetResolutionRequest.cs`
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryCreationRequest.cs`
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryCreationTargetResolutionRequest.cs`
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryRefKind.cs`
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryResolvedTarget.cs`
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryTargetResolutionResult.cs`
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryVisibility.cs`
- `src/Hexalith.Folders/Providers/Abstractions/UnconfiguredProviderRepositoryTargetResolver.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubApiFailureCondition.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubApiVersionHttpClient.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubFailureMapper.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubRepositoryBindingRequest.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubRepositoryBindingResult.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubRepositoryCreationRequest.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubRepositoryCreationResult.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubSafeTargetFingerprint.cs`
- `src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs`
- `src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClientFactory.cs`
- `tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubDependencyGuardTests.cs`
- `tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.cs`
- `tests/Hexalith.Folders.Tests/Providers/GitHub/OctokitGitHubApiClientTests.cs`
- `tests/Hexalith.Folders.Tests/Providers/GitHub/RecordedGitHubHttpRequest.cs`
- `tests/Hexalith.Folders.Tests/Providers/GitHub/RecordingGitHubCredentialResolver.cs`
- `tests/Hexalith.Folders.Tests/Providers/GitHub/RecordingGitHubHttpMessageHandler.cs`
- `tests/Hexalith.Folders.Tests/Providers/GitHub/RecordingProviderRepositoryTargetResolver.cs`
- `tests/Hexalith.Folders.Workers.Tests/RepositoryProvisioningProcessManagerTests.cs`
- `src/Hexalith.Folders/Aggregates/Folder/RepositoryBindingService.cs`
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryBindingRequest.cs`
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryBindingResult.cs`
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryCreationResult.cs`
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryResolvedTarget.cs`
- `src/Hexalith.Folders/Providers/GitHub/GitHubFailureMapper.cs`
- `src/Hexalith.Folders.Testing/Providers/RecordingProviderCapabilityResolver.cs`
- `src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningContext.cs`
- `tests/Hexalith.Folders.Tests/Aggregates/Folder/FolderRepositoryBindingGateTests.cs`
- `tests/Hexalith.Folders.Tests/Providers/Forgejo/ForgejoProviderTests.cs`
- `tests/Hexalith.Folders.Tests/Providers/GitHub/ThrowingProviderRepositoryTargetResolver.cs`
- `references/Hexalith.Builds`, `references/Hexalith.EventStore`, `references/Hexalith.FrontComposer`, `references/Hexalith.Memories` (submodule pointers advanced in `fd6ba61` - see the recorded deviation below)

### Recorded Deviations

- **Do Not Touch / dependency updates.** Commit `fd6ba61` advanced four submodule pointers (`Hexalith.Builds` `9ec0a03`->`a3d5608`, `Hexalith.EventStore` `91327eb`->`539dca2`, `Hexalith.FrontComposer` `600f4c7`->`c585073`, `Hexalith.Memories` `e6164c8`->`6779f7c`) inside a feature commit, against the Dev Notes rule forbidding dependency updates. Accepted rather than reverted on 2026-08-25 because roughly 45 commits of later work sit on top of them. AC12 re-verified at the current revision: `references/Hexalith.Builds/Props/Directory.Packages.props:262` still pins `Octokit` at `14.0.0`.
- **Do Not Touch / Story 3.11 failure matrix.** Commit `19f40f2` changed `OctokitGitHubApiClient.IsMalformedJsonException`, a Story 3.11 classification path, at the user's explicit request (DW-298). The frozen Boundaries block was not renegotiated. Residual concerns - a comment naming a type that does not exist in Octokit `14.0.0`, a surviving type-name substring heuristic, and no test for the new branch - are tracked as DW-300 for Story 3.11 to confirm.
- **Replay evidence is now echoed, not dropped.** The earlier deviation ("the replay result carries the recomputed fingerprint and `PriorReconciliationReference` is dropped") is closed: the result records were widened, so a replay carries the prior safe outcome fingerprint, the prior operation reference, and - for an ambiguous prior outcome - the reconciliation reference. All three are metadata-only.

## Prior builds

#### spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior

- Archived source — `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md`
- Source baseline — `4fd2526dc3c3163639fd14ec5af6248af26cfcbe`

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Story 3.10's GitHub create/bind slice is implemented except AC7: the provider accepts a raw `IdempotencyKey` string and never gates on it, so a replayed, conflicting, or expired intent still resolves the target, leases a credential, builds a client, and calls GitHub. The story HALTed twice waiting for Story 12.6 to own durable expiry storage, which remains blocked on unreleased EventStore work.

**Approach:** Adopt the caller-supplied `ProviderIdempotencyAdmission` seam that Story 3.11 already landed for file mutation and commit. The adapter enforces the durable admission decision before any target, credential, client, or provider access; producing that decision stays with Story 12.6. Also repair the pre-existing `CS8122` compile break that currently makes the whole `Hexalith.Folders.Tests` lane unbuildable.

## Boundaries & Constraints

**Always:** Evaluate the admission after boundary/evidence validation and credential-mode plus safe-target-fingerprint checks, and strictly before target resolution, credential resolution, client construction, and any GitHub call — mirroring `GitHubProvider.Mutations.ReplayOrReject`. Reuse the existing `ProviderIdempotencyDisposition`, `ProviderFailureCategory`, and `idempotency_conflict` / `idempotency_key_expired` reason codes. Replay returns the prior safe outcome fingerprint with no provider access and no prior-intent disclosure. Keep every result, log, and exception metadata-only.

**Ask First:** Any change to the OpenAPI Contract Spine, generated SDK, parity fixtures, or C13 inventory; any change to `sprint-status.yaml`; any attempt to make Folders own durable admission storage, key retention, or tombstones.

**Never:** Invent durable expiry/retention storage, consumed-key tombstones, or an admission coordinator inside Folders — Story 12.6 and EventStore own that. Never implement Forgejo gating (Story 3.12), GitHub readiness (Story 3.3), file/commit/status behavior (Story 3.11), or Story 3.14's runtime subscription and final folder transition. Never repair the unrelated pre-existing red rows in `Hexalith.Folders.Contracts.Tests` (NFR traceability, governance digest). Never hand-edit generated clients.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|---------------|----------------------------|----------------|
| Fresh admission | `Disposition = Fresh` | Execution continues to target resolution and the single GitHub create/bind call | Unchanged existing failure mapping |
| Equivalent replay | `Disposition = EquivalentReplay` carrying a prior safe outcome fingerprint | Success with `EquivalentExisting = true` and the deterministic safe target fingerprint; zero target, credential, client, and provider calls | A blank prior outcome fingerprint is a validation failure, never a provider call |
| Conflicting key | `Disposition = Conflict` | Failure `ProviderConflict` / `idempotency_conflict` before provider access, disclosing nothing about the prior intent | N/A |
| Expired key | `Disposition = Expired` | Failure `ProviderConflict` / `idempotency_key_expired`; never executes as new work | N/A |
| Denied or stale evidence | Boundary/evidence check fails | Existing denial result | Denial still precedes the admission check; zero provider and secret-store calls |

</frozen-after-approval>

## Code Map

- `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.Mutations.cs:683-725` -- `ReplayOrReject` for change-set and commit. The exact pattern to mirror; call site at `:49` shows the required ordering (after safe-target fingerprint, before resolver/credential/client).
- `src/Hexalith.Folders/Providers/Abstractions/ProviderIdempotencyAdmission.cs`, `ProviderIdempotencyDisposition.cs` -- reuse as-is; no new types. `ProviderFileChangeSetRequest.cs` / `ProviderCommitRequest.cs` show where the admission sits on a request record.
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryCreationRequest.cs` -- add the admission **before** the trailing defaulted `RepositoryProfileRef`.
- `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryBindingRequest.cs` -- append the admission.
- `ProviderRepositoryCreationResult.cs:18`, `ProviderRepositoryBindingResult.cs:18` -- existing `Success(request, equivalentExisting, safeTargetFingerprint)` / `Failure(...)` already cover replay and rejection; no new factory needed.
- `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs:170` (`CreateRepositoryAsync`) and `:321` (`ValidateRepositoryBindingAsync`) -- insert the gate immediately after the `GitHubSafeTargetFingerprint.TryCreate` block and before `_targetResolver` / `_credentialResolver` / `_apiClientFactory`.
- `src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningProcessManager.cs:66` -- only positional construction site; `RepositoryBindingRequested` (`IdempotencyKey`, `IdempotencyFingerprint`) supplies the intent fingerprint.
- `src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningContext.cs` -- carry an optional caller-supplied admission so Story 12.6 can inject the durable decision later.
- `src/Hexalith.Folders/Aggregates/Folder/RepositoryBindingService.cs:172` -- binding construction site; `validation.IdempotencyFingerprint` is in scope.
- `tests/Hexalith.Folders.Tests/Providers/GitHub/OctokitGitHubApiClientTests.cs:623` -- **pre-existing `CS8122`**: `ShouldNotContain` takes an expression tree, so `request.Method is not null` is illegal. This breaks the entire test project.
- `tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.cs:1588` (`CreationRequest`), `:1614` (`BindingRequest`), `:926` -- named-argument factories plus the existing `ProviderIdempotencyDisposition` → reason-code theory to extend.
- `tests/.../GitHub/RecordingProviderRepositoryTargetResolver.cs`, `RecordingGitHubCredentialResolver.cs`, `RecordingGitHubHttpMessageHandler.cs` -- existing recorders that prove zero-touch.
- `tests/Hexalith.Folders.Workers.Tests/RepositoryProvisioningProcessManagerTests.cs:451`, `tests/Hexalith.Folders.Tests/Providers/Forgejo/ForgejoProviderTests.cs:792` -- factories that must keep compiling.

## Tasks & Acceptance

**Execution:**
- [x] `tests/Hexalith.Folders.Tests/Providers/GitHub/OctokitGitHubApiClientTests.cs` -- replace the `is not null` pattern inside the `ShouldNotContain` expression tree with `!= null` -- unblocks the baseline build before any other work.
- [x] `src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryCreationRequest.cs`, `ProviderRepositoryBindingRequest.cs` -- add `ProviderIdempotencyAdmission IdempotencyAdmission` -- makes the durable decision an explicit caller input.
- [x] `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs` -- add `ReplayOrReject` overloads for creation and binding and call them at the ordering point above -- closes AC7 at the adapter boundary.
- [x] `src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningContext.cs`, `RepositoryProvisioningProcessManager.cs` -- accept an optional admission and default to `Fresh` with `requested.IdempotencyFingerprint` -- preserves today's ledger-based dedup while exposing the seam for Story 12.6.
- [x] `src/Hexalith.Folders/Aggregates/Folder/RepositoryBindingService.cs` -- supply `Fresh` with `validation.IdempotencyFingerprint` -- keeps the binding path compiling and honest.
- [x] `tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.cs` -- cover every I/O Matrix row for both create and bind, asserting recorder call counts are zero on replay/conflict/expiry -- proves ordering, not just mapping.
- [x] `tests/Hexalith.Folders.Workers.Tests/RepositoryProvisioningProcessManagerTests.cs`, `tests/Hexalith.Folders.Tests/Providers/Forgejo/ForgejoProviderTests.cs` -- update factories and assert the forwarded admission -- keeps sibling lanes green.
- [x] `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-10-github-repository-provisioning-binding-and-branch-ref-behavi-plan.md` -- tick the completed tasks, append a Change Log row, and record the AC7 resolution plus surviving out-of-scope reds -- keeps the story file the authoritative record.

**Acceptance Criteria:**
- Given a denied, stale, or malformed request, when create or bind runs, then denial still precedes the admission check and no provider, resolver, or secret-store call occurs.
- Given `EquivalentReplay`, when create or bind runs, then the prior safe outcome is returned and the recording target resolver, credential resolver, and HTTP handler each record zero calls.
- Given `Conflict` or `Expired`, when create or bind runs, then the canonical reason code is returned with no provider access and no prior-intent disclosure.
- Given any admission outcome, when results, logs, or exceptions are inspected, then no token, owner, repository, ref, URL, or provider body appears.

## Design Notes

The admission is a **decision carried in**, not a decision made here — identical to Story 3.11. That is what lets AC7 close without Folders owning retention, tombstones, or expiry clocks, which OQ8 and Story 12.6 explicitly reserve.

```csharp
private static ProviderRepositoryCreationResult? ReplayOrReject(
    ProviderRepositoryCreationRequest request,
    string safeTargetFingerprint)
    => request.IdempotencyAdmission.Disposition switch
    {
        ProviderIdempotencyDisposition.Fresh => null,
        ProviderIdempotencyDisposition.EquivalentReplay when
            !string.IsNullOrWhiteSpace(request.IdempotencyAdmission.PriorSafeOutcomeFingerprint)
            => ProviderRepositoryCreationResult.Success(request, equivalentExisting: true, safeTargetFingerprint),
        ProviderIdempotencyDisposition.Conflict => ProviderRepositoryCreationResult.Failure(
            request, ProviderFailureCategory.ProviderConflict, "idempotency_conflict"),
        ProviderIdempotencyDisposition.EquivalentReplay => ProviderRepositoryCreationResult.Failure(
            request, ProviderFailureCategory.ProviderValidationFailed, "idempotency_replay_evidence_missing"),
        _ => ProviderRepositoryCreationResult.Failure(
            request, ProviderFailureCategory.ProviderConflict, "idempotency_key_expired"),
    };
```

Forgejo keeps ignoring the new member; Story 3.12 wires it.

## Verification

**Commands:**
- `dotnet build Hexalith.Folders.slnx` -- expected: 0 errors, 0 warnings (baseline is currently red with `CS8122`).
- `dotnet test tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj --no-build` -- expected: all green, including the new admission tests.
- `dotnet test tests/Hexalith.Folders.Workers.Tests/Hexalith.Folders.Workers.Tests.csproj --no-build` -- expected: all green.
- `dotnet test tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj --no-build` -- expected: no NEW failures; report the pre-existing NFR-traceability and governance-digest rows as out of scope.
- `git diff --check` -- expected: clean.

## Suggested Review Order

**The gate and where it sits**

- Entry point: the admission check lands after the safe-target fingerprint, before every resolver.
  [`GitHubProvider.cs:202`](../../../../../src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs#L202)

- Same ordering on the binding path, so read-only observation is gated too.
  [`GitHubProvider.cs:361`](../../../../../src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs#L361)

- The disposition switch itself; replay evidence is already validated by this point.
  [`GitHubProvider.cs:541`](../../../../../src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs#L541)

**Malformed-admission parity with Story 3.11 (added in review)**

- Null, undefined enum, and unsafe intent fingerprint become canonical failures, not an NRE.
  [`GitHubProvider.cs:524`](../../../../../src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs#L524)

- Replay evidence must be a safe fingerprint before a prior outcome is trusted.
  [`GitHubProvider.cs:532`](../../../../../src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs#L532)

- Wired into the creation boundary, reusing the existing Story 3.11 reason codes.
  [`GitHubProvider.cs:607`](../../../../../src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs#L607)

**Contract change**

- The admission sits before the trailing defaulted member so callers must decide.
  [`ProviderRepositoryCreationRequest.cs:16`](../../../../../src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryCreationRequest.cs#L16)

- Binding request carries the same member.
  [`ProviderRepositoryBindingRequest.cs:19`](../../../../../src/Hexalith.Folders/Providers/Abstractions/ProviderRepositoryBindingRequest.cs#L19)

**Production callers — both deliberately Fresh until Story 12.6**

- Optional so Story 12.6 can inject the durable decision; fail-open risk tracked as DW-295.
  [`RepositoryProvisioningContext.cs:15`](../../../../../src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningContext.cs#L15)

- The only caller that reaches the GitHub gate today; comment names the future producer.
  [`RepositoryBindingService.cs:193`](../../../../../src/Hexalith.Folders/Aggregates/Folder/RepositoryBindingService.cs#L193)

**Verification**

- Closes the review's main gap: the forwarded admission is now asserted, not assumed.
  [`FolderRepositoryBindingGateTests.cs:344`](../../../../../tests/Hexalith.Folders.Tests/Aggregates/Folder/FolderRepositoryBindingGateTests.cs#L344)

- Capture seam that made that assertion possible.
  [`RecordingProviderCapabilityResolver.cs:57`](../../../../../src/Hexalith.Folders.Testing/Providers/RecordingProviderCapabilityResolver.cs#L57)

- Conflict and expiry rejected with zero resolver, credential, and client calls.
  [`GitHubProviderTests.cs:1591`](../../../../../tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.cs#L1591)

- Undefined disposition is a malformed admission, no longer silently "expired".
  [`GitHubProviderTests.cs:1865`](../../../../../tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.cs#L1865)

- One-line baseline repair that made the whole test project buildable again.
  [`OctokitGitHubApiClientTests.cs:623`](../../../../../tests/Hexalith.Folders.Tests/Providers/GitHub/OctokitGitHubApiClientTests.cs#L623)
