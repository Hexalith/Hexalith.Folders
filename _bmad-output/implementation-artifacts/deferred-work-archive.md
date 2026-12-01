### DW-10: (Round-3 echo) `InMemoryFolderRepository` mixes `lock (_gate)` with an internal `ConcurrentDictionary`

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 4 (2026-05-20)"), 2026-08-24
location: InMemoryFolderRepository
reason: **(Round-3 echo)** `InMemoryFolderRepository` mixes `lock (_gate)` with an internal `ConcurrentDictionary` — the lock is the real serialization primitive. Deferred — style cleanup; revisit when an EventStore-backed repository replaces the in-memory implementation as the production default.
status: done 2026-08-28
archived: 2026-09-18
resolution: resolved by sweep bundle dw-inmemory-repository-lock-cleanup
resolution-undo: 0f576fc559595d239f0a8032672b2a2033e87f3e1ec77133cdd65ef323dca046 2026-08-28 7374617475733a206f70656e

### DW-11: (Round-3 echo) `FolderCommandRejected` projection/event-routing boundary between `IFolderEvent` (projection-bound) and `IRejectionEvent` (gateway-bound) is implicit

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 4 (2026-05-20)"), 2026-08-24
location: FolderCommandRejected
reason: **(Round-3 echo)** `FolderCommandRejected` projection/event-routing boundary between `IFolderEvent` (projection-bound) and `IRejectionEvent` (gateway-bound) is implicit. Deferred — design-level documentation work; introduce an explicit marker if a future projection consumes `IRejectionEvent`.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Server/FolderCommandRejected.cs:9-18 documents the rejection's wire/log/audit role and implements only IRejectionEvent; src/Hexalith.Folders/Projections/FolderList/FolderProjectionEnvelope.cs:5-8 restricts projection payloads to IFolderEvent.

### DW-12: Add gateway 5xx Theory cases for 503/505/507/599 in `ArchiveFolderEndpointShouldMapGatewayServerErrorsToSafeUnavailable`

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
location: ArchiveFolderEndpointShouldMapGatewayServerErrorsToSafeUnavailable
reason: Add gateway 5xx Theory cases for 503/505/507/599 in `ArchiveFolderEndpointShouldMapGatewayServerErrorsToSafeUnavailable`. Deferred — the `>= 500 and < 600` catch-all production arm covers the behavior; this is regression-trap coverage.
status: done 2026-08-28
archived: 2026-09-18
resolution: resolved by sweep bundle dw-archive-endpoint-hardening
resolution-undo: 6f917a24a4b79a2f7714e8b3186622f47192753a30463ad014765f32d9daddf9 2026-08-28 7374617475733a206f70656e

### DW-13: Add a `GatewayCorrelationRegex` header-injection Theory in `ArchiveFolderEndpointTests` proving CR/LF / oversized / control-character bytes are rejected before being reflected into `X-Correlation-Id`

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
location: GatewayCorrelationRegex
reason: Add a `GatewayCorrelationRegex` header-injection Theory in `ArchiveFolderEndpointTests` proving CR/LF / oversized / control-character bytes are rejected before being reflected into `X-Correlation-Id`. Deferred.
status: done 2026-08-28
archived: 2026-09-18
resolution: resolved by sweep bundle dw-archive-endpoint-hardening
resolution-undo: 6f917a24a4b79a2f7714e8b3186622f47192753a30463ad014765f32d9daddf9 2026-08-28 7374617475733a206f70656e

### DW-14: Add a cancel-mid-flight integration test to `ArchiveFolderProcessWiringTests` that exercises the in-processor cancellation/cleanup path (current `CancelledRequestShouldStopBeforeGatewayRoundTrip`…

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
location: ArchiveFolderProcessWiringTests
reason: Add a cancel-mid-flight integration test to `ArchiveFolderProcessWiringTests` that exercises the in-processor cancellation/cleanup path (current `CancelledRequestShouldStopBeforeGatewayRoundTrip` only verifies the HttpClient-level cancel before the request leaves the test). Deferred.
status: done 2026-08-28
archived: 2026-09-18
resolution: resolved by sweep bundle dw-archive-process-integration
resolution-undo: d36348236959b561c92d23156c47b3ced1f7bf75ebe08511194d0dafa28cce3e 2026-08-28 7374617475733a206f70656e

### DW-15: Replace `InProcessEventStoreGatewayClient.ToGatewayException`'s ad-hoc `FolderResultCode → HTTP status` mapping with a shared mapping path used by the production EventStore gateway

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
location: InProcessEventStoreGatewayClient.ToGatewayException
reason: Replace `InProcessEventStoreGatewayClient.ToGatewayException`'s ad-hoc `FolderResultCode → HTTP status` mapping with a shared mapping path used by the production EventStore gateway. Deferred — current test mapping is consistent with the safe-denial REST contract but duplicates logic.
status: done 2026-08-29
archived: 2026-09-18
resolution: resolved by sweep bundle dw-archive-gateway-canonical-mapping
resolution-undo: 131c1f336964dd52c5eba9e851a53d7590b7df8753625e01e11ab2eda25ad0ee 2026-08-29 7374617475733a206f70656e

### DW-16: Add `FolderCommandRejected` to `FolderArchiveMetadataLeakageTests` sentinel iteration so every `tests/fixtures/audit-leakage-corpus.json` value is asserted absent across the new rejection-event…

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
location: tests/fixtures/audit-leakage-corpus.json
reason: Add `FolderCommandRejected` to `FolderArchiveMetadataLeakageTests` sentinel iteration so every `tests/fixtures/audit-leakage-corpus.json` value is asserted absent across the new rejection-event payload. Deferred — the production `FolderCommandRejected.Create` factory canonicalizes all identifiers at construction time which mitigates the leak vector, but corpus-driven coverage remains a regression trap.
status: done 2026-08-29
archived: 2026-09-18
resolution: resolved by sweep bundle dw-archive-leakage-regression-coverage
resolution-undo: 97be6c1f7934e86d73a377d9abaf72fc20778f943083b4fcbdef5459ac0f70be 2026-08-29 7374617475733a206f70656e

### DW-17: Add `ArchiveRequestShouldReturnIdempotentReplayWhenSameKeyEquivalentPayloadIsResubmitted` integration test covering REST → gateway → `/process` → gate same-key + equivalent-payload replay path

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
location: ArchiveRequestShouldReturnIdempotentReplayWhenSameKeyEquivalentPayloadIsResubmitted
reason: Add `ArchiveRequestShouldReturnIdempotentReplayWhenSameKeyEquivalentPayloadIsResubmitted` integration test covering REST → gateway → `/process` → gate same-key + equivalent-payload replay path. Deferred — gate-unit and endpoint-unit replay coverage exists; the round-trip is unverified end-to-end.
status: done 2026-08-28
archived: 2026-09-18
resolution: resolved by sweep bundle dw-archive-process-integration
resolution-undo: d36348236959b561c92d23156c47b3ced1f7bf75ebe08511194d0dafa28cce3e 2026-08-28 7374617475733a206f70656e

### DW-18: Add a foreign-tenant smuggling integration test (`ArchiveRequestShouldRejectWhenEnvelopeTenantDisagreesWithAuthenticatedTenant`)

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
location: ArchiveRequestShouldRejectWhenEnvelopeTenantDisagreesWithAuthenticatedTenant
reason: Add a foreign-tenant smuggling integration test (`ArchiveRequestShouldRejectWhenEnvelopeTenantDisagreesWithAuthenticatedTenant`). Deferred — gate-unit coverage of `HasCompetingClientTenant` plus layered-auth tenant comparison at the request handler provide defense-in-depth.
status: done 2026-08-28
archived: 2026-09-18
resolution: resolved by sweep bundle dw-archive-process-integration
resolution-undo: d36348236959b561c92d23156c47b3ced1f7bf75ebe08511194d0dafa28cce3e 2026-08-28 7374617475733a206f70656e

### DW-19: Add a `DenyingFolderArchivePolicyEvidenceProvider` test fake and an integration test exercising the AC8 policy-denied path end-to-end through `/process`

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
location: FolderArchivePolicyOutcome.Denied
reason: Add a `DenyingFolderArchivePolicyEvidenceProvider` test fake and an integration test exercising the AC8 policy-denied path end-to-end through `/process`. Deferred to Epic 7 when the production policy provider lands; gate-unit coverage of `FolderArchivePolicyOutcome.Denied` exists.
status: done 2026-08-28
archived: 2026-09-18
resolution: resolved by sweep bundle dw-archive-process-integration
resolution-undo: d36348236959b561c92d23156c47b3ced1f7bf75ebe08511194d0dafa28cce3e 2026-08-28 7374617475733a206f70656e

### DW-21: `InMemoryFolderRepository` mixes `lock (_gate)` with an internal `ConcurrentDictionary`; the lock is the real serialization primitive and the dictionary's thread-safety adds nothing

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
location: InMemoryFolderRepository
reason: `InMemoryFolderRepository` mixes `lock (_gate)` with an internal `ConcurrentDictionary`; the lock is the real serialization primitive and the dictionary's thread-safety adds nothing. Deferred — style cleanup; revisit when an EventStore-backed `IFolderRepository` replaces the in-memory implementation as the production default.
status: done 2026-08-28
archived: 2026-09-18
resolution: resolved by sweep bundle dw-inmemory-repository-lock-cleanup
resolution-undo: 0f576fc559595d239f0a8032672b2a2033e87f3e1ec77133cdd65ef323dca046 2026-08-28 7374617475733a206f70656e

### DW-22: `SequentialRequestsShouldNotReusePriorLayeredAuthorizationEvidence` does not detect a scenario where the scoped accessor is accidentally re-registered as singleton; a singleton accessor with…

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
location: SequentialRequestsShouldNotReusePriorLayeredAuthorizationEvidence
reason: `SequentialRequestsShouldNotReusePriorLayeredAuthorizationEvidence` does not detect a scenario where the scoped accessor is accidentally re-registered as singleton; a singleton accessor with manual clearing in `finally` would also pass. Deferred — architectural test-design concern; revisit when DI lifetime auditing tooling is in place.
status: done 2026-08-29
archived: 2026-09-18
resolution: resolved by sweep bundle dw-archive-accessor-lifetime-guard
resolution-undo: 8074c733b44d14cabce95cbf923fe8eeda11ad3a80fa107663b65ae29345066c 2026-08-29 7374617475733a206f70656e

### DW-23: `FolderCommandRejected` is a new `IRejectionEvent` type; the projection/event-routing boundary between `IFolderEvent` (projection-bound) and `IRejectionEvent` (gateway-bound) is implicit

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 3 (2026-05-20)"), 2026-08-24
location: FolderCommandRejected
reason: `FolderCommandRejected` is a new `IRejectionEvent` type; the projection/event-routing boundary between `IFolderEvent` (projection-bound) and `IRejectionEvent` (gateway-bound) is implicit. Deferred — document the contract or introduce an explicit marker if a future projection consumes `IRejectionEvent`.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Server/FolderCommandRejected.cs:9-18 and src/Hexalith.Folders/Projections/FolderList/FolderProjectionEnvelope.cs:5-8 establish an explicit rejection-versus-domain-event boundary, resolving the projection ambiguity.

### DW-25: `FolderListProjection.Apply` throw-on-missing-create tears down multi-tenant rebuild while `FolderStateApply` is per-stream

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
location: FolderListProjection.Apply
reason: `FolderListProjection.Apply` throw-on-missing-create tears down multi-tenant rebuild while `FolderStateApply` is per-stream — asymmetric blast radius. Deferred — revisit when projection-rebuild tooling and replay diagnostics are introduced (Epic 6/7).
status: done 2026-08-28
archived: 2026-09-18
decision: 2026-08-28 Keep fail-fast rebuild — Treat missing-create ordering as repository corruption that must stop the rebuild and require operator intervention.
resolution: closed by human decision: Treat missing-create ordering as repository corruption that must stop the rebuild and require operator intervention.
decision: 2026-08-28 Keep fail-fast rebuild — Treat missing-create ordering as repository corruption that must stop the rebuild and require operator intervention.

### DW-26: `FolderArchiveAclEvidence` is an unsigned value object

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
location: FolderArchiveAclEvidence
reason: `FolderArchiveAclEvidence` is an unsigned value object — defense relies on trustworthy upstream `Allowed(...)` callers. Deferred — architectural concern, addresses with evidence-signing or capability-token redesign beyond Story 2.8.
status: done 2026-08-25
archived: 2026-09-18
resolution: closed by human decision: Document the trust boundary and treat evidence as an internal value inside the trusted server process.
decision: 2026-08-25 Accept in-process boundary — Document the trust boundary and treat evidence as an internal value inside the trusted server process.

### DW-29: `ArchiveFolder.PayloadTenantId` with malformed segment matching the authoritative tenant — narrow edge case. Deferred — revisit if payload-tenant smuggling becomes a verified threat.

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
location: ArchiveFolder.PayloadTenantId
reason: `ArchiveFolder.PayloadTenantId` with malformed segment matching the authoritative tenant — narrow edge case. Deferred — revisit if payload-tenant smuggling becomes a verified threat.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders/Aggregates/Folder/FolderCommandValidator.cs:62-70 validates and rejects reserved or invalid authoritative tenants before archive handling, including when a malformed payload tenant equals the authority.

### DW-30: `ArchiveFolderClientConformanceTests` parameter-order assertion is brittle to NSwag generator changes

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
location: ArchiveFolderClientConformanceTests
reason: `ArchiveFolderClientConformanceTests` parameter-order assertion is brittle to NSwag generator changes — currently passing. Deferred — relax to a set-equality assertion when a generator upgrade breaks it.
status: done 2026-09-02
archived: 2026-09-18
resolution: resolved by sweep bundle dw-generated-client-conformance
resolution-undo: ef4b096a597db99515c9fb5fd152ab76f1be034dca947c7297c3c5207593bd6f 2026-09-02 7374617475733a206f70656e

### DW-31: `FolderArchiveMetadataLeakageTests` asserts the validator's input restriction indirectly via factory defaults

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
location: FolderArchiveMetadataLeakageTests
reason: `FolderArchiveMetadataLeakageTests` asserts the validator's input restriction indirectly via factory defaults — gives confirmation, not coverage. Deferred — expand to a corpus-driven property test in a future hardening pass.
status: done 2026-08-29
archived: 2026-09-18
resolution: resolved by sweep bundle dw-archive-leakage-regression-coverage
resolution-undo: 97be6c1f7934e86d73a377d9abaf72fc20778f943083b4fcbdef5459ac0f70be 2026-08-29 7374617475733a206f70656e

### DW-32: Untested branches: `FolderArchivePolicyOutcome.ScopeMismatch`, several `FolderArchiveAclOutcome` variants, `FolderAppendOutcome.FingerprintConflict` mapping

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
location: FolderArchivePolicyOutcome.ScopeMismatch
reason: Untested branches: `FolderArchivePolicyOutcome.ScopeMismatch`, several `FolderArchiveAclOutcome` variants, `FolderAppendOutcome.FingerprintConflict` mapping — become live once the gate is wired into production. Deferred until that happens.
status: done 2026-08-29
archived: 2026-09-18
resolution: resolved by sweep bundle dw-archive-gate-outcome-coverage
resolution-undo: 42f54c5f9b4c96c48c0c8c4827569fd192cf4549979c3bcd8a2d0f77e64b9233 2026-08-29 7374617475733a206f70656e

### DW-33: `FolderArchiveTenantGate(TimeProvider)` constructor never exercised by tests or production callers. Deferred — moot until the gate is wired.

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
location: n/a
reason: `FolderArchiveTenantGate(TimeProvider)` constructor never exercised by tests or production callers. Deferred — moot until the gate is wired.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs:45-46 registers TimeProvider.System and FolderArchiveTenantGate; tests/Hexalith.Folders.IntegrationTests/ArchiveFolderProcessWiringTests.cs:734-735,769-770 injects a fixed TimeProvider through the host and exercises the two-argument primary constructor.

### DW-35: `EffectivePermissionsActionCatalog` insertion order untested — cosmetic until a positional consumer appears. Deferred.

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
location: EffectivePermissionsActionCatalog
reason: `EffectivePermissionsActionCatalog` insertion order untested — cosmetic until a positional consumer appears. Deferred.
status: done 2026-08-29
archived: 2026-09-18
resolution: resolved by sweep bundle dw-effective-action-contracts
resolution-undo: 8c06abcaac18bf48049224e367f28b74323a66545b9d73cdbce66560c048d443 2026-08-29 7374617475733a206f70656e

### DW-36: `IFolderEvent` interface coupling — `FolderProjectionEnvelope.Event` was widened from `FolderCreated` to `IFolderEvent`

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation (2026-05-20)"), 2026-08-24
location: FolderProjectionEnvelope.Event
reason: `IFolderEvent` interface coupling — `FolderProjectionEnvelope.Event` was widened from `FolderCreated` to `IFolderEvent`. Other consumers of the envelope (workers, snapshots, generated code, tests outside this diff) must remain consistent. Deferred — broader event-interface design beyond Story 2.8 scope.
status: done 2026-09-01
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders/Projections/FolderList/FolderProjectionEnvelope.cs:5-8 accepts IFolderEvent, and tests/Hexalith.Folders.Workers.Tests/SemanticIndexingProcessManagerTests.cs:173-181 verifies an archived event through the widened envelope.

### DW-43: `DiagnosticSentinels` on `FolderLifecycleStatusReadModelSnapshot` is never read by the handler

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusReadModelSnapshot.cs:12
reason: `DiagnosticSentinels` on `FolderLifecycleStatusReadModelSnapshot` is never read by the handler [`src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusReadModelSnapshot.cs:12`] — deferred, harmless dead state; may anchor future redaction-enforcement logic.
status: done 2026-09-01
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Tests/Queries/Folders/FolderLifecycleStatusMetadataLeakageTests.cs:53-75 now uses DiagnosticSentinels as an active redaction negative control and proves each sentinel is absent from the serialized response.

### DW-44: `HasNoBindingReferences` duplicates `HasValue` logic [`src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:321-326`] — deferred, cosmetic consolidation.

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:321-326
reason: `HasNoBindingReferences` duplicates `HasValue` logic [`src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:321-326`] — deferred, cosmetic consolidation.
status: done 2026-09-02
archived: 2026-09-18
resolution: resolved by sweep bundle dw-lifecycle-result-normalization
resolution-undo: 20384003a3ab721aa676d555ac211048ed294c230b6d2536c139f25928f3d33e 2026-09-02 7374617475733a206f70656e

### DW-46: `FolderLifecycleProjectionState.Unknown` is handled by the switch's `_` arm, never matched by name

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:117-132
reason: `FolderLifecycleProjectionState.Unknown` is handled by the switch's `_` arm, never matched by name [`src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:117-132`] — deferred, cosmetic.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:154-156 explicitly returns FolderLifecycleProjectionState.Unknown for the relevant state.

### DW-47: Test files use `ConfigureAwait(true)` while production handler uses `ConfigureAwait(false)` [`tests/Hexalith.Folders.Tests/Queries/Folders/*.cs`] — deferred, style inconsistency.

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: tests/Hexalith.Folders.Tests/Queries/Folders/*.cs
reason: Test files use `ConfigureAwait(true)` while production handler uses `ConfigureAwait(false)` [`tests/Hexalith.Folders.Tests/Queries/Folders/*.cs`] — deferred, style inconsistency.
status: done 2026-09-02
archived: 2026-09-18
resolution: resolved by sweep bundle dw-lifecycle-test-hygiene
resolution-undo: 9ffcf9ab21c47fbee1041561963d8a61a6e0c8d5a978d40e48b6584ea52dfbcb 2026-09-02 7374617475733a206f70656e

### DW-48: `ActorSafeIdentifier: "actor_present"` magic string [`src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:43`] — deferred, extract to a named constant.

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:43
reason: `ActorSafeIdentifier: "actor_present"` magic string [`src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:43`] — deferred, extract to a named constant.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:16,56-61 extracts and uses ActorPresentIdentifier.

### DW-49: `AllowedOutcome` and `DeniedSafeOutcome` string constants in handler instead of an enum

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:12-13
reason: `AllowedOutcome` and `DeniedSafeOutcome` string constants in handler instead of an enum [`src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:12-13`] — deferred, parallel representation to `Code` invites drift.
status: done 2026-09-02
archived: 2026-09-18
resolution: resolved by sweep bundle dw-lifecycle-result-normalization
resolution-undo: 20384003a3ab721aa676d555ac211048ed294c230b6d2536c139f25928f3d33e 2026-09-02 7374617475733a206f70656e

### DW-50: `ReasonCode` null-coalesce ordering is inconsistent across branches and can bury handler-determined reasons

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:93-99,126,189-194,279-287
reason: `ReasonCode` null-coalesce ordering is inconsistent across branches and can bury handler-determined reasons [`src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:93-99,126,189-194,279-287`] — deferred, refactor pass to consolidate.
status: done 2026-09-02
archived: 2026-09-18
resolution: resolved by sweep bundle dw-lifecycle-result-normalization
resolution-undo: 20384003a3ab721aa676d555ac211048ed294c230b6d2536c139f25928f3d33e 2026-09-02 7374617475733a206f70656e

### DW-51: Snapshot freshness mutation idiom repeated and `ProjectionWatermark` preserved on `Unavailable` outcomes

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:93-99,189-194,279-287
reason: Snapshot freshness mutation idiom repeated and `ProjectionWatermark` preserved on `Unavailable` outcomes [`src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:93-99,189-194,279-287`] — deferred, refactor pass.
status: done 2026-09-02
archived: 2026-09-18
resolution: resolved by sweep bundle dw-lifecycle-result-normalization
resolution-undo: 20384003a3ab721aa676d555ac211048ed294c230b6d2536c139f25928f3d33e 2026-09-02 7374617475733a206f70656e

### DW-52: `LifecycleStatusClientConformanceTests` asserts `methods.Single(m => ...)` and locks NSwag parameter mangling

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: tests/Hexalith.Folders.Client.Tests/LifecycleStatusClientConformanceTests.cs
reason: `LifecycleStatusClientConformanceTests` asserts `methods.Single(m => ...)` and locks NSwag parameter mangling [`tests/Hexalith.Folders.Client.Tests/LifecycleStatusClientConformanceTests.cs`] — deferred, brittle to generator upgrades.
status: done 2026-09-02
archived: 2026-09-18
resolution: resolved by sweep bundle dw-generated-client-conformance
resolution-undo: ef4b096a597db99515c9fb5fd152ab76f1be034dca947c7297c3c5207593bd6f 2026-09-02 7374617475733a206f70656e

### DW-53: `MapFoldersServerEndpointsShouldRegisterLifecycleStatusRoute` builds an app without `await using` disposal

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: tests/Hexalith.Folders.Server.Tests/FolderLifecycleStatusEndpointTests.cs
reason: `MapFoldersServerEndpointsShouldRegisterLifecycleStatusRoute` builds an app without `await using` disposal [`tests/Hexalith.Folders.Server.Tests/FolderLifecycleStatusEndpointTests.cs`] — deferred, resource leak in test process.
status: done 2026-09-02
archived: 2026-09-18
resolution: resolved by sweep bundle dw-lifecycle-test-hygiene
resolution-undo: 9ffcf9ab21c47fbee1041561963d8a61a6e0c8d5a978d40e48b6584ea52dfbcb 2026-09-02 7374617475733a206f70656e

### DW-54: `FolderLifecycleStatusTestSupport` builds `EventStoreClaimTransformEvidence.Allowed(...)` with nullable tenant/principal parameters

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: tests/Hexalith.Folders.Tests/Queries/Folders/FolderLifecycleStatusTestSupport.cs
reason: `FolderLifecycleStatusTestSupport` builds `EventStoreClaimTransformEvidence.Allowed(...)` with nullable tenant/principal parameters [`tests/Hexalith.Folders.Tests/Queries/Folders/FolderLifecycleStatusTestSupport.cs`] — deferred, opaque test scaffolding.
status: done 2026-09-02
archived: 2026-09-18
resolution: resolved by sweep bundle dw-lifecycle-test-hygiene
resolution-undo: 9ffcf9ab21c47fbee1041561963d8a61a6e0c8d5a978d40e48b6584ea52dfbcb 2026-09-02 7374617475733a206f70656e

### DW-55: Lifecycle 200 response does not echo `taskId` body field even when `X-Hexalith-Task-Id` is read

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs:107-119
reason: Lifecycle 200 response does not echo `taskId` body field even when `X-Hexalith-Task-Id` is read [`src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs:107-119`] — deferred, requires contract update to declare `taskId` in `FolderLifecycleStatus`.
status: done 2026-08-25
archived: 2026-09-18
resolution: closed by human decision: Document the response header as the canonical transport-level task correlation.
decision: 2026-08-25 Keep response header — Document the response header as the canonical transport-level task correlation.

### DW-60: `EffectivePermissionsTaskScope.AllowedActions` is `IReadOnlySet<string>` without an enforced comparer

origin: migrated from legacy ledger ("Deferred from: code review of 2-5-inspect-effective-permissions (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Authorization/EffectivePermissionsTaskScope.cs
reason: `EffectivePermissionsTaskScope.AllowedActions` is `IReadOnlySet<string>` without an enforced comparer [`src/Hexalith.Folders/Authorization/EffectivePermissionsTaskScope.cs`] — deferred, testing-only seam; production task-scope projection must construct the set with `StringComparer.Ordinal` to match the action catalog. Document the contract on the type when the production task-scope projection lands.
status: done 2026-08-29
archived: 2026-09-18
resolution: resolved by sweep bundle dw-effective-action-contracts
resolution-undo: 8c06abcaac18bf48049224e367f28b74323a66545b9d73cdbce66560c048d443 2026-08-29 7374617475733a206f70656e

### DW-64: `InvalidFolderMetadata` collapses length / control-char / forbidden-term failures into a single code

origin: migrated from legacy ledger ("Deferred from: code review of 2-3-create-folders-within-a-tenant (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Aggregates/Folder/FolderCommandValidator.cs:64-79
reason: `InvalidFolderMetadata` collapses length / control-char / forbidden-term failures into a single code [`src/Hexalith.Folders/Aggregates/Folder/FolderCommandValidator.cs:64-79`] — deferred, pre-existing coarse-grained pattern (Story 2.2 makes the same trade-off); splitting requires expanding the public code surface and updating consumer error-handling.
status: done 2026-08-25
archived: 2026-09-18
resolution: closed by human decision: Document the stable, non-revealing coarse code as deliberate.
decision: 2026-08-25 Keep coarse code — Document the stable, non-revealing coarse code as deliberate.

### DW-75: Removal of `--no-build` from generator-invoking tests adds an incremental MSBuild check per test

origin: migrated from legacy ledger ("Deferred from: code review of 1-14-wire-contract-spine-drift-and-generated-client-ci-gates (2026-05-17)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/ParityOracleGeneratorTests.cs:404
reason: Removal of `--no-build` from generator-invoking tests adds an incremental MSBuild check per test [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/ParityOracleGeneratorTests.cs:404`]. Accepted trade-off for the `obj/` lock race; `[Collection("ParityOracleGenerator")]` keeps it serial.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: Commit 2ff62a7; tests/Hexalith.Folders.Contracts.Tests/OpenApi/ParityOracleGeneratorTests.cs:406 invokes dotnet run with --no-restore and --no-build.

### DW-79: Per-file allow-list pattern in negative-scope test

origin: migrated from legacy ledger ("Deferred from: code review of 1-14-wire-contract-spine-drift-and-generated-client-ci-gates (2026-05-17)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/TenantFolderProviderContractGroupTests.cs:286-298
reason: Per-file allow-list pattern in negative-scope test [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/TenantFolderProviderContractGroupTests.cs:286-298`]. Allows only `contract-spine.yml`; Stories 1.15/1.16 will add more entries one at a time. Consider an expected-set assertion when 1.15 lands.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Contracts.Tests/OpenApi/TenantFolderProviderContractGroupTests.cs:353-366 asserts the complete expected set of five workflows.

### DW-85: `read_consistency_class` enum mixes underscore (`not_applicable`) and hyphen (`eventually-consistent`) forms

origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle round 3 (2026-05-17)"), 2026-08-24
location: tests/tools/parity-oracle-generator/Program.cs ReadConsistencyClass
reason: `read_consistency_class` enum mixes underscore (`not_applicable`) and hyphen (`eventually-consistent`) forms [`tests/tools/parity-oracle-generator/Program.cs ReadConsistencyClass`, `tests/fixtures/parity-contract.schema.json`] — intentional schema choice that survived prior reviews; harmonize during a future schema-cleanup sweep.
status: done 2026-08-25
archived: 2026-09-18
resolution: closed by human decision: Accept not_applicable as the established exceptional sentinel and retain the existing wire vocabulary.
decision: 2026-08-25 Keep vocabulary — Accept not_applicable as the established exceptional sentinel and retain the existing wire vocabulary.

### DW-90: Test-helper `LoadOperationIds` only recognizes lowercase canonical HTTP verbs

origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle (2026-05-17)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/ParityOracleGeneratorTests.cs:283-290
reason: Test-helper `LoadOperationIds` only recognizes lowercase canonical HTTP verbs (`tests/Hexalith.Folders.Contracts.Tests/OpenApi/ParityOracleGeneratorTests.cs:283-290`). Divergence from generator's case-insensitivity would underestimate inventory; harmless until contract authors use uppercase verbs.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Contracts.Tests/OpenApi/ParityOracleGeneratorTests.cs:457-459 verifies that generated HTTP verbs are lowercased.

### DW-97: Empty-parameter-name corner case slips through `EnsureParameter`

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generation/Shared/YamlContractLoader.cs:148-154
reason: Empty-parameter-name corner case slips through `EnsureParameter` (`src/Hexalith.Folders.Client/Generation/Shared/YamlContractLoader.cs:148-154`). Fail-closed-at-compile is acceptable for impossible-from-current-spine input.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: Commit b117e56; src/Hexalith.Folders.Client/Generation/Program.cs:198-213 rejects empty or mismatched normalized parameter names.

### DW-100: `Process.WaitForExit(10_000)` after `Kill(entireProcessTree)` return value ignored; Windows handle-release race on `Directory.Delete`

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:241-256
reason: `Process.WaitForExit(10_000)` after `Kill(entireProcessTree)` return value ignored; Windows handle-release race on `Directory.Delete` (`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:241-256`). Resolves together with the Round-3 deferred tempdir-cleanup race.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: Commit b117e56; tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:308-331 terminates and drains the spawned process.

### DW-104: Generator csproj relies on MSBuild item-ordering to exclude `Shared/**/*.cs` (`src/Hexalith.Folders.Client/Generation/Hexalith.Folders.Client.Generation.csproj:5-7`).

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generation/Hexalith.Folders.Client.Generation.csproj:5-7
reason: Generator csproj relies on MSBuild item-ordering to exclude `Shared/**/*.cs` (`src/Hexalith.Folders.Client/Generation/Hexalith.Folders.Client.Generation.csproj:5-7`).
status: done 2026-09-01
archived: 2026-09-18
resolution: already resolved: Commit b117e56 and src/Hexalith.Folders.Client/Generation/Hexalith.Folders.Client.Generation.csproj:7-16 explicitly remove Shared/**/*.cs from compilation and consume the shared code through a ProjectReference.

### DW-107: Generator test `HelperGenerationTargetRegeneratesWhenContractSpineChanges` writes mutated spine via `Encoding.UTF8` with BOM preamble

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:214-218
reason: Generator test `HelperGenerationTargetRegeneratesWhenContractSpineChanges` writes mutated spine via `Encoding.UTF8` with BOM preamble (`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:214-218`).
status: done 2026-08-28
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:295-296 uses Encoding.UTF8 under the .NET 10 SDK pinned by global.json; modern Encoding.UTF8 is BOM-less, so the alleged BOM preamble is not emitted.

### DW-111: Generation subproject offline-build reliance (`src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj:46`)

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 2 (2026-05-15)"), 2026-08-24
location: src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj:46
reason: Generation subproject offline-build reliance (`src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj:46`) — `dotnet run --project Generation\Hexalith.Folders.Client.Generation.csproj` requires successful restore on every host build; fresh checkout without NuGet cache fails. Belongs to Story 1.14 (CI gates).
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: Commit 1efdb19; .github/workflows/contract-spine.yml:31-39 restores before running build and contract gates.

### DW-114: Defensive validation for zero-document YAML (`src/Hexalith.Folders.Client/Generation/Program.cs:398-400`) — spine always has at least one document; `yaml.Documents[0]` is safe in practice.

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 2 (2026-05-15)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generation/Program.cs:398-400
reason: Defensive validation for zero-document YAML (`src/Hexalith.Folders.Client/Generation/Program.cs:398-400`) — spine always has at least one document; `yaml.Documents[0]` is safe in practice.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: Commit b117e56; src/Hexalith.Folders.Client/Generation/Shared/YamlContractLoader.cs:14-25 rejects YAML streams containing zero documents.

### DW-115: Defensive validation for bare-filename `outputPath`

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 2 (2026-05-15)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generation/Program.cs:27
reason: Defensive validation for bare-filename `outputPath` (`src/Hexalith.Folders.Client/Generation/Program.cs:27`) — MSBuild target always provides absolute path; only triggers under direct CLI invocation with a bare filename.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Client/Generation/Program.cs:38 safely falls back to '.' when Path.GetDirectoryName(outputPath) is null.

### DW-118: W2: Cross-redaction invariant between record-level `redaction.visibility: redacted` and per-field `evidenceTimestamp.precision: redacted` (and similar paired fields on `actorReference`,…

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups follow-up (2026-05-15)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: AuditRecord, AuditTrailEntryRedacted example
reason: W2: Cross-redaction invariant between record-level `redaction.visibility: redacted` and per-field `evidenceTimestamp.precision: redacted` (and similar paired fields on `actorReference`, `operationId`, future audience-conditional fields) is unenforced. A server could legitimately emit `record-redacted` with `evidenceTimestamp.precision: exact` and a real timestamp. Fix needs the same JSON-Schema-2020-12 `if/then` conditional design pattern P-Schema-8 used for trust/freshness; best bundled with the operator-audience hardening story that closes D4 (`AuditRecord` correlation-ID exposure). (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: AuditRecord, AuditTrailEntryRedacted example`)
status: done 2026-08-28
archived: 2026-09-18
resolution: already resolved: Commit 5d13a83a; src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:9470-9490 forbids exact values under redacted timestamp states, with regression coverage at tests/Hexalith.Folders.Contracts.Tests/OpenApi/AuditOpsConsoleContractGroupTests.cs:547-587.

### DW-119: W3: `PrincipalMismatchSafeDenialProblem` example uses HTTP 404 + `category: not_found`

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups follow-up (2026-05-15)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: PrincipalMismatchSafeDenialProblem
reason: W3: `PrincipalMismatchSafeDenialProblem` example uses HTTP 404 + `category: not_found`. Other tenant/principal-related safe-denial paths in the corpus map to `tenant_access_denied`. Speculative drift without a fuller cross-corpus check. Revisit alongside the audience-equivalence rework that defines canonical category mappings for principal-mismatch scenarios. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: PrincipalMismatchSafeDenialProblem`)
status: done 2026-08-25
archived: 2026-09-18
resolution: closed by human decision: Accept not_found as the intentional existence-hiding principal-mismatch response.
decision: 2026-08-25 Keep safe 404 — Accept not_found as the intentional existence-hiding principal-mismatch response.

### DW-120: Historical Story 1.11 resolution summary

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: n/a
reason: Resolved 2026-05-15 by Story 1.11 continuation: P-Schema-1 through P-Schema-9, P-Test-1, P-Test-3, P-Sweep-1, and D5 are closed in the OpenAPI contract, contract notes, and focused contract tests. Historical entries remain below for traceability.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: Commit 8d339b8; tests/Hexalith.Folders.Contracts.Tests/OpenApi/AuditOpsConsoleContractGroupTests.cs:548-650 covers the audit and operations-console contract group.

### DW-121: P-Schema-1: `DiagnosticBase` + `allOf` + `additionalProperties: false` JSON Schema gotcha

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: DiagnosticBase, LockDiagnostics, DirtyStateDiagnostics, FailedOperationDiagnostics, ProviderStatusDiagnostics, SyncStatusDiagnostics, ProjectionFreshnessDiagnostics
reason: RESOLVED 2026-05-15: P-Schema-1: `DiagnosticBase` + `allOf` + `additionalProperties: false` JSON Schema gotcha. Strict JSON Schema 2020-12 validators reject subclass-added properties because each `allOf` member evaluates `additionalProperties` independently. Fix: replace base `additionalProperties: false` with `unevaluatedProperties: false` on the composed `allOf` schemas. Needs coordination across `DiagnosticBase` + 6 subclasses (`LockDiagnostics`, `DirtyStateDiagnostics`, `FailedOperationDiagnostics`, `ProviderStatusDiagnostics`, `SyncStatusDiagnostics`, `ProjectionFreshnessDiagnostics`) + 7 example payloads + the foundation tests that may assert specific additionalProperties behavior. Best owned by Story 1.12 (NSwag SDK generation) where strict-mode validation lands. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: DiagnosticBase, LockDiagnostics, DirtyStateDiagnostics, FailedOperationDiagnostics, ProviderStatusDiagnostics, SyncStatusDiagnostics, ProjectionFreshnessDiagnostics`)
status: done 2026-05-15
archived: 2026-09-18
resolution: Closed by the Story 1.11 continuation in the OpenAPI contract, contract notes, and focused contract tests.

### DW-122: P-Schema-2: `AuditRecord` redaction shape leaks timing

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: AuditRecord, AuditRecordRedacted example
reason: RESOLVED 2026-05-15: P-Schema-2: `AuditRecord` redaction shape leaks timing (`evidenceTimestamp`) and actor identity (`actorReference`) on redacted records. Wrapping the leaky fields in audience-gated `RedactionMetadata` requires design choices (bucketed timestamps vs. sentinel replacement, optional vs. null) plus example regeneration and audit-leakage-corpus alignment. Best owned alongside the operator-audience hardening story. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: AuditRecord, AuditRecordRedacted example`)
status: done 2026-05-15
archived: 2026-09-18
resolution: Closed by the Story 1.11 continuation in the OpenAPI contract, contract notes, and focused contract tests.

### DW-123: P-Schema-3: `DiagnosticBase.audience` is a required body field that lets callers A/B-test their credentials and observe a `consumer` → `authorized_operator` flip

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: DiagnosticBase, 7 example payloads, AuditOpsConsoleContractGroupTests
reason: P-Schema-3: `DiagnosticBase.audience` is a required body field that lets callers A/B-test their credentials and observe a `consumer` → `authorized_operator` flip. Decision D9 chose "remove audience from body". Deferred because the change touches the base schema, every diagnostic subclass example, and the audience-checking tests. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: DiagnosticBase, 7 example payloads, AuditOpsConsoleContractGroupTests`)
status: done 2026-08-25
archived: 2026-09-18
resolution: closed by human decision: Supersede historical D9 and accept the current explicit audience discriminator as the implemented v1 contract.
decision: 2026-08-25 Retain audience — Supersede historical D9 and accept the current explicit audience discriminator as the implemented v1 contract.

### DW-124: P-Schema-4: `DiagnosticBase.fieldClassifications` is optional with no `minItems`, allowing operator responses to omit the array entirely

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: DiagnosticBase, 7 example payloads
reason: RESOLVED 2026-05-15: P-Schema-4: `DiagnosticBase.fieldClassifications` is optional with no `minItems`, allowing operator responses to omit the array entirely. Requires audience-conditional schema or a split into consumer/operator variants plus example regeneration. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: DiagnosticBase, 7 example payloads`)
status: done 2026-05-15
archived: 2026-09-18
resolution: Closed by the Story 1.11 continuation in the OpenAPI contract, contract notes, and focused contract tests.

### DW-125: P-Schema-5: `ReadinessDiagnostics` schema lacks provider/folder/workspace summary references called out by AC 5 and the operation-inventory row

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: ReadinessDiagnostics, ReadinessDiagnostics example
reason: RESOLVED 2026-05-15: P-Schema-5: `ReadinessDiagnostics` schema lacks provider/folder/workspace summary references called out by AC 5 and the operation-inventory row. Add operator-audience-gated summary fields (`DiagnosticSafeIdentifier` + `RedactionMetadata`). (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: ReadinessDiagnostics, ReadinessDiagnostics example`)
status: done 2026-05-15
archived: 2026-09-18
resolution: Closed by the Story 1.11 continuation in the OpenAPI contract, contract notes, and focused contract tests.

### DW-126: P-Schema-6: `LockDiagnostics.lockReference` and `ProviderStatusDiagnostics.providerBindingReference` field-presence is an audience oracle (present for operator, absent for consumer)

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: LockDiagnostics, ProviderStatusDiagnostics
reason: RESOLVED 2026-05-15: P-Schema-6: `LockDiagnostics.lockReference` and `ProviderStatusDiagnostics.providerBindingReference` field-presence is an audience oracle (present for operator, absent for consumer). Coordinated with audience-conditional schema work above. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: LockDiagnostics, ProviderStatusDiagnostics`)
status: done 2026-05-15
archived: 2026-09-18
resolution: Closed by the Story 1.11 continuation in the OpenAPI contract, contract notes, and focused contract tests.

### DW-127: P-Schema-7: `OperationTimelineEntry.workspaceId` leaks cross-workspace evidence to callers authorized for the folder but not the specific workspace

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: OperationTimelineEntry
reason: RESOLVED 2026-05-15: P-Schema-7: `OperationTimelineEntry.workspaceId` leaks cross-workspace evidence to callers authorized for the folder but not the specific workspace. Gate via audience-aware redaction. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: OperationTimelineEntry`)
status: done 2026-05-15
archived: 2026-09-18
resolution: Closed by the Story 1.11 continuation in the OpenAPI contract, contract notes, and focused contract tests.

### DW-128: P-Schema-8: No cross-field consistency invariant between `DiagnosticTrustEvidence.availability` and `FreshnessMetadata.stale`

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: DiagnosticTrustEvidence, FreshnessMetadata
reason: RESOLVED 2026-05-15: P-Schema-8: No cross-field consistency invariant between `DiagnosticTrustEvidence.availability` and `FreshnessMetadata.stale`. Schema accepts contradictory pairs. Fix needs JSON-Schema-2020-12 `if/then` conditionals or a refactor into a single state machine. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: DiagnosticTrustEvidence, FreshnessMetadata`)
status: done 2026-05-15
archived: 2026-09-18
resolution: Closed by the Story 1.11 continuation in the OpenAPI contract, contract notes, and focused contract tests.

### DW-129: P-Schema-9: Opaque-identifier patterns are inconsistent across siblings

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: OpaqueIdentifier, ContentHashReference, ChangedPathEvidence, AuditRecord, ProviderStatusDiagnostics
reason: RESOLVED 2026-05-15: P-Schema-9: Opaque-identifier patterns are inconsistent across siblings (`actorref_` min 7, `digest_` min 9, `changeref_` min 6, `provref_` min 8). Factor a shared `PrefixedOpaqueIdentifier` schema and normalize. Cross-cutting; touches Stories 1.7-1.11 patterns. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: OpaqueIdentifier, ContentHashReference, ChangedPathEvidence, AuditRecord, ProviderStatusDiagnostics`)
status: done 2026-05-15
archived: 2026-09-18
resolution: Closed by the Story 1.11 continuation in the OpenAPI contract, contract notes, and focused contract tests.

### DW-132: P-Test-1: Cursor/filter tamper, principal-mismatch, invalid-sort, boundary-duplicate, empty-page negative-case tests absent (AC 19 / AC 22 / Tasks line 100)

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/AuditOpsConsoleContractGroupTests.cs
reason: RESOLVED 2026-05-15: P-Test-1: Cursor/filter tamper, principal-mismatch, invalid-sort, boundary-duplicate, empty-page negative-case tests absent (AC 19 / AC 22 / Tasks line 100). Adding explicit negative tests requires representative cursor/principal fixtures or a runtime test harness; best owned by Story 1.13/1.14 contract-test-harness work. (`tests/Hexalith.Folders.Contracts.Tests/OpenApi/AuditOpsConsoleContractGroupTests.cs`)
status: done 2026-05-15
archived: 2026-09-18
resolution: Closed by the Story 1.11 continuation in the OpenAPI contract, contract notes, and focused contract tests.

### DW-133: P-Test-2: `audit_access_denied` requirement is enforced only on `AuditOperationIds`, not on ops-console diagnostic operations that also declare it in canonical-error-categories

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/AuditOpsConsoleContractGroupTests.cs:AuditOpsConsoleQueries_OmitIdempotencyAndDeclareReadConsistencySafeDenial
reason: P-Test-2: `audit_access_denied` requirement is enforced only on `AuditOperationIds`, not on ops-console diagnostic operations that also declare it in canonical-error-categories. Per-op canonical-category audit needed before broadening. (`tests/Hexalith.Folders.Contracts.Tests/OpenApi/AuditOpsConsoleContractGroupTests.cs:AuditOpsConsoleQueries_OmitIdempotencyAndDeclareReadConsistencySafeDenial`)
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Contracts.Tests/OpenApi/AuditOpsConsoleContractGroupTests.cs:117-130 verifies the current operations-console category arrays, which intentionally omit audit_access_denied.

### DW-134: P-Test-3: Examples for `AuditTrailPage` / `OperationTimelinePage` cover only the single-result case

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: components.examples
reason: RESOLVED 2026-05-15: P-Test-3: Examples for `AuditTrailPage` / `OperationTimelinePage` cover only the single-result case. Add named synthetic examples for zero results, exactly-limit boundary, beyond-last cursor, empty-page continuation, multi-tenant denial parity, and operator-disposition spectrum (Tasks line 86). Several hundred lines of example YAML; defer alongside the audience-equivalence rework. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: components.examples`)
status: done 2026-05-15
archived: 2026-09-18
resolution: Closed by the Story 1.11 continuation in the OpenAPI contract, contract notes, and focused contract tests.

### DW-135: P-Sweep-1: `CanonicalErrorCategory` / `WorkspaceErrorCategory` enum widening

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: all Stories 1.7-1.10 operations
reason: RESOLVED 2026-05-15: P-Sweep-1: `CanonicalErrorCategory` / `WorkspaceErrorCategory` enum widening (`projection_stale`, `projection_unavailable`, `failed_operation`) not propagated to Stories 1.7-1.10 operations' `x-hexalith-canonical-error-categories` arrays. Cross-story sweep; best owned by Story 1.12 or 1.14. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: all Stories 1.7-1.10 operations`)
status: done 2026-05-15
archived: 2026-09-18
resolution: Closed by the Story 1.11 continuation in the OpenAPI contract, contract notes, and focused contract tests.

### DW-137: D2: `tests/Hexalith.Folders.Testing.Tests/Helpers/SpineContractAssertions.cs` was edited outside the spec's `Allowed Files And Forbidden Work` list (the helper sits under…

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: tests/Hexalith.Folders.Testing.Tests/Helpers/SpineContractAssertions.cs
reason: D2: `tests/Hexalith.Folders.Testing.Tests/Helpers/SpineContractAssertions.cs` was edited outside the spec's `Allowed Files And Forbidden Work` list (the helper sits under `tests/Hexalith.Folders.Testing.Tests/`, not `tests/Hexalith.Folders.Contracts.Tests/` or `tests/tools/`). The edit is logically required for Story 1.11 to own the ops-console path family, so record as an explicit scope expansion in the story's Change Log rather than reverting. (`tests/Hexalith.Folders.Testing.Tests/Helpers/SpineContractAssertions.cs`)
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: _bmad-output/implementation-artifacts/1-11-author-audit-and-ops-console-query-contract-groups.md:394 records and accepts the SpineContractAssertions scope expansion.

### DW-140: D5: `OperatorDispositionLabel` enum includes `auto_recovering` and `available`, but no synthetic example exercises either value

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: examples
reason: RESOLVED 2026-05-15: D5: `OperatorDispositionLabel` enum includes `auto_recovering` and `available`, but no synthetic example exercises either value. Cosmetic test gap; bundle into the boundary-scenario examples patch. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: examples`, `tests/Hexalith.Folders.Contracts.Tests/OpenApi/AuditOpsConsoleContractGroupTests.cs`)
status: done 2026-05-15
archived: 2026-09-18
resolution: Closed by the Story 1.11 continuation in the OpenAPI contract, contract notes, and focused contract tests.

### DW-141: W1: Negative-test cases for duplicate `operationId`, missing required `x-hexalith-*` metadata, mutating-without-idempotency, and read-without-read-consistency are not exercised

origin: migrated from legacy ledger ("Deferred from: code review of 1-10-author-commit-and-workspace-status-contract-groups (2026-05-14)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/CommitStatusContractGroupTests.cs:1694
reason: W1: Negative-test cases for duplicate `operationId`, missing required `x-hexalith-*` metadata, mutating-without-idempotency, and read-without-read-consistency are not exercised. AC12 minimum-matrix gap; better owned by Story 1.14 (Contract Spine CI gates). (`tests/Hexalith.Folders.Contracts.Tests/OpenApi/CommitStatusContractGroupTests.cs:1694`)
status: done 2026-08-25
archived: 2026-09-18
resolution: already resolved: tests/tools/parity-oracle-generator/Program.cs:162,208; tests/Hexalith.Folders.Contracts.Tests/OpenApi/ParityOracleGeneratorTests.cs:167; and GovernanceCompletenessGateTests.cs:538 now reject duplicate operation IDs and missing mutation/read metadata with negative controls.

### DW-142: W2: No assertion that `hexalith.folders.v1.yaml` parses as a valid OpenAPI 3.1 document

origin: migrated from legacy ledger ("Deferred from: code review of 1-10-author-commit-and-workspace-status-contract-groups (2026-05-14)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/CommitStatusContractGroupTests.cs:LoadYamlMapping
reason: W2: No assertion that `hexalith.folders.v1.yaml` parses as a valid OpenAPI 3.1 document — the test currently only loads the file via `YamlStream`. Pre-existing across all contract-group tests; better owned by Story 1.6 foundation tests. (`tests/Hexalith.Folders.Contracts.Tests/OpenApi/CommitStatusContractGroupTests.cs:LoadYamlMapping`)
status: done 2026-08-25
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj:17,34 and .github/workflows/contract-spine.yml:31 restore NSwag and parse, generate, and build the OpenAPI document in the required CI path.

### DW-145: W5: Wire `OperatorDispositionLabel` (defined at yaml:5329) into the relevant status schemas as part of Story 6.3

origin: migrated from legacy ledger ("Deferred from: code review of 1-10-author-commit-and-workspace-status-contract-groups (2026-05-14)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: OperatorDispositionLabel
reason: W5: Wire `OperatorDispositionLabel` (defined at yaml:5329) into the relevant status schemas as part of Story 6.3 — operations console rendering. AC6 names disposition labels but Story 1.10 has no consumer of them yet; deferring keeps the contract surface free of unused fields until 6.3 defines the actual rendering requirements. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: OperatorDispositionLabel`)
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:9634-9635 and :9773-9786 defines the disposition values; src/Hexalith.Folders.UI/Services/DispositionLabelMapper.cs:21-60 maps them for the UI.

### DW-146: W1: No `412 Precondition Failed` response for `ChangeFile` concurrency control

origin: migrated from legacy ledger ("Deferred from: code review of 1-9-author-file-mutation-and-context-query-contract-groups (2026-05-13)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: ChangeFile
reason: W1: No `412 Precondition Failed` response for `ChangeFile` concurrency control — concurrency model and optimistic-concurrency headers (`If-Match`/`If-None-Match`) belong to Epic 4 runtime; Story 1.9 contract group declares only idempotency-conflict (409), not stale-content versioning. Revisit when Epic 4 implements ChangeFile semantics on prepared workspaces. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml: ChangeFile`)
status: done 2026-08-25
archived: 2026-09-18
resolution: closed by human decision: Locking plus idempotency remain canonical; no independent content-version precondition is supported.
decision: 2026-08-25 Keep lock model — Locking plus idempotency remain canonical; no independent content-version precondition is supported.

### DW-155: `EnumerateNamedFields` yields the same property names twice via the recursion path

origin: migrated from legacy ledger ("Deferred from: code review of 1-8-author-workspace-and-lock-contract-groups (2026-05-13)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/WorkspaceLockContractGroupTests.cs:252-288
reason: `EnumerateNamedFields` yields the same property names twice via the recursion path. Harmless but quadratic-ish on deep trees; revisit if test runtime grows. (`tests/Hexalith.Folders.Contracts.Tests/OpenApi/WorkspaceLockContractGroupTests.cs:252-288`)
status: done 2026-08-28
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Contracts.Tests/OpenApi/WorkspaceLockContractGroupTests.cs:366-404 yields each properties key only in its dedicated loop and recursively visits child values, eliminating the former duplicate-yield path.

### DW-156: `GetOptionalScalar` uses `ShouldBeOfType<YamlScalarNode>()` and throws an opaque Shouldly error on a malformed mapping/sequence value

origin: migrated from legacy ledger ("Deferred from: code review of 1-8-author-workspace-and-lock-contract-groups (2026-05-13)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/WorkspaceLockContractGroupTests.cs:386-391
reason: `GetOptionalScalar` uses `ShouldBeOfType<YamlScalarNode>()` and throws an opaque Shouldly error on a malformed mapping/sequence value. Defer until the validator is rewritten with structured diagnostics. (`tests/Hexalith.Folders.Contracts.Tests/OpenApi/WorkspaceLockContractGroupTests.cs:386-391`)
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Contracts.Tests/OpenApi/WorkspaceLockContractGroupTests.cs:502-506 now tests value is YamlScalarNode and returns null for non-scalars instead of throwing a Shouldly type assertion.

### DW-159: Read-consistency token form drift: story prose uses hyphenated `snapshot-per-task` / `read-your-writes` / `eventually-consistent`, OpenAPI `ReadConsistencyClass` enum uses underscore form

origin: migrated from legacy ledger ("Deferred from: code review of 1-8-author-workspace-and-lock-contract-groups (2026-05-13)"), 2026-08-24
location: ReadConsistencyClass
reason: Read-consistency token form drift: story prose uses hyphenated `snapshot-per-task` / `read-your-writes` / `eventually-consistent`, OpenAPI `ReadConsistencyClass` enum uses underscore form. Enum is canonical; revisit prose during vocabulary documentation.
status: done 2026-09-05
archived: 2026-09-18
resolution: already resolved: Commit 5a4fa0f; tests/tools/parity-oracle-generator/Program.cs:713-726 explicitly converts canonical underscore values to the hyphenated parity vocabulary, including not_applicable, while tests/fixtures/parity-contract.schema.json:50-56 pins the output vocabulary.

### DW-162: `CanonicalErrorCategory` retains `provider_failure_known` without any operation referencing it

origin: migrated from legacy ledger ("Deferred from: code review of 1-7-author-tenant-folder-provider-and-repository-binding-contract-groups (2026-05-13)"), 2026-08-24
location: CanonicalErrorCategory
reason: `CanonicalErrorCategory` retains `provider_failure_known` without any operation referencing it. Pre-existing enum value from Story 1.5/1.6 foundation; downstream stories may consume it. Deferred — revisit when the next consumer is introduced or when the bounded vocabulary is finalised.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:2130 and :6062-6063 reference and exemplify provider_failure_known; it is no longer an unused category.

### DW-163: `PaginationMetadata` `pageCursor` is not bound to `filter` shape

origin: migrated from legacy ledger ("Deferred from: code review of 1-7-author-tenant-folder-provider-and-repository-binding-contract-groups (2026-05-13)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:PaginationMetadata, MetadataFilter
reason: `PaginationMetadata` `pageCursor` is not bound to `filter` shape — a cursor issued for one `filter` value can be reused with a different filter, leaking partial result counts across permission-visibility classes (timing oracle on hidden ACL entries). Pagination component is shared from Story 1.6; belongs to a cross-cutting pagination hardening story, not Story 1.7. (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:PaginationMetadata, MetadataFilter`)
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Server/AuditEndpoints.cs:334-362 rejects every supplied filter with filter_not_yet_supported, so no filter-bound cursor can currently be issued or replayed under a different filter.

### DW-164: `previous-spine.yaml` not proven syntactically valid by a YAML library

origin: migrated from legacy ledger ("Deferred from: code review of 1-3-seed-minimally-valid-normative-fixtures (2026-05-13)"), 2026-08-24
location: tests/Hexalith.Folders.Testing.Tests/FixtureContractTests.cs:ParseTopLevelYamlScalarMap
reason: `previous-spine.yaml` not proven syntactically valid by a YAML library — `ParseTopLevelYamlScalarMap` checks top-level key presence only; a malformed YAML block (tab indent, duplicate key) would not be caught. Fix requires confirming a YAML library is centrally available; defer to whichever story first adds one. (`tests/Hexalith.Folders.Testing.Tests/FixtureContractTests.cs:ParseTopLevelYamlScalarMap`)
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Contracts.Tests/OpenApi/ParityOracleGeneratorTests.cs:306-316 loads previous-spine.yaml through the YamlDotNet-backed LoadYamlMapping path.

### DW-169: Submodule policy text is triplicated across `AGENTS.md`, `CLAUDE.md`, `README.md`

origin: migrated from legacy ledger ("Deferred from: code review of 1-2-establish-root-configuration-and-submodule-policy (2026-05-12)"), 2026-08-24
location: AGENTS.md
reason: Submodule policy text is triplicated across `AGENTS.md`, `CLAUDE.md`, `README.md`. Drift risk but intentional per spec for discoverability. Revisit when an automated single-source-of-truth pattern (e.g., generated includes) becomes available.
status: done 2026-08-28
archived: 2026-09-18
decision: 2026-08-28 Close as intentional — Keep discoverable copies protected by byte-identity and policy tests.
resolution: closed by human decision: Keep discoverable copies protected by byte-identity and policy tests.
decision: 2026-08-28 Close as intentional — Keep discoverable copies protected by byte-identity and policy tests.

### DW-170: `nuget.config` uses `<clear/>` then only nuget.org — destructive to corporate-mirror users but matches AC2 "no private feed assumptions". Revisit if a private feed becomes legitimate later.

origin: migrated from legacy ledger ("Deferred from: code review of 1-2-establish-root-configuration-and-submodule-policy (2026-05-12)"), 2026-08-24
location: nuget.config
reason: `nuget.config` uses `<clear/>` then only nuget.org — destructive to corporate-mirror users but matches AC2 "no private feed assumptions". Revisit if a private feed becomes legitimate later.
status: done 2026-08-28
archived: 2026-09-18
decision: 2026-08-28 Keep public-only policy — Retain deterministic nuget.org-only source mapping until a real private-feed requirement is approved.
resolution: closed by human decision: Retain deterministic nuget.org-only source mapping until a real private-feed requirement is approved.
decision: 2026-08-28 Keep public-only policy — Retain deterministic nuget.org-only source mapping until a real private-feed requirement is approved.

### DW-177: Windows case-insensitive filesystem path normalization in `ExitCriteriaDecisionArtifactTests` could hide an accidental rename to non-canonical casing (e.g., `docs/Exit-Criteria/C3-Retention.md`)

origin: migrated from legacy ledger ("Deferred from: code review of 1-4-author-phase-0-5-pre-spine-workshop-deliverables (2026-05-12)"), 2026-08-24
location: docs/Exit-Criteria/C3-Retention.md
reason: Windows case-insensitive filesystem path normalization in `ExitCriteriaDecisionArtifactTests` could hide an accidental rename to non-canonical casing (e.g., `docs/Exit-Criteria/C3-Retention.md`). Convention is enforced by PR diff review; revisit if a regression appears.
status: done 2026-09-06
archived: 2026-09-18
resolution: already resolved: .github/workflows/ci.yml:18,47,82,117,152,186 all select ubuntu-latest, so canonical path casing is exercised on case-sensitive CI.

### DW-178: C6 transition-matrix mapping artifact maps every state to a single Story 4.1 consumer

origin: migrated from legacy ledger ("Deferred from: code review of 1-4-author-phase-0-5-pre-spine-workshop-deliverables (2026-05-12)"), 2026-08-24
location: docs/exit-criteria/c6-transition-matrix-mapping.md
reason: C6 transition-matrix mapping artifact maps every state to a single Story 4.1 consumer. If 4.1 splits, all rows will need re-pointing. Already captured in the artifact's `open questions` section. Defer to story 4.1 entry. (`docs/exit-criteria/c6-transition-matrix-mapping.md`)
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: _bmad-output/implementation-artifacts/sprint-status.yaml:114 records Story 4.1 done, while src/Hexalith.Folders/Aggregates/Folder/FolderStateTransitions.cs:1 contains the implemented C6 transition spine; the attribution is now accurate.

### DW-180: `OperatorDispositionLabel` and `SensitiveMetadataTier` schemas defined but never referenced in this story

origin: migrated from legacy ledger ("Deferred from: code review of 1-6-author-contract-spine-foundation-and-shared-extension-vocabulary (2026-05-12)"), 2026-08-24
location: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:423-444
reason: `OperatorDispositionLabel` and `SensitiveMetadataTier` schemas defined but never referenced in this story (`src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:423-444`). Foundation vocabulary; downstream operation groups must `$ref` them when they emit operator-disposition or sensitivity-tagged data.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:7469-7471 and :8006 reference SensitiveMetadataTier, while :9635 and :9786 reference OperatorDispositionLabel; neither component is orphaned.

### DW-181: `paths: {}` empty Paths Object may produce warnings under Spectral, openapi-typescript, or NSwag

origin: migrated from legacy ledger ("Deferred from: code review of 1-6-author-contract-spine-foundation-and-shared-extension-vocabulary (2026-05-12)"), 2026-08-24
location: n/a
reason: `paths: {}` empty Paths Object may produce warnings under Spectral, openapi-typescript, or NSwag. Owned by story 1.12 (NSwag SDK generation) and story 1.14 (drift gate); validate when those stories land.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:35-58 contains real paths, and tests/Hexalith.Folders.Contracts.Tests/OpenApi/ContractSpineFoundationTests.cs:31-39 asserts the paths map is non-empty.

### DW-182: CLI exit code → CanonicalErrorCategory mapping table is not declared

origin: migrated from legacy ledger ("Deferred from: code review of 1-6-author-contract-spine-foundation-and-shared-extension-vocabulary (2026-05-12)"), 2026-08-24
location: CliExitCode
reason: CLI exit code → CanonicalErrorCategory mapping table is not declared. The 14-value `CliExitCode` enum exists but distinct categories like `response_limit_exceeded`, `query_timeout`, `redacted`, `client_configuration_error` have no exit-code assignment. Owned by story 1.13 (parity oracle).
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Cli.Tests/ErrorProjectionTests.cs:24-85 verifies canonical category-to-exit-code projection, with the public mapping also documented in docs/sdk/cli-reference.md:174.

### DW-183: No test asserts mutating-completeness fails when `idempotency_key_rule` or equivalence fields are missing (AC4's forward-looking statement). Owned by story 1.13/1.14 contract-completeness gate.

origin: migrated from legacy ledger ("Deferred from: code review of 1-6-author-contract-spine-foundation-and-shared-extension-vocabulary (2026-05-12)"), 2026-08-24
location: n/a
reason: No test asserts mutating-completeness fails when `idempotency_key_rule` or equivalence fields are missing (AC4's forward-looking statement). Owned by story 1.13/1.14 contract-completeness gate.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Contracts.Tests/OpenApi/ParityOracleGeneratorTests.cs:167-178 covers missing mutation metadata; tests/tools/parity-oracle-generator/Program.cs:206-230 rejects both missing mutating metadata and metadata on non-mutating operations.

### DW-185: `Idempotency-Key` parameter is declared `required: true` globally as a reusable component

origin: migrated from legacy ledger ("Deferred from: code review of 1-6-author-contract-spine-foundation-and-shared-extension-vocabulary (2026-05-12)"), 2026-08-24
location: docs/contract/contract-spine-foundation.md:13
reason: `Idempotency-Key` parameter is declared `required: true` globally as a reusable component. Downstream authors must explicitly not `$ref` it on query operations. Foundation note in `docs/contract/contract-spine-foundation.md:13` already states this; deferred to per-operation author discipline + future contract-completeness gate.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: tests/tools/parity-oracle-generator/Program.cs:206-230 enforces that mutating operations declare idempotency metadata and non-mutating operations do not, mechanizing the query discipline.

### DW-190: `RecursiveSubmoduleViolationDetectionDoesNotTreatBroadNearbyWordingAsExemption` test outcome is correct, but the `proseLinesSeen == 1` early-break prevents line 2 from ever being evaluated

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold patch-set (2026-05-13)"), 2026-08-24
location: tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs
reason: `RecursiveSubmoduleViolationDetectionDoesNotTreatBroadNearbyWordingAsExemption` test outcome is correct, but the `proseLinesSeen == 1` early-break prevents line 2 from ever being evaluated — the test does not mechanically verify the claimed "broad wording is rejected" path. (`tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs`)
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs:482-497 constructs the unsafe command directly and asserts the violation; the faulty early-break search is gone.

### DW-198: `<InternalsVisibleTo>` entries in `src/Hexalith.Folders.*/*.csproj` point to test assemblies

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold (2026-05-11)"), 2026-08-24
location: src/Hexalith.Folders.*/*.csproj
reason: `<InternalsVisibleTo>` entries in `src/Hexalith.Folders.*/*.csproj` point to test assemblies (`Hexalith.Folders.*.Tests`) that didn't exist in commit `eb52d15`; they exist at HEAD as later commits added them. No action needed unless a test project is later removed.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Contracts/Hexalith.Folders.Contracts.csproj:6 and the other InternalsVisibleTo declarations all map to existing test projects represented by tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs:184-202.

### DW-199: `Directory.Build.props:23-26` declares MSBuild properties `HexalithEventStoreRoot` and `HexalithTenantsRoot` that nothing currently consumes

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold (2026-05-11)"), 2026-08-24
location: Directory.Build.props:23-26
reason: `Directory.Build.props:23-26` declares MSBuild properties `HexalithEventStoreRoot` and `HexalithTenantsRoot` that nothing currently consumes. Likely placeholders for future-story consumption (e.g., per-project file lists, NuGet feed switching). Revisit when a downstream story imports them.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: Directory.Build.props:23-27 derives the shared *FromSource switches, and consumer projects such as src/Hexalith.Folders.Server/Hexalith.Folders.Server.csproj use the corresponding source roots and conditions.

### DW-200: Predev preflight gate `result: "fail"` recorded in `predev-preflight-2026-05-10T200403Z.json` and latest pointer due to a dirty working tree (sprint-status + story 1-6 staged)

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold (2026-05-11)"), 2026-08-24
location: predev-preflight-2026-05-10T200403Z.json
reason: Predev preflight gate `result: "fail"` recorded in `predev-preflight-2026-05-10T200403Z.json` and latest pointer due to a dirty working tree (sprint-status + story 1-6 staged). Process concern outside the code-review scope — track via the preflight gate, not in this story.
status: done 2026-09-01
archived: 2026-09-18
resolution: already resolved: _bmad-output/process-notes/predev-preflight-latest.json:4,66 identifies the later 2026-05-21 run and a different 19-path dirty set, so the original Story 1.6 latest-pointer condition is superseded.

### DW-201: `.gitmodules` declares 5 root submodules including `Hexalith.Memories`, but `Directory.Build.props` only detects `Hexalith.EventStore` and `Hexalith.Tenants`

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold (2026-05-11)"), 2026-08-24
location: .gitmodules
reason: `.gitmodules` declares 5 root submodules including `Hexalith.Memories`, but `Directory.Build.props` only detects `Hexalith.EventStore` and `Hexalith.Tenants`. Add a `HexalithMemoriesRoot` detector when a downstream story first references Memories.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: Directory.Build.props:4-7 detects EventStore, Tenants, Memories, and FrontComposer roots; :25 specifically derives HexalithMemoriesFromSource from the detected Memories project.

### DW-202: No `Directory.Build.targets` adapted from `Hexalith.Tenants`. Acceptable deviation today; revisit when stories require SourceLink wiring or pack-time MSBuild logic.

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold (2026-05-11)"), 2026-08-24
location: Directory.Build.targets
reason: No `Directory.Build.targets` adapted from `Hexalith.Tenants`. Acceptable deviation today; revisit when stories require SourceLink wiring or pack-time MSBuild logic.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: Directory.Build.targets:1-43 now supplies the root container/build targets that the deferred entry reported missing.

### DW-203: Do not promote Hexalith.Memories semantic indexing or RAG retrieval into MVP unless the PRD is explicitly updated

origin: migrated from legacy ledger ("Deferred from: correct-course Memories and FrontComposer research alignment (2026-05-11)"), 2026-08-24
location: n/a
reason: Do not promote Hexalith.Memories semantic indexing or RAG retrieval into MVP unless the PRD is explicitly updated. Current approved course correction keeps Memories as an architecture-guided extension path.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: _bmad-output/planning-artifacts/prd.md:656-672 authorizes metadata-token recall and indexing status in MVP, while :687-702 explicitly excludes indexed body recall; FR58 at :832-836 matches that boundary.

### DW-204: Add a worker-owned Memories semantic-indexing integration story

origin: migrated from legacy ledger ("Deferred from: correct-course Memories and FrontComposer research alignment (2026-05-11)"), 2026-08-24
location: n/a
reason: When a downstream story first implements Memories integration, add a dedicated story or story split for worker-owned semantic indexing:; worker-side `IFolderSemanticIndexingClient` port,; optional `Hexalith.Memories.Client.Rest` / `Hexalith.Memories.Contracts` dependency only from `Hexalith.Folders.Workers`,; Folders-owned indexing bridge projection for `file version -> Memories workflow/memory unit/status`,; stable source URI/idempotency metadata,; explicit skipped/too-large/binary/excluded statuses,; authorized RAG query facade that applies tenant access, folder ACL, path policy, sensitivity classification, and C4 limits before calling Memories.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: _bmad-output/implementation-artifacts/sprint-status.yaml:270 onward marks Stories 10.1-10.6 done, and src/Hexalith.Folders.Workers/SemanticIndexing contains the delivered worker implementation.

### DW-205: If Memories packages or project references are introduced, update root dependency detection with `HexalithMemoriesRoot` and keep submodule initialization root-level only.

origin: migrated from legacy ledger ("Deferred from: correct-course Memories and FrontComposer research alignment (2026-05-11)"), 2026-08-24
location: HexalithMemoriesRoot
reason: If Memories packages or project references are introduced, update root dependency detection with `HexalithMemoriesRoot` and keep submodule initialization root-level only.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: Directory.Build.props:6 and :25 define HexalithMemoriesRoot and HexalithMemoriesFromSource; src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj:21 and integration tests consume them.

### DW-206: Operations-console stories may display semantic-indexing status only as metadata/projection state; they must not expose indexed content, snippets, raw Memories payloads, file browsing, or RAG…

origin: migrated from legacy ledger ("Deferred from: correct-course Memories and FrontComposer research alignment (2026-05-11)"), 2026-08-24
location: n/a
reason: Operations-console stories may display semantic-indexing status only as metadata/projection state; they must not expose indexed content, snippets, raw Memories payloads, file browsing, or RAG response assembly in MVP.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:2978-2979 and :8571-8572, together with _bmad-output/planning-artifacts/prd.md:698-702, codify the no-content/no-snippet indexing boundary implemented by the UI projection.

### DW-207: F1: C4 limits inclusive/exclusive ambiguity — `docs/contract/idempotency-and-parity-rules.md` cites byte limits in the Non-Mutating Read Consistency section (e.g., 1048576, 262144) without…

origin: migrated from legacy ledger ("Deferred from: code review of 1-5-finalize-idempotency-equivalence-and-adapter-parity-rules (2026-05-13)"), 2026-08-24
location: docs/contract/idempotency-and-parity-rules.md
reason: F1: C4 limits inclusive/exclusive ambiguity — `docs/contract/idempotency-and-parity-rules.md` cites byte limits in the Non-Mutating Read Consistency section (e.g., 1048576, 262144) without specifying whether boundaries are inclusive. C4 input-limits artifact (Story 1.4) is the authority for precise boundary behavior; revisit if consumers diverge.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: docs/exit-criteria/c4-input-limits.md:19-21 explicitly states result-count, range-byte, and response-budget limit inclusivity.

### DW-209: F3: `equivalence_classification` strings not enum-typed

origin: migrated from legacy ledger ("Deferred from: code review of 1-5-finalize-idempotency-equivalence-and-adapter-parity-rules (2026-05-13)"), 2026-08-24
location: tests/fixtures/idempotency-encoding-corpus.json
reason: F3: `equivalence_classification` strings not enum-typed — long compound classification strings (~50-90 chars) in `tests/fixtures/idempotency-encoding-corpus.json` are used as identifiers without schema enum constraint; one typo silently breaks future hash-helper consumers. Tied to D7 (whether to add corpus schema); revisit when Story 1.12 helpers begin consuming the values.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: tests/fixtures/idempotency-encoding-corpus.schema.json:41-121 requires equivalence_classification and constrains it with an enum; governance tests consume that typed field.

### DW-211: PathTooLongException nuance in `VerifyCurrentDetailed` catch filter

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:70
reason: PathTooLongException nuance in `VerifyCurrentDetailed` catch filter [`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:70`] — current catch list is sufficient for the inputs the helper receives.
status: done 2026-08-25
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:61 catches IOException, which already includes PathTooLongException.

### DW-215: `HelperGenerationTargetRegeneratesWhenContractSpineChanges` test name vs assertion strength

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:1625-1651
reason: `HelperGenerationTargetRegeneratesWhenContractSpineChanges` test name vs assertion strength [`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:1625-1651`] — hash-difference check is sufficient evidence of regeneration; comment-only YAML mutation is acceptable.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:287-337 invokes the MSBuild generator against a mutated spine and asserts that the generated file changes.

### DW-216: `ChangedPathEvidence2` shim documentation [`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:34-36`] — the shim is harmless and the NSwag duplicate-emission cause is known.

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:34-36
reason: `ChangedPathEvidence2` shim documentation [`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:34-36`] — the shim is harmless and the NSwag duplicate-emission cause is known.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Client/Compat/ChangedPathEvidenceShim.cs:3-16 isolates and documents the compatibility shim, including cause and removal conditions; generator commentary points to the dedicated shim.

### DW-218: `dotnet run --project Generation` runs implicit build per outer build [`src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj:1220-1222`] — perf concern; ties into Story 1.14 CI gate review.

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj:1220-1222
reason: `dotnet run --project Generation` runs implicit build per outer build [`src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj:1220-1222`] — perf concern; ties into Story 1.14 CI gate review.
status: done 2026-08-28
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj:40-47 declares Inputs and Outputs for GenerateHexalithFoldersIdempotencyHelpers, so MSBuild skips the generator when its output is current.

### DW-219: `nswag.json` `newLineBehavior` claim about old location [`src/Hexalith.Folders.Client/nswag.json:1474-1486`] — the new location works; original-location ineffectiveness is folklore.

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/nswag.json:1474-1486
reason: `nswag.json` `newLineBehavior` claim about old location [`src/Hexalith.Folders.Client/nswag.json:1474-1486`] — the new location works; original-location ineffectiveness is folklore.
status: done 2026-08-28
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Client/nswag.json:9-12 places newLineBehavior under openApiToCSharpClient, and tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:35-38 rejects the obsolete fromDocument placement.

### DW-221: `LockWorkspaceRequest` missing `repository_binding_id` vs `PrepareWorkspaceRequest` includes it

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:374-392
reason: `LockWorkspaceRequest` missing `repository_binding_id` vs `PrepareWorkspaceRequest` includes it [`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:374-392`] — pending spine verification; owned by Stories 1.7-1.11 if it is a spine bug.
status: done 2026-08-25
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml:1490 defines LockWorkspace idempotency without repository_binding_id, and generated helper lines 428-440 match that canonical contract.

### DW-222: `Render` uses `AppendLine` + final `ReplaceLineEndings("\n")` [`src/Hexalith.Folders.Client/Generation/Program.cs:929`] — Round 2 P28 was marked done with this approach; functionally deterministic.

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generation/Program.cs:929
reason: `Render` uses `AppendLine` + final `ReplaceLineEndings("\n")` [`src/Hexalith.Folders.Client/Generation/Program.cs:929`] — Round 2 P28 was marked done with this approach; functionally deterministic.
status: done 2026-09-01
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Client/Generation/Program.cs:534 normalizes rendered output with ReplaceLineEndings("\n"), providing deterministic line endings.

### DW-228: `oneOf` traversal without explicit OpenAPI `discriminator`

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generation/Program.cs:215-221
reason: `oneOf` traversal without explicit OpenAPI `discriminator` [`src/Hexalith.Folders.Client/Generation/Program.cs:215-221`] — `FileMutationRequest` is the only schema needing this today and is handled via `SpecialFields.Registry` projection. Story 1.13 owns generic discriminator-driven `oneOf` resolution.
status: done 2026-08-28
archived: 2026-09-18
decision: 2026-08-28 Keep special case — Document the two-axis const union as the reason for retaining SpecialFields until another hash-relevant union requires generalization.
resolution: closed by human decision: Document the two-axis const union as the reason for retaining SpecialFields until another hash-relevant union requires generalization.
decision: 2026-08-28 Keep special case — Document the two-axis const union as the reason for retaining SpecialFields until another hash-relevant union requires generalization.

### DW-230: Tempdir cleanup catches that swallow `IOException`/`UnauthorizedAccessException`

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:1640-1653
reason: Tempdir cleanup catches that swallow `IOException`/`UnauthorizedAccessException` [`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:1640-1653`] — overlaps with the WaitForExit-orphan patch shipped in the same round; resolving the orphan process also resolves the cleanup races.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:308-331 kills and drains a timed-out generator process before temporary-directory cleanup, eliminating the recorded orphan-process cleanup race.

### DW-231: YamlDotNet duplicate-keys detection [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `LoadYamlMapping`]

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates round 3 (2026-05-18)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs
reason: YamlDotNet duplicate-keys detection [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `LoadYamlMapping`] — overlaps prior JSON-duplicate-keys defer; fixtures are gate-owned and deterministic.
status: done 2026-09-06
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs:800-805 loads mappings through YamlStream/YamlMappingNode, whose pinned representation loader rejects duplicate mapping keys.

### DW-234: `InventoryChannel.Clone()` use-after-dispose latent risk

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates round 3 (2026-05-18)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs
reason: `InventoryChannel.Clone()` use-after-dispose latent risk [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `InventoryChannel`] — current code correct per .NET docs; revisit if accessor returns raw `JsonElement`.
status: done 2026-08-28
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs:506-514 returns channel.Clone() before the owning JsonDocument is disposed, eliminating the alleged JsonElement use-after-dispose risk.

### DW-238: Workflow doc claim `checkout with submodules: false` not visibly enforced in this diff

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates round 3 (2026-05-18)"), 2026-08-24
location: .github/workflows/contract-spine.yml
reason: Workflow doc claim `checkout with submodules: false` not visibly enforced in this diff [`.github/workflows/contract-spine.yml`, `docs/contract/safety-invariant-ci-gates.md`] — existing checkout step not modified by this story; verify when 1.14 ownership consolidates.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: .github/workflows/contract-spine.yml:20-24 explicitly configures actions/checkout with submodules: false.

### DW-246: `AssertRepositoryRelativePath` does not reject UNC paths

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-18, Round 4)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs
reason: `AssertRepositoryRelativePath` does not reject UNC paths (`//server/share/...`) or extended-length prefixes (`\?\D:\...`) [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `AssertRepositoryRelativePath`] — no current callers can produce these path shapes; tighten when a new include_root source is introduced.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs:655-663 rejects fully-qualified paths, leading slashes, and every backslash; those checks reject UNC and extended-length prefixes.

### DW-253: `accesscontrol.yaml` ships `defaultAction: allow` for every Dapr app with no environment guard

origin: migrated from legacy ledger ("Deferred from: code review of story-2.1 (2026-05-18)"), 2026-08-24
location: src/Hexalith.Folders.AppHost/DaprComponents/accesscontrol.yaml
reason: `accesscontrol.yaml` ships `defaultAction: allow` for every Dapr app with no environment guard [`src/Hexalith.Folders.AppHost/DaprComponents/accesscontrol.yaml`] — local-dev scaffold; production deny-by-default access control belongs to Story 7.1.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: deploy/dapr/production/accesscontrol.yaml:11-18 defines production access control with defaultAction: deny and per-caller deny defaults.

### DW-254: JWT audience hard-coded to `hexalith-eventstore` across all four services, `SigningKey=""`, `RequireHttpsMetadata=false`

origin: migrated from legacy ledger ("Deferred from: code review of story-2.1 (2026-05-18)"), 2026-08-24
location: src/Hexalith.Folders.AppHost/Program.cs:51-53
reason: JWT audience hard-coded to `hexalith-eventstore` across all four services, `SigningKey=""`, `RequireHttpsMetadata=false` [`src/Hexalith.Folders.AppHost/Program.cs:51-53`] — local-dev AppHost composition; production OIDC + secret-store wiring belongs to Story 7.2. Audience-per-app-id correctness must be revisited there.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Server/Authentication/FoldersAuthenticationServiceCollectionExtensions.cs:94-106 validates issuer/audience and :128-138 rejects blank audience or non-HTTPS metadata outside Development/Test; production secret-store deployment assets are present.

### DW-255: `Workers/Program.cs` is an empty host with no `IHostedService`, no Tenants subscription, no work

origin: migrated from legacy ledger ("Deferred from: code review of story-2.1 (2026-05-18)"), 2026-08-24
location: src/Hexalith.Folders.Workers/Program.cs
reason: `Workers/Program.cs` is an empty host with no `IHostedService`, no Tenants subscription, no work [`src/Hexalith.Folders.Workers/Program.cs`] — workers do nothing in Story 2.1; Story 2.9 ("react to Tenants events through worker handlers") owns the subscription pipeline.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Workers/Program.cs:5-17 now adds service defaults and tenant event workers, enables CloudEvents, and maps subscription, worker, and health endpoints.

### DW-257: Hard-coded `localhost:6379` Redis with no `AddRedis()` resource in AppHost

origin: migrated from legacy ledger ("Deferred from: code review of story-2.1 (2026-05-18)"), 2026-08-24
location: src/Hexalith.Folders.Aspire/FoldersAspireModule.cs
reason: Hard-coded `localhost:6379` Redis with no `AddRedis()` resource in AppHost [`src/Hexalith.Folders.Aspire/FoldersAspireModule.cs`] — distributed deployment wiring belongs to Story 7.x; local dev still works because Dapr's Redis state-store default matches.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Aspire/FoldersAspireModule.cs no longer hard-codes localhost:6379; src/Hexalith.Folders.AppHost/Program.cs:51-60 supplies the shared EventStore topology resources.

### DW-262: `OrganizationStreamName.IsValidSegment` uses `ToLowerInvariant` for canonical-casing check

origin: migrated from legacy ledger ("Deferred from: code review of 2-2-implement-organization-aggregate-acl-baseline (2026-05-18)"), 2026-08-24
location: src/Hexalith.Folders/Aggregates/Organization/OrganizationStreamName.cs:53
reason: `OrganizationStreamName.IsValidSegment` uses `ToLowerInvariant` for canonical-casing check [`src/Hexalith.Folders/Aggregates/Organization/OrganizationStreamName.cs:53`] — correct for ASCII inputs, but an explicit ASCII whitelist would be safer against Unicode lookalikes (Turkish dotted i, fullwidth letters). Subsumed by the segment-charset patch if the team picks the whitelist fix there.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders/Aggregates/Organization/OrganizationStreamName.cs:54-60 now validates canonical segments with the explicit ASCII regex ^[a-z0-9._-]+$.

### DW-268: Preflight result `fail` in `_bmad-output/process-notes/predev-preflight-2026-05-19T120131Z.json` (36 dirty paths)

origin: migrated from legacy ledger ("Deferred from: code review of story-2.6 (2026-05-19)"), 2026-08-24
location: _bmad-output/process-notes/predev-preflight-2026-05-19T120131Z.json
reason: Preflight result `fail` in `_bmad-output/process-notes/predev-preflight-2026-05-19T120131Z.json` (36 dirty paths) — captured pre-commit state of story 2.6's own files; clean post-commit at `ed657e5`. Re-run preflight before flipping story 2.6 to `done`.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: Commit ed657e5 records the clean post-commit state that the historical preflight note said was required before Story 2.6 closure.

### DW-269: Restore the systemic test-host composition baseline

origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
location: test hosts using AddFoldersServer/MapFoldersServerEndpoints
reason: **SYSTEMIC TEST-HOST RED — NOW OWNED BY STORY 7.18 (NOT a 2-8b defect):** Test hosts calling `AddFoldersServer()`+`MapFoldersServerEndpoints()` without `AddServiceDefaults()` fail DI validation because `FoldersAuthSchemeValidator` needs `IAuthenticationSchemeProvider` and `MapDefaultEndpoints` needs `HealthCheckService`. **Re-measured 2026-05-31 (xUnit v3 in-process runner): `Server.Tests` Total 433, Failed 339, Passed 94, Skipped 0** (single auth/health DI-validation cause, fail-closed at `WebApplicationBuilder.Build()`); plus IntegrationTests 11 (Epic 5 Golden/MixedSurface) and Folders.Tests 2 (Epic 3 provider-boundary guards), documented 2026-05-31. Introduced by later stories (`6e816ce` auth validator + ServiceDefaults health checks). Mechanical fix: add `AddAuthentication()`+`AddHealthChecks()` (or a shared helper) to each affected host — same fix applied to 2-8b's own host. **CORRECTION:** this is a *distinct, ~50× larger* blocker than the "4–6 epic-1 CLI negative-scope reds in `Contracts.Tests`" that the Epic 7 retro named as the historical-reds item — different root cause (test-host composition gap vs CLI-now-exists). Resolution owned by **Story 7.18** (`7-18-restore-test-host-composition-baseline.md`), which reopens Epic 7. See `planning-artifacts/sprint-change-proposal-2026-05-31-test-host-composition-baseline.md`.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: _bmad-output/implementation-artifacts/sprint-status.yaml:173-174 records Story 7.18 done with the restored Server.Tests composition baseline at 434 passed, 0 failed, 0 skipped.

### DW-270: P1: `InMemoryFolderRepository.EventsAppended`/`ResetAppendCounters` are not lock-guarded for reads

origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
location: InMemoryFolderRepository.EventsAppended
reason: P1: `InMemoryFolderRepository.EventsAppended`/`ResetAppendCounters` are not lock-guarded for reads. Now `internal` (test-only via InternalsVisibleTo), single-threaded per test host. Already tracked rounds 3/4; revisit when an EventStore-backed repository replaces the in-memory default.
status: done 2026-08-28
archived: 2026-09-18
resolution: already resolved: Commit f9cf754; src/Hexalith.Folders/Aggregates/Folder/InMemoryFolderRepository.cs:109-117 and :257-262 now guard both EventsAppended reads and ResetAppendCounters with _gate.

### DW-271: P4: No foreign-tenant-smuggling integration row exercising `HasCompetingClientTenant`/`TenantMismatch` end-to-end

origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
location: HasCompetingClientTenant
reason: P4: No foreign-tenant-smuggling integration row exercising `HasCompetingClientTenant`/`TenantMismatch` end-to-end. Already deferred round 3 with documented defense-in-depth rationale (gate-unit coverage + layered-auth tenant comparison at the request handler).
status: done 2026-08-28
archived: 2026-09-18
resolution: already resolved: Commit 1dcd53d; tests/Hexalith.Folders.IntegrationTests/ArchiveFolderProcessWiringTests.cs:343 now exercises authenticated-tenant versus envelope-tenant mismatch through REST, gateway, and /process with zero append.

### DW-272: W1: `CancellationToken` cannot propagate into `IDomainProcessor.ProcessAsync`

origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
location: IDomainProcessor.ProcessAsync
reason: W1: `CancellationToken` cannot propagate into `IDomainProcessor.ProcessAsync` — interface has no CT parameter; `FolderDomainProcessor` passes `CancellationToken.None` to all evidence providers. ADR 0001 explicitly accepts this; evidence providers are deterministic in-memory operations. Deferred — revisit when EventStore framework's `IDomainProcessor` gains a CT parameter.
status: done 2026-08-25
archived: 2026-09-18
resolution: closed by human decision: Keep cancellation at surrounding request and provider paths because evidence calls at this seam are bounded and deterministic.
decision: 2026-08-25 Retain ADR tradeoff — Keep cancellation at surrounding request and provider paths because evidence calls at this seam are bounded and deterministic.

### DW-276: W6: TOCTOU window between `TryGetIdempotencyFingerprint` and `AppendIfFingerprintAbsent` in both gates

origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
location: TryGetIdempotencyFingerprint
reason: W6: TOCTOU window between `TryGetIdempotencyFingerprint` and `AppendIfFingerprintAbsent` in both gates — optimistic concurrency design; by-design for the current in-memory repository. Deferred until an EventStore-backed repository provides transaction-level idempotency.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders/Aggregates/Folder/FolderArchiveTenantGate.cs:121-139 uses atomic AppendIfFingerprintAbsent outcome handling, closing the recorded check-then-append correctness window.

### DW-277: W7: `FolderArchiveTenantGate` calls `BindArchiveDecisionFingerprint` before `EvaluatePolicy`; `validation.IdempotencyFingerprint!` null-forgiving dereference would NRE if a custom validator…

origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
location: validation.IdempotencyFingerprint!
reason: W7: `FolderArchiveTenantGate` calls `BindArchiveDecisionFingerprint` before `EvaluatePolicy`; `validation.IdempotencyFingerprint!` null-forgiving dereference would NRE if a custom validator returns `IsAccepted=true` with null fingerprint. Pre-existing; baseline policy provider always supplies valid fingerprint.
status: done 2026-08-28
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders/Aggregates/Folder/FolderArchiveTenantGate.cs:65 validates the command, ACL, and policy before binding the archive decision fingerprint, and the gate has no custom-validator seam.

### DW-279: `hasMore`/`nextCursor` in `ContextSearchQueryHandler.cs:211-212` are derived from the index's raw `TotalCount` (before the Folders-side security trim + hydration), so a page whose remaining…

origin: migrated from legacy ledger ("Deferred from: code review of story-10.5 (2026-06-24)"), 2026-08-24
location: ContextSearchQueryHandler.cs:211-212
reason: `hasMore`/`nextCursor` in `ContextSearchQueryHandler.cs:211-212` are derived from the index's raw `TotalCount` (before the Folders-side security trim + hydration), so a page whose remaining matches are all foreign/stale rows still reports `hasMore=true` and emits a cursor that yields an empty next page. New code, but UX-only and acceptable under the no-cross-tenant-existence-disclosure rule (an aggregate boolean over the caller's own tenant scope). Optional fix: emit a cursor only when the source returned a full pre-trim page (`Hits.Count == limit`).
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders/Queries/ContextSearch/ContextSearchQueryHandler.cs:217-221 emits a continuation cursor only when the post-filter item count reaches the requested limit.

### DW-283: Direct Memories egress bypasses the Dapr invoke allow-rule

origin: migrated from legacy ledger ("Deferred from: code review of story-10.5 (2026-06-24)"), 2026-08-24
location: src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs:91; deploy/dapr/production/accesscontrol.yaml
reason: **(#5, decision: accept as documented)** The production `folders → memories GET /api/search` Dapr invoke allow-rule does not bind the facade's actual egress, because `AddMemoriesClient` is a direct base-address `HttpClient` (`Memories:BaseAddress` + bearer token), not a Dapr service-invoke client. Accepted by Jerome (2026-06-24) as already documented in `architecture.md#134`: the allow-rule + its conformance negative-controls are operative only if `Memories:BaseAddress` is configured as the sidecar invoke route; otherwise API-token control governs that egress. Revisit (pin `Memories__BaseAddress` to the sidecar route + add a conformance assertion) if/when the facade egress is moved onto the Dapr sidecar.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs:98-113 defaults Memories egress to the Dapr service-invocation route, with direct absolute URLs retained only as an explicit override.

### DW-285: Dapr invoke allow-rule is conditional because the facade uses a direct Memories base-address client

origin: migrated from legacy ledger ("Deferred from: code review of 10-5-expose-authorized-folders-query-facade-over-memories (2026-06-26)"), 2026-08-24
location: src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs:91
reason: Dapr invoke allow-rule is conditional because the facade uses a direct Memories base-address client (`src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs:91`, `deploy/dapr/production/accesscontrol.yaml`) — accepted in the story's 2026-06-24 review resolutions and documented in architecture; revisit when egress is pinned to sidecar invocation.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs:98-113 now constructs the default Memories endpoint through /v1.0/invoke/memories/method/, binding it to Dapr access control.

### DW-287: Required test lane still has the pre-existing `.slnx` inventory red

origin: migrated from legacy ledger ("Deferred from: code review of 10-5-expose-authorized-folders-query-facade-over-memories (2026-06-26)"), 2026-08-24
location: _bmad-output/implementation-artifacts/10-5-expose-authorized-folders-query-facade-over-memories.md
reason: Required test lane still has the pre-existing `.slnx` inventory red (`_bmad-output/implementation-artifacts/10-5-expose-authorized-folders-query-facade-over-memories.md`) — pre-existing and documented in the story completion notes; do not treat as caused by the 10.5 facade chunk.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: Commit 9631820 updated solution inventory expectations; the current Hexalith.Folders.slnx project set and ScaffoldContractTests expected set both contain 50 projects.

### DW-288: Harden the canonical submodule command contract to parse and compare the exact nonrecursive command token set.

origin: migrated from legacy ledger ("Deferred from: code review of 10-5-expose-authorized-folders-query-facade-over-memories (2026-06-26)"), 2026-08-24
location: tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs
source_spec: _bmad-output/implementation-artifacts/spec-run-tests-and-fix-failures.md
reason: The pre-existing substring-based assertion in `ScaffoldContractTests.AssertCanonicalInitCommandPresent` can accept comments, recursive commands, or extra nested paths that merely contain the required substrings.
status: done 2026-08-24
archived: 2026-09-18
resolution: already resolved: tests/Hexalith.Folders.Contracts.Tests/ScaffoldContractTests.cs:528-558 verifies unsafe recursive/comment variants are rejected, backed by the canonical token parser at :755 onward.

### DW-294: Forgejo silently ignores the now-required provider idempotency admission.

origin: code review of spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
location: src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs
source_spec: _bmad-output/implementation-artifacts/spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
reason: Story 3.10 added `ProviderIdempotencyAdmission` to `ProviderRepositoryCreationRequest` and `ProviderRepositoryBindingRequest`, and `GitHubProvider` now gates on it. `ForgejoProvider` accepts the member and enforces nothing (`grep IdempotencyAdmission src/Hexalith.Folders/Providers/Forgejo/` returns no hits), so once a caller emits a real disposition a replayed or expired intent would execute live against Forgejo. This is not a regression — Forgejo enforced no idempotency before either — and Story 3.12 owns the Forgejo slice. No test pins the deliberate no-op today.
status: done 2026-08-28
archived: 2026-09-18
resolution: already resolved: Commit 485fcf38; src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs:282-288 and :775-864 enforce creation and binding idempotency admission, with expiry and replay coverage at tests/Hexalith.Folders.Tests/Providers/Forgejo/ForgejoProviderTests.cs:704-954.

### DW-318: The parity double's rejection reason code matches neither spelling the real EventStore gateway produces, so its "production fidelity" claim is unverified against the actual gateway hop.
origin: spec-deferred 7cb3e93d48f6
location: references/Hexalith.EventStore/src/Hexalith.EventStore/ErrorHandling/DomainCommandRejectedExceptionHandler.cs:43
source_spec: `spec-archive-gateway-canonical-mapping.md`
severity: medium
reason: In production a Folders rejection reaches EventStoreGatewayException through DomainCommandRejectedExceptionHandler, which derives ProblemDetails reasonCode from DomainRejectionProblemCatalog.FromRejectionType(rejection.RejectionType) -- a kebab-case name derived from the rejection EVENT TYPE (folder-command-rejected), with a status drawn from a small set. The FolderResultCode never reaches the gateway exception in production at all. The double previously emitted the PascalCase enum name and now emits the snake_case canonical category; neither is the production wire spelling. Reconciling the two vocabularies would change the EventStore submodule or the caller-visible canonical error vocabulary, both of which this story's Block If and Never lists forbid.
status: done 2026-09-02
archived: 2026-09-18
resolution: closed by human decision: Treat the parity double as adapter-specific, remove its production-fidelity claim, and leave the production vocabulary unchanged.
decision: 2026-09-02 Document simulator — Treat the parity double as adapter-specific, remove its production-fidelity claim, and leave the production vocabulary unchanged.

### DW-336: Pre-existing Forgejo provider syntax errors block the normal Client.Tests project build.
origin: spec-deferred 14115ac2c839
location: src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs:808
source_spec: `spec-generated-client-conformance.md`
severity: high
reason: `dotnet build tests/Hexalith.Folders.Client.Tests/Hexalith.Folders.Client.Tests.csproj -m:1 -p:NuGetAudit=false -p:MinVerVersionOverride=1.0.0` fails before compiling the changed tests with CS1513 at ForgejoProvider.cs:808 and CS1519 at ForgejoProvider.cs:821. A source-isolated client conformance project builds and runs the changed tests successfully.
status: done 2026-09-06
archived: 2026-09-18
resolution: already resolved: Commit 3309644; src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs:808-823 now closes IsReplayEvidenceWellFormed correctly.

### DW-342: The unchanged Forgejo provider source blocks a clean rebuild of the core test assembly.
origin: spec-deferred 3f2fb6265e4e
location: src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs:808
source_spec: `spec-lifecycle-test-hygiene.md`
severity: high
reason: The baseline contains a brace error at ForgejoProvider.cs:808, so the in-scope test assembly was rebuilt only with that pre-existing source problem isolated out of tree. No production source was changed by this bundle.
status: done 2026-09-06
archived: 2026-09-18
resolution: already resolved: Commit 3309644; src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs:808-823 repairs the same duplicate syntax defect.

### DW-347: Reconcile EventStore nested FrontComposer/Memories gitlink objects with independently selected root gitlinks when EventStore advances.

origin: migrated from legacy ledger (""), 2026-09-05
location: references/Hexalith.EventStore/references/Hexalith.FrontComposer; references/Hexalith.EventStore/references/Hexalith.Memories
source_spec: `spec-update-submodules-and-hexalith-package-versions.md`
reason: EventStore recorded nested FrontComposer `20d62abd…` while the selected root gitlink was `d71790bb…`, and nested Memories `3a7a7025…` while the advanced root gitlink was `2f85536d…`; the Memories-only root bump correctly left those pre-existing EventStore nested pointers unchanged.
status: done 2026-09-05
archived: 2026-09-18
decision: 2026-09-05 Retain independent pins — Root repositories own compatible dependency selections independently; current nonrecursive development and the EventStore build are unaffected.
resolution: closed by human decision: Root repositories own compatible dependency selections independently; current nonrecursive development and the EventStore build are unaffected.
decision: 2026-09-05 Retain independent pins — Root repositories own compatible dependency selections independently; current nonrecursive development and the EventStore build are unaffected.

### DW-348: Restore Debug build of EventStore AggregateActor (`InspectPublicationRecoverySaveFailureAsync` missing on current EventStore tip).

origin: migrated from legacy ledger (""), 2026-09-05
location: references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/AggregateActor.cs:1114,3212
source_spec: `spec-update-submodules-and-hexalith-package-versions.md`
reason: The unchanged EventStore gitlink fails `dotnet build` with CS0103 at AggregateActor.cs:1114 and :3212 because `InspectPublicationRecoverySaveFailureAsync` is missing; the failure pre-existed and was not caused by the Memories pointer advance.
status: done 2026-09-05
archived: 2026-09-18
resolution: already resolved: Commit 8532f2b advanced references/Hexalith.EventStore from broken 5583e207 to 4ae9cee1; dotnet build src/Hexalith.EventStore.Server/Hexalith.EventStore.Server.csproj --no-restore -m:1 -p:NuGetAudit=false -p:MinVerVersionOverride=1.0.0 now succeeds with 0 warnings and 0 errors.

### DW-350: ForgejoProvider has an extra closing brace that blocks Release rebuild of Hexalith.Folders

origin: bmad-build review of Story 3.11 live-evidence path C waiver, 2026-09-06
location: src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs:821
source_spec: `_bmad-output/implementation-artifacts/spec-3-11-live-github-evidence-operator-action.md`
reason: HEAD fails `dotnet build` of Hexalith.Folders with CS1513/CS1519: extra `}` after `HasNoPriorOutcomeFields`. Pre-existing on main (Story 3.12 lineage); blocks rebuilding GitHubDependencyGuardTests in this session. Outside path C waiver scope.
status: done 2026-09-06
archived: 2026-09-18
resolution: already resolved: Commit 3309644; src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs:808-823 now has the closing brace before HasNoPriorOutcomeFields.

### DW-8: Concurrent identical-fingerprint clock skew at `InMemoryFolderRepository:56-91`

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 4 (2026-05-20)"), 2026-08-24
location: InMemoryFolderRepository:56-91
reason: Concurrent identical-fingerprint clock skew at `InMemoryFolderRepository:56-91` — current fingerprint composition is deterministic-per-inputs and does not include clock material. Deferred — only becomes live if a future fingerprint dimension adds time-based material.
status: done 2026-11-23
archived: 2026-11-24
resolution: A clock-skew regression races equivalent archive decisions made at different instants. Each racer supplies its own event fingerprint. The winner alone determines the ledger entry and archive timestamp. See spec-five-deferred-in-memory-appends.md.

### DW-67: `Resolve-Path (Join-Path $toolsParent '..')` resolves symlink targets in `tests/tools/run-governance-completeness-gates.ps1:16`

origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18)"), 2026-08-24
location: tests/tools/run-governance-completeness-gates.ps1:16
reason: `Resolve-Path (Join-Path $toolsParent '..')` resolves symlink targets in `tests/tools/run-governance-completeness-gates.ps1:16` — deferred, sibling scripts use the same pattern; revisit when a sibling tool persists absolute paths.
status: done 2026-11-22
archived: 2026-11-24
resolution: The runner derives the checkout root from the invoked script and uses literal filesystem paths. Runner tests cover a bracketed checkout and a directory alias. See spec-five-deferred-governance-prerequisites.md.

### DW-68: `CloneRow` round-trips YAML through serialize/parse and drops anchors, tags, and comments

origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs:991-1000
reason: `CloneRow` round-trips YAML through serialize/parse and drops anchors, tags, and comments [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs:991-1000`] — deferred, only used by negative-control tests; revisit if production validators start caring about tag/anchor metadata.
status: done 2026-10-28
archived: 2026-11-24
resolution: Replaced serialize/parse cloning after a regression reproduced collection-tag loss. A reference-identity graph clone preserves scalar/collection tags, anchors, styles, shared and recursive aliases, distinct equal nodes and mutation isolation. Comments are unavailable after initial parsing. See spec-five-deferred-yaml-governance.md.

### DW-69: `EvaluateExitCriteriaRows` can emit both `exit_criteria_duplicate` and `exit_criteria_malformed` for the same Cx when duplicates exist

origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs:742-790
reason: `EvaluateExitCriteriaRows` can emit both `exit_criteria_duplicate` and `exit_criteria_malformed` for the same Cx when duplicates exist [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs:742-790`] — deferred, noise rather than correctness.
status: done 2026-10-28
archived: 2026-11-24
resolution: Duplicate criteria emit one duplicate diagnostic before row metadata validation; malformed unique rows still fail. Covered by focused governance regressions. See spec-five-deferred-governance-inputs.md.

### DW-70: `FindRepositoryRoot` throws `InvalidOperationException("GOVERNANCE-PREREQUISITE-DRIFT: ...")`

origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs:1099-1115
reason: `FindRepositoryRoot` throws `InvalidOperationException("GOVERNANCE-PREREQUISITE-DRIFT: ...")` — exception terminology hints at a categorized exit but the throw is uncaught and surfaces as a Shouldly/xUnit crash [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs:1099-1115`] — deferred, will be resolved by the decision on `prerequisite_drift` script semantics.
status: done 2026-11-22
archived: 2026-11-24
decision: 2026-08-25 Preserve drift status — Emit structured prerequisite_drift report and exit semantics with focused runner tests.
resolution: Root discovery, missing SDK or assembly, and zero executed tests publish `prerequisite_drift` with a nonzero exit. Runner tests distinguish these outcomes from ordinary test failures. See spec-five-deferred-governance-prerequisites.md.

### DW-71: Encoding/BOM handling in `File.ReadAllText` calls inside `SafetyInvariantGateTests`

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-17)"), 2026-08-24
location: File.ReadAllText
reason: Encoding/BOM handling in `File.ReadAllText` calls inside `SafetyInvariantGateTests` — deferred, low likelihood any scanned file in the safety scope is non-UTF-8 today; revisit when scan inputs broaden beyond JSON/YAML/Markdown sources we author.
status: done 2026-10-28
archived: 2026-11-24
resolution: Verified the existing strict UTF-8 ReadRequiredFile/DecodeSafetyText path; File.ReadAllText no longer appears in the safety gate. Existing TextInputAcceptsStrictUtf8WithOptionalBom, TextInputRejectsUnsupportedEncodingsAndReplacementFallback and FileInputEnforcesSizeEncodingAndSafeReadFailures cover optional UTF-8 BOM, invalid/unsupported encoding, file size and safe read failures. See spec-five-deferred-yaml-shapes.md.

### DW-72: JSON duplicate-keys detection in corpus / inventory / quarantine fixtures

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-17)"), 2026-08-24
location: JsonDocument
reason: JSON duplicate-keys detection in corpus / inventory / quarantine fixtures — deferred; relying on `JsonDocument` default behavior is acceptable for fixtures we own and write by hand. Revisit if multiple authors begin merging the corpus concurrently.
status: done 2026-10-28
archived: 2026-11-24
resolution: Reject duplicate decoded JSON properties recursively through the shared bounded parser. Verified by SafetyInvariantGateTests; see spec-five-deferred-safety-inputs.md.

### DW-73: `AssertMetadataOnly` blacklist missing Linux absolute-path roots

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-17)"), 2026-08-24
location: AssertMetadataOnly
reason: `AssertMetadataOnly` blacklist missing Linux absolute-path roots (`/var/`, `/tmp/`, `/home/`, `/Users/`) — deferred. The gate runs primarily on Windows today, and the inventory `structured_exclusions` does not yet target Linux runner paths. Revisit when CI matrix expands to Linux/macOS or when a contributor reports a Linux-specific leak class.
status: done 2026-10-28
archived: 2026-11-24
resolution: Reject temporary and variable-data absolute paths and the actual checkout path in metadata diagnostics. Verified by SafetyInvariantGateTests; see spec-five-deferred-safety-inputs.md.

### DW-74: Isolated regeneration does not copy repo-root `nuget.config`

origin: migrated from legacy ledger ("Deferred from: code review of 1-14-wire-contract-spine-drift-and-generated-client-ci-gates (2026-05-17)"), 2026-08-24
location: tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:214-227
reason: Isolated regeneration does not copy repo-root `nuget.config` [`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:214-227`]. CI runner happens to use the same `nuget.org`-only sources today; revisit if a private feed is added.
status: done 2026-11-23
archived: 2026-11-24
resolution: Isolated regeneration copies and verifies the repository NuGet configuration before using the public generation target. See spec-five-deferred-sdk-generation-boundaries.md.

### DW-78: Case-sensitivity / symlink edge cases in `ValidateRepositoryRelativeApprovalSource`

origin: migrated from legacy ledger ("Deferred from: code review of 1-14-wire-contract-spine-drift-and-generated-client-ci-gates (2026-05-17)"), 2026-08-24
location: tests/tools/parity-oracle-generator/Program.cs:783-801
reason: Case-sensitivity / symlink edge cases in `ValidateRepositoryRelativeApprovalSource` [`tests/tools/parity-oracle-generator/Program.cs:783-801`]. `OrdinalIgnoreCase` prefix check accepts case-mismatched paths on Linux; not exploitable today (no symlinks in `docs/`).
status: done 2026-10-28
archived: 2026-11-24
resolution: Approval sources use platform-appropriate containment and reject symlink/reparse-point traversal before collapsing parent segments; CLI regressions cover directory/file links, case-only sibling roots, and ordinary relative files. See spec-five-deferred-generator-inputs.md.

### DW-81: `--initialize-baseline` silently overwrites without `--force`/backup

origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle round 3 (2026-05-17)"), 2026-08-24
location: tests/tools/parity-oracle-generator/Program.cs --initialize-baseline branch
reason: `--initialize-baseline` silently overwrites without `--force`/backup [`tests/tools/parity-oracle-generator/Program.cs --initialize-baseline branch`] — UX concern, not correctness. Failing-CI path of least resistance is to nuke the baseline; mitigated socially by sprint review.
status: done 2026-10-28
archived: 2026-11-24
resolution: Baseline initialization requires --force-baseline-overwrite for an existing target and uses FileMode.CreateNew without force; linked baseline output paths are rejected; CLI tests cover create/refuse/replace, force without initialization, and invalid-candidate preservation. See spec-five-deferred-generator-inputs.md.
decision: 2026-08-25 Require force — Add --force-baseline-overwrite or an atomic backup requirement, reject an existing target without it, and cover both paths with focused CLI tests.

### DW-82: `AuditKey` regex does not check duplicate-after-normalization

origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle round 3 (2026-05-17)"), 2026-08-24
location: tests/tools/parity-oracle-generator/Program.cs ReadAuditMetadataKeys
reason: `AuditKey` regex does not check duplicate-after-normalization [`tests/tools/parity-oracle-generator/Program.cs ReadAuditMetadataKeys`] — the lowercase requirement catches mixed-case duplicates today; reopen if the audit-key vocabulary loosens its case rule.
status: done 2026-10-28
archived: 2026-11-24
resolution: Duplicate audit-key names fail before sorting instead of being silently deduplicated; strict lowercase vocabulary uses absolute regex anchors, with duplicate, mixed-case, and forced-baseline newline regressions. See spec-five-deferred-generator-inputs.md.

### DW-84: `NormalizeName` leading separator/digit silently produces invalid names

origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle round 3 (2026-05-17)"), 2026-08-24
location: tests/tools/parity-oracle-generator/Program.cs NormalizeName
reason: `NormalizeName` leading separator/digit silently produces invalid names [`tests/tools/parity-oracle-generator/Program.cs NormalizeName`] — current OpenAPI does not declare parameters with these shapes.
status: done 2026-10-28
archived: 2026-11-24
resolution: Inline and referenced parameter names must start with an ASCII letter and contain only ASCII letters/digits/hyphens/underscores; malformed names fail before normalization or output, with empty, separator/digit, punctuation, Unicode, and newline regressions. See spec-five-deferred-generator-inputs.md.

### DW-86: `ReadConsistencyClass` extra-keys / scalar-form produces opaque "value not in enum" rather than `prerequisite_drift:`

origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle round 3 (2026-05-17)"), 2026-08-24
location: tests/tools/parity-oracle-generator/Program.cs ReadConsistencyClass
reason: `ReadConsistencyClass` extra-keys / scalar-form produces opaque "value not in enum" rather than `prerequisite_drift:` [`tests/tools/parity-oracle-generator/Program.cs ReadConsistencyClass`] — diagnostic surface improvement only.
status: done 2026-10-28
archived: 2026-11-24
resolution: Read-consistency metadata validates the declared two-field mapping, nonempty/non-null scalar values, and known read classes, with prerequisite-drift diagnostics and output-preservation regressions. See spec-five-deferred-generator-inputs.md.

### DW-93: Cross-type numeric zero encoding asymmetry (`src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:230-260`)

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:230-260
reason: Cross-type numeric zero encoding asymmetry (`src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:230-260`). Same logical zero produces different canonical bytes via `double`, `float`, `decimal`, integer. Spec does not require cross-type equivalence.
status: done 2026-11-23
archived: 2026-11-24
resolution: Golden hash vectors pin the existing integer, binary32, binary64 and decimal zero encodings. Signed zeros converge within each floating-point type, and decimal zeros retain their scale. See spec-five-deferred-sdk-hash-conformance.md.

### DW-94: Static constructor failure mode is opaque (`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:303-317`). Trade-off: fail-fast at type init vs. fail-on-first-call.

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:303-317
reason: Static constructor failure mode is opaque (`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:303-317`). Trade-off: fail-fast at type init vs. fail-on-first-call.
status: done 2026-11-23
archived: 2026-11-24
decision: 2026-08-25 Validate on call — Move drift validation into the file-mutation helper entry point and throw a direct, actionable InvalidOperationException.
resolution: The named Remove enum member eliminated the static constructor in 76b96cf7edfdf8d3dc461341dda7c8cf9de6c1c4. A regression verifies that an unsupported kind raises InvalidOperationException directly from the mutation hash call. See spec-five-deferred-sdk-generation-boundaries.md.

### DW-95: `YamlNodeExtensions` mixed-visibility surface — public loader, internal extensions (`src/Hexalith.Folders.Client/Generation/Shared/YamlContractLoader.cs:158-167`).

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generation/Shared/YamlContractLoader.cs:158-167
reason: `YamlNodeExtensions` mixed-visibility surface — public loader, internal extensions (`src/Hexalith.Folders.Client/Generation/Shared/YamlContractLoader.cs:158-167`).
status: done 2026-11-23
archived: 2026-11-24
resolution: The shared loader and node extensions are internal to the non-packable generation assembly. The generator and client tests use the existing friend-assembly declarations. See spec-five-deferred-sdk-generation-boundaries.md.

### DW-96: Test `GetRawText` doesn't distinguish JSON value types in corpus comparison helper (`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs`). Pre-existing Round 3 deferral.

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs
reason: Test `GetRawText` doesn't distinguish JSON value types in corpus comparison helper (`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs`). Pre-existing Round 3 deferral.
status: done 2026-11-23
archived: 2026-11-24
resolution: Corpus hash vectors now exercise null, boolean, numeric and string inputs through their SDK canonical representations, including UInt64.MaxValue. See spec-five-deferred-sdk-hash-conformance.md.

### DW-98: `NormalizeName` acronym handling produces non-obvious fail-closed diagnostics

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generation/Shared/YamlContractLoader.cs:98-128
reason: `NormalizeName` acronym handling produces non-obvious fail-closed diagnostics (`src/Hexalith.Folders.Client/Generation/Shared/YamlContractLoader.cs:98-128`). No current spine uses acronym-suffix parameters.
status: done 2026-11-23
archived: 2026-11-24
resolution: Parameter matching recognizes acronym word boundaries in inline and referenced names. Ambiguous wire names produce an operation-specific diagnostic. See spec-five-deferred-sdk-field-resolution.md.

### DW-99: Subnormal `double`s from FMA-fused arithmetic may diverge across hardware classes

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:230-240
reason: Subnormal `double`s from FMA-fused arithmetic may diverge across hardware classes (`src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:230-240`). No current arithmetic-derived idempotency field.
status: done 2026-11-23
archived: 2026-11-24
resolution: The SDK suite pins signed and adjacent binary64 subnormals by bit pattern. A fused multiply-add and its separately rounded equivalent produce distinct subnormal results, each with its expected hash. See spec-five-deferred-sdk-hash-conformance.md.

### DW-101: `LocateRepositoryRoot` fallback if `AppContext.BaseDirectory` is also empty (`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:475-485`). Single-file-publish edge case.

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:475-485
reason: `LocateRepositoryRoot` fallback if `AppContext.BaseDirectory` is also empty (`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:475-485`). Single-file-publish edge case.
status: done 2026-11-23
archived: 2026-11-24
resolution: When both the assembly and application paths are empty, repository discovery walks upward from the working directory. See spec-five-deferred-sdk-generation-boundaries.md.

### DW-102: `EnumerableExtensions.WhereNotNull<T>` constrained to reference types only (`tests/Hexalith.Folders.Client.Tests/EnumerableExtensions.cs:5`).

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: tests/Hexalith.Folders.Client.Tests/EnumerableExtensions.cs:5
reason: `EnumerableExtensions.WhereNotNull<T>` constrained to reference types only (`tests/Hexalith.Folders.Client.Tests/EnumerableExtensions.cs:5`).
status: done 2026-11-23
archived: 2026-11-24
resolution: SDK conformance uses LINQ OfType<string> to select present request schemas. The one-use reference-only helper was removed. See spec-five-deferred-sdk-verification.md.

### DW-105: `ParsedProblemDetailsCache` is a nested `private sealed class` visible to Newtonsoft reflection (`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:104-118`).

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:104-118
reason: `ParsedProblemDetailsCache` is a nested `private sealed class` visible to Newtonsoft reflection (`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:104-118`).
status: done 2026-11-23
archived: 2026-11-24
resolution: Typed Problem Details uses a reference tuple and atomic publication without a nested SDK cache type. Concurrent reads verify a shared projection. See spec-five-deferred-sdk-verification.md.

### DW-106: `--repository-root` argument not validated for absolute-path-ness inside the generator (`src/Hexalith.Folders.Client/Generation/Program.cs:9-13`).

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generation/Program.cs:9-13
reason: `--repository-root` argument not validated for absolute-path-ness inside the generator (`src/Hexalith.Folders.Client/Generation/Program.cs:9-13`).
status: done 2026-10-28
archived: 2026-11-24
resolution: `Generation/Program.cs` rejects blank or non-fully-qualified roots before input reads or output writes. `GeneratorRejectsNonAbsoluteRepositoryRootBeforeReadingInputs` covers blank, dot, relative and parent-relative inputs and unchanged existing artifacts.

### DW-108: Test corpus classification polarity is forward-fragile (`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:315-322`). Flips when AC 6 normalization implemented.

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:315-322
reason: Test corpus classification polarity is forward-fragile (`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:315-322`). Flips when AC 6 normalization implemented.
status: done 2026-11-23
archived: 2026-11-24
resolution: The SDK corpus test matches the exact classification vocabulary at the raw-field boundary. New rules with familiar prefixes fail with the case ID and classification. See spec-five-deferred-sdk-hash-conformance.md.

### DW-109: `FileMutationRequestFileOperationKind` enum drift detection only checks ordinal collisions, not `EnumMember` wire-value drift

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:303-317
reason: `FileMutationRequestFileOperationKind` enum drift detection only checks ordinal collisions, not `EnumMember` wire-value drift (`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:303-317`).
status: done 2026-11-23
archived: 2026-11-24
resolution: The SDK tests compare the generated enum metadata to the base schema and verify each mutation hash against its operation-specific OpenAPI token. See spec-five-deferred-sdk-field-resolution.md.

### DW-110: `IdempotencyField.ToCanonicalLine()` bypasses `RejectControlCharacters`

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:308-312
reason: `IdempotencyField.ToCanonicalLine()` bypasses `RejectControlCharacters` (`src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:308-312`). Direct callers (e.g. Story 1.13 oracle) skip validation.
status: done 2026-10-28
archived: 2026-11-24
resolution: `Idempotency/IdempotencyField.cs` calls the existing identifier validator directly. Client generation regressions require identical direct/Compute rejection for controls, BOM, line separators and malformed surrogates, while preserving value escaping, valid Unicode paths and omitted/null encodings.

### DW-112: Typed `ProblemDetails` companion folder placement

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 2 (2026-05-15)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:73-93
reason: Typed `ProblemDetails` companion folder placement (`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:73-93`) — conceptually neither idempotency nor NSwag-generated; could move under `Idempotency/` or split into its own generated file. Non-blocking ownership concern.
status: done 2026-11-23
archived: 2026-11-24
resolution: The typed API exception companion lives in the Serialization folder and keeps its generated namespace and public members. See spec-five-deferred-sdk-verification.md.

### DW-113: Defensive validation for empty parameter `$ref` / empty `name` scalar (`src/Hexalith.Folders.Client/Generation/Program.cs:201-211`) — spine currently has neither; defensive only.

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 2 (2026-05-15)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generation/Program.cs:201-211
reason: Defensive validation for empty parameter `$ref` / empty `name` scalar (`src/Hexalith.Folders.Client/Generation/Program.cs:201-211`) — spine currently has neither; defensive only.
status: done 2026-10-28
archived: 2026-11-24
resolution: `EnumerateParameters` rejects blank/missing inline or referenced names, missing reference targets and malformed/nonlocal parameter references before publication. Client generation regressions verify both output artifacts remain unchanged on rejection, preserve legal non-helper punctuation names and pin canonical isolated regeneration to committed bytes.

### DW-116: Multi-level nested-path NRE risk (`src/Hexalith.Folders.Client/Generation/Program.cs:130`) — `Root?.A.B.C` is null-safe only on the first hop; revisit if spine adds 3+ level equivalence paths.

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 2 (2026-05-15)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generation/Program.cs:130
reason: Multi-level nested-path NRE risk (`src/Hexalith.Folders.Client/Generation/Program.cs:130`) — `Root?.A.B.C` is null-safe only on the first hop; revisit if spine adds 3+ level equivalence paths.
status: done 2026-10-28
archived: 2026-11-24
resolution: `ResolveField` emits null propagation at every nested hop while retaining root-based presence. `GeneratedNestedHelperHandlesNullAtEveryDepthAndRetainsPresenceSemantics` compiles and executes the actual emitted helper for absent root, null intermediate, null leaf and a supplied leaf; hashes match canonical expected fields.

### DW-149: P13: `FileContextContractGroupTests.ResolveRefs` only verifies that `$ref` targets exist; examples are not validated against their target schemas

origin: migrated from legacy ledger ("Deferred from: code review of 1-9-author-file-mutation-and-context-query-contract-groups (2026-05-13)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/FileContextContractGroupTests.cs:ResolveRefs
reason: P13: `FileContextContractGroupTests.ResolveRefs` only verifies that `$ref` targets exist; examples are not validated against their target schemas. Adding examples-must-be-valid coverage requires a JSON-Schema validator (e.g., `JsonSchema.Net` or `NJsonSchema`) in the contract test project. Belongs to a wider contract-test-harness story alongside Story 1.13/1.14 gates. (`tests/Hexalith.Folders.Contracts.Tests/OpenApi/FileContextContractGroupTests.cs:ResolveRefs`, `tests/Hexalith.Folders.Contracts.Tests/OpenApi/WorkspaceLockContractGroupTests.cs`)
status: done 2026-11-23
archived: 2026-11-24
resolution: The candidate generator validates bound file-context JSON request and response examples against Draft 2020-12 schemas, including referenced and inline values. Historical v1 fixtures retain their targeted checks. See spec-five-deferred-contract-fixture-verification.md.

### DW-153: `ResolveRefs` in the contract validator only verifies that JSON-pointer targets exist; it does not check that a `$ref` under `schema:` actually points to a schema component (or that a `$ref` under…

origin: migrated from legacy ledger ("Deferred from: code review of 1-8-author-workspace-and-lock-contract-groups (2026-05-13)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/WorkspaceLockContractGroupTests.cs:300-352
reason: `ResolveRefs` in the contract validator only verifies that JSON-pointer targets exist; it does not check that a `$ref` under `schema:` actually points to a schema component (or that a `$ref` under `parameters:` points to a parameter). Easy to enhance once a wider validator pass is undertaken. (`tests/Hexalith.Folders.Contracts.Tests/OpenApi/WorkspaceLockContractGroupTests.cs:300-352`)
status: done 2026-11-23
archived: 2026-11-24
resolution: The workspace-lock contract suite checks that schema and parameter references resolve to the expected kinds, and reports the location and target of a mismatch. See spec-five-deferred-contract-fixture-verification.md.

### DW-154: `EnumerateNamedFields` does not descend into inline example map keys when checking for forbidden token-shaped names

origin: migrated from legacy ledger ("Deferred from: code review of 1-8-author-workspace-and-lock-contract-groups (2026-05-13)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/WorkspaceLockContractGroupTests.cs:250-288
reason: `EnumerateNamedFields` does not descend into inline example map keys when checking for forbidden token-shaped names — only walks `properties:` keys and `name:` scalars. A property name accidentally introduced inline in an example would slip past. Revisit when example-introspection coverage is broadened. (`tests/Hexalith.Folders.Contracts.Tests/OpenApi/WorkspaceLockContractGroupTests.cs:250-288`)
status: done 2026-11-23
archived: 2026-11-24
resolution: The workspace-lock field guard walks the payload keys of inline, named, component, and schema examples, including map keys in arrays. See spec-five-deferred-contract-fixture-verification.md.

### DW-160: Contract test uses `FindRepositoryRoot()` keyed on `Hexalith.Folders.slnx` filename

origin: migrated from legacy ledger ("Deferred from: code review of 1-8-author-workspace-and-lock-contract-groups (2026-05-13)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/WorkspaceLockContractGroupTests.cs:402-418
reason: Contract test uses `FindRepositoryRoot()` keyed on `Hexalith.Folders.slnx` filename. Brittle if solution renamed or test run outside the working copy. Revisit when contract tests adopt embedded-resource pattern. (`tests/Hexalith.Folders.Contracts.Tests/OpenApi/WorkspaceLockContractGroupTests.cs:402-418`)
status: done 2026-11-23
archived: 2026-11-24
resolution: The workspace-lock tests embed the canonical spine and notes at build time. Their six tests passed from a copy of the assembly outside the checkout. See spec-five-deferred-artifact-verification-inputs.md.

### DW-165: `openapi` guard prefix too narrow — `ShouldNotContainKey("openapi")` catches only the exact key; `openapi_version` or `openapi:` nested under another key would bypass it

origin: migrated from legacy ledger ("Deferred from: code review of 1-3-seed-minimally-valid-normative-fixtures (2026-05-13)"), 2026-08-24
location: tests/Hexalith.Folders.Testing.Tests/FixtureContractTests.cs:NormativeFixturesAreParseableAndCarryOwnershipMetadata
reason: `openapi` guard prefix too narrow — `ShouldNotContainKey("openapi")` catches only the exact key; `openapi_version` or `openapi:` nested under another key would bypass it. Low risk: `source_marker` and `mutation_rules` already document the intent; revisit if the guard needs hardening. (`tests/Hexalith.Folders.Testing.Tests/FixtureContractTests.cs:NormativeFixturesAreParseableAndCarryOwnershipMetadata`)
status: done 2026-11-23
archived: 2026-11-24
resolution: The previous-spine fixture test parses YAML and rejects OpenAPI version keys in nested maps and sequences while allowing mentions in scalar values. See spec-five-deferred-contract-fixture-verification.md.

### DW-174: `ProductionUrl` regex in `ExitCriteriaDecisionArtifactTests` would reject legitimate documentation citations such as `https://learn.microsoft.com/...` if any are added later

origin: migrated from legacy ledger ("Deferred from: code review of 1-4-author-phase-0-5-pre-spine-workshop-deliverables (2026-05-12)"), 2026-08-24
location: tests/Hexalith.Folders.Testing.Tests/ExitCriteriaDecisionArtifactTests.cs:222-224
reason: `ProductionUrl` regex in `ExitCriteriaDecisionArtifactTests` would reject legitimate documentation citations such as `https://learn.microsoft.com/...` if any are added later. No current usage; revisit if a citation outside the `.invalid` TLD becomes necessary. (`tests/Hexalith.Folders.Testing.Tests/ExitCriteriaDecisionArtifactTests.cs:222-224`)
status: done 2026-11-23
archived: 2026-11-24
resolution: Decision checks accept HTTPS Microsoft Learn citations resolved from Markdown links. The S2 issuer and discovery examples still require synthetic .invalid endpoints. See spec-five-deferred-artifact-verification-inputs.md.

### DW-176: `File.ReadAllText` in the doc-verification test makes no encoding assertion

origin: migrated from legacy ledger ("Deferred from: code review of 1-4-author-phase-0-5-pre-spine-workshop-deliverables (2026-05-12)"), 2026-08-24
location: File.ReadAllText
reason: `File.ReadAllText` in the doc-verification test makes no encoding assertion — BOM / UTF-16 edge cases would silently misread the artifact. Low risk: project standardizes on UTF-8. Revisit if an editor introduces non-UTF-8 content.
status: done 2026-11-23
archived: 2026-11-24
resolution: Decision checks read strict UTF-8 with an optional UTF-8 BOM. Invalid sequences and NUL-containing text fail with the document path. See spec-five-deferred-artifact-checks.md.

### DW-186: Simultaneous-cancellation TOCTOU in `Eventually.UntilAsync`: when both `timeoutSource.Token` and the caller's `cancellationToken` fire in the same quantum, the `when` filter evaluates `false` and…

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold patch-set (2026-05-13)"), 2026-08-24
location: src/Hexalith.Folders.Testing/Polling/Eventually.cs
reason: Simultaneous-cancellation TOCTOU in `Eventually.UntilAsync`: when both `timeoutSource.Token` and the caller's `cancellationToken` fire in the same quantum, the `when` filter evaluates `false` and raw `OperationCanceledException` propagates instead of `TimeoutException`. Low probability for a testing utility; acceptable trade-off. (`src/Hexalith.Folders.Testing/Polling/Eventually.cs`)
status: done 2026-11-23
archived: 2026-11-24
resolution: Poller cancellation reports a timeout when the deadline and caller cancellation have both fired at classification. An already-canceled caller prevents probe invocation. See spec-five-deferred-test-harness.md.

### DW-187: `TaskId`, `CorrelationId`, `IdempotencyKey` not validated at `TestFolderContext` construction

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold patch-set (2026-05-13)"), 2026-08-24
location: src/Hexalith.Folders.Testing/Factories/TestFolderContext.cs
reason: `TaskId`, `CorrelationId`, `IdempotencyKey` not validated at `TestFolderContext` construction — intentional asymmetric design: stream-segment fields validated early; header fields validated at header-build time by `ValidateHeaderValue`. (`src/Hexalith.Folders.Testing/Factories/TestFolderContext.cs`)
status: done 2026-11-23
archived: 2026-11-24
resolution: Construction now applies the populated and control-character checks to the task ID, correlation ID, and idempotency key. Tests cover each constructor parameter. See spec-five-deferred-test-harness.md.

### DW-188: `"diff --git"` in `CredentialMaterialMarkers` is overly broad; would false-positive on any fixture legitimately containing a diff snippet

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold patch-set (2026-05-13)"), 2026-08-24
location: tests/Hexalith.Folders.Testing.Tests/FixtureContractTests.cs
reason: `"diff --git"` in `CredentialMaterialMarkers` is overly broad; would false-positive on any fixture legitimately containing a diff snippet. Pre-existing marker moved from old `ShouldNotContain` calls; no current fixture affected. (`tests/Hexalith.Folders.Testing.Tests/FixtureContractTests.cs`)
status: done 2026-11-23
archived: 2026-11-24
resolution: Synthetic fixture patches are accepted. The fixture scanner still detects embedded credentials and reports the matched marker without printing the fixture. See spec-five-deferred-artifact-checks.md.

### DW-189: `TestFolderContext` changed from positional record to custom-constructor record

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold patch-set (2026-05-13)"), 2026-08-24
location: src/Hexalith.Folders.Testing/Factories/TestFolderContext.cs
reason: `TestFolderContext` changed from positional record to custom-constructor record — loses compiler-synthesised positional deconstruction and `System.Text.Json` deserialisation support without a custom converter. Testing helper; neither usage pattern expected. (`src/Hexalith.Folders.Testing/Factories/TestFolderContext.cs`)
status: done 2026-11-23
archived: 2026-11-24
resolution: The validated record supports deconstruction in its original positional order. A round-trip test verifies the existing System.Text.Json constructor binding. See spec-five-deferred-test-harness.md.

### DW-191: A probe's own `OperationCanceledException` (from an unrelated internal token) may be misattributed as a timeout when `timeoutSource.IsCancellationRequested` is simultaneously true

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold patch-set (2026-05-13)"), 2026-08-24
location: src/Hexalith.Folders.Testing/Polling/Eventually.cs
reason: A probe's own `OperationCanceledException` (from an unrelated internal token) may be misattributed as a timeout when `timeoutSource.IsCancellationRequested` is simultaneously true. Very low probability for a test utility. (`src/Hexalith.Folders.Testing/Polling/Eventually.cs`)
status: done 2026-11-23
archived: 2026-11-24
resolution: Timeout translation applies to cancellation carrying the polling token. Tests verify that a different probe token propagates, including a child linked to the polling token. See spec-five-deferred-test-harness.md.

### DW-192: `CollectPrecedingProseContext` early-break limits exemption window to the immediately preceding prose line

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold patch-set (2026-05-13)"), 2026-08-24
location: tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs
reason: `CollectPrecedingProseContext` early-break limits exemption window to the immediately preceding prose line — intentional per 2026-05-12 review finding ("immediate preceding prose must carry the warning"); a warning comment separated from the recursive command by one non-warning line will not be seen. (`tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs`)
status: done 2026-11-23
archived: 2026-11-24
resolution: The scaffold check uses the nearest prose line and requires the warning to address the command. Backtick and tilde fences both support an adjacent warning. See spec-five-deferred-artifact-verification-inputs.md.

### DW-193: `C6MappingArtifactMirrorsArchitectureVocabularyBidirectionally` checks backtick-wrapped event names in architecture.md

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold round 2 (2026-05-12)"), 2026-08-24
location: tests/Hexalith.Folders.Testing.Tests/ExitCriteriaDecisionArtifactTests.cs
reason: `C6MappingArtifactMirrorsArchitectureVocabularyBidirectionally` checks backtick-wrapped event names in architecture.md — tests pass because events appear backtick-wrapped in prose, but the canonical transition table uses bare cell names; design nuance, not a failure. (`tests/Hexalith.Folders.Testing.Tests/ExitCriteriaDecisionArtifactTests.cs`)
status: done 2026-11-23
archived: 2026-11-24
resolution: The C6 check compares states, positive-edge event names and reserved names against their respective mapping declarations. Tests cover changes hidden by incidental prose. See spec-five-deferred-artifact-checks.md.

### DW-194: Dynamic `last reviewed` date in row-date assertions changes failure semantics from hard-coded `"2026-05-11"` to front-matter-derived date

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold round 2 (2026-05-12)"), 2026-08-24
location: tests/Hexalith.Folders.Testing.Tests/ExitCriteriaDecisionArtifactTests.cs
reason: Dynamic `last reviewed` date in row-date assertions changes failure semantics from hard-coded `"2026-05-11"` to front-matter-derived date — intentional improvement; undocumented scope change. (`tests/Hexalith.Folders.Testing.Tests/ExitCriteriaDecisionArtifactTests.cs`)
status: done 2026-11-23
archived: 2026-11-24
resolution: The C3 and C4 checks validate ISO calendar dates and require a row under the Decision heading to match the header date. Historical rows remain valid. See spec-five-deferred-artifact-verification-inputs.md.

### DW-195: `"diff --git"` in `SecretSubstringDenylist` alongside credential patterns produces confusing diagnostic; intent is correct (no patch content in docs) but classification is misleading

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold round 2 (2026-05-12)"), 2026-08-24
location: tests/Hexalith.Folders.Testing.Tests/ExitCriteriaDecisionArtifactTests.cs
reason: `"diff --git"` in `SecretSubstringDenylist` alongside credential patterns produces confusing diagnostic; intent is correct (no patch content in docs) but classification is misleading. (`tests/Hexalith.Folders.Testing.Tests/ExitCriteriaDecisionArtifactTests.cs`)
status: done 2026-11-23
archived: 2026-11-24
resolution: Decision documents report Git patches separately from credentials. Tests distinguish discussion of the command from patch headers, including Git output without path prefixes. See spec-five-deferred-artifact-checks.md.

### DW-196: `RepositoryRoot` `MaxAncestors = 12` magic number; could throw `InvalidOperationException` on deeply nested CI paths. 12 is sufficient for known repo layouts; pre-existing design.

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold round 2 (2026-05-12)"), 2026-08-24
location: RepositoryRoot
reason: `RepositoryRoot` `MaxAncestors = 12` magic number; could throw `InvalidOperationException` on deeply nested CI paths. 12 is sufficient for known repo layouts; pre-existing design.
status: done 2026-11-23
archived: 2026-11-24
resolution: The fixture, decision and wireflow checks walk to the nearest Folders solution. Regressions cover 24 nested directories, nested solutions and a missing marker. See spec-five-deferred-artifact-checks.md.

### DW-208: F2: Verification Coverage AC mapping unenforced — rows in `docs/contract/idempotency-and-parity-rules.md` "Verification Coverage" cite ACs by number but the mapping is doc-only; renaming a test or…

origin: migrated from legacy ledger ("Deferred from: code review of 1-5-finalize-idempotency-equivalence-and-adapter-parity-rules (2026-05-13)"), 2026-08-24
location: docs/contract/idempotency-and-parity-rules.md
reason: F2: Verification Coverage AC mapping unenforced — rows in `docs/contract/idempotency-and-parity-rules.md` "Verification Coverage" cite ACs by number but the mapping is doc-only; renaming a test or modifying its scope leaves the AC mapping silently stale. Revisit if traceability tooling becomes available.
status: done 2026-11-23
archived: 2026-11-24
resolution: The artifact suite compares the verification table with the acceptance criteria in Story 1.5 and the executable tests named in code. See spec-five-deferred-contract-fixture-verification.md.

### DW-210: F4: `File.ReadAllText` BOM/encoding handling — `tests/Hexalith.Folders.Testing.Tests/ContractRulesArtifactTests.cs` reads files without explicit encoding; a UTF-8-BOM commit could shift `IndexOf`…

origin: migrated from legacy ledger ("Deferred from: code review of 1-5-finalize-idempotency-equivalence-and-adapter-parity-rules (2026-05-13)"), 2026-08-24
location: tests/Hexalith.Folders.Testing.Tests/ContractRulesArtifactTests.cs
reason: F4: `File.ReadAllText` BOM/encoding handling — `tests/Hexalith.Folders.Testing.Tests/ContractRulesArtifactTests.cs` reads files without explicit encoding; a UTF-8-BOM commit could shift `IndexOf` offsets. Project standardizes on UTF-8 without BOM; revisit if an editor introduces non-UTF-8 content.
status: done 2026-11-23
archived: 2026-11-24
resolution: Contract-rule artifact tests use the shared strict UTF-8 reader for Markdown, YAML, and JSON inputs. It accepts an optional UTF-8 BOM and identifies invalid files by path. See spec-five-deferred-artifact-verification-inputs.md.

### DW-212: Duplicate switch logic in `Resolve*OperationKindWireValue` / `Resolve*OperationId`

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:354-368
reason: Duplicate switch logic in `Resolve*OperationKindWireValue` / `Resolve*OperationId` [`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:354-368`] — cosmetic refactor; two switches will drift only if a new enum value lands without updating both.
status: done 2026-11-23
archived: 2026-11-24
resolution: The shared helper hashes the effective typed enum using the SDK wire encoder. The concrete add, change and remove requests use the same kind for hashing and serialization. See spec-five-deferred-sdk-field-resolution.md.

### DW-213: `EnsureDeclaredOrder` duplicate-after-sort message wording

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:1375-1394
reason: `EnsureDeclaredOrder` duplicate-after-sort message wording [`src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:1375-1394`] — cosmetic; order check fires before duplicate check for differently-cased equal names.
status: done 2026-10-28
archived: 2026-11-24
resolution: `EnsureDeclaredOrder` checks exact duplicates before ordering. `DuplicateFieldDiagnosticPrecedesOrderDiagnosticWithoutChangingCaseSensitivity` pins duplicate-first diagnostics and ordinal case-sensitive identity: differently cased paths are distinct and remain subject to ordinal ordering.

### DW-214: `ResolveField` perf nit — rebuilds `operationParameters` per field [`src/Hexalith.Folders.Client/Generation/Program.cs:616-638`] — micro-optimization; field counts per operation are small.

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generation/Program.cs:616-638
reason: `ResolveField` perf nit — rebuilds `operationParameters` per field [`src/Hexalith.Folders.Client/Generation/Program.cs:616-638`] — micro-optimization; field counts per operation are small.
status: done 2026-11-23
archived: 2026-11-24
resolution: Each operation builds a single normalized parameter index with declaration order for lookup and helper argument ordering. See spec-five-deferred-sdk-field-resolution.md.

### DW-217: MSBuild `<None Remove>` / `<None Include>` order-dependence in client csproj

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj:1193-1199
reason: MSBuild `<None Remove>` / `<None Include>` order-dependence in client csproj [`src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj:1193-1199`] — works as written; revisit when the file layout changes.
status: done 2026-11-23
archived: 2026-11-24
resolution: MSBuild excludes Generation from SDK default items and explicitly includes the two non-packable project items. Evaluation verifies that generator code and resources stay out of the client build. See spec-five-deferred-sdk-generation-boundaries.md.

### DW-220: `ComputeCorpusHash` uses `GetRawText` for non-string types [`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:1779-1790`] — equivalence-only comparison so string-vs-string is acceptable.

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:1779-1790
reason: `ComputeCorpusHash` uses `GetRawText` for non-string types [`tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:1779-1790`] — equivalence-only comparison so string-vs-string is acceptable.
status: done 2026-11-23
archived: 2026-11-24
resolution: The corpus reader passes structured arrays and objects to the hasher. Golden cases verify nested property sorting, array order and preservation of date-shaped text. See spec-five-deferred-sdk-hash-conformance.md.

### DW-223: `ReadProperties` does not follow `allOf` / `$ref` composition

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generation/Program.cs:709-722
reason: `ReadProperties` does not follow `allOf` / `$ref` composition [`src/Hexalith.Folders.Client/Generation/Program.cs:709-722`] — no current spine schema requires it; revisit when composed schemas with idempotency fields arrive.
status: done 2026-11-23
archived: 2026-11-24
resolution: The generator resolves properties across local component references and allOf, checks nested paths, and rejects invalid compositions before NSwag replaces the client. See spec-five-deferred-sdk-field-resolution.md.

### DW-226: `repositoryRoot` symlink / casing handling [`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:50-73`]

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:50-73
reason: `repositoryRoot` symlink / casing handling [`src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs:50-73`] — filesystem-boundary concern; build-time and CI consume canonicalized paths today.
status: done 2026-11-23
archived: 2026-11-24
resolution: Verification reports the failing input by its fixed repository-relative path and exception type. Tests cover alternate absolute root spellings and missing files and directories. See spec-five-deferred-sdk-verification.md.

### DW-232: File encoding fallback (UTF-16/Latin-1/no-BOM) [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `ScanText` via `File.ReadAllText`] — overlaps prior BOM defer.

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates round 3 (2026-05-18)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs
reason: File encoding fallback (UTF-16/Latin-1/no-BOM) [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `ScanText` via `File.ReadAllText`] — overlaps prior BOM defer.
status: done 2026-10-28
archived: 2026-11-24
resolution: Read every gate input using bounded strict UTF-8 decoding with optional BOM; reject invalid bytes and embedded NUL without exposing file details. Verified by SafetyInvariantGateTests; see spec-five-deferred-safety-inputs.md.

### DW-237: Case-collision normalization across OS in `EnumerateSourceFiles`

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates round 3 (2026-05-18)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs
reason: Case-collision normalization across OS in `EnumerateSourceFiles` [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `EnumerateSourceFiles`] — cross-OS naming collision is rare in generated SDK and contract directories.
status: done 2026-11-22
archived: 2026-11-24
resolution: The safety scan detects case-insensitive collisions in file paths and parent directories across all scanned sources. Exact repeat paths remain valid. See spec-five-deferred-contract-gate-diagnostics.md.

### DW-241: `MissingChannelDiagnostics` uses a single canned `Remediation` string for all prerequisite-drift channels

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-18, Round 4)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs
reason: `MissingChannelDiagnostics` uses a single canned `Remediation` string for all prerequisite-drift channels [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `BuildMissingChannelDiagnostics`] — add a per-channel `remediation_hint` field in inventory; not gating.
status: done 2026-11-22
archived: 2026-11-24
resolution: Pending safety channels accept a bounded channel-specific remediation_hint. Missing hints retain the existing default and invalid hints produce bounded diagnostics. See spec-five-deferred-contract-gate-diagnostics.md.

### DW-242: `-SkipRestoreBuild` probes only the test assembly, not direct dependencies like `Hexalith.Folders.Contracts.dll`

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-18, Round 4)"), 2026-08-24
location: tests/tools/run-safety-invariant-gates.ps1
reason: `-SkipRestoreBuild` probes only the test assembly, not direct dependencies like `Hexalith.Folders.Contracts.dll` [`tests/tools/run-safety-invariant-gates.ps1`] — `dotnet test --no-build` raises a clear error on missing deps; double-guarding adds complexity.
status: done 2026-11-22
archived: 2026-11-24
resolution: The safety runner probes the test assembly, entry-point manifests, and two direct Folders project dependencies before launch. Missing prerequisites produce a prerequisite_drift report. See spec-five-deferred-contract-gate-diagnostics.md.

### DW-243: `AssertContainsText` emits `SAFETY-PREREQUISITE-DRIFT` for both "required marker absent" and "context-query missing" cases

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-18, Round 4)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs
reason: `AssertContainsText` emits `SAFETY-PREREQUISITE-DRIFT` for both "required marker absent" and "context-query missing" cases [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `AssertContainsText`] — vocabulary refinement (e.g., dedicated `SAFETY-REQUIRED-MARKER-ABSENT`); current message is non-leaking.
status: done 2026-11-22
archived: 2026-11-24
resolution: A missing marker emits SAFETY-REQUIRED-MARKER-ABSENT. Missing context-query operations emit bounded prerequisite drift. See spec-five-deferred-contract-gate-diagnostics.md.

### DW-244: `LoadYamlMapping` / `JsonDocument.Parse` calls lack bounded options (max depth, size cap) [multiple call sites in `tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs`]

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-18, Round 4)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs
reason: `LoadYamlMapping` / `JsonDocument.Parse` calls lack bounded options (max depth, size cap) [multiple call sites in `tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs`] — defense-in-depth against malformed/oversized fixtures; current fixtures are reviewer-curated.
status: done 2026-10-28
archived: 2026-11-24
resolution: Enforce 8 MiB inputs, depth 64, a 100,000-event YAML limit, and alias rejection before representation loading. Verified by SafetyInvariantGateTests; see spec-five-deferred-safety-inputs.md.

### DW-245: `BoundedDiagnosticException` does not validate `ruleId` against an allowed set nor assert `remediation` through `AssertMetadataOnly`

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-18, Round 4)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs
reason: `BoundedDiagnosticException` does not validate `ruleId` against an allowed set nor assert `remediation` through `AssertMetadataOnly` [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `BoundedDiagnosticException`] — tighten if a third caller is added with non-constant inputs.
status: done 2026-10-28
archived: 2026-11-24
resolution: Validate approved rule IDs, bounded channel/remediation fields, and metadata-only content; use fixed safe fallback diagnostics. Verified by SafetyInvariantGateTests; see spec-five-deferred-safety-inputs.md.

### DW-247: `SerializeYaml` constructs `StringWriter` without `CultureInfo.InvariantCulture`

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates (2026-05-18, Round 4)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs
reason: `SerializeYaml` constructs `StringWriter` without `CultureInfo.InvariantCulture` [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `SerializeYaml`] — YamlDotNet writes strings literally for the fields the gate scans; revisit if numeric YAML enters the corpus.
status: done 2026-10-28
archived: 2026-11-24
resolution: Safety YAML serialization explicitly uses CultureInfo.InvariantCulture. French, Arabic and Turkish culture regressions pin stable output and numeric/tagged scalar round trips. See spec-five-deferred-yaml-governance.md.

### DW-248: `LoadOpenApiOperationIds` crashes on `$ref`-only method operations and on a method-mapping missing `operationId`

origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18, Round 2)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs
reason: `LoadOpenApiOperationIds` crashes on `$ref`-only method operations and on a method-mapping missing `operationId` [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs` `LoadOpenApiOperationIds`] — current OpenAPI spec has no `$ref` operations and every operation carries an `operationId`; overlaps Round 2 prerequisite-drift work (Decision #5).
status: done 2026-10-28
archived: 2026-11-24
resolution: OpenAPI path and operation shapes are validated explicitly, including YAML nulls and unsupported references; malformed inputs fail with bounded prerequisite-drift diagnostics. See spec-five-deferred-governance-inputs.md.

### DW-249: `ParseRequiredBoolean` rejects YAML 1.1 numeric booleans

origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18, Round 2)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs
reason: `ParseRequiredBoolean` rejects YAML 1.1 numeric booleans (`1` / `0`) [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs` `ParseRequiredBoolean`] — corpus fixtures only use lowercase literals; tighten when an authored fixture introduces numeric truth values.
status: done 2026-11-22
archived: 2026-11-24
resolution: The pattern manifest requires a YAML 1.2 core boolean. Numeric `1` and `0` are integers, so the parser rejects them with `boolean-invalid` and omits the source value. Regressions cover boolean spellings, tags, and rejected types. See spec-five-deferred-governance-prerequisites.md.

### DW-250: `Write-GovernanceReport` lacks `try/catch` around the JSON write

origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18, Round 2)"), 2026-08-24
location: tests/tools/run-governance-completeness-gates.ps1
reason: `Write-GovernanceReport` lacks `try/catch` around the JSON write — a partial write leaves `latest.json` stale while the shell exit code still reflects the original failure [`tests/tools/run-governance-completeness-gates.ps1` `Write-GovernanceReport`] — rare race; harden when a CI consumer reports stale-report incidents.
status: done 2026-10-28
archived: 2026-11-24
resolution: Reports are staged and atomically replaced; publication failures return exit 1 with bounded diagnostics, remove stale reports when possible and clean staged files. Real runner tests cover success, test failure, initial/final/failed writes, replacement and directory creation failures. See spec-five-deferred-governance-inputs.md.

### DW-251: `ReadRootTargetFramework` regex matches the first uncommented `<TargetFramework>` and does not strip XML comments or handle conditioned elements

origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18, Round 2)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs
reason: `ReadRootTargetFramework` regex matches the first uncommented `<TargetFramework>` and does not strip XML comments or handle conditioned elements [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs` `ReadRootTargetFramework`] — current `Directory.Build.props` is clean; revisit when conditional TFM authoring lands.
status: done 2026-10-28
archived: 2026-11-24
resolution: Root target framework is parsed as XML from exactly one unconditional literal declaration; comments and conditional definitions are ignored, with bounded drift for missing, malformed or ambiguous declarations. See spec-five-deferred-governance-inputs.md.

### DW-252: `IsGeneratedOrBuildOutput` path-segment check is case-sensitive

origin: migrated from legacy ledger ("Deferred from: code review of 1-16-wire-exit-criteria-and-parity-completeness-gates (2026-05-18, Round 2)"), 2026-08-24
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs
reason: `IsGeneratedOrBuildOutput` path-segment check is case-sensitive (`/Generated/`, `/bin/`, `/obj/`, `/quarantine/`) [`tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs` `IsGeneratedOrBuildOutput`] — switch to `OrdinalIgnoreCase` if a generator with non-standard casing is introduced.
status: done 2026-10-28
archived: 2026-11-24
resolution: Generated, bin, obj and quarantine directory segments match case-insensitively with POSIX or Windows separators, including leading relative segments; similar source names remain scanned. See spec-five-deferred-governance-inputs.md.

### DW-261: Future-dated evidence has no inline test row in `OrganizationAclTenantEvidenceGateTests.RejectedTenantEvidenceShouldPreventAllStreamSideEffects`

origin: migrated from legacy ledger ("Deferred from: code review of 2-2-implement-organization-aggregate-acl-baseline (2026-05-18)"), 2026-08-24
location: tests/Hexalith.Folders.Tests/Aggregates/Organization/OrganizationAclTenantEvidenceGateTests.cs:11-37
reason: Future-dated evidence has no inline test row in `OrganizationAclTenantEvidenceGateTests.RejectedTenantEvidenceShouldPreventAllStreamSideEffects` [`tests/Hexalith.Folders.Tests/Aggregates/Organization/OrganizationAclTenantEvidenceGateTests.cs:11-37`] — covered transitively because Story 2.1's authorizer routes future timestamps through `TenantAccessOutcome.MalformedEvidence`, which is in the theory. Adding a direct integration row pinned to a future `LastEventTimestamp` would belt-and-brace this assumption.
status: done 2026-11-23
archived: 2026-11-24
resolution: The ACL gate receives a real future-dated tenant authorization result and rejects it before any idempotency, stream or append operation. See spec-five-deferred-authorization-evidence.md.

### DW-264: `EventStoreClaimTransformEvidence.Allowed` exposes its internal `HashSet<string>` via `IReadOnlySet<string>`

origin: migrated from legacy ledger ("Deferred from: code review of story-2.6 (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Authorization/EventStoreClaimTransformEvidence.cs:~17-23
reason: `EventStoreClaimTransformEvidence.Allowed` exposes its internal `HashSet<string>` via `IReadOnlySet<string>` (`src/Hexalith.Folders/Authorization/EventStoreClaimTransformEvidence.cs:~17-23`) — not exploitable from current call sites; revisit if the evidence is shared across threads or returned to untrusted callers.
status: done 2026-11-23
archived: 2026-11-24
resolution: Allowed evidence snapshots normalized permission tokens in an ordinal frozen set. Direct construction and record copies also snapshot assigned sets. Tests exercise source mutation and mutation through a set interface. See spec-five-deferred-authorization-evidence.md.

### DW-265: Authorization unit tests pin to a single UTC instant

origin: migrated from legacy ledger ("Deferred from: code review of story-2.6 (2026-05-19)"), 2026-08-24
location: tests/Hexalith.Folders.Tests/Authorization/LayeredFolderAuthorizationServiceTests.cs:~11
reason: Authorization unit tests pin to a single UTC instant — no DST/timezone-offset or `>` vs `>=` boundary coverage on `ObservedAt > clock.UtcNow` (`tests/Hexalith.Folders.Tests/Authorization/LayeredFolderAuthorizationServiceTests.cs:~11`) — fixed-clock pattern is consistent with sibling modules.
status: done 2026-11-23
archived: 2026-11-24
resolution: The permission evidence provider is tested one tick before, at and one tick after a fixed UTC clock, with explicit offsets across the repeated autumn hour. See spec-five-deferred-authorization-evidence.md.

### DW-273: W3: `FolderAccessTenantGate.HasCompetingClientTenant` does not guard whitespace-only keys in `ClientControlledTenantIds`

origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
location: FolderAccessTenantGate.HasCompetingClientTenant
reason: W3: `FolderAccessTenantGate.HasCompetingClientTenant` does not guard whitespace-only keys in `ClientControlledTenantIds` — a whitespace key bypasses the mismatch check entirely while the archive gate explicitly rejects whitespace keys. Pre-existing; not introduced by this change.
status: done 2026-11-23
archived: 2026-11-24
resolution: The tenant gate and layered mutation service reject empty or whitespace-only tenant-source keys before reading protected folder data. Tests cover both valid and invalid source names with matching or absent values. See spec-five-deferred-authorization-evidence.md.

### DW-305: ArchiveFolderProcessWiringTests is not selected by a blocking CI lane.
origin: spec-deferred 22f7160f19de
location: tests/tools/run-contract-parity-ci-gates.ps1
source_spec: `spec-archive-process-integration.md`
severity: medium
reason: The integration class was already excluded before this bundle: the blocking parity script selects GoldenLifecycleParityTests, CrossAdapterBehavioralParityTests, and MixedSurfaceHandoffTests, while the baseline allow-list omits the IntegrationTests project. The four new archive-process rows therefore run locally but inherit the pre-existing CI selection gap.
status: done 2026-11-23
archived: 2026-11-24
resolution: The blocking baseline gate runs the full integration assembly, including ArchiveFolderProcessWiringTests. See spec-five-deferred-archive-integration-checks.md.

### DW-306: The shared gateway double's new `/process` result-payload propagation is asserted by no gate-selected test.
origin: spec-deferred 2143e3ee7943
location: tests/Hexalith.Folders.IntegrationTests/MixedSurfaceHandoff/MixedSurfaceHandoffTests.cs
source_spec: `spec-archive-process-integration.md`
severity: medium
reason: `InProcessRejectionPropagatingGatewayClient` now forwards `ResultPayload`, which is the sole input to the REST `idempotentReplay` field. The only assertion on it lives in `ArchiveRequestShouldReturnIdempotentReplayWhenSameKeyEquivalentPayloadIsResubmitted`, in the class no blocking lane selects. `MixedSurfaceHandoffTests` is gate-selected and drives the same double through a four-surface replay, but asserts 202 / no conflict / no second append without ever reading `idempotentReplay`. Reverting the propagation would leave every gate green while every replay silently reported `idempotentReplay: false`. Closing this means adding an assertion to `MixedSurfaceHandoffTests`, which is outside this intent's "add four archive tests" approach.
status: done 2026-11-23
archived: 2026-11-24
resolution: The mixed-surface replay checks the REST first-write marker and the SDK replay marker. See spec-five-deferred-archive-integration-checks.md.

### DW-307: Only the `Denied` archive-policy outcome has an integration row; the retryable outcomes have none at the `/process` boundary.
origin: spec-deferred 3563da68a6d4
location: tests/Hexalith.Folders.IntegrationTests/ArchiveFolderProcessWiringTests.cs
source_spec: `spec-archive-process-integration.md`
severity: medium
reason: `FolderArchivePolicyOutcome` also carries `ScopeMismatch`, `Unavailable`, `Malformed`, and `Stale`, and `EvaluatePolicy` additionally returns `PolicyEvidenceMalformed` when an *Allowed* evidence's tenant/organization/folder do not match the command or its `PolicyVersion` is blank -- the load-bearing anti-forgery check. Those codes are asserted only in `tests/Hexalith.Folders.Tests/Aggregates/Folder/FolderArchiveAuthorizationGateTests.cs`, never across REST -> gateway -> `/process`. `Unavailable`/`Stale` map to a retryable 503, a materially different caller contract than the non-retryable 403 this bundle pins, so a regression that collapsed one into the other would keep every row green. Adding those rows is outside this intent's four-scenario matrix.
status: done 2026-11-23
archived: 2026-11-24
resolution: The archive integration matrix verifies the wire rejection, safe REST status and code, retryability, and absence of appends. See spec-five-deferred-archive-integration-checks.md.

### DW-308: `HasScopedMetadataProperty` rejects any property name containing `policy`, which production's own richer safe-denial body carries.
origin: spec-deferred 2aadb3b7b785
location: tests/Hexalith.Folders.IntegrationTests/ArchiveFolderProcessWiringTests.cs
source_spec: `spec-archive-process-integration.md`
severity: medium
reason: `FolderAuthorizationDenialMapper.ToHttpResult` emits `details.policyClass` (alongside `reasonCategory`, `layer`, `freshnessClass`, `timingBucket`) on every layered-authorization denial. The helper passes today only because the gateway double flattens the `/process` 403 into an `EventStoreGatewayException`, so the caller sees `ToArchiveGatewayProblem`'s leaner `SafeProblem` body instead. Any future change that propagates the richer -- and still metadata-only -- denial body to the caller would red these rows on a body that discloses nothing. Closing this means matching exact field names, or exempting the known-safe classifier fields, rather than substring-matching property names.
status: done 2026-11-23
archived: 2026-11-24
resolution: The metadata scan permits the exact archive mutation classifier under details.policyClass and rejects misplaced or malformed classifiers. See spec-five-deferred-archive-integration-checks.md.

### DW-310: The pre-existing Int32 EventsAppended test affordance can wrap after more than Int32.MaxValue appended events.
origin: spec-deferred eacd388efd79
location: src/Hexalith.Folders/Aggregates/Folder/InMemoryFolderRepository.cs:152
source_spec: `spec-inmemory-repository-lock-cleanup.md`
severity: low
reason: Before this change the int auto-property used unchecked +=, and the refactor preserves that behavior in the gate-protected backing field. This is not caused by the synchronization cleanup and is not observable through IFolderRepository, but an extreme-lifetime test repository could report a negative diagnostic count.
status: done 2026-11-23
archived: 2026-11-24
resolution: The folder diagnostic uses a 64-bit count. A real append across the Int32 boundary and a subsequent reset are covered. See spec-five-deferred-in-memory-appends.md.

### DW-311: A single per-folder `_lastObservedAt` watermark is shared by all six read-model snapshot writers, so one projection's newer timestamp can advance another projection's reported freshness.
origin: spec-deferred 94fcd8bf7ae7
location: src/Hexalith.Folders/Aggregates/Folder/InMemoryFolderRepository.cs:255
source_spec: `spec-inmemory-repository-lock-cleanup.md`
severity: medium
reason: Every `Save*Snapshot` clamps against the same `LifecycleKey(managedTenantId, folderId)` entry while sourcing a different candidate time (`state.ArchivedAt`, `policy.ConfiguredAt`, `state.WorkspaceLifecycleUpdatedAt`, or the append's `observedAt`). The clamp is a max, so whichever writer runs with the newest candidate pins `ObservedAt` for every other projection of the same folder. This predates the change -- the same key and the same max semantics were previously expressed through `ConcurrentDictionary.AddOrUpdate` -- and this story only relocated the operation under the gate. It is invisible in the current suite because the new coverage constructs the repository with no read models and `BranchRefPolicyReadModelTests` registers only the branch-policy read model; registering a second read model would surface the interference.
status: done 2026-11-23
archived: 2026-11-24
resolution: All six snapshot writers clamp observation time by tenant, folder and projection. A lifecycle and branch-policy test checks independent watermarks through a clock rollback. See spec-five-deferred-in-memory-appends.md.

### DW-312: The sibling `InMemoryOrganizationProviderBindingRepository` still mixes `ConcurrentDictionary` with `lock (_gate)` and publishes state before its idempotency ledger entry where readers can observe the
origin: spec-deferred 49c81b636fb6
location: src/Hexalith.Folders/Aggregates/Organization/InMemoryOrganizationProviderBindingRepository.cs:61
source_spec: `spec-inmemory-repository-lock-cleanup.md`
severity: medium
reason: Its file comment states it "mirrors the folder repository policy", yet `Load` (line 25) and `TryGetIdempotencyFingerprint` (line 69) never take `_gate`, while `AppendIfFingerprintAbsent` writes `_states[...]` at line 61 and `_idempotencyFingerprints[ledgerKey]` at line 62. A concurrent reader can therefore see appended organization state whose fingerprint is not yet visible, and a caller retrying the same idempotent command would treat it as new work. The only tests touching the type run single-threaded, so nothing observes the window. This story's intent scopes sibling `ConcurrentDictionary` users out ("Never: modify submodules or unrelated `ConcurrentDictionary` users"), so it is recorded here rather than fixed.
status: done 2026-11-23
archived: 2026-11-24
resolution: State, fingerprint and count readers share the organization append lock. Coordinated readers, equivalent retries and conflicting retries exercise publication. See spec-five-deferred-in-memory-appends.md.

### DW-313: The sibling `InMemoryOrganizationProviderBindingRepository` file comment claims it "mirrors the folder repository policy", a claim this change made false.
origin: spec-deferred c9d27f6533b9
location: src/Hexalith.Folders/Aggregates/Organization/InMemoryOrganizationProviderBindingRepository.cs:6
source_spec: `spec-inmemory-repository-lock-cleanup.md`
severity: low
reason: Lines 6-7 of that file describe it as mirroring the folder repository's synchronization policy. After this story, `InMemoryFolderRepository` owns all mutable state under one gate with plain `Dictionary` stores, while the sibling still mixes `ConcurrentDictionary` with `lock (_gate)`, leaves `Load` and `TryGetIdempotencyFingerprint` un-gated, keeps `EventsAppended` as an un-gated auto-property, and calls its own public `Load` from inside the gate. The comment now points a reader at a policy the file does not implement. It cannot be corrected here: this story's intent scopes that file out ("Never: modify submodules or unrelated `ConcurrentDictionary` users"), which covers a comment edit in it as much as a code edit. Distinct from the synchronization gap already recorded for the same file: that entry is about the publication window, this one is about the documentation now misdescribing the type.
status: done 2026-11-23
archived: 2026-11-24
resolution: The organization repository now documents its synchronization boundary, the atomic state it publishes, and the guarantee for individual reads. See spec-five-deferred-in-memory-appends.md.

### DW-314: FolderCommandRejected.Create accepts noncanonical numeric and whitespace-padded FolderResultCode strings because its whitelist uses permissive Enum.TryParse semantics.
origin: spec-deferred ad076c3a4bd1
location: src/Hexalith.Folders.Server/FolderCommandRejected.cs:97
source_spec: `spec-archive-gateway-canonical-mapping.md`
severity: medium
reason: The production factory calls Enum.TryParse<FolderResultCode>(code, out _) without an exact ordinal round-trip or Enum.IsDefined check, despite its strict-whitelist comment. The parity gateway now defends its own wire boundary, but changing the production event factory is outside DW-15.
status: done 2026-10-23
archived: 2026-11-24
resolution: spec-five-deferred-rejection-metadata.md — FolderCommandRejected.Create now requires a defined enum value and an exact ordinal name round-trip. FolderRejectionEventTests rejects numeric, padded, case-mismatched and composite spellings and preserves every declared name; invalid-code exceptions contain no caller value.

### DW-315: Rejection conversion assumes DomainServiceWireResult contains exactly one event and throws when a rejected result contains zero or multiple events.
origin: spec-deferred 3d92cf7432ed
location: tests/shared/Parity/InProcessRejectionPropagatingGatewayClient.cs:134
source_spec: `spec-archive-gateway-canonical-mapping.md`
severity: medium
reason: ToGatewayException still selects result.Events.Single(), while the wire result contract represents Events as a collection. Defining multi-event rejection semantics is broader than replacing the duplicated canonical mapping requested by DW-15.
status: done 2026-10-23
archived: 2026-11-24
resolution: spec-five-deferred-rejection-metadata.md — The shared parity gateway validates rejection event count explicitly. Zero and multiple events use canonical MalformedEvidence (400 validation_error); HTTP integration tests prove bounded messages, correlation preservation and observed wire counts for 0/2/3 events, alongside existing single-event mappings.
decision: 2026-09-02 Fail closed — Validate exactly one rejection event and convert zero or multiple events into a bounded MalformedEvidence gateway failure, with focused tests.

### DW-316: The Hexalith.Folders.IntegrationTests project has no unfiltered CI lane, so most of its classes -- including this story's gateway-boundary suite and the pre-existing ArchiveFolderProcessWiringTests --
origin: spec-deferred 0135b9f76686
location: tests/tools/run-contract-parity-ci-gates.ps1:71-94
source_spec: `spec-archive-gateway-canonical-mapping.md`
severity: medium
reason: tests/tools/run-contract-parity-ci-gates.ps1 reaches this project only through two `--filter` expressions naming GoldenLifecycleParityTests, CrossAdapterBehavioralParityTests, and MixedSurfaceHandoffTests; run-baseline-ci-gates.ps1 enumerates nine test projects and does not list this one. Reverting the canonical mapping fails 33 assertions locally while every CI lane stays green. Registering classes changes a CI contract that ContractParityCiWorkflowConformanceTests pins, which is broader than DW-15.
status: done 2026-11-23
archived: 2026-11-24
resolution: The blocking baseline gate runs the unfiltered integration assembly, including the archive process and canonical gateway mapping suites. See spec-five-deferred-archive-integration-checks.md.

### DW-321: Corpus loading (`RepositoryRoot()` + parse of `tests/fixtures/audit-leakage-corpus.json`) is copy-pasted across at least nine test classes instead of one shared labelled reader.
origin: spec-deferred a56b1f5a32a1
location: tests/ (nine call sites); candidate home: src/Hexalith.Folders.Testing or tests/shared
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: medium
reason: The same discovery-and-parse block appears in FolderArchiveMetadataLeakageTests, FolderWorkspaceFileMutationAggregateTests, FolderWorkspaceCommitAggregateTests, WorkspaceLifecycleProjectionDeterminismTests, FolderAuditObservationTests, AuditEndpointsTests, AuditEndpointsSentinelTests, WorkspaceStatusEndpointTests and MemoriesFolderSearchSourceTests. Each copy is free to drift in labelling and in blank-value filtering, so "every sentinel is covered" cannot be checked centrally. Pre-existing; this story adds another consumer.
status: done 2026-11-23
archived: 2026-11-24
resolution: The core, server, integration, and contract checks load labelled samples through the shared test fixture reader. The safety gate passes its strictly parsed corpus into the same sample reader. See spec-five-deferred-audit-corpus-checks.md.

### DW-323: The per-sample `forbidden_output_surfaces` scoping in the corpus is ignored; every sentinel is asserted against every surface, encoding a stricter contract than the fixture's own policy.
origin: spec-deferred 7c040f72a129
location: tests/Hexalith.Folders.Tests/Aggregates/Folder/FolderArchiveMetadataLeakageTests.cs
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: low
reason: `correlation-metadata` deliberately omits `events`/`projections` from its forbidden list (with the note that production policies decide where correlation may remain visible), and `safe-provenance-operation-id` forbids only `provider-diagnostics`. The tests also ignore `participates_in` and `classification`. The suite passes only because the archive surfaces are built from safe defaults. Pre-existing.
status: done 2026-11-23
archived: 2026-11-24
resolution: The accepted archive scan uses the corpus channel names and each sample's declared surfaces and positive participation. Controls verify correlation and safe-provenance scoping. See spec-five-deferred-audit-corpus-checks.md.

### DW-324: `AcceptedArchiveEventShouldCarryOnlyMetadataEvidence` hand-joins 8 of the 10 `FolderArchived` members, so a newly added property escapes that assertion silently.
origin: spec-deferred dde60fc80c0f
location: tests/Hexalith.Folders.Tests/Aggregates/Folder/FolderArchiveMetadataLeakageTests.cs
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: low
reason: The [Fact] builds its subject with an explicit '|'-join that omits `IdempotencyFingerprint` and `OccurredAt`, unlike the corpus theories which serialize the whole record. Pre-existing and untouched by this story.
status: done 2026-10-23
archived: 2026-11-24
resolution: spec-five-deferred-rejection-metadata.md — AcceptedArchiveEventShouldCarryOnlyMetadataEvidence now scans the complete JSON-serialized FolderArchived event, including fingerprint, timestamp and future properties. Boolean-only assertions report a fixed rule without rendering event values.

### DW-325: A trailing bare LF defeats every canonical-identifier gate in the repository, because .NET's `$` matches before a final newline unless `RegexOptions.Multiline` is set.
origin: spec-deferred 97e78371a3e9
location: src/Hexalith.Folders.Server/FolderCommandRejected.cs:30 and src/Hexalith.Folders/Aggregates/Folder/FolderCommandValidator.cs:952
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: high
reason: Verified: `^[a-z0-9._-]+$` accepts "safe-identifier\n" (it rejects "safe-identifier\r\n" and "safe\nidentifier"). So `FolderCommandRejected.CanonicalIdentifierOrNull("safe-identifier\n")` returns the value with the newline intact, and `FolderCommandValidator.IsSafeEvidenceIdentifier` / `FolderStreamName.IsValidSegment` accept a trailing newline too. That is a live log-injection vector on exactly the surfaces these canonical gates exist to protect. Pre-existing and out of scope here: the Intent's Block-If forbids changing production canonicalization. Fix shape: anchor with `\A...\z` instead of `^...$`.
status: done 2026-10-23
archived: 2026-11-24
resolution: spec-five-deferred-rejection-metadata.md — All 51 whole-value regex gates across 24 Folders domain, Server and Client files use absolute start/end anchors. Prefix/search patterns, charsets, bounds and explicit trimming policies are preserved. Behavioral regressions cover LF/CRLF on stream identities, evidence, archive commands, path policy, indexing keys, server identifiers, process envelopes, gateway correlations and client request/wire values.

### DW-326: Sibling corpus sweeps still assert leakage with value-printing `ShouldNotContain`, the exact idiom these two files ban, and they are the sites that drive sentinels through production.
origin: spec-deferred 3be07b46afe5
location: tests/Hexalith.Folders.Server.Tests/MemoriesFolderSearchSourceTests.cs:84
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: medium
reason: `MemoriesFolderSearchSourceTests.ShouldDropEveryLeakageCorpusSnippetFromResults:84` and `WorkspaceStatusEndpointTests:271` use bare `ShouldNotContain(sentinel)`, which renders both the sentinel and the actual payload into the assertion-messages channel that audit-leakage-corpus.json declares forbidden. They also use a raw substring scan, so a future corpus sample containing any character `JavaScriptEncoder.Default` escapes would serialize as `\uXXXX` and read as clean. Today's corpus is entirely plain ASCII, so the gap is latent rather than live. `AuditEndpointsSentinelTests:76` already truncates for this reason; the repo is inconsistent.
status: done 2026-11-23
archived: 2026-11-24
resolution: The Memories and workspace endpoint sweeps use sample IDs and boolean assertions. Each response body is scanned independently so JSON escaping is decoded. See spec-five-deferred-audit-corpus-checks.md.

### DW-327: Two semantically incompatible leakage detectors now exist in the repository, and nothing pins which one is authoritative.
origin: spec-deferred 45155f26ae3f
location: tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: medium
reason: `tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` scans `OrdinalIgnoreCase` with a token-boundary rule, driven by each sample's declared `forbidden_output_surfaces` plus safety-channel-inventory.json. The detector added by this story is `Ordinal` with no token boundary but adds a JSON-decoded walk -- weaker against case mutation, stronger against `\uXXXX` escaping. Neither subsumes the other and no test records the divergence.
status: done 2026-11-23
archived: 2026-11-24
resolution: A single matcher checks case-insensitive text and decoded JSON. Repository artifacts retain token-boundary matching and runtime payloads detect embedded values. Tests exercise both modes. See spec-five-deferred-audit-corpus-checks.md.

### DW-331: Two of the three rejection events emitted by `/process` have zero test coverage anywhere, and the argument mapping that feeds all three is untested.
origin: spec-deferred 13fa8eedbbe5
location: src/Hexalith.Folders.Server/FolderDomainProcessor.cs:1292-1330
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: medium
reason: `grep -rn "DuplicateWorkspaceLockRejected\|WorkspaceTransitionInvalidRejected" tests/` returns nothing, as does `grep -rn "IRejectionEvent" tests/`. Both records re-invoke `FolderCommandRejected.CanonicalIdentifierOrNull` / `NormalizeCommandTypeForRejection` inline (src/Hexalith.Folders.Server/DuplicateWorkspaceLockRejected.cs:22-46 and WorkspaceTransitionInvalidRejected.cs:22-46) and are emitted from FolderDomainProcessor.CreateRejectionEvent:1301,1325. Separately, that method sources its arguments from `result?.ActorPrincipalId`, `envelope.CorrelationId`, `envelope.MessageId` and `TryReadCanonicalExtension(...)`, none of which any test drives -- so a regression that echoed an envelope-supplied raw actor instead of the aggregate-nulled one leaves every new row green. Pre-existing; this story's rows call the factory directly, as the Intent's matrix specifies.
status: done 2026-10-23
archived: 2026-11-24
resolution: spec-five-deferred-rejection-metadata.md — New FolderRejectionEventTests cover canonical and unsafe evidence, fixed codes and null command types for both specialized factories. FolderDomainProcessorRejectionTests drives public processing for duplicate locks, invalid lock/release transitions, unowned/expired release, aggregate-sanitized actors and envelope fallback, requiring one correct rejection and unchanged repository state. Existing replay/classification tests predated this resolution; the historical zero-coverage wording is retained above.

### DW-332: The leakage detector and its fixture readers are now duplicated verbatim across the story's two test files, so a hardening applied to one copy silently does not apply to the other.
origin: spec-deferred bf02dc3614f3
location: tests/Hexalith.Folders.Server.Tests/FolderCommandRejectedLeakageTests.cs and tests/Hexalith.Folders.Tests/Aggregates/Folder/FolderArchiveMetadataLeakageTests.cs
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: medium
reason: `ContainsSentinel`, `JsonElementContainsSentinel`, `EscapeEveryCharacter`, `RequireWellFormedJson`, `SentinelById`, both fixture loaders, `RepositoryRoot` and both records (~150 lines) exist twice, as do three detector self-tests. Introduced by this story rather than pre-existing, but not fixable within it: the spec pins `Hexalith.Folders.Tests.csproj` to baseline, so the sanctioned `tests/shared` + `<Compile Include>` route is closed, and the alternative -- a shared helper in `src/Hexalith.Folders.Testing` -- is a public API addition to a packable library. Belongs with the nine-call-site corpus-reader consolidation already on the ledger.
status: done 2026-11-23
archived: 2026-11-24
resolution: Archive and rejection coverage share the reader and matcher. The safety gate runs the raw and escaped negative controls once for both consumers. See spec-five-deferred-audit-corpus-checks.md.

### DW-340: Four local lifecycle-area query fixtures still synthesize allowed claim evidence from nullable authority values.
origin: spec-deferred f11951ef4e1b
location: tests/Hexalith.Folders.Tests/Queries/Folders
source_spec: `spec-lifecycle-test-hygiene.md`
severity: medium
reason: This predates the bundle and is outside DW-54's named FolderLifecycleStatusTestSupport surface. TaskStatusQueryHandlerTests.cs, WorkspaceCleanupStatusQueryHandlerTests.cs, WorkspaceLockStatusProjectionTests.cs, and WorkspaceStatusQueryHandlerTests.cs each pass nullable tenant/principal values to EventStoreClaimTransformEvidence.Allowed.
status: done 2026-11-23
archived: 2026-11-24
resolution: Task status, workspace status, lock status and cleanup status fixtures validate default tenant and principal authority through the shared query helper and retain explicit claim overrides. See spec-five-deferred-authorization-evidence.md.

### DW-341: Project-level dotnet test is incompatible with the pinned Microsoft.Testing.Platform invocation on .NET 10.
origin: spec-deferred a2da41ed4f8d
location: tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj and tests/Hexalith.Folders.Server.Tests/Hexalith.Folders.Server.Tests.csproj
source_spec: `spec-lifecycle-test-hygiene.md`
severity: medium
reason: Both focused project commands fail before test execution because Microsoft.Testing.Platform 2.3.3 rejects the VSTest target under the .NET 10 SDK; direct xUnit v3 assembly execution remains green for the in-scope lanes.
status: done 2026-11-23
archived: 2026-11-24
resolution: The .NET 11 test runner and test guides use Microsoft.Testing.Platform project invocations, including per-project coverage and native xUnit class selection. The core and server projects reached test execution through `dotnet test --project`. See spec-five-deferred-test-harness.md.

### DW-9: (Round-3 echo) `IDomainProcessor.ProcessAsync` lacks `CancellationToken`, so `FolderDomainProcessor` passes `CancellationToken.None` into evidence providers

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 4 (2026-05-20)"), 2026-08-24
location: IDomainProcessor.ProcessAsync
reason: **(Round-3 echo)** `IDomainProcessor.ProcessAsync` lacks `CancellationToken`, so `FolderDomainProcessor` passes `CancellationToken.None` into evidence providers. ADR 0001 explicitly accepts this tradeoff. Deferred — the round-4 catch-block patch (`when (ex is not OperationCanceledException)`) is the right scope-level mitigation; revisit when the EventStore framework's `IDomainProcessor` contract gains a CT.
status: done 2026-11-24
archived: 2026-11-30
resolution: Both processor entry points expose the EventStore async capability. The archive evidence and final authorization checks observe the request token. ArchiveFolderProcessWiringTests verifies cancellation, cleanup, and same-key retry.

### DW-28: `FolderArchived.IdempotencyFingerprint` non-empty invariant undocumented at event level

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
location: FolderArchived.IdempotencyFingerprint
reason: `FolderArchived.IdempotencyFingerprint` non-empty invariant undocumented at event level — not currently reachable from `FolderAggregate.Handle`. Deferred — promote to an event-level invariant if a non-aggregate writer appears.
status: done 2026-11-24
archived: 2026-11-30
resolution: Documented the archive event invariant and rejected blank decision overrides before event creation. Added rejection and replay coverage.

### DW-34: No `CancellationToken` propagation through `FolderArchiveTenantGate.Handle` or `IFolderRepository` methods. Deferred — moot until the gate is wired; add async port at the same time.

origin: migrated from legacy ledger ("Deferred from: code review of 2-8-archive-folders-with-audit-preservation round 2 (2026-05-20)"), 2026-08-24
location: FolderArchiveTenantGate.Handle
reason: No `CancellationToken` propagation through `FolderArchiveTenantGate.Handle` or `IFolderRepository` methods. Deferred — moot until the gate is wired; add async port at the same time.
status: done 2026-11-24
archived: 2026-11-30
resolution: The processor forwards request cancellation through the archive gate and repository. Cancellation before publication leaves state and replay evidence unchanged.

### DW-42: Singleton lifetime for query handler and read model risks captive dependency if any collaborator becomes scoped

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:42-43
reason: Singleton lifetime for query handler and read model risks captive dependency if any collaborator becomes scoped [`src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:42-43`] — deferred, all current dependencies are singletons; revisit when scoped seams are introduced.
status: done 2026-11-24
archived: 2026-11-30
resolution: The lifecycle query handler resolves per request and accepts a scoped reader. Shared built-in readers retain their existing lifetime.

### DW-45: `Save` is not on `IFolderLifecycleStatusReadModel` interface

origin: migrated from legacy ledger ("Deferred from: code review of 2-7-inspect-folder-lifecycle-and-binding-status (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Queries/Folders/InMemoryFolderLifecycleStatusReadModel.cs:9
reason: `Save` is not on `IFolderLifecycleStatusReadModel` interface — test-only seam [`src/Hexalith.Folders/Queries/Folders/InMemoryFolderLifecycleStatusReadModel.cs:9`] — deferred, intentional pattern; promote to `IFolderLifecycleStatusSeed` when a second backing store appears.
status: done 2026-11-24
archived: 2026-11-30
resolution: In-memory replay publishes through IFolderLifecycleStatusSeed. The EventStore lifecycle reader remains read-only. The tenant-scoped projection and production composition tests cover both paths.

### DW-62: Idempotency key collision risk when new significant fields are added to `FolderAccessOperation`

origin: migrated from legacy ledger ("Deferred from: code review of 2-4-grant-and-revoke-folder-access (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Aggregates/Folder/FolderCommandValidator.cs:874-907
reason: Idempotency key collision risk when new significant fields are added to `FolderAccessOperation` [`src/Hexalith.Folders/Aggregates/Folder/FolderCommandValidator.cs:874-907`] — deferred, theoretical; current fingerprint covers all existing fields. Revisit when extending `FolderAccessOperation`.
status: done 2026-11-24
archived: 2026-11-30
resolution: A field inventory test requires a replay decision when the access operation changes, and verifies that principal kind, principal ID, and action affect the fingerprint.

### DW-63: Rename test `AlreadyGrantedAccessShouldReturnAlreadyAppliedWithoutDuplicateEvent` to reflect its `HasFolderAccess` short-circuit (not idempotency-fingerprint) coverage

origin: migrated from legacy ledger ("Deferred from: code review of 2-4-grant-and-revoke-folder-access (2026-05-19)"), 2026-08-24
location: tests/Hexalith.Folders.Tests/Aggregates/Folder/FolderAccessCommandValidationTests.cs:~1508
reason: Rename test `AlreadyGrantedAccessShouldReturnAlreadyAppliedWithoutDuplicateEvent` to reflect its `HasFolderAccess` short-circuit (not idempotency-fingerprint) coverage [`tests/Hexalith.Folders.Tests/Aggregates/Folder/FolderAccessCommandValidationTests.cs:~1508`] — deferred, cosmetic; test asserts the right outcome via the right code path, only the name is misleading.
status: done 2026-11-24
archived: 2026-11-30
resolution: Renamed the test to identify the existing grant under a different idempotency key. It asserts the keys differ, the result is AlreadyApplied, and no event is emitted.

### DW-65: `IdempotentReplay` outcome is returned via `FolderResult.Rejected(...)` even though it is a successful equivalence; `FolderResult` has no `IsAccepted` helper

origin: migrated from legacy ledger ("Deferred from: code review of 2-3-create-folders-within-a-tenant (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Aggregates/Folder/FolderResult.cs
reason: `IdempotentReplay` outcome is returned via `FolderResult.Rejected(...)` even though it is a successful equivalence; `FolderResult` has no `IsAccepted` helper [`src/Hexalith.Folders/Aggregates/Folder/FolderResult.cs`] — deferred, behavior is correct, cosmetic API clarity only; revisit when CLI/MCP/SDK adapters need to dispatch on accepted-vs-rejected.
status: done 2026-11-24
archived: 2026-11-30
resolution: FolderResult.IsAccepted classifies the four success outcomes and Replayed creates a metadata-safe success without events. Existing result codes and process responses are preserved. Creation and access regressions assert the classification.
decision: 2026-08-25 Add acceptance semantics — Add an IsAccepted property or semantic factory and migrate internals while preserving result codes.

### DW-66: `FolderCreateAclEvidence.Action` is declared non-nullable but no compile-time guarantee prevents deserializer-produced `null`

origin: migrated from legacy ledger ("Deferred from: code review of 2-3-create-folders-within-a-tenant (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Aggregates/Folder/FolderCreateAclEvidence.cs
reason: `FolderCreateAclEvidence.Action` is declared non-nullable but no compile-time guarantee prevents deserializer-produced `null` [`src/Hexalith.Folders/Aggregates/Folder/FolderCreateAclEvidence.cs`] — deferred, applies to every record in `Aggregates/Folder/`; revisit when contract-level deserialization hardening is introduced.
status: done 2026-11-24
archived: 2026-11-30
resolution: Create ACL evidence rejects a missing or null action on construction and deserialization. Valid evidence round-trips.

### DW-80: `SafeCommentText` insufficient leak guard for diagnostic stream

origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle round 3 (2026-05-17)"), 2026-08-24
location: tests/tools/parity-oracle-generator/Program.cs
reason: `SafeCommentText` insufficient leak guard for diagnostic stream [`tests/tools/parity-oracle-generator/Program.cs` SafeCommentText helper] — hypothetical; no concrete leak path identified. Re-evaluate if diagnostic content sources expand beyond bounded code-constructed strings.
status: done 2026-11-24
archived: 2026-11-30
resolution: Kept the excluded-method warning and removed the raw route from its provenance. Added a generator regression for an excluded-only path.

### DW-83: Argument parser lacks `--` end-of-options sentinel [`tests/tools/parity-oracle-generator/Program.cs GeneratorOptions.Parse`] — not exercised; current callers never pass values starting with `--`.

origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle round 3 (2026-05-17)"), 2026-08-24
location: tests/tools/parity-oracle-generator/Program.cs GeneratorOptions.Parse
reason: Argument parser lacks `--` end-of-options sentinel [`tests/tools/parity-oracle-generator/Program.cs GeneratorOptions.Parse`] — not exercised; current callers never pass values starting with `--`.
status: done 2026-11-24
archived: 2026-11-30
resolution: The named-options CLI accepts a terminal -- and --key=value for paths that start with two dashes. CLI regressions cover both a literal path and rejected trailing operands.

### DW-87: Provenance hash is YAML-comment + normalized-text

origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle (2026-05-17)"), 2026-08-24
location: tests/tools/parity-oracle-generator/Program.cs:2996-2999, 3310-3311, 3379-3381
reason: Provenance hash is YAML-comment + normalized-text — not authenticated file digest (`tests/tools/parity-oracle-generator/Program.cs:2996-2999, 3310-3311, 3379-3381`). Downstream YAML parsers strip the comment; `SHA256(NormalizeLineEndings(text))` doesn't match on-disk file digest with BOM/line-ending differences. Re-evaluate when downstream consumers need verifiable provenance.
status: done 2026-11-24
archived: 2026-11-30
resolution: The generated oracle records raw-byte SHA-256 alongside the normalized digests, using the same bytes for validation and provenance. The generator test distinguishes CRLF and UTF-8 BOM inputs.
decision: 2026-08-25 Emit both — Retain normalized semantic hashes and add separately named raw-byte SHA-256 fields with focused BOM and line-ending tests.

### DW-88: Generator does not resolve OpenAPI `$ref` for operation request/response schemas

origin: migrated from legacy ledger ("Deferred from: code review of 1-13-generate-the-c13-parity-oracle (2026-05-17)"), 2026-08-24
location: tests/tools/parity-oracle-generator/Program.cs:3137-3146
reason: Generator does not resolve OpenAPI `$ref` for operation request/response schemas (`tests/tools/parity-oracle-generator/Program.cs:3137-3146`). Blocks AC 7 schema-drift detection but the simplified column set in this story does not need schema bodies. Reopen if/when schema-drift detection becomes scope.
status: done 2026-11-24
archived: 2026-11-30
resolution: The parity generator resolves the local OpenAPI reference graph before emission and rejects broken request and response references without publishing partial output.

### DW-92: `Half`, `BigInteger`, `Int128`, `UInt128`, `Version`, `nint`, `nuint` fall through to `NormalizeJson`

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:37-56
reason: `Half`, `BigInteger`, `Int128`, `UInt128`, `Version`, `nint`, `nuint` fall through to `NormalizeJson` (`src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:37-56`). No current spine field has these types; Newtonsoft serialization is version-dependent.
status: done 2026-11-24
archived: 2026-11-30
resolution: Explicit invariant scalar formatting preserves canonical bytes for Half, BigInteger, Int128, UInt128, native integers, and Version.

### DW-136: D1: Predev preflight result is `fail` but story advanced to `review`

origin: migrated from legacy ledger ("Deferred from: code review of 1-11-author-audit-and-ops-console-query-contract-groups (2026-05-14)"), 2026-08-24
location: _bmad-output/process-notes/predev-preflight-latest.json
reason: D1: Predev preflight result is `fail` but story advanced to `review`. `_bmad-output/process-notes/predev-preflight-latest.json` records `"result": "fail"` with seven dirty paths, and a new `predev-preflight-2026-05-14T100203Z.json` captures the same failure. Process/governance concern outside contract correctness; recommend a separate ticket to investigate the dirty paths. (`_bmad-output/process-notes/predev-preflight-latest.json`, `_bmad-output/process-notes/predev-preflight-2026-05-14T100203Z.json`)
status: done 2026-11-24
archived: 2026-11-30
resolution: Reconciled the seven dirty paths against the Story 1.11 file list and implementation commit. The story completion notes explain the historical cleanliness failure and identify the four checks that passed.

### DW-161: `_bmad-output/process-notes/predev-preflight-2026-05-12T190331Z.json` ships with `result: fail` (11 dirty paths) inside the same diff being reviewed

origin: migrated from legacy ledger ("Deferred from: code review of 1-7-author-tenant-folder-provider-and-repository-binding-contract-groups (2026-05-13)"), 2026-08-24
location: _bmad-output/process-notes/predev-preflight-2026-05-12T190331Z.json
reason: `_bmad-output/process-notes/predev-preflight-2026-05-12T190331Z.json` ships with `result: fail` (11 dirty paths) inside the same diff being reviewed. Process artifact captured during dev; not a contract bug. Deferred as a process anomaly worth noting on the next dev-record housekeeping pass.
status: done 2026-11-24
archived: 2026-11-30
resolution: Reconciled all eleven dirty paths against the Story 1.7 file list and implementation commit. The story completion notes explain the historical cleanliness failure and identify the four checks that passed.

### DW-167: Private-field naming rule covers `private` accessibility only; `protected`/`internal` field naming silently allowed — deferred until those modifiers actually appear. (`.editorconfig:31-39`)

origin: migrated from legacy ledger ("Deferred from: code review of 1-2-establish-root-configuration-and-submodule-policy (2026-05-12)"), 2026-08-24
location: .editorconfig:31-39
reason: Private-field naming rule covers `private` accessibility only; `protected`/`internal` field naming silently allowed — deferred until those modifiers actually appear. (`.editorconfig:31-39`)
status: done 2026-11-24
archived: 2026-11-30
resolution: EditorConfig enforces PascalCase for internal, protected, protected internal, and private protected fields. A Roslyn probe verifies the four diagnostics and accepts corrected names and the existing private-field convention.

### DW-172: Story 1.2 spec File List (lines 240-247) omits `.gitmodules` from the touched files, even though `.gitmodules` was modified. Record-keeping inconsistency; sweep on next dev-record housekeeping pass.

origin: migrated from legacy ledger ("Deferred from: code review of 1-2-establish-root-configuration-and-submodule-policy (2026-05-12)"), 2026-08-24
location: .gitmodules
reason: Story 1.2 spec File List (lines 240-247) omits `.gitmodules` from the touched files, even though `.gitmodules` was modified. Record-keeping inconsistency; sweep on next dev-record housekeeping pass.
status: done 2026-11-24
archived: 2026-11-30
resolution: Story 1.2 now lists .gitmodules and the test README. Historical implementation and review commits verify both paths were modified.

### DW-175: Opaque / provider-token detection (PASETO, Macaroon, GitHub PATs as non-JWTs)

origin: migrated from legacy ledger ("Deferred from: code review of 1-4-author-phase-0-5-pre-spine-workshop-deliverables (2026-05-12)"), 2026-08-24
location: RawJwt
reason: Opaque / provider-token detection (PASETO, Macaroon, GitHub PATs as non-JWTs) — `RawJwt` only catches `eyJ`-prefixed JWTs. Tracked as part of the broader hygiene-scan vocabulary owned by story 1-6 follow-ups; not a story 1.4 concern.
status: done 2026-11-24
archived: 2026-11-30
resolution: Expanded decision-artifact scanning to include fine-grained GitHub tokens, PASETO, and common serialized Macaroon credential forms. Added synthetic detection and placeholder controls.

### DW-197: S2 OIDC test split into `S2OidcArtifactPinsFrozenJwtBearerSettings` and `S2OidcArtifactDocumentsAuthoritativeClaimProvenanceAndSyntheticPlaceholders`

origin: migrated from legacy ledger ("Deferred from: code review of 1-1-establish-a-consumer-buildable-module-scaffold round 2 (2026-05-12)"), 2026-08-24
location: S2OidcArtifactPinsFrozenJwtBearerSettings
reason: S2 OIDC test split into `S2OidcArtifactPinsFrozenJwtBearerSettings` and `S2OidcArtifactDocumentsAuthoritativeClaimProvenanceAndSyntheticPlaceholders` — full OIDC contract only visible across both tests; structural coupling concern, both pass.
status: done 2026-11-24
archived: 2026-11-30
resolution: Combined pinned JWT settings, claim provenance, and synthetic endpoint assertions under one artifact check. Preserved both negative endpoint controls.

### DW-224: `parent_folder_id` `Specified` hardcode coupling [`src/Hexalith.Folders.Client/Generation/Program.cs:1020`] — only fires for `CreateFolderRequest` today.

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Generation/Program.cs:1020
reason: `parent_folder_id` `Specified` hardcode coupling [`src/Hexalith.Folders.Client/Generation/Program.cs:1020`] — only fires for `CreateFolderRequest` today.
status: done 2026-11-24
archived: 2026-11-30
resolution: Moved the optional parent presence rule to the schema-and-field registry and kept generic helper rendering. The current generated helper remains byte-identical.

### DW-225: `Compute` does not accept `CancellationToken` [`src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:14-27`]

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers Round 3 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:14-27
reason: `Compute` does not accept `CancellationToken` [`src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs:14-27`] — hash work is in-process and short; revisit when invoked from request-scoped network paths.
status: done 2026-11-24
archived: 2026-11-30
resolution: The new Compute overload observes cancellation during field enumeration, validation, and encoding while returning the same hash for completed operations.

### DW-229: NFC/NFD/NFKC normalization not implemented in hasher

origin: migrated from legacy ledger ("Deferred from: code review of 1-12-wire-nswag-sdk-generation-with-idempotency-helpers round 4 (2026-05-16)"), 2026-08-24
location: src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs
reason: NFC/NFD/NFKC normalization not implemented in hasher [`src/Hexalith.Folders.Client/Idempotency/HexalithIdempotencyHasher.cs`] — AC 6 reads "Unicode normalization where declared" and no current spine field declares normalization-eligibility. Revisit when a field declares it.
status: done 2026-11-24
archived: 2026-11-30
resolution: Validated NFC at hash and wire boundaries, regenerated SDK helpers, and added fixed composed digest vectors and decomposed rejection checks.
decision: 2026-08-28 Reject non-NFC — Validate explicitly NFC-declared path metadata before hashing and fail closed on decomposed input, preserving hashes for already-valid requests.
decision: 2026-08-28 Reject non-NFC — Validate explicitly NFC-declared path metadata before hashing and fail closed on decomposed input, preserving hashes for already-valid requests.

### DW-239: `safe-provenance` classification global allowlist behavior

origin: migrated from legacy ledger ("Deferred from: code review of 1-15-wire-safety-invariant-ci-gates round 3 (2026-05-18)"), 2026-08-24
location: tests/fixtures/audit-leakage-corpus.json
reason: `safe-provenance` classification global allowlist behavior [`tests/fixtures/audit-leakage-corpus.json`, `tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs` `ScanText`] — only one safe-provenance sample (`safe-provenance-operation-id`) exists today; per-sample `allowed_in_channels` design can wait until a second safe-provenance entry is needed.
status: done 2026-11-24
archived: 2026-11-30
resolution: Applied the same per-sample channel restrictions to safe-provenance values and verified allowed and forbidden channels.

### DW-258: `OrganizationAclMetadataLeakageTests` scans only the happy-path single-Grant result; multi-op `Initialize` results, rejection paths (including the pre-allow tenant-denied path that echoes raw…

origin: migrated from legacy ledger ("Deferred from: code review of 2-2-implement-organization-aggregate-acl-baseline (2026-05-18)"), 2026-08-24
location: tests/Hexalith.Folders.Tests/Aggregates/Organization/OrganizationAclMetadataLeakageTests.cs
reason: `OrganizationAclMetadataLeakageTests` scans only the happy-path single-Grant result; multi-op `Initialize` results, rejection paths (including the pre-allow tenant-denied path that echoes raw `OrganizationId`/`CorrelationId`), and event-only JSON serialization are not exercised against the leakage sentinel corpus [`tests/Hexalith.Folders.Tests/Aggregates/Organization/OrganizationAclMetadataLeakageTests.cs`] — leakage coverage one fact deep, deferrable as a test hardening pass.
status: done 2026-11-24
archived: 2026-11-30
resolution: Rejects unsafe event evidence and redacts authorization and validation results while retaining a failed batch position. Shared-corpus checks cover grants, initialization, concrete events, and rejection.

### DW-260: Validator silently overwrites identical-tuple operations via `unique[$"{intent}|{tupleKey}"] = operation`

origin: migrated from legacy ledger ("Deferred from: code review of 2-2-implement-organization-aggregate-acl-baseline (2026-05-18)"), 2026-08-24
location: src/Hexalith.Folders/Aggregates/Organization/OrganizationAclCommandValidator.cs:53
reason: Validator silently overwrites identical-tuple operations via `unique[$"{intent}|{tupleKey}"] = operation` [`src/Hexalith.Folders/Aggregates/Organization/OrganizationAclCommandValidator.cs:53`] — today `OrganizationAclOperation` has only `(PrincipalKind, PrincipalId, Action, Intent)`, so the overwrite is loss-less. If new fields are added later (metadata, expiry, justification) the overwrite becomes a silent bug; add an equality guard before overwrite when the operation shape grows.
status: done 2026-11-24
archived: 2026-11-30
resolution: Identical operations retain their first entry. A same-tuple non-equivalent operation fails as a replay conflict.

### DW-266: `ConfigurationDaprPolicyEvidenceProvider` does not validate empty/missing allow-lists at registration time

origin: migrated from legacy ledger ("Deferred from: code review of story-2.6 (2026-05-19)"), 2026-08-24
location: src/Hexalith.Folders/Authorization/ConfigurationDaprPolicyEvidenceProvider.cs:~28-29
reason: `ConfigurationDaprPolicyEvidenceProvider` does not validate empty/missing allow-lists at registration time (`src/Hexalith.Folders/Authorization/ConfigurationDaprPolicyEvidenceProvider.cs:~28-29`) — deferred to the production Dapr deployment story; configuration validation belongs with policy-deployment work.
status: done 2026-11-24
archived: 2026-11-30
resolution: Enabled explicit allow-lists must supply targets and invocation classes. Explicit lists replace defaults and policy-only switches retain the built-in lists.

### DW-274: W4: `FolderAccessTenantGate` evaluates ACL evidence before schema validation (inverse of archive gate order)

origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
location: FolderAccessTenantGate
reason: W4: `FolderAccessTenantGate` evaluates ACL evidence before schema validation (inverse of archive gate order) — creates a differential side-channel on malformed access commands. Pre-existing; separate story scope.
status: done 2026-11-24
archived: 2026-11-30
resolution: Kept tenant authorization first and made malformed access requests independent of ACL evidence, with no repository access.

### DW-278: W8: `FolderAccessTenantGate.cs:110` null-forgiving `validation.IdempotencyFingerprint!` after `IsAccepted` guard

origin: migrated from legacy ledger ("Deferred from: code review of 2-8b-wire-folder-domain-processor (2026-05-31)"), 2026-08-24
location: FolderAccessTenantGate.cs:110
reason: W8: `FolderAccessTenantGate.cs:110` null-forgiving `validation.IdempotencyFingerprint!` after `IsAccepted` guard — static factory methods never produce null; raw constructor bypass is the only path. Pre-existing.
status: done 2026-11-24
archived: 2026-11-30
resolution: An accepted validation result must carry a fingerprint before the access gate evaluates ACL evidence or calls the repository.

### DW-289: Reject contradictory explicit Hexalith dependency-mode switches during MSBuild evaluation.

origin: migrated from legacy ledger ("Deferred from: code review of 10-5-expose-authorized-folders-query-facade-over-memories (2026-06-26)"), 2026-08-24
location: Directory.Build.props
source_spec: _bmad-output/implementation-artifacts/spec-run-tests-and-fix-failures.md
reason: The pre-existing configuration permits `UseHexalithProjectReferences=true` and `UseNuGetDeps=true` simultaneously, allowing different dependency projects to select inconsistent graphs.
status: done 2026-11-24
archived: 2026-11-30
resolution: Added an MSBuild initial target with regression checks for contradictory and valid dependency option combinations.

### DW-293: No test verifies that the new complete upsert attribute set keeps the archive soft-delete re-send off its legacy identity-reconstruction branch.

origin: migrated from legacy ledger ("Deferred from: code review of 10-6-replace-fail-closed-content-materializer-with-metadata-derived (2026-07-14)"), 2026-08-24
location: src/Hexalith.Folders.Workers/SemanticIndexing/MemoriesSemanticIndexingPort.cs:201-215
source_spec: _bmad-output/implementation-artifacts/10-6-replace-fail-closed-content-materializer-with-metadata-derived.md
reason: The story's Dev Notes assert that emitting all five identity keys means `BuildArchivedAttributes` (`src/Hexalith.Folders.Workers/SemanticIndexing/MemoriesSemanticIndexingPort.cs:201-215`) clones the preserved `IndexedAttributes` and only flips `folders.status` to `archived`, rather than taking its identity-reconstruction fallback. That claim is prose only — no test in this story drives a real metadata-derived upsert followed by an archive re-send. The archive egress is out of scope #3 for Story 10.6, so the interaction is surfaced here rather than fixed.
status: done 2026-11-24
archived: 2026-11-30
resolution: Exercises the real materializer and Memories port in sequence and verifies that the archived publication preserves every original attribute except status, as well as the original text and document identity.

### DW-296: Idempotency conflict and expiry from the provider map to a repository conflict at the API boundary.

origin: code review of spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
location: src/Hexalith.Folders/Aggregates/Folder/RepositoryBindingService.cs (MapProvider)
source_spec: _bmad-output/implementation-artifacts/spec-3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
reason: `RepositoryBindingService.MapProvider` folds `ProviderFailureCategory.ProviderConflict` into `FolderResultCode.RepositoryConflict`, so a real `idempotency_conflict` / `idempotency_key_expired` from the new gate would surface as a repository conflict even though `FolderResultCode.IdempotencyConflict` and the canonical `idempotency_conflict` string already exist. Likewise `ProviderValidationFailed` falls into the default arm and reports `ProviderReadinessFailed`. Unreachable today because the only production caller hard-codes `Fresh`; must be resolved with Story 12.6.
status: done 2026-11-24
archived: 2026-11-30
resolution: Preserves the distinct idempotency conflict and expiry results and maps provider validation failures to ValidationFailed. The binding gate verifies all four outcomes.

### DW-301: `AddLogging()` in the dependency guard test masks a real composition gap.

origin: code review of 3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
location: tests/Hexalith.Folders.Tests/Providers/GitHub/GitHubDependencyGuardTests.cs
source_spec: _bmad-output/implementation-artifacts/3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
reason: DW-298 diagnosed `ProviderReadinessCompositionResolvesGitHubAndForgejoExactlyOnce` as a test defect and fixed it by adding `services.AddLogging()` to the bare `ValidateOnBuild` container. That is a defensible reading, but it converts a genuine signal — `AddFoldersProviderReadiness()` is not self-contained, because `AddFoldersObservability` registers `FolderTelemetryEmitter(IEnumerable<IFolderAuditObserver>, ILogger<FolderTelemetryEmitter>)` — into a green test by mutating the test rather than the extension. Nothing now asserts what the composition root must supply, and any host calling the extension without logging registered still fails at resolution. Either the extension should call `AddLogging()` itself, or a test should pin the prerequisite explicitly.
status: done 2026-11-24
archived: 2026-11-30
resolution: Observability registers its logger dependency. Bare-container tests validate the telemetry emitter and the GitHub and Forgejo readiness registrations.
decision: 2026-08-28 Register logging — Call AddLogging from readiness or observability composition and restore a bare-container ValidateOnBuild regression test.
decision: 2026-08-28 Register logging — Call AddLogging from readiness or observability composition and restore a bare-container ValidateOnBuild regression test.

### DW-302: An archived or disabled GitHub repository binds successfully.

origin: code review of 3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
location: src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs:160-200
source_spec: _bmad-output/implementation-artifacts/3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
reason: `ValidateRepositoryBindingAsync` checks access, canonical identity, permission posture, default branch, selected ref, and protection posture, but never inspects `Repository.Archived` or the disabled flag. A binding to an archived repository validates cleanly and then fails on every subsequent write. AC4 enumerates the checks it requires and does not name archival, so this is a gap in the acceptance criteria rather than a deviation from it — it needs a product decision before it becomes a required check.
status: done 2026-11-24
archived: 2026-11-30
resolution: Observes both flags on the existing repository lookup and returns a bounded repository conflict before any branch observation. Tests cover each inactive flag and verify that only the repository GET is sent.
decision: 2026-08-28 Reject inactive repositories — Reject archived and disabled repositories before branch observation, map a bounded outcome, and add no-write binding tests.
decision: 2026-08-28 Reject inactive repositories — Reject archived and disabled repositories before branch observation, map a bounded outcome, and add no-write binding tests.

### DW-303: No bounded per-request deadline on the GitHub transport.

origin: code review of 3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)
location: src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClientFactory.cs
source_spec: _bmad-output/implementation-artifacts/3-10-github-repository-provisioning-binding-and-branch-ref-behavior.md
reason: `GitHubApiVersionHttpClient.SetRequestTimeout` delegates to the inner client, but the factory never calls it, so no story-owned deadline is established and Octokit's default applies. Combined with Octokit 14's high-level repository/branch methods accepting no `CancellationToken`, a hung GitHub response blocks the calling worker for that default. The `TimeoutDuringMutation` / `TimeoutDuringObservation` conditions were added specifically to model timeouts, so the taxonomy is ready but the bound is not chosen. Picking the value is a policy decision, not a mechanical fix.
status: done 2026-11-24
archived: 2026-11-30
resolution: Applies a configurable 30-second default to each Octokit request. Tests verify the permitted bounds, overrides, and real cancellation of a stalled observation.
decision: 2026-08-28 Configurable default — Add validated timeout options with a 30-second default and safe bounds, apply them in the factory, and test overrides.
decision: 2026-08-28 Configurable default — Add validated timeout options with a 30-second default and safe bounds, apply them in the factory, and test overrides.

### DW-309: Follow-up review still recommended for dw-archive-process-integration after the damping cap was spent
origin: review-budget-followup
location: n/a
source_spec: `spec-archive-process-integration.md`
severity: low
reason: The follow-up-review damping cap (limits.max_followup_reviews = 1) was spent with the story finalized (status: done, verify green) while the review pass still recommended an independent follow-up. The work was committed by bmad-loop run 20260828-001531-d5cf; this entry preserves the lingering recommendation for a deliberate later review.
status: done 2026-11-24
archived: 2026-11-30
resolution: Follow-up review added process-boundary coverage for a single archive event on fresh execution, zero events on replay, and the EventStore transport marker on foreign-tenant denial.

### DW-320: Follow-up review still recommended for dw-archive-gateway-canonical-mapping after the damping cap was spent
origin: review-budget-followup
location: n/a
source_spec: `spec-archive-gateway-canonical-mapping.md`
severity: low
reason: The follow-up-review damping cap (limits.max_followup_reviews = 1) was spent with the story finalized (status: done, verify green) while the review pass still recommended an independent follow-up. The work was committed by bmad-loop run 20260828-230804-913d; this entry preserves the lingering recommendation for a deliberate later review.
status: done 2026-11-24
archived: 2026-11-30
resolution: Follow-up review found that a null event array or element could throw instead of mapping to malformed evidence. The parity transport now preserves the bounded category and correlation for both shapes.

### DW-322: The archive surface map uses an invented channel vocabulary that never meets the declared channel inventory, so archive-path channel coverage cannot be measured by any gate.
origin: spec-deferred 20ac1ac18ee0
location: tests/Hexalith.Folders.Tests/Aggregates/Folder/FolderArchiveMetadataLeakageTests.cs
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: medium
reason: FolderArchiveMetadataLeakageTests keys its surfaces `event`, `audit-record`, `projection`, `problem-details`, `log-template`, `trace-tags`, `generated-client-exception`, while tests/fixtures/audit-leakage-corpus.json (`forbidden_output_surfaces`) and tests/fixtures/safety-channel-inventory.json (`channels`) declare `events`, `audit-records`, `projections`, `problem-details-examples`, `logs`, `traces`, `generated-sdk` and ~18 more. Only 8 of 25 declared channels are swept on the archive path and nothing pins the shortfall. Pre-existing shape of the original [Fact]; not introduced by this story.
status: done 2026-11-24
archived: 2026-11-30
resolution: Checks that each archive channel is scannable in the shared safety inventory and recognized by the corpus. Pins the covered channels and the corpus channels outside this sweep.

### DW-328: The accepted-archive-surface sweep is structurally incapable of failing; its 18 corpus rows scan constant payloads that no sentinel can ever reach.
origin: spec-deferred c062d48a285d
location: tests/Hexalith.Folders.Tests/Aggregates/Folder/FolderArchiveMetadataLeakageTests.cs
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: medium
reason: `AcceptedArchiveSurfaces()` builds all eight channel strings from `FolderCommandFactory.Archive()` safe defaults, and every corpus sentinel is rejected by `IsSafeEvidenceIdentifier`, so no corpus value can reach an accepted archive surface. Demonstrated: replacing all eight surface values with `string.Empty` still passes 18/18. Pre-existing (the original [Fact] had the same property) and intent-mandated -- the Intent's matrix row 3 and its "preserve existing accepted-surface checks" clause specify exactly this shape, so it was not in scope to change. Real coverage on this path would need a hostile-but-accepted caller value threaded into the archive command.
status: done 2026-11-24
archived: 2026-11-30
resolution: Drives each corpus value through accepted archive evidence, proves the value affects the persisted fingerprint, and exercises negative controls for each declared output channel.

### DW-333: Follow-up review still recommended for dw-archive-leakage-regression-coverage after the damping cap was spent
origin: review-budget-followup
location: n/a
source_spec: `spec-archive-leakage-regression-coverage.md`
severity: low
reason: The follow-up-review damping cap (limits.max_followup_reviews = 1) was spent with the story finalized (status: done, verify green) while the review pass still recommended an independent follow-up. The work was committed by bmad-loop run 20260828-230804-913d; this entry preserves the lingering recommendation for a deliberate later review.
status: done 2026-11-27
archived: 2026-11-30
resolution: Independent follow-up verified archive event, REST, rejection and lifecycle projection coverage. Accepted-archive assertions report shape or fingerprint comparison failures without printing evidence values. Two controls exercise diagnostic redaction.

### DW-334: Make opted-in Aspire/Dapr behavioral probes fail closed and observe subscriber receipt instead of passing with skipped endpoint checks.

origin: migrated from legacy ledger ("Deferred from: code review of 3-10-github-repository-provisioning-binding-and-branch-ref-behavior (2026-08-25)"), 2026-09-01
location: tests/Hexalith.Folders.AppHost.Tests/FoldersTopologyCrossProcessTests.cs:91,149,279
reason: Both Debug/source and Release/package AppHost runs booted all six services, but `CreateDaprClient` converts unresolved Dapr sidecar HTTP endpoints into skipped tests and the publish probe does not assert that the worker received the event. Make the opted-in behavioral probes fail closed and observe subscriber receipt.
status: done 2026-11-27
archived: 2026-11-30
resolution: Opted-in probes require healthy Dapr sidecars. The publish probe verifies and removes the exact Workers receipt, and the seeded search probe uses authenticated access to the active routed index tenant.

### DW-337: Non-available lifecycle read-model statuses can return a future observation time without compatibility validation.
origin: spec-deferred 16522b0d63aa
location: src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:109
source_spec: `spec-lifecycle-result-normalization.md`
severity: medium
reason: ValidateSnapshotCompatibility rejects future ObservedAt values only for an Available result with a snapshot. Stale, Unavailable, Malformed, and NotFound outer statuses return their freshness without the same temporal check; this behavior predates the normalization change and requires a separate contract decision.
status: done 2026-11-24
archived: 2026-11-30
resolution: Validates timestamps for every outer status and the available snapshot. A future observation returns clock-based safe freshness. Tests cover all statuses and inconsistent snapshot freshness.
decision: 2026-09-05 Normalize future times — Validate freshness for every outer status, replace future observations with clock-based safe-unavailable freshness, and add status-matrix tests.
decision: 2026-09-05 Normalize future times — Validate freshness for every outer status, replace future observations with clock-based safe-unavailable freshness, and add status-matrix tests.

### DW-338: Sibling query handlers still duplicate the unavailable-freshness idiom and the authorization-outcome string constants that this spec normalized for the lifecycle handler.
origin: spec-deferred d6a12601aedf
location: src/Hexalith.Folders/Queries/Folders/WorkspaceLockStatusQueryHandler.cs:96-105,220
source_spec: `spec-lifecycle-result-normalization.md`
severity: medium
reason: `WorkspaceStatusQueryHandler`, `WorkspaceLockStatusQueryHandler`, `WorkspaceCleanupStatusQueryHandler`, `BranchRefPolicyQueryHandler`, and `TaskStatusQueryHandler` each declare their own `allowed`/`denied_safe` constants and repeat `Freshness with { Stale = true, ReasonCode = ... ?? ... }` over the same `FolderLifecycleFreshness` record, and they still return a `ProjectionWatermark` on unavailable results. The canonical helpers introduced here are `internal` to the same assembly, so those sites could adopt them, but this spec's intent is scoped to the lifecycle handler.
status: done 2026-11-24
archived: 2026-11-30
resolution: Reuses shared authorization tokens and unavailable-freshness helpers in the five sibling handlers. Removes the watermark from both the lock result and its retry evidence.

### DW-339: Follow-up review still recommended for dw-lifecycle-result-normalization after the damping cap was spent
origin: review-budget-followup
location: n/a
source_spec: `spec-lifecycle-result-normalization.md`
severity: low
reason: The follow-up-review damping cap (limits.max_followup_reviews = 1) was spent with the story finalized (status: done, verify green) while the review pass still recommended an independent follow-up. The work was committed by bmad-loop run 20260901-122019-16be; this entry preserves the lingering recommendation for a deliberate later review.
status: done 2026-11-27
archived: 2026-11-30
resolution: Independent follow-up verified lifecycle normalization and found the read-model warning passed an exception object to logging providers. The warning now reports its type only, and the lifecycle test checks the exception argument separately.

### DW-345: The `BuildApp` helper leaks its built `WebApplication` if endpoint mapping throws before the value is returned.
origin: spec-deferred a5d9369ad96d
location: tests/Hexalith.Folders.Server.Tests/FolderLifecycleStatusEndpointTests.cs:258
source_spec: `spec-lifecycle-test-hygiene.md`
severity: low
reason: All seven callers bind the returned application with `await using`, but `BuildApp` itself calls `builder.Build()` and then `app.MapFoldersServerEndpoints()` before returning, so a mapping failure escapes with the built host undisposed. This is the same leak class the bundle fixed at line 34 and predates the bundle.
status: done 2026-11-24
archived: 2026-11-30
resolution: BuildAppAsync disposes its WebApplication before rethrowing an endpoint mapping failure. All lifecycle endpoint tests pass with the returned host disposed by the caller.

### DW-346: Align project-context default submodule init list with the eight-root inventory (add PolymorphicSerializations).

origin: migrated from legacy ledger (""), 2026-09-05
location: _bmad-output/project-context.md:39,122
source_spec: `spec-update-submodules-and-hexalith-package-versions.md`
reason: The Technology Stack lists all eight root submodules, including `references/Hexalith.PolymorphicSerializations`, but the Development Workflow Rules default initialization list omits it; this pre-existing documentation drift was outside the Memories gitlink bump.
status: done 2026-11-24
archived: 2026-11-30
resolution: The project context points to .gitmodules and the canonical README command, including PolymorphicSerializations and all current root declarations.

### DW-349: Epic 3 context regen dropped prior rate-limit, idempotency-tier, and Contract Spine detail

origin: bmad-build review of Story 3.11 live-evidence path C waiver, 2026-09-06
location: _bmad-output/implementation-artifacts/epic-3-context.md
source_spec: `_bmad-output/implementation-artifacts/spec-3-11-live-github-evidence-operator-action.md`
reason: Step-01 regenerated epic-3-context because planning artifacts were newer. Relative to the prior cache, Technical Decisions / Requirements / Cross-Story / UX sections lost previously pinned rate-limit bucket, EventStore idempotency tier, OpenAPI Contract Spine parity, and some readiness vocabulary detail. Not caused by the path C waiver docs; refresh epic context separately if those constraints must remain in the cache.
status: done 2026-11-24
archived: 2026-11-30
resolution: Restored the idempotency tiers, rate-limit bucket scopes, Contract Spine duties and readiness vocabulary from the current planning sources.

### DW-351: `SafeProblem` still titles every non-expired HTTP 409 as "Idempotency conflict.", including lock, duplicate-binding, repository-conflict, and reconciliation outcomes.

origin: attended bmad-build deferred work
location: n/a
source_spec: `_bmad-output/implementation-artifacts/spec-12-6-implement-durable-all-mutations-idempotency-and-expired-key-precedence.md`
reason: Pre-existing: the 409 title was already that string; this slice only added an expired ternary. Callers that read `title` instead of `category` still see a conflict label for those other 409s.
status: done 2026-11-24
archived: 2026-11-30
resolution: Only idempotency conflicts and expiry use idempotency titles. Other HTTP 409 responses use a generic conflict title and retain their specific category and code.

### DW-354: Story 12.6 message-ID tests do not prove a new execution identity is generated for every submission independently of the idempotency key.

origin: attended bmad-build deferred work
location: n/a
source_spec: `_bmad-output/implementation-artifacts/spec-3-13-forgejo-file-mutation-commit-status-and-failure-behavior.md`
reason: Existing assertions validate identifier shape but not per-submission uniqueness, so reusing an execution ID could remain green; this belongs to the separate durable-admission implementation.
status: done 2026-11-24
archived: 2026-11-30
resolution: Every route in the mutation inventory is submitted twice with the same idempotency key. Each request must carry its own canonical ULID.

### DW-352: Folder-scoped archive/commit apply updates every loaded folder-index key without the ListFolderAsync tenant/folder identity filter.

origin: attended bmad-build deferred work
location: n/a
source_spec: `_bmad-output/implementation-artifacts/spec-10-7-eventstore-backed-search-bridge-and-deployed-server-registration.md`
reason: Pre-existing write path in EventStoreSemanticIndexingBridgeStore.ApplyFolderScopedEventAsync; this story only registered the store as a Server read model and does not expose the writer on Server.
status: done 2026-11-24
archived: 2026-11-30
resolution: Folder-scoped archive and commit apply use the existing read scope check. Tests prove foreign-tenant and foreign-folder rows keep their value and ETag and are omitted from the result.

### DW-353: SemanticIndexingBridgeProjection.Project throws InvalidOperationException embedding the raw read-model key.

origin: attended bmad-build deferred work
location: n/a
source_spec: `_bmad-output/implementation-artifacts/spec-10-7-eventstore-backed-search-bridge-and-deployed-server-registration.md`
reason: Pre-existing write-path exception; Server search/status inject ISemanticIndexingBridgeReadModel and do not call ApplyFolderEventsAsync/Project.
status: done 2026-11-24
archived: 2026-11-30
resolution: The missing-projection exception carries a fixed diagnostic without the read-model key.

### DW-355: A deserialized SemanticIndexingBridgeFolderIndex with null EntryKeys would NullReferenceException in ListFolderAsync and folder-scoped apply.

origin: attended bmad-build deferred work
location: n/a
source_spec: `_bmad-output/implementation-artifacts/spec-10-7-eventstore-backed-search-bridge-and-deployed-server-registration.md`
reason: Pre-existing nested DTO; writers always construct an empty list. Would only appear if Dapr state were poisoned JSON.
status: done 2026-11-24
archived: 2026-11-30
resolution: Missing and null entry arrays fail with a bounded diagnostic before file writes. An empty array remains readable and a nonempty index can be serialized and reloaded. The write reload also verifies that the entry still matches its physical key and folder.

### DW-356: CLI RequiredId options accept whitespace identifiers and forward them to the SDK.

origin: attended bmad-build deferred work
location: n/a
source_spec: `_bmad-output/implementation-artifacts/spec-10-8-real-produce-index-authorize-hydrate-redact-search-round-trip.md`
reason: Pre-existing CommandOptions.RequiredId has Required=true but no IsNullOrWhiteSpace guard on any command, including indexing-status.
status: done 2026-11-24
archived: 2026-11-30
resolution: The parser rejects empty and whitespace identifiers before creating an SDK client. File arguments still use their command-specific validation.

### DW-358: Map Q34 indexing results to the public status vocabulary

origin: code review of spec-gateway-deferred-sibling-items.md, 2026-11-30
location: src/Hexalith.Folders/Queries/ContextSearch/ContextSearchQueryHandler.cs, MapItem
severity: medium
reason: Q34 previously copied the retained bridge status string into indexingStatus. A mismatched retained record could supply a reason such as memories_accepted where the public contract requires indexed. Verify the signed callback and preserve the separate reason field.
status: done 2026-11-30
archived: 2026-11-30
resolution: Q34 maps the typed bridge status to the public vocabulary. A signed callback regression verifies a retained row with distinct legacy status and reason values, and checks that the separate indexing-status reason and stored row are preserved. Implementation: 91f75e6b08e093f8c072483263b0d10ef2ca96a6.

### DW-359: Define a contract-valid public projection watermark for retained operational sequences

origin: numbered from the Gateway query review ledger, 2026-11-30
location: src/Hexalith.Folders.Server/Queries/GatewayQueryExecutionSupport.cs
source_spec: `_bmad-output/implementation-artifacts/spec-5-14-gateway-query-review-corrections.md`
reason: `OperationalStatusFold` and the branch policy reader supply decimal sequences while the v2 freshness contract references `OpaqueIdentifier`. The existing callback exposes those values, including sequences shorter than 16 characters.
status: done 2026-11-30
archived: 2026-11-30
resolution: Signed Gateway reads produce a stable opaque watermark for short canonical native sequences and retain the native callback version for EventStore proof. Signed and focused regressions cover sibling and nested freshness, scope, position, redaction, and byte limits. Implementation: 44d7fbaa3eb1bc46190e382dfa223ce27b9e74c7. Ledger reference: L3495 at 5dc962d1c0c659ad9b9c42e8553e2eb9909f77a5.

### DW-360: Map the separate indexing-status query to the typed bridge status

origin: code review of spec-dw-358-indexed-search-status.md, 2026-11-30
location: src/Hexalith.Folders/Queries/ContextSearch/FolderIndexingStatusQueryHandler.cs
severity: medium
reason: GetFolderIndexingStatus still copies the stored status string. A retained row can carry a string outside the public enum alongside a valid typed status. Assert the canonical status and the independent safe reason through the signed status query.
status: done 2026-11-30
archived: 2026-12-01
resolution: The status query now maps the typed bridge status to the public vocabulary. Signed regressions verify retained status mismatches, independent reasons, and a stable stored ETag. The full Release build and test suite passed. Implementation: 3430f71aaa67f22625c5c7505ff097408a116e7c.

### DW-361: Define a public representation for tenant-access watermarks in Gateway freshness

origin: code review of spec-dw-359-gateway-projection-watermark.md, 2026-11-30
location: src/Hexalith.Folders/Queries/ProviderReadiness/GetProviderBindingQueryHandler.cs
severity: medium
reason: GetProviderBinding can supply a tenant-access watermark in tenant:sequence form. The v2 payload declares the optional watermark as an opaque identifier and its grammar excludes colons. Define the payload representation while preserving the native version in EventStore proof metadata.
status: done 2026-11-30
archived: 2026-12-01
resolution: Signed provider-binding reads publish an opaque token for the verified tenant-access version and retain the native version in EventStore proof metadata. Signed regressions verify sibling stability, production projection advancement, and omission of malformed retained versions. The full Release build and test suite passed. Implementation: 21f3422f5401c401fd5868dd80639e74a5d136ad.
