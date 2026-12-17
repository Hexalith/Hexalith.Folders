---
type: "epic"
title: "Canonical Contract and Adapter Foundation"
parent: "initiative-folders"
covers: ["R1", "R2", "R3", "R8", "R9", "R10", "R43", "R44", "R45", "R46", "R47", "R48", "R49", "R50", "R51", "R183", "R184", "R185", "R186", "R193"]
sources: ["_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md"]
after: []
status: "in-progress"
risk: "medium"
---

# Canonical Contract and Adapter Foundation

## Description

API consumers and adapter implementers can rely on one versioned OpenAPI v2 Contract Spine driving REST, SDK, CLI, MCP, schemas, errors, and parity evidence.

## Outcome

API consumers and adapter implementers can rely on one versioned OpenAPI v2 Contract Spine driving REST, SDK, CLI, MCP, schemas, errors, and parity evidence.

## Requirements

- R1 (parent R1, FR1): Public documentation, Contract Spine descriptions, generated SDK names, CLI/MCP help, and console labels use the Glossary terms consistently; documentation/schema checks fail on conflicting synonyms or state casing.
- R2 (parent R2, FR2): Each required surface documents and demonstrates the ordered canonical lifecycle from provider readiness through binding, preparation, lock, mutations, one durable commit, context/status/audit, and cleanup visibility, including failure transitions.
- R3 (parent R3, FR3): Every Contract Spine operation declares mutation or read-only classification in C13; mutations follow the all-mutations idempotency contract and reads reject idempotency keys.
- R4 (parent R8, FR8): The system can evaluate every operation against tenant, principal, delegated actor, provider, repository, folder, workspace, and task scope; the OQ3 authorization matrix records the evaluated operation family for every protected operation, and a scope dimension missing from a decision is a failing conformance defect.
- R5 (parent R9, FR9): The system can deny unauthorized or cross-tenant operations before exposing folder, repository, credential, lock, file, audit, provider, or context information; the denial response for absent, cross-tenant, and hidden resources is equivalent in status, category, code, message, and detail keys apart from correlation and per-request instance identity, and isolation tests assert zero protected-resource reads before the denial through the test-harness access counters.
- R6 (parent R10, FR10): The system can produce authorization evidence for allowed and denied operations without exposing unauthorized resource details; every allow and deny decision emits exactly one metadata-only audit record carrying actor, tenant, operation, operation family, result, and correlation ID.
- R7 (parent R43, FR43): Every supported surface exposes the Contract Spine error taxonomy with category, code, safe message, correlation ID, optional task ID, retryability, client action, and closed metadata-only details visibility.
- R8 (parent R44, FR44): The error taxonomy is the single caller-visible enumeration of outcome families and must distinguish safe denial (the one caller-visible outcome for tenant authorization denied, absent, cross-tenant, hidden-resource, audit-scope, and unauthorized missing-binding or missing-policy cases, carried today by the Spine as category `tenant_access_denied` with code `resource_unavailable`), validation failure, authentication failure, invalid state transition, folder ACL denied, credential reference missing or invalid, provider readiness failed, provider permission insufficient, provider unavailable, provider rate limited, unsupported provider capability, repository conflict, duplicate binding, branch/ref conflict, workspace not ready, lock conflict, stale or interrupted lock, stale workspace, dirty workspace, folder archived, content unavailable, path validation failed, file operation failed, commit failed, unknown provider outcome, reconciliation required, duplicate operation, idempotency conflict, expired idempotency key, read-model unavailable, input limit exceeded, and transient infrastructure failure; the Contract Spine maps each family to one or more closed categories and codes, and that mapping is C13 evidence. The stable expired-key result uses code `idempotency_key_expired`, is not retryable with the old key, and instructs the client to refresh state before submitting equivalent intent with a new key.
- R9 (parent R45, FR45): The system exposes the complete canonical workspace lifecycle and the separate lock-state vocabulary defined in the Glossary, without substituting generic operation status.
- R10 (parent R46, FR46): After preparation, lock, file, commit, provider, authorization, index, or read-model failure, authorized callers receive the resulting lifecycle/lock state, safe cause category, retry eligibility, client action, correlation ID, and available metadata-only evidence.
- R11 (parent R47, FR47): API consumers can use the versioned REST transport for every current Contract Spine operation, with emitted schemas validated against the canonical OpenAPI 3.1 spine and every C13-required REST cell passing the shared authorization, idempotency, lifecycle, error, and audit scenarios.
- R12 (parent R48, FR48): `Hexalith.McpCli` CLI users can perform every owner-approved, agent-eligible C13 CLI cell of the canonical repository-backed task lifecycle after Folders Contracts and Gateway enrollment. Shared operation-identity, authorization, idempotency, status, error, and audit scenarios must pass; unsupported legacy-only cells require an explicit replace, withdraw, or defer inventory decision before the Folders CLI retires.
- R13 (parent R49, FR49): `Hexalith.McpCli` MCP clients can perform every owner-approved, agent-eligible C13 MCP cell of the canonical repository-backed task lifecycle after Folders Contracts and Gateway enrollment. The same operation-identity, authorization, idempotency, status, error, and audit scenarios must pass; unsupported legacy-only tools and resources require an explicit replace, withdraw, or defer inventory decision before the Folders MCP server retires.
- R14 (parent R50, FR50): SDK consumers can perform every C13-required SDK cell of the canonical repository-backed task lifecycle and pass the shared operation-identity, authorization, idempotency, status, error, and audit scenarios.
- R15 (parent R51, FR51): The system can expose cross-surface equivalence for authorization behavior, error categories, operation IDs, audit records, status transitions, and provider capability behavior; the C13 parity oracle reports zero material deltas across REST, SDK, CLI, and MCP for every supported cell, and any delta fails the release gate.
- R16 (parent R183, AR-CURRENT-02): The target OpenAPI 3.1 Contract Spine is `v2`; historical `v1` remains evidence only. Story 1.17 owns the PD10 correction and lockstep regeneration of server, generated .NET SDK, CLI, MCP, UI, previous-spine fingerprints, and C13 parity artifacts. CLI and MCP wrap the SDK, while REST remains the parallel public transport.
- R17 (parent R184, AR-CURRENT-05): The general execution hold remains active. Only the allow-listed relock lane may change authority artifacts and generate the v2 candidate until Section 9 conformance and the A8 freeze decision pass; relock work may not expose v2, publish a production release, close ordinary story lifecycle state, or generate runtime release evidence.
- R18 (parent R185, AR-CURRENT-10): Authorization order is authentication → authority availability → fresh tenant authority → folder ACL and derived scope → EventStore validator → Dapr deny-by-default policy, and it must complete before any protected lookup, count, filter, provider call, file/content read, audit access, or search egress.
- R19 (parent R186, AR-CURRENT-11): PD10 requires three pre-lookup envelopes: unauthenticated `401`, one byte-equivalent fresh-negative safe-denial `404`, and one non-disclosing retryable authority-unavailable `503`. Protected v2 responses remove caller-visible `403`, `not_found`, `cross_tenant_access_denied`, and `audit_access_denied`; raw provider/repository/ref/task locators never confer authority.
- R20 (parent R193, AR-CURRENT-23): Architecture is not implementation-ready. C3, C6, C9, and the OQ3 authorization matrix are superseded pending exact-digest reapproval; NFR74–NFR84 have target mechanisms but no implementation evidence; Dapr policy conformance is not merge-blocking; provider rate-limit chaos coverage is absent; and the execution manifest still requires regeneration.

## Constraints

- Preserve the initiative constraints, existing scope classifications, and per-story prerequisites. The current PRD and architecture remain the product and technical authorities.

## Done when

- The canonical spine, generated client, and required adapter/parity evidence agree on supported behavior.
- Each existing acceptance criterion has the evidence its story and governing gates require.

## References

- parent — `_bmad-output/initiative-folders/initiative-folders.md`, Requirements
- canonical story definitions — `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md`, Epic 1
- execution authority — `_bmad-output/planning-artifacts/planning-story-manifest.yaml`

## Notes

- Retrospective: `_bmad-output/initiative-folders/tickets/epic-canonical-contract-and-adapter-foundation/epic-canonical-contract-and-adapter-foundation-retrospective.md` (historical source, tracker status done).
- Decision: On 2026-12-05, Jerome reopened Epic 1 to `in-progress` and cleared Story 1.17's stale gate marker (`DEC-A8-HOLD` and `DEC-A6B-OQ3` accepted). Story 1.17 remains scoped strictly to `DEC-EXEC-1.17` (isolated-branch work only; `1.17-GENERATE` evidence, story closure, and `v2` exposure remain unauthorized, and `companion-spec-story-1-17-apphost-distribution-and-ordinary-execution` remains `draft-for-review`).
- Decision: On 2026-12-17, Jerome recorded slice `1.17-A` verification complete (`2320f84c`, 61/61 OpenAPI tests) and kept Story 1.17 and Epic 1 in `review` pending selected-revision qualification, locked staging and recovery proof, and separate exposure/closure decisions (`V1Only`, unset `T0`, null activation authority).
