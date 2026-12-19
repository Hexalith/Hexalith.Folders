---
title: 'Story 13.4 — Real readiness snapshot source and UI health endpoints'
type: bugfix
ticket: '4'
created: '2026-12-19'
status: in-progress
baseline_revision: 'e33ecfa44900445e3656f1cee7dc2834413b0983'
route: full
route_source: auto
risk: high
review: ''
review_source: ''
lenses_ran: []
review_loop_iteration: 0
context:
  - _bmad-output/initiative-folders/architecture-folders/architecture-folders.md
  - docs/operations/production-observability.md
  - docs/exit-criteria/c2-freshness.md
  - docs/operations/dapr-policy-conformance.md
  - docs/deployment/supported-mvp-profile.md
  - docs/governance/approval-policy.md
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R1, R2, R3, R4, R5, R6, R7, R8, R9, R10, R11, R12, R13. Epic R21 (NFR81), R24–R26.

Server and Workers assume healthy dependencies. UI exposes only liveness. Operators need protected, current readiness with bounded reasons and freshness across all three hosts. Jerome authorized this scope after Story 11.9 on 2026-12-19.

## Boundaries & Constraints

**Always** preserve Commons health conventions, Server human and Workers sidecar policies, UI authentication, listener isolation, independent liveness and deny-by-default access. Only authorized operations may touch tenant data or providers.

**Never** rely on seeds, configuration, local success flags or empty checks. Exclude tenant identifiers, raw timings, exceptions, payloads and secrets. Leave console projections (6.12), alert and store rollout (13.5) and release qualification (13.7) separate.

## Decisions

Jerome selected option A for all three Story 13.4 questions on 2026-12-19. Verification remains pending.

1. Allow Dapr GET `/ready` from `folders` and `folders-workers` to `tenants` and `eventstore`. Allow GET `/api/v1/health` from `folders` to `memories` only. Preserve all other access rules.
2. Report missing or stale projection, authorized provider or Memories evidence as degraded (200). EventStore outages fail readiness (503).
3. Use the existing authenticated operator session for UI requests to Server `/ready` over approved bearer transport. Exclude unattended UI probes.

## I/O & Edge-Case Matrix

| ID | Input | Protected outcome |
|---|---|---|
| R10 | All observations current and healthy, lag ≤500 ms | Healthy 200 |
| R8, R10 | Tenants unavailable or lag >500 ms | Degraded 200 with distinct reasons for both |
| R7, R8 | Sidecar or state store fails, Server catalog inactive | Unhealthy 503 overrides degradation |
| R6, R10 | Missing, stale, future, timeout or restart | Explicit cause, no healthy default, recover on fresh evidence |
| R1–R4, R9, R12 | Wrong listener, identity or tenant | No protected detail or tenant inference |
| R5, R7, R13 | Concurrent or cancelled probes | Bound work, propagate cancellation, no provider calls |

</frozen-after-approval>

## Code Map

- `src/shared/Readiness/` links into both backends. `HealthyReadinessSnapshotSource` returns defaults. `MonitoredSnapshotReadinessCheck` loses freshness. `FoldersProbeEndpoints` writes only status text.
- `src/Hexalith.Folders.Server/OperationalStatusProjectionHandler.cs` and `src/Hexalith.Folders.Workers/FoldersOperationalStatusEventProcessor.cs` both call `OperationalStatusProjectionWriter.ApplyAsync`. Use retained persistence time and confirmed visibility.
- `src/Hexalith.Folders.UI/Infrastructure/BearerTokenDelegatingHandler.cs` enforces bearer transport. Aspire supplies the Server address. Keep its process check on `/alive`.
- `src/Hexalith.Folders.Server/OpsConsoleDiagnosticsEndpoints.cs` delegates tenant detail to `TenantScopedDiagnosticsQueryHandler`. Keep host probes tenant-neutral and test foreign access against the protected diagnostic route.
- `tests/Hexalith.Folders.AppHost.Tests/FolderDurabilityAcceptanceFixture.cs` provides `ResourceCommandAsync`, `RestartHostsAsync` and `ForeignTokenAsync`. Stall delivery independently of storage. Pausing storage would mask lag with 503.

## Tasks & Acceptance

- [x] Replace the fixed source in `src/Hexalith.Folders.{Server,Workers}/Folders*HostComposition.cs`. Use bounded asynchronous Dapr health, SDK `AddEventStoreDomainStateStoreHealthCheck`, real upstream evidence and existing catalog checks.
- [x] Track outstanding deliveries and durable completion in `src/Hexalith.Folders/Projections/OperationalStatus/OperationalStatusProjectionWriter.cs`. Handle concurrent streams, failed writes, replay and idle periods. Keep wall-clock lag out of deterministic state.
- [x] In `src/shared/Readiness/` aggregate worst status and allowlist reason and freshness fields for authenticated JSON. Preserve plain text by default. In `src/Hexalith.Folders.UI/CompositionRoot.cs` add protected dependency readiness, retaining anonymous `/alive` only. Reject redirects and malformed successes.
- [x] Align `deploy/{dapr,observability}/production/`, `tests/fixtures/dapr-policy-conformance.yaml`, operations docs and `tests/tools/run-production-observability-gates.ps1`. Verify exact caller and route permissions including negative controls.
- [x] Cover the matrix in `tests/Hexalith.Folders.{Server,Workers,UI,Contracts}.Tests/` with clock, redaction and listener tests. Add deployed `tests/Hexalith.Folders.AppHost.Tests/ReadinessAcceptanceTests.cs`. Refresh `scripts/pd10-v2-story-owned-paths.txt` and regenerate PD10.

- [x] Audit the local matrix, including storage recovery, process replacement and isolated catalog refusal.
- [x] Verify that the operator sees loss of contact with Server during replacement. Require a consistent v1 health report for Memories.
- [ ] Complete the managed-tenant deployment case. Bootstrap still fails before the healthy baseline.

**Acceptance criteria**

- R10, R11, R12 — When the standard hosts lose Tenants and stall a projection separately and together, both backend probes shall reflect each fault and recovery while liveness stays up.
- R1–R4, R11 — When hosts restart or dependencies time out, deployed evidence shall show current safe results including UI behavior and denial of wrong-tenant detail. Fake-only evidence cannot close this story.
- R6, R10, R11 — When delivery stops before the writer sees a commit, readiness shall stop reporting the previous observation as fresh after its configured expiry. Replaying a duplicate shall not refresh that observation.

## Implementation Notes

The shared source runs bounded active probes alongside the SDK store and catalog checks. Each process observes its own authorized provider activity and outstanding projection deliveries. The clock measures the interval from retained persistence to verified checkpoint visibility. Duplicate delivery cannot advance the retained timestamp. Readiness issues no provider operation and records no tenant data in the response.

The UI uses its operator's saved bearer over the existing protected transport. Readiness checks only the configured Server and refuses redirects, cached results and malformed successes. The UI process check stays anonymous.

The production profile and fixture constrain the five approved GET calls. Aspire builds a separate development ACL. It admits the two backend callers for EventStore and Tenants. The pinned development catalog rejects the Memories health declaration with `undeclared-acl-operation`. Development keeps that call denied and reports it as unavailable.

## Plan Change Log

- 2026-12-19. Added a separate cold-start scenario to exercise critical EventStore failure, Tenants loss and recovery without requiring tenant bootstrap. The fresh store has no projection writer v2 activation. The initial degraded-only expectation assumed a qualified store. The cold scenario now requires 503 with the EventStore cause throughout. All original healthy and degraded deployment assertions remain required in the full scenario.
- The workspace catalog selects EventStore 7.2.0. The pinned FrontComposer source rejects that catalog version. Debug diagnostics use the existing FrontComposer packages and the remaining project references. Release verification uses an isolated package build. No pins or credentials changed.

## Review Triage Log

## Design Notes

Share backend evaluation and response filtering. Keep dependency adapters host-specific. Observe only authorized provider outcomes through `src/Hexalith.Folders/Queries/ProviderReadiness/ProviderReadinessValidationService.cs`. Never promote one binding's result to global provider health.

## Verification

Use `run-with-temp` for disposable jobs. Before code changes run `aspire run` and `aspire describe`. Use AGENTS.md Debug source restore/build, formatting and project hooks.

- `python3 scripts/generate-pd10-v2-conformance-set.py` and Contracts `Pd10ConformanceSetTests` must agree.
- Run each affected assembly with `dotnet tests/$project/bin/Debug/net11.0/$project.dll -noLogo -noColor`. Run AppHost with `-explicit on -class Hexalith.Folders.AppHost.Tests.ReadinessAcceptanceTests` against isolated real dependencies. Record durable state, fault, restart and recovery evidence.
- Use the Story 12.2 launcher in `tests/Hexalith.Folders.AppHost.Tests/README.md` with `HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION=true` and the class above. Require zero skips. Record preproduction results separately for release qualification.
- Run `pwsh tests/tools/run-production-observability-gates.ps1` and `pwsh tests/tools/run-dapr-policy-conformance-gates.ps1`. Record blockers separately.

## Verification results on 2026-12-19

- Release package build passed with zero warnings and errors. Project runs passed Contracts (735), Client (467), core (3,401 ordinary), UI (590), Workers (330), UI E2E (68), AppHost (180 ordinary and five separately enrolled), Server (2,183 ordinary plus 11 enrolled) and the updated Server endpoint class (11). The ordinary runs excluded opt-in cases by design. Both policy scripts verified nine required checks each.
- The clock and checkpoint cases exercised 500 and 501 ms, stale, future, pending writes, retries, duplicate delivery, simultaneous faults and cancellation. The Server and Workers endpoint cases checked response codes, identity boundaries, redaction and concurrency. The Kestrel UI case checked session denial, transport, timeout and recovery. No provider request runs on the probe path.
- The disposable cold case exercised real human and app-channel authentication, protected probes, independent liveness, and Tenants current, timeout and current again. EventStore remained unavailable and both backends returned 503. Chromium signed in through Keycloak and received UI 503 with current Server evidence. The final cold run passed with one case and zero skips. The fresh store lacks the writer v2 activation. No writer marker was seeded and no workload privileges were added to qualify the dependencies.
- The full deployment case failed with one failure and zero skips. Seven sidecars reached readiness. Tenant bootstrap returned HTTP 500 after an issuer refusal for the Tenants processing operation and a 401 for a missing assertion. The run did not reach managed tenant denial, healthy service, retained projection stall, duplicate delivery, storage interruption or host replacement. These checks and preproduction qualification remain open.
- Stock source restore and Aspire startup fail because the pinned FrontComposer source has no EventStore 7.2.0 qualification. The diagnostic Debug build used the published FrontComposer packages. The whitespace and analyzer checks passed with workspace load warnings. Neither this run nor local package checks qualify the source pins.

The failing source commands were `run-with-temp dotnet restore Hexalith.Folders.slnx -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0` and `aspire run`. The catalog qualification guard in `references/Hexalith.FrontComposer/Directory.Build.targets` at line 95 rejected 7.2.0. The successful diagnostic build used `DOTNET_PROCESSOR_COUNT=3 run-with-temp dotnet build tests/Hexalith.Folders.AppHost.Tests/Hexalith.Folders.AppHost.Tests.csproj --no-restore -c Debug -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=7.2.0 -p:HexalithFrontComposerFromSource=false -p:HexalithFrontComposerTestingFromSource=false`.

Reproduce the failed live case from the module root after the documented prerequisites in [the AppHost test guide](../../../../../tests/Hexalith.Folders.AppHost.Tests/README.md#story-134-readiness-acceptance).

```bash
HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION=true DOTNET_PROCESSOR_COUNT=3 GOMAXPROCS=2 \
  run-with-temp python3 -B references/Hexalith.Platform/infrastructure/keycloak-workload-binding/run_owned.py \
  --owner disposable-folders-acceptance --lifetime-seconds 3600 -- \
  dotnet tests/Hexalith.Folders.AppHost.Tests/bin/Debug/net11.0/Hexalith.Folders.AppHost.Tests.dll \
  -class Hexalith.Folders.AppHost.Tests.ReadinessAcceptanceTests -explicit on -noLogo -noColor
```

## Local matrix audit on 2026-12-19

This follow-up used the diagnostic Debug AppHost build above with
`-p:AspireCliBundlePath="$HOME/.aspire/bundle"` and the same workload launcher with
`-showLiveOutput`. Both readiness classes ran under separate disposable enrollments.
The pinned source restore and `aspire run --non-interactive` still failed the FrontComposer
qualification guard. `aspire describe` found no running AppHost.

| Requirement | Verified locally | Remaining deployed evidence |
| --- | --- | --- |
| R1–R4, R9, R12 | The cold case denied anonymous UI and backend readiness and rejected a foreign bearer selecting the fixture tenant via a header. The signed-in UI reported the current Server outage. | Repeat denial with a bootstrapped managed tenant. |
| R5, R7, R13 | Both backends detected the paused store during concurrent requests while liveness responded. Both observed storage recovery. SDK cancellation and thrown timeout cases returned the same bounded reason in focused tests. | Repeat while the gateway is otherwise healthy. |
| R6, R10, R11 | The cold case confirmed replacement process identities, missing provider and projection evidence, and protected probes after restart. Controlled tests covered an older stream completing late after a faster stream, simultaneous future and delayed observations, duplicate delivery and recovery. | Drive real retained commits, stop delivery before the writer, verify stale evidence, dispatch twice, then recover with fresh evidence. |
| R8, R10, R11 | Both backends reported Tenants current, timeout and current again. EventStore remained unavailable and dominated the HTTP status throughout. | Verify healthy and degraded 200 responses with Tenants loss and lag separately and together. |

The extended `ColdReadinessAcceptanceTests` passed one case with no skips on the final build.
The first full run timed out during startup. The retry reached seven sidecars and failed one case
with no skips. It observed a workload token request failure, a missing assertion, HTTP 401 and
bootstrap HTTP 500. The pinned Platform enrollment lists unbound process callbacks while EventStore
can request a bound assertion on that path. This mismatch is a possible cause requiring owner
verification. No issuer grants or writer markers changed. The full scenario and preproduction
qualification remain open.

Workers passed 333 cases, ordinary AppHost passed 180 with 20 explicit cases unselected, and
`Pd10ConformanceSetTests` passed all 26. Regeneration reproduced the PD10 manifest byte for byte.
Focused whitespace and analyzer checks exited successfully with workspace loading warnings.

## Independent Release checks on 2026-12-19

The isolated package build of `Hexalith.Folders.CI.slnx` passed with zero warnings and errors.
Both production observability and Dapr policy gates verified nine required checks each.
The six project hooks and the UI and Workers assemblies passed 7,974 cases in total.
This includes 11 separately enrolled Server cases and five separately enrolled AppHost cases.
The total excludes opt-in cases that did not run. The two deployed readiness results above
are separate from this count.

The matrix audit found that the previous inactive-catalog check also lacked a live sidecar.
The added case in `FoldersServerHostCompositionTests` isolates the real SDK catalog check with
an empty catalog store and healthy observations for every other dependency. The protected
response returned 503 with only `catalog_unavailable` and current state-store evidence.
After this test-only change, the three affected Server classes passed 52 cases and the
regenerated manifest passed all 26 PD10 checks. The focused runs overlap the project hooks.
Whitespace and analyzer checks on the updated class passed.

## Deployment follow-up on 2026-12-19

The [cold-start test](../../../../../tests/Hexalith.Folders.AppHost.Tests/ColdReadinessAcceptanceTests.cs)
passed with zero skips on the diagnostic Debug build. The same signed-in browser saw a current
unhealthy report, lost contact while Server was stopped and received a current report again
from the replacement. HTTP 503 alone cannot distinguish these outcomes. UI liveness stayed
available. Only Server reported the unavailable Memories dependency.

The [snapshot source](../../../../../src/shared/Readiness/LiveReadinessSnapshotSource.cs) now checks
Memories against its [v1 response format](../../../../../references/Hexalith.Memories/src/Hexalith.Memories.ServiceDefaults/Health/BackendHealthResponseWriter.cs).
The Workers suite covers plain text, malformed or empty reports, conflicting statuses and
recovery to a current report. All 334 cases passed in Debug and Release. The final package
build had zero warnings and errors. The three Server readiness and boundary classes passed
52 cases. Both policy scripts verified nine checks each. All 26 PD10 checks passed and
regenerating the 1,945-entry manifest reproduced it byte for byte.

The broad Release run started before the Memories change and passed 7,975 cases, including
the separately enrolled Server and AppHost cases. The focused results above overlap that
run. Final Debug runs passed 2,193 ordinary Server and 180 ordinary AppHost cases, with
11 and 20 explicit cases respectively outside those counts. The focused formatting and
analyzer checks passed with workspace-loading warnings. The standard restore command above
and `run-with-temp aspire run --non-interactive` still failed on FrontComposer's EventStore
7.2.0 qualification check. `run-with-temp aspire describe --non-interactive` found no AppHost.

The managed scenario using the launcher above with `-showLiveOutput` failed twice, each
time with one failure and zero skips. Seven sidecars
were ready before a workload token request failed, Tenants rejected the missing assertion
with HTTP 401 and bootstrap returned HTTP 500. The [AppHost guide](../../../../../tests/Hexalith.Folders.AppHost.Tests/README.md#story-134-readiness-acceptance)
identifies the callback contracts for the Platform and EventStore owners to reconcile.
The [managed case](../../../../../tests/Hexalith.Folders.AppHost.Tests/ReadinessAcceptanceTests.cs)
now checks checkpoint sequence, event time and integrity after duplicate delivery and restart.
Those assertions did not run. Healthy and degraded deployment, simultaneous lag and Tenants
loss, recovery and managed-tenant denial remain open. No grants, writer activation or
dependency revisions changed.
