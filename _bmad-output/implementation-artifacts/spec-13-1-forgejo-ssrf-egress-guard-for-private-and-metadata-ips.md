---
title: '13.1 — Enforce the shared provider destination policy'
type: 'bugfix'
created: '2026-12-03'
status: 'done'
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

- [x] `src/Hexalith.Folders/Providers/Shared/` — add URI, address, pinned-connect and bounded redirect policy. Apply registration validation to authorized profiles.
- [x] `src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs`, `src/Hexalith.Folders/Providers/GitHub/`, `src/Hexalith.Folders/Providers/Forgejo/` — cover every enabled transport and preserve typed denial through adapter mappers.
- [x] `src/Hexalith.Folders/Providers/Forgejo/ForgejoSmartHttpGitTransport.cs` — enforce the policy on the actual fetch/push transport without changing stage/commit semantics.
- [x] `scripts/generate-pd10-v2-contract.py`, `src/Hexalith.Folders.Server/` — admit S-9's exact readiness 422 through the canonical v2 generator/runtime and refresh downstream artifacts. Preserve existing non-disclosing authorization outcomes.
- [x] `tests/Hexalith.Folders.Tests/Providers/`, `tests/Hexalith.Folders.Server.Tests/`, `tests/Hexalith.Folders.Contracts.Tests/`, `docs/operations/provider-integration-and-testing.md` — test the matrix and production registrations, document qualification and release limits.

**Acceptance Criteria:**

- Given either production registration with a controlled TLS origin, proxy and redirect observer, when an authorized synthetic request runs, then only the approved direct origin receives its credential sentinel.
- Given a wrong-tenant caller, when readiness is requested, then no provider lookup or egress occurs. Given an authorized v2 caller and a blocked destination, when readiness runs, then it returns the non-disclosing 422 and one metadata-only denial audit.
- Given a later enabled provider operation, when destination policy blocks it, then no unguarded socket or mutation replay occurs and the denial is not misclassified as an ambiguous dispatch.
- Given an approved local Forgejo fixture, when native stage and commit execute, then verified fetch and push preserve existing behavior and use only policy-pinned connections.

## Implementation Notes

- Forgejo's opaque in-process Git subtransport uses the same pinned HTTPS client for upload-pack and receive-pack. The native operation never gets the credentialed HTTPS URL or its own network socket. The v2 readiness candidate uses a canonical 422 while historical v1 and McpCli wire contracts remain unchanged.
- Matrix audit passed. The 44 registered-transport and destination-policy cases cover direct TLS, certificate mismatch, private-approval matching, prohibited answers, DNS failure, cancellation, redirects, and reconnect denial. Existing provider timeout tests passed in Core. Server verified authorization ordering and the single metadata-only 422 audit.
- Source-mode builds used the checkout's EventStore 5.8.0 and serialized MSBuild. Full Core (3,099 passed), Server (1,921), and Contracts (720) passed after the final handler change. Default Core and Server excluded 2 and 11 explicit tests respectively. The opt-in local Alpine smoke ran separately on Forgejo 15.0.7 and 16.0.3 and passed stage, push, stale-ref and denied receive-pack with unchanged remote state.
- OpenAPI, runtime response catalog, parity oracle and pending conformance receipt reproduced byte-for-byte. The preliminary AppHost launch did not reach running state due to the README/checkout version mismatch and concurrent build lock. No production deployment, v2 activation, live-provider writes, or private exception was exercised.
- Review fixes disable TLS issuer downloads, make IPv6 metadata ineligible for exceptions, preserve binding replay outcomes and prior confirmed GitHub effects, and restore bounded Forgejo backoff, compatible historical envelopes, and the original public readiness constructor. The production DI route test exercises actual registered Forgejo DNS denial and observes no socket open.
- The opt-in AppHost durability fixture uses an exact synthetic TLS authority mapped to its private test socket by the existing test-only startup observer. The AppHost test project compiled, and the socket mapping and certificate names were tested separately. The live durability lane was not run because `test -r references/Hexalith.Memories/src/Hexalith.Memories.Server/bin/Debug/net11.0/Hexalith.Memories.Server.dll` exited 1. This is not a deployed-runtime qualification.
- Post-review full runs passed 3,117 Core, 1,934 Server, and 720 Contracts tests. The default runs reported two explicit Core and eleven explicit Server tests not run. The separate package-mode Alpine smoke passed on both supported Forgejo versions. OpenAPI, runtime catalog, and pending conformance regenerated byte-for-byte.

## Spec Change Log

## Review Triage Log

| Finding | Verdict | Evidence and route |
| --- | --- | --- |
| Blind — TLS issuer downloads | high | The sockets handler uses default client chain policy, which permits issuer downloads separately from `ConnectCallback`. Patch the chain policy without changing system trust or hostname checks. |
| Blind — private approval covers IPv6 metadata | high | The metadata address matches `fc00::/7` and the private override bypasses normal IPv6 restrictions. Patch with an absolute deny. |
| Blind — GitHub partial dispatch | high | The common transport mapper emits the same denial before and after a confirmed write, and the provider then finalizes no-dispatch. Patch by preserving completed or possibly sent writes. |
| Blind — registration replay depends on DNS | medium | DNS executes before aggregate validation and the no-events replay return. Patch by resolving only for a prospective append and retaining final authorization before append. |
| Blind — unsuccessful no-dispatch recording hidden | medium | The special-case `finalized || … EndpointDestinationProhibited` hides failed finalization in four paths. `recordResult` does not exercise `finalizeResult`. Patch without reporting a local policy rejection as an unknown network dispatch. |
| Blind — readiness binary signature and duplicate policy | medium | The extra optional argument removes the original CLR constructor and rebuilds the policy instead of resolving the shared instance. Patch by preserving the signature and using the production singleton. |
| Blind — denial reason in legacy envelopes | medium | The v1 response and Gateway data project `result.ReasonCode` directly, while only the v2 422 is admitted. Patch to use existing historical reason vocabulary on the other surfaces. |
| Blind — custom Forgejo port silently disables GitHub | false | The setting is documented as the global replacement list, not a Forgejo-only addition. Omitting 443 intentionally removes permission for GitHub's fixed endpoint. The separate configuration test gap is retained. |
| Blind — native exchange drops Retry-After | medium | Native HTTP detects 429 but carries only a condition in state and drops a usable bounded delay. Patch pre-dispatch results, preserving reconciliation for uncertain writes. |
| Blind — v2 test bypasses Forgejo transport mapping | medium | The literal preflight never invokes the adapter. Patch the focused v2 test with real registration and controlled resolution. |
| Blind — DNS cancellation only before send | medium | The test cancels before request dispatch and cannot detect a resolver that ignores the active token. Patch with pending lookup coverage. |
| Edge — IPv6 metadata admitted by private exception | high | The named private address test accepts ULA and does not exclude this reserved destination. Patch with the metadata denial. |
| Edge — GitHub stage can report no-dispatch after object writes | high | A later step can reconverge on `MapTransportCondition` after a successful blob or tree creation. Patch with the GitHub partial-dispatch fix. |
| Edge — GitHub commit can drop created commit evidence | high | A denial during commit readback, or before the ref PATCH is sent, can ignore a known commit SHA by routing to the no-dispatch branch. Patch with existing outcome and reconciliation semantics. |
| Edge — registration replay can change on DNS outage | medium | Aggregate replay is checked after live DNS. Patch with the binding order correction. |
| Verification — real Forgejo denial to v2 422 | medium | Neither the endpoint's early literal rejection nor a raw adapter enum proves end-to-end typed mapping. Patch the focused route test. |
| Verification — typed denial after GitHub ref PATCH | high | No current test places the typed denial after the successful PATCH. Patch a case retaining the commit SHA and requiring reconciliation without replay. |
| Verification — production port configuration binding | medium | The transport fixture replaces the policy and the direct options test cannot detect additive binding. Patch with production registration configuration and two port assertions. |
| Verification — Forgejo repository replay rejects new reason | medium | The common replay validator admits only its existing allow-list and does not include the new mapper reason. Patch the allow-list and test equivalent known-failure replay. |

## Verification

- `run-with-temp dotnet test --project tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj` and the individual Server and Contracts projects with README source-mode properties — transport, authorization and contract tests pass. Run the existing generator and compare regenerated artifacts.
