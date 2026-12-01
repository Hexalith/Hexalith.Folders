---
title: 'Complete the next seven eligible deferred Folders items (batch 3)'
type: 'chore'
created: '2026-12-01'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
baseline_commit: '849d8b08e8dd1f20dbcb351b71e255df3f7ac770'
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Implement seven eligible items from `_bmad-output/implementation-artifacts/deferred-work.md` in priority order (severity order, then ledger order across numbered `DW-*` and legacy `L<line>` entries at baseline `849d8b08e8dd1f20dbcb351b71e255df3f7ac770`). Implement each item fully in a dedicated subagent and commit each item separately with a Conventional Commit message referencing the item. Skip blocked or no-longer-relevant items with reasons and continue in priority order so seven items are completed in total. Update the deferred-work ledger, run build and test verification, and report completed items and commit hashes, skipped items and reasons, build and test results, and the remaining open deferred-work count.

</frozen-after-approval>

## Implementation Notes

Baseline commit: `849d8b08e8dd1f20dbcb351b71e255df3f7ac770`. `L` references identify legacy entries by their line number at that baseline. Priority order follows explicit severity (`high`, `medium`), then untagged ledger order across numbered `DW-*` and legacy `L<line>` entries.

### Completed Implementation Commits

| Item | Commit | Summary |
| --- | --- | --- |
| `DW-259` (`L1669`) | `fcedb1dd3d28a03071d7d81a4d2d7f50646ab0b0` | Registered `OrganizationAclTenantGate` via `AddOrganizationAclTenantGate()` in `FoldersServerHostComposition`, routed `FolderDomainProcessor.ProcessOrganizationAclAsync` through `OrganizationAclTenantGate.HandleAsync` (preserving initialization guards and pre-append `ReauthorizeOrganizationAclMutationAsync`), added unit and no-touch `/process` integration tests, and refreshed the pending PD10 v2 conformance manifest. |
| `DW-280` (`L1801`, also resolves `DW-286` at `L1843`) | `ae7c6b1fff3dc1c517c35ae2e7a1d155438504c7` | Extended `GeneratedClientPostProcessor` to inspect OpenAPI `paths.*.requestBody` schemas and emit nullable CLR types (`int?`/`long?`) with `NullValueHandling.Ignore` for non-required non-enum numeric properties (`ContextIndexSearchRequest.Limit`), regenerated `HexalithFoldersClient.g.cs` and `HexalithFoldersIdempotencyHelpers.g.cs`, added generator/serialization/end-to-end SDK tests preserving `<= 0` validation, and refreshed the pending PD10 v2 manifest. |
| `DW-297` (`L1922`) | `c6438b7a6910666cafe6cee844fa02b0395c94cd` | Introduced additive `RepositoryBindingReplayed` (`IFolderEvent`) with bounded sanitized prior replay evidence, emitted it on `EquivalentExisting` replays in `RepositoryBindingService` and `RepositoryProvisioningProcessManager`, updated `FolderStateApply` (preserving C6 `RepositoryBound` lifecycle transition), `FolderListProjection`, `FolderDomainProcessor` audit classification, known-event registration, and event-evolution inventory, added replay/projection/serialization/wire tests, and refreshed the pending PD10 v2 manifest. |
| `L3369` | `786ea59063a9bbe1381c91acd7a766331e32b8b4` | Capped `FolderAclContract.DeriveAclEntryId` and its `FolderAccessIdempotencyIntent.DeriveAclEntryId` mirror to 128 characters via a deterministic `acl_{sha256_lower_hex}` fallback (68 chars, provably disjoint from valid UTF-8 Base64Url outputs) when encoded length exceeds 128 chars while keeping <= 128-char Base64Url unchanged, added domain/admission/process/HTTP round-trip tests for 128-char `subjectRef` values, and refreshed the pending PD10 v2 manifest. |
| `L3493` | `9a37ff6da43d493714bc5ec4e6f7d5381ebb8371` | Unified `ProcessDecoratedContentBatchAsync` and `ProcessContentBatchAsync` through shared `ExecuteContentBatchAsync` and `ExtractBatchFailureCode` helpers in `FolderDomainProcessor.ContentBatch.cs`, returning clean empty-event `PayloadDomainResult` on all-replayed batches without invoking `contentBatch.Complete()`, skipping inline upload on already-fingerprinted items, enforcing 1:1 staged-change parity on mixed batches, added `WorkspaceContentProductionTests` coverage, and refreshed the pending PD10 v2 manifest. |
| `L3497` | `3128c6321c98da3f2842b603f6c3e43894586952` | Added `ProviderAdapterGuards.IsSafeOpaqueValue(request.IdempotencyKey)` checks to all four GitHub and Forgejo repository creation and binding `ValidateBoundary` methods (failing closed with `ProviderValidationFailed` before replay/target/credential/API access), added symmetric cross-provider parity tests, and refreshed the pending PD10 v2 manifest. |
| `L3501` | `9a8930dea8b7fab5d8509096346c4f483c11d1d6` | Emitted OTel `Activity.Current?.SetTag` tags for unknown `FolderAppendOutcome`, `FolderArchiveAclOutcome`, and `FolderArchivePolicyOutcome` fallbacks in `FolderArchiveTenantGate` and for `TenantAccessOutcome.Allowed` invariant violation, unknown `TenantAccessOutcome`, and unknown `OrganizationAclAppendOutcome` in `OrganizationProviderBindingTenantGate`, added isolated `ActivityListener` tests, and refreshed the pending PD10 v2 manifest. |
| Review fixes | `d5560502742544fa87cbbb67e8b7f0f07243806c` | Patched all actionable Blind Hunter findings: same-batch committed `ContentBinding` replay allowance through `ValidateIngress`, skipping redundant `VerifyUploadAsync` on replayed streamed items, and `initialPolicy` parity check in `ExecuteContentBatchAsync`; unified `RepositoryBindingReplayedEvent` outcome fingerprint with `RepositoryBoundEvent` for concurrent at-least-once safety and added `credential`/`bearer`/`apikey` sensitive markers to `RepositoryBindingReplayed`; added OTel fallback trace tags, competing `ManagedTenantId` `TenantMismatch` rejection, and non-Accepted callback guards in `OrganizationAclTenantGate`; hardened `GeneratedClientPostProcessor` (`allOf`+`enum` exclusion, `oneOf`/`anyOf` nullable numeric, `requestBody` `$ref` validation, bare `[JsonProperty]`/default initializers, ordering before `RequireJsonProperties`) and expanded `ClientGenerationTests`; added null/whitespace and `'|'` delimiter guards to `DeriveAclEntryId` in `FolderAclContract` and `FolderAccessIdempotencyIntent`; refreshed pending PD10 v2 manifest. |

### Skipped Entries (Priority Order)

| Ledger reference | Disposition |
| --- | --- |
| `DW-329`, `DW-330`, `DW-319`, `DW-343`, `DW-344` (high/medium) | Already resolved in prior landings (`ci.yml` + `run_complete_project_tests.py` execute `Hexalith.Folders.Server.Tests`; `dotnet format whitespace` exits 0; `FolderCanonicalErrorMapper` has live callers; GitHub provider replay fixtures fixed in `f3337bf0`). |
| `DW-317`, `DW-357`, `L3435` (medium) | Blocked: `DW-317` requires governed OpenAPI Contract Spine revision; `DW-357` and `L3435` require external `Hexalith.EventStore` ownership/policy decisions. |
| Remaining 66 untagged `DW-*` entries (`DW-1`–`DW-335`, excluding `DW-259`, `DW-280`, `DW-286`, `DW-297`) | Already resolved (`DW-20`, `DW-41`, `DW-233`, `DW-282`, `DW-284`, `DW-291`, `DW-292`), or blocked on Contract Spine Do-Not-Touch (21), major backlog stories/external owners/design decisions (`DW-1`, `DW-2`, `DW-3`, `DW-4`, `DW-59`, `DW-281`, `DW-290`, `DW-295`, `DW-335`), or conditional keep-open / cosmetic notes (23). |
| `L2360`–`L3366`, `L3372`–`L3489` | Already resolved (verified across `L2360`–`L3184`), obsolete historical notes (`L2421`, `L2510`, `L2516`, `L2617`), blocked on external `Hexalith.EventStore` / `Platform` / `Builds` / `Tenants` / `McpCli` / `CiCd` / `AI.Tools` owners (`L2637`–`L2649`, `L2785`–`L2805`, `L2832`–`L2834`, `L2895`–`L2906`, `L3027`, `L3188`–`L3202`, `L3227`–`L3234`, `L3338`–`L3354`, `L3379`–`L3401`, `L3432`, `L3435`, `L3475`, `L3485`), blocked on Contract Spine / PD6 / PD10 hash-pinned governance (`L2669`–`L2681`, `L2719`–`L2739`, `L2853`, `L2969`, `L3020`, `L3081`, `L3088`, `L3302`, `L3306`), blocked on design/schema-versioning/backlog decisions (`L2392`–`L2435`, `L2469`, `L2609`–`L2613`, `L2743`, `L2809`, `L2827`, `L2852`, `L3014`, `L3023`, `L3114`, `L3218` [3x replay half on EventStore Model B], `L3221`, `L3240`–`L3246`, `L3358`, `L3366`, `L3372`, `L3375`, `L3415`, `L3433`, `L3489` [conditional on production Projects activation & `accesscontrol.yaml`/secret naming]), or live opt-in Docker/Aspire/capacity suites (`L2506`, `L2763`, `L3017`, `L3131`, `L3328`). |

## Review Triage Log

One context-free Blind Hunter review covered `849d8b08..9a8930de` (343.7 KiB, floor 10) and reported 14 findings:

- **Medium, patched (Finding 1).** Verified no test expects same-`MessageId` decorated-batch replay to fail at `ValidateIngress`; updated `ProcessDecoratedContentBatchAsync` to allow `existing` when `ContentPublications[itemKey] == existing` and `existing.CommandId` matches `envelope.MessageId` or `itemKey`, while rejecting different-command reuse with `AppendConflict`, and added committed-replay regression tests.
- **Medium, patched (Finding 2).** Skipped redundant `authoritativeContent.VerifyUploadAsync(...)` in `ProcessDecoratedContentBatchAsync` when `initialState.IdempotencyFingerprints.ContainsKey(itemKey)`, with regression test asserting `verifyCalls == 0` and `uploadCalls == 0` on streamed batch replay.
- **Medium, patched (Finding 3).** Passed `initialPolicy` into `ExecuteContentBatchAsync` and rejected with `FolderResultCode.PolicyEvidenceUnavailable` when `finalPolicy.Version != initialPolicy.Version || finalPolicy.Digest != initialPolicy.Digest`, with policy-rotation regression test.
- **High, patched (Finding 4).** Aligned `RepositoryBindingReplayedEvent` `OutcomeFingerprint` discriminator to `"repository_bound"` (matching `RepositoryBoundEvent`) so concurrent at-least-once delivery where one worker commits `RepositoryBound` and a racing worker builds `RepositoryBindingReplayed` under the same `OutcomeIdempotencyKey` resolves to `AlreadyProcessed` instead of `AppendConflict`, with race regression test.
- **Medium, patched (Finding 5).** Expanded `RepositoryBindingReplayed.ContainsSensitiveMarker` to reject `"credential"`, `"bearer"`, and `"apikey"` across both `PriorOperationReference` and `SafeTargetFingerprint` (preserving plain primary record ctor for STJ deserialization with fail-closed `HasValidPriorEvidence` enforcement in fold/projection), with unit tests.
- **Medium, split patched & deferred (Finding 6).** Added OTel fallback trace tags (`AllowedInvariantViolationTag`, `UnknownOutcomeTag`, `UnknownAppendOutcomeTag`) and isolated `ActivityListener` tests to `OrganizationAclTenantGate`; deferred pre-existing untagged fallback arms in untouched `FolderAccessTenantGate.cs:101-111,186-196` to `deferred-work.md`.
- **Medium, patched (Finding 7).** Confirmed no existing test expects silent rebind of a competing non-whitespace `command.ManagedTenantId`; updated `OrganizationAclTenantGate.TryValidateIngress` to reject competing `ManagedTenantId != tenantAccess.TenantId` with `TenantMismatch`, with unit test.
- **Medium, patched (Finding 8).** Guarded `OrganizationAclTenantGate.HandleAsync` so non-null `beforeHandle`/`beforeAppendAsync` results with `Code == OrganizationAclResultCode.Accepted` throw `InvalidOperationException`, with unit tests.
- **False / Medium-deferred split (Finding 9).** Rejected `AddFoldersDomainServices` placement as `false` (`IOrganizationAclRepository` is registered only in `AddFoldersServerHost`, so registering `OrganizationAclTenantGate` in `AddFoldersDomainServices` breaks `ValidateOnBuild = true` on slim hosts); deferred pre-existing `MapOrganizationAclResultCode` (`ReplayConflict`/`DisabledTenant`/`UnknownTenant`) collapsing to `deferred-work.md`.
- **Medium, patched (Finding 10).** Fixed `GeneratedClientPostProcessor.IsNonEnumNumericSchema` with transitive `ContainsEnum` checks across `allOf`/`oneOf`/`anyOf`/`$ref`, added `oneOf`/`anyOf` nullable numeric support, and processed `properties` on `allOf` branches carrying `$ref`.
- **Medium, patched (Finding 11).** Guarded `CollectRequestSchemas` `#/components/requestBodies/` prefix and dictionary lookup, extended `MakeNumericPropertyNullable` regex for bare `[JsonProperty("...")]` and default initializers, and ordered `MakeOptionalNumericRequestPropertiesNullable` before `RequireJsonProperties`.
- **Medium, patched (Finding 12).** Expanded `ClientGenerationTests.OptionalNumericRequestPropertiesAreNullableAndOmitNullOnSerialization` to traverse nested request schemas, `allOf`, `$ref`, `type` arrays, and `oneOf`/`anyOf` nullable numerics, and added targeted `InputValidation` tests.
- **Medium, patched (Finding 13).** Added `ArgumentException.ThrowIfNullOrWhiteSpace` and `'|'` delimiter rejection on all three parameters in both `FolderAclContract.DeriveAclEntryId` and `FolderAccessIdempotencyIntent.DeriveAclEntryId`, with unit tests.
- **Medium, deferred (Finding 14).** Pre-existing missing `IsSafeOpaqueValue` validation on `CorrelationId`/`RepositoryBindingId`/`ProviderBindingRef`/`CredentialReferenceId` in both providers and missing null guards on `AuthorizationEvidence`/`TargetEvidence` in `GitHubProvider.ValidateBoundary` (outside `L3497`'s `IdempotencyKey` scope); deferred to `deferred-work.md`.

## Verification

All checks ran on the final code commit (`d5560502742544fa87cbbb67e8b7f0f07243806c`):

- `dotnet build Hexalith.Folders.CI.slnx -c Release -p:UseNuGetDeps=true --no-restore -warnaserror -m:1 -nr:false`: **Build succeeded, 0 Warning(s), 0 Error(s)**.
- `dotnet format whitespace Hexalith.Folders.CI.slnx --verify-no-changes --no-restore --include ./src/ ./tests/ ./samples/`: **exit 0**.
- `python3 -m pytest -q scripts/tests`: **76 passed, 89 subtests passed**.
- All 15 .NET test projects passed individually (**9,802 passing tests**, 0 failed, 0 errors, 0 skipped; 29 explicit opt-in Not Run across `Hexalith.Folders.Tests` [2], `Hexalith.Folders.AppHost.Tests` [16], and `Hexalith.Folders.Server.Tests` [11]):
  - `Hexalith.Folders.Sample.Tests`: 10/10
  - `Hexalith.Folders.Cli.Tests`: 812/812
  - `Hexalith.Folders.Client.Tests`: 457/457
  - `Hexalith.Folders.Contracts.Tests`: 805/805
  - `Hexalith.Folders.EventStore.Tests`: 231/231
  - `Hexalith.Folders.IntegrationTests`: 889/889
  - `Hexalith.Folders.LoadTests.Tests`: 12/12
  - `Hexalith.Folders.Mcp.Tests`: 760/760
  - `Hexalith.Folders.Testing.Tests`: 154/154
  - `Hexalith.Folders.Tests`: 2,858 passed (2 explicit opt-in Forgejo Not Run)
  - `Hexalith.Folders.UI.Tests`: 558/558
  - `Hexalith.Folders.Workers.Tests`: 210/210
  - `Hexalith.Folders.AppHost.Tests`: 180 passed (16 explicit opt-in AppHost Not Run)
  - `Hexalith.Folders.UI.E2E.Tests`: 64/64
  - `Hexalith.Folders.Server.Tests`: 1,802 passed (11 explicit opt-in Keycloak SPI Not Run)
- After closing 7 implemented items (`DW-259`, `DW-280` [also resolving `DW-286`], `DW-297`, `L3369`, `L3493`, `L3497`, `L3501`) and recording 3 deferred Blind Hunter review follow-ups, **190 strictly open deferred-work entries** remain in `_bmad-output/implementation-artifacts/deferred-work.md` (66 numbered `DW-*` entries with `status: open`, 113 structured legacy `- source_spec:` entries, and 11 freeform legacy bullets; 199 total without an explicit `status: done` line when including 9 historical `resolved*` entries).
