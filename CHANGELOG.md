# Changelog

## v1.3.2 file mutation migration

Starting with v1.3.2, add, change, and remove requests require `expectedLockFence` and
`expectedFileVersion`. Read `lockFence` from the current workspace lock status. For a change or
remove, use the current `version` from file metadata and optionally supply its `fileId` as
`ownerFileId`. For an add, use version zero. Refresh observations after a lock or file version
changes and derive the idempotency key for the new request.

Send JSON inline bytes through 262,144 decoded bytes. For larger add or change requests through
1,048,576 bytes, send multipart form data with JSON `metadata` followed by the actual `content` bytes.
JSON `PutFileStream` requests return HTTP 400 `content_evidence_invalid`. Pass the actual stream
to `UploadWorkspaceFileAsync` when migrating from descriptor-only Client helpers.

See the [workspace content authority guide](docs/operations/workspace-content-authority.md) for
transport, fencing, and retention details.
