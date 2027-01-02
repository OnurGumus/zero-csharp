#!/usr/bin/env bash
# Reports code in zerocore, lib/ and libs/ that must not allocate or wait for
# a lock (interrupt handlers, methods marked [NoAlloc] or [NoLock]) and does,
# directly or through what it calls. The same for the samples below whose
# signal handlers print. See Program.cs for the rules,
# allowed.txt for the exceptions and why each is fine.
#
# Usage:  scripts/no-alloc/check.sh [bin]   (default: bin, after ./build.sh)
#         scripts/no-alloc/check.sh --summary <payload>
#                 writes <payload>/no-alloc/<build>.txt for the SDK's ZERO027
#         scripts/no-alloc/check.sh --self-test
#                 builds test/Cases.cs and test/FsCases.fs and checks
#                 that exactly the reports in test/expected.txt come out
# Needs:  the .NET 10 SDK (or newer).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
bin=${1:-$root/bin}
case "$bin" in --self-test|--summary) bin= ;; esac
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

# Built outside the repository: its Directory.Build.props makes every
# project a zero-mode one. The IL reading is scripts/il-engine's.
cp "$here"/*.cs "$here"/../il-engine/*.cs "$work/"
cat > "$work/NoAlloc.csproj" <<'PROJ'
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

# The SDK's summaries (Summary.cs): what a program's handler calls in lib/,
# the F# libraries and each of the payload's zerocore builds, one file per
# build in <payload>/no-alloc/: desktop (Linux, macOS, iOS, Android: ref/),
# llp64 (Windows, UEFI), c64 (the C64, the Commander X16), arm (the
# microcontrollers), and wasm (WebAssembly).
if [ "${1:-}" = --summary ]; then
    payload=${2:?--summary needs the payload directory}
    # FSharp.Core as build.sh --sdk-payload builds it (ref/fsharp), and any
    # other F# library the payload carries.
    fsharp=()
    for dll in "$payload"/ref/fsharp/FSharp.Core.dll "$payload"/ref/FSharp.Printf.dll "$payload"/ref/FSharp.Control.dll "$payload"/ref/Thoth.Json.dll; do
        [ -f "$dll" ] && fsharp+=("$dll")
    done
    mkdir -p "$payload/no-alloc"
    for core in desktop:ref llp64:native/llp64 c64:native/c64 arm:native/arm wasm:native/wasm; do
        dotnet "$work/out/NoAlloc.dll" --summary "$payload/no-alloc/${core%%:*}.txt" \
            "$payload/${core#*:}/System.Private.CoreLib.dll" "$payload/ref/BflatLib.dll" ${fsharp[@]+"${fsharp[@]}"} || exit $?
    done
    exit 0
fi

if [ "${1:-}" = --self-test ]; then
    dotnet build "$here/test/Cases.csproj" -v quiet -nologo > "$work/cases.log" 2>&1 || { cat "$work/cases.log"; exit 2; }
    cases=$here/test/obj/Cases/bin/Debug/net10.0
    # The F# cases, built outside the repository as NoAlloc is.
    mkdir "$work/fs"
    cp "$here/test/FsCases.fs" "$work/fs/"
    cat > "$work/fs/FsCases.fsproj" <<'PROJ'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Optimize>true</Optimize>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="FsCases.fs" />
  </ItemGroup>
</Project>
PROJ
    dotnet build "$work/fs" -c Release -o "$work/fs/out" -v quiet -nologo > "$work/fscases.log" 2>&1 || { cat "$work/fscases.log"; exit 2; }
    : > "$work/none.txt"
    dotnet "$work/out/NoAlloc.dll" "$work/none.txt" \
        "$cases/System.Private.CoreLib.dll" "$cases/BflatLib.dll" "$cases/Cases.dll" "$work/fs/out/FsCases.dll" \
        | grep -E "^(Cases|Throwing|FsCases)::" > "$work/reports.txt" || true
    if diff -u "$here/test/expected.txt" "$work/reports.txt"; then
        echo "ok: the self-test's $(wc -l < "$here/test/expected.txt" | tr -d ' ') reports, and nothing on the cases that are fine"
        exit 0
    fi
    echo "the self-test's reports differ from test/expected.txt (- expected, + got)"
    exit 1
fi

libs=()
for dll in "$bin"/libs/*.dll; do
    [ -f "$dll" ] && libs+=("$dll")
done
# zerocore as the desktops build it, and as the microcontrollers do (-d
# INTERRUPTS, bin/arm, from ./build.sh --il), where the handlers run.
[ -f "$bin/System.Private.CoreLib.dll" ] && [ -f "$bin/BflatLib.dll" ] \
    || { echo "no zerocore and lib/ in $bin: run ./build.sh first" >&2; exit 2; }
[ -f "$bin/arm/System.Private.CoreLib.dll" ] \
    || { echo "no $bin/arm/System.Private.CoreLib.dll, where the handlers run: run ./build.sh --il first" >&2; exit 2; }
# The samples with signal handlers, as IL: built outside the repository, as
# NoAlloc is, against the desktops' zerocore and lib/.
bin=$(cd "$bin" && pwd)
mkdir "$work/samples"
cat > "$work/samples/Handlers.csproj" <<PROJ
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <LangVersion>preview</LangVersion>
    <Nullable>enable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <Optimize>true</Optimize>
    <NoStdLib>true</NoStdLib>
    <DisableImplicitFrameworkReferences>true</DisableImplicitFrameworkReferences>
    <GenerateAssemblyInfo>false</GenerateAssemblyInfo>
    <GenerateTargetFrameworkAttribute>false</GenerateTargetFrameworkAttribute>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="$root/samples/ConsoleThreads.cs" />
    <Reference Include="$bin/System.Private.CoreLib.dll" />
    <Reference Include="$bin/BflatLib.dll" />
  </ItemGroup>
</Project>
PROJ
dotnet build "$work/samples" -c Release -o "$work/samples/out" -v quiet -nologo > "$work/samples.log" 2>&1 || { cat "$work/samples.log"; exit 2; }
status=0
for core in "$bin/System.Private.CoreLib.dll" "$bin/arm/System.Private.CoreLib.dll"; do
    echo "== $core"
    samples=()
    [ "$core" != "$bin/System.Private.CoreLib.dll" ] || samples=("$work/samples/out/Handlers.dll")
    dotnet "$work/out/NoAlloc.dll" "$here/allowed.txt" \
        "$core" "$bin/BflatLib.dll" ${libs[@]+"${libs[@]}"} ${samples[@]+"${samples[@]}"} || status=$?
done
exit $status
