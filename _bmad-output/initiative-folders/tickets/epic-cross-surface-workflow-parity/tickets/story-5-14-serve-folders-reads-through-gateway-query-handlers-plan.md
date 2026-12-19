---
ticket: 14
status: built
type: "bugfix"
baseline_revision: "65a0291b25fb3697fef2f5f949f82486036ae833"
review: "quick"
review_source: "pinned"
lenses_ran:
  - quick
blocked_at: "2026-12-19"
blocked_reason: "11 include/replace queries deferred in deferred-work.md (5 live file-context and 6 residual InMemory queries), Q13/Q35 reserved-actor McpCli routing gap, pending Platform/EventStore Gateway query-authority enrollment and query-ingress fixes, plus open prerequisites 5.13, 12.2, 12.3, and DEC-A8-HOLD."
---

# Story 5.14 · Serve Folders reads through Gateway query handlers

## Intent

Every agent-eligible Folders read served by a registered Gateway query handler with metadata-only results.

## Canonical acceptance criteria

**Given** each eligible decorated Query sent by McpCli through the Gateway
**When** it is dispatched
**Then** a registered `IDomainQueryHandler` serves it from durable projections, and `/project` is never used as a query dispatcher.

**Given** the legacy per-operation freshness (V01) and paging/filter inputs (V02)
**When** a query arrives
**Then** each operation applies its single freshness value, payload-versus-envelope paging precedence is defined, and conflicting or unsupported combinations are rejected rather than silently dropped.

**Given** a `Q13` `GetProviderBinding` or `Q35` `ValidateProviderReadiness` query carrying a public `ProviderBindingRef` per `docs/contract/mcpcli-folders-operation-declarations.md` (`provider-binding-reserved-actor`, E5)
**When** the Gateway query handler prepares state access
**Then** it derives the reserved `ProviderBindingActorId` from `ProviderBindingRef` (`ProviderBindingActorId.Create(providerBindingRef)`), admits only its reserved namespace, and rejects an actor equal to the tenant or any tenant/namespace alias before state access.

**Given** a `Q32` `ReadFileRange` query per `docs/contract/mcpcli-folders-operation-declarations.md` (`read-file-range-window`)
**When** the Gateway query handler validates the requested byte window
**Then** it enforces `endOffset >= startOffset` and `endOffset - startOffset <= 262144`, rejecting reversed or oversized windows with the Contract Spine's `400`/`422` outcomes before observation.

**Given** any decorated Query request containing optional nullable CLR properties
**When** the Gateway query handler validates the raw JSON payload per `docs/contract/mcpcli-folders-operation-declarations.md`
**Then** it rejects explicit JSON `null` on optional nullable CLR properties wherever the Contract Spine forbids `null`, while preserving omission semantics when optional properties are omitted.

**Given** any result or error leaving the domain service
**When** it is serialized
**Then** content bytes, inline content, stream descriptors, secrets, and unauthorized paths are absent, and authorization ran before any read.

**Given** an authorized content read-back request (Epic 12 action item HXF-MCP-001)
**When** it is requested
**Then** it is served as a decorated Query within C4 bounds, or stays an inventory `defer` with a product-approved C13 declaration
**And** cross-tenant and unauthorized reads return the safe denial and no protected data.

## Lifecycle provenance

- Tracker status: `in-progress`
- Manifest lifecycle snapshot: `backlog`
- Manifest execution authorization: `held`
- Finishing a linked correction is not completion of this story. This plan migration does not authorize or certify work.

## Requirement trace

- R6 (FR48) — see the canonical criteria and original evidence below.
- R7 (FR49) — see the canonical criteria and original evidence below.

## Original build record

- Source artifact: `spec-5-14-gateway-query-review-corrections.md`
- Historical build record status: `done`

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Story 5.14’s first review recorded 20 open corrections to the 17 Gateway reads. Apply those corrections so signed reads preserve REST scope, freshness, and response contracts, and search callers can distinguish a verified end of results from a failed continuation check.

## Boundaries & Constraints

Carry forward the original Story 5.14 scope and the owner’s Q34 partial-page decision. Preserve deny-before-access and the internal owner callback contract. Keep deferred operations, upstream Gateway ingress, and planning manifests outside this patch.

## I/O & Edge-Case Matrix

| Scenario | Input or state | Expected outcome | Failure handling |
| --- | --- | --- | --- |
| Q34 continuation | Raw tail after a full window of visible items plus duplicates | Probe within the remaining two-second budget. Emit a cursor only for a distinct, in-scope hit with visible authoritative hydration. Partial windows skip the probe. | Deadline or source timeout yields `QueryTimeout`. Probe failure yields `ReadModelUnavailable`. An oversized response yields `InvalidEnvelope` at the callback. |
| Q02 projection | Missing epoch at head zero, absent policy in a current checkpoint, or valid checkpoint within five minutes of clock skew | Missing policy or empty stream yields `NotFound`. A current policy uses the committed checkpoint. | A lagging checkpoint or missing epoch at positive head yields `Stale`. Inconsistent evidence fails closed. |
| Signed scope | Folder aggregate, workspace, task, or declared secondary entity | Accept matching exact identifiers. | Reject folder aggregate mismatch and mismatched backing evidence with safe denial. Reject unrelated entity IDs before source access. |
| Provider readiness | Existing binding has profile drift, mismatched scope, or provider failure | Verify scope before provider egress. Preserve the existing safe drift disposition. | Transient, unavailable, and rate-limited outcomes map to the retryable callback sentinel. Legacy callbacks retain HTTP 404 safe denial for that sentinel. |
| Response safety | Schema-bound payload and nested metadata | Emit closed freshness objects, source observation time for bounded freshness, and REST-shaped workspace data. Remove secret-shaped scalars recursively. | Diagnostics carry exception type only. |

</frozen-after-approval>

## Code Map

- `src/Hexalith.Folders.Server/Queries/` contains the typed Gateway pipeline. `FoldersDomainServiceEndpoints.cs` supplies the REST shape and callback mapping. `FolderSensitiveDiagnosticDetector.cs` has JWT and PEM patterns. Keep its broader provider diagnostic rules out of ordinary query values.
- `src/Hexalith.Folders/Queries/` contains the bounded index probe and committed operational reader. Reuse the operational reader’s five-minute skew policy and the current `ProviderReadinessValidationService` binding path.

## Tasks & Acceptance

Paths below are relative to their project directories.

**Execution**

- [x] `Hexalith.Folders/Queries/ContextSearch/ContextSearchQueryHandler.cs` and `Hexalith.Folders.Server/Queries/SearchFolderIndexedFilesGatewayQueryHandler.cs` gate the continuation probe, propagate typed probe failures, and classify oversized response failures as invalid input.
- [x] `Hexalith.Folders/Queries/Folders/EventStoreOperationalStatusReadModel.cs` distinguishes stale from missing and unavailable evidence, applies existing clock tolerance, and keeps other current-scope reads fail-closed.
- [x] `Hexalith.Folders.Server/Queries/GatewayQueryExecutionSupport.cs` and `Queries/GatewayQueryHandler.cs` use observed time for `ServedAt`, project four-field freshness, detect PATs, JWTs, private PEMs, authorization headers, and credential-bearing URLs, and validate secondary entities through typed handlers. Wire the selectors in `GetCommitEvidence`, `GetProviderOutcome`, `GetReconciliationStatus`, `GetRepositoryBinding`, `GetProviderBinding`, and `ValidateProviderReadiness` Gateway handlers.
- [x] `Hexalith.Folders.Server/Authentication/VerifiedReceiptEventStoreAuthorizationValidator.cs` rejects public delegation markers and preserves internal delegation.
- [x] `Hexalith.Folders.Server/Queries/GetEffectivePermissionsGatewayQueryHandler.cs`, `GetWorkspaceLockGatewayQueryHandler.cs`, `GetWorkspaceStatusGatewayQueryHandler.cs`, `GetWorkspaceRetryEligibilityGatewayQueryHandler.cs`, and `GetBranchRefPolicyGatewayQueryHandler.cs` align the closed response shape, classification, required projection guards, optional patterns, and retry correlation fallback with REST.
- [x] `Hexalith.Folders.Server.Tests/McpCliGatewayQueryHandlersTests.cs` and `McpCliGatewayQueryFixture.cs` cover signed aggregate and entity scope, secondary evidence, bad ACL cursor, provider failures, freshness, and redaction. `FoldersCallbackBoundaryTests.cs` covers legacy sentinel mapping.
- [x] `Hexalith.Folders.Tests/Queries/ContextSearch/ContextSearchQueryHandlerTests.cs`, `Projections/OperationalStatus/OperationalStatusPersistenceTests.cs`, and `Providers/Readiness/ProviderReadinessValidationServiceTests.cs` cover probe tails and failures, checkpoint states, and existing-binding failures. Use a recording logger provider for context search, indexing status, ACL listing, branch policy, workspace cleanup, lock and status, and provider binding. Assert the exception type is present, the exception argument is null, and the message is absent.
- [x] Update the original spec’s review checklist with verified outcomes. Register any new covered C# files in `scripts/pd10-v2-story-owned-paths.txt` and regenerate the pending conformance manifest.

**Acceptance Criteria**

- Given a signed, authorized read, when issued through `/query`, then its existing projection route returns REST-compatible metadata or the appropriate closed failure.
- Given an invalid or unauthorized scope, when submitted to a public query, then protected reads and egress respect the existing authorization boundaries and the response discloses no protected data.

### Review Findings

_Code review of `65a0291b..b2e41ee4` (38 files) — reviewed 2026-11-28 across all 4 layers (`blind-hunter`, `edge-case-hunter`, `verification-gap`, `acceptance-auditor`)._

- [x] [Review][Patch] Trim trailing delimiters before `Uri.TryCreate`, split SPA fragment-route (`#/route?key=val`) and semicolon-delimited parameters in `HasCredentialParameter`, and add missing GitLab/cloud credential keys (`private_token`, `job_token`, `auth_token`, `session_token`, `awsaccesskeyid`) in `FolderSensitiveDiagnosticDetector.ContainsCredentialUrl` (`high`, `blind-hunter+edge-case-hunter`) [src/Hexalith.Folders.Server/FolderSensitiveDiagnosticDetector.cs:48-86]
- [x] [Review][Patch] Sanitize secret-shaped `correlationId` values before emitting them in `GetWorkspaceRetryEligibilityGatewayQueryHandler`, `GetWorkspaceLockGatewayQueryHandler`, and `GetWorkspaceCleanupStatusGatewayQueryHandler` so `Redact` does not strip required `correlationId` from `WorkspaceRetryEligibility` responses (`high`, `blind-hunter+edge-case-hunter`) [src/Hexalith.Folders.Server/Queries/GetWorkspaceRetryEligibilityGatewayQueryHandler.cs:45]
- [x] [Review][Patch] Add regression tests exercising `EventStoreOperationalStatusReadModel.MatchesCurrentScopeAsync` with a lagging checkpoint (`head > checkpoint.Sequence`) via signed `SearchFolderIndexedFiles` and task-scoped `GetFolderIndexingStatus` (asserting `ReadModelUnavailable` and zero downstream search/bridge calls), plus `head < 0` and missing-checkpoint-under-existing-epoch cases in `OperationalStatusPersistenceTests` (`high`, `verification-gap+blind-hunter`) [src/Hexalith.Folders/Queries/Folders/EventStoreOperationalStatusReadModel.cs:63-76]
- [x] [Review][Patch] Support multiline/trailing-newline bare `Bearer`/`Basic` credentials, opaque tokens containing `:`/`%`, and `-----BEGIN PGP PRIVATE KEY BLOCK-----` in `FolderSensitiveDiagnosticDetector.AuthorizationHeaderPattern` and `PemPattern` (`medium`, `blind-hunter+edge-case-hunter`) [src/Hexalith.Folders.Server/FolderSensitiveDiagnosticDetector.cs:77-92]
- [x] [Review][Patch] Observe faults on timed-out `WaitAsync` tasks, classify `TaskCanceledException` wrapping `TimeoutException` as `QueryTimeout`, and log the continuation timeout warning when `remaining <= TimeSpan.Zero` in `ContextSearchQueryHandler.ProbeContinuationAsync` (`medium`, `blind-hunter`) [src/Hexalith.Folders/Queries/ContextSearch/ContextSearchQueryHandler.cs:287-327]
- [x] [Review][Patch] Add boundary tests exercising `BranchRefPolicyQueryHandler.HandleAsync` directly at `+5 minutes` (`Allowed`) and `+5 minutes + 1 tick` (`ReadModelUnavailable` / `"freshness_observed_in_future"`), plus a signed `/query` case past the 5-minute tolerance (`medium`, `verification-gap+blind-hunter`) [src/Hexalith.Folders/Queries/Folders/BranchRefPolicyQueryHandler.cs:137-140]
- [x] [Review][Patch] Add a `"budget-exhausted-before-probe"` test case to `ContextSearchQueryHandlerTests.GatewayContinuationFailureDoesNotReturnAPartialSuccess` delaying first-page work past `_gatewaySearchBudget` (2s) and asserting `QueryTimeout` with zero continuation probe requests (`medium`, `verification-gap+blind-hunter`) [src/Hexalith.Folders/Queries/ContextSearch/ContextSearchQueryHandler.cs:287-290]
- [x] [Review][Patch] Add a signed `/query` test supplying non-null canonical `Freshness.ReasonCode` snapshots to `GetWorkspaceLock` and `GetWorkspaceStatus`, asserting `retryEligibility.freshness` and `providerOutcome.freshness` emit only the 4 closed fields without `reasonCode` (`medium`, `verification-gap`) [src/Hexalith.Folders.Server/Queries/GetWorkspaceLockGatewayQueryHandler.cs:47-56]
- [x] [Review][Patch] Add a signed `"delegated-owner-query"` `ReadModelUnavailable` test case to `FoldersCallbackBoundaryTests` asserting HTTP 404 `safe-denial` so relaxing `query.CallerAuthority?.Origin == "authenticated-caller"` cannot go undetected (`medium`, `blind-hunter`) [tests/Hexalith.Folders.Server.Tests/FoldersCallbackBoundaryTests.cs:102-145]
- [x] [Review][Patch] Extend `SignedQueryFailuresLogOnlyTheExceptionType` (or add a companion test) to exercise `ContextSearchQueryHandler`'s hydration catch (`:207`) and continuation-probe catch (`:324`) and assert exception-type-only logging with `exception == null` and no private message (`medium`, `blind-hunter`) [src/Hexalith.Folders/Queries/ContextSearch/ContextSearchQueryHandler.cs:207,324]
- [x] [Review][Defer] Align sibling operational query handlers (`FolderLifecycleStatusQueryHandler`, `WorkspaceLockStatusQueryHandler`, `WorkspaceStatusQueryHandler`, `WorkspaceCleanupStatusQueryHandler`) with `EventStoreOperationalStatusReadModel.ClockSkewTolerance` (5 min) [src/Hexalith.Folders/Queries/Folders/FolderLifecycleStatusQueryHandler.cs:109-111] — deferred: pre-existing across those four untouched handlers (only Q02 `BranchRefPolicyQueryHandler` was in scope of these review corrections). (`medium`, `blind-hunter`)

#### Rejected

- **False / Low (`blind-hunter`, `edge-case-hunter`)** — Nested `retryEligibility.freshness.Stale` (Q23) and `providerOutcome.freshness.Stale` (Q25) bypass `!Stale`: Q23 is `false` because `WorkspaceLockStatusQueryHandler.cs:118-120,142-145,153` reuses the exact top-level `freshness` already verified `!Stale` at `:208` and `GatewayQueryExecutionSupport.Success:196`; Q25 is `low` because production `EventStoreOperationalStatusReadModel.cs:199,205` overwrites `ProviderOutcome.Freshness = snapshot.Freshness` after rejecting stale snapshots, so adding a guard only covers synthetic stubs.
- **False (`blind-hunter`)** — `SearchFolderIndexedFilesGatewayQueryHandler` maps `InputLimitExceeded`/`ValidationFailed` to `Denied`: every branch of `ContextSearchQueryHandler.ValidateC4Bounds` (blank/overlong `QueryText`, out-of-range `Limit`, overlong/malformed `Cursor`) is already rejected upstream by `GatewayQueryExecutionSupport.Deserialize<SearchFolderIndexedFiles>` and `ValidatePaging` before `HandleGatewayAsync` runs.
- **False (`blind-hunter`)** — `EventStoreOperationalStatusReadModel.ReadCurrentCheckpointAsync` turns `selected.IsStale` into `Unavailable` and uses an unchecked `selected?.Value?[key]` indexer: `SharedProjectionEpochCoordinator.ReadManyAsync` (`:2770-2779`) and `ReadSelectedAsync` (`:469-484`) always insert every requested key (with `null` value when absent), so `KeyNotFoundException` cannot occur; throwing `OperationalStatusUnavailableException` on `selected.IsStale` (`:93`) was untouched by this diff and matches the intentional policy across all six read paths (`:335,356,448,467,486`).
- **False / Low (`blind-hunter`, `edge-case-hunter`)** — Missing REST guards in `GetWorkspaceCleanupStatusGatewayQueryHandler` (`FolderId`/`WorkspaceId`) and `GetWorkspaceLockGatewayQueryHandler` (`LockState`, `retry.CurrentState`, `retry.ReasonCode`): `WorkspaceCleanupStatusQueryHandler.cs:43-44,161-166` already guarantees non-whitespace `FolderId`/`WorkspaceId` on `Allowed` (`false`); `retry.ReasonCode` is always a hardcoded non-empty literal at `WorkspaceLockStatusQueryHandler.cs:142-144` (`false`); REST `ToHttpResult` (`FoldersDomainServiceEndpoints.cs:4679`) itself guards only `WorkspaceId`, and production `OperationalStatusFold.cs:294-295` always emits non-empty `LockState`/`WorkspaceState` (`low`, adding guards for synthetic-stub-only state).
- **False (`blind-hunter`)** — `FolderLifecycleStatusQueryHandler` omitted from `SignedQueryFailuresLogOnlyTheExceptionType` and `McpCliGatewayQueryFailureLoggerProvider` missing `IsEnabled`/structured-state checks: `FolderLifecycleStatusQueryHandler` was not among Story 5.14's updated handlers (fixed earlier in DW-339) and the test matches the spec's eight specified handlers; `LoggerFactory` checks `IsEnabled` before invoking provider `Log`; `FormattedLogValues` renders all template placeholders into `formatter(state, exception)`.
- **Low / Spec-edit (`blind-hunter`)** — `OrganizationId` mismatch in `HydrateAsync`, mismatched `EntityId` on Q03/Q14/Q18/Q19, and post-patch verification wording in `spec-5-14-gateway-query-review-corrections.md`: `OrganizationId` checking in `HydrateAsync` was pre-existing (all three newly added identity checks — tenant, folder, fileVersion — are covered); `GatewayQueryExecutionSupport.ReadAsync:146-149` is already exercised with four mismatched-`EntityId` cases including `SecondaryEntity`-overriding `GetProviderBinding` alongside positive `EntityId` tests on all four handlers; editing the spec under review is rejected per review rules.

## Implementation Notes

- All 20 original review corrections have corresponding source changes or regression assertions. The Gateway publishes the projection observation time as `ServedAt` because EventStore uses producer metadata to enforce its caller-supplied age bound.
- Q23 lock retry freshness uses the same closed projection as Q25 provider outcome freshness. The shared search hydration check now verifies every identity field that anchors the hit to the authorized scope.
- The auth, paging, and legacy callback assertions use signed envelopes. Diagnostic logging captures the typed loggers’ arguments before the receiver’s request-level log filter.
- Independent review led to a shared Q02 clock tolerance at the read model and query handler, sanitized Q35 correlation, and expanded recognition of authorization values and credential-bearing URLs. Regression cases exercise the SDK-dispatched validator, pending continuation hydration, mismatched bridge identities, and populated protected patterns. The five pre-existing findings are recorded in [deferred work](../../../deferred-work.md).

## Spec Change Log

## Review Triage Log

| Reviewer | Finding | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| Blind | Q02 rejects allowed clock skew at the handler | high | patch | The reader accepts observations up to five minutes ahead. The handler still compares directly to `clock.UtcNow`. |
| Blind | Initial Q34 work can exceed the continuation budget | medium | defer | The baseline also passed the request token to first-page hydration. This spec preserves the first-page path and bounds the continuation. |
| Blind | Q34 byte estimate differs from callback serialization | medium | defer | The baseline already measured the core estimate with its own JSON options before Gateway redaction. Exact final-wire accounting requires work across the boundary. |
| Blind | Redaction can remove required response data | medium | patch | The production bridge derives `fv-` identifiers from SHA-256. A signed JWT-shaped correlation is reachable in Q35 and the adapter currently emits the unsanitized input. |
| Blind | Public watermarks use short decimal sequence values | medium | defer | The baseline already exposed the sequence as a string. Setting a public opaque watermark representation needs a contract decision. |
| Blind | Q02 can serialize retained raw Git refs | medium | defer | The existing checkpoint mapper copies legacy policy values and the contract has `branch_ref_` constraints. The correction covers empty pattern omission. |
| Blind | Memories source logs a full remote exception | medium | defer | The existing source adapter catches and logs the exception before the covered query handler can receive it. |
| Blind | Signed URL credentials and encoded keys survive | high | patch | The parameter matcher omits Google signature keys and only checks literal parameter names. |
| Blind | Short Basic or Bearer credentials survive | high | patch | The bare scheme matcher imposes an eight-character minimum absent from the authorization token grammar. |
| Blind | Existing signed tests bypass the validator guard | medium | patch | `HasVerifiedCaller` rejects both public delegation markers before layered authorization can invoke the validator. |
| Blind | Scope regression uses an already-guarded workspace field | medium | patch | The test bridge filters tenant, folder, and file version before returning a record. Inject mismatched authoritative rows directly. |
| Verification | Validator guard lacks independent signed evidence | medium | patch | A mutation removing the validator guard survives the matrix because the earlier handler denies the same requests. |
| Verification | Probe deadline test stalls only the source | medium | patch | A pending source exercises its own await. All tested bridge results currently complete synchronously. |
| Verification | Q02 tests only empty protected patterns | medium | patch | The signed fixture seeds an empty array. The populated REST test uses a separate mapper. |
| Verification | Q02 clock-skew test stops at the reader | high | patch | The persistence test uses the read model directly and the signed fixture observes the checkpoint at the current clock. |
| Edge | In-tolerance Q02 observation becomes unavailable | high | patch | The durable reader and the handler use different limits for the same timestamp. |
| Edge | Q35 emits the raw correlation after provider validation sanitizes it | high | patch | The shared query grammar permits periods. The readiness service generates a safe replacement for JWT-shaped correlations, but the adapter currently echoes the input. |
| Edge | Credential values in URL fragments survive | high | patch | The current matcher excludes fragments from its selected credentials check. |
| Quick | `ContextSearchQueryHandler` logs false continuation-verification warnings on partial/completed pages | medium | patch | Pre-`if (hasMore)` and post-probe timeout guards logged `"Context search continuation could not be verified"` unconditionally even when no continuation probe was required or after `ProbeContinuationAsync` already succeeded; moved pre-probe expiry logging exclusively to `ProbeContinuationAsync` and updated post-probe guard message to `"Context search timed out"`. |
| Quick | `GatewayContinuationFailureDoesNotReturnAPartialSuccess` lacks recording logger assertions for timeout/failure warnings | medium | patch | Added single-type `ContextSearchDiagnosticLogger` and verified exception-type-only `Warning` logging (`Exception == null`, no private exception message) across all timeout and exception scenarios including `"budget-exhausted-before-probe"`. |
| Quick | `BranchRefPolicyQueryHandlerTests.cs` declares a second nested type and omits method XML docs | medium | patch | Extracted `StubBranchRefPolicyReadModel` into its own file, added XML docs to the test method and stub, registered new test files in `scripts/pd10-v2-story-owned-paths.txt`, and regenerated the pending PD10 conformance manifest. |
| Quick (resumed 2026-12-08) | `Q35` (`ValidateProviderReadiness`) drops tenant-access watermark and `ProjectionVersion` under `PreauthorizedRequestContext` | medium | patch | Verified across `TenantAccessAuthorizer.cs:38-45`, `ProviderReadinessValidationService.cs:527`, and `ValidateProviderReadinessGatewayQueryHandler.cs:61`: the preauthorized fast path returned `ProjectionWatermark = null`, causing `MapProfile` to substitute `profile.AuthorizationEvidenceFingerprint` and breaking REST/`Q13` parity (including watermark advancement). Fixed `TenantAccessAuthorizer` to propagate `PreauthorizedRequestContext.Current?.FreshnessWatermark` and unified `GatewayQueryExecutionSupport.Freshness(ProviderReadinessFreshness, string)` across `Q13` and `Q35`. |
| Quick (resumed 2026-12-08) | `GatewayQueryExecutionSupport.ProjectWatermark` returns unrecognized non-opaque watermarks verbatim | medium | patch | Verified at `GatewayQueryExecutionSupport.cs:285-295`: invalid colon-delimited tenant prefixes (`"Tenant_A:1"`, `"foo/bar:1"`) and non-canonical/non-positive colon-less values (`"legacy"`, `"0"`, `"0001"`) fell through unchanged instead of omitting `projectionWatermark` and `ProjectionVersion`. Changed both fallthrough branches to return `null` and added regression coverage. |
| Quick (resumed 2026-12-08) | `Q02` (`GetBranchRefPolicy`) omits `ContainsSecret` guards on required `repositoryBindingId` and `policyRef` | medium | patch | Verified at `GetBranchRefPolicyGatewayQueryHandler.cs:39-45` and `StreamNameSegment.cs:28-32`: `StreamNameSegment.IsValid` permits `ghp_`/`glpat-` token shapes, so `Redact` could strip required `repositoryBindingId` or `policyRef` from an HTTP 200 response. Added `ContainsSecret` guards for both fields and regression tests asserting `ReadModelUnavailable` with zero secret leakage. |
| Quick (resumed 2026-12-08) | `IsSafeGatewayCorrelationId` promoted to `internal` without XML documentation | low | patch | Verified at `FoldersDomainServiceEndpoints.cs:3769`: missing `/// <summary>` required for internal members by `hexalith-llm-instructions.md:177` and Story 5.14 Always #7. Added XML summary doc comment. |

## Verification

- Build the focused Core and Server test projects in Debug using the README source graph. Run signed callbacks, callback boundary, search, operational persistence, provider readiness, and exception logging tests. Run `Pd10ConformanceSetTests` and `git diff --check`.

The Debug source builds for Core and Server passed with zero warnings and errors. The final full Core run passed 2,622 tests with two existing Forgejo environment skips. The final focused Server run passed 53 tests and PD10 passed 21. The final signed 17-handler matrix also passed against Dapr 1.19.1 backed by a disposable SQLite database with 187 persisted rows. The full Server run before the review patches passed 1,602 tests, with 11 explicit cases outside its default selection.

The full topology baseline command `run-with-temp aspire start --non-interactive --apphost src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj` exited 2 during the build. Tenants reported `Catalog SDK selection '5.5.1' is not qualified.`

**2026-12-07 review-patch verification (all 10 `[Review][Patch]` items + 3 Quick-review fixes):**
- `dotnet build Hexalith.Folders.CI.slnx --configuration Release --no-restore -p:UseHexalithProjectReferences=false -warnaserror -m:1` — passed with 0 warnings and 0 errors.
- `dotnet tests/Hexalith.Folders.Tests/bin/Release/net11.0/Hexalith.Folders.Tests.dll -noLogo -noColor -class Hexalith.Folders.Tests.Queries.ContextSearch.ContextSearchQueryHandlerTests -class Hexalith.Folders.Tests.Queries.Folders.BranchRefPolicyQueryHandlerTests -class Hexalith.Folders.Tests.Projections.OperationalStatus.OperationalStatusPersistenceTests -class Hexalith.Folders.Tests.Providers.Readiness.ProviderReadinessValidationServiceTests` — 135 passed, 0 failed, 0 skipped.
- `dotnet tests/Hexalith.Folders.Server.Tests/bin/Release/net11.0/Hexalith.Folders.Server.Tests.dll -noLogo -noColor -class Hexalith.Folders.Server.Tests.McpCliGatewayQueryHandlersTests -class Hexalith.Folders.Server.Tests.FoldersCallbackBoundaryTests -class Hexalith.Folders.Server.Tests.FolderSensitiveDiagnosticDetectorTests -class Hexalith.Folders.Server.Tests.FoldersHumanCommandCatalogTests -class Hexalith.Folders.Server.Tests.FoldersDomainServiceSafeDenialExceptionHandlerTests` — 115 passed, 0 failed, 0 skipped.
- `dotnet tests/Hexalith.Folders.Contracts.Tests/bin/Release/net11.0/Hexalith.Folders.Contracts.Tests.dll -noLogo -noColor -class Hexalith.Folders.Contracts.Tests.OpenApi.Pd10ConformanceSetTests` — 21 passed, 0 failed, 0 skipped.
- `dotnet tests/Hexalith.Folders.Contracts.Tests/bin/Release/net11.0/Hexalith.Folders.Contracts.Tests.dll -noLogo -noColor -namespace Hexalith.Folders.Contracts.Tests.McpCli` — 51 passed, 0 failed, 0 skipped.
- `dotnet tests/Hexalith.Folders.Testing.Tests/bin/Release/net11.0/Hexalith.Folders.Testing.Tests.dll -noLogo -noColor -class Hexalith.Folders.Testing.Tests.ScaffoldContractTests` — 36 passed, 0 failed, 0 skipped.
- `git diff --check` — clean.
- Note: Local Debug source-mode restore (`-p:UseHexalithProjectReferences=true`) is currently blocked outside module scope by `references/Hexalith.FrontComposer/Directory.Build.targets:88` (`FrontComposer has no qualification for the selected catalog's EventStore version '6.0.0'`). All Release package-mode CI builds and suites passed cleanly.

**2026-12-08 resumed `quick` review patch verification (4 findings patched + PD10 manifest refreshed):**
- `dotnet build Hexalith.Folders.CI.slnx --configuration Release --no-restore -p:UseHexalithProjectReferences=false -warnaserror -m:1` — passed with 0 warnings and 0 errors.
- `dotnet tests/Hexalith.Folders.Tests/bin/Release/net11.0/Hexalith.Folders.Tests.dll -noLogo -noColor -class Hexalith.Folders.Tests.Authorization.TenantAccessAuthorizerTests -class Hexalith.Folders.Tests.Queries.ContextSearch.ContextSearchQueryHandlerTests -class Hexalith.Folders.Tests.Queries.Folders.BranchRefPolicyQueryHandlerTests -class Hexalith.Folders.Tests.Projections.OperationalStatus.OperationalStatusPersistenceTests -class Hexalith.Folders.Tests.Providers.Readiness.ProviderReadinessValidationServiceTests` — 145 passed, 0 failed, 0 skipped.
- `dotnet tests/Hexalith.Folders.Server.Tests/bin/Release/net11.0/Hexalith.Folders.Server.Tests.dll -noLogo -noColor -class Hexalith.Folders.Server.Tests.McpCliGatewayQueryHandlersTests -class Hexalith.Folders.Server.Tests.FoldersCallbackBoundaryTests -class Hexalith.Folders.Server.Tests.FolderSensitiveDiagnosticDetectorTests -class Hexalith.Folders.Server.Tests.FoldersHumanCommandCatalogTests` — 123 passed, 0 failed, 0 skipped.
- `dotnet tests/Hexalith.Folders.Server.Tests/bin/Release/net11.0/Hexalith.Folders.Server.Tests.dll -noLogo -noColor -class Hexalith.Folders.Server.Tests.ProviderReadinessEndpointsTests -class Hexalith.Folders.Server.Tests.Pd10RuntimeProblemVocabularyConformanceTests` — 13 passed, 0 failed, 0 skipped.
- `dotnet tests/Hexalith.Folders.Contracts.Tests/bin/Release/net11.0/Hexalith.Folders.Contracts.Tests.dll -noLogo -noColor -class Hexalith.Folders.Contracts.Tests.OpenApi.Pd10ConformanceSetTests` — 21 passed, 0 failed, 0 skipped.
- `dotnet tests/Hexalith.Folders.Contracts.Tests/bin/Release/net11.0/Hexalith.Folders.Contracts.Tests.dll -noLogo -noColor -namespace Hexalith.Folders.Contracts.Tests.McpCli` — 51 passed, 0 failed, 0 skipped.
- `dotnet tests/Hexalith.Folders.Testing.Tests/bin/Release/net11.0/Hexalith.Folders.Testing.Tests.dll -noLogo -noColor -class Hexalith.Folders.Testing.Tests.ScaffoldContractTests` — 36 passed, 0 failed, 0 skipped.
- `git diff --check` — clean.

## Prior builds

#### spec-5-14-serve-folders-reads-through-gateway-query-handlers

- Archived source — `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-5-14-serve-folders-reads-through-gateway-query-handlers.md`
- Source baseline — `27f89643d08d389dcf7861abdf31f53cf39e5788`

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** None of Story 5.12's decorated Folders Queries have registered Gateway `IDomainQueryHandler` implementations or public route-catalog entries, `VerifiedReceiptEventStoreAuthorizationValidator` only admits internal `"delegated-owner-query"` calls, and `Q02 GetBranchRefPolicy` still reads `InMemoryBranchRefPolicyReadModel` despite durable `OperationalStatusCheckpoint` storage.

**Approach:** Stand up the shared Gateway `/query` auth, V01 freshness, V02 paging, strict JSON, and redaction pipeline; promote `Q02` onto durable `EventStoreOperationalStatusReadModel`; and register 17 `IDomainQueryHandler` implementations plus public route-catalog entries for all durable projection and provider queries (`Q02, Q03, Q05, Q08, Q09, Q13, Q14, Q18, Q19, Q21–Q25, Q29, Q34, Q35`).

## Boundaries & Constraints

**Always:**
- Implement one `IDomainQueryHandler` per query type (17 handlers under `Hexalith.Folders.Queries.*`) behind `POST /query`; never use `/project` as a query dispatcher or write a query-type `switch`.
- Preserve REST v1/v2 read routes, the 3 internal owner `IDomainQueryHandler`s, and `FoldersCallbackBoundaryTests` behavior.
- Enforce deny-before-access auth via `VerifiedQueryCaller` (`Origin == "authenticated-caller"`, verified `QueryCallerAuthorityBinding` digest, tenant/principal/permission check against layered ACL and revocation) before any read-model, provider, or Memories lookup; unverified, unauthorized, cross-tenant, hidden, or revoked reads return `QueryResult.Failure("safe-denial")` (HTTP 404) with zero protected reads.
- Apply fixed V01 freshness (`read_your_writes`: Q05/Q22/Q23/Q25; `snapshot_per_task`: Q35; `eventually_consistent`: Q02/Q03/Q08/Q09/Q13/Q14/Q18/Q19/Q21/Q24/Q29/Q34) and return exact `ProjectionType` on every successful `QueryResult`.
- Enforce V02 paging/filter precedence on `Q29` (`limit` 1..1000, `cursor`, `filter`) and `Q34` (`limit` 1..500, `cursor`): accept single-source or equal payload/envelope values, reject conflicts (`InvalidCursor`/`InvalidEnvelope`), reject `Offset`, reject `QueryEnvelope.Paging` on the 15 non-paged queries, and reject unsupported `filter` values identically to REST.
- Reject unmapped JSON members, explicit JSON `null`, and `idempotencyKey`/`Idempotency-Key` before source access; enforce Q13/Q35 reserved `ProviderBindingActorId` derivation and tenant-alias rejection; recursively strip `contentBytes`, `inlineContent`, `streamDescriptor`, secrets, credential refs, and unauthorized paths.
- Follow single-type-per-file C# rules, XML docs, and zero warnings (`TreatWarningsAsErrors`).

**Never:**
- Edit `references/`, add Folders-specific McpCli host/adapter code, implement the 5 deferred file-context queries (`Q07, Q27, Q30, Q32, Q33`), the 6 deferred `InMemory*` queries (`Q01, Q11, Q16, Q26, Q28, Q31`), or the 7 excluded diagnostics (`Q04, Q06, Q10, Q12, Q15, Q17, Q20`), or activate `V2Only`.
- Return `InvalidPage` on HTTP 400 (collapses to 500 in `DaprDomainQueryInvoker`); use `InvalidEnvelope` or `InvalidCursor`.
- Edit `planning-story-manifest.yaml`.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| 17 durable/provider queries | Valid `QueryEnvelope`, verified `"authenticated-caller"`, valid v2 JSON | Dedicated handler returns metadata-only JSON, exact `ProjectionType`, fixed V01 freshness, and `Paging` metadata (Q29/Q34) | N/A |
| Deny-before-access isolation | Unverified caller, forged `TenantId`/`UserId`, missing permission, revoked ACL, cross-tenant/missing resource | Zero protected read-model, provider, or Memories lookups | HTTP 404 `safe-denial`; zero payload/metadata leak |
| Stale/unavailable authority or store | Projection lags head, stale authority, or read store throws | Fails closed without disclosing protected state | Retryable `ReadModelUnavailable` (never HTTP 503 callback error) |
| V02 paging & filter conflicts | Matching vs conflicting payload/envelope `cursor`/`limit` (Q29/Q34); `Offset`; `Paging` on non-paged query; bad bounds; `filter` | Single-source/equal succeeds; conflicts, `Offset`, extra `Paging`, bad bounds, or unsupported `filter` fail pre-read | HTTP 400 `InvalidCursor` / `InvalidEnvelope` |
| Strict JSON & idempotency | Explicit JSON `null`, unknown member, `idempotencyKey` in payload, or `Idempotency-Key` header | Rejected before source access | HTTP 400 `InvalidEnvelope` |
| Q13/Q35 reserved actor | `AggregateId` vs `ProviderBindingRef`, tenant alias (`AggregateId == TenantId`), non-reserved alias | Derives `ProviderBindingActorId.Create(ProviderBindingRef)`, redacts credential ref | Reject alias/mismatch pre-read (`InvalidEnvelope` / `safe-denial`) |
| Task scope & opaque IDs | Uppercase ULID `CorrelationId`, mixed-case opaque IDs, optional `taskId` (Q05/Q08/Q22/Q24/Q34), required `taskId` (Q21) | Preserved without lowercasing; invalid/mismatched task fails closed | `InvalidEnvelope` / `safe-denial` |

## Decisions (owner, 2026-11-27)

- **D1 — Scoped authorization & PD10 manifest:** Authorized ahead of `12.2`/`12.3`/`1.17` closure (matching Story 5.13 D1). Register all new `.cs` paths in `scripts/pd10-v2-story-owned-paths.txt` and regenerate `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` via `scripts/generate-pd10-v2-conformance-set.py` so `Pd10ConformanceSetTests` stays green. Keep `planning-story-manifest.yaml` and `V1Only` unchanged.
- **D2 — Narrowed scope (split):** Deliver core `/query` auth/V01/V02/redaction/catalog infrastructure, durable `Q02` upgrade, and the 17 durable projection/provider `IDomainQueryHandler`s (`Q02, Q03, Q05, Q08, Q09, Q13, Q14, Q18, Q19, Q21–Q25, Q29, Q34, Q35`). The 5 live file-context queries (`Q07, Q27, Q30, Q32, Q33`) and 6 residual `InMemory*` queries (`Q01, Q11, Q16, Q26, Q28, Q31`) are deferred to `_bmad-output/initiative-folders/deferred-work.md`.

</frozen-after-approval>

## Code Map

- `src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs:90-109` -- `POST /query` + `ToQueryHttpResult`; reject `Idempotency-Key`, preserve `400`/`404` for `FoldersCallbackBoundaryTests`, return `ReadModelUnavailable` as HTTP 200 failure (`DaprDomainQueryInvoker.cs:96-97` treats 503 as catalog refusal).
- `src/Hexalith.Folders.Server/Authentication/VerifiedReceiptEventStoreAuthorizationValidator.cs:23-44` -- admit `VerifiedQueryCaller` with `Origin == "authenticated-caller"` (domain, tenant, principal, action permission, folder/provider scope); preserve `"delegated-owner-query"` and bearer paths.
- `src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs:78-86` -- register all 17 `IDomainQueryHandler`s explicitly (pre-registered handlers skip `AddEventStoreDomainService` scan); use `Scoped` when depending on scoped services.
- `src/Hexalith.Folders/Queries/Folders/EventStoreOperationalStatusReadModel.cs:15-208` & `OperationalStatusFold.cs:103` -- durable operational projection (Q03/Q09/Q14/Q18/Q19/Q21–Q25); implement `IBranchRefPolicyReadModel` over `OperationalStatusCheckpoint.State.BranchRefPolicy` for Q02 in `AddFoldersOperationalStatusPersistence`.
- `src/Hexalith.Folders/Authorization/EventStoreFolderEffectivePermissionsReadModel.cs`, `Projections/SemanticIndexing/EventStoreSemanticIndexingBridgeStore.cs`, `Queries/ProviderReadiness/EventStoreProviderReadinessBindingReadModel.cs` -- durable projections for Q05/Q29, Q08/Q34, Q13/Q35.
- `src/Hexalith.Folders.Contracts/Routing/FoldersRuntimeCatalogDeclarations.cs:22-69` & `tests/Hexalith.Folders.Server.Tests/FoldersHumanCommandCatalogTests.cs:53-60` -- add 17 public `domain-service`/`projection` routes (matching `ProjectionType`, with mandatory SDK caller verification at the receiver); update catalog assertions.
- `tests/Hexalith.Folders.Server.Tests/FoldersProductionTestHost.cs`, `FoldersCallbackBoundaryTests.cs`, `McpCliProcessAdmissionAndAuthorizationTests.cs` -- reuse `FoldersProductionTestHost` + `QueryCallerAuthorityBinding` + persisted state store for HTTP `POST /query` tests.

## Tasks & Acceptance

**Execution:**
- [x] `src/Hexalith.Folders.Server/Authentication/VerifiedReceiptEventStoreAuthorizationValidator.cs` & `FoldersDomainServiceEndpoints.cs` -- admit verified `"authenticated-caller"` Gateway queries, reject `Idempotency-Key` on `/query`, and pass `ReadModelUnavailable` without HTTP 503 catalog refusal -- enables deny-before-access Gateway read auth.
- [x] `src/Hexalith.Folders.Server/Queries/GatewayQueryExecutionSupport.cs` (plus single-type helpers) -- centralize verified-caller validation, V01 fixed freshness, V02 paging/filter precedence, strict JSON/null/idempotency rejection, Q13/Q35 reserved actor guard, and recursive metadata-only redaction -- enforces G4/G5/V01/V02/V06 without a `switch`.
- [x] `src/Hexalith.Folders/Queries/Folders/EventStoreOperationalStatusReadModel.cs` & `FoldersServiceCollectionExtensions.cs` -- implement `IBranchRefPolicyReadModel` over `OperationalStatusCheckpoint.State.BranchRefPolicy` -- promotes Q02 to durable EventStore projection.
- [x] `src/Hexalith.Folders.Server/Queries/*GatewayQueryHandler.cs` (17 single-type files) & `FoldersServerServiceCollectionExtensions.cs` -- implement and register the 17 handlers (`Q02, Q03, Q05, Q08, Q09, Q13, Q14, Q18, Q19, Q21–Q25, Q29, Q34, Q35`) with exact `ProjectionType` and `QueryResponseMetadata` -- delivers durable/provider Gateway reads.
- [x] `src/Hexalith.Folders.Contracts/Routing/FoldersRuntimeCatalogDeclarations.cs` & `tests/Hexalith.Folders.Server.Tests/FoldersHumanCommandCatalogTests.cs` -- declare all 17 public agent-eligible `domain-service`/`projection` routes and update catalog assertions -- enables Gateway dispatch.
- [x] `tests/Hexalith.Folders.Server.Tests/McpCliGatewayQueryHandlersTests.cs` -- test all 17 handlers via `FoldersProductionTestHost` `POST /query` with `QueryCallerAuthorityBinding` and real persisted state store across every I/O matrix row -- verifies end-state behavior.
- [x] `scripts/pd10-v2-story-owned-paths.txt` & `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` -- register new `.cs` paths sorted/unique and regenerate pending manifest via `scripts/generate-pd10-v2-conformance-set.py` (D1) -- keeps `Pd10ConformanceSetTests` green.

**Acceptance Criteria:**
- Given each of the 17 durable/provider Queries dispatched to `POST /query` with a signed `QueryCallerAuthorityBinding`, then its dedicated `IDomainQueryHandler` serves authorized metadata-only JSON with exact `ProjectionType` and fixed V01 freshness, `/project` is never invoked, and deferred/excluded queries remain unregistered.
- Given unverified, cross-tenant, unauthorized, or revoked envelopes on `POST /query`, then authorization denies before any protected read-model, provider, or Memories lookup and returns byte-identical `safe-denial` with zero protected data disclosed.

### Review Findings

_Chunk 1 of 3 (`src/`, 42 files, `27f89643..c35b5330`) — reviewed 2026-11-27 across all 4 layers (`blind-hunter`, `edge-case-hunter`, `verification-gap`, `acceptance-auditor`)._

- [x] [Review][Patch] Require `items.Count + duplicateRows >= limit` before probing `HasVisibleNextPageAsync` in `ContextSearchQueryHandler.HandleCoreAsync` (resolved from Decision 1: preserves REST parity and non-disclosure of dropped rows in partial windows) (`high`, `blind-hunter`) [src/Hexalith.Folders/Queries/ContextSearch/ContextSearchQueryHandler.cs:231-235]
- [x] [Review][Patch] Set `ServedAt` on `QueryResponseMetadata` in `GatewayQueryExecutionSupport.Success` so EventStore `QueriesController.EnforceFreshnessPolicy` honors `Freshness.MaxStaleness` (`high`, `edge-case-hunter`) [src/Hexalith.Folders.Server/Queries/GatewayQueryExecutionSupport.cs:205-209]
- [x] [Review][Patch] Fix Q23 (`GetWorkspaceLock`) `workspaceReference.classification` from invalid `"tenant_sensitive"` to v2 Contract Spine / REST `"operator_sanitized"` (`high`, `blind-hunter+acceptance-auditor`) [src/Hexalith.Folders.Server/Queries/GetWorkspaceLockGatewayQueryHandler.cs:33-38]
- [x] [Review][Patch] Remove undeclared `taskId` property from Q05 (`GetEffectivePermissions`) response body to conform to closed v2 `EffectivePermissions` schema (`additionalProperties: false`) and REST parity (`high`, `acceptance-auditor`) [src/Hexalith.Folders.Server/Queries/GetEffectivePermissionsGatewayQueryHandler.cs:34-40]
- [x] [Review][Patch] Project 4-field `FreshnessMetadata` (`readConsistency`, `observedAt`, `projectionWatermark`, `stale`) without `reasonCode` in `GatewayQueryExecutionSupport.Success` and `GetWorkspaceStatusGatewayQueryHandler.providerOutcome.freshness` to conform to closed v2 `FreshnessMetadata` schema (`additionalProperties: false`) (`high`, `acceptance-auditor`) [src/Hexalith.Folders.Server/Queries/GatewayQueryExecutionSupport.cs:201-209]
- [x] [Review][Patch] Stop `ContextSearchQueryHandler.HasVisibleNextPageAsync` from silently truncating (`HasMore = false`, `not_truncated`) when the 2s continuation budget expires, source returns non-`Available`, or probe throws; return `QueryTimeout` / `ReadModelUnavailable` instead (`high`, `blind-hunter+edge-case-hunter`) [src/Hexalith.Folders/Queries/ContextSearch/ContextSearchQueryHandler.cs:276-313]
- [x] [Review][Patch] Add missing signed `/query` tests for folder-scope `AggregateId != payload.FolderId` (including `GetEffectivePermissions`) and mismatched `EntityId` rejection in `GatewayQueryExecutionSupport.ReadAsync` (`high`, `verification-gap`) [src/Hexalith.Folders.Server/Queries/GatewayQueryExecutionSupport.cs:141-149]
- [x] [Review][Patch] Reject delegated `authenticated-caller` envelopes (`!query.IsDelegated && query.DelegationId is null`) inside `VerifiedReceiptEventStoreAuthorizationValidator` for layer-level defense-in-depth (`medium`, `blind-hunter+edge-case-hunter+acceptance-auditor`) [src/Hexalith.Folders.Server/Authentication/VerifiedReceiptEventStoreAuthorizationValidator.cs:23-28]
- [x] [Review][Patch] Apply `ClockSkewTolerance` (5 min) in `EventStoreOperationalStatusReadModel.ReadCurrentCheckpointAsync` and return `BranchRefPolicyReadModelResult.Stale` (not `Unavailable`) when `head > checkpoint.Sequence` or epoch is missing with `head > 0` (`medium`, `blind-hunter+edge-case-hunter`) [src/Hexalith.Folders/Queries/Folders/EventStoreOperationalStatusReadModel.cs:27-99]
- [x] [Review][Patch] Restore REST invariant guards and parity in Q02/Q24/Q25 Gateway handlers (`GetWorkspaceStatus` `FolderId`/`WorkspaceId`/`ProjectedState` guards; `GetWorkspaceRetryEligibility` `CurrentState`/`ReasonCode` guards and `retry.CorrelationId ?? query.CorrelationId`; `GetBranchRefPolicy` `FolderId` guard and omitting empty `protectedRefPatterns`) (`medium`, `blind-hunter`) [src/Hexalith.Folders.Server/Queries/GetWorkspaceStatusGatewayQueryHandler.cs:30-58]
- [x] [Review][Patch] Map `ContextSearchResultCode.ResponseLimitExceeded` to `InvalidEnvelope` (HTTP 400) instead of `Denied` (HTTP 404 `safe-denial`) in `SearchFolderIndexedFilesGatewayQueryHandler` (`medium`, `edge-case-hunter`) [src/Hexalith.Folders.Server/Queries/SearchFolderIndexedFilesGatewayQueryHandler.cs:40-44]
- [x] [Review][Patch] Allow valid secondary entity identifiers (`repositoryBindingId`, `operationId`, `reconciliationId`, `providerBindingRef`) in `GatewayQueryExecutionSupport.ReadAsync`'s `query.EntityId` check (`medium`, `blind-hunter`) [src/Hexalith.Folders.Server/Queries/GatewayQueryExecutionSupport.cs:146-149]
- [x] [Review][Patch] Extend value-level secret scanning in `GatewayQueryExecutionSupport.Redact` beyond GitHub/GitLab PATs to also redact JWTs, PEM private keys, auth headers, and credential-bearing URLs (`medium`, `blind-hunter`) [src/Hexalith.Folders.Server/Queries/GatewayQueryExecutionSupport.cs:231-258]
- [x] [Review][Patch] Add test case asserting non-gateway `/query` callbacks still collapse `QueryAdapterFailureReason.ReadModelUnavailable` to HTTP 404 `safe-denial` in `FoldersCallbackBoundaryTests` (`medium`, `verification-gap`) [src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs:91-96]
- [x] [Review][Patch] Add `ValidateExistingBindingAsync` and Gateway `/query` tests for `ProviderBindingProfileDriftException`, binding tenant/ref mismatch, and transient provider failures (`provider_unavailable` / `provider_transient_failure` / `provider_rate_limited`) (`medium`, `verification-gap`) [src/Hexalith.Folders.Server/Queries/ValidateProviderReadinessGatewayQueryHandler.cs:37-40]
- [x] [Review][Patch] Add `ContextSearchQueryHandler.HandleGatewayAsync` unit tests covering same-scope unhydrated/non-visible tail hits, duplicate-only tail hits, and continuation-probe timeout/error handling (`medium`, `verification-gap`) [src/Hexalith.Folders/Queries/ContextSearch/ContextSearchQueryHandler.cs:276-313]
- [x] [Review][Patch] Add unknown/tampered ACL cursor test for `ListFolderAclEntries` over `POST /query` asserting HTTP 400 `InvalidCursor` (`medium`, `verification-gap`) [src/Hexalith.Folders.Server/Queries/ListFolderAclEntriesGatewayQueryHandler.cs:38-42]
- [x] [Review][Patch] Add mismatched `operationId`, `reconciliationId`, and `repositoryBindingId` denial tests for Q03, Q14, Q18, and Q19 over `POST /query` (`medium`, `verification-gap`) [src/Hexalith.Folders.Server/Queries/GetCommitEvidenceGatewayQueryHandler.cs:32-35]
- [x] [Review][Patch] Add `EventStoreOperationalStatusReadModel.GetAsync(BranchRefPolicyReadModelRequest)` tests for absent policy (`NotFound`), missing epoch with `head == 0` (`NotFound`), and lagging/missing epoch with `head > 0` (`Stale`) (`medium`, `verification-gap`) [src/Hexalith.Folders/Queries/Folders/EventStoreOperationalStatusReadModel.cs:27-52]
- [x] [Review][Patch] Add recording `ILoggerProvider` regression test verifying read-model/source exception failures log only exception type with `exception == null` and never leak exception message text across the seven updated query handlers (`medium`, `verification-gap`) [src/Hexalith.Folders/Queries/ContextSearch/ContextSearchQueryHandler.cs:145]
- [x] [Review][Defer] Public EventStore Gateway ingress drops incoming `Idempotency-Key` header before calling `/query` [src/Hexalith.Folders.Server/Queries/GatewayQueryExecutionSupport.cs:108-109] — deferred: owned by `references/Hexalith.EventStore` (`QueriesController`), out of scope under Spec Never #1, and already tracked in `_bmad-output/initiative-folders/deferred-work.md`. (`medium`, `blind-hunter`)

All 20 corrections above were verified in the focused Debug source graph. Signed callbacks exercised
all 17 routes against Dapr 1.19.1 and SQLite. Focused regressions exercised continuation windows and
failures, committed checkpoint classifications, provider failures, closed freshness and scope,
legacy callback mapping, and exception-safe logging. The regenerated PD10 conformance set passed
all 21 checks.

#### Rejected

- **False (`blind-hunter`, `edge-case-hunter`)** — `EffectivePermissionsQueryHandler.HandleVerifiedTaskAsync` bypasses `snapshot.TaskScope`: `HandleVerifiedTaskAsync` is `internal` and called solely by `GetEffectivePermissionsGatewayQueryHandler` over `EventStoreFolderEffectivePermissionsReadModel`, which hardcodes `TaskScope: null` (`EventStoreFolderEffectivePermissionsReadModel.cs:84,204`); task ownership is verified up front via `operations.MatchesCurrentScopeAsync`.
- **False (`blind-hunter`)** — `HasVerifiedCaller` accepts empty `UserId` / omits `OriginalActorId` & `IsGlobalAdmin`: `QueryEnvelope`'s `[JsonConstructor]` enforces `ArgumentException.ThrowIfNullOrWhiteSpace(userId)` (`QueryEnvelope.cs:179`), `QueryCallerAuthorityBinding.Verify` enforces `query.OriginalActorId == query.UserId && !string.IsNullOrWhiteSpace(query.UserId)` (`QueryCallerAuthorityBinding.cs:36`), and Folders never elevates on `IsGlobalAdmin` (rejecting it would deny legitimate admin users).
- **False (`blind-hunter`)** — `MapPost("/query")` reads `gatewayRead` from unverified request body instead of `VerifiedQueryCaller`: `DomainQueryDispatcher.ExecuteAsync` verifies `QueryCallerAuthorityBinding` whenever `query.CallerAuthority is not null` before any handler runs (`DomainQueryDispatcher.cs:47-51`), immediately returning `"safe-denial"` on unverified envelopes, and clears `VerifiedQueryCaller` in `finally` (`:75`).
- **False (`blind-hunter`)** — `MatchesCurrentScopeAsync` rejects historical workspaces/tasks: `OperationalStatusCheckpoint` only records `WorkspaceActorPrincipalId` on the current workspace (`OperationalStatusStateFold.cs:33`), and Spec Implementation Notes (`:85`) & Review Triage Log (`:106-107,111-112,117`) explicitly design optional task scopes and Q34 around current durable scope while keeping Q21 historical via `RequiresCurrentTask => false`.
- **False (`blind-hunter`)** — `Deserialize<T>` rejects explicit JSON `null`, ignores `[JsonPropertyName]` on enums, and fails on null `Payload`: explicit JSON `null` rejection is required by Spec Always #6 and `mcpcli-folders-operation-declarations.md:287-292`; `QueryEnvelope` constructor rejects null `payload` (`QueryEnvelope.cs:177`); the only enum properties across all 17 query contracts are top-level camelCase properties matching `JsonNamingPolicy.CamelCase`.
- **False (`blind-hunter`, `edge-case-hunter` ×2)** — `TryPageFolderAcl` throws on duplicate `AclEntryId` or `limit <= 0`: `FolderAclContract.ActionToPermissionLevel` maps 1-to-1 on `read`/`write`/`administer` so `AccessOverrides` keys produce unique IDs, and both callers validate `limit >= 1` before calling `TryPageFolderAcl`.
- **False (`blind-hunter`)** — Missing test coverage and linear route scan in `FoldersDomainServiceSafeDenialExceptionHandler`: `FoldersDomainServiceSafeDenialExceptionHandlerTests.cs:48-82` already covers positive and negative cases (unknown query, other domain, non-sentinel detail); scanning ~33 routes only on 503 exceptions has negligible cost.
- **Low (`blind-hunter`)** — `PublicQuery<T>()` null-checks and `Program.cs` `AddInMemoryCollection` config shadowing: `PublicQuery<T>()` is a private helper with 17 static catalog-tested callers, and startup-only `RequiredQueries:folders` config shadowing/duplicate-shrink is unlikely in everyday use and requires non-trivial config-provider complexity to change.
- **False (`blind-hunter`)** — Removing `ex` from `_logger.LogWarning` drops diagnostic detail without `[LoggerMessage]`: omitting `ex` is an intentional metadata-only safety fix matching DW-339 (`4619f1e0`) and project-context #116/#141; the single new non-`[LoggerMessage]` call on the continuation error path is cosmetic `low`.
- **False (`edge-case-hunter` ×2)** — `ArchiveStateUnsupported` omitted in `GetFolderLifecycleStatusGatewayQueryHandler` and `GetRepositoryBindingGatewayQueryHandler`: repo-wide search across `src/` confirms nothing ever constructs `FolderLifecycleProjectionState.ArchiveUnsupported`, making `ArchiveStateUnsupported` unreachable in production.

## Implementation Notes

- The public schema-v3 catalog is sealed with the compiled Folders declarations in the signed callback tests. EventStore 5.5.1 reserves `RequiresDelegatedContext` for internal operations. The in-repo Gateway enrolls the 17 wire types for signed caller capture, and the receivers independently require the SDK-verified `authenticated-caller` binding.
- Optional task scopes require current durable evidence linking the caller and task to the folder and the supplied workspace. Q21 uses the existing durable task-to-folder binding so retained tasks remain readable within the authorized folder. The indexed search requires an authorized current workspace even when the task is omitted, and its continuation requires a visible hydrated result in the next bounded window.
- Public delegated calls receive safe denial because EventStore's authenticated-caller envelope does not carry independent grants for both principals. The internal owner callbacks retain their existing delegation protocol.
- The Folders Gateway maps the exact unavailable callback sentinel to a retryable HTTP 503 for its enrolled query routes. Shared EventStore ingress owns preservation of empty paging and blank cursor inputs, rejection of the original idempotency header, and the portable retry mapping.
- A Platform-owned Gateway needs the same query authority enrollment and a workload issuer that binds the query. Generic McpCli aggregate routing needs the reserved actor derivation for Q13 and Q35. The integration handoff is documented in [the operation declarations](../../../../../docs/contract/mcpcli-folders-operation-declarations.md#story-514-gateway-runtime-enrollment).

## Spec Change Log

- 2026-11-27. Corrected the Code Map's public route flag to match EventStore's schema-v3 validator. The approved intent and acceptance criteria are unchanged.

## Review Triage Log

| Reviewer | Finding | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| Blind | Platform Gateway authority enrollment | medium | defer | Platform composition currently enrolls Conversations query authority. Without Folders enrollment, it sends no verified caller binding for these wire types. |
| Blind | Generic McpCli provider actor derivation | medium | defer | The generic aggregate accessor uses the public reference and rejects a differing explicit ID. Provider callbacks require the exact derived reserved actor. |
| Blind | Gateway maps unavailable callback to HTTP 500 | medium | patch | EventStore 5.5.1 preserves the closed failure detail on its query exception but classifies it as internal error. The local Folders Gateway can safely recognize the exact sentinel. |
| Blind | Public ingress discards empty paging and blank cursors | medium | defer | EventStore normalizes these values before constructing the callback envelope. Their presence cannot be recovered by the Folders receiver. |
| Blind | Public ingress drops the idempotency header | medium | defer | The EventStore controller ignores the incoming header and creates a separate Dapr callback. The receiver can reject only a header present at its boundary. |
| Blind | Delegated caller admitted by a single-principal check | high | patch | The authenticated-caller binding omits a separately verified delegator grant. Current public checks authorize only the subject. |
| Blind | Q35 accepts historical-only authority | high | patch | The candidate catalog requires `create_folder`. The gateway adapter currently checks `provider_readiness_read` before provider resolution. |
| Blind | Q05 collapses distinct ACL actions before intersecting | high | patch | `manage_folder_access` and `archive_folder` both map to administer, so matching levels can imply an action the requester never held in both sets. |
| Blind | Q21 refuses a retained older task | medium | patch | The current-workspace predicate precedes the durable task reader, which already verifies folder binding, retention, source applicability and completion evidence. |
| Blind | Q34 probes Memories for a foreign workspace without a task | high | patch | The existing ownership check runs only with a supplied task and the search port receives the unverified workspace from the payload. |
| Blind | Q34 continuation reveals a foreign tail | medium | patch | The shared search handler uses raw source totals past a full page. The callback fixture proved that one foreign-only next page yielded a continuation. |
| Blind | Q25 includes commit and reconciliation evidence | high | patch | The adapter serializes the internal provider outcome directly. REST omits those fields and the evidence operations separately require `query_status`. |
| Edge | Task-scoped Q05 can report an unshared permission level | high | patch | Exact ACL and signed actions must be intersected before projection to permission levels. |
| Edge | Q21 denies retained task outcomes | medium | patch | The checkpoint's current task is narrower than the durable task row and its source proof. |
| Edge | Q34 omitted task bypasses workspace membership verification | high | patch | The untrusted workspace is used as search scope even when the task guard does not run. |
| Edge | Provider payload reference equal to tenant | medium | patch | The callback compares the raw reference to the tenant in addition to validating the derived reserved aggregate. Only the aggregate alias needs to fail. |
| Edge | Valid workspace entity rejected | medium | patch | Workspace-shaped payloads already carry an exact scope, but several dedicated handlers do not supply it for the envelope entity check. |
| Edge | Internal owner callbacks receive new header validation | medium | patch | Idempotency validation in the common endpoint intercepts delegated owner traffic before dispatch. |
| Edge | Missing caller proof with idempotency header returns HTTP 400 | medium | patch | The common endpoint validates the header before the SDK establishes caller authority. |
| Edge | Task predicate reads the current checkpoint as authority | false | reject | Complete folder ACL and revocation checks run first. The checkpoint proves the scope within that authorized folder and the requested query view remains untouched when the predicate denies. The task matrix requires a closed denial for mismatch. |
| Verification | Tests bypass real Gateway wire-type enrollment | medium | patch | The callback fixture manufactures a signed origin, so removal of the production configuration would leave it green. |
| Verification | Task test never varies an authorized caller | medium | patch | The test covers bad task and workspace IDs, but its other principal lacks the relevant folder grant. A caller with a valid grant and another actor's task exercises the ownership check. |
| Verification | Q05 permissions array is unasserted | medium | patch | Existing callbacks assert folder and freshness. Scoped and unscoped permission arrays exercise the action intersection. |
| Verification | Q35 missing-binding denial lacks an evidence-state assertion | medium | patch | An unintended evidence write would preserve both the denial body and provider call count. |
| Verification | Q03 test misses the projected digest | medium | patch | The test seeds the digest but checks only the operation ID, so the fallback placeholder could silently replace the evidence. |

## Verification

**Commands:**
- `dotnet build Hexalith.Folders.CI.slnx --configuration Release -p:UseHexalithProjectReferences=false -warnaserror -m:1` -- passed with 0 warnings and 0 errors.
- `dotnet tests/Hexalith.Folders.Server.Tests/bin/Release/net11.0/Hexalith.Folders.Server.Tests.dll -noLogo -noColor` -- 1,586 passed with 0 errors, failures, or skips. The default run did not select 11 pre-existing explicit Keycloak cases.
- `dotnet tests/Hexalith.Folders.Contracts.Tests/bin/Release/net11.0/Hexalith.Folders.Contracts.Tests.dll -noLogo -noColor -namespace Hexalith.Folders.Contracts.Tests.McpCli` -- 51 passed.
- `dotnet tests/Hexalith.Folders.Contracts.Tests/bin/Release/net11.0/Hexalith.Folders.Contracts.Tests.dll -noLogo -noColor -class Hexalith.Folders.Contracts.Tests.OpenApi.Pd10ConformanceSetTests` -- 21 passed.
- `dotnet tests/Hexalith.Folders.Testing.Tests/bin/Release/net11.0/Hexalith.Folders.Testing.Tests.dll -noLogo -noColor -class Hexalith.Folders.Testing.Tests.ScaffoldContractTests` -- 20 passed.

The final Gateway host and retry-mapping checks passed 14 tests. The focused core lane passed 81 tests across branch policy, operational persistence, effective permission scope, and indexed search. The final signed callback matrix and redaction tests passed against Dapr 1.19.1 with SQLite persistence. The disposable database contained 187 state rows, and the matrix checked persisted source values before querying all 17 handlers.

The local topology baseline command `run-with-temp aspire start --non-interactive --apphost src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj` stopped during the build. Tenants reported `Catalog SDK selection '5.5.1' is not qualified.` The Gateway host test verifies actual configured caller capture. A live Platform workload assertion issuer remains outside the verified scope.
