#!/usr/bin/env bash
# Run with: run-with-temp bash docs/evidence/mcpcli-folders-handoff/probe-published-helper.sh OUTPUT_DIRECTORY
set -euo pipefail

output=$(realpath -m "${1:?use an output directory outside TMPDIR}")
: "${TMPDIR:?invoke this script through run-with-temp}"
mkdir -p "$output" "$TMPDIR/probe"
cd "$TMPDIR/probe"
cat > Probe.csproj <<'EOF'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <RestoreEnablePackagePruning>false</RestoreEnablePackagePruning>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Hexalith.Folders.Aspire" Version="[2.5.0]" />
  </ItemGroup>
</Project>
EOF
cat > Probe.cs <<'EOF'
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using CommunityToolkit.Aspire.Hosting.Dapr;
using Hexalith.Folders.Aspire;

public static class Probe
{
    public static void Compose(
        IDistributedApplicationBuilder builder,
        IResourceBuilder<IDaprComponentResource> stateStore,
        IResourceBuilder<IDaprComponentResource> pubSub,
        IResourceBuilder<ProjectResource> gateway,
        IResourceBuilder<ProjectResource> tenants)
    {
        builder.AddHexalithFolders(stateStore, pubSub, gateway, tenants,
            builder.AddContainer("folders", "registry.hexalith.com/hexalith-folders-server", "2.5.0"),
            builder.AddContainer("folders-workers", "registry.hexalith.com/hexalith-folders-workers", "2.5.0"),
            builder.AddContainer("folders-ui", "registry.hexalith.com/hexalith-folders-ui", "2.5.0"));
    }
}
EOF
dotnet restore --use-lock-file --source https://api.nuget.org/v3/index.json -warnaserror > "$output/Aspire-published-restore.log" 2>&1
cp packages.lock.json "$output/Aspire-2.5.0.lock.json"
jq -r '.libraries | keys[]' obj/project.assets.json > "$output/Aspire-2.5.0-closure.txt"
status=0
dotnet build --no-restore -c Release -warnaserror > "$output/Aspire-no-source-build.log" 2>&1 || status=$?
if [[ $status != 0 ]]; then
    cat "$output/Aspire-no-source-build.log" >&2
fi
exit "$status"
