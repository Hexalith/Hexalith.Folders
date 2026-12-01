---
title: 'Complete the next seven eligible deferred Folders items (batch 2)'
type: 'chore'
created: '2026-12-01'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
baseline_commit: 'e0d4cab71c6a51e27b460c4f949011a111b3becd'
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Implement seven eligible items from `_bmad-output/implementation-artifacts/deferred-work.md` in priority order (severity order, then ledger order across numbered `DW-*` and legacy `L<line>` entries at baseline `e0d4cab71c6a51e27b460c4f949011a111b3becd`). Implement each item fully in a dedicated subagent and commit each item separately with a Conventional Commit message referencing the item. Skip blocked or no-longer-relevant items with reasons and continue in priority order so seven items are completed in total. Update the deferred-work ledger, run build and test verification, and report completed items and commit hashes, skipped items and reasons, build and test results, and the remaining open deferred-work count.

</frozen-after-approval>

## Implementation Notes

Baseline commit: `e0d4cab71c6a51e27b460c4f949011a111b3becd`. `L` references identify legacy entries by their line number at that baseline. Priority order follows explicit severity (`high`, `medium`), then untagged ledger order across numbered `DW-*` and legacy `L<line>` entries.

### Completed Implementation Commits

| Item | Commit | Summary |
| --- | --- | --- |
| `DW-76` (`L528`, also resolves `L3244`) | `89372fa6a7aa50e357f48192d13f0af8a8489c24` | Added `workflow_dispatch:`, branch-scoped `concurrency`, job-level `timeout-minutes: 60`, and step-level `timeout-minutes: 15` on `Run contract spine gates` in `.github/workflows/contract-spine.yml`, pinned in `ContractSpineCiGateTests`, and refreshed the pending PD10 v2 conformance manifest. |
| `DW-236` (`L1525`) | `8d565f6664d369d6238ba2c9e67793473b493d09` | Updated `SafetyInvariantGateTests.ReadRequiredFile` to open scanned files with `FileShare.ReadWrite \| FileShare.Delete` and bounded chunked streaming capped at `MaxInputBytes`, routed `SafetyInvariantGateTests.RunnerTests` through `ReadRequiredFile`, added concurrent-handle and exact-size boundary regressions, and refreshed the pending PD10 v2 manifest. |
| `L2922` | `b76e1924ac1299fc0a33e240977e4625d57c474b` | Added `FoldersAspireModule.WithFoldersBoundOwnerQueryAllowlist` wiring `Authentication__BoundOwnerQuery__AllowedQueries__projects` for `Hexalith.Folders.Queries.AuthorizeFolderRead.v1` in AppHost, pinned composition in `FoldersBoundOwnerQueryCompositionTests`, added signed production `/query` HTTP tests exercising real `FolderOwnerReadQueryHandler` in `FolderOwnerReadProductionRouteTests`, and refreshed the pending PD10 v2 manifest. |
| `L3071` | `22866cecd561cfb8fe6fb98d61ea30986c2346a8` | Mapped `ProviderFailureCategory.ProviderRateLimited` to `FolderResultCode.ProviderRateLimited` in `BranchRefPolicyConfigurationService` and `RepositoryBackedFolderCreationService` (aligning all five readiness services and OpenAPI v2 `429` semantics), updated gate/service tests, and refreshed the pending PD10 v2 manifest. |
| `L3087` | `20089b613d62a0b2416f4e065b7ab3d0ea5dd6f0` | Aligned `ForgejoProvider.Operations` operation `IdempotencyKey` validation to `ProviderAdapterGuards.IsSafeOpaqueValue` and `ForgejoProvider` repository replay `PriorOperationReference`/`PriorReconciliationReference` validation to `ProviderAdapterGuards.IsSafeOperationReference` (matching `GitHubProvider`), added cross-provider parity tests, and refreshed the pending PD10 v2 manifest. |
| `L3200` | `a47038bf5b727420788896b18bd46d2fe0e31cb6` | Fixed `FolderDomainProcessor.ProcessContentBatchAsync` to recognize verified `IsNoOp` idempotent item replays, return clean empty-event replay (`PayloadDomainResult`) when all batch items replay without invoking `contentBatch.Complete()`, enforce 1:1 fresh-item parity on mixed batches, added `WorkspaceContentProductionTests` coverage, and refreshed the pending PD10 v2 manifest. |
| `L3467` | `e6927fef764988d4272b39650c795d61947b5353` | Emitted OTel `Activity.Current?.SetTag` tags (`AllowedInvariantViolationTag`, `UnknownOutcomeTag`, `UnknownAppendOutcomeTag`) in `FolderCreateTenantGate`, added isolated `ActivityListener` tests in `FolderCreationTenantEvidenceGateTests`, and refreshed the pending PD10 v2 manifest. |
| Review fixes | `37585afdfbf856ff0918228515b46eac7dd50591` | Patched all 8 actionable Blind Hunter findings: PR-only `cancel-in-progress` and step-vs-job timeout bounds in `contract-spine.yml`/`ContractSpineCiGateTests`; `ParseSafetyJson` + UTF-8 BOM/write-handle share tests in `SafetyInvariantGateTests`; pass-2 staleness handling (`Unavailable`) in `FolderOwnerReadQueryHandler`, expanded `FolderOwnerReadProductionRouteTests`, and `Run`+`Publish` modes in `FoldersBoundOwnerQueryCompositionTests`; full 13-case branch-ref readiness matrix; 512/128-char, `://`, and operation-level prior-reference guard boundary tests; `Enum.IsDefined` guard and `fresh-then-replayed`/`change`/`remove` batch replay tests; `UnknownAclOutcomeTag`, leak-safe `StartIsolatedActivity`, and `MapAppendOutcome` null-guard tests; refreshed pending PD10 v2 manifest. |

### Skipped Entries (Priority Order)

| Ledger reference | Disposition |
| --- | --- |
| `DW-329`, `DW-330`, `DW-319`, `DW-343`, `DW-344` (high/medium) | Already resolved in prior landings (confirmed in `spec-next-seven-deferred-work-items-2026-12-01.md`). |
| `DW-317`, `DW-357` (medium) | Blocked: `DW-317` requires governed OpenAPI Contract Spine revision; `DW-357` requires cross-owner freshness policy with external `Hexalith.EventStore`. |
| Remaining 70 untagged `DW-*` entries (`DW-1`–`DW-335`, excluding `DW-76`, `DW-236`) | Already resolved, cosmetic/no-op (`DW-263` already fails closed via exact `HashSet`), or blocked on Contract Spine Do-Not-Touch, backlog stories (11.10/4.18/11.15/12.5/12.6), external owners, or conditional keep-open decisions. |
| `L2357`–`L2761` | Already audited/skipped in `spec-next-seven-deferred-work-items-2026-12-01.md` (already resolved, obsolete, or blocked on external owners/backlog stories/hash-pinned governance). |
| `L2783`–`L2803`, `L2830`, `L2832` | External owner (`Hexalith.EventStore`): shared-source roster/capture, named-projection dispatch, `HumanAuthorityReceiptCodec` skew window, and `SubmitCommandResponse` replay flag. |
| `L2807` | Blocked on design decision: `FolderTenantAccessHandler` intentionally drops `sequence <= Watermark` and is pinned by `FolderTenantAccessHandlerTests.OutOfOrderDeliveryShouldNotAdvanceProjectionOrMarkMalformed`. |
| `L2825` | Blocked on upstream auth/claim contract: no caller (`ITenantContextAccessor`, `LayeredFolderAuthorizationContext`, `FolderPermissionEvidenceRequest`, `EffectivePermissionsQuery`) supplies group, role, or delegated-service memberships. |
| `L2826`, `L2852`, `L2944`, `L3016`, `L3027`, `L3075`, `L3082`, `L3099`, `L3176` | Already resolved in codebase: `DaprOrganizationStreamSequenceReader` uses `INativeSourceMetadataReader`; `Hexalith.Folders.EventStore` references `EventStoreExtensions` (not domain `Hexalith.Folders`); `upload-artifact` workflow assertion removed (`d27487f4`); `Pd10V2CandidateCompatibilitySeam` passes `AuthorizedFolderId`/`AuthorizationWatermark` (`cc0b486d`); `InProcessRejectionPropagatingGatewayClient` guards null event lists/elements (`2df1253b`); all 4 helper paths are in `scripts/pd10-v2-story-owned-paths.txt` and active manifest; `Hexalith.Folders.Tests` runs in CI; `AppHost.Tests.csproj` guards `Tenants` `ProjectReference` under `UseNuGetDeps=true`. |
| `L2850`, `L2851`, `L2862`, `L2893`–`L2904`, `L2965` | Blocked on external/owner decisions: A6b action-baseline ruling (`L2850`), approval-bound G4 matrix (`L2851`), EventStore Model B head seam (`L2862`), external Platform/Builds Story 1.17 qualification (`L2893`–`L2904`), Contract Spine owner decision (`L2965`). |
| `L3010`, `L3013`, `L3019`, `L3023` | Blocked: production durable projections enforce `OrganizationId == ManagedTenantId` (`L3010`); `FolderDurabilityAcceptanceTests` requires live opt-in Docker/Keycloak/Aspire stack to verify (`L3013`); cleanup eligibility belongs to Story 4.22 (`L3019`); `DaprDomainQueryInvoker` lives in external `Hexalith.EventStore` (`L3023`). |
| `L3106`, `L3123`, `L3180`–`L3194`, `L3208`–`L3236`, `L3290`–`L3463` | Blocked on versioned-fingerprint decision (`L3106`), hosted latency probe (`L3123`), external Platform/Tenants/McpCli/EventStore owners (`L3180`–`L3194`, `L3208`, `L3217`–`L3224`, `L3326`–`L3342`, `L3367`–`L3389`, `L3420`–`L3423`, `L3463`), checkpoint schema versioning (`L3211`), PD6 relock (`L3290`, `L3294`), deployment capacity inputs (`L3316`), breaking contract/schema expansions (`L3346`, `L3354`, `L3357`, `L3403`), or multi-query split features (`L3360`, `L3363`). |
| `L3244` | Subsumed and closed alongside `DW-76` (`89372fa6`). |

## Review Triage Log

One context-free Blind Hunter review covered `e0d4cab7..e6927fef` (115.87 KiB, floor 10) and reported 12 findings:

- **Medium, deferred (Finding 1).** Production EventStore deployment parity (`deploy/dapr/production/sidecar-config-bindings.yaml`) lacks `Authentication__BoundOwnerQuery__AllowedQueries__projects` and the companion `Authentication:BoundStreamRead:PublicKeys:projects` secret binding; deferred to `deferred-work.md` for production Projects activation.
- **Medium, deferred (Finding 2).** Pre-existing `ProcessDecoratedContentBatchAsync` (`FolderDomainProcessor.ContentBatch.cs:245-248`) exits on the first non-`IsSuccess` item if `ValidateIngress` ever passes for an already-appended item; deferred to `deferred-work.md`.
- **Medium, patched (Finding 3).** Added `&& Enum.IsDefined(failureCode)` to `Enum.TryParse<FolderResultCode>` in `FolderDomainProcessor.ContentBatch.cs:389` and added `fresh-then-replayed` and `change`/`remove` batch-replay tests in `WorkspaceContentProductionTests.cs`.
- **Medium, deferred (Finding 4).** Pre-existing missing `IdempotencyKey` validation in `GitHubProvider.cs` and `ForgejoProvider.cs` repository create/bind `ValidateBoundary`; deferred to `deferred-work.md`.
- **Medium, patched (Finding 5).** Added exact `512`-char `IdempotencyKey` accept, `"://"` reject, exact `128`-char `PriorOperationReference`/`PriorReconciliationReference` accept, `KnownFailure` prior-reference reject, and operation-level `IsOperationAdmissionWellFormed` tests across both GitHub and Forgejo provider test suites.
- **Medium, split patched & deferred (Finding 6).** Added `UnknownAclOutcomeTag` on `FolderCreateTenantGate.EvaluateAcl`'s unknown `_` arm with isolated `ActivityListener` tests; deferred pre-existing untagged fallback arms in `FolderArchiveTenantGate.cs:148` and `OrganizationProviderBindingTenantGate.cs:97,107` to `deferred-work.md`.
- **Low/Medium, split patched & rejected (Finding 7).** Expanded `FolderBranchRefPolicyConfigurationServiceTests` readiness failure matrix to all 13 cases matching `FolderRepositoryBackedCreationGateTests`; rejected consolidating the five pre-existing `MapReadiness` copies as non-bug refactoring outside scope.
- **Low/Contextual, cleaned up with Finding 9 (Finding 8).** Retained `ContractSpineCiGateTests` coverage of Folders-owned `contract-spine.yml` (Folders has not adopted `Hexalith.CiCd` and `ContractSpineCiGateTests` already tests this workflow), removed redundant `.ShouldBeGreaterThan(0)` assertions, and asserted every gate step's `timeout-minutes <= jobTimeoutMinutes`.
- **Medium, patched (Finding 9).** Scoped `concurrency.cancel-in-progress` in `.github/workflows/contract-spine.yml` to `${{ github.event_name == 'pull_request' }}` so protected-branch pushes and manual dispatches are not cancelled, and pinned that expression in `ContractSpineCiGateTests`.
- **Medium, patched (Finding 10).** Switched `SafetyInvariantGateTests.RunnerTests.cs:93` to `ParseSafetyJson(ReadRequiredFile(report))` and added UTF-8 BOM exact-size boundary and concurrent `FileAccess.Write, FileShare.Read` tests in `SafetyInvariantGateTests.InputTests.cs`.
- **Medium, patched (Finding 11).** Fixed pass-2 staleness handling (`final.Decision.FreshnessClass == "stale"`) in `FolderOwnerReadQueryHandler.cs:43` to return `FolderOwnerReadOutcome.Unavailable`, added pass-2 stale/denied and check-count assertions in `FolderOwnerReadProductionRouteTests.cs`, and evaluated both `DistributedApplicationOperation.Run` and `Publish` in `FoldersBoundOwnerQueryCompositionTests.cs`.
- **Medium, patched (Finding 12).** Wrapped `StartIsolatedActivity()` in `FolderCreationTenantEvidenceGateTests.cs` with `try/catch` disposal to prevent global `ActivityListener` leaks on failure, and added `FolderCreateTenantGate.MapAppendOutcome` null-guard unit tests.

## Verification

All checks ran on the final code commit (`37585afdfbf856ff0918228515b46eac7dd50591`):

- `dotnet build Hexalith.Folders.CI.slnx -c Release -p:UseNuGetDeps=true --no-restore -warnaserror -m:1 -nr:false`: **Build succeeded, 0 Warning(s), 0 Error(s)**.
- `dotnet format whitespace Hexalith.Folders.CI.slnx --verify-no-changes --no-restore --include ./src/ ./tests/ ./samples/`: **exit 0**.
- `python3 -m pytest -q scripts/tests`: **76 passed, 89 subtests passed**.
- All 15 .NET test projects passed individually (**9,612 passing tests**, 0 failed, 0 errors, 0 skipped; 29 explicit opt-in Not Run across `Hexalith.Folders.Tests` [2], `Hexalith.Folders.AppHost.Tests` [16], and `Hexalith.Folders.Server.Tests` [11]):
  - `Hexalith.Folders.Sample.Tests`: 10/10
  - `Hexalith.Folders.Cli.Tests`: 812/812
  - `Hexalith.Folders.Client.Tests`: 447/447
  - `Hexalith.Folders.Contracts.Tests`: 805/805
  - `Hexalith.Folders.EventStore.Tests`: 218/218
  - `Hexalith.Folders.IntegrationTests`: 888/888
  - `Hexalith.Folders.LoadTests.Tests`: 12/12
  - `Hexalith.Folders.Mcp.Tests`: 760/760
  - `Hexalith.Folders.Testing.Tests`: 154/154
  - `Hexalith.Folders.Tests`: 2,745 passed (2 explicit opt-in Forgejo Not Run)
  - `Hexalith.Folders.UI.Tests`: 558/558
  - `Hexalith.Folders.Workers.Tests`: 208/208
  - `Hexalith.Folders.AppHost.Tests`: 180 passed (16 explicit opt-in AppHost Not Run)
  - `Hexalith.Folders.UI.E2E.Tests`: 64/64
  - `Hexalith.Folders.Server.Tests`: 1,751 passed (11 explicit opt-in Keycloak SPI Not Run)
- After closing 7 implemented items (`DW-76` [also resolving `L3244`], `DW-236`, `L2922`, `L3071`, `L3087`, `L3200`, `L3467`) and recording 4 deferred Blind Hunter review follow-ups, **195 strictly open deferred-work entries** remain in `_bmad-output/implementation-artifacts/deferred-work.md` (70 numbered `DW-*` entries with `status: open`, 114 structured legacy `- source_spec:` entries, and 11 freeform legacy bullets; 208 total without an explicit `status: done` line when including 13 historical `resolved*` entries).
