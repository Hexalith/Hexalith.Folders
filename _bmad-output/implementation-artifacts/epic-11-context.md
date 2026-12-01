# Epic 11 Context: Domain-Focus Platform Alignment

<!-- Compiled from planning artifacts. Edit freely. Regenerate with compile-epic-context if planning docs change. -->

## Goal

Remove Folders-local copies of shared Hexalith platform capabilities by adopting pinned Commons, EventStore, FrontComposer, and Memories primitives, deleting the local ServiceDefaults project, and strengthening behavioral governance and cross-repository verification while preserving supported REST, SDK, CLI/MCP, and UI contracts. This technical enabler adds no product scope and is excluded from product-completion metrics; durable source state and product projections remain with Epics 12, 4, 6, and 10.

## Stories

- Story 11.1: Establish refactor baseline and governance pin map
- Story 11.2: Inventory, assign, and pin platform prerequisites
- Story 11.3: Apply wire-preserving repository hygiene
- Story 11.4: Consolidate Server transport, envelope, and route helper duplication
- Story 11.5: Consolidate domain and provider helper duplication
- Story 11.6: Consolidate CLI/MCP adapter core and secure bearer transport
- Story 11.7: Consolidate deterministic time, context, and path test helpers
- Story 11.8: Adopt Commons/EventStore primitives in the Folders domain
- Story 11.9: Delete Hexalith.Folders.ServiceDefaults and consume Commons.ServiceDefaults
- Story 11.10: Adopt EventStore admission and subscription-mapping seams
- Story 11.11: Adopt FrontComposer user-context, token, OIDC, and shared-shell helpers
- Story 11.12: Modernize the generated client and shared idempotency/ULID helpers
- Story 11.13: Delete obsolete local code and synchronize planning/maintenance documents
- Story 11.14: Adopt Memories publication and search-client seams
- Story 11.15: Maintain the DCP-capable cross-repository verification lane
- Story 11.16: Replace brittle governance and CI pins with behavioral gates
- Story 11.17: Consolidate EventStore gateway doubles and rejection conformance
- Story 11.18: Consolidate provider and repository fakes in Folders.Testing
- Story 11.19: Adopt Fluent UI tables, controls, icons, loading, and layout primitives
- Story 11.20: Record AppHost, ServiceDefaults, query-handler, and tenant-semantic ADRs
- Story 11.21: Run final boundary, package, test, E2E, accessibility, and governance verification

## Requirements & Constraints

Preserve tenant isolation, metadata-only evidence, contract parity, observability, accessibility, traceability, and maintainability. Authentication and the EventStore envelope supply authoritative tenant context; payload tenant IDs are validation inputs. Authenticate before checking authority availability and permission; authorize before protected-resource lookup, observation, or effect, keeping v2 denials non-disclosing (401 unauthenticated, byte-equivalent 404 safe denial, retryable 503 authority unavailable) and reauthorizing before asynchronous effects. Events, logs, traces, metrics, diagnostics, errors, and evidence exclude bodies, diffs, credentials, secrets, and cleartext confidential values (irreversible tenant-scoped HMAC correlation tokens apply at event write).

Preserve provider behavior, deterministic identities, failure categories, cancellation, and C9 redaction and shared secret filtering; provider correctness, search optimization, and reserved-tenant policy stay with their owning stories. Capture baseline builds, tests, formatting, inventories, pins, and blockers before edits without reverting unrelated changes. Upstream prerequisites need owner, upstream reference, pinned release or full SHA, availability, consumer, and verification; inventory work authorizes no upstream code or dependency mutations.

`Hexalith.McpCli` is the sole target CLI/MCP surface, dispatching decorated Contracts through the EventStore Gateway rather than wrapping the SDK or REST. Proprietary Folders CLI/MCP adapters and their shared core are frozen compatibility surfaces receiving safety/continuity fixes only (bearer hardening and shared core landed; no further adapter-core work is planned, and McpCli owns its transport safety). Legacy evidence cannot satisfy release CLI/MCP acceptance; enrollment and retirement require approved inventories and replacement/withdrawal gates preserving C13 lifecycle, authorization, idempotency, status, error, and audit semantics.

Governance and CI gates must reject unsafe counterexamples, consume generated inventories instead of hard-coded counts or fragile text, retain fresh named approvals and blocking full-lane coverage, and never weaken or fail open. Test doubles and fakes supply component evidence only; durable-state, provider, and deployed-path proof require real evidence, and blocked lanes stay explicit.

## Technical Decisions

Folders owns domain policy, aggregates, provider ports, authorization/idempotency semantics, and product projections; Tenants owns tenant authority; EventStore owns durable events, admission, single-writer execution, subscriptions, upcasting, and event-write tokenization; Commons owns cross-cutting primitives and service defaults; FrontComposer owns shell/identity/token helpers; Memories owns derived publication and search-client seams (never Folders authority). Domain writes use EventStore; core domain packages cannot retain `Dapr.Client` or `Octokit` without a documented ADR exception.

Adopt pinned shared APIs—Commons primitives, `Hexalith.Commons.ServiceDefaults`, EventStore admission/subscription seams, FrontComposer helpers, and Memories seams—before deleting local copies, updating probes, manifests, tests, and inventories in lockstep while preserving publication identity, retryability, redaction, routing, and query contracts. Target `.NET 11` with SDK/package versions centralized in `global.json`, `Directory.Packages.props`, and the Builds catalog, keeping both Debug/project-reference and package-mode Release/NuGet builds (including packaged AppHost route-inventory/owner-catalog checks) green.

Generate clients, idempotency helpers, fixtures, and parity inventories from the OpenAPI 3.1 Contract Spine rather than hand-editing outputs. Run NSwag and its helper postprocessor in an isolated private output directory and compare final bytes so concurrent builds see unchanged tracked bytes across normal and interrupted runs. SDK modernization (`System.Text.Json`, Commons ULID/hash helpers, no Newtonsoft in packable surfaces) targets the approved v2 spine, preserves `ProblemDetails` and idempotency vectors, and never silently selects v1. Legacy bearer transport permits HTTPS and permits HTTP only on exact case-insensitive `localhost` or literal IP loopback addresses, rejecting other destinations before token emission. Record AppHost, ServiceDefaults, query-handler, and reserved-tenant decisions in ADRs without creating runtime evidence, rewriting history, or transferring projection ownership.

## UX & Interaction Patterns

Keep the operations console read-only, metadata-only, and hosted as a Blazor Web App (Interactive Server) in `FrontComposerShell` with shared identity/OIDC/token helpers and Fluent UI Blazor V5 primitives (`FluentDataGrid`, controls, icons, loading, layout). Add no mutation, file-content, credential-reveal, or repair paths.

Preserve the five operator dispositions (`available`, `auto-recovering`, `degraded-but-serving`, `awaiting-human`, `terminal-until-intervention`) and keep **withheld** (non-recoverable confidential token), **redacted** (lock affordance), **inaccessible**, **unknown**, **stale**, **unavailable**, **denied**, and **failed** states visually and screen-reader distinct. Keep refusal vs. authority-unavailable envelopes non-disclosing with copyable monospaced correlation references, freshness timestamps on stale data, stable loading states, and blocking WCAG 2.2 AA, keyboard, non-color cue, responsive, and 125/150/200-percent zoom coverage.

## Cross-Story Dependencies

The planning manifest governs lifecycle status, execution ranks, prerequisites, and authorization; frozen build-spec status reflects bounded workflow output, not whole-story closure. `DEC-A8-HOLD` is satisfied (`general_execution_hold: false`), while `ordinary_story_execution_authorized: false` and per-story `execution_authorization_status: held` continue to gate remaining Epic 11 stories unless separately authorized. Accepted Story 11.2 gates platform-consumption stories (11.5, 11.8–11.12, 11.14, 11.15); accepted Story 11.3 gates Story 11.16. Story 1.17 (v2 rollout, currently `V1Only` pending operational entry and owner decision) gates Stories 11.4, 11.6, and 11.12; landed bearer-safety work does not release Story 11.6.

Within Epic 11, Story 11.7 precedes Stories 11.17 and 11.18; Story 11.11 precedes Story 11.19; Stories 11.8–11.12 and 11.14 precede Story 11.13; Stories 11.9 and 11.13 precede Story 11.20; and Stories 11.13–11.20 precede Story 11.21 (final boundary, dual-mode build, package, v2 contract, test, E2E, accessibility, and governance verification). Across epics, Story 11.10 feeds Story 5.13 (McpCli Gateway admission) and is not a convergence dependency for Epics 4, 6, or 10; Story 5.15 (not 11.13) retires legacy CLI/MCP binaries and their shared core; and Story 11.15 maintains the shared DCP-capable lane consumed by Stories 4.18–4.21, 4.23, 10.8, and 11.21 with exact pins, composition, commands, persisted-state/restart assertions, and honest blockers. Seam adoption cannot close product projections or FR58.
