# Canonical Error Catalog

This document is the cross-surface map of the Hexalith.Folders **canonical error vocabulary**: the generated
`CanonicalErrorCategory`, the REST Problem Details (RFC 9457) shape, HTTP status mapping, retryability,
`retryAfter` behavior, client-action guidance, CLI exit codes, SDK error/result behavior, and MCP failure
kinds. It **reflects** the contracts — the generated client enums in
`src/Hexalith.Folders.Client/Generated/HexalithFoldersClient.g.cs`, the parity oracle
`tests/fixtures/parity-contract.yaml`, the server mapper `FolderCanonicalErrorMapper`, the CLI projection
(`FoldersExitCodes` / `ErrorProjection`), and the MCP projection (`FailureKindProjection`) — it never
redefines them. Every example uses opaque synthetic identifiers and placeholder hosts only.

This catalog **summarizes** cross-surface behavior; it does **not** re-author the Story 7.13 consumer
manuals. For full surface detail see [`docs/sdk/api-reference.md`](../sdk/api-reference.md),
[`docs/sdk/cli-reference.md`](../sdk/cli-reference.md), [`docs/sdk/mcp-reference.md`](../sdk/mcp-reference.md),
and [`docs/sdk/authentication.md`](../sdk/authentication.md). For provider failure evidence see
[`provider-integration-and-testing.md`](provider-integration-and-testing.md); for audit/redaction output see
[`audit-and-redaction.md`](audit-and-redaction.md) and
[`incident-alerting-and-recovery.md`](incident-alerting-and-recovery.md).

## Generated canonical category vocabulary (48)

The wire vocabulary is the generated `CanonicalErrorCategory` enum — **exactly 48 members**, emitted on the
RFC 9457 `category` extension. This is the authoritative SDK-facing set; the catalog never invents categories
the generated enum does not declare.

<!-- generated-canonical-categories -->

| Category |
|---|
| `success` |
| `authentication_failure` |
| `client_configuration_error` |
| `credential_missing` |
| `credential_reference_invalid` |
| `tenant_access_denied` |
| `validation_error` |
| `idempotency_conflict` |
| `idempotency_key_expired` |
| `idempotency_admission_unavailable` |
| `provider_readiness_failed` |
| `provider_permission_insufficient` |
| `provider_unavailable` |
| `provider_rate_limited` |
| `repository_binding_unavailable` |
| `branch_ref_policy_invalid` |
| `workspace_not_ready` |
| `workspace_preparation_failed` |
| `workspace_locked` |
| `lock_conflict` |
| `lock_expired` |
| `lock_not_owned` |
| `stale_workspace` |
| `authorization_revocation_detected` |
| `repository_conflict` |
| `duplicate_binding` |
| `unsupported_provider_capability` |
| `path_validation_failed` |
| `file_operation_failed` |
| `dirty_workspace` |
| `commit_failed` |
| `provider_failure_known` |
| `unknown_provider_outcome` |
| `reconciliation_required` |
| `state_transition_invalid` |
| `input_limit_exceeded` |
| `response_limit_exceeded` |
| `query_timeout` |
| `read_model_unavailable` |
| `projection_stale` |
| `projection_unavailable` |
| `range_unsatisfiable` |
| `file_policy_unavailable` |
| `failed_operation` |
| `redacted` |
| `internal_error` |
| `concurrency_conflict` |
| `endpoint_destination_prohibited` |

## Parity oracle outcome mappings (44)

The parity oracle `tests/fixtures/parity-contract.yaml` is the source of truth for cross-surface outcome
mappings. Its `outcome_mapping` rows currently carry **44 distinct canonical categories**. The four
categories outside that cross-surface set are `success` (the non-error outcome),
`client_configuration_error` and `credential_missing` (pre-SDK behavior), and
`endpoint_destination_prohibited` (a readiness-only runtime problem in the disabled v2 REST candidate).

<!-- oracle-carried-categories -->

| Category |
|---|
| `authentication_failure` |
| `authorization_revocation_detected` |
| `branch_ref_policy_invalid` |
| `commit_failed` |
| `credential_reference_invalid` |
| `concurrency_conflict` |
| `dirty_workspace` |
| `duplicate_binding` |
| `failed_operation` |
| `file_operation_failed` |
| `file_policy_unavailable` |
| `idempotency_conflict` |
| `idempotency_key_expired` |
| `idempotency_admission_unavailable` |
| `input_limit_exceeded` |
| `internal_error` |
| `lock_conflict` |
| `lock_expired` |
| `lock_not_owned` |
| `path_validation_failed` |
| `projection_stale` |
| `projection_unavailable` |
| `provider_failure_known` |
| `provider_permission_insufficient` |
| `provider_rate_limited` |
| `provider_readiness_failed` |
| `provider_unavailable` |
| `query_timeout` |
| `range_unsatisfiable` |
| `read_model_unavailable` |
| `reconciliation_required` |
| `redacted` |
| `repository_binding_unavailable` |
| `repository_conflict` |
| `response_limit_exceeded` |
| `stale_workspace` |
| `state_transition_invalid` |
| `tenant_access_denied` |
| `unknown_provider_outcome` |
| `unsupported_provider_capability` |
| `validation_error` |
| `workspace_locked` |
| `workspace_not_ready` |
| `workspace_preparation_failed` |

## REST Problem Details shape and HTTP status mapping

Errors are returned as RFC 9457 Problem Details. Beyond the standard `type`, `title`, `status`, `detail`, and
`instance` members, the server emits the extensions `category` (a canonical category above), `clientAction`,
`retryable`, `retryAfterSeconds` (when a bounded hint is available), and `correlationId`. The server mapper
`FolderCanonicalErrorMapper.StatusFor` maps categories to HTTP status: `authentication_failure` to `401`;
the single safe-denial envelope to `404`; idempotency/repository/lock/reconciliation/concurrency conflicts and expired keys to `409`; `lock_expired` to `410`;
`provider_rate_limited` to `429`; `validation_error` to `400`; readiness/capability/transition/path/file
classes to `422`; unavailable/projection/internal classes to `503`; and all remaining denials to `403`.
The authorized v2 readiness route returns `endpoint_destination_prohibited` as a metadata-only 422
with `retryable: false` and `contact_operator`. Historical v1 and McpCli do not add this outcome.

## Retryability and client-action guidance

`FolderCanonicalErrorMapper.RetryableFor` marks a small set retryable: `provider_rate_limited`,
`provider_unavailable`, `read_model_unavailable`, `projection_stale`, `projection_unavailable`, `idempotency_admission_unavailable`, `lock_expired`,
and `query_timeout`. The two ambiguous-outcome categories `unknown_provider_outcome` and
`reconciliation_required` are deliberately **not** retryable — retrying them could duplicate a repository,
file change, or commit. The typed client-action vocabulary is the generated `ProblemDetailsClientAction`
enum has **10 wire tokens**.

<!-- client-action-tokens -->

| Client action | Meaning |
|---|---|
| `retry` | The same request may be retried, optionally after `retryAfter` |
| `revise_request` | The caller must change the request before retrying |
| `correct_input` | Correct an unsupported request input before submitting again |
| `check_credentials` | The caller must resolve a credential/authentication problem |
| `wait_for_reconciliation` | The outcome is pending; wait, do not blindly retry |
| `contact_operator` | An operator must act before the request can succeed |
| `no_action` | No client action is useful for this outcome |
| `refresh_state_then_submit_with_new_key` | Refresh current state, then submit equivalent intent with a new key |
| `do_not_retry` | Do not repeat an operation whose outcome or policy forbids retry |
| `restart_query` | Restart a bounded query from a fresh snapshot or cursor |

## CLI exit-code behavior (16)

The CLI projects each canonical category to a sysexits-style exit code through `ErrorProjection`, drawing on
the canonical table in `FoldersExitCodes` — **16 distinct values**. These are the Folders projection of the
oracle `cli_exit_code` column and are deliberately not the EventStore admin CLI scheme.

<!-- cli-exit-codes -->

| Exit code | Constant | Class |
|---|---|---|
| `0` | Success | success |
| `64` | UsageError | pre-SDK usage / `client_configuration_error` (no HTTP call) |
| `65` | CredentialMissing | credential family (`credential_missing` / `authentication_failure` / `credential_reference_invalid`) |
| `66` | AccessDenied | tenant / folder / audit access denial / `authorization_revocation_detected` |
| `67` | LockConflict | lock contention and stale workspace |
| `68` | IdempotencyConflict | `idempotency_conflict` |
| `69` | ValidationError | validation / input-shape failures |
| `70` | ProviderFailure | provider / repository operation failures |
| `71` | UnknownProviderOutcome | `unknown_provider_outcome`, surfaced never hidden |
| `72` | ReconciliationRequired | reconciliation / workspace readiness pending |
| `73` | AuthorityUnavailable | `read_model_unavailable` / projection unavailable or stale / `idempotency_admission_unavailable` |
| `74` | StateTransitionInvalid | `state_transition_invalid` |
| `75` | Redacted | `redacted`, visibly distinct from missing/unknown |
| `76` | IdempotencyKeyExpired | `idempotency_key_expired` |
| `77` | ConcurrencyConflict | `concurrency_conflict` |
| `1` | InternalError | `internal_error` / `query_timeout` / unmapped fallback |

## SDK error/result behavior

The typed SDK surfaces the canonical category, `clientAction`, `retryable`, and `retryAfter` from the Problem
Details response, plus two **pre-SDK** classes that never reach the wire because no HTTP call is made:
`client_configuration_error` (exit `64`) and `credential_missing` (exit `65`). See
[`docs/sdk/cli-reference.md`](../sdk/cli-reference.md) and [`docs/sdk/api-reference.md`](../sdk/api-reference.md)
for the full surface; this catalog does not duplicate them.

## MCP failure-kind behavior

The MCP projection `FailureKindProjection` projects each post-SDK oracle category to a failure kind where
**the kind equals the category name verbatim** (the 44 oracle values). Two pre-SDK kinds are layered by the
tool pipeline and never produced by the projection. Both `range_unsatisfiable` and
`file_policy_unavailable` are therefore preserved exactly rather than collapsed into a fallback.

<!-- mcp-failure-kind-projection -->

| Rule | Behavior |
|---|---|
| `verbatim` | Oracle category name equals the MCP failure kind (44 post-SDK values) |
| `usage_error` | Pre-SDK only; layered by the tool pipeline; never produced by the projection |
| `credential_missing` | Pre-SDK only; layered by the tool pipeline; never produced by the projection |

## Retry-after behavior is advisory-only

`WorkspaceStatusRetryAfter` and `WorkspaceStatusRetryEligibility` are **advisory-only**
(`AdvisoryOnly = true`), bounded, metadata-only signals. They **never** trigger mutation, repair,
auto-unlock, or implicit retry. Provider rate-limit retry hints are preserved where the provider supplies
them, but live alerting and runbook procedures stay outside this story (Story 7.17).

<!-- retry-after-advisory-fields -->

| Field | Record | Behavior |
|---|---|---|
| `RetryAfterSeconds` | `WorkspaceStatusRetryAfter` | Bounded advisory hint; never an instruction to mutate |
| `AdvisoryOnly` | both retry records | Defaults to `true`; never triggers mutation, repair, auto-unlock, or implicit retry |
| `Eligible` | `WorkspaceStatusRetryEligibility` | Whether a retry is advisable, advisory-only |
| `ReasonCode` | `WorkspaceStatusRetryEligibility` | Bounded reason metadata for the eligibility signal |

## Audit and logging expectations

Canonical categories appear in audit records as the `sanitizedErrorCategory` field and in operator surfaces as
metadata only. No error response, audit record, or log line may carry secrets, tokens, raw provider payloads,
diffs, stack traces, or tenant data. See [`audit-and-redaction.md`](audit-and-redaction.md) for the
metadata-only audit contract and the visibly-distinct redaction rule.

## Metadata-only policy

This document, the generated enums, the parity oracle, and the gate report are output channels subject to the
metadata-only invariant: no secrets, bearer tokens, credential material, raw file contents, base64 file bytes,
diffs, provider payloads, real issuer/audience values, production URLs, environment dumps, stack traces,
tenant data, or host-absolute paths. Examples use opaque synthetic identifiers and placeholder hosts only.

## Local validation

Run the focused gate from the repository root:

```text
pwsh ./tests/tools/run-provider-error-docs-gates.ps1
```

The gate runs the `ProviderErrorDocsConformanceTests` and writes a metadata-only report to
`_bmad-output/gates/provider-error-docs/latest.json`. Pass `-SkipRestoreBuild` (alias `-NoRestore`) when the
shared restore/build lane already ran. If the sandbox denies VSTest socket creation, the gate falls back to
the xUnit v3 in-process runner and still enforces the non-vacuous test-count guard.

If submodule working trees are missing, initialize only the root-level modules:

```text
git submodule update --init --checkout references/Hexalith.AI.Tools references/Hexalith.Builds references/Hexalith.Commons references/Hexalith.EventStore references/Hexalith.FrontComposer references/Hexalith.Memories references/Hexalith.PolymorphicSerializations references/Hexalith.Tenants
```

Do not initialize nested submodules.

## Reviewer handoff and rerun rules

A reviewer should run the local validation command above, confirm the report reports `status: passed` with
`diagnostic_policy: metadata-only`, and confirm the generated canonical categories, oracle-carried categories,
client-action tokens, CLI exit codes, and MCP failure-kind rules stay synchronized with their sources. Rerun
the gate after any change to the generated client enums, the parity oracle, `FolderCanonicalErrorMapper`,
`FoldersExitCodes` / `ErrorProjection`, or `FailureKindProjection`. The static gate runs in the
`contract-spine` CI lane and through the baseline CI Contracts.Tests filter; it is not promoted to a new
top-level `ci.yml` lane, to `release.yml`, or to scheduled workflows.
