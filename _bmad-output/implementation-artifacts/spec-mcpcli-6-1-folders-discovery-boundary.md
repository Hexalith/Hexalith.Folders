---
title: 'McpCli 6.1 upstream Folders discovery boundary'
type: 'bugfix'
created: '2026-12-03'
status: 'done'
route: 'dispatch'
review_loop_iteration: 0
baseline_commit: 'aa9d5bebbb5fff2bc25b2af1d71d43abc45123dc'
context: ['{project-root}/docs/operations/mcpcli-folders-upstream-handoff.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Undecorating ArchiveFolder and MutateFiles prevents execution from either McpCli head, but both still show the public Gateway rows in connected discovery. Folders file ingress can stage content before Gateway authorization.

**Approach:** Keep both routes public and classify their audience as `UI-only`. Use the existing authenticated surface policy to hide confidential rows at EventStore metadata ingress and to refuse non-UI calls before durable work at Folders HTTP ingress.

## Boundaries & Constraints

**Always:** Retain route ids, wire shapes, receipts, legacy human transports, existing downstream authorization and original business checks. Exercise real isolated processes with separate issuer-signed agent and UI credentials and disposable data. Qualify approved legacy human clients with their issuer-issued UI credential, without inferring UI authority for a token missing the claim. Verify UI-surface intake, not a new browser affordance.

**Never:** Add McpCli product filters or module-specific logic, make these command routes internal, mint UI authority from request input, publish or push as part of qualification, or count this as enrollment or retirement.

</frozen-after-approval>

## Code Map

- EventStore `src/Hexalith.EventStore/Controllers/RoutingCatalogMetadataController.cs` filters only by `Ingress`. `RouteCatalogSurfacePolicy` already enforces signed UI-only eligibility in the command pipeline before admission. Reuse it for UI-only metadata while retaining discovery semantics for unrelated classifications.
- Folders `src/Hexalith.Folders.Contracts/Routing/FoldersRuntimeCatalogDeclarations.cs` exports both commands as public/agent-eligible. `FoldersDomainServiceEndpoints.cs` holds archive and shared legacy/native file mutation; file upload can occur before a Gateway command is sent. `FoldersDomainServiceEndpoints.Native.cs` wraps native add. Keep bearer forwarding and private workspace checks.
- `tests/Hexalith.Folders.AppHost.Tests/FolderDurabilityAcceptanceFixture.cs` composes the production Gateway process and state. `WorkspaceContentDurabilityAcceptanceTests.cs` exercises persisted content and native mutations. The checked-in Folders console is read-only. Legacy heads call the existing Folders REST endpoints with caller-supplied bearer credentials.
- McpCli `tools/live-topology/run_live.py` shows the connected real-Gateway profile. Reuse unmodified heads with candidate Contracts and use a real issuer bearer. Passing the test driver's loopback `url` argument would synthesize its own token.

## Tasks & Acceptance

**Execution**

- [x] EventStore `RoutingCatalogMetadataController.cs` and `tests/Hexalith.EventStore.Server.Tests/Routing/RouteCatalogV3IngressTests.cs` — restrict public UI-only metadata by signed surface. Assert eligible controls, UI visibility, agent absence and unchanged generation/cache boundaries.
- [x] Folders `FoldersRuntimeCatalogDeclarations.cs`, `FoldersDomainServiceEndpoints.cs`, `FoldersDomainServiceEndpoints.Native.cs` and `tests/Hexalith.Folders.Server.Tests/FoldersHumanCommandCatalogTests.cs` — bind the two public commands to UI-only and check the same audience before Folders HTTP side effects. Keep unauthenticated handling, versioned errors and installed authorization checks. Update focused fixtures and check supported v1 and enabled v2 compatibility paths.
- [x] Folders `tests/Hexalith.Folders.AppHost.Tests/`, `docs/operations/production-identity-and-secrets.md` and `docs/operations/mcpcli-folders-upstream-handoff.md` — use the durability lane with an active schema-v3 catalog, fresh issuer credentials and isolated state. Document approved human-client issuance prerequisites and verify them before claiming compatibility. Record exact base revisions, candidate patch and build hashes, topology and redacted run evidence. Separate any unqualified paths or release prerequisites.

**Acceptance Criteria**

- Given a real candidate Gateway and an authenticated agent profile, when both McpCli heads list and describe Folders, then both K12 commands are absent, while at least one eligible Folders operation is present. Both submission paths reject and send zero POSTs.
- Given authorized test identities and valid synthetic fixtures, when non-UI requests reach the relevant direct and Folders HTTP paths, then there is no command admission, stream append or content receipt/blob effect. Cover chained denial without relying on missing business grants as the reason.
- Given an authorized UI-surface human credential, when exercising supported legacy archive/file and existing native/interactive-authorized intake, then the intended archive and file state changes persist and existing task, lock and ACL checks still apply. Keep the read-only console unchanged.

## Implementation Notes

- Source isolation: Folders and EventStore shared checkouts have concurrent changes, including another EventStore plan for the same boundary. Do all implementation and verification in `run-with-temp` from recorded Git objects with only task patches. Return the candidate patches and redacted results outside scratch at `verification-folders-k12-candidate` under the Folders workspace. Do not edit the existing in-flight handoff, spec, or unrelated files in either shared checkout. Apply source changes to shared checkouts only after a conflict-free check by the coordinating agent.
- Read `AGENTS.md` and the required Hexalith baseline for each owner. EventStore and Folders both have standalone checkouts under `/home/administrator/projects/hexalith/`. Use the source prerequisites and existing CLI/fixture path for the approved isolated lane. No remote or publishing operations.
- The isolated source candidate replayed on Folders `21381765ae29b0b9c0e5b9d4562d96f099f9e6df` after the workspace baseline hit an unrelated CA1822. The [candidate evidence](../../verification-folders-k12-candidate/README.md) binds both scoped patches and records the passing live run. Shared checkout changes from the parallel implementation were not overwritten.

## Spec Change Log

## Review Triage Log

| Finding | Verdict and route | Evidence |
| --- | --- | --- |
| Blind 1 — v2 production bearer relay | medium / defer | The predecessor already excludes the v2 historical-dispatch marker from direct bearer relay. The scoped v2 translation component uses a recording client. Neither the predecessor nor this run qualifies v2 production intake. |
| Blind 2 — v2 allow audit precedes UI denial | medium / defer | The rehearsal seam records its ACL decision and can inspect request shape before rewritten v1 endpoint denial. The shipped/default v1 and native paths are covered. V2 ordering belongs to its separate protected rehearsal. |
| Blind 3 — deployment generation prerequisite | high / patch | Existing direct eligibility is enforced only on a committed schema-v3 catalog. Record both matched patches and an active UI-only generation as a rollout condition. |
| Blind 4 — default developer issuer | medium / patch | The live fixture issues a confidential UI token, but the normal Folders realm does not do so by default. Document the selected issuer requirement and distinguish the unqualified default realm. |
| Blind 5 — standalone legacy binaries | low / defer | The live test uses the supported v1 HTTP routes. It deliberately does not qualify a standalone legacy wrapper or its token acquisition. Keep the claim transport-specific. |
| Blind 6 — direct file command payload | low / defer | Live direct submit is stopped before admission with the same signed grants. The positive persisted file controls use both real HTTP transports and valid content. The direct refusal does not establish an independent valid raw-dialog submission workflow. |
| Blind 7 — UI credential without folder grant | low / reject | The new surface check adds an authorization conjunct and does not replace folder ACL checks. The current live wrong-task and stale-fence controls also show the UI claim does not bypass downstream policy. |
| Blind 8 — additional file shapes | medium / patch | Add, change and remove use the same guard, but changed or removed items and multipart are distinct request paths. Add scoped regression coverage where supported. |
| Blind 9 — zero exit from arbitrary probe | medium / patch | A separately supplied no-op could pass the fixture's exit check. The retained executed run contains structured proof from a hash-bound real driver. Harden future fixture validation separately from the already-run bytes. |
| Blind 10 — step-up control | low / reject | The implementation restricts only exact `UI-only` and the metadata suite verifies public agent-eligible and confirmation-required controls. A third unaffected classification is not required for this scoped candidate. |
| Blind 11 — client guidance | low / patch | The human credential requirement is new at this boundary. Surface it in the producer handoff and identity guidance without changing frozen clients. |
| Edge 1 — v2 invalid envelope before surface | medium / defer | Pre-existing isolated v2 processing can differentiate valid and invalid requests after ACL evaluation. Record it with Blind 2 outside the live supported v1 scope. |
| Edge 2 — Redis snapshot may accept identical errors | medium / patch | Validate snapshot shapes and process error status. Original live run requires the same snapshot implementation to also detect actual authorized content changes and a non-empty admission baseline. |
| Edge 3 — direct file positive control | low / defer | Same direct payload scope as Blind 6. The receipt-backed positive controls exercise the supported legacy/native transports. |
| Verification 1 — ambiguous UI claims | medium / patch | Folders uses the shared closed-vocabulary reader, but the earlier intake guard needs a mixed and duplicate claim regression test before upload. |
| Verification 2 — change/remove denial | medium / patch | Same code area as Blind 8. Test the route-specific variants and unchanged write state. |
| Verification 3 — AppHost explicit count | high / patch | The strict runner expects 16 not-run scenarios at the replay baseline. This candidate adds one explicit scenario. Update the count without skipping any additional existing test. |
| Verification 4 — existing human test principals | high / patch | Some archive and native-content test hosts established tenant and principal but not a UI surface. Supply the intended UI input in positive-control fixtures while retaining business-policy and malformed-input cases. |

## Verification

- Build and run the targeted EventStore routing, Folders catalog/REST, Contracts and AppHost tests individually. Use `run-with-temp` and the existing Platform `run_owned.py` fixture launcher for the isolated process lane. Retain redacted evidence outside scratch and stop all owned resources.
- A Debug source-candidate topology proves this boundary only. The published source-free helper, package dependency alignment and the remaining Story 6.1 gates are separate.
- The [frozen live receipt](../../verification-folders-k12-candidate/live-boundary-result.json) passed one explicit test and records untouched denial state, authorized persisted results, matching process binaries, and cleanup. The focused EventStore, Folders Server, Contracts, manifest, and AppHost checks passed. The two timeouts in the broad Contracts run passed on serialized retry.
- The [review delta](../../verification-folders-k12-candidate/review-hardening.md) adds fixture and evidence validation only. Its 278 targeted cases and strict AppHost denominator check passed. The frozen product and receipt digests revalidated, and both repository patches and the ordered Folders review delta applied cleanly to the exact base objects in scratch. No shared source edits or release actions were made by this run.
