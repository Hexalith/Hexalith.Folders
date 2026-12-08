---
title: 'Story 12.7-A — Versioned confidential correlation token'
type: feature
ticket: 7
created: '2026-12-06'
status: done
baseline_revision: b9794da565659612141cad0e23fe615ebdeda128
route: oneshot
route_source: auto
risk: high
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 0
context:
  - _bmad-output/planning-artifacts/authority-relock/2026-09-17/A5-C9-PD8.md
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R7, R11, R13, R14, R15, R16

**Problem:** Story 12.7 needs one fixed-width, tenant-scoped correlation value that cannot be decoded into confidential metadata.

**Approach:** Slice A adds the pure v1 HMAC-SHA-256 tokenizer for a supplied tenant key and an immutable canonical token value. When input values are NFC-equivalent within the same tenant, field and key, the tokenizer shall return the same token. Changing tenant, field, key or the normalized value shall produce a different token in the verification vectors. The schema shall accept only the exact v1 encoding, and invalid inputs shall not be echoed by the tokenizer.

Do not implement key lookup or alias-safe rotation (B), pre-admission capability rules (C), EventStore or other durable consumer wiring and `withheld` rendering (D), or deployed evidence (E). Leave the parent ticket and its approvals unchanged.

</frozen-after-approval>

## Implementation Notes

Oneshot for two isolated production types and focused tests, with no change to the running application graph. Keep the token type in Contracts and the domain-specific tokenizer in EventStoreExtensions. Reuse .NET HMAC, strict UTF-8 and Unicode normalization, not the legacy provider evidence format. Frame the versioned classification tag, tenant ID, canonical field ID and NFC value as ordered, big-endian byte-length-prefixed UTF-8 fields. Tenant and field IDs are trusted, canonical and ordinal. Reject missing or non-256-bit key material and bound the transient input before normalization. Zero the transient UTF-8 copy on exit. The caller still owns its key buffer and original string. The token format has no key ID and does not specify how B selects a key or maintains immutable canonical identities across rotation.

The PD10 compile-input root includes all EventStoreExtensions sources even without route wiring. List both production inputs and regenerate only the pending candidate derivative. Historical artifacts and approvals remain unchanged.

The isolated pre-change AppHost started, reported the Folders resource up, and stopped. No slice A runtime integration was observed or claimed. The key and original string stay caller-owned. Span-based NFC uses caller-owned mutable scratch in the tokenizer, avoiding the shared runtime character pool used by `string.Normalize`. Both the normalized UTF-16 scratch and encoded UTF-8 scratch are cleared on exit. When NFC is unavailable, the tokenizer still supports ASCII but fails closed for non-ASCII confidential values. The slice D host must enable Unicode normalization before wiring non-ASCII inputs, and slice E must verify the deployed behavior.

## Plan Change Log

## Review Triage Log

- Patch: Invariant .NET globalization can silently omit NFC, giving equivalent Unicode values different identities. A known normalization probe and fail-closed behavior now prevent this, without changing the ASCII encoding.
- Patch: String-based normalization can leave confidential text in shared normalization scratch. Normalize into a bounded private character buffer and explicitly clear both character and UTF-8 buffers. Cover a long input whose NFC expands its length.
- The independent follow-up confirmed both patches and found no remaining slice A defects.

## Verification

- Restore and build `tests/Hexalith.Folders.EventStore.Tests/Hexalith.Folders.EventStore.Tests.csproj` in Debug source mode with `-p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0`. With `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=0`, run the resulting assembly with `-class Hexalith.Folders.EventStore.Tests.ConfidentialValueTokenizerTests`.
- With `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1`, run the same assembly with `-method Hexalith.Folders.EventStore.Tests.ConfidentialValueTokenizerTests.AsciiStillTokenizesAndUnicodeRequiresNormalizationSupport` to check a fixed ASCII vector and fail-closed Unicode in a separate process.
- Reproduce the refreshed candidate with `python3 scripts/generate-pd10-v2-conformance-set.py --repository-root .` and run the unchanged `Hexalith.Folders.Contracts.Tests.OpenApi.Pd10ConformanceSetTests` against the working-tree inputs.

**Slice 12.7-A verified:** Debug build passed with zero warnings and errors. The tokenizer class passed 18 cases, the separate invariant-globalization check passed, and PD10 passed all 21 cases after byte-for-byte regeneration of the pending candidate derivative. No test in these runs was skipped. Whitespace verification passed for all three new C# files.

**Parent Story 12.7 closed (2026-12-08):** Slices `12.7-A` through `12.7-E` are merged on `main` (`c596b50e`, PRs #25, #26, #29, #30), with local disposable Aspire/Dapr mTLS qualification evidence recorded in `_bmad-output/implementation-artifacts/evidence/story-12-7-e-confidential-safety-qualification-2026-12-08.json` and accepted/closed by Jerome per `docs/governance/approval-policy.md`. Historical approvals, `A5-C9-PD8.md`, and locked `hexalith.folders.v2.yaml` remain unchanged.
