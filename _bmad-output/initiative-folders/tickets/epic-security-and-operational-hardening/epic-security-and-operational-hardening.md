---
type: "epic"
title: "Security and Operational Hardening"
parent: "initiative-folders"
covers: ["R59", "R60", "R62", "R63", "R83", "R86", "R92", "R93", "R110", "R116", "R128", "R129", "R131", "R132", "R133", "R134", "R135", "R136", "R137", "R138", "R139", "R140", "R141", "R142", "R191", "R192"]
sources: ["_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md"]
after: []
status: "in-progress"
risk: "high"
---

# Security and Operational Hardening

## Description

Release stakeholders can close ratified security and operational-truth defects on capabilities that already claim to work. Epic 13 is release-blocking hardening, excluded from product-completion metrics, and does not duplicate Workstream 11.

## Outcome

Release stakeholders can close ratified security and operational-truth defects on capabilities that already claim to work. Epic 13 is release-blocking hardening, excluded from product-completion metrics, and does not duplicate Workstream 11.

## Requirements

- R1 (parent R59, NFR1): Tenant isolation must be enforced on every command, query, event, read-model view, lock, repository binding, context query, cleanup view, asynchronous provider side effect, and audit record. No incoming webhook ingestion exists in MVP.
- R2 (parent R60, NFR2): Cross-tenant access leaks are zero-tolerance defects. No object from tenant A may be retrievable, inferable, lockable, committed, queried, audited, or visible from tenant B.
- R3 (parent R62, NFR4): File contents, diffs, prompts, provider tokens, credential material, secrets, remote URLs with embedded credentials, generated context payloads, and unauthorized resource existence must not appear in events, logs, traces, metrics, projections, diagnostics, audit records, provider payload snapshots, exception messages, command arguments, or console responses.
- R4 (parent R63, NFR5): Secrets and sensitive payloads must be redacted at source, with automated sanitizer tests and forbidden-field scanning in CI.
- R5 (parent R83, NFR25): Command submission must acknowledge accepted lifecycle commands within 1 second p95 before asynchronous provider or workspace work continues.
- R6 (parent R86, NFR28): Performance targets apply to bounded MVP inputs and control-plane responses. Targets must be validated against implementation benchmarks and recalibrated before release if provider or runtime constraints make the initial target misleading.
- R7 (parent R92, NFR34): Provider calls must use explicit timeout budgets, retry limits, and backoff caps.
- R8 (parent R93, NFR35): Provider calls must report timeout, rate-limit, unavailable, partial-success, and unknown-outcome states rather than leaving callers waiting indefinitely.
- R9 (parent R110, NFR52): Every successful, denied, failed, retried, or duplicate operation—including lock, file, commit, provider-readiness, and status-transition operations—must be traceable by tenant, actor, task ID, operation ID, correlation ID, folder, provider, repository binding, timestamp, result, duration, state transition, and sanitized error category where applicable.
- R10 (parent R116, NFR58): The system must expose operational signals for provider readiness failures, stale projections, lock conflicts, dirty workspaces, failed commits, inaccessible workspaces, retryability, and cleanup status.
- R11 (parent R128, NFR70): Each NFR category must have at least one automated verification path or documented manual validation path before MVP release.
- R12 (parent R129, NFR71): Security, tenant isolation, idempotency, provider contract, read-model determinism, and cross-surface contract compatibility NFRs must have automated tests.
- R13 (parent R131, NFR73): Security verification must include dependency/package scanning, generated artifact review, and least-privilege provider credential validation.
- R14 (parent R132, NFR74): Bearer credentials must be accepted only over HTTPS or an explicitly approved loopback development boundary.
- R15 (parent R133, NFR75): Provider endpoints must deny private, loopback, link-local, metadata-service, and otherwise prohibited destinations unless an approved deployment policy explicitly allows them.
- R16 (parent R134, NFR76): Protected endpoints and internal service boundaries must deny by default when authority is absent, stale, malformed, or unavailable.
- R17 (parent R135, NFR77): Local CLI and MCP credential material must use owner-only storage and must never be emitted to logs, telemetry, diagnostics, or generated artifacts.
- R18 (parent R136, NFR78): Repository and workspace content is untrusted input and must not control commands, paths, templates, or rendered active content without validation or neutralization.
- R19 (parent R137, NFR79): Accepted mutations, their state transitions, and their required evidence must survive process restart.
- R20 (parent R138, NFR80): Supported multi-replica deployments must converge on one authoritative state without seed-local or replica-local correctness assumptions.
- R21 (parent R139, NFR81): Readiness must report actual dependency health and must not report ready from configuration or seed data alone.
- R22 (parent R140, NFR82): Every release-significant metric and alert must have demonstrated emission, a named owner, and fault-path evidence.
- R23 (parent R141, NFR83): Release evidence must be classified as automated, operational, approval-bound, or reference-pending, with a named owner for every non-automated item.
- R24 (parent R142, NFR84): Release verification must cover edge-security behavior including safe denial, endpoint validation, credential handling, and untrusted-content boundaries.
- R25 (parent R191, AR-CURRENT-20): The supported MVP production profile is single-region Kubernetes with Dapr sidecars, two-replica service floors, external highly available PostgreSQL v2 transactional actor state, a separate durable Redis Streams-compatible broker, deny-by-default mTLS policies, real dependency readiness, and cross-region backup/restore evidence meeting the recorded RPO/RTO.
- R26 (parent R192, AR-CURRENT-22): Every positive production capability must prove deployed composition, durable population/replay where applicable, tenant isolation, positive and denial/conflict/failure/timeout-or-unknown/boundary behavior, and honest degraded/unavailable behavior. No completion claim may rely only on NoOp, in-memory, seed, unavailable, safe-empty, or fake evidence.

## Constraints

- Preserve the initiative constraints, existing scope classifications, and per-story prerequisites. The current PRD and architecture remain the product and technical authorities.

## Done when

- The supported deployment produces the named hardening evidence for network boundaries, fail-closed authorization, bounded inputs, readiness and recovery.
- Each existing acceptance criterion has the evidence its story and governing gates require.

## References

- parent — `_bmad-output/initiative-folders/initiative-folders.md`, Requirements
- canonical story definitions — `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md`, Epic 13
- execution authority — `_bmad-output/planning-artifacts/planning-story-manifest.yaml`

## Notes

- Decision: On 2026-12-16, Jerome authorized scoped execution for Story 13.3 under `docs/governance/approval-policy.md` and cleared its execution hold; remaining planned Epic 13 stories stay held pending ordinary story execution authorization.
- Decision: On 2026-12-17, Jerome kept Story 13.3 in `review` pending one full multi-lens code review pass and authorized scoped execution for Stories 13.2 and 13.6 under `docs/governance/approval-policy.md`, clearing their execution holds while keeping remaining planned Epic 13 stories (`13.4`, `13.5`, `13.7`) held.
- Decision: On 2026-12-19, Jerome kept Stories 13.1, 13.2, 13.3, and 13.6 in `review` (13.2 pending one full multi-lens code review pass; 13.6 pending one targeted post-fix review pass on `d7f4f28e` plus explicit confirmation on Task 9 baseline doc-gate waiver and `F8` GitHub burst cap; 13.3 pending native Windows/macOS verification per `F15` Option A and the `main` CI fix on `.github/actions/after-integration-tests/action.yml`) and authorized scoped execution for Story 13.4 (ordered after Story 11.9) under `docs/governance/approval-policy.md`, clearing its execution hold while keeping `13.5` and `13.7` held.
- Decision: On 2026-12-26, Story 13.4 post-high-depth-review disposition recorded under `docs/governance/approval-policy.md`: commit `69c449cd` completed high-depth review with zero unresolved in-scope defects and passing Release hermetic, contract, and policy gates; Story 13.4 stays in `review` (`built`, blocked) pending the `Hexalith.Builds` EventStore `7.7.0` catalog pin (currently `7.6.0` in `v6.24.3`) for the final package-mode deployed pass.
- Decision: On 2026-12-26, Jerome approved board recommendation `1A` under `docs/governance/approval-policy.md`: keep Stories `13.1`, `13.2`, `13.3`, `13.4`, and `13.6` in `review`; record that `6d17974f` cleared Story `13.3`'s `.github/actions/after-integration-tests/action.yml` CI blocker and mark `13.3` blocked on `F15` Option A native Windows/macOS verification (plus a green post-`6d17974f` hosted CI and full-hook pass after `462e8dcd`); confirm Story `13.6`'s Task 9 waiver for the 3 `GATE-VACUOUS` doc-gate wrapper scripts (cleanup assigned to Story `11.16`) and `F8` Option B's 25-addition/change default GitHub stage cap; and queue Stories `13.2` (full multi-lens review including adjacent `11.9`/`13.4`/`e0d67ad9` seams) and `13.6` (targeted post-fix review on `d7f4f28e` + full `Server.Tests` rerun) ahead of new planned implementation while keeping `13.5` and `13.7` held.
- Decision: On 2027-01-01, Jerome approved Decision B under `docs/governance/approval-policy.md`: authorize Wave 1 review verification and conditional closure in order `13.2 → 13.6 → 13.4 → 13.1` upon green stated checks (`cd50eea2` run `53003782133` passed `Server.Tests` `2,253+11` post-`c585138b`, clearing `13.2`'s Dec 27 `FoldersHostSecurityEnrollmentTests` discrepancy while `HEAD` CI awaits unrelated `11.19`/`AppHost.Tests` repairs; `11.16` cleared `13.6`'s Task 9 doc-gate blocker; EventStore `8.1.1` / Builds `v6.27.1` cleared `13.4`'s `7.7.0` catalog blocker; `13.2` `F28` stays deferred in `deferred-work.md`; `13.3` remains blocked on `F15` Option A; `13.5` and `13.7` remain held).
- Decision: On 2027-01-02, closed Story `13.2` under Jerome's `2027-01-01` Decision B (`docs/governance/approval-policy.md`) on `cd50eea2` (run `53003782133`) plus green hosted CI on `main` (`6f5539d1`, [run `53269909887`](https://github.com/Hexalith/Hexalith.Folders/actions/runs/53269909887)), keeping `F28` tracked in `deferred-work.md`. Stories `13.6`, `13.4`, `13.1`, and `13.3` remain open in `review`, `13.5` and `13.7` remain held, and Epic 13 remains `in-progress`.
