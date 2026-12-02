---
title: 'Complete the next ten eligible deferred Folders items (2026-12-01)'
type: 'chore'
created: '2026-12-01'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
baseline_commit: '564a2ed03f5513b83b83114cfc7bbf6a18a661d2'
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Implement ten eligible items from `_bmad-output/implementation-artifacts/deferred-work.md` in priority order (severity order, then ledger order across numbered `DW-*` and legacy `L<line>` entries at baseline `564a2ed03f5513b83b83114cfc7bbf6a18a661d2`). Implement each item fully in a dedicated subagent and commit each item separately with a Conventional Commit message referencing the item. Skip blocked or no-longer-relevant items with reasons and continue in priority order so ten items are completed in total. Update the deferred-work ledger, run review and full build/test verification, and report completed items and commit hashes, skipped items and reasons, build and test results, and the remaining open deferred-work count.

</frozen-after-approval>

## Implementation Notes

Baseline commit: `564a2ed03f5513b83b83114cfc7bbf6a18a661d2`. `L` references identify legacy entries by their line number at that baseline. Priority order follows explicit severity (`high`, `medium`), then untagged ledger order across numbered `DW-*` and legacy `L<line>` entries.

### Completed Implementation Commits

| Item | Commit | Summary |
| --- | --- | --- |
| `DW-263` (`L1696`) | `f4200612fea96d2338e1b94b3ed57902eeba5460` | Added compiled canonical lower-snake-case regex `OrganizationAclAction.HasValidSyntax` and Unicode control/invisible-format guard `ContainsDisallowedControlOrFormatCharacters`, routed control/invisible-character action inputs to `OrganizationAclResultCode.MalformedEvidence` in `OrganizationAclCommandValidator` while preserving `UnsupportedAction` for well-formed unknown tokens, added unit tests, and refreshed the PD10 manifest. |
| `DW-267` (`L1721`) | `186fb9af7829d2b296e939a657a96878bcbfa951` | Enforced handler-level count and payload-byte ceilings (`OpsConsoleDiagnosticBounds`, `ProviderSupportEvidenceQueryHandler`) and added `BoundedDiagnosticReadBoundaryTests` + `LayeredFolderAuthorizationServiceTests` + handler bounds tests proving bounded sizes/counts and zero touches across all 10 provider, repository, file, and workspace DI seams on allowed and denied bounded diagnostic reads; refreshed the PD10 manifest. |
| `DW-295` (`L1909`) | `da0192e3f68e34ee6e80b0344c64a327e3295e58` | Added optional `ProviderIdempotencyAdmission?` seam on `BindRepositoryRequest`, enforced fail-closed `ValidateIdempotencyAdmission` (`null`/mismatched fingerprint -> `MalformedEvidence`, `Expired` -> `IdempotencyKeyExpired`, `Conflict` -> `IdempotencyConflict`) in `RepositoryBindingService.BindAsync` before repository/readiness/provider access, introduced `IRepositoryBindingIdempotencyAdmissionResolver` in `FolderDomainProcessor`, hardened `RepositoryProvisioningProcessManager`, added unit/worker/`/process` tests, and refreshed the PD10 manifest. |
| `L3250` | `68cb1aca4acfe0e360eade7a88f46c9be3b28bbe` | Updated Stories 5.13 and 5.14 in `_bmad-output/planning-artifacts/epics.md` to cite `docs/contract/mcpcli-folders-operation-declarations.md` and record Given/When/Then acceptance criteria for all 13 command payload translations, schema discriminators, `auditMetadataKeys` uniqueness, `C08`/`C13` wire-type `effect` derivation, `Q13`/`Q35` reserved-actor derivation, and `Q32` `ReadFileRange` `endOffset` window validation without touching NFR1–NFR73. |
| `L3316` | `48655cb997dc86ff59915a46e971f1dd566e18af` | Enabled `UseStaticWebAssets()` across `AspireConsoleHostFixture` and `PopulatedConsoleHostFixture`, awaited `BlazorCircuit.GotoAndWaitForFirstRenderAsync` across UI E2E suites to eliminate hydration races, bounded test-host shutdown timeout, added `ConsoleStaticWebAssetsRegressionTests`, updated E2E/accessibility docs and NFR65/NFR68/NFR69 notes (preserving PRD hashes), and refreshed the PD10 manifest. |
| `L3543` | `06318a78567478258ac42537f9af1984330be200` | Added `SemanticIndexingBridgeFolderListing` and backwards-compatible `ISemanticIndexingBridgeReadModel.ListFolderWithMetadataAsync`, persisted `HasEvictedTombstones`, `MaxEvictedTombstoneSequence`, and bounded `TombstonedEntrySequences` (<= 64) on `SemanticIndexingBridgeFolderIndex`, surfaced tombstone-eviction truncation in `FolderIndexingStatusQueryHandler`, guarded `ApplyRemoveFileEventAsync` against phantom writes beyond 64, added worker/handler/gateway tests, and refreshed the PD10 manifest. |
| `L3547` | `f24d10b1170e5b2bd1fc04e1c5ccb312c20b7506` | Added optional `ParentFolderId` and `MetadataClass` `init` properties (`[JsonIgnore(Condition = WhenWritingNull)]`) to `FolderListItem` and projected them in `FolderListProjection` for `FolderCreated` and `RepositoryBindingRequested`, added deterministic replay and JSON compatibility tests, and refreshed the PD10 manifest. |
| `L3551` | `53fbe61295e3a2ce868c49bfc4856d6bd33a9b1d` | Preserved distinct `ReplayConflict`, `InvalidTenant`, `ReservedTenant`, `UnknownTenant`, `DisabledTenant`, `TenantMismatch`, and `TenantAccessDenied` mappings in `FolderDomainProcessor.MapOrganizationResultCode`, emitted OTel tag `hexalith.folders.organization_provider_binding.unknown_result_code` on unknown fallback codes, added unit/mapper/OTel/`/process` tests, and refreshed the PD10 manifest. |
| `L3555` | `ae71fc29e95d2d73b02cf71f1ab381c62081fbf8` | Validated opaque boundary fields and reserved tenant in both `GitHubProvider` and `ForgejoProvider` `ValidateBoundary(ProviderCapabilityDiscoveryRequest)`, guarded null `AuthorizationEvidence`/`TargetEvidence`/`TargetEvidence.Metadata` and `AuthorizationEvidence.Fingerprint` in `GitHubProvider`, sanitized `correlationId` in `ProviderCapabilityDiscoveryResult.Failure` (preserving `"correlation_unavailable"` fallback), added cross-provider parity tests, and refreshed the PD10 manifest. |
| `L3559` | `03ed6c63bacb7612f9380c9094e85b697e8fe4ff` | Converted `GitHubProvider` repository create/bind `ValidateBoundary` overloads to instance methods using `_timeProvider` (`MaximumAuthorizationAge = 5m`) to validate `AuthorizationEvidence.Fingerprint` and `AuthorizationEvidence.CapturedAt`, added non-empty `RepositoryProfileRef` `IsSafeOpaqueValue` validation to both `GitHubProvider` and `ForgejoProvider` repository creation `ValidateBoundary`, aligned test clocks to `FixedTimeProvider`, added cross-provider parity tests, and refreshed the PD10 manifest. |
| Review fixes | `b8c7ada9181f46a406b95f2ad76092130a667dae` | Patched all 8 actionable Blind Hunter findings: cleared misaligned `NextCursor` on truncation and added zero-buffer `BoundedByteCountingStream` full-payload sizing in `ProviderSupportEvidenceQueryHandler`; migrated new warning logs to source-generated `[LoggerMessage]` methods across 3 handlers; made `IRepositoryBindingIdempotencyAdmissionResolver` async (`ResolveAsync` with `CancellationToken`) and mapped resolver faults to `IdempotencyUnavailable`; added upfront `EquivalentReplay` prior-outcome validation in `RepositoryBindingService`; guarded overflowing legacy tombstone keys and restored direct-hit return-value parity in `EventStoreSemanticIndexingBridgeStore`; detected unpaired UTF-16 surrogates and non-ASCII separators in `OrganizationAclAction`; guarded whitespace-only `MetadataClass` in `FolderListProjection`; detached `page.Response` and added `InteractiveConsoleHostFixture` coverage in `ConsoleStaticWebAssetsRegressionTests`; added explicit-null and C10 inline byte-limit ACs in `epics.md`; refreshed the PD10 manifest. |
| E2E doc lockstep | `678af4b69e9b0bcd0d2b2f3082defff3a812b119` | Synced `docs/operations/e2e-ci-gates.md`, `tests/Hexalith.Folders.UI.E2E.Tests/README.md`, and `tests/README.md` from 66 (Smoke 11) to 67 (Smoke 12) following the review-fix addition of `InteractiveConsoleHostFixture` coverage in `ConsoleStaticWebAssetsRegressionTests`. |

### Skipped Entries (Priority Order)

| Ledger reference | Disposition |
| --- | --- |
| `DW-329`, `DW-330`, `DW-319`, `DW-343`, `DW-344` (high/medium) | Already resolved in prior landings (`ci.yml` runs `Server.Tests`; `dotnet format whitespace` exits 0; `FolderCanonicalErrorMapper` has live callers; GitHub provider replay fixtures fixed in `f3337bf0`). |
| `DW-317`, `DW-357` (medium) | Blocked: `DW-317` requires governed OpenAPI Contract Spine revision; `DW-357` requires external `Hexalith.EventStore` freshness policy decision. |
| Remaining 63 untagged `DW-*` entries (`DW-1`–`DW-335`) | Already resolved (`DW-20`, `DW-41`, `DW-233`, `DW-282`, `DW-284`, `DW-291`, `DW-292`), blocked on literal-SHA-256-pinned Contract Spine / parity-contract / PD10 governance (`DW-38`, `DW-39`, `DW-40`, `DW-56`, `DW-57`, `DW-117`–`DW-158`, `DW-179`, `DW-281`), blocked on backlog stories / external owners / design decisions (`DW-1`–`DW-4`, `DW-59`, `DW-61` [sync `IFolderRepository`], `DW-256` [explicit `Keep open`], `DW-290`, `DW-335` [`Hexalith.CiCd`-owned]), or conditional keep-open / deliberate guardrail notes (`DW-5`, `DW-6`, `DW-7`, `DW-24`, `DW-27`, `DW-37`, `DW-58`, `DW-77`, `DW-89`, `DW-91`, `DW-103`, `DW-166`–`DW-173`, `DW-184`, `DW-227`, `DW-235`, `DW-240`). |
| `L2364`–`L3249`, `L3254`–`L3315`, `L3320`–`L3542` | Already resolved against live codebase (`L2364`, `L2368`, `L2415`, `L2419`, `L2427`, `L2455`, `L2560`, `L2603`–`L2611`, `L2633`, `L2665`, `L2693`–`L2705`, `L2721`, `L2749`, `L2759`, `L2836`, `L2876`, `L3028`, `L3039`, `L3089`, `L3096`, `L3115`), obsolete historical dirty-tree notes (`L2404`, `L2425`, `L2516`, `L2522`, `L2556`, `L2623`), blocked on external `EventStore` / `Platform` / `Builds` / `Tenants` / `McpCli` / `CiCd` / `AI.Tools` owners (`L2643`–`L2655`, `L2791`–`L2811`, `L2840`–`L2842`, `L2872`, `L2903`–`L2956`, `L3035`, `L3192`–`L3210`, `L3237`–`L3244`, `L3256` [includes external EventStore issue], `L3348`–`L3364`, `L3393`–`L3415`, `L3446`, `L3449`, `L3489`, `L3499`), blocked on approval-bound / hash-pinned OQ4 / PD6 / PD10 / Story 1.17 governance (`L2675`–`L2687`, `L2725`–`L2745`, `L2861`, `L2977`, `L3312`), blocked on Story 12.6 / Story 4.22 / backlog / design / owner decisions (`L2384`–`L2400`, `L2431`, `L2435`, `L2439` [aggregate defense-in-depth dual-check], `L2512`, `L2615`–`L2619`, `L2835`, `L2860`, `L2862`, `L3022` [enforced `OrganizationId == ManagedTenantId` domain invariant], `L3031`, `L3122`, `L3231`, `L3368`/`L3447`, `L3386` [unresolved `HXF-MCP-001 vs V06`], `L3389` [missing durable projections & Q16 convention], `L3429`, `L3503`), or live opt-in Docker/Aspire/capacity suites (`L2769`, `L3025`, `L3139`, `L3338`). |

## Review Triage Log

One context-free Blind Hunter review covered `564a2ed0..3c3a14bd` (499.22 KiB, floor 10) and reported 12 findings:

- **Medium, deferred (Finding 1).** Pre-existing cross-provider asymmetry: `GitHubProvider.ValidateBoundary(ProviderCapabilityDiscoveryRequest)` does not validate `AuthorizationEvidence.CapturedAt`, and none of the three `GitHubProvider.ValidateBoundary` overloads validate `TargetEvidence.ObservedAt > now`; outside L3555/L3559 scope and deferred to `deferred-work.md`.
- **Medium, split patched & deferred (Finding 2).** Converted new `IRepositoryBindingIdempotencyAdmissionResolver` to async `ResolveAsync(..., CancellationToken)` and mapped non-cancellation resolver faults in `FolderDomainProcessor.ProcessBindRepositoryAsync` to `FolderResultCode.IdempotencyUnavailable` (503) instead of `MalformedEvidence` (400), with tests; deferred production EventStore-backed implementation/DI registration to Story 12.6 in `deferred-work.md`.
- **Medium, patched (Finding 3).** Added upfront `IsReplayEvidenceWellFormed` validation for `ProviderIdempotencyDisposition.EquivalentReplay` inside `RepositoryBindingService.ValidateIdempotencyAdmission` (matching `GitHubProvider`/`ForgejoProvider` per-disposition rules) so malformed replay admissions fail closed with `MalformedEvidence` before repository/readiness/provider access, with 12 regression cases.
- **Medium, patched (Finding 4).** Added `GetOverflowingTombstoneKeys(MaxRetainedTombstoneKeys)` scan in `EventStoreSemanticIndexingBridgeStore.ApplyRemoveFileEventAsync` when `HasOverflowingTombstoneKeys` is true, preventing phantom writes on legacy overflowing folder indexes, with regression test against `overflowingLegacyJson`.
- **Medium, split patched & deferred (Finding 5).** Restored direct evicted-tombstone hit return-value parity in `EventStoreSemanticIndexingBridgeStore.ApplyRemoveFileEventAsync` (appending `duplicateTombstoneMatches`/`newerTombstoneMatches` to `updated` while still suppressing phantom writes and index churn); deferred re-resolving legacy sequences inside optimistic-concurrency retries of sync `ReadModelWritePolicy.UpdateAsync` to `deferred-work.md`.
- **High, patched (Finding 6).** Cleared `nextCursor` to `null` when `ProviderSupportEvidenceQueryHandler` truncates overproduced items (`rawItems.Count > effectiveLimit`) so misaligned cursors cannot skip items, and sized the full response payload via zero-buffer `BoundedByteCountingStream` inside `try/catch`, with unit tests.
- **Medium, patched (Finding 7).** Replaced direct `_logger.LogWarning(...)` calls added in `FolderScopedDiagnosticsQueryHandler`, `TenantScopedDiagnosticsQueryHandler`, and `ProviderSupportEvidenceQueryHandler` with source-generated `private static partial void` `[LoggerMessage]` methods.
- **Medium, split patched & deferred (Finding 8).** Upgraded `OrganizationAclAction.ContainsDisallowedControlOrFormatCharacters` to single-pass `Rune.TryGetRuneAt` rejecting unpaired UTF-16 surrogates, Unicode line/paragraph separators, and non-ASCII space separators (with unit tests); deferred parallel `FolderAccessAction`/`FolderCommandValidator` hardening to `deferred-work.md`.
- **Split false & deferred (Finding 9).** Rejected `TenantMismatch` 400 (`FolderCanonicalErrorMapper` intentionally maps `TenantMismatch` to 400 `validation_error`, matching `MapOrganizationAclResultCode`) and unreachable `Accepted`/`AlreadyApplied` arms as `false`; deferred pre-existing `DuplicateConflict`/`UnsupportedProviderKind` granularity evaluation to `deferred-work.md`.
- **Low/Medium, patched (Finding 10).** Added concise AC clauses to Stories 5.13 and 5.14 in `_bmad-output/planning-artifacts/epics.md` for explicit JSON `null` rejection on non-`byteLength` optional CLR properties and `C10` decoded inline byte limit (`<= 262144`), leaving `L3256`'s 5.10/5.11/EventStore obligations distinct and NFR1–NFR73 untouched.
- **Medium, patched (Finding 11).** Detached `page.Response -= OnResponse` cleanly inside `try/finally` after `LoadState.Load` and added `InteractiveConsoleHostFixture` coverage in `ConsoleStaticWebAssetsRegressionTests`, then synced the 67-test E2E doc lockstep (`678af4b6`).
- **Low/Medium, split patched & deferred (Finding 12).** Normalized whitespace-only `MetadataClass` in `FolderListProjection` (preserving prior valid classifications on `RepositoryBindingRequested`) with regression test; deferred wiring `FolderListItem.ParentFolderId`/`MetadataClass` into public folder list query responses to `deferred-work.md`.

## Verification

All checks ran on the final verified code/docs state (`b8c7ada9181f46a406b95f2ad76092130a667dae` + `678af4b69e9b0bcd0d2b2f3082defff3a812b119`):

- `dotnet build Hexalith.Folders.CI.slnx -c Release -p:UseNuGetDeps=true --no-restore -warnaserror -m:1 -nr:false`: **Build succeeded, 0 Warning(s), 0 Error(s)**.
- `dotnet format whitespace Hexalith.Folders.CI.slnx --verify-no-changes --no-restore --include ./src/ ./tests/ ./samples/`: **exit 0**.
- `python3 -m pytest -q scripts/tests`: **7 passed, 13 subtests passed**.
- All 15 .NET test projects passed individually (**10,017 passing tests**, 0 failed, 0 errors, 0 skipped; 29 explicit opt-in Not Run across `Hexalith.Folders.Tests` [2], `Hexalith.Folders.AppHost.Tests` [16], and `Hexalith.Folders.Server.Tests` [11]):
  - `Hexalith.Folders.Sample.Tests`: 10/10
  - `Hexalith.Folders.Cli.Tests`: 812/812
  - `Hexalith.Folders.Client.Tests`: 457/457
  - `Hexalith.Folders.Contracts.Tests`: 718/718 (re-verified green after `678af4b6` 67-test E2E doc lockstep; `ConsumerDocsConformanceTests` 34/34, `Pd10ConformanceSetTests` 21/21)
  - `Hexalith.Folders.EventStore.Tests`: 231/231
  - `Hexalith.Folders.IntegrationTests`: 889/889
  - `Hexalith.Folders.LoadTests.Tests`: 12/12
  - `Hexalith.Folders.Mcp.Tests`: 760/760
  - `Hexalith.Folders.Testing.Tests`: 154/154
  - `Hexalith.Folders.Tests`: 3,043 passed (2 explicit opt-in Forgejo Not Run)
  - `Hexalith.Folders.UI.Tests`: 558/558
  - `Hexalith.Folders.Workers.Tests`: 224/224
  - `Hexalith.Folders.AppHost.Tests`: 180 passed (16 explicit opt-in AppHost Not Run)
  - `Hexalith.Folders.UI.E2E.Tests`: 67/67
  - `Hexalith.Folders.Server.Tests`: 1,902 passed (11 explicit opt-in Keycloak SPI Not Run)
- After closing 10 verified items (`DW-263`, `DW-267`, `DW-295`, `L3250`, `L3316`, `L3543`, `L3547`, `L3551`, `L3555`, `L3559`) and recording 6 deferred Blind Hunter review follow-ups, **183 strictly open deferred-work entries** remain in `_bmad-output/implementation-artifacts/deferred-work.md` (63 numbered `DW-*` entries with `status: open`, 109 structured `- source_spec:` entries, and 11 freeform legacy bullets; plus 2 historical `Resolved` entries without an explicit `status: done` line).
