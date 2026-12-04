---
title: 'Return safe Problem Details from confidential mutation intake'
type: 'bugfix'
created: '2026-12-04'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: []
baseline_commit: '7410bbc1f68ef13c7c5aa543de74e48d01efd2b5'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Complete deferred item L3660 by making the supported confidential v1 archive, v1 file mutation and native file mutation UI-only intake guards return their existing HTTP 403 with metadata-only canonical Problem Details. Use the existing factory, a bounded safe correlation with an opaque generated fallback, and generic resource-unavailable diagnostics. Do not parse body, upload, run downstream authorization or admit a command earlier than before. Verify response shape and absence of effects through the existing HTTP route matrix, keep successful controls and upstream SDK behavior, and leave the separate disabled v2 rehearsal, OpenAPI and historical approval evidence unchanged.

</frozen-after-approval>

## Implementation Notes

Release Server build passed with no warnings or errors. All 61 mutation matrix tests and all eight v2 refusal-order tests passed.

## Review Triage Log

Low, scoped. The mutation matrix covers the intake handlers and verifies no Gateway or storage effects. Production middleware is unchanged; the check does not claim that upstream authorization never runs or that the matrix instruments every stream read.
