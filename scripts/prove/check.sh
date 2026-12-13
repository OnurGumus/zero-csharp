#!/usr/bin/env bash
# Runs DotNetProve on the C# and F# specs compiled against zerocore.
#
# zerocore is built once per way build.sh builds it (build.sh's --all list),
# because fallbacks live under #if WASM, LLP64 and the rest. The host build
# is proved with 32- and 64-bit native ints, the others with their own.
#
# The F# specs (specs-fs/) are built once, against the host zerocore, as
# F# programs are (fsharp/build-core.sh), and checked as "fsharp".
#
# Usage:  scripts/prove/check.sh [spec]   (one spec by name, or all)
# Env:    PROVE_VARIANTS  only these builds ("host c64 fsharp"; default all)
#         PROVE_TIMEOUT   seconds Z3 gets per question (default 300; out of
#                        time counts as a failure)
#         DOTNET_PROVE_DLL  use a prebuilt DotNetProve.dll instead of the pinned source
# Needs:  Git, the .NET 10 SDK (or newer) and z3 on PATH, or in $Z3
#         (pip install z3-solver, brew install z3, apt install z3).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../.." && pwd)
z3=${Z3:-$(command -v z3 || true)}
[ -n "$z3" ] || { echo "z3 not found: pip install z3-solver, or set Z3"; exit 2; }
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

status=0
ran=0
# Every name asked for must be a variant: a typo beside a good name would
# otherwise check less than asked, and pass.
known=" host llp64 wasm dos c64 arm cx16 fsharp "
for v in ${PROVE_VARIANTS:-}; do
    case "$known" in *" $v "*) ;; *) echo "FAIL no variant named $v" >&2; exit 1 ;; esac
done
# One spec by name: run only where it is written (C# or F#), so the other
# side doesn't fail for not having it; a name in neither fails.
# A definition, not a mention in a comment or a call.
in_cs() {
    grep -E -- "^[[:space:]]*(\[[^]]*\][[:space:]]*)*([A-Za-z_][]A-Za-z0-9_<>,?.[]*[[:space:]]+)+$1[[:space:]]*[(<]" "$here"/specs/*.cs "$repo"/sdk/ZeroCSharp.*/*.Contracts.cs \
        | grep -vE '^[^:]*:[[:space:]]*(//|return |throw |await |else |case |var |yield |new )' | grep -q .
}
in_fs() {
    grep -qE -- "^[[:space:]]*(let|and|member|static member|override|default)[[:space:]]+((inline|rec|private|internal)[[:space:]]+)*([A-Za-z_][A-Za-z0-9_]*\.)?$1\b" \
        "$here"/specs-fs/*.fs
}
spec=${1:-}
csharp=1
if [ -n "$spec" ]; then
    in_cs "$spec" || csharp=
    if [ -z "$csharp" ] && ! in_fs "$spec"; then
        echo "FAIL no spec named $spec" >&2
        exit 1
    fi
fi

# Use the same revision in CI and locally, even with edits in a sibling
# checkout. Build outside this repo to avoid its zero-mode Directory.Build.props.
prover=${DOTNET_PROVE_DLL:-}
if [ -z "$prover" ]; then
    revision=b0fa08e34f99487738b37243398c3711515bc271
    source_repo=https://github.com/OnurGumus/DotNetProve.git
    if git -C "$repo/../DotNetProve" cat-file -e "$revision^{commit}" 2>/dev/null; then
        source_repo="$repo/../DotNetProve"
    fi
    git init -q "$work/engine"
    git -C "$work/engine" fetch -q --no-tags --depth=1 "$source_repo" "$revision" || {
        echo "Cannot fetch DotNetProve $revision. Set DOTNET_PROVE_DLL to a local build to run offline." >&2
        exit 2
    }
    git -C "$work/engine" checkout -q --detach "$revision"
    dotnet build "$work/engine/src/DotNetProve/DotNetProve.csproj" -c Release -o "$work/out" -v quiet -nologo \
        > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 2; }
    prover="$work/out/DotNetProve.dll"
elif [ ! -f "$prover" ]; then
    echo "DOTNET_PROVE_DLL not found: $prover" >&2
    exit 2
fi

prove() {
    local widths=$1
    shift
    PROVE_ONLY="$spec" PROVE_WIDTHS="$widths" dotnet "$prover" --raw "$z3" "$@"
}
while read -r variant defines widths; do
    case " ${PROVE_VARIANTS:-$variant} " in *" $variant "*) ;; *) continue ;; esac
    [ -n "$csharp" ] || continue
    [ "$defines" = - ] && defines=
    out=$work/$variant
    dotnet build "$here/specs/Specs.csproj" -o "$out" -v quiet -nologo \
        "-p:DefineConstants=DEBUG%3BTRACE%3BCONTRACTS_FULL${defines:+%3B$defines}" > "$work/specs.log" 2>&1 \
        || { cat "$work/specs.log"; exit 2; }
    echo "== zerocore for $variant${defines:+ ($defines)}"
    ran=$((ran + 1))
    prove "$widths" "$out/System.Private.CoreLib.dll" "$out/Specs.dll" || status=1
done <<'VARIANTS'
host - 32,64
llp64 LLP64 64
wasm WASM%3BWASI%3BWASM_SIMD 32
dos WASM 32
c64 WASM%3BC64%3BMOS6502 32
arm WASM%3BINTERRUPTS%3BNO_MODULE_INITIALIZERS 32
cx16 WASM%3BMOS6502%3BNO_MODULE_INITIALIZERS 32
VARIANTS
# The F# specs, against zerocore (the host build) as F# programs compile:
# fsharp/build-core.sh's first steps, zerocore as System.Runtime.dll, its
# shim and the small FSharp.Core. Once, as "fsharp".
if [[ " ${PROVE_VARIANTS:-fsharp} " == *" fsharp "* ]] && { [ -z "$spec" ] || in_fs "$spec"; }; then
    fs=$work/fsharp
    # The SDK fsharp/build-core.sh would use: ZERO_FSHARP_SDK, or the newest.
    sdk=${ZERO_FSHARP_SDK:-$(dotnet --list-sdks | awk '{v = $1; d = $2} END {if (v != "") {gsub(/[][]/, "", d); print d "/" v}}')}
    if [ -z "$sdk" ] || [ ! -f "$sdk/FSharp/fsc.dll" ]; then
        echo "FAIL no .NET SDK with an F# compiler found; install one or set ZERO_FSHARP_SDK" >&2
        exit 2
    fi
    dotnet build "$here/specs/Specs.csproj" -o "$fs/core" -v quiet -nologo \
        "-p:DefineConstants=DEBUG%3BTRACE%3BCONTRACTS_FULL" > "$work/fs.log" 2>&1 || { cat "$work/fs.log"; exit 2; }
    cp "$fs/core/System.Private.CoreLib.dll" "$fs/System.Runtime.dll"
    {
        dotnet "$sdk/Roslyn/bincore/csc.dll" -nologo -noconfig -nostdlib -deterministic -optimize+ \
            -t:library -r:"$fs/System.Runtime.dll" -out:"$fs/System.Runtime.Extensions.dll" "$repo"/fsharp/shim/*.cs
        core=$repo/fsharp/core
        fsc="dotnet $sdk/FSharp/fsc.dll --nologo --noframework --targetprofile:netcore --reflectionfree --optimize+
            --deterministic+ --metadataversion:v4.0.30319 --nowarn:75,3370 --target:library
            -r:$fs/System.Runtime.dll -r:$fs/System.Runtime.Extensions.dll"
        $fsc --compiling-fslib --out:"$fs/FSharp.Core.dll" \
            "$core/prelude.fs" "$core/attrs.fs" "$core/core.fs" "$core/ops.fs" "$core/local.fs" \
            "$core/event.fs" "$core/seqcore.fs" "$core/seq.fs" "$core/collections.fs" "$core/map.fs" \
            "$core/set.fs" "$core/string.fs" "$core/option.fs" "$core/lazy.fs" "$core/nativeptr.fs" "$core/span.fs" "$core/printf.fs"
        $fsc --define:CONTRACTS_FULL -r:"$fs/FSharp.Core.dll" --out:"$fs/Helpers.dll" "$here/specs-fs/Helpers.fs"
        $fsc --define:CONTRACTS_FULL -r:"$fs/FSharp.Core.dll" -r:"$fs/Helpers.dll" --out:"$fs/Specs.dll" \
            "$here/specs-fs/Contracts.fs" "$here/specs-fs/Records.fs" "$here/specs-fs/Heap.fs"
    } > "$work/fs.log" 2>&1 || { cat "$work/fs.log"; exit 2; }
    echo "== F# (zerocore for host)"
    ran=$((ran + 1))
    prove 32,64 "$fs/System.Runtime.dll" "$fs/FSharp.Core.dll" "$fs/Helpers.dll" "$fs/Specs.dll" || status=1
fi
# Leave zerocore's editor build as it was.
dotnet build "$here/specs/Specs.csproj" -v quiet -nologo > /dev/null 2>&1 || true
# A misspelled PROVE_VARIANTS must not pass by checking nothing.
if [ "$ran" = 0 ]; then
    echo "FAIL nothing checked: no variant named ${PROVE_VARIANTS:-} has ${1:-a spec}" >&2
    exit 1
fi
exit $status
