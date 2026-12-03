---
title: '13.1 — Apply provider egress review corrections'
type: 'bugfix'
created: '2026-12-03'
status: 'in-progress'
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

- [ ] `src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs` and `src/Hexalith.Folders.Server/FoldersServerServiceCollectionExtensions.cs` — share policy registration with standalone domain services, validate settings on start, and isolate Forgejo via final named-client builder configuration and logger removal regardless of registration order.
- [ ] `Providers/Shared/ProviderDestinationPolicy.cs`, `ProviderDestinationHttpHandler.cs`, `ProviderDestinationMeterFactory.cs`, `ProviderDestinationProhibitedException.cs` — null-safe fail-closed policy, union eligible addresses, normalized IPv6 comparison, explicit Host admission, fail-closed synchronous send, retain final redirect request, handler-owned isolated metrics, and aggregate denial traversal. Preserve disabled propagation and original-host TLS.
- [ ] `Providers/Forgejo/ForgejoProvider*.cs`, `ForgejoHttpApiClient.cs`, `ForgejoSmartHttpGitTransport.cs`, `ForgejoPinnedGitStream.cs`, `ForgejoReceivePackContent.cs`, `ForgejoFailureMapper.cs` — admit the authorized base before credentials and bind requests to it. Preserve cancellation before dispatch and bounded, one-shot serialization. Classify redirects/unknown actions safely, dispose failed opens, check streaming state and lengths, suppress reconciliation mutation retries, and admit the existing denial reason for replay.
- [ ] `Providers/GitHub/OctokitGitHubApiClientFactory.cs`, `GitHubResponseBufferingHandler.cs`, `GitHubProvider.Operations.cs`, `GitHubFailureMapper.cs` — stop residual mutation redirects below Octokit without mislabeling a sent request as a local denial. Share the default handler without changing DI ownership. Finalize or reconcile confirmed writes and recognize the existing denial reason.
- [ ] `src/Hexalith.Folders/Aggregates/Organization/ConfigureProviderBindingService.cs` and `src/Hexalith.Folders/Queries/ProviderReadiness/ProviderReadinessValidationService.cs` — guard injected policy; preserve dependency and cancellation outcomes.
- [ ] `tests/Hexalith.Folders.Tests/Providers/`, `tests/Hexalith.Folders.Tests/Aggregates/Organization/`, and `tests/Hexalith.Folders.Server.Tests/` — cover the matrix in default tests, including wrong-origin/Host/HTTP-version/header controls, IPv6 and approval negatives, metrics/propagation/logging isolation, native dispatch/limits, GitHub commit recording branches, and Server registration.
- [ ] `scripts/pd10-v2-story-owned-paths.txt` and original story spec — cover any new owned source paths and regenerate pending conformance only as required. Check off the 30 original items against verification evidence without editing frozen intent or historical receipts.

**Acceptance Criteria**

- Given actual provider registrations and a controlled fixture, when permitted requests or locally denied requests run, then only the authorized transport receives the permitted request, without ambient proxy, retry, discovery, or telemetry behavior.
- Given native stage/commit and GitHub post-write failures, when operations complete, then existing successful behavior and known dispatch evidence are retained without duplicate mutation or an unguarded socket.
- Given the existing disabled v2 readiness candidate, when an authorized destination is denied, then its safe 422 and one audit remain intact, with historical surfaces unchanged.

## Implementation Notes

## Spec Change Log

## Review Triage Log

## Verification

- Before code edits, attempt the local Aspire AppHost baseline and inspect resource state. Record blockers separately.
- Run Core, Server, and Contracts test projects individually with `run-with-temp dotnet test --project <csproj> -c Debug -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0`. Exercise registered transports using local synthetic fixtures only.
- Compare generated contract artifacts, verify the pending conformance output with `scripts/generate-pd10-v2-conformance-set.py`, and run `git diff --check`.
