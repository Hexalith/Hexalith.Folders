---
type: "epic"
title: "Cross-Surface Workflow Parity"
parent: "initiative-folders"
covers: ["R41", "R42", "R43", "R44", "R47", "R48", "R49", "R50", "R51"]
sources: ["_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md"]
after: []
status: "in-progress"
risk: "medium"
---

# Cross-Surface Workflow Parity

## Description

API, SDK, CLI, and MCP users can run the same canonical lifecycle with equivalent operation identity, errors, idempotency, audit behavior, authorization outcomes, terminal states, and mixed-surface handoff.

## Outcome

API, SDK, CLI, and MCP users can run the same canonical lifecycle with equivalent operation identity, errors, idempotency, audit behavior, authorization outcomes, terminal states, and mixed-surface handoff.

## Requirements

- R1 (parent R41, FR41): Every mutating Contract Spine operation supports idempotent retry while its idempotency record is unexpired within the declared retention tier: equivalent tenant-scoped intent returns the same logical result and cannot duplicate events, provider writes, files, repositories, commits, audits, or idempotency records. After expiry, the old key returns `idempotency_key_expired`, requires state refresh, and never executes automatically as a new intent.
- R2 (parent R42, FR42): While an idempotency record is unexpired, reuse of its key with different intent returns the canonical idempotency-conflict result without revealing protected prior intent; an expired key returns `idempotency_key_expired` regardless of submitted intent, and non-mutating operations reject idempotency keys.
- R3 (parent R43, FR43): Every supported surface exposes the Contract Spine error taxonomy with category, code, safe message, correlation ID, optional task ID, retryability, client action, and closed metadata-only details visibility.
- R4 (parent R44, FR44): The error taxonomy is the single caller-visible enumeration of outcome families and must distinguish safe denial (the one caller-visible outcome for tenant authorization denied, absent, cross-tenant, hidden-resource, audit-scope, and unauthorized missing-binding or missing-policy cases, carried today by the Spine as category `tenant_access_denied` with code `resource_unavailable`), validation failure, authentication failure, invalid state transition, folder ACL denied, credential reference missing or invalid, provider readiness failed, provider permission insufficient, provider unavailable, provider rate limited, unsupported provider capability, repository conflict, duplicate binding, branch/ref conflict, workspace not ready, lock conflict, stale or interrupted lock, stale workspace, dirty workspace, folder archived, content unavailable, path validation failed, file operation failed, commit failed, unknown provider outcome, reconciliation required, duplicate operation, idempotency conflict, expired idempotency key, read-model unavailable, input limit exceeded, and transient infrastructure failure; the Contract Spine maps each family to one or more closed categories and codes, and that mapping is C13 evidence. The stable expired-key result uses code `idempotency_key_expired`, is not retryable with the old key, and instructs the client to refresh state before submitting equivalent intent with a new key.
- R5 (parent R47, FR47): API consumers can use the versioned REST transport for every current Contract Spine operation, with emitted schemas validated against the canonical OpenAPI 3.1 spine and every C13-required REST cell passing the shared authorization, idempotency, lifecycle, error, and audit scenarios.
- R6 (parent R48, FR48): `Hexalith.McpCli` CLI users can perform every owner-approved, agent-eligible C13 CLI cell of the canonical repository-backed task lifecycle after Folders Contracts and Gateway enrollment. Shared operation-identity, authorization, idempotency, status, error, and audit scenarios must pass; unsupported legacy-only cells require an explicit replace, withdraw, or defer inventory decision before the Folders CLI retires.
- R7 (parent R49, FR49): `Hexalith.McpCli` MCP clients can perform every owner-approved, agent-eligible C13 MCP cell of the canonical repository-backed task lifecycle after Folders Contracts and Gateway enrollment. The same operation-identity, authorization, idempotency, status, error, and audit scenarios must pass; unsupported legacy-only tools and resources require an explicit replace, withdraw, or defer inventory decision before the Folders MCP server retires.
- R8 (parent R50, FR50): SDK consumers can perform every C13-required SDK cell of the canonical repository-backed task lifecycle and pass the shared operation-identity, authorization, idempotency, status, error, and audit scenarios.
- R9 (parent R51, FR51): The system can expose cross-surface equivalence for authorization behavior, error categories, operation IDs, audit records, status transitions, and provider capability behavior; the C13 parity oracle reports zero material deltas across REST, SDK, CLI, and MCP for every supported cell, and any delta fails the release gate.

## Constraints

- Preserve the initiative constraints, existing scope classifications, and per-story prerequisites. The current PRD and architecture remain the product and technical authorities.

## Done when

- Required gateways and adapters demonstrate equivalent authorization, operation results, status, audit, and mixed-surface handling in their accepted scope.
- Each existing acceptance criterion has the evidence its story and governing gates require.

## References

- parent — `_bmad-output/initiative-folders/initiative-folders.md`, Requirements
- canonical story definitions — `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md`, Epic 5
- execution authority — `_bmad-output/planning-artifacts/planning-story-manifest.yaml`

## Notes

- Retrospective: `_bmad-output/initiative-folders/tickets/epic-cross-surface-workflow-parity/epic-cross-surface-workflow-parity-retrospective.md` (historical source, tracker status done).
- Decision: On 2026-12-19, Jerome kept Stories 5.13 and 5.14 in `review`, refreshed Story 5.13's blocked note with the 2026-12-18 `#455` hosted preflight blockers on published Gateway `7.1.0` / Folders `2.7.0`, and marked Story 5.14 blocked in its plan pending its 11 deferred queries, `Q13`/`Q35` McpCli reserved-actor routing, Platform/EventStore query-authority enrollment, and open `5.13`/`12.2`/`12.3` holds.
