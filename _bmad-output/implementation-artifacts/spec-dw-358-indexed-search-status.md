---
title: 'Serve the canonical indexing status in Gateway search'
type: 'bugfix'
created: '2026-11-30'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Complete DW-358 from the Folders Gateway query group. Given an in-scope indexed bridge record with a retained status string that differs from its typed status, when the signed Gateway search hydrates the result, then Q34 emits the contract status `indexed`. The underlying bridge reason remains available through its established status-query field.

</frozen-after-approval>

## Implementation Notes

The Q34 handler gates visibility on the typed bridge status. Before the fix, it copied a separately persisted status string into the response. The production bridge reader loads both fields from the stored record. The fix uses the existing status vocabulary mapper and signed callback fixture.

The signed regression reproduced the mismatch against the baseline. The final fixture writes distinct legacy status and reason strings through the SDK store, verifies the search response and the separate indexing-status reason, and checks the persisted entry after both reads. The focused Release Server build and the final regression passed. Implementation commit `91f75e6b08e093f8c072483263b0d10ef2ca96a6`.

## Review Triage Log

- Medium, fixed. Distinct fixture values make the reason assertion sensitive to field swaps.
- Medium, deferred as DW-360. The separate indexing-status query also reads the persisted display string and needs its own canonical status assertion.
