---
type: "epic"
title: "Read-Only Workspace Trust Console and Audit Review"
parent: "initiative-folders"
covers: ["R12", "R28", "R31", "R36", "R39", "R45", "R46", "R52", "R53", "R54", "R55", "R56", "R57"]
sources: ["_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md"]
after: []
status: "in-progress"
risk: "medium"
---

# Read-Only Workspace Trust Console and Audit Review

## Description

Operators, tenant administrators, and audit reviewers can find a workspace, prove its tenant boundary, inspect readiness, locks, dirty state, failures, commits, provider evidence, metadata-only folder visibility, timelines, and audit records through a FrontComposer/Fluent UI read-only console without mutation or file-content exposure.

## Outcome

Operators, tenant administrators, and audit reviewers can find a workspace, prove its tenant boundary, inspect readiness, locks, dirty state, failures, commits, provider evidence, metadata-only folder visibility, timelines, and audit records through a FrontComposer/Fluent UI read-only console without mutation or file-content exposure.

## Requirements

- R1 (parent R12, FR12): Authorized actors can inspect folder lifecycle and binding status with freshness and availability metadata; an unauthorized, hidden, stale, or unavailable state uses the canonical non-enumerating result rather than partial binding details.
- R2 (parent R28, FR28): Lock state is exposed only as `unlocked`, `locked`, `expired`, `stale`, or `revoked`, separately from workspace lifecycle and operator disposition.
- R3 (parent R31, FR31): Authorized actors can inspect workspace lifecycle, lock state, operator disposition, projection freshness/checkpoint, retryability, and whether task, audit, provider, or index status is current, delayed, failed, stale, or unavailable.
- R4 (parent R36, FR36): The operations console must remain read-only and excluded from file editing or file-content browsing capabilities.
- R5 (parent R39, FR39): The system exposes metadata-only task and commit evidence including provider, repository binding, tenant-sensitive branch/ref and changed-path metadata, durable result status, commit reference, timestamps, task ID, operation ID, and correlation ID under C9 classification.
- R6 (parent R45, FR45): The system exposes the complete canonical workspace lifecycle and the separate lock-state vocabulary defined in the Glossary, without substituting generic operation status.
- R7 (parent R46, FR46): After preparation, lock, file, commit, provider, authorization, index, or read-model failure, authorized callers receive the resulting lifecycle/lock state, safe cause category, retry eligibility, client action, correlation ID, and available metadata-only evidence.
- R8 (parent R52, FR52): Tenant-scoped operators can inspect read-only readiness, binding, workspace lifecycle, lock state, disposition, durable commit, failure, provider, credential-reference, and sync status without global cross-tenant browsing.
- R9 (parent R53, FR53): Operators and audit reviewers can inspect metadata-only audit trails for successful, denied, failed, retried, and duplicate operations.
- R10 (parent R54, FR54): Authorized audit reviewers can reconstruct incidents from immutable C9-classified metadata covering actor, tenant, task, operation/correlation identity, provider, binding, folder, result, timestamp, lifecycle/lock state, and durable commit reference without exposing file bodies or hidden resources.
- R11 (parent R55, FR55): File contents, diffs, generated context, provider payloads/tokens, credential material, secrets, and unauthorized existence are excluded from events, logs, traces, metrics, projections, audit, diagnostics, errors, and console responses; redaction is visibly distinct from missing or unknown.
- R12 (parent R56, FR56): Normal operation timelines come from projections. During projection degradation, bounded redacted event evidence is available only if, before any stream lookup, event counting, checkpoint lookup, filtering, or shaping, the same actor holds incident-admin permission and fresh current tenant/folder authorization. The view remains metadata-only and read-only, shows a persistent degraded warning, last checkpoint, correlation ID, and time window, and exposes no mutation or repair path; missing-admin, wrong-tenant, revoked, stale, hidden-resource, and folder-denied attempts fail before observation and emit one safe denial audit record.
- R13 (parent R57, FR57): Platform engineers can inspect provider support evidence for GitHub and Forgejo where it affects operational readiness.

## Constraints

- Preserve the initiative constraints, existing scope classifications, and per-story prerequisites. The current PRD and architecture remain the product and technical authorities.

## Done when

- Scoped, populated, read-only operator and incident journeys provide declared metadata without revealing sensitive data or adding mutation routes.
- Each existing acceptance criterion has the evidence its story and governing gates require.

## References

- parent — `_bmad-output/initiative-folders/initiative-folders.md`, Requirements
- canonical story definitions — `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md`, Epic 6
- execution authority — `_bmad-output/planning-artifacts/planning-story-manifest.yaml`

## Notes

- Retrospective: `_bmad-output/initiative-folders/tickets/epic-read-only-workspace-trust-console-and-audit-review/epic-read-only-workspace-trust-console-and-audit-review-retrospective.md` (historical source, tracker status done).
- The durable acceptance scope consumes Epic 12 substrate. This is not a blanket prerequisite for work already completed or independently scoped.
