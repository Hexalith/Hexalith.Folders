---
ticket: 1
status: "in-review"
type: "bugfix"
baseline_revision: "6dc79f21b1e3993ee28a0612add9239626beec4d"
---

# Story 13.1 · Forgejo SSRF egress guard for private and metadata IPs

## Intent

Forgejo readiness egress blocked from private, loopback, link-local, and cloud-metadata destinations.

## Canonical acceptance criteria

**Given** an authorized Forgejo readiness request contains or resolves an endpoint
**When** DNS resolution and connection establishment occur through the production HTTP transport
**Then** scheme/host/port policy and `ConnectCallback`-level IP checks reject loopback, RFC1918/private, link-local, multicast, unspecified, rebinding, redirect, and provider-metadata destinations before credentials or HTTP bytes are sent
**And** allowed public endpoints, denial, DNS failure, timeout, IPv4/IPv6 and redirect boundaries, tenant isolation, safe audit, and sensitive-value exclusion are proven in deployed transport tests.

**Given** Octokit or Forgejo readiness and later provider calls
**When** the shared S-9 destination policy resolves and connects
**Then** every normalized address is checked, the approved address is connect-pinned, TLS validates the original host, `UseProxy=false`, and credential-bearing redirects are rejected
**And** approved private-destination exceptions are explicit, bounded, and covered together with credential sentinels by positive and negative tests.

**Audit acceptance (2026-11-20).** Resolve the actual GitHub and Forgejo HTTP handlers through production registration. In a controlled transport fixture, configure a proxy and a cross-authority redirect. Verify the approved direct connection and that neither the proxy nor the redirect destination receives a credential-bearing request. Run this check for the selected provider before enabling live writes.

## Lifecycle provenance

- Tracker status: `review`
- Manifest lifecycle snapshot: `backlog`
- Manifest execution authorization: `held`
- Finishing a linked correction is not completion of this story. This plan migration does not authorize or certify work.

## Requirement trace

- R1 (NFR1) — see the canonical criteria and original evidence below.
- R2 (NFR2) — see the canonical criteria and original evidence below.
- R3 (NFR4) — see the canonical criteria and original evidence below.
- R4 (NFR5) — see the canonical criteria and original evidence below.
- R5 (NFR25) — see the canonical criteria and original evidence below.
- R6 (NFR28) — see the canonical criteria and original evidence below.
- R7 (NFR34) — see the canonical criteria and original evidence below.
- R8 (NFR35) — see the canonical criteria and original evidence below.
- R9 (NFR52) — see the canonical criteria and original evidence below.
- R10 (NFR58) — see the canonical criteria and original evidence below.
- R11 (NFR70) — see the canonical criteria and original evidence below.
- R12 (NFR71) — see the canonical criteria and original evidence below.
- R13 (NFR73) — see the canonical criteria and original evidence below.

## Original build record

- Source artifact: `spec-13-1-provider-egress-review-corrections.md`
- Historical build record status: `done`

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Apply the 30 accepted Chunk 1 patches in the original Story 13.1 checklist. The fixes preserve destination admission and truthful dispatch outcomes through registered HTTP clients, native Forgejo Git, and GitHub mutation recording.

## Boundaries & Constraints

**Always:** Preserve the original S-9 acceptance matrix, authorize before looking up protected bindings, validate before resolving Forgejo credentials, and keep metadata-only denials and established reconciliation semantics.

**Never:** Change v1 or legacy CLI/MCP contracts, reopen rejected/deferred items, or claim pending review chunks or deployed qualification are complete. No live provider credentials or writes, exception approvals, or rollout changes.

## I/O & Edge-Case Matrix

| Input or state | Expected behavior |
| --- | --- |
| Malformed policy settings or inapplicable private approval | Structural errors fail startup without exposing input. Unmatched deployment approvals stay inactive. Merge valid exact-authority approvals. |
| Unsafe HTTP options or redirect | Reject explicit Host and synchronous dispatch, cap at HTTP/2, strip Cookie and Proxy-Authorization, and permit only bounded same-origin reads to redirect. Never resend a mutation. |
| Native Git refusal, limit or denial | Bound both directions, fail closed, and preserve the pre-dispatch refusal or typed condition. A failed open cannot dispatch again. |
| GitHub policy denial after a confirmed write | Preserve known object/commit evidence. If terminal recording fails, use existing reconciliation without replay or claiming no dispatch. |
| Binding DNS failure, deadline or caller cancellation | Unavailable projection for dependency failure, cancellation propagates, and neither appends a binding. |

</frozen-after-approval>

## Code Map

Paths under `Providers/` are relative to `src/Hexalith.Folders/`. Use the original checklist for per-finding locations.

- Use the named client's final builder action after all default configuration. Share an idempotent policy registration across Server and Workers.
- Stamp Forgejo's authorized base on REST, advertisement, and pack requests. Reuse the native session and preserve stale/rejected outcomes at the serialization claim.
- Intercept residual redirects in GitHub's buffering handler. Removing only Location leaves Octokit free to treat the response as success. Use `RecordUnknownAsync` for terminal-recording failure and test with a recorder that accepts the initial commit SHA.
- Extend `ProviderEgressRegistrationTests`, `ProviderDestinationPolicyTests`, `FinalAclReauthorizationTests`, and `ServerEndpointRegistrationTests`. Use the existing registered transport fixtures and recording doubles.

## Tasks & Acceptance

**Execution**

- [x] `src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs` and `src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs` — share policy registration with standalone domain services, validate settings on start, and isolate Forgejo via final named-client builder configuration and logger removal regardless of registration order.
- [x] `Providers/Shared/ProviderDestinationPolicy.cs`, `ProviderDestinationHttpHandler.cs`, `ProviderDestinationMeterFactory.cs`, `ProviderDestinationProhibitedException.cs` — null-safe fail-closed policy, union eligible addresses, normalized IPv6 comparison, explicit Host admission, fail-closed synchronous send, retain final redirect request, handler-owned isolated metrics, and aggregate denial traversal. Preserve disabled propagation and original-host TLS.
- [x] `Providers/Forgejo/ForgejoProvider*.cs`, `ForgejoHttpApiClient.cs`, `ForgejoSmartHttpGitTransport.cs`, `ForgejoPinnedGitStream.cs`, `ForgejoReceivePackContent.cs`, `ForgejoFailureMapper.cs` — admit the authorized base before credentials and bind requests to it. Preserve cancellation before dispatch and bounded, one-shot serialization. Classify redirects/unknown actions safely, dispose failed opens, check streaming state and lengths, suppress reconciliation mutation retries, and admit the existing denial reason for replay.
- [x] `Providers/GitHub/OctokitGitHubApiClientFactory.cs`, `GitHubResponseBufferingHandler.cs`, `GitHubProvider.Operations.cs`, `GitHubFailureMapper.cs` — stop residual mutation redirects below Octokit without mislabeling a sent request as a local denial. Share the default handler without changing DI ownership. Finalize or reconcile confirmed writes and recognize the existing denial reason.
- [x] `src/Hexalith.Folders/Aggregates/Organization/ConfigureProviderBindingService.cs` and `src/Hexalith.Folders/Queries/ProviderReadiness/ProviderReadinessValidationService.cs` — guard injected policy; preserve dependency and cancellation outcomes.
- [x] `tests/Hexalith.Folders.Tests/Providers/`, `tests/Hexalith.Folders.Tests/Aggregates/Organization/`, and `tests/Hexalith.Folders.Server.Tests/` — cover the matrix in default tests, including wrong-origin/Host/HTTP-version/header controls, IPv6 and approval negatives, metrics/propagation/logging isolation, native dispatch/limits, GitHub commit recording branches, and Server registration.
- [x] `scripts/pd10-v2-story-owned-paths.txt` and original story spec — cover any new owned source paths and regenerate pending conformance only as required. Check off the 30 original items against verification evidence without editing frozen intent or historical receipts.

**Acceptance Criteria**

- Given actual provider registrations and a controlled fixture, when permitted requests or locally denied requests run, then only the authorized transport receives the permitted request, without ambient proxy, retry, discovery, or telemetry behavior.
- Given native stage/commit and GitHub post-write failures, when operations complete, then existing successful behavior and known dispatch evidence are retained without duplicate mutation or an unguarded socket.
- Given the existing disabled v2 readiness candidate, when an authorized destination is denied, then its safe 422 and one audit remain intact, with historical surfaces unchanged.

### Review Findings (`98d86f36..de48cf81`, 47 files)

- [x] [Review][Patch] `ForgejoSmartHttpGitTransport.TryClaimReceivePackDispatch` misclassifies an unapproved, non-cancelled push as `CancellationBeforeDispatch` instead of `RemoteRejected` (and `ReceivePackClaimPreservesTypedPreDispatchConditions` omits unapproved-not-cancelled and expired-deadline cases) (`medium`, `acceptance-auditor+blind-hunter+edge-case-hunter`) [src/Hexalith.Folders/Providers/Forgejo/ForgejoSmartHttpGitTransport.cs:612-619]
- [x] [Review][Patch] `AddFoldersProviderDestinationPolicy` silently ignores scalar `Folders:Providers:Destination` / `PrivateDestinations` values and explicit `PrivateDestinations: null` at startup instead of failing `ValidateOnStart()` with the metadata-only error (`medium`, `blind-hunter+edge-case-hunter`) [src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:303-321]
- [x] [Review][Patch] Add regression tests for `_destinationPolicy.TryCanonicalize` admission guards in `ForgejoProvider.CreateRepositoryAsync` and `ForgejoProvider.ValidateRepositoryBindingAsync` asserting `ProviderValidationFailed` / `endpoint_destination_prohibited` and zero target, credential, or API calls (`medium`, `verification-gap+blind-hunter`) [src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs:411-414,676-679]
- [x] [Review][Patch] Add an `"unknown-key"` startup test case to `ProviderEgressRegistrationTests.RegisteredOptionsRejectMalformedSettingsAtStartupWithoutEchoingInput` exercising `binder.ErrorOnUnknownConfiguration = true` without echoing input (`medium`, `verification-gap+blind-hunter`) [src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:313]
- [x] [Review][Patch] Dispose and clear any pre-populated `AdditionalHandlers` / prior `PrimaryHandler` in `ForgejoHttpMessageHandlerBuilderFilter`, clear `options.HttpMessageHandlerBuilderActions` in `ForgejoHttpClientOptionsPostConfigure`, and clear `client.DefaultRequestHeaders` in `ForgejoHttpApiClientFactory.CreateAsync` (`low`, `blind-hunter+edge-case-hunter`) [src/Hexalith.Folders/Providers/Forgejo/ForgejoHttpMessageHandlerBuilderFilter.cs:13-24]
- [x] [Review][Patch] Assert `profile.KnownFailureMappings["endpoint_destination_prohibited"].ShouldBe("provider_validation_failed")` in `ForgejoProviderTests.DiscoversForgejoCapabilityProfileThroughInternalHttpSeam` (`low`, `verification-gap+acceptance-auditor+blind-hunter`) [src/Hexalith.Folders/Providers/Forgejo/ForgejoFailureMapper.cs:14]
- [x] [Review][Patch] Add a `"cancelled-dns"` case to `FinalAclReauthorizationTests.ProviderBindingDoesNotAppendWhenResolutionFailsOrCallerCancels` cancelling `caller` before throwing `SocketException` to exercise `ConfigureProviderBindingService.cs:162` (`low`, `verification-gap`) [src/Hexalith.Folders/Aggregates/Organization/ConfigureProviderBindingService.cs:162]
- [x] [Review][Defer] Original Story 13.1 spec Implementation Notes still record pre-final verification counts (`3,180 Core` from `f71d6878` vs final `3,193 Core` on `f92a8744`) [_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-13-1-forgejo-ssrf-egress-guard-for-private-and-metadata-ips.md:120] — deferred: edits another spec file (`spec-13-1-forgejo-ssrf-egress-guard-for-private-and-metadata-ips.md`); reconcile when remaining Story 13.1 review chunks close. (`low`, `acceptance-auditor`)

#### Rejected

- **`ProviderDestinationPolicy.IsApprovalStructurallyValid` accepts non-exceptionable IPs and legacy IPv4 shorthand at startup** (`blind-hunter`) — `low` (rejected): constructor lines 57–67 and `IsAllowedAddress` fail closed so no non-exceptionable IP can be admitted, and `ProviderDestinationPolicyTests.ApprovalMustMatchDeploymentHostPortAndActualPrivateAddress:88` intentionally includes metadata IPs to verify fail-closed filtering; splitting startup vs constructor semantics adds complexity for an unlikely reviewed-exception misconfiguration.
- **Top-level `AggregateException` bypasses 14 `IsDenial` catch sites** (`blind-hunter`) — `false`: `ProviderDestinationProhibitedException` inherits from `HttpRequestException`, all 14 sites use `await` or `.GetAwaiter().GetResult()` (which unwrap task `AggregateException`), and `SocketsHttpHandler`/`ProviderDestinationHttpHandler` throw `HttpRequestException` (so nested `AggregateException` is already caught).
- **`ForgejoProvider.Operations` validates `_destinationPolicy.TryCanonicalize` after source resolution and reservation acquisition** (`blind-hunter`) — `false`: moving the check into `TryPrepareOperationTarget` would run before `ReplayOrReject` and durable `ReserveOperationAsync`/`MapReservation` idempotency replay; validating in `ResolveOperationAccessAsync` preserves idempotent replay while rejecting before credential resolution (matching spec boundaries and `ForgejoProviderOperationTests.cs:48-85`).
- **Pre-`ReceivePack` caller cancellation during push negotiation and pack building is classified as `ObservationCancelled`** (`blind-hunter`) — `false`: intentional, test-locked contract (`ForgejoSmartHttpGitTransportTests.cs:165, 1523, 1574`); `BeginReceivePack()` deliberately scopes `CancellationBeforeDispatch` to unclaimed `ReceivePack` POST stream entry.
- **`ForgejoPinnedGitStream` performs per-chunk recursive disk scans and lets unexpected exceptions cross the native boundary** (`blind-hunter`) — `false`/`low` (rejected): no reachable unhandled exception was shown (`StageAsync`/`CommitAsync` also have outer `catch (Exception)`), and keeping one `Check` per `Read` was deliberately chosen in `f92a8744` to enforce `MaximumTemporaryDiskBytes` tightly; interval throttling adds state/complexity for an unlikely temporary-repo perf issue.
- **`ProviderDestinationHttpHandler.SendAsync` can leak `response`, leaves `RequestOrigin` optional, lacks null-check, and passes locationless 3xx through** (`blind-hunter`) — `false`: `response.Dispose()` precedes every throwing path in the redirect loop (`response.Headers.Location` does not throw), `HttpClient` null-checks `request`, all enabled Forgejo call sites stamp `RequestOrigin`, and not following locationless 3xx is safe fail-closed behavior.
- **`GitHubResponseBufferingHandler` converts `304 NotModified` and lacks sync `Send` override and direct unit tests** (`blind-hunter`) — `false`: inner `ProviderDestinationHttpHandler` already fails closed on sync `Send`, Folders sends no conditional caching headers expecting `304`, and `ProviderEgressRegistrationTests.cs:205-212` exercises 301/302/307/308 interception end-to-end.
- **`ConfigureProviderBindingService.ConfigureAsync` misses a cancellation check before returning `!finalAuthorization.IsAllowed`** (`blind-hunter`) — `false`: `LayeredFolderAuthorizationService` already preserves `OperationCanceledException` (lines 261, 317, 361), line 175 guards the synchronous append, and returning an authorization rejection appends nothing.
- **Remaining test sub-claims (`RecordObservableInstruments` in non-origin cases, `github-raw` mutation redirect, internal constructor null checks, `ServiceDefaults` in Core tests)** (`blind-hunter`) — `false`/already-deferred/`low` (rejected): observable HTTP metrics are only active while a request is in flight (verified by the control case), `github-raw` ref-update redirect coverage is already deferred in `deferred-work.md`, internal null/lazy guards are trivially structural, and `Hexalith.Folders.Tests` does not reference `ServiceDefaults`.
- **`AreSettingsValid` / `ProviderDestinationOptionsValidator.Validate` null `options` dereference** (`edge-case-hunter`) — `false`: both types/members are `internal` and only called via `OptionsFactory<FoldersProviderDestinationOptions>`, which always constructs a non-null instance.

## Implementation Notes

- The seven accepted follow-up patches and their independent review are recorded in [the follow-up spec](../../../archive-v6/implementation-artifacts/spec-13-1-provider-egress-follow-up.md). This does not close the original review chunks 2 and 3 or deployed qualification.
- The original spec records the 30-item completion and verification. Matrix coverage ran in the default Core and Server suites: malformed or inactive approvals, HTTP admission and no replay, native limits and typed refusal, GitHub post-write accounting, and binding DNS failure/cancellation without append.
- Full source-mode suites passed: Core 3,180, Server 1,936, Contracts 720. Two Core and eleven Server explicit tests did not run by default. Local Alpine transport smoke passed on Forgejo 16.0.3 and 15.0.7 with explicit tests enabled in a disposable runner copy. Generated contracts and pending conformance reproduced byte-for-byte.
- Microsoft.Testing.Platform rejects passing `-m:1` through `dotnet test` (`--m`, exit 5). Used serialized test-project builds, then separate `dotnet test --project … --no-build` runs. The pre-edit AppHost startup attempt timed out (exit 124). Exact-target inspection reported no AppHost running. No deployment claim.

- Three review layers completed. Fixes isolate Forgejo from the full ambient HTTP pipeline, enforce null-port startup validation, and preserve caller cancellation at the binding and native receive-pack boundaries. The remaining GitHub combined raw ref-redirect coverage was deferred as pre-existing.
- Final verification on `f92a87441332338cb9d840029e90084279adf380`: Core 3,193 passed (2 explicit skipped), Server 1,936 (11 explicit skipped), and Contracts 720. A disposable package-mode Alpine smoke passed on 16.0.3 and 15.0.7 using cached image digests verified against the earlier pull after Docker's registry credential helper failed. OpenAPI, runtime catalog, parity, and pending conformance reproduce. No deployed qualification.

## Spec Change Log

## Review Triage Log

| Lens and finding | Verdict | Evidence and route |
| --- | --- | --- |
| Blind · require Forgejo origin stamp | false | The enabled Forgejo client paths set the option at REST observations, JSON mutations, managed advertisement, and native pack creation. No unstamped credential-bearing call site was shown. Add regression tests for the stamps as a separate patch. |
| Blind · ambient client configuration | medium | The named-client factory applies `HttpClientActions` separately after building the chain. Replace those actions with the owned timeout. Patch. |
| Blind · discarded handler instances | medium | Ordinary builder actions create handlers before the final clear drops them without disposal. Do not run that chain for the named external client. Patch. |
| Blind · filters can reintroduce ambient handlers | medium | Filters wrap the builder actions and run after them. Server's EventStore domain-service setup registers the route-catalog filter. Enforce Forgejo-only isolation and prove unrelated names pass through. Patch. |
| Blind · receive-pack cancellation before claim | medium | Content can throw before the claim and the stream can record an observation cancellation. Keep preflight and fetch observation semantics, and distinguish unclaimed receive-pack cancellation. Patch. |
| Blind · duplicate repository scans in each read | medium | Both new read checks enumerate the temporary repository, doubling synchronous disk work. Keep one full scan before handing bytes to native code and cheap pre-I/O checks. Patch. |
| Blind · cancelled binding reaches denial or append | medium | A dependency may ignore cancellation or complete concurrently. Recheck the token before returning a denial and before the synchronous append. Patch. |
| Blind · registered ref-update redirect | low | Ref updates use the existing raw client and generic mutation guard, not the changed Octokit buffering path. `MapRawResponse` already retains the SHA and returns an unknown outcome for a residual redirect. Defer the extra combined registered-client fixture as pre-existing coverage work. |
| Blind · exported telemetry assertion | low | The wire header assertion does not capture outbound activities and the metrics assertion omits long instruments. Extend the controlled registration fixture. Patch. |
| Blind · verification command in spec | low | The notes document the literal command failure and the successful split. Rejected as a patch against this build spec rather than product behavior. |
| Edge · explicitly null port list | medium | A present null key can make `Exists()` false and leave the default port list set. Treat it as malformed startup input. Patch. |
| Edge · handler filters after options | medium | `DefaultHttpClientFactory` applies outer filters around options actions. Same isolated named-client patch as the blind finding. |
| Edge · ambient trace context | medium | The global client actions can prepopulate propagation headers regardless of the sockets propagator. Same owned-client-actions patch as the blind finding. |
| Verification · TimeoutException not exercised | low | Existing test substitutes an `OperationCanceledException`, already handled before these changes. Add the separate dependency exception. Patch. |
| Verification · REST/advertisement stamps not asserted | low | Matching fixture URLs cannot prove the independent origin option exists. Assert the real GET, JSON mutation and preflight requests supply it. Patch. |
| Verification · operation admission not checked before credentials | low | Existing operation tests fake a denial after credential access. Use an inadmissible port with otherwise valid operation inputs and assert zero credential/client calls. Patch. |

## Verification

- Before code edits, attempt the local Aspire AppHost baseline and inspect resource state. Record blockers separately.
- Run Core, Server, and Contracts test projects individually with `run-with-temp dotnet test --project <csproj> -c Debug -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0`. Exercise registered transports using local synthetic fixtures only.
- Compare generated contract artifacts, verify the pending conformance output with `scripts/generate-pd10-v2-conformance-set.py`, and run `git diff --check`.

## Prior builds

#### spec-13-1-forgejo-ssrf-egress-guard-for-private-and-metadata-ips

- Archived source — `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-13-1-forgejo-ssrf-egress-guard-for-private-and-metadata-ips.md`
- Source baseline — `5dfd1aa6ca01bae0529e3321a5ab0ec882451b47`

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

### Review Findings (Chunk 1: `src/` + `scripts/`, `5dfd1aa6..1db7f560`)

- [x] [Review][Defer] Out-of-scope `"UI-only"` confidential-surface 403 gating bundled into commit `9ea21051` alters historical v1/catalog contracts and returns bare 403 responses [src/Hexalith.Folders.Server/FoldersDomainServiceEndpoints.cs:1323] — deferred: belongs to McpCli Story 6.1 (already qualified/reviewed in `db35e089`/`5637a1c2`, bundled in `9ea21051`); outside Story 13.1 S-9 scope — follow up to convert bare `Results.StatusCode(403)` returns to canonical RFC 9457 Problem Details. (`medium`, `acceptance-auditor`)
- [x] [Review][Patch] Add `.Validate(...).ValidateOnStart()` on `FoldersProviderDestinationOptions` in `AddFoldersProviderReadiness()` to reject empty/out-of-range `AllowedPorts` and structurally malformed `PrivateDestinations` entries while keeping `DeploymentName` filtering non-fatal and the constructor fail-closed (`medium`, `blind-hunter`) [src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:249-262]
- [x] [Review][Patch] Octokit `HttpClientAdapter` automatically replays `POST` mutations on 301/302/307/308 redirects (same-authority replays mutation twice; cross-authority misreports dispatched `POST` as `EndpointDestinationProhibited`) (`high`, `acceptance-auditor`) [src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClientFactory.cs:51]
- [x] [Review][Patch] Forgejo `HttpClient` handler-clearing uses order-dependent `ConfigureAdditionalHttpMessageHandlers` instead of `PostConfigure<HttpClientFactoryOptions>`, allowing later `ConfigureHttpClientDefaults` (`AddEventStoreDomainService` / `AddServiceDefaults`) to re-attach resilience retries and service discovery (`high`, `edge-case-hunter+acceptance-auditor`) [src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs:264-270]
- [x] [Review][Patch] `MarkReceivePackDispatch` throws bare `OperationCanceledException()` that `ForgejoPinnedGitStream.Read` catches and records as retryable `OperationTimedOut` (shadowing `negotiationStale`/`negotiationRejected`) or `ObservationCancelled` instead of preserving `CancellationBeforeDispatch` (`high`, `blind-hunter`) [src/Hexalith.Folders/Providers/Forgejo/ForgejoSmartHttpGitTransport.cs:579-588]
- [x] [Review][Patch] Skipping `RecordUnknownAsync` after `RecordKnownFailureAsync` returns `false` on post-write `EndpointDestinationProhibited` leaves remote GitHub object/commit reservations unfinalized (`high`, `blind-hunter`) [src/Hexalith.Folders/Providers/GitHub/GitHubProvider.Operations.cs:275-285]
- [x] [Review][Patch] Add non-explicit tests exercising `ForgejoPinnedGitStream` (destination denial, transfer limits), `ForgejoReceivePackContent` (deferred single-serialization dispatch claim), and `MarkReceivePackDispatch` (`high`, `verification-gap`) [src/Hexalith.Folders/Providers/Forgejo/ForgejoPinnedGitStream.cs:24-197]
- [x] [Review][Patch] Add `GitHubProvider.CommitAsync` test coverage for post-commit-creation `EndpointDestinationProhibited` (`CreatedCommitSha != null`, `recordResult` true/false, `IsCommitResultWellFormed`) (`high`, `verification-gap`) [src/Hexalith.Folders/Providers/GitHub/GitHubProvider.Operations.cs:475-503]
- [x] [Review][Patch] Add test coverage for `ProviderDestinationHttpHandler` request-admission guards (`expectedOrigin`, explicit `Host` header, HTTP/3 and `RequestVersionOrHigher` downgrade, `Proxy-Authorization` removal) (`high`, `verification-gap`) [src/Hexalith.Folders/Providers/Shared/ProviderDestinationHttpHandler.cs:17-36]
- [x] [Review][Patch] Add negative tests for `ProviderDestinationPolicy` private-destination approval gates (blank/mismatched `DeploymentName`, missing review/egress references, IP-literal `Host`) (`high`, `verification-gap`) [src/Hexalith.Folders/Providers/Shared/ProviderDestinationPolicy.cs:41-58]
- [x] [Review][Patch] Allocate a per-handler `IMeterFactory`/`Meter` disposed with `ProviderDestinationHttpHandler` instead of static `ProviderDestinationMeterFactory.Instance` to prevent unbounded `SocketsHttpHandlerMetrics` instrument/callback leaks on handler rotation (`medium`, `blind-hunter+edge-case-hunter`) [src/Hexalith.Folders/Providers/Shared/ProviderDestinationMeterFactory.cs:6-18]
- [x] [Review][Patch] Check `request.Headers.Contains("Host")` in `ProviderDestinationHttpHandler` so malformed or multi-valued `Host` headers added via `TryAddWithoutValidation` cannot bypass `request.Headers.Host is not null` (`medium`, `blind-hunter+edge-case-hunter`) [src/Hexalith.Folders/Providers/Shared/ProviderDestinationHttpHandler.cs:17]
- [x] [Review][Patch] Override synchronous `Send(HttpRequestMessage, CancellationToken)` in `ProviderDestinationHttpHandler` to fail closed so callers cannot bypass `SendAsync` guards (`medium`, `edge-case-hunter`) [src/Hexalith.Folders/Providers/Shared/ProviderDestinationHttpHandler.cs:13-74]
- [x] [Review][Patch] Fix `ConnectPinnedAsync` IPv6 literal comparison (`uri.IdnHost` is bracketed while `TryNormalizeHost` returns unbracketed `address.ToString()`, causing valid public IPv6 literals to always fail) and add a global unicast IPv6 literal test (`medium`, `blind-hunter`) [src/Hexalith.Folders/Providers/Shared/ProviderDestinationPolicy.cs:224-230]
- [x] [Review][Patch] Add null-safety guards in `ProviderDestinationPolicy` constructor for `options`, `AllowedPorts`, `PrivateDestinations`, sparse null entries, and `approval.Addresses` (`medium`, `blind-hunter+edge-case-hunter`) [src/Hexalith.Folders/Providers/Shared/ProviderDestinationPolicy.cs:36-76]
- [x] [Review][Patch] Merge addresses (`UnionWith`) instead of `TryAdd` when multiple approved `PrivateDestinations` entries share the same `(host, port)`, and add test coverage (`medium`, `blind-hunter+edge-case-hunter`) [src/Hexalith.Folders/Providers/Shared/ProviderDestinationPolicy.cs:72-75]
- [x] [Review][Patch] Map 3xx responses in `ForgejoPinnedGitStream.OpenResponseAsync` to `RedirectCrossOrigin` (matching `ValidateAdvertisementAsync`), dispose `_response` on early `return false` paths, and prevent re-opening after a failed open (`medium`, `blind-hunter+edge-case-hunter`) [src/Hexalith.Folders/Providers/Forgejo/ForgejoPinnedGitStream.cs:61-196]
- [x] [Review][Patch] Guard `length < 0` in `ForgejoPinnedGitStream.Read` before slicing `_downloadBuffer` (preventing uncaught `ArgumentOutOfRangeException` across native boundary) and invoke `session.State.Check(_received)` during streaming reads (`medium`, `blind-hunter+edge-case-hunter`) [src/Hexalith.Folders/Providers/Forgejo/ForgejoPinnedGitStream.cs:55-78]
- [x] [Review][Patch] Bound `ForgejoPinnedGitStream.Write` reads to `length` / remaining `MaximumTransferBytes` instead of unbounded `dataStream.CopyTo(_upload)` (`medium`, `edge-case-hunter`) [src/Hexalith.Folders/Providers/Forgejo/ForgejoPinnedGitStream.cs:37-42]
- [x] [Review][Patch] Enforce `ProviderDestinationPolicy` (ports, IP literals, query rejection) before resolving Forgejo credentials in `ForgejoProvider`, and pin per-request Forgejo origin against `authorizedBaseUri` (`medium`, `blind-hunter`) [src/Hexalith.Folders/Providers/Forgejo/ForgejoProvider.cs:115-178]
- [x] [Review][Patch] Ensure `AddFoldersDomainServices()` registers `ProviderDestinationPolicy` (or uses `TryAddSingleton`) so standalone callers do not fail resolving `ConfigureProviderBindingService` (`medium`, `blind-hunter`) [src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs:107-112]
- [x] [Review][Patch] Add tests for `ConfigureProviderBindingService` DNS `SocketException`/internal timeout handling (`UnavailableProjection`), caller cancellation propagation, and `AddFoldersServer()` DI wiring of `ProviderDestinationPolicy` (`medium`, `verification-gap`) [src/Hexalith.Folders/Aggregates/Organization/ConfigureProviderBindingService.cs:157-161]
- [x] [Review][Patch] Add tests verifying `ActivityHeadersPropagator == null`, isolated `MeterFactory` suppression of `System.Net.Http` metrics, and Forgejo `HttpClient` `.RemoveAllLoggers()` isolation (`medium`, `verification-gap`) [src/Hexalith.Folders/Providers/Shared/ProviderDestinationPolicy.cs:206-208]
- [x] [Review][Patch] Keep the final `redirected` `HttpRequestMessage` undisposed when returning `response` from `ProviderDestinationHttpHandler.SendAsync` (dispose only replaced intermediate requests) (`low`, `blind-hunter+edge-case-hunter`) [src/Hexalith.Folders/Providers/Shared/ProviderDestinationHttpHandler.cs:57-73]
- [x] [Review][Patch] Pass `suppressMutationRetry: true` on `EndpointDestinationProhibited` in `ForgejoHttpApiClient.ReconcileExistingRepositoryAsync` to match all other post-409 branches (`low`, `blind-hunter`) [src/Hexalith.Folders/Providers/Forgejo/ForgejoHttpApiClient.cs:470-473]
- [x] [Review][Patch] Avoid leaking an undisposed `SocketsHttpHandler` from the parameterless `GitHubProvider()` / `OctokitGitHubApiClientFactory()` constructors (share a static default handler like `ForgejoHttpApiClientFactory`) (`low`, `blind-hunter`) [src/Hexalith.Folders/Providers/GitHub/OctokitGitHubApiClientFactory.cs:17-30]
- [x] [Review][Patch] Add `"endpoint_destination_prohibited"` to `ForgejoFailureMapper.KnownFailureMappings` and `GitHubFailureMapper.KnownFailureMappings` (`low`, `blind-hunter`) [src/Hexalith.Folders/Providers/Forgejo/ForgejoFailureMapper.cs:8-53]
- [x] [Review][Patch] Traverse `AggregateException.InnerExceptions` in `ProviderDestinationProhibitedException.IsDenial` so denials after index `0` are detected (`low`, `blind-hunter`) [src/Hexalith.Folders/Providers/Shared/ProviderDestinationProhibitedException.cs:10-21]
- [x] [Review][Patch] Return `session.State.Fail(ForgejoApiFailureCondition.SmartHttpUnsupported)` instead of throwing uncaught `InvalidOperationException` on unknown `GitSmartSubtransportAction` in `ForgejoPinnedGitStream.OpenResponseAsync` (`low`, `edge-case-hunter`) [src/Hexalith.Folders/Providers/Forgejo/ForgejoPinnedGitStream.cs:119-126]
- [x] [Review][Patch] Guard null `destinationPolicy` with `ArgumentNullException.ThrowIfNull` in `ConfigureProviderBindingService` internal constructor (`low`, `edge-case-hunter`) [src/Hexalith.Folders/Aggregates/Organization/ConfigureProviderBindingService.cs:33-42]
- [x] [Review][Patch] Guard null `destinationPolicy` with `ArgumentNullException.ThrowIfNull` in `ProviderReadinessValidationService` internal constructor (`low`, `edge-case-hunter`) [src/Hexalith.Folders/Queries/ProviderReadiness/ProviderReadinessValidationService.cs:53-64]

#### Rejected

- **Inconsistent `endpoint_destination_prohibited` surfacing and audit recording across v1, Gateway, and v2 readiness paths** (`blind-hunter`) — `false`: `Pd10V2CandidateCompatibilitySeam.IsHistoricalDispatch` marks `/api/v2` requests; keeping historical v1 (HTTP 200) and Gateway on existing `provider_validation_failed` vocabulary is an explicit spec constraint ("Leave historical v1 and McpCli contracts unchanged"), and AC 2 scopes the 422 + denial audit to v2.
- **Live DNS check in `ConfigureProviderBindingService` runs before idempotency replay detection** (`blind-hunter`) — `false`: `OrganizationAggregate.Handle` (`OrganizationAggregate.cs:113-134`) already checks `state.IdempotencyFingerprints` and `state.ProviderBindings` and returns `AlreadyApplied`/`IdempotencyConflict` with `Events.Count == 0` at `ConfigureProviderBindingService.cs:139-143`, before `ValidateProfileRegistrationAsync` runs at line 149.
- **`ProviderDestinationPolicy.CreateHandler` mutates caller-owned `_testTlsOptions` in place** (`blind-hunter`) — `low` (rejected): affects only test-injected `_testTlsOptions`, unlikely to bite everyday use, and `SslClientAuthenticationOptions` has no built-in `Clone()` so avoiding mutation requires manual property-copy plumbing.
- **`OctokitGitHubApiClient.StageFileChangesAsync` destination denial on post-tree-creation read-back GET returns `EndpointDestinationProhibited` instead of `AmbiguousMutationResponse`** (`edge-case-hunter`) — `false`: creating an unreferenced Git tree object does not mutate any branch ref (same side-effect class as blob creation); `PriorObjectWriteConfirmed = true` already prevents `FinalizeNoDispatchAsync` and records a known terminal failure without misclassifying a local policy denial as ambiguous dispatch (per AC 3).
- **Legacy CLI (`ErrorProjection`) and MCP (`FailureKindProjection`) do not map `CanonicalErrorCategory.Endpoint_destination_prohibited`** (`blind-hunter`) — rejected per user decision: `spec-align-adapter-parity-documentation.md` already ratified keeping `endpoint_destination_prohibited` outside the 44 cross-surface oracle outcomes as a REST-only v2 candidate category with both legacy adapters unchanged and their fallback locked by parity tests.

## Implementation Notes

- Forgejo's opaque in-process Git subtransport uses the same pinned HTTPS client for upload-pack and receive-pack. The native operation never gets the credentialed HTTPS URL or its own network socket. The v2 readiness candidate uses a canonical 422 while historical v1 and McpCli wire contracts remain unchanged.
- Matrix audit passed. The 44 registered-transport and destination-policy cases cover direct TLS, certificate mismatch, private-approval matching, prohibited answers, DNS failure, cancellation, redirects, and reconnect denial. Existing provider timeout tests passed in Core. Server verified authorization ordering and the single metadata-only 422 audit.
- Source-mode builds used the checkout's EventStore 5.8.0 and serialized MSBuild. Full Core (3,099 passed), Server (1,921), and Contracts (720) passed after the final handler change. Default Core and Server excluded 2 and 11 explicit tests respectively. The opt-in local Alpine smoke ran separately on Forgejo 15.0.7 and 16.0.3 and passed stage, push, stale-ref and denied receive-pack with unchanged remote state.
- OpenAPI, runtime response catalog, parity oracle and pending conformance receipt reproduced byte-for-byte. The preliminary AppHost launch did not reach running state due to the README/checkout version mismatch and concurrent build lock. No production deployment, v2 activation, live-provider writes, or private exception was exercised.
- Review fixes disable TLS issuer downloads, make IPv6 metadata ineligible for exceptions, preserve binding replay outcomes and prior confirmed GitHub effects, and restore bounded Forgejo backoff, compatible historical envelopes, and the original public readiness constructor. The production DI route test exercises actual registered Forgejo DNS denial and observes no socket open.
- The opt-in AppHost durability fixture uses an exact synthetic TLS authority mapped to its private test socket by the existing test-only startup observer. The AppHost test project compiled, and the socket mapping and certificate names were tested separately. The live durability lane was not run because `test -r references/Hexalith.Memories/src/Hexalith.Memories.Server/bin/Debug/net11.0/Hexalith.Memories.Server.dll` exited 1. This is not a deployed-runtime qualification.
- Post-review full runs passed 3,117 Core, 1,934 Server, and 720 Contracts tests. The default runs reported two explicit Core and eleven explicit Server tests not run. The separate package-mode Alpine smoke passed on both supported Forgejo versions. OpenAPI, runtime catalog, and pending conformance regenerated byte-for-byte.

- Chunk 1 corrections are covered by `ProviderDestinationPolicyTests`, `ProviderEgressRegistrationTests`, `ForgejoSmartHttpGitTransportTests`, `ForgejoHttpApiClientTests`, `ForgejoProviderTests`, `GitHubProviderTests`, `FinalAclReauthorizationTests`, `ServerEndpointRegistrationTests`, and `ProviderReadinessEndpointTests`. The registered TLS controls included same- and cross-authority mutation redirects, allowed read redirects, and provider-client isolation from ambient behavior. Only the pending conformance receipt was refreshed. Review chunks 2 and 3 and deployed qualification remain pending.
- Chunk 1 verification passed 3,180 Core, 1,936 Server, and 720 Contracts tests. The default runs left two explicit Core and eleven explicit Server tests out. The local Alpine smoke passed on Forgejo 16.0.3 and 15.0.7 with `-explicit on` supplied from a disposable runner copy. Candidate OpenAPI, runtime catalog, parity oracle, and refreshed pending conformance reproduced byte-for-byte. The pre-edit local Aspire startup attempt timed out with exit 124 and resource inspection found no running Folders AppHost.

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

#### spec-13-1-provider-egress-follow-up

- Archived source — `_bmad-output/initiative-folders/archive-v6/implementation-artifacts/spec-13-1-provider-egress-follow-up.md`

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Close the seven accepted provider egress review findings already tracked for Story 13.1. Preserve distinct Forgejo receive-pack outcomes before dispatch, reject malformed destination settings with metadata-only startup errors, and dispose or clear all preconfigured Forgejo handlers, actions, and request headers. Cover these changes and the existing creation and binding admission guards, failure mapping, and caller cancellation during DNS failure with local regression tests. Refresh only the pending conformance receipt and leave historical contracts, later review chunks, and deployed qualification untouched.

</frozen-after-approval>

## Implementation Notes

- Provider settings reject direct scalar sections and null approval lists with the existing metadata-only error. The highest-priority configuration source determines whether the approval list is a direct value or an indexed list. An empty list clears inherited approvals, and a higher-priority indexed list can override an empty default. Configuration providers that flatten `[]` and `""` to the same value treat both as no approvals.
- Forgejo disposes prepopulated handlers, clears handler builder actions and default request headers, and applies its own bearer token and product header. Receive-pack checks caller cancellation and deadlines before a fallback rejection and retains explicit stale/refusal or earlier recorded outcomes without dispatch.
- Regression controls cover valid bound approval settings, invalid options and unknown-key redaction, pre-access destination denial for create and bind, and cancellation during a DNS failure with no append.
- The pre-edit local Aspire AppHost started. Inspection found the Security resource unhealthy and Folders resources waiting. The exact AppHost was stopped successfully before the build. This was not deployed qualification.
- Final Debug source-mode checks passed with the checkout's EventStore `5.8.0`. Core passed 3,206 tests, including the 322 focused provider and ACL cases. Two explicit Core tests were not run. The final Server build passed all 39 focused readiness endpoint and registration cases. OpenAPI, runtime response catalog, parity oracle, and the refreshed pending conformance receipt reproduced byte-for-byte.
- The pre-final Server build also passed its full default suite (1,936 tests, 11 explicit tests not run). The final Server evidence is the focused run above, not a second run of the full suite.
- All 720 Contracts tests passed. Builds completed without warnings or errors. `git diff --check` passed.

## Review Triage Log

| Finding | Verdict and disposition |
| --- | --- |
| Explicit null `Destination` | Low, rejected. The JSON configuration provider represents an empty object and null alike. Both retain the default HTTPS policy with no private approvals when there are no child keys. This patch rejects actual scalar values and distinguishes a null approval-list node. |
| Layered empty list or stale indexed values | Medium, private-list patch and port-list defer. The effective private list now honors an explicit empty higher-priority value, rejects a higher-priority null even over indexed defaults, and permits a higher-priority nonempty list over `[]`. General replacement rules for indexed port overrides predate this change. |
| Named object keys bind as array entries | Low, deferred. Default configuration binding accepts nonnumeric keys in collections. The behavior predates this change and does not bypass validation of the bound port or exact private approval. |
| A later options post-configurer can set client properties | Low, deferred. The trust boundary for explicitly registered `IPostConfigureOptions<HttpClientFactoryOptions>` remains unchanged. Forgejo still replaces the transport and clears all adapter request defaults before credentials are attached. |
| Unapproved and expired receive-pack loses typed deadline | Medium, patched. The fallback runs the native execution-state check and the combined condition has a deterministic test. |
| Valid nonempty settings only tested by mutating options | Low, patched. The startup control now binds a complete approval through configuration over an empty default and checks the resulting options. |
