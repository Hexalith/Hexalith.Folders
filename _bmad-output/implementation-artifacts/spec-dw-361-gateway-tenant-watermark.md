---
title: 'Publish an opaque Gateway tenant-access watermark'
type: 'bugfix'
created: '2026-11-30'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Complete DW-361. Given an authorized provider binding whose tenant-access projection reports a native `tenant:sequence` watermark, when the signed Gateway serves `GetProviderBinding`, then the response freshness contains a stable opaque identifier derived from the tenant and sequence. EventStore receives the exact native projection version for proof matching.

</frozen-after-approval>

## Implementation Notes

The tenant access projection writes the native watermark from the tenant and event sequence. `GetProviderBindingQueryHandler` sources freshness from its tenant authorization result. `GatewayQueryExecutionSupport` separates the public freshness watermark from native metadata and has an established length-prefixed hash for short operational positions. The signed query fixture seeds the tenant projection and provider binding through the normal stores.

The signed regression exposed a missing producer version. The provider-binding read reuses the verified Gateway authorization, and the reuse result supplies no watermark. Its adapter now draws on the tenant-access evidence already verified for that request. The shared projector hashes the canonical tenant and sequence with a tenant-access domain marker, so sibling bindings see the same public token. The native version reaches EventStore proof metadata. The signed test advances the sequence through the production event handler.

The focused Release package-mode Server build passed with zero warnings and errors. Ten focused Gateway watermark and redaction cases passed after review changes.

## Review Triage Log

- Medium, fixed. Retained versions outside the applicable grammar are omitted from the optional provider freshness watermark and its proof field. Signed queries cover zero, leading zeroes, foreign tenant prefixes and unrecognized legacy values.
- Medium, fixed. The projector accepts a canonical native version for its exact verified tenant, including `authorization:1`. Redaction continues to suppress the same string when the verified tenant does not match.
- Low, evaluated. The tenant event fold is the production source of the canonical `tenant:sequence` form. The provider adapter admits evidence for its own tenant, and the shared projector checks the tenant scope before hashing so other query handlers can use the same tenant-access evidence. A focused case covers tenant separation at equal sequence.
- Low, fixed. The sequence-advance regression now uses `FolderTenantAccessHandler`, then checks both the token change and exact callback version.

## Batch selection

Severity, then ledger order, selected DW-360 as the first eligible item. DW-361 is the remaining eligible item under Folders Gateway queries. The group contained two eligible items. Line numbers below identify legacy entries in the ledger at `274d2f30b712436e99042b36596fed1286768f52`.

| Entry | Disposition |
| --- | --- |
| DW-329, DW-344 | Already resolved. The shared CI unit lane includes the Server test project. |
| DW-330 | Already resolved. `5245ed9f` corrected the named whitespace defect. |
| DW-317 | The REST archive parity fix requires a governed error-contract revision and generated-consumer updates. |
| DW-319 | Already resolved. Production processing and REST both use the canonical mapper. |
| DW-343 | Already resolved. The current GitHub replay fixtures pass. |
| DW-357 | EventStore and Folders need a shared decision about how future observations affect `MaxStaleness`. |
| DW-358, DW-359 | Closed by `a6efbfbe`. |
| L2905 | The signed bound owner read requires production enrollment. |
| L3006, L3358, L3362, L3366 | `InvalidPage` translation, paging validation, original idempotency headers and retryable responses depend on shared EventStore ingress. |
| L3343 | Live file queries require the C4 content read-back and verified-caller policy decision. |
| L3346 | The residual query registrations depend on durable read models, including workspace transition evidence. |
| L3350 | Platform owns its Gateway catalog enrollment and qualification. |
| L3354 | The generic provider binding actor derivation belongs to McpCli. |
| L3372 | Duplicate of the EventStore ingress idempotency-header entry at L3362. |
| L3386 | The v2 branch-ref representation needs a compatibility decision covering both retained Git refs and writes that use the new identifiers. |
