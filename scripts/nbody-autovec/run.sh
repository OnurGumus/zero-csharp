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
python3 "$src/compile.py"

# Give the driver access to the sample's private methods without changing them.
sed -e 's/public static class Program/public static partial class Program/' \
    -e 's/public static int Main()/static int SampleMain()/' \
    samples/NBody.cs > "$out/NBody.cs"
docker run --rm --platform "$DOCKER_PLATFORM" -v "$PWD:/w" -w /w \
    -v "$(cd "$BFLAT_DIR" && pwd):/bflat:ro" "$IMAGE" /bflat/bflat build \
    "$out/NBody.cs" "$src/Driver.cs" --os macos --arch arm64 -c \
    -r bin/System.Private.CoreLib.dll -r bin/BflatLib.dll --stdlib:none \
    --no-reflection -i libc -i libm.so.6 --langversion preview \
    --compiler-feature updated-memory-safety-rules -o "$out/driver.o"
clang -arch arm64 "$out/driver.o" "$obj/start.o" "$obj/runtime.o" \
    "$obj/zerocore.o" "$out/auto.s" "$out/unroll.s" -Wl,-dead_strip -o "$out/bench"
python3 "$src/measure.py" "$@"
