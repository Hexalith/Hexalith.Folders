---
title: 'Adopt EventStore admission and subscription-mapping seams'
type: refactor
ticket: '10'
created: '2026-12-06'
status: built
baseline_revision: '70dabc25393506c9c18360b38229f85d3d7d2521'
route: full
route_source: auto
risk: high
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 0
context:
  - docs/contract/authorization-matrix.md
  - docs/adrs/0001-folder-domain-processor-persistence.md
  - docs/operations/folder-permission-projection-recovery.md
  - _bmad-output/implementation-artifacts/11-2-platform-prerequisite-api-availability.yaml
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R1, R2, R3, R4, R5, R6, R7, R8

**Problem:** `Hexalith.Folders.Server` hand-rolls `/process` admission and `IDomainProcessor` dispatch instead of routing through EventStore 6.0's `IDomainServiceAdmissionStage` and `DomainServiceRequestRouter`, duplicates `/query` policy registration, and omits CloudEvents header forwarding, `Dapr:DeclarativeSubscriptions` gating, and durable marker admission for its existing `MapEventStoreDomainEvents()` subscription. `Hexalith.Folders.Workers` also maps `MapSubscribeHandler()` without checking `Dapr:DeclarativeSubscriptions`.

**Approach:** Move Server `/process` admission and 6-layer authorization into a scoped `IDomainServiceAdmissionStage` invoked by `DomainServiceRequestRouter.ProcessAsync`, delete manual processor dispatch and duplicate `/query` policy wiring, harden Server's existing `MapEventStoreDomainEvents()` host plumbing, and guard Workers' `MapSubscribeHandler()` with `Dapr:DeclarativeSubscriptions`.

**Decision (Option C — Workers `/tenants/events`):** Keep `FoldersWorkersModule.MapFoldersTenantEvents()` (35 lines) intact as a documented pinned exception preserving `deadletter.tenants.events`, `200 OK` on unknown tenant events, and `500` on invalid payloads. Do not monkey-patch `TopicAttribute` against `DomainRouteCatalogSidecarMetadata` or drop `deadletter.tenants.events`; record the upstream `Hexalith.EventStore` prerequisites (`DeadLetterTopic` support, public subscriber-host CloudEvents forwarding, worker skip policy).

## Boundaries & Constraints

**Always:**
- Preserve 6-layer authorization order (`JwtValidation` -> `EventStoreClaimTransform` -> `TenantAccessFreshness` -> `FolderAcl` -> `EventStoreValidator` -> `DaprDenyByDefaultPolicy`) before touching state, repositories, files, caches, or audit data.
- Preserve exact non-disclosing Problem Details shapes (401/400/403/404/503/501/500), `X-Hexalith-Authorization-Denial: v1`, and deterministic `finally` teardown of receipt, actor-sequence, authorization-result, and initial-authorization scopes.
- Keep one C# type per `.cs` file and update `scripts/pd10-v2-story-owned-paths.txt` plus the active PD10 manifest (`_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml`) in lockstep.
- Preserve `ProvisionFolder` guardrails, REST v1/v2 parity, lifecycle determinism, and all Workers `/tenants/events` and `/folders/events` behavior.

**Never:**
- Touch product projections (Epics 4, 6, 10, 12; Story 11.14), blocked `G6-eventstore-auth-transport` helpers (Story 11.6), or FrontComposer/client/UX work (Stories 11.11, 11.12, 11.19).
- Modify `FoldersWorkersModule.MapFoldersTenantEvents()`, `MapFoldersSemanticIndexingEvents()`, production Dapr/observability YAML, or `docs/operations/folder-permission-projection-recovery.md`.
- Edit immutable historical PD10 manifests (`generated-v2-conformance-set-2026-09-17.yaml`, `story-12-2-v2-source-requalification-pending.yaml`), `docs/contract/authorization-matrix.md`, or `references/Hexalith.Builds`.

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----|----------|--------------|---------------------------|----------------|
| R2 | Authorized `/process` | Valid receipt, envelope, 6-layer allow | `DomainServiceRequestRouter.ProcessAsync` runs `FoldersDomainAuthorizationAdmissionStage` then keyed `IAsyncDomainProcessor` (`"folders"`) -> `200 OK`; scopes disposed in `finally` | None |
| R2, R7 | Denied `/process` | Invalid receipt, malformed envelope, reserved actor, or denied auth | Admission stage throws `FoldersDomainAdmissionDeniedException` before processor; scopes disposed in `finally` | Unchanged 401/400/403/404/503 Problem Details + `X-Hexalith-Authorization-Denial: v1` |
| R2, R7 | Processor cardinality | Authorized command with 0 or >1 processors | Admission runs first; cardinality fails only after allow | `501` (0) or `500` (>1) exact titles |
| R2, R7 | Mid-processor ACL denial | Processor throws `OrganizationAclAuthorizationDeniedException` | Scopes disposed in `finally` | `FolderAuthorizationDenialMapper.ToHttpResult(..., trustedEventStoreInvocation: true)` |
| R2 | Freeze / `ProvisionFolder` | `FreezeMutations=true` or `ProvisionFolder` command | Short-circuits before `DomainServiceRequestRouter` | `503` denial transport or `FolderProvisioningService.ProcessAsync` |
| R2, R7 | Server & Workers subscriptions | CloudEvent JSON (`pubsubname` + attributes); `Dapr:DeclarativeSubscriptions` toggle | Server forwards all 6 `cloudevent.*` headers and uses Dapr marker store outside Dev; both hosts skip `MapSubscribeHandler()` when declarative | Server refuses mismatched headers outside Dev |

</frozen-after-approval>

## Code Map

- `src/Hexalith.Folders.Server/Authorization/FoldersDomainAuthorizationAdmissionStage.cs` -- New `IDomainServiceAdmissionStage` running receipt, envelope, command mapping, actor admission, actor-sequence scope, 6-layer auth, and initial-auth scope entry.
- `src/Hexalith.Folders.Server/Authorization/FoldersDomainAdmissionScope.cs` -- New scoped disposable tearing down initial-auth, authorization-result, actor-sequence, and receipt scopes in reverse order.
- `src/Hexalith.Folders.Server/Authorization/FoldersDomainAdmissionDeniedException.cs` -- New internal exception carrying HTTP `IResult` denial across `DomainServiceRequestRouter.ProcessAsync`.
- `src/Hexalith.Folders.Server/FoldersDomainServiceRequestHandler.cs` -- Thin `/process` boundary delegating to `DomainServiceRequestRouter.ProcessAsync` + `FoldersDomainAdmissionScope`.
- `src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs` (L150-L157) -- Register `AddEventStoreDomainAdmissionStage<FoldersDomainAuthorizationAdmissionStage>()` and `TryAddScoped<FoldersDomainAdmissionScope>()`.
- `src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs` (L104-L127) -- Remove duplicate `.RequireEventStoreDomainServicePolicy("/query")` (L110-L113).
- `src/Hexalith.Folders.Server/FoldersServerHostComposition.cs` (L31-L152) -- Wire CloudEvents `pubsubname` + 6-header forwarding, `Dapr:DeclarativeSubscriptions` guard on `MapSubscribeHandler()`, and non-Dev `AddDaprEventStoreDomainEventMarkerStore()`.
- `src/Hexalith.Folders.Workers/FoldersWorkersHostComposition.cs` (L44-L55) -- Guard `MapSubscribeHandler().RequireEventStoreChannel()` with `Dapr:DeclarativeSubscriptions`.
- `tests/Hexalith.Folders.Server.Tests/` (`FoldersDomainServiceRequestHandlerTests.cs`, `ServerEndpointRegistrationTests.cs`, `Pd10RuntimeProblemVocabularyConformanceTests.cs`) & `tests/Hexalith.Folders.Workers.Tests/` (`WorkersHostSecurityEnrollmentTests.cs`, `WorkersTenantEventTests.cs`) -- Admission stage, Problem-site inventory, CloudEvents forwarding, and declarative-subscription tests.
- `scripts/pd10-v2-story-owned-paths.txt` & `scripts/generate-pd10-v2-conformance-set.py` -- Active PD10 manifest closure.

## Tasks & Acceptance

**Execution:**
- [x] `src/Hexalith.Folders.Server/Authorization/FoldersDomainAdmissionDeniedException.cs`, `FoldersDomainAdmissionScope.cs`, `FoldersDomainAuthorizationAdmissionStage.cs` -- Implement `IDomainServiceAdmissionStage` and scoped teardown carrier -- Moves `/process` authorization onto EventStore's pinned admission seam.
- [x] `src/Hexalith.Folders.Server/FoldersDomainServiceRequestHandler.cs`, `FoldersServerServiceCollectionExtensions.cs`, `FoldersDomainServiceEndpoints.cs` -- Register admission stage via `AddEventStoreDomainAdmissionStage<T>()`, route `/process` through `DomainServiceRequestRouter.ProcessAsync` (DI and unit-test constructor), delete manual processor dispatch and duplicate `/query` policy -- Removes obsolete local routing while preserving Problem Details and cardinality checks.
- [x] `src/Hexalith.Folders.Server/FoldersServerHostComposition.cs`, `src/Hexalith.Folders.Workers/FoldersWorkersHostComposition.cs` -- Add Server CloudEvents `pubsubname` + 6-header forwarding and non-Dev `AddDaprEventStoreDomainEventMarkerStore()`; guard `MapSubscribeHandler()` with `Dapr:DeclarativeSubscriptions` on both hosts -- Aligns Server's `MapEventStoreDomainEvents()` with EventStore 6.0 while preserving Workers' Option C exception.
- [x] `tests/Hexalith.Folders.Server.Tests/`, `tests/Hexalith.Folders.Workers.Tests/` -- Update `Pd10RuntimeProblemVocabularyConformanceTests` Problem-site counts and add tests for `IDomainServiceAdmissionStage` registration/routing/scope-teardown, Server CloudEvents forwarding & marker store, and declarative subscription gating -- Proves all matrix cases and parity.
- [x] `scripts/pd10-v2-story-owned-paths.txt`, `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` -- Add new Server files in ordinal sort order and regenerate manifest via `python3 scripts/generate-pd10-v2-conformance-set.py` -- Keeps `Pd10ConformanceSetTests` green.

**Acceptance Criteria:**
- R2, R4, R7: WHEN `POST /process` executes on Server, the system shall run `FoldersDomainAuthorizationAdmissionStage` via `DomainServiceRequestRouter.ProcessAsync` before invoking the keyed `IDomainProcessor`/`IAsyncDomainProcessor`, preserving all denial status codes, Problem Details, `X-Hexalith-Authorization-Denial: v1`, and scope teardown.
- R2, R5, R6: WHEN Server and Workers subscription plumbing is inspected, Server shall forward all 6 CloudEvent headers, register `AddDaprEventStoreDomainEventMarkerStore()` outside Development, and guard `MapSubscribeHandler()` with `Dapr:DeclarativeSubscriptions`; Workers shall guard `MapSubscribeHandler()` with `Dapr:DeclarativeSubscriptions` and preserve `MapFoldersTenantEvents()` (`deadletter.tenants.events`) and `/folders/events`; no product projections shall be added.
- R1, R3, R8: WHEN contract and conformance suites run, `Pd10ConformanceSetTests`, `Pd10RuntimeProblemVocabularyConformanceTests`, `DaprPolicyConformanceTests`, and `ProductionObservabilityConformanceTests` shall pass without modifying immutable manifests.

## Implementation Notes

- **Server `/process` admission & router seam:** Implemented `FoldersDomainAuthorizationAdmissionStage : IDomainServiceAdmissionStage`, `FoldersDomainAdmissionScope` (ambient `AsyncLocal` active-scope slot + reverse-order idempotent teardown), and `FoldersDomainAdmissionDeniedException`. `FoldersDomainServiceRequestHandler` routes both DI-hosted and direct unit-test calls through `DomainServiceRequestRouter.ProcessAsync`, preserving non-cancelable commit/native-task finalization boundaries, blank/non-`"folders"` domain handling, 501/500 cardinality checks after allow, and exact Problem Details + `X-Hexalith-Authorization-Denial: v1` transport.
- **Subscription plumbing:** Hardened Server's existing `MapEventStoreDomainEvents()` with `pubsubname` + 6-header CloudEvents forwarding, non-Development `AddDaprEventStoreDomainEventMarkerStore()`, and `Dapr:DeclarativeSubscriptions` gating on `MapSubscribeHandler()`. Guarded Workers' `MapSubscribeHandler()` with `Dapr:DeclarativeSubscriptions` while keeping `MapFoldersTenantEvents()` (`deadletter.tenants.events`) and `MapFoldersSemanticIndexingEvents()` intact per Option C.
- **Upstream `Hexalith.EventStore` prerequisites for retiring Workers' local `MapFoldersTenantEvents()`:** (1) `DeadLetterTopic` support in `EventStoreDomainEventsOptions` / `MapEventStoreDomainEvents()` / `DomainRouteCatalogSidecarMetadata`, (2) public `UseCloudEventPubSubNameForwarding()` (or subscriber-host middleware helper), and (3) supported unknown-event skip policy for worker hosts without a domain-service route catalog.
- **Verification:** `python3 scripts/generate-pd10-v2-conformance-set.py` exited 0; Debug source builds (`HexalithEventStoreVersion=6.0.0`) passed with 0 warnings / 0 errors for all four verification projects; post-patch suites passed (`Server.Tests`: 1993 passed / 0 failed / 11 pre-existing explicit-filter skips; `Workers.Tests`: 228 passed; `Contracts.Tests`: 720 passed; `IntegrationTests`: 904 passed). Solution-level `Hexalith.Folders.slnx` and `Hexalith.Folders.Tests` remain blocked by a pre-existing workspace submodule mismatch (`references/Hexalith.FrontComposer/Directory.Build.targets:88` has no qualification for EventStore `6.0.0`).

## Plan Change Log

## Review Triage Log

### Pass 1 (`quick`) — verdicts: high=2, medium=2, low=0, false=1, maybe-false=0

| # | Location | Verdict | Route | Evidence & Action |
|---|----------|---------|-------|-------------------|
| 1 | `references/Hexalith.Builds` | `false` | reject | Refuted by `git show --stat 70dabc25`: CI/CD commit `70dabc25` advanced the gitlink to `2a7c8063` while the pre-existing submodule working tree stayed at `0ac0eaa5`; this change did not modify `references/Hexalith.Builds`. |
| 2 | `src/Hexalith.Folders.Server/FolderDomainProcessor.cs` (L1740–L1748), `FoldersDomainServiceRequestHandler.cs` (L56–L77, L132–L135), `FoldersDomainAdmissionScope.cs` | `high` | `patch` | Verified race window between `ProcessCommitWorkspaceAsync` L1741 and `DomainServiceRequestRouter` post-processor cancellation checks, plus null/mismatched `HttpContext.RequestServices` lookup in direct-constructor or HttpContext-less calls. Patch: track current scope in an internal `AsyncLocal` slot on `FoldersDomainAdmissionScope` and record `CommitWorkspace` `DomainResult` unconditionally after `CommitAsync`. |
| 3 | `src/Hexalith.Folders.Server/FolderDomainProcessor.Native.cs` (L52–L74, L98–L101, L127–L140, L156–L168) | `high` | `patch` | Verified post-finalization `IdempotencyConflict` return (L65) and all 4 rejection catch blocks (L165–L168) omit `RecordFinalizedDomainResult`, allowing late callback cancellation in `DomainServiceRequestRouter` to strand rejections after `BeginNativeTaskFinalization`. Patch: record via `FoldersDomainAdmissionScope.RecordCurrentFinalizedResult` on every return path when `finalizationStarted` is true. |
| 4 | `src/Hexalith.Folders.Server/FoldersDomainServiceRequestHandler.cs` (L142–L211), `FoldersDomainAuthorizationAdmissionStage.cs` (L256–L273) | `medium` | `patch` | Verified DI mode throws unhandled `InvalidOperationException` on non-`"folders"` or blank `command.Domain` (regressing `FolderDomainProcessor.cs:140` `UnsupportedCommandType` rejection) and diverges from direct-constructor mode. Patch: validate `command.Domain` via `IsProcessEvidence` in `TryValidateProcessEnvelope`, return `DomainServiceAdmissionResult.Rejected` with `UnsupportedCommandType` after auth allow for non-`"folders"` domain, and key temporary router registrations strictly under `FoldersServerModule.DomainName`. |
| 5 | `src/Hexalith.Folders/Authorization/FolderActorSequenceScope.cs` (L62–L75), `OrganizationActorSequenceScope.cs` (L62–L75) | `medium` | `patch` | Verified `SlotScope.Dispose()` and `SlotLease.Dispose()` lack `_disposed` and `ReferenceEquals` ownership guards, allowing double-dispose to clobber newer scopes. Patch: add `_disposed` and `ReferenceEquals` ownership checks matching `ProcessInitialAuthorizationScope`. |

## Design Notes

- **Denial transport across `DomainServiceRequestRouter`:** `IDomainServiceAdmissionStage.EvaluateAsync` returns only `Accepted()` or `Rejected(...)` (HTTP 200 wire rejection). `DomainServiceRequestRouter.EvaluateAdmissionStageAsync` records OTel activity `"eventstore.domain.admission.stage"` and rethrows non-`UnauthorizedAccessException` exceptions unmodified before processor lookup, so throwing `FoldersDomainAdmissionDeniedException(IResult)` preserves exact 401/400/403/404/503 Problem Details and `finally` teardown via `FoldersDomainAdmissionScope`.
- **Direct unit-test compatibility:** `FoldersDomainServiceRequestHandler`'s direct-construction overload builds a minimal scoped `IServiceProvider` containing `[FoldersDomainAuthorizationAdmissionStage]` and the supplied processor(s) so unit tests and production hosts run the identical `DomainServiceRequestRouter.ProcessAsync` path, with 0/>1 processor cardinality checked only after admission accepts.

## Verification

**Commands:**
- `dotnet restore Hexalith.Folders.slnx -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=6.0.0` -- expected: succeeds cleanly
- `dotnet build Hexalith.Folders.slnx -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=6.0.0` -- expected: 0 warnings, 0 errors
- `python3 scripts/generate-pd10-v2-conformance-set.py` -- expected: manifest updated deterministically
- `dotnet test --project tests/Hexalith.Folders.Server.Tests/Hexalith.Folders.Server.Tests.csproj -c Debug --no-build` -- expected: all pass
- `dotnet test --project tests/Hexalith.Folders.Workers.Tests/Hexalith.Folders.Workers.Tests.csproj -c Debug --no-build` -- expected: all pass
- `dotnet test --project tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj -c Debug --no-build` -- expected: all pass (incl. `Pd10ConformanceSetTests`, `DaprPolicyConformanceTests`, `ProductionObservabilityConformanceTests`)
- `dotnet test --project tests/Hexalith.Folders.IntegrationTests/Hexalith.Folders.IntegrationTests.csproj -c Debug --no-build` -- expected: all pass
