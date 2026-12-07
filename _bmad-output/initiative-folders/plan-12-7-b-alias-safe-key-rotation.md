---
title: 'Story 12.7-B — Alias-safe key rotation and correlation matching'
type: feature
ticket: 7
created: '2026-12-07'
status: built
baseline_revision: 89c42e7762a0d8cb98bcf51a2cd4b1a378bdab22
route: full
route_source: auto
risk: high
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 0
context:
  - _bmad-output/planning-artifacts/authority-relock/2026-09-17/A5-C9-PD8.md
  - _bmad-output/initiative-folders/tickets/epic-durable-repository-backed-round-trip/tickets/story-protect-confidential-operational-values-plan.md
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R7, R11, R13, R14, R15, R16

**Problem:** Slice 12.7-A introduced the pure v1 HMAC tokenizer and immutable `ConfidentialCorrelationToken`, which carries no key ID. Without tenant-scoped key rotation, overlap-window alias promotion, and governed retirement gating, rotating a tenant tokenization key would either split correlation identity or require rewriting historical events.

**Approach:** Implement isolated, tenant-scoped key-ring management, a strictly token-only transactional alias store seam, and an alias-safe correlation and governed retirement coordinator in `Hexalith.Folders.Contracts` and `Hexalith.Folders.EventStoreExtensions`. Authorized values presented during an overlap window compare under active and previous keys, transactionally attach an active-key lookup alias to the unchanged canonical token, block old-key retirement until active alias coverage and old lease/retry windows close, and fail closed with `Withheld` disclosure on ambiguity, collision, or expired/removed aliases.

## Boundaries & Constraints

**Always:**
- Preserve the immutable v1 `ConfidentialCorrelationToken` wire format (`pd8_v1_` + 64 lowercase hex digits, no key ID embedded) and reuse `ConfidentialValueTokenizer` from Slice 12.7-A.
- Keep `IConfidentialAliasStore` strictly token-only and tenant-scoped: zero cleartext values and zero raw HMAC key bytes in store interfaces, state, exceptions, or `ToString()` outputs.
- Use `StringComparison.Ordinal`, `StringComparer.Ordinal`, deterministic caller-supplied timestamps (`DateTimeOffset`), one C# type per `.cs` file, XML docs on all public/protected/internal members, and `CryptographicOperations.ZeroMemory` on retired/expired/removed/disposed key buffers.
- Keep historical canonical tokens immutable with zero historical event rewrites.
- Update `scripts/pd10-v2-story-owned-paths.txt` (ordinal sorted) and regenerate only `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml`.

**Never:**
- Do not change parent Story 12.7 closure status, `story-protect-confidential-operational-values-plan.md`, `tickets.toml`, `A5-C9-PD8.md`, historical PD10 manifests, or `hexalith.folders.v2.yaml`.
- Do not implement pre-admission capability classification (`12.7-C`), EventStore/Server/Workers/UI durable consumer wiring or `withheld` UI rendering (`12.7-D`), or deployed sentinel/E2E proofs (`12.7-E`).
- Do not allow expired or removed aliases to convert `Withheld` data into `Absent`/missing or visible/cleartext data, or to mint duplicate canonical tokens while uncovered live bindings exist.

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----|----------|--------------|---------------------------|----------------|
| R13, R16 | Active-key mint & repeat | New `(tenant, field, value)` under active key `k1`, then NFC-equivalent repeat | First call mints `C1` and stores active alias `(k1, C1)->C1`; repeat returns unchanged `C1` (`MatchedActiveAlias`) | Reject null/whitespace tenant/field, null value, or missing active key without echoing input |
| R13, R14, R16 | Previous-key overlap promotion | Rotate `k1 -> k2`; present value previously minted under `k1` | Compares under `k2` and `k1`; transactionally adds active alias `(k2, T_k2)->C1`; returns unchanged `C1` (`MatchedPreviousKeyPromoted`) with no historical rewrite | Concurrent insert of same `(k2, T_k2)->C1` succeeds idempotently |
| R16 | Atomic active-key rotation | Concurrent `RotateActiveKey` and `CorrelateOrMint` / `CorrelateExisting` | Key ring swaps active key and moves old active to overlap atomically; readers never observe 0 or 2 active keys | Reject duplicate, previously retired/removed, or non-256-bit key material without mutating ring |
| R16 | Governed retirement blocked by uncovered live binding | Live binding minted under `k1` lacks `k2` alias | `TryRetireKeyAlias("k1")` fails closed (`IncompleteActiveAliasCoverage`) with uncovered count; `k1` stays overlap | Never retires `k1` or zeroes `k1` key bytes on blocked retirement |
| R16 | Governed retirement blocked by open lease or retry | All live bindings covered by `k2`, but `k1` has >=1 open lease or retry | `TryRetireKeyAlias("k1")` fails closed (`OpenLeasesOrRetries`) with open lease/retry counts; `k1` stays overlap | Never retires active key (`CannotRetireActiveKey`) |
| R16 | Governed retirement succeeds | All live bindings have `k2` coverage (expired/deleted bindings ignored) and 0 open `k1` leases/retries | Atomically marks `k1` retired, zeroes `k1` bytes; subsequent `k2` lookups still return immutable `C1` | Retiring already-retired key returns `AlreadyClosed` |
| R11, R13, R16 | Alias expired or removed (TTL or explicit) | Key alias or lookup alias expired/removed; caller correlates value or evaluates `C1` | Fails safely (`AliasExpiredOrRemoved` / `IncompleteCoverage`) with `DisclosureState = Withheld`; never `Absent` or visible; blocks duplicate minting when uncovered live bindings exist | Zeroes removed/expired key bytes; never echoes sentinel cleartext |
| R7, R11, R16 | Ambiguity or collision | Presented value matches two distinct canonical tokens across keys, or active-key alias collides with another canonical token | Fails closed (`AmbiguousMatch` / `AliasCollision`) with `DisclosureState = Withheld`; rolls back transaction with zero partial alias write | Non-disclosing diagnostics only |
| R13, R15 | Tenant/field isolation & sentinel non-leakage | Same value across different tenants/fields; malformed/sentinel inputs | Aliases never resolve cross-tenant or cross-field; sentinel text and key bytes never appear in results, `ToString()`, exceptions, or store | Fail-closed validation |

</frozen-after-approval>

## Code Map

- `src/Hexalith.Folders.Contracts/Confidentiality/ConfidentialCorrelationToken.cs` -- Slice 12.7-A immutable `pd8_v1_` token; reuse unchanged.
- `src/Hexalith.Folders.EventStoreExtensions/Confidentiality/ConfidentialValueTokenizer.cs` -- Slice 12.7-A pure HMAC-SHA-256 tokenizer; reuse directly for active and overlap key evaluation.
- `src/Hexalith.Folders.EventStoreExtensions/Hexalith.Folders.EventStoreExtensions.csproj` -- Already exposes `InternalsVisibleTo` for `Hexalith.Folders.EventStore`, `Hexalith.Folders.EventStore.Tests`, and `Hexalith.Folders.Server`.
- `tests/Hexalith.Folders.EventStore.Tests/ConfidentialValueTokenizerTests.cs` -- Slice 12.7-A test suite; keep intact and mirror style/conventions in new test file.
- `scripts/pd10-v2-story-owned-paths.txt` -- Ordinal-sorted allowlist for `Contracts` and `EventStoreExtensions` compile inputs.
- `scripts/generate-pd10-v2-conformance-set.py` -- Regenerates `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml`.

## Tasks & Acceptance

**Execution:**
- [x] `src/Hexalith.Folders.Contracts/Confidentiality/ConfidentialDisclosureState.cs` -- Add public PD8 disclosure enum (`Withheld`, `Redacted`, `Unavailable`, `Absent`) -- Makes `Withheld` structurally distinct from `Absent` and `Redacted` for correlation and alias-expiration outcomes.
- [x] `src/Hexalith.Folders.EventStoreExtensions/Confidentiality/ConfidentialKeyAliasState.cs`, `ConfidentialBindingLifecycleState.cs`, `ConfidentialCorrelationStatus.cs`, `ConfidentialKeyRetirementStatus.cs`, `ConfidentialKeyWindowKind.cs`, `ConfidentialAliasStoreCommitOutcome.cs` -- Add focused internal enums (one type per file) -- Explicit closed state machines for key aliases, bindings, correlation outcomes, retirement gates, and transactional commits.
- [x] `src/Hexalith.Folders.EventStoreExtensions/Confidentiality/ConfidentialCorrelationResult.cs`, `ConfidentialKeyRetirementResult.cs`, `ConfidentialAliasLookupMatch.cs`, `ConfidentialRetirementCoverageSnapshot.cs` -- Add immutable non-disclosing result/snapshot records (one type per file) -- Carry canonical token, `Withheld` disclosure state, and safe counts without echoing cleartext or keys.
- [x] `src/Hexalith.Folders.EventStoreExtensions/Confidentiality/ConfidentialTenantKeyMaterial.cs`, `ConfidentialTenantKeyRing.cs` -- Implement per-tenant 256-bit key ownership and atomic active-key rotation / overlap / expiration / removal / retirement with `CryptographicOperations.ZeroMemory` -- Enforces indivisible active-key switching and safe key lifecycle.
- [x] `src/Hexalith.Folders.EventStoreExtensions/Confidentiality/IConfidentialAliasStore.cs`, `InMemoryConfidentialAliasStore.cs` -- Define strictly token-only, tenant-scoped transactional alias/binding/lease-retry store seam and atomic thread-safe reference implementation -- Guarantees no cleartext or key material enters storage and prepares clean durable backing for Slice 12.7-D.
- [x] `src/Hexalith.Folders.EventStoreExtensions/Confidentiality/ConfidentialAliasCorrelationService.cs` -- Implement alias-safe correlation, transactional active-key promotion, canonical token evaluation, atomic rotation coordination, and fail-closed governed retirement -- Satisfies all Slice 12.7-B overlap, atomicity, retirement, and fail-safe expiration rules.
- [x] `tests/Hexalith.Folders.EventStore.Tests/ConfidentialAliasKeyRotationTests.cs` -- Add unit and concurrency tests covering every I/O Matrix row, sentinel non-leakage, zeroization, and fail-closed collision/ambiguity/expiration behavior -- Proves Slice 12.7-B without mocks hiding store transactions.
- [x] `scripts/pd10-v2-story-owned-paths.txt` and `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` -- Add new `Contracts`/`EventStoreExtensions` source paths in ordinal order and regenerate only the pending candidate manifest -- Preserves PD10 conformance integrity without touching historical approvals.

**Acceptance Criteria:**
- R13, R16: WHEN a tenant key rotates and a previously minted confidential value is presented during the overlap window, the coordinator shall return the original immutable canonical token and transactionally record an active-key lookup alias without rewriting historical records.
- R16: WHEN active-key rotation executes concurrently with correlation, the key ring shall switch the active key atomically so no caller observes zero or multiple active keys.
- R16: WHEN retirement of an old key alias is requested while any live binding lacks active-key coverage or any old lease or retry remains open, the coordinator shall fail closed and preserve the overlap key until all prerequisites close.
- R11, R13, R16: WHEN a key alias or lookup alias expires or is removed, correlation and canonical-token evaluation shall fail safely with `ConfidentialDisclosureState.Withheld` and never convert withheld data into `Absent` or visible data.

## Implementation Notes

- Implemented Slice 12.7-B across `Hexalith.Folders.Contracts` (`ConfidentialDisclosureState`) and `Hexalith.Folders.EventStoreExtensions` (`ConfidentialTenantKeyMaterial`, `ConfidentialTenantKeyRing`, `IConfidentialAliasStore`, `InMemoryConfidentialAliasStore`, `ConfidentialAliasCorrelationService`, and focused state/result types), reusing Slice 12.7-A's `ConfidentialCorrelationToken` and `ConfidentialValueTokenizer`.
- Unified key-ring and coordinator synchronization under `ConfidentialTenantKeyRing`'s `ReaderWriterLockSlim` after Pass 1 review so direct key-ring mutations cannot race with correlation or governed retirement; added state-transition guards, non-live binding consistency, fingerprint-first construction, active-key TTL refresh on initial registration, and enum validation in `TrySetBindingState`.
- Verified post-patch: Debug build 0 warnings/0 errors; `ConfidentialAliasKeyRotationTests` 19/19 passed; `ConfidentialValueTokenizerTests` 18/18 passed; `Pd10ConformanceSetTests` 21/21 passed after deterministic regeneration of the pending candidate manifest; whitespace formatting verified clean. Parent Story 12.7 status (`in-progress`), `story-protect-confidential-operational-values-plan.md`, `tickets.toml`, `A5-C9-PD8.md`, and historical PD10 approvals remain unchanged.

## Plan Change Log

## Review Triage Log

### Pass 1 (`quick`) — Verdicts: 2 high, 3 medium, 1 low, 0 false, 0 maybe-false

- `high` | `patch` | `ConfidentialAliasCorrelationService.cs` + `ConfidentialTenantKeyRing.cs`: `Service._retirementGate` and `KeyRing._sync` are separate locks and `KeyRing` exposes direct `internal` mutation methods (`RotateActiveKey`, `ExpireKeyAlias`, `RemoveKeyAlias`, `ExpireKeysAsOf`, `TryMarkKeyRetired`), allowing concurrent direct `KeyRing` mutations to race with `CorrelateOrMint` (split canonical identity) and `TryRetireKeyAlias` (stale active-key coverage check or overwriting `Removed`/`Expired`). Fix by unifying synchronization in `ConfidentialTenantKeyRing` (single `ReaderWriterLockSlim` with read/write coordination helpers used by the service) and forwarding `ExpireKeyAlias`/`RemoveKeyAlias`/`ExpireKeysAsOf` on the service.
- `high` | `patch` | `ConfidentialTenantKeyMaterial.cs` + `ConfidentialTenantKeyRing.cs` + `ConfidentialAliasCorrelationService.cs`: `MarkRetired` has no state guard and `TryMarkKeyRetired` only rejects `Active`, allowing `Expired`/`Removed` keys to be overwritten to `Retired` and masking fail-closed expiration/removal detection; `ExpireKeyAlias`/`RemoveKeyAlias` also return `true` when the key was already `Retired` and unchanged. Fix by requiring `Overlap` to retire, returning actual transition `bool` from `MarkExpired`/`MarkRemoved`, and mapping exact retirement failure status.
- `medium` | `patch` | `ConfidentialAliasCorrelationService.cs`: In `CorrelateCore` when `usableMatches.Count == 0`, `activeKeyMatches` compares `CanonicalToken != activeLookupToken` before checking `BindingState != Live`, misclassifying legitimately promoted expired/deleted bindings as `AliasCollision`, while non-live overlap matches are ignored instead of failing closed consistently. Fix by failing closed with `AliasExpiredOrRemoved`/`Withheld` on any non-live match across active or overlap keys when no live usable match exists.
- `medium` | `patch` | `ConfidentialTenantKeyMaterial.cs`: Constructor copies raw 256-bit key bytes into `_keyBytes` before calling `ComputeKeyFingerprint`, which can throw on malformed UTF-16 `tenantId` and leave unzeroed key bytes on the heap. Fix by computing the fingerprint before copying `_keyBytes` and wrapping strict-UTF8 failures without echoing input.
- `medium` | `patch` | `ConfidentialTenantKeyRing.cs`: `RegisterInitialActiveKey` checks `_activeKeyAliasByTenant` without calling `RefreshAndGetState(activatedAt)`, causing TTL-expired active keys to either reject or succeed depending on whether a prior read swept them. Fix by refreshing expiration state before rejecting.
- `low` | `patch` | `InMemoryConfidentialAliasStore.cs`: `TrySetBindingState` does not validate `Enum.IsDefined(newState)`, allowing an undefined enum value to silently bypass `== Live` retirement and duplicate-mint gates. Fix by throwing `ArgumentOutOfRangeException` when `!Enum.IsDefined(newState)`.

## Design Notes

- **Token-only store boundary:** `IConfidentialAliasStore` keys aliases by `(tenantId, canonicalFieldId, keyAliasId, lookupToken)` and bindings by `(tenantId, canonicalFieldId, canonicalToken)`. No method accepts cleartext or raw key bytes.
- **Ambiguity/collision detection:** Correlation evaluates active key and all live overlap keys (ignoring retired keys, flagging expired/removed keys when unresolved) before mutating. Any mismatch between matched canonical tokens or conflicting existing active-key alias fails closed and rolls back.
- **Premature expiration/removal safety:** If a non-retired overlap key is expired/removed while live bindings still lack active-key coverage, an unmatched value fails closed (`AliasExpiredOrRemoved` / `IncompleteCoverage`, `Withheld`) instead of minting a duplicate canonical token or reporting `Absent`.

## Verification

**Commands:**
- `dotnet restore tests/Hexalith.Folders.EventStore.Tests/Hexalith.Folders.EventStore.Tests.csproj -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0` -- expected: restore succeeds cleanly.
- `dotnet build tests/Hexalith.Folders.EventStore.Tests/Hexalith.Folders.EventStore.Tests.csproj -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0` -- expected: 0 warnings, 0 errors.
- `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=0 dotnet tests/Hexalith.Folders.EventStore.Tests/bin/Debug/net11.0/Hexalith.Folders.EventStore.Tests.dll -noLogo -noColor -class Hexalith.Folders.EventStore.Tests.ConfidentialAliasKeyRotationTests` -- expected: all tests pass, 0 skipped.
- `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=0 dotnet tests/Hexalith.Folders.EventStore.Tests/bin/Debug/net11.0/Hexalith.Folders.EventStore.Tests.dll -noLogo -noColor -class Hexalith.Folders.EventStore.Tests.ConfidentialValueTokenizerTests` -- expected: all 18 existing Slice 12.7-A tests still pass, 0 skipped.
- `python3 scripts/generate-pd10-v2-conformance-set.py --repository-root .` -- expected: byte-for-byte deterministic update of `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` only.
- `dotnet restore tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0 && dotnet build tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0 && dotnet tests/Hexalith.Folders.Contracts.Tests/bin/Debug/net11.0/Hexalith.Folders.Contracts.Tests.dll -noLogo -noColor -class Hexalith.Folders.Contracts.Tests.OpenApi.Pd10ConformanceSetTests` -- expected: all 21 PD10 conformance tests pass, 0 skipped.
- `dotnet format whitespace src/Hexalith.Folders.Contracts/Hexalith.Folders.Contracts.csproj --verify-no-changes` and `dotnet format whitespace src/Hexalith.Folders.EventStoreExtensions/Hexalith.Folders.EventStoreExtensions.csproj --verify-no-changes` -- expected: exit 0.
