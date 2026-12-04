# Epic 13 Context: Security and Operational Hardening

<!-- Compiled from planning artifacts. Edit freely. Regenerate with compile-epic-context if planning docs change. -->

## Goal

Qualify the security and operational behavior of capabilities already in scope. Release depends on one supported production profile demonstrably enforcing its boundaries, reporting real dependency health, and recovering within the approved limits. This epic adds no product capability, does not count toward product completion, and does not duplicate Workstream 11.

## Stories

- Story 13.1: Forgejo SSRF egress guard for private and metadata IPs
- Story 13.2: Fail-safe fallback authorization policy and sidecar-only app port
- Story 13.3: Credential file 0600 permissions
- Story 13.4: Real readiness snapshot source and UI health endpoints
- Story 13.5: Wire alert instruments and production Dapr state store and resiliency
- Story 13.6: Rate limiting, timeouts, body caps, and sensitive-value filter convergence
- Story 13.7: Deliver the Supported Production Profile and Recovery Drill

## Requirements & Constraints

- NFR74–NFR84 are release obligations, not evidence of current behavior. Verify secure bearer transport and credential storage, provider destination controls, fail-closed authorization, untrusted-content isolation, restart and replica convergence, dependency readiness, and observable failure and recovery.
- Verify the actual registered transports and deployed host composition with allowed and denied controls. Fakes, constant success, configuration alone, and in-memory state cannot substantiate production claims. Audit, errors, traces, and evidence must exclude secrets and unauthorized resource existence. Classify release evidence as automated, operational, approval-bound, or reference-pending and assign owners to non-automated items.
- Real readiness reports dependency availability, freshness, and degradation. Missing or stale observations cannot imply readiness. Liveness stays independent. Exercise dependency loss, projection lag, restart, and recovery and verify that replica convergence remains within its approved bound.
- Bound resource use before expensive effects across ingress and provider calls. Propagate cancellation, bound backoff and queues, and apply consistent sensitive-value filtering across hosts and surfaces. Treat repository and workspace content as untrusted at command, path, template, and rendering boundaries.

## Technical Decisions

- One provider destination policy covers production registration and readiness, then applies at every connection for Octokit and Forgejo, including later operations. Require HTTPS and configured ports. Normalize host and IP literals, reject user-info and fragments, validate every resolved address before selecting one, and connect only to a validated address. Revalidate on reconnect while keeping TLS name validation and SNI tied to the original host. Never inherit ambient proxies.
- Disable automatic redirects. Recheck destination policy before following any permitted redirect and refuse changes in scheme, canonical host, or effective port on credential-bearing calls. Production qualification exercises both registered handlers and verifies that the approved origin receives the request directly while the proxy and cross-authority destination receive no credentials. Destination denial is the non-disclosing `endpoint_destination_prohibited`/422. A private exception requires an exact host on a named environment allow-list, a matching egress rule, Security and Architecture review, and sponsor approval.
- Authenticate before evaluating authority and before protected resource lookup. In v2, absent authentication yields 401, a fresh negative fact yields safe denial 404, and stale, conflicting, incomplete, or unavailable authority yields retryable 503. Require HTTPS or explicitly approved loopback for bearer transport. Protect routes by default and expose only liveness publicly. Isolate Dapr callbacks on a separate loopback listener with a per-workload shared secret and constant-time app-token checking, alongside sidecar mTLS and deny-by-default policy.
- Local credential writes and replacement preserve owner-only access before any secret becomes visible. Use highly available PostgreSQL v2 for transactional actor state and a separate durable replicated broker, never Redis as authoritative state. Wire bounded tenant-safe release alert signals and verify fault emission and recovery.
- Qualify production-shaped topology without unsupported singleton dependencies. Regional recovery must establish RPO within five minutes and RTO within four hours, with continuous WAL/PITR, independent encrypted recovery points retained for 35 days, separately controlled keys, and a signed monotonic safety export. Reapply later deletion and legal-hold dispositions and reconcile projections before admission. Fail closed on a missing or invalid integrity chain.

## UX & Interaction Patterns

Keep the console read-only and metadata-only. Show known, unavailable, stale, and degraded conditions distinctly with accessible text. Do not expose credentials, endpoint secrets, or protected evidence to unauthorized callers. The proposed hardening indicators for authority, revocation, provider budgets, and saturation are design assumptions until supported by real evidence.

## Cross-Story Dependencies

Durable state and projections from 12.1–12.2 support readiness, alerting, and production-profile proof. Readiness also depends on the fail-safe authorization boundary. EventStore's versioned recovery capability is a prerequisite for production persistence and recovery qualification. The production-profile aggregate follows 13.1–13.6 and all unresolved prerequisites.

OQ11 gates NFR79–NFR81 on durable operation. OQ12 gates deployed hardening for NFR74–NFR78 and NFR82–NFR84. OQ13 verifies the existing C1/C4/C5 and SM4/SM5 envelope on the same named profile and commit, without redefining targets. Keep the two approval packages separate.
