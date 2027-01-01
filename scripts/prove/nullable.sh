#!/usr/bin/env bash
# DotNetProve models System.Nullable only on the managed CoreLib. Compile
# zero's actual conversions with the SDK's value types. Keep the zero03
# runtime checks in sdk/test/fixtures/fscoreapis as a separate test.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
sdk=$(dotnet --list-sdks | awk '/^11\./ {gsub(/[][]/, "", $2); path=$2 "/" $1} END {print path}')
runtime=$(dotnet --list-runtimes | awk '/^Microsoft.NETCore.App 11\./ {gsub(/[][]/, "", $3); path=$3 "/" $2} END {print path}')
[ -f "$sdk/FSharp/fsc.dll" ] && [ -f "$runtime/System.Private.CoreLib.dll" ] ||
    { echo "The nullable proofs require the .NET 11 SDK and runtime." >&2; exit 1; }

# An explicit namespace prevents calls from binding to the SDK's functions.
sed 's/^namespace Microsoft.FSharp.Core$/namespace ZeroOptions/' \
    "$here/../../fsharp/core/option.fs" >"$work/Option.fs"
dotnet "$sdk/FSharp/fsc.dll" --nologo --target:library --targetprofile:netcore --optimize+ \
    --out:"$work/RoundTrips.dll" "$work/Option.fs" "$here/NullableRoundTrips.fs"
"${DOTNET_PROVE:-$HOME/.dotnet/tools/dotnet-prove}" --no-neighbours --widths 32,64 --report text \
    --corelib "$runtime/System.Private.CoreLib.dll" --ref "$sdk/FSharp/FSharp.Core.dll" \
    "$work/RoundTrips.dll" | tee "$work/results"
for name in viaOption viaValueOption; do
    for width in 32 64; do
        grep -Fq "ok   $name (nint $width): proved [" "$work/results" ||
            { echo "FAIL $name: missing unconditional proof for $width bits"; exit 1; }
    done
done
