---
ticket: 6
status: in-progress
type: "feature"
baseline_revision: "ebefb2836d5debe6735b60d070d805cee55168c5"
blocked_at: "2026-12-08"
blocked_reason: "EventStore Gateway and release maintainers must publish exact artifacts with production proof of current Folders authorization before admission or disposition disclosure, including direct Gateway ingress, and explicitly approve Folders consumption and runtime pinning. Tracking: https://github.com/Hexalith/Hexalith.EventStore/issues/441. Return the qualified handoff to Jérôme for adoption."
---

# Story 12.6 · Implement durable all-mutations idempotency and expired-key precedence

## Intent

Every mutation to use durable tenant-scoped idempotency with unambiguous expiry precedence.

## Canonical acceptance criteria

**Given** Story 12.1 supplies durable Folder/Organization state and the approved EventStore admission/retention design is available
**When** any generated Contract Spine mutation receives a new, live-equivalent, live-different, expired-equivalent, or expired-different key—or any read receives an idempotency key
**Then** exactly one eligible intent executes; live equivalent returns the same logical result, live different returns canonical conflict, every expired case returns `idempotency_key_expired` before protected work regardless of intent, and reads return `idempotency_key_not_allowed`
**And** durable consumed-key evidence survives result compaction, host restart, clock boundaries/rollback, concurrency races, and state drift without retaining or revealing protected prior intent
**And** every mutation/read cell is generated from the current C13 denominator and proves authorization-before-disclosure, tenant isolation, conflict/expiry precedence, unavailable/corrupt state, timeout/crash windows, no duplicate provider/event/file/commit/audit effects, and metadata-only leakage exclusion
**And** no in-memory, fake, seed, unavailable, NoOp, safe-empty, source-text-only, or component-only evidence can close OQ8 or this story.

**Given** reservation, pending, recoverable, unknown, terminal, and expired admission states are exercised across supported replicas
**When** hosts or sidecars restart, records compact, or concurrent requests race
**Then** EventStore-owned admission state, fencing, checkpoints, and minimal expired tombstones converge without resurrecting a consumed key
**And** OQ8 runtime evidence is produced after Story 12.6 rather than being treated as its prerequisite.

**Given** the version-2 execution manifest
**When** Story 12.6 is scheduled at rank 21
**Then** accepted-terminal `OQ8-DESIGN`, not `OQ8-EVIDENCE`, is its design prerequisite
**And** rank-50 `OQ8-EVIDENCE` follows Story 12.6.

**Execution model:** Story 12.6 retains its ratified cross-repository parent ID. Delivery assigns the following bounded slices and does not treat component-only completion as parent closure.

**Single-session slices:**

- `12.6-A` — Implement EventStore admission record states, partitioning, fencing, and trusted descriptor contract.
- `12.6-B` — Implement live-equivalent/live-conflicting replay and current-authorization revalidation.
- `12.6-C` — Implement expiry precedence, tombstone compaction, monotonic-time behavior, and retention boundaries.
- `12.6-D` — Integrate generated v2 mutation descriptors and read-side key rejection across Folders.
- `12.6-E` — Prove restart, multi-replica race, crash-window, duplicate-effect, and OQ8 evidence scenarios.

## Lifecycle provenance

- Tracker status: `in-progress`
- Manifest lifecycle snapshot: `in-progress`
- Manifest execution authorization: `held`
- Finishing a linked correction is not completion of this story. This plan migration does not authorize or certify work.

## Requirement trace

- R1 (FR11) — see the canonical criteria and original evidence below.
- R2 (FR18) — see the canonical criteria and original evidence below.
- R3 (FR24) — see the canonical criteria and original evidence below.
- R4 (FR29) — see the canonical criteria and original evidence below.
- R5 (FR32) — see the canonical criteria and original evidence below.
- R6 (FR37) — see the canonical criteria and original evidence below.
- R8 (FR41) — see the canonical criteria and original evidence below.
- R9 (FR42) — see the canonical criteria and original evidence below.
- R10 (FR44) — see the canonical criteria and original evidence below.
- R12 (FR58) — see the canonical criteria and original evidence below.

## Original build record

- Source artifact: `spec-12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence-2.md`
- Historical build record status: `in-progress`

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** EventStore admission can disclose replay, conflict, or expiry before Folders' layered authorization. Canonical intent, C13 checks, durable Folders state, and production evidence remain incomplete.

**Approach:** Complete approved OQ8 behavior across Folders and its released EventStore dependency. Build independent contract and authorization work first; final integration waits for Story 12.1 and package authority.

## Boundaries & Constraints

**Always:** Authorize and validate before admission/disclosure; recheck replay authority. EventStore owns tenant/key admission, fencing, expiry, and tombstones. At `now >= expiresAt`, either intent returns identical metadata-only `idempotency_key_expired` without repeating domain, provider, file, Git, projection, audit, or task effects. Retain mutation results 24 hours, commit results seven calendar years, and tombstones for tenant lifetime plus 400 days. Generate C13 from the Spine. Keep OQ8 open until production evidence and approvals pass.

**Never:** Treat source-only evidence or fake state as production proof; add a Folders ledger; trust public extensions as descriptor authority; hand-edit generated outputs; update a pin without release authority; or close Story 12.1/3.10 here.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
| --- | --- | --- | --- |
| New/live | Authorized key; same/different intent | One execution; replay/conflict | No prior-intent leak or repeat effect |
| Expired | Either intent at/after expiry | Same 409; CLI 76; MCP expired kind | Nonretryable; use new key |
| Denied | Revoked or wrong authority | Deny before key disposition; ledger unchanged | Metadata-only denial |
| Unavailable | Corrupt/legacy store or unknown outcome | Fail closed or reconcile read-only | Never execute as fresh |
| Read | Any generated read with a key | Reject before source/query access | `idempotency_key_not_allowed` |

</frozen-after-approval>

## Code Map

- `references/Hexalith.EventStore/_bmad-output/implementation-artifacts/4-8-eventstore-oq8-platform-evidence.yaml` — source-only handoff; `SubmitCommandHandler` admits before routing.
- `src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs`, `FoldersDomainServiceRequestHandler.cs` — keyed submits, late authorization, scattered read guards.
- `src/Hexalith.Folders.EventStore/FoldersCanonicalIntentBuilder.cs`, `FoldersIdempotencyIntentAdapterCatalog.cs` — descriptor construction and 13 adapters for 14 mutations.
- `src/Hexalith.Folders/Aggregates/Folder/IFolderRepository.cs`, `src/Hexalith.Folders/Aggregates/Organization/IOrganizationAclRepository.cs` — process-local state; Story 12.1 owns replacement.
- `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml`, `hexalith.folders.v2.yaml`, `tests/tools/parity-oracle-generator/Program.cs` — Spine and matrix gates.

## Tasks & Acceptance

**Execution:**
- [ ] `references/Hexalith.EventStore/_bmad-output/implementation-artifacts/4-8-eventstore-oq8-platform-evidence.yaml`, `Directory.Packages.props`, `_bmad-output/initiative-folders/planning-story-manifest.yaml` — gate runtime on accepted package release and Story 12.1.
- [ ] `src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs`, `FoldersDomainServiceRequestHandler.cs`, `FolderAuditEndpointFilter.cs` — authorize before gateway admission, restrict direct gateway ingress, recheck execution, and avoid replay audit mutation; test denial/disposition.
- [ ] `src/Hexalith.Folders.EventStore/FoldersCanonicalIntentBuilder.cs`, `src/Hexalith.Folders.EventStore/MutateFilesIdempotencyIntentAdapter.cs`, `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml`, `hexalith.folders.v2.yaml` — reject duplicate JSON/untrusted scope; align behavior fields across both Spines and adapters; test equivalence.
- [x] `src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs`, `Pd10V2CandidateCompatibilitySeam.cs` — reject keys across generated reads before source access; test effective permissions.
- [x] `tests/tools/parity-oracle-generator/Program.cs`, `tests/fixtures/parity-contract.schema.json`, `docs/contract/idempotency-and-parity-rules.md` — require key, tier, errors, and five behavior cells; document all rows; regenerate SDK/C13.
- [ ] `src/Hexalith.Folders.Server/FolderRepositoryStartupAssertion.cs`, `FoldersServerServiceCollectionExtensions.cs`, `src/Hexalith.Folders/Aggregates/Organization/IOrganizationAclRepository.cs` — after Story 12.1, require durable Production state and retire fingerprint authority.
- [ ] `tests/Hexalith.Folders.IntegrationTests/`, `tests/Hexalith.Folders.Server.Tests/`, `docs/exit-criteria/oq8-idempotency-evidence.yaml` — prove generated matrix, restart, multi-host races, expiry, failures, leakage, and persisted state; bind dated approvals.

**Acceptance Criteria:**
- Given generated operations, when contract/runtime gates run, then mutations have trusted keyed behavior and reads reject keys before work.
- Given retry, conflict, expiry, or denied authority, when admission is evaluated, then approved public results preserve privacy and effects occur at most once.
- Given restart, concurrent hosts, compaction, or corrupt state, when production tests run, then persisted state proves one execution or safe denial.
- Given Story 12.1 and package authority, when final evidence is reviewed, then C13, OQ8 digest, and dated owner decisions support closure; otherwise Story 12.6 stays open.

## Implementation Notes

- Direct historical v1 REST mutations now pass `HistoricalMutationAuthorization` in `V1Only` and `Coexistence` before route handlers can call `IEventStoreGatewayClient.SubmitCommandAsync`. The 14 mutation routes resolve through `Pd10ProtectedOperationCatalog.TryResolveHistorical`; unrecognized mutating v1 routes fail closed. `CreateRepositoryBackedFolder` receives tenant authorization, bounded body-folder extraction, then folder-scoped authorization before admission, matching `RepositoryBackedFolderCreationService.CreateAsync` operation scope. V2 internal historical dispatch bypasses this duplicate check; `V2Only` still retires external v1 before lookup. The v2 `Pd10V2CandidateCompatibilitySeam.AuthorizeAsync` path now uses the extracted `folderId` for layered folder authorization before historical gateway dispatch. For an unknown-length body it first establishes tenant authority, buffers within the input limit, then reevaluates folder authority before the executor audits its final decision. Focused known- and unknown-length denial tests verify that the historical handler is not invoked.
- Folders canonical adapters now include a versioned SHA-256 option over declared domain-semantic payload fields in addition to the Spine field projection. This distinguishes behavior-affecting fields omitted from the historical field list, including release reason, explicit null versus omission, and repository branch-policy details, while identical file semantics with different transport operation, evidence, observed length, or retry metadata remain equivalent. The public one-entry folder ACL adapter rejects multi-entry batches rather than hashing only the first entry. `CreateRepositoryBackedFolder` now uses the v2 Spine key `branch_ref_policy.repository_binding_id`; its public-payload `credentialScopeClass` no longer selects trusted credential scope.
- A direct submit to EventStore outside Folders REST still reaches `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Pipeline/SubmitCommandHandler.cs` admission at lines 74-124 before `RouteCommandAsync` at lines 287-293 invokes Folders `/process`. Folders' `FoldersDomainServiceRequestHandler.ProcessAsync` can reauthorize execution but cannot reorder that upstream disposition. Global pre-admission authorization requires the governed EventStore hook/package release: `4-8-eventstore-oq8-platform-evidence.yaml` says `handoffMode: source-only`, `releaseApproved: false`, `packageAuthority: false`, and `runtimePinAuthority: false`. Story 12.1 remains a prerequisite in `planning-story-manifest.yaml`; `FoldersServerHostComposition` still registers `InMemoryFolderRepository` for Development/Staging. No production restart, multi-host, or closure claim is made.
- The historical v1 Spine remains byte-stable at SHA-256 `3c3c668071cfaad3e6318626c03051039d00771a4d1afe29ab49df28f71ae4e2`. Adding OQ8 metadata to it fails `Pd10V2CandidateContractTests.HistoricalV1SpineRemainsByteStable`; field-list alignment there needs governed reapproval. No approval evidence or package pin was changed.
- Focused Debug Server and EventStore test assemblies build and pass. Integration test source for direct v1 denial was added, but its project build is blocked by `dotnet build tests/Hexalith.Folders.IntegrationTests/Hexalith.Folders.IntegrationTests.csproj -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:NuGetAudit=false -p:MinVerVersionOverride=1.0.0 -v:q`: CS1704 reports both packaged and source `Hexalith.Memories.Aspire`. A fresh restore stalls at `_GetAllRestoreProjectPathItems` and timed out after 35 seconds even with `--no-dependencies` and a local package source.

- 2026-10-03 resumed at `a20127cbcbea27dfc7eb5e8b2a543af54aaf0b45`: prevented endpoint audit writes for replay, conflict, expired, and unavailable admission results. `FolderTelemetryEmitter` preserves replay telemetry while excluding replay observations from audit observers; the Server regression asserts that existing audit contents remain unchanged. The central read-key guard now delegates to the existing Audit/Timeline, ProviderReadiness, OpsConsole, or Domain problem factory, preserving endpoint evidence and safe correlation without calling the handler or audit emitter.
- Trusted file/workspace/commit task scope must be a nonempty JSON string and match any envelope task scope. Create/bind repository adapters derive the fixed `provider_binding` credential scope from server policy, reject incompatible payload scope, and ignore caller extension scope. These focused fixes do not complete cross-Spine equivalence alignment or the direct EventStore pre-admission authorization gate.
- Final integration remains blocked by Story 12.1 (`backlog`, execution held) and EventStore platform handoff (`releaseApproved: false`, `packageAuthority: false`, `runtimePinAuthority: false`). The historical v1 Spine and all approval/pin records are unchanged. The production matrix and final Build review remain incomplete; Story 12.6 and OQ8 remain open.

- 2026-10-03 ingress follow-up: the adapter's duplicate-property check could be bypassed by historical HTTP handlers that deserialized and reserialized the body before admission. Shared inbound `RequestJsonOptions` now sets `AllowDuplicateProperties = false`. `FoldersRequestJsonElementConverter` also rejects duplicates case-insensitively in untyped file `inlineContent` and `streamDescriptor`, recursively including objects inside arrays, before transport validation or gateway submission. Regression tests use accepted unambiguous controls and exercise duplicate properties at every fixture object level for all current mutation routes. An inventory assertion binds those fixtures to generated C13 mutation rows; the read-key check now compares operation identities with generated C13 read rows instead of requiring a handwritten count. V2's existing raw-body discriminator validation already rejects duplicate and case-variant properties before historical dispatch.
- Included the converter in the candidate source-hash allowlist and regenerated the derived v2 conformance manifest with repository tooling. Its 224-artifact candidate still declares approval pending and production exposure disabled. These ingress tests use an in-process host and a gateway double; they establish validation-before-submission, not durable admission, restart, multi-host, or production matrix evidence. Story 12.1, released EventStore pre-admission authorization, cross-Spine reapproval, and final OQ8 evidence remain outstanding.

## Spec Change Log

## Review Triage Log

### 2026-12-08 — Folders-side continuation

Review subject: local changes on `51f628456c65c8771f41ea92b0d801ba51071794`. The original build baseline and frozen intent are unchanged.

- **Previously resolved.** Current tests pin the nested repository binding in CreateRepositoryBackedFolder, order-independent file path metadata, registered adapter canonical bytes and scopes, provisioning admission and no-touch guards, Forgejo Execute, and the archive expiry title and message. The SDK docs and generated operation inventory already include the missing expired-key guidance and mutation rows from the archived triage. The historical dirty-tree findings are unrelated and were not reproduced.
- **Patched.** C13 now checks the actual required `Idempotency-Key` HTTP header on mutations, rejects even optional key declarations on reads, and rejects valid-looking tier or equivalence changes against the previous-Spine snapshot. The regenerated snapshot adds per-operation idempotency fingerprints without changing either OpenAPI Spine, the immutable historical fingerprints, or rendered C13 bytes.
- **Patched.** The REST expiry response omits submitted task scope. The C13 mutation-route test covers the canonical response across all 14 routes with a gateway double. File mutations preserve `idempotency_admission_unavailable` as a 503 without relabeling it as a file-policy outage. These checks cover response projection, not durable admission or no-touch behavior.
- **Still blocked for closure.** The [Story 12.1 ticket](story-12-1-eventstore-backed-folder-repository-retire-noop-and-implemen-plan.md) is done, superseding the October notes about its tracker state. The [execution manifest](../../../planning-story-manifest.yaml) still holds Story 12.6 and the [EventStore OQ8 handoff](../../../../../references/Hexalith.EventStore/_bmad-output/implementation-artifacts/4-8-eventstore-oq8-platform-evidence.yaml) remains source-only without release, package, or runtime-pin authority. Production pre-admission authorization, admission before Add/Change content preparation, and the generated multi-host durable matrix remain unproven. The local corrections can be reviewed independently. Story 12.6 stays `in-progress` and [OQ8 release evidence](../../../../../docs/exit-criteria/oq8-idempotency-evidence.yaml) stays open.

## Verification

**2026-12-08 continuation results:**

- `dotnet restore Hexalith.Folders.CI.slnx -p:Configuration=Release -p:UseHexalithProjectReferences=false -p:UseNuGetDeps=true -m:1 -nr:false` and the matching `dotnet build Hexalith.Folders.CI.slnx -c Release --no-restore -m:1 -nr:false -p:UseHexalithProjectReferences=false -p:UseNuGetDeps=true` passed with zero build warnings or errors. Explicit SDK/helper regeneration passed. Independent runs reproduced the previous Spine, C13 oracle, and pending PD10 requalification receipt byte-for-byte. The OpenAPI and generated SDK files did not change.
- `pwsh -NoProfile -File tests/tools/run-contract-parity-ci-gates.ps1` passed **12/12 categories** with its report directed outside the worktree. The complete Contracts hook passed **726/726**, focused Server checks passed **239/239** including the all-mutation expiry projection and generated read-key guards, and the complete EventStore adapter assembly passed **279/279**. The focused archive, file-content, and routing integration checks passed **80/80**. Workers passed **264/264** and the Forgejo provider class passed **118/118**.
- CI-equivalent whitespace and analyzer checks and `git diff --check` passed. The broad checks exposed two pre-existing baseline issues, corrected without changing any test expectation or CI policy. A test indentation fix passed the 65-case ContextSearch suite. The UI E2E documentation now reflects the existing 68-test source inventory and passed the Contracts conformance check. The browser suite was not run for this documentation correction.
- `dotnet restore Hexalith.Folders.slnx -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0 -m:1 -nr:false` exited 1. FrontComposer rejected the sibling Builds catalog's EventStore `6.0.0` as unqualified. The local `aspire start --non-interactive --apphost src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj` exited 2 on the same qualification check. No pins or checks were changed to bypass it.
- `python3 tests/tools/run_complete_project_tests.py --project-name Hexalith.Folders.Server.Tests` did not finish in either bounded attempt. The final attempt exited 124 at 250 seconds without a complete-project summary. Focused passing Server results do not replace that lane.
- The Release-package `FolderDurabilityAcceptanceTests.AuthenticatedRepositoryShouldPersistAcrossRestartAndReplay` method was attempted with the Platform `run_owned.py` disposable launcher, the `disposable-folders-acceptance` owner, a 240-second lease and explicit Aspire integration opt-in. It exited 1 with `fixed-owner-deadline-expired` before establishing persisted-state or restart evidence. The test-owned containers and private scratch were cleaned up. Even a passing single-folder case would not establish the full production OQ8 matrix.

**Observed results (2026-10-03):**
- `pwsh tests/tools/run-contract-parity-ci-gates.ps1` passed all 12 categories after regenerating `_bmad-output/initiative-folders/generated-v2-conformance-set-2026-09-17.yaml` with `python3 scripts/generate-pd10-v2-conformance-set.py --repository-root .`.
- `dotnet tests/Hexalith.Folders.Server.Tests/bin/Debug/net10.0/Hexalith.Folders.Server.Tests.dll -class Hexalith.Folders.Server.Tests.Pd10V2ReadKeyPrecedenceTests` passed 1/1; its generated inventory loop asserted canonical 400 and no handler invocation for all 35 reads, including effective permissions.
- Focused Server authorization and EventStore adapter assemblies passed 18/18 each in the implementation run; `git diff --check` passed. The earlier full-host integration build collision was resolved by the ingress follow-up Debug source restore; the successful focused evidence is recorded below.
- Matrix audit remains open: generated read-key rejection ran, while production-path new/live, expired, denied, and unavailable cases lack the durable package, Story 12.1 repository, and persisted state-store evidence required by the frozen matrix.

**Resumed-run verification (2026-10-03):**

- Server Debug source build: zero warnings/errors; complete Server assembly: **768/768 passed**, no skips. This includes both replay-observer cases, consumed-key endpoint dispositions, all generated read-key guards, and the five repaired endpoint-evidence/correlation regressions. Commands: `dotnet build tests/Hexalith.Folders.Server.Tests/Hexalith.Folders.Server.Tests.csproj -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:NuGetAudit=false -p:MinVerVersionOverride=1.0.0 -v:q`; `dotnet tests/Hexalith.Folders.Server.Tests/bin/Debug/net10.0/Hexalith.Folders.Server.Tests.dll`.
- EventStore adapter Debug source build: zero warnings/errors; complete adapter assembly: **30/30 passed**, no skips. Commands: `dotnet build tests/Hexalith.Folders.EventStore.Tests/Hexalith.Folders.EventStore.Tests.csproj -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:NuGetAudit=false -p:MinVerVersionOverride=1.0.0 -v:q`; `dotnet tests/Hexalith.Folders.EventStore.Tests/bin/Debug/net10.0/Hexalith.Folders.EventStore.Tests.dll`.
- Broad core lane blocker: `dotnet build tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:NuGetAudit=false -p:MinVerVersionOverride=1.0.0 -v:q` failed with CS1704 because packaged/source `Hexalith.FrontComposer.Shell` assemblies collide. The audit-content regression was verified in the buildable Server lane; the broad gate was not weakened.
- Aspire baseline: `aspire start --non-interactive` timed out after 120 seconds during restore; scoped describe/cleanup confirmed no Folders AppHost running. Live production verification remains unavailable.
- Refreshed derived v2 conformance hashes with `python3 scripts/generate-pd10-v2-conformance-set.py --repository-root .` (already current; no generated diff). Contracts Debug source build passed with zero warnings/errors; `dotnet tests/Hexalith.Folders.Contracts.Tests/bin/Debug/net10.0/Hexalith.Folders.Contracts.Tests.dll -class Hexalith.Folders.Contracts.Tests.OpenApi.Pd10V2CandidateContractTests -class Hexalith.Folders.Contracts.Tests.OpenApi.Pd10ConformanceSetTests -class Hexalith.Folders.Contracts.Tests.OpenApi.AuthorizationMatrixContractTests` passed **15/15**, no skips. Generated metadata still declares approval pending and production exposure disabled. `git diff --check` passed; Git reported only its existing CRLF normalization warning for this spec.

**Ingress follow-up verification (2026-10-03):**

- Red evidence: before the serializer change, `dotnet tests/Hexalith.Folders.Server.Tests/bin/Debug/net10.0/Hexalith.Folders.Server.Tests.dll -class Hexalith.Folders.Server.Tests.MutationEnvelopeEndpointMatrixTests` failed all 14 duplicate-body mutation cases because ambiguous bodies returned 202 and reached the gateway. After enabling duplicate rejection, two file cases exposed case-variant duplicates in untyped transport JSON; the recursive converter fixed those cases.
- Debug builds for Server, EventStore adapter, and Contracts tests passed with zero warnings/errors using `dotnet build tests/<project>/<project>.csproj -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:NuGetAudit=false -p:MinVerVersionOverride=1.0.0 -v:q`, where `<project>` was `Hexalith.Folders.Server.Tests`, `Hexalith.Folders.EventStore.Tests`, or `Hexalith.Folders.Contracts.Tests`.
- `dotnet tests/Hexalith.Folders.Server.Tests/bin/Debug/net10.0/Hexalith.Folders.Server.Tests.dll -class Hexalith.Folders.Server.Tests.MutationEnvelopeEndpointMatrixTests -class Hexalith.Folders.Server.Tests.Pd10V2ReadKeyPrecedenceTests` passed **34/34**; the complete Server assembly passed **788/788**, no skips. Valid controls were accepted for every mutation fixture and both inline and stream transport; each duplicate/case-variant body returned canonical metadata-only validation error without another gateway submission. The read inventory loop rejected every generated read before authorization or source execution.
- `dotnet tests/Hexalith.Folders.EventStore.Tests/bin/Debug/net10.0/Hexalith.Folders.EventStore.Tests.dll` passed **30/30**, no skips. After `python3 scripts/generate-pd10-v2-conformance-set.py --repository-root .`, `dotnet tests/Hexalith.Folders.Contracts.Tests/bin/Debug/net10.0/Hexalith.Folders.Contracts.Tests.dll -class Hexalith.Folders.Contracts.Tests.OpenApi.Pd10V2CandidateContractTests -class Hexalith.Folders.Contracts.Tests.OpenApi.Pd10ConformanceSetTests -class Hexalith.Folders.Contracts.Tests.OpenApi.AuthorizationMatrixContractTests` passed **15/15**, no skips. The historical v1 Spine hash remains `3c3c668071cfaad3e6318626c03051039d00771a4d1afe29ab49df28f71ae4e2`.
- Aspire baseline remained unavailable: `timeout 55s aspire start --non-interactive` exited **124** during startup/restore. `aspire describe --non-interactive` found no running AppHost; `aspire stop --apphost src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj --non-interactive` confirmed no Folders AppHost running. No live production-path evidence was produced. `git diff --check` passed.

**Broad-lane recovery in the ingress follow-up (2026-10-03):**

- Resolved the earlier CS1704 source/package collisions without changing dependency pins or build policy. Both focused restores succeeded using `dotnet restore tests/<project>/<project>.csproj -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:RestoreUseStaticGraphEvaluation=true -p:NuGetAudit=false -p:MinVerVersionOverride=1.0.0 -m:1 -v:minimal`, where `<project>` was `Hexalith.Folders.IntegrationTests` or `Hexalith.Folders.Tests`. Both subsequent builds succeeded with zero warnings/errors using `dotnet build tests/<project>/<project>.csproj -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:NuGetAudit=false -p:MinVerVersionOverride=1.0.0 -v:q`. Restore/build commands were each bounded with `timeout 55s` and completed within that bound.
- `dotnet tests/Hexalith.Folders.IntegrationTests/bin/Debug/net10.0/Hexalith.Folders.IntegrationTests.dll -class Hexalith.Folders.IntegrationTests.Routing.FoldersApiRoutingModeTests -class Hexalith.Folders.IntegrationTests.ArchiveFolderProcessWiringTests -noLogo -noColor` passed **40/40**, no skips. This includes the formerly build-blocked direct-v1 authorization tests and the in-process REST-to-real-gateway archive processing path.
- `dotnet tests/Hexalith.Folders.Tests/bin/Debug/net10.0/Hexalith.Folders.Tests.dll -class Hexalith.Folders.Tests.Observability.FolderAuditObservationTests -class Hexalith.Folders.Tests.Aggregates.Folder.FolderCreationIdempotencyTests -class Hexalith.Folders.Tests.Aggregates.Folder.FolderArchiveIdempotencyTests -class Hexalith.Folders.Tests.Aggregates.Folder.FolderAccessIdempotencyTests -class Hexalith.Folders.Tests.Aggregates.Organization.OrganizationAclIdempotencyTests -noLogo -noColor` passed **99/99**, no skips.
- `pwsh -NoProfile -File tests/tools/run-contract-parity-ci-gates.ps1` passed all **12/12 categories**, including generated conformance hashes, generated client/helpers, C13 determinism, and REST/SDK/CLI/MCP parity. The report remains metadata-only; no gate was weakened.
- These are supporting in-process and domain test results. The approved durable-store production matrix, direct EventStore pre-admission authorization prerequisite, Story 12.1, cross-Spine approvals, and OQ8 closure remain incomplete. The Build workflow cannot advance to final review while those tasks and matrix rows are unmet.

**Commands:**
- `dotnet build Hexalith.Folders.slnx -c Debug` — source-reference build succeeds after the dependency gates.
- `dotnet build Hexalith.Folders.slnx -c Release` — package-only build succeeds against approved pin.
- `pwsh tests/tools/run-contract-parity-ci-gates.ps1` — generated contract and C13 gates pass.
- Build/invoke focused xUnit v3 Server, EventStore adapter, Contracts, and Integration assemblies; inspect live-sidecar persisted state.
- `git diff --check` in each owning repository — no whitespace errors.

## Prior builds

#### 12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence

- Archived source — `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence.md`
- Source baseline — `6dd0b9d89f76ffad4831806325c1849d76c6b272`

# Story 12.6: Implement durable all-mutations idempotency and expired-key precedence

Status: in-progress

## Story

As an authorized caller,
I want every mutation to use one durable tenant-scoped idempotency contract that remembers consumed keys after replay results expire,
so that retries, conflicts, restarts, concurrent replicas, and expired-key reuse can never duplicate domain or external effects.

## Acceptance Criteria

1. Given Story 12.6 begins, when Task 0 completes, then Architecture A-9/D-7, ADR-0004, C3 retention evidence, the Contract Spine, and OQ8 governance freeze one compatible design for: tenant-scoped key partitioning; canonical intent fingerprinting; reservation/pending/recoverable/unknown/terminal/expired states; replay-result retention; consumed-key tombstone retention and tenant-deletion/legal-hold disposition; digest/key-rotation/collision handling; the exact `now == expiresAt` boundary; which deterministic failures consume a key; the stable HTTP/CLI/MCP mapping for `idempotency_key_expired`; and a trusted EventStore admission API. The record includes dated Architecture, Security, and Test approval identities plus evidence version and digest. Production implementation does not guess any unresolved value.
2. Given any current or future Contract Spine mutation, when contract generation and runtime admission are evaluated, then it requires `Idempotency-Key`, declares canonical equivalence fields and one fixed retention tier, carries a server-trusted canonical intent descriptor into EventStore, and exposes both live conflict and expired-key outcomes. The canonical ledger partition is managed tenant plus opaque idempotency key; operation, canonical target identity, normalized semantic payload/options, policy version, delegated task scope, and behavior-affecting credential scope participate in intent equivalence, while correlation, authentication-token, clock, and transport-retry metadata do not. Reusing the same opaque key in another tenant is isolated.
3. Given an unexpired live record and equivalent intent, when the caller is still currently authorized, then REST, SDK, CLI, and MCP return the same logical result and replay evidence without a second aggregate execution, event, provider/readiness/credential lookup, repository or file write, Git operation, projection change, audit mutation, task scheduling action, or idempotency record. If current authorization is revoked, stale, wrong-tenant, wrong-folder, or otherwise denied, safe denial occurs before any protected replay result or key-disposition disclosure and the stored record remains intact.
4. Given an unexpired live record and different intent under the same tenant-scoped key, when the request is authorized and admitted, then it returns canonical `idempotency_conflict` before domain or external execution and does not disclose the prior operation, target, payload, path, repository, credential scope, provider identity, result, or other protected intent. The real EventStore gateway must compare the canonical intent descriptor; same message ID and command type alone are not proof of equivalence.
5. Given replay-result retention has expired, when the old key is reused with equivalent or different intent, then both forms return the same stable `idempotency_key_expired` outcome before aggregate state/readiness/provider/path/content/Git/audit work, with `retryable = false` and `clientAction = refresh_state_then_submit_with_new_key`. Expiry takes precedence over current aggregate/precondition drift and submitted-intent equivalence; the old request never falls through as fresh work and never becomes `Missing` merely because the replay payload was compacted.
6. Given a mutation is first submitted, retried concurrently, interrupted, or observed by another replica, when admission, reservation, execution outcome, replay-result recording, unknown-outcome recovery, expiry, and compaction occur, then the authoritative EventStore-backed state transition is atomic and exactly one execution can cross the side-effect boundary. Pending, recoverable, `unknown_provider_outcome`, terminal, and expired states survive process restart and multi-replica access; clock rollback, compaction races, and host failover cannot resurrect a consumed key.
7. Given D-7/C3 tiers are applied, when time is just before, exactly at, or after the boundary, then non-commit mutation replay results remain live for the approved 24-hour tier, commit replay results remain live for the approved seven-year C3 tier, and the independently approved minimal consumed-key evidence remains recognizable for its full governed lifetime. Persisted tombstones contain only versioned metadata needed for safe lookup and retention; they contain no raw key, request/result payload, canonical fingerprint, content, path, diff, repository URL/name/ref, credential/token, commit message, provider body, unauthorized identity, or protected prior-intent hint.
8. Given the generated C13 inventory currently contains 49 operations, when completeness gates run, then all 14 generated mutation rows cover new-key, live-equivalent, live-different, expired-equivalent, and expired-different behavior, and all 35 generated read rows reject a supplied key as `idempotency_key_not_allowed` before query/projection/source execution. The denominator is generated from the Contract Spine rather than frozen as a handwritten count, so a new mutation or read fails the gate until its complete behavior matrix exists.
9. Given canonical errors cross the public surfaces, when `idempotency_key_expired` is emitted by EventStore or Folders, then OpenAPI, generated client models/helpers, REST Problem Details, gateway exceptions, domain result codes, CLI exit projection, MCP failure kind, documentation, and C13 preserve the exact approved code, status, retryability, client action, correlation rules, and no-leak shape. It is not collapsed into `idempotency_conflict`, `command_identity_conflict`, generic validation, not-found, or infrastructure failure.
10. Given Story 12.6 is complete, when production-path verification runs against the approved durable state store, then evidence proves tenant isolation, restart survival, multi-host concurrency, expiry boundaries, replay-payload compaction, unavailable/corrupt/legacy-record fail-closed behavior, crash/unknown-outcome recovery, and zero duplicate effects for every mutation family. Tests assert durable store end state as well as responses and call counts. OQ8 closes only after the canonical contract, versioned C13 snapshot, consumed-key retention evidence, evidence digest/version, and dated Architecture, Security, and Test approvals exist; green code or tests alone do not close it.

## Tasks / Subtasks

- [x] Complete the OQ8 architecture and governance entry gate before production implementation. (AC: 1, 5, 7, 9, 10)
  - [x] Update Architecture concern #3, concern #21, A-9, D-7, and the process pattern from the stale subset/TTL wording to every mutation, all reads, tenant-scoped key partitioning, authorization-aware replay, explicit expired precedence, and separate replay-result versus consumed-key retention.
  - [x] Update `docs/adrs/0004-per-command-canonical-idempotency.md` with the approved EventStore-owned state machine and trusted descriptor boundary; retain the Contract Spine as equivalence authority.
  - [x] Add a distinct consumed-key evidence class to `docs/exit-criteria/c3-retention.md`, including exact lifetime, cleanup trigger, tenant deletion, legal hold, anonymization/deletion disposition, digest/key rotation, collision response, and observable evidence. Do not infer this duration from the 24-hour or seven-year replay-result tiers.
  - [x] Freeze the exact expiry boundary, clock authority, deterministic-failure consumption policy, replay-result storage/rehydration rule, HTTP status, CLI exit code, MCP kind, and safe Problem Details mapping for `idempotency_key_expired`.
  - [x] Record dated Architecture, Security, and Test decisions with artifact version and digest. If any required owner declines or leaves a value unresolved, stop before code and keep OQ8 open.

- [ ] Deliver the EventStore platform prerequisite in its owning repository and consume a released/pinned version. (AC: 2, 4-7, 9, 10)
  - [x] Create or approve the upstream Hexalith.EventStore work item for tenant-scoped atomic idempotency admission, canonical intent conflict detection, fixed retention-tier selection, current-authorization-aware replay, explicit expired denial, and durable minimal tombstones.
  - [x] Replace the current expiry path that removes `idempotency:{messageId}` and then falls through to command execution. `Expired` must be terminal for the old key and must atomically compact or resolve to durable consumed-key evidence.
  - [ ] Extend the platform identity/admission contract so a trusted domain adapter supplies the canonical intent descriptor and fixed tier before the actor decision. Public `SubmitCommandRequest.Extensions` values are untrusted and cannot select a digest, scope, or retention duration without server-side validation.
  - [x] Ensure a live same-key/different-intent request conflicts even when message ID and command type match, and ensure the same tenant key cannot be reused silently against another aggregate/target.
  - [ ] Preserve pipeline resume and recoverable/unknown-outcome semantics without blind provider/domain re-execution; define versioned migration for legacy raw-key/full-result records and fail closed on corruption or unknown versions.
  - [ ] Remove raw idempotency keys from persisted tombstones and diagnostic logs. Use the Security-approved digest/partition design and redaction rules.
  - [ ] Implement EventStore unit, actor, gateway, and live-sidecar tests for exact duplicate, intent conflict, expiry, compaction, restart, multi-replica/concurrent admission, unavailable state, migration, and persisted state-store end state.
  - [ ] Make the upstream change from the EventStore repository under its own guidance, review, release, and verification. Do not edit `references/Hexalith.EventStore` from the Folders repository without explicit submodule authorization; consume the approved release or root-declared pin afterward.

- [ ] Integrate the durable admission contract into Folders after the durable repository prerequisites exist. (AC: 2-7, 9, 10)
  - [ ] Sequence final integration after Story 12.1 provides the EventStore-backed `IFolderRepository` and `/project` replay path. Add or expand the durable Organization persistence prerequisite so `ConfigureProviderBinding` and organization ACL mutations do not remain process-local exceptions.
  - [ ] Add explicit live-equivalent, live-conflict, expired, missing, and unavailable/corrupt outcomes to the Folders and Organization idempotency abstractions/result codes. Remove ambiguous bool lookups and eternal fingerprint-only production semantics.
  - [ ] Register one Folders canonical-descriptor adapter over the approved EventStore seam. Do not add a Folders-owned `DaprClient` state wrapper, database, ORM, file/blob ledger, cache-as-authority, or parallel idempotency store.
  - [ ] Keep the public Contract Spine denominator at 14 mutations. Apply the same ingress invariant to internal Organization ACL commands if callable, without pretending they are public C13 rows.
  - [ ] Keep projection rebuild separate from consumed-key authority: `/project` replay may rebuild read models but must neither resurrect replay payloads nor erase or recreate tombstones as unused keys.
  - [ ] Make production dependency injection fail closed when durable admission, folder persistence, or organization persistence is absent; in-memory implementations remain test/development evidence only.

- [ ] Enforce authorization, validation, admission, and side-effect ordering for every mutation family. (AC: 2-6, 10)
  - [ ] Enforce the order: authentication and authoritative tenant/organization/folder/action authorization; canonical structural/semantic validation; trusted intent construction; durable admission; then aggregate/readiness/provider/path/content/Git/audit work.
  - [ ] Move repository-backed creation readiness access and workspace file path-policy evidence behind durable admission where safe, while preserving the rule that authorization and validation occur before any key-disposition disclosure.
  - [ ] Cover `CreateFolder`, `ArchiveFolder`, `UpdateFolderAclEntry`, `ConfigureProviderBinding`, `CreateRepositoryBackedFolder`, `BindRepository`, `ConfigureBranchRefPolicy`, `PrepareWorkspace`, `LockWorkspace`, `ReleaseWorkspaceLock`, `AddFile`, `ChangeFile`, `RemoveFile`, and `CommitWorkspace` through the common seam.
  - [ ] Coordinate worker delivery and in-flight external effects so duplicate `RepositoryProvisioningProcessManager`, commit, file, or provider deliveries cannot both cross the side-effect boundary before outcome recording.
  - [ ] Preserve bounded read-only reconciliation for unknown external outcomes; never turn an expired, pending, recoverable, or unknown key into permission for blind retry.

- [ ] Synchronize the Contract Spine, equivalence rules, generated SDK, and C13. (AC: 2, 5, 7-10)
  - [x] Update `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml` so every generated mutation declares the complete equivalence/tier/error behavior and every read declares key rejection. Add the approved expired-key response/example and canonical error vocabulary.
  - [ ] Expand `docs/contract/idempotency-and-parity-rules.md` from its stale mutation subset to the complete generated inventory, including `UpdateFolderAclEntry`, `ConfigureProviderBinding`, and `ConfigureBranchRefPolicy`, live/expired precedence, and consumed-key rules.
  - [ ] Update the extension vocabulary, canonical error catalog, generator inputs/templates, parity schema, parity generator, governed previous-spine snapshot, contract rules, and completeness gates together.
  - [x] Regenerate the client, helpers, and `tests/fixtures/parity-contract.yaml` with repository tooling. Do not hand-edit generated files or hard-code 14/35/49 as the future denominator.
  - [ ] Add a generator failure for any mutation missing key requirement, canonical equivalence, tier, conflict, expired result, and matrix evidence, or any read missing canonical key rejection.

- [ ] Preserve one canonical expired-key result across REST, SDK, CLI, MCP, and domain processing. (AC: 3-5, 8, 9)
  - [x] Map the approved EventStore expired reason through gateway exceptions, `FolderDomainProcessor`, Folder/Organization result codes, `FolderCanonicalErrorMapper`, and RFC 9457 Problem Details without loss or category collapse.
  - [x] Update generated SDK error/result models, CLI `ErrorProjection`/exit mapping, MCP `FailureKindProjection`, and adapter parity tests with the approved status/code/retry/client-action values.
  - [ ] Centralize read-key rejection so every generated read rejects `Idempotency-Key` before query handler, read model, provider, Memories, audit stream, or diagnostic source execution.
  - [ ] Prove expired-equivalent and expired-different responses are indistinguishable except approved request correlation fields and reveal no prior-intent metadata.

- [ ] Generate and execute the full OQ8 behavior matrix. (AC: 3-10)
  - [ ] For every generated mutation: test first/new key, live equivalent, live different, expired equivalent, and expired different; current authorization allow/revoked/wrong-tenant/wrong-target; state drift after the original result; state store unavailable/corrupt/legacy; and no duplicate side effects.
  - [ ] For every generated read: test `Idempotency-Key` rejection as `idempotency_key_not_allowed` before query/projection/source calls.
  - [ ] Use `TimeProvider` and test mutation/commit tiers at expiry minus one tick, exact expiry, and plus one tick; define and test calendar behavior for the seven-year tier and prove clock rollback cannot resurrect a tombstone.
  - [ ] Test concurrent equivalent first writers, concurrent different writers, expiry/compaction/lookups racing, old expired key versus a fresh new key, and multiple hosts sharing the same real state store. Exactly one eligible request executes.
  - [ ] Test crash/cancel windows from reservation through external dispatch, durable event append, result finalization, unknown-outcome recovery, replay compaction, and host restart.
  - [ ] Assert no second events, provider/readiness/credential/target calls, content/path/delete staging, Git/commit work, projections, audits, reconciliation scheduling, or new ledger records on replay, conflict, or expiry as applicable.
  - [ ] Inspect persisted records, events, logs, traces, metrics, exceptions, diagnostics, Problem Details, and adapter output with the leakage corpus. Tombstones and diagnostics must contain no raw key, fingerprint, payload/result, path/content/diff, repository/ref, credential/token, commit message, provider body, or protected prior-intent hint.

- [ ] Produce production evidence, close governance, and preserve regression gates. (AC: 8-10)
  - [ ] Run the narrow Folders core/server/contracts/client/CLI/MCP tests, EventStore platform tests in its owning repository, and production-path live-sidecar/restart/concurrency lane with persisted state assertions.
  - [ ] Regenerate and validate the Contract Spine hash, C13 snapshot/version/digest, SDK drift checks, canonical error catalog, retention evidence, and OQ8 evidence package.
  - [ ] Obtain and record dated Architecture, Security, and Test approval of the final evidence version/digest before marking OQ8 or this story done.
  - [ ] Re-run Story 3.10 AC7 expiry/provider-no-touch coverage against the durable path; Story 3.10 remains blocked until this evidence exists and is not expanded or silently marked done here.
  - [ ] Run `git diff --check` in each owning repository and report exact commands/results. Do not commit, push, bump dependencies, or mutate submodule pins unless separately authorized.

## Dev Notes

### Source Context and Authority

- PRD FR41 requires every mutating Contract Spine operation to provide live equivalent replay and expired-key rejection without duplicate effects; FR42 fixes live conflict, expired-key precedence regardless of submitted intent, and read-key rejection; FR44 fixes code `idempotency_key_expired`, non-retryability with the old key, and `refresh_state_then_submit_with_new_key`. [Source: `_bmad-output/initiative-folders/prd-folders/prd-folders.md#Functional Requirements`]
- Approved 2026-07-15 Proposal 4.6 expands idempotency to all current/future mutations, fixes the four live/expired intent outcomes, and requires replay-result retention to be separate from minimal consumed-key evidence. [Source: `_bmad-output/initiative-folders/sprint-change-proposal-2026-07-15/sprint-change-proposal-2026-07-15.md#4.6 All-Mutations Idempotency and Expired-Key Precedence`]
- OQ8 remains open until Architecture, Contract Spine, generated SDK, C13, storage/retention evidence, every mutation/read cell, and dated Architecture/Security/Test approvals agree. [Source: `_bmad-output/initiative-folders/prd-folders/prd-folders.md#Open Release Items`]
- Architecture A-9/D-7 and its process pattern are stale: they still describe a subset of mutations and two replay-result TTL tiers without the consumed-key lifecycle. They are inputs to update, not permission to delete an expired record. [Source: `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md#Data Architecture`; `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md#API & Communication Patterns`; `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md#Process Patterns`]
- Epic 12 and Stories 12.1-12.5 are ratified in sprint status by the approved 2026-07-14 durable-product correction but are not yet synchronized into canonical `epics.md`. This dedicated story is authoritative once created; the planning inventory drift remains a separate reconciliation action. [Source: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml#Epic 12`; `_bmad-output/initiative-folders/sprint-change-proposal-2026-07-15/sprint-change-proposal-2026-07-15.md#4.10 Portfolio, Story Authority, and Metadata Consistency`]

### Dependencies and Execution Order

1. Resolve Task 0 and obtain the named design/retention/error-mapping approvals.
2. Deliver the EventStore capability in the EventStore repository under its own workflow and explicit authority; release or pin it through the root-declared dependency mechanism.
3. Complete Story 12.1's durable Folder repository/replay prerequisite and add the missing durable Organization persistence coverage.
4. Integrate the approved platform seam into Folders, synchronize contracts/generated surfaces, and execute the generated OQ8 matrix.
5. Produce OQ8 evidence/approvals, then resume Story 3.10 AC7.

The sprint's existing HXF-OPS-001 instruction/CI blocker remains a prerequisite to starting Epic 12 code. Creating this story does not authorize starting code on a known-red baseline.

### Current Platform Defect to Remove

- At EventStore baseline `539dca2b`, `IdempotencyChecker.ClassifyAsync` calls `TryRemoveStateAsync` when `ExpiresAt <= now` and returns `IdempotencyCheckOutcome.Expired`.
- `AggregateActor` handles exact duplicate/recoverable/migration and identity conflict, but it does not terminate on `Expired`; processing continues toward pipeline/domain execution. A later request then sees a miss. This is the exact old-key-reuse defect OQ8 forbids.
- `CommandProcessingIdentity` proves only message ID, causation ID, and command type. Folders' gateway currently sets message ID to the idempotency key and normalizes causation from it, so same key + same command type + different semantic payload can be returned as a cached duplicate before the Folders fingerprint ledger sees it.
- `IdempotencyRetentionOptions` supplies one global 24-hour terminal duration. It does not select the Contract Spine's mutation versus commit tiers or preserve a separate consumed-key record.
- EventStore actor state is scoped by aggregate identity. OQ8's tenant-scoped key rule therefore needs an approved platform partition/admission design so same-tenant key reuse against a different target cannot bypass conflict detection.

Likely EventStore update surfaces include `SubmitCommandRequest`/envelope/pipeline contracts, a domain-neutral trusted idempotency-descriptor/admission seam, `CommandProcessingIdentity`, `IIdempotencyChecker`, `IdempotencyChecker`, outcomes/results/records/retention options, `AggregateActor`, gateway reason mapping, configuration, actor tests, and live-sidecar tests. Exact names are architecture-owned; behavior is normative.

### Current Folders State

- `IFolderRepository.TryGetIdempotencyFingerprint` returns only `Missing`, `Found`, or `Unavailable`; `InMemoryFolderRepository` stores an untimed `stream|key -> fingerprint`. No expiry timestamp, replay-result lifetime, consumed-key tombstone, or production durability exists.
- Organization provider binding and ACL repositories use separate bool/fingerprint paths, remain in-memory, and cannot express expired or unavailable consistently. `ConfigureProviderBinding` is one of the 14 public mutations, so Organization persistence cannot remain an exception.
- `FolderResultCode`, Organization result codes, `FolderCanonicalErrorMapper`, OpenAPI, generated clients, CLI/MCP mappings, and C13 contain live conflict but no runtime `idempotency_key_expired` result.
- `RepositoryBackedFolderCreationService` performs readiness work before its local ledger lookup; `WorkspaceFileMutationService` obtains path-policy evidence before lookup. The new common ordering must prevent those calls on authorized replay/conflict/expired paths after safe validation.
- Story 12.1 is the production durability prerequisite. In-memory fakes can verify logic but cannot establish Story 12.6 completion.

### Generated Contract Denominator

The current C13 snapshot derives 49 operations from the Contract Spine. The current 14 mutations are:

`AddFile`, `ArchiveFolder`, `BindRepository`, `ChangeFile`, `CommitWorkspace`, `ConfigureBranchRefPolicy`, `ConfigureProviderBinding`, `CreateFolder`, `CreateRepositoryBackedFolder`, `LockWorkspace`, `PrepareWorkspace`, `ReleaseWorkspaceLock`, `RemoveFile`, and `UpdateFolderAclEntry`.

The current 35 reads are:

`GetFolderLifecycleStatus`, `ListFolderAclEntries`, `GetEffectivePermissions`, `GetProviderBinding`, `ValidateProviderReadiness`, `GetProviderSupportEvidence`, `GetRepositoryBinding`, `GetBranchRefPolicy`, `GetWorkspaceLock`, `GetWorkspaceRetryEligibility`, `GetWorkspaceTransitionEvidence`, `ListFolderFiles`, `GetFolderFileMetadata`, `SearchFolderFiles`, `SearchFolderIndexedFiles`, `GetFolderIndexingStatus`, `GlobFolderFiles`, `ReadFileRange`, `GetWorkspaceStatus`, `GetWorkspaceCleanupStatus`, `GetTaskStatus`, `GetCommitEvidence`, `GetProviderOutcome`, `GetReconciliationStatus`, `ListAuditTrail`, `GetAuditRecord`, `ListOperationTimeline`, `GetOperationTimelineEntry`, `GetReadinessDiagnostics`, `GetLockDiagnostics`, `GetDirtyStateDiagnostics`, `GetFailedOperationDiagnostics`, `GetProviderStatusDiagnostics`, `GetSyncStatusDiagnostics`, and `GetProjectionFreshness`.

These lists describe the baseline for review. Tests must enumerate the live generated inventory so later operations cannot bypass the rule.

### Previous Story Intelligence

- Story 4.11 established shared mutation-envelope validation, live equivalent replay/live conflict behavior inside current services, read-key rejection, no-duplicate-effect assertions, leakage checks, append-conflict reread, and C13 parity foundations. Reuse those tests/helpers rather than creating a parallel contract parser.
- Story 4.11 did not implement retention, expired-key precedence, consumed-key evidence, commit-tier selection, production restart durability, or the gateway-level canonical-intent comparison.
- Story 3.10 correctly halted AC7: its repository flow can prove live replay/conflict and provider no-touch, but the authoritative lookup has no expired outcome. Its restart-named tests recreate orchestration while retaining one in-memory repository and therefore do not prove durable restart behavior.
- Story 3.10 remains in progress and blocked; do not mark its expiry task or story complete until the 12.6 production path passes.

### Architecture and State-Management Guardrails

- Hexalith.EventStore is the mandated domain-state platform. Do not hand-roll Dapr state, direct database persistence, file/blob storage, or an independent ledger in Folders. Use EventStore domain services/actors and `IReadModelStore` only for persisted read models.
- The EventStore repository forbids unsolicited submodule edits. Platform changes must be made in its owning repository with explicit authorization, its own baseline/project context, focused tests, senior review, and package/pin workflow.
- Dapr's current state-management documentation says TTL-expired state cannot be retrieved after expiration. Therefore TTL on the full replay record cannot itself preserve OQ8's consumed-key knowledge; a separately retained tombstone or equivalent platform record is required. Dapr also supports atomic transactional write sets and optimistic concurrency, but the selected component capability must be verified rather than assumed. [Source: https://docs.dapr.io/developing-applications/building-blocks/state-management/state-store-ttl/; https://docs.dapr.io/developing-applications/building-blocks/state-management/state-management-overview/]
- Use the repository-pinned Dapr/.NET versions. No package or framework upgrade is required by this story.

### Security and Leakage Rules

- Authorization must complete before replay result or key disposition is revealed. Ledger lookup must remain tenant-scoped and cannot become a cross-target existence oracle.
- The consumed-key record may prove that a key is no longer reusable, but it must not preserve or disclose protected semantic intent. A digest format is not automatically safe: keying, collision handling, rotation, lookup partitioning, and observability all require Security approval.
- Expired-equivalent and expired-different responses must be indistinguishable apart from approved correlation data.
- Never record raw keys or sensitive intent in logs, traces, metrics labels, error details, audit output, persisted tombstones, or `ToString()` output.

### Testing Strategy

- Generate the functional matrix from the Contract Spine/C13 inventory rather than adding 14 bespoke hand-maintained lists.
- Use `TimeProvider`, deterministic boundary instants, and actual shared state-store instances. An in-memory dictionary plus a recreated service object is not restart evidence.
- For Tier 2/3 platform tests, assert persisted state: partition/digest, schema version, state/disposition, approved timestamps/tier, replay payload presence before compaction, payload absence after compaction, and tombstone survival. A returned status alone is insufficient.
- Test concurrent equivalent/different first writers and expiry/compaction races through the real admission path. Lookup followed by external work followed by append is not sufficient atomicity across replicas.
- Run focused project tests individually; do not use solution-level `dotnet test`. EventStore requires `ConfigureAwait(false)` and treats warnings as errors.

### Files Likely to Change

- Planning/architecture/evidence: `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md`, `docs/adrs/0004-per-command-canonical-idempotency.md`, `docs/exit-criteria/c3-retention.md`, `docs/exit-criteria/c0-c13-governance-evidence.yaml`, and an OQ8 evidence artifact selected in Task 0.
- Contract/generation: `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml`, extension vocabulary, `docs/contract/idempotency-and-parity-rules.md`, `docs/operations/canonical-error-catalog.md`, `tests/tools/parity-oracle-generator/Program.cs`, `tests/fixtures/parity-contract.schema.json`, governed snapshots, generated client/helper outputs, and contract tests.
- Folders runtime: Folder and Organization repository/outcome/result abstractions, services/gates, `FoldersDomainServiceEndpoints`, `FolderDomainProcessor`, `FolderCanonicalErrorMapper`, dependency injection, CLI/MCP projections, and focused tests.
- EventStore prerequisite: contracts/envelope/admission, actor idempotency state machine, retention configuration, gateway error mapping, migration, tests, and live-sidecar evidence in the EventStore repository.

### Do Not Touch / Do Not Claim

- Do not expand Story 3.10 or implement provider behavior in this story beyond no-touch/regression evidence.
- Do not add a second idempotency ledger, a Folders direct Dapr state store, or an in-memory production fallback.
- Do not trust caller-provided digest/tier/expiry metadata or let clients select retention durations.
- Do not delete an expired record before durable tombstone replacement, and do not map expired or corrupt state to `Missing`.
- Do not hand-edit generated SDK/C13 artifacts.
- Do not claim OQ8 closed, durable restart behavior, or production capability from source-text, fake-only, seed-only, unavailable, or structurally asserted evidence.
- Do not modify or bump the EventStore submodule without explicit authorization and the owning repository workflow.

## Project Structure Notes

- This is a cross-repository capability coordinated from the Folders product story. Folders owns its Contract Spine, generated surfaces, canonical intent adapter, runtime mapping, and OQ8 evidence. EventStore owns durable admission/tombstone mechanics. Story 12.1 owns the Folders durable repository/replay prerequisite.
- No UI feature is required. Any generated UI/client model change is contract propagation only; the operations console remains read-only.
- Canonical `epics.md` still omits Epic 12 despite approved sprint registration. Preserve this story as the dedicated authority and route portfolio synchronization separately rather than editing unrelated epic history during implementation.

### References

- [Source: `_bmad-output/initiative-folders/prd-folders/prd-folders.md#Command and Query Contract`]
- [Source: `_bmad-output/initiative-folders/prd-folders/prd-folders.md#Functional Requirements`]
- [Source: `_bmad-output/initiative-folders/prd-folders/prd-folders.md#Open Release Items`]
- [Source: `_bmad-output/initiative-folders/sprint-change-proposal-2026-07-15/sprint-change-proposal-2026-07-15.md#4.6 All-Mutations Idempotency and Expired-Key Precedence`]
- [Source: `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md#Data Architecture`]
- [Source: `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md#API & Communication Patterns`]
- [Source: `docs/adrs/0004-per-command-canonical-idempotency.md`]
- [Source: `docs/contract/idempotency-and-parity-rules.md`]
- [Source: `docs/exit-criteria/c3-retention.md`]
- [Source: `tests/fixtures/parity-contract.yaml`]
- [Source: `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml`]
- [Source: `_bmad-output/initiative-folders/tickets/epic-repository-backed-workspace-task-lifecycle/tickets/story-4-11-propagate-idempotency-keys-correlation-and-task-ids-plan.md`]
- [Source: `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-10-github-repository-provisioning-binding-and-branch-ref-behavi-plan.md`]
- [Source: `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/IdempotencyChecker.cs`]
- [Source: `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/AggregateActor.cs`]
- [Source: `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/CommandProcessingIdentity.cs`]
- [Source: `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/IdempotencyRetentionOptions.cs`]
- [Source: https://docs.dapr.io/developing-applications/building-blocks/state-management/state-store-ttl/]
- [Source: https://docs.dapr.io/developing-applications/building-blocks/state-management/state-management-overview/]

## Dev Agent Record

### Agent Model Used

GPT-5 Codex

### Debug Log References

- 2026-07-19: Created via BMAD create-story workflow from the final PRD, approved 2026-07-15 all-mutations/expired-key correction, architecture A-9/D-7, C3 evidence, Contract Spine/C13 inventory, Stories 4.11 and 3.10, current Folders repositories/services/mappers, current EventStore actor idempotency code, repository project contexts, recent Git history, and current official Dapr state TTL/concurrency documentation.
- 2026-07-19: Discovery loaded whole planning artifacts where required and selectively loaded the authoritative OQ8/retention/architecture sections; no sharded planning artifacts were present. Epic 12 remains approved in sprint status but absent from canonical `epics.md`.
- 2026-07-19: Three read-only analysis agents independently audited product requirements/placement, current Folders/EventStore code and platform gaps, and prior-story/test evidence. No agent edited files.
- 2026-07-19: Validation added hard gates for the unapproved consumed-key lifetime and error projections, EventStore owning-repository work, Story 12.1 plus durable Organization persistence, authorization-before-disclosure, generated 14-mutation/35-read completeness, real restart/concurrency/state-store evidence, and OQ8 approval metadata.
- 2026-07-19: Dev-story execution halted at the Task 0 entry gate before production code. OQ8 still lacks the required dated Architecture, Security, and Test approvals and an independently approved consumed-key lifetime; Story 12.1 remains backlog; the pinned EventStore history after `539dca2b` contains no durable idempotency-admission capability. The mandatory HXF-OPS-001 baseline check also remains red: `dotnet tests/Hexalith.Folders.Testing.Tests/bin/Release/net10.0/Hexalith.Folders.Testing.Tests.dll -method 'Hexalith.Folders.Testing.Tests.ScaffoldContractTests.SubmodulePolicyIsDiscoverableAndForbidsRecursiveDefaultSetup'` failed because `AGENTS.md` lacks the canonical root-submodule initialization command. No production code, dependency, or submodule content was changed.
- 2026-07-19: Administrator explicitly approved continuation, EventStore submodule implementation, and recording Administrator as Architecture, Security, and Test approver. OQ8 design version 1.0.0 was frozen in `oq8-idempotency-design.md`; SHA-256 `1a55b0302e91233e12db91e6e245f0a22d6bf13fcf6cdf5ee0cbe5759f08dcd8` is bound to all three dated approval records in `oq8-idempotency-evidence.yaml`.
- 2026-07-19: Task 0 RED/GREEN evidence: new digest-bound OQ8 governance test failed while the design artifact was absent, then passed after the architecture, ADR, C3 consumed-key class, design, and evidence manifest were synchronized. Governance 14/14, retention 8/8, ADR 10/10, exit-criteria 8/8, and Testing 66/66 passed. The prior HXF-OPS-001 focused scaffold test now passes. Broad Contracts verification is 282/284 with two pre-existing failures in untouched PRD/NFR traceability inventory (`PrdAndEpicsNfrInventoriesAlignOneForOne`, `TraceabilityTableHasSeventyRowsMatchingPrdHashes`); Task 0 introduced no failure in its changed artifacts.
- 2026-07-19: EventStore Task 2 source candidate added trusted canonical descriptors and fixed tier registration, HMAC-protected tenant/key admission, durable fenced actor states, terminal expired precedence, minimal result/intent compaction, gateway conflict/expired mappings, and handler ordering. The approved upstream work item records this as unreleased source and keeps rotation promotion, unsafe legacy migration, multi-host evidence, governed cleanup, review/release, and pin consumption as blocking gates.
- 2026-07-19: EventStore verification: full Server tests passed 2781 with 25 repository-declared skips (2806 total); Client passed 680/680; focused contract descriptor round-trip passed 3/3; admission/handler edge coverage passed; and live Dapr/Redis coverage passed 2/2, including eight concurrent admissions, persisted-state inspection, and application-plus-sidecar restart replay. EventStore Contracts remained 744/747 with three pre-existing nested-submodule/build-governance failures; nested submodules were not initialized per repository policy.
- 2026-07-19: HALT at the incomplete EventStore prerequisite. OQ8 freezes actor identity as tenant + digest-key version + protected key digest and also requires atomic retiring-version promotion; the current actor-owned state transaction cannot atomically move authority across the old and new actor partitions without an additional approved locator/redirect protocol. Legacy idempotency records are aggregate-scoped and expose no tenant/key inventory, so same-aggregate migration cannot safely detect historical same-key use against another target. Trusted-caller enforcement, raw-key separation from the legacy MessageId/advisory path, exact logical-result replay, cleanup operations, multiple-host evidence, review/release, and root pin consumption also remain open. Continuing requires an approved OQ8 design amendment or governed platform migration/index protocol; Folders work remains sequenced behind Story 12.1 and the released prerequisite.

### Completion Notes List

- Ultimate context engine analysis completed - comprehensive developer guide created.
- Story 12.6 registered as the dedicated OQ8 implementation authority without expanding Story 3.10.
- Story is ready to begin Task 0; production code remains gated by named architecture, retention, platform, and governance decisions.
- Story 3.10 remains in progress and blocked on this substrate.
- OQ8 Task 0 is approved and complete: tenant/key partitioning, trusted intent, state/fencing, exact inclusive expiry, fixed replay tiers, independent consumed-key lifetime, digest rotation/collision response, and cross-surface expired mapping are frozen without unresolved production values.
- EventStore now has an owning-repository source candidate and approved work item for the platform seam; exact expiry no longer deletes the legacy record or falls through, and trusted admission denies replay/conflict/expiry before aggregate or advisory work.
- The EventStore prerequisite is intentionally not marked complete: trusted-adapter enforcement, raw-key separation from command diagnostics/advisory stores, crash-safe digest rotation promotion, cross-aggregate legacy migration, full logical-result rehydration/recovery, multi-host production-equivalent evidence, governed cleanup, release review, and released/root-pinned consumption remain open.
- Folders integration remains sequenced behind the unreleased EventStore prerequisite and Story 12.1 durable Folder plus Organization persistence; no Folders runtime or generated-surface implementation was started out of order.

### File List

- `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence.md`
- `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml`
- `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md`
- `docs/adrs/0004-per-command-canonical-idempotency.md`
- `docs/exit-criteria/c3-retention.md`
- `docs/exit-criteria/oq8-idempotency-design.md`
- `docs/exit-criteria/oq8-idempotency-evidence.yaml`
- `tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs`
- `tests/Hexalith.Folders.Testing.Tests/ExitCriteriaDecisionArtifactTests.cs`
- `references/Hexalith.EventStore/docs/superpowers/specs/2026-07-19-durable-idempotency-admission.md`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Contracts/Commands/CanonicalIdempotencyDescriptor.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Contracts/Commands/IdempotencyReplayRetentionTier.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Contracts/Commands/SubmitCommandRequest.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Contracts/Problems/GatewayProblemDetailsExtensions.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/AggregateActor.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/IIdempotencyAdmissionActor.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/IdempotencyAdmissionActor.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/IdempotencyAdmissionCompletionRequest.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/IdempotencyAdmissionDecision.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/IdempotencyAdmissionRecord.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/IdempotencyAdmissionRecoveryRequest.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/IdempotencyAdmissionRequest.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/IdempotencyAdmissionResult.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/IdempotencyAdmissionState.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/IdempotencyAdmissionTransitionRequest.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/IdempotencyChecker.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/IdempotencyCheckOutcome.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Commands/IIdempotencyAdmissionCoordinator.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Commands/IdempotencyAdmissionCoordinator.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Commands/IdempotencyAdmissionSession.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Commands/IdempotencyConflictException.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Commands/IdempotencyKeyExpiredException.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Commands/IdempotencyKeyProtector.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Commands/IdempotencyProtectedIdentity.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Configuration/IdempotencyAdmissionOperationOptions.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Configuration/IdempotencyAdmissionOptions.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Configuration/ServiceCollectionExtensions.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Configuration/ValidateIdempotencyAdmissionOptions.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Pipeline/Commands/SubmitCommand.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Pipeline/SubmitCommandHandler.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore/Controllers/CommandsController.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore/ErrorHandling/IdempotencyConflictExceptionHandler.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore/ErrorHandling/IdempotencyKeyExpiredExceptionHandler.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore/ErrorHandling/ProblemTypeUris.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore/Extensions/ServiceCollectionExtensions.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore/Models/SubmitCommandRequest.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore/OpenApi/ErrorReferenceEndpoints.cs`
- `references/Hexalith.EventStore/src/Hexalith.EventStore/Validation/SubmitCommandRequestValidator.cs`
- `references/Hexalith.EventStore/tests/Hexalith.EventStore.Client.Tests/Gateway/EventStoreGatewayClientTests.cs`
- `references/Hexalith.EventStore/tests/Hexalith.EventStore.Contracts.Tests/Commands/SubmitCommandRequestTests.cs`
- `references/Hexalith.EventStore/tests/Hexalith.EventStore.Server.LiveSidecar.Tests/Actors/IdempotencyAdmissionLiveSidecarTests.cs`
- `references/Hexalith.EventStore/tests/Hexalith.EventStore.Server.LiveSidecar.Tests/Fixtures/DaprTestContainerFixture.cs`
- `references/Hexalith.EventStore/tests/Hexalith.EventStore.Server.Tests/Actors/AggregateActorIdempotencyTests.cs`
- `references/Hexalith.EventStore/tests/Hexalith.EventStore.Server.Tests/Actors/AggregateActorTestHelper.cs`
- `references/Hexalith.EventStore/tests/Hexalith.EventStore.Server.Tests/Actors/IdempotencyAdmissionActorTests.cs`
- `references/Hexalith.EventStore/tests/Hexalith.EventStore.Server.Tests/Actors/IdempotencyCheckerTests.cs`
- `references/Hexalith.EventStore/tests/Hexalith.EventStore.Server.Tests/Commands/CommandIdentityConflictTests.cs`
- `references/Hexalith.EventStore/tests/Hexalith.EventStore.Server.Tests/Pipeline/SubmitCommandHandlerIdempotencyAdmissionTests.cs`
- `references/Hexalith.EventStore/tests/Hexalith.EventStore.Server.Tests/Pipeline/SubmitCommandRequestValidatorTests.cs`

### Change Log

- 2026-07-19: Created Story 12.6 for EventStore-owned durable all-mutations admission, canonical intent conflicts, consumed-key tombstones, expired-key precedence, generated C13 completeness, cross-surface parity, production evidence, and OQ8 approval closure.
- 2026-07-19: Completed and approved Task 0 design/governance entry gate with a versioned, SHA-256-bound OQ8 decision package and executable conformance checks.
- 2026-07-19: Added the approved but unreleased EventStore durable-admission source candidate, exact expired-key terminal handling, protected conflict/replay/compaction mechanics, public expired mapping, and real Redis restart evidence; documented remaining release gates and kept Task 2/story open.

#### spec-12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence

- Archived source — `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence.md`
- Source baseline — `7ec7adac3b41625a5243839a6d6c0dee41aec42d`

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** EventStore already emits `idempotency_key_expired`, but Folders has no matching canonical category, OpenAPI example, gateway mapping, CLI exit 76, or MCP kind. A gateway 409 from EventStore would be collapsed or treated as a generic denial.

**Approach:** Add `idempotency_key_expired` to the Contract Spine and project it unchanged through domain result codes, REST Problem Details, generated SDK, CLI, and MCP. Leave EventStore admission, MessageId/key identity, and Story 12.1 untouched.

## Decisions

- **Split:** This spec is only expired-key vocabulary and surface mapping. Admission wiring, adapters, DW-295/296, mutation-service reorder, and the durable OQ8 matrix are deferred (see `deferred-work.md`).
- **FOLDERS-NOW:** Implement that slice against pinned EventStore 3.102.0. Keep Story 12.6 and OQ8 **in-progress**. Do not mark Story 3.10 done.
- **FOLDERS-GATEWAY-ONLY:** Do not populate `SubmitCommandRequest.IdempotencyKey`, do not change `MessageId = idempotencyKey`, do not register `IIdempotencyIntentAdapter`, and do not edit `references/Hexalith.EventStore`.

## Boundaries & Constraints

**Always:** HTTP 409, category and code `idempotency_key_expired`, `retryable = false`, `clientAction = refresh_state_then_submit_with_new_key`, CLI exit 76, MCP kind `idempotency_key_expired`. Keep `idempotency_conflict` distinct. Regenerated client, helpers, and `parity-contract.yaml` stay in lockstep with OpenAPI. Hardcoded "47 categories" / CLI-exit tables must move with the new member. Problem details stay metadata-only.

**Never:** Send `IdempotencyKey` or change MessageId identity. Reference EventStore.Server from Folders. Implement Story 12.1, adapters, DW-295/296, service reorder, or the durable OQ8 matrix. Close OQ8 or Story 12.6. Hand-edit generated SDK/C13 rows. Log or return raw keys, fingerprints, payloads, paths, refs, or tokens. Rewrite read-route rejection (existing `idempotency_key_not_allowed` stays).

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Gateway expired | EventStore 409 `idempotency_key_expired` (snake/kebab/Pascal) | Folders 409 same category/code, `retryable=false`, `clientAction=refresh_state_then_submit_with_new_key` | Do not map to conflict, missing, or 403 fallback |
| Domain expired | `FolderResultCode.IdempotencyKeyExpired` | Same canonical surface via `FolderCanonicalErrorMapper` | N/A |
| CLI expired | SDK `CanonicalErrorCategory.Idempotency_key_expired` | Exit 76 | Must not fall through to exit 1 |
| MCP expired | Same category | Failure kind `idempotency_key_expired` | Must not fall through to `internal_error` |
| Live conflict unchanged | EventStore 409 `idempotency_conflict` | Still 409 `idempotency_conflict`, CLI 68 | N/A |

</frozen-after-approval>

## Code Map

- `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml` -- add enum member (after `idempotency_conflict` ~`:10116`), `CliExitCode` `"76"`, mutation `x-hexalith-canonical-error-categories`, and an `IdempotencyKeyExpiredGeneric` example mirroring `IdempotencyConflictGeneric` (`:5958-5971`).
- `tests/tools/parity-oracle-generator/Program.cs:1264` -- map `idempotency_key_expired` → CLI 76 / MCP `idempotency_key_expired`. `tests/fixtures/parity-contract.schema.json` -- allow the category, kind, and exit 76.
- `src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj` -- NSwag + helper generation on build; do not hand-edit `Generated/`.
- `src/Hexalith.Folders/Aggregates/Folder/FolderResultCode.cs`, `src/Hexalith.Folders.Server/FolderCanonicalErrorMapper.cs` -- new result code; category `idempotency_key_expired`; status 409; not retryable; client action `refresh_state_then_submit_with_new_key`.
- `src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs` -- `ToArchiveGatewayProblem` (`:3749-3757`), `SafeGatewayReasonCode` (`:3954-3956`), `MessageFor` (`:5761`). `SafeProblem` already reads client action from the mapper (`:5732-5733`).
- `src/Hexalith.Folders.Server/FolderDomainProcessor.cs` -- preserve the new result code on the processor/problem path the way `IdempotencyConflict` is preserved.
- `src/Hexalith.Folders.Cli/FoldersExitCodes.cs`, `Errors/ErrorProjection.cs`, `src/Hexalith.Folders.Mcp/Errors/FailureKindProjection.cs` -- exit 76 and MCP kind. Update the CLI remarks table that currently ends at 75.
- `docs/contract/idempotency-and-parity-rules.md`, `docs/operations/canonical-error-catalog.md` -- reflect generated vocabulary (today "exactly 47 members"); do not re-author runtime admission.
- Tests: `FolderCanonicalErrorMapperTests.cs`, `ErrorProjectionTests.cs`, `FailureKindProjectionTests.cs`, `ProviderErrorDocsConformanceTests.cs` (47 → 48), plus a Server test that a gateway expired reason is not collapsed.

## Tasks & Acceptance

**Execution:**
- [x] `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml` -- add category, exit 76, mutation category lists, and expired Problem Details example -- spine is the source of truth.
- [x] `tests/tools/parity-oracle-generator/Program.cs`, `tests/fixtures/parity-contract.schema.json` -- map and allow the new outcome -- generator fails closed on unmapped categories.
- [x] `docs/contract/idempotency-and-parity-rules.md`, `docs/operations/canonical-error-catalog.md` -- document expired mapping and the moved category count -- docs reflect contracts.
- [x] Build `src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj` and run the parity-oracle generator -- regenerate client/helpers/`tests/fixtures/parity-contract.yaml`; never hand-edit those outputs.
- [x] `FolderResultCode.cs`, `FolderCanonicalErrorMapper.cs`, `FolderDomainProcessor.cs`, `FoldersDomainServiceEndpoints.cs` -- domain + REST + gateway mapping -- EventStore 409 expired survives the hop.
- [x] `FoldersExitCodes.cs`, `ErrorProjection.cs`, `FailureKindProjection.cs` -- CLI 76 and MCP kind -- adapters do not fall through to internal_error.
- [x] Mapper, CLI, MCP, conformance, and gateway-mapping tests -- I/O matrix is executable.
- [x] `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence.md` -- tick only mapping/contract subtasks; story and OQ8 stay in-progress.

**Acceptance Criteria:**
- Given EventStore returns 409 `idempotency_key_expired`, when Folders REST maps it, then the caller sees the same category/code, HTTP 409, `retryable=false`, and `clientAction=refresh_state_then_submit_with_new_key`, with no prior-intent fields.
- Given the generated SDK category `Idempotency_key_expired`, when CLI and MCP project it, then CLI exits 76 and MCP kind is `idempotency_key_expired`.
- Given a live `idempotency_conflict`, when the same surfaces run, then conflict mapping (409 / CLI 68 / MCP `idempotency_conflict`) is unchanged.
- Given this slice lands, when sprint/OQ8 status is inspected, then Story 12.6 and OQ8 remain in-progress and Story 3.10 is not marked done.

## Implementation Notes

- 2026-09-06: `FolderDomainProcessor.ToDomainResult` already rejects any non-success `FolderResultCode`, so `IdempotencyKeyExpired` needed no processor branch. Organization result codes were not extended (deferred with admission).
- 2026-09-06: Gateway mapping lives in shared `ToArchiveGatewayProblem`; expired is handled before the generic 409→conflict fallback. Verified: Server mapper+archive+prepare/bind 130/130; CLI ErrorProjection 49/49; MCP FailureKindProjection 56/56; ProviderErrorDocsConformance 20/20; `git diff --check` clean except unrelated `.bmad-loop/policy.toml` CRLF warning.
- 2026-09-06 review: ArchiveFolder expired theory now asserts RFC 9457 title/message; SDK quickstart and api-reference document expired 409 / CLI 76 / MCP kind and `refresh_state_then_submit_with_new_key`. Re-verified: Server 130/130; CLI ErrorProjection 49/49; MCP FailureKindProjection 56/56; ConsumerDocs+ProviderErrorDocs 42/42; `git diff --check` still only the unrelated policy.toml CRLF warning.

## Spec Change Log

## Review Triage Log

### 2026-09-06 — Review pass (iteration 0)

**Blind hunter**
- `medium` — Review diff includes unrelated dirty files: `.bmad-loop/policy.toml` `scm.isolation` `worktree` → `none`, rewritten `epic-3-context.md`, and untracked `bmad-build-auto-result-3-13-...`. Isolation `none` would let later loop runs mutate the checked-out branch. Not caused by expired-key mapping. **defer**.
- `false` — `FolderDomainProcessor.ToDomainResult` already `Rejection`s any non-success `FolderResultCode`, so `IdempotencyKeyExpired` needs no new branch. `OrganizationProviderBindingResultCode` has no expired member, so `MapOrganizationResultCode`'s default cannot collapse a produced expired outcome; ConfigureProviderBinding still uses `ToArchiveGatewayProblem` on the live gateway hop. Organization codes stay with deferred admission.
- `low` (rejected) — `components.responses.IdempotencyKeyExpired` is unused. OpenAPI allows one response per status; operations that `$ref` `IdempotencyConflict` already include `IdempotencyKeyExpiredGeneric`. Distinctness is the schema, example, and category lists, not a second 409 object.
- `low` (rejected) — CreateRepositoryBackedFolder/BindRepository 409 still `$ref` RepositoryConflict/DuplicateBinding. Those 409 slots already document other conflicts; runtime mapping is shared `ToArchiveGatewayProblem`. Mixing expired examples into those objects is more than a direct correction.
- `false` — Generated 409 `HexalithFoldersApiException` constructor strings come from the OpenAPI response description. CLI `CommandPipeline` projects `typed.Result.Category` and MCP uses the same enum; they do not key off the exception message.
- `false` — `CanonicalErrorCategory.Idempotency_key_expired` is a string `EnumMember`. Newtonsoft serializes the wire token; C# numeric values are not on the wire.
- `low` — `SafeProblem` titles every non-expired HTTP 409 `"Idempotency conflict."` Lock, duplicate-binding, repository-conflict, and reconciliation 409s already used that title before this slice; only expired is newly distinct. **defer** (pre-existing).
- `false` — EventStore `IdempotencyKeyExpiredExceptionHandler` sets `reasonCode` `idempotency_key_expired`. Gateway client tests prove `ReasonCode` is populated. Folders maps snake/kebab/Pascal aliases before the unmatched-409 fallback. The type URI is extra, not the discriminator this hop uses.
- `false` — Gateway mapping is shared `ToArchiveGatewayProblem`. `ArchiveFolderEndpointShouldMapGatewayExpiredKeyWithoutCollapsingToConflict` already covers snake/kebab/Pascal. Extra Prepare/Bind kebab copies would not exercise a second mapper.
- `medium` — `docs/sdk/quickstart.md` still documents only same-key-different-payload → `idempotency_conflict`. `docs/sdk/api-reference.md` still cites only conflict → 409 / CLI 68 and lists six `clientAction` tokens, omitting `refresh_state_then_submit_with_new_key`. Architecture's "43 post-SDK members" note is pre-existing illustrative prose that tells readers to trust the oracle. **patch** the two consumer SDK docs.
- `medium` — `docs/contract/idempotency-and-parity-rules.md` still omits `UpdateFolderAclEntry`, `ConfigureProviderBinding`, and `ConfigureBranchRefPolicy` from the inventory table. Frozen split left that expansion as remaining story work. **defer**.
- `false` — Frozen I/O is SDK category → CLI 76 / MCP kind, covered by `ErrorProjectionTests` and `FailureKindProjectionTests`. `CommandPipeline` reads `ProblemDetails.Category` from the typed body. Expired-equivalent vs expired-different indistinguishability is the deferred OQ8 matrix (no admission in this slice).
- `medium` — Generator fail-closed rules and `tests/fixtures/previous-spine.yaml` were not updated. Remaining story tasks; frozen Never/Split exclude completeness gates and the durable matrix. **defer**.
- `false` — Hardcoded verification `--repository-root` and empty change/triage logs are spec-file issues. Rejected: fix would be editing this build's spec (triage log is this pass).

**Edge-case hunter**
- `low` (rejected) — CreateRepositoryBackedFolder 409 `$ref`s RepositoryConflict only. Same as the blind Create/Bind 409 claim; runtime category still maps through the shared gateway helper.
- `low` (rejected) — BindRepository 409 `$ref`s DuplicateBinding only. Same as above.
- `medium` — `.bmad-loop/policy.toml` `scm.isolation` `worktree` → `none`. Unrelated to expired-key mapping; would make later loop runs mutate the checked-out branch. **defer**.

**Verification-gap**
- `medium` — `SafeProblem` title/message for expired 409s are unasserted. Archive/Prepare/Bind tests check category/code/retryable/clientAction only. Removing the title ternary and `MessageFor` arm would still pass those tests while CLI `ResultRenderer` printed a conflict title and the access-denied default message. **patch**.
- `medium` — Same `.bmad-loop/policy.toml` isolation flip. **defer**.
- `low` (rejected) — Unused `IdempotencyKeyExpired` response object. Same as the blind unused-response claim.

**Groups and routes** (no `intent_gap` / `bad_spec`; no loopback)
- **patch** (medium): REST expired title/message unasserted — extend the ArchiveFolder gateway theory.
- **patch** (medium): SDK quickstart and api-reference omit expired mapping and the new `clientAction`.
- **defer** (medium): unrelated dirty tree (`policy.toml` isolation, epic-3-context, auto-result artifact).
- **defer** (low): pre-existing all-409 `"Idempotency conflict."` title for non-idempotency conflicts.
- **defer** (medium): parity-rules inventory still a stale mutation subset.
- **defer** (medium): generator fail-closed / previous-spine snapshot still remaining Story 12.6 contract work.

## Design Notes

EventStore throws `IdempotencyKeyExpiredException` before aggregate work. Folders.Server is only a gateway client, so this slice teaches Folders to **repeat** that code rather than **decide** expiry. `IdempotencyKey` must stay unset: `AdmitAsync` runs only when the key is present, and a missing Folders adapter then becomes `idempotency_admission_unavailable` (503) for every mutation.

## Verification

**Commands:**
- `dotnet build src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj --configuration Release` -- expected: NSwag/helpers regenerate; 0 errors
- `dotnet run --project tests/tools/parity-oracle-generator/Hexalith.Folders.ParityOracleGenerator.csproj -- --repository-root /home/administrator/projects/hexalith/folders` -- expected: oracle written; no `prerequisite_drift` for the new category
- Focused tests: `Hexalith.Folders.Server.Tests` mapper + gateway mapping; `Hexalith.Folders.Cli.Tests` ErrorProjection; `Hexalith.Folders.Mcp.Tests` FailureKindProjection; `Hexalith.Folders.Contracts.Tests` ProviderErrorDocsConformance -- expected: new rows green; report pre-existing reds without fixing them here
- `git diff --check` -- expected: no whitespace errors

#### spec-12-6-wire-durable-eventstore-admission

- Archived source — `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-6-wire-durable-eventstore-admission.md`
- Source baseline — `f3337bf05fe2b53abededd0489151f6b0afb1703`

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Folders REST still submits mutations with `MessageId` equal to the caller idempotency key and omits `SubmitCommandRequest.IdempotencyKey`, so EventStore 3.102.0 never admits. Providers keep hard-coding `Fresh`.

**Approach:** Register Folders trusted canonical-intent adapters on the EventStore command host, send a ULID `MessageId` plus the opaque `IdempotencyKey` after auth/validation, and pass EventStore admission into provider work instead of `Fresh`.

## Decisions

- **Split:** Admission on the mutation submit path only. Contract leftovers and the OQ8 matrix stay deferred. Story 12.6, OQ8, and Story 3.10 stay in-progress.
- **Envelope:** `IdempotencyKey` is the caller opaque key; `MessageId` is a new ULID. Do not send the key until adapters resolve on the command host.
- **Adapter grain:** One adapter per `FoldersServerModule` mutation `CommandType` (Grant/Revoke separate; Add/Change/Remove share `MutateFiles`). `CommitWorkspace` uses the commit tier; others use the mutation tier.
- **Packaging:** Folders.Server stays on EventStore DomainService, Client, and Contracts. It must not reference `Hexalith.EventStore.Server`.
- **EventStore seam now (Q1-A):** EventStore work is authorized in this session through the root-declared `references/Hexalith.EventStore` submodule. Expose `IIdempotencyIntentAdapter` and `AddIdempotencyIntentAdapter` from DomainService (or equivalent), compose Folders adapters into the EventStore gateway/command host, then Folders sends `IdempotencyKey`. Do not wait for a NuGet pin.
- **Sole ledger (Q2-A):** EventStore is the only mutation admission authority. Bypass `TryGetIdempotencyFingerprint` on those mutation paths so the in-memory folder/org ledger cannot disagree.

## Boundaries & Constraints

**Always:** Auth and canonical validation before admission. EventStore owns reservation, fence, replay, conflict, expiry, and tombstones. Fail closed on missing adapter, unavailable admission, or corrupt/legacy records. Map `idempotency_admission_unavailable` as 503, not conflict or expired. Keep the shipped expired-key mapping. Metadata-only errors; never log raw keys, fingerprints, payloads, paths, refs, or tokens.

**Never:** A Folders-owned idempotency store or dual fingerprint ledger on admitted mutations. Hand-edit generated SDK/C13. Close OQ8 or Stories 12.6 / 3.10. Implement Story 12.1. Rewrite read-key rejection. Expand docs inventory or generator leftovers. Send `IdempotencyKey` without a registered adapter for that `CommandType`.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| First write | Adapters registered, new key | EventStore `Execute`; processor once; keyed ULID envelope | N/A |
| Live equivalent | Same tenant+key, equivalent intent, authorized | EventStore `Replay`; no second processor/readiness/provider/path/Git | Denial if auth now fails; record unchanged |
| Live different | Same tenant+key, different intent | 409 `idempotency_conflict`; no execution | No prior-intent leak |
| Expired | Consumed/expired key, any intent | 409 `idempotency_key_expired` | Do not execute as fresh |
| No adapter | Keyed submit, command type unregistered | 503 `idempotency_admission_unavailable`; no domain/provider work | Do not map to conflict/expired |
| Provider first write | Bind/provision after `Execute` | `ProviderIdempotencyAdmission` is not `Fresh` | DW-295/296 seam required |

</frozen-after-approval>

## Code Map

- `src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs` — 12 `SubmitCommandRequest` sites set `MessageId: idempotencyKey` and omit `IdempotencyKey`. `SafeGatewayReasonCode` does not allow-list `idempotency_admission_unavailable`.
- `src/Hexalith.Folders.Server/FoldersServerModule.cs` — adapter `CommandType` strings; `/process`.
- `src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs` — gateway client + `FolderDomainProcessor`; no adapter DI. `.csproj` is DomainService/Client/Contracts only.
- `src/Hexalith.Folders.AppHost/Program.cs:20` — command host is `AddHexalithEventStoreGatewayProject`, not Folders.Server.
- `src/Hexalith.Folders/Aggregates/Folder/RepositoryBindingService.cs:191-195` — hard-coded `Fresh`. `RepositoryProvisioningProcessManager.cs:79-84` — `Fresh` fallback.
- Folder/Org mutation services still call `TryGetIdempotencyFingerprint`; some do readiness/path before that lookup.
- EventStore `3.102.0` (`4ae9cee1`): adapters live in `Hexalith.EventStore.Server`. `SubmitCommandHandler` admits only when `IdempotencyKey` is set. `AddEventStoreDomainAdmissionStage` is domain auth stages, not this seam.

## Tasks & Acceptance

**Execution:**
- [x] EventStore DomainService (or approved equivalent) — expose adapter registration on the gateway/command host Folders actually runs.
- [x] Folders trusted adapters — one per mutation `CommandType`; `CreateIntent` from Contract Spine fields only.
- [x] Compose adapters into that EventStore host — unknown/duplicate adapters fail closed at startup.
- [x] `FoldersDomainServiceEndpoints.cs` — ULID `MessageId` + `IdempotencyKey`; map `idempotency_admission_unavailable` as 503.
- [x] `RepositoryBindingService.cs` and `RepositoryProvisioningProcessManager.cs` — stop defaulting `Fresh` once admission is on the path.
- [x] Mutation services/gates — bypass `TryGetIdempotencyFingerprint` on admitted mutation paths so the in-memory ledger is not an admission authority.
- [x] Focused Server/domain/worker tests for the I/O matrix. No generated OQ8 matrix.

**Acceptance Criteria:**
- Given this slice lands, when sprint status is inspected, then Story 12.6 and OQ8 stay in-progress and Story 3.10 is not marked done.

## Implementation Notes

- 2026-09-07: EventStore `IIdempotencyIntentAdapter` / `AddIdempotencyIntentAdapter` moved to DomainService; Folders command host is `src/Hexalith.Folders.EventStore` with 13 adapters and a fail-closed catalog. REST submits ULID `MessageId` + opaque `IdempotencyKey`. Binding uses `Execute`; provisioning requires a caller-supplied admission (null is mismatch, not `Fresh`). `TryGetIdempotencyFingerprint` removed from admitted mutation paths; `AppendIfFingerprintAbsent` remains append-time only.
- 2026-09-07 review patches: CreateRepositoryBackedFolder reads `branchRefPolicy.repositoryBindingId`; MutateFiles canonicalizes `pathMetadata`; provisioning rejects non-Execute; Forgejo Execute tests added.
- 2026-09-07 post-review verification: Folders EventStore adapters 12/12, Workers process-manager 17/17, Forgejo 100/100, `git diff --check` clean. Story 12.6 / OQ8 / 3.10 left in-progress.

## Spec Change Log

## Review Triage Log

- `false` — Blind: missing `*|folders|v1` registration. EventStore convention fallback is `AppId = domain`, `MethodName = process`; Folders app id is `folders`. The copied EventStore `appsettings.json` also omits a folders registration.
- `false` — Blind/edge: `RepositoryBindingService` hard-codes `Execute` so Replay/Conflict/Expired never reach the provider. Those decisions never invoke `/process`; only Execute/Recoverable do.
- `defer` — Blind: `RepositoryProvisioningProcessManager` has no production `HandleAsync` caller. Pre-existing; this slice only removed the `Fresh` fallback.
- `defer` — Blind/edge: readiness/path/Git still run before `AppendIfFingerprintAbsent`. EventStore Replay is what skips `/process`; first Execute still must do that work.
- `defer` — Blind/edge: `AppendIfFingerprintAbsent` remains a residual in-memory append-time check after EventStore admission. Pre-existing store; lookup fast-path was the Q2-A removal.
- `high` — Blind: `CreateRepositoryBackedFolderIdempotencyIntentAdapter` reads root `repositoryBindingId`, which is not on the request. Spine field is `branch_ref_policy.repository_binding_id` (`branchRefPolicy.repositoryBindingId`). Different bindings can look equivalent.
- `medium` — Blind/edge: `MutateFilesIdempotencyIntentAdapter` fingerprints `pathMetadata` via `GetRawText()`, so property order changes the digest. Spine lists `path_metadata`.
- `false` — Blind/edge: Grant/Revoke only hash `operations[0]`. REST always submits a one-element operations array from `UpdateFolderAclEntry`.
- `medium` — Blind/VG: non-CreateFolder adapters have no `CreateIntent` tests. Catalog tests never call `CreateIntent`.
- `false` — Blind: REST matrix is envelope-only. Archive maps 409 conflict, 409 expired, and 503 `idempotency_admission_unavailable`; EventStore `TrustedIdempotencyIntentTests` cover Replay/conflict at admission.
- `defer` — Blind: `OrganizationAclTenantGate` still looks up fingerprints. Not one of the 13 admitted Folders command types.
- `defer` — Blind: EventStore submodule is dirty (`4ae9cee1-dirty`). Pin/commit is git workflow, not runtime.
- `false` — Blind: unrelated Story 3.13 Forgejo transport edits. Not in this diff. AppHost Memories `AddDaprComponent` is required to compile current Memories.Aspire.
- `false` — Blind: empty Spec Change Log / missing CI image notes. Change log waits for a spec loopback; deploy/CI was not this slice.
- `false` — Edge: empty/non-JSON payload → 503. Adapter throw is fail-closed `idempotency_admission_unavailable`.
- `medium` — Edge/VG: provisioning still dispatches when context admission is `Fresh` with a matching fingerprint. Spec first-write is `Execute`, not `Fresh`.
- `false` — Edge: `TryAddEnumerable` swallows a second same `TAdapter`. Duplicate command types still fail in `FoldersIdempotencyIntentAdapterCatalog`.
- `medium` — VG: Forgejo create/bind tests still send `Fresh`. Dropping the `Execute` arm would expire Forgejo first-write while GitHub tests stay green.
- `medium` — VG: process-manager tests do not pin null admission, fingerprint mismatch, or a non-default forwarded disposition.
## Design Notes

`AddIdempotencyIntentAdapter` must run in the EventStore gateway host. Folders.Server only submits through `IEventStoreGatewayClient` and later handles `/process`.

## Verification

**Commands:**
- Focused `Hexalith.Folders.Server.Tests` / domain / worker tests for the I/O matrix -- expected: listed tests pass
- `git diff --check` -- expected: clean on files this spec changes
