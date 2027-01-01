#!/usr/bin/env bash
# Run with the UEFI toolchain, with or without dotnet on PATH. Use a clean
# build folder so previously generated tools cannot mask a dependency.
set -euo pipefail
cd "$(dirname "$0")/.."
source ./env.sh
BFLAT_DIR=$(cd "$BFLAT_DIR" && pwd)
export BFLAT_DIR
work=$(mktemp -d "${TMPDIR:-/tmp}/sample-handlers.XXXXXX")
trap 'rm -rf "$work"' EXIT
git ls-files -z | tar --null -T - -cf - | tar -xf - -C "$work"
cd "$work"

# Files has a // docs:try marker. SmallHandlers has a real handler only
# in the branch that defines DEMO.
{
    echo '#if DEMO'
    cat samples/SmallHandlers.cs
    echo '#else'
    echo '/* try { } */'
    echo 'class Program { static void Main() => System.Console.WriteLine("try"); }'
    echo '#endif'
} > samples/conditional.cs
mv samples/conditional.cs samples/SmallHandlers.cs

BFLAT_EXTRA_FLAGS= ./build.sh --generate --mac Hello Files SmallHandlers
test ! -e bin/tools/zero-bitcode
BFLAT_EXTRA_FLAGS= ./build.sh --uefi Hello Files SmallHandlers
test ! -e bin/tools/zero-bitcode
export BFLAT_EXTRA_FLAGS='--define=DEMO --no-optimization'
if command -v dotnet >/dev/null 2>&1; then
    # Reuse the SDK's tests for library loops that must dispose on a throw.
    cp sdk/test/fixtures/sequencecleanup/Program.cs samples/OrderedCollections.cs
    ./build.sh --uefi SmallHandlers OrderedCollections
    ./run.sh --uefi SmallHandlers | diff -u tests/expected/SmallHandlers.txt -
    ./run.sh --uefi OrderedCollections | grep -x PASS
else
    if ./build.sh --uefi SmallHandlers >"$work/build.log" 2>&1; then
        echo "FAIL SmallHandlers built without the rewriter" >&2
        exit 1
    fi
    grep -F 'SmallHandlers needs the .NET SDK' "$work/build.log"
fi
echo "PASS conditional exception handlers"
