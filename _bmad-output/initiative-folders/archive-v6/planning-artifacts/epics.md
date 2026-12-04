---
stepsCompleted:
  - step-01-validate-prerequisites
  - step-02-design-epics
  - step-03-create-stories
  - step-04-final-validation
  - step-01-validate-prerequisites-relock-2026-09-18
  - step-02-design-epics-relock-2026-09-18
  - step-03-create-stories-relock-2026-09-18
  - step-04-final-validation-relock-2026-09-18
inputDocuments:
  - "_bmad-output/planning-artifacts/prd.md"
  - "_bmad-output/planning-artifacts/architecture.md"
  - "_bmad-output/planning-artifacts/ux-design-specification.md"
  - "_bmad-output/planning-artifacts/epics.md"
  - "_bmad-output/planning-artifacts/planning-story-manifest.yaml"
  - "_bmad-output/planning-artifacts/sprint-change-proposal-2026-09-17.md"
  - "_bmad-output/planning-artifacts/planning-story-manifest-v2-relock-input.yaml"
  - "_bmad-output/planning-artifacts/planning-authority-relock-approval-register.yaml"
---

# Hexalith.Folders - Epic Breakdown

**Approved McpCli course correction (2026-09-27, extended 2026-11-10).** Stories 5.2–5.7, 7.13, and 8.3 that name Folders CLI/MCP adapters stay done as historical compatibility evidence. Story 11.6 is safety work on the frozen adapters. Stories 5.8–5.11 are re-scoped to McpCli enrollment slices, and Stories 5.12–5.15 are added (`sprint-change-proposal-2026-11-10.md`). Preserve C13 lifecycle, authorization, idempotency, status, error, and audit behavior. McpCli owns the generic heads, the Folders inventory re-disposition, and its own enrollment gates. Folders owns the decorated Contracts, domain-service enforcement, and retirement of its legacy binaries.


## Overview

This document provides the complete epic and story breakdown for Hexalith.Folders, decomposing the requirements from the PRD, UX Design if it exists, and Architecture requirements into implementable stories.

## Requirements Inventory

### Functional Requirements

#### Capability Contract Terms

- FR1: Public documentation, Contract Spine descriptions, generated SDK names, CLI/MCP help, and console labels use the Glossary terms consistently; documentation/schema checks fail on conflicting synonyms or state casing.
- FR2: Each required surface documents and demonstrates the ordered canonical lifecycle from provider readiness through binding, preparation, lock, mutations, one durable commit, context/status/audit, and cleanup visibility, including failure transitions.
- FR3: Every Contract Spine operation declares mutation or read-only classification in C13; mutations follow the all-mutations idempotency contract and reads reject idempotency keys.

#### Authorization and Tenant Boundary

- FR4: Tenant administrators own tenant-level Folders configuration for provider bindings, credential references, repository naming/default-ref and capability policy, folder ACLs, and archive decisions; tenant-scoped operators may validate but may not modify it.
- FR5: Tenant administrators can grant and revoke folder access for users, groups, roles, and delegated service agents; the resulting operation-family scope is visible in effective permissions and auditable without exposing hidden principals.
- FR6: Authorized actors can inspect effective permissions for a folder or task context.
- FR7: Platform engineers and tenant administrators can inspect whether a tenant is ready to run repository-backed workspace tasks.
- FR8: The system can evaluate every operation against tenant, principal, delegated actor, provider, repository, folder, workspace, and task scope; the OQ3 authorization matrix records the evaluated operation family for every protected operation, and a scope dimension missing from a decision is a failing conformance defect.
- FR9: The system can deny unauthorized or cross-tenant operations before exposing folder, repository, credential, lock, file, audit, provider, or context information; the denial response for absent, cross-tenant, and hidden resources is equivalent in status, category, code, message, and detail keys apart from correlation and per-request instance identity, and isolation tests assert zero protected-resource reads before the denial through the test-harness access counters.
- FR10: The system can produce authorization evidence for allowed and denied operations without exposing unauthorized resource details; every allow and deny decision emits exactly one metadata-only audit record carrying actor, tenant, operation, operation family, result, and correlation ID.

#### Folder Lifecycle

- FR11: Authorized actors with fresh tenant authority can create a logical folder within that tenant and receive its tenant-scoped managed identity and initial lifecycle state; denial creates no folder or provider side effect and uses the safe authorization/lifecycle result.
- FR12: Authorized actors can inspect folder lifecycle and binding status with freshness and availability metadata; an unauthorized, hidden, stale, or unavailable state uses the canonical non-enumerating result rather than partial binding details.
- FR13: Tenant administrators can archive a folder only when it has no active task, no lock in state `locked`, and no `changes_staged`, `dirty`, `unknown_provider_outcome`, or `reconciliation_required` workspace. Archive denies later repository, workspace, file, and commit mutations with a stable, non-enumerating lifecycle result; tenant administrators may still revoke access and administer legal-hold or retention metadata through separately authorized governance operations. The provider repository remains provider-owned and is neither deleted nor mutated by archive.
- FR14: Archived-folder views retain each metadata-only lifecycle, audit, lock, timeline, and last-commit field for that field's C3 data-class period. When one class expires before another, the view omits the expired field and exposes its safe retention-expired marker; it never extends a shorter class to match seven-year audit retention. File content, credentials, and unauthorized existence remain hidden.

#### Provider Readiness and Repository Binding

- FR15: Tenant administrators can configure supported Git provider bindings, credential references, repository naming/default-ref policy, and required capability policy; platform engineers can validate the resulting readiness.
- FR16: Authorized actors can validate provider readiness before repository-backed folder creation or binding.
- FR17: The system can report provider readiness diagnostics with safe reason, retryability, remediation category, provider reference, and correlation ID; every readiness failure maps to one FR44 category, and readiness never reports ready while any required capability is unsupported or unknown.
- FR18: Authorized actors can create a repository-backed folder when readiness checks pass and receive its canonical provider/repository binding plus inspectable folder/workspace state; failed readiness or authorization creates no repository or binding side effect and returns the canonical safe result.
- FR19: Authorized actors can bind a pre-created provider repository when readiness, repository access, duplicate/alias detection, and branch/ref policy pass; unsupported eligibility is rejected without revealing unauthorized repository existence.
- FR20: Authorized tenant administrators can define or select the branch/ref policy used by repository-backed folder tasks; an accepted policy becomes part of readiness, binding, and the canonical serializing target, while invalid or unauthorized changes are rejected without changing the active binding.
- FR21: The system can expose provider, credential-reference, repository-binding, branch/ref, and capability metadata without exposing secrets; redaction tests with sentinel secrets prove that no credential value, token, or unauthorized repository identity appears in any binding, readiness, or diagnostic response.
- FR22: The system can expose GitHub and Forgejo capability differences required to complete the canonical lifecycle; readiness and provider-support responses enumerate the C13-declared capability set per provider as supported, unsupported, or unknown, and a client never has to infer a difference from a failed operation.
- FR23: Platform engineers can inspect provider product, instance identity, observed version/API profile, accepted credential profile, and supported/unsupported/unknown capability status for the canonical lifecycle; unknown or incompatible evidence cannot report ready.

#### Workspace and Lock Lifecycle

- FR24: Authorized actors can prepare a workspace only when provider readiness, repository binding, branch/ref policy, fresh authorization, and task context are valid; failure leaves an inspectable lifecycle state and no unauthorized side effect.
- FR25: Authorized actors can acquire a task-scoped mutation lock for the canonical tenant/provider/repository/ref identity; aliases resolving to the same identity must collide.
- FR26: Authorized actors can inspect permitted lock state, owner, task, age, expiry, and retry eligibility metadata.
- FR27: Competing mutations against the same serializing identity are deterministically denied without file, provider, repository, or commit side effects; the denial emits one metadata-only audit record, and authorized callers receive safe conflict and retry-eligibility metadata.
- FR28: Lock state is exposed only as `unlocked`, `locked`, `expired`, `stale`, or `revoked`, separately from workspace lifecycle and operator disposition.
- FR29: Authorized owners can release a workspace lock when no changes remain staged, presenting the task identity and lock-ownership proof; while the idempotency record is unexpired, equivalent retries preserve one logical release result, while expired keys return `idempotency_key_expired` without execution and revoked or non-owner attempts fail safely.
- FR30: Platform-owned automatic cleanup begins only after task-terminal closure and no active task, retries safely without caller action, and deletes temporary working files at the C3 seven-day boundary. Dirty, unknown-provider-outcome, and reconciliation-required workspaces are not cleanup-eligible. Failed/inaccessible closure records final metadata-only evidence and operator disposition before starting the seven-day observation window. Authorized callers can inspect pending, retrying, completed, or failed cleanup with reason, retryability, timestamp, and correlation ID; cleanup failure escalates to operators but never deletes required audit evidence. User-triggered cleanup/repair is not MVP.
- FR31: Authorized actors can inspect workspace lifecycle, lock state, operator disposition, projection freshness/checkpoint, retryability, and whether task, audit, provider, or index status is current, delayed, failed, stale, or unavailable.

#### File Operations and Context Queries

- FR32: Authorized actors can apply one or many add/change/remove mutations within a prepared, freshly authorized, locked task workspace without auto-commit; a first-class move/rename is not MVP and is represented by add plus remove under the same task and commit.
- FR33: The system can reject file operations that violate workspace boundary, path, branch/ref, lock, tenant, provider, or folder policy; a rejected request applies no part of its change set, returns the applicable FR44 category, and leaves the workspace lifecycle and lock state unchanged.
- FR34: Authorized actors can request policy-filtered live-workspace context through tree, metadata, glob, bounded range, and supported text-body search with at most 100 requested paths, 2,000 tree entries, 500 search/glob results, a 262,144-byte bounded range, a 1,048,576-byte aggregate response, and 2 seconds of server execution.
- FR35: Live-workspace context queries enforce authorization and path policy before filtering or shaping; body-search results contain only authorized C9-wrapped relative identity, line/byte location, match classification, and a bounded live snippet. Supported truncation sets `isTruncated`, range and file content are never silently truncated, and a request whose excess cannot be handled by supported truncation returns the stable input/response-limit result without logging raw queries, path lists, content, or hidden existence.
- FR36: The operations console must remain read-only and excluded from file editing or file-content browsing capabilities.

#### Commit, Evidence, and Idempotency

- FR37: Authorized actors can commit a valid locked workspace only when fresh authorization holds; success requires provider-confirmed durable update of the bound remote/ref and returns the commit reference. An unconfirmed result first moves the workspace to `unknown_provider_outcome`; only exhausted or conflicting automatic evidence moves it to `reconciliation_required`.
- FR38: Authorized actors can attach task, operation, correlation, actor, author, branch/ref, commit message, and changed-path metadata to file operations and commits only within the Contract Spine's closed length/character constraints and C9 classification. Suspected secrets or content-like payloads in metadata are rejected before provider, event, audit, or diagnostic emission.
- FR39: The system exposes metadata-only task and commit evidence including provider, repository binding, tenant-sensitive branch/ref and changed-path metadata, durable result status, commit reference, timestamps, task ID, operation ID, and correlation ID under C9 classification.
- FR40: The system reports failed, incomplete, duplicate, retried, or conflicting operations with stable status and audit evidence; `unknown_provider_outcome` instructs callers to wait/query during bounded automatic checks, while `reconciliation_required` blocks retry and instructs human escalation.
- FR41: Every mutating Contract Spine operation supports idempotent retry while its idempotency record is unexpired within the declared retention tier: equivalent tenant-scoped intent returns the same logical result and cannot duplicate events, provider writes, files, repositories, commits, audits, or idempotency records. After expiry, the old key returns `idempotency_key_expired`, requires state refresh, and never executes automatically as a new intent.
- FR42: While an idempotency record is unexpired, reuse of its key with different intent returns the canonical idempotency-conflict result without revealing protected prior intent; an expired key returns `idempotency_key_expired` regardless of submitted intent, and non-mutating operations reject idempotency keys.

#### Error, Status, and Diagnostics Contract

- FR43: Every supported surface exposes the Contract Spine error taxonomy with category, code, safe message, correlation ID, optional task ID, retryability, client action, and closed metadata-only details visibility.
- FR44: The error taxonomy is the single caller-visible enumeration of outcome families and must distinguish safe denial (the one caller-visible outcome for tenant authorization denied, absent, cross-tenant, hidden-resource, audit-scope, and unauthorized missing-binding or missing-policy cases, carried today by the Spine as category `tenant_access_denied` with code `resource_unavailable`), validation failure, authentication failure, invalid state transition, folder ACL denied, credential reference missing or invalid, provider readiness failed, provider permission insufficient, provider unavailable, provider rate limited, unsupported provider capability, repository conflict, duplicate binding, branch/ref conflict, workspace not ready, lock conflict, stale or interrupted lock, stale workspace, dirty workspace, folder archived, content unavailable, path validation failed, file operation failed, commit failed, unknown provider outcome, reconciliation required, duplicate operation, idempotency conflict, expired idempotency key, read-model unavailable, input limit exceeded, and transient infrastructure failure; the Contract Spine maps each family to one or more closed categories and codes, and that mapping is C13 evidence. The stable expired-key result uses code `idempotency_key_expired`, is not retryable with the old key, and instructs the client to refresh state before submitting equivalent intent with a new key.
- FR45: The system exposes the complete canonical workspace lifecycle and the separate lock-state vocabulary defined in the Glossary, without substituting generic operation status.
- FR46: After preparation, lock, file, commit, provider, authorization, index, or read-model failure, authorized callers receive the resulting lifecycle/lock state, safe cause category, retry eligibility, client action, correlation ID, and available metadata-only evidence.

#### Cross-Surface Contract

- FR47: API consumers can use the versioned REST transport for every current Contract Spine operation, with emitted schemas validated against the canonical OpenAPI 3.1 spine and every C13-required REST cell passing the shared authorization, idempotency, lifecycle, error, and audit scenarios.
- FR48: `Hexalith.McpCli` CLI users can perform every owner-approved, agent-eligible C13 CLI cell of the canonical repository-backed task lifecycle after Folders Contracts and Gateway enrollment. Shared operation-identity, authorization, idempotency, status, error, and audit scenarios must pass; unsupported legacy-only cells require an explicit replace, withdraw, or defer inventory decision before the Folders CLI retires.
- FR49: `Hexalith.McpCli` MCP clients can perform every owner-approved, agent-eligible C13 MCP cell of the canonical repository-backed task lifecycle after Folders Contracts and Gateway enrollment. The same operation-identity, authorization, idempotency, status, error, and audit scenarios must pass; unsupported legacy-only tools and resources require an explicit replace, withdraw, or defer inventory decision before the Folders MCP server retires.
- FR50: SDK consumers can perform every C13-required SDK cell of the canonical repository-backed task lifecycle and pass the shared operation-identity, authorization, idempotency, status, error, and audit scenarios.
- FR51: The system can expose cross-surface equivalence for authorization behavior, error categories, operation IDs, audit records, status transitions, and provider capability behavior; the C13 parity oracle reports zero material deltas across REST, SDK, CLI, and MCP for every supported cell, and any delta fails the release gate.

#### Audit and Operations Visibility

- FR52: Tenant-scoped operators can inspect read-only readiness, binding, workspace lifecycle, lock state, disposition, durable commit, failure, provider, credential-reference, and sync status without global cross-tenant browsing.
- FR53: Operators and audit reviewers can inspect metadata-only audit trails for successful, denied, failed, retried, and duplicate operations.
- FR54: Authorized audit reviewers can reconstruct incidents from immutable C9-classified metadata covering actor, tenant, task, operation/correlation identity, provider, binding, folder, result, timestamp, lifecycle/lock state, and durable commit reference without exposing file bodies or hidden resources.
- FR55: File contents, diffs, generated context, provider payloads/tokens, credential material, secrets, and unauthorized existence are excluded from events, logs, traces, metrics, projections, audit, diagnostics, errors, and console responses; redaction is visibly distinct from missing or unknown.
- FR56: Normal operation timelines come from projections. During projection degradation, bounded redacted event evidence is available only if, before any stream lookup, event counting, checkpoint lookup, filtering, or shaping, the same actor holds incident-admin permission and fresh current tenant/folder authorization. The view remains metadata-only and read-only, shows a persistent degraded warning, last checkpoint, correlation ID, and time window, and exposes no mutation or repair path; missing-admin, wrong-tenant, revoked, stale, hidden-resource, and folder-denied attempts fail before observation and emit one safe denial audit record.
- FR57: Platform engineers can inspect provider support evidence for GitHub and Forgejo where it affects operational readiness.

#### Authorized Search Facade

- FR58: Developers and AI agents can search authorized metadata tokens derived from indexed mutation metadata and query indexing status through REST, SDK, CLI, and MCP. Before egress, every hit is security-trimmed to the current tenant/folder/workspace authority and hydrated against current Folders state; stale, archived, revoked, unauthorized, or hidden hits are dropped. Results expose only C9-classified metadata, opaque authorized identity, and indexing/status evidence—never raw paths, file bodies, snippets, source URIs, or hidden-resource existence. Index or facade unavailability is explicit and fail-safe.

### Non-Functional Requirements

#### Security and Tenant Isolation

- NFR1: Tenant isolation must be enforced on every command, query, event, read-model view, lock, repository binding, context query, cleanup view, asynchronous provider side effect, and audit record. No incoming webhook ingestion exists in MVP.
- NFR2: Cross-tenant access leaks are zero-tolerance defects. No object from tenant A may be retrievable, inferable, lockable, committed, queried, audited, or visible from tenant B.
- NFR3: Tenant isolation tests must cover API responses, errors, events, logs, metrics labels, projections, cache keys, lock keys, temporary paths, provider credentials, repository bindings, asynchronous work, audit records, index results, and context-query results.
- NFR4: File contents, diffs, prompts, provider tokens, credential material, secrets, remote URLs with embedded credentials, generated context payloads, and unauthorized resource existence must not appear in events, logs, traces, metrics, projections, diagnostics, audit records, provider payload snapshots, exception messages, command arguments, or console responses.
- NFR5: Secrets and sensitive payloads must be redacted at source, with automated sanitizer tests and forbidden-field scanning in CI.
- NFR6: Authorization denials must use safe error shapes that avoid unauthorized resource enumeration.
- NFR7: Every mutation and asynchronous side effect must revalidate current tenant, folder, delegated-actor, binding, and credential authority before touching a protected resource; revocation fails closed and changes any held lock to revoked/inaccessible.
- NFR8: Paths, repository names, branch names, and commit messages are tenant-sensitive by default. Authorized tenant members and tenant-scoped operators with need-to-know may view them; cross-tenant/external diagnostics redact them. A tenant confidential override replaces cleartext at event write, before persistence, with a stable tenant-scoped correlation token that preserves equality/linkage across authorized incident records but cannot reveal the original value; no cleartext confidential value is ever made durable. Redacted, hidden, unknown, missing, stale, and unavailable remain visibly distinct.
- NFR9: Credential references must be validated and displayed only as non-secret identifiers or status indicators.
- NFR10: Provider credentials and repository bindings must be tenant-scoped and must not be reused across tenants, even if repository URLs appear identical.
- NFR11: Provider credentials must use the least privilege required for supported lifecycle operations and must be validated against required provider capabilities before use.
- NFR12: Build, dependency, package, and generated SDK artifacts must be traceable to source and must not include secrets or tenant data.

#### Reliability, Idempotency, and Failure Visibility

- NFR13: Workspace lifecycle uses only the canonical lowercase wire states defined in the Glossary; lock state and generic operation-execution status are separate dimensions and must be labeled as such.
- NFR14: Every accepted operation exposes operation identity, workspace lifecycle, applicable lock state, projection freshness, and a terminal or inspectable non-terminal outcome.
- NFR15: Repository-backed task lifecycle operations must leave an inspectable final or intermediate state after interruption, provider failure, commit failure, lock contention, read-model lag, or retry.
- NFR16: When an external effect is unconfirmed, the workspace immediately enters `unknown_provider_outcome` and permits only bounded automatic read-only checks; exhausted or conflicting evidence moves the workspace to `reconciliation_required`, blocks retry, mutation, and takeover, and requires human escalation. These states never collapse into a generic failure.
- NFR17: Idempotency keys are required for every mutating Contract Spine operation; non-mutating operations reject them.
- NFR18: While the idempotency record is unexpired within its declared retention tier, a repeated call with the same key and equivalent payload must return the same logical result, and the same key with a conflicting payload must return an idempotency conflict. After expiry, either form of key reuse returns `idempotency_key_expired`, requires state refresh, and never executes automatically as a new request.
- NFR19: Idempotent lifecycle operations must not create duplicate domain events, duplicate provider writes, duplicate file changes, duplicate repositories, or duplicate commits.
- NFR20: Lock acquisition is deterministic and limited to one active writer per managed tenant plus canonical provider/repository identity plus normalized target ref; aliases resolving to that identity collide.
- NFR21: Lock behavior must define conflict response, lease duration, renewal behavior, expiry behavior, cleanup after failed commit, and whether commit releases the lock.
- NFR22: Lock contention, stale locks, abandoned locks, and interrupted tasks must produce deterministic status, retry eligibility, reason code, timestamp, and correlation ID.
- NFR23: A successful committed state requires provider-confirmed durable update of the bound remote/ref. A timeout or unconfirmed remote result first moves the workspace to `unknown_provider_outcome`; only exhausted or conflicting bounded evidence checks move it to `reconciliation_required`, and neither state permits blind retry.
- NFR24: Failure visibility must expose state, cause category, retryability, and correlation ID without providing automated remediation in MVP.

#### Performance and Query Bounds

- NFR25: Command submission must acknowledge accepted lifecycle commands within 1 second p95 before asynchronous provider or workspace work continues.
- NFR26: Status and audit summary queries must return within 500 ms p95 for bounded MVP inputs.
- NFR27: Context queries must return within 2 seconds p95 for bounded MVP inputs.
- NFR28: Performance targets apply to bounded MVP inputs and control-plane responses. Targets must be validated against implementation benchmarks and recalibrated before release if provider or runtime constraints make the initial target misleading.
- NFR29: Provider and workspace operations may complete asynchronously when external Git provider latency or workspace size exceeds interactive response budgets; callers must receive operation identity and status visibility rather than blocking indefinitely.
- NFR30: Context queries accept at most 100 requested paths; return at most 2,000 tree entries or 500 search/glob results; allow at most 262,144 bytes for one bounded range and 1,048,576 serialized bytes for the aggregate response; and stop after 2 seconds of server execution. Excess input returns the stable input-limit result without partial execution. Supported result truncation occurs only after authorization/path filtering and sets one `isTruncated` flag; file content is never silently truncated.
- NFR31: Query-limit audit evidence includes family, configured limit, actual count/bytes, elapsed time, truncation, safe category, and correlation ID, but excludes raw query text, file content, path lists, and unauthorized existence.
- NFR32: File tree, search, glob, metadata, and bounded range queries must protect the service from unbounded workspace scans.
- NFR33: Large file and binary handling limits must be explicit before MVP release; unsupported files must fail with stable policy errors rather than causing unbounded processing.
- NFR34: Provider calls must use explicit timeout budgets, retry limits, and backoff caps.
- NFR35: Provider calls must report timeout, rate-limit, unavailable, partial-success, and unknown-outcome states rather than leaving callers waiting indefinitely.
- NFR36: Provider rate-limit responses must preserve retry hints where available and expose retry-after or classified retryability.

#### Scalability and Capacity

- NFR37: The MVP release calibration must support 4 concurrent tenants, 2 folders per tenant, 2 active workspaces per tenant, 2 concurrent agent tasks per tenant, and at least 1 lifecycle operation per second without cross-tenant or cross-task interference.
- NFR38: Folder and workspace operations must be scoped by tenant and folder boundaries rather than relying on a single global operation bottleneck.
- NFR39: Audit, timeline, and file-context projections must remain queryable as folder history grows.
- NFR40: Large batches of file operations must remain traceable without making routine status, audit, or context queries unusable.
- NFR41: Capacity claims beyond the approved C1/C5 release-calibration units require new evidence and are not implied by this PRD.

#### Integration and Contract Compatibility

- NFR42: REST, CLI, MCP, and SDK surfaces must preserve equivalent operation identity, lifecycle semantics, authorization behavior, error categories, status transitions, and audit outcomes; transport shape and UX may differ.
- NFR43: Public contracts must be versioned. Breaking changes to lifecycle commands, queries, error categories, workspace states, provider capabilities, or audit fields require an explicit new versioned contract.
- NFR44: The product must support at least the active contract version and define a deprecation policy before removing any public lifecycle contract.
- NFR45: Shared or generated contract tests must validate the same golden lifecycle scenarios across REST, CLI, MCP, and SDK.
- NFR46: The OpenAPI 3.1 Contract Spine is the canonical operation/schema authority; the generated SDK is the typed canonical client; CLI and MCP wrap it; REST emitted schemas validate against the spine. Every current Contract Spine operation has exactly one C13 parity row.
- NFR47: GitHub and Forgejo support must be validated through provider contract tests before either provider is marked ready.
- NFR48: Provider contract tests must cover only MVP-dependent lifecycle behavior: readiness, repository binding, branch/ref handling, file operations, commit, status, provider errors, and failure behavior.
- NFR49: Supported GitHub and Forgejo products, instance/API versions, accepted credential/authentication profiles, and behavior assumptions must be published and recorded so compatibility drift is visible; unknown compatibility cannot be marked ready.
- NFR50: Provider capability differences must be reported explicitly instead of inferred by clients from failed operations.
- NFR51: Provider failures such as timeout, rate limit, authentication failure, authorization failure, repository missing, repository conflict, branch/ref conflict, unavailable provider, invalid path, commit rejected, and unknown outcome must map to stable product error categories.

#### Observability, Auditability, and Replay

- NFR52: Every successful, denied, failed, retried, or duplicate operation—including lock, file, commit, provider-readiness, and status-transition operations—must be traceable by tenant, actor, task ID, operation ID, correlation ID, folder, provider, repository binding, timestamp, result, duration, state transition, and sanitized error category where applicable.
- NFR53: Audit data must be metadata-only and sufficient to reconstruct what happened without exposing file contents or secrets.
- NFR54: Paths, commit messages, repository names, and branch names are tenant-sensitive by default under C9; authorized tenant/scoped-operator views may display them, cross-tenant/external diagnostics redact them, and a tenant confidential override stores only the stable tenant-scoped correlation token, substituted at event write so cleartext never becomes durable. Confidential incident reconstruction links operations through that token and operation/correlation identity; it does not promise recovery of the original cleartext. Provider payloads, file bodies, secrets, and generated context remain forbidden.
- NFR55: Operations-console views are projection-first, read-only, and limited to lifecycle, status, readiness, lock, failure, provider, and audit metadata. During projection degradation, the bounded incident view may expose redacted event evidence only to an actor with incident-admin permission and normal tenant/folder access. The view must include a persistent warning, last checkpoint, correlation ID, and time window.
- NFR56: Rebuilding read-model views from an empty read model must produce deterministic status, audit, and timeline results from the same ordered event stream, excluding explicitly nondeterministic generated values.
- NFR57: Lifecycle events must appear in status/audit views within a defined status-freshness target under normal operation.
- NFR58: The system must expose operational signals for provider readiness failures, stale projections, lock conflicts, dirty workspaces, failed commits, inaccessible workspaces, retryability, and cleanup status.
- NFR59: Backup or recovery expectations must preserve durable events or authoritative records needed to rebuild status, audit, and timeline projections.

#### Data Retention and Cleanup

- NFR60: C3 retention is binding: audit metadata and commit-idempotency records are retained 7 years; workspace status, provider correlation IDs, cleanup records, diagnostics/rejections, and normalized auth-claim metadata are retained 400 days; read models are retained 400 days or until rebuilt, whichever is sooner; temporary working files are deleted 7 days after task-terminal closure and no active task; folder metadata and tombstones remain for the tenant lifetime plus 400 days after the approved deletion workflow, subject to legal hold.
- NFR61: Tenant deletion anonymizes user display aliases while preserving metadata-only audit correlation/category/timestamp/outcome evidence; task-local display labels are tombstoned, secrets/content are deleted, and retained identifiers remain bounded by C3.
- NFR62: Workspace cleanup is platform-owned and automatic only after task-terminal closure and no active task. Failed/inaccessible closure records final metadata-only evidence and operator disposition before the C3 seven-day observation window starts. Dirty, unknown-provider-outcome, and reconciliation-required workspaces are excluded. Cleanup retries idempotently; MVP exposes pending/retrying/completed/failed status but no user-triggered cleanup or repair action.
- NFR63: Cleanup failures must be observable through status, reason code, retryability, timestamp, and correlation ID.
- NFR64: No cleanup process may remove audit evidence required to reconstruct completed, failed, denied, retried, duplicate, or interrupted operations.

#### Operations Console Accessibility

- NFR65: Read-only operations console flows must target WCAG 2.2 AA.
- NFR66: The console must support keyboard navigation for primary diagnostic workflows.
- NFR67: Status, failure, readiness, and lock indicators must not rely on color alone.
- NFR68: Console screens must provide visible focus states, semantic headings, readable table structure, and sufficient contrast.
- NFR69: Console text, controls, and tables must remain readable at common browser zoom levels used by operators.

#### Verification Expectations

- NFR70: Each NFR category must have at least one automated verification path or documented manual validation path before MVP release.
- NFR71: Security, tenant isolation, idempotency, provider contract, read-model determinism, and cross-surface contract compatibility NFRs must have automated tests.
- NFR72: Performance, accessibility, retention, backup/recovery, and operations-console usability NFRs must have release validation evidence before MVP acceptance.
- NFR73: Security verification must include dependency/package scanning, generated artifact review, and least-privilege provider credential validation.
- NFR74: Bearer credentials must be accepted only over HTTPS or an explicitly approved loopback development boundary.
- NFR75: Provider endpoints must deny private, loopback, link-local, metadata-service, and otherwise prohibited destinations unless an approved deployment policy explicitly allows them.
- NFR76: Protected endpoints and internal service boundaries must deny by default when authority is absent, stale, malformed, or unavailable.
- NFR77: Local CLI and MCP credential material must use owner-only storage and must never be emitted to logs, telemetry, diagnostics, or generated artifacts.
- NFR78: Repository and workspace content is untrusted input and must not control commands, paths, templates, or rendered active content without validation or neutralization.
- NFR79: Accepted mutations, their state transitions, and their required evidence must survive process restart.
- NFR80: Supported multi-replica deployments must converge on one authoritative state without seed-local or replica-local correctness assumptions.
- NFR81: Readiness must report actual dependency health and must not report ready from configuration or seed data alone.
- NFR82: Every release-significant metric and alert must have demonstrated emission, a named owner, and fault-path evidence.
- NFR83: Release evidence must be classified as automated, operational, approval-bound, or reference-pending, with a named owner for every non-automated item.
- NFR84: Release verification must cover edge-security behavior including safe denial, endpoint validation, credential handling, and untrusted-content boundaries.

### Additional Requirements

These come from the Architecture document and represent technical/infrastructure requirements that must be satisfied alongside FRs/NFRs.

#### Current Technical Authority Overlay (2026-09-17)

The following requirements are the current architecture-derived constraints for story design. They supersede older wording below wherever the two conflict.

- AR-CURRENT-01: The first implementation story must scaffold from the Hexalith.Tenants structure plus the Hexalith.EventStore Admin CLI/MCP/UI patterns; no generic starter, duplicated platform boilerplate, legacy `.sln`, or nested-submodule initialization is permitted.
- AR-CURRENT-02: The target OpenAPI 3.1 Contract Spine is `v2`; historical `v1` remains evidence only. Story 1.17 owns the PD10 correction and lockstep regeneration of server, generated .NET SDK, CLI, MCP, UI, previous-spine fingerprints, and C13 parity artifacts. CLI and MCP wrap the SDK, while REST remains the parallel public transport.
- AR-CURRENT-03: Product, mechanism, acceptance, and lifecycle/dependency authority remain separate: `prd.md` owns scope and requirements, `architecture.md` owns mechanisms, `epics.md` owns story acceptance, and the regenerated `planning-story-manifest.yaml` owns lifecycle state, execution rank, and prerequisite edges.
- AR-CURRENT-04: `execution_rank`, not epic or story numbering, governs order. Every unresolved prerequisite must have a strictly lower rank, accepted terminal prerequisites may remain rankless only with evidence, and manifest validation must reject cycles, equal/later-rank dependencies, and unranked nonterminal prerequisites.
- AR-CURRENT-05: The general execution hold remains active. Only the allow-listed relock lane may change authority artifacts and generate the v2 candidate until Section 9 conformance and the A8 freeze decision pass; relock work may not expose v2, publish a production release, close ordinary story lifecycle state, or generate runtime release evidence.
- AR-CURRENT-06: Stories 1.17, 4.22, 12.7, and 13.7 plus external prerequisite nodes `EXT-ES-EVENT-EVOLUTION` and `EXT-ES-RECOVERY` are mandatory architecture-to-Delivery admissions. The EventStore prerequisites must publish versioned, digest-bound event-evolution and production-recovery capabilities before their Folders dependents execute.
- AR-CURRENT-07: Hexalith.EventStore owns durable command admission, aggregate single-writer execution, event persistence, event-schema upcasting, idempotency authority, and the event-write confidentiality boundary. Production must replace NoOp/in-memory authority and the `/project` 501 path with durable repository, replay, projection, and bootable-host behavior.
- AR-CURRENT-08: Locks, fencing tokens, idempotency admission records and expired tombstones, in-flight checkpoints, reconciliation tasks, authoritative mutation state, and required evidence must survive restart and converge across supported replicas. Working copies are disposable caches and never authoritative.
- AR-CURRENT-09: Epic 12 owns durable source events, authoritative file content/state, restart replay, task completion, durable Git orchestration, and recoverable at-least-once egress. Epic 4 owns lifecycle and transition evidence; Epic 6 owns seven production diagnostic projections and deployed console/incident journeys; Epic 10 owns the search bridge and live FR58 round trip; Workstream 11 owns platform seam adoption and cross-repository verification, not product projections.
- AR-CURRENT-10: Authorization order is authentication → authority availability → fresh tenant authority → folder ACL and derived scope → EventStore validator → Dapr deny-by-default policy, and it must complete before any protected lookup, count, filter, provider call, file/content read, audit access, or search egress.
- AR-CURRENT-11: PD10 requires three pre-lookup envelopes: unauthenticated `401`, one byte-equivalent fresh-negative safe-denial `404`, and one non-disclosing retryable authority-unavailable `503`. Protected v2 responses remove caller-visible `403`, `not_found`, `cross_tenant_access_denied`, and `audit_access_denied`; raw provider/repository/ref/task locators never confer authority.
- AR-CURRENT-12: PD8 requires irreversible tenant-scoped HMAC correlation-token substitution before persistence for confidential values, alias-safe key rotation, fail-before-admission when recoverable cleartext would be required, and a distinct `withheld` disclosure state. No durable facility may contain confidential cleartext or a reversible form.
- AR-CURRENT-13: PD11 requires a total `(state, event, guard)` lifecycle matrix with explicit rejection of every unlisted guard branch. It preserves staged work across retryable commit failure and authorization loss, permits only the originating task to resume staged dirty work, returns clean dirty work to ready at the C7 stale boundary, and reserves operator discard/retry-success/mark-failed operations as post-MVP failures.
- AR-CURRENT-14: Recovery and cleanup use separate durable clocks. A recovery deadline may block restoration but never authorize deletion; destructive working-file cleanup starts only after terminal task closure with no active task, receives a fresh P7D window, is cancelled by legitimate resume, and remains subject to legal hold.
- AR-CURRENT-15: The serializing lock identity is managed tenant plus canonical provider/repository identity plus normalized target ref. Folder, workspace, and task IDs are metadata; aliases collide; lock state, lifecycle, operation state, disposition, freshness, and disclosure are independent dimensions.
- AR-CURRENT-16: Every mutation uses the EventStore-owned durable admission contract; every read rejects an idempotency key before source execution. Equivalent replay, conflicting live intent, and expired-key precedence are distinct, and minimal consumed-key tombstone evidence outlives replay-result retention without preserving protected intent.
- AR-CURRENT-17: Unknown external effects enter `unknown_provider_outcome` and allow no more than five read-only evidence checks within 15 minutes; only exhausted or conflicting evidence enters `reconciliation_required`. Neither state permits blind retry, takeover, or cleanup.
- AR-CURRENT-18: Memories is a derived, security-untrusted shared index, never Folders authority. Workers publish metadata-only index changes; Server reads through Dapr service invocation only after authorization; every candidate is hydrated and trimmed against current durable Folders state. Body-content indexing and recall remain outside MVP.
- AR-CURRENT-19: The operations console is a read-only, metadata-only Blazor Web App using Interactive Server through `FrontComposerShell` and Fluent UI Blazor. Incident evidence requires incident-admin plus fresh tenant/folder authorization before observation, and UI state/disclosure behavior must use the canonical contract rather than locally invented labels.
- AR-CURRENT-20: The supported MVP production profile is single-region Kubernetes with Dapr sidecars, two-replica service floors, external highly available PostgreSQL v2 transactional actor state, a separate durable Redis Streams-compatible broker, deny-by-default mTLS policies, real dependency readiness, and cross-region backup/restore evidence meeting the recorded RPO/RTO.
- AR-CURRENT-21: Build versions are owned by `Directory.Packages.props`, the shared Hexalith.Builds catalog, and the AppHost SDK declaration. Debug/default builds use sibling project references and Release uses NuGet packages; both modes must remain buildable, while approval-bound provider/native pins require explicit compatibility evidence rather than routine sweeping.
- AR-CURRENT-22: Every positive production capability must prove deployed composition, durable population/replay where applicable, tenant isolation, positive and denial/conflict/failure/timeout-or-unknown/boundary behavior, and honest degraded/unavailable behavior. No completion claim may rely only on NoOp, in-memory, seed, unavailable, safe-empty, or fake evidence.
- AR-CURRENT-23: Architecture is not implementation-ready. C3, C6, C9, and the OQ3 authorization matrix are superseded pending exact-digest reapproval; NFR74–NFR84 have target mechanisms but no implementation evidence; Dapr policy conformance is not merge-blocking; provider rate-limit chaos coverage is absent; and the execution manifest still requires regeneration.

#### Solution Scaffolding (Phase 0 — sibling-module starter pattern)

- AR-SCAFFOLD-01: No third-party `dotnet new` template fits; scaffold by mirroring the Hexalith.Tenants structure and Hexalith.EventStore Admin CLI/MCP/UI conventions. Use the `.slnx` solution and the architecture's recommended layout, but treat `Hexalith.Folders.slnx` as the authoritative project inventory rather than hard-coding project counts or package versions in planning artifacts.
- AR-SCAFFOLD-02: Initialize root configuration files (Directory.Build.props, Directory.Packages.props, global.json pinned to .NET 10 SDK, nuget.config, .editorconfig, .gitmodules, Hexalith.Folders.slnx).
- AR-SCAFFOLD-03: Submodule policy: root-level only; never `git submodule update --init --recursive` (per CLAUDE.md). Reference Hexalith.AI.Tools, Hexalith.EventStore, Hexalith.FrontComposer, Hexalith.Tenants as root submodules.
- AR-SCAFFOLD-04: Create placeholder normative fixture files: `tests/fixtures/audit-leakage-corpus.json`, `tests/fixtures/parity-contract.schema.json`, `tests/fixtures/previous-spine.yaml`, `tests/fixtures/idempotency-encoding-corpus.json`. Create `tests/load/Hexalith.Folders.LoadTests.csproj` and `tests/tools/parity-oracle-generator/` placeholder. Create `docs/exit-criteria/_template.md` and `docs/adrs/0000-template.md`.

#### Pre-Spine Workshop (Phase 0.5 — exit criteria deliverables)

- AR-SPINE-01: Resolve C3 retention durations per data class (audit metadata, workspace status, provider correlation IDs, read-model views, temporary working files, cleanup records). Output: `docs/exit-criteria/c3-retention.md`. Phase-1-blocking.
- AR-SPINE-02: Resolve C4 bounded MVP input limits (max files / max bytes / max result count / max query duration per context query). Output: `docs/exit-criteria/c4-input-limits.md`. Phase-1-blocking; values land in OpenAPI `maxItems`/`maxLength`/`maxBytes`/`maxResultCount`.
- AR-SPINE-03: Enumerate the C6 Workspace State Transition Matrix (11 states × ~30 transitions × default-rejection rule × operator-disposition labels per F-4). Already enumerated in architecture §"Workspace State Transition Matrix"; must translate 1:1 into `Hexalith.Folders/Aggregates/Folder/FolderStateTransitions.cs`.
- AR-SPINE-04: Pin S-2 OIDC validation parameters per environment (issuer, audience, ClockSkew=30s, RequireSignedTokens, JWKS AutomaticRefreshInterval=10m / RefreshInterval=1m).
- AR-SPINE-05: Declare per-mutating-command `x-hexalith-idempotency-equivalence` field list (lexicographic order) and per-operation `x-hexalith-parity-dimensions` (with mutating ops MUST declare `idempotency_key_rule`; query ops MUST declare `read_consistency_class`).
- AR-SPINE-06: Finalize the §"Adapter Parity Contract" (idempotency-key sourcing, correlation-id default, credential sourcing, pre-SDK error mapping, CLI exit-code table, MCP failure-kind set) per adapter (SDK / CLI / MCP).
- AR-SPINE-07: Author `tests/fixtures/parity-contract.schema.json` (defines parity-oracle row shape).
- AR-SPINE-08: Author `tests/fixtures/idempotency-encoding-corpus.json` (NFC/NFD/NFKC/NFKD/zero-width-joiner/ULID-case variants).
- AR-SPINE-09: Initialize `tests/fixtures/previous-spine.yaml` (seed copy of v1 spine for symmetric drift detection).

#### Contract Spine (Phase 1 — C0)

- AR-SPINE-10: Author OpenAPI 3.1 Contract Spine at `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml` with extension vocabulary: `x-hexalith-idempotency-key`, `x-hexalith-idempotency-equivalence`, `x-hexalith-idempotency-ttl-tier`, `x-hexalith-correlation`, `x-hexalith-lifecycle-states`, `x-hexalith-parity-dimensions`, `x-hexalith-audit-metadata-keys`, `x-hexalith-sensitive-metadata-tier`.
- AR-SPINE-11: Wire NSwag SDK generation pipeline in `Hexalith.Folders.Client.csproj` emitting `ComputeIdempotencyHash()` per command DTO using `x-hexalith-idempotency-equivalence` field list.
- AR-SPINE-12: Generate parity oracle `tests/fixtures/parity-contract.yaml` from Contract Spine with both transport-parity columns (`auth_outcome_class`, `error_code_set`, `idempotency_key_rule`, `audit_metadata_keys`, `correlation_field_path`, `terminal_states`) and behavioral-parity columns (`pre_sdk_error_class`, `idempotency_key_sourcing`, `correlation_id_sourcing`, `cli_exit_code`, `mcp_failure_kind`).
- AR-SPINE-13: Wire all Phase-1 CI gates: BLOCKING server-vs-spine validation (per A-3), symmetric drift gate against `previous-spine.yaml`, per-class completeness assertion, `parity-contract.schema.json` validation, NSwag golden-file gate (`git diff --exit-code` on `Hexalith.Folders.Client/Generated/`).

#### Domain & Hosting

- AR-DOMAIN-01: Implement `OrganizationAggregate` + `OrganizationState` + `OrganizationStateApply` for FR15–FR23 (provider readiness, repository binding, ACL baseline). Aggregate identity `{managedTenantId}:organizations:{organizationId}`; never `system` tenant.
- AR-DOMAIN-02: Implement `FolderAggregate` + `FolderState` + `FolderStateApply` + `FolderStateTransitions.cs` (C6 matrix) for FR11–FR14, FR24–FR42. Aggregate identity `{managedTenantId}:folders:{folderId}`; opaque ULID; folder hierarchy projected, not identity.
- AR-DOMAIN-03: Aggregate handlers must be pure functions of (Command, State?, CommandEnvelope) returning `DomainResult.Success(events) | DomainResult.Rejection | DomainResult.NoOp`. FORBIDDEN inside handlers: Dapr calls, HTTP calls, file I/O, Git, secret access, DB queries, time-of-day reads (use envelope `Timestamp`), random (use causation ID).
- AR-DOMAIN-04: Wrap all domain commands and events in `CommandEnvelope` / `EventEnvelope` records; required envelope metadata: `tenantId`, `domain`, `aggregateId`, `messageId`, `correlationId`, `causationId`, `timestamp`, `userId`, `eventTypeName`.
- AR-DOMAIN-05: Stand up `Hexalith.Folders.Server` domain-service host with `AddEventStore()` / `UseEventStore()`, `MapPost("/process")`, `MapPost("/project")` endpoints; ASP.NET Core Minimal APIs for REST canonical transport; OpenAPI emitted by Microsoft.AspNetCore.OpenApi from controllers/handlers and validated against C0 in CI as BLOCKING gate.
- AR-DOMAIN-06: Stand up `Hexalith.Folders.Client` SDK with NSwag-generated typed methods and hand-written `UploadFileAsync(stream)` convenience wrapper that picks `PutFileInlineAsync` or `PutFileStreamAsync` based on stream length (D-9 bimodal).
- AR-DOMAIN-07: Snapshot strategy: conservative defaults from `SnapshotManager` (every 50 events) for `folders` domain (D-6).

#### Authorization & Tenant Integration

- AR-AUTHZ-01: Implement layered authorization: JWT validation → Hexalith.EventStore claim transform (`eventstore:tenant`, `eventstore:permission`) → local fail-closed-on-stale tenant-access projection → folder ACL → EventStore validators → production Dapr deny-by-default policies + mTLS.
- AR-AUTHZ-02: Wire `Hexalith.Folders.Client.Subscription.MapTenantEventSubscription` consuming `system.tenants.events` Dapr pub/sub; build local `FolderTenantAccessProjection` (Dapr state) for fail-closed authorization.
- AR-AUTHZ-03: Implement Tenants-availability degraded mode: read paths continue under bounded staleness; mutations require fresh authorization (synchronous Tenants query or rejection). Health check `TenantsAvailabilityCheck`.
- AR-AUTHZ-04: Implement the approved C7 four-value profile: 30-second lock renewal, 15-second authorization revalidation, 60-second revocation-effect SLO, and 60-second expired-to-stale threshold. Tenant overrides may only tighten these values.
- AR-AUTHZ-05: Tenant context provenance middleware: authoritative tenant comes from request authentication context + EventStore envelope; tenant-in-payload is INPUT requiring validation, never authority. Tested as parity invariant on REST/CLI/MCP/SDK.

#### Provider Adapters

- AR-PROVIDER-01: Implement `IGitProvider` capability-discoverable port; capability-discovery model accommodates N providers (not hardcoded for 2). Provider port surfaces credential references and capability metadata; provider-specific permission scoping lives inside the adapter.
- AR-PROVIDER-02: Implement GitHub adapter (`Hexalith.Folders.Providers.GitHub`) using Octokit 14.0.0 with GitHub Apps fine-grained permissions; not surfaced beyond the provider port.
- AR-PROVIDER-03: Implement Forgejo adapter (`Hexalith.Folders.Providers.Forgejo`) as a typed HttpClient wrapper, fed by per-version `swagger.v1.json` snapshots in `tests/contracts/forgejo/<version>/`, with Forgejo scoped tokens.
- AR-PROVIDER-04: Maintain `tests/contracts/forgejo/supported-versions.json` test matrix (latest stable + latest LTS + n-1 minor + any pinned customer instance). `tests/tools/run-nightly-drift-gates.ps1` drives `tests/tools/forgejo-drift/` and classifies additive drift as warning and breaking drift as failure.
- AR-PROVIDER-05: A pre-dispatch failure has a known outcome. After possible dispatch, require provider evidence of no effect to classify a refusal as known. A lost reply, timeout, cancellation or unreadable response with uncertain effect enters `unknown_provider_outcome`. Preserve the operation identity and fence, suppress further writes, and run up to five read-only checks within 15 minutes. Exhausted or conflicting evidence moves the workspace to `reconciliation_required` for human review.
- AR-PROVIDER-06: Provider contract suite runs in two execution modes: hermetic-PR-gate (pinned fixtures, fast) AND live-nightly-drift (against real GitHub/Forgejo); fixture-to-failure-mode coverage matrix asserted in CI.

#### Workers / Reconciliation / Rate Limiting

- AR-WORKER-01: Implement process-manager workers in `Hexalith.Folders.Workers` reacting to events: `WorkspacePreparationWorkflow` (reacts to `FolderGitRepositoryBound`), `RepositoryProvisioningWorkflow` (reacts to `FolderGitRepositoryRequested`), `CommitWorkflow`, reconcilers for `unknown_provider_outcome`. Idempotent by causation/correlation ID.
- AR-WORKER-02: Implement working-copy storage at per-AppHost ephemeral filesystem under configurable root (`/var/lib/hexalith-folders/work/{tenantId}/{folderId}/{taskId}`); checkouts disposable, never authoritative; existence recorded as workspace-readiness state in EventStore.
- AR-WORKER-03: Implement provider rate-limit handling (I-8): per-provider token bucket scoped per-tenant for user-driven calls; per-provider global bucket for background reconciliation; backoff with jitter; reconciliation queue feeds C12 drift detection on sustained 429s. Chaos test in CI injects synthetic 429 storms.
- AR-WORKER-04: Implement Tenants event handlers in `Hexalith.Folders.Workers.Tenants.TenantEventHandlers`: `TenantDisabledHandler`, `UserRemovedFromTenantHandler`, `UserRoleChangedHandler`, `TenantConfigurationSetHandler` (processes `folders.*` keys only).

#### Idempotency & Caching

- AR-IDEMP-01: Required `Idempotency-Key` header on every mutating command (workspace prepare, lock, file mutation, commit, cleanup). Server canonicalizes via `x-hexalith-idempotency-equivalence` field list (lexicographic order) using NSwag-generated `ComputeIdempotencyHash()`. Replay = same key + equivalent payload → same result; same key + different payload → `409 Idempotency-Conflict`.
- AR-IDEMP-02: Two-tier idempotency record TTL (D-7): `mutation = 24h`; `commit = retention-period(C3)`. Backed by Dapr state.
- AR-IDEMP-03: Cache-key tenant prefix invariant (C10): every cache key (in-process MemoryCache, Dapr state, Redis distributed cache) MUST start with `{tenantId}:` prefix. CI lint check (Roslyn analyzer or grep-based) enforces as hard build-time gate. Helper `TenantPrefixedCacheKey.cs`.

#### Audit, Redaction, Observability

- AR-AUDIT-01: Implement `AuditProjection` (D-10) under `Hexalith.Folders.Server` projection endpoints, derived from event streams; rebuildable from events; retention per C3.
- AR-AUDIT-02: Sentinel redaction pipeline: every component that emits a log/trace/metric label/event/audit record/console payload/provider diagnostic/error response MUST run sentinel tests over `tests/fixtures/audit-leakage-corpus.json`. CI gate fails on any sentinel match.
- AR-AUDIT-03: Sensitive metadata classifier (S-6, C9): default tier paths + repo names + branch names + commit messages classified as `tenant-sensitive`; per-tenant override allows `confidential` (hashed at write time). Implementation in `Redaction/SensitiveMetadataClassifier.cs`.
- AR-AUDIT-04: Correlation propagation invariant: `X-Correlation-Id` and `X-Hexalith-Task-Id` headers carry across REST/SDK/CLI/MCP; CommandEnvelope correlation/causation IDs propagate through EventStore → projection → audit. Parity oracle (C13) asserts the chain end-to-end.
- AR-AUDIT-05: OpenTelemetry SDK exporting OTLP: traces (correlation/causation/task IDs as span attributes), metrics, logs (structured, redacted). Local: Aspire OTLP collector. Production: pluggable exporters (Jaeger / Tempo / Application Insights / Datadog).
- AR-AUDIT-06: Logging: structured logs only (Microsoft.Extensions.Logging structured templates); required fields `tenantId`, `correlationId`, `causationId`, `taskId`, `aggregateId`, `eventTypeName`. FORBIDDEN as log values: file contents, secrets, provider tokens, raw credential references, anything matching audit-leakage-corpus.json.
- AR-AUDIT-07: Health-check endpoints `/health/live`, `/health/ready` per Folders service; monitored snapshots: dead-letter topic depth, projection lag (status-freshness target C2), Dapr sidecar health, Tenants-availability degraded-mode active flag.

#### Adapter Surfaces (CLI, MCP, SDK)

- AR-CLI-01: Build `Hexalith.Folders.Cli` on System.CommandLine 2.x, wrapping `Hexalith.Folders.Client` SDK; commands mirror REST capability groups (`provider`, `folder`, `workspace`, `file`, `commit`, `context`, `audit`).
- AR-CLI-02: CLI adapter behavior per §"Adapter Parity Contract": `--idempotency-key <key>` flag (required for mutating) or `--allow-auto-key` opt-in; `--correlation-id <id>` override; `--task-id <id>` (required for task-scoped); credential precedence `HEXALITH_TOKEN` env → `~/.hexalith/credentials.json` → `--token` flag; canonical exit-code table (0/64/65/66/67/68/69/70/71/72/73/74/75/1).
- AR-MCP-01: Build `Hexalith.Folders.Mcp` on ModelContextProtocol 1.3.0 SDK, wrapping `Hexalith.Folders.Client`; one tool per canonical command/query (PrepareWorkspaceTool, LockWorkspaceTool, WriteFileTool, CommitWorkspaceTool, ReadFileTool, SearchFolderTool, GetWorkspaceStatusTool); resources for FolderTreeResource, AuditTrailResource.
- AR-MCP-02: MCP failure-kind mapping per §"Adapter Parity Contract": every failure result includes `kind ∈ {usage_error, credential_missing, tenant_access_denied, workspace_locked, idempotency_conflict, validation_error, provider_failure_known, provider_outcome_unknown, reconciliation_required, not_found, state_transition_invalid, redacted, internal_error}` plus `correlationId`, `code`, `retryable`, `clientAction`.
- AR-PARITY-01: All four surface test projects (`*.Sdk.Tests`, `*.Rest.Tests`, `*.Cli.Tests`, `*.Mcp.Tests`) consume the parity oracle as xUnit theory data (transport-parity columns in SDK+REST tests; behavioral-parity columns in CLI+MCP tests). CI fails on missing rows or schema-validation failures.

#### Read-Only Operations Console (Frontend)

- AR-UI-01: Build `Hexalith.Folders.UI` as a Blazor Web App using Interactive Server through `FrontComposerShell`, consuming `Hexalith.Folders.Client`; it reads only from projection endpoints and never accesses EventStore aggregates directly.
- AR-UI-02: Use Microsoft Fluent UI Blazor (`Microsoft.FluentUI.AspNetCore.Components`) component library (F-3) to satisfy WCAG 2.2 AA targets.
- AR-UI-03: Operator-disposition labels are the primary visual (F-4): `auto-recovering` / `awaiting-human` / `terminal-until-intervention` / `degraded-but-serving`. Technical state names appear as secondary metadata. `DispositionLabelMapper.cs` sourced from C6 matrix.
- AR-UI-04: Redacted fields render with a visible lock-icon affordance (F-5) — "your tenant policy hides this; contact your administrator". Never silent truncation.
- AR-UI-05: Incident-mode last-resort read path at `/_admin/incident-stream` (F-6) — ACL-checked event-stream view available when projections are degraded; surfaces latest events for operators with `eventstore:permission=admin`. Three UX guardrails: (1) persistent red banner ("DEGRADED MODE — last projection checkpoint: HH:MM:SS UTC"); (2) operator-disposition labels rendered alongside raw event types; (3) one-click "copy correlationId + timestamp window" affordance.
- AR-UI-06: Operations console performance budget (F-7): p95 page-load < 1.5s primary diagnostic flows; p99 < 3s; degraded-mode flows up to 5s p95. Perceived-wait UX: visible skeleton state at 400ms; "still loading… [cancel]" affordance at 2s.
- AR-UI-07: No mutation paths, credential reveal, file-content browsing, file-editing UI, raw diff display, hidden repair actions, or unrestricted filesystem browsing in the MVP read-only console.

#### Infrastructure & Deployment

- AR-INFRA-01: `Hexalith.Folders.AppHost` composes the platform through shared Aspire helpers: the Folders-owned EventStore host (`AppId=eventstore`), Tenants (`AppId=tenants`), Memories search-index server (`AppId=memories`), Folders.Server (`AppId=folders`), Folders.Workers (`AppId=folders-workers`), Folders.UI (`AppId=folders-ui`), and Keycloak. Aspire and integration versions are owned by the build; the AppHost SDK and `Aspire.Hosting` compatibility pair must be validated together.
- AR-INFRA-02: Dapr components: shared `statestore` (Redis 7.x via Aspire), `pubsub` (Redis Streams), `resiliency` policies, `accesscontrol.yaml` (local: defaultAction allow), plus Memories components `memories-secretstore` + `memories-llm` (Epic 9). Production: deny-by-default + mTLS, app IDs restricted (`folders` may invoke `eventstore` and `tenants`; `folders`/`folders-workers` may invoke `memories`; not `system` admin; pubsub topics declared).
- AR-INFRA-03: Dapr policy conformance must become a merge-blocking CI job that runs `daprd` in a kind cluster with production policy YAML and property-based negative tests for unauthorized `(sourceAppId, targetAppId, operation)` triples. The current static-fixture workflow is schedule/manual-only and is not completion evidence for this target.
- AR-INFRA-04: Containerized production hosting uses one image per deployable service (`hexalith-folders-eventstore`, `hexalith-folders-server`, `hexalith-folders-workers`, `hexalith-folders-ui`) with Dapr sidecars in the supported single-region Kubernetes profile.
- AR-INFRA-05: GitHub Actions CI/CD pipeline gates: build, format, lint (including C10 cache-key tenant-prefix lint), unit tests, contract tests (hermetic), parity tests (C13), redaction sentinel tests (C6), nightly live-drift provider tests (C12), `dapr-policy-conformance` negative-test job, Forgejo schema-diff job, exit-criteria-presence gate, pattern-examples compile gate.
- AR-INFRA-06: Production OIDC: `Microsoft.AspNetCore.Authentication.JwtBearer` with frozen validation parameters (S-2). Compatible providers: Keycloak, Microsoft Entra ID, Auth0, or any OIDC-compliant provider.
- AR-INFRA-07: NuGet packages published on tagged release: `Hexalith.Folders.Contracts`, `Hexalith.Folders.Client`, `Hexalith.Folders.Aspire`, `Hexalith.Folders.Testing`.

#### Naming, Format, and Communication Patterns

- AR-PATTERN-01: Follow C# / domain naming tables (PascalCase types/methods/properties, camelCase locals/parameters; `{Concept}Aggregate`, `{Concept}State`, `{Verb}{Concept}` commands, `{Concept}{Verbed}` events, `{Concept}Projection`).
- AR-PATTERN-02: JSON wire format: camelCase, ISO-8601-Z dates, string enums, NFC-normalized Unicode forward-slash workspace-root-relative paths, content referenced by `contentHash`+`byteLength`+`mediaType` (never inline in event payloads).
- AR-PATTERN-03: HTTP header set: `Authorization: Bearer <jwt>`, `Idempotency-Key`, `X-Correlation-Id`, `X-Hexalith-Task-Id`, `X-Hexalith-Retry-As: stream`, `X-Hexalith-Freshness`. Request-side retry transport metadata remains distinct from the D-9 response header `X-Hexalith-Retry-Transport`. Errors use `application/problem+json` (RFC 9457).
- AR-PATTERN-04: REST endpoint naming: lowercase hyphen-delimited path segments; capability-group prefixes (provider-readiness, folders, workspaces, files, commits, audit, ops-console, context queries); URL-versioned `/api/v1/...`.
- AR-PATTERN-05: Pub/sub topics `{tenantId}.{domain}.events`; tenant subscription `system.tenants.events`; dead-letter `deadletter.{domain}.events`. Internal calls go through canonical command/query API (`POST /api/v1/commands`, `POST /api/v1/queries`), never direct aggregate HTTP.

#### Testing

- AR-TEST-01: Aggregate tests: Given prior events / state → When command → Then expected `DomainResult`. Use `Hexalith.EventStore.Testing` assertions.
- AR-TEST-02: Replay tests for every event family; tombstone tests for terminated aggregates (`ITerminatable` compliance); identity tests for tenant/domain/aggregate IDs.
- AR-TEST-03: Projection tests: ordered event lists build deterministic read models; duplicate delivery is idempotent. Read-model determinism gate (rebuild from empty produces equivalent state from same ordered event stream, excluding fields derived from external clocks).
- AR-TEST-04: Conformance tests for `Hexalith.Folders.Testing` fakes (delegate to production aggregate logic; mirrors `TenantConformanceTests`).
- AR-TEST-05: Parity tests (C13) generated from C0 Contract Spine; SDK/REST/CLI/MCP tests consume `parity-contract.yaml` as xUnit theory data.
- AR-TEST-06: Sentinel tests iterate `audit-leakage-corpus.json` on every output pipeline (logs, traces, metrics labels, events, audit records, console payloads, provider diagnostics, error responses).
- AR-TEST-07: Path security tests (traversal, absolute paths, mixed separators, encoded traversal, reserved names, Unicode normalization, symlinks, case sensitivity).
- AR-TEST-08: Idempotency encoding-equivalence tests iterate `idempotency-encoding-corpus.json` (NFC/NFD/NFKC/NFKD/zero-width-joiner/ULID-case variants).
- AR-TEST-09: Cross-tenant isolation negative tests covering API responses, errors, events, logs, metrics labels, projections, cache keys, lock keys, temporary paths, provider credentials, repository bindings, background jobs, provider callbacks, audit records, context-query results.
- AR-TEST-10: Capacity test harness in `tests/load/` (NBomber); scenarios cover workspace prepare → lock → mutate → commit at concurrency profiles per C1.
- AR-TEST-11: End-to-end parity scenario in `tests/Hexalith.Folders.IntegrationTests/EndToEnd/` runs the canonical task lifecycle through REST + CLI + MCP + SDK.

#### Documentation Deliverables

- AR-DOC-01: OpenAPI v1 reference (rendered to `docs/api/`) with schemas, auth requirements, idempotency keys, pagination/filtering conventions, correlation IDs, examples.
- AR-DOC-02: Getting started guide; authentication/tenant/folder-ACL guide; workspace lifecycle and lock state diagram; file-operation to commit flow diagram; tenant/auth/ACL decision flow diagram.
- AR-DOC-03: CLI reference; MCP tool/resource reference; SDK reference and quickstart; provider integration and provider contract testing guide; operations console and metadata-only audit guide.
- AR-DOC-04: Error catalog with REST status, CLI exit behavior, SDK error/result behavior, retryability, client action, audit/logging expectations.
- AR-DOC-05: Tenant-deletion runbook at `docs/runbooks/tenant-deletion.md` (authored Phase 4); ADR template at `docs/adrs/0000-template.md` (authored Phase 0); contract-terms reference at `docs/contract-terms.md`.

#### Approved Readiness-Correction Requirements

- AR-PROPOSAL-01: Apply the approved backlog corrections from `sprint-change-proposal-2026-05-10.md`, `sprint-change-proposal-2026-05-10-readiness-story-split.md`, and `sprint-change-proposal-2026-05-10-readiness-correction.md` before sprint planning or implementation.
- AR-PROPOSAL-02: Reframe Epic 1 as consumer-facing contract value: a scaffolded module plus canonical OpenAPI v1 Contract Spine that prevents drift across REST, SDK, CLI, and MCP before downstream feature work depends on it.
- AR-PROPOSAL-03: Reframe Epic 7 as an MVP release-readiness gate for NFR validation and release evidence rather than a normal feature epic.
- AR-PROPOSAL-04: Remove forward-story acceptance dependencies from Stories 4.3, 4.11, 6.3, 6.4, and 4.4 so each story is independently completable in sequence.
- AR-PROPOSAL-05: Split combined or oversized stories into independently reviewable units: Contract Spine authoring, CI gate families, repository creation vs existing-repository binding, file mutation policy/write/delete flows, lifecycle validation risk families, cross-surface parity concerns, CI/CD vs release publishing, and documentation vs ADR/runbook deliverables.
- AR-PROPOSAL-06: Preserve 58/58 FR coverage while renumbering affected stories and updating intra-document story references after the approved splits, including FR58 for the authorized Memories search-index facade.
- AR-PROPOSAL-07: Add an NFR traceability bridge: every PRD NFR bullet must map to an epic/story acceptance criterion, architecture exit criterion artifact, automated test gate, or documented release-validation evidence; release fails if any PRD NFR bullet remains unmapped.
- AR-PROPOSAL-08: Synchronize `_bmad-output/implementation-artifacts/sprint-status.yaml` after `epics.md` is revised, then rerun implementation readiness before sprint planning proceeds.

### UX Design Requirements

- UX-DR1: Build the MVP UI as a web/desktop-first Blazor Web App using Interactive Server rendering through `FrontComposerShell` and Microsoft Fluent UI Blazor; do not introduce a separate component library or custom design system.
- UX-DR2: Make workspace discovery the primary entry point with state-first filters for tenant, folder, workspace ID, repository binding, task ID, correlation ID, provider, lifecycle state, failure category, and time window. “Global” search is global only inside the caller's already-authorized tenant/folder scope; authorization and safe scope establishment precede candidate lookup, counting, suggestions, filtering, and empty-state classification.
- UX-DR3: Use a resource-detail console structure where search results lead to a workspace detail page anchored by tenant scope, resource identity, authorization posture, and current trust state.
- UX-DR4: Keep tenant, folder, repository binding, workspace, provider, task, and authorization context visible before detailed evidence in workspace, folder, provider, access, and audit views.
- UX-DR5: Implement a Workspace Trust Summary component on every workspace detail page showing tenant, folder, workspace ID, repository binding, provider, task ID, correlation ID, current state, authorization posture, lock state, dirty state, commit reference, latest reason category, and freshness timestamp.
- UX-DR6: Implement a Tenant Scope Banner component showing safe tenant identifier, effective access state, principal or delegated actor summary, policy scope, and last authorization check.
- UX-DR7: Implement a Metadata-Only Folder Tree or table that shows permitted path metadata, type, policy-safe size metadata or size class, last known operation, changed-path status, accessibility state, and redaction marker without exposing file contents or raw diffs.
- UX-DR8: Implement a Diagnostic Timeline component for diagnosis and audit views showing timestamp, event category, actor/task/correlation metadata, result, state transition, reason category, retry or escalation posture, and safe detail text.
- UX-DR9: Implement a Trust Matrix component comparing tenant boundary, provider readiness, workspace lifecycle, lock state, folder metadata visibility, and audit traceability with state label, icon, reason summary, last updated time, and link to supporting evidence.
- UX-DR10: Implement a Redaction And Inaccessibility State component that distinguishes redacted, withheld, inaccessible, denied, unknown, missing, unavailable, stale, and failed data.
- UX-DR11: Preserve the MVP read-only boundary in every UI flow: no mutation controls, repair actions, file editing, raw diff display, credential reveal, unrestricted file browsing, or unauthorized resource confirmation.
- UX-DR12: Present folder metadata only as orientation and evidence; never make the console feel like a file manager or content browser.
- UX-DR13: Present six independent dimensions consistently across search results, trust summaries, tables, timelines, detail panels, empty states, denied states, and redaction states: workspace lifecycle, lock state, operator disposition, folder lifecycle, projection freshness/availability, and visibility/redaction. Workspace lifecycle uses exactly `requested`, `preparing`, `ready`, `locked`, `changes_staged`, `dirty`, `committed`, `failed`, `inaccessible`, `unknown_provider_outcome`, and `reconciliation_required`; lock state uses exactly `unlocked`, `locked`, `expired`, `stale`, and `revoked`; disposition uses exactly `available`, `auto-recovering`, `degraded-but-serving`, `awaiting-human`, and `terminal-until-intervention`.
- UX-DR14: Every status indicator must include readable text, icon or shape cue, semantic color, accessible label, and optional tooltip or detail link when meaning is not obvious; color must never be the only signal.
- UX-DR15: Visually and semantically distinguish every lifecycle, lock, disposition, freshness, visibility/redaction, and folder-lifecycle value. Show `unknown_provider_outcome` as automatic reconciliation in progress with safe reason, last check, remaining check/time budget, and next check; reserve `awaiting-human` for `reconciliation_required` and expose no retry or takeover control.
- UX-DR16: Use restrained Fluent UI-based visual foundations: neutral surfaces, high-contrast text, semantic status colors, compact typography, and an 8px spacing base suitable for dense operational work.
- UX-DR17: Use cards only for distinct repeated items, summary blocks, and focused panels; avoid nested cards and decorative section cards.
- UX-DR18: Structure workspace detail pages with predictable sections for overview, folder metadata, diagnosis, audit trail, provider readiness, lock/task history, access evidence, durability evidence, and indexing status.
- UX-DR19: Make current diagnosis and historical audit evidence connected from the workspace page rather than forcing users into disconnected pages for related evidence.
- UX-DR20: Provide safe empty states that distinguish no matches, insufficient filter scope, unavailable read model, and denied access without leaking unauthorized resource existence.
- UX-DR21: Provide denied states with safe reason category, allowed correlation ID evidence, and escalation posture without confirming unauthorized resource existence beyond policy.
- UX-DR22: Provide redacted states that are visibly different from withheld, missing, unknown, unavailable, failed, and denied data; redaction must not be silently hidden or represented as truncation.
- UX-DR23: Limit forms to search, filtering, sorting, and view preferences; forms must not submit domain mutations.
- UX-DR24: Use dialogs only for read-only detail expansion, safe identifier copy confirmation, filter configuration, and explanatory evidence; dialogs must trap focus, restore focus on close, and have accessible titles.
- UX-DR25: Preserve layout stability during loading states and label what is loading: search results, workspace summary, folder metadata, provider readiness, audit timeline, or access evidence.
- UX-DR26: Show stale or delayed data with freshness timestamps and read-model status; do not present stale evidence as current without labeling it.
- UX-DR27: Display safe identifiers such as task ID, operation ID, correlation ID, commit reference, credential reference identifier, and confidential-override correlation reference in monospace with safe copy affordances only.
- UX-DR28: Support desktop-first layouts with persistent navigation, global search, trust summaries, multi-column evidence panels, metadata tables, and side-by-side diagnosis or audit sections.
- UX-DR29: Provide tablet and mobile fallback layouts that stack evidence panels, collapse persistent navigation, preserve search and filters, prioritize tenant/workspace/state/risk signal, and do not break core lookup or high-level trust review.
- UX-DR30: Target WCAG 2.2 AA with keyboard access for search, filters, result selection, tabs, tables, tree expansion, detail panels, and dialogs; visible focus; semantic headings and landmarks; accessible names; sufficient contrast; zoom resilience; and screen-reader meaningful redaction/denial/status labels.
- UX-DR31: Test the UI at desktop, tablet, and mobile fallback widths, at 125%, 150%, and 200% browser zoom, and with dense identifiers and long paths in tables, timelines, metadata trees, and trust summaries.
- UX-DR32: Validate accessibility with automated checks, keyboard-only walkthroughs for the three critical journeys, screen reader review, forced-colors/high-contrast checks where supported, color-blindness review, and focus management checks.
- UX-DR33: Present a tenant-confidential override as a stored correlation reference only. The console must never display, reconstruct, or promise recovery of the cleartext value, and must not imply that any actor, including a tenant administrator, can reveal it.
- UX-DR34: Distinguish five field-disclosure outcomes with distinct text, accessible label, and non-color cue: visible, redacted, withheld, unknown, and missing. Architecture S-6 calls the fifth outcome `absent`; it is the same outcome as the shipped `Missing` member, and `Missing` is the normative render token here so no surface invents a sixth term. Withheld must be distinguishable from redacted because redaction is a policy decision that an authorized actor could reverse, whereas a withheld value has no durable cleartext to reveal. Availability of the read model is a separate axis and must not be collapsed into any disclosure outcome.
- UX-DR35: Present `unknown_provider_outcome` as automatically recovering for as long as bounded provider confirmation is still running, showing that confirmation is in progress and what its bound is. Use the canonical disposition `auto-recovering`; `auto-reconciling` is not a member of the disposition vocabulary and must not be rendered. Escalate the presentation to `reconciliation_required`, and to the `awaiting-human` disposition, only once those checks have ended without establishing the outcome.
- UX-DR36: Present protected-operation denial and authority unavailability as two distinct non-disclosing outcomes, matching the two envelopes in architecture S-7. A denial is terminal for the caller and must not invite a retry; an authority outage is transient and must invite one. Neither may reveal protected-resource existence, tenant relationship, or authorization reasoning, and both must expose an operator-safe correlation reference.
- UX-DR37: Provide a durability evidence section on workspace detail that distinguishes provider-confirmed durable state from locally staged or unconfirmed state, so an operator never reads staged work as persisted.
- UX-DR38: Provide an indexing status section on workspace detail that fails safe: when the read model is unavailable it must state that indexing status is unavailable rather than implying an empty or complete index, and it must never surface indexed body content, raw paths, snippets, or source URIs.
- UX-DR39: Provide a hardening evidence section on the provider view carrying the release-hardening signals owned by Epic 13, presented as metadata-only evidence with no configuration, repair, or credential-reveal affordance.

### FR Coverage Map

- FR1–FR3: Epic 1 — canonical vocabulary, lifecycle, and operation classification.
- FR4: Epics 2 and 3 — folder governance plus provider configuration.
- FR5–FR6: Epic 2 — grants, revocation, and effective permissions.
- FR7: Epic 3 — tenant provider-readiness inspection.
- FR8–FR10: Epic 2 — scoped authorization, safe denial, and audit evidence.
- FR11: Epics 2 and 12 — logical creation with durable identity.
- FR12: Epics 2 and 6 — lifecycle/binding inspection and presentation.
- FR13–FR14: Epic 2, with retention evidence in Workstream 7.
- FR15–FR23: Epic 3, with durable provider execution from Epic 12 where required.
- FR24: Epics 4 and 12 — validated preparation on durable state.
- FR25–FR28: Epic 4 — canonical lock identity, conflicts, and inspection.
- FR29: Epics 4 and 12 — safe release and durable idempotency.
- FR30: Epic 4, with retention validation in Workstream 7.
- FR31: Epics 4, 6, and 10 — lifecycle, diagnostic, and index status.
- FR32: Epics 4 and 12 — atomic mutations over authoritative content.
- FR33–FR35: Epic 4 — file policy and bounded context queries.
- FR36: Epic 6 — read-only console boundary.
- FR37: Epics 4 and 12 — provider-confirmed durable commits.
- FR38: Epic 4 — bounded, classified metadata.
- FR39: Epics 4, 6, and 12 — durable metadata-only evidence.
- FR40: Epic 4 — stable operation and reconciliation status.
- FR41–FR42: Epics 12 and 5 — durable idempotency plus surface conformance.
- FR43: Epics 1, 4, and 5 — canonical error contract and behavior.
- FR44: Epics 1, 4, 5, and 12 — complete outcome taxonomy.
- FR45: Epics 4 and 6 — lifecycle, lock, and disposition presentation.
- FR46: Epics 4, 6, and 10 — populated failure/status evidence.
- FR47: Epics 1 and 5 — REST contract and parity.
- FR48–FR49: Epic 5 — CLI and MCP parity.
- FR50–FR51: Epics 1 and 5 — generated SDK and cross-surface equivalence.
- FR52–FR56: Epic 6 — operational, audit, and incident evidence.
- FR57: Epics 3 and 6 — provider evidence production and presentation.
- FR58: Epic 10, enabled by Epic 9 topology and Epic 12 durability.

## Epic List

### Enabling Workstream 1: Canonical Contract and Adapter Foundation

API consumers and adapter implementers can rely on one versioned OpenAPI v2 Contract Spine driving REST, SDK, CLI, MCP, schemas, errors, and parity evidence.

**FRs covered:** FR1–FR3, FR43, FR47, FR50, FR51

**Classification:** Technical enabler; excluded from product-capability completion metrics.

### Product Epic 2: Tenant-Scoped Folder Access and Lifecycle

Tenant administrators and authorized actors can create folders, manage access, inspect permissions, archive folders, and receive safe authorization evidence without cross-tenant leakage.

**FRs covered:** FR4–FR6, FR8–FR14

**Classification:** Product.

### Product Epic 3: Provider Readiness and Repository Binding

Tenant administrators can configure Git providers and repository policy; authorized actors can create or bind repositories; operators can validate readiness without gaining mutation authority or exposing secrets.

**FRs covered:** FR4, FR7, FR15–FR23, FR57

**Classification:** Product.

### Product Epic 4: Repository-Backed Workspace Task Lifecycle

Developers and AI agents can prepare, lock, modify, query, commit, and diagnose repository-backed workspaces with deterministic lifecycle, policy, reconciliation, and failure behavior.

**FRs covered:** FR24–FR35, FR37–FR46, FR55

**Classification:** Product.

**Dependency:** Positive durable completion consumes Epic 12 substrate, while Epic 4 retains lifecycle and transition-evidence ownership. Execution rank, not epic number, orders delivery.

### Product Epic 5: Cross-Surface Workflow Parity

REST, SDK, CLI, and MCP users can perform the same lifecycle with equivalent authorization, idempotency, errors, status, audit, and mixed-surface handoff.

**FRs covered:** FR41–FR44, FR47–FR51

**Classification:** Product.

### Product Epic 6: Read-Only Workspace Trust Console and Audit Review

Operators, tenant administrators, and reviewers can find workspaces, prove tenant scope, and inspect readiness, lifecycle, locks, failures, durability, indexing, and audit evidence through a safe read-only console.

**FRs covered:** FR12, FR28, FR31, FR36, FR39, FR45–FR46, FR52–FR57

**UX requirements covered:** UX-DR1–UX-DR39

**Classification:** Product.

**Dependency:** Populated production views consume Epic 12 durable source evidence; Epic 6 retains ownership of diagnostic projections and deployed operator/incident journeys.

### Release Readiness Workstream 7: MVP Operational and Quality Evidence

Release stakeholders can verify security, isolation, provider compatibility, parity, retention, observability, performance, accessibility, documentation, and all 84 NFRs before acceptance.

**FRs covered:** Cross-cutting validation; no new product FR scope.

**Classification:** Release governance and quality closure; excluded from product-capability completion metrics.

### Release Remediation Workstream 8: MVP Acceptance Closure

Release stakeholders can close bounded conformance and evidence defects without misrepresenting partial control-plane work as product-MVP completion.

**FRs covered:** No new product FR scope; closes evidence gaps against existing FRs.

**Classification:** Release remediation; excluded from product-capability completion metrics.

### Enabling Workstream 9: AppHost and Search-Index Topology

Platform engineers can run the supported Folders topology with EventStore, Tenants, Memories, workers, UI, Dapr, and configured `hexalith-folders → folders-index` routing.

**FRs covered:** FR58 topology enablement; no independent product scope.

**Classification:** Technical enabler; excluded from product-capability completion metrics.

### Product Epic 10: Authorized Metadata Search and Index Lifecycle

Developers and AI agents can publish, remove, reconcile, query, and hydrate authorized metadata-token results while Folders remains authoritative and body-content indexing stays outside MVP.

**FRs covered:** FR31, FR46, FR58

**Classification:** Product.

**Dependency:** Epic 9 supplies topology enablement and Epic 12 supplies durable source state and recoverable egress; Epic 10 owns the deployed bridge, pruning, authorization, hydration, and non-empty FR58 round trip.

### Technical Workstream 11: Domain-Focus Platform Alignment

Maintainers can replace local platform duplication with supported Hexalith seams while preserving behavior and keeping product projections with their owning epics.

**FRs covered:** No new product FR scope; preserves existing FR/NFR conformance.

**Classification:** Technical enabler and refactoring; excluded from product-capability completion metrics.

### Product Epic 12: Durable Repository-Backed Round Trip

Authorized developers and agents can persist lifecycle and content across restart, retrieve authoritative state, complete a real Git commit, observe terminal state, and recover asynchronous delivery across replicas.

**FRs covered:** Durable substrate for FR2, FR11, FR18, FR24, FR29, FR32, FR37, FR39–FR46, FR58

**Classification:** Product.

**Boundary:** Owns durable source events, authoritative content/state, restart replay, task completion, real Git persistence, durable mutation idempotency, and recoverable egress—not the consuming Epic 4, 6, or 10 projections.

### Hardening Epic 13: Security and Operational Hardening

Security and operations stakeholders can prove SSRF defenses, fail-safe authorization, credential protection, truthful readiness, production durability, bounded requests, telemetry, backup, and recovery on the supported deployment profile.

**FRs covered:** No new product FR scope; release-blocking coverage for NFR74–NFR84 and related NFRs.

**Classification:** Security and operations hardening; release-blocking but excluded from product-capability completion metrics.

### Governing Portfolio Dependencies

Stable epic numbers are historical identities, not execution order. The regenerated manifest's strict `execution_rank` and prerequisite graph govern delivery. The general execution hold remains in force until the relock lane, required exact-digest approvals, Section 9 conformance, and A8 freeze decision complete. Epic 12 supplies durable substrate to Epics 4, 6, and 10; Epic 9 supplies search topology to Epic 10; Workstream 11 supplies platform seams without taking product-projection ownership; Workstreams 7 and 8 close release evidence only after their prerequisite product evidence exists.

## Epic 1: Canonical Contract and Adapter Foundation

API consumers and adapter implementers can rely on one versioned OpenAPI v2 Contract Spine driving REST, SDK, CLI, MCP, schemas, errors, and parity evidence.

**FRs:** FR1–FR3, FR43, FR47, FR50, FR51
**Relevant constraints:** .NET 10, `.slnx`, central package management, Debug project references, Release NuGet references, root-only submodules, and the Hexalith.Tenants/EventStore sibling patterns.
**UX requirements:** None directly; stories preserve the vocabulary consumed by Epic 6.

### Story 1.1: Scaffold the Consumer-Ready Folders Module

**Requirements:** No direct product FR; AR-CURRENT-01, AR-CURRENT-21, AR-SCAFFOLD-01–AR-SCAFFOLD-04

As an API consumer and contributor,
I want a buildable Hexalith.Folders module structured consistently with the Hexalith ecosystem,
So that contract and product capabilities can be added without structural or dependency drift.

**Acceptance Criteria:**

**Given** a clean checkout with the root-declared Hexalith submodules available
**When** the solution is restored and built
**Then** `Hexalith.Folders.slnx` contains the architecture-declared source, test, and sample projects
**And** all projects use .NET 10, centralized package management, nullable reference types, implicit usings, and warnings-as-errors.

**Given** the module's root configuration
**When** its build and package files are inspected
**Then** `Directory.Build.props`, `Directory.Packages.props`, `global.json`, `nuget.config`, `.editorconfig`, `.gitattributes`, `.gitmodules`, and the `.slnx` solution are present and consistent
**And** no legacy `.sln` file or duplicated local platform boilerplate is introduced.

**Given** a default or Debug local-development build
**When** Hexalith dependencies are resolved
**Then** the solution uses project references to the root-level sibling modules
**And** no nested submodule is initialized or required.

**Given** a Release build or `UseNuGetDeps=true`
**When** Hexalith dependencies are resolved
**Then** the solution uses centrally versioned NuGet package references
**And** both dependency modes remain buildable.

**Given** the initial repository structure
**When** contract and release scaffolding is inspected
**Then** the normative fixture, load-test, parity-generator, exit-criteria, ADR, and workflow locations required by the architecture exist
**And** placeholders contain no invented product behavior or false completion evidence.

### Story 1.2: Establish Root Configuration and Submodule Policy

**Requirements:** No direct product FR; AR-CURRENT-21, AR-SCAFFOLD-02–AR-SCAFFOLD-03

As a maintainer,
I want repository-wide build configuration and a root-only submodule policy,
So that every contributor gets reproducible builds without accidentally initializing nested dependencies.

**Acceptance Criteria:**

**Given** the scaffolded repository
**When** root build configuration is evaluated
**Then** `global.json` selects the required .NET 10 SDK and central package management is enabled through the root props files
**And** formatting, line endings, nullable analysis, implicit usings, and warnings-as-errors are applied consistently.

**Given** a Debug/default build and a Release or `UseNuGetDeps=true` build
**When** Hexalith dependencies are resolved
**Then** Debug/default uses the declared sibling project references and Release uses centrally versioned NuGet packages
**And** both modes restore and build without hand-edited project files.

**Given** the repository's `.gitmodules` and setup guidance
**When** a contributor prepares dependencies
**Then** only root-declared submodules are required
**And** recursive or nested submodule initialization is explicitly prohibited unless separately requested.

### Story 1.3: Seed Minimally Valid Normative Fixtures

**Requirements:** No direct product FR; AR-SCAFFOLD-04

As a contract maintainer,
I want parseable normative fixtures and governance templates,
So that later generators and gates start from explicit, reviewable inputs rather than empty files.

**Acceptance Criteria:**

**Given** the contract scaffold
**When** the normative fixture set is created
**Then** `audit-leakage-corpus.json`, `parity-contract.schema.json`, `previous-spine.yaml`, and `idempotency-encoding-corpus.json` exist under `tests/fixtures`
**And** each file parses under its declared format and carries a version or schema marker.

**Given** a fixture intentionally awaiting generated or approved content
**When** validation runs
**Then** its incompleteness is represented by explicit metadata or a failing/pending assertion
**And** it cannot be mistaken for passing release evidence.

**Given** the supporting scaffold
**When** repository structure is inspected
**Then** the load-test project, parity-oracle generator, exit-criteria template, and ADR template exist at the architecture-declared locations
**And** each names its owner and later validation consumer.

### Story 1.4: Author Phase 0.5 Pre-Spine Workshop Deliverables

**Requirements:** No direct product FR; AR-SPINE-01–AR-SPINE-04, AR-CURRENT-23

As an architect and contract maintainer,
I want the historical pre-spine decisions recorded with their current authority status,
So that contract work consumes approved values and never treats superseded evidence as current authority.

**Acceptance Criteria:**

**Given** the Phase 0.5 workshop evidence
**When** its deliverables are inventoried
**Then** C3 retention, C4 input limits, S-2 OIDC parameters, and the C6 transition mapping each have a named artifact, owner, and approval record
**And** all values that shape schemas are machine-checkable or referenced by an exact version and digest.

**Given** the 2026-09-17 architecture reconciliation
**When** the workshop status is reported
**Then** C4 and S-2 retain their approved status
**And** the C3 staged-working-file trigger and C6 transitions are marked superseded and approval-pending rather than silently reused.

**Given** this historical batch is already complete
**When** a new defect is discovered
**Then** the batch is not reactivated
**And** the defect is routed to a narrow governed follow-up with a stable owner.

### Story 1.5: Finalize Idempotency Equivalence and Adapter Parity Rules

**Requirements:** FR3, FR41–FR42, FR51; AR-SPINE-05–AR-SPINE-06

As an adapter implementer,
I want canonical idempotency-equivalence and adapter-parity rules,
So that REST, SDK, CLI, and MCP preserve the same operation identity and caller-visible behavior.

**Acceptance Criteria:**

**Given** the current mutation inventory
**When** its contract metadata is validated
**Then** every mutation declares a lexically ordered `x-hexalith-idempotency-equivalence` field list, key rule, retention tier, and canonical target semantics
**And** correlation, authentication tokens, clock, trace, delivery-attempt, and transport-retry metadata are excluded from intent equivalence.

**Given** the current read inventory
**When** parity metadata is validated
**Then** every read declares its read-consistency class and rejects an idempotency key before protected source execution
**And** no operation is missing its mutation-or-read classification.

**Given** the Adapter Parity Contract
**When** SDK, CLI, and MCP rules are inspected
**Then** idempotency-key sourcing, correlation defaults, credential sourcing, pre-SDK errors, CLI exit codes, and MCP failure kinds are closed enumerations
**And** each dimension maps to a generated C13 field rather than a hand-authored adapter assumption.

### Story 1.6: Author Contract Spine Foundation and Shared Extension Vocabulary

**Requirements:** FR1, FR43–FR44, FR47; AR-SPINE-10, AR-CURRENT-02

As an API consumer and adapter implementer,
I want a versioned OpenAPI 3.1 foundation with one shared Hexalith vocabulary,
So that every operation group composes the same authorization, lifecycle, error, audit, and metadata semantics.

**Acceptance Criteria:**

**Given** the approved pre-spine inputs
**When** the Contract Spine foundation is validated
**Then** reusable components define authentication, correlation, task identity, idempotency, pagination, freshness, lifecycle, lock state, disposition, disclosure, audit metadata, and RFC 9457 error envelopes
**And** the glossary's normative names and state casing are used consistently.

**Given** the architecture's extension inventory
**When** the OpenAPI document is linted
**Then** every required `x-hexalith-*` extension has a schema, applicability rule, and validation test
**And** extensions cannot weaken product-owned safety invariants.

**Given** the historical v1 foundation
**When** current authority is reported
**Then** v1 is identified as historical evidence only
**And** v2 publication and generated-surface migration remain owned by Story 1.17.

### Story 1.7: Author Tenant, Folder, Provider, and Repository-Binding Contract Groups

**Requirements:** Contract coverage for FR4–FR23

As an API consumer and adapter implementer,
I want tenant administration, folder lifecycle, provider readiness, and repository binding represented in the Contract Spine,
So that these capabilities have one machine-readable contract before runtime implementation.

**Acceptance Criteria:**

**Given** the shared contract foundation
**When** these operation groups are validated
**Then** folder creation/status/archive, ACL grant/revoke/effective permissions, provider configuration/readiness/support, repository creation/binding, and branch/ref policy operations have bounded request and response schemas
**And** every current operation has one stable operation identifier.

**Given** any operation in these groups
**When** its metadata is inspected
**Then** it declares its authorization family, audit classification, correlation behavior, C9 metadata classification, canonical errors, and C13 parity dimensions
**And** mutations declare idempotency metadata while reads declare consistency, freshness, and bounded filtering or pagination.

**Given** provider or repository information is not authorized for the caller
**When** an error response is described
**Then** the schema exposes no secret, provider locator, repository identity, or hidden-resource existence
**And** the response uses the governing non-enumerating envelope.

### Story 1.8: Author Workspace and Lock Contract Groups

**Requirements:** Contract coverage for FR24–FR31 and FR45

As an API consumer and adapter implementer,
I want workspace preparation and lock operations represented in the Contract Spine,
So that task binding and single-writer behavior are unambiguous across surfaces.

**Acceptance Criteria:**

**Given** the canonical lifecycle and lock vocabularies
**When** workspace and lock groups are validated
**Then** preparation, lock acquisition, lock inspection, renewal where supported, and release operations have bounded schemas
**And** workspace lifecycle, lock state, operation state, operator disposition, freshness, and disclosure remain separate dimensions.

**Given** a lock-affecting operation
**When** its contract is inspected
**Then** the serializing identity is managed tenant plus canonical provider/repository identity plus normalized target ref
**And** task identity, ownership proof, lease/expiry behavior, fencing information, retry eligibility, and alias collision semantics are explicit.

**Given** a task-scoped mutation
**When** required headers and failures are validated
**Then** `X-Hexalith-Task-Id`, correlation, authorization, idempotency, conflict, stale/revoked lock, and audit behavior are declared
**And** no field is described as granting authority merely by possession.

### Story 1.9: Author File Mutation and Context Query Contract Groups

**Requirements:** Contract coverage for FR32–FR36 and FR38

As an API consumer and adapter implementer,
I want file mutation and bounded context-query operations represented in the Contract Spine,
So that content handling preserves policy, atomicity, and non-disclosure across every surface.

**Acceptance Criteria:**

**Given** a prepared, locked task workspace
**When** file-operation schemas are validated
**Then** add, change, and remove support atomic single- and multi-file intent without auto-commit
**And** move/rename is represented only as add plus remove under one task and commit.

**Given** the approved OQ2 file policy
**When** inline and streamed content transports are inspected
**Then** the bounded inline and multipart forms, SDK convenience behavior, path normalization, binary/large-file policy, oversize outcomes, and all-or-nothing validation rules match the approved contract
**And** secret-like metadata is rejected before provider, event, audit, or diagnostic emission.

**Given** tree, metadata, glob, search, or bounded-range queries
**When** their schemas and limits are validated
**Then** the PRD's path, entry, result, byte, aggregate-response, and execution-time bounds are explicit
**And** authorization and path policy precede filtering, shaping, truncation, or content access.

### Story 1.10: Author Commit and Workspace-Status Contract Groups

**Requirements:** Contract coverage for FR37–FR40 and FR45–FR46

As an API consumer and adapter implementer,
I want commit and workspace-status operations represented in the Contract Spine,
So that durable success and uncertain provider outcomes are interpreted consistently.

**Acceptance Criteria:**

**Given** a valid locked workspace with staged changes
**When** the commit contract is validated
**Then** it defines bounded author, message, branch/ref, task, operation, correlation, and changed-path metadata plus the provider-confirmed durable commit reference
**And** commit idempotency uses the approved long-retention tier.

**Given** the provider does not confirm the external effect
**When** response and status schemas are inspected
**Then** `unknown_provider_outcome` is distinct from `reconciliation_required`
**And** retryability, bounded evidence-check status, client action, lifecycle/lock state, and correlation evidence are explicit without permitting blind retry.

**Given** workspace, task, commit-evidence, provider-outcome, and reconciliation reads
**When** their contracts are validated
**Then** freshness/checkpoint, retry eligibility, canonical error metadata, and metadata-only audit evidence are represented
**And** locally staged or unconfirmed work cannot be rendered as provider-durable success.

### Story 1.11: Author Audit and Ops-Console Query Contract Groups

**Requirements:** Contract coverage for FR36 and FR52–FR57

As an operator and audit reviewer,
I want audit and operations-console queries represented in the Contract Spine,
So that incident and trust review use bounded, metadata-only, read-only contracts.

**Acceptance Criteria:**

**Given** the canonical lifecycle operation set
**When** diagnostic query groups are validated
**Then** audit trail, operation timeline, readiness, binding, lock, dirty-state, failure, provider, credential-reference, durable-commit, and sync-status reads have bounded schemas
**And** each declares authorization, consistency/freshness, pagination/filtering, correlation, C9 classification, and C13 metadata.

**Given** any diagnostic response
**When** its schema is inspected
**Then** file bodies, diffs, generated context, provider payloads or tokens, credential material, secrets, and unauthorized existence are structurally excluded
**And** visible, redacted, withheld, unknown, and missing are distinct from read-model availability.

**Given** degraded projection incident evidence
**When** its contract is validated
**Then** incident-admin plus fresh tenant/folder authorization is required before observation
**And** the response remains bounded, metadata-only, persistently marked degraded, and free of mutation or repair affordances.

### Story 1.12: Wire NSwag SDK Generation with Idempotency Helpers

**Requirements:** FR50; NFR46; AR-SPINE-11

As a .NET SDK consumer,
I want deterministic typed clients generated from the authoritative Contract Spine,
So that my requests, responses, errors, and retry identities cannot drift from REST.

**Acceptance Criteria:**

**Given** the authoritative OpenAPI input
**When** the NSwag target runs from a clean checkout
**Then** it reproducibly emits typed clients, DTOs, closed enums, error envelopes, authentication configuration, and async operation support into the designated generated directory
**And** a second generation produces no diff.

**Given** a mutating command DTO
**When** its generated helpers are inspected
**Then** `ComputeIdempotencyHash()` uses only the declared, canonically ordered equivalence fields
**And** representative normalization and encoding corpus cases produce stable hashes.

**Given** a read operation
**When** its generated method is inspected
**Then** it does not offer mutation-only idempotency convenience
**And** task and correlation identities are exposed according to the Contract Spine.

### Story 1.13: Generate the C13 Parity Oracle

**Requirements:** FR3, FR43–FR51; AR-SPINE-12

As a cross-surface maintainer,
I want the C13 parity oracle generated from the Contract Spine,
So that every required REST, SDK, CLI, and MCP behavior is tested from one inventory.

**Acceptance Criteria:**

**Given** the Contract Spine's complete operation metadata
**When** the parity generator runs
**Then** `tests/fixtures/parity-contract.yaml` contains exactly one row per current operation
**And** unsupported diagnostic adapter cells require an explicit product-approved not-applicable rationale.

**Given** a generated parity row
**When** it is schema-validated
**Then** it contains the required transport dimensions for authorization, errors, idempotency, audit, correlation, and terminal states
**And** it contains the behavioral dimensions for pre-SDK errors, key/correlation sourcing, CLI exit code, and MCP failure kind.

**Given** an added, removed, or reclassified Contract Spine operation
**When** generation runs
**Then** the oracle changes deterministically or fails with a precise completeness error
**And** no hand-authored row can silently override the Spine.

### Story 1.14: Wire Contract Spine Drift and Generated-Client CI Gates

**Requirements:** FR47, FR50–FR51; AR-SPINE-13

As a contract maintainer,
I want CI to detect Contract Spine and generated-client drift,
So that unreviewed wire changes cannot reach downstream consumers.

**Acceptance Criteria:**

**Given** a pull request that changes a public operation or schema
**When** contract CI runs
**Then** server-emitted OpenAPI is compared with the authoritative Spine and the parity fixture is validated against its schema
**And** any mismatch fails with the affected operation or schema path.

**Given** the previous released spine and current spine
**When** symmetric drift detection runs
**Then** additions, changes, and removals are identified
**And** a removal without an approved version/deprecation record fails.

**Given** generated SDK output is tracked
**When** CI regenerates it
**Then** `git diff --exit-code` reports no difference
**And** hand edits or stale generated files fail the gate.

### Story 1.15: Wire Safety-Invariant CI Gates

**Requirements:** FR9–FR10, FR21, FR55; NFR1–NFR12

As a security-conscious maintainer,
I want contract and runtime safety invariants enforced in CI,
So that tenant data, credentials, and content cannot leak through any output channel.

**Acceptance Criteria:**

**Given** the sentinel leakage corpus
**When** contract, serialization, error, log, trace, metric, projection, audit, diagnostic, and adapter tests run
**Then** sentinel file content, diffs, generated context, tokens, credentials, provider payloads, secrets, absolute paths, and hidden identifiers are absent
**And** any occurrence fails with the responsible channel and scenario.

**Given** cross-tenant, absent, hidden, and insufficient-scope scenarios
**When** their protected outputs are compared
**Then** caller-visible safe-denial behavior is equivalent under the current contract authority
**And** the tests assert zero protected-source reads before denial where instrumentation is available.

**Given** a disclosure-classified field
**When** redacted, withheld, unknown, or missing output is generated
**Then** cleartext cannot accompany the protected state
**And** each state remains machine-distinguishable without inventing a new vocabulary member.

### Story 1.16: Wire Exit-Criteria and Parity-Completeness Gates

**Requirements:** FR3, FR47–FR51; NFR45–NFR46, NFR70–NFR73

As a release-governance maintainer,
I want evidence-presence and contract-completeness gates in CI,
So that missing artifacts or undeclared surface behavior block release claims.

**Acceptance Criteria:**

**Given** the C0–C13 exit-criteria inventory
**When** release validation runs
**Then** every row has its required artifact link, owner, status, and measurable evidence reference
**And** missing, malformed, or falsely completed evidence fails the pipeline.

**Given** the Contract Spine, parity oracle, and four surface test projects
**When** completeness validation runs
**Then** every operation and required surface cell is accounted for exactly once
**And** SDK/REST consume transport dimensions while CLI/MCP consume behavioral dimensions as generated xUnit data.

**Given** the architecture's remaining foundation checks
**When** CI runs
**Then** idempotency encoding equivalence, pattern-example compilation, tenant-prefixed cache-key exceptions, and parity schema/class completeness are checked
**And** a new state, operation, guard branch, or parity dimension without corresponding evidence fails.

### Story 1.17: Publish the PD10 v2 Authorization Contract Spine

**Requirements:** FR8–FR10, FR43–FR51; AR-CURRENT-02, AR-CURRENT-05, AR-CURRENT-10–AR-CURRENT-11, AR-CURRENT-23

As an API consumer and adapter implementer,
I want the PD10 authorization correction published as one digest-bound v2 contract across every generated surface,
So that protected operations fail safely and consistently before downstream stories consume the contract.

**Acceptance Criteria:**

**Given** approved A6 target authority and the allow-listed relock lane
**When** the v2 candidate is generated
**Then** `hexalith.folders.v2.yaml`, server endpoints/fallback policy, generated .NET SDK, CLI, MCP, UI contract consumption, previous-spine fingerprints, and C13 parity artifacts are regenerated in lockstep
**And** v1 remains historical evidence and is not exposed by the supported production profile.

**Given** authorization-matrix candidate `2.0.0`
**When** the v2 authorization denominator is generated
**Then** all fourteen canonical access states and every protected operation family are represented exactly once
**And** `GetReadinessDiagnostics`, `GetProjectionFreshness`, and `GetTaskStatus` carry explicit folder scope; task lookup follows fresh folder authority and proves the task binding to that folder.

**Given** any protected v2 operation
**When** pre-lookup authorization outcomes are validated
**Then** unauthenticated requests use `401`, fresh negative authority uses one byte-equivalent non-enumerating `404`, and unavailable/stale/conflicting authority uses one non-disclosing retryable `503`
**And** authorization completes before protected lookup, count, filter, provider call, file/content read, audit access, or search egress.

**Given** protected v2 response schemas and adapter mappings
**When** forbidden legacy outcomes are searched
**Then** caller-visible `403`, `not_found`, `cross_tenant_access_denied`, and `audit_access_denied` are absent
**And** every error carries the required visibility, correlation, retryability, client-action, and closed metadata-only detail fields
**And** closed error-code, client-action, visibility, exit-code, and MCP failure-kind vocabularies map `read_model_unavailable` to CLI exit `73` and `concurrency_conflict` to CLI exit `77` plus MCP `concurrency_conflict`.

**Given** the historical-v1 comparison fixture
**When** previous-spine and C13 regeneration runs
**Then** `previous-spine.yaml` records status-code and error-vocabulary fingerprints and the C13 denominator is regenerated with the complete v2 candidate set
**And** consumer discovery blocks and escalates if any deployed external v1 consumer is found rather than inventing a migration window.

**Given** the final generated authorization matrix and contract artifacts
**When** A6b review occurs
**Then** Product, Architecture, and Security approval is bound to the exact authorization-matrix `2.0.0` digest
**And** any post-approval artifact change invalidates that approval and blocks conformance.

**Given** the general execution hold remains active
**When** the rank-4 `1.17-GENERATE` milestone completes
**Then** the candidate is not exposed, published as a production release, or recorded as Story 1.17 closure
**And** only after accepted A6b, Section 9 conformance, and the A8 freeze decision may Story 1.17 close and become consumable at rank 10.

**Given** the post-freeze Story 1.17 closure check
**When** contract, golden-generation, drift, parity, safe-denial, authority-unavailable, and adapter tests run
**Then** all v2 artifacts share the approved digest-derived inventory and pass without material behavioral deltas
**And** the build contains no supported-production route or client target that still selects v1.

**Execution model:** Story 1.17 is an architecture-mandated governed acceptance aggregate, not a single coding assignment. Delivery assigns only the bounded slices below; the canonical parent ID closes after all slices and approval gates pass.

**Single-session slices:**

- `1.17-A` — Update authorization matrix `2.0.0` and v2 OpenAPI envelopes; validate forbidden legacy outcomes.
- `1.17-B` — Implement Server authorization/fallback ordering and zero-protected-read instrumentation.
- `1.17-C` — Regenerate and golden-test the .NET SDK from v2.
- `1.17-D` — Update CLI and MCP v2 error/exit/failure projection and focused parity tests.
- `1.17-E` — Update UI contract consumption and denial-versus-authority-unavailable rendering.
- `1.17-F` — Regenerate C13/previous-spine/drift artifacts and run the lockstep conformance lane.
- `1.17-G` — Record digest-bound A6b, Section 9, and A8 decisions; this is a governance slice and produces no runtime evidence.

## Epic 2: Tenant-Scoped Folder Access and Lifecycle

Tenant administrators and authorized actors can create folders, manage access, inspect permissions, archive folders, and receive safe authorization evidence without cross-tenant leakage.\n\n**FRs:** FR4–FR6, FR8–FR14

### Story 2.1: Stand up domain service host with Tenants integration

**Requirements:** FR8–FR10; NFR1–NFR3

As a platform engineer,
I want the Folders service hosted with Tenants integration and a fail-closed local tenant projection,
So that every folder operation has tenant identity and availability semantics before domain behavior is added.

**Acceptance Criteria:**

**Given** the scaffolded service host exists
**When** Tenants integration is wired
**Then** the service subscribes to `system.tenants.events` and builds `FolderTenantAccessProjection`
**And** tenant identity is derived from authenticated request context and the EventStore envelope, never trusted from a payload.

**Given** authority evidence is stale, conflicting, incomplete, or unavailable
**When** any protected folder operation is attempted
**Then** the request returns the canonical non-disclosing retryable authority-unavailable `503` before protected-source access
**And** no bounded-stale authority fallback is used for reads or mutations.

### Story 2.2: Implement Organization aggregate ACL baseline

**Requirements:** FR4–FR5, FR8

As a tenant administrator,
I want organization-level folder access controls represented in the domain,
So that folder permissions can be granted consistently to users, groups, roles, and delegated service agents.

**Acceptance Criteria:**

**Given** an organization aggregate exists
**When** ACL baseline commands are processed
**Then** user, group, role, and delegated-agent grants are represented by the Spine's `read`, `write`, or `administer` level and projected to the corresponding protected operation families
**And** tenant-level families remain tenant-authority or operator permissions rather than folder ACL entries.

**Given** ACL metadata is persisted or projected
**When** the event and read-model payloads are inspected
**Then** they contain only authorized metadata and stable opaque identifiers
**And** no credential material, confidential cleartext, hidden principal, or unauthorized resource detail appears.

### Story 2.3: Create folders within a tenant

**Requirements:** FR11

As an authorized actor,
I want to create logical folders inside my tenant,
So that repository-backed workspace tasks have a tenant-scoped logical home.

**Acceptance Criteria:**

**Given** the actor has create permission
**When** `CreateFolder` is accepted
**Then** a folder aggregate is created with an opaque identifier and active lifecycle state
**And** tenant scope comes from fresh authenticated authority, not request payload authority.

**Given** the actor lacks fresh create authority or the authority service is unavailable
**When** `CreateFolder` is attempted
**Then** no folder, event, provider call, repository, or binding side effect occurs
**And** the result is respectively the canonical safe denial or authority-unavailable envelope with exactly one metadata-only audit decision.

### Story 2.4: Grant and revoke folder access

**Requirements:** FR5

As a tenant administrator,
I want to grant and revoke folder access for permitted principals,
So that access to folders can evolve without changing repository bindings.

**Acceptance Criteria:**

**Given** a folder exists and the administrator has ACL permission
**When** access is granted or revoked
**Then** the principal type, opaque principal identity, permission level, derived operation-family scope, actor, tenant, correlation, and result are recorded as metadata-only evidence
**And** equivalent retries do not create duplicate grants, revocations, events, or audits.

**Given** a grant has been revoked or tenant authority has changed
**When** a later protected operation or lock renewal occurs
**Then** fresh authorization reflects the change within the C7 60-second budget
**And** a held lock becomes revoked or inaccessible without revealing protected folder state.

### Story 2.5: Inspect effective permissions

**Requirements:** FR6

As an authorized actor,
I want to inspect effective permissions for a folder or task context,
So that I can explain who can perform work before a task begins.

**Acceptance Criteria:**

**Given** a folder exists
**When** an authorized actor requests effective permissions
**Then** the response shows the caller-visible permission level, derived operation-family scope, delegation basis, and freshness metadata
**And** it omits hidden principals, unauthorized resource existence, confidential metadata, and secret material.

**Given** the caller is not authorized for the target folder
**When** effective permissions are requested
**Then** the response is indistinguishable from absent, cross-tenant, and hidden-resource cases apart from correlation and request-instance identity
**And** no ACL, membership, delegation, or folder lookup occurs after the fresh negative decision.

### Story 2.6: Enforce layered authorization with safe denials

**Requirements:** FR8–FR10

As a system component executing a folder operation,
I want layered authorization to run before resource access,
So that cross-tenant access is denied without enumeration or leakage.

**Acceptance Criteria:**

**Given** a request targets a folder resource
**When** authorization runs
**Then** authentication, authority availability, fresh tenant authority, folder ACL/derived scope, EventStore validation, and Dapr deny-by-default policy execute in that order before protected access
**And** raw provider, repository, ref, folder, workspace, or task locators never confer authority.

**Given** fresh authority establishes absent, cross-tenant, hidden, revoked, disabled, or insufficient access
**When** the request is denied
**Then** the caller receives the byte-equivalent v2 safe-denial `404` with no existence signal
**And** harness counters prove zero protected-resource reads, counts, filters, provider calls, content reads, audit reads, or search egress.

**Given** an allow or deny authorization decision
**When** the operation completes its authorization boundary
**Then** exactly one metadata-only audit record contains actor, tenant, operation, operation family, result, and correlation ID
**And** it contains no protected decision reasoning or hidden-resource detail.

### Story 2.7: Inspect folder lifecycle and binding status

**Requirements:** FR12

As an authorized actor,
I want to inspect folder lifecycle and binding status,
So that I can tell whether a folder is active, archived, unbound, or repository-backed.

**Acceptance Criteria:**

**Given** the actor has folder read permission
**When** folder status is requested
**Then** lifecycle, binding state, projection freshness/checkpoint, and availability metadata are returned
**And** provider credentials, tokens, confidential cleartext, and embedded-credential URLs are never returned.

**Given** the folder is hidden, authority is stale/unavailable, or the read model is unavailable
**When** status is requested
**Then** the response uses the applicable non-enumerating denial, authority-unavailable, or read-model-unavailable envelope
**And** it never returns partial binding details or implies that unavailable data is empty.

### Story 2.8: Archive folders with audit preservation

**Requirements:** FR13–FR14; NFR60–NFR64

As a tenant administrator,
I want to archive folders when policy allows,
So that retired work is no longer active while audit and status evidence remain available.

**Acceptance Criteria:**

**Given** a folder is eligible for archive
**When** `ArchiveFolder` is accepted
**Then** lifecycle state becomes archived and future mutating task commands are rejected
**And** the provider-owned repository is neither deleted nor mutated
**And** the production REST → `IEventStoreGatewayClient` → `/process` → `FolderDomainProcessor` → `FolderArchiveTenantGate` → persistence path enforces ACL, policy freshness, all-mutation idempotency, and append-conflict reread
**And** an in-process integration test that does NOT mock `IEventStoreGatewayClient` proves the happy path and every Archive Denial And State Table row end-to-end
**And** `FolderAccessTenantGate` follows the same persistence pattern for consistency.

**Given** a folder has an active task, a `locked` lock, or a `changes_staged`, `dirty`, `unknown_provider_outcome`, or `reconciliation_required` workspace
**When** archive is requested
**Then** the operation is rejected atomically with the canonical lifecycle result
**And** the folder, repository, workspace, lock, and provider remain unchanged.

**Given** an archived folder contains retained metadata classes
**When** an authorized view is requested over time
**Then** each lifecycle, audit, lock, timeline, and last-commit field follows its own C3 retention period and legal hold
**And** an expired field is omitted with its safe retention-expired marker rather than extending another class's retention.

**Superseded alias:** Story 2.8b, “Wire FolderArchiveTenantGate as an IDomainProcessor,” is absorbed into Story 2.8. Its completed production-wiring evidence and lifecycle record remain preserved; it is not a second canonical story.

### Story 2.9: React to Tenants events through Worker handlers

**Requirements:** FR5, FR8–FR10; NFR1–NFR3

As a system component,
I want worker handlers to react to tenant lifecycle and membership events,
So that Folders authorization stays aligned with tenant administration.

**Acceptance Criteria:**

**Given** a relevant Tenants event is published
**When** the Folders worker receives it
**Then** local tenant-access projections and folder authorization metadata are updated idempotently
**And** only `folders.*` configuration keys are processed.

**Given** tenant membership, delegation, disablement, or deletion authority changes
**When** the event is replayed, duplicated, delayed, or received out of order
**Then** the projection converges deterministically without cross-tenant cache-key collision
**And** protected operations use fresh current authority or fail with authority-unavailable rather than treating stale projection state as a negative fact.

## Epic 3: Provider Readiness and Repository Binding

Tenant administrators can configure Git providers and repository policy; authorized actors can create or bind repositories; operators can validate readiness without gaining mutation authority or exposing secrets.\n\n**FRs:** FR4, FR7, FR15–FR23, FR57

### Story 3.1: Configure provider binding and credential reference

**Requirements:** FR4, FR15, FR20–FR21

As a tenant administrator,
I want to configure a provider binding and credential reference for a tenant,
So that repository-backed folder creation can be gated by known provider configuration.

**Acceptance Criteria:**

**Given** the actor has provider configuration permission
**When** a binding is configured
**Then** provider product/instance, binding ID, credential-reference ID, repository naming/default-ref policy, accepted credential profile, and required capability policy are recorded
**And** token material, reversible confidential values, and embedded-credential URLs are never persisted or returned.

**Given** a tenant-scoped operator without tenant-administration authority
**When** provider configuration is attempted
**Then** the operation is denied before provider or credential-reference resolution
**And** validation authority does not confer mutation authority.

### Story 3.2: Define IGitProvider port and capability model

**Requirements:** FR22–FR23, FR57

As a provider adapter implementer,
I want an N-provider capability-discoverable Git provider port,
So that GitHub, Forgejo, and future providers can expose differences without changing product semantics.

**Acceptance Criteria:**

**Given** the provider port and a fake/test provider adapter exist
**When** capabilities are queried through the port
**Then** supported operations, branch/ref behavior, file limits, credential mode, version/capability metadata, retryability hints, and failure categories are exposed as metadata
**And** capability-query behavior is validated without depending on future GitHub or Forgejo adapter implementation
**And** the model is not hardcoded to exactly two providers.

### Story 3.3: GitHub capability discovery and safe readiness

**Requirements:** FR16–FR17, FR22–FR23, FR57

As a platform engineer,
I want GitHub capability discovery and safe readiness through the canonical provider port,
So that support can be evaluated before any GitHub repository operation observes a protected target.

**Acceptance Criteria:**

**Given** a GitHub binding and credential reference exist
**When** readiness and capabilities are queried
**Then** the adapter returns safe support, version, capability, retryability, and failure metadata without repository mutation
**And** unsupported or unknown required capabilities, credential profiles, or observed API versions cannot report ready
**And** repository provisioning/binding/ref behavior is owned by Story 3.10 and file/commit/status behavior by Story 3.11.

### Story 3.4: Forgejo capability discovery, safe readiness, and contract-drift detection

**Requirements:** FR16–FR17, FR22–FR23, FR57

As a platform engineer,
I want Forgejo capability discovery, safe readiness, and versioned contract-drift detection,
So that Forgejo support is verified before protected repository behavior is attempted.

**Acceptance Criteria:**

**Given** supported Forgejo versions are listed
**When** readiness and capability discovery run through the canonical provider port
**Then** supported API behavior and safe failure metadata are returned without repository mutation
**And** supported Forgejo version snapshots are pinned
**When** contract tests and nightly drift checks run
**Then** schema drift is classified as warning or failure according to policy
**And** readiness cannot report ready for an unsupported or failing provider version
**And** repository/ref behavior is owned by Story 3.12 and file/commit/status behavior by Story 3.13.

### Story 3.5: Validate provider readiness with safe diagnostics

**Requirements:** FR7, FR16–FR17

As a platform engineer,
I want to validate provider readiness before repository-backed creation or binding,
So that configuration failures are caught before workspace tasks begin.

**Acceptance Criteria:**

**Given** a tenant has provider binding metadata
**When** readiness validation runs
**Then** the result includes ready/failed state, safe reason code, retryability, remediation category, provider reference, and correlation ID
**And** every failure maps to one FR44 outcome family while secrets, credential values, protected locators, and unauthorized existence are excluded.

**Given** any required provider capability is unsupported, unknown, stale, or unavailable
**When** readiness is evaluated
**Then** the tenant or provider cannot report ready
**And** the result distinguishes a fresh incompatibility from transient authority or provider unavailability without leaking the target.

### Story 3.6: Request asynchronous creation of a repository-backed folder

**Requirements:** FR18

As an authorized actor,
I want to request creation of a new provider repository for an existing logical folder after readiness passes,
So that a durable asynchronous process can complete the binding without implying synchronous completion.

**Acceptance Criteria:**

**Given** a logical folder exists and provider readiness is green
**When** `CreateRepositoryBackedFolder` is accepted
**Then** repository provisioning is requested idempotently and the folder remains in the correct non-terminal C6 state
**And** repository creation failures use stable provider and repository error categories.

**Given** readiness or authorization fails before admission
**When** repository-backed creation is requested
**Then** no repository, binding, event, or provider side effect occurs
**And** the response uses the canonical safe result with one metadata-only authorization audit where applicable.

### Story 3.7: Bind an existing repository to a folder

**Requirements:** FR19

As an authorized actor,
I want to bind an existing provider repository to an existing logical folder,
So that pre-created repositories can participate in the canonical lifecycle without sharing repository-creation failure paths.

**Acceptance Criteria:**

**Given** a logical folder exists and provider readiness is green
**When** `BindRepository` validates fresh authorization, repository access, canonical identity/alias duplication, and branch/ref compatibility
**Then** binding metadata is recorded and projected
**And** repository access, duplicate, and eligibility failures do not expose unauthorized repository existence or protected locators.

### Story 3.8: Define branch and ref policy

**Requirements:** FR20

As an authorized actor,
I want to define or select branch/ref policy for repository-backed tasks,
So that workspace preparation and commits use predictable refs.

**Acceptance Criteria:**

**Given** a repository-backed folder exists
**When** branch/ref policy is configured
**Then** the selected policy is stored as the active canonical serialization target and validated against provider capabilities
**And** invalid or unauthorized changes return stable results without changing the active binding or policy.

### Story 3.9: Inspect tenant and per-provider readiness evidence

**Requirements:** FR7, FR17, FR21–FR23, FR57

As a platform engineer,
I want to inspect tenant and provider readiness evidence,
So that I can diagnose provider setup before agents run workspace tasks.

**Acceptance Criteria:**

**Given** provider bindings and capability results exist
**When** readiness evidence is requested
**Then** provider product, instance identity, observed version/API profile, accepted credential profile, and every required capability's supported/unsupported/unknown status are returned as safe metadata
**And** credential material, tokens, confidential values, protected repository identity, and secret diagnostics are excluded.

### Story 3.10: GitHub repository provisioning, binding, and branch/ref behavior

**Requirements:** FR18–FR21

As an authorized actor,
I want GitHub repository provisioning, existing-repository binding, and branch/ref behavior to execute through the canonical provider port,
So that a tenant folder can use GitHub without provider-specific leakage, duplicate bindings, or ambiguous retry behavior.

**Acceptance Criteria:**

**Given** a tenant administrator has configured an approved GitHub binding, opaque credential reference, repository policy, and current readiness evidence
**When** an authorized create or bind operation executes through the real Octokit-backed provider seam
**Then** authorization and evidence freshness are checked before credential or target resolution, exactly one eligible mutation occurs, and canonical identity plus exact branch/ref compatibility determine success, equivalent existing, or safe conflict
**And** equivalent replay, conflicting replay, known provider failures, timeout or ambiguous post-dispatch outcomes, and cancellation boundaries return canonical results without blind mutation retry
**And** durable handoff evidence is provider-neutral, restart-safe, metadata-only, and excludes credentials, raw repository/ref locators, URLs, response bodies, and hidden existence
**And** completion requires real deployed composition plus positive, denial, conflict, failure, timeout/unknown, tenant-isolation, and boundary evidence; fake-only or unavailable behavior is not completion.

### Story 3.11: GitHub file mutation, commit, status, and failure behavior

**Requirements:** FR22, FR37, FR40, FR51

As an authorized workspace actor,
I want GitHub file mutation, commit, and status operations implemented through the canonical provider port,
So that repository-backed work has provider-correct behavior without leaking GitHub-specific contracts.

**Acceptance Criteria:**

**Given** an authorized task owns the canonical workspace lock and its paths, ref policy, and C4 limits are valid
**When** add, change, remove, commit, or status behavior executes against GitHub
**Then** the concrete adapter preserves operation ordering, exact ref and commit identity, canonical status/failure mapping, cancellation boundaries, and unknown-outcome reconciliation semantics
**And** equivalent/conflicting replay, denied and wrong-tenant access, known failure, timeout or ambiguous outcome, size/path boundary, and sensitive-data exclusion are proven without duplicate provider effects
**And** restart-safe evidence contains only approved metadata and completion requires the real deployed GitHub composition, not fake-only, NoOp, seed, or safe-empty evidence.

### Story 3.12: Forgejo repository provisioning, binding, and branch/ref behavior

**Requirements:** FR18–FR23

As an authorized actor,
I want Forgejo repository provisioning, existing-repository binding, and branch/ref behavior to execute through the canonical provider port,
So that supported Forgejo installations provide the same product semantics with explicit capability differences.

**Acceptance Criteria:**

**Given** the configured Forgejo version, tenant binding, credential reference, policy, and readiness evidence are supported and current
**When** an authorized create or bind operation executes through the real Forgejo transport
**Then** authorization precedes protected observation, canonical repository identity and exact ref semantics decide the result, and one eligible mutation occurs without provider DTO leakage
**And** duplicate/alias conflict, equivalent/conflicting replay, version drift, denial, known failure, timeout/unknown outcome, and reconciliation behavior use stable provider-neutral categories
**And** restart-safe metadata excludes credentials, endpoints, raw repository/ref values, and response bodies, and completion requires deployed positive, negative, tenant-isolation, and boundary evidence rather than fake or unavailable evidence.

### Story 3.13: Forgejo file mutation, commit, status, and failure behavior

**Requirements:** FR22, FR37, FR40, FR51

As an authorized workspace actor,
I want Forgejo file mutation, commit, and status operations implemented through the canonical provider port,
So that repository-backed work remains deterministic across supported Forgejo versions.

**Acceptance Criteria:**

**Given** a supported Forgejo version and an authorized lock-owning task
**When** add, change, remove, commit, or status behavior executes
**Then** the adapter enforces path/ref/C4 policy, preserves ordering and canonical metadata, and maps version-specific responses to the shared success, conflict, failure, and unknown-outcome model
**And** Story 3.13 owns the production-registered, provider-private Forgejo HTTP adapter implementation of the canonical mutation, explicit-commit, and read-only status seams; it consumes caller-supplied authoritative authorization, lock, ref-policy, idempotency, target, content, and reconciliation-budget evidence but does not persist or orchestrate those decisions
**And** Stories 12.3 and 12.4 own durable target/content state, executor and process-manager composition, reconciliation scheduling, provider-confirmed commit persistence, terminal task/projection state, and end-to-end workspace proof; Story 12.4 consumes rather than reimplements the adapter seam established here
**And** equivalent/conflicting replay, wrong-tenant denial, known failure, timeout/ambiguity, cancellation, file-size/type/path boundaries, and contract-drift behavior are proven without duplicate effects or secret/content leakage
**And** for this story, real deployed Forgejo composition means production registration resolves the canonical provider port to the concrete version-aware Forgejo HTTP adapter for mutation, commit, and status; production-registration plus hermetic real-adapter/transport evidence completes this adapter surface but is not successful outer workspace-task execution evidence, and mocks, fakes, NoOp, unavailable, or safe-empty results alone cannot satisfy it.

### Story 3.14: Complete asynchronous repository creation and binding

**Requirements:** FR18–FR19, FR39–FR40

As an authorized actor,
I want a requested repository creation or binding to reach a durable terminal folder state,
So that I can observe whether asynchronous provider work completed, failed, or requires reconciliation.

**Acceptance Criteria:**

**Given** Story 3.6 has emitted an authorized request, the applicable Story 3.10 or 3.12 provider behavior is accepted, and Story 12.4 supplies durable Git orchestration
**When** the worker subscribes, executes, persists, restarts, retries, or reconciles the process
**Then** the process advances through the canonical C6 lifecycle and records one terminal task/binding result with current retry eligibility and sanitized evidence
**And** equivalent replay causes no duplicate repository or binding, conflicting replay is rejected, known failure is terminal as defined, and unknown provider outcome is checked automatically within the governed budget before `reconciliation_required`
**And** deployed durable success, restart replay from an empty checkpoint, tenant isolation, denial, conflict, failure, timeout/unknown, and boundary evidence are required; no in-memory, NoOp, seed-only, unavailable, safe-empty, or fake-only proof counts as completion.

**Given** the manifest is regenerated
**When** Story 3.14 is scheduled
**Then** its prerequisite edges include Story 12.4 and accepted-terminal Stories 3.10 and 3.12
**And** its execution rank is strictly later than every unresolved prerequisite.

## Epic 4: Repository-Backed Workspace Task Lifecycle

Developers and AI agents can prepare, lock, modify, query, commit, and diagnose repository-backed workspaces with deterministic lifecycle, policy, reconciliation, and failure behavior.

**FRs:** FR24–FR35, FR37–FR46, FR55

**Dependency:** Positive durable completion consumes Epic 12 substrate; Epic 4 retains lifecycle and transition-evidence ownership.

_**Reconciled production-closure ownership (2026-08-04):** the workspace transition-evidence seam remains safely unavailable until Story 4.18 authors and deploys its EventStore-backed projection. Stories 4.19–4.21 own the durable prepare/lock, mutation/context, commit, conflict, and reconciliation proof. Story 11.10 owns EventStore admission/subscription seam adoption only and owns no product projection. Existing seed-backed and deterministic component evidence is preserved but is not production-completion evidence._

_**Course correction (2026-10-06):** Story 4.23 owns the canonical lock identity and C7 lock timing (AR-CURRENT-15, AR-AUTHZ-04) that Story 4.19 proves. Stories 4.18–4.21 record deployed evidence on the shared Story 11.15 lane rather than a private production-mode fixture._

### Story 4.1: Implement Folder aggregate state machine with C6 transition matrix

**Requirements:** FR45; AR-SPINE-03

As a domain developer,
I want the Folder aggregate to implement the C6 transition matrix,
So that every lifecycle command produces a defined transition or explicit rejection.

**Acceptance Criteria:**

**Given** the C6 matrix is documented
**When** folder commands are handled
**Then** valid transitions emit metadata-only events and invalid transitions reject with `state_transition_invalid`
**And** aggregate tests cover the historical state/event baseline without claiming the superseded C6 guard model is current.

**Given** PD11 supersedes the historical transition authority
**When** current lifecycle ownership is inspected
**Then** Story 4.22 owns the total `(state, event, guard)` correction and exact-digest reapproval
**And** Story 4.1 evidence remains historical rather than being rewritten as current approval.

### Story 4.2: Prepare workspace from a ready repository-backed folder

**Requirements:** FR24

As a developer or AI agent,
I want to prepare a workspace from a ready repository-backed folder,
So that file work starts from a known provider and branch/ref state.

**Acceptance Criteria:**

**Given** provider readiness, repository binding, branch/ref policy, and task context are valid
**When** `PrepareWorkspace` is accepted
**Then** workspace preparation starts idempotently and exposes status visibility
**And** `unknown_provider_outcome` is recorded before bounded automatic reconciliation checks begin
**And** `reconciliation_required` is used only after the governed automatic check/time budget is exhausted, never as a synonym for the initial ambiguous result.

### Story 4.3: Acquire task-scoped workspace lock

**Requirements:** FR25, FR27

As a developer or AI agent,
I want to acquire a task-scoped workspace lock,
So that concurrent work cannot create mixed writes or lost updates.

**Acceptance Criteria:**

**Given** a workspace is ready and no conflicting lock exists
**When** `AcquireWorkspaceLock` is accepted
**Then** folder state transitions `ready` to `locked`
**And** the durable lock identity is managed tenant plus canonical provider/repository identity plus normalized target ref, so aliases collide while folder/workspace/task IDs remain metadata.

**Given** a competing task targets the same serializing identity
**When** lock acquisition or mutation is attempted
**Then** it is deterministically denied before file, provider, repository, or commit effects
**And** authorized callers receive safe conflict/retry metadata plus one metadata-only audit record.

### Story 4.4: Inspect lock state and release the workspace lock

**Requirements:** FR26, FR28–FR29

As an authorized actor,
I want to inspect and release a workspace lock when policy allows,
So that completed or abandoned task ownership is visible and controlled.

**Acceptance Criteria:**

**Given** a lock exists
**When** lock state is inspected or release is requested
**Then** permitted lock metadata is returned and valid release changes state according to C6
**And** inspection reports only `unlocked`, `locked`, `expired`, `stale`, or `revoked`, separately from lifecycle and disposition.

**Given** the originating task presents lock-ownership proof and no changes remain staged
**When** release is retried with an unexpired equivalent idempotency key
**Then** one logical release result is preserved
**And** staged changes, non-owner/revoked access, or an expired key produce their canonical safe result without releasing the lock.

### Story 4.5: Enforce workspace path policy before file mutations

**Requirements:** FR33

As a developer or AI agent holding the workspace lock,
I want every file path normalized and validated before mutation,
So that no file operation can escape the workspace or create ambiguous provider-specific paths.

**Acceptance Criteria:**

**Given** a file mutation command is submitted
**When** path validation runs
**Then** traversal, absolute paths, mixed separators, reserved names, symlink escapes, Unicode ambiguity, and case collisions are rejected
**And** denials use `path_policy_denied` without unsafe path echoing.

### Story 4.6: Add and change files with inline and streamed content transport

**Requirements:** FR32, FR38

As a developer or AI agent holding the workspace lock,
I want to add or change files through bounded inline and streamed transports,
So that writes are deterministic, retry-safe, and aligned with D-9.

**Acceptance Criteria:**

**Given** path policy passes and the caller owns the lock
**When** add or change is submitted through inline or multipart transport
**Then** size, binary, and media limits are enforced before provider writes
**And** events record content hash, byte length, media type, task, operation, and correlation metadata without file contents.

### Story 4.7: Remove files with metadata-only events and provider-safe ordering

**Requirements:** FR32, FR38

As a developer or AI agent holding the workspace lock,
I want to remove files through the same policy pipeline as writes,
So that deletes are auditable, idempotent, and cannot bypass workspace or tenant boundaries.

**Acceptance Criteria:**

**Given** a delete request targets a permitted workspace-relative path
**When** `RemoveFile` is accepted
**Then** the provider-safe delete operation is ordered with the task changes
**And** emitted events remain metadata-only and idempotent.

### Story 4.8: Query file context with policy boundaries

**Requirements:** FR34–FR35

As a developer or AI agent,
I want file tree, metadata, search, glob, bounded range-read, and extension-safe semantic context-query behavior,
So that task context is useful without unbounded scans, stale derived-index authority, or secret exposure.

**Acceptance Criteria:**

**Given** the actor has context-query permission
**When** a context query runs
**Then** tenant access, folder ACL, path policy, sensitivity classification, binary/large-file policy, cancellation, authoritative-content-source rules, and C4 limits are enforced before execution: at most 100 requested paths, 2,000 tree entries, 500 search/glob results, 262,144 bytes per bounded range, 1,048,576 serialized aggregate bytes, and 2 seconds of server execution
**And** denied queries produce metadata-only audit evidence
**And** any semantic/RAG retrieval backend, including Hexalith.Memories, is invoked only after Folders authorization and policy checks pass
**And** tree, metadata, range, glob, and search families return their canonical result/error and truncation semantics independently, and derived semantic indexes are never authoritative for tenant access, folder ACL, file truth, workspace state, or audit truth.

### Story 4.9: Inspect workspace and projection currency

**Requirements:** FR31, FR39, FR45–FR46

As an authorized actor,
I want to inspect workspace, lock, dirty state, last commit, failed operation, and projection currency,
So that callers and operators have one trustworthy status answer.

**Acceptance Criteria:**

**Given** lifecycle events have been emitted
**When** workspace status is requested
**Then** canonical state, lock metadata, dirty evidence, last commit, last failure, and freshness metadata are returned
**And** stale or unavailable read-model state is classified explicitly.

### Story 4.10: Surface workspace cleanup status without repair automation

**Requirements:** FR30; NFR60–NFR64

As an operator or developer,
I want cleanup status visible after completed, failed, interrupted, or abandoned tasks,
So that working-copy state is understandable without MVP repair controls.

**Acceptance Criteria:**

**Given** a task lifecycle has cleanup implications
**When** cleanup status is queried
**Then** pending, retrying, completed, or failed cleanup is visible with reason, retryability, timestamp, disposition, and correlation ID
**And** no repair, discard, takeover, or hidden mutation action is exposed.

**Given** task-terminal closure and no active task
**When** destructive working-copy cleanup eligibility is evaluated
**Then** a fresh P7D cleanup window starts independently of any recovery deadline and is cancelled by legitimate resume
**And** dirty, unknown-provider-outcome, reconciliation-required, legal-hold, or nonterminal work is not deleted.

### Story 4.11: Propagate idempotency keys, correlation, and task IDs

**Requirements:** FR3, FR41–FR42

As a caller,
I want mutating lifecycle commands to require idempotency and propagate correlation and task IDs,
So that retries never duplicate events, provider writes, file changes, repositories, or commits.

**Acceptance Criteria:**

**Given** a mutating lifecycle command is submitted
**When** idempotency validation runs
**Then** same key plus equivalent payload returns the same logical result and conflicting payload returns idempotency conflict
**And** correlation and task IDs propagate to events, projections, audit, logs, and traces.

### Story 4.12: Commit workspace changes with unknown-outcome reconciliation

**Requirements:** FR37–FR38, FR40

As a developer or AI agent,
I want to commit workspace changes with task, actor, author, branch/ref, commit message, changed-path, operation, and correlation metadata,
So that repository-backed work reaches a clean committed state or an inspectable failure state.

**Acceptance Criteria:**

**Given** changes are staged and the caller owns the lock
**When** `CommitWorkspace` is accepted
**Then** successful commit records commit reference and transitions to `committed`
**And** ambiguous provider response transitions to `unknown_provider_outcome` and schedules no more than five read-only evidence checks within 15 minutes without silent mutation retry.

**Given** bounded checks are exhausted or return conflicting evidence
**When** the provider outcome remains unconfirmed
**Then** the workspace transitions to `reconciliation_required`
**And** blind retry, lock takeover, and cleanup remain prohibited.

### Story 4.13: Surface canonical errors and operational evidence after failure

**Requirements:** FR43–FR44, FR46

As a caller using REST, SDK, CLI, or MCP,
I want failures reported through the canonical error taxonomy and workspace states,
So that final state, retry eligibility, and client action are explainable.

**Acceptance Criteria:**

**Given** provider readiness, repository binding, workspace preparation, lock acquisition or release, file mutation, context query, commit, cleanup-status, read-model freshness, or authorization evaluation returns a failure
**When** the response is produced
**Then** it includes final state per C6, retry eligibility, retry-after hint when known, correlation ID, operation ID where available, task ID where applicable, sanitized reason category, client action, and metadata-only supporting details
**And** audit/projection consumers receive the required evidence fields without changing the canonical error shape.

### Story 4.14: Emit metadata-only audit and observability

**Requirements:** FR10, FR39, FR55; NFR52–NFR54

As an operator and audit reviewer,
I want lifecycle operations to emit metadata-only audit, traces, metrics, and structured logs,
So that incidents can be reconstructed without exposing file contents or secrets.

**Acceptance Criteria:**

**Given** any successful, denied, failed, retried, duplicate, lock, file, commit, provider-readiness, or state-transition operation occurs
**When** audit and observability records are emitted
**Then** tenant, actor, task, operation, correlation, folder, provider, timestamp, result, duration, state transition, and sanitized error category are recorded
**And** file contents, diffs, tokens, credentials, and secrets are excluded.

### Story 4.15: Validate lifecycle replay and projection determinism

**Requirements:** NFR53, NFR56–NFR59

As a maintainer,
I want replay and projection determinism tests for the canonical lifecycle,
So that aggregate state and read models can be rebuilt consistently from durable events.

**Acceptance Criteria:**

**Given** canonical lifecycle event streams exist
**When** replay and projection tests run
**Then** aggregate state and read models rebuild to equivalent deterministic state
**And** nondeterministic freshness fields are explicitly excluded from determinism assertions.

### Story 4.16: Validate lifecycle security boundaries

**Requirements:** FR9, FR55; NFR1–NFR12

_**Disposition:** Historical batch. Preserve its completed evidence and do not reactivate this umbrella; new durable mutation/context gaps belong to Story 4.20._

As a maintainer,
I want sentinel-redaction, path-security, encoding-equivalence, and cross-tenant isolation tests for the lifecycle,
So that secret safety, path safety, encoding stability, and tenant isolation are checked mechanically.

**Acceptance Criteria:**

**Given** lifecycle operations and fixtures exist
**When** security boundary tests run
**Then** sentinel, path, encoding, and cross-tenant negative cases fail on any leak or unsafe acceptance
**And** parallel tenant/task scenarios prove lock contention, stale-lock behavior, interrupted lifecycle attempts, and cross-tenant identifiers cannot leak or mutate another tenant's workspace
**And** denied operations produce safe error shapes and metadata-only audit evidence.

### Story 4.17: Seed lifecycle capacity test harness

**Requirements:** NFR25–NFR41

As a maintainer,
I want the NBomber lifecycle capacity harness seeded with prepare, lock, mutate, and commit scenarios,
So that lifecycle scenarios capture capacity dimensions early and provide reusable evidence for release calibration.

**Acceptance Criteria:**

**Given** the lifecycle operations are available
**When** capacity harness scaffolding runs
**Then** parameterized scenarios exist without final production thresholds
**And** the harness records enough dimensions for tenant, folder, workspace, task, and operation concurrency calibration.

### Story 4.18: EventStore-backed workspace transition-evidence projection

**Requirements:** FR31, FR39, FR45–FR46; NFR56–NFR57

As an authorized caller,
I want transition evidence populated from durable workspace events,
So that lifecycle decisions can be inspected after restart without a seed-only read model.

**Acceptance Criteria:**

**Given** Stories 12.1–12.2 supply durable ordered events/projection substrate, Story 4.22 supplies the reapproved total guarded lifecycle model, and Story 11.15 supplies the DCP-capable verification lane
**When** the deployed Server registers the EventStore-backed transition-evidence projector and replays from an empty checkpoint
**Then** C6 transitions, task/operation identity, timestamps, retry eligibility, failure/reconciliation metadata, and freshness are rebuilt deterministically and survive host restart
**And** correct-tenant reads return populated metadata while wrong-tenant, unauthorized, stale, corrupt, and unavailable paths return safe canonical results without existence or sensitive-data leakage
**And** real deployed population, restart replay, tenant isolation, denial, conflict, failure, timeout/unknown, and boundary evidence are required; the in-memory/seed/unavailable default is retained only as honest degraded behavior and cannot prove completion.

### Story 4.19: Prove durable workspace prepare and lock lifecycle

**Requirements:** FR24–FR29, FR31

As a developer or AI agent,
I want prepare and lock behavior proven through the durable production path,
So that workspace ownership survives restart and prevents colliding writers.

**Acceptance Criteria:**

**Given** Stories 4.18, 12.1–12.3, 12.6, 4.22, and 4.23 provide transition evidence, durable state/content/idempotency, the reapproved C6 guarded lifecycle, and the canonical lock identity with C7 timing, and Story 11.15 supplies the DCP-capable verification lane
**When** prepare, acquire, inspect, release, expiry, stale, and revocation paths execute through REST → gateway → processor → authorization gate → EventStore/projection
**Then** the exact lock vocabulary `unlocked`, `locked`, `expired`, `stale`, `revoked` and the canonical tenant + repository + normalized-ref serialization identity are preserved across restart and empty-checkpoint replay
**And** positive behavior plus wrong-tenant/unauthorized denial, alias collision, equivalent/conflicting replay, known failure, timeout/unknown outcome, expiry boundary, terminal status, retry eligibility, and metadata-only audit are proven without a mocked gateway
**And** NoOp, in-memory, seed-only, unavailable, safe-empty, or fake-only evidence cannot satisfy completion.

### Story 4.20: Prove durable file mutation and bounded-context lifecycle

**Requirements:** FR32–FR35, FR38, FR46

As a developer or AI agent,
I want file mutations and bounded context queries proven against authoritative durable content,
So that safe repository work remains correct across restart and every context-query family.

**Acceptance Criteria:**

**Given** Stories 4.18, 12.1–12.3, 12.6, 12.7, and 1.17 provide transition evidence, durable state/content/idempotency, the confidential boundary, and v2 authorization; Story 11.15 supplies the DCP-capable verification lane; OQ2 file-policy `1.1.0` plus reapproved OQ3 are active; and the caller has current tenant/folder authority
**When** add/change/remove and tree/metadata/range/glob/search behavior runs through the real deployed production path
**Then** mutation ordering, all-mutation idempotency, lock ownership, path policy, cancellation, content authority, task/projection state, and replay survive restart without duplicate effects
**And** C4 enforces 100 requested paths, 2,000 tree entries, 500 search/glob results, 262,144 bytes per range, 1,048,576 aggregate bytes, and 2 seconds; each query family proves canonical success, truncation, denial, limit, unavailable, and cancellation semantics independently
**And** wrong-tenant denial, conflict, known failure, timeout/unknown, boundary, metadata-only audit, and sensitive-content exclusion are attached, and no fake, NoOp, seed, unavailable, or safe-empty evidence alone counts as completion.

### Story 4.21: Prove real commit, retry, conflict, and unknown-outcome reconciliation

**Requirements:** FR37–FR40, FR46

As a developer or AI agent,
I want commits and ambiguous outcomes proven through the real durable Git path,
So that a task reaches one trustworthy terminal or recovery state without duplicate commits.

**Acceptance Criteria:**

**Given** Story 12.4 plus Stories 4.19, 4.20, and 4.22 provide the real Git path, durable lifecycle proof, and governing guarded transition model, and Story 11.15 supplies the DCP-capable verification lane
**When** an authorized lock owner commits, retries an equivalent request, submits a conflicting request, encounters a known failure, or receives an ambiguous post-dispatch result
**Then** exactly one eligible commit occurs, durable commit evidence and terminal task/projection state survive restart, and `unknown_provider_outcome` runs bounded automatic reconciliation before any `reconciliation_required` state
**And** deployed success, denial, wrong-tenant access, replay/conflict, provider failure, timeout/unknown outcome, reconciliation-budget boundary, metadata-only audit, and sensitive-data exclusion are proven end to end
**And** mocks, NoOp executors, in-memory state, seed records, unavailable/safe-empty paths, or fake Git evidence alone cannot support completion.

### Story 4.22: Implement the PD11 Guard-Discriminated Lifecycle

**Requirements:** FR13, FR24, FR29–FR31, FR37, FR40, FR45–FR46; AR-CURRENT-13–AR-CURRENT-14

As a workspace actor and operator,
I want every lifecycle transition and cleanup decision governed by the approved PD11 model,
So that retryable failures, authorization loss, resume, and deletion cannot discard or misclassify staged work.

**Acceptance Criteria:**

**Given** the PD11 target model and approval-pending C3/C6 artifacts
**When** `FolderStateTransitions` and its generated/reference documentation are updated
**Then** every allowed transition is keyed by the complete `(state, event, guard)` triple
**And** every unlisted triple or unlisted branch of a known state/event pair rejects with `state_transition_invalid` rather than falling through.

**Given** the five guard-discriminated state/event pairs approved by A7
**When** confirmed commit/refusal, retryable/non-retryable commit failure, restored readiness, originating-task resume, or the inclusive C7 stale boundary is evaluated
**Then** each guarded branch selects only its approved target and every omitted sibling branch rejects explicitly
**And** `LockLeaseBecameStale` is the only event that moves an expired lock to stale.

**Given** a retryable commit failure or loss of current authorization while changes are staged
**When** the transition is evaluated
**Then** staged authoritative work is preserved in the canonical dirty/recovery state
**And** no cleanup, silent reset, auto-commit, or ownership transfer occurs.

**Given** staged dirty work exists
**When** a task attempts to resume it
**Then** only the originating task under fresh current authority and valid lock/reconciliation rules can resume
**And** unrelated, revoked, cross-tenant, or locator-only callers receive the safe non-disclosing result.

**Given** a dirty workspace has no staged changes and reaches the approved C7 stale boundary
**When** the guarded stale transition executes
**Then** it returns to `ready` with metadata-only transition evidence
**And** operator discard, retry-success, and mark-failed commands remain explicitly unsupported post-MVP paths.

**Given** recovery and destructive cleanup clocks are evaluated
**When** a recovery deadline expires
**Then** expiry may block restoration but never authorizes deletion
**And** cleanup requires terminal task closure, no active task, a fresh P7D window, no legal hold, and cancellation on legitimate resume.

**Given** staged work enters recovery or cleanup
**When** durable lifecycle state is recorded
**Then** it includes `stagedByTaskId`, `stagedByPrincipal`, `stagedRecoveryStartedAt`, `stagedRecoveryDeadline`, `stagedCleanupStartedAt`, and `stagedCleanupNotBefore`
**And** task binding is resolved by the server rather than accepted from a raw caller locator.

**Given** an unconfirmed external side effect
**When** bounded provider confirmation runs
**Then** `unknown_provider_outcome` is `auto-recovering` for at most five read-only checks within fifteen minutes and becomes `reconciliation_required`/`awaiting-human` only when those checks cannot establish the result
**And** `OperatorDiscardRequested`, `OperatorRetrySucceeded`, and `OperatorMarkedFailed` are absent from the published MVP enum and active diagram, reject without state change, and are covered by negative tests.

**Given** Story 1.17 is accepted and A7/A7b approve the exact C6/C3 correction digests
**When** lifecycle code, tests, diagrams, UI disposition mapping, and retention artifacts are validated
**Then** they express one model with coverage for every state/event/guard branch and cleanup boundary
**And** the generated v2 enum, C6 mapping, lifecycle diagram, code, UI disposition mapping, and tests remain in lockstep
**And** Story 4.22 is scheduled after Story 1.17 and the required decisions, with a strictly later execution rank.

**Execution model:** Story 4.22 is an architecture-mandated governed acceptance aggregate. Each slice is independently reviewable and testable; the parent closes only after the approved C3/C6 digests and every slice agree.

**Single-session slices:**

- `4.22-A` — Implement the total `(state, event, guard)` transition table and default rejection.
- `4.22-B` — Implement staged-work preservation, originating-task resume, and authorization-loss behavior.
- `4.22-C` — Implement the independent recovery and cleanup clocks, legal-hold checks, and resume cancellation.
- `4.22-D` — Align lifecycle diagrams, UI disposition mapping, and metadata-only transition evidence.
- `4.22-E` — Add exhaustive guard-branch, retry, stale-boundary, deletion-negative, and digest-conformance tests.

### Story 4.23: Enforce canonical lock identity and C7 lock timing

**Requirements:** FR25, FR27–FR28; NFR7, NFR21; AR-CURRENT-15, AR-AUTHZ-04

As a developer or AI agent holding a workspace lock,
I want writers serialized on the canonical repository target and my lease governed by the approved C7 timing,
So that aliased folders cannot write the same remote ref concurrently and no lock outlives its holder's authority.

**Acceptance Criteria:**

**Given** two folders, workspaces, or bindings in one managed tenant resolve to the same canonical provider/repository identity and normalized target ref, directly or through an alias
**When** a second task acquires a lock or mutates while the first lock instance is `locked`, `expired`, or `stale`
**Then** it receives the canonical lock-conflict result before any file, provider, repository, or commit effect, with one metadata-only audit record and no takeover
**And** the serializing identity is managed tenant plus canonical provider/repository identity plus normalized target-ref token; folder, workspace, and task IDs are lock metadata only, and an identical target in another tenant never collides.

**Given** folders on the same target are separate aggregate streams
**When** the serializing identity is enforced
**Then** one tenant-scoped durable lock-identity record, written only through EventStore, holds the active instance, owner task, lease, and fencing information across folders, restart, and supported replicas
**And** lock-instance IDs and ownership proofs may keep instance metadata, but collision is decided only by the serializing identity, never by a folder-scoped lock ID.

**Given** a repository binding
**When** its serializing identity is derived
**Then** the binding durably carries the canonical provider/repository identity through a versioned event payload under the Story 12.1 event-evolution rules, and confidential repository or ref values enter the identity only as the Story 12.7 canonical token
**And** a binding without a durable canonical identity fails closed with a canonical result instead of acquiring a lock under a weaker identity.

**Given** the approved C7 `1.0.0` profile (30-second renewal, 15-second revalidation, 60-second revocation effect, 60-second expired-to-stale) and any tenant override
**When** the effective profile is resolved
**Then** an override may only lower a value to a positive whole number of seconds, and a zero, negative, larger, or incomplete override never becomes active
**And** the effective expired-to-stale threshold is the value Story 4.22's `LockLeaseBecameStale` transition consumes; this story adds no other stale path.

**Given** the owning task holds a `locked` lease
**When** it calls the v2 `RenewWorkspaceLock` mutation with its task identity, ownership proof, and an idempotency key under fresh authorization
**Then** renewal is due at `now >= renewalAnchorAt + effective interval`, a successful renewal moves the anchor to its own `effectiveAt` and durably records the new expiry, and expiry takes precedence: no lease is renewed at or after `expiresAt`, and a lease shorter than the effective interval keeps its requested expiry
**And** a non-owner, wrong-tenant, locator-only, stale-authority, or revoked caller receives the canonical safe result with no lease change.

**Given** renewal is a new Contract Spine operation
**When** it is added
**Then** it exists only in the v2 spine, is added after Story 1.17 closes, and is regenerated in lockstep with the server, SDK, previous-spine fingerprints, C13 cells, parity oracle, OQ3 v2 authorization-matrix row, Story 12.6 admission descriptor, and the `Hexalith.McpCli` operation inventory
**And** it inherits v2 exposure gating: it is unreachable while v2 exposure is unauthorized, with no v1 route, unversioned route, or flag-gated exception.

**Given** a held lock
**When** 15 seconds have passed since the last successful authorization validation, or a renewal or mutation is requested
**Then** current tenant, folder ACL, delegated-actor, binding, and credential authority is revalidated, and stale, unavailable, or unknown authority fails closed for renewal and protected work
**And** after an authoritative revocation the instance is `revoked` no later than `revocationEffectiveAt + 60 seconds`, measured from the upstream timestamp rather than local receipt; later protected work is denied before any side effect, and the instance never reactivates, so recovery creates a new instance under the unchanged identity
**And** the revocation reaches Story 4.22's authorization-loss branch, so staged work is preserved rather than released or discarded.

**Given** Stories 4.3 and 2.4 are done but never produced the canonical identity or the `revoked` state
**When** their evidence is read
**Then** it remains historical component evidence and this story owns the runtime behavior
**And** Story 4.19 owns the end-to-end deployed prepare/lock lifecycle proof.

**Given** completion is evaluated
**When** evidence is attached
**Then** inclusive boundary tests cover the renewal-due, expiry, stale, revalidation, and revocation-SLO instants; alias collision, cross-tenant non-collision, multi-replica identity races, restart, and empty-checkpoint replay are proven against durable state; and renewal and revalidation are proven on the Story 11.15 lane
**And** audit, telemetry, and diagnostics stay metadata-only, with no ownership proof, raw repository or ref, or confidential cleartext, and NoOp, in-memory, seed, unavailable, safe-empty, mocked-gateway, or fake-only evidence cannot satisfy completion.

**Given** the execution manifest
**When** Story 4.23 is scheduled
**Then** it follows Stories 1.17, 4.22, 12.1, 12.2, 12.6, 12.7, and 11.15 plus accepted OQ1 (C7 `1.0.0`) and precedes Story 4.19
**And** every dependency uses a strictly lower rank unless it is accepted terminal with evidence.

**Execution model:** Story 4.23 owns AR-CURRENT-15 and AR-AUTHZ-04. Each slice is independently reviewable and testable; the parent closes only when every slice and the deployed renewal evidence agree.

**Single-session slices:**

- `4.23-A` — Carry the canonical provider/repository identity on bindings and derive the tenant-keyed serializing token.
- `4.23-B` — Enforce the durable lock-identity record, alias collision, and fencing across folders and replicas.
- `4.23-C` — Resolve the effective C7 profile and implement owner-only renewal through the v2 `RenewWorkspaceLock` operation.
- `4.23-D` — Implement 15-second revalidation and the revocation producer within the 60-second SLO.
- `4.23-E` — Prove boundary timing, collision, replay, multi-replica, metadata-only, and lane evidence.

## Epic 5: Cross-Surface Workflow Parity

API, SDK, CLI, and MCP users can run the same canonical lifecycle with equivalent operation identity, errors, idempotency, audit behavior, authorization outcomes, terminal states, and mixed-surface handoff.

Parity is verified through generated oracle rows and shared conformance tests reused across surfaces, not by manual comparison of independently implemented behavior.

**McpCli target (2026-11-10).** CLI and MCP users reach Folders through the `Hexalith.McpCli` heads.

- **Stories 5.12–5.14** build the Folders side of enrollment: decorated Contracts, Gateway admission and authorization, and Gateway query handlers.
- **Stories 5.8–5.11** prove the enrolled lifecycle through both McpCli heads.
- **Story 5.15** retires `Hexalith.Folders.Cli` and `Hexalith.Folders.Mcp`.

Evidence from the legacy binaries never satisfies a story in this epic after 2026-11-10.

**FRs:** FR41–FR44, FR47–FR51

### Story 5.1: Ship SDK convenience helpers, samples, and quickstart

**Requirements:** FR50

As an SDK consumer,
I want ergonomic helpers, samples, and quickstart material,
So that I can use the canonical lifecycle without learning internal transport details.

**Acceptance Criteria:**

**Given** the v2 generated SDK methods exist
**When** helpers and samples are added
**Then** upload convenience, idempotency guidance, correlation/task ID handling, and a local AppHost sample are documented
**And** helpers do not introduce lifecycle semantics absent from the v2 Contract Spine or target historical v1.

### Story 5.2: CLI tenant, folder, provider-readiness, and binding commands

**Requirements:** FR48

As a CLI user,
I want commands for tenant, folder, provider readiness, repository binding, and branch/ref policy workflows,
So that command-line control-plane use behaves like SDK and REST use.

**Acceptance Criteria:**

**Given** the SDK client is available
**When** CLI control-plane commands are implemented
**Then** tenant, folder, provider-readiness, repository-binding, and branch/ref-policy commands wrap SDK behavior
**And** pre-SDK errors, idempotency-key sourcing, correlation sourcing, v2 safe-denial/authority-unavailable projection, and exit codes follow the Adapter Parity Contract.

### Story 5.3: MCP tenant, folder, provider-readiness, and binding tools/resources

**Requirements:** FR49

As an MCP client,
I want tools and resources for tenant, folder, provider readiness, repository binding, and branch/ref policy workflows,
So that AI tools can use the control-plane slice without direct filesystem or provider ownership.

**Acceptance Criteria:**

**Given** the SDK client is available
**When** MCP control-plane tools and resources are implemented
**Then** one tool per tenant, folder, readiness, binding, or policy command/query is available where appropriate
**And** failures map to the v2 canonical MCP failure-kind set with correlation ID, code, visibility, retryability, and client action, with no protected `not_found` mapping.

### Story 5.4: Consume parity oracle in CLI and MCP tests

**Requirements:** FR48–FR49, FR51; AR-PARITY-01

As a maintainer,
I want CLI and MCP tests to consume behavioral-parity oracle columns,
So that adapter behavior cannot drift from the canonical contract.

**Acceptance Criteria:**

**Given** `parity-contract.yaml` exists
**When** CLI and MCP tests run
**Then** behavioral-parity columns drive assertions for pre-SDK errors, key sourcing, correlation sourcing, exit codes, and failure kinds
**And** shared conformance scenarios are reused across CLI and MCP where behavior should match
**And** missing rows or unsupported categories fail tests.

### Story 5.5: Validate golden lifecycle parity across REST and SDK

**Requirements:** FR47, FR50–FR51

As a stakeholder validating one canonical workflow contract,
I want the golden lifecycle scenario executed through REST and SDK,
So that transport parity is proven before CLI and MCP adapter behavior is layered on.

**Acceptance Criteria:**

**Given** v2 REST endpoints and the v2 SDK client are available
**When** the golden lifecycle scenario runs through both surfaces
**Then** operation identity, authorization, errors, idempotency, audit metadata, correlation, and terminal states match oracle expectations
**And** shared conformance fixtures cover the canonical flow of provider readiness, repository binding, prepare, lock, file change, commit, context query, status, and audit inspection
**And** every mutation proves replay/conflict/expiry behavior, every read proves idempotency-key rejection before source access, and any transport drift fails loudly.

### Story 5.6: Validate behavioral parity across CLI and MCP

**Requirements:** FR48–FR49, FR51

As a stakeholder validating adapter behavior,
I want CLI and MCP behavior tested against the same canonical lifecycle rules,
So that adapter-specific UX does not change product semantics.

**Acceptance Criteria:**

**Given** CLI and MCP surfaces wrap the SDK
**When** behavioral parity tests run
**Then** credential sourcing, usage errors, idempotency-key sourcing, correlation defaults, CLI exit codes, and MCP failure kinds match the Adapter Parity Contract
**And** adapters preserve canonical names, state language, evidence fields, and error categories.

### Story 5.7: Validate mixed-surface handoff scenario

**Requirements:** FR47–FR51

As an automation developer,
I want one task lifecycle to move between REST, SDK, CLI, and MCP using the same IDs,
So that real integrations can hand off work without losing state or auditability.

**Acceptance Criteria:**

**Given** all four surfaces are available
**When** provider readiness, create/bind, prepare, lock, write, query, commit, status, and release are split across surfaces
**Then** task ID, correlation ID, operation IDs, audit records, and terminal state remain coherent
**And** any surface-specific drift in idempotency replay or error category fails the scenario.

### Story 5.8: Enroll workspace preparation and lock lifecycle through McpCli

**Requirements:** FR41–FR44, FR48, FR49, FR51

As a CLI user or AI agent using `Hexalith.McpCli`,
I want to prepare a workspace and inspect, acquire, and release its task-scoped lock through either McpCli head,
So that scripted and agent work uses the same durable lifecycle and lock semantics as REST and SDK.

**Acceptance Criteria:**

**Given** Story 4.19's durable prepare/lock path is deployed, McpCli has enrolled the Folders Contracts (EXT-MCPCLI-FOLDERS-ENROLLMENT), and the caller has current tenant/folder authorization
**When** `folders.prepare-workspace`, `folders.lock-workspace`, `folders.release-workspace-lock` and the workspace lock, status, retry-eligibility, transition-evidence and cleanup-status queries run through the McpCli CLI and MCP heads
**Then** operation identity, exact lock states, C6 lifecycle, idempotency, canonical category/code/retryable/clientAction, and metadata-only output match the C13 oracle and the REST/SDK results for the same inputs
**And** success, denial/wrong-tenant, equivalent/conflicting replay, lock collision/expiry, failure, timeout/unknown, and input boundaries are verified against real deployed composition with asserted state-store end-state
**And** fake, seed-only, unavailable, safe-empty, in-memory, or legacy Folders CLI/MCP behavior cannot prove completion.

### Story 5.9: Enroll file, context, commit, status, error, and audit operations through McpCli

**Requirements:** FR41–FR44, FR48, FR49, FR51

As a CLI user or AI agent using `Hexalith.McpCli`,
I want to mutate files, query bounded context, commit, inspect status, and review safe audit evidence through either McpCli head,
So that the complete agent workflow keeps canonical behavior and security without a Folders-specific tool.

**Acceptance Criteria:**

**Given** Stories 4.20, 4.21, and 12.6 production paths are available and McpCli has enrolled the Folders Contracts
**When** `folders.mutate-files`, `folders.commit-workspace`, and the context, commit-evidence, provider-outcome, reconciliation, task-status and audit queries run through both McpCli heads
**Then** C4 bounds, lock and all-mutation idempotency rules, canonical errors, terminal/recovery states, retry eligibility, metadata-only output, and parity-oracle semantics are preserved without exposing content or secrets outside authorized response rules
**And** inline content up to the inclusive 262144-byte decoded boundary is proven. Larger content uses the staging contract approved by McpCli Story 5.2, or stays an inventory `defer` with a product-approved C13 declaration.
**And** deployed success plus denial, conflict, provider failure, timeout/unknown reconciliation, cancellation/size/path boundaries, tenant isolation, and metadata-only audit are proven
**And** NoOp, mock-only, seed, unavailable, safe-empty, fake, or legacy Folders CLI/MCP evidence cannot satisfy completion.

### Story 5.10: Enroll tenant, folder, ACL, provider-readiness, and binding operations through McpCli

**Requirements:** FR48, FR49, FR51

As an operator or AI agent using `Hexalith.McpCli`,
I want to create, bind, archive, and inspect folders, manage folder ACL entries, and configure and check provider bindings and branch policy through either McpCli head,
So that setup work needs no Folders-specific tool.

**Acceptance Criteria:**

**Given** the durable folder repository (Story 12.1) is deployed and McpCli has enrolled the Folders Contracts
**When** the create-folder, create-repository-backed-folder, bind-repository, archive-folder, grant/revoke-folder-access, configure-provider-binding and configure-branch-ref-policy operations and their read queries run through both McpCli heads
**Then** results, canonical errors, idempotency, and metadata-only output match the C13 oracle and REST/SDK for the same inputs, and grant and revoke stay distinct operations (inventory V08)
**And** provider binding accepts only credential references, never raw secrets. It preserves reserved `ProviderBindingActorId` routing and tenant/namespace separation, and authorizes before any provider egress (inventory G1/C05, G6).
**And** cross-tenant, unauthorized, revoked, and replayed requests fail closed with zero mutation, proven by persisted state-store end-state.

### Story 5.11: Prove four-surface parity and mixed-surface handoff through McpCli

**Requirements:** FR47–FR51

As a release owner,
I want the C13 oracle to report zero material deltas across REST, SDK, and both McpCli heads, and a task handed between REST and McpCli to keep one identity,
So that the four-surface MVP claim rests on McpCli evidence alone.

**Acceptance Criteria:**

**Given** Stories 5.8–5.10 are done
**When** the C13 conformance suite and the SM1 calibration scenarios run for GitHub and Forgejo
**Then** every core-lifecycle and tenant-administration cell passes on REST, SDK, McpCli CLI, and McpCli MCP, and every other cell carries an inventory `withdraw` or `defer` plus a product-approved C13 declaration
**And** a task started through REST or SDK and continued through either McpCli head, or the reverse, keeps the same task identity, lock ownership, idempotency outcomes, and audit trail (UJ7)
**And** the evidence binds the exact McpCli version, Folders Contracts package version, Catalog digest, environment, and vectors by hash. It passes the secret scan, and the Folders owner approves it as input to McpCli's Folders retirement gate.
**And** legacy Folders CLI/MCP results are not counted.

### Story 5.12: Declare Folders operations in decorated McpCli Contracts

**Requirements:** FR48, FR49 (enabler); architecture A-12; McpCli Folders inventory G1

As a Folders Contracts maintainer,
I want each owner-approved Folders operation declared as a decorated public Command or Query type in `Hexalith.Folders.Contracts`,
So that McpCli can discover and validate Folders operations without importing Folders code or adding an adapter.

**Acceptance Criteria:**

**Given** the McpCli Folders inventory 1.0.0 candidates C01–C13 and Q01–Q35 and the v2 Contract Spine (Story 1.17)
**When** the Folders owner records agent eligibility for each candidate
**Then** each eligible candidate has exactly one decorated public type, one type per file, under `Hexalith.Folders.Contracts.Commands` or `.Queries`. Each type has a nonblank description, `Domain = "folders"`, aggregate routing, and `[HexalithIdentifier]` properties.
**And** the eligibility decisions and every accepted behavior loss are recorded as the Folders owner's input to McpCli Story 5.8. The losses to decide are V04 local-file input, V07 `--allow-auto-key`, V09 credential precedence, and the R01/R02 resources.

**Given** `[assembly: HexalithModule("folders", …)]`
**When** its identifier kind is chosen
**Then** existing folder, workspace, task, and provider-binding identifiers are proven to round-trip under it with no silent conversion, and any format it cannot accept is a named gap.

**Given** each decorated Command
**When** its wire type is resolved
**Then** it maps explicitly to the existing `Hexalith.Folders.Commands.*` wire name, never a derived `Contracts.Commands.*` name, and a test pins every mapping.

**Given** a Release build with TreatWarningsAsErrors
**When** the Contracts project builds and packs
**Then** `Hexalith.McpCli.Abstractions` (versionless, Builds `HexalithMcpCliVersion`) is its only package reference, MCPCLI001 reports nothing, and the packed Contracts closure passes McpCli's AD-15 package/closure gate
**And** a drift gate fails when a decorated type's fields, required flags, or bounds diverge from the Contract Spine operation it maps to
**And** no Folders CLI, MCP host, or McpCli adapter code is added.

### Story 5.13: Admit and authorize Gateway-dispatched Folders commands

**Requirements:** FR48, FR49 (enabler); architecture A-9, A-12; McpCli Folders inventory G2, G3, V03, V07, V08; decision record `docs/contract/mcpcli-folders-operation-declarations.md`

As a Folders security maintainer,
I want commands that reach the domain service through the EventStore Gateway from McpCli to pass the same admission and authorization as REST,
So that McpCli callers cannot reach data or effects that REST would deny.

**Acceptance Criteria:**

**Given** McpCli envelopes carrying canonical uppercase ULID message and correlation IDs
**When** `/process` admits a decorated Folders command
**Then** admission accepts them without lowercasing aggregate IDs or weakening McpCli rules, and keeps the caller idempotency key independent of the generated message ID
**And** replay, changed-input conflict, expiry, and task association behave exactly as A-9 specifies, through admission and persisted effects.

**Given** any of the 13 decorated Folders Commands (`C01` `ArchiveFolder` through `C13` `RevokeFolderAccess`) declared in `docs/contract/mcpcli-folders-operation-declarations.md`
**When** admission prepares the command for `/process`
**Then** every Command payload is translated to its target existing domain payload per the `command-payload-translation` table in `docs/contract/mcpcli-folders-operation-declarations.md` rather than forwarded unchanged under the decorated v2 shape, keeping caller idempotency and task context distinct from generated message identity and separating routing/key members
**And** admission supplies each domain payload's required `requestSchemaVersion` schema discriminator at the domain-accepted value, including root and nested `BranchRefPolicyPayload` discriminators on `C02` and `C07` (E1), derives the reserved `ProviderBindingActorId` on `C05` while rejecting an actor equal to the tenant or any tenant/namespace alias before state access (E5), preserves `payload.FolderId == envelope.AggregateId` on `C06` (E4), resolves required root `RepositoryBindingId` and `CredentialScopeClass` on `C07`, and translates `C10` batch file mutations into `FileMutationPayload` evidence without forwarding the batch unchanged
**And** on `C10` `MutateFiles`, admission enforces conditional inline file transport and add/change/remove combinations, duplicate path/operation detection, and the cross-field decoded byte limit (`<= 262144` bytes inline inclusive; `262145..1048576` deferred pending McpCli 5.2 staging; `> 1048576` rejected as invalid) per `docs/contract/mcpcli-folders-operation-declarations.md`
**And** admission rejects explicit JSON `null` on optional nullable CLR properties other than `FileMutationRequest.byteLength`, while preserving omission semantics when optional properties are absent, per `docs/contract/mcpcli-folders-operation-declarations.md`
**And** on `C03` `CommitWorkspace`, admission enforces `CommitWorkspaceRequest.auditMetadataKeys` uniqueness (`uniqueItems: true`) and rejects duplicate audit metadata keys before execution.

**Given** `C08` `GrantFolderAccess` or `C13` `RevokeFolderAccess` reaching the Gateway, including direct Gateway callers
**When** admission validates and translates the command per `docs/contract/mcpcli-folders-operation-declarations.md` (E2, V08)
**Then** `effect` (`grant` or `revoke`) is derived solely from the wire type / operation identity rather than a payload member, any caller-supplied `effect` member is rejected, and ACL entry/subject/permission inputs are translated to authorized `FolderAccessMutationPayload` `operations[{principalKind,principalId,action}]`.

**Given** task and workspace context carried as Payload properties or allowed Envelope extensions
**When** a mutation or task-required read runs
**Then** the context is enforced as REST enforces it, and a missing or mismatched task fails closed.

**Given** envelope tenant and actor values
**When** a command is authorized
**Then** they serve only as comparison inputs against verified authority. Layered folder/action ACL, revocation, task/workspace/lease ownership, and deny-before-access give the same PD10 v2 safe-denial outcomes as REST.

**Given** cross-tenant, unauthorized, revoked, or forged-tenant commands dispatched through the Gateway
**When** they are processed
**Then** they disclose no protected data and cause no mutation, proven by state-store end-state assertions.

### Story 5.14: Serve Folders reads through Gateway query handlers

**Requirements:** FR48, FR49 (enabler); architecture A-12; McpCli Folders inventory G4, G5, V01, V02, V06; decision record `docs/contract/mcpcli-folders-operation-declarations.md`

As a Folders query maintainer,
I want every agent-eligible Folders read served by a registered Gateway query handler with metadata-only results,
So that McpCli reads return the same authorized, bounded data as REST.

**Acceptance Criteria:**

**Given** each eligible decorated Query sent by McpCli through the Gateway
**When** it is dispatched
**Then** a registered `IDomainQueryHandler` serves it from durable projections, and `/project` is never used as a query dispatcher.

**Given** the legacy per-operation freshness (V01) and paging/filter inputs (V02)
**When** a query arrives
**Then** each operation applies its single freshness value, payload-versus-envelope paging precedence is defined, and conflicting or unsupported combinations are rejected rather than silently dropped.

**Given** a `Q13` `GetProviderBinding` or `Q35` `ValidateProviderReadiness` query carrying a public `ProviderBindingRef` per `docs/contract/mcpcli-folders-operation-declarations.md` (`provider-binding-reserved-actor`, E5)
**When** the Gateway query handler prepares state access
**Then** it derives the reserved `ProviderBindingActorId` from `ProviderBindingRef` (`ProviderBindingActorId.Create(providerBindingRef)`), admits only its reserved namespace, and rejects an actor equal to the tenant or any tenant/namespace alias before state access.

**Given** a `Q32` `ReadFileRange` query per `docs/contract/mcpcli-folders-operation-declarations.md` (`read-file-range-window`)
**When** the Gateway query handler validates the requested byte window
**Then** it enforces `endOffset >= startOffset` and `endOffset - startOffset <= 262144`, rejecting reversed or oversized windows with the Contract Spine's `400`/`422` outcomes before observation.

**Given** any decorated Query request containing optional nullable CLR properties
**When** the Gateway query handler validates the raw JSON payload per `docs/contract/mcpcli-folders-operation-declarations.md`
**Then** it rejects explicit JSON `null` on optional nullable CLR properties wherever the Contract Spine forbids `null`, while preserving omission semantics when optional properties are omitted.

**Given** any result or error leaving the domain service
**When** it is serialized
**Then** content bytes, inline content, stream descriptors, secrets, and unauthorized paths are absent, and authorization ran before any read.

**Given** an authorized content read-back request (Epic 12 action item HXF-MCP-001)
**When** it is requested
**Then** it is served as a decorated Query within C4 bounds, or stays an inventory `defer` with a product-approved C13 declaration
**And** cross-tenant and unauthorized reads return the safe denial and no protected data.

### Story 5.15: Retire Hexalith.Folders.Cli and Hexalith.Folders.Mcp

**Requirements:** FR48, FR49, FR51 (retirement clauses of FR48/FR49)

As the Folders owner,
I want the legacy Folders CLI and MCP server removed from source, packages, and documentation once McpCli replaces them,
So that McpCli is the only supported Folders CLI/MCP path and no stale binary is mistaken for a supported surface.

**Acceptance Criteria:**

**Given** an owner-approved McpCli Folders inventory version in which every legacy tool, resource, CLI leaf, and variant is `replace` (with passing Story 5.11 evidence) or `withdraw` (EXT-MCPCLI-FOLDERS-RETIREMENT-GATE)
**When** the legacy surfaces retire
**Then** one lockstep change removes or updates all of the following:

- `src/Hexalith.Folders.Cli`, `src/Hexalith.Folders.Mcp` and `src/shared/AdapterCore`, plus their test projects;
- their entries in both `.slnx` files, `deploy/nuget/release-packages.yaml`, `deploy/nuget/trusted-publishing-policy.yaml` and the CI workflows;
- the pinned inventory gates: the `ScaffoldContractTests` solution pins and the PD10 conformance-set path bindings.

**And** the C13 `cli_exit_code`/`mcp_failure_kind` columns and the parity-oracle CLI/MCP consumers are removed, while C13 keeps `mcpcli_operation`.

**Given** the README, the Story 7.13 consumer references, and the operator documentation
**When** they are updated
**Then** they direct CLI/MCP users to McpCli profile setup, and the README "Legacy compatibility surfaces" section records the retirement, the last published legacy package versions, and the rollback path to them
**And** the published `Hexalith.Folders.Cli` and `Hexalith.Folders.Mcp` package IDs are marked deprecated on NuGet with McpCli as the alternative.

**Given** a release candidate that still builds, packs, or documents a removed surface
**When** retirement is verified
**Then** verification fails and names that surface
**And** completed Story 5.2–5.7 evidence and lifecycle history are preserved, not rewritten.

## Epic 6: Read-Only Workspace Trust Console and Audit Review

Operators, tenant administrators, and audit reviewers can find a workspace, prove its tenant boundary, inspect readiness, locks, dirty state, failures, commits, provider evidence, metadata-only folder visibility, timelines, and audit records through a FrontComposer/Fluent UI read-only console without mutation or file-content exposure.

**FRs:** FR12, FR28, FR31, FR36, FR39, FR45–FR46, FR52–FR57

**UX requirements:** UX-DR1–UX-DR39

This epic implements UX-DR1 through UX-DR30 and UX-DR33 through UX-DR39 directly; UX-DR31 and UX-DR32 are verified through Story 6.11 and release-evidenced through Workstream 7.
Epic 6 owns the console experience, while Epics 3-5 own the readiness, lifecycle, parity, status, and evidence semantics that make the console truthful. Console stories must consume those shared semantics rather than defining UI-only state names or hidden control paths.

_**Reconciled production-closure ownership (2026-08-04):** the seven deployed diagnostic views remain safely unavailable until Stories 6.12–6.13 author and register their EventStore-backed projections and Story 6.14 proves populated deployed journeys. Story 4.18 separately owns workspace transition evidence. Workstream 11 owns platform seam adoption and verification lanes only; it owns no product projection. Existing seed-backed views are honest degraded seams, not positive completion evidence._

### Story 6.1: Audit and operation-timeline query endpoints

**Requirements:** FR53–FR54, FR56

As an audit reviewer,
I want query endpoints for metadata-only audit and operation timelines,
So that incidents can be reconstructed without file contents or secrets.

**Acceptance Criteria:**

**Given** audit projection data exists
**When** audit or timeline queries run
**Then** records are paginated, filtered, tenant-scoped, and metadata-only
**And** sensitive metadata classification is applied consistently.

### Story 6.2: Scaffold FrontComposer-hosted read-only operations console

**Requirements:** FR36, FR52; UX-DR1–UX-DR4

As an operator,
I want a read-only Blazor Web App console hosted by `Hexalith.Folders.UI` and rendered through `FrontComposerShell`,
So that I can diagnose workspace state through a governed, tenant-aware UI.

**Acceptance Criteria:**

**Given** projection query endpoints exist
**When** the console shell is implemented
**Then** `Hexalith.Folders.UI` is a Blazor Web App host using Interactive Server rendering, `FrontComposerShell` as the primary layout, Fluent UI through the FrontComposer/Shell pattern, OIDC auth, SDK or read-only query-service projection access, and no direct aggregate write paths
**And** a real Folders/Tenants `IUserContextAccessor` replaces the fail-closed FrontComposer default before tenant-scoped queries are enabled
**And** navigation supports tenant and folder diagnostic workflows
**And** no FrontComposer mutation command forms, file browsing, file editing, raw diff display, repair actions, credential reveal, or unrestricted filesystem browsing are exposed in MVP.

### Story 6.3: Render operator-disposition labels as primary visual

**Requirements:** FR28, FR31, FR45–FR46; UX-DR8–UX-DR14, UX-DR35

As an operator,
I want disposition labels to be the primary state visual with technical state secondary,
So that incident response uses human-actionable language.

**Acceptance Criteria:**

**Given** workspace state metadata is available
**When** status components render
**Then** `OperatorDispositionBadge` and technical-state metadata use the C6 mapping
**And** the badge and metadata components expose reusable parameters verified by this story's tests so diagnostic views can use the mapping without duplicating logic.

**Given** the workspace is in `unknown_provider_outcome`
**When** bounded confirmation is still running
**Then** the UI renders the disposition `auto-recovering`, explains the remaining bound, and does not use the noncanonical term `auto-reconciling`
**And** `awaiting-human` appears only after transition to `reconciliation_required`.

### Story 6.4: Implement sensitive-metadata redaction affordance

**Requirements:** FR55; UX-DR15–UX-DR18, UX-DR33–UX-DR34

As an operator,
I want every disclosure outcome rendered distinctly and confidential overrides represented only by safe references,
So that policy, durability, and availability states cannot be confused or used to recover protected values.

**Acceptance Criteria:**

**Given** sensitive metadata is redacted by policy
**When** the UI renders the field
**Then** a visible lock-icon affordance and explanatory text are shown
**And** the component distinguishes visible, redacted, withheld, unknown, and `Missing` through text, accessible label, and a non-color cue while keeping read-model availability separate.

**Given** a tenant-confidential override was tokenized before persistence
**When** the console displays its evidence
**Then** only the stored correlation reference is shown with a safe copy affordance
**And** no actor-facing text or control claims that cleartext can be displayed, reconstructed, or recovered.

### Story 6.5: Author console diagnostic wireflow notes

**Requirements:** UX-DR1–UX-DR39

As an operator and accessibility reviewer,
I want lightweight console wireflow notes for primary diagnostic workflows,
So that implementation of diagnostic pages follows reviewed information hierarchy, interaction states, and accessibility expectations.

**Acceptance Criteria:**

**Given** PRD console requirements, architecture decisions F-1 through F-7, the FrontComposer technical research, and `_bmad-output/planning-artifacts/ux-design-specification.md` exist
**When** console wireflow notes are authored
**Then** folder, workspace, provider, audit, incident-mode, redaction, loading, empty, and error states are described under `docs/ux/ops-console-wireflows.md`
**And** the notes identify FrontComposer shell layout, navigation, projection-view composition, tenant/user context expectations, read-only command-suppression behavior, and generated/custom projection boundaries
**And** the notes identify UX-DR1 through UX-DR30 and UX-DR33 through UX-DR39 implementation expectations, including keyboard-navigation, focus, non-color-only status, zoom readability, responsive fallback, disclosure outcomes, durability, indexing, and hardening evidence
**And** the notes map UX-DR1 through UX-DR39 to owning and supporting stories, marking console-only requirements separately from cross-surface readiness, lifecycle, parity, status, and evidence semantics
**And** the notes define the shared visible status taxonomy for readiness, locked, prepared, dirty, committed, audited, failed, stale, unavailable, inaccessible, redacted, and unknown states
**And** primary diagnostic flows answer what happened, who or what caused it, when it happened, from which surface it came, and whether the evidence can be trusted
**And** Stories 6.6, 6.7, 6.8, 6.9, and 6.10 cannot begin implementation until `docs/ux/ops-console-wireflows.md` exists and has been reviewed against PRD console requirements, architecture decisions F-1 through F-7, the UX design specification, and the FrontComposer technical research.

### Story 6.6: Build folder and workspace diagnostic pages

**Requirements:** FR12, FR28, FR31, FR36, FR39, FR45–FR46, FR52; UX-DR37–UX-DR38

As an operator,
I want folder and workspace diagnostic pages,
So that lifecycle, readiness, lock, dirty state, commit state, failure state, and cleanup status are inspectable.

**Acceptance Criteria:**

**Given** projection endpoints, reusable status components, and console wireflow notes exist
**When** folder and workspace diagnostic pages render
**Then** pages show authorized lifecycle, readiness, lock, dirty, commit, failure, cleanup, freshness, and correlation metadata
**And** no file editing, file browsing, raw diff, credential reveal, repair action, or mutation control is present.

**Given** workspace durability and search-index evidence are available
**When** workspace detail renders
**Then** a durability section distinguishes provider-confirmed durable state from staged or unconfirmed state
**And** an indexing section reports current, delayed, failed, stale, or unavailable status without treating unavailable as empty or exposing indexed bodies, raw paths, snippets, or source URIs.

### Story 6.7: Build provider readiness and support diagnostic pages

**Requirements:** FR52, FR57; UX-DR39

As an operator,
I want provider readiness and support diagnostic pages,
So that provider binding, credential-reference status, capability differences, and provider failure evidence are inspectable without secrets.

**Acceptance Criteria:**

**Given** projection endpoints, provider support evidence, and console wireflow notes exist
**When** provider diagnostic pages render
**Then** pages show authorized provider binding, credential-reference identifier/status, readiness reason, retryability, remediation category, capability, sync, and failure metadata
**And** provider tokens, credential values, embedded credential URLs, and unauthorized repository existence are never displayed.

**Given** Epic 13 hardening evidence exists
**When** the provider view renders its hardening section
**Then** it presents the release-hardening signals as metadata-only evidence with freshness and availability
**And** it exposes no configuration, repair, credential-reveal, or mutation affordance.

### Story 6.8: Build audit and operation-timeline diagnostic pages

**Requirements:** FR53–FR55

As an audit reviewer and operator,
I want audit and operation-timeline diagnostic pages,
So that incidents can be reconstructed from metadata-only evidence.

**Acceptance Criteria:**

**Given** audit projection endpoints and console wireflow notes exist
**When** audit and timeline pages render
**Then** records are paginated, filtered, tenant-scoped, and show actor, task, operation, correlation, folder, provider, timestamp, result, duration, state transition, and sanitized error category where authorized
**And** sensitive metadata classification and redaction affordances are applied consistently.

### Story 6.9: Implement incident-mode last-resort read path

**Requirements:** FR54, FR56; UX-DR36

As an operator,
I want an ACL-checked incident stream when projections are degraded,
So that diagnosis can continue while read models recover.

**Acceptance Criteria:**

**Given** projections are degraded and the actor has incident permission
**When** `/_admin/incident-stream` renders
**Then** incident-admin permission and fresh tenant/folder authorization are verified before stream lookup, result counting, checkpoint access, filtering, empty-state classification, or response shaping
**And** denial performs no protected observation, emits exactly one safe metadata-only audit record, and leaks no stream, tenant, folder, count, checkpoint, or event existence
**And** an authorized view shows a persistent degraded-mode banner, bounded C9-redacted event metadata, disposition labels from Story 6.3, and correlation/time-window copy affordance
**And** redacted values render through the shared redaction component from Story 6.4 with no relaxed policy or file content.

**Given** a protected request is denied or authoritative tenant/folder evidence is unavailable
**When** the incident UI renders the result
**Then** denial is terminal and does not invite retry, while authority unavailability is transient and does invite retry
**And** neither state reveals protected existence, tenant relationship, authorization reasoning, or anything beyond an operator-safe correlation reference.

### Story 6.10: Enforce console performance and perceived-wait UX

**Requirements:** NFR25–NFR28; UX-DR19–UX-DR23

As an operator,
I want diagnostic pages to meet console performance budgets and show clear loading states,
So that the console remains useful during incidents.

**Acceptance Criteria:**

**Given** console pages call projection endpoints
**When** pages load
**Then** primary diagnostic flows meet p95 and p99 budgets or produce measured release evidence
**And** skeleton state appears at 400 ms and a cancel affordance appears at 2 seconds for in-flight requests.

### Story 6.11: Verify no-mutation enforcement and accessibility

**Requirements:** FR36, FR55; NFR65–NFR69; UX-DR29–UX-DR32

_**Disposition:** Historical batch. Preserve its completed evidence and do not reactivate this umbrella; new projection/runtime gaps belong to Stories 6.12–6.14._

As a release reviewer,
I want the console verified as read-only and WCAG 2.2 AA conformant,
So that the MVP console satisfies its safety and accessibility promises.

**Acceptance Criteria:**

**Given** the console is feature complete
**When** verification runs
**Then** automated and manual checks confirm no mutation paths, credential reveal, file-content browsing, file editing, raw diff display, hidden repair action, or unrestricted filesystem browsing
**And** responsive checks cover desktop, tablet, and mobile fallback widths with dense identifiers and long paths in tables, timelines, metadata trees, and trust summaries
**And** browser zoom checks at 125%, 150%, and 200% confirm text, controls, tables, and key workflows remain readable and usable
**And** accessibility validation covers automated checks, keyboard-only walkthroughs for the three critical journeys, screen reader review for summary/folder/redaction/audit flows, forced-colors or high-contrast checks where supported, color-blindness review, focus management, semantic headings, readable tables, contrast, and non-color-only indicators against WCAG 2.2 AA expectations.

### Story 6.12: Populate readiness, lock, dirty-state, and failed-operation projections

**Requirements:** FR31, FR39, FR46, FR52

As a tenant-scoped operator,
I want readiness, lock, dirty-state, and failed-operation views populated from durable events,
So that the console reports real production state after restart.

**Acceptance Criteria:**

**Given** Stories 12.1–12.2 provide durable ordered events and projection infrastructure and Story 4.22 supplies the governing lifecycle model
**When** the four EventStore-backed diagnostic projections are registered in the deployed Server and replay from an empty checkpoint
**Then** they populate deterministic tenant/folder-scoped records, survive restart, expose freshness/availability honestly, and never derive authority from seed data
**And** authorized populated reads plus wrong-tenant/unauthorized denial, conflict/corrupt event, failure, timeout/unavailable, empty-checkpoint, replay-boundary, and metadata-redaction evidence are attached
**And** in-memory, seed-only, NoOp, unavailable, safe-empty, or fake-only evidence cannot satisfy completion.

### Story 6.13: Populate provider-status, sync-status, and projection-freshness projections

**Requirements:** FR31, FR46, FR52, FR57

As a tenant-scoped operator,
I want provider status, sync status, and projection freshness populated from durable evidence,
So that the console distinguishes current, stale, degraded, and unavailable production state.

**Acceptance Criteria:**

**Given** Stories 3.14, 12.4, and 12.5 provide durable provider, synchronization, and projection-checkpoint events
**When** the three EventStore-backed projections register, consume, restart, and replay from an empty checkpoint
**Then** deterministic tenant/folder records expose safe provider result, sync/reconciliation state, checkpoint/freshness, and availability metadata without credentials, raw repository identities, or content
**And** authorized populated reads plus wrong-tenant/unauthorized denial, replay conflict/corruption, source failure, timeout/unavailable, empty-checkpoint, freshness-boundary, and redaction evidence are attached
**And** seed-only, in-memory, NoOp, unavailable, safe-empty, or fake-only evidence cannot satisfy completion.

### Story 6.14: Prove populated deployed-host diagnostic and transition-evidence journeys

**Requirements:** FR31, FR39, FR45–FR46, FR52–FR56

As a release reviewer,
I want the deployed operations console exercised against populated diagnostic and transition-evidence records,
So that operator, audit, and incident journeys prove production truth rather than empty-safe scaffolding.

**Acceptance Criteria:**

**Given** Stories 4.18, 4.21, 6.12, and 6.13 are deployed with durable data and OQ9 dual incident authorization
**When** readiness, lock, dirty, failure, provider, sync, freshness, transition timeline, audit, and incident journeys execute in the real host
**Then** all seven diagnostic views and transition evidence show populated tenant-correct records after restart, render the six independent state dimensions correctly, and preserve read-only WCAG 2.2 AA behavior
**And** success plus wrong-tenant/unauthorized denial, stale/degraded/unavailable, conflicting/corrupt evidence, timeout, empty and populated boundaries, no-mutation, redaction, and exactly-one denial-audit behavior are proven
**And** no completion claim may rely only on seed, in-memory, fake, unavailable, safe-empty, or component-only evidence
**And** accepted completion publishes the OQ9 runtime evidence rather than treating OQ9 as a reverse prerequisite.

**Audit acceptance (2026-11-20).** Use the production audit-trail and operation-timeline query registrations for an accepted operation. Populate or rebuild the metadata-only readers from retained authorized evidence. Read the operation on a second Server replica and again after an empty-checkpoint rebuild. Compare ordering, freshness, redaction and tenant isolation. Seeding a dictionary skips the behavior under test.

## Epic 7: MVP Operational and Quality Evidence

Release stakeholders can verify that the MVP satisfies security, tenant isolation, parity, provider compatibility, Dapr policy, retention, observability, capacity, accessibility, documentation, package-traceability, and NFR traceability evidence before production acceptance.

This workstream is not a product FR-bearing epic. It is a release-readiness gate that consumes evidence from all product, platform, durability, and hardening epics and blocks MVP acceptance when required evidence is missing. Sprint planning must treat these items as release governance and quality closure, not as a peer product capability increment.

**FRs:** No new product FR scope; validates cross-cutting conformance.

**NFRs:** NFR1–NFR84, with NFR74–NFR84 remaining release-blocking until real supported-profile evidence exists.

> **CI submodule-posture guardrail (pinned 2026-06-22):** The canonical rule is CI checkout `submodules: false` (no PackageReference fallback assumptions); local setup may show only the explicit root-level submodule command. This is authoritative over any per-story wording drift in Stories 7.4–7.8. Source: `project-context.md` Development Workflow Rules + root `CLAUDE.md`.

### Story 7.1: Deploy production Dapr deny-by-default access control

**Requirements:** No new product FR; NFR1–NFR3, NFR74–NFR76, NFR84

As a platform operator,
I want production Dapr access control to default deny with mTLS and negative-test conformance,
So that service invocation and pub/sub are constrained beyond local development.

**Acceptance Criteria:**

**Given** production Dapr policy YAML exists
**When** policy-conformance tests run
**Then** unauthorized source app, target app, and operation triples are denied while approved service invocation and pub/sub paths succeed under mTLS
**And** policy YAML changes require corresponding positive and negative-test updates with no product-resource existence leakage.

**Given** policy conformance remains schedule-only
**When** release readiness is evaluated
**Then** the evidence is reported honestly as non-merge-blocking until Epic 13 makes the supported-profile gate enforceable
**And** a scheduled pass alone cannot satisfy the release-blocking Dapr claim.

### Story 7.2: Configure production OIDC and secret store integration

**Requirements:** No new product FR; NFR5–NFR8, NFR74, NFR77

As a platform operator,
I want pluggable production OIDC and Dapr secret-store integration configured,
So that authentication and credential references work without storing secret material in Folders.

**Acceptance Criteria:**

**Given** production identity and secret-store settings exist
**When** services start
**Then** JWT validation uses frozen S-2 parameters and secret access uses references only
**And** no provider token, credential value, or reversible confidential value is stored in Folders state.

### Story 7.3: Build container images with stable Dapr app IDs

**Requirements:** No new product FR; NFR79–NFR81; AR-CURRENT-20

As a platform operator,
I want one container image per service with stable Dapr app IDs,
So that deployment policy applies consistently across environments.

**Acceptance Criteria:**

**Given** server, workers, and UI projects build
**When** container images are produced
**Then** image metadata and app IDs are stable for local, staging, and production
**And** deployment manifests attach sidecars and preserve deny-by-default access-control assumptions.

**Given** the supported production profile from Story 13.7
**When** images and manifests are release-validated
**Then** the EventStore host, Server, Workers, and UI use their declared images/app IDs with two-replica floors where required
**And** external PostgreSQL actor state and the separate Redis Streams-compatible broker are referenced rather than replaced by in-memory development services.

### Story 7.4: Consolidate baseline build and unit CI gates

**Requirements:** No new product FR; NFR70–NFR73; AR-CURRENT-21

As a maintainer,
I want baseline build, format, lint, and unit gates consolidated in PR CI,
So that every pull request proves the solution is mechanically healthy.

**Acceptance Criteria:**

**Given** feature implementation projects exist
**When** `.github/workflows/ci.yml` runs
**Then** restore, build, format, lint, and unit-test gates execute with stable caching and clear failure categories
**And** both Debug/project-reference and Release/NuGet-dependency modes are covered and failures block merge.

### Story 7.5: Consolidate contract and parity CI gates

**Requirements:** Verification for FR43–FR51; NFR42–NFR46, NFR70–NFR71

As a maintainer,
I want contract and parity gates consolidated in PR CI,
So that public surface drift is caught before merge.

**Acceptance Criteria:**

**Given** the approved v2 Contract Spine, generated client, and parity oracle artifacts exist
**When** `.github/workflows/ci.yml` runs
**Then** server-vs-spine validation, generated-client consistency, parity-oracle schema validation, and cross-surface parity checks execute
**And** shared conformance tests cover REST, SDK, CLI, MCP, and mixed-surface golden workflows
**And** failures block merge with actionable artifact names.

### Story 7.6: Consolidate security and redaction CI gates

**Requirements:** Verification for FR9–FR10 and FR55; NFR1–NFR12, NFR71, NFR73, NFR84

As a maintainer and security reviewer,
I want sentinel, redaction, forbidden-field, and tenant cache-key gates consolidated in PR CI,
So that leaks of file contents, secrets, provider tokens, credential material, or tenant data block merge.

**Acceptance Criteria:**

**Given** security fixtures and redaction pipelines exist
**When** `.github/workflows/ci.yml` runs
**Then** sentinel-corpus, redaction, forbidden-field, and tenant-prefixed cache-key checks execute
**And** failures identify the emitting channel without exposing sensitive payloads.

### Story 7.7: Add capacity-smoke CI gate

**Requirements:** No new product FR; NFR25–NFR41, NFR70

As a maintainer,
I want a lightweight capacity-smoke gate in PR CI,
So that obvious lifecycle performance regressions are caught before release calibration.

**Acceptance Criteria:**

**Given** lifecycle capacity harness scenarios exist
**When** `.github/workflows/ci.yml` runs
**Then** smoke scenarios for prepare, lock, mutate, commit, and status paths execute with non-production thresholds
**And** failures block merge while final C1, C2, and C5 targets remain owned by release calibration.

### Story 7.8: Wire scheduled drift and policy-conformance workflows

**Requirements:** Verification for FR22–FR23 and FR57; NFR47–NFR51, NFR70–NFR71

As a maintainer,
I want scheduled drift and policy-conformance workflows separate from PR CI,
So that live provider drift and production policy regressions are caught continuously.

**Acceptance Criteria:**

**Given** provider contract and Dapr policy tests exist
**When** scheduled workflows run
**Then** nightly drift and policy-conformance results are reported with clear failure categories
**And** breaking provider drift or unauthorized policy changes fail the workflow without misreporting the schedule-only policy job as a PR merge gate.

### Story 7.9: Publish traceable NuGet release packages

**Requirements:** No new product FR; NFR43–NFR44, NFR70, NFR73

As a downstream consumer,
I want versioned release packages published only after release gates pass,
So that consumers receive traceable and semver-versioned packages.

**Acceptance Criteria:**

**Given** a tagged release is created and gates pass
**When** release publishing runs
**Then** Contracts, Client, Aspire, and Testing packages are published to the configured feed
**And** package metadata traces back to source commit, contract version, and release evidence.

### Story 7.10: Calibrate capacity tests and pin C1/C2/C5 targets

**Requirements:** No new product FR; NFR25–NFR41, NFR72

As a release reviewer,
I want capacity and status-freshness targets calibrated with evidence,
So that scalability claims are measured rather than assumed.

**Acceptance Criteria:**

**Given** the lifecycle capacity harness exists
**When** calibration runs
**Then** C1, C2, C5, and OQ13 artifacts record workload population, exclusions, supported-profile hardware, methodology, results, and rationale
**And** evidence covers at least 4 concurrent tenants, 2 folders per tenant, 2 active workspaces per tenant, 2 concurrent agent tasks per tenant, and 1 lifecycle operation per second without cross-tenant/task interference.

**Given** measured provider or runtime constraints make a target misleading
**When** calibration is reviewed
**Then** recalibration is explicit and approval-bound rather than silently lowering the claim
**And** release fails if the required evidence or decision record is missing.

### Story 7.11: Enforce C3 retention and tenant-deletion behavior

**Requirements:** Verification for FR14 and FR30; NFR60–NFR64, NFR72

As an operator and compliance reviewer,
I want retention, cleanup observability, and tenant-deletion behavior enforced,
So that lifecycle evidence is retained or removed according to policy.

**Acceptance Criteria:**

**Given** C3 retention policy exists
**When** retention and deletion validation runs
**Then** audit metadata, workspace status, provider correlation IDs, projections, temporary files, and cleanup records follow policy
**And** tenant-deletion handling documents deleted, tombstoned, retained, anonymized, legal-hold, and expired-marker behavior.

**Given** the C3 staged-working-file trigger is superseded pending A7b reapproval
**When** release evidence is evaluated
**Then** no stale digest is accepted as current authority
**And** tests prove recovery deadlines cannot authorize deletion and terminal closure starts a separate P7D cleanup window.

### Story 7.12: Wire production observability and alerts

**Requirements:** No new product FR; NFR52–NFR59, NFR82

As a platform operator,
I want production observability exporters, health checks, monitored snapshots, and alerts wired,
So that operational failures are visible outside local Aspire.

**Acceptance Criteria:**

**Given** production observability settings exist
**When** services run
**Then** traces, metrics, logs, health, projection lag, dead-letter depth, provider failures, stale locks, and cleanup failures are exported or alerted
**And** emitted telemetry respects redaction and sensitive metadata policy.

### Story 7.13: Publish API, SDK, CLI, and MCP consumer references

**Requirements:** Verification for FR1–FR3 and FR47–FR51; NFR43–NFR46

As a downstream consumer,
I want API, SDK, CLI, and MCP references published,
So that I can use the product without reading implementation code.

**Acceptance Criteria:**

**Given** surfaces are implemented
**When** consumer documentation is generated
**Then** rendered OpenAPI reference, SDK quickstart, CLI reference, MCP tool/resource reference, examples, auth guidance, and lifecycle diagrams are published
**And** examples compile or are otherwise validated by CI.

### Story 7.14: Publish operations and audit documentation

**Requirements:** Verification for FR52–FR56; NFR52–NFR59

As an operator or audit reviewer,
I want operations-console and metadata-only audit documentation published,
So that production diagnosis and incident reconstruction are repeatable.

**Acceptance Criteria:**

**Given** operations console and audit surfaces exist
**When** operations and audit documentation is published
**Then** console workflows, metadata-only audit fields, redaction behavior, incident-mode use, alerting handoff, and backup/recovery expectations are documented
**And** examples avoid file contents, provider tokens, credential material, secrets, and unauthorized resource details.

### Story 7.15: Publish provider and error documentation

**Requirements:** Verification for FR17, FR22–FR23, FR43–FR44, FR57; NFR47–NFR51

As an operator and integration maintainer,
I want provider integration, retryability, and canonical error documentation published,
So that provider failures and client actions are diagnosable without reading implementation code.

**Acceptance Criteria:**

**Given** provider contracts and canonical error taxonomy exist
**When** provider and error documentation is published
**Then** provider integration/testing, supported versions, drift handling, error catalog, retryability, retry-after behavior, and client action guidance are documented
**And** GitHub and Forgejo capability differences are explicit.

### Story 7.16: Publish NFR traceability bridge

**Requirements:** No new product FR; NFR1–NFR84, especially NFR70–NFR73 and NFR83

As a release reviewer,
I want every PRD NFR bullet mapped to implementation evidence,
So that MVP acceptance can prove non-functional coverage rather than rely on narrative claims.

**Acceptance Criteria:**

**Given** release gates, architecture exit criteria, and story evidence exist
**When** `docs/exit-criteria/nfr-traceability.md` is published
**Then** every one of the 84 PRD NFR bullets maps to story IDs, architecture exit criteria, automated gates, manual validation evidence, or release artifacts
**And** evidence includes tenant-isolation/security gates, audit completeness, workspace status/context-query performance baselines, CLI/MCP smoke tests, console accessibility/responsive validation, and operational runbook proof
**And** NFR74–NFR84 cannot be closed by target mechanisms alone; missing real implementation or supported-profile evidence fails the release-readiness review.

### Story 7.17: Publish ADR set and maintenance runbooks

**Requirements:** No new product FR; NFR59–NFR64, NFR70–NFR73

_**Disposition:** Historical batch. Preserve its completed evidence and do not reactivate this umbrella; new ADR work belongs to its ratified narrow owner._

As a future maintainer or architect,
I want ADRs and lifecycle runbooks published,
So that design rationale and operational decisions survive handoff and release pressure.

**Acceptance Criteria:**

**Given** MVP release evidence is complete
**When** ADRs and runbooks are reviewed
**Then** ADRs cover major contract, provider, idempotency, security, observability, and deployment decisions
**And** runbooks cover tenant deletion, retention, alerts, rollback, provider drift, reconciliation, and incident-mode operations.

### Story 7.18: Restore shared test-host composition baseline

**Requirements:** No new product FR; NFR70–NFR71

_Added 2026-05-31 via the bmad-correct-course Sprint Change Proposal (reopens Epic 7). Owns the systemic test-host DI-composition red surfaced during 2-8b verification — distinct from, and ~50× larger than, the epic-1 CLI-reds historical-reds item._

As a platform engineer,
I want every in-process test host that mounts the Folders server surface to compose the same auth-scheme and health-check primitives the production surface now requires,
So that the MVP test suite runs green at HEAD and the "conditionally release-ready" claim rests on an honestly-passing baseline rather than ≈352 silently-red tests from a single composition gap.

**Acceptance Criteria:**

**Given** `AddFoldersServer()` registers `FoldersAuthSchemeValidator` (needs `IAuthenticationSchemeProvider`) and `MapFoldersServerEndpoints()` maps health endpoints (need `HealthCheckService`)
**When** a shared test-host helper (`AddAuthentication()`+`AddHealthChecks()`) is applied across all affected hosts
**Then** `Hexalith.Folders.Server.Tests` reports Total 433 / Failed 0, and the `IntegrationTests` (Golden/MixedSurface) and `Folders.Tests` (Epic 3 provider-boundary) composition reds clear
**And** a central host-composition smoke test (`ValidateOnBuild`) guards the shared-surface DI contract against recurrence
**And** no production code behavior changes.

## Epic 8: MVP Acceptance Closure

Release stakeholders can accept the MVP once the bounded, non-planning release-acceptance conditions from the 2026-06-22 implementation-readiness review are closed: the canonical REST contract is fully served (47/47 operations), the operations console has an automated WCAG 2.2 AA gate, C3 retention has Legal sign-off, and the solution test baseline is honestly green.

**FRs:** No new product FR scope; closes bounded conformance and evidence gaps against existing requirements.

> **Current-authority note (2026-09-17):** The 47-operation v1 denominator and 2026-06-24 C3 approval below are immutable historical closure evidence. They do not authorize the v2 release. Current acceptance uses the generated v2 inventory, Story 1.17/A6b for PD10, and A7b reapproval for the corrected C3 trigger.

_Created 2026-06-22 via bmad-correct-course (`sprint-change-proposal-2026-06-22.md`). Release-acceptance **closure** epic — not a feature workstream; no new product FR scope. Verified parity ground truth (adversarial workflow, 2026-06-22): REST 32/47, SDK 47/47, MCP 47/47, CLI 40/47 (7 diagnostics MCP-only by design); 15 operations declared by the spine and wrapped by SDK/CLI/MCP but missing a server route. Detailed as-built ACs live in the `8-*` story files under `implementation-artifacts/`. Story 8.5 was split 2026-06-23 (`sprint-change-proposal-2026-06-23-story-8-5-legal-blocker-split.md`): its dev scope (residual-reds honest-green baseline) stays in 8.5 (done). Story 8.6 recorded C3 Legal sign-off on 2026-06-24 (`Jérôme Piquot`, Louveciennes; PM Jerome 2026-06-22), applied the in-lockstep C3 retention cascade, and is done. The retention-deletion gate now reports `status=passed` and `policy_status=approved`._

### Story 8.1: Implement the 8 missing Bucket-A canonical REST server routes

**Requirements:** Historical verification for FR43–FR51

_**Disposition:** Immutable historical remediation batch, excluded from the active implementation-ready backlog. Preserve completed evidence and lifecycle history._

As an API consumer,
I want every canonical operation the SDK/CLI/MCP already wrap to have a working REST server route,
So that cross-surface parity is real and CLI/MCP calls do not hit unimplemented endpoints (404).

**Acceptance Criteria:**

**Given** the spine declares and SDK/CLI/MCP wrap `CreateFolder`, `ListFolderAclEntries`, `UpdateFolderAclEntry`, `ConfigureProviderBinding`, `GetProviderBinding`, `GetRepositoryBinding`, `GetWorkspaceRetryEligibility`, `GetWorkspaceTransitionEvidence`
**When** each server route is implemented against existing aggregates/query handlers (no spine change)
**Then** all 8 respond on REST with canonical envelopes, problem categories, and idempotency behavior matching the spine, mutating ops proven by a no-mock `IEventStoreGatewayClient` integration test
**And** REST coverage reaches 40/47 (Bucket A closed).

### Story 8.2: Implement the 7 ops-console diagnostics REST server routes (Bucket B)

**Requirements:** Historical verification for FR52–FR56

_**Disposition:** Immutable historical remediation batch, excluded from the active implementation-ready backlog. Preserve completed evidence and lifecycle history._

As an operator,
I want the ops-console diagnostics operations to have working REST server routes,
So that the read-only console and REST consumers can retrieve diagnostics evidence.

**Acceptance Criteria:**

**Given** the spine declares and SDK+MCP wrap the 7 diagnostics ops (`GetReadinessDiagnostics`, `GetProviderStatusDiagnostics`, `GetSyncStatusDiagnostics`, `GetLockDiagnostics`, `GetDirtyStateDiagnostics`, `GetFailedOperationDiagnostics`, `GetProjectionFreshness`)
**When** REST server routes are added (CLI stays diagnostics-free by design)
**Then** all 7 respond read-only, metadata-only, projection-backed, authorization-before-observation
**And** REST coverage reaches 47/47 and the parity oracle + contract-spine drift gate pass.

### Story 8.3: Wire-exercise cross-surface parity and gate the four-surface claim

**Requirements:** Verification for FR43–FR51

As a release stakeholder,
I want golden-lifecycle and mixed-surface parity exercised over the wire across all four surfaces,
So that the four-surface parity guarantee is true before it is asserted to consumers.

**Acceptance Criteria:**

**Given** the Story 1.17 v2 surface and every route in the generated C13 inventory are deployed
**When** the golden-lifecycle and mixed-surface scenarios run
**Then** the canonical lifecycle is driven over real REST, SDK, CLI, and MCP transports; safe denial uses the v2 non-enumerating `404`, authority unavailability uses retryable `503`, and `idempotency_conflict` uses the canonical conflict result with matching adapter projections
**And** the public four-surface parity claim is asserted only after every required v2 cell passes authorization, idempotency, lifecycle, error, audit, and mixed-surface handoff checks.

### Story 8.4: Stand up an automated axe/WCAG 2.2 AA CI gate for the operations console

**Requirements:** FR36; NFR65–NFR69, NFR72; UX-DR30–UX-DR32

As a release stakeholder,
I want an automated accessibility gate against the read-only console,
So that the PRD accessibility release-validation path (NFR-A11Y-1..5, NFR-VER-3) is enforced, not asserted.

**Acceptance Criteria:**

**Given** the read-only console routes from Story 6-2
**When** an axe-core / WCAG 2.2 AA gate is wired into CI (registered in the gate inventory, closing the I-5 absence)
**Then** it fails CI on AA violations across the three critical console journeys, covering keyboard navigation, visible focus, semantic structure, contrast, non-color indicators, focus management, plus zoom (125/150/200%) and dense-identifier no-clipping (UX-DR31–UX-DR32)
**And** its green run is the recorded accessibility release-validation evidence.

### Story 8.5: Drive the residual test baseline honestly green

**Requirements:** No new product FR; NFR70–NFR73

_**Disposition:** Historical batch. Preserve its completed evidence, including the original dedicated-story title, and do not reactivate this umbrella; new defects require narrow ratified follow-ups._

_Split 2026-06-23 (bmad-correct-course, `sprint-change-proposal-2026-06-23-story-8-5-legal-blocker-split.md`): the original story's AC1 — C3 Legal sign-off — moved to **Story 8.6** and was completed after recorded Legal approval on 2026-06-24. Story 8.5 retains the residual-reds + honest-green-baseline scope and is **done**._

As a release stakeholder,
I want the residual non-composition reds resolved or explicitly accepted and the obsolete CI masks removed,
So that the MVP rests on an honestly-green solution test baseline that proves — not hides — its own passing tests.

**Acceptance Criteria:**

**Given** the residual non-composition reds from the 2026-06-22 readiness snapshot (`Testing.Tests` ×4 governance, `Contracts.Tests` ×4 epic-1 CLI negative-scope, Epic 3 provider-boundary guards, `UI.E2E` ×40 Playwright provisioning)
**When** each is triaged — verified-green-and-unmasked, or explicitly accepted with rationale — and the obsolete fail-open `--filter` masks in `run-baseline-ci-gates.ps1` are removed
**Then** the union of CI gate lanes is honestly green (zero unexplained reds AND zero obsolete fail-open masks), the full 63-test UI.E2E lane runs in a Chromium-provisioned CI job, and the result is recorded as release evidence.

### Story 8.6: Record C3 Legal sign-off and apply the in-lockstep C3 retention cascade

**Requirements:** Historical verification for FR14 and FR30; NFR60–NFR64

_Split 2026-06-23 (bmad-correct-course) from Story 8.5 AC1. Completed after recorded Legal sign-off on 2026-06-24 (`Jérôme Piquot`, Louveciennes; PM Jerome 2026-06-22). The in-lockstep C3 retention cascade is applied, C3 is approved in governance evidence, and the retention-deletion gate is non-blocking. See `_bmad-output/implementation-artifacts/8-6-record-c3-legal-signoff-and-apply-cascade.md`._

_**Current disposition:** Immutable historical evidence. The 2026-09-17 recovery/cleanup-clock correction supersedes the staged-working-file trigger and requires A7b exact-digest reapproval; Story 8.6 must not be cited as current C3 authority._

As a release stakeholder,
I want C3 Legal sign-off recorded and the full in-lockstep C3 retention cascade applied in one commit,
So that the MVP rests on a fully-approved governance posture and the release-blocking posture clears.

**Acceptance Criteria:**

**Given** PM approval recorded 2026-06-22 and recorded external Legal sign-off evidence in hand (never fabricated)
**When** the dev records the Legal approval and applies the documented in-lockstep cascade in one commit (governance YAML first, then the C3 doc approval-state cells, the gate-script literals, the four `RetentionAndTenantDeletionConformanceTests` assertions, and the narrating docs, while preserving the accepted NFR57 reference-pending deviation documented in the story file)
**Then** C3 flips to `approved` (`c0-c13-governance-evidence.yaml` + `c3-retention.md`; the `release_blocking_until_legal_approval` posture clears), `run-retention-deletion-gates.ps1` reports non-blocking, and the contract-spine lane stays green
**And** the per-class retention values, tenant-deletion dispositions, `reference_pending_*` class identifiers, and runtime `RetentionClassToken` markers are unchanged (no spine/generated-client/aggregate change), closing the former MVP-release blocker.

## Epic 9: AppHost and Search-Index Topology

Platform engineers can run the full Folders topology composed purely through the shared platform Aspire helpers — EventStore command gateway (gateway-only), Tenants, and the Memories search-index server — with `hexalith-folders → folders-index` routing configured, replacing the hand-rolled `FoldersAspireModule` Dapr wiring.

**FRs:** FR58 topology enablement only; no independent product-completion scope.

_Created 2026-06-22 via bmad-correct-course (`sprint-change-proposal-2026-06-22-apphost-memories-platform-alignment.md`). Infrastructure-alignment + additive Memories hosting epic; no new product FR scope. Decisions: EventStore **gateway-only** (`AddHexalithEventStore(adminServer: null)` — no admin server/UI); Memories depth **topology + AppHost routing config** (end-to-end indexing gated on Epic 10 producer). Behavior-preserving for `folders`/`folders-workers`/`folders-ui` sidecars._

### Story 9.1: Adopt the EventStore and Tenants platform Aspire helpers

**Requirements:** No direct product FR; AR-CURRENT-09, AR-CURRENT-21

As a platform engineer,
I want the Folders AppHost to compose EventStore and Tenants via the shared platform Aspire helpers,
So that Folders stops re-implementing shared Dapr topology and matches the canonical Tenants AppHost.

**Acceptance Criteria:**

**Given** `FoldersAspireModule.AddHexalithFolders` / `AddFoldersSharedDaprComponents` hand-roll the EventStore/Tenants sidecars and the shared `statestore`/`pubsub` components
**When** the AppHost is refactored to call `AddHexalithEventStore(eventStore, adminServer: null, …)` + `AddHexalithTenantsServer(eventStoreResources, …)`, the AppHost csproj references `Hexalith.EventStore.Aspire` + `Hexalith.Tenants.Aspire` (dropping the direct EventStore/Tenants runtime project refs), and the `statestore.yaml`/`pubsub.yaml`/`resiliency.yaml` Dapr component files are added under `DaprComponents/`
**Then** `folders`, `folders-workers`, and `folders-ui` keep identical app-IDs, sidecars, and references, and no hand-rolled EventStore/Tenants Dapr wiring remains
**And** `AspireTopologyTests` + `AppHostBootSmokeTests` are updated and green, and `aspire run` brings the topology up healthy.

### Story 9.2: Add the Memories search-index server to the AppHost topology

**Requirements:** FR58 topology enablement; AR-CURRENT-18, AR-CURRENT-20

As a platform engineer,
I want the Memories search-index server hosted in the Folders topology,
So that the metadata-token search dependency runs alongside Folders locally and in release validation.

**Acceptance Criteria:**

**Given** Memories is registered in `.gitmodules` but unwired (no `HexalithMemoriesRoot`, no AppHost reference)
**When** `Directory.Build.props` resolves `HexalithMemoriesRoot`, the AppHost references `Hexalith.Memories.Aspire`, and `AddHexalithMemoriesSearchIndexServer(stateStore, pubSub, secretStorePath, llmPath, …)` is called reusing the shared state/pubsub, with `secretstore.memories.yaml` + `llm.memories.yaml` added under `DaprComponents/`
**Then** the topology adds `memories` (project + sidecar), `memories-vectors` (redis/redis-stack), `memories-graphs` (falkordb), `memories-secretstore`, and `memories-llm`, and the `memories` app-ID is registered
**And** access-control, real dependency readiness, structural topology tests, and container-image conformance are updated and green
**And** topology enablement does not authorize file-body indexing, snippets, source URIs, or recall as MVP capabilities.

### Story 9.3: Apply Folders→Memories routing config and synchronize artifacts

**Requirements:** FR58 topology enablement; AR-CURRENT-18

As a platform engineer,
I want `hexalith-folders → folders-index` routing configured on the Memories resource and the architecture/context artifacts updated,
So that routing is in place (dormant until Epic 10) and the planning artifacts reflect the new topology.

**Acceptance Criteria:**

**Given** the Memories server is hosted (9.2)
**When** the AppHost sets `EventStoreIntegration__Routing__SourceToTenantMap__hexalith-folders=folders-index` and `AutoProvisionRoutedTenants=true` on the `memories` resource, and `architecture.md` (AppHost Composition, I-4/§756, I-3) + `project-context.md` (app-IDs + topology rule) are updated
**Then** the routing config is present and the `folders-index` tenant auto-provisions, and a Memories search-index handoff doc records that end-to-end ingestion/search is gated on the Epic 10 producer
**And** the updated artifacts are internally consistent (app-ID lists include `memories`)
**And** dormant or auto-provisioned routing is not counted as a non-empty FR58 round trip.

## Epic 10: Authorized Metadata Search and Index Lifecycle

Developers and AI agents can publish, remove, reconcile, authorize, search, and hydrate Folders-indexed metadata tokens through Memories while Folders remains authoritative and prevents cross-tenant or sensitive-data disclosure.

_Stories 10.1–10.5 are completed component increments, not FR58 completion evidence. Story 10.6 owns metadata-derived materialization under C4/C9, Story 10.7 owns the EventStore-backed bridge and deployed Server registration, Story 10.8 owns the non-empty authorized metadata-token round trip that completes current FR58, and Story 10.9 owns the negative guard that keeps body-content indexing outside MVP. Safe-empty and `Unavailable` behavior remains mandatory fail-safe behavior but cannot count as product completion._

_Epic 10 consumes Epic 12 durable source events, content/state authority, and at-least-once egress/reconciliation. Workstream 11 may supply shared seams and the DCP-capable lane, but owns no search projection and is not a hidden product-completion dependency._

**FRs:** FR31, FR46, FR58

**Dependencies:** Epic 9 supplies topology; Epic 12 supplies durable source state and recoverable egress; Epic 10 owns the bridge, pruning, authorization, hydration, and non-empty FR58 round trip.

_**Correction (2026-06-23, `sprint-change-proposal-2026-06-23-story-10-3-searchindexentrychanged-mechanism.md`):** The worker-side producer updates the Memories search index by **publishing `SearchIndexEntryChanged` / `SearchIndexEntryRemoved` CloudEvents** to `pubsub` / `memories-events` (source `hexalith-folders`, routed to `folders-index`) — the canonical mechanism proven by the live `hexalith-tenants → tenants-index` integration (`Hexalith.Tenants` `MemoriesSearchIndexEventPublisher`). It does **not** call `Hexalith.Memories.Client.Rest.IngestAsync`, which drives a separate RAG memory-ingestion subsystem (experimental `HXL001`; LLM embeddings → memory units) that the Epic 9 routing never ingests. Stories 10.1–10.4 are corrected accordingly; the in-review Story 10.3 `IngestAsync` egress is reworked to the event producer while the bridge projection, `/folders/events` subscription, orchestration, and authorization gating are preserved. The "Semantic-Indexing" naming is retained for traceability but denotes the syntactic/BM25 search index, not RAG embeddings (a full `semantic → search` rename is a tracked follow-up)._

### Story 10.1: Define the Worker-Side Search-Index Publication Port

**Requirements:** FR58; AR-CURRENT-18

As a worker maintainer,
I want a worker-owned search-index publication port with a narrow Memories contracts dependency,
So that Folders can publish search-index events without leaking Memories dependencies into unrelated projects.

**Acceptance Criteria:**

**Given** the architecture restricts the Memories dependency to `Hexalith.Folders.Workers`
**When** a worker-side search-index publication port is defined and `Hexalith.Folders.Workers` takes a `Hexalith.Memories.Contracts` reference (the `SearchIndexEntryChanged` / `SearchIndexEntryRemoved` CloudEvent contracts) + Dapr pub/sub — NOT `Hexalith.Memories.Client.Rest`, whose `IngestAsync` drives the separate RAG memory-ingestion subsystem, not the search index
**Then** no other project (Contracts, core, CLI, MCP, UI, Server) depends on Memories.

### Story 10.2: Build the Folders-owned indexing bridge projection

**Requirements:** FR31, FR46, FR58

As an operator and integration maintainer,
I want Folders to own the bridge projection between file versions and Memories search-index state,
So that indexing status remains auditable, tenant-scoped, and authoritative from the Folders side.

**Acceptance Criteria:**

**Given** durable Folders events as indexing triggers
**When** a bridge projection tracks `file version → Memories search-index entry/status`
**Then** it answers indexed / stale / skipped / failed / tombstoned / reconciliation-required per file version.

### Story 10.3: Author authorized asynchronous indexing on file-write and commit

**Requirements:** FR58

As a developer or AI-agent consumer,
I want authorized file-write and commit events to publish curated search-index updates asynchronously,
So that search discovery can be updated without weakening Folders authorization or rolling back durable file operations.

**Acceptance Criteria:**

**Given** a file-write/commit event
**When**, after authorization (tenant → ACL → path policy → sensitivity → size/type limits), the worker publishes one curated `SearchIndexEntryChanged` CloudEvent per indexed unit (source `hexalith-folders`, pub/sub `pubsub` / topic `memories-events`, stable CloudEvent id and idempotency key)
**Then** a Memories/pub-sub outage surfaces as retryable indexing status and never rolls back a durable Folders file operation.

### Story 10.4: Emit SearchIndexEntryRemoved on removal/archive and prove end-to-end routing

**Requirements:** FR58

As an operator and search-integration maintainer,
I want removed, archived, and tombstoned units to update the Memories search index correctly,
So that authorized search never returns stale live results for content Folders has removed from the active surface.

**Acceptance Criteria:**

**Given** Story 10.3 publishes `SearchIndexEntryChanged` on file-write/commit into `folders-index`
**When** the worker emits `SearchIndexEntryRemoved` CloudEvents (source `hexalith-folders`) for removed/archived/tombstoned units and the `folders-index` round-trip is exercised live against the Epic 9 routing
**Then** removed units leave no stale searchable entry, a syntactic/BM25 query returns exactly one hit per live indexed unit, and routing is proven live end-to-end.

### Story 10.5: Expose an authorized Folders query facade over Memories

**Requirements:** FR58

As a developer or AI-agent consumer,
I want to search indexed Folders content through a Folders-owned authorized query facade,
So that results are security-trimmed, hydrated from Folders authority, and redacted to metadata-only before leaving API, SDK, MCP, or CLI surfaces.

**Acceptance Criteria:**

**Given** indexed metadata tokens in Memories
**When** a Folders query facade serves search-index results
**Then** current tenant/folder authorization runs before candidate lookup, result counting, suggestions, filters, empty-state classification, or response shaping
**And** candidates are hydrated from current Folders authority, stale/removed/archived/unauthorized candidates are dropped, and remaining metadata-token results are C9-redacted before leaving API, SDK, CLI, or MCP
**And** backend unavailability returns an honest safe result without treating safe-empty behavior as successful search completion.

### Story 10.6: Replace the fail-closed content materializer with a metadata-derived materializer under C4/C9

**Requirements:** FR38, FR55, FR58; NFR54

As a developer or AI-agent consumer,
I want authorized folder mutations to produce real curated search-index text from metadata evidence,
So that the Memories search index is actually populated on live mutations without leaking raw content, paths, or snippets.

**Acceptance Criteria:**

**Given** the worker default `ISemanticIndexingContentMaterializer` is the fail-closed placeholder that always returns `Unavailable("content_materializer_unavailable")`
**When** a metadata-derived materializer is implemented and registered in `FoldersWorkersModule` in its place (fail-closed retained as an explicit fallback)
**Then** an authorized, policy-passing mutation yields `Available` curated text/attributes and the worker publishes a real `SearchIndexEntryChanged` into `folders-index` instead of dead-ending at materialization.

**Given** C9 classifies paths/repo/branch/commit as tenant-sensitive and forbids raw path/content in the CloudEvent `Text`/`Attributes` unless explicitly allowed
**When** the materializer builds `CuratedText`/`CuratedAttributes` from mutation metadata evidence (type/size classification, media type, folder/org identity, path-policy outcome)
**Then** the published `Text`/`Attributes` contain no raw file path, no file body, no snippet, and no source URI, asserted against a sensitive-path corpus; and C4 size/type gates (`content_too_large`/`content_type_unsupported`) plus idempotent/replay-stable CloudEvent ids remain green.

**Given** the live `aspire run` round trip remains blocked pending a DCP-capable lane
**When** Story 10.6 is assessed
**Then** real mutation → curated metadata text → publication is proven at the worker/port boundary, the deployed bridge and full round trip remain explicitly owned by Stories 10.7–10.8, and body-content materialization remains the separately authorized Story 10.9 rather than being silently included.

### Story 10.7: EventStore-backed search bridge and deployed Server registration

**Requirements:** FR31, FR46, FR58; NFR56–NFR57

As an authorized search consumer,
I want the Folders search bridge populated from durable events and registered in the deployed Server,
So that search/status uses real current authority instead of the fail-safe unavailable default.

**Acceptance Criteria:**

**Given** Stories 12.1–12.3 provide durable source events and authoritative file/state hydration and Story 10.6 provides C9-safe metadata-token documents
**When** the EventStore-backed bridge projection is placed in a Server-referenceable project, registered in `AddFoldersContextSearchFacade`, restarted, and replayed from an empty checkpoint
**Then** it durably populates version/status/removal records, replaces the deployed `UnavailableSemanticIndexingBridgeReadModel` default, preserves current-authority hydration, and exposes honest freshness/availability
**And** authorization precedes candidate observation; wrong-tenant/unauthorized, stale, removed, archived, conflict/corrupt, timeout/unavailable, and replay-boundary cases are safely dropped or classified with metadata-only evidence
**And** deployed populated and restart evidence is required; NoOp, in-memory, seed, fake, unavailable, or safe-empty behavior alone cannot satisfy completion.

### Story 10.8: Real produce/index/authorize/hydrate/redact/search round trip

**Requirements:** FR31, FR46, FR58

As a developer or AI-agent consumer,
I want a non-empty authorized metadata-token search and status round trip through the deployed topology,
So that current FR58 is proven without exposing raw paths, bodies, snippets, or source URIs.

**Acceptance Criteria:**

**Given** accepted Story 10.7 plus Stories 12.1–12.3, 12.5, 4.20, and 11.15 provide durable mutation events, C9-safe metadata documents, deployed bridge state, bounded context policy, a DCP-capable lane, and recoverable at-least-once Memories egress
**When** a real authorized mutation is produced, indexed, queried, hydrated from current Folders authority, redacted, returned, then removed or archived and queried again on the DCP-capable deployed lane
**Then** the first search/status response is non-empty and tenant-correct, each live unit appears exactly once, and the later response prunes the stale unit without raw path, body, snippet, source URI, credential, or hidden-existence leakage
**And** authorization runs before lookup/count/filter/suggestion/empty classification, and denial, wrong-tenant, duplicate/conflict, Memories failure, timeout/unknown egress, stale candidate, removal/archive, size/result boundary, restart, and empty-checkpoint replay evidence is attached
**And** safe-empty, unavailable, NoOp, in-memory, seed, mock, or fake-only evidence cannot support FR58 completion.

**Given** the execution manifest is regenerated
**When** Story 10.8 is scheduled
**Then** every unresolved prerequisite has a strictly lower execution rank and the accepted Story 10.7 edge retains its evidence reference
**And** topology availability alone cannot satisfy or bypass any product prerequisite.

### Story 10.9: Preserve Metadata-Only Indexing Until C9 Body-Content Approval

**Requirements:** FR55, FR58; NFR4, NFR54, NFR78, NFR84

As a security and product reviewer,
I want body-content materialization and recall mechanically excluded from the MVP search path,
So that FR58 can ship without silently expanding the approved C9 egress boundary.

**Acceptance Criteria:**

**Given** the current metadata-only C9 policy and FR58 contract
**When** indexing documents and search responses are built
**Then** file bodies, snippets, raw paths, source URIs, diffs, prompts, provider payloads, and credentials are structurally rejected or removed before egress
**And** only approved metadata tokens, opaque authorized identity, and indexing/status evidence can cross the Folders-to-Memories boundary.

**Given** code or configuration attempts to enable body-content materialization, embeddings, recall, or content-derived snippets
**When** build, contract, sentinel, and deployed negative tests run
**Then** the change fails with a stable policy/configuration error before content read or publication
**And** no runtime flag or tenant setting can bypass the guard.

**Given** stakeholders later want body-content capability
**When** that scope is proposed
**Then** it requires a new approved requirement, story ID, execution rank, dependency path, C9 policy, and release evidence
**And** Story 10.9 is not treated as a dormant positive capability or forward dependency.

## Epic 11: Domain-Focus Platform Alignment

Platform maintainers can remove local copies of shared Hexalith platform capabilities from Folders, consume the appropriate Commons/EventStore/FrontComposer/Memories primitives, delete the local ServiceDefaults project, and preserve all REST/SDK/CLI/MCP/UI behavior through lockstep governance and verification gates.

**FRs covered:** No new product FR scope. Supports existing PRD NFRs for tenant isolation, metadata-only audit, parity, observability, accessibility, traceability, and maintainability.

_Created 2026-07-07 via bmad-correct-course (`sprint-change-proposal-2026-07-07-081620.md`). Technical alignment epic driven by `fable_Folders_changes.md`._

_This workstream owns platform seam adoption and cross-repository verification only. Durable source state and product projections remain with Epics 12, 4, 6, and 10._

### Story 11.1: Establish refactor baseline and governance pin map

**Requirements:** No direct product FR; AR-CURRENT-03–AR-CURRENT-06, AR-CURRENT-23

As a maintainer,
I want the current build, test, package, route, and governance-pin baseline captured before refactoring,
So that every simplification can be verified against known behavior and pinned gates.

**Acceptance Criteria:**

**Given** HEAD `533806b` and the current sprint status
**When** baseline verification runs
**Then** restore/build, focused test lanes, format checks, ScaffoldContractTests, release/package inventories, route tables, workflow pins, and known DCP/AppHost blockers are recorded before edits
**And** unrelated submodule pointer changes are not reverted or hidden.

### Story 11.2: Inventory, assign, and pin platform prerequisites

**Requirements:** No direct product FR; AR-CURRENT-06–AR-CURRENT-09, AR-CURRENT-21

As a platform maintainer,
I want each required Commons, EventStore, FrontComposer, and Memories prerequisite assigned and pinned,
So that Folders consumes released shared capabilities without claiming ownership of upstream implementation.

**Acceptance Criteria:**

**Given** the audit platform gaps G1-G9
**When** the prerequisite inventory is reconciled
**Then** every capability has an owning repository, upstream issue/story reference, required release/version or SHA, availability status, consuming Folders story, and verification evidence
**And** this story records pin evidence only; it does not implement upstream code, mutate dependency pins without separate authorization, or claim any product projection complete.

### Story 11.3: Apply wire-preserving repository hygiene

**Requirements:** No direct product FR; AR-CURRENT-03, AR-CURRENT-21

As a maintainer,
I want obsolete repository litter and stale maintenance text removed without wire changes,
So that later refactors start from a clean, reviewable baseline.

**Acceptance Criteria:**

**Given** tracked cache files, temporary diffs, root litter, and stale maintenance text exist
**When** hygiene fixes are applied
**Then** only identified hygiene artifacts are removed or corrected, authoritative package/version text remains sourced from repository pins, and tracked evidence is preserved
**And** REST/OpenAPI behavior, lifecycle status, CI/governance semantics, submodule pins, and product projections do not change; brittle gates are owned by Story 11.16.

### Story 11.4: Consolidate Server transport, envelope, and route helper duplication

**Requirements:** Behavior preservation for FR43, FR47, FR51

As a maintainer,
I want the hand-written REST surface deduplicated without changing wire contracts,
So that route implementation remains maintainable and parity gates stay green.

**Acceptance Criteria:**

**Given** repeated `SafeProblem`, header/query readers, canonical-id validators, and result mappers exist across Server endpoint files
**When** shared Server helpers and table-driven status mapping are introduced
**Then** existing routes, response envelopes, ProblemDetails categories, status codes, and parity oracle expectations remain unchanged
**And** the OpsConsole secret-filter drift is closed by one shared detector.

### Story 11.5: Consolidate domain and provider helper duplication

**Requirements:** Behavior preservation for FR17, FR22–FR23, FR32–FR40

As a domain maintainer,
I want duplicated domain/provider helper logic centralized before platform adoption,
So that later package-boundary moves are smaller and safer.

**Acceptance Criteria:**

**Given** repeated payload tenant mapping, authorization mapping, provider adapter code, deterministic hashing, and stream-name checks exist
**When** shared Folders-local helpers are introduced
**Then** provider behavior, failure categories, metadata-only guarantees, and tests remain equivalent
**And** provider feature/correctness work, search optimization, and reserved-tenant decisions remain with their owning product or ADR stories rather than expanding this consolidation.

### Story 11.6: Consolidate CLI/MCP adapter core and secure bearer transport

**Requirements:** Behavior preservation for FR48–FR49, FR51; NFR42

As an adapter maintainer,
I want CLI and MCP shared plumbing deduplicated and bearer handlers hardened,
So that cross-surface parity remains consistent without copied code.

**Acceptance Criteria:**

**Given** CLI and MCP repeat JSON metadata, bearer handling, sourcing, parse, and pipeline logic
**When** shared adapter-core helpers are introduced
**Then** CLI/MCP behavior remains parity-oracle equivalent
**And** bearer-token handling rejects non-HTTPS non-loopback endpoints before token emission.

**Frozen-adapter scope (2026-11-10).** This story is safety and continuity work on the frozen legacy adapters. The bearer-transport guard (HXF-SEC-001) and the shared adapter core landed in `4403ef17`; no further adapter-core work is planned, and McpCli carries its own transport safety. Closure stays gated on Story 1.17, as the 11.6 spec records. Story 5.15 deletes the shared adapter core together with the legacy binaries.

### Story 11.7: Consolidate deterministic time, context, and path test helpers

**Requirements:** No direct product FR; NFR18–NFR20, NFR30–NFR33, NFR56

As a test maintainer,
I want duplicated deterministic clocks, tenant/claim contexts, and repository-path helpers moved into the testing library,
So that later refactors change production seams once and tests stay focused.

**Acceptance Criteria:**

**Given** duplicated `FixedTimeProvider`, tenant/claim context accessors, canonical path fixtures, and repository-root walkers exist
**When** canonical helpers are added to `Hexalith.Folders.Testing`
**Then** test projects consume one deterministic helper per concern, behavior and test intent remain unchanged, and moves preserve the relevant conformance references
**And** EventStore gateway doubles are owned by Story 11.17 and provider/repository fakes by Story 11.18.

### Story 11.8: Adopt Commons/EventStore primitives in the Folders domain

**Requirements:** No direct product FR; AR-CURRENT-07, AR-CURRENT-09

As a domain maintainer,
I want the domain library to consume shared platform primitives for platform-owned behavior,
So that Folders contains only folder-specific policy, aggregates, provider ports, and projections.

**Acceptance Criteria:**

**Given** platform prerequisites from Story 11.2 are pinned
**When** Folders adopts Commons/EventStore primitives
**Then** TenantAccess, telemetry, bounded metrics, cursor codecs, read-model stores, correlation sanitization, secret detection, deterministic hashing, authorized URL validation, and secret-store access move to shared abstractions
**And** `Dapr.Client` and `Octokit` are removed from the core domain package unless an explicit, documented package-boundary exception remains.

### Story 11.9: Delete Hexalith.Folders.ServiceDefaults and consume Commons.ServiceDefaults

**Requirements:** No direct product FR; AR-CURRENT-19–AR-CURRENT-21

As a hosting maintainer,
I want Folders to use shared service defaults,
So that local hosting, health probes, telemetry registration, and deployment docs match the platform.

**Acceptance Criteria:**

**Given** `Hexalith.Folders.ServiceDefaults` duplicates shared platform behavior
**When** the project is removed
**Then** Server/UI/Workers consume `Hexalith.Commons.ServiceDefaults`, Folders-specific readiness checks are moved into the owning host or deleted, probe paths are updated in code/docs/tests/deploy manifests, and all inventory gates are updated in lockstep.

### Story 11.10: Adopt EventStore admission and subscription-mapping seams

**Requirements:** FR41–FR42; AR-CURRENT-07, AR-CURRENT-16

As a platform maintainer,
I want Server and Workers to consume the platform EventStore admission and subscription-mapping seams,
So that Folders stops reimplementing domain-service request admission and event-subscription mapping.

**Acceptance Criteria:**

**Given** EventStore exposes the pinned admission and subscription-mapping seams from Story 11.2
**When** Server/Workers are refactored
**Then** authorization uses `IDomainServiceAdmissionStage` or the approved equivalent, obsolete local admission routing is deleted where safe, and `MapEventStoreDomainEvents` or its pinned equivalent replaces local subscription mapping
**And** REST parity, authorization ordering, lifecycle determinism, and worker behavior remain unchanged
**And** this story owns no transition-evidence, diagnostic, search-bridge, publication, search-client, or other product projection; those belong to Epics 4, 6, 10, 12 and Story 11.14 as declared.

### Story 11.11: Adopt FrontComposer user-context, token, OIDC, and shared-shell helpers

**Requirements:** FR36, FR52–FR56; AR-CURRENT-10, AR-CURRENT-19

As a UI maintainer,
I want the operations console to reuse FrontComposer identity and shell helpers,
So that user context, token relay, OIDC, and shell composition follow the shared platform contract.

**Acceptance Criteria:**

**Given** local user-context, token-relay, OIDC, test-auth, or shell helpers duplicate FrontComposer
**When** pinned shared helpers are adopted
**Then** tenant/folder authorization context and token boundaries remain equivalent, `FrontComposerShell` remains the Blazor Interactive Server layout, and no mutation, file-content, or secret boundary is weakened
**And** Fluent tables, controls, icons, loading, and layout primitives remain owned by Story 11.19.

### Story 11.12: Modernize the generated client and shared idempotency/ULID helpers

**Requirements:** FR3, FR43, FR50; AR-CURRENT-02

As a client maintainer,
I want the SDK generation pipeline aligned with the ecosystem's System.Text.Json and Commons helper direction,
So that packable client dependencies and idempotency behavior are stable.

**Acceptance Criteria:**

**Given** NSwag currently generates a Newtonsoft-based client and local idempotency/ULID helpers exist
**When** the client is regenerated on System.Text.Json after Story 1.17 is accepted
**Then** generation targets the approved v2 Contract Spine, idempotency hash regression vectors pass, ProblemDetails parsing remains canonical, Commons helpers replace local ULID/hash logic where available, Newtonsoft leaves the packable surface, and generated files remain build-generated rather than hand-edited
**And** no supported client target, sample, or package silently selects historical v1.

**Audit acceptance (2026-11-20).** Run the generation regression in a private output directory for both NSwag and its postprocessor. Compare final bytes with the tracked client and observe its hash through a normal and an interrupted generator run. A concurrent compilation must always see the original tracked bytes. The current generator can take this isolation fix as maintenance before v2 approval.

### Story 11.13: Delete obsolete local code and synchronize planning/maintenance documents

**Requirements:** No direct product FR; AR-CURRENT-09, AR-CURRENT-19, AR-CURRENT-21

As a maintainer,
I want obsolete local implementations deleted and affected planning/maintenance documents synchronized,
So that the adopted module boundary has one maintained source per concern.

**Acceptance Criteria:**

**Given** Stories 11.8–11.12 and 11.14 have landed
**When** cleanup executes
**Then** superseded local code/tests are deleted or re-pointed and affected maintenance/planning references are synchronized without rewriting completed evidence or lifecycle history
**And** no local ServiceDefaults project, shared TenantAccess/cursor/read-model/telemetry/secret/correlation copy, hand-rolled EventStore subscription mapping, or duplicated FrontComposer shell/auth/token helper remains where an adopted shared API exists
**And** ADR decisions remain owned by Story 11.20 and final boundary/gate verification by Story 11.21.

### Story 11.14: Adopt Memories publication and search-client seams

**Requirements:** FR58; AR-CURRENT-18

As a platform maintainer,
I want Folders to consume pinned Memories publication and search-client seams,
So that local egress/client plumbing can be removed without transferring product ownership.

**Acceptance Criteria:**

**Given** Story 11.2 records available compatible Memories seams
**When** Workers and Server adopt them
**Then** existing publication identity, retryability, redaction, tenant routing, and query-client behavior remain contract-compatible and obsolete local wrappers are removed
**And** Epic 10 retains search-bridge/hydration/product ownership and Epic 12 retains durable egress/reconciliation ownership; this story cannot claim either projection or FR58 complete.

### Story 11.15: Maintain the DCP-capable cross-repository verification lane

**Requirements:** No direct product FR; NFR79–NFR84; AR-CURRENT-20, AR-CURRENT-22

As a platform verifier,
I want one maintained DCP-capable lane across the root-declared platform repositories,
So that durable sidecar and cross-repository behavior can be proven against compatible pins.

**Acceptance Criteria:**

**Given** a story declares DCP/live-sidecar evidence and its owning repositories, versions, configuration, and data components are known
**When** the lane runs
**Then** it records exact pins, composition, commands, results, persisted-state assertions, restart boundaries, and sanitized diagnostics without silently falling back to mocks or unavailable seams
**And** a blocked or degraded lane is reported honestly and cannot serve as positive completion evidence for product Epics 4, 6, 10, or 12.

### Story 11.16: Replace brittle governance and CI pins with behavioral gates

**Requirements:** No direct product FR; NFR70–NFR73; AR-CURRENT-03–AR-CURRENT-05

As a release maintainer,
I want governance and CI checks to verify behavior rather than fragile text or fixed counts,
So that legitimate refactors do not weaken or accidentally bypass release controls.

**Acceptance Criteria:**

**Given** approval, route, package, E2E, accessibility, no-filter, forbidden-substring, and generated-inventory rules exist
**When** their conformance gates are refactored
**Then** each rejects its unsafe behavioral counterexample, consumes generated denominators where applicable, preserves fresh named approvals and blocking full-lane coverage, and does not hard-code stale story/test counts
**And** the previous governed behavior remains green or an exact regression is reported; no gate is removed, narrowed, skipped, or made fail-open.

### Story 11.17: Consolidate EventStore gateway doubles and rejection conformance

**Requirements:** FR43–FR44; AR-CURRENT-07

As a test maintainer,
I want one rejection-propagating acceptance-path gateway double and one clearly limited recording double,
So that tests cannot turn rejected production behavior into false acceptance evidence.

**Acceptance Criteria:**

**Given** duplicate or flattening `IEventStoreGatewayClient` doubles exist
**When** they are consolidated into `Hexalith.Folders.Testing`
**Then** the canonical acceptance double propagates `DomainServiceWireResult` rejection as the canonical gateway exception/result, the recording double is documented as request-shape evidence only, and named negative doubles remain explicit
**And** an automated allowlist/conformance guard rejects new ad-hoc gateway doubles and behavioral tests prove both accepted and rejected paths without claiming a double is deployed production evidence.

### Story 11.18: Consolidate provider and repository fakes in Folders.Testing

**Requirements:** Behavior preservation for FR18–FR23 and FR37–FR40; NFR47–NFR51

As a test maintainer,
I want reusable provider and repository fakes centralized with explicit evidence limits,
So that unit tests remain deterministic without being mistaken for production persistence or provider proof.

**Acceptance Criteria:**

**Given** duplicated recording providers, in-memory repositories, and provider-result fixtures exist
**When** canonical fakes are introduced
**Then** equivalent replay, conflict, known failure, timeout/unknown, cancellation, and sensitive-data assertions remain configurable and deterministic across test projects
**And** each fake is named/documented as non-production evidence, production registration guards remain intact, and no product story may satisfy its real-path acceptance floor from these fakes alone.

### Story 11.19: Adopt Fluent UI tables, controls, icons, loading, and layout primitives

**Requirements:** FR36, FR52–FR56; NFR65–NFR69; UX-DR1–UX-DR39

As a UI maintainer,
I want the operations console to use shared Fluent UI and FrontComposer visual primitives,
So that the read-only experience is accessible and consistent below the shell.

**Acceptance Criteria:**

**Given** local tables, controls, icons, loading/copy/banner components, or undefined shell classes duplicate shared primitives
**When** they are replaced
**Then** tables use `FluentDataGrid`, interactive elements use approved Fluent components, multi-section pages use accessible composition, loading/redaction/status behavior remains equivalent, and no mutation or file-content path appears
**And** the full E2E and WCAG 2.2 AA lanes remain blocking and un-narrowed across responsive and 125/150/200-percent zoom checks.

### Story 11.20: Record AppHost, ServiceDefaults, query-handler, and tenant-semantic ADRs

**Requirements:** No direct product FR; AR-CURRENT-03, AR-CURRENT-09, AR-CURRENT-19–AR-CURRENT-21

As an architecture reviewer,
I want the four platform-boundary decisions recorded in focused ADRs,
So that future maintainers understand the approved exceptions and ownership choices.

**Acceptance Criteria:**

**Given** implementation evidence and named decision authorities exist
**When** the ADRs are authored or amended
**Then** AppHost/Aspire composition, ServiceDefaults deletion/adoption, query-handler conformance, and reserved-tenant semantics each record context, decision, alternatives, consequences, owner, approval, and affected contracts
**And** an ADR does not retroactively manufacture implementation evidence, change lifecycle status, or transfer product-projection ownership from Epics 4, 6, 10, or 12
**And** scheduling records Story 11.20 after Stories 11.9 and 11.13.

### Story 11.21: Run final boundary, package, test, E2E, accessibility, and governance verification

**Requirements:** No direct product FR; NFR70–NFR73; AR-CURRENT-22–AR-CURRENT-23

As a release reviewer,
I want Workstream 11 closed by one traceable verification pass,
So that the refactored platform boundary is demonstrably equivalent and honestly governed.

**Acceptance Criteria:**

**Given** Stories 11.13–11.20 are complete, including the DCP-capable Story 11.15 lane and required ADRs
**When** final verification runs
**Then** project/reference boundaries, Debug/project-reference and Release/NuGet builds, package inventories, generated v2 contracts, focused tests, full E2E, WCAG 2.2 AA, governance approvals, workflow-conformance gates, and documentation consistency are recorded with exact commands and results
**And** failures or unavailable external lanes remain explicit blockers, no lifecycle history is rewritten, and this enabling verification is not counted as product-capability completion.

## Epic 12: Durable Repository-Backed Round Trip

Authorized developers and AI agents can persist folder lifecycle and file content across process restart, retrieve authoritative content, complete a real Git commit, observe terminal task and projection state, and recover asynchronous indexing delivery without NoOp, unavailable, in-memory, seed-only, or fake-backed substitutions.

**FRs:** Durable substrate for FR2, FR11, FR18, FR24, FR29, FR32, FR37, FR39–FR46, and FR58.

**Boundary:** Epic 12 owns durable source events, authoritative content/state, restart replay, task completion, real Git persistence, durable mutation idempotency, and recoverable egress. Product transition, diagnostic, and search projections remain owned by Epics 4, 6, and 10.

**Prerequisite posture:** OQ2 file policy and OQ4 provider compatibility retain approved authority; OQ3 `1.0.0` is historical and superseded by the Story 1.17/A6b v2 matrix. The completed EventStore 6.6 payload-version and upcaster capability needs a pinned Folders compatibility acceptance record before Story 12.1; production recovery capability remains an external prerequisite for the dependent hardening work.

### Story 12.1: EventStore-backed folder repository, retire NoOp, and implement projection replay

**Requirements:** FR11, FR39; NFR79–NFR81; AR-CURRENT-06–AR-CURRENT-09

As an authorized repository-backed folder user,
I want folder and organization state persisted through EventStore and replayed into projections,
So that accepted lifecycle operations survive process restart and Production can boot without a NoOp repository.

**Acceptance Criteria:**

**Given** `EXT-ES-EVENT-EVOLUTION` accepts a pinned EventStore 6.6 revision with passing Folders compatibility checks, A6b approves the v2 authorization matrix, and A8 releases the execution hold
**When** the real REST → EventStore gateway → processor → authorization gate → repository path accepts folder or organization behavior
**Then** versioned metadata-only events append durably, `IFolderRepository` and required organization state rebuild from ordered/upcast streams, `/project` consumes events rather than returning 501, the ADR-0001 `DomainResult.NoOp()` path is retired, and Production boots with a real registration
**And** empty-checkpoint replay, host restart, append conflict/reread, equivalent/conflicting idempotency, wrong-tenant/authorization denial, corrupt/unavailable store, timeout, supported event-version evolution, and sensitive-data exclusion are proven
**And** NoOp, in-memory, seed-only, unavailable, safe-empty, or fake-only evidence cannot satisfy completion.

**Given** concurrent writers or a stale aggregate version
**When** D-11 admission and append execute across supported replicas
**Then** EventStore is the sole writer and command-state plus event append is transactional; one conflict permits at most one bounded full authorization-and-domain re-evaluation before append
**And** blind append, provider-effect replay, or unbounded retry is forbidden, while exhausted conflict maps to HTTP `409`, CLI exit `77`, and MCP `concurrency_conflict` with multi-replica evidence.

**Given** retained historical events and the accepted EventStore 6.6 capability
**When** event type and payload versions are validated
**Then** each persisted full CLR `EventTypeName` is inventoried as an immutable Folders storage identifier, and `PayloadVersion` is separate from EventStore `MetadataVersion`; an absent stamp means version 1 only under EventStore 6.6's declared-version rules
**And** registered upcasters cover supported changes without rewriting retained bytes, historical aliases have byte fixtures when they exist, and unknown Folders stream events or unsupported known versions fail closed before state or projection advancement.

### Story 12.2: Durable projections and task-completion pipeline

**Requirements:** FR31, FR39, FR45–FR46; NFR79–NFR81

As an authorized task actor,
I want lifecycle/task projections and terminal task completion persisted durably,
So that accepted work reaches trustworthy status after restart.

**Acceptance Criteria:**

**Given** Story 12.1 supplies durable ordered source events
**When** lifecycle, lock, workspace, cleanup, task, and commit-status projections consume new events or replay from an empty checkpoint
**Then** their deterministic state, checkpoints, freshness, terminal task result, retry eligibility, and failure/recovery evidence persist across restart and duplicate delivery
**And** tenant isolation, authorization denial, event duplication/order conflict, corrupt/unavailable state, timeout, empty stream/checkpoint, and retention boundaries produce safe canonical behavior with metadata-only evidence
**And** transition-evidence, seven diagnostics, and search-bridge projections remain owned by Epics 4, 6, and 10; in-memory, seed, unavailable, NoOp, safe-empty, or fake-only proof cannot complete this story.

**Given** `EXT-ES-EVENT-EVOLUTION` is accepted and retained history includes every governed payload generation
**When** an empty-checkpoint rebuild runs
**Then** it traverses every retained upcaster chain and every entry in the closed missing-version registry to produce current-semantic read models
**And** historical event bytes are never rewritten or silently reclassified.

### Story 12.3: Durable workspace file-content store and content-read source

**Requirements:** FR32–FR35, FR38; NFR79

As an authorized workspace actor,
I want staged and committed file content stored durably and read from one authoritative source,
So that mutations, context queries, and commits operate on verified content after restart.

**Acceptance Criteria:**

**Given** Story 12.1 supplies durable folder streams and current authorization plus OQ2 file-policy version `1.1.0` passes
**When** bounded inline or streamed add/change/remove content is staged, retrieved, restarted, or replayed
**Then** content and metadata persist in the approved store, server-side hashes and byte/media metadata are verified, task/lock/version identity is enforced, deleted content is unavailable, and context reads use this authority rather than a derived index
**And** wrong-tenant/authorization denial, traversal/symlink/case boundary, binary/oversize/encoding limits, conflicting replay, corrupt/missing content, timeout/cancellation, restart, and retention/deletion evidence are attached without content in events/audit/telemetry
**And** discarded, memory-only, seed, unavailable, safe-empty, NoOp, or fake content cannot satisfy completion.

**Given** operational values are classified confidential
**When** durable workspace content/state is recorded
**Then** only Story 12.7 tokens or non-reversible opaque provider handles are durable
**And** direct Dapr/database domain writes, sealed reversible values, and durable working-copy cleartext are rejected.

### Story 12.4: Real Git commit executor and provider write path

**Requirements:** FR18, FR37, FR39–FR40; NFR23, NFR79

As an authorized lock-owning task actor,
I want staged durable changes applied and committed to the bound remote/ref,
So that repository-backed work produces a provider-confirmed durable commit.

**Acceptance Criteria:**

**Given** Stories 12.1–12.3 and 12.7 provide durable state/content plus the confidential-value boundary, Stories 3.11 and 3.13 provide production-registered provider-private mutation/commit/status adapters, and the selected provider binding/ref policy is current
**When** the real GitHub or Forgejo write executor applies durable staged changes and commits through the selected provider seam
**Then** `NotImplementedException`/fake workspace executors are replaced, the executor composes rather than reimplements provider-private transports, exactly one eligible provider mutation occurs, provider-confirmed commit identity is persisted, the task/projections reach the correct clean terminal state, and the provisioning process manager is wired where required
**And** denial/wrong-tenant, lock/ref/path conflict, equivalent/conflicting replay, known provider failure, timeout/cancellation or unknown post-dispatch outcome, restart, and content/metadata boundary evidence prove no blind duplicate commit
**And** mocks, fake Git, NoOp, in-memory, seed, unavailable, or safe-empty evidence cannot satisfy completion.

**Given** a confidential target or writer identity
**When** the executor evaluates provider capability before admission
**Then** writer identity uses the immutable canonical Story 12.7 token and the target executes only through a capability-proven `opaque-handle-restartable` provider operation
**And** any `cleartext-required` operation fails before admission with HTTP `422` and code `confidential_operation_not_durable`.

**Audit acceptance (2026-11-20).** Persist a stable pending operation through EventStore before invoking the remote writer. Exercise the normally registered executor first on a disposable Forgejo repository with qualified transport, a real lock and staged bytes. Stop the executor after remote acceptance and before local confirmation, then resume with the same operation identity. Verify the remote ref, exact bytes, one logical commit and one terminal task result. Record which provider was exercised. Story 3.14 owns the full create/bind journey after this executor is available.

### Story 12.5: At-least-once Memories egress and reconciler

**Requirements:** FR58; NFR79–NFR80; AR-CURRENT-18

As an authorized search/indexing consumer,
I want durable mutation/commit events delivered to Memories with recoverable at-least-once semantics,
So that indexing outages never roll back file truth and missed delivery can reconcile safely.

**Acceptance Criteria:**

**Given** Stories 12.1–12.3 and 12.7 provide durable source events/content-state metadata and the confidential-value boundary, Story 10.6 provides C9-safe documents, and the Epic 9 route is configured
**When** commit-then-append publication, duplicate delivery, outage, restart, or reconciliation occurs
**Then** an outbox/checkpoint or equivalent durable mechanism preserves ordered egress intent, stable CloudEvent/idempotency identity prevents duplicate logical index units, failures expose retry/reconciliation status, and committed Folders truth is never rolled back
**And** tenant routing, authorization/policy outcome, removal/archive, duplicate/conflict, Memories failure, timeout/unknown acknowledgement, poison/boundary, empty-checkpoint replay, restart, and metadata-only C9 exclusion are proven
**And** in-memory queues, fire-and-forget, seed, NoOp, unavailable, safe-empty, or fake-only evidence cannot satisfy completion.

**Given** a mutation carries confidential operational values
**When** the Memories egress document, broker message, bridge state, or retry evidence is built
**Then** the Story 12.7 tokenizer supplies the immutable canonical token and cleartext never enters the outbox, broker, bridge, or retry evidence
**And** restart and duplicate-delivery proof preserves token identity without creating a reversible copy.

**Audit acceptance (2026-11-20).** Exercise both a changed entry and a removal through the normal Workers subscription. Acknowledge only once retryable work is durably recoverable, or return a retryable delivery result. After a transient publish refusal and worker restart, restore Memories. Verify that the same logical publication identity converges on one live entry or its removal, and that the pending count and oldest pending age drain.

### Story 12.6: Implement durable all-mutations idempotency and expired-key precedence

**Requirements:** FR3, FR41–FR42; NFR17–NFR19; AR-CURRENT-16

As an authorized Contract Spine caller,
I want every mutation to use durable tenant-scoped idempotency with unambiguous expiry precedence,
So that retries cannot duplicate work and an expired key can never silently execute as new intent.

**Acceptance Criteria:**

**Given** Story 12.1 supplies durable Folder/Organization state and the approved EventStore admission/retention design is available
**When** any generated Contract Spine mutation receives a new, live-equivalent, live-different, expired-equivalent, or expired-different key—or any read receives an idempotency key
**Then** exactly one eligible intent executes; live equivalent returns the same logical result, live different returns canonical conflict, every expired case returns `idempotency_key_expired` before protected work regardless of intent, and reads return `idempotency_key_not_allowed`
**And** durable consumed-key evidence survives result compaction, host restart, clock boundaries/rollback, concurrency races, and state drift without retaining or revealing protected prior intent
**And** every mutation/read cell is generated from the current C13 denominator and proves authorization-before-disclosure, tenant isolation, conflict/expiry precedence, unavailable/corrupt state, timeout/crash windows, no duplicate provider/event/file/commit/audit effects, and metadata-only leakage exclusion
**And** no in-memory, fake, seed, unavailable, NoOp, safe-empty, source-text-only, or component-only evidence can close OQ8 or this story.

**Given** reservation, pending, recoverable, unknown, terminal, and expired admission states are exercised across supported replicas
**When** hosts or sidecars restart, records compact, or concurrent requests race
**Then** EventStore-owned admission state, fencing, checkpoints, and minimal expired tombstones converge without resurrecting a consumed key
**And** OQ8 runtime evidence is produced after Story 12.6 rather than being treated as its prerequisite.

**Given** the version-2 execution manifest
**When** Story 12.6 is scheduled at rank 21
**Then** accepted-terminal `OQ8-DESIGN`, not `OQ8-EVIDENCE`, is its design prerequisite
**And** rank-50 `OQ8-EVIDENCE` follows Story 12.6.

**Execution model:** Story 12.6 retains its ratified cross-repository parent ID. Delivery assigns the following bounded slices and does not treat component-only completion as parent closure.

**Single-session slices:**

- `12.6-A` — Implement EventStore admission record states, partitioning, fencing, and trusted descriptor contract.
- `12.6-B` — Implement live-equivalent/live-conflicting replay and current-authorization revalidation.
- `12.6-C` — Implement expiry precedence, tombstone compaction, monotonic-time behavior, and retention boundaries.
- `12.6-D` — Integrate generated v2 mutation descriptors and read-side key rejection across Folders.
- `12.6-E` — Prove restart, multi-replica race, crash-window, duplicate-effect, and OQ8 evidence scenarios.

### Story 12.7: Protect Confidential Operational Values

**Requirements:** FR38, FR55; NFR8, NFR54, NFR77; AR-CURRENT-12

As a security-conscious tenant and operator,
I want confidential metadata replaced by irreversible tenant-scoped correlation tokens before persistence,
So that durable systems can correlate protected values without storing recoverable cleartext.

**Acceptance Criteria:**

**Given** a C9-classified confidential value is presented to an operation
**When** the request reaches the EventStore event-write confidentiality boundary
**Then** an approved versioned tenant-scoped HMAC tokenizer replaces it before command admission, event persistence, audit, telemetry, projection, index egress, or diagnostic emission
**And** the same event-write tokenizer supplies the canonical token to events, evidence, lock identity, Memories egress, and exports
**And** no EventStore record, secret store, working copy, retry record, backup, or other durable facility receives cleartext, ciphertext, an encrypted reversible form, or sufficient material to reconstruct the value.

**Given** a tokenization key rotates or an input matches an older alias
**When** correlation is evaluated during the governed overlap window
**Then** alias-safe matching produces the approved immutable correlation identity without rewriting historical events or revealing the input
**And** active-key aliases change atomically and an old alias retires only after live alias coverage plus every old lease and retry has closed
**And** expiration or removal of an alias fails safely without converting withheld data into missing or visible data.

**Given** a requested operation would require later recovery, unsealing, or provider use of confidential cleartext
**When** capability validation runs
**Then** provider operations are classified as `opaque-handle-restartable` or `cleartext-required`, and a `cleartext-required` operation fails before idempotency admission or any durable side effect with HTTP `422` and code `confidential_operation_not_durable`
**And** product/UI text does not promise that any actor, including a tenant administrator, can reveal or recover the value.

**Given** tokenized evidence is returned to an authorized diagnostic surface
**When** disclosure state is rendered
**Then** only the correlation reference is exposed and the state is `withheld`, distinct from visible, redacted, unknown, and `Missing`
**And** `redacted` copy states that policy hides an otherwise durable value, while `withheld` states that no durable cleartext exists to reveal
**And** no raw provider/repository/ref/task locator is treated as authority.

**Given** held locks, staged work, restart/replay, key rotation, provider handoff, and index publication are tested
**When** sentinel confidential values traverse the real durable path
**Then** token identity remains stable where policy allows correlation and no sentinel cleartext or reversible form appears in events, state, logs, traces, metrics, audit, projections, files, queues, indexes, or errors
**And** held-lock rotation, restart/replay, collision handling, transient-memory, and sentinel tests are included in the A5/C9 evidence
**And** completion requires deployed evidence rather than fake, in-memory, seed, or source-inspection-only proof.

**Given** the execution manifest is regenerated
**When** Story 12.7 is scheduled
**Then** it follows Story 12.1 and the approved A5/C9/PD8 decision and precedes Stories 12.4 and 12.5
**And** every dependency uses a strictly lower rank unless it is accepted terminal with evidence.

**Execution model:** Story 12.7 is the mandated PD8 acceptance aggregate. The tokenizer, durable boundary, consumers, and proof are delivered as separate focused slices under the unchanged parent identity.

**Single-session slices:**

- `12.7-A` — Implement the versioned tenant-scoped HMAC tokenizer and immutable token schema.
- `12.7-B` — Implement alias-safe key rotation and correlation matching without historical rewrites.
- `12.7-C` — Enforce fail-before-admission operation-capability classification for recoverable-cleartext requirements.
- `12.7-D` — Integrate the token-only event-write boundary and `withheld` disclosure into durable consumers.
- `12.7-E` — Prove sentinel, held-lock rotation, restart/replay, provider handoff, and index-egress safety.

## Epic 13: Security and Operational Hardening

Release stakeholders can close ratified security and operational-truth defects on capabilities that already claim to work. Epic 13 is release-blocking hardening, excluded from product-completion metrics, and does not duplicate Workstream 11.

**FRs:** No new product FR scope.

**NFRs:** Release-blocking coverage for NFR74–NFR84 and related security, reliability, recovery, and capacity requirements.

### Story 13.1: Forgejo SSRF egress guard for private and metadata IPs

**Requirements:** No new product FR; NFR75, NFR84

As a security operator,
I want Forgejo readiness egress blocked from private, loopback, link-local, and cloud-metadata destinations,
So that tenant-controlled base URLs cannot turn the service into an SSRF proxy.

**Acceptance Criteria:**

**Given** an authorized Forgejo readiness request contains or resolves an endpoint
**When** DNS resolution and connection establishment occur through the production HTTP transport
**Then** scheme/host/port policy and `ConnectCallback`-level IP checks reject loopback, RFC1918/private, link-local, multicast, unspecified, rebinding, redirect, and provider-metadata destinations before credentials or HTTP bytes are sent
**And** allowed public endpoints, denial, DNS failure, timeout, IPv4/IPv6 and redirect boundaries, tenant isolation, safe audit, and sensitive-value exclusion are proven in deployed transport tests.

**Given** Octokit or Forgejo readiness and later provider calls
**When** the shared S-9 destination policy resolves and connects
**Then** every normalized address is checked, the approved address is connect-pinned, TLS validates the original host, `UseProxy=false`, and credential-bearing redirects are rejected
**And** approved private-destination exceptions are explicit, bounded, and covered together with credential sentinels by positive and negative tests.

**Audit acceptance (2026-11-20).** Resolve the actual GitHub and Forgejo HTTP handlers through production registration. In a controlled transport fixture, configure a proxy and a cross-authority redirect. Verify the approved direct connection and that neither the proxy nor the redirect destination receives a credential-bearing request. Run this check for the selected provider before enabling live writes.

### Story 13.2: Fail-safe fallback authorization policy and sidecar-only app port

**Requirements:** FR9–FR10; NFR74, NFR76, NFR84

As a security operator,
I want fallback authorization to deny safely and the application port reachable only through the Dapr sidecar boundary,
So that missing policy or network bypass cannot expose Folders operations.

**Acceptance Criteria:**

**Given** route authorization metadata is absent/malformed or a caller attempts direct app-port access
**When** the deployed Server evaluates policy and network exposure
**Then** fallback policy denies, only liveness is publicly exposed, Dapr callback listeners are loopback-isolated, and authenticated/authorized sidecar traffic retains canonical behavior
**And** missing policy, wrong app ID, direct public or pod-network access, wrong tenant, timeout/sidecar failure, startup misconfiguration, and port-boundary evidence are attached with one safe denial audit and no hidden-resource leak.

**Given** a protected workload is deployed with a Dapr sidecar
**When** app-token authentication is configured
**Then** the same per-workload Kubernetes secret is bound to `dapr.io/app-token-secret` and application `APP_API_TOKEN`, and `dapr-api-token` is compared in constant time
**And** absent, wrong, missing, and correct secret behavior is proven together with mTLS, app-ID, topic, public-ingress, and direct-pod denial controls.

**Given** bearer credentials or authoritative authorization evidence are evaluated
**When** transport is not HTTPS/approved loopback or authority is stale, malformed, conflicting, or unavailable
**Then** credentials are rejected before application handling and protected work returns the v2 authority-unavailable `503` rather than treating unavailable evidence as a negative fact
**And** a fresh negative authorization fact remains the distinct non-retryable safe-denial `404`.

### Story 13.3: Credential file 0600 permissions

**Requirements:** No new product FR; NFR77, NFR84

As a security operator,
I want credential-bearing files created with owner-only permissions,
So that local or mounted credentials cannot be read by unrelated principals.

**Acceptance Criteria:**

**Given** CLI, MCP, development, test, or deployment tooling creates an approved credential file
**When** the file is first written, replaced, restored, or checked at startup
**Then** Unix mode is `0600` before secret content becomes observable, unsafe existing permissions fail closed or are repaired only under explicit policy, and logs/errors never expose the value
**And** positive, denied owner/group/world access, symlink/race, replacement, non-Unix behavior, timeout/I/O failure, and secret-sentinel evidence are attached.

### Story 13.4: Real readiness snapshot source and UI health endpoints

**Requirements:** FR7, FR17, FR31, FR46; NFR81, NFR84

As an operator,
I want readiness and UI health to reflect real deployed dependencies,
So that orchestration never reports healthy from a seed or placeholder source.

**Acceptance Criteria:**

**Given** Stories 12.1–12.2 and 13.2 supply durable state and the fail-safe authorization boundary, and Server, Workers, UI, EventStore, provider, Memories, state-store, and sidecar dependencies have defined readiness semantics
**When** the production snapshot source and UI health endpoints are queried
**Then** current dependency state, freshness, safe reason, and degraded/unavailable posture are reported without secrets, and startup/readiness gates do not substitute an in-memory or constant-success source
**And** healthy, degraded, failed, timeout, stale, restart, wrong-tenant protected detail, and probe-boundary evidence are proven against deployed composition; fake-only or safe-success evidence cannot close the story.

**Audit acceptance (2026-11-20).** Run the standard Server and Workers compositions. Make Tenants unavailable and stall a projection past the configured lag bound. Inspect `/ready` for both conditions and after recovery. A missing or old observation must have an explicit freshness or availability state. Liveness must remain independent of those dependency results.

### Story 13.5: Wire alert instruments and production Dapr state store and resiliency

**Requirements:** No new product FR; NFR79–NFR80, NFR82

As an operations engineer,
I want declared alerts and production Dapr persistence/resiliency components actually wired,
So that failures are observable and stateful services use governed retry/timeout behavior.

**Acceptance Criteria:**

**Given** Stories 12.1–12.2 supply durable state and `EXT-ES-RECOVERY` publishes PostgreSQL v2 actor-state compatibility and recovery capability, and five alert instruments plus production `statestore`/Resiliency requirements are declared
**When** the deployed topology starts and representative success/failure conditions execute
**Then** each instrument emits bounded tenant-safe signals with documented thresholds/routing, authoritative state uses highly available PostgreSQL `state.postgresql` v2, pub/sub uses a separate durable replicated broker, and resiliency policies apply only approved retries, timeouts, and circuit behavior
**And** Redis is never the authoritative state store
**And** alert-fire/recovery, store restart, conflict, outage, timeout, retry exhaustion, tenant isolation, configuration-boundary, and sensitive-label evidence are attached without using in-memory or fake components as production proof.

### Story 13.6: Rate limiting, timeouts, body caps, and sensitive-value filter convergence

**Requirements:** FR33–FR35, FR38, FR55; NFR25–NFR36, NFR73, NFR78, NFR84

As a security and reliability operator,
I want one enforced request-resource policy and one sensitive-value detector across hosts,
So that abusive input is bounded and redaction cannot drift between surfaces.

**Acceptance Criteria:**

**Given** REST, worker callbacks, UI backend calls, CLI/MCP transport, logs, audit, diagnostics, and errors process untrusted input or metadata
**When** production rate limits, operation timeouts, request/body caps, and the converged sensitive-value filter run
**Then** excess work is rejected with stable safe results before expensive/provider/content effects, cancellation propagates within policy, and all output channels redact the same sentinel corpus
**And** below/at/above-limit, burst/concurrency, slow-body, cancellation/timeout, wrong-tenant denial, filter false-positive/negative, encoding/normalization, and deployed-host evidence are attached without weakening C4 or canonical error semantics.

**Given** provider calls encounter quota pressure or untrusted repository/workspace content reaches a rendering, path, command, or template boundary
**When** rate-limit and content-neutralization controls run
**Then** I-8 tenant and global provider token buckets enforce bounded retry/backoff behavior, a bounded synthetic 429 storm proves bounded queues and timely signaling, and content cannot control commands, escape paths, inject templates, or render active payloads
**And** provider rate-limit chaos and the named content-neutralization policy become real gates rather than reference-only targets.

### Story 13.7: Deliver the Supported Production Profile and Recovery Drill

**Requirements:** No new product FR; NFR74–NFR84; AR-CURRENT-20, AR-CURRENT-22

As a security, operations, and release stakeholder,
I want one supported production profile deployed, restored, and measured under failure,
So that hardening, durability, recovery, and capacity claims rest on reproducible production evidence.

**Acceptance Criteria:**

**Given** Stories 13.1–13.6 and 12.1–12.2 are accepted and `EXT-ES-RECOVERY` publishes versioned, digest-bound PostgreSQL v2 actor-state, physical-backup, recovery-safety-export, and restored-backup-admission capabilities
**When** production and preproduction profiles are rendered and the preproduction profile is deployed
**Then** both provide stable app IDs, Dapr mTLS/default-deny policy, per-workload app-token callback-listener isolation, resource envelopes, topology spread, and disruption budgets; the deployed profile has at least two replicas each for EventStore, Server, Workers, and UI, external highly available PostgreSQL v2 transactional actor state, and a separate durable Redis Streams-compatible broker
**And** fail-start validation rejects missing or unsafe configuration, while Dapr control plane, ingress, database endpoint/pooler, and durable broker have no unsupported singleton dependency.

**Given** the supported profile starts, scales, restarts, and loses individual dependencies
**When** readiness, convergence, and alert evidence is collected
**Then** readiness reflects real dependency health, replicas converge on one authoritative state within the approved bound, and every release-significant metric/alert demonstrates emission, ownership, routing, and fault-path recovery
**And** no positive claim relies on configuration, seed data, in-memory state, NoOp, fake, or safe-success substitutes.

**Given** continuous WAL/PITR and encrypted daily recovery points are copied to the independent recovery region/account
**When** a total serving-region loss drill executes
**Then** EventStore authoritative state meets RPO ≤5 minutes and RTO ≤4 hours, including separately controlled key recovery and pre-authorized recovery capacity
**And** recovery points are retained for 35 days; same-region-only backups or a logical export alone cannot satisfy the drill.

**Given** EventStore publishes the recovery-safety export
**When** the export is produced, transferred, monitored, or restored
**Then** it is signed by a separately controlled KMS signer, carries a monotonic watermark, retains active-hold state, and emits an alert when lag exceeds five minutes
**And** export gap, corruption, loss, incompatible control state, or failed key custody blocks recovery admission.

**Given** committed deletion and legal-hold dispositions exist after the restored backup point
**When** restored-backup admission evaluates the signed recovery-safety export
**Then** it verifies the integrity chain and monotonic watermark, reapplies later dispositions idempotently, rebuilds projections, and fails closed before traffic on any gap or corruption
**And** it restores required control state and reconciles rebuilt projections before traffic; the metadata-only export remains an evidence mechanism rather than a second domain-write API.

**Given** the restored profile is available
**When** OQ12 and OQ13 verification runs against the same commit and declared environment
**Then** edge security covers safe denial, endpoint validation, credentials, untrusted content, real readiness, alerts, backup/restore, and regional loss
**And** the already-approved C1/C4/C5 plus SM4/SM5 performance and capacity envelope passes without redefining it.

**Given** release evidence is assembled
**When** each artifact is classified
**Then** every item is marked automated, operational, approval-bound, or reference-pending with a named owner and exact source/digest
**And** Story 13.7 extends `backup-restore.md`, ADR 0007 I-10/I-11, the required runbook/ADR section inventory, and metadata-only negative controls
**And** it produces distinct OQ12 and OQ13 evidence packages for their separate approver role sets without claiming that admission or target mechanisms alone are evidence.

**Given** the execution manifest is regenerated
**When** Story 13.7 is scheduled
**Then** it follows Stories 13.1–13.6, Stories 12.1–12.2, and `EXT-ES-RECOVERY`
**And** its execution rank is strictly later than every unresolved prerequisite.

**Audit acceptance (2026-11-20).** Inspect the rendered EventStore, Server and Workers workloads for paired sidecar and application callback-token secret references. Verify authorized actor callbacks on the deployed profile. Use disposable provider operations and the durable services for latency, throughput and projection-lag measurements, then time the regional recovery exercise against the documented RPO and RTO.

**Execution model:** Story 13.7 is a release acceptance aggregate spanning platform implementation, an operational drill, and approval evidence. No agent receives the whole parent as one development session.

**Single-session slices:**

- `13.7-A` — Author and validate supported-profile Kubernetes manifests, replica floors, topology spread, disruption budgets, and startup-override rejection.
- `13.7-B` — Integrate external PostgreSQL v2 actor state and the separate durable Redis Streams-compatible broker; prove readiness and convergence.
- `13.7-C` — Wire metric/alert ownership and fault-path emission for the supported profile.
- `13.7-D` — Configure cross-region WAL/PITR, encrypted recovery points, independent key custody, and recovery-safety export storage.
- `13.7-E` — Implement restored-backup admission, integrity/watermark verification, disposition replay, and fail-closed corruption behavior.
- `13.7-F` — Execute and record the total-region-loss drill against the RPO/RTO boundary.
- `13.7-G` — Run same-commit OQ12/OQ13 security and capacity verification and assemble classified approval evidence.
