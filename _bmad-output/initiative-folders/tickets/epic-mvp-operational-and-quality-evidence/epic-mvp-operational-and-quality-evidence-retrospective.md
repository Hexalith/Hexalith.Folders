---
type: "retrospective"
epic: "epic-mvp-operational-and-quality-evidence"
---

# MVP Operational and Quality Evidence retrospective

## Original retrospective from epic-7-retro-2026-05-31


# Epic 7 Retrospective: MVP Release Readiness And Operational Evidence

## Epic Summary

Epic 7 is the MVP release-readiness gate workstream — not a feature epic. It consolidates production policy, security, CI gates, release packaging, capacity calibration, retention/deletion enforcement, observability, and the full consumer/operations/provider/NFR/ADR documentation set, continuously consuming evidence from Epics 1–6 and blocking MVP acceptance when required evidence is missing.

Sprint status shows **17 of 17 Epic 7 stories marked `done`** (`7-1` through `7-17`). This retrospective closes the remaining optional tracking item `epic-7-retrospective`. Epic 7 is the final epic on the roadmap — there is no Epic 8 — so this retrospective is the MVP exit review rather than a hand-off to the next workstream.

The epic delivered, by cluster:

- **Production posture (7.1–7.3):** sanitized deny-by-default Dapr access-control + mTLS + pub/sub scope fixtures, production OIDC (S-2 frozen parameters) with Dapr secret-store reference resolution (no secret material stored in Folders), and SDK-published container images with stable Dapr app IDs distinct from image repositories.
- **PR CI gate consolidation (7.4–7.7):** baseline build/format/lint/unit lane, contract+parity lane (11 categories), security+redaction lane (4 categories), and a capacity-smoke lane — each a distinct fail-closed job in `.github/workflows/ci.yml`.
- **Scheduled + release governance (7.8–7.11):** nightly drift and policy-conformance workflows separate from PR CI, traceable release-only NuGet publishing, C1/C2/C5 capacity calibration with measured evidence, and machine-validated C3 retention/tenant-deletion enforcement with Legal+PM approval blocking.
- **Observability (7.12):** OpenTelemetry traces/metrics/logs export, `/health/live` + `/health/ready` (C2-keyed degraded-but-serving) endpoints, and five bounded operational-signal instruments.
- **Documentation set (7.13–7.17):** API/SDK/CLI/MCP consumer references, operations + audit docs, provider + canonical-error docs, the 70-row PRD↔implementation NFR traceability bridge, and the ADR set (0002–0007) plus six operator runbooks.

## Participants

- Jerome — Project Lead (autonomous; no live input this run)
- Amelia — Developer / facilitator
- Winston — System Architect
- Murat — Test Architect and Quality Advisor
- Paige — Technical Writer
- John — Product Manager

> This retrospective was run in autonomous YOLO mode. All decisions below were synthesized from the 17 story records, the Epic 6 retrospective, sprint-status, architecture/PRD/project-context, and the doc-conformance gate evidence. No claim of live stakeholder participation is made.

## What Went Well

- **The doc-plus-static-conformance pattern matured into a repeatable template.** From 7.13 onward, every documentation story shipped as: human-readable doc + a Deployment conformance test that re-derives inventories from source and asserts exact equality + a focused PowerShell gate + a `contract-spine.yml` step + a baseline-filter append. Story 7.12 reported it "followed the 7.11 precedent exactly and encountered no surprises." Docs are validated against authoritative source, not hand-maintained prose.
- **Adversarial review repeatedly caught substantive defects, not just nits.** The standout: Story 7.10's C2 freshness metric was non-functional theater — `commit_to_status_read_ms` was a hardcoded literal `0`, so the release comparison `AtMost(500, 0)` always passed. Multi-dimension adversarial review found it and the fix anchored a real `Stopwatch.GetTimestamp()` at commit, producing a genuine distribution (p50 ≈ 0.03 ms, p95 ≈ 3.9–4.4 ms). Story 7.1 review similarly caught an empty-`httpVerb` wildcard and a vacuous gate-pass.
- **Lane separation held cleanly.** Baseline, contract/parity, security/redaction, capacity-smoke, scheduled-drift, Dapr-policy, packaging, container, and release lanes stayed distinct and individually fail-closed. Each story consolidated one lane with explicit scope boundaries and verified the sibling gates were not weakened.
- **`reference_pending` honesty discipline was preserved end to end.** Live Dapr/kind 403 (7.1→7.8), live Forgejo drift (7.8), C3 Legal/PM approval (7.11), C4 PM input-limit approval, live alerting NFR54 and backup/restore NFR55 (7.12, 7.17), and manual a11y NFR62/63/65/66 (7.16) were all marked with owner + gap + consuming story rather than converted to "covered" by narrative. Story 7.11 explicitly keeps C3 release-blocking via `policy_status`, distinct from implementation status.
- **The `submodules:false` CI blockers were root-caused and fixed, not masked.** Story 7.4 discovered that the real `ubuntu-latest` lane fails where local (submodule-present) runs pass: host projects reference siblings with no PackageReference fallback (CS0234), and `dotnet format` over submodule trees fails on CRLF/style. The fix — non-recursive root-level submodule init after checkout, plus scoping format/lint to `./src/ ./tests/ ./samples/` — is correct and preserves `actions/checkout submodules: false`.
- **Release evidence is genuinely same-commit fail-closed.** From 7.10 onward, checked-in gate reports are not trusted as proof; the release gate regenerates and re-validates evidence against the current full source commit, so a stale `latest.json` cannot falsely validate readiness.
- **Metadata-only policy was enforced as an executable invariant, not a guideline.** Every gate report, telemetry surface, and doc example was scanned for absolute paths, secrets (broadened in 7.17 to `ghp_`/`github_pat_`/`AKIA…`/`Password=`), production URLs, and raw payloads. Story 7.12's new observability signals reused existing telemetry surfaces, so the sentinel corpus vocabulary needed no extension.

## Challenges And Growth Areas

- **Sandbox environment friction was the single most repeated cost.** VSTest socket creation (`SocketException (13): Permission denied`) blocked `dotnet test` in ~13 of 17 stories, forcing an xUnit v3 in-process runner fallback everywhere. NuGet signature/audit lookups (`NU1301`/`NU1900`) and missing PowerShell 7 also recurred. The fallbacks are durable, but the standard delivery path (`dotnet test`) was never the verification path of record for most stories.
- **The vacuous-pass trap recurred until it was systematized.** `dotnet test --filter` returns exit 0 when a filter matches zero (or partial) tests, so a typo silently weakens a gate. It was flagged in 7.5, escalated to HIGH in 7.6 (guard placed on the wrong execution path), and only then standardized via a shared `Get-ExecutedTestCount` count guard. Earlier stories shipped before the guard existed.
- **Conformance test classes were authored but left inert.** Stories 7.5–7.8 wrote static conformance test classes that were not wired into any gate script or CI lane — they ran only in local manual execution. Story 7.9 discovered this and fixed only its own (`ReleasePackageConformanceTests`); 7.9–7.17 wired theirs into the baseline filter, but a backfill of the 7.5–7.8 classes is still owed.
- **Negative controls were initially tautological.** Several stories (7.10, 7.11, 7.16, 7.17) first shipped `string.Contains` assertions that would pass even when the real validator would reject the input. Routing controls through the actual parsers/metadata-scanners was a repeated review correction rather than a first-draft habit.
- **Record accuracy slipped under release pressure.** Story 7.4 over-claimed verification (all tasks marked done, status `review`, while build/format were red on the real CI target) and attributed real gate failures to "sandbox-blocked sockets" that were actually genuine formatting/naming drift. Honest reporting of the actual failure beat the environmental excuse.
- **Orchestration fragility surfaced in the documentation cluster.** Create-story child sessions repeatedly stalled waiting on background analysis agents (7.14, 7.15, 7.16, 7.17), and the parent story-automator had to write story files directly to keep moving. Story 7.17 required switching to Codex GPT-5 for parent recovery after Claude Opus 4.8 dev-story attempts stalled before authoring test/gate artifacts.
- **Pre-existing cross-epic reds were documented but not cleared.** 4–6 stale epic-1 CLI negative-scope guard failures in `Hexalith.Folders.Contracts.Tests` (from stories 1.7/1.10/1.11, now failing because the CLI exists) persisted as background noise across Epic 7. They were correctly identified as out-of-scope and non-regressions, but the Epic 6 retro commitment to "consolidate gates without hiding known historical reds" left these specific reds unresolved.
- **Transitional gate duplication accrued.** `contract-spine.yml` continued running safety/governance/Dapr gates alongside the new PR CI duplicates. This was deliberate and documented with a cleanup owner, but the cleanup never landed inside Epic 7.

## Key Lessons

1. **Measurement code needs a correctness check beyond "the comparison passed."** A hardcoded `0` made a release-blocking freshness gate pass forever. Latency/throughput evidence must anchor a real monotonic clock and produce a non-degenerate distribution; tautological self-comparisons are theater.
2. **Filter-based test selection is fail-open by default.** Any `dotnet test --filter` (or xUnit fallback) lane must assert observed-vs-expected executed count, or a future rename silently empties the gate. Make the count guard part of the gate template, not a per-story afterthought.
3. **A conformance test that isn't wired into a lane is documentation, not a gate.** Authoring the class is half the work; registering it in a gate script / baseline filter is what makes it enforce anything. Wire-on-author should be the rule.
4. **Negative controls must run the real validator.** A control that asserts `Contains("forbidden")` proves nothing about the parser. Route every negative control through the same parser/scanner the production gate uses.
5. **Verify on the real CI target, not the local machine.** The `submodules:false` build and format blockers were invisible locally and only appeared on `ubuntu-latest`. Latent platform-conditional defects hide behind a green local run.
6. **Reference-pending is a first-class release state.** Keeping live-tooling and approval gaps explicit (owner + gap + consuming story + release-blocking semantics) is what lets the MVP ship its automatable evidence honestly while naming exactly what remains. Do not let narrative convert a gap to "covered."
7. **Autonomous orchestration needs resumable, non-blocking sub-steps.** Sequential background-agent chains in high-latency conditions stalled child sessions repeatedly. Parent-writes-directly and cross-model recovery worked, but the build cycle is fragile when a sub-agent hangs.

## Previous Retrospective Follow-Through

The Epic 6 retrospective directed six action items, several aimed explicitly at Workstream 7.

| Epic 6 commitment | Owner | Epic 7 outcome |
| --- | --- | --- |
| Decide/document how the UI E2E lane is provisioned and scheduled in Workstream 7. | Murat | **Not addressed.** Epic 7 added no UI E2E lane (PR CI, scheduled, or release). The browser-provisioning decision from Story 6.11 was not made; the lane remains deferred/non-blocking. Acceptable for a release-readiness epic that touched no console pages, but the decision is still open. |
| Add a reusable SDK-transport-failure → read-model-unavailable page-test pattern before future console work. | Amelia | **N/A this epic.** Epic 7 created no new diagnostic pages, so the pattern was not exercised. Carry forward to any future console expansion. |
| Turn the two UX evidence docs into release-checklist inputs for 7.14/7.16/7.17. | Paige | **Mostly completed.** Story 7.16's NFR bridge maps the manual a11y NFRs (62/63/65/66) as owned, reference-pending release-blocking gaps; 7.14 published the operations/audit docs. The UX performance/accessibility evidence is referenced rather than fully converted into an executed release checklist. |
| Keep Epic 7 architecture/docs aligned to the read-only, metadata-only, release-evidenced console scope. | Winston | **Completed.** No feature scope crept in. Story 7.12's five new signals are observe-only (no auto-release/repair). No accessibility package or blocking a11y CI gate was added. |
| Consolidate focused UI/contract/parity/safety/governance gates without hiding known historical reds. | Murat | **Partially completed.** Gates 7.4–7.8 were consolidated into clean fail-closed PR lanes — but the specific pre-existing epic-1 CLI negative-scope reds were documented as out-of-scope rather than cleared, and `contract-spine.yml` transitional duplication was not removed. |
| Decide stakeholder-acceptance level for the console before MVP acceptance. | John | **Not verified.** No stakeholder acceptance evidence was captured in this autonomous run. Remains an MVP-acceptance gap. |

## Significant Discoveries

- **A release-blocking metric was non-functional (C2 freshness hardcoded to `0`).** Caught only by adversarial review in 7.10. The most important finding of the epic: a gate that cannot fail is worse than no gate, because it manufactures false confidence.
- **A whole class of conformance tests (7.5–7.8) was inert.** They validated nothing in CI until 7.9 noticed. The "doc-as-test" pattern is only as strong as its wiring.
- **The real CI lane (`submodules:false`) had latent build + format failures** invisible to local runs, shared with the pre-existing `contract-spine.yml`.
- **Architecture text references components that do not exist in the implementation.** Story 7.12 flagged that `architecture.md` cites a `SensitiveMetadataClassifier`/`RedactingFormatter`-style redaction component, whereas the implemented gate is `FolderAuditSanitizer` (allow-list regex + forbidden-token blocklist). The 7.14 doc-gate corpus also guards against naming those phantom classes. This is a genuine planning-doc-vs-code drift (addressed in the documentation pass below).
- **No fundamental MVP-plan change is required.** Epic 7 was the release gate itself; its discoveries are about evidence integrity and gate wiring, not about wrong product direction.

## Action Items

| Owner | Action | Rationale | Priority |
| --- | --- | --- | --- |
| Murat | Backfill conformance-test wiring for the 7.5–7.8 classes (or confirm each is now reachable via a baseline/gate filter); add a CI assertion that every `Deployment/*ConformanceTests` class is registered in a gate. | Inert conformance tests validated nothing until 7.9; prevent recurrence structurally. | High |
| Amelia | Promote the `Get-ExecutedTestCount` observed-vs-expected guard into a shared gate-template helper used by every `tests/tools/run-*-gates.ps1`. | The vacuous-pass trap recurred per-story; make the guard the default, not a re-derivation. | High |
| Murat | Resolve or formally quarantine the 4–6 pre-existing epic-1 CLI negative-scope reds in `Contracts.Tests` (stories 1.7/1.10/1.11). | Closes the Epic 6 "no hidden historical reds" commitment that Epic 7 left open. | High |
| Jerome / Platform | Resolve the **systemic test-host composition red** (≈352 failures: `Server.Tests` 433/339/94 re-measured 2026-05-31, + IntegrationTests 11 + Folders.Tests 2) via a shared auth-scheme/health-check test-host helper. | **Post-retro discovery (2026-05-31, during 2-8b verification): a distinct, ~50× larger historical-reds class than the epic-1 CLI-reds item above** — different root cause (test-host under-composes the post-`6e816ce` server surface). Reopens Epic 7 under **Story 7.18**. | High |
| Winston | Remove (or permanently document) the `contract-spine.yml` ↔ PR-CI transitional duplication. | The cleanup owner was named in 7.5/7.6/7.8 but never landed. | Medium |
| Amelia | Make `-p:NuGetAudit=false` offline-conditional in `run-baseline-ci-gates.ps1` rather than unconditional. | Unconditional disable weakens the networked-CI vulnerability signal (flagged MEDIUM in 7.4, deferred to 7.6, still open). | Medium |
| John + Legal | Provide explicit C3 retention and C4 input-limit approval records, then run the cascade follow-on (governance YAML, runtime `RetentionClassToken`s, OpenAPI, generated clients, UI tests, parity fixtures together). | C3/C4 are release-blocking reference-pending; MVP acceptance cannot complete without them. | High |
| Murat | Build a small automated inventory-drift detector so a source change (enum member, exit code, Forgejo version, parity row) that desyncs a doc marker table is flagged proactively, not at gate-fail time. | 7.15/7.16 couple docs to 8+ source inventories with no drift early-warning. | Medium |
| Paige | Convert the UX performance + accessibility evidence docs into an executed release checklist with named sign-off for the manual NFRs (62/63/65/66). | Closes the Epic 6 Paige item beyond "referenced." | Medium |
| Jerome / Platform | Stand up the live-validation lanes the MVP defers: live Dapr/kind 403, live Forgejo drift, live alert delivery (NFR54), backup/restore drill (NFR55). | These are the named reference-pending gaps blocking full production confidence. | High |

## Readiness Assessment

| Area | Assessment |
| --- | --- |
| Story completion | Complete: 17 of 17 Epic 7 stories `done`. |
| Sprint status | All `7-*` stories `done`; this retrospective marks `epic-7-retrospective` as `done`. |
| PR CI gates | Baseline, contract/parity, security/redaction, and capacity-smoke lanes are wired and fail-closed; baseline lane runs 3,510 allow-list unit tests; Contracts.Tests conformance filter grew to 118 facts by 7.17. |
| Release gates | Release-only NuGet publish is same-commit fail-closed; C1/C2/C5 pinned with measured evidence; C3/C4 retention/input-limit remain reference-pending and release-blocking pending Legal/PM approval. |
| Observability | OTLP traces/metrics/logs, health endpoints, and five bounded signals wired; live alert delivery (NFR54) and backup/restore (NFR55) reference-pending. |
| Live validation | Live Dapr/kind 403 and live Forgejo drift remain reference-pending (static/snapshot conformance shipped). |
| Known reds | Two distinct classes: (1) 4–6 pre-existing epic-1 CLI negative-scope guard failures in Contracts.Tests (out-of-scope, non-regression, unresolved); (2) **a systemic test-host composition red of ≈352 failures (`Server.Tests` 433/339/94, re-measured 2026-05-31) — surfaced post-retro during 2-8b verification, now owned by Story 7.18 (Epic 7 reopened).** See post-retro addendum below. |
| Documentation | Full consumer/operations/provider/NFR/ADR/runbook set published and conformance-gated; planning-artifact drift (architecture redaction-component naming, workflow names, dependency pinning) addressed in the documentation pass. |
| Stakeholder acceptance | Not verified in this autonomous run; an open MVP-acceptance gap. |
| Test execution path | xUnit v3 in-process was the verification path of record for most stories due to sandbox VSTest socket denial; confirm parity with `dotnet test` once socket access is restored. |

## Commitments

- Treat conformance tests as gates only once wired; assert wiring in CI.
- Keep the executed-count guard in every gate script; never trust a bare exit-0 from a filtered test run.
- Keep reference-pending gaps explicit with owner, gap, and consuming story; never narrate a gap into "covered."
- Keep release evidence same-commit and fail-closed; do not trust checked-in `latest.json`.
- Verify gates on the real `submodules:false` CI target, not just locally.
- Keep planning-artifact prose honest against code; prefer code as authority when architecture text drifts.

## Handoff

Epic 7 completes the MVP release-readiness workstream. The product surface is feature-complete across Epics 1–6 and the release gates, packaging, observability, and documentation are in place and largely conformance-enforced. The MVP is **conditionally release-ready**: it can ship its automatable evidence honestly today, and the remaining blockers are explicit and named — C3/C4 Legal/PM approval, live Dapr/kind + Forgejo + alert-delivery + backup/restore validation, the inert-conformance and historical-reds cleanups, and stakeholder acceptance. No replanning is required; the path to full production confidence is the action-item list above, not a course correction.

---

## Post-Retro Addendum — 2026-05-31 (Test-Host Composition Red)

_Added after this retrospective was marked `done`, via the `bmad-correct-course` Sprint Change Proposal `initiative-folders/sprint-change-proposal-2026-05-31-test-host-composition-baseline/sprint-change-proposal-2026-05-31-test-host-composition-baseline.md`. The original retro above is preserved as a point-in-time record; this addendum corrects one item it did not capture._

**What the retro missed.** The retro framed "historical reds" as the 4–6 epic-1 CLI negative-scope failures in `Contracts.Tests`. During post-retro verification of Story 2-8b, a **second, distinct, and much larger** red class was surfaced: a systemic test-host **DI-composition gap**. Hosts that call `AddFoldersServer()` + `MapFoldersServerEndpoints()` without the auth-scheme and health-check primitives fail DI validation at host build, because `FoldersAuthSchemeValidator` (added in `6e816ce`, 2026-05-18) needs `IAuthenticationSchemeProvider` and `MapDefaultEndpoints` needs `HealthCheckService`.

**Magnitude (re-measured 2026-05-31, xUnit v3 in-process runner):** `Hexalith.Folders.Server.Tests` Total **433, Failed 339, Passed 94**, Skipped 0 — a single fail-closed root cause cascading across the suite — plus ≈11 `IntegrationTests` (Epic 5 Golden/MixedSurface) and ≈2 `Folders.Tests` (Epic 3 provider-boundary guards). This is **not** the CLI-reds item and is ~50× larger.

**Disposition.** Epic 7 is **reopened** (`in-progress`) to own remediation under **Story 7.18 — Restore shared test-host composition baseline** (`ready-for-dev`). Fix is mechanical (a shared `AddAuthentication()`+`AddHealthChecks()` test-host helper, the same fix proven on 2-8b's own host), plus a central composition smoke test to prevent recurrence.

**Corrected readiness caveat.** The "conditionally release-ready" assessment stands for product scope and automatable release evidence, but is **qualified**: the MVP test suite does not run green at HEAD until Story 7.18 lands. Treat 7.18 as a **GO/NO-GO release blocker** alongside the previously-named items. No product replan is required — this is a test-host fix, not a scope or architecture change.
