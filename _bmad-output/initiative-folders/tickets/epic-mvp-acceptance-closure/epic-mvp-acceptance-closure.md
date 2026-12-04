---
type: "epic"
title: "MVP Acceptance Closure"
parent: "initiative-folders"
covers: ["R43", "R44", "R47", "R48", "R49", "R50", "R51", "R52", "R53", "R54", "R55", "R56"]
sources: ["_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md"]
after: []
status: "done"
risk: "medium"
---

# MVP Acceptance Closure

## Description

Release stakeholders can accept the MVP once the bounded, non-planning release-acceptance conditions from the 2026-06-22 implementation-readiness review are closed: the canonical REST contract is fully served (47/47 operations), the operations console has an automated WCAG 2.2 AA gate, C3 retention has Legal sign-off, and the solution test baseline is honestly green.

## Outcome

Release stakeholders can accept the MVP once the bounded, non-planning release-acceptance conditions from the 2026-06-22 implementation-readiness review are closed: the canonical REST contract is fully served (47/47 operations), the operations console has an automated WCAG 2.2 AA gate, C3 retention has Legal sign-off, and the solution test baseline is honestly green.

## Requirements

- R1 (parent R43, FR43): Every supported surface exposes the Contract Spine error taxonomy with category, code, safe message, correlation ID, optional task ID, retryability, client action, and closed metadata-only details visibility.
- R2 (parent R44, FR44): The error taxonomy is the single caller-visible enumeration of outcome families and must distinguish safe denial (the one caller-visible outcome for tenant authorization denied, absent, cross-tenant, hidden-resource, audit-scope, and unauthorized missing-binding or missing-policy cases, carried today by the Spine as category `tenant_access_denied` with code `resource_unavailable`), validation failure, authentication failure, invalid state transition, folder ACL denied, credential reference missing or invalid, provider readiness failed, provider permission insufficient, provider unavailable, provider rate limited, unsupported provider capability, repository conflict, duplicate binding, branch/ref conflict, workspace not ready, lock conflict, stale or interrupted lock, stale workspace, dirty workspace, folder archived, content unavailable, path validation failed, file operation failed, commit failed, unknown provider outcome, reconciliation required, duplicate operation, idempotency conflict, expired idempotency key, read-model unavailable, input limit exceeded, and transient infrastructure failure; the Contract Spine maps each family to one or more closed categories and codes, and that mapping is C13 evidence. The stable expired-key result uses code `idempotency_key_expired`, is not retryable with the old key, and instructs the client to refresh state before submitting equivalent intent with a new key.
- R3 (parent R47, FR47): API consumers can use the versioned REST transport for every current Contract Spine operation, with emitted schemas validated against the canonical OpenAPI 3.1 spine and every C13-required REST cell passing the shared authorization, idempotency, lifecycle, error, and audit scenarios.
- R4 (parent R48, FR48): `Hexalith.McpCli` CLI users can perform every owner-approved, agent-eligible C13 CLI cell of the canonical repository-backed task lifecycle after Folders Contracts and Gateway enrollment. Shared operation-identity, authorization, idempotency, status, error, and audit scenarios must pass; unsupported legacy-only cells require an explicit replace, withdraw, or defer inventory decision before the Folders CLI retires.
- R5 (parent R49, FR49): `Hexalith.McpCli` MCP clients can perform every owner-approved, agent-eligible C13 MCP cell of the canonical repository-backed task lifecycle after Folders Contracts and Gateway enrollment. The same operation-identity, authorization, idempotency, status, error, and audit scenarios must pass; unsupported legacy-only tools and resources require an explicit replace, withdraw, or defer inventory decision before the Folders MCP server retires.
- R6 (parent R50, FR50): SDK consumers can perform every C13-required SDK cell of the canonical repository-backed task lifecycle and pass the shared operation-identity, authorization, idempotency, status, error, and audit scenarios.
- R7 (parent R51, FR51): The system can expose cross-surface equivalence for authorization behavior, error categories, operation IDs, audit records, status transitions, and provider capability behavior; the C13 parity oracle reports zero material deltas across REST, SDK, CLI, and MCP for every supported cell, and any delta fails the release gate.
- R8 (parent R52, FR52): Tenant-scoped operators can inspect read-only readiness, binding, workspace lifecycle, lock state, disposition, durable commit, failure, provider, credential-reference, and sync status without global cross-tenant browsing.
- R9 (parent R53, FR53): Operators and audit reviewers can inspect metadata-only audit trails for successful, denied, failed, retried, and duplicate operations.
- R10 (parent R54, FR54): Authorized audit reviewers can reconstruct incidents from immutable C9-classified metadata covering actor, tenant, task, operation/correlation identity, provider, binding, folder, result, timestamp, lifecycle/lock state, and durable commit reference without exposing file bodies or hidden resources.
- R11 (parent R55, FR55): File contents, diffs, generated context, provider payloads/tokens, credential material, secrets, and unauthorized existence are excluded from events, logs, traces, metrics, projections, audit, diagnostics, errors, and console responses; redaction is visibly distinct from missing or unknown.
- R12 (parent R56, FR56): Normal operation timelines come from projections. During projection degradation, bounded redacted event evidence is available only if, before any stream lookup, event counting, checkpoint lookup, filtering, or shaping, the same actor holds incident-admin permission and fresh current tenant/folder authorization. The view remains metadata-only and read-only, shows a persistent degraded warning, last checkpoint, correlation ID, and time window, and exposes no mutation or repair path; missing-admin, wrong-tenant, revoked, stale, hidden-resource, and folder-denied attempts fail before observation and emit one safe denial audit record.

## Constraints

- Preserve the initiative constraints, existing scope classifications, and per-story prerequisites. The current PRD and architecture remain the product and technical authorities.

## Done when

- The named release-level conformance and evidence defects are closed against their existing checks without claiming unrelated behavior.
- Each existing acceptance criterion has the evidence its story and governing gates require.

## References

- parent — `_bmad-output/initiative-folders/initiative-folders.md`, Requirements
- canonical story definitions — `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md`, Epic 8
- execution authority — `_bmad-output/planning-artifacts/planning-story-manifest.yaml`

## Notes

- Retrospective: `_bmad-output/initiative-folders/tickets/epic-mvp-acceptance-closure/epic-mvp-acceptance-closure-retrospective.md` (historical source, tracker status done).
