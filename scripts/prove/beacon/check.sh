#!/usr/bin/env bash
# Compare both Beacon sources on .NET 11 with the global DotNetProve.
#   scripts/prove/beacon/check.sh
#   scripts/prove/beacon/check.sh --motion  # include motionPreservesClear
#   scripts/prove/beacon/check.sh --zero    # after ./build.sh --wasm Beacon
# DotNetProve 0.1.30 handles bounded float-to-int casts on zerocore.
# It skips casts that may be out of range. Skips fail the run.
set -euo pipefail
cd "$(dirname "$0")/../../.."
prover=${DOTNET_PROVE:-$HOME/.dotnet/tools/dotnet-prove}
zero=
flags=(--nowarn:202)
for option in "$@"; do
    case "$option" in
        --motion) flags+=(--define:CHECK_MOTION) ;;
        --zero) zero=1 ;;
        *) echo "Usage: $0 [--zero] [--motion]" >&2; exit 2 ;;
    esac
done

sdk=$(dotnet --list-sdks | awk '$1 ~ /^11\./ {gsub(/[][]/, "", $2); p=$2 "/" $1} END {print p}')
runtime=$(dotnet --list-runtimes | awk '$1=="Microsoft.NETCore.App" && $2 ~ /^11\./ {gsub(/[][]/, "", $3); p=$3 "/" $2} END {print p}')
if [ -z "$sdk" ] || [ -z "$runtime" ]; then
    echo "Install the .NET 11 SDK to run the Beacon proofs." >&2
    exit 2
fi

out=$(mktemp -d)
trap 'rm -rf "$out"' EXIT
core=$runtime/System.Private.CoreLib.dll
for pack in "$sdk"/../../packs/Microsoft.NETCore.App.Ref/11.*/ref/net11.0; do
    if [ -f "$pack/System.Runtime.dll" ]; then
        csrefs=(-r:"$pack/System.Runtime.dll" -r:"$pack/System.Diagnostics.Contracts.dll" -r:"$pack/System.Runtime.InteropServices.dll")
    fi
done
refs=(-r:"$sdk/FSharp/FSharp.Core.dll")
if [ -n "$zero" ]; then
    ref=bin/wasm/obj/BeaconFS/ref
    core=bin/wasm/System.Private.CoreLib.dll
    if [ ! -f "$ref/FSharp.Core.dll" ] || [ ! -f "$core" ]; then
        echo "Run ./build.sh --wasm Beacon first." >&2
        exit 2
    fi
    csrefs=(-r:"$core")
    refs=(-r:"$ref/FSharp.Core.dll" -r:"$ref/System.Runtime.Extensions.dll")
    flags+=(--noframework --reflectionfree --nowarn:75 --metadataversion:v4.0.30319 -r:"$ref/System.Runtime.dll")
fi

# Only change visibility in the comparison copy and avoid the F# module name.
sed -E 's/^static class Beacon/public static class CsBeacon/
        s/^    static (bool|int) (Wall|Clear|MapColor|SkyColor|FloorColor|WallColor)\(/    public static \1 \2(/' \
    web/Beacon/Beacon.cs > "$out/CsBeacon.cs"
dotnet "$sdk/Roslyn/bincore/csc.dll" -nologo -noconfig -nostdlib -unsafe -optimize+ \
    -target:library "${csrefs[@]}" -out:"$out/CsBeacon.dll" "$out/CsBeacon.cs"
fsc=(dotnet "$sdk/FSharp/fsc.dll" --nologo --targetprofile:netcore --optimize+ "${flags[@]}" "${refs[@]}")
"${fsc[@]}" --target:exe --out:"$out/BeaconFS.dll" web/Beacon/Beacon.fs
"${fsc[@]}" --target:library -r:"$out/BeaconFS.dll" -r:"$out/CsBeacon.dll" \
    --out:"$out/Proofs.dll" scripts/prove/beacon/Proofs.fs
dependencies=()
for ref in "${refs[@]}"; do dependencies+=(--ref "${ref#-r:}"); done
"$prover" "$out/Proofs.dll" --widths 32 --require-unconditional --no-neighbours \
    --corelib "$core" "${dependencies[@]}" --ref "$out/CsBeacon.dll" --ref "$out/BeaconFS.dll" \
    --timeout "${PROVE_TIMEOUT:-60}"
