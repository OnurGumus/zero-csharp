#!/usr/bin/env bash
# Proves the properties in specs/Specs.cs for every input, with Z3: see
# Program.cs for what a spec is and what is checked.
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
# Needs:  the .NET 10 SDK (or newer) and z3 on PATH, or in $Z3
#         (pip install z3-solver, brew install z3, apt install z3).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
z3=${Z3:-$(command -v z3 || true)}
[ -n "$z3" ] || { echo "z3 not found: pip install z3-solver, or set Z3"; exit 2; }
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

# Built outside the repository: its Directory.Build.props makes every
# project a zero-mode one.
cp "$here"/Program.cs "$work/"
cat > "$work/Prove.csproj" <<'PROJ'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>disable</Nullable>
    <RollForward>Major</RollForward>
  </PropertyGroup>
</Project>
PROJ
dotnet build "$work" -c Release -o "$work/out" -v quiet -nologo > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 2; }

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
    grep -E -- "^[[:space:]]*(\[[^]]*\][[:space:]]*)*([A-Za-z_][]A-Za-z0-9_<>,?.[]*[[:space:]]+)+$1[[:space:]]*[(<]" "$here"/specs/*.cs \
        | grep -vE '^[^:]*:[[:space:]]*(//|return |throw |await |else |case |var |yield |new )' | grep -q .
}
in_fs() {
    grep -qE -- "^[[:space:]]*(let|and|member|static member|override|default)[[:space:]]+((inline|rec|private|internal)[[:space:]]+)*([A-Za-z_][A-Za-z0-9_]*\.)?$1\b" \
        "$here"/specs-fs/*.fs
}
csharp=1
if [ -n "${1:-}" ]; then
    in_cs "$1" || csharp=
    if [ -z "$csharp" ] && ! in_fs "$1"; then
        echo "FAIL no spec named $1" >&2
        exit 1
    fi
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
    PROVE_ONLY=${1:-} PROVE_WIDTHS=$widths dotnet "$work/out/Prove.dll" "$z3" \
        "$out/System.Private.CoreLib.dll" "$out/Specs.dll" || status=1
done <<'VARIANTS'
host - 32,64
llp64 LLP64 64
wasm WASM%3BWASM_SIMD 32
dos WASM 32
c64 WASM%3BC64%3BMOS6502 32
arm WASM%3BINTERRUPTS%3BNO_MODULE_INITIALIZERS 32
cx16 WASM%3BMOS6502%3BNO_MODULE_INITIALIZERS 32
VARIANTS
# The F# specs, against zerocore (the host build) as F# programs compile:
# fsharp/build-core.sh's first steps, zerocore as System.Runtime.dll, its
# shim and the small FSharp.Core. Once, as "fsharp".
if [[ " ${PROVE_VARIANTS:-fsharp} " == *" fsharp "* ]] && { [ -z "${1:-}" ] || in_fs "$1"; }; then
    fs=$work/fsharp
    repo=$(cd "$here/../.." && pwd)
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
    PROVE_ONLY=${1:-} PROVE_WIDTHS=32,64 dotnet "$work/out/Prove.dll" "$z3" \
        "$fs/System.Runtime.dll" "$fs/FSharp.Core.dll" "$fs/Helpers.dll" "$fs/Specs.dll" || status=1
fi
# Leave zerocore's editor build as it was.
dotnet build "$here/specs/Specs.csproj" -v quiet -nologo > /dev/null 2>&1 || true
# A misspelled PROVE_VARIANTS must not pass by checking nothing.
if [ "$ran" = 0 ]; then
    echo "FAIL nothing checked: no variant named ${PROVE_VARIANTS:-} has ${1:-a spec}" >&2
    exit 1
fi
exit $status
