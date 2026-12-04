# DW-317 proposed v2 archive response matrix

Status: for owner decision. Applies only to `POST /api/v2/folders/{folderId}/archive` for the confidential UI. No enabling a route, modifying the current v2 rehearsal refusal, or changing the v1 response is authorized by this proposal.

## Proposed contract

Add one archive business outcome, HTTP 422 `state_transition_invalid` with code `already_archived`. It tells an authorized UI caller that a new archive attempt cannot change the current state. It is not a successful idempotent replay, a conflicting key, or a concurrent write. Use the existing PD10 status for the public `state_transition_invalid` category. The internal `AlreadyArchived` mapping currently falls back to 403, which is not a protected v2 business response. No global domain mapper change is proposed.

The table gives the exact Problem Details fields. The only detail key is `visibility`. Denials and authority outages reuse the existing PD10 builders, including their titles and messages. The new business response uses type `about:blank`, title `Archive not applied`, and message `The folder is already archived.` It is allowed only after fresh, final archive authorization and verified, execution-bound outcome evidence. Correlation is opaque and checked. No task, tenant, key, stream, raw result, or provider metadata is exposed.

| Condition | HTTP | Category | Code | Retryable | Client action | Visibility |
| --- | ---: | --- | --- | --- | --- | --- |
| Missing or invalid authentication | 401 | `authentication_failure` | `authentication_required` | false | `check_credentials` | `redacted` |
| Authenticated non-UI, missing or hidden folder, wrong tenant, fresh negative folder/ACL/policy decision, or revoked/insufficient scope | 404 | `tenant_access_denied` | `resource_unavailable` | false | `no_action` | `redacted` |
| Stale, unavailable, malformed, conflicting or incomplete authority evidence | 503 | `read_model_unavailable` | `projection_unavailable` | true | `retry` | `redacted` |
| Trusted UI request validation failure with no protected facts | 400 | `validation_error` | `validation_error` | false | `revise_request` | `metadata_only` |
| Verified key conflict after current authorization | 409 | `idempotency_conflict` | `idempotency_conflict` | false | `revise_request` | `metadata_only` |
| Verified expired key after current authorization | 409 | `idempotency_key_expired` | `idempotency_key_expired` | false | `refresh_state_then_submit_with_new_key` | `metadata_only` |
| Verified `AlreadyArchived` for the exact authorized archive execution | 422 | `state_transition_invalid` | `already_archived` | false | `revise_request` | `metadata_only` |
| Verified domain rejection with unclassified outcome, or missing or mismatched outcome evidence without an independently proven denial | 503 | `read_model_unavailable` | `projection_unavailable` | true | `retry` | `redacted` |

The last row signals that safe decision evidence is unavailable. It makes no claim that archive executed or that the caller may start a fresh submission. The UI must not retry the mutation automatically, generate a fresh key, or infer state. Any deliberate retry follows existing authorization and idempotency rules. Explicit authentication and fresh denial checks take precedence over this fallback. The response is identical to the authority-unavailable envelope.

## Source mapping and exclusions

- `FolderNotFound`, final ACL denial, and proven negative policy or scope decisions all use the same safe 404. The processor's authorization result mapper merges ACL denial with safe not-found. Do not split those cases or use a bare `TenantMismatch` code to infer which layer failed.
- `PolicyEvidenceUnavailable`, `PolicyEvidenceStale`, `AclEvidenceUnavailable`, and final authorization projection failures use the authority-unavailable envelope when the verified source establishes unusable authority. `MalformedEvidence` can also mean an internal invariant failure. Do not convert it to caller validation or infer that a folder exists based on the code alone.
- Retain current 202 acceptance and authorized replay shape and all existing input/admission outcomes, including the specific validation codes, 413 input limit, 429 throttling, and `idempotency_admission_unavailable`. No new provider behavior is proposed.
- Do not add a generic archive `repository_conflict` for `AppendConflict`. The production `ActorFoldedFolderRepository` preflights the fold and does not return that repository test-seam result. Do not map the ledger's `StateTransitionInvalid` example as a reachable archive result. The archive aggregate currently emits the more specific `AlreadyArchived`.

## Checks before any implementation or exposure

The EventStore contract must meet the [handoff requirements](dw-317-eventstore-handoff.md). The signed and isolated v2 qualification path must prove the same trusted UI and final folder authority as the intended confidential flow, with no bypass of the current rehearsal refusal. If it cannot be qualified within these boundaries, keep DW-317 open.

After those prerequisites, verify new-key `AlreadyArchived` and same-key accepted replay through the real Gateway and generated SDK. Compare denial responses for missing, hidden, and revoked cases after normalizing per-request identifiers. Verify outage and unclassified cases give no information about state, and rejected and replayed calls add no `FolderArchived` events. Regenerate the operation-specific OpenAPI response, server runtime catalog, SDK/helpers, C13 oracle, and pending conformance manifest from source. Preserve existing wire behavior for v1 and every unrelated v2 operation. No release or activation is part of DW-317.
