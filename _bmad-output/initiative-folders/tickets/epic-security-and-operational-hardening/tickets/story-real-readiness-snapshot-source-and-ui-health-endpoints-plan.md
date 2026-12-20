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
- [x] Reject zero-age cached success and inconsistent upstream reports. Separate the managed test's lag and expiry checks and require recovery before replacing processes.
- [ ] Complete the managed-tenant deployment case, including a healthy baseline, projection faults, replay and restart.

**Acceptance criteria**

- R10, R11, R12 — When the standard hosts lose Tenants and stall a projection separately and together, both backend probes shall reflect each fault and recovery while liveness stays up.
- R1–R4, R11 — When hosts restart or dependencies time out, deployed evidence shall show current safe results including UI behavior and denial of wrong-tenant detail. Fake-only evidence cannot close this story.
- R6, R10, R11 — When delivery stops before the writer sees a commit, readiness shall stop reporting the previous observation as fresh after its configured expiry. Replaying a duplicate shall not refresh that observation.

## Implementation Notes

The shared source runs bounded active probes alongside the SDK store and catalog checks. Each process observes its own authorized provider activity and outstanding projection deliveries. The clock measures the interval from retained persistence to verified checkpoint visibility. Duplicate delivery cannot advance the retained timestamp. Readiness issues no provider operation and records no tenant data in the response.

The UI uses its operator's saved bearer over the existing protected transport. Readiness checks only the configured Server and refuses redirects, cached results and malformed successes. The UI process check stays anonymous.

The production profile and fixture constrain the five approved GET calls. Aspire builds a separate development ACL. It admits the two backend callers for EventStore and Tenants. The local source integration qualifies the exact Server GET to Memories using its observed anonymous endpoint. The original pinned development catalog rejected that declaration with `undeclared-acl-operation`.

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

## Readiness evidence audit on 2026-12-19

The backend and UI regressions reject a cached success even at zero seconds of age.
The backend also rejects ambiguous collections, unnamed checks and status mismatches.
The managed scenario now separates a one-second lag from expiry after 60 seconds,
checks the exact causes while Tenants is down and requires storage recovery on the
original processes before replacement.

The diagnostic Debug build passed 4,036 ordinary cases across Server, Workers, UI,
Contracts and AppHost. The 26 PD10 checks are included. Regeneration reproduced the
manifest. Both policy scripts passed nine checks each with `-SkipRestoreBuild` on
the rebuilt Contracts assembly. Focused UI whitespace and analyzer checks passed
without load warnings after matching the diagnostic build's packaged FrontComposer
selection. The standard source restore and Aspire commands above remain blocked by
FrontComposer's EventStore 7.2.0 qualification check.

The isolated Release package build passed with zero warnings and errors. The six
project hooks and the UI and Workers suites passed 7,980 cases, including 11 enrolled
Server and five enrolled AppHost cases. This count excludes unrun opt-in cases and
overlaps the Debug coverage.

The cold deployment passed one case with no skips, including storage recovery and
operator visibility during replacement. The managed launcher above failed again with
one failure and no skips. All seven sidecars were ready when the owner bootstrap
reported `response-received` with HTTP 500. The callback mismatch remains a possible
cause. The managed denial, healthy baseline, lag with and without Tenants loss, expiry,
replay and recovery assertions did not run. No new grants or writer activation were
applied. The development catalog still denies Memories health.

## Live caller checks on 2026-12-20

The [cold deployment](../../../../../tests/Hexalith.Folders.AppHost.Tests/ColdReadinessAcceptanceTests.cs)
passed one case with no skips on the diagnostic Debug build. Tenants and EventStore
each returned HTTP 403 to an independent Worker before and after process replacement.
Reusing the first sidecar had produced HTTP 500 after replacement. The local
EventStore policy applies retries and a circuit breaker per caller. The test uses
the second ungranted Worker after replacement to isolate the two checks. Each
requires 403 on the first attempt. The test also verified foreign-tenant denial,
Tenants and storage recovery, independent liveness and the signed-in UI's response
to Server replacement. Earlier startup and lifecycle failures did not recur on
the final cold run.

The [managed case](../../../../../tests/Hexalith.Folders.AppHost.Tests/ReadinessAcceptanceTests.cs)
now validates the selected checkpoint against the retained sequence, timestamp
and domain integrity rules. The launcher above with `-showLiveOutput` failed one
case with zero skips. Owner bootstrap returned HTTP 500 during this investigation.
The final run again failed at `FolderDurabilityBootstrapEvidence.AcceptedDelivery`
before the test body ran. The suspected workload callback mismatch still needs
owner verification. EventStore writer activation and Memories development
catalog support remain independent prerequisites. Managed denial, healthy and
degraded operation, lag with and without Tenants, expiry and replay remain open.

The diagnostic Debug suites passed 4,036 ordinary cases across Contracts, Workers,
UI, Server and AppHost, excluding 31 opt-in cases. After the final fixture change,
the 180 ordinary AppHost cases and 26 PD10 checks passed again. Regeneration
reproduced the 1,945-entry manifest and both policy scripts verified nine checks
each with `-SkipRestoreBuild`. Debug formatting exited successfully with unresolved
reference warnings. The standard Debug restore and Aspire startup still hit the
FrontComposer qualification guard for EventStore 7.2.0.

The isolated Release build completed with zero warnings and errors. Across the
six project hooks and the UI and Workers suites, 7,980 cases passed, including
11 enrolled Server and five enrolled AppHost cases. The Server hook was rerun
after an interrupted job. Final AppHost and Contracts hook runs covered the
revised fixture and regenerated manifest. Focused Release whitespace and analyzer
checks completed without workspace warnings. These counts exclude unrun opt-in
cases and overlap the Debug results.

## Local dependency authorization on 2026-12-20

Jerome approved the full local scope of the Story 13.4 dependency proposal.
Platform may reconcile the disposable callback inventory, EventStore may
qualify the declared Memories health route, and FrontComposer may test the
workspace's EventStore version. Writer v2 activation is limited to disposable
state after the documented backup, quiescence and administrator checks all
pass. Keep existing denial and recovery checks. Production changes and
publication are excluded. Deployment and compatibility evidence remain pending.

## Disposable dependency verification on 2026-12-20

The local source changes keep the repository pins unchanged. FrontComposer
qualified the workspace's EventStore 7.2.0 catalog with rejection controls for
a forwarded mismatch and an unqualified patch. Debug restore and build worked
with both source switches and the workspace version, without the prior
FrontComposer package override.

The disposable Folders issuer and consumer verified the exact actor, domain,
tenant and audience for two additional administrator process callbacks.
The issuer rejected missing or changed bindings and other profiles. Before
writer maintenance was added, the deployment completed the owner bootstrap,
created the managed tenant, added its owner and reached the first organization
command. The command timed out before the health matrix could run.

The local Memories server observes its mapped endpoint. Only an explicitly
declared GET from Folders qualifies. The EventStore topology suite passed
24 cases, the Platform issuer passed five focused Python controls, and
the two Tenants bootstrap classes passed 41 cases. The latter use the
installed signed human-claim normalization hook and reject string-valued
administrator hints. The revised cold deployment passed one test with no
skips. It required current Memories evidence on Server and HTTP 403 for
the independent caller at all three receivers, including after replacement.

The managed test runs separately with the EventStore gateway compiled from
the clean source revision `8efe3e2129c46c569415e8368ef428099d74ba41`.
The independently built Memories server carries the local validator.
Holding the Tenants process prevented catalog admission and returned HTTP
503 at the administrator endpoint. The fixture now holds only the validated
bootstrap command. Its release is bound to the same private catalog attempt
and original deadline. Before gateway startup the fixture takes a full
Redis 7.4.12 RDB backup, checks it with the same image on an isolated network
and records its SHA-256 reference. Each fresh store had zero keys. No
sequence-only checkpoint required reconciliation. After confirming the
delivery and retry queues were empty, the real administrator action
activated protocol 2. Readback verified schema 1, the exact commit and
the activation window. No marker was seeded. Without a real configuration
component the gateway reported degradation. The managed profile now scopes
a Redis configuration component to EventStore alone. These runs affect
only disposable data and provide no preproduction qualification.

## Development callback verification on 2026-12-20

The receipt proved an accepted command, terminal completion, original human
attribution and the committed catalog generation. The first Folders command
then reached an unmapped SDK authorization callback and received HTTP 404.
The Development catalog now maps the SDK's POST `/process/authorize` under
the same process workload policy, receiver fence and app-channel checks.
No Dapr rule changed. The first organization baseline command completed.
A later ACL change exposed the difference between the gateway's pre-admission
request without an actor snapshot and execution in the aggregate actor.
The callback must obtain the head independently, preserve the full layered
decision and return only the SDK denial marker and bounded status on refusal.
Only execution can supply an actor sequence or pass authority to a processor.

For the first run that verified a managed folder checkpoint, Redis 7.4.12
reported zero keys before startup. The verified RDB reference was
`sha256:D337FC469F6BE40BA999D94FD414D5E1DAF93DBA566E2CFA8F442C96D65F875F`.
The private bootstrap paused with the catalog serving. EventStore returned
503 before activation and reported Healthy after schema 1 and protocol 2
readback. The bootstrap receipt and managed tenant passed, as did caller
and foreign-tenant denial, ACL setup, provider validation and the first
retained checkpoint. The health assertion after that delivery failed.
A following attempt hit a local listener collision before activation and was
cancelled. Neither run counts as a managed acceptance pass.

The next deployment isolated the cause of the missing Server observation.
EventStore's named shared-epoch dispatcher journals a delivery and runs
catch-up without invoking the plain handler's write method. The Server now
checks the active generation at response start for the admitted folder stream.
Only an available, current and internally valid checkpoint can supply the
original event time. The observation has a one-second budget, never changes
the dispatch result and does no work on the readiness path. A deployment
then observed real lag on both hosts. Server and Workers must each prove
freshness against the same retained timestamp. Serial redelivery added the
entire Server dispatch to the Worker measurement. The driver now starts the
independent deliveries together and awaits both.

Two further startup attempts ended before attachment to the writer. Memories'
fixed gRPC port and a Dapr internal gRPC listener each collided with a local
socket. The disposable readiness fixture requests a dynamic Memories port
and distinct OS-selected internal gRPC ports. Another run failed to connect
to the graph dependency before the private bootstrap deadline. No failed
or interrupted startup counts as acceptance evidence.

## Managed lag and replay evidence on 2026-12-20

With the default retry interval, two authenticated fresh deliveries reached
the reader within 500 ms but both receivers still reported lag after delivery.
Raising the .NET processor count from three to eight and Go concurrency from
two to four did not clear lag. The first deliberate interruption established
lag on both receivers, including independent Tenants timeout and recovery.
During the longer pause the durable SDK activation worker advanced the
checkpoint despite the stopped pub/sub broker. The absence check failed.

The [managed case](../../../../../tests/Hexalith.Folders.AppHost.Tests/ReadinessAcceptanceTests.cs)
now schedules the disposable retry worker at four minutes, beyond the
controlled pause. It verifies a retained commit without an advanced checkpoint
before resuming delivery. The approved writer revision above ran on an empty
Redis 7.4.12 store with a verified native backup
`sha256:DAD96DA13ED0727D32BEADE36A654183905FD91BDE94173B18424FB67E821233`.
The actual administrator POST, marker readback, healthy EventStore, original
human bootstrap, managed denial checks, ACL changes and provider validation
all succeeded. Both backends reported current but lagging evidence, then lag
and Tenants timeout together. Restarting Tenants cleared only its timeout.
The repeated one-shot bootstrap was refused and did not replace the original
receipt. The SDK also reported aggregate mismatches and unavailable poison
handling in this disposable topology. These diagnostics remain unqualified.

The longer hold exceeded the 60-second lifetime. Both hosts reported
`projection_stale` before delivery, after delivery and after duplicate delivery.
The selected durable checkpoint matched the original sequence, timestamp
and integrity digest. The next fresh commit reached the reader within the
budget but delivery exceeded 500 ms. Both hosts still reported `projection_lag`.
The Server correctly remained Degraded (HTTP 200). The explicit launcher
above with `HEXALITH_FOLDERS_DISPOSABLE_WRITER_COMMIT` set to the clean writer
revision and `-showLiveOutput` failed one case with no skips at the healthy
recovery assertion. The isolated Tenants fault from Healthy, managed storage
recovery and managed replacement remain open. No release qualification follows.

## Local matrix audit on 2026-12-20

The final disposable cold run passed one case with no skips. It exercised
authority loss and recovery, cold EventStore failure, UI contact loss,
storage interruption, recovery on the same hosts, host replacement and
independent caller denial before and after replacement. The launcher
removed the task-owned processes, containers and private stores.

| Matrix input | Evidence | Remaining work |
| --- | --- | --- |
| Current dependencies, at most 500 ms | Server endpoint and controlled-clock checks passed at the boundary. | The managed fresh delivery exceeded C2. Healthy Server and UI recovery remain unverified there. |
| Tenants unavailable or lag above 500 ms | The deployed broker stall produced lag and the concurrent Tenants outage added a separate reason. Tenants recovery removed only that reason. Focused endpoint tests covered isolated degradation. | Verify isolated Tenants failure from a healthy managed baseline. |
| Sidecar, state store or catalog failure | The Server endpoint and local policy tests passed. The cold deployment verified fault precedence, liveness and recovery. | Repeat the storage fault during healthy managed operation. |
| Missing, stale, future, timeout or restart | Cold replacement required fresh observations. Managed expiry and duplicate delivery preserved stale evidence. Controlled tests covered future evidence and timeout. | Verify the managed checkpoint across replacement and subsequent on-time delivery. |
| Wrong listener, identity or tenant | Boundary tests and the deployed denial checks passed. The managed run verified denial before setup. | Repeat after managed replacement. |
| Concurrent or cancelled probes | The Server concurrency and cancellation tests and Workers active-probe checks passed. Readiness does not contact a provider. | No separate local coverage gap identified. |

The focused Debug run passed 105 Server cases and 339 Workers cases.
The Server callback matrix now constructs the actual finite receiver and
its ACL before endpoint registration. The isolated checkpoint test covers
missing evidence, another tenant or folder, cancellation, 501 ms lag and
duplicate expiry. AppHost passed 181 ordinary tests with 20 explicit tests
unselected. PD10 regeneration matched byte for byte and 26 conformance
cases passed. Both policy scripts verified nine checks each with
`-SkipRestoreBuild`. Debug AppHost formatting passed with workspace-load warnings.

The disposable Release package restore and build of `Hexalith.Folders.CI.slnx`
passed with zero warnings and errors. The complete project hooks passed
6,529 tests across AppHost (181 ordinary plus five enrolled), Contracts
(735), core (3,401 ordinary) and Server (2,196 ordinary plus 11 enrolled).
The two explicit core cases and other non-enrolled AppHost cases did not run
in those hooks. Release whitespace and analyzer checks passed on the changed
files. The parent repository and all five local dependency diffs passed
`git diff --check`. The workspace still needs the local dependency changes.
No submodule revision moved, no package was published and no production
deployment or writer activation was performed.

The failing managed command in the isolated Debug workspace was

```bash
HEXALITH_FOLDERS_DISPOSABLE_WRITER_COMMIT=8efe3e2129c46c569415e8368ef428099d74ba41 \
HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION=true DOTNET_PROCESSOR_COUNT=3 GOMAXPROCS=2 \
  run-with-temp python3 -B references/Hexalith.Platform/infrastructure/keycloak-workload-binding/run_owned.py \
  --owner disposable-folders-acceptance --lifetime-seconds 3600 -- \
  dotnet tests/Hexalith.Folders.AppHost.Tests/bin/Debug/net11.0/Hexalith.Folders.AppHost.Tests.dll \
  -class Hexalith.Folders.AppHost.Tests.ReadinessAcceptanceTests -explicit on -noLogo -noColor -showLiveOutput
```

It returned exit code 1 with one failed test, no errors and no skips. The
500 ms requirement remains unchanged. Story 13.4 stays in progress.

## Managed checkpoint and replacement verification on 2026-12-20

The managed driver now samples the selected checkpoint once just after C2
for four fresh folder streams. A missing checkpoint fails the run. The test
records the phase and continues to check the exact degraded outcome, storage
recovery and replacement. The final assertion requires every sample to have
passed. The driver allows the interrupted dependency up to 15 seconds to
reconnect after restart. An earlier diagnostic saw the new Tenants process
running while the peer probes still reported a timeout.

Temporary diagnostics in the disposable test workspace observed concurrent
native scans from broker delivery and authenticated redelivery. With only the
natural Worker running against a fresh event, the first native scan began
within C2 and finished outside it, before journaling. Another scan ran during
catch-up. Serial and staggered redelivery also exceeded C2. These diagnostics
do not establish a production latency distribution. The final run excluded
the temporary instrumentation.

The verification used the clean EventStore revision above, the independently
built Memories validator and the Platform provider as described in the
[test guide](../../../../../tests/Hexalith.Folders.AppHost.Tests/README.md#story-134-readiness-acceptance).
The Debug solution restore and build used both source switches and the
catalog EventStore 7.2.0. The final AppHost test project build also used
`-p:Optimize=true`, `-m:1` and `-p:AspireCliBundlePath="$HOME/.aspire/bundle"`.
Run the managed check in the prepared disposable workspace with the following command.

```bash
HEXALITH_FOLDERS_DISPOSABLE_WRITER_COMMIT=8efe3e2129c46c569415e8368ef428099d74ba41 \
HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION=true DOTNET_PROCESSOR_COUNT=6 GOMAXPROCS=3 \
Logging__LogLevel__Default=Warning \
  run-with-temp python3 -B references/Hexalith.Platform/infrastructure/keycloak-workload-binding/run_owned.py \
  --owner disposable-folders-acceptance --lifetime-seconds 3600 -- \
  dotnet tests/Hexalith.Folders.AppHost.Tests/bin/Debug/net11.0/Hexalith.Folders.AppHost.Tests.dll \
  -class Hexalith.Folders.AppHost.Tests.ReadinessAcceptanceTests -explicit on -noLogo -noColor -showLiveOutput
```

The empty Redis 7.4.12 store produced a verified backup
`sha256:1670147D0C1AD503171B51BFE42FC5E8EA1EBAD56450E674B714E028AE9D712F`.
The gateway refused readiness before activation, passed the quiescence checks
and reported healthy after the administrator action and schema 1 protocol 2
readback. The run verified managed access denial, current lag, simultaneous
Tenants timeout, recovery of the authority, expiry before delivery and after
duplicate delivery, and unchanged checkpoint integrity.

Both backends reported the paused store and recovered on the same hosts.
The signed-in UI reported the outage and distinguished lost Server contact
during replacement. The new processes reported missing evidence. The test
repeated the caller and foreign-tenant denials and verified the retained
sequence, timestamp and digest before driving new work.

Two independent disposable deployments reached the final assertion. Each
returned exit code 1 with one failed test, no errors and no skips. The second
run verified an empty Redis 7.4.12 backup with reference
`sha256:CB819C0FCB3C86BBAC5885FB6F53E43FBB8FDCED09796D4A04BE5003ED3DEF3A`.
The baseline, post-replay, pre-storage and post-replacement commits were
readable within 500 ms. Each selected checkpoint was still absent after
500 ms. Both hosts reported lag and the signed-in UI reported Degraded.
A healthy managed baseline, isolated Tenants loss from Healthy and healthy
recovery remain open. No preproduction qualification follows.

Both separate cold deployments passed one case each with no skips. The
independent Debug run passed 7,450 ordinary cases across AppHost, Contracts,
Workers, UI, Server and core. This excludes 33 opt-in cases and overlaps the
Release results. Both Debug policy gates verified nine checks each.
Regeneration reproduced the PD10 manifest byte for byte and all 26 conformance
tests passed. The focused Debug whitespace and analyzer checks passed with
workspace-load warnings. Stock `aspire run --non-interactive` failed the
Tenants catalog guard for 7.2.0 at
`references/Hexalith.Tenants/Directory.Build.targets` line 37.
`aspire describe --non-interactive` found no host.

The isolated Release package build passed with zero warnings and errors.
The six project hooks plus the UI and Workers assemblies passed 7,993 tests,
including 11 enrolled Server and five enrolled AppHost tests. This count
excludes unrun opt-in cases and counts the final AppHost and Contracts hook
reruns once. Each policy script passed nine required checks with
`-SkipRestoreBuild -Configuration Release`. Release whitespace and analyzer
checks passed on the updated class.
