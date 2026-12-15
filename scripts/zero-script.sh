#!/usr/bin/env bash
# Run one program from stdin. Only the explicit --native choice skips Wasmtime.
set -euo pipefail
cd "$(dirname "$0")/.."
source ./env.sh

if [ "$#" -gt 1 ]; then
    echo 'Choose one execution mode.' >&2
    exit 2
fi
case "${1:---sandbox}" in
    --native)
        if [ "$(uname -s)" = Darwin ]; then
            exec ./run.sh --mac ScriptDemo --eval
        fi
        exec ./run.sh ScriptDemo --eval ;;
    --sandbox) ;;
    *) echo 'usage: scripts/zero-script.sh [--sandbox | --native] < program' >&2; exit 2 ;;
esac

# These limits include compiling the script and running the interpreter.
# No WASI directories, environment variables or socket access are granted.
limits=(-W fuel=100000000 -W max-memory-size=16777216 -W timeout=2s)
module=bin/wasm/ScriptDemo.wasm
if [ ! -f "$module" ] || [ ! -x "$WASMTIME" ]; then
    echo 'Sandbox unavailable. Run ./setup.sh --wasm and ./build.sh --wasm ScriptDemo.' >&2
    exit 1
fi
if [ "$(uname -s)" = Darwin ]; then
    ensure_image
    exec docker run --rm -i --init --network=none --platform "$DOCKER_PLATFORM" \
        -v "$(cd "$(dirname "$WASMTIME")" && pwd):/runtime:ro" \
        -v "$PWD/$module:/script.wasm:ro" "$IMAGE" \
        /runtime/wasmtime run "${limits[@]}" /script.wasm --eval
fi
exec "$WASMTIME" run "${limits[@]}" "$module" --eval
