---
type: "epic"
title: "Authorized Metadata Search and Index Lifecycle"
parent: "initiative-folders"
covers: ["R31", "R46", "R58"]
sources: ["_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md"]
after: []
status: "in-progress"
risk: "high"
---

# Authorized Metadata Search and Index Lifecycle

## Description

Developers and AI agents can publish, remove, reconcile, authorize, search, and hydrate Folders-indexed metadata tokens through Memories while Folders remains authoritative and prevents cross-tenant or sensitive-data disclosure.

## Outcome

Developers and AI agents can publish, remove, reconcile, authorize, search, and hydrate Folders-indexed metadata tokens through Memories while Folders remains authoritative and prevents cross-tenant or sensitive-data disclosure.

## Requirements

- R1 (parent R31, FR31): Authorized actors can inspect workspace lifecycle, lock state, operator disposition, projection freshness/checkpoint, retryability, and whether task, audit, provider, or index status is current, delayed, failed, stale, or unavailable.
- R2 (parent R46, FR46): After preparation, lock, file, commit, provider, authorization, index, or read-model failure, authorized callers receive the resulting lifecycle/lock state, safe cause category, retry eligibility, client action, correlation ID, and available metadata-only evidence.
- R3 (parent R58, FR58): Developers and AI agents can search authorized metadata tokens derived from indexed mutation metadata and query indexing status through REST, SDK, CLI, and MCP. Before egress, every hit is security-trimmed to the current tenant/folder/workspace authority and hydrated against current Folders state; stale, archived, revoked, unauthorized, or hidden hits are dropped. Results expose only C9-classified metadata, opaque authorized identity, and indexing/status evidence—never raw paths, file bodies, snippets, source URIs, or hidden-resource existence. Index or facade unavailability is explicit and fail-safe.

## Constraints

- Preserve the initiative constraints, existing scope classifications, and per-story prerequisites. The current PRD and architecture remain the product and technical authorities.

## Done when

- The supported deployed round trip exercises authorized metadata publish, removal, query and hydration, including denied and non-empty results.
- Each existing acceptance criterion has the evidence its story and governing gates require.

## References

- parent — `_bmad-output/initiative-folders/initiative-folders.md`, Requirements
- canonical story definitions — `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md`, Epic 10
- execution authority — `_bmad-output/planning-artifacts/planning-story-manifest.yaml`

## Notes

- Retrospective: `_bmad-output/initiative-folders/tickets/epic-authorized-metadata-search-and-index-lifecycle/epic-authorized-metadata-search-and-index-lifecycle-retrospective.md` (historical source, tracker status done).
- The durable acceptance scope consumes Epic 12 substrate. This is not a blanket prerequisite for work already completed or independently scoped.
- Epic 9 provides search topology. Story-level prerequisites below retain the exact approved edges.
