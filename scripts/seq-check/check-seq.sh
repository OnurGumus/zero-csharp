#!/usr/bin/env bash
# Checks the Count increment at its bounds and compares Sum, Min and Max with .NET 11's
# System.Linq on the same machine: random spans of ints and longs, many of
# them near int.MaxValue or long.MinValue, of every length around the vector
# thresholds, so that the lanes overflow in every way. The answer, or the
# exception's type, must be .NET's. On arm64 and x64 without AVX2 this checks
# the 4-lane paths, with AVX2 the 8-lane ones (.NET's Vector<T> follows).
#
# Usage: scripts/seq-check/check-seq.sh [iterations] [seed]
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

cp "$here/Program.cs" "$root/lib/SeqSimd.cs" "$root/lib/SeqCount.cs" "$work/"
cat > "$work/check.csproj" <<'EOT'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <Nullable>disable</Nullable>
    <LangVersion>preview</LangVersion>
    <Features>$(Features);updated-memory-safety-rules</Features>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <ImplicitUsings>disable</ImplicitUsings>
    <InvariantGlobalization>true</InvariantGlobalization>
  </PropertyGroup>
</Project>
EOT
dotnet run --project "$work/check.csproj" -c Release -- "${1:-20000}" "${2:-12345}"
