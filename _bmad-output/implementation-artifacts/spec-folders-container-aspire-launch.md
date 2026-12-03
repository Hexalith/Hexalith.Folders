---
title: 'Launch Folders images from a source-free McpCli AppHost'
type: 'feature'
created: '2026-12-03'
status: 'in-progress'
baseline_commit: 'aa9d5bebbb5fff2bc25b2af1d71d43abc45123dc'
route: 'dispatch'
review_loop_iteration: 0
context: ['{project-root}/docs/operations/mcpcli-folders-upstream-handoff.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** `Hexalith.Folders.Aspire` 2.5.0 restores without server packages, but the project-only `AddHexalithFolders` rejects `AddContainer` resources with CS1503. McpCli needs to start the real Folders receiver in isolated CI without a Folders checkout.

**Approach:** Add one container entry point to the existing package. Start the immutable Server, Workers and UI images and wire them to the caller's existing Gateway, Tenants and Dapr topology. Use the same signed authority as the test Gateway for the receiver.

## Boundaries & Constraints

**Always:** Keep the existing project method and result type compatible. Keep the helper orchestration-only. Use explicit SHA-256 image pins, the existing Dapr app IDs and component references, and caller-owned secrets. Verify a fresh package-only AppHost in isolated CI using pull-only registry credentials, a real Gateway and real Tenants service.

**Never:** Pull mutable tags, weaken isolation or authorization, add a provider double, add Folders server assemblies to the helper, edit centrally owned CI or release files, or broaden the approved scenario. Receiver startup is not ACL execution, McpCli enrollment, or AD-23 acceptance.

</frozen-after-approval>

## Code Map

- `src/Hexalith.Folders.Aspire/FoldersAspireModule.cs` and `HexalithFoldersResources.cs` own the public project API and sidecar, discovery, dependency and UI wiring. Share private topology wiring across both paths.
- `src/Hexalith.Folders.AppHost/Program.cs` shows common components, app-channel token pairing, receipt key and workload credentials. `src/Hexalith.Folders.EventStore/Program.cs` shows signed projection enrollment. `docs/operations/container-images-and-dapr-app-ids.md` records port/image/app-ID contracts and the cross-app state-store requirement.
- `references/Hexalith.McpCli/tests/Hexalith.McpCli.AppHost/Program.cs` shows the packaged Gateway, tenant authority and signed test identity. `references/Hexalith.McpCli/tools/live-topology/run-isolated.py` defines the current network and runtime isolation. Its loopback-only components do not establish Docker connectivity from outside that namespace. The native catalog model is project-only. Use an explicit Gateway route for the receiver startup smoke and leave native catalog enrollment to its owner.

## Tasks & Acceptance

**Execution:**

- [x] `src/Hexalith.Folders.Aspire/` — add an image-backed composition method and typed result, enforce digest pins, compose port 8080 using Aspire endpoint references, and reuse the existing bindings. Set `EventStore__Gateway__BaseAddress` from the Gateway HTTP endpoint. Pair `APP_API_TOKEN` between each callback app and sidecar, and use secret parameters for signed workload/receipt configuration. Support the selected Dapr control-plane and access-control settings.
- [x] `tests/Hexalith.Folders.IntegrationTests/FoldersContainerCompositionTests.cs` — verify the model's pins, endpoints, dependencies, component references, app IDs, query-authority settings and readiness check. Cover invalid pins and preserve the existing project composition tests.
- [ ] `docs/evidence/mcpcli-folders-handoff/` — provide a minimal package-only AppHost and reproducible pull, start, readiness and exact-target stop commands. Use the existing isolated Development identity profile with explicit signed forwarding for `Hexalith.Folders.Queries.ListFolderAclEntries`. Include the receiver and worker in the applicable component scopes and retain shared read-model keys (`keyPrefix: none`).
- [ ] `docs/operations/folders-container-aspire-launch.md` — record the exact hosted run and release identity after verifying NuGet publication and image manifest digests. Document any registry or runner prerequisites owned by Hexalith.CiCd. Let the scheduled release process publish the package.

**Acceptance Criteria:**

- Given an existing source-based caller, when it builds and composes, then it retains the existing API and sidecar behavior.
- Given an isolated CI job with no Folders checkout, when it restores the released helper and runs the example, then it pulls the exact three image digests and Aspire reports the real Gateway and `folders` receiver healthy. The restored helper graph contains no Folders runtime packages or source references.
- Given the composed topology, when the smoke validates the callbacks and projected model, then it confirms the same Gateway, Tenants, scoped state store and pub/sub, and signed query authority are in use. A process merely answering `/alive` is not sufficient.

## Implementation Notes

- Implement in the approved isolated checkout at `/home/administrator/projects/hexalith/folders/.artifacts/folders-container-launch/source`. The original workspace contains concurrent changes. Resolve `context:` paths from that isolated project root and leave the original product files untouched. Do not stage, commit, push or edit centrally owned files while implementing. The spec itself lives in the original workspace.
- `AddHexalithFoldersContainers` and its result/options are implemented. The 24 focused tests passed and the package-only Release consumer restored 74 packages, with the local candidate helper as the only Hexalith package. The wider integration build and project-AppHost baseline were blocked by existing CA1822 in `ForgejoSmartHttpGitTransport.cs:951` at this baseline.
- Local OCI pulls passed for all five selected digests. The disposable source-free launch started the real Gateway and Tenants, but `aspire wait eventstore --status healthy --timeout 80` timed out. Both platform containers lacked an activated signed route catalog, so Folders remained waiting. A Tenants-to-Dapr metadata probe across the local container tunnel also timed out. Do not count this as receiver readiness or isolated CI evidence.
- The EventStore/McpCli signed bootstrap currently requires .NET project resources. A supported container-capable bootstrap for the selected cohort, an isolated job with registry access, and central NuGet publication are outstanding. No gates were disabled. Deliverable changes are in the [isolated patch](../../.artifacts/folders-container-launch/folders-container-aspire.patch).

## Spec Change Log

## Review Triage Log

## Verification

- Pack and restore the helper in a disposable package-only consumer. Inspect the resolved closure and run focused project and container composition tests.
- In isolated CI, use the authorized registry login, pull each image by digest, build the sample in Release, use `aspire start --isolated`, `aspire wait` and `aspire describe`, and stop that exact AppHost. Capture only non-secret evidence.
- Before delivery, reconcile the NuGet repository SHA and version with the centrally published release receipt. Record image source separately if reusing the 2.5.0 image cohort.
