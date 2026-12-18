# Safety Invariant CI Gates

Story 1.15 wires the metadata-only safety gate for the Contract Spine, generated artifacts, local gate diagnostics, and the current repository examples. It does not implement runtime redaction handlers, provider adapters, tenant-prefixed cache-key lint, exit-criteria gates, or parity-completeness checks; Story 1.16 still owns those adjacent governance gates.

## Local Command

Run from the repository root with PowerShell 7, the SDK version in `global.json`, and Python 3 with the `cryptography` package. The process checks need permission to bind ephemeral loopback ports.

```powershell
.\tests\tools\run-safety-invariant-gates.ps1
```

After restore and build, the tests run offline. Story 13.6 adds provider throttling, content neutralization and redaction checks alongside the contract inventory. A synthetic provider exercises retry and concurrency limits without contacting GitHub or Forgejo.

`tests/tools/verify-ingress-hosts.py` starts the Release Server, Workers, UI and EventStore processes on loopback and exercises CLI and MCP over standard input and output. It uses ephemeral test identities and a local backend to check admission, body limits, stalled connections, deadlines, cancellation and safe errors. The test process uses reduced limits for selected scenarios. It requires no Aspire orchestration, sidecars, external identity service, production secrets or nested submodule initialization.

CI can pass `-SkipRestoreBuild` after an existing repository-root restore/build lane. `-NoRestore` remains an alias for older local notes, but new documentation should use `-SkipRestoreBuild` so the flag describes what it skips.

Before launching the tests, the runner checks for the Release test assembly, its .NET entry-point manifests, and its Folders project dependencies. Missing files produce a `prerequisite_drift` report and a nonzero exit. Ordinary test failures retain their exit code and `failed` status.

## CI Job

The module's after-unit-tests action runs the complete Contracts, Client, core provider and Server projects. It also runs `python3 -B tests/tools/verify-ingress-hosts.py` against the shared Release outputs. This loopback check requires Python 3 with the cryptography package and local sockets. It reports only check names and outcomes. Run the focused `./tests/tools/run-safety-invariant-gates.ps1 -SkipRestoreBuild` locally to repeat the contract inventory, runtime suites and process checks.

## Gate Inputs

- `tests/fixtures/audit-leakage-corpus.json`: authoritative sentinel vocabulary, classifications, forbidden surfaces, and allowed provenance-safe representations.
- `tests/fixtures/safety-channel-inventory.json`: channel manifest with owner, artifact source, prerequisite status, safe absence diagnostic, coverage notes, absence reason where applicable, and scan flag.
- `tests/fixtures/quarantine/safety-negative-controls.json`: opt-in contaminated controls used only to prove detection and sanitized failure output.
- `tests/fixtures/quarantine/safety-yaml-negative-controls.yaml`: escaped synthetic keys and scalar values used to exercise decoded YAML scans.
- `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml`: OpenAPI and Problem Details examples.
- `tests/fixtures/parity-contract.yaml` and `src/Hexalith.Folders.Client/Generated`: generated-artifact leakage checks only.
- `docs/contract/*.md`, `.github/workflows/contract-spine.yml`, and `tests/tools/*.ps1`: developer and CI diagnostic surfaces.

Inputs must be strict UTF-8, with an optional UTF-8 BOM, and no embedded NUL characters. Unsupported encodings, invalid bytes, missing or unreadable files, and inputs larger than 8 MiB fail with a fixed metadata-only prerequisite diagnostic. The gate does not guess alternative encodings or replace invalid bytes.

JSON and YAML fixtures have a maximum collection depth of 64. JSON rejects duplicate decoded property names in every object, including objects inside arrays. Names remain case-sensitive and independent objects may reuse them. YAML artifact scans require a single document, reject aliases before constructing representation nodes, and permit at most 100,000 parsing events. They scan both the source text and decoded keys and values. OpenAPI shape checks require a mapping root. Parser messages, input fragments, file paths, and inner exceptions are excluded from input-failure diagnostics.

Scanned files and their parent directories must use a single case spelling across the inventory. Case collisions produce a bounded prerequisite diagnostic, including when the paths come from different channel declarations.

## Diagnostics

Allowed fields are gate name, hashed repository-relative path, output channel, rule ID, synthetic sample ID, category, classification, owner story, content hash, and remediation hint. The gate must not echo forbidden values, raw payloads, file contents, patch bodies, credential material, generated context payloads, local absolute paths, production URLs, tenant data, provider responses, cursor values, counts, ordering hints, stack traces, raw repository paths, or unauthorized-resource hints.

The bounded exception factory accepts `SAFETY-CHANNEL-MISSING`, `SAFETY-PREREQUISITE-DRIFT`, `SAFETY-FORBIDDEN-VALUE`, `SAFETY-FORBIDDEN-DIAGNOSTIC`, and `SAFETY-REQUIRED-MARKER-ABSENT`. Channel labels are limited to 128 ASCII letters, digits, underscores, dots, colons, or hyphens and start with a letter or digit. Remediation hints are limited to 256 characters without control characters or Unicode line and paragraph separators. Both fields pass the metadata-only check; invalid fields produce a fixed safe diagnostic. Absolute home, user, temporary, variable-data, and checkout paths remain forbidden in diagnostic output, including documentation.

Bounded missing-channel diagnostics:

- `SAFETY-CHANNEL-MISSING`: no implementation exists yet for the channel, and the manifest records the owner story.
- `SAFETY-PREREQUISITE-DRIFT`: the channel should have an artifact or seam, but the expected source is absent or stale.

Pending channels can supply a bounded `remediation_hint` in the inventory. An omitted hint directs the owner to add a repository-relative artifact source. A required marker missing from a present artifact emits `SAFETY-REQUIRED-MARKER-ABSENT`. A missing context-query operation emits `SAFETY-PREREQUISITE-DRIFT`.

`reference-pending` is acceptable only when the channel has no runtime artifact in the current repository state, the owner story is explicit, and the manifest records a bounded absence reason. Claimed `covered` entries fail closed when their repository-relative source is stale.

The inventory covers audit records, projections, provider diagnostics, and console payload contract examples through the checked-in OpenAPI and generated client artifacts. Story 4.14 supplies runtime sources for logs, traces, telemetry names, metric counters, exception metadata, baggage, and event emission examples.

## Classification Rules

The corpus is the only vocabulary source for this gate. Unknown classifications, missing `forbidden_output_surfaces`, missing `allowed_provenance_representations`, absent `synthetic_sentinel`, absent `synthetic_data_only`, or local synonyms fail before artifact scans run.

Paths, branch names, repository names, commit messages, actor metadata, folder/workspace/task identifiers, provider correlation references, and diagnostic metadata are classified, not blanket-deleted. Allowed output uses sample IDs, bounded classifications, redaction markers, content hashes, operation IDs, schema pointers, gate names, rule IDs, and repository-relative paths.

Telemetry is split into distinct scan surfaces: traces, span names, metric labels, metric names, event names, counters, telemetry attributes, exception metadata, and baggage. New telemetry examples must declare the exact surface they exercise instead of relying on a flat traces or metrics bucket.

## Negative Controls

Contaminated samples live only under `tests/fixtures/quarantine/`. Normal artifact scans exclude that path. Tests opt in to the quarantine fixture to prove forbidden values are detected, and assertion messages report only metadata such as sample ID, channel, classification, category, and rule ID.

## Safe States

Redacted, unknown, missing, hidden, unauthorized, stale, and unavailable states are distinct:

- `redacted`: a value exists for an authorized audience but is deliberately withheld.
- `unknown`: the system cannot determine the value without leaking or exceeding the current authority.
- `missing`: the value is absent after authorization.
- `hidden` and `unauthorized`: the response must not disclose existence.
- `stale`: projection or diagnostic freshness is below the requested consistency.
- `unavailable`: the channel or projection is not currently reachable.

Safe-denial and context-query examples must authorize before observation: tenant access, folder ACL, path policy, sensitivity classification, limits, then search, glob, partial-read, or metadata execution.

## Reviewer Checklist

- Corpus changes are synthetic-only, reviewer-visible, classified, and safe to commit.
- New categories appear in `audit-leakage-corpus.json`, not only in test code.
- Negative controls remain quarantined and are not referenced by normative examples.
- Failure messages and CI logs never echo the forbidden value.
- Channel inventory entries either resolve to existing repository-relative sources or explicitly declare `reference-pending` / `prerequisite-drift`.
- Generated-artifact scans remain leakage-only and do not validate drift, derivation, client correctness, exit criteria, idempotency encoding, or parity completeness.
- Story 1.16 remains owner of tenant-prefixed cache-key lint, exit-criteria gates, idempotency-encoding gates, and parity completeness.
