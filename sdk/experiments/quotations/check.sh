#!/usr/bin/env bash
# Run from any directory. Pass --c64 to include the size comparison and VICE.
set -euo pipefail
cd "$(dirname "$0")"
expected=$'result -41\nresult -14\nresult 13\nresult 40\nresult 67'
check_output() {
    local actual
    actual=$("$@")
    if [[ "$actual" != "$expected" ]]; then
        printf 'Unexpected output from %s\n%s\n' "$*" "$actual" >&2
        exit 1
    fi
    echo "Output matched for $*"
}

dotnet fsi --exec Check.fsx
dotnet build -c Release -t:Rebuild
check_output bin/Release/zero03/Quotations
dotnet build -c Release -p:ZeroTarget=dotnet
check_output dotnet bin/Release/net11.0/Quotations.dll

if [[ "${1:-}" == --c64 ]]; then
    prg=bin/Release/zero03/c64/Quotations.prg
    dotnet build -c Release -t:Rebuild -p:ZeroTarget=c64 -p:Handwritten=true
    cp "$prg" bin/Handwritten.prg
    dotnet build -c Release -t:Rebuild -p:ZeroTarget=c64
    cmp bin/Handwritten.prg "$prg"
    echo "C64 images identical ($(wc -c < "$prg" | tr -d ' ') bytes)"
    mkdir -p ../../../bin/c64
    cp "$prg" "$prg.elf" ../../../bin/c64/
    cd ../../..
    source ./env.sh
    "$LLVM_MOS/bin/llvm-nm" bin/c64/Quotations.prg.elf | grep 'Kernel__run'
    check_output c64/run.sh Quotations </dev/null
fi
