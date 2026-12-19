# Dapr Policy Conformance Handoff

Hexalith.Folders keeps two Dapr policy tracks:

- Local AppHost development uses `src/Hexalith.Folders.AppHost/DaprComponents/accesscontrol.yaml`. It is explicitly local-only and remains permissive with `spec.accessControl.defaultAction: allow` so developer sidecars can start without production dependencies.
- Production conformance uses sanitized repository artifacts under `deploy/dapr/production/`. These files are non-secret evidence for platform promotion and CI validation; deployment tooling may template namespace and trust-domain values before applying equivalent policy in the production operations repository.

## Production Artifacts

- `deploy/dapr/production/accesscontrol.yaml` contains per-target Dapr `Configuration` documents for the stable app IDs `eventstore`, `tenants`, `folders`, `folders-workers`, `folders-ui`, and `memories`. Every target defaults to deny. Callers must match the configured namespace and trust domain. The complete invocation list follows.
  - `eventstore` may call `POST /process` and `POST /project` on `folders`.
  - `folders` and `folders-workers` may call `GET /ready` on `tenants` and `eventstore`.
  - Only `folders` may call `GET /api/search` and `GET /api/v1/health` on `memories`. Workers publish indexing events through pub/sub.
  - `folders-ui` has no invocation grant. Its authenticated operator session uses the protected Server endpoint over approved bearer transport.
- `deploy/dapr/production/sidecar-config-bindings.yaml` contains sanitized Kustomize-style patch fragments proving that each stable Dapr app ID is bound to its matching production access-control `Configuration` through the `dapr.io/config` annotation.
- `deploy/dapr/production/daprsystem.yaml` captures the control-plane mTLS requirement with `metadata.name: daprsystem`, `metadata.namespace: dapr-system`, `spec.mtls.enabled: true`, and bounded certificate timing settings. It intentionally contains no certificates, tokens, or secret material.
- On the shared `pubsub` component defined in `deploy/dapr/production/pubsub.yaml`, `eventstore` publishes `tenants.events`, `folders.events`, `deadletter.tenants.events`, and `deadletter.folders.events`. Both dead-letter topics are protected and have no shared-component subscribers. `folders` subscribes to tenant events. `folders-workers` subscribes through `pubsub.workers.yaml`, which sets `concurrency: 1`, permits worker dead-letter publication, and uses the inbound retry policy in `resiliency.yaml`.
- `tests/fixtures/dapr-policy-conformance.yaml` maps allow rules to synthetic positive and negative cases. The fixture includes a normalized semantic hash of the production access-control policy so policy changes fail unless conformance cases are updated in the same change.

## Gate Behavior

Run the metadata-only conformance gate locally:

```powershell
./tests/tools/run-dapr-policy-conformance-gates.ps1
```

If restore and build already ran, use:

```powershell
./tests/tools/run-dapr-policy-conformance-gates.ps1 -SkipRestoreBuild -Configuration Release
```

Set `-Configuration` to the configuration that was built; it defaults to `Debug`
when the gate performs its own restore and build.

The gate validates:

- production access-control policy shape is fail-closed;
- every target uses deny-by-default and the synthetic production trust domain and namespace;
- no wildcard allow operations or wildcard HTTP verbs are introduced;
- production mTLS evidence is separate from service-invocation policy and enabled;
- every stable app ID has a production sidecar binding to its access-control configuration;
- the protected tenant-event pub/sub topic has explicit publishing and subscription scopes;
- the local AppHost policy remains local-only and permissive;
- negative controls cover unknown source app, known unauthorized source app, wrong target app, wrong operation, wrong HTTP verb, wrong namespace, and wrong trust domain;
- diagnostics and generated reports stay metadata-only.

Production allow rules may not use wildcard operation names, wildcard HTTP verbs, or an empty/blank HTTP verb list (which Dapr treats as all verbs). The static conformance gate rejects these unconditionally — there is no fixture-level exception or justification field. Introducing a bounded wildcard requires a deliberate, reviewed change to `tests/Hexalith.Folders.Contracts.Tests/OpenApi/DaprPolicyConformanceTests.cs`.

The focused CI workflow runs this script with `actions/checkout` configured as `submodules: false` and without production secrets or endpoints.

## Promotion Notes

Platform operators should mirror or promote the sanitized repository policy into the production operations repository, applying environment-specific namespace and trust-domain templating there. Any additional service-invocation allow rule must be added to the production policy, the conformance fixture, and the negative controls together. Any additional protected pub/sub topic must be added to the production component scope artifact and validated with positive and negative scope expectations.

The scheduled policy conformance lane for Story 7.8 is `policy-conformance-gates` in `.github/workflows/policy-conformance.yml`. It runs `tests/tools/run-scheduled-policy-conformance-gates.ps1`, wraps this static gate, writes `_bmad-output/gates/policy-conformance/latest.json`, and carries the live Dapr/kind denial lane as `reference_pending_story_7_8` until isolated synthetic apps prove denied service invocation returns HTTP `403`. The original static gate remains available for `contract-spine.yml` and writes `_bmad-output/gates/dapr-policy-conformance/latest.json`.
