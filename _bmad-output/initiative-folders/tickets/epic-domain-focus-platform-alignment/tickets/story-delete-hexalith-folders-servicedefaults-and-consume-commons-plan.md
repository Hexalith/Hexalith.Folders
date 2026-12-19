---
title: 'Delete Hexalith.Folders.ServiceDefaults and consume Commons.ServiceDefaults'
type: refactor
ticket: '9'
created: '2026-12-19'
status: built
baseline_revision: '6d17974f56fd345a72c9b4994db7e0a5f0b3fff1'
route: full
route_source: auto
risk: medium
review: quick
review_source: pinned
lenses_ran:
  - quick
review_loop_iteration: 0
context:
  - docs/operations/production-observability.md
  - deploy/observability/production/observability.yaml
  - deploy/nuget/release-packages.yaml
  - references/Hexalith.Commons/src/libraries/Hexalith.Commons.ServiceDefaults/HexalithServiceDefaults.cs
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R1, R2, R3, R4, R5, R6, R7, R8

**Problem:** `src/Hexalith.Folders.ServiceDefaults` duplicates shared OpenTelemetry, health-check, service-discovery, and HTTP-resilience plumbing already published by `Hexalith.Commons.ServiceDefaults` (`3.0.9`), leaving `Hexalith.Folders.UI` without shared service defaults and keeping an obsolete local ServiceDefaults project in solution, package, PD10, and observability inventories.

**Approach:** Delete `src/Hexalith.Folders.ServiceDefaults`, consume `Hexalith.Commons.ServiceDefaults` (source-or-package conditional reference) across `Server`, `Workers`, and `UI`, relocate the Folders-specific I-7 monitored-snapshot readiness seam into shared host-linked code, and update all probe, test, documentation, and inventory/conformance gates in lockstep.

## Boundaries & Constraints

**Always:**
- Preserve metadata-only diagnostics across OpenTelemetry logs, metrics, traces, health payloads, and gate reports (no secrets, tokens, file contents, raw diffs, local paths, or raw tenant/folder/workspace/correlation IDs in metric/trace tags).
- Preserve `EventStoreHttpEndpointInventory` and `EventStoreDomainServiceEndpointInventory` empty-failure startup validation on `Server` and `Workers`, and preserve `FallbackPolicy` (`RequireAuthenticatedUser`) fail-closed enforcement on `UI`.
- Preserve `EventStore.DomainService` Dapr-partitioned HTTP resilience (`GetResiliencePipelineKey`), `BoundedTelemetryShutdownService`, and `AddEventStoreReadDiagnosticsPrivacy` on `Server`.
- Preserve I-7 monitored-snapshot readiness semantics (`dapr_sidecar_health`, `tenants_availability_degraded_mode`, `projection_lag` with 500 ms C2 ceiling returning HTTP 200 `degraded-but-serving` and HTTP 503 `dapr_sidecar_unavailable`).
- Keep dual Debug-source (`HexalithCommonsFromSource == 'true'`) and Release-package (`HexalithCommonsFromSource != 'true'`) MSBuild references aligned with `tests/fixtures/scaffold-project-references.xml`.
- Regenerate the PD10 v2 candidate conformance manifest (`scripts/generate-pd10-v2-conformance-set.py`) in lockstep with source/test path changes.
- **Decision (probe aliases):** Retire the legacy `/health/live` and `/health/ready` protected compatibility routes on `Server` and `Workers`; expose only the three `Hexalith.Commons.ServiceDefaults` paths (`/alive` anonymous live, `/health` anonymous live compatibility alias, `/ready` policy-protected readiness) and update docs and tests in lockstep (leaving historical `docs/adrs/0006-observability-and-operational-signals.md` untouched for Story `11.20`).

**Never:**
- Do not replace `HealthyReadinessSnapshotSource` with real dependency probes or add UI dependency health checks — owned by Story `13.4`.
- Do not author a new ADR for AppHost/Aspire/ServiceDefaults adoption or alter retrospective `docs/adrs/0006-observability-and-operational-signals.md` — owned by Story `11.20`.
- Do not redesign governance/CI text gates into behavioral gates — owned by Story `11.16` (update existing pins in lockstep only).
- Do not perform broader obsolete-code deletion or unrelated doc cleanup — owned by Story `11.13`.
- Do not modify `references/Hexalith.Builds`, any submodule gitlink, `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v2.yaml`, or immutable historical evidence (`_bmad-output/planning-artifacts/generated-v2-conformance-set-2026-09-17.yaml`, `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending.yaml`, `eng/story117-platform-qualification*`, `docs/evidence/`).
- Do not attach `AddStandardResilienceHandler()` to `Hexalith.Folders.UI` HTTP clients (closed-loopback `127.0.0.1:1` E2E fixtures require immediate fail-fast connection refusal, not retry backoff).

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|---|
| R6, R7 | Server & Workers anonymous liveness probes | Unauthenticated `GET /alive` and `GET /health` on public listener | HTTP 200 OK using `HexalithServiceDefaults.CreateHealthStatusCodes()` and `live` tag predicate | App-channel listener returns HTTP 404 |
| R6, R7 | Server readiness authorization & snapshots | `GET /ready` on Server with `IReadinessSnapshotSource` states | Anonymous → HTTP 401; `HumanPolicy` bearer with healthy/degraded snapshots (and active catalog) → HTTP 200 (`Healthy`/`Degraded`); `!DaprSidecarHealthy` or unactivated catalog → HTTP 503 (`Unhealthy`) | Unclassified endpoint fails startup via `EventStoreHttpEndpointInventory` |
| R6, R7 | Workers readiness authorization & snapshots | `GET /ready` on Workers with `IReadinessSnapshotSource` states | Anonymous → HTTP 401; valid `SidecarChannelPolicy` (`dapr-api-token`) → HTTP 200 (`Healthy`/`Degraded`) or HTTP 503 (`Unhealthy`) | Public listener rejects callbacks; app-channel rejects `/alive`, `/health`, `/ready` with 404 |
| R6, R7 | Retired probe aliases on Server & Workers | `GET /health/live` or `GET /health/ready` (anonymous or authenticated, public or app-channel listener) | HTTP 404 Not Found (routes no longer mapped) | Fails closed; no anonymous or compatibility exposure |
| R6, R7 | UI liveness & fail-closed fallback | `GET /alive` vs protected UI routes (`/`, `/folders`, `/_framework/blazor.web.js`) | `GET /alive` → HTTP 200 OK anonymous via Commons `"self"` (`live`) check; protected routes → HTTP 401 anonymous | OTel/health wiring active via `Hexalith.Commons.ServiceDefaults`; `127.0.0.1:1` client calls fail fast without retry stall |
| R1, R8 | Dual source/package build & inventory lockstep | Debug source build (`Hexalith.Folders.slnx`) and Release package build (`Hexalith.Folders.CI.slnx`) | Zero references to `Hexalith.Folders.ServiceDefaults`; scaffold, release-package, observability, safety-channel, and PD10 gates all pass | Missing/stale path in any fixture or manifest fails its conformance test |

</frozen-after-approval>

## Code Map

- `src/Hexalith.Folders.ServiceDefaults/` (6 files) -- Delete entire project (`Hexalith.Folders.ServiceDefaults.csproj`, `Extensions.cs`, `IReadinessSnapshotSource.cs`, `ReadinessSnapshotState.cs`, `HealthyReadinessSnapshotSource.cs`, `MonitoredSnapshotReadinessCheck.cs`).
- `references/Hexalith.Commons/src/libraries/Hexalith.Commons.ServiceDefaults/HexalithServiceDefaults.cs` & `HexalithServiceDefaultsOptions.cs` -- Reuse (`AddHexalithServiceDefaults`, `ConfigureHexalithOpenTelemetry`, `AddHexalithDefaultHealthChecks`, `CreateHealthStatusCodes`, `HexalithServiceDefaultsOptions`); already in `Hexalith.Folders.slnx:55` and pinned at `3.0.9` in `references/Hexalith.Builds/Props/Directory.Packages.props:194`. Do not call `MapHexalithDefaultEndpoints` raw because it omits `.AllowAnonymous()`/`.RequireAuthorization(...)` and runs readiness checks on `/health`.
- `src/shared/Readiness/` (new, `internal` types, namespace `Hexalith.Folders.Readiness`) -- Relocate 4 readiness types (`IReadinessSnapshotSource`, `ReadinessSnapshotState`, `HealthyReadinessSnapshotSource`, `MonitoredSnapshotReadinessCheck`) plus `FoldersProbeEndpoints` helper (maps probes using `HexalithServiceDefaultsOptions` + `HexalithServiceDefaults.CreateHealthStatusCodes()` with explicit auth policies). Linked into `Server` and `Workers` via `<Compile Include="../shared/Readiness/*.cs" />` (`internal` avoids public type collisions in `Workers.Tests`, which references both `Server` and `Workers`).
- `src/Hexalith.Folders.Server/Hexalith.Folders.Server.csproj:20`, `FoldersServerHostComposition.cs:15,74-84`, `FoldersServerModule.cs:5,162` -- Swap `Folders.ServiceDefaults` for conditional `Hexalith.Commons.ServiceDefaults`; keep `AddEventStoreDomainService`; enroll `MonitoredSnapshotReadinessCheck` via `AddHexalithDefaultHealthChecks(o => { o.RegisterDefaultSelfCheck = false; ... })`; map probe endpoints via `FoldersProbeEndpoints`.
- `src/Hexalith.Folders.Workers/Hexalith.Folders.Workers.csproj:18`, `FoldersWorkersHostComposition.cs:8,44,92`, `Program.cs:2` -- Swap `Folders.ServiceDefaults` for conditional `Hexalith.Commons.ServiceDefaults`; call `builder.AddHexalithServiceDefaults(...)` with `FolderTelemetryNames` and `MonitoredSnapshotReadinessCheck`; map probe endpoints with `SidecarChannelPolicy`; remove unused `using` in `Program.cs`.
- `src/Hexalith.Folders.UI/Hexalith.Folders.UI.csproj`, `Program.cs`, `CompositionRoot.cs:100-101,194-216` -- Add conditional `Hexalith.Commons.ServiceDefaults`; add `CompositionRoot.AddFoldersUiHost(WebApplicationBuilder)` calling `ConfigureHexalithOpenTelemetry` + `AddHexalithDefaultHealthChecks` (no `AddStandardResilienceHandler`) + `ConfigureServices`; use `HexalithServiceDefaultsOptions`/`CreateHealthStatusCodes` for `/alive` in `UseUiPipeline`. Update UI test hosts (`UiSecurityHardeningTests.cs:90`, `AspireConsoleHostFixture.cs:73`, `PopulatedConsoleHostFixture.cs:77`) to call `AddFoldersUiHost`.
- `Hexalith.Folders.slnx:29`, `Hexalith.Folders.CI.slnx:28`, `Directory.Build.targets:13`, `Directory.Build.props:69` -- Remove `Hexalith.Folders.ServiceDefaults` from solutions, `SensitiveDiagnostics` regex, and pack-policy comment.
- `tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs:37,93,351` & `tests/fixtures/scaffold-project-references.xml:65,68-70,76-86` -- Remove `Folders.ServiceDefaults` entries; add conditional `Hexalith.Commons.ServiceDefaults` source edges for `Server`, `Workers`, and `UI`.
- `deploy/nuget/release-packages.yaml:10`, `tests/Hexalith.Folders.Contracts.Tests/Deployment/ReleasePackageConformanceTests.cs:54-58`, `docs/operations/release-packages.md:18` -- Remove `Folders.ServiceDefaults` from `excludedPackableProjects` and docs.
- `tests/Hexalith.Folders.Contracts.Tests/Deployment/ProductionObservabilityConformanceTests.cs:18-19,112-136`, `tests/tools/run-production-observability-gates.ps1:35,58-59`, `tests/fixtures/safety-channel-inventory.json:24,171,187` -- Point canonical observability & safety-channel source pins at the new owning files (`src/Hexalith.Folders.Workers/FoldersWorkersHostComposition.cs`, `src/Hexalith.Folders.Server/FoldersServerHostComposition.cs`, `src/shared/Readiness/MonitoredSnapshotReadinessCheck.cs`, `src/shared/Readiness/FoldersProbeEndpoints.cs`), assert `AddHexalithServiceDefaults` / `OTEL_EXPORTER_OTLP_ENDPOINT` / probe split instead of deleted `Extensions.cs`, and drop the stale deleted `ContractSpineWorkflowAndBaselineCiShouldWireObservabilityGate` entry from `$runnerMethods` so the gate script passes cleanly.
- `scripts/pd10-v2-story-owned-paths.txt:447-452,1523,1601` & `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` -- Remove deleted paths, add `src/shared/Readiness/*`, regenerate manifest with `scripts/generate-pd10-v2-conformance-set.py`.
- `tests/Hexalith.Folders.Server.Tests/` (`ServiceDefaultsHealthEndpointTests.cs`, `HostReadinessSnapshotSource.cs`, `FoldersServerHostCompositionTests.cs:422-423`, `FoldersHostSecurityEnrollmentTests.cs`, `ServerEndpointRegistrationTests.cs`, `Security/DaprAppChannelAndBearerBoundaryTests.cs`) & `tests/Hexalith.Folders.Workers.Tests/` (`WorkersHostSecurityEnrollmentTests.cs`, `WorkersDaprAppChannelBoundaryTests.cs`) -- Update namespaces/helpers and update probe assertions to verify only `/alive`, `/health`, `/ready` are mapped and `/health/live`, `/health/ready` return 404.
- `docs/operations/production-observability.md`, `docs/exit-criteria/c2-freshness.md:28`, `module/hosting-inventory.json:39-55`, `module/sm-2-checklist.md:31`, `AGENTS.md:77`, `CLAUDE.md:77`, `.github/copilot-instructions.md:77` -- Update docs (retiring `/health/live` and `/health/ready` references), hosting inventory, and `bmad:context` project list in lockstep (preserve shared baseline outside `<!-- bmad:context -->`).

## Tasks & Acceptance

**Execution:**
- [x] `src/shared/Readiness/` -- Create `IReadinessSnapshotSource.cs`, `ReadinessSnapshotState.cs`, `HealthyReadinessSnapshotSource.cs`, `MonitoredSnapshotReadinessCheck.cs`, and `FoldersProbeEndpoints.cs` (`internal`, namespace `Hexalith.Folders.Readiness`) consuming `HexalithServiceDefaultsOptions` and `HexalithServiceDefaults.CreateHealthStatusCodes()` -- Relocates Folders-specific I-7 readiness and auth-classified probe mapping without colliding across assemblies.
- [x] `src/Hexalith.Folders.Server/` (`Hexalith.Folders.Server.csproj`, `FoldersServerHostComposition.cs`, `FoldersServerModule.cs`) -- Replace `Folders.ServiceDefaults` reference with conditional `Hexalith.Commons.ServiceDefaults` + linked `../shared/Readiness/*.cs`; register monitored readiness via `AddHexalithDefaultHealthChecks` (`RegisterDefaultSelfCheck = false`) and map probes via `FoldersProbeEndpoints` -- Adopts Commons while preserving `AddEventStoreDomainService` resilience and security inventories.
- [x] `src/Hexalith.Folders.Workers/` (`Hexalith.Folders.Workers.csproj`, `FoldersWorkersHostComposition.cs`, `Program.cs`) -- Replace `Folders.ServiceDefaults` reference with conditional `Hexalith.Commons.ServiceDefaults` + linked `../shared/Readiness/*.cs`; wire `AddHexalithServiceDefaults` with `FolderTelemetryNames` and `MonitoredSnapshotReadinessCheck`, map probes with `SidecarChannelPolicy`, remove unused `using` -- Adopts Commons full host defaults on Workers.
- [x] `src/Hexalith.Folders.UI/` (`Hexalith.Folders.UI.csproj`, `Program.cs`, `CompositionRoot.cs`) & UI test hosts (`UiSecurityHardeningTests.cs`, `AspireConsoleHostFixture.cs`, `PopulatedConsoleHostFixture.cs`) -- Add conditional `Hexalith.Commons.ServiceDefaults`, extract `CompositionRoot.AddFoldersUiHost(WebApplicationBuilder)` calling `ConfigureHexalithOpenTelemetry` + `AddHexalithDefaultHealthChecks`, map `/alive` with Commons options/status codes, and remove duplicate manual `"live"` check -- Brings UI onto Commons OTel and health defaults without injecting retry backoff on `127.0.0.1:1`.
- [x] `src/Hexalith.Folders.ServiceDefaults/`, `Hexalith.Folders.slnx`, `Hexalith.Folders.CI.slnx`, `Directory.Build.targets`, `Directory.Build.props` -- Delete `src/Hexalith.Folders.ServiceDefaults/` and remove it from solutions, `SensitiveDiagnostics` regex, and props comments -- Completes project deletion.
- [x] `tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs`, `tests/fixtures/scaffold-project-references.xml`, `deploy/nuget/release-packages.yaml`, `tests/Hexalith.Folders.Contracts.Tests/Deployment/ReleasePackageConformanceTests.cs` -- Update project/reference/release-package inventories in lockstep -- Keeps scaffold and NuGet conformance gates honest and green.
- [x] `tests/Hexalith.Folders.Contracts.Tests/Deployment/ProductionObservabilityConformanceTests.cs`, `tests/tools/run-production-observability-gates.ps1`, `tests/fixtures/safety-channel-inventory.json` -- Update canonical source pins and observability assertions to verify Commons ServiceDefaults + `src/shared/Readiness/` wiring -- Preserves I-6/I-7 and metadata-only safety gates after deletion.
- [x] `tests/Hexalith.Folders.Server.Tests/` & `tests/Hexalith.Folders.Workers.Tests/` -- Update `ServiceDefaultsHealthEndpointTests.cs`, `HostReadinessSnapshotSource.cs`, `FoldersServerHostCompositionTests.cs`, and probe-route security tests (verifying `/alive`, `/health`, `/ready` and confirming `/health/live`, `/health/ready` return 404) plus add UI `Hexalith.Commons.ServiceDefaults` OTel/probe coverage in `UiSecurityHardeningTests.cs` -- Verifies every I/O matrix scenario.
- [x] `docs/operations/production-observability.md`, `docs/operations/release-packages.md`, `docs/exit-criteria/c2-freshness.md`, `module/hosting-inventory.json`, `module/sm-2-checklist.md`, `AGENTS.md`, `CLAUDE.md`, `.github/copilot-instructions.md` -- Sync probe/ServiceDefaults documentation, retire hosting-inventory row, and remove `ServiceDefaults` from `<!-- bmad:context -->` -- Lockstep doc and governance alignment.
- [x] `scripts/pd10-v2-story-owned-paths.txt` & `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` -- Update owned path list (sorted, unique) and run `python3 scripts/generate-pd10-v2-conformance-set.py --repository-root .` -- Prevents `Pd10ConformanceSetTests` digest drift.

**Acceptance Criteria:**
- R1, R8: WHEN the repository is inspected and restored in both Debug source mode (`Hexalith.Folders.slnx`) and Release package mode (`Hexalith.Folders.CI.slnx`), the system shall contain no `src/Hexalith.Folders.ServiceDefaults` project or references and shall pass scaffold, reference-policy, release-package, safety-channel, and PD10 conformance gates.
- R2, R3, R4, R5: WHEN `Server`, `Workers`, and `UI` start, the system shall consume `Hexalith.Commons.ServiceDefaults` for shared telemetry/health primitives while preserving all existing REST/SDK/CLI/MCP contracts, security endpoint inventories, and fail-closed authorization policies.
- R6, R7: WHEN liveness and readiness probes are queried on `Server`, `Workers`, and `UI`, the system shall enforce anonymous liveness, policy-protected monitored-snapshot readiness (with 500 ms C2 `degraded-but-serving` and Dapr-unavailable 503 semantics), and metadata-only observability verified by automated tests and `run-production-observability-gates.ps1`.

## Implementation Notes

- Relocated `IReadinessSnapshotSource`, `ReadinessSnapshotState`, `HealthyReadinessSnapshotSource`, and `MonitoredSnapshotReadinessCheck` into `src/shared/Readiness/` (`internal`, namespace `Hexalith.Folders.Readiness`) alongside `FoldersProbeEndpoints` (mapping only `/alive` & `/health` anonymous liveness and `/ready` policy-protected readiness; legacy `/health/live` & `/health/ready` retired).
- Migrated `Server`, `Workers`, and `UI` to dual source/package references on `Hexalith.Commons.ServiceDefaults` and deleted `src/Hexalith.Folders.ServiceDefaults/`.
- Caught and fixed a CI-safety issue during diff audit: `ProductionObservabilityConformanceTests` originally attempted to read `references/Hexalith.Commons/...` from disk, which is absent in CI (`submodules` in `.github/hexalith-ci.json` does not include `references/Hexalith.Commons`). Replaced with in-repo host `.csproj` + host composition + `references/Hexalith.Builds/Props/Directory.Packages.props` verification plus a runtime 3-signal OTel + canonical probe defaults test (`CommonsServiceDefaultsShouldWireAllThreeOtelSignalsAndCanonicalProbeDefaults`) in `ServiceDefaultsHealthEndpointTests.cs`, then regenerated the PD10 manifest.
- Verification: `Hexalith.Folders.CI.slnx` Release (`-p:UseNuGetDeps=true`) built with 0 warnings/0 errors; `Testing.Tests` (198/198), `Contracts.Tests` (734/734, incl. PD10 26/26), `Workers.Tests` (326/326), `UI.Tests` (589/589), `Server.Tests` (2,182 passed, 0 failed, 11 pre-existing explicit skips), `UI.E2E.Tests` (68/68), `run-production-observability-gates.ps1` (9/9), `scripts.tests.test_release_packages` (5/5), and `dotnet format whitespace --verify-no-changes` all passed. Individual Debug source builds of `Server`, `Workers`, and `UI` against `references/Hexalith.Commons/src/libraries/Hexalith.Commons.ServiceDefaults/` succeeded (0 warnings/0 errors); full-solution Debug `Hexalith.Folders.slnx` restore is blocked by the pre-existing dirty `references/Hexalith.Builds` submodule checkout (`7.2.0` vs `FrontComposer` `7.1.0`), left untouched per constraints.

## Plan Change Log

## Review Triage Log

### Pass 1 (`quick`) — verdicts: 0 high, 2 medium, 0 low, 1 false, 0 maybe-false

| # | Location | Verdict | Route | Evidence |
|---|---|---|---|---|
| 1 | `references/Hexalith.Builds` | `false` | reject | Pre-existing working-tree rewind (`7f20f3d4..b3f1e2a9`) existed before Story 11.9 began (observed in Step 1 VCS check); user explicitly instructed continuing on `main` without modifying it. This change made zero edits to `references/Hexalith.Builds`. |
| 2 | `Hexalith.Folders.slnx` (Debug source restore) | `medium` | defer | Pre-existing upstream submodule cohort mismatch in `references/Hexalith.FrontComposer/Directory.Build.targets:79-96` (`ValidateFrontComposerEventStoreVersion` reads `HexalithEventStoreVersion=7.2.0` from `references/Hexalith.Builds/Props/Directory.Packages.props` and rejects >`7.1.0`), not caused by Story 11.9. All three migrated hosts (`Server`, `Workers`, `UI`) restored/built cleanly in Debug source mode against `Hexalith.Commons.ServiceDefaults`, and full `Hexalith.Folders.CI.slnx` Release build passed. |
| 3 | `tests/Hexalith.Folders.UI.Tests/UiSecurityHardeningTests.cs:125-132` | `medium` | patch | Verified against `FoldersClientServiceCollectionExtensions.cs:70`: `AddHttpClient<IClient, GeneratedFoldersClient>(...)` registers under unqualified `"IClient"`, not `typeof(IClient).FullName`. Passing `FullName` returned an unregistered empty pipeline lacking `BearerTokenDelegatingHandler` and would miss per-client `ResilienceHandler` registrations. Re-engaged implementer to query `nameof(IClient)` and verify `BearerTokenDelegatingHandler` is in the walked pipeline. |

## Design Notes

- **Why `src/shared/Readiness/` with `internal` visibility:** Mirrors `src/shared/Ingress/`, `src/shared/HostSecurity/`, and `src/shared/CredentialFiles/`. Keeps `Hexalith.Folders` domain-pure (no `Microsoft.Extensions.Diagnostics.HealthChecks` dependency), preserves `IReadinessSnapshotSource` for Story `13.4`, and prevents duplicate public type conflicts in `Hexalith.Folders.Workers.Tests` (which references both `Server` and `Workers`, while `InternalsVisibleTo` grants stay disjoint: `Server` → `Server.Tests`/`IntegrationTests`, `Workers` → `Workers.Tests`).
- **Why not call `MapHexalithDefaultEndpoints` directly:** `HexalithServiceDefaults.MapHexalithDefaultEndpoints` discards `IEndpointConventionBuilder` (leaving endpoints unclassified, which fails `EventStoreHttpEndpointInventory` at startup on Server/Workers and fails `FallbackPolicy` on UI) and maps `/health` with no predicate (running readiness checks and breaking Server's anonymous 200 `/health` contract). `FoldersProbeEndpoints` consumes `HexalithServiceDefaultsOptions` (paths and tags) and `HexalithServiceDefaults.CreateHealthStatusCodes()` directly while attaching `.AllowAnonymous()` and `.RequireAuthorization(policy)`.
- **Why Server uses `AddHexalithDefaultHealthChecks(o => o.RegisterDefaultSelfCheck = false)` and UI uses `ConfigureHexalithOpenTelemetry` + `AddHexalithDefaultHealthChecks`:** On `Server`, `AddEventStoreDomainService` already registers Dapr-partitioned HTTP resilience, `"self"` liveness, and EventStore OTel — calling `AddHexalithServiceDefaults` would collide on `"self"` and override Dapr resilience. On `UI`, calling `AddHexalithServiceDefaults` would attach `AddStandardResilienceHandler()`, causing multi-second retry storms against the closed loopback address `http://127.0.0.1:1/` used in `AspireConsoleHostFixture` and `UiSecurityHardeningTests`.

## Verification

**Commands:**
- `dotnet restore Hexalith.Folders.slnx -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0 && dotnet build Hexalith.Folders.slnx -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0` -- expected: 0 errors, 0 warnings.
- `dotnet test --project tests/Hexalith.Folders.Testing.Tests/Hexalith.Folders.Testing.Tests.csproj -c Debug --no-build` -- expected: all tests pass (scaffold & reference-policy gates).
- `dotnet test --project tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj -c Debug --no-build` -- expected: all tests pass (release-package, production-observability, safety-invariant, PD10 conformance).
- `dotnet test --project tests/Hexalith.Folders.Server.Tests/Hexalith.Folders.Server.Tests.csproj -c Debug --no-build` -- expected: all tests pass (readiness, host composition, security enrollment, Dapr boundary).
- `dotnet test --project tests/Hexalith.Folders.Workers.Tests/Hexalith.Folders.Workers.Tests.csproj -c Debug --no-build` -- expected: all tests pass (Workers security enrollment, Dapr boundary).
- `dotnet test --project tests/Hexalith.Folders.UI.Tests/Hexalith.Folders.UI.Tests.csproj -c Debug --no-build` -- expected: all tests pass (UI security hardening, composition, boot smoke).
- `pwsh ./tests/tools/run-production-observability-gates.ps1 -SkipRestoreBuild` -- expected: passes and refreshes `_bmad-output/gates/production-observability/latest.json` with `status: passed` and `diagnostic_policy: metadata-only`.
- `dotnet restore Hexalith.Folders.CI.slnx -p:Configuration=Release && dotnet build Hexalith.Folders.CI.slnx -c Release --no-restore -m:1` -- expected: 0 errors, 0 warnings (verifies Release NuGet package path for `Hexalith.Commons.ServiceDefaults`).
- `dotnet test --project tests/Hexalith.Folders.UI.E2E.Tests/Hexalith.Folders.UI.E2E.Tests.csproj -c Release --no-build` -- expected: full UI E2E lane passes without retry timeouts (assuming Playwright browsers installed, or run narrowest smoke if browsers absent and report honestly).
