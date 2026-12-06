# Domain enrollment Platform registration handoff — pending

Platform 10.1 (enroll Folders) and Folders Story 1.17 (Platform acceptance)
remain open. The project and image-name bindings below exist in source. This
reconciliation is not owner sign-off, package or image admission, or a live test.
The [original intake](https://github.com/Hexalith/Hexalith.Folders/blob/5ca90e964e47540b58c0e08d126258e34748c04b/module/platform-handoff.md)
records the older bindings, tool pins and adoption results.

| Accountability and identity | Owner-recorded value |
| --- | --- |
| Status / outstanding registration work | **Pending.** Sourced bindings exist. Folders and Platform owners must agree on one hosted source and package tuple, review the rendered bindings, and attach exact-source qualification and artifact receipts. |
| Module owner / repository / inspected revision | `@jpiquot` / `Hexalith.Folders` / local `cf85cf433edbf56ec0c19e23ca1323d4cc740489`. Its direct Projects gitlink is `d4c5d47a7d9850e4f83a2b53f91ac28c68a30556`. These inputs were inspected, not selected for hosted acceptance. |
| Platform owner / registration review reference | `@jpiquot` / Platform 10.1, owner review pending. |
| Direct Platform revision containing the implementation / tag / dirty state | `cc6e18ef28aa5317030eba893dc66e6cfd084d37` (`v2.18.4-30-gcc6e18ef`, clean direct checkout). [Server bindings](https://github.com/Hexalith/Hexalith.Platform/blob/cc6e18ef28aa5317030eba893dc66e6cfd084d37/src/Hexalith.Platform.Composition/PlatformServerBindings.cs) and [local adapters](https://github.com/Hexalith/Hexalith.Platform/blob/cc6e18ef28aa5317030eba893dc66e6cfd084d37/src/Hexalith.Platform.Composition/PlatformLocalProfile.cs) were inspected. That Platform commit's own owner gitlinks differ from the Folders checkout's inputs. |
| Builds catalog gitlink / observed tool pin | Folders pins Builds `2a7c80630e4fe2a13b322fd4c1d9410adf64fa9a` and `hexalith.builds.module.cli` `6.15.2`. Direct Platform pins Builds `e4c75d97deb0a22ea277dcffe4712f65ba62aad0` and CLI `6.15.0`. Accepted catalog/tool mapping and current adoption checks remain pending. |
| Implementation / composition-only evidence | The Folders [declaration](hexalith.module-manifest.v2.json) identifies the two enabled servers and gateway extension. Platform's [released declaration provenance](https://github.com/Hexalith/Hexalith.Platform/blob/cc6e18ef28aa5317030eba893dc66e6cfd084d37/src/Hexalith.Platform.Composition/Declarations/provenance.json) identifies Folders 2.6.1 at `16a73a080c64ea6d72bd1e07e8003ab51907e4c9`. This is not the inspected Folders source or proof of a loaded artifact. |
| Registration acceptance by module owner / Platform owner / UTC date | pending |

Record one row per enabled server; add rows as needed. Paths are relative to the
mapped owner. Record pending package support explicitly when an image/release has
not been qualified.

| Module/server / appId / resourceId | Platform project binding / implementation reference | Image binding / catalog version / released declaration provenance | Accountable owner / review |
| --- | --- | --- | --- |
| `folders/domain` / `folders` / `folders` | `ReferenceProjects` binds `src/Hexalith.Folders.Server/Hexalith.Folders.Server.csproj`. | `ReferenceImages` binds `registry.hexalith.com/hexalith-folders-server`. The declared gateway extension is `Hexalith.Folders.EventStoreExtensions` (`folders`, API major 1). Exact image and loaded extension provenance pending. | Folders release maintainer and Platform maintainer / pending |
| `folders/workers` / `folders-workers` / `folders-workers` | `ReferenceProjects` binds `src/Hexalith.Folders.Workers/Hexalith.Folders.Workers.csproj`. | `ReferenceImages` binds `registry.hexalith.com/hexalith-folders-workers`. Exact image provenance pending. | Folders release maintainer and Platform maintainer / pending |
| `folders/ui` | Not enabled in this declaration. Do not count it in the enrolled server/worker cohort. | Any separately selected UI image and confidential-client configuration need their own provenance. | Folders and Platform owners / out of this declared cohort |

| Full configuration key / module/server scope | Local profile / structured binding / secret reference | Authentication/signing propagation / token adapter and implementation | Owner / evidence |
| --- | --- | --- | --- |
| `Folders:ApiRouting:Mode` (`folders/domain`) | Default `V1Only` (`FoldersApiRouting.ResolveMode`); invalid/empty mode fails startup. Production stays `V1Only` until Story 1.17 exposure gate passes. | The inspected Projects revision retains the v1 adapter. Verify actual consumer routing on the selected graph and prove v2 compatibility before any future `V2Only` decision. | `@jpiquot` / `FoldersApiRoutingModeTests` (local) |
| `APP_API_TOKEN` (`folders/domain`, `folders/workers`) | Declared secret `app-channel-token` (`configurationKey: APP_API_TOKEN`). | `PlatformLocalProfile.BindFolders` pairs the local receiver and EventStore app channel tokens. | `@jpiquot` / static only, hosted scope pending |
| `Authentication:WorkloadIssuer:ClientSecret`, `Authentication:WorkloadIssuer:ClientId`, `Authentication:WorkloadIssuer:Workload` (`folders/domain`, `folders/workers`) | Declared secret `workload-client-secret`; client ID and workload identity (`folders` / `folders-workers`) supplied by environment profile. | Outbound EventStore workload client-credentials assertion; requires matching Keycloak/OIDC confidential client enrollment. | `@jpiquot` / pending |
| `Authentication:HumanAuthorityReceipt:SigningKey` (`folders/domain`, shared with `eventstore/gateway`) | Environment secret reference only. | `BindFolders` propagates a shared local receipt key. `HumanAuthorityReceiptVerifier` verifies it on `/process` alongside the EventStore workload assertion. | `@jpiquot` / static only, hosted scope pending |
| `Authentication:BoundStreamRead:PrivateKey` and `Authentication:NativeSourceScan:PrivateKey` (`folders/domain`, `folders/workers`) | Per-workload proof inputs, with corresponding public trust and the allowed domain `folders` on `eventstore/gateway`. | `BindFolders` wires both proof transports locally. | `@jpiquot` / static only, hosted bound read and scan pending |
| `Folders:Authentication:Authority`, `MetadataAddress`, `Audience`, `ValidIssuer`, `RequireHttpsMetadata` (with `Authentication:JwtBearer:*` fallback) (`folders/domain`) | Environment OIDC settings (`RequireHttpsMetadata=true` outside Development/Test). | Validated at startup by `FoldersOidcOptionsValidator` for human bearer requests. | `@jpiquot` / pending |
| `EventStore:CommandStatus:StateStoreName`, `EventStore:DataProtection:StateStoreName`, `EventStore:Projections:ReadModelStateStoreName` (`folders/domain`, `folders/workers`) | Declared Dapr `state` role (`authoritative-restore`). | Platform injects scoped state store name; `folders` and `folders-workers` share the same read-model state store (`keyPrefix=none`). | `@jpiquot` / pending |
| `EventStore:ProjectionChanges:PubSubName` (`folders/domain`), `Folders:Workers:PubSubName` (`folders/workers`), `Folders:Workers:MemoriesPubSubName` (`folders/workers`) | Declared Dapr `pubsub` roles `events` and `worker-inbound-events` (`rebuild-only`). | `Folders:Workers:PubSubName` binds isolated inbound worker broker (`folders-workers-pubsub` in conformance); `Folders:Workers:MemoriesPubSubName` binds outbound `memories-events` publication. | `@jpiquot` / `SemanticIndexingWorkerRegistrationTests` (local) |
| `EventStore:Publisher:TopicOverrides:folders` (`eventstore/gateway`) | Value `folders.events` (`deploy/dapr/production/sidecar-config-bindings.yaml`). | The local profile binds the gateway topic override and the corresponding Memories source routing. | `@jpiquot` / static only, hosted profile pending |
| `EventStore:Gateway:BaseAddress` (`folders/domain`), `Memories:BaseAddress` (`folders/domain`) | Defaults `http://eventstore` and Dapr sidecar invoke `{DAPR_HTTP_ENDPOINT}/v1.0/invoke/memories/method/`. | Outbound command submission and authorized Memories search facade (`GET /api/search`). | `@jpiquot` / pending |

| Tenant | Domain | Version | appId | Method | Gateway settings / preservation and filtering evidence / owner |
| --- | --- | --- | --- | --- | --- |
| Exact hosted tenant pending | `folders` | Expected `v1` gateway registration, separate from REST routing mode. Confirm against selected settings. | `folders` | POST `/process`, `/query`, `/project`, `/project/v2`, `/admin/operational-index-metadata` | `PlatformGatewayConfiguration` preserves selected appIds and filters unselected ones in source. Folders and Platform owners must attach the actual selected tuple, allowed callbacks and selection/filtering evidence. |

| Dapr and acceptance evidence | Reference / owner / status |
| --- | --- |
| Capabilities / injected scoped components | The declaration and Platform model contain `state`, `events` and `worker-inbound-events`. Verify scoped state, isolated worker inbound pub/sub and Memories outbound publication on the selected graph. The original adoption observations apply only to the original intake. |
| Declarative subscriptions / delivery routes / dead-letter policy | `folders/domain` declares `tenant-events-domain` (`tenants.events` -> `/tenants/events`, `deadLetter: none`). `folders/workers` currently retains programmatic `WithTopic` subscriptions for `tenants.events` (`deadletter.tenants.events`) and `folders.events` (`deadletter.folders.events`) because v2 topic inventory cannot name dotted physical dead-letter topics / `@jpiquot` / **pending** |
| Deny-by-default receiver ACL / approved callers and verbs / mTLS | Authoritative production conformance input at `deploy/dapr/production/accesscontrol.yaml` and `deploy/dapr/production/daprsystem.yaml`: `eventstore` -> `folders` (`POST /process`, `/project`; v2 manifest adds `/query`, `/project/v2`, `/admin/operational-index-metadata`); `folders` -> `memories` (`GET /api/search`); `folders-workers` denies all inbound service invoke / `@jpiquot` / **pending Platform policy generation & live mTLS proof** |
| Static/model policy evidence, qualified as synthetic where applicable | Local synthetic evidence only: `DaprPolicyConformanceTests`, `FoldersEventStoreExtensionTests`, `WorkersHostSecurityEnrollmentTests`, `SemanticIndexingWorkerRegistrationTests` / `@jpiquot` / **synthetic only; Platform composition pending** |
| Ordinary public CLI run/debug/down command and diagnostic references | Pending exact-graph adoption, readiness and teardown evidence. The internal project override is not the public runner. |
| Real-owner live readiness / policy acceptance | pending |
| Human SM-2 checklist / breakpoint and source-edit evidence / Story 3.11 | `module/sm-2-checklist.md` seeded / **pending** |
| Package/released-image acceptance | Folders release maintainer and Platform composition owner to attach exact content-addressed Server, Workers and composed EventStore images, configuration/profile and manifest digests, and source and signed package provenance. Existing publication evidence is retained in its own scope. Do not republish packages to fill this gap. |
| Recovery / fence hooks & smoke suite mapping | `lifecycle.recoveryInventory` declares the 5 rebuild-only Folders projections; `lifecycle.criticalFlows` declares `folder-lifecycle` on `folders-domain`. `smokeSurfaces`, `recoveryHooks`, and `fenceHooks` remain empty `[]` until Platform registers Folders' check suite (`10-1`) and Story 13.7 / `EXT-ES-RECOVERY` implements executable recovery/fence tasks. |
| Historical Dapr timeout disposition / new live evidence | unresolved / pending |

- [ ] Both named owners reviewed the direct Platform revision containing every required binding and adapter.
- [ ] The reviewed gateway tuple survives selection and disappears when its appId is unselected.
- [ ] Required implementation and static/model policy evidence are attached before ordinary CLI commands.
- [ ] Ordinary CLI qualification and real-owner live/SM-2 acceptance are recorded separately; unobserved evidence remains pending.

The [Projects host-artifact handoff](https://github.com/Hexalith/Hexalith.Projects/blob/d4c5d47a7d9850e4f83a2b53f91ac28c68a30556/docs/runbooks/story-1-17-projects-host-artifact-next-action-2026-11-16.md)
is historical. Projects' accountable registration and hosted receipts are tracked
in its owner repository's `module/platform-handoff.md`. Platform tuple preflight
at `cc6e18ef28aa5317030eba893dc66e6cfd084d37` did not pass
([run 47626109699](https://github.com/Hexalith/Hexalith.Platform/actions/runs/47626109699)).
Platform and Builds maintainers must reconcile the selected source graph and
qualify it before this milestone can pass.

Result: **pending**. Folders remains `V1Only`, T0 is unset, and activation
authority is null. No staging, deployment or tracker transition is authorized by
this handoff.
