# Provider Integration and Contract Testing

This document describes how Hexalith.Folders integrates with Git providers, how provider capability,
readiness, retryability, and failure evidence are modelled, and how the **GitHub** and **Forgejo** adapters
differ. It **reflects** the contracts — the provider port `IGitProvider`, the capability model under
`src/Hexalith.Folders/Providers/Abstractions/`, the GitHub adapter under
`src/Hexalith.Folders/Providers/GitHub/`, the Forgejo adapter under
`src/Hexalith.Folders/Providers/Forgejo/`, and the readiness query sources under
`src/Hexalith.Folders/Queries/ProviderReadiness/` — it never redefines them. Every example uses opaque
synthetic identifiers (for example `provider-001`, `tenant-001`, `correlation-001`) and placeholder hosts
only.

The API/SDK/CLI/MCP consumer manuals are already published by Story 7.13 — cross-link, not redefined here:
[`docs/sdk/api-reference.md`](../sdk/api-reference.md), [`docs/sdk/cli-reference.md`](../sdk/cli-reference.md),
[`docs/sdk/mcp-reference.md`](../sdk/mcp-reference.md), and [`docs/sdk/authentication.md`](../sdk/authentication.md).
Canonical error interpretation is in [`canonical-error-catalog.md`](canonical-error-catalog.md).

## Provider port and capability model

The provider boundary is the `IGitProvider` port (`ProviderFamily`, `ProviderKey`,
`DiscoverCapabilitiesAsync`, `CreateRepositoryAsync`, `ValidateRepositoryBindingAsync`,
`StageFileChangesAsync`, `CommitAsync`, `GetOperationStatusAsync`, and `CompareCapabilityProfiles`). Capability discovery is **N-provider capable**: it is driven by
`ProviderOperationCatalog`, `ProviderCapabilityProfile`, `ProviderOperationCapability`,
`ProviderOperationSupport`, and `DefaultProviderCapabilityResolver`, and is **not hardcoded to GitHub plus
Forgejo**. Any provider that implements `IGitProvider` and reports capability evidence participates on equal
terms; GitHub and Forgejo are simply the two adapters that ship today.

Each provider reports support for the **ten canonical operations** in `ProviderOperationCatalog`. The
operation identifier is normalized through `ProviderOperationIdentifier` so adapter-specific aliases resolve
to one canonical id.

<!-- provider-capability-operations -->

| Operation | Purpose |
|---|---|
| `readiness_validation` | Validate that a provider binding can currently serve operations |
| `repository_creation` | Create a repository (idempotent on an existing equivalent) |
| `repository_binding` | Validate/bind an external repository reference |
| `branch_ref_inspection` | Inspect branch/ref state and policy |
| `workspace_preparation` | Prepare a working copy for mutation |
| `file_mutation_support` | Apply metadata-described file mutations |
| `commit_support` | Commit prepared changes |
| `status_query` | Query workspace/task status |
| `cleanup_expiration` | Expire/clean disposable working copies |
| `provider_support_evidence` | Publish capability/version evidence for the support read model |

Each `ProviderOperationCapability` records an operation id, a `ProviderOperationSupport` state
(`Supported`, `Unsupported`, `Partial`, `Emulated`, `Unavailable`), metadata-only `Limits` and `Constraints`
dictionaries, a default `Retryable` flag, and an optional `ProviderFailureCategory`. The
`ProviderRateLimitPosture` record carries a `Classification`, a `Retryable` flag, an optional `RetryAfter`,
and metadata — never a token or live endpoint.

## Credential references are metadata-only

Provider credentials are **references**, never stored secrets. They are resolved at use time through the
Dapr-backed `DaprProviderCredentialReferenceResolver` and `DaprProviderCredentialSecretStoreClient`
(`IProviderCredentialReferenceResolver` / `IProviderCredentialSecretStoreClient`). Folders state never stores
a token, and **no example in this repository publishes a token, a credential URL, or secret material**. The
credential intent is captured by `ProviderCredentialMode`, which has **exactly four members**, all
reference-only.

<!-- provider-credential-modes -->

| Credential mode | Posture |
|---|---|
| `None` | No credential reference resolved (unconfigured) |
| `AppInstallationReference` | Reference to an app-installation credential, resolved through the secret store |
| `UserDelegatedReference` | Reference to a user-delegated credential, resolved through the secret store |
| `ServiceAccountReference` | Reference to a service-account credential, resolved through the secret store |

The only provider-identity and target evidence ever surfaced is **safe, opaque metadata**:
`ProviderIdentityIdentifier`, `ProviderTargetEvidence`, and permission/rate-limit/version evidence records
(`GitHubPermissionEvidence`, `GitHubRateLimitEvidence`, `ForgejoPermissionEvidence`,
`ForgejoRateLimitEvidence`, `ForgejoVersionEvidence`). The credential validators
(`GitHubCredentialModeValidator`, `ForgejoCredentialModeValidator`) check that the resolved reference matches
an accepted mode; they never echo the secret.

## GitHub integration behavior

The GitHub adapter (`GitHubProvider`) talks to GitHub through `OctokitGitHubApiClient`
(`IGitHubApiClient` / `IGitHubApiClientFactory`). The **Octokit** dependency is the architecture-sanctioned
implementation detail and stays **inside the GitHub provider boundary** — it does not leak into the provider
abstractions. Credentials are resolved by `DaprBackedGitHubCredentialResolver` and validated by
`GitHubCredentialModeValidator`; permission and rate-limit evidence are captured by `GitHubPermissionEvidence`
and `GitHubRateLimitEvidence`.

`GitHubReadinessMapper` and `GitHubFailureMapper` translate raw `GitHubApiFailureCondition` outcomes into the
**stable `ProviderFailureCategory` vocabulary** — never raw Octokit payloads. Notable mappings: primary and
secondary rate limits both map to `ProviderRateLimited`; server unavailability maps to `ProviderUnavailable`;
a not-found-or-hidden resource maps to `ProviderPermissionInsufficient` (so a caller cannot probe for a
resource it cannot see); branch-protection conflict maps to `ProviderConflict`; and a **timeout during a
mutation or an unexpected transport failure maps to `UnknownProviderOutcome`** with a
`reconciliation_required_metadata_only` remediation code — the system never silently retries a mutation whose
outcome is unknown.

The concrete Octokit path creates organization repositories without implicit initialization and validates
existing repositories by canonical identity, exact default/selected branch, permission, and protection
evidence. Every owned request sends REST profile `2022-11-28`; the complete pinned assumptions and release
limits are recorded in [`provider-compatibility-catalog.md`](../contract/provider-compatibility-catalog.md). Production
composition remains fail-closed until an authoritative tenant policy source supplies the internal target
resolver, and live GitHub readiness is still owned by Story 3.3. These limits mean the implementation must not
be advertised as full GitHub provider readiness.

### GitHub staging capacity

A stage normally costs three discovery reads, one blob write per addition or change, one tree write
and one verification read. Removals need no blob. With 30 tenant tokens and 60 shared GitHub tokens per
minute, a fresh tenant can stage 25 additions or changes on this path. The domain count limit of 100
entries still applies separately.

After validating the base tree, the adapter reserves the remaining known calls against both balances
before writing. A temporary shortfall returns a retryable rate limit with a 60-second delay. A stage
that cannot fit a fresh window returns a non-retryable validation failure before making a request.
Neither case writes objects. Unused tokens expire with the window. Redirects and extra traversal of
truncated trees consume additional tokens. An uncertain result after a write requires reconciliation.
Do not split an atomic change automatically.

### OQ4 provider compatibility catalog and the C12 drift lanes

`docs/contract/provider-compatibility-catalog.md` is the canonical, versioned provider compatibility catalog.
Version `1.0.0` was approved on 2026-09-15 by Provider, Architecture, and PM (signer Administrator) and is bound
to its historical SHA-256 digest by `docs/contract/oq4-provider-compatibility-evidence.yaml`. Preserve those
approval records. The [current decision policy](../governance/approval-policy.md) permits technical evidence
refreshes when accepted behavior, risk, consumer scope, production exposure, and rollback remain unchanged;
material changes require a new decision from Jerome. The manifest's `current_evidence` separately binds the
reviewed catalog bytes, correction revision, and policy. The offline governance gate
(`pwsh ./tests/tools/run-governance-completeness-gates.ps1 -SkipRestoreBuild`) checks both the historical
records and current technical bindings and fails closed for missing, mismatched, or unreviewed evidence.

The catalog publishes three profiles operators should read before changing adapter behavior:

- **Product and instance identity** — provider family keys, instance model, product header, API surface
  identity, observed product versions, SDK/native pins, accepted credential modes, and each provider's drift
  evidence lane.
- **Call ceilings `CC1`-`CC12`** — the per-call budgets, reconciliation window, `Retry-After` clamp, and input
  caps exactly as the adapters enforce them. Each ceiling either cites the enforcing constant or is recorded as
  a numbered gap.
- **Readiness outcomes** — the nine capability rows both readiness mappers publish, and the
  `bounded_retry` / `no_retry` rate-limit posture.

Three gaps are recorded rather than hidden: `PG1` (GitHub pins no adapter-level per-call REST timeout), `PG2`
(no retry-limit or backoff-cap ceiling has a referent, because no adapter implements a retry loop), and `PG3`
(the 24-hour `Retry-After` clamp bounds a passed-through value, not a backoff algorithm).

Criterion C12 is approved on a narrowed evidence standard: hermetic-PR-gate provider contract evidence plus
scheduled containerized and fixture drift evidence. The Forgejo lane stays the per-version Swagger snapshot
manifest; the GitHub lane is the pinned-profile manifest `tests/contracts/github/pinned-profile.json` plus the
fixture-to-failure-mode coverage matrix proven by
`Hexalith.Folders.Tests.Providers.GitHub.GitHubDriftConformanceTests`. Neither lane makes a network call to a
provider endpoint. Run both with
`pwsh ./tests/tools/run-nightly-drift-gates.ps1 -SkipRestoreBuild -ProviderProfile pinned-snapshots`; the report
at `_bmad-output/gates/nightly-drift/latest.json` carries real per-provider hermetic status plus an explicit
`credentialed-live-provider-evidence: not_run` row. Credentialed live provider runs against GitHub and Forgejo
are residual provider-ready debt; they are never reported as a pass, and NFR49 stays reference-pending for them.

When the pinned Octokit package, the `X-GitHub-Api-Version` value, the product header, or a provider-neutral
failure category changes, update the catalog and `tests/contracts/github/pinned-profile.json` in the same commit:
the drift gate fails closed on an unmapped category, an orphaned matrix row, a duplicate row, a proving fixture
that does not exist, or a package/API-version mismatch.

### Story 3.11 live evidence residual

Story 3.11 does not require a credential-gated live GitHub mutation, commit, or status archive for story
closure. On 2026-09-06 the operator chose closure path C (waive/close without live archive): hermetic adapter
and transport proof plus the catalog GitHub profile complete Story 3.11. No in-repository GitHub live evidence
runner exists today; if one is added later, mirror the Forgejo opt-in pattern in
`tests/tools/run-forgejo-provider-evidence-gates.ps1` (env gate, production `IGitProvider` live lane, metadata-only JSON under
`_bmad-output/gates/`, absent from PR and scheduled CI). Until then, a live mutation archive remains residual
full provider-ready debt — not a completed live run — separate from Story 3.11 `done`.

## Forgejo integration behavior, supported versions, and drift

The Forgejo adapter (`ForgejoProvider`) uses a **typed HTTP and smart-HTTPS** client (`ForgejoHttpApiClient`,
`IForgejoApiClient` / `IForgejoApiClientFactory`). REST handles readiness, create, bind, and status; centrally
pinned LibGit2Sharp `0.32.0` with bundled libgit2 `1.8.6` handles staging and commit. Credentials are resolved by
`DaprBackedForgejoCredentialResolver` and validated by `ForgejoCredentialModeValidator`;
`ForgejoReadinessMapper` and `ForgejoFailureMapper` map `ForgejoApiFailureCondition` outcomes into the same
stable `ProviderFailureCategory` vocabulary.

Forgejo support is pinned to **exactly two versions** in `ForgejoSupportedVersionCatalog`, each backed by a
checked-in `swagger.v1.json` snapshot under `tests/contracts/forgejo/<version>/`.

<!-- forgejo-supported-versions -->

| Version | Family | Support class | Snapshot |
|---|---|---|---|
| `16.0.3` | 16.0 | latest-stable | `tests/contracts/forgejo/16.0.3/swagger.v1.json` |
| `15.0.7` | 15.0 | long-term-support | `tests/contracts/forgejo/15.0.7/swagger.v1.json` |

The retired `15.0.2`, `14.0.5`, and `11.0.14` subsets remain checked in as historical drift evidence but are not accepted runtime profiles.

The concrete Forgejo path creates one organization repository with `auto_init=false`, returns the canonical
numeric repository identity, and validates existing bindings through exact repository, default/selected
branch, permission, and protection evidence. A create conflict permits one read-only identity observation but
never a second mutation. Durable conflict, expiry, malformed evidence, and exact terminal replay stop before
target resolution, credential lookup, client construction, or HTTP access. Production composition injects the
configured credential resolver, managed HTTP factory, and target resolver through one Forgejo singleton; the
default target resolver intentionally fails closed until an authoritative policy source is composed.

The same production singleton executes the provider port's file, commit, and status operations. Stage and
commit each revalidate the durable reservation after acquiring the native gate, recheck `/version`, validate
the SHA-1 smart-HTTP advertisement, and perform one exact-head upload-pack fetch in a fresh private bare
repository. Staging constructs and records the real tree without creating a commit or moving a ref. Commit
re-resolves the caller-ordered changes, reconstructs the same tree, creates one commit with the expected head
as its sole parent, records the commit identity, and performs one non-force receive-pack update with that
expected old SHA. Success requires one final REST observation of the exact full ref at the intended commit.
The adapter never invokes Forgejo's combined `/contents` write.

The native profile accepts only regular `100644` entries at touched paths, exact Forgejo versions `15.0.7`
and `16.0.3`, SHA-1 object identities, classic smart HTTPS, and receive-pack `report-status`. The managed
Git transport supplies the bearer header in memory. The private bare repository has no checkout, hooks,
ambient Git configuration, submodules, LFS, SSH, dumb HTTP, or force pushes. Advertisements, transfer, temporary disk, and wall time
are bounded. Authentication, authorization, expected-old conflict, policy rejection, arbitrary rejection,
unsupported protocol/object format, native-load failure, limits, and transport ambiguity are classified
separately; only an expected-old mismatch becomes a provider conflict.

Status performs only read-only REST observations: exact `/version`, then the exact ref. The intended commit,
unchanged expected head, or another identity yields confirmed, not-applied, or conflicting. When the exact ref
returns 404, one repository-visibility read distinguishes a visible repository with a deleted ref from
concealed, denied, missing, or unavailable evidence. The caller owns checks 1 through 5 in one 15-minute
window. Only unavailable or not-applied evidence on checks 1-4 is retryable; the fifth check, expiry, conflict,
or exact-version drift requires reconciliation. Public results retain only metadata-safe categories, reason
codes, opaque references, and domain-separated fingerprints.

Forgejo classifies drift explicitly: `ForgejoApiFailureCondition.VersionIncompatible` and
`SchemaDriftBreaking` both map to `ReconciliationRequired`. A prohibited destination on the registered
handler uses `endpoint_destination_prohibited`. **An unsupported or failing provider version cannot report ready** — readiness
validation fails closed rather than guessing. Forgejo additionally distinguishes a missing repository and a
missing branch/path (both `ProviderValidationFailed`) and an unsupported capability
(`UnsupportedProviderCapability`), distinctions the GitHub mapper does not draw. The retained bulk-contents
shape documents why that operation is inadmissible; runtime file/commit code contains no REST contents write.

### Opt-in Forgejo deployment evidence

The self-contained compatibility smoke is `pwsh ./tests/tools/run-forgejo-smart-http-alpine-smoke.ps1`.
It requires Docker and OpenSSL, creates disposable TLS Forgejo `16.0.3` and `15.0.7` instances, builds for
`linux-musl-x64`, and runs inside `mcr.microsoft.com/dotnet/aspnet:11.0-alpine`. The test refetches the received
pack and proves its sole parent, exact tree and bytes, deletion, and unchanged paths; it also advances the ref
after receive advertisement and proves the losing expected-old update has no effect. It also blocks the
actual receive-pack connection after negotiation and verifies no dispatch or ref change. The runner removes its
containers, network, certificate, and token on completion.

The live Forgejo lane is operator-triggered and must never be added to PR or scheduled CI. It requires a
disposable, explicitly approved HTTPS installation running `16.0.3` or `15.0.7`, an organization in which the
positive credential may create private repositories, and a separate private repository whose default branch
is protected. Use least-privilege positive, denied, and tenant-isolation credentials. The runner deliberately
creates one private evidence repository and performs one separate, controlled conflicting create; destroy the
disposable installation after archiving the report rather than teaching the provider adapter an out-of-scope
delete operation.

Supply these values through the invoking process environment; never place their values in a command line,
shell history, repository file, or archived report:

| Environment reference | Purpose |
|---|---|
| `HEXALITH_FORGEJO_EVIDENCE_APPROVAL=approved-isolated` | Confirms the target is disposable and approved for mutation |
| `HEXALITH_FORGEJO_EVIDENCE_BASE_URL` | HTTPS installation root without user info, query, or fragment |
| `HEXALITH_FORGEJO_EVIDENCE_TOKEN` | Positive least-privilege credential material |
| `HEXALITH_FORGEJO_EVIDENCE_DENIED_TOKEN` | Distinct credential that authenticates, then is denied on the protected repository |
| `HEXALITH_FORGEJO_EVIDENCE_ISOLATION_TOKEN` | Distinct different-tenant credential that authenticates, then is denied on the protected repository |
| `HEXALITH_FORGEJO_EVIDENCE_ISOLATION_OWNER` | Owner of the isolation credential's positive-control repository |
| `HEXALITH_FORGEJO_EVIDENCE_ISOLATION_REPOSITORY` | Repository visible to the isolation credential but separate from the binding target |
| `HEXALITH_FORGEJO_EVIDENCE_OWNER` | Approved organization for the controlled create |
| `HEXALITH_FORGEJO_EVIDENCE_BIND_REPOSITORY` | Pre-provisioned repository used for exact binding/ref observations |
| `HEXALITH_FORGEJO_EVIDENCE_BIND_REPOSITORY_ID` | Approved canonical numeric identity of that repository |
| `HEXALITH_FORGEJO_EVIDENCE_BIND_BRANCH` | Exact protected default/selected branch |
| `HEXALITH_FORGEJO_EVIDENCE_BIND_VISIBILITY` | Exact `public`, `private`, or `internal` policy |
| `HEXALITH_FORGEJO_EVIDENCE_EXPECTED_VERSION` | Exact supported version expected from `/api/v1/version` |

Run from the repository root:

```text
pwsh ./tests/tools/run-forgejo-provider-evidence-gates.ps1
```

The runner deletes any previous `_bmad-output/gates/forgejo-provider-evidence/latest.json`, then builds and
runs only `ForgejoLiveEvidenceTests`. That test resolves the production `IGitProvider` Forgejo registration
and uses the real Forgejo transport. It does not run the hermetic suites and it does not speak to Forgejo
through a private HTTP client. A skipped test, a zero-test run, or a missing fresh report fails the lane.
Readiness on the positive, denied, and isolation credentials proves authentication through `/user` before
`/version`. The denied and isolation credentials must then fail the protected binding as authentication or
permission denial. Replay, known-failure, timeout/unknown, cancellation, durable-boundary, and
unknown-credential rows are production admission results and are labeled `production-provider-admission`.
The successful HTTPS create is the `live-provider-https-same-origin-bounded-json` boundary. The report keeps
scenario names, pass/fail dispositions, evidence classes, supported versions, and elapsed time; credentials,
hosts, owner/repository/ref labels, provider bodies, URLs, and exception details are never retained.

## GitHub versus Forgejo capability differences

The two adapters are **not at parity**; each records provider-specific evidence. This table compares them by
dimension and never claims parity where only provider-specific evidence exists.

<!-- github-forgejo-capability-differences -->

| Dimension | GitHub | Forgejo |
|---|---|---|
| Supported operations | Octokit-backed catalog evidence | Typed-HTTP REST plus pinned LibGit2Sharp smart-HTTPS evidence |
| Branch/ref behavior | Branch-protection conflict via Octokit | Branch/path and protection distinctions via typed HTTP |
| File limits | Reported as capability `Limits` metadata | Reported as capability `Limits` metadata |
| Credential mode | App-installation / user-delegated / service-account references | User-delegated / service-account references |
| Version/capability metadata | No pinned version catalog (hosted) | Two pinned versions with reviewed Swagger operation subsets |
| Rate-limit posture | Primary and secondary rate limits both retryable | Single rate-limit condition, retryable |
| Readiness behavior | Fails closed on unavailable evidence | Fails closed; unsupported version cannot be ready |
| Repository create/bind | Concrete Octokit path; equivalent only by authorized canonical identity; target-policy source remains fail-closed | Concrete typed-HTTP path; one create mutation, canonical identity, exact bind/ref policy; target-policy source remains fail-closed |
| File/commit/status behavior | Git Data staging, explicit commit/ref update, exact-ref status | Read-only-fetch tree staging, one expected-old non-force receive-pack, REST exact-ref status |
| Unknown outcome handling | Timeout/transport map to `unknown_provider_outcome` | Timeout/cancellation/transport map to `unknown_provider_outcome` |
| Drift evidence | Not applicable (hosted API) | Version-incompatible and schema-drift map to `reconciliation_required` |

## Provider readiness, retryability, and remediation

Readiness is decided by `ProviderReadinessValidationService` and surfaced through the read model
(`IProviderSupportEvidenceReadModel`, `ProviderSupportEvidenceQueryHandler`). The result is one of **seven
`ProviderReadinessResultCode` values**, including the stale/unavailable/read-model-unavailable cases that keep
readiness honest when projection evidence is not fresh.

<!-- provider-readiness-result-codes -->

| Result code | Meaning |
|---|---|
| `Allowed` | Binding is ready for the requested capability |
| `AuthenticationRequired` | Credential reference is missing or unresolved |
| `AuthorizationDenied` | Resolved identity lacks the required permission |
| `ValidationFailed` | Requested capability or evidence failed validation |
| `ProjectionStale` | Readiness evidence projection is stale |
| `ProjectionUnavailable` | Readiness evidence projection is unavailable |
| `ReadModelUnavailable` | The provider-support read model is unavailable |

Provider failures are classified into the **fifteen `ProviderFailureCategory` members**, each with a stable
`ToCategoryCode()` snake_case code and a default retryability from `IsRetryableByDefault()`. Only
`ProviderUnavailable`, `ProviderRateLimited`, and `ProviderTransientFailure` are **retryable by default**;
every other category is not, because retrying them could duplicate work or mask a real fault. Domain services
translate readiness/provider failures into `FolderResultCode` values, which the server then maps to canonical
categories (see [`canonical-error-catalog.md`](canonical-error-catalog.md)).

<!-- provider-failure-categories -->

| Category | Category code | Retryable by default |
|---|---|---|
| `None` | `none` | no |
| `UnsupportedProviderCapability` | `unsupported_provider_capability` | no |
| `ProviderUnavailable` | `provider_unavailable` | yes |
| `ProviderAuthenticationRequired` | `provider_authentication_required` | no |
| `ProviderConfigurationMissing` | `provider_configuration_missing` | no |
| `ProviderPermissionInsufficient` | `provider_permission_insufficient` | no |
| `ProviderRateLimited` | `provider_rate_limited` | yes |
| `ProviderValidationFailed` | `provider_validation_failed` | no |
| `ProviderConflict` | `provider_conflict` | no |
| `ProviderReadinessFailed` | `provider_readiness_failed` | no |
| `ProviderFailureKnown` | `provider_failure_known` | no |
| `ProviderTransientFailure` | `provider_transient_failure` | yes |
| `UnknownProviderOutcome` | `unknown_provider_outcome` | no |
| `ReconciliationRequired` | `reconciliation_required` | no |
| `InternalError` | `internal_error` | no |

## Known provider failure handling and no silent retry

The adapters classify known provider failures into stable categories so operators can diagnose them without
reading payloads: **timeout**, **401/403 authentication or permission**, **404 / missing repository**,
**409 / repository conflict**, **429 / rate limit**, **5xx / unavailable**, **branch protection**,
**stale clone**, **credential revocation**, **provider drift**, **unknown outcome**, and
**reconciliation required**. Rate-limit, unavailable, and transient failures are retryable by default; the
rest are not.

When a provider outcome is **unknown or ambiguous** — for example a mutation that timed out, was cancelled
mid-flight, or returned an unexpected transport error — the adapter records `unknown_provider_outcome` or
`reconciliation_required`, **not** a guessed success or failure. The system **must not silently retry** when
retrying could duplicate a repository, a file change, or a commit; such outcomes are surfaced truthfully and
wait for reconciliation. Provider drift runbooks and alert/rollback procedures are owned by Story 7.17 and are
out of scope here.

## Metadata-only policy

This document, the provider evidence records, and the gate report are output channels subject to the
metadata-only invariant: no secrets, bearer tokens, credential material, raw file contents, base64 file bytes,
diffs, provider payloads, raw provider responses, real repository URLs, embedded-credential URLs, production
hosts, environment dumps, stack traces, tenant data, or host-absolute paths. Examples use opaque synthetic
identifiers and placeholder hosts only.

## Local validation

Run the focused gate from the repository root:

```text
pwsh ./tests/tools/run-provider-error-docs-gates.ps1
```

The gate runs `ProviderErrorDocsConformanceTests` through Microsoft.Testing.Platform and verifies
the required test results in the xUnit TRX report. It writes a metadata-only summary to
`_bmad-output/gates/provider-error-docs/latest.json`. Pass `-SkipRestoreBuild` (alias `-NoRestore`) when the
shared restore/build lane already ran.

If submodule working trees are missing, initialize only the root-level modules:

```text
git submodule update --init --checkout references/Hexalith.AI.Tools references/Hexalith.Builds references/Hexalith.Commons references/Hexalith.EventStore references/Hexalith.FrontComposer references/Hexalith.Memories references/Hexalith.PolymorphicSerializations references/Hexalith.Tenants
```

Do not initialize nested submodules.

## Reviewer handoff and rerun rules

A reviewer should run the local validation command above, confirm the report reports `status: passed` with
`diagnostic_policy: metadata-only`, and confirm the capability operations, credential modes, readiness result
codes, provider failure categories, and supported Forgejo versions stay synchronized with their sources.
Rerun the gate after any change to the provider abstractions, the GitHub or Forgejo adapters, the readiness
sources, or `ForgejoSupportedVersionCatalog`. The static gate runs in the `contract-spine` CI lane and through
the baseline CI Contracts.Tests filter; it is not promoted to a new top-level `ci.yml` lane, to
`release.yml`, or to scheduled workflows.

## Host-configured provider binding profiles

A v1 `capabilityProfileRef` must name a profile in `Folders:ProviderBindings:Profiles:<ref>`.
The profile must match the authoritative `ManagedTenantId` and `ProviderKind`. Unknown references,
foreign tenants and mismatched provider kinds are rejected as invalid policy before any binding event
is appended. Configure profiles in each host that accepts provider configuration, including test hosts.
Each profile has independent `NamingPolicy` and `BranchPolicy` objects and their `PolicyRef`/`Metadata`.
For example, an owner-controlled profile can use synthetic configuration keys:

```text
Folders:ProviderBindings:Profiles:profile-001:ManagedTenantId = tenant-001
Folders:ProviderBindings:Profiles:profile-001:ProviderKind = forgejo
Folders:ProviderBindings:Profiles:profile-001:NamingPolicy:PolicyRef = target-policy-001
Folders:ProviderBindings:Profiles:profile-001:BranchPolicy:PolicyRef = branch-policy-001
```

Private target metadata remains in host configuration; retained binding events carry the profile reference
and semantic fingerprint. Removing or changing a bound profile produces non-retryable
`fix_provider_configuration` remediation. Restore the matching authorized profile rather than retrying
provider effects. Storage or source-authority failures retain retryable `provider_binding_authority_unavailable`.

## Provider destination qualification (Story 13.1)

Both production HTTP registrations enforce the shared S-9 policy for credentials-bearing traffic. The
GitHub registration pins the public API origin for Octokit and the raw REST path. Forgejo admits the
owner-configured HTTPS authority only after tenant and binding authorization. Port 443 is the default.
Configure a replacement port list under `Folders:Providers:Destination:AllowedPorts` when the deployment
requires a different HTTPS port. The highest-priority source that sets the list owns all its ports.
Omitting the setting everywhere keeps port 443. An empty, null, malformed, or unverifiable winning
list fails startup. Add the configuration provider directly or chain its full configuration root.
A chained section or custom wrapper that hides the source of the winning list cannot establish
which ports were replaced.

Author `AllowedPorts` and `PrivateDestinations` as arrays, or use numeric child keys such as
`AllowedPorts:0` in flattened settings. The current binder also accepts named object children in these
collections for compatibility. The names do not identify or authorize destinations. Each bound port and
approval still has to pass the same validation, and an invalid value produces only the bounded
`Provider destination settings are malformed.` diagnostic. Rejecting named children at startup would
break existing configurations that bind to the same validated values. Inventory and migrate those
configurations before introducing a separately approved shape restriction.

The clients do not use system proxies, cookie jars, automatic redirects, or host-wide HTTP discovery
and retry handlers. Each new socket uses one of
the normalized addresses validated for that request, with TLS still verifying the original host. A
prohibited answer causes the entire resolution to fail, even if another answer is public. Read redirects
are limited to three hops and stay within the same HTTPS authority. Mutations never follow a redirect.

Ordinary host-wide HTTP defaults cannot override the named Forgejo client. Trusted host code that
explicitly registers a named `IPostConfigureOptions<HttpClientFactoryOptions>` after Folders can
change client properties such as the default 30-second timeout. Folders leaves that option in place
because it does not change destination admission or replace the pinned handler pipeline. The adapter
clears the client's default headers before attaching its own bearer credential and product header.

Forgejo stage and commit use the same guarded HTTPS transport for the actual Git operation. Libgit2
continues to negotiate and verify Git objects and refs, but it receives a process-local remote handle, not
an HTTPS destination. The managed transport sends the advertisement and pack requests and does not
mark receive-pack as dispatched until the approved TLS connection begins serializing its body. A blocked
destination is a known local denial, not an ambiguous remote mutation. An already-dispatched mutation
still requires reconciliation if its outcome cannot be verified.

There is no configured private exception. A future deployment exception must name the deployment,
exact DNS host, HTTPS port, and approved private addresses matched by its network rule. It must reference
the network rule, Security and Architecture reviews, and sponsor approval. Metadata, link-local,
loopback, and other special-purpose addresses are not eligible. The application cannot attest that the
deployment has installed the named network rule. Operations must verify that rule against the exact
deployment before admission.

The isolated test lane exercises the registered Forgejo readiness transport, GitHub's existing
Octokit repository-binding read, and GitHub's raw ref-status read with synthetic credentials, a TLS origin, and proxy and redirect observers.
The GitHub live readiness probe remains Story 3.3 work. The separate Alpine Forgejo smoke uses only
throwaway fixtures for fetch, stage, push, and stale-ref controls. The disabled v2 candidate can return
the metadata-only, non-retryable `endpoint_destination_prohibited` 422 to an authorized caller.
Historical v1 and McpCli contracts are unchanged. Neither synthetic qualification nor this candidate
outcome closes Story 1.17's rollout gates, qualifies a deployment, activates v2, or authorizes live writes.
