---
title: 'Verify the PD10 v2 Authorization Contract Spine — slice 1.17-A'
type: feature
ticket: 17
created: '2026-12-06'
status: built
baseline_revision: 'b46e241cd8d8a37311499673b5629d71bf97ebd8'
route: oneshot
route_source: auto
risk: low
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 0
context: [docs/contract/pd10-v2-candidate.md, docs/governance/approval-policy.md]
---

<frozen-after-approval reason="user-scoped slice 1.17-A">

## Intent

**Traces:** R4, R5, R6, R7, R8, R9, R10, R11, R12, R13, R14, R15, R16, R17, R18, R19, R20

Start Story 1.17 on an isolated branch from current `origin/main`, limited to slice A. Verify that authorization matrix `2.0.0` and the generated v2 OpenAPI already meet the slice before making any contract changes. The other traces belong to the parent story and are not certified by this slice.

When the matrix and v2 contract are checked, they shall agree on 14 access states, 11 protected operation families (including the zero-route incident-evidence family), and 49 unique operation identities. When the contract is generated, the three named diagnostics/task operations shall carry explicit folder scope and task status shall declare the parent-folder binding. Protected operations shall declare common pre-lookup `401`, `404`, and retryable `503` envelopes, exclude `403` and the legacy denial outcomes, and use closed metadata-only problem details.

No later slice, Platform acceptance, runtime qualification, production exposure, publication, approval record, or parent tracker update is part of this verification.

</frozen-after-approval>

## Implementation Notes

- The matrix and generated contract are already present on `baseline_revision` (`b46e241cd8d8a37311499673b5629d71bf97ebd8`). Prefer zero contract churn if focused evidence confirms the slice. The December 5 ticket records Platform acceptance as the next milestone; this plan does not advance it.
- **Original Dec 6 slice `1.17-A` commit (`867b4c8d`) hygiene:** `git show --stat 867b4c8d` added only this plan file (1 file, +52 / -0 lines), with zero changes to product code, generated contracts, historical approvals, or tracker state.
- **Pinned input and output SHA-256 digests (`b46e241c`, unchanged on candidate contract inputs at 2026-12-17):**
  - Output `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v2.yaml`: `30be9a66ac92593d1c9e529c467c4f4bc546f6a971de844e2ba79771807eff0c` (reproduced byte-for-byte via `cmp`).
  - `docs/contract/authorization-matrix.md`: `d5daa48323c3a117cb3e700b3ef3876ef29566bd6c4fa81a3edeec4d94c4d420`.
  - `src/Hexalith.Folders.Contracts/openapi/baselines/hexalith.folders.v1.pd10.yaml`: `3c3c668071cfaad3e6318626c03051039d00771a4d1afe29ab49df28f71ae4e2`.
  - Active v1 overlay `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml`: `87945cbfe98220b7a4aa14140890c8887ab1f668e782fc2c475dd53bd15ab66e`.
  - `scripts/generate-pd10-v2-contract.py`: `38d67dc43e5640b5ea899a416aeec90bfa804ee4e1259f19862cd4fec9a737fb` at `b46e241c`; `b29f84cc9b315b92e76d002dd180478c82bc7947c78d17dccca220ed1c4c691f` after adding the optional `--active-v1` flag on 2026-12-17.
  - Pending conformance manifest `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml`: `1,795` artifacts (`candidate_set_sha256: addf6ed61a24752d1791a9cd6b0f29ba5c8ceeeaa86c430fc443fe2be2dd75ff`) at `b46e241c`; refreshed to `1,867` artifacts (`candidate_set_sha256: 08ec2b504b10bbbe57cb240a196a5c4702c30a0c6e7c3876bcf1f5645af38d80`) on 2026-12-17 after hardening the Contracts test classes and generator CLI.
- **2026-12-06 initial verification note:** The initial Debug source-mode Contracts build passed (0 warnings, 0 errors) and ran 4 test classes (33/33, no skips). An initial partial scratch checkout omitted `samples/`, causing `Pd10V2ContractTests.ConformanceSetBindsEveryCandidateArtifactWithoutChangingReleaseAuthority` to fail on a missing sample manifest entry; rerunning from a complete repository checkout resolved it. The Dec 6 pass used an ad-hoc YAML check and a manual 1,795-entry byte check instead of `Pd10ConformanceSetTests`.
- **2026-12-17 code-review hardening pass:** Replaced the ad-hoc YAML and manual conformance checks with permanent automated assertions and ran the full 5-class OpenAPI suite:
  - `AuthorizationMatrixContractTests.AuthorizationMatrixMatchesV2CandidateAccessStatesFamiliesAndPerOperationFamilyBindings` joins the 14 access states, 11 families (including zero-route `incident-evidence`), and all 49 operations' `x-hexalith-authorization.operationFamily` and per-family counts between `authorization-matrix.md` and `hexalith.folders.v2.yaml`.
  - `Pd10V2ContractTests` verifies on all 49 routes that `401` resolves to `#/components/responses/AuthenticationFailure401`, `404` resolves to `#/components/responses/SafeDenial404`, and `503` uses a per-operation `oneOf` union schema that includes the pre-lookup `redacted` `#/components/schemas/AuthorityUnavailableProblem` branch alongside operation-specific `metadata_only` runtime branches; it also verifies `folder` in `x-hexalith-authorization.requiredScopes` on `GetReadinessDiagnostics`, `GetProjectionFreshness`, and `GetTaskStatus`.
  - `scripts/generate-pd10-v2-contract.py` accepts an explicit `--active-v1` argument (defaulting to `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml` and rejecting output aliasing), verified by `Pd10V2GeneratorTests.GeneratorAcceptsExplicitActiveV1OverlayAndRejectsOutputAlias`.
  - Focused Debug source-mode build of `tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj` passed with **0 warnings, 0 errors**. Direct xUnit v3 runs passed **61/61** (0 failed, 0 skipped): `AuthorizationMatrixContractTests` (8/8), `Pd10V2ContractTests` (7/7), `Pd10V2CandidateContractTests` (5/5), `Pd10V2GeneratorTests` (15/15), and `Pd10ConformanceSetTests` (26/26). Local evidence only — does not advance runtime, Platform acceptance, or rollout gates.

## Plan Change Log

## Review Triage Log

- 2026-12-06 quick review identified two evidence-precision gaps (`R4`/`R19` matrix-to-contract join and per-operation `401`/`404`/`503` bindings; `R16` implicit active-v1 overlay input). Those were initially addressed only via an ad-hoc YAML check and a prose note.
- 2026-12-17 full code review promoted those gaps into permanent Contracts test assertions (`AuthorizationMatrixContractTests`, `Pd10V2ContractTests`, `Pd10V2GeneratorTests`), added `--active-v1` CLI pinning to `scripts/generate-pd10-v2-contract.py`, added `Pd10ConformanceSetTests` to the verification lane, refreshed the pending PD10 conformance manifest, and updated `## Implementation Notes` and `## Verification` with exact reproducible commands and SHA-256 digests.

## Verification

- **Byte-for-byte candidate reproduction from `baseline_revision` (pinned detached worktree, `TMPDIR`-safe):**
  ```bash
  work="$(mktemp -d "${TMPDIR:-/tmp}/folders-1-17-a.XXXXXX")"
  out="${work}/hexalith.folders.v2.generated.yaml"
  git worktree add --detach "$work" b46e241cd8d8a37311499673b5629d71bf97ebd8
  python3 "$work/scripts/generate-pd10-v2-contract.py" \
    --source "$work/src/Hexalith.Folders.Contracts/openapi/baselines/hexalith.folders.v1.pd10.yaml" \
    --matrix "$work/docs/contract/authorization-matrix.md" \
    --output "$out"
  cmp "$out" "$work/src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v2.yaml"
  git worktree remove --force "$work"
  ```
  On current `HEAD` (after the 2026-12-17 `--active-v1` addition), pass `--active-v1 src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml` explicitly and compare against `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v2.yaml`.
- **Full-checkout Contracts build and all 5 PD10 OpenAPI test classes (requires complete checkout including `samples/`):**
  ```bash
  dotnet restore tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj \
    -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false
  dotnet build tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj \
    -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false
  for cls in AuthorizationMatrixContractTests Pd10V2ContractTests Pd10V2CandidateContractTests Pd10V2GeneratorTests Pd10ConformanceSetTests; do
    dotnet tests/Hexalith.Folders.Contracts.Tests/bin/Debug/net11.0/Hexalith.Folders.Contracts.Tests.dll \
      -noLogo -noColor -class "Hexalith.Folders.Contracts.Tests.OpenApi.$cls"
  done
  ```
  Keep this local evidence separate from runtime or rollout gates.
- **Branch/scope hygiene check:** verify `git status -sb` and `git diff --stat` contain no unauthorized contract-candidate mutation, historical approval edits, or tracker transitions.

## Code Review

### 2026-12-17

**Code review complete.** 0 `decision-needed` (1 resolved to `patch`), 8 `patch` (all applied), 0 `defer`, 3 rejected.

- [x] [Review][Patch] (resolved from Decision Option 1) Add permanent assertions to `AuthorizationMatrixContractTests.cs` and `Pd10V2ContractTests.cs` covering matrix-to-v2 `operationFamily`/`accessStates`/`protectedOperationFamilies` joins, per-operation `401`/`404` `$ref` targets and `503` `#/components/schemas/AuthorityUnavailableProblem` inclusion, and `folder` in `x-hexalith-authorization.requiredScopes` on `GetReadinessDiagnostics`/`GetProjectionFreshness`; refresh the pending PD10 conformance manifest and update the plan record to cite those automated tests [`_bmad-output/initiative-folders/tickets/epic-canonical-contract-and-adapter-foundation/tickets/story-publish-the-pd10-v2-authorization-contract-spine-plan.md:44`, `tests/Hexalith.Folders.Contracts.Tests/OpenApi/AuthorizationMatrixContractTests.cs:832`, `tests/Hexalith.Folders.Contracts.Tests/OpenApi/Pd10V2ContractTests.cs:45`, `tests/Hexalith.Folders.Contracts.Tests/OpenApi/Pd10V2CandidateContractTests.cs:19`, `scripts/generate-pd10-v2-contract.py:1031`]
- [x] [Review][Patch] `## Verification` commands omit detached worktree pinning, explicit CLI flags, Debug source-mode MSBuild flags, full-checkout (`samples/`) prerequisite, and xUnit v3 runner flags [`_bmad-output/initiative-folders/tickets/epic-canonical-contract-and-adapter-foundation/tickets/story-publish-the-pd10-v2-authorization-contract-spine-plan.md:50`, `scripts/generate-pd10-v2-contract.py:1031`]
- [x] [Review][Patch] `## Verification` uses unguarded `$TMPDIR`, which fails when `TMPDIR` is unset [`_bmad-output/initiative-folders/tickets/epic-canonical-contract-and-adapter-foundation/tickets/story-publish-the-pd10-v2-authorization-contract-spine-plan.md:50`]
- [x] [Review][Patch] Ad-hoc YAML and conformance-inventory comparisons cited as evidence are omitted from `## Verification` [`_bmad-output/initiative-folders/tickets/epic-canonical-contract-and-adapter-foundation/tickets/story-publish-the-pd10-v2-authorization-contract-spine-plan.md:37`]
- [x] [Review][Patch] `Pd10ConformanceSetTests` is omitted from the Contracts verification lane in favor of an incomplete manual byte check [`_bmad-output/initiative-folders/tickets/epic-canonical-contract-and-adapter-foundation/tickets/story-publish-the-pd10-v2-authorization-contract-spine-plan.md:36`, `tests/Hexalith.Folders.Contracts.Tests/OpenApi/Pd10ConformanceSetTests.cs:20`]
- [x] [Review][Patch] `Implementation Notes` omits generator input digests and conformance-manifest identity [`_bmad-output/initiative-folders/tickets/epic-canonical-contract-and-adapter-foundation/tickets/story-publish-the-pd10-v2-authorization-contract-spine-plan.md:35`]
- [x] [Review][Patch] `Implementation Notes` omits branch-origin and zero-churn hygiene evidence [`_bmad-output/initiative-folders/tickets/epic-canonical-contract-and-adapter-foundation/tickets/story-publish-the-pd10-v2-authorization-contract-spine-plan.md:34`]
- [x] [Review][Patch] `Implementation Notes` leaves failing scratch manifest test unnamed and omits `503` `oneOf` union distinction [`_bmad-output/initiative-folders/tickets/epic-canonical-contract-and-adapter-foundation/tickets/story-publish-the-pd10-v2-authorization-contract-spine-plan.md:36`]

#### Rejected

- `plan-intent-frozen` — Ambiguous trace certification boundary listing `R4`–`R20` alongside "other traces" (`story-publish-the-pd10-v2-authorization-contract-spine-plan.md:22,24`, `blind-hunter` R1): rejected because fixing it edits the frozen `## Intent` section of the plan file.
- `plan-intent-frozen` — `Traces` lists all 17 parent requirements (`R4`–`R20`) while prose excludes unspecified other traces (`story-publish-the-pd10-v2-authorization-contract-spine-plan.md:22-24`, `edge-case-hunter` R11): rejected because fixing it edits the frozen `## Intent` section of the plan file.
- `false` — Claimed inconsistent plan lifecycle metadata (`status: built`, `review_loop_iteration: 0`), empty `## Plan Change Log`, and parent-story filename without `1-17` prefix (`story-publish-the-pd10-v2-authorization-contract-spine-plan.md:6,14,40`, `blind-hunter` R8): disproved by repository BMAD v7 conventions (`status: built` is standard awaiting closure, `review_loop_iteration` increments only on plan-amendment loopbacks, `## Plan Change Log` stays empty when intent is unamended, and `story-<title-slug>-plan.md` is the standard v7 plan filename resolved via `ticket: 17`).
