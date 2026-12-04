---
type: "retrospective"
epic: "epic-authorized-metadata-search-and-index-lifecycle"
---

# Authorized Metadata Search and Index Lifecycle retrospective

## Original retrospective from epic-10-retro-2026-06-27


# Epic 10 Retrospective: Folders Worker-Side Semantic-Indexing Producer And Bridge Projection

## Epic Summary

Epic 10 completed the second phase of the Memories search-index integration track. It turned the Epic 9 dormant `hexalith-folders -> folders-index` routing into a Folders-owned search-index pipeline:

- Story 10.1 created the worker-side indexing port and dependency boundary.
- Story 10.2 added the Folders-owned bridge projection for indexed, stale, skipped, failed, tombstoned, and reconciliation-required status.
- Story 10.3 connected durable file-write and commit evidence to `SearchIndexEntryChanged` publication through Dapr pub/sub.
- Story 10.4 added hard removal and soft archive semantics through `SearchIndexEntryRemoved` and `SearchIndexEntryChanged{folders.status=archived}`.
- Story 10.5 exposed the authorized Folders query facade over the shared `folders-index` Memories tenant, with API, SDK, MCP, CLI, PRD, architecture, and console-status coverage.

Sprint status shows 5 of 5 Epic 10 stories `done`; this retrospective closes `epic-10-retrospective` and marks Epic 10 complete from a story-tracking perspective.

This retrospective was run from local artifacts without live team input. Evidence came from the Epic 10 story files, Epic 9 retrospective, sprint-status, PRD, architecture, and the Memories search-index handoff.

## Participants

- Jerome - Project Lead
- Amelia - Developer / facilitator
- John - Product Manager
- Winston - System Architect
- Murat - Test Architect
- Paige - Technical Writer

## Facilitation Notes

Amelia (Developer): "Epic 10 delivered the full Folders-to-Memories search-index path across producer, bridge, removal/archive, and query facade."

John (Product Manager): "The product outcome is meaningful: FR58 is no longer just a planning placeholder. Developers and AI agents now have an authorized search facade contract."

Winston (System Architect): "The architecture held, but only after we corrected the mechanism. The search index is CloudEvents over pub/sub, not the Memories RAG ingestion API."

Murat (Test Architect): "The biggest risk is not unit coverage. It is live topology evidence. The DCP-capable lane is still the line between structurally green and operationally proven."

Paige (Technical Writer): "The naming still says semantic indexing in many places, while the implementation is syntactic/BM25 search-indexing. That creates avoidable reader confusion."

## What Went Well

- The epic delivered a coherent end-to-end slice instead of isolated plumbing. By the end of Story 10.5, producer, bridge state, removal/archive behavior, query facade, contract parity, and console visibility all aligned around the same `folders-index` model.
- The mechanism correction was handled transparently. Story 10.3 originally targeted `MemoriesClient.IngestAsync`, then the team identified that this was the separate RAG ingestion subsystem and reworked the story to publish `SearchIndexEntryChanged` CloudEvents to `pubsub` / `memories-events`.
- Review caught load-bearing defects before they hardened into contracts. The folder-level `AggregateId` data-loss issue, inbound `folders.events` topic mismatch, invalid-payload redelivery behavior, archive-after-hard-delete resurrection, and query-facade pagination/trim issues were all fixed through adversarial review.
- The Folders-owned bridge projection became the right source of local indexing truth. It tracks status without treating Memories as authoritative Folders state, preserves metadata-only evidence, and prevents older indexing outcomes from overwriting newer file versions.
- The shared-index security model was explicit. Story 10.5 correctly treats `folders-index` as a shared physical Memories tenant and applies Folders-side tenant, organization, folder, and workspace trimming before returning any result.
- The public contract moved forward with the product. FR58, the architecture Query Facade section, OpenAPI operations, SDK generation, MCP tools, CLI command, and parity fixtures were updated together.
- The team preserved the metadata-only boundary. The facade drops snippets and source URIs, producer attributes are curated, and sentinel-corpus style checks were added or hardened during review.

## Challenges And Growth Areas

- The epic repeatedly proved that green structural tests can still miss runtime wiring defects. Story 10.3 had a passing suite while the real EventStore-to-worker topic binding was wrong. The fix was not just a code patch; it required production override, pub/sub scope, conformance coverage, and a Tier-3 harness.
- Live `aspire run` evidence remains blocked by the DCP-capable lane. Story 10.4's AC9 and Story 10.5's live facade sign-off still rely on a real AppHost round-trip that local artifacts cannot prove.
- The real mutation-to-index path is still not fully populated by a production content materializer. Story 10.4's gated live test seeds through the worker port to prove indexing mechanics; a deeper folder-mutation-to-content-materialization-to-index proof remains tracked.
- Story 10.5 intentionally accepted a deferred live Server bridge-read wiring gap. The query facade is safe and fails closed, but the deployed Server facade can remain inert until the EventStore-backed bridge read model is wired or the deferral is explicitly carried into release readiness.
- The Dapr invoke allow-rule for the Memories read facade is conditional because `AddMemoriesClient` uses a direct base-address `HttpClient`. Architecture now documents that the Dapr policy is operative only when the base address routes through the sidecar, but this is still easy to over-claim in release evidence.
- The `.slnx` canonical inventory drift resurfaced in both Story 10.4 and 10.5 verification. It was pre-existing relative to those changes, but it weakens confidence in a required testing lane until reconciled.
- The naming remains misleading. "SemanticIndexing" is retained for traceability, but the implementation is the syntactic/BM25 Memories search index, not the RAG memory-ingestion path.

## Previous Retrospective Follow-Through

Epic 9 produced seven action items. Epic 10 addressed several directly.

| Epic 9 action | Epic 10 outcome |
| --- | --- |
| Stand up a DCP-capable live AppHost lane | Not addressed. The same blocker still gates live boot and `folders-index` round-trip proof. |
| Reconcile Aspire version drift | Already marked done before this retro. Architecture and project context now reflect the current Aspire/Dapr helper pins. |
| Resolve inert `resiliency.yaml` in gateway-only mode | Not addressed. Still open. |
| Correct the Memories producer mechanism and Dapr conformance expectations | Completed in Story 10.3. The producer now publishes `SearchIndexEntryChanged` through Dapr pub/sub and conformance checks assert the active scopes. |
| Create Epic 10 stories and confirm C4/C9 readiness | Completed. Stories 10.1 through 10.5 exist and are marked done; the 10.5 record states C4/C9 are approved. |
| Document and align cross-repo Aspire/Dapr version coupling | In progress. The current docs name the pins and the Epic 10 records preserve the coupling, but this still deserves a dedicated closure check. |
| Reconcile dev-record test counts at story close | Completed for Epic 10 records. Test counts and known pre-existing red lanes are called out explicitly in the story records. |

## Key Lessons

1. A search-index integration is not the same thing as a RAG ingestion integration. The implementation mechanism must be proven from the receiving service's actual contract, not inferred from similarly named client APIs.
2. Pub/sub wiring needs live or cross-process evidence. Tests that call handlers directly or assert declared metadata are useful, but they do not prove that events can travel through Dapr and AppHost resource wiring.
3. Search-index identity grain is a correctness boundary. Folder-level upsert keys would silently overwrite sibling file versions; per-file-version `AggregateId` and stable source URI are load-bearing invariants.
4. Delete and archive semantics need product decisions before implementation. Epic 10's hybrid model is now explicit: file removal is hard delete; folder archive is soft delete with `folders.status=archived`.
5. A shared physical index must be treated as untrusted. Memories can rank candidate rows; Folders must authorize, trim, hydrate, and redact before anything crosses the public boundary.
6. Fail-safe defaults should be visible as unavailable, not healthy empty. Story 10.5's indexing-status patches moved this in the right direction and should be the pattern for future read models.
7. Names matter in long-lived architecture. Keeping "semantic" labels while implementing syntactic/BM25 search-indexing is understandable for traceability, but it should be resolved or explicitly documented.

## Significant Discoveries

- The original Story 10.3 `IngestAsync` direction was wrong for the Epic 9 routing. The correct path is `SearchIndexEntryChanged` / `SearchIndexEntryRemoved` CloudEvents over Dapr pub/sub to `memories-events`.
- The inbound `folders.events` topic needed an EventStore publisher topic override. Without that, managed-tenant folder events would not reach the worker subscription reliably.
- Story 10.4 discovered that Memories upsert is destructive. Archive soft delete must resend the full document with `folders.status=archived`, not patch a single field.
- Story 10.5 discovered and documented the facade egress mismatch: the Dapr invoke policy exists, but the typed Memories client is direct-base-address unless configured through the sidecar route.
- No Epic 11 is defined in `epics.md`. Preparation should focus on release-readiness closure and explicit follow-up ownership rather than assuming the next numbered epic exists.

## Action Items

| Owner | Priority | Action | Success criteria |
| --- | --- | --- | --- |
| Jerome / Platform | High | Stand up and run the DCP-capable AppHost lane for Epic 10 live evidence. | Live evidence records topology boot, `folders-index` auto-provisioning, upsert, removal, archive status filtering, and query-facade search/hydration. |
| Amelia / Winston | High | Wire the Server-side EventStore-backed semantic-indexing bridge read model for the query facade and indexing-status paths, or record an explicit release limitation. | The Server facade no longer depends on the fail-safe unavailable bridge for live search/status, or the limitation is visible in release readiness. |
| Amelia / Murat | High | Replace or extend the fail-closed content materializer so real folder mutation evidence can populate the index under C4/C9 policy. | A real mutation-to-materialized-curated-text-to-index path is verified without raw content/path leakage. |
| Winston / Platform | Medium | Resolve the Memories read-facade egress policy: route `Memories:BaseAddress` through Dapr sidecar invoke or revise policy evidence so it does not over-claim Dapr enforcement. | Architecture, deployment config, and conformance tests describe the same runtime control. |
| Amelia | Medium | Reconcile `.slnx` canonical inventory drift in `ScaffoldContractTests.SolutionContainsOnlyCanonicalBuildableProjects`. | The Testing lane no longer has the pre-existing solution-inventory red, and approved submodule project entries are intentional. |
| Paige / Winston / Amelia | Low | Resolve `SemanticIndexing` versus `SearchIndexing` naming drift. | Either rename the code/docs safely or add a clear ADR explaining the retained term and its limits. |

## Readiness Assessment

| Area | Assessment |
| --- | --- |
| Story completion | Complete: 5 of 5 stories are marked `done`. |
| Sprint status | This retrospective marks `epic-10-retrospective` done and closes `epic-10`. |
| Product outcome | FR58 and the authorized search facade are represented in PRD, architecture, OpenAPI, SDK, MCP, CLI, server, and console-status artifacts. |
| Quality evidence | Story records show broad focused green lanes across core, workers, server, contracts, client, CLI, MCP, integration, and AppHost skip behavior. Several later records also identify known pre-existing or environment-gated gaps rather than hiding them. |
| Live topology proof | Not complete. DCP-capable `aspire run` remains required for live boot and `folders-index` round-trip evidence. |
| Runtime population | Not complete for real folder mutation content materialization. The current live round-trip path can seed through the worker port; full mutation-to-index population remains tracked. |
| Query facade live readiness | Safe and structurally implemented, but live Server bridge-read wiring and Dapr/direct-client egress clarity remain release-readiness items. |
| Tenant isolation and metadata-only posture | Strong. Shared-index trim, Folders-side hydration, snippet/source redaction, curated producer attributes, and sentinel checks were all hardened. |
| Significant replan needed | No numbered next epic exists. No Epic 10 direction change is required, but release-readiness follow-ups must be owned before claiming live search as operationally proven. |

## Handoff

Epic 10 is complete as a story execution track. It delivered the Folders-owned bridge, the worker-side search-index producer, removal/archive semantics, and the authorized read facade over Memories. The biggest lesson is that the architecture was right only after the team corrected the mechanism from RAG ingestion to search-index CloudEvents and added stronger wiring evidence.

The next work is not a new feature epic unless one is defined. The immediate handoff is release-readiness: get the DCP-capable live lane running, wire or explicitly close the Server bridge-read deferral, prove real mutation-to-index population, resolve the solution inventory drift, and make the Memories facade egress policy unambiguous.
