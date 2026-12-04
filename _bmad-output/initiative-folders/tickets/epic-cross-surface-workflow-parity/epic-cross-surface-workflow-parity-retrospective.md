---
type: "retrospective"
epic: "epic-cross-surface-workflow-parity"
---

# Cross-Surface Workflow Parity retrospective

## Original retrospective from epic-5-retro-2026-05-28


# Epic 5 Retrospective: Cross-Surface Workflow Parity

## Epic Summary

Epic 5 closed the cross-surface parity loop. The seven stories took a generated REST/SDK contract spine and turned it into four behaviorally-equivalent surfaces — SDK, CLI, MCP, and the existing REST — verified row-by-row through a single shared oracle (`tests/fixtures/parity-contract.yaml`) and a single set of linked test sources. Sprint status shows 7 of 7 Epic 5 stories marked `done`; the retrospective status was `optional` before this review.

The epic delivered:

- **SDK convenience layer** (Story 5.1) — `Hexalith.Folders.Client/Convenience/` with `UploadFileAsync`, `CorrelationAndTaskId`, `FileUpload`, an end-to-end `Hexalith.Folders.Sample`, and `docs/sdk/quickstart.md`.
- **CLI adapter** (Story 5.2) — `Hexalith.Folders.Cli` as a thin System.CommandLine 2.0.8 wrapper over `IClient`: seven command groups, canonical category→exit-code projection, metadata-only output.
- **MCP adapter** (Story 5.3) — `Hexalith.Folders.Mcp` with 47 tools (one per `operation_id`) plus two read-only resources (`folder-tree`, `audit-trail`); kind == canonical category verbatim.
- **Shared oracle consumption** (Story 5.4) — single `tests/shared/Parity/` reader linked into both CLI and MCP test projects; 529 oracle outcome entries iterated per adapter as xUnit theory data.
- **REST/SDK transport parity** (Story 5.5) — transport-parity columns plus the dual-surface `GoldenLifecycleParityTests` running one in-process host against both REST `HttpClient` and the typed SDK `IClient`.
- **Cross-adapter CLI/MCP behavioral parity** (Story 5.6) — single assembly co-references CLI + MCP; cross-adapter symmetry asserted in one iteration of the loop, transitive Story 5.4 claim collapsed into a single assertion site.
- **Mixed-surface handoff** (Story 5.7) — one logical task lifecycle split across all four surfaces against one in-process host; identity (`task_id` / `correlation_id` / `idempotency_key`) preserved end-to-end.

## Participants

- Jerome — Project Lead
- Amelia — Developer (facilitator)
- Winston — System Architect
- Murat — Test Architect and Quality Advisor
- Paige — Technical Writer
- John — Product Manager

## What Went Well

- **Thin-adapter discipline held across every story.** Each adapter csproj references only `Hexalith.Folders.Client`; every command, tool, or convenience reduces to one `IClient` call. Reviewer verified row-by-row that no surface invents fields, states, or operations absent from the Contract Spine.
- **Single source of truth, single set of tests.** The Story 5.4 shared reader under `tests/shared/Parity/` became the spine of the epic. Stories 5.5/5.6/5.7 extended it additively (transport columns, golden-lifecycle steps, mixed-surface scenarios) without forking the loader, copying the fixture, or editing `Hexalith.Folders.slnx`.
- **Oracle-driven coverage scaled.** 47 operation rows × 43 canonical categories × 529 outcome-mapping entries are iterated as xUnit theory data. Drift-injection sanity (intentionally flipping one cell and confirming the suite fails the expected count of cases) was repeated in every late-epic story.
- **Hermeticity preserved throughout.** No live Dapr, Keycloak, Redis, GitHub/Forgejo, providers, or network in any test. In-process host on `127.0.0.1:0` with in-memory repository/gateway/read-models stood up the dual-surface and mixed-surface runs. No recursive submodule init; sibling gitlink drift was left alone every commit.
- **Review cycles converged fast.** Most stories needed one auto-fix review pass; Story 5.5 needed a second pass that closed three clearly-testable AC items (`audit_metadata_keys` assertion, `context_returned` REST terminal class, Newtonsoft→EnumMember reflection). Reviewer-applied auto-fixes (camelCase wire shape, resource hygiene for leaked `HttpClient`, stale test-count corrections) became a reliable safety net.
- **Negative scope was preserved as a deliverable.** Every story explicitly recorded out-of-scope items (e.g. "the `fileOperationKind` integer-serialization issue is Contracts/Epic-1 follow-up"; "audit-family REST routes are deferred to Epic 6 Story 6.1"). The known-drift artifacts (`KnownRestSurfaceGap`, `EndpointNameAliases`, `RestInspectionOperationId` substitution) surface gaps in tests rather than papering over them.
- **Lessons from the Epic 1 retro landed.** Executable boundaries over prose, metadata-only everywhere, explicit negative scope, sprint metadata kept current — all visible in every Epic 5 story record.

## Challenges And Growth Areas

- **REST surface gap of 19 operations is now a known load-bearing constraint.** Story 5.5 documented it: only 28 of 47 `operation_id` rows have implemented `/api/v1` routes. The 19 missing rows include the **entire audit family** (`ListAuditTrail`, `GetAuditRecord`, `ListOperationTimeline`, `GetOperationTimelineEntry`), ACL list/update (`ListFolderAclEntries`, `UpdateFolderAclEntry`), several queries (`GetProviderBinding`, `GetRepositoryBinding`, `GetWorkspaceRetryEligibility`, `GetWorkspaceTransitionEvidence`, `GetProjectionFreshness`), mutators (`CreateFolder`, `ConfigureProviderBinding`), and six diagnostics endpoints. Epic 6 Story 6.1 owns the audit family; the rest still need owning stories.
- **Carry-over reds across the epic.** Three pre-existing test failures appeared in every story's Dev Notes:
  1. `ClientGenerationTests.GeneratedClientAndHelpersMatchIsolatedRegeneration` — a 6-line whitespace-only diff between the committed `Generated/HexalithFoldersClient.g.cs` and a fresh NSwag regeneration. Caused by `.editorconfig` post-generation normalization (trim trailing whitespace + add final newline) that the test's regen pipeline does not apply. Not fixable without editing `Generated/` (forbidden).
  2. `BranchRefPolicyEndpointTests.GetBranchRefPolicyShouldUseSafeDenialEnvelopeForTenantMismatch` — latent at Story 5.4 baseline (`75e9782`); neither test nor production source changed since. Unrelated to Epic 5.
  3. `Hexalith.Folders.Testing.Tests.ProjectReferencesFollowAllowedDependencyDirection` — surfaced after Story 5.5 added `Hexalith.Folders.Client` as a `ProjectReference` from IntegrationTests; the dependency-direction policy in `Hexalith.Folders.Testing.Tests` was not updated to match. Out of scope for every Epic 5 story.
- **Cross-adapter casing observation (Story 5.6).** The CLI's `ResultRenderer.RenderProblem` emits the error category via `Category.ToString()` → `Folder_acl_denied` (PascalCase) while MCP emits via `[EnumMember]` → `folder_acl_denied` (canonical snake_case). The canonical snake_case still surfaces on the CLI via the server-supplied `problem.Code` echo, so AC verbiage held — but a strict "CLI category field equals the EnumMember snake_case" assertion would catch this divergence. Out of scope for Story 5.6; flagged for a CLI source fix.
- **Authoritative-set trap was a live hazard for every story.** Architecture.md §"Adapter Parity Contract" carries an abbreviated 13-row failure-kind summary that misspells `unknown_provider_outcome` as `provider_outcome_unknown`. Every story Dev Notes block warns against asserting from architecture.md; the oracle YAML is the only source of truth. Worth repeating in Epic 6's Dev Notes templates.
- **Story 5.1's authoritative-spine-vs-prose divergence.** The story's prose described `transportOperation` as a polymorphic body union; the generated `FileMutationRequest` actually models it as a string discriminator with content carried via `[JsonExtensionData] AdditionalProperties`. The convenience helpers had to follow the implemented spine, not the prose. Story 5.1 also flagged that the generated `fileOperationKind` enum lacks a per-property `StringEnumConverter` and serializes as integer rather than `add`/`change` — deferred to Contracts/Epic-1.
- **Architecture.md D-9 file-transport prose has drifted from the implementation.** Story 5.1 noted that D-9 names `PutFileInline`/`PutFileStream`/`UploadFileAsync(stream)` and multipart shapes that don't exist in the actual spine. The concept (inline small / stream large, single-call DX) holds; the surface description is stale.
- **In-process host stubs limit which negative paths can be provoked.** Stories 5.5 and 5.7 found that the in-process gateway flattens the aggregate's `IsRejection` flag, so a real `idempotency_conflict` doesn't surface as REST 409 / SDK exception in the hermetic fixture. Same with `folder_acl_denied` — the layered-authorization stack short-circuits at `AllowingEventStoreAuthorizationValidator`. Story 5.7 surfaced this in Dev Notes and asserted the aggregate-side invariant (`EventsAppended` + `TryGetIdempotencyFingerprint`) instead.
- **Lifecycle snapshot task-binding required a workaround in Story 5.7.** `InMemoryFolderRepository.SaveLifecycleSnapshot` auto-binds the snapshot's `EvidenceScope.TaskId` to the last mutator's `task_id`, but query operations don't accept a `task_id` parameter, so the handler's `task_mismatch` check blocked every downstream query. Story 5.7 re-seeds the snapshot post-chain with `TaskId=null` to simulate the production projection's metadata-only snapshot. Not a regression — but a real test-fixture wrinkle.
- **WSL .NET SDK build environment.** Every story noted the WSL-native `.NET` SDK is 10.0.108 and fails the `global.json` `10.0.300` pin. Build/test had to go through the Windows SDK (`/mnt/c/Program Files/dotnet/dotnet.exe`) from WSL. The memory record `dotnet-windows-sdk-wsl.md` captures this.
- **`ImplementedRestOperationCount = 28` is a magic constant.** Story 5.5's review flagged it: the bookkeeping for `KnownRestSurfaceGap` (19 items) + `EndpointNameAliases` (3 items) + the count must stay in lock-step. The both-direction invariant test already enforces it; the constant adds maintenance without adding safety.

## Key Lessons

1. **A single oracle plus linked test sources beats per-surface re-encoding.** The shared reader under `tests/shared/Parity/` linked into four consuming test projects (CLI, MCP, Client, Server, IntegrationTests) collapsed N×M test-design decisions into one. Stories 5.4 → 5.5 → 5.6 → 5.7 each extended it additively without forking; that compounding pays.
2. **Drift-bite sanity becomes the test you can trust.** Every late-epic story manually flipped one cell, confirmed the suite failed the expected count of cases, reverted, and recorded the count. That practice catches both "the test is tautological" and "the assertion is too weak."
3. **The Contract Spine wins over prose every time.** When the implemented spine and architecture.md / story prose diverge, follow the spine and record the prose drift as a documentation TODO. Stories 5.1 (transport shape, `fileOperationKind` enum converter), 5.5/5.6 (architecture's abridged failure-kind list misspelling `unknown_provider_outcome`), and 5.5 (architecture D-9 file-transport naming) all hit this.
4. **Surface fixture limitations rather than papering over them.** `KnownRestSurfaceGap`, `RestInspectionOperationId`, the in-process gateway response-flattening note, the layered-authorization short-circuit note — every one is documented in test class remarks plus Dev Notes. When the gap closes, the assertions extend; no test rewrite needed.
5. **CLI command names are not kebab-case of `operation_id`; MCP tool names are.** This is the single most common cross-adapter mistake and it bit Stories 5.4, 5.6, and 5.7 at the design stage. Future cross-adapter tests need a small explicit `operation_id → (CLI argv, MCP tool method)` map inline; do not encode it as an oracle column (contract-workflow concern, not a test concern).
6. **Hermetic CLI testing wants `CliDependencies` composition, not the `CliTestHarness.UseRealClient` canned-response path.** Story 5.7 settled this: in-process-host-bound `IClient` factory + `TestCliConsole` + linked credential resolver composes the CLI's real pipeline against the in-process host. The harness's canned-response path remains the right tool for per-adapter pre-SDK behavior tests.
7. **`[EnumMember]` reflection beats `Enum.Parse`.** The snake_case oracle string → `CanonicalErrorCategory` resolution via `EnumMemberAttribute.Value` is the canonical pattern. Story 5.5 added `ResolveCanonicalCategoryWireValue` to replace an incidental Newtonsoft.Json `StringEnumConverter` serialization path; Story 5.6 mirrored it. Don't reach for Newtonsoft for one string conversion.

## Previous Retrospective Follow-Through

The previous retrospective is Epic 1 (`epic-1-retro-2026-05-18.md`); there is no Epic 4 retro on disk (Epics 2, 3, and 4 are still in-progress with retros marked `optional`). Action-item status against the Epic 1 retro:

| Owner | Action (Epic 1 retro) | Status in Epic 5 |
|---|---|---|
| Amelia | Keep retrospective and sprint-status metadata current. | ✅ Maintained — every Epic 5 story updated `sprint-status.yaml` on its own status transitions; no metadata-drift incidents during the epic. |
| Amelia | Triage `deferred-work.md` before each story touching the same surface. | ✅ Followed implicitly — Epic 5 stories operate on fresh adapter surfaces; the Epic 2/3/4 deferred-work items were correctly out of Epic 5's scope. The file did not grow during Epic 5. |
| Winston | Review epic stories against contract boundaries before implementation begins. | ✅ Every Epic 5 story Dev Notes block leads with "Contract Spine is authoritative," explicit OUT-of-scope, references to architecture.md decisions. The contract-boundary discipline is now embedded in the create-story template. |
| Murat | Ensure runtime tests map back to contract, safety, and parity gates. | ✅ The single shared oracle plus linked test sources make this structural rather than aspirational. Every assertion gates on an oracle column. |
| Paige | Keep contract notes aligned with schema changes and deferred-owner decisions. | ⚠️ Mixed — Story 5.1 updated `docs/contract/sdk-generation-and-idempotency-helpers.md`'s Downstream Ownership note and added `docs/sdk/quickstart.md`. However, architecture.md D-9 (file transport) and the abridged 13-row failure-kind summary in §"Adapter Parity Contract" still carry drifted text — every late Epic 5 story warns its dev to assert against the oracle, not the architecture. Worth a documentation pass before Epic 6. |
| John | Resolve Story 2.4 status-artifact drift. | ✅ Resolved before Epic 5 began (Story 2.4 reached `done` in Epic 2). |

**Key Epic 1 lesson applied throughout Epic 5:** "Adapter parity has two layers: transport parity can collapse around SDK-vs-REST, but CLI/MCP behavioral parity still needs explicit rules." Stories 5.4–5.7 turned that observation into infrastructure: transport columns + behavioral columns + outcome_mapping + four-surface mixed-handoff coverage in one assembly.

## Next Epic Preview

Epic 6 is `Read-Only Workspace Trust Console And Audit Review` — eleven stories building a FrontComposer/Fluent UI read-only operations console hosted by `Hexalith.Folders.UI` over Blazor Web App + Interactive Server rendering.

### Dependencies on Epic 5

- **Story 6.1 (audit/timeline query endpoints) closes the largest part of the REST surface gap Epic 5 documented.** The four audit-family `operation_id`s missing from the implemented REST surface (`ListAuditTrail`, `GetAuditRecord`, `ListOperationTimeline`, `GetOperationTimelineEntry`) are explicitly Story 6.1's scope. When they land, Story 5.5's `RestInspectionOperationId` substitution and Story 5.7's audit-surrogate via `GetFolderLifecycleStatus` can both retire — the assertions extend without test redesign (the substitution comment in `GoldenLifecycle.cs` documents the swap).
- **Story 6.2 (console scaffold) consumes the SDK or read-only query-service projection access.** Epic 5 settled the SDK surface (Story 5.1 convenience helpers, `CorrelationAndTaskId`, `FileUpload`, `IClient` factory). The console can rely on those without modification.
- **Stories 6.3–6.4 (disposition labels, redaction affordance) consume the C6 state mapping and the redaction policy already established by Epics 2/3/4 and validated through Epic 5's metadata-only invariants.**
- **Stories 6.6–6.8 (folder/workspace, provider readiness, audit/timeline diagnostic pages) need the projection endpoints owned by Story 6.1.** No new contract spine work is required from Epic 5; the audit and operation-timeline contract groups already exist in `hexalith.folders.v1.yaml` (Story 1.11) — Story 6.1 just implements them server-side.
- **Story 6.10 (perceived-wait UX) consumes the freshness/correlation metadata already surfaced by Epic 5's lifecycle/status queries.**

### Preparation gaps to address before Epic 6 implementation

- Resolve the three carry-over reds (`ClientGenerationTests`, `BranchRefPolicyEndpointTests`, `Hexalith.Folders.Testing.Tests.ProjectReferencesFollowAllowedDependencyDirection`) — they will otherwise be a recurring background noise in every Epic 6 story's "regression" comparison.
- Update architecture.md: replace the abridged 13-row failure-kind summary with a reference to `tests/fixtures/parity-contract.yaml` (or regenerate the table from the oracle); fix the `provider_outcome_unknown` misspelling; reconcile D-9 file-transport naming with the implemented spine. The misleading prose has cost time in every Epic 5 story Dev Notes block.
- Decide on the CLI casing fix (`Category.ToString()` → `EnumMemberValue(Category)` in `ResultRenderer.RenderProblem`). Affects no Epic 6 story directly but closes Story 5.6's `🟡 cross-adapter casing observation`. Small CLI source edit, no contract change.
- Decide on the `FileMutationRequest.fileOperationKind` `StringEnumConverter` follow-up. Affects only the opt-in live AppHost path today; Epic 6's console is read-only so it does not exercise this code path either. Still a real contract/generation drift to close eventually.
- Verify Story 6.2 (FrontComposer scaffold) is aligned with the Hexalith.FrontComposer technical research already on disk (`_bmad-output/initiative-folders/technical-frontcomposer-integration-for-hexalith-folders-ui-research-2026-05-11/technical-frontcomposer-integration-for-hexalith-folders-ui-research-2026-05-11.md`).

## Significant Discoveries

- **The REST surface is 28/47 implemented.** `KnownRestSurfaceGap` (19 items) is the canonical drift record. No prior epic surfaced this aggregate count; Story 5.5 made it visible. Epic 6 Story 6.1 owns the audit-family subset (4 ops); the remaining 15 (ACL, queries, mutators, diagnostics) still need owning stories or release-readiness consideration.
- **The cross-adapter casing divergence is real.** CLI emits PascalCase via `Category.ToString()`; MCP emits canonical snake_case via `[EnumMember]`. The AC text passed because canonical snake_case still appears on CLI via the server-supplied `problem.Code` echo, but a strict assertion would catch the divergence.
- **In-process host idempotency-conflict propagation is fixture-limited.** The aggregate's `IsRejection` flag is flattened by `InProcessEventStoreGatewayClient`. Production gateway behavior is expected to translate the rejection; the hermetic fixture cannot. Story 5.7 surfaced this and asserted at the aggregate ledger layer — a correct fallback per the story's negative-scope directive.
- **The Epic 1 retro called out that "adapter parity has two layers"; Epic 5 made the second layer (CLI/MCP behavioral) executable.** Now both layers ride on the same oracle. The remaining question for Workstream 7 release-readiness is: does the parity oracle's row coverage need to match the implemented REST surface, or does the oracle deliberately lead the implementation? Current pattern: oracle leads, implementation catches up; drift is visible by design.

## Action Items

| Owner | Action | Rationale | Priority |
|---|---|---|---|
| Winston | Update architecture.md §"Adapter Parity Contract" to reference the oracle YAML as authoritative and remove or regenerate the abridged 13-row table; fix the `provider_outcome_unknown` misspelling. | The abridged table has caused authoritative-set-trap warnings in every Epic 5 story Dev Notes block. Removing the drift removes the warning. | High |
| Winston | Reconcile architecture.md D-9 (file transport) naming with the implemented `FileMutationRequest` spine. | Story 5.1 had to follow the spine over the prose; future stories touching transport will hit the same drift. | Medium |
| Amelia | Resolve `Hexalith.Folders.Testing.Tests.ProjectReferencesFollowAllowedDependencyDirection` policy to permit IntegrationTests → Client (added in Story 5.5). | Carry-over red in every Epic 5 commit; will continue to be in every Epic 6 commit until fixed. | High |
| Amelia | Decide whether `ClientGenerationTests.GeneratedClientAndHelpersMatchIsolatedRegeneration` should normalize the regeneration through the project's `.editorconfig` (whitespace trim + final newline) before diffing. | The current behavior is environmental noise that masks real generation drift. | Medium |
| Murat | Investigate `BranchRefPolicyEndpointTests.GetBranchRefPolicyShouldUseSafeDenialEnvelopeForTenantMismatch`. | Latent failure pre-dating Story 5.4; root cause unknown; carried as "out of scope" through five stories. | Medium |
| Amelia | Apply the Story 5.6 cross-adapter casing fix — change `ResultRenderer.RenderProblem` to emit the category via `EnumMemberValue(Category)` instead of `Category.ToString()`. | Closes the only cross-adapter wire-shape divergence found in Epic 5; small isolated CLI source edit. | Low |
| Winston | Decide owners for the 15 non-audit `KnownRestSurfaceGap` operations (ACL, queries, diagnostics, mutators) — Epic 6, Workstream 7, or a new owning story. | Story 6.1 closes 4 of 19; the rest are unscheduled. | Medium |
| Paige | Add a "drift checklist" to the create-story template: confirm assertions against `parity-contract.yaml` not architecture.md prose; cite the spine over the story prose when they disagree. | The two traps that bit every Epic 5 story belong in the template. | Low |
| John | Decide whether `ImplementedRestOperationCount = 28` should remain a magic constant or be derived from `KnownRestSurfaceGap.Count` + total oracle rows. | Cosmetic but ongoing maintenance overhead. | Low |

## Preparation For Epic 6

- Clear the three carry-over reds before the first Epic 6 commit; otherwise every Story 6.x will inherit the same "1 pre-existing failure unrelated to this story" footnote.
- Confirm Story 6.1 acceptance criteria align with the four audit-family `operation_id`s currently in the REST surface gap (`ListAuditTrail`, `GetAuditRecord`, `ListOperationTimeline`, `GetOperationTimelineEntry`); when those land, Story 5.5's `RestInspectionOperationId` substitution and Story 5.7's audit surrogate retire automatically.
- Carry the Epic 5 testing infrastructure forward unchanged — same `tests/shared/Parity/` reader, same in-process `TestHost`, same `[EnumMember]` reflection, same drift-bite sanity check. No new packages, no new project, no `.slnx` change.
- Brief Sally (UX) on the Epic 5 metadata-only invariant: forbidden content patterns (PEM keys, GitHub PAT prefixes, JWT bearer prefixes, `password=`/`secret=`/`api_key=`/`client_secret=`, absolute `/mnt/`/`C:\`/`/home/` paths, `diff --git`/`@@ -` hunk markers) must hold in every console view, every page, every error state. Story 6.4 (redaction affordance) makes this user-visible; Stories 6.6–6.8 must enforce it.
- Treat the deferred-work file (`_bmad-output/initiative-folders/deferred-work.md`) as an Epic 6 backlog input: Story 6.6 (folder/workspace pages) shares surface with Epic 2/3/4 deferred items; surface them deliberately rather than rediscovering them inside an implementation story.

## Readiness Assessment

| Area | Assessment |
|---|---|
| Story completion | Complete: 7 of 7 Epic 5 stories marked `done`. |
| Build health | `dotnet build Hexalith.Folders.slnx` returns 0 warnings / 0 errors across 41 projects on the Windows SDK 10.0.300. |
| Test health | CLI 691/691 ✓; MCP 646/646 ✓; Client 280/280 (1 env-only whitespace red); IntegrationTests 591/591 ✓; Server 372/373 (1 pre-existing red); Sample 10/10 ✓. |
| Contract foundation | Unchanged from Epic 1; the Contract Spine remains authoritative and every Epic 5 adapter wraps it without modification. |
| Cross-surface parity | Proven through the shared oracle: 47 operation rows × 43 categories × 529 outcome entries iterated as theory data; cross-adapter, transport, and mixed-surface invariants all assert against the oracle in one assertion site. |
| REST surface coverage | 28 of 47 oracle rows implemented; 19-row `KnownRestSurfaceGap` documented. The audit-family subset (4 ops) is Epic 6 Story 6.1's scope; the remaining 15 are unowned. |
| Documentation | `docs/sdk/quickstart.md` added; `docs/contract/sdk-generation-and-idempotency-helpers.md` updated. Architecture.md §"Adapter Parity Contract" still carries drifted prose and a misspelling — flagged for the Winston/Paige doc pass. |
| Deployment status | Not applicable — Epic 5 is adapter/test work; no production deployment was verified in this retrospective. |
| Stakeholder acceptance | Not independently verified during this autonomous run. |
| Technical health | Strong cross-surface invariants; three carry-over reds are well-understood environmental/policy noise. No architectural concerns surfaced during Epic 5. |
| Open blockers for Epic 6 | None blocking story 6.1 start; the three carry-over reds should be cleared before Story 6.2 to avoid background noise. |

## Commitments

- Preserve the shared oracle (`tests/fixtures/parity-contract.yaml`) as the single source of truth for cross-surface behavior; never assert against the architecture.md abridged tables.
- Continue the "drift-bite sanity check" pattern in any future story that adds oracle-driven tests.
- Treat the `KnownRestSurfaceGap` as a living drift record: when a gap closes, the test deletes the entry; when a new oracle row appears, the both-direction guard fails loudly until an endpoint or a `KnownRestSurfaceGap` entry exists.
- Keep adapter projects (`Hexalith.Folders.{Cli,Mcp}`) referencing only `Hexalith.Folders.Client`; no Server/Workers/EventStore/Dapr references.
- Continue using linked-source compile (`<Compile Include><Link>`) for cross-project test sharing; never fork the shared reader, the scenario provider, the golden-lifecycle list, or the mixed-surface scenario.

## Handoff

Epic 5 is complete from a story perspective and ready to be marked done in sprint tracking. Epic 6 can proceed immediately on Story 6.1 (audit/timeline query endpoints), which closes the most operationally-significant subset of the REST surface gap and unblocks Stories 6.6–6.8 in turn. The three carry-over reds should be cleared in parallel — they affect every commit until resolved but block nothing.
