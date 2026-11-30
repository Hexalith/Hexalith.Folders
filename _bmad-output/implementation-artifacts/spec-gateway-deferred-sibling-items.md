---
title: 'Complete eligible Folders Gateway deferred work'
type: 'bugfix'
created: '2026-11-30'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Complete up to seven eligible deferred items across Folders Gateway command and query handling. Use severity and then ledger order. Assign a dedicated implementation agent to each item, verify it, and commit it separately with its deferred-work reference. Run the full build and test suite before closing the verified entries and pushing to `main`.

</frozen-after-approval>

## Implementation Notes

The baseline is `7db7dbc5a0f48a8e209bab76683971cd4329a14b`. `L` references identify legacy entries by the ledger line at that revision. Four of the six severity-tagged entries were already resolved by test or format changes. DW-319 has production callers and DW-317 needs a governed contract change. The first actionable entry in the active ledger sequence is L3441, which establishes the parent. The requested count is seven, as stated at the start and in the shortfall condition.

### Skipped entries

The earlier untagged dispositions are recorded in [the initial ledger pass](spec-ten-deferred-items-2026-11-24.md), [the second pass](spec-next-ten-deferred-work-items-2026-11-24.md), and [the preceding batch](spec-next-six-deferred-work-items-2026-11-27-2.md). The DCP lane in DW-335 still belongs to the CI owner and Story 11.15. DW-290 still has an explicit live-path prerequisite gate in the FR58 acceptance test.

| Ledger reference | Disposition |
| --- | --- |
| DW-329, DW-344 | The shared CI unit lane already runs the Server test project. |
| DW-330 | The cited whitespace was corrected in `5245ed9f`. The focused formatter check passed. |
| DW-317 | Archive REST parity requires the coordinated, governed change to the OpenAPI contract and generated consumers. |
| DW-319 | Production processing and REST now call the canonical mapper and use both category and status mapping. |
| DW-343 | The GitHub fixture issue was corrected. The current provider class passed 192 tests. |
| L3418, L3422, L3426, L3430, L3434, L3508 | The shared command client, ingress timeout, retries, and route-catalog lease are owned by EventStore. |
| L3438, L3506 | C05 needs an approved mapping between the decorated opaque family identifier and the domain provider kinds. |
| L3444 | Parent folder, metadata class, and audit-key forwarding require domain and retained-state semantics in addition to reconciling the display-name limit. |
| L3447 | A bounded long-subject ACL identifier requires a public derivation and compatibility decision spanning query, C08/C13 admission, clients, and retained identities. |
| L3450 | Live file-context queries require the content read-back decision and verified-caller policy for the five operations. |
| L3453 | Residual query dispatch depends on durable read models, including Story 4.18 for workspace transitions. |
| L3457 | Query enrollment in the shared Platform Gateway requires the Platform catalog and signed-dispatch qualification. |
| L3461, L3505 | Reserved provider-actor derivation in the generic caller belongs to McpCli enrollment. |
| L3465, L3469, L3473, L3479 | Paging input, the ingress header, and retryable transport mapping belong to shared EventStore ingress. L3479 duplicates L3469. |
| L3489, L3492 | The public projection watermark and legacy branch-ref representation require a contract decision. |

### Implementation commits

| Entry | Commit | Change |
| --- | --- | --- |
| L3441 | `86f50181194a05acf879ff54b219fec014744106` | Four decorated commands use their canonical telemetry and rejection classifications. |
| L3483 | `4a5e3add580eff6a0623c3d097dae980f27ee89f` | Initial search, first-page hydration and continuation share the Gateway deadline. |
| L3486 | `7b7066c14d80afe62a667ed36641e4603ab47118` | The signed Q34 callback measures its final redacted UTF-8 payload. |
| L3495 | `8e7bd0cc871e4044fa562188b8d110b3756bc67a` | Memories transport logs record a failure type without exception contents. |
| L3501 | `e9c12b3006c91219b0210061abef61ab03316770` | Sibling operational handlers use the projection's five-minute clock tolerance. |

### Full verification repairs

- `b6c34ecee35f94a563b533d12fd62b881e7b6c3c` restores the shared EventStore catalog selection. EventStore 5.8.0 includes the no-effect marker correction. The independently compiled Tenants catalog owner selects its SDK through its own catalog import.
- `55d52ef8c9988da534302cb74aaa5f7b9912b9f9` repairs four files that failed the baseline whitespace gate.
- `d6513d831f654cc9e33ac700edc713a230730d00` aligns the already approved Story 12.3 error tokens across the v1 MCP schema, legacy MCP action mapping, and error docs. It also records the current v2 candidate digest separately from the Story 5.12 owner handoff digest.
- `713de55f48425d76d4c9d1874b093210429d21aa` addresses the Gateway review: monotonic deadline enforcement, serialization confined to the redacting response helper, and signed checkpoint and output-boundary coverage.

## Review Triage Log

- Medium, fixed. The Gateway checks monotonic elapsed time as well as its shared cancellation token. A stalled initial source times out before hydration. Existing first-page and continuation regressions cover both other phases and caller cancellation.
- Medium, fixed. Both standard and byte-capped response paths redact inside the shared helper. The budget regression permits an oversized pre-redaction DTO when the emitted result fits, and the signed boundary test uses a declared status token.
- Medium, fixed. Signed lifecycle, lock, workspace and cleanup calls read the actual durable checkpoint. They serve in-tolerance observations and report unavailable beyond the policy window. Handler tests also exercise the exact boundary.
- Low, false as a behavior defect. The four canonical command strings already passed the generic rejection regex. The explicit cases now identify them as known, and the processor test detects the former unclassified telemetry while preserving fallback for unsupported inputs.
- Medium, deferred. `ServedAt` has carried the projection observation since Story 5.14, including Q02 observations within clock tolerance. The shared Gateway freshness arithmetic needs an agreed policy for future observations before any callback timestamp semantics change.
- Medium, deferred. Q34 can copy the bridge's `memories_accepted` reason into the public `indexingStatus` field. The exact byte-limit correction is independent of selecting and verifying the contract-valid status mapping.

## Verification

- `dotnet restore Hexalith.Folders.CI.slnx -p:Configuration=Release -p:UseNuGetDeps=true -m:1 -nr:false` and `dotnet build Hexalith.Folders.CI.slnx -c Release -p:UseNuGetDeps=true --no-restore -warnaserror -m:1 -nr:false` passed with zero build warnings and errors. The full source, test, and sample whitespace gate passed.
- All 15 .NET projects passed on `713de55f48425d76d4c9d1874b093210429d21aa`, with 9,397 passing cases including the 17 Keycloak component cases. The lane left 12 explicit AppHost and Forgejo opt-ins outside the default execution. The Keycloak provider build passed 23 Maven tests.
- `python3 -m pytest -q scripts/tests` passed 76 tests and 89 subtests on the final code.
- Five of the seven requested items were eligible. The shortfall is two. The ledger has 207 open entries, including 74 numbered entries, 122 structured legacy entries, and 11 freeform legacy entries. DW-357 and DW-358 capture review follow-ups.
