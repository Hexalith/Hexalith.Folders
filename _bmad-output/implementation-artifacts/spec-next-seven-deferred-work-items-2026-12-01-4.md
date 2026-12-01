---
title: 'Complete the next seven eligible deferred Folders items (batch 4)'
type: 'chore'
created: '2026-12-01'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
baseline_commit: 'c978f5c104b84633b26978a46bbca2203715d78a'
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Implement seven eligible items from `_bmad-output/implementation-artifacts/deferred-work.md` in priority order (severity order, then ledger order across numbered `DW-*` and legacy `L<line>` entries at baseline `c978f5c104b84633b26978a46bbca2203715d78a`). Implement each item fully in a dedicated subagent and commit each item separately with a Conventional Commit message referencing the item. Skip blocked or no-longer-relevant items with reasons and continue in priority order so seven items are completed in total. Update the deferred-work ledger, run build and test verification, and report completed items and commit hashes, skipped items and reasons, build and test results, and the remaining open deferred-work count.

</frozen-after-approval>

## Implementation Notes

Baseline commit: `c978f5c104b84633b26978a46bbca2203715d78a`. `L` references identify legacy entries by their line number at that baseline. Priority order follows explicit severity (`high`, `medium`), then untagged ledger order across numbered `DW-*` and legacy `L<line>` entries.

### Completed Implementation Commits

| Item | Commit | Summary |
| --- | --- | --- |
| `L2473` | `9c737e4200e1a3d74874c9347e595fff9304d9e0` | Separated active `EntryKeys` from a recency-ordered, bounded `TombstonedEntryKeys` window (`MaxRetainedTombstoneKeys = 64`) in `EventStoreSemanticIndexingBridgeStore`, pruning removed, archived, and legacy tombstoned keys out of `EntryKeys` so `ListFolderAsync` avoids unbounded N+1 loads while preserving recent `Tombstoned` visibility for `FolderIndexingStatusQueryHandler` and point-get reads for `ContextSearchQueryHandler`; added worker/handler tests and refreshed the pending PD10 v2 manifest. |
| `L2813` | `c344777f26741f9f842e36e33dbc6aa62706d61c` | Added per-entity sequence tracking (`LifecycleSequenceNumber`, `PrincipalSequenceNumbers`, `ConfigurationKeySequenceNumbers`) on `FolderTenantAccessProjection` and replaced the coarse `SequenceNumber <= Watermark` drop in `FolderTenantAccessHandler` with deterministic per-entity last-write-wins evaluation preserving legacy JSON backwards compatibility and stale-event protection; added handler/store tests and refreshed the pending PD10 v2 manifest. |
| `L3222` | `4820bd6a3c87624745fd9207687b604e2e8443f0` | Introduced `FolderStateBatchAccumulator` in `FolderStateApply.ApplyBatch` to eliminate O(n²) per-event `ContentPublications`, `FileIdentities`, and sibling `FrozenDictionary` rebuilds and linear max-version scans (completing `L3222` alongside `c3b10792`'s single-read + head-only `MatchesHeadAsync` recheck fix); added parity, scaling, and production context-query tests and refreshed the pending PD10 v2 manifest. |
| `L3370` | `2215a5d83c14733708bdbf2631258ba0e2f3c2ae` | Reconciled `FolderCommandValidator.MaxDisplayNameLength` (128 → 160) with v2 Contracts `FolderMetadata.DisplayName` for `CreateFolder` and `CreateRepositoryBackedFolder`, and forwarded optional `ParentFolderId`, `MetadataClass`, and `CommitWorkspace.AuditMetadataKeys` from `FolderDomainProcessor` through domain requests, commands, validators, events, execution requests, and `FolderState` (`WhenWritingNull` preserving legacy fingerprints and operational integrity digests when omitted); added domain/server tests and refreshed the pending PD10 v2 manifest. |
| `L3517` | `c2b466bfff1a52d28ba33a8ec5072c09899e3865` | Declared internal OTel span tag constants (`AllowedInvariantViolationTag`, `UnknownOutcomeTag`, `UnknownAppendOutcomeTag`, `UnknownAclOutcomeTag`) on `FolderAccessTenantGate`, emitted `Activity.Current?.SetTag` on the unknown `FolderAppendOutcome` and unknown `FolderAccessAclOutcome` fallback arms, added isolated `ActivityListener` unit tests, and refreshed the pending PD10 v2 manifest. |
| `L3521` | `3f4c78c16b0f01872666ecefe6786e5676a6fab2` | Preserved distinct `FolderResultCode.ReplayConflict`, `DisabledTenant`, and `UnknownTenant` mappings in `FolderDomainProcessor.MapOrganizationAclResultCode` instead of collapsing them to `IdempotencyConflict`/`TenantAccessDenied`, added unit, canonical-error-mapper, and `/process` integration tests covering wire rejection codes and OTel tags, and refreshed the pending PD10 v2 manifest. |
| `L3525` | `f034089e7c0b3bfce9c2d4d7e830c53f0e6f6df7` | Added `ProviderAdapterGuards.IsSafeOpaqueValue` validation for `CorrelationId`, `RepositoryBindingId`, `ProviderBindingRef`, and `CredentialReferenceId` across all four GitHub and Forgejo repository create/bind `ValidateBoundary` methods, guarded null `AuthorizationEvidence`/`TargetEvidence`/`TargetEvidence.Metadata` in `GitHubProvider.ValidateBoundary`, sanitized unsafe echoed fields in `ProviderRepositoryCreationResult.Failure` and `ProviderRepositoryBindingResult.Failure`, added cross-provider parity/non-leakage tests, and refreshed the pending PD10 v2 manifest. |
| Review fixes | `ebf61e7448285ba2ec508d83ea866207cdc4996f` | Patched all actionable Blind Hunter findings: preserved legacy principal-removal floor across subsequent events for other principals, fixed legacy disabled-projection lifecycle floor and O(1) sequence-conflict lookup in `FolderTenantAccessHandler`/`FolderTenantAccessProjection`; added accumulator-backed `FolderStateTransitionView` observation for O(n) `WorkspaceContentStateReader`/`WorkspaceContentErasure` folds and extracted shared `FolderFileIdentityState.ApplyInto`; added non-evicting `PendingRemovalEntryKeys` for retryable hard-delete tombstones, fixed legacy tombstone prepend ordering, deduplicated `TombstonedEntryKeys`, and guarded redundant tombstone scans in `EventStoreSemanticIndexingBridgeStore`; normalized empty `AuditMetadataKeys` to `null` in `WorkspaceCommitService` and applied `WorkspaceCommitAuditMetadataKeys` onto `FolderState`; preserved `InvalidTenant`/`ReservedTenant` and added OTel unknown-code tag in `MapOrganizationAclResultCode`; replaced wall-clock 1s test threshold with deterministic linear allocation scaling in `FolderStateBatchApplyTests`; refreshed pending PD10 v2 manifest. |

### Skipped Entries (Priority Order)

| Ledger reference | Disposition |
| --- | --- |
| `DW-329`, `DW-330`, `DW-319`, `DW-343`, `DW-344` (high/medium) | Already resolved in prior landings (`ci.yml` runs `Server.Tests`; `dotnet format whitespace` exits 0; `FolderCanonicalErrorMapper` has live callers; GitHub replay fixtures fixed in `f3337bf0`). |
| `DW-317`, `DW-357` (medium) | Blocked: `DW-317` requires governed OpenAPI Contract Spine revision; `DW-357` requires external `Hexalith.EventStore` freshness policy decision. |
| Remaining 66 untagged `DW-*` entries (`DW-1`–`DW-335`) | Already resolved (`DW-20`, `DW-41`, `DW-233`, `DW-282`, `DW-284`, `DW-291`, `DW-292`), blocked on literal-SHA-256-pinned Contract Spine / parity-contract decisions (`DW-281`, Contract Spine Do-Not-Touch entries), blocked on major backlog stories/external owners/design decisions (`DW-1`–`DW-4`, `DW-59`, `DW-290`, `DW-295`, `DW-335`), or conditional keep-open / cosmetic notes (`DW-5`, `DW-6`, `DW-7`, `DW-24`, `DW-27`, `DW-240`, `DW-263`, `DW-267`, etc.). |
| `L2364`–`L2472`, `L2477`–`L2812`, `L2817`–`L3221`, `L3225`–`L3369`, `L3374`–`L3515` | Already resolved against live codebase (`L2455` [commit `05247925`], `L2558` [live `ForDomain` callers], `L2631` [`Oq2ProblemProjection` + `ClientGenerationTests:1498`], `L2747` [`FoldersApiRouteTelemetry` commit `50a58ac3`], `L3024` [commit `cc0b486d`], `L3035` [commit `2df1253b`], `L3085`/`L3092` [active 1,760-path manifest + `Pd10ConformanceSetTests`], `L3314` [already marked done, commit `5d0e10f5`]), obsolete historical/dirty-tree notes, blocked on external `EventStore`/`Platform`/`Builds`/`Tenants`/`McpCli`/`CiCd`/`AI.Tools` owners (`L2641`–`L2653`, `L2789`–`L2809`, `L2836`–`L2838`, `L2868`, `L2899`–`L2910`, `L3031`, `L3188`–`L3206`, `L3231`–`L3238`, `L3342`–`L3358`, `L3385`–`L3407`, `L3441`, `L3481`, `L3491`), blocked on approval-bound/hash-pinned OQ4/PD6/PD10 governance (`L2663`–`L2685`, `L2723`–`L2743`, `L2857`, `L2973`, `L3306`, `L3310`), blocked on missing upstream identity/design/owner decisions (`L2831` [missing group/role caller claims pipeline], `L2856`, `L2858`, `L3018` [`OrganizationId == ManagedTenantId` is an enforced domain invariant], `L3027`, `L3118`, `L3225`, `L3362`, `L3378`, `L3381`, `L3421`, `L3438`–`L3439`, `L3495`), or opt-in Docker/Aspire/capacity suites (`L2767`, `L3021`, `L3135`, `L3332`). |

## Review Triage Log

One context-free Blind Hunter review covered `c978f5c1..f034089e` (352.33 kB, floor 10) and reported 13 findings:

- **High, patched (Finding 1).** Verified `FolderTenantAccessHandler.GetEffectivePrincipalSequenceNumber` skipped its legacy `UserRemovedFromTenant` floor once `PrincipalSequenceNumbers.Count > 0`; updated it to compute the legacy removal floor across untracked `UserRemovedFromTenant` entries in `ProcessedMessages.Values` independently of `PrincipalSequenceNumbers.Count`, with a two-principal migration regression test.
- **Medium, patched (Finding 2).** Verified `FolderStateApply.ApplyBatch` bypassed `FolderStateBatchAccumulator` when `observe is not null`, leaving `WorkspaceContentStateReader.ReadAsync(..., dispositionReceipt)` O(n²); added `FolderStateTransitionView` and accumulator-backed disposition observation for `WorkspaceContentStateReader`/`WorkspaceContentErasure` with linear-allocation and parity tests.
- **Medium, patched (Finding 3).** Verified `FolderStateBatchAccumulator.ApplyFileIdentity` duplicated file-identity invariant checks from `FolderFileIdentityState.Apply`; extracted shared `FolderFileIdentityState.ApplyInto` as the single source of truth.
- **Medium, split patched & deferred (Finding 4).** Added backwards-compatible non-evicting `PendingRemovalEntryKeys` in `EventStoreSemanticIndexingBridgeStore` so `Retryable == true` hard-delete tombstones are never evicted by completed removals (with regression test); deferred public `ISemanticIndexingBridgeStore.ListFolderAsync` eviction-truncation signaling and beyond-64 duplicate-remove tracking to `deferred-work.md`.
- **Medium, patched (Finding 5).** Fixed `EventStoreSemanticIndexingBridgeStore` to prepend migrated `legacyTombstonedKeys` before existing `TombstonedEntryKeys`, deduplicate `TombstonedEntryKeys` preserving latest order in both `RecordTombstoned` and `GetRetainedTombstoneKeys`, and guard the fallback tombstone scan when `duplicateTombstoneMatches` or `newerTombstoneMatches` already matched in `EntryKeys`, with regression tests.
- **Medium, patched (Finding 6).** Normalized empty `AuditMetadataKeys` (`{ Count: 0 } => null`) in `WorkspaceCommitService` to match `FolderAggregate`/`Fingerprint(CommitWorkspace)`, and added `[JsonIgnore(Condition = WhenWritingNull)] WorkspaceCommitAuditMetadataKeys` to `FolderState` populated on commit events and cleared on folder creation/workspace prepare (leaving `FolderCommandValidator` snake-case syntax compatible with v1 callers while v2 retains strict closed-vocabulary enforcement in `GatewayCommandPayloadTranslator`), with tests.
- **Medium, deferred (Finding 7).** Projecting new `ParentFolderId` and `MetadataClass` onto `FolderListItem` in `FolderListProjection` adds public read-model DTO properties outside L3370's domain-request forwarding scope; deferred to `deferred-work.md`.
- **Medium, split patched & deferred (Finding 8).** Added distinct `InvalidTenant`/`ReservedTenant` mappings and an OTel `hexalith.folders.organization_acl.unknown_result_code` fallback tag in `FolderDomainProcessor.MapOrganizationAclResultCode` with tests; deferred pre-existing untouched `MapOrganizationResultCode(OrganizationProviderBindingResultCode)` (`lines 697-721`) to `deferred-work.md`.
- **Medium, deferred (Finding 9).** Pre-existing missing opaque-field validation, null-evidence guards, and failure `correlationId` sanitization on `ProviderCapabilityDiscoveryRequest`/`ProviderCapabilityDiscoveryResult` outside L3525's repository create/bind scope; deferred to `deferred-work.md`.
- **Medium, deferred (Finding 10).** Pre-existing cross-provider asymmetries (`AuthorizationEvidence.Fingerprint`/`CapturedAt` in `GitHubProvider` and non-empty `RepositoryProfileRef` validation in both providers) outside L3525's four-identifier and null-evidence scope; deferred to `deferred-work.md`.
- **Medium, patched (Finding 11).** Fixed `FolderTenantAccessHandler.GetEffectiveLifecycleSequenceNumber` to preserve `Watermark` as the lifecycle floor for legacy/seeded disabled projections (`Enabled == false`, `Watermark > 0`) and replaced the O(N) `HasConflictingSequenceNumber` scan with an O(1) lazy `HashSet<long>` sequence index on `FolderTenantAccessProjection`, with regression tests.
- **Low, patched (Finding 12).** Replaced the wall-clock `elapsed < 1s` check in `FolderStateBatchApplyTests` with a deterministic 5× linear allocation scaling ratio assertion (`scalingRatio < 10.0`, `< 64 MiB`).
- **False (Finding 13).** Disproved: `tests/Hexalith.Folders.Workers.Tests/EventStoreSemanticIndexingBridgeStoreTests.cs` was a pre-existing modified file (introduced prior to `9c737e42`), `tests/Hexalith.Folders.Workers.Tests` is not a coverage root in `scripts/pd10-v2-coverage-roots.txt`, and `Pd10ConformanceSetTests` passes 21/21 with 0 missing / 0 stale entries.

## Verification

All checks ran on the final code commit (`ebf61e7448285ba2ec508d83ea866207cdc4996f`):

- `dotnet build Hexalith.Folders.CI.slnx -c Release -p:UseNuGetDeps=true --no-restore -warnaserror -m:1 -nr:false`: **Build succeeded, 0 Warning(s), 0 Error(s)**.
- `dotnet format whitespace Hexalith.Folders.CI.slnx --verify-no-changes --no-restore --include ./src/ ./tests/ ./samples/`: **exit 0**.
- `python3 -m pytest -q scripts/tests`: **76 passed, 89 subtests passed**.
- All 15 .NET test projects passed individually (**9,912 passing tests**, 0 failed, 0 errors, 0 skipped; 29 explicit opt-in Not Run across `Hexalith.Folders.Tests` [2], `Hexalith.Folders.AppHost.Tests` [16], and `Hexalith.Folders.Server.Tests` [11]):
  - `Hexalith.Folders.Sample.Tests`: 10/10
  - `Hexalith.Folders.Cli.Tests`: 812/812
  - `Hexalith.Folders.Client.Tests`: 457/457
  - `Hexalith.Folders.Contracts.Tests`: 805/805
  - `Hexalith.Folders.EventStore.Tests`: 231/231
  - `Hexalith.Folders.IntegrationTests`: 889/889
  - `Hexalith.Folders.LoadTests.Tests`: 12/12
  - `Hexalith.Folders.Mcp.Tests`: 760/760
  - `Hexalith.Folders.Testing.Tests`: 154/154
  - `Hexalith.Folders.Tests`: 2,926 passed (2 explicit opt-in Forgejo Not Run)
  - `Hexalith.Folders.UI.Tests`: 558/558
  - `Hexalith.Folders.Workers.Tests`: 216/216
  - `Hexalith.Folders.AppHost.Tests`: 180 passed (16 explicit opt-in AppHost Not Run)
  - `Hexalith.Folders.UI.E2E.Tests`: 64/64
  - `Hexalith.Folders.Server.Tests`: 1,838 passed (11 explicit opt-in Keycloak SPI Not Run)
- After closing 7 implemented items (`L2473`, `L2813`, `L3222`, `L3370`, `L3517`, `L3521`, `L3525`) and recording 5 deferred Blind Hunter review follow-ups, **188 strictly open deferred-work entries** remain in `_bmad-output/implementation-artifacts/deferred-work.md` (66 numbered `DW-*` entries with `status: open`, 111 structured legacy `- source_spec:` entries, and 11 freeform legacy bullets; 201 total without an explicit `status: done` line when including 13 historical `resolved*` entries).
