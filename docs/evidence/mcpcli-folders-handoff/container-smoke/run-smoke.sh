#!/usr/bin/env bash
# Run only under run-with-temp, on the centrally owned disposable CI runner.
set -euo pipefail
umask 077
: "${TMPDIR:?Run with run-with-temp}"
: "${FoldersAspireVersion:?Set exact released NuGet version}"
: "${FOLDERS_EXPECTED_RELEASE_SHA:?Set SHA from the central release receipt}"
: "${FOLDERS_RELEASE_URL:?Set central release URL}"
: "${FOLDERS_HOSTED_RUN_URL:?Set hosted run URL}"
: "${FOLDERS_IMAGE_SMOKE_ISOLATED:?Requires a dedicated isolated job}"
: "${FOLDERS_REGISTRY_PULL_USER:?Set the CI-owned pull-only registry user}"
: "${FOLDERS_REGISTRY_PULL_TOKEN:?Set the CI-owned pull-only registry token}"
: "${DAPR_TRUST_ANCHORS:?Set from the job-owned Sentry}"
: "${DAPR_CERT_CHAIN:?Set from the job-owned Sentry}"
: "${DAPR_CERT_KEY:?Set from the job-owned Sentry}"
: "${FOLDERS_SMOKE_TUNNEL_BASE_IMAGE:?Set the CI-approved Aspire tunnel base image by digest}"
[[ "$FOLDERS_SMOKE_TUNNEL_BASE_IMAGE" =~ ^[^[:space:]@]+@sha256:[0-9a-f]{64}$ ]]
export ASPIRE_CONTAINER_TUNNEL_BASE_IMAGE="$FOLDERS_SMOKE_TUNNEL_BASE_IMAGE"
test "$FOLDERS_IMAGE_SMOKE_ISOLATED" = 1
test "$#" = 1
evidence=$(realpath -m "$1")
mkdir -p "$evidence"
sample=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
job=$(mktemp -d "$TMPDIR/folders-image-smoke.XXXXXX")
mkdir "$job/app" "$job/docker"
cp -R "$sample"/. "$job/app/"
apphost="$job/app/FoldersContainerSmoke.csproj"
export ASPNETCORE_ENVIRONMENT=Development DOTNET_ENVIRONMENT=Development
export NAMESPACE=default DAPR_CONTROLPLANE_TRUST_DOMAIN=public DAPR_CONTROLPLANE_NAMESPACE=default
export DOCKER_CONFIG="$job/docker" DOTNET_CLI_TELEMETRY_OPTOUT=1 ASPIRE_ENABLE_CONTAINER_TUNNEL=true
export Configuration=Release
cd "$job/app"

# A job-owned backend must start empty. Never flush an existing instance.
test "$(redis-cli -h 127.0.0.1 -p 6379 DBSIZE)" = 0

# Bypass no central publishing gates. This sample restores only from NuGet.org.
dotnet restore --packages "$job/nuget" --source https://api.nuget.org/v3/index.json
dotnet build --no-restore -c Release -warnaserror
python3 verify-evidence.py package > "$evidence/package.json"

printf '%s' "$FOLDERS_REGISTRY_PULL_TOKEN" | docker login registry.hexalith.com --username "$FOLDERS_REGISTRY_PULL_USER" --password-stdin
unset FOLDERS_REGISTRY_PULL_TOKEN FOLDERS_REGISTRY_PULL_USER
: > "$evidence/images.tsv"
while read -r resource image version revision extra; do
    [[ "$image" =~ ^registry\.hexalith\.com/[a-z0-9-]+@sha256:[0-9a-f]{64}$ ]]
    [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ && "$revision" =~ ^[a-f0-9]{40}$ && -z "$extra" ]]
    if [[ "$resource" == folders* && "$version $revision" != "$FoldersAspireVersion $FOLDERS_EXPECTED_RELEASE_SHA" ]]; then
        printf 'Folders image pin for %s does not match the published helper version and source SHA\n' "$resource" >&2
        exit 1
    fi
    docker pull "$image"
    docker image inspect "$image" --format '{{range .RepoDigests}}{{println .}}{{end}}' | grep -Fxq "$image"
    labels=$(docker image inspect "$image" --format '{{index .Config.Labels "org.opencontainers.image.version"}} {{index .Config.Labels "org.opencontainers.image.revision"}}')
    if [[ "$labels" != "$version $revision" ]]; then
        printf 'OCI release version or source SHA differs from the checked pin for %s\n' "$resource" >&2
        exit 1
    fi
    printf '%s\t%s\t%s\n' "$resource" "$image" "$labels" >> "$evidence/images.tsv"
done < images.txt

# A private runner owned the actual runtimes before these synthetic identities were generated.
for parameter in SIGNING_KEY GATEWAY_TOKEN TENANTS_TOKEN SERVER_TOKEN WORKERS_TOKEN DAPR_API_TOKEN; do
    export "FOLDERS_SMOKE_${parameter}=$(openssl rand -hex 32)"
done
export "FOLDERS_SMOKE_RECEIPT_KEY=$(openssl rand -base64 32)"
openssl genpkey -quiet -algorithm RSA -pkeyopt rsa_keygen_bits:2048 -out "$job/tenants.pem"
export "FOLDERS_SMOKE_TENANTS_SOURCE_KEY=$(openssl pkcs8 -topk8 -nocrypt -in "$job/tenants.pem" -outform DER | base64 -w0)"
export "Tenants__SourcePublicKey=$(openssl pkey -in "$job/tenants.pem" -pubout -outform DER | base64 -w0)"
rm "$job/tenants.pem"

stop_apphost() {
    local status=$?
    trap - EXIT
    if aspire stop --apphost "$apphost" --non-interactive > "$job/stop.log" 2>&1; then
        printf 'exact AppHost stopped normally\n' > "$evidence/stop.txt"
    elif [[ "$status" == 0 ]]; then
        printf 'exact AppHost stop did not succeed\n' >&2
        status=1
    fi
    exit "$status"
}
trap stop_apphost EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
aspire start --isolated --non-interactive --no-build --apphost "$apphost" > "$job/start.log" 2>&1 || {
    printf "Aspire failed to start the exact AppHost. Inspect local restricted logs before disposing of this job.\n" >&2
    exit 1
}
aspire wait tenants --status up --timeout 120 --non-interactive --apphost "$apphost"
aspire wait tenants-dapr-cli --status up --timeout 120 --non-interactive --apphost "$apphost"
aspire describe --format Json --include-hidden --non-interactive --apphost "$apphost" \
    | python3 verify-smoke.py tenants-transport > "$evidence/tenants-dapr-transport.json"
for resource in eventstore tenants folders; do
    aspire wait "$resource" --status healthy --timeout 120 --non-interactive --apphost "$apphost"
done
aspire wait folders-workers --status up --timeout 120 --non-interactive --apphost "$apphost"
aspire wait folders-ui --status up --timeout 120 --non-interactive --apphost "$apphost"
aspire describe --format Json --include-hidden --non-interactive --apphost "$apphost" > "$job/describe.json"
python3 verify-evidence.py describe < "$job/describe.json" > "$evidence/resources.json"
python3 verify-smoke.py < "$job/describe.json" > "$evidence/callbacks-and-state.json"
