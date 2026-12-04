---
title: 'Complete the next seven eligible Folders deferred-work items'
type: 'chore'
created: '2026-12-04'
status: 'done'
route: 'dispatch'
review_loop_iteration: 0
context: []
baseline_commit: '1e764c8137253f869ad38072e3d5fde7e66a1c56'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Complete the next seven eligible items from the Folders deferred-work ledger. Take explicit severity first and ledger order within a priority, including numbered and legacy entries. Assign a dedicated implementation subagent to each item and make one Conventional Commit per completed item referencing its ID. Skip blocked, obsolete and already-completed entries with evidence. Count only items implemented and verified in this batch.

## Boundaries & Constraints

**Always:** Preserve the existing Builds checkout and gitlink. Keep unrelated work out of all commits. Update each completed ledger entry in its item commit. Record the skip reasons, build and test results, and remaining open count.

**Never:** Push, change submodule pointers, edit files owned by Hexalith.CiCd, or rewrite an approved contract or evidence artifact to make a task pass. Do not equate synthetic or opt-in coverage with a deployed result.

</frozen-after-approval>

## Code Map

- `_bmad-output/implementation-artifacts/deferred-work.md` is the active queue. Numbered entries use `DW-*`. Legacy identifiers use `L<line>` at the baseline commit. Reuse earlier skip evidence only where current source still supports it.
- `Hexalith.Folders.CI.slnx`, `Hexalith.Folders.slnx`, `README.md`, and `docs/operations/release-packages.md` define the build and verification lanes. Tests run individually.
- Higher-priority DW-329/330/319/343/344 were resolved before this batch. DW-317 and DW-357 need a governed contract revision and a cross-owner freshness policy, respectively. DW-1/2 rely on backlog projection work tracked by 6.12, 6.13 and 4.18.
- DW-20's archive path already forwards cancellation. In `src/Hexalith.Folders.Server/FolderDomainProcessor.cs`, check the remaining async dispatch and ACL/policy evidence calls that still pass `CancellationToken.None`. For affected paths in scope, preserve the tokenless interface and verify signed cancellation reaches the evidence step without an append, using `McpCliProcessAdmissionAndAuthorizationTests.cs`.
- `docs/contract/idempotency-and-parity-rules.md` has a generated OQ8 inventory and an older secondary table (L2420), checked by `tests/Hexalith.Folders.Testing.Tests/ContractRulesArtifactTests.cs`. Skip a rewrite that requires a new approval for the digest-bound document.
- L2519 concerns real remove/archive propagation. `tests/Hexalith.Folders.AppHost.Tests/FoldersTopologyCrossProcessTests.cs` currently supplies seeded event evidence. If a qualified isolated topology is available, extend the fixture to exercise a supported public mutation and assert the resulting index state. A seeded event is not a substitute.
- For L3289, `docs/contract/mcpcli-folders-operation-declarations.md` names the task-profile, task-equality, tenant-wide aggregate and trailing-double-hyphen obligations. Compare with `_bmad-output/planning-artifacts/epics.md` and the owning story acceptance criteria. Do not mark the item complete if its required EventStore issue is still missing.
- For L3646 and L3660, use the PD10 rehearsal and `verification-folders-k12-candidate/README.md` and `live-boundary-result.json`. Only the supported legacy and native HTTP paths have live receipt proof. A v2 rehearsal needs genuine isolated verification and cannot authorize shipping v2. Keep any raw receipt qualification separate from those results and the direct refusal.

## Tasks & Acceptance

- [x] `_bmad-output/implementation-artifacts/deferred-work.md` — scan in priority order, verify candidates and skips, and preserve each entry's evidence and ID. Continue until seven items qualify or the queue is exhausted. Baseline count is 172 status-open or unmarked records, of which two unmarked historical notes explicitly say they were resolved (170 substantively open).
- [x] For each eligible entry, apply its scoped action to the owning files from the ledger and add or update the closest test or reproducible evidence. Assign and verify each item before advancing so the commit order matches priority.
- [x] Update the completed item's ledger status and resolution in the same commit, and validate the exact commit message with the shared policy. Do not stage this draft as part of an item.
- [x] Build `Hexalith.Folders.slnx` using documented Debug/source inputs, run affected test projects individually, verify the final diff and commit range, and recount the ledger.

Given a candidate in scope with its prerequisites met, when its subagent implements and verifies it, then one validated commit references that item and includes its ledger closure.

Given a blocked, obsolete or already-completed entry, when evidence confirms its disposition, then record the reason, leave it out of the completion count and continue with the next entry.

Given a completed batch or an exhausted queue, when verification finishes, then report canonical commit hashes, precise build and test outcomes, and remaining open work. Count numbered and legacy records separately when reconciling the total.

## Implementation Notes

- The pre-change Aspire probe rejected the stale 5.7.0 README example because the checked-out FrontComposer source requires EventStore 5.8.0. With 5.8.0 the intended AppHost and its runtime resources reached healthy, and that exact AppHost was stopped before edits. No dependency pins changed.
- DW-20 landed in `1d9b6110bd71e8610bb392ef0611f84e3b757fb1`. The Debug/source solution restored and built with no errors and one existing Tenants Aspire obsolete-API warning. The final focused verification passed 7 Server, 58 archive integration, 111 Core and 21 conformance cases. Shared Commitlint passed for the exact commit message.
- L2519 remains open. The governed FR58 lane still requires 12.5 and 11.15. Current Workers acknowledge a retryable remove/archive egress failure as processed and no reconciler recovers that work. A healthy smoke topology and an accepted public mutation do not prove pruning.
- L3167 remains open. The maintained fixture exercises authenticated synthetic range reads and the current namespace tests prove the per-entry authority fence. Neither establishes the actual distribution of eligible workspace bindings or representative hosted latency. No synthetic timing result was substituted.
- Skipped DW-329 and DW-344 because the delivered after-unit action now runs Server.Tests. DW-330's earlier whitespace blocker, DW-319's no-live-mapper assertion, and DW-343's replay-fixture failures were resolved in the prior batch and no longer describe actionable work. DW-317 and DW-357 remain blocked by governed REST mapping and cross-owner freshness policy, respectively.
- Skipped DW-1–4 and DW-290 because the named projection and governed live prerequisites remain open. Other early numbered records are conditional guardrails, user/owner decisions, already-resolved observations or contract-spine work. DW-173's inventory maintenance concern is addressed by DW-103's separate fixture. DW-256 has an explicit keep-open decision.
- Skipped L2420 and L2424. The current generated OQ8 inventory already includes all three cited mutations and the generator enforces matrix metadata. Reworking the older secondary table or substituting the historical previous spine requires a change to protected inputs.
- Skipped L3289 pending the required EventStore issue and owner coordination on the trailing-double-hyphen behavior. Skipped L3646 because historical candidate dispatch is excluded by the current bearer relay and the authorized v2 path has not been requalified. L3656 is conditional on a named legacy binary/approved issuer being required for rollout. L3687 waits on the outstanding Story 13.1 review chunks. No frozen qualification packet was promoted.
- L3660 at baseline `1e764c81` landed in `635b5d720d4ecfd496382b03fb1dcb5b52077b6d`. The Contracts test build passed without warnings or errors, 34 consumer-doc cases passed, seven retained evidence checksums matched, and three local evidence links and their claim boundaries matched the fixture. Shared Commitlint passed for the exact commit message. No new live acceptance was claimed.
- The run completed two items. The active ledger now has 170 status-open or unmarked records, including two unmarked historical records explicitly described as resolved (168 excluding those two notes). The two-commit range passes `git diff --check`, contains no gitlink or CI ownership change, and reproduces the pending conformance inventory byte-for-byte. The extra full-project verification is separate from the passing focused checks above.
- After independent review, DW-20 detaches before the first recovery-capable SDK listing and checks cancellation before a retained release replay. Additional tests cover all eleven signed dispatch cases, late preparation append checks, and native completion across the cancellation boundary. Focused patch verification passed 15 Server and 14 Core cases with clean builds. The correction is folded into DW-20 as `1c039e9f6f704811cb895882ad3ed23988966b2e`. The docs commit is replayed unchanged as `636cb9722fcbe5f1266b5d90e08161bd6d11fdb5` to keep exactly one local commit per item. Their exact messages were revalidated.
- Final verification at `636cb9722fcbe5f1266b5d90e08161bd6d11fdb5` restored and built `Hexalith.Folders.slnx` in Debug/source mode with one existing Tenants Aspire CS0618 warning and no errors. Individual full runs passed 904 Integration, 720 Contracts and 197 Testing cases, zero skipped or failed. Before the native review correction, full Core and Server runs passed 3,258 and 1,961 runnable cases respectively (2 and 11 explicit opt-ins not run). The altered Server and Core paths were rerun as the 15 and 14 focused cases above. The corrected scratch layout preserves repository fixture lookup, the standard Integration runtime path, and independent temporary directories for test fixtures.
- Final ledger counts: 61 numbered open plus 109 legacy status-open or unmarked, of which two state they were historically resolved. The baseline was 62 numbered plus 110 legacy with the same two historical notes. No deferred entries were added in review.

## Spec Change Log

## Review Triage Log

| Finding | Verdict and evidence |
| --- | --- |
| Blind 1 — cancellation on the first native listing | Medium, patch. The SDK listing calls pending-publication recovery and can perform a durable CAS before the original detachment point. |
| Blind 2 — retained release replay misses cancellation | Low, patch. The actor-owned source read has no token check, and that replay returns before the normal final check. The replay has no mutations. |
| Blind 3 — no native regression across the durable boundary | Medium, patch. The current native callback regression covers fresh acquire only, while completion can enter SDK recovery or sealing. |
| Blind 4 — commit test observes only the executor token | Medium, patch for pre-execution. The successful invocation stays noncancelable even if callback cancellation is lost on evidence. Do not redesign unchanged post-execution provider recovery. |
| Blind 5 — four other changed dispatches lack cancellation coverage | Medium, patch. Repository-backed creation, preparation, lock and release each pass the callback token independently. |
| Blind 6 — second ACL read is a fragile probe | Low, patch if an existing stable scope signal is available. Additional upstream checks could move the probe away from the processor-owned read. |
| Blind 7 — cancellation ADR only explains archive | Low, patch. A brief current-behavior note should explain the widened evidence path and the still-independent finalization before readers infer the HTTP caller controls an already-started operation. |
| Blind 8 — queue exhaustion audit trail | Low, reject as spec-only. Skip explanations belong in the batch report and should distinguish verified examples from grouped old dispositions. |
| Blind 9 — split ledger counts missing | Low, reject as spec-only. The baseline and revised numbered/legacy split is computed during final reporting rather than represented as a product defect. |
| Blind 10 — full-project outcome not yet listed | Low, reject as spec-only. Focused requirements passed when the checkboxes were updated. The additional full run is separate and is not reported as passing before it completes. |
| Edge 1 — SDK listing can write before detachment | Medium, patch. `DaprAuthoritativeContentStore.ListAsync` calls `RecoverPendingAsync`, which reaches conditional ledger writes before returning. |
| Verification 1 — five independently changed signed dispatch paths | Medium, patch. Uncanceled success and the existing Git execution-token check do not verify the callback token on these five evidence paths. |
| Verification 2 — no native late-cancellation control | Medium, patch. Existing completion/release tests run uncanceled, and the queued renewal case never enters the owner handler. |
| Verification 3 — late preparation outcome append | Medium, patch. The ready and unknown outcomes have separate append points and the uncanceled wire and aggregate tests cannot detect a lost preflight token. |

## Verification

- Run the documented Debug/source restore and build and the narrowest applicable checks first. Run affected test projects individually. Use `run-with-temp` for disposable jobs and keep requested evidence outside scratch space.
- `git diff --check` and exact-message shared Commitlint validation must pass for each item. Verify that every item commit excludes all gitlinks and CI/CD-owned paths.
