---
title: "Consolidate EventStore gateway doubles and rejection conformance"
ticket: 17
status: built
baseline_revision: "c585138bd95dba7923e9783ecff4fca1694d48ec"
interactive: true
review: medium
blocked_at: "2027-01-01"
blocked_reason: "Conditional closure stopped on 2027-01-01: hosted CI is red on 5bf26795 (https://github.com/Hexalith/Hexalith.Folders/actions/runs/53124799009) and cf8b0c3b (https://github.com/Hexalith/Hexalith.Folders/actions/runs/53131574846) due to Story 11.19's Contracts.Tests E2E doc-count drift, and earlier run 53003782133 on cd50eea2 (after ee61b842) passed all 11.17/11.18 unit, Contracts (750/750), Client (481/481), Folders (3434), Server (2253+11), and IntegrationTests suites but failed in AppHost.Tests FoldersDevelopmentCatalogCompositionTests.SelectedOwnerCatalogBindsFinalAppIdsAndKeepsAllIntentPolicies (RouteCatalogUnavailableException). Close once hosted CI on HEAD passes green."
---

# Gateway doubles and rejection conformance

[Decision and sequencing](../stories-11-17-11-18-result.md). The two internal helpers in `Hexalith.Folders.Testing/Gateway` share the existing project dependencies. Server and Integration tests supply `FolderCanonicalErrorMapper.ForDomain`. No Server dependency, public package API or production registration changed.

Use the recorder only to check request shape and order, including failed submissions. The in-process gateway exercises the callback and wire result. Neither double proves real admission, actor persistence or deployment. The real gateway-to-actor gate remains separate.

## Gateway inventory

A scan of module and test C# source found 22 declarations and two dynamic constructions before consolidation. Nine declarations and the two specialized dynamic constructions remain. Source paths below omit the common `tests/Hexalith.Folders.Server.Tests/` prefix unless stated otherwise.

| Original implementation | Files or consumers | Disposition |
| --- | --- | --- |
| `RecordingEventStoreGatewayClient` | `ArchiveFolderEndpointTests`, `BranchRefPolicyEndpointTests`, `ConfigureProviderBindingEndpointTests`, `CreateFolderEndpointTests`, `FolderAclEndpointTests`, `MutationEnvelopeEndpointMatrixTests`, `RepositoryBackedFolderEndpointTests`, `TransportParityConformanceTests`, `WorkspaceLockEndpointTests` | Use one request recorder in Testing. Preserve request identity and order, scripted responses and failure injection. |
| `RecordingGatewayClient` | `ConfidentialOperationPreAdmissionTests` | Use the same recorder for submission and no-call checks. |
| `CapturingGatewayClient` | Integration `EndToEnd/GoldenLifecycleParityTests` | Require one recorded submission and check exact identifier and payload shape. |
| `InProcessRejectionPropagatingGatewayClient` | Previously linked from `tests/shared/Parity`. Integration archive, context search, golden lifecycle, mixed surface, workspace content and rejection tests | Move into Testing. Bind the real server error mapper from each test host. |
| `InProcessProcessForwardingGatewayClient` | `ConfidentialEventWriteBoundaryTests`, `ConfidentialOperationPreAdmissionTests`, `ConfidentialSafetyQualificationTests` | Register the canonical acceptance double through `ConfidentialProcessFixture`. Preserve transport causation, actor, callback isolation where used and in-memory event leakage checks. Only the rejection code reaches the updated failure diagnostics. |
| `ThrowingEventStoreGatewayClient` | `ConfigureProviderBindingEndpointTests` | Retain unexpected exception to test the generic failure path. |
| `UnsupportedGatewayClient` | `WorkspaceStatusEndpointTests`, `WorkspaceCleanupStatusEndpointTests` | Retain both named no-call sentinels. |
| `Substitute.For` | Integration `Routing/RoutingModeTestHost` | Retain zero-call proof for retired routes. |
| `SourceHeadBoundaryProxy.Create` | `CurrentSdkSourceHeadBoundaryTests` | Retain absent, unsupported and unavailable stream evidence. |
| `ProvisioningQualificationStreams` | `Provisioning/ProvisioningQualificationStreams` | Retain opt-in, read-only qualification stream and sequence reader. |
| `OperationalStatusNativeSource` | `tests/shared/OperationalStatus` | Retain read-only operational status source. |
| `WorkspaceContentProductionGateway` | `WorkspaceContentProductionGateway` | Retain scripted status, erasure and stream observations. No general acceptance claim. |
| `NativeContentGateway` | `tests/shared/NativeContent/NativeContentGateway.cs` lines 105–115 | Retain native actor, queue and persisted stream fixture. It forwards the native payload when present, otherwise emits accepted or rejected status with a fixture-specific AppendConflict fallback on rejection. The endpoint reads persisted rejection evidence. `WorkspaceOperationEvidenceTests.NativePostFinalizationRejectionPreservesRejectionWhenCallbackCancels` verifies the 409 and 503 paths plus exact retained codes. This fixture cannot establish generic gateway mapping. |

## Review

Independent two-pass review covered callers, wire semantics, the project boundary, exceptional fixtures, inventory and governance. The first review found that the guard missed later proxy type arguments and mistook generic consumers for doubles. The guard now matches proxy factories across type arguments. Tests cover second and third positions, ordinary collections and service lookups. Independent re-review passed after these fixes and verified the PD10 hash. The extra YAML delimiter identified in the draft result was removed.

## Verification & AC Proof

| Requirement | Evidence | Result |
| --- | --- | --- |
| R1, R3, R8 · package boundary and provenance | SDK 11.0.101, Release package restore and serialized CI solution build, EventStore 8.1.1. Existing project references and public contracts retained. PD10 inventory regenerated twice and byte-compared. NuGet transitive audit covered 33 projects. | Pass. Zero build warnings or errors and no reported vulnerable packages. |
| R2, R4 · acceptance and rejection | IntegrationTests includes golden lifecycle, mixed-surface handoff, archive and content process tests, request identity, replay, canonical status, reason, correlation and malformed evidence. | 919 passed, no skips. |
| R5 · generated parity and contract checks | Contracts and contract parity | 750 passed and 12 gate categories passed. All 33 PD10 checks passed again after incorporating the unrelated UI test from patch base `22b6b769` into the inventory. |
| R6 · automated inventory | GatewayDoubleConformanceTests checks the allowed file and name pairs across source, including linked and conditional files. It detects declarations and known proxy factories with lexical patterns. Unfamiliar factories can require an additional pattern. | 11 passed within IntegrationTests. |
| R7 · persistence, replay, denials | EventStore.Tests including McpCliGatewayToActorPersistenceTests exercises real admission and the actor, checking retained metadata, sequence and events. Testing.Tests covers project boundaries. | 280 and 202 passed, no skips. |
| R7, R8 · consumer scenarios, redaction and least privilege | Server hook including explicit workload controls, redaction and safety gates | 338 redaction checks passed. Safety passed 71 contract checks, runtime classes, four loopback hosts and CLI/MCP stdio. The complete Server hook passed all 2,250 tests (2,239 ordinary plus 11 explicit Keycloak cases), with an unchanged assembly digest. |

Whitespace and analyzer gates passed, including a focused repeat on the guard after review. One Contracts run overlapped the guard edit and caught two stale PD10 values. Regeneration and the full rerun cleared both. An overlapping compilation replaced the Server test assembly during its first hook and the package identity control failed. The 23 binding cases passed with stable binaries. No assertion or gate was disabled.

No deployed acceptance claim. No 12.3 performance run.
