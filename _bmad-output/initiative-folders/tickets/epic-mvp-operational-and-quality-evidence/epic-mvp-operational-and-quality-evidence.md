---
type: "epic"
title: "MVP Operational and Quality Evidence"
parent: "initiative-folders"
covers: ["R14", "R30", "R59", "R60", "R61", "R62", "R63", "R64", "R65", "R66", "R67", "R68", "R69", "R70", "R71", "R72", "R73", "R74", "R75", "R76", "R77", "R78", "R79", "R80", "R81", "R82", "R83", "R84", "R85", "R86", "R87", "R88", "R89", "R90", "R91", "R92", "R93", "R94", "R95", "R96", "R97", "R98", "R99", "R100", "R101", "R102", "R103", "R104", "R105", "R106", "R107", "R108", "R109", "R110", "R111", "R112", "R113", "R114", "R115", "R116", "R117", "R118", "R119", "R120", "R121", "R122", "R123", "R124", "R125", "R126", "R127", "R128", "R129", "R130", "R131", "R132", "R133", "R134", "R135", "R136", "R137", "R138", "R139", "R140", "R141", "R142"]
sources: ["_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md"]
after: []
status: "done"
risk: "medium"
---

# MVP Operational and Quality Evidence

## Description

Release stakeholders can verify that the MVP satisfies security, tenant isolation, parity, provider compatibility, Dapr policy, retention, observability, capacity, accessibility, documentation, package-traceability, and NFR traceability evidence before production acceptance.

## Outcome

Release stakeholders can verify that the MVP satisfies security, tenant isolation, parity, provider compatibility, Dapr policy, retention, observability, capacity, accessibility, documentation, package-traceability, and NFR traceability evidence before production acceptance.

## Requirements

- R1 (parent R14, FR14): Archived-folder views retain each metadata-only lifecycle, audit, lock, timeline, and last-commit field for that field's C3 data-class period. When one class expires before another, the view omits the expired field and exposes its safe retention-expired marker; it never extends a shorter class to match seven-year audit retention. File content, credentials, and unauthorized existence remain hidden.
- R2 (parent R30, FR30): Platform-owned automatic cleanup begins only after task-terminal closure and no active task, retries safely without caller action, and deletes temporary working files at the C3 seven-day boundary. Dirty, unknown-provider-outcome, and reconciliation-required workspaces are not cleanup-eligible. Failed/inaccessible closure records final metadata-only evidence and operator disposition before starting the seven-day observation window. Authorized callers can inspect pending, retrying, completed, or failed cleanup with reason, retryability, timestamp, and correlation ID; cleanup failure escalates to operators but never deletes required audit evidence. User-triggered cleanup/repair is not MVP.
- R3 (parent R59, NFR1): Tenant isolation must be enforced on every command, query, event, read-model view, lock, repository binding, context query, cleanup view, asynchronous provider side effect, and audit record. No incoming webhook ingestion exists in MVP.
- R4 (parent R60, NFR2): Cross-tenant access leaks are zero-tolerance defects. No object from tenant A may be retrievable, inferable, lockable, committed, queried, audited, or visible from tenant B.
- R5 (parent R61, NFR3): Tenant isolation tests must cover API responses, errors, events, logs, metrics labels, projections, cache keys, lock keys, temporary paths, provider credentials, repository bindings, asynchronous work, audit records, index results, and context-query results.
- R6 (parent R62, NFR4): File contents, diffs, prompts, provider tokens, credential material, secrets, remote URLs with embedded credentials, generated context payloads, and unauthorized resource existence must not appear in events, logs, traces, metrics, projections, diagnostics, audit records, provider payload snapshots, exception messages, command arguments, or console responses.
- R7 (parent R63, NFR5): Secrets and sensitive payloads must be redacted at source, with automated sanitizer tests and forbidden-field scanning in CI.
- R8 (parent R64, NFR6): Authorization denials must use safe error shapes that avoid unauthorized resource enumeration.
- R9 (parent R65, NFR7): Every mutation and asynchronous side effect must revalidate current tenant, folder, delegated-actor, binding, and credential authority before touching a protected resource; revocation fails closed and changes any held lock to revoked/inaccessible.
- R10 (parent R66, NFR8): Paths, repository names, branch names, and commit messages are tenant-sensitive by default. Authorized tenant members and tenant-scoped operators with need-to-know may view them; cross-tenant/external diagnostics redact them. A tenant confidential override replaces cleartext at event write, before persistence, with a stable tenant-scoped correlation token that preserves equality/linkage across authorized incident records but cannot reveal the original value; no cleartext confidential value is ever made durable. Redacted, hidden, unknown, missing, stale, and unavailable remain visibly distinct.
- R11 (parent R67, NFR9): Credential references must be validated and displayed only as non-secret identifiers or status indicators.
- R12 (parent R68, NFR10): Provider credentials and repository bindings must be tenant-scoped and must not be reused across tenants, even if repository URLs appear identical.
- R13 (parent R69, NFR11): Provider credentials must use the least privilege required for supported lifecycle operations and must be validated against required provider capabilities before use.
- R14 (parent R70, NFR12): Build, dependency, package, and generated SDK artifacts must be traceable to source and must not include secrets or tenant data.
- R15 (parent R71, NFR13): Workspace lifecycle uses only the canonical lowercase wire states defined in the Glossary; lock state and generic operation-execution status are separate dimensions and must be labeled as such.
- R16 (parent R72, NFR14): Every accepted operation exposes operation identity, workspace lifecycle, applicable lock state, projection freshness, and a terminal or inspectable non-terminal outcome.
- R17 (parent R73, NFR15): Repository-backed task lifecycle operations must leave an inspectable final or intermediate state after interruption, provider failure, commit failure, lock contention, read-model lag, or retry.
- R18 (parent R74, NFR16): When an external effect is unconfirmed, the workspace immediately enters `unknown_provider_outcome` and permits only bounded automatic read-only checks; exhausted or conflicting evidence moves the workspace to `reconciliation_required`, blocks retry, mutation, and takeover, and requires human escalation. These states never collapse into a generic failure.
- R19 (parent R75, NFR17): Idempotency keys are required for every mutating Contract Spine operation; non-mutating operations reject them.
- R20 (parent R76, NFR18): While the idempotency record is unexpired within its declared retention tier, a repeated call with the same key and equivalent payload must return the same logical result, and the same key with a conflicting payload must return an idempotency conflict. After expiry, either form of key reuse returns `idempotency_key_expired`, requires state refresh, and never executes automatically as a new request.
- R21 (parent R77, NFR19): Idempotent lifecycle operations must not create duplicate domain events, duplicate provider writes, duplicate file changes, duplicate repositories, or duplicate commits.
- R22 (parent R78, NFR20): Lock acquisition is deterministic and limited to one active writer per managed tenant plus canonical provider/repository identity plus normalized target ref; aliases resolving to that identity collide.
- R23 (parent R79, NFR21): Lock behavior must define conflict response, lease duration, renewal behavior, expiry behavior, cleanup after failed commit, and whether commit releases the lock.
- R24 (parent R80, NFR22): Lock contention, stale locks, abandoned locks, and interrupted tasks must produce deterministic status, retry eligibility, reason code, timestamp, and correlation ID.
- R25 (parent R81, NFR23): A successful committed state requires provider-confirmed durable update of the bound remote/ref. A timeout or unconfirmed remote result first moves the workspace to `unknown_provider_outcome`; only exhausted or conflicting bounded evidence checks move it to `reconciliation_required`, and neither state permits blind retry.
- R26 (parent R82, NFR24): Failure visibility must expose state, cause category, retryability, and correlation ID without providing automated remediation in MVP.
- R27 (parent R83, NFR25): Command submission must acknowledge accepted lifecycle commands within 1 second p95 before asynchronous provider or workspace work continues.
- R28 (parent R84, NFR26): Status and audit summary queries must return within 500 ms p95 for bounded MVP inputs.
- R29 (parent R85, NFR27): Context queries must return within 2 seconds p95 for bounded MVP inputs.
- R30 (parent R86, NFR28): Performance targets apply to bounded MVP inputs and control-plane responses. Targets must be validated against implementation benchmarks and recalibrated before release if provider or runtime constraints make the initial target misleading.
- R31 (parent R87, NFR29): Provider and workspace operations may complete asynchronously when external Git provider latency or workspace size exceeds interactive response budgets; callers must receive operation identity and status visibility rather than blocking indefinitely.
- R32 (parent R88, NFR30): Context queries accept at most 100 requested paths; return at most 2,000 tree entries or 500 search/glob results; allow at most 262,144 bytes for one bounded range and 1,048,576 serialized bytes for the aggregate response; and stop after 2 seconds of server execution. Excess input returns the stable input-limit result without partial execution. Supported result truncation occurs only after authorization/path filtering and sets one `isTruncated` flag; file content is never silently truncated.
- R33 (parent R89, NFR31): Query-limit audit evidence includes family, configured limit, actual count/bytes, elapsed time, truncation, safe category, and correlation ID, but excludes raw query text, file content, path lists, and unauthorized existence.
- R34 (parent R90, NFR32): File tree, search, glob, metadata, and bounded range queries must protect the service from unbounded workspace scans.
- R35 (parent R91, NFR33): Large file and binary handling limits must be explicit before MVP release; unsupported files must fail with stable policy errors rather than causing unbounded processing.
- R36 (parent R92, NFR34): Provider calls must use explicit timeout budgets, retry limits, and backoff caps.
- R37 (parent R93, NFR35): Provider calls must report timeout, rate-limit, unavailable, partial-success, and unknown-outcome states rather than leaving callers waiting indefinitely.
- R38 (parent R94, NFR36): Provider rate-limit responses must preserve retry hints where available and expose retry-after or classified retryability.
- R39 (parent R95, NFR37): The MVP release calibration must support 4 concurrent tenants, 2 folders per tenant, 2 active workspaces per tenant, 2 concurrent agent tasks per tenant, and at least 1 lifecycle operation per second without cross-tenant or cross-task interference.
- R40 (parent R96, NFR38): Folder and workspace operations must be scoped by tenant and folder boundaries rather than relying on a single global operation bottleneck.
- R41 (parent R97, NFR39): Audit, timeline, and file-context projections must remain queryable as folder history grows.
- R42 (parent R98, NFR40): Large batches of file operations must remain traceable without making routine status, audit, or context queries unusable.
- R43 (parent R99, NFR41): Capacity claims beyond the approved C1/C5 release-calibration units require new evidence and are not implied by this PRD.
- R44 (parent R100, NFR42): REST, CLI, MCP, and SDK surfaces must preserve equivalent operation identity, lifecycle semantics, authorization behavior, error categories, status transitions, and audit outcomes; transport shape and UX may differ.
- R45 (parent R101, NFR43): Public contracts must be versioned. Breaking changes to lifecycle commands, queries, error categories, workspace states, provider capabilities, or audit fields require an explicit new versioned contract.
- R46 (parent R102, NFR44): The product must support at least the active contract version and define a deprecation policy before removing any public lifecycle contract.
- R47 (parent R103, NFR45): Shared or generated contract tests must validate the same golden lifecycle scenarios across REST, CLI, MCP, and SDK.
- R48 (parent R104, NFR46): The OpenAPI 3.1 Contract Spine is the canonical operation/schema authority; the generated SDK is the typed canonical client; CLI and MCP wrap it; REST emitted schemas validate against the spine. Every current Contract Spine operation has exactly one C13 parity row.
- R49 (parent R105, NFR47): GitHub and Forgejo support must be validated through provider contract tests before either provider is marked ready.
- R50 (parent R106, NFR48): Provider contract tests must cover only MVP-dependent lifecycle behavior: readiness, repository binding, branch/ref handling, file operations, commit, status, provider errors, and failure behavior.
- R51 (parent R107, NFR49): Supported GitHub and Forgejo products, instance/API versions, accepted credential/authentication profiles, and behavior assumptions must be published and recorded so compatibility drift is visible; unknown compatibility cannot be marked ready.
- R52 (parent R108, NFR50): Provider capability differences must be reported explicitly instead of inferred by clients from failed operations.
- R53 (parent R109, NFR51): Provider failures such as timeout, rate limit, authentication failure, authorization failure, repository missing, repository conflict, branch/ref conflict, unavailable provider, invalid path, commit rejected, and unknown outcome must map to stable product error categories.
- R54 (parent R110, NFR52): Every successful, denied, failed, retried, or duplicate operation—including lock, file, commit, provider-readiness, and status-transition operations—must be traceable by tenant, actor, task ID, operation ID, correlation ID, folder, provider, repository binding, timestamp, result, duration, state transition, and sanitized error category where applicable.
- R55 (parent R111, NFR53): Audit data must be metadata-only and sufficient to reconstruct what happened without exposing file contents or secrets.
- R56 (parent R112, NFR54): Paths, commit messages, repository names, and branch names are tenant-sensitive by default under C9; authorized tenant/scoped-operator views may display them, cross-tenant/external diagnostics redact them, and a tenant confidential override stores only the stable tenant-scoped correlation token, substituted at event write so cleartext never becomes durable. Confidential incident reconstruction links operations through that token and operation/correlation identity; it does not promise recovery of the original cleartext. Provider payloads, file bodies, secrets, and generated context remain forbidden.
- R57 (parent R113, NFR55): Operations-console views are projection-first, read-only, and limited to lifecycle, status, readiness, lock, failure, provider, and audit metadata. During projection degradation, the bounded incident view may expose redacted event evidence only to an actor with incident-admin permission and normal tenant/folder access. The view must include a persistent warning, last checkpoint, correlation ID, and time window.
- R58 (parent R114, NFR56): Rebuilding read-model views from an empty read model must produce deterministic status, audit, and timeline results from the same ordered event stream, excluding explicitly nondeterministic generated values.
- R59 (parent R115, NFR57): Lifecycle events must appear in status/audit views within a defined status-freshness target under normal operation.
- R60 (parent R116, NFR58): The system must expose operational signals for provider readiness failures, stale projections, lock conflicts, dirty workspaces, failed commits, inaccessible workspaces, retryability, and cleanup status.
- R61 (parent R117, NFR59): Backup or recovery expectations must preserve durable events or authoritative records needed to rebuild status, audit, and timeline projections.
- R62 (parent R118, NFR60): C3 retention is binding: audit metadata and commit-idempotency records are retained 7 years; workspace status, provider correlation IDs, cleanup records, diagnostics/rejections, and normalized auth-claim metadata are retained 400 days; read models are retained 400 days or until rebuilt, whichever is sooner; temporary working files are deleted 7 days after task-terminal closure and no active task; folder metadata and tombstones remain for the tenant lifetime plus 400 days after the approved deletion workflow, subject to legal hold.
- R63 (parent R119, NFR61): Tenant deletion anonymizes user display aliases while preserving metadata-only audit correlation/category/timestamp/outcome evidence; task-local display labels are tombstoned, secrets/content are deleted, and retained identifiers remain bounded by C3.
- R64 (parent R120, NFR62): Workspace cleanup is platform-owned and automatic only after task-terminal closure and no active task. Failed/inaccessible closure records final metadata-only evidence and operator disposition before the C3 seven-day observation window starts. Dirty, unknown-provider-outcome, and reconciliation-required workspaces are excluded. Cleanup retries idempotently; MVP exposes pending/retrying/completed/failed status but no user-triggered cleanup or repair action.
- R65 (parent R121, NFR63): Cleanup failures must be observable through status, reason code, retryability, timestamp, and correlation ID.
- R66 (parent R122, NFR64): No cleanup process may remove audit evidence required to reconstruct completed, failed, denied, retried, duplicate, or interrupted operations.
- R67 (parent R123, NFR65): Read-only operations console flows must target WCAG 2.2 AA.
- R68 (parent R124, NFR66): The console must support keyboard navigation for primary diagnostic workflows.
- R69 (parent R125, NFR67): Status, failure, readiness, and lock indicators must not rely on color alone.
- R70 (parent R126, NFR68): Console screens must provide visible focus states, semantic headings, readable table structure, and sufficient contrast.
- R71 (parent R127, NFR69): Console text, controls, and tables must remain readable at common browser zoom levels used by operators.
- R72 (parent R128, NFR70): Each NFR category must have at least one automated verification path or documented manual validation path before MVP release.
- R73 (parent R129, NFR71): Security, tenant isolation, idempotency, provider contract, read-model determinism, and cross-surface contract compatibility NFRs must have automated tests.
- R74 (parent R130, NFR72): Performance, accessibility, retention, backup/recovery, and operations-console usability NFRs must have release validation evidence before MVP acceptance.
- R75 (parent R131, NFR73): Security verification must include dependency/package scanning, generated artifact review, and least-privilege provider credential validation.
- R76 (parent R132, NFR74): Bearer credentials must be accepted only over HTTPS or an explicitly approved loopback development boundary.
- R77 (parent R133, NFR75): Provider endpoints must deny private, loopback, link-local, metadata-service, and otherwise prohibited destinations unless an approved deployment policy explicitly allows them.
- R78 (parent R134, NFR76): Protected endpoints and internal service boundaries must deny by default when authority is absent, stale, malformed, or unavailable.
- R79 (parent R135, NFR77): Local CLI and MCP credential material must use owner-only storage and must never be emitted to logs, telemetry, diagnostics, or generated artifacts.
- R80 (parent R136, NFR78): Repository and workspace content is untrusted input and must not control commands, paths, templates, or rendered active content without validation or neutralization.
- R81 (parent R137, NFR79): Accepted mutations, their state transitions, and their required evidence must survive process restart.
- R82 (parent R138, NFR80): Supported multi-replica deployments must converge on one authoritative state without seed-local or replica-local correctness assumptions.
- R83 (parent R139, NFR81): Readiness must report actual dependency health and must not report ready from configuration or seed data alone.
- R84 (parent R140, NFR82): Every release-significant metric and alert must have demonstrated emission, a named owner, and fault-path evidence.
- R85 (parent R141, NFR83): Release evidence must be classified as automated, operational, approval-bound, or reference-pending, with a named owner for every non-automated item.
- R86 (parent R142, NFR84): Release verification must cover edge-security behavior including safe denial, endpoint validation, credential handling, and untrusted-content boundaries.

## Constraints

- Preserve the initiative constraints, existing scope classifications, and per-story prerequisites. The current PRD and architecture remain the product and technical authorities.

## Done when

- Required security, performance, conformance, retention, visibility, accessibility, and documentation checks have the release evidence the existing gates require.
- Each existing acceptance criterion has the evidence its story and governing gates require.

## References

- parent — `_bmad-output/initiative-folders/initiative-folders.md`, Requirements
- canonical story definitions — `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md`, Epic 7
- execution authority — `_bmad-output/planning-artifacts/planning-story-manifest.yaml`

## Notes

- Retrospective: `_bmad-output/initiative-folders/tickets/epic-mvp-operational-and-quality-evidence/epic-mvp-operational-and-quality-evidence-retrospective.md` (historical source, tracker status done).
- NFR coverage here is traceability and gate evidence (Story 7.16), not ownership of all product NFR implementation.
