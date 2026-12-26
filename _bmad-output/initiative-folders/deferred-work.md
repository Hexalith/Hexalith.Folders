# Deferred Work

### DW-1: Author the production ops-console diagnostics projection

origin: migrated from legacy ledger ("Deferred from: bmad-correct-course seed-backed read-model decision (2026-07-07)"), 2026-08-24
location: src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:104
reason: `IOpsConsoleDiagnosticsReadModel` deployed default is `InMemoryOpsConsoleDiagnosticsReadModel` (`src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:104`, `TryAddSingleton`) — seven views (readiness, lock, dirty-state, failed-operation, provider-status, sync-status, projection-freshness) — **seed-only, no projection anywhere.** `.Save(...)` is called only in tests; production returns safe `NotFoundSafe`. Deferred to **Epic 11 Story 11.10** (owner Amelia / Winston): author + register an EventStore-backed projection in a Server-referenceable project.
status: open

### DW-2: Author the production workspace-transition-evidence projection

origin: migrated from legacy ledger ("Deferred from: bmad-correct-course seed-backed read-model decision (2026-07-07)"), 2026-08-24
location: src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:86
reason: `IWorkspaceTransitionEvidenceReadModel` deployed default is `InMemoryWorkspaceTransitionEvidenceReadModel` (`src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:86`, `TryAddSingleton`) — C6 lifecycle transition evidence (FR46) — **seed-only, no projection anywhere.** Deferred to Epic 11 Story 11.10 (owner Amelia / Winston): author and register an EventStore-backed projection in a Server-referenceable project.
status: open

### DW-3: Scope note: sibling read models already have deterministic projection logic

origin: migrated from legacy ledger ("Deferred from: bmad-correct-course seed-backed read-model decision (2026-07-07)"), 2026-08-24
location: src/Hexalith.Folders/Aggregates/Folder/InMemoryFolderRepository.cs:233-289
reason: **Scope note (distinguishes these two from the sibling read models):** the six event-replay-projected read models — folder lifecycle, branch/ref policy, workspace lock, workspace status, cleanup status, task status — already have deterministic projection logic in `InMemoryFolderRepository` (`src/Hexalith.Folders/Aggregates/Folder/InMemoryFolderRepository.cs:233-289`) and are pinned by Story 4.15 (NFR52). Their remaining gap is production EventStore wiring only. The two read models above have **no** projection logic today, so Story 11.10 must **author** the projection as well as wire it.
status: open

### DW-4: NFR posture: NFR51 (read-model-based console) and NFR52 (empty-rebuild determinism) remain honestly covered

origin: migrated from legacy ledger ("Deferred from: bmad-correct-course seed-backed read-model decision (2026-07-07)"), 2026-08-24
location: docs/exit-criteria/nfr-traceability.md
reason: **NFR posture:** NFR51 (read-model-based console) and NFR52 (empty-rebuild determinism) remain honestly covered — the console is read-model-based and an unpopulated production read model returns deterministically empty. `docs/exit-criteria/nfr-traceability.md` rows left unchanged (fingerprinted governance rows). Optional gate-lockstep follow-up (owner Murat) if the deferral should be surfaced on the NFR51/NFR52 rows.
status: open

### DW-5: `FolderDomainProcessor:50-52` `command.CommandType` case-sensitivity

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 4 (2026-05-20)"), 2026-08-24
location: FolderDomainProcessor:50-52
reason: `FolderDomainProcessor:50-52` `command.CommandType` case-sensitivity — CommandType is canonical and emitted by the REST endpoint; case-mismatched arrival implies an upstream bug, not a wire concern. Deferred — pre-existing convention.
status: open

### DW-6: `LayeredAuthBackedFolderArchiveAclEvidenceProvider:23-39` trailing-whitespace tenant mismatch

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 4 (2026-05-20)"), 2026-08-24
location: LayeredAuthBackedFolderArchiveAclEvidenceProvider:23-39
reason: `LayeredAuthBackedFolderArchiveAclEvidenceProvider:23-39` trailing-whitespace tenant mismatch — depends on upstream tenant normalization invariants enforced by layered authorization. Deferred — out-of-scope normalization concern; revisit if a non-normalized identifier path emerges.
status: open

### DW-7: `FolderCommandRejected.Create` callable via reflection bypass

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 4 (2026-05-20)"), 2026-08-24
location: src/Hexalith.Folders.Server/FolderCommandRejected.cs:59-78
reason: `FolderCommandRejected.Create` callable via reflection bypass [`src/Hexalith.Folders.Server/FolderCommandRejected.cs:59-78`] — System.Text.Json does not deserialize records with a private constructor unless `[JsonConstructor]` is explicitly applied; no realistic attack vector today. Deferred — revisit if the rejection type joins any deserialization surface.
status: open

### DW-8: Concurrent identical-fingerprint clock skew at `InMemoryFolderRepository:56-91`

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 4 (2026-05-20)"), 2026-08-24
archived: 2026-11-24

### DW-9: (Round-3 echo) `IDomainProcessor.ProcessAsync` lacks `CancellationToken`, so `FolderDomainProcessor` passes `CancellationToken.None` into evidence providers

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 4 (2026-05-20)"), 2026-08-24
archived: 2026-11-30

### DW-10: (Round-3 echo) `InMemoryFolderRepository` mixes `lock (_gate)` with an internal `ConcurrentDictionary`

status: done 2026-08-28
resolution: resolved by sweep bundle dw-inmemory-repository-lock-cleanup
resolution-undo: 0f576fc559595d239f0a8032672b2a2033e87f3e1ec77133cdd65ef323dca046 2026-08-28 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 4 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-11: (Round-3 echo) `FolderCommandRejected` projection/event-routing boundary between `IFolderEvent` (projection-bound) and `IRejectionEvent` (gateway-bound) is implicit

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 4 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-12: Add gateway 5xx Theory cases for 503/505/507/599 in `ArchiveFolderEndpointShouldMapGatewayServerErrorsToSafeUnavailable`

status: done 2026-08-28
resolution: resolved by sweep bundle dw-archive-endpoint-hardening
resolution-undo: 6f917a24a4b79a2f7714e8b3186622f47192753a30463ad014765f32d9daddf9 2026-08-28 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-13: Add a `GatewayCorrelationRegex` header-injection Theory in `ArchiveFolderEndpointTests` proving CR/LF / oversized / control-character bytes are rejected before being reflected into `X-Correlation-Id`

status: done 2026-08-28
resolution: resolved by sweep bundle dw-archive-endpoint-hardening
resolution-undo: 6f917a24a4b79a2f7714e8b3186622f47192753a30463ad014765f32d9daddf9 2026-08-28 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-14: Add a cancel-mid-flight integration test to `ArchiveFolderProcessWiringTests` that exercises the in-processor cancellation/cleanup path (current `CancelledRequestShouldStopBeforeGatewayRoundTrip`…

status: done 2026-08-28
resolution: resolved by sweep bundle dw-archive-process-integration
resolution-undo: d36348236959b561c92d23156c47b3ced1f7bf75ebe08511194d0dafa28cce3e 2026-08-28 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-15: Replace `InProcessEventStoreGatewayClient.ToGatewayException`'s ad-hoc `FolderResultCode → HTTP status` mapping with a shared mapping path used by the production EventStore gateway

status: done 2026-08-29
resolution: resolved by sweep bundle dw-archive-gateway-canonical-mapping
resolution-undo: 131c1f336964dd52c5eba9e851a53d7590b7df8753625e01e11ab2eda25ad0ee 2026-08-29 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-16: Add `FolderCommandRejected` to `FolderArchiveMetadataLeakageTests` sentinel iteration so every `tests/fixtures/audit-leakage-corpus.json` value is asserted absent across the new rejection-event…

status: done 2026-08-29
resolution: resolved by sweep bundle dw-archive-leakage-regression-coverage
resolution-undo: 97be6c1f7934e86d73a377d9abaf72fc20778f943083b4fcbdef5459ac0f70be 2026-08-29 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-17: Add `ArchiveRequestShouldReturnIdempotentReplayWhenSameKeyEquivalentPayloadIsResubmitted` integration test covering REST → gateway → `/process` → gate same-key + equivalent-payload replay path

status: done 2026-08-28
resolution: resolved by sweep bundle dw-archive-process-integration
resolution-undo: d36348236959b561c92d23156c47b3ced1f7bf75ebe08511194d0dafa28cce3e 2026-08-28 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-18: Add a foreign-tenant smuggling integration test (`ArchiveRequestShouldRejectWhenEnvelopeTenantDisagreesWithAuthenticatedTenant`)

status: done 2026-08-28
resolution: resolved by sweep bundle dw-archive-process-integration
resolution-undo: d36348236959b561c92d23156c47b3ced1f7bf75ebe08511194d0dafa28cce3e 2026-08-28 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-19: Add a `DenyingFolderArchivePolicyEvidenceProvider` test fake and an integration test exercising the AC8 policy-denied path end-to-end through `/process`

status: done 2026-08-28
resolution: resolved by sweep bundle dw-archive-process-integration
resolution-undo: d36348236959b561c92d23156c47b3ced1f7bf75ebe08511194d0dafa28cce3e 2026-08-28 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-20: `IDomainProcessor.ProcessAsync` lacks `CancellationToken`, so `FolderDomainProcessor` passes `CancellationToken.None` into the ACL/policy evidence providers

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
location: IDomainProcessor.ProcessAsync
reason: `IDomainProcessor.ProcessAsync` lacks `CancellationToken`, so `FolderDomainProcessor` passes `CancellationToken.None` into the ACL/policy evidence providers. ADR 0001 explicitly accepts this tradeoff (providers are deterministic in-memory operations bounded by the layered-auth context). Deferred — revisit when the EventStore framework's `IDomainProcessor` contract gains a CT.
status: done 2026-12-04
resolution: The async callback already forwarded cancellation for archive. The remaining creation, grant/revoke, provider binding, branch-policy and workspace evidence paths now receive the callback token before producing a decision. The tokenless processor entry point is unchanged. Native completion detaches before the first recovery-capable SDK listing, and ongoing Git and SDK operations finish local work independently of callback cancellation. Regression coverage verifies signed cancellation before acceptance, no preparation append on late cancellation, and native completion across the cancellation boundary without claiming delivery of an actor reply.

### DW-21: `InMemoryFolderRepository` mixes `lock (_gate)` with an internal `ConcurrentDictionary`; the lock is the real serialization primitive and the dictionary's thread-safety adds nothing

status: done 2026-08-28
resolution: resolved by sweep bundle dw-inmemory-repository-lock-cleanup
resolution-undo: 0f576fc559595d239f0a8032672b2a2033e87f3e1ec77133cdd65ef323dca046 2026-08-28 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-22: `SequentialRequestsShouldNotReusePriorLayeredAuthorizationEvidence` does not detect a scenario where the scoped accessor is accidentally re-registered as singleton; a singleton accessor with…

status: done 2026-08-29
resolution: resolved by sweep bundle dw-archive-accessor-lifetime-guard
resolution-undo: 8074c733b44d14cabce95cbf923fe8eeda11ad3a80fa107663b65ae29345066c 2026-08-29 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-23: `FolderCommandRejected` is a new `IRejectionEvent` type; the projection/event-routing boundary between `IFolderEvent` (projection-bound) and `IRejectionEvent` (gateway-bound) is implicit

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-24: Validator-version fingerprint skew — cross-deploy `IsSafeEvidenceIdentifier` changes can invalidate prior idempotency replay

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
location: IsSafeEvidenceIdentifier
reason: Validator-version fingerprint skew — cross-deploy `IsSafeEvidenceIdentifier` changes can invalidate prior idempotency replay. Deferred — needs a versioned-validator regression test once a second validator version exists.
status: open

### DW-25: `FolderListProjection.Apply` throw-on-missing-create tears down multi-tenant rebuild while `FolderStateApply` is per-stream

status: done 2026-08-28
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-26: `FolderArchiveAclEvidence` is an unsigned value object

status: done 2026-08-25
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-27: `FolderState` six adjacent same-typed nullable-string parameters (silent-swap risk on positional construction)

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
location: FolderState
reason: `FolderState` six adjacent same-typed nullable-string parameters (silent-swap risk on positional construction) — current callers use `with`-syntax. Deferred — revisit if a positional caller is introduced.
status: open

### DW-28: `FolderArchived.IdempotencyFingerprint` non-empty invariant undocumented at event level

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
archived: 2026-11-30

### DW-29: `ArchiveFolder.PayloadTenantId` with malformed segment matching the authoritative tenant — narrow edge case. Deferred — revisit if payload-tenant smuggling becomes a verified threat.

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-30: `ArchiveFolderClientConformanceTests` parameter-order assertion is brittle to NSwag generator changes

status: done 2026-09-02
resolution: resolved by sweep bundle dw-generated-client-conformance
resolution-undo: ef4b096a597db99515c9fb5fd152ab76f1be034dca947c7297c3c5207593bd6f 2026-09-02 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-31: `FolderArchiveMetadataLeakageTests` asserts the validator's input restriction indirectly via factory defaults

status: done 2026-08-29
resolution: resolved by sweep bundle dw-archive-leakage-regression-coverage
resolution-undo: 97be6c1f7934e86d73a377d9abaf72fc20778f943083b4fcbdef5459ac0f70be 2026-08-29 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-32: Untested branches: `FolderArchivePolicyOutcome.ScopeMismatch`, several `FolderArchiveAclOutcome` variants, `FolderAppendOutcome.FingerprintConflict` mapping

status: done 2026-08-29
resolution: resolved by sweep bundle dw-archive-gate-outcome-coverage
resolution-undo: 42f54c5f9b4c96c48c0c8c4827569fd192cf4549979c3bcd8a2d0f77e64b9233 2026-08-29 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-33: `FolderArchiveTenantGate(TimeProvider)` constructor never exercised by tests or production callers. Deferred — moot until the gate is wired.

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-34: No `CancellationToken` propagation through `FolderArchiveTenantGate.Handle` or `IFolderRepository` methods. Deferred — moot until the gate is wired; add async port at the same time.

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
archived: 2026-11-30

### DW-35: `EffectivePermissionsActionCatalog` insertion order untested — cosmetic until a positional consumer appears. Deferred.

status: done 2026-08-29
resolution: resolved by sweep bundle dw-effective-action-contracts
resolution-undo: 8c06abcaac18bf48049224e367f28b74323a66545b9d73cdbce66560c048d443 2026-08-29 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-36: `IFolderEvent` interface coupling — `FolderProjectionEnvelope.Event` was widened from `FolderCreated` to `IFolderEvent`

status: done 2026-09-01
origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation (2026-05-20)"), 2026-08-24
archived: 2026-09-18

### DW-37: Archive metadata fields not cleared on a hypothetical unarchive event

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation (2026-05-20)"), 2026-08-24
location: FolderState.LifecycleState
reason: Archive metadata fields not cleared on a hypothetical unarchive event — `FolderState.LifecycleState`, archive reason category, and projection archived-at fields would need a reset path if restore/unarchive is introduced. Deferred — Story 2.8 explicitly excludes restore/unarchive (AC14, regression traps); revisit when a restore/unarchive story is scoped.
status: open

### DW-38: AC10 "archive reason category" surfacing on `FolderLifecycleStatus`

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation (2026-05-20)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:7165-7185
reason: AC10 "archive reason category" surfacing on `FolderLifecycleStatus` — the `FolderLifecycleStatus` schema [`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:7165-7185`] is `additionalProperties: false` and has no reason field. Adding the field requires a Contract Spine update via the contract-workflow story path per the Do-Not-Touch rule.
status: open
decision: 2026-08-25 Add archive reason — Add optional archiveReasonCode through the contract workflow and regenerate every consumer.

### DW-39: `FolderAuthorizationDenialMapper` emits non-canonical categories

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders.Server/FolderAuthorizationDenialMapper.cs:45-70
reason: `FolderAuthorizationDenialMapper` emits non-canonical categories (`not_found_to_caller`, `policy_denied`, `policy_evidence_unavailable`) [`src/Hexalith.Folders.Server/FolderAuthorizationDenialMapper.cs:45-70`] — deferred, pre-existing from Story 2.6 and shared by other endpoints; fixing requires a coordinated category-vocabulary update across operations and SDK callers.
status: open
decision: 2026-08-25 Promote existing tokens — Add the deployed tokens to the canonical vocabulary, oracle, documentation, and contract checks without changing the wire.

### DW-40: `FolderLifecycleStatus.lifecycleState` schema conflates lifecycle and binding tokens

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:7076-7089
reason: `FolderLifecycleStatus.lifecycleState` schema conflates lifecycle and binding tokens [`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:7076-7089`] — deferred, Contract Spine design; the implementation conforms to the spec as written. Adjusting requires a contract-workflow story.
status: open
decision: 2026-08-25 Separate dimensions — Add versioned lifecycle and binding fields with compatibility mapping for the existing combined field.

### DW-41: Wire the lifecycle-status read model in production

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:42
reason: `InMemoryFolderLifecycleStatusReadModel` registered as production default [`src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:42`] — deferred, intentional pattern matching `InMemoryFolderTenantAccessProjectionStore` and `InMemoryEffectivePermissionsReadModel`. Production deployment is expected to register the real implementation; revisit in Epic 7 production wiring. A later 2026-07-07 course correction superseded the stale Epic 7 ownership and moved production projection wiring to Epic 11 Story 11.10.
status: done 2026-12-04
resolution: The production Server calls `AddFoldersOperationalStatusPersistence`, which replaces the in-memory lifecycle reader with `EventStoreOperationalStatusReadModel`.

### DW-42: Singleton lifetime for query handler and read model risks captive dependency if any collaborator becomes scoped

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
archived: 2026-11-30

### DW-43: `DiagnosticSentinels` on `FolderLifecycleStatusReadModelSnapshot` is never read by the handler

status: done 2026-09-01
origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
archived: 2026-09-18

### DW-44: `HasNoBindingReferences` duplicates `HasValue` logic [`src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:321-326`] — deferred, cosmetic consolidation.

status: done 2026-09-02
resolution: resolved by sweep bundle dw-lifecycle-result-normalization
resolution-undo: 20384003a3ab721aa676d555ac211048ed294c230b6d2536c139f25928f3d33e 2026-09-02 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
archived: 2026-09-18

### DW-45: `Save` is not on `IFolderLifecycleStatusReadModel` interface

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
archived: 2026-11-30

### DW-46: `FolderLifecycleProjectionState.Unknown` is handled by the switch's `_` arm, never matched by name

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
archived: 2026-09-18

### DW-47: Test files use `ConfigureAwait(true)` while production handler uses `ConfigureAwait(false)` [`tests/Hexalith.Folders.Tests/Queries/Folders/*.cs`] — deferred, style inconsistency.

status: done 2026-09-02
resolution: resolved by sweep bundle dw-lifecycle-test-hygiene
resolution-undo: 9ffcf9ab21c47fbee1041561963d8a61a6e0c8d5a978d40e48b6584ea52dfbcb 2026-09-02 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
archived: 2026-09-18

### DW-48: `ActorSafeIdentifier: "actor_present"` magic string [`src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:43`] — deferred, extract to a named constant.

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
archived: 2026-09-18

### DW-49: `AllowedOutcome` and `DeniedSafeOutcome` string constants in handler instead of an enum

status: done 2026-09-02
resolution: resolved by sweep bundle dw-lifecycle-result-normalization
resolution-undo: 20384003a3ab721aa676d555ac211048ed294c230b6d2536c139f25928f3d33e 2026-09-02 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
archived: 2026-09-18

### DW-50: `ReasonCode` null-coalesce ordering is inconsistent across branches and can bury handler-determined reasons

status: done 2026-09-02
resolution: resolved by sweep bundle dw-lifecycle-result-normalization
resolution-undo: 20384003a3ab721aa676d555ac211048ed294c230b6d2536c139f25928f3d33e 2026-09-02 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
archived: 2026-09-18

### DW-51: Snapshot freshness mutation idiom repeated and `ProjectionWatermark` preserved on `Unavailable` outcomes

status: done 2026-09-02
resolution: resolved by sweep bundle dw-lifecycle-result-normalization
resolution-undo: 20384003a3ab721aa676d555ac211048ed294c230b6d2536c139f25928f3d33e 2026-09-02 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
archived: 2026-09-18

### DW-52: `LifecycleStatusClientConformanceTests` asserts `methods.Single(m => ...)` and locks NSwag parameter mangling

status: done 2026-09-02
resolution: resolved by sweep bundle dw-generated-client-conformance
resolution-undo: ef4b096a597db99515c9fb5fd152ab76f1be034dca947c7297c3c5207593bd6f 2026-09-02 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
archived: 2026-09-18

### DW-53: `MapFoldersServerEndpointsShouldRegisterLifecycleStatusRoute` builds an app without `await using` disposal

status: done 2026-09-02
resolution: resolved by sweep bundle dw-lifecycle-test-hygiene
resolution-undo: 9ffcf9ab21c47fbee1041561963d8a61a6e0c8d5a978d40e48b6584ea52dfbcb 2026-09-02 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
archived: 2026-09-18

### DW-54: `FolderLifecycleStatusTestSupport` builds `EventStoreClaimTransformEvidence.Allowed(...)` with nullable tenant/principal parameters

status: done 2026-09-02
resolution: resolved by sweep bundle dw-lifecycle-test-hygiene
resolution-undo: 9ffcf9ab21c47fbee1041561963d8a61a6e0c8d5a978d40e48b6584ea52dfbcb 2026-09-02 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
archived: 2026-09-18

### DW-55: Lifecycle 200 response does not echo `taskId` body field even when `X-Hexalith-Task-Id` is read

status: done 2026-08-25
origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
archived: 2026-09-18

### DW-56: AC #9 principal-source classes are not surfaced in the response

origin: migrated from legacy ledger ("Deferred from: code review of 2-5-inspect-effective-permissions (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Authorization/EffectivePermissionsQueryResult.cs
reason: AC #9 principal-source classes are not surfaced in the response [`src/Hexalith.Folders/Authorization/EffectivePermissionsQueryResult.cs`] — deferred, requires Contract Spine extension via the contract workflow. `EffectivePermissionEvidenceSource` is computed internally; OpenAPI `EffectivePermissions` schema is `additionalProperties: false`. Project rule "Do Not Touch" forbids changing the Contract Spine outside a dedicated contract-workflow story.
status: open
decision: 2026-08-25 Add sanitized sources — Add a sanitized principalSources field through the contract workflow and regenerate clients.

### DW-57: AC #5/#6 action-token granularity is collapsed to `FolderPermissionLevel`

origin: migrated from legacy ledger ("Deferred from: code review of 2-5-inspect-effective-permissions (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Authorization/EffectivePermissionsActionCatalog.cs
reason: AC #5/#6 action-token granularity is collapsed to `FolderPermissionLevel` (`read/write/administer`) [`src/Hexalith.Folders/Authorization/EffectivePermissionsActionCatalog.cs`] — deferred, same Contract Spine constraint as above. Per-action revoke precedence is still computed correctly inside `Compute` (revokes win over grants per `(principal, action)` tuple); the response shape does not expose the per-action distinction. Granular exposure requires a contract-workflow story.
status: open
decision: 2026-08-25 Add action grants — Add an additive granular action-grants field while preserving existing coarse levels, then regenerate clients.

### DW-58: `InMemoryEffectivePermissionsReadModel` key scope is `(managedTenantId, folderId)` only

origin: migrated from legacy ledger ("Deferred from: code review of 2-5-inspect-effective-permissions (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Authorization/InMemoryEffectivePermissionsReadModel.cs:27
reason: `InMemoryEffectivePermissionsReadModel` key scope is `(managedTenantId, folderId)` only [`src/Hexalith.Folders/Authorization/InMemoryEffectivePermissionsReadModel.cs:27`] — deferred, testing-only seam; project context "Critical Don't-Miss" requires production cache keys scoped by authoritative tenant, folder, principal, task/workspace scope, revocation watermark, and read-consistency class. The handler post-filters evidence rows by principal so the response is correct today. Revisit when a durable production read model replaces the in-memory implementation.
status: done 2026-12-04
resolution: The production Server and Workers replace `InMemoryEffectivePermissionsReadModel` with the EventStore reader. The durable tenant/folder row is source data, and the reader evaluates scope, freshness and effective permissions per request.

### DW-59: `EffectivePermissionPrincipal` record equality is case-sensitive on `PrincipalId`

origin: migrated from legacy ledger ("Deferred from: code review of 2-5-inspect-effective-permissions (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Authorization/EffectivePermissionPrincipal.cs
reason: `EffectivePermissionPrincipal` record equality is case-sensitive on `PrincipalId` [`src/Hexalith.Folders/Authorization/EffectivePermissionPrincipal.cs`] — deferred, convention; production auth pipeline is expected to canonicalize casing before the handler sees it. Add explicit `StringComparer.OrdinalIgnoreCase` or pipeline-side normalization when a real IDP integration requires it.
status: open
decision: 2026-08-28 Normalize per identity provider — Define provider-aware canonicalization at the authentication boundary, document it, and add equality and projection tests.
decision: 2026-08-28 Normalize per identity provider — Define provider-aware canonicalization at the authentication boundary, document it, and add equality and projection tests.

### DW-60: `EffectivePermissionsTaskScope.AllowedActions` is `IReadOnlySet<string>` without an enforced comparer

status: done 2026-08-29
resolution: resolved by sweep bundle dw-effective-action-contracts
resolution-undo: 8c06abcaac18bf48049224e367f28b74323a66545b9d73cdbce66560c048d443 2026-08-29 7374617475733a206f70656e
origin: migrated from legacy ledger ("Deferred from: code review of 2-5-inspect-effective-permissions (2026-05-19)"), 2026-08-24
archived: 2026-09-18

### DW-61: Async port for `FolderAccessTenantGate` [`src/Hexalith.Folders/Aggregates/Folder/FolderAccessTenantGate.cs`]

origin: migrated from legacy ledger ("Deferred from: code review of 2-4-grant-and-revoke-folder-access (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Aggregates/Folder/FolderAccessTenantGate.cs
reason: Async port for `FolderAccessTenantGate` [`src/Hexalith.Folders/Aggregates/Folder/FolderAccessTenantGate.cs`] — deferred, pre-existing; `IFolderRepository` is synchronous from Story 2.3. Revisit when EventStore integration replaces the repository with an async port that propagates `CancellationToken`.
status: open

### DW-62: Idempotency key collision risk when new significant fields are added to `FolderAccessOperation`

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-4-grant-and-revoke-folder-access (2026-05-19)"), 2026-08-24
archived: 2026-11-30

### DW-63: Rename test `AlreadyGrantedAccessShouldReturnAlreadyAppliedWithoutDuplicateEvent` to reflect its `HasFolderAccess` short-circuit (not idempotency-fingerprint) coverage

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-4-grant-and-revoke-folder-access (2026-05-19)"), 2026-08-24
archived: 2026-11-30

### DW-64: `InvalidFolderMetadata` collapses length / control-char / forbidden-term failures into a single code

status: done 2026-08-25
origin: migrated from legacy ledger ("Deferred from: code review of 2-3-create-folders-within-a-tenant (2026-05-19)"), 2026-08-24
archived: 2026-09-18

### DW-65: `IdempotentReplay` outcome is returned via `FolderResult.Rejected(...)` even though it is a successful equivalence; `FolderResult` has no `IsAccepted` helper

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-3-create-folders-within-a-tenant (2026-05-19)"), 2026-08-24
archived: 2026-11-30

### DW-66: `FolderCreateAclEvidence.Action` is declared non-nullable but no compile-time guarantee prevents deserializer-produced `null`

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-3-create-folders-within-a-tenant (2026-05-19)"), 2026-08-24
archived: 2026-11-30

### DW-67: `Resolve-Path (Join-Path $toolsParent '..')` resolves symlink targets in `tests/tools/run-governance-completeness-gates.ps1:16`

status: done 2026-11-22
origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18)"), 2026-08-24
archived: 2026-11-24

### DW-68: `CloneRow` round-trips YAML through serialize/parse and drops anchors, tags, and comments

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18)"), 2026-08-24
archived: 2026-11-24

### DW-69: `EvaluateExitCriteriaRows` can emit both `exit_criteria_duplicate` and `exit_criteria_malformed` for the same Cx when duplicates exist

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18)"), 2026-08-24
archived: 2026-11-24

### DW-70: `FindRepositoryRoot` throws `InvalidOperationException("GOVERNANCE-PREREQUISITE-DRIFT: ...")`

status: done 2026-11-22
origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18)"), 2026-08-24
archived: 2026-11-24

### DW-71: Encoding/BOM handling in `File.ReadAllText` calls inside `SafetyInvariantGateTests`

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-17)"), 2026-08-24
archived: 2026-11-24

### DW-72: JSON duplicate-keys detection in corpus / inventory / quarantine fixtures

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-17)"), 2026-08-24
archived: 2026-11-24

### DW-73: `AssertMetadataOnly` blacklist missing Linux absolute-path roots

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-17)"), 2026-08-24
archived: 2026-11-24

### DW-74: Isolated regeneration does not copy repo-root `nuget.config`

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-14-wire-contract-spine-drift-and-generated-client-ci-gates (2026-05-17)"), 2026-08-24
archived: 2026-11-24

### DW-75: Removal of `--no-build` from generator-invoking tests adds an incremental MSBuild check per test

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-14-wire-contract-spine-drift-and-generated-client-ci-gates (2026-05-17)"), 2026-08-24
archived: 2026-09-18

### DW-76: Workflow lacks `concurrency:`, `timeout-minutes:`, and `workflow_dispatch:`

origin: migrated from legacy ledger ("Deferred from: code review of 1-14-wire-contract-spine-drift-and-generated-client-ci-gates (2026-05-17)"), 2026-08-24
location: .github/workflows/contract-spine.yml
reason: Workflow lacks `concurrency:`, `timeout-minutes:`, and `workflow_dispatch:` [`.github/workflows/contract-spine.yml`]. Hygiene items not required by AC8; revisit when a shared workflow pattern emerges with Stories 1.15/1.16.
status: done 2026-12-01
resolution: Added `workflow_dispatch:`, PR-scoped `concurrency` (`group: contract-spine-${{ github.ref }}`, `cancel-in-progress: ${{ github.event_name == 'pull_request' }}`), job-level `timeout-minutes: 60`, and step-level `timeout-minutes: 15` on `Run contract spine gates` in `.github/workflows/contract-spine.yml`, pinned in `ContractSpineCiGateTests`. Implementation: 89372fa6a7aa50e357f48192d13f0af8a8489c24; review follow-up: 37585afdfbf856ff0918228515b46eac7dd50591.

### DW-77: `fetch-depth: 1` (shallow checkout) [`.github/workflows/contract-spine.yml:23`]. No current gate uses git history; future drift gates that diff tags must override.

origin: migrated from legacy ledger ("Deferred from: code review of 1-14-wire-contract-spine-drift-and-generated-client-ci-gates (2026-05-17)"), 2026-08-24
location: .github/workflows/contract-spine.yml:23
reason: `fetch-depth: 1` (shallow checkout) [`.github/workflows/contract-spine.yml:23`]. No current gate uses git history; future drift gates that diff tags must override.
status: open

### DW-78: Case-sensitivity / symlink edge cases in `ValidateRepositoryRelativeApprovalSource`

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-14-wire-contract-spine-drift-and-generated-client-ci-gates (2026-05-17)"), 2026-08-24
archived: 2026-11-24

### DW-79: Per-file allow-list pattern in negative-scope test

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-14-wire-contract-spine-drift-and-generated-client-ci-gates (2026-05-17)"), 2026-08-24
archived: 2026-09-18

### DW-80: `SafeCommentText` insufficient leak guard for diagnostic stream

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle round 3 (2026-05-17)"), 2026-08-24
archived: 2026-11-30

### DW-81: `--initialize-baseline` silently overwrites without `--force`/backup

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle round 3 (2026-05-17)"), 2026-08-24
archived: 2026-11-24

### DW-82: `AuditKey` regex does not check duplicate-after-normalization

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle round 3 (2026-05-17)"), 2026-08-24
archived: 2026-11-24

### DW-83: Argument parser lacks `--` end-of-options sentinel [`tests/tools/parity-oracle-generator/Program.cs GeneratorOptions.Parse`] — not exercised; current callers never pass values starting with `--`.

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle round 3 (2026-05-17)"), 2026-08-24
archived: 2026-11-30

### DW-84: `NormalizeName` leading separator/digit silently produces invalid names

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle round 3 (2026-05-17)"), 2026-08-24
archived: 2026-11-24

### DW-85: `read_consistency_class` enum mixes underscore (`not_applicable`) and hyphen (`eventually-consistent`) forms

status: done 2026-08-25
origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle round 3 (2026-05-17)"), 2026-08-24
archived: 2026-09-18

### DW-86: `ReadConsistencyClass` extra-keys / scalar-form produces opaque "value not in enum" rather than `prerequisite_drift:`

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle round 3 (2026-05-17)"), 2026-08-24
archived: 2026-11-24

### DW-87: Provenance hash is YAML-comment + normalized-text

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle (2026-05-17)"), 2026-08-24
archived: 2026-11-30

### DW-88: Generator does not resolve OpenAPI `$ref` for operation request/response schemas

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle (2026-05-17)"), 2026-08-24
archived: 2026-11-30

### DW-89: `correlation_field_path` always emits `headers.X-Correlation-Id`

origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle (2026-05-17)"), 2026-08-24
location: tests/tools/parity-oracle-generator/Program.cs:3128
reason: `correlation_field_path` always emits `headers.X-Correlation-Id` (`tests/tools/parity-oracle-generator/Program.cs:3128`). Spec invites richer paths (`problem.correlationId`, `result.correlationId`, `metadata.correlationId`) but the canonical `x-hexalith-correlation.correlationHeader` declaration is sufficient today. Add when canonical sources change.
status: open

### DW-90: Test-helper `LoadOperationIds` only recognizes lowercase canonical HTTP verbs

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle (2026-05-17)"), 2026-08-24
archived: 2026-09-18

### DW-91: Control-character / BOM / surrogate handling asymmetric between `Escape` (value path) and `RejectControlCharacters` (operation-id + field-path)

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:125-162
reason: Control-character / BOM / surrogate handling asymmetric between `Escape` (value path) and `RejectControlCharacters` (operation-id + field-path) (`src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:125-162` vs `171-200`). Team chose to reframe via corpus reclassification; HTTP request-parser boundary owns rejection (Epic 4 server input validation).
status: open

### DW-92: `Half`, `BigInteger`, `Int128`, `UInt128`, `Version`, `nint`, `nuint` fall through to `NormalizeJson`

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-11-30

### DW-93: Cross-type numeric zero encoding asymmetry (`src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:230-260`)

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-94: Static constructor failure mode is opaque (`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:303-317`). Trade-off: fail-fast at type init vs. fail-on-first-call.

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-95: `YamlNodeExtensions` mixed-visibility surface — public loader, internal extensions (`src/Hexalith.Folders.Client/Generation/Shared/YamlContractLoader.cs:158-167`).

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-96: Test `GetRawText` doesn't distinguish JSON value types in corpus comparison helper (`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs`). Pre-existing Round 3 deferral.

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-97: Empty-parameter-name corner case slips through `EnsureParameter`

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-09-18

### DW-98: `NormalizeName` acronym handling produces non-obvious fail-closed diagnostics

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-99: Subnormal `double`s from FMA-fused arithmetic may diverge across hardware classes

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-100: `Process.WaitForExit(10_000)` after `Kill(entireProcessTree)` return value ignored; Windows handle-release race on `Directory.Delete`

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-09-18

### DW-101: `LocateRepositoryRoot` fallback if `AppContext.BaseDirectory` is also empty (`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:475-485`). Single-file-publish edge case.

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-102: `EnumerableExtensions.WhereNotNull<T>` constrained to reference types only (`tests/Hexalith.Folders.Client.Tests/EnumerableExtensions.cs:5`).

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-103: `ScaffoldContractTests` hardcoded expected-reference list (`tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs:114`). Pre-existing pattern.

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs:114
reason: `ScaffoldContractTests` hardcoded expected-reference list (`tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs:114`). Pre-existing pattern.
status: done 2026-12-04
resolution: Moved the expected project references into an independent XML policy covering 36 projects and 107 direct declarations. The tests still pin the private Debug/source/opt-in and build-only Tenants references, and reject missing, extra, malformed, or duplicate projects and edges.
verification_note: Debug/source Testing.Tests build passed with zero warnings and errors. All 36 scaffold tests and all 197 Testing.Tests cases passed.

### DW-104: Generator csproj relies on MSBuild item-ordering to exclude `Shared/**/*.cs` (`src/Hexalith.Folders.Client/Generation/Hexalith.Folders.Client.Generation.csproj:5-7`).

status: done 2026-09-01
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-09-18

### DW-105: `ParsedProblemDetailsCache` is a nested `private sealed class` visible to Newtonsoft reflection (`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:104-118`).

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-106: `--repository-root` argument not validated for absolute-path-ness inside the generator (`src/Hexalith.Folders.Client/Generation/Program.cs:9-13`).

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-107: Generator test `HelperGenerationTargetRegeneratesWhenContractSpineChanges` writes mutated spine via `Encoding.UTF8` with BOM preamble

status: done 2026-08-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-09-18

### DW-108: Test corpus classification polarity is forward-fragile (`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:315-322`). Flips when AC 6 normalization implemented.

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-109: `FileMutationRequestFileOperationKind` enum drift detection only checks ordinal collisions, not `EnumMember` wire-value drift

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-110: `IdempotencyField.ToCanonicalLine()` bypasses `RejectControlCharacters`

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-111: Generation subproject offline-build reliance (`src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj:46`)

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 2 (2026-05-15)"), 2026-08-24
archived: 2026-09-18

### DW-112: Typed `ProblemDetails` companion folder placement

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 2 (2026-05-15)"), 2026-08-24
archived: 2026-11-24

### DW-113: Defensive validation for empty parameter `$ref` / empty `name` scalar (`src/Hexalith.Folders.Client/Generation/Program.cs:201-211`) — spine currently has neither; defensive only.

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 2 (2026-05-15)"), 2026-08-24
archived: 2026-11-24

### DW-114: Defensive validation for zero-document YAML (`src/Hexalith.Folders.Client/Generation/Program.cs:398-400`) — spine always has at least one document; `yaml.Documents[0]` is safe in practice.

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 2 (2026-05-15)"), 2026-08-24
archived: 2026-09-18

### DW-115: Defensive validation for bare-filename `outputPath`

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 2 (2026-05-15)"), 2026-08-24
archived: 2026-09-18

### DW-116: Multi-level nested-path NRE risk (`src/Hexalith.Folders.Client/Generation/Program.cs:130`) — `Root?.A.B.C` is null-safe only on the first hop; revisit if spine adds 3+ level equivalence paths.

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 2 (2026-05-15)"), 2026-08-24
archived: 2026-11-24

### DW-117: W1: P-Schema-9 normalization incomplete across earlier-story digest/correlation patterns

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups follow-up (2026-05-15)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: RepositoryBinding, CommitEvidence
reason: W1: P-Schema-9 normalization incomplete across earlier-story digest/correlation patterns. The new shared `PrefixedOpaqueIdentifier` schema (yaml:6847) claims coverage of `digest_`, `changeref_`, and `provref_` prefixes, but `RepositoryBinding.changedPathMetadataDigest` (yaml:8384), `CommitEvidence.digest` (yaml:8562), `CommitEvidence.providerCorrelationReference` (yaml:8567, 8600) still hand-roll their own patterns. Either re-point those sites to the shared schema or narrow the schema's advertised coverage. Cross-story sweep best owned alongside the still-deferred P-Sweep-1 closure. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: RepositoryBinding, CommitEvidence`)
status: open

### DW-118: W2: Cross-redaction invariant between record-level `redaction.visibility: redacted` and per-field `evidenceTimestamp.precision: redacted` (and similar paired fields on `actorReference`,…

status: done 2026-08-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups follow-up (2026-05-15)"), 2026-08-24
archived: 2026-09-18

### DW-119: W3: `PrincipalMismatchSafeDenialProblem` example uses HTTP 404 + `category: not_found`

status: done 2026-08-25
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups follow-up (2026-05-15)"), 2026-08-24
archived: 2026-09-18

### DW-120: Historical Story 1.11 resolution summary

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-121: P-Schema-1: `DiagnosticBase` + `allOf` + `additionalProperties: false` JSON Schema gotcha

status: done 2026-05-15
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-122: P-Schema-2: `AuditRecord` redaction shape leaks timing

status: done 2026-05-15
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-123: P-Schema-3: `DiagnosticBase.audience` is a required body field that lets callers A/B-test their credentials and observe a `consumer` → `authorized_operator` flip

status: done 2026-08-25
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-124: P-Schema-4: `DiagnosticBase.fieldClassifications` is optional with no `minItems`, allowing operator responses to omit the array entirely

status: done 2026-05-15
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-125: P-Schema-5: `ReadinessDiagnostics` schema lacks provider/folder/workspace summary references called out by AC 5 and the operation-inventory row

status: done 2026-05-15
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-126: P-Schema-6: `LockDiagnostics.lockReference` and `ProviderStatusDiagnostics.providerBindingReference` field-presence is an audience oracle (present for operator, absent for consumer)

status: done 2026-05-15
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-127: P-Schema-7: `OperationTimelineEntry.workspaceId` leaks cross-workspace evidence to callers authorized for the folder but not the specific workspace

status: done 2026-05-15
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-128: P-Schema-8: No cross-field consistency invariant between `DiagnosticTrustEvidence.availability` and `FreshnessMetadata.stale`

status: done 2026-05-15
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-129: P-Schema-9: Opaque-identifier patterns are inconsistent across siblings

status: done 2026-05-15
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-130: P-Vocab-1: `x-hexalith-group` extension to mechanically separate the four canonical group names

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/extensions/hexalith-extension-vocabulary.yaml
reason: P-Vocab-1: `x-hexalith-group` extension to mechanically separate the four canonical group names (`AuditQueries`, `OperationTimelineQueries`, `OpsConsoleDiagnostics`, `ProjectionFreshness`) was deferred because the extension key would need registration in `extensions/hexalith-extension-vocabulary.yaml` and updates to `ContractSpineFoundation_DeclaresRequiredVocabularyOnly`. Best owned by the next vocabulary-extension story. (`src/Hexalith.Folders.Contracts/openapi/extensions/hexalith-extension-vocabulary.yaml`, `tests/Hexalith.Folders.Contracts.Tests/OpenApi/ContractSpineFoundationTests.cs`, all 11 Story 1.11 operations)
status: open

### DW-131: P-Vocab-2: `x-hexalith-reference-pending` extension for marking individual enum values or properties as reference-pending was attempted and rolled back because it is not in the approved vocabulary

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/extensions/hexalith-extension-vocabulary.yaml
reason: P-Vocab-2: `x-hexalith-reference-pending` extension for marking individual enum values or properties as reference-pending was attempted and rolled back because it is not in the approved vocabulary. Reference-pending state is currently carried in `description:` strings; promoting to a dedicated extension would let validators enforce reference-pending discipline. Bundle with the vocabulary-extension follow-up. (`src/Hexalith.Folders.Contracts/openapi/extensions/hexalith-extension-vocabulary.yaml`)
status: open
decision: 2026-09-05 Register extension — Register x-hexalith-reference-pending, apply it to approved sites, and update the foundation allow-list, tests, and derived artifacts.
decision: 2026-09-05 Register extension — Register x-hexalith-reference-pending, apply it to approved sites, and update the foundation allow-list, tests, and derived artifacts.

### DW-132: P-Test-1: Cursor/filter tamper, principal-mismatch, invalid-sort, boundary-duplicate, empty-page negative-case tests absent (AC 19 / AC 22 / Tasks line 100)

status: done 2026-05-15
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-133: P-Test-2: `audit_access_denied` requirement is enforced only on `AuditOperationIds`, not on ops-console diagnostic operations that also declare it in canonical-error-categories

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-134: P-Test-3: Examples for `AuditTrailPage` / `OperationTimelinePage` cover only the single-result case

status: done 2026-05-15
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-135: P-Sweep-1: `CanonicalErrorCategory` / `WorkspaceErrorCategory` enum widening

status: done 2026-05-15
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-136: D1: Predev preflight result is `fail` but story advanced to `review`

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-11-30

### DW-137: D2: `tests/Hexalith.Folders.Testing.Tests/Helpers/SpineContractAssertions.cs` was edited outside the spec's `Allowed Files And Forbidden Work` list (the helper sits under…

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-138: D3: Synthetic example timestamps use today's wall-clock date

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: examples
reason: D3: Synthetic example timestamps use today's wall-clock date (`2026-05-14T08:30:00Z` and seventeen similar values). Spec disallows real timestamps; bucketed (e.g. `0001-01-01T00:00:00Z`) or far-future placeholders would be cleaner. Cosmetic. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: examples`)
status: open

### DW-139: D4: No dedicated `x-hexalith-redaction` extension on new operations

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: extensions
reason: D4: No dedicated `x-hexalith-redaction` extension on new operations. AC 2 enumerates redaction behavior as a required per-operation declaration; Stories 1.6-1.10 operations also lack the dedicated extension, so this is a pre-existing convention gap. Standardize in a Story 1.6 foundation refactor. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: extensions`)
status: open

### DW-140: D5: `OperatorDispositionLabel` enum includes `auto_recovering` and `available`, but no synthetic example exercises either value

status: done 2026-05-15
origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-141: W1: Negative-test cases for duplicate `operationId`, missing required `x-hexalith-*` metadata, mutating-without-idempotency, and read-without-read-consistency are not exercised

status: done 2026-08-25
origin: migrated from legacy ledger ("Deferred from: code review of 1-10-author-commit-and-workspace-status-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-142: W2: No assertion that `hexalith.folders.v1.yaml` parses as a valid OpenAPI 3.1 document

status: done 2026-08-25
origin: migrated from legacy ledger ("Deferred from: code review of 1-10-author-commit-and-workspace-status-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-143: W3: `CommitWorkspace` does not declare a 429 response even though `provider_rate_limited` is in the canonical-error-category set

origin: migrated from legacy ledger ("Deferred from: code review of 1-10-author-commit-and-workspace-status-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: CommitWorkspace responses
reason: W3: `CommitWorkspace` does not declare a 429 response even though `provider_rate_limited` is in the canonical-error-category set. Cross-cutting consistency across all mutating operations; not unique to this story. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: CommitWorkspace responses`)
status: open
decision: 2026-08-25 Add explicit 429 — Add a shared ProviderRateLimited response to CommitWorkspace and regenerate or update SDK parity, adapter mappings, and tests.

### DW-144: W4: `OpaqueIdentifier` does not reject the new namespace prefixes `branchref_`, `digest_`, `provref_`, `authorref_`

origin: migrated from legacy ledger ("Deferred from: code review of 1-10-author-commit-and-workspace-status-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: OpaqueIdentifier
reason: W4: `OpaqueIdentifier` does not reject the new namespace prefixes `branchref_`, `digest_`, `provref_`, `authorref_`. Cross-namespace collision is theoretical; global hardening better handled with the wider opaque-identifier vocabulary review. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: OpaqueIdentifier`)
status: open
decision: 2026-08-28 Reserve typed prefixes — Exclude typed prefixes from OpaqueIdentifier, migrate legitimate sites to namespace schemas, regenerate clients, and add compatibility tests.
decision: 2026-08-28 Reserve typed prefixes — Exclude typed prefixes from OpaqueIdentifier, migrate legitimate sites to namespace schemas, regenerate clients, and add compatibility tests.

### DW-145: W5: Wire `OperatorDispositionLabel` (defined at yaml:5329) into the relevant status schemas as part of Story 6.3

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-10-author-commit-and-workspace-status-contract-groups (2026-05-14)"), 2026-08-24
archived: 2026-09-18

### DW-146: W1: No `412 Precondition Failed` response for `ChangeFile` concurrency control

status: done 2026-08-25
origin: migrated from legacy ledger ("Deferred from: code review of 1-9-author-file-mutation-and-context-query-contract-groups (2026-05-13)"), 2026-08-24
archived: 2026-09-18

### DW-147: P5: `FileSearchRequest.queryText` and `FileGlobRequest.globPattern` carry audit-exclusion semantics in prose only; schema-level `x-hexalith-audit-visibility` (or…

origin: migrated from legacy ledger ("Deferred from: code review of 1-9-author-file-mutation-and-context-query-contract-groups (2026-05-13)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml
reason: P5: `FileSearchRequest.queryText` and `FileGlobRequest.globPattern` carry audit-exclusion semantics in prose only; schema-level `x-hexalith-audit-visibility` (or `x-hexalith-sensitive-metadata-tier`) tagging blocked on Story 1.6 vocabulary registration. Bundle with P9 vocabulary extension follow-up. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml`, `src/Hexalith.Folders.Contracts/openapi/extensions/hexalith-extension-vocabulary.yaml`)
status: open

### DW-148: P9: Rename non-standard JSON-Schema keywords `maxBytes` and `maxResultCount` to vocabulary-aligned `x-hexalith-max-bytes` / `x-hexalith-max-result-count`

origin: migrated from legacy ledger ("Deferred from: code review of 1-9-author-file-mutation-and-context-query-contract-groups (2026-05-13)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml
reason: P9: Rename non-standard JSON-Schema keywords `maxBytes` and `maxResultCount` to vocabulary-aligned `x-hexalith-max-bytes` / `x-hexalith-max-result-count`. Requires registering both keys in `hexalith-extension-vocabulary.yaml` (allowedLocations / valueSchema / foundationSchema / example) and updating the Story 1.6 `RequiredExtensions` allow-list test. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml`, `src/Hexalith.Folders.Contracts/openapi/extensions/hexalith-extension-vocabulary.yaml`, `tests/Hexalith.Folders.Contracts.Tests/OpenApi/ContractSpineFoundationTests.cs`)
status: open

### DW-149: P13: `FileContextContractGroupTests.ResolveRefs` only verifies that `$ref` targets exist; examples are not validated against their target schemas

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-9-author-file-mutation-and-context-query-contract-groups (2026-05-13)"), 2026-08-24
archived: 2026-11-24

### DW-150: P18: `FileTreeResult` example is reused as the response example for `ListFolderFiles`, `SearchFolderFiles`, and `GlobFolderFiles` even though the example hardcodes `limits.queryFamily: tree`

origin: migrated from legacy ledger ("Deferred from: code review of 1-9-author-file-mutation-and-context-query-contract-groups (2026-05-13)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: examples FileTreeResult, FileTreeResultTruncated
reason: P18: `FileTreeResult` example is reused as the response example for `ListFolderFiles`, `SearchFolderFiles`, and `GlobFolderFiles` even though the example hardcodes `limits.queryFamily: tree`. Per-operation variants would require splitting `FileTreeResult` into operation-specific result schemas, which conflicts with the current shared schema design. Revisit when search/glob diverge from tree semantics. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: examples FileTreeResult, FileTreeResultTruncated`)
status: open

### DW-151: P27: Mutating operations inline-define `name: X-Hexalith-Task-Id, required: true` rather than `$ref`-ing the shared `TaskId` parameter, because the shared `TaskId` is `required: false`

origin: migrated from legacy ledger ("Deferred from: code review of 1-9-author-file-mutation-and-context-query-contract-groups (2026-05-13)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: mutating operations
reason: P27: Mutating operations inline-define `name: X-Hexalith-Task-Id, required: true` rather than `$ref`-ing the shared `TaskId` parameter, because the shared `TaskId` is `required: false`. Switching requires either (a) flipping shared `TaskId` to required (regressing other operations that treat task id as optional) or (b) introducing a new `RequiredTaskId` shared parameter. Bundle with Story 1.6 vocabulary extension follow-up. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: mutating operations`, `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: parameters.TaskId`)
status: open

### DW-152: `allOf:[$ref]+description` on `LockLeaseMetadata.holderRef` and `ReleaseWorkspaceLockRequest.lockOwnershipProof` works under OpenAPI 3.1 but is the 3.0 workaround style

origin: migrated from legacy ledger ("Deferred from: code review of 1-8-author-workspace-and-lock-contract-groups (2026-05-13)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: LockLeaseMetadata, ReleaseWorkspaceLockRequest
reason: `allOf:[$ref]+description` on `LockLeaseMetadata.holderRef` and `ReleaseWorkspaceLockRequest.lockOwnershipProof` works under OpenAPI 3.1 but is the 3.0 workaround style — inconsistent with sibling refs that use the direct sibling description. Style nit; revisit during the Story 1.6 vocabulary consolidation. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: LockLeaseMetadata, ReleaseWorkspaceLockRequest`)
status: open

### DW-153: `ResolveRefs` in the contract validator only verifies that JSON-pointer targets exist; it does not check that a `$ref` under `schema:` actually points to a schema component (or that a `$ref` under…

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-8-author-workspace-and-lock-contract-groups (2026-05-13)"), 2026-08-24
archived: 2026-11-24

### DW-154: `EnumerateNamedFields` does not descend into inline example map keys when checking for forbidden token-shaped names

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-8-author-workspace-and-lock-contract-groups (2026-05-13)"), 2026-08-24
archived: 2026-11-24

### DW-155: `EnumerateNamedFields` yields the same property names twice via the recursion path

status: done 2026-08-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-8-author-workspace-and-lock-contract-groups (2026-05-13)"), 2026-08-24
archived: 2026-09-18

### DW-156: `GetOptionalScalar` uses `ShouldBeOfType<YamlScalarNode>()` and throws an opaque Shouldly error on a malformed mapping/sequence value

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-8-author-workspace-and-lock-contract-groups (2026-05-13)"), 2026-08-24
archived: 2026-09-18

### DW-157: Synthetic IDs use `opaque_01HZY...` ULID-shaped values; these are correctly synthetic but visually indistinguishable from production ULIDs in logs/issue trackers

origin: migrated from legacy ledger ("Deferred from: code review of 1-8-author-workspace-and-lock-contract-groups (2026-05-13)"), 2026-08-24
location: n/a
reason: Synthetic IDs use `opaque_01HZY...` ULID-shaped values; these are correctly synthetic but visually indistinguishable from production ULIDs in logs/issue trackers. Convention `opaque_example_workspace_001` would be clearer. Cosmetic — revisit during fixture/vocabulary sweep.
status: open

### DW-158: `WorkspaceTransitionEvidence.auditMetadata.additionalProperties: oneOf string|boolean` permits unbounded keys; a non-conformant server could flood audit metadata

origin: migrated from legacy ledger ("Deferred from: code review of 1-8-author-workspace-and-lock-contract-groups (2026-05-13)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: WorkspaceTransitionEvidence
reason: `WorkspaceTransitionEvidence.auditMetadata.additionalProperties: oneOf string|boolean` permits unbounded keys; a non-conformant server could flood audit metadata. Schema-robustness enhancement; not Story 1.8 scope. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: WorkspaceTransitionEvidence`)
status: open
decision: 2026-08-28 Bound audit metadata — Add an approved maxProperties bound, update examples and tests, regenerate clients, and enforce the limit in server responses.
decision: 2026-08-28 Bound audit metadata — Add an approved maxProperties bound, update examples and tests, regenerate clients, and enforce the limit in server responses.

### DW-159: Read-consistency token form drift: story prose uses hyphenated `snapshot-per-task` / `read-your-writes` / `eventually-consistent`, OpenAPI `ReadConsistencyClass` enum uses underscore form

status: done 2026-09-05
origin: migrated from legacy ledger ("Deferred from: code review of 1-8-author-workspace-and-lock-contract-groups (2026-05-13)"), 2026-08-24
archived: 2026-09-18

### DW-160: Contract test uses `FindRepositoryRoot()` keyed on `Hexalith.Folders.slnx` filename

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-8-author-workspace-and-lock-contract-groups (2026-05-13)"), 2026-08-24
archived: 2026-11-24

### DW-161: `_bmad-output/process-notes/predev-preflight-2026-05-12T190331Z.json` ships with `result: fail` (11 dirty paths) inside the same diff being reviewed

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-7-author-tenant-folder-provider-and-repository-binding-contract-groups (2026-05-13)"), 2026-08-24
archived: 2026-11-30

### DW-162: `CanonicalErrorCategory` retains `provider_failure_known` without any operation referencing it

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-7-author-tenant-folder-provider-and-repository-binding-contract-groups (2026-05-13)"), 2026-08-24
archived: 2026-09-18

### DW-163: `PaginationMetadata` `pageCursor` is not bound to `filter` shape

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-7-author-tenant-folder-provider-and-repository-binding-contract-groups (2026-05-13)"), 2026-08-24
archived: 2026-09-18

### DW-164: `previous-spine.yaml` not proven syntactically valid by a YAML library

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-3-seed-minimally-valid-normative-fixtures (2026-05-13)"), 2026-08-24
archived: 2026-09-18

### DW-165: `openapi` guard prefix too narrow — `ShouldNotContainKey("openapi")` catches only the exact key; `openapi_version` or `openapi:` nested under another key would bypass it

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-3-seed-minimally-valid-normative-fixtures (2026-05-13)"), 2026-08-24
archived: 2026-11-24

### DW-166: `.editorconfig` `async_methods_should_end_with_async` rule may flag controller actions and Blazor lifecycle overrides at feature-implementation time

origin: migrated from legacy ledger ("Deferred from: code review of 1-2-establish-root-configuration-and-submodule-policy (2026-05-12)"), 2026-08-24
location: .editorconfig
reason: `.editorconfig` `async_methods_should_end_with_async` rule may flag controller actions and Blazor lifecycle overrides at feature-implementation time — deferred to the first feature story that trips it. (`.editorconfig:41-49`)
status: open

### DW-167: Private-field naming rule covers `private` accessibility only; `protected`/`internal` field naming silently allowed — deferred until those modifiers actually appear. (`.editorconfig:31-39`)

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-2-establish-root-configuration-and-submodule-policy (2026-05-12)"), 2026-08-24
archived: 2026-11-30

### DW-168: `CA1062`, `CA2007` severities set to `warning` combined with root `TreatWarningsAsErrors=true` could mass-fail builds when real code lands

origin: migrated from legacy ledger ("Deferred from: code review of 1-2-establish-root-configuration-and-submodule-policy (2026-05-12)"), 2026-08-24
location: .editorconfig:59-61
reason: `CA1062`, `CA2007` severities set to `warning` combined with root `TreatWarningsAsErrors=true` could mass-fail builds when real code lands. Builds pass today per Story 1.2 Dev Notes; revisit if a feature story trips it. (`.editorconfig:59-61`)
status: open

### DW-169: Submodule policy text is triplicated across `AGENTS.md`, `CLAUDE.md`, `README.md`

status: done 2026-08-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-2-establish-root-configuration-and-submodule-policy (2026-05-12)"), 2026-08-24
archived: 2026-09-18

### DW-170: `nuget.config` uses `<clear/>` then only nuget.org — destructive to corporate-mirror users but matches AC2 "no private feed assumptions". Revisit if a private feed becomes legitimate later.

status: done 2026-08-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-2-establish-root-configuration-and-submodule-policy (2026-05-12)"), 2026-08-24
archived: 2026-09-18

### DW-171: `Deterministic=true` paired with `ContinuousIntegrationBuild` gated to `'$(CI)' == 'true'` means local PDBs still carry absolute paths

origin: migrated from legacy ledger ("Deferred from: code review of 1-2-establish-root-configuration-and-submodule-policy (2026-05-12)"), 2026-08-24
location: ContinuousIntegrationBuild
reason: `Deterministic=true` paired with `ContinuousIntegrationBuild` gated to `'$(CI)' == 'true'` means local PDBs still carry absolute paths. Matches the gated intent; revisit if local-build determinism becomes a requirement.
status: open

### DW-172: Story 1.2 spec File List (lines 240-247) omits `.gitmodules` from the touched files, even though `.gitmodules` was modified. Record-keeping inconsistency; sweep on next dev-record housekeeping pass.

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-2-establish-root-configuration-and-submodule-policy (2026-05-12)"), 2026-08-24
archived: 2026-11-30

### DW-173: `ScaffoldContractTests.ProjectReferencesFollowAllowedDependencyDirection` now locks down the entire 24-project dependency graph

origin: migrated from legacy ledger ("Deferred from: code review of 1-2-establish-root-configuration-and-submodule-policy (2026-05-12)"), 2026-08-24
location: ScaffoldContractTests.ProjectReferencesFollowAllowedDependencyDirection
reason: `ScaffoldContractTests.ProjectReferencesFollowAllowedDependencyDirection` now locks down the entire 24-project dependency graph — properly Story 1.1's territory and brittle. Acceptable per Story 1.2's "solution/dependency smoke test" allowance; revisit ownership in a Story 1.1 review iteration.
status: done 2026-12-04
resolution: Story 1.1 owns the exact dependency inventory. DW-103 (`d0068ec7`) moved it into an independently maintained fixture while retaining exact graph, direction and special-edge checks.

### DW-174: `ProductionUrl` regex in `ExitCriteriaDecisionArtifactTests` would reject legitimate documentation citations such as `https://learn.microsoft.com/...` if any are added later

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-4-author-phase-0-5-pre-spine-workshop-deliverables (2026-05-12)"), 2026-08-24
archived: 2026-11-24

### DW-175: Opaque / provider-token detection (PASETO, Macaroon, GitHub PATs as non-JWTs)

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-4-author-phase-0-5-pre-spine-workshop-deliverables (2026-05-12)"), 2026-08-24
archived: 2026-11-30

### DW-176: `File.ReadAllText` in the doc-verification test makes no encoding assertion

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-4-author-phase-0-5-pre-spine-workshop-deliverables (2026-05-12)"), 2026-08-24
archived: 2026-11-24

### DW-177: Windows case-insensitive filesystem path normalization in `ExitCriteriaDecisionArtifactTests` could hide an accidental rename to non-canonical casing (e.g., `docs/Exit-Criteria/C3-Retention.md`)

status: done 2026-09-06
origin: migrated from legacy ledger ("Deferred from: code review of 1-4-author-phase-0-5-pre-spine-workshop-deliverables (2026-05-12)"), 2026-08-24
archived: 2026-09-18

### DW-178: C6 transition-matrix mapping artifact maps every state to a single Story 4.1 consumer

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-4-author-phase-0-5-pre-spine-workshop-deliverables (2026-05-12)"), 2026-08-24
archived: 2026-09-18

### DW-179: Error subtypes (`SafeAuthorizationDenial`, `ValidationFailure`, `IdempotencyConflict`, `ReconciliationRequired`) `allOf` `ProblemDetails` with no own discriminating properties…

origin: migrated from legacy ledger ("Deferred from: code review of 1-6-author-contract-spine-foundation-and-shared-extension-vocabulary (2026-05-12)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:292-307
reason: Error subtypes (`SafeAuthorizationDenial`, `ValidationFailure`, `IdempotencyConflict`, `ReconciliationRequired`) `allOf` `ProblemDetails` with no own discriminating properties (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:292-307`). Downstream stories 1.7-1.11 must specialize each with operation-relevant required fields.
status: open
decision: 2026-08-28 Specialize error schemas — Add subtype category and code constraints, update examples and gates, and regenerate SDK, CLI, and MCP consumers.
decision: 2026-08-28 Specialize error schemas — Add subtype category and code constraints, update examples and gates, and regenerate SDK, CLI, and MCP consumers.

### DW-180: `OperatorDispositionLabel` and `SensitiveMetadataTier` schemas defined but never referenced in this story

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-6-author-contract-spine-foundation-and-shared-extension-vocabulary (2026-05-12)"), 2026-08-24
archived: 2026-09-18

### DW-181: `paths: {}` empty Paths Object may produce warnings under Spectral, openapi-typescript, or NSwag

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-6-author-contract-spine-foundation-and-shared-extension-vocabulary (2026-05-12)"), 2026-08-24
archived: 2026-09-18

### DW-182: CLI exit code → CanonicalErrorCategory mapping table is not declared

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-6-author-contract-spine-foundation-and-shared-extension-vocabulary (2026-05-12)"), 2026-08-24
archived: 2026-09-18

### DW-183: No test asserts mutating-completeness fails when `idempotency_key_rule` or equivalence fields are missing (AC4's forward-looking statement). Owned by story 1.13/1.14 contract-completeness gate.

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-6-author-contract-spine-foundation-and-shared-extension-vocabulary (2026-05-12)"), 2026-08-24
archived: 2026-09-18

### DW-184: `oidc.local.invalid` may hang on corporate DNS sinkholes that override RFC 2606. Affects only consumers that pre-fetch metadata at codegen time. Environmental edge case outside MVP scope.

origin: migrated from legacy ledger ("Deferred from: code review of 1-6-author-contract-spine-foundation-and-shared-extension-vocabulary (2026-05-12)"), 2026-08-24
location: oidc.local.invalid
reason: `oidc.local.invalid` may hang on corporate DNS sinkholes that override RFC 2606. Affects only consumers that pre-fetch metadata at codegen time. Environmental edge case outside MVP scope.
status: open

### DW-185: `Idempotency-Key` parameter is declared `required: true` globally as a reusable component

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-6-author-contract-spine-foundation-and-shared-extension-vocabulary (2026-05-12)"), 2026-08-24
archived: 2026-09-18

### DW-186: Simultaneous-cancellation TOCTOU in `Eventually.UntilAsync`: when both `timeoutSource.Token` and the caller's `cancellationToken` fire in the same quantum, the `when` filter evaluates `false` and…

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold patch-set (2026-05-13)"), 2026-08-24
archived: 2026-11-24

### DW-187: `TaskId`, `CorrelationId`, `IdempotencyKey` not validated at `TestFolderContext` construction

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold patch-set (2026-05-13)"), 2026-08-24
archived: 2026-11-24

### DW-188: `"diff --git"` in `CredentialMaterialMarkers` is overly broad; would false-positive on any fixture legitimately containing a diff snippet

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold patch-set (2026-05-13)"), 2026-08-24
archived: 2026-11-24

### DW-189: `TestFolderContext` changed from positional record to custom-constructor record

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold patch-set (2026-05-13)"), 2026-08-24
archived: 2026-11-24

### DW-190: `RecursiveSubmoduleViolationDetectionDoesNotTreatBroadNearbyWordingAsExemption` test outcome is correct, but the `proseLinesSeen == 1` early-break prevents line 2 from ever being evaluated

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold patch-set (2026-05-13)"), 2026-08-24
archived: 2026-09-18

### DW-191: A probe's own `OperationCanceledException` (from an unrelated internal token) may be misattributed as a timeout when `timeoutSource.IsCancellationRequested` is simultaneously true

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold patch-set (2026-05-13)"), 2026-08-24
archived: 2026-11-24

### DW-192: `CollectPrecedingProseContext` early-break limits exemption window to the immediately preceding prose line

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold patch-set (2026-05-13)"), 2026-08-24
archived: 2026-11-24

### DW-193: `C6MappingArtifactMirrorsArchitectureVocabularyBidirectionally` checks backtick-wrapped event names in architecture.md

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold round 2 (2026-05-12)"), 2026-08-24
archived: 2026-11-24

### DW-194: Dynamic `last reviewed` date in row-date assertions changes failure semantics from hard-coded `"2026-05-11"` to front-matter-derived date

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold round 2 (2026-05-12)"), 2026-08-24
archived: 2026-11-24

### DW-195: `"diff --git"` in `SecretSubstringDenylist` alongside credential patterns produces confusing diagnostic; intent is correct (no patch content in docs) but classification is misleading

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold round 2 (2026-05-12)"), 2026-08-24
archived: 2026-11-24

### DW-196: `RepositoryRoot` `MaxAncestors = 12` magic number; could throw `InvalidOperationException` on deeply nested CI paths. 12 is sufficient for known repo layouts; pre-existing design.

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold round 2 (2026-05-12)"), 2026-08-24
archived: 2026-11-24

### DW-197: S2 OIDC test split into `S2OidcArtifactPinsFrozenJwtBearerSettings` and `S2OidcArtifactDocumentsAuthoritativeClaimProvenanceAndSyntheticPlaceholders`

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold round 2 (2026-05-12)"), 2026-08-24
archived: 2026-11-30

### DW-198: `<InternalsVisibleTo>` entries in `src/Hexalith.Folders.*/*.csproj` point to test assemblies

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold (2026-05-11)"), 2026-08-24
archived: 2026-09-18

### DW-199: `Directory.Build.props:23-26` declares MSBuild properties `HexalithEventStoreRoot` and `HexalithTenantsRoot` that nothing currently consumes

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold (2026-05-11)"), 2026-08-24
archived: 2026-09-18

### DW-200: Predev preflight gate `result: "fail"` recorded in `predev-preflight-2026-05-10T200403Z.json` and latest pointer due to a dirty working tree (sprint-status + story 1-6 staged)

status: done 2026-09-01
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold (2026-05-11)"), 2026-08-24
archived: 2026-09-18

### DW-201: `.gitmodules` declares 5 root submodules including `Hexalith.Memories`, but `Directory.Build.props` only detects `Hexalith.EventStore` and `Hexalith.Tenants`

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold (2026-05-11)"), 2026-08-24
archived: 2026-09-18

### DW-202: No `Directory.Build.targets` adapted from `Hexalith.Tenants`. Acceptable deviation today; revisit when stories require SourceLink wiring or pack-time MSBuild logic.

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold (2026-05-11)"), 2026-08-24
archived: 2026-09-18

### DW-203: Do not promote Hexalith.Memories semantic indexing or RAG retrieval into MVP unless the PRD is explicitly updated

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: correct-course Memories and FrontComposer research alignment (2026-05-11)"), 2026-08-24
archived: 2026-09-18

### DW-204: Add a worker-owned Memories semantic-indexing integration story

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: correct-course Memories and FrontComposer research alignment (2026-05-11)"), 2026-08-24
archived: 2026-09-18

### DW-205: If Memories packages or project references are introduced, update root dependency detection with `HexalithMemoriesRoot` and keep submodule initialization root-level only.

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: correct-course Memories and FrontComposer research alignment (2026-05-11)"), 2026-08-24
archived: 2026-09-18

### DW-206: Operations-console stories may display semantic-indexing status only as metadata/projection state; they must not expose indexed content, snippets, raw Memories payloads, file browsing, or RAG…

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: correct-course Memories and FrontComposer research alignment (2026-05-11)"), 2026-08-24
archived: 2026-09-18

### DW-207: F1: C4 limits inclusive/exclusive ambiguity — `docs/contract/idempotency-and-parity-rules.md` cites byte limits in the Non-Mutating Read Consistency section (e.g., 1048576, 262144) without…

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-5-finalize-idempotency-equivalence-and-adapter-parity-rules (2026-05-13)"), 2026-08-24
archived: 2026-09-18

### DW-208: F2: Verification Coverage AC mapping unenforced — rows in `docs/contract/idempotency-and-parity-rules.md` "Verification Coverage" cite ACs by number but the mapping is doc-only; renaming a test or…

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-5-finalize-idempotency-equivalence-and-adapter-parity-rules (2026-05-13)"), 2026-08-24
archived: 2026-11-24

### DW-209: F3: `equivalence_classification` strings not enum-typed

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-5-finalize-idempotency-equivalence-and-adapter-parity-rules (2026-05-13)"), 2026-08-24
archived: 2026-09-18

### DW-210: F4: `File.ReadAllText` BOM/encoding handling — `tests/Hexalith.Folders.Testing.Tests/ContractRulesArtifactTests.cs` reads files without explicit encoding; a UTF-8-BOM commit could shift `IndexOf`…

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-5-finalize-idempotency-equivalence-and-adapter-parity-rules (2026-05-13)"), 2026-08-24
archived: 2026-11-24

### DW-211: PathTooLongException nuance in `VerifyCurrentDetailed` catch filter

status: done 2026-08-25
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-09-18

### DW-212: Duplicate switch logic in `Resolve*OperationKindWireValue` / `Resolve*OperationId`

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-213: `EnsureDeclaredOrder` duplicate-after-sort message wording

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-214: `ResolveField` perf nit — rebuilds `operationParameters` per field [`src/Hexalith.Folders.Client/Generation/Program.cs:616-638`] — micro-optimization; field counts per operation are small.

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-215: `HelperGenerationTargetRegeneratesWhenContractSpineChanges` test name vs assertion strength

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-09-18

### DW-216: `ChangedPathEvidence2` shim documentation [`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:34-36`] — the shim is harmless and the NSwag duplicate-emission cause is known.

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-09-18

### DW-217: MSBuild `<None Remove>` / `<None Include>` order-dependence in client csproj

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-218: `dotnet run --project Generation` runs implicit build per outer build [`src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj:1220-1222`] — perf concern; ties into Story 1.14 CI gate review.

status: done 2026-08-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-09-18

### DW-219: `nswag.json` `newLineBehavior` claim about old location [`src/Hexalith.Folders.Client/nswag.json:1474-1486`] — the new location works; original-location ineffectiveness is folklore.

status: done 2026-08-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-09-18

### DW-220: `ComputeCorpusHash` uses `GetRawText` for non-string types [`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:1779-1790`] — equivalence-only comparison so string-vs-string is acceptable.

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-221: `LockWorkspaceRequest` missing `repository_binding_id` vs `PrepareWorkspaceRequest` includes it

status: done 2026-08-25
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-09-18

### DW-222: `Render` uses `AppendLine` + final `ReplaceLineEndings("\n")` [`src/Hexalith.Folders.Client/Generation/Program.cs:929`] — Round 2 P28 was marked done with this approach; functionally deterministic.

status: done 2026-09-01
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-09-18

### DW-223: `ReadProperties` does not follow `allOf` / `$ref` composition

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-224: `parent_folder_id` `Specified` hardcode coupling [`src/Hexalith.Folders.Client/Generation/Program.cs:1020`] — only fires for `CreateFolderRequest` today.

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-11-30

### DW-225: `Compute` does not accept `CancellationToken` [`src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:14-27`]

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-11-30

### DW-226: `repositoryRoot` symlink / casing handling [`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:50-73`]

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
archived: 2026-11-24

### DW-227: General-case null-vs-omitted presence tracking [`src/Hexalith.Folders.Client/Generation/Program.cs:546`]

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generation/Program.cs:546
reason: General-case null-vs-omitted presence tracking [`src/Hexalith.Folders.Client/Generation/Program.cs:546`] — only `parent_folder_id` has a presence companion via `ParentFolderIdSpecified`. Revisit when a second nullable single-property idempotency field surfaces in the spine.
status: open

### DW-228: `oneOf` traversal without explicit OpenAPI `discriminator`

status: done 2026-08-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-09-18

### DW-229: NFC/NFD/NFKC normalization not implemented in hasher

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-11-30

### DW-230: Tempdir cleanup catches that swallow `IOException`/`UnauthorizedAccessException`

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
archived: 2026-09-18

### DW-231: YamlDotNet duplicate-keys detection [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `LoadYamlMapping`]

status: done 2026-09-06
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates round 3 (2026-05-18)"), 2026-08-24
archived: 2026-09-18

### DW-232: File encoding fallback (UTF-16/Latin-1/no-BOM) [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `ScanText` via `File.ReadAllText`] — overlaps prior BOM defer.

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates round 3 (2026-05-18)"), 2026-08-24
archived: 2026-11-24

### DW-233: AssertMetadataOnly Linux absolute-path roots expansion

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates round 3 (2026-05-18)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs
reason: AssertMetadataOnly Linux absolute-path roots expansion (`/home/`, `/Users/`, `/var/`, `/tmp/`) [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `AssertMetadataOnly`] — overlaps prior defer; primary CI is Windows.
status: done 2026-12-04
resolution: `SafetyInvariantGateTests.AssertMetadataOnly` now includes `/home/`, `/Users/`, `/var/` and `/tmp/` in its absolute-path checks.

### DW-234: `InventoryChannel.Clone()` use-after-dispose latent risk

status: done 2026-08-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates round 3 (2026-05-18)"), 2026-08-24
archived: 2026-09-18

### DW-235: `schema_version "1.0.0"` hard-coded coupling between corpus and test

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates round 3 (2026-05-18)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs
reason: `schema_version "1.0.0"` hard-coded coupling between corpus and test [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `SentinelCorpusDeclaresAuthoritativeSyntheticVocabulary`] — intentional schema-version gating; lift only when schema iterates.
status: open

### DW-236: File-locking races on Windows runners under parallel xUnit

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates round 3 (2026-05-18)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs
reason: File-locking races on Windows runners under parallel xUnit [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `ScanText` via `File.ReadAllText`] — rare on current runner topology.
status: done 2026-12-01
resolution: Updated `SafetyInvariantGateTests.ReadRequiredFile` to open files with `FileShare.ReadWrite | FileShare.Delete` and bounded chunked streaming capped at `MaxInputBytes`, routed `SafetyInvariantGateTests.RunnerTests` through `ReadRequiredFile` and `ParseSafetyJson`, and added concurrent-handle and UTF-8 BOM size-boundary tests. Implementation: 8d565f6664d369d6238ba2c9e67793473b493d09; review follow-up: 37585afdfbf856ff0918228515b46eac7dd50591.

### DW-237: Case-collision normalization across OS in `EnumerateSourceFiles`

status: done 2026-11-22
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates round 3 (2026-05-18)"), 2026-08-24
archived: 2026-11-24

### DW-238: Workflow doc claim `checkout with submodules: false` not visibly enforced in this diff

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates round 3 (2026-05-18)"), 2026-08-24
archived: 2026-09-18

### DW-239: `safe-provenance` classification global allowlist behavior

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates round 3 (2026-05-18)"), 2026-08-24
archived: 2026-11-30

### DW-240: `HashSet<SafetyScanDiagnostic>` dedup may hide multi-route findings when a file is reached via multiple channels

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-18, Round 4)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs
reason: `HashSet<SafetyScanDiagnostic>` dedup may hide multi-route findings when a file is reached via multiple channels [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `ScanManifestCoveredArtifacts`] — `SafetyScanDiagnostic` is `sealed record` so dedup is structurally correct; revisit only if a redundant-route signal becomes needed.
status: open

### DW-241: `MissingChannelDiagnostics` uses a single canned `Remediation` string for all prerequisite-drift channels

status: done 2026-11-22
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-18, Round 4)"), 2026-08-24
archived: 2026-11-24

### DW-242: `-SkipRestoreBuild` probes only the test assembly, not direct dependencies like `Hexalith.Folders.Contracts.dll`

status: done 2026-11-22
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-18, Round 4)"), 2026-08-24
archived: 2026-11-24

### DW-243: `AssertContainsText` emits `SAFETY-PREREQUISITE-DRIFT` for both "required marker absent" and "context-query missing" cases

status: done 2026-11-22
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-18, Round 4)"), 2026-08-24
archived: 2026-11-24

### DW-244: `LoadYamlMapping` / `JsonDocument.Parse` calls lack bounded options (max depth, size cap) [multiple call sites in `tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs`]

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-18, Round 4)"), 2026-08-24
archived: 2026-11-24

### DW-245: `BoundedDiagnosticException` does not validate `ruleId` against an allowed set nor assert `remediation` through `AssertMetadataOnly`

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-18, Round 4)"), 2026-08-24
archived: 2026-11-24

### DW-246: `AssertRepositoryRelativePath` does not reject UNC paths

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-18, Round 4)"), 2026-08-24
archived: 2026-09-18

### DW-247: `SerializeYaml` constructs `StringWriter` without `CultureInfo.InvariantCulture`

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-18, Round 4)"), 2026-08-24
archived: 2026-11-24

### DW-248: `LoadOpenApiOperationIds` crashes on `$ref`-only method operations and on a method-mapping missing `operationId`

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18, Round 2)"), 2026-08-24
archived: 2026-11-24

### DW-249: `ParseRequiredBoolean` rejects YAML 1.1 numeric booleans

status: done 2026-11-22
origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18, Round 2)"), 2026-08-24
archived: 2026-11-24

### DW-250: `Write-GovernanceReport` lacks `try/catch` around the JSON write

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18, Round 2)"), 2026-08-24
archived: 2026-11-24

### DW-251: `ReadRootTargetFramework` regex matches the first uncommented `<TargetFramework>` and does not strip XML comments or handle conditioned elements

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18, Round 2)"), 2026-08-24
archived: 2026-11-24

### DW-252: `IsGeneratedOrBuildOutput` path-segment check is case-sensitive

status: done 2026-10-28
origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18, Round 2)"), 2026-08-24
archived: 2026-11-24

### DW-253: `accesscontrol.yaml` ships `defaultAction: allow` for every Dapr app with no environment guard

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of story-2.1 (2026-05-18)"), 2026-08-24
archived: 2026-09-18

### DW-254: JWT audience hard-coded to `hexalith-eventstore` across all four services, `SigningKey=""`, `RequireHttpsMetadata=false`

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of story-2.1 (2026-05-18)"), 2026-08-24
archived: 2026-09-18

### DW-255: `Workers/Program.cs` is an empty host with no `IHostedService`, no Tenants subscription, no work

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of story-2.1 (2026-05-18)"), 2026-08-24
archived: 2026-09-18

### DW-256: `RemovedConfigurationKeys` set has no size cap or rate limit

origin: migrated from legacy ledger ("Deferred from: code review of story-2.1 (2026-05-18)"), 2026-08-24
location: src/Hexalith.Folders/Projections/TenantAccess/FolderTenantAccessHandler.cs:111
reason: `RemovedConfigurationKeys` set has no size cap or rate limit [`src/Hexalith.Folders/Projections/TenantAccess/FolderTenantAccessHandler.cs:111`] — no AC bounds it; revisit when the durable projection store choice (Story 2.x / 7.x) lands and retention strategy is decided.
status: open
decision: 2026-08-25 Keep open

### DW-257: Hard-coded `localhost:6379` Redis with no `AddRedis()` resource in AppHost

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of story-2.1 (2026-05-18)"), 2026-08-24
archived: 2026-09-18

### DW-258: `OrganizationAclMetadataLeakageTests` scans only the happy-path single-Grant result; multi-op `Initialize` results, rejection paths (including the pre-allow tenant-denied path that echoes raw…

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-2-implement-organization-aggregate-acl-baseline (2026-05-18)"), 2026-08-24
archived: 2026-11-30

### DW-259: `OrganizationAclTenantGate` has no DI/composition root wiring yet

origin: migrated from legacy ledger ("Deferred from: code review of 2-2-implement-organization-aggregate-acl-baseline (2026-05-18)"), 2026-08-24
location: src/Hexalith.Folders/Aggregates/Organization/OrganizationAclTenantGate.cs
reason: `OrganizationAclTenantGate` has no DI/composition root wiring yet [`src/Hexalith.Folders/Aggregates/Organization/OrganizationAclTenantGate.cs`] — the gate is unreachable from any handler/controller/actor in the diff. Spec scope is "domain only"; production wiring belongs to a later Epic 2 worker/handler story. Tracking note so a downstream story does not bypass the gate.
status: done 2026-12-01
resolution: Registered `OrganizationAclTenantGate` via `AddOrganizationAclTenantGate()` in `FoldersServerHostComposition` and routed `FolderDomainProcessor.ProcessOrganizationAclAsync` through `OrganizationAclTenantGate.HandleAsync` (preserving initialization guards, pre-append `ReauthorizeOrganizationAclMutationAsync`, OTel fallback trace tags, competing `ManagedTenantId` rejection, and non-Accepted callback guard), with unit and no-touch `/process` integration tests. Implementation: fcedb1dd3d28a03071d7d81a4d2d7f50646ab0b0; review follow-up: d5560502742544fa87cbbb67e8b7f0f07243806c.
decision: 2026-08-25 Wire in Story 12.1 — Add the gate to the real organization command path with DI registration and no-touch tenant-denial integration evidence.

### DW-260: Validator silently overwrites identical-tuple operations via `unique[$"{intent}|{tupleKey}"] = operation`

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-2-implement-organization-aggregate-acl-baseline (2026-05-18)"), 2026-08-24
archived: 2026-11-30

### DW-261: Future-dated evidence has no inline test row in `OrganizationAclTenantEvidenceGateTests.RejectedTenantEvidenceShouldPreventAllStreamSideEffects`

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 2-2-implement-organization-aggregate-acl-baseline (2026-05-18)"), 2026-08-24
archived: 2026-11-24

### DW-262: `OrganizationStreamName.IsValidSegment` uses `ToLowerInvariant` for canonical-casing check

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-2-implement-organization-aggregate-acl-baseline (2026-05-18)"), 2026-08-24
archived: 2026-09-18

### DW-263: `OrganizationAclAction.IsSupported` lets ZWSP-suffixed actions past `IsNullOrWhiteSpace` and `value.Trim()` equality, then rejects at the `HashSet` lookup

origin: migrated from legacy ledger ("Deferred from: code review of 2-2-implement-organization-aggregate-acl-baseline (2026-05-18)"), 2026-08-24
location: src/Hexalith.Folders/Aggregates/Organization/OrganizationAclAction.cs:20-23
reason: `OrganizationAclAction.IsSupported` lets ZWSP-suffixed actions past `IsNullOrWhiteSpace` and `value.Trim()` equality, then rejects at the `HashSet` lookup [`src/Hexalith.Folders/Aggregates/Organization/OrganizationAclAction.cs:20-23`] — fails closed (returns `UnsupportedAction`), so no correctness gap, but a regex guard would surface the malformed input as a more specific signal. Cosmetic.
status: done 2026-12-02
resolution: Added compiled canonical lower-snake-case regex `OrganizationAclAction.HasValidSyntax` and single-pass `Rune.TryGetRuneAt` `ContainsDisallowedControlOrFormatCharacters` guard (rejecting control characters, Unicode format/ZWSP/BOM characters, unpaired UTF-16 surrogates, line/paragraph separators, and non-ASCII space separators), wired `OrganizationAclCommandValidator` to return `OrganizationAclResultCode.MalformedEvidence` for control/invisible/surrogate action pollution while preserving `UnsupportedAction` for well-formed unknown tokens, and added unit tests. Implementation: f4200612fea96d2338e1b94b3ed57902eeba5460; review follow-up: b8c7ada9181f46a406b95f2ad76092130a667dae.

### DW-264: `EventStoreClaimTransformEvidence.Allowed` exposes its internal `HashSet<string>` via `IReadOnlySet<string>`

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of story-2.6 (2026-05-19)"), 2026-08-24
archived: 2026-11-24

### DW-265: Authorization unit tests pin to a single UTC instant

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of story-2.6 (2026-05-19)"), 2026-08-24
archived: 2026-11-24

### DW-266: `ConfigurationDaprPolicyEvidenceProvider` does not validate empty/missing allow-lists at registration time

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of story-2.6 (2026-05-19)"), 2026-08-24
archived: 2026-11-30

### DW-267: Bounded-diagnostic-read tests don't assert max count/size or non-touch of provider/repository/file/workspace

origin: migrated from legacy ledger ("Deferred from: code review of story-2.6 (2026-05-19)"), 2026-08-24
location: n/a
reason: Bounded-diagnostic-read tests don't assert max count/size or non-touch of provider/repository/file/workspace — current seams don't expose those paths, so the invariant is satisfied by construction; revisit when diagnostic surface grows.
status: done 2026-12-02
resolution: Tightened handler-level upper bounds in `FolderScopedDiagnosticsQueryHandler`, `TenantScopedDiagnosticsQueryHandler` (`OpsConsoleDiagnosticBounds`: 32 field classifications, 16 KiB payload ceiling), and `ProviderSupportEvidenceQueryHandler` (limit clamp 50/100, misaligned `NextCursor` clearing on truncation, zero-buffer `BoundedByteCountingStream` 64 KiB full-payload check, and source-generated `[LoggerMessage]` warnings), and added `BoundedDiagnosticReadBoundaryTests` + `LayeredFolderAuthorizationServiceTests` + handler bounds tests proving count/size ceilings and zero touches across all 10 provider, repository, file, and workspace DI seams on allowed and denied paths. Implementation: 186fb9af7829d2b296e939a657a96878bcbfa951; review follow-up: b8c7ada9181f46a406b95f2ad76092130a667dae.

### DW-268: Preflight result `fail` in `_bmad-output/process-notes/predev-preflight-2026-05-19T120131Z.json` (36 dirty paths)

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of story-2.6 (2026-05-19)"), 2026-08-24
archived: 2026-09-18

### DW-269: Restore the systemic test-host composition baseline

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
archived: 2026-09-18

### DW-270: P1: `InMemoryFolderRepository.EventsAppended`/`ResetAppendCounters` are not lock-guarded for reads

status: done 2026-08-28
origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
archived: 2026-09-18

### DW-271: P4: No foreign-tenant-smuggling integration row exercising `HasCompetingClientTenant`/`TenantMismatch` end-to-end

status: done 2026-08-28
origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
archived: 2026-09-18

### DW-272: W1: `CancellationToken` cannot propagate into `IDomainProcessor.ProcessAsync`

status: done 2026-08-25
origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
archived: 2026-09-18

### DW-273: W3: `FolderAccessTenantGate.HasCompetingClientTenant` does not guard whitespace-only keys in `ClientControlledTenantIds`

status: done 2026-11-23
origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
archived: 2026-11-24

### DW-274: W4: `FolderAccessTenantGate` evaluates ACL evidence before schema validation (inverse of archive gate order)

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
archived: 2026-11-30

### DW-275: W5: `FolderArchiveTenantGate.Map(TenantAccessOutcome.Allowed)` returns `MalformedEvidence` without an OTel trace tag; `FolderAccessTenantGate` stamps `Activity.Current?.SetTag(...)` for the same…

origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
location: FolderArchiveTenantGate.Map(TenantAccessOutcome.Allowed
reason: W5: `FolderArchiveTenantGate.Map(TenantAccessOutcome.Allowed)` returns `MalformedEvidence` without an OTel trace tag; `FolderAccessTenantGate` stamps `Activity.Current?.SetTag(...)` for the same branch. Minor observability gap; pre-existing in archive gate.
status: done 2026-12-01
resolution: `FolderArchiveTenantGate.Map` now stamps `hexalith.folders.archive_gate.allowed_invariant_violation` (`true`) and `hexalith.folders.archive_gate.unknown_outcome` (`outcome.ToString()`) on `Activity.Current`, matching sibling `FolderAccessTenantGate`, verified by isolated `ActivityListener` unit tests in `FolderArchiveAuthorizationGateTests` (commits `12ce0c8c`, `aba6c975`).

### DW-276: W6: TOCTOU window between `TryGetIdempotencyFingerprint` and `AppendIfFingerprintAbsent` in both gates

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
archived: 2026-09-18

### DW-277: W7: `FolderArchiveTenantGate` calls `BindArchiveDecisionFingerprint` before `EvaluatePolicy`; `validation.IdempotencyFingerprint!` null-forgiving dereference would NRE if a custom validator…

status: done 2026-08-28
origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
archived: 2026-09-18

### DW-278: W8: `FolderAccessTenantGate.cs:110` null-forgiving `validation.IdempotencyFingerprint!` after `IsAccepted` guard

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
archived: 2026-11-30

### DW-279: `hasMore`/`nextCursor` in `ContextSearchQueryHandler.cs:211-212` are derived from the index's raw `TotalCount` (before the Folders-side security trim + hydration), so a page whose remaining…

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of story-10.5 (2026-06-24)"), 2026-08-24
archived: 2026-09-18

### DW-280: SDK `ContextIndexSearchRequest.Limit` is generated as a non-nullable `int` (NSwag), so an SDK caller who omits `limit` serializes `limit:0`, which the server's `<= 0` guard rejects

origin: migrated from legacy ledger ("Deferred from: code review of story-10.5 (2026-06-24)"), 2026-08-24
location: limit:0
reason: SDK `ContextIndexSearchRequest.Limit` is generated as a non-nullable `int` (NSwag), so an SDK caller who omits `limit` serializes `limit:0`, which the server's `<= 0` guard rejects — contradicting the OpenAPI "defaults to the maximum when omitted". **Pre-existing systemic NSwag pattern**, identical to `FileSearchRequest.Limit`/`WorkspaceFileContextQueryHandler`; 10.5 faithfully mirrors the convention. Spine-wide fix: emit nullable `int?` for optional non-required numerics (preferred, keeps `minimum:1`), or relax the server guard to treat absent-or-zero as default — applied uniformly across the spine, not in 10.5.
status: done 2026-12-01
resolution: Extended `GeneratedClientPostProcessor` to convert non-required non-enum numeric properties across OpenAPI `paths.*.requestBody` schemas to nullable CLR types with `NullValueHandling.Ignore` (fixing `ContextIndexSearchRequest.Limit` omitting `"limit"` when null while preserving `<= 0` validation), regenerated `HexalithFoldersClient.g.cs` and `HexalithFoldersIdempotencyHelpers.g.cs`, and added generator, serialization, and end-to-end SDK tests. Implementation: ae7c6b1fff3dc1c517c35ae2e7a1d155438504c7; review follow-up: d5560502742544fa87cbbb67e8b7f0f07243806c.
decision: 2026-08-25 Generate nullable limits — Make non-required numeric request properties nullable spine-wide, regenerate clients, and preserve minimum validation for supplied values.

### DW-281: `GetFolderIndexingStatus`'s generated `parity-contract.yaml` row lists `adapter_expectations: [cli, mcp, rest, sdk]` while the op's `transportParity` is `[rest, sdk, mcp]` and the CLI deliberately…

origin: migrated from legacy ledger ("Deferred from: code review of story-10.5 (2026-06-24)"), 2026-08-24
location: parity-oracle-generator/Program.cs
reason: `GetFolderIndexingStatus`'s generated `parity-contract.yaml` row lists `adapter_expectations: [cli, mcp, rest, sdk]` while the op's `transportParity` is `[rest, sdk, mcp]` and the CLI deliberately ships no `indexing-status` subcommand. **Pre-existing generator behavior**: `parity-oracle-generator/Program.cs` `AdapterExpectations()` hardcodes `[rest,sdk,cli,mcp]` for every row (same artifact on the pre-existing rest/sdk-only `GetFolderLifecycleStatus`); non-load-bearing, no test fails. Fix = derive the adapter set from `transportParity` and regenerate spine-wide; do NOT hand-edit the generated row (mutation_rules forbid it).
amended (2026-11-24): The cited symptom is obsolete. Both spines now declare `transportParity: [rest, sdk, mcp, cli]` for `GetFolderIndexingStatus` and `SearchFolderIndexedFiles`, and the CLI ships `context indexing-status`. The remaining defect is in the generator, `tests/tools/parity-oracle-generator/Program.cs`: `AdapterExpectations()` still emits `cli`, `mcp`, `rest` and `sdk` for every row (plus `ui` for `operations_console_projection` rows), while 47 of the 49 v2 operations declare only `[rest, sdk]`. Deriving the list from `transportParity` would remove CLI and MCP oracle expectations that those adapters still implement and test, so the fix needs a parity-contract decision first.
status: open

### DW-282: Server context-search facade lacks an EventStore-backed bridge read model

origin: migrated from legacy ledger ("Deferred from: code review of story-10.5 (2026-06-24)"), 2026-08-24
location: src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs:78
reason: **(#2, decision: accept deferral)** The deployed Server facade serves zero items: `AddFoldersContextSearchFacade` registers the live `MemoriesFolderSearchSource` but no Server-side EventStore-backed `ISemanticIndexingBridgeReadModel`, so `AddFoldersContextSearchQueries` leaves the fail-safe `UnavailableSemanticIndexingBridgeReadModel` (empty list) in place and every Memories hit is dropped in hydration. Accepted by Jerome (2026-06-24) as the documented AC15 DCP-lane deferral; AC9-live carved out of acceptance. **Tracked follow-up**: register `EventStoreSemanticIndexingBridgeStore` in `AddFoldersContextSearchFacade` (mirror `FoldersWorkersModule`) and verify the live round-trip once a DCP-capable `aspire run` lane + a populated `folders-index` (from Story 10.4) exist. The honest-status companion fix (indexing-status → `ReadModelUnavailable` instead of false "empty/Current") was applied in this review.
status: done 2026-12-04
resolution: `AddFoldersContextSearchFacade` replaces the unavailable reader with `EventStoreSemanticIndexingBridgeStore` in the production Server. Story 10.8 retains the separate live round-trip proof.

### DW-283: Direct Memories egress bypasses the Dapr invoke allow-rule

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of story-10.5 (2026-06-24)"), 2026-08-24
archived: 2026-09-18

### DW-284: Live Server facade still depends on the unavailable bridge read model

origin: migrated from legacy ledger ("Deferred from: code review of 10-5-expose-authorized-folders-query-facade-over-memories (2026-06-26)"), 2026-08-24
location: src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs:78
reason: Live Server facade still depends on the unavailable bridge read model (`src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs:78`) — accepted in the story's 2026-06-24 review resolutions as the AC15 DCP-lane/live-round-trip follow-up.
status: done 2026-12-04
resolution: The Server facade now resolves `EventStoreSemanticIndexingBridgeStore` instead of the unavailable placeholder. Story 10.8 retains the separate live round-trip proof.

### DW-285: Dapr invoke allow-rule is conditional because the facade uses a direct Memories base-address client

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 10-5-expose-authorized-folders-query-facade-over-memories (2026-06-26)"), 2026-08-24
archived: 2026-09-18

### DW-286: Generated `ContextIndexSearchRequest.Limit` is non-nullable despite optional OpenAPI semantics

origin: migrated from legacy ledger ("Deferred from: code review of 10-5-expose-authorized-folders-query-facade-over-memories (2026-06-26)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generated/HexalithFoldersClient.g.cs:11383
reason: Generated `ContextIndexSearchRequest.Limit` is non-nullable despite optional OpenAPI semantics (`src/Hexalith.Folders.Client/Generated/HexalithFoldersClient.g.cs:11383`) — pre-existing systemic NSwag optional-numeric pattern already recorded for 10.5; fix spine-wide rather than hand-edit generated code.
status: done 2026-12-01
resolution: Resolved alongside DW-280 in ae7c6b1fff3dc1c517c35ae2e7a1d155438504c7 and d5560502742544fa87cbbb67e8b7f0f07243806c (`ContextIndexSearchRequest.Limit` is now generated as `int?` with `NullValueHandling.Ignore`).

### DW-287: Required test lane still has the pre-existing `.slnx` inventory red

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 10-5-expose-authorized-folders-query-facade-over-memories (2026-06-26)"), 2026-08-24
archived: 2026-09-18

### DW-288: Harden the canonical submodule command contract to parse and compare the exact nonrecursive command token set.

status: done 2026-08-24
origin: migrated from legacy ledger ("Deferred from: code review of 10-5-expose-authorized-folders-query-facade-over-memories (2026-06-26)"), 2026-08-24
source_spec: _bmad-output/implementation-artifacts/spec-run-tests-and-fix-failures.md
archived: 2026-09-18

### DW-289: Reject contradictory explicit Hexalith dependency-mode switches during MSBuild evaluation.

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 10-5-expose-authorized-folders-query-facade-over-memories (2026-06-26)"), 2026-08-24
source_spec: _bmad-output/implementation-artifacts/spec-run-tests-and-fix-failures.md
archived: 2026-11-30

### DW-290: Missing Tier-3 real-materializer proof (AC10).

origin: migrated from legacy ledger ("Deferred from: code review of 10-6-replace-fail-closed-content-materializer-with-metadata-derived (2026-07-14)"), 2026-08-24
location: tests/Hexalith.Folders.AppHost.Tests/FoldersTopologyCrossProcessTests.cs:79-160
reason: **Missing Tier-3 real-materializer proof (AC10).** Deferred by Administrator: "Defer AC10 and keep Story 10.6 in progress until its prerequisites land." The existing opt-in mutation smoke publishes an envelope without asserting an indexed outcome, while the index round-trip seeds `SearchIndexEntryChanged` directly and bypasses the materializer (`tests/Hexalith.Folders.AppHost.Tests/FoldersTopologyCrossProcessTests.cs:79-160`).
status: open

### DW-291: EventStore write side emits no accepted folder-mutation events for the worker subscription.

origin: migrated from legacy ledger ("Deferred from: code review of 10-6-replace-fail-closed-content-materializer-with-metadata-derived (2026-07-14)"), 2026-08-24
location: src/Hexalith.Folders/Aggregates/Folder/WorkspaceFileMutationService.cs:201-205; src/Hexalith.Folders.Server/FolderDomainProcessor.cs:1257-1276,1340
reason: **EventStore write side emits no accepted folder-mutation events for the worker subscription.** `WorkspaceFileMutationService` appends aggregate events to `IFolderRepository` (`src/Hexalith.Folders/Aggregates/Folder/WorkspaceFileMutationService.cs:201-205`), but `FolderDomainProcessor.ToDomainResult` maps every accepted result to `PayloadNoOpDomainResult`, whose EventStore event list is empty (`src/Hexalith.Folders.Server/FolderDomainProcessor.cs:1257-1276,1340`). Consequently EventStore cannot publish `WorkspaceFileMutationAccepted` to `folders.events`; Story 10.6's materializer is unreachable from genuine accepted mutations until the durable write-side/data-plane work lands.
status: done 2026-12-04
resolution: Signed production `/process` tests verify that accepted file adds and removals return `WorkspaceFileMutationAccepted` events. The live mutation-to-index round trip and retry evidence remain separate.

### DW-292: Production effective-permissions read model is never populated, so the indexing policy gate denies delivered mutations.

origin: migrated from legacy ledger ("Deferred from: code review of 10-6-replace-fail-closed-content-materializer-with-metadata-derived (2026-07-14)"), 2026-08-24
location: src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:247
reason: **Production effective-permissions read model is never populated, so the indexing policy gate denies delivered mutations.** `AddFoldersLayeredAuthorization` registers a fresh `InMemoryEffectivePermissionsReadModel` (`src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:247`), while production has no caller of its `Save` method. `FailClosedSemanticIndexingPolicyEvaluator` therefore receives `NotFoundSafe` from the permission provider and returns `folder_acl_denied` before invoking the content materializer. This is pre-existing authorization-projection/data-plane work, not introduced by Story 10.6.
status: done 2026-12-04
resolution: Server and Workers register the durable EventStore permissions reader. Workers dispatch folder and organization permission events to populate it, and real-host composition tests verify the registration. This does not close Story 10.8 live indexing qualification.
decision: 2026-08-25 Create prerequisite story — Assign a durable projection owner before Story 10.8 and implement EventStore-backed population, replay, Server registration, restart, tenant-isolation, and failure evidence.

### DW-293: No test verifies that the new complete upsert attribute set keeps the archive soft-delete re-send off its legacy identity-reconstruction branch.

status: done 2026-11-24
origin: migrated from legacy ledger ("Deferred from: code review of 10-6-replace-fail-closed-content-materializer-with-metadata-derived (2026-07-14)"), 2026-08-24
source_spec: _bmad-output/implementation-artifacts/10-6-replace-fail-closed-content-materializer-with-metadata-derived.md
archived: 2026-11-30

### DW-294: Forgejo silently ignores the now-required provider idempotency admission.

status: done 2026-08-28
origin: code review of spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
source_spec: _bmad-output/implementation-artifacts/spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
archived: 2026-09-18

### DW-295: The repository provisioning admission seam fails open and is never checked against the requesting intent.

origin: code review of spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
location: src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningProcessManager.cs:79-84
source_spec: _bmad-output/implementation-artifacts/spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
reason: `RepositoryProvisioningContext.IdempotencyAdmission` is optional and defaults to `Fresh`, so a future construction site that forgets to populate it degrades the new gate to "execute as new work" with no test failing. Separately, `ContextMatchesRequested` validates tenant, organization, and binding ref but never checks that `context.IdempotencyAdmission.IntentFingerprint` equals `requested.IdempotencyFingerprint`, so once Story 12.6 supplies real admissions a mismatched one would be honoured. Both become live hazards only when 12.6 wires the durable producer; the optional default is deliberate for now because the folder ledger still owns dedup.
amended (2026-08-25, code review of story 3.10): the worker is only half the gap. `RepositoryBindingService` (`src/Hexalith.Folders/Aggregates/Folder/RepositoryBindingService.cs:190-195`) hard-codes `ProviderIdempotencyDisposition.Fresh` with **no injection seam at all** — not an optional context field that could be populated, but a literal. It is the only production caller that reaches the binding gate today. Consequence: `idempotency_key_expired`, the behaviour that HALTed Story 3.10 twice, is unreachable on every production path, so AC7 is proven by boundary unit tests only. Story 12.6 must add the seam here as well as populate the worker's context.
status: done 2026-12-02
resolution: Closed the remaining command-side gap alongside the hardened `RepositoryProvisioningProcessManager` by adding `ProviderIdempotencyAdmission? IdempotencyAdmission = null` on `BindRepositoryRequest`, enforcing fail-closed `ValidateIdempotencyAdmission` (including upfront `EquivalentReplay` prior-outcome validation, `IntentFingerprint` match, `Expired -> IdempotencyKeyExpired`, `Conflict -> IdempotencyConflict`) in `RepositoryBindingService.BindAsync` before repository/readiness/provider access, introducing async `IRepositoryBindingIdempotencyAdmissionResolver` in `FolderDomainProcessor` (mapping resolver faults to `IdempotencyUnavailable`), and adding unit/worker/`/process` tests. Implementation: da0192e3f68e34ee6e80b0344c64a327e3295e58; review follow-up: b8c7ada9181f46a406b95f2ad76092130a667dae.

### DW-296: Idempotency conflict and expiry from the provider map to a repository conflict at the API boundary.

status: done 2026-11-24
origin: code review of spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
source_spec: _bmad-output/implementation-artifacts/spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
archived: 2026-11-30

### DW-297: An equivalent-replay bind is indistinguishable from a fresh bind in the event stream.

origin: code review of spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
location: src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningProcessManager.cs (MapProviderResult); src/Hexalith.Folders/Aggregates/Folder/RepositoryBindingService.cs (BuildOutcomeEvents)
source_spec: _bmad-output/implementation-artifacts/spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
reason: Both outcome mappers branch on `IsSuccess` only and discard `EquivalentExisting`, so an `existing_equivalent` replay appends a plain `RepositoryBound`. Nothing durable records that no provider work happened, which weakens later reconciliation and audit evidence. Pre-existing shape, but Story 3.10 makes replay reachable through the provider gate.
status: done 2026-12-01
resolution: Introduced additive `RepositoryBindingReplayed` (`IFolderEvent`) with bounded sanitized prior replay evidence, emitted it on `EquivalentExisting` replays in `RepositoryBindingService` and `RepositoryProvisioningProcessManager` (sharing the logical `"repository_bound"` outcome fingerprint for concurrent at-least-once safety), updated `FolderStateApply`, `FolderListProjection`, `FolderDomainProcessor` audit classification, known-event registration, event-evolution inventory, and added full replay/projection/serialization/wire tests. Implementation: c6438b7a6910666cafe6cee844fa02b0395c94cd; review follow-up: d5560502742544fa87cbbb67e8b7f0f07243806c.
decision: 2026-08-28 Add replay outcome event — Introduce an additive replay outcome event with bounded prior evidence and update projections, audit mapping, serialization, and replay tests.
decision: 2026-08-28 Add replay outcome event — Introduce an additive replay outcome event with bounded prior evidence and update projections, audit mapping, serialization, and replay tests.

### DW-298: Four Story 3.11 test failures were unmasked by the Story 3.10 compile repair and have no owner.

origin: code review of spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
location: tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubDependencyGuardTests.cs; tests/Hexalith.Folders.Tests/Providers/GitHub/OctokitGitHubApiClientTests.cs
source_spec: _bmad-output/implementation-artifacts/spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
reason: `tests/Hexalith.Folders.Tests/Providers/GitHub/OctokitGitHubApiClientTests.cs:623` carried a `CS8122` that made the whole test project unbuildable, so no Folders test had run since Story 3.11 landed at `a69dd84`. Repairing it exposed four genuine pre-existing failures: `GitHubDependencyGuardTests.ProviderReadinessCompositionResolvesGitHubAndForgejoExactlyOnce` (unresolvable `ILogger<FolderTelemetryEmitter>`), `OctokitGitHubApiClientTests.MutationStatusTransportFailuresUseOneReadAndNoMutation(malformed)`, `OctokitGitHubApiClientTests.ExplicitCommitRejectsMalformedCreatedCommitBeforeRefMovement(uppercase-sha)`, and `OctokitGitHubApiClientTests.MutationStatusRejectsEqualOrNonCanonicalExpectedShasWithoutObservation`. Attribution proven: reverting every Story 3.10 change and keeping only the one-line repair reproduces the same four failures. They belong to the Story 3.11 slice, whose spec reads `in-review` while `sprint-status.yaml:105` still reads `backlog`.
diagnosis (2026-08-25): three are test defects, one is a production defect.
  1. `ProviderReadinessCompositionResolvesGitHubAndForgejoExactlyOnce` — TEST. Builds a bare `ServiceCollection` with `ValidateOnBuild = true` but never calls `AddLogging()`, while `AddFoldersProviderReadiness` -> `AddFoldersObservability` has registered `FolderTelemetryEmitter(IEnumerable<IFolderAuditObserver>, ILogger<FolderTelemetryEmitter>)` since Story 4.14. Production hosts supply logging, so only this container fails. Fix: add `services.AddLogging();` to the test.
  2. `ExplicitCommitRejectsMalformedCreatedCommitBeforeRefMovement(uppercase-sha)` — TEST. The scenario builds its SHA as `CommitSha.ToUpperInvariant()`, but `CommitSha` is `"3333...3333"` (digits only), so uppercasing is a no-op and the response carries a perfectly canonical SHA. The commit therefore validates and the ref update correctly proceeds, giving 3 requests instead of the asserted 2. Production `TryGitSha` does reject `A-F`. Fix: use a constant containing hex letters (e.g. `"cccc..."`) so `ToUpperInvariant()` actually produces a non-canonical SHA.
  3. `MutationStatusRejectsEqualOrNonCanonicalExpectedShasWithoutObservation` — TEST. Same digits-only `ToUpperInvariant()` no-op as (2); it is the `uppercase` assertion that fails, not `equal`. Same fix.
  4. `MutationStatusTransportFailuresUseOneReadAndNoMutation(malformed)` — PRODUCTION. `IsMalformedJsonException` (`src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs:907`) detects malformed bodies by testing whether the exception type NAME contains `"Json"`. Octokit 14.0.0 throws `Octokit.SerializationException` from its bundled SimpleJson deserializer, which does not match, so the mapper falls through to `UnexpectedTransportFailure` instead of `MalformedResponse`. Confirmed by inspecting the pinned `Octokit.dll`, which declares `SerializationException` and no `*JsonException`. Observation paths misclassify; mutation paths reach `AmbiguousMutationResponse` either way, so mutation safety is unaffected. Fix: match `SerializationException` as well as the name heuristic.
resolution (2026-08-25): all four fixed at the user's explicit request, outside Story 3.10's original scope.
  - `GitHubDependencyGuardTests` now calls `services.AddLogging()` before the ValidateOnBuild container is built.
  - `OctokitGitHubApiClientTests.CommitSha` changed to `"33333333333333333333333333333333333333cc"` so the two non-canonical-SHA scenarios actually produce an uppercase SHA; no production change was needed for (2) or (3).
  - `IsMalformedJsonException` now matches `System.Runtime.Serialization.SerializationException` in addition to the type-name heuristic. Diagnosis confirmed empirically: the malformed case goes green with that single change.
  - `Hexalith.Folders.Tests` is 1535/1535 for the first time since Story 3.11 landed at `a69dd84`. Story 3.11's review should still confirm it accepts these edits to its own slice.
status: resolved

### DW-299: Four near-identical ReplayOrReject gates can drift apart.

origin: code review of spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
location: src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs; src/Hexalith.Folders/Providers/GitHub/GitHubProvider.Mutations.cs
source_spec: _bmad-output/implementation-artifacts/spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
reason: There are now four admission gates differing only in result type — two for creation/binding and two for change-set/commit. They already drifted once: the Story 3.10 pair initially shipped without the malformed-admission boundary checks its Story 3.11 sibling performs (fixed in review). A single helper returning `(ProviderFailureCategory, string)?`, the shape `ValidateBoundary` in `Mutations.cs` already uses, would make divergence impossible. Refactoring the Story 3.11 gates is outside Story 3.10's authority.
amended (2026-08-25, code review of story 3.10): the drift was not merely a risk — it had already produced a contradiction. Story 3.10 validated `PriorReconciliationReference` with `IsSafeFingerprint` (exactly 64 lowercase hex) while Story 3.11 validated the same field with `IsSafeOpaqueReference` (<=128 chars, `-_.:` allowed, ULID-shaped), so one durable admission from Story 12.6 could not have satisfied both gates. In the other direction the Story 3.10 gate was the weaker one: it required neither `PriorOutcomeDisposition` nor `PriorOperationReference`, and never allow-listed the prior reason or remediation codes.
resolution (2026-08-25): closed on the Story 3.10 side. `IsReplayEvidenceWellFormed` in `GitHubProvider.cs` now applies the same per-disposition rules as `IsOperationAdmissionWellFormed`, and both call the shared `IsSafeOpaqueReference` / `IsSafeFingerprint` / `SafeRetryAfter` / `AllowedOperationRemediationCodes` members of the same partial class. Reason codes are checked against the Story 3.11 allow-list first, with a repository-scoped set for the create/bind additions. The remaining item is the structural one: four gates still exist and a single shared helper would make future divergence impossible. That refactor still needs Story 3.11's authority.
resolution (2026-09-06, spec-3-11-github-file-mutation-commit-status-and-failure-behavior-2): closed the remaining structural item. Added `GitHubReplayAdmissionClassifier` (`src/Hexalith.Folders/Providers/GitHub/GitHubReplayAdmissionClassifier.cs`) with two members -- `RequiresReplay(ProviderIdempotencyDisposition)` and `ClassifyRejection(ProviderIdempotencyDisposition)` -- and rewrote all four `ReplayOrReject` gates (`GitHubProvider.cs`'s create/bind pair and `GitHubProvider.Operations.cs`'s mutation/commit pair) to call it instead of repeating the disposition switch. No gate's public result type, reason codes, or call-count behavior changed; the focused GitHub suite's admission/replay/conflict/expired rows are unchanged.
status: resolved

### DW-300: `IsMalformedJsonException` cites a nonexistent Octokit type, keeps a name-substring heuristic, and ships untested.

origin: code review of 3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
location: src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs:907
source_spec: _bmad-output/implementation-artifacts/3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
reason: Follow-up to DW-298's production fix. Three residual problems. (1) The explanatory comment asserts that "Octokit 14.0.0 surfaces an unparseable response body as `Octokit.SerializationException`", but that type does not exist in the pinned package — verified against `~/.nuget/packages/octokit/14.0.0/lib/netstandard2.0/`, whose `Octokit.xml` contains zero occurrences of `SerializationException` while the DLL string heap carries the BCL `System.Runtime.Serialization.SerializationException`. The code is correct; the load-bearing rationale a future maintainer would trust points at a type that isn't there. (2) The guard remains half a type-name substring test (`Name.Contains("Json")`), which will also swallow unrelated `System.Text.Json` exceptions thrown by our own code and report a programming error as a provider malformed-response. (3) Commit `19f40f2` changed production classification with no test exercising the new `SerializationException` branch. This is the Story 3.11 failure matrix, which Story 3.10's Dev Notes place under "Do Not Touch".
resolution (2026-09-06, spec-3-11-github-file-mutation-commit-status-and-failure-behavior-2): fixed all three. `IsMalformedJsonException` (`src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs`) now matches only `System.Runtime.Serialization.SerializationException`; the `Name.Contains("Json")` heuristic is removed, and the doc comment cites the correct BCL type instead of a nonexistent `Octokit.SerializationException`. Added `OctokitGitHubApiClientTests.Operations.cs`'s `StatusMapsOctokitSerializationExceptionAsMalformedResponse` (asserts a genuine `SerializationException` thrown by the transport still maps to `MalformedResponse` on the Story 3.11 status seam) and `StatusDoesNotMisclassifyAnUnrelatedJsonExceptionAsMalformedResponse` (asserts a `System.Text.Json.JsonException` from our own code now falls through to `UnexpectedTransportFailure` instead of being misclassified). Both pass; the full focused GitHub suite has no new failures.
status: resolved

### DW-301: `AddLogging()` in the dependency guard test masks a real composition gap.

status: done 2026-11-24
origin: code review of 3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
source_spec: _bmad-output/implementation-artifacts/3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
archived: 2026-11-30

### DW-302: An archived or disabled GitHub repository binds successfully.

status: done 2026-11-24
origin: code review of 3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
source_spec: _bmad-output/implementation-artifacts/3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
archived: 2026-11-30

### DW-303: No bounded per-request deadline on the GitHub transport.

status: done 2026-11-24
origin: code review of 3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
source_spec: _bmad-output/implementation-artifacts/3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
archived: 2026-11-30

### DW-304: Sibling digits-only SHA constants carry the `ToUpperInvariant()` vacuity hazard DW-298 fixed once.

origin: code review of 3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
location: tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.cs
source_spec: _bmad-output/implementation-artifacts/3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
reason: DW-298 changed `OctokitGitHubApiClientTests.CommitSha` from digits-only to `"...cc"` because the non-canonical-SHA scenarios uppercase it, and `ToUpperInvariant()` on a digits-only string is a no-op that silently vacates the assertion. The sibling constants `StagedTreeSha = "2222..."` and `PriorOutcomeFingerprint = "1111..."` are still digits-only, and no helper or assertion (e.g. `value.ToUpperInvariant().ShouldNotBe(value)`) prevents a future test from reintroducing the same vacuity. Story 3.11's slice.
resolution (2026-09-06, spec-3-11-github-file-mutation-commit-status-and-failure-behavior-2): gave every named sibling constant at least one lowercase `a`-`f` hex letter so `ToUpperInvariant()` can never be a silent no-op on them again. `OctokitGitHubApiClientTests.Operations.cs`'s `TreeSha` is now `"...222a"` and `CommitSha` is now `"...333c"` (both still 40 characters and valid Git object IDs); `GitHubProviderTests.cs`'s `PriorOutcomeFingerprint` is now `"...111a"` (still exactly 64 lowercase-hex characters, so `IsSafeFingerprint` still accepts it). Covering tests: `ShaConstantsUsedForNonCanonicalAssertionsChangeUnderToUpperInvariant`, `PriorOutcomeFingerprintChangesUnderToUpperInvariant`, and `UppercasedPriorOutcomeFingerprintRejectsEquivalentReplayBeforeProviderAccess` (uppercase fingerprint is rejected as malformed replay evidence with zero provider calls).
status: resolved

### DW-305: ArchiveFolderProcessWiringTests is not selected by a blocking CI lane.

status: done 2026-11-23
origin: spec-deferred 22f7160f19de
source_spec: `spec-archive-process-integration.md`
severity: medium
archived: 2026-11-24

### DW-306: The shared gateway double's new `/process` result-payload propagation is asserted by no gate-selected test.

status: done 2026-11-23
origin: spec-deferred 2143e3ee7943
source_spec: `spec-archive-process-integration.md`
severity: medium
archived: 2026-11-24

### DW-307: Only the `Denied` archive-policy outcome has an integration row; the retryable outcomes have none at the `/process` boundary.

status: done 2026-11-23
origin: spec-deferred 3563da68a6d4
source_spec: `spec-archive-process-integration.md`
severity: medium
archived: 2026-11-24

### DW-308: `HasScopedMetadataProperty` rejects any property name containing `policy`, which production's own richer safe-denial body carries.

status: done 2026-11-23
origin: spec-deferred 2aadb3b7b785
source_spec: `spec-archive-process-integration.md`
severity: medium
archived: 2026-11-24

### DW-309: Follow-up review still recommended for dw-archive-process-integration after the damping cap was spent

status: done 2026-11-24
origin: review-budget-followup
source_spec: `spec-archive-process-integration.md`
severity: low
archived: 2026-11-30

### DW-310: The pre-existing Int32 EventsAppended test affordance can wrap after more than Int32.MaxValue appended events.

status: done 2026-11-23
origin: spec-deferred eacd388efd79
source_spec: `spec-inmemory-repository-lock-cleanup.md`
severity: low
archived: 2026-11-24

### DW-311: A single per-folder `_lastObservedAt` watermark is shared by all six read-model snapshot writers, so one projection's newer timestamp can advance another projection's reported freshness.

status: done 2026-11-23
origin: spec-deferred 94fcd8bf7ae7
source_spec: `spec-inmemory-repository-lock-cleanup.md`
severity: medium
archived: 2026-11-24

### DW-312: The sibling `InMemoryOrganizationProviderBindingRepository` still mixes `ConcurrentDictionary` with `lock (_gate)` and publishes state before its idempotency ledger entry where readers can observe the

status: done 2026-11-23
origin: spec-deferred 49c81b636fb6
source_spec: `spec-inmemory-repository-lock-cleanup.md`
severity: medium
archived: 2026-11-24

### DW-313: The sibling `InMemoryOrganizationProviderBindingRepository` file comment claims it "mirrors the folder repository policy", a claim this change made false.

status: done 2026-11-23
origin: spec-deferred c9d27f6533b9
source_spec: `spec-inmemory-repository-lock-cleanup.md`
severity: low
archived: 2026-11-24

### DW-314: FolderCommandRejected.Create accepts noncanonical numeric and whitespace-padded FolderResultCode strings because its whitelist uses permissive Enum.TryParse semantics.

status: done 2026-10-23
origin: spec-deferred ad076c3a4bd1
source_spec: `spec-archive-gateway-canonical-mapping.md`
severity: medium
archived: 2026-11-24

### DW-315: Rejection conversion assumes DomainServiceWireResult contains exactly one event and throws when a rejected result contains zero or multiple events.

status: done 2026-10-23
origin: spec-deferred 3d92cf7432ed
source_spec: `spec-archive-gateway-canonical-mapping.md`
severity: medium
archived: 2026-11-24

### DW-316: The Hexalith.Folders.IntegrationTests project has no unfiltered CI lane, so most of its classes -- including this story's gateway-boundary suite and the pre-existing ArchiveFolderProcessWiringTests --

status: done 2026-11-23
origin: spec-deferred 0135b9f76686
source_spec: `spec-archive-gateway-canonical-mapping.md`
severity: medium
archived: 2026-11-24

### DW-317: Roughly twenty result codes now reach a different caller-visible REST status through ToArchiveGatewayProblem, and no test drives the REST leg for any of them.
origin: spec-deferred 7434a398b12a
location: src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs:3909
source_spec: `spec-archive-gateway-canonical-mapping.md`
severity: medium
reason: FolderCanonicalErrorMapper emits categories that SafeGatewayReasonCode does not whitelist (state_transition_invalid, validation_error, not_found, policy_denied, already_archived, authentication_failure, repository_conflict), so those rejections fall through to the status-only default arm; StateTransitionInvalid reaches 422 at the gateway exception but still renders 403 denied_safe at REST. This story's acceptance criteria and I/O matrix are all stated at the gateway exception boundary, so cross-surface REST coverage is outside its scope. The four codes existing suites actually drive are unchanged end-to-end (IntegrationTests 667/667 green).
status: open
decision: 2026-09-06 Align REST canonically — Wire the canonical mapping into the REST leg, update OpenAPI and generated consumers, and add the missing cross-surface matrix.
decision: 2026-09-06 Align REST canonically — Wire the canonical mapping into the REST leg, update OpenAPI and generated consumers, and add the missing cross-surface matrix.

### DW-318: The parity double's rejection reason code matches neither spelling the real EventStore gateway produces, so its "production fidelity" claim is unverified against the actual gateway hop.

status: done 2026-09-02
origin: spec-deferred 7cb3e93d48f6
source_spec: `spec-archive-gateway-canonical-mapping.md`
archived: 2026-09-18

### DW-319: FolderCanonicalErrorMapper.CategoryFor and StatusFor have no production caller, so the table this story adopts as canonical is documentation rather than the mapping that runs.
origin: spec-deferred bc225eef2edc
location: src/Hexalith.Folders.Server/FolderCanonicalErrorMapper.cs:9
source_spec: `spec-archive-gateway-canonical-mapping.md`
severity: medium
reason: grep over src/ finds exactly one call into the mapper -- FoldersDomainServiceEndpoints.cs:5733 calls ClientActionFor. CategoryFor and StatusFor are called only by their own unit test and, after this change, by the parity double. FoldersDomainServiceEndpoints never references FolderResultCode; its caller-visible surface is keyed on SafeGatewayReasonCode instead. Wiring the mapper into the endpoint path would change caller-visible canonical error vocabulary, which this story's Never list forbids.
status: done 2026-12-04
resolution: `FolderProblemDetailsFactory` uses `ForDomain`, which calls `StatusFor`, and `FolderDomainProcessor` calls `CategoryFor` on live outcomes. The original test-only mapping premise no longer holds. DW-317 still tracks REST alignment.
decision: 2026-09-02 Relocate test mapping — Move CategoryFor and StatusFor to explicit parity or test support while retaining ClientActionFor as the only production mapping.

### DW-320: Follow-up review still recommended for dw-archive-gateway-canonical-mapping after the damping cap was spent

status: done 2026-11-24
origin: review-budget-followup
source_spec: `spec-archive-gateway-canonical-mapping.md`
severity: low
archived: 2026-11-30

### DW-321: Corpus loading (`RepositoryRoot()` + parse of `tests/fixtures/audit-leakage-corpus.json`) is copy-pasted across at least nine test classes instead of one shared labelled reader.

status: done 2026-11-23
origin: spec-deferred a56b1f5a32a1
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: medium
archived: 2026-11-24

### DW-322: The archive surface map uses an invented channel vocabulary that never meets the declared channel inventory, so archive-path channel coverage cannot be measured by any gate.

status: done 2026-11-24
origin: spec-deferred 20ac1ac18ee0
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: medium
archived: 2026-11-30

### DW-323: The per-sample `forbidden_output_surfaces` scoping in the corpus is ignored; every sentinel is asserted against every surface, encoding a stricter contract than the fixture's own policy.

status: done 2026-11-23
origin: spec-deferred 7c040f72a129
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: low
archived: 2026-11-24

### DW-324: `AcceptedArchiveEventShouldCarryOnlyMetadataEvidence` hand-joins 8 of the 10 `FolderArchived` members, so a newly added property escapes that assertion silently.

status: done 2026-10-23
origin: spec-deferred dde60fc80c0f
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: low
archived: 2026-11-24

### DW-325: A trailing bare LF defeats every canonical-identifier gate in the repository, because .NET's `$` matches before a final newline unless `RegexOptions.Multiline` is set.

status: done 2026-10-23
origin: spec-deferred 97e78371a3e9
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: high
archived: 2026-11-24

### DW-326: Sibling corpus sweeps still assert leakage with value-printing `ShouldNotContain`, the exact idiom these two files ban, and they are the sites that drive sentinels through production.

status: done 2026-11-23
origin: spec-deferred 3be07b46afe5
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: medium
archived: 2026-11-24

### DW-327: Two semantically incompatible leakage detectors now exist in the repository, and nothing pins which one is authoritative.

status: done 2026-11-23
origin: spec-deferred 45155f26ae3f
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: medium
archived: 2026-11-24

### DW-328: The accepted-archive-surface sweep is structurally incapable of failing; its 18 corpus rows scan constant payloads that no sentinel can ever reach.

status: done 2026-11-24
origin: spec-deferred c062d48a285d
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: medium
archived: 2026-11-30

### DW-329: The entire `tests/Hexalith.Folders.Server.Tests` project runs in no CI gate lane, so this story's rejection-event regression trap gates nothing in CI.
origin: spec-deferred da328fd3ef5d
location: tests/tools/run-baseline-ci-gates.ps1 and tests/Hexalith.Folders.Server.Tests
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: high
reason: Verified: the project appears in no `$unitTestProjects` list across `tests/tools/*.ps1` and in no `.github/workflows/*.yml`; its only cross-project references are the `ScaffoldContractTests` assertions that it exists. 644 tests -- including the sibling corpus sweeps in `AuditEndpointsSentinelTests`, `WorkspaceStatusEndpointTests` and `MemoriesFolderSearchSourceTests` -- therefore gate nothing. Demonstrated: the mandated `SafeIdentifierRegex` widening turns 13 rows red locally while CI stays green. Pre-existing and far wider than this story, which merely inherited the project as its home (`ScaffoldContractTests` forbids the alternative). Attempted in this pass and reverted: enrolment needs a four-file lockstep -- `run-baseline-ci-gates.ps1`, `BaselineCiWorkflowConformanceTests._baselineUnitProjects`, `docs/operations/baseline-ci-gates.md` and the generated `_bmad-output/gates/baseline-ci/latest.json` (pinned by `BaselineGateReportShouldStayMetadataOnlyWhenPresent`) -- and an honest rege
status: done 2026-12-04
resolution: The configured `after-unit-tests` action runs the complete `Hexalith.Folders.Server.Tests` project, including its rejection and leakage regressions.

### DW-330: The blocking baseline CI lane is red on `main` today: `dotnet format whitespace --verify-no-changes` fails with 13 errors on one untouched production file.
origin: spec-deferred ce17c1f3fb7c
location: src/Hexalith.Folders/Providers/Abstractions/ProviderOperationSourceResolutionResult.cs:22
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: high
reason: Reproduced on a clean tree at this story's baseline: `dotnet format whitespace Hexalith.Folders.slnx --verify-no-changes --no-restore --include ./src/ ./tests/ ./samples/` reports 13 `error WHITESPACE: Fix whitespace formatting. Insert '\s\s\s\s'` on src/Hexalith.Folders/Providers/Abstractions/ProviderOperationSourceResolutionResult.cs (lines 22-25 among others), a collection-expression indentation shape. The file is unmodified by this story and last changed by commit be36435 (2026-08-26, on main). The `format` gate runs before `unit-tests` and exits on failure, so every unit lane behind it is unreachable. Out of scope here: the fix edits a production source file, which this story's AC8 forbids.
status: done 2026-12-04
resolution: `5245ed9f` corrected the cited collection-expression indentation. The December 1 batch recorded a passing `dotnet format whitespace` verification on `Hexalith.Folders.CI.slnx`.

### DW-331: Two of the three rejection events emitted by `/process` have zero test coverage anywhere, and the argument mapping that feeds all three is untested.

status: done 2026-10-23
origin: spec-deferred 13fa8eedbbe5
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: medium
archived: 2026-11-24

### DW-332: The leakage detector and its fixture readers are now duplicated verbatim across the story's two test files, so a hardening applied to one copy silently does not apply to the other.

status: done 2026-11-23
origin: spec-deferred bf02dc3614f3
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: medium
archived: 2026-11-24

### DW-333: Follow-up review still recommended for dw-archive-leakage-regression-coverage after the damping cap was spent

status: done 2026-11-27
origin: review-budget-followup
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: low
archived: 2026-11-30

### DW-334: Make opted-in Aspire/Dapr behavioral probes fail closed and observe subscriber receipt instead of passing with skipped endpoint checks.

status: done 2026-11-27
origin: migrated from legacy ledger ("Deferred from: code review of 3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)"), 2026-09-01
archived: 2026-11-30

### DW-335: Add the opted-in AppHost runtime suite to a regular automated DCP-capable CI lane.

origin: migrated from legacy ledger ("Deferred from: code review of 3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)"), 2026-09-01
location: .github/workflows/ci.yml:40-43; .github/workflows/release-packages.yml:136-148
reason: The existing baseline and release workflows build the topology but do not set `HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION` or execute `Hexalith.Folders.AppHost.Tests`, so later startup regressions are not continuously gated. Add the opted-in suite to a regular automated DCP-capable CI lane.
status: open

### DW-336: Pre-existing Forgejo provider syntax errors block the normal Client.Tests project build.

status: done 2026-09-06
origin: spec-deferred 14115ac2c839
source_spec: `spec-generated-client-conformance.md`
archived: 2026-09-18

### DW-337: Non-available lifecycle read-model statuses can return a future observation time without compatibility validation.

status: done 2026-11-24
origin: spec-deferred 16522b0d63aa
source_spec: `spec-lifecycle-result-normalization.md`
severity: medium
archived: 2026-11-30

### DW-338: Sibling query handlers still duplicate the unavailable-freshness idiom and the authorization-outcome string constants that this spec normalized for the lifecycle handler.

status: done 2026-11-24
origin: spec-deferred d6a12601aedf
source_spec: `spec-lifecycle-result-normalization.md`
severity: medium
archived: 2026-11-30

### DW-339: Follow-up review still recommended for dw-lifecycle-result-normalization after the damping cap was spent

status: done 2026-11-27
origin: review-budget-followup
source_spec: `spec-lifecycle-result-normalization.md`
severity: low
archived: 2026-11-30

### DW-340: Four local lifecycle-area query fixtures still synthesize allowed claim evidence from nullable authority values.

status: done 2026-11-23
origin: spec-deferred f11951ef4e1b
source_spec: `spec-lifecycle-test-hygiene.md`
severity: medium
archived: 2026-11-24

### DW-341: Project-level dotnet test is incompatible with the pinned Microsoft.Testing.Platform invocation on .NET 10.

status: done 2026-11-23
origin: spec-deferred a2da41ed4f8d
source_spec: `spec-lifecycle-test-hygiene.md`
severity: medium
archived: 2026-11-24

### DW-342: The unchanged Forgejo provider source blocks a clean rebuild of the core test assembly.

status: done 2026-09-06
origin: spec-deferred 3f2fb6265e4e
source_spec: `spec-lifecycle-test-hygiene.md`
archived: 2026-09-18

### DW-343: Three pre-existing GitHub provider tests fail in the broad core direct-runner lane.
origin: spec-deferred 88457e107f6a
location: tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubProviderTests.cs
source_spec: `spec-lifecycle-test-hygiene.md`
severity: medium
reason: The 1,658-test partial core run failed FreshRepositoryCreationCarryingPriorEvidenceStillExecutesInsteadOfReplaying, ReplaysEquivalentRepositoryCreationWithoutProviderAccess, and ReplaysEquivalentRepositoryBindingWithoutProviderAccess; the lifecycle namespace remained green.
status: done 2026-12-04
resolution: The GitHub equivalent create and bind fixtures now supply canonical repository identity, and the fresh-with-prior fixture asserts rejection before provider access. The previous full Core rerun passed these cases.

### DW-344: The `Hexalith.Folders.Server.Tests` assembly is executed by no CI workflow and no gate script.
origin: spec-deferred 993cd4b24598
location: tests/tools/run-baseline-ci-gates.ps1 and .github/workflows/ci.yml
source_spec: `spec-lifecycle-test-hygiene.md`
severity: medium
reason: `Hexalith.Folders.Server.Tests` appears only in `Hexalith.Folders.slnx`; it is matched by no file under `.github/workflows/` and by no script under `tests/tools/`. The solution build compiles it, but its 645 tests -- including the lifecycle endpoint test this bundle repaired -- never execute in an automated lane. The lifecycle-status route itself remains covered by the integration contract-parity lane.
status: done 2026-12-04
resolution: The configured `after-unit-tests` action delegates the complete Server assembly to `tests/tools/run_complete_project_tests.py`.

### DW-345: The `BuildApp` helper leaks its built `WebApplication` if endpoint mapping throws before the value is returned.

status: done 2026-11-24
origin: spec-deferred a5d9369ad96d
source_spec: `spec-lifecycle-test-hygiene.md`
severity: low
archived: 2026-11-30

### DW-346: Align project-context default submodule init list with the eight-root inventory (add PolymorphicSerializations).

status: done 2026-11-24
origin: migrated from legacy ledger (""), 2026-09-05
source_spec: `spec-update-submodules-and-hexalith-package-versions.md`
archived: 2026-11-30

### DW-347: Reconcile EventStore nested FrontComposer/Memories gitlink objects with independently selected root gitlinks when EventStore advances.

status: done 2026-09-05
origin: migrated from legacy ledger (""), 2026-09-05
source_spec: `spec-update-submodules-and-hexalith-package-versions.md`
archived: 2026-09-18

### DW-348: Restore Debug build of EventStore AggregateActor (`InspectPublicationRecoverySaveFailureAsync` missing on current EventStore tip).

status: done 2026-09-05
origin: migrated from legacy ledger (""), 2026-09-05
source_spec: `spec-update-submodules-and-hexalith-package-versions.md`
archived: 2026-09-18

### DW-349: Epic 3 context regen dropped prior rate-limit, idempotency-tier, and Contract Spine detail

status: done 2026-11-24
origin: bmad-build review of Story 3.11 live-evidence path C waiver, 2026-09-06
source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-3-11-live-github-evidence-operator-action.md`
archived: 2026-11-30

### DW-350: ForgejoProvider has an extra closing brace that blocks Release rebuild of Hexalith.Folders

status: done 2026-09-06
origin: bmad-build review of Story 3.11 live-evidence path C waiver, 2026-09-06
source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-3-11-live-github-evidence-operator-action.md`
archived: 2026-09-18

- source_spec: `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-11-github-file-mutation-commit-status-and-failure-behavior-plan.md`
  summary: Three IForgejoApiClient test doubles needed no-op DisposeAsync so Hexalith.Folders.Tests could compile after IForgejoApiClient became IAsyncDisposable.
  evidence: Pre-existing on baseline; this story added ValueTask DisposeAsync() => ValueTask.CompletedTask on ForgejoDependencyGuardTests, ForgejoProviderReadinessValidationServiceTests, and ForgejoProviderTests doubles. No Forgejo execution path changed.
  status: done 2026-12-04
  resolution: All three named test doubles implement `DisposeAsync`. The prior full Core build and runnable tests passed.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-11-github-file-mutation-commit-status-and-failure-behavior-plan.md`
  summary: Create/bind Success equivalent-replay fixtures still omit PriorCanonicalRepositoryId, so ReplaysEquivalentRepositoryCreationWithoutProviderAccess and ReplaysEquivalentRepositoryBindingWithoutProviderAccess fail github_replay_evidence_malformed before ReplayOrReject.
  evidence: Admission() in GitHubProviderTests.cs never sets PriorCanonicalRepositoryId; IsReplayEvidenceWellFormed Success requires SafeCanonicalRepositoryId. Pre-existing; this story did not change that fixture. FreshRepositoryCreationCarryingPriorEvidenceStillExecutesInsteadOfReplaying also fails github_mutation_intent_malformed because Fresh cannot carry prior fields.
  status: done 2026-12-04
  resolution: Covered by DW-343. The equivalent create/bind fixtures supply the canonical repository ID, and the fresh-with-prior case now expects denial before provider access.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-11-github-file-mutation-commit-status-and-failure-behavior-plan.md`
  summary: DW-298 uppercase Git SHA operation tests that called CommitSha.ToUpperInvariant() and asserted no ref movement are still missing from this tree.
  evidence: ExplicitCommitRejectsMalformedCreatedCommitBeforeRefMovement(uppercase-sha) and MutationStatusRejectsEqualOrNonCanonicalExpectedShasWithoutObservation are absent. This story covers ToUpperInvariant vacuity via fingerprint rejection and constant-difference tests only.
  status: done 2026-11-24
  resolution: The GitHub client accepts only lowercase object ids, as the Story 3.11 acceptance criteria require. Uppercase request SHAs, including the target expected head, fail validation before any GitHub request, and an uppercase created-commit SHA is never recorded or used for a ref update. `OctokitGitHubApiClientTests` restores the uppercase status and commit rows.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-11-github-file-mutation-commit-status-and-failure-behavior-plan.md`
  summary: Octokit may wrap SerializationException as InnerException, which IsMalformedJsonException would miss.
  evidence: Unverified (maybe-false, would be medium). Settle by inspecting Octokit 14.0.0 SimpleJson throw sites; if the thrown exception is never a direct SerializationException, status mapping would report UnexpectedTransportFailure instead of MalformedResponse.
  status: done 2026-11-24
  resolution: Settled as false. Against the pinned Octokit, a malformed body raises `SerializationException` directly. The binding validation read and the existing-repository reconciliation read both report `MalformedResponse` in `OctokitGitHubApiClientTests`, which send the body through the real deserializer. The operation-status read parses with System.Text.Json instead and has its own malformed-body test.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence.md`
  summary: EventStore DomainService adapter seam and Folders trusted IIdempotencyIntentAdapter registrations for every mutation command type.
  evidence: Split from Story 12.6 this session. Adapters must run in the EventStore command host, not Folders.Server DI; DomainService does not expose the interface; sending IdempotencyKey without them fail-closes mutations with 503.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence.md`
  summary: Split SubmitCommandRequest MessageId from the opaque IdempotencyKey (ULID execution identity plus key field).
  evidence: Split from Story 12.6 this session. Changing MessageId without admission drops EventStore duplicate detection; populating IdempotencyKey without adapters 503s every keyed mutation.
  status: done 2026-12-04
  resolution: The live submission path generates its own canonical execution message ID and carries the caller idempotency key separately. DW-354 records the independent identity regression.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence.md`
  summary: Produce ProviderIdempotencyAdmission from durable EventStore decisions and stop defaulting Fresh (DW-295/DW-296).
  evidence: Split from Story 12.6 this session. GitHub/Forgejo already enforce a carried-in admission; production callers cannot stop hard-coding Fresh until EventStore actually admits Folders commands.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence.md`
  summary: Reorder mutation services so readiness, path policy, provider, and Git work run only after durable admission.
  evidence: Split from Story 12.6 this session. Ordering is meaningless until EventStore admission is on the Folders submit path.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence.md`
  summary: Generated OQ8 mutation/read matrix with TimeProvider expiry bounds, concurrency, restart, and persisted tombstone assertions.
  evidence: Split from Story 12.6 this session. In-memory folder ledgers and missing adapters cannot close OQ8; Story 12.1 remains the durable-repository prerequisite.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence.md`
  summary: Unrelated dirty tree mixed into the Story 12.6 review diff, including `.bmad-loop/policy.toml` flipping `scm.isolation` from `worktree` to `none`.
  evidence: Working tree also rewrites `epic-3-context.md` and adds untracked `bmad-build-auto-result-3-13-forgejo-file-mutation-commit-status-and-failure-behavior-2.md`. Isolation `none` would make later loop runs mutate the checked-out branch. None of this implements expired-key mapping.

### DW-351: `SafeProblem` still titles every non-expired HTTP 409 as "Idempotency conflict.", including lock, duplicate-binding, repository-conflict, and reconciliation outcomes.

status: done 2026-11-24
origin: attended bmad-build deferred work
source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence.md`
archived: 2026-11-30

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence.md`
  summary: Expand `docs/contract/idempotency-and-parity-rules.md` from its stale mutation subset to the complete generated inventory, including `UpdateFolderAclEntry`, `ConfigureProviderBinding`, and `ConfigureBranchRefPolicy`.
  evidence: This slice appended `idempotency_key_expired` only onto existing inventory rows. The story subtask to rewrite the table remains open; frozen split left full inventory expansion out of this mapping work.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence.md`
  summary: Add a generator fail-closed rule when a mutation omits expired-key categories or matrix evidence, and update `tests/fixtures/previous-spine.yaml` with the live spine.
  evidence: Remaining Story 12.6 contract-completeness tasks. Frozen split deferred completeness gates and the durable OQ8 matrix; `parity-contract.yaml` already lists the new category from the oracle generator.

## Deferred from: code review of 11-2-land-platform-prerequisite-apis-in-shared-modules.md (2026-09-06)

- “Python YAML/schema assertions” have no schema or script in the File List. Maybe-false (would be medium). Settle from the 2026-07-14 Task 1 command/script; if none existed, `verification_runs` overclaims.
  status: done 2026-12-04
  resolution: Qualified the unreproducible historical schema claim and recorded the exact-revision replay in [the dated addendum](../implementation-artifacts/evidence/story-11-2-task-1-manifest-replay-2026-12-04.md). It checks verified-row shape and resolves all listed type paths against the recorded Git pins, covering 13 rows and 30 paths in the July commit and 13 rows and 31 paths in the review commit. The frozen Story 11.2 definition is unchanged.

- source_spec: none
  summary: Remaining contract-completeness leftovers from the Story 12.6 expired-key mapping slice, including the full mutation inventory in docs/contract/idempotency-and-parity-rules.md, generator fail-closed / previous-spine.yaml, and the SafeProblem HTTP 409 title.
  evidence: Split from Story 12.6 this session so this spec covers only durable EventStore admission on the Folders mutation submit path. These leftovers can merge without touching admission.

- source_spec: none
  summary: Generated OQ8 production evidence matrix with TimeProvider expiry bounds, concurrency, restart, and persisted tombstone assertions.
  evidence: Split from Story 12.6 this session. Independently reviewable, but Story 12.1 still blocks closing OQ8; keeping it in this spec would couple admission wiring to a blocked proof gate.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-6-wire-durable-eventstore-admission.md`
  summary: RepositoryProvisioningProcessManager has no production HandleAsync caller, so worker admission still cannot be populated from EventStore Execute.
  evidence: Pre-existing; this slice removed the Fresh fallback and fail-closes on null/non-Execute admission, but Folders.Workers still only registers the manager.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-6-wire-durable-eventstore-admission.md`
  summary: Admitted mutation services still run readiness/path/Git then AppendIfFingerprintAbsent, so a residual in-memory fingerprint can disagree after EventStore Execute.
  evidence: TryGetIdempotencyFingerprint was removed; append-time fingerprint remains as a pre-existing dual check. EventStore Replay is what skips a second /process.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-6-wire-durable-eventstore-admission.md`
  summary: OrganizationAclTenantGate still uses TryGetIdempotencyFingerprint.
  evidence: Organization ACL is not one of the 13 admitted Folders command types in this slice.
  status: done 2026-12-01
  resolution: Removed the pre-append TryGetIdempotencyFingerprint short-circuit from OrganizationAclTenantGate while retaining atomic AppendIfFingerprintAbsent enforcement and verified zero pre-append lookups across accepted, replay, conflict, and append-race paths (commit 9b8bc964; review tightening a908b8c4).

- source_spec: `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-13-forgejo-file-mutation-commit-status-and-failure-behavior-plan.md`
  summary: Story 12.6 EventStore intent adapters omit credential-reference scope from their canonical fingerprints.
  evidence: Commands that differ only by credential reference can receive the same durable admission identity even though they authorize different provider access; this code belongs to the separate Story 12.6 admission work.
  status: done 2026-12-01
  resolution: Wired server-derived credentialScope via FoldersCanonicalIntentBuilder.ReadCredentialScope across PrepareWorkspace, MutateFiles (legacy single, legacy items[], and decorated changes[] batches), CommitWorkspace, and ConfigureBranchRefPolicy, declared credential scope in FoldersCommandCatalog, rejected unmapped/case-variant caller-supplied credentialScopeClass, and updated canonical intent fixtures and adapter suites (commits 09cf15c8, a908b8c4). Dynamic binding-resolved credential-reference rotation remains tracked separately below.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-13-forgejo-file-mutation-commit-status-and-failure-behavior-plan.md`
  summary: Story 12.6's EventStore host duplicates admission bootstrap composition instead of consuming one shared registration source.
  evidence: The copied registration paths can drift as adapter construction changes; the host and admission composition were introduced by Story 12.6 and are outside the Forgejo transport intent.
  status: done 2026-12-04
  resolution: The EventStore host calls `AddFoldersIdempotencyIntentAdapters`, and that registration and the Server declaration source consume the same `FoldersCatalogAdapterSource` (`05247925`).

### DW-354: Story 12.6 message-ID tests do not prove a new execution identity is generated for every submission independently of the idempotency key.

status: done 2026-11-24
origin: attended bmad-build deferred work
source_spec: `_bmad-output/initiative-folders/tickets/epic-provider-readiness-and-repository-binding/tickets/story-3-13-forgejo-file-mutation-commit-status-and-failure-behavior-plan.md`
archived: 2026-11-30

### DW-352: Folder-scoped archive/commit apply updates every loaded folder-index key without the ListFolderAsync tenant/folder identity filter.

status: done 2026-11-24
origin: attended bmad-build deferred work
source_spec: `_bmad-output/initiative-folders/tickets/epic-authorized-metadata-search-and-index-lifecycle/tickets/story-10-7-eventstore-backed-search-bridge-and-deployed-server-registra-plan.md`
archived: 2026-11-30

- source_spec: `_bmad-output/initiative-folders/tickets/epic-authorized-metadata-search-and-index-lifecycle/tickets/story-10-7-eventstore-backed-search-bridge-and-deployed-server-registra-plan.md`
  summary: Tombstoned and removed file-version keys remain in the folder index, so ListFolderAsync keeps doing N+1 loads over a monotonically growing key set.
  evidence: Pre-existing AddToFolderIndexAsync-only index; remove/archive never prune keys. Not introduced by Server read registration.
  status: done 2026-12-01
  resolution: Separated active `EntryKeys`, non-evicting `PendingRemovalEntryKeys` (for retryable hard-delete failures), and a deduplicated, recency-ordered `TombstonedEntryKeys` window (`MaxRetainedTombstoneKeys = 64`) in `EventStoreSemanticIndexingBridgeStore`, pruning removed/archived/legacy tombstoned keys out of `EntryKeys` while preserving bounded `Tombstoned` visibility for `FolderIndexingStatusQueryHandler` and authoritative point-gets for `ContextSearchQueryHandler`. Implementation: 9c737e4200e1a3d74874c9347e595fff9304d9e0; review follow-up: ebf61e7448285ba2ec508d83ea866207cdc4996f.

### DW-353: SemanticIndexingBridgeProjection.Project throws InvalidOperationException embedding the raw read-model key.

status: done 2026-11-24
origin: attended bmad-build deferred work
source_spec: `_bmad-output/initiative-folders/tickets/epic-authorized-metadata-search-and-index-lifecycle/tickets/story-10-7-eventstore-backed-search-bridge-and-deployed-server-registra-plan.md`
archived: 2026-11-30

### DW-355: A deserialized SemanticIndexingBridgeFolderIndex with null EntryKeys would NullReferenceException in ListFolderAsync and folder-scoped apply.

status: done 2026-11-24
origin: attended bmad-build deferred work
source_spec: `_bmad-output/initiative-folders/tickets/epic-authorized-metadata-search-and-index-lifecycle/tickets/story-10-7-eventstore-backed-search-bridge-and-deployed-server-registra-plan.md`
archived: 2026-11-30

- source_spec: `_bmad-output/initiative-folders/tickets/epic-authorized-metadata-search-and-index-lifecycle/tickets/story-10-8-real-produce-index-authorize-hydrate-redact-search-round-tri-plan.md`
  summary: DW-281 still describes GetFolderIndexingStatus as rest/sdk/mcp-only with no CLI subcommand after OpenAPI cli parity and the indexing-status command landed.
  evidence: Ledger text is stale relative to hexalith.folders.v1.yaml transportParity and ContextCommand indexing-status; runtime behavior is updated.
  status: done 2026-11-24
  resolution: DW-281 carries a 2026-11-24 amendment. It records that both spines and the CLI now cover indexing status and narrows the open defect to the hard-coded adapter list in the parity-oracle generator.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-authorized-metadata-search-and-index-lifecycle/tickets/story-10-8-real-produce-index-authorize-hydrate-redact-search-round-tri-plan.md`
  summary: Context search still returns one item per duplicate source hit for the same file-version identity.
  evidence: Pre-existing handler loop; this story only changed Indexed-only IsVisible and the post-auth IsAvailable gate. DuplicateSourceHitsForOneIdentityShouldNotDiscloseRawCandidateCounts asserts no raw counts, not a single item.
  status: done 2026-11-24
  resolution: Within a page, the context-search handler returns one item per file version. The first row that passes trimming and hydration supplies the score. Later rows for that version advance the source offset without adding an item and count toward a full page, so later rows stay reachable. A rejected version is hydrated once. The cursor is a raw source offset, so a later page can repeat a version. `ContextSearchQueryHandlerTests` and `ContextSearchFacadeWiringTests` pin the behavior.

### DW-356: CLI RequiredId options accept whitespace identifiers and forward them to the SDK.

status: done 2026-11-24
origin: attended bmad-build deferred work
source_spec: `_bmad-output/initiative-folders/tickets/epic-authorized-metadata-search-and-index-lifecycle/tickets/story-10-8-real-produce-index-authorize-hydrate-redact-search-round-tri-plan.md`
archived: 2026-11-30

- source_spec: `_bmad-output/initiative-folders/tickets/epic-authorized-metadata-search-and-index-lifecycle/tickets/story-10-8-real-produce-index-authorize-hydrate-redact-search-round-tri-plan.md`
  summary: Live file-remove and folder-archive pruning is not proven by a public mutation round trip.
  evidence: Task 0 still blocks EventStore accepted-event emission, ACL population, and DCP. Hermetic tests drop Tombstoned and simulate archive with an empty source.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-authorized-metadata-search-and-index-lifecycle/tickets/story-10-8-real-produce-index-authorize-hydrate-redact-search-round-tri-plan.md`
  summary: Epic 11 context rewrite, untracked spec-11-3, and Builds/FrontComposer gitlink moves are in the same working tree as Story 10.8.
  evidence: Concurrent workspace dirt; not required by the 10.8 frozen intent and not listed in the 10.8 File List.

## Deferred from: code review of spec-11-3-apply-wire-preserving-repository-hygiene.md (2026-09-08)

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-3-apply-wire-preserving-repository-hygiene-plan.md`
  summary: Pre-existing dirty Builds gitlink moves EventStore 3.102.0 to 3.103.0 with no PR package-mode compile of Hexalith.Folders.EventStore.
  evidence: Working-tree gitlink 071ef99→35c3d1e predates Story 11.3; tests/ never read HexalithEventStoreVersion; PR baseline package-mode builds only UI.Tests. Settle by a package-mode restore+build of Hexalith.Folders.EventStore against the new pin, or by committing the gitlink on its own story.

## Deferred from: code review of spec-10-8-real-produce-index-authorize-hydrate-redact-search-round-trip.md (2026-09-08)

- Duplicate source hits still emit one search item per Memories row (`ContextSearchQueryHandler.cs:212`). Pre-existing handler loop; this story only changed Indexed-only `IsVisible` and the post-auth `IsAvailable` gate. The new duplicate test asserts no raw counts, not a single item.
  status: done 2026-11-24
  resolution: Within a page, the context-search handler returns one item per file version. The first row that passes trimming and hydration supplies the score. Later rows for that version advance the source offset without adding an item and count toward a full page, so later rows stay reachable. A rejected version is hydrated once. The cursor is a raw source offset, so a later page can repeat a version. `ContextSearchQueryHandlerTests` and `ContextSearchFacadeWiringTests` pin the behavior.
- CLI reference still omits `context index-search` (`docs/sdk/cli-reference.md` context table). Pre-existing Story 10.5 gap; this slice documented `context indexing-status` and added an index-search parse test without adding the index-search row.
  status: done 2026-11-24
  resolution: The CLI reference lists `context index-search` with `SearchFolderIndexedFiles`. `CliReferenceDocumentationTests` compares the documented rows with the leaf commands that `CliApplication` builds, so a missing or extra row fails.
- DW-281 still describes GetFolderIndexingStatus as rest/sdk/mcp-only with no CLI subcommand. Pre-existing ledger row; runtime OpenAPI `cli` parity and the indexing-status command already landed.
  status: done 2026-11-24
  resolution: DW-281 carries a 2026-11-24 amendment. It records that both spines and the CLI now cover indexing status and narrows the open defect to the hard-coded adapter list in the parity-oracle generator.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-11-4-consolidate-server-transport-envelope-and-route-helper-duplication.md`
  summary: Consolidate `/process` canonical-identifier copies in FolderDomainProcessor and FoldersDomainServiceRequestHandler.
  evidence: Split from Story 11.4 to keep the spec under the token budget. Those copies use the same 128-char segment grammar as the REST endpoints but are not Server endpoint files; the story AC targets endpoint-file helpers.
  status: done 2026-11-24
  resolution: `FolderCanonicalSegmentIdentifier.IsLowercaseSegment` now holds the strict lowercase 128-character grammar. `FolderDomainProcessor` and `FoldersDomainServiceRequestHandler` call it instead of their own regex copies, and `IsValid` builds on it. The `/process` boundary keeps its stricter rule without the opaque-identifier allowance. `FolderCanonicalIdentifierTests` pins the difference.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-11-4-consolidate-server-transport-envelope-and-route-helper-duplication.md`
  summary: Extract shared Server request/response JsonSerializerOptions.
  evidence: Split from Story 11.4 to keep the spec under the token budget. The four endpoint files already use identical Web defaults; this is not in the story AC and is independently shippable.
  status: done 2026-11-24
  resolution: `FoldersServerJsonOptions.Response` replaces the identical response options in the Audit, Domain, OpsConsole and provider-readiness endpoint files. Request options stay with their endpoint groups because their strictness differs: only the Domain endpoints reject duplicate properties and normalize JSON elements. `FoldersServerJsonOptionsTests` pins the shared settings.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-11-4-consolidate-server-transport-envelope-and-route-helper-duplication.md`
  summary: Unverified medium — gateway 403 plus commit_failed or provider_failure_known may now echo those codes instead of denied_safe.
  evidence: maybe-false. ToArchiveGatewayProblem now treats any allowlisted reason whose StatusFor equals the gateway status as a table hit; StatusFor defaults to 403. The 422 arms are unchanged. Settle by showing a live gateway 403 with those reasons, or by proving the gateway never emits that pairing.
  status: resolved 2026-10-23
  resolution: Verified by the Story 11.4 code review (2026-10-23) and fixed. `ToArchiveGatewayProblem` now matches only explicit `FolderCanonicalErrorMapper.TryGetStatus` rows. `folder_acl_denied` → 403 is an explicit row, and `StatusFor` values are unchanged. A gateway 403 carrying `commit_failed` / `provider_failure_known` collapses to `denied_safe` again. `ArchiveFolderEndpointShouldSurfaceKnownFinalOutcomesOnlyAtTheirOwnStatus` pins the 422 and 403 rows.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-10-9-authorized-body-content-materialization-c9-gated.md`
  summary: Story 11.4 spec status, sprint-status, and the in-progress-only task disagree (`done` vs `review`).
  evidence: Concurrent 11.4 bookkeeping in the same baseline window as 10.9; not required by the 10.9 frozen intent.
  status: done 2026-12-04
  resolution: The Story 11.4 spec and sprint-status now both say done, and the earlier transition task is checked off as historical work.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-10-9-authorized-body-content-materialization-c9-gated.md`
  summary: FolderCanonicalErrorMapper.ForDomain is unused on live ToHttpResult and ToArchiveGatewayProblem paths.
  evidence: 11.4 extract leftover; production still passes raw status/category/code into FolderProblemDetailsFactory.
  status: done 2026-12-04
  resolution: Live domain Problem Details responses use `ForDomain`. The archive Gateway response path uses the same canonical table through `TryGetStatus` while retaining its safe fallback.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-10-9-authorized-body-content-materialization-c9-gated.md`
  summary: Gateway 403 plus commit_failed or provider_failure_known now echoes those codes instead of denied_safe.
  evidence: ToArchiveGatewayProblem matches StatusFor (default 403) before the 422 arms. CLI maps Tenant_access_denied to exit 66 and Commit_failed to 70. Caused by 11.4, not 10.9.
  status: resolved 2026-10-23
  resolution: Verified by the Story 11.4 code review (2026-10-23) and fixed. `ToArchiveGatewayProblem` now matches only explicit `FolderCanonicalErrorMapper.TryGetStatus` rows. `folder_acl_denied` → 403 is an explicit row, and `StatusFor` values are unchanged. A gateway 403 carrying `commit_failed` / `provider_failure_known` collapses to `denied_safe` again. `ArchiveFolderEndpointShouldSurfaceKnownFinalOutcomesOnlyAtTheirOwnStatus` pins the 422 and 403 rows.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-10-9-authorized-body-content-materialization-c9-gated.md`
  summary: FolderCanonicalIdentifierTests omit IsSafeDiagnosticId and SanitizeCorrelationId.
  evidence: 11.4 added the helpers; unit tests never call them except indirectly in a few OpsConsole HTTP cases.
  status: done 2026-11-25
  resolution: `FolderCanonicalIdentifierTests` now calls both `FolderCanonicalPathIdentifier` helpers directly. `IsSafeDiagnosticId` accepts non-sensitive path identifiers and rejects null, blank, malformed, over-long and secret-looking values. `SanitizeCorrelationId` echoes safe values. Null, blank, padded, malformed, header-injection, over-long and secret-looking values each get a fresh `correlation_{32 hex}` stand-in, and the stand-in itself is echoed unchanged.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-10-9-authorized-body-content-materialization-c9-gated.md`
  summary: ClientTenantIds and ClientPrincipalIds remain copy-pasted across Audit, Domain, Provider, and OpsConsole endpoint files.
  evidence: 11.4 consolidation left the identity-header maps as four independent implementations.
  status: done 2026-11-25
  resolution: `FolderClientIdentityValues.TenantIds` and `PrincipalIds` now build the client-controlled identity maps for the Audit, Domain, provider-readiness and OpsConsole endpoints, which no longer keep private copies. Source keys and header-only principal reads are unchanged. The all-values collectors stay separate: `Pd10V2CandidateCompatibilitySeam`, `HistoricalMutationAuthorization` and `WorkspaceOperationEvidence` record every supplied value under an indexed key and also read a `principalId` query value. `FolderClientIdentityValuesTests` pins the keys, the sources and the skipping of unsafe values.


## Deferred from: code review of spec-11-3-apply-wire-preserving-repository-hygiene.md (2026-09-12)

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-3-apply-wire-preserving-repository-hygiene-plan.md`
  summary: Doc/pin and doc/count literals have no derivation or lockstep guard, so the drift this story swept by hand will recur silently.
  evidence: `docs/sdk/mcp-reference.md:5` states `ModelContextProtocol 2.2.0` but no test asserts it; `ConsumerDocsConformanceTests.cs:417` pins only `docs/sdk/cli-reference.md:127`, not the same version at `:18`; nothing derives either literal from `references/Hexalith.Builds/Props/Directory.Packages.props`. The 63/23/28/8/4 E2E counts are now hardcoded in `docs/operations/e2e-ci-gates.md`, `tests/README.md`, and `tests/Hexalith.Folders.UI.E2E.Tests/README.md` with no gate. Owned by Story 11.16; frozen intent here forbids redesigning the gate.
  status: done 2026-12-01
  resolution: Updated drifted `ModelContextProtocol` (`2.4.0`), `System.CommandLine` (`3.0.0`), and non-accessibility E2E count (`41`) literals across `docs/sdk/mcp-reference.md`, `docs/sdk/cli-reference.md`, and `docs/operations/e2e-ci-gates.md`; added central-package and UI E2E source-derived lockstep conformance tests with fail-closed MSBuild/C# parsing and negative controls in `ConsumerDocsConformanceTests` (commits `d3e43205`, `aba6c975`).

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-3-apply-wire-preserving-repository-hygiene-plan.md`
  summary: No conformance guard stops untracked litter from re-accreting after this one-shot sweep.
  evidence: `.gitignore:434` already carried `*.lscache` and 22 files were tracked anyway, because ignore rules do not apply to already-tracked paths. The AC's `git ls-files '*.lscache' '_tmp*' '_bmad/*.bak'` check is manual and one-shot. `ScaffoldContractTests` is the existing repo-hygiene conformance home; a tracked-inventory assertion there is new gate work owned by Story 11.16.
  status: done 2026-12-01
  resolution: Added `TrackedRepositoryInventoryContainsNoForbiddenLitter` (`git ls-files -z` with isolated git env vars and timeout stream draining) and synthetic negative controls in `ScaffoldContractTests` guarding `*.lscache`, `_tmp*` segments, and `_bmad/**/*.bak` (commits `37da8675`, `aba6c975`).

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-3-apply-wire-preserving-repository-hygiene-plan.md`
  summary: `_bmad-output/project-context.md:99` still instructs agents to keep skipped E2E placeholders until Epic 6 story 6-2.
  evidence: That bullet now contradicts both READMEs this story rewrote, so agents reading project-context may re-add the placeholders just retired. Frozen Decisions explicitly keep that surface, and it is an agent-context file. Settle by sweeping the E2E bullet when Story 11.13 synchronizes planning/maintenance documents.
  status: done 2026-11-25
  resolution: The project-context bullet now describes the live, blocking E2E lane (`e2e-gates` and `accessibility-gates`), points to the E2E README and `docs/operations/e2e-ci-gates.md`, and forbids skipped placeholders as well as brittle CSS, text and sleep-based tests. It names no test counts, so it cannot drift with them. Story 6.2 is done.

- source_spec: none
  summary: Complete OQ2 by publishing and approving the canonical file-policy contract and cross-surface tests.
  evidence: Split from the OQ1-OQ4 request because file-policy vocabulary and allow/reject behavior are independently reviewable and shippable from the OQ1 lock-timing decision.
  status: done 2026-12-04
  resolution: The OQ2 policy spec is done and the planning manifest records OQ2 as an accepted terminal reference with approved, digest-bound evidence and cross-surface checks. Runtime deferrals are unchanged.

- source_spec: none
  summary: Complete OQ3 by publishing and approving the canonical authorization matrix and permission representation.
  evidence: Split from the OQ1-OQ4 request because the actor/access-state authorization denominator is independently reviewable and shippable from the OQ1 lock-timing decision.
  status: done 2026-12-04
  resolution: The completed OQ3 spec records publication and approval of the authorization matrix and the permission representation. This closes the design item only, not its dependent runtime authorization work.

- source_spec: none
  summary: Complete OQ4 by finishing and approving the provider compatibility catalog and GitHub/Forgejo live-drift evidence.
  evidence: Split from the OQ1-OQ4 request because provider profiles, readiness evidence, and C12 governance are independently reviewable and shippable from the OQ1 lock-timing decision.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-oq1-approve-lock-authorization-timing.md`
  summary: Define and prove the authoritative clock and skew policy for distributed C7 renewal, revocation, expiry, and stale boundaries.
  evidence: C7 fixes inclusive timestamp boundaries, but the clock-skew/time-source policy predates OQ1 as an explicit runtime deferral; the future renewal/revocation consumer must select and test the clock before NFR7/NFR21 executable evidence can close.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-oq1-approve-lock-authorization-timing.md`
  summary: Define tenant timing-override representation, activation, invalid-configuration fallback, supported lower bounds, and treatment of already-held locks.
  evidence: No tenant timing-override runtime exists. C7 supplies tightening-only numeric ceilings and the revalidation/SLO relationship, but the future policy consumer must settle configuration and activation semantics before overrides become active.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-oq1-approve-lock-authorization-timing.md`
  summary: Reconcile the concurrent `Hexalith.EventStore` gitlink move independently from OQ1.
  evidence: The root gitlink moved from `fe05a796faa46f6486f615c119809148347c9a25` to `17779677e30ad8f3b525a3e75841d3be9ab61731` after the OQ1 baseline; it is unrelated user work and must not be reverted or attributed to this story.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-oq1-approve-lock-authorization-timing.md`
  summary: Make generic governance approval evaluation reject a present malformed or empty `review_by` value.
  evidence: The pre-existing evaluator validates only a non-empty scalar `review_by`; an empty scalar or mapping is silently ignored. C7 does not currently use `review_by`, so this belongs to generic governance hardening.
  status: done 2026-10-28
  resolution: In the generic evaluator, review_by keys resolve by string meaning and semantic duplicates fail closed. A present value must resolve to a nonempty string containing an exact ISO date strictly after today. Null, empty, non-scalar, incompatible-tag and malformed dates return one bounded approval_date_invalid diagnostic; missing and future values remain valid, while today/past values are stale. C7 retains its separate evaluator. See spec-five-deferred-yaml-shapes.md.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-oq2-publish-canonical-file-policy-vocabulary-and-behavior.md`
  summary: Make generic typed Problem Details projection fail closed for success-category or otherwise incoherent error bodies.
  evidence: A pre-existing `HexalithFoldersApiException<ProblemDetails>` with matching HTTP/body status can retain `CanonicalErrorCategory.Success`, which downstream CLI and MCP mappings can treat as success even though transport failed.
  status: done 2026-12-04
  resolution: Generic typed error projection now rejects malformed or incoherent envelopes, including a success category declared on an HTTP error. `ClientGenerationTests` pins that negative case.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-oq2-publish-canonical-file-policy-vocabulary-and-behavior.md`
  summary: Extend the public generated-artifact verification helper to verify the principal generated client as well as helper provenance.
  evidence: The pre-existing `HexalithFoldersGeneratedArtifacts.VerifyCurrent` hashes the spine, generation configuration, and helper file but not the principal generated client; the CI isolated-regeneration test currently supplies the missing protection only inside the repository gate.
  status: done 2026-11-23
  resolution: The public checkout verifier compares the normalized principal client against the hash captured after SDK post-processing. The existing three-argument content check is preserved. See spec-five-deferred-sdk-verification.md.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-oq2-publish-canonical-file-policy-vocabulary-and-behavior.md`
  summary: Give the `/pushall` skill the collaboration capabilities its required subagent orchestration needs.
  evidence: The unrelated agent-context manifest permits only Git shell commands while the workflow requires dedicated subagents, so runtimes that enforce the manifest cannot perform its mandated orchestration.
  status: done 2026-12-03
  resolution: Added the `Agent` tool to all three synchronized `/pushall` allowlists. The Git command scope, explicit-only invocation, and procedure are unchanged.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-oq2-publish-canonical-file-policy-vocabulary-and-behavior.md`
  summary: Make `/pushall` resolve the remote's advertised default branch before falling back to local branch names.
  evidence: The unrelated agent-context procedure prefers any local `main` or `master`, which can select a stale non-default branch and then merge, push, or prune against the wrong target.
  status: done 2026-12-03
  resolution: All three synchronized skill copies validate and use the exact symbolic branch advertised for origin HEAD before considering local defaults. Only a successful query with no symbolic HEAD permits a main or master fallback with exact, non-symbolic local and fetched origin branch refs. Disposable local Git fixtures verified the priority, fallback, and refusal paths without contacting live remotes.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-oq2-publish-canonical-file-policy-vocabulary-and-behavior.md`
  summary: Preserve dirty detached-HEAD work safely before `/pushall` switches to the default branch.
  evidence: The unrelated agent-context procedure commits dirty detached-HEAD work in place and then checks out the default branch, which can strand the new commit without a protecting ref.
  status: done 2026-12-03
  resolution: All three skill copies anchor dirty detached work on a collision-safe local branch before staging or committing it. Disposable Git fixtures verified collision handling, failed capture and later checkout or merge failures, and safe pruning after successful integration.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-oq2-publish-canonical-file-policy-vocabulary-and-behavior.md`
  summary: Validate every clean `/pushall` merge before pushing and pruning branches.
  evidence: The unrelated agent-context procedure requires validation only after conflict resolution, so a syntactically clean merge that breaks the repository can still be pushed and its source branches pruned.
  status: done 2026-12-03
  resolution: All three synchronized skill copies validate clean and resolved pending merges before validating the commit message and committing the checked tree. Failed checks abort the merge and retain the exact source ref even if it later becomes eligible for pruning. Disposable Git fixtures verified clean acceptance and rollback, resolved acceptance, already-merged no-ops, ref retention, and abort failure without contacting live remotes.

- source_spec: `_bmad-output/implementation-artifacts/spec-oq3-publish-canonical-authorization-matrix.md`
  summary: Confirm whether `CreateRepositoryBackedFolder` creates a new folder, in which case the authorization matrix binds it to a folder `administer` grant on a folder that does not yet exist.
  evidence: The matrix maps it to `folder-administration` with `folder` applicable, but the Contract Spine's own requirement token is `tenant-context-existing-folder-access-and-provider-binding-use`, which supports the existing-folder reading. Settling it needs the operation's request schema and its handler; if it does create a folder, the matrix needs a tenant folder-create conjunct or a recorded gap.
  status: done 2026-11-25
  resolution: Confirmed: it does not create a folder. The v2 Contract Spine summary reads "Request repository creation for an existing folder", `RepositoryBackedFolderCreationService` authorizes `create_repository_backed_folder` against `request.FolderId` as the operation scope, and `FolderAggregate.Handle` rejects a folder that was never created with `FolderNotFound` before any event (`FolderRepositoryBackedAggregateTests.RepositoryBindingRequestAgainstMissingFolderShouldRejectBeforeEvents`). `FolderRepositoryBackedCreationGateTests.CreationShouldAuthorizeAgainstTheRequestedExistingFolder` pins the folder operation scope. The matrix binding to a folder `administer` grant on an existing folder is therefore correct, and no tenant folder-create conjunct or gap is needed. The catalog's `write` mapping for this action stays recorded drift under gap `G4`.

- source_spec: `_bmad-output/implementation-artifacts/spec-oq3-publish-canonical-authorization-matrix.md`
  summary: Reconcile the `open_questions` status vocabulary in `planning-story-manifest.yaml`, where OQ1 and OQ2 still read `status: open` after being closed.
  evidence: `planning-story-manifest.yaml:479,490` read `open` although `prd.md`, `architecture.md` and `epics.md` all record OQ1 closed 2026-09-12 and OQ2 closed 2026-09-14 by the same governance mechanism OQ3 now uses. Pre-existing drift in the sibling rows, not caused by the OQ3 change; a consumer filtering `status == open` reads three different answers for one situation.
  status: done 2026-12-04
  resolution: The planning manifest now records both OQ1 and OQ2 as accepted terminal references with completed execution authorization and digest-bound accepted evidence.

- source_spec: `_bmad-output/implementation-artifacts/spec-oq3-publish-canonical-authorization-matrix.md`
  summary: Pin the `G4` effective-permission action-catalog drift to a check that reads `EffectivePermissionsActionCatalog.cs`, so a fix or further drift produces a signal.
  evidence: `EvaluateGaps` only asserts that `G4`'s evidence path exists; no gate reads the catalog. The catalog's action-to-level mapping is pinned by its own tests under `tests/Hexalith.Folders.Tests/Authorization/`, so the recompute-from-source shape used for `G1`-`G3` does not extend cleanly here.
  status: done 2026-11-25
  resolution: `EffectivePermissionsActionCatalogMatrixGapTests` reads the G4 row and the catalog together. It checks the row cites the catalog, that every recorded level drift still holds (file-content read and context search at read, repository bind and repository-backed create at write, folder create and provider-binding configure at administer, provider readiness at read), and that no reviewer, operator or incident action exists. It also pins the exact action set and every action's level. Fixing a drift, adding an action or changing any level now fails the test, so the governed matrix must be revised with it. Neither later addition is classified by G4 yet: `manage_organization_acl` maps to `administer` like the tenant-level `create_folder`, and `read_task_status` reads through the `read_metadata` grant. The pin found that G4 still counts 22 actions while the catalog holds 24; that is a new ledger entry.

- source_spec: `_bmad-output/implementation-artifacts/spec-oq4-publish-canonical-provider-compatibility-catalog.md`
  summary: NFR34 is recorded `covered` while the newly approved OQ4 catalog publishes gaps PG1 and PG2 stating that GitHub pins no adapter-level per-call REST timeout and that no retry-limit or backoff-cap ceiling has a referent.
  evidence: `docs/exit-criteria/nfr-traceability.md:80` carries NFR34 as `covered` with hash `17a95286cc6f`; `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md:184` states "Provider calls must use explicit timeout budgets, retry limits, and backoff caps." The approved catalog is direct counter-evidence. The inaccuracy pre-dates this change, and correcting the row touches the 73 hash-pinned NFR bullets that PD6 (`prd.md:1104`) reserves for one lockstep relock of prd.md, epics.md NFR1-NFR73 and the nfr-traceability hashes.

- source_spec: `_bmad-output/implementation-artifacts/spec-oq4-publish-canonical-provider-compatibility-catalog.md`
  summary: NFR49's residual credentialed-live-provider debt names consuming story `7-8`, which is already `done`, leaving the sole remaining release-blocking provider gap with no live owner.
  evidence: `docs/exit-criteria/nfr-traceability.md:95` and `:181` both name `7-8`; `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml:168` records `7-8-wire-scheduled-drift-and-policy-conformance-workflows: done`. C12's `open_policy_placeholders` block was the last structured record of that ownership and was cleared by this change. The NFR49 row is hash-pinned (`897e345f0e61`), so reassigning the consuming story belongs to the same PD6 lockstep relock.

- source_spec: `_bmad-output/implementation-artifacts/spec-oq4-publish-canonical-provider-compatibility-catalog.md`
  summary: The catalog's product/instance identity table omits GitHub's `capability_profile_schema` value `v1`, which the GitHub readiness mapper actually emits, while printing it for forgejo.
  evidence: `src/Hexalith.Folders/Providers/GitHub/GitHubReadinessMapper.cs:67` emits `["capability_profile_schema"] = "v1"`, identical to `ForgejoProviderConstants.CapabilityProfileSchemaVersion`. Correcting the table edits `docs/contract/provider-compatibility-catalog.md`, which re-cuts the approval-bound SHA-256 and would re-stamp the 2026-09-15 Provider/Architecture/PM sign-off onto content those authorities did not approve. Fold into the next catalog version bump with fresh approvals.

- source_spec: `_bmad-output/implementation-artifacts/spec-oq4-publish-canonical-provider-compatibility-catalog.md`
  summary: PD6's reserved lockstep relock now partially overlaps shipped work — provider timeout/retry/backoff ceilings were published into PRD FR prose outside the relock.
  evidence: `_bmad-output/initiative-folders/prd-folders/prd-folders.md:1104` reserves "add provider timeout/retry/backoff ceilings" for one lockstep change of `prd.md`, `epics.md` NFR1-NFR73 and the `docs/exit-criteria/nfr-traceability.md` hashes. This change published those ceilings as `CC1`-`CC12` into `prd.md:612` while touching none of the 73 hash-pinned NFR bullets, so the relock's remaining scope has shrunk and should be restated before it is executed.

## Deferred from: code review of spec-folders-ci-cd-reference-alignment.md (2026-09-18)

- source_spec: `_bmad-output/implementation-artifacts/spec-folders-ci-cd-reference-alignment.md`
  summary: Reconcile the preserved C3/C6/OQ3/OQ4 planning, approval, and digest artifacts before requiring the aligned CI lanes to be green.
  evidence: The final baseline runner passes dependency-mode probes, format/analyzers, 1960 Folders tests (one explicit skip), and the new baseline/release conformance classes, then fails two C3 retention assertions because the policy remains `superseded-pending-reapproval`. The governance runner fails two OQ3/OQ4 digest/approval assertions; the contract-spine namespace reports four related failures out of 111. The full Testing.Tests assembly reports two related C3 artifact-shape/approval failures. These inputs were concurrent user-owned work and were preserved.

- source_spec: `_bmad-output/implementation-artifacts/spec-folders-ci-cd-reference-alignment.md`
  summary: Reconcile REST/SDK authorization behavior with the contract-parity expectations for successful and conflicting archive mutations.
  evidence: The hardened contract/parity runner selects every configured Release-assembly class/method non-vacuously. Nine of eleven categories pass; `rest-sdk-golden-parity` fails one of 16 tests and `mixed-surface-handoff` fails five of eight because expected HTTP 202/409 outcomes are observed as authorization-denied HTTP 403. The behavior predates and is outside the CI/CD alignment scope.
  status: done 2026-12-04
  resolution: The archive integration and parity tests cover successful requests, authorized replay and conflicting keys. The final IntegrationTests run passed 904 cases. DW-317 remains open for broader error-map alignment.

- source_spec: `_bmad-output/implementation-artifacts/spec-folders-ci-cd-reference-alignment.md`
  summary: Reconcile the full UI E2E expectations with the current FrontComposer-rendered operations-console markup.
  evidence: After removal of the unsafe arbitrary-test fallback, the exact Release UI E2E assembly executes all 63 tests and reports 36 failures. Representative responsive/smoke failures observe two `h1` elements where the tests require one. The FrontComposer/UI drift is preserved external work; the aligned gate now exposes it instead of masking it.
  status: done 2026-12-04
  resolution: The FrontComposer fixture and circuit-readiness corrections landed in `48655cb9` and `b8c7ada9`. The recorded December 1 full UI E2E run passed 67 cases.

- source_spec: `_bmad-output/implementation-artifacts/spec-folders-ci-cd-reference-alignment.md`
  summary: Reconcile the root scaffold-policy tests with the concurrent SDK, solution inventory, and AppHost dependency changes.
  evidence: The final full Testing.Tests assembly executes 68 tests with five failures: two C3 governance failures recorded above plus three scaffold failures (`global.json` 10.0.401 versus expected 10.0.400, AppHost now referencing Hexalith.Folders.EventStore, and solution inventory now including the EventStore source/test projects). These concurrent user-owned changes were not reverted.
  status: done 2026-12-04
  resolution: The scaffold reference-policy fixture was aligned in `d0068ec7`. The latest full Testing.Tests run passed 197 cases with the current SDK, solution inventory and AppHost references.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-1-17-generate-pd10-v2-relock-milestone.md`
  summary: Bind rolling baseline-CI gate evidence to its source state so a stale `passed` report invalidates automatically.
  evidence: `_bmad-output/gates/baseline-ci/latest.json` has no source digest or automatic invalidation and can continue to report `passed` after the checked source or suites change; this rolling-report behavior predates the PD10 candidate.
  status: done 2026-12-01
  resolution: `tests/tools/run-baseline-ci-gates.ps1` now binds deterministic SHA-256 `source_state` over checked baseline inputs (including `src/`, `tests/`, `samples/`, `.github/`, `docs/`, `deploy/`, `scripts/`, solution/build/CPM files), fails closed on symlinks/mid-run mutation/dirty-tree/overflow/invalid flags, and exposes `-VerifyReportFreshness` and `-InvalidateStaleReport`; pinned by end-to-end `pwsh` fixture tests in `BaselineCiWorkflowConformanceTests` (commits `9e4ece54`, `aba6c975`). Follow-up CI wiring and clean `latest.json` refresh tracked separately below.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-1-17-generate-pd10-v2-relock-milestone.md`
  summary: Independently confirm that every live runtime Problem Details field is represented by the generated closed PD10 vocabulary.
  evidence: Review found no concrete missing field, but a source-independent runtime-output inventory would settle whether example-derived code/detail generation can omit a live server value; this remains an unverified medium-severity possibility.
  status: done 2026-12-01
  resolution: Added source-independent `Pd10RuntimeProblemVocabularyConformanceTests` validating live `Pd10V2CandidateCompatibilitySeam`, `Pd10HistoricalRouteRetirement`, `FolderProblemDetailsFactory`, `/process`, `/project`, and v1 lifecycle JSON outputs plus complete server Problem Details writer inventory directly against `hexalith.folders.v2.yaml`, and fixed `confidential_operation_not_durable` `clientAction`, `lock_expired` `details.leaseStatus`, `traceId` stripping, and closed `details.visibility` checks in `Pd10V2CandidateCompatibilitySeam` (commits `730787b6`, `aba6c975`).

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-1-17-generate-pd10-v2-relock-milestone.md`
  summary: The Aspire host still pins CommunityToolkit.Aspire.Hosting.Dapr 13.0.0 while the shared catalog follows the 13.5 preview stream.
  evidence: Re-verified BH14-14. Directory.Packages.props still applies that conditional package update when MSBuildProjectName is Hexalith.Folders.Aspire. Central package management cannot isolate the pin per project, and this non-routed candidate does not own that package graph.
  status: done 2026-12-04
  resolution: The Folders package configuration overrides the inherited 13.0.0 pin with `17.0.0-preview.1.261120-0454`, in the same Aspire 17 family as the host and tests.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-1-17-authorized-v2-closure-preparation.md`
  summary: The planning story manifest's provenance entry for generated-v2-conformance-set-2026-09-17.yaml still binds e89ee580…, so Section 9 S9-02/S9-11 fail and the A8 technical condition is not met for the resealed candidate.
  evidence: The readiness addendum records S9-02 19/20. The fix edits the execution-authority manifest, which is outside the Story 1.17 preparation spec and needs owner direction; rerun S9-02/S9-11 afterwards.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-1-17-authorized-v2-closure-preparation.md`
  summary: references/Hexalith.Projects is pinned at 3f12e4c, while the readiness and migration documents claim the deployed consumer revision c767d38.
  evidence: Verified with git ls-tree HEAD in owner commit 2de4279. The owner must choose between repinning to c767d38 and correcting the documents.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-1-17-authorized-v2-closure-preparation.md`
  summary: Commons, EventStore, FrontComposer, PolymorphicSerializations and Tenants submodule pins were bumped in commit 2de4279 without recorded scope or verification, against the spec's no-pin-change rule.
  evidence: Gitlinks differ between 19c29e0 and HEAD. This is an owner-authored change that needs an explicit owner disposition.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-1-17-authorized-v2-closure-preparation.md`
  summary: The A6b register-coherence assertion was removed from GovernanceCompletenessGateTests, so drift between the conformance set and the approval register no longer fails a gate.
  evidence: Removed in owner commit 2de4279 under the single-owner policy. S9-02 provenance still catches manifest drift. Decide whether an explicit "current candidate is not approval-bound" gate is wanted.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-1-17-authorized-v2-closure-preparation.md`
  summary: approval_policy.max_age_days was set to 0 and pinned by a test, so approval-backed criteria (including the C3 Legal sign-off) never expire.
  evidence: Owner commit 2de4279. The governance doc says a positive value remains supported, but the test hard-pins 0. Needs an owner decision to keep this or restore annual review.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-1-17-authorized-v2-closure-preparation.md`
  summary: The single-owner approval policy and the plan-B acceptance have no decision note, although the policy requires one, and the register approval_policy dropped its named-approver and exact-digest keys.
  evidence: Owner-authored governance in 2de4279. The acceptances are cited only as "the 2026-09-24 conversation".

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-1-17-authorized-v2-closure-preparation.md`
  summary: Folders emits no API-version or consumer-attributed route telemetry, and retired-v1 404s are not audited, although the migration entry and exit checks depend on route attribution.
  evidence: Neither Pd10HistoricalRouteRetirement nor the seam tags version or consumer. Migration package entry check 3 lists this as open. It was not part of the Story 1.17 preparation intent.
  status: done 2026-12-04
  resolution: The existing route metrics provide bounded API version and consumer attribution. Retired external v1 requests now also emit one structured observation with just the version, bounded consumer label, and 404 status. Internal v2 dispatch and ordinary 404s do not emit it, and the canonical response is unchanged.
  verification_note: Debug/source IntegrationTests build passed with no warnings or errors. All 21 routing tests and all 21 candidate conformance tests passed. Two generations of the pending receipt matched byte-for-byte; historical evidence was unchanged.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-fix-test-and-ci-failures-before-release.md`
  summary: Extend the existing console DOM tests with a server-handled interaction after a real Blazor circuit connects.
  evidence: Independent review identified a coverage improvement; authentication and foreign-origin boundaries are validated by the isolated probe, while existing 63 browser cases primarily validate prerendered read-only surfaces. This does not demonstrate a current circuit defect.
  status: done 2026-11-25
  resolution: `FolderNavigationInteractionTests` loads `/folders` on the new `InteractiveConsoleHostFixture` and waits for the browser's first `OnRenderCompleted` hub call, over the WebSocket or the long-polling fallback. It then fills the folder identifier, clicks Open folder, and checks that the server-side navigation reaches the folder detail route with its page root and one heading. On the prerender-only smoke host the same test times out at the circuit wait. The investigation found that no earlier E2E test ever had a circuit, because the `Test` environment fixtures serve `blazor.web.js` and every stylesheet as an empty 200; that lane-wide gap is a new ledger entry. The E2E documents now count 64 tests, 9 of them Smoke.

- source_spec: `_bmad-output/implementation-artifacts/spec-nuget-trusted-publishing.md`
  summary: Resolved the pre-existing publication-preflight gap that treated malformed HTTP 200 NuGet responses as version absence.
  evidence: Review finding B5 was repaired under the original CI/CD repair request. Publication now requires exactly one JSON object with a versions array containing only strings before checking duplicates. The nine focused preflight tests pass, including malformed JSON, concatenated documents, missing or invalid versions fields, existing versions, and unavailable feeds.
  status: done 2026-12-04
  resolution: `scripts/validate-publication-preflight.sh` rejects malformed or concatenated HTTP 200 responses and requires a single object with an all-string versions array before duplicate checks. The existing note records the nine focused tests.

- source_spec: `_bmad-output/implementation-artifacts/spec-fix-ci-and-verify-nuget-publication.md`
  summary: Add returned-snapshot tenant/folder scope validation at the effective-permissions reader boundary, with a foreign fresh snapshot regression.
  evidence: Review B6: the pre-existing EffectivePermissionsFolderPermissionEvidenceProvider passes request tenant/folder into its reader but FromSnapshot validates lifecycle, freshness and action grants without comparing the returned scope. Current partitioned readers deny cross-tenant requests; a mismatched reader result needs independent fail-closed coverage.
  status: done 2026-11-25
  resolution: `EffectivePermissionsFolderPermissionEvidenceProvider.FromSnapshot` first compares the snapshot's managed tenant and folder with the request's tenant and operation scope, ordinally. A snapshot for another tenant, another folder, a differently cased tenant, or the organization scope on a folder request returns `Malformed` before any lifecycle, freshness or grant check, on both the fresh and the bounded-stale paths. The reserved organization scope still matches its own snapshots. `FolderPermissionEvidenceProviderTests` covers each foreign case; 5 of its cases fail without the check. `EffectivePermissionsQueryHandler` reads the same reader and now applies the same check: a foreign snapshot yields `ReadModelUnavailable` with fresh safe-unavailable metadata, and its permissions and watermark are not echoed (`EffectivePermissionsSnapshotScopeTests`).

- source_spec: `_bmad-output/implementation-artifacts/spec-fix-ci-and-verify-nuget-publication.md`
  summary: Enable the existing AppHost topology boot test in the DCP-capable lane assigned to Story 11.15.
  evidence: Verification review V1: FullFoldersTopologyBootsRunningAcrossProcesses is skipped without HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION; normal CI does not enable it and this repair's Aspire startup probe did not reach a running AppHost. SDK/catalog and Release build checks pass but do not prove runtime resource startup.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-3-12-forgejo-repository-provisioning-binding-and-branch-ref-behavior.md`
  summary: Native Forgejo stage and commit can classify a cancellation after advertisement bytes are read as cancellation-before-dispatch and map it to a retryable transient failure.
  evidence: Story 3.13 owns file and commit transport. `ForgejoSmartHttpGitTransport` returns `CancellationBeforeDispatch` from the advertisement read catch, and `ForgejoFailureMapper.ToProviderOperationFailure` maps that condition to `ProviderTransientFailure`.
  status: done 2026-12-01
  resolution: `ForgejoSmartHttpGitTransport` and `ForgejoNativeOperationState` classify post-advertisement-read cancellation as `ObservationCancelled` (never `CancellationBeforeDispatch`), `ForgejoFailureMapper` and `ForgejoProvider.Operations` map caller cancellation conditions to non-retryable `ProviderFailureKnown` while preserving retryable `OperationTimedOut` for non-caller timeouts across stage, commit, and status checks, verified by Forgejo transport/client/provider regression tests (commits `26b4b491`, `aba6c975`).

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-3-12-forgejo-repository-provisioning-binding-and-branch-ref-behavior.md`
  summary: Forgejo file and commit operations share one process-wide native gate, and a commit can record transport invocation before receive-pack returns.
  evidence: Story 3.13 owns this transport. `ForgejoHttpApiClient.Operations` holds `SemaphoreSlim NativeOperationGate` and sets `transportInvoked` before the native commit call returns.
  status: done 2026-12-01
  resolution: Replaced the process-wide static `NativeOperationGate` with an atomic single-word reference-counted per-client `ForgejoNativeOperationGate` that defers semaphore and `HttpClient` disposal until active permits/waiters drain, and replaced eager `transportInvoked` with shared `ForgejoCommitDispatchState` tracking across `ForgejoSmartHttpGitTransport.CommitAsync`, verified by concurrency, deferred-disposal, and pre/post-dispatch regression tests (commits `4ae09963`, `aba6c975`).

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-3-12-forgejo-repository-provisioning-binding-and-branch-ref-behavior.md`
  summary: Forgejo commit confirmation compares object ids case-insensitively and does not rewrite them to one canonical hex form.
  evidence: Story 3.13 owns commit confirmation. `ForgejoSmartHttpGitTransport` uses `StringComparison.OrdinalIgnoreCase` for `ObjectSha` and `ExpectedHeadSha`.
  status: done 2026-11-25
  resolution: Validate and canonicalize object IDs on exact REST ref reads. Successful and reconciled commit confirmation compare lowercase IDs ordinally. Status returns lowercase evidence and recognizes legacy uppercase expected-head and intended-commit IDs. The Forgejo HTTP client tests cover both completion paths and both status outcomes.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: EventStore shared-source projection installation lacks a Production installation-coverage authority registration.
  evidence: `SharedProjectionSourceRosterActor.InstallAsync` refuses a null `IInstallationCoverageAuthority`; the existing shared-source path is separate from Folders actor `/project`.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: EventStore shared-source writes can leave a zero-event owner when the first append fails.
  evidence: `SharedProjectionSourceRosterActor.BeginWriteAsync` saves the owner before event append, while shared capture requires a nonempty owner stream; Folders 12.1 does not use that path.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: EventStore shared-source roster retains erased owners against its 10,000-owner cap.
  evidence: The existing roster increments `OwnerCount` for new owners and has no removal on erasure; Folders actor `/project` does not use it.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: EventStore shared-source capture cannot rebuild an owner stream above sequence 10,000.
  evidence: The existing capture path caps owner heads at 10,000 while append does not; this carried Loop 3 Blind 12 and does not affect Folders actor `/project`.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: EventStore named-projection activation can be cleared after route catalog refresh fails.
  evidence: `ProjectionUpdateOrchestrator` ignores false `TryDispatchAsync` before marking activation durable; Folders registers no named projection.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: EventStore named-projection dispatch can clear activation for a blank head message ID without retry work.
  evidence: `NamedProjectionDispatchCoordinator.TryDispatchCoreAsync` returns true in that branch before scheduling; Folders uses actor `/project`.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: Tenant-access events delivered out of order can permanently omit an earlier grant or revoke.
  evidence: The pre-existing `FolderTenantAccessHandler` discards a previously unseen event whose sequence is at or below its watermark; Story 12.1 changes the projection store, not this ordering rule.
  status: done 2026-12-01
  resolution: Added per-entity sequence tracking (`LifecycleSequenceNumber`, `PrincipalSequenceNumbers`, `ConfigurationKeySequenceNumbers`) and O(1) sequence-conflict indexing on `FolderTenantAccessProjection`, replacing the coarse `SequenceNumber <= Watermark` drop in `FolderTenantAccessHandler` with deterministic per-entity last-write-wins evaluation that preserves legacy principal-removal and disabled-lifecycle floors across migration. Implementation: c344777f26741f9f842e36e33dbc6aa62706d61c; review follow-up: ebf61e7448285ba2ec508d83ea866207cdc4996f.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: Measure whether the persisted tenant-access projection's unbounded processed-message map can exceed deployed state-store limits.
  evidence: The pre-existing projection retains every message and the new store serializes the full row per update; backend value limits and realistic tenant-event volume have not been established.
  status: done 2026-11-25
  resolution: A disposable Dapr 1.19.1 sidecar with `statestore` backed by `state.in-memory` exercised the production `EventStoreFolderTenantAccessProjectionStore` through `DaprReadModelStore`. The synthetic row used tenant `example-capacity-tenant`, one `example-admin` principal, fixed UTC time `2026-11-25T00:00:00Z`, and `UserRoleChanged` evidence with sequential zero-padded 26-character message IDs and a 64-character fingerprint. Conditional saves and readbacks succeeded at 10,000 and 14,300 messages with 2,929,258 and 4,193,458 JSON bytes. The 15,000-message write sent a 4,399,382-byte request and failed with `ResourceExhausted` at the default 4,194,304-byte limit. Readback still held 14,300 messages at version 2. This establishes the default transport limit for the synthetic row. Deployment-specific ceilings and volumes have their own follow-up. [Dapr body-size configuration](https://docs.dapr.io/reference/arguments-annotations-overview/)

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-1-eventstore-backed-folder-repository-and-replay-2.md`
  summary: Record copyable Worker build and direct xUnit verification commands in the Story 12.1 completion-reconciliation spec.
  evidence: Independent review found that the notes report the 59 Server and 3 Worker passes and name their selected classes, but omit the full Worker build and direct assembly invocation commands; the one-shot workflow routes spec-only improvements to deferred work.
  status: done 2026-11-25
  resolution: Added the historical Server and Workers build commands and both xUnit v3 assembly invocations with the original class selection and SDK context.

## Deferred from: code review of spec-12-1-eventstore-backed-folder-repository-and-replay.md (2026-10-13)

- Group, role, and delegated-service grants are stored on the effective-permissions snapshot, but `EffectivePermissionsFolderPermissionEvidenceProvider.HasActionGrant` and `EffectivePermissionsQueryHandler` still match only `EffectivePermissionPrincipal.User`. This User-only match predates the Story 12.1 read-model change.
- `DaprOrganizationStreamSequenceReader` posts `{}` to parameterless `GetCurrentSequenceAsync`. If the pinned Dapr actor API requires a JSON argument array, out-of-actor folder and organization head reads fail and permission checks become unavailable. In-actor commands skip this call through `FolderActorSequenceScope` and `OrganizationActorSequenceScope`. Unverified high: settle by invoking the sidecar with body `{}` and with body `[]`.
  status: done 2026-12-04
  resolution: The reader no longer posts Dapr actor arguments. It uses `INativeSourceMetadataReader` with a validated observation and retains the in-actor sequence shortcut.

## Deferred from: code review of spec-12-1-eventstore-backed-folder-repository-and-replay.md (2026-10-14)

- Human-authority receipt verification has no clock-skew tolerance. `HumanAuthorityReceiptCodec.TryVerify` (EventStore `src/Hexalith.EventStore.ServiceDefaults/Authentication/HumanAuthorityReceiptCodec.cs:94`) rejects `IssuedAtUnixSeconds > now` at second granularity, and `HumanAuthorityReceiptVerifier` passes the Folders host clock unchanged. When the EventStore clock runs ahead of the Folders clock by more than the invocation latency across a second boundary, a legitimate mutation gets a non-retryable 401. Owner: EventStore platform codec (bounded issued-at skew window); pre-existing to Story 12.1's Folders change.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: Expose a trusted cached-replay disposition from the EventStore gateway so Folders can suppress repeat REST mutation audit observations for cached successes and failures.
  evidence: `SubmitCommandHandler.CreateReplayResult` returns the original result payload and `SubmitCommandResponse` has no separate replay flag; an initially false `idempotentReplay` remains false on cached replay. Folders cannot safely infer replay from that unchanged payload. This also affects the pre-existing cached-success and deterministic-failure paths; fix the platform response contract and its consumer together rather than inventing replay authority in Folders.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-1-eventstore-backed-folder-repository-and-replay-3.md`
  summary: Document the fresh-checkout restore prerequisite for the completed Story 12.1 Server/Workers verification commands.
  evidence: Review found that the recorded successful Debug/source-reference builds use --no-restore and therefore assume existing restored assets. Adding an explicit prerequisite would improve reproduction; the one-shot workflow routes spec-only improvements to deferred work.
  status: done 2026-11-25
  resolution: Documented the historical checkout and Debug source-graph restore before the recorded no-restore builds.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-1-eventstore-backed-folder-repository-and-replay-3.md`
  summary: Add explicit dependency comparison commands to the Story 12.1 current-head verification record.
  evidence: The record identifies baseline 27d5446960a08f4c8669de20d85ab9a9ba68507d and current pins but omits comparison commands against previous Platform pin 2594b89cb2efed226e6f24e5e3a7cdf4d993b5a8 and Tenants pin 7ad54431996f9f1f0d277005eb2a73b67b55fea6. The baseline commit preserves these ranges; explicit commands would make the chosen scope easier to audit. This spec-only improvement is deferred by the one-shot workflow.
  status: done 2026-11-25
  resolution: Added read-only comparisons from the preceding gitlinks to the recorded historical Platform and Tenants revisions. Both comparisons run against the declared local repositories.

## Deferred from: code review of spec-12-1-eventstore-backed-folder-repository-and-replay.md (2026-10-14, groups 2 and 3)

- Organization-baseline grantable actions diverge from folder-level actions. `OrganizationAclAction.SupportedValues` lacks `archive_folder`, `read_workspace_lock`, `read_workspace_status` and `read_workspace_cleanup_status` (all in `EffectivePermissionsActionCatalog` and `FolderAccessAction`), so they come only from per-folder overrides; folder-level `configure_provider_binding` grants are inert because Story 12.1 evaluates that command only at `organization_baseline`. Unverified medium: settle with an A6b or owner ruling on whether tenant-wide administer and read must be realizable through baseline grants, and whether folder-level `configure_provider_binding` should be rejected.
- Authorization matrix gap G4 (`docs/contract/authorization-matrix.md:374`) still says "22 actions"; Story 12.1 added `manage_organization_acl` at folder `Administer`, so the catalog has 23. The matrix is approval-bound and hash-pinned (`planning-story-manifest.yaml`, generated v2 conformance set, relock approval register), so correcting it needs re-approval and a lockstep re-hash. Extends the existing G4 action-catalog pin-check entry.
- `src/Hexalith.Folders.EventStore` now has a project reference to the full `Hexalith.Folders` domain assembly, used only by `OrganizationAclIdempotencyIntentAdapter` for `OrganizationAclPrincipalKindParser`, three command records and `OrganizationAclCommandValidator`. The eventstore image now carries LibGit2Sharp native libraries, Octokit and Dapr.Client, and `_bmad-output/planning-artifacts/architecture.md:1527,1654` still says the host composes only Gateway and DomainService. Decide between moving the parser and validator to Contracts (or a small shared assembly) and updating the architecture.
  status: done 2026-12-04
  resolution: Current architecture and operator docs now identify the local non-publishable development host, Contracts-only Folders adapter extension, and Platform-owned deployed EventStore composition. Existing project-graph, package readiness, and container conformance checks verify the split without changing historical approval evidence.
- Planning and agent-context files still name `system.tenants.events` with Tenants as publisher after Story 12.1 moved the subscription to `tenants.events` published by `eventstore`: `_bmad-output/planning-artifacts/architecture.md:83,649,1015,1726` and `_bmad-output/project-context.md:74`. Topic pins in `WorkersTenantEventTests.cs:43`, `ServerEndpointRegistrationTests.cs:95` and `DaprPolicyConformanceTests.cs:21` would catch a revert driven by these lines.
  status: done 2026-11-25
  resolution: The project context now names the EventStore publisher and tenants.events topic. The architecture already names that topic. Existing Worker, Server, and Dapr policy checks pin the runtime configuration.
- Production `deploy/dapr/production/pubsub.yaml` limits `eventstore` publishing to `tenants.events,folders.events`, but EventStore publishes its own dead letters to `deadletter.{topic}` (`EventPublisherOptions.cs:55-58`, `DeadLetterPublisher.cs`), so blocked dead-letter publishes are only logged and the Story 7.12 depth alert sees nothing. Pre-existing (the baseline already blocked `deadletter.folders.events`); the EventStore publication-scope issue remains open. The separate topic-inventory defect was corrected on 2026-10-15: `deadLetterTopics`, Workers publishing scopes and monitored topics now match the two code-declared folder and tenant dead-letter topics, pinned by `ProductionObservabilityConformanceTests.DeadLetterTopicsShouldBeDeclaredInProductionPubSub`.
  status: done 2026-11-25
  resolution: The shared production pubsub component now protects both existing dead-letter topics and permits EventStore to publish to them. The production policy test verifies the exact publisher list, topic protection, and the absence of new subscriptions. Workers retain their existing isolated component.
- AppHost inline secret wiring in `src/Hexalith.Folders.AppHost/Program.cs` (receipt signing key shared by `eventstore` and `folders`, generated app-channel tokens for `folders` and `folders-workers`, the workload client secret shared by Keycloak and EventStore, idempotency-admission settings) has no hermetic assertion; only the opt-in DCP lane exercises it. Move the wiring into `FoldersAspireModule` helpers so `EnvironmentCallbackAnnotation` tests can pin it, or verify through the DCP lane once unblocked.
  status: done 2026-11-25
  resolution: Hermetic AppHost composition tests inspect the actual environment callbacks and pin the secret parameter bindings for receipt signing, admission, EventStore workload authentication and each app channel.
- `DaprOrganizationStreamSequenceReader` (domain project) reads stream heads by posting raw Dapr HTTP to EventStore's internal `IAggregateActor.GetCurrentSequenceAsync` (`/v1.0/actors/AggregateActor/{tenant}:folders:{id}/method/GetCurrentSequenceAsync`), hard-coding the actor type, ID layout and token header, contrary to the platform rule that domain modules do not re-implement Dapr wiring. With reentrancy disabled, every out-of-actor tenant authorization also takes an organization-actor turn (3 s timeout). Owner decision 2026-10-14: deferred — platform-owned seam; open an EventStore head or stream-metadata client story per Model B and keep this reader as a documented interim. The gateway `ReadStreamAsync` metadata is the only current SDK alternative and is heavier.
  status: done 2026-12-04
  resolution: The direct Dapr actor call was replaced by the public EventStore SDK `INativeSourceMetadataReader`. Native source head tests cover the supported boundary.

## Deferred from: code review of spec-12-1-eventstore-backed-folder-repository-and-replay.md (2026-10-14, patch-pass delta b6ce6ba5)

- Resolved 2026-10-15: Production Workers composition now asserts that `IReadModelConditionalEraser` resolves in `ActualWorkersHostUsesDurableTenantAndPermissionStores`; the complete Workers suite passed 134/134. This proves real-host DI composition, while route erasure still uses a test double and makes no live backend ETag claim.
  status: done 2026-12-04
  resolution: The current `ActualWorkersHostUsesDurableTenantAndPermissionStores` test asserts that `IReadModelConditionalEraser` resolves to the production store. This is composition evidence, not live backend erasure evidence.
- `folders.events` permission gate may return 500 for unknown/benign event types and non-idempotent redeliveries, causing 10 retries on a `concurrency: 1` consumer. Unverified medium; settle by checking gate behaviour for an unknown type and for an envelope at `sequence <= LastSequence`.
  status: done 2026-11-25
  resolution: An authenticated Workers route test pins success for a known permission-neutral event and its exact redelivery, and retryable failure for an unknown type or conflicting redelivery. Both latest and older exact redeliveries preserve the sequence and ETag. The permission gate deliberately retains the configured retries for invalid deliveries. The later dead-letter sequence-gap item (L3051 at fafdb951) tracks recovery.
- Mutation baseline read forced to `WaitForCatchUp=false` may skip the bounded wait when only the baseline row is stale. Unverified medium (fail-closed 503); settle with a stale-baseline/fresh-folder test.
  status: done 2026-11-25
  resolution: The folder mutation evidence path retries when only the organization baseline is stale. The regression projects a revocation after the first stale read and verifies the fresh denial and persisted revocation.


- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: Remove pre-existing quadratic allocation from full folder-state replay without weakening immutable state or event-order guards.
  evidence: `FolderStateApply.RecordIdempotency` copies and freezes all preceding fingerprints per event at both original baseline `09c964353c1d7c15244b3a1c5f4066c361ada994` and current source. The independent harness at `/tmp/folders-review-blind-harness/` measured approximately 80 MB for 1000 events, 273 MB for 2000 and 1042 MB for 4000. A replay accumulator and large-folder allocation/end-state regression should address the original fold algorithm separately.
  status: done 2026-11-25
  resolution: Folder actor and projection replay build the fingerprint map once per batch and freeze it at the fold boundary. A 2,500-event snapshot and projection regression verifies end-state parity and fails the old fold at 861,606,616 allocated bytes against a 64 MiB ceiling.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: Make the existing Claude hook executable and project-root paths portable across checkouts.
  evidence: `.claude/settings.json` invokes `/home/administrator/.local/bin/bmad-loop` and another absolute workspace path. These predate this continuation and fail on other machines; the correction belongs to agent configuration, which this workflow defers.
  status: done 2026-11-25
  resolution: Claude invokes the tracked BMAD relay through its quoted project directory. All five events passed a disposable test from a different working directory and a checkout path containing spaces. The deleted story-automator hook was removed.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-durable-repository-backed-round-trip/tickets/story-12-1-eventstore-backed-folder-repository-retire-noop-and-implemen-plan.md`
  summary: Include the pre-existing dirty central package configuration in the Story 12.1 verification environment record.
  evidence: `Directory.Packages.props` imports `references/Hexalith.Builds/Props/Directory.Packages.props`, whose preserved user edit changes `HexalithEventStoreVersion` from `3.120.0` to `3.121.0` at Builds revision `9f0121c77e3f085c58f5c926057606db8e6511a7`. The executed Debug lane explicitly selects EventStore source projects, so the passing source checks do not establish packaged Release compatibility. The one-shot workflow defers spec-only reproducibility improvements; no dependency edit or failing consumer check resulted.
  status: done 2026-11-25
  resolution: The historical Story 12.1 record identifies the imported Builds revision and the existing EventStore package override. The observed Debug builds explicitly used the EventStore source revision.

- source_spec: `spec-story-1-17-platform-host-bootstrap.md`
  summary: Resolve Platform runtime image-version catalog lookup from the qualified workspace mapping.
  evidence: PlatformServerBindings.Version still reads Platform/references/Hexalith.Builds/Props/Directory.Packages.props; the bootstrap fix does not qualify runtime image selection in a sibling-only workspace.
- source_spec: `spec-story-1-17-platform-host-bootstrap.md`
  summary: Resolve the opt-in Builds source smoke runner from the qualified Builds selection.
  evidence: BuildsSourceStartupTests still selects the nested Builds AppHost DLL; no live topology qualification was claimed or run through that unqualified path.
- source_spec: `spec-story-1-17-platform-host-bootstrap.md`
  summary: Qualify Builds package seed configured and declarative projection subscriptions before staging use.
  evidence: Two GatewaySeedSubscriptionTests cases fail against Builds 728174f506d56204657e0c52e98a4453aef79f6a: dynamic metadata uses pubsub instead of configured-seed-events, and declarative mode returns 200 from /dapr/subscribe instead of 404. Platform seed cases and writer-protocol cases pass. Do not weaken expectations.
  status: done 2026-12-04
  resolution: The source-host fixes passed all six unchanged seed/writer checks in `../implementation-artifacts/evidence/story-1-17-platform-admission-2026-10-16.json`. Package release acceptance and staging remain separately tracked.


- source_spec: `spec-1-17-platform-admission-prerequisite.md`
  summary: Include configured/declarative package-seed HTTP regression in Builds-owned packaged-tool qualification before publishing or accepting the corrected tool.
  evidence: Review BH3/BH4 confirms the six current seed/writer assertions run from Platform and reference the source seed project. They pass, but do not verify the seed copied into a future distributable Builds tool. Current released 4.31.2 lacks this correction; preserve this exact-artifact publication/acceptance prerequisite and existing expectations.

Resolution of the earlier `spec-story-1-17-platform-host-bootstrap.md` package-seed subscription entry: source-host correction is verified by six passing unchanged seed/writer checks in `../implementation-artifacts/evidence/story-1-17-platform-admission-2026-10-16.json`. Both originally failing Builds cases now pass. The original failure record is retained; packaged-tool qualification remains the separate deferred item above.


Follow-up to the `spec-1-17-platform-admission-prerequisite.md` packaged-tool regression entry: Builds-owned HTTP and receiver-metadata checks are now implemented and verified against a local distributable module-tool archive in `../implementation-artifacts/evidence/story-1-17-builds-package-qualification-2026-10-16.json`. Source-host tests do not satisfy this gate. The signed published 4.31.2 negative control fails both modes. This resolves local regression implementation/diagnostic preparation only; the existing publication/acceptance prerequisite remains open until full clean-source qualification and a real accepted release exist.

- source_spec: `spec-1-17-builds-packaged-seed-qualification.md`
  summary: Reconcile the Builds G-4 synthetic P0 corpus with the current authoritative pins before clean-source release qualification.
  status: resolved-clean-source-qualification
  resolution: Resolved for source qualification on 2026-10-16: committed/pushed preparation reconciled with upstream source 5aceb5ab0683b5e8c494e82f865e138685180f36; authoritative synthetic pins and hashes preserve all exact expectations, negative controls and sample approvals. Complete G-4 source/package workflow passes with required controls and no source skip; exact-head push CI succeeds. The new clean inventory is technically release-eligible, while the earlier dirty diagnostic remains release-ineligible. Publication and Platform acceptance remain open and separately authorized.
  evidence: Current proof is evidence/story-1-17-builds-clean-source-qualification-2026-10-16.json and eng/story117-builds-clean-source/verify.py. The historical initial 31 HXE202 failures, dirty corpus-repaired diagnostic and superseded clean 3.122.0 run remain retained. Concurrent upstream EventStore 3.123.0/catalog/audit selections were preserved; no dependency selection was edited locally to satisfy fixtures. See the latest readiness addendum for exact commit, CI, hashes and remaining publication/intake prerequisites.


Follow-up to the Story 1.17 Builds packaged-seed publication/acceptance prerequisite: actual release 4.32.0 at abdfca89ed82f388b54664825a8a79fed73e7ccf is now published and verified. The complete release qualification passes with source validation and required controls; both downloaded signed tools match the publisher payload proof, all 37 exact synthetic acceptance controls pass, and both actual-package seed modes pass. See evidence/story-1-17-builds-publication-2026-10-16.json and eng/story117-builds-publication/verify.py. This resolves released-archive availability and verification only. Real Platform acceptance, exact tool pin/range and coherent gitlink, owner declarations/attestations/intake, deployment/staging and activation remain open and separately authorized. V1Only, unset T0, historical approvals and the Story tracker are unchanged.

- source_spec: `spec-12-1-current-pin-durable-repository-acceptance.md`
  summary: Configure and test the separately merged Story 6.1 signed owner-read route through the production Folders host.
  evidence: Review BH2/BH6/VG1 found no AppHost `BoundOwnerQuery:AllowedQueries` configuration and no signed production `/query` test. Direct handler and EventStore binding tests pass, but the external owner-read feature remains unproven end to end; Story 12.1 durability acceptance does not use this route.
  status: done 2026-12-01
  resolution: Added `FoldersAspireModule.WithFoldersBoundOwnerQueryAllowlist` wiring `Authentication__BoundOwnerQuery__AllowedQueries__projects` in AppHost (verified under Run and Publish in `FoldersBoundOwnerQueryCompositionTests`), added signed production `/query` HTTP tests exercising real `FolderOwnerReadQueryHandler` in `FolderOwnerReadProductionRouteTests`, and fixed pass-2 staleness handling to return `Unavailable`. Implementation: b76e1924ac1299fc0a33e240977e4625d57c474b; review follow-up: 37585afdfbf856ff0918228515b46eac7dd50591.

- source_spec: `spec-12-1-current-pin-durable-repository-acceptance.md`
  summary: Validate malformed delegated owner query shape before deriving a stale or unavailable outcome.
  evidence: Review BH4 found that the separately merged handler authorizes before checking payload, entity ID and paging, so an authenticated bound malformed query can return a stale/unavailable outcome. It remains fail closed and is outside the durability matrix.
  status: resolved 2026-10-22
  resolution: spec-five-deferred-callback-boundaries.md moves shape validation after caller verification and before owner authorization. Regressions cover malformed JSON, empty/nonobject/nonempty payloads, mismatched/missing entity and paging under stale/unavailable evidence, with zero authorization-evidence reads and unchanged unverified safe denial.

- source_spec: `spec-12-1-current-pin-durable-repository-acceptance.md`
  summary: Map the owner-read `/query` endpoint's SDK `InvalidPage` result to HTTP 400.
  evidence: Review EC1 found the separately merged endpoint maps only `InvalidEnvelope` and `InvalidCursor` to 400, while the selected SDK also returns `InvalidPage`; a client pagination error currently becomes a nondisclosing 404.
  status: resolved 2026-10-22
  resolution: spec-five-deferred-callback-boundaries.md adds InvalidPage to the callback's HTTP 400 mapping and tests all three input errors through the signed production host. This closes the Folders endpoint item; the separate EventStore gateway invoker's InvalidPage preservation remains outside this change.

- source_spec: `spec-12-1-current-pin-durable-repository-acceptance.md`
  summary: Reject unsupported operational-index source-guard versions on the separately merged metadata route.
  evidence: Review EC2 found the route calls the old `AdminOperationalIndexMetadata.Create` overload and ignores `Request.ProjectionSourceGuardVersion`, so unsupported capability requests can receive a successful response.
  status: resolved 2026-10-22
  resolution: Production now delegates to the existing SDK metadata endpoint, which rejects unsupported versions. FoldersCallbackBoundaryTests exercises signed production requests for null/1 success and 0/-1/2/Int32.MaxValue rejection in both legacy and app/version-bound requests; no duplicate module implementation was added.

- source_spec: `spec-1-17-builds-synthetic-acceptance-pins.md`
  summary: Reconcile the existing Folders release-workflow exact upload-artifact pin contract and investigate its blocking-test CI job.
  evidence: Folders CI 38925205004 fails the release conformance assertion (actual cf430e030ddbb5b0abf93d22962f4752f3646cd9, expected 043fb46d1a93c77aae656e7c1c64a875d1fc6a0a); release workflow and test blobs are unchanged from pre-handoff 6dee230850842dddfea81e81700e13bd0cb65367. The earlier baseline CI also fails, and the main blocking-test job remains failed with empty job-log retrieval. Builds publication/source qualification is separate; preserve the upstream action selection and existing assertions until this maintenance is investigated. See the publication bundle folders-ci-observation.json and retained query logs.

## Deferred from: code review of spec-12-1-eventstore-backed-folder-repository-and-replay.md (2026-10-18, chunk 1a)

- source_spec: `spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: `/query` non-input failures all map to 404 safe-denial; no endpoint-level status test (unverified medium).
  evidence: FoldersDomainServiceEndpoints.cs:1972-1976; settle by reading DomainQueryDispatcher failure reasons.
  status: resolved 2026-10-22
  resolution: Dispatcher inspection confirms missing-handler and caller-binding diagnostics must be sanitized. Signed production HTTP regressions pin identical 404 safe-denial results for protected/internal failures and missing handlers, while successful owner stale/unavailable payloads retain HTTP 200. The existing nondisclosing status contract is preserved.
- source_spec: `spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: Reserved/tenant-id AggregateId on non-CreateFolder commands and fold exceptions escaping FolderDomainProcessor as 500 (unverified medium).
  evidence: FoldersDomainServiceRequestHandler.cs:2498-2511, FolderDomainProcessor.cs:112-130; probe with reserved-id commands.
  status: done 2026-11-25
  resolution: The production request handler rejects all three reserved actor scope classes for ArchiveFolder before parsing retained state, folder-permission lookup or processor dispatch. The suspected fold exception for reserved actors is ruled out. Genuine corruption on an admitted actor still takes the EventStore infrastructure failure path.
- source_spec: `spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: Projection folds skip rejection identity checks and unmapped legacy rejection types make streams unreadable (unverified).
  evidence: FolderEventReplay.cs:1522-1540,1620-1678.
  status: done 2026-11-25
  resolution: The three retained rejection types validate source scope in actor replay and both projection paths. Coverage checks ambiguous and mismatched hints, frozen v1 fixtures, and unmapped generic commands.
- source_spec: `spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: ACL commands, /query and /admin/operational-index-metadata absent from OpenAPI v2 (unverified).
  evidence: confirm with Contract Spine owner whether DomainService-internal routes are in scope.
  status: done 2026-12-04
  resolution: Confirmed public v2 already declares the two folder ACL operations. Organization ACL commands remain catalog declarations, while the two callback POSTs are absent from the public spine and retain distinct EventStore workload policies in production. Added executable boundary checks and [evidence](../implementation-artifacts/evidence/public-v2-eventstore-callback-boundary-2026-12-04.md).
- source_spec: `spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: `/process` and `/project` workload authorization and receipt check are skipped when `HumanAuthorityReceiptVerifier` is not registered (non-production composition only; `FoldersServerHostComposition` always registers it).
  evidence: FoldersDomainServiceEndpoints.cs:113,153; FoldersDomainServiceRequestHandler.cs:23,35. Making it mandatory breaks 5 handler unit-test constructions and all `AddFoldersServer()` test hosts; add a hosting startup assertion instead.
  status: done 2026-11-25
  resolution: The production Server pipeline requires its receipt verifier before mapping any callback. Missing and null verifier registrations abort pipeline composition.

## Deferred from: code review of spec-12-1-eventstore-backed-folder-repository-and-replay.md (2026-10-18, chunk 1b)

- source_spec: `spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: AppHost receipt-key/idempotency-digest/app-channel wiring has no non-live test; only the skipped-by-default durability lane covers it.
  evidence: AppHost/Program.cs:34-76,108-109; add an `AspireTopologyTests` assertion.
  status: done 2026-11-25
  resolution: Duplicate of L2948 at fafdb951. The real AppHost model tests verify the shared receipt and workload credentials, digest admission, and project-to-sidecar app-channel secret bindings.
- source_spec: `spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: Permanent projection sequence gap after a dead-lettered event may wedge the derived permission row (unverified medium).
  evidence: EventStore{Folder,Organization}EffectivePermissionsReadModel.cs + Workers PermissionProjectionDelivery.cs; test dead-letter of sequence N then delivery of N+1.
  status: done 2026-11-25
  resolution: The authenticated Workers route refuses a later position after an exhausted predecessor write in both actor scopes. The position and ETag stay fixed until ordered replay of the exact retained envelopes restores the expected permission state and message evidence.
- source_spec: `spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: Rejection classifier command sets are literals not tied to the command inventory; unknown types throw on every delivery.
  evidence: FoldersFolderPermissionEventProcessor.cs, FoldersOrganizationAclEventProcessor.cs; add inventory-parity test.
  status: done 2026-11-25
  resolution: The shared classifier derives folder command names from the source command catalog. The parity test checks all catalog and Server names against their correct actor and both wrong actor kinds. Existing unknown-command fallback is covered.

## Deferred from: code review of spec-12-1-eventstore-backed-folder-repository-and-replay.md (2026-10-18, chunk 2 tests)

- source_spec: `spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: Wall-clock-dependent tests (permission catch-up timing, Workers concurrent-delivery 1 s budget) may flake on loaded CI.
  evidence: EventStoreOrganizationEffectivePermissionsReadModelTests.cs, WorkersOrganizationAclRouteTests.cs; inject fake TimeProvider/budget or soak 50x.
  status: done 2026-11-25
  resolution: Permission catch-up and Workers retry tests drive their deadlines and poll intervals with a controllable clock. Coverage checks both budgets, elapsed task acquisition, fresh and stale outcomes, caller cancellation, and ordered or conflicting writes.
- source_spec: `spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: Tenant-access projection retry exhaustion (persistent conflict) is untested; revocation drop risk unverified.
  evidence: EventStoreFolderTenantAccessProjectionStoreTests.cs:55-89.
  status: done 2026-11-25
  resolution: The authenticated tenant callback returns 500 after exhausting three durable conditional writes for a tenant disable or membership removal. The stored row stays unchanged and the same envelope succeeds after the conflict clears. Recovery after a later committed sequence remains governed by the tenant projection rebuild procedure.
- source_spec: `spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: Callback authorization is asserted as endpoint metadata only; add 401/403 request tests for /process, /project, /query, /admin; strengthen the archive-principal accepted row.
  evidence: FoldersServerHostCompositionTests.cs, ServerEndpointRegistrationTests.cs, ArchiveFolderProcessWiringTests.cs.
  status: resolved 2026-10-22
  resolution: Production callback request tests cover missing channel/assertion, invalid channel/signature, wrong-operation 403, and valid credentials on all four routes, with a terminal probe after actual authorization. The archive accepted row now asserts a FolderArchived event and one append; its invalid organization fixture was corrected to the managed tenant.
  verification_note: Correctly signed assertions from an unauthorized workload caller are also rejected before admission on every callback route.
- source_spec: `spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: Test data uses OrganizationId == ManagedTenantId everywhere; tenant/organization swap bugs are undetectable; stray org-a seeds remain.
  evidence: GoldenLifecycleParityTests.cs, FolderCommandFactory defaults.
  status: done 2026-12-04
  resolution: Positive Golden lifecycle fixtures now respect the same-tenant organization invariant and assert the stored readiness identity and distinct binding reference. The repository creation gate rejects foreign organization evidence before repository or readiness work and leaves both streams unchanged. A validly fingerprinted foreign organization configuration also fails at the durable projection's source identity check without altering its saved snapshot or ETag.
  verification_note: Debug source builds passed with zero warnings and errors. Focused Core coverage passed 76/76, including durable provider binding, and the two affected Golden lifecycle integration cases passed 2/2. The pending PD10 derivative regenerates byte-for-byte.
- source_spec: `spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: AppHost durability acceptance is a single opt-in Fact; split phases, pin per-path denial codes.
  evidence: FolderDurabilityAcceptanceTests.cs.
  status: done 2026-12-03
  resolution: Split Story 12.1 into independently bootstrapped restart/replay and denial/dependency phases with separate Platform enrollments. Both use authenticated production paths and retain persisted-state checks. Denied requests now assert each path's exact problem code and category.
  verification_note: The qualified Debug/source builds and both explicit live launches passed. Each launch ran one test with zero failures or skips and left no owned containers or temporary paths.
- source_spec: `spec-12-2-durable-projections-and-task-completion-pipeline.md`
  summary: The disabled v2 candidate's task-binding check sends no folder authority to the durable task-status reader, so v2 GetTaskStatus always fails closed once v2 is routed.
  evidence: Pd10V2CandidateCompatibilitySeam.cs:591-598 omits AuthorizedFolderId/AuthorizationWatermark, and EventStoreOperationalStatusReadModel.cs:167-169 returns task_folder_authority_unavailable without them. Reachable only with Folders:ApiRouting Coexistence/V2Only (default V1Only). The seam is hash-bound in the v2 candidate set, so pass the folder authority during v2 requalification (Story 1.17 / A6b). Story 12.2's intent excludes public v2 exposure (review round 4, blind-1).
  status: done 2026-12-04
  resolution: `cc0b486d` restored `AuthorizedFolderId` and `AuthorizationWatermark` forwarding and added parity regression coverage. No v2 activation is implied.
- source_spec: `spec-12-2-durable-projections-and-task-completion-pipeline.md`
  summary: Durable workspace views report a fixed status-only cleanup value and an unavailable provider reference until cleanup eligibility and provider-reference projection are owned.
  evidence: OperationalStatusFold.cs:268-278 always emits status_only/cleanup_status_only/(false, cleanup_not_applicable), provref_unavailable and (null, unavailable). This is fail-safe and never claims eligibility, but it drops the per-state reason codes of the old in-memory mapping (InMemoryFolderRepository.cs:609-618). Eligibility rules (terminal closure, seven-day window, legal hold) belong to Story 4.22/FR30 (review round 4, blind-16).

- source_spec: `spec-five-deferred-callback-boundaries.md`
  summary: Preserve InvalidPage when the EventStore gateway receives an HTTP 400 domain-query result.
  evidence: At selected EventStore revision 995117f9b899a2994e99257091b0ea35cfbe5090, src/Hexalith.EventStore/Queries/DaprDomainQueryInvoker.cs:54-57 preserves only InvalidEnvelope/InvalidCursor and remaps InvalidPage to ActorException. The Folders callback now correctly returns 400; correcting this separate existing transport behavior belongs to EventStore and must preserve its input-error expectations. The dependency's pre-existing local edits were preserved.

- source_spec: `spec-five-deferred-rejection-metadata.md`
  summary: Map null event collections and null event entries in the shared parity gateway to bounded malformed evidence.
  evidence: Blind Hunter review found that JSON events:null reaches result.Events.Count and events:[null] reaches the sole event Payload without a guard. DomainServiceWireResult/DomainServiceWireEvent are positional records without null-input guards. Both dereferences already exist at baseline 41358c834c19796bc5017cdc1726eff5c7eb5bfe (Count and Events.Single().Payload), independently of DW-315's explicit zero/multiple-event decision. Add wire-level null-shape regression coverage in a separate test-support correction.
  status: done 2026-12-04
  resolution: `2df1253b` rejects both null event collections and null entries as bounded malformed evidence and covers both wire shapes.

## Deferred from: code review of spec-11-4-consolidate-server-transport-envelope-and-route-helper-duplication.md (2026-10-23)

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-4-consolidate-server-transport-envelope-and-route-helper-dupli-plan.md`
  summary: Domain ProblemDetails title 410 `lock_expired` and 429 `provider_rate_limited` as "Authorization denied.", and Provider titles 404 `not_found` the same way.
  evidence: Pre-existing. The titles were copied verbatim into `FolderProblemDetailsFactory.DomainTitleFor` (`src/Hexalith.Folders.Server/FolderProblemDetailsFactory.cs:235`) and the Provider title switch. Callers that read `title` instead of `category` see a denial label. Changing a title is a REST wire change. The sibling 409 "Idempotency conflict." row from the Story 12.6 review covers the conflict titles.
  status: done 2026-11-25
  resolution: Domain lock expiry and provider rate limiting and Provider safe absence now return accurate titles and messages. Factory and HTTP tests pin the affected response fields.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-4-consolidate-server-transport-envelope-and-route-helper-dupli-plan.md`
  summary: The `idempotency_key_not_allowed` rejection on read endpoints echoes the raw correlation and task headers before canonical validation, and the factory writes `extensions.taskId` without validating it.
  evidence: Pre-existing. In `ValidateEvidenceQueryEnvelope` and the inline read handlers (`src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs:350`, `:421`, ...), the Idempotency-Key check runs before the canonical-ID check and passes `correlationId` / `taskId` unchanged. `FolderProblemDetailsFactory.ForDomain` validates `details.taskId` but not `extensions.taskId`. The values are free of control characters and go back only to the caller that sent them.
  status: done 2026-11-25
  resolution: Read-key rejections only echo safe correlation and task identifiers. Domain and Audit omit invalid task identifiers from both response locations. Generated v1 and v2 route tests verify early rejection and metadata handling.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-4-consolidate-server-transport-envelope-and-route-helper-dupli-plan.md`
  summary: The shared detector misses fine-grained GitHub PATs (`github_pat_…`) and GitLab `glpat-…` tokens.
  evidence: Pre-existing Provider HTTP filter (`src/Hexalith.Folders.Server/FolderSensitiveDiagnosticDetector.cs:15`). `github_pat_` tokens match `^[A-Za-z0-9][A-Za-z0-9_-]{0,255}$`, so Provider and OpsConsole would accept such a value as a correlation ID and echo it. Story 11.4 required the shared detector to equal the Provider filter, and widening it changes Provider wire behaviour.
  status: done 2026-11-25
  resolution: HTTP diagnostics, provider readiness, and audit use the shared provider credential pattern. Synthetic fine-grained GitHub and GitLab values are removed before response or observation.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-4-consolidate-server-transport-envelope-and-route-helper-dupli-plan.md`
  summary: Server validation duplication remains beyond the 11.4 extraction list: the correlation-header readers and the inline read-envelope checks.
  evidence: Pre-existing. OpsConsole `TryReadCorrelation` (`OpsConsoleDiagnosticsEndpoints.cs:436`) and Provider `TryReadSupportEvidenceCorrelation` (`ProviderReadinessEndpoints.cs:595`) differ only in name. About ten Domain read handlers, plus the Audit, Provider and OpsConsole envelopes, inline the Idempotency-Key, canonical-ID and freshness checks. The `ClientTenantIds` / `ClientPrincipalIds` copies are tracked by the 10.9 review row. This is a candidate for Story 11.13 cleanup.
  status: done 2026-11-25
  resolution: Read operations share idempotency, freshness, diagnostic correlation and canonical header checks. Domain and Provider reuse their respective envelope implementations. Tests pin selected header precedence and route-specific blank-key behavior.

## Deferred from: code review of spec-11-5-consolidate-domain-and-provider-helper-duplication.md (2026-10-23, chunk 1 domain)

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-5-consolidate-domain-and-provider-helper-duplication-plan.md`
  summary: Server `FolderDomainProcessor.MapLayeredAuthorization` is an identical copy of `FolderAuthorizationResultMapper.Map`, and no story owns it.
  evidence: Pre-existing. `src/Hexalith.Folders.Server/FolderDomainProcessor.cs:754` has the same 11 arms and the same `TenantAccessDenied` default, and the archive path calls it at line 733. Server can already reach the internal mapper through `InternalsVisibleTo`. Story 11.4 excluded the file ("Do not touch `FolderDomainProcessor`"), and 11.5's code map lists only `src/Hexalith.Folders`. The next edit to the Folder map would silently diverge the archive rejection codes. The fix is a one-line rewire plus deleting the copy. Candidate for Story 11.13. The file is hash-bound in the PD10 v2 candidate set, so coordinate with the v2 requalification.
  status: done 2026-11-25
  resolution: The archive callback uses FolderAuthorizationResultMapper for final authorization. Integration tests verify denied and stale final evidence yields the mapped code and no append.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-5-consolidate-domain-and-provider-helper-duplication-plan.md`
  summary: Both command validators keep their own copies of the stream-segment grammar instead of delegating to `StreamNameSegment.IsValid`.
  evidence: Pre-existing. Both `FolderCommandValidator.IsValidIdentifier` (`src/Hexalith.Folders/Aggregates/Folder/FolderCommandValidator.cs:254`) and `OrganizationAclCommandValidator.IsValidIdentifier` (`src/Hexalith.Folders/Aggregates/Organization/OrganizationAclCommandValidator.cs:104`) repeat the blank check, the length limit, `\A[a-z0-9._-]+\z` and the opaque fallback. The Organization `MaxIdentifierLength` is a bare `256`, not tied to `StreamNameSegment.MaxLength`. If either limit changes, the validator and the stream name stop agreeing. Story 11.5 deliberately shared only the two stream records.
  status: done 2026-11-25
  resolution: Folder and organization command validators use StreamNameSegment.IsValid and its length limit. Boundary tests cover canonical and opaque forms, invalid segments and maximum length.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-5-consolidate-domain-and-provider-helper-duplication-plan.md`
  summary: Unverified (medium if real). Readiness mapping turns a provider rate limit into `ProviderUnavailable` for branch-ref-policy configuration and repository-backed creation, but into `ProviderRateLimited` for repository binding, commit and workspace preparation.
  evidence: Identical at baseline 591194c7. `BranchRefPolicyConfigurationService.cs:182` and `RepositoryBackedFolderCreationService.cs:189` fold `ProviderFailureCategory.ProviderRateLimited` into the unavailable arm. `RepositoryBindingService.cs:474/490`, `WorkspaceCommitService.cs:206` and `WorkspacePreparationService.cs:248` map it to `FolderResultCode.ProviderRateLimited`. To settle it, check whether the parity oracle or the canonical error catalog expects `provider_rate_limited` (retry-after guidance) on the first two operations.
  status: done 2026-12-01
  resolution: Mapped `ProviderFailureCategory.ProviderRateLimited` to `FolderResultCode.ProviderRateLimited` in `BranchRefPolicyConfigurationService` and `RepositoryBackedFolderCreationService`, aligning all five readiness-gated services and OpenAPI v2 `429` (`provider_rate_limited`) semantics, with full readiness failure matrix tests. Implementation: 22866cecd561cfb8fe6fb98d61ea30986c2346a8; review follow-up: 37585afdfbf856ff0918228515b46eac7dd50591.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-5-consolidate-domain-and-provider-helper-duplication-plan.md`
  summary: The PD10 v2 hash manifest has 11 more stale digests after 11.5, and the three extracted helper files are outside its hash-bound coverage.
  evidence: `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending.yaml` binds 229 artifacts by SHA-256. 15 digests were stale at baseline 591194c7 and 26 are stale at b79223a0. The 11 new mismatches are `src/Hexalith.Folders/Aggregates/Folder/{BranchRefPolicyConfigurationService,FolderAccessMutationService,FolderCreationService,RepositoryBackedFolderCreationService,RepositoryBindingService,WorkspaceCommitService,WorkspaceFileMutationService,WorkspaceLockAcquisitionService,WorkspaceLockReleaseService,WorkspacePreparationService}.cs` and `src/Hexalith.Folders/Aggregates/Organization/ConfigureProviderBindingService.cs`. `Pd10ConformanceSetTests.ManifestBindsEveryListedCandidateArtifactAndOrderedSetDigest` and `GeneratorReproducesTheCommittedManifestByteForByte` (Contracts.Tests) fail on them. The requalification must also add `src/Hexalith.Folders/Aggregates/Folder/FolderAuthorizationResultMapper.cs`, `src/Hexalith.Folders/Authorization/ClientTenantValues.cs` and `src/Hexalith.Folders/Aggregates/StreamNameSegment.cs` to `scripts/pd10-v2-story-owned-paths.txt`. Otherwise the Folder authorization mapping and the stream-segment grammar fall outside the candidate's hash-bound set. Chunk 2 of the 11.5 review (legacy hashing and providers) may add more entries. CI does not reach the gate today, because the contract-spine build fails on CS0234 (EventStore `Content` namespace).
  deferral_reason: The manifest is requalification evidence still awaiting A6b approval. Regenerate it once, at the Story 12.2/1.17 requalification, not from an 11.5 refactor, which would also absorb 15 unrelated stale entries.
  status: done 2026-12-04
  resolution: The active pending source-requalification manifest binds all current compile inputs, including the three extracted helpers, and its generator reproduces it byte-for-byte. Historical manifests and approval status are unchanged.

## Deferred from: code review of spec-11-5-consolidate-domain-and-provider-helper-duplication.md (2026-10-23, chunk 2 hashing and providers)

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-5-consolidate-domain-and-provider-helper-duplication-plan.md`
  summary: `src/Hexalith.Folders/Hashing/LengthPrefixedHash.cs` now holds the encoding behind `FolderCommandValidator`'s PD10-bound idempotency fingerprints and persisted IDs, but it is outside the PD10 v2 hash-bound set.
  evidence: `src/Hexalith.Folders/Aggregates/Folder/FolderCommandValidator.cs` is listed in `scripts/pd10-v2-story-owned-paths.txt` and bound in `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending.yaml`. Story 11.5 moved all 131 of its encoding calls (idempotency and decision fingerprints, `repository_binding_*`, `workspace_lock_*`, `lock_proof_*`, `reconcile_*`) to `LengthPrefixedHash`, which is not listed. Chunk 2 adds no new stale digest: the validator's digest was already stale at baseline 591194c7 (manifest `865c2c54…`, baseline `81930495…`), and no other chunk-2 file is an owned path. The requalification must add this path alongside the three chunk-1 helpers (`FolderAuthorizationResultMapper.cs`, `ClientTenantValues.cs`, `StreamNameSegment.cs`).
  deferral_reason: Same root cause and decision as the chunk-1 PD10 entry. Regenerate the manifest once, at the Story 12.2/1.17 requalification.
  status: done 2026-12-04
  resolution: `LengthPrefixedHash.cs` is in the story-owned path list and byte-bound by the active pending source-requalification manifest. Historical approval evidence was not rewritten.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-5-consolidate-domain-and-provider-helper-duplication-plan.md`
  summary: Unverified (medium if real). Both providers now share identical guards, but they apply different guards to the same contract fields, so equal inputs can pass one provider and fail the other.
  evidence: Pre-existing and preserved byte-for-byte by 11.5, as its spec requires. GitHub checks operation `IdempotencyKey` with `ProviderAdapterGuards.IsSafeOpaqueValue` (≤512 chars, broad charset; `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.Operations.cs:975,1026`), while Forgejo uses `IsSafeOperationReference` (≤128 chars, `[A-Za-z0-9-_.:]`; `src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.Operations.cs:764,828`). Within Forgejo, the repository admission checks `PriorOperationReference`/`PriorReconciliationReference` with `IsSafeOpaqueValue` (`src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs:914,929`), while its operations partial and both GitHub partials use `IsSafeOperationReference`. No production code builds `ProviderFileMutationRequest`/`ProviderCommitRequest` today (only `src/Hexalith.Folders.Testing`), so this is unreachable until the data plane is wired (Epic 12). To settle it, check whether the key handed to providers is the domain `IdempotencyKey` (`FolderCommandValidator.IsSafeEvidenceIdentifier`, up to 256 chars). If so, keys of 129–256 chars pass GitHub and fail Forgejo with `forgejo_change_set_malformed` (and `forgejo_commit_intent_malformed` on commit). Owner: provider correctness, not a helper-consolidation story.
  status: done 2026-12-01
  resolution: Aligned `ForgejoProvider.Operations` to validate operation `IdempotencyKey` via `ProviderAdapterGuards.IsSafeOpaqueValue` (matching `GitHubProvider` and admitting 129–256 char domain keys) and aligned `ForgejoProvider` repository replay `PriorOperationReference`/`PriorReconciliationReference` to `ProviderAdapterGuards.IsSafeOperationReference` (matching `GitHubProvider` and operation-level guards), with cross-provider boundary tests. Implementation: 20089b613d62a0b2416f4e065b7ab3d0ea5dd6f0; review follow-up: 37585afdfbf856ff0918228515b46eac7dd50591.

## Deferred from: code review of spec-11-5-consolidate-domain-and-provider-helper-duplication.md (2026-10-23, chunk 3 tests)

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-5-consolidate-domain-and-provider-helper-duplication-plan.md`
  summary: The GitHub canonical domain vectors lack `hxf-github:v1:created-commit`, a domain GitHub uses in production.
  evidence: Pre-existing. `tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubCanonicalEvidenceTests.cs:26-46` pins 19 purposes, while `src/Hexalith.Folders/Providers/GitHub` uses 20 distinct `hxf-github:v1:*` domains; `created-commit` is the only one missing. 11.5 left the suite untouched ("keep GitHub vectors"). The fix is one `InlineData` row whose digest is computed against the baseline encoder. The Forgejo suite copied this list, which is how it lost the domain too (an 11.5 chunk-3 patch item).
  status: done 2026-11-25
  resolution: Added a created-commit golden vector derived from the established ASCII domain and canonical field encoding.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-11-5-consolidate-domain-and-provider-helper-duplication-plan.md`
  summary: `Hexalith.Folders.Tests` never runs in CI, so the 11.5 golden vectors, boundary rows and dependency guards protect only local source-reference runs.
  evidence: Pre-existing. `.github/workflows/ci.yml:35-37` lists `tests/Hexalith.Folders.Tests` under `unit-test-projects`, and `tests/tools/run-baseline-ci-gates.ps1:26` runs it in `folders-specialized-gates`. Both jobs fail at `Build` with CS0234 ("'Content' does not exist in the namespace 'Hexalith.EventStore.DomainService'") plus CS0246 in `src/Hexalith.Folders.Server/Content/*.cs`, `FolderDomainProcessor*.cs` and `Foldersd*.cs`. Observed at baseline 591194c7, at 2d0e1b83 (run 39947243029: "Tier 1 Microsoft.Testing.Platform did not report a failure count", no `.trx` uploaded) and at b1a25ea8. A regression in `LengthPrefixedHash`, the canonical writers or the provider guards therefore produces no new CI signal. Distinct from HXF-OPS-001, the submodule-init red.
  deferral_reason: Fixing it needs the EventStore dependency/pin that provides the `Content` namespace, and the 11.5 spec forbids dependency and pin changes. Owner: the CI/EventStore package-pin work. No story in sprint-status or epics names this CS0234 today, so it needs an owner.
  status: done 2026-12-04
  resolution: The configured `after-unit-tests` action runs `Hexalith.Folders.Tests`, and the current source graph builds with the EventStore Content types and passes the runnable Core suite.

## Deferred from: code review of spec-11-5-complete-review-regressions.md (2026-10-23, follow-up chunk-3 patch completion)

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-11-5-complete-review-regressions.md`
  summary: `MutateWorkspaceFile` appends its optional fields without presence markers, so different commands can share an idempotency fingerprint (medium).
  evidence: Pre-existing; identical at baseline 591194c7 (`src/Hexalith.Folders/Aggregates/Folder/FolderCommandValidator.cs:527-530`). `ExpectedLockFence` and `ExpectedFileVersion` are both appended as bare invariant integers only when present, so `{fence: 7, version: null}` and `{fence: null, version: 7}` fingerprint identically. An idempotency-key retry that changes which concurrency expectation it carries is treated as a replay instead of a conflict. The new golden vector (`tests/Hexalith.Folders.Tests/Helpers/LegacyFingerprintCompatibilityTests.cs:92`) sets all four optional fields, so it neither shows nor pins this.
  deferral_reason: 11.5 forbids changing fingerprint bytes, and any fix changes persisted fingerprints, so it needs a versioned-fingerprint decision (owner: the story that next versions `FolderCommandValidator` fingerprints, e.g. 11.8 or 11.12). Prerequisite for any fix: first pin golden vectors for the absent-optional, `add` (owner skipped) and `remove` (content hash skipped) branches, which the follow-up's R5/R6 rejection left unpinned.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-11-6-consolidate-cli-mcp-adapter-core-and-secure-bearer-transport.md`
  summary: Investigate metadata-only serialization of dictionary and JToken entries in legacy adapter results.
  evidence: Story 11.6 review reproduced contentBytes/inlineContent dictionary keys surviving both the original reflected-property filters and the shared resolver. This inherited representation gap needs reachable-result analysis and an explicit compatibility decision before broadening filtering; no serializer policy is changed by the extraction.
  status: done 2026-11-25
  resolution: The shared CLI and MCP serializer filters the existing content field names from emitted dictionaries and JSON objects, including entries inside arrays. Regression coverage verifies that benign metadata and input objects are preserved.

- source_spec: `spec-1-17-restore-published-content-package-and-golden-lifecycle.md`
  summary: Restore explicit checked-in generation equality, canonical CLI/MCP error mappings and metadata-only evidence guidance in the compiled Epic 1 context.
  evidence: Review B1/B2/B3 verified these concrete constraints were omitted during cache regeneration while canonical contracts and gates remain intact; workflow routes agent-context changes to deferred work.
  status: done 2026-11-25
  resolution: The compiled Epic 1 context requires zero-diff SDK regeneration, records CLI exits 73 and 77 with their MCP failure kinds, and applies metadata-only exclusions to verification evidence.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-1-17-complete-pd10-v2-migration-and-closure.md`
  summary: Measure production namespace-read latency after per-entry fresh authority checks (medium impact, unverified).
  evidence: Each eligible namespace binding now requires a fresh authority round trip within the existing two-second request deadline. No representative namespace-size and dependency-latency measurement is available; validate with the qualified hosted dependency graph before claiming operational performance readiness. Keep the security fence intact; no measured timeout regression is claimed.

- source_spec: `spec-five-deferred-governance-inputs.md`
  summary: Validate OpenAPI operation-ID scalar types in the governance parity loader.
  evidence: Independent review reproduced !!int 123 and !!bool true being accepted as operation IDs. The baseline RequiredScalar loader also accepts those typed scalars; DW-248 addresses missing/null/malformed declaration shapes, while full scalar type validation remains inherited work. Preserve explicitly tagged and quoted strings when correcting it.
  status: done 2026-10-28
  resolution: OpenAPI operation IDs must resolve to YAML 1.2 core strings; explicit non-string/custom tags and plain null/boolean/numeric values fail with bounded drift. Quoted, !!str and non-specific ! strings remain valid. See spec-five-deferred-yaml-governance.md.

- source_spec: `spec-five-deferred-governance-inputs.md`
  summary: Validate OpenAPI path keys and method-key shapes before governance parity enumeration.
  evidence: The baseline and current loader skip non-scalar method keys and never validate path-key syntax, so malformed key mappings can be omitted from operation enumeration. Follow-up should distinguish permitted path extensions from invalid path/method keys with bounded prerequisite-drift diagnostics.
  status: done 2026-10-28
  resolution: Enumeration validates scalar string keys, leading-slash paths, lowercase HTTP methods and permitted path metadata/non-empty x- extensions before counting operations. Invalid keys fail with bounded drift instead of being silently skipped. See spec-five-deferred-yaml-governance.md.

- source_spec: `spec-five-deferred-governance-inputs.md`
  summary: Remove raw YAML parser inner exceptions from governance input diagnostics.
  evidence: LoadYamlStream still attaches YamlException to its bounded InvalidOperationException, allowing test runners to print parser detail. This behavior predates DW-248 and affects every governance YAML consumer. Add malformed-file coverage of complete exception output when hardening the shared loader.
  status: done 2026-10-28
  resolution: Malformed YAML rethrows only a bounded prerequisite-drift diagnostic without the parser inner exception. File-level undefined-alias, malformed-sequence and duplicate-key regressions inspect complete exception output for input-marker leakage. See spec-five-deferred-yaml-governance.md.


- source_spec: `spec-five-deferred-yaml-governance.md`
  summary: Normalize string-tagged structural YAML keys during governance required-field and reference lookups.
  evidence: Independent review reproduced valid !!str paths and !!str operationId keys being rejected, while !!str $ref bypasses the unsupported-reference check. Required-key dictionary lookups behave identically at baseline 8272bc5071c5b7ee8f2a971130372dd160e14771; path/method key validation and operation-ID value typing do not alter those inherited lookups. Follow-up should compare resolved string meaning consistently and retain bounded diagnostics.
  status: done 2026-10-28
  resolution: OpenAPI structural mappings use resolved string keys, admit quoted/!!str/non-specific string keys, reject semantically duplicate keys and detect tagged $ref declarations with bounded drift. Shared non-OpenAPI lookup semantics are unchanged. See spec-five-deferred-yaml-shapes.md.

- source_spec: `spec-five-deferred-yaml-governance.md`
  summary: Validate collection tags as well as representation-node kinds in governance OpenAPI input loading.
  evidence: Independent review reproduced paths: !!str { /synthetic: { get: { operationId: Hidden } } } and get: !!str { operationId: Hidden } being accepted because collection admission checks only YamlMappingNode. The same checks exist at baseline 8272bc5071c5b7ee8f2a971130372dd160e14771. Follow-up should reject incompatible collection tags with bounded diagnostics while preserving standard mapping tags.
  status: done 2026-10-28
  resolution: Root, paths, path-item and operation mappings require compatible map tags as well as node kinds. Metadata sequences likewise require compatible seq tags. Standard and non-specific tags remain valid; incompatible/custom structural collection tags fail with bounded drift. See spec-five-deferred-yaml-shapes.md.

- source_spec: `spec-five-deferred-yaml-governance.md`
  summary: Validate the value shapes of known OpenAPI path-item metadata in a dedicated schema-validation follow-up.
  evidence: Independent review reproduced summary: { operationId: Hidden } being ignored beside a valid operation. The baseline also skips metadata values, and this change deliberately validates enumeration keys and operation declarations only. Documentation now states that summary, description, parameters and servers are skipped during enumeration. Follow-up can enforce string/sequence metadata shapes without treating nested metadata as operations.
  status: done 2026-10-28
  resolution: Path summary/description require YAML strings, including empty or explicitly tagged strings, while parameters/servers require compatible sequences. Malformed immediate value shapes produce openapi-path-metadata-invalid; extensions remain unrestricted. Nested Parameter/Server schema validation is outside this shape check. See spec-five-deferred-yaml-shapes.md.

- source_spec: `spec-five-deferred-yaml-shapes.md`
  summary: Apply optional review-date validation to the dedicated C7 approval evaluator before C7 starts declaring review_by.
  evidence: Independent review confirmed that ApprovalBackedCriteriaCarryExactHistoricalApprovalRecords excludes C7 and EvaluateC7DecisionEvidence never inspects review_by, so adding a malformed/expired C7 date would currently be ignored. This is inherited and C7 currently declares no review_by. The generic-evaluator fix preserves its scope; consolidate or invoke the bounded optional-date check from both routes in a follow-up without changing approved evidence.
  status: done 2026-11-22
  resolution: C7 uses the shared optional date check alongside its exact approval checks. Regressions cover absent, future, stale, malformed, and duplicate fields. See spec-five-deferred-governance-prerequisites.md.

- source_spec: `spec-five-deferred-yaml-shapes.md`
  summary: Bound governance YAML parser argument errors for invalid Unicode code points.
  evidence: Independent review reproduced a file containing value: "\UFFFFFFFF" escaping LoadYamlStream as ArgumentOutOfRangeException with parser detail. The inherited loader catches only YamlException; SafetyInvariantGateTests already catches ArgumentException for the same parser path. Add a file-backed regression and bounded conversion in the governance loader; this is separate from structural-key and collection-shape validation.
  status: done 2026-11-22
  resolution: Invalid Unicode escapes produce the bounded `yaml-malformed` diagnostic. File-backed regressions cover an out-of-range code point and an isolated surrogate. See spec-five-deferred-governance-prerequisites.md.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-1-17-qualify-platform-hosted-reference-graph.md`
  summary: Restore package-only CI evaluation for the concurrent Folders AppHost.Tests Tenants project reference.
  evidence: Review confirmed the new Tenants ProjectReference remains present with Configuration=Release and UseNuGetDeps=true. This change was made by concurrent Story 12.2 work, not Story 1.17, and requires that owner to restore the CI dependency boundary.
  status: done 2026-12-04
  resolution: Release package-mode MSBuild evaluation confirms the direct Tenants `ProjectReference` is absent. The catalog fixture builds the selected Tenants host separately using its own package graph.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-1-17-qualify-platform-hosted-reference-graph.md`
  summary: Bind an immutable Platform candidate before release or operational acceptance.
  evidence: The local approval pins Platform HEAD and records a SHA-256 of its working diff, but uncommitted working bytes are mutable after the local probe. The release handoff must identify a stable candidate and requalify if those bytes change.

## Deferred from: Story 1.17 and 12.2 merged-main qualification (2026-11-02)

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-1-17-qualify-platform-hosted-reference-graph.md`
  summary: Align the Folders package catalog with the merged Tenants owner before treating the AppHost catalog model as qualified.
  evidence: `_bmad-output/implementation-artifacts/evidence/story-1-17-merged-main-2026-11-02.json` records the final Release AppHost test-project build failing CS0246 because merged Tenants source uses `RouteCatalogInvocationScope`, which is absent from Folders' package-mode EventStore selection. A temporary source-bound diagnostic target built with zero errors and its app-channel tests passed 3/3, but the combined catalog model was 3/4: `SelectedOwnerCatalogBindsFinalAppIdsAndKeepsAllIntentPolicies` could not read the complete compiled declaration inventory. That target adjustment was removed before merge. The Folders Builds catalog selects EventStore.Aspire 3.132.2, while current Tenants Contracts require the coordinated EventStore 4.0.0 and McpCli 2.0.0 cohort. An ad hoc 4.0.0 override was rejected by the authoritative Builds catalog. Resolve this as a coherent, reviewed dependency migration; keep V1Only, unset T0, and null activation authority.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-durable-repository-backed-round-trip/tickets/story-12-2-durable-projections-and-task-completion-pipeline-plan.md`
  summary: Reconcile the remaining Tenants bootstrap regressions against the merged EventStore and Tenants main commits.
  evidence: `_bmad-output/implementation-artifacts/evidence/story-1-17-merged-main-2026-11-02.json` records the focused Tenants authority suite at 25/25 and the broader bootstrap class at 203/205. The delegated credential claim and configured bootstrap tenant assertions fail. The corresponding tests also fail on the isolated current-main Tenants baseline, with timeouts rather than the merged assertion failures, so the broader class cannot be claimed as qualified.

- source_spec: `_bmad-output/implementation-artifacts/spec-folders-canonical-package-cohort.md`
  summary: Reconcile the approved legacy McpCli Tenants 5.10.0 fixed-system enrollment with the canonical EventStore 4 gateway under a new owner-approved enrollment decision.
  evidence: The baseline executor already forwards fixedTenant=system, while selected baseline EventStore a9317e4b228adfbcdd6686a2f86171b464f34c06 rejects public system; canonical synthetic tests and Folders model qualification do not validate these real legacy operations. Preserve the historical published approval; do not infer operational acceptance from this package cohort.

## Deferred from: code review of spec-12-3-durable-workspace-file-content-store-and-content-read-source.md (2026-11-04, chunk 1 src)

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-3-durable-workspace-file-content-store-and-content-read-source.md`
  summary: A redelivered `MutateFiles` batch whose items all replay is rejected as AppendConflict, unlike single-item replay (unverified medium).
  evidence: `FolderDomainProcessor.ContentBatch.cs:69-74,111-112` at `d6fda13a`. Replayed items return no adapter changes, so `WorkspaceContentBatch.Complete()` throws `ContentConflictException`. This matters only if EventStore re-dispatches an already-appended command id to the processor. Confirm against the Story 12.6 admission and redelivery semantics.
  status: done 2026-12-01
  resolution: Updated `FolderDomainProcessor.ProcessContentBatchAsync` to recognize verified `IsNoOp` idempotent item replays, return a clean empty-event `PayloadDomainResult` when all batch items replay without invoking `contentBatch.Complete()`, enforce 1:1 fresh-item parity on mixed batches, and guard `Enum.IsDefined` on rejection parsing, with regression tests covering all-replay, mixed (both orders), `change`/`remove`, and conflict paths. Implementation: a47038bf5b727420788896b18bd46d2fe0e31cb6; review follow-up: 37585afdfbf856ff0918228515b46eac7dd50591.
- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-3-durable-workspace-file-content-store-and-content-read-source.md`
  summary: An erasure grant on an uncreated folder aggregate could append a `WorkspaceContentErasureAuthorized` event with a null organization id, which would break `OperationalStatusFold` (unverified medium).
  evidence: `FolderDomainProcessor.cs:1317-1339` at `d6fda13a` has no `IsCreated` guard and passes `state.OrganizationId!`. At head 0 with no task and no reference, every other guard passes. Check whether layered authorization admits `manage_folder_access` for a nonexistent folder on a gateway-direct submit.
  status: done 2026-11-25
  resolution: The processor returns a safe FolderNotFound rejection when replay yields no created folder or organization. A zero-head regression checks that no grant is emitted, and the created-folder control checks the organization and the resulting folded grant.
- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-3-durable-workspace-file-content-store-and-content-read-source.md`
  summary: Authoritative context reads replay the full folder stream three times per query with no snapshot, and each fold rebuilds the `ContentPublications` FrozenDictionary per event (O(n²)), all within the 2 s deadline.
  evidence: `AuthoritativeWorkspaceFileContextSource.cs:41,91/100,138` and `FolderStateApply.cs:421-423` at `d6fda13a`. Large folders will degrade to `Timeout`. Deferred because the remedy needs snapshot-aware reads or head-only rechecks through the platform head/stream-metadata seam, which the Story 12.1 review (2026-10-14) decided to request from EventStore under Model B. The per-event rebuild pattern (`RecordIdempotency`) predates this story.
  status: done 2026-12-01
  resolution: Completed alongside commit `c3b10792` (single stream read + head-only `MatchesHeadAsync` rechecks) by introducing `FolderStateBatchAccumulator` and shared `FolderFileIdentityState.ApplyInto` across `FolderStateApply.ApplyBatch` (including accumulator-backed `FolderStateTransitionView` observation for `WorkspaceContentStateReader` / `WorkspaceContentErasure`), eliminating O(n²) per-event `ContentPublications` and `FileIdentities` `FrozenDictionary` rebuilds and linear max-version scans. Implementation: 4820bd6a3c87624745fd9207687b604e2e8443f0; review follow-up: ebf61e7448285ba2ec508d83ea866207cdc4996f.
- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-3-durable-workspace-file-content-store-and-content-read-source.md`
  summary: Adding `FolderState` members (content publications, grants, references, lock fence) changes the operational checkpoint integrity digest, so checkpoints written before a deploy fail as "Malformed operational checkpoint; complete source rebuild required".
  evidence: `OperationalStatusIntegrity.cs:10-24` hashes the full serialized `FolderState`, and `OperationalStatusProjectionWriter.cs:123-124` throws. The design predates this story; any `FolderState` addition does this. Deferred to checkpoint schema versioning in Story 12.2 durable projections. No production checkpoints exist yet.
  status: done 2026-12-04
  resolution: Schema 1 and 2 verify exact historical digests only when omitted state members have their default semantics. Current digests are unchanged and the existing complete-source rebuild is still required before live delivery can resume from an older checkpoint.
  verification_note: All 10 legacy checkpoint cases passed, including a frozen raw SDK row and rejection of changed or nonhistorical shapes. The Debug/source Core build passed with zero warnings and errors.

## Deferred from: code review of spec-5-12-declare-folders-operations-in-decorated-mcpcli-contracts.md (2026-11-10)

- source_spec: `_bmad-output/initiative-folders/tickets/epic-cross-surface-workflow-parity/tickets/story-5-12-declare-folders-operations-in-decorated-mcpcli-contracts-plan.md`
  summary: No automated path runs the McpCli catalog builder, `SchemaDeriver` or `DescriptionLinter` over Folders.Contracts, so an operation that McpCli drops at runtime (for example through `invalid_example` or `invalid_schema`) leaves every Folders gate green.
  evidence: Folders tests only reproduce the catalog rules by reflection, and `grep CatalogBuilder|SchemaDeriver` over Folders `tests/`/`src/` finds no caller. The "41 operations, zero diagnostics" claim rests on the one-off `/tmp/folders-5-12-review-real-core-probe.log`. Deferred because McpCli Core is not a consumable package, and the 5.12 Design Notes assign runtime catalog gates to McpCli enrollment (Story 6.1). Enrollment should also cover the 8 expected `payload_paging_member` lint findings.
- source_spec: `_bmad-output/initiative-folders/tickets/epic-cross-surface-workflow-parity/tickets/story-5-12-declare-folders-operations-in-decorated-mcpcli-contracts-plan.md`
  summary: Spine `x-hexalith-sensitive-metadata-tier: tenant_sensitive` request annotations (for example `defaultRef`, branch-pattern items, `displayName`, `commitMessageClassification`) cannot be carried by the decorated declarations (unverified medium).
  evidence: `Hexalith.McpCli.Abstractions` (`HexalithCommand`, `HexalithQuery`, `HexalithIdentifier`, `HexalithModule`) has no sensitivity or redaction marker, and the drift gate never compares `x-hexalith-*` annotations. To settle it, check whether McpCli heads echo or log request payload members in CLI output, MCP results or telemetry. If they do, request a generic McpCli redaction capability. Folders cannot fix this locally.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-cross-surface-workflow-parity/tickets/story-5-12-declare-folders-operations-in-decorated-mcpcli-contracts-plan.md`
  summary: Runtime acceptance of all 41 Folders operations remains a McpCli enrollment check, including invalid-example rejection and exact approved lint findings.
  evidence: Fresh verification-gap review found no Core caller in Folders src/tests or Folders Contracts enrollment tests in McpCli. A declaration Example of {} leaves local reflected-shape tests unchanged but CatalogBuilder rejects the missing required fields and drops that operation. This supplements the existing runtime-catalog deferral; its owner and scope remain McpCli enrollment (Story 6.1), not local admission or a Core package dependency.

## Deferred from: code review of spec-5-12-declare-folders-operations-in-decorated-mcpcli-contracts.md (2026-11-11)

- source_spec: `_bmad-output/initiative-folders/tickets/epic-cross-surface-workflow-parity/tickets/story-5-12-declare-folders-operations-in-decorated-mcpcli-contracts-plan.md`
  summary: The new Story 5.13/5.14 handoff obligations recorded by 5.12 are not in those stories' acceptance criteria.
  evidence: `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md:2258` (Story 5.13) does not name the translation of all 13 Command payloads (`docs/contract/mcpcli-folders-operation-declarations.md` command-payload-translation table), wire-type `effect` derivation (E2), discriminator supply or `auditMetadataKeys` uniqueness. `epics.md:2285` (Story 5.14) does not name the Q13/Q35 reserved-actor derivation or the ReadFileRange `endOffset` window. Neither story cites the decision record. Deferred because the fix edits other planning specs; carry these items into the 5.13/5.14 specs when they are created (both are backlog).
  status: done 2026-12-02
  resolution: Updated Stories 5.13 and 5.14 in `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md` to cite `docs/contract/mcpcli-folders-operation-declarations.md` and record Given/When/Then acceptance criteria for all 13 command payload translations, schema discriminators, `auditMetadataKeys` uniqueness, `C08`/`C13` wire-type `effect` derivation, `C10` decoded inline byte limit (`<= 262144`), explicit JSON `null` rejection on non-`byteLength` optional properties, `Q13`/`Q35` reserved-actor derivation, and `Q32` `ReadFileRange` `endOffset` window validation without touching NFR1–NFR73. Implementation: 68cb1aca4acfe0e360eade7a88f46c9be3b28bbe; review follow-up: b8c7ada9181f46a406b95f2ad76092130a667dae.

## Deferred from: code review of spec-5-12-declare-folders-operations-in-decorated-mcpcli-contracts.md (2026-11-11, follow-up build review of b80c5c00)

- source_spec: `_bmad-output/initiative-folders/tickets/epic-cross-surface-workflow-parity/tickets/story-5-12-declare-folders-operations-in-decorated-mcpcli-contracts-plan.md`
  summary: Four handoff obligations added by the 5.12 follow-up build are not in any downstream story's acceptance criteria; this supplements the 2026-11-11 entry above.
  evidence: `docs/contract/mcpcli-folders-operation-declarations.md` now assigns (1) `task-extension-profile` to McpCli 5.8/6.1 vectors and Folders 5.10/5.11 parity setup (caller profile allowlists `taskId` for all 13 Commands; the setter replaces the whole list); (2) payload `TaskId`/`extensions["taskId"]` equality and task-value grammar validation on C03, C09, C10, C11 and C12 to Story 5.13; (3) `tenant-wide-query-aggregate` (Q16 envelope `aggregateId` selection and validation) to Story 5.14; (4) `task-extension-trailing-double-hyphen` to Story 5.13 and the EventStore/Gateway maintainers, with no EventStore story or issue yet. Deferred because carrying them in edits other planning specs; add them when the 5.10/5.11/5.13/5.14 specs are created, and open an EventStore issue for the `--\s*$` extension filter.
- source_spec: `_bmad-output/initiative-folders/tickets/epic-cross-surface-workflow-parity/tickets/story-5-12-declare-folders-operations-in-decorated-mcpcli-contracts-plan.md`
  summary: Five decorated queries describe `limit` only as "The limit." while their `Range(1, 1000)` never reaches the McpCli-exported schema, so agents cannot see the maximum.
  evidence: `src/Hexalith.Folders.Contracts/Queries/GetProviderSupportEvidence.cs:18`, `ListAuditTrail.cs:22`, `ListFolderAclEntries.cs:22`, `ListFolderFiles.cs:27` and `ListOperationTimeline.cs:22` (Q16, Q28, Q29, Q30, Q31). McpCli `SchemaDeriver` ignores DataAnnotations; the same rationale drove the `SearchFolderIndexedFiles.Limit` fix in `b80c5c00`. Pre-existing since `b6338623`; a low, description-only correction for the next Contracts touch.
  status: done 2026-11-25
  resolution: The five Limit descriptions state the inclusive 1–1000 range. The catalog conformance test pairs each exported description with its existing Range attribute.
- source_spec: `_bmad-output/initiative-folders/tickets/epic-cross-surface-workflow-parity/tickets/story-5-12-declare-folders-operations-in-decorated-mcpcli-contracts-plan.md`
  summary: The "Run contract spine gates" step in `.github/workflows/contract-spine.yml:43` has no `timeout-minutes`, and the job has no job-level timeout, so a hung gate script runs to the 360-minute default.
  evidence: The step dates from `1efdb19c` (2026-05-17) and predates Story 5.12; every later gate step sets `timeout-minutes: 15`. The workflow is PD10 SHA-bound, so add the one-line timeout with the 12.2/1.17 reseal.
  status: done 2026-12-01
  resolution: Resolved alongside DW-76 in 89372fa6a7aa50e357f48192d13f0af8a8489c24 (added job-level `timeout-minutes: 60` and step-level `timeout-minutes: 15` on `Run contract spine gates`, pinned in `ContractSpineCiGateTests`).

- source_spec: `spec-five-deferred-governance-prerequisites.md`
  summary: Align the consumer docs gate's pattern manifest boolean check with YAML 1.2.
  evidence: `ConsumerDocsConformanceTests.AssertManifestEntryValid` compares the raw scalar to lowercase `true`. It already rejected `True` and `TRUE` on the baseline and still accepts quoted `true`. The canonical fixture uses lowercase unquoted `true`. Add consumer docs coverage before changing that gate.
  status: done 2026-11-22
  resolution: The consumer docs and governance gates share the YAML 1.2 core boolean reader. Consumer docs tests cover true spellings, tags, false, numeric and quoted values, and duplicate keys. See spec-five-deferred-contract-gate-diagnostics.md.

- source_spec: `spec-five-deferred-sdk-verification.md`
  summary: Verify the helper's embedded self-digest value in the checkout verifier.
  evidence: The existing digest normalization treats any 64-digit hexadecimal declaration and the generation placeholder identically. The checkout verifier can require the expected declared value while preserving the three-argument content check.
  status: done 2026-11-25
  resolution: Checkout verification rejects a wrong embedded digest and the generation placeholder. The normalized three-argument content check retains its behavior. Test coverage changes the digest alone and checks both APIs.

- source_spec: `spec-five-deferred-contract-fixture-verification.md`
  summary: Validate JSON Schema annotations that declare examples inside schema objects.
  evidence: The candidate generator now validates examples attached to file-context media types. Schema-level example annotations need traversal with each subschema's resolution scope and their own regression fixtures.
  status: done 2026-11-27
  resolution: The PD10 generator validates schema example annotations in their owning reference scope. Regression cases cover nested schemas, local references, response headers and unsupported dialects.

- source_spec: `spec-five-deferred-audit-corpus-checks.md`
  summary: Scan decoded YAML artifact keys and values for audit leakage.
  evidence: The existing artifact scan reads OpenAPI and parity YAML as text. Unicode escapes in a quoted YAML scalar need a decoded scan and a quarantined control.
  status: done 2026-11-27
  resolution: The manifest scan checks raw text and decoded YAML keys and scalar values. Quarantined escaped controls verify both OpenAPI and parity artifact channels with bounded diagnostics.

- source_spec: `spec-five-deferred-test-harness.md`
  summary: Align the fixture task header with the Folders HTTP contract.
  evidence: `TestRequestHeaders` emits `X-Task-Id`, but the OpenAPI `TaskId` parameter and Folders server routes use `X-Hexalith-Task-Id`. The fixture test uses the helper constant on both sides. Coordinate the public constant change with fixture consumers and assert the wire name.
  status: done 2026-11-27
  resolution: The HTTP fixture emits X-Hexalith-Task-Id and the test pins the literal wire name. The test guide records the rebuild requirement for direct constant consumers.

- source_spec: `spec-five-deferred-test-harness.md`
  summary: Define how the HTTP fixture helper handles non-ASCII identifiers.
  evidence: The existing fixture validation accepts non-ASCII identifiers. The default HTTP client rejects them during send. Set the wire validation at the HTTP boundary so fixture contexts can also serve non-HTTP tests.
  status: done 2026-11-27
  resolution: HTTP header conversion rejects non-ASCII task, correlation and idempotency identifiers with a value-free diagnostic. Non-HTTP fixtures may still use them.

- source_spec: `spec-five-deferred-test-harness.md`
  summary: Migrate specialized conformance scripts to native Microsoft.Testing.Platform project options.
  evidence: The docs and Dapr policy gates still pass the VSTest logger option. The pinned runner rejects it before execution, so these scripts depend on an extensionless xUnit apphost fallback. Use native result reporting and check the Windows path when migrating the gates.
  status: done 2026-11-27
  resolution: Six gates select their test class through Microsoft.Testing.Platform and require passing named methods from the native xUnit TRX report. Reports use per-run temporary paths and the scripts no longer depend on a platform-specific executable.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-11-25.md`
  summary: Authorization matrix gap G4 still says the action catalog maps 22 actions; it now maps 24.
  evidence: `manage_organization_acl` (administer, commit 47e51c13, 2026-10-12) and `read_task_status` (read, commit 0fa612f1, 2026-10-19) joined `EffectivePermissionsActionCatalog` after the matrix 2.0.0 approval of 2026-09-22. The G4 row in `docs/contract/authorization-matrix.md` is approval-bound, so correcting the count needs the next governed matrix revision. `EffectivePermissionsActionCatalogMatrixGapTests` lists the two additions in `ActionsAddedAfterG4`; fold them into the G4 list when the row changes.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-11-25.md`
  summary: The UI E2E host fixtures serve every stylesheet and `_framework/blazor.web.js` as an empty 200, so all E2E tests except `FolderNavigationInteractionTests` run unstyled and without a Blazor circuit.
  evidence: `AspireConsoleHostFixture` and `PopulatedConsoleHostFixture` boot in the `Test` environment, which does not load the static web assets manifest. The host logs `200 0` for each `_content` and `_framework` asset, and `window.Blazor` stays undefined. The axe contrast, responsive, zoom and keyboard-focus checks therefore measure unstyled prerendered markup. `InteractiveConsoleHostFixture` calls `UseStaticWebAssets` for one test. Turning it on for every fixture changes what the 63 other tests measure, so they need re-validation against styled, interactive pages. The same correction is owed to the documents that present this coverage: `docs/operations/accessibility-ci-gates.md`, `docs/operations/e2e-ci-gates.md`, the E2E README, and the NFR65, NFR68 and NFR69 rows of `docs/exit-criteria/nfr-traceability.md`, which are hash-pinned for the PD6 relock. In that host, Chromium also refuses the loopback circuit WebSocket (`ERR_BLOCKED_BY_LOCAL_NETWORK_ACCESS_CHECKS`), and SignalR falls back to long polling.
  status: done 2026-12-02
  resolution: Enabled `UseStaticWebAssets()` across `AspireConsoleHostFixture` and `PopulatedConsoleHostFixture`, awaited `BlazorCircuit.GotoAndWaitForFirstRenderAsync` across the accessibility, responsive, smoke, and state-label suites to eliminate hydration races, bounded test-host shutdown timeout, added `ConsoleStaticWebAssetsRegressionTests` proving non-empty stylesheets, `_framework/blazor.web.js`, and `window.Blazor` across all four concrete host fixtures (67/67 UI E2E tests passing), and updated `docs/operations/accessibility-ci-gates.md`, `docs/operations/e2e-ci-gates.md`, `tests/Hexalith.Folders.UI.E2E.Tests/README.md`, `tests/README.md`, `_bmad-output/project-context.md`, and NFR65/NFR68/NFR69 notes in `docs/exit-criteria/nfr-traceability.md` (preserving PRD hashes). Implementation: 48655cb997dc86ff59915a46e971f1dd566e18af; review follow-ups: b8c7ada9181f46a406b95f2ad76092130a667dae, 678af4b69e9b0bcd0d2b2f3082defff3a812b119.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-11-25.md`
  summary: The console's `App.razor` links `_content/Hexalith.FrontComposer.Shell/Hexalith.FrontComposer.Shell.styles.css`, which does not exist, so FrontComposer Shell scoped styles may never load.
  evidence: With static web assets served, the E2E host answers that link with 404. The library publishes its scoped bundle as `_content/Hexalith.FrontComposer.Shell/Hexalith.FrontComposer.Shell.bundle.scp.css`, and `App.razor` links neither that file nor the app bundle `Hexalith.Folders.UI.styles.css` that would import it. Unverified in a deployed console: check the browser network log of the running app, then link the app bundle.
  status: done 2026-11-27
  resolution: The console links its generated scoped CSS bundle. The interactive Chromium test confirms that the imported FrontComposer Shell CSS rules load.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-11-25.md`
  summary: Decide whether the Audit, Domain, provider-readiness and OpsConsole endpoints should flag every client-supplied identity value, as the mutation paths do.
  evidence: `FolderClientIdentityValues` keeps the old endpoint behavior: one value per source, the first safe one, and header-only principals. A second `X-Tenant-Id` line carrying a foreign tenant, a foreign value with a control character, or `?principalId=` is therefore never compared with the authenticated identity. `HistoricalMutationAuthorization.ClientControlledValues` records every value under an indexed key, so those requests are flagged there. Neither path takes authority from these values, so the difference only affects mismatch detection. Unverified medium; settle it by deciding the detection rule and checking the endpoint tests against both.
  status: done 2026-11-27
  resolution: Audit, Domain, provider-readiness and operations-console reads compare every supplied tenant and principal value with authenticated claims. Tests cover repeats, blanks, retained malformed values and task-status short-circuiting before tenant access.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-11-25.md`
  summary: `Pd10V2CandidateCompatibilitySeam` keeps a private `ClientControlledValues` that appears to duplicate `HistoricalMutationAuthorization.ClientControlledValues`.
  evidence: Both build `{source}[{index}]` keys over every header or query value for the same source tuples. `WorkspaceOperationEvidence` already calls the `HistoricalMutationAuthorization` copy. The seam could do the same once a diff confirms the bodies match.
  status: done 2026-11-27
  resolution: The v2 seam uses the existing mutation comparison collector. Eight integration cases verify repeated identities across folder- and tenant-scoped operations.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-12-1-eventstore-backed-folder-repository-and-replay.md`
  summary: Compare production tenant-access projection sizes and event growth with the deployed Dapr and state-store limits.
  evidence: The disposable capacity probe confirmed that a 15,000-message synthetic row exceeds the default 4 MiB transport ceiling and preserves the previous state. Deployment-specific limits and aggregate tenant event volumes are needed to estimate operational headroom.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-11-25-3.md`
  summary: Make the operational-status capacity regression deterministic during concurrent catch-up.
  evidence: The complete core run failed the 10,001-position case once with OperationalStatusUnavailableException from RequireCurrentViewsAsync while two writers caught up the same rejection. A serialized rerun of OperationalStatusCapacityTests passed all nine cases. Reproduce the checkpoint and lifecycle-view read interleaving under two authorized writers before changing the SDK or the fail-closed contract.
  status: done 2026-11-27
  resolution: A competing writer completes the pending rejection between the first writer’s checkpoint and lifecycle reads. The test verifies an indeterminate result, successful same-dispatch redelivery, an empty journal and one durable checkpoint advance.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-durable-repository-backed-round-trip/tickets/story-12-2-durable-projections-and-task-completion-pipeline-plan.md`
  summary: Translate Polly `TimeoutRejectedException` from the bounded gateway client into the documented 503 `gateway-timeout` `EventStoreGatewayException`.
  evidence: `EventStoreGatewayClient.SendTranslatingAsync` catches only `HttpRequestException` and `TaskCanceledException`. A command still running when the 30 s total budget ends raises a raw Polly exception, as the inherited pipeline already did. Live candidate-1 hit this twice on a single attempt of about 28 s.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-durable-repository-backed-round-trip/tickets/story-12-2-durable-projections-and-task-completion-pipeline-plan.md`
  summary: Decide how the gateway client's 30 s single-attempt budget relates to the gateway's own command budget.
  evidence: A gateway command slower than 30 s is abandoned while it keeps running, and a caller retry with the same key can then meet the duplicate Pending 202. Domain queries size their pipeline from `InvocationTimeoutSeconds`; gateway commands have no equivalent. Unverified medium; settle it by measuring the server-side command bound and choosing the client budget against it.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-durable-repository-backed-round-trip/tickets/story-12-2-durable-projections-and-task-completion-pipeline-plan.md`
  summary: Stop transport retries of gateway command POSTs after an ambiguous post-send connection failure.
  evidence: The standard retry handles `HttpRequestException` whether or not the body reached the gateway. A connection reset during execution resubmits the same idempotency key, which can meet Pending (202). This is pre-existing and unchanged by the bounded policy; settle it with a retry predicate limited to pre-send connection errors, while still retrying early 503s.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-durable-repository-backed-round-trip/tickets/story-12-2-durable-projections-and-task-completion-pipeline-plan.md`
  summary: Cap or ignore a `Retry-After` that consumes the whole gateway client budget.
  evidence: The gateway's sidecar-unavailable 503 sends `Retry-After: 30`, equal to the 30 s total budget, so the retry never runs and the caller gets a total timeout instead of the 503. The inherited pipeline behaved the same.

- source_spec: `_bmad-output/initiative-folders/tickets/epic-durable-repository-backed-round-trip/tickets/story-12-2-durable-projections-and-task-completion-pipeline-plan.md`
  summary: Apply the single-attempt gateway command policy to hosts that register `AddEventStoreGatewayClient` without `AddEventStoreDomainService`.
  evidence: Only domain-service hosts receive the bounded gateway policy. The EventStore samples keep the inherited 10 s attempt and retries. They send no idempotency key today, so the Pending 202 cannot arise there, but resubmission remains possible.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-5-13-admit-and-authorize-gateway-dispatched-folders-commands.md`
  summary: Reconcile ConfigureProviderBinding (C05) 16-128 char providerFamilyRef contract grammar with OrganizationProviderBindingCommandValidator.SupportedProviderKinds (6-12 chars).
  evidence: Story 5.12 ConfigureProviderBinding.cs enforces OpaqueIdentifier (16..128) on providerFamilyRef while pre-existing OrganizationProviderBindingCommandValidator.SupportedProviderKinds only accepts short provider family tokens (github, forgejo, gitlab, bitbucket, azure-devops).
- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-5-13-admit-and-authorize-gateway-dispatched-folders-commands.md`
  summary: Add C05, C06, C08, and C13 to FolderDomainProcessor.CommandTypeClassification and FolderCommandRejected.NormalizeCommandTypeForRejection.
  evidence: Pre-existing switch/whitelist tables in FolderDomainProcessor.cs:1642 and FolderCommandRejected.cs:135 omit ConfigureProviderBinding, CreateFolder, GrantFolderAccess, and RevokeFolderAccess, recording command.type=unsupported_command in process telemetry.
  status: done 2026-11-30
  resolution: All four decorated command types have explicit telemetry and rejection classifications, with processor coverage for recognized and unsupported commands. Implementation: 86f50181194a05acf879ff54b219fec014744106. Ledger reference: L3441 at 7db7dbc5a0f48a8e209bab76683971cd4329a14b.
- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-5-13-admit-and-authorize-gateway-dispatched-folders-commands.md`
  summary: Reconcile FolderCommandValidator.MaxDisplayNameLength (128) with v2 Contracts FolderMetadata.DisplayName (160) and forward ParentFolderId, MetadataClass, and CommitWorkspace.AuditMetadataKeys into domain requests.
  evidence: Pre-existing FolderCommandValidator.cs:16 enforces 128 chars for CreateFolder/CreateRepositoryBackedFolder while v2 Contracts allows 160 chars, and pre-existing FolderDomainProcessor calls omit ParentFolderId, MetadataClass, and AuditMetadataKeys when constructing domain service requests.
  status: done 2026-12-01
  resolution: Reconciled `FolderCommandValidator.MaxDisplayNameLength` to 160 across `CreateFolder` and `CreateRepositoryBackedFolder`, forwarded optional `ParentFolderId`, `MetadataClass`, and `CommitWorkspace.AuditMetadataKeys` from `FolderDomainProcessor` through domain requests, commands, validators, events, execution requests (normalizing empty `AuditMetadataKeys` to `null`), and `FolderState` (`WhenWritingNull` preserving legacy fingerprints and operational integrity digests when omitted). Implementation: 2215a5d83c14733708bdbf2631258ba0e2f3c2ae; review follow-up: ebf61e7448285ba2ec508d83ea866207cdc4996f.
- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-5-13-admit-and-authorize-gateway-dispatched-folders-commands.md`
  summary: Address FolderAclContract.DeriveAclEntryId Base64Url length overflow (>128 chars) for valid 80-128 char opaque subjectRef values on GrantFolderAccess/RevokeFolderAccess.
  evidence: Pre-existing FolderAclContract.DeriveAclEntryId encodes {kind}|{principalId}|{permissionLevel} with Base64Url, exceeding the 128-char AclEntryId contract bound when principalId is 80-128 chars.
  status: done 2026-12-01
  resolution: Capped `FolderAclContract.DeriveAclEntryId` and its `FolderAccessIdempotencyIntent.DeriveAclEntryId` mirror to 128 characters by preserving exact Base64Url when <= 128 chars (<= 96 UTF-8 bytes) and falling back deterministically to `acl_{sha256_lower_hex}` (68 chars, provably disjoint from valid UTF-8 Base64Url outputs), added null/whitespace and `'|'` delimiter guards, and verified domain/admission/process/HTTP round-trips for 128-char `subjectRef` values. Implementation: 786ea59063a9bbe1381c91acd7a766331e32b8b4; review follow-up: d5560502742544fa87cbbb67e8b7f0f07243806c.
- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-5-14-serve-folders-reads-through-gateway-query-handlers.md`
  summary: Implement Gateway IDomainQueryHandler registrations and verified-caller bridging for the 5 live file-context queries (Q07 GetFolderFileMetadata, Q27 GlobFolderFiles, Q30 ListFolderFiles, Q32 ReadFileRange, Q33 SearchFolderFiles), including Q32 range-window validation and the HXF-MCP-001 vs V06 content read-back decision.
  evidence: Split from Story 5.14 during Step 2 scope gate so the primary spec stays within the 900-1600 token target and delivers the core /query pipeline plus all 17 durable projection and provider queries first.
- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-5-14-serve-folders-reads-through-gateway-query-handlers.md`
  summary: Implement Gateway IDomainQueryHandler registrations for the 6 residual InMemory-backed queries (Q01 GetAuditRecord, Q11 GetOperationTimelineEntry, Q16 GetProviderSupportEvidence, Q26 GetWorkspaceTransitionEvidence, Q28 ListAuditTrail, Q31 ListOperationTimeline), including Q16 tenant-wide aggregateId scope validation and durable projection alignment.
  evidence: Split from Story 5.14 during Step 2 scope gate because these 6 queries still lack EventStore-backed read models (e.g., Q26 depends on backlog Story 4.18) and separating them keeps the primary spec within the 900-1600 token target.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-5-14-serve-folders-reads-through-gateway-query-handlers.md`
  summary: Enroll the 17 public Folders query wire types in the Platform-owned EventStore Gateway.
  evidence: The Platform catalog bootstrap configures originating query authority for Conversations but does not yet list Folders. The Folders-owned Gateway derives its own enrollment. Qualify signed dispatch through the Platform composition before McpCli enrollment.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-5-14-serve-folders-reads-through-gateway-query-handlers.md`
  summary: Derive the reserved provider actor in the generic McpCli path for Q13 and Q35.
  evidence: The Folders callback accepts only the exact reserved actor derived from the provider reference, but the generic aggregate accessor reads the raw payload reference and rejects an explicit override. The fix belongs to the external enrollment or generic routing owner.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-5-14-serve-folders-reads-through-gateway-query-handlers.md`
  summary: Preserve and validate the original paging inputs for enrolled queries at EventStore ingress.
  evidence: EventStore normalizes empty paging and blank cursors before dispatch. The Folders callback rejects these values when present, but cannot observe input removed before the envelope is signed.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-5-14-serve-folders-reads-through-gateway-query-handlers.md`
  summary: Reject the incoming Idempotency-Key on read ingress in EventStore Gateway.
  evidence: The Gateway creates a separate POST /query callback without the incoming Idempotency-Key header. The signed Folders receiver rejects the header if present; the Gateway owns validation of its own input.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-5-14-serve-folders-reads-through-gateway-query-handlers.md`
  summary: Map ReadModelUnavailable to retryable query transport errors in EventStore.
  evidence: The installed SubmitQueryHandler maps the callback sentinel to a generic internal error. The Folders Gateway handles the exact Folders sentinel locally, while shared Platform Gateway hosts need the owner-provided mapping.

## Deferred from: code review of spec-5-14-serve-folders-reads-through-gateway-query-handlers (2026-11-27)

- Public EventStore Gateway ingress drops incoming `Idempotency-Key` header before calling `/query` (`src/Hexalith.Folders.Server/Queries/GatewayQueryExecutionSupport.cs:108-109`): `Hexalith.EventStore`'s `QueriesController` constructs a separate Dapr `/query` callback without forwarding or rejecting incoming `Idempotency-Key` headers; owned by `references/Hexalith.EventStore` (out of scope under Spec Never #1, confirming the existing Story 5.14 EventStore ingress deferral above).

## Deferred from Story 5.14 Gateway query review corrections

- source_spec: `_bmad-output/initiative-folders/tickets/epic-cross-surface-workflow-parity/tickets/story-5-14-serve-folders-reads-through-gateway-query-handlers-plan.md`
  summary: Bound initial Gateway context-search hydration to the same budget as continuation probing.
  evidence: The original `ContextSearchQueryHandler.HandleCoreAsync` uses the request token for first-page hydration. A slow first-page bridge can outlast the context-search budget before the continuation deadline is evaluated.
  status: done 2026-11-30
  resolution: Initial search, hydration, and continuation share one bounded Gateway search. The review follow-up 713de55f48425d76d4c9d1874b093210429d21aa adds monotonic budget checks and a stalled-source regression. Implementation: 4a5e3add580eff6a0623c3d097dae980f27ee89f. Ledger reference: L3483 at 7db7dbc5a0f48a8e209bab76683971cd4329a14b.
- source_spec: `_bmad-output/initiative-folders/tickets/epic-cross-surface-workflow-parity/tickets/story-5-14-serve-folders-reads-through-gateway-query-handlers-plan.md`
  summary: Measure Q34 byte limits against its final serialized callback payload.
  evidence: The original `EstimateResponseBytes` measures the core shape before Gateway JSON omission and redaction. Near the one-megabyte boundary the reported size and rejection threshold can differ from the emitted wire shape.
  status: done 2026-11-30
  resolution: Q34 reports its final redacted UTF-8 byte count and rejects payloads above 1,048,576 bytes. The signed boundary and the review follow-up 713de55f48425d76d4c9d1874b093210429d21aa verify final-size and redaction ordering. Implementation: 7b7066c14d80afe62a667ed36641e4603ab47118. Ledger reference: L3486 at 7db7dbc5a0f48a8e209bab76683971cd4329a14b.
- source_spec: `_bmad-output/initiative-folders/tickets/epic-cross-surface-workflow-parity/tickets/story-5-14-serve-folders-reads-through-gateway-query-handlers-plan.md`
  summary: Define how Q02 represents retained legacy Git refs under the v2 branch-policy contract.
  evidence: The existing branch policy projection retains raw Git refs and the Gateway mapper emits them. The v2 schema describes the affected values with `branch_ref_` identifier patterns.
  status: done 2026-12-03
  resolution: Q02 preserves canonical branch-ref values and omits empty or absent protected patterns. It returns safe unavailable if a retained branch ref is outside the v2 vocabulary or would be removed by Gateway redaction. V1 and retained state are unchanged.
  verification_note: Ten focused signed Server cases and 21 PD10 manifest conformance cases passed in the qualified Debug/source builds. The three raw-ref regression cases failed as expected before the fix.
- source_spec: `_bmad-output/initiative-folders/tickets/epic-cross-surface-workflow-parity/tickets/story-5-14-serve-folders-reads-through-gateway-query-handlers-plan.md`
  summary: Sanitize transport failure logs in the production Memories search source.
  evidence: The pre-existing `MemoriesFolderSearchSource` submits the full remote exception object to its warning logger before the query handler receives a closed unavailable result.
  status: done 2026-11-30
  resolution: Memories search warnings record the failure type without exception contents. A corpus-backed regression verifies the safe failure result and diagnostic. Implementation: 8e7bd0cc871e4044fa562188b8d110b3756bc67a. Ledger reference: L3495 at 7db7dbc5a0f48a8e209bab76683971cd4329a14b.

## Deferred from: code review of spec-5-14-gateway-query-review-corrections (2026-11-28)

- Align sibling operational query handlers (`FolderLifecycleStatusQueryHandler.cs:109-111`, `WorkspaceLockStatusQueryHandler.cs:164`, `WorkspaceStatusQueryHandler.cs:391,439,522`, `WorkspaceCleanupStatusQueryHandler.cs:305-306,332`) with `EventStoreOperationalStatusReadModel.ClockSkewTolerance` (5 minutes): `EventStoreOperationalStatusReadModel.ReadAsync` (`:372,396`) accepts observations up to 5 minutes ahead of `clock.UtcNow` and `OperationalStatusFold` propagates the monotonic maximum `ObservedAt` across a folder stream, so a single event with in-tolerance future skew lets `GetBranchRefPolicy` succeed while the other nine operational queries fail with `ReadModelUnavailable` (`freshness_observed_in_future`). Pre-existing outside the Q02 scope of Story 5.14's review corrections.
  status: done 2026-11-30
  resolution: Lifecycle, lock, workspace and cleanup reads use the durable projection's five-minute tolerance. Handler and signed checkpoint fixtures cover in-range and out-of-range behavior, including the review follow-up 713de55f48425d76d4c9d1874b093210429d21aa. Implementation: e9c12b3006c91219b0210061abef61ab03316770. Ledger reference: L3501 at 7db7dbc5a0f48a8e209bab76683971cd4329a14b.

## Deferred from: code review of spec-5-13-admit-and-authorize-gateway-dispatched-folders-commands.md (2026-11-28)

- C05 reserved actor routing. The generic McpCli head forwards `ProviderBindingRef`, while the Folders intent adapter requires `ProviderBindingActorId.Create(providerBindingRef)` under D2. The callback fixture supplies the derived actor directly. Resolve the existing Story 5.12 E5 handoff before claiming all 13 decorated commands can dispatch.
- C05 provider family vocabulary. The existing deferred item for this story documents the disjoint contract and domain values. The full review confirmed that the `forgejo` acceptance fixture bypasses the decorated contract's 16-character minimum. Resolve the vocabulary before using C05 as enrollment evidence.

- source_spec: `/home/administrator/projects/hexalith/folders/_bmad-output/implementation-artifacts/spec-12-2-durable-projections-and-task-completion-pipeline.md`
  summary: Platform-scoped `CommandsController.SubmitCoreAsync` acquires a standalone durable route-catalog lease via `catalogAuthority.AcquireAsync` instead of `AcquireActiveGenerationOrBorrowScopeAsync`.
  evidence: Pre-existing call at `references/Hexalith.EventStore/src/Hexalith.EventStore/Controllers/CommandsController.cs:158` performs dedicated CAS writes for platform-scoped commands (`CreateTenant`/`UpdateTenant`) outside this Story 12.2 Folders tenant-command continuation diff.

### DW-357: Define how Gateway freshness treats projection observations ahead of the serving clock

origin: code review of spec-gateway-deferred-sibling-items.md, 2026-11-30
location: src/Hexalith.Folders.Server/Queries/GatewayQueryExecutionSupport.cs, EventStore Gateway QueriesController.EnforceFreshnessPolicy
severity: medium
reason: Folders supplies the trusted projection observation as ServedAt. With intentional clock skew tolerance, EventStore can compute a negative age and accept a stricter MaxStaleness. The two owners need a freshness policy for future observations that preserves verification age and the payload observation.
status: open

### DW-358: Map Q34 indexing results to the public status vocabulary

status: done 2026-11-30
origin: code review of spec-gateway-deferred-sibling-items.md, 2026-11-30
severity: medium
archived: 2026-11-30

### DW-359: Define a contract-valid public projection watermark for retained operational sequences

status: done 2026-11-30
origin: numbered from the Gateway query review ledger, 2026-11-30
source_spec: `_bmad-output/initiative-folders/tickets/epic-cross-surface-workflow-parity/tickets/story-5-14-serve-folders-reads-through-gateway-query-handlers-plan.md`
archived: 2026-11-30

### DW-360: Map the separate indexing-status query to the typed bridge status

status: done 2026-11-30
origin: code review of spec-dw-358-indexed-search-status.md, 2026-11-30
severity: medium
archived: 2026-12-01

### DW-361: Define a public representation for tenant-access watermarks in Gateway freshness

status: done 2026-11-30
origin: code review of spec-dw-359-gateway-projection-watermark.md, 2026-11-30
severity: medium
archived: 2026-12-01

- source_spec: `_bmad-output/implementation-artifacts/spec-idempotency-admission-deferred-sibling-items.md`
  summary: Bind live provider-binding credential-reference identity into EventStore canonical intent admission when async/state-aware scope resolution is available.
  evidence: All six provider-facing intent adapters (BindRepository, CreateRepositoryBackedFolder, ConfigureBranchRefPolicy, PrepareWorkspace, MutateFiles, CommitWorkspace) now bind the fixed server credential scope `"provider_binding"` via synchronous `IIdempotencyIntentAdapter.CreateIntent`, which has no state-store reader; distinguishing rotated `nonSecretCredentialReference` values on an existing provider binding requires an async/lookup-backed EventStore admission scope seam.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-12-01.md`
  summary: Emit OTel trace tags on `FolderCreateTenantGate.Map` for `TenantAccessOutcome.Allowed` invariant violations and unknown enum outcomes (and unknown `FolderAppendOutcome` values).
  evidence: `FolderCreateTenantGate.Map` (`src/Hexalith.Folders/Aggregates/Folder/FolderCreateTenantGate.cs:142-156`) has the same fail-closed `Allowed` and `_` arms as `FolderAccessTenantGate` and `FolderArchiveTenantGate` but remains untagged; pre-existing outside DW-275's archive-gate scope.
  status: done 2026-12-01
  resolution: Emitted OTel `Activity.Current?.SetTag` tags (`AllowedInvariantViolationTag`, `UnknownOutcomeTag`, `UnknownAppendOutcomeTag`, and `UnknownAclOutcomeTag`) in `FolderCreateTenantGate`, with isolated `ActivityListener` unit tests in `FolderCreationTenantEvidenceGateTests`. Implementation: e6927fef764988d4272b39650c795d61947b5353; review follow-up: 37585afdfbf856ff0918228515b46eac7dd50591.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-12-01.md`
  summary: Refresh `_bmad-output/gates/baseline-ci/latest.json` from a clean full baseline-CI run and wire `run-baseline-ci-gates.ps1 -VerifyReportFreshness` into release-sealing / `Hexalith.CiCd`-owned CI workflows.
  evidence: `_bmad-output/gates/baseline-ci/latest.json` remains an unbound legacy `passed` report (now automatically invalidated as `stale` / `missing-source-state` by `-VerifyReportFreshness`), and `.github/workflows/ci.yml` is owned by `Hexalith.CiCd` and does not yet invoke `-VerifyReportFreshness`.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-12-01-2.md`
  summary: Wire `Authentication__BoundOwnerQuery__AllowedQueries__projects` and the companion `Authentication:BoundStreamRead:PublicKeys:projects` secret binding into production EventStore deployment manifests (`deploy/dapr/production/sidecar-config-bindings.yaml`, `docs/operations/container-images-and-dapr-app-ids.md`, and `ContainerImageConformanceTests`) when Projects bound-owner queries are activated in production.
  evidence: L2922 wired the AppHost allowlist (`FoldersAspireModule.WithFoldersBoundOwnerQueryAllowlist`), while production EventStore deployment manifests still lack both the allowlist env var and the required `projects` public-key secret binding (`QueriesController.SubmitBoundOwnerAuthorityAsync:137-147`).

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-12-01-2.md`
  summary: Handle unexpected item-level `IsNoOp` replays across subsequent items in `FolderDomainProcessor.ProcessDecoratedContentBatchAsync` if content-store ingress evidence is absent for an already-appended folder stream mutation.
  evidence: Pre-existing outside L3200's `ProcessContentBatchAsync` fix: `FolderDomainProcessor.ContentBatch.cs:245-248` returns immediately on the first non-`IsSuccess` item without checking subsequent batch items if `ValidateIngress` ever passes for an already-appended item.
  status: done 2026-12-01
  resolution: Unified `ProcessDecoratedContentBatchAsync` and `ProcessContentBatchAsync` through shared `ExecuteContentBatchAsync` and `ExtractBatchFailureCode`, permitted same-batch committed `ContentBinding` replays through `ValidateIngress`, skipped redundant inline `UploadAsync` and staged `VerifyUploadAsync` on replayed items, enforced `initialPolicy` match against `finalPolicy`, and added all-replay, mixed-batch, conflict, and policy-rotation regression tests. Implementation: 9a37ff6da43d493714bc5ec4e6f7d5381ebb8371; review follow-up: d5560502742544fa87cbbb67e8b7f0f07243806c.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-12-01-2.md`
  summary: Validate `request.IdempotencyKey` with `ProviderAdapterGuards.IsSafeOpaqueValue` in both `GitHubProvider` and `ForgejoProvider` repository creation and binding `ValidateBoundary` methods.
  evidence: Pre-existing in both `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs:790-879` and `src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs:1240-1350`, outside L3087's GitHub-vs-Forgejo guard asymmetry scope.
  status: done 2026-12-01
  resolution: Added `ProviderAdapterGuards.IsSafeOpaqueValue(request.IdempotencyKey)` validation to all four GitHub and Forgejo repository creation and binding `ValidateBoundary` methods (failing closed with `ProviderValidationFailed` before replay/target/credential/API access), with symmetric cross-provider parity regression tests. Implementation: 3128c6321c98da3f2842b603f6c3e43894586952.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-12-01-2.md`
  summary: Emit OTel trace tags for unknown `FolderAppendOutcome` in `FolderArchiveTenantGate` (`line 148`) and for `TenantAccessOutcome.Allowed` invariant violations and unknown outcomes in `OrganizationProviderBindingTenantGate` (`lines 97,107`).
  evidence: Pre-existing untagged fallback arms in sibling tenant gates outside L3467's `FolderCreateTenantGate` scope.
  status: done 2026-12-01
  resolution: Emitted OTel `Activity.Current?.SetTag` tags for unknown `FolderAppendOutcome`, `FolderArchiveAclOutcome`, and `FolderArchivePolicyOutcome` fallbacks in `FolderArchiveTenantGate` and for `TenantAccessOutcome.Allowed` invariant violation, unknown `TenantAccessOutcome`, and unknown `OrganizationAclAppendOutcome` in `OrganizationProviderBindingTenantGate`, with isolated `ActivityListener` unit tests. Implementation: 9a8930dea8b7fab5d8509096346c4f483c11d1d6.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-12-01-3.md`
  summary: Emit OTel trace tags on `FolderAccessTenantGate` unknown `FolderAppendOutcome` (`line 110`) and unknown `FolderAccessAclOutcome` (`line 195`) fallback arms.
  evidence: Pre-existing untagged fallback arms in untouched `src/Hexalith.Folders/Aggregates/Folder/FolderAccessTenantGate.cs:101-111,186-196`, outside L3501's `FolderArchiveTenantGate` and `OrganizationProviderBindingTenantGate` scope.
  status: done 2026-12-01
  resolution: Declared internal OTel tag constants (`AllowedInvariantViolationTag`, `UnknownOutcomeTag`, `UnknownAppendOutcomeTag`, `UnknownAclOutcomeTag`) on `FolderAccessTenantGate`, emitted `Activity.Current?.SetTag` on the unknown `FolderAppendOutcome` and unknown `FolderAccessAclOutcome` fallback arms, and added isolated `ActivityListener` unit tests. Implementation: c2b466bfff1a52d28ba33a8ec5072c09899e3865.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-12-01-3.md`
  summary: Preserve distinct `FolderResultCode.ReplayConflict`, `DisabledTenant`, and `UnknownTenant` mappings in `FolderDomainProcessor.MapOrganizationAclResultCode` (`lines 380-397`) instead of collapsing them to `IdempotencyConflict`/`TenantAccessDenied`.
  evidence: Pre-existing in `src/Hexalith.Folders.Server/FolderDomainProcessor.cs:380-397` prior to DW-259; verify caller/REST error mapping expectations before changing result-code granularity.
  status: done 2026-12-01
  resolution: Preserved distinct `ReplayConflict`, `DisabledTenant`, `UnknownTenant`, `InvalidTenant`, and `ReservedTenant` mappings in `FolderDomainProcessor.MapOrganizationAclResultCode`, added an OTel `hexalith.folders.organization_acl.unknown_result_code` tag on the fallback arm, and added unit and `/process` integration tests covering wire rejection codes, canonical error mappings, and OTel tags. Implementation: 3f4c78c16b0f01872666ecefe6786e5676a6fab2; review follow-up: ebf61e7448285ba2ec508d83ea866207cdc4996f.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-12-01-3.md`
  summary: Validate `request.CorrelationId`, `request.RepositoryBindingId`, `request.ProviderBindingRef`, and `request.CredentialReferenceId` with `ProviderAdapterGuards.IsSafeOpaqueValue` in both `GitHubProvider` and `ForgejoProvider` repository create/bind `ValidateBoundary`, and guard null `AuthorizationEvidence`/`TargetEvidence` in `GitHubProvider.ValidateBoundary`.
  evidence: Pre-existing in `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs:789-883` and `src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs:1240-1352` outside L3497's `IdempotencyKey` validation scope; `GitHubProvider.ValidateBoundary` currently dereferences `request.AuthorizationEvidence` and `request.TargetEvidence` without null checks, unlike `ForgejoProvider.ValidateBoundary`.
  status: done 2026-12-01
  resolution: Added `ProviderAdapterGuards.IsSafeOpaqueValue` checks for `CorrelationId`, `RepositoryBindingId`, `ProviderBindingRef`, and `CredentialReferenceId` across all four GitHub and Forgejo repository create/bind `ValidateBoundary` methods, guarded null `AuthorizationEvidence`/`TargetEvidence`/`TargetEvidence.Metadata` in `GitHubProvider.ValidateBoundary`, sanitized unsafe echoed identifiers in `ProviderRepositoryCreationResult.Failure` and `ProviderRepositoryBindingResult.Failure`, and added cross-provider parity and non-leakage tests. Implementation: f034089e7c0b3bfce9c2d4d7e830c53f0e6f6df7.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-12-01-4.md`
  summary: Surface bounded tombstone-window eviction truncation from `ISemanticIndexingBridgeStore.ListFolderAsync` to `FolderIndexingStatusQueryHandler` and prevent phantom tombstone writes on duplicate remove redeliveries beyond the 64-entry retained window.
  evidence: `EventStoreSemanticIndexingBridgeStore.ListFolderAsync` returns `IReadOnlyList<SemanticIndexingBridgeEntry>` without an eviction flag, so `FolderIndexingStatusQueryHandler` computes `truncated = entries.Count > MaxItems` without knowing if older tombstones were evicted past `MaxRetainedTombstoneKeys` (64), and a redelivered remove for a tombstone evicted past 64 falls through to `ApplyFileEventAsync`; fixing requires a public read-model interface extension and bounded duplicate-remove tracking design.
  status: done 2026-12-02
  resolution: Added `SemanticIndexingBridgeFolderListing` and backwards-compatible `ISemanticIndexingBridgeReadModel.ListFolderWithMetadataAsync`, persisted `HasEvictedTombstones`, `MaxEvictedTombstoneSequence`, and bounded `TombstonedEntrySequences` (<= 64) on `SemanticIndexingBridgeFolderIndex`, updated `FolderIndexingStatusQueryHandler` to surface eviction truncation via `IsTruncated`, and guarded `ApplyRemoveFileEventAsync` against phantom tombstone writes across evicted, overflowing legacy, and direct-hit remove redeliveries with return-value parity. Implementation: 06318a78567478258ac42537f9af1984330be200; review follow-up: b8c7ada9181f46a406b95f2ad76092130a667dae.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-12-01-4.md`
  summary: Project `ParentFolderId` and `MetadataClass` from `FolderCreated` and `RepositoryBindingRequested` onto `FolderListItem` in `FolderListProjection`.
  evidence: `src/Hexalith.Folders/Projections/FolderList/FolderListProjection.cs:52-78` currently ignores the new optional `ParentFolderId` and `MetadataClass` properties added to `FolderCreated` and `RepositoryBindingRequested` under L3370; exposing them adds new public read-model DTO properties outside L3370's domain-request forwarding scope.
  status: done 2026-12-02
  resolution: Added optional `ParentFolderId` and `MetadataClass` `init` properties (`[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]`) to `FolderListItem` and projected them in `FolderListProjection` for `FolderCreated` and `RepositoryBindingRequested` (normalizing whitespace-only values so prior valid classifications are preserved), with deterministic replay and JSON compatibility tests. Implementation: f24d10b1170e5b2bd1fc04e1c5ccb312c20b7506; review follow-up: b8c7ada9181f46a406b95f2ad76092130a667dae.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-12-01-4.md`
  summary: Preserve distinct `ReplayConflict`, `InvalidTenant`, `ReservedTenant`, `UnknownTenant`, `DisabledTenant`, `TenantMismatch`, and `TenantAccessDenied` mappings in `FolderDomainProcessor.MapOrganizationResultCode` (`lines 697-721`).
  evidence: Pre-existing in untouched `src/Hexalith.Folders.Server/FolderDomainProcessor.cs:697-721` outside L3521's `MapOrganizationAclResultCode` scope; verify caller/REST error mapping expectations before changing organization provider-binding rejection granularity.
  status: done 2026-12-02
  resolution: Updated `FolderDomainProcessor.MapOrganizationResultCode` to preserve distinct `ReplayConflict`, `InvalidTenant`, `ReservedTenant`, `UnknownTenant`, `DisabledTenant`, `TenantMismatch`, and `TenantAccessDenied` mappings, emitted OTel tag `hexalith.folders.organization_provider_binding.unknown_result_code` on unknown fallback codes, and added unit, canonical-error-mapper, OTel, and `/process` integration tests. Implementation: 53fbe61295e3a2ce868c49bfc4856d6bd33a9b1d.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-12-01-4.md`
  summary: Validate opaque boundary fields and guard null `AuthorizationEvidence`/`TargetEvidence` in `GitHubProvider` and `ForgejoProvider` `ValidateBoundary(ProviderCapabilityDiscoveryRequest)` and sanitize `correlationId` in `ProviderCapabilityDiscoveryResult.Failure`.
  evidence: Pre-existing in `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs:517-545`, `src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs:1201-1238`, and `src/Hexalith.Folders/Providers/Abstractions/ProviderCapabilityDiscoveryResult.cs:30-49`, outside L3525's repository create/bind scope.
  status: done 2026-12-02
  resolution: Added `ProviderAdapterGuards.IsSafeOpaqueValue` and `IsReservedTenant` validation for `ManagedTenantId`, `OrganizationId`, `ProviderBindingRef`, `CredentialReferenceId`, `ProfileSchemaVersion`, and `CorrelationId` in both `GitHubProvider` and `ForgejoProvider` `ValidateBoundary(ProviderCapabilityDiscoveryRequest)`, guarded null `AuthorizationEvidence`/`TargetEvidence`/`TargetEvidence.Metadata` and `AuthorizationEvidence.Fingerprint` in `GitHubProvider`, sanitized `correlationId` in `ProviderCapabilityDiscoveryResult.Failure` (preserving `"correlation_unavailable"` fallback), and added cross-provider parity and non-leakage tests. Implementation: ae71fc29e95d2d73b02cf71f1ab381c62081fbf8.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-seven-deferred-work-items-2026-12-01-4.md`
  summary: Validate `AuthorizationEvidence.Fingerprint` and `AuthorizationEvidence.CapturedAt` in `GitHubProvider` repository create/bind `ValidateBoundary` and validate non-empty `RepositoryProfileRef` with `ProviderAdapterGuards.IsSafeOpaqueValue` in both `GitHubProvider` and `ForgejoProvider` repository creation `ValidateBoundary`.
  evidence: Pre-existing cross-provider asymmetries in `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs:817-833,876-892` and `src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs:1275-1285,1336-1346,1362-1371`, outside L3525's four-identifier and null-evidence scope.
  status: done 2026-12-02
  resolution: Converted `GitHubProvider` repository create/bind `ValidateBoundary` overloads to instance methods using `_timeProvider` (`MaximumAuthorizationAge = 5m`) to validate `AuthorizationEvidence.Fingerprint` and `AuthorizationEvidence.CapturedAt` (`default`, future, and stale), added non-empty `RepositoryProfileRef` `IsSafeOpaqueValue` validation to both `GitHubProvider` and `ForgejoProvider` repository creation `ValidateBoundary`, aligned `GitHubProviderTests`/`FolderRepositoryBindingGateTests` clocks to `FixedTimeProvider`, and added cross-provider parity tests. Implementation: 03ed6c63bacb7612f9380c9094e85b697e8fe4ff.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-ten-deferred-work-items-2026-12-01.md`
  summary: Validate `AuthorizationEvidence.CapturedAt` in `GitHubProvider.ValidateBoundary(ProviderCapabilityDiscoveryRequest)` and `TargetEvidence.ObservedAt > now` across all three `GitHubProvider.ValidateBoundary` overloads for full Forgejo parity.
  evidence: Pre-existing cross-provider asymmetry in `src/Hexalith.Folders/Providers/GitHub/GitHubProvider.cs:540-591,873-890,941-958` compared to `ForgejoProvider.ValidateOperationEvidence` (`ForgejoProvider.cs:1375-1411`); requires aligning historical discovery test fixture clocks and confirming `target_evidence_malformed` reason-code coverage across GitHub discovery/create/bind callers.
  status: done 2026-12-03
  resolution: GitHub discovery, creation, and binding share a clock-based evidence check that rejects unset or future authorization timestamps, authorization older than five minutes, and future target observations before access. It preserves inclusive boundaries and Forgejo's stable failure codes.
  verification_note: Five timestamp regression cases failed as expected before the fix. All 458 focused GitHub, capability boundary, and repository binding cases and 21 PD10 manifest conformance cases passed in the Debug/source builds.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-ten-deferred-work-items-2026-12-01.md`
  summary: Implement and register a production EventStore-backed `IRepositoryBindingIdempotencyAdmissionResolver` once EventStore `/process` supplies durable admission evidence (Story 12.6).
  evidence: `src/Hexalith.Folders.Server/IRepositoryBindingIdempotencyAdmissionResolver.cs` now defines the async seam and `FolderDomainProcessor.ProcessBindRepositoryAsync` fails closed with `IdempotencyUnavailable` on resolver faults, but no production implementation is registered in DI until Story 12.6 exposes durable EventStore admission context to `/process`.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-ten-deferred-work-items-2026-12-01.md`
  summary: Add a matching Unicode control, format, surrogate, and non-ASCII separator character guard to `FolderAccessAction` and `FolderCommandValidator`.
  evidence: Pre-existing in untouched `src/Hexalith.Folders/Aggregates/Folder/FolderAccessAction.cs:29-32` and `src/Hexalith.Folders/Aggregates/Folder/FolderCommandValidator.cs:925-928` outside DW-263's `OrganizationAclAction` scope.
  status: done 2026-12-04
  resolution: Folder ACL grant and revoke validation reuse the organization ACL Unicode classifier. Disallowed characters and malformed UTF-16 now return MalformedEvidence without exposing the action or producing a fingerprint or event. Other unsupported tokens remain UnsupportedAction, and accepted actions retain their former fingerprints.
  verification_note: All 13 new malformed cases reproduced the old classification. Debug/source builds passed with zero warnings or errors, followed by 39 folder ACL, 33 organization ACL, and 21 pending PD10 conformance tests. A second generation matched the pending receipt byte-for-byte.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-ten-deferred-work-items-2026-12-01.md`
  summary: Evaluate preserving distinct `DuplicateConflict` (`DuplicateEntry`) and `UnsupportedProviderKind` (`UnsupportedProviderCapability`) mappings in `FolderDomainProcessor.MapOrganizationResultCode`.
  evidence: Pre-existing mappings in `src/Hexalith.Folders.Server/FolderDomainProcessor.cs:744-752` outside L3551's seven-code scope; verify REST/SDK and OpenAPI error expectations before changing `409 idempotency_conflict` / `400 validation_error` wire behavior for those two codes.
  status: done 2026-12-04
  resolution: Retained C05's declared 409 idempotency_conflict and 400 validation_error mappings. The two alternatives fail the operation’s SDK tuple contract, and the 422 alternative adds an undeclared status. REST regressions distinguish both classified results from the generic EventStore rejection's safe fallback. See [evaluation](../implementation-artifacts/evidence/c05-provider-binding-result-mapping-evaluation-2026-12-04.md).

- source_spec: `_bmad-output/implementation-artifacts/spec-next-ten-deferred-work-items-2026-12-01.md`
  summary: Re-resolve missing legacy tombstone sequences against the fresh index state on optimistic-concurrency retries in `EventStoreSemanticIndexingBridgeStore.UpdateFolderIndexTombstonesAsync`.
  evidence: `EventStoreSemanticIndexingBridgeStore.cs:719-744` resolves missing legacy sequences once from `knownIndex` before calling synchronous `ReadModelWritePolicy.UpdateAsync`; resolving newly introduced legacy keys on CAS retry requires either an async `ReadModelWritePolicy` update overload in EventStore or a dedicated pre-load retry wrapper.
  status: done 2026-12-04
  resolution: An operation-local adapter prepares each fresh folder-index snapshot before the SDK conditional write, preserving its ETag and read metadata. Retrying resolves newly evicted legacy sequences from the correct tenant and folder without rewriting mismatched snapshots or creating phantom tombstones on redelivery.
  verification_note: The regression reproduced a null eviction cutoff before the fix. The final Debug/source Worker build passed without warnings or errors, all 30 focused store tests passed, and the regenerated pending PD10 receipt reproduced byte-for-byte and passed all 21 conformance tests.

- source_spec: `_bmad-output/implementation-artifacts/spec-next-ten-deferred-work-items-2026-12-01.md`
  summary: Surface `FolderListItem.ParentFolderId` and `FolderListItem.MetadataClass` through public folder list query handlers and read contracts when exposed by a governed schema update.
  evidence: `FolderListItem` (`src/Hexalith.Folders/Projections/FolderList/FolderListItem.cs:33-40`) now projects both fields under L3547, while no runtime folder list query handler currently maps `FolderListItem` to public response DTOs.

- source_spec: `_bmad-output/implementation-artifacts/spec-mcpcli-6-1-folders-discovery-boundary.md`
  summary: Qualify the isolated PD10 v2 archive and file mutation bearer relay before considering v2 exposure.
  evidence: The existing Folders bearer relay excludes historical dispatch from its direct mutation check. The v2 rehearsal sets that marker and its component tests use a recording Gateway client. The live K12 proof exercised supported v1 and native routes.

- source_spec: `_bmad-output/implementation-artifacts/spec-mcpcli-6-1-folders-discovery-boundary.md`
  summary: Evaluate the placement of confidential audience refusal in the opt-in v2 compatibility pipeline.
  evidence: The v2 seam can validate envelope data or audit an ACL allow before dispatch reaches the guarded v1 handler. Keep this rehearsal separate from the live supported v1 intake proof.
  status: done 2026-12-04
  resolution: Evaluated isolated v2 archive/add/change/remove with known- and unknown-length requests. An ACL-authorized non-UI request records an allow before the historical guard's 403 becomes v2 safe 404, while an invalid discriminator gets 400 without dispatch. The [evaluation](../implementation-artifacts/evidence/v2-confidential-refusal-order-2026-12-04.md) recommends one authenticated audience denial before buffering, ACL or envelope work in a separately qualified v2 revision.

- source_spec: `_bmad-output/implementation-artifacts/spec-mcpcli-6-1-folders-discovery-boundary.md`
  summary: Qualify a named standalone legacy Folders client with the approved issuer if its binary-level behavior is required for rollout.
  evidence: The isolated K12 run verified the legacy archive and file HTTP endpoints with signed confidential UI credentials. It did not run the proprietary binaries or configure a production issuer.

- source_spec: `_bmad-output/implementation-artifacts/spec-mcpcli-6-1-folders-discovery-boundary.md`
  summary: Keep valid raw file-command receipt qualification separate from the direct non-UI refusal and supported file transport results.
  evidence: The live direct request was denied before admission. Authorized receipt and body persistence was proved through the existing legacy and native HTTP intake, not through a free-standing raw command recipe.
  status: done 2026-12-04
  resolution: The [upstream handoff](../../docs/operations/mcpcli-folders-upstream-handoff.md#k12-file-receipt-evidence) distinguishes the two supported receipt-backed HTTP file adds from direct non-UI refusal before admission and the unqualified valid direct raw command. The existing receipt-path requirements and standalone client qualification remain separate.
  verification_note: Debug/source Contracts test build passed with zero warnings or errors. All 34 consumer-doc cases and seven frozen evidence checksums passed. A local check verified three evidence links and matched the cited result fields to the retained fixture assertions for denial and both receipt-backed file adds. No new live run was performed.

- source_spec: `_bmad-output/implementation-artifacts/spec-align-adapter-parity-documentation.md`
  summary: Verify the full HTTP-to-legacy-adapter fallback for the disabled v2 readiness problem.
  evidence: The new parity tests cover enum inventory and direct projection only. Drive a synthetic 422 through the generated SDK in both adapters to distinguish typed fallback from untyped rejection and verify the resulting code and correlation.
  status: done 2026-12-04
  resolution: Both legacy adapters now have HTTP-level tests for a typed candidate 422 that the SDK declines to project and a bare JSON-null 422. Both render their existing internal-error fallback with caller correlation and without raw response text. A declared 429 control preserves its typed error and server correlation. No adapter, SDK projection, or route changed.
  verification_note: The Debug source Integration build passed with zero warnings and errors. All 590 cross-adapter cases passed, including the three new readiness rows. The pending PD10 derivative regenerates byte-for-byte.

## Deferred from: code review of spec-13-1-forgejo-ssrf-egress-guard-for-private-and-metadata-ips.md (2026-12-03)

- Convert bare `Results.StatusCode(StatusCodes.Status403Forbidden)` returns in the `"UI-only"` confidential-surface gate (`src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs:1323,3014` and `src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.Native.cs:15`) to canonical metadata-only RFC 9457 Problem Details responses (`FolderProblemDetailsFactory.ForDomain`). Deferred from Story 13.1 Chunk 1 review: belongs to McpCli Story 6.1 (already qualified/reviewed in `db35e089`/`5637a1c2`, bundled in `9ea21051`); outside Story 13.1 S-9 scope.
  status: done 2026-12-04
  resolution: Supported v1 and native routes preserve early 403 with metadata-only resource_unavailable Problem Details, preserve safely validated opaque correlation or generate one, suppress scope and body metadata, and leave disabled v2 normalization unchanged.


- source_spec: _bmad-output/implementation-artifacts/spec-13-1-provider-egress-review-corrections.md
  summary: Add a combined registered-transport fixture for a GitHub ref-update redirect after confirmed commit creation.
  evidence: The raw ref-update path was unchanged and existing guards and mapping retain the SHA without replay. The controlled Octokit registration cases exercise repository creation, while the existing commit and accounting cases verify the pieces separately.
  status: done 2026-12-04
  resolution: The registered raw GitHub client runs against a loopback HTTPS fixture that confirms the new commit and emits one same-authority 307 for the non-force ref update. Exactly four requests reach the fixture. The client does not follow or replay the update, and the recording callback and failure result retain the same confirmed SHA.
  verification_note: Debug/source Core and Contracts builds passed with zero warnings and errors. All 40 registered egress tests, all four GitHub dependency guard tests, the positive commit control, and 21 pending PD10 conformance tests passed. A second generation matched the pending receipt byte-for-byte.

## Deferred from: code review of spec-13-1-provider-egress-review-corrections.md (2026-12-03)

- Reconcile the pre-final verification count in `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-13-1-forgejo-ssrf-egress-guard-for-private-and-metadata-ips.md:120` (`3,180 Core` from `f71d6878`) with the final post-review verification receipt in `spec-13-1-provider-egress-review-corrections.md:72` (`3,193 Core` on `f92a8744`) when the remaining Story 13.1 review chunks close.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-13-1-provider-egress-follow-up.md`
  summary: Define replacement semantics for indexed provider port overrides across layered configuration sources.
  evidence: The binder merges indexed children across sources. A shorter higher-priority `AllowedPorts` list can retain additional entries supplied by a lower-priority source. This predates the private-approval shape fix.
  status: done 2026-12-04
  resolution: The highest-priority source declaring AllowedPorts owns the whole list, including in chained roots. Lower port values do not bind, absent settings retain 443, and malformed, null, empty or unverifiable winning lists fail closed. Private approvals and named children retain their behavior.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-13-1-provider-egress-follow-up.md`
  summary: Evaluate rejecting nonindexed child keys in provider destination collections.
  evidence: The configuration binder accepts named children as array entries. The existing validators still enforce valid ports and fully specified private approvals. Tightening accepted key shapes needs a compatibility decision for deployed configuration sources.
  status: done 2026-12-04
  resolution: Named JSON children and indexed arrays bind the same admitted ports and approval values. Both forms reject malformed ports and approval addresses without disclosing keys or values. The runbook recommends indexed authoring and records the compatibility break a stricter startup rule would introduce. No runtime shape or value validation changed.

- source_spec: `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-13-1-provider-egress-follow-up.md`
  summary: Evaluate whether explicitly registered HTTP client post-configurers should be able to override Forgejo client properties.
  evidence: A host can add `IPostConfigureOptions<HttpClientFactoryOptions>` after Folders registration and change properties such as timeout. The Forgejo filter still owns the transport and the adapter clears default request headers. Removing the remaining client property override channel is broader than handler and header isolation.
  status: done 2026-12-04
  resolution: Retained later named post-configuration for trusted host code. The exact client used by the adapter observes the configured timeout, while the port still uses the guarded transport, clears host default headers, and refuses a prohibited destination before connecting. The provider runbook documents the distinction.
  verification_note: The Debug/source Core build and all 56 provider-egress tests passed. No runtime configuration behavior changed.

- source_plan: `_bmad-output/initiative-folders/tickets/epic-cross-surface-workflow-parity/tickets/story-5-13-admit-and-authorize-gateway-dispatched-folders-commands-plan.md`
  summary: Enforce Folders pre-admission authorization and caller-key reconciliation before EventStore `SubmitCommandHandler.AdmitAsync` and `AggregateActor` state rehydration, and qualify deployed Gateway-to-Actor-to-Server persistence with real payload protection.
  evidence: Verified on 2026-12-07 against `references/Hexalith.EventStore` `65f49f196` that `SubmitCommandHandler.Handle` still calls `IdempotencyAdmissionCoordinator.AdmitAsync` before `HumanAuthorityReceiptCodec.Issue` and Folders ACL checks, `IdempotencyIntentCommand` lacks `IdempotencyKey`, and `AggregateActor` rehydrates stream state and persists terminal idempotency/archive records before `/process` denial.

- source_plan: `_bmad-output/initiative-folders/plan-12-7-c-capability-classification.md`
  summary: Add the `422|validation_error|confidential_operation_not_durable|false|correct_input|visibility` response tuple for `CreateRepositoryBackedFolder`, `BindRepository`, `ConfigureBranchRefPolicy`, `PrepareWorkspace`, and `CommitWorkspace` in `hexalith.folders.v2.yaml` and regenerate `Pd10V2RuntimeResponseCatalog.g.cs` and `HexalithFoldersIdempotencyHelpers.g.cs` during the next governed PD10 v2 OpenAPI revision (A6b requalification).
  evidence: Verified in `Pd10V2CandidateCompatibilitySeam.cs:856-882` and `Pd10V2RuntimeResponseCatalog.g.cs:14-20,53,82,105-121,138,644` that the currently SHA-256-locked (`Pd10ConformanceSetTests.cs:59-60`, `production_routed: false`) v2 catalog only declares `422 confidential_operation_not_durable` on `AddFile`, `ChangeFile`, and `RemoveFile`, causing those five routes to normalize to `503 projection_unavailable` on `/api/v2` while `/api/v1` returns `422 confidential_operation_not_durable`.

- source_plan: `_bmad-output/initiative-folders/plan-12-7-d-token-only-event-write-boundary-and-withheld-disclosure.md`
  summary: Add optional `correlationToken` (and `withheld` disclosure enum values) to locked `hexalith.folders.v2.yaml` `FolderIndexingStatusEntry` and regenerate `HexalithFoldersClient.g.cs` so `IndexingStatus.razor.cs` can render server-emitted `correlationToken` on `Withheld` rows.
  evidence: `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v2.yaml` is pinned by a hardcoded SHA-256 governance lock in `Pd10ConformanceSetTests.cs:59-60` and excluded from Slice 12.7-D; the server REST endpoint emits `correlationToken` on `FolderIndexingStatusItemResponse`, while generated `FolderIndexingStatusEntry` (`HexalithFoldersClient.g.cs:12064`) cannot expose it until the next governed PD10 v2 OpenAPI revision.

- source_plan: `_bmad-output/initiative-folders/tickets/epic-durable-repository-backed-round-trip/tickets/story-12-2-durable-projections-and-task-completion-pipeline-plan.md`
  summary: Establish single original-byte identity and rename-safe resolution across EventStore SDK intake, journal catch-up, native source scans, and named rebuild for transforming and renaming upcasters (`EXT-ES-EVENT-EVOLUTION`).
  evidence: Verified in `DomainProjectionDispatcher.UpcastEvent` (EventStore v6.0.0), `OperationalStatusProjectionWriter.cs:130-141,162,304`, `OperationalStatusEventReader.cs:76-98,110-125,154-158`, `OperationalStatusNativeSourceFold.cs:39,45-46`, and `EventStoreOperationalStatusReadModel.cs:442-444` that SDK intake replaces `EventTypeName`/`Payload` with effective bytes while keeping `StoredPayloadVersion`, causing journal catch-up to re-upcast and `ReadEffective` vs `ReadStored` digests to diverge under a transforming upcaster, while `OperationalStatusEventReader` gates `Evolution.Read` on current CLR `Known` names and checks `ClosedMissingVersionTypes` on post-upcast names. Current v1 inventory has zero transforming/renaming upcasters; previously recorded as an open item at Dec 13 review (`plan.md:4428,4452`) outside the bounded four-blocker local qualification pass.

- source_plan: `_bmad-output/initiative-folders/tickets/epic-durable-repository-backed-round-trip/tickets/story-12-2-durable-projections-and-task-completion-pipeline-plan.md`
  summary: Align `FoldersProviderBindingEventProcessor.ProcessAsync` and `CreateEvolutionRegistry` to dispatch renamed historical provider-binding event types and normalize assembly-qualified upcaster names when governed provider-binding upcasters are introduced.
  evidence: Verified in `src/Hexalith.Folders.Workers/FoldersProviderBindingEventProcessor.cs:22-65,78-93` that pre-existing `ProcessAsync:78` gates `Evolution.Read` behind `envelope.EventTypeName == typeof(ProviderBindingConfigured).FullName` (rejecting pre-rename historical names) and `CreateEvolutionRegistry` matches raw `StringComparer.Ordinal` names instead of internal `ApplyMethodResolver.NormalizeTypeName`. Zero upcasters and a single `ProviderBindingConfigured` type exist in `Hexalith.Folders` v1 today.


## Deferred from: code review of story-12-2-durable-projections-and-task-completion-pipeline-plan (2026-12-14)

- Scope `OperationalStatusEventReader` upcaster discovery to `IFolderEvent` chains (`src/Hexalith.Folders/Projections/OperationalStatus/OperationalStatusEventReader.cs:15-19`) and replace empty upcaster arrays (`[]`) in `FoldersFolderPermissionEventProcessor` (`src/Hexalith.Folders.Workers/FoldersFolderPermissionEventProcessor.cs:24`) and `FoldersOrganizationAclEventProcessor` (`src/Hexalith.Folders.Workers/FoldersOrganizationAclEventProcessor.cs:17-19`) with scoped discovered upcasters before introducing any `IOrganizationEvent` or v2 `IFolderEvent` upcaster (`EXT-ES-EVENT-EVOLUTION`).
- Enforce `OperationalStatusEventReader.ClosedMissingVersionTypes` consistently in `FolderEventReplay` (`src/Hexalith.Folders.Server/FolderEventReplay.cs:378-396,420-433`) and `FoldersFolderPermissionEventProcessor` (`src/Hexalith.Folders.Workers/FoldersFolderPermissionEventProcessor.cs:41-74`) so missing `PayloadVersion` on `RepositoryBindingReplayed` and `WorkspaceContentErasureAuthorized` cannot diverge between actor replay, permission projections, and operational-status projections.
- Optimize `OperationalStatusProjectionWriter.AddRebuildViewAsync` (`src/Hexalith.Folders/Projections/OperationalStatus/OperationalStatusProjectionWriter.cs:466-496,554-604`) if bounded-history rebuild timing on large expired histories exceeds budget (sequential `ReadGenerationJsonAsync` probes per expired workspace/task; deferred on 2026-12-14 pending measured need rather than prematurely changing `PrepareRebuildAsync` or adding an EventStore SDK batch-probe API).
- Confirmed deferred (2026-12-14 decision, already tracked above): transforming-upcaster single original-byte identity (`EXT-ES-EVENT-EVOLUTION-TRANSFORMING-IDENTITY`) and renaming-upcaster dispatch/normalization in `OperationalStatusEventReader` and `FoldersProviderBindingEventProcessor` (zero transforming or renaming upcasters exist in `Hexalith.Folders` v1 inventory today).

## Deferred from: code review of story-consolidate-deterministic-time-context-and-path-test-helpers-plan (2026-12-17)

- Investigate and eliminate the pre-existing intermittent concurrent-writer flake in `OperationalStatusPersistenceTests.IndependentWritersForTheSameDeliveryConvergeWithoutDoubleAdvance` (`tests/Hexalith.Folders.Tests/Projections/OperationalStatus/OperationalStatusPersistenceTests.cs:55`), which once returned two unsuccessful concurrent writes during Story 11.7 verification and passed on the single rerun (and passed on `41c24f97` in CI run `49995279767`, 3,375 total, 0 failed, 0 skipped, 2 explicit not run). Neither the test nor `OperationalStatusProjectionWriter` was modified by Story 11.7 (`9a3282d9`). Open a standalone bug issue/ticket if required by `hexalith-llm-instructions.md:360` (distinct from the closed 2026-11-27 `OperationalStatusCapacityTests` entry).
- (`F7`, low) Remove eight unused `using Hexalith.Folders.Server.Authentication;` directives left after relocating `ITenantContextAccessor` and `IEventStoreClaimTransformEvidenceAccessor` (`src/Hexalith.Folders.Server/AuditEndpoints.cs:9`, `Content/WorkspaceContentAuthority.cs:9`, `Content/WorkspaceOperationEvidence.cs:5`, `HistoricalMutationAuthorization.cs:4`, `Pd10V2CandidateCompatibilitySeam.cs:13`, `tests/Hexalith.Folders.Server.Tests/BoundedDiagnosticReadBoundaryTests.cs:14`, `DiagnosticBoundaryAuthStub.cs:2`, `tests/shared/NativeContent/NativeContentAuthority.cs:3,6`). Deferred: zero runtime/analyzer impact; avoid PD10 manifest churn until those files are edited again.
- (`F8`, low) Delegate or replace `ITenantContextAccessor` and `IEventStoreClaimTransformEvidenceAccessor` on `DiagnosticBoundaryAuthStub` (`tests/Hexalith.Folders.Server.Tests/DiagnosticBoundaryAuthStub.cs:14-31`, sole caller `BoundedDiagnosticReadBoundaryTests.cs:362`). Deferred: single-caller composite stub in PD10-bound file; avoid PD10 churn during closure.
- (`F9`, low) Migrate `AuditLeakageCorpus.FixturePath` (`tests/shared/AuditLeakage/AuditLeakageCorpus.cs:26-41`) from its hand-rolled `DirectoryInfo.Parent` loop to `RepositoryTestPaths.FindAncestorMatch`. Deferred: PD10-bound file with no behavioral defect; avoid PD10 churn during closure.
- (`F11`, low) Collapse remaining paired `FixedUtcClock` + `FixedTimeProvider` instantiations for the same instant across six integration host fixtures (`ContextSearchFacadeWiringTests.cs:608-609`, `GoldenLifecycleParityTests.cs:3707,3712,4026,4029`, `MixedSurfaceHandoffTests.cs:1050,1052`, `RoutingModeTestHost.cs:147,202`, `WorkspaceContentProcessWiringTests.cs:44,79`; 17 files contain both). Deferred: PD10-bound files where both clocks hold identical instants; avoid PD10 churn during closure.
- (`F12`, low) Migrate remaining direct 4-arg `"NFC"` `PathMetadata` calls in `ContextReadAuthorityTests.cs:202,519`, `GoldenLifecycleParityTests.cs:4554`, `WorkspaceFilePolicySnapshotTests.cs:22,38-39,49,57-58`, and `NativeContentFixture.cs:118` (keeping pinned legacy vector `LegacyFingerprintCompatibilityTests.cs:114` explicit) plus 12 `CanonicalPathTestData.Derived("docs/readme.md")` sites to `Default()`. Deferred: cosmetic consistency across PD10-bound test files; avoid PD10 churn during closure.
- (`F13`, low) Replace `root!.FullName` with an explicit null-check exception in `FoldersServerHostCompositionTests.cs:446-447`. Deferred: preserves pre-existing behavior (only affects runs outside a checkout) in a PD10-bound file; avoid PD10 churn during closure.
- (`F14`, low) Harden `TestClaimTransformEvidenceAccessor` (`src/Hexalith.Folders.Testing/Authentication/TestClaimTransformEvidenceAccessor.cs:11-51`) with `ArgumentNullException.ThrowIfNull(context)`, rejection of `requireIdentity && coalesceNullIdentity`, a fixed-identity overload supporting `coalesceNullIdentity` (do not add an optional parameter to the existing constructor signature — binary-breaking), and matching unit tests in `TestClaimTransformEvidenceAccessorTests.cs`. Deferred: published public API in PD10-bound file with no failing current caller.
- (`F15`, low) Synchronize `TestTenantContextAccessor.Set` and `GetEvidence` (`src/Hexalith.Folders.Testing/Authentication/TestTenantContextAccessor.cs:11-23`) via an atomic immutable pair if concurrent `Set` usage is introduced. Deferred: zero concurrent callers exist today; PD10-bound published helper.
- (`F16`, low) Harden `RepositoryTestPaths` (`src/Hexalith.Folders.Testing/Paths/RepositoryTestPaths.cs:12-70`) with upfront null/whitespace guards (`FindRootFromSeeds`, `ResolveArtifactPath`, `FindAncestorMatch`), `Path.TrimEndingDirectorySeparator`, `Path.GetFullPath(start)` unmatched fallback, lazy `Directory.GetCurrentDirectory()`, and matching unit tests. Deferred: no current caller hits those invalid inputs; PD10-bound published helper.
- (`F17`, low) Add a one-line XML doc note on `FixedTimeProvider` (`src/Hexalith.Folders.Testing/Time/FixedTimeProvider.cs:5-14`) stating that inherited `GetTimestamp()`, `GetElapsedTime()`, `LocalTimeZone`, and `CreateTimer(...)` remain backed by the live host; keep the documented verbatim-offset `GetUtcNow()` behavior and never override `GetTimestamp() => 0` (which would break elapsed-time deadlines in `PermissionProjectionCatchUp.cs:20-34`). Deferred: wait for the next PD10-bound `Hexalith.Folders.Testing` edit.

- source_plan: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-consolidate-deterministic-time-context-and-path-test-helpers-plan.md`
  summary: Investigate the intermittent focus assertion failure in `FolderNavigationInteractionTests.OpenFolder_AfterTheCircuitConnects_NavigatesToTheFolderDetail`.
  evidence: The Open folder button stayed disabled during the first unfiltered browser run on the Story 11.7 review patch. The single full rerun passed all 68 cases with the same inputs.
  recurrence: Hosted CI reproduced the focus failure on `78c66f3f` after the Server hook and Stage 4 integration tests passed. The same browser suite passed all 68 cases locally. The smoke test now waits for the page controls to become interactive before pressing Tab. [Hosted failure](https://github.com/Hexalith/Hexalith.Folders/actions/runs/50133602866/job/154587153736)
  resolution: Commit `8c13266f` passed ten focused repetitions and the full local browser suite. The full hosted browser hook then passed on `0a09860e` and on `2e813d2a`. [CI at closure](https://github.com/Hexalith/Hexalith.Folders/actions/runs/50146361747)

## Deferred from: code review of story-credential-file-0600-permissions-plan (2026-12-17)

- Concurrent credential updates can drop a tenant entry (`src/Hexalith.Folders.Cli/Credentials/CredentialStore.cs:119`). Pre-existing read-merge-replace race. Track the race separately. Current callers are test fixtures.
- Evidence for production credential-file producers and mounted permissions remains with Story 13.7 release qualification. Jerome approved keeping this work in the existing release scope.

- source_plan: `_bmad-output/initiative-folders/tickets/epic-security-and-operational-hardening/tickets/story-fail-safe-fallback-authorization-policy-and-sidecar-only-app-plan.md`
  summary: Handle `LayeredAuthorizationOutcomeCodes.AuthenticationDenied` in `Pd10V2CandidateCompatibilitySeam.AuthorizeTenantFolderCreationAsync` so reserved `"system"` tenant requests return `401` (`AuthenticationRequired`) instead of `404` (`SafeDenial`).
  evidence: Verified in `src/Hexalith.Folders.Server/Pd10V2CandidateCompatibilitySeam.cs:1390-1401` (unlike `AuthorizeAsync` at lines `570-582`, `AuthorizeTenantFolderCreationAsync` omits `AuthenticationDenied` and falls through to `Denied(...)`); pre-existing on `main`, outside Story 13.2's diff.

- source_plan: `_bmad-output/initiative-folders/tickets/epic-security-and-operational-hardening/tickets/story-rate-limiting-timeouts-body-caps-and-sensitive-value-filter-plan.md`
  summary: Align the three documentation gate runners with the adopted CI policy through Hexalith.CiCd.
  evidence: The operations-audit, provider-error and consumer documentation scripts each require a retired ContractSpineWorkflowAndBaselineCiWire method. Their executable classes pass, but all three runners fail GATE-VACUOUS on the unchanged starting revision and on the reviewed code. The workflow assertions were retired in b2a4ce7e7ce5dd136f187c788b5005cb655bbe0d.

- source_plan: `_bmad-output/initiative-folders/tickets/epic-security-and-operational-hardening/tickets/story-rate-limiting-timeouts-body-caps-and-sensitive-value-filter-plan.md`
  summary: Investigate intermittent duplicate operational delivery failures between concurrent writers.
  evidence: The full domain hook failed IndependentWritersForTheSameDeliveryConvergeWithoutDoubleAdvance once at OperationalStatusProjectionWriter.cs line 214. The writer reads the checkpoint and receipts separately and can observe a concurrent completion between reads. The same test passed in the full Release project run. Neither the projection writer nor this test was changed for Story 13.6.

## Deferred from: code review of story-rate-limiting-timeouts-body-caps-and-sensitive-value-filter-plan (2026-12-18)

- Story 13.6, F13 · Resolved during the 2026-12-18 review follow-up. `WorkspaceFileStreamUploadExtensions.UploadWorkspaceFileAsync` now bounds input reads before dispatch. `WorkspaceFileStreamUploadTests` covers stalled input cancellation, zero sends and the full multipart envelope.

## Deferred from: code review of story-credential-file-0600-permissions-plan (2026-12-18)

- (F18, medium) Unix ReadNativeStat skips Linux POSIX ACL extended attributes (src/shared/CredentialFiles/UnixCredentialFilePlatform.cs:687-701) — Pre-existing in `6f369213` (not introduced by this change; Linux `ACL_MASK=0` already blocks access while mode is `0600`). Track separately to inspect or reject/strip `system.posix_acl_access` extended attributes on Linux so dormant ACL entries cannot reactivate if group bits are later widened.
- (F51, low) Windows WriteAllBytesAtomic fails for valid 226-255 character filenames (src/shared/CredentialFiles/WindowsCredentialFilePlatform.cs:97) — Pre-existing in `6f369213` (both Unix and Windows used `$'.{fileName}.{hex}.tmp'`, and NTFS itself caps filenames at 255 UTF-16 chars). Switch to a fixed-prefix `.cred.<hex>.tmp` temp name in a future cleanup if 226–255 char credential filenames are needed.

## Deferred from: code review of story-credential-file-0600-permissions-plan (2026-12-18, Chunk B)

- (F93, low) Server.Tests and Workers.Tests still write oversizeFile with File.WriteAllText + SetUnixMode (tests/Hexalith.Folders.Server.Tests/ConfidentialKeyFilePermissionsTests.cs:178-179; tests/Hexalith.Folders.Workers.Tests/ConfidentialKeyFilePermissionsTests.cs:121-122) — Pre-existing in `bad9a6ea^` (unchanged lines `Server.Tests:178-179` and `Workers.Tests:121-122`, both inside Unix-only methods). Switch `oversizeFile` creation from `File.WriteAllText` + `SetUnixMode` to `OwnerOnlyCredentialFile.WriteTextAtomic(..., maxBytes: ...)` in a cleanup pass.
- (F106, low) CLI tests omit HEXALITH_TOKEN precedence when the credentials file is unsafe (0644/symlink) (tests/Hexalith.Folders.Cli.Tests/CredentialFilePermissionsTests.cs; tests/Hexalith.Folders.Cli.Tests/CredentialResolverTests.cs) — Pre-existing in `bad9a6ea^` (`CredentialResolver.cs` is unchanged and uses lazy `CredentialSources.FirstNonBlank`). Add a unit test verifying `HEXALITH_TOKEN` short-circuits without reading an unsafe `0644`/symlink credentials file in a follow-up cleanup.

## Flaky AppHost component setup on 2026-12-18

Story 13.3 F87 tracks an intermittent exit 1 during setup in `component_fixture.py:86` when running
`python3 tests/tools/run_complete_project_tests.py --project-name Hexalith.Folders.AppHost.Tests`.
The original unchanged retry passed all five live enrollment cases and cleaned up its resources.
The cause remains unknown. Investigate setup timing and dependency readiness on recurrence,
keeping command details and credential material out of diagnostics.

## Deferred from: code review of story-credential-file-0600-permissions-plan (2026-12-19, Chunk 1)

- (F41, low) Unix tests in Mcp.Tests, Server.Tests, and Workers.Tests return early on Windows instead of Assert.Skip (tests/Hexalith.Folders.Mcp.Tests/CredentialFilePermissionsTests.cs:223,259,309; tests/Hexalith.Folders.Server.Tests/ConfidentialKeyFilePermissionsTests.cs:94,121,180,312; tests/Hexalith.Folders.Workers.Tests/ConfidentialKeyFilePermissionsTests.cs:93,120,179,235) — Pre-existing from commit `6f369213` (not caused by this Chunk 1 `src/` change) and located in `tests/` outside Chunk 1 (`Mcp.Tests:223,259,309`, `Server.Tests:94,121,180,312`, `Workers.Tests:93,120,179,235`). Replace `return;` with `Assert.Skip("Requires Unix.");` in Chunks 2/3 or a follow-up test cleanup.

## Deferred from: code review of story-credential-file-0600-permissions-plan (2026-12-19, Loop 3)

- (F15, medium) Modified native Windows P/Invoke and Darwin `ENOTSUP` paths are unexecuted on Linux (`src/shared/CredentialFiles/NativeWindowsAclStore.cs`; `src/shared/CredentialFiles/PosixConstants.cs`) — Requires native Windows and macOS runners; per Jerome's 2026-12-19 decision, Story 13.3 stays in `review` until native Windows re-verification of all modified `NativeWindowsAclStore` paths (including new `F14` tests) and macOS extended-ACL/`ENOTSUP` qualification pass on native runners.

## Story 13.3 Quick review follow-up (2026-12-19)

- source_plan: `_bmad-output/initiative-folders/tickets/epic-security-and-operational-hardening/tickets/story-credential-file-0600-permissions-plan.md`
  summary: Define and enforce tenant key precedence across the Server host's configuration providers.
  evidence: The baseline ConfidentialEventWriteBoundary consumes merged configuration. A valid mounted file can combine with another provider's conflicting encoding or tenant spelling and fail at first use. Check merged-source startup and rotation with each supported provider.
- source_plan: `_bmad-output/initiative-folders/tickets/epic-security-and-operational-hardening/tickets/story-credential-file-0600-permissions-plan.md`
  summary: Make runtime tenant key loading observe one configuration generation per read.
  evidence: ConfigurationConfidentialTenantKeyLoader reads individual fields under TenantLoadGate. The existing provider publication path does not share this gate. A concurrent reload can mix an alias and material from different generations. Cover a rotation between field reads and subsequent alias reuse.

- source_plan: `_bmad-output/initiative-folders/tickets/epic-domain-focus-platform-alignment/tickets/story-delete-hexalith-folders-servicedefaults-and-consume-commons-plan.md`
  summary: Align `references/Hexalith.FrontComposer` EventStore version qualification (`7.1.0`) with `references/Hexalith.Builds` catalog (`7.2.0`) so full-solution Debug source restore of `Hexalith.Folders.slnx` succeeds without bypassing `FrontComposer`.
  evidence: Pre-existing upstream submodule cohort mismatch observed during Story 11.9 (`references/Hexalith.FrontComposer/Directory.Build.targets:79-96` reads `HexalithEventStoreVersion=7.2.0` via `XmlPeek` from `references/Hexalith.Builds/Props/Directory.Packages.props` and fails `ValidateFrontComposerEventStoreVersion`).

## Story 13.4 High-Depth Review Follow-Up (2026-12-26)

- source_plan: `_bmad-output/initiative-folders/tickets/epic-security-and-operational-hardening/tickets/story-real-readiness-snapshot-source-and-ui-health-endpoints-plan.md`
  summary: Decide and align Production `/process/authorize` route mapping and Dapr access control with EventStore `CommandPreAdmissionAuthorizationOptions.RequiredDomains`.
  evidence: `src/Hexalith.Folders.Server/FoldersServerHostComposition.cs:233-240` maps `/process/authorize` only when `IsDevelopment()` and `EventStore:RouteCatalog:DevelopmentBootstrap:Directory` are set, and `deploy/dapr/production/accesscontrol.yaml` omits `/process/authorize` per Story 13.4 Decision #1 (*"Preserve all other access rules"*) and `PreAdmissionCallbackRequiresDevelopmentCatalogAndProcessPolicy`, whereas EventStore's `CommandPreAdmissionAuthorizationOptions` defaults `RequiredDomains = ["folders"]`. Settle during Story 13.7 release qualification by either explicitly authorizing `eventstore -> folders POST /process/authorize` in production and mapping the route outside Development or disabling pre-admission outside Development.

- source_plan: `_bmad-output/initiative-folders/tickets/epic-security-and-operational-hardening/tickets/story-real-readiness-snapshot-source-and-ui-health-endpoints-plan.md`
  summary: Register `IFolderRepository` in Workers DI (or gate registration on provisioning activation) before enabling `Folders:Provisioning:Enabled=true`.
  evidence: `src/Hexalith.Folders.Workers/FoldersWorkersModule.cs:125-134` registers `RepositoryProvisioningProcessManager` via `sp.GetRequiredService<IFolderRepository>()`, which is unregistered in the Workers DI container (distinct from the pre-existing `no production HandleAsync caller` entry above). Uninvoked while `Folders:Provisioning:Enabled=false` under the G2 folder-provisioning hold (`docs/governance/g2-folder-provisioning-scope-decision.md`).

## Deferred from: code review (2026-12-26) of story-fail-safe-fallback-authorization-policy-and-sidecar-only-app-plan.md

- (F22, medium) Untouched 11 lateral v1 query handlers map `AuthorizationEvidenceMalformed` and retryable `EventStoreValidatorDenied` to `403` (`AuthorizationDenied`/`AuditAccessDenied`) instead of `503` (`ReadModelUnavailable`) (`src/Hexalith.Folders/Queries/Audit/AuditMapping.cs:15` and 10 sibling handlers: `ContextSearchQueryHandler.cs:534`, `FolderIndexingStatusQueryHandler.cs:217`, `ListFolderAclEntriesQueryHandler.cs:173`, `BranchRefPolicyQueryHandler.cs:227`, `FolderLifecycleStatusQueryHandler.cs:366`, `WorkspaceCleanupStatusQueryHandler.cs:264`, `WorkspaceLockStatusQueryHandler.cs:256`, `WorkspaceStatusQueryHandler.cs:354`, `WorkspaceTransitionEvidenceQueryHandler.cs:145`, `FolderScopedDiagnosticsQueryHandler.cs:275`) — Pre-existing untouched v1 handlers outside Story 13.2's diff; `/api/v2/*` calls already return `503` via `Pd10V2CandidateCompatibilitySeam.AuthorizeAsync` (only `WorkspaceFileContextQueryHandler` suppresses preauth reuse, and it already maps to `ReadModelUnavailable`), and Story 13.2 Q4 preserves historical `/api/v1` `403` compatibility.
- (F25, PLAUSIBLE high) Reverse-proxy / Ingress TLS termination without `UseForwardedHeaders` ahead of `UseBearerTransportGuard` would reject remote human Bearer calls with `401` (`src/shared/HostSecurity/BearerTransportGuardExtensions.cs:79-108`, `src/Hexalith.Folders.Server/FoldersServerHostComposition.cs:179`, `src/Hexalith.Folders.UI/CompositionRoot.cs:243`) — Container images bind HTTP port `8080` and neither Server nor UI registers `UseForwardedHeaders`. Settling check: verify Kubernetes production TLS termination manifests in Story 13.7 / OQ12 and either confirm end-to-end TLS directly to Kestrel or wire `UseForwardedHeaders` with explicit `KnownProxies`/`KnownNetworks` ahead of `UseBearerTransportGuard`.
- (F26, PLAUSIBLE medium) Unthrottled pre-ingress authentication and `/api/v2/*` `IPd10AuthorizationAuditSink.WriteAsync(..., CancellationToken.None)` execution ahead of `UseFoldersIngress` (`src/Hexalith.Folders.Server/FoldersServerHostComposition.cs:179-211`, `src/Hexalith.Folders.Server/Pd10V2CandidateCompatibilitySeam.cs:150,236-248,1607`, `src/Hexalith.Folders.Workers/FoldersWorkersHostComposition.cs:93-97`) — `UseFoldersIngress` runs after `UseAuthentication` to key rate limits on verified identity per Story 13.6 SEC-10. Settling check: load-test unauthenticated bearer/JWKS/audit flood against a durable sink and evaluate a separate pre-auth global concurrency guard in Story 13.7 without weakening SEC-10 verified-identity rate-limit keys.
- (F27, PLAUSIBLE medium) `FoldersAspireModule.AddHexalithFoldersContainers` container-network seam (`src/Hexalith.Folders.Aspire/FoldersAspireModule.cs:261-356`: `WireUi` sets `Folders__Client__BaseAddress` to `{folders.bindings.http.url}`, `ContainerSidecar` targets container port `8080`, and `Folders__Dapr__AppChannelPort` is unset for non-Development callers) — `container-smoke/Program.cs:133-137` sets `Development` so startup succeeds there, but container-network HTTP UI-to-Server bearer transport and non-Development callers remain unverified at runtime. Settling check: boot the three published container images through `AddHexalithFoldersContainers` in an Aspire integration run and exercise `/alive`, a Dapr callback, and a UI page read + `/ready`.
- (F28 / gap-sweep, CONFIRMED high) Server outbound `IEventStoreGatewayClient` / `FoldersGatewayHumanBearerHandler` relays validated human `Authorization: Bearer` tokens to default plaintext `http://eventstore` with `AllowAutoRedirect = true`, cross-tenant pooled `UseCookies = true`, and no `BearerTransportPolicy.Validate` (`src/Hexalith.Folders.Server/FoldersServerHostComposition.cs:103-107`, `src/Hexalith.Folders.Server/Authentication/FoldersGatewayHumanBearerHandler.cs:10-30`) — Pre-existing untouched lines outside Story 13.2's diff and outside Approved Decision Q4 (which scoped outbound bearer-send validation to UI's `BearerTokenDelegatingHandler`). Fix by configuring `AllowAutoRedirect = false`, `UseCookies = false`, `LoopbackBypassProxy`, and `BearerTransportPolicy.Validate` on `IEventStoreGatewayClient` alongside Dapr sidecar invocation (`AddEventStoreDaprServiceInvocation`) or HTTPS `EventStore:Gateway:BaseAddress`.

## Deferred from: code review (2026-12-26) of story-rate-limiting-timeouts-body-caps-and-sensitive-value-filter-plan.md

- (F22, medium) Pre-existing untouched sibling query handlers pass raw `ex` to `_logger.LogWarning(ex, ...)` (`src/Hexalith.Folders/Queries/Audit/AuditRecordQueryHandler.cs:83-87`, `src/Hexalith.Folders/Queries/Audit/OperationTimelineQueryHandler.cs:89-93`, `src/Hexalith.Folders/Queries/Audit/OperationTimelineEntryQueryHandler.cs:83-87`, `src/Hexalith.Folders/Queries/Folders/WorkspaceTransitionEvidenceQueryHandler.cs:96-99`) and `src/Hexalith.Folders/Queries/ProviderReadiness/GetProviderBindingQueryHandler.cs:151-154` omits `ConvergedSensitiveValueFilter.ContainsDiagnosticLeak` in `SafeCorrelationId` — Pre-existing untouched files outside `d7f4f28e`; log only `ex.GetType().FullName` and screen `SafeCorrelationId` with `ContainsDiagnosticLeak` to match `AuditTrailQueryHandler` and `FolderScopedDiagnosticsQueryHandler`.
- (F23, medium) Pre-existing untouched `src/Hexalith.Folders.UI/Components/MetadataOnlyFolderTree.razor:55-59` emits `<span title="@fullPath">` wrapping `<RedactedField Disclosure="@pathDisclosure" Value="@displayName" />`; when `pathDisclosure` is `Visible` and `displayName` triggers `RedactedField`'s `ContainsDisclosureLeak` downgrade, the unscreened `fullPath` is still emitted into the HTML `title` attribute — Pre-existing untouched component outside `d7f4f28e`; omit or screen `title` whenever `ContainsDisclosureLeak(fullPath)` is true.
