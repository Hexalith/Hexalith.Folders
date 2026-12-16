---
title: 'Credential file 0600 permissions'
type: bugfix
ticket: '3'
created: '2026-12-16'
status: draft
baseline_revision: '17c17e710f02d9196e85c81ea3a9d2bd528523da'
route: full
route_source: auto
risk: high
review: ''
review_source: ''
lenses_ran: []
review_loop_iteration: 0
context:
  - _bmad-output/initiative-folders/tickets/epic-security-and-operational-hardening/epic-security-and-operational-hardening.md
  - docs/contract/idempotency-and-parity-rules.md
  - docs/governance/approval-policy.md
  - tests/fixtures/audit-leakage-corpus.json
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R1, R2, R3, R4, R5, R6, R7, R8, R9, R10, R11, R12, R13 (Story 13.3; `HXF-SEC-004`, `NFR77`, `NFR84`; Jerome authorized scoped execution 2026-12-16 under `docs/governance/approval-policy.md`)

**Problem:** Approved credential files across CLI (`~/.hexalith/credentials.json`), MCP (`folders:auth:tokenFile` / `HEXALITH_FOLDERS_AUTH_TOKENFILE`), Server/Workers (`Folders:Confidentiality:KeyConfigFilePath`), and dev/test tooling are written with default umask or post-write `chmod` races and read without checking Unix `0600`, owner identity, symlinks, special files, or non-Unix owner-only ACLs.

**Approach:** Add one shared owner-only credential-file primitive in `src/shared/CredentialFiles/` providing atomic `0600` creation/replacement/restoration and handle-verified (`O_NOFOLLOW | O_NONBLOCK` + `fstat`) fail-closed startup/read checks with explicit-policy-only repair, wire it across CLI, MCP, Server, Workers, and credential-writing test fixtures, and attach full edge-case and secret-sentinel evidence.

## Boundaries & Constraints

**Always:**
- Enforce R3/R4 (`NFR4`/`NFR5`/`NFR77`): every exception, log, stderr, stdout, and test diagnostic is metadata-only and never exposes secret values, tokens, keys, local paths, or raw OS error text.
- Enforce R11/R12/R13 (`NFR70`/`NFR71`/`NFR73`/`NFR77`/`NFR84`): create, replace, and restore approved credential files with Unix mode `0600` (new private parent dirs `0700`) before secret bytes become observable; verify mode, regular-file type, and owner on the open handle; default to fail-closed and permit repair only under explicit policy on an owner-owned regular file.
- Preserve CLI/MCP parity (`HEXALITH_TOKEN` → file → `--token` in CLI; `HEXALITH_TOKEN` → inline → `TokenFile` in MCP; exit `64` / `usage_error` on unsafe config, exit `65` / `credential_missing` on absent token, MCP startup exit `1` on unsafe existing `TokenFile` while keeping absent `TokenFile` non-fatal).
- Keep one C# type per `.cs` file, `StringComparison.Ordinal`, `CultureInfo.InvariantCulture`, and refresh `scripts/pd10-v2-story-owned-paths.txt` + the PD10 conformance manifest.

**Never:**
- Add CLI commands, MCP tools, or new per-module CLI/MCP surfaces (`Cli` stays 7 groups / 42 commands; `Mcp` keeps `MCP → Client → Contracts`); never touch Story `5.15` retirement.
- Encroach on `13.1` (SSRF), `13.2` (fallback authz/app-port/`APP_API_TOKEN`), `13.4` (readiness/UI health), `13.5` (alerts/statestore/broker), `13.6` (rate limits/`IsSensitiveDiagnosticValue` convergence), `13.7` (prod profile/recovery/OQ12), `11.6` (bearer transport), or `12.7` (HMAC tokenizer).
- Claim OQ12/`NFR77`/`NFR84` release closure, or edit `planning-story-manifest.yaml`, historical approvals/digests, `sprint-status.yaml`, or `references/Hexalith.Builds`.
- Alter `OperationalProviderFixture` `provider-tls/key.pem` (container `git`-UID bind mount inside `0700` dir) or relax `AppHostPlatformCompositionConformanceTests` (`secretstore.memories.yaml` / `{}` `secrets.json`).

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----|----------|--------------|---------------------------|----------------|
| R12 | Positive write/read | New file under `umask 0000` or `0022` | `0700` parent, `O_CREAT\|O_EXCL` `0600` temp verified pre-write, flushed, atomically moved; read matches bytes | None |
| R12 | Replace & restore | Existing `0600` file replaced or restored | Sibling `0600` temp atomically replaces target with no non-`0600` window; temp unlinked on error | Fail closed; prior file preserved on pre-rename error |
| R12 | Group/world/exec/special | Mode `0640`/`0644`/`0604`/`0660`/`0666`/`0700`/`0755`/`4600`/`2600`/`1600` | Default `FailClosed` rejects pre-read (CLI exit `64`, MCP startup `1` / call `usage_error`, Server/Workers abort startup) | Constant `UnsafeCredentialFileException` |
| R12 | Denied owner | Mode `0000`/`0200`, or `st_uid != geteuid()` (seam) | Rejected pre-read; wrong owner rejected even under `RepairUnsafePermissions` | Constant `UnsafeCredentialFileException` |
| R12 | Explicit repair | Owner-owned regular file `0644` + `RepairUnsafePermissions` | Handle `fchmod(fd, 0600)` + re-`fstat` verifies `0600`, then reads | Fails closed on symlink/non-regular/wrong owner/`fchmod` error |
| R12 | Symlink / FIFO / race | File/dangling/parent symlink, FIFO (`mkfifo`), or swap race | `O_NOFOLLOW\|O_NONBLOCK` + `fstat` (`S_ISREG`) rejects without hanging or following link | Constant `UnsafeCredentialFileException` |
| R12 | Non-Unix (Windows seam) | Protected owner-only ACL vs inherited/non-owner/wrong-owner ACL | Protected owner-only passes; unsafe ACL fails closed; explicit repair strips non-owner ACEs | Constant `UnsafeCredentialFileException` |
| R12 | Timeout / I/O / size | Canceled token, timeout, >64 KiB file, or I/O fault | Fails closed promptly; temp unlinked, buffers zeroized | Constant `UnsafeCredentialFileException` |
| R3, R4 | Secret-sentinel redaction | `tests/fixtures/audit-leakage-corpus.json` sentinels + unique path sentinel | Zero secret/path sentinels in exceptions, CLI/MCP stdout/stderr/JSON, or `ILogger` logs | Constant diagnostic only |

</frozen-after-approval>

## Code Map

- `src/shared/CredentialFiles/*.cs` (new) -- Zero-dependency primitive (`OwnerOnlyCredentialFile`, `CredentialFileConstants`, `CredentialFilePermissionPolicy`, `CredentialFileFailureReason`, `UnsafeCredentialFileException`, `ICredentialFilePlatform`, `UnixCredentialFilePlatform`, `WindowsCredentialFilePlatform`); linked into `Cli`, `Mcp`, `Server`, `Workers`, `AppHost.Tests`.
- `src/Hexalith.Folders.Cli/{Credentials/CredentialStore.cs,Commands/CommandPipeline.cs}` -- Replace raw `File.ReadAllText` (L56–84) with fail-closed `OwnerOnlyCredentialFile` + atomic `WriteToken`/`Restore` (keep valid-`0600` malformed-JSON fallthrough); map `UnsafeCredentialFileException` in `TryResolveToken` (L214–232) to exit `64` (`client_configuration_error`).
- `src/Hexalith.Folders.Mcp/{Credentials/McpCredentialResolver.cs,Program.cs,Tooling/ToolPipeline.cs}` -- Replace `ReadFileOrNull` (L66–78) with `OwnerOnlyCredentialFile.ReadText`; validate existing `TokenFile` at startup (L36–43, exit `1` on unsafe, absent stays non-fatal); map `UnsafeCredentialFileException` to `McpFailure.UsageError` (L118–145).
- `src/Hexalith.Folders.Server/FoldersServerHostComposition.cs` (L43–47) & `src/Hexalith.Folders.Workers/FoldersWorkersHostComposition.cs` (L21–25) -- Validate `Folders:Confidentiality:KeyConfigFilePath` before `AddJsonFile` (`FailClosed` default; explicit `Folders:Confidentiality:KeyConfigPermissionPolicy=RepairUnsafePermissions` opt-in).
- `tests/Hexalith.Folders.Cli.Tests/{CredentialResolverTests.cs,TestSupport/CliTestHarness.cs}` & `tests/Hexalith.Folders.AppHost.Tests/{ConfidentialDurabilityAcceptanceFixture.cs,OperationalProviderFixture.cs,WorkloadEnrollmentComponentTests.cs,WorkloadEnrollmentConfigurationTests.cs}` -- Replace umask/write-then-`chmod` writers with `OwnerOnlyCredentialFile` (leave `provider-tls/key.pem` untouched).
- `docs/sdk/authentication.md`, `scripts/pd10-v2-story-owned-paths.txt`, `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` -- Document `0600` safety rules; update PD10 manifest.

## Tasks & Acceptance

**Execution:**
- [ ] `src/shared/CredentialFiles/*.cs` -- Implement atomic `0600` writer/replacer/restorer and handle-verified (`O_NOFOLLOW|O_NONBLOCK` + `fstat`/`fchmod`/`geteuid`) validator/reader plus Windows ACL implementation and injectable `ICredentialFilePlatform` seam -- single source of truth across all hosts and adapters.
- [ ] `src/Hexalith.Folders.Cli/{Hexalith.Folders.Cli.csproj,Credentials/CredentialStore.cs,Commands/CommandPipeline.cs}` -- Link `CredentialFiles`, harden read/startup/write/restore, map `UnsafeCredentialFileException` to exit `64` (`client_configuration_error`) -- secures `~/.hexalith/credentials.json` without changing CLI surface.
- [ ] `src/Hexalith.Folders.Mcp/{Hexalith.Folders.Mcp.csproj,Credentials/McpCredentialResolver.cs,Program.cs,Tooling/ToolPipeline.cs}` -- Link `CredentialFiles`, enforce startup + per-read `0600` checks (exit `1` startup / `usage_error` per-call) -- secures MCP token files while keeping `MCP → Client → Contracts`.
- [ ] `src/Hexalith.Folders.Server/{Hexalith.Folders.Server.csproj,FoldersServerHostComposition.cs}` & `src/Hexalith.Folders.Workers/{Hexalith.Folders.Workers.csproj,FoldersWorkersHostComposition.cs}` -- Link `CredentialFiles` and validate `KeyConfigFilePath` before `AddJsonFile` -- secures mounted confidential key files.
- [ ] `tests/Hexalith.Folders.AppHost.Tests/{Hexalith.Folders.AppHost.Tests.csproj,ConfidentialDurabilityAcceptanceFixture.cs,OperationalProviderFixture.cs,WorkloadEnrollmentComponentTests.cs,WorkloadEnrollmentConfigurationTests.cs}` & `tests/Hexalith.Folders.Cli.Tests/{CredentialResolverTests.cs,TestSupport/CliTestHarness.cs}` -- Migrate credential-file writers to `OwnerOnlyCredentialFile` -- eliminates test/dev pre-chmod races.
- [ ] `tests/Hexalith.Folders.Cli.Tests/CredentialFilePermissionsTests.cs`, `tests/Hexalith.Folders.Mcp.Tests/CredentialFilePermissionsTests.cs`, `tests/Hexalith.Folders.Server.Tests/ConfidentialKeyFilePermissionsTests.cs`, `tests/Hexalith.Folders.Workers.Tests/ConfidentialKeyFilePermissionsTests.cs` -- Cover every I/O Matrix row (real POSIX, child-process startup, race, non-Unix seam, timeout/I/O, `AuditLeakageCorpus` sentinels) -- proves Story 13.3 acceptance criteria.
- [ ] `docs/sdk/authentication.md`, `scripts/pd10-v2-story-owned-paths.txt`, `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` -- Document `0600` behavior and refresh PD10 conformance manifest -- keeps docs and PD10 gates green.

**Acceptance Criteria:**
- R12 (`NFR77`/`NFR84`): WHEN approved credential files are created, replaced, or restored on Unix, the system shall create them with mode `0600` before secret bytes are written and publish atomically with no non-`0600` window.
- R12 (`NFR77`/`NFR84`): WHEN an existing credential file is read or checked at startup with unsafe Unix permissions, denied owner access, symlink, non-regular file, unsafe non-Unix ACL, timeout, or I/O error, the system shall fail closed pre-read and repair only under explicit policy on an owner-owned regular file.
- R3, R4 (`NFR4`/`NFR5`/`NFR77`): WHEN any credential-file operation fails, the system shall emit only a constant metadata-only diagnostic with zero secret sentinels (`tests/fixtures/audit-leakage-corpus.json`) and zero local paths.

## Implementation Notes

## Plan Change Log

## Review Triage Log

## Design Notes

- **Zero-TOCTOU Unix open:** `libc` `open(path, O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC)` (per-OS/arch flags) → `SafeFileHandle` → `fstat(fd)` checking `S_ISREG`, `st_uid == geteuid()`, and `(st_mode & 07777) == 0600` on the open descriptor. Verify exact Linux `x86_64`/`arm64`/macOS `struct stat` layout (use `File.GetUnixFileMode(handle)` alongside arch-guarded `fstat` for `st_mode` file-type + `st_uid`).
- **Pre-write `0600`:** `FileStreamOptions { Mode = CreateNew, Access = Write, Share = None, UnixCreateMode = UserRead | UserWrite }` on a random sibling temp in a non-symlink `0700` parent; verify handle mode is `0600` before writing any byte (`fchmod` empty fd if umask stripped user bits, or abort+unlink), flush to disk, reject symlink target, `File.Move(..., overwrite: true)`, zeroize buffers.
- **Constant diagnostic:** `CredentialFileConstants.RejectionMessage = "Credential file must be an owner-only regular file (Unix mode 0600)."` — matches `BearerTransportPolicy.RejectionMessage`.
- **Single-definition consolidation:** Placing `src/shared/CredentialFiles/*.cs` next to `src/shared/AdapterCore/*.cs` avoids duplicating POSIX/ACL security logic across 4 hosts + `AppHost.Tests` while preserving `DependencyDirectionTests` and avoiding `IntegrationTests` type collisions.

## Verification

**Commands:**
- `dotnet restore Hexalith.Folders.slnx -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0 && dotnet build Hexalith.Folders.slnx -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0` -- expected: 0 warnings, 0 errors.
- `dotnet test --project tests/Hexalith.Folders.Cli.Tests/Hexalith.Folders.Cli.Tests.csproj -c Debug --no-build` -- expected: all CLI tests pass.
- `dotnet test --project tests/Hexalith.Folders.Mcp.Tests/Hexalith.Folders.Mcp.Tests.csproj -c Debug --no-build` -- expected: all MCP tests pass (including `DependencyDirectionTests` and startup child-process tests).
- `dotnet test --project tests/Hexalith.Folders.Server.Tests/Hexalith.Folders.Server.Tests.csproj -c Debug --no-build --filter-class Hexalith.Folders.Server.Tests.ConfidentialKeyFilePermissionsTests` -- expected: Server tests pass.
- `dotnet test --project tests/Hexalith.Folders.Workers.Tests/Hexalith.Folders.Workers.Tests.csproj -c Debug --no-build --filter-class Hexalith.Folders.Workers.Tests.ConfidentialKeyFilePermissionsTests` -- expected: Workers tests pass.
- `dotnet test --project tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj -c Debug --no-build --filter-class Hexalith.Folders.Contracts.Tests.OpenApi.Pd10ConformanceSetTests` and `--filter-class Hexalith.Folders.Contracts.Tests.Deployment.ConsumerDocsConformanceTests` -- expected: PD10 manifest & docs conformance gates pass.
- `git diff --check` -- expected: clean whitespace / no conflict markers.
