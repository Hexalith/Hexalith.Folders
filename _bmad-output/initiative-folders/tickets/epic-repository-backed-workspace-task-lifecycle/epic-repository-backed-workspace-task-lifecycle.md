---
type: "epic"
title: "Repository-Backed Workspace Task Lifecycle"
parent: "initiative-folders"
covers: ["R13", "R24", "R25", "R26", "R27", "R28", "R29", "R30", "R31", "R32", "R33", "R34", "R35", "R37", "R38", "R39", "R40", "R43", "R44", "R45", "R46", "R55", "R65", "R79", "R182", "R188", "R189", "R190"]
sources: ["_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md"]
after: []
status: "in-progress"
risk: "high"
---

# Repository-Backed Workspace Task Lifecycle

## Description

Developers and AI agents can prepare, lock, modify, query, commit, and diagnose repository-backed workspaces with deterministic lifecycle, policy, reconciliation, and failure behavior.

## Outcome

Developers and AI agents can prepare, lock, modify, query, commit, and diagnose repository-backed workspaces with deterministic lifecycle, policy, reconciliation, and failure behavior.

## Requirements

- R1 (parent R13, FR13): Tenant administrators can archive a folder only when it has no active task, no lock in state `locked`, and no `changes_staged`, `dirty`, `unknown_provider_outcome`, or `reconciliation_required` workspace. Archive denies later repository, workspace, file, and commit mutations with a stable, non-enumerating lifecycle result; tenant administrators may still revoke access and administer legal-hold or retention metadata through separately authorized governance operations. The provider repository remains provider-owned and is neither deleted nor mutated by archive.
- R2 (parent R24, FR24): Authorized actors can prepare a workspace only when provider readiness, repository binding, branch/ref policy, fresh authorization, and task context are valid; failure leaves an inspectable lifecycle state and no unauthorized side effect.
- R3 (parent R25, FR25): Authorized actors can acquire a task-scoped mutation lock for the canonical tenant/provider/repository/ref identity; aliases resolving to the same identity must collide.
- R4 (parent R26, FR26): Authorized actors can inspect permitted lock state, owner, task, age, expiry, and retry eligibility metadata.
- R5 (parent R27, FR27): Competing mutations against the same serializing identity are deterministically denied without file, provider, repository, or commit side effects; the denial emits one metadata-only audit record, and authorized callers receive safe conflict and retry-eligibility metadata.
- R6 (parent R28, FR28): Lock state is exposed only as `unlocked`, `locked`, `expired`, `stale`, or `revoked`, separately from workspace lifecycle and operator disposition.
- R7 (parent R29, FR29): Authorized owners can release a workspace lock when no changes remain staged, presenting the task identity and lock-ownership proof; while the idempotency record is unexpired, equivalent retries preserve one logical release result, while expired keys return `idempotency_key_expired` without execution and revoked or non-owner attempts fail safely.
- R8 (parent R30, FR30): Platform-owned automatic cleanup begins only after task-terminal closure and no active task, retries safely without caller action, and deletes temporary working files at the C3 seven-day boundary. Dirty, unknown-provider-outcome, and reconciliation-required workspaces are not cleanup-eligible. Failed/inaccessible closure records final metadata-only evidence and operator disposition before starting the seven-day observation window. Authorized callers can inspect pending, retrying, completed, or failed cleanup with reason, retryability, timestamp, and correlation ID; cleanup failure escalates to operators but never deletes required audit evidence. User-triggered cleanup/repair is not MVP.
- R9 (parent R31, FR31): Authorized actors can inspect workspace lifecycle, lock state, operator disposition, projection freshness/checkpoint, retryability, and whether task, audit, provider, or index status is current, delayed, failed, stale, or unavailable.
- R10 (parent R32, FR32): Authorized actors can apply one or many add/change/remove mutations within a prepared, freshly authorized, locked task workspace without auto-commit; a first-class move/rename is not MVP and is represented by add plus remove under the same task and commit.
- R11 (parent R33, FR33): The system can reject file operations that violate workspace boundary, path, branch/ref, lock, tenant, provider, or folder policy; a rejected request applies no part of its change set, returns the applicable FR44 category, and leaves the workspace lifecycle and lock state unchanged.
- R12 (parent R34, FR34): Authorized actors can request policy-filtered live-workspace context through tree, metadata, glob, bounded range, and supported text-body search with at most 100 requested paths, 2,000 tree entries, 500 search/glob results, a 262,144-byte bounded range, a 1,048,576-byte aggregate response, and 2 seconds of server execution.
- R13 (parent R35, FR35): Live-workspace context queries enforce authorization and path policy before filtering or shaping; body-search results contain only authorized C9-wrapped relative identity, line/byte location, match classification, and a bounded live snippet. Supported truncation sets `isTruncated`, range and file content are never silently truncated, and a request whose excess cannot be handled by supported truncation returns the stable input/response-limit result without logging raw queries, path lists, content, or hidden existence.
- R14 (parent R37, FR37): Authorized actors can commit a valid locked workspace only when fresh authorization holds; success requires provider-confirmed durable update of the bound remote/ref and returns the commit reference. An unconfirmed result first moves the workspace to `unknown_provider_outcome`; only exhausted or conflicting automatic evidence moves it to `reconciliation_required`.
- R15 (parent R38, FR38): Authorized actors can attach task, operation, correlation, actor, author, branch/ref, commit message, and changed-path metadata to file operations and commits only within the Contract Spine's closed length/character constraints and C9 classification. Suspected secrets or content-like payloads in metadata are rejected before provider, event, audit, or diagnostic emission.
- R16 (parent R39, FR39): The system exposes metadata-only task and commit evidence including provider, repository binding, tenant-sensitive branch/ref and changed-path metadata, durable result status, commit reference, timestamps, task ID, operation ID, and correlation ID under C9 classification.
- R17 (parent R40, FR40): The system reports failed, incomplete, duplicate, retried, or conflicting operations with stable status and audit evidence; `unknown_provider_outcome` instructs callers to wait/query during bounded automatic checks, while `reconciliation_required` blocks retry and instructs human escalation.
- R18 (parent R43, FR43): Every supported surface exposes the Contract Spine error taxonomy with category, code, safe message, correlation ID, optional task ID, retryability, client action, and closed metadata-only details visibility.
- R19 (parent R44, FR44): The error taxonomy is the single caller-visible enumeration of outcome families and must distinguish safe denial (the one caller-visible outcome for tenant authorization denied, absent, cross-tenant, hidden-resource, audit-scope, and unauthorized missing-binding or missing-policy cases, carried today by the Spine as category `tenant_access_denied` with code `resource_unavailable`), validation failure, authentication failure, invalid state transition, folder ACL denied, credential reference missing or invalid, provider readiness failed, provider permission insufficient, provider unavailable, provider rate limited, unsupported provider capability, repository conflict, duplicate binding, branch/ref conflict, workspace not ready, lock conflict, stale or interrupted lock, stale workspace, dirty workspace, folder archived, content unavailable, path validation failed, file operation failed, commit failed, unknown provider outcome, reconciliation required, duplicate operation, idempotency conflict, expired idempotency key, read-model unavailable, input limit exceeded, and transient infrastructure failure; the Contract Spine maps each family to one or more closed categories and codes, and that mapping is C13 evidence. The stable expired-key result uses code `idempotency_key_expired`, is not retryable with the old key, and instructs the client to refresh state before submitting equivalent intent with a new key.
- R20 (parent R45, FR45): The system exposes the complete canonical workspace lifecycle and the separate lock-state vocabulary defined in the Glossary, without substituting generic operation status.
- R21 (parent R46, FR46): After preparation, lock, file, commit, provider, authorization, index, or read-model failure, authorized callers receive the resulting lifecycle/lock state, safe cause category, retry eligibility, client action, correlation ID, and available metadata-only evidence.
- R22 (parent R55, FR55): File contents, diffs, generated context, provider payloads/tokens, credential material, secrets, and unauthorized existence are excluded from events, logs, traces, metrics, projections, audit, diagnostics, errors, and console responses; redaction is visibly distinct from missing or unknown.
- R23 (parent R65, NFR7): Every mutation and asynchronous side effect must revalidate current tenant, folder, delegated-actor, binding, and credential authority before touching a protected resource; revocation fails closed and changes any held lock to revoked/inaccessible.
- R24 (parent R79, NFR21): Lock behavior must define conflict response, lease duration, renewal behavior, expiry behavior, cleanup after failed commit, and whether commit releases the lock.
- R25 (parent R182, AR-AUTHZ-04): Implement the approved C7 four-value profile: 30-second lock renewal, 15-second authorization revalidation, 60-second revocation-effect SLO, and 60-second expired-to-stale threshold. Tenant overrides may only tighten these values.
- R26 (parent R188, AR-CURRENT-13): PD11 requires a total `(state, event, guard)` lifecycle matrix with explicit rejection of every unlisted guard branch. It preserves staged work across retryable commit failure and authorization loss, permits only the originating task to resume staged dirty work, returns clean dirty work to ready at the C7 stale boundary, and reserves operator discard/retry-success/mark-failed operations as post-MVP failures.
- R27 (parent R189, AR-CURRENT-14): Recovery and cleanup use separate durable clocks. A recovery deadline may block restoration but never authorize deletion; destructive working-file cleanup starts only after terminal task closure with no active task, receives a fresh P7D window, is cancelled by legitimate resume, and remains subject to legal hold.
- R28 (parent R190, AR-CURRENT-15): The serializing lock identity is managed tenant plus canonical provider/repository identity plus normalized target ref. Folder, workspace, and task IDs are metadata; aliases collide; lock state, lifecycle, operation state, disposition, freshness, and disclosure are independent dimensions.

## Constraints

- Preserve the initiative constraints, existing scope classifications, and per-story prerequisites. The current PRD and architecture remain the product and technical authorities.

## Done when

- The canonical workspace lifecycle, lock transitions, bounded mutations and queries, completion, and reconcile behaviors meet the declared contracts.
- Each existing acceptance criterion has the evidence its story and governing gates require.

## References

- parent — `_bmad-output/initiative-folders/initiative-folders.md`, Requirements
- canonical story definitions — `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md`, Epic 4
- execution authority — `_bmad-output/planning-artifacts/planning-story-manifest.yaml`

## Notes

- The durable acceptance scope consumes Epic 12 substrate. This is not a blanket prerequisite for work already completed or independently scoped.
