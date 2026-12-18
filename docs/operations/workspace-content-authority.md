# Workspace content authority

The EventStore DomainService content SDK owns physical bodies and its separate metadata ledger. Folders
events retain verified receipts, content hashes, lengths, versions and policy digests. Bodies never belong
in events, snapshots, projections, audit output or disposable working copies. Debug qualification uses the
root-declared EventStore source dependency; no package version or submodule pin is changed by this story.

Production requires an explicit `Folders:WorkspaceFilePolicy` configuration. Set `Version` to `1.1.0`,
`ProtectionMode` to `non_confidential`, and a finite `Includes` allowlist. Optional `Excludes`, `Restricted`
and `MetadataOnly` arrays use the approved workspace-root glob grammar. The combined rule count is 1–100,
each rule is at most 256 characters and the combined character limit is 25,600. There is no permissive
default. Missing, invalid or changing policy fails closed. `confidential_cleartext_required` rejects durable
execution before upload; the Story 12.7 token capability is required before such execution can be enabled.

The v1 add and change routes accept JSON inline content through 262,144 decoded bytes. From 262,145 bytes,
send `multipart/form-data` with exactly two ordered parts. The first part, `metadata`, is a
JSON document of at most 16 KiB with `transportOperation: PutFileStream`, a top-level `contentHashReference`
and `byteLength`, and `streamDescriptor` with `mediaType` and `declaredLength`. The second part, `content`,
carries the actual bytes. Q2 limits the **entire serialized request** to 1,048,576 bytes, inclusive.
Subtract metadata, headers and multipart delimiters from that budget. A full 1 MiB file cannot fit.
The SDK checks the complete envelope before sending. The server verifies observed length and SHA-256 before a replay or upload. A JSON
`PutFileStream` request returns 400 `content_evidence_invalid`. The Client's `UploadWorkspaceFileAsync`
helper chooses inline or multipart transport using the actual stream. Public v2 stays disabled.

The v1.3.2 migration requires `expectedLockFence` and `expectedFileVersion` on add, change, and remove.
Use the `lockFence` observed from lock status and the `version` observed from context metadata. An add uses
file version zero. A change or removal can additionally supply the observed `fileId` as `ownerFileId`.
An expired held lease returns 410 `lock_expired`. A different or closed holder returns 409
`lock_not_owned`, and a stale fence or file version returns 409 `concurrency_conflict`. The idempotency
equivalence fields include the observed fences and the optional owner file identity for change and removal.

The internal `MutateFiles` actor command also accepts `{requestSchemaVersion, workspaceId, taskId, items}` with
1–100 caller-ordered metadata/receipt items and at most 10,485,760 add/change bytes. Operation IDs and paths
must be unique under ordinal-ignore-case comparison. All path, authorization, receipt and version checks
finish before one SDK preparation and one transactional EventStore event append. It has no public batch route.
Unresolved preparations remain unreadable and protected. Recovery checks the exact source binding first.
An exact retained terminal rejection or timeout without an accepted append resolves the preparation as rejected.
A missing status leaves the preparation pending for operator investigation.

Content administration uses authenticated `POST
/api/v1/folders/{folderId}/workspaces/{workspaceId}/content/disposition` with JSON
`{"receiptId":"content_<64 lower hex>","operation":"hold|release|abandon|apply"}`. This separate administrative
transport requires current `manage_folder_access` authority on every SDK operation; possession of a receipt
grants no authority. Success is HTTP 200 `{"accepted":true,"erased":false}` (or `erased:true` after physical
deletion). Safe authorization denial is 404; conflicts are 409; unavailable authoritative evidence is 503.
No path, byte or credential is included in errors. This route is independent of the one-item file operation
contract and enables no public v2 operation.
Its exact transport schema is [workspace-content-administration-v1.yaml](../contract/workspace-content-administration-v1.yaml).

`hold` and `release` use the SDK's content-specific hold ledger. `abandon` only seals an upload that never
became associated work; assigned tasks instead require authoritative terminal proof. `apply` reconciles
publication and evaluates the approved P7D disposition. It never erases live references, active or unresolved
work, held bytes or bytes without a complete fresh epoch. Release starts a fresh epoch. Immediate logical
suppression is independent of physical erasure. Unrelated appends and other receipts' grants preserve a
receipt's epoch. Resumed work and relevant reference or terminal changes require a fresh epoch. At erasure,
the SDK reserves the receipt against new holds and references. Folders submits the operator's correlation
with the exact source head to the owning actor and reconfirms eligibility after the actor grants disposal.
The change from folder-head epochs to receipt-specific epochs requires a fresh P7D interval for cleanup
already pending at migration.
See [retention and tenant deletion](retention-and-tenant-deletion.md) for the authoritative-body class.

Tree, metadata, glob, search, and range use current task-scoped authority and source-bound metadata.
Paths are classified before response ordering and counts. Binary, invalid
UTF-8 and prohibited controls preserve their exact mutation bytes but are metadata only. All context reads
are bounded and fail closed for missing/corrupt bodies, source drift, policy drift, timeouts or unavailable
authority. A truncated result has no continuation token; callers refine their query.
