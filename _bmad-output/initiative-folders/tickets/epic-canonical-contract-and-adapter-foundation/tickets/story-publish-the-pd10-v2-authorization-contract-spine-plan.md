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

- The matrix and generated contract are already present on the selected revision. Prefer zero contract churn if focused evidence confirms the slice. The December 5 ticket records Platform acceptance as the next milestone; this plan does not advance it.
- The generator reproduced the committed v2 YAML byte-for-byte (`sha256: 30be9a66ac92593d1c9e529c467c4f4bc546f6a971de844e2ba79771807eff0c`). No change to generator inputs or generated artifacts was needed.
- The focused Debug source-mode Contracts build passed with zero warnings and zero errors. All four test classes passed (33/33, no skips). The first scratch test run omitted the sample fixture root, so one manifest test could not find a sample path. Rerunning with the complete repository fixture view resolved the setup error without edits.
- A separate YAML comparison matched the exact 11-family inventory and per-family counts to the matrix, including zero public operations for `incident-evidence`. For each of the 49 operations it resolved the shared `401` and `404` bindings and verified that the `503` response includes the shared retryable authority-unavailable schema.
- A separate local comparison found no missing or differing files among the 1,795 file entries in the existing conformance inventory. This is a byte comparison, not new conformance, runtime, or rollout acceptance.

## Plan Change Log

## Review Triage Log

- Quick review found two low-risk gaps in the verification record, both patched here. It did not find a product defect or leave any item deferred.
- R4 and R19 evidence precision — the targeted test assertions for route families and response status keys did not establish the entire matrix-to-contract join or per-route response references. Ran and recorded a separate all-family and all-operation YAML comparison.
- R16 reproducibility — the generator also loads active v1 from its checkout when overlaying file definitions. Pinned that input alongside the historical baseline and matrix in the reproduction note.

## Verification

- Regenerate `hexalith.folders.v2.yaml` to `$TMPDIR` from `src/Hexalith.Folders.Contracts/openapi/baselines/hexalith.folders.v1.pd10.yaml` and the matrix using `scripts/generate-pd10-v2-contract.py`. The script and its implicit file-operation overlay input `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml` must both come from `baseline_revision`. Compare with the checked-in candidate using `cmp`.
- Build the Contracts test project and run `AuthorizationMatrixContractTests`, `Pd10V2ContractTests`, `Pd10V2CandidateContractTests`, and `Pd10V2GeneratorTests` with the xUnit v3 runner. Keep this local evidence separate from runtime or rollout gates.
- Check that the selected branch has no product, historical approval, or tracker changes attributable to this slice.
