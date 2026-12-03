---
name: pushall
description: Process every root-declared submodule in its own subagent, then commit, merge, push, and safely prune branches in the main repository after all subagents finish. Only invoke this directly with /pushall — never trigger it automatically.
disable-model-invocation: true
allowed-tools: Bash(git *) Agent
---

# /pushall — sync, merge, and prune every branch

Runs the repo-sync procedure for every root-declared submodule in a dedicated subagent. After all
subagents finish, runs the procedure in the superproject so its commit picks up the updated
submodule pointers and its push happens last.

## Required preflight

Before running any Git command, read
`references/Hexalith.AI.Tools/hexalith-git-instructions.md` completely and follow it. Treat it as
authoritative. If it is unavailable, stop `/pushall` and report the missing instructions.

## /pushall-specific rules (never deviate)

- Do not invoke `bmad-build` or any other BMad skill during `/pushall`; execute simple Git
  operations such as commits and pushes directly through this skill's procedure.
- Only delete local branches with `git branch -d` (safe delete, refuses non-merged branches).
  Never use `-D`.
- Only delete an `origin` remote branch after its fetched tip is merged into the default branch and
  that default branch has been pushed successfully. Never delete the remote default branch or
  `origin/HEAD`. Use `--delete` with an exact expected-OID lease so deletion fails if the branch
  moved after it was merged.
- Never merge or prune the remote name `origin`, `refs/remotes/origin`, `HEAD`, or
  `refs/remotes/origin/HEAD`. `%(refname:short)` abbreviates `refs/remotes/origin/HEAD` to `origin`;
  that name is the remote, not a branch. Symbolic refs are never merge or prune targets.
- On a merge conflict, inspect the base and both sides and try to resolve it while preserving the
  intent of both branches. Never auto-resolve with `-X ours`/`-X theirs` or blindly accept one
  complete side. Follow step 7 for validation, rollback, and retention of failed candidates.
- If a repo has no remote, push fails, or the local default branch has diverged from
  `origin/<default-branch>` (fast-forward not possible), record it as skipped/failed and continue
  with the rest — never stop the whole run for one repo.
- End each repo on its default branch unless capture or the switch to the default branch fails.
  In that case, leave the checkout as-is and report its remaining state.
- Give a one-line progress update per repo as you go, and a final consolidated report (per repo:
  local and remote branches merged, local and remote branches deleted, anything skipped/failed,
  push status).

## Subagent coordination

- Keep the calling agent as the coordinator. It owns only orchestration, the final superproject
  procedure, and the consolidated report.
- If subagents are unavailable, stop before modifying any repository and report that `/pushall`
  requires subagent support. Never fall back to processing submodules in the coordinator.
- Assign each root-declared submodule path to its own dedicated subagent. Run subagents concurrently
  up to the available concurrency limit; when capacity is limited, start the remaining dedicated
  subagents as slots become available.
- Give each subagent exactly one submodule path and the per-repo procedure below. Require it to read
  the Git instructions in the required preflight before running Git commands.
- Restrict each subagent to its assigned submodule repository. It must not run Git commands in the
  superproject or another submodule, and it must not initialize or process nested submodules.
- Require each subagent to return a structured result containing its path, default branch, merged
  refs, deleted local and remote branches, skipped or failed operations, final branch, and push
  status.
- Wait for every declared submodule's dedicated subagent to finish with a success, skipped, or
  failed result. Do not run, commit, or push the superproject while any submodule subagent remains
  active or unreported.
- If a subagent fails without a usable result, record that failure and ensure the subagent is no
  longer running before crossing the barrier. A failed submodule does not cancel the remaining
  subagents or permit an early superproject push.

## Per-repo procedure

Apply this to one repo directory `<dir>` at a time (a submodule path, or `.` for the superproject):

1. `git -C <dir> fetch --all --prune`. If it fails, stop this repo before capture.
2. Resolve the default branch from origin before checking local branch names. Use this read-only
   Bash selector with `<dir>` as its argument and use its single output line as
   `<default-branch>`. If it fails, report the reason and skip the repo before staging or
   committing anything.

   ```bash
   resolve_default_branch() {
       local dir=$1 advertisement line ref branch
       advertisement=$(git -C "$dir" ls-remote --symref origin HEAD) || return 1
       while IFS= read -r line; do
           case "$line" in
               'ref: '*$'\tHEAD')
                   ref=${line#'ref: '}
                   ref=${ref%$'\tHEAD'}
                   case "$ref" in
                       refs/heads/*) branch=${ref#refs/heads/} ;;
                       *) return 1 ;;
                   esac
                   git -C "$dir" check-ref-format "$ref" &&
                       git -C "$dir" check-ref-format --branch "$branch" >/dev/null || return 1
                   printf '%s\n' "$branch"
                   return 0
                   ;;
           esac
       done <<< "$advertisement"

       for branch in main master; do
           git -C "$dir" show-ref --verify --quiet "refs/heads/$branch" &&
               git -C "$dir" show-ref --verify --quiet "refs/remotes/origin/$branch" &&
               ! git -C "$dir" symbolic-ref --quiet "refs/heads/$branch" >/dev/null &&
               ! git -C "$dir" symbolic-ref --quiet "refs/remotes/origin/$branch" >/dev/null ||
               continue
           printf '%s\n' "$branch"
           return 0
       done
       return 1
   }
   ```

   Only a symbolic advertisement for exactly `HEAD` pointing into `refs/heads/` can supply
   the default. Do not treat the accompanying object ID or human-readable Git output as a branch.
   If origin is reachable but provides no symbolic `HEAD`, try `main` then `master`, requiring
   exact, non-symbolic local and fetched origin branch refs for each. Never fall back after a
   failed origin query or an invalid symbolic advertisement.

   For either result, require `git -C <dir> show-ref --verify --quiet
   refs/remotes/origin/<default-branch>` to succeed and `git -C <dir> symbolic-ref --quiet
   --no-recurse refs/remotes/origin/<default-branch>` to exit 1 (not symbolic). If the fetched
   default tracking ref is missing, symbolic, or cannot be verified, stop before capture.
3. Use this Bash operation with `<dir>` to capture local changes before leaving the checkout.
   If `git -C <dir> status --porcelain` is non-empty, write `build: sync local changes via /pushall`
   to a temporary message file. Validate the exact full message with the owning repository's
   documented commit validator as required by the preflight, then pass the file's absolute path
   as the second argument. If validation fails, stop this repo before capture. For a dirty
   detached checkout, the operation creates and switches to a new local recovery branch at the
   exact detached tip before staging anything. Clean checkouts and attached checkouts do not need
   a recovery branch.

   ```bash
   capture_local_changes() {
       local dir=$1 message_file=${2:-} changes head_status tip base branch occupied
       local suffix=0 recovery_ref= merge_head
       merge_head=$(git -C "$dir" rev-parse --path-format=absolute --git-path MERGE_HEAD) || return 1
       if [[ -e "$merge_head" || -L "$merge_head" ]]; then
           printf 'A merge is already in progress; leaving it untouched\n' >&2
           return 1
       fi
       changes=$(git -C "$dir" status --porcelain) || return 1
       [[ -n "$changes" ]] || return 0
       if [[ "$message_file" != /* || ! -f "$message_file" ]]; then
           printf 'An absolute path to the validated sync commit message is required\n' >&2
           return 1
       fi

       if git -C "$dir" symbolic-ref --quiet HEAD >/dev/null; then
           : # Already on a branch.
       else
           head_status=$?
           [[ "$head_status" -eq 1 ]] || return 1
           tip=$(git -C "$dir" rev-parse --verify 'HEAD^{commit}') || return 1
           base="pushall-recovery-${tip:0:12}"
           branch=$base
           while :; do
               occupied=$(git -C "$dir" for-each-ref --count=1 --format='%(refname)' \
                   "refs/heads/$branch") || return 1
               [[ -z "$occupied" ]] && break
               suffix=$((suffix + 1))
               branch="$base-$suffix"
           done
           recovery_ref="refs/heads/$branch"
           if ! git -C "$dir" switch -c "$branch" "$tip"; then
               printf 'Could not anchor %s at %s\n' "$recovery_ref" "$tip" >&2
               return 1
           fi
           printf 'Anchored detached work on %s at %s\n' "$recovery_ref" "$tip" >&2
       fi

       if ! git -C "$dir" add -A ||
           ! git -C "$dir" commit -F "$message_file"; then
           printf 'Could not capture local changes (recovery ref: %s)\n' \
               "${recovery_ref:-none}" >&2
           return 1
       fi
   }
   ```

   Never use `switch -C`, which could replace an existing branch. If capture fails, report the
   command error, the full recovery ref and whether it exists (or that none was selected), and the
   remaining state from `git -C <dir> status --short --branch`. Stop this repo without switching
   to the default, pushing, or pruning. If capture succeeds, carry any recovery ref into the
   normal local merge list and report it if a later step fails.
4. Check `git -C <dir> show-ref --exists refs/heads/<default-branch>`. If present, require
   `git -C <dir> symbolic-ref --quiet --no-recurse refs/heads/<default-branch>` to exit 1 and run
   `git -C <dir> switch --no-guess -- <default-branch>`. If the ref is missing (exit 2), create
   it with `git -C <dir> switch --no-track -c <default-branch> refs/remotes/origin/<default-branch>`.
   Require `git -C <dir> symbolic-ref --quiet --no-recurse HEAD` to return exactly
   `refs/heads/<default-branch>`. If any of these checks or the switch fails, report the error,
   current state, and any recovery ref, then stop without merging, pushing, or pruning.
5. Run `git -C <dir> merge --ff-only refs/remotes/origin/<default-branch>` to catch up with origin.
   On any failure, record the error and stop this repo without merging candidates, pushing, or
   pruning.
6. Build the merge list from both kinds of refs. A merge target is a full ref under `refs/heads/`
   or `refs/remotes/origin/<branch>`. Never merge `origin`, `HEAD`, `refs/remotes/origin`, or
   `refs/remotes/origin/HEAD`.
   - Local branches: `git -C <dir> for-each-ref --format='%(refname)' refs/heads/`. Exclude exactly
     `refs/heads/<default-branch>`.
   - Remote branches: `git -C <dir> for-each-ref
     --format='%(refname) %(objectname) %(symref)' refs/remotes/origin/`. Drop every line whose
     symref field is non-empty, and drop `refs/remotes/origin/<default-branch>`. Each remaining ref
     must be exactly `refs/remotes/origin/<branch>`, where `<branch>` is non-empty and is not
     `HEAD`. Keep that full ref as the merge target. Keep `<branch>` and the fetched object ID for
     the deletion lease in step 10. Do not shorten the ref.
7. For every ref in the merge list (full local branch refs first, then full remote-tracking refs):
   - Keep a per-repo set of full refs to retain through steps 9 and 10. For each candidate, record
     the current `HEAD` and `git -C <dir> status --porcelain`, then run
     `git -C <dir> merge --no-ff --no-commit <ref>`.
   - Check for a pending merge with `git -C <dir> rev-parse --verify --quiet MERGE_HEAD` and record
     its commit ID as the expected second parent. If the merge command succeeded without
     `MERGE_HEAD` and `HEAD` is unchanged, the ref was already merged. Continue without validation
     or a commit.
   - Recover from a failed merge command only if there is a pending merge with unresolved paths.
     List them with `git -C <dir> diff --name-only --diff-filter=U`, inspect the base and both sides,
     edit the files to preserve both sides' intent, and stage the resolved paths. Verify that a
     merge is pending and no unresolved paths remain before validating. For other merge errors or
     unsafe or incomplete resolutions, follow the rollback instructions below.
   - For every pending merge, clean or resolved, run the owning repository's existing applicable
     validation against the merged checkout before accepting it. First confirm the tracked working
     tree matches the index with `git -C <dir> diff --quiet --` and snapshot the staged tree ID
     with `git -C <dir> write-tree`. Use the repository's documented checks for the affected
     changes, within the existing tool, credential, and submodule boundaries. If the checks cannot
     be identified, cannot run, or fail, do not accept the merge. After the checks, require the
     same staged tree ID and a tracked working tree that still matches the index.
   - After the checks pass, for a clean merge (the merge command succeeded with `MERGE_HEAD`),
     run `git -C <dir> hook run --ignore-missing pre-merge-commit`. Git does not run this hook
     when a `--no-commit` merge is committed separately. Treat a hook failure like a check failure.
   - Write `build: merge <ref> into <default-branch> via /pushall` to a temporary file and validate
     its exact full text with the owning repository's documented commit validator. Recheck the
     staged tree ID, tracked working tree, and both expected parents (`HEAD` and `MERGE_HEAD`). Then
     run `git -C <dir> commit --cleanup=verbatim -F <message-file>` without bypassing commit hooks.
   - After commit succeeds, require `HEAD` to still name the default branch and the new commit to
     match the validated tree, the ordered pair of expected parents, and the exact message. Read
     the tree, parents, and raw message bytes from `git -C <dir> cat-file commit HEAD`. On a
     mismatch or if verification fails, retain the ref, report the commit and remaining state,
     and stop this repo without pushing, pruning, or rewriting the commit.
   - If the merge cannot be applied or resolved safely, a check or hook fails or cannot run, or
     the commit fails, report the reason and add the full ref to the retain set. Abort any pending
     merge with `git -C <dir> merge --abort`. Continue only after confirming `MERGE_HEAD` is absent
     and `HEAD` and the porcelain status match the recorded pre-merge state. If abort fails or
     rollback cannot be verified, report the error and remaining repository state, then stop this
     repo without pushing or pruning. Never force a reset or delete generated files to continue.
8. `git -C <dir> push origin refs/heads/<default-branch>:refs/heads/<default-branch>`. Record
   failure and continue if it's rejected.
9. Delete local branches now fully merged into the default branch: `git -C <dir> branch --merged
   refs/heads/<default-branch>` minus the default branch and any exact `refs/heads/<branch>` in the
   retain set from step 7, then `git -C <dir> branch -d <each>`. Keep any recovery branch that does
   not meet these same safe merge and deletion conditions.
10. Only if step 8 succeeded, prune each remote branch recorded in step 6 whose fetched object ID
    is an ancestor of the default branch. The branch name is the `<branch>` captured in step 6.
    Refuse `origin`, `HEAD`, an empty name, the default branch, and any exact
    `refs/remotes/origin/<branch>` in the retain set from step 7, even if it is now an ancestor:
    - Verify with `git -C <dir> merge-base --is-ancestor <fetched-object-id>
      refs/heads/<default-branch>`.
    - Delete with `git -C <dir> push
      --force-with-lease=refs/heads/<branch>:<fetched-object-id> origin --delete refs/heads/<branch>`.
    - If the lease or deletion fails, record the branch as not pruned and continue. Never retry
      without the exact lease.
11. `git -C <dir> fetch --all --prune` to remove deleted or otherwise stale remote-tracking refs.

## Execution order

1. Complete the required preflight.
2. Read the root `.gitmodules` for the declared submodule paths (`references/...`).
3. Spawn one dedicated subagent per declared submodule path as described in **Subagent
   coordination**. Queue launches only when the concurrency limit requires it; never assign two
   submodule paths to the same subagent.
4. Collect each finished subagent's structured result and launch queued subagents until every
   declared submodule has a terminal result.
5. After the last submodule subagent has finished and none remain active, run the per-repo procedure
   for the superproject (`.`). Its step 3 auto-commit will pick up the updated submodule gitlink
   pointers from the completed submodule runs along with any other superproject changes. This is
   the only point at which the main repository may be pushed.
6. Print the consolidated report, including every subagent result and the superproject result.
