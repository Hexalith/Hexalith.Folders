---
title: "Fail-safe fallback authorization policy and sidecar-only app port — 28 high-depth review patches"
ticket: "2"
status: built
interactive: true
review: "medium"
baseline_revision: "cda8b6ce1286ab134f50ded9f770979f3e781dd3"
---

# Story 13.2 Review Patch Application Result

The [original plan](story-fail-safe-fallback-authorization-policy-and-sidecar-only-app-plan.md) preserves the approved scope and review history. This receipt owns the board status for entry 2.

The [epic requirements](../epic-security-and-operational-hardening.md#requirements) also cover command latency (R5), benchmark calibration (R6), provider retry and timeout budgets (R7), and operational signals (R10). The authorization checks below do not establish those outcomes.

On 2026-12-27, [hosted CI on the later CI/CD revision](https://github.com/Hexalith/Hexalith.Folders/actions/runs/52098006255/job/161092093017) failed the exact-probe case in `FoldersHostSecurityEnrollmentTests`. All 14 cases in that class passed locally on `2c331c6f` in Release. The hosted discrepancy remains open.

Applied all 28 confirmed review patches (2 resolved decisions D1 Option 1 and D2 Option 1 + 26 code/doc/test patches) recorded on 2026-12-26 in `story-fail-safe-fallback-authorization-policy-and-sidecar-only-app-plan.md`, plus 2 post-review fixes caught by the fresh two-group medium-depth review (`FoldersAuthenticationServiceCollectionExtensions.cs`).

## Verification & AC Proof

| ID | Implementation (`file:line`) | Executed Test / Command | Observed Result |
| --- | --- | --- | --- |
| D1 (R12 / S-10 Workers loopback confinement) | `src/Hexalith.Folders.Workers/FoldersWorkersHostComposition.cs:53-117`, `docs/operations/folder-permission-projection-recovery.md:12`, `docs/operations/production-observability.md:40,131` | `dotnet test --project tests/Hexalith.Folders.Workers.Tests/Hexalith.Folders.Workers.Tests.csproj -c Release --no-build`; `pwsh ./tests/tools/run-dapr-policy-conformance-gates.ps1 -SkipRestoreBuild -Configuration Release`; `pwsh ./tests/tools/run-production-observability-gates.ps1 -SkipRestoreBuild -Configuration Release` | Passed (`Workers.Tests` 369/369, `DaprPolicyConformanceTests` 16/16, `ProductionObservabilityConformanceTests` 9/9) |
| D2 (S-2 `ClockSkew=60s` / `1m` lockstep + JWT contract) | `src/Hexalith.Folders.Server/Authentication/FoldersAuthenticationServiceCollectionExtensions.cs:15-295`, `src/Hexalith.Folders.Server/Authentication/FoldersAuthSchemeValidator.cs:17-146`, `docs/exit-criteria/s2-oidc-validation.md:16`, `docs/adrs/0005-layered-authorization-and-oidc.md:22,30`, `docs/operations/production-identity-and-secrets.md:19`, `docs/sdk/authentication.md:64` | `dotnet test --project tests/Hexalith.Folders.Server.Tests/Hexalith.Folders.Server.Tests.csproj -c Release --no-build --filter-class Hexalith.Folders.Server.Tests.Authentication.FoldersProductionAuthenticationTests`; `tests/Hexalith.Folders.Testing.Tests`; `pwsh ./tests/tools/run-consumer-docs-gates.ps1 -SkipRestoreBuild -Configuration Release`; `pwsh ./tests/tools/run-adr-runbook-docs-gates.ps1 -SkipRestoreBuild -Configuration Release` | Passed (`FoldersProductionAuthenticationTests` 11/11, `Testing.Tests` 202/202, `ConsumerDocsConformanceTests` 34/34, `AdrRunbookDocsConformanceTests` 9/9) |
| R12 / R24 (Fallback auth, UI `[Authorize]`, `Routes.razor`, OIDC HTTPS/UserInfo, `IClient` & `ServerReadinessCheck`) | `src/Hexalith.Folders.UI/Components/Pages/_Imports.razor:1`, `src/Hexalith.Folders.UI/Components/Routes.razor:1-42`, `src/Hexalith.Folders.UI/CompositionRoot.cs:237-445`, `src/Hexalith.Folders.UI/Infrastructure/ServerReadinessCheck.cs:31-230` | `dotnet test --project tests/Hexalith.Folders.UI.Tests/Hexalith.Folders.UI.Tests.csproj -c Release --no-build`; `dotnet test --project tests/Hexalith.Folders.UI.E2E.Tests/Hexalith.Folders.UI.E2E.Tests.csproj -c Release --no-build` | Passed (`UI.Tests` 639/639 including `RoutesTests`, live Playwright `UI.E2E.Tests` 68/68) |
| R12 / S-10 (Loopback app-channel listener, startup binding cache, port collision, Unix/named pipe, declarative subscriptions, probe concurrency & cross-listener DoS isolation) | `src/shared/HostSecurity/DaprAppChannelBindingHolder.cs:1-44`, `src/shared/HostSecurity/DaprAppChannelBindingSettings.cs:19-215`, `src/shared/HostSecurity/DaprAppChannelHostBuilderExtensions.cs:21-250`, `src/shared/HostSecurity/DaprAppChannelStartupValidator.cs:6-44`, `src/shared/Ingress/FoldersIngress.cs:33-286`, `src/shared/Readiness/FoldersProbeEndpoints.cs:17-120`, `src/shared/Readiness/ReadinessRegistration.cs:15-160`, `docs/operations/container-images-and-dapr-app-ids.md:77-83` | `Workers.Tests` (369/369); `Server.Tests` (`DaprAppChannelAndBearerBoundaryTests`); `DaprPolicyConformanceTests` (16/16) | Passed |
| R14 / NFR74 (Inbound & outbound Bearer transport guard, `UserInfo` rejection, v1 OpenAPI 401 envelope, `/API/V2/*` case-insensitive canonical 401, pre-seam ingress human-only gating) | `src/shared/AdapterCore/BearerTransportPolicy.cs:11-75`, `src/shared/HostSecurity/BearerTransportGuardExtensions.cs:17-155`, `src/Hexalith.Folders.Server/FoldersServerHostComposition.cs:67-196`, `src/Hexalith.Folders.Server/Pd10V2CandidateCompatibilitySeam.cs:206-225,1870-1892` | `Server.Tests` (`DaprAppChannelAndBearerBoundaryTests`); `Mcp.Tests` (803/803); `Cli.Tests` (895 passed, 7 platform-skipped); `IntegrationTests` (904/904) | Passed |
| R1, R2, R3, R4, R8, R9, R16 / NFR76 (Retryable `503` vs fresh negative `404`/`403` across Layers 2–6, `ReauthorizeOrganizationAclMutationAsync`, `ReauthorizeCurrentAsync`) | `src/Hexalith.Folders/Authorization/LayeredFolderAuthorizationService.cs:70-86,142-190,425-445`, `src/Hexalith.Folders/Authorization/EventStoreAuthorizationValidationResult.cs:34-40`, `src/Hexalith.Folders/Authorization/DaprPolicyEvidenceResult.cs:38-45` | `Folders.Tests` (3,432 passed, 2 pre-existing skipped); `Server.Tests` (`OrganizationAclReauthorizationTests`, `DaprAppChannelAndBearerBoundaryTests`) | Passed |
| R11–R13 (PD10 conformance closure, compile/build/gate hygiene, XML docs) | `scripts/pd10-v2-story-owned-paths.txt`, `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml`, `src/shared/Readiness/{ReadinessRegistration,IReadinessSnapshotSource,LiveReadinessSnapshotSource,ObservationState}.cs` | `dotnet build Hexalith.Folders.CI.slnx -c Release --no-restore -m:1`; `Contracts.Tests` (750/750, `Pd10ConformanceSetTests` 26/26); `EventStore.Tests` (280/280); `Client.Tests` (481/481); `git diff --check` | Passed (0 warnings, 0 errors, clean diff) |
| Live cluster pod-network / Ingress TLS termination proof | Deployment manifests & live Kubernetes cluster (scoped to Story 13.7 / OQ12) | `NOT VERIFIED` (cluster/deployment scope deferred to Story 13.7) | `NOT VERIFIED` |

## Review

- **Executed level:** `medium` (two fresh read-only independent reviewers: Group 1 covering Host Security, Readiness, Ingress, Workers, Deployment Docs, and cross-group contracts; Group 2 covering Server Auth, Layered Authorization, PD10 v2 seam, UI Hardening/Readiness, and S-2 Docs).
- **Verdict:** Clean after single post-review fix pass.
- **Confirmed findings fixed:**
  1. `src/Hexalith.Folders.Server/Authentication/FoldersAuthenticationServiceCollectionExtensions.cs`: invoke `DisableOptionalReceiverFailClosed(options)` unconditionally ahead of `#if !HEXALITH_FOLDERS_EVENTSTORE_76` `JwtBearerAuthenticationContract.DisableOptionalReceiver(options)` so Debug source builds and EventStore > 7.6.0 retain fail-closed `TokenValidationParameters` and pass `InvalidConfigurationNeverSilentlyDowngradesJwtBearerOptions`.
  2. `src/Hexalith.Folders.Server/Authentication/FoldersAuthenticationServiceCollectionExtensions.cs`: added missing XML doc comments (`<summary>`, `<param>`, `<returns>`) on `internal static BuildJwtContractOptions` and `internal static TryValidateEndpointUri`.
- **Coverage gaps:** Live Kubernetes pod-network port-8081 non-exposure and reverse-proxy TLS termination topology ahead of `UseBearerTransportGuard` (both remain deferred to Story 13.7 / OQ12 per the Story 13.2 plan).
- **Rejected findings:** None.
