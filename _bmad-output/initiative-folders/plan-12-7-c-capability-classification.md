---
title: 'Story 12.7-C — Fail-before-admission confidential operation capability classification'
type: feature
ticket: 7
created: '2026-12-07'
status: in-progress
baseline_revision: 2b556942e03b0981d0b2ff69e494867d9866f248
route: full
route_source: auto
risk: high
review: ''
review_source: ''
lenses_ran: []
review_loop_iteration: 0
context:
  - _bmad-output/planning-artifacts/authority-relock/2026-09-17/A5-C9-PD8.md
  - _bmad-output/planning-artifacts/architecture.md
  - _bmad-output/initiative-folders/plan-12-7-b-alias-safe-key-rotation.md
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R7, R11, R13, R14, R15, R16

**Problem:** Slices 12.7-A and 12.7-B built the v1 HMAC tokenizer and alias-safe key rotation, and content/native endpoints already reject `ProtectionMode != "non_confidential"` with HTTP `422` `confidential_operation_not_durable`. However, there is no PD8 operation-capability classification model (`opaque-handle-restartable` vs `cleartext-required`) with local-persistence checks, no fail-before-admission gate across the remaining provider-backed mutating endpoints, and no UI `Correct_input` / non-reveal copy guard for `confidential_operation_not_durable`.

**Approach:** Add closed PD8 capability classification contracts and a fail-closed `(providerFamily, operationId, fieldId)` classifier that evaluates both remote opaque-handle proof and local D-8 persistence checks (`Git` metadata, checkout path, process-manager state, durable retry state, scratch disk). Wire a unified pre-admission capability gate into `Hexalith.Folders.Server` after authorization and before idempotency admission or any durable side effect, returning canonical HTTP `422` `confidential_operation_not_durable` for `cleartext-required` operations, and align `Hexalith.Folders.UI` error presentation and copy guards so no product/UI text promises any actor can reveal or recover confidential values.

## Boundaries & Constraints

**Always:**
- Classify every `(providerFamily, operationId, fieldId)` as `opaque-handle-restartable` or `cleartext-required`, failing closed to `cleartext-required` unless both remote opaque-handle proof and zero local cleartext persistence are verified.
- Enforce capability rejection strictly after authorization completes and strictly before idempotency admission (`IEventStoreGatewayClient.SubmitCommandAsync`), content upload, or any Dapr/EventStore/provider durable write.
- Emit the exact pinned PD10 Problem Details contract on rejection: HTTP `422`, `category: "validation_error"`, `code: "confidential_operation_not_durable"`, `retryable: false`, `clientAction: "correct_input"`, `details.visibility: "metadata_only"`, with zero cleartext or unauthorized existence leakage.
- Preserve existing `non_confidential` flows, OQ2 `file_policy_unavailable` fail-closed checks on content/native routes, and `ProviderCapabilityProfileFactory.ComputeFingerprint` compatibility (`LegacyFingerprintCompatibilityTests`).
- Use `StringComparison.Ordinal`, `StringComparer.Ordinal`, one C# type per `.cs` file, XML documentation on public/protected/internal members, and refresh `scripts/pd10-v2-story-owned-paths.txt` plus only `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml`.

**Never:**
- Do not implement event-write tokenizer substitution into domain events/projections/Memories egress or `FieldDisclosure.Withheld` UI rendering (Slice `12.7-D`), nor deployed sentinel/AppHost/E2E evidence (Slice `12.7-E`).
- Do not modify `hexalith.folders.v2.yaml`, `Pd10V2RuntimeResponseCatalog.g.cs`, generated client files, historical PD10 manifests, `tickets.toml`, `story-protect-confidential-operational-values-plan.md`, or `A5-C9-PD8.md`.
- Do not promise in any product, server, or UI text that any actor, including a tenant administrator, can reveal, recover, or unseal a confidential operational value.
- Do not weaken read-only UI constraints or change `ProvisionFolder` default-disabled posture.

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----|----------|--------------|---------------------------|----------------|
| R16 | Default provider operation classification | `github` or `forgejo` with `repository_creation`, `repository_binding`, `branch_ref_inspection`, `workspace_preparation`, `file_mutation_support`, or `commit_support` on confidential fields (`repository_name`, `branch_ref`, `file_path`, `commit_message`) | Classified `cleartext-required` with local-persistence evidence recording why | Unknown provider, operation, or field fails closed as `cleartext-required` |
| R16 | Local-persistence check overrides remote handle | Descriptor with `HasProvenOpaqueProviderHandle = true` but any local-persistence flag (`GitMetadata`, `CheckoutPath`, `ProcessManagerState`, `DurableRetryState`, `ScratchDisk`) `true` | Classified `cleartext-required`; attempting to construct `OpaqueHandleRestartable` throws | Fail-closed `ArgumentException` without echoing values |
| R16 | Proven opaque-handle-restartable admission | Descriptor with `HasProvenOpaqueProviderHandle = true` and all five local-persistence flags `false` for every confidential field of the command | Classified `opaque-handle-restartable`; request passes gate and reaches `gateway.SubmitCommandAsync` | No error expected |
| R7, R11, R16 | Pre-admission rejection on provider-backed routes | Active confidential override (`Folders:WorkspaceFilePolicy:ProtectionMode = confidential_cleartext_required` or tenant confidential field list); authorized POST/PUT to `CreateRepositoryBackedFolder`, `BindRepository`, `ConfigureBranchRefPolicy`, `PrepareWorkspace`, `AddFile`/`ChangeFile`/`RemoveFile`, `CommitWorkspace`, or native file/task routes | HTTP `422` (`validation_error`, `confidential_operation_not_durable`, `retryable: false`, `clientAction: "correct_input"`, `details.visibility: "metadata_only"`); zero gateway submissions, zero Dapr writes, zero content uploads | Zero sentinel cleartext, paths, repo names, refs, or commit messages echoed |
| R11, R16 | Authorization completes before confidential refusal | Unauthorized caller hits confidential-enabled mutation route | Safe denial (`404 resource_unavailable`) from authorization layer before capability gate executes | Never leaks confidential policy state or resource existence |
| R13, R16 | Per-tenant isolation & non-provider commands | Tenant A has confidential fields enabled; Tenant B does not; Tenant A invokes `CreateFolder`, `LockWorkspace`, `ReleaseWorkspaceLock`, `ArchiveFolder`, or `UpdateFolderAclEntry` | Tenant B provider mutations succeed; Tenant A non-provider metadata-only commands succeed; Tenant A provider `cleartext-required` mutations fail with `422` | Invalid configured protection mode or field ID fails closed without leaking config |
| R11, R13, R14, R16 | UI error presentation & non-reveal copy guard | `ConsoleErrorPresenter.FromException` receives `422` `confidential_operation_not_durable` with `ProblemDetailsClientAction.Correct_input` | `ClientAction == "correct_input"`, `ReasonToken == "confidential_operation_not_durable"`, explanation states no recoverable cleartext exists and no actor can reveal it | Sweep asserts no confidential error/UI copy promises admin or actor reveal/recovery/unsealing |

</frozen-after-approval>

## Code Map

- `src/Hexalith.Folders.Contracts/Confidentiality/ConfidentialCorrelationToken.cs` & `ConfidentialDisclosureState.cs` -- Existing 12.7-A/B public contracts; keep unchanged and co-locate new capability classification contracts here.
- `src/Hexalith.Folders/Providers/Abstractions/ProviderOperationCatalog.cs`, `ProviderCapabilityOperationRow.cs`, `ProviderCapabilityProfileFactory.cs` -- Canonical provider operation IDs and capability profile builder; reuse `ProviderOperationCatalog` constants and do not alter `ProviderCapabilityProfileFactory.ComputeFingerprint` (pinned by `LegacyFingerprintCompatibilityTests.cs:225`).
- `src/Hexalith.Folders/Queries/FileContext/WorkspaceFilePolicySnapshot.cs` & `src/Hexalith.Folders.Server/Content/ConfigurationWorkspaceFilePolicySource.cs` -- Existing `ProtectionMode` (`non_confidential` / `confidential_cleartext_required`) policy; keep OQ2 behavior intact and compose into the new tenant-aware policy source.
- `src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.Content.cs` (L69–131) & `FoldersDomainServiceEndpoints.cs` (L1329–3392) -- Existing `ContentProblem("confidential_operation_not_durable", ...)` / `PrivateContentProblem(...)` 422 ProblemDetails and all REST mutation handlers before `gateway.SubmitCommandAsync`.
- `src/Hexalith.Folders.Server/Content/WorkspaceNativeEndpoints.cs` (L56–58) & `FoldersServerServiceCollectionExtensions.cs` (L90–150) -- Native pre-admission confidential check and server DI registrations.
- `src/Hexalith.Folders.Server/Pd10V2CandidateCompatibilitySeam.cs` (L1035–1057) & `Pd10V2RuntimeResponseCatalog.g.cs` -- Already map `confidential_operation_not_durable` -> `correct_input`; do not edit generated catalog or `v2.yaml`.
- `src/Hexalith.Folders.UI/Services/ConsoleStatusText.cs` & `ConsoleErrorPresenter.cs` -- UI safe error explanations and `ProblemDetailsClientAction` mapper (currently missing `Correct_input`).
- `scripts/pd10-v2-story-owned-paths.txt` & `scripts/generate-pd10-v2-conformance-set.py` -- PD10 compile-input allowlist and pending manifest regenerator.

## Tasks & Acceptance

**Execution:**
- [ ] `src/Hexalith.Folders.Contracts/Confidentiality/` -- Add one-type-per-file public PD8 classification contracts (`ConfidentialOperationDurabilityClassification`, `ConfidentialOperationDurabilityClassificationExtensions`, `ConfidentialOperationalFieldCatalog`, `ConfidentialOperationLocalPersistenceCheck`, `ConfidentialOperationCapabilityDescriptor`, `ConfidentialOperationPolicySnapshot`, `ConfidentialOperationEvaluationResult`, `IConfidentialOperationPolicySource`, `IConfidentialOperationCapabilityClassifier`) -- Establishes the shared closed vocabulary (`opaque-handle-restartable` / `cleartext-required`), local-persistence proof invariant, and tenant policy/classifier seams across `Contracts`, `Folders`, `Server`, and `Workers`.
- [ ] `src/Hexalith.Folders/Providers/Abstractions/ProviderConfidentialCapabilityCatalog.cs` -- Implement fail-closed `IConfidentialOperationCapabilityClassifier` covering all `ProviderOperationCatalog` operations for `github` and `forgejo`, command-to-operation/field mapping for mutating commands, local-persistence checks, and optional verified capability overrides -- Enforces PD8 capability classification without altering legacy `ProviderCapabilityProfileFactory` fingerprints.
- [ ] `src/Hexalith.Folders.Server/Confidentiality/ConfigurationConfidentialOperationPolicySource.cs` & `ConfidentialOperationPreAdmissionGate.cs` -- Implement tenant-scoped policy resolution (honoring `Folders:WorkspaceFilePolicy:ProtectionMode` and `Folders:Confidentiality:*` with fail-closed invalid config handling) and the pre-admission gate returning canonical HTTP `422` `confidential_operation_not_durable` ProblemDetails -- Provides one server-wide pre-admission authority with non-disclosing diagnostics.
- [ ] `src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs`, `FoldersDomainServiceEndpoints.cs`, `Content/WorkspaceNativeEndpoints.cs` -- Register the classifier, policy source, and pre-admission gate in DI and invoke the gate after authorization/envelope/body validation and strictly before content uploads or `gateway.SubmitCommandAsync` across `CreateRepositoryBackedFolder`, `BindRepository`, `ConfigureBranchRefPolicy`, `PrepareWorkspace`, `FileMutationAsync`, `CommitWorkspace`, and native endpoints -- Closes the pre-admission gap across all provider-backed mutation routes while keeping OQ2 and non-provider routes intact.
- [ ] `src/Hexalith.Folders.UI/Services/ConsoleStatusText.cs` & `ConsoleErrorPresenter.cs` -- Add `ProblemDetailsClientAction.Correct_input => "correct_input"` and non-reveal explanation for `confidential_operation_not_durable` -- Ensures UI presents accurate, non-promising guidance for rejected confidential operations.
- [ ] `tests/Hexalith.Folders.Tests/Providers/Abstractions/ConfidentialOperationCapabilityCatalogTests.cs`, `tests/Hexalith.Folders.Server.Tests/ConfidentialOperationPreAdmissionTests.cs`, `tests/Hexalith.Folders.UI.Tests/ConfidentialCopyGuardTests.cs` -- Add unit, TestServer HTTP pre-admission, auth-ordering, tenant-isolation, and UI/product copy-guard tests covering every I/O Matrix row -- Proves fail-before-admission, zero durable side effects, zero leakage, and non-reveal copy invariants.
- [ ] `scripts/pd10-v2-story-owned-paths.txt` & `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` -- Add new closure source paths in ordinal order and regenerate only the pending PD10 candidate manifest -- Keeps `Pd10ConformanceSetTests` green without modifying pinned historical manifests.

**Acceptance Criteria:**
- R16: WHEN adapter capability classification evaluates any provider operation and confidential field, the classifier shall assign either `opaque-handle-restartable` or `cleartext-required`, incorporating both remote opaque-handle proof and local D-8 persistence checks and failing closed to `cleartext-required` on any unverified or local-cleartext requirement.
- R7, R11, R16: WHEN an authorized caller submits a `cleartext-required` confidential mutation to any provider-backed endpoint, the server shall reject the request before idempotency admission, content upload, or any durable write with HTTP `422` (`category: "validation_error"`, `code: "confidential_operation_not_durable"`, `retryable: false`, `clientAction: "correct_input"`, `details.visibility: "metadata_only"`) and zero cleartext leakage.
- R11, R13, R14, R16: WHEN `confidential_operation_not_durable` or confidential error copy is rendered in Server or UI surfaces, no text shall promise that any actor, including a tenant administrator, can reveal, recover, or unseal confidential operational values.

## Implementation Notes

## Plan Change Log

## Review Triage Log

## Design Notes

- **Preserve legacy capability fingerprints:** `LegacyFingerprintCompatibilityTests` pins `ProviderCapabilityProfileFactory.ComputeFingerprint` SHA-256 outputs. Rather than mutating `ProviderCapabilityOperationRow.Constraints` for existing callers, `ProviderConfidentialCapabilityCatalog` layers PD8 durability classification and local-persistence checks alongside `ProviderOperationCatalog`.
- **Unified policy composition:** Existing `Folders:WorkspaceFilePolicy:ProtectionMode` (`confidential_cleartext_required`) maps cleanly into `ConfigurationConfidentialOperationPolicySource` as all four C9 operational fields (`repository_name`, `branch_ref`, `file_path`, `commit_message`), while per-tenant `Folders:Confidentiality:Tenants:{tenantId}:ConfidentialFields` enables granular tenant-scoped overrides without breaking tests that omit `Folders:WorkspaceFilePolicy`.
- **Consistent 422 ProblemDetails helper:** Reuse the exact wire contract from `FoldersDomainServiceEndpoints.ContentProblem("confidential_operation_not_durable", ...)` (and `PrivateContentProblem` for native routes) rather than introducing divergent response shapes.

## Verification

**Commands:**
- `dotnet restore tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0 && dotnet build tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0` -- expected: 0 warnings, 0 errors.
- `dotnet tests/Hexalith.Folders.Tests/bin/Debug/net11.0/Hexalith.Folders.Tests.dll -noLogo -noColor -class Hexalith.Folders.Tests.Providers.Abstractions.ConfidentialOperationCapabilityCatalogTests` and `-class Hexalith.Folders.Tests.Helpers.LegacyFingerprintCompatibilityTests` -- expected: all tests pass, 0 skipped.
- `dotnet restore tests/Hexalith.Folders.Server.Tests/Hexalith.Folders.Server.Tests.csproj -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0 && dotnet build tests/Hexalith.Folders.Server.Tests/Hexalith.Folders.Server.Tests.csproj -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0` -- expected: 0 warnings, 0 errors.
- `dotnet tests/Hexalith.Folders.Server.Tests/bin/Debug/net11.0/Hexalith.Folders.Server.Tests.dll -noLogo -noColor -class Hexalith.Folders.Server.Tests.ConfidentialOperationPreAdmissionTests`, `-class Hexalith.Folders.Server.Tests.MutationEnvelopeEndpointMatrixTests`, `-class Hexalith.Folders.Server.Tests.Pd10V2ConfidentialRefusalOrderingTests`, and `-class Hexalith.Folders.Server.Tests.Pd10RuntimeProblemVocabularyConformanceTests` -- expected: all tests pass, 0 skipped.
- `dotnet restore tests/Hexalith.Folders.UI.Tests/Hexalith.Folders.UI.Tests.csproj -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0 && dotnet build tests/Hexalith.Folders.UI.Tests/Hexalith.Folders.UI.Tests.csproj -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0 && dotnet tests/Hexalith.Folders.UI.Tests/bin/Debug/net11.0/Hexalith.Folders.UI.Tests.dll -noLogo -noColor -class Hexalith.Folders.UI.Tests.ConfidentialCopyGuardTests` and `-class Hexalith.Folders.UI.Tests.ConsoleErrorPresenterTests` and `-class Hexalith.Folders.UI.Tests.ConsoleStatusTextTests` -- expected: all tests pass, 0 skipped.
- `python3 scripts/generate-pd10-v2-conformance-set.py --repository-root .` -- expected: deterministic update of `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` only.
- `dotnet restore tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0 && dotnet build tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0 && dotnet tests/Hexalith.Folders.Contracts.Tests/bin/Debug/net11.0/Hexalith.Folders.Contracts.Tests.dll -noLogo -noColor -class Hexalith.Folders.Contracts.Tests.OpenApi.Pd10ConformanceSetTests` -- expected: all 21 PD10 conformance tests pass, 0 skipped.
- `dotnet format whitespace` across touched `.csproj` projects with `--verify-no-changes` -- expected: exit 0.
