---
title: 'Evaluate confidential refusal ordering in the isolated v2 rehearsal'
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

Complete deferred item L3639 as an evaluated disposition. Trace actual ordering in the opt-in v2 archive and file mutation rehearsal from authenticated identity through body/envelope validation and ACL/audit to confidential refusal. Record the narrow recommended future placement, its authorization and behavior tradeoffs, and what must be verified before an exposure decision. Support the observation with a targeted local runtime/fixture check if missing. Preserve the hash-bound seam, v2 disabled default, the qualified v1 path, and the historical live receipt. Do not claim v2 production qualification or approval.

</frozen-after-approval>

## Implementation Notes

Eight isolated component tests passed on the actual rehearsal and historical handler, including on the final supported v1/native denial implementation. No production behavior or live receipt changed.

## Review Triage Log

Low, clarified. Known/unknown body-read ordering is a source trace. The fixture establishes the request length variants and observes recorded ACL decisions and historical dispatch, but does not instrument server body reads.
