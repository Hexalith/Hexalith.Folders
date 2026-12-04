---
title: '13.1 — Apply provider egress review corrections'
type: 'bugfix'
created: '2026-12-03'
status: 'done'
route: 'dispatch'
review_loop_iteration: 0
story_key: '13-1-forgejo-ssrf-egress-guard-for-private-and-metadata-ips'
baseline_commit: '6dc79f21b1e3993ee28a0612add9239626beec4d'
context:
  - '{project-root}/_bmad-output/implementation-artifacts/spec-13-1-forgejo-ssrf-egress-guard-for-private-and-metadata-ips.md'
---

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
- [x] [Review][Defer] Original Story 13.1 spec Implementation Notes still record pre-final verification counts (`3,180 Core` from `f71d6878` vs final `3,193 Core` on `f92a8744`) [_bmad-output/implementation-artifacts/spec-13-1-forgejo-ssrf-egress-guard-for-private-and-metadata-ips.md:120] — deferred: edits another spec file (`spec-13-1-forgejo-ssrf-egress-guard-for-private-and-metadata-ips.md`); reconcile when remaining Story 13.1 review chunks close. (`low`, `acceptance-auditor`)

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

- The seven accepted follow-up patches and their independent review are recorded in [the follow-up spec](spec-13-1-provider-egress-follow-up.md). This does not close the original review chunks 2 and 3 or deployed qualification.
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
