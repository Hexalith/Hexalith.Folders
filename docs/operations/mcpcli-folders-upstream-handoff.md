# Folders enrollment handoff for McpCli Story 6.1

**No-go for `EXT-MCPCLI-FOLDERS-ENROLLMENT`.** The 2026-12-03 recheck
reproduced NU1109 with the current McpCli pins, K12 visibility in connected
loopback discovery, and failure to build a source-free composition with the
published helper. No Gateway build or release is selected and qualified. Keep
Folders 5.13, enrollment-level 5.14, and McpCli 6.1 open. This is an enrollment
blocker handoff, not acceptance, a release receipt, or retirement approval.
See the [recheck evidence](../evidence/mcpcli-folders-handoff/recheck-2026-12-03.json).

The 2026-12-14 local diagnostic with Folders `2.6.2`, EventStore `6.0.0`
and Tenants `8.1.3` passed the connected discovery and pre-submission checks.
The signed catalog omitted C01 and C10 for non-UI callers, and neither
McpCli head posted either command. The direct and chained probes observed
denials and no changes to the measured state. Fixture setup failed before
an authorized human could persist the required effects. Hosted qualification
remains open.
[Redacted connected K12 receipt](../evidence/mcpcli-folders-handoff/connected-ad23-k12-2026-12-14.md)

### Hosted Story 5.13 preflight, 2026-12-18

**Blocked before dispatch.** Jérôme Piquot published the EventStore Gateway 7.1.0 image from `dd6675c3b4fb612bd29273fde91205a95ca1d435`. The publication run verified Linux amd64 child manifest `sha256:63c149575698a4821cd7bc2890106c0d2e9a98935c5535d749b4e625a43a1d1b`. [Owner receipt](https://github.com/Hexalith/Hexalith.EventStore/issues/455#issuecomment-7819456474) · [Image publication run](https://github.com/Hexalith/Hexalith.EventStore/actions/runs/50146236141)

| Published image in `registry.hexalith.com` | Version | OCI index digest |
| --- | --- | --- |
| `eventstore` | 7.1.0 | `sha256:96ffb95206feafc35c149bcca59dfab3875c38c93a4080a999ab3ecd641ce9b7` |
| `tenants` | 8.1.3 | `sha256:f08cf4f8b9a192288ff696afdf13065faf32e81d47ce5f86f2575d4d5128892b` |
| `hexalith-folders-server` | 2.7.0 | `sha256:645cd0b4ff63d550f091c095e275c7c8d573b4aa40c6908e931df14a0066e2c1` |
| `hexalith-folders-workers` | 2.7.0 | `sha256:8b908d4365d9ff2e42d7e1f8d6545594267cedb7044735d84fa91f476793a878` |
| `hexalith-folders-ui` | 2.7.0 | `sha256:ac87944ab2f48ed5fd0cc78e796e666c541e253c16987a141236d3bacbcbb0e8` |

The McpCli package record binds Tenants Contracts and Server to `793d805d7220fc0e40f8d4bedcd371bd480e9927`, and Folders Contracts and Aspire to `600dadc3ec943e3e604011e8f30e10313a5a5ab6`. It records the four Tenants and Folders index digests above and an audited restore of all eight candidate packages. The independent registry check in this preflight stopped at `skopeo inspect --raw docker://registry.hexalith.com/eventstore:7.1.0` with `authentication required`. [McpCli candidate and registry record](https://github.com/Hexalith/Hexalith.McpCli/blob/2a6967666cdeb6952cbc5d90a61c6bf45a85df88/_bmad-output/initiative-mcpcli/tickets/epic-replace-and-retire-the-folders-cli-and-mcp-server/epic-replace-and-retire-the-folders-cli-and-mcp-server.md#hosted-folders-513-package-candidate)

| Missing hosted input | Owner | Evidence needed for these pins |
| --- | --- | --- |
| Signed callback profile | EventStore Gateway and Folders receiver maintainers | Redacted deployment profile for the signed `/process` callback with receiver audience, Gateway caller and process grant, Dapr channel and human-authority receipt bindings, valid ACL task metadata and tenant-access projection readiness. |
| Delegated tenant bootstrap profile | Tenants and EventStore Gateway maintainers | Confirmation of the Tenants image and redacted fresh-store profile binding the delegated administrator to the validated subject, the Tenants bound command and scoped stream-read authority. Include bootstrap completion and current administrator readback. |
| Locked-workspace file fixture | Jérôme Piquot and Folders Hosting/Operations | Approval reference for the provider and repository, seeded workspace, active lock and matching task on the pinned receiver and workers. Private Forgejo also requires the deployment approval and verified network-rule reference. |
| UI startup | Folders Hosting/Operations, with Jérôme Piquot | Passing hosted startup and readiness receipt bound to the exact 2.7.0 UI digest and deployment profile. Confirm the matching Folders artifacts. |

The owner request remains open for those inputs. The December 16 local diagnostic used Gateway 6.0.0 and Folders 2.6.2. It recorded unchanged state after archive denials and one persisted human archive on the legacy route. Its UI exited during startup and its locked-workspace file lane remained open. [Owner request](https://github.com/Hexalith/Hexalith.EventStore/issues/455#issuecomment-7805806764) · [Earlier diagnostic receipt](https://github.com/Hexalith/Hexalith.McpCli/blob/13d5e0f4432ef0efda3d356b126d56d09ad559da/evidence/folders-story-5-13-20261216/receipt.md)

**Hosted results for the selected pins:** run URL and signed schema-v3 catalog digest unavailable. Agent and service durable denial checks and signed human intake were unrun. Once inputs are confirmed, Jérôme and Folders Hosting/Operations own the isolated run with CiCd and McpCli support. Its redacted receipt must bind the run and catalog to the pins above, compare stream, admission and content state before and after direct and chained denials, and record the human archive event and persisted file events with exact receipt-backed body equality on both legacy and native routes. Retain equality results without file bodies. Story 5.13 remains open and McpCli 6.1 remains blocked.

### Folders package approval

On 2026-12-15, Folders owner Jérôme Piquot replied “I approve” to the
Story 6.1 handoff. This records conditional approval to enroll the exact
published Folders package pair below once full release qualification passes.
Both packages come from `17e4b2b3eba173933c0b536032a308233a825023`.
[Connected K12 receipt and package identities](../evidence/mcpcli-folders-handoff/connected-ad23-k12-2026-12-14.md#exact-inputs)

| NuGet package | Version | Archive SHA-256 |
| --- | --- | --- |
| Hexalith.Folders.Contracts | `2.6.2` | `f3d8463c034a8a2f9626f496d67beae1134aec23ce132d84a016035ea1b25351` |
| Hexalith.Folders.Aspire | `2.6.2` | `6b3a8416e2b028872d6c31e2b15397c1759d9f4f16899a011d00f88169f681a3` |

Story 6.1 stays blocked on hosted qualification, seeded-target denial and
persisted human-intake evidence, Folders 5.13 and enrollment-level 5.14,
dependency closure review, and approval of the release-bound inventory,
vector and companion-plan hashes.

## Exact inputs for the 2026-12-03 recheck

| Input | Verified identity |
| --- | --- |
| Source SHA in both published package nuspecs, matching the v2.5.0 tag | [`20bb1e3b31283c36ab4f18c342075fec2df5b231`](https://github.com/Hexalith/Hexalith.Folders/commit/20bb1e3b31283c36ab4f18c342075fec2df5b231) |
| Latest published Folders Contracts and helper | `Hexalith.Folders.Contracts 2.5.0` and `Hexalith.Folders.Aspire 2.5.0`, confirmed on NuGet.org and [Folders v2.5.0](https://github.com/Hexalith/Hexalith.Folders/releases/tag/v2.5.0) |
| Published package SHA-256 | Contracts `569cdaeea80b9f48418d00498152e319e9d715462d2cbea026fb06aeade46dad`, Aspire `2c4dcff773d38f6bca9c6ca036885d84a35a2a1965468b67355264f47451b338` |
| Folders candidate probe source | `945f241e4dfa58637bcaf4350f133228d30ba7a4`, archived without working-tree edits. The probe packs that source as `Hexalith.Folders.Contracts 2.5.1-ad23.1` in a disposable local feed. This is not a proposed stable version or a published package. No helper successor is qualified in this handoff. |
| McpCli runtime and policy checked | [Remote `main` `6ba00dde1c3ab42d79708a49a2136d0a416866b6`](https://github.com/Hexalith/Hexalith.McpCli/commit/6ba00dde1c3ab42d79708a49a2136d0a416866b6), with its Builds pin `46ccf74424acb17366f556aec3222ad2b6c8d99f`. The published McpCli tool is `5.0.3` from `4dea2534d4b5e20765acb16753f884e43bb6160d`, not the test host. |
| Approved Folders inventory | [1.1.0 at McpCli `c6a40c10fd6db19cfce4cb0592f3b82bbb853729`](https://github.com/Hexalith/Hexalith.McpCli/blob/c6a40c10fd6db19cfce4cb0592f3b82bbb853729/_bmad-output/implementation-artifacts/folders-migration-inventory-v1.1.0.md), SHA-256 `54a6f61d4f0d83876d8113c7c9d8775dc73190ecdbd8a3beb34cda10946d6407`. The inventory's historical Folders source pin is `7eab70e9332c0573b50dce5b219e425b6a2d363c`, not the 2.5.0 source. |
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

Connected discovery was a blocker in the 2026-12-03 recheck. That Folders build exports the
legacy command routes as public, and the [EventStore metadata endpoint](https://github.com/Hexalith/Hexalith.EventStore/blob/b100b81c756c257dd3b58fe21a465890323d1680/src/Hexalith.EventStore/Controllers/RoutingCatalogMetadataController.cs)
exports every public route. [McpCli reconciliation](https://github.com/Hexalith/Hexalith.McpCli/blob/6ba00dde1c3ab42d79708a49a2136d0a416866b6/src/Hexalith.McpCli.Core/Catalog/CatalogService.cs)
intentionally shows Gateway-served entries without local Contracts as
non-executable. The current-pin restore failed before the replay, which ran
only in an aligned disposable fixture. Labeling them `UI-only` by itself would
not hide public rows.
Changing the ingress to `internal` would change legacy human admission. Ask
Folders and EventStore/Gateway owners to approve a producer-side catalog or
topology that omits those rows from agent discovery while preserving approved
legacy/UI intake. Also require denial of direct and chained attempts with no
persisted effects at that boundary. No McpCli filter or inventory amendment was
used in the recheck.

### K12 file receipt evidence

The separate [isolated K12 source candidate](../../verification-folders-k12-candidate/README.md)
ran with issuer-signed credentials and an active schema-v3 catalog. Its
[retained live result](../../verification-folders-k12-candidate/live-boundary-result.json)
applies to that source tuple, not the current-pin loopback recheck or the
Gateway to be selected for enrollment.

| Path | What the isolated run established |
| --- | --- |
| Supported legacy v1 and native HTTP file adds with a signed confidential UI credential | Each route persisted a file mutation event and its receipt-backed body. The fixture read the body using the receipt from each event and compared the exact bytes with the upload. The result records `authorizedUi.legacyAndNativeFileEventsPersisted` and `authorizedUi.exactBodySha256`. |
| Direct Gateway file-command attempts with non-UI credentials | The granted agent and service callers received HTTP 403 before admission. The `denial` result records no command status, admission change, stream append, or SDK receipt/body change across the direct and chained refusal checks. |
| Valid direct raw file command with a receipt | Not qualified. Neither the pre-admission refusal nor the supported HTTP successes show that a valid raw command carrying a receipt can be submitted directly and persist its effects. The [existing C10 receipt-path requirements](../contract/mcpcli-folders-operation-declarations.md#c10-content-receipts) remain open for the retained surface. |

The run did not exercise a standalone legacy client or its token acquisition.
It does not qualify v2, a deployed environment, enrollment, or retirement.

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
`ConfigureProviderBinding` has two independent blockers. The
[positive receiver fixture](../../tests/Hexalith.Folders.Server.Tests/McpCliProcessAdmissionAndAuthorizationTests.cs)
injects the reserved aggregate instead of sending the public
`providerBindingRef` through the Gateway. It supplies `forgejo` as
`providerFamilyRef`, but all currently accepted provider-kind names fall
below the [decorated contract](../../src/Hexalith.Folders.Contracts/Commands/ConfigureProviderBinding.cs)'s
16-character minimum. Ask Folders and EventStore owners for a contract-valid
provider-family representation and generic upstream routing preserving the
public opaque ID.
C04 `ConfigureBranchRefPolicy` additionally needs owner qualification of
retained idempotency records. Keep the C13 promotion hold cited by the
[approved migration plan](https://github.com/Hexalith/Hexalith.AI.Tools/blob/2e591bddc6c951ee8a2018c2bac05755f2f5af00/hexalith-mcpcli-migration-instructions.md#independent-delivery-and-removal-gates).
Before closing the story, prove authorization **before** replay lookup and reconcile
the caller key at Gateway intake in the chosen deployment. C10 receipt-first
archive handling remains a separate retained-surface issue, not permission to
enroll C10.

**Story 5.14's narrowed receiver slice is done, but the enrollment dependency
stays open.** The [signed `/query` suite](../../tests/Hexalith.Folders.Server.Tests/McpCliGatewayQueryHandlersTests.cs)
exercises all 17 registered handlers using Dapr-backed read-model code over a
recording state fixture. The positive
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

The following rows are flagged individually. Each remains `include / replace`
until qualified on the selected Gateway or superseded by a new owner-approved
disposition. None is automatically deferred or dropped.

| Inventory row | Evidence still needed |
| --- | --- |
| C04 `ConfigureBranchRefPolicy` | Owner qualification of retained idempotency records, including trusted equivalent replay, changed-intent conflict, and expiry. |
| C05 `ConfigureProviderBinding` | Admit the exact public payload through both heads, with contract-valid provider-family representation and trusted reserved-actor derivation before admission. Preserve the public ref and deny aliases without protected reads or writes. |
| C13 `RevokeFolderAccess` | Ask the Folders owner to resolve the promotion hold. Separately prove that an authorized revoke persists the intended ACL effect and that denied or revoked callers disclose no protected state and append nothing. |
| Q13 `GetProviderBinding` | Gateway derives the reserved actor from the public ref and signs the actual route. Verify no protected read for tenant or actor aliases. |
| Q35 `ValidateProviderReadiness` | Same public-to-reserved routing proof through the Gateway, including authorized readiness and denial without a protected read. |
| Q07 `GetFolderFileMetadata` | Signed live file-context handler for metadata. |
| Q27 `GlobFolderFiles` | Signed live file-context handler for glob results. |
| Q30 `ListFolderFiles` | Signed live file-context handler for the file listing. |
| Q32 `ReadFileRange` | Signed file-context handler and bounded-window checks. Resolve content versus metadata read-back with the owner. |
| Q33 `SearchFolderFiles` | Signed live file-context search handler. Q34 indexed search does not cover this row. |
| Q01 `GetAuditRecord` | Durable authorized audit-record handler. |
| Q11 `GetOperationTimelineEntry` | Durable authorized point timeline handler. |
| Q16 `GetProviderSupportEvidence` | Durable authorized support-evidence handler with a defined tenant-wide routing scope. |
| Q26 `GetWorkspaceTransitionEvidence` | Durable workspace-transition read model and authorized handler. |
| Q28 `ListAuditTrail` | Durable authorized audit-list handler. |
| Q31 `ListOperationTimeline` | Durable authorized timeline-list handler. |

## Exact Contracts dependency gate

The [exact restore lock](../evidence/mcpcli-folders-handoff/Contracts-2.5.0.lock.json)
for the unpruned `net11.0` graph from published Contracts **2.5.0** has SHA-256
`2275affa65a5f232daca8d4c31aa90d0e08792c05c1d71f7ee8098c0747d1abf`.
This is the standalone package graph.

```text
Hexalith.Folders.Contracts 2.5.0
├── Hexalith.EventStore.Contracts 5.8.0
│   ├── Hexalith.Commons.UniqueIds 3.0.4
│   │   └── ByteAether.Ulid 1.4.2
│   └── ByteAether.Ulid 1.4.2
└── Hexalith.McpCli.Abstractions 5.0.3
```

[Current McpCli policy](https://github.com/Hexalith/Hexalith.McpCli/blob/6ba00dde1c3ab42d79708a49a2136d0a416866b6/tools/dependency-policy.json)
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
No combined enrollment graph exists under the current pins. The
[separate dependency review input](../evidence/mcpcli-folders-handoff/dependency-review-2026-12-03.md)
isolates the override that clears NU1109 and records the exact production and
AppHost lock digests. An EventStore-only override was sufficient for a
diagnostic restore, Release build, and offline Catalog. It did not qualify the
published decoration requirement, source-free launch, or the selected Gateway.
No pin or allowlist was changed.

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

Bind the Gateway release or image digest, exported Catalog digest and
query authority enrollment to that lane. No shared or live Gateway was used
for either current probe.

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
- Run a separate, owner-approved plan-backed live Query vector as well as the
  keyed Command vector. Q29 as the Command plan's postcondition does not
  satisfy the live Query-vector requirement by itself.
- Retain this scenario selection separately from A2. For the selected release,
  approve the exact inventory SHA-256, each vector SHA-256 and each live-plan
  SHA-256 against the published producer release and selected Gateway
  before acceptance of the final McpCli paired release. Inventory 1.1.0 is
  approved at its existing scope, but its release binding and the vector
  and plan hashes are pending. Use at least
  one representative vector per computed **Operation Shape**, with both-head
  loopback request/result parity for every approved vector. Duplicate operation
  vectors, stale vectors and uncovered shapes fail the McpCli gate. Per-operation
  handler, routing and exact wire-type checks stay in Folders. V04 does not
  introduce a content upload path. V07 is caller-key only. V09 uses a new
  manual profile and generic result documents without copying legacy
  credentials, caller claims, or profiles.

## Verification and release decision

Earlier local .NET 11 Release package-mode builds passed with zero warnings
and errors. These completed component runs had zero failures and skips, but
were not rerun as part of the current-pin and launch probes.

| Lane | Passed |
| --- | ---: |
| Contracts McpCli conformance and package closure | 51 |
| PD10 source conformance | 21 |
| Folders EventStore | 231 |
| Server signed `/process` admission and authorization | 14 |
| Server signed `/query` and persisted read-model fixtures | 39 |
| Server human catalog and callback boundaries | 9 + 26 |

Run the [recheck recipe](../evidence/mcpcli-folders-handoff/reproduce-recheck.sh)
from the Folders root with SDK 11.0.100 and the Python dependencies in McpCli's
`tools/conformance-vectors/v1/requirements.txt`. It archives the recorded
Folders, McpCli and Builds sources, reruns the current-pin restore before
diagnostic alignment, reproduces the connected and source-free failures, and
regenerates the standalone Contracts lock. The expected gate exits are
1 (NU1109), 3 (connected K12 visibility), and 1 (CS1503), respectively.
The SHA-256 of the unpublished package in the recheck record identifies that
individual probe build, not a byte-stable release artifact.

```bash
run-with-temp bash docs/evidence/mcpcli-folders-handoff/reproduce-recheck.sh \
  ../mcpcli .artifacts/folders-enrollment-reproduction
```

Resume Story 6.1 when a published producer Contracts/helper pair has connected
AD-23 and source-free startup proof, Folders 5.13 and enrollment-level 5.14
have selected-Gateway evidence, and any needed dependency change has a
separate review. During McpCli enrollment, validate and approve the exact
inventory, vectors and plans against those producer and Gateway inputs. Once
the McpCli pair is published, bind the released versions and source SHAs, the
Catalog digest, the approved hashes, and the live evidence in a final receipt
for Folders owner acceptance of the external node.
No changes to McpCli policy or code, no push, no publication, no release
dispatch, no enrollment and no legacy cutover were performed.
