---
ticket: 9
status: "done"
type: "bugfix"
baseline_revision: "b49b0b206238056b3aa3c963edc44b1b6fc0f5cc"
---

# Story 10.9 · Preserve Metadata-Only Indexing Until C9 Body-Content Approval

## Intent

Body-content materialization and recall mechanically excluded from the MVP search path.

## Canonical acceptance criteria

**Given** the current metadata-only C9 policy and FR58 contract
**When** indexing documents and search responses are built
**Then** file bodies, snippets, raw paths, source URIs, diffs, prompts, provider payloads, and credentials are structurally rejected or removed before egress
**And** only approved metadata tokens, opaque authorized identity, and indexing/status evidence can cross the Folders-to-Memories boundary.

**Given** code or configuration attempts to enable body-content materialization, embeddings, recall, or content-derived snippets
**When** build, contract, sentinel, and deployed negative tests run
**Then** the change fails with a stable policy/configuration error before content read or publication
**And** no runtime flag or tenant setting can bypass the guard.

**Given** stakeholders later want body-content capability
**When** that scope is proposed
**Then** it requires a new approved requirement, story ID, execution rank, dependency path, C9 policy, and release evidence
**And** Story 10.9 is not treated as a dormant positive capability or forward dependency.

## Lifecycle provenance

- Tracker status: `done`
- Manifest lifecycle snapshot: `done`
- Manifest execution authorization: `completed`
- Finishing a linked correction is not completion of this story. This plan migration does not authorize or certify work.

## Requirement trace

- R1 (FR31) — see the canonical criteria and original evidence below.
- R2 (FR46) — see the canonical criteria and original evidence below.
- R3 (FR58) — see the canonical criteria and original evidence below.

## Original build record

- Source artifact: `spec-10-9-preserve-metadata-only-indexing-until-c9-body-content-approval.md`
- Historical build record status: `ready-for-dev`

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** The approved metadata-only guard permits replacement materializers and forwards arbitrary curated or archived documents to Memories.

**Approach:** Reject replacements before construction or invocation, and validate both publication paths against the 10.6 metadata vocabulary. Use the stable, content-free reason `metadata_only_policy_violation`.

## Boundaries & Constraints

**Always:** Follow A4-PD5 and current Epic 10. Preserve authorization precedence, C4, opaque identity, nine approved attributes, stable event IDs, hard deletion, and safe archive fallback. Keep MetadataDerived registered and FailClosed constructible. Preserve the old frozen spec, approved tracker history, and EventStore user edits.

**Never:** Add body readers, bytes to requests, embeddings, RAG, snippets, enablement flags, tenant exceptions, or C9 approval. Change public contracts, dependencies, authorization, or shared platform plumbing. Future body capability needs a new approved requirement/story/rank/dependency path and C9 release evidence. Hermetic tests cannot prove deployed FR58.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Metadata | Real 10.6 document | Existing canonical tokens and attributes publish | Existing transport outcomes |
| Replacement | Type/factory/instance/duplicate, before/after registration | Reject startup and manager resolution before replacement executes | Stable policy/configuration error |
| Contamination | Extra text/keys, altered allowed values, identity mismatch | No upsert or archive publication; no rejected-content evidence | Nonretryable policy reason |
| Archive | Valid metadata or absent legacy evidence | Approved archive or existing identity-only fallback | Preserve pruning |
| Denial/cancellation | Denied policy or cancelled caller | No materialization on denial; cancellation propagates | Existing precedence |

</frozen-after-approval>

## Code Map

Worker paths below resolve under `src/Hexalith.Folders.Workers/`; test paths under `tests/Hexalith.Folders.Workers.Tests/`.

- `FoldersWorkersModule.cs`: TryAdd accepts overrides; manager resolution currently constructs them. Existing validate-on-start pattern is in `FoldersTenantEventSubscriptionOptionsValidator.cs`.
- `SemanticIndexing/MetadataDerivedSemanticIndexingContentMaterializer.cs`: canonical 10.6 tokens; no content source.
- `SemanticIndexing/MemoriesSemanticIndexingPort.cs`: copies upsert and persisted archive text/attributes unchecked.
- `src/Hexalith.Folders/Projections/SemanticIndexing/FoldersSemanticIndexingAttributes.cs`: reuse shared keys unchanged.
- `SemanticIndexingEndpointE2ETests.cs`: host fixture replaces the materializer; adapt to the real implementation.

## Tasks & Acceptance

**Execution:**
- [ ] Add `SemanticIndexing/SemanticIndexingMaterializerRegistrationGuard.cs` and `SemanticIndexing/SemanticIndexingMetadataOnlyOptionsValidator.cs`; wire startup validation and guarded manager resolution in `FoldersWorkersModule.cs`. Inspect live descriptors without resolving replacements; require exactly one MetadataDerived type descriptor, no factory/instance. Validate before constructing manager dependencies.
- [ ] Add `SemanticIndexing/SemanticIndexingMetadataOnlyPolicy.cs`: exact canonical text, approved classifications, closed attributes, identity-bound values. Reuse canonical formation with the existing materializer where needed; no new public API.
- [ ] Update `SemanticIndexing/MemoriesSemanticIndexingPort.cs`: reject invalid upserts and preserved archives without echoing content. Keep safe absent-evidence fallback and hard removal.
- [ ] Add `SemanticIndexingMetadataOnlyPolicyTests.cs`: body, snippet, path, URI, diff, prompt, provider, and credential sentinels in text, extra keys, allowed-value substitutions, and archive evidence. Assert stable nonretryable failure and zero Dapr calls.
- [ ] Extend `SemanticIndexingWorkerRegistrationTests.cs`: pre/post overrides, factories, instances, duplicates, startup, resolution, zero construction/invocation, and approved publication fixtures. Adapt `SemanticIndexingEndpointE2ETests.cs` host fixtures; retain policy-deny/C4 coverage.

**Acceptance Criteria:**
- Given replacement registration, when startup or production manager resolution runs, then failure precedes its factory or materialization code.
- Given valid or contaminated documents, when either publication path runs, then only approved metadata publishes; rejected content never enters errors or indexed evidence.
- Given denial, cancellation, removal, or absent archive evidence, when processed, then existing safe behavior passes regression coverage.
- Given unavailable deployed verification, when reporting results, then identify that evidence gap separately from hermetic results and FR58 acceptance.

## Implementation Notes

Planning: A4-PD5 and A8 supersede the older incomplete-only scope. Preserve their approved lifecycle decisions. HEAD advanced externally to the recorded baseline during investigation. No intent gaps or irreversible actions; footprint is Worker policy, registration, publication, and tests.

## Spec Change Log

## Review Triage Log

## Verification

- Build `tests/Hexalith.Folders.Workers.Tests/Hexalith.Folders.Workers.Tests.csproj` in Debug with project references; run its built xUnit host directly.
- Build/run existing `ContextSearchQueryHandlerTests` and `SafetyInvariantGateTests` through their project hosts with direct class filters.
- Inspect actual Worker HTTP-host negatives. Record exact environment blockers and missing deployed DCP evidence; do not seed or bypass prerequisites.

## Prior builds

#### spec-10-9-authorized-body-content-materialization-c9-gated

- Archived source — `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-10-9-authorized-body-content-materialization-c9-gated.md`
- Source baseline — `472c690390fd7a7399da8cdeaeb6a6ea36734366`

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** 10.6–10.8 index metadata tokens only. Body-text materialization is still off. C9 body-content approval is open. Without it the capability must stay unavailable and must not block FR58.

**Approach:** Keep 10.6 registered. Prove file bodies are not read and not published. Record live-path blockers. Do not add a body materializer, content reader, or C9 policy. Story stays incomplete.

## Decisions

- **Q1-A:** Unavailable-only. No body materializer type. Tests lock the 10.6 DI default and that bodies are not read.
- **Q2-B:** Do not invent C9 scope, source classes, redaction, retention, deletion, access, or egress.
- **Q3-C:** No body publication. Memories `Text` stays 10.6 metadata tokens.
- **Q4-A:** Block on 12.3. Do not add a Folders content reader or request bytes.
- **Q5-A:** Fail-close live DCP. Hermetic Worker tests may land. Do not mark the story `done`. No new AppHost scenario.

## Boundaries & Constraints

**Always:** Policy/auth before any content access. `MetadataDerivedSemanticIndexingContentMaterializer` stays the registered default. `FailClosedSemanticIndexingContentMaterializer` stays constructible and unregistered. Published docs still emit facade trim keys. C4 stays in the policy evaluator and process-manager gates. Prune via 10.4. Bridge via `IReadModelStore` + `ReadModelWritePolicy`. Workers pub/sub only. Task 0 records C9 approval, 12.3, 12.5, 12.6 admission≠emission, DW-292, DenyAll validator, and 11.15.

**Never:** Invent C9 policy. Read bodies from filesystem, blob, EF, or a new store. Extend the materializer request with bytes. Register a body materializer. RAG/`IngestAsync`. Hand-edit SDK or change REST/CLI/MCP. Implement 12.1–12.5, 11.15, DW-292, or EventStore validator. Put bodies or snippets on the search facade or in Memories `Text`. Claim body-content complete from unavailable, mock, seed, in-memory, or skipped DCP. Flip sprint-status to `done`.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| No C9 approval | Production DI | Metadata-derived registered; request has no bytes; `CuratedText` is metadata tokens | Body unavailable; FR58 unchanged |
| Body-shaped fixture | Path, secret, snippet in surrounding context | `CuratedText`/`attributes` omit them | Existing C9 assertions stay green |
| Unauthorized / redacted | Policy deny | Materializer not called | Safe skip/fail; no existence/body leak |
| Binary / oversize / bad type | After allow | Skip `content_too_large` / `content_type_unsupported` | No publish |
| Live DCP requested | 12.3/12.5/C9 missing | Do not run a body round-trip | Story incomplete; no seed/fake store |

</frozen-after-approval>

## Code Map

- `src/Hexalith.Folders.Workers/FoldersWorkersModule.cs:79` — keep `TryAddSingleton<ISemanticIndexingContentMaterializer, MetadataDerivedSemanticIndexingContentMaterializer>`.
- `src/Hexalith.Folders.Workers/SemanticIndexing/MetadataDerivedSemanticIndexingContentMaterializer.cs` — metadata tokens only; do not read content.
- `src/Hexalith.Folders.Workers/SemanticIndexing/ISemanticIndexingContentMaterializer.cs` — request has no body bytes; do not extend.
- `src/Hexalith.Folders.Workers/SemanticIndexing/FailClosedSemanticIndexingContentMaterializer.cs` — keep constructible; do not re-register.
- `src/Hexalith.Folders.Workers/SemanticIndexing/SemanticIndexingProcessManager.cs:162-220` — policy then materialize; do not add a content read.
- `src/Hexalith.Folders.Workers/SemanticIndexing/MemoriesSemanticIndexingPort.cs:42-53` — `Text` = `CuratedText`; must stay metadata-only.
- `tests/Hexalith.Folders.Workers.Tests/SemanticIndexingWorkerRegistrationTests.cs:43` — already asserts MetadataDerived; add no content-store dependency.
- `tests/Hexalith.Folders.Workers.Tests/MetadataDerivedSemanticIndexingContentMaterializerTests.cs` — extend C9 coverage with a body-shaped fixture.
- `tests/Hexalith.Folders.Workers.Tests/SemanticIndexingProcessManagerTests.cs` — existing policy-deny and C4 skips; reuse, do not duplicate.
- `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml:205,295-303` — set `10-9-…` in-progress; leave C9 action `open`; do not set `done`.
- Do not change: generated SDK, OpenAPI, CLI/MCP, Dapr policy, EventStore bridge, `ContextSearchQueryHandler`, `FolderDomainProcessor`, AppHost tests.

## Tasks & Acceptance

**Execution:**
- [x] Task 0 — In Implementation Notes, record C9-body-content-approval (open), 12.3, 12.5, 12.6 admission≠emission, DW-292, DenyAll validator, and 11.15 with current sprint-status. Body capability stays unavailable; story incomplete.
- [x] `tests/Hexalith.Folders.Workers.Tests/SemanticIndexingWorkerRegistrationTests.cs` — assert registered materializer is `MetadataDerivedSemanticIndexingContentMaterializer` and its constructor/DI takes no content-store or byte-source dependency.
- [x] `tests/Hexalith.Folders.Workers.Tests/MetadataDerivedSemanticIndexingContentMaterializerTests.cs` — body-shaped fixture (file body, path, secret, snippet) still yields 10.6 metadata tokens only; nothing of the body crosses `CuratedText`, attributes, or `ContentBytes`.
- [x] `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml` — set `10-9-authorized-body-content-materialization-c9-gated` to `in-progress`. Do not set `done`. Leave the epic-10 C9 Security/PM action `open`.

**Acceptance Criteria:**
- Given no recorded C9 approval, when Workers resolve `ISemanticIndexingContentMaterializer`, then it is the 10.6 metadata-derived type, it has no content-store dependency, and file bodies are not read.
- Given a body-shaped materialization fixture, when `MaterializeAsync` runs, then `CuratedText`, attributes, and `ContentBytes` stay 10.6 metadata tokens and contain no body, path, secret, or snippet.
- Given policy deny or C4 skip, when an entry is processed, then existing Worker tests still pass (materializer not called on deny; no publish on skip).
- Given missing 12.3, 12.5, or C9 approval, when live DCP is considered, then no body round-trip runs and the story remains incomplete.

## Implementation Notes

### Task 0 — body-content remaining unavailable (2026-09-08, baseline `472c690390fd7a7399da8cdeaeb6a6ea36734366`)

No C9 body-content approval is recorded. `MetadataDerivedSemanticIndexingContentMaterializer` remains the registered default. No body materializer, content reader, or C9 policy was added. File bodies are not read. Memories `Text` stays 10.6 metadata tokens. Story 10.9 stays **incomplete**. Do not treat hermetic tests, mocks, seeds, or skipped DCP as body-content completion.

| Prerequisite | Status | Evidence |
| --- | --- | --- |
| C9-body-content-approval | **open** | `sprint-status.yaml` epic-10 action “Authorize and implement real-content (body-text) materialization only after explicit C9 content-exposure sign-off”; owner Security / PM / Amelia; `status: open`. |
| Story 12.3 durable workspace file content store / content read source | **missing** | sprint-status `12-3-durable-workspace-file-content-store-and-content-read-source: backlog`. No Folders content reader; materializer request still has no body bytes. |
| Story 12.5 at-least-once Memories egress/reconciler | **missing** | sprint-status `12-5-at-least-once-memories-egress-and-reconciler: backlog`. |
| Story 12.6 admission ≠ emission | **blocker** | sprint-status `12-6-implement-durable-all-mutations-idempotency-and-expired-key: in-progress`. `FolderDomainProcessor.ToDomainResult` still maps accepted results to eventless `PayloadNoOpDomainResult` (`:1257-1276`, `:1340`). DW-291 remains open. Admission is not `WorkspaceFileMutationAccepted` emission. |
| DW-292 ACL population | **missing** | `FoldersServiceCollectionExtensions.AddFoldersLayeredAuthorization` `:355` `InMemoryEffectivePermissionsReadModel`; no production `Save`. Test-only seeding is forbidden. |
| EventStore DenyAll validator | **blocker** | `:358` `DenyAllEventStoreAuthorizationValidator`. Allowing/test override is not production-path evidence. |
| Story 11.15 DCP lane | **missing** | sprint-status `11-15-maintain-the-dcp-capable-cross-repository-verification-lane: backlog`. No new AppHost body round-trip. Live DCP fail-closes. |

`development_status.10-9-authorized-body-content-materialization-c9-gated` is `in-progress` (not `done`). Existing Worker policy-deny and C4 skip tests remain the coverage for unauthorized/redacted and binary/oversize/bad-type; they were not duplicated.

### Verification (2026-09-08)

Project-level `dotnet test` is blocked by DW-341. Direct xUnit v3 host was used. `HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION` was **not** set (Task 0 still blocked; no body round-trip).

| Host | Result |
| --- | --- |
| `dotnet restore Hexalith.Folders.slnx -p:NuGetAudit=false` && `dotnet build Hexalith.Folders.slnx --configuration Debug --no-restore` | 0 errors / 0 warnings |
| `tests/Hexalith.Folders.Workers.Tests/bin/Debug/net10.0/Hexalith.Folders.Workers.Tests` | 91 passed (3 new: DI no content-store; metadata-derived request has no body bytes; body-shaped metadata-only fixture) |

## Spec Change Log

- 2026-09-08: Task 0 recorded C9/12.3/12.5/12.6/DW-292/DenyAll/11.15 blockers. Hermetic Worker tests lock the 10.6 DI default (no content-store/byte-source) and a body-shaped fixture that still emits metadata tokens only. Story remains incomplete; C9 Security/PM action stays open.

## Review Triage Log

- `false` — Blind: body fixture does not lock “file bodies are not read.” `MetadataDerivedSemanticIndexingContentMaterializer` has no I/O; it never opens `PathPolicyClass`. If it started reading that path, `fileBody` would appear in `CuratedText`/`ContentBytes` and `MaterializeAsyncShouldIgnoreBodyShapedFixtureAndEmitMetadataTokensOnly` would fail.
- `low` — Blind: `BodyContentLiveRoundTripShouldRemainUnavailableWithoutC9ApprovalAndContentStore` only asserts DI and missing byte members, not a DCP skip. Real: the name overclaims. Q5-A forbids a new AppHost scenario; the test still matches the matrix (“do not run a body round-trip”) by proving the capability is unwired.
- `false` — Blind: FailClosed could register via factory/instance. The `ISemanticIndexingContentMaterializer` descriptor must have `ImplementationType` = `MetadataDerived…` and `ImplementationFactory` null; a factory registration fails that. `FailClosedFallbackShouldRemainExplicitlyConstructible` already constructs the fallback.
- `false` — Blind: no new port coverage for the body fixture. This story did not change `MemoriesSemanticIndexingPort`; it copies `CuratedText` verbatim. `RealMaterializerAndPortShouldPublishFacadeDiscoverableMetadataOnlyEntry` still publishes metadata-only `Text`.
- `false` — Blind: C4/deny rows are not re-proven on the 10.6 materializer. Frozen matrix expects “materializer not called” / skip codes. `ProcessFolderEventsAsyncShouldNotReadContentWhenPolicyDenies`, `ShouldSkipRedactedSensitivityBeforeReadingContent`, `ShouldFailClosedWhenFolderAclDoesNotAuthorizeBeforeReadingContent`, `ShouldSkipOversizedContentBeforeMemories`, and `ShouldSkipUnsupportedContentTypeBeforeMemories` assert that; a recording fake is correct because the real materializer must not run.
- `false` — Blind: 10.9 spec does not isolate Server/11.4 files in this diff. Fix would be to edit this spec. Concurrent 11.4 work since `472c690` is not a 10.9 product defect.
- `false` — Blind: empty Review Triage Log / duplicated Verification. Expected during this review; the footer is the spec template. Fix would be to edit this spec.
- `defer` — Blind: spec-11-4 `done` vs sprint `review` vs the in-progress-only task. Concurrent 11.4 bookkeeping, not caused by 10.9.
- `defer` — Blind: `FolderCanonicalErrorMapper.ForDomain` is unused on live `ToHttpResult` paths. 11.4 extract leftover, not 10.9.
- `medium` — Blind/Edge/Verification-gap: `ToArchiveGatewayProblem` treats allowlisted reasons as Domain table hits when status equals `StatusFor`; `StatusFor` defaults to 403, so 403 plus `commit_failed`/`provider_failure_known` now echoes those codes instead of `denied_safe` (`FoldersDomainServiceEndpoints.cs:3656-3666`, `FolderCanonicalErrorMapper.cs:104`). Pre-verified by verification-gap. Caused by 11.4, not 10.9.
- `defer` — Blind: `FolderCanonicalIdentifierTests` omit `IsSafeDiagnosticId` / `SanitizeCorrelationId`. 11.4 test gap, not 10.9.
- `defer` — Blind: `ClientTenantIds` / `ClientPrincipalIds` still copied in four endpoint files. 11.4 leftover, not 10.9.
- `low` — Blind: body fixture writes `CLASSIFIED-BODY api_key=…` under `Path.GetTempPath()`. Production never opens it; `finally` deletes it. Unnecessary disk I/O in a C9 “do not read bodies” test.
- `defer` — Blind: Story 8.3 comment removed from `ToArchiveGatewayProblem`. Same 11.4 extract as the 403 mapping change.
- `false` — Blind: stale Code Map line pins. Fix would be to edit this spec.
- `medium` — Verification-gap Other: `ToArchiveGatewayProblem` comment says unmapped `commit_failed` keep 422-only handling; 403 now matches `StatusFor` default. Same 11.4 defect as the mapping finding.

## Design Notes

This increment is the epic AC “absent approvals the feature remains unavailable,” not body indexing. A later story after Security/PM sign-off, a new FR if Memories `Text` would hold bodies, and 12.3 content reads can add the real materializer. Do not scaffold it here.

## Verification

**Commands:**
- `dotnet restore Hexalith.Folders.slnx -p:NuGetAudit=false` && `dotnet build Hexalith.Folders.slnx --configuration Debug --no-restore` — 0 errors/warnings
- Direct xUnit v3 host `tests/Hexalith.Folders.Workers.Tests` — pass (project-level `dotnet test` is DW-341)
