---
ticket: '6'
created: '2026-12-17'
status: in-review
review: quick
review_source: pinned
lenses_ran: [quick]
baseline_revision: '75342a54011f8f8ba99233d3da3db410c17a18c5'
route: full
route_source: pinned
risk: high
last_completed_task: 8
context:
  - _bmad-output/initiative-folders/tickets/epic-security-and-operational-hardening/epic-security-and-operational-hardening.md
  - _bmad-output/initiative-folders/tickets/epic-security-and-operational-hardening/tickets/tickets.toml
  - _bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md
  - _bmad-output/planning-artifacts/architecture.md
  - _bmad-output/planning-artifacts/architecture/architecture-folders-2026-07-19/reviews/review-security-2026-09-16.md
  - docs/exit-criteria/c4-input-limits.md
  - docs/operations/canonical-error-catalog.md
  - docs/operations/audit-and-redaction.md
  - docs/operations/provider-integration-and-testing.md
  - docs/operations/workspace-content-authority.md
  - docs/contract/safety-invariant-ci-gates.md
  - docs/contract/security-redaction-ci-gates.md
  - docs/contract/provider-compatibility-catalog.md
  - tests/fixtures/audit-leakage-corpus.json
  - tests/fixtures/safety-channel-inventory.json
  - scripts/generate-pd10-v2-conformance-set.py
---

<frozen-after-approval>

## Goal & Acceptance Criteria

Implement **Story 13.6: Rate limiting, timeouts, body caps, and sensitive-value filter convergence** across all Hexalith.Folders runtime hosts (`Server`, `Workers`, `UI`, `EventStore` parity), client/agent transports (`Client`, `Cli`, `Mcp`), outbound provider adapters (`Forgejo`, `GitHub`), and telemetry/audit/error/logging channels.

1. **AC1 — Host & Channel Convergence:** REST, worker callbacks, UI backend calls, CLI/MCP transports, logs, audit records, diagnostics, and ProblemDetails/error surfaces enforce production rate limits, operation timeouts, slow-body/header protections, request/body caps, and one converged sensitive-value filter (`HXF-SEC-005`, `HXF-SEC-006`). Excess work is rejected with stable safe results before expensive, provider, or content side effects; cancellation propagates cleanly; every output channel redacts `tests/fixtures/audit-leakage-corpus.json`; and evidence covers below-limit, at-limit, above-limit, burst/concurrency, slow-body, cancellation/timeout, wrong-tenant denial, filter false-positive/negative, encoding/normalization, and deployed-host behavior without weakening C4 or canonical error semantics.
2. **AC2 — Provider I-8, Content Neutralization (`NFR78`), and Chaos Gates:** I-8 per-tenant and global provider token buckets enforce bounded pre-dispatch retry/backoff/jitter (never silently retrying post-dispatch mutations); a bounded synthetic 429 storm proves bounded queueing/concurrency and emits timely C12 drift telemetry via `FolderTelemetryEmitter`; untrusted repository/workspace content cannot control commands, escape paths, inject templates, or render active payloads across Server/Workers/UI/CLI/MCP; and provider rate-limit chaos plus content-neutralization policy become active automated gates.

**Traces:** `R1, R2, R3, R4, R5, R6, R7, R8, R9, R10, R11, R12, R13`; `FR33-FR35, FR38, FR55`; `NFR1, NFR2, NFR4, NFR5, NFR25-NFR36, NFR52, NFR58, NFR70, NFR71, NFR73, NFR78, NFR84`; `HXF-SEC-005`, `HXF-SEC-006`, `SEC-10`, `SEC-12`, `I-8`, `C4`, `C12`, `C13`, `D-9`.

**Always:**
- Keep ONE canonical sensitive-value detection and redaction implementation shared across `Contracts`, `Folders`, `EventStoreExtensions`, `Server`, `Workers`, `Client`, `Cli`, `Mcp`, `UI`, and `ServiceDefaults`; never duplicate divergent token/regex lists.
- Keep `OperationsAuditDocsConformanceTests` invariants intact: zero types/strings named `SensitiveMetadataClassifier` or `RedactingFormatter` in `src/`.
- Key ingress rate-limit partitions exclusively on verified `(Exempt[/health,/alive,/ready], TenantId, ActorId)` (SEC-10) — never unverified request headers, query parameters, or target resource IDs (C13 anti-enumeration).
- Enforce Kestrel body/header/data-rate limits, buffering caps, rate limiters, and timeouts BEFORE deserialization, domain invocation, or provider I/O; never catch `OperationCanceledException` without `when (cancellationToken.IsCancellationRequested)` on server endpoints.
- Keep provider I-8 retries strictly pre-dispatch (read/discovery/pre-send); preserve `unknown_provider_outcome` / `reconciliation_required` after ambiguous mutation dispatch.
- Keep logs, traces, metrics, ProblemDetails, diagnostics, CLI stderr, MCP results, and UI links strictly metadata-only.
- Maintain `tests/fixtures/scaffold-project-references.xml` edges, `V1Only` (`A-11`) production isolation, and update `scripts/pd10-v2-story-owned-paths.txt` + `story-12-2-v2-source-requalification-pending-2026-11-12.yaml` for any new `.cs`/`.csproj` under `scripts/pd10-v2-coverage-roots.txt`.

**Never:**
- Weaken C4 limits (`262,144` B inline/range, `1,048,576` B stream/response budget, `65,536` B metadata JSON limit) or canonical ProblemDetails metadata-only rules.
- Implement sibling Epic 13 scope belonging to `13.1` (SSRF IP guard), `13.2` (fallback authz / loopback port / `APP_API_TOKEN`), `13.3` (`0600` credential files), `13.4` (readiness payload schema), `13.5` (alert rule manifests / production Dapr broker/statestore), `13.7` (Kubernetes preprod manifests / replica floor / backup drill), or `12.7` (PD8 HMAC event-write tokenization).
- Modify immutable PD10 baselines, `planning-story-manifest.yaml`, `sprint-status.yaml`, or `references/*` submodules.

## Input/Output & Behavior Matrix

| Case | Condition | Expected Behavior |
|---|---|---|
| 1. Below / At limit | `When` verified tenant/actor rate count, request bytes, and duration are `<=` configured ceilings | Request executes normally through REST, Workers, UI, Client/CLI/MCP; correlation headers and canonical success/C4 payloads preserved. |
| 2. Above ingress rate limit | `When` verified `(TenantId, ActorId)` or global concurrency exceeds Server/Workers/UI limit | Request rejected at middleware (`429`, `Retry-After`) before handler/provider/Dapr dispatch; safe canonical ProblemDetails emitted; CLI/MCP map retryable failure without raw body leakage. |
| 3. Request body / response cap exceeded | `When` request payload exceeds ordinary JSON cap (`65,536` B default) or D-9 upload/Dapr cap (`524,288` / `1,048,576` B) or `ReadAsStringAsync` buffer exceeds cap | Rejected pre-deserialization (`413`) with zero domain/provider execution; CLI/MCP pre-flight checks reject oversized inputs locally; HTTP clients cap response buffering (`1,048,576` B). |
| 4. Burst & global concurrency spike | `When` concurrent requests spike past partition/global worker cap | Bounded queue / `QueueLimit` sheds excess with `429`/`503` without thread starvation or memory growth; unrelated tenants stay isolated. |
| 5. Slow-body & slow-header (`Slowloris`) | `When` TCP client stalls request headers past `RequestHeadersTimeout` or trickles body below `MinRequestBodyDataRate` | Kestrel terminates slow connection (`408`) before application handler allocation/execution. |
| 6. Operation timeout & caller cancel | `When` caller cancels request/stdin OR operation exceeds timeout ceiling (`Server` request timeout / `HttpClient` connect+request timeout) | CancellationToken aborts downstream Dapr/provider/git work cleanly (`when (ct.IsCancellationRequested)`), avoiding unhandled `500`; `408` / CLI timeout / MCP timeout emitted cleanly. |
| 7. Wrong-tenant / unauthenticated denial | `When` wrong-tenant or unauthenticated caller hits protected endpoint including under ingress load | AuthN (`401`) and safe tenant denial (`404` / no existence reveal) preserve C13 parity; rate-limit keys never reveal missing IDs across tenants. |
| 8. Converged filter: false-negative / encoding / normalization | `When` payload contains `AKIA`/`ASIA`, `glpat-`, `ghp_`, JWT, PEM, Bearer/Basic, URL-creds, conn strings, diffs, OR URL `%XX`, Base64, JSON `\uXXXX`/`\/`, NFD/NFKC/zero-width variants | All output channels (REST, audit, diagnostics, Workers, UI, CLI, MCP, logs, telemetry, errors) detect and redact every vector matching `tests/fixtures/audit-leakage-corpus.json`. |
| 9. Converged filter: false-positive guard | `When` payload contains safe correlation/resource IDs, dotted names (`folder.task.v1`, `1.2.3.4`), or metadata enum names (`provider_rate_limited`) | Benign metadata passes uncorrupted across diagnostic/error/audit channels. |
| 10. I-8 provider buckets, pre-dispatch retry & 429 storm | `When` outbound Forgejo/GitHub calls execute OR synthetic 429 storm exhausts buckets | Tenant bucket then global bucket meter outbound calls; pre-dispatch read/discovery 429 retries bounded backoff+jitter (`RetryAfter` clamped) while post-dispatch mutations fail closed (`unknown_provider_outcome`); storm bounds queue and emits C12 drift signal. |
| 11. Untrusted content neutralization (`NFR78`) | `When` repo/workspace names, paths, annotations, or UI route params contain shell metacharacters, `..`/symlink/ADS traversal, `{{...}}`/`${...}`, or `<script>`/`javascript:` | Command transport never invokes a shell; paths blocked cleanly; templates never evaluate; Blazor UI encodes markup and `Uri.EscapeDataString`-escapes `FolderId`/`Folder` in `href`. |

## Approved Decisions (Jerome, 2026-12-18)

1. **Q1 — Canonical ProblemDetails Mapping for Ingress `429` / `408` / `413` (Option A):** Preserve the closed 48-category PD10-v2 contract/OpenAPI freeze and map ingress rejections to existing closed ProblemDetails tuples + RFC headers (`429 + Retry-After` -> `(429, provider_rate_limited, provider_rate_limited, retryable: true, retry, visibility: redacted)`, slow-body/global timeout -> `(408, query_timeout, query_timeout, retryable: true, revise_request, visibility: redacted)`, pre-handler body cap -> `(413, input_limit_exceeded, c4_input_limit_exceeded, retryable: false, revise_request, visibility: redacted)`).
2. **Q2 — Confirmed Numeric Production Defaults (`IOptions`):**
   - **Body caps:** Ordinary JSON Server & UI endpoints `65,536` B (64 KiB) default, overridden per-route to `524,288` B (`PutFileInline` base64 JSON) and `1,048,576` B (D-9 streaming & Workers `/events` CloudEvent envelope); HTTP client response cap `1,048,576` B.
   - **Timeouts & Slow-Body:** Server global request timeout `30s` (overrideable per long git/stream route if needed), Kestrel `RequestHeadersTimeout = 10s`, `KeepAliveTimeout = 60s`, `MinRequestBodyDataRate = 240 B/s` (`5s` grace); HTTP clients `ConnectTimeout = 5s`, request timeout `30s`.
   - **Ingress rate limits:** Server `1,000 req / 60s` sliding window per verified `(TenantId, ActorId)` + concurrency cap `100` (`QueueLimit = 0`); Workers `200 req / 10s` + concurrency `32`; UI `300 req / 60s` per verified user/circuit.
   - **I-8 Provider Buckets & C12 Drift Signal:** Per-tenant token bucket `30` burst / `30 per 60s`, global reconciliation bucket `60` burst / `60 per 60s`, max `3` pre-dispatch retries (exponential backoff + jitter, inline `RetryAfter` wait cap `<= 10s` else fail cleanly), and C12 drift telemetry emitted after `>= 5` consecutive 429s or `> 20%` 429 ratio in a `60s` window (min `10` requests).
3. **Q3 — Boundary of Deployed-Host Evidence vs. Held Story 13.7 (Option A):** Deliver deployed-host evidence by booting real compiled Release host processes (`Server`, `Workers`, `UI`, `EventStore`) over real loopback TCP sockets plus real `Cli`/`Mcp` subprocess stdio pipelines to exercise Slowloris sockets, burst storms, timeouts, wrong-tenant denial, encoding/filter checks, 429 chaos, and content neutralization — keeping Kubernetes `preprod` cluster deployment in Story 13.7.

</frozen-after-approval>

## Code Map

- **Sensitive-Value Filter & Diagnostic Channels:**
  - `src/Hexalith.Folders.Contracts/Projections/Audit/ProviderCredentialShape.cs` (`ProviderCredentialShape`), `src/Hexalith.Folders.Contracts/Aggregates/Organization/OrganizationProviderBindingSecretDetector.cs` (`OrganizationProviderBindingSecretDetector`)
  - `src/Hexalith.Folders/Observability/FolderAuditSanitizer.cs` (`FolderAuditSanitizer`), `FolderTelemetryEmitter.cs` (`FolderTelemetryEmitter`)
  - `src/Hexalith.Folders.EventStoreExtensions/DecoratedCommandContentEvidence.cs`, `src/Hexalith.Folders/Aggregates/Folder/{FolderCommandValidator.cs,RepositoryBindingReplayed.cs,RepositoryBindingService.cs}`
  - `src/Hexalith.Folders.Server/FolderSensitiveDiagnosticDetector.cs`, `FolderAuditEndpointFilter.cs`, `FolderProblemDetailsFactory.cs`, `AuditEndpoints.cs`, `ProviderReadinessEndpoints.cs`, `FoldersDomainServiceEndpoints.cs`
  - `src/Hexalith.Folders/Queries/OpsConsole/TenantScopedDiagnosticsQueryHandler.cs` & `FolderScopedDiagnosticsQueryHandler.cs`, `Queries/Audit/AuditTrailQueryHandler.cs`, `Queries/FileContext/WorkspaceFileContextQueryHandler.cs`, `Queries/ContextSearch/ContextSearchQueryHandler.cs`
  - `src/Hexalith.Folders/Queries/ProviderReadiness/ProviderReadinessValidationService.cs`, `InMemoryProviderReadinessEvidenceStore.cs`, `Providers/Abstractions/ProviderCapabilityProfileFactory.cs`, `Providers/Forgejo/ForgejoSafeTargetFingerprint.cs`, `Providers/GitHub/GitHubSafeTargetFingerprint.cs`
  - `src/shared/AdapterCore/MetadataOnlyJson.cs`, `src/Hexalith.Folders.Cli/Infrastructure/MetadataOnlyJson.cs`, `src/Hexalith.Folders.Mcp/Infrastructure/MetadataOnlyJson.cs`
- **Host Limits, Rate Limiting, Timeouts & Transports:**
  - `src/Hexalith.Folders.EventStore/Program.cs` & `appsettings.json` (existing reference rate limit + 1 MiB Kestrel limit)
  - `src/Hexalith.Folders.Server/FoldersServerHostComposition.cs`, `FoldersServerServiceCollectionExtensions.cs`, `FoldersDomainServiceEndpoints.cs`, `ProviderReadinessEndpoints.cs`, `Content/WorkspaceNativeEndpoints.Validation.cs`
  - `src/Hexalith.Folders.Workers/FoldersWorkersHostComposition.cs`, `FoldersWorkersModule.cs`, `SemanticIndexing/FoldersSemanticIndexingEventProcessor.cs`, `MemoriesSemanticIndexingPort.cs`
  - `src/Hexalith.Folders.UI/Program.cs`, `CompositionRoot.cs`, `Infrastructure/BearerTokenDelegatingHandler.cs`, `Components/Pages/{Workspace,FolderDetail,AuditTrail,OperationTimeline,IncidentStream}.razor`
  - `src/Hexalith.Folders.Client/FoldersClientServiceCollectionExtensions.cs`, `src/Hexalith.Folders.Cli/{Commands/CommandPipeline.cs,Commands/File/FileCommand.cs,Composition/FoldersClientFactory.cs}`, `src/Hexalith.Folders.Mcp/{Tooling/ToolPipeline.cs,Tools/*.cs,Composition/FoldersClientRegistration.cs}`
- **Provider I-8 & Content Neutralization:**
  - `src/Hexalith.Folders/Providers/Forgejo/{ForgejoHttpApiClientFactory.cs,ForgejoHttpApiClient*.cs,ForgejoSmartHttpGitTransport.cs}`, `Providers/GitHub/{OctokitGitHubApiClientFactory.cs,OctokitGitHubApiClient.cs}`, `src/Hexalith.Folders.Workers/RepositoryProvisioning/RepositoryProvisioningProcessManager.cs`
  - `src/Hexalith.Folders/Aggregates/Folder/WorkspacePathPolicyValidator.cs`, `src/Hexalith.Folders/Queries/FileContext/WorkspaceFileContentClassification.cs`
- **Conformance & PD10 Control Files:**
  - `scripts/pd10-v2-story-owned-paths.txt`, `scripts/generate-pd10-v2-conformance-set.py`, `tests/Hexalith.Folders.Contracts.Tests/OpenApi/{SafetyInvariantGateTests.cs,Pd10V2ContractTests.cs,Pd10ConformanceSetTests.cs}`

## Execution Plan

### Task 1: Converge Sensitive-Value Filter with Normalization & Encoding Detection
- **Status:** [x]
- **Work:** Create shared compile-included canonical filter (`src/shared/SensitiveDiagnostics/ConvergedSensitiveValueFilter.cs`, plus normalization helper if split cleanly one-type-per-file) compiled into `Contracts`, `Folders`, `EventStoreExtensions`, `Server`, `Workers`, `Client`, `Cli`, `Mcp`, `UI`, and `ServiceDefaults` without altering `scaffold-project-references.xml`.
  - Include normalized decoding before token/pattern matching: Unicode NFC normalization + zero-width character stripping, single-pass URL `%XX` decoding, JSON `\uXXXX`/`\/` unescaping, and bounded Base64 token window inspection (preserving existing `FolderSensitiveDiagnosticDetectorTests` pass/fail guarantees while preventing false positives on safe dotted identifiers/version tokens/`provider_rate_limited` etc.).
  - Cover all `audit-leakage-corpus.json` patterns including `AKIA`/`ASIA` (fixing corpus #1 miss), unanchored `glpat-`/`gh[pousr]_`/`github_pat_` (fixing `OrganizationProviderBindingSecretDetector`), RFC-valid JWT (`eyJ...` header), PEM private keys, Bearer/Basic headers, credentialed URLs, connection strings, diffs, and path/email leaks (`ContainsSecret` vs `ContainsDiagnosticLeak`).
  - Route `FolderAuditSanitizer`, `FolderSensitiveDiagnosticDetector`, `OrganizationProviderBindingSecretDetector`, `DecoratedCommandContentEvidence`, `FolderCommandValidator`, `ProviderReadinessValidationService`, `InMemoryProviderReadinessEvidenceStore`, `ProviderCapabilityProfileFactory`, `RepositoryBindingReplayed`, `ForgejoSafeTargetFingerprint`, `GitHubSafeTargetFingerprint`, `MemoriesSemanticIndexingPort`, `AdapterCore.MetadataOnlyJson`, `Cli.MetadataOnlyJson`, and `Mcp.MetadataOnlyJson` through the single shared detector (removing partial copies; zero banned `SensitiveMetadataClassifier`/`RedactingFormatter` names).
- **Verify:** `dotnet test` filtering sensitive-detector, false-positive/negative, encoding/normalization, and `audit-leakage-corpus.json` suites + existing `Contracts.Tests` redaction & docs tests.
- `[x]` Traces to AC1, `R1..R13`, `SEC-12`, `HXF-SEC-006`, `NFR70`, `NFR71`, `NFR73`, `NFR84`.

### Task 2: Enforce Redaction & Metadata-Only Logging Across Server, Queries, Telemetry, Audit & Errors
- **Status:** [x]
- **Work:** Audit and fix every un-redacted channel discovered in Server and `Folders`:
  - Fix `AuditEndpoints.cs` and `FoldersDomainServiceEndpoints.cs` (`redactSensitive: true` / full redaction); route `GatewayQueryExecutionSupport.Redact`, `FolderProblemDetailsFactory`, `FolderAuditEndpointFilter`, `TenantScopedDiagnosticsQueryHandler`, and `FolderScopedDiagnosticsQueryHandler` through the converged filter.
  - Eliminate raw `Exception` arguments passed directly to `ILogger` (`AuditTrailQueryHandler`, `WorkspaceFileContextQueryHandler`, diagnostics query handlers) — log sanitized type/error-code/correlation metadata only.
  - Fix `BearerTokenDelegatingHandler` in UI to reuse `BearerTransportPolicy` scheme/HTTPS validation.
- **Verify:** Add channel-sweep integration tests running every `audit-leakage-corpus.json` sentinel (plus encoded variants) through REST errors, REST queries, audit, diagnostics, Workers indexing, UI disclosure, CLI output, MCP output, and structured logs/telemetry sinks.
- `[x]` Traces to AC1, `HXF-SEC-006`, `NFR70`, `NFR71`, `NFR73`.

### Task 3: Server Ingress Hardening — Kestrel Limits, SEC-10 Rate Limiter, Timeouts & Cancellation
- **Status:** [x]
- **Work:** Wire ASP.NET Core / Kestrel protection in `FoldersServerHostComposition.cs` & `FoldersServerServiceCollectionExtensions.cs` (and configurable `FoldersServerIngressOptions`):
  - Configure Kestrel limits: `MaxRequestBodySize` default (`65,536` B for JSON/control endpoints; route-level `[RequestSizeLimit]` / per-endpoint cap `524,288` B for `PutFileInline` base64 JSON and `1,048,576` B for D-9 stream & Dapr CloudEvent routes), `RequestHeadersTimeout` (`10s`), `KeepAliveTimeout` (`60s`), `MinRequestBodyDataRate` (`240 B/s`, `5s` grace).
  - Add bounded request buffering helper replacing raw `request.EnableBuffering()` in `ForwardCloudEventPubSubNameAsync` and uncapped `ReadFromJsonAsync<T>` across domain/readiness/context endpoints so oversized bodies return safe canonical `413` BEFORE deserialization or handler execution.
  - Add `AddRateLimiter` / `UseRateLimiter` (after `UseAuthentication`, before endpoint handlers) keyed strictly on verified `(Exempt[/health,/alive,/ready], TenantId, ActorId)` (`SEC-10`) using sliding window (`1000 / 60s` default) + chained global `ConcurrencyLimiter` (`QueueLimit = 0` or bounded wait), with `OnRejected` emitting safe `429` ProblemDetails + `Retry-After` without resource existence leakage.
  - Add `AddRequestTimeouts` / `UseRequestTimeouts` (`30s` default policy) + fix the 3 bare `catch (OperationCanceledException) { throw; }` blocks in `FoldersDomainServiceEndpoints.cs` (`1443`, `3442`, `3649`) to `when (cancellationToken.IsCancellationRequested)` or map timeout cancellation cleanly to canonical `408`.
- **Verify:** Below/at/above limit tests, burst/concurrency storm tests, wrong-tenant denial tests (401/404 preserved under limits), raw TCP Slowloris slow-body/header tests, pre-handler `413` body-cap tests proving zero downstream calls, and timeout/cancellation tests.
- `[x]` Traces to AC1, `SEC-10`, `HXF-SEC-005`, `C4`, `C13`, `NFR1`, `NFR2`, `NFR25-NFR28`, `NFR58`.

### Task 4: Workers Host Hardening & Cancellation Safety
- **Status:** [x]
- **Work:** Harden `FoldersWorkersHostComposition.cs` and `FoldersWorkersModule.cs`:
  - Configure Kestrel limits (`MaxRequestBodySize = 1_048_576` for Dapr envelopes, `MinRequestBodyDataRate`, `RequestHeadersTimeout`), `AddRateLimiter` / `UseRateLimiter` (bounded Dapr worker concurrency & per-subscription window), and `AddRequestTimeouts` / `UseRequestTimeouts`.
  - Audit `RepositoryProvisioningProcessManager`, `FoldersSemanticIndexingEventProcessor`, and `MemoriesSemanticIndexingPort` to enforce timeout/`CancellationToken` propagation, bounded payload reads, and converged sensitive filtering on all error/diagnostic paths.
- **Verify:** Workers host ingress limit, rate-limit/concurrency shedding, timeout cancellation, and semantic indexing leakage tests.
- `[x]` Traces to AC1, `HXF-SEC-005`, `HXF-SEC-006`, `NFR25-NFR30`, `NFR58`.

### Task 5: UI Host, BFF HTTP Client & Razor Content-Neutralization Hardening
- **Status:** [x]
- **Work:**
  - Add Kestrel limits (`MaxRequestBodySize = 65_536`, `MinRequestBodyDataRate`, `RequestHeadersTimeout`), `AddRateLimiter`/`UseRateLimiter`, and `AddRequestTimeouts`/`UseRequestTimeouts` in `Hexalith.Folders.UI` (`Program.cs` / `CompositionRoot.cs`), plus `HttpClient` connect/request timeout (`30s`) and bounded `MaxResponseContentBufferSize` (`1_048_576` B) on UI backend client calls.
  - Escape `@FolderId` and `@Folder` with `Uri.EscapeDataString(...)` in Razor `href` attributes across `Workspace.razor`, `FolderDetail.razor`, `AuditTrail.razor`, `OperationTimeline.razor`, and `IncidentStream.razor`.
- **Verify:** bUnit/integration tests for UI BFF timeout/429 handling, rate/body caps, XSS/template-injection rendering invariance, and escaped route `href` output.
- `[x]` Traces to AC1, AC2, `HXF-SEC-005`, `NFR25-NFR28`, `NFR78`.

### Task 6: Client SDK, CLI & MCP Transport Hardening
- **Status:** [x]
- **Work:**
  - Configure `SocketsHttpHandler.ConnectTimeout` (`5s`), `HttpClient.Timeout` (`30s`), and `MaxResponseContentBufferSize` (`1_048_576` B) in `FoldersClientServiceCollectionExtensions.cs`, `Cli/Composition/FoldersClientFactory.cs`, and `Mcp/Composition/FoldersClientRegistration.cs`.
  - Add bounded pre-read byte checks before buffering file/JSON arguments/stdin/streams in `Cli` (`CommandPipeline`, `FileCommand`) and `Mcp` (`ToolPipeline`, `FileTools`, `ContextTools`) matching C4/D-9 (`65,536` / `262,144` / `1,048,576` B) with fail-fast safe errors.
  - Catch `OperationCanceledException`, `TaskCanceledException`, and `HttpRequestException` cleanly in `CommandPipeline` and `ToolPipeline`, preserving canonical `FoldersExitCodes`, `FailureKindProjection`, metadata-only output, and stdio cancellation propagation.
- **Verify:** `Client.Tests`, `Cli.Tests`, and `Mcp.Tests` covering connect/request timeout, cancellation propagation, `429` + `Retry-After` handling, oversized request rejection before HTTP send, oversized response truncation guard, and malformed input neutralization.
- `[x]` Traces to AC1, `NFR25-NFR28`, `NFR58`, `NFR70`, `C4`.

### Task 7: Provider I-8 Tenant & Global Token Buckets, Bounded Retry/Backoff & C12 Drift Signal
- **Status:** [x]
- **Work:** Create `src/Hexalith.Folders/Providers/RateLimiting/` (`IProviderRateLimiter`, `TokenBucketProviderRateLimiter`, `ProviderRateLimitingOptions`, `ProviderRateLimitLease`, `ProviderRateLimitChaosTelemetry` — one type per `.cs` file) using `System.Threading.RateLimiting.TokenBucketRateLimiter`:
  - Per-tenant bucket + global reconciliation/provider bucket integrated into Forgejo (`ForgejoHttpApiClient*`, `ForgejoSmartHttpGitTransport`) and GitHub (`OctokitGitHubApiClient`) outbound operations and `RepositoryProvisioningProcessManager`.
  - Bounded pre-dispatch-only retry/backoff/jitter honoring clamped `RetryAfter` (`Retry-After` within inline cap else fail cleanly with `ProviderRateLimited` + retry guidance); NEVER retry post-dispatch mutations (`unknown_provider_outcome` / `reconciliation_required`).
  - Track sustained 429 ratio/streak per provider/tenant window and emit C12 drift signal via `FolderTelemetryEmitter` (giving `RecordProviderFailure` / drift instrumentation real live callers without breaking alert-signal doc parity).
- **Verify:** Unit & integration tests for tenant isolation under single-tenant exhaustion, global bucket backpressure, bounded retry/jitter for pre-dispatch reads vs zero-retry on post-dispatch mutations, and bounded synthetic 429 storm + C12 drift signal assertion.
- `[x]` Traces to AC2, `I-8`, `C12`, `PG1-PG3`, `NFR31-NFR36`, `FR38`, `FR55`.

### Task 8: Provider Rate-Limit Chaos Gate, Content Neutralization (`NFR78`) Gate & Deployed-Host Verification
- **Status:** [x]
- **Work:** Implement and wire active automated gates & proofs:
  - **ProviderRateLimitChaosTests:** Deterministic bounded synthetic 429 storm across mock Forgejo/GitHub + I-8 buckets verifying bounded queue depth/memory, fast saturation shedding, zero mutation double-dispatch, and timely C12 drift signal.
  - **ContentNeutralizationTests (`NFR78`):** Parameterized attack matrix across Server, Workers, UI, CLI, and MCP (`;`/`|`/`$(...)` command injection payloads, `..`/symlink/ADS/NUL path escapes, `{{7*7}}`/`${env}`/`@(1+1)` template payloads, `<script>`/`javascript:`/`onload=` active payloads).
  - **Deployed-Host Evidence Suite:** Real compiled Release host processes over loopback TCP (`Server`, `Workers`, `UI`, `EventStore`) + real `Cli`/`Mcp` subprocess stdio proving below/at/above-limit, burst/concurrency, raw-socket slow-body (`Slowloris`), timeout/cancellation, wrong-tenant denial, filter false-positive/negative & encoding/normalization, 429 chaos, and content neutralization end-to-end.
  - Wire new gate classes into CI gate scripts/runners (`run-safety-invariant-gates.ps1` / `run-security-redaction-ci-gates.ps1` or dedicated Story 13.6 CI gate assertions) without breaking existing doc-conformance cardinality checks.
- **Verify:** All new chaos, content-neutralization, and live-host tests pass green on Release `Hexalith.Folders.CI.slnx`.
- `[x]` Traces to AC1, AC2, `NFR25-NFR36`, `NFR70`, `NFR71`, `NFR73`, `NFR78`, `NFR84`.

### Task 9: PD10 Conformance Set Sync & Full CI Gate Regression Sweep
- **Status:** [ ]
- **Work:**
  - Append every new `.cs` / `.csproj` file created under `scripts/pd10-v2-coverage-roots.txt` to `scripts/pd10-v2-story-owned-paths.txt` (sorted ordinally, unique).
  - Run `python3 scripts/generate-pd10-v2-conformance-set.py --repository-root .` to update `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` without altering immutable historical conformance sets.
  - Run Release restore/build (`Hexalith.Folders.CI.slnx -c Release -p:UseNuGetDeps=true`), affected unit/integration/UI/CLI/MCP test suites, `SafetyInvariantGateTests`, `OperationsAuditDocsConformanceTests`, `ProviderErrorDocsConformanceTests`, `ConsumerDocsConformanceTests`, `Pd10V2ContractTests`, `Pd10ConformanceSetTests`, `ScaffoldContractTests`, and gate scripts.
- **Verify:** Zero warnings/errors (`-warnaserror`), all test suites & conformance gates pass.
- `[x]` Traces to AC1, AC2, `C4`, `C13`, PD10 compliance.

## Design Notes

- **Single Sensitive-Value Filter Architecture (`SEC-12`):** Compiling one shared source directory `src/shared/SensitiveDiagnostics/` directly into `Contracts`, `Folders`, `EventStoreExtensions`, `Server`, `Workers`, `Client`, `Cli`, `Mcp`, `UI`, and `ServiceDefaults` guarantees literal single-source behavior without introducing cross-layer `<ProjectReference>` edges rejected by `ScaffoldContractTests` (`scaffold-project-references.xml`). Existing facades (`FolderAuditSanitizer`, `FolderSensitiveDiagnosticDetector`, `OrganizationProviderBindingSecretDetector`, `MetadataOnlyJson`) remain preserved API entrypoints delegating straight to the converged engine, keeping `OperationsAuditDocsConformanceTests` green while eliminating all 10+ partial detectors.
- **Ingress Layering & Key Privacy (`SEC-10`):** Kestrel limits (`MaxRequestBodySize`, `RequestHeadersTimeout`, `MinRequestBodyDataRate`) reject malformed/oversized/slow-loris connections at transport level; ASP.NET `RateLimiter` runs *after* authn/tenant claim validation so partition keys bind verified `(TenantId, ActorId)` (never resource IDs or spoofable headers) while `/health`, `/alive`, `/ready` stay exempt; bounded request-body helpers guard Dapr CloudEvent and JSON endpoints before JSON DOM allocation; `UseRequestTimeouts` cooperates with `when (cancellationToken.IsCancellationRequested)` guards so timeouts yield deterministic canonical failures instead of 500s.
- **Provider I-8 & Pre-Dispatch Safety:** Token buckets (`System.Threading.RateLimiting.TokenBucketRateLimiter`) serialize per-tenant quota checks followed by global provider quota before opening outbound HTTP/Git streams. Bounded exponential backoff + jitter + clamped `Retry-After` runs strictly before mutation dispatch; ambiguous post-dispatch outcomes never retry automatically, protecting idempotency and preserving `unknown_provider_outcome`.

## Verification Summary

**2026-12-18 · In review.** Tasks 1–8 are implemented. The PD10 refresh and the Release test sweep ran. Task 9 remains open because three documentation runners fail on both the original revision and the reviewed tree.

### Release evidence

All builds and test runs used isolated workspaces under `run-with-temp`. Local logs are in `.artifacts/13.6/`.

- `python3 scripts/generate-pd10-v2-conformance-set.py --repository-root .` refreshed the pending set. The PD10 contract, conformance and scaffold suites passed. Historical sets are unchanged.
- `dotnet restore Hexalith.Folders.CI.slnx -p:Configuration=Release -p:UseNuGetDeps=true` and `dotnet build Hexalith.Folders.CI.slnx --configuration Release -p:UseNuGetDeps=true -warnaserror --no-restore -m:4` passed with zero warnings and zero errors.
- `dotnet test --project tests/<project>/<project>.csproj -c Release -p:UseNuGetDeps=true --no-build` passed 10,391 tests across ten projects. Counts below exclude explicit cases.

| Hexalith.Folders project suffix | Passed | Explicit cases outside the standard run |
|---|---:|---|
| Contracts.Tests | 734 | 0 |
| Tests | 3,390 | 2 external provider cases |
| Server.Tests | 2,119 | 11 Keycloak cases, all passed separately |
| Workers.Tests | 289 | 0 |
| Client.Tests | 465 | 0 |
| Cli.Tests | 842 | 0 |
| Mcp.Tests | 782 | 0 |
| UI.Tests | 587 | 0 |
| IntegrationTests | 904 | 0 |
| EventStore.Tests | 279 | 0 |

- `python3 tests/tools/run_complete_project_tests.py --project-name Hexalith.Folders.<suffix>` passed for Contracts.Tests, Client.Tests, Server.Tests (including all 11 live Keycloak cases) and Tests. The Tests hook passed on rerun after an intermittent concurrent projection failure recorded in the deferred-work log. The two explicit external provider cases were not run.
- `python3 tests/tools/run_complete_project_tests.py --project-name Hexalith.Folders.UI.E2E.Tests` passed all 68 cases after giving each cold browser case in the accessibility and responsive suites its own host. The initial run had 11 failures when independent browser contexts exhausted the shared hermetic identity budget. The 300-per-minute production limit and all browser assertions remain intact.
- `pwsh -NoProfile -File tests/tools/run-safety-invariant-gates.ps1 -SkipRestoreBuild` passed after fixing inherited interrupt handling in background jobs. It exercised the compiled Server, Workers, UI and EventStore over loopback and CLI/MCP subprocesses. Provider 429 storms used synthetic transports. The test Server used the coexistence seam for denial coverage. Production stays V1Only.
- `pwsh -NoProfile -File tests/tools/run-security-redaction-ci-gates.ps1` and `pwsh -NoProfile -File tests/tools/run-contract-parity-ci-gates.ps1 -SkipRestoreBuild` passed.
- `dotnet format whitespace Hexalith.Folders.CI.slnx --verify-no-changes --no-restore --include ./src/ ./tests/ ./samples/` and `dotnet format analyzers Hexalith.Folders.CI.slnx --verify-no-changes --no-restore --severity warn --include ./src/ ./tests/ ./samples/ --exclude-diagnostics CA1822 CA2007` passed in Release package mode.

### Outstanding verification

Each of the following commands exited 1 with `GATE-VACUOUS` for one missing required method. The same failures reproduced on unchanged `06419f79`. All executable cases in the three conformance classes passed in Contracts.Tests.

- `pwsh -NoProfile -File tests/tools/run-operations-audit-docs-gates.ps1 -SkipRestoreBuild -Configuration Release`
- `pwsh -NoProfile -File tests/tools/run-provider-error-docs-gates.ps1 -SkipRestoreBuild -Configuration Release`
- `pwsh -NoProfile -File tests/tools/run-consumer-docs-gates.ps1 -SkipRestoreBuild -Configuration Release`

Each runner expects a `ContractSpineWorkflowAndBaselineCiWire…DocsGate` method retired by `b2a4ce7e`. The selectors and cardinality checks are intact. The repository prohibits reinstating workflow YAML assertions. This local failure has no hosted run URL and is recorded for Hexalith.CiCd in the deferred-work log.

The optional `run-with-temp timeout 25 aspire run --non-interactive` startup failed because FrontComposer lacks qualification for the pinned EventStore 7.1.0. The approved Q3 process checks ran independently.

## Review Triage Log

The quick review used the recorded baseline. The diff also contains the already committed Story 13.2 changes and an unrelated handoff document edit. Neither belongs to this implementation. All patch entries below were applied and retested. The multipart decision follows frozen Q2.

| Finding | Verdict | Evidence and disposition |
|---|---|---|
| Ingress problem shape | High, patch | The closed SDK tuples accept only visibility in details. Remove the additional fields for 408, 413 and 429. |
| Multipart boundary | Medium, decision | The existing multipart helper adds metadata and framing to the file. A file of exactly 1 MiB exceeds the approved Q2 total body cap. Enforce the approved 1,048,576-byte total including framing. The maximum usable file is smaller than the file-only limit described by the workspace content guide. |
| Candidate correlation | High, patch | The opaque identifier grammar admits credential shapes. Screen candidate correlation before both denial and audit output. |
| EventStore correlation | High, patch | Platform middleware accepts alphanumeric correlation headers. Screen the input before platform reflection. |
| Native errors | High, patch | Native and retention failures can reach PrivateContentProblem before identifier validation. Screen both task and correlation there. |
| Folder disclosure | High, patch | DisplayOrUnknown prints nonblank binding strings. Apply the disclosure policy there too. |
| Interactive UI quota | Medium, patch | Blazor events share a connection. Enforce the UI budget on backend sends as well as HTTP requests. |
| Provider isolation | Medium, patch | Both adapters resolve one singleton. Key its existing buckets by provider as required by I-8. |
| Streaming concurrency | High, patch | ResponseHeadersRead returns before consumption. Extend admission to the bounded response body. |
| GitHub deadline | High, patch | The raw read can outlive the private send token. Apply the deadline during body consumption. |
| GitHub mutation evidence | High, patch | The adapter checked only the presence of the remaining-quota header. Require validated exhaustion before classifying a remote refusal. |
| GitHub reset | Medium, patch | Observe reads Retry-After alone. Honor the provider reset fallback within the same bounded wait policy. |
| Adapter timeout | High, patch | A mutation timeout can follow dispatch. Avoid retry guidance when the outcome is unknown. |
| Process evidence | Medium, patch | Release processes exercised transport protections, but adapter failures were local only. Extend real transport coverage and keep deterministic provider storms and the channel sweep in the same safety gate. |
| Opaque identifier regression | Medium, patch | Two server tests found a 256-character identifier was rejected after decoding to binary zeros. Preserve binary identifiers while testing raw control characters and encoded secrets. |
| Browser isolation | Medium, patch | The E2E host shared one authenticated actor across cold browser contexts. Scope the four affected hosts to individual cases. All 68 cases passed on recheck. |

## Code Review

### 2026-12-18

**Initial review complete.** 2 decision-needed, 28 patch, 1 deferred, 7 rejected. Eight findings are high priority and 23 are medium. The findings describe the tree before the fixes below. Checked entries indicate the subsequent disposition.

Reviewed 139 uncommitted files against `06419f79` (+3,625 / −927), including 24 new files. Excluded the unrelated McpCli handoff and already committed Story 13.2. The independent lenses were Blind Hunter, Edge Case Hunter, Verification Gap Reviewer and Intent Alignment Auditor. This assessment follows the earlier quick review. Its open items take precedence over earlier completion claims.

**AC1 at review time.** Shared admission, deadline and filtering code is in place. Error compatibility, denial ordering, input versus dispatch failures and full channel coverage still need work.

**AC2 at review time.** The safety runner executes the chaos and neutralization suites. The storm demonstrates five remote refusals and 995 immediate local denials. It leaves registered provider behavior, precise signal timing and execution boundaries unproven. The default budget can interrupt an admitted multi-file operation after writes.

#### Verification on the reviewed tree

- The isolated Release package restore and build succeeded with zero warnings and errors. The PD10 generator output matched the pending 1,897-entry manifest byte for byte.
- `pwsh -NoProfile -File tests/tools/run-safety-invariant-gates.ps1 -SkipRestoreBuild` passed on the isolated Release build, including 70 contract checks, selected runtime suites, all four loopback hosts and both stdio adapters.
- Saved Release logs account for 10,391 passed tests across ten projects. This review used those logs for the broad sweep. Five test files differ from that snapshot, the process harness and four browser fixtures. The earlier browser recheck covers the latter.
- **Task 9 stays open.** Each exact command under Outstanding verification was rerun and exited 1 with `GATE-VACUOUS` for one missing method. The unchanged selectors still name the retired workflow checks at [tests/tools/run-operations-audit-docs-gates.ps1:43], [tests/tools/run-provider-error-docs-gates.ps1:47] and [tests/tools/run-consumer-docs-gates.ps1:38]. Baseline logs show the same failures. Coordinate the correction with Hexalith.CiCd, preserve non-vacuity checks and rerun all three before closing Task 9.

#### Decisions

- [x] [Review][Decision] **High · F8 · GitHub change sets** [src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs:429] — With no refill, three reads, 26 blob writes and tree creation use all 30 tenant tokens. The readback at line 514 is refused and reported as ambiguous. The contract permits 100 changes.
  - **Applied option B, atomic admission.** After discovery and validation, reserve the blob writes, tree creation and first readback together under the same lock on the tenant and GitHub balances. Each actual send still acquires a concurrency slot. There are no refunds. The provider catalog requires individual blobs, so the adapter keeps the existing wire format.
  - **Trade-off.** A temporary shortfall records `NoDispatch` and allows retry after 60 seconds. A stage larger than a fresh burst fails validation without HTTP. The default path admits 25 additions or changes, since 3 + 25 + 2 = 30. Removals cost no blob call. This protects the write sequence but leaves the full 100-addition case unsupported. Do not silently split an atomic operation. Extra traversal, redirects and remote failures remain separately metered and can still require reconciliation.
- [x] [Review][Decision] **Medium · F11 · Long-lived connections** [src/shared/Ingress/FoldersIngress.cs:61] — Upgraded UI and SignalR connections can hold ordinary HTTP slots until disconnect. At saturation, even short reads are refused.
  - **Applied option A, separate pools.** Trusted SignalR endpoint metadata selects the interactive pool for GET and CONNECT transport requests. Negotiation and short sends use ordinary HTTP. Each pool defaults to 100 slots, with no queue. This permits 200 concurrent requests across the two pools. Size them separately with `Folders:Ingress:InteractiveConcurrencyLimit` and `Folders:Ingress:ConcurrencyLimit`.
  - **Trade-off.** SignalR manages long poll and upgraded lifetimes. Ordinary deadlines, user quotas and circuit backend admission remain active. A single shared pool would need an extra reservation policy to guarantee HTTP capacity.

#### High-priority corrections

- [x] [Review][Patch] **F1 · Preserve required correlation IDs** [src/Hexalith.Folders.Server/FolderProblemDetailsFactory.cs:97] — Domain and audit errors write null after screening, violating both schemas and SDK `Required.Always`. Use a safe generated replacement and round-trip both responses through the SDK. Replace the null expectation in `ContentNeutralizationTests`.
- [x] [Review][Patch] **F2 · Handle split UTF-8 characters** [src/shared/SensitiveDiagnostics/ConvergedSensitiveValueFilter.cs:72] — A partial character invalidates a whole Base64 window, losing earlier matches. Preserve complete characters at overlapping edges and test multibyte boundaries with binary controls.
- [x] [Review][Patch] **F3 · Redact labelled local paths** [src/shared/SensitiveDiagnostics/ConvergedSensitiveValueFilter.cs:126] — The disclosure rule misses assignment and quotation delimiters. Extend boundary handling and test gateway and UI output alongside authorized relative names.
- [x] [Review][Patch] **F4 · Preserve uncertain mutation results** [src/shared/AdapterCore/TransportFailure.cs:28] — Cancellation and oversized replies take precedence over mutation ambiguity. Track dispatch and require reconciliation when acceptance is possible. Test both adapters after a backend receives a mutation, including a lost or over-budget acknowledgement.
- [x] [Review][Patch] **F5 · Restore candidate denial precedence** [src/Hexalith.Folders.Server/FoldersServerHostComposition.cs:185] — Early 413 bypasses the candidate's deferred limit and authorization audit. The loopback check at [tests/tools/verify-ingress-hosts.py:148] expects this with conflicting tenant evidence. Keep buffering bounded, defer error disclosure until the authorization result and test denied 404 versus authorized 413. Production remains V1Only.
- [x] [Review][Patch] **F6 · Preserve raw URL evidence** [src/shared/SensitiveDiagnostics/ConvergedSensitiveValueFilter.cs:56] — Decoding reserved delimiters before matching can hide credentialed URLs from disclosure checks. Inspect original and normalized forms and cover encoded delimiters.
- [x] [Review][Patch] **F7 · Restore embedded binding checks** [src/shared/SensitiveDiagnostics/ConvergedSensitiveValueFilter.cs:30] — Whole-string anchors narrow the former three-part credential check. Restore embedded matching for binding policy metadata and retain benign dotted identifier controls.

#### Medium-priority corrections

- [x] [Review][Patch] **F9 · Use the rejecting lease's retry interval** [src/shared/Ingress/FoldersIngress.cs:73] — A one-second EventStore consumer limit can emit a 60-second delay. Read lease metadata first and test both windows.
- [x] [Review][Patch] **F10 · Preserve EventStore admission** [src/Hexalith.Folders.EventStore/Program.cs:68] — Swagger can complete before admission and platform quotas no longer see authorization failures. Restore early platform coverage without double charging or changing required denial results.
- [x] [Review][Patch] **F12 · Classify local upload failures** [src/Hexalith.Folders.Client/Convenience/FoldersFileUploadExtensions.cs:241] — Local read expiry or I/O failure reaches the CLI mutation fallback before HTTP. Distinguish input failures as the JSON reader does and prove bounded exit and zero sends with stalled stdin.
- [x] [Review][Patch] **F14 · Reuse the slot on redirect** [src/Hexalith.Folders/Providers/RateLimiting/ProviderRateLimitingHandler.cs:33] — Debit redirect tokens without reserving a second concurrent slot. Test after refill with all slots occupied.
- [x] [Review][Patch] **F15 · Prove tenant isolation over loopback** [tests/tools/verify-ingress-hosts.py:145] — A single principal and an unseeded 404 cannot distinguish missing data from correct denial. Seed an authorized control, use two verified tenants, exhaust one and check the other's success plus zero denied effects.
- [x] [Review][Patch] **F16 · Exercise registrations in the safety runner** [tests/tools/run-safety-invariant-gates.ps1:95] — Include SDK registration, UI hardening and registered adapter quota cases so a broken production pipeline fails the focused gate.
- [x] [Review][Patch] **F17 · Avoid rewinding an empty callback** [src/Hexalith.Folders.Server/FoldersServerHostComposition.cs:291] — Bodyless requests skip ingress buffering. Avoid setting Position on a non-seekable request and check malformed empty CloudEvents over Kestrel.
- [x] [Review][Patch] **F18 · Align verified identity selection** [src/shared/Ingress/FoldersIngress.cs:86] — The Server authorizes by `sub` but the limiter prefers NameIdentifier. Use the host's authoritative claim mapping and test differing claims without changing the UI identity source.
- [x] [Review][Patch] **F19 · Release completed provider reads** [src/Hexalith.Folders/Providers/RateLimiting/MeteredContent.cs:35] — GitHub retains buffered responses across later calls. Release once buffering ends or narrow disposal scopes, retaining a slot throughout live streams.
- [x] [Review][Patch] **F20 · Verify unknown-length bodies** [tests/Hexalith.Folders.Server.Tests/Security/IngressLimitTests.cs:39] — Exercise chunked input through ingress. Check exact bytes at the limit and canonical 413 with zero handler calls one byte over.
- [x] [Review][Patch] **F21 · Verify worker provisioning admission** [tests/Hexalith.Folders.Workers.Tests/RepositoryProvisioningProcessManagerTests.cs:470] — Exhaust the registered bucket after policy admission. Require a quota result, no provider resolution or append and unchanged durable state.
- [x] [Review][Patch] **F22 · Test real stream lease ownership** [tests/Hexalith.Folders.Tests/Providers/ProviderRateLimitChaosTests.cs:143] — The buffering test misses the pack stream. Stall a stream read, observe cancellation and verify slot ownership through disposal independently of token balances.
- [x] [Review][Patch] **F23 · Assert precise drift timing** [tests/Hexalith.Folders.Tests/Providers/ProviderRateLimitChaosTests.cs:74] — Release refusals individually and assert silence through four, one signal on five and no repeated signal during sustained drift.
- [x] [Review][Patch] **F24 · Capture worker warnings** [src/Hexalith.Folders.Workers/SemanticIndexing/FoldersSemanticIndexingEventProcessor.cs:87] — Test rendered warnings and structured fields for invalid callback identifiers against the corpus and benign controls.
- [x] [Review][Patch] **F25 · Cover identifier copying** [src/Hexalith.Folders.UI/Components/SafeCopyId.razor:9] — Test sensitive identifiers directly for a visible redaction state, absent copy affordance and no clipboard invocation. Retain the benign copy control.
- [x] [Review][Patch] **F26 · Align multipart guidance with Q2** [src/Hexalith.Folders.Server/FoldersServerHostComposition.cs:236] — Metadata and framing reduce usable file bytes below the inclusive file maximum in [docs/contract/file-context-contract-groups.md:102]. Keep the approved total cap, preflight the complete envelope and test exact and over-limit serialized requests.
- [x] [Review][Patch] **F27 · Check actual output sinks** [tests/tools/verify-ingress-hosts.py:99] — Host output is discarded. Capture logs, exported traces and persisted evidence in memory for corpus checks. Report only sample identifiers and safe outcomes.
- [x] [Review][Patch] **F28 · Correlate early denials** [src/shared/Ingress/FoldersIngress.cs:182] — Early responses precede endpoint audit and create unrelated identifiers. Reuse a verified safe correlation or generate one once and connect it to metadata-only refusal evidence without resource lookups.
- [x] [Review][Patch] **F29 · Verify quota recovery through adapters** [tests/Hexalith.Folders.Tests/Providers/ProviderRateLimitChaosTests.cs:48] — Exercise both registered factories with controlled transports across exhaustion and refill. Verify bounded work, downstream outcomes and single mutation dispatch.
- [x] [Review][Patch] **F30 · Exercise content consumers** [tests/Hexalith.Folders.Server.Tests/Security/ContentNeutralizationTests.cs:102] — Trace the shared inert vectors to actual path, command and rendering consumers. Assert safe arguments and inert text where applicable and document boundaries with no evaluator.
- [x] [Review][Patch] **F31 · Run the process proof in CI** [tests/tools/run-safety-invariant-gates.ps1:115] — Adopted actions run complete test projects, but the runner test stubs Python. Invoke the process proof through a module product hook with its prerequisites and update the outdated CI job description. Preserve centrally owned workflows.

#### Originally deferred, now addressed

- [x] [Review][Defer] **Medium · F13 · Bound the public stream helper** [src/Hexalith.Folders.Client/Convenience/WorkspaceFileStreamUploadExtensions.cs:25] — The pre-existing raw HTTP helper can wait indefinitely for input before the typed transport deadline applies. The helper now applies a 30-second source deadline and bounded serialization. The stalled-input test verifies cancellation without a send.

#### Rejected

- **R2 · Dynamic keys** — False for the reviewed output path. No reachable arbitrary string-valued extension dictionary was identified in the generated result model.
- **R11 · Provider tree size** — False as a new C4 regression. The internal 7 MiB provider tree budget predates this work. C4 bounds serialized Folders responses.
- **R13 · Operation-wide retry count** — False under CC9, which defines the budget per call.
- **R14 · GitHub 403 drift** — False under Q2, which defines the thresholds for 429 responses. Adapter-level 403 classification remains separate.
- **R24 · Already buffered content** — False for the registered production paths inspected. The generated client creates fresh content and the primary handler streams the response.
- **R45 · Release-wide requalification** — False as a new story obligation. NFR traces alone do not require new release scans or benchmarks in this diff.
- **R46 · Documentation runner regression** — False as an introduced defect. The same failures appear on the baseline. They still block Task 9.

### Applied review fixes, 2026-12-18

**Status remains in review.** Task 8 is the last completed task. Keep Task 9 open until all three documentation runners listed under Outstanding verification pass without reducing coverage. The unrelated McpCli handoff, the committed 13.2 changes and the approved sections remain outside this work.

| Findings | Implementation and evidence |
|---|---|
| F1–F3, F6–F7, F25 | Domain, audit and private content errors generate safe replacement correlation IDs. SDK round trips, overlapping UTF-8 windows, raw and decoded URLs, embedded credentials, labelled paths, benign names and redacted clipboard behavior are covered. |
| F4, F12–F13, F26 | CLI and MCP track actual transport dispatch. A canceled or oversized mutation acknowledgement requires reconciliation. A stalled CLI upload exits before the backend sees a request. The public stream helper checks serialized metadata and multipart framing within 1,048,576 bytes. Tests cover exact and one-byte-over envelopes. The operations guide explains the reduced payload size. The approved domain limit and its digest remain unchanged. |
| F5, F9–F11, F15, F17–F18, F20, F28 | The candidate defers 413 until authorization. Known and unknown lengths, zero handler calls, server subject selection, lease retry intervals and correlation with the request activity are covered. Two signed tenants exercise independent quotas on the Release Server. The positive 200 control and exact handler count run on a separate loopback Kestrel fixture with trusted test identities. The production process has no seeded folder. |
| F8, F14, F19, F21–F23, F29 | The registered GitHub and Forgejo TLS fixtures exhaust admission, observe zero connections, refill on a shortened test period, then dispatch a single mutation. The production period remains 60 seconds. Stage tests cover 25, 26 and 100 additions, depleted balances and durable no-dispatch evidence. Worker denial prevents resolution and appends. Redirects reuse slots, completed buffering releases them, and live streams retain them through disposal. The storm checks the actual metric after each of five refusals. |
| F24, F27, F30 | The worker test checks structured fields and rendered messages. An activity listener and in-memory audit observer inspect emitted evidence. Host stdout and stderr are screened in memory for synthetic markers. No external collector or durable production store was inspected. The CLI parses the shared inert vectors as arguments and either rejects them locally or preserves a single JSON field. The workspace path validator rejects them, and Razor renders inert content. These paths invoke no shell or template interpreter. |
| F16, F31 | The focused safety runner now includes the SDK, UI, worker and registered provider suites. The module after-unit-tests action runs the process checks against Release binaries. Python 3, cryptography and loopback sockets are required. No central workflow or documentation selector changed. |

#### Verification after fixes

- **AC1** passed the focused host, UI, adapter, error compatibility and disclosure checks. The final loopback run exercised all four compiled hosts and both stdio adapters. With one long poll active past the HTTP deadline, a second poll received 429 and an ordinary page read returned 200. EventStore charged Swagger denials and kept its probe available. The SDK now writes inline bytes directly as JSON Base64 so escaping cannot inflate a valid 262,144-byte payload over the wire cap.
- **AC2** passed the focused registered transport, chaos and inert-content checks. The local GitHub limit on large stages is recorded under F8. Full support for 100 additions would require a separate provider or budget decision. Only synthetic provider transports were used.
- Release restore and build succeeded with zero warnings and errors. The pending PD10 set was regenerated twice with identical output. The approved section matches `06419f79`. Whitespace and analyzer verification both exited 0 with workspace-loading warnings. `git diff --check HEAD` passed.
- The complete standard runs passed **8,290** tests across Contracts (734), core (3,401), Client (467), CLI (843), MCP (782), UI (589), Workers (291), EventStore (279) and Integration (904). Two external provider tests were outside the standard run. The previously intermittent operational-status test passed on the full core rerun. The isolated copy included the pinned McpCli and Memories source fixtures required by the contract and topology checks.
- **Server verification was split.** The broad run of `dotnet test --project tests/Hexalith.Folders.Server.Tests/Hexalith.Folders.Server.Tests.csproj -c Release -p:UseNuGetDeps=true --no-build` exited 2 with 2,120 passed, 11 explicit cases skipped and two failures in the new oversized-request fixture. Its invalid envelope returned 400. With valid request headers, both authorized cases returned 413. All 70 tests across the six changed Server classes then passed together. The complete Server project was not repeated after that correction.
- All 68 Chromium cases passed. The focused safety runner passed the 70 contract checks, runtime suites and process proof. Security redaction and contract parity gates passed. Local logs are under `.artifacts/13.6/`. No hosted CI result is claimed.
- **Task 9 remains open.** The three commands under Outstanding verification each again exited 1 with `GATE-VACUOUS` for one missing retired selector. The separate optional Aspire startup remains blocked by FrontComposer qualification for EventStore 7.1.0.

### 2026-12-26 (Targeted post-fix review of `d7f4f28e`)

> **Code review complete.** 0 `decision-needed`, 21 `patch`, 2 `defer`, 1 rejected.

- Review level: `medium` (4 sharded two-pass subagents across all 157 files of `06419f79..d7f4f28e` in cleanroom worktree + 1 cross-cluster seam & post-`d7f4f28e..HEAD` drift verifier across all 16 overlapping files; zero `failed_layers`; 0 regressions introduced between `d7f4f28e` and `HEAD`).
- Confirmed owner dispositions honored: Task 9 `GATE-VACUOUS` doc-gate script waiver (cleanup assigned to Story 11.16) and F8 Option B 25-addition default GitHub stage cap.
- Full Release `Hexalith.Folders.Server.Tests` rerun on `HEAD` (`dotnet restore Hexalith.Folders.CI.slnx -p:Configuration=Release -p:UseNuGetDeps=true && dotnet build tests/Hexalith.Folders.Server.Tests/Hexalith.Folders.Server.Tests.csproj -c Release -p:UseNuGetDeps=true --no-restore -m:4 && dotnet test --project tests/Hexalith.Folders.Server.Tests/Hexalith.Folders.Server.Tests.csproj -c Release -p:UseNuGetDeps=true --no-build`): **Passed** — `2,217` succeeded, `0` failed, `11` explicit Keycloak cases skipped, `0` warnings/errors (`9m 42s`).

#### High-priority patches

- [x] [Review][Patch] **F1 · Bypass body buffering for HTTP/2 Extended `CONNECT` SignalR WebSockets** [src/shared/Ingress/FoldersIngress.cs:108-111,126-195] — `IsInteractive` skips `UseRequestTimeouts()` but still runs `CopyBoundedAsync`, deadlocking HTTP/2 Extended `CONNECT` (`CanHaveBody == true`) before `AcceptWebSocketAsync()`.
- [x] [Review][Patch] **F2 · Isolate EventStore/Server `DaprSidecarChannel` callbacks from anonymous `(false, null, null)` rate-limit bucket** [src/shared/Ingress/FoldersIngress.cs:70-80,84-105] — Anonymous EventStore traffic (`/swagger`, invalid bearer) collides with verified Dapr actor/sidecar callbacks in `(false, null, null)`, drops EventStore retired-notification exemptions and `AdminReady` `OnRejected`, and Server `MapEventStoreDomainEvents` omits `FoldersSubscription`.
- [x] [Review][Patch] **F3 · Mark pre-dispatch local GitHub rate-limit denials with `AdmissionDenied = true` (`NoDispatch`)** [src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs:357-650] — Local/pre-dispatch denials in `StageFileChangesAsync` (discovery/subtree reads, first-write concurrency exhaustion) and `CommitAsync` (`GET ref`, locally-denied `POST git/commits`) persist `KnownTerminalFailure` instead of `NoDispatch`.
- [x] [Review][Patch] **F4 · Release completed/unread provider response concurrency slots before follow-up requests (F19)** [src/Hexalith.Folders/Providers/RateLimiting/MeteredContent.cs:33-54] — `ForgejoHttpApiClient` (`GetReadinessAsync`, `CreateRepositoryAsync`, `ValidateRepositoryBindingAsync`) holds up to 4 slots simultaneously across sequential calls, `OctokitGitHubApiClient.GetOperationStatusAsync` holds 2 slots on 404 disambiguation, and `HeadersOnlyResponsesKeepTheTransportDeadlineAndLease` lacks slot assertions.
- [x] [Review][Patch] **F5 · Align `GatewayQueryExecutionSupport.SanitizeCorrelationId` with `ContainsDisclosureLeak`** [src/Hexalith.Folders.Server/Queries/GatewayQueryExecutionSupport.cs:271-276] — `SanitizeCorrelationId` checks `ContainsSecret` while `IsSecretValue` checks `ContainsDisclosureLeak`, causing `TryRedact` to strip required `correlationId` on disclosure-only values.
- [x] [Review][Patch] **F6 · Restore cancellable `stdin` wait in `BoundedStdioInput.ReadAsync`** [src/Hexalith.Folders.Mcp/Infrastructure/BoundedStdioInput.cs:50-54] — Replacing `.WithStdioServerTransport()` with `.WithStreamServerTransport` dropped `CancellableStdinStream`'s `.AsTask().WaitAsync(cancellationToken)`, hanging MCP graceful shutdown while `stdin` stays open.
- [x] [Review][Patch] **F7 · Stop over-redacting closed-vocabulary SDK enums and canonical error messages in `MetadataOnlyJson` / `ResultRenderer`** [src/shared/AdapterCore/MetadataOnlyJson.cs:46-55] — `ProviderBinding.Redaction` (`"credential_reference_redacted"`), `SensitiveMetadataTier`, `WorkspaceTransitionAttempt.EventName`, `RemediationCategory`, `sanitizedErrorCategory`, and canonical messages (`McpFailure.Credentials`, `d9_inline_limit_exceeded`, `file_content_limit_exceeded`) are overwritten with `"[redacted]"`.
- [x] [Review][Patch] **F8 · Preserve `provider_rate_limited` and lease `Retry-After` on interactive UI 429s through `IClient`** [src/Hexalith.Folders.UI/Infrastructure/BearerTokenDelegatingHandler.cs:36,48-60] — `IClient` read operations lack a `429` generated branch so `ConsoleErrorPresenter` collapses interactive 429s to `internal_error` without retry posture, and `BearerTokenDelegatingHandler` ignores lease `Retry-After` metadata.

#### Medium-priority patches

- [x] [Review][Patch] **F9 · Render redacted error `correlationId` via `<RedactedField>` instead of copyable `"[redacted]"` in `SafeCopyId`** [src/Hexalith.Folders.UI/Services/ConsoleErrorPresenter.cs:52]
- [x] [Review][Patch] **F10 · Remove `.ConfigureAwait(false)` before `await next(context)` in `BackendCircuitIdentity`** [src/Hexalith.Folders.UI/Infrastructure/BackendCircuitIdentity.cs:36]
- [x] [Review][Patch] **F11 · Render screened `FolderDetail` binding refs via `<RedactedField>` instead of raw `<code>[redacted]</code>`** [src/Hexalith.Folders.UI/Components/Pages/FolderDetail.razor:218-221]
- [x] [Review][Patch] **F12 · Propagate post-configured `client.Timeout` into Forgejo `ProviderRateLimitingHandler`** [src/Hexalith.Folders/Providers/Forgejo/ForgejoHttpApiClientFactory.cs:35-42]
- [x] [Review][Patch] **F13 · Fail closed on malformed, multi-valued, or overflowing GitHub `X-RateLimit-Reset` in `TokenBucketProviderRateLimiter.Observe`** [src/Hexalith.Folders/Providers/RateLimiting/TokenBucketProviderRateLimiter.cs:141-149]
- [x] [Review][Patch] **F14 · Skip retry sleep when `Retry-After` exceeds remaining request deadline in `ProviderRateLimitingHandler.SendAsync`** [src/Hexalith.Folders/Providers/RateLimiting/ProviderRateLimitingHandler.cs:65-67,90-113]
- [x] [Review][Patch] **F15 · Lower `ConvergedSensitiveValueFilter.Base64Token()` minimum to cover 5–8 byte Base64 secrets and `UntrustedContentSamples`** [src/shared/SensitiveDiagnostics/ConvergedSensitiveValueFilter.cs:133]
- [x] [Review][Patch] **F16 · Match JSON-unescaped text before `%`-decoding in `ConvergedSensitiveValueFilter.Inspect` so `\/` + `%2F` credentialed URLs cannot bypass F6** [src/shared/SensitiveDiagnostics/ConvergedSensitiveValueFilter.cs:56-57,112-122]
- [x] [Review][Patch] **F17 · Throw distinct timeout from `FoldersFileUploadExtensions.ReadInlineCandidateAsync` and decouple `FileCommand` upload failure classification from `SafeBearerTokenHandler`** [src/Hexalith.Folders.Cli/Commands/File/FileCommand.cs:83-96]
- [x] [Review][Patch] **F18 · Screen `ProviderSupportEvidenceQueryHandler.SafeCorrelationId` with `ConvergedSensitiveValueFilter.ContainsDiagnosticLeak`** [src/Hexalith.Folders/Queries/ProviderReadiness/ProviderSupportEvidenceQueryHandler.cs:231-234]
- [x] [Review][Patch] **F19 · Strengthen regression tests for `PrivateContentProblem`/`ContentProblem`, F2 `hasPrevious` + binary control, F4 `DispatchStarted`/MCP lost mutations, chunked `StreamContent` & upload route caps, and CLI parse-error redaction** [tests/Hexalith.Folders.Server.Tests/Security/ContentNeutralizationTests.cs:41-44]
- [x] [Review][Patch] **F20 · Exercise `MARKER` and screen `hermetic-test-token` + `%41`-encoded `MARKER` in `verify-ingress-hosts.py` (F27)** [tests/tools/verify-ingress-hosts.py:105-109]
- [x] [Review][Patch] **F21 · Scope `$PSNativeCommandUseErrorActionPreference = $false` at script level and validate `python3` plus secondary test DLLs in `run-safety-invariant-gates.ps1`** [tests/tools/run-safety-invariant-gates.ps1:40,68-84]

#### Post-patch verification (2026-12-26)

- Applied all 21 patches (`F1–F21`) on branch `refactor/stories-11-16-11-11`, updated `scripts/pd10-v2-story-owned-paths.txt`, and regenerated `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml`.
- Release CI build (`Hexalith.Folders.CI.slnx -c Release -p:UseNuGetDeps=true --no-restore -warnaserror -m:4`): **Passed** (`0` warnings, `0` errors).
- Release test suites (`-c Release -p:UseNuGetDeps=true --no-build`): `Contracts.Tests` `736/736` (`Pd10ConformanceSetTests` `26/26`, `SafetyInvariantGateTests` `71/71`), `EventStore.Tests` `280/280`, `Client.Tests` `481/481`, `Cli.Tests` `895/895` (`7` Windows/macOS ACL skipped), `Mcp.Tests` `801/801`, `UI.Tests` `605/605`, `Workers.Tests` `352/352`, `Tests` `3,430/3,430` (`2` explicit external provider skipped), `Server.Tests` focused `98/98` (on top of the `2,217/2,217` full Release rerun).
- Gates: `pwsh -NoProfile -File tests/tools/run-safety-invariant-gates.ps1 -SkipRestoreBuild` **Passed** (exit `0`, 71 contract tests, 25 runtime classes, Server/Workers/UI/EventStore loopback + CLI/MCP stdio), `pwsh -NoProfile -File tests/tools/run-security-redaction-ci-gates.ps1` **Passed** (exit `0`, `15/15`), `git diff --check` **Passed**.

#### Deferred

- [x] [Review][Defer] **F22 · Untouched sibling query handlers pass raw `ex` to `_logger.LogWarning` and `GetProviderBindingQueryHandler.SafeCorrelationId` omits `ContainsDiagnosticLeak`** [src/Hexalith.Folders/Queries/Audit/AuditRecordQueryHandler.cs:83] — deferred: pre-existing untouched files outside `d7f4f28e` (`AuditRecordQueryHandler`, `OperationTimelineQueryHandler`, `OperationTimelineEntryQueryHandler`, `WorkspaceTransitionEvidenceQueryHandler`, `GetProviderBindingQueryHandler`).
- [x] [Review][Defer] **F23 · Untouched `MetadataOnlyFolderTree.razor` emits unscreened `fullPath` in `<span title="@fullPath">` when `RedactedField` downgrades a `Visible` `displayName`** [src/Hexalith.Folders.UI/Components/MetadataOnlyFolderTree.razor:55] — deferred: pre-existing untouched component outside `d7f4f28e`.

#### Rejected

- `R21` (`Routes.razor:8-22` pre-auth disclosure check / missing layout / zero tests) — settled in Story 13.2 2026-12-26 code review (`story-fail-safe-fallback-authorization-policy-and-sidecar-only-app-plan.md`); tracked there to avoid duplicate patch bullets.

### 2027-01-02 (Post-patch review of `99171249` and `HEAD` `afdab65c` drift)

> **Code review complete.** 0 `decision-needed`, 6 `patch`, 0 `defer`, 1 rejected.

- Review level: `medium` (4 sharded two-pass subagents across all 55 files of `031a034d..99171249` in cleanroom worktree + 1 cross-cluster seam and post-`99171249..afdab65c` HEAD drift verifier across all 27 overlapping Story 13.6 files; `failed_layers = []`; 0 regressions introduced across the 27 post-`99171249` files on `HEAD` `afdab65c`, including FrontComposer 6.6.1 UI migration and Fluent UI V5 console refactor).
- Cleanroom `HEAD` (`afdab65c`) Release verification:
  - `dotnet build Hexalith.Folders.CI.slnx --configuration Release -p:UseNuGetDeps=true --no-restore -m:4`: **Passed** (`0` warnings, `0` errors).
  - `pwsh -NoProfile -File tests/tools/run-safety-invariant-gates.ps1 -SkipRestoreBuild`: **Passed** (`71/71` contract tests, `25` runtime safety classes, Server/Workers/UI/EventStore loopback checks, CLI/MCP stdio checks).
  - `pwsh -NoProfile -File tests/tools/run-security-redaction-ci-gates.ps1 -SkipRestoreBuild -Configuration Release`: **Passed** (`71` sentinel/redaction + `10` forbidden-field + `257` tenant-cache-key/governance).
  - Formerly Task-9-blocking doc-gate runners now pass on `HEAD` (`afdab65c`): `run-operations-audit-docs-gates.ps1` (`15` tests), `run-provider-error-docs-gates.ps1` (`19` tests), `run-consumer-docs-gates.ps1` (`34` tests).
  - `Pd10ConformanceSetTests`: **Passed** (`26/26`).

#### High-priority patches

- [x] [Review][Patch] **F1 · Prevent false-positive `ContainsDiagnosticLeak` matches on benign 7–11 char uppercase identifiers and words after lowering `Base64Token()` to `{7,}`** [src/shared/SensitiveDiagnostics/ConvergedSensitiveValueFilter.cs:159] — `Inspect` (`62-75`) Base64-decodes benign uppercase tokens (`"TENANT01"` -> `"LC@5=5"`, `"ADMIN001"` -> `"\x003\b7M5"`, `"MANAGER"`, `"CREATED"`, `"HEALTHY"`, `"STARTED"`, `"GRANTED"`, `"REVOKED"`, `"CHECKED"`, `"SEARCH1"`, and phrases containing them) into valid 7-bit ASCII containing `@` or `\x00`, tripping `Diagnostic()` (`180`). This causes `FolderCommandValidator` (`963,1034`) to reject valid commands/display names and `FolderAuditSanitizer` (`112,120`), `EventStore/Program.cs:70`, `FolderProblemDetailsFactory`, `FolderCanonicalPathIdentifier`, and `ConsoleErrorPresenter` to rewrite valid tenant IDs (`"TENANT01"` -> `"tenant_unknown"`) or strip benign correlation/task IDs, violating Case 9 while `ContentNeutralizationTests.cs:182-194` omits uppercase 7–11 char benign controls.
- [x] [Review][Patch] **F2 · Catch `OperationCanceledException` on JSON body reads in `ForgejoHttpApiClient.ReadAuthenticatedUserAsync` and `PreflightLiveVersionAsync`** [src/Hexalith.Folders/Providers/Forgejo/ForgejoHttpApiClient.cs:547-562,603-626] — Post-configured Forgejo `HttpClient.Timeout` (propagated via F12 at `ForgejoHttpApiClientFactory.cs:43-46` to `DeadlineStream`) and `ReadJsonDocumentAsync` (`697-736`) throw `OperationCanceledException` on stalled `200 OK` JSON bodies. Unlike `GetReadinessAsync:121-124` and their own header sends (`524-527,574-581`), both helpers catch only `JsonException` and `IOException`; escaping exceptions bypass `GetReadinessAsync:61`, `CreateRepositoryAsync:194`, and `ValidateRepositoryBindingAsync:326` into `ForgejoProvider` (`258-264,541-547,786-792`), misclassifying preflight body timeouts/cancellations on `CreateRepositoryAsync` as `UnknownProviderOutcome` before `POST` dispatch and readiness/binding body timeouts as non-retryable `ProviderFailureKnown`.
- [x] [Review][Patch] **F3 · Reserve `OctokitGitHubApiClient.CommitAsync`'s fixed 4 post-discovery requests before `POST /git/commits`** [src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClient.cs:588-733] — `CommitAsync` (`588`) discards `ProviderRateLimitingHandler` via the 1-out `TryCreateOperationHttpClient` overload and never validates `BurstLimit >= 5` or atomically calls `admission.TryReserve(4)` before `POST /git/commits` (`637`), unlike `StageFileChangesAsync` (`335-347,435-439`). When `2–4` tokens remain (`used = 26..28` of `30`) or configured limits are `< 5` (`FoldersServiceCollectionExtensions.cs:248-249`), `CommitAsync` creates commits or moves refs on GitHub and then self-denies locally (`671-674,717-721,729-733`) into `UnknownProviderOutcome` (`GitHubProvider.Operations.cs:480-484`) instead of pre-dispatch `NoDispatch`.

#### Medium-priority patches

- [x] [Review][Patch] **F4 · Include `verified.AuthenticationType` in `FoldersIngress.CreateIdentityLimiter` partition key and gate `"eventstore:channel"` on `SidecarChannelScheme`** [src/shared/Ingress/FoldersIngress.cs:135-165] — `CreateIdentityLimiter` keys on `(IsBypassed, IsAuthenticated, Tenant, Actor)` without `verified?.AuthenticationType` ahead of EventStore's `platform` limiter without bypassing `EventStoreAdminReady`, allowing a matching `DaprInternal` or `JwtBearer` principal to share `EventStoreAdminReady`'s `identity` bucket (undermining `EventStoreRateLimitPartition.IsVerifiedAdminReady:22-25`), and reads `"eventstore:channel"` (`153-157`) without checking `SidecarChannelScheme` (`src/Hexalith.Folders.EventStore/Program.cs:133`).
- [x] [Review][Patch] **F5 · Deduplicate `FileCommand.ReadInlineContentAsync` onto `FoldersFileUploadExtensions.ReadInlineCandidateAsync`** [src/Hexalith.Folders.Cli/Commands/File/FileCommand.cs:121-160] — `ReadInlineContentAsync` duplicates the full bounded stream-reading, seekable limit, linked deadline, and streaming-required logic of `FoldersFileUploadExtensions.ReadInlineCandidateAsync` (`src/Hexalith.Folders.Client/Convenience/FoldersFileUploadExtensions.cs:268-302`), which `99171249` widened to `internal` with zero external callers (`src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj:18-21` omits `Hexalith.Folders.Cli`).

#### Low-priority patches

- [x] [Review][Patch] **F6 · Correct the 2026-12-26 post-patch verification runtime class count (`24` -> `25`)** [_bmad-output/initiative-folders/tickets/epic-security-and-operational-hardening/tickets/story-rate-limiting-timeouts-body-caps-and-sensitive-value-filter-plan.md:401] — `tests/tools/run-safety-invariant-gates.ps1:95-106` registers 25 runtime test classes (3 Server, 8 Tests, 6 UI, 3 Client, 2 Workers, 2 CLI, 1 MCP).

#### Post-patch verification (2027-01-02)

- Applied all 6 patches (`F1–F6`) on `main` (rebased onto `1db520da`), scoped `Hexalith.Folders.Client` under `FOLDERS_CLIENT_FILTER` in `Directory.Build.targets`, and regenerated `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml`.
- Release CI build (`Hexalith.Folders.CI.slnx --configuration Release -p:UseNuGetDeps=true --no-restore -m:4`): **Passed** (`0` warnings, `0` errors).
- Full Release test suites (`bin/Release/net11.0/*.dll -noLogo -noColor`): `Contracts.Tests` `750/750` (`Pd10ConformanceSetTests` `26/26`, `SafetyInvariantGateTests` `71/71`), `EventStore.Tests` `280/280`, `Client.Tests` `481/481`, `Cli.Tests` `895/895` (`7` Windows/macOS ACL skipped), `Mcp.Tests` `803/803`, `UI.Tests` `641/641`, `Workers.Tests` `372/372`, `Tests` `3,441/3,441` (`2` explicit external provider not run), `Server.Tests` `2,254/2,254` (`11` explicit Keycloak not run) — **9,917 passed, 0 failed**.
- Gates: `run-safety-invariant-gates.ps1 -SkipRestoreBuild` **Passed** (exit `0`, `71` contract tests, `25` runtime classes, Server/Workers/UI/EventStore loopback + CLI/MCP stdio), `run-security-redaction-ci-gates.ps1 -SkipRestoreBuild -Configuration Release` **Passed** (`71` + `10` + `257`), `run-operations-audit-docs-gates.ps1` **Passed** (`15`), `run-provider-error-docs-gates.ps1` **Passed** (`19`), `run-consumer-docs-gates.ps1` **Passed** (`34`), `dotnet format whitespace/analyzers --verify-no-changes` **Passed**, `git diff --check` **Passed**.

#### Rejected

- `R4` (`src/shared/Ingress/FoldersIngress.cs:274-276` in `99171249` — `IsProbe` non-GET/body bypass) — refuted on current `HEAD` (`afdab65c`): already fixed by commit `3a1f997d` at `src/shared/Ingress/FoldersIngress.cs:282-287`.
