---
ticket: '6'
created: '2026-12-17'
status: ready-for-dev
baseline_revision: '75342a54011f8f8ba99233d3da3db410c17a18c5'
route: full
route_source: pinned
risk: high
last_completed_task: 0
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
- **Status:** [ ]
- **Work:** Create shared compile-included canonical filter (`src/shared/SensitiveDiagnostics/ConvergedSensitiveValueFilter.cs`, plus normalization helper if split cleanly one-type-per-file) compiled into `Contracts`, `Folders`, `EventStoreExtensions`, `Server`, `Workers`, `Client`, `Cli`, `Mcp`, `UI`, and `ServiceDefaults` without altering `scaffold-project-references.xml`.
  - Include normalized decoding before token/pattern matching: Unicode NFC normalization + zero-width character stripping, single-pass URL `%XX` decoding, JSON `\uXXXX`/`\/` unescaping, and bounded Base64 token window inspection (preserving existing `FolderSensitiveDiagnosticDetectorTests` pass/fail guarantees while preventing false positives on safe dotted identifiers/version tokens/`provider_rate_limited` etc.).
  - Cover all `audit-leakage-corpus.json` patterns including `AKIA`/`ASIA` (fixing corpus #1 miss), unanchored `glpat-`/`gh[pousr]_`/`github_pat_` (fixing `OrganizationProviderBindingSecretDetector`), RFC-valid JWT (`eyJ...` header), PEM private keys, Bearer/Basic headers, credentialed URLs, connection strings, diffs, and path/email leaks (`ContainsSecret` vs `ContainsDiagnosticLeak`).
  - Route `FolderAuditSanitizer`, `FolderSensitiveDiagnosticDetector`, `OrganizationProviderBindingSecretDetector`, `DecoratedCommandContentEvidence`, `FolderCommandValidator`, `ProviderReadinessValidationService`, `InMemoryProviderReadinessEvidenceStore`, `ProviderCapabilityProfileFactory`, `RepositoryBindingReplayed`, `ForgejoSafeTargetFingerprint`, `GitHubSafeTargetFingerprint`, `MemoriesSemanticIndexingPort`, `AdapterCore.MetadataOnlyJson`, `Cli.MetadataOnlyJson`, and `Mcp.MetadataOnlyJson` through the single shared detector (removing partial copies; zero banned `SensitiveMetadataClassifier`/`RedactingFormatter` names).
- **Verify:** `dotnet test` filtering sensitive-detector, false-positive/negative, encoding/normalization, and `audit-leakage-corpus.json` suites + existing `Contracts.Tests` redaction & docs tests.
- `[x]` Traces to AC1, `R1..R13`, `SEC-12`, `HXF-SEC-006`, `NFR70`, `NFR71`, `NFR73`, `NFR84`.

### Task 2: Enforce Redaction & Metadata-Only Logging Across Server, Queries, Telemetry, Audit & Errors
- **Status:** [ ]
- **Work:** Audit and fix every un-redacted channel discovered in Server and `Folders`:
  - Fix `AuditEndpoints.cs` and `FoldersDomainServiceEndpoints.cs` (`redactSensitive: true` / full redaction); route `GatewayQueryExecutionSupport.Redact`, `FolderProblemDetailsFactory`, `FolderAuditEndpointFilter`, `TenantScopedDiagnosticsQueryHandler`, and `FolderScopedDiagnosticsQueryHandler` through the converged filter.
  - Eliminate raw `Exception` arguments passed directly to `ILogger` (`AuditTrailQueryHandler`, `WorkspaceFileContextQueryHandler`, diagnostics query handlers) — log sanitized type/error-code/correlation metadata only.
  - Fix `BearerTokenDelegatingHandler` in UI to reuse `BearerTransportPolicy` scheme/HTTPS validation.
- **Verify:** Add channel-sweep integration tests running every `audit-leakage-corpus.json` sentinel (plus encoded variants) through REST errors, REST queries, audit, diagnostics, Workers indexing, UI disclosure, CLI output, MCP output, and structured logs/telemetry sinks.
- `[x]` Traces to AC1, `HXF-SEC-006`, `NFR70`, `NFR71`, `NFR73`.

### Task 3: Server Ingress Hardening — Kestrel Limits, SEC-10 Rate Limiter, Timeouts & Cancellation
- **Status:** [ ]
- **Work:** Wire ASP.NET Core / Kestrel protection in `FoldersServerHostComposition.cs` & `FoldersServerServiceCollectionExtensions.cs` (and configurable `FoldersServerIngressOptions`):
  - Configure Kestrel limits: `MaxRequestBodySize` default (`65,536` B for JSON/control endpoints; route-level `[RequestSizeLimit]` / per-endpoint cap `524,288` B for `PutFileInline` base64 JSON and `1,048,576` B for D-9 stream & Dapr CloudEvent routes), `RequestHeadersTimeout` (`10s`), `KeepAliveTimeout` (`60s`), `MinRequestBodyDataRate` (`240 B/s`, `5s` grace).
  - Add bounded request buffering helper replacing raw `request.EnableBuffering()` in `ForwardCloudEventPubSubNameAsync` and uncapped `ReadFromJsonAsync<T>` across domain/readiness/context endpoints so oversized bodies return safe canonical `413` BEFORE deserialization or handler execution.
  - Add `AddRateLimiter` / `UseRateLimiter` (after `UseAuthentication`, before endpoint handlers) keyed strictly on verified `(Exempt[/health,/alive,/ready], TenantId, ActorId)` (`SEC-10`) using sliding window (`1000 / 60s` default) + chained global `ConcurrencyLimiter` (`QueueLimit = 0` or bounded wait), with `OnRejected` emitting safe `429` ProblemDetails + `Retry-After` without resource existence leakage.
  - Add `AddRequestTimeouts` / `UseRequestTimeouts` (`30s` default policy) + fix the 3 bare `catch (OperationCanceledException) { throw; }` blocks in `FoldersDomainServiceEndpoints.cs` (`1443`, `3442`, `3649`) to `when (cancellationToken.IsCancellationRequested)` or map timeout cancellation cleanly to canonical `408`.
- **Verify:** Below/at/above limit tests, burst/concurrency storm tests, wrong-tenant denial tests (401/404 preserved under limits), raw TCP Slowloris slow-body/header tests, pre-handler `413` body-cap tests proving zero downstream calls, and timeout/cancellation tests.
- `[x]` Traces to AC1, `SEC-10`, `HXF-SEC-005`, `C4`, `C13`, `NFR1`, `NFR2`, `NFR25-NFR28`, `NFR58`.

### Task 4: Workers Host Hardening & Cancellation Safety
- **Status:** [ ]
- **Work:** Harden `FoldersWorkersHostComposition.cs` and `FoldersWorkersModule.cs`:
  - Configure Kestrel limits (`MaxRequestBodySize = 1_048_576` for Dapr envelopes, `MinRequestBodyDataRate`, `RequestHeadersTimeout`), `AddRateLimiter` / `UseRateLimiter` (bounded Dapr worker concurrency & per-subscription window), and `AddRequestTimeouts` / `UseRequestTimeouts`.
  - Audit `RepositoryProvisioningProcessManager`, `FoldersSemanticIndexingEventProcessor`, and `MemoriesSemanticIndexingPort` to enforce timeout/`CancellationToken` propagation, bounded payload reads, and converged sensitive filtering on all error/diagnostic paths.
- **Verify:** Workers host ingress limit, rate-limit/concurrency shedding, timeout cancellation, and semantic indexing leakage tests.
- `[x]` Traces to AC1, `HXF-SEC-005`, `HXF-SEC-006`, `NFR25-NFR30`, `NFR58`.

### Task 5: UI Host, BFF HTTP Client & Razor Content-Neutralization Hardening
- **Status:** [ ]
- **Work:**
  - Add Kestrel limits (`MaxRequestBodySize = 65_536`, `MinRequestBodyDataRate`, `RequestHeadersTimeout`), `AddRateLimiter`/`UseRateLimiter`, and `AddRequestTimeouts`/`UseRequestTimeouts` in `Hexalith.Folders.UI` (`Program.cs` / `CompositionRoot.cs`), plus `HttpClient` connect/request timeout (`30s`) and bounded `MaxResponseContentBufferSize` (`1_048_576` B) on UI backend client calls.
  - Escape `@FolderId` and `@Folder` with `Uri.EscapeDataString(...)` in Razor `href` attributes across `Workspace.razor`, `FolderDetail.razor`, `AuditTrail.razor`, `OperationTimeline.razor`, and `IncidentStream.razor`.
- **Verify:** bUnit/integration tests for UI BFF timeout/429 handling, rate/body caps, XSS/template-injection rendering invariance, and escaped route `href` output.
- `[x]` Traces to AC1, AC2, `HXF-SEC-005`, `NFR25-NFR28`, `NFR78`.

### Task 6: Client SDK, CLI & MCP Transport Hardening
- **Status:** [ ]
- **Work:**
  - Configure `SocketsHttpHandler.ConnectTimeout` (`5s`), `HttpClient.Timeout` (`30s`), and `MaxResponseContentBufferSize` (`1_048_576` B) in `FoldersClientServiceCollectionExtensions.cs`, `Cli/Composition/FoldersClientFactory.cs`, and `Mcp/Composition/FoldersClientRegistration.cs`.
  - Add bounded pre-read byte checks before buffering file/JSON arguments/stdin/streams in `Cli` (`CommandPipeline`, `FileCommand`) and `Mcp` (`ToolPipeline`, `FileTools`, `ContextTools`) matching C4/D-9 (`65,536` / `262,144` / `1,048,576` B) with fail-fast safe errors.
  - Catch `OperationCanceledException`, `TaskCanceledException`, and `HttpRequestException` cleanly in `CommandPipeline` and `ToolPipeline`, preserving canonical `FoldersExitCodes`, `FailureKindProjection`, metadata-only output, and stdio cancellation propagation.
- **Verify:** `Client.Tests`, `Cli.Tests`, and `Mcp.Tests` covering connect/request timeout, cancellation propagation, `429` + `Retry-After` handling, oversized request rejection before HTTP send, oversized response truncation guard, and malformed input neutralization.
- `[x]` Traces to AC1, `NFR25-NFR28`, `NFR58`, `NFR70`, `C4`.

### Task 7: Provider I-8 Tenant & Global Token Buckets, Bounded Retry/Backoff & C12 Drift Signal
- **Status:** [ ]
- **Work:** Create `src/Hexalith.Folders/Providers/RateLimiting/` (`IProviderRateLimiter`, `TokenBucketProviderRateLimiter`, `ProviderRateLimitingOptions`, `ProviderRateLimitLease`, `ProviderRateLimitChaosTelemetry` — one type per `.cs` file) using `System.Threading.RateLimiting.TokenBucketRateLimiter`:
  - Per-tenant bucket + global reconciliation/provider bucket integrated into Forgejo (`ForgejoHttpApiClient*`, `ForgejoSmartHttpGitTransport`) and GitHub (`OctokitGitHubApiClient`) outbound operations and `RepositoryProvisioningProcessManager`.
  - Bounded pre-dispatch-only retry/backoff/jitter honoring clamped `RetryAfter` (`Retry-After` within inline cap else fail cleanly with `ProviderRateLimited` + retry guidance); NEVER retry post-dispatch mutations (`unknown_provider_outcome` / `reconciliation_required`).
  - Track sustained 429 ratio/streak per provider/tenant window and emit C12 drift signal via `FolderTelemetryEmitter` (giving `RecordProviderFailure` / drift instrumentation real live callers without breaking alert-signal doc parity).
- **Verify:** Unit & integration tests for tenant isolation under single-tenant exhaustion, global bucket backpressure, bounded retry/jitter for pre-dispatch reads vs zero-retry on post-dispatch mutations, and bounded synthetic 429 storm + C12 drift signal assertion.
- `[x]` Traces to AC2, `I-8`, `C12`, `PG1-PG3`, `NFR31-NFR36`, `FR38`, `FR55`.

### Task 8: Provider Rate-Limit Chaos Gate, Content Neutralization (`NFR78`) Gate & Deployed-Host Verification
- **Status:** [ ]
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

- Planned commands (post-approval after implementation):
  - `python3 scripts/generate-pd10-v2-conformance-set.py --repository-root .`
  - `dotnet build Hexalith.Folders.CI.slnx --configuration Release -p:UseNuGetDeps=true -warnaserror`
  - `dotnet test` across `Contracts.Tests`, `Folders.Tests`, `Server.Tests`, `Workers.Tests`, `Client.Tests`, `Cli.Tests`, `Mcp.Tests`, `UI.Tests`, `IntegrationTests` (Release `-p:UseNuGetDeps=true`)
  - Offline CI gate runners (`run-safety-invariant-gates.ps1`, `run-security-redaction-ci-gates.ps1`, `run-operations-audit-docs-gates.ps1`, `run-provider-error-docs-gates.ps1`, `run-consumer-docs-gates.ps1`, `run-contract-parity-ci-gates.ps1`)
