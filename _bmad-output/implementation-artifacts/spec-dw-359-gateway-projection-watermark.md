---
title: 'Project contract-valid Gateway watermarks'
type: 'bugfix'
created: '2026-11-30'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Resolve the legacy Gateway ledger entry for retained operational projection sequences, identified as DW-359 for commit tracking. Given a current operational view with a positive native sequence too short for the v2 opaque identifier, when the signed Gateway serves it, then the public freshness object presents a deterministic contract-valid watermark. EventStore callback metadata continues to supply the native projection version for source proof.

</frozen-after-approval>

## Implementation Notes

The current v2 task compatibility seam establishes the precedents for hashing canonical positive sequences and keeping native proof intact. The Gateway response projector builds the public freshness object, then copies its watermark into the EventStore metadata. The source guard compares that metadata to native proof by exact equality. The correction is therefore at the wire projection boundary.

The public token binds the verified tenant, aggregate and sequence. Sibling queries using the same checkpoint agree on the public value, including nested freshness objects. The native callback version remains available after the response redaction check. Implementation commit `44d7fbaa3eb1bc46190e382dfa223ce27b9e74c7`.

The focused Release Server build passed with zero warnings or errors. Six focused cases passed, covering signed projection, scope and position, redaction, and exact encoded byte limits.

## Review Triage Log

- False against the current schema. Decimal values of 16 to 19 digits satisfy the opaque identifier grammar. The existing v2 task projection keeps values that already satisfy that grammar.
- Medium, deferred as DW-361. The tenant access producer uses a colon-delimited watermark, which needs its own public representation.
- Medium, fixed. The boundary test distinguishes a changed sequence and the same sequence in different tenant and folder scopes.
- Low, covered at the changed boundary. The signed callback asserts the exact native version used by EventStore's existing equality check. The shared Platform catalog's end-to-end qualification remains in the existing enrollment entry.

## Selection and dispositions

The batch uses the ledger at `5dc962d1c0c659ad9b9c42e8553e2eb9909f77a5`, by severity and then ledger order. DW-358 selects the Gateway query handler group. DW-359 is the legacy watermark entry starting at line 3495 on that revision.

| Entry | Disposition |
| --- | --- |
| DW-329, DW-344 | Already resolved. The shared CI workflow runs the Server test assembly. |
| DW-330 | Already resolved. The named whitespace defect was fixed in `5245ed9f`. |
| DW-319 | Already resolved. Production processing and REST use the canonical mapper. |
| DW-343 | Already resolved. The current GitHub provider fixtures pass their replay cases. |
| DW-317 | The archive REST parity follow-up needs the governed error-contract revision. |
| DW-357 | A shared EventStore freshness decision must define verification age for future observations. |
| L3014, L3452, L3455 | The bound owner read requires production enrollment. The live file and residual queries require a content read-back decision and durable read models. |
| L3459, L3463 | Platform catalog enrollment and McpCli reserved-actor routing are owned upstream. |
| L3115, L3467, L3471, L3475, L3481 | Page-error translation, paging input, read idempotency and retryable callback errors require shared EventStore ingress changes. The second idempotency report duplicates the first. |
| L3498 | Q02 needs a public mapping that represents retained Git refs and resolves them consistently when those references are supplied on writes. |

## Verification

- Restore and the full `Hexalith.Folders.CI.slnx` Release package build passed with zero build warnings or errors. The source, test, and sample whitespace check passed.
- All 15 .NET projects finished with zero failures or errors. They passed 9,394 cases in the project runs, including 1,706 Server cases through the Keycloak fixture and all 64 browser cases. Six AppHost component cases passed in their separate fixture runs, bringing the total to 9,400. The default and component runs left 12 documented live AppHost and Forgejo opt-ins unexecuted.
- The Python tooling suite passed 76 tests and 89 subtests. The Keycloak workload provider build passed 23 Maven tests.
- The separate isolated AppHost inspection reached startup and recorded the Memories child exiting with code 1. The isolated host was stopped.
- The group yielded two eligible items and a five-item shortfall. The two closures and two review follow-ups leave 207 items open.
