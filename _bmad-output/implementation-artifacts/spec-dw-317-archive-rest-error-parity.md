---
title: 'DW-317 Archive REST error parity'
type: 'bugfix'
created: '2026-12-04'
status: 'draft'
route: 'dispatch'
review_loop_iteration: 0
context: ['{project-root}/docs/governance/approval-policy.md', '{project-root}/docs/contract/authorization-matrix.md']
baseline_commit: 'dc9e07160fdad27d8ff6f3319e7abcc8a5b82b3f'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** `ArchiveFolder` loses rejection specificity across `/process` → EventStore Gateway → REST. The parity double reads the event payload directly. The real Gateway uses the event type, so distinct `FolderCommandRejected.Code` values arrive as HTTP 422 `folder-command-rejected`. A REST allowlist change alone would not fix production.

**Approach:** Preserve a bounded, authenticated archive outcome through the real hop. Map only approved archive business outcomes into the versioned REST contract. Match generated consumers to the revised contract without publishing or activating it.

**Scope decision (Jerome, 2026-12-04):** Prepare the EventStore handoff and a v2 response proposal for the confidential UI. This decision covers preparation only. It does not approve the wire contract, change the dependency or rehearsal, or authorize release or activation.

## Boundaries & Constraints

**Always:** Keep AD-23 K12 UI-only admission, final authorization, and PD10 non-enumerating denial. Treat the September ledger decision as intent, not approval of a new wire contract. Pin the exact supported Gateway evidence and qualify real transport before claiming parity. Keep DW-317 open if either the transport or confidential route cannot be qualified.

**Never:** Change the supported v1 wire behavior in place, activate v2, weaken the confidential rehearsal refusal, add a CLI/MCP/McpCli route, widen the shared mapper for other mutations, expose rejection payloads, or rewrite historical baselines and approvals.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected output | Error handling |
|---|---|---|---|
| Authorized business rejection | Exact `ArchiveFolder` rejection bound to its execution | Only its approved canonical HTTP status, category, code, retryability and action | No raw rejection payload |
| Unproven outcome | Missing, forged, unknown, mismatched or ambiguous metadata | Safe declared fallback | No guessed classification, raw text or automatic retry of the command |
| Protected refusal | Absent or negative authority, missing folder or unavailable authority | Existing version-specific auth envelope | No distinguishable absence or idempotency disclosure |
| Success and replay | Authorized first and repeated submission | Accepted/replay behavior unchanged | No extra mutation |

</frozen-after-approval>

## Open Questions

1. Accept the [proposed v2 response matrix](dw-317-v2-archive-response-matrix.md), including 422 `state_transition_invalid` / `already_archived` only for the verified confidential UI execution, or keep the current wire contract? This is a contract decision only. Neither choice clears the Gateway or confidential-route prerequisite.

## Code Map

- `src/Hexalith.Folders.Server/FolderDomainProcessor.cs` — `ProcessArchiveAsync` and `CreateRejectionEvent` retain the result code inside a shared event. Current archive witnesses include `AlreadyArchived` and policy unavailable. The old ledger’s `StateTransitionInvalid` example is not emitted by today's archive aggregate.
- `references/Hexalith.EventStore/src/Hexalith.EventStore/ErrorHandling/DomainCommandRejectedExceptionHandler.cs` — pinned EventStore `591819cf312415f84c20e8bde169fffafb67054c` classifies by rejection type. `tests/shared/Parity/InProcessRejectionPropagatingGatewayClient.cs` bypasses that boundary. `src/Hexalith.Folders.Server/Content/WorkspaceContentRejectionReader.cs` is a bounded recovery precedent, but its authority and binding are file-specific.
- `src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs` — scope mapping to `ArchiveFolderAsync`. `ToArchiveGatewayProblem` has 12 callers. `Pd10V2CandidateCompatibilitySeam.cs` owns normalized responses and the existing rehearsal refusal. `FolderCanonicalErrorMapper.cs` is domain vocabulary, not a public authorization policy.

## Tasks & Acceptance

**Execution**

- [ ] `docs/contract/pd10-v2-candidate.md` — record the approved matrix and the compatible Gateway contract identified by the [EventStore handoff](dw-317-eventstore-handoff.md). Start implementation only once the real carrier and the signed confidential v2 qualification path are established. Neither is currently established.
- [ ] `src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs` — consume only the approved archive-specific outcome carrier after verified UI admission. Leave v1, other callers and confidential refusal untouched.
- [ ] `scripts/generate-pd10-v2-contract.py` — change only archive response inputs. Regenerate v2, `Pd10V2RuntimeResponseCatalog.g.cs`, client/helpers, `tests/fixtures/parity-contract.yaml` and a new pending conformance manifest. Rebind current digest checks and preserve historical evidence, previous-spine compatibility and McpCli exclusion.
- [ ] `tests/Hexalith.Folders.AppHost.Tests/FolderDurabilityAcceptanceFixture.cs` — reuse the signed runtime topology for the real Gateway and confidential UI proof. Extend `tests/Hexalith.Folders.IntegrationTests/ArchiveFolderProcessWiringTests.cs` and `tests/Hexalith.Folders.Client.Tests/ArchiveFolderClientConformanceTests.cs` for the precise REST/client tuples. Keep parity-double-only results separate. Close only DW-317 in the ledger after verification.

**Acceptance Criteria**

- Given distinct real archive rejections, when passed through supported Gateway transport to an authorized confidential REST caller, then the approved tuples match the generated client without disclosing unrelated request evidence.
- Given refused, missing, stale or mismatched evidence, when archive is requested, then the existing safe boundary holds and no archive event is appended.
- Given candidate regeneration, when conformance runs, then only archive response semantics change and existing v1, K12, idempotency and historical evidence checks pass.

## Implementation Notes

## Spec Change Log

## Review Triage Log

## Verification

- Run `pwsh ./tests/tools/run-contract-parity-ci-gates.ps1` and the focused AppHost.Tests, IntegrationTests, Client.Tests and Server.Tests lanes individually. Require byte-stable generated artifacts, production-faithful Gateway evidence and no unrelated route or response changes.
