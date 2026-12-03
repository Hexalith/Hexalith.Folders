#!/usr/bin/env bash
# Run from the wrapper-owned source workspace after building the fixture graph and head artifacts.
# Arguments: scratch root containing folders/platform/fixture-heads, output directory.
set -euo pipefail
candidate_root=$(realpath "${1:?scratch workspace required}")
evidence=$(realpath "${2:?evidence directory required}")
source "$candidate_root/source-env.sh"
export HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION=true
export UseHexalithProjectReferences=true UseNuGetDeps=false HexalithEventStoreVersion=5.8.0
export FOLDERS_K12_MCPCLI_PROBE_PATH="$evidence/probe-live-heads.py"
export PYTHONPATH="$candidate_root/fixture-heads/tools/conformance-vectors/v1"
export PYTHONDONTWRITEBYTECODE=1
export FOLDERS_K12_MCPCLI_HOST="$candidate_root/fixture-heads/tests/Hexalith.McpCli.ConformanceHost/bin/Debug/net11.0/Hexalith.McpCli.ConformanceHost.dll"
export DOTNET_USER_SECRETS_FALLBACK_DIR="$TMPDIR/dotnet-user-secrets"
export APPDATA="$TMPDIR/dotnet-app-data"
mkdir -p "$DOTNET_USER_SECRETS_FALLBACK_DIR" "$APPDATA"
cd "$candidate_root/folders"
raw="$TMPDIR/live-qualification-raw.log"
launcher="$candidate_root/platform/infrastructure/keycloak-workload-binding/run_owned.py"
dll=tests/Hexalith.Folders.AppHost.Tests/bin/Debug/net11.0/Hexalith.Folders.AppHost.Tests.dll
args=(-method Hexalith.Folders.AppHost.Tests.FoldersK12DurabilityAcceptanceTests.ConfidentialMutationSurfacesShouldPreserveAuthorizedHumanIntake -explicit on -showLiveOutput -noColor)
printf '%s\n' "HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION=true python3 -B platform/infrastructure/keycloak-workload-binding/run_owned.py --owner disposable-folders-acceptance --lifetime-seconds 1200 -- dotnet $dll ${args[*]}" > "$evidence/live-command.txt"
rc=0
python3 -B "$launcher" --owner disposable-folders-acceptance --lifetime-seconds 1200 -- dotnet "$dll" "${args[@]}" > "$raw" 2>&1 || rc=$?
python3 - "$raw" "$evidence/live-qualification-redacted.log" <<'PY'
import re
import sys
from pathlib import Path
lines = Path(sys.argv[1]).read_text(errors="replace").splitlines()
safe = []
for line in lines:
    line = re.sub(r"\x1b\[[0-9;]*m", "", line).strip()
    if not any(marker in line for marker in (
        "PASS issuer-signed catalog scopes:", "bothHeads", "PASS denied direct", "PASS UI archive",
        "Run-owned workload enrollment refused", "observedRemainingContainers", "BOOTSTRAP_VERIFIED",
        "RUNTIME_BINDING ", "TEST EXECUTION SUMMARY", "Errors:", "[FAIL]",
        "System.InvalidOperationException:", "System.OperationCanceledException:", "System.TimeoutException:",
        "Shouldly.ShouldAssertException", "did not", "Could not",
    )):
        continue
    line = re.sub(r"\beyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\b", "[jwt]", line)
    if re.search(r"(?i)(authorization|password|client_secret|api[_-]?key)\s*[:=]", line):
        continue
    safe.append(line)
Path(sys.argv[2]).write_text("\n".join(safe) + "\n")
PY
printf 'exit=%s\n' "$rc" >> "$evidence/live-qualification-redacted.log"
exit "$rc"
