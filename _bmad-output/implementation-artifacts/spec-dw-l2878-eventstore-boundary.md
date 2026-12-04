---
title: 'Reconcile EventStore host and Folders extension boundaries'
type: 'chore'
created: '2026-12-04'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: []
baseline_commit: '7410bbc1f68ef13c7c5aa543de74e48d01efd2b5'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Complete deferred item L2878 by reconciling as-built architecture with the shipped dependency split from 05247925. Verify the local EventStore host no longer references the full Folders domain, identify the Contracts-only intent extension and the Platform-owned deployment composition, and correct the stale live deployment and adapter-placement claims without reinterpreting or re-signing historical approval evidence. Use existing dependency/conformance checks or add a targeted guard if the invariant is not covered. Preserve all gitlinks and CI/CD-owned content.

</frozen-after-approval>

## Implementation Notes

Verified 87 existing Release project-graph, package readiness, and deployment conformance cases. Historical approvals and the pending PD10 receipt are unchanged.

## Review Triage Log

Low, patched. Shared organization ACL adapter policies cover several commands, so the file tree no longer implies one class per command.
