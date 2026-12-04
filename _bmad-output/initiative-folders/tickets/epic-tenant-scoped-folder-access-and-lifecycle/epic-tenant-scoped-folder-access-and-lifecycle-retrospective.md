---
type: "retrospective"
epic: "epic-tenant-scoped-folder-access-and-lifecycle"
verdict: "accepted-with-open-items"
---

# Tenant-Scoped Folder Access and Lifecycle retrospective

## Original retrospective from epic-2-retro-2026-08-25


# Epic 2 Retrospective: Tenant-Scoped Folder Access And Lifecycle

Retro run 2026-08-25, three months after Epic 2 closed. That distance is an
asset, not a defect of the review: Epics 3–12 have since exercised every
surface Epic 2 laid down, so this retrospective can report which of Epic 2's
decisions held and which ones the codebase is still paying for.

## Epic Summary

**Epic:** 2 — Tenant-Scoped Folder Access And Lifecycle
(`_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md:825-949`)

**Stories:** 10 of 10 `done`; `pending_stories` empty
(`sprint_status.py detect-epic --epic 2`, `sprint-status.yaml:75-86`).
The completeness gate passed — no unfinished story was retro'd over.

**Diff range:** `a2a301e^..d179d92` — from `a2a301e` "feat: Implement Folders
Domain Service and Authorization" (2026-05-18, the first Epic 2 implementation
commit) through `d179d92` "feat(story-2.9): react to tenant events in workers"
(2026-05-24). 105 commits, 0 merges, 0 binary revisions.

**Change volume across the range** (`git_evidence.py`): 74,547 added /
2,797 deleted across 698 paths — `src/` 10,582 added over 199 files,
`tests/` 10,078 added over 80 files, `_bmad-output/` + `docs/` 24,566 added
over 93 files.

### Evidence inventory

| Input | Status |
|---|---|
| Epic spec with declared ACs | Available — `epics.md:825-949`, Given/When/Then per story |
| Story artifacts (10) | Available — `_bmad-output/implementation-artifacts/2-*.md` |
| Diff range + churn | Available — `git_evidence.py`, range above |
| Per-story commit attribution | **Unavailable** — see Finding 4; only 2 of 105 subjects name a story |
| Sprint status | Available — `sprint-status.yaml` |
| Previous retro (Epic 1) | Available — `epic-1-retro-2026-05-18.md` |
| Session logs | **Unavailable** — no session records retained for the May 2026 stories; process lessons below are drawn from story artifacts, review rounds, and commit history instead, and that narrowing is recorded here |
| Sub-agent delegation | **Not used** — aggregate views were derived inline per the session's standing constraint; scope narrowed to the highest-value views (architecture delta, spec reconciliation, duplication, size growth) |
| `bmad-review` on the epic diff | **Not run** — the May 2026 diff has been substantially rewritten by Epics 3–12, so a review of that historical diff would report against code that no longer exists. The code lenses were applied inline to the Epic-2-originated files **as they stand today**; that narrowing is recorded here |

## Findings

### Finding 1 — The archive story shipped green and unwired; only round-2 review caught it (accept as-is; lesson codified)

Story 2.8 recorded a full green suite at close — `dotnet test
Hexalith.Folders.slnx` at **623 passed, 1 skipped, 0 failed**
(`2-8-archive-folders-with-audit-preservation.md`, Debug Log References) —
while no production `/process` callback invoked the archive gate at all.
`docs/adrs/0001-folder-domain-processor-persistence.md` states it plainly:
"Story 2.8 added archive command validation, decision-bound idempotency,
ACL/policy checks, and append-conflict reread inside `FolderArchiveTenantGate`,
but round-2 review found that no production `/process` callback invoked the
gate." A whole extra story — 2.8b — existed only to repair that.

The tests were green because they exercised the gate directly and the endpoint
through a mocked `IEventStoreGatewayClient`. Nothing in the suite crossed the
REST → gateway → `/process` → processor → gate → persistence boundary.

**Disposition: accept as-is.** The instance was fixed by 2.8b, and the lesson is
already codified as a standing project rule: `_bmad-output/project-context.md`
now requires every mutation-command story to include an in-process integration
test that does **not** mock `IEventStoreGatewayClient`, and names this episode
directly — "that is the 2.8/2.8b 'green tests, broken production wiring' trap."
This is the best outcome an epic defect can have: a one-line rule that makes the
same failure impossible to repeat silently.

**Upstream lesson:** already applied. No new action item.

### Finding 2 — Story-level negative scope summed to an epic-level capability that did not exist at close (fix now — process)

Epic 2's own outcome statement (`epics.md:827`) claims: "Tenant administrators
and authorized actors can create folders, manage access, inspect effective
permissions, archive folders, and receive safe authorization evidence."

At `d179d92`, the Server exposed exactly five route mappings, all in one file
(`git show d179d92:src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs`):
`POST /process`, `POST /project` (501), `GET .../effective-permissions`,
`POST .../archive`, `GET .../lifecycle-status`. There was **no** `POST
/api/v1/folders` and **no** `.../acl` route — even though the Contract Spine at
that same commit declared both (`hexalith.folders.v1.yaml:36`, `:286`, `:355`).
`FolderDomainProcessor` at that commit dispatched **only** `ArchiveFolder`;
every other command returned `UnsupportedCommandType`
(`git show d179d92:src/Hexalith.Folders.Server/FolderDomainProcessor.cs:50-53`).

So at Epic 2 close, no actor could create a folder or grant/revoke access
through any surface. Those paths landed on 2026-06-23 in commit `2df3c41`,
"feat(story-8.1): Implement the 8 missing Bucket-A canonical REST server
routes" — a different epic, a month later, found by the Epic 5 parity audit.

**This is not a story defect.** Stories 2.3 and 2.4 declared this scope-out
explicitly and honestly: 2.4 AC15 — "it exposes no mutation path outside the
domain command/aggregate surface introduced here"; 2.3 AC12 lists the same
exclusions. Each story did what it said. The gap is structural: no story in the
epic owned "make Epic 2's commands reachable," and nothing checked the epic's
own outcome sentence against the sum of its stories.

**Disposition: fix now (process).** The instance is closed by Story 8.1. The
prevention is an epic-close reachability check — see Action Item 1.

### Finding 3 — ADR-0001's story-scoped persistence decision became a system-wide one, and is now Epic 12 (defer — owned)

`docs/adrs/0001-folder-domain-processor-persistence.md`, dated 2026-05-20 and
scoped "Accepted for Story 2.8b implementation," chose Option B: the Folders
gates keep persistence ownership through `IFolderRepository`, and
`FolderDomainProcessor` returns `DomainResult.NoOp()` for accepted mutations
"so the EventStore framework does not double-write folder events."

The ADR was locally well-reasoned and explicitly recorded its own tradeoff:
"This deliberately bypasses EventStore framework event persistence for folder
mutation events... so a later architecture story can revisit Option A or C
deliberately."

Three months on, `InMemoryFolderRepository` is still the sole implementation of
`IFolderRepository` (`src/Hexalith.Folders/Aggregates/Folder/`), registered as
the production default at
`src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:58`
(`services.TryAddSingleton<IFolderRepository, InMemoryFolderRepository>()`).
It has grown from 208 lines at Epic 2 close to 613 today. Every folder mutation
in the system lands in a process-local dictionary.

The architecture now names this decision explicitly as production-blocking —
`epics.md:251`, AR-CURRENT-03: "Production must replace the ADR-0001 NoOp
repository and `/project` 501 with an EventStore-backed `IFolderRepository`,
durable replay, and a bootable deployed host." Epic 12 Story 12.1
(`epics.md:2614-2624`) owns exactly that, and is `backlog`.

**Disposition: defer — already owned.** No new item; this finding exists to
record the provenance, so Epic 12's scope is understood as unwinding an Epic 2
decision rather than adding new work. The honest read is that Epic 2's ACs
saying events are "persisted" and ACL changes "recorded and projected" were met
in the in-process sense and not in the durable sense, and that gap was
deliberate and documented from day one — not discovered later.

### Finding 4 — Epic 2 is the only epic without per-story commit attribution (fix now — process)

Of the 105 commits in range, **2** name a story in the subject: `d179d92`
(`feat(story-2.9):`) and `d9dbffd` ("Apply story 2.8 round-3 review hardening").
`git_evidence.py --stories 2-1,...,2-9` therefore returned an empty `stories`
list for essentially the whole epic, and per-story commit attribution had to be
abandoned for this retrospective.

Composition of those 105 commits: **54 (51%)** are predev-hardening / preflight
bookkeeping ("Record predev hardening preflight failure", "Log predev hardening
no-op run"), and only **13** are `feat:`/`fix:`. Half the epic's commit history
is process telemetry that made the real history harder to read.

From Epic 3 onward the convention changed and held — `78ebc28
feat(story-3.1):`, `ab39a96 feat(story-3.2):`, `a357545 feat(story-3.3):`, and
every Epic 4 commit. So this is a closed regression in practice, but nothing
enforces it.

**Disposition: fix now (process).** See Action Item 2.

### Finding 5 — Three sibling gates from one epic resolve the same append outcome two different ways (fix now — latent, Epic 12 hazard)

Epic 2 created three near-identical gate classes. `FolderAccessTenantGate` and
`FolderArchiveTenantGate` both route `FolderAppendOutcome.AppendConflict` into a
`ResolveAppendConflict` helper that re-reads state and returns deterministic
no-op/duplicate evidence
(`FolderArchiveTenantGate.cs:126-127`, `:142-153`).
`FolderCreateTenantGate` maps the same outcome straight to
`FolderResultCode.AppendConflict` with no re-read
(`FolderCreateTenantGate.cs:125-126`).

Story 2.3's own AC9 asks for the archive/access behavior: when create "races
another same-folder create, then the command returns deterministic
duplicate/already-exists evidence." The create gate returns `append_conflict`
instead.

Two qualifiers keep this honest, and both matter:

1. **It is unreachable in production today.** `InMemoryFolderRepository` never
   returns `AppendConflict` — it emits only `FingerprintMatched`,
   `FingerprintConflict`, and `Appended` (`InMemoryFolderRepository.cs:134-149`).
2. **The current behavior is deliberately pinned by a test** —
   `FolderCreationIdempotencyTests.cs:133-144`,
   `AppendConflictShouldReturnStableEvidenceWithoutSecondEvent`, asserts
   `result.Code.ShouldBe(FolderResultCode.AppendConflict)`.

So this is not a live bug and not an oversight. It is a divergence that becomes
reachable the moment Epic 12 Story 12.1 swaps in a durable repository that
*can* return `AppendConflict` — at which point create will surface a different
result code from its two siblings for the same race, and a test will defend the
inconsistency.

**Disposition: fix now — but scheduled into Story 12.1, not before it.**
See Action Item 3.

### Finding 6 — Epic 2 seeded the two files that later epics grew into god-files (defer — confirm Epic 11 ownership)

Epic 2 created `FoldersDomainServiceEndpoints.cs` (it did not exist at
`a2a301e^`) at **796 lines**. Today it is **6,560 lines** — one `public static
class`, one `MapFoldersDomainServiceEndpoints` method, **37** route mappings.
`FolderDomainProcessor.cs` went from **219** lines to **1,464**, its dispatch a
flat if-chain over 16 command types (`FolderDomainProcessor.cs:106-171`).
`FolderCommandValidator.cs` went 453 → 975; `FolderAggregate.cs` 243 → 922.

No single story did anything unreasonable; each added its own routes and its own
`ProcessXxxAsync` to the file the previous story had established. That is
exactly the growth pattern no per-story review can see.

Separately, the gate skeleton — `Handle`, `HasCompetingClientTenant`,
`EvaluateAcl`, `Map(TenantAccessOutcome)`, `ResolveAppendConflict` — is now
re-implemented across **five** classes with no shared base or helper: Epic 2's
`FolderCreateTenantGate` (8.3 KB), `FolderAccessTenantGate` (12.2 KB),
`FolderArchiveTenantGate` (12.1 KB), plus later `OrganizationAclTenantGate`
(5.2 KB) and `OrganizationProviderBindingTenantGate` (6.1 KB). Epic 2 wrote the
template three times; later epics copied it twice more.

A smaller divergence sits inside the same folder from the same epic:
`FolderCreateTenantGate` uses an explicit constructor with backing fields
(`:5-21`) while its two siblings use primary constructors (`:5-8` in each) —
three files, one epic, two idioms.

**Disposition: defer — confirm ownership.** Epic 11 Stories 11.4
(`consolidate-server-transport-envelope-and-route-helper-duplication`) and 11.5
(`consolidate-domain-provider-duplication...`) plausibly cover this, both
`backlog`. See Action Item 4.

### Finding 7 — `/project` has returned 501 since Epic 2, and a test pins it (defer — owned)

Story 2.1's AC1 required the host to register "the Folders EventStore
domain-service surfaces for `/process` command invocation and `/project` query
invocation." Epic 2 registered `/project` as a route whose entire body is a 501
problem response (`git show d179d92:...FoldersDomainServiceEndpoints.cs:67-71`).
It is unchanged today at `FoldersDomainServiceEndpoints.cs:92-96`, and
`ServerEndpointRegistrationTests.cs:86`
(`ProjectRouteShouldReturn501NotImplemented`) locks the behavior in.

**Disposition: defer — already owned.** `epics.md:251` (AR-CURRENT-03) and Epic
12 Story 12.1 (`epics.md:2619` — "`/project` consumes events rather than
returning 501") own it. Recorded here for provenance only; no new item.

## Behavior Verification

Runtime behavior **was** exercised, against the code as it stands today
(2026-08-25) rather than the May 2026 tree:

- `dotnet test tests/Hexalith.Folders.IntegrationTests --filter
  FullyQualifiedName~ArchiveFolderProcessWiring` → **17 passed, 0 failed**.
  This is the non-mocked REST → gateway → `/process` → `FolderDomainProcessor`
  → `FolderArchiveTenantGate` → `IFolderRepository` path that Story 2.8b built.
  Epic 2's flagship production path is still green.
- `dotnet test tests/Hexalith.Folders.Tests --filter
  Aggregates.Folder|Authorization|Projections.TenantAccess` → **724 passed,
  0 failed** across Epic 2's domain, authorization, and tenant-projection
  surfaces.

The four pre-existing reds recorded in `sprint-status.yaml` (DW-298, Story 3.11
Octokit) are outside Epic 2's surfaces and did not appear in either lane.

Not exercised: deployed/Dapr runtime behavior. The archive path was proven
in-process only, and — per Finding 3 — no durable persistence exists to verify,
so restart survival was not and could not be tested.

## Previous-Retro Follow-Through

`epic-1-retro-2026-05-18.md` committed six action items. **None of them were
written into `sprint-status.yaml`'s `action_items` array** — the file contains
no entry with `epic: 1`, and the machine-readable ledger only begins with
2026-06-27 entries. So for every item below the selector is legacy-style
(`epic` + exact `action` text) and **there is nothing in the file to select**;
no `--set-action-status` transition can be proposed for any of them. That
itself is the follow-through story: Epic 1's retro produced commitments that
left no machine-readable trace.

| # | Action (exact text from Epic 1 retro) | Owner | Landed? | Evidence | Proposed status |
|---|---|---|---|---|---|
| 1 | Keep Epic 1 retrospective and sprint-status metadata current. | Amelia | Yes | `sprint-status.yaml:55` `epic-1: done`, `:72` `epic-1-retrospective: done`; `last_updated` maintained continuously through 2026-08-25 | none — not in ledger |
| 2 | Triage `deferred-work.md` before each Epic 2 story that touches the same surface. | Amelia | Partial | `deferred-work.md` carries Epic-2-era entries (e.g. `:1903`, the `OrganizationAclTenantGate` unwired-gate tracking note) and Epic 2 story files record explicit `[Review][Defer]` dispositions (`2-3-...md:132-134`, `2-4-...md:129-131`). No evidence of a per-story triage step as a distinct gate | none — not in ledger |
| 3 | Review Epic 2 stories against the Epic 1 contract boundaries before implementation begins. | Winston | No evidence found | Party-mode and advanced-elicitation reviews are recorded per story, but none is a contract-boundary review against Epic 1. Finding 2 is the counter-evidence: the Contract Spine declared `/api/v1/folders` and `.../acl` at `d179d92` and the server implemented neither — precisely the drift this item was meant to catch | none — not in ledger |
| 4 | Ensure Epic 2 runtime tests map back to the existing contract, safety, and parity gates. | Murat | Partial | Story 2.8 added generated-client conformance and scaffold-contract coverage; but Finding 1 shows the runtime tests did not map to the production wiring, and Finding 2 shows spine-declared operations went unimplemented without a gate firing | none — not in ledger |
| 5 | Keep contract notes aligned with schema changes and deferred-owner decisions. | Paige | No evidence found | Not separable from routine story documentation in the available evidence | none — not in ledger |
| 6 | Resolve Story 2.4 status-artifact drift through the approved direct-fix path. | John | Yes | Commit `2d46a01` (2026-05-18) "Correct Story 2.4 readiness drift"; `sprint-status.yaml:79` `2-4-...: done` | none — not in ledger |

Two of six landed with clear evidence, two partially, two unverifiable. Items 3
and 4 are the ones whose absence Findings 1 and 2 then paid for.

## Action Items

Four items, all **proposed** — this retrospective applies no fixes and edits no
project spec. Items 1, 2 and 4 are process/spec changes; item 3 is remediation
scheduled into an already-planned story.

| # | Owner | Action | Kind | Priority |
|---|---|---|---|---|
| 1 | Murat / John | Add an epic-close reachability check to the definition of done: an epic may not close while a Contract Spine operation owned by one of its stories has no server route and no `FolderDomainProcessor` dispatch. Story-level negative scope is legitimate; what is missing is the epic-level sum. Evidence: Finding 2 — Epic 2 closed with `/api/v1/folders` and `.../acl` declared in the spine (`hexalith.folders.v1.yaml:36,286,355` at `d179d92`) and unimplemented, closed a month later by Story 8.1 (`2df3c41`). | Process | High |
| 2 | Amelia | Enforce the `feat(story-N.M): ...` commit-subject convention (commit-msg hook or CI check) so per-story attribution is machine-derivable. Consider whether predev-preflight bookkeeping needs a commit at all — 54 of Epic 2's 105 commits were preflight telemetry. Evidence: Finding 4. | Process | Medium |
| 3 | Amelia / Winston | Add to **Story 12.1**'s acceptance: when `IFolderRepository` becomes durable and can return `FolderAppendOutcome.AppendConflict`, reconcile `FolderCreateTenantGate` (`:125-126`) with the `ResolveAppendConflict` re-read used by `FolderAccessTenantGate` and `FolderArchiveTenantGate` (`FolderArchiveTenantGate.cs:142-153`), and update the pinning test `FolderCreationIdempotencyTests.cs:133-144` in the same commit. Evidence: Finding 5. Do **not** change this before 12.1 — the branch is unreachable today and the current behavior is deliberately tested. | Remediation (scheduled) | Medium |
| 4 | Winston | Confirm that Epic 11 Story 11.4 covers `FoldersDomainServiceEndpoints.cs` (6,560 lines, 37 routes, one static class) and that 11.5 covers the five-way `*TenantGate` skeleton duplication. If either is out of scope, add it. Evidence: Finding 6. | Spec reconciliation | Medium |

## Acceptance Verdict

**accepted-with-open-items** — criteria **declared**
(`epics.md:825-949`, Given/When/Then per story).

Evidence for the call:

- **All 10 stories `done`; `pending_stories` empty.** The rejection trigger does
  not apply.
- **Every declared story-level criterion is satisfied in the final state.**
  2.5, 2.7 and 2.8 shipped reachable surfaces in Epic 2 itself; 2.3 and 2.4 met
  their criteria at the domain layer they explicitly scoped themselves to, and
  their transport reached production in Story 8.1 (`2df3c41`); 2.1, 2.2, 2.6 and
  2.9 met theirs as written.
- **Behavior verified today, not assumed:** 17/17 non-mocked archive
  process-wiring integration tests and 724/724 Epic 2 domain tests green.
- **Named open items remain, all tracked:** the ADR-0001 in-memory repository
  and the `/project` 501 (Epic 12 Story 12.1, `backlog`), the create-gate
  append-conflict divergence (Action Item 3), and the god-file growth (Action
  Item 4).

Why not **accepted**: the durable-persistence and `/project` gaps are real,
production-blocking, and named as such by the architecture (`epics.md:251`).
Why not **rejected**: those gaps were declared, documented and owned from the
day they were made, every story met its stated criteria, and the epic-level
capability gap was closed by Story 8.1 — the final state meets the declared
criteria.

No human override was applied; this is the machine verdict on the evidence.

## Open Questions

1. **Should the epic-level outcome sentence be a checked artifact?** Finding 2
   turns on the gap between `epics.md:827`'s capability claim and the sum of the
   story ACs beneath it. Action Item 1 proposes a reachability check as the
   mechanism, but whether epic outcome statements should be independently
   testable — rather than inferred from stories — is a planning-process decision
   only Jerome/John can make.
2. **Do Epic 11 Stories 11.4/11.5 actually cover Finding 6?** Both are
   `backlog` and their scope was read from title and sprint-status alone.
   Action Item 4 exists to resolve this; the answer changes whether Finding 6
   needs new story work.
3. **Should Epic 1's unrecorded retro items be backfilled into
   `action_items`?** Six commitments left no machine-readable trace, which is
   why four of them could only be assessed as "partial" or "no evidence found".
   Backfilling them now is possible but arguably archaeology; leaving them
   records the gap honestly. Not actioned either way without a decision.
