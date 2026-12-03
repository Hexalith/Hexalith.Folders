# Hexalith.Folders CLI Reference

Status: Story 7.13 consumer reference.

The `folders` command-line interface is a thin adapter over the typed SDK (`Hexalith.Folders.Client`). It is
distributed as a **.NET tool** (`PackAsTool=true`, `ToolCommandName=folders`) — install it with
`dotnet tool install`, not as a library reference. Every command maps 1:1 to a canonical operation; the CLI
adds no behavior absent from the [Contract Spine](./api-reference.md).

The four-surface parity this reference relies on is **wire-exercised** end-to-end (REST/SDK/CLI/MCP), gated on
Stories 8.1–8.3 — including canonical cross-surface error parity (`idempotency_conflict` → CLI exit 68). See
[Surface conventions](./api-reference.md#surface-conventions) and the
[contract & parity CI gates](../contract/contract-parity-ci-gates.md).

All examples are **metadata-only**: identifiers are opaque, synthetic references. Never place secrets, bearer
tokens, raw file contents, base64 file bytes, diffs, provider payloads, real base addresses, or local absolute
paths in commands, scripts, logs, or examples. Command and option names are sourced from
`src/Hexalith.Folders.Cli` (System.CommandLine 3.0.0), not from running the binary.

See also: [API & SDK reference](./api-reference.md) · [MCP reference](./mcp-reference.md) ·
[authentication guidance](./authentication.md) · lifecycle diagrams
([workspace](../diagrams/workspace-lifecycle.md), [file→commit](../diagrams/file-commit-flow.md),
[auth/ACL](../diagrams/auth-acl-decision-flow.md)).

## Legacy adapter safety and bearer transport

The proprietary CLI and MCP adapters are retained for bounded safety and continuity work.
`Hexalith.McpCli` remains the target Hexalith CLI/MCP owner. This local consolidation does not
authorize enrollment, deployment, adapter retirement, Story 11.6 closure, or removal of the Story 1.17
prerequisite and delivery hold.

Bearer destinations must be absolute HTTPS URLs, or HTTP URLs whose host is exactly `localhost`
(case-insensitive) or a literal loopback IP address (`127/8` or `::1`, as classified by
`IPAddress.IsLoopback`). DNS lookalikes, remote HTTP, other schemes, and relative or missing
addresses are rejected before transport credential acquisition or attachment. The guard checks each
actual request URI as well as startup/base-address configuration, so an unsafe absolute request cannot
override a safe base. Automatic HTTP redirects are disabled; redirect responses follow the existing
SDK response projection without forwarding the token.

Rejection uses the constant diagnostic `Bearer transport requires HTTPS or HTTP loopback.` It never
includes the destination, query, credentials, or a local path. The CLI returns configuration exit code
64; MCP exits 1 for invalid startup configuration or returns per-call `usage_error`, retaining an
available correlation ID. Credential precedence and whitespace behavior remain surface-specific, and
lower-priority sources remain unread after a credential is found.

## Global options (recursive)

These options are recursive — valid on every leaf command:

| Option | Alias | Environment fallback | Constraint |
|---|---|---|---|
| `--base-address` | `-b` | `HEXALITH_FOLDERS_BASE_ADDRESS` | Absolute Folders REST base URL (transport endpoint only; never tenant authority). |
| `--token` | `-t` | see credential precedence below | Bearer JWT. |
| `--correlation-id` | | | Correlation reference propagated to every SDK sub-call; a fresh ULID is generated per invocation when omitted. |
| `--output` | `-o` | | Rendering mode, constrained to `human` (default) or `json`. |

`--output json` is filtered metadata-only: `contentBytes`, `inlineContent`, and `streamDescriptor` are
stripped at any depth so file bytes never reach stdout.

### Credential precedence (three layers)

The bearer token is resolved in this order (highest precedence first):

1. `HEXALITH_TOKEN` environment variable.
2. `~/.hexalith/credentials.json` — the per-tenant section selected by `HEXALITH_TENANT` (or the `default`
   section). Shape (synthetic placeholder — never commit a real token):

   ```json
   {
     "default": { "token": "<bearer-jwt-placeholder>" },
     "tenant_01HZY7Z6N7J4Q2X8Y9V0TEN001": { "token": "<bearer-jwt-placeholder>" }
   }
   ```

3. The `--token` / `-t` flag.

See [authentication guidance](./authentication.md#cli-and-mcp-credential-sourcing) for the full sourcing
contract.

## Mutation vs query options

Mutating commands (create/change/lock/commit/…) require explicit caller intent:

- `--task-id` — **required**, caller-provided; the CLI never generates a task ID.
- `--idempotency-key` **xor** `--allow-auto-key` — supply exactly one. `--idempotency-key` is your
  explicit caller-computed key; `--allow-auto-key` opts into CLI-generated ULID key emission (echoed to
  stderr).
- `--request` — the request body source: inline JSON, `@path` to read a JSON file, or `-` to read JSON from
  stdin.

Query commands are read-only: they **reject `--idempotency-key`** and exit `64` (usage error) if it is
supplied. Query commands accept `--correlation-id` and freshness/pagination options but never an idempotency
key.

## Command tree (7 groups)

The root `folders` command exposes **7 top-level groups**. Each leaf maps to one canonical operation.

### `folders provider`

| Command | Operation | Kind |
|---|---|---|
| `provider configure-binding` | `ConfigureProviderBinding` | mutating |
| `provider get-binding` | `GetProviderBinding` | query |
| `provider validate-readiness` | `ValidateProviderReadiness` | query (POST-as-query) |
| `provider support-evidence` | `GetProviderSupportEvidence` | query |

### `folders folder`

| Command | Operation | Kind |
|---|---|---|
| `folder create` | `CreateFolder` | mutating |
| `folder create-repo-backed` | `CreateRepositoryBackedFolder` | mutating |
| `folder bind-repo` | `BindRepository` | mutating |
| `folder get-repo-binding` | `GetRepositoryBinding` | query |
| `folder status` | `GetFolderLifecycleStatus` | query |
| `folder archive` | `ArchiveFolder` | mutating |
| `folder effective-permissions` | `GetEffectivePermissions` | query |
| `folder acl list` | `ListFolderAclEntries` | query |
| `folder acl update` | `UpdateFolderAclEntry` | mutating |
| `folder branch-policy set` | `ConfigureBranchRefPolicy` | mutating |
| `folder branch-policy get` | `GetBranchRefPolicy` | query |

### `folders workspace`

| Command | Operation | Kind |
|---|---|---|
| `workspace prepare` | `PrepareWorkspace` | mutating |
| `workspace lock` | `LockWorkspace` | mutating |
| `workspace release` | `ReleaseWorkspaceLock` | mutating |
| `workspace get-lock` | `GetWorkspaceLock` | query |
| `workspace status` | `GetWorkspaceStatus` | query |
| `workspace retry-eligibility` | `GetWorkspaceRetryEligibility` | query |
| `workspace transition-evidence` | `GetWorkspaceTransitionEvidence` | query |
| `workspace cleanup-status` | `GetWorkspaceCleanupStatus` | query |

### `folders file`

| Command | Operation | Kind |
|---|---|---|
| `file add` | `AddFile` | mutating |
| `file change` | `ChangeFile` | mutating |
| `file remove` | `RemoveFile` | mutating |

### `folders commit`

> **Naming quirk:** the mutating verb is **`create`**, not `commit`. A `commit` child under the `commit` group
> collides with the parent in the System.CommandLine 3.0.0 token table and crashes the parser for every
> `commit <subcommand>` invocation, so `commit create` maps to `CommitWorkspace`.

| Command | Operation | Kind |
|---|---|---|
| `commit create` | `CommitWorkspace` | mutating |
| `commit evidence` | `GetCommitEvidence` | query |
| `commit provider-outcome` | `GetProviderOutcome` | query |
| `commit reconciliation-status` | `GetReconciliationStatus` | query |
| `commit task-status` | `GetTaskStatus` | query |

### `folders context`

| Command | Operation | Kind |
|---|---|---|
| `context list` | `ListFolderFiles` | query |
| `context metadata` | `GetFolderFileMetadata` | query (POST-as-query) |
| `context search` | `SearchFolderFiles` | query (POST-as-query) |
| `context glob` | `GlobFolderFiles` | query (POST-as-query) |
| `context read-range` | `ReadFileRange` | query (POST-as-query) |
| `context index-search` | `SearchFolderIndexedFiles` | query (POST-as-query) |
| `context indexing-status` | `GetFolderIndexingStatus` | query |

### `folders audit`

| Command | Operation | Kind |
|---|---|---|
| `audit list` | `ListAuditTrail` | query |
| `audit get` | `GetAuditRecord` | query |
| `audit timeline list` | `ListOperationTimeline` | query |
| `audit timeline get` | `GetOperationTimelineEntry` | query |

## Exit codes

The CLI uses the canonical sysexits-style table `{0, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 1}` from
`src/Hexalith.Folders.Cli/FoldersExitCodes.cs`, projected per canonical error category by
`src/Hexalith.Folders.Cli/Errors/ErrorProjection.cs`. This is deliberately **not** the
`Hexalith.EventStore.Admin.Cli` `Success=0/Degraded=1/Error=2` scheme. Every row is verified against the parity
oracle (`tests/fixtures/parity-contract.yaml`).

| Exit code | Constant | Canonical categories projected to this code |
|---|---|---|
| `0` | `Success` | `success` |
| `64` | `UsageError` | `client_configuration_error` (pre-SDK usage/config error; no HTTP call made — also the exit for a query command given `--idempotency-key`) |
| `65` | `CredentialMissing` | `credential_missing`, `authentication_failure`, `credential_reference_invalid` |
| `66` | `AccessDenied` | `tenant_access_denied`, `authorization_revocation_detected` |
| `67` | `LockConflict` | `workspace_locked`, `lock_conflict`, `lock_expired`, `lock_not_owned`, `stale_workspace` |
| `68` | `IdempotencyConflict` | `idempotency_conflict` |
| `69` | `ValidationError` | `validation_error`, `input_limit_exceeded`, `path_validation_failed`, `branch_ref_policy_invalid`, `response_limit_exceeded`, `range_unsatisfiable` |
| `70` | `ProviderFailure` | `provider_failure_known`, `provider_unavailable`, `provider_rate_limited`, `provider_readiness_failed`, `provider_permission_insufficient`, `repository_binding_unavailable`, `repository_conflict`, `duplicate_binding`, `unsupported_provider_capability`, `failed_operation`, `commit_failed`, `file_operation_failed` |
| `71` | `UnknownProviderOutcome` | `unknown_provider_outcome` (surfaced truthfully, never hidden) |
| `72` | `ReconciliationRequired` | `reconciliation_required`, `file_policy_unavailable`, `workspace_not_ready`, `workspace_preparation_failed`, `dirty_workspace` |
| `73` | `AuthorityUnavailable` | `read_model_unavailable`, `projection_stale`, `projection_unavailable`, `idempotency_admission_unavailable` |
| `74` | `StateTransitionInvalid` | `state_transition_invalid` |
| `75` | `Redacted` | `redacted` (visibly distinct from missing/unknown) |
| `76` | `IdempotencyKeyExpired` | `idempotency_key_expired` (refresh state, then submit with a new key) |
| `77` | `ConcurrencyConflict` | `concurrency_conflict` (refresh authoritative state before an explicit retry decision) |
| `1` | `InternalError` | `internal_error`, `query_timeout`, and unmapped categories such as the REST-only readiness category `endpoint_destination_prohibited` |

## Examples

```text
# Set the base address and token via environment (preferred over flags in scripts).
export HEXALITH_FOLDERS_BASE_ADDRESS=https://folders.internal/
export HEXALITH_TOKEN=<bearer-jwt-placeholder>

# Query: get folder lifecycle status as JSON (no idempotency key on queries).
folders folder status --folder-id folder_01HZY7Z6N7J4Q2X8Y9V0FLD001 --output json

# Mutating: prepare a workspace with an explicit task ID and caller-computed idempotency key,
# reading the request body from a file.
folders workspace prepare \
  --folder-id folder_01HZY7Z6N7J4Q2X8Y9V0FLD001 \
  --workspace-id workspace_01HZY7Z6N7J4Q2X8Y9V0WKS001 \
  --task-id task_01HZY7Z6N7J4Q2X8Y9V0TSK001 \
  --idempotency-key sha256:<hex-placeholder> \
  --request @prepare-workspace.json

# Mutating: commit a workspace (note 'commit create', not 'commit commit'), reading the body from stdin.
echo '{ ... }' | folders commit create \
  --folder-id folder_01HZY7Z6N7J4Q2X8Y9V0FLD001 \
  --workspace-id workspace_01HZY7Z6N7J4Q2X8Y9V0WKS001 \
  --task-id task_01HZY7Z6N7J4Q2X8Y9V0TSK001 \
  --allow-auto-key \
  --request -
```
