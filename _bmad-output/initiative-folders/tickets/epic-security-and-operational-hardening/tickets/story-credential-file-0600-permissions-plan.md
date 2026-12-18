---
title: 'Credential file 0600 permissions'
type: bugfix
ticket: '3'
created: '2026-12-16'
status: in-review
baseline_revision: 'feaa929f4553401f8eb6d64b336ce17041400651'
route: full
route_source: auto
risk: high
review: quick
review_source: pinned
lenses_ran:
  - quick
review_loop_iteration: 1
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

- `src/shared/CredentialFiles/*.cs` (new) -- Zero-dependency primitive (`OwnerOnlyCredentialFile`, `CredentialFileConstants`, `CredentialFilePermissionPolicy`, `CredentialFileFailureReason`, `UnsafeCredentialFileException`, `ICredentialFilePlatform`, `UnixCredentialFilePlatform`, `UnixStatInfo`, `WindowsCredentialFilePlatform`, `IWindowsAclStore`, `NativeWindowsAclStore`, `WindowsAclRule`, `WindowsAclSnapshot`); linked into `Cli`, `Mcp`, `Server`, `Workers`, `AppHost.Tests`.
- `src/shared/CredentialFileConfiguration/*.cs` (new) -- Handle-verified JSON configuration loader (`OwnerOnlyJsonConfigurationSource`, `OwnerOnlyJsonConfigurationProvider`) reading JSON directly via `OwnerOnlyCredentialFile.ReadBytes` on initial load and live reload (`reloadOnChange: true`), wrapping parse/I/O failures into `UnsafeCredentialFileException`; linked into `Server` and `Workers` only (not `Cli`/`Mcp`).
- `src/Hexalith.Folders.Cli/{Credentials/CredentialStore.cs,Credentials/CredentialResolver.cs,Commands/CommandPipeline.cs}` -- Replace raw `File.ReadAllText` (L56–84) with fail-closed `OwnerOnlyCredentialFile` + atomic `WriteToken`/`Restore` (keep valid-`0600` malformed-JSON fallthrough); map `UnsafeCredentialFileException` in `TryResolveToken` (L214–232) to exit `64` (`client_configuration_error`).
- `src/Hexalith.Folders.Mcp/{Credentials/McpCredentialResolver.cs,Program.cs,Tooling/ToolPipeline.cs}` -- Replace `ReadFileOrNull` (L66–78) with `OwnerOnlyCredentialFile.ReadTextOrNull`; validate existing `TokenFile` at startup (L36–43, exit `1` on unsafe, absent stays non-fatal); map `UnsafeCredentialFileException` to `McpFailure.UsageError` (L118–145).
- `src/Hexalith.Folders.Server/FoldersServerHostComposition.cs` (L43–47) & `src/Hexalith.Folders.Workers/FoldersWorkersHostComposition.cs` (L21–25) -- Load `Folders:Confidentiality:KeyConfigFilePath` via `OwnerOnlyJsonConfigurationSource` (not `ValidateExisting` + `AddJsonFile`) with `FailClosed` default and explicit `Folders:Confidentiality:KeyConfigPermissionPolicy=RepairUnsafePermissions` opt-in; include full XML docs on internal helpers.
- `tests/Hexalith.Folders.Cli.Tests/{CredentialResolverTests.cs,TestSupport/CliTestHarness.cs}` & `tests/Hexalith.Folders.AppHost.Tests/{ConfidentialDurabilityAcceptanceFixture.cs,OperationalProviderFixture.cs,WorkloadEnrollmentComponentTests.cs,WorkloadEnrollmentConfigurationTests.cs}` -- Replace umask/write-then-`chmod` writers with `OwnerOnlyCredentialFile` (leave `provider-tls/key.pem` untouched).
- `docs/sdk/authentication.md`, `scripts/pd10-v2-story-owned-paths.txt`, `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` -- Document `0600` safety rules (including handle-verified key-config reload); update PD10 manifest.

## Tasks & Acceptance

**Execution:**
- [x] `src/shared/CredentialFiles/*.cs` -- Implement atomic `0600` writer/replacer/restorer (`openat(parentDirFd, tempName, O_WRONLY|O_CREAT|O_EXCL|O_NOFOLLOW|O_CLOEXEC, 0600)`) and handle-verified (`openat(O_RDONLY|O_NOFOLLOW|O_NONBLOCK|O_CLOEXEC)` + `fstat`/`fchmod`/`geteuid`, Linux ARM64 `_STAT_VER=0` vs x64 `1`, explicit pre-repair `OwnerAccessDenied` check for missing owner read/write bits `0000`/`0200` even as UID 0) plus handle-verified Windows ACL implementation (dangling symlink detection before `GetAccessControl`, `OwnerAccessDenied` checked before `UnsafeAcl`, DACL-only repair without `SetOwner`, `try/catch` around post-repair re-verify -> `RepairFailed`) and injectable `ICredentialFilePlatform`/`IWindowsAclStore` seams -- single source of truth across all hosts and adapters.
- [x] `src/shared/CredentialFileConfiguration/{OwnerOnlyJsonConfigurationSource.cs,OwnerOnlyJsonConfigurationProvider.cs}` -- Implement handle-verified reloadable JSON configuration source/provider reading via `OwnerOnlyCredentialFile.ReadBytes` on startup (throwing `UnsafeCredentialFileException` on unsafe file, malformed JSON, or I/O fault with zero path/secret leakage) and re-validating on live reload (`reloadOnChange: true`, failing closed and keeping prior valid config on unsafe/malformed reload while applying valid atomic `0600` rotations) -- eliminates Server/Workers `AddJsonFile` TOCTOU, unchecked reload, and raw BCL exception leaks.
- [x] `src/Hexalith.Folders.Cli/{Hexalith.Folders.Cli.csproj,Credentials/CredentialStore.cs,Credentials/CredentialResolver.cs,Commands/CommandPipeline.cs}` -- Link `CredentialFiles`, harden read/startup/write/restore, map `UnsafeCredentialFileException` to exit `64` (`client_configuration_error`) -- secures `~/.hexalith/credentials.json` without changing CLI surface.
- [x] `src/Hexalith.Folders.Mcp/{Hexalith.Folders.Mcp.csproj,Credentials/McpCredentialResolver.cs,Program.cs,Tooling/ToolPipeline.cs}` -- Link `CredentialFiles`, enforce startup + per-read `0600` checks (exit `1` startup / `usage_error` per-call) -- secures MCP token files while keeping `MCP → Client → Contracts`.
- [x] `src/Hexalith.Folders.Server/{Hexalith.Folders.Server.csproj,FoldersServerHostComposition.cs}` & `src/Hexalith.Folders.Workers/{Hexalith.Folders.Workers.csproj,FoldersWorkersHostComposition.cs}` -- Link `CredentialFiles` and `CredentialFileConfiguration`, replace `AddJsonFile` for `KeyConfigFilePath` with `OwnerOnlyJsonConfigurationSource` (with full XML docs on `LoadConfidentialKeyConfigFile`) -- secures initial load and live reload of mounted confidential key files.
- [x] `tests/Hexalith.Folders.AppHost.Tests/{Hexalith.Folders.AppHost.Tests.csproj,ConfidentialDurabilityAcceptanceFixture.cs,OperationalProviderFixture.cs,WorkloadEnrollmentComponentTests.cs,WorkloadEnrollmentConfigurationTests.cs}` & `tests/Hexalith.Folders.Cli.Tests/{CredentialResolverTests.cs,TestSupport/CliTestHarness.cs}` -- Migrate credential-file writers to `OwnerOnlyCredentialFile` -- eliminates test/dev pre-chmod races.
- [x] `tests/Hexalith.Folders.Cli.Tests/CredentialFilePermissionsTests.cs`, `tests/Hexalith.Folders.Mcp.Tests/CredentialFilePermissionsTests.cs`, `tests/Hexalith.Folders.Server.Tests/ConfidentialKeyFilePermissionsTests.cs`, `tests/Hexalith.Folders.Workers.Tests/ConfidentialKeyFilePermissionsTests.cs` -- Cover every I/O Matrix row: real child-process `umask 0000`/`0022` running `OwnerOnlyCredentialFile.WriteTextAtomic`, pre-write `0600`, atomic replace/restore, unsafe modes, denied owner (`0000`/`0200` including simulated UID-0/open-handle check & wrong UID), explicit repair, symlinks/FIFOs/swap races, Windows ACL seam (including owner-denied + inheritance rejection, dangling reparse point, write/repair-verify failure), Server/Workers handle-verified initial load + live `0600` rotation reload + unsafe-reload fail-closed retention + malformed-JSON metadata-only rejection, non-vacuous `ILogger` sentinel tests on both Server and Workers (proving spy captures a metadata-only marker and zero sentinels), timeout/I/O/size faults, and `AuditLeakageCorpus` sentinels -- proves Story 13.3 acceptance criteria.
- [x] `docs/sdk/authentication.md`, `scripts/pd10-v2-story-owned-paths.txt`, `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml` -- Document `0600` behavior (including handle-verified key-config reload) and refresh PD10 conformance manifest -- keeps docs and PD10 gates green.

**Acceptance Criteria:**
- R12 (`NFR77`/`NFR84`): WHEN approved credential files are created, replaced, or restored on Unix, the system shall create them with mode `0600` before secret bytes are written and publish atomically with no non-`0600` window.
- R12 (`NFR77`/`NFR84`): WHEN an existing credential file is read or checked at startup with unsafe Unix permissions, denied owner access, symlink, non-regular file, unsafe non-Unix ACL, timeout, or I/O error, the system shall fail closed pre-read and repair only under explicit policy on an owner-owned regular file.
- R3, R4 (`NFR4`/`NFR5`/`NFR77`): WHEN any credential-file operation fails, the system shall emit only a constant metadata-only diagnostic with zero secret sentinels (`tests/fixtures/audit-leakage-corpus.json`) and zero local paths.

## Implementation Notes

- Mid-implementation, the workspace `main` branch was externally rebased onto `origin/main` (`17c17e710f02d9196e85c81ea3a9d2bd528523da` → `feaa929f4553401f8eb6d64b336ce17041400651`) with staged `references/*` submodule updates (subsequently committed as `81978b79fae9e2dc5fde51a0a98d3e7ce633e97c`); `baseline_revision` was preserved at `feaa929f4553401f8eb6d64b336ce17041400651` while preserving the approved `<frozen-after-approval>` block verbatim and leaving all `references/*` submodule pointers untouched.
- Post-patch final verification (after Loop 1 + Pass 2 patches): full `Hexalith.Folders.CI.slnx` Release build succeeded with 0 warnings / 0 errors; `Cli.Tests` 837/837 passed, `Mcp.Tests` 775/775 passed, `Server.Tests` (`ConfidentialKeyFilePermissionsTests`) 10/10 passed, `Workers.Tests` (`ConfidentialKeyFilePermissionsTests`) 10/10 passed, `Contracts.Tests` (`Pd10ConformanceSetTests` 21/21, `ConsumerDocsConformanceTests` 34/34) passed, `AppHost.Tests` (`WorkloadEnrollmentConfigurationTests`) 8/8 passed, `git diff --check` clean.
- Broad-gate observation (pre-existing upstream submodule state at `81978b79`): Debug source-mode restore of full `Hexalith.Folders.slnx` is blocked by `references/Hexalith.FrontComposer/Directory.Build.targets(95,5)` (`FrontComposer has no qualification for the selected catalog's EventStore version '7.1.0'`); all non-FrontComposer affected projects built/passed in Debug source mode and the entire `Hexalith.Folders.CI.slnx` built/passed in Release package mode. Native `NativeWindowsAclStore` live execution requires a Windows runner (covered here via compilation + `IWindowsAclStore` seam tests). Story 13.3 does not claim OQ12/`NFR77`/`NFR84` release-gate closure (owned by Story 13.7).

## Plan Change Log

### Loop 1 (2026-12-16) — Quick Review `bad_plan` Amendment
- **Triggering findings:** (1) Server/Workers `ValidateExisting` + `AddJsonFile` left a path-based TOCTOU gap, unchecked live reloads, and raw BCL exception path/content leaks; (2) `UnixCredentialFilePlatform.VerifyOpenHandle` allowed UID 0 (`root`) to repair/read `0000`/`0200` owner-denied files; (3) `WriteAllBytesAtomic` created sibling temp files by full path instead of `openat(parentDirFd, ...)`; (4) Linux ARM64 legacy `__fxstat` used `_STAT_VER=1` instead of `0`; (5) Windows ACL path-then-open TOCTOU, dangling symlink misclassification, `EvaluateSnapshot` checking `UnsafeAcl` before `OwnerAccessDenied`, `SetOwner` on DACL-only repair, and unguarded post-repair `TryGetSnapshot`; (6) vacuous `ILogger` sentinel check in Workers tests and missing `ILogger` check in Server tests; (7) missing XML doc comments on internal `LoadConfidentialKeyConfigFile`.
- **Amended:** Replaced "validate `KeyConfigFilePath` before `AddJsonFile`" in Code Map, Execution, and Design Notes with a handle-verified `OwnerOnlyJsonConfigurationSource`/`OwnerOnlyJsonConfigurationProvider` under `src/shared/CredentialFileConfiguration/` (linked into Server and Workers only); added explicit Design Notes constraints for `openat` temp creation, UID-0 `0000`/`0200` `OwnerAccessDenied` check, ARM64 `_STAT_VER=0`, Windows handle-verified ACL + evaluation order + dangling reparse handling, non-vacuous `ILogger` sentinel assertions in Server and Workers tests, and XML docs on all internal members.
- **Known-bad state avoided:** Re-opening validated credential files by string path (`AddJsonFile` or `FileStream(fullPath)`), leaving live key-config reloads unguarded, leaking raw BCL paths/JSON parse errors, repairing owner-denied files under root or Windows inherited ACLs, or creating orphaned temp files outside `parentDirFd`.
- **KEEP instructions:** Preserve the `src/shared/CredentialFiles/*.cs` single-type-per-file layout, constant `RejectionMessage`, 64 KiB cap, `CryptographicOperations.ZeroMemory` buffer zeroization, `openat(O_DIRECTORY|O_NOFOLLOW|O_CLOEXEC)` root-to-parent traversal (with macOS `/var`/`/tmp`/`/etc` root alias handling), CLI `CredentialStore` (`WriteToken`/`Restore`/valid-`0600` malformed-JSON fallthrough) and exit `64` mapping, MCP startup exit `1` (absent non-fatal) + per-call `usage_error` mapping + `MCP → Client → Contracts`, `AppHost.Tests` & `Cli.Tests` fixture migrations (leaving `OperationalProviderFixture` `provider-tls/key.pem` untouched), real child-process `umask 0000`/`0022` test executing `OwnerOnlyCredentialFile.WriteTextAtomic`, real child-process MCP startup tests, `docs/sdk/authentication.md` updates, and `scripts/pd10-v2-story-owned-paths.txt` + PD10 manifest regeneration.

## Review Triage Log

### Pass 1 (2026-12-16, lens: `quick`) — Counts: high=3, medium=3, low=1, false=0, maybe-false=0
| # | Location | Verdict | Route | Evidence |
|---|----------|---------|-------|----------|
| 1 | `FoldersServerHostComposition.cs:220-248`, `FoldersWorkersHostComposition.cs:68-96` | high | bad_plan | Verified in diff: `ValidateExisting` closes `SafeFileHandle`, then `AddJsonFile` re-opens by path (TOCTOU), skips checks on live reload, and throws raw BCL exceptions leaking path/content; plan itself specified `AddJsonFile`. |
| 2 | `UnixCredentialFilePlatform.cs:254-303` | high | bad_plan | Verified in diff: `VerifyOpenHandle` relies on `openat` `EACCES` for `0000`/`0200`; under UID 0 `openat` succeeds and `RepairUnsafePermissions` chmods and reads owner-denied files. |
| 3 | `UnixCredentialFilePlatform.cs:123-204` | medium | bad_plan | Verified in diff: `WriteAllBytesAtomic` creates temp via `new FileStream(tempFullPath, options)` instead of `openat(parentDirFd, ...)`, risking orphan temp file outside `parentDirFd` on ancestor symlink swap. |
| 4 | `UnixCredentialFilePlatform.cs:673-705` | medium | bad_plan | Verified in diff: `FxstatLegacy(1, ...)` / `FxstatAtLegacy(1, ...)` hardcodes x64 `_STAT_VER=1`, whereas Linux ARM64 glibc < 2.33 requires `_STAT_VER=0`. |
| 5 | `WindowsCredentialFilePlatform.cs:26-79,157-227,254-303`, `NativeWindowsAclStore.cs:60-138` | high | bad_plan | Verified in diff: path-then-open TOCTOU, dangling dir/file reparse point misclassified/followed before check, `EvaluateSnapshot` returns `UnsafeAcl` before checking owner Deny/missing Allow (allowing repair of owner-denied files), `SetOwner` during DACL-only repair, and unguarded post-repair `TryGetSnapshot`. |
| 6 | `tests/Hexalith.Folders.Workers.Tests/ConfidentialKeyFilePermissionsTests.cs:238-264`, `tests/Hexalith.Folders.Server.Tests/ConfidentialKeyFilePermissionsTests.cs` | medium | bad_plan | Verified in diff: Workers test registers `ILoggerProvider` on `WebApplicationBuilder` that throws before `builder.Build()`, so `logger.ReceivedCalls()` is vacuously empty; Server test omits `ILogger` spy. |
| 7 | `FoldersServerHostComposition.cs:220-224`, `FoldersWorkersHostComposition.cs:68-72` | low | bad_plan | Verified in diff: internal `LoadConfidentialKeyConfigFile` methods lack XML doc comments required by `hexalith-llm-instructions.md:177`. |

### Pass 2 (2026-12-16, lens: `quick`, Loop 1) — Counts: high=4, medium=4, low=0, false=0, maybe-false=0
| # | Location | Verdict | Route | Evidence |
|---|----------|---------|-------|----------|
| 1 | `NativeWindowsAclStore.cs:68-82,350-361`, `WindowsCredentialFilePlatform.cs:397,438-442` | high | patch | Verified in diff: `OpenReadNoFollow` opens with `FileAccess.Read` (no `WRITE_DAC`), causing `SetAccessControl(openStream, ...)` during Windows `RepairUnsafePermissions` to fail with `UnauthorizedAccessException`. |
| 2 | `NativeWindowsAclStore.cs:408-426,258-299`, `WindowsCredentialFilePlatform.cs:128-138` | high | patch | Verified in diff: `CreateOwnerOnlyTempFileWindows` omits `FileSystemRights.ReadAttributes`, causing `File.GetAttributes(openStream.SafeFileHandle)` to fail on Windows. |
| 3 | `NativeWindowsAclStore.cs:68-82,189-202,258-274,440` | high | patch | Verified in diff: `GetSnapshotWindows`/`GetHandleSnapshotWindows` check only leaf `IsPathReparsePoint` instead of ancestor walk `HasReparsePointInPath`, and `OpenReadNoFollow` lacks `FILE_FLAG_OPEN_REPARSE_POINT`. |
| 4 | `OwnerOnlyJsonConfigurationProvider.cs:60-72,111-149` | high | patch | Verified in diff: `StartWatcherLocked` constructs and enables `FileSystemWatcher` outside `try/catch`, allowing raw BCL path/OS exceptions to escape `Load()` and orphan `_debounceTimer`/`watcher`. |
| 5 | `FoldersServerHostComposition.cs:50-62,159-163`, `FoldersWorkersHostComposition.cs:30-42,76-80` | medium | patch | Verified in diff: `reloadLoggerBox.Value` is written on startup thread and read on timer threadpool thread without `Volatile.Read`/`Volatile.Write`. |
| 6 | `FoldersServerHostComposition.cs:306-325`, `FoldersWorkersHostComposition.cs:157-176` | medium | patch | Verified in diff: `ParseKeyConfigPermissionPolicy` uses `Enum.TryParse`, accepting numeric strings like `"1"` or `"+1"` as `RepairUnsafePermissions`. |
| 7 | `tests/Hexalith.Folders.Cli.Tests/CredentialFilePermissionsTests.cs:526-546` | medium | patch | Verified in diff: oversize read test uses `File.WriteAllText` without Windows owner-only ACL, causing `UnsafeAcl` before `FileTooLarge` on Windows. |
| 8 | `tests/Hexalith.Folders.Cli.Tests/CredentialFilePermissionsTests.cs:370-430` | medium | patch | Verified in diff: I/O Matrix row 6 "swap race" coverage was dropped in Loop 1. |

### Pass 3 (2026-12-18, Quick follow-up on the approved patches)

| Location | Verdict | Route | Evidence |
|---|---|---|---|
| Key rotation validation | High | Patch F15 | A fresh ring alone accepted a second alias for the same material. Both hosts now simulate the transition from the previous settings and test that the previous alias survives rejection. |
| Configuration comparison | High | Patch F15 | Case-insensitive lookup hid tenant spelling changes. The equality check now compares exact key/value pairs. Both suites rotate a tenant identifier’s case. |
| Watcher setup | High | Patch F4/F14 | Relative path resolution and watch setup could block before the verified read. They use the bounded worker, and the recovery timer still reads if rearming fails. |
| Subscriber diagnostics | Medium | Patch F3 | An observer could fail after publication. A separate bounded warning reports this and the test checks the published value before the next rotation. |
| Host startup | High | Patch F11 | Unhandled startup exceptions could include stack paths. Both process entry points now print the fixed diagnostic and exit 1. |
| Workload enrollment fixtures | Medium | Patch F5 | The staging restriction rejected a shared temporary root. Each fixture now owns its staging directory. |
| Publication and cleanup | Medium | Patch F5/F7 | Directory sync and native deletion failures now propagate a bounded I/O failure. |
| Builds gitlink | False for this patch | Excluded | The workspace submodule checkout moved independently. No gitlink was staged or changed by this patch. Verification used the original pinned checkout. |
| Credential helper types | Low | Patch | The POSIX helpers, CLI platform doubles and credential test loggers now have individual source files. |

## Design Notes

- **Zero-TOCTOU Unix open & UID-0 owner-denied check:** `openat` root-to-parent traversal (`O_DIRECTORY | O_NOFOLLOW | O_CLOEXEC`, handling macOS `/var`/`/tmp`/`/etc` root aliases) → `openat(parentDirFd, fileName, O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC)` → `SafeFileHandle` → `fstat(fd)` + `File.GetUnixFileMode(handle)` checking `S_ISREG`, `st_uid == geteuid()`, owner read/write bits present (`(permBits & 0x0180) == 0x0180` — specifically missing `UserRead` `0000`/`0200` ALWAYS fails closed with `OwnerAccessDenied` BEFORE any repair branch, even as UID 0), and exact `0600`. On Linux `< 2.33` `__fxstat`/`__fxstatat` fallback, use `_STAT_VER = 0` on `Architecture.Arm64` and `1` on `Architecture.X64`.
- **Pre-write `0600` via `openat`:** Create the random sibling temp file using `openat(parentDirFd, tempFileName, O_WRONLY | O_CREAT | O_EXCL | O_NOFOLLOW | O_CLOEXEC, 0600)` wrapped in `SafeFileHandle` → `FileStream(tempHandle, FileAccess.Write)` (never full string path) inside a non-symlink `0700` parent; verify handle `fstat` + `File.GetUnixFileMode` == `0600` before writing any byte (`fchmod` empty fd only if umask stripped user bits, or abort+unlink via `unlinkat(parentDirFd, ...)`), flush to disk, re-verify target via `fstatat(AT_SYMLINK_NOFOLLOW)`, `renameat(parentDirFd, ...)`, `fsync(parentDirFd)`, zeroize buffers.
- **Handle-verified Windows ACLs:** Inspect reparse-point attributes (including dangling file/dir symlinks via `File.GetAttributes` / `FindFirstFile` / `LinkTarget`) BEFORE calling `GetAccessControl`; on live Windows open the handle (`FileStream`) and read/verify the ACL from the open handle (`FileSystemAclExtensions.GetAccessControl(FileStream)`) via `IWindowsAclStore`; in `EvaluateSnapshot` check `IsReparsePoint`, `IsRegularFile`, `OwnerSid == CurrentUserSid`, and owner Deny / missing owner Allow read/write (`OwnerAccessDenied`) BEFORE returning `UnsafeAcl`; omit `SetOwner` during DACL-only repair; wrap post-repair re-verification in `try/catch` throwing `RepairFailed`.
- **Handle-verified reloadable JSON config (`src/shared/CredentialFileConfiguration/`):** `OwnerOnlyJsonConfigurationSource` + `OwnerOnlyJsonConfigurationProvider` (linked into `Server` and `Workers` only) load JSON bytes exclusively from `OwnerOnlyCredentialFile.ReadBytes` into a zeroized buffer / `MemoryStream` fed to `JsonConfigurationProvider.Load(Stream)`, wrapping parse/I/O exceptions into `UnsafeCredentialFileException`. When `reloadOnChange: true`, watch the file for changes and reload via `OwnerOnlyCredentialFile.ReadBytes` — applying valid `0600` updates (supporting key rotation) and failing closed (retaining prior valid configuration, logging at most metadata-only diagnostic without path/secret) if a reloaded file is unsafe or malformed.
- **Constant diagnostic:** `CredentialFileConstants.RejectionMessage = "Credential file must be an owner-only regular file (Unix mode 0600)."` — matches `BearerTransportPolicy.RejectionMessage`.
- **Single-definition consolidation:** Placing `src/shared/CredentialFiles/*.cs` (and `src/shared/CredentialFileConfiguration/*.cs` for Server/Workers) next to `src/shared/AdapterCore/*.cs` avoids duplicating POSIX/ACL/config logic while preserving `DependencyDirectionTests` and avoiding `IntegrationTests` type collisions.

## Verification

**Commands:**
- `dotnet restore Hexalith.Folders.slnx -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0 && dotnet build Hexalith.Folders.slnx -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.8.0` -- expected: 0 warnings, 0 errors.
- `dotnet test --project tests/Hexalith.Folders.Cli.Tests/Hexalith.Folders.Cli.Tests.csproj -c Debug --no-build` -- expected: all CLI tests pass.
- `dotnet test --project tests/Hexalith.Folders.Mcp.Tests/Hexalith.Folders.Mcp.Tests.csproj -c Debug --no-build` -- expected: all MCP tests pass (including `DependencyDirectionTests` and startup child-process tests).
- `dotnet test --project tests/Hexalith.Folders.Server.Tests/Hexalith.Folders.Server.Tests.csproj -c Debug --no-build --filter-class Hexalith.Folders.Server.Tests.ConfidentialKeyFilePermissionsTests` -- expected: Server tests pass.
- `dotnet test --project tests/Hexalith.Folders.Workers.Tests/Hexalith.Folders.Workers.Tests.csproj -c Debug --no-build --filter-class Hexalith.Folders.Workers.Tests.ConfidentialKeyFilePermissionsTests` -- expected: Workers tests pass.
- `dotnet test --project tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj -c Debug --no-build --filter-class Hexalith.Folders.Contracts.Tests.OpenApi.Pd10ConformanceSetTests` and `--filter-class Hexalith.Folders.Contracts.Tests.Deployment.ConsumerDocsConformanceTests` -- expected: PD10 manifest & docs conformance gates pass.
- `git diff --check` -- expected: clean whitespace / no conflict markers.

## Code Review

### 2026-12-18 implementation and evidence

Status remains **in review**. Checkmarks on the 23 approved patches record implementation. Native qualification and the outstanding gates below remain open. The 2026-12-17 decisions, two deferrals, and two rejections still apply.

| Approved findings | Implementation and regression evidence |
|---|---|
| F4, F21 | Reads, validation and writes share a monotonic caller deadline and bounded worker count. A non-cooperative read returns late and is zeroed. A stalled staged write times out, preserves the destination and cleans up after release. A timeout during native publication or sync has an unknown outcome. |
| F5, F19, F20, F25 | Owner-controlled directory, descriptor and entry identity, empty pre-write mode under both umasks, swapped entry, and text and binary restore policy. Run `python3 tests/tools/verify_credential_principals.py tests/Hexalith.Folders.Cli.Tests/bin/Release/net11.0/Hexalith.Folders.Cli.Tests.dll` under `run-with-temp`. Two independent unprivileged container identities opened the same control file for read and write. The file group member and unrelated user were both denied both operations on the same credential inode. |
| F6, F7, F8, F17, F22 | Windows traverses one component per verified parent handle, requests effective write access before DACL repair, classifies absence from native open status, and renames the open temporary file relative to the parent. Linux seam checks and both native Windows tests passed. |
| F12 | Darwin rejects extended ACLs by descriptor, including on the staging directory. Native ACL evidence requires macOS. |
| F1, F2, F3, F13, F14, F15, F16, F18 | Both hosts validate keys before publishing rotations. Tests cover provider-relative paths, startup races, polling, file deletion, directory replacement, subscriber failure, watched permission and JSON rejection, invalid key transitions and recovery. Server qualification now uses the production primitive and loader. |
| F9, F11, F23 | CLI and MCP cover UTF-8/16/32 BOMs and precedence. Credential assertions use metadata and boolean results. MCP exercises late disappearance and non-regular file replacement through the SDK with zero transport calls. |

#### Native Windows verification

The Windows .NET 11.0.0 runtime ran the Release assembly on NTFS with `dotnet.exe Hexalith.Folders.Cli.Tests.dll -noLogo -noColor -method "Hexalith.Folders.Cli.Tests.CredentialFilePermissionsTests.NativeWindows*"`. The first run exposed a fixture that combined a sharing violation with an existing group denial. The test now checks the exclusive lock before installing the group denial. Both tests passed with no skips, including live junction and dangling junction rejection, protected DACL persistence after repair, replacement, denial preservation and sharing errors.

#### Verification on Linux

The test workspace used the dependencies pinned by `099195d4` when work resumed. A separate commit `65b7fcba` changed 13 submodule pins in the shared checkout during verification. Release restore and build also passed with zero warnings and errors in a separate copy at those pins. The new-pin build preceded the Windows test ordering fix. The final focused Release rerun used the original pins.

- The Release package build of `Hexalith.Folders.CI.slnx` passed with zero warnings and errors. The CLI passed 852 tests and explicitly skipped two Windows and one macOS test. MCP passed 789. Workers passed 292 including 11 key-file tests. Server passed 14 key-file and 8 confidential safety tests. AppHost passed 8 enrollment configuration tests.
- Both Release host processes rejected a synthetic malformed owner-only file with exit 1, empty stdout and only the fixed diagnostic on stderr.
- Focused Debug project builds succeeded. The Debug tests listed under Verification passed with 852 CLI, 789 MCP, 14 Server, 11 Workers, 26 PD10 and 34 documentation cases. Linux skipped the three native cases. The Debug and Release independent principal probes passed.
- `python3 tests/tools/run_complete_project_tests.py --project-name Hexalith.Folders.Contracts.Tests` passed 734 tests. The same hook for `Hexalith.Folders.Client.Tests` passed 467.
- The `Hexalith.Folders.Server.Tests` hook passed. The first run reported 2,138 total with 11 explicitly reserved. All 11 ran successfully against the disposable Keycloak component. Its cleanup reported zero remaining containers and temporary paths.
- `python3 tests/tools/run_complete_project_tests.py --project-name Hexalith.Folders.AppHost.Tests` initially exited 1 during component setup at `component_fixture.py:86` with protected command details withheld. One unchanged rerun exited 0. Both model runs reported 198 total with 18 explicit cases reserved. The hook ran its five live enrollment cases successfully on retry and reported zero remaining containers and temporary paths. The other 13 opt-in cases fall outside this hook.
- PD10 regeneration matched byte for byte for 1,920 entries, candidate SHA-256 `6fff028ffca983e38a17c73c3211fee1bb0bf7c910bdd675aab74931fedbb0fa`. All 26 PD10 and 34 consumer documentation tests passed again after the Windows fixture change. Changed-file `dotnet format whitespace` and `dotnet format analyzers` checks passed with `--verify-no-changes` on the Release CI solution for 38 C# inputs. `git diff --check` passed.
- `aspire start --non-interactive --apphost src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj` exited 2. `aspire describe` reported no running AppHost. The Debug solution restore under Verification and focused Debug AppHost build exited 1 at `Hexalith.FrontComposer/Directory.Build.targets(95,5)` because the catalog selects unqualified EventStore 7.1.0 despite the 5.8.0 override. Repeating the solution restore with the new pins stopped at the same target with EventStore 7.2.0. The dependent full Debug build remains unverified.
- `python3 references/Hexalith.Builds/check.py` exited 1 at its clean committed input prerequisite. No staging, commit, push or dependency change is included.

Remaining evidence includes native macOS extended ACL enforcement, the full Debug build, AppHost startup and the clean committed-tree check. Story 13.3 stays in review. Deployment producer and mount qualification remain with Story 13.7.

### 2026-12-17

Full review of `6f369213` by Blind Hunter, Edge Case Hunter, Verification Gap Reviewer, and Intent Alignment Auditor. All four lenses completed. After the owner decision, 23 patches remain open, 2 findings are deferred, and 2 findings are rejected.

#### Owner decision on 2026-12-17

Jerome approved the remediation scope in this review and directed that the fixes remain open as action items. Story 13.3 remains in review pending implementation and verification.

- [x] [Review][Patch] Credential I/O deadline is cooperative (F4, high, blind-hunter+edge-case-hunter) [src/shared/CredentialFiles/OwnerOnlyCredentialFile.cs:179]. CancelAfter does not interrupt synchronous open, stat, read or flush. The wrapper accepts a returned result without a post-call deadline check.
  Guarantee bounded I/O on qualified storage and attach strict timeout evidence.
- [x] [Review][Patch] Unix publish can lose the verified temporary-file identity (F5, high, blind-hunter+edge-case-hunter) [src/shared/CredentialFiles/UnixCredentialFilePlatform.cs:119]. The verified descriptor is closed before renameat identifies the entry by name. Traversal checks symlinks, with no restriction on existing directory writers.
  Require a trusted staging directory and preserve atomic owner-only publication.
- [x] [Review][Patch] Windows read does not bind ancestor identity to the verified handle (F6, high, blind-hunter+edge-case-hunter) [src/shared/CredentialFiles/NativeWindowsAclStore.cs:435]. OpenReparsePoint affects the leaf. The native store uses name-based ancestor checks outside CreateFile.
  Keep Windows support and qualify verified native directory traversal.
- [x] [Review][Patch] Windows publish is pathname-based after verification (F7, high, blind-hunter+edge-case-hunter) [src/shared/CredentialFiles/WindowsCredentialFilePlatform.cs:128]. Windows WriteAllBytesAtomic calls the path-based ReplaceAtomically after verification and stream disposal.
  Bind Windows publication to verified handles and qualify live replacement.
- [x] [Review][Patch] macOS mode checks omit extended ACLs (F12, high, edge-case-hunter) [src/shared/CredentialFiles/UnixCredentialFilePlatform.cs:237]. The Unix checks use UID, file type and Unix mode. macOS evaluates independently inherited ACL entries before BSD permissions.
  Keep macOS support and qualify native effective permissions, including ACLs. [Apple file-system ACL evaluation](https://developer.apple.com/library/archive/documentation/FileManagement/Conceptual/FileSystemProgrammingGuide/FileSystemDetails/FileSystemDetails.html)
- [x] [Review][Patch] Semantically invalid key JSON replaces working settings (F15, medium, blind-hunter) [src/shared/CredentialFileConfiguration/OwnerOnlyJsonConfigurationProvider.cs:248]. TryReloadLocked assigns the parsed dictionary before any confidential-key validation. Server writes can degrade until the config is corrected. Prior provider similarly parsed JSON.
  Validate key settings before publishing and retain the prior usable configuration on rejection.
- [x] [Review][Patch] Unsafe restore targets are untested (F20, medium, verification-gap+intent-alignment) [src/Hexalith.Folders.Cli/Credentials/CredentialStore.cs:153]. Both restore overloads call the writer without a policy. Unix destination validation checks type and owner only.
  Fail closed on an unsafe existing restore target unless explicit policy authorizes repair.

#### Other patches

- [x] [Review][Patch] Relative key file can resolve against the wrong root (F1, high, blind-hunter+edge-case-hunter) [src/shared/CredentialFileConfiguration/OwnerOnlyJsonConfigurationSource.cs:71]. Source Build ignores the file provider and the watcher uses Path.GetFullPath. A different host content root selects a different path.
  Resolve relative paths against the host file-provider root and use the resolved path for reads and watching. [.NET file-configuration source](https://source.dot.net/Microsoft.Extensions.Configuration.FileExtensions/FileConfigurationSource.cs.html)
- [x] [Review][Patch] Initial key rotation can be missed (F2, high, blind-hunter+edge-case-hunter) [src/shared/CredentialFileConfiguration/OwnerOnlyJsonConfigurationProvider.cs:60]. Load reads and assigns Data ahead of StartWatcherLocked, so a change in between may leave stale keys indefinitely.
  Close the startup-to-watch gap and test rotation while starting.
- [x] [Review][Patch] A reload subscriber can crash the host (F3, high, blind-hunter+edge-case-hunter) [src/shared/CredentialFileConfiguration/OwnerOnlyJsonConfigurationProvider.cs:238]. The background callback calls `OnReload` without an exception boundary. A subscriber exception can escape into runtime diagnostics.
  Guard background notification and retain metadata-only diagnostics.
- [x] [Review][Patch] Windows repair may override an effective owner denial (F8, high, blind-hunter+edge-case-hunter) [src/shared/CredentialFiles/WindowsCredentialFilePlatform.cs:226]. `EvaluateSnapshot` compares the ACE identity only to the owner SID. Repair can remove a group-based owner access denial.
  Check effective owner access before repair and verify on Windows with F22. [Microsoft Windows access checks](https://learn.microsoft.com/en-us/windows/win32/SecAuthZ/how-dacls-control-access-to-an-object)
- [x] [Review][Patch] BOM-marked credentials change interpretation (F9, high, blind-hunter+edge-case-hunter) [src/shared/CredentialFiles/OwnerOnlyCredentialFile.cs:299]. The previous CLI and MCP readers detected UTF-16 and UTF-32 byte-order marks. The current decoder recognizes UTF-8 only. Existing token resolution can silently select a different source.
  Reinstate BOM-aware decoding for existing credential formats and test runtime readers.
- [x] [Review][Patch] Credential test failures can emit raw captured values (F11, high, blind-hunter+edge-case-hunter+intent-alignment) [tests/Hexalith.Folders.Cli.Tests/CredentialFilePermissionsTests.cs:114] [tests/Hexalith.Folders.Workers.Tests/ConfidentialKeyFilePermissionsTests.cs:255]. The child failure assertion interpolates captured streams and other assertions print entire compared inputs.
  Replace raw-value assertion diagnostics with fixed messages and metadata.
- [x] [Review][Patch] Mounted-file polling support was removed (F13, high, edge-case-hunter) [src/Hexalith.Folders.Workers/FoldersWorkersHostComposition.cs:32]. Replacing `PhysicalFileProvider` removed support for `DOTNET_USE_POLLING_FILE_WATCHER`. A mounted key rotation can be missed.
  Restore provider change notifications and configured polling without replacing handle-verified content reads. [.NET PhysicalFileProvider polling](https://source.dot.net/Microsoft.Extensions.FileProviders.Physical/PhysicalFileProvider.cs.html)
- [x] [Review][Patch] File deletion and directory replacement can stop reload handling (F14, medium, blind-hunter+edge-case-hunter) [src/shared/CredentialFileConfiguration/OwnerOnlyJsonConfigurationProvider.cs:138]. The event subscriptions omit Deleted and no code reestablishes a watcher after its directory disappears.
  Rearm notifications after deletion or watcher errors and prove rejection on invalid rotation.
- [x] [Review][Patch] Unsafe watched rotations lack live rejection verification (F16, medium, blind-hunter+verification-gap+intent-alignment) [tests/Hexalith.Folders.Server.Tests/ConfidentialKeyFilePermissionsTests.cs:219]. Both suites wait for a valid watcher rotation and explicitly trigger rejected changes.
  Assert rejection and retention after watcher-triggered reloads.
- [x] [Review][Patch] Windows errors can be misclassified as absence (F17, medium, edge-case-hunter) [src/shared/CredentialFiles/NativeWindowsAclStore.cs:218] [src/shared/CredentialFiles/WindowsCredentialFilePlatform.cs:366]. Preflight returns optional absence before the native open when an existence probe suppresses an I/O failure.
  Treat only a genuinely missing path as optional. Preserve bounded diagnostics for access or I/O errors.
- [x] [Review][Patch] Existing key qualification bypasses the secured loader (F18, medium, edge-case-hunter) [tests/Hexalith.Folders.Server.Tests/ConfidentialSafetyQualificationTests.cs:958]. ConfidentialSafetyQualificationTests retains direct JSON writing and manual AddJsonFile registration, outside production loader verification.
  Route qualification fixture credential writes and loading through the production primitive and loader.
- [x] [Review][Patch] There is no first-byte timing assertion (F19, medium, verification-gap+intent-alignment) [tests/Hexalith.Folders.Cli.Tests/CredentialFilePermissionsTests.cs:126]. A mutation moving the write before the check would still clean up and satisfy the current assertions.
  Observe actual mode and an empty staging file immediately before the first write.
- [x] [Review][Patch] Timeout test uses cooperative substitution (F21, medium, verification-gap+intent-alignment) [tests/Hexalith.Folders.Cli.Tests/CredentialFilePermissionsTests.cs:553]. The simulated I/O waits on the cancellation token. Native synchronous calls can keep blocking after cancellation.
  Add a controlled stall test for the approved deadline contract in F4.
- [x] [Review][Patch] Windows native repair lacks platform evidence (F22, medium, verification-gap+intent-alignment) [tests/Hexalith.Folders.Cli.Tests/CredentialFilePermissionsTests.cs:449]. The seam cannot verify requested native rights or persistent handle ACLs.
  Add live Windows repair/ACL persistence evidence with F6 through F8.
- [x] [Review][Patch] MCP late credential denial lacks pipeline evidence (F23, medium, verification-gap) [src/Hexalith.Folders.Mcp/Tooling/ToolPipeline.cs:143]. The credential can become unavailable between preflight and the SDK send. Existing tests omit denial at the second resolution.
  Prove late credential denial preserves usage_error and leaves transport untouched.
- [x] [Review][Patch] Unix group and world principal evidence is indirect (F25, medium, intent-alignment) [tests/Hexalith.Folders.Cli.Tests/CredentialFilePermissionsTests.cs:126]. Tests do not attempt access as independent identities under the same runtime filesystem.
  Include independent Unix principal evidence for the owner-only guarantee.

#### Deferred

- [x] [Review][Defer] Evidence covers owned consumers and selected test writers (F24, medium, intent-alignment) [_bmad-output/initiative-folders/tickets/epic-security-and-operational-hardening/tickets/story-credential-file-0600-permissions-plan.md:34]. Jerome approved keeping deployment producer and mount qualification with Story 13.7 release work.
- [x] [Review][Defer] Concurrent credential updates can drop a tenant entry (F10, high, blind-hunter+edge-case-hunter) [src/Hexalith.Folders.Cli/Credentials/CredentialStore.cs:119]. Two writers can read the same map and the last write can discard the earlier update. Track this pre-existing race separately. Current callers are test fixtures.

#### Rejected

- R22, Oversize timeout escapes the credential error mapping [src/shared/CredentialFiles/OwnerOnlyCredentialFile.cs:179]. Low visibility on the current consumers and expanded timeout API work can follow the deadline fix.
- R23, Maximum credential read size can overflow a buffer calculation [src/shared/CredentialFiles/UnixCredentialFilePlatform.cs:316]. Low visibility on the current consumers. Reassess the bound alongside deadline work.
