---
title: 'Serve canonical status in the Gateway indexing-status query'
type: 'bugfix'
created: '2026-11-30'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Complete DW-360. Given an authorized retained indexing row with a typed status and a different status string, when the signed Gateway serves `GetFolderIndexingStatus`, then the response returns the contract vocabulary for the typed status and the independent safe reason. Reading preserves the retained row.

</frozen-after-approval>

## Implementation Notes

`FolderIndexingStatusQueryHandler` maps the retained rows consumed by the signed callback. Reuse the `SemanticIndexingBridgeStatus.ToStatusCode` mapping already used by the search handler. The existing signed query fixture persists rows using the SDK store and can assert the emitted status and reason.

The signed regression observed `legacy_indexing_status` on the unchanged handler. The shared query handler now derives the public status from the typed value for Gateway and v1 REST reads. Both contracts use that vocabulary. The stored status and reason fields still carry the original values.

The Release package-mode Server and Integration builds passed with zero warnings and errors. Both focused signed indexing regressions passed, along with all nine core indexing-status handler tests and nine existing REST integration tests.

## Review Triage Log

- Medium, fixed. A signed status query now verifies that typed reconciliation takes precedence over a retained `indexed` string.
- Medium, fixed. The signed regression compares the stored ETag before and after both reads to catch an unintended write.
- Low, verified through the existing v1 REST test class. The shared handler serves the existing status enum on both read paths. The retained mismatch regressions exercise the common mapping through the signed callback.
