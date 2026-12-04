---
type: "retrospective"
epic: "epic-mvp-acceptance-closure"
---

# MVP Acceptance Closure retrospective

## Original retrospective from epic-8-retro-2026-06-27


# Epic 8 Retrospective: MVP Release Acceptance Closure

## Facilitation Note

This retrospective was produced from repository artifacts: status tracking, Epic 8 story records, Epic 7 retrospective, planning artifacts, test summaries, and gate evidence. No live retrospective responses were collected in this run, so stakeholder, deployment, and production acceptance statements are limited to evidence found in the repository.

Amelia (Developer): "Epic 8 was a release-acceptance closure epic. The useful question is not whether work was busy, but whether the release claims became enforceable evidence."

Murat (Test Architect): "The strongest outcome is that false confidence was removed: REST gaps, flattened rejections, accessibility assumptions, fail-open masks, and C3 approval state all became explicit gates."

Winston (Architect): "The important tradeoff was preserving safety invariants while still proving canonical behavior where it actually applies."

John (Product Manager): "The Legal split was the right product move. It kept completed engineering work visible without pretending an external approval was done."

## Epic Summary

Epic 8 closed the bounded MVP release-acceptance conditions created by the 2026-06-22 course correction. It was not a new feature stream.

Evidence from `sprint-status.yaml` shows all six Epic 8 stories are `done`:

| Story | Outcome |
| --- | --- |
| 8.1 | Bucket-A REST routes implemented; REST coverage moved from 32/47 to 40/47. |
| 8.2 | Ops-console diagnostics REST routes implemented; REST coverage reached 47/47. |
| 8.3 | Golden lifecycle and mixed-surface parity were wire-exercised; flattened rejection stubs were replaced. |
| 8.4 | Automated accessibility gate added for the operations console, with axe, keyboard/focus, zoom/no-clipping, CI wiring, and conformance flips. |
| 8.5 | Residual-reds baseline triaged honestly; obsolete fail-open masks removed; full UI E2E lane added. |
| 8.6 | C3 Legal sign-off recorded and the C3 governance cascade applied in lockstep. |

Epic 8 ends with the MVP release blocker set materially reduced: REST parity is 47/47, four-surface parity claims are gated on wire evidence, accessibility release evidence is automated where practical, the baseline gate no longer hides now-green tests with obsolete masks, and C3 has recorded Legal approval.

## What Went Well

- The team converted assertions into executable evidence. REST parity, accessibility, baseline integrity, and C3 governance moved from planning prose or partial checks into gate-backed records.
- Story 8.3 corrected a high-risk test double problem. Rejection-flattening gateway stubs had been manufacturing false-green parity. The shared rejection-propagating gateway made canonical 409, safe denial, and gateway-hop ACL rejection behavior visible.
- The Story 8.5 to 8.6 split preserved governance integrity. The team did not fabricate Legal approval, did not hold completed engineering work hostage to an external gate, and later applied the C3 cascade only when recorded evidence existed.
- Reviews found real risks and improved evidence quality. Examples include stale counts in Story 8.3, missing tenant revocation coverage in Story 8.2, and exact Legal signer/date/location assertions in Story 8.6.
- The accessibility story used a union model instead of equating axe with all of WCAG. It combined axe AA tags, keyboard/focus checks, zoom/no-clipping checks, and existing bUnit evidence.

## Challenges And Growth Areas

- Several stories started from stale or incomplete premises. Story 8.1 found SDK/CLI/MCP wrappers did not imply server backing; Story 8.3 found idempotency conflict needed test propagation rather than production change; Story 8.5 found several residual-red categories were already green but still masked.
- Test evidence needed repeated hardening. Multiple review fixes corrected stale counts, missing negative paths, incomplete branch coverage, and report freshness.
- Some MVP read paths remain seed-backed or in-memory by default. Stories 8.1 and 8.2 correctly documented this as an MVP limitation, but production projection-backed implementations remain a follow-up concern.
- Safe-denial behavior required careful interpretation. The literal "ACL denial returns 403" expectation had to be reconciled with the verified layered-auth path that correctly returns 404 safe denial, while still proving 403 `folder_acl_denied` at the gateway-hop and adapter layers.
- Governance traceability has nuance. Story 8.6 showed that governance approval does not automatically mean every NFR reference-pending row must flip; C3 and C4 now both demonstrate approved governance with separately surfaced traceability gaps.

## Story Analysis Patterns

Common pattern: artifact claims were useful starting points, but direct source and gate verification changed the implementation plan in nearly every story.

Recurring review feedback:

- Reconcile story records with measured test counts before close-out.
- Prove negative paths, not only happy paths.
- Keep safe-denial and metadata-only behavior explicit in tests.
- Regenerate gate evidence at the reviewed commit.
- Make conformance flips lockstep with docs and scripts.

Breakthroughs:

- The shared rejection-propagating gateway became a reusable parity safety mechanism.
- The accessibility gate established a practical, non-brittle model for release-validation UI checks.
- The baseline re-mask guard in Story 8.5 turned "honest green" into an enforceable regression rule.
- The C3 cascade in Story 8.6 made governance YAML, docs, scripts, package gates, and conformance tests move together.

Technical debt and follow-ups:

- Story 8.1 left non-blocking route coverage gaps around some read safe-denial, 404, 503, and ACL list 200 cases.
- Story 8.1 documented the remaining `idempotency_key_not_accepted` vs `idempotency_key_not_allowed` inconsistency in pre-existing provider-readiness routes.
- Seed-backed diagnostics/read models should either become production projection-backed implementations or remain explicitly owned MVP limitations.
- Governance report freshness and exact approval evidence checks should be generalized beyond C3.

## Previous Retrospective Follow-Through

Epic 7's retrospective created the context for Epic 8. Follow-through was mixed but materially improved.

| Epic 7 lesson or action | Epic 8 result |
| --- | --- |
| Keep reference-pending gaps explicit and do not narrate gaps into coverage. | Completed strongly. Story 8.5 refused to fabricate C3 approval, split the external gate into Story 8.6, then Story 8.6 recorded real Legal evidence before flipping C3. |
| Resolve or formally quarantine the stale Epic 1 CLI negative-scope reds. | Completed. Story 8.5 verified the claim was stale, confirmed Contracts.Tests green, and documented why the guards remain valid. |
| Turn UX accessibility evidence into release-validation evidence. | Substantially completed. Story 8.4 added the accessibility gate and documented remaining genuinely manual residuals as owned reference-pending rows. |
| Consolidate gates without hiding known reds. | Improved. Story 8.5 removed obsolete fail-open masks and added a regression guard against re-masking now-green tests. |
| Provide explicit C3 approval records. | Completed by Story 8.6 with recorded Legal approval and lockstep governance cascade. |
| Stand up live validation lanes for external/runtime confidence. | Not fully closed by Epic 8. The DCP-capable live boot lane appears as an open Epic 9 action item and remains relevant to Epic 10. |

No Epic 7 action items were present in the `sprint-status.yaml` `action_items` section, so this run did not mutate prior-epic action statuses there.

## Next Epic Preparation

At the point Epic 8 completed, the next epic was Epic 9: AppHost Platform Alignment And Memories Search-Index Topology. This retrospective is being run after Epic 9 is already complete and Epic 10 is active, so preparation is partly historical and partly a continuity check.

Epic 9 depended on Epic 8 in three practical ways:

- Epic 8 cleared release-acceptance blockers, so infrastructure alignment could proceed without carrying REST parity, C3, or baseline-red ambiguity.
- Epic 8 reinforced gate discipline that Epic 9 reused: conformance-backed docs, explicit residuals, and exact evidence language.
- Epic 8 kept no-spine/no-product-scope boundaries clear, which made Epic 9's infrastructure scope easier to reason about.

Continuity risk now sits mostly with Epic 10:

- The open DCP-capable `aspire run` lane from Epic 9 still matters before relying on live Memories routing evidence.
- Epic 10 should preserve the Story 8.3 lesson: no test double may flatten domain rejections or convert canonical problems into generic success/failure evidence.
- Search-index integration should keep the Epic 8 evidence standard: no hidden red lanes, no narrative-only parity claims, and no cross-tenant leakage shortcuts.

## Significant Discoveries

No product-direction replan is required from Epic 8. The discoveries were mostly evidence-integrity discoveries:

- SDK-generated coverage is not server-route coverage.
- Wire parity is not proven if the in-process gateway test double discards rejection identity.
- Axe is necessary but not sufficient for WCAG release evidence.
- A green test category can still be hidden by an obsolete CI filter.
- Governance approval and NFR traceability status are related but not identical contracts.

These do affect how later epics should be built and reviewed: evidence claims must be executable, current, and tied to the right layer.

## Action Items

| Owner | Priority | Action | Completion signal |
| --- | --- | --- | --- |
| Amelia / Murat | high | Add or extend a guard that rejects new in-process EventStore gateway test doubles which do not propagate `DomainServiceWireResult` rejections with canonical reason codes. | No flattening gateway copies exist; the shared propagating helper is the approved pattern. |
| Amelia | medium | Reconcile the remaining Epic 5 provider-readiness `idempotency_key_not_accepted` strings to canonical `idempotency_key_not_allowed`, or document a deliberate exception in contract/parity evidence. | Provider-readiness routes and tests use the canonical string, or an approved exception is recorded. |
| Murat / Amelia | medium | Extend Story 8.1 REST negative-path coverage for authenticated 403 safe denial, selected 404/503 read legs, and route-level `ListFolderAclEntries` 200 shape. | Focused Server.Tests cover the named legs without weakening safe denial. |
| Murat | high | Generalize governance gate freshness and exact approval-record checks so approval-backed criteria cannot pass with stale reports or generic Legal-approved text. | Governance gates assert regenerated evidence and exact recorded approval fields where approvals are required. |
| Paige / Winston | medium | Codify the C3/C4 precedent that governance-approved criteria may still have separately owned reference-pending NFR traceability rows. | Story templates and traceability docs no longer force incorrect NFR row flips. |
| Murat / Amelia | high | Preserve full UI E2E and accessibility gates as part of the honest-green baseline; keep no-filter and forbidden-substring conformance checks intact when CI changes. | E2E and accessibility gate reports remain green and conformance tests prevent silent filtering or disallowed CI constructs. |
| Winston / Amelia | medium | Decide whether seed-backed MVP diagnostics and transition-evidence read models become projection-backed production implementations or remain explicitly owned limitations. | Architecture and implementation tracking agree on the production disposition. |

## Readiness Assessment

| Area | Assessment |
| --- | --- |
| Story completion | Complete: 6 of 6 Epic 8 stories are `done`. |
| Retrospective status | Completed by this document and tracked in `sprint-status.yaml`. |
| REST and parity | REST is 47/47; four-surface parity claim is gated on wire evidence. |
| Accessibility | Automated accessibility gate is present; genuinely manual residuals remain explicitly owned. |
| Baseline integrity | Obsolete fail-open masks were removed; full UI E2E lane is tracked as a focused gate. |
| C3 governance | Legal approval recorded; C3 approval cascade applied; retention gate non-blocking. |
| Deployment | Not verified by this retrospective; no production deployment assertion was found in the Epic 8 records. |
| Stakeholder acceptance | Legal and PM approval evidence is present for C3; broader stakeholder acceptance beyond repository evidence was not collected in this run. |
| Open blockers | No Epic 8 story blocker remains. Cross-epic live-boot evidence remains tracked under Epic 9/Epic 10 continuity. |

## Commitments

- Do not accept narrative release claims without an executable gate or an explicit reference-pending owner.
- Keep safe-denial behavior tied to the layer where it is observed.
- Treat test counts, gate reports, and story records as artifacts that must be reconciled before close-out.
- Split external approvals from executable engineering work when the two are mixed.
- Preserve the metadata-only invariant in every gate report, failure message, and diagnostic response.

## Handoff

Epic 8 is ready to close in status tracking: all stories are done, the retrospective is complete, and follow-up actions are recorded. Epic 9 has already completed; Epic 10 should carry forward the evidence-integrity lessons, especially around live boot evidence, canonical rejection propagation, and no hidden test masks.
