---
title: 'Recognize historical operational checkpoint integrity shapes (L3257)'
type: 'bugfix'
created: '2026-12-04'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Verify retained operational checkpoints written before additive FolderState fields changed the version 1 and 2 digest input. Accept only exact historical field sets, and only when omitted additions still have their default semantics. Preserve the current digest, checkpoint structure checks, and existing source-rebuild requirement for versions that cannot safely continue live writes.

</frozen-after-approval>

## Implementation Notes

- Schema 1 and 2 can verify the exact historical pre-identity, pre-content, and pre-native-lease digests. The current digest and schema 3 and 4 validation rules do not change. Checkpoints older than schema 4 still require the existing named complete-source rebuild before live delivery can proceed.
- The pending PD10 derivative includes the new test and frozen fixture. It also removes a dangling reference to the EventStore host handler deleted by `8edc0aaf`, which otherwise prevents deterministic generation. Published or approved evidence is unchanged.
- The Debug/source Core build passed without warnings or errors. All 10 legacy-checkpoint tests passed on the reviewed changes. Four historical positive cases reproduced the former failure against the pre-fix assembly.

## Review Triage Log

- Seeded the frozen JSON at the correct tenant/generation key and proved the SDK selected that exact checkpoint before delivery.
- Added a damaged-record control and verified that the required-rebuild result leaves the raw record, journal, and pending queue unchanged. The change does not claim that retained views with stale or damaged evidence become readable.
- Kept the existing complete-source rebuild behavior and regression in `OperationalStatusRoundFiveTests` rather than adding a new rebuild path.
- Added an independently hashed, nonhistorical partial-field omission control.
- Clarified which runbook statements apply to historical schema 3 and current schema 4.
