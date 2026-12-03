#!/usr/bin/env bash
# Run with: run-with-temp bash docs/evidence/mcpcli-folders-handoff/probe-exclusions.sh ../mcpcli OUTPUT_DIRECTORY
set -euo pipefail

folders=$(pwd -P)
mcpcli=$(realpath "${1:?point to a McpCli checkout with its direct Builds dependency available}")
output=$(realpath -m "${2:?use an output directory outside TMPDIR}")
: "${TMPDIR:?invoke this script through run-with-temp}"
source_sha=2ac2ed19d71df24696f7e2a5522e33db70fff852
builds_sha=46ccf74424acb17366f556aec3222ad2b6c8d99f
proof="$folders/docs/evidence/mcpcli-folders-handoff/probe-exclusions.py"
mkdir -p "$output" "$TMPDIR/feed" "$TMPDIR/folders/references"
export NUGET_PACKAGES="$TMPDIR/packages"
cp "$folders"/{Directory.Build.props,Directory.Build.targets,Directory.Packages.props,README.md,global.json,nuget.config} "$TMPDIR/folders/"
tar --exclude=bin --exclude=obj -cf - src/Hexalith.Folders.Contracts | tar -xf - -C "$TMPDIR/folders"
ln -s "$folders/references/Hexalith.Builds" "$TMPDIR/folders/references/"
(
    cd "$TMPDIR/folders"
    dotnet pack src/Hexalith.Folders.Contracts -c Release -warnaserror -m:1 \
        -p:PackageVersion=2.5.1-ad23.1 -o "$TMPDIR/feed"
) > "$output/candidate-pack.log" 2>&1
artifact="$TMPDIR/feed/Hexalith.Folders.Contracts.2.5.1-ad23.1.nupkg"
sha256sum "$artifact" | cut -d' ' -f1 > "$output/probe-candidate.sha256"

make_fixture() {
    local target=$1 version=$2
    mkdir -p "$target/references/Hexalith.Builds"
    git -C "$mcpcli" archive "$source_sha" src scripts tools Directory.Build.props \
        Directory.Packages.props .editorconfig README.md global.json \
        tests/Hexalith.McpCli.ConformanceHost tests/Hexalith.McpCli.Core.Tests | tar -xf - -C "$target"
    git -C "$mcpcli/references/Hexalith.Builds" archive "$builds_sha" Props | tar -xf - -C "$target/references/Hexalith.Builds"
    python3 - "$target" "$version" <<'PYCODE'
from pathlib import Path
import sys

target = Path(sys.argv[1])
project = target / "src/Hexalith.McpCli/Hexalith.McpCli.csproj"
text = project.read_text()
entry = '    <PackageReference Include="Hexalith.Folders.Contracts" HexalithContracts="true" />\n'
project.write_text(text.replace('    <PackageReference Include="System.CommandLine" />', entry + '    <PackageReference Include="System.CommandLine" />'))
props = target / "Directory.Packages.props"
text = props.read_text()
pin = '  <ItemGroup><PackageVersion Update="Hexalith.Folders.Contracts" Version="[' + sys.argv[2] + ']" /></ItemGroup>\n'
props.write_text(text.replace("</Project>", pin + "</Project>"))
PYCODE
}

host_path=tests/Hexalith.McpCli.ConformanceHost/Hexalith.McpCli.ConformanceHost.csproj
tool_path=src/Hexalith.McpCli/Hexalith.McpCli.csproj
make_fixture "$TMPDIR/published" 2.5.0
(
    cd "$TMPDIR/published"
    # First try the exact current consumer pins. Preserve any downgrade failure.
    dotnet restore "$tool_path" --source https://api.nuget.org/v3/index.json -warnaserror
) > "$output/current-mcpcli-pins-restore.log" 2>&1 || pinned_rc=$?
printf '%s\n' "${pinned_rc:-0}" > "$output/current-mcpcli-pins-restore.exit"

make_fixture "$TMPDIR/candidate" 2.5.1-ad23.1
for fixture in published candidate; do
    (
        cd "$TMPDIR/$fixture"
        # Test-only cohort alignment. The policy, production repo and its lock remain unchanged.
        dotnet build "$host_path" -c Release -warnaserror -m:1 \
            -p:Version=5.0.3 -p:HexalithEventStoreVersion=5.8.0 -p:HexalithMcpCliVersion=5.0.3 \
            --source https://api.nuget.org/v3/index.json --source "$TMPDIR/feed"
        jq -r '.libraries | to_entries[] | select(.value.type == "package") | .key' \
            src/Hexalith.McpCli/obj/project.assets.json > "$output/$fixture-aligned-mcpcli-closure.txt"
    ) > "$output/$fixture-aligned-mcpcli-build.log" 2>&1
    host="$TMPDIR/$fixture/tests/Hexalith.McpCli.ConformanceHost/bin/Release/net11.0/Hexalith.McpCli.ConformanceHost.dll"
    dotnet "$host" --routing-catalog > "$output/$fixture-routing.json" 2> "$output/$fixture-routing.log"
    options=()
    if [[ $fixture == published ]]; then options+=(--published-positive-control); fi
    PYTHONPATH="$TMPDIR/$fixture/tools/conformance-vectors/v1" \
        python3 "$proof" "$TMPDIR/$fixture/tests/Hexalith.McpCli.ConformanceHost/bin/Release/net11.0/Hexalith.McpCli.ConformanceHost.dll" \
        "${options[@]}" | tee "$output/$fixture-heads.jsonl"
done
