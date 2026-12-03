# Copy as source-env.sh to the root of the wrapper-owned source workspace.
scratch=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
export TMPDIR="$scratch" TMP="$scratch" TEMP="$scratch"
export HexalithEventStoreRoot="$scratch/eventstore" HexalithPlatformRoot="$scratch/platform" HexalithMcpCliRoot="$scratch/mcpcli"
for name in Commons Tenants Memories FrontComposer PolymorphicSerializations; do
    export "Hexalith${name}Root=$(realpath "$scratch/folders/references/Hexalith.$name")"
done
