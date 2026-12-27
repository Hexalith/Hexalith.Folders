# Production Observability and Alerts

Story 7.12 wires production observability for the Folders services: OpenTelemetry export of all three
signal families (traces, metrics, logs), real liveness/readiness health endpoints, and the five
alert-worthy operational signals — all metadata-only and observe-only.

## Local validation

Run the focused gate from the repository root:

```text
pwsh ./tests/tools/run-production-observability-gates.ps1
```

The gate builds the Contracts test project, runs `ProductionObservabilityConformanceTests`
through Microsoft.Testing.Platform, and verifies the required test results in the xUnit TRX report.
It writes a metadata-only summary to `_bmad-output/gates/production-observability/latest.json`.
Pass `-SkipRestoreBuild` (alias `-NoRestore`) when the shared restore/build lane already ran.

If submodule working trees are missing, initialize only the root-level modules:

```text
git submodule update --init --checkout references/Hexalith.AI.Tools references/Hexalith.Builds references/Hexalith.Commons references/Hexalith.EventStore references/Hexalith.FrontComposer references/Hexalith.Memories references/Hexalith.PolymorphicSerializations references/Hexalith.Tenants
```

Do not initialize nested submodules.

## Exporter intent

- OpenTelemetry exports traces, metrics, and logs to OTLP, gated on the standard
  `OTEL_EXPORTER_OTLP_ENDPOINT` environment seam, so production backends (Jaeger, Tempo, Application
  Insights, Datadog) stay pluggable and vendor-neutral. No vendor-specific SDK is wired.
- The sanitized exporter, health-probe, and alert-rule intent lives in
  `deploy/observability/production/observability.yaml` with templated placeholders only — no real
  endpoints, tokens, credentials, production URLs, or vendor account identifiers.

## Health intent

- Server probes use `/alive` (anonymous liveness), `/health` (anonymous liveness compatibility alias), and `/ready` (protected by the named human authentication policy) through the actual server pipeline via `FoldersProbeEndpoints`. Legacy `/health/live` and `/health/ready` compatibility routes are retired (HTTP 404).
- Workers consume `Hexalith.Commons.ServiceDefaults` and expose `/alive` (anonymous liveness) and `/health` (anonymous liveness compatibility alias) on public port `8080`, while confining `/ready`, `/`, `/maintenance/folder-permissions/reset`, and Dapr callbacks (protected by the sidecar channel policy) strictly to the loopback app-channel port (`8081`) through `FoldersProbeEndpoints`; legacy `/health/live` and `/health/ready` routes are retired (HTTP 404).
- UI exposes anonymous `/alive` for Aspire and protected `/ready` for a signed-in operator. It uses the saved session and approved authenticated transport to read Server readiness. Never configure unattended UI readiness or follow redirects. An absent or denied session returns 401 without dependency details.

By default, readiness returns `Healthy`, `Degraded` or `Unhealthy` as plain text. Request
`application/json` for `status`, an array of bounded `reasons` and per-dependency `freshness` categories.
The UI exposes only the Server outcome. Host probes never query tenant resources. Use authorized
console diagnostics separately for tenant-specific investigation.

Server and Workers check the Dapr sidecar, SDK state store and EventStore on every request.
Unavailability returns 503, as does inactive Server catalog authority. Tenants unavailability,
Server Memories degradation, missing or stale authorized provider evidence and excessive
projection lag return degraded-but-serving (200) unless a critical dependency also fails.
Reasons accumulate, so `tenants_unavailable` and `projection_lag` can occur together. Each
host observes only its own authorized provider activity. A current observation supplies
evidence of recent activity and cannot certify other bindings. No probe contacts a provider.

Keep readiness routes out of caches. For upstream HTTP 200 responses, the backends treat
any `Age` header, even zero seconds, as stale. The UI rejects a cached Server report with
`server_invalid`. For EventStore and Tenants, JSON health reports must have exactly one
nonempty collection (`entries` or `results`) with named checks and a consistent overall status.
Server accepts Memories health only as a version 1 JSON report with nonempty `entries`.
Plain text, empty checks and conflicting success reports produce `memories_invalid`.
No entry names or descriptions are forwarded.

C2 lag starts at retained persistence time and ends when the delivery's durable checkpoint is
visible. Lag above 1000 ms degrades readiness, including outstanding writes. Idle periods expire
the observation independently of measured lag. Duplicate delivery cannot extend freshness.
A late completion on an older stream still counts toward the lag limit even if a newer
stream finished first. A newer durable commit can clear the lag. Future timestamps are
reported separately from outstanding lag. Projection and provider observations start missing after restart. Configure
`Folders:Readiness:ObservationLifetimeSeconds` from 1 through 3600 seconds (default 30).
Probe calls have a two-second dependency budget and SDK checks have a three-second ceiling.
Expired SDK checks report `state_store_timeout` or `catalog_timeout`. Failures before the deadline
report `state_store_unavailable` or `catalog_unavailable`.
Use `/alive` independently while investigating failures. Release qualification requires
separate preproduction evidence.

A fresh EventStore without the [projection delivery v2 cutover](../../references/Hexalith.EventStore/docs/operations/projection-delivery-v2-cutover.md)
is unready. Folders propagates that failure. Readiness never activates the writer protocol.
The SDK's development catalog admits exact GET `/ready` calls to EventStore and Tenants.
The local development integration also requires Memories to observe its anonymous
`/api/v1/health` endpoint and the catalog to verify that observation against the
declared GET from Server. A missing, ambiguous or mismatched observation blocks
catalog activation. Workers have no grant to this endpoint. Use matched builds of
the source dependencies when testing these local changes.

## Alert intent

| Signal | Severity | Threshold source | Owning component |
|---|---|---|---|
| projection_lag | warning | docs/exit-criteria/c2-freshness.md (1000 ms) | folders-server |
| dead_letter_depth | warning | architecture I-7 | folders-workers |
| provider_failure | error | architecture I-7 | folders-workers |
| stale_lock | warning | architecture process patterns | folders-server |
| cleanup_failure | error | PRD cleanup observability | folders-workers |

Each signal is emitted through the single existing `Hexalith.Folders.Observability` Meter with bounded
labels and presence booleans only. Alert rules are expressed as intent; live alert firing against a real
backend is reference-pending (`reference_pending_story_7_12`) outside this repository per the ops runbook.

## Metadata-only policy

All telemetry, manifests, reports, docs, and gate diagnostics stay metadata-only: no secrets, tokens,
credentials, file contents, diffs, provider payloads, host-absolute paths, production URLs,
environment dumps, stack traces, or tenant data beyond synthetic ordinal identifiers. Metric and trace
labels carry bounded enum categories and presence booleans only — never raw tenant, folder, workspace,
provider, correlation, or task identifiers — and OpenTelemetry baggage stays empty.

## Reviewer handoff

A reviewer validating this story should: run the local validation command above; confirm
`_bmad-output/gates/production-observability/latest.json` reports `status: passed` with
`diagnostic_policy: metadata-only`; confirm the production manifest, ServiceDefaults wiring, and the
governance C2 row stay synchronized with `deploy/observability/production/observability.yaml`; and confirm
no live endpoints, tokens, or backend assertions were introduced. Production alert backends and dashboards are
owned by the operations runbook outside this repository.

## Rerun rules

Use these rerun rules to decide when to rerun the gate:

- Rerun the gate after any change to the observability manifest, the ServiceDefaults exporter/health
  wiring, the operational-signal instruments, the dead-letter topic declaration, or the governance C2 row.
- The static gate runs in the `contract-spine` CI lane and through the baseline CI Contracts.Tests filter;
  it must not be promoted to a new top-level `ci.yml` lane, to `release.yml`, or to scheduled
  workflows unless a live exporter/alert smoke is explicitly added.
- CI checkout keeps `submodules: false`; the gate never performs network calls, provider credentials
  resolution, or nested submodule initialization.

## Authenticated health aliases

Only exact `/health` and `/alive` probes allow anonymous access on public port `8080`. Server `/ready` and `/` require the named human authentication policy on public port `8080`. Workers `/ready`, `/`, and `/maintenance/folder-permissions/reset` require validation by the receiver application channel (`APP_API_TOKEN`) and are confined to loopback port `8081` (HTTP 404 on public port `8080`). Legacy `/health/live` and `/health/ready` routes are retired and return HTTP 404; probe suffixes, non-GET probe requests, body-bearing probe requests, and unclassified endpoints stay denied. On UI only `/alive` is anonymous.
