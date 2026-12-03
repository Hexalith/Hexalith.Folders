#!/usr/bin/env bash
# From the Folders root: run-with-temp bash "$0" ../mcpcli OUTPUT_DIRECTORY
set -euo pipefail

: "${TMPDIR:?invoke this script through run-with-temp}"
folders=$(pwd -P)
mcpcli=$(realpath "${1:?provide the McpCli checkout with its direct Builds dependency}")
output=$(realpath -m "${2:?provide an output directory outside TMPDIR}")
case "$output/" in
    "$TMPDIR/"*) printf '%s\n' 'Output must be outside TMPDIR.' >&2; exit 2 ;;
esac
folders_sha=945f241e4dfa58637bcaf4350f133228d30ba7a4
mcpcli_sha=6ba00dde1c3ab42d79708a49a2136d0a416866b6
builds_sha=$(git ls-tree "$folders_sha" references/Hexalith.Builds | awk '{print $3}')
producer="$TMPDIR/producer"
mkdir -p "$producer/references/Hexalith.Builds" "$TMPDIR/contracts-restore" "$output"
export NUGET_PACKAGES="$TMPDIR/packages"
git archive "$folders_sha" Directory.Build.props Directory.Build.targets Directory.Packages.props \
    README.md global.json nuget.config src/Hexalith.Folders.Contracts docs/evidence/mcpcli-folders-handoff \
    | tar -xf - -C "$producer"
git -C references/Hexalith.Builds archive "$builds_sha" Props \
    | tar -xf - -C "$producer/references/Hexalith.Builds"
sed "s/^source_sha=.*/source_sha=$mcpcli_sha/" \
    "$producer/docs/evidence/mcpcli-folders-handoff/probe-exclusions.sh" > "$TMPDIR/connected.sh"

# This probe tries the pinned consumer restore before applying diagnostic-only alignment.
connected_exit=0
(cd "$producer" && bash "$TMPDIR/connected.sh" "$mcpcli" "$output/connected") \
    > "$output/connected-probe.log" 2>&1 || connected_exit=$?
printf '%s\n' "$connected_exit" > "$output/connected-probe.exit"
helper_exit=0
bash "$folders/docs/evidence/mcpcli-folders-handoff/probe-published-helper.sh" "$output" \
    || helper_exit=$?
printf '%s\n' "$helper_exit" > "$output/Aspire-no-source-build.exit"

cd "$TMPDIR/contracts-restore"
cp "$producer/global.json" .
cat > Probe.csproj <<'EOF'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <RestoreEnablePackagePruning>false</RestoreEnablePackagePruning>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Hexalith.Folders.Contracts" Version="[2.5.0]" />
  </ItemGroup>
</Project>
EOF
dotnet restore --use-lock-file --source https://api.nuget.org/v3/index.json -warnaserror \
    > "$output/Contracts-published-restore.log" 2>&1
cp packages.lock.json "$output/Contracts-2.5.0.lock.json"
sha256sum "$output/Contracts-2.5.0.lock.json"
pin_exit=$(cat "$output/connected/current-mcpcli-pins-restore.exit")
printf 'Current pins: %s, connected loopback: %s, source-free build: %s\n' \
    "$pin_exit" "$connected_exit" "$helper_exit"
[[ "$pin_exit" == 0 && "$connected_exit" == 0 && "$helper_exit" == 0 ]]
