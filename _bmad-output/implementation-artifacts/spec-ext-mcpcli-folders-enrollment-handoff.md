---
title: 'EXT-MCPCLI-FOLDERS-ENROLLMENT release handoff'
type: 'chore'
created: '2026-12-03'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: ['{project-root}/docs/operations/mcpcli-folders-upstream-handoff.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Verify the two go/no-go gates and current McpCli pins. Consolidate exact release observations and open operation evidence in the existing Folders handoff. Reconcile the enrollment manifest with the computed Operation Shape gate without removing Folders per-operation handler and wire-type checks. Close 5.13 and enrollment-level 5.14, and request approval of the exact inventory, vector and plan hashes, only when a release and Gateway qualify. Preserve the approved keyed ACL scenario, existing dispositions and separate retirement gate.

</frozen-after-approval>

## Implementation Notes

The runnable scope is documentation and repeatable read-only qualification probes. As long as connected discovery or source-free launch fails, report a blocker handoff, keep both stories and external acceptance open, and document the exact rows needing delivery or an owner-approved disposition. Keep any dependency update separate for review.

The current-pins fixture reproduced NU1109 before any fixture alignment. The disposable connected replay exited 3 because both heads displayed the two K12 rows. The published helper build exited 1 with CS1503 and no service started. The consolidated handoff links the probe record, exact standalone restore lock, and immutable inventory approval. Only the enrollment manifest node changed. Its acceptance, release, and delivery statuses remain pending.

The reproduction script regenerated the exact restore lock and repeated gate exits 1, 3 and 1. This closes the documentation task, not either producer story or the external enrollment node.

## Review Triage Log

- Medium, fixed. The previous recipe used the old McpCli revision and caller worktree. The new recipe archives the tested revisions and saves evidence outside the disposable workspace.
- Medium, fixed. The recipe now restores the minimal published Contracts consumer and regenerates the exact lock.
- Medium, fixed. The manifest and handoff now require separate plan-backed Command and Query vectors in addition to the Q29 postcondition.
- Medium, fixed. The handoff separates producer prerequisites, candidate input approval and final paired-release acceptance.
- Low, fixed. The enrollment manifest records the tested McpCli source and dated evidence link without changing the release or acceptance status.
- Low, fixed. The handoff cites the retained C13 hold, identifies the decision owner, and records the independent revocation and denial evidence requirement.
