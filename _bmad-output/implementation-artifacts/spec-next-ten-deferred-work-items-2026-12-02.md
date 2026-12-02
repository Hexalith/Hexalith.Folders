---
title: 'Complete the next ten eligible Folders deferred items'
type: 'chore'
created: '2026-12-02'
status: 'ready-for-dev'
route: 'dispatch'
review_loop_iteration: 0
context: []
baseline_commit: '94149ef3e4ba4d97a931dd1721a905ae1da91487'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Complete ten eligible entries from the Folders deferred-work ledger. Use explicit severity first and ledger order within priority. `L` identifiers are line numbers at the baseline revision above. A dedicated implementation subagent owns each item, its focused verification, and its own validated Conventional Commit referencing the item. Skip blocked, obsolete, and already-complete entries with evidence. Count only complete items.

## Boundaries & Constraints

Keep the existing Builds and Platform checkouts and gitlinks untouched. Do not push. Preserve CI/CD ownership, pinned contracts and approval artifacts. Do not execute `/pushall` against the user's repositories. Keep the three tracked `/pushall` copies synchronized. If an item cannot be verified or needs an external decision, do not claim closure. Continue through eligible entries and report any verified shortfall.

</frozen-after-approval>

## Code Map

- `_bmad-output/implementation-artifacts/deferred-work.md` supplies the priority queue. The earlier completed batch and current repository evidence identify resolved high/medium entries `DW-329`, `DW-330`, `DW-319`, `DW-343`, and `DW-344`. `DW-317` needs a governed OpenAPI change and `DW-357` needs an EventStore/Folders freshness decision. `DW-1`/`DW-2` require production prerequisites now assigned to Stories 6.12/6.13 and 4.18. Other higher-ranked entries are conditional, resolved, or gated. Do not reopen them for this batch.
- `.agents/skills/pushall/SKILL.md`, `.claude/skills/pushall/SKILL.md`, `.github/skills/pushall/SKILL.md` are the tracked, identical workflow copies. Prior local fix `a5f1cd8b` modified all three.
- `tests/Hexalith.Folders.AppHost.Tests/FolderDurabilityAcceptanceTests.cs` holds the single explicit durability matrix. `FolderDurabilityAcceptanceFixture.cs` provisions fresh authority and retained state. Do not treat skipped tests as live proof.
- `src/Hexalith.Folders.Server/Queries/GetBranchRefPolicyGatewayQueryHandler.cs`, the signed Gateway fixture, and `FolderCommandValidator` define Q02's egress and canonical token checks.
- `OrganizationAclAction.cs` defines Unicode action validation precedent. `ForgejoProvider.cs` defines provider evidence timestamp precedent. The C05 OpenAPI operations and `FolderDomainProcessorRejectionTests.cs` pin current result mappings.
- `src/Hexalith.Folders/Projections/SemanticIndexing/EventStoreSemanticIndexingBridgeStore.cs` and `tests/Hexalith.Folders.Workers.Tests/EventStoreSemanticIndexingBridgeStoreTests.cs` own the tombstone write and its regression.

## Tasks & Acceptance

Apply this table in order, updating each completed entry in its own commit. Verify plausible skips against current code before moving past them.

| Item | Files and action | Acceptance |
| --- | --- | --- |
| L2646 | Three pushall manifests. Permit the collaboration capability required by the existing dedicated-agent workflow. | Given direct invocation in a runtime honoring the manifest, when dispatch starts, then its agent capability is available without enabling automatic invocation. |
| L2650 | Three pushall procedures. Resolve origin's advertised HEAD before fallback. | Given a stale local `main` and a different advertised branch, when selecting the default, then the advertised branch wins. |
| L2654 | Three pushall procedures. Anchor dirty detached work on a unique local ref before committing or switching. | Given a detached checkout with changes, when default selection or merge later fails, then the captured work remains reachable. |
| L2658 | Three pushall procedures. Validate conflict-free and resolved merges before accepting, pushing or pruning. | Given a clean merge whose checks fail, when validation runs, then the merge is aborted and the source branch is retained. |
| L3028 | AppHost durability tests and fixture as needed. Split independently initialized phases and pin exact denials. | Given opt-in live execution of a phase, when it runs alone, then it asserts the same retained-state guarantees and specific denial contract. |
| L3436 | Q02 Gateway handler and signed tests. Validate canonical egress without rewriting v1 or history. | Given canonical tokens or retained raw refs, when Q02 runs, then canonical values pass unchanged and unrepresentable raw values return safe unavailable. |
| L3580 | GitHub provider and provider tests. Align evidence timestamp checks with Forgejo. | Given invalid timestamps, when discovery/create/bind validates them, then the relevant boundary fails before credential or provider access. |
| L3588 | Folder ACL validators and tests. Match organization ACL's Unicode rejection classification. | Given contaminated or valid-but-unknown action text, when validated, then the former is malformed evidence and the latter remains unsupported. |
| L3592 | Ledger resolution and C05 contract/mapping verification. Evaluate both candidate mappings. | Given the existing 400 and 409 contract, when compared with proposed categories, then the compatibility impact is documented and existing wire mappings are preserved absent a governed revision. |
| L3596 | Semantic indexing store and worker tests. Re-resolve legacy sequence evidence for each loaded CAS snapshot. | Given a competing update introduces a legacy key, when a retry evicts it, then the stored cutoff includes its resolved sequence without phantom writes. |

## Implementation Notes

## Spec Change Log

## Review Triage Log

## Verification

- Use `run-with-temp` for disposable fixtures. Check the three manifests with local Git scenario tests. Do not perform live pushes.
- Run focused xUnit classes for product changes and the explicit DCP test for L3028. Regenerate pending PD10 source evidence when covered files change. Run the package-mode solution build and affected test projects individually. Validate each exact commit message with the shared pinned Commitlint configuration and run `git diff --check`.
