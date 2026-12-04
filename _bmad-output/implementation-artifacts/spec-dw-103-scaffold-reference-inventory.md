---
title: 'Externalize the scaffold project-reference inventory (DW-103)'
type: 'refactor'
created: '2026-12-04'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Move the exact expected scaffold project-reference inventory out of the C# test and into an independently maintained fixture. Keep the existing dependency-direction checks and private proof-reference condition. The fixture and test must still reject unexpected or missing projects and dependency edges.

</frozen-after-approval>

## Implementation Notes

- The XML policy preserves all prior graph expectations and covers 36 local projects and 107 direct declarations by path and item/group condition. The Debug/source/opt-in proof edge and build-only Tenants edge also have independent assertions.
- The Debug/source build passed without warnings or errors. All 36 scaffold cases and all 197 Testing.Tests cases passed.

## Review Triage Log

- Patched mixed-case item matching and added a negative case.
- Patched missing independent coverage for the Tenants build-only metadata.
- Restored the independent restriction on the private EventStore proof reference.
- Pruned output directories case-insensitively before walking them.
- Added real filesystem discovery coverage for an unexpected nested project.
- Documented the separate root and solution inventories that intentional project changes must maintain.
