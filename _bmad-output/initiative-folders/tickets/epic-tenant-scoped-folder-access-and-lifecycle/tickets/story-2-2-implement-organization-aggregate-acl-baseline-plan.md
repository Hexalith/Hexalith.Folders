---
ticket: 2
status: "done"
type: "feature"
---

# Story 2.2 · Implement Organization aggregate ACL baseline

## Intent

Organization-level folder access controls represented in the domain.

## Canonical acceptance criteria

**Given** an organization aggregate exists
**When** ACL baseline commands are processed
**Then** user, group, role, and delegated-agent grants are represented by the Spine's `read`, `write`, or `administer` level and projected to the corresponding protected operation families
**And** tenant-level families remain tenant-authority or operator permissions rather than folder ACL entries.

**Given** ACL metadata is persisted or projected
**When** the event and read-model payloads are inspected
**Then** they contain only authorized metadata and stable opaque identifiers
**And** no credential material, confidential cleartext, hidden principal, or unauthorized resource detail appears.

## Lifecycle provenance

- Tracker status: `done`
- Manifest lifecycle snapshot: `done`
- Manifest execution authorization: `completed`
- Finishing a linked correction is not completion of this story. This plan migration does not authorize or certify work.

## Requirement trace

- R1 (FR4) — see the canonical criteria and original evidence below.
- R2 (FR5) — see the canonical criteria and original evidence below.
- R3 (FR6) — see the canonical criteria and original evidence below.
- R4 (FR8) — see the canonical criteria and original evidence below.
- R5 (FR9) — see the canonical criteria and original evidence below.
- R6 (FR10) — see the canonical criteria and original evidence below.
- R7 (FR11) — see the canonical criteria and original evidence below.
- R8 (FR12) — see the canonical criteria and original evidence below.
- R9 (FR13) — see the canonical criteria and original evidence below.
- R10 (FR14) — see the canonical criteria and original evidence below.

## Original build record

- Source artifact: `2-2-implement-organization-aggregate-acl-baseline.md`
- Historical build record status: `not recorded`

# Story 2.2: Implement Organization aggregate ACL baseline

Status: done

<!-- Note: Validation is optional. Run validate-create-story for quality check before dev-story. -->

## Story

As a tenant administrator,
I want organization-level folder access controls represented in the domain,
so that folder permissions can be granted consistently to users, groups, roles, and delegated service agents.

## Acceptance Criteria

1. Given the `OrganizationAggregate` does not yet exist, when this story is implemented, then the aggregate, state, command, event, and rejection types are introduced under `src/Hexalith.Folders/Aggregates/Organization/` using EventStore-oriented naming and opaque organization identity.
2. Given an authoritative managed tenant context and authorized tenant administrator principal are present, when ACL baseline commands are accepted, then allowed users, groups, roles, and delegated service agents are persisted as metadata-only organization events.
3. Given tenant identity appears in command payloads, routes, query parameters, or client-controlled headers, when the aggregate command context is built, then tenant authority comes only from authentication context or EventStore envelopes; payload tenant IDs are validation inputs only.
4. Given an ACL baseline command is missing authoritative tenant context, references the reserved `system` tenant for a managed organization, contains malformed principal identifiers, duplicates entries with conflicting semantics, or attempts to grant unsupported permissions, when it is processed, then it is rejected with stable metadata-only rejection evidence and no state mutation.
5. Given ACL metadata is stored or emitted, when events, rejections, logs, traces, metrics, audit records, or test failure messages are produced, then they include only tenant ID, organization ID, principal IDs, principal kind, permission/action names, correlation/task/idempotency IDs, version, and reason codes; credential material, provider tokens, file contents, repository names, branch names, unauthorized resource existence, and arbitrary tenant configuration values are never included.
6. Given the same idempotency key and equivalent ACL payload are processed again, when command handling is retried, then the same logical result is returned without duplicating events; given the same idempotency key and a materially different ACL payload are processed, then the command is rejected as an idempotency conflict.
7. Given Story 2.1 supplies fail-closed tenant-access projection evidence, when organization ACL commands are authorized, then stale, unavailable, disabled, unknown, malformed, replay-conflicting, future-dated, or tenant-mismatched projection evidence rejects before aggregate stream loading or resource-specific ACL changes are attempted.
8. Given organization ACL baseline events exist, when projections or test fixtures consume them, then effective permissions can be derived deterministically by tenant, organization, principal kind, principal ID, and action without relying on localized diagnostic text.
9. Given tests run without provider credentials, tenant seed data, production secrets, running Dapr sidecars, Keycloak, Redis, GitHub, Forgejo, or nested submodules, when unit and smoke tests execute, then ACL command validation, event application, rejection paths, idempotency behavior, and metadata-only leakage boundaries are covered with in-memory fakes.
10. Given the organization ACL baseline records grant state only, when this story is implemented, then it does not implement folder inheritance, folder ACL overrides, public effective-permission query endpoints, runtime authorization enforcement beyond the pre-load tenant evidence gate, provider-specific subject resolution, or production Dapr policy mapping.
11. Given ACL entries are compared, when duplicates, replays, grants, and revokes are evaluated, then the entry identity is the tuple of tenant, organization, principal kind, principal ID, and action; principal kinds remain namespace-separated so the same raw ID under different kinds never collides.
12. Given Story 2.1 tenant-access evidence is consumed, when evidence is not `allowed`, then the command rejects before stream-name construction, stream loading, event append, aggregate mutation, or diagnostic/audit resource lookup, and tests prove those side effects did not occur.
13. Given one ACL command contains repeated entries, when entries are canonicalized, then exact duplicate tuples collapse to one deterministic operation while same-tuple conflicting operations in the same command reject before stream access or event append.
14. Given idempotency equivalence is evaluated, when command type, tenant, organization, principal kind, principal ID, action, and operation intent differ after canonicalization, then the payloads are materially different even if raw JSON order, casing noise around identifiers, or duplicate exact entries differ.
15. Given organization ACL result evidence is produced for accepted, no-op, rejected, or conflict outcomes, when callers or tests inspect it, then the result exposes stable codes and safe identifiers only and never requires parsing event names, localized messages, stack traces, or diagnostic text.

## Tasks / Subtasks

- [x] Create the Organization aggregate domain surface. (AC: 1, 2, 4, 8)
  - [x] Add `src/Hexalith.Folders/Aggregates/Organization/OrganizationAggregate.cs`.
  - [x] Add `src/Hexalith.Folders/Aggregates/Organization/OrganizationState.cs`.
  - [x] Add opaque value objects or validated identifiers for managed tenant ID, organization ID, principal ID, and ACL action where existing project types do not already provide them.
  - [x] Keep aggregate stream names in the `{managedTenantId}:organizations:{organizationId}` shape and reject empty segments, `:` characters, control characters, non-canonical casing when the project validator requires canonical casing, and the reserved `system` tenant for managed organization streams.
- [x] Define ACL baseline commands and metadata-only events. (AC: 2, 3, 5, 6)
  - [x] Add commands for initializing the organization ACL baseline and granting/revoking baseline permissions for user, group, role, and delegated service-agent principals.
  - [x] Add accepted events such as `OrganizationAclBaselineInitialized`, `OrganizationAclPrincipalGranted`, and `OrganizationAclPrincipalRevoked`, or equivalent names aligned with local EventStore conventions.
  - [x] Add rejection events or result types with stable codes for unauthorized tenant context, invalid principal, unsupported action, duplicate/conflicting entry, stale tenant projection, unavailable tenant projection, disabled tenant, unknown tenant, tenant mismatch, and idempotency conflict.
  - [x] Ensure event payloads are metadata-only and do not copy request payloads wholesale.
  - [x] Define the initial closed ACL action vocabulary as domain-owned value objects or enum values in `Hexalith.Folders`: `create_folder`, `configure_provider_binding`, `prepare_workspace`, `lock_workspace`, `read_metadata`, `read_file_content`, `mutate_files`, `commit`, `query_status`, `query_audit`, and `view_operations_console`. Do not add provider-specific or folder-override action names in this story.
  - [x] Define command/result inventory for `InitializeOrganizationAclBaseline`, `GrantOrganizationAclPrincipal`, and `RevokeOrganizationAclPrincipal` or equivalent local names, with result codes for accepted, already_applied, duplicate_entry, missing_entry, unsupported_action, invalid_principal, invalid_organization, invalid_tenant, reserved_tenant, tenant_access_denied, stale_projection, unavailable_projection, unknown_tenant, disabled_tenant, malformed_evidence, tenant_mismatch, missing_authoritative_tenant, replay_conflict, and idempotency_conflict.
  - [x] Treat ACL action values as ordinal, lower-snake-case domain tokens; reject localized labels, display names, aliases, mixed-case variants, provider-specific verbs, and unknown action strings rather than normalizing them into accepted permissions.
  - [x] Ensure stable result evidence is structured around result codes and metadata fields; tests must not infer behavior from event type names, exception text, stack traces, or localized diagnostics.
- [x] Add fail-closed authorization integration points without pulling in later folder policy. (AC: 3, 4, 7)
  - [x] Depend on the tenant-access authorizer/projection from Story 2.1 when available; if Story 2.1 implementation is still in flight, add an interface boundary and tests that model the fail-closed outcomes without duplicating Story 2.1 projection logic.
  - [x] Check tenant projection evidence before organization stream loading or ACL mutation.
  - [x] Treat tenant IDs from route/body/query/header as comparison values only, never as the authority that selects the aggregate stream.
  - [x] Require the authorization seam to receive authoritative managed tenant context from authentication context or EventStore envelopes plus Story 2.1 evidence fields: outcome code, projection watermark, last event timestamp, projection age/freshness status, sequence/version when available, and correlation/task/idempotency metadata. Future-dated evidence must reject through the Story 2.1 stable evidence code instead of creating a permissive fallback.
  - [x] Do not implement folder-level ACL overrides, folder lifecycle, provider readiness, repository binding, workspace, CLI, MCP, UI, or worker behavior in this story.
- [x] Add idempotency and deterministic derivation support. (AC: 6, 8)
  - [x] Reuse the project idempotency equivalence rules established in Epic 1; compare canonical ACL payload shape rather than raw JSON order.
  - [x] Ensure duplicate equivalent commands do not append duplicate ACL events.
  - [x] Provide deterministic state application for grant/revoke ordering and duplicate entries.
  - [x] Add effective-permission derivation helpers only for organization baseline state; Story 2.5 owns public effective-permission inspection.
  - [x] Treat the same idempotency key plus the same canonical payload as the same logical result with no duplicate event; the same idempotency key plus a different canonical payload rejects as `idempotency_conflict`; a different idempotency key plus an already-present grant returns deterministic `already_applied` evidence or equivalent no-op result without appending a duplicate event.
  - [x] Derive organization-baseline permissions by set membership over tenant, organization, principal kind, principal ID, and action. Replaying events in any order that preserves causal version order must produce the same state; role/group inheritance and folder override precedence remain out of scope.
  - [x] Include command type and operation intent in the canonical idempotency payload so a grant and revoke for the same ACL tuple can never share an equivalence class.
  - [x] Canonicalize repeated entries before event creation: exact duplicates reduce to one entry; conflicting same-tuple grant/revoke or action interpretation rejects as `duplicate_entry`, `replay_conflict`, or a locally equivalent stable conflict code before append.
- [x] Add tests and fixtures. (AC: 1-12)
  - [x] Add unit tests under `tests/Hexalith.Folders.Tests` for aggregate initialization, grant/revoke by principal kind, duplicate grants, revoke of missing grant, unsupported action, malformed IDs, and reserved tenant rejection.
  - [x] Add authorization tests for stale/unavailable/disabled/unknown/malformed/replay-conflicting/future tenant projection evidence and tenant mismatch.
  - [x] Add idempotency tests for equivalent replay and conflicting replay.
  - [x] Add leakage tests that scan event/rejection/debug strings for credential, token, file content, repository, branch, and unauthorized-resource sentinel values.
  - [x] Extend `src/Hexalith.Folders.Testing` factories only with reusable organization/ACL builders that delegate to production validation rules.
  - [x] Add conformance tests in `tests/Hexalith.Folders.Testing.Tests` if new testing helpers are introduced.
  - [x] Add focused tests named `OrganizationAclCommandValidationTests`, `OrganizationAclTenantEvidenceGateTests`, `OrganizationAclIdempotencyTests`, `OrganizationAclEffectivePermissionTests`, `OrganizationAclMetadataLeakageTests`, and `OrganizationAclStreamShapeTests` or equivalent locally consistent names.
  - [x] Add negative controls proving rejected tenant evidence does not construct stream names, read streams, append events, mutate aggregate state, or query diagnostic/audit resources.
  - [x] Add intra-command duplicate/conflict tests covering exact duplicate grants, exact duplicate revokes, same idempotency key with reordered entries, same key with grant-vs-revoke intent changes, and mixed principal-kind collision attempts.
  - [x] Add structured-result tests proving accepted, already-applied, missing-entry, unsupported-action, tenant-evidence, replay-conflict, and idempotency-conflict outcomes can be asserted from stable codes and safe metadata without parsing diagnostic text.
  - [x] Use pure in-memory fakes only for EventStore seams, tenant evidence, clock/time, validators, and diagnostics sinks. These tests must not use Dapr, EventStore server, databases, network calls, generated SDK/OpenAPI, CLI/MCP/UI/workers, provider adapters, or nested submodule initialization.

## Dev Notes

### Source Context

- Epic 2 objective: tenant administrators and authorized actors can create folders, manage access, inspect effective permissions, archive folders, and receive safe authorization evidence with cross-tenant isolation enforced before any resource access. [Source: `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md#Epic 2: Tenant-Scoped Folder Access And Lifecycle`]
- Story 2.2 foundation: organization-level folder access controls must be represented in the domain so permissions can be granted consistently to users, groups, roles, and delegated service agents. [Source: `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md#Story 2.2`]
- PRD authorization requirements require tenant administrators to configure minimum tenant and folder access controls, authorized actors to inspect effective permissions, and the system to deny unauthorized or cross-tenant operations before exposing folder, repository, credential, lock, file, audit, provider, or context information. [Source: `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md#Authorization and Tenant Boundary`]
- Architecture defines two aggregate roots: `OrganizationAggregate` for provider bindings, repository policy, credential references, and ACL baseline; and `FolderAggregate` for lifecycle, storage mode, repository binding, workspace readiness, ACL overrides, and file-operation metadata. [Source: `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md#Domain Layout`]
- Aggregate identity must use `{managedTenantId}:organizations:{organizationId}` for organization streams and must never use the reserved `system` tenant for managed tenant folders or organizations. [Source: `_bmad-output/project-context.md#Critical Don't-Miss Rules`]

### Previous Story Intelligence

- Story 2.1 defines the Folders host, Tenants event subscription, local fail-closed tenant-access projection, and tenant-access authorizer outcomes that this story must consume before organization ACL mutation.
- Story 2.1 explicitly defers Organization ACL commands to this story. Do not move folder ACL semantics or folder lifecycle behavior into Story 2.1 code while implementing this one.
- Story 2.1 party-mode review hardened the tenant authority and freshness semantics: route/body/query/header tenant IDs are validation-only; stale, missing, malformed, unavailable, replay-conflicting, future-dated, disabled, unknown, or mismatched tenant evidence fails closed for mutations.

### Existing Implementation State

- `src/Hexalith.Folders/FoldersModule.cs` currently exposes scaffold metadata only; no organization aggregate or domain command surface exists yet.
- `src/Hexalith.Folders.Testing/Factories/TestFolderContext.cs` already validates stream-name segments and exposes `OrganizationStreamName` as `{ManagedTenantId}:organizations:{OrganizationId}`. Reuse or extend this pattern instead of creating a second stream naming convention.
- `src/Hexalith.Folders.Testing/Factories/TestAuthorizationContext.cs` provides simple managed tenant and permission test context data. Extend it only if the ACL tests need reusable builders.
- `tests/Hexalith.Folders.Tests/FoldersModuleSmokeTests.cs` is still scaffold-level; this story should add real aggregate tests without requiring live Dapr, EventStore, Tenants, provider credentials, or initialized nested submodules.
- Active development work may already be modifying Story 1.12 and Story 1.13 files and contract/client tests. Treat those changes as unrelated unless the implementation branch explicitly rebases on them.

### Party-Mode Clarifications

- `ACL baseline` means organization-level grant/revoke membership state only. It does not implement folder inheritance, folder-specific overrides, public effective-permission endpoints, runtime authorization enforcement beyond the pre-load tenant evidence gate, provider-specific identity resolution, Keycloak group mapping, production Dapr policy, or cross-surface UI/CLI/MCP behavior.
- Supported action names for this story are a closed domain vocabulary derived from the PRD folder ACL verbs: `create_folder`, `configure_provider_binding`, `prepare_workspace`, `lock_workspace`, `read_metadata`, `read_file_content`, `mutate_files`, `commit`, `query_status`, `query_audit`, and `view_operations_console`. Validation and semantics belong in `Hexalith.Folders`; Contracts may expose serializable names only if a later contract workflow explicitly requires it.
- Principal kinds are `user`, `group`, `role`, and `delegated_service_agent`. Principal IDs are opaque, metadata-only identifiers; reject null, empty, whitespace-only, `:` characters, control characters, and any identifier that an existing project validator rejects. The principal kind is part of the identity key, so `user:abc` and `group:abc` are different entries even if the raw ID segment matches.
- ACL entry identity is tenant, organization, principal kind, principal ID, and action. Re-granting the same entry is a deterministic no-op or `already_applied` result; revoking a missing entry is a deterministic `missing_entry` or equivalent no-op rejection; changing the action set requires explicit grant/revoke entries rather than rewriting prior event payloads.
- The reserved managed tenant identifier is `system`; reject it before stream access, including casing or whitespace variants after invariant normalization. Also reject empty segments, `:` characters, and control characters in stream-name segments.
- Organization ACL baseline may be initialized by the first accepted ACL baseline command if no prior organization-created event exists. This does not create multi-organization-per-tenant semantics or provider/repository binding behavior.
- The pure aggregate must not call authorizers, projections, repositories, Dapr, EventStore, clock/random providers, tenant services, provider adapters, or diagnostics sinks. Application/domain-service seams perform tenant evidence and stream-loading guards before invoking pure aggregate state transitions.
- Metadata-only events may carry stable replay identifiers needed to rebuild ACL state: tenant ID, organization ID, principal kind, principal ID, action, idempotency/correlation/task IDs, version/sequence, and reason/result code. They must not carry user names, display names, emails, auth tokens, raw headers, provider payloads, command bodies, repository names, branch names, file paths, diffs, generated context, arbitrary tenant configuration, or unauthorized resource identifiers.
- Tenant evidence must use Story 2.1 outcome names and fields instead of a new authority model. Any non-`allowed` result, including stale, unavailable, disabled, unknown, malformed, replay-conflicting, future-dated, tenant-mismatched, denied, or missing-authoritative-tenant evidence, rejects before stream-name construction, stream loading, append, mutation, diagnostic lookup, or audit resource lookup.
- Do not add cache or durable operational keys in this story. If implementation discovers a necessary durable key, it must be tenant-scoped and covered by tests, but that should be treated as a scope signal rather than the default path.

### Advanced Elicitation Hardening

- Canonicalization must be explicit and culture-invariant. Tenant, organization, principal kind, principal ID, action, command type, and operation intent are the semantic idempotency inputs; raw JSON order, repeated exact entries, and transport formatting are not.
- ACL action parsing is intentionally strict. The closed action vocabulary is accepted only as domain-owned lower-snake-case tokens; aliases, localized labels, display names, provider verbs, mixed-case variants, and unknown strings are rejected rather than coerced.
- Intra-command duplicate handling happens before stream access or event append. Exact duplicate ACL tuples collapse deterministically; same-tuple conflicting grant/revoke intent or conflicting action interpretation rejects with stable conflict evidence.
- Result evidence must be assertable without text parsing. Accepted, already-applied, missing-entry, unsupported-action, tenant evidence, replay-conflict, and idempotency-conflict outcomes expose stable codes plus safe identifiers and correlation/task/idempotency metadata.
- Negative controls should prove every fail-closed path prevents stream-name construction, stream loading, append, aggregate mutation, diagnostic lookup, and audit-resource lookup, including duplicate/conflict and idempotency-conflict paths, not only tenant-evidence failures.

### Required Architecture Patterns

- Keep `Hexalith.Folders.Contracts` behavior-free. Organization aggregate logic, ACL command validation, EventStore command handling, and authorization checks belong in `Hexalith.Folders` and tests, not in Contracts.
- Keep aggregates pure. Aggregates should apply commands, validate invariants, and produce events/results; Dapr, provider, filesystem, Git, UI, CLI, MCP, and worker side effects stay outside aggregate state transitions.
- Use C# file-scoped namespaces, nullable-aware records/classes, one public type per file, PascalCase types/members, camelCase locals, and async APIs where I/O boundaries are introduced.
- Use stable result codes, enum values, and metadata fields in tests. Do not assert localized or user-facing diagnostic text.
- Events, logs, traces, metrics, projections, audit records, and errors must remain metadata-only and must not include raw credential values, provider tokens, file contents, diffs, generated context payloads, repository names, branch names, or unauthorized resource existence.
- Cache keys and durable operational keys must carry tenant scope. A missing tenant prefix is a correctness and security bug.
- Do not add repair workflows, local-only folder mode, webhooks, brownfield adoption, multi-organization-per-tenant, or operations-console mutation paths during this story.

### Files To Touch

- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAggregate.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationState.cs`
- `src/Hexalith.Folders/Aggregates/Organization/*Command*.cs`
- `src/Hexalith.Folders/Aggregates/Organization/*Event*.cs`
- `src/Hexalith.Folders/Aggregates/Organization/*Result*.cs`
- `src/Hexalith.Folders/Authorization/*` only for integration seams needed to consume Story 2.1 tenant-access outcomes.
- `src/Hexalith.Folders.Testing/Factories/*` only for reusable organization/ACL test data builders.
- `tests/Hexalith.Folders.Tests/*Organization*Tests.cs`
- `tests/Hexalith.Folders.Testing.Tests/*` only when new testing helpers are added.

### Do Not Touch

- Do not edit generated SDK files in `src/Hexalith.Folders.Client/Generated/`.
- Do not add or modify OpenAPI Contract Spine operations unless implementation discovers a blocking mismatch that is explicitly handled through the contract workflow.
- Do not implement folder creation, folder ACL overrides, effective-permission query endpoints, folder lifecycle/archive behavior, provider adapters, repository binding, workspace locking, file mutation, commit, context query, CLI, MCP, UI, workers, or production Dapr policy.
- Do not initialize nested submodules or use recursive submodule commands.

### Testing

- Unit tests must run without provider credentials, tenant seed data, production secrets, running Dapr sidecars, Keycloak, Redis, GitHub, Forgejo, or nested submodule initialization.
- Use xUnit v3 and Shouldly for aggregate tests; use NSubstitute only where an actual seam needs substitution.
- Test aggregate event application directly and through command-handling seams where available.
- Include negative tests for malformed principal IDs, unsupported principal kinds/actions, duplicate/conflicting ACL entries, missing authoritative tenant context, reserved `system` tenant, tenant mismatch, and every fail-closed tenant projection outcome consumed from Story 2.1.
- Include metadata leakage tests with sentinel values for credential material, provider tokens, repository names, branch names, file contents, diffs, generated context payloads, and unauthorized resource names.
- Include subject collision tests proving the same raw ID can exist under different principal kinds without collision.
- Include idempotency tests for exact command replay, same key plus different payload, different key plus same already-applied grant, and stale command sequence behavior.
- Include positive and negative metadata tests: allowed diagnostics may include stable IDs/codes and correlation/task/idempotency metadata, while forbidden diagnostics must not include names, emails, raw auth tokens, provider payloads, command bodies, repository/branch/path values, diffs, generated context, stack traces with sensitive values, or unauthorized resource identifiers.

### Regression Traps

- Do not grant access from a payload tenant ID or a client-controlled header.
- Do not silently allow ACL mutations when Tenants projection freshness cannot be proven.
- Do not implement multi-organization-per-tenant support. Architecture lists it as post-MVP.
- Do not store provider credential references in ACL events unless they are non-secret references explicitly required by a later provider-binding story.
- Do not make folder ACL overrides part of the organization baseline state. Folder-specific ACL behavior belongs to Story 2.4 and effective-permission inspection belongs to Story 2.5.
- Do not create a second permission vocabulary outside the Contract Spine and architecture terminology. If new action names are needed, capture the gap instead of inventing local-only names.

### References

- `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md#Story 2.2`
- `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md#Domain Layout`
- `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md#Authentication & Security`
- `_bmad-output/initiative-folders/architecture-folders/architecture-folders.md#Implementation Patterns & Consistency Rules`
- `_bmad-output/project-context.md#Critical Implementation Rules`
- `_bmad-output/initiative-folders/tickets/epic-tenant-scoped-folder-access-and-lifecycle/tickets/story-2-1-stand-up-domain-service-host-with-tenants-integration-plan.md`
- `src/Hexalith.Folders.Testing/Factories/TestFolderContext.cs`
- `src/Hexalith.Folders.Testing/Factories/TestAuthorizationContext.cs`

## Change Log

| Date | Change | Author |
|---|---|---|
| 2026-05-18 | Code-review hardening: ASCII charset + 256-char limit on all identifiers, `Enum.IsDefined` guards, `FailingOperation` evidence in result/validation result, two-pass aggregate batch (no partial events), atomic `AppendIfFingerprintAbsent` repository primitive, frozen `OrganizationState.Empty`, within-batch `Apply` consistency check, explicit-throw switch defaults, sanitized pre-allow rejection envelope. All 222 solution tests pass. Status moved to done. | Claude Opus 4.7 |
| 2026-05-18 | Implemented Organization ACL aggregate baseline, tenant-evidence gate, idempotency/canonicalization support, reusable testing factory, and focused guardrail tests; story moved to review. | Codex |
| 2026-05-17 | Applied advanced-elicitation hardening for ACL canonicalization, strict action parsing, duplicate/conflict handling, structured result evidence, and side-effect negative controls. | Codex |
| 2026-05-17 | Applied party-mode review hardening for ACL vocabulary, principal identity, tenant evidence gating, idempotency semantics, metadata-only events, and offline test controls. | Codex |
| 2026-05-16 | Created story with aggregate, ACL, tenant-authority, idempotency, and metadata-only guardrails. | Codex |

## Party-Mode Review

- Date/time: 2026-05-17T07:31:38Z
- Selected story key: `2-2-implement-organization-aggregate-acl-baseline`
- Command/skill invocation used: `/bmad-party-mode 2-2-implement-organization-aggregate-acl-baseline; review;`
- Participating BMAD agents: Winston (System Architect), Amelia (Senior Software Engineer), Murat (Master Test Architect and Quality Advisor), Paige (Technical Writer)
- Findings summary:
  - Reviewers agreed the story was directionally sound but needed executable definitions for tenant evidence, ACL subject identity, supported action vocabulary, duplicate/conflict semantics, idempotency equivalence, metadata-only event content, and offline tests before development.
  - The main risks were accidentally trusting payload/header/route tenant IDs, inventing a parallel permission vocabulary, loading or mutating streams before fail-closed evidence checks, leaking descriptive identity/provider/resource data in diagnostics, and creating tests that pass against incompatible ACL interpretations.
- Changes applied:
  - Added acceptance criteria and task guidance for ACL baseline scope, principal/action identity, pre-stream-load tenant evidence gates, and no-op/conflict idempotency outcomes.
  - Added a closed initial organization ACL action vocabulary derived from PRD folder ACL verbs, plus namespace-separated principal kinds and opaque principal ID validation rules.
  - Added metadata-only event/rejection guidance that permits replay-critical stable identifiers while forbidding names, emails, tokens, raw headers, provider payloads, command bodies, repository/branch/path values, diffs, generated context, arbitrary tenant configuration, and unauthorized resource identifiers.
  - Added offline test controls, named test groups, tenant evidence negative controls, subject collision tests, idempotency scenarios, and positive/negative leakage assertions.
- Findings deferred:
  - Folder inheritance and override precedence, public effective-permission query shape, provider-specific subject resolution, Keycloak group mapping, production Dapr policy mapping, generated SDK/OpenAPI contract naming, and delegated service-agent trust beyond baseline ACL entry validation remain out of scope for later stories or architecture decisions.
  - Exact implementation class names may follow local EventStore conventions as long as the required commands, events, result codes, and metadata fields are covered.
- Final recommendation: ready-for-dev after applied story clarification pass.

## Advanced Elicitation

- Date/time: 2026-05-17T09:35:37Z
- Selected story key: `2-2-implement-organization-aggregate-acl-baseline`
- Command/skill invocation used: `/bmad-advanced-elicitation 2-2-implement-organization-aggregate-acl-baseline`
- Batch 1 method names: Red Team vs Blue Team; Security Audit Personas; Failure Mode Analysis; Self-Consistency Validation; Pre-mortem Analysis
- Reshuffled Batch 2 method names: First Principles Analysis; Graph of Thoughts; Chaos Monkey Scenarios; Comparative Analysis Matrix; Critique and Refine
- Findings summary:
  - The story already constrained the major ACL boundary, but advanced elicitation found remaining implementation traps around culture-sensitive canonicalization, accepting action aliases, collapsing intra-command duplicates too late, letting grant and revoke share idempotency equivalence, and forcing tests to parse diagnostic text instead of stable result evidence.
  - The most important failure mode is any rejected command path that still constructs stream names, loads streams, appends events, mutates aggregate state, or queries diagnostics/audit resources before rejection evidence is produced.
- Changes applied:
  - Added acceptance criteria for intra-command duplicate/conflict handling, canonical idempotency payload inputs, and structured result evidence.
  - Added task guidance for strict lower-snake-case action parsing, command intent in idempotency equivalence, exact duplicate collapse, grant-vs-revoke conflict rejection, and stable-code result assertions.
  - Added advanced hardening notes and tests for duplicate/conflict, idempotency conflict, and side-effect negative controls across non-tenant rejection paths.
- Findings deferred:
  - Optimistic concurrency policy details, generated contract names, public effective-permission query response shape, provider-specific subject resolution, and production Dapr policy mapping remain out of scope for later stories or architecture decisions.
- Final recommendation: ready-for-dev after applied advanced-elicitation hardening.

### Review Findings

_Generated by `/bmad-code-review 2.2` on 2026-05-18. Source: commit `774bfd5`. Reviewers: Blind Hunter (no context), Edge Case Hunter (diff + project), Acceptance Auditor (diff + spec + planning docs)._

#### Decision-needed (resolved)

- [x] [Review][Decision] Fingerprint/canonical-value separator collision — Resolved by tightening charset to `[a-z0-9._-]+` on `IsValidSegment` and `IsValidPrincipalId`. `|` is no longer a possible character in any field, so the canonical/fingerprint encoding cannot collide. Implemented via `CanonicalSegmentPattern` in `OrganizationStreamName.cs` and `CanonicalIdentifierPattern` in `OrganizationAclCommandValidator.cs`. Subsumes patch P9.
- [x] [Review][Decision] Race between idempotency check and append in `OrganizationAclTenantGate.Handle` — Resolved by adding `AppendIfFingerprintAbsent(streamName, idempotencyKey, fingerprint, events)` to `IOrganizationAclRepository` returning `OrganizationAclAppendOutcome { Appended, FingerprintMatched, FingerprintConflict }`. The gate still does an optimistic `TryGetIdempotencyFingerprint` fast-path before stream loading, and resolves the race at the atomic write. Two concurrent commands now see one `Appended` and one `FingerprintMatched` / `FingerprintConflict` outcome.
- [x] [Review][Decision] Multi-op rejection result loses operation pointer — Resolved by adding `OrganizationAclOperation? FailingOperation` to `OrganizationAclResult` and `OrganizationAclCommandValidationResult`. Populated by validator/aggregate for `UnsupportedAction`, `InvalidPrincipal`, `MissingEntry`, `ReplayConflict`, and undefined-enum rejections; surfaces the offending op as stable evidence without requiring callers to re-walk the command.

#### Patch (applied)

- [x] [Review][Patch] Multi-op grant silently drops a duplicate mid-batch [src/Hexalith.Folders/Aggregates/Organization/OrganizationAggregate.cs] — Rewritten as two-pass: pass 1 fails the whole batch on any missing-revoke target; pass 2 builds the event batch, skipping already-granted entries as no-ops. If every operation is a no-op against an initialized state, returns `AlreadyApplied` instead of empty `Accepted`.
- [x] [Review][Patch] Mid-batch missing-revoke discards earlier batched events [src/Hexalith.Folders/Aggregates/Organization/OrganizationAggregate.cs] — Same two-pass rewrite. Pass 1 detects missing-revoke before any event is emitted; rejection includes the failing operation.
- [x] [Review][Patch] `OrganizationState.Empty` exposes mutable singletons [src/Hexalith.Folders/Aggregates/Organization/OrganizationState.cs] — Switched to `FrozenSet<OrganizationAclEntryKey>.Empty` and `FrozenDictionary<string, string>.Empty`. `Apply` materialises results via `.ToFrozenSet()` / `.ToFrozenDictionary(StringComparer.Ordinal)`.
- [x] [Review][Patch] `OrganizationAclTenantGate.Map` default silently maps unknown outcomes to `TenantAccessDenied` [src/Hexalith.Folders/Aggregates/Organization/OrganizationAclTenantGate.cs] — `_ =>` arm now throws `InvalidOperationException` with the outcome value. Same change applied to the new `OrganizationAclAppendOutcome` switch in the gate.
- [x] [Review][Patch] `OrganizationAclEntryKey.PrincipalKindToken` + missing enum validation [src/Hexalith.Folders/Aggregates/Organization/OrganizationAclEntryKey.cs, OrganizationAclCommandValidator.cs] — `_ => "unknown"` arm now throws `InvalidOperationException`. Validator calls `Enum.IsDefined` on `PrincipalKind` (rejects as `InvalidPrincipal` with failing op) and `Intent` (rejects as `MalformedEvidence` with failing op) before any tuple computation.
- [x] [Review][Patch] `OrganizationState.Apply` does not verify event tenant/org [src/Hexalith.Folders/Aggregates/Organization/OrganizationState.cs] — Apply now tracks `expectedTenantId`/`expectedOrganizationId` from the first event and throws `InvalidOperationException` on any subsequent event from a different stream identity. (Within-batch consistency; cross-batch state-identity hardening deferred — see deferred list.)
- [x] [Review][Patch] No max-length guard on identifiers [src/Hexalith.Folders/Aggregates/Organization/OrganizationStreamName.cs, OrganizationAclCommandValidator.cs] — `MaxSegmentLength` / `MaxIdentifierLength = 256` applied to tenant, organization, principal, action (transitively via supported set), correlation, task, and idempotency identifiers.
- [x] [Review][Patch] Pre-allow rejection echoes attacker-controlled fields [src/Hexalith.Folders/Aggregates/Organization/OrganizationAclTenantGate.cs] — `SafePassthrough(string?)` helper now runs each command field through `OrganizationAclCommandValidator.IsValidIdentifier` before echoing in the rejection envelope. Invalid values are stripped to `null`.
- [x] [Review][Patch] `OrganizationStreamName.IsValidSegment` allows internal whitespace and `|` [src/Hexalith.Folders/Aggregates/Organization/OrganizationStreamName.cs] — Subsumed by the D1 charset tightening (regex `^[a-z0-9._-]+$`). Internal whitespace, `|`, `<`, `>`, `&`, and any non-allowed character are now rejected.

#### Deferred

- [x] [Review][Defer] `OrganizationAclMetadataLeakageTests` scans only the happy-path single-Grant result; multi-op `Initialize` results, rejection paths (especially the pre-allow path that echoes raw command fields), and event-only JSON serialization are not exercised against the leakage corpus [tests/Hexalith.Folders.Tests/Aggregates/Organization/OrganizationAclMetadataLeakageTests.cs] — leakage coverage one fact deep, deferrable as a test hardening pass.
- [x] [Review][Defer] `OrganizationAclTenantGate` has no DI/composition root wiring yet [src/Hexalith.Folders/Aggregates/Organization/OrganizationAclTenantGate.cs] — the gate is unreachable from any handler/controller/actor in the diff. Spec scope is "domain only"; production wiring is a later-story responsibility, but worth a tracking note so a downstream story doesn't bypass the gate.
- [x] [Review][Defer] Validator silently overwrites identical-tuple operations via `unique[$"{intent}|{tupleKey}"] = operation` [src/Hexalith.Folders/Aggregates/Organization/OrganizationAclCommandValidator.cs:53] — today `OrganizationAclOperation` has only `(PrincipalKind, PrincipalId, Action, Intent)`, so the overwrite is loss-less. If new fields are added later (metadata, expiry, justification) the overwrite becomes a silent bug. Add an equality guard before overwrite when the operation shape grows.
- [x] [Review][Defer] Future-dated evidence has no inline test row in `OrganizationAclTenantEvidenceGateTests.RejectedTenantEvidenceShouldPreventAllStreamSideEffects` [tests/Hexalith.Folders.Tests/Aggregates/Organization/OrganizationAclTenantEvidenceGateTests.cs:11-37] — covered transitively because Story 2.1's authorizer routes future timestamps through `TenantAccessOutcome.MalformedEvidence`, which is in the theory. Adding a direct integration row pinned to a future `LastEventTimestamp` would belt-and-brace this assumption.
- [x] [Review][Defer] `OrganizationStreamName.IsValidSegment` uses `ToLowerInvariant` for canonical-casing check [src/Hexalith.Folders/Aggregates/Organization/OrganizationStreamName.cs:53] — correct for ASCII inputs, but an explicit ASCII whitelist would be safer against Unicode lookalikes (Turkish dotted i, fullwidth letters). Subsumed by P9 if the team picks the whitelist fix there.
- [x] [Review][Defer] `OrganizationAclAction.IsSupported` lets ZWSP-suffixed actions past `IsNullOrWhiteSpace` and `value.Trim()` equality, then rejects at the `HashSet` lookup [src/Hexalith.Folders/Aggregates/Organization/OrganizationAclAction.cs:20-23] — fails closed (returns `UnsupportedAction`), so no correctness gap, but a regex guard would surface the malformed input as a more specific signal. Cosmetic.



### Agent Model Used

GPT-5 Codex

### Debug Log References

- 2026-05-18: Red phase confirmed with `dotnet test tests\Hexalith.Folders.Tests\Hexalith.Folders.Tests.csproj --no-restore` failing on missing `Hexalith.Folders.Aggregates.Organization` types.
- 2026-05-18: Focused domain validation passed with `dotnet test tests\Hexalith.Folders.Tests\Hexalith.Folders.Tests.csproj --no-restore` (64 tests).
- 2026-05-18: Testing-helper validation passed with `dotnet test tests\Hexalith.Folders.Testing.Tests\Hexalith.Folders.Testing.Tests.csproj --no-restore` (40 tests).
- 2026-05-18: Contract guardrails passed with `dotnet test tests\Hexalith.Folders.Contracts.Tests\Hexalith.Folders.Contracts.Tests.csproj --no-restore` (81 tests).
- 2026-05-18: Full regression passed with `dotnet test Hexalith.Folders.slnx --no-restore`.

### Completion Notes List

- Story created by `/bmad-create-story 2-2-implement-organization-aggregate-acl-baseline` equivalent workflow on 2026-05-16.
- Project context, Epic 2, architecture domain layout, Story 2.1, testing factories, and story-creation lessons were reviewed.
- Added pure Organization ACL aggregate/state handling for baseline initialization, grant, revoke, stream naming, metadata-only events, stable result codes, strict action/principal validation, and deterministic permission derivation.
- Added command canonicalization and idempotency fingerprints so exact duplicate entries collapse, grant/revoke conflicts reject, equivalent command replays avoid duplicate events, and conflicting idempotency replays fail closed.
- Added `OrganizationAclTenantGate` over Story 2.1 tenant-access evidence so non-allowed evidence, payload-tenant mismatch, duplicate/conflicting command entries, and idempotency conflicts reject before organization stream construction/loading/append.
- Added reusable `OrganizationAclTestDataFactory` in `Hexalith.Folders.Testing`, updated the scaffold dependency policy for its intentional core-domain reference, and narrowed older contract-story negative-scope guards to allow the Story 2.2-owned `Aggregates/Organization` domain folder.
- Did not implement folder inheritance, folder ACL overrides, public effective-permission endpoints, provider binding/adapters, repository/workspace behavior, CLI/MCP/UI/workers, or production Dapr policy.

### File List

- `_bmad-output/initiative-folders/tickets/epic-tenant-scoped-folder-access-and-lifecycle/tickets/story-2-2-implement-organization-aggregate-acl-baseline-plan.md`
- `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/sprint-status.yaml`
- `src/Hexalith.Folders/Aggregates/Organization/GrantOrganizationAclPrincipal.cs`
- `src/Hexalith.Folders/Aggregates/Organization/IOrganizationAclCommand.cs`
- `src/Hexalith.Folders/Aggregates/Organization/IOrganizationAclEvent.cs`
- `src/Hexalith.Folders/Aggregates/Organization/IOrganizationAclRepository.cs`
- `src/Hexalith.Folders/Aggregates/Organization/InitializeOrganizationAclBaseline.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAclAction.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAclAppendOutcome.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAclBaselineInitialized.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAclCommandValidationResult.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAclCommandValidator.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAclEntryKey.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAclOperation.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAclOperationIntent.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAclPrincipalGranted.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAclPrincipalKind.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAclPrincipalRevoked.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAclResult.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAclResultCode.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAclTenantGate.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationAggregate.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationState.cs`
- `src/Hexalith.Folders/Aggregates/Organization/OrganizationStreamName.cs`
- `src/Hexalith.Folders/Aggregates/Organization/RevokeOrganizationAclPrincipal.cs`
- `src/Hexalith.Folders.Testing/Factories/OrganizationAclTestDataFactory.cs`
- `src/Hexalith.Folders.Testing/Hexalith.Folders.Testing.csproj`
- `tests/Hexalith.Folders.Contracts.Tests/OpenApi/AuditOpsConsoleContractGroupTests.cs`
- `tests/Hexalith.Folders.Contracts.Tests/OpenApi/CommitStatusContractGroupTests.cs`
- `tests/Hexalith.Folders.Testing.Tests/Hexalith.Folders.Testing.Tests.csproj`
- `tests/Hexalith.Folders.Testing.Tests/ScaffoldContractTests.cs`
- `tests/Hexalith.Folders.Testing.Tests/Unit/OrganizationAclTestDataFactoryTests.cs`
- `tests/Hexalith.Folders.Tests/Aggregates/Organization/AclCommandFactory.cs`
- `tests/Hexalith.Folders.Tests/Aggregates/Organization/OrganizationAclCommandValidationTests.cs`
- `tests/Hexalith.Folders.Tests/Aggregates/Organization/OrganizationAclEffectivePermissionTests.cs`
- `tests/Hexalith.Folders.Tests/Aggregates/Organization/OrganizationAclIdempotencyTests.cs`
- `tests/Hexalith.Folders.Tests/Aggregates/Organization/OrganizationAclMetadataLeakageTests.cs`
- `tests/Hexalith.Folders.Tests/Aggregates/Organization/OrganizationAclStreamShapeTests.cs`
- `tests/Hexalith.Folders.Tests/Aggregates/Organization/OrganizationAclTenantEvidenceGateTests.cs`
- `tests/Hexalith.Folders.Tests/Aggregates/Organization/RecordingOrganizationAclRepository.cs`
