---
ticket: 12
status: "done"
type: "feature"
baseline_revision: "f1305dced4fd00f2ac528ec63ccb5c852121dddc"
---

# Story 3.12 · Forgejo repository provisioning, binding, and branch/ref behavior

## Intent

Forgejo repository provisioning, existing-repository binding, and branch/ref behavior to execute through the canonical provider port.

## Canonical acceptance criteria

**Given** the configured Forgejo version, tenant binding, credential reference, policy, and readiness evidence are supported and current
**When** an authorized create or bind operation executes through the real Forgejo transport
**Then** authorization precedes protected observation, canonical repository identity and exact ref semantics decide the result, and one eligible mutation occurs without provider DTO leakage
**And** duplicate/alias conflict, equivalent/conflicting replay, version drift, denial, known failure, timeout/unknown outcome, and reconciliation behavior use stable provider-neutral categories
**And** restart-safe metadata excludes credentials, endpoints, raw repository/ref values, and response bodies, and completion requires deployed positive, negative, tenant-isolation, and boundary evidence rather than fake or unavailable evidence.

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

- Source artifact: `spec-3-12-forgejo-repository-provisioning-binding-and-branch-ref-behavior.md`
- Historical build record status: `in-review`

<intent-contract>

## Intent

**Problem:** Forgejo create/bind succeeds only through recording fakes: the concrete HTTP methods throw, production DI hard-wires an unconfigured provider, opaque references bypass the shared target resolver, and durable admission is ignored. This cannot prove canonical repository identity, exact branch/ref behavior, safe replay, or real Forgejo compatibility.

**Approach:** Complete the Forgejo-private typed HTTP path behind the existing provider-neutral contracts, mirror the proven GitHub boundary ordering while preserving Forgejo-specific API/version behavior, harden pinned contract evidence, and provide a credential-gated live evidence runner for operator execution.

## Boundaries & Constraints

**Always:** Authorize and validate current tenant/evidence before admission; gate replay/conflict/expiry before target, secret, client, or provider access; resolve opaque profile/repository/policy references only through `IProviderRepositoryTargetResolver`; dispatch at most one mutation; use ordinal exact branch/ref and canonical numeric repository identity; keep credentials, raw owner/repository/ref/URL/body/exception data inside the adapter; bind each supported version to reviewed operation shapes; preserve cancellation phase and no-blind-retry semantics.

**Block If:** A required behavior cannot be represented without changing the public OpenAPI/SDK/parity contract, or authentic Forgejo contract evidence contradicts the shared target/result model.

**Never:** Treat Forgejo as a GitHub base-URL swap; parse opaque references as locators; accept prefix/alias/name similarity as identity; downgrade an unsupported version to a nearby snapshot; retry an ambiguous POST; weaken HTTPS/same-origin rules; implement Story 3.13 file/commit/status or Story 3.14 orchestration; write or revert `sprint-status.yaml`.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|---------------|---------------------------|----------------|
| Create | Authorized fresh intent and resolved organization target | One `POST /api/v1/orgs/{org}/repos`, no implicit initialization, canonical numeric id returned | Pre-dispatch cancellation is known/no-call; ambiguous post-dispatch evidence is non-retryable unknown |
| Existing create target | Conflict response followed by one authorized identity observation | Equivalent only when expected canonical id and intent evidence match | Otherwise stable repository conflict; never a second POST |
| Bind/ref | Authorized resolved target | Exact repository id, visibility, default branch, selected branch, permissions, and required protection are verified | Hidden/missing remains concealed; unsupported ref kind and policy mismatch stay distinct |
| Durable admission | Replay, conflict, expiry, or malformed evidence | Exact safe terminal replay or canonical rejection with zero downstream calls | Prior unknown remains unknown with reconciliation evidence |
| Version/transport | Supported profile and bounded JSON response | Version-specific request/response shapes and safe retry metadata are enforced | Redirect, drift, malformed/oversized body, 4xx/429/5xx, and disconnect map without payload leakage |

</intent-contract>

## Code Map

- `src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs:198-485`, `ForgejoSafeTargetFingerprint.cs`, and Forgejo result records -- add admission validation/replay, shared target resolution, operation-specific target-evidence validation, execution-time authorization freshness, coherent dependency/result tuples, canonical-id propagation, and phase-correct cancellation without allowing disposal failures to replace an already-classified provider result.
- `src/Hexalith.Folders/Providers/Forgejo/ForgejoHttpApiClient.cs:134-159` -- replace both `NotImplementedException` methods with bounded typed HTTP create, identity reconciliation, repository observation, and exact branch/protection validation.
- `src/Hexalith.Folders/Providers/Abstractions/ProviderIdempotencyAdmission.cs`, GitHub/Forgejo admission validators, and repository result records -- extend provider-neutral replay evidence with the exact prior success disposition and canonical repository identity while retaining the legacy eleven-parameter constructor; validate or reject the new companions coherently in every GitHub and Forgejo consumer so source, binary, and behavior compatibility do not silently diverge. This remains outside OpenAPI, generated SDK, and parity wire surfaces.
- `src/Hexalith.Folders/Providers/Forgejo/ForgejoRepository{Creation,Binding}{Request,Result}.cs` -- carry short-lived `ProviderRepositoryResolvedTarget` and canonical identity; never carry opaque locator substitutes.
- `src/Hexalith.Folders/Providers/Forgejo/ForgejoApiFailureCondition.cs`, `ForgejoFailureMapper.cs` -- express cancellation-before-dispatch, default/ref/permission conflicts, ambiguity, and safe retry/remediation distinctly.
- `src/Hexalith.Folders/Providers/Forgejo/ForgejoHttpApiClientFactory.cs`, `IForgejoApiClient.cs`, and `FoldersServiceCollectionExtensions.cs:174-277` -- normalize injectable Forgejo composition, dispose per-operation credential-bearing clients while retaining pooled handlers, and preserve explicit custom Forgejo instances and factories without changing non-Forgejo provider precedence.
- `src/Hexalith.Folders/Providers/Forgejo/ForgejoReadinessMapper.cs` and readiness evidence records -- validate the `/user` identity document, distinguish authenticated platform support from target-scoped permission, advertise create/bind/ref as partial until the concrete target call proves permission, treat that declared partial posture as admissible for the matching Story 3.12 public readiness request, expose public/private creation limits, and keep Story 3.13 file/commit/status capabilities unavailable.
- `src/Hexalith.Folders/Providers/Abstractions/IProviderRepositoryTargetResolver.cs` and `ProviderRepositoryResolvedTarget.cs` -- reuse the opaque resolver seam, but validate every resolved owner, repository, visibility, default branch, selected branch, protection, permission, equivalence, and expected canonical-id field at the private Forgejo boundary.
- `tests/contracts/forgejo/`, `ForgejoSupportedVersionCatalog.cs`, `tests/tools/run-nightly-drift-gates.ps1`, and `docs/contract/provider-compatibility-catalog.md` -- retain the authentic full upstream artifact for each supported version, derive the used-operation projection deterministically, recompute source/projection/manifest hashes, and bind every runtime catalog field to the manifest.
- `src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs` -- make Forgejo normalization idempotent across repeated readiness and Dapr registration, preserve supported singleton instance/factory customizations before adding aliases, reject incompatible lifetimes without capturing them, and preserve non-Forgejo precedence.
- `src/Hexalith.Folders/Aggregates/Folder/RepositoryBindingService.cs` -- consume an explicitly persisted Forgejo product version, reject distinct conflicting version aliases across policy dictionaries, and preserve missing authorized-base-URL evidence; when legacy metadata is absent or ambiguous, fail closed with operator revalidation guidance instead of guessing.
- `src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningProcessManager.cs` -- keep Story 3.14 orchestration unchanged while making any boundary failure reason provider-neutral or selected-provider correct.
- `tests/Hexalith.Folders.Tests/Providers/Forgejo/` -- existing façade/drift guards plus new concrete recording-handler transport and DI composition coverage.
- `tests/Hexalith.Folders.Tests/Providers/Forgejo/ForgejoLiveEvidenceTests.cs` and `tests/tools/run-forgejo-provider-evidence-gates.ps1` -- new opt-in, credential-gated lane that resolves the production `IGitProvider` registration and drives the real Forgejo transport; the PowerShell wrapper performs no substitute vendor implementation and never enters hermetic PR gates.
- `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml` -- orchestrator-owned read-only boundary.

## Tasks & Acceptance

**Execution:**
- [x] `src/Hexalith.Folders/Providers/Abstractions/ProviderIdempotencyAdmission.cs`, GitHub/Forgejo admission validators, repository result records, and compatibility tests -- retain the legacy eleven-parameter constructor, carry and validate exact prior success disposition/canonical identity, make GitHub repository replay preserve or explicitly reject the new companions, reject them on unrelated file/commit admissions, and preserve zero-touch replay/conflict/expiry ordering without changing public wire contracts.
- [x] `src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs`, `ForgejoSafeTargetFingerprint.cs`, and `ForgejoRepository{Creation,Binding}{Request,Result}.cs` / `ForgejoReadinessResult.cs` / `ForgejoCredentialResolutionResult.cs` / `ForgejoApiFailureCondition.cs` / `ForgejoFailureMapper.cs` -- enforce null-safe boundary/admission/authority-metadata/target/credential/client ordering, safe resolver and credential exception mapping, canonical identity on every success path, exact category/reason/retry/remediation mapping, and phase-correct cancellation. Require `operation_scope` to equal `readiness`, `repository_creation`, or `existing_repository_binding` for the invoked public method; reject default/future authorization timestamps and authorization evidence older than five minutes using injected `TimeProvider`, while treating a non-future target observation's explicit stale flag as the authority for persisted target freshness. Require explicit coherent Forgejo version/base-URL authority evidence. Validate every readiness, credential, creation, and binding result as a closed tuple: successful results have all required success fields and no failure/retry fields; failed results have an allowed defined condition, no success/equivalence/canonical fields, and bounded condition-compatible retry data; null or contradictory seam results become sanitized failures. Dispose a lease returned by any failed or malformed credential result, derive public retry/remediation exclusively from the mapped condition, never expose retryable create guidance after a known conflict or ambiguous dispatch, and contain synchronous/asynchronous client and credential disposal exceptions so they cannot escape or overwrite a classified result. Use a mandatory deterministic client-disposal contract with no default no-op or detached cleanup task.
- [x] `src/Hexalith.Folders/Providers/Forgejo/ForgejoHttpApiClient.cs` and `ForgejoHttpApiClientFactory.cs` / `IForgejoApiClient.cs` -- implement escaped and bounded create/bind/ref HTTP behavior; immediately preflight the exact live `/version` before create or bind access; send the exact configured default branch without implicit initialization; validate owner/name/id/visibility/default and selected branches/permissions/protection; cross-check every success against equivalence authorization and expected identity; authorize the one post-conflict observation; classify every readiness/observation response without collapsing it to conflict or unknown mutation; reject dot-segment protection names and every unsafe 3xx; and use a deterministic non-hanging disposal contract for credential-bearing clients while pooling handlers.
- [x] `src/Hexalith.Folders/Providers/Forgejo/ForgejoReadinessMapper.cs`, readiness transport, and `src/Hexalith.Folders/Queries/ProviderReadiness/ProviderReadinessValidationService.cs` -- parse and validate bounded JSON identity evidence from `/user`, prove authentication before `/version`, map read-only transport failures as unavailable/readiness failures, advertise create/bind/ref as target-permission-dependent `Partial` support with public/private visibility limits, and keep Story 3.13 file/commit/status operations unavailable. Derive required operations from the requested capability; for RepositoryCreation, ExistingRepositoryBinding, or BranchRefPolicy, accept the matching authenticated target-permission-dependent `Partial` row as public readiness `ready`/`None`/`success`, because the concrete provider operation performs the target permission check. An unavailable or unrelated partial prerequisite still fails, and a direct request for an unavailable Story 3.13 operation returns `unsupported_provider_capability` rather than degraded. Reject undefined requested-capability enum values, and pin the profile rows plus the public creation/binding service handoff in normal-running tests so a valid Forgejo request reaches the provider exactly once.
- [x] `src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs` -- normalize configured Forgejo dependencies idempotently across repeated readiness and Dapr calls, preserve supported singleton instance/factory customizations before aliases are installed, reject scoped/transient concrete providers, preserve non-Forgejo precedence, and keep the default target resolver fail closed.
- [x] `src/Hexalith.Folders/Aggregates/Folder/RepositoryBindingService.cs` and `src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningProcessManager.cs` -- remove guessed Forgejo versions, treat `provider_product_version`, `product_version`, `snapshot_version`, and `forgejo_snapshot_version` as one conflict-aware alias set across both policy dictionaries, reject distinct/malformed aliases, preserve explicit missing/conflicting/malformed `forgejo_product_version_evidence`, reject conflicting or malformed authorized-base-URL evidence instead of selecting by dictionary order, and remove provider-specific GitHub failure labels while leaving Story 3.14 terminal orchestration out of scope.
- [x] `tests/contracts/forgejo/**`, `src/Hexalith.Folders/Providers/Forgejo/ForgejoSupportedVersionCatalog.cs`, `tests/Hexalith.Folders.Tests/Providers/Forgejo/ForgejoManifestAndDriftTests.cs`, `tests/Hexalith.Folders.Contracts.Tests/Deployment/ScheduledDriftAndPolicyWorkflowConformanceTests.cs`, `tests/tools/run-nightly-drift-gates.ps1`, and `docs/contract/provider-compatibility-catalog.md` -- replace self-referential path/hash proof with retained upstream `16.0.3`/`15.0.7` artifacts, deterministic used-operation projections, recomputed hashes, complete catalog/manifest conformance including `/user`, and negative drift evidence. Derive each projection from the retained upstream operation without hand-authoring request, parameter, security, media-type, success, or error-response shapes. Contain every manifest artifact path inside the repository, keep gate/conformance expected-test counts synchronized, require a fresh TRX or an exact-count in-process result, and replace timestamp-only stale-binary checks with deterministic source/project/reference content proof emitted by a successful build; skip-build mode must fail closed when that proof does not match the current checkout.
- [x] `tests/Hexalith.Folders.Tests/Providers/Forgejo/ForgejoProviderTests.cs`, new `ForgejoHttpApiClientTests.cs`, GitHub admission compatibility tests, provider DI/dependency tests, and focused aggregate/worker boundary tests -- cover every matrix and review row at both transport and public provider boundaries, including live-version mismatch before create and bind dispatch; both replay equivalence values with exact canonical identity; false/missing expected identity on conflict; every allowed known-failure retry tuple; observation failure/cancellation after create conflict; null and contradictory readiness/credential/create/bind results; result and disposal failures; scope mismatch; default/future/expired authorization timestamps; binding-authority null metadata; resolver failure category/reason coherence; creation permission failure after a successful mutation response; the real readiness validator's CommitStatus and undefined-enum behavior; success/target contradictions; conflict policy guards; `/user` failures; canonical-id propagation; public/private/internal visibility; throwing/null credential/target seams; discovery/create/bind reserved/null boundaries; successful and failed-result credential-lease disposal for readiness/create/bind and client-factory failures; unknown-length oversized response streaming; optional unprotected-ref behavior; embedded dot-segment protection names; missing/conflicting version and base-URL metadata; repeated/Dapr/custom DI registration including an `IGitProvider` implementation-type descriptor without recursive resolution; and sensitive sentinels.
- [x] `tests/Hexalith.Folders.Tests/Providers/Forgejo/ForgejoLiveEvidenceTests.cs`, `tests/tools/run-forgejo-provider-evidence-gates.ps1`, and `docs/operations/provider-integration-and-testing.md` -- add a non-default external lane that deletes any stale report before execution, fails on skipped/zero tests, invokes the production-composed canonical `IGitProvider` over the real Forgejo transport, and distinguishes live-provider observations from hermetic admission/client evidence with an exact scenario-to-evidence-class allowlist. Make unknown credential references fail closed. Require distinct positive, denied, and isolation managed-tenant references as well as distinct credentials; prove the denied and isolation credentials can authenticate before requiring the protected-target observation to fail specifically as authentication/permission denial, never generic validation. Use execution-time authorization freshness, drive the conflict request and resolver against the same pre-existing repository/canonical id, never claim a live boundary scenario for a hermetic-only check, and require a newly written report with exact scenario set, exact evidence class, supported versions, diagnostic policy, schema, and elapsed duration.

**Acceptance Criteria:**
- Given any denied, stale, malformed, reserved-tenant, conflicting, expired, or replayed request, when create/bind begins, then precedence is deterministic and target/secret/client/provider record zero calls unless the exact prior safe terminal result is replayed.
- Given an equivalent replay of success, unknown, or known failure, when create/bind begins, then the exact prior disposition, equivalence flag, canonical repository identity, safe operation/reconciliation references, category, reason, retry, and remediation tuple is reproduced or rejected as malformed with zero downstream calls.
- Given the shared admission record is consumed by an already-compiled or GitHub path, when the new Forgejo replay companions are absent or present, then the legacy constructor remains bindable and each GitHub repository/file/commit validator preserves or rejects those fields coherently rather than silently changing replay behavior.
- Given a fresh authorized target, when the concrete Forgejo transport creates or validates a repository, then only one eligible mutation occurs; creation sends the exact default branch and public/private visibility; and exact owner, name, numeric identity, default/selected branch, permission, and protection evidence determine the provider-neutral result.
- Given the configured Forgejo version changed after readiness evidence was produced, when create or bind reaches the real transport, then one bounded live version preflight rejects the mismatch before any mutation or protected repository observation.
- Given a create conflict, when equivalent-existing observation is not expressly authorized, then no observation follows; when it is authorized, exactly one read-only observation preserves authentication, concealment, redirect, rate-limit, availability, malformed-body, timeout, and cancellation semantics and proves the complete intended identity/policy before equivalence.
- Given any provider error, throwing/null dependency, or ambiguous mutation boundary, when results and emitted evidence are inspected, then stable category/reason/retry/reconciliation semantics are preserved without raw target, credential, payload, URL, or exception leakage and no blind mutation retry occurs.
- Given supported Forgejo profiles, when hermetic contract and transport suites run, then retained upstream artifacts and deterministic used-operation projections prove every Story 3.12 request/response/branch surface, the runtime catalog matches the complete manifest, and unsupported, guessed, or drifted versions fail closed.
- Given readiness succeeds, when the capability profile is inspected, then bounded `/user` identity proves authentication, create/bind/ref support is explicitly partial pending target-scoped permission, public/private creation limits are explicit, and Story 3.13 file/commit/status operations remain unavailable.
- Given readiness is requested for a Story 3.12 capability, when the profile also marks Story 3.13 operations unavailable, then only the requested capability's prerequisites govern admission; when an unavailable operation is requested directly, then the result is unsupported rather than transiently degraded.
- Given a Forgejo Story 3.12 profile reports the requested create, bind, or branch/ref operation as authenticated target-permission-dependent partial support, when the public readiness gate evaluates that same capability, then it returns ready and the public creation/binding service invokes the provider once; target permission remains enforced by the concrete operation rather than being treated as a readiness failure.
- Given a caller supplies a safe-looking target with the wrong operation scope, a default/future/expired authorization capture, future target observation, null authority metadata, or a null/contradictory dependency result, when any Forgejo public method begins, then it fails closed before the next downstream seam and returns a stable sanitized tuple without throwing.
- Given provider work has completed or a dependency returned a lease together with failure, when client or credential cleanup throws, then every acquired resource receives one bounded deterministic disposal attempt and cleanup failure cannot leak, replace a known provider outcome, or authorize retry.
- Given production services are composed, when Forgejo is resolved through `IGitProvider`, then the configured credential resolver, managed/disposed HTTP client factory, and fail-closed target resolver are used exactly once while supported custom registrations and non-Forgejo precedence remain intact.
- Given an approved isolated HTTPS Forgejo deployment and distinct scoped credential references, when the opt-in live evidence lane runs through the production-composed `IGitProvider`, then stale/partial/skipped reports cannot pass; positive, denial, conflict, replay, known-failure, timeout/unknown, cancellation, tenant-isolation, and boundary scenarios each produce fresh typed metadata-only evidence without destructive retry.
- Given contract or conformance gates run in skip-build mode, when their loaded assembly cannot be proven from the exact current source/project/reference content or no fresh exact-count test result is produced, then the gate fails even if assembly timestamps were touched or copied.

## Spec Change Log

- 2026-08-26: Review iteration 1 found that the first plan could return non-exact replay success, perform or collapse an unauthorized conflict observation, ignore default-branch and owner identity evidence, overclaim unproved Story 3.13 capabilities, leak dependency/lifetime failures across the boundary, prove only component or direct-vendor behavior instead of the production-composed canonical port, accept self-referential contract hashes, and guess a legacy Forgejo version. The specification now extends the internal replay evidence, defines the complete conflict/identity/capability/transport matrix, requires disposable pooled clients and safe dependency mapping, binds authentic retained upstream artifacts to deterministic projections and the runtime catalog, fails closed on missing version evidence, and makes the credential-gated lane execute the production `IGitProvider`. The known-bad state to avoid is any replay that loses canonical identity, any unapproved or misclassified post-conflict read, a created repository with the wrong default branch or owner, a readiness profile that claims later-story operations, a green test suite over only internal enums/fakes/direct vendor calls, or a manifest whose hashes attest only to copied literals. KEEP: preserve admission-before-target-before-secret ordering, opaque target resolution, canonical numeric identity, one-mutation/no-blind-retry behavior, bounded JSON and same-origin redirect protections, private version-specific Forgejo DTOs, managed named-HTTP composition, metadata-only diagnostics and live evidence, the reviewed `16.0.3` and `15.0.7` operation shapes, the Story 3.13/3.14 boundaries, unchanged public OpenAPI/SDK/parity contracts, and the orchestrator-owned sprint file untouched.
- 2026-08-26: Review iteration 2 found that the repaired plan still trusted stale caller version metadata at mutation time, changed a shared public record without legacy-constructor or GitHub-consumer compatibility, described an authentication probe as target permission, could discard custom Forgejo DI on repeated/Dapr normalization, accepted conflicting persisted version aliases, and allowed stale or partial live reports to masquerade as complete evidence. The specification now requires an exact live version preflight before create/bind access, legacy binary/source plus GitHub admission compatibility, authenticated-but-partial readiness semantics, idempotent lifetime-safe registration normalization, conflict-aware metadata extraction, and new-report/exact-scenario enforcement in the operator runner. The known-bad state to avoid is a mutation after an unsupported server upgrade, a `MissingMethodException` or contradictory GitHub replay caused by shared admission fields, a low-privilege token advertised as target-ready, repeated registration replacing a custom provider, arbitrary alias order selecting a version, or an old/skipped/partial JSON report passing the live gate. KEEP: retain every iteration-1 ordering, identity, transport, provenance, and scope boundary; retain full upstream `16.0.3`/`15.0.7` artifacts and deterministic projections; retain exact Forgejo replay tuples, authorized conflict observation, honest Story 3.13 exclusions, provider-neutral worker evidence, production-composed live execution, metadata-only outputs, and the untouched orchestrator sprint file.
- 2026-08-29: Review iteration 3 found that the implementation's readiness aggregation still required unavailable Story 3.13 operations for Story 3.12 requests, persisted Forgejo version/base-URL evidence could be bypassed or selected by alias order, replay reason/category and successful readiness tuples were not validated coherently, a post-conflict observation could expose retryable create semantics, and the client-disposal seam allowed a default no-op plus detached cleanup. The specification now makes readiness capability-selective, requires one explicit conflict-aware version/base-URL evidence contract, closes replay/readiness tuple validation, forbids retryable mutation guidance after a known conflict, and requires mandatory deterministic disposal. The known-bad state to avoid is production create/bind rejected by unrelated later-story capabilities, mutation with omitted/conflicting provider authority, contradictory terminal replay/readiness evidence, a caller retrying POST after conflict reconciliation failed, or credential-bearing resources surviving a reported completion. KEEP: preserve all iteration-1/2 authorization, admission, canonical identity, live-version, no-blind-retry, bounded transport, authentic contract provenance, DI normalization, Story 3.13/3.14, metadata-only, and orchestrator-owned-file constraints; preserve the successful typed HTTP create/bind/ref implementation, GitHub compatibility work, full retained upstream artifacts, and production-composed operator lane during re-derivation.
- 2026-08-29: Review iteration 4 found that target-permission-dependent `Partial` rows were still mapped to degraded readiness and therefore prevented both public Forgejo creation and binding from reaching the provider; safe-looking scope and freshness labels were trusted without method/time binding; malformed dependency/result/disposal tuples could throw, leak a lease, or change retry semantics; and live/contract gates could overclaim evidence class or current-source provenance. The specification now defines `Partial` admission for the matching Story 3.12 public capability, exact scope and execution-time timestamp rules, closed readiness/credential/create/bind/disposal tuples, exact live evidence classes and principals, complete upstream-derived operation projections, and content-based current-source gate proof. The known-bad state to avoid is a direct provider test passing while production rejects Forgejo, cross-operation or expired evidence authorizing access, a contradictory/null seam or cleanup exception escaping the port, generic validation counted as live denial, arbitrary evidence labels passing, or a touched/copied stale assembly satisfying a gate. KEEP: preserve all prior authorization-before-admission ordering, zero-touch replay, exact canonical identity, one-mutation and authorized single-observation behavior, live version preflight, bounded same-origin transport, authentic retained `15.0.7`/`16.0.3` artifacts, GitHub compatibility, explicit authority aliases, idempotent DI, Story 3.13/3.14 boundaries, metadata-only diagnostics, and the untouched orchestrator sprint file; preserve the iteration-3 typed HTTP implementation and broad hermetic/live test inventory while re-deriving their boundary semantics.

## Review Triage Log

### 2026-08-26 — Review pass (iteration 1)
- intent_gap: 0
- bad_spec: 9: (high 8, medium 1, low 0)
- patch: 7: (high 3, medium 3, low 1)
- defer: 0
- reject: 5: (high 0, medium 3, low 2)
- addressed_findings:
  - `[high]` `[bad_spec]` Extended replay evidence and validation so success, unknown, and known-failure replays preserve exact canonical identity and coherent companion tuples before every downstream seam.
  - `[high]` `[bad_spec]` Defined authorization, complete identity/policy validation, and phase-specific response handling for the single allowed post-conflict observation.
  - `[high]` `[bad_spec]` Required creation to send and verify the exact default branch, owner, numeric identity, visibility, and branch policy rather than accepting a partial repository shape.
  - `[high]` `[bad_spec]` Limited readiness to credential-scoped Story 3.12 capabilities and explicit visibility constraints instead of claiming unimplemented file/commit/status support.
  - `[high]` `[bad_spec]` Closed resolver, credential, client, response-body, cancellation, and credential-bearing client lifetime boundaries with sanitized deterministic outcomes.
  - `[high]` `[bad_spec]` Moved external evidence from a direct PowerShell vendor implementation to a production-composed canonical `IGitProvider` live lane and anchored hermetic tests at the same public provider surface.
  - `[high]` `[bad_spec]` Replaced self-referential contract proof with retained upstream artifacts, deterministic operation projections, recomputed hashes, complete manifest/catalog conformance, and negative drift tests.
  - `[high]` `[bad_spec]` Removed guessed legacy Forgejo versions and required fail-closed operator revalidation when persisted version evidence is absent.
  - `[medium]` `[bad_spec]` Defined Forgejo-only registration normalization that preserves supported custom instances/factories and all non-Forgejo provider precedence.

### 2026-08-26 — Review pass (iteration 2)
- intent_gap: 0
- bad_spec: 7: (high 5, medium 2, low 0)
- patch: 12: (high 5, medium 6, low 1)
- defer: 0
- reject: 4: (high 0, medium 3, low 1)
- addressed_findings:
  - `[high]` `[bad_spec]` Required an exact live Forgejo version preflight before create mutation or protected bind observation so stale readiness metadata cannot authorize an unsupported upgraded server.
  - `[high]` `[bad_spec]` Preserved the shared admission record's legacy constructor and required every GitHub and Forgejo consumer to handle the new replay companions coherently.
  - `[high]` `[bad_spec]` Made Forgejo registration normalization idempotent and lifetime-safe across repeated readiness, Dapr, custom factory, and alias composition.
  - `[high]` `[bad_spec]` Required the live runner to reject stale, skipped, zero-test, partial-scenario, or weakly typed reports and to record versions and elapsed duration.
  - `[high]` `[bad_spec]` Expanded verification to exact replay dispositions, conflict policy guards, credential dependency failures, disposal, live-version drift, discovery boundaries, and success/target contradictions at public seams.
  - `[medium]` `[bad_spec]` Distinguished bounded credential authentication from target-scoped permission so readiness advertises partial Story 3.12 support instead of overclaiming.
  - `[medium]` `[bad_spec]` Rejected conflicting persisted version aliases and preserved missing authorized-base-URL evidence for deterministic operator revalidation.

### 2026-08-29 — Review pass (iteration 3)
- intent_gap: 0
- bad_spec: 7: (high 6, medium 1, low 0)
- patch: 10: (high 5, medium 4, low 1)
- defer: 1: (high 0, medium 1, low 0)
- reject: 13: (high 0, medium 9, low 4)
- addressed_findings:
  - `[high]` `[bad_spec]` Made readiness prerequisites capability-selective so unavailable Story 3.13 operations cannot reject Story 3.12 create/bind/ref while direct unsupported requests remain unsupported.
  - `[high]` `[bad_spec]` Unified all persisted Forgejo version aliases behind a mandatory explicit evidence state and removed omission/order bypasses.
  - `[high]` `[bad_spec]` Required conflict-aware authorized-base-URL extraction so malformed or distinct policy authorities fail closed.
  - `[high]` `[bad_spec]` Bound replay reason codes to their failure categories and successful readiness to exact version, compatibility, and bounded rate evidence.
  - `[high]` `[bad_spec]` Prohibited retryable create guidance after a known POST conflict when the authorized reconciliation observation fails.
  - `[high]` `[bad_spec]` Replaced default no-op and detached client cleanup with a mandatory deterministic disposal contract.
  - `[medium]` `[bad_spec]` Expanded normal-running readiness verification to pin limits, constraints, authentication, and target-permission posture at the public profile boundary.

### 2026-08-29 — Review pass (iteration 4)
- intent_gap: 0
- bad_spec: 12: (high 10, medium 2, low 0)
- patch: 8: (high 2, medium 5, low 1)
- defer: 1: (high 0, medium 1, low 0)
- reject: 11: (high 0, medium 7, low 4)
- addressed_findings:
  - `[high]` `[bad_spec]` Required a matching target-permission-dependent partial Story 3.12 row to admit the public readiness request so real creation and binding services reach Forgejo instead of rejecting the provider as degraded.
  - `[high]` `[bad_spec]` Bound target evidence to the invoked readiness, creation, or binding operation scope instead of accepting any safe-looking scope label.
  - `[high]` `[bad_spec]` Added execution-time authorization capture validation with injected time, including default, future, and five-minute expiry boundaries, plus non-future target observation validation.
  - `[high]` `[bad_spec]` Made authority metadata and all target/dependency seams null-safe before dereference and before advancing to the next downstream seam.
  - `[high]` `[bad_spec]` Defined closed successful and failed readiness tuples so failure fields cannot accompany success and null/contradictory results cannot throw.
  - `[high]` `[bad_spec]` Defined closed creation and binding tuples, including canonical identity, equivalence authorization, failure condition, and retry-field coherence.
  - `[high]` `[bad_spec]` Required failed or malformed credential results to be coherent and to dispose any returned lease exactly once without leaking cleanup failures.
  - `[high]` `[bad_spec]` Contained deterministic client and credential disposal exceptions so cleanup cannot escape or overwrite a known provider result.
  - `[high]` `[bad_spec]` Required failure category, reason, retry, and remediation to be derived as one bounded condition-compatible tuple rather than trusting independent seam fields or overrides.
  - `[high]` `[bad_spec]` Strengthened live denial and isolation to use distinct managed tenants and credentials, prove authentication, require authentication/permission denial, reject unknown credential references, and enforce an exact scenario/evidence-class map.
  - `[medium]` `[bad_spec]` Required undefined readiness capabilities to fail closed and expanded public validator/service tests beyond direct provider/profile assertions.
  - `[medium]` `[bad_spec]` Required complete upstream-derived operation projections plus deterministic content-based assembly provenance and fresh exact-count results for skip-build gates.

### 2026-10-08 — Review pass (iteration 4, patch)
- intent_gap: 0
- bad_spec: 0
- patch: 11: (high 3, medium 8, low 0)
- defer: 3: (high 0, medium 3, low 0)
- reject: 8: (false 8)
- findings:
  - `[high]` `[patch]` `ForgejoHttpApiClient.CreateRepositoryAsync` treats HTTP 400 and 422 like 409 and can return equivalent success after a later GET. The create matrix admits observation only for a conflict response.
  - `[high]` `[patch]` `ReconcileExistingRepositoryAsync` calls `TryReadRepositoryIdentity` with `requirePolicyEvidence: false` and returns equivalent success without `default_branch`. The conflict acceptance criterion requires the complete identity and policy before equivalence. Same claim as the edge-case default-branch and policy rows.
  - `[medium]` `[patch]` `TryReadRepositoryIdentity` never compares `owner.login` with `target.Owner`. The create/bind acceptance criterion requires exact owner evidence. Same claim as the edge-case owner row.
  - `[false]` `[reject]` Archived repositories are not rejected. The Story 3.12 identity contract is name, id, visibility, default branch, permission, and protection; archived is not part of it.
  - `[false]` `[reject]` Bind contents permission checks Forgejo `permissions.pull`. Push is a Story 3.13 commit concern, which this intent leaves untouched.
  - `[medium]` `[patch]` `GetReadinessAsync` returns `NativeRuntimeUnavailable` before `/user` or `/version`, so create, bind, and branch readiness fail when the LibGit2Sharp build string is absent. Authentication must be proved before version, and an unavailable Story 3.13 operation must not reject a Story 3.12 capability.
  - `[false]` `[reject]` A base URL without a trailing slash does not drop the path segment. `ForgejoAuthorizedBaseUrl.TryCanonicalize` appends `/` before the client is built.
  - `[medium]` `[defer]` Native stage and commit can label a cancellation after advertisement bytes are read as `CancellationBeforeDispatch`, and `ToProviderOperationFailure` maps that condition to a retryable transient failure. Story 3.13 owns file and commit transport.
  - `[medium]` `[defer]` `ForgejoHttpApiClient.Operations` uses one process-wide `SemaphoreSlim` and can record `transportInvoked` before receive-pack returns. Story 3.13 owns that transport.
  - `[false]` `[reject]` Repeated `AddFoldersProviderReadiness` does not throw, and family resolution keeps the first non-Forgejo provider. `RepeatedCompositionMapsPreRegisteredConcreteGitHubProviderExactlyOnce` calls readiness twice, and `CanonicalForgejoResolutionWinsWithoutChangingOtherProviderFirstMatch` keeps the custom provider.
  - `[false]` `[reject]` A throw from `GetReadinessAsync` does not escape the public port. `DiscoverCapabilitiesAsync` catches it and returns `forgejo_observation_cancelled` or `forgejo_server_unavailable`.
  - `[medium]` `[defer]` Commit confirmation compares object ids with `OrdinalIgnoreCase` and does not rewrite them to one hex form. Story 3.13 owns commit confirmation.
  - `[false]` `[reject]` The default `IForgejoApiClient` file, commit, and status methods are not the production path. `ForgejoHttpApiClient.Operations` overrides all three.
  - `[false]` `[reject]` `RepositoryProvisioningProcessManager` returns `ContextMismatch` for a non-`Execute` admission. That is the unchanged Story 3.14 gate; provider replay stays on the Forgejo provider.
  - `[medium]` `[patch]` Public readiness tests admit target-permission `Partial` only for repository creation. Binding and branch/ref requests with that same posture are untested, so deleting those arms would still leave the creation tests green.
  - `[medium]` `[patch]` Forgejo version and base-URL alias tests cover only the missing sentinel. A shared safe alias, a conflicting alias, and a malformed alias are untested.
  - `[medium]` `[patch]` `BindAsync` reauthorizes before the provider call and again before append, but every binding-gate authorization double returns Allowed, so deleting both checks would still pass.
  - `[medium]` `[patch]` `MapProviderConflict` distinguishes `idempotency_conflict` and `idempotency_key_expired`, but the binding-gate conflict case only sends `provider_conflict` and expects `RepositoryConflict`.

## Design Notes

Forgejo reuses the provider-neutral authorized target and result records, but its HTTP status, version, redirect, permission, and branch-protection evidence stays Forgejo-private. A create conflict permits one read-only identity check; that observation can prove equivalence or conflict but never authorizes a second mutation.

For this story, deployed composition means production service registration resolves the canonical `IGitProvider` to `ForgejoProvider`, backed by the configured credential resolver, target resolver, and named HTTP factory, and the same composition can execute against the real Forgejo transport in the operator lane. Story 3.14 retains subscription, scheduling, reconciliation, and terminal folder-state ownership; Story 3.13 retains file mutation, commit, and status behavior.

Patch findings carried into re-derivation: reject null evidence without throwing; validate canonical identity on `ExistingEquivalent`; map every new failure at the public provider boundary; reject dot-segment protection names and all unsafe redirects; catch body-stream transport failures; use the selected provider rather than a hard-coded GitHub cancellation reason; and add direct assertions for binding identity, visibility, throwing resolvers, reserved tenant, and zero-call ordering.

Iteration-2 patch findings carried into re-derivation: validate the complete `/user` JSON shape and map read-only transport failures as unavailable; allow exact replay of every fresh-operation failure code; cross-check every successful client result against target equivalence authorization and expected identity; make credential-bearing client disposal non-hanging; include `/user` in contract-operation coverage; test both replay equivalence values and all conflict guards; prove throwing/null credential seams, discovery boundaries, readiness/binding disposal, missing base URL, and revalidation reason codes; and distinguish live-provider observations from hermetic boundary scenarios in the archived report.

Iteration-3 patch findings carried into re-derivation: fix the live conflict scenario to use one repository request/id and execution-time freshness; fail SDK/build fallbacks closed on unproved stale assemblies; synchronize the nightly gate's expected count with its conformance test; test unknown-length oversized response streaming, successful credential-lease disposal, optional unprotected refs, embedded dot-segment protection names, and exact readiness limits/evidence; and contain every manifest artifact path inside the repository. The deferred service-account end-to-end route remains a separate provider-binding concern and must not weaken the Story 3.12 user-delegated path.

Iteration-4 patch findings carried into re-derivation: construct preserved implementation-type descriptors without recursive service resolution; explicitly document which custom Forgejo factory shapes are detectable and supported; test successful replay fidelity for both equivalence dispositions, unauthorized conflict with missing/false expected identity, post-conflict observation failures, binding live-version mismatch, creation permission failure after a successful response, the real CommitStatus readiness path, and disposal failures. Keep live repository deletion out of this story because the intent assigns file/commit/status and orchestration to later stories, and do not inflate a hermetic boundary assertion into a live-provider observation.

## Verification

**Commands:**
- `dotnet build tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj --configuration Debug -m:1` -- expected: zero warnings/errors.
- `tests/Hexalith.Folders.Tests/bin/Debug/net10.0/Hexalith.Folders.Tests -class Hexalith.Folders.Tests.Providers.Forgejo.ForgejoProviderTests -class Hexalith.Folders.Tests.Providers.Forgejo.ForgejoHttpApiClientTests -class Hexalith.Folders.Tests.Providers.Forgejo.ForgejoManifestAndDriftTests -class Hexalith.Folders.Tests.Providers.Forgejo.ForgejoDependencyGuardTests` -- expected: all focused tests pass.
- `dotnet build tests/Hexalith.Folders.Workers.Tests/Hexalith.Folders.Workers.Tests.csproj --configuration Debug -m:1` and run its built assembly -- expected: provisioning handoff/restart tests pass.
- `pwsh ./tests/tools/run-provider-error-docs-gates.ps1 -SkipRestoreBuild` -- expected: metadata-only provider catalog gate passes.
- `tests/Hexalith.Folders.Contracts.Tests/bin/Debug/net10.0/Hexalith.Folders.Contracts.Tests -class Hexalith.Folders.Contracts.Tests.Deployment.ScheduledDriftAndPolicyWorkflowConformanceTests` -- expected: nightly gate and conformance counts stay synchronized.
- `pwsh ./tests/tools/run-nightly-drift-gates.ps1 -SkipRestoreBuild` -- expected: eight current-source Forgejo drift tests pass and sanitized reports are regenerated.
- `dotnet build Hexalith.Folders.slnx --configuration Debug -m:1` -- expected: zero warnings/errors.
- `git diff --check` -- expected: clean.
