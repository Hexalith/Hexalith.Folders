---
title: 'Story 13.4 — Real readiness snapshot source and UI health endpoints'
type: bugfix
ticket: '4'
created: '2026-12-19'
status: built
baseline_revision: 'e33ecfa44900445e3656f1cee7dc2834413b0983'
route: full
route_source: auto
risk: high
review: 'high'
review_source: 'user'
lenses_ran:
  - cold-control-flow
  - cold-cross-file
  - informed-test-gaps
  - informed-contract-standards
  - post-fix-gap-sweep
review_loop_iteration: 1
context:
  - _bmad-output/initiative-folders/architecture-folders/architecture-folders.md
  - docs/operations/production-observability.md
  - docs/exit-criteria/c2-freshness.md
  - docs/operations/dapr-policy-conformance.md
  - docs/deployment/supported-mvp-profile.md
  - docs/governance/approval-policy.md
blocked_at: "2026-12-26"
blocked_reason: "Post-high-depth-review hardening committed at 69c449cd (zero unresolved in-scope defects; Release hermetic, contract, and policy gates passed). Kept in review pending the Hexalith.Builds EventStore 7.7.0 catalog bump (currently pinned at 7.6.0 in v6.24.3) for the final package-mode deployed ReadinessAcceptanceTests and ColdReadinessAcceptanceTests pass; production /process/authorize ACL alignment and Workers IFolderRepository DI under the G2 hold remain deferred in deferred-work.md for Story 13.7."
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
- [x] Complete the managed-tenant deployment case, including a healthy baseline, projection faults, replay and restart. *(Reconciled 2026-12-26 against `main` `e0d67ad9`: merged `05d776d9` / `6318890f` recorded 1/1 zero-skip passes for `ReadinessAcceptanceTests` and `ColdReadinessAcceptanceTests` under Jerome's 1000 ms C2 recalibration, and `references/Hexalith.EventStore` `78f7037cc` already includes merged CoW fix `f87367465`. Package-mode EventStore `7.7.0` consumption remains pending a `Hexalith.Builds` catalog bump from `v6.24.3` / `7.6.0`.)*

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
- 2026-12-26. Jerome approved Path A recalibrating C2 commit-to-visibility lag from 500 ms to 1000 ms (merged to `main` via `05d776d9`, preserving the separate PRD 500 ms status/audit query latency bound). The frozen intent block above retains the original 2026-12-19 text verbatim; the 1000 ms ceiling supersedes the 500 ms lag threshold across code, manifests, docs, and tests. Reconciled remaining Story 13.4 state on `main` (`e0d67ad9`): `references/Hexalith.EventStore` (`78f7037cc`) already contains the merged CoW pointer/anchor race fix (`f87367465`, tagged upstream as `v7.7.0` at `be0745a1d`), while package-mode EventStore `7.7.0` consumption remains pending a `Hexalith.Builds` catalog bump (`v6.24.3` pins `7.6.0`).

## Review Triage Log

- 2026-12-26. Completed `high`-depth review (4 parallel session-model reviewers — 2 cold, 2 informed — plus 1 fresh post-fix gap sweep; 100% `Checked:` coverage). Applied all confirmed in-scope fixes and test-gap regressions in one pass plus 4 post-sweep fixes; refreshed PD10 manifest and verified all affected Release test assemblies and policy gates. See `## Review` and `## Verification & AC Proof` below.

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

## Independent checkpoint sampling on 2026-12-20

The managed test starts its C2 observation before either dispatch can
renew a token or discover the catalog. It checks the sampled checkpoint
against the original event and the final integrity digest. A late retained
read that finds the checkpoint already present fails as a missed sample.
It cannot establish when the broker delivered. Absence after C2 proves lag.

The local Debug build used the source switches, EventStore 7.2.0 and
Builds `7f20f3d471439d1941fdad63098abf09fac43b06`. The unmodified writer
source was `8efe3e2129c46c569415e8368ef428099d74ba41`. Stock Aspire startup
failed at the known Tenants catalog guard. The optimized AppHost test
project built cleanly. The PD10 generator reproduced the 1,948 entries,
26 checks passed, and focused formatting passed with workspace load warnings.

Two startup diagnostics stopped after sidecars exited. A separate diagnostic
observed overlapping native scans on the subscription and authenticated
redeliveries. The first Worker redelivery returned 500 with indeterminate
store evidence. An isolated named delivery during a broker pause demonstrated
the missed sample case. These diagnostics do not qualify deployment.
The uninstrumented launcher with six .NET processors and Go concurrency
three reached writer activation and tenant bootstrap. The UI then exhausted
resources while starting a thread. The test failed during operator sign-in.

The final uninstrumented retry used the same managed launcher with
`DOTNET_PROCESSOR_COUNT=3`, `GOMAXPROCS=2` and an unused loopback
`Folders__EventStoreDaprHttpPort`. The verified empty Redis 7.4.12 backup
was `sha256:7C95F1B09178D13A1562D6F754A40145BD2F1BFCA43A50AE324910562125B29C`.
Aspire reported unhealthy placement and security probes. The fixture
timed out during host startup and exited 1 with one failed test, no errors
and no skips. This retry supplied no checkpoint timing evidence. The
managed Healthy baseline and recovery remain unqualified.

## Local EventStore scan decision on 2026-12-20

Jerome approved the local proposal to reuse the existing active-generation
catalog fence for authenticated POST `/api/v1/streams/scan/workload` only.
A stale catalog generation must never authorize delivery. Require generation
change, wrong route, denial and cancellation tests before deploying the
candidate to disposable infrastructure. Keep the clean writer requirement.
No pin change, publication or production rollout is authorized.

Jerome also approved a validated commit containing just the scan changes
and tests in a disposable EventStore clone, so the receiving gateway can
be tested against an exact clean revision. Retain the revision and patch,
verify the same maintenance conditions and remove the disposable clone.
The shared checkout and all dependency pins remain outside that commit.

## Scan verification on 2026-12-20

The disposable EventStore clone started at
`8efe3e2129c46c569415e8368ef428099d74ba41`. The four-file commit
`429e594269f31b6cab667972a7dac6fe7d918c8a` passed the pinned commitlint
checks. The retained patch has SHA-256
`e0fd397787012d98a9467f3b969b3b9b6a1163b8cd8abda54430cba1bf9712cf`.
The incremental bundle verified against the parent. The patch also passed
`git apply --reverse --check` in the EventStore working tree. The separate
Memories health validator and its tests are outside the commit.

The Development caller and receiver share a durable admission fence for
the exact native scan POST. Each dispatch still checks current authority.
The existing target, peer, workload and proof checks remain in force.
The initial source checks passed 141 cases including topology isolation.
The clean revision passed 117 overlapping cases across NativeScanFence,
RouteCatalogActiveGenerationLease, Sm4RouteCatalogOptimization,
NativeSourceScannerAuthorization, HeldMetadataDispatch and
RouteCatalogMixedVersionWriter. There were zero skips. The gateway assembly
reported the disposable revision and its ServiceDefaults assembly matched
both callers byte for byte.

Focused EventStore `dotnet format analyzers --no-restore --verify-no-changes`
passed for ServiceDefaults and Server.Tests. The equivalent whitespace
commands exited 2. They request same-line braces in both existing code and
the new test despite the Allman convention in the EventStore development
guide. The candidate retains the repository's existing brace placement.

Using the managed launcher above with three .NET processors, Go concurrency
two and an unused loopback EventStore sidecar port produced these controls.
Both managed runs exited 1 with one failure and zero skips.

- Original gateway and callers, empty-store backup
  `sha256:466924EEF7C7DF2CF10F78301B6C3C1DA4B90CB541A0FEDFE55FB415A530C085`.
  The test verified access denial, combined lag and Tenants failure,
  Tenants recovery, expiry and duplicate replay. The baseline and
  post-replay checkpoints missed C2. Named delivery returned Retryable
  after replay. The separate cold test passed with zero skips.
- Updated callers with the original gateway, empty-store backup
  `sha256:412CFE8E4CDF2937A7D2AF589D9CCC796BA64716A6E6555170E78ABCA2C80992`.
  The retained read completed within C2, the checkpoint was absent after
  C2 and the Worker returned HTTP 500.

On the clean scan revision the cold case passed one test with zero skips
using two .NET processors and Go concurrency two. It exercised the operator
session, Tenants outage, storage interruption and host replacement with the
unactivated gateway. The managed run used three .NET processors and Go
concurrency two. It verified the empty Redis 7.4.12 backup
`sha256:995E08C69EF67802C5EDB88E740E3FE0E49D5CE630EDCCA605FBC63F8D021AD0`,
the initial 503, zero checkpoints and retries while traffic was held, schema
1 protocol 2 readback, healthy gateway readiness and managed bootstrap.
The baseline retained read was within C2. The checkpoint was still absent
after C2. Named delivery completed or had already completed, but the
Worker returned HTTP 500 at the delivery assertion. The test exited 1
with one failure and zero skips.

A separate disposable diagnostic build recorded only phase bands and
exception types. The backup was
`sha256:12C73C7FFD54A9C4757175F5E9A794F7C0A471906D3E3CD64347CFF70A3DE0EC`.
During the cold delivery both Workers started scanning before C2 and
returned after it. Both found the entry already journaled. One observed
`SharedProjectionWriteUnavailableException` wrapping `InvalidOperationException`
in SDK catch-up. Named dispatch returned Retryable and the test exited 1
with no skips. This identifies overlapping work and a separate write
failure. The diagnostic run cannot qualify a steady-state deadline.

The final uninstrumented rerun used the same clean revision, five .NET
processors and Go concurrency three, and verified backup
`sha256:212016F3D7D88DAE713155DDA5DA2A68E47CEF7EEDBFD4061F44AD0437C567AD`.
The managed launcher exited 1 with one failure and zero skips. The Worker
returned HTTP 500 on the cold delivery before the steady-state sample.
The disposable clone was removed after the four files matched the working
copy byte for byte. No shared commit, dependency change or rollout followed.

Reproduce the two uninstrumented managed runs with the launcher in
“Managed checkpoint and replacement verification”, substituting the clean scan revision, the
processor counts for that run and an unused `Folders__EventStoreDaprHttpPort`.
The [test guide](../../../../../tests/Hexalith.Folders.AppHost.Tests/README.md#story-134-readiness-acceptance)
describes the separate Memories build, enrollment and store preconditions.
The managed baseline, isolated Tenants failure from Healthy and healthy
recovery after replay and restart remain open. No acceptance or release
credit is claimed for a late checkpoint or an indeterminate batch.

### Independent Folders checks

The source build used checked-out Builds
`7f20f3d471439d1941fdad63098abf09fac43b06` and EventStore 7.2.0.
The parent now records Builds `651ce6b45ea853d3d03bb09c785396b861e60b2d`.
The results do not qualify that newer catalog. The Debug source run
passed 7,450 ordinary cases across six assemblies, excluding 33 opt-in
cases. Regeneration reproduced PD10 byte for byte and the 26 overlapping
conformance checks passed. Both Debug policy gates passed.

After an implicit Release build failed with CS0234 in
`EventIdentityValidator.cs`, the isolated package build succeeded with
`-p:UseHexalithProjectReferences=false -p:UseNuGetDeps=true` on both
`dotnet restore Hexalith.Folders.CI.slnx -p:Configuration=Release -m:1`
and `dotnet build Hexalith.Folders.CI.slnx -c Release -m:1 --no-restore`.
Both Release policy scripts passed nine checks each. Focused Folders
whitespace and analyzer verification passed.

`python3 tests/tools/run_complete_project_tests.py --project-name Hexalith.Folders.Tests`
initially exited 1 with a timeout at line 78 of
`PermissionProjectionDeadlineCleanupTests.cs`. All nine cases in that
class passed separately using the identical Release test assembly.
The complete hook rerun with six .NET processors passed 3,401 cases,
with the two external-provider opt-ins unselected. Across all six hooks
and the UI and Workers suites, 7,993 Release cases passed counting the
core rerun once, including five enrolled AppHost and 11 enrolled Server
cases. These results overlap Debug and exclude the separate managed run.

## Concurrent delivery verification on 2026-12-20

Two concurrent deliveries reached the same SDK batch commit in the original
writer. Both new regression cases failed on that implementation, including
the case that cancels a duplicate. The Worker now checks the SDK admission
for the exact stream position and sequence before allowing a competing
writer up to ten short waits for that folder. Another folder's outstanding
journal does not make a completed duplicate wait. The ordinary SDK recovery,
source validation and final selected read still run. Only matching generation
and checkpoint integrity evidence can preserve the earlier visibility time.
The current clock still controls future evidence and ordering across streams.

For local reproduction, use a fresh workspace inside `run-with-temp`.
Keep the workspace source changes and the checked-out Builds version
`7f20f3d471439d1941fdad63098abf09fac43b06`. Build the Platform provider and
Memories server as in the [durability prerequisites](../../../../../tests/Hexalith.Folders.AppHost.Tests/README.md#durability-acceptance-prerequisites).
Save the full Memories Debug output. For the gateway, use a separate
disposable EventStore clone at the verified scan revision
`429e594269f31b6cab667972a7dac6fe7d918c8a` from the incremental bundle above.
Verify its source is clean. Restore and build the Debug solution with
`-p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=7.2.0 -p:Optimize=true -p:AspireCliBundlePath="$HOME/.aspire/bundle"`
and `-m:1` for the build. Restore the separately built Memories output to
its normal location. Do not copy any of those assemblies to the gateway.
Use the managed launcher above with the clean scan revision, an unused
loopback `Folders__EventStoreDaprHttpPort`, three .NET processors, Go
concurrency two and `Logging__LogLevel__Default=Warning`.

The first control used an empty Redis 7.4.12 backup
`sha256:06686DEAD0694FA35631078565BA5AACF548683DE059138F7CF57A1D74F10B6F`.
It verified the real writer cutover, tenant bootstrap, combined faults,
expiry and duplicate delivery, storage interruption and recovery.
The baseline, post-replay and pre-storage checkpoints missed C2. A Worker
replica exited with an out-of-memory error while the shell's process
group exhausted available tasks. Replacement could not verify the old
process. The run failed one case with no skips.

Subsequent launchers used `run-with-temp systemd-run --user --scope --quiet python3`
and `DOTNET_ThreadPool_ForceMinWorkerThreads=8` to isolate test processes.
An intermediate wait on the entire tenant journal still missed the
baseline. After replay the independent sample found the checkpoint.
Server reported Healthy while Workers reported lag and missing provider
evidence. The reason count assertion failed one case with no skips.
Its empty Redis 7.4.12 backup was
`sha256:5F31AFB1FACFD173A9DC52C3348861FB92B3C22B0E55C1B88951B2A7751A2083`.
Both launchers reported zero remaining owned paths and containers.

Two isolated startup attempts failed with a cancellation after the
four-minute fixture limit. One diagnostic attempt stopped at Dapr Sentry
health before any delivery. In the other attempt the EventStore sidecar
could not connect to its own disposable Redis instance. Docker reported a
published loopback port and running container, but loopback refused the
connection. Their respective empty Redis 7.4.12 backups were
`sha256:980DADA4C197E4240FCF5293D9E4DE116C7430C374CD5FAAC29C75EC275F9426`
and `sha256:1B2C8A81C6DF44B4667F9F6A22A68260912503C6A8A806598114E1F2AE7CA989`.

Between these starts the folder-specific version verified the writer
and managed bootstrap with the empty Redis 7.4.12 backup
`sha256:79EE6A68EA5BD554766901A52C0902E17AAA6C4071F276B1D6B6620F30C623F1`.
The baseline timer woke before C2 and the strict assertion rejected the
sample before the read. The fixture now recomputes remaining time from
the same retained timestamp on wake. It still makes one independent
checkpoint read and enforces the original 500 ms deadline. The run failed
one case with zero skips and left no owned paths or containers.

The next uninstrumented trial reached the final managed assertion. Its
empty Redis 7.4.12 backup was
`sha256:1E553052AC9FC71883F8E92A1703029DFA0CB0D903E68B2FED6906BA0E066455`.
It verified the inactive gateway's 503, held traffic with zero checkpoints
and retries, schema 1 protocol 2 readback, healthy gateway and managed
bootstrap. Both delivery routes completed. The retained read finished
within 500 ms for each required fresh event. The independent checkpoint
read after 500 ms found nothing in all four cases. Server and UI reported
Degraded during baseline, after replay, before storage interruption and
after process replacement. Workers reported lag and missing provider
evidence.

The same trial verified lag alone and together with Tenants failure,
removal of the Tenants reason on recovery, expiry without renewal on
duplicate replay, a storage timeout with independent liveness, storage
recovery and retention of the checkpoint. The UI reported loss of Server
contact. Both replacement processes showed missing evidence before new
work, retained the checkpoint and denied foreign access. The final
deadline assertion failed one test with zero skips. The isolated Tenants
case from Healthy and all four Healthy outcomes remain unverified. Both
startup failures and this managed run left zero owned containers and paths.

Use this command in the prepared disposable workspace. The enrollment
launcher owns the test only. Keep the outer temporary workspace open
through completion and cleanup. The disposable clone must contain the
original checked-out references, including the McpCli migration inventory.
Build the Platform provider using
`mvn -B -ntp -f references/Hexalith.Platform/infrastructure/keycloak-workload-binding/pom.xml package`.

```bash
git -C references/Hexalith.EventStore diff --quiet HEAD -- src &&
test "$(git -C references/Hexalith.EventStore rev-parse HEAD)" = 429e594269f31b6cab667972a7dac6fe7d918c8a &&
HEXALITH_FOLDERS_DISPOSABLE_WRITER_COMMIT=429e594269f31b6cab667972a7dac6fe7d918c8a \
Folders__EventStoreDaprHttpPort=$(python3 -c 'import socket; s=socket.socket();s.bind(("127.0.0.1",0));print(s.getsockname()[1])') \
HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION=true DOTNET_PROCESSOR_COUNT=3 GOMAXPROCS=2 \
DOTNET_ThreadPool_ForceMinWorkerThreads=8 Logging__LogLevel__Default=Warning \
  run-with-temp systemd-run --user --scope --quiet python3 -B \
  references/Hexalith.Platform/infrastructure/keycloak-workload-binding/run_owned.py \
  --owner disposable-folders-acceptance --lifetime-seconds 3600 -- \
  dotnet tests/Hexalith.Folders.AppHost.Tests/bin/Debug/net11.0/Hexalith.Folders.AppHost.Tests.dll \
  -class Hexalith.Folders.AppHost.Tests.ReadinessAcceptanceTests -explicit on -noLogo -noColor -showLiveOutput
```

### Timing diagnosis and remaining limit

A separate instrumented disposable build used empty Redis 7.4.12 backup
`sha256:1367169E66C2E3EAF3946DFE5CCA50AB7F3A5C126468199FB4385DC2F53369CA`.
Only host roles, fixed phases and age bands were recorded. For the
steady-state baseline the first Worker began native identity verification
within 250 ms. The second Worker and the Server's named fold began their
scans between 250 and 500 ms. One Worker finished scanning and saw
`AlreadyJournaled` within 500 ms. The named fold's scan and the other
Worker scan finished after 500 ms. No checkpoint was visible at the
independent sample.

For the event before storage interruption all three scans finished
within 500 ms, but both Workers and the named receiver confirmed the
checkpoint later. The sample after the deadline found the checkpoint.
This establishes its presence at that read only. The strict Healthy
assertion failed on Server lag. This diagnostic failed one case with
zero skips. Both binaries were restored byte for byte and the launcher
reported zero owned paths and containers.

A shorter duplicate wait cannot make the named fold finish before its
own authenticated scan returns. The coordinator must still finish durable
installation and each host must verify visibility. Reusing an unrelated
receiver's authority, acknowledging admission as a commit or extending
the deadline would invalidate the check. These local runs identify stages
to measure further, without establishing a production latency distribution
or qualifying the rollout. Story 13.4 remains in progress.

### Regression checks

The two new concurrent delivery cases failed against the earlier writer.
After the changes all 344 Workers cases passed in both configurations.
Two existing race injections initially fired during the additional
checkpoint observation instead of the intended recheck. Their triggers
now account for that read. All 39 cases in that class passed in Debug
and Release, with the original stability and tamper assertions intact.
The Debug Server default run passed 2,204 cases, excluding 11 opt-ins.
Both Debug policy gates passed nine checks each. PD10 regeneration was
byte-identical and the 26 focused conformance checks passed.

In the isolated Release package workspace the Contracts hook initially
failed two tests because the temporary copy omitted the McpCli migration
inventory. Restoring that unchanged input and rerunning the affected
hooks gave 7,998 passing Release cases across the six complete project
hooks and the UI and Workers suites, counting each final run once. This
includes five enrolled AppHost cases, 11 enrolled Server cases and 68 UI
browser cases. It excludes the separate managed trial and unselected
opt-ins. No shared dependency, deployment or approval record changed.

### Independent verification on 2026-12-20

The fresh Debug build with the scan revision above passed with one warning.
PD10 regeneration matched byte for byte. The six default assemblies passed
7,455 cases, excluding 33 opt-ins. Both policy scripts passed with
`-SkipRestoreBuild`. These counts overlap the Release results.

The managed command above exited 1 with one failure and zero skips.
`WaitForSidecarAsync` was cancelled during startup after connection
refusals. This attempt supplied no delivery measurements. The same
launcher with `ColdReadinessAcceptanceTests` and the writer commit
variable unset passed one case with zero skips. Both launchers reported
zero remaining owned containers and temporary paths. The four missed
checkpoints in the completed managed scenario still block acceptance.

## Approved corrective implementation, 2026-12-20

Decision: Jerome approved the Story 13.4 freshness replan and resumed this build. Keep the story in progress. Preserve the frozen matrix, 500 ms maximum, independent authorization per receiver and durable selected checkpoint evidence. The following work is authorized in sequence. Verification remains pending.

- [x] Hexalith.EventStore owns the scanner. In a disposable clean clone based on the verified scan revision above, test and implement the combined first bounded page and initial current proof in `src/Hexalith.EventStore.Client/Streams/NativeSourceScanner.cs`. Use the existing exact signed workload route and a bounded positive upper sequence. Retain the final independent current read, full prefix, page bounds, retention, incarnation, growth retry, cancellation and authorization checks. Prove two requests for one stable short stream and exercise boundary, change, refusal and malformed-page cases in NativeSourceScannerTests and related suites.
- [x] Preserve the validated candidate as a Conventional Commit only in the isolated EventStore clone. Retain the revision, incremental bundle, patch and concise verification evidence under the Folders checkout's ignored .artifacts directory. The prior base and bundle are in .artifacts/13.4-verified-scan.0T85nR. Verify the bundle, keep the writer clean and use that revision for both callers and the gateway. Do not edit shared EventStore, move pins, publish, push, change grants or touch production. Preserve existing workspace edits. Use run-with-temp for disposable jobs, with copies and build outputs inside its private TMPDIR.
- [ ] Hexalith.Folders owns deployed integration. Follow Concurrent delivery verification above and the AppHost guide, including separate Memories build, backup, quiescence, administrator cutover and cleanup. Rerun the uninstrumented managed and cold suites with no skips. Measure scan, installation and selected read separately in disposable diagnostics as needed. Do not credit diagnostics as acceptance.
- [ ] Only if measured installation cost still warrants it, EventStore may bound concurrency for independent pointer and anchor reads in SharedProjectionEpochCoordinator.BuildCopyOnWriteBatchAsync. Preserve order, expiry, generation, CAS, receipt, conflict and restart recovery. Test before using a new clean validated disposable candidate. Review Folders OperationalStatusProjectionWriter for measured redundant reads within one authorized delivery only. Keep the named dispatch observation, separate source validation and selected generation readback. Skip further optimizations if the matrix passes. Refresh affected PD10 evidence and rerun checks. If these measures cannot meet the deadline safely, stop and report the evidence and remaining blocker.

All four fresh phases require Healthy Server and signed-in UI with Workers degraded solely for missing provider evidence. Require isolated Tenants failure from Healthy, combined faults, replay, expiry, recovery, replacement, denial and independent liveness as before. No deployment beyond disposable infrastructure is authorized.

### Combined first page verification on 2026-12-20

Disposable EventStore commit `859dba53195a6d7fb8b36dbaef07860aff604503`
extends `429e594269f31b6cab667972a7dac6fe7d918c8a`. The first signed
request covers positions 1 through 255 and returns the initial head proof.
A short stable stream takes two requests including the independent final
read. The Folders test source now reports truncation against the lesser
of the requested upper bound and the actual head, as the gateway does.

Nine regression cases failed on the original scanner. The candidate passed
39 Client, 64 DomainService and 119 Server cases with zero skips. The
ignored directory `.artifacts/13.4-first-page.igTp4K` contains the exact
revision, incremental bundle, patch, checksums, commitlint receipt and
test selection in `verification.md`. A second disposable clone verified
both bundles in order and the patch against its base. EventStore analyzer
checks passed. The focused whitespace commands exited 2 on the same
brace-style disagreement described under Scan verification.

Use the Concurrent delivery verification command with the new commit in
both places, the same Builds checkout and separately built Memories.
The gateway and both callers loaded identical scanner assemblies. The
managed run verified the empty Redis 7.4.12 backup
`sha256:657B7C931CB9546692157880F9FF55E11FF7DCFA9964C3D38571319733046853`,
initial 503, held traffic, zero checkpoints and retries, administrator
activation, schema 1 protocol 2 readback, healthy gateway and managed
bootstrap. The baseline, post-replay and pre-storage retained reads
finished within C2. All three checkpoint samples were absent after C2.
Both backends reported lag and the signed-in UI reported Degraded.

The run verified combined Tenants loss and lag, Tenants recovery, expiry
without renewal on replay, independent liveness, storage recovery, lost
Server contact, checkpoint retention and foreign denial after replacement.
The cold Worker delivery after replacement returned HTTP 500 before the
fourth sample. The managed case exited 1 with one failure and zero skips.
With the commit variable unset, `ColdReadinessAcceptanceTests` passed
one case with zero skips. Both launchers reported zero owned containers
and temporary paths remaining.

### Timing and read review

A separate diagnostic build changed only the two disposable callers.
It recorded host role, phase and duration bands. The gateway remained
clean. The diagnostic used verified empty Redis backup
`sha256:EA66C603723D43A9B9430A7B1A3DB32AEC7A73CCAF06DD4248514045CA3321E5`.
At the baseline one Worker scan finished within 500 ms of persistence.
Two further Worker scans ended later. The named Server scan began
after 500 ms and completed within one second of persistence. Its own
duration was above 250 ms and at most 500 ms.

In this phase the Server spent at most 25 ms preparing copy-on-write
pointers and at most 50 ms executing the batch. Workers spent at most
50 ms preparing pointers and at most 250 ms executing batches. The
observed Worker selected reads took at most 25 ms. Named dispatch
returned Retryable before a successful Server selected read. The run
failed one case with no skips. It supplies no acceptance evidence.
Both caller assemblies were restored and compared byte for byte with
the gateway copy. The launcher reported zero remaining owned paths
and containers.

Parallel pointer reads cannot recover a deadline that expired before
Server began its scan. In `OperationalStatusProjectionWriter` the first
checkpoint anchors source validation. The next read detects a concurrent
completion during the remote scan. The sequence and message receipts
detect distinct conflicts. The final selected-generation read and named
response observation confirm visibility after the SDK batch. Removing
these reads would lose the stability checks covered by
`OperationalStatusRoundSevenTests`. No shared coordinator or writer
change was justified by these measurements.

A second uninstrumented trial verified empty Redis backup
`sha256:F2FDD5774466F278DBF38F785275BD2D0AC47FC15099DE925CF14A36CCB15067`.
The replacement Worker completed its first delivery. This time the test
reached the final assertion. All four fresh retained reads were on time.
All four checkpoints were absent after C2, including after replacement.
The run failed one case with no skips and left zero owned containers and
paths. The initial runs and diagnostic overlapped local test suites.
Contention could affect these timings.

### Regression checks for the combined page

`timeout 90 aspire run --non-interactive` stopped during the build and
`aspire describe --non-interactive` found no host. The optimized Debug
solution build with the source switches above initially failed at
`Hexalith.Builds.Tooling.csproj:58` with MSB3073 when PowerShell could
not start a thread. The same build under `systemd-run --user --scope`
with `DOTNET_PROCESSOR_COUNT=3` and `--disable-build-servers` passed.
The six Debug assemblies passed 7,455 ordinary cases, excluding 33
explicit cases. Both policy scripts with `-SkipRestoreBuild` verified
nine checks each. PD10 regeneration reproduced all 1,948 entries byte
for byte and the overlapping 26 focused conformance checks passed.

The separate Release package build passed with zero warnings or errors.
Using the package-mode commands in Independent Folders checks, the six
complete project hooks plus UI and Workers passed 7,998 cases including
68 browser cases, five separately enrolled AppHost cases and 11 enrolled
Server cases. Both Release gates passed nine checks each. Focused Folders
whitespace and analyzer verification passed. Package runs cover Folders
compatibility only. The disposable scanner is exercised in Debug.

### Isolated deployment outcome

After all other checks finished, the same managed launcher ran twice on
fresh stores with uninstrumented callers and the verified gateway. Both
runs verified the Redis backup, quiescence, administrator cutover and
managed bootstrap. The 500 ms rule and independent readback stayed intact.

- Backup `sha256:3B990A5CCF9D5ECE6FBC7179996C784330C791FCFDB5B615F53F274B01E36EDD`.
  Server and the signed-in UI were Healthy at baseline and after replay.
  Workers reported only `provider_missing`. Isolated Tenants loss caused
  degradation without lag and recovery restored Healthy. Before the
  storage fault the independent sample found the checkpoint, but both
  receivers still reported lag. The Server status assertion failed.
- Backup `sha256:A7B99E6579012E7A9002F7864069BF69EFF545AC2ED25F7B7869DC4E1DB9ED03`.
  The control passed all three of those fresh phases. It verified lag
  alone and combined with Tenants loss, expiry and duplicate delivery,
  the isolated Tenants fault and recovery, storage timeout and recovery
  to Healthy, liveness, UI contact loss, retained checkpoint, missing
  observations and access denial after replacement. The new retained
  event was readable within C2. Its selected checkpoint was absent at
  the deadline. Both receivers reported lag, and the UI reported
  Degraded. Only the post-replacement phase failed the final assertion.

The isolated diagnostic used backup
`sha256:79FF498119DF3F727128FDB159E2469A193885F7059A793D12BF5817117EFB2E`.
At the baseline the current scans took over 100 ms and at most 250 ms.
Server pointer preparation and successful selected reads took at most
10 ms each. Worker pointer preparation took at most 25 ms. Server batch
execution took over 50 ms and at most 100 ms. The sample found the
checkpoint but a Worker returned 500. The diagnostic did not reach
replacement. Both caller binaries were restored and verified. These
bands do not establish that pointer concurrency would resolve the missed
deadline or the intermittent delivery failure.

Each isolated launcher exited 1 with one failed test, no skips and zero
remaining owned containers or temporary paths. No run established all
four Healthy outcomes. Story 13.4 remains in progress. No approval,
shared dependency, publication or production rollout changed.

## Approved concurrency and freshness correction, 2026-12-20

Decision: Jerome approved the Story 13.4 replan on 2026-12-20 and requested resumption. Keep the story in progress and preserve the frozen matrix, 500 ms maximum, existing test assertions, independent authorization per receiver and durable selected checkpoint evidence. The following conditional sequence supersedes the earlier outstanding optimization tasks. Record results here. No shared EventStore edits, dependency or grant changes, Folders commit, publication, push, production access or rollout. Preserve all workspace edits.

Diagnostic inputs and results are in the ignored .artifacts/13.4-replan-evidence.FOoAh5 directory. The two reproduction text files include the exact disposable probe commands. They exercised the actual protocol and Folders processor over in-memory stores. Two identical installers conflicted at all four participant positions. An older installer resumed after another completed and a successor committed, overwriting the newer row. A peer completion after either the initial checkpoint or the first receipt made Folders reject an identical event. Worker preflight and the coordinator through fold made 16 and 19 observed store reads before scanning. Counts do not measure duration. These reproductions cannot attribute an individual deployed HTTP 500.

- [x] EventStore first. Reconstruct clean 859dba53195a6d7fb8b36dbaef07860aff604503 in a disposable clone from both bundles as described above. Use run-with-temp with repository copies, feeds, and build outputs under its private TMPDIR. Keep one workspace open across commands as needed. Use Builds 7f20f3d471439d1941fdad63098abf09fac43b06 from local history to reproduce the deployment inputs. Before implementation check Aspire as above. Add deterministic regressions in tests/Hexalith.EventStore.Client.Tests/Projections for matching lost participant CAS, late installer after peer completion and newer write, abandonment and restart. In src/Hexalith.EventStore.Client/Projections/ReadModelBatchProtocol.cs re-read marker and participant before compensating a lost write. Recognize only the same live preparation, exact scope, fingerprint, ordinal, predecessor, candidate, expiry, concurrency and required proof. Reconcile committed or completed work through existing durable verification. Never install again over a successor. Keep true conflict handling, staged recovery, cancellation, retirement, compensation and evidence safeguards. No coordinator change absent a demonstrated need. Run related regression suites.
- [x] Preserve the validated candidate as a Conventional Commit only in the isolated EventStore clone using its required validation. Retain the revision, incremental bundle, patch, checksums and concise verification evidence under ignored .artifacts. Verify the bundle and clean writer. No remote operations.
- [x] Folders second. Add concurrent completion tests in tests/Hexalith.Folders.Tests/Projections/OperationalStatus/OperationalStatusRoundSevenTests.cs. In src/Hexalith.Folders/Projections/OperationalStatus/OperationalStatusProjectionWriter.cs use bounded revalidation when receipts appear against an old anchor. Require proven advance, independent native validation, matching source, both receipts, intact required views and stable selected generation and digest. Preserve rejection of tampering, real reuse, cancellation and indeterminate outcomes. Keep existing duplicate and named path observations. Rerun affected checks and regenerate PD10.
- [ ] Measure remaining latency in isolated disposable builds with matching candidate, gateway and both callers. Follow Concurrent delivery verification and the AppHost guide including separate Memories build, backup, maintenance and cleanup. Use only safe phase and age bands from retained read through authorized ingress, permissions, catalog, registration, journal, catch-up, initial reads, scan, install, selected read and confirmation. Correlate Worker failures with stage and SDK outcomes before translation. Only if elapsed evidence warrants it may independent receipt reads overlap this receiver's authorized scan after a valid anchor, retaining every check. No warm-up, timer, processor, duplicate wait, scanner request or pointer tuning. Rerun the uninstrumented full managed and cold suites with no skips and all original requirements. Do not count diagnostics as acceptance. Report a remaining miss or unresolved correctness failure before expanding scope. Broader dispatch or recovery redesign requires another decision.

### Concurrent installer and receipt verification, 2026-12-20

The isolated EventStore revision `ad5a47a729a496f6ec9b1aea83a09e8c6d932795`
extends `859dba53195a6d7fb8b36dbaef07860aff604503`. The ignored directory
`.artifacts/13.4-installer.xZf2dc` contains the incremental bundle, patch,
revision, checksums, pinned commitlint receipt and reproduction notes.
The three bundles verified in order in a second clone. The patch passed
forward and reverse checks. No shared source or revision changed.

Seven regressions failed on the parent. Additional tests reproduced a late
create after a successor delete, including interruption before readback.
The installer now joins the exact preparation without rewriting its ETag.
It checks the marker, participant and required proof before accepting a
lost write. Ordinary completed reads require physical compaction. Retry
can erase only an exact late create with an absent predecessor under a
stable completed receipt. Retained owner recovery keeps its existing
discoverability rules. All 838 Client projection cases passed with
zero skips, including two live recovery cases on isolated Dapr and Redis.

The original Folders writer failed six cases in the expanded suite.
A receipt observed against an older checkpoint now triggers one independent
validation of the selected advance, native source, receipts and required
views. A final selected read must preserve generation and integrity.
All 235 operational projection cases passed, including 47 in Round Seven.
Both changed paths were already in the PD10 inventory. Regeneration
matched byte for byte and all 26 conformance cases passed. Both policy
scripts passed nine checks each with `-SkipRestoreBuild`. Focused Debug
formatting exited successfully with workspace warnings, including missing
references in the test analyzer run.

`timeout 90 aspire run --non-interactive` and solution restore failed
at FrontComposer's catalog guard for EventStore 7.2.0. The installed
FrontComposer source qualifies 7.4.0 but omits 7.2.0. The solution directly
includes FrontComposer projects. `aspire describe --non-interactive`
found no running host. The disposable Debug project builds used the
Concurrent delivery flags with Builds `7f20f3d471439d1941fdad63098abf09fac43b06`
and the earlier diagnostic overrides `-p:HexalithFrontComposerFromSource=false`
and `-p:HexalithFrontComposerTestingFromSource=false`. These checks do
not qualify the source dependency set. Memories built separately with
the local health route validator. The workload provider built with Maven.

### Disposable age bands, 2026-12-20

The gateway and both uninstrumented callers had the same EventStore
Client SHA-256 `C77E8DACD6890A92F87C88F987F6C6A1F15FC28B1D72B809B5C5B482987F92E4`.
A diagnostic variant recorded fixed phase and source age bands only
in the disposable callers and driver. The gateway stayed clean. The
verified empty Redis backup was
`sha256:C46DA49C0332ABE0AB3C99D6BC90771AB874C8DA6CD1601317ED2BBC7EF3C7FD`.
Ages below are upper bounds in milliseconds since the retained event.
The bands end at 10, 25, 50, then every 50 through 500, then 750 and
1000. Each excludes its lower boundary. Late means over 1000.
Subtracting band labels cannot establish per-stage durations.

| Phase | First delivery | Baseline |
| --- | --- | --- |
| Retained read, token start and catalog start | 350 | 250 |
| Catalog end | 450 | 250 |
| Direct Worker request | 350 | 250 |
| Named registration start / end | 500 / 750 | 250 / 250 |
| Named journal start / journaled / catch-up | 750 / 750 / 750 | 250 / 300 / 300 |
| Named anchor, both receipts and scan start | 750 | 300 |
| Named scan end, fold and installation start | Late | 450 |
| Named installation completed | Late | 500 |
| Named selection and confirmation | Late | 750 |
| Both responses complete | Late | 750 |

Independent Worker observations include broker deliveries. The first
event had ingress bands 50 and 400, permission completion 150 and 400,
registration completion 200 and 450, then initial reads and scan starts
250 and 500. Scans ended at 750 and Late. Both confirmed Late.
For baseline, ingress, permission completion, registration, resume and
anchor reads were at 100 and 250. The corresponding scan starts were
100 and 300. Scans finished and journals returned AlreadyJournaled in
bands 300 and 400. Both catch-ups and installation starts reached band
500. Installation returned Completed and AlreadyCompleted without a
conflict, followed by selected reads, confirmation and indexing in band
750. No Worker failure stage or HTTP 500 occurred. The diagnostic did
not identify individual requests across overlapping operations.

Both retained reads were within budget and both pairs of responses
finished beyond 500 ms. The baseline sample found the checkpoint, but
both receivers reported lag. The Server failed the expected Healthy
assertion before replacement. The diagnostic provides no replacement
sample and does not count as acceptance. The initial reads usually
shared a band with scan start. This evidence does not justify overlapping
receipts with authorized scans. No timing or dispatch change was made.

### Uninstrumented deployment, 2026-12-20

The driver, Server and Workers were restored byte for byte before running
the two original classes. The Concurrent delivery launcher used
`ad5a47a729a496f6ec9b1aea83a09e8c6d932795` for the managed run with
verified empty Redis 7.4.12 backup
`sha256:3C6B3720D7F0F5DDAE8A2AAC65A357EE683874147B22E64878A8A05264451E29`.
It verified the initial 503, held traffic with zero checkpoints and
retries, administrator activation, schema 1 protocol 2 readback, healthy
gateway and human-attributed managed bootstrap.

- Baseline missed the checkpoint deadline. Both receivers reported lag.
  Server and the signed-in UI reported Degraded.
- The combined lag and Tenants failure recovered to lag alone. The delayed
  commit expired, and replay preserved the checkpoint without renewing it.
- After replay the independent sample found the checkpoint. Both calls
  completed within budget. Server and UI reported Healthy. Workers
  reported only missing provider evidence. The isolated Tenants failure
  degraded Server and UI, then both returned to Healthy.
- Before the storage fault the independent sample found the checkpoint,
  but both responses together exceeded the budget. Both backends reported
  lag. `ReadinessAcceptanceTests.cs:360` rejected the Server status.
  The command exited 1 with one failure and zero skips. Storage timeout,
  process replacement and their recovery checks were not reached.

With the writer commit unset the uninstrumented
`ColdReadinessAcceptanceTests` passed one case with zero skips.
The gateway remained unavailable. The test verified independent liveness,
Tenants loss and recovery, signed-in UI status, state store timeout and
recovery, replacement and continued denial to foreign and unenrolled
callers. Both clean launchers and the first diagnostic reported zero
owned containers and temporary paths remaining.

A final attempt to capture replacement age bands used a fresh empty
Redis backup `sha256:7E6DFB9E5E6F3A764DA61E3BCE0F55A46459E0248001A4273D672D4708319714`
and the same diagnostic callers. EventStore became ready. The four-minute
fixture timeout cancelled `WaitForSidecarAsync` during the Tenants probe,
before cutover. One case failed with no skips. Cleanup reported zero
owned containers or paths. The original binaries were restored byte for
byte. There is no replacement timing evidence for this revision.

### Regression checks on the final binaries

The isolated Release project builds used
`-p:UseHexalithProjectReferences=false -p:UseNuGetDeps=true`.
The complete core hook passed 3,409 cases with two external opt-ins
unselected. The first Contracts hook failed 76 generator checks because
the project build omitted the separate parity oracle executable. After
building `tests/tools/parity-oracle-generator/Hexalith.Folders.ParityOracleGenerator.csproj`
in both configurations, the complete Release Contracts hook passed all
735 cases with zero skips. Package runs cover Folders compatibility
only. The workspace dependencies and package pins remain unchanged.

All six uninstrumented Debug assemblies used the clean candidate.
The initial core run overlapped the Release checks. Two Forgejo cases
timed out waiting for a worker at `ForgejoSmartHttpGitTransportTests.cs:638`.
All 67 cases in that class passed in isolation and the unchanged complete
core assembly passed on its own. Counting the final runs once, 7,463
ordinary cases passed across core (3,409), Workers (344), Server (2,204),
Contracts (735), UI (590) and AppHost (181), with 33 opt-in cases unselected.
The managed and cold outcomes above are separate.

Story 13.4 remains in progress. The managed 500 ms requirement and
Healthy matrix remain open. No broader dispatch or recovery change
was attempted.

### Independent check and remaining scope, 2026-12-20

Replayed the two original deterministic probes with the installer bundle
loaded after the scanner bundles. The candidate resolved all four
contested positions with one Completed and one AlreadyCompleted,
four compacted rows and an AlreadyCompleted retry. The newer row survived
the paused installer. Both formerly rejected receipt interleavings
completed with valid checkpoints. Each observed two additional requests
for the independent receiver scan. The ignored candidate directory holds
eventstore-final.log and folders-final.log. PD10 regeneration to a separate
file matched the working inventory.

The ordinary tests cover the frozen matrix, including the 500/501 ms
boundary, failure precedence, stale and missing evidence, caller and
listener denials, cancellation and bounded probes. Deployed acceptance
remains incomplete. The managed command in Concurrent delivery verification
with the installer revision exited 1 at the pre-storage Healthy assertion.
The cold case cannot qualify managed replacement. The earlier HTTP 500
was absent from the observed deliveries. Its originating stage remains
unproven. Preserve the current tests and timing. A broader change to
dispatch or recovery remains outside this approval.

## Approved latency investigation and conditional correction, 2026-12-20

Decision: Jerome approved the Story 13.4 latency replan and resumption on 2026-12-20. Keep this story in progress. This scope supersedes the earlier restriction on dispatch only as stated below. Preserve the existing working changes, concurrency corrections, frozen acceptance matrix and the 500 ms maximum. Use only disposable infrastructure. No shared EventStore edits, grant changes, dependency updates, Folders commit, publication, push or production work. Record results here. Stop for another decision if broader architectural or recovery changes become necessary.

The [component measurements](../../../../../.artifacts/13.4-latency.5cJRLpZ8/measurements.log) and adjacent reproduction commands verified the three bundles through the installer revision. One Worker alone scanned twice. Overlapping receivers made one scan each. Separate processes did not reproduce a large installer slowdown. Winston deferred changing installer scheduling or combining scans without managed evidence. Preserve the existing protocol. The envelope timestamp predates durable save. HTTP completion is diagnostic. Each receiver needs its own confirmed durable visibility.

- [x] Rebuild the exact installer candidate from the three local bundles. Follow Concurrent delivery verification, Concurrent installer and receipt verification and the AppHost guide above. Run with run-with-temp, keeping all copies, build outputs and feeds under its private TMPDIR. Keep the workspace alive while needed. Use Builds 7f20f3d471439d1941fdad63098abf09fac43b06 from local history, the documented FrontComposer diagnostic selection if needed, matching gateway and callers, separate Memories build, real enrollment, backup, maintenance and cleanup. Check Aspire before changes. Run an isolated managed diagnostic through replacement. In disposable copies only record bounded metadata-only duration and retained-age bands. Distinguish broker, direct Worker and named attempts. Separate event stamping, persistence, publication, actor return, command acknowledgement, retained read, dispatch, admission, permissions, registration, journal, initial reads, each scan, catch-up, installation, selected confirmation and response. Use the existing first and measured deliveries after replacement. Never weaken or skip an assertion to reach later phases. No artificial warm-up or timer, processor, pointer, request-count, receipt-overlap or duplicate-wait tuning. Keep the clean writer requirement. A diagnostic does not qualify acceptance.
- [x] Implement only the smallest correction supported by those measurements. EventStore owns the deferred projection trigger in SubmitCommandHandler, ProjectionActivationWorker and the durable outbox. If dispatch delay is confirmed, signal the existing bounded activation worker immediately for the exact eligible revision after proven successful publication, actor return and durable restoration. Accepted alone can include failed publication. Preserve write-ahead, independent current catalog authorization, execution fences, revision checks, bounded cancellation, crash recovery, periodic fallback, and both broker stalls with no checkpoint. No actor reentrancy or new grants. If repeated native verification materially contributes, Folders may reuse an exact preparation only within one independently authorized delivery in OperationalStatusProjectionWriter under EventStore coordinator fences. Require unchanged authority, complete original prefix and final current proof, generation, predecessor, canonical delivery, receipts, views, expiry and cancellation. Discard on change and revalidate. Never share authority across deliveries. Keep compaction, CAS, receipt and successor protection and final selected-generation validation on both routes. If neither condition is supported, report evidence before expanding scope.
- [ ] Test affected behavior and regressions, including denial, loss, concurrent delivery and restart. Only validated Conventional Commits within an isolated EventStore clone are authorized. Retain revision, incremental bundle, patch, checksums and concise evidence under ignored .artifacts and verify clean inputs. Restore uninstrumented binaries. Rerun unchanged managed and cold suites with zero skips, all four Healthy phases, isolated and combined faults, replay, expiry, storage recovery, replacement, independent liveness and denial. Keep Workers degraded only for missing provider evidence in fresh phases. Recheck affected Folders gates and PD10. Report all remaining misses honestly.

### Managed delivery measurements, 2026-12-20

Verified all three bundles through `ad5a47a729a496f6ec9b1aea83a09e8c6d932795`.
The Debug build used the Concurrent delivery command settings and Builds
`7f20f3d471439d1941fdad63098abf09fac43b06`. The unmodified
`timeout 90 aspire run --non-interactive` exited 6 and
`dotnet restore Hexalith.Folders.slnx -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0`
exited 1 on FrontComposer's qualification guard for EventStore 7.2.0.
`aspire describe --non-interactive` found no host. Project builds used
the two documented FrontComposer package switches. Maven, the independent
Memories build and the clean installer build succeeded. Gateway, Server
and Workers loaded identical EventStore.Client binaries in each build.

The [diagnostic evidence](../../../../../.artifacts/13.4-activation.KeLMAi/diag/verification.md)
includes the incremental diagnostic bundle, separate Folders instrumentation
patch, checksums, verified empty Redis 7.4.12 backup references and phase logs.
All four disposable enrollments verified the initial 503, held traffic with
zero checkpoints and retries, administrator cutover, protocol 2 and schema 1
readback, healthy gateway and managed bootstrap. All reported zero remaining
owned containers and temporary paths. Each ran one test with zero skips.

The table reports upper-inclusive retained-age bands in milliseconds.
The limits are 1, 5, 10, 25, 50, 75, 100, 150, 200, 250, 300, 350, 400, 450,
500, 750, 1000, 1500 and 2000. Each interval excludes its lower boundary.
The origin is event stamping. The logs separately report durations.
The independent checkpoint sample cannot establish when a receiver
confirmed the selected generation.

| Run and phase | Saved | Published | Actor return | Restored | HTTP ack | Retained read | Named ingress | Named scan end | Named confirmation | Direct Worker confirmation |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 baseline | 50 | 50 | 75 | 100 | 150 | 250 | 250 | 450 | 750 | unavailable |
| 2 baseline | 25 | 50 | 75 | 75 | 100 | 250 | 250 | 400 | 750 | 750 |
| 3 before storage | 25 | 50 | 75 | 75 | 150 | 200 | 200 | 500 | 750 | 750 |
| 4 baseline | 25 | 50 | 75 | 75 | 150 | 200 | 200 | 400 | 500 | 500 |
| 4 first after replacement | 50 | 100 | 150 | 150 | 300 | 350 | 400 | 750 | 1000 | 1000 |
| 4 measured after replacement | 50 | 50 | 75 | 75 | 150 | 200 | 200 | 350 | 450 | 450 |

The first three runs found a checkpoint at the failing sample and then
failed the Server Healthy assertion. Run 3 had already verified combined
and isolated Tenants loss, expiry and duplicate delivery. Run 4 passed
all four Healthy phases and the fault, denial, liveness and replacement
checks. For its measured replacement, the additional broker attempt
confirmed in (500,750] after a peer read in (450,500]. Only matching
generation and digest can preserve evidence of earlier visibility.
The first replacement broker trace and run 1's direct baseline trace
were unavailable. No timing is inferred for either missing observation.
The diagnostic pass receives no acceptance credit.

For run 2's baseline named call, the journal took (10,25] ms, the
native scan (100,150] ms and the batch (75,100] ms. The selected
read took at most 5 ms and confirmation at most 1 ms. During run 3
before the storage fault, the broker journaled first. Its scans
took (150,200] and (100,150] ms. The direct and named receivers
reported AlreadyJournaled. Each still needed its own proof. Winning
the journal does not establish how much time a single-delivery reuse
could save by the later confirmation deadline.

On both failed baselines, publication and durable restoration finished
by 100 ms while named ingress occurred after 200 ms. The two broker
stalls in runs 3 and 4 also restored durable work after publication failed.
Only the exact, proven publication can safely prompt early delivery.
The broker repeated a native scan during run 3's pre-storage miss.
The named and direct attempts each scanned once there and both were late.
These observations favor addressing the shared dispatch delay first.
No scan reuse, scheduling adjustment to installation or deadline change
was made. The uninstrumented output trees were restored and compared
byte for byte. Regenerating PD10 to a separate file matched the inventory.

### Published activation candidate, 2026-12-20

The [incremental bundle](../../../../../.artifacts/13.4-activation.KeLMAi/candidate/candidate.bundle)
contains EventStore `4906f145b6d6eac3820d478fb3140f621256e74f` on
the clean installer. The [checks and reproduction commands](../../../../../.artifacts/13.4-activation.KeLMAi/candidate/verification.md)
accompany the patch, revision, validation record and checksums. A second
disposable clone verified the bundle and both patch directions. The
diagnostic and product commits have the same parent. Only the product
commit went into the uninstrumented build.

The durable outbox returns the predecessor and the new revision from
the successful compare and swap. After actor return and bounded
restoration, the handler checks that the predecessor matches its own
write-ahead revision. It requires a successful actor result and a fresh,
matching Completed status with committed sequence and event count.
After the execution fence it can offer that revision to the running
worker. Failed publication, reconciliation, cancellation, ambiguous
evidence or a different outbox leaves recovery to the existing paths.

The eight-entry queue offers work without waiting. The hosted worker
shares its eight execution slots with the unchanged periodic scan,
acquires independent catalog authority and rechecks the exact revision.
The orchestrator repeats the check under its projection lock before it
can adopt or clean a different revision. Work remains durable on signal
loss. A 30-second budget and host cancellation bound the attempt while
existing lease and drain rules still protect unfinished remote calls.

The positive regression failed on the installer with 28 other cases
passing. An initial corrected test stopped during an outstanding call.
The final test waits for independent lease release. All 339 focused
cases passed twice with zero skips, including denial, loss, concurrent
replacement, restart, publication, actor fences and legacy delivery.
Both analyzer checks passed with workspace warnings for tests. The
two whitespace verifications exited 2 on brace style and indentation.
The EventStore guide requests Allman braces. The exact commands are
in the candidate evidence.

### Clean activation deployment, 2026-12-20

The [filtered results](../../../../../.artifacts/13.4-activation.KeLMAi/candidate/acceptance.log)
use the Concurrent delivery command with the clean candidate as
`HEXALITH_FOLDERS_DISPOSABLE_WRITER_COMMIT`. The SHA-256 of
EventStore.Client was
`f2365c924b0ebab4f9b2e0cd3a71e55ed418832fd4efa04c6e5c1a206ff0d05c`
on the gateway, Server and Workers. The empty Redis 7.4.12 backup was
`sha256:08EC58D64BFA002413A5FD08AF858592E84D5D6231ED4E7B8583ADC17748760D`.
The managed launcher verified the initial 503, zero checkpoints and
retries in maintenance, administrator activation, protocol 2 and
schema 1 readback, healthy gateway and managed bootstrap.

The baseline had a checkpoint at C2, Healthy Server and UI and only
missing provider evidence on Workers. Both broker holds kept the
checkpoint absent. The combined projection and Tenants failure,
recovery, stale evidence and duplicate replay checks passed. After
replay, the retained read occurred within budget and the independent
sample found the checkpoint. Both receivers reported lag. The Server
Healthy assertion at `ReadinessAcceptanceTests.cs:360` failed. This
run did not reach isolated Tenants loss, storage or replacement. The
managed command exited 1 with one failed test and zero skips.

The same deployment command with `ColdReadinessAcceptanceTests` and
the writer override unset passed one test with zero skips. The cold
gateway stayed unavailable as expected. Tenants and storage recovered,
the operator saw the outage and replacement, and independent caller
and foreign tenant denials held. Both launchers reported zero remaining
owned containers and temporary paths.

### Independent worker trace, 2026-12-20

The [separate diagnostic](../../../../../.artifacts/13.4-activation.KeLMAi/trace/verification.md)
used `d3b64531c581845e0f71021e1ba19f1aebc6c104` on the product
candidate. The explicit test call and hosted activation each marked
their outgoing named requests for classification alone. Both reached
the production receiver. The initial creation and the subsequent
baseline had distinct calls. Both hosted attempts finished during
the second phase. The trace explains attribution and its limits.

At baseline the queue accepted the exact revision by 75 ms. The
worker checked current authority and revision by 150, bound the
source by 200, resolved routes by 300 and reached admission by 350.
Its named call entered Server in (350,400]. The fixture entered in
(150,200] and journaled first. That receiver's single scan took
(200,250] and the batch (50,75]. The activation found AlreadyJournaled
and ran no additional native scan. The direct Worker and broker each
scanned once. Both named calls, direct delivery and broker confirmed
in (500,750]. The independent sample found a checkpoint. Both
processes reported lag. The original Server assertion failed at
baseline with zero skips and the launcher verified cleanup.

The worker did wake. Its independent authorization, source and routing
work consumed the apparent lead over the explicit named call. The
miss did not involve a repeated scan within a receiver. It does not
support skipping required evidence or changing those protocols.
All six saved product output trees matched after restoration, as did
the Folders inputs and PD10 inventory. This trace counts only as
diagnostic evidence.

### Clean replication, 2026-12-20

The second deployment of `4906f145b6d6eac3820d478fb3140f621256e74f`
used the verified empty Redis 7.4.12 backup
`sha256:CFB6486E8A4899A95DC1CFA3973190A27B30103D00BB495FBDF0B23BA7DCAA7B`.
The same quiescence, cutover, protocol, schema and bootstrap checks
passed. The named disposition on the initial creation was accepted.
The authenticated direct Worker returned HTTP 500. The assertion at
`ReadinessAcceptanceTests.cs:200`, called from line 51, failed before
the baseline. The uninstrumented launcher reported no corresponding
Worker stage or SDK disposition. An HTTP result alone cannot identify
the failing operation. The command exited 1 with one failed test,
zero skips and zero remaining owned paths or containers.

### Activation regression checks, 2026-12-20

The [gate results](../../../../../.artifacts/13.4-activation.KeLMAi/candidate/gates.log)
cover the uninstrumented Debug assemblies. The parity oracle generator
and individual projects built with the same source properties. Running
the default xUnit commands in Verification passed 7,463 ordinary cases
with zero skips across Contracts (735), Workers (344), Server (2,204),
UI (590), AppHost (181) and core (3,409). The 33 explicit opt-ins were
unselected in the default runs. Deployment results are separate.

The first strict comparison of the separately rebuilt EventStore.Server
for Workers stopped at a PE timestamp difference. Comparing the complete
assemblies confirmed only PE timestamp, module ID and PDB identifier
differences. The candidate revision matched. EventStore.Client matched
byte for byte. The six deployment outputs used strict comparisons.

Both policy commands passed all nine required checks each after building
Contracts and using `-SkipRestoreBuild`. The focused Contracts
`Pd10ConformanceSetTests` passed all 26 cases with zero skips.
`python3 scripts/generate-pd10-v2-conformance-set.py --output "$TMPDIR/pd10final.yaml"`
reproduced the working PD10 inventory byte for byte. No refresh was
necessary.

### Bounded worker verification, 2026-12-20

The [final disposable trace](../../../../../.artifacts/13.4-activation.KeLMAi/bounded/verification.md)
at `2eef9f2871afa3a7731e251de46cb598ecd69f9b` captured the phase on
entry and followed a bounded wake number from the offered revision
through the hosted worker to named ingress. The preceding diagnostic
could not isolate the three inner catalog acquisitions. This trace
measured each call to `AcquireAsync` separately. The table shows
elapsed duration bands in milliseconds, except the last column which
is retained age. All bounds exclude the lower limit.

| Phase | Wake per gateway process | Worker lease | TryDispatchCoreAsync | ResolveCatalogEntryAsync | InvokeAsync | Activation ingress |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Initial | 1 | (25,50] | (25,50] | (25,50] | (25,50] | (350,400] |
| Baseline | 2 | (25,50] | (25,50] | (75,100] | (25,50] | (500,750] |
| After replay | 3 | (50,75] | (50,75] | (50,75] | (25,50] | (500,750] |
| Before storage | 4 | (25,50] | (75,100] | (25,50] | (50,75] | (500,750] |
| First after replacement | 1 | (25,50] | (50,75] | (25,50] | (50,75] | (750,1000] |
| Measured after replacement | 2 | (25,50] | (75,100] | (25,50] | (25,50] | (450,500] |

At baseline the broker journaled first. Its second scan started in
(350,400] and ended in (500,750], taking (300,350] ms. All four
installation starts fell in (500,750]. The broker batch returned
AlreadyCompleted and the fixture's named batch returned Completed.
These overlapping bands cannot establish a total order. Reusing an
exact preparation could move the broker's installation earlier, but
less than 150 ms remained for a final authenticated current proof,
revalidation, installation and the selected read. The scan interval
includes that mandatory final request. Its separate cost and the
recoverable savings are unknown. Both the direct Worker and fixture
completed their own single scans after 500 ms. After replay there
was no repeated scan in a single attempt. Both checkpoint samples
were late. No preparation, credential or authority was shared.

Both held publications failed and restored the durable revision.
Neither offered an early wake. The original stall, combined loss,
expiry and duplicate assertions passed. The separate Tenants loss,
storage interruption, recovery, independent liveness, replacement,
retained checkpoint and denial checks ran with the expected degraded
or unavailable outcomes. The first replacement creation confirmed
in (1000,1500] on both named requests, the direct Worker and broker.
The next fixture and direct requests entered in (150,200]. The
activation entered in (450,500]. Both named attempts, the direct
Worker and the additional broker confirmed in (500,750].

The initial direct Worker reported AlreadyCompleted, no conflict,
no recovery and HTTP 200. No HTTP 500 recurred. The specific cause
in the second clean run remains unknown. The final diagnostic missed
all four checkpoint samples. The unchanged last assertion rejected
the four degraded phases. The command exited 1 with one failed test
and zero skips. Cleanup verified zero remaining owned paths and
containers. The clean sources, restored outputs and inventory matched.

Story 13.4 remains in progress. Neither clean run established the four
required Healthy phases. The isolated candidate and diagnostics are
retained only under ignored `.artifacts`. No shared EventStore source,
pin, grant, acceptance threshold or Folders runtime change was made
in this investigation. Further architectural or recovery changes
require another decision.

### Architecture decision requested after the activation trial, 2026-12-20

Story 13.4 remains in progress. Keep `ad5a47a7` as the comparison
baseline. Retain `4906f145` as an experiment only. Neither clean managed
deployment passed. The first showed late confirmation after replay.
The second stopped on an unattributed Worker HTTP 500 before the
baseline measurement. No run established consistent delivery within
500 ms. A successful diagnostic on the parent demonstrates that a pass
is possible. It gives no acceptance credit.

Winston reviewed the [correlated measurements](../../../../../.artifacts/13.4-activation.KeLMAi/bounded/worker.log)
and the isolated EventStore sources. The worker's named request arrived
after the explicit named request in every measured phase of that trace.
The following calculation asks how early it could have arrived if the
three inner catalog acquisitions had taken zero time and all other
durations had stayed fixed. Subtract the sum of the three upper duration
limits from the lower ingress limit on the same wake. Times are in ms.

| Phase | Three serial acquisitions | Earliest possible activation under that assumption | Actual explicit named ingress |
| --- | ---: | ---: | ---: |
| Baseline | (125,200] | >300 | (250,300] |
| After replay | (125,200] | >300 | (200,250] |
| Before storage fault | (150,225] | >275 | (150,200] |
| After replacement | (125,200] | >250 | (150,200] |

Even that assumption preserves the observed order. The calculation
cannot predict changes in contention. On measured replacement the
explicit named scan finished in (400,450] and its batch took (100,150].
The direct Worker took (350,400] for its independent scan alone. Each
confirmed in (500,750]. Reducing only the later activation's work leaves
both paths exposed. The traces establish no single sufficient correction.

**Proposed scope pending Jerome's approval**

1. EventStore owns a disposable comparison starting on the verified
   installer without the wake. Separate the signed first page and final
   current proof. Measure caller and receiver authority waits, gateway
   routing, actor reads and batch installation for simultaneous attempts.
   Folders owns correlation of broker, explicit Worker and named attempts
   through journal, catch-up, selected confirmation and any failure before
   HTTP translation. Keep every receiver independently authorized. Use
   only bounded metadata, including on replacement. Preserve the two
   authenticated reads and the current proof.
2. Test a change only where the comparison demonstrates time on the
   path that determines visibility. If duplicated authority work warrants
   it, restrict any experiment with `AcquireOrBorrowScopeAsync` to nested
   calls inside one live worker's ordinary named dispatch. Borrowing
   omits fresh trust and pending-generation reads. Prove refusal before
   side effects on transitions, drift, revoked authority or cancellation,
   or retain fresh acquisition. Preserve the independent worker and
   outbound transport leases, all receiver checks, revision, source,
   route and fingerprint checks, lifecycle, cleanup and remote drain.
   Leave standalone, mapped, retry, replay, rebuild and recovery paths
   unchanged. The table gives no reason to adopt borrowing on its own.
3. Keep the existing broker stalls, full managed and cold suites, four
   Healthy phases, denial, liveness, concurrency and recovery checks.
   Compare clean trials without concurrent test load. Retain validated
   commits only in disposable EventStore clones with bundles and checksums.
   No shared edits to EventStore, grant or dependency changes, publication
   or rollout. Return for a decision before any wider change.

Independent checks verified the bundle parents, patch contents and
38 recorded file checksums across the four trial directories. PD10
regeneration matched the tested digest. The ordinary suites cover all
six rows of the frozen matrix, including boundary lag, fault precedence,
missing and future evidence, listener and caller denial, bounded probes
and cancellation. Managed Healthy recovery and replacement remain open.

### Approved comparison and conditional correction, 2026-12-20

Jerome approved the three items under Architecture decision requested
after the activation trial and resumed Story 13.4. Keep it in progress.
The conditional comparison supersedes the earlier open latency tasks.
Preserve the frozen matrix, 500 ms maximum, concurrency and recovery
corrections and existing workspace edits. No Folders commit or shared
EventStore edit. No artificial warm-up or repeated disproven tuning.

- [x] Rebuild the verified three bundles through `ad5a47a7` using the
  prior isolated launcher and Debug inputs. Use `run-with-temp` for all
  disposable checkouts, builds and feeds. Compare with the retained
  `4906f145` trials. The previous diagnostic patches and repro notes
  are in the four ignored directories under .artifacts/13.4-activation.KeLMAi.
  Keep the no-wake comparison free of the wake changes. Correlate each
  scan page through both sides and distinguish elapsed work from overlap.
  Use the original managed phases, independent deployment checks, backup,
  maintenance and cleanup. Capture bounded Worker and SDK results before
  translation. Store sanitized evidence and reproducible commands.
- [ ] Use those measurements to test only a safe correction on the
  demonstrated critical path within the approved scope above. Preserve
  fresh independent admission and complete durable verification. Keep
  every test and refusal. Verify focused correctness and concurrency
  regressions before deploying any candidate. Keep diagnostic revisions
  separate. Require validated Conventional Commits in disposable
  EventStore clones only, retaining the patch, bundle and checksums.
- [x] Run uninstrumented managed and cold verification in isolation,
  preserve all four deadlines and zero skips, and check affected gates
  and PD10. Report failures, unknowns and restrictions before any broader
  change. Record concise conclusions here and details in local evidence.

### Installer comparison results, 2026-12-20

Story 13.4 remains in progress. The clean `ad5a47a7` deployment passed
baseline, after replay and before storage. On replacement the retained
checkpoint survived and foreign access was denied. The new event was
read within budget, but the new checkpoint was absent at the sample
after 500 ms. Both hosts reported lag. Server and signed-in UI were
Degraded. The managed test failed with zero skips. Both stalls, expiry,
duplicate, Tenants, independent liveness and storage recovery checks
ran unchanged. The clean cold test passed with zero skips. Its first
outer shell failed after successful cleanup when the launcher was edited
while running. The complete cold command passed with the frozen launcher.

The [local comparison](../../../../../.artifacts/13.4-split.pW2Dymsa/verification.md)
retains the launcher, enrollment and backup evidence, redacted results,
checksums and validated diagnostic `5c8fbe0c` directly on the three
installer bundles. No wake was present. Three diagnostics paired all
36 observed pages through caller, gateway and actor. At each baseline
the explicit named request journaled by 250 ms, ahead of the earlier
broker's journal. All three deliveries independently scanned once.
The winning scans took (100,150], (150,200] and (100,150] ms. Each
named local wait took at most 1 ms and each current read at most 5 ms.
Credential issuance, actor ingress and lease release were distinct.
Gateway work overlapped caller transport. These intervals do not
establish recoverable savings.

Each diagnostic sampled a valid checkpoint. The first two failed on
Server lag. In the first the named batch completed by 500 ms but
catch-up returned later. In the second the combined compaction, receipt
and physical verification interval crossed 500 ms. The third confirmed
on Server by 500 ms, while both Worker paths finished catch-up and
confirmed later. A single additional diagnostic enabled timing output
only after restart. The unchanged Worker reason-count assertion stopped
it at baseline before any timing output. The replacement split is
unknown. No diagnostic qualifies acceptance.

The earlier `4906f145` trace showed a later activation and two broker
scans at baseline. Neither pattern recurred on the winning path here.
There is no demonstrated safe correction within the approved scope.
Retain fresh admission, the signed range and final proof, ordered
participant and receipt checks and selected-generation verification.
No behavior candidate, authority reuse, shared EventStore change,
grant or dependency change was made. Wider work needs a decision.

On the restored installer both gates verified nine required checks
each. PD10 regeneration matched and all 26 tests passed. The 332
focused Folders and 107 EventStore cases passed with no skips,
including the 500/501 ms boundary, authority, concurrency, restart
and cancellation. Ordinary AppHost reported 201 total and 20 explicit
cases not run by default, with no failures or skips. The earlier
838-case installer exercise remains separate evidence. All owned
containers and temporary enrollment paths were removed.

### Decision requested on racing the first preparation, 2026-12-20

Winston reviewed the [split comparison](../../../../../.artifacts/13.4-split.pW2Dymsa/verification.md)
and the [clean result](../../../../../.artifacts/13.4-split.pW2Dymsa/managed.log).
Keep `ad5a47a7` as the control. The evidence does not justify the
activation experiment, borrowing catalog authority or eliminating a scan.
The clean replacement miss remains unattributed.

In the three measured baselines the broker Worker finished its own
preflight and received `AlreadyJournaled` by 300, 350 and 300 ms.
The named scan finished after 350, 400 and 350 ms respectively. The
Worker therefore had more than 50 ms in each case before the named
scan finished. The [writer](../../../../../src/Hexalith.Folders/Projections/OperationalStatus/OperationalStatusProjectionWriter.cs#L107)
checks for peer visibility before normal catch-up. The journal result
alone proves neither a usable preparation nor eligibility to install it.
Another authenticated current proof and revalidation could consume the
entire lead. No saving is established.

**Pending Jerome's decision**. This changes which receiver can prepare
an existing journal entry while another receiver is folding. The earlier
approval for a repeated scan within one delivery does not cover this race.

1. In disposable copies, block the named fold after its scan starts.
   Prove the existing order and check for a nonempty, fully validated
   Worker plan. Limit the experiment to an ordinary, exact, sole,
   payload-ready inline journal head with no preparation, chunks,
   parking, rebuild, handoff, failure or recovery in progress.
2. EventStore owns eligibility and the existing compare-and-swap on
   the unchanged epoch and journal entry. Folders may offer only that
   authorized Worker's own preparation. Require the complete original
   prefix, a fresh authenticated current proof at handoff, exact
   incarnation, generation, canonical delivery, predecessor, receipts,
   views, expiry and cancellation checks. Never transfer authority or
   proof between receivers. Discard changed or losing work. Preserve
   ordinary refusal, retry, installation, compaction, receipt, restart
   and selected-generation verification. Keep peer waits unchanged
   outside that exact case.
3. Demonstrate a verified checkpoint while the named fold remains
   blocked, then independent completion by all receivers. Test changed
   source and generation, competing preparation, denial, tampering,
   cancellation, interruption, successor retention and restart. Require
   a net timing gain after revalidation, unchanged managed and cold
   suites with zero skips, all four Healthy phases and every fault
   assertion. Stop on any unresolved failure. Retain only validated
   disposable EventStore commits and local patches. No shared code,
   grant, pin, test threshold or rollout changes.

The comparison used Folders `6ab01527` plus the recorded working inputs.
During verification the shared branch advanced to `a4697256` through a
CI/CD update. All eight recorded working input hashes still match.
The product and test sources were unchanged by that update. Independent
checks reproduced the three duration reports and all 36 page pairings,
verified 31 artifact checksums and matched the generated PD10 inventory.

### Approved first preparation experiment, 2026-12-24

Jerome approved the three items in Decision requested on racing the
first preparation and resumed Story 13.4. This experiment supersedes
the earlier open latency tasks. Keep the story in progress. Preserve
all staged changes and the frozen matrix. Edit this plan only in the
working tree. Keep all experiment source, tests and builds in disposable
copies under `run-with-temp`. Retain patches and bounded evidence under
ignored `.artifacts`. No shared product edits, Folders commit, dependency
or grant changes, publication, push or rollout.

- [ ] Rebuild the exact `ad5a47a729a496f6ec9b1aea83a09e8c6d932795`
  control from the installer bundles. Use the
  [verified launcher](../../../../../.artifacts/13.4-split.pW2Dymsa/run.sh)
  and adjacent reproduction notes, including the separately built
  Memories output. Verify the input hashes against the working files.
  Prove the existing order with a deterministic delayed named fold and
  verify the Worker's actual plan and journal eligibility.
- [x] Implement and test only the approved race in isolated EventStore
  and Folders copies. Preserve every condition in the decision above,
  the two independent signed reads, and a fresh authenticated handoff
  check. Prove the verified checkpoint and each receiver's own completion.
  Exercise adverse interleavings before deployment. No timer changes,
  warm-up, borrowed authority or repeated tuning. Keep the original
  fallback. Retain the validated disposable EventStore Conventional
  Commit, incremental bundle, Folders patch, tests and checksums.
- [ ] Measure net time including revalidation against the control under
  comparable conditions. Run the unchanged clean managed and cold suites
  with no concurrent test load, all original deadlines and assertions.
  Run affected regression checks, gates and PD10. Report limitations and
  stop before expanding scope on unresolved misses. Record concise
  results here and keep detailed reproduction evidence with the patches.

### First preparation results, 2026-12-24

The [isolated comparison](../../../../../.artifacts/13.4-preparation.RCZvRTWw/verification.md)
verified all eight inputs and rebuilt the control SDK and core tests on
`ad5a47a7`. The held named fold exposed an eligible sole inline head and
five distinct Worker writes at `AlreadyJournaled`. The control waited
and scanned again. Disposable EventStore `39cb99f0` and the
[Folders patch](../../../../../.artifacts/13.4-preparation.RCZvRTWw/folders.patch)
let that Worker recheck its own complete scan with a fresh current proof
and attempt one conditional preparation. The selected checkpoint was
valid before the named fold resumed. Independent completion, same-writer
interleaving, denial, competing work, interruption and restart passed.

In four [paired observations](../../../../../.artifacts/13.4-preparation.RCZvRTWw/paired.log)
from release at the first Worker range read through selected verification,
the control took (350,400] ms and the candidate took (100,150] or
(150,200] ms including revalidation. A separate candidate observation
reached (350,400] ms. These in-process results with a deliberately held
peer establish no deployed gain.

The [current checks](../../../../../.artifacts/13.4-preparation.RCZvRTWw/checks.log)
passed 197 SDK, 3,412 ordinary core, 344 Workers and 590 UI cases with
zero skips. Two explicit Forgejo tests were unselected. The regenerated
PD10 inventory reproduced exactly. Gateway, Server and Workers client
assemblies matched. SDK whitespace verification reported brace formatting
differences and the Folders test analyzer had incomplete FrontComposer
references. The standard restore failed the FrontComposer catalog guard.

The verified launcher's full control and candidate AppHost builds,
Contracts and Server test builds and both policy scripts stopped on
`NU1903` for YamlDotNet 18.1.1 or 18.1.0, advisory `GHSA-r5w3-c3gf-w53h`.
The managed and cold suites, four Healthy phases, fault matrix, affected
blocked suites and PD10 assertions remain unrun. No audit, dependency,
grant or shared runtime change was made. Story 13.4 remains in progress.

Independent verification matched all 13 checksums and the EventStore
patch to the bundle's exact parent-to-child diff. All three Folders
patches passed `git apply --check` against `13ec655a`. Regenerating
both original and candidate PD10 inventories reproduced the respective
files byte for byte. The candidate leaves AppHost acceptance unchanged.
Worker tests cover the 500 and 501 ms boundary, Tenants and sidecar
faults, expiry, concurrent delivery and cancellation. The missing Server,
Contracts and deployed checks leave the full matrix open.

### Decision requested on the two disposable builds, 2026-12-24

Keep the first-event preparation experiment isolated. The delayed peer
test exposes a repeated scan that was absent from the three earlier
managed baselines. Its measured gain cannot be subtracted from those
deliveries. No result explains the clean replacement miss yet.

**Pending Jerome's decision.** Allow only YamlDotNet `18.1.2` in the
disposable dependency graphs for both the control and candidate, including
the affected Folders, Tenants, Memories and EventStore projects. The
package is available locally. Its audit and compatibility are unverified.
Use identical resolution on both sides. Retain normal NuGet audit,
warnings as errors and every existing assertion. Leave shared catalogs,
gitlinks, grants, product sources and CI unchanged.

If approved, resume `$bmad-build 13.4` using the
[retained inputs and commands](../../../../../.artifacts/13.4-preparation.RCZvRTWw/verification.md).
Check resolved versions, audit, builds and matching binaries before
deployment. Recheck affected suites, both policy gates and PD10. Run
the unchanged managed and cold suites sequentially on clean disposable
hosts. Record all four Healthy phases and fault outcomes individually,
including the first and measured deliveries after replacement. Keep
500 ms, independent authorization, full durable verification and restart
behavior unchanged. Stop on unresolved failures. No rollout or shared
repository change is authorized by this proposal.

### Approved disposable build comparison, 2026-12-24

Jerome approved Decision requested on the two disposable builds and
resumed Story 13.4. The only new authorization is YamlDotNet `18.1.2`
in both disposable graphs as described above. Keep the story in progress
and preserve the frozen matrix, current shared inputs and index. No other
dependency, grant, source, threshold or deployment policy change. Append
results only to this working plan. Keep all copies and builds inside
`run-with-temp` and bounded evidence under ignored `.artifacts`.

- [x] Rebuild the recorded control `ad5a47a7` and candidate `39cb99f0`
  with its retained Folders patch. Use the verified launcher and original
  inputs, independent Memories build and matching gateway and caller
  binaries. Check both dependency graphs and audits. Keep the isolated
  EventStore worktrees clean, including for the disposable writer.
- [x] On the candidate recheck affected tests, policy gates and PD10.
  Run the unchanged managed and cold acceptance classes sequentially on
  clean disposable deployments for both builds. A control timing miss
  is comparison evidence. Keep independent checks separate. No extra
  deliveries, tuning, retries for a pass or instrumentation. Preserve
  existing enrollment, backup, maintenance, recovery and cleanup.
- [x] Document each outcome including unobserved phases, commands and
  reproduction inputs. Stop before wider work on any unresolved failure.
- [ ] Establish all four Healthy managed phases and the full managed
  fault matrix within the unchanged 500 ms requirement. The completed
  comparison below failed acceptance.

### Disposable build comparison results, 2026-12-24

Story 13.4 remains in progress. The [commands and evidence](../../../../../.artifacts/13.4-yaml.z0jwsbTG/verification.md)
record both clean builds, the original inputs, separate Memories output
and four sequential deployments. Control `ad5a47a7` and candidate
`39cb99f0` with the retained Folders patch resolved identical packages
across 40 projects. All seven YamlDotNet consumers used `18.1.2`.
Normal audit and warnings as errors stayed enabled. Both project builds
passed with the existing Tenants CS0618 warning. The common gateway and
caller binaries matched within each build and carried the expected
revision. Stock Aspire startup and solution restore still hit the
FrontComposer guard for EventStore 7.2.0.

Both managed cases verified empty Redis backups, maintenance, administrator
cutover, schema 1 and protocol 2 readback, healthy EventStore, bootstrap
and initial denials. Each failed once with no skips. Every measured
fresh event was read within 500 ms. Both receivers reported lag on
each measured delivery.

| Managed phase | Control | Candidate |
| --- | --- | --- |
| Baseline | Checkpoint present, Server Healthy assertion failed before UI | Checkpoint absent, Server and UI Degraded |
| After replay | Unobserved | Checkpoint absent, Server and UI Degraded |
| Before storage interruption | Unobserved | Checkpoint present, Server Healthy assertion failed before UI |
| First creation after replacement | Unobserved | Unobserved |
| Measured after replacement | Unobserved | Unobserved |

The candidate verified both broker holds, combined Tenants loss and lag,
expiry and duplicate replay without renewal. Both Tenants recoveries
left lag. Isolated loss from Healthy, managed storage recovery and
replacement remain open. Both cold cases passed with zero skips,
including independent liveness, storage and Tenants recovery, caller
and foreign-tenant denial, and UI contact loss and recovery during
replacement. All four launchers verified cleanup. Background host load
varied. No measured gain or cause of the timing failures is established.

The [candidate checks](../../../../../.artifacts/13.4-yaml.z0jwsbTG/checks.log)
passed 197 focused SDK cases and 26 PD10 cases. Regeneration matched
byte for byte. Both policy gates verified nine checks each. The ordinary
Folders assemblies passed 7,465 cases with one failure and 33 explicit
cases unselected. The Server test
`RequestCancellationReachesDecoratedPerItemInspection` timed out at
line 1591 waiting for cancellation of file inspection. Its cause is
unresolved. No retries, extra deliveries, shared product changes or
rollout followed.

### Winston's assessment and proposed measurement, 2026-12-24

Independent review verified all 37 retained checksums, both acceptance
source hashes, the matching package graphs, the assembly revisions,
the four outcomes and cleanup. The results do not establish consistent
500 ms delivery. Keep `ad5a47a7` as control and `39cb99f0` isolated.
No further change to dispatch or verification is justified yet.

Winston found that [earlier managed traces](../../../../../.artifacts/13.4-split.pW2Dymsa/verification.md)
started the winning batch with 50 to under 100 ms remaining. Different
runs crossed the deadline during post-commit work, on return from
catch-up or only on Workers. Each receiver scanned once in those
baselines. The held-peer test exposed a second scan under a different
ordering. The new clean runs show neither eligibility nor which
receiver prepared the batch. A checkpoint present at the single
post-deadline read does not date either host's verified observation.
Each [readiness calculation](../../../../../src/shared/Readiness/LiveReadinessSnapshotSource.cs#L42)
can report a late completion or aged pending work. The
[retained lag](../../../../../src/Hexalith.Folders/Observability/ReadinessObservations.cs#L37)
can include another stream. The cause of the earlier replacement miss
remains unknown.

**Pending Jerome's decision.** Authorize one diagnostic managed run on
each retained build in disposable copies with the same audited YamlDotNet
`18.1.2` selection, enrollment and launcher. Restrict changes to bounded
metadata-only instrumentation and validated disposable EventStore
commits, with local Folders patches. Retain checksums and redacted
results only.

1. EventStore records eligibility, fresh proof duration, which receiver
   won the conditional preparation and any fallback. Separate batch
   commit, compaction, final receipt, physical verification and epoch
   catch-up return. Keep the existing persistence and dispatch marks.
2. Folders correlates the broker, direct Worker and named attempts by
   anonymous phase and role with the independent sample and each host's
   verified selected read. Distinguish pending work from retained
   completion lag and the current delivery from older work in memory.
   Export only bounded categories and time bands.
3. Keep all original calls, independent authorization, ordered writes,
   concurrency, recovery, cancellation, assertions and 500 ms unchanged.
   Stop each run at its first failing assertion. Report unreached phases.
   No retry, warm-up, acceptance credit, behavior change, shared product
   edit or publication. Return the evidence for a decision before any
   correction. Keep the independent Server timeout outside this scope.

### Approved diagnostic comparison, 2026-12-24

Jerome approved the three items in Winston's assessment and proposed
measurement above and resumed Story 13.4. Only that diagnostic comparison
is in scope. Keep the story in progress and the approval matrix frozen.
Preserve shared sources, gitlinks, staging and earlier evidence. Append
results only to this working plan. Use `run-with-temp` for all disposable
workspaces and builds. Retain the validated diagnostic bundles, local
patches, commands, bounded evidence and checksums in ignored `.artifacts`.

- [x] Rebuild from the [audited launch inputs](../../../../../.artifacts/13.4-yaml.z0jwsbTG/verification.md)
  with identical disposable YamlDotNet 18.1.2 selection. Validate one
  diagnostic EventStore Conventional Commit directly on each retained
  revision and its corresponding Folders instrumentation. Use the prior
  [timing evidence](../../../../../.artifacts/13.4-split.pW2Dymsa/verification.md)
  for existing markers. Verify clean writer revisions, metadata, audited
  dependencies, binary matches, input digests and unchanged assertions.
- [x] Run the unchanged managed scenario once per diagnostic, serially
  on fresh isolated deployments with the same enrollment, backup,
  maintenance and cleanup. No cold rerun, additional deployment,
  behavior change, release or unrelated repair. Verify the measurements
  and distinguish overlapping spans, missing observations and known
  outcomes from hypotheses. Report each stage in the approved comparison,
  any unobserved phases and limitations before proposing any correction.

### Diagnostic comparison results, 2026-12-24

The [stage measurements and limitations](../../../../../.artifacts/13.4-diagnostic.ziuzhmKO/verification.md),
[reproduction commands](../../../../../.artifacts/13.4-diagnostic.ziuzhmKO/reproduction.md),
validated bundles, local patches and [checksums](../../../../../.artifacts/13.4-diagnostic.ziuzhmKO/SHA256SUMS)
are retained in ignored evidence. The shared checkout advanced independently
from `df147a4a` to `4d26098b`. Both disposable builds kept Folders
`13ec655a` and the audited YamlDotNet 18.1.2 inputs. Each clean EventStore
revision had one validated diagnostic child, `ec4fbaac` on control
`ad5a47a7` and `693db14d` on candidate `39cb99f0`. Input digests,
fixture calls and assertions, assembly revisions, matching caller and
gateway binaries, 40 restored package graphs and eight deployed dependency
manifests verified. The stock FrontComposer guard still blocked the
solution preflight. Both isolated project builds passed.

Each managed scenario ran once, serially, with independent enrollment,
empty backup, maintenance hold, administrator cutover and verified
readback. Both reached all eight creation phases. The short hold,
combined Tenants loss, expiry, duplicate, isolated Tenants loss,
storage fault, recovery and host replacement checks passed. All eight
independent samples were present and valid. The samples began after
500 ms and cannot date either host's verification.

| Measured creation | Control | Candidate |
| --- | --- | --- |
| Baseline | Named prepared, Server and UI Healthy | Broker offer won, Server and UI Healthy |
| After replay | Named prepared, Server and UI Healthy | Both offers failed the epoch check, named prepared, Server and UI Healthy |
| Before storage | Broker scanned twice and prepared, named committed, direct wrote the receipt, Server and UI Healthy | Broker offer won, Server and UI Healthy |
| After replacement | Named prepared, Server and UI Healthy | Named prepared, both hosts lagged, Server assertion failed before UI |

Twelve candidate offers entered the SDK. Five stopped at the head
guard. Seven fresh proofs were current. Three then failed the epoch
check, one lost the conditional save and three won, including direct
during the short hold. One further peer fallback occurred before SDK
entry. The proof spans overlapped independent work.

On measured replacement the candidate direct Worker obtained fresh
proof in (50,75] ms and fell back at the epoch check. Named won
preparation by 450 ms and committed in (450,500] ms. Both paths
crossed 500 ms during row compaction. Final receipt, physical
verification, epoch return and both verified selected reads followed
in (500,750] ms. Both snapshots showed retained lag for the current
delivery with no pending work. Control's later broker confirmation
used an earlier in-budget peer observation.

Control exited 0. Candidate exited 1 at the [Server status assertion](../../../../../tests/Hexalith.Folders.AppHost.Tests/ReadinessAcceptanceTests.cs#L360).
The final candidate UI verdict and end-of-test deadline assertion
were unreached. Each run had one test, zero errors and zero skips.
All 97 page pairs and 107 host lag decisions reconciled. Both cleanups
reported zero remaining owned paths and containers and no AppHost
remained. No retry, cold run, extra deployment or correction followed.
One instrumented pair cannot establish a net gain or explain earlier
misses. Story 13.4 remains in progress pending a decision, with no
acceptance credit or approval change.

### Replacement timing and interpretation, 2026-12-24

The [control](../../../../../.artifacts/13.4-diagnostic.ziuzhmKO/control-timings.log)
and [candidate](../../../../../.artifacts/13.4-diagnostic.ziuzhmKO/candidate-timings.log)
record two distinct deliveries after replacement. Times below are age
in ms from the original event stamp, which precedes durable save. Lower
bounds are exclusive. Intervals describe observations, not differences
between builds.

| Milestone on the measured delivery | Control | Candidate |
| --- | ---: | ---: |
| Durable save | (25,50] | (10,25] |
| Publication complete | (25,50] | (25,50] |
| Actor returned | (50,75] | (50,75] |
| Caller acknowledgement | (100,150] | (100,150] |
| Retained event read and explicit dispatch | (150,200] | (150,200] |
| Named ingress | (150,200] | (150,200] |
| Named journal complete and scan started | (150,200] | (200,250] |
| Named scan complete and batch started | (350,400] | (400,450] |
| Conditional batch commit | (400,450] | (450,500] |
| Rows compacted | (400,450] | (500,750] |
| Named and direct Worker confirmed | (450,500] | (500,750] |

On each build the named receiver spent (5,10] ms journaling and
(150,200] ms scanning. Direct scanned once independently in (150,200] ms.
The [candidate durations](../../../../../.artifacts/13.4-diagnostic.ziuzhmKO/candidate-spans.log)
put named catch-up at (250,431] ms, including the scan, (27,60] ms
from batch start through commit and (40,107] ms from commit to epoch
return. Row compaction took (25,50] ms on both named paths. On the
candidate the final receipt took (1,6] ms, physical verification
(10,25] ms and the subsequent selected read (1,5] ms. Integrity checks
through confirmation took at most 3 ms after that read. Do not add
nested intervals or concurrent receivers. The crossing identifies
where time ran out. It does not isolate a compaction defect or the cost
of the failed offer. The earlier double scan occurred in a passing phase.

On the **first** delivery after replacement, the explicit dispatch
occurred in (300,350] ms on control and (350,400] ms on candidate.
The named scan started in (450,500] and (500,750] ms respectively and
took (200,250] ms on each. Both had already exceeded 500 ms before
batch installation. These deliveries had no scheduled deadline sample.
Keep them separate from the measured case. A change confined to
compaction could not have brought either first delivery within budget.

### Winston's recommendation and requested authorization, 2026-12-24

The current dispatch path can meet 500 ms on individual deliveries.
It has failed often enough in clean managed runs that we cannot rely
on it consistently. Keep `ad5a47a729a496f6ec9b1aea83a09e8c6d932795`
as control. Set aside the `39cb99f0` preparation race. Its two timed
wins do not establish an end-to-end gain. Preserve both sets of evidence.

The [phase 8 candidate trace](../../../../../.artifacts/13.4-diagnostic.ziuzhmKO/candidate-timings.log)
also bounds the work **after** row compaction. On each of the named
and direct paths, the lower bounds between adjacent marks include
1 ms for the receipt, 10 for physical verification, 1 each for the
epoch checkpoint, epoch receipt, dequeue decision and epoch return,
and 1 for the selected read. Each path took **over 16 ms** from row
completion to confirmation. Both finished rows after 500 ms. Holding
the remaining work fixed, saving 16 ms upstream would still have missed
this delivery. This is a feasibility check for this trace only. The
exact shortfall, available savings and cause of prior misses are unknown.

**Pending Jerome's approval**, resume `$bmad-build 13.4` for one
bounded experiment in disposable copies. No product change has been
approved. Winston recommends the following order.

1. **EventStore** starts on the verified control. Check ordinary
   single-part copy-on-write catch-up on the resumable store. The
   [component probe](../../../../../.artifacts/13.4-latency.5cJRLpZ8/counts.log)
   observed five logical writes and ten installs. Confirm the eligible
   pairs on the real sidecar. In `ReadModelBatchProtocol.InstallAsync`
   measure the marker read after a successful physical row write and
   the raw read of its next nonexpiring pointer. For unchanged durations,
   an ideal overlap can save at most the shorter of each pair. Sum
   those upper bounds within one installation. Stop before changing
   behavior if eligibility or a material saving beyond 16 ms cannot
   be supported. This does not change the earlier pointer and anchor
   reads used to construct the batch.
2. **EventStore** may then prototype overlapping just those two reads,
   one pair at a time. Derive eligibility from the coordinator's own
   ordered operations. Consume only physical absence with empty bytes
   and empty ETag. Preserve the logical write policy, null predecessor
   and physical create-only conditional write. Require the unchanged
   live preparation after the row write and a fresh marker check for
   the pointer after its read. Preserve source expiry, cancellation,
   every owner and generation check and the original write order.
   Drain both reads on every exit. Discard existing or ambiguous results
   and retain serial handling, including conflicts, retirement, recovery
   and failure. Never use an earlier nonempty ETag for a write. Keep
   compaction, receipt-last, physical verification, checkpoint, epoch
   receipt, dequeue and independent selected reads unchanged.
3. **EventStore** must prove safe refusal and recovery under competing
   creates, lost writes, delayed installers, erasure and recreation,
   successor writes, expiry, cancellation, interruption and restart.
   Prove empty-ETag create-only behavior on the actual Dapr store.
   Require a measurable saving through verified epoch return against
   the matched control. Stop on uncertainty or insufficient benefit.
   **Folders** then verifies matching clean gateway and caller builds,
   unchanged independent authorization and both native proofs, policy
   gates, PD10 and the full managed and cold suites with zero skips.
   Keep all four Healthy phases, both broker stalls, expiry and replay,
   separate and combined faults, recovery, replacement, liveness and
   denials. Retain the original first deliveries and every 500 ms check.

Use the audited disposable inputs including YamlDotNet `18.1.2`, the
same isolated enrollment, backup, maintenance and cleanup. Retain only
validated disposable EventStore commits, local patches and bounded
evidence. No Folders runtime change, shared repository or dependency
update, grant change, warm-up, retry for a pass, publication or rollout.
Return on an unresolved failure. The separate Server cancellation
timeout remains outside this latency decision. Story 13.4 stays in
progress.

### Approved installation experiment, 2026-12-24

Jerome approved the three steps in Winston's recommendation immediately
above and resumed Story 13.4. This is the entire new scope. Preserve
the working tree, index, history and frozen criteria. Use only disposable
copies under `run-with-temp` and retain redacted evidence in ignored
`.artifacts`. No shared source changes or remote operations. Update this
plan with the results. Keep the story in progress.

- [x] Measure the serial installation pairs on the verified control
  using the [real sidecar component procedure](../../../../../.artifacts/13.4-latency.5cJRLpZ8/separate-reproduction.txt)
  and [audited diagnostic inputs](../../../../../.artifacts/13.4-diagnostic.ziuzhmKO/reproduction.md).
  Pin Folders `13ec655a8254796ef743c6b8eab78da02cf3d11c` and the
  original references. Retain all observations including first use
  and replacement. Distinguish winning, partial and peer installs.
  Preserve every check and the original order. Report per-installation
  upper bounds and limitations with reproducible commands, patches
  and checksums. No additional managed timing deployment.
- [ ] Only if the first step supports a material gain beyond the
  observed 16 ms floor, prototype and test the narrowly scoped overlap
  above in disposable EventStore. Stop on insufficient evidence, risk
  or failure. No other optimization or change to the protocol.
- [ ] Only after a verified safe gain, run the unchanged Folders checks
  and deployments above. Keep the exact 500 ms requirement. Report any
  steps not reached without awarding acceptance credit.

### Approved failure diagnostic, 2026-12-25

The [first component probe](../../../../../.artifacts/13.4-installation.yAt2apVA/observations.log)
failed on the initial creation. Its collector printed only a generic
exception and discarded peer output. Keep that failure. Jerome approved
one diagnostic on a quieter host to recover measurements with bounded
failure-stage labels and retained timings. Preserve each process's
observations on failure. Keep the same EventStore diagnostic, component
scenario, original assertions, process replacement and cleanup. Stop at
the first failed check. Retain the command and evidence separately.
No retry for a pass, product change, acceptance run or deployment.
Return the findings before changing any product behavior.

The [first run report](../../../../../.artifacts/13.4-installation.yAt2apVA/verification.md)
records the validated EventStore diagnostic
`ad13168faaf6dc079cbb218115d3472314be8f7d` directly on the control.
The isolated Debug build and dependency audits passed. The stock
FrontComposer qualification guard persisted. The component launcher
exited 1 before the first digest comparison. The four possible probe
checks cover journaling, the readiness observation, checkpoint integrity
and batch completion. No retained record identifies which check failed.
The one-minute load was 82 on 28 CPUs and all twelve samples had less
than 10% idle time. Cause remains unknown. The collector retained no
installation timings and the analyzer refused the incomplete input.
All 22 evidence checksums verified. The sidecar and store were removed.

### Installation decision, 2026-12-25

**Stop before prototyping the overlap.** The most it could save
in any measured installation was **6.2 ms** with unchanged read
durations, perfect overlap and zero overhead. The earlier failed
managed delivery needed **more than 16 ms** with the rest of the
path held fixed. This component experiment provides no evidence of
enough benefit to justify changing the installer.

The [single diagnostic](../../../../../.artifacts/13.4-installation-diagnostic.kvMrZsrQ/observations.log)
ran after two consecutive five-second samples with 30–40% idle CPU.
Load was 35 on 28 CPUs at launch. All product binaries matched the
first probe. The collector retained each role before evaluating the
original checks. All 18 observations verified and all three selected
checkpoint digests agreed on each of six creations. The first failure
did not recur. Its cause remains unknown.

| Coordinator installation | First creation | Second creation | Third creation |
| --- | ---: | ---: | ---: |
| Initial processes | ≤4.6 ms | ≤3.9 ms | ≤6.2 ms |
| Replacement processes | ≤5.7 ms | ≤6.1 ms | ≤6.0 ms |

These [upper bounds](../../../../../.artifacts/13.4-installation-diagnostic.kvMrZsrQ/bounds.log)
sum the shorter duration of each eligible read pair, rounded up to
tenths of a millisecond, within one installation. The coordinator won
all six batch commits. Five installers wrote all ten participants.
Two split the second creation. The Worker that wrote one physical
row found the next pointer already present, excluding that pair.
Across the six creations, 29 of 30 pairs qualified. The 60 successful
participant writes and seven lost conditional writes reconciled.
Adding overlapping receivers would overstate the opportunity.

The [procedure](../../../../../.artifacts/13.4-installation-diagnostic.kvMrZsrQ/reproduction.md)
used real Dapr and Redis with a fixture supplying native events.
It measures the serial component and cannot establish deployed savings
or the cause of the earlier managed miss. No runtime change, safety
trial, managed or cold deployment, policy gate or PD10 rerun followed.
Keep the verified control and all acceptance checks. Story 13.4 remains
in progress with the 500 ms requirement unresolved.

Independent checks reproduced the [pair calculations](../../../../../.artifacts/13.4-installation-diagnostic.kvMrZsrQ/pairs.log)
and verified all 41 checksums across both probes. The sidecar, Redis
container and private workspace were removed.

### Possible next design review, pending approval

Winston recommends closing this experiment. The [measured replacement](../../../../../.artifacts/13.4-diagnostic.ziuzhmKO/candidate-durations.log#L97)
spent (25,50] ms releasing the named receiver's first outbound scan
lease and (5,10] ms on the direct Worker. These are elapsed times.
Recoverable savings are unknown. EventStore currently awaits release
in `RouteCatalogInvocationHandler` before the gateway client decodes
the range. The scanner then validates and folds it before requesting
the independent final proof.

Jerome could authorize a read-only EventStore design review of whether
the first release can safely overlap that separately authorized final
request after range validation. Require fresh admission, the entire
prefix, final proof, revocation and generation checks, bounded cleanup
and remote drain on every exit. Folders owns both hosts' independent
visibility checks and the unchanged managed acceptance gate. Reject the
idea if release must precede new admission, if any safeguard changes
or if the evidence cannot support sufficient end-to-end benefit for
both hosts. No implementation or further launch is authorized.

### Approved read-only design review, 2026-12-25

Jerome approved the [proposed design review](#possible-next-design-review-pending-approval)
above. Review only the first outbound scan lease release and the
independently authorized final proof request. Check the ordering and
safety requirements against the verified EventStore control and the
retained measurements for both hosts. Apply the stated rejection criteria
and append the findings here. Use only local evidence and source, with
`run-with-temp` for any disposable copies. Preserve all earlier work.
No other edits, remote operations, implementation, builds, service or
test launches, or deployment. The 500 ms gate remains open and Story
13.4 stays in progress.

### Outbound scan lease review, 2026-12-25

**Reject the overlap.** The [verified EventStore control](../../../../../.artifacts/13.4-installer.xZf2dc/installer.bundle)
requires successful disposal of the first lease before this scan can
proceed. The measured work before the next admission cannot cover the
delay on both hosts. Source lines below refer to that control,
`ad5a47a729a496f6ec9b1aea83a09e8c6d932795`.

**Ordering.** `RouteCatalogInvocationHandler.cs:266–289` awaits disposal
in `finally` before returning the range response. A release failure
stops the scan before `EventStoreGatewayClient.cs:297–315` buffers,
decodes and validates the page. `NativeSourceScanner.cs:56–123` checks
retention and incarnation, folds the contiguous prefix, then requests
the independent empty current page. It retries on head change and
requires the matching proof and full prefix digest before completion.
Dispatching early could send a request even when release fails.

**Admission and cleanup.** Overlapping dispatches can share a live
generation fence. Each page still needs peer binding, workload
authorization and its own signed proof. Fresh admission must refuse
revoked trust, a pending generation, a changed epoch or an invalid
fence. The last unambiguous reference removes the durable fence.
That release and the next acquisition use the same local gate
(`RouteCatalogAuthority.cs:293–296,519–567,830–868`). The exception for
a callback already holding the gate does not apply here. Keeping a
reference open through the next admission changes that ordering.

Release retries write conflicts without a deadline. The scan bounds
the caller's wait and holds a provider slot through actual completion.
Detached disposal would lose that accounting and failure propagation.
Cancellation before enrollment starts no call. Every exit must track
enrolled work until it drains and retain ambiguous fences for reconciliation
(`AuthoritativeStreamReadDeadline.cs:55–118`,
`RouteCatalogDispatchLease.cs:125–219`).

**Measured replacement.** I verified the local bundle chain and both
diagnostic parents, checked the [diagnostic checksums](../../../../../.artifacts/13.4-diagnostic.ziuzhmKO/SHA256SUMS)
and compared [phase 8](../../../../../.artifacts/13.4-diagnostic.ziuzhmKO/reproduction.md#L84)
caller records. Times are milliseconds.

| Diagnostic | Named Server release | Direct Worker release | Both confirmed |
| --- | ---: | ---: | --- |
| [Control](../../../../../.artifacts/13.4-diagnostic.ziuzhmKO/control-timings.log#L156) | (10,25] | (5,10] | By 500 |
| [Preparation candidate](../../../../../.artifacts/13.4-diagnostic.ziuzhmKO/candidate-timings.log#L164) | (25,50] | (5,10] | After 500 |

The table measures first-page disposal. For the candidate's final
request, the elapsed bands from `caller` through signing, assertion,
headers and admission entry to the first `local-start` total at most
**14 ms** on each host (1 + 10 + 1 + 1 + 1). Even allowing preparation
after range validation to overlap disposal, the shorter interval caps
that overlap at **14 ms on Server and 10 ms on Workers** if release
stays first at the gate and durations stay fixed.

[Server](../../../../../.artifacts/13.4-diagnostic.ziuzhmKO/candidate-timings.log#L177)
and [Workers](../../../../../.artifacts/13.4-diagnostic.ziuzhmKO/candidate-timings.log#L169)
each finished rows after 500 ms and took over 16 ms more to confirm.
The broker made no scan in this phase. The candidate's third Worker
request was a separate handoff proof. These concurrent paths cannot
be added. Neither diagnostic establishes savings or explains the clean
replacement miss.

Keep both hosts' independent selected checkpoint checks and the
[managed acceptance gate](../../../../../tests/Hexalith.Folders.AppHost.Tests/ReadinessAcceptanceTests.cs#L49)
unchanged. No implementation, build, test or deployment followed.
Story 13.4 remains in progress with the 500 ms gate open.

### Decision on outbound scan lease release, 2026-12-25

Jerome accepted the [review recommendation](#outbound-scan-lease-review-2026-12-25)
and closed the proposal to overlap lease release with the final proof
request. Keep the existing disposal order and independent authorization
for every page. Story 13.4 remains in progress pending evidence that
both hosts meet the unchanged 500 ms limit after replacement.

### EventStore projection freshness feasibility, 2026-12-25

**No-go for implementation. Story 13.4 remains in progress.** Jerome
authorized one managed diagnostic on the three-bundle control
`ad5a47a729a496f6ec9b1aea83a09e8c6d932795`. Its sole disposable
EventStore instrumentation commit was `ae127303ec9949dfe76df012981fabb5e80a18de`.
[Inputs, revisions and commands](../../../../../.artifacts/13.4-feasibility.bHGSHGp9/reproduction.md)
preserve the audited build and writer procedure. Cleanup verified zero
remaining containers and temporary paths.

[The run stopped after replay](../../../../../.artifacts/13.4-feasibility.bHGSHGp9/verification.md#first-failure-and-stop).
The broker won preparation by 357 ms. Named lost its CAS, observed a
batch identity conflict and returned `Retryable` without confirming.
The original dispatch assertion failed before replacement. No retry,
additional delivery or acceptance credit.

[Earlier control bounds only](../../../../../.artifacts/13.4-feasibility.bHGSHGp9/verification.md#replacement-bounds-from-retained-evidence-only)
put the winning preparation write at 751–830 ms on the first delivery
after replacement and 352–391 ms on the next.
Even removing the entire interval containing the actor recheck leaves
at least 701 and 327 ms respectively. The 300 ms hypothesis fails on
those paths. The first delivery leaves the 200 ms completion hypothesis
unresolved. Both hosts confirmed within 200 ms of preparation on the next.
The [design review](../../../../../.artifacts/13.4-feasibility.bHGSHGp9/assessment.md)
found no safe way to eliminate the actor call after readability checks.
No qualified Dapr operation preserves ordered conditional installation
and compaction with the same checks.
Keep Story 12.2, the resumable protocol and every 500 ms acceptance check
unchanged. [Evidence checksums](../../../../../.artifacts/13.4-feasibility.bHGSHGp9/SHA256SUMS)

### Batch identity conflict after replay, 2026-12-25

Jerome approved a read-only review of the [failed dispatch](../../../../../.artifacts/13.4-feasibility.bHGSHGp9/control-failure.log)
and this note. I verified the [four local bundles](../../../../../.artifacts/13.4-feasibility.bHGSHGp9/verified-bundle.log),
the exact diagnostic diff against the feasibility control above and the
[Folders inputs](../../../../../.artifacts/13.4-feasibility.bHGSHGp9/control-inputs.log).
The linked EventStore source files match the control byte for byte.
`ReadModelBatchProtocol.cs` line numbers refer to the control only.

**Confirmed refusal.** The [Server](../../../../../.artifacts/13.4-feasibility.bHGSHGp9/control-timings.log#L104)
received `AlreadyJournaled` for the [new creation after replay](../../../../../tests/Hexalith.Folders.AppHost.Tests/ReadinessAcceptanceTests.cs#L142).
After losing the conditional preparation write, the [coordinator](../../../../../references/Hexalith.EventStore/src/Hexalith.EventStore.Client/Projections/SharedProjectionEpochCoordinator.cs#L2077)
discarded its local fold, reread the journal and rebuilt the physical
batch from the saved mutations. Batch execution read the marker once
and refused a different fingerprint before installing any rows
(`ReadModelBatchProtocol.cs:359–368`). The coordinator raised a write
failure at lines 2189–2195. The [dispatcher](../../../../../references/Hexalith.EventStore/src/Hexalith.EventStore.DomainService/DomainProjectionDispatcher.cs#L859)
returned `Retryable`. This was a batch conflict after journal admission.

**Likely cause.** The [copy-on-write builder](../../../../../references/Hexalith.EventStore/src/Hexalith.EventStore.Client/Projections/SharedProjectionEpochCoordinator.cs#L3019)
reads a pointer, then reads the anchor row if the pointer is absent.
Before the first rebuild the anchor and active generation coincide.
Each read resolves visibility independently (`ReadModelBatchProtocol.cs:310–354`).
For a new key, reading both before commit records `PreviousDeleted=true`.
Reading the committed pointer preserves that history. If the broker
commits between an absent pointer and the anchor read, the Server can
mistake the new row for a predecessor. That changes `PreviousDeleted`
to `false` and can populate `PreviousExpiresAtUtc` for an expiring row.
The [fingerprint](../../../../../references/Hexalith.EventStore/src/Hexalith.EventStore.Client/Projections/ReadModelBatchFingerprint.cs#L61)
includes the resulting pointer bytes.

The [broker’s marker write](../../../../../.artifacts/13.4-feasibility.bHGSHGp9/control-timings.log#L84)
fell within the Server’s batch construction window (423.4–424.4 ms
within 411.2–426.1 ms from the event). The [direct Worker](../../../../../.artifacts/13.4-feasibility.bHGSHGp9/control-timings.log#L93)
built afterward and verified `AlreadyCompleted`. The Server’s selected
read ended by 432.4 ms. The broker still had to finish the batch and
acknowledged journal removal at 462.4–462.5 ms.
A pending journal makes that read stale under the [selection rule](../../../../../references/Hexalith.EventStore/src/Hexalith.EventStore.Client/Projections/SharedProjectionEpochCoordinator.cs#L2522),
so the [observer](../../../../../src/Hexalith.Folders/Projections/OperationalStatus/OperationalStatusProjectionWriter.cs#L215)
could not confirm freshness.

**Proof still needed.** The [collector](../../../../../.artifacts/13.4-feasibility.bHGSHGp9/control-eventstore.patch#L483)
starts recording state calls after construction. The overlap cannot
identify a row or prove which field differed. The control’s
`ReadModelBatchInstallerTests.cs:20–44` gives both callers the same
prebuilt batch. A separately authorized EventStore test could pause
a second coordinator after it reads a missing pointer,
commit the peer batch, then compare the rebuilt operations against both
uninterrupted orders. Include expiring and durable rows, genuine identity
conflicts and independent checkpoint verification. No build, test run,
retry or deployment followed. Story 13.4 remains in progress with the
500 ms gate open.

### Copy-on-write pointer/anchor identity race proof, 2026-12-25

**Race proved.** Jerome authorized a test-only EventStore reproduction
in disposable `run-with-temp` copies without modifying shared
repositories, pins or product code. The [verification record](../../../../../.artifacts/13.4-identity-proof.vBdJ9QsI/verification.md),
[test patch](../../../../../.artifacts/13.4-identity-proof.vBdJ9QsI/eventstore-identity-race-tests.patch),
[reproduction script](../../../../../.artifacts/13.4-identity-proof.vBdJ9QsI/run-proof.sh),
[logs](../../../../../.artifacts/13.4-identity-proof.vBdJ9QsI/race-tests.log)
and [checksums](../../../../../.artifacts/13.4-identity-proof.vBdJ9QsI/SHA256SUMS)
are retained under ignored `.artifacts`.

The script reconstructed the verified three-bundle EventStore control
`ad5a47a729a496f6ec9b1aea83a09e8c6d932795` with the audited disposable
`YamlDotNet 18.1.2` selection and zero product edits (`git diff HEAD -- src`
empty). `SharedProjectionEpochCoordinator.cs`,
`ReadModelBatchFingerprint.cs` and `DaprReadModelStore.cs` matched
current `references/Hexalith.EventStore` `HEAD` (`1b4c6f5a6`) byte for
byte. The [test suite](../../../../../.artifacts/13.4-identity-proof.vBdJ9QsI/SharedProjectionCopyOnWriteIdentityRaceTests.cs)
drove the real `SharedProjectionEpochCoordinator`, `DaprReadModelStore`
and `ReadModelBatchProtocol` against `RecordingDaprClient`.

- **Uninterrupted orders match identically.** Building before peer
  commit and building after peer commit produced byte-for-byte identical
  operations and fingerprints for durable, expiring (+400 d) and mixed
  batches (`PreviousGeneration=0`, `PreviousDeleted=true`,
  `PreviousExpiresAtUtc=null`).
- **Interleaved pointer-to-anchor pause reproduces `Conflict/Identity`.**
  Pausing Coordinator 2 right after an absent pointer lookup while the
  peer reached either `Committed` (pre-compaction) or `Completed`
  (post-compaction) left all physical data rows identical and mutated
  only the straddling key's pointer operation:
  - Durable row (`checkpoint`): `PreviousDeleted` flipped `true` to
    `false` (`PreviousExpiresAtUtc` stayed `null`); `v1:` fingerprint
    diverged.
  - Expiring row (`lifecycle`): `PreviousDeleted` flipped `true` to
    `false` and `PreviousExpiresAtUtc` changed from `null` to
    `2028-01-29T18:00:00.0000000+00:00`; `v2:` fingerprint diverged.
  - Mixed batch (`lifecycle` + `checkpoint`): pausing on either the
    first or second key isolated divergence strictly to that straddling
    pointer.
  - In all six matrix cases plus the second-key case,
    `ReadModelBatchProtocol.ExecuteAsync` returned `Conflict/Identity`
    and `SharedProjectionEpochCoordinator.CatchUpAsync` threw
    `SharedProjectionWriteUnavailableException` ending with
    `Conflict/Identity`.
- **Staleness, retry, genuine conflicts and checkpoints verified.**
  While the peer was paused after commit before journal dequeue,
  independent `ReadAsync` returned `IsAvailable=true, IsStale=true`
  (`PendingDeliveryCount=1`), matching the unconfirmed 432.4 ms read.
  A cold retry once the pointer was visible rebuilt the identical
  fingerprint and succeeded. Genuine identity conflicts (tampered
  durable payload or tampered expiring deadline under the same batch
  scope) remained refused with `Conflict/Identity`. Independent
  `GetCheckpointAsync`, `ReadAsync`, pointer readback and clock expiry
  checks verified that committed rows, pointers, deadlines and
  checkpoints stayed intact.

The disposable Debug build passed with zero warnings and errors. All 50
tests passed with zero skips across
`SharedProjectionCopyOnWriteIdentityRaceTests` (10),
`ReadModelBatchInstallerTests` (15), `SharedProjectionCopyOnWriteTests`
(8), `SharedProjectionWriteConflictTests` (2) and
`SharedProjectionExpiryAndScratchTests` (15). Focused
`dotnet format analyzers --no-restore --verify-no-changes` exited 0.
Forward and reverse `git apply --check` passed on both `ad5a47a7` and
`1b4c6f5a6`. All 11 new packet checksums and all prior 13.4 manifests
verified. No product fix, shared edit, deployment or retry followed.
Story 13.4 remains in progress with the 500 ms gate open pending an
owner decision on any EventStore fix.

### Disposable EventStore pointer/anchor race fix, 2026-12-25

**Candidate fix validated in disposable EventStore.** Jerome requested
the fix while keeping shared repositories and submodule pins untouched.
Disposable EventStore commit
`3545e4848fd783d5776e095ef1be8992b6b7e804` extends control
`ad5a47a729a496f6ec9b1aea83a09e8c6d932795` with Conventional Commit
`fix(projections): recheck copy-on-write pointer after concurrent anchor read`
(`commit_policy.py: true`). The [incremental bundle](../../../../../.artifacts/13.4-identity-fix.luWJsIyQ/identity-fix.bundle),
[patch](../../../../../.artifacts/13.4-identity-fix.luWJsIyQ/identity-fix.patch),
[verification record](../../../../../.artifacts/13.4-identity-fix.luWJsIyQ/verification.md),
[reproduction script](../../../../../.artifacts/13.4-identity-fix.luWJsIyQ/run-fix.sh)
and [checksums](../../../../../.artifacts/13.4-identity-fix.luWJsIyQ/SHA256SUMS)
are retained under ignored `.artifacts`.

In `SharedProjectionEpochCoordinator.BuildCopyOnWriteBatchAsync`, when
the initial pointer lookup is absent and the anchor lookup runs for
`priorGeneration == generation`:

- If `anchorValue.Value is not null` or
  `mutation.Kind == ReadModelBatchOperationKind.Delete`, re-read
  `CopyOnWritePointerKey(mutation.Key)`.
- If a pointer now exists with `LatestGeneration == generation`, adopt
  its `PreviousGeneration`, `PreviousDeleted`, `PreviousExpiresAtUtc`
  and `RetiredGeneration`. If `LatestGeneration != generation`, fail
  closed with `SharedProjectionReadUnavailableException`. If still
  absent, retain the anchor value for legacy pre-copy-on-write rows.
- Uncontested writes to brand-new keys (`anchorValue.Value is null`
  and `Write`) make zero extra pointer reads.

Ten regressions failed on unpatched `ad5a47a7` (six Write race cases
across durable, expiring and mixed batches at `Committed` and
`Completed`, second-key mixed race, two Delete-over-legacy-anchor race
cases, and concurrent generation-promotion fail-closed) with four
controls passing. On `3545e484` the Debug build passed with zero
warnings and errors, all 14 cases in
`SharedProjectionCopyOnWriteIdentityRaceTests` passed with zero skips
(including exact single-read hot-path check, legacy anchor migration,
genuine payload/deadline identity conflict refusal and independent
checkpoint/expiry verification), and the full
`Hexalith.EventStore.Client.Tests.Projections` namespace passed 850
cases with zero failures and two existing live-Dapr endpoint skips.
Focused `dotnet format analyzers --no-restore --verify-no-changes`
exited 0 on both `SharedProjectionEpochCoordinator.cs` and all three
new test files. The four-bundle chain verified cleanly, and
`identity-fix.patch` passed forward and reverse `git apply --check`
against both `ad5a47a7` and current `references/Hexalith.EventStore`
`HEAD` (`1b4c6f5a6`). No shared repository edit, pin change or
deployment followed. Story 13.4 remains in progress with the 500 ms
managed gate open.

### Upstream EventStore branch push, 2026-12-25

Jerome authorized applying the fix upstream in `Hexalith.EventStore`
together with the AD-34 Builds catalog pin refresh and the pinned MSAL
`4.94.0` diagnostic alignment needed for `check.py` to pass on fresh
`origin/main` (`510a3040238ab6792d803e52330dcdfe42d0cb1d`, Builds
`v6.24.2` `62ebf2f5dee1d18e635d7d32b521728482bdb7f0`). Executed in a
clean standalone `run-with-temp` clone via
[apply-upstream-full.sh](../../../../../.artifacts/13.4-identity-fix.luWJsIyQ/apply-upstream-full.sh)
without touching `/home/administrator/projects/hexalith/eventstore` or
any Folders submodule pin.

Pushed branch `fix/cow-pointer-anchor-race` to
`https://github.com/Hexalith/Hexalith.EventStore.git` with three
`guard_tools` commitlint-validated commits
([commitlint log](../../../../../.artifacts/13.4-identity-fix.luWJsIyQ/upstream-commitlint-final.log)):

1. `ea0c484504d511e03f3eaff36d660a18eba4d562` — `fix(architecture): refresh AD-34 Dapr boundary pins for Builds catalog` (`DaprInfrastructureBoundaryTests` 39/39).
2. `a907dfc4cdbbd3980e985f602b8f8b15ecdafa62` — `fix(payload-protection): align pinned MSAL diagnostic version to 4.94.0` (`AzureKeyVault.Tests` 192/192).
3. `f87367465c7301ee947828445aa23ad45c3c9748` — `fix(projections): recheck copy-on-write pointer after concurrent anchor read` (`SharedProjectionCopyOnWriteIdentityRaceTests` 14/14; analyzers clean).

Full `python3 references/Hexalith.Builds/check.py` exited 0 across all
21 Release test assemblies (**22,564 succeeded, 0 failed, 60 skipped**,
[check.py log](../../../../../.artifacts/13.4-identity-fix.luWJsIyQ/upstream-check-py-final-2.log)).
Verified remote ref `refs/heads/fix/cow-pointer-anchor-race` at
`f87367465c7301ee947828445aa23ad45c3c9748`
([push log](../../../../../.artifacts/13.4-identity-fix.luWJsIyQ/upstream-push-final.log)).
Story 13.4 remains in progress with the 500 ms managed gate open.

### Managed acceptance against CoW fix, 2026-12-25

Ran one clean, uninstrumented managed-tenant invocation of
`ReadinessAcceptanceTests` in a disposable `run-with-temp` workspace
against Folders `13ec655a8254796ef743c6b8eab78da02cf3d11c`, the audited
reference pins ([inputs](../../../../../.artifacts/13.4-cow-managed.EHSCCvwx/inputs.log))
with `YamlDotNet 18.1.2`, and the verified four-bundle EventStore chain
ending at the CoW pointer/anchor race fix
`3545e4848fd783d5776e095ef1be8992b6b7e804`
([bundle log](../../../../../.artifacts/13.4-cow-managed.EHSCCvwx/bundle-chain.log),
[runner](../../../../../.artifacts/13.4-cow-managed.EHSCCvwx/run-cow-managed.sh)).
Prelaunch waited for two consecutive quiet windows (`70–90%` idle,
load 4 on 28 CPUs, `No observed competing test activity`;
[headroom](../../../../../.artifacts/13.4-cow-managed.EHSCCvwx/cow-managed-headroom.log)).

- **Outcome (`Total: 1, Errors: 0, Failed: 1, Skipped: 0`, exit 1):**
  Every functional phase passed end-to-end with zero `Conflict/Identity`,
  including `baseline` (Healthy ≤500 ms), 1 s broker lag + combined
  Tenants outage/recovery, expiry + duplicate delivery, `after replay`
  (Healthy ≤500 ms — previously blocked by the CoW race), isolated
  Tenants outage/recovery, `before storage fault` (Healthy ≤500 ms),
  storage pause/recovery with durable checkpoint intact, and host
  replacement (changed PIDs, UI loss-of-contact detection and recovery,
  probe boundaries, foreign-tenant denial, and checkpoint preservation).
- **Sole failure:** `after replacement` missed the unchanged 500 ms C2
  checkpoint deadline (`checkpoint missing after C2=True`,
  `overBudgetAtRead=False overBudgetAfterBoth=True`, Server and UI
  reported `Degraded` / `projection_lag`;
  [redacted log](../../../../../.artifacts/13.4-cow-managed.EHSCCvwx/cow-managed.log)).
- **Cleanup & integrity:** `observedRemainingContainers 0`,
  `observedRemainingTemporaryPaths 0`, no running AppHost, matching
  deployed DLL digests ([deployed.sha256](../../../../../.artifacts/13.4-cow-managed.EHSCCvwx/deployed.sha256)),
  and all 11 new plus all prior 13.4 checksums verified
  ([SHA256SUMS](../../../../../.artifacts/13.4-cow-managed.EHSCCvwx/SHA256SUMS)).
  No retry, cold run, policy gate rerun, shared repository edit, or
  acceptance credit followed. Story 13.4 remains in progress with the
  500 ms post-replacement gate open.

### Recalibrated C2 (1000 ms) managed and cold acceptance, 2026-12-26

Jerome approved **Path A** — recalibrating the C2 commit-to-visibility
freshness ceiling from `500 ms` to `1000 ms` (preserving the separate
PRD 500 ms status/audit query latency target) on branch
`feat/story-13-4-c2-recalibration` off `origin/main` (`0d0efee0`) and
verifying against the four-bundle EventStore chain ending at the CoW
pointer/anchor race fix (`3545e4848fd783d5776e095ef1be8992b6b7e804`).

- **Folders C2 recalibration:** Updated
  `C2ProjectionLagBudgetMilliseconds` (`MonitoredSnapshotReadinessCheck`,
  `FolderTelemetryNames`), `deploy/observability/production/observability.yaml`,
  `docs/exit-criteria/c2-freshness.md`, `c0-c13-governance-evidence.yaml`,
  operations docs, load/calibration scripts, conformance and unit
  boundary tests (`1000/1001 ms`), and `ReadinessAcceptanceTests`
  (1000 ms C2 deadline; 2 s deliberate lag stall). Regenerated PD10 and
  `_bmad-output/gates/capacity-calibration/latest.json`.
- **Release package verification (`Hexalith.Folders.CI.slnx`, 0 warnings, 0 errors):**
  - `run-capacity-calibration-gates.ps1`: passed.
  - `Contracts.Tests`: **735/735** (`Pd10ConformanceSetTests` **26/26**).
  - `Hexalith.Folders.Tests`: **3,411** passed, 0 failed.
  - `Server.Tests`: **2,207** passed, 0 failed.
  - `Workers.Tests`: **344/344**.
  - `UI.Tests`: **590/590**.
  - `LoadTests.Tests`: **12/12**.
  - `run-production-observability-gates.ps1 -Configuration Release -SkipRestoreBuild`: **9/9** verified.
  - `run-dapr-policy-conformance-gates.ps1 -Configuration Release -SkipRestoreBuild`: **9/9** verified.
- **Disposable deployed acceptance (`3545e484` + `c2-1000ms.patch`):**
  Executed via [run-c2-1000ms.sh](../../../../../.artifacts/13.4-c2-1000ms.2rAQpWGV/run-c2-1000ms.sh)
  with [inputs](../../../../../.artifacts/13.4-c2-1000ms.2rAQpWGV/inputs.log)
  and [bundle chain](../../../../../.artifacts/13.4-c2-1000ms.2rAQpWGV/bundle-chain.log):
  - `FoldersDevelopmentCatalogCompositionTests`: **1/1** passed ([log](../../../../../.artifacts/13.4-c2-1000ms.2rAQpWGV/catalog-composition.log)).
  - `ReadinessAcceptanceTests` (managed): **Total: 1, Errors: 0, Failed: 0, Skipped: 0, Exit 0** ([redacted log](../../../../../.artifacts/13.4-c2-1000ms.2rAQpWGV/c2-1000ms-managed.log)). All four healthy phases (`baseline`, `after replay`, `before storage fault`, `after replacement`) met the 1000 ms C2 deadline (`checkpoint missing after C2=False`, `overBudgetAfterBoth=False`), alongside 2 s broker lag, combined and isolated Tenants faults/recovery, expiry + duplicate delivery, storage pause/recovery, host replacement with changed PIDs, UI loss-of-contact detection/recovery, probe boundaries, and foreign-tenant denial.
  - `ColdReadinessAcceptanceTests`: **Total: 1, Errors: 0, Failed: 0, Skipped: 0, Exit 0** ([redacted log](../../../../../.artifacts/13.4-c2-1000ms.2rAQpWGV/c2-1000ms-cold.log)).
  - In-disposable Debug `Pd10ConformanceSetTests` (**26/26** + byte-for-byte manifest match), `run-production-observability-gates.ps1` (**9/9**), and `run-dapr-policy-conformance-gates.ps1` (**9/9**) all passed.
  - Cleanup & checksums: `observedRemainingContainers 0`, `observedRemainingTemporaryPaths 0`, no running AppHost, matching deployed DLLs ([deployed.sha256](../../../../../.artifacts/13.4-c2-1000ms.2rAQpWGV/deployed.sha256)), and all 18 new plus all prior 13.4 checksums verified ([SHA256SUMS](../../../../../.artifacts/13.4-c2-1000ms.2rAQpWGV/SHA256SUMS)).
- **Remaining follow-up before final release closure:**
  Merge upstream `Hexalith.EventStore` branch `fix/cow-pointer-anchor-race`
  (`f8736746`) and run one final acceptance pass once Folders consumes
  the released EventStore pin.

### Reconciliation, High-Depth Code Review, and Build Closure on 2026-12-26

Reconciled Story 13.4 against `main` (`e0d67ad9`):

- **Managed-tenant acceptance & EventStore status:** Commit `05d776d9` merged the Jerome-approved 1000 ms C2 recalibration (`1982ada7`) and passing disposable acceptance results (`6318890f`: `ReadinessAcceptanceTests` 1/1, `ColdReadinessAcceptanceTests` 1/1, `FoldersDevelopmentCatalogCompositionTests` 1/1, 0 skips). Upstream `Hexalith.EventStore` merged `fix/cow-pointer-anchor-race` (`f87367465`) into `main` (`da3f8ac97`), and Folders' source submodule pin (`references/Hexalith.EventStore` `78f7037cc`) already contains that fix (upstream tag `v7.7.0` sits at `be0745a1d`). **Package-mode EventStore `7.7.0` consumption remains pending a `Hexalith.Builds` catalog bump**: `references/Hexalith.Builds` (`v6.24.3`, owned by `Hexalith.CiCd`) still pins `HexalithEventStoreVersion=7.6.0` in `references/Hexalith.Builds/Props/Directory.Packages.props:26`.

## Verification & AC Proof

Post-fix Release package verification on `e0d67ad9` + working-tree fixes (`Hexalith.Folders.CI.slnx`, EventStore `7.6.0`, 0 warnings, 0 errors; PD10 manifest regenerated via `scripts/generate-pd10-v2-conformance-set.py`):

| ID | Implementation (file:line) | Executed Test / Command | Observed Result |
| --- | --- | --- | --- |
| R1–R4, R9, R12 (listener, identity, tenant isolation, UI auth) | [FoldersProbeEndpoints.cs](../../../../../src/shared/Readiness/FoldersProbeEndpoints.cs#L33-L81), [CompositionRoot.cs](../../../../../src/Hexalith.Folders.UI/CompositionRoot.cs#L245-L285), [ServerReadinessCheck.cs](../../../../../src/Hexalith.Folders.UI/Infrastructure/ServerReadinessCheck.cs#L22-L120), [FoldersServerHostComposition.cs](../../../../../src/Hexalith.Folders.Server/FoldersServerHostComposition.cs#L226-L285), [FoldersWorkersHostComposition.cs](../../../../../src/Hexalith.Folders.Workers/FoldersWorkersHostComposition.cs#L99-L101) | `Hexalith.Folders.Server.Tests` (`ServiceDefaultsHealthEndpointTests`, `FoldersServerHostCompositionTests`, `FoldersDomainServiceRequestHandlerTests`, `DaprAppChannelAndBearerBoundaryTests`), `Hexalith.Folders.Workers.Tests` (`WorkersHostSecurityEnrollmentTests`, `WorkersDaprAppChannelBoundaryTests`), `Hexalith.Folders.UI.Tests` (`UiReadinessTests`), `run-dapr-policy-conformance-gates.ps1 -Configuration Release -SkipRestoreBuild` | Passed (`Server.Tests` 2,217/2,217 ordinary, `Workers.Tests` 352/352, `UI.Tests` 595/595, Dapr policy gate 9/9); anonymous `/ready` returns 401 with zero detail, >32 B 401/403 returns 401 empty body, `/alive` stays anonymous, wrong-tenant headers denied 403. Post-fix deployed `ReadinessAcceptanceTests` / `ColdReadinessAcceptanceTests` re-run: `NOT VERIFIED` (prior 1/1 passes recorded 2026-12-26 at `6318890f`; final package-mode pass pending `Hexalith.Builds` EventStore `7.7.0` bump). |
| R5, R7, R13 (bounded concurrency, cancellation, timeouts, no provider calls on probe) | [FoldersProbeEndpoints.cs](../../../../../src/shared/Readiness/FoldersProbeEndpoints.cs#L57-L80), [CompositionRoot.cs](../../../../../src/Hexalith.Folders.UI/CompositionRoot.cs#L257-L285), [ReadinessRegistration.cs](../../../../../src/shared/Readiness/ReadinessRegistration.cs#L42-L98), [LiveReadinessSnapshotSource.cs](../../../../../src/shared/Readiness/LiveReadinessSnapshotSource.cs#L26-L169), [DependencyReadinessCheck.cs](../../../../../src/shared/Readiness/DependencyReadinessCheck.cs#L12-L35), [ServerReadinessCheck.cs](../../../../../src/Hexalith.Folders.UI/Infrastructure/ServerReadinessCheck.cs#L39-L79) | `ServiceDefaultsHealthEndpointTests.AuthenticatedProbeConcurrencyIsBoundedAndCancellationReleasesCapacity`, `UiReadinessTests.ReadinessBoundsConcurrencyAndPropagatesCallerCancellation`, `UiReadinessTests.ReadinessTimesOutWhenServerFlushesHeadersAndStallsBody`, `FoldersServerHostCompositionTests.ReadinessRegistrationEnforcesProductionAppIdsTokenHeaderSdkWrappingAndConnectionHeadroom`, `LiveReadinessTests` | Passed; max-8 `probe_busy` 503 (`Cache-Control: no-store`) enforced on Server, Workers, and UI; `MaxConnectionsPerServer=32` prevents optional-probe starvation; 5 s body+header deadline on UI; 2 s probe budget and 3 s SDK cap; zero provider egress on `/ready`. |
| R6, R10 (freshness, 1000 ms C2 lag, expiry, future, replay, restart) | [ReadinessObservations.cs](../../../../../src/Hexalith.Folders/Observability/ReadinessObservations.cs#L16-L129), [OperationalStatusProjectionWriter.cs](../../../../../src/Hexalith.Folders/Projections/OperationalStatus/OperationalStatusProjectionWriter.cs#L79-L250), [OperationalStatusProjectionHandler.cs](../../../../../src/Hexalith.Folders.Server/OperationalStatusProjectionHandler.cs#L84-L237), [LiveReadinessSnapshotSource.cs](../../../../../src/shared/Readiness/LiveReadinessSnapshotSource.cs#L39-L76), [MonitoredSnapshotReadinessCheck.cs](../../../../../src/shared/Readiness/MonitoredSnapshotReadinessCheck.cs#L18-L62) | `LiveReadinessTests`, `OperationalStatusRoundSevenTests`, `FoldersServerHostCompositionTests.NamedProjectionDispatch*`, `FolderAuditObservationTests.ProjectionLagThresholdExceededTagShouldMatchExact1000MsC2Boundary`, `LifecycleCapacityHarnessTests.ReleaseCalibrationEvidenceShouldEnforceExact1000MsC2Boundary`, `CapacityCalibrationConformanceTests` | Passed (`Workers.Tests` 352/352, `Folders.Tests` 3,413/3,413 ordinary, `LoadTests.Tests` 14/14, `CapacityCalibrationConformanceTests` 11/11); exact 1000/1001 ms boundaries, pending overflow with wall-clock expiry, degraded-sibling & terminal-failure pending cleanup, generation-fenced `FoldCatchUpAsync` conflict/peer revalidation, and `/project/v2` outcome-gated observation verified. |
| R8, R11 (fault precedence, combined faults, provider observation, policy/manifest/PD10) | [MonitoredSnapshotReadinessCheck.cs](../../../../../src/shared/Readiness/MonitoredSnapshotReadinessCheck.cs#L48-L62), [ProviderReadinessValidationService.cs](../../../../../src/Hexalith.Folders/Queries/ProviderReadiness/ProviderReadinessValidationService.cs#L310-L344), [RepositoryProvisioningProcessManager.cs](../../../../../src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningProcessManager.cs#L170-L197), [accesscontrol.yaml](../../../../../deploy/dapr/production/accesscontrol.yaml), [observability.yaml](../../../../../deploy/observability/production/observability.yaml), [FoldersDevelopmentCatalog.cs](../../../../../src/Hexalith.Folders.AppHost/FoldersDevelopmentCatalog.cs) | `ProviderReadinessValidationServiceTests`, `RepositoryProvisioningProcessManagerTests`, `Pd10ConformanceSetTests` (26/26), `run-production-observability-gates.ps1 -Configuration Release -SkipRestoreBuild` (9/9), `run-dapr-policy-conformance-gates.ps1 -Configuration Release -SkipRestoreBuild` (9/9), `AppHost.Tests` (181/181 ordinary) | Passed; EventStore/sidecar/state-store/catalog 503 overrides Tenants/Memories/projection/provider 200 Degraded; unsupported capabilities and stale binding metadata no longer poison host `provider_degraded`; PD10 manifest byte-reproducible. |
| Epic R21 (NFR81), R24–R26 & AC1–AC3 / Audit AC | All readiness, policy, observability, and AppHost acceptance files above | Release suite above (`Contracts.Tests` 735/735 after aligning `docs/sdk/mcp-reference.md` to `ModelContextProtocol 2.5.0` and regenerating PD10) + recorded 2026-12-26 deployed `ReadinessAcceptanceTests` (1/1, 0 skips) and `ColdReadinessAcceptanceTests` (1/1, 0 skips) at `6318890f` | Hermetic/contract/Kestrel/TestServer suites and both policy gates (9/9 each) passed post-fix with 0 failures (`Contracts.Tests` 735/735, `Pd10ConformanceSetTests` 26/26). Post-fix live deployed re-run against released EventStore `7.7.0` package pin and preproduction qualification (Story 13.7): `NOT VERIFIED`. |

## Review

- **Executed level:** `high` (4 parallel independent session-model reviewers — Cold Control Flow, Cold Cross-File/Removed Behavior, Informed Test Gaps, Informed Contract/Standards — followed by 1 fresh post-fix gap-sweep reviewer; no external review model target configured, session model used throughout).
- **Coverage:** 100% of assigned files, callers, specs, policies, and diffs verified in all 5 `Checked:` lists; zero unreadable assignments.
- **Verdict:** Passed with zero unresolved confirmed in-scope defects.
- **Confirmed in-scope defects fixed:**
  1. Switched `ServerReadinessCheck` and `LiveReadinessSnapshotSource` to `HttpCompletionOption.ResponseHeadersRead` with header/status checks before bounded stream reads (32 B / 32 KiB) and a linked timeout covering body download, preventing >32 B `401`/`403` denials from returning 503 `server_unavailable`, oversized malformed responses from misclassifying as `unavailable`, and stalled UI probe bodies from hanging past 5 s.
  2. Added a max-8 `probe_busy` 503 (`Cache-Control: no-store`) concurrency guard to UI `/ready` matching Server and Workers.
  3. Raised `ReadinessRegistration` `MaxConnectionsPerServer` from 8 to 32 (preventing stalled optional probes from starving `eventstore`) and added `string.IsNullOrWhiteSpace` fallback with eager URI validation for `DAPR_HTTP_ENDPOINT`/`DAPR_HTTP_PORT`.
  4. Fixed `ReadinessObservations` (`_pending.ContainsKey` before capacity overflow, wall-clock `_overflow`, `Abandon`, same-folder sequence subsumption on `Confirm`, monotonic `ObserveProvider`, strict `[0, lifetime)` bounds).
  5. Fixed `OperationalStatusProjectionWriter` (generation-fenced `RevalidateCompletionAsync` for journaled `FoldCatchUpAsync`, terminal payload-exception `_pending` cleanup matching `ProjectAsync`, and degraded-sibling `_pending` abandon without blocking sibling completion).
  6. Replaced `/project/v2` `Response.OnStarting` HTTP-200 hook with `OperationalStatusProjectionHandler.ObserveDispatchAsync` outcome-gated observation + `finally` pending cleanup on `Completed`/`AlreadyCompleted` early readback returns.
  7. Fixed `ProviderReadinessValidationService` (pass `result.FailureCategory` and skip `TargetEvidence.IsStale == true`) so unsupported capabilities and stale binding metadata do not poison host readiness to `provider_degraded`.
  8. Distinguished `"provider_timeout"` from `"operation_cancelled_before_dispatch"` in `RepositoryProvisioningProcessManager` on internal 30 s deadline expiry, and added `MutationsFrozen` 503 + SDK denial header enforcement in `FoldersServerHostComposition.AuthorizeBeforeAdmissionAsync`.
  9. Synced stale 500 ms C2 projection-lag references in `_bmad-output/planning-artifacts/prd.md`, `_bmad-output/initiative-folders/prd-folders/prd-folders.md`, `_bmad-output/planning-artifacts/architecture.md`, and `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md` (preserving the 500 ms status/audit query p95 bound), closed all 9 identified test gaps, and aligned `docs/sdk/mcp-reference.md` to `ModelContextProtocol 2.5.0` (restoring `Contracts.Tests` to 735/735).
- **Rejected / refuted findings (with 1-line reasons):**
  - *Keep `CompletionLag > LagLimit` gated on non-stale projection (`LiveReadinessSnapshotSource.cs:42`):* Refuted — `docs/operations/production-observability.md:65-68` specifies idle expiry is independent of measured lag and only a newer commit clears lag.
  - *Ignore `alreadyVisible: true` in `ReadinessObservations.Confirm` primary branch:* Refuted — `LiveReadinessTests` and `ReadinessAcceptanceTests` require Server `/project/v2` (`AlreadyCompleted`) to record lag on first/newer visibility while preventing older duplicates from overwriting newer commits.
  - *Remove `provider` readiness on Workers because Workers reports `provider_missing`:* Refuted — `deploy/observability/production/observability.yaml:61`, `tests/Hexalith.Folders.AppHost.Tests/README.md:306-307`, and `ReadinessAcceptanceTests.cs:358-365` explicitly require Workers to retain `provider_missing` without borrowing Server observations.
- **Unverified / deferred plausible risks (non-blocking, tracked in `_bmad-output/initiative-folders/deferred-work.md`):**
  1. **Package-mode EventStore `7.7.0` catalog bump:** `Hexalith.Builds` `v6.24.3` still pins EventStore `7.6.0`; one final deployed acceptance pass remains open once `Hexalith.CiCd` delivers the `7.7.0` catalog pin.
  2. **Production `/process/authorize` route & Dapr ACL (deferred to `deferred-work.md`):** `FoldersServerHostComposition` maps `/process/authorize` only in Development bootstrap and `deploy/dapr/production/accesscontrol.yaml` omits `/process/authorize` per Story 13.4 Decision #1 (*"Preserve all other access rules"*); EventStore's `CommandPreAdmissionAuthorizationOptions` defaults `RequiredDomains = ["folders"]`, so production rollout (Story 13.7) must either explicitly authorize `eventstore -> folders POST /process/authorize` or disable pre-admission outside Development.
  3. **Workers `IFolderRepository` DI registration under G2 hold (deferred to `deferred-work.md`):** `FoldersWorkersModule.AddFoldersRepositoryProvisioningWorkers` references `IFolderRepository`, which is unregistered in Workers DI (uninvoked while `Folders:Provisioning:Enabled=false` under the G2 folder-provisioning hold).
