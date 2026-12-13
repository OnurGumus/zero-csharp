#!/bin/bash
# Apple Silicon experiment. Pass benchmark options to measure.py.
set -euo pipefail
cd "$(dirname "$0")/../.."
if [[ $(uname -s) != Darwin || $(uname -m) != arm64 ]]; then
    echo "This experiment targets macOS on arm64." >&2
    exit 1
fi
source ./env.sh
src=scripts/nbody-autovec
out=bin/nbody-autovec
obj=bin/mac/obj
mkdir -p "$out"
./build.sh --wasm NBody
./build.sh --mac NBody

container=(docker run --rm --platform "$DOCKER_PLATFORM" -v "$PWD:/w" -w /w
    -v "$(cd "$BFLAT_DIR" && pwd):/bflat:ro" "$IMAGE")
flags=(--langversion preview --compiler-feature updated-memory-safety-rules
    --stdlib:none -r bin/System.Private.CoreLib.dll -r bin/BflatLib.dll)

build_driver() {
    local dir=$1
    shift
    "${container[@]}" /bflat/bflat build "$dir/NBody.cs" "$src/Driver.cs" \
        "${flags[@]}" "$@" --os macos --arch arm64 -c --no-reflection \
        -i libc -i libm.so.6 -o "$dir/driver.o"
    clang -arch arm64 "$dir/driver.o" "$obj/start.o" "$obj/runtime.o" \
        "$obj/zerocore.o" "$dir/auto.s" "$dir/unroll.s" \
        -Wl,-dead_strip -o "$dir/bench"
}

# Give the driver access to the sample's private methods without changing them.
sed -e 's/public static class Program/public static partial class Program/' \
    -e 's/public static int Main()/static int SampleMain()/' \
    samples/NBody.cs > "$out/NBody.cs"
python3 "$src/compile.py"
build_driver "$out"

build_fsharp() (
    local fs=$out/fs sdk=${ZERO_FSHARP_SDK:-}
    if [[ -z "$sdk" ]]; then
        sdk=$(dotnet --list-sdks | awk '{v=$1; d=$2} END {gsub(/[][]/, "", d); print d "/" v}')
    fi
    mkdir -p "$fs"
    # build-core.sh also writes libraries next to BflatLib.dll.
    cp bin/BflatLib.dll "$fs/"
    ZERO_FSHARP_SDK="$sdk" fsharp/build-core.sh bin/System.Private.CoreLib.dll \
        "$fs/BflatLib.dll" "$fs/ref"
    dotnet "$sdk/FSharp/fsc.dll" --nologo --noframework --targetprofile:netcore \
        --reflectionfree --optimize+ --deterministic+ --nowarn:75 \
        --metadataversion:v4.0.30319 --target:library -r:"$fs/ref/System.Runtime.dll" \
        -r:"$fs/ref/System.Runtime.Extensions.dll" -r:"$fs/ref/FSharp.Core.dll" \
        --out:"$fs/NBodyFS.dll" "$src/Kernel.fs"

    # Keep the same initializer and output code, with the F# Body struct.
    sed '/^    struct Body$/,/^    }$/d' "$out/NBody.cs" > "$fs/NBody.cs"
    local refs=(-r "$fs/NBodyFS.dll" -r "$fs/ref/FSharp.Core.dll"
        -r "$fs/ref/System.Runtime.Extensions.dll")
    "${container[@]}" /bflat/bflat build-il "$fs/NBody.cs" "$src/Driver.cs" \
        "${flags[@]}" "${refs[@]}" -d FSHARP -O -o "$fs/NBody.dll"

    # Mirror compile_bitcode in build.sh with the F# library as a reference.
    local ir
    ir=$(mktemp -d "$fs/ir.XXXXXX")
    trap 'rm -rf "$ir"' EXIT
    "${container[@]}" "$WASM_ILC" "$fs/NBody.dll" "${refs[@]}" -r bin/BflatLib.dll \
        -r bin/wasm/System.Private.CoreLib.dll --reflectiondata:none \
        --generateunmanagedentrypoints:System.Private.CoreLib --targetos:wasi \
        --targetarch:wasm -O --wasm-global-base:1024 \
        --codegenopt:Target=wasm32-unknown-wasip2 \
        --codegenopt:LlvmExceptionHandlingModel=emulated \
        --directpinvoke:libc --directpinvoke:libm.so.6 -o:"$ir/NBody.bc"
    python3 "$src/compile.py" --fsharp "$ir"
    build_driver "$fs" "${refs[@]}" -d FSHARP
)

for arg in "$@"; do
    if [[ $arg == --fsharp ]]; then
        build_fsharp
        break
    fi
done
python3 "$src/measure.py" "$@"
