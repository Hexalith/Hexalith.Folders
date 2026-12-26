# Security Redaction CI Gates

The `security-redaction-ci` gate (`tests/tools/run-security-redaction-ci-gates.ps1`) provides a focused, metadata-only, offline check for sentinel, redaction, forbidden-field, tenant cache-key, and governance leakage controls. It requires only PowerShell 7, the .NET SDK pinned by `global.json`, and explicit root-level submodule initialization.

## Local Command

Run from the repository root:

```powershell
pwsh -NoProfile -File tests/tools/run-security-redaction-ci-gates.ps1
pwsh -NoProfile -File tests/tools/run-security-redaction-ci-gates.ps1 -SkipRestoreBuild -Configuration Release
pwsh -NoProfile -File tests/tools/run-security-redaction-ci-gates.ps1 -SkipRestoreBuild -Configuration Release -OutputPath _bmad-output/gates/security-redaction-ci/latest.json
```

Supported parameters:

- `-SkipRestoreBuild` (alias `-NoRestore`): skips the project build step and verifies that the prebuilt `Hexalith.Folders.Contracts.Tests` assembly exists for the selected configuration. When omitted, the script builds `tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj` with `-m:1` and `-p:UseNuGetDeps=true` (`Release`) or `-p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false` (`Debug`).
- `-Configuration`: build and test configuration (`Release` by default, or `Debug`).
- `-OutputPath` (alias `-ReportPath`): optional destination path for the JSON gate report. Defaults to `_bmad-output/gates/security-redaction-ci/latest.json`. When an output path outside the repository is supplied, the report is written there while its embedded `report_path` metadata stays sanitized to the default repository-relative path.

The gate does not require provider credentials, production secrets, tenant seed data, service containers, Dapr sidecars, Keycloak, Redis, GitHub, Forgejo, Playwright browser installation, live provider calls, production endpoints, package publishing, container publishing, release upload, or artifact upload.

## Categories

- `sentinel-and-redaction-channels` (`Hexalith.Folders.Contracts.Tests.OpenApi.SafetyInvariantGateTests`): verifies the synthetic sentinel vocabulary, telemetry surface inventory, quarantined negative controls, covered source resolution, output-channel leakage scans across OpenAPI, context query, safe-denial, diagnostic, and runtime artifact inventory surfaces, bounded missing-channel diagnostics, and safety gate documentation parity.
- `forbidden-field-diagnostics` (`Hexalith.Folders.Contracts.Tests.OpenApi.AuditOpsConsoleContractGroupTests`): verifies audit and operations-console OpenAPI contract groups, metadata-only diagnostic examples, and redacted OpenAPI wrappers that forbid `value` when redacted.
- `tenant-cache-key-and-governance` (`Hexalith.Folders.Contracts.Tests.OpenApi.GovernanceCompletenessGateTests`): runs tenant cache-key lint, cache-key exception-review checks and negative controls, and governance completeness checks.

## Dynamic Class-Level Discovery and Behavioral Verification

Project: `tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj`

Target test classes:

- `Hexalith.Folders.Contracts.Tests.OpenApi.SafetyInvariantGateTests`
- `Hexalith.Folders.Contracts.Tests.OpenApi.AuditOpsConsoleContractGroupTests`
- `Hexalith.Folders.Contracts.Tests.OpenApi.GovernanceCompletenessGateTests`

Rather than maintaining a hardcoded list of test method names, the script selects each category at the test-class level and validates execution behaviorally through `tests/tools/behavioral-trx-gate-helpers.ps1`:

1. Discovers every test case in the target class via `dotnet test --project ... --configuration <Configuration> --no-build --filter-class <test_class> --list-tests` and parses the output with `Parse-MtpDiscoveredTests`.
2. Executes the target class with `--filter-class <test_class>` and `--report-xunit-trx` into a temporary TRX directory.
3. Verifies the TRX report with `Test-BehavioralTrxGateResult` (`-DiscoveryMode 'test-case'`), failing closed on missing prerequisites, malformed discovery output, zero or vacuous execution, discovery-to-execution mismatch, unexpected test classes, skipped or not-executed tests, or any failing test.

Because discovery is class-level and dynamic, new tests added to any of the three target classes are enforced automatically without editing a static method list.

The script deliberately does not call `run-baseline-ci-gates.ps1`, `run-contract-parity-ci-gates.ps1`, `run-dapr-policy-conformance-gates.ps1`, `run-container-image-gates.ps1`, or `run-governance-completeness-gates.ps1`. Existing focused gates remain usable for their broader lanes.

## Report

The script writes `_bmad-output/gates/security-redaction-ci/latest.json` (or the path passed to `-OutputPath`) containing only metadata-only fields: `gate` (`security-redaction-ci`), `status`, repository-relative `report_path`, `diagnostic_policy` (`metadata-only`), `categories`, `test_gates` (`category`, `project_path`, `test_class`, `artifact_paths`), and per-category `results` (`category`, `project_path`, `test_class`, `artifact_paths`, `discovered_test_count`, `executed_test_count`, `passed_test_count`, `status`, `exit_code`). Reports and diagnostics identify category, emitting channel where the source test provides it, rule/category, sample ID or exception rule ID, and repository-relative artifact path without echoing raw sentinel values, file contents, provider payloads, token-shaped strings, credential material, tenant data, cache-key values, local absolute paths, production URLs, stack traces, or unauthorized-resource hints.

## Fixture and Gate Ownership

- `tests/fixtures/audit-leakage-corpus.json` owns the authoritative synthetic sentinel vocabulary.
- `tests/fixtures/safety-channel-inventory.json` owns safety channel coverage and repository-relative artifact source resolution.
- `tests/fixtures/quarantine/safety-negative-controls.json` owns contaminated negative controls and must remain quarantined.
- `tests/fixtures/cache-key-exceptions.yaml` owns reviewed tenant cache-key lint exceptions.
- `docs/contract/safety-invariant-ci-gates.md` and `docs/contract/governance-and-completeness-ci-gates.md` document the underlying safety and governance gate contracts verified as required inputs.
- `SafetyInvariantGateTests` owns sentinel, redaction, output-channel, missing-channel, and bounded diagnostic leakage checks.
- `AuditOpsConsoleContractGroupTests` owns audit and operations-console schema, metadata-only example, and redacted forbidden-field checks.
- `GovernanceCompletenessGateTests` owns tenant cache-key lint, exception-review, and governance completeness checks.

## Adjacent Gate Relationship

In module CI, `.github/actions/after-unit-tests/action.yml` runs the complete `Hexalith.Folders.Contracts.Tests` assembly (covering all three classes above) alongside the other delegated product test projects and loopback ingress checks. The focused `run-security-redaction-ci-gates.ps1`, `run-safety-invariant-gates.ps1`, `run-governance-completeness-gates.ps1`, and `run-dapr-policy-conformance-gates.ps1` scripts remain available for targeted local and pre-release runs.

## Submodule Policy

Use only the explicit root-level command:

```text
git submodule update --init --checkout references/Hexalith.AI.Tools references/Hexalith.Builds references/Hexalith.Commons references/Hexalith.EventStore references/Hexalith.FrontComposer references/Hexalith.Memories references/Hexalith.PolymorphicSerializations references/Hexalith.Tenants
```

Nested recursive initialization is forbidden unless the user explicitly requests nested submodule work.
