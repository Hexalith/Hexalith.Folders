---
type: "epic"
title: "AppHost and Search-Index Topology"
parent: "initiative-folders"
covers: ["R58"]
sources: ["_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md"]
after: []
status: "done"
risk: "medium"
---

# AppHost and Search-Index Topology

## Description

Platform engineers can run the full Folders topology composed purely through the shared platform Aspire helpers — EventStore command gateway (gateway-only), Tenants, and the Memories search-index server — with `hexalith-folders → folders-index` routing configured, replacing the hand-rolled `FoldersAspireModule` Dapr wiring.

## Outcome

Platform engineers can run the full Folders topology composed purely through the shared platform Aspire helpers — EventStore command gateway (gateway-only), Tenants, and the Memories search-index server — with `hexalith-folders → folders-index` routing configured, replacing the hand-rolled `FoldersAspireModule` Dapr wiring.

## Requirements

- R1 (parent R58, FR58): Developers and AI agents can search authorized metadata tokens derived from indexed mutation metadata and query indexing status through REST, SDK, CLI, and MCP. Before egress, every hit is security-trimmed to the current tenant/folder/workspace authority and hydrated against current Folders state; stale, archived, revoked, unauthorized, or hidden hits are dropped. Results expose only C9-classified metadata, opaque authorized identity, and indexing/status evidence—never raw paths, file bodies, snippets, source URIs, or hidden-resource existence. Index or facade unavailability is explicit and fail-safe.

## Constraints

- Preserve the initiative constraints, existing scope classifications, and per-story prerequisites. The current PRD and architecture remain the product and technical authorities.

## Done when

- The supported composition runs the declared EventStore, Tenants, Memories, worker, UI, and Dapr topology with the expected routing.
- Each existing acceptance criterion has the evidence its story and governing gates require.

## References

- parent — `_bmad-output/initiative-folders/initiative-folders.md`, Requirements
- canonical story definitions — `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md`, Epic 9
- execution authority — `_bmad-output/planning-artifacts/planning-story-manifest.yaml`

## Notes

- Retrospective: `_bmad-output/initiative-folders/tickets/epic-apphost-and-search-index-topology/epic-apphost-and-search-index-topology-retrospective.md` (historical source, tracker status done).
