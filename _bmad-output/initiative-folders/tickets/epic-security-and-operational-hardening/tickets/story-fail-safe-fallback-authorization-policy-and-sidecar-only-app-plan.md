---
title: 'Fail-safe fallback authorization policy and sidecar-only app port'
type: bugfix
ticket: '2'
created: '2026-12-17'
status: in-progress
baseline_revision: '75342a54011f8f8ba99233d3da3db410c17a18c5'
route: full
route_source: pinned
risk: high
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 0
context:
  - _bmad-output/initiative-folders/tickets/epic-security-and-operational-hardening/epic-security-and-operational-hardening.md
  - _bmad-output/initiative-folders/architecture-folders/architecture-folders.md
  - docs/deployment/supported-mvp-profile.md
  - docs/operations/dapr-policy-conformance.md
  - docs/contract/authorization-matrix.md
  - docs/governance/approval-policy.md
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R1, R2, R3, R4, R5, R6, R7, R8, R9, R10, R11, R12, R13 (Story 13.2; `FR9–FR10`, `NFR74`, `NFR76`, `NFR84`, `S-10`, `HXF-SEC-003`; Jerome authorized scoped execution 2026-12-17 under `docs/governance/approval-policy.md`)

**Problem:** Readiness `/ready` is anonymously exposed on Server and Workers, `Hexalith.Folders.UI` lacks a fail-closed fallback policy and non-Development HTTPS OIDC enforcement, Dapr callbacks share the single container port `8080` instead of a loopback-isolated `app-port` absent from Services/Ingress, Workers lacks startup `APP_API_TOKEN` validation, incoming bearer credentials lack non-HTTPS/non-loopback pre-handling rejection, and stale/malformed/conflicting authority paths still carry retryability/bypass gaps.

**Approach:** Enforce fail-closed fallback authorization and liveness-only public exposure across Folders hosts, bind Dapr callbacks to a dedicated loopback app-channel listener mapped to `dapr.io/app-port` with per-workload `dapr.io/app-token-secret`/`APP_API_TOKEN` startup checks and constant-time `dapr-api-token` verification, reject non-HTTPS/non-loopback bearer credentials before application handling, and align stale/malformed/conflicting authority handling to v2 `503` vs fresh negative `404` with single safe-denial audit and zero hidden-resource leakage.

## Boundaries & Constraints

**Always:**
- Enforce `R1`–`R4`, `R9`, `R11`–`R13` (`NFR74`, `NFR76`, `NFR84`, `S-10`): preserve ordered 6-layer authorization (`JwtValidation -> EventStoreClaimTransform -> TenantAccessFreshness -> FolderAcl -> EventStoreValidator -> DaprDenyByDefaultPolicy`), pre-observation denial, single metadata-only denial audit, and zero secret/token/path/existence leakage across responses, logs, and diagnostics.
- Bind each callback-hosting workload's per-workload secret to both `dapr.io/app-token-secret` and `APP_API_TOKEN` (`valueFrom.secretKeyRef`), constant-time compare `dapr-api-token` via `DaprAppChannelToken.Verify`, and isolate callbacks to a loopback listener omitted from container/Service/Ingress ports.
- Keep one C# type per `.cs` file, `StringComparison.Ordinal`, `CultureInfo.InvariantCulture`, XML docs on public/protected/internal members, and refresh `scripts/pd10-v2-story-owned-paths.txt` + the PD10 conformance manifest on any covered compile-input change.

**Never:**
- Encroach on `13.1` (provider SSRF), `13.3` (`0600` credential files), `13.4` (real readiness snapshot sources & UI readiness health), `13.5` (alerts & production Dapr statestore/resiliency), `13.6` (rate limits/timeouts/body caps/`IsSensitiveDiagnosticValue`), or `13.7` (full production/preproduction Kubernetes manifests, topology spread, PDBs, regional recovery drill, OQ12/OQ13 closure).
- Modify `references/` submodules, `planning-story-manifest.yaml`, historical approvals/digests, or weaken `DaprPolicyConformanceTests` / `Pd10ConformanceSetTests` / `ScaffoldContractTests`.
- Expose `APP_API_TOKEN`, bearer tokens, or secret material in logs, Problem Details, manifests, or tests.

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----|----------|--------------|---------------------------|----------------|
| R12 | Unclassified / missing route policy | Endpoint lacks policy or late-replaced without metadata | Fallback denies (`401`/`403`) or fails startup inventory before listening | Zero handler execution |
| R12 | Public vs liveness exposure | Anonymous `GET` to `/alive`, `/health`, `/ready`, UI, APIs, callbacks | Only liveness succeeds anonymously; protected/UI/callback routes deny (`401`/`403`) | Single metadata-only denial |
| R12 | Direct public or pod-network callback access | `POST /process`, `/project`, `/tenants/events`, `/folders/events` on non-loopback listener/port | Rejected at listener boundary before channel/handler dispatch (`403`/`404`) | No handler/state effect |
| R12 | Callback `APP_API_TOKEN` & `dapr-api-token` | Absent `APP_API_TOKEN` at non-Dev startup; missing, duplicate, wrong, mixed-auth, or valid `dapr-api-token` on loopback `app-port` | Startup fails on absent secret; missing/duplicate/wrong/mixed returns `401`; valid invokes handler (mTLS/app-ID/topic controls verified) | Constant-time compare; zero token logs |
| R1, R2, R9 | Wrong tenant / wrong app ID / sidecar timeout | Cross-tenant claim mismatch, unauthorized Dapr app ID, or sidecar/authority timeout | Wrong app ID returns `403`; wrong tenant returns safe denial (`404` v2); timeout/unavailable returns `503` | Single safe-denial audit; zero existence leak |
| R12 | Non-HTTPS / non-loopback bearer | `Authorization: Bearer ...` on plaintext HTTP non-loopback host/endpoint | Rejected before auth/application handling | Metadata-only `401` / client pre-send exception |
| R8, R12 | Stale/malformed/conflicting vs fresh negative authority | Stale, malformed, conflicting, or unavailable tenant/ACL/claim evidence vs fresh negative fact on v2 | Unusable authority returns retryable `503` (`read_model_unavailable`); fresh negative returns non-retryable `404` (`tenant_access_denied`) | Distinct `503` vs `404`, never conflated |

## Approved Decisions (Jerome, 2026-12-18)

1. **Q1 — Readiness `/ready` exposure (Option A):** Protect `/ready` via `.RequireAuthorization(authenticatedPolicy)` (`HumanPolicy` on Server, `SidecarChannelPolicy` on Workers), leaving only `/alive` and `/health` (liveness) anonymous; switch `FoldersAspireModule.WithHttpHealthCheck` to `/alive` and update `docs/operations/production-observability.md` plus health/enrollment tests.
2. **Q2 — Loopback Dapr app-channel listener (`dapr.io/app-port`) & Aspire compatibility (Option A):** Configure a dedicated loopback port (`Folders:Dapr:AppChannelPort` = `8081` in `deploy/dapr/production/sidecar-config-bindings.yaml` with `dapr.io/app-port: "8081"`, keeping `<ContainerPort Include="8080" />` only) in `Server` and `Workers`, bound exclusively to `127.0.0.1`/`::1`, failing non-Dev startup if missing or bound non-loopback (and failing non-Dev Workers startup if `APP_API_TOKEN` is missing), rejecting callbacks on the public port and human routes on the callback port, while permitting `Development`/Aspire `ContainerSidecar` single-endpoint wiring when `AppChannelPort` is unset.
3. **Q3 — `Hexalith.Folders.UI` (`folders-ui`) hardening scope (Option A):** Keep `folders-ui` as a non-callback host (no `APP_API_TOKEN` / `dapr.io/app-port`), and harden `UI` with fail-closed `FallbackPolicy`, protected Razor/static routes (preserving OIDC and `UI.E2E.Tests` `HermeticTest`), anonymous `/alive`, non-Dev `RequireHttpsMetadata=true` + `https://` `Authority`, and inbound non-HTTPS/non-loopback bearer rejection.
4. **Q4 — V1 vs V2 `503`/`404`/`403` scope & bearer transport guard (Option A):** Keep `V1Only` default and historical `/api/v1` `403` contract intact; fix `Pd10V2CandidateCompatibilitySeam` (`IsHuman` enforcement, v2 `503` vs `404`), `FolderPermissionEvidenceResult` (`FolderAclStale` `Retryable: true`), `LayeredFolderAuthorizationService` stale/malformed/conflicting handling, inbound non-HTTPS/non-loopback bearer rejection in `Server` and `UI`, and HTTPS/loopback bearer-send validation in `UI`'s `BearerTokenDelegatingHandler` (leaving `FoldersClientOptions.BaseAddress` permissive for unauthenticated/test clients).

</frozen-after-approval>

## Code Map

- `src/shared/Readiness/FoldersProbeEndpoints.cs` (replaced retired `src/Hexalith.Folders.ServiceDefaults/Extensions.cs` in Story 11.9/13.4) -- `MapFoldersProbeEndpoints`: maps anonymous GET-only bodyless `/alive` and `/health` (`LivenessTag`) and policy-protected GET-only bodyless `/ready` (`HumanPolicy` on Server public listener, `SidecarChannelPolicy` on Workers loopback app-channel listener).
- `src/Hexalith.Folders.Server/FoldersServerHostComposition.cs` (L46-210) & `FoldersServerModule.cs` (L158-171) -- `AddEventStoreDomainService` (`AddEventStoreHttpHostSecurity` fallback + `EventStoreDomainServiceSecurityStartupValidator`), `UseFoldersServerPipeline` (calls `UsePd10V2CandidateCompatibilitySeam` before `UseEventStoreHttpHostSecurity`), single default Kestrel listener.
- `src/Hexalith.Folders.Workers/FoldersWorkersHostComposition.cs` (L26-93) & `FoldersWorkersModule.cs` (L45-71, 133-273) -- Registers `AddEventStoreHttpHostSecurity()` (no `EventStoreDomainServiceSecurityStartupValidator` for `APP_API_TOKEN` startup check); single listener; callbacks `/dapr/subscribe`, `/tenants/events`, `/folders/events`, `/maintenance/folder-permissions/reset`.
- `src/Hexalith.Folders.UI/{Program.cs,CompositionRoot.cs,Configuration/FoldersAuthenticationOptions.cs,Components/Routes.razor}` -- Plain `AddAuthorization()` (`FallbackPolicy` null), `<RouteView>`, `RequireHttpsMetadata` default `false` without non-Dev HTTPS validation, no `/alive` probe.
- `src/Hexalith.Folders.Server/Pd10V2CandidateCompatibilitySeam.cs` (L129-270, 402-578) -- Runs before `UseAuthorization`; checks `ITenantContextAccessor` without `EventStoreHttpHostSecurityExtensions.IsHuman`; maps `LayeredFolderAuthorizationService` outcomes to v2 `401`/`404`/`503`.
- `src/Hexalith.Folders/Authorization/{FolderPermissionEvidenceResult.cs,LayeredFolderAuthorizationService.cs,TenantAccessAuthorizer.cs}` -- `FolderPermissionEvidenceResult.FromStatus(Stale)` (`L46`) sets `Retryable: false`; `AuthorizeCoreAsync` non-`requireCompleteFreshness` paths keep `MalformedEvidence`/`ReplayConflict` non-retryable.
- `src/shared/AdapterCore/BearerTransportPolicy.cs` (L6-44) & `src/Hexalith.Folders.Client/FoldersClientServiceCollectionExtensions.cs` (L58-77) -- Reuse/share `BearerTransportPolicy` rules for Server/UI inbound middleware (and Client if confirmed).
- `deploy/dapr/production/sidecar-config-bindings.yaml` (L60-148), `Directory.Build.targets` (L61-63), `src/Hexalith.Folders.Aspire/FoldersAspireModule.cs` (L263-315) -- `dapr.io/app-token-secret` + `APP_API_TOKEN` already paired; `dapr.io/app-port` absent; `Directory.Build.targets` exposes port `8080` only; `ContainerSidecar` uses `AppEndpoint = "http"` for host-side `daprd`; `FoldersAspireModule:267` uses `.WithHttpHealthCheck("/ready")`.
- `docs/operations/{production-observability.md,container-images-and-dapr-app-ids.md}`, `scripts/pd10-v2-story-owned-paths.txt`, `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` -- Docs & PD10 manifest to keep synchronized.
- **Baseline note:** `main` advanced to `75342a54011f8f8ba99233d3da3db410c17a18c5` (`v2.7.1`, fixing the earlier `Server.Tests` and `IntegrationTests` regressions). Verify against current `main`.

## Tasks & Acceptance

**Execution:**
- [x] Harden host authorization & startup checks across `src/Hexalith.Folders.ServiceDefaults/Extensions.cs`, `src/Hexalith.Folders.Server/FoldersServerHostComposition.cs`, `src/Hexalith.Folders.Workers/FoldersWorkersHostComposition.cs`, and `src/Hexalith.Folders.UI/{Program.cs,CompositionRoot.cs,Configuration/FoldersAuthenticationOptions.cs,Components/Routes.razor}` -- enforce fallback policy, readiness exposure per Approved Decision Q1 (Option A), UI OIDC HTTPS/auth parity per Approved Decision Q3 (Option A), and non-Dev Workers `APP_API_TOKEN` startup validation -- closes host policy and startup misconfiguration gaps.
- [x] Add loopback-isolated Dapr app-channel listener & `dapr.io/app-port` boundary across `src/shared/` (or host extensions), `Server`, `Workers`, `deploy/dapr/production/sidecar-config-bindings.yaml`, and `FoldersAspireModule.cs` per Approved Decision Q2 (Option A) -- bind Dapr callbacks exclusively to loopback `AppChannelPort` omitted from `<ContainerPort>`, reject callback routes on the public listener and human routes on the app-channel listener -- prevents direct public/pod-network callback bypass.
- [x] Add inbound non-HTTPS/non-loopback Bearer transport guard (and UI `BearerTokenDelegatingHandler` check per Approved Decision Q4, Option A) in `Server`/`UI` before authentication/application handling -- rejects plaintext non-loopback bearer credentials with metadata-only `401`.
- [x] Fix `Pd10V2CandidateCompatibilitySeam.cs`, `FolderPermissionEvidenceResult.cs`, and `LayeredFolderAuthorizationService.cs` per Approved Decision Q4 (Option A) -- enforce `IsHuman` on v2, set `FolderAclStale` `Retryable: true`, and map stale/malformed/conflicting/unavailable authority evidence to v2 `503` vs fresh negative `404` with one safe-denial audit and zero hidden-resource leaks.
- [x] Add/update unit, host-Kestrel port-boundary, and conformance tests in `Tests` (`Server.Tests`, `Workers.Tests`, `UI.Tests`, `UI.E2E.Tests`, `Contracts.Tests`, `IntegrationTests`) covering all I/O Matrix rows (absent/wrong/missing/correct secret, constant-time compare, real Kestrel public vs loopback port denial, fallback/metadata enumeration, mTLS/app-ID/topic controls, bearer HTTPS/loopback, v2 `503` vs `404`, metadata-only audit/logs) and refresh `scripts/pd10-v2-story-owned-paths.txt`, PD10 conformance YAML, and docs.

**Acceptance Criteria:**
- R12 (`NFR76`, `NFR84`, `S-10`): WHEN route authorization metadata is absent, malformed, or replaced after startup, the system shall deny requests via fallback policy or fail startup before listening with zero handler execution.
- R12 (`S-10`): WHEN the deployed hosts expose HTTP listeners, the system shall restrict Dapr callbacks to a loopback-bound `app-port` omitted from Services/Ingress, reject direct public or pod-network callback access, and bind per-workload `dapr.io/app-token-secret` and `APP_API_TOKEN` with constant-time `dapr-api-token` verification and fail-closed startup.
- R1, R2, R3, R4, R8, R9, R12 (`NFR74`, `NFR76`): WHEN bearer credentials arrive over non-HTTPS/non-loopback transport or authoritative authorization evidence is stale, malformed, conflicting, or unavailable, the system shall reject credentials pre-handling, emit one metadata-only safe-denial audit, return v2 `503` for unusable authority, and preserve non-retryable `404` for fresh negative facts without hidden-resource leaks.

## Implementation Notes

- Protected `/ready` in `src/shared/Readiness/FoldersProbeEndpoints.cs` (replacing retired `src/Hexalith.Folders.ServiceDefaults/Extensions.cs`) via `.RequireAuthorization(authenticatedPolicy)` (`HumanPolicy` on Server public listener, `SidecarChannelPolicy` on Workers loopback `8081` listener per D1 Option 1), keeping only GET-only bodyless `/alive` and `/health` anonymous; updated `FoldersAspireModule.cs` `.WithHttpHealthCheck("/alive", ...)` and `docs/operations/production-observability.md`.
- Added shared `src/shared/HostSecurity/` (`DaprAppChannelOptions`, `IDaprAppChannelConnectionFeature`, `DaprAppChannelConnectionFeature`, `DaprAppChannelRoutePolicy`, `DaprAppChannelBindingSettings`, `DaprAppChannelBindingHolder`, `DaprAppChannelStartupValidator`, `DaprAppChannelHostBuilderExtensions`, `BearerTransportGuardExtensions`) linked into Server/Workers/UI without new project references.
- Configured `dapr.io/app-port: "8081"` + `Folders__Dapr__AppChannelPort: "8081"` in `deploy/dapr/production/sidecar-config-bindings.yaml` for `hexalith-folders-server` and `hexalith-folders-workers` while keeping `<ContainerPort Include="8080" Type="tcp" />` only, plus loopback Kestrel listener isolation and startup validation (missing/colliding/non-loopback bindings using shared `ResolveDefaultHttpPort`, and missing Workers `APP_API_TOKEN` outside Development).
- Hardened `Hexalith.Folders.UI` (`FallbackPolicy`, `DefaultPolicy`, `RequireHttpsMetadata = true`, non-Development HTTPS `Authority` & metadata enforcement without `Test` exemption, `@attribute [Authorize]` on all `@page` components, `<AuthorizeView>` + `<AuthorizeRouteView>` with Fluent UI V5 `<FluentText>`, protected Razor/static routes, anonymous `/alive`, `UseBearerTransportGuard()`, cookie-free `LoopbackBypassProxy` SDK client handler, prefix-preserving `ServerReadinessCheck`, and `BearerTransportPolicy.Validate` rejecting `UserInfo` URIs).
- Updated `Pd10V2CandidateCompatibilitySeam.cs` (`IsHuman` + workload/mixed credential rejection ahead of pre-seam `UseFoldersIngress`, case-insensitive `IsCandidatePath`, conflicting claim vs accessor identity `503`, canonical `/api/v2/*` insecure bearer rejection + single audit), `FolderPermissionEvidenceResult.cs` (`FolderAclStale` and `Malformed`/`_` `Retryable: true`), `EventStoreAuthorizationValidationResult.cs` / `DaprPolicyEvidenceResult.cs` (`Malformed()` `Retryable: true`), and `LayeredFolderAuthorizationService.cs` (retryable malformed/unavailable/conflicting authority evidence across all layers including `ReauthorizeOrganizationAclMutationAsync` and `ReauthorizeCurrentAsync`), plus tests and PD10 conformance artifacts (`scripts/pd10-v2-story-owned-paths.txt`, `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml`).
- Verified `tests/tools/run-dapr-policy-conformance-gates.ps1` after Story 11.16 replaced the retired static script selector; all `DaprPolicyConformanceTests` pass.

## Plan Change Log

- 2026-12-18: Jerome approved all recommended Open Question options (Q1A, Q2A, Q3A, Q4A) and froze the plan (`status: ready-for-dev`, `baseline_revision: 75342a54011f8f8ba99233d3da3db410c17a18c5`).
- 2026-12-26: Jerome approved high-depth review decisions D1 Option 1 (confine all Workers `SidecarChannelPolicy` routes `/ready`, `/`, `/maintenance/folder-permissions/reset` to loopback `8081`) and D2 Option 1 (align frozen S-2 `ClockSkew` to `60 seconds` / `1 minute` matching upstream `Hexalith.EventStore` `JwtBearerAuthenticationContract` across all four normative S-2 docs). Trace alignment note (without altering `<frozen-after-approval>`): Epic 13 requirement IDs corresponding to `NFR74`, `NFR76`, and `NFR84` in `epic-security-and-operational-hardening.md` are `R14`, `R16`, and `R24` respectively (in addition to `R1`–`R13`).

## Review Triage Log

| # | Lens | Finding Summary | Verdict | Route | Evidence |
|---|------|----------------|---------|-------|----------|
| 1 | quick | `IsServerCallbackPath` omits `/internal/folders/v1/provisioning/lookup` and `/internal/routing/catalog*` | high | patch | Verified in `FoldersServerHostComposition.cs:207-224`, `FolderProvisioningEndpoints.cs:31-35`, and `RouteCatalogEndpointExtensions.cs:27-51`: those 7 workload-authenticated endpoints are not in `EventStoreDomainServiceRoutes.Operational`, so dual-listener mode rejects them (`404`) on `8081` while leaving them reachable on `8080`. |
| 2 | quick | `UseBearerTransportGuard()` before v2 seam returns non-canonical 401 and skips `IPd10AuthorizationAuditSink` on `/api/v2/*` | high | patch | Verified in `BearerTransportGuardExtensions.cs:17-39` and `FoldersServerHostComposition.cs:182-195`: emits `code: "authentication_denied"`, `clientAction: "no_action"`, `details.visibility: "metadata_only"`, no `correlationId`, and zero audit records instead of canonical PD10 `AuthenticationRequired` + audit. |
| 3 | quick | Layer 4 (`FolderAcl`) `Malformed` and unsupported action token still return `Retryable: false` | high | patch | Verified in `FolderPermissionEvidenceResult.cs:48-49` (`Malformed`/`_` = `Retryable: false`) and `LayeredFolderAuthorizationService.cs:238-292`: `FolderAuthorizationDenialMapper.cs:76-78` turns `Retryable: false` `AuthorizationEvidenceMalformed` into `403` instead of `503`. |
| 4 | quick | `AuthorizeTenantFolderCreationAsync` omits `AuthenticationDenied` handling (`404` vs `401`) | medium | defer | Verified in `Pd10V2CandidateCompatibilitySeam.cs:1390-1401` vs `570-582`: omits `AuthenticationDenied` for reserved `"system"` tenant; pre-existing on `main` and untouched by this change (`deferred-work.md`). |
| 5 | quick | `DaprAppChannelBindingSettings` fails `AddHexalithFoldersContainers` (`ContainerSidecar`) when `AppChannelPort` is unset in Production | false | reject | Disproved by `FoldersAuthSchemeValidator.cs:40-62` (already requires HTTPS OIDC outside Development), `docs/evidence/mcpcli-folders-handoff/container-smoke/Program.cs:133-135` (explicitly sets `ASPNETCORE_ENVIRONMENT=Development`), and Approved Decision Q2 requiring non-Dev startup failure when `AppChannelPort` is unset. |
| 6 | quick | `DaprAppChannelBindingSettings` hardcodes `8080` default port collision check instead of `inContainer ? 8080 : 5000` | medium | patch | Verified in `DaprAppChannelBindingSettings.cs:20,91-98` vs `DaprAppChannelHostBuilderExtensions.cs:64-68`: outside containers with no explicit URLs, `AppChannelPort=5000` passes validation and collides at bind time while `8080` is falsely rejected. |
| 7 | quick | Missing XML docs on `UseUiPipeline`, `NormalizePath`, and `DaprAppChannelBindingSettings` `<param>` tags | low | patch | Verified in `CompositionRoot.cs:187`, `DaprAppChannelHostBuilderExtensions.cs:158`, and `DaprAppChannelBindingSettings.cs:13-18` against Story 13.2 `Always` and `hexalith-llm-instructions.md:177-178`. |

## Design Notes

- Keep shared transport/listener validation helpers under `src/shared/` linked via `<Compile Include=...>` to respect `tests/fixtures/scaffold-project-references.xml` without introducing cross-project references (`DependencyDirectionTests` / `ScaffoldContractTests`).
- Keep `Directory.Build.targets` `<ContainerPort Include="8080" Type="tcp" />` unchanged so the separate loopback callback port (e.g. `8081`) is never published in container port metadata or exposed on Services/Ingress.
- Preserve `deploy/dapr/production/accesscontrol.yaml` mTLS (`daprsystem.yaml`), deny-by-default target policies, and topic scopes validated by `DaprPolicyConformanceTests`.

## Verification

**Commands:**
- `dotnet restore Hexalith.Folders.CI.slnx -p:Configuration=Release && dotnet build Hexalith.Folders.CI.slnx -c Release --no-restore -m:1` -- expected: 0 warnings, 0 errors (use targeted Debug source builds if verifying source-mode edits without FrontComposer conflict).
- `dotnet test --project tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj -c Release --no-build` -- expected: `Pd10ConformanceSetTests`, `DaprPolicyConformanceTests`, `ContainerImageConformanceTests`, `ProductionObservabilityConformanceTests`, `ConsumerDocsConformanceTests` pass.
- `dotnet test --project tests/Hexalith.Folders.Server.Tests/Hexalith.Folders.Server.Tests.csproj -c Release --no-build` -- expected: security/enrollment/listener/bearer/PD10 tests pass (note pre-existing `McpCliGatewayQueryHandlersTests` 2/58 regression if still present on `main`).
- `dotnet test --project tests/Hexalith.Folders.Workers.Tests/Hexalith.Folders.Workers.Tests.csproj -c Release --no-build` -- expected: all Workers tests pass.
- `dotnet test --project tests/Hexalith.Folders.UI.Tests/Hexalith.Folders.UI.Tests.csproj -c Release --no-build` and `tests/Hexalith.Folders.Client.Tests` / `UI.E2E.Tests` -- expected: all pass.
- `pwsh ./tests/tools/run-dapr-policy-conformance-gates.ps1 -SkipRestoreBuild -Configuration Release` and `git diff --check` -- expected: pass / clean.

## Code Review

### 2026-12-26

> **Code review complete.** 0 `decision-needed`, 28 `patch`, 5 `defer`, 5 rejected.

- Review level: `high` (10 parallel subagents across all 6 active lenses + 1 fresh `gap-sweep` subagent, sharded across 53 files covering Story 13.2 `75342a54..e37b4a8a` and adjacent probe/auth seams shifted by Stories 11.9, 13.4, and `e0d67ad9`; `cleanroom: false`, zero `failed_layers`; Jerome resolved D1 -> Option 1 and D2 -> Option 1 on 2026-12-26 and left all patches as action items).

#### Resolved Decisions (converted to Patches — left as action items)

- [ ] [Review][Patch] (Resolved D1 · Option 1 approved 2026-12-26 by Jerome) Confine all `SidecarChannelPolicy` (`APP_API_TOKEN`) Workers routes (`/ready`, `/`, and `/maintenance/folder-permissions/reset`) strictly to loopback `8081` (`IsWorkersCallbackPath`, removing `IsWorkersSharedOperatorPath`), leaving only anonymous `/alive` and `/health` on public port `8080`, and update tests/docs [src/Hexalith.Folders.Workers/FoldersWorkersHostComposition.cs:77,104-117]
- [ ] [Review][Patch] (Resolved D2 · Option 1 approved 2026-12-26 by Jerome) Align frozen S-2 `ClockSkew` to `60 seconds` (`1 minute`) matching upstream `Hexalith.EventStore` `JwtBearerAuthenticationContract` and update all four normative S-2 docs (`docs/exit-criteria/s2-oidc-validation.md:16`, `docs/adrs/0005-layered-authorization-and-oidc.md:22,30`, `docs/operations/production-identity-and-secrets.md:19`, `docs/sdk/authentication.md:64`) in lockstep under `docs/governance/approval-policy.md` [src/Hexalith.Folders.Server/Authentication/FoldersAuthenticationServiceCollectionExtensions.cs:95,128]

#### Patches

- [ ] [Review][Patch] UI `<AuthorizeRouteView>` is inert because zero `@page` components or `_Imports.razor` declare `@attribute [Authorize]` [src/Hexalith.Folders.UI/Components/Routes.razor:16-20]
- [ ] [Review][Patch] Production permission-recovery and dead-letter replay runbook instructs `port-forward ... 18080:8080` for `/folders/events` and `/tenants/events`, which now return `404` on port `8080` [docs/operations/folder-permission-projection-recovery.md:12]
- [ ] [Review][Patch] Shifted `e0d67ad9` Server JWT contract adapter silently downgrades validation under `HEXALITH_FOLDERS_EVENTSTORE_76`, breaks `MetadataAddress`-only Production configs and `Test` environments, leaks legacy `SigningKey` fallback when `Authority` is set, runs `FoldersAuthSchemeValidator` post-bind (`IHostedService`), and lacks negative validator/contract tests [src/Hexalith.Folders.Server/Authentication/FoldersAuthenticationServiceCollectionExtensions.cs:92]
- [ ] [Review][Patch] `LayeredFolderAuthorizationService.ReauthorizeOrganizationAclMutationAsync` leaves `MalformedEvidence` and `ReplayConflict` non-retryable (`403` instead of `503`), masked by `ShouldBeOneOf` in `OrganizationAclReauthorizationTests` [src/Hexalith.Folders/Authorization/LayeredFolderAuthorizationService.cs:73]
- [ ] [Review][Patch] Incomplete retryable `503` propagation for malformed/unavailable/conflicting authority evidence in Layer 2 (`!IsPresent` / conflicting `TenantId`/`PrincipalId`), `ReauthorizeCurrentAsync`, and sibling `EventStoreAuthorizationValidationResult.Malformed()` / `DaprPolicyEvidenceResult.Malformed()` [src/Hexalith.Folders/Authorization/LayeredFolderAuthorizationService.cs:149]
- [ ] [Review][Patch] `DaprAppChannelHostBuilderExtensions` skips `RemoteIpAddress`, fails open on null `LocalIpAddress` outside `TestServer`, misses declarative subscriptions (`DomainRouteCatalogSidecarMetadata`) in `CollectTopicRoutes`, and falls through to `ListenAnyIP(0)` on Unix/named pipe bindings [src/shared/HostSecurity/DaprAppChannelHostBuilderExtensions.cs:119]
- [ ] [Review][Patch] UI SDK client (`IClient`) shares a pooled `CookieContainer` (`UseCookies = true`) across operator sessions/tenants, omits `LoopbackBypassProxy` on loopback HTTP, and `BearerTransportPolicy.IsAllowed` permits credential-bearing `UserInfo` URIs [src/Hexalith.Folders.UI/CompositionRoot.cs:294]
- [ ] [Review][Patch] `Routes.razor` screens `ContainsDisclosureLeak` before `<AuthorizeRouteView>`, ignores query parameter keys, uses raw `<p role="alert">` instead of Fluent UI V5 `<FluentText>`, and has zero bUnit tests [src/Hexalith.Folders.UI/Components/Routes.razor:8]
- [ ] [Review][Patch] `DaprAppChannelBindingSettings` gates default-port collision on `!isDevelopment`, misclassifies empty `Kestrel:Endpoints` children without `Url` (dropping the public listener), and lacks tests for `http_ports`/`https_ports`/`Kestrel:Endpoints` collisions, non-IP `AppChannelAddress`, and `[::1]` [src/shared/HostSecurity/DaprAppChannelBindingSettings.cs:109]
- [ ] [Review][Patch] `BearerTransportGuardExtensions.IsAllowedBearerTransport` fails open when only one of `RemoteIpAddress` or `LocalIpAddress` is `null` outside `TestServer` [src/shared/HostSecurity/BearerTransportGuardExtensions.cs:100]
- [ ] [Review][Patch] Default `BearerTransportGuardExtensions` 401 ProblemDetails omits required v1 OpenAPI `correlationId` and `details.evidenceSource`, and duplicates `BearerTransportPolicy.IsAllowed` with IPv4-mapped IPv6 (`::ffff:127.0.0.1`) drift [src/shared/HostSecurity/BearerTransportGuardExtensions.cs:17]
- [ ] [Review][Patch] `Pd10V2CandidateCompatibilitySeam.IsCandidatePath` uses case-sensitive `StringComparison.Ordinal`, causing `/API/V2/...` insecure-bearer requests to miss canonical PD10 401 envelope and audit [src/Hexalith.Folders.Server/Pd10V2CandidateCompatibilitySeam.cs:1870]
- [ ] [Review][Patch] Pre-seam `UseFoldersIngress` on `/api/v2/*` executes for authenticated workload-claim and mixed-credential requests before `Pd10V2CandidateCompatibilitySeam` denies them as non-human with canonical `401` and audit [src/Hexalith.Folders.Server/FoldersServerHostComposition.cs:190]
- [ ] [Review][Patch] UI non-Development OIDC `Authority` validation exempts `ASPNETCORE_ENVIRONMENT=Test` and accepts embedded `UserInfo` credentials, query strings, fragments, and blank hosts [src/Hexalith.Folders.UI/CompositionRoot.cs:187]
- [ ] [Review][Patch] UI `ServerReadinessCheck` leaks uncaught `UriFormatException` on malformed `BaseAddress`, checks `BaseAddress` before session `access_token`, omits `dependency_unavailable` on secondary failing checks, and `UiReadinessTests` masks `UserInfo` rejection behind an unlistening port [src/Hexalith.Folders.UI/Infrastructure/ServerReadinessCheck.cs:27]
- [ ] [Review][Patch] Readiness probe concurrency cap holds slots across rejected `503 probe_busy` writes on Server/Workers/UI, and Server/Workers probes omit `HttpMethodMetadata` (`GET`), allowing bodyless non-GET `/ready` requests to bypass `FoldersIngress.IsProbe` [src/shared/Readiness/FoldersProbeEndpoints.cs:40]
- [ ] [Review][Patch] `ReadinessRegistration.AddFoldersReadiness` lacks numeric `DAPR_HTTP_PORT` parsing and root-path/empty-query/empty-fragment validation on `DAPR_HTTP_ENDPOINT` before appending `/v1.0/invoke/` [src/shared/Readiness/ReadinessRegistration.cs:58]
- [ ] [Review][Patch] Inbound bearer guard tests use invalid sentinels (non-discriminating), omit `IsHttps`/spoofed-`Host`/null-IP tests, Server lacks absent-`APP_API_TOKEN` startup test, and `WorkersDaprAppChannelBoundaryTests` does not clear ambient configuration sources [tests/Hexalith.Folders.Server.Tests/Security/DaprAppChannelAndBearerBoundaryTests.cs:106]
- [ ] [Review][Patch] Production deployment docs omit mandatory `dapr.io/app-port: "8081"`, `Folders__Dapr__AppChannelPort: "8081"`, loopback-only `Folders:Dapr:AppChannelAddress`, and non-exposure of port `8081` [docs/operations/container-images-and-dapr-app-ids.md:75]
- [ ] [Review][Patch] Non-frozen Story 13.2 plan sections cite deleted `src/Hexalith.Folders.ServiceDefaults/Extensions.cs` and a retired `run-dapr-policy-conformance-gates.ps1` failure; record `R14`/`R16`/`R24` trace alignment in `Plan Change Log` [_bmad-output/initiative-folders/tickets/epic-security-and-operational-hardening/tickets/story-fail-safe-fallback-authorization-policy-and-sidecar-only-app-plan.md:69]
- [ ] [Review][Patch] Missing XML doc comments (`<param>`/`<returns>`/`<summary>`) on modified/added `internal` and `public` members [src/shared/Readiness/ReadinessRegistration.cs:15]
- [ ] [Review][Patch] (`gap-sweep`) Cross-listener DoS and rate-limit bucket collision: unauthenticated public `/alive`/`/health` requests with a body bypass `FoldersIngress.IsProbe`, collide with `SidecarChannelPolicy` callbacks in `(false, null, null)`, and saturate the host-wide `"http"` concurrency limiter shared with loopback `8081` callbacks [src/shared/Readiness/FoldersProbeEndpoints.cs:40]
- [ ] [Review][Patch] (`gap-sweep`) `UseFoldersDaprAppChannelBoundary` lazily re-resolves configuration on the first HTTP request (`Lazy<T>`) instead of reusing the startup-resolved binding, risking permanent cached `500` outages (including `/alive`) or Development boundary disablement on reload [src/shared/HostSecurity/DaprAppChannelHostBuilderExtensions.cs:95]
- [ ] [Review][Patch] (`gap-sweep`) `DaprAppChannelBindingSettings.ResolvePublicAddresses` / `AddPorts` short-circuits on delimiter-only `ASPNETCORE_URLS=";"` and silently skips malformed, out-of-range, or `0` port tokens in `http_ports`/`https_ports` [src/shared/HostSecurity/DaprAppChannelBindingSettings.cs:156]
- [ ] [Review][Patch] (`gap-sweep`) `ReadinessRegistration.AddFoldersReadiness` defers `DAPR_API_TOKEN` header addition into the lazy singleton factory without trimming/validating, leaking `HttpClient`/`SocketsHttpHandler` and throwing `FormatException` on every `/ready` probe when CR/LF or invalid chars are present [src/shared/Readiness/ReadinessRegistration.cs:70]
- [ ] [Review][Patch] (`gap-sweep`) `ServerReadinessCheck` uses root-relative `new Uri(address, "/ready")`, stripping path prefixes from `Folders:Client:BaseAddress` preserved by `IClient` and misrouting operator Bearer tokens to the origin root [src/Hexalith.Folders.UI/Infrastructure/ServerReadinessCheck.cs:46]

#### Deferred

- [x] [Review][Defer] (`gap-sweep`, high) Server outbound `IEventStoreGatewayClient` / `FoldersGatewayHumanBearerHandler` relays human Bearer tokens to default plaintext `http://eventstore` with `AllowAutoRedirect = true`, pooled `UseCookies = true`, and no `BearerTransportPolicy.Validate` [src/Hexalith.Folders.Server/FoldersServerHostComposition.cs:103] — deferred: pre-existing untouched lines outside Story 13.2's diff and outside Q4's UI-scoped outbound bearer guard; coordinate with Aspire/Dapr sidecar service invocation (`AddEventStoreDaprServiceInvocation`) or HTTPS `EventStore:Gateway:BaseAddress`.

- [x] [Review][Defer] Untouched 11 lateral v1 query handlers map `AuthorizationEvidenceMalformed` and retryable `EventStoreValidatorDenied` to `403` instead of `503` [src/Hexalith.Folders/Queries/Audit/AuditMapping.cs:15] — deferred: pre-existing untouched v1 query handlers outside this diff; v2 calls already return `503` via `Pd10V2CandidateCompatibilitySeam.AuthorizeAsync` and Story 13.2 Q4 preserves `/api/v1` `403` compatibility.
- [x] [Review][Defer] Reverse-proxy / Ingress TLS termination without `UseForwardedHeaders` ahead of `UseBearerTransportGuard` would reject remote human Bearer calls with `401` [src/shared/HostSecurity/BearerTransportGuardExtensions.cs:79] — deferred: PLAUSIBLE high; settling check: verify Kubernetes production TLS termination manifests in Story 13.7 / OQ12 and either confirm end-to-end TLS to Kestrel or wire `UseForwardedHeaders` with explicit `KnownProxies`/`KnownNetworks` ahead of `UseBearerTransportGuard`.
- [x] [Review][Defer] Pre-ingress authentication and `/api/v2/*` `IPd10AuthorizationAuditSink.WriteAsync(..., CancellationToken.None)` execute ahead of `UseFoldersIngress` [src/Hexalith.Folders.Server/FoldersServerHostComposition.cs:179] — deferred: PLAUSIBLE medium; settling check: load-test unauthenticated bearer/JWKS/audit flood against a durable sink and evaluate a separate pre-auth concurrency guard in Story 13.7 without weakening SEC-10 verified-identity rate-limit keys.
- [x] [Review][Defer] `FoldersAspireModule.AddHexalithFoldersContainers` container-network seam (`WireUi` sets `Folders__Client__BaseAddress` to `{folders.bindings.http.url}`, `ContainerSidecar` targets port `8080`, `AppChannelPort` unset outside Dev) [src/Hexalith.Folders.Aspire/FoldersAspireModule.cs:261] — deferred: PLAUSIBLE medium; settling check: boot the three published container images through `AddHexalithFoldersContainers` in an Aspire integration run and exercise `/alive`, a Dapr callback, and a UI page read + `/ready`.

#### Rejected

- `R9` (`AuthorizeTenantFolderCreationAsync` maps `AuthenticationDenied` to `404` instead of `401`, `src/Hexalith.Folders.Server/Pd10V2CandidateCompatibilitySeam.cs:1390-1401`) — settled in prior review (`story-fail-safe-fallback-authorization-policy-and-sidecar-only-app-plan.md` Triage Log #4 and `deferred-work.md:3828-3830`; lines unchanged).
- `R25b` (Multiple private nested test doubles in newly added test files) — pre-existing repository convention in `tests/` with no concrete caller/reader harm; `src/` strictly follows one C# type per file.
- `R28` (`RepositoryProvisioningProcessManager` requires unregistered `IFolderRepository` in Workers DI, `src/Hexalith.Folders.Workers/FoldersWorkersModule.cs:125-134`) — settled in prior review (Story 13.4 High-Depth Review Follow-Up in `deferred-work.md`; `Folders:Provisioning:Enabled=false` under G2 hold).
- `R29a` (`isTestTenantAccessor` carve-out in `Pd10V2CandidateCompatibilitySeam.cs:209-224` could bypass `IsHuman`) — REFUTED at `src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs:97`, which registers `HttpContextTenantContextAccessor` as the sole production `ITenantContextAccessor` (`TestTenantContextAccessor` exists only in `Hexalith.Folders.Testing`).
- `R29b` (`/process/authorize` Development-only mapping, `src/Hexalith.Folders.Server/FoldersServerHostComposition.cs:233-240`) — settled in prior review (Story 13.4 High-Depth Review Follow-Up in `deferred-work.md` for Story 13.7 release qualification).
