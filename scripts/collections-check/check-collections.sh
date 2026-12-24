#!/usr/bin/env bash
# Checks zerocore's List<T>, Dictionary<TKey, TValue>, HashSet<T>, Queue<T>
# and Stack<T> against .NET's: builds zerocore/System/Collections/Generic/
# into an ordinary .NET program (in a namespace of its own, with .NET's
# allocator standing in for CollectionMemory.cs) with Program.cs, which runs
# random operations on both and compares results, exceptions and their
# messages, counts, capacities, enumeration order and enumerators kept across
# changes.
#
# Usage:  scripts/collections-check/check-collections.sh [iterations] [seed]
#         (default 2000 iterations; seed 12345)
# Needs:  the .NET 11 SDK (or newer): the messages are .NET 11's.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

cp "$here/Program.cs" "$root/scripts/zerocore-shims.cs" "$work/"
# Interfaces.cs is left out: the collections implement .NET's own interfaces here,
# so arrays and .NET's collections are ICollection<T> to them, as in zero mode.
for f in HeldBuffer EmptyEnumerators List Dictionary HashSet Queue ArraySortHelper HashHelpers; do
    perl -0pe 's/namespace System\n\{.*?\n\}\n\n//s;   # Predicate and Converter: .NET has them
               s/^namespace System\.Collections\.Generic$/namespace ZeroCollections/m;
               print "using System;\nusing System.Collections;\nusing System.Collections.Generic;\n"' \
        "$root/zerocore/System/Collections/Generic/$f.cs" > "$work/$f.cs"
done
# Compile frozen and immutable collections alongside .NET's, using its collection
# interfaces and the allocator shim below. Compare contents, not iteration order.
cp "$root/zerocore/System/CollectionBounds.cs" "$work/"
for f in FrozenIndex FrozenDictionary FrozenSet ImmutableArray ImmutableArray.Updates ImmutableTree ImmutableDictionary ImmutableHashSet ImmutableQueue ImmutableStack ImmutableList \
        ImmutableSortedDictionary ImmutableSortedSet ImmutableInterlocked; do
    sed -E '1i\
using System; using System.Collections;
        /^using System.Collections.Immutable;/d
        s/\(\(Array\)_items\).CopyItemsTo\(/\(\(Array\)_items\).CopyTo\(/
        s/^namespace System.Collections.(Frozen|Immutable);/namespace ZeroCollections;/' \
        "$root/zerocore/System/Collections/$f.cs" > "$work/$f.cs"
done
# Exercise the actual ref-returning API against the host's CollectionsMarshal.
sed -e 's/^namespace System.Runtime.InteropServices$/using System; namespace ZeroCollections/' \
    -e '/using System.Collections.Generic;/d' -e '/\[System.Runtime.CompilerServices.StorageView\]/d' \
    "$root/zerocore/System/Runtime/InteropServices/CollectionsMarshal.cs" > "$work/CollectionsMarshal.cs"
# CollectionMemory without zerocore's allocator: arrays come from .NET's heap.
cat > "$work/CollectionMemory.cs" <<'EOT'
namespace System.Runtime
{
    internal static class TypeCast
    {
        internal static T AsInterface<T>(object value) where T : class => value as T;
    }
}

namespace ZeroCollections
{
    internal readonly struct CollectionHome
    {
        internal static CollectionHome Here() => default;
        internal bool IsHeap => true;
        internal Scope Enter() => default;
        internal ref struct Scope { public void Dispose() { } }
        internal CollectionHome MovedFrom(nint arena) => this;
    }

    // Arena.CopyOut's hook; on .NET's heap nothing moves.
    internal interface IHasCollectionHome { void Copied(nint arena); }
    internal interface ICollectionNode { }
    internal interface ISharedNode : ICollectionNode { }

    internal static class CollectionMemory
    {
        internal static T[] NewArray<T>(int length, CollectionHome home) => new T[length];
        internal static void Free(object array, CollectionHome home) { }
        internal static bool NeedsMark(CollectionHome home) => false;
        internal static System.Exception Fill(System.Action<object> populate, object source)
        {
            populate(source);
            return null;
        }
        internal static unsafe System.Exception CallUnderMark(ICallUnderMark target, void* state)
        {
            target.Call(state);
            return null;
        }
    }

    internal unsafe interface ICallUnderMark
    {
        void Call(void* state);
    }
}
EOT
cat > "$work/check.csproj" <<'EOT'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <Nullable>disable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <ImplicitUsings>disable</ImplicitUsings>
    <InvariantGlobalization>true</InvariantGlobalization>
    <NoWarn>CS8981;CS0162;CS0414;CS0436</NoWarn>
  </PropertyGroup>
</Project>
EOT
dotnet run --project "$work/check.csproj" -c Release -- "${1:-2000}" "${2:-12345}"
