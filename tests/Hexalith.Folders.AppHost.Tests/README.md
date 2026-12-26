# Hexalith.Folders.AppHost.Tests

Story 12.2 review-three preparation now resolves the exact source-bound repository target and
observes repository identity, branch policy and contents permission through the existing Forgejo
HTTP binding observation. Generic authenticated-user/version readiness cannot establish preparation.
The disposable-provider acceptance temporarily removes its observer's repository access, requires preparation
denial with no prepared source event, restores the repository in `finally`, and resumes the real
prepare/lock/clean-release workflow. Private provider context stays outside retained events and evidence.

The frozen SDK bounded owner-identity candidate in
`references/Hexalith.EventStore/_bmad-output/implementation-artifacts/evidence/folders-12-2-bounded-owner-identity/run-20261021T152119Z`
has separately retained capability evidence. Against that frozen candidate, the default capacity
regression passed complete 10,001- and 32,769-position original-owner rebuilds,
preserves 98 historical tasks, grows and rebuilds again, and checks inherited generations and original
identity conflicts. The authenticated capacity lane below defines additional HTTP assertions separately
from the real-provider retained-source scenario. No complete authenticated live pass was obtained in this
session; Task 36 qualification remains incomplete. Concurrent external SDK source changes are outside
that frozen candidate, and the current SDK checkout is not qualified by these results. Commands, results and
source/binary binding belong to the [Task 36 consumer packet](../../_bmad-output/implementation-artifacts/evidence/story-12-2-bounded-owner-consumption-20261021/).
Story 12.2 remains in progress; SDK broad regressions, package/PD10, SM4 and independent whole-story
review are separate gates.

Tier-3 Aspire integration harness. It boots the full Folders `AppHost` topology through
`DistributedApplicationTestingBuilder` and proves the cross-process publish/subscribe wiring comes up together:

- `eventstore` publishes managed-tenant folder domain events to the single `folders.events` topic (Story 10.3 D1
  `EventStore:Publisher:TopicOverrides:folders` override).
- `folders-workers` subscribes `folders.events` on `/folders/events` (semantic indexing) and `memories-events`.
- `memories` subscribes `memories-events` (the curated search index).

Task 36's additional capacity lane uses the [durability acceptance prerequisites](#durability-acceptance-prerequisites):

```bash
HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION=true FOLDERS_BOUNDED_HISTORY_ORIGINAL_SOURCE=1 \
  run-with-temp python3 -B references/Hexalith.Platform/infrastructure/keycloak-workload-binding/run_owned.py \
  --owner disposable-folders-acceptance --lifetime-seconds 3600 -- \
  dotnet tests/Hexalith.Folders.AppHost.Tests/bin/Debug/net11.0/Hexalith.Folders.AppHost.Tests.dll \
  -class Hexalith.Folders.AppHost.Tests.OperationalStatusBoundedHistoryAcceptanceTests -explicit on -showLiveOutput
```

This lane supplies synthetic metadata-only histories under separate original owner IDs; it never
extends or rewrites the real provider scenario's retained actor streams. Its 10,001-position case
uses authenticated production discovery and `/project/rebuild/shared/v1`, with at most 256
events per `AccumulatePart`, followed by `AccumulateComplete`. The host binds
`EventStore:ProjectionDispatch:MaxRebuildEventCount=40000` for this qualification. This admission
setting is configurable and does not introduce a Folders history cap; recoverable batches retain the
SDK's 100-operation/one-MiB limits. Large capacity requests have a separate 15-minute phase budget;
the strict real-provider lane's assertions, deadlines and retry limits stay unchanged.
The component lane executes the actual Folders dispatcher/handler with this supported bounded protocol
at both 10,001 and 32,769 positions; the separate SDK buffered-owner Dapr packet covers both sizes and
true interrupted staging/handoff. No 32,769-position Folders HTTP pass is claimed.
Capacity requests reacquire real operation-scoped Keycloak workload credentials near expiry;
token lifetimes and production validation stay unchanged.

The capacity fixture first sends one authenticated ordinary named delivery for a separate tiny owner
to establish the production writer/epoch. Both large capture-owner checkpoints remain empty before
staging. This is an initialized-epoch qualification; it does not claim that shared Begin alone can
bootstrap a tenant with no prior operational delivery. The retained precondition failure remains in
the new evidence packet.

The new lane checks sealed staging across changed host PIDs, two original owners, inherited selected
reads, original early/middle/final duplicate and conflict handling, ordinary catch-up and another full
rebuild after growth. It records immutable input hashes, phase times and final retained value maxima.
These are intended complete-case assertions; retained partial runs do not establish a passing HTTP case.
True interrupted staging and partial multi-owner handoff use the separately hash-bound SDK process
packet, with provenance in the consumer report. The SDK broad regression gate remains failed;
its passing capability matrix is not newly executed Folders coverage. All readers/writers must support
paged identity checkpoints before use; rollback after the first paged write requires compatible readers
or a coordinated complete-state restore with writers drained, as documented in the SDK authoring guide.

Story 10.6 replaced the fail-closed content materializer with
`MetadataDerivedSemanticIndexingContentMaterializer`. Curated index text is the approved metadata-token
vocabulary (type class, fileVersionId, organizationId, folderId, size class).

## Running the harness

These tests require a **DCP-capable host**: Docker running plus a Dapr runtime (`dapr init`). They are **opt-in**
and skip everywhere else so the hermetic full-solution lane stays green without infrastructure.
The source AppHost launches the pinned Memories server from its build output, so build it in a fresh
checkout before running the opted-in tests:

```bash
dotnet build references/Hexalith.Memories/src/Hexalith.Memories.Server/Hexalith.Memories.Server.csproj \
  -c Debug -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false
HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION=true \
  dotnet test --project tests/Hexalith.Folders.AppHost.Tests/Hexalith.Folders.AppHost.Tests.csproj
```

Without the variable set, `AspireFoldersAppHostFixture` reports unavailable and diagnostic tests call
`SkipIfUnavailable()`. The wider environment currently has a known Aspire CLI/DCP boot mismatch (Epic 9 residual);
Story 11.15 owns the [dedicated DCP-capable verification lane](#story-1115-cross-repository-dcp-verification-lane).

### Durability acceptance prerequisites

Use a root-pinned checkout in which FrontComposer qualifies the EventStore version in the Builds catalog.
Do not substitute a different FrontComposer or EventStore revision to make a verification receipt pass.
The instructions below prepare the separate manual scenarios in this README. The Story 11.15 runner
performs its own fresh preparation. The recorded working-source run used FrontComposer `d1a6f9f79053ad552d17e27e8e58a675e79e5c16`
with EventStore 5.8.0. [Committed checkout check](../../_bmad-output/implementation-artifacts/evidence/story-12-2-current-qualification-20261130.json) · [Working source qualification](../../_bmad-output/implementation-artifacts/evidence/story-12-2-working-source-20261130.json)

In the disposable checkout, build the Debug source graph and the Platform workload-binding provider.
The solution builds the test assembly, Tenants host and fold observer. The private catalog proof
flag enables the test-only original source used by the bounded-history scenario.

```bash
dotnet build Hexalith.Folders.slnx -c Debug -m:1 \
  -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:EnablePrivateCatalogInvocationProof=true
dotnet build references/Hexalith.Memories/src/Hexalith.Memories.Server/Hexalith.Memories.Server.csproj \
  -c Debug -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false
mvn -B -ntp -f references/Hexalith.Platform/infrastructure/keycloak-workload-binding/pom.xml package
```

Use one Platform launcher per durability scenario. It enrolls the fixture's exact workloads in
its disposable Keycloak instance and requires Linux, Python 3, OpenSSL, Docker, and the built provider
JAR. [Platform run-owned workload enrollment](../../references/Hexalith.Platform/docs/security/workload-binding-enrollment.md#disposable-run-owned-enrollment)

## Diagnostic tests versus Story 10.8 / FR58 acceptance

`EventStoreSidecarShouldPublishFolderEnvelopeToWorkerSubscriberTopic` and
`SeedRemoveAndArchiveRoundTripAgainstFoldersIndex` are **component diagnostics**. The first sends a
synthetic `OrganizationAclBaselineInitialized` envelope through the EventStore sidecar, checks the worker's
persisted receipt for that message, and deletes its synthetic projection. The second seeds
`SearchIndexEntryChanged` and queries Memories directly. FR58 has its own acceptance scenario.

Story 10.8 acceptance is `Fr58PublicMutationSearchRoundTripTests`: an authenticated public
`AddWorkspaceFile` / `ChangeWorkspaceFile` call, then polling **only** public Folders search and indexing-status.
It must not seed the index, hand-publish domain envelopes, fake ACL/gateway, or query Memories for acceptance.
A governed run (`HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION=true`) that skips this scenario is a failure.

Live DCP/OQ5 stays incomplete while Task 0 prerequisites are missing: Stories 12.1–12.3 and 12.5, DW-292
effective-permissions population, a production EventStore authorization validator (DenyAll is not a pass),
Story 12.6 admission ≠ event emission (`PayloadNoOpDomainResult`), and Story 11.15. Facade and CLI work may
land independently.

## Story 10.4 AC9 — seeded index lifecycle diagnostic

`SeedRemoveAndArchiveRoundTripAgainstFoldersIndex` proves the live publish → route → index → search → remove path
against the real `folders-index` by **seeding** `SearchIndexEntryChanged` through the worker pub/sub component:

1. a syntactic `GET /api/v1/search?tenantId=folders-index&axis=syntactic&query=…` returns exactly one hit whose
   `ScoredResult.SourceUri` echoes the published `cloudevent.id`;
2. after a `SearchIndexEntryRemoved`, the search returns zero hits (no stale entry);
3. after a `SearchIndexEntryChanged{folders.status=archived}`, the document remains and is filterable as archived
   (and no longer matches the active filter).

The test requires an opted-in DCP-capable lane. It fails if Aspire cannot resolve or start the Workers'
Dapr sidecar. In this fixture, the Memories child uses its test command store for tenant bootstrap.
The test sends a short-lived bearer for the indexed tenant and waits for that tenant to become active
before publishing through the real broker and querying the real index.

## Extending

`AspireFoldersAppHostFixture` is reusable. Do not promote diagnostic seeding or direct Memories queries to
Story 10.8 acceptance.

## Story 11.15 cross-repository DCP verification lane

Run this opt-in local command from the runner's checkout. Set `DCP_CHECKOUT` to a clean Folders checkout
at the exact commit you want to qualify, with every owner declared in its root `.gitmodules` present,
clean and at the recorded gitlink. Do not initialize nested submodules. The runner may come from a different
revision, so the receipt hashes it separately from the source under test.

```bash
# Keep receipts outside both the source checkout and the disposable scratch directory.
DCP_RECEIPTS="$HOME/folders-verification-receipts"
mkdir -p "$DCP_RECEIPTS"
run-with-temp python3 -B tests/tools/run_dcp_verification_lane.py --repo "$DCP_CHECKOUT" \
  --aspire-bundle "$DCP_ASPIRE_BUNDLE" > "$DCP_RECEIPTS/story-11-15-receipt.json"
```

The runner verifies the root and owner pins, then materializes fresh detached copies of those commits
under its private temporary directory. It does not import untracked or ignored files from the input
checkout, fetch source, or build in place. It runs `ValidateFrontComposerEventStoreVersion` against the
pinned Builds catalog before checking local runtime prerequisites or attempting the Debug source build.
It builds Memories separately and builds the pinned Platform workload-binding provider. It then invokes
the two exact xUnit methods under separate Platform leases, even if the first scenario fails.

Use a Linux DCP-capable host with Python 3.11+, Git, the SDK selected by `global.json`, Aspire CLI,
Dapr CLI and native `daprd`, a local Docker daemon, Java 21+ JDK, Maven, OpenSSL and a valid local .NET
HTTPS development certificate. Set `DCP_ASPIRE_BUNDLE` to an already installed Aspire bundle directory
containing `dcp/dcp` and `dashboard/Aspire.Dashboard` (or its DLL). The runner passes that explicit path
to the SDK and does not let the build run `aspire setup`. Docker must
be able to run the declared images. Leave EventStore's sidecar HTTP port 3501 and Memories' sidecar ports
3502 (HTTP) and 50002 (gRPC) available, and allow enough inotify watches for the Dapr component copies. The lane
does not install or reconfigure these prerequisites.

The default and only current profile, `story-11.15-baseline`, runs the two Story 12.1 methods described
below. It uses real DCP/Dapr, Platform's run-owned Keycloak enrollment, and the fixture's private Redis
broker and state store. AppHost separately runs the human-JWT Keycloak and Memories vector and graph
stores. The durability fixture also starts a disposable Forgejo remote. The receipt separates their
declared references and input hashes from observed runtime values. In particular, the Aspire CLI
version is not the selected DCP version, and the
Dapr CLI, native `daprd` and control-plane declarations are separate. A tag or the hash of a component
source file is not an observed container image ID or a digest of a fixture-generated runtime component.

Exit zero requires both launchers to exit successfully, exactly one passing selected test in each fresh
xUnit report, and the required persisted-state milestones. The restart scenario also requires changed
launcher and managed process identities for Folders, both Workers and EventStore, with runtime bindings
to the fresh Debug hosts. The persisted state must be unchanged and the private data services are not
restart targets. The receipt does not measure continuous Redis process uptime. On every attempted run,
the runner verifies cleanup of its labeled fixture Redis and Forgejo, including after cancellation.
A blocked or failed lane returns nonzero and is not eligible as positive baseline evidence. Raw
child output, xUnit XML, private paths, and credentials are not retained in the receipt. At Folders
`7f3c2c4fb9bf85a1cdcf49abfa045bcbb1a0f05d`, the pinned FrontComposer target rejects Builds' EventStore
6.0.0 catalog. This cohort must report a preparation blocker, not a skipped or passing live run.

To add a story profile, review a fixed list of exact authenticated test methods, their prerequisite
inputs, and the assertions and safe output fields that substantiate each claim. Add that profile and
its receipt checks in the runner with synthetic failure and leakage regressions. Do not accept arbitrary
commands, caller-provided reports, prebuilt assemblies, or diagnostic output as live evidence.

Epic 4, 6, 10 and 12 owners may use this baseline for what it actually proves about the pinned local
cohort. They still need a successful live run of their own reviewed assertions to close their gates.
In particular, no seeded diagnostic can stand in for FR58, and a local durability pass does not qualify
a supported production deployment or close another story's acceptance.

## Story 13.4 readiness acceptance

Complete the [durability prerequisites](#durability-acceptance-prerequisites), including the
Memories build and workload provider. The local integration requires the updated
Platform issuer and consumer, the Tenants bootstrap maintenance hold,
the FrontComposer catalog check and the Memories server built with the
versioned health probe validator. The managed case also requires a clean
EventStore source revision matching the deployed gateway. Until the local
changes ship together, build the Memories server separately with the updated
validator. Use a disposable workspace with the clean EventStore revision
for the gateway, then place the independently built Memories server output
at its normal Debug location. Run each class under its own disposable enrollment.

```bash
run-with-temp pwsh tests/install-playwright.ps1 -Browser chromium
for scenario in ColdReadinessAcceptanceTests ReadinessAcceptanceTests; do
  if [ "$scenario" = ReadinessAcceptanceTests ]; then
    git -C references/Hexalith.EventStore diff --quiet HEAD -- src || exit 1
    export HEXALITH_FOLDERS_DISPOSABLE_WRITER_COMMIT=$(git -C references/Hexalith.EventStore rev-parse HEAD)
  fi
  HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION=true \
    run-with-temp python3 -B references/Hexalith.Platform/infrastructure/keycloak-workload-binding/run_owned.py \
    --owner disposable-folders-acceptance --lifetime-seconds 3600 -- \
    dotnet tests/Hexalith.Folders.AppHost.Tests/bin/Debug/net11.0/Hexalith.Folders.AppHost.Tests.dll \
    -class "Hexalith.Folders.AppHost.Tests.$scenario" -explicit on -noLogo -noColor || exit 1
done
```

Require one passing test per class with no skips. The cold-start case uses the human and
app-channel policies to observe a Tenants outage and recovery before a managed tenant exists.
A fresh store lacks the EventStore projection delivery v2 marker. Both backend probes must
keep returning 503 for EventStore throughout the outage and recovery. The UI must reject
anonymous readiness and serve liveness. After sign-in through Keycloak, Chromium must
receive 503 with a current Server observation from UI readiness. The cold case also verifies
that a foreign bearer cannot select the fixture tenant via a request header. It pauses only
the fixture's state store, checks that both backends report the store fault while liveness
responds, resumes storage and requires current store observations. It then replaces the hosts,
checks that their process identities changed, and repeats the protected probes through
the same operator session. While Server is stopped, UI readiness must distinguish loss
of contact from a current Server report of an unhealthy dependency. UI liveness must
remain available. Only Server may report a Memories observation. Managed-tenant denial
still requires the full case.

Both scenarios require HTTP 403 on GET `/ready` from Tenants and EventStore
and GET `/api/v1/health` from Memories for
an independent Worker without a readiness grant. The test uses proof Worker A
before replacement and proof Worker B afterward. Each has a separate app ID and
sidecar so earlier denials cannot trip the second caller's EventStore circuit
breaker. An outage or timeout fails the check. The test also repeats the
foreign-tenant check after replacement.

The managed case selects the verified run-owned `folders-bootstrap-v1` profile.
In addition to the ordinary grants, the disposable EventStore caller needs
actor-bound process callbacks to Tenants for the two platform domains. The
[owner inventory](../../references/Hexalith.Platform/src/Hexalith.Platform.Composition/PlatformWorkloadEnrollmentInventory.cs)
and issuer must agree on every binding. A profile string alone grants no authority.

When the Development catalog is selected, the Server maps the SDK's
POST `/process/authorize` under the existing process policy. The gateway
sends the human authority receipt before admission and supplies no actor
state. The Server checks current permission evidence against the independent
stream head. Execution repeats admission in the actor turn before handing
authority to the processor. The authorization callback makes no domain
change and returns no resource details.

Follow the [EventStore cutover procedure](../../references/Hexalith.EventStore/docs/operations/projection-delivery-v2-cutover.md)
only for the new, isolated Redis store. The fixture takes a native RDB backup before
starting the gateway and checks the backup in an isolated container. A real
Redis configuration store is scoped to the gateway. Tenants joins the catalog
and pauses its authenticated bootstrap command under the existing deadline.
The fixture matches the pause to the serving catalog attempt before requesting
activation. It releases that command only after verifying the marker and healthy
gateway readiness. Existing projection or retry state requires separate
maintenance. Never seed a marker or target a shared deployment.

The second case requires an operator session in Chromium, real Keycloak and
Forgejo, and separate disposable Redis instances for pub/sub and state. The fixture uses a
60-second observation lifetime. The broker pause alone cannot prevent EventStore's
durable activation worker from dispatching. Only the managed fixture sets the
worker retry interval to four minutes to keep the first retry outside the fault
window. It verifies the retained event exists and its checkpoint is still absent
before resuming delivery. Server and Workers then receive the same retained event
independently. On initial startup and after replacement a real folder creation
exercises the cold path before the next creation measures steady-state delivery.
The test starts an independent checkpoint observation as soon as the retained
event arrives, before either authenticated dispatch starts. It samples the selected
checkpoint once just after the 1000 ms C2 deadline, using the retained timestamp.
The sampled and final checkpoints must each match the event sequence and timestamp,
pass the domain integrity check and have the same digest. When the retained read
itself finishes late and the checkpoint is already visible, the test fails with
a missed sample. The broker could have delivered on time. An absent checkpoint
after the deadline proves a late delivery and fails the test. The driver records
the missed phase and requires both hosts to report lag while it continues the
other fault checks. A checkpoint present at the sample still requires both hosts
to report current projection evidence without lag. The HTTP completion measurement
excludes the independent sample wait.

A two-second delivery interruption must exceed the 1000 ms
lag limit while observations remain current. Tenants then stops and restarts during this lag.
A separate interruption longer than the observation lifetime must expire the previous
evidence before dispatch resumes. Duplicate delivery must preserve the stale
observation. A new on-time delivery must restore healthy Server and UI reports
before the separate Tenants outage. A Tenants outage during measured lag only
exercises the combined fault and cannot qualify the isolated outage. The test pauses
storage and requires recovery of the same processes before it replaces them.
After a restart or storage interruption the probes allow up to 15 seconds for the
interrupted dependency to reconnect, then require the full expected response.
The selected checkpoint must pass the domain
integrity check and match the original event sequence and timestamp. Its sequence,
event time and integrity digest must survive duplicate dispatch and
process replacement, even as the replacement processes report missing evidence. Only Server receives
the operator's provider validation. Workers must retain `provider_missing` after recovering the
other dependencies. Local results do not qualify the preproduction profile.

## Story 12.1 durable repository acceptance

`FolderDurabilityAcceptanceTests` creates a fresh `FolderDurabilityAcceptanceFixture` for each phase.
Run both phases with the [Story 11.15 lane](#story-1115-cross-repository-dcp-verification-lane).
Without opt-in the explicit tests are not selected by the normal test lane. The separate FR58 scenario
still has downstream prerequisites.

The EventStore Aspire helper uses Dapr HTTP port 3501 by default. For the separate manual scenarios,
`Folders__EventStoreDaprHttpPort` lets the helper use a free port without changing durability assertions
or request deadlines.

The fixture owns a random Redis container bound to a random loopback port, temporary Dapr component
copies, unique app IDs for every sidecar, a standalone actor namespace, and the AppHost it builds.
Dapr mDNS discovery uses app IDs independently of the actor namespace. The fixture rewrites copied
component scopes, ACL identities and resiliency app targets; it maps gateway domain registrations and
receiving JWT audiences to the generated IDs. Matching real workload audience scopes are registered
only in the disposable Keycloak realm. Other HTTP dependencies use model-discovered endpoints. It updates
component references and waits so every domain sidecar shares only that private store/broker. It snapshots
and restores process environment settings, serializes its collection, and removes only its own topology,
Redis container/anonymous volume and temporary files. It never flushes localhost:6379 or stops another
AppHost. Restart/failure controls target only resources from that model. The store remains alive during
host restarts and is deleted after the scenario, including failed runs.

Host replacement uses Aspire's canonical `stop` and `start` resource commands, waits for exit and
health separately, and requires each process ID to change. The disposable project resources set
`OTEL_EXPORTER_OTLP_TIMEOUT`, `OTEL_EXPORTER_OTLP_TRACES_TIMEOUT`,
`OTEL_EXPORTER_OTLP_METRICS_TIMEOUT` and `OTEL_EXPORTER_OTLP_LOGS_TIMEOUT` to `1000` milliseconds.
An earlier run's shutdown stack showed OTLP retry/export disposal outlasting DCP's process-stop
deadline when the optional telemetry receiver was unavailable. These fixture settings bound that
dependency; production exporter defaults and the durable store remain unchanged. A failed stop
command fails acceptance and cannot count as a completed restart.

The driver submits commands at least one second apart and polls status/derived reads at 500 ms, so
its internal actor fan-out stays under the existing consumer limiter. The limiter is unchanged.
Each ACL grant/revocation is a separate single-operation authenticated command.

Bootstrap authenticates against real Keycloak, invokes `BootstrapGlobalAdmin`, `CreateTenant` and
`AddUserToTenant`, and updates the disposable identity's tenant claims through Keycloak administration.
It registers the existing `tenants` and `permissions` mapper inputs as administrator-only managed profile
attributes, preserving the rest of the profile, and checks the resulting real JWT claim bindings. This uses
the [Keycloak user-profile Admin REST API](https://www.keycloak.org/docs-api/26.6.4/rest-api/).
The signed EventStore workload caller and the sidecar caller both use the generated EventStore app ID;
receiver allow-lists and `Authentication:HumanAuthorityReceipt:ExpectedWorkload` bind that exact ID.
The production receipt setting defaults to `eventstore`; blank/whitespace identities fail closed.
Receipt signatures, human bindings and generated authenticated app-channel tokens remain enforced.
Claims alone do not supply folder authority: accepted organization baseline/grant commands must populate
the durable authorization rows through authenticated Workers. Public v1 Folders creates enter EventStore
with its human-receipt checks. The public host relays the validated human bearer through its SDK gateway
client to `EventStore:Gateway:BaseAddress`, defaulting to Aspire discovery at `http://eventstore`.
Only catalogued public v1 mutation preflight uses human tenant/subject/action claims; `/process` still
requires the gateway-issued signed receipt. The test uses the existing deterministic v1 create actor identity to inspect
the matching retained stream; the public accepted response contains no folder identifier.

Both phases bootstrap real authority and create a folder through the public mutation route. The
restart/replay phase compares SDK read models and retained stream hashes across retries, conflicts and
host restarts. It projects complete prefixes from sequence zero using a real operation-scoped workload
token and passes unknown events and invalid payload versions only as replay inputs, never modifying
retained events. It then checks that a foreign tenant is denied and the persisted folder remains
unchanged. The denial/dependency phase checks the exact public problem code and category for
missing and revoked grants, foreign-tenant reads, malformed evidence and unavailable storage, and
checks that failed requests leave retained state unchanged. Corruption changes only a task-owned
derived permission row through the SDK with ETags and restores it in `finally`. The outage pauses only
the fixture's Redis and always resumes it. Both public paths must fetch uncached tenant authority
from that Redis before evaluating folder ACLs or submitting a command, so both must report
`tenant_projection_unavailable` for this fault. No authority is seeded or hand-published.

Workers allow one second for a concurrently delivered predecessor or conditional-write conflict to
complete, then reread and validate the row. Unsupported events, corrupt identities and replay conflicts
remain failures; an unresolved gap never advances the projection. This handles callback concurrency
without performing dead-letter or operator recovery.

Each phase emits compact `PASS` milestones and retained SHA-256 values. The shared runner publishes only
validated observations with their source and assembly bindings. An unobserved milestone stays open.
Passing source tests or topology health alone cannot close delivery acceptance. Supported-replica serialization and EventStore actor fault-injection checks remain the
accepted bounded conflict proof; this lane does not claim a live backend ETag race, broker repair or
downstream Stories 12.2–12.7 acceptance.

The [historical run records](../../_bmad-output/implementation-artifacts/evidence/story-12-1-durability-2026-10-17.json)
preserve the original 2026-10-17 matrix and its failed candidates. Use the shared Story 11.15 lane for current runs.
The [continuation record](../../_bmad-output/implementation-artifacts/evidence/story-12-1-durability-2026-10-17-continuation.json)
adds three zero-skip failures. One candidate reached all three changed-PID host replacements, unchanged
persisted organization/folder state and retained hashes, actor reconstruction, both zero-checkpoint folds,
and unknown/version-invalid replay rejection. It then exposed an incorrect test expectation: the foreign
JWT's absent local tenant context maps to v1 `404 / safe_not_found / not_found_to_caller`. The driver now
asserts that exact canonical denial and immediately rechecks persisted folder contents and retained hashes.
Malformed evidence, storage failure and revocation remain unobserved in this continuation.

Two independent prerequisites remain open. Shared-host inotify limits changed externally between
1,048,576 and 2,097,152; both the first and final attempts lost all six sidecar directory watchers to
ENOSPC. Available `/tmp` bytes and inodes did not indicate disk exhaustion. The merged current main
(`01f9ad73f25786c8e24fddedddd71ce619c3d8b6`) also fails its source build with 11 owner-read query API
errors against the unchanged EventStore pin `77d9af18a54d92506e310fe5a45021a395e66f60`.
`VerifiedQueryCaller` and `QueryEnvelope.CallerAuthority` belong to that separate integration failure.
This continuation preserved the separately owned owner-read integration and dependency pins; its owner
must resolve that build prerequisite. Shared processes and host limits were left untouched. Stable host
capacity and an owner-resolved current-main build are needed for fresh delivery acceptance.

The corrected test built in a disposable detached checkout at
`a907971e6ae38d8fc548b429e772e858780e9cef`, with only this acceptance-test correction overlaid.
Only root-declared dependency directories were linked for component/data discovery. The project graph
used canonical dependency roots to avoid restoring the same project under both linked and real paths.
The full command history is in the continuation record. These source roots and class-based launch
describe the historical run only:

```bash
export UseHexalithProjectReferences=true
export HexalithCommonsRoot=/home/administrator/projects/hexalith/folders/references/Hexalith.Commons
export HexalithEventStoreRoot=/home/administrator/projects/hexalith/folders/references/Hexalith.EventStore
export HexalithTenantsRoot=/home/administrator/projects/hexalith/folders/references/Hexalith.Tenants
export HexalithMemoriesRoot=/home/administrator/projects/hexalith/folders/references/Hexalith.Memories
export HexalithFrontComposerRoot=/home/administrator/projects/hexalith/folders/references/Hexalith.FrontComposer
dotnet restore tests/Hexalith.Folders.AppHost.Tests/Hexalith.Folders.AppHost.Tests.csproj -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:NuGetAudit=false -m:1 -nr:false -v:q
dotnet build tests/Hexalith.Folders.AppHost.Tests/Hexalith.Folders.AppHost.Tests.csproj -c Debug --no-restore -p:UseHexalithProjectReferences=true -m:1 -nr:false -p:UseSharedCompilation=false -v:q
HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION=true dotnet tests/Hexalith.Folders.AppHost.Tests/bin/Debug/net11.0/Hexalith.Folders.AppHost.Tests.dll -class Hexalith.Folders.AppHost.Tests.FolderDurabilityAcceptanceTests -explicit on -showLiveOutput
```

The focused restore and build passed with zero warnings/errors; the corrected isolated live run failed
initialization with zero skips when host capacity regressed. The record binds expanded commands, source
and assembly SHA-256 values, each failed candidate, and task-owned resource cleanup. An isolated build
does not establish that merged current main builds, and partial milestones do not close the full matrix.

The [2026-10-18 current-main continuation](../../_bmad-output/implementation-artifacts/evidence/story-12-1-durability-2026-10-18-continuation.json)
reconfirmed the separate owner-read query API build failure: focused source restore passed, while the
AppHost-test build ended with 11 errors against the unchanged EventStore pin. Only 33 of 1,048,576
same-user inotify watches were free before a live launch. No current-main acceptance assembly or full
matrix result was produced in that continuation.

The [2026-10-18 completion record](../../_bmad-output/implementation-artifacts/evidence/story-12-1-durability-2026-10-18-complete.json)
binds current Folders `main` source and the qualified EventStore query-authority revision. A user namespace
alone did not provide stable inotify capacity: a later run lost all six Dapr watchers. The passing run used
a dedicated real UID with a private home and a private mount namespace for Aspire's executable NuGet tool.
The record contains the exact setup, launch, failure and cleanup commands. Do not count a run that fails
fixture initialization. The complete class passed 1/1 with zero failures/skips under the dedicated UID;
persisted state, restart, replay, denial and private-storage failure rows all ran. The private home,
Redis container, topology and copied components were removed. The host-wide watch limit and unrelated
processes were unchanged.

## Story 12.2 operational projection acceptance

Follow the [durability acceptance prerequisites](#durability-acceptance-prerequisites), then run:

```bash
HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION=true \
  run-with-temp python3 -B references/Hexalith.Platform/infrastructure/keycloak-workload-binding/run_owned.py \
  --owner disposable-folders-acceptance --lifetime-seconds 900 -- \
  dotnet tests/Hexalith.Folders.AppHost.Tests/bin/Debug/net11.0/Hexalith.Folders.AppHost.Tests.dll \
  -class Hexalith.Folders.AppHost.Tests.OperationalStatusDurabilityAcceptanceTests -explicit on -showLiveOutput
```

The scenario owns a fresh managed tenant, private Redis state and a disposable supported Forgejo 16.0.3
HTTPS remote. It creates its private provider credential, scopes the Dapr secret component to Folders,
and supplies private CA trust to the real provider client. Docker must have the configured Forgejo image
available. Provider status comes from authenticated remote observations; startup health supplies no
provider-success evidence. No provider credentials or protected payloads belong in evidence files.

Public commands configure and bind the remote, prepare and lock a metadata workspace, then explicitly
release it cleanly. Host profiles keep repository/ref locators private. Retained bindings contain opaque
policy/profile references and an exact configuration digest; private resolution requires a current source
head and a matching immutable profile snapshot. Changing a private target under an existing reference
fails closed. The fixture checks locator sentinels are absent from retained binding and projection bytes.
The v1 task-status query supplies `?folderId=...` as a target hint and retains its
`read_task_status` identity claim; the existing folder `read_metadata` grant supplies folder authority.
Missing scope fails closed before task lookup. Provider configuration retains rejection positions and
is rebuilt from its complete source prefix. Existing legacy projection responses remain compatible;
operational rebuild also runs through the SDK-owned selective named mapper.

Stage-five historical qualification passed 3,908 component cases and one real-provider scenario
with zero live failures/skips in 311.385 seconds. That run selected the mapper from EventStore source
commit `d4d05f871991ec2af305267f59dcefeae3f127ed` while the Folders gitlink recorded
`84bb115a0ced2497ca4315644a677b273cb44edf`.

The published `Hexalith.EventStore.DomainService` 5.8.0 package exposes
`MapEventStoreDomainProjectionEndpoints`. The 2026-11-30 Release CI solution build passed using the
published EventStore 5.8.0 packages selected by Builds. [Package qualification evidence](../../_bmad-output/implementation-artifacts/evidence/story-12-2-current-qualification-20261130.json)

The checks require stored lifecycle/lock/workspace/cleanup/task/commit metadata, changed host PIDs,
retained terminal `ready`, equivalent release replay and denial of a later non-replay write. The ordinary
write lane starts two additional actual Workers with distinct PIDs and a shared fresh fixture-owned
derived-state prefix. Authenticated deliveries overlap at every original retained source position and
both processes must acknowledge exact selected-generation convergence. Their sidecars deny automatic
pubsub subscriptions through [Dapr subscriptionScopes](https://docs.dapr.io/developing-applications/building-blocks/pubsub/pubsub-scopes/),
keeping that namespace fresh until explicit delivery. Production source, actor state, and SDK receipts
remain intact. This lane is separate from production-state restart and complete-source rebuild.

The interruption lane seals a private SDK streamed generation before promotion, replaces the real
Folders, Workers and EventStore process identities, then resumes the same SDK session and verifies
authenticated ordinary replay. Component tests additionally cover install, commit, compaction and
receipt faults. Missing or damaged derived history requires complete current source rebuild; isolated
redelivery cannot restore history already acknowledged by the retained operational journal.

Live acceptance inspects actual Redis TTLs of SDK-selected lifecycle, workspace and task rows after
ordinary writes and after complete-source rebuild, requiring the configured 400-day TTL. Timestamp
mutation checks prove full-row integrity failure and are separate from retention evidence. Component
tests use a controlled clock to prove validity immediately before 400 days and expiry at the boundary.
Authenticated positive control/read polling uses a shared 75-second retry deadline for HTTP 503/429;
event/command-status polling has a 90-second total deadline. Mutations retry HTTP 429 and only explicit
retryable admission or precondition-evidence 503 responses. Every retry preserves the original body
bytes, method, idempotency key, task and correlation. For mutations, business/provider outcomes,
authorization failures and permanent errors remain immediate failures. Deliberate unavailable/corrupt-state
assertions bypass retries. A timeout cannot count as acceptance; production rate/admission settings remain unchanged.
Each SDK shared rebuild action retains its exact serialized body, identity and headers while resuming
`Retryable` outcomes, or `Indeterminate` with `projection_handler_failure`, under that same 75-second total deadline,
including HTTP retries and pauses. `Failed`, other indeterminate reasons and malformed outcomes stop
immediately. Only `Completed`/`AlreadyCompleted` advances the fixture; exhaustion reports the last reason
and fails the lane. The live source-head timeout and prior deterministic SDK defect remain failed
diagnostic attempts; bounded resume does not replace the final persisted-view/source-hash assertions.
Positive folder workflow transitions first observe allowed, nonstale public permission evidence and
matching retained-source, ACL and operational checkpoint watermarks. Preparation also requires the
public workspace state `ready` after `WorkspacePrepared` before lock submission. These read-only barriers expose subscriber
lag; they do not retry nonretryable `folder_acl_stale` mutation decisions or repair a command interrupted
after persistence. Attempt 11's post-persistence authority throttle remains a failed diagnostic incident.
Repeated empty-checkpoint rebuilds, unsupported versions, corrupt evidence,
foreign tenants and unavailable storage preserve retained source hashes. Only task-owned derived state
is erased or corrupted; retained events and legal-hold/cleanup ownership remain unchanged. Acceptance
composition filters the Forgejo HTTP transport category so final evidence excludes private target URLs;
this does not qualify general production confidentiality/redaction, which remains Story 12.7. Opted-in
initialization failure is a failure, and a positive acceptance run requires zero skips. The exact verified
commands and boundaries are recorded in
[`story-12-2-durability.json`](../../_bmad-output/implementation-artifacts/evidence/story-12-2-durability.json).

## Story 12.2 round-four qualification

Workers is the sole live operational-status writer. The per-command legacy `/project` route returns
its existing body without operational writes or shared rebuild sessions. Bootstrap and repair use the
SDK-owned named `/project/rebuild/shared/v1` transport with Begin/Abort/Verify and a sealed source capture.
The fixture records successful command-acknowledgement, Workers callback, and public status-read
wall-clock p50/p95 with sample counts. The SM4 p95 comparisons are 1,000 ms for acknowledgement and
500 ms for status; Workers uses the 1,000 ms delivery comparison as an operational diagnostic.
Over-budget observations remain open findings rather than changing the implementation or budgets.
The command samples exclude the fixture's intentional one-second pacing delay; retries during a request
are included. These disposable-topology observations do not qualify a production capacity envelope.

Stage six records 4,193 final-source component passes (two existing optional Domain skips) and
a strict real-provider live pass (1/1, zero failures/skips, 299.439 seconds). Revocation is observed
with the same leased credential before requiring HTTP 403 and retained permission rejection.
The final p95 acknowledgement observation is 31,330.090 ms across nine successful requests, including
request retries, above the 1,000 ms SM4 budget; it remains open. Workers callback p95 is 452.781 ms
(26 samples) and status-read p95 is 45.861 ms (12 samples). Full acceptance also remains open for
SDK owner history beyond 10,000 positions, source-deadline expiry after delayed staging/recovery, and
retry/Abort reconciliation of an interrupted retained scratch batch. These diagnostics do not change
the SDK protocol or qualify the still-blocked Release/package consumption lane.


## Approved SDK expiry and scratch-recovery consumption

The 2026-10-20 approved EventStore follow-up adds immutable `ExpiresAtUtc` operations. Folders now
supplies each row's original source time plus 400 days, preserving that deadline through named
staging and recovery. The bounded checkpoint remains non-expiring. New consumer regressions require
physical absence after a delayed staged commit and prove same-action retry or Abort of an interrupted
scratch batch, followed by a fresh named rebuild. The SDK's separate real-Dapr qualification covers
remaining physical TTL, inclusive reads, expired-row deletion and replaced client/store/coordinator
instances. Legacy relative-TTL manifests keep their original semantics; no missing historical deadline
is inferred.

Source consumption does not publish packages or alter the recorded submodule pin. Histories above
10,000 positions, package/PD10 requalification, acknowledgement performance and independent review
retain their existing acceptance dispositions. Earlier stages above remain evidence for their exact source.
