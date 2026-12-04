# Public v2 and EventStore callback boundary

The [PD10 candidate spine](../../../src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v2.yaml)
already declares `GET /api/v2/folders/{folderId}/acl` (`ListFolderAclEntries`) and
`PUT /api/v2/folders/{folderId}/acl/{aclEntryId}` (`UpdateFolderAclEntry`).
`InitializeOrganizationAclBaseline`, `GrantOrganizationAclPrincipal`, and `RevokeOrganizationAclPrincipal` are enrolled
as separate EventStore commands in the [Folders catalog](../../../src/Hexalith.Folders.Contracts/Routing/FoldersCommandCatalog.cs).
That enrollment is not a public v2 REST declaration.

`POST /query` and `POST /admin/operational-index-metadata` belong to the EventStore
domain-service callback surface. The actual Server pipeline maps them with their
respective SDK workload operation policies. They are intentionally absent from
the public v2 spine, not missing public operations.

[PublicV2CallbackBoundaryTests](../../../tests/Hexalith.Folders.Server.Tests/PublicV2CallbackBoundaryTests.cs)
compares the YAML, the installed catalog declarations, and the production host's endpoint
metadata for the current operation IDs and route spellings. This is snapshot evidence,
not an alias detector for future operations. [FoldersCallbackBoundaryTests](../../../tests/Hexalith.Folders.Server.Tests/FoldersCallbackBoundaryTests.cs)
also exercises the callbacks through the production authentication pipeline, checking absence,
invalid credentials, wrong operation, and an authorized control. This evidence does not
change the [candidate's A6b-pending status](../../../docs/contract/pd10-v2-candidate.md)
or the supported production routes.
