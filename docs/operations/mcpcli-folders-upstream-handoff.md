# Folders producer handoff for McpCli Story 6.1

**Hold Story 6.1 and `EXT-MCPCLI-FOLDERS-ENROLLMENT`.** The producer patch
removes both K12 McpCli declarations and both heads refuse the commands before
sending anything. Connected discovery still displays the legacy Gateway rows,
the current dependency policy does not admit the package graph, and the
published Aspire helper cannot compose a source-free Folders service. This is
a local candidate and blocker handoff, not a release or enrollment receipt.

## Exact inputs

| Input | Verified identity |
| --- | --- |
| Folders remote `main` and both published package source SHAs | [`20bb1e3b31283c36ab4f18c342075fec2df5b231`](https://github.com/Hexalith/Hexalith.Folders/commit/20bb1e3b31283c36ab4f18c342075fec2df5b231) |
| Latest published Folders Contracts and helper | `Hexalith.Folders.Contracts 2.5.0` and `Hexalith.Folders.Aspire 2.5.0`, confirmed on NuGet.org and [Folders v2.5.0](https://github.com/Hexalith/Hexalith.Folders/releases/tag/v2.5.0) |
| Published package SHA-256 | Contracts `569cdaeea80b9f48418d00498152e319e9d715462d2cbea026fb06aeade46dad`, Aspire `2c4dcff773d38f6bca9c6ca036885d84a35a2a1965468b67355264f47451b338` |
| Folders patch and test baseline | The source patch was tested on local parent `0824f2069995982361531b745f170ddc1da07031`. The tested source and test changes now appear in local commit `945f241e4dfa58637bcaf4350f133228d30ba7a4`. The two Contracts declaration edits have patch SHA-256 `d3c03afaa629befa0047cb7ec667dbef234955b884e737c308fb8f2aa5e042c0`. The probe packs them as `Hexalith.Folders.Contracts 2.5.1-ad23.1` in a disposable local feed. That is not a proposed stable version or a published SHA. No helper successor exists in this handoff. |
| McpCli runtime and policy checked | [Remote `main` `2ac2ed19d71df24696f7e2a5522e33db70fff852`](https://github.com/Hexalith/Hexalith.McpCli/commit/2ac2ed19d71df24696f7e2a5522e33db70fff852), with its Builds pin `46ccf74424acb17366f556aec3222ad2b6c8d99f`. The published McpCli tool is `5.0.3` from `4dea2534d4b5e20765acb16753f884e43bb6160d`, not the test host. |
| Approved Folders inventory | [1.1.0 at McpCli `c6a40c10fd6db19cfce4cb0592f3b82bbb853729`](https://github.com/Hexalith/Hexalith.McpCli/blob/c6a40c10fd6db19cfce4cb0592f3b82bbb853729/_bmad-output/implementation-artifacts/folders-migration-inventory-v1.1.0.md), SHA-256 `54a6f61d4f0d83876d8113c7c9d8775dc73190ecdbd8a3beb34cda10946d6407` |
| Matching approval | [Story 5.8 A2 owning-maintainer receipt](https://github.com/Hexalith/Hexalith.McpCli/blob/c6a40c10fd6db19cfce4cb0592f3b82bbb853729/_bmad-output/implementation-artifacts/evidence/story-5-8/approval.json), Jérôme Piquot (`jpiquot`), 2026-11-13. SHA-256 `5abdbfeeedcabde4e34606702358f0e821413c71230056fa4bc7ca54a043c88e`. This approves the inventory and dispositions, not a 2.5.x enrollment, new vectors, or live scenarios. |

## AD-23 release blocker

The patch removes only `[HexalithCommand]` from the two Contracts DTOs. It
keeps JSON shapes, runtime routes, and both legacy binaries intact. The Folders
catalog test compares the **entire** decorated set against the approved
inventory 1.1.0 enrollment column. The excluded DTOs still have spine and
identifier round-trip coverage.

| Check | Published Contracts 2.5.0 | Local Contracts 2.5.1-ad23.1 |
| --- | --- | --- |
| CLI `operations folders` and MCP `list_operations` without a Gateway | Both list 41 operations, including C01 and C10 | Both list 39 operations. C01 and C10 are absent from listing and offline description. |
| CLI `send` and MCP `send_command`, with configured recording Gateway | Not attempted | Both reject each command with `unknown_operation`. CLI exits 2, MCP sets `isError`, and the recording Gateway receives **zero POSTs**. |
| CLI and MCP discovery with schema-v3 Gateway metadata | Not used as a control | **Fails the absence gate.** Both show C01 and C10 with `executable: false`, `nonExecutableReason: unknown_operation`. |

Connected discovery is the remaining AD-23 blocker. Folders still exports the
legacy command routes as public, and the [EventStore metadata endpoint](https://github.com/Hexalith/Hexalith.EventStore/blob/b100b81c756c257dd3b58fe21a465890323d1680/src/Hexalith.EventStore/Controllers/RoutingCatalogMetadataController.cs)
exports every public route. [McpCli reconciliation](https://github.com/Hexalith/Hexalith.McpCli/blob/2ac2ed19d71df24696f7e2a5522e33db70fff852/src/Hexalith.McpCli.Core/Catalog/CatalogService.cs)
intentionally shows Gateway-served entries without local Contracts as
non-executable. Labeling them `UI-only` by itself would not hide public rows.
Changing the ingress to `internal` would change legacy human admission. Ask
Folders and EventStore/Gateway owners to approve a producer-side catalog or
topology that omits those rows from agent discovery while preserving approved
legacy/UI intake. Also require denial of direct and chained attempts with no
persisted effects at that boundary. No McpCli filter or inventory amendment was
used. No claim is made about direct raw Gateway invocation.

## Inventory reconciliation

These are **approved dispositions**, not an executable enrollment list.
Canonical names and exact CLR names are in the hash-bound inventory and the
[producer declaration table](../contract/mcpcli-folders-operation-declarations.md#approved-inventory-and-routing).

| Disposition | Operations |
| --- | --- |
| Include / replace, 11 Commands | C02 BindRepository, C03 CommitWorkspace, C04 ConfigureBranchRefPolicy, C05 ConfigureProviderBinding, C06 CreateFolder, C07 CreateRepositoryBackedFolder, C08 GrantFolderAccess, C09 LockWorkspace, C11 PrepareWorkspace, C12 ReleaseWorkspaceLock, C13 RevokeFolderAccess |
| Include / replace, 15 Queries with signed receiver evidence and ordinary folder routing | Q02 GetBranchRefPolicy, Q03 GetCommitEvidence, Q05 GetEffectivePermissions, Q08 GetFolderIndexingStatus, Q09 GetFolderLifecycleStatus, Q14 GetProviderOutcome, Q18 GetReconciliationStatus, Q19 GetRepositoryBinding, Q21 GetTaskStatus, Q22 GetWorkspaceCleanupStatus, Q23 GetWorkspaceLock, Q24 GetWorkspaceRetryEligibility, Q25 GetWorkspaceStatus, Q29 ListFolderAclEntries, Q34 SearchFolderIndexedFiles |
| Include / replace, 2 Queries with receiver evidence but blocked on reserved actor routing | Q13 GetProviderBinding, Q35 ValidateProviderReadiness |
| Include / replace, 5 Queries without a signed Gateway handler in the delivered slice | Q07 GetFolderFileMetadata, Q27 GlobFolderFiles, Q30 ListFolderFiles, Q32 ReadFileRange, Q33 SearchFolderFiles |
| Include / replace, 6 Queries not backed by a qualified published Gateway handler | Q01 GetAuditRecord, Q11 GetOperationTimelineEntry, Q16 GetProviderSupportEvidence, Q26 GetWorkspaceTransitionEvidence, Q28 ListAuditTrail, Q31 ListOperationTimeline |
| Exclude / defer, AD-23 K12 | C01 ArchiveFolder and C10 MutateFiles, confidential UI only |
| Exclude / defer, seed-backed diagnostics | Q04 GetDirtyStateDiagnostics, Q06 GetFailedOperationDiagnostics, Q10 GetLockDiagnostics, Q12 GetProjectionFreshness, Q15 GetProviderStatusDiagnostics, Q17 GetReadinessDiagnostics, Q20 GetSyncStatusDiagnostics |

**Story 5.13 stays open.** The EventStore suite exercises command intent and
replay, conflict, expiry, task binding and caller-key separation. Signed
`/process` cases exercise authorization and effects at the receiver. Neither is
the deployed Gateway, actor, and admission-store test. C05
`ConfigureProviderBinding` has two independent blockers. Its positive fixture
injects the reserved aggregate rather than using the public
`providerBindingRef` sent by McpCli. The 16-character minimum on
`providerFamilyRef` also excludes the domain's provider-kind values used by the
fixture. Ask Folders and EventStore owners for a contract-valid provider-family
representation and generic upstream routing preserving the public opaque ID.
C04 `ConfigureBranchRefPolicy` additionally needs owner qualification of
retained idempotency records. Keep C13's existing promotion hold. Before
closing the story, prove authorization **before** replay lookup and reconcile
the caller key at Gateway intake in the chosen deployment. C10 receipt-first
archive handling remains a separate retained-surface issue, not permission to
enroll C10.

**Story 5.14's narrowed receiver slice is done, but the enrollment dependency
stays open.** The signed `/query` suite exercises all 17 registered handlers
using Dapr-backed read-model code over a recording state fixture. The positive
Q13 and Q35 cases inject `ProviderBindingActorId.Create(providerBindingRef)`.
Raw reference and tenant aliases are rejected before protected reads. The
generic McpCli operation derives the aggregate from the public payload and
cannot send a different aggregate in the envelope to bypass this equality.
Ask Folders and EventStore owners to provide reserved-actor routing for **Q13
and Q35** and durable authorized Gateway handlers for all **11 missing Queries**
named in the table. If any included behavior is not supportable, ask the
inventory owners to rule on that exact operation and publish a new immutable
approval. Do not remove it from this inventory or count the narrower story as
full coverage. The sprint tracker keeps both 5.13 and 5.14 in progress.

## Exact Contracts dependency gate

The restored, unpruned `net11.0` graph from published Contracts **2.5.0** is:

```text
Hexalith.Folders.Contracts 2.5.0
├── Hexalith.EventStore.Contracts 5.8.0
│   ├── Hexalith.Commons.UniqueIds 3.0.4
│   │   └── ByteAether.Ulid 1.4.2
│   └── ByteAether.Ulid 1.4.2
└── Hexalith.McpCli.Abstractions 5.0.3
```

[Current McpCli policy](https://github.com/Hexalith/Hexalith.McpCli/blob/2ac2ed19d71df24696f7e2a5522e33db70fff852/tools/dependency-policy.json)
pins EventStore Contracts and Client to **5.7.1**, decoration to **3.0.0**, and
does not list Folders under enrolled modules. Commons UniqueIds **3.0.4** and
ByteAether.Ulid **1.4.2** match. Restoring the exact pinned McpCli tool project
with only a fixture Folders package registration failed with **NU1109**
(EventStore.Contracts 5.8.0 downgraded to 5.7.1). Temporarily aligning the
isolated conformance fixture to the 5.8.0 EventStore family and the 5.0.3
decoration assembly made the functional probe possible. Its combined closure
moved both EventStore packages to 5.8.0 and added Folders as the only new package
ID. The combined fixture uses McpCli's same-named local Abstractions project.
The Folders package's **published** decoration dependency is still 5.0.3.
This is evidence of a mismatch, not a proposed pin override or an AD-15 pass.

Aspire 2.5.0 is server-free. A standalone restore selected 73 packages with no
Folders server, worker, UI, domain package or EventStore implementation. Its
direct Aspire hosting family is `Aspire.Hosting 17.0.0` and
`CommunityToolkit.Aspire.Hosting.Dapr 17.0.0-preview.1.261120-0454`.
`Hexalith.Folders.Aspire` is not yet a McpCli approved test package. The combined
AppHost graph and support package pins require a separate exact review. Keep it
out of production dependencies.

## Published helper and the live launch gate

No supported source-free live launch exists through the 2.5.0 helper. Its
published `AddHexalithFolders` takes caller-provided
`IResourceBuilder<ProjectResource>` for the Folders server, workers and UI.
The no-source consumer restored the exact published package and tried
`AddContainer` for these three resources. `dotnet build --no-restore -c Release
-warnaserror` fails with **CS1503** for arguments 6, 7 and 8. The 2.5.0
release lists container outputs, but anonymous registry manifest access for
`hexalith-folders-server:2.5.0` returned HTTP 401 and the helper cannot bind
those images regardless. The existing source AppHost is not a substitute.
The local source baseline launch also hit CS1704 (mixed
`Hexalith.Commons.UniqueIds` assembly versions) before startup.

Ask the Folders hosting owner for a published server-free composition entrypoint
for image or executable resources, with exact artifact digests and access to
the isolated test registry. It must bind the Folders callback receiver to the
same Gateway, tenant authority, state store, pub/sub and signed query authority
as the target topology. Record the shared components, signed workload
assertions, required query wire names, and a single McpCli Gateway profile.
Then use McpCli's isolated plan-backed lane. Start the selected AppHost with
`aspire start --isolated --non-interactive --apphost <apphost>`, wait on the
Gateway and Folders receiver with `aspire wait`, record the composition with
`aspire describe`, and stop that exact AppHost normally on exit. Do not substitute
a Folders source project, a hand-wired mock for live sign-off, or a Gateway
port-forward to a shared production environment.

## Approved live scenario selection

On 2026-12-03 the user replied “I approve” to the proposed
**C06 CreateFolder → C08 GrantFolderAccess → Q29 ListFolderAclEntries** live
scenario with synthetic fixtures and persisted-state checks. C08 is the second
keyed Command and Q29 reads its durable projection. The slice needs no
repository, provider credentials or provider double. This approval selects the
scenario only. It does not approve an exact package, vector, or plan hash, or
authorize release or enrollment. Sample payloads for one pristine isolated run:

```json
{
  "create": {
    "folderId": "opaque_FoldersHandoff01",
    "idempotencyKey": "01ARZ3NDEKTSV4RRFFQ69G5FC0",
    "folderMetadata": { "displayName": "Synthetic handoff folder", "metadataClass": "tenant_sensitive" }
  },
  "grant": {
    "folderId": "opaque_FoldersHandoff01",
    "idempotencyKey": "01ARZ3NDEKTSV4RRFFQ69G5FAV",
    "subjectRef": "opaque_HandoffReader01",
    "permissionLevel": "write",
    "aclEntryId": "dXNlcnxvcGFxdWVfSGFuZG9mZlJlYWRlcjAxfHdyaXRl"
  },
  "list": { "folderId": "opaque_FoldersHandoff01", "limit": 1 }
}
```

Use a dedicated tenant such as `folders-handoff`, a synthetic authorized
session with `create_folder` and `manage_folder_access`, and a separate
unprivileged subject and foreign tenant. Set `extensions.taskId` to
`handoff-folder-acl-01` for both commands and allowlist `taskId` on a fresh
profile. The scope comes from the authenticated session and envelope, not the
payload. The ACL entry ID is the Folders-derived base64url of
`user|opaque_HandoffReader01|write`. Supply the separate uppercase caller
keys as shown. Never convert legacy `sha256:` keys or use a generated
message/correlation ID as the caller key.

- Reset state between heads and send each Command **once** per plan. Observe
  exactly one `FolderCreated` and one `FolderAccessGranted` on the selected
  tenant's stream. Verify folded folder identity and display metadata, granted
  subject, ACL entry ID, permission and effect, with no sibling or foreign
  stream appends. Acceptance does not establish completion.
- Poll only the read with a bounded deadline. Q29 must return
  `list-folder-acl-entries` and `eventually_consistent` freshness with a
  projection watermark. Assert the exact persisted entry, including
  `user:opaque_HandoffReader01`, `write` and `grant`, and no unexpected
  rows or leaked identifiers. One independent persisted-state read after a
  fresh client/session must retain the same entry.
- Negative cases must preserve stream head and ACL row count. The foreign
  tenant and unauthorized principal see no protected entries. Invalid ACL
  effect supplied by a caller must be rejected before submission. Run both
  K12 non-discovery and non-submission checks against the actual selected
  Gateway, and confirm the denied steps have no durable effects.
- Retain this scenario selection separately from A2. Obtain approval of the
  exact vectors and live plan once their inputs are known. Bind inventory,
  approved vectors and plans by hash and cover each **Operation Shape** computed by
  McpCli, not an arbitrary number of vectors per operation. V04 does not
  introduce a content upload path; V07 is caller-key only; V09 uses a new
  manual profile and generic result documents without copying legacy
  credentials, caller claims, or profiles.

## Verification and release decision

Local .NET 11 Release package-mode builds passed with zero warnings and errors.
Completed runs had zero failures and skips:

| Lane | Passed |
| --- | ---: |
| Contracts McpCli conformance and package closure | 51 |
| PD10 source conformance | 21 |
| Folders EventStore | 231 |
| Server signed `/process` admission and authorization | 14 |
| Server signed `/query` and persisted read-model fixtures | 39 |
| Server human catalog and callback boundaries | 9 + 26 |

Reproduce the two-head probe and the isolated published-helper build from the
Folders root with SDK 11.0.100 and Python dependencies from McpCli's
`tools/conformance-vectors/v1/requirements.txt`. The first probe exits 3 while
connected discovery exposes K12 names, and the helper build exits 1 with CS1503.

```bash
run-with-temp bash docs/evidence/mcpcli-folders-handoff/probe-exclusions.sh \
  ../mcpcli .artifacts/mcpcli-folders-handoff
run-with-temp bash docs/evidence/mcpcli-folders-handoff/probe-published-helper.sh \
  .artifacts/mcpcli-folders-handoff
```

Require a connected AD-23 pass, selected-environment admission and query
evidence for the approved operations, reviewed exact dependency graphs, a
published source-free helper, and hash-bound vector and live-plan approval before
reopening Story 6.1. Bind the eventual new Contracts and helper package versions,
SHA, catalog, and selected-environment evidence to the exact approved inputs.
No changes to McpCli policy or code, no push, no publication, no release
dispatch, no enrollment and no legacy cutover were performed.
