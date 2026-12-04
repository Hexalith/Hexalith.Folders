---
type: "epic"
title: "Tenant-Scoped Folder Access and Lifecycle"
parent: "initiative-folders"
covers: ["R4", "R5", "R6", "R8", "R9", "R10", "R11", "R12", "R13", "R14"]
sources: ["_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md"]
after: []
status: "done"
risk: "medium"
---

# Tenant-Scoped Folder Access and Lifecycle

## Description

Tenant administrators and authorized actors can create folders, manage access, inspect permissions, archive folders, and receive safe authorization evidence without cross-tenant leakage.\n\n**FRs:** FR4–FR6, FR8–FR14

## Outcome

Tenant administrators and authorized actors can create folders, manage access, inspect permissions, archive folders, and receive safe authorization evidence without cross-tenant leakage.\n\n**FRs:** FR4–FR6, FR8–FR14

## Requirements

- R1 (parent R4, FR4): Tenant administrators own tenant-level Folders configuration for provider bindings, credential references, repository naming/default-ref and capability policy, folder ACLs, and archive decisions; tenant-scoped operators may validate but may not modify it.
- R2 (parent R5, FR5): Tenant administrators can grant and revoke folder access for users, groups, roles, and delegated service agents; the resulting operation-family scope is visible in effective permissions and auditable without exposing hidden principals.
- R3 (parent R6, FR6): Authorized actors can inspect effective permissions for a folder or task context.
- R4 (parent R8, FR8): The system can evaluate every operation against tenant, principal, delegated actor, provider, repository, folder, workspace, and task scope; the OQ3 authorization matrix records the evaluated operation family for every protected operation, and a scope dimension missing from a decision is a failing conformance defect.
- R5 (parent R9, FR9): The system can deny unauthorized or cross-tenant operations before exposing folder, repository, credential, lock, file, audit, provider, or context information; the denial response for absent, cross-tenant, and hidden resources is equivalent in status, category, code, message, and detail keys apart from correlation and per-request instance identity, and isolation tests assert zero protected-resource reads before the denial through the test-harness access counters.
- R6 (parent R10, FR10): The system can produce authorization evidence for allowed and denied operations without exposing unauthorized resource details; every allow and deny decision emits exactly one metadata-only audit record carrying actor, tenant, operation, operation family, result, and correlation ID.
- R7 (parent R11, FR11): Authorized actors with fresh tenant authority can create a logical folder within that tenant and receive its tenant-scoped managed identity and initial lifecycle state; denial creates no folder or provider side effect and uses the safe authorization/lifecycle result.
- R8 (parent R12, FR12): Authorized actors can inspect folder lifecycle and binding status with freshness and availability metadata; an unauthorized, hidden, stale, or unavailable state uses the canonical non-enumerating result rather than partial binding details.
- R9 (parent R13, FR13): Tenant administrators can archive a folder only when it has no active task, no lock in state `locked`, and no `changes_staged`, `dirty`, `unknown_provider_outcome`, or `reconciliation_required` workspace. Archive denies later repository, workspace, file, and commit mutations with a stable, non-enumerating lifecycle result; tenant administrators may still revoke access and administer legal-hold or retention metadata through separately authorized governance operations. The provider repository remains provider-owned and is neither deleted nor mutated by archive.
- R10 (parent R14, FR14): Archived-folder views retain each metadata-only lifecycle, audit, lock, timeline, and last-commit field for that field's C3 data-class period. When one class expires before another, the view omits the expired field and exposes its safe retention-expired marker; it never extends a shorter class to match seven-year audit retention. File content, credentials, and unauthorized existence remain hidden.

## Constraints

- Preserve the initiative constraints, existing scope classifications, and per-story prerequisites. The current PRD and architecture remain the product and technical authorities.

## Done when

- Scoped creation, grants, revocation, inspection, archive, and denial evidence meet the lifecycle and tenant boundaries.
- Each existing acceptance criterion has the evidence its story and governing gates require.

## References

- parent — `_bmad-output/initiative-folders/initiative-folders.md`, Requirements
- canonical story definitions — `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md`, Epic 2
- execution authority — `_bmad-output/planning-artifacts/planning-story-manifest.yaml`

## Notes

- Retrospective: `_bmad-output/initiative-folders/tickets/epic-tenant-scoped-folder-access-and-lifecycle/epic-tenant-scoped-folder-access-and-lifecycle-retrospective.md` (historical source, tracker status done).
