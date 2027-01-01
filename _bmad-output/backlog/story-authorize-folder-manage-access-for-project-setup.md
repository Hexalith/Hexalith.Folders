---
id: 1
type: story
title: "Authorize Folder manage access for Project Setup"
okrs: []
invariants: []
context:
  - docs/governance/projects-setup-folder-manage-scope-decision.md
  - docs/governance/approval-policy.md
  - docs/governance/g2-folder-provisioning-scope-decision.md
after: []
refined: false
hitl: false
risk: high
---

# Authorize Folder manage access for Project Setup

## Description

Folders will check the original actor's current `manage_folder_access` permission on the existing Folder bound to the same Tenant and Project at the expected Project version so Project Setup cannot proceed without current Folder manage authority.

**Scope and boundaries:**
- Folders evaluates authorization at Project Setup admission and again immediately before the Project commit, including after worker restart.
- Only `Allowed` permits progress; Folders distinguishes `Denied` from `Unavailable` without disclosing protected details.
- Private Project Setup content stays out of Folders authorization requests, and the existing G-2 creation decision (`Folders:Provisioning:Enabled=false`) remains unchanged.
- This ticket tracks the owner-approved scope only; capability acceptance, governed qualification, production activation, and dependency changes remain pending.

## Requirements

- **REQ-01 — Dual-checkpoint manage authorization:** WHEN Project Setup requests authorization at admission or immediately before Project commit (including after worker restart), Folders shall verify the original actor's current `manage_folder_access` permission on the existing Folder bound to the same Tenant and Project at the expected Project version and return `Allowed`, `Denied`, or `Unavailable`.
- **REQ-02 — Fail-closed non-disclosing refusal:** IF the actor holds only read-only access, presents workload identity alone, presents only a creation receipt, has revoked access, or mismatches actor, Tenant, Project, Folder, or version scope, THEN Folders shall return `Denied` without disclosing protected details.
- **REQ-03 — Unavailable and stale authority fail closed:** IF authority evidence is stale or unavailable, THEN Folders shall return `Unavailable` without permitting progress and shall require a fresh check for recovery.
- **REQ-04 — Metadata-only boundary:** WHEN Folders receives a Project Setup authorization request, Folders shall accept only the agreed trusted binding metadata without private Setup content.

## Invariants & Boundaries

- Must not change: G-2 Folder provisioning scope and disabled default (`Folders:Provisioning:Enabled=false`, forward-only rollback).
- Must not change: Existing authorization order, non-disclosing denial semantics, or `V1Only` routing hold.

## Verification

| Case / ID | Input / Condition | Expected Observable Output | Check Method |
| --- | --- | --- | --- |
| REQ-01 | Original actor with current `manage_folder_access` on bound Tenant/Project Folder at expected version (admission and pre-commit, incl. post-restart) | `Allowed` | Persisted integration test across admission, commit, and worker restart |
| REQ-02 | Read-only actor, workload identity alone, creation receipt, revoked permission, or wrong actor/Tenant/Project/version scope | `Denied` with no protected detail; no Setup task at admission and no Project append before commit | Negative persisted test asserting zero task/append side effects |
| REQ-03 | Stale or unavailable authority dependency | `Unavailable`; progress blocked until fresh check succeeds | Fault-injection persisted test |
| REQ-04 | Request contract inspection and negative tests | Private Setup content excluded from Folders request and diagnostics | Contract & redaction tests |

Verify: Once Outstanding Check #1 settles the cross-repo binding contract and execution is authorized, run the persisted admission and pre-commit tests (including worker restart) and confirm zero Setup task on admission refusal and zero Project append on pre-commit refusal.

## References

- governance — docs/governance/projects-setup-folder-manage-scope-decision.md
- governance — docs/governance/approval-policy.md
- governance — docs/governance/g2-folder-provisioning-scope-decision.md
- upstream handoff — https://github.com/Hexalith/Hexalith.Projects/blob/adb56b4779cb56f186f2f760846b549335e6a201/_bmad-output/implementation-artifacts/evidence/epic7/7.2-governed-qualification-preflight.md#remaining-owner-evidence

## Notes

- Unknown: Outstanding Check #1 — agree with Projects and EventStore on the trusted binding for actor, target, version, and intent at admission and for current task, step, lease, and fence before commit (keeping private Setup content out of the Folders request). Do not refine to `refined: true` or start implementation until settled and explicitly authorized.
- Decision: On 2026-12-31, Jérôme Piquot (Folders Owner) approved this Folders scope for Projects Story 7.2 (`docs/governance/projects-setup-folder-manage-scope-decision.md`), leaving capability acceptance, governed qualification, production activation, and dependency changes pending.
- Decision: On 2027-01-01, Jerome approved Decision F recording this as a held standalone backlog ticket pending Outstanding Check #1 and separate execution authorization.
- Risk check (`risk: high`): Before closure, record persisted state-store evidence (revision, exact commands, and native results) across worker restart proving zero Setup task on admission refusal and zero Project append on pre-commit refusal.
