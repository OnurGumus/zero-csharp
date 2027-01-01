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
#         DOTNET_PROVE_DLL  use a local build instead of the NuGet tool
#         DOTNET_PROVE      DotNetProve 0.1.29 executable for MustThrow and ConcurrentProve
#         Z3                override the bundled solver
# Needs:  .NET SDK with C# 15 and F# support (CI uses .NET 11).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../.." && pwd)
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
        <(sed -n '/^internal static class HandlerRules/,$p' "$repo"/sdk/ZeroCSharp.Sdk/Sdk/ZeroFSharpNative.cs.txt) \
        | grep -vE '^[^:]*:[[:space:]]*(//|return |throw |await |else |case |var |yield |new )' | grep -q .
}
in_fs() {
    grep -qE -- "^[[:space:]]*(let|and|member|static member|override|default)[[:space:]]+((inline|rec|private|internal)[[:space:]]+)*([A-Za-z_][A-Za-z0-9_]*\.)?$1\b" \
        "$here"/specs-fs/*.fs "$here"/rows/Rows.fs
}
spec=${1:-}
csharp=1
rows=1
if [ -n "$spec" ]; then
    in_cs "$spec" || csharp=
    case "$spec" in ArenaRowLengths|ArenaRowCopy|ArenaRowEscape) ;; *) rows= ;; esac
    if [ -z "$csharp$rows" ] && ! in_fs "$spec"; then
        echo "FAIL no spec named $spec" >&2
        exit 1
    fi
fi

# Keep the proof tool separate from the repository's documentation tools.
# Resolve relative solver paths before changing to the manifest directory.
if [ -n "${DOTNET_PROVE_DLL:-}" ]; then
    [ -f "$DOTNET_PROVE_DLL" ] || { echo "DOTNET_PROVE_DLL not found: $DOTNET_PROVE_DLL" >&2; exit 2; }
    prover=(dotnet "$DOTNET_PROVE_DLL")
else
    case "${Z3:-}" in
        /*) ;;
        */*) export Z3="$PWD/$Z3" ;;
    esac
    cd "$here"
    dotnet tool restore --tool-manifest .config/dotnet-tools.json || exit 2
    prover=(dotnet tool run dotnet-prove --)
fi

prove() {
    local widths=$1
    shift
    # Supply only the target's assemblies. The CLI can then use its bundled Z3.
    PROVE_ONLY="$spec" PROVE_WIDTHS="$widths" "${prover[@]}" --no-neighbours "$@"
}

# The manifest tool omits MustThrow and ConcurrentProve. Require a positive verdict
# for each requested width even if the newer tool exits successfully.
extra_specs="ClearRejectsNull ReverseRejectsNull ReverseTypedRejectsNull ParallelRejectsChange CountRejectsOverflow"
extra_specs+=" ImmutableInitializeOnce ImmutableUpdateRetry ParallelSetClaims SetExcludesGrowth"
prove_extra() {
    local name=$1 width
    "${DOTNET_PROVE:-$HOME/.dotnet/tools/dotnet-prove}" "$out/Specs.dll" --no-neighbours \
        --corelib "$out/System.Private.CoreLib.dll" --widths "$widths" --only "$name" \
        --report text > "$work/extra.txt" || status=1
    cat "$work/extra.txt"
    for width in ${widths//,/ }; do
        if ! grep -Fq "ok   $name (nint $width): proved" "$work/extra.txt"; then
            echo "FAIL $name: missing proof at $width bits"
            status=1
        fi
    done
}
# Compile the SDK reader against the full library, separate from the
# partial Arena definition used to prove allocation bounds. Select each
# method explicitly so a missing [NoEscape] cannot silently drop a check.
build_rows() {
    [ -f "$work/rows/ZeroCSharp.Data.dll" ] && return 0
    dotnet build "$here/rows/Rows.csproj" -o "$work/rows" -v quiet -nologo -m:1 \
        > "$work/rows.log" 2>&1 || { cat "$work/rows.log"; exit 2; }
}
if [[ " ${PROVE_VARIANTS:-host} " == *" host "* ]] && [ -n "$rows" ]; then
    build_rows
    out=$work/rows
    echo "== object scopes with ZeroCSharp.Data"
    ran=$((ran + 1))
    for row in ArenaRowLengths ArenaRowCopy ArenaRowEscape; do
        [ -z "$spec" ] || [ "$spec" = "$row" ] || continue
        rc=0
        prove 32,64 --corelib "$out/System.Private.CoreLib.dll" --ref "$out/BflatLib.dll" \
            --only "$row" --report text "$out/ZeroCSharp.Data.dll" > "$work/row.txt" 2>&1 || rc=$?
        if [ "$row" = ArenaRowEscape ]; then
            # A skip or a different failure must not satisfy the negative control.
            reason='[NoEscape] possible arena escape through a static field at Rows::Retain'
            if [ "$rc" = 1 ] && grep -Fq "FAIL $row (nint 32): $reason" "$work/row.txt" \
                && grep -Fq "FAIL $row (nint 64): $reason" "$work/row.txt"; then
                echo "ok   $row: caught the retained row on both widths"
            else
                cat "$work/row.txt"
                echo "FAIL $row: expected a static field escape"
                status=1
            fi
        else
            cat "$work/row.txt"
            [ "$rc" = 0 ] || status=1
        fi
    done
fi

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
    if [[ -n "$spec" && " $extra_specs " == *" $spec "* ]]; then
        prove_extra "$spec"
    else
        prove "$widths" --corelib "$out/System.Private.CoreLib.dll" "$out/Specs.dll" || status=1
        if [[ "$variant" == host && -z "$spec" ]]; then
            for name in $extra_specs; do prove_extra "$name"; done
        fi
    fi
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
            "$core/set.fs" "$core/string.fs" "$core/option.fs" "$core/lazy.fs" "$core/nativeptr.fs" "$core/span.fs" "$core/identity.fs" "$core/dict.fs" "$core/printf.fs"
        $fsc --define:CONTRACTS_FULL -r:"$fs/FSharp.Core.dll" --out:"$fs/Helpers.dll" "$here/specs-fs/Helpers.fs"
        $fsc --define:CONTRACTS_FULL -r:"$fs/FSharp.Core.dll" -r:"$fs/Helpers.dll" --out:"$fs/Specs.dll" \
            "$here/specs-fs/Contracts.fs" "$here/specs-fs/Records.fs" "$here/specs-fs/Heap.fs" "$here/specs-fs/NullChecks.fs"
    } > "$work/fs.log" 2>&1 || { cat "$work/fs.log"; exit 2; }
    echo "== F# (zerocore for host)"
    ran=$((ran + 1))
    if [ "$spec" != keepCopy ]; then
        prove 32,64 --corelib "$fs/System.Runtime.dll" --ref "$fs/FSharp.Core.dll" --ref "$fs/Helpers.dll" "$fs/Specs.dll" || status=1
    fi
    if [ -z "$spec" ] || [ "$spec" = keepCopy ]; then
        build_rows
        $fsc -r:"$fs/FSharp.Core.dll" -r:"$work/rows/BflatLib.dll" -r:"$work/rows/ZeroCSharp.Data.dll" \
            --out:"$fs/RowsFs.dll" "$here/rows/Rows.fs"
        prove 32,64 --corelib "$fs/System.Runtime.dll" --ref "$fs/FSharp.Core.dll" \
            --ref "$work/rows/BflatLib.dll" --ref "$work/rows/ZeroCSharp.Data.dll" \
            --only keepCopy --report text "$fs/RowsFs.dll" || status=1
    fi
fi
# Leave zerocore's editor build as it was.
dotnet build "$here/specs/Specs.csproj" -v quiet -nologo > /dev/null 2>&1 || true
# A misspelled PROVE_VARIANTS must not pass by checking nothing.
if [ "$ran" = 0 ]; then
    echo "FAIL nothing checked: no variant named ${PROVE_VARIANTS:-} has ${1:-a spec}" >&2
    exit 1
fi
exit $status
