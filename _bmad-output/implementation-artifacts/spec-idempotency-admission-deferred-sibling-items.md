---
title: 'Complete eligible Durable Mutation Idempotency and Admission deferred work'
type: 'bugfix'
created: '2026-12-01'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
baseline_commit: 'f865b0d214948814aeb9fdd3d660bfd11feb99b8'
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Complete up to seven eligible deferred items across sibling subjects that share a common parent, starting from the highest-priority eligible item in `_bmad-output/implementation-artifacts/deferred-work.md` (severity order, then ledger order). Assign a dedicated subagent to implement and verify each item, commit each implementation separately using a Conventional Commit message referencing the deferred-work item ID, run the full build and test suite (fixing and separately committing any failures), mark verified items as done in the deferred-work list, push directly to `main`, and report completed items, skipped items with reasons, build and test results, remaining open count, and any shortfall.

</frozen-after-approval>

## Implementation Notes

Baseline commit: `f865b0d214948814aeb9fdd3d660bfd11feb99b8`. `L` references identify legacy entries by their line number at that baseline. Priority order follows explicit severity (`high`, `medium`), then untagged ledger order across numbered `DW-*` and legacy `L<line>` entries.

### Parent Subject Selection and Shortfall

- All 7 severity-tagged open entries were ineligible: `DW-329` (high), `DW-330` (high), `DW-319` (medium), `DW-343` (medium), and `DW-344` (medium) are already resolved; `DW-317` (medium) is blocked on a governed OpenAPI Contract Spine revision and consumer regeneration; `DW-357` (medium) is blocked on a cross-owner freshness policy agreement with `Hexalith.EventStore`.
- All 66 untagged open numbered `DW-*` entries (`DW-1`..`DW-356`) are already resolved, obsolete, or blocked (governed Contract Spine / OpenAPI, unfinished backlog stories, external repositories, or explicit `Keep open` decision).
- In untagged ledger order from `L2357`, every entry through `L2432` is already resolved (`L2357`, `L2361`, `L2377`, `L2381`, `L2385`, `L2389`, `L2408`, `L2412`), obsolete (`L2397`, `L2418`, `L2420`), or blocked (`L2393`, `L2424`, `L2428`, `L2432`).
- The highest-priority eligible item is `L2436`, which selects the parent subject **Durable Mutation Idempotency and Admission** (Story 12.6 / Folders Command Idempotency Gates and EventStore Canonical Intent Adapters).
- Two sibling items under this parent were eligible and completed (`L2436`, `L2440`). All other sibling items under this parent are already resolved, obsolete, or blocked, leaving a **shortfall of 5** against the 7-item target.

### Completed Implementation Commits

| Entry | Commit | Change |
| --- | --- | --- |
| `L2436` | `9b8bc9641f8729fb28211c0fac2bbb120de7e084` | Removed the pre-append `TryGetIdempotencyFingerprint` short-circuit from `OrganizationAclTenantGate` while retaining atomic `AppendIfFingerprintAbsent` enforcement; updated gate tests to prove zero pre-append lookups across accepted, replay, conflict, and append-race paths; refreshed the pending PD10 v2 conformance manifest. |
| `L2440` | `09cf15c8f5bf55d4679b8461e81230c95ec25de6` | Wired server-derived `credentialScope` via `FoldersCanonicalIntentBuilder.ReadCredentialScope` across `PrepareWorkspace`, `MutateFiles` (legacy single and decorated batch paths), `CommitWorkspace`, and `ConfigureBranchRefPolicy`, declared `credential: true` in `FoldersCommandCatalog`, updated golden canonical fixtures, added adapter tests, and refreshed the pending PD10 v2 conformance manifest. |
| Review fix | `a908b8c420a47aaf8c89c74629bbfd06107b70e7` | Rejected any caller-supplied `credentialScopeClass` (case-insensitively) on the four newly scoped adapters (whose downstream payloads forbid `credentialScopeClass`), rejected item-level `credentialScopeClass` in `MutateFiles` `changes[]`/`items[]`, rejected alternate casing on `BindRepository`/`CreateRepositoryBackedFolder`, added semantic-field variation and XML doc coverage, tightened pre-stream assertions in `OrganizationAclTenantEvidenceGateTests`, and refreshed the pending PD10 v2 conformance manifest. |

### Skipped Entries (Priority Chain and Sibling Group)

| Ledger reference | Disposition |
| --- | --- |
| `DW-329`, `DW-344` | Already resolved: `.github/workflows/ci.yml:63` and `tests/tools/run_complete_project_tests.py` execute `tests/Hexalith.Folders.Server.Tests`. |
| `DW-330` | Already resolved: `ProviderOperationSourceResolutionResult.cs` was fixed in `5245ed9f`; `dotnet format whitespace` exits 0. |
| `DW-317` | Blocked: approved REST alignment requires a governed OpenAPI Contract Spine revision and regenerated consumers. |
| `DW-319` | Already resolved: `FolderCanonicalErrorMapper` has live production callers in `FolderDomainProcessor` and `FoldersDomainServiceEndpoints`. |
| `DW-343` | Already resolved: GitHub replay fixtures supply `PriorCanonicalRepositoryId` (`f3337bf0`); `GitHubProviderTests` passes 192/192. |
| `DW-357` | Blocked: requires a cross-owner freshness policy decision between Folders and external `Hexalith.EventStore`. |
| `DW-1`..`DW-356` (66 untagged open) | Already resolved, obsolete, or blocked (governed Contract Spine / OpenAPI, unfinished backlog stories, external repos, or explicit `Keep open`). |
| `L2357`, `L2361` | Already resolved: Forgejo test doubles implement `DisposeAsync()`; GitHub replay fixtures pass. |
| `L2377`, `L2381`, `L2385`, `L2389`, `L2408`, `L2412`, `L2444`, `L2835` | Already resolved: intent adapters registered via shared `FoldersCatalogAdapters.Create()`; `MessageId` split from `IdempotencyKey`; `Fresh` fallback removed in `src/`; durable admission runs before `/process`; commit `a20127cb` added `## Current Generated OQ8 Inventory` (14 mutations + 35 reads including `UpdateFolderAclEntry`, `ConfigureProviderBinding`, `ConfigureBranchRefPolicy`); parity oracle generator fails closed on missing 5-cell matrix; `Hexalith.Folders.EventStore.csproj` no longer references `Hexalith.Folders`. |
| `L2397`, `L2418`, `L2420`, `L3183` | Obsolete: historical Sep 2026 dirty tree (`L2397`), historical Story 11.2 review note (`L2418`), umbrella duplicate of closed `DW-351` and resolved `L2408`/`L2412` (`L2420`), and EventStore replays committed terminal results before `/process` (`L3183`). |
| `L2393`, `L2424`, `L2428`, `L2432`, `L2815`, `L3089`, `L3362`, `L3372` | Blocked: OQ8 durable matrix requires unfinished Epic 12 stories and governed OQ8 closure (`L2393`, `L2424`); `RepositoryProvisioningProcessManager` lacks a production `HandleAsync` caller (`L2428`); retiring `AppendIfFingerprintAbsent` on admitted execution paths without breaking direct `/process` tests requires a trusted EventStore admission-context signal (`L2432`); cached-replay disposition and read-ingress `Idempotency-Key` rejection belong to external `Hexalith.EventStore` (`L2815`, `L3362`, `L3372`); `MutateWorkspaceFile` fingerprint presence markers require a fingerprint versioning decision under backlog Story 11.8/11.12 (`L3089`). |

## Review Triage Log

One context-free Blind Hunter review covered `f865b0d2..09cf15c8` (80.47 kB, floor 9) and reported 12 findings:

- **Medium, deferred (Finding 1).** Synchronous `IIdempotencyIntentAdapter.CreateIntent` fixes `CredentialScope` to `"provider_binding"` across all six provider-facing adapters (`BindRepository`, `CreateRepositoryBackedFolder`, `ConfigureBranchRefPolicy`, `PrepareWorkspace`, `MutateFiles`, `CommitWorkspace`); distinguishing rotated `nonSecretCredentialReference` values on the same binding requires an async/state-aware EventStore admission scope seam. Recorded as a new deferred-work entry.
- **False (Finding 2).** No production EventStore deployment or persisted idempotency records exist yet; `legacy-canonical-intents.json` and `legacy-idempotency-descriptors.json` are current-policy test snapshots updated on each catalog evolution (matching commits `fc6613b9`, `b9ac1212`, `05247925`, `ca2af2ae`).
- **Medium, fixed (Finding 3).** `CommitWorkspacePayload`, `BranchRefPolicyPayload`, `PrepareWorkspacePayload`, `FileMutationPayload`, and `GatewayCommandPayloadTranslator` reject `credentialScopeClass`; updated `FoldersCanonicalIntentBuilder.ReadCredentialScope(root, allowExplicitFixedValue: false)` on all four newly scoped adapters so caller-supplied `credentialScopeClass` (even `"provider_binding"`) is rejected at admission instead of consuming an idempotency key.
- **Medium, fixed (Finding 4).** `ReadCredentialScope` now scans properties case-insensitively (`StringComparison.OrdinalIgnoreCase`) and rejects non-exact casing (`"CredentialScopeClass"`) on all six adapters.
- **False (Finding 5).** `ConfigureProviderBinding` already hashes `non_secret_credential_reference` directly in its semantic payload and does not invoke an external provider with a bound credential; local folder/lock/ACL commands are not external-provider-credential-scoped.
- **Medium, fixed (Finding 6).** Added `RejectCredentialScopeProperty` enforcement on `MutateFiles` `changes[]` and legacy `items[]` elements, asserted `CredentialScope == "provider_binding"` in `EquivalentPathMetadataShouldProduceTheSameCanonicalIntent`, and covered legacy `items[]` batch payloads.
- **Low/Medium, fixed (Finding 7).** Added semantic-field variation tests to `PrepareWorkspaceIdempotencyIntentAdapterTests` and `ConfigureBranchRefPolicyIdempotencyIntentAdapterTests`, decorated-v2 `credentialScopeClass` rejection cases, and boundary values (`""`, `" provider_binding "`, `true`, `{}`, `[]`, `"CredentialScopeClass"`).
- **Low, fixed (Finding 8).** Added missing `/// <summary>` XML documentation to the newly added public test methods in `CommitWorkspaceIdempotencyIntentAdapterTests` and `MutateFilesIdempotencyIntentAdapterTests`.
- **False (Finding 9).** `Pd10ConformanceSetTests` intentionally scopes manifest coverage to `.cs`/`.csproj` compile inputs under `scripts/pd10-v2-coverage-roots.txt` (pre-existing design; 21/21 pass).
- **False (Finding 10).** `OrganizationAggregate.Handle` checks `state.IdempotencyFingerprints` at lines 18–23 before any zero-event branch (`MissingEntry`, `AlreadyApplied`); in production, EventStore durable admission runs before `/process` and the actor serializes writes; sibling `OrganizationProviderBindingTenantGate` uses the identical `if (result.Events.Count == 0) return result;` pattern.
- **False (Finding 11).** Removing `TryGetIdempotencyFingerprint` from public `IOrganizationAclRepository` would be a breaking public API change on the packable `Hexalith.Folders` library; sibling `IFolderRepository` and `IOrganizationProviderBindingRepository` preserve the method for the same reason.
- **Low, fixed / false (Finding 12).** Added missing `AppendsAttempted == 0` / `EventsAppended == 0` assertions on pre-stream rejection tests in `OrganizationAclTenantEvidenceGateTests`. The unhandled `OrganizationAclAppendOutcome` throw is pre-existing fail-loudly code on an unreachable enum value (`false`).

## Verification

All checks ran on the final code commit (`a908b8c420a47aaf8c89c74629bbfd06107b70e7`):

- `dotnet restore Hexalith.Folders.CI.slnx -p:Configuration=Release -p:UseNuGetDeps=true -m:1 -nr:false` and `dotnet build Hexalith.Folders.CI.slnx -c Release -p:UseNuGetDeps=true --no-restore -warnaserror -m:1 -nr:false`: **Build succeeded, 0 Warnings, 0 Errors**.
- `dotnet format whitespace Hexalith.Folders.CI.slnx --verify-no-changes --no-restore --include ./src/ ./tests/ ./samples/`: **exit 0**.
- `python3 -m pytest -q scripts/tests`: **76 passed, 89 subtests passed**.
- All 15 .NET test projects passed individually (**9,467 passing tests**, 0 failed, 0 errors, 0 skipped; 18 explicit opt-in Not Run across `Hexalith.Folders.Tests` [2] and `Hexalith.Folders.AppHost.Tests` [16]):
  - `Hexalith.Folders.Sample.Tests`: 10/10
  - `Hexalith.Folders.Cli.Tests`: 812/812
  - `Hexalith.Folders.Client.Tests`: 447/447
  - `Hexalith.Folders.Contracts.Tests`: 789/789
  - `Hexalith.Folders.EventStore.Tests`: 218/218
  - `Hexalith.Folders.IntegrationTests`: 888/888
  - `Hexalith.Folders.LoadTests.Tests`: 12/12
  - `Hexalith.Folders.Mcp.Tests`: 760/760
  - `Hexalith.Folders.Testing.Tests`: 152/152
  - `Hexalith.Folders.Tests`: 2,659 passed (2 explicit opt-in Forgejo Not Run)
  - `Hexalith.Folders.UI.Tests`: 558/558
  - `Hexalith.Folders.Workers.Tests`: 208/208
  - `Hexalith.Folders.AppHost.Tests`: 177 passed (16 explicit opt-in AppHost Not Run)
  - `Hexalith.Folders.UI.E2E.Tests`: 64/64
  - `Hexalith.Folders.Server.Tests` (via `tests/tools/run_complete_project_tests.py`): 1,702 passed in main pass + 11 passed in disposable Keycloak component verifier pass (**1,713/1,713 passed**).
- After closing `L2436` and `L2440` and recording 1 deferred follow-up for dynamic binding-resolved credential-reference rotation, **204 strictly open deferred-work entries** remain in `_bmad-output/implementation-artifacts/deferred-work.md` (73 numbered `DW-*` entries with `status: open`, 120 structured legacy `- source_spec:` entries, and 11 freeform legacy bullets; 216 total without an explicit `status: done` line when including 12 historical `status: resolved*` entries).
