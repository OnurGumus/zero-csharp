#!/usr/bin/env bash
# Compare the portable algorithms directly with .NET 11. Host BCL building
# blocks stand in for zerocore here. The samples exercise the native stack.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cp "$here/Program.cs" "$root/scripts/parse-check/NumberShims.cs" "$root/scripts/zerocore-shims.cs" "$work/"
# Share the same culture and digit scanners as the parsing harness.
for f in Number.Formatting Number.Utf8 Number.Parsing Number.Culture Number.Partial Globalization/{NumberFormatInfo,TextCasing,CharUnicodeInfo,UnicodeData}; do
    sed -E 's/^namespace System([.]Globalization)?(;?)$/namespace ZeroTest\2/' \
        "$root/zerocore/System/$f.cs" > "$work/$(basename "$f").cs"
done
sources=(
    zerocore/System/Numerics/BigInteger{,.Bits,.Binary,.Bytes,.Conversions,.Parsing,.Formatting}.cs
    zerocore/System/Numerics/{Int128,UInt128,Int128.Number,UInt128.Number,WideText}.cs
    zerocore/System/Numerics/{NumberConversion,NumberBounds,BinaryIntegerBytes,FloatingBits}.cs
    zerocore/System/Text/Incremental.cs
    zerocore/System/Collections/Generic/{PriorityQueue,Ordered,LinkedList}.cs
    zerocore/System/{CollectionBounds,Version,Uri,Uri.Parts,UriComponents,UriComponentRules,UriHost,IpLiteral,ArraySegment,Buffers/SearchValues}.cs
    lib/{BinaryStreams,BinaryReadBounds,BufferExtensions,HeldRoom}.cs
)
# Put the portable implementations beside the reference types. The host GC
# replaces arena allocation here. Native samples still exercise CollectionHome.
for source in "${sources[@]}"; do
    sed -E '
        s/^namespace System[.A-Za-z]*;/namespace ZeroTest;/
        /^public readonly partial struct BigInteger :/s/: INumber<BigInteger>/: ISpanFormattable, IComparable<BigInteger>, IEquatable<BigInteger>/
        s/_encoding.GetDecoder\(\)/new Decoder(_encoding)/g
        /^public readonly partial struct U?Int128 :/s/: IBinaryInteger.*$/: ISpanFormattable/
        /IMinMaxValue<U?Int128>, IBuiltInNumber/d
        /operator .*\(U?Int128 value\) => .*\.CreateChecked\(value\);/d
        /!T.IsBuiltIn/d
        /static [^ ]+ I(NumberBase|AdditiveIdentity|MultiplicativeIdentity)</d
        s/Number.AsSpan\(([a-z]+)\)/\1.AsSpan()/g
        /\[ScopeSafe|_home[.]Enter|_heap[.]Home[.]Enter|void IHasCollectionHome/d
        s/[:,] IHasCollectionHome$//
        s/ *[:,] ICollectionNode//
        s/(_items|_heap)\._version\+\+;/\1.Changed();/
        s/_items\._version/ListChange.Version(_items)/g
    ' "$root/$source" > "$work/$(basename "$source")"
done
# Exercise the address parsers without bringing along DNS and the socket runtime.
sed -E '
    /^\/\/\/ <summary>Looking names up/,$d
    s/^namespace System.Net;/namespace ZeroTest;/
    s/string.FromChars\(/new string(/
' "$root/lib/Net.cs" > "$work/Addresses.cs"
# .NET's List hides its version. Setting its length, even to what it is, is an edit.
cat > "$work/ListChange.cs" <<'EOF'
namespace ZeroTest;
internal static class ListChange
{
    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "_version")]
    internal static extern ref int Version<T>(List<T> list);

    extension<T>(List<T> list)
    {
        internal void Changed() =>
            System.Runtime.InteropServices.CollectionsMarshal.SetCount(list, list.Count);

        // The GC owns the backing array, including on a failed construction.
        internal CollectionHome Home => CollectionHome.Here();
        internal void Abandon() { }
    }
}
EOF
# The arrays the collections fill for a while come from .NET's heap here.
sed -E 's/^namespace System[.]Collections[.]Generic$/namespace ZeroTest/' \
    "$root/zerocore/System/Collections/Generic/HeldBuffer.cs" > "$work/HeldBuffer.cs"
cat > "$work/CollectionMemory.cs" <<'EOF'
namespace ZeroTest;
internal readonly struct CollectionHome
{
    internal static CollectionHome Here() => default;
    internal bool IsHeap => true;
}
internal static class CollectionMemory
{
    internal static T[] NewArray<T>(int length, CollectionHome home) => new T[length];
    internal static void Free(object array, CollectionHome home) { }
    internal static bool NeedsMark(CollectionHome home) => false;
    internal static Exception? Fill(Action<object> populate, object source)
    {
        populate(source);
        return null;
    }
}
internal static class ArraySortHelper
{
    internal static void Sort<T>(Span<T> items, IComparer<T> comparer) => items.Sort(comparer);
}
EOF
cat > "$work/check.csproj" <<'PROJ'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <Nullable>enable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
  </PropertyGroup>
</Project>
PROJ
dotnet run --project "$work/check.csproj" -c Release -- "$@"
