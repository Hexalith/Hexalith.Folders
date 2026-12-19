---
ticket: 13
status: built
type: "feature"
baseline_revision: "4c7a1b3f70a8676b54df595e5c33edafbfb27d67"
review: quick
review_source: pinned
lenses_ran:
  - quick
blocked_at: "2026-12-19"
blocked_reason: "Upstream Hexalith.EventStore Gateway handoff required before closure: pre-admission Folders authorization before replay/conflict/expiry, C10 receipt-first archive carrier, intake idempotencyKey equality, and deployed Gateway-to-actor persisted-state proof (https://github.com/Hexalith/Hexalith.EventStore/issues/441), plus 2026-12-18 hosted preflight blockers on published Gateway 7.1.0 / Folders 2.7.0 (registry auth and 4 missing hosted inputs on https://github.com/Hexalith/Hexalith.EventStore/issues/455, docs/operations/mcpcli-folders-upstream-handoff.md), operational C04 live-claim cutover, and deferred C05 McpCli routing/provider-family alignment."
---

# Story 5.13 · Admit and authorize Gateway-dispatched Folders commands

## Intent

Commands that reach the domain service through the EventStore Gateway from McpCli to pass the same admission and authorization as REST.

## Canonical acceptance criteria

**Given** McpCli envelopes carrying canonical uppercase ULID message and correlation IDs
**When** `/process` admits a decorated Folders command
**Then** admission accepts them without lowercasing aggregate IDs or weakening McpCli rules, and keeps the caller idempotency key independent of the generated message ID
**And** replay, changed-input conflict, expiry, and task association behave exactly as A-9 specifies, through admission and persisted effects.

**Given** any of the 13 decorated Folders Commands (`C01` `ArchiveFolder` through `C13` `RevokeFolderAccess`) declared in `docs/contract/mcpcli-folders-operation-declarations.md`
**When** admission prepares the command for `/process`
**Then** every Command payload is translated to its target existing domain payload per the `command-payload-translation` table in `docs/contract/mcpcli-folders-operation-declarations.md` rather than forwarded unchanged under the decorated v2 shape, keeping caller idempotency and task context distinct from generated message identity and separating routing/key members
**And** admission supplies each domain payload's required `requestSchemaVersion` schema discriminator at the domain-accepted value, including root and nested `BranchRefPolicyPayload` discriminators on `C02` and `C07` (E1), derives the reserved `ProviderBindingActorId` on `C05` while rejecting an actor equal to the tenant or any tenant/namespace alias before state access (E5), preserves `payload.FolderId == envelope.AggregateId` on `C06` (E4), resolves required root `RepositoryBindingId` and `CredentialScopeClass` on `C07`, and translates `C10` batch file mutations into `FileMutationPayload` evidence without forwarding the batch unchanged
**And** on `C10` `MutateFiles`, admission enforces conditional inline file transport and add/change/remove combinations, duplicate path/operation detection, and the cross-field decoded byte limit (`<= 262144` bytes inline inclusive; `262145..1048576` deferred pending McpCli 5.2 staging; `> 1048576` rejected as invalid) per `docs/contract/mcpcli-folders-operation-declarations.md`
**And** admission rejects explicit JSON `null` on optional nullable CLR properties other than `FileMutationRequest.byteLength`, while preserving omission semantics when optional properties are absent, per `docs/contract/mcpcli-folders-operation-declarations.md`
**And** on `C03` `CommitWorkspace`, admission enforces `CommitWorkspaceRequest.auditMetadataKeys` uniqueness (`uniqueItems: true`) and rejects duplicate audit metadata keys before execution.

**Given** `C08` `GrantFolderAccess` or `C13` `RevokeFolderAccess` reaching the Gateway, including direct Gateway callers
**When** admission validates and translates the command per `docs/contract/mcpcli-folders-operation-declarations.md` (E2, V08)
**Then** `effect` (`grant` or `revoke`) is derived solely from the wire type / operation identity rather than a payload member, any caller-supplied `effect` member is rejected, and ACL entry/subject/permission inputs are translated to authorized `FolderAccessMutationPayload` `operations[{principalKind,principalId,action}]`.

**Given** task and workspace context carried as Payload properties or allowed Envelope extensions
**When** a mutation or task-required read runs
**Then** the context is enforced as REST enforces it, and a missing or mismatched task fails closed.

**Given** envelope tenant and actor values
**When** a command is authorized
**Then** they serve only as comparison inputs against verified authority. Layered folder/action ACL, revocation, task/workspace/lease ownership, and deny-before-access give the same PD10 v2 safe-denial outcomes as REST.

**Given** cross-tenant, unauthorized, revoked, or forged-tenant commands dispatched through the Gateway
**When** they are processed
**Then** they disclose no protected data and cause no mutation, proven by state-store end-state assertions.

## Lifecycle provenance

- Tracker status: `in-progress`
- Manifest lifecycle snapshot: `backlog`
- Manifest execution authorization: `held`
- Finishing a linked correction is not completion of this story. This plan migration does not authorize or certify work.

## Requirement trace

- R6 (FR48) — see the canonical criteria and original evidence below.
- R7 (FR49) — see the canonical criteria and original evidence below.

## Original build record

- Source artifact: `spec-5-13-admit-and-authorize-gateway-dispatched-folders-commands.md`
- Historical build record status: `in-progress`

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Gateway-dispatched McpCli commands targeting Folders `/process` currently fail admission or produce broken idempotency intents: `/process` rejects canonical uppercase ULID `MessageId`/`CorrelationId` and mixed-case opaque identifiers, `FolderDomainProcessor` rejects all 13 decorated `Hexalith.Folders.Contracts.Commands.*` v2 JSON shapes (missing `requestSchemaVersion`, extra routing/`idempotencyKey` fields, C07/C08/C10/C13 structural deltas), and `Hexalith.Folders.EventStoreExtensions` intent adapters drop or fail on decorated v2 fields (`changes[]`, C04 flat policy fields, C08/C13 `subjectRef`/`permissionLevel`/`aclEntryId`).

**Approach:** Extend Folders' Gateway idempotency adapters (`Hexalith.Folders.EventStoreExtensions`) and `/process` admission/translation pipeline (`FoldersDomainServiceRequestHandler`, `FolderDomainProcessor`) to accept both existing REST v1 payloads and all 13 decorated McpCli v2 Command shapes with uppercase ULID envelope IDs, full payload/constraint validation, and identical deny-before-access PD10 v2 authorization and state-store end-state.

## Boundaries & Constraints

**Always:**
- Preserve all existing REST v1 `/process` and idempotency adapter behavior without regressions.
- Accept canonical uppercase ULIDs and valid opaque identifiers (`StreamNameSegment.IsValid`) in `/process` envelope `MessageId`, `CorrelationId`, `AggregateId`, `UserId`, and task context without silently lowercasing opaque or aggregate IDs; echo valid identifiers unchanged in `FolderProcessResultPayload` and `FolderCommandRejected`.
- Keep caller `IdempotencyKey` independent of generated `MessageId`; normalize equivalent v1 and decorated v2 intents to deterministic canonical intent descriptors without storing or logging raw file content bytes.
- Treat envelope `TenantId` and `UserId` strictly as comparison inputs against the verified `HumanAuthorityReceipt` and layered tenant/folder ACL authority; preserve deny-before-access safe denials (zero protected reads, zero state mutations on unauthorized/cross-tenant/revoked/forged-tenant commands).
- Translate all 13 decorated v2 Command payloads (C01–C13) into validated domain commands: supply domain-accepted `requestSchemaVersion` (`v1`) at root and nested `branchRefPolicy`, reject explicit JSON `null` where the v2 spine forbids null (only `FileMutationRequest.byteLength` is nullable), reject unmapped/unknown properties (including caller-supplied `effect` on C08/C13), enforce `CommitWorkspace.auditMetadataKeys` count (1..24) + uniqueness + closed enum set, reconcile `payload.TaskId == extensions["taskId"]` on C03/C09/C10/C11/C12, derive C08/C13 `grant`/`revoke` from wire type, resolve C07 `repositoryBindingId` and `credentialScopeClass`, and translate C10 `changes[]` (1..100 items, inline decoded bytes <= 262,144, batch total <= 10 MiB, SHA-256 verification, `IAuthoritativeContentStore` receipt materialization with metadata-only events).
- Follow single-type-per-file C# rules, XML docs, and zero warnings (`TreatWarningsAsErrors`).

**Never:**
- Modify `references/` submodules, add Folders-specific McpCli host/adapter code, or activate `V2Only` routing.
- Silently lowercase or rewrite caller identifiers, weaken McpCli or EventStore Gateway validation rules, or emit file content bytes or secrets in events, errors, logs, or intent descriptors.
- Implement Story 5.14 Gateway query handlers or touch `planning-story-manifest.yaml`.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Uppercase ULID envelope | Canonical 26-char uppercase ULID `MessageId`/`CorrelationId`, mixed-case opaque `AggregateId` | `/process` admits, executes, and echoes IDs without lowercasing | Reject invalid grammar with `400` / `ValidationFailed` |
| Decorated v2 commands (C01–C13) | Valid decorated JSON per Story 5.12 (omitted `requestSchemaVersion`, with `idempotencyKey`/`folderId`) | Translated and executed identically to REST; events persisted | Unmapped member or forbidden explicit `null` -> `ValidationFailed` / `MalformedJsonPayload` |
| Idempotency replay, conflict, expiry | Same `IdempotencyKey` with different `MessageId`: identical intent / mutated field / expired TTL | Replay returns original result without duplicate events; conflict rejected; expired never re-executes | `IdempotencyConflict` / `IdempotencyKeyExpired`; zero extra writes |
| Task reconciliation (C03, C09–C12) | Missing `taskId` or `payload.taskId != extensions["taskId"]` | Fails closed before state mutation | `400` / `ValidationFailed` |
| C03 duplicate `auditMetadataKeys` | `auditMetadataKeys` empty, >24, unknown, or contains duplicates | Fails closed before aggregate execution | `ValidationFailed` |
| C08/C13 caller-supplied `effect` | Raw JSON includes `"effect": "revoke"` on `GrantFolderAccess` | Rejected at `/process` even when bypassing McpCli schema | `MalformedJsonPayload` / `ValidationFailed` |
| C10 `changes[]` batch | Inline bytes <= 262,144 matching SHA-256; >262,144; hash mismatch; conflicting paths; remove with content | Valid batch materializes receipts in content store and appends metadata-only events; invalid fails closed | `ValidationFailed` / `PathPolicyDenied`; no bytes in events |
| Cross-tenant / revoked / forged tenant | Forged envelope `TenantId`/`UserId`, missing/invalid receipt, revoked ACL, or non-owned lock | Deny-before-access PD10 safe denial; zero protected reads and zero persisted state mutations | `401`/`403`/`404`/`503` safe denial or `LockNotOwned`/`LockExpired` |

## Decisions (owner, 2026-11-27)

- **D1 — Scoped authorization & PD10 inventory:** Authorized ahead of `11.10`/`12.6`/`1.17` closure. Add all new `.cs` paths to `scripts/pd10-v2-story-owned-paths.txt` and refresh `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` so `Pd10ConformanceSetTests` stays green. Keep `planning-story-manifest.yaml` and `V1Only` unchanged.
- **D2 — C05 `ConfigureProviderBinding` stream namespace:** Require `AggregateId == ProviderBindingActorId.Create(payload.ProviderBindingRef)` (and `AggregateId != TenantId`) at `/process` and in `ConfigureProviderBindingIdempotencyIntentAdapter` so REST and Gateway always share one canonical EventStore stream.
- **D3 — C08/C13 `subjectRef` format:** Accept both `{kind}:{principalId}` (`user:`, `group:`, `role:`, `delegated_service_agent:`) and bare opaque `subjectRef` (mapped to `user`) in `/process` and `FolderAccessIdempotencyIntent`, verifying `aclEntryId == DeriveAclEntryId(kindToken, principalId, permissionLevel)` with zero changes to `Hexalith.Folders.Contracts`.
- **D4 — `extensions["taskId"]` requirement & grammar:** Keep `extensions["taskId"]` required on all 13 Commands (matching Story 5.12 E6), relaxing its grammar to accept canonical uppercase ULIDs and opaque identifiers (`FolderCanonicalSegmentIdentifier.IsValid`) without lowercasing, and strictly reconciling `payload.TaskId == extensions["taskId"]` on C03, C09, C10, C11, and C12.
- **D5 — Scope:** Keep one cohesive spec covering all 13 commands, `/process` authorization, and `Hexalith.Folders.EventStoreExtensions` idempotency adapters.

</frozen-after-approval>

## Code Map

- `src/Hexalith.Folders.Server/FolderCanonicalSegmentIdentifier.cs:21-40` -- `IsValid` (allows opaque/ULID) vs `IsLowercaseSegment` (blocks uppercase); reuse `IsValid` for `/process` envelope IDs.
- `src/Hexalith.Folders.Server/FoldersDomainServiceRequestHandler.cs:35-123,235-278` -- receipt verification, `TryValidateProcessEnvelope`, `ResolveOperationScope`, `IsAdmittedActor`, layered authorization; relax lowercase-only checks to `IsValid` and reconcile C05/task rules.
- `src/Hexalith.Folders.Server/FolderDomainProcessor.cs:59-63,133-1468,1600-1602` & `FolderDomainProcessor.ContentBatch.cs:15-94` -- payload deserialization (`PayloadJsonOptions` `Disallow`), task checks on C09/C11/C12, C03 `auditMetadataKeys` validation, C10 `changes[]` translation with `IAuthoritativeContentStore`, result echo; add dedicated translator helper class (separate `.cs` file).
- `src/Hexalith.Folders.Server/FolderCommandRejected.cs:101-132,173-174` -- `CanonicalIdentifierOrNull` currently drops non-lowercase IDs to `null`; switch to `IsValid`.
- `src/Hexalith.Folders.Contracts/Routing/Payloads/FoldersCommandPayloads.cs:15-148` -- existing domain payload records; keep v1 compatibility intact.
- `src/Hexalith.Folders.EventStoreExtensions/FoldersCanonicalIntentBuilder.cs:20-161,325-406`, `FolderAccessIdempotencyIntent.cs:10-42`, `MutateFilesIdempotencyIntentAdapter.cs:31-48`, `ConfigureBranchRefPolicyIdempotencyIntentAdapter.cs:31-46`, `ArchiveFolderIdempotencyIntentAdapter.cs`, `CreateFolderIdempotencyIntentAdapter.cs`, `ConfigureProviderBindingIdempotencyIntentAdapter.cs` -- normalize decorated v2 and v1 payloads into identical canonical intent descriptors; strip `idempotencyKey`/`folderId` noise and never include raw `contentBytes`.
- `tests/Hexalith.Folders.Server.Tests/FoldersDomainServiceRequestHandlerTests.cs`, `ProductionProcessWireEventTests.cs`, `FolderDomainProcessorRejectionTests.cs` -- reuse `FoldersProductionTestHost` for real HTTP `POST /process` + receipt + state-store end-state tests.
- `tests/Hexalith.Folders.EventStore.Tests/FoldersDeclaredAdmissionFixture.cs`, `FoldersDeclaredAdmissionTests.cs`, per-command adapter tests -- reuse real EventStore admission coordinator + `IIdempotencyIntentAdapterRegistry` for replay/conflict/expiry tests.
- `scripts/pd10-v2-story-owned-paths.txt` -- keep sorted and updated for every new `.cs` file under PD10 coverage roots.

## Tasks & Acceptance

**Execution:**
- [x] `src/Hexalith.Folders.Server/FoldersDomainServiceRequestHandler.cs`, `FolderDomainProcessor.cs`, `FolderCommandRejected.cs` -- admit canonical uppercase ULIDs and opaque identifiers (`FolderCanonicalSegmentIdentifier.IsValid`) across `/process` envelope validation, scope resolution, and result/rejection echo without lowercasing; enforce task reconciliation on C03/C09/C10/C11/C12 and C05 actor rules per approved decisions -- fixes G3/V03/V07 envelope admission.
- [x] `src/Hexalith.Folders.Server/GatewayCommandPayloadTranslator.cs` (new) & `FolderDomainProcessor.cs` / `FolderDomainProcessor.ContentBatch.cs` -- translate all 13 decorated v2 Command JSON payloads (C01–C13) into validated domain payloads, enforcing omitted `requestSchemaVersion` -> `"v1"`, forbidden explicit nulls, unmapped-property rejection (incl. C08/C13 `effect`), C03 `auditMetadataKeys` count/uniqueness/enum, C07 `repositoryBindingId`/`credentialScopeClass`, C08/C13 `FolderAclContract` mapping, and C10 `changes[]` inline/stream validation + `IAuthoritativeContentStore` receipt materialization -- closes Story 5.12 `command-payload-translation` handoff.
- [x] `src/Hexalith.Folders.EventStoreExtensions/FoldersCanonicalIntentBuilder.cs` & affected `*IdempotencyIntentAdapter.cs` / `FolderAccessIdempotencyIntent.cs` -- support both v1 and decorated v2 payloads with canonical equivalence (C01/C04/C05/C06/C08/C10/C13), ensuring distinct `changes[]` batches never collide, `idempotencyKey`/`folderId` noise is excluded, and raw `contentBytes` are never embedded in intent descriptors -- guarantees A-9 replay/conflict/expiry parity.
- [x] `tests/Hexalith.Folders.EventStore.Tests/McpCliCommandAdmissionTests.cs` (new) & existing adapter tests -- test all 13 decorated v2 Commands through `FoldersDeclaredAdmissionFixture` proving caller `IdempotencyKey` independence from generated uppercase ULID `MessageId`, replay/conflict/expiry, C04/C08/C10/C13 equivalence, and v1/v2 intent parity -- verifies Gateway admission.
- [x] `tests/Hexalith.Folders.Server.Tests/McpCliProcessAdmissionAndAuthorizationTests.cs` (new) -- test all I/O matrix scenarios through `FoldersProductionTestHost` `POST /process` with signed `HumanAuthorityReceipt` and real actor-folded state store, proving uppercase ULID preservation, all 13 translated commands, deny-before-access safe denials (cross-tenant, unauthorized, revoked, forged tenant/actor, lock not owned/expired) with state-store end-state assertions confirming zero mutations -- verifies `/process` authorization and persistence.
- [x] `scripts/pd10-v2-story-owned-paths.txt`, `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` -- register all new `.cs` paths sorted/unique and regenerate the pending conformance inventory via `scripts/generate-pd10-v2-conformance-set.py` (D1) -- keeps `Pd10ConformanceSetTests` green.

**Acceptance Criteria:**
- Given a Gateway-dispatched McpCli envelope with canonical uppercase ULID `MessageId`/`CorrelationId` and independent caller `IdempotencyKey`, when submitted through EventStore admission and Folders `/process`, then aggregate/opaque IDs are never lowercased, replay returns the original logical result without duplicate events, changed intent returns `IdempotencyConflict`, and expired keys never re-execute.
- Given every one of the 13 decorated Commands (C01–C13), when dispatched to `/process` with a verified `HumanAuthorityReceipt`, then authorization evaluates layered tenant/folder ACL, revocation, and task/workspace/lock ownership identically to REST, and unauthorized/cross-tenant/revoked/forged-tenant requests disclose no protected data and leave persisted state unchanged.

### Review Findings

Full review of `fc6613b9` on 2026-11-28, using its parent `5ca90e96` as the baseline. The recorded baseline has an equivalent enrollment patch on the other side of a history rewrite.

The exact story revision built in Release package mode with zero warnings and errors for the three test projects. The direct runners passed 149 EventStore tests, 106 focused Server tests, 51 McpCli Contracts tests, and 21 PD10 conformance tests.

On 2026-11-28 Jerome approved the recommended compatibility, authorization, and receipt handling directions. The [Gateway enrollment handoff](../../../../../docs/contract/mcpcli-folders-operation-declarations.md#story-513-gateway-command-enrollment-handoff) records the verification required before rollout. The unchecked items below track implementation or operational evidence.

- [ ] [Review][Patch] **High — Preserve retained C04 idempotency records across the upgrade.** REST already submits flat branch-policy fields that the old digest omitted. An equivalent retry can conflict under the corrected digest. EventStore and the deployment owner must inventory live C04 claims. If the owner approves a C04 admission pause, drain the old replay window and reconcile in-flight work with consumed-key records intact. Otherwise compare each live legacy retry with the trusted original request and preserve its outcome and expiry. [`src/Hexalith.Folders.EventStoreExtensions/ConfigureBranchRefPolicyIdempotencyIntentAdapter.cs:44`, `src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs:2482`]
- [ ] [Review][Patch] **High — Enforce current Folders authorization before Gateway admission.** The Gateway currently returns retained results before Folders checks the ACL. EventStore owns the pre-admission integration and Folders owns the policy. Command enrollment depends on proof that the check gates replay, conflict, expiry, and access to protected state. [`references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Pipeline/SubmitCommandHandler.cs:149`, `src/Hexalith.Folders.Server/FoldersDomainServiceRequestHandler.cs:179`]
- [ ] [Review][Patch] **High — Keep C10 inline bodies out of the Gateway command archive.** Folders and the Gateway owners must qualify a receipt-based intake path using the authoritative content store. Inline C10 enrollment depends on support for small files and recovery from an archive containing receipt metadata only. [`references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Pipeline/SubmitCommandHandler.cs:606`, `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Commands/ArchivedCommandExtensions.cs:15`]
- [x] [Review][Patch] **High — Validate decorated payloads before replay lookup.** Replay can skip `/process`, the only place that requires the task extension on all commands and validates C10 inline integrity and all unmapped or null fields. Validate those conditions before resolving the transport-neutral intent. [`src/Hexalith.Folders.EventStoreExtensions/FoldersCanonicalIntentBuilder.cs:227`, `src/Hexalith.Folders.EventStoreExtensions/MutateFilesIdempotencyIntentAdapter.cs:144`]
- [x] [Review][Patch] **High — Preflight every C10 item before uploading any body.** The decorated path creates receipts before checking per-file versions, owner identity, and path evidence. An invalid second item can leave durable uploads and bind operation IDs after rejection. REST performs these checks before upload. Verify the upload ledger in the rollback case. [`src/Hexalith.Folders.Server/FolderDomainProcessor.ContentBatch.cs:113`, `src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs:3087`]
- [x] [Review][Patch] **High — Apply sensitive identifier screening on accepted commands.** The expanded grammar accepts provider-credential-shaped evidence on the success path. A successful create copies its correlation value into `FolderCreated` and returns it, while the new credential filter covers rejection events. [`src/Hexalith.Folders.Server/FoldersDomainServiceRequestHandler.cs:264`, `src/Hexalith.Folders.Server/FolderDomainProcessor.cs:447`, `src/Hexalith.Folders.Server/FolderDomainProcessor.cs:1719`]
- [ ] [Review][Patch] **High — Prove Gateway dispatch, append, denial, and replay against persisted state.** The admission test fabricates a completion, and the callback test supplies `CurrentState` and manually collects emitted events. Verify the deployed dispatch path, including protected-store access and persisted state for denials. The pinned actor can rehydrate state before invoking the callback, so the receiver probe alone cannot establish the full-path boundary. [`tests/Hexalith.Folders.EventStore.Tests/McpCliCommandAdmissionTests.cs:158`, `tests/Hexalith.Folders.Server.Tests/McpCliProcessAdmissionAndAuthorizationTests.cs:1444`, `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/AggregateActor.cs:1380`]
- [x] [Review][Patch] **Medium — Preserve legacy C03 audit-key validation.** The new closed v2 vocabulary rejects classification tokens the v1 REST endpoint accepts and previously forwarded successfully. Apply the closed vocabulary at the decorated boundary and retain the v1 behavior. [`src/Hexalith.Folders.Server/FolderDomainProcessor.cs:1498`, `src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs:3404`]
- [x] [Review][Patch] **Medium — Return a validation error for malformed intent.** New adapter `JsonException` failures, including folder or aggregate mismatches, fall into the Gateway's retryable 503 branch. The Gateway already maps `ArgumentException` from admission to a non-retryable 400. [`src/Hexalith.Folders.EventStoreExtensions/FoldersCanonicalIntentBuilder.cs:124`, `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Pipeline/SubmitCommandHandler.cs:163`]
- [x] [Review][Patch] **Medium — Propagate cancellation to C10 per-item work.** The token reaches batch uploads and preparation, while per-item reauthorization, path checks, and receipt inspection use `CancellationToken.None`. [`src/Hexalith.Folders.Server/FolderDomainProcessor.ContentBatch.cs:208`, `src/Hexalith.Folders.Server/FolderDomainProcessor.cs:1435`]
- [x] [Review][Patch] **Medium — Keep the caller key distinct from execution IDs in decorated results.** C10 labels the generated message ID as the `idempotencyKey` on success and can expose a derived item execution ID on a batch rejection. The positive test expects the generated value. [`src/Hexalith.Folders.Server/FolderDomainProcessor.ContentBatch.cs:200`, `src/Hexalith.Folders.Server/FolderDomainProcessor.ContentBatch.cs:247`, `tests/Hexalith.Folders.Server.Tests/McpCliProcessAdmissionAndAuthorizationTests.cs:388`]
- [x] [Review][Patch] **Medium — Test C10 lease expiry after preparation.** The decorated tests expire the lease before dispatch or throw during preparation. The existing test that advances the clock after preparation covers the legacy `items[]` path. Verify `LockExpired` and zero publications on the decorated path. [`src/Hexalith.Folders.Server/FolderDomainProcessor.ContentBatch.cs:241`, `tests/Hexalith.Folders.Server.Tests/WorkspaceContentProductionTests.cs:36`]
- [x] [Review][Patch] **Medium — Test the decorated C10 aggregate byte limit.** Existing runtime cases exercise per-file limits and small batches. Verify that individually valid items exceeding 10 MiB in aggregate are rejected before any content-store calls. [`src/Hexalith.Folders.Server/GatewayCommandPayloadTranslator.cs:716`, `tests/Hexalith.Folders.Server.Tests/McpCliProcessAdmissionAndAuthorizationTests.cs:1020`]
- [x] [Review][Defer] **High — C05 needs reserved actor routing from the McpCli head.** [`src/Hexalith.Folders.Contracts/Commands/ConfigureProviderBinding.cs:17`, `src/Hexalith.Folders.EventStoreExtensions/ConfigureProviderBindingIdempotencyIntentAdapter.cs:36`] — deferred: the existing routing handoff forwards the public binding reference while D2 requires the derived actor. The positive fixture supplies the actor directly. This remains a dependency for the all-13 result.
- [x] [Review][Defer] **High — C05 needs a contract-valid provider family value.** [`src/Hexalith.Folders.Contracts/Commands/ConfigureProviderBinding.cs:19`, `src/Hexalith.Folders/Aggregates/Organization/OrganizationProviderBindingCommandValidator.cs:7`] — deferred: the pre-existing 16-character minimum and the domain's short provider-kind tokens have no overlap. The positive fixture bypasses the contract by using a short provider kind.


The Folders patch pass completed nine findings. The deployed Gateway acceptance item remains open with C04 cutover qualification, pre-admission Folders authorization and key reconciliation, and receipt-first C10 intake. The signed callback tests verify receiver decisions and content-store state. Deployed acceptance still requires the real Gateway and actor to verify protected reads, durable append, and replay.

Release package-mode verification of the final patch set passed 155 EventStore tests, 131 focused Server tests, and 21 PD10 conformance tests. All three test projects built with zero warnings and errors.

`aspire start --non-interactive --isolated --apphost src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj` exited 2 before startup. The pinned Tenants source rejected EventStore SDK `5.5.1` as an unqualified catalog cohort.

#### Rejected

- `false` for the proposed native SDK read-back regression from a C10 batch-item fingerprint. The native evidence contract requires a `sha256:` key, and the decorated caller key cannot satisfy it. A native request using a different key fails the matching-key check before the fingerprint lookup. (`src/Hexalith.Folders.Server/Content/WorkspaceNativeEndpoints.Validation.cs:15`, `src/Hexalith.Folders.Server/Content/WorkspaceOperationEvidence.cs:63`)
- `false` for the proposed native SDK ambiguity when multiple C10 items share the decorated key. The evidence endpoint rejects that key format, so the accepted-key part of the lookup cannot select those items through the supported native request contract. (`src/Hexalith.Folders.Server/Content/WorkspaceNativeAddress.cs:10`, `src/Hexalith.Folders.Server/Content/WorkspaceOperationEvidence.cs:55`)

## Implementation Notes

- Implemented all six tasks across `Hexalith.Folders.Server`, `Hexalith.Folders`, `Hexalith.Folders.EventStoreExtensions`, `Hexalith.Folders.EventStore.Tests`, `Hexalith.Folders.Server.Tests`, `scripts/pd10-v2-story-owned-paths.txt`, and the pending PD10 conformance manifest (`story-12-2-v2-source-requalification-pending-2026-11-12.yaml`).
- Added `TranslatedFileMutationItem.cs` alongside `GatewayCommandPayloadTranslator.cs` to honor the single-type-per-file rule.
- Also relaxed `OrganizationProviderBindingCommandValidator` solely for `host_profile_ref` (`ProviderBindingProfileFingerprint.ProfileRefKey`) so uppercase-capable opaque `capabilityProfileRef` values validate cleanly while preserving strict policy validation for all other metadata keys.
- Verified Release/package CI solution build (0 warnings, 0 errors), `EventStore.Tests` (149/149), `Server.Tests` (1595/1595; 11 pre-existing environment-gated Not Run), `Contracts.Tests` McpCli (51/51) + `Pd10ConformanceSetTests` (21/21), and `OrganizationProviderBindingValidationTests` (36/36). All 8 I/O Matrix rows and all 12 triaged review patches verified directly against diff and tests; 4 pre-existing follow-ups logged in `deferred-work.md`.

## Spec Change Log

## Review Triage Log

- `false` (blind-hunter B1) — C05 `AggregateId == ProviderBindingActorId.Create(providerBindingRef)` is explicitly mandated by approved decision D2 so REST and Gateway share one EventStore stream; McpCli's `AggregateIdProperty` routing mismatch is a known documented gap (Story 5.12 E5 / Story 5.13 D2).
- `medium` -> `defer` (blind-hunter B2) — Pre-existing mismatch between Story 5.12 `ConfigureProviderBinding.ProviderFamilyRef` (16–128 chars) and pre-existing `OrganizationProviderBindingCommandValidator.SupportedProviderKinds` (`github`/`forgejo`/etc., 6–12 chars); not introduced by Story 5.13.
- `low` (blind-hunter B3, rejected) — Flattening 1-item `changes[]` intentionally preserves parity with single-file REST v1 (`BuildV1AndV2Pair("C10")`), omitting null `byteLength` normalizes omitted vs explicit null on remove, and `contentMediaType` has no pre-existing field on `FileMutationPayload`.
- `high` -> `patch` (blind-hunter B4) — Verified in `FolderDomainProcessor.ContentBatch.cs`: `ProcessDecoratedContentBatchAsync` uploads/verifies content before checking `item.ExpectedLockFence == initialState.WorkspaceLockFence`, omits `catch (UnauthorizedAccessException)` around `PrepareAsync`/`ListAsync` (misclassifying revocation as 503 `PolicyEvidenceUnavailable`), and passes `CancellationToken.None` instead of forwarding the request token.
- `medium` -> `patch` (blind-hunter B5) — Verified in `FoldersCanonicalIntentBuilder.cs:131-134` (`BuildNormalizedV2Guard` allows omitted `folderId` when `stripFolderId: true`), `FolderAccessIdempotencyIntent.cs:23-44` (treats payloads with `requestSchemaVersion` + no `operations` as v2), `ConfigureBranchRefPolicyIdempotencyIntentAdapter.cs:35-38` (skips guard on hybrid `branchRefPolicy` without `requestSchemaVersion`), and `MutateFilesIdempotencyIntentAdapter.cs:38-41` (accepts `changes` mixed with `requestSchemaVersion`/`items`). (`ReadTaskScope` allowing omitted `Extensions` is intentional for legacy adapter unit tests; `/process` enforces `extensions["taskId"]`.)
- `low` (blind-hunter B6, rejected) — Lowercase passthrough in `IsLowercaseSegment` and substring blocklists in `FolderCommandValidator.IsSafeEvidenceIdentifier` are pre-existing invariants preserved by Story 5.13 rather than defects caused by this diff.
- `medium` -> `defer` (blind-hunter B7) — Pre-existing `FolderDomainProcessor.CommandTypeClassification` and `FolderCommandRejected.NormalizeCommandTypeForRejection` omit C05/C06/C08/C13; neither method was altered by Story 5.13.
- `medium` -> `defer` (blind-hunter B8) — Pre-existing `FolderCommandValidator.MaxDisplayNameLength = 128` vs v2 Contracts 160-char `DisplayName` limit and unforwarded domain request fields (`ParentFolderId`/`MetadataClass`/`AuditMetadataKeys`); `FolderCanonicalSegmentIdentifier.IsValid` intentionally preserves legacy + opaque identifier compatibility per Story 5.12.
- `medium` -> `defer` (blind-hunter B9) — Pre-existing `FolderAclContract.DeriveAclEntryId` Base64Url encoding exceeds 128 chars for valid 80–128 char opaque `subjectRef` values; D3 explicitly binds existing `DeriveAclEntryId` without modifying `Hexalith.Folders.Contracts`.
- `medium` -> `patch` (blind-hunter B10) — Verified in `FoldersCanonicalIntentBuilder.cs:153-160`: `BuildNormalizedV2Guard` allows a smuggled root `repositoryBindingId` on C07 instead of throwing `JsonException`. (Omitted vs explicit null on v1 is pinned by `legacy-canonical-intents.json`.)
- `low` -> `patch` (blind-hunter B11) — `FolderCanonicalSegmentIdentifier.IsLowercaseSegment` XML doc (`:29-30`) still claims `/process` and rejection events enforce `IsLowercaseSegment`; direct doc update. (`CatalogPayloadTypes` is intentionally pinned to v1 payload types by existing catalog digest tests.)
- `medium` -> `patch` (blind-hunter B12) — Verified `Random.Shared.Next(10, 99)` in `McpCliProcessAdmissionAndAuthorizationTests.ExecuteRejectedAsync` creates non-deterministic birthday-collision risk, and `DenyBeforeAccessSafeDenialsPreventProtectedReadsAndStateMutations` lacks a valid-receipt tenant-access denial case (missing `PutFileStream` and multi-item rollback also covered under V1/V2).
- `low` (blind-hunter B13, rejected) — `tests/Hexalith.Folders.EventStore.Tests` is outside `scripts/pd10-v2-coverage-roots.txt` (false on PD10 omission), private nested test doubles inside a single top-level test class avoid unnecessary public/internal file sprawl, and JSON quote escaping in `legacy-canonical-intents.json` is cosmetic.
- `medium` -> `patch` (verification-gap V1, pre-verified) — Decorated v2 `MutateFiles` `PutFileStream` translation, `VerifyUploadAsync` receipt validation, and `MutateFilesIdempotencyIntentAdapter` `streamDescriptor.mediaType` parity have zero test coverage.
- `medium` -> `patch` (verification-gap V2, pre-verified) — Multi-item decorated `MutateFiles` `changes[]` batch execution and second-item failure atomic rollback in `ProcessDecoratedContentBatchAsync` have zero test coverage.
- `medium` -> `patch` (verification-gap V3, pre-verified) — Payload `folderId` vs envelope `AggregateId` mismatch guards in `FoldersCanonicalIntentBuilder`, `FolderAccessIdempotencyIntent`, `MutateFilesIdempotencyIntentAdapter`, and `GatewayCommandPayloadTranslator` have zero negative test coverage.
- `medium` -> `patch` (verification-gap V4, pre-verified) — `FolderCommandRejected.CanonicalIdentifierOrNull` `!FolderSensitiveDiagnosticDetector.IsSensitive` guard is masked by `"synthetic"` in all opaque-shaped corpus sentinels; add non-`"synthetic"` mixed-case credential cases (`ghp_...`, `glpat-...`, `Password...`).
- `medium` -> `patch` (verification-gap V5, pre-verified) — Legacy v1 `payload.TaskId != extensions["taskId"]` guards in `FolderDomainProcessor.cs:1112,1197,1280,1368` have zero test coverage.
- `high` -> `patch` (edge-case-hunter E1) — Verified in `FolderDomainProcessor.ContentBatch.cs:243-250`: missing `catch (UnauthorizedAccessException)` in second try block misclassifies mid-flight revocation during `PrepareAsync`/`ListAsync` as retryable `PolicyEvidenceUnavailable` (grouped with B4).
- `high` -> `patch` (edge-case-hunter E2) — Verified in `FolderDomainProcessor.ContentBatch.cs:80-129`: missing `item.ExpectedLockFence != initialState.WorkspaceLockFence` pre-check before `UploadAsync`/`VerifyUploadAsync` allows stale-fence content-store probes and orphan uploads (grouped with B4).
- `medium` -> `patch` (edge-case-hunter E3) — Verified in `FolderDomainProcessor.ContentBatch.cs:188-238`: `BatchItemKey` hashes `envelope.MessageId` before `ProcessSingleFileMutationAsync`, bypassing `FolderCommandValidator.IsSafeEvidenceIdentifier` on raw `envelope.MessageId` and `acceptedIdempotencyKey` before response echo/event persistence.
- `medium` -> `patch` (edge-case-hunter E4) — Verified in `GatewayCommandPayloadTranslator.cs:764-780`: `ownerFileId` only checks non-whitespace and length `<= 128`, missing `FolderFileIdentityState.IsCanonical` (and `WorkspaceFileMutationService` overwrites `OwnerFileId` on `add`, hiding malformed inputs).
- `medium` -> `patch` (edge-case-hunter E5) — Verified in `FolderAccessIdempotencyIntent.cs:23-44`: hybrid payload with `requestSchemaVersion` and no `operations` passes Gateway admission as v2 while `/process` dispatches as v1 and rejects (grouped with B5).
- `medium` -> `patch` (edge-case-hunter E6) — Verified in `MutateFilesIdempotencyIntentAdapter.cs:38-41`: hybrid payload mixing `changes` with `requestSchemaVersion` or `items` passes admission as decorated batch while `/process` routes to v1 (grouped with B5).

#### Resumed `quick` review (2026-12-07, against `bbe48c98` + pulled `references/Hexalith.EventStore` `65f49f196`)

- `high` -> `defer` (quick Q1, carried upstream blocker) — `SubmitCommandHandler.Handle` still runs `IdempotencyAdmissionCoordinator.AdmitAsync` and routes to `AggregateActor` (which rehydrates `event:1` and writes terminal idempotency/archive records on `DomainServiceSafeDenialException`) before Folders authorization runs; owned by `references/Hexalith.EventStore` (open Review Findings #2/#4, outside Folders scope). Companion test-doc overclaim patched (`medium` -> `patch`) in `tests/Hexalith.Folders.EventStore.Tests/McpCliGatewayToActorPersistenceTests.cs` to scope claims strictly to in-process zero domain-stream event appends and unchanged folded `FolderState`.
- `high` -> `defer` (quick Q2, carried upstream blocker) — `SubmitCommandHandler.Handle` executes `AdmitAsync` before `HumanAuthorityReceiptCodec.Issue` and Folders ACL, so a revoked/forged caller reusing an existing key can hit replay/conflict/expiry before Folders authorization; owned by `references/Hexalith.EventStore` (open Review Finding #2). Companion XML doc/comment accuracy patched (`medium` -> `patch`) in `McpCliGatewayToActorPersistenceTests.cs`.
- `high` -> `defer` (quick Q3, carried upstream blocker) — `McpCliGatewayToActorPersistenceTests` runs in-process with `NoOpEventPayloadProtectionService` and synthetic route catalogs rather than the deployed `Hexalith.Folders.EventStore` HTTP host, Dapr sidecar, and protected payload store; deployed-host qualification remains tracked in open Review Finding #4 and `docs/operations/mcpcli-folders-upstream-handoff.md`. Companion XML doc tightened (`medium` -> `patch`).
- `medium` -> `patch` (quick Q4) — Verified in `McpCliGatewayToActorPersistenceTests.cs:435-492`: `MalformedDecoratedPayloadsFailAtGatewayAdmissionBeforeActorOrProcess` XML doc promised duplicate C03 `auditMetadataKeys` coverage missing from the test body; patched by adding C03 duplicate `auditMetadataKeys` and payload-vs-extension `taskId` mismatch cases asserting non-retryable HTTP `400` `IdempotencyAdmissionFailureException` and zero `/process` calls.
- `high` -> `defer` (quick Q5, carried upstream blockers) — C04 live-claim migration, C10 receipt-first archive carrier (also excluded from agent enrollment under AD-23 K12), intake `idempotencyKey` equality (`IdempotencyIntentCommand` lacks `IdempotencyKey`), and C05 reserved-actor routing / `ProviderFamilyRef` 16-char minimum remain tracked in open Review Findings #1–#3 and C05 deferrals.
- `low` (quick Q6, rejected — carried B13) — 15 private nested test doubles inside single top-level test class `McpCliGatewayToActorPersistenceTests` follow established `tests/Hexalith.Folders.EventStore.Tests` convention (`McpCliCommandAdmissionTests.cs`) without expanding public/internal surface.

#### Resumed `quick` review (2026-12-08, against `78c95bde` + `references/Hexalith.EventStore` `65f49f196`)

- `high` -> `patch` (quick R1) — Verified in `src/Hexalith.Folders.EventStoreExtensions/FolderAccessIdempotencyIntent.cs:27-51`: `effect` rejection only ran in the `else` branch (decorated payload), allowing direct Gateway callers sending `operations`-shaped C08/C13 payloads with caller-supplied `effect` to pass admission or hit `Replay`; patched by rejecting any caller-supplied `effect` unconditionally before branching on `operations`.
- `medium` -> `patch` (quick R2) — Verified in `src/Hexalith.Folders.EventStoreExtensions/GatewayCommandIntentAdapter.cs:74-78,139-140`: `IsProcessIdentifier` checked only `StreamNameSegment.IsValid` and `ProviderCredentialShape`, diverging from `/process` `FolderCommandValidator.IsSafeEvidenceIdentifier` on decorated `idempotencyKey` and non-task-scoped `extensions["taskId"]`; patched via `DecoratedCommandContentEvidence.IsSafeEvidenceIdentifier` matching the `/process` blocklists.
- `medium` -> `patch` (quick R3) — Verified in `src/Hexalith.Folders.EventStoreExtensions/GatewayCommandIntentAdapter.cs:166-209` and `src/Hexalith.Folders.Server/GatewayCommandPayloadTranslator.cs:719-724`: Gateway C10 batch admission omitted conflicting-path, path-policy, and canonical `ownerFileId` checks, and `/process` collapsed duplicate `operationId` into `PathPolicyDenied`; patched both and added regression tests.
- `high` -> `defer` (quick R4) — carried: decorated payload `idempotencyKey` equality against authoritative Gateway admission key requires `IdempotencyIntentCommand` upstream change in `references/Hexalith.EventStore` (`65f49f196` unchanged; prior quick Q5).
- `high` -> `defer` (quick R5) — carried: Gateway admission and `AggregateActor` rehydration run before Folders authorization in `references/Hexalith.EventStore` (`65f49f196` unchanged; open Review Findings #2/#4, prior quick Q1/Q2).
- `high` -> `defer` (quick R6) — carried: retained v1 C04 `ConfigureBranchRefPolicy` live-claim migration/cutover qualification remains an operational/owner prerequisite (open Review Finding #1, prior quick Q5).
- `high` -> `defer` (quick R7) — carried: C10 inline file bodies are archived verbatim by `ArchivedCommandExtensions` in `references/Hexalith.EventStore` (`65f49f196` unchanged; open Review Finding #3, AD-23 K12 excluded, prior quick Q5).
- `high` -> `defer` (quick R8) — carried: C05 `ConfigureProviderBinding` McpCli reserved-actor routing and 16-char `ProviderFamilyRef` minimum mismatch remain tracked upstream/contract deferrals (prior blind-hunter B1/B2, quick Q5).
- `high` -> `defer` (quick R9) — carried: deployed multi-process Gateway/Dapr/protected-store qualification remains open (open Review Finding #4, prior quick Q3).

### Follow-up patch review

- Verified and corrected admission versus callback validation for credential-shaped identifiers, enum tokens, explicit nulls, and C10 transport evidence. The validated payload caller key now supplies decorated result metadata. The Gateway owner handoff tracks equality with the authoritative request key.
- Verified and corrected batch lifecycle and lock-fence checks, file-version and path-evidence preflight, revocation classification during content access, and legacy commit audit-key compatibility. Retained C10 operations short-circuit before uploading again.
- Added registered-adapter tests for legacy validation response mapping and decorated invalid input, plus signed callback cases for path and version rollback, per-item cancellation, post-prepare expiry, and the aggregate byte ceiling. The expiry case checks visible content and the receiver's rejection. Rejected-preparation recovery requires the deployed actor proof.
- Carried the approved C04, Gateway authorization, and inline archive dependencies, the two C05 deferrals, and the deployed Gateway-to-actor acceptance item.
- **2026-12-07 resumed verification pass (against `bbe48c98` and pulled `references/Hexalith.EventStore` `65f49f196`):** Added `tests/Hexalith.Folders.EventStore.Tests/McpCliGatewayToActorPersistenceTests.cs` (and internal options accessors on `FoldersDeclaredAdmissionFixture.cs`) proving in-process `SubmitCommandHandler` → `IdempotencyAdmissionCoordinator` → `IdempotencyAdmissionActor` → `CommandRouter` → `AggregateActor` → `DaprDomainServiceInvoker` → signed `POST /process` (`FoldersDomainAuthorizationAdmissionStage` + `FolderDomainProcessor`) for the C06 → C08 → C13 lifecycle, real replay/conflict/25h-expiry, malformed decorated intake rejection (C08 `effect`, missing C06 `taskId`, duplicate C03 `auditMetadataKeys`, C03 task mismatch), and zero domain-stream event appends / unchanged folded `FolderState` on unauthorized, revoked-ACL, forged-tenant, and revoked-tenant denials. Confirmed against EventStore `65f49f196` that the 4 unchecked `[Review][Patch]` items remain genuinely blocked upstream (`SubmitCommandHandler`, `IdempotencyIntentCommand`, and `ArchivedCommandExtensions` were unchanged in `a08ca16db..65f49f196`); Story 5.13 therefore remains open in the sprint tracker until those upstream/deployed gates close.

- **2026-12-08 resumed `quick` review patch pass (against `78c95bde` and `references/Hexalith.EventStore` `65f49f196`):** Hardened Gateway pre-admission parity in `FolderAccessIdempotencyIntent` (unconditional `effect` rejection across both `operations`-shaped and decorated C08/C13 payloads), `DecoratedCommandContentEvidence` + `GatewayCommandIntentAdapter` (evidence-safety identifier screening matching `FolderCommandValidator.IsSafeEvidenceIdentifier`, plus C10 batch conflicting-path, path-policy, and canonical `ownerFileId` validation), and `GatewayCommandPayloadTranslator` (returning `ValidationFailed` instead of `PathPolicyDenied` for duplicate C10 `operationId`s). Added regression tests in `McpCliCommandAdmissionTests` and `McpCliProcessAdmissionAndAuthorizationTests` and refreshed the PD10 conformance manifest. The 6 carried upstream/deployed-host findings remain blocked on `references/Hexalith.EventStore` (`65f49f196` unchanged).

## Verification

**Commands:**
- `dotnet build Hexalith.Folders.CI.slnx --configuration Release -p:UseHexalithProjectReferences=false -warnaserror -m:1` -- expected: 0 warnings, 0 errors.
- `dotnet tests/Hexalith.Folders.EventStore.Tests/bin/Release/net11.0/Hexalith.Folders.EventStore.Tests.dll -noLogo -noColor` -- expected: all passed, 0 failed.
- `dotnet tests/Hexalith.Folders.Server.Tests/bin/Release/net11.0/Hexalith.Folders.Server.Tests.dll -noLogo -noColor` -- expected: all passed, 0 failed.
- `dotnet tests/Hexalith.Folders.Contracts.Tests/bin/Release/net11.0/Hexalith.Folders.Contracts.Tests.dll -noLogo -noColor -namespace Hexalith.Folders.Contracts.Tests.McpCli` and `-class Hexalith.Folders.Contracts.Tests.OpenApi.Pd10ConformanceSetTests` (run separately because xUnit v3 ANDs `-namespace` and `-class`) -- expected: all passed, 0 failed.

**Recorded results (2026-12-08, post-review-patch):**
- Release CI build (`Hexalith.Folders.CI.slnx`, `-p:UseHexalithProjectReferences=false -warnaserror -m:1`): **0 warnings, 0 errors**.
- `Hexalith.Folders.EventStore.Tests` (Release): **274 passed, 0 errors, 0 failed, 0 skipped, 0 not run** (includes new `GatewayAdmissionRejectsOperationsShapedAccessEffectUnsafeIdentifiersAndInvalidC10BatchMetadata`).
- `Hexalith.Folders.Contracts.Tests` (Release): `McpCli` **51 passed, 0 failed, 0 skipped**; `Pd10ConformanceSetTests` **21 passed, 0 failed, 0 skipped**.
- `Hexalith.Folders.Server.Tests` (Release): full suite **2,051 total (2,040 passed, 11 pre-existing explicit environment-gated Not Run), 0 errors, 0 failed, 0 skipped** (includes duplicate C10 `operationId` -> `ValidationFailed` regression check).
