---
title: 'Story 12.3 follow-up: Close workspace content review findings'
type: 'bugfix'
created: '2026-11-29'
status: 'in-progress'
route: 'dispatch'
review_loop_iteration: 0
baseline_commit: 'aa54404301aacfdb716ff20160d16ea719219970'
story_key: '12-3-durable-workspace-file-content-store-and-content-read-source'
context:
  - '_bmad-output/implementation-artifacts/spec-12-3-durable-workspace-file-content-store-and-content-read-source.md'
  - '_bmad-output/implementation-artifacts/epic-12-context.md'
  - 'docs/contract/file-context-contract-groups.md'
  - 'docs/operations/workspace-content-authority.md'
---

<frozen-after-approval reason="human-owned intent">

## Intent

Close the Story 12.3 source review checklist against current `main`. Implement the recorded owner decisions and prove that the same EventStore content authority governs recovery, mutation, retrieval, and erasure.

## Boundaries & Constraints

Use OQ2 1.1.0, current authorization and policy before protected observation, actor-serialized changes, and metadata-only evidence. Preserve exact source history, terminal and hold protections, and EventStore ownership. The execution scope is local source, migration notes, generated artifacts, and disposable verification. The v2 candidate remains subject to its existing exposure and qualification gates.

## I/O & Edge-Case Matrix

| Input or state | Expected outcome |
| --- | --- |
| Scoped replay, duplicate replay, or interrupted publication | Match workspace, task, and operation. Report duplicate matches as conflicts. Resolve only exact terminal non-acceptance and protect unresolved preparations. |
| Mature receipt, unrelated append, resumed task, or hold | Unrelated activity preserves its P7D epoch. Relevant changes require fresh eligibility and final actor proof. |
| Hidden path, stale lease/version, malformed transport, size threshold, SDK timeout | Apply policy before identity checks and return the declared canonical problem, respecting caller cancellation. |
| Batch conflict, missing bound ledger entry, or changed source head | Publish atomically only after a successful cumulative fold. Fail closed on unverified reads. |

</frozen-after-approval>

## Code Map

- `src/Hexalith.Folders.Server/Content/WorkspaceContentAuthority.cs` binds ingress, preparation, and recovery to actor or gateway source. `WorkspaceContentErasure.cs` and the processor serialize grants. Keep the actor head comparison separate from the receipt epoch, which must detect resume and reclose between reads. SDK hold/release owns hold-epoch resets.
- `src/Hexalith.Folders.Server/FolderDomainProcessor.ContentBatch.cs` contains legacy and decorated batch paths. Reuse `FolderState.Apply` and the failing item's rejection code. `WorkspaceFileMutationService.cs` owns single-item ordering and checks.
- `src/Hexalith.Folders/Projections/OperationalStatus/OperationalStatusCompaction.cs` already removes receipt and command ledgers. Verify with the current minimal fold, which validates binding metadata without storing those collections.
- `FoldersDomainServiceEndpoints.Content.cs` supplies shared problem and multipart helpers. `Oq2WireObjectConverter.cs` supplies exact file tuples. Preserve the distinct Native and administration contracts.
- `scripts/generate-pd10-v2-contract.py` overlays approved active-v1 changes on the historical v1 baseline. Client `Generation/Program.cs` maps equivalence fields. Its post-processor owns optional CLR default omission.

## Tasks & Acceptance

**Execution:**

- [x] `src/Hexalith.Folders.Server/Content/` and `FolderDomainProcessor.cs` implement scoped replay, exact terminal recovery, receipt-relevant generation, fresh grant checks, operator correlation, and source/ledger availability.
- [x] `src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints*.cs`, `FolderDomainProcessor.ContentBatch.cs`, and `src/Hexalith.Folders/Aggregates/Folder/WorkspaceFileMutationService.cs` correct policy order, failure precedence, multipart-only stream ingress, retained rejection matching, and atomic batch validation. Cover both batch entry points.
- [x] `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml`, `src/Hexalith.Folders.Client/`, and `scripts/generate-pd10-v2-contract.py` synchronize schemas, fingerprints, helpers, and exact wire problems. Retire legacy JSON stream helpers and check generated Client, parity and pending PD10 digests.
- [x] `CHANGELOG.md` and `docs/operations/workspace-content-authority.md` document the v1.3.2 migration, observed versions/fences, and actual multipart bytes.
- [x] `tests/Hexalith.Folders.Server.Tests/WorkspaceContentProductionTests.cs`, `WorkspaceContentErasureGrantTests.cs`, and `tests/Hexalith.Folders.IntegrationTests/WorkspaceContentProcessWiringTests.cs` cover actual authority, retention, and change/remove replay and rejection. Extend the existing query, transport, processor, and SDK tests named by the parent checklist. Reconcile each entry with current evidence.
- [ ] `tests/Hexalith.Folders.AppHost.Tests/WorkspaceContentDurabilityAcceptanceTests.cs` completes the live matrix through process replacement.

**Acceptance Criteria:**

- Given current authority, when content is staged, recovered, read, or retired, then exact persistence, fencing, replay, and erasure meet the matrix after process replacement.
- Given denied, stale, malformed, incompatible, or unavailable input, when normal entry points execute, then declared responses decode and there is no unauthorized disclosure, partial append, or false success.

## Implementation Notes

- The parent checklist records the 40 source review patches and their verification. Current operational compaction drops the primary ledgers, and a regression confirms a later bound change folds across the compacted checkpoint.
- The implementation uses one complete verified stream fold for context reads, with exact-scope head checks around SDK body reads and reconciliation. These checks preserve the existing two-second query budget. Receipt-specific cleanup replaces the earlier head-based epoch and requires a fresh P7D interval for pending cleanup at migration.

## Spec Change Log

## Review Triage Log

## Verification

Use the README Debug/source properties and `run-with-temp` for disposable jobs. Run affected built test assemblies individually, including contract generation/parity and `WorkspaceContentProcessWiringTests`. Run `WorkspaceContentDurabilityAcceptanceTests` with `HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION=true` and confirm it executes without skips. Record the exact source and results in the parent checklist.

Focused Server (263), Client (447), Contracts (135), EventStore admission (23), and process wiring (1) passed with zero skips. Core (97) passed on the disposable FrontComposer candidate. The final pending conformance rerun passed all 21 tests. Contract and generated artifacts reproduced byte for byte.

The exact pinned AppHost build stops at the FrontComposer gate for the selected EventStore 5.7.1 catalog. The disposable candidate AppHost and Memories builds passed. Their last two runs stopped before content assertions on Dapr Redis initialization and Aspire startup cancellation. The restart and post-restart assertions remain pending. See the [parent verification record](spec-12-3-durable-workspace-file-content-store-and-content-read-source.md#follow-up-reconciliation-against-main-2026-11-29) for commands and runtime outcomes.

The focused gate reproduction exited 1 at `references/Hexalith.FrontComposer/Directory.Build.targets:88` with “FrontComposer has no qualification for the selected catalog's EventStore version '5.7.1'.”

```sh
dotnet msbuild references/Hexalith.FrontComposer/src/Hexalith.FrontComposer.Contracts/Hexalith.FrontComposer.Contracts.csproj -t:ValidateFrontComposerEventStoreVersion -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.7.0 -nr:false
```
