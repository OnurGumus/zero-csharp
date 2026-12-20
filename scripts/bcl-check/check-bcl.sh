#!/usr/bin/env bash
# Compare the portable algorithms directly with .NET 11. Host BCL building
# blocks stand in for zerocore here. The samples exercise the native stack.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cp "$here/Program.cs" "$work/"
sources=(
    zerocore/System/Numerics/BigInteger{,.Bits,.Binary,.Bytes,.Conversions}.cs
    zerocore/System/Numerics/{NumberConversion,NumberBounds,BinaryIntegerBytes,FloatingBits}.cs
    zerocore/System/Text/Incremental.cs
    zerocore/System/Collections/Generic/{PriorityQueue,Ordered,LinkedList}.cs
    zerocore/System/{CollectionBounds,Uri,ArraySegment,Buffers/SearchValues}.cs
    lib/{BinaryStreams,BufferExtensions}.cs
)
# Put the portable implementations beside the reference types. The host GC
# replaces arena allocation here. Native samples still exercise CollectionHome.
for source in "${sources[@]}"; do
    sed -E '
        s/^namespace System[.A-Za-z]*;/namespace ZeroTest;/
        /^public readonly partial struct BigInteger :/s/: INumber<BigInteger>/: IComparable<BigInteger>, IEquatable<BigInteger>/
        /static [^ ]+ I(NumberBase|AdditiveIdentity|MultiplicativeIdentity)</d
        s/Number.AsSpan\(([a-z]+)\)/\1.AsSpan()/g
        /\[ScopeSafe|_home|void IHasCollectionHome/d
        s/[:,] IHasCollectionHome$//
    ' "$root/$source" > "$work/$(basename "$source")"
done
cat > "$work/check.csproj" <<'PROJ'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <Nullable>enable</Nullable>
  </PropertyGroup>
</Project>
PROJ
dotnet run --project "$work/check.csproj" -c Release -- "$@"
