---
title: 'Evaluate provider collection child key compatibility'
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

Complete deferred item L3678 by evaluating the compatibility and security consequences of rejecting nonindexed configuration children for AllowedPorts and PrivateDestinations. Verify what the supported .NET binder and Folders validators actually do for named versus indexed children, including an invalid port or approval that still fails with bounded diagnostics. Document indexed lists as the supported authoring shape and explain why strict rejection would need migration or a separately approved tightening. Preserve production key acceptance and private-destination/port validation in this evaluation.

</frozen-after-approval>

## Implementation Notes

The Release Core test build completed without warnings or errors, and all eight focused compatibility tests passed. No runtime shape or value validation changed for this evaluation.

## Review Triage Log

Low, patched for range checking. The eight indexed/named cases distinguish malformed integer conversion, out-of-range values and invalid private addresses. Private approval checks verify effective bound values and structural rejection; existing policy tests exercise address matching independently.
