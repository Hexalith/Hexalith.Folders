# Folders K12 source candidate

This packet is for the upstream discovery and mutation boundary only. It is not
a publication, an enrollment or legacy retirement decision, or a qualification
of the published source-free helper.

## Sources and patch ownership

- The spec's Folders workspace baseline is `aa9d5bebbb5fff2bc25b2af1d71d43abc45123dc`.
  Its isolated Server and Contracts builds fail on the unrelated Forgejo
  `FetchExpectedHead` CA1822. The patch was replayed on the local
  `origin/main` Folders object `21381765ae29b0b9c0e5b9d4562d96f099f9e6df`.
  That revision already includes both undecorated K12 DTOs.
- EventStore source is `6e2a5d7d58376b16e53928497c42666bbafdf023` and
  [its patch](eventstore.patch) is generic to schema-v3 UI-only catalog rows.
  [The Folders patch](folders.patch) is against the replay base. No source was applied
  to either shared checkout by this job.
- The [base manifest](base-revisions.txt) and `*.base-gitlinks.txt` list
  source object identifiers. The source graph selects the local EventStore
  and McpCli revisions from that manifest rather than the Folders gitlinks
  for those modules, and loads Platform from the recorded revision.
  It selects the Folders durability README's compatible FrontComposer
  `d1a6f9f79053ad552d17e27e8e58a675e79e5c16` source. The remaining selected
  Commons, Tenants, Memories and PolymorphicSerializations roots match the
  Folders gitlinks. Each root's Builds props came from its own recorded pin.
  These were source copies from existing local Git objects, without any nested
  submodule initialization.
- The [patch hashes](candidate-patch-hashes.txt) identify the exact candidate.
  The tracked PD10 candidate manifest was regenerated without promoting the
  candidate, its exposure or its approval status.

## Scoped verification

All builds used .NET SDK 11.0.100 with Debug configurations. Project-reference
builds set `UseHexalithProjectReferences=true`, canonical source owner roots,
`HexalithTenantsBasePath=<tenants>/src`, and `RestoreDisableParallel=true`.
The AppHost additionally set `HexalithEventStoreVersion=5.8.0` and
`EnablePrivateCatalogInvocationProof=true`, per the durability README.
Package audits were not disabled. The scoped EventStore routing, Folders
Server, McpCli Contracts, PD10 manifest and AppHost component runs passed
4, 204, 51, 21 and 28 cases respectively with no skips. The unfiltered
Contracts run passed 717 of 719 and timed out in two tool-runner rows under
host load. Both rows passed on a serialized 30-case rerun. These are separate
recorded runs, not a clean 719-case rerun.

- [EventStore Server build](eventstore-build-canonical.log) and
  [RouteCatalogV3IngressTests](eventstore-routing-tests.log).
- [Folders Server test build](folders-server-rebuild.log) and
  [focused v1, enabled v2, native, catalog and parity tests](folders-server-tests-final.log).
- [Contracts qualification build](folders-contracts-build-qualification.log),
  [McpCli-specific Contracts tests](folders-contracts-focused-tests.log), and
  [unfiltered rerun with the parity generator built](folders-contracts-tests-requalified.log) and [tool-runner retry](folders-contracts-runner-retry.log).
- [Real issuer plugin build and policy tests](issuer-plugin-build.log).
- [McpCli fixture build](mcpcli-fixture-build.log),
  [isolated fixture artifact digests](mcpcli-build-hashes.txt), and
  [offline control](mcpcli-offline-control.log). Both McpCli heads are the
  unmodified source from the recorded SHA. The isolated `2.5.1-k12candidate`
  Contracts package and test-only 5.8.0 EventStore / 5.0.3 decoration alignment
  were not published or applied to McpCli's dependency policy. This is not a
  verdict on the production or published dependency graph.

## Isolated live lane

The AppHost fixture uses a real Folders process, Folders-composed EventStore
Gateway, Tenants, Keycloak, Dapr, private Redis and a disposable Forgejo remote.
The qualification acquires separate signed agent and confidential UI credentials
for the same fixture subject and verifies their action grants. A separate
confidential client exercises a service-surface bearer on that same granted
subject, so an absent business grant cannot explain its denial. Actual workload
assertion enrollment is separate from those surface tokens.

The [source environment template](source-env.template.sh) selects canonical roots.
The [probe](probe-live-heads.py) uses the recorded McpCli conformance driver with
a bearer-env profile, not its synthetic loopback JWT. A private counting proxy
forwards the real Gateway's metadata unchanged and rejects any unexpected POST.
The [launcher](run-live-candidate.sh) invokes the Platform run-owned fixture
launcher and retains only redacted live evidence. The checked-in console is
unchanged.

The [passing attempt](live-qualification-redacted.log) ran one explicit case
with zero failures or skips in 185.631 seconds. The
[structured result](live-boundary-result.json) binds the catalog generation,
digest and loaded process assemblies to the checks. Both connected heads
omitted both K12 commands and retained the eligible CreateFolder control.
They declined both submissions with `unknown_operation`, with eight real
metadata GETs and zero POSTs.

Direct Gateway and chained Folders requests with the granted agent/service
surfaces changed neither admission/status nor either retained stream or the
SDK content keyspace. A confidential UI credential preserved archive and
legacy/native file intake through durable events and exact persisted body
bytes. Wrong-task and wrong-fence UI attempts were also refused without
staging content. Component tests cover enabled v2 compatibility. The live
test exercised v1 plus native intake.

[Attempt 1](live-qualification-attempt-1.log) stopped at isolated Docker
Sentry startup. [Attempt 2](live-qualification-attempt-2.log) proved
connected discovery but stopped on an invalid test-only organization grant.
The passing attempt used the supported folder grant. The launcher reported
no remaining owned containers or temporary paths. See the [build hashes](apphost-build-hashes.txt)
and [exact live command](live-command.txt).

Issuance prerequisites remain in the identity patch. This legacy REST check
does not qualify an untested standalone legacy binary or any production OIDC
configuration. The published source-free helper and dependency alignment,
plus the independent enrollment and retirement gates, remain open.
