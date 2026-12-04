---
ticket: 14
status: "done"
type: "feature"
---

# Story 1.14 · Wire Contract Spine Drift and Generated-Client CI Gates

## Intent

CI to detect Contract Spine and generated-client drift.

## Canonical acceptance criteria

**Given** a pull request that changes a public operation or schema
**When** contract CI runs
**Then** server-emitted OpenAPI is compared with the authoritative Spine and the parity fixture is validated against its schema
**And** any mismatch fails with the affected operation or schema path.

**Given** the previous released spine and current spine
**When** symmetric drift detection runs
**Then** additions, changes, and removals are identified
**And** a removal without an approved version/deprecation record fails.

**Given** generated SDK output is tracked
**When** CI regenerates it
**Then** `git diff --exit-code` reports no difference
**And** hand edits or stale generated files fail the gate.

## Lifecycle provenance

- Tracker status: `done`
- Manifest lifecycle snapshot: `done`
- Manifest execution authorization: `completed`
- Finishing a linked correction is not completion of this story. This plan migration does not authorize or certify work.

## Requirement trace

- R1 (FR1) — see the canonical criteria and original evidence below.
- R2 (FR2) — see the canonical criteria and original evidence below.
- R3 (FR3) — see the canonical criteria and original evidence below.
- R7 (FR43) — see the canonical criteria and original evidence below.
- R8 (FR44) — see the canonical criteria and original evidence below.
- R11 (FR47) — see the canonical criteria and original evidence below.
- R14 (FR50) — see the canonical criteria and original evidence below.
- R15 (FR51) — see the canonical criteria and original evidence below.

## Original build record

- Source artifact: `1-14-wire-contract-spine-drift-and-generated-client-ci-gates.md`
- Historical build record status: `not recorded`

# Story 1.14: Wire Contract Spine drift and generated-client CI gates

Status: done

Created: 2026-05-13

## Story

As a maintainer,
I want contract drift and generated-client consistency gates wired into CI,
so that surface divergence fails before feature implementation can depend on it.

## Acceptance Criteria

1. Given the Contract Spine, generated SDK client, and C13 parity oracle exist or are explicitly reference-pending, when CI runs, then it executes server-vs-spine validation, symmetric drift detection, NSwag generated-client golden-file consistency, and parity-oracle schema validation as blocking gates.
2. Given a server-emitted OpenAPI artifact is available from the existing server/test surface, when the server-vs-spine gate runs, then it compares that artifact against `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml` using deterministic normalization and fails on public contract drift unless the story records a bounded reference-pending blocker.
3. Given `tests/fixtures/previous-spine.yaml` is the symmetric drift baseline, when the drift gate runs, then removed operations, changed operation IDs, changed mutating/read classifications, changed required headers, changed canonical error categories, or changed parity metadata fail unless an approved deprecation entry exists in the baseline.
4. Given Story 1.12 owns NSwag client generation, when the generated-client gate runs, then CI re-runs the checked-in generation command and fails if `src/Hexalith.Folders.Client/Generated/` or generated idempotency-helper artifacts differ from the committed output.
5. Given Story 1.13 owns the C13 parity oracle, when the parity gate runs, then CI validates `tests/fixtures/parity-contract.yaml` against `tests/fixtures/parity-contract.schema.json` before any SDK, REST, CLI, or MCP parity tests consume it.
6. Given parity rows must cover the Contract Spine, when CI runs, then it verifies every current OpenAPI operation appears exactly once in the generated parity oracle and every row points to an existing operation ID.
7. Given generated artifacts must be deterministic, when CI re-runs spine normalization, SDK generation, and parity generation, then repeated runs on the same inputs are byte-stable after documented normalization and do not depend on timestamps, machine-local paths, runner paths, network state, or mutable environment data.
8. Given GitHub Actions is the architecture-selected CI/CD mechanism, when workflow files are added or changed, then they use the repository's checked-in `global.json`, central package management, root-level submodule policy, and explicit command steps that can also be run locally.
9. Given this story wires Contract Spine and generated-client gates only, when implementation is complete, then it does not add runtime REST handlers, EventStore commands, domain aggregate behavior, provider adapters, Git or filesystem side effects outside deterministic generation, CLI commands, MCP tools, UI pages, safety-invariant gates, exit-criteria gates, release publishing, live provider drift jobs, or nested-submodule initialization.
10. Given active Story 1.10 contract work may be dirty, when implementation starts, then the developer inspects the current OpenAPI, contract docs, Story 1.10 through Story 1.13 artifacts, and existing tests before assuming operation inventory, generated-client paths, parity row shape, or drift baseline contents.
11. Given CI diagnostics are visible outside the local developer machine, when a gate fails, then logs include only safe provenance such as operation IDs, schema pointers, repository-relative paths, normalized content hashes, and gate names; they must not include file contents, diffs, provider tokens, credential material, raw provider payloads, generated context payloads, local absolute paths, production URLs, tenant data, or unauthorized resource hints.
12. Given downstream implementation may find missing server OpenAPI emission, missing NSwag outputs, missing parity oracle output, or an uninitialized previous-spine baseline, when a prerequisite is absent, then this story records exact prerequisite drift and fails closed instead of inventing partial public API, SDK, or parity semantics.
13. Given `tests/fixtures/previous-spine.yaml` may still contain the synthetic placeholder `operations: []`, when the symmetric drift gate runs before an approved prior-spine baseline exists, then it reports `prerequisite-drift` for `tests/fixtures/previous-spine.yaml` and fails closed before treating the placeholder as an accepted no-operation baseline.
14. Given server-vs-spine validation must not compare the Contract Spine to itself, when the gate is implemented, then it uses a repository-local server-emitted OpenAPI artifact or explicitly configured generation command as the server source; if no offline server source exists without Aspire, Dapr, credentials, live providers, or nested submodules, it reports `prerequisite-drift` and fails closed.
15. Given generated outputs must be stable across developer machines and CI runners, when NSwag, spine normalization, or parity generation is invoked, then the implementation pins the command, working directory, tool/config path, version source, output paths, line-ending normalization, and timestamp/banner handling used for deterministic comparison.
16. Given maintainers need actionable CI failures, when any contract/generated-artifact gate fails, then it emits one of the bounded categories `contract-spine-drift`, `server-spine-mismatch`, `previous-spine-drift`, `generated-client-drift`, `parity-oracle-mismatch`, `generation-nondeterminism`, or `prerequisite-drift` with repository-relative path, operation/schema identifier when available, gate name, and remediation hint.
17. Given CI validation must be non-mutating by default, when generated-client, normalization, or parity checks run in validation mode, then they write to an isolated deterministic comparison location or explicitly documented check mode and leave tracked generated outputs unchanged unless a separate developer refresh command is intentionally invoked.
18. Given server OpenAPI source authority must be unambiguous, when the server-vs-spine gate resolves its server source, then zero, multiple, or self-referential sources fail as `prerequisite-drift` instead of selecting a source by path ordering or comparing the Contract Spine to itself.
19. Given symmetric drift may allow approved removals only with evidence, when a deprecation entry is evaluated, then the gate accepts only metadata-only evidence that identifies the prior operation ID, replacement or retirement rationale, approval reference, effective version/date, and repository-relative source of the approval; missing or dangling evidence fails as `previous-spine-drift`.
20. Given GitHub Actions annotations, uploaded artifacts, and job summaries can be retained outside console logs, when gates report failures, then those surfaces follow the same metadata-only diagnostic rules and must not publish raw diffs, file contents, generated client bodies, tenant data, local absolute paths, provider payloads, tokens, credentials, or production URLs.

## Tasks / Subtasks

- [x] Confirm CI gate prerequisites and current artifact ownership. (AC: 1, 8, 10, 12)
  - [x] Inspect `.github/workflows/`; if it is still absent, create the first workflow file only for this story's contract/generated-artifact gates and do not add unrelated release or security workflows.
  - [x] Inspect `global.json`, `Directory.Packages.props`, `Hexalith.Folders.slnx`, and `tests/README.md` for the current restore/build/test lane.
  - [x] Inspect `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml` and `src/Hexalith.Folders.Contracts/openapi/extensions/hexalith-extension-vocabulary.yaml`.
  - [x] Inspect Story 1.10 through Story 1.13 artifacts before assuming generated-client paths, parity-oracle commands, or operation inventory.
  - [x] Inspect `tests/fixtures/previous-spine.yaml`, `tests/fixtures/parity-contract.schema.json`, and `tests/fixtures/parity-contract.yaml` if present.
  - [x] Treat absent generated SDK output, absent parity oracle output, absent server OpenAPI emission, or placeholder-only previous-spine content as prerequisite drift unless the implemented gate can fail closed with a clear developer message.
  - [x] Build a prerequisite matrix covering the current Contract Spine, single non-self server OpenAPI source, previous-spine baseline and deprecation-evidence source, Story 1.12 generated-client output and NSwag config/version, Story 1.13 parity oracle output and schema, validation-vs-refresh command modes, workflow file, and local gate command entry point.
  - [x] Do not initialize or update nested submodules. If submodules are needed for local validation, initialize only the root-level modules listed in `AGENTS.md`.
- [x] Wire the GitHub Actions contract/generated-artifact workflow. (AC: 1, 7, 8, 9, 11)
  - [x] Add or update `.github/workflows/ci.yml` or a focused `.github/workflows/contract-spine.yml` following existing Hexalith naming if present.
  - [x] Use `actions/checkout` and `actions/setup-dotnet` with pinned major versions current at implementation time, and configure setup from the repository `global.json` rather than an implicit runner SDK.
  - [x] Run from the repository root with explicit commands: `dotnet restore Hexalith.Folders.slnx`, `dotnet build Hexalith.Folders.slnx`, and focused contract/generated-artifact test commands.
  - [x] Keep NuGet caching optional and deterministic. If caching is enabled through `setup-dotnet`, require lock-file support or document why caching is deferred; do not introduce cache keys that contain tenant data, absolute paths, or mutable timestamps.
  - [x] Keep all workflow diagnostics, annotations, job summaries, and uploaded artifacts repository-relative and metadata-only; do not upload raw diffs or generated file contents as evidence.
  - [x] Do not add release publishing, package signing, live provider drift, Dapr policy conformance, redaction sentinel, cache-key tenant-prefix, C6 matrix, exit-criteria, or safety-invariant jobs in this story.
- [x] Add or wire local gate commands that CI can call. (AC: 1, 2, 3, 4, 5, 6, 7, 12)
  - [x] Prefer repository scripts or focused test entry points that developers can run locally before pushing.
  - [x] For server-vs-spine validation, compare normalized server-emitted OpenAPI against the Contract Spine. If server emission does not exist yet, if more than one server source is plausible, or if the only source is the Contract Spine itself, add a fail-closed placeholder test or script with an explicit prerequisite-drift diagnostic rather than mocking success.
  - [x] For symmetric drift detection, compare current Contract Spine operations against `tests/fixtures/previous-spine.yaml` and fail removed or incompatible operations without approved deprecation evidence.
  - [x] If `previous-spine.yaml` still has placeholder `operations: []`, fail closed as `prerequisite-drift` and do not treat the empty operation set as an approved public baseline.
  - [x] Validate approved deprecation evidence as metadata only: prior operation ID, replacement or retirement rationale, approval reference, effective version/date, and repository-relative approval source.
  - [x] For NSwag golden-file consistency, re-run the Story 1.12 generation command and fail when generated output has a diff. Use `git diff --exit-code` only against generated-client/helper paths owned by Story 1.12.
  - [x] Run generated-client and parity validation in non-mutating check mode or an isolated deterministic comparison directory; keep developer refresh commands separate and documented.
  - [x] Pin deterministic generation inputs for NSwag and parity checks: command, working directory, tool/config path, version source, output paths, line endings, and timestamp/banner handling.
  - [x] For parity schema validation, validate `tests/fixtures/parity-contract.yaml` against `tests/fixtures/parity-contract.schema.json` before parity tests consume rows.
  - [x] For parity completeness, assert every current OpenAPI operation appears once and only once in `parity-contract.yaml`.
  - [x] If any Story 1.12 or Story 1.13 command is not yet implemented, record the exact missing command/path and make the gate fail closed with a targeted message.
- [x] Add focused tests for gate behavior. (AC: 2, 3, 4, 5, 6, 7, 11, 12)
  - [x] Add tests under the most appropriate existing project, likely `tests/Hexalith.Folders.Contracts.Tests/OpenApi/` for OpenAPI/parity drift gates and `tests/Hexalith.Folders.Client.Tests/` for generated-client golden-file checks.
  - [x] Verify server-vs-spine comparison fails on operation ID drift, path/method drift, required header drift, Problem Details category drift, and extension metadata drift.
  - [x] Verify symmetric drift fails for removed operations, renamed operation IDs, changed mutating/read classification, and missing deprecation evidence.
  - [x] Verify generated-client golden-file detection fails on stale generated output and ignores only explicitly documented normalization artifacts.
  - [x] Verify parity schema validation fails on missing required row fields, unknown adapter names, unknown canonical error categories, duplicate operations, and rows for non-existent operation IDs.
  - [x] Verify ambiguous server OpenAPI source discovery, self-referential server source configuration, dangling deprecation evidence, and invalid approval metadata fail with bounded categories.
  - [x] Verify placeholder baselines, missing server OpenAPI sources, malformed spines, stale generated clients, stale parity oracle rows, additive-only changes, breaking changes, reorder-only changes, metadata-only changes, and redacted-diagnostic cases.
  - [x] Verify repeated gate execution is deterministic and does not rewrite files unless the developer intentionally runs a generation command.
  - [x] Verify failure diagnostics, GitHub annotations, job summaries, and uploaded artifacts do not include raw payloads, file contents, diffs, generated client bodies, tokens, credentials, local absolute paths, production URLs, tenant seed values, or unauthorized resource hints.
- [x] Document developer and CI usage. (AC: 1, 7, 8, 11, 12)
  - [x] Add or update focused documentation, such as `docs/contract/contract-spine-ci-gates.md`, with local commands, CI job names, owned inputs, owned outputs, and expected failure categories.
  - [x] Document the bounded failure categories: `contract-spine-drift`, `server-spine-mismatch`, `previous-spine-drift`, `generated-client-drift`, `parity-oracle-mismatch`, `generation-nondeterminism`, and `prerequisite-drift`.
  - [x] Document one local gate command block that mirrors the GitHub Actions steps and states the offline prerequisites; it must not require Aspire, Dapr, credentials, live providers, or nested submodules.
  - [x] Document validation-mode commands separately from refresh commands, including which commands must leave tracked generated output unchanged.
  - [x] Document how to refresh generated SDK output and parity oracle output without hand-editing generated files or parity rows.
  - [x] Document how `previous-spine.yaml` is updated only when a new public baseline is approved, and how deprecation evidence is recorded.
  - [x] Document prerequisite drift separately from test failure so developers know whether to run Story 1.12, Story 1.13, server OpenAPI work, or baseline approval work next.
  - [x] Document that Stories 1.15 and 1.16 own safety invariant, exit-criteria, and parity-completeness release gates that are outside this story.
- [x] Run verification. (AC: 1, 5, 7, 8, 9, 11)
  - [x] Run the focused gate tests added or changed by this story.
  - [x] Run the workflow-equivalent local commands from the repository root.
  - [x] Run `dotnet build Hexalith.Folders.slnx` if active Story 1.10 work and prerequisite drift allow it; if blocked, record the exact blocker.
  - [x] Confirm no nested submodules were initialized and no unrelated active Story 1.10 files were modified.
  - [x] Confirm generated artifacts are either unchanged after validation or intentionally regenerated by their owner commands with deterministic diffs.

## Dev Notes

### Scope Boundaries

- This story wires CI and local gate entry points for Contract Spine drift, generated-client golden-file consistency, symmetric drift, and parity schema validation.
- Allowed implementation areas are:

```text
.github/workflows/
tests/Hexalith.Folders.Contracts.Tests/OpenApi/
tests/Hexalith.Folders.Client.Tests/
tests/tools/
docs/contract/contract-spine-ci-gates.md
tests/fixtures/previous-spine.yaml
tests/fixtures/parity-contract.yaml
```

- Equivalent file names are acceptable when they preserve the same ownership boundaries.
- `tests/fixtures/previous-spine.yaml` may be updated only as an approved baseline or deprecation-evidence artifact. Do not add partial public API semantics as a shortcut.
- `tests/fixtures/parity-contract.yaml` may be regenerated only through the Story 1.13 oracle command. Do not hand-author parity rows in this story.
- Generated SDK output may be regenerated only through the Story 1.12 generation command. Do not manually edit files under `src/Hexalith.Folders.Client/Generated/`.
- Do not implement server runtime behavior, EventStore commands, domain aggregates, provider adapters, CLI commands, MCP tools, UI pages, safety-invariant gates, exit-criteria gates, release publishing, live provider drift jobs, or repair automation.

### Current Repository State To Inspect

- `.github/workflows/` is currently absent. The first workflow created here should be focused and should not silently become the full release pipeline.
- `global.json` pins SDK `10.0.103` with `rollForward: latestPatch`.
- `Directory.Packages.props` uses central package management and already includes `YamlDotNet` for test tooling.
- `tests/README.md` defines the current blocking lane as restore, build, and test from `Hexalith.Folders.slnx`, with future CI gates called out for parity schema, C6 matrix, redaction sentinel, cache-key tenant prefix, and provider drift.
- `src/Hexalith.Folders.Client/` currently contains only scaffold files in the working tree unless Story 1.12 has already generated client output by implementation time.
- `tests/Hexalith.Folders.Contracts.Tests/OpenApi/` already contains focused contract-group tests and is the likely home for OpenAPI gate tests.
- `tests/Hexalith.Folders.Client.Tests/` currently contains client scaffold smoke tests and is the likely home for generated-client golden-file tests.
- `tests/fixtures/previous-spine.yaml` is currently a synthetic placeholder with `operations: []`.
- `tests/fixtures/parity-contract.schema.json` declares draft 2020-12 row validation and bounded adapter/error/failure-kind enums.
- Active Story 1.10 review work may leave dirty OpenAPI, contract doc, and contract-test files. This story must inspect current state but must not absorb Story 1.10 implementation scope.

### Gate Requirements

- Treat `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml` as the canonical Contract Spine source of truth.
- Server-vs-spine comparison must be normalized and deterministic. Normalize formatting/order only where semantics are unchanged; do not hide operation, schema, required-header, Problem Details, or `x-hexalith-*` metadata drift.
- Symmetric drift must detect removed operations and incompatible changes relative to `previous-spine.yaml`. An approved deprecation entry is required before a removal can pass.
- NSwag golden-file validation must re-run generation and compare only generated-client/helper paths. It must not run broad `git diff --exit-code` across unrelated dirty development files.
- Validation-mode generation must compare isolated output or check-mode results against committed generated artifacts without mutating tracked files. Refresh commands may update generated outputs, but CI gates should not rely on in-place mutation to detect drift.
- Parity schema validation must run before any parity row consumer tests. Completeness must compare the current OpenAPI operation set to generated rows, not to a hard-coded operation list.
- Gate commands must fail closed with actionable prerequisite-drift diagnostics when Story 1.12, Story 1.13, server OpenAPI emission, or previous-spine baseline work is missing.
- Diagnostics may include operation IDs, schema JSON pointers, extension names, normalized content hashes, gate names, and repository-relative paths only. This restriction applies equally to console logs, test output, GitHub annotations, job summaries, and uploaded artifacts.
- Failure categories are bounded to `contract-spine-drift`, `server-spine-mismatch`, `previous-spine-drift`, `generated-client-drift`, `parity-oracle-mismatch`, `generation-nondeterminism`, and `prerequisite-drift`.
- The server-vs-spine gate must use a repository-local server OpenAPI source distinct from the checked-in Contract Spine. If no offline source exists, it must fail closed as `prerequisite-drift` rather than comparing the spine to itself.
- The placeholder `tests/fixtures/previous-spine.yaml` shape with `operations: []` is not an approved public baseline. Until a real prior-spine baseline is present, the symmetric drift gate must fail closed as `prerequisite-drift`.
- Approved previous-spine deprecation evidence must be metadata-only and must point to an existing repository-relative approval source. Dangling, content-heavy, or external-only approval claims are not enough to pass symmetric drift.

### Previous Story Intelligence

- Story 1.3 reserved `tests/fixtures/previous-spine.yaml`, `tests/fixtures/parity-contract.schema.json`, and `tests/tools/parity-oracle-generator/` as synthetic placeholders.
- Story 1.5 made idempotency equivalence, parser-policy classifications, and adapter behavioral parity rules authoritative in `docs/contract/idempotency-and-parity-rules.md`.
- Story 1.6 created the Contract Spine foundation and extension vocabulary; this story must reuse extension names instead of redefining CI-only metadata.
- Stories 1.7 through 1.11 author operation groups. This story verifies those operations; it does not author new operation groups.
- Story 1.12 owns NSwag generation and idempotency helper generation. This story gates its output and must consume its command/paths instead of reimplementing SDK generation.
- Story 1.13 owns the C13 parity oracle. This story validates and gates the oracle output but must not hand-author rows or duplicate oracle derivation logic.
- Story 1.13 records that `tests/fixtures/parity-contract.schema.json` already requires `operation_id`, `operation_family`, `read_consistency_class`, `transport_parity`, `behavioral_parity`, `adapter_expectations`, and `ownership`.
- The latest commits show ongoing contract-group work and predev story creation. Expect active OpenAPI and contract-test churn; keep this story's staging and assertions scoped.

### Latest Technical Notes

- Current `actions/setup-dotnet` documentation shows v5 examples with `actions/checkout@v6`, supports reading SDK versions from `global-json-file`, and warns that implicit runner SDK selection can vary when a concrete `global.json` is not used. Source: https://github.com/actions/setup-dotnet
- `actions/setup-dotnet` NuGet caching is optional and off by default; when enabled, it expects NuGet lock files or an explicit `cache-dependency-path`. Defer caching rather than adding unstable cache behavior if lock files are not present. Source: https://github.com/actions/setup-dotnet
- GitHub Actions workflow syntax supports jobs composed of `uses` steps and `run` command steps; keep gate commands visible and locally reproducible. Source: https://docs.github.com/actions/learn-github-actions/workflow-syntax-for-github-actions
- Microsoft .NET CLI documentation states `dotnet build` and `dotnet test` perform implicit restore, but this repository's CI lane should keep explicit `dotnet restore Hexalith.Folders.slnx` first so package and lock-file failures are isolated. Sources: https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-build and https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-test

### Testing Guidance

- Tests must run offline and must not require Aspire, Dapr sidecars, Keycloak, Redis, GitHub, Forgejo, provider credentials, tenant seed data, production secrets, network calls, or initialized nested submodules.
- Prefer structured YAML parsing with `YamlDotNet.RepresentationModel`, matching existing OpenAPI tests.
- Keep test fixtures synthetic and metadata-only. Do not add real tenant names, repository URLs, branch names with sensitive values, file contents, diffs, raw provider responses, tokens, credentials, or local absolute paths.
- Good negative cases are removed operation without deprecation, operation row missing from parity oracle, duplicate parity row, stale generated-client file, server-vs-spine operation drift, unknown canonical error category, unknown MCP failure kind, missing read-consistency metadata for queries, and mutating operation without idempotency metadata.
- Local workflow-equivalent verification should be documented so CI failure can be reproduced without GitHub Actions.

### References

- `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md#Story 1.14: Wire Contract Spine drift and generated-client CI gates`
- `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md#Decision Impact Analysis`
- `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md#Enforcement Guidelines`
- `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md#Implementation Handoff`
- `_bmad-output/project-context.md`
- `_bmad-output/initiative-folders/tickets/epic-canonical-contract-and-adapter-foundation/tickets/story-1-12-wire-nswag-sdk-generation-with-idempotency-helpers-plan.md`
- `_bmad-output/initiative-folders/tickets/epic-canonical-contract-and-adapter-foundation/tickets/story-1-13-generate-the-c13-parity-oracle-plan.md`
- `tests/README.md`
- `global.json`
- `Directory.Packages.props`
- `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml`
- `src/Hexalith.Folders.Contracts/openapi/extensions/hexalith-extension-vocabulary.yaml`
- `tests/fixtures/previous-spine.yaml`
- `tests/fixtures/parity-contract.schema.json`
- `AGENTS.md#Git Submodules`
- GitHub Actions workflow syntax: https://docs.github.com/actions/learn-github-actions/workflow-syntax-for-github-actions
- actions/setup-dotnet: https://github.com/actions/setup-dotnet
- .NET CLI build and test: https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-build and https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-test

## Project Structure Notes

- Workflow files belong under `.github/workflows/`.
- Contract/OpenAPI gate tests should prefer `tests/Hexalith.Folders.Contracts.Tests/OpenApi/`.
- Generated-client gate tests should prefer `tests/Hexalith.Folders.Client.Tests/`.
- Gate helper scripts, if needed, belong under `tests/tools/` or another clearly test-owned tooling path.
- Human-readable gate documentation may live at `docs/contract/contract-spine-ci-gates.md`.
- Do not place CI gate implementation inside runtime projects unless it is a build target already owned by Story 1.12 or Story 1.13.

## Change Log

| Date | Change | Author |
|---|---|---|
| 2026-05-13 | Created ready-for-dev story through `bmad-create-story` workflow. | Codex |
| 2026-05-15 | Applied party-mode review hardening for fail-closed prerequisites, deterministic gate inputs, failure taxonomy, and local/CI command parity. | Codex |
| 2026-05-15 | Applied advanced-elicitation hardening for validation-mode non-mutation, server source authority, deprecation evidence, and metadata-only CI reporting surfaces. | Codex |
| 2026-05-17 | Wired contract/generated-artifact CI gates, local gate command, fail-closed prerequisite tests, generated-client golden-file validation, and developer documentation. Story ready for review. | Codex |
| 2026-05-17 | Applied code-review patches: renamed `prerequisite_drift` to AC16 hyphenated `prerequisite-drift` across the parity-oracle generator/tests/docs, switched the gate script to forward-slash paths with per-project `$LASTEXITCODE` propagation, redacted local absolute paths in `ClientGenerationTests` failure messages, added a lock around the shared `RunProcess` `StringBuilder`, wrapped temp cleanup in a fail-safe helper, narrowed `DiscoverServerOpenApiSources` to first-line `openapi:` detection and excluded `bin/obj/Generated/` subtrees, and cached the `deprecation` mapping in `HasApprovedDeprecation`. Full solution test suite passes. | Claude (Opus 4.7) |

## Party-Mode Review

- Date: 2026-05-15T07:06:16Z
- Selected story key: 1-14-wire-contract-spine-drift-and-generated-client-ci-gates
- Command/skill invocation used: `/bmad-party-mode 1-14-wire-contract-spine-drift-and-generated-client-ci-gates; review;`
- Participating BMAD agents: Winston (System Architect), Amelia (Senior Software Engineer), Murat (Master Test Architect and Quality Advisor), Paige (Technical Writer)
- Findings summary: Review found that the story scope was sound, but implementation could pass with false confidence unless placeholder previous-spine behavior, server OpenAPI source selection, deterministic generation inputs, bounded failure categories, prerequisite drift handling, and local/CI command parity were made explicit.
- Changes applied: Added acceptance criteria and task guidance for `previous-spine.yaml` placeholder fail-closed behavior, non-self server-vs-spine comparison, deterministic NSwag/parity generation inputs, bounded failure taxonomy, prerequisite matrix coverage, redacted diagnostic expectations, and local gate documentation parity with GitHub Actions.
- Findings deferred: Detailed fixture taxonomy, exact command names, workflow job names, and diagnostic string examples remain implementation decisions within this story's existing scope; Story 1.15 safety invariant gates and Story 1.16 exit-criteria/release gates remain out of scope.
- Final recommendation: ready-for-dev

## Dev Agent Record

### Agent Model Used

Codex (GPT-5)

### Debug Log References

- 2026-05-17: Loaded BMad customization, project contexts, sprint status, and Story 1.14 before implementation.
- 2026-05-17: Confirmed Story 1.14 is a fresh implementation and moved sprint/story status to in-progress.
- 2026-05-17: Inspected workflow absence, restore/build/test lane, Contract Spine OpenAPI/vocabulary, Stories 1.10-1.13 artifacts, generated SDK output, parity oracle output, and previous-spine baseline.
- 2026-05-17: Added focused GitHub Actions workflow and local gate script using repository `global.json`, root checkout without submodules, explicit restore/build, and focused gate tests.
- 2026-05-17: Added server-source fail-closed tests, previous-spine baseline coverage tests, deprecation-evidence hardening, and generated-client isolated regeneration comparison.
- 2026-05-17: Verified validation mode did not modify generated SDK output, `tests/fixtures/parity-contract.yaml`, or `tests/fixtures/previous-spine.yaml`.
- 2026-05-17: Validation passed: focused OpenAPI gate tests, generated-client tests, local gate script, solution restore, solution build, and full solution test suite.

### Completion Notes List

- Created `.github/workflows/contract-spine.yml` as the first focused contract/generated-artifact workflow. It uses `actions/checkout@v6`, `actions/setup-dotnet@v5`, `global-json-file: global.json`, explicit restore/build, and the local gate script; it does not add release, security, provider drift, exit-criteria, or safety-invariant jobs.
- Added `tests/tools/run-contract-spine-gates.ps1` as the workflow-equivalent local entry point for OpenAPI/parity and generated-client gate tests.
- Added `docs/contract/contract-spine-ci-gates.md` documenting the local/CI commands, gate inputs, validation-vs-refresh commands, bounded failure categories, prerequisite drift ownership, and Story 1.15/1.16 out-of-scope gates.
- Added `ContractSpineCiGateTests` for workflow shape, server OpenAPI source fail-closed behavior, self/ambiguous source rejection, server-vs-spine mismatch categories, previous-spine baseline coverage, and metadata-only documentation/diagnostics.
- Hardened previous-spine deprecation approval in the parity oracle generator so approved removals require metadata-only evidence with rationale, approval reference, effective date, and an existing repository-relative approval source.
- Added generated-client golden-file coverage that regenerates the NSwag client and idempotency helpers in an isolated temp copy and compares normalized output to committed generated files without mutating tracked outputs.
- Updated older Story 1.7 negative-scope test to allow only Story 1.14's focused contract-spine workflow while continuing to block unrelated workflow additions.
- Server OpenAPI emission remains absent in the current server scaffold; Story 1.14 records and tests this as `prerequisite-drift` rather than comparing the Contract Spine to itself.

### File List

- `.github/workflows/contract-spine.yml`
- `docs/contract/contract-spine-ci-gates.md`
- `tests/tools/run-contract-spine-gates.ps1`
- `tests/tools/parity-oracle-generator/Program.cs`
- `tests/Hexalith.Folders.Contracts.Tests/OpenApi/ContractSpineCiGateTests.cs`
- `tests/Hexalith.Folders.Contracts.Tests/OpenApi/ParityOracleGeneratorTests.cs`
- `tests/Hexalith.Folders.Contracts.Tests/OpenApi/TenantFolderProviderContractGroupTests.cs`
- `tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs`
- `_bmad-output/initiative-folders/tickets/epic-canonical-contract-and-adapter-foundation/tickets/story-1-14-wire-contract-spine-drift-and-generated-client-ci-gates-plan.md`
- `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml`

### Review Findings

_Code review on 2026-05-17 (commit `1efdb19`). Layers: Blind Hunter, Edge Case Hunter, Acceptance Auditor. Triage: 1 decision-needed, 7 patch, 6 deferred, 14 dismissed as noise._

- [x] [Review][Decision] Failure-category spelling: `prerequisite_drift` (underscore) vs AC16 bounded `prerequisite-drift` (hyphen) — `tests/tools/parity-oracle-generator/Program.cs` emits the underscored form in ~39 sites (lines 56, 62, 85, 103, 150, 164, 171, 176, 184, 212, 217, 222, 229, 234, 243, 253, 263, 268, 273, 277, 284, 316, 340, 346, 352, 356, 377, 397, 404, 796, 922, 934, 943, 951, 963, 980, 998, 1004, 1142). Newly added deprecation-evidence emissions (lines 829, 835, 840, 850, 860, 865) correctly use hyphenated `previous-spine-drift`. `tests/Hexalith.Folders.Contracts.Tests/OpenApi/ParityOracleGeneratorTests.cs:178` asserts the underscored form, perpetuating the mismatch. AC16 binds the diagnostic taxonomy to hyphenated tokens. The underscored spelling pre-dates this story (Story 1.13), but the file is in scope for Story 1.14 changes. **Decision needed:** fix the spelling now (rename emissions + tests; verify no other consumers grep for the underscored form) OR defer to a focused cleanup story and amend AC16 to allow the transitional spelling.

- [x] [Review][Patch] PowerShell script does not propagate `dotnet test` exit codes [tests/tools/run-contract-spine-gates.ps1:16-17] — `$ErrorActionPreference = 'Stop'` only affects native PowerShell errors; non-zero exit from `dotnet test` does not terminate the script. First `dotnet test` failure is masked by the second invocation; the script's exit code is the second test's exit code only. CI passes incorrectly when only the Contracts gates fail.

- [x] [Review][Patch] Script uses Windows-style backslash csproj paths but workflow runs on `ubuntu-latest` [tests/tools/run-contract-spine-gates.ps1:16-17 and tests/Hexalith.Folders.Contracts.Tests/OpenApi/ContractSpineCiGateTests.cs:34-35] — paths `tests\Hexalith.Folders.Contracts.Tests\Hexalith.Folders.Contracts.Tests.csproj` and `tests\Hexalith.Folders.Client.Tests\Hexalith.Folders.Client.Tests.csproj` resolve on Windows but not under .NET on Linux, which treats `\` as a literal filename character. The test at line 34-35 explicitly locks the backslash form, so the script-content assertion passes on Linux while the actual script invocation fails to locate the projects. Use forward slashes (`tests/Hexalith.Folders.Contracts.Tests/...`), or build paths with `[IO.Path]::Combine`, and update the corresponding test assertions.

- [x] [Review][Patch] Local absolute paths leak through Shouldly failure messages [tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:235, 242, 304] — `restore.ExitCode.ShouldBe(0, restore.Output)`, `generation.ExitCode.ShouldBe(0, generation.Output)`, and `process.ExitCode.ShouldBe(0, combinedOutput)` embed `dotnet`/`dotnet msbuild` stdout+stderr in the failure message. That output contains the per-test temp path under `Path.GetTempPath()` (e.g., `/tmp/hexalith-folders-golden-<guid>/...` on Linux or `C:\Users\runner\AppData\Local\Temp\...` on Windows). AC11 explicitly forbids local absolute paths in CI diagnostics. Redact paths or include only a content hash and gate name in the failure message.

- [x] [Review][Patch] `RunProcess` shares an unlocked `StringBuilder` between OutputDataReceived and ErrorDataReceived handlers [tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:286-290] — both events are raised on threadpool threads and concurrently call `output.AppendLine`. `StringBuilder` is not thread-safe; concurrent calls can interleave bytes, corrupt internal state, or throw `NullReferenceException`. Wrap appends in a `lock` (or replace with `ConcurrentQueue<string>` then join at the end).

- [x] [Review][Patch] `Directory.Delete(tempRoot, recursive: true)` in `finally` swallows original test exceptions [tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:251, 310] — when the delete throws (locked files from MSBuild residue on Windows, long paths exceeding `MAX_PATH`, or read-only NuGet restore artifacts), the cleanup exception propagates and hides the actual test failure. Wrap the delete in `try/catch` and re-throw only if there was no in-flight exception.

- [x] [Review][Patch] `DiscoverServerOpenApiSources` scans every `*.yaml`/`*.yml`/`*.json` under `src/` for the literal `openapi:` substring [tests/Hexalith.Folders.Contracts.Tests/OpenApi/ContractSpineCiGateTests.cs:136-161] — picks up false positives from `bin/`, `obj/`, generated outputs, README snippets, settings files, and copy-pasted release notes. Exclude `bin/`, `obj/`, and `Generated/` subtrees at minimum; consider requiring `openapi:` to appear within the first N lines (top-level YAML key) rather than anywhere in the file.

- [x] [Review][Patch] `HasApprovedDeprecation` re-parses the `deprecation` mapping four times [tests/tools/parity-oracle-generator/Program.cs:817-822] — each `deprecationNode.AsMapping("deprecation")` call repeats type validation. Cache the mapping once into a local: `var dep = deprecationNode.AsMapping("deprecation"); ReadDeprecationEvidenceScalar(dep, ...);`.

- [x] [Review][Defer] [tests/Hexalith.Folders.Client.Tests/ClientGenerationTests.cs:214-227] Isolated regeneration does not copy repo-root `nuget.config` — pre-existing scaffold; in practice CI runner uses the same `nuget.org`-only sources so the comparison happens to be byte-stable. Document and revisit if a private feed is added.

- [x] [Review][Defer] [tests/Hexalith.Folders.Contracts.Tests/OpenApi/ParityOracleGeneratorTests.cs:404] Removal of `--no-build` makes every generator-invoking test incur an incremental MSBuild check — slows CI but the test class is serialized via `[Collection("ParityOracleGenerator")]`. Acceptable trade-off for the lock race; revisit if CI duration becomes a problem.

- [x] [Review][Defer] [.github/workflows/contract-spine.yml] No `concurrency:` group, no `timeout-minutes`, no `workflow_dispatch:` — hygiene items that AC8 does not require. Add when other workflows land in Story 1.15/1.16 and a shared pattern emerges.

- [x] [Review][Defer] [.github/workflows/contract-spine.yml:23] `fetch-depth: 1` (shallow checkout) — no gate in this diff needs git history; future drift gates that diff against tags must override.

- [x] [Review][Defer] [tests/tools/parity-oracle-generator/Program.cs:783-801] Case-sensitivity and symlink edge cases in `ValidateRepositoryRelativeApprovalSource` — uses `OrdinalIgnoreCase` prefix check; correct on Windows, accepts case-mismatched approval paths on Linux where the filesystem is case-sensitive. Not exploitable today (no symlinks in `docs/`), revisit when introducing approval sources outside `docs/`.

- [x] [Review][Defer] [tests/Hexalith.Folders.Contracts.Tests/OpenApi/TenantFolderProviderContractGroupTests.cs:286-298] Per-file allow-list pattern for negative-scope test — currently allows only `contract-spine.yml`. Stories 1.15 and 1.16 will need to extend this allow-list one file at a time. Consider replacing with a sorted expected-set assertion when 1.15 lands.

- Dismissed (14): exact action-version locking (intentional per AC8); substring matching on workflow YAML (test-only domain); `permissions: contents: read` and OIDC concerns (read-only token is correct); fork-PR security worry (token is read-only by default); NSwag byte-equality fragility (NSwag version pinned via CPM, no embedded timestamps); AC10 process verification (cannot verify from diff alone); AC20 absence-of-surfaces (workflow does not emit annotations or upload artifacts); AC15 banner/timestamp pinning (inherited transitively from Story 1.12 generators); `AssertMetadataOnly` heuristic completeness; `https://` in forbidden list (doc currently has no URLs); `--recursive` substring fragility; `using System.Diagnostics;` ordering; comment hygiene; `ProcessResult` formatting noise.

## Advanced Elicitation

- Date: 2026-05-15T16:07:39Z
- Selected story key: 1-14-wire-contract-spine-drift-and-generated-client-ci-gates
- Command/skill invocation used: `/bmad-advanced-elicitation 1-14-wire-contract-spine-drift-and-generated-client-ci-gates`
- Batch 1 method names: Red Team vs Blue Team, Failure Mode Analysis, Self-Consistency Validation, Comparative Analysis Matrix, Critique and Refine
- Reshuffled Batch 2 method names: First Principles Analysis, Pre-mortem Analysis, Security Audit Personas, Graph of Thoughts, Active Recall Testing
- Findings summary: Elicitation found that the story already constrained scope and fail-closed prerequisites, but still needed sharper safeguards for non-mutating validation mode, ambiguous server-source resolution, previous-spine deprecation evidence, and diagnostic leakage through GitHub annotations, job summaries, and uploaded artifacts.
- Changes applied: Added acceptance criteria and task guidance requiring validation-mode gates to leave tracked generated outputs unchanged, single non-self server OpenAPI source resolution, metadata-only deprecation evidence, bounded handling for ambiguous/self-referential server sources, redaction coverage across all CI reporting surfaces, tests for dangling evidence and annotation/artifact leakage, and documentation that separates validation commands from refresh commands.
- Findings deferred: Exact command names, output comparison directory, approval evidence file format, and workflow artifact retention policy remain implementation choices inside this story's existing CI/gate scope.
- Final recommendation: ready-for-dev
