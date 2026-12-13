# Idempotency and Adapter Parity Rules

status: OQ8 design approved; runtime and production evidence pending
source inputs: OQ8 design 1.0.0, Contract Spines v1/v2, C3 retention, architecture Adapter Parity Contract, C13 generator
last reviewed: 2026-10-03

## Partition vs Payload Equivalence

The managed tenant and opaque key identify the EventStore admission partition. The operation, canonical target, normalized payload/options, policy version, delegated task scope, and behavior-affecting credential scope identify intent within that partition. The Contract Spine declares the payload field paths for each operation:

- **Server-derived identity and scope** — The managed tenant comes from current authorization; credential and delegated task scope participate in intent equivalence only when they affect behavior. Public extensions never select the partition, digest, tier, or trusted scope.
- **Payload-derived equivalence fields** — Fields that appear in the request schema (body, path, or non-tenant headers) and contribute to semantic intent. These are the ones listed in `x-hexalith-idempotency-equivalence`, lexicographically ordered.

OpenAPI Contract Spine field-name mapping (Story 1.5 row name → Story 1.7 OpenAPI field path):

| Story 1.5 row name | Story 1.7 OpenAPI field path | Notes |
|---|---|---|
| `folder_name` | `folder_metadata.display_name` | 1.7 routes naming through the `FolderMetadata` schema. |
| `archive_reason_class` | `archive_reason_code` | 1.7 narrows the enum at the contract level. |
| `repository_identity` | `external_repository_ref` | 1.7 uses an opaque reference, not a structured identity object. |
| `provider_binding_reference` | `provider_binding_ref` | Naming alignment only. |
| `branch_ref_policy` (structural) | `branch_ref_policy.policy_ref` plus `branch_ref_policy.default_ref`, `branch_ref_policy.allowed_ref_patterns`, `branch_ref_policy.protected_ref_patterns` | Each policy attribute is its own equivalence path so replay with changed contents fails fast. |

Generated SDK helpers mirror the Spine's declared payload fields. EventStore remains the authority for tenant/key admission and compares a descriptor built by a registered server adapter after authorization and canonical validation.

The inventory below is derived from the v2 Contract Spine. The historical v1 Spine remains byte-stable under its approved PD10 fingerprint; aligning its new OQ8 behavior metadata requires governed reapproval. The parity generator requires both a mandatory `Idempotency-Key` wire header and matching key metadata on each mutation, together with equivalence fields, a fixed tier, canonical conflict and expiry, and all five behavior cells. Reads must declare canonical rejection and must not advertise even an optional key header. The previous-spine snapshot detects changes to these rules even when the new metadata is well-formed.

## Current Generated OQ8 Inventory

The row set is generated from the Contract Spine; the current snapshot contains 14 mutations and 35 reads. C13 and tests use the live inventory, so these counts are descriptive.

**M5** means: a new key executes once; a live equivalent request replays the same logical result; a live different request returns metadata-only `idempotency_conflict`; either expired intent returns the identical metadata-only `idempotency_key_expired`. The expired result is HTTP 409, CLI 76, MCP kind `idempotency_key_expired`, `retryable = false`, and `clientAction = refresh_state_then_submit_with_new_key`.

**R** means any supplied `Idempotency-Key` returns `idempotency_key_not_allowed` before query, projection, provider, audit, diagnostic, or content source work. The rejection is HTTP 400 with canonical `validation_error` category.

Mutation replay results remain available for 24 hours after terminal finalization; commit results remain available for seven calendar years. At `now >= expiresAt`, EventStore atomically compacts the result and intent to minimal consumed-key evidence retained for the tenant lifetime plus 400 days after approved deletion, subject to legal hold. Current authorization precedes every key disposition; corruption, legacy uncertainty, and unavailable state fail closed. See `docs/exit-criteria/oq8-idempotency-design.md` for the approved state machine.

| Operation | Kind | Tier | Spine equivalence fields | Matrix |
| --- | --- | --- | --- | --- |
| `AddFile` | mutation | mutation | `content_hash_reference`, `file_operation_kind`, `operation_id`, `path_metadata`, `path_policy_class`, `task_id`, `workspace_id` | M5 |
| `ArchiveFolder` | mutation | mutation | `archive_reason_code`, `folder_id`, `request_schema_version` | M5 |
| `BindRepository` | mutation | mutation | `branch_ref_policy.policy_ref`, `external_repository_ref`, `folder_id`, `provider_binding_ref` | M5 |
| `ChangeFile` | mutation | mutation | `content_hash_reference`, `file_operation_kind`, `operation_id`, `path_metadata`, `path_policy_class`, `task_id`, `workspace_id` | M5 |
| `CommitWorkspace` | mutation | commit | `author_metadata_reference`, `branch_ref_target`, `changed_path_metadata_digest`, `commit_message_classification`, `operation_id`, `task_id`, `workspace_id` | M5 |
| `ConfigureBranchRefPolicy` | mutation | mutation | `branch_ref_policy.allowed_ref_patterns`, `branch_ref_policy.default_ref`, `branch_ref_policy.policy_ref`, `branch_ref_policy.protected_ref_patterns`, `folder_id`, `repository_binding_id` | M5 |
| `ConfigureProviderBinding` | mutation | mutation | `capability_profile_ref`, `non_secret_credential_reference`, `provider_binding_ref`, `provider_family_ref` | M5 |
| `CreateFolder` | mutation | mutation | `folder_metadata.display_name`, `parent_folder_id`, `request_schema_version` | M5 |
| `CreateRepositoryBackedFolder` | mutation | mutation | `branch_ref_policy.policy_ref`, `branch_ref_policy.repository_binding_id`, `folder_id`, `folder_metadata.display_name`, `provider_binding_ref`, `repository_profile_ref` | M5 |
| `GetAuditRecord` | read | — | — | R |
| `GetBranchRefPolicy` | read | — | — | R |
| `GetCommitEvidence` | read | — | — | R |
| `GetDirtyStateDiagnostics` | read | — | — | R |
| `GetEffectivePermissions` | read | — | — | R |
| `GetFailedOperationDiagnostics` | read | — | — | R |
| `GetFolderFileMetadata` | read | — | — | R |
| `GetFolderIndexingStatus` | read | — | — | R |
| `GetFolderLifecycleStatus` | read | — | — | R |
| `GetLockDiagnostics` | read | — | — | R |
| `GetOperationTimelineEntry` | read | — | — | R |
| `GetProjectionFreshness` | read | — | — | R |
| `GetProviderBinding` | read | — | — | R |
| `GetProviderOutcome` | read | — | — | R |
| `GetProviderStatusDiagnostics` | read | — | — | R |
| `GetProviderSupportEvidence` | read | — | — | R |
| `GetReadinessDiagnostics` | read | — | — | R |
| `GetReconciliationStatus` | read | — | — | R |
| `GetRepositoryBinding` | read | — | — | R |
| `GetSyncStatusDiagnostics` | read | — | — | R |
| `GetTaskStatus` | read | — | — | R |
| `GetWorkspaceCleanupStatus` | read | — | — | R |
| `GetWorkspaceLock` | read | — | — | R |
| `GetWorkspaceRetryEligibility` | read | — | — | R |
| `GetWorkspaceStatus` | read | — | — | R |
| `GetWorkspaceTransitionEvidence` | read | — | — | R |
| `GlobFolderFiles` | read | — | — | R |
| `ListAuditTrail` | read | — | — | R |
| `ListFolderAclEntries` | read | — | — | R |
| `ListFolderFiles` | read | — | — | R |
| `ListOperationTimeline` | read | — | — | R |
| `LockWorkspace` | mutation | mutation | `folder_id`, `lock_intent`, `requested_lease_seconds`, `task_id`, `workspace_id` | M5 |
| `PrepareWorkspace` | mutation | mutation | `branch_ref_policy_ref`, `folder_id`, `repository_binding_id`, `task_id`, `workspace_id`, `workspace_policy_ref` | M5 |
| `ReadFileRange` | read | — | — | R |
| `ReleaseWorkspaceLock` | mutation | mutation | `folder_id`, `lock_id`, `lock_ownership_proof`, `task_id`, `workspace_id` | M5 |
| `RemoveFile` | mutation | mutation | `file_operation_kind`, `operation_id`, `path_metadata`, `path_policy_class`, `task_id`, `workspace_id` | M5 |
| `SearchFolderFiles` | read | — | — | R |
| `SearchFolderIndexedFiles` | read | — | — | R |
| `UpdateFolderAclEntry` | mutation | mutation | `acl_entry_id`, `effect`, `folder_id`, `permission_level`, `subject_ref` | M5 |
| `ValidateProviderReadiness` | read | — | — | R |

## Decision Record

Finalized MVP rules:

- Tenant-scoped idempotency equivalence is mandatory for every mutating command. Equivalent replay requires the same authoritative tenant, same operation intent, same semantic request, same target resource identity, same behavior-affecting credential scope, and same idempotency key.
- Mutating commands require `Idempotency-Key`. Same key plus equivalent payload returns the same logical result. Same key plus different payload returns canonical `idempotency_conflict`. After replay-result retention expires, equivalent or different reuse of the old key returns canonical `idempotency_key_expired` (`retryable = false`, `clientAction = refresh_state_then_submit_with_new_key`) and never executes as new work.
- Non-mutating operations do not accept `Idempotency-Key`; they still require correlation behavior, authorization parity, safe denial shape, audit metadata, and read-consistency classification.
- SDK is the typed canonical client. REST and SDK own transport parity. CLI and MCP are behavioral wrappers that keep pre-SDK validation, post-SDK error projection, idempotency-key sourcing, correlation sourcing, task ID sourcing, credential sourcing, CLI exit codes, and MCP failure kinds testable.
- Examples and fixtures are metadata-only. They must not include file contents, diffs, provider tokens, credential material, raw provider payloads, production URLs, generated context payloads, or unauthorized resource existence.
- `Hexalith.Folders.Contracts` remains behavior-free. Rules and schemas may describe future generation behavior, but generated `ComputeIdempotencyHash()` helpers and runtime persistence belong to later stories.

Deferred work:

- Story 1.6 owns OpenAPI 3.1 path, schema, header, Problem Details, and shared extension vocabulary shape.
- Story 1.12 owns generated SDK method signatures, NSwag wiring, and generated `ComputeIdempotencyHash()` helpers.
- Stories 1.7 through 1.11 own operation-group Contract Spine details.
- Story 1.13 owns final `tests/fixtures/parity-contract.yaml` row generation and C13 oracle consumption.
- Epic 4 owns runtime idempotency persistence, workspace lifecycle behavior, provider side effects, and reconciliation behavior.
- Epic 5 owns final SDK, CLI, and MCP implementations and behavioral parity tests.

Human-decision state:

- C3 retention values are proposed workshop values and need Legal + PM approval before Story 1.6 treats them as binding Contract Spine defaults. Commit idempotency TTL references the proposed C3 audit metadata retention class and remains approval-dependent.
- C4 input limits are proposed workshop values and need PM approval before Story 1.6 writes binding schema limits. This document records the C4 classes and bounds as the current Phase 0.5 input, not as implementation code.
- Operation IDs for Phase 1 inventory candidates are stable planning names only until Story 1.6+ freezes exact OpenAPI operation IDs.

Parser-policy classification for future canonicalization:

| input_case | classification | rationale | deferred_owner |
|---|---|---|---|
| duplicate JSON keys | parser-rejected | Ambiguous semantic payload; adapters must not guess which duplicate key wins. | Story 1.6 schema/error mapping |
| null versus omitted values | non-equivalent unless schema declares default equivalence | Null is an explicit semantic value; omitted is absent input. | Story 1.12 canonical helper generation |
| percent-encoded path equivalence | equivalent only after a single safe decode maps to the same normalized path metadata | Prevents encoded traversal and double-decode ambiguity. | Story 1.9 path contracts and Story 1.12 helpers |
| Unicode normalization form | equivalent only through generated helper normalization for fields declared normalization-insensitive | Callers and adapters must not hand-roll Unicode canonicalization. | Story 1.12 helpers |
| casing-sensitive identifiers | non-equivalent by default | Tenant IDs, folder IDs, operation IDs, task IDs, lock tokens, and opaque provider references preserve declared casing. | Story 1.6 schema vocabulary |
| ULID casing | equivalent only for fields explicitly declared ULID-typed | Crockford Base32 casing may normalize for typed ULIDs, not arbitrary strings. | Story 1.12 helpers |

## Operation Inventory

| operation_id | inventory_status | operation_family | mutating | idempotency_requirement | read_consistency_class | resource_scope | authoritative_tenant_source | identity_requirements | lock_requirement | state_or_projection_family | canonical_error_categories | audit_metadata_keys | parity_surfaces | deferred_owner |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `ValidateProviderReadiness` | MVP approved | query/status operation | no | non-mutating-does-not-accept-idempotency-key | eventually-consistent | tenant/provider binding readiness evidence | authenticated tenant context and EventStore envelope | correlation_id, provider_binding_reference | none | provider readiness evidence projection | credential_missing, tenant_access_denied, provider_failure_known, provider_outcome_unknown, unsupported_provider_capability, validation_error | tenant_id, provider_id, readiness_status, correlation_id | REST, SDK, CLI, MCP | Story 1.7 contract group |
| `CreateFolder` | MVP approved | mutating command | yes | required idempotency key with tenant-scoped equivalence | n/a | tenant/folder lifecycle | authenticated tenant context and EventStore envelope | correlation_id, idempotency_key, folder_parent_id, folder_name | none | folder lifecycle aggregate/projection | tenant_access_denied, folder_acl_denied, duplicate_binding, validation_error, idempotency_conflict, idempotency_key_expired | tenant_id, folder_id, lifecycle_state, correlation_id | REST, SDK, CLI, MCP | Story 1.7 contract group |
| `CreateRepositoryBackedFolder` | MVP approved | mutating command | yes | required idempotency key with tenant-scoped equivalence | n/a | tenant/folder/provider repository provisioning | authenticated tenant context and EventStore envelope | correlation_id, task_id, idempotency_key, folder_id, provider_binding_reference, repository_profile_reference | none | repository binding aggregate/projection | authentication_failure, tenant_access_denied, provider_readiness_failed, repository_conflict, unsupported_provider_capability, unknown_provider_outcome, failed_operation, reconciliation_required, validation_error, idempotency_conflict, idempotency_key_expired | tenant_id, folder_id, provider_id, repository_binding_id, binding_status, correlation_id | REST, SDK, CLI, MCP | Story 3.6 |
| `BindRepository` | MVP approved | mutating command | yes | required idempotency key with tenant-scoped equivalence | n/a | tenant/folder/provider repository binding | authenticated tenant context and EventStore envelope | correlation_id, task_id, idempotency_key, folder_id, provider_binding_reference, repository_identity | none | repository binding aggregate/projection | tenant_access_denied, folder_acl_denied, credential_reference_missing, provider_permission_insufficient, provider_rate_limited, repository_conflict, duplicate_binding, validation_error, idempotency_conflict, idempotency_key_expired | tenant_id, folder_id, provider_id, repository_binding_id, binding_status, correlation_id | REST, SDK, CLI, MCP | Story 3.7 |
| `PrepareWorkspace` | MVP approved | mutating command | yes | required idempotency key with tenant-scoped equivalence | n/a | tenant/folder/task/workspace | authenticated tenant context and EventStore envelope | correlation_id, idempotency_key, task_id, folder_id, repository_binding_id | none | workspace lifecycle C6 state | tenant_access_denied, folder_acl_denied, workspace_not_ready, provider_failure_known, provider_outcome_unknown, reconciliation_required, validation_error, idempotency_conflict, idempotency_key_expired | tenant_id, folder_id, task_id, workspace_state, correlation_id | REST, SDK, CLI, MCP | Story 1.8 contract group |
| `LockWorkspace` | MVP approved | mutating command | yes | required idempotency key with tenant-scoped equivalence | n/a | tenant/folder/task/workspace lock | authenticated tenant context and EventStore envelope | correlation_id, idempotency_key, task_id, workspace_id, lock_intent | workspace must be ready or lockable per C6 | workspace lock C6 state | tenant_access_denied, folder_acl_denied, workspace_locked, state_transition_invalid, validation_error, idempotency_conflict, idempotency_key_expired | tenant_id, folder_id, task_id, lock_status, correlation_id | REST, SDK, CLI, MCP | Story 1.8 contract group |
| `ReleaseWorkspaceLock` | MVP approved | mutating command | yes | required idempotency key with tenant-scoped equivalence | n/a | tenant/folder/task/workspace lock | authenticated tenant context and EventStore envelope | correlation_id, idempotency_key, task_id, workspace_id, lock_token_or_owner | active lock token or owner required when applicable | workspace lock C6 state | tenant_access_denied, folder_acl_denied, workspace_locked, state_transition_invalid, validation_error, idempotency_conflict, idempotency_key_expired | tenant_id, folder_id, task_id, lock_status, correlation_id | REST, SDK, CLI, MCP | Story 1.8 contract group |
| `AddFile` | MVP approved | mutating command | yes | required idempotency key and operation_id with tenant-scoped equivalence | n/a | tenant/folder/task/workspace/path | authenticated tenant context and EventStore envelope | correlation_id, idempotency_key, task_id, workspace_id, operation_id, path_metadata | held workspace lock required | file mutation C6 state | tenant_access_denied, folder_acl_denied, workspace_locked, path_validation_failed, input_limit_exceeded, file_policy_unavailable, file_operation_failed, validation_error, idempotency_conflict, idempotency_key_expired | tenant_id, folder_id, task_id, operation_id, path_policy_class, correlation_id | REST, SDK, CLI, MCP | Story 1.9 contract group; OQ2 policy 1.1.0 |
| `ChangeFile` | MVP approved | mutating command | yes | required idempotency key and operation_id with tenant-scoped equivalence | n/a | tenant/folder/task/workspace/path | authenticated tenant context and EventStore envelope | correlation_id, idempotency_key, task_id, workspace_id, operation_id, path_metadata | held workspace lock required | file mutation C6 state | tenant_access_denied, folder_acl_denied, workspace_locked, path_validation_failed, input_limit_exceeded, file_policy_unavailable, file_operation_failed, validation_error, idempotency_conflict, idempotency_key_expired | tenant_id, folder_id, task_id, operation_id, path_policy_class, correlation_id | REST, SDK, CLI, MCP | Story 1.9 contract group; OQ2 policy 1.1.0 |
| `RemoveFile` | MVP approved | mutating command | yes | required idempotency key and operation_id with tenant-scoped equivalence | n/a | tenant/folder/task/workspace/path | authenticated tenant context and EventStore envelope | correlation_id, idempotency_key, task_id, workspace_id, operation_id, path_metadata | held workspace lock required | file mutation C6 state | tenant_access_denied, folder_acl_denied, workspace_locked, path_validation_failed, file_policy_unavailable, file_operation_failed, validation_error, idempotency_conflict, idempotency_key_expired | tenant_id, folder_id, task_id, operation_id, path_policy_class, correlation_id | REST, SDK, CLI, MCP | Story 1.9 contract group; OQ2 policy 1.1.0 |
| `CommitWorkspace` | MVP approved | mutating command | yes | required idempotency key and commit operation_id with C3 TTL tier | n/a | tenant/folder/task/workspace/branch | authenticated tenant context and EventStore envelope | correlation_id, idempotency_key, task_id, workspace_id, operation_id, branch_ref_target | held or releasable workspace lock per C6 | commit/reconciliation C6 state | tenant_access_denied, folder_acl_denied, dirty_workspace, commit_failed, provider_failure_known, provider_outcome_unknown, reconciliation_required, validation_error, idempotency_conflict, idempotency_key_expired | tenant_id, folder_id, task_id, operation_id, changed_path_digest, correlation_id | REST, SDK, CLI, MCP | Story 1.10 contract group |
| `GetWorkspaceStatus` | MVP approved | query/status operation | no | non-mutating-does-not-accept-idempotency-key | read-your-writes | tenant/folder/task/workspace status | authenticated tenant context and EventStore envelope | correlation_id, task_id or workspace_id | none | accepted command state plus projection freshness | tenant_access_denied, folder_acl_denied, read_model_unavailable, not_found | tenant_id, folder_id, task_id, workspace_state, projection_watermark, correlation_id | REST, SDK, CLI, MCP | Story 1.10 contract group |
| `GetWorkspaceCleanupStatus` | MVP approved | query/status operation | no | non-mutating-does-not-accept-idempotency-key | read-your-writes | tenant/folder/task/workspace cleanup visibility | authenticated tenant context and EventStore envelope | correlation_id, optional task_id, workspace_id | none | cleanup status projection without repair automation | tenant_access_denied, folder_acl_denied, read_model_unavailable, projection_stale, projection_unavailable, not_found | tenant_id, folder_id, task_id, workspace_id, cleanup_status, reason_code, retryability, projection_watermark, correlation_id | REST, SDK, CLI, MCP | Story 4.10 |
| `ListFolderFiles` | MVP approved | context query | no | non-mutating-does-not-accept-idempotency-key | snapshot-per-task | tenant/folder/task/path metadata | authenticated tenant context and EventStore envelope | correlation_id, folder_id, optional task_id, path_policy | none | context-query snapshot metadata | tenant_access_denied, folder_acl_denied, path_validation_failed, input_limit_exceeded, response_limit_exceeded, query_timeout, read_model_unavailable, file_policy_unavailable | tenant_id, folder_id, query_family, result_count, truncation, correlation_id | REST, SDK, CLI, MCP | Story 1.9 contract group; OQ2 policy 1.1.0 |
| `SearchFolderFiles` | MVP approved | context query | no | non-mutating-does-not-accept-idempotency-key | snapshot-per-task | tenant/folder/task/search metadata | authenticated tenant context and EventStore envelope | correlation_id, folder_id, optional task_id, search_policy | none | content-eligible metadata only | tenant_access_denied, folder_acl_denied, path_validation_failed, input_limit_exceeded, response_limit_exceeded, query_timeout, read_model_unavailable, file_policy_unavailable | tenant_id, folder_id, query_family, result_count, truncation, correlation_id | REST, SDK, CLI, MCP | Story 1.9 contract group; OQ2 policy 1.1.0 |
| `ReadFileRange` | MVP approved | context query | no | non-mutating-does-not-accept-idempotency-key | snapshot-per-task | tenant/folder/task/path/range metadata | authenticated tenant context and EventStore envelope | correlation_id, folder_id, optional task_id, path_policy, byte_range | none | bounded file-context metadata | tenant_access_denied, folder_acl_denied, path_validation_failed, input_limit_exceeded, query_timeout, read_model_unavailable, range_unsatisfiable, file_policy_unavailable | tenant_id, folder_id, query_family, requested_bytes, accepted_bytes, correlation_id | REST, SDK, CLI, MCP | Story 1.9 contract group; OQ2 policy 1.1.0 |
| `GetAuditTrail` | MVP approved | audit operation | no | non-mutating-does-not-accept-idempotency-key | eventually-consistent | tenant/folder/task/audit metadata | authenticated tenant context and EventStore envelope | correlation_id, audit_scope, pagination | none | audit projection with C3 awareness | tenant_access_denied, folder_acl_denied, audit_access_denied, read_model_unavailable, input_limit_exceeded, redacted | tenant_id, audit_scope, event_count, retention_class, correlation_id | REST, SDK, CLI, MCP | Story 1.11 contract group |
| `GetEffectivePermissions` | Phase 1 inventory candidate | query/status operation | no | non-mutating-does-not-accept-idempotency-key | read-your-writes | tenant/folder ACL projection | authenticated tenant context and EventStore envelope | correlation_id, subject_reference, folder_id | none | authorization projection | tenant_access_denied, folder_acl_denied, read_model_unavailable, redacted | tenant_id, folder_id, subject_class, permission_count, correlation_id | REST, SDK, CLI, MCP | Story 2.5 exact operation freeze |
| `ArchiveFolder` | Phase 1 inventory candidate | mutating command | yes | required idempotency key with tenant-scoped equivalence | n/a | tenant/folder lifecycle archive | authenticated tenant context and EventStore envelope | correlation_id, idempotency_key, folder_id, archive_reason_class | none | folder lifecycle aggregate/projection | tenant_access_denied, folder_acl_denied, state_transition_invalid, validation_error, idempotency_conflict, idempotency_key_expired | tenant_id, folder_id, archive_status, correlation_id | REST, SDK, CLI, MCP | Story 2.8 exact operation freeze |
| `GetFolderLifecycleStatus` | Phase 1 inventory candidate | query/status operation | no | non-mutating-does-not-accept-idempotency-key | eventually-consistent | tenant/folder lifecycle projection | authenticated tenant context and EventStore envelope | correlation_id, folder_id | none | folder lifecycle projection | tenant_access_denied, folder_acl_denied, read_model_unavailable, not_found, redacted | tenant_id, folder_id, lifecycle_state, projection_watermark, correlation_id | REST, SDK, CLI, MCP | Story 2.7 exact operation freeze |
| `GetProviderSupportEvidence` | Phase 1 inventory candidate | query/status operation | no | non-mutating-does-not-accept-idempotency-key | eventually-consistent | tenant/provider capability evidence | authenticated tenant context and EventStore envelope | correlation_id, provider_binding_reference | none | provider support evidence projection | credential_missing, tenant_access_denied, provider_failure_known, provider_outcome_unknown, unsupported_provider_capability, redacted | tenant_id, provider_id, capability_class, correlation_id | REST, SDK, CLI, MCP | Story 3.9 exact operation freeze |
| `GetOperationTimeline` | Phase 1 inventory candidate | audit operation | no | non-mutating-does-not-accept-idempotency-key | eventually-consistent | tenant/folder/task timeline metadata | authenticated tenant context and EventStore envelope | correlation_id, folder_id, task_id or operation_id, pagination | none | audit/timeline projection with C3 awareness | tenant_access_denied, folder_acl_denied, audit_access_denied, read_model_unavailable, input_limit_exceeded, redacted | tenant_id, folder_id, task_id, timeline_count, retention_class, correlation_id | REST, SDK, CLI, MCP | Story 6.1 exact operation freeze |
| `ListOperationsConsoleFolders` | Phase 1 inventory candidate | operations-console projection query | no | non-mutating-does-not-accept-idempotency-key | eventually-consistent | tenant operations-console folder projection | authenticated tenant context and EventStore envelope | correlation_id, operator_subject | none | read-only operations-console projection | tenant_access_denied, folder_acl_denied, read_model_unavailable, redacted | tenant_id, operator_subject_class, projection_watermark, correlation_id | REST, SDK, CLI, MCP, UI | Story 6.2 exact operation freeze |
| `GetOperationsConsoleWorkspace` | Phase 1 inventory candidate | operations-console projection query | no | non-mutating-does-not-accept-idempotency-key | eventually-consistent | tenant/folder/task operations-console projection | authenticated tenant context and EventStore envelope | correlation_id, folder_id, task_id or workspace_id | none | read-only operations-console projection | tenant_access_denied, folder_acl_denied, read_model_unavailable, redacted | tenant_id, folder_id, task_id, projection_watermark, correlation_id | REST, SDK, CLI, MCP, UI | Story 6.6 exact operation freeze |
| `GetOperationsConsoleAuditTimeline` | Phase 1 inventory candidate | operations-console projection query | no | non-mutating-does-not-accept-idempotency-key | eventually-consistent | tenant/folder/audit operations-console projection | authenticated tenant context and EventStore envelope | correlation_id, folder_id, audit_scope, pagination | none | read-only operations-console audit projection | tenant_access_denied, folder_acl_denied, audit_access_denied, read_model_unavailable, redacted | tenant_id, folder_id, audit_scope, projection_watermark, correlation_id | REST, SDK, CLI, MCP, UI | Story 6.8 exact operation freeze |

## Mutating Command Equivalence

Field names in `x_hexalith_idempotency_equivalence` are ordered lexicographically. They describe future `x-hexalith-idempotency-equivalence` values; Story 1.12 generated helpers own actual hash computation.

| operation_id | idempotency_key_rule | idempotency_key_sourcing | x_hexalith_idempotency_equivalence | idempotency_ttl_tier | duplicate_equivalent_outcome | conflicting_payload_outcome | correlation_behavior | task_identity_behavior | parser_policy | negative_examples | deferred_owner |
|---|---|---|---|---|---|---|---|---|---|---|---|
| `CreateFolder` | required | REST header; SDK caller or provider; CLI flag or allow-auto-key; MCP input | `credential_scope_class, folder_name, parent_folder_id, request_schema_version, tenant_id` | mutation-24h | same logical folder creation result without duplicate events | `idempotency_conflict` with safe metadata-only denial | correlation_id echoed or generated per adapter | not task-scoped | duplicate keys rejected; null parent differs from omitted only if schema declares default; folder names casing-sensitive | cross-tenant key reuse; changed payload semantics; changed credential scope; missing idempotency key; malformed idempotency key; non-equivalent replay | Story 1.7 and Story 1.12 |
| `CreateRepositoryBackedFolder` | required | REST header; SDK caller or provider; CLI flag or allow-auto-key; MCP input | `branch_ref_policy, credential_scope_class, folder_id, folder_metadata, provider_binding_reference, repository_binding_id, repository_profile_reference, tenant_id` | mutation-24h | same logical repository provisioning request without duplicate events or provider writes | `idempotency_conflict` with no provider target, credential, or repository metadata reveal | correlation_id echoed or generated per adapter | task_id required and caller-provided | folder_id, repository binding, provider binding, repository profile, and branch policy refs are opaque casing-sensitive identifiers; repository profile contents stay outside the fingerprint | cross-tenant key reuse; changed payload semantics; changed credential scope; changed folder identity; changed repository binding identity; missing idempotency key; malformed idempotency key; non-equivalent replay | Story 3.6 and Story 1.12 |
| `BindRepository` | required | REST header; SDK caller or provider; CLI flag or allow-auto-key; MCP input | `branch_ref_policy, credential_scope_class, folder_id, provider_binding_reference, repository_identity, tenant_id` | mutation-24h | same logical repository binding result without duplicate provider writes | `idempotency_conflict` with no prior repository metadata reveal | correlation_id echoed or generated per adapter | task_id required and caller-provided | repository identity is casing-sensitive unless provider capability declares otherwise; repository binding identity is derived from safe tenant/folder/provider/repository/policy fields | cross-tenant key reuse; changed payload semantics; changed credential scope; non-equivalent replay | Story 3.7 and Story 1.12 |
| `PrepareWorkspace` | required | REST header; SDK caller or provider; CLI flag or allow-auto-key; MCP input | `branch_ref_policy, credential_scope_class, folder_id, provider_binding_reference, task_id, tenant_id, workspace_policy_class` | mutation-24h | same workspace preparation status; unknown provider outcome remains reconciliation-bound | `idempotency_conflict` | correlation_id echoed or generated per adapter | task_id required and caller-provided | task_id and folder_id are opaque casing-sensitive identifiers | cross-tenant key reuse; changed payload semantics; changed credential scope; post-SDK service failure | Story 1.8 and Story 1.12 |
| `LockWorkspace` | required | REST header; SDK caller or provider; CLI flag or allow-auto-key; MCP input | `lease_policy_class, lock_intent, task_id, tenant_id, workspace_id` | mutation-24h | same lock result and lock evidence when equivalent | `idempotency_conflict` or deterministic workspace lock conflict if key differs | correlation_id echoed or generated per adapter | task_id required and caller-provided | lock intent is casing-sensitive enum after schema validation | changed payload semantics; changed credential scope; pre-SDK validation failure | Story 1.8 and Story 1.12 |
| `ReleaseWorkspaceLock` | required | REST header; SDK caller or provider; CLI flag or allow-auto-key; MCP input | `lock_owner_reference, lock_token_reference, release_intent, task_id, tenant_id, workspace_id` | mutation-24h | same release result; repeated equivalent release is stable | `idempotency_conflict` | correlation_id echoed or generated per adapter | task_id required and caller-provided | lock token is never logged and is compared as opaque metadata reference | changed payload semantics; changed credential scope; malformed idempotency key | Story 1.8 and Story 1.12 |
| `AddFile` | required plus operation_id | REST header and operation_id field; SDK caller or provider; CLI flag or allow-auto-key; MCP input | `content_hash_reference, file_operation_kind, operation_id, path_metadata, path_policy_class, task_id, tenant_id, workspace_id` | mutation-24h | same file-add metadata result without duplicate file event or provider write | `idempotency_conflict` | correlation_id echoed or generated per adapter | task_id and operation_id required | raw file content and diffs excluded; percent-encoded paths canonicalized only by generated helper | changed payload semantics; changed credential scope; non-equivalent replay | Story 1.9 and Story 1.12 |
| `ChangeFile` | required plus operation_id | REST header and operation_id field; SDK caller or provider; CLI flag or allow-auto-key; MCP input | `content_hash_reference, file_operation_kind, operation_id, path_metadata, path_policy_class, task_id, tenant_id, workspace_id` | mutation-24h | same file-change metadata result without duplicate file event or provider write | `idempotency_conflict` | correlation_id echoed or generated per adapter | task_id and operation_id required | raw file content and diffs excluded; Unicode path classification deferred to generated helper | changed payload semantics; changed credential scope; post-SDK service failure | Story 1.9 and Story 1.12 |
| `RemoveFile` | required plus operation_id | REST header and operation_id field; SDK caller or provider; CLI flag or allow-auto-key; MCP input | `file_operation_kind, operation_id, path_metadata, path_policy_class, task_id, tenant_id, workspace_id` | mutation-24h | same metadata-only removal result without duplicate file event or provider write | `idempotency_conflict` | correlation_id echoed or generated per adapter | task_id and operation_id required | removed file contents never appear; path metadata only | cross-tenant key reuse; changed payload semantics; non-equivalent replay | Story 1.9 and Story 1.12 |
| `CommitWorkspace` | required plus commit operation_id | REST header and operation_id field; SDK caller or provider; CLI flag or allow-auto-key; MCP input | `author_metadata_reference, branch_ref_target, changed_path_metadata_digest, commit_message_classification, operation_id, task_id, tenant_id, workspace_id` | commit-c3-retention | same logical commit result; unknown provider outcome remains reconciliation-bound | `idempotency_conflict` | correlation_id echoed or generated per adapter | task_id and operation_id required | commit message text excluded; only classification metadata participates | changed payload semantics; changed credential scope; post-SDK service failure; non-equivalent replay | Story 1.10 and Story 1.12 |
| `ArchiveFolder` | required | REST header; SDK caller or provider; CLI flag or allow-auto-key; MCP input | `archive_reason_class, folder_id, retention_policy_class, tenant_id` | mutation-24h unless C3 folder tombstone class overrides in Story 2.8 | same archive lifecycle result | `idempotency_conflict` | correlation_id echoed or generated per adapter | not task-scoped | archive reason remains metadata-only classification | cross-tenant key reuse; changed payload semantics; changed credential scope | Story 2.8 and Story 1.12 |

## Non-Mutating Read Consistency

| operation_id | read_consistency_class | authorization_outcome_class | safe_denial_shape | audit_metadata_keys | correlation_behavior | terminal_or_projection_expectation | non_idempotent_semantics | c3_c4_constraints | negative_examples | deferred_owner |
|---|---|---|---|---|---|---|---|---|---|---|
| `ValidateProviderReadiness` | eventually-consistent | credential-missing-or-tenant-denied-safe | RFC 9457 Problem Details with canonical category, no provider existence detail | tenant_id, provider_id, readiness_status, correlation_id | optional caller value or adapter generated | readiness evidence may lag provider drift | does-not-accept-idempotency-key | metadata-only provider evidence; no C4 content scan | wrong-tenant credential must not reveal provider binding existence | Story 1.7 |
| `GetWorkspaceStatus` | read-your-writes | tenant-or-folder-denied-safe | same `not_found` or access-denied category within tenant scope without workspace existence leak | tenant_id, folder_id, task_id, workspace_state, projection_watermark, correlation_id | optional caller value or adapter generated | distinguish accepted command state from projection state and expose freshness | does-not-accept-idempotency-key | workspace status retention follows proposed C3 workspace status class | unknown task must not reveal another tenant's task | Story 1.10 |
| `GetWorkspaceCleanupStatus` | read-your-writes | tenant-folder-workspace-denied-safe | same `not_found` or access-denied category within tenant scope without workspace, task, repository, provider, or path existence leak | tenant_id, folder_id, task_id, workspace_id, cleanup_status, reason_code, retryability, projection_watermark, correlation_id | optional caller value or adapter generated | expose cleanup visibility status only and never mutate, repair, retry, unlock, or schedule cleanup | does-not-accept-idempotency-key | metadata-only cleanup status; no C4 content scan and no repair controls | unknown task or wrong workspace must not reveal another tenant's task or workspace | Story 4.10 |
| `ListFolderFiles` | snapshot-per-task | tenant-folder-path-denied-safe | bounded metadata denial; no path enumeration or partial search-before-filter | tenant_id, folder_id, query_family, result_count, truncation, correlation_id | optional caller value or adapter generated | snapshot metadata for requested task or latest authorized projection | does-not-accept-idempotency-key | C4 max paths 100, max tree entries 2000, response budget 1048576 bytes, timeout 2s | excluded path, wrong tenant, and missing folder return safe denial | Story 1.9 |
| `SearchFolderFiles` | snapshot-per-task | tenant-folder-path-denied-safe | bounded metadata denial; no search text, path list, or unauthorized hit count | tenant_id, folder_id, query_family, result_count, truncation, correlation_id | optional caller value or adapter generated | snapshot metadata with truncation flag when applicable | does-not-accept-idempotency-key | C4 max search results 500, response budget 1048576 bytes, timeout 2s | unauthorized search must not reveal folder or path existence | Story 1.9 |
| `ReadFileRange` | snapshot-per-task | tenant-folder-path-denied-safe | bounded denial; no content, byte sample, file name, or unauthorized existence detail | tenant_id, folder_id, query_family, requested_bytes, accepted_bytes, correlation_id | optional caller value or adapter generated | bounded range metadata and content only after all policy checks | does-not-accept-idempotency-key | C4 max range 262144 bytes, response budget 1048576 bytes, timeout 2s | binary or large-file policy denial must be metadata-only | Story 1.9 |
| `GetAuditTrail` | eventually-consistent | audit-denied-safe | metadata-only denial; no audit record existence detail | tenant_id, audit_scope, event_count, retention_class, correlation_id | optional caller value or adapter generated | C3-aware audit projection with pagination and freshness | does-not-accept-idempotency-key | proposed C3 audit metadata 7 years pending approval | wrong tenant or insufficient scope must not reveal audit record existence | Story 1.11 |
| `GetEffectivePermissions` | read-your-writes | tenant-or-folder-denied-safe | deny without listing hidden principals, ACL entries, or folder existence | tenant_id, folder_id, subject_class, permission_count, correlation_id | optional caller value or adapter generated | authorization projection freshness required | does-not-accept-idempotency-key | no C4 scan; response metadata only | wrong-tenant subject lookup must not reveal folder ACL | Story 2.5 |
| `GetFolderLifecycleStatus` | eventually-consistent | tenant-or-folder-denied-safe | deny or not-found shape must not reveal folder identity across tenants | tenant_id, folder_id, lifecycle_state, projection_watermark, correlation_id | optional caller value or adapter generated | lifecycle projection may lag accepted command state | does-not-accept-idempotency-key | proposed C3 folder metadata/tombstone class pending approval | archived or nonexistent folder must remain safe-denied when unauthorized | Story 2.7 |
| `GetProviderSupportEvidence` | eventually-consistent | credential-missing-or-tenant-denied-safe | deny without provider account, repository, or credential-reference details | tenant_id, provider_id, capability_class, correlation_id | optional caller value or adapter generated | support evidence projection may lag live provider drift | does-not-accept-idempotency-key | metadata-only evidence; no provider payload body retention | insufficient-scope credential must not expose provider capability detail | Story 3.9 |
| `GetOperationTimeline` | eventually-consistent | audit-denied-safe | deny without timeline existence, task existence, or audit record detail | tenant_id, folder_id, task_id, timeline_count, retention_class, correlation_id | optional caller value or adapter generated | timeline projection with C3 retention awareness | does-not-accept-idempotency-key | proposed C3 audit/status retention pending approval | unknown task must not reveal another tenant's operation | Story 6.1 |
| `ListOperationsConsoleFolders` | eventually-consistent | tenant-or-folder-denied-safe | read-only console denial with redacted distinct from unknown/missing | tenant_id, operator_subject_class, projection_watermark, correlation_id | optional caller value or adapter generated | projection-only console data, never authoritative state | does-not-accept-idempotency-key | read-model views follow proposed C3 400-day/rebuildable class | console query must not reveal hidden folders | Story 6.2 |
| `GetOperationsConsoleWorkspace` | eventually-consistent | tenant-folder-task-denied-safe | read-only console denial with no task, lock, or provider existence leakage | tenant_id, folder_id, task_id, projection_watermark, correlation_id | optional caller value or adapter generated | projection state and accepted command state are labeled separately | does-not-accept-idempotency-key | workspace status follows proposed C3 400-day class | hidden workspace or lock must not leak through diagnostics | Story 6.6 |
| `GetOperationsConsoleAuditTimeline` | eventually-consistent | audit-denied-safe | read-only console denial with redacted distinct from unknown/missing | tenant_id, folder_id, audit_scope, projection_watermark, correlation_id | optional caller value or adapter generated | metadata-only audit projection with C3 retention awareness | does-not-accept-idempotency-key | proposed C3 audit metadata 7 years pending approval | audit record existence must not leak across tenant, folder, path, task, provider binding, or audit scope | Story 6.8 |

## Adapter Parity Dimensions

| dimension | sdk | cli | mcp | parity_assertion | schema_or_oracle_column |
|---|---|---|---|---|---|
| idempotency key sourcing | caller-provided SDK parameter or `IIdempotencyKeyProvider`; never SDK auto-generated | `--idempotency-key` or `--allow-auto-key`; missing mutating key is usage error | required `idempotencyKey` tool input; never MCP auto-generated | SDK, CLI, and MCP sourcing remains observable and testable | `idempotency_key_sourcing` |
| correlation ID sourcing | caller-provided or `ICorrelationIdProvider`; SDK generates fresh ULID only when absent | `--correlation-id` or generated fresh per CLI invocation | optional `correlationId`; MCP server generates fresh per tool call when absent | caller-provided correlation ID is echoed unchanged across surfaces | `correlation_id_sourcing` |
| task ID sourcing | caller-provided header for task-scoped operations; SDK does not generate | required `--task-id` for task-scoped commands | required `taskId` for task-scoped tools | task-scoped operations fail before SDK/server when missing in CLI/MCP | `task_id_sourcing` |
| credential sourcing | configuration token or DI access token provider | precedence: `HEXALITH_TOKEN`, credential file, then `--token` | `auth.token` or `auth.tokenFile` server config | missing credentials have adapter-specific pre-SDK projection but same canonical category | `credential_sourcing` |
| pre-SDK error projection | typed configuration/authentication exceptions before HTTP call | usage/config errors exit 64; missing credentials exit 65 | usage/config failure kind `usage_error`; missing credentials `credential_missing` | pre-SDK failures are mutually exclusive with post-SDK service failures | `pre_sdk_error_class` |
| post-SDK error projection | `HexalithFoldersException` with canonical Problem Details fields | canonical category maps to CLI exit code and stderr/stdout shape | canonical category maps to MCP failure kind with correlation details | post-SDK service failures preserve category, code, retryable, client action, and correlation ID | `cli_exit_code`, `mcp_failure_kind` |
| audit metadata keys | identical to REST | identical to REST after projection | identical to REST after projection | adapters never add payload, secrets, diffs, or unauthorized existence to audit metadata | `audit_metadata_keys` |
| terminal states | identical to REST | identical to REST after projection | identical to REST after projection | accepted, failed, unknown, and reconciliation states remain distinguishable | `terminal_states` |

## Adapter Outcome Parity

| outcome | sdk_projection | cli_projection | mcp_projection | canonical_category | cli_exit_code | mcp_failure_kind |
|---|---|---|---|---|---:|---|
| success | typed success result | success output | tool success result | success | 0 | none |
| idempotent replay | typed same logical result | success output with replay metadata when format supports it | tool success result with replay metadata | success | 0 | none |
| conflict/non-equivalent replay | `HexalithFoldersException` | error output | tool failure result | idempotency_conflict | 68 | idempotency_conflict |
| expired key reuse | `HexalithFoldersException` | error output | tool failure result | idempotency_key_expired | 76 | idempotency_key_expired |
| idempotency admission unavailable | `HexalithFoldersException` | authority-unavailable output | tool failure result | idempotency_admission_unavailable | 73 | idempotency_admission_unavailable |
| missing credentials | local authentication/config exception | credential error before SDK call | server startup or tool credential failure | credential_missing | 65 | credential_missing |
| wrong-tenant or insufficient-scope credentials | canonical service exception | authorization error | tool failure result | tenant_access_denied | 66 | tenant_access_denied |
| invalid input before SDK call | validation/config exception | usage error before SDK call | schema/usage failure | client_configuration_error | 64 | usage_error |
| service-side validation rejection | canonical service exception | validation error output | tool failure result | validation_error | 69 | validation_error |
| service-side known provider failure | canonical service exception | provider failure output | tool failure result | provider_failure_known | 70 | provider_failure_known |
| workspace locked | canonical service exception scoped to tenant/workspace | workspace-locked output | tool failure result | workspace_locked | 67 | workspace_locked |
| accepted task | typed accepted status | success output with task metadata | tool success result | success | 0 | none |
| failed task | typed failed status or canonical exception per contract | mapped failure output | tool failure result | state_transition_invalid | 74 | state_transition_invalid |
| unknown task | canonical not-found exception scoped to tenant | not-found output | tool failure result | not_found | 73 | not_found |
| unknown provider outcome | canonical service exception with reconciliation evidence | unknown-outcome output | tool failure result | provider_outcome_unknown | 71 | provider_outcome_unknown |
| reconciliation required | canonical service exception or status result | reconciliation-required output | tool failure result | reconciliation_required | 72 | reconciliation_required |
| authorized visible range unsatisfiable | typed exact file-range problem | validation error output | tool failure result | range_unsatisfiable | 69 | range_unsatisfiable |
| pinned file policy unavailable or changed | typed exact file-policy problem | reconciliation-required output | tool failure result | file_policy_unavailable | 72 | file_policy_unavailable |
| redacted field present | typed result with redaction sentinel preserved | redacted output preserves redaction distinct from missing | tool result preserves redaction sentinel | redacted | 75 | redacted |
| post-SDK service failure | `HexalithFoldersException` preserving Problem Details | category-specific exit code | category-specific failure kind | internal_error | 1 | internal_error |

## Schema Vocabulary Mapping

The Operation Inventory and Non-Mutating Read Consistency tables use prose phrases for human readability. The parity row schema at `tests/fixtures/parity-contract.schema.json` uses snake_case enum values for machine validation. The following mapping is canonical; parity-row generators must translate prose to enum value.

| prose_phrase | schema_enum | enum_field |
|---|---|---|
| `mutating command` | `mutating_command` | `operation_family` |
| `query/status operation` | `query_status` | `operation_family` |
| `context query` | `context_query` | `operation_family` |
| `audit operation` | `audit` | `operation_family` |
| `operations-console projection query` | `operations_console_projection` | `operation_family` |
| `n/a` (mutating command read consistency) | `not_applicable` | `read_consistency_class` |
| `snapshot-per-task` | `snapshot-per-task` | `read_consistency_class` |
| `read-your-writes` | `read-your-writes` | `read_consistency_class` |
| `eventually-consistent` | `eventually-consistent` | `read_consistency_class` |
| `REST` | `rest` | `adapter_name` |
| `SDK` | `sdk` | `adapter_name` |
| `CLI` | `cli` | `adapter_name` |
| `MCP` | `mcp` | `adapter_name` |
| `UI` | `ui` | `adapter_name` |

## Canonical Correlation Field Path Per Surface

The schema's `correlation_field_path` regex permits any of `headers|problem|result|metadata` prefixes for forward-compat. Adapters and parity-row generators must pick the canonical prefix per surface from this table. Mixing surfaces is permitted only when the same operation is observed twice (e.g., REST receives `headers.X-Hexalith-Correlation-Id` and the SDK projects the same id into `metadata.correlation_id`).

| surface | success_path | error_path | rationale |
|---|---|---|---|
| REST request | `headers.X-Hexalith-Correlation-Id` | `headers.X-Hexalith-Correlation-Id` | Wire-format correlation; client controls echo. |
| REST response success | `headers.X-Hexalith-Correlation-Id` | n/a | Server echoes caller value or returns generated value. |
| REST response error | n/a | `problem.correlation_id` | RFC 9457 Problem Details extension member. |
| SDK | `result.metadata.correlation_id` | `metadata.correlation_id` (exception) | Typed result and exception both expose the id. |
| CLI success | `metadata.correlation_id` (structured output) | n/a | CLI structured output exposes the id; defaults to invocation echo on stderr. |
| CLI error | n/a | `problem.correlation_id` | CLI prints canonical Problem Details for failures. |
| MCP | `metadata.correlation_id` | `metadata.correlation_id` | MCP tool envelopes always include metadata; success or failure path is the same. |

## Deferred Owner

| deferred_owner | deferred_scope | blocking_input | consumer_story | status |
|---|---|---|---|---|
| Story 1.6 | OpenAPI 3.1 foundation, shared extension vocabulary, Problem Details fields, exact operation ID freeze for foundation scope | This rules artifact plus C3/C4 approval state | Story 1.6 | deferred |
| Stories 1.7-1.11 | Operation group paths, schemas, headers, audit metadata annotations, lifecycle extensions | Operation inventory and table columns in this artifact | Stories 1.7-1.11 | deferred |
| Story 1.12 | NSwag SDK generation and generated `ComputeIdempotencyHash()` helpers | `x_hexalith_idempotency_equivalence` rows and parser-policy classifications | Story 1.12 | deferred |
| Story 1.13 | C13 parity oracle generation and `tests/fixtures/parity-contract.yaml` rows | parity schema and table columns in this artifact | Story 1.13 | deferred |
| Epic 4 | Runtime idempotency storage, workspace lifecycle state machine, provider side effects, reconciliation | Contract Spine and C6 matrix | Epic 4 stories | deferred |
| Epic 5 | SDK, CLI, and MCP implementation plus behavioral parity tests | Contract Spine, generated SDK, and parity oracle | Epic 5 stories | deferred |
| Legal + PM | Approval or revision of C3 retention values | C3 retention artifact proposed workshop values | Story 1.6 and Story 7.11 | needs human decision |
| PM | Approval or revision of C4 input limits | C4 input limits artifact proposed workshop values | Story 1.6 and Story 4.8 | needs human decision |

## Verification Coverage

| artifact | check | acceptance_criteria | verification_method | status |
|---|---|---|---|---|
| `docs/contract/idempotency-and-parity-rules.md` | all MVP operations and Phase 1 candidates appear in stable table rows | AC1, AC8, AC9 | `ContractRulesArtifactTests.ContractRulesArtifactDeclaresStableTablesAndOperationRows` | implemented |
| `docs/contract/idempotency-and-parity-rules.md` | every mutating command declares tenant-scoped equivalence, idempotency key behavior, TTL tier, duplicate outcome, conflict outcome, correlation behavior, and task identity behavior | AC2, AC8 | `ContractRulesArtifactTests.ContractRulesArtifactCoversIdempotencyReadConsistencyAndNegativeScope` | implemented |
| `docs/contract/idempotency-and-parity-rules.md` | every non-mutating operation declares read-consistency class, safe denial shape, audit keys, correlation behavior, projection expectation, and non-idempotent semantics | AC3, AC8, AC9 | `ContractRulesArtifactTests.ContractRulesArtifactCoversIdempotencyReadConsistencyAndNegativeScope` | implemented |
| `docs/contract/idempotency-and-parity-rules.md` | SDK, CLI, and MCP sourcing and projection rules preserve architecture Adapter Parity Contract dimensions | AC4 | `ContractRulesArtifactTests.ContractRulesArtifactDeclaresStableTablesAndOperationRows` | implemented |
| `tests/fixtures/parity-contract.schema.json` | transport and behavioral parity columns are required and adapter/failure-kind enums are bounded | AC5 | `ContractRulesArtifactTests.ParitySchemaDeclaresTransportAndBehavioralColumns` | implemented |
| `tests/fixtures/idempotency-encoding-corpus.json` | synthetic corpus covers Unicode normalization, zero-width joiner, casing, ordering, whitespace, null versus omitted, percent encoding, malformed keys, and duplicate keys; schema_version is pinned and every case carries comparison_input plus field_path | AC6 | `ContractRulesArtifactTests.EncodingCorpusCoversRequiredSyntheticCategories` | implemented |
| `tests/fixtures/idempotency-encoding-corpus.schema.json` | case shape, category enum, and equivalence_classification enum are declared so future contributors cannot omit required fields | AC6 | `ContractRulesArtifactTests.EncodingCorpusSchemaDeclaresRequiredCaseShape` | implemented |
| negative-scope guardrail | no OpenAPI spine reshape, parity result rows, generated SDK output, NSwag configuration, parity-oracle runner, REST/CLI/MCP behavior, CI workflow gate, or nested-submodule initialization is added by this story | AC7, AC8 | `ContractRulesArtifactTests.ContractRulesArtifactCoversIdempotencyReadConsistencyAndNegativeScope` plus `AssertNoStory15ContrabandScope` | implemented |
