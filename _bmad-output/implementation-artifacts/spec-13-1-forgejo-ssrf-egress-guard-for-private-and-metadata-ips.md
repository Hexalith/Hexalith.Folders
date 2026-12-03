---
title: '13.1 — Enforce the shared provider destination policy'
type: 'bugfix'
created: '2026-12-03'
status: 'in-progress'
baseline_commit: '5dfd1aa6ca01bae0529e3321a5ab0ec882451b47'
route: 'dispatch'
review_loop_iteration: 0
context: ['{project-root}/_bmad-output/implementation-artifacts/epic-13-context.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Provider transports do not uniformly enforce S-9 before sending credentials. A Forgejo connection can also bypass managed HTTP through native Git.

**Approach:** Enforce one destination policy across the real GitHub and Forgejo registrations and all enabled provider egress. Report local policy denials safely and qualify both providers without real credentials or writes.

## Boundaries & Constraints

**Always:** Authorize before inspecting protected bindings. Require HTTPS, canonical authorities and configured ports. Reject user-info and fragments. Normalize literals and DNS answers, validate every answer, pin the actual socket, and retain original-host TLS. Revalidate on reconnect. Private exceptions require a named deployment, exact host, matching egress rule, and recorded owner approval. Do not configure a real exception here.

**Never:** Inherit ambient proxies, cookies or automatic redirects. Follow cross-authority redirects with provider credentials, replay mutations on redirects, loosen TLS, or expose destination or credential details. Do not activate v2, deploy, or enable live writes.

### Scope decisions accepted on 2026-12-03

- Preserve Forgejo stage and commit. Bring actual native fetch and push connections under the pinned policy. A guarded preflight followed by an unguarded native connection does not qualify.
- Keep the real GitHub readiness probe with Story 3.3. Qualify the registered GitHub transport through an existing read and explicitly record the missing live readiness evidence.
- Allow local implementation and verification before Story 1.17 closes. Preserve its rollout holds and do not claim deployed qualification or permission for live writes.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|
| Allowed | Valid public or explicitly approved destination | Connect directly to a vetted address with original TLS identity | Fail closed on certificate mismatch |
| Denied | Invalid authority or any prohibited IPv4/IPv6 result, including mapped addresses | No connection or credential bytes to that destination | Safe, non-retryable `endpoint_destination_prohibited` |
| Reconnect / redirect | Changed DNS or redirect target | Re-evaluate policy before a new connection or permitted same-authority read | Bound redirect hops; no unsafe replay |
| Dependency failure | DNS error, deadline or cancellation | No unsafe fallback | Preserve cancellation and existing safe transport-failure semantics |

</frozen-after-approval>

## Code Map

- `FoldersServiceCollectionExtensions.AddFoldersProviderReadiness` feeds Server and Workers. The Forgejo named client and `OctokitGitHubApiClientFactory` are separate. GitHub has both Octokit and raw HTTP handlers.
- `ForgejoAuthorizedBaseUrl` currently strips fragments. `ForgejoSmartHttpGitTransport` uses managed HTTP for advertisement but native libgit2 sockets for fetch/push. Managed preflight cannot pin those sockets.
- `ConfigureProviderBindingService` authorizes and checks the owner-configured profile before append. `ConfiguredProviderReadinessBindingReader` restores private metadata after tenant and fingerprint validation.
- `ProviderReadinessEndpoints` and `Pd10V2CandidateCompatibilitySeam` convert and gate REST outcomes. The generated v2 catalog lacks S-9's 422. Leave historical v1 and McpCli contracts unchanged.

## Tasks & Acceptance

**Execution:**

- [ ] `src/Hexalith.Folders/Providers/Shared/` — add URI, address, pinned-connect and bounded redirect policy. Apply registration validation to authorized profiles.
- [ ] `src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs`, `src/Hexalith.Folders/Providers/GitHub/`, `src/Hexalith.Folders/Providers/Forgejo/` — cover every enabled transport and preserve typed denial through adapter mappers.
- [ ] `src/Hexalith.Folders/Providers/Forgejo/ForgejoSmartHttpGitTransport.cs` — enforce the policy on the actual fetch/push transport without changing stage/commit semantics.
- [ ] `scripts/generate-pd10-v2-contract.py`, `src/Hexalith.Folders.Server/` — admit S-9's exact readiness 422 through the canonical v2 generator/runtime and refresh downstream artifacts. Preserve existing non-disclosing authorization outcomes.
- [ ] `tests/Hexalith.Folders.Tests/Providers/`, `tests/Hexalith.Folders.Server.Tests/`, `tests/Hexalith.Folders.Contracts.Tests/`, `docs/operations/provider-integration-and-testing.md` — test the matrix and production registrations, document qualification and release limits.

**Acceptance Criteria:**

- Given either production registration with a controlled TLS origin, proxy and redirect observer, when an authorized synthetic request runs, then only the approved direct origin receives its credential sentinel.
- Given a wrong-tenant caller, when readiness is requested, then no provider lookup or egress occurs. Given an authorized v2 caller and a blocked destination, when readiness runs, then it returns the non-disclosing 422 and one metadata-only denial audit.
- Given a later enabled provider operation, when destination policy blocks it, then no unguarded socket or mutation replay occurs and the denial is not misclassified as an ambiguous dispatch.
- Given an approved local Forgejo fixture, when native stage and commit execute, then verified fetch and push preserve existing behavior and use only policy-pinned connections.

## Implementation Notes

## Spec Change Log

## Review Triage Log

## Verification

- `run-with-temp dotnet test --project tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj` and the individual Server and Contracts projects with README source-mode properties — transport, authorization and contract tests pass. Run the existing generator and compare regenerated artifacts.
