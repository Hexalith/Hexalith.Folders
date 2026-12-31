# Folder manage authorization for Project Setup

On 2026-12-31, Jérôme Piquot, acting as Folders Owner, approved the Folders scope in the [Projects Story 7.2 owner handoff](https://github.com/Hexalith/Hexalith.Projects/blob/adb56b4779cb56f186f2f760846b549335e6a201/_bmad-output/implementation-artifacts/evidence/epic7/7.2-governed-qualification-preflight.md#remaining-owner-evidence) under the [approval policy](approval-policy.md).

Folders will check the original actor’s current `manage_folder_access` permission on the existing Folder bound to the same Tenant and Project at the expected Project version. Check at Setup admission and again immediately before the Project commit, including after worker restart. Only `Allowed` permits progress. Distinguish `Denied` from `Unavailable` without disclosing protected details.

## Outstanding checks

1. Agree with Projects and EventStore on a trusted binding for the actor, target, version and intent at admission and for the current task, step, lease and fence before commit. Keep private Setup content out of the Folders request.
2. Prove that read-only access, workload identity alone, a creation receipt, revocation and wrong actor or scope cannot authorize Setup. Verify that stale or unavailable evidence prevents progress and recovery requires a fresh check.
3. Return the implementation revision, test commands and persisted results showing no task on refusal at admission and no Project append on refusal before commit.

The [G-2 creation decision](g2-folder-provisioning-scope-decision.md) remains unchanged. This scope approval leaves capability acceptance, governed qualification, production activation and dependency changes pending.
