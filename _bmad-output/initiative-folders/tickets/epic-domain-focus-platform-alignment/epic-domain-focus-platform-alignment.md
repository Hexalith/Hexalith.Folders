---
type: "epic"
title: "Domain-Focus Platform Alignment"
parent: "initiative-folders"
covers: ["R70", "R100", "R101", "R103", "R104", "R128", "R129", "R131", "R143", "R144", "R145", "R146", "R147", "R148", "R149", "R150", "R151", "R152", "R153", "R154", "R155", "R156", "R157", "R158", "R159", "R160", "R161", "R162", "R163", "R164", "R165", "R166", "R167", "R168", "R169", "R170", "R171", "R172", "R173", "R174", "R175", "R176", "R177", "R178", "R179", "R180", "R181"]
sources: ["_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md"]
after: []
status: "in-progress"
risk: "medium"
---

# Domain-Focus Platform Alignment

## Description

Platform maintainers can remove local copies of shared Hexalith platform capabilities from Folders, consume the appropriate Commons/EventStore/FrontComposer/Memories primitives, delete the local ServiceDefaults project, and preserve all REST/SDK/CLI/MCP/UI behavior through lockstep governance and verification gates.

## Outcome

Platform maintainers can remove local copies of shared Hexalith platform capabilities from Folders, consume the appropriate Commons/EventStore/FrontComposer/Memories primitives, delete the local ServiceDefaults project, and preserve all REST/SDK/CLI/MCP/UI behavior through lockstep governance and verification gates.

## Requirements

- R1 (parent R70, NFR12): Build, dependency, package, and generated SDK artifacts must be traceable to source and must not include secrets or tenant data.
- R2 (parent R100, NFR42): REST, CLI, MCP, and SDK surfaces must preserve equivalent operation identity, lifecycle semantics, authorization behavior, error categories, status transitions, and audit outcomes; transport shape and UX may differ.
- R3 (parent R101, NFR43): Public contracts must be versioned. Breaking changes to lifecycle commands, queries, error categories, workspace states, provider capabilities, or audit fields require an explicit new versioned contract.
- R4 (parent R103, NFR45): Shared or generated contract tests must validate the same golden lifecycle scenarios across REST, CLI, MCP, and SDK.
- R5 (parent R104, NFR46): The OpenAPI 3.1 Contract Spine is the canonical operation/schema authority; the generated SDK is the typed canonical client; CLI and MCP wrap it; REST emitted schemas validate against the spine. Every current Contract Spine operation has exactly one C13 parity row.
- R6 (parent R128, NFR70): Each NFR category must have at least one automated verification path or documented manual validation path before MVP release.
- R7 (parent R129, NFR71): Security, tenant isolation, idempotency, provider contract, read-model determinism, and cross-surface contract compatibility NFRs must have automated tests.
- R8 (parent R131, NFR73): Security verification must include dependency/package scanning, generated artifact review, and least-privilege provider credential validation.
- R9 (parent R143, UX-DR1): Build the MVP UI as a web/desktop-first Blazor Web App using Interactive Server rendering through `FrontComposerShell` and Microsoft Fluent UI Blazor; do not introduce a separate component library or custom design system.
- R10 (parent R144, UX-DR2): Make workspace discovery the primary entry point with state-first filters for tenant, folder, workspace ID, repository binding, task ID, correlation ID, provider, lifecycle state, failure category, and time window. “Global” search is global only inside the caller's already-authorized tenant/folder scope; authorization and safe scope establishment precede candidate lookup, counting, suggestions, filtering, and empty-state classification.
- R11 (parent R145, UX-DR3): Use a resource-detail console structure where search results lead to a workspace detail page anchored by tenant scope, resource identity, authorization posture, and current trust state.
- R12 (parent R146, UX-DR4): Keep tenant, folder, repository binding, workspace, provider, task, and authorization context visible before detailed evidence in workspace, folder, provider, access, and audit views.
- R13 (parent R147, UX-DR5): Implement a Workspace Trust Summary component on every workspace detail page showing tenant, folder, workspace ID, repository binding, provider, task ID, correlation ID, current state, authorization posture, lock state, dirty state, commit reference, latest reason category, and freshness timestamp.
- R14 (parent R148, UX-DR6): Implement a Tenant Scope Banner component showing safe tenant identifier, effective access state, principal or delegated actor summary, policy scope, and last authorization check.
- R15 (parent R149, UX-DR7): Implement a Metadata-Only Folder Tree or table that shows permitted path metadata, type, policy-safe size metadata or size class, last known operation, changed-path status, accessibility state, and redaction marker without exposing file contents or raw diffs.
- R16 (parent R150, UX-DR8): Implement a Diagnostic Timeline component for diagnosis and audit views showing timestamp, event category, actor/task/correlation metadata, result, state transition, reason category, retry or escalation posture, and safe detail text.
- R17 (parent R151, UX-DR9): Implement a Trust Matrix component comparing tenant boundary, provider readiness, workspace lifecycle, lock state, folder metadata visibility, and audit traceability with state label, icon, reason summary, last updated time, and link to supporting evidence.
- R18 (parent R152, UX-DR10): Implement a Redaction And Inaccessibility State component that distinguishes redacted, withheld, inaccessible, denied, unknown, missing, unavailable, stale, and failed data.
- R19 (parent R153, UX-DR11): Preserve the MVP read-only boundary in every UI flow: no mutation controls, repair actions, file editing, raw diff display, credential reveal, unrestricted file browsing, or unauthorized resource confirmation.
- R20 (parent R154, UX-DR12): Present folder metadata only as orientation and evidence; never make the console feel like a file manager or content browser.
- R21 (parent R155, UX-DR13): Present six independent dimensions consistently across search results, trust summaries, tables, timelines, detail panels, empty states, denied states, and redaction states: workspace lifecycle, lock state, operator disposition, folder lifecycle, projection freshness/availability, and visibility/redaction. Workspace lifecycle uses exactly `requested`, `preparing`, `ready`, `locked`, `changes_staged`, `dirty`, `committed`, `failed`, `inaccessible`, `unknown_provider_outcome`, and `reconciliation_required`; lock state uses exactly `unlocked`, `locked`, `expired`, `stale`, and `revoked`; disposition uses exactly `available`, `auto-recovering`, `degraded-but-serving`, `awaiting-human`, and `terminal-until-intervention`.
- R22 (parent R156, UX-DR14): Every status indicator must include readable text, icon or shape cue, semantic color, accessible label, and optional tooltip or detail link when meaning is not obvious; color must never be the only signal.
- R23 (parent R157, UX-DR15): Visually and semantically distinguish every lifecycle, lock, disposition, freshness, visibility/redaction, and folder-lifecycle value. Show `unknown_provider_outcome` as automatic reconciliation in progress with safe reason, last check, remaining check/time budget, and next check; reserve `awaiting-human` for `reconciliation_required` and expose no retry or takeover control.
- R24 (parent R158, UX-DR16): Use restrained Fluent UI-based visual foundations: neutral surfaces, high-contrast text, semantic status colors, compact typography, and an 8px spacing base suitable for dense operational work.
- R25 (parent R159, UX-DR17): Use cards only for distinct repeated items, summary blocks, and focused panels; avoid nested cards and decorative section cards.
- R26 (parent R160, UX-DR18): Structure workspace detail pages with predictable sections for overview, folder metadata, diagnosis, audit trail, provider readiness, lock/task history, access evidence, durability evidence, and indexing status.
- R27 (parent R161, UX-DR19): Make current diagnosis and historical audit evidence connected from the workspace page rather than forcing users into disconnected pages for related evidence.
- R28 (parent R162, UX-DR20): Provide safe empty states that distinguish no matches, insufficient filter scope, unavailable read model, and denied access without leaking unauthorized resource existence.
- R29 (parent R163, UX-DR21): Provide denied states with safe reason category, allowed correlation ID evidence, and escalation posture without confirming unauthorized resource existence beyond policy.
- R30 (parent R164, UX-DR22): Provide redacted states that are visibly different from withheld, missing, unknown, unavailable, failed, and denied data; redaction must not be silently hidden or represented as truncation.
- R31 (parent R165, UX-DR23): Limit forms to search, filtering, sorting, and view preferences; forms must not submit domain mutations.
- R32 (parent R166, UX-DR24): Use dialogs only for read-only detail expansion, safe identifier copy confirmation, filter configuration, and explanatory evidence; dialogs must trap focus, restore focus on close, and have accessible titles.
- R33 (parent R167, UX-DR25): Preserve layout stability during loading states and label what is loading: search results, workspace summary, folder metadata, provider readiness, audit timeline, or access evidence.
- R34 (parent R168, UX-DR26): Show stale or delayed data with freshness timestamps and read-model status; do not present stale evidence as current without labeling it.
- R35 (parent R169, UX-DR27): Display safe identifiers such as task ID, operation ID, correlation ID, commit reference, credential reference identifier, and confidential-override correlation reference in monospace with safe copy affordances only.
- R36 (parent R170, UX-DR28): Support desktop-first layouts with persistent navigation, global search, trust summaries, multi-column evidence panels, metadata tables, and side-by-side diagnosis or audit sections.
- R37 (parent R171, UX-DR29): Provide tablet and mobile fallback layouts that stack evidence panels, collapse persistent navigation, preserve search and filters, prioritize tenant/workspace/state/risk signal, and do not break core lookup or high-level trust review.
- R38 (parent R172, UX-DR30): Target WCAG 2.2 AA with keyboard access for search, filters, result selection, tabs, tables, tree expansion, detail panels, and dialogs; visible focus; semantic headings and landmarks; accessible names; sufficient contrast; zoom resilience; and screen-reader meaningful redaction/denial/status labels.
- R39 (parent R173, UX-DR31): Test the UI at desktop, tablet, and mobile fallback widths, at 125%, 150%, and 200% browser zoom, and with dense identifiers and long paths in tables, timelines, metadata trees, and trust summaries.
- R40 (parent R174, UX-DR32): Validate accessibility with automated checks, keyboard-only walkthroughs for the three critical journeys, screen reader review, forced-colors/high-contrast checks where supported, color-blindness review, and focus management checks.
- R41 (parent R175, UX-DR33): Present a tenant-confidential override as a stored correlation reference only. The console must never display, reconstruct, or promise recovery of the cleartext value, and must not imply that any actor, including a tenant administrator, can reveal it.
- R42 (parent R176, UX-DR34): Distinguish five field-disclosure outcomes with distinct text, accessible label, and non-color cue: visible, redacted, withheld, unknown, and missing. Architecture S-6 calls the fifth outcome `absent`; it is the same outcome as the shipped `Missing` member, and `Missing` is the normative render token here so no surface invents a sixth term. Withheld must be distinguishable from redacted because redaction is a policy decision that an authorized actor could reverse, whereas a withheld value has no durable cleartext to reveal. Availability of the read model is a separate axis and must not be collapsed into any disclosure outcome.
- R43 (parent R177, UX-DR35): Present `unknown_provider_outcome` as automatically recovering for as long as bounded provider confirmation is still running, showing that confirmation is in progress and what its bound is. Use the canonical disposition `auto-recovering`; `auto-reconciling` is not a member of the disposition vocabulary and must not be rendered. Escalate the presentation to `reconciliation_required`, and to the `awaiting-human` disposition, only once those checks have ended without establishing the outcome.
- R44 (parent R178, UX-DR36): Present protected-operation denial and authority unavailability as two distinct non-disclosing outcomes, matching the two envelopes in architecture S-7. A denial is terminal for the caller and must not invite a retry; an authority outage is transient and must invite one. Neither may reveal protected-resource existence, tenant relationship, or authorization reasoning, and both must expose an operator-safe correlation reference.
- R45 (parent R179, UX-DR37): Provide a durability evidence section on workspace detail that distinguishes provider-confirmed durable state from locally staged or unconfirmed state, so an operator never reads staged work as persisted.
- R46 (parent R180, UX-DR38): Provide an indexing status section on workspace detail that fails safe: when the read model is unavailable it must state that indexing status is unavailable rather than implying an empty or complete index, and it must never surface indexed body content, raw paths, snippets, or source URIs.
- R47 (parent R181, UX-DR39): Provide a hardening evidence section on the provider view carrying the release-hardening signals owned by Epic 13, presented as metadata-only evidence with no configuration, repair, or credential-reveal affordance.

## Constraints

- Preserve the initiative constraints, existing scope classifications, and per-story prerequisites. The current PRD and architecture remain the product and technical authorities.

## Done when

- The module consumes the approved platform seams while preserving conformance, runtime consumers, and the ownership of product projections.
- Each existing acceptance criterion has the evidence its story and governing gates require.

## References

- parent — `_bmad-output/initiative-folders/initiative-folders.md`, Requirements
- canonical story definitions — `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md`, Epic 11
- execution authority — `_bmad-output/planning-artifacts/planning-story-manifest.yaml`

## Notes

- Story 11.19 owns UX traceability for the platform/console integration. Product console delivery remains with Epic 6.
- Decision: On 2026-12-05, Jerome authorized scoped execution for Stories 11.10 and 11.15 under `docs/governance/approval-policy.md` (`accepted:11.2` already satisfied) and cleared their gate markers; remaining planned Epic 11 stories stay held pending ordinary story execution authorization.
- Decision: On 2026-12-16, Jerome authorized scoped execution for Story 11.7 under `docs/governance/approval-policy.md` and cleared its execution hold; remaining planned Epic 11 stories stay held pending ordinary story execution authorization.
- Decision: On 2026-12-17, Jerome kept Story 11.7 in `review` until the 2 remaining repo-level CI regressions (`Server.Tests` `McpCliGatewayQueryHandlersTests` and `IntegrationTests` `AspireTopologyTests`; `EventStore.Tests` already fixed in `763f6cb6`) are repaired on `main`; remaining planned Epic 11 stories stay held pending ordinary story execution authorization.
- Decision: On 2026-12-19, Jerome authorized scoped execution for Story 11.9 under `docs/governance/approval-policy.md` (ordered ahead of Story 13.4) and cleared its execution hold; remaining planned Epic 11 stories stay held pending ordinary story execution authorization.
- Decision: On 2026-12-26, Jerome authorized scoped execution for Stories `11.16` and `11.11` under `docs/governance/approval-policy.md` (ordered after Stories `13.2` and `13.6` review closure, `11.16` ahead of `11.11`; `11.16` scoped to known brittle pins including the 3 `GATE-VACUOUS` doc-gate scripts and `ScaffoldContractTests` within `Hexalith.CiCd` ownership rules, and `11.11` scoped to live `FrontComposer 6.6.1` runtime seams with `HermeticTestAuthenticationHandler` left as a documented test-only seam) and cleared their execution holds; remaining planned Epic 11 stories stay held pending ordinary story execution authorization.
- Decision: On 2027-01-01, Jerome approved conditional closure of Stories `11.17`, `11.18`, and `11.19` (`A`) and deferred Story `11.8` (`E3`) under `docs/governance/approval-policy.md`. Closure of `11.17`, `11.18`, and `11.19` was stopped on the required hosted CI check (`5bf26795` run `53124799009` and `cf8b0c3b` run `53131574846` failed `ConsumerDocsConformanceTests.UiE2eTestCountsStayInLockstepAcrossDocsAndSource` after `11.19`; `cd50eea2` run `53003782133` passed all `11.17`/`11.18` suites but failed `AppHost.Tests` `FoldersDevelopmentCatalogCompositionTests.SelectedOwnerCatalogBindsFinalAppIdsAndKeepsAllIntentPolicies`). All three stay in `review` (`built`, blocked) until hosted CI on `HEAD` passes green; remaining planned Epic 11 stories (`11.6`, `11.8`, `11.12`, `11.13`, `11.14`, `11.20`, `11.21`) stay held.
- Decision: On 2027-01-02, executed Jerome's `2027-01-01` Decision A conditional closures in order (`11.17 → 11.18 → 11.19`) under `docs/governance/approval-policy.md` after hosted CI passed green on `main` (`6f5539d1`, [run `53269909887`](https://github.com/Hexalith/Hexalith.Folders/actions/runs/53269909887)) following `fix-hosted-ci-e2e-counts-and-apphost-catalog-result.md`; remaining planned Epic 11 stories (`11.6`, `11.8`, `11.12`, `11.13`, `11.14`, `11.20`, `11.21`) stay held and Epic 11 remains `in-progress`.
