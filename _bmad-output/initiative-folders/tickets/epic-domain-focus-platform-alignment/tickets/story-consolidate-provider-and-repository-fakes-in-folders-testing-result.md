---
title: "Consolidate provider and repository fakes in Folders.Testing"
ticket: 18
status: done
baseline_revision: "c585138bd95dba7923e9783ecff4fca1694d48ec"
interactive: true
review: medium
---

# Provider and repository fakes

[Execution decision](../stories-11-17-11-18-result.md). Work started after the 11.17 implementation, gates and independent review passed. The internal fakes are for deterministic test scenarios only. Neither request counts nor in-memory state qualify live providers, durable storage or deployed services.

## Inventory

A multiline C# declaration scan of `src/Hexalith.Folders.Testing` and `tests` counted each implemented interface separately. The two diagnostic spies implement multiple interfaces. The scan also counted direct NSubstitute constructions for these interfaces.

| Interface | Baseline declarations | After | Consolidation |
| --- | ---: | ---: | --- |
| IFolderRepository | 6 | 3 | Four recorders become one internal `Testing.Repositories.RecordingFolderRepository`. Retain both diagnostic spies. |
| IOrganizationAclRepository | 2 | 1 | Core and Server use one internal stream-scoped `RecordingOrganizationAclRepository`. |
| IOrganizationProviderBindingRepository | 3 | 3 | Keep the sole Core binding recorder and two diagnostic spies. The binding port consumes general organization events and looks up fingerprints by stream. The ACL port consumes ACL events and accepts tenant and organization identifiers. |
| IGitProvider | 15 | 12 | Replace four local providers with the shared operation-specific `FakeRepositoryProvider` and the existing recording decorator. Keep static capability profiles and specialized probes. |
| IProviderCapabilityResolver | 9 | 5 | Replace four pass-through resolvers with `FixedProviderResolver`. Use the shared `RecordingProviderCapabilityResolver` for worker call counts. Keep both spies and the missing-provider sentinel. |
| NSubstitute provider and resolver constructions | 2 and 3 | 1 and 2 | Replace the opaque-handle admission setup with the shared creation outcome and resolver. Preserve independent zero-call checks on confidential and quota denials. |

## Consumers and evidence

- Core aggregate tests, initial authorization scope, worker provisioning and confidential handoff now share the same folder recorder. It folds real events by stream, keys fingerprints by the stream and idempotency key, separates simulated races from caller appends and preserves forced outcomes, counters and the synthetic last-key label. The ACL recorder seeds and folds each stream independently. A new Server test checks that a second tenant sees neither seeded state nor a fingerprint.
- `FolderRepositoryBindingGateTests` and `ProductionProcessWireEventTests` share binding results. Worker creation and binding fixtures construct typed outcomes from the actual incoming request. Tests retain the expected opaque identifiers and inject unsafe synthetic evidence into the real sanitization paths. A new worker case checks the identity of a different request. The timeout case verifies that neither the worker result nor the appended event contains the exception marker.
- `RepositoryProvisioningProcessManagerTests` preserves replay after restart, known conflict, unknown and reconciliation outcomes, delayed competing appends and caller cancellation. Added checks cover an append conflict followed by a controlled retry, cancellation before resolution or a configured timeout, and the transient failure event after cancellation at the port. The round-trip test still constructs the production result directly and checks serialization independently.
- Core initial authorization and durable provider binding plus Server confidential event-write and safety tests use the shared fixed resolver. It preserves the exact provider instance without wrapping exceptions. The existing recording resolver counts creation attempts separately and records the last request.
- Retain the delayed and cancelling worker probes, the throwing binding and target-resolution probes in the Core gate tests, and the discovery scope and target probes in durable binding tests. These fixtures control timing, assertion failures and resolution scope. The diagnostic spies remain strict sentinels. GitHub and Forgejo transport fixtures, product in-memory implementations and the actor-folded host remain unchanged.

## Verification & AC Proof

| Requirement | Evidence | Result |
| --- | --- | --- |
| R1, R3 · package boundaries | Internal helpers and friend access for Core and Workers tests. Unchanged dependencies and public APIs. Serialized Release package build. | Zero warnings and errors. |
| R2, R4, R5 · contracts and surface parity | PD10 regeneration and byte comparison, contracts, integration and parity | PD10 reproduces byte for byte. All 919 integration tests and 12 parity categories passed. All 750 Contracts tests passed on rerun. |
| R6, R7 · replay, conflicts, known failure, timeout, cancellation and tenant isolation | Core, Workers, Testing, Server and real gateway-to-actor suites | Core hook passed 3,432 plus two explicit external cases not run. Workers 372, Testing 202 and EventStore 280 passed. Server passed 2,242 ordinary tests and 11 explicit Keycloak cases. The Server assembly digest was unchanged. |
| R8 · disclosure and registration | Production host rejection of both shared repositories, provider registration tests, redaction, safety and dependency scan | Safety passed 71 contracts, runtime checks, four loopback hosts and CLI/MCP stdio. Transitive scan found no vulnerable packages in 33 projects. 338 redaction checks passed on rerun. |

## Review

Independent two-pass review passed. It covered the shared fakes, production guards, callers and cross-project contracts, all changed and untracked inputs, PD10 and the authorized scope. No actionable findings.

Whitespace and analyzer gates passed. During concurrent verification, seven governance and two safety subprocesses exceeded their 30-second test timeout. The redaction runner separately returned exit 2 in the safety category. The full Contracts hook and redaction gate each passed on one serialized rerun with the original timeouts and test selection. The intermittent runner timeouts remain an execution risk. No product fix or waiver was applied.

The two explicit Forgejo tests require a separately provisioned Alpine fixture and an approved live operator run. Neither was run. No deployment, real-provider qualification or production exposure is claimed.

## Closure verification, 2027-01-02

Closed second (after `11.17`) in the approved `11.17 → 11.18 → 11.19` order under Jerome's `2027-01-01` Decision A (`docs/governance/approval-policy.md`) after hosted CI passed green on `main` (`6f5539d1`, [run `53269909887`](https://github.com/Hexalith/Hexalith.Folders/actions/runs/53269909887)) following the UI E2E doc-count and AppHost catalog composition fixes recorded in [fix-hosted-ci-e2e-counts-and-apphost-catalog-result.md](../../../fix-hosted-ci-e2e-counts-and-apphost-catalog-result.md). Existing scope boundaries remain unchanged: explicit external Forgejo cases, deployment, real-provider qualification, and production exposure remain out of scope, and all remaining holds and governance restrictions stay intact.
