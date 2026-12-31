---
status: built
interactive: true
review: medium
baseline_revision: "c585138bd95dba7923e9783ecff4fca1694d48ec"
---

# Test doubles in Folders.Testing

Integration used an isolated working copy of `main` at `c585138b`. An external process committed the initial board edits as `129efaef`, amended them to `c8ff97a3` and pushed that revision. The amendment preserved all four files byte for byte. The implementation and remaining records are uncommitted. No branch, deployment or dependency change.

## Decision and sequence

On 2026-12-27 Jerome authorized ordinary execution of 11.17 under the [approval policy](../../../../docs/governance/approval-policy.md) and the fallback proposal in `Folders-12.3-lower-load-20261227/fallback.md`. Start 11.18 only after 11.17 passes implementation, affected verification and independent review. Preserve all other holds. Keep 12.3 blocked and stop performance work. Doubles cannot qualify live services or persistence.

- [11.17](tickets/story-consolidate-eventstore-gateway-doubles-and-rejection-conform-result.md) passed implementation, verification and independent re-review on 2026-12-27.
- [11.18](tickets/story-consolidate-provider-and-repository-fakes-in-folders-testing-result.md) started after the complete 11.17 Server hook passed and its assembly digest matched. Its implementation, verification and independent review passed.

## Verification & AC Proof

| Criterion | Check and outcome |
| --- | --- |
| R1, R3 · package boundaries and provenance | Release package build passed with zero warnings and errors. The pending PD10 candidate reproduces byte for byte. Preserve historical evidence, dependency revisions and CI ownership. |
| R2, R4, R5 · surface behavior and contracts | 11.17 and 11.18 passed the integration, contract and parity suites. Golden lifecycle and mixed-surface rejection tests use the shared callback. The recorder proves request shape only. |
| R6, R7 · behavior and qualification | The gateway allowlist and negative controls passed. Shared provider and repository fixtures exercise replay, conflicts, known failure, unknown outcomes and cancellation. The actor persistence, production startup and provider registration checks remain independent. |
| R8 · safety | Security redaction, safety invariants, explicit Keycloak workload cases, whitespace, analyzers and dependency checks passed. See the story results for reruns and exclusions. |
| Authorized scope | Only test infrastructure, consuming tests, PD10 candidate inputs and the authorized records change. Production behavior and projection ownership remain unchanged. No deployment or epic closure. |

The combined Release run on the original Builds revision `4abb3245` passed 8,208 tests across seven projects, counting each explicit Server test once. The Core hook leaves two external Forgejo cases to separate operator and nightly lanes. Neither ran here. The isolated Debug AppHost baseline started and stopped with the source catalog version 8.0.0 after the package override 8.1.1 failed FrontComposer validation. The startup snapshot does not establish service readiness.

The delivered patch preserves the concurrent UI input from `22b6b769` and applies to `d6b5454b`. A separate copy at that revision with Builds `96db0e89` passed the PD10 byte check, Release build and 316 focused tests (65 Server, 58 Workers, 114 Integration, 79 Core). Full suites were not repeated on the newer Builds revision.

## Review

Independent medium two-pass reviews covered both stories and shared callers. The 11.17 review found two guard gaps. Both received regression cases and passed re-review before 11.18 started. The 11.18 review found no actionable defects. Both tickets are built for review. No owner closure is inferred.

## Continuing hold

[12.3](../epic-durable-repository-backed-round-trip/tickets/story-12-3-durable-workspace-file-content-store-and-content-read-source-plan.md) remains blocked. The supplied `Folders-12.3-lower-load-20261227-result.md` records the original cohort only. The race winner passed, then the first published batch range returned HTTP 408 `query_timeout` in 2,388.18 ms after restart. The two public bodies and invalid second-item rollback remain unverified. No safe material improvement was established. No performance work, timeout adjustment, runtime patch or durability rerun occurred in this sequence.
