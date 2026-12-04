---
type: "retrospective"
epic: "epic-apphost-and-search-index-topology"
---

# AppHost and Search-Index Topology retrospective

## Original retrospective from epic-9-retro-2026-06-23


# Epic 9 Retrospective: AppHost Platform Alignment And Memories Search-Index Topology

## Epic Summary

Epic 9 is an **infrastructure-alignment + additive-hosting** epic — not a product-feature workstream. It was created 2026-06-22 via `bmad-correct-course` (`sprint-change-proposal-2026-06-22-apphost-memories-platform-alignment.md`) from the trigger *"use eventstore, tenants, memories for app host initialization (like tenants app host)."* It carries **no new product FR scope**: the `folders`/`folders-workers`/`folders-ui` runtime surface is behavior-preserving throughout.

Sprint status shows **3 of 3 Epic 9 stories `done`** (`9-1`, `9-2`, `9-3`), each dev-completed and Senior-Developer-Review-approved on 2026-06-23. This retrospective closes the optional `epic-9-retrospective` tracking item and flips `epic-9` to `done` (all stories complete). Epic 9 is the **Phase-1 close-out** of the Memories integration track; Phase 2 (the worker-side producer that makes routing flow end-to-end) is the next epic, **Epic 10**, which is gated and currently backlog stubs.

What the epic delivered, by story:

- **9.1 — Adopt the EventStore + Tenants platform Aspire helpers.** Replaced the hand-rolled `FoldersAspireModule` EventStore/Tenants Dapr-sidecar wiring and in-code `statestore`/`pubsub` creation with `AddHexalithEventStore(eventStore, adminServer: null, …)` (gateway-only) + `AddHexalithTenantsServer(…)`; switched the AppHost csproj to the `.Aspire` helper references; added checked-in `statestore.yaml`/`pubsub.yaml`/`resiliency.yaml` Dapr components. Required a **backward-compatible cross-submodule change** to `Hexalith.EventStore.Aspire` (Option A) to add gateway-only support (nullable `adminServer`/`adminUI` + a new `AddHexalithEventStoreGatewayProject`), committed in the submodule (`79fb952b`) and consumed via gitlink `c6e40e6b` (v3.18.0). Also aligned `CommunityToolkit.Aspire.Hosting.Dapr` 13.0.0 → 13.4.0-preview to resolve an NU1605.
- **9.2 — Add the Memories search-index server to the topology.** Purely-additive hosting: `AddHexalithMemoriesSearchIndexServer(…)` reusing the shared EventStore `statestore`/`pubsub`; added `secretstore.memories.yaml`/`llm.memories.yaml`/`secrets.json`; `HexalithMemoriesRoot` + the `Hexalith.Memories.Aspire` ref; the `MemoriesAppId = "memories"` constant; re-scoped the shared components for `memories`; and registered `memories` as a **deny-by-default** production app-id (sixth access-control doc, sidecar binding, empty pub/sub scopes, regenerated semantic hash) — with **no** invoke allow-rules (correctly deferred to Epic 10).
- **9.3 — Apply Folders→Memories routing config + sync artifacts.** Set `EventStoreIntegration__Routing__SourceToTenantMap__hexalith-folders = folders-index` + `AutoProvisionRoutedTenants = true` on the `memories` resource via a testable production helper `WithFoldersMemoriesSourceRouting()`; pinned `MemoriesSourceId`/`MemoriesIndexTenant` constants; added two net-new `architecture.md` lines; authored the Memories search-index handoff doc recording the Epic-10 gating. Production policy + deploy artifacts deliberately **unchanged**.

**End-state test posture (2026-06-23):** build `Hexalith.Folders.slnx` 0/0; `IntegrationTests` 610/0; `Contracts.Tests` 274/0; `UI.Tests` 521/0 (incl. `AppHostBootSmokeTests`). All counts independently re-run in review, not trusted from the record.

## Participants

- Jerome — Project Lead (autonomous; no live input this run)
- Amelia — Developer / facilitator
- Winston — System Architect
- Murat — Test Architect and Quality Advisor
- John — Product Manager
- Paige — Technical Writer

> This retrospective was run in autonomous YOLO mode. All findings below were synthesized from the three Epic 9 story records, the sprint-change-proposal that created the epic, the Memories search-index handoff doc, the Epic 10 stub definitions, sprint-status, the architecture/epics/project-context artifacts, and the Senior Developer Review sections of each story. No claim of live stakeholder participation is made.

## What Went Well

- **Context-rich, code-grounded story specs converted risky infra work into first-pass-green tasks.** Every story carried exhaustive Dev Notes: the exact current-state code being replaced, the canonical Tenants AppHost target pattern, pinned helper signatures, line-level source references, and a "Critical Implementation Notes" block that pre-identified the highest-risk traps **before any code was written**. Story 9.1's spec pre-discovered that the platform helper would `ArgumentNullException` on `adminServer: null` (`HexalithEventStoreExtensions.cs:141`) and laid out Option A vs Option B with full evidence — turning a cross-submodule change into a deterministic decision rather than a mid-implementation surprise.
- **The cross-submodule change was made backward-compatible and proven so.** 9.1's Option A made `adminServer`/`adminUI` nullable and guarded all admin/UI wiring behind `if (adminServer is not null)`, then **verified** backward-compatibility by building `Hexalith.EventStore.AppHost` (the canonical non-null caller) against the modified helper. The change benefits every platform consumer, not just Folders, and broke no existing caller.
- **Closed-set conformance tests made the correct change the only green change.** `AppHostPlatformCompositionConformanceTests`, `DaprPolicyConformanceTests`, and `ContainerImageConformanceTests` derive their expectations from closed sets keyed off `FoldersAspireModule` constants. Adding `memories` (9.2) forced exactly: move `memories` forbidden→expected scope, add to `StableAppIds`, add the sixth deny-by-default doc + sidecar binding + empty pub/sub scopes, and regenerate the semantic hash — and nothing else passed. The guardrails caught scope drift precisely instead of relying on reviewer vigilance.
- **Deny-by-default honesty discipline was preserved (continuity from Epic 7).** 9.2 registered `memories` with `policies: []` and empty pub/sub topic scopes, explicitly declining to invent speculative `folders → memories` invoke rules that the negative-test suite could not meaningfully exercise. 9.3 added routing env vars with **zero** policy/deploy changes (routing ≠ permission). This is exactly the Epic 7 "reference-pending / no narrated-coverage" posture applied correctly.
- **Adversarial review added real coverage, not nits.** Each Senior Developer Review independently re-ran the build and the three suites (not trusting reported counts) and auto-fixed genuine gaps: 9.1 added a test exercising the production **YAML-`LocalPath`** component-sourcing branch (the existing topology tests only drove the in-code/null-path branch); 9.3 added a null-guard `[Fact]` for the new helper plus a return-contract `ShouldBeSameAs` assertion. Test counts rose because the additions were real and green (605→610 on IntegrationTests across the epic).
- **Non-circular test design was a conscious choice.** 9.3 encapsulated the routing in a single production helper (`WithFoldersMemoriesSourceRouting`) that **both** `Program.cs` and the test invoke, deliberately avoiding the "re-implement the wiring in the test and then assert it" circular trap. The test exercises the same code path production uses; the constant assertions are the guaranteed-green contract floor.
- **Strict scope phasing held cleanly across all three stories.** Each story named exactly what it deferred and to whom: 9.1→9.2 (no `memories`), 9.2→9.3 (no routing), 9.3→Epic 10 (no producer, no invoke-auth, no pub/sub topic). No story over-reached its boundary, and the handoff doc records the Epic 10 line precisely. This is what kept a multi-store infra change reviewable in independent increments.

## Challenges And Growth Areas

- **`aspire run` live boot was never verified — across all three stories.** An **environment-wide Aspire CLI (13.4.5) vs DCP/Hosting (13.4.6) `--tls-cert-file` certificate-trust mismatch** aborted DCP orchestration before any resource was created, in 9.1, 9.2, and 9.3 identically. The live-boot half of AC6 (9.1) / AC7 (9.2, 9.3) is therefore **unverified**; composition correctness rests entirely on build + structural/conformance tests. This is the single largest residual gap: the composed topology — `eventstore`/`tenants`/`memories`(+`memories-vectors`/`memories-graphs`)/`folders`/`folders-workers`/`folders-ui`, and the `folders-index` auto-provisioning — has never actually been observed booting healthy. It is an environmental toolchain defect, **not** a topology defect, but an entire AC half is owed to a DCP-capable environment / CI.
- **Three-way Aspire version drift in planning artifacts was flagged but left unreconciled.** Verified during this retro: `Directory.Packages.props` (authoritative) pins **Aspire 13.4.6** + `CommunityToolkit.Aspire.Hosting.Dapr 13.4.0-preview.1.260602-0230`, while `architecture.md` (§420, §561/I-1, §1488) still says **13.3.0** + 13.0.0, and both `epics.md` AR-INFRA-01 (§328) and `project-context.md` (§41) say **13.4.3** + 13.0.0. The sprint-change-proposal listed a §1486 version-note reconciliation as Phase-1 doc-sync (§4.2), so it was technically in Epic 9's scope, but 9.1 and 9.3 both deliberately punted it as "a focused follow-up against the authoritative `Directory.Packages.props`." It remains open. *(Reconciled in this retro's documentation pass — see Action Items + the doc-update appendix.)*
- **Cross-repo package-version coupling surfaced mid-implementation (NU1605).** 9.1's restore failed because Folders pinned `CommunityToolkit.Aspire.Hosting.Dapr 13.0.0` while the platform `.Aspire` helpers pulled 13.4.0-preview — a transitive downgrade. Resolved (user-approved) by aligning the Folders central pin. As more `.Aspire` helpers are consumed cross-repo, this version-coupling will keep recurring unless tracked deliberately.
- **Transient `bin`/`obj` build file-lock races recurred (MSB3026/MSB4018).** Caused by the VS Code C# Dev Kit build host locking output dirs while `dotnet build` ran concurrently — observed in 9.1 and 9.2, clears on a clean retry. Environmental, not a code defect, but it injects noise into "0 Warning(s)" claims and forced retries.
- **The checked-in `resiliency.yaml` is functionally inert in gateway-only mode (9.1 LOW-1).** The platform helper consumes `resiliencyConfigPath` **only** to set the admin-server's `AdminServer__ResiliencyConfigPath` env var; with `adminServer: null`, that block is skipped, so `resiliency.yaml` is passed but wired into no sidecar's resources. It is behavior-preserving (the original Folders topology had no resiliency at all) and correctly **not** auto-fixed inside a behavior-preserving refactor — but it is dead config that reads as live, and is owed a resolution (helper enhancement or removal-with-rationale).
- **Minor dev-record test-count slips recurred (caught in review).** 9.2 reported 268/606 vs actual 274/608; 9.3 reported 609 vs actual 610. In every case reality was strictly *better* (devs added more tests than the minimum and under-counted them), and review corrected the records — but the pattern echoes the Epic 7 "record accuracy slipped" lesson: reconcile counts at story close, not only at review.

## Key Lessons

1. **Front-loading exhaustive, code-grounded story specs is the highest-leverage practice for infra refactors.** Current-state code + canonical target pattern + pinned signatures + pre-identified traps ("Critical Implementation Notes") is what made a cross-submodule change a first-pass-green task. Pre-discovering the `adminServer: null` throw and the closed-set conformance traps removed the two biggest sources of mid-flight churn.
2. **Closed-set conformance tests are a double-edged contract.** They make the correct change the only green change (an excellent guardrail), but they also mean every additive change must touch a precise, enumerated artifact set in lockstep — hash regen, `StableAppIds`, scope lists, sidecar bindings. Document that exact lockstep set in the story (9.2 did this well in its Critical Implementation Notes) so the dev edits the whole set, not a subset.
3. **Honest deny-by-default beats speculative permissions for not-yet-callable services.** `memories` ships with no callers and empty topic scopes because no producer exists; inventing `folders → memories` allow-rules now would create conformance cases the negative suite cannot meaningfully exercise. The real caller policies + 7-category negative rows land in Epic 10 with the producer.
4. **Encapsulate config-wiring in a production helper that both Program and tests call.** A test that re-implements the wiring inline and asserts it proves nothing about production. The `WithFoldersMemoriesSourceRouting` pattern gives non-circular coverage; pair it with constant assertions as the guaranteed-green floor.
5. **An entire AC half resting on an environmental blocker is a real, named gap — not "done."** Structural/conformance tests prove composition correctness but do **not** prove the topology boots. A DCP-capable boot lane (or `aspire update` to align CLI↔DCP) is required to actually close AC6/AC7's live-boot half.
6. **Cross-repo version coupling needs proactive tracking, not reactive NU1605 firefighting.** When a repo consumes sibling `.Aspire` helpers under separate central package management, transitive-downgrade conflicts are predictable. Align the shared pins deliberately and document the coupling.

## Previous Retrospective Follow-Through

The immediately-preceding epic is **Epic 8** (MVP Release Acceptance Closure), which is **still `in-progress`** (story `8-6` is BLOCKED-PENDING-LEGAL) and has **no retrospective on file** (`epic-8-retro-*.md` does not exist). There is therefore no formal Epic 8 retrospective to cross-reference. For continuity, the most recent completed retro is **Epic 7** (`epic-7-retro-2026-05-31.md`); several of its lessons were directly relevant to Epic 9 and are assessed below.

| Epic 7 lesson / commitment | Epic 9 outcome |
| --- | --- |
| *Reference-pending is a first-class release state; never narrate a gap into "covered."* | **Applied.** 9.2 kept `memories` honestly deny-by-default (no callers, empty topics); 9.3 added routing without inventing permissions. The Epic-10 gating is named explicitly in the handoff doc. |
| *Verify on the real CI target, not the local machine.* | **Reinforced — the hard way.** Epic 9 could not verify `aspire run` locally at all (DCP/TLS blocker); the live-boot evidence is explicitly owed to a DCP-capable env / CI. The lesson's spirit (local green ≠ proven) is exactly the residual gap here. |
| *Record accuracy slipped under pressure.* | **Recurred, but minor and caught.** Dev test counts were slightly under-reported (reality strictly better); review corrected them each time. Worth converting into a close-time reconciliation habit. |
| *Negative controls must run the real validator / non-circular coverage.* | **Applied.** 9.3 routed both production and test through one helper; reviews added real-branch coverage (YAML `LocalPath`, null-guard) rather than tautological assertions. |
| *A conformance test that isn't wired into a lane is documentation, not a gate.* | **Held.** The conformance suites Epic 9 extended are already wired; no inert-test class was introduced. |

## Next Epic Preview — Epic 10: Folders Worker-Side Semantic-Indexing Producer & Bridge Projection

Epic 10 is Phase 2 — the worker-side producer + Folders-owned bridge projection that makes the Epic 9 routing flow end-to-end and exposes an authorized, security-trimmed Folders query facade over Memories. It is currently **5 backlog stub stories** (`10-1`…`10-5`) pending `create-story`.

**Dependencies on Epic 9 (all satisfied):**

- The `hexalith-folders → folders-index` routing config (9.3) is the **activation target** for Story 10.4 (`SearchIndexEntryChanged` emission). It is present and dormant.
- The `memories` server hosting (9.2) — including `memories-vectors`/`memories-graphs` and the shared-component scoping — is in place.
- The `MemoriesSourceId = "hexalith-folders"` constant (9.3) is the CloudEvents source the 10.4 producer must stamp; the handoff doc §5 specifies the exact CloudEvent contract.

**Gating prerequisites (NOT satisfied — block Epic 10 kickoff):**

- **C4** (large-file guardrail) and **C9** (path-exposure policy) — Epic 10 is explicitly gated on both.
- `create-story` for 10.1–10.5 (they are seed-level stubs; ACs will be detailed per story).
- The **`folders`/`folders-workers` → `memories` invoke authorization** (production deny-by-default caller policies + their negative-test rows + the `memories`-topic pub/sub scope) that 9.2/9.3 deliberately deferred. This is the closed-set conformance lockstep Epic 10 must perform when the producer lands.
- Story 10.5 needs net-new **PRD FR + architecture query-facade section + UX "indexing status" console projection** when scheduled.

**No fundamental Epic 10 replan is required.** Everything Epic 9 deferred is already anticipated in the Epic 10 stub ACs and the handoff doc. The Memories server-side router is proven (live `tenants-index` integration), so 10.4 has no Memories-side unknowns.

## Significant Discoveries

- **The live-boot path is blocked environment-wide, so AppHost composition has only ever been validated structurally.** This is new to Epic 9 (Epic 7's blocker was VSTest socket denial; this is the Aspire CLI↔DCP `--tls-cert-file` mismatch). It is environmental, but it means the most basic operational assertion — "the topology boots healthy" — is unproven for the new composition. **Not** a topology defect; **is** an unclosed AC half.
- **A verified three-way planning-artifact version drift** (`architecture.md` 13.3.0 vs `epics.md`/`project-context.md` 13.4.3 vs authoritative `Directory.Packages.props` 13.4.6). This is genuine doc-vs-code drift, analogous to the Epic 7 "architecture text references components that do not exist" discovery — and is reconciled in this retro's documentation pass.
- **No significant discovery requires an Epic 10 plan change.** The deferred invoke-authorization, the producer contract, and the C4/C9 gating are all already accounted for in the Epic 10 stubs and the handoff. The plan is sound; the path forward is the action-item list, not a course correction.

## Action Items

| Owner | Action | Rationale | Priority |
| --- | --- | --- | --- |
| Jerome / Platform | Stand up a **DCP-capable `aspire run` boot lane** (CI job or local environment) — or run `aspire update` to align the Aspire CLI (13.4.5) to DCP/Hosting (13.4.6) — and record the live-boot evidence: `eventstore`/`tenants`/`memories`(+`memories-vectors`/`memories-graphs`)/`folders`/`folders-workers`/`folders-ui` healthy, **no** `eventstore-admin*`, `folders-index` auto-provisioned. | Closes the live-boot half of AC6 (9.1) / AC7 (9.2, 9.3) owed across all three stories — the single largest residual Epic 9 gap. | High |
| Winston | Reconcile the **three-way Aspire version drift**: update `architecture.md` (§420, §561/I-1, §1488) and `epics.md` AR-INFRA-01 (§328) and `project-context.md` (§41) to the authoritative `Directory.Packages.props` pins (Aspire **13.4.6** + `CommunityToolkit.Aspire.Hosting.Dapr` **13.4.0-preview.1.260602-0230**). | Verified drift; was technically in Epic 9 scope (sprint-change §4.2) but punted by 9.1/9.3. | Medium |
| Amelia | Resolve the **inert `resiliency.yaml`** in gateway-only mode (9.1 LOW-1): either enhance `Hexalith.EventStore.Aspire` to load resiliency for gateway-only sidecars, or remove the dead file with a documented rationale. | Dead config that reads as live; behavior-neutral today but a latent trap when active resiliency is wanted. | Medium |
| Murat + Amelia | Carry the deferred **`folders`/`folders-workers` → `memories` invoke authorization** into Epic 10: production deny-by-default caller policies + the 7-category negative-test rows + the `memories`-topic pub/sub scope, updating the conformance closed-sets in lockstep when Story 10.4's producer lands. | 9.2/9.3 honestly deferred this; it is the Epic 10 conformance prerequisite that activates routing safely. | High |
| John | Run `create-story` for Epic 10 stubs **10.1–10.5** and confirm **C4** (large-file) + **C9** (path-exposure) gating readiness before Epic 10 kickoff. | Epic 10 is backlog stubs gated on C4/C9; create-story + gate confirmation are the kickoff blockers. | High |
| Amelia | Document and proactively align the **cross-repo `CommunityToolkit.Aspire.Hosting.Dapr` / Aspire version coupling** between Folders and the platform `.Aspire` submodules to prevent NU1605 recurrence as more helpers are consumed. | 9.1 hit a transitive-downgrade NU1605; the coupling will recur unless tracked deliberately. | Medium |
| Amelia | Reconcile **dev-record test counts at story close** (not only at review). | Minor under-counts recurred (9.2, 9.3); echoes the Epic 7 record-accuracy lesson. | Low |

## Readiness Assessment

| Area | Assessment |
| --- | --- |
| Story completion | Complete: 3 of 3 Epic 9 stories `done`, each Senior-Developer-Review-approved. |
| Sprint status | All `9-*` stories `done`; this retro marks `epic-9-retrospective` `done` and flips `epic-9` → `done`. |
| Build & tests | `Hexalith.Folders.slnx` 0/0; IntegrationTests 610/0; Contracts.Tests 274/0; UI.Tests 521/0 — re-run independently in review. |
| Composition correctness | Proven structurally: gateway-only yields no `eventstore-admin*`; `memories` sidecar + components + containers present; routing env vars resolve on the composed resource; deny-by-default `memories` policy/scopes intact. |
| Live boot (`aspire run`) | **Unverified** — environment-wide Aspire CLI 13.4.5 / DCP `--tls-cert-file` mismatch blocks DCP orchestration. Owed to a DCP-capable env / CI. (Action item, High.) |
| Behavior preservation | `folders`/`folders-workers`/`folders-ui` app-ids, sidecars, references, `WaitFor` edges, and JWT/Keycloak wiring unchanged across all three stories. |
| Cross-submodule change | 9.1 Option A (`Hexalith.EventStore.Aspire` gateway-only support) committed (`79fb952b`), released at gitlink `c6e40e6b` (v3.18.0), backward-compatibility proven by building the non-null caller. |
| Production policy | `memories` deny-by-default (no callers, empty topic scopes); invoke authorization correctly deferred to Epic 10. Deploy artifacts unchanged by 9.3. |
| Planning-artifact consistency | App-ID lists include `memories` (verified). **Aspire version drift** across architecture/epics/project-context vs the authoritative pin — reconciled in this retro's documentation pass. |
| Routing | `hexalith-folders → folders-index` (`AutoProvisionRoutedTenants=true`) present and dormant; end-to-end gated on the Epic 10 producer (handoff doc authored). |

## Commitments

- Treat the live-boot AC half as **owed, not done**, until a DCP-capable lane records it; do not let structural tests narrate "boots healthy."
- Keep not-yet-callable services honestly deny-by-default; add invoke authorization only with the producer that exercises it.
- Encapsulate config-wiring in production helpers that tests call — never assert a re-implementation.
- Keep planning-artifact versions reconciled against the authoritative `Directory.Packages.props`, not hand-maintained prose.
- Front-load code-grounded story specs (current-state + canonical target + pinned signatures + pre-identified traps) for infra work.
- Track cross-repo package-version coupling proactively.

## Handoff

Epic 9 completes Phase 1 of the Memories integration track: the Folders AppHost now composes EventStore (gateway-only) + Tenants + the Memories search-index server purely through the shared platform Aspire helpers, with `hexalith-folders → folders-index` routing configured and dormant. The runtime surface is behavior-preserving; the conformance guardrails (closed-set scopes, deny-by-default policy, gateway-only no-admin invariant) all hold; the test baseline is green and independently re-verified.

The epic is **structurally complete and conditionally validated**: every acceptance criterion is met except the **live-boot half**, which is blocked by an environment-wide Aspire CLI/DCP certificate-trust mismatch and is owed to a DCP-capable environment / CI (top action item). No replanning is required. The path to Epic 10 is: align the Aspire version artifacts, resolve the inert `resiliency.yaml`, confirm C4/C9 readiness, `create-story` the Epic 10 stubs, and land the deferred `folders → memories` invoke authorization alongside the worker-side producer — at which point the routing this epic configured begins to flow end-to-end.
