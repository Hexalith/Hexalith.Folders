---
type: "epic"
title: "Durable Repository-Backed Round Trip"
parent: "initiative-folders"
covers: ["R11", "R18", "R24", "R29", "R32", "R37", "R38", "R41", "R42", "R44", "R55", "R58", "R66", "R112", "R135", "R187"]
sources: ["_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md"]
after: []
status: "in-progress"
risk: "high"
---

# Durable Repository-Backed Round Trip

## Description

Authorized developers and AI agents can persist folder lifecycle and file content across process restart, retrieve authoritative content, complete a real Git commit, observe terminal task and projection state, and recover asynchronous indexing delivery without NoOp, unavailable, in-memory, seed-only, or fake-backed substitutions.

## Outcome

Authorized developers and AI agents can persist folder lifecycle and file content across process restart, retrieve authoritative content, complete a real Git commit, observe terminal task and projection state, and recover asynchronous indexing delivery without NoOp, unavailable, in-memory, seed-only, or fake-backed substitutions.

## Requirements

- R1 (parent R11, FR11): Authorized actors with fresh tenant authority can create a logical folder within that tenant and receive its tenant-scoped managed identity and initial lifecycle state; denial creates no folder or provider side effect and uses the safe authorization/lifecycle result.
- R2 (parent R18, FR18): Authorized actors can create a repository-backed folder when readiness checks pass and receive its canonical provider/repository binding plus inspectable folder/workspace state; failed readiness or authorization creates no repository or binding side effect and returns the canonical safe result.
- R3 (parent R24, FR24): Authorized actors can prepare a workspace only when provider readiness, repository binding, branch/ref policy, fresh authorization, and task context are valid; failure leaves an inspectable lifecycle state and no unauthorized side effect.
- R4 (parent R29, FR29): Authorized owners can release a workspace lock when no changes remain staged, presenting the task identity and lock-ownership proof; while the idempotency record is unexpired, equivalent retries preserve one logical release result, while expired keys return `idempotency_key_expired` without execution and revoked or non-owner attempts fail safely.
- R5 (parent R32, FR32): Authorized actors can apply one or many add/change/remove mutations within a prepared, freshly authorized, locked task workspace without auto-commit; a first-class move/rename is not MVP and is represented by add plus remove under the same task and commit.
- R6 (parent R37, FR37): Authorized actors can commit a valid locked workspace only when fresh authorization holds; success requires provider-confirmed durable update of the bound remote/ref and returns the commit reference. An unconfirmed result first moves the workspace to `unknown_provider_outcome`; only exhausted or conflicting automatic evidence moves it to `reconciliation_required`.
- R7 (parent R38, FR38): Authorized actors can attach task, operation, correlation, actor, author, branch/ref, commit message, and changed-path metadata to file operations and commits only within the Contract Spine's closed length/character constraints and C9 classification. Suspected secrets or content-like payloads in metadata are rejected before provider, event, audit, or diagnostic emission.
- R8 (parent R41, FR41): Every mutating Contract Spine operation supports idempotent retry while its idempotency record is unexpired within the declared retention tier: equivalent tenant-scoped intent returns the same logical result and cannot duplicate events, provider writes, files, repositories, commits, audits, or idempotency records. After expiry, the old key returns `idempotency_key_expired`, requires state refresh, and never executes automatically as a new intent.
- R9 (parent R42, FR42): While an idempotency record is unexpired, reuse of its key with different intent returns the canonical idempotency-conflict result without revealing protected prior intent; an expired key returns `idempotency_key_expired` regardless of submitted intent, and non-mutating operations reject idempotency keys.
- R10 (parent R44, FR44): The error taxonomy is the single caller-visible enumeration of outcome families and must distinguish safe denial (the one caller-visible outcome for tenant authorization denied, absent, cross-tenant, hidden-resource, audit-scope, and unauthorized missing-binding or missing-policy cases, carried today by the Spine as category `tenant_access_denied` with code `resource_unavailable`), validation failure, authentication failure, invalid state transition, folder ACL denied, credential reference missing or invalid, provider readiness failed, provider permission insufficient, provider unavailable, provider rate limited, unsupported provider capability, repository conflict, duplicate binding, branch/ref conflict, workspace not ready, lock conflict, stale or interrupted lock, stale workspace, dirty workspace, folder archived, content unavailable, path validation failed, file operation failed, commit failed, unknown provider outcome, reconciliation required, duplicate operation, idempotency conflict, expired idempotency key, read-model unavailable, input limit exceeded, and transient infrastructure failure; the Contract Spine maps each family to one or more closed categories and codes, and that mapping is C13 evidence. The stable expired-key result uses code `idempotency_key_expired`, is not retryable with the old key, and instructs the client to refresh state before submitting equivalent intent with a new key.
- R11 (parent R55, FR55): File contents, diffs, generated context, provider payloads/tokens, credential material, secrets, and unauthorized existence are excluded from events, logs, traces, metrics, projections, audit, diagnostics, errors, and console responses; redaction is visibly distinct from missing or unknown.
- R12 (parent R58, FR58): Developers and AI agents can search authorized metadata tokens derived from indexed mutation metadata and query indexing status through REST, SDK, CLI, and MCP. Before egress, every hit is security-trimmed to the current tenant/folder/workspace authority and hydrated against current Folders state; stale, archived, revoked, unauthorized, or hidden hits are dropped. Results expose only C9-classified metadata, opaque authorized identity, and indexing/status evidence—never raw paths, file bodies, snippets, source URIs, or hidden-resource existence. Index or facade unavailability is explicit and fail-safe.
- R13 (parent R66, NFR8): Paths, repository names, branch names, and commit messages are tenant-sensitive by default. Authorized tenant members and tenant-scoped operators with need-to-know may view them; cross-tenant/external diagnostics redact them. A tenant confidential override replaces cleartext at event write, before persistence, with a stable tenant-scoped correlation token that preserves equality/linkage across authorized incident records but cannot reveal the original value; no cleartext confidential value is ever made durable. Redacted, hidden, unknown, missing, stale, and unavailable remain visibly distinct.
- R14 (parent R112, NFR54): Paths, commit messages, repository names, and branch names are tenant-sensitive by default under C9; authorized tenant/scoped-operator views may display them, cross-tenant/external diagnostics redact them, and a tenant confidential override stores only the stable tenant-scoped correlation token, substituted at event write so cleartext never becomes durable. Confidential incident reconstruction links operations through that token and operation/correlation identity; it does not promise recovery of the original cleartext. Provider payloads, file bodies, secrets, and generated context remain forbidden.
- R15 (parent R135, NFR77): Local CLI and MCP credential material must use owner-only storage and must never be emitted to logs, telemetry, diagnostics, or generated artifacts.
- R16 (parent R187, AR-CURRENT-12): PD8 requires irreversible tenant-scoped HMAC correlation-token substitution before persistence for confidential values, alias-safe key rotation, fail-before-admission when recoverable cleartext would be required, and a distinct `withheld` disclosure state. No durable facility may contain confidential cleartext or a reversible form.

## Constraints

- Preserve the initiative constraints, existing scope classifications, and per-story prerequisites. The current PRD and architecture remain the product and technical authorities.

## Done when

- The deployed lifecycle preserves authoritative state across restart, supports real provider completion and durable mutation replay, and demonstrates recoverable delivery.
- Each existing acceptance criterion has the evidence its story and governing gates require.

## References

- parent — `_bmad-output/initiative-folders/initiative-folders.md`, Requirements
- canonical story definitions — `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md`, Epic 12
- execution authority — `_bmad-output/planning-artifacts/planning-story-manifest.yaml`

## Notes

- Decision: On 2026-12-05, Jerome authorized scoped execution for Story 12.7 under `docs/governance/approval-policy.md` (`DEC-A5-C9` already accepted and Story 12.1 done) and cleared its gate marker; Stories 12.4 and 12.5 stay held pending ordinary story execution authorization and their open story prerequisites.
- Decision: On 2027-01-01, Jerome approved Decisions `C`, `D1`, and `E3` under `docs/governance/approval-policy.md`: keep Story `12.2` in `review` (awaiting Platform Story `10.1` staging gate) and Story `12.6` held `in-progress` (awaiting formal EventStore `#441` release handoff and production `/process/authorize` policy); keep Story `12.3` blocked with the no-performance-investigation / no-runtime-edit hold intact while authorizing one zero-code clean-load check of unchanged `WorkspaceContentDurabilityAcceptanceTests` on current EventStore `8.1.1` (stop immediately if it still times out); keep Stories `12.4` and `12.5` held until Wave 1 (`B`) and `D1` finish.

### Story 12.6 unblock decision (2026-12-08)

Jérôme confirmed the December 8 unblock proposal based on the [Story 12.6 plan](tickets/story-12-6-implement-durable-all-mutations-idempotency-and-expired-key-plan.md) and the [EventStore OQ8 handoff](https://github.com/Hexalith/Hexalith.EventStore/blob/3934b7f686d5ab9fd5df7385fb02b427cf5b6d8c/_bmad-output/implementation-artifacts/4-8-eventstore-oq8-platform-evidence.yaml#L56-L68). Keep 12.6 held, review the independent Folders contract and response corrections separately, and request a qualified EventStore release. Story 12.1 is done. No dependency change, hold release, or 12.6 or OQ8 closure is authorized by this decision.

EventStore Gateway and release maintainers must deliver durable admission with current Folders authorization enforced before admission or disclosure of replay, conflict, or expiry, including on direct Gateway ingress. The release handoff must identify the exact published packages and Gateway artifact, bind the production proof to them, and explicitly approve Folders consumption and runtime pinning. Bring adoption back to Jérôme when that evidence is available.

Track the upstream release request and maintainer approval in [EventStore #441 — Folders Gateway release handoff](https://github.com/Hexalith/Hexalith.EventStore/issues/441). The [Story 12.6 plan](tickets/story-12-6-implement-durable-all-mutations-idempotency-and-expired-key-plan.md) records the board blocker. The [v6.0.0 handoff record](https://github.com/Hexalith/Hexalith.EventStore/blob/v6.0.0/_bmad-output/implementation-artifacts/4-8-eventstore-oq8-platform-evidence.yaml#L56-L68) still records source-only evidence and no consumption or runtime pin authority.

Before 12.6 can close, Folders must pass exact-package restore and build, FrontComposer/AppHost compatibility, the full Server lane, generated C13 and surface parity, and the deployed multi-host durable matrix. That matrix must prove authorization and no protected work before admission, including Add/Change content preparation, plus persisted replay, conflict, expiry, restart, recovery, no duplicate effects, and metadata-only disclosure. The separate OQ8 evidence gate remains open and follows 12.6.
