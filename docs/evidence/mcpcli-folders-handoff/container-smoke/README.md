# Folders image startup smoke

Copy this directory into the centrally owned disposable Linux runner. The
AppHost restores one Hexalith package, `Hexalith.Folders.Aspire`, and launches
the real Gateway, Tenants and three Folders images from `images.txt`. Nothing
requires a Folders checkout. The sample needs the first centrally published
helper that contains `AddHexalithFoldersContainers`. The published 2.5.0
helper does not contain it.

The submitted example is a build-verified candidate, not a passing startup
receipt. With the pinned platform images, static registrations did not activate
their required signed route catalog. The current native catalog composer binds
project resources. Do not retry the hosted gate until the EventStore and McpCli
owners provide supported catalog bootstrap for this container cohort. Do not
disable readiness or use a stub in its place.

Provide SDK 11.0.100, Aspire CLI 17.0.0, Docker with Aspire's container
tunnel enabled, and the runner's pinned Dapr CLI and runtime. Docker and the
AppHost must belong to the same disposable job with private networking and no
reused application state. Use the existing isolated McpCli Development
identity and fresh local Dapr control-plane profile. The runner must provision
Redis at loopback port 6379, Sentry at 50001, Placement at 6050 and Scheduler at
6060, with namespace `default`, trust domain `public` and mTLS enabled.
Export the job-generated `DAPR_TRUST_ANCHORS`, `DAPR_CERT_CHAIN` and
`DAPR_CERT_KEY` to the AppHost process. There must be no previously running
sidecars or retained Redis data. The runner needs `redis-cli`, OpenSSL,
Python 3 and `run-with-temp`.

The existing process-only McpCli namespace runner cannot simply share an
outside Docker daemon. Its loopback Redis and Dapr processes would not be
reachable through that daemon. Have Hexalith.CiCd provide a co-located,
disposable container runtime and configure the Aspire tunnel with the approved
digest-pinned base image. Do not bind the backing services publicly or
remove the deny-by-default Dapr policy as a workaround.

Set the following job inputs from the central release and runner:

- `FoldersAspireVersion`, `FOLDERS_EXPECTED_RELEASE_SHA` and
  `FOLDERS_RELEASE_URL` from the exact published NuGet release receipt.
- `FOLDERS_HOSTED_RUN_URL` from the isolated job and `FOLDERS_IMAGE_SMOKE_ISOLATED=1`
  only after the runner has established isolation.
- `FOLDERS_REGISTRY_PULL_USER` and `FOLDERS_REGISTRY_PULL_TOKEN` from the
  registry's CI pull-only credential.
- `FOLDERS_SMOKE_TUNNEL_BASE_IMAGE` from the runner's pinned Aspire tunnel
  base image.

Run from the copy, with an evidence directory outside the temporary workspace:

```bash
run-with-temp bash ./run-smoke.sh "$PWD/evidence"
```

The driver restores only from NuGet.org, verifies the package repository SHA,
pulls the five pinned images, builds Release, starts and waits through Aspire,
redacts the resource description to a few allowlisted fields, and stops only
the exact AppHost on exit. Keep the listed JSON and TSV outputs, not the
Aspire logs, Docker config, certificates, or environment, which can contain
credentials. The runner must tear down its private infrastructure on failure
or cancellation.

Each `images.txt` row contains the resource name, full OCI digest reference,
published version and source SHA. The driver checks all OCI labels against
these pins and requires the three Folders images to match the released Aspire
helper's version and source. The checked-in pins are the previous failed
diagnostic set, not a successor cohort. Replace the set from exact release
receipts before a new qualification run.

Before waiting for catalog readiness, the driver probes token-authenticated
Dapr metadata from the runner and from inside the actual Tenants container.
It uses the live sidecar's listener port on the runner and Aspire's injected
endpoint inside the container. `--isolated` may remap the requested ports.
`tenants-dapr-transport.json` distinguishes the two paths without retaining
their credentials or raw response. This is a transport check, not catalog or
query readiness.

The callback smoke requires the real Folders receiver to refuse unsigned
metadata and to accept Gateway-side invocation with a signed, short-lived
assertion under `mcpcli-live-tests`. It checks that the receiver reports
`Hexalith.Folders.Queries.ListFolderAclEntries` and that the Gateway's
explicit startup route is configured to forward its signed caller authority.
It checks Dapr app IDs and scoped State/PubSub on the Gateway, Tenants,
receiver and worker and proves one scratch key is visible across the worker
and receiver app IDs before removing it. This proves shared store coordinates
and callback startup, not query execution, ACL behavior, native catalog
enrollment or AD-23 acceptance.
