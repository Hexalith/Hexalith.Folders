---
title: 'Align adapter parity tests with the readiness-only category'
type: 'bugfix'
created: '2026-12-03'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: ['{project-root}/docs/operations/canonical-error-catalog.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

The SDK vocabulary includes `endpoint_destination_prohibited` for the disabled v2 REST readiness candidate. The canonical error catalog documents it outside the 44 cross-surface oracle outcomes, but CLI, MCP, and joint parity tests still expect the earlier set.

Align the test inventories with the exact documented exception set and verify the existing adapter fallback for the REST-only category. Keep the 44 outcomes, published contracts, and adapter behavior unchanged.

</frozen-after-approval>

## Implementation Notes

- The CLI and MCP suites and their joint adapter suite now compare the exact four outside-oracle wire values. The oracle still has 44 outcomes, and the CLI/MCP projection tests cover the existing fallbacks without changing either adapter.
- The complete suite also exposed a missing confidential UI claim in the content process test identity and an omitted integration test file in the pending PD10 candidate inventory. Use the same UI claim as production admission in the positive fixture and regenerate the current inventory with the missing test file. Leave the historical receipts and disabled production exposure unchanged.

## Review Triage Log

- Medium, fixed. Compare wire tokens directly so renaming the REST-only enum's serialized value no longer passes on cardinality alone.
- Low, fixed. The CLI and MCP references now explain the documented exception. The pending PD10 candidate inventory is regenerated to bind the updated references and tests while leaving historical receipts unchanged.
- Medium, deferred as existing coverage work. The projection tests do not drive a full readiness HTTP response through the legacy adapters' generated SDK. Keep that wire test separate from the inventory correction and verify the untyped fallback independently.
