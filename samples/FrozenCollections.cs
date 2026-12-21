#nullable enable annotations
using System;
using System.Collections;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace FrozenCollectionsSample;

public static class Program
{
    static long Allocated()
    {
#if ZERO_DOTNET
        return GC.GetAllocatedBytesForCurrentThread();
#else
        return GC.GetTotalAllocatedBytes();
#endif
    }

    static bool Routes()
    {
        var routes = new Dictionary<string, int> { ["Home"] = 1, ["Help"] = 2 };
        var pages = routes.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        var names = routes.Keys.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        routes.Clear();
        if (pages.Count != 2 || names.Count != 2 || pages["HOME"] != 1 ||
            !names.TryGetValue("help", out var actual) || actual != "Help") return false;

        var byPath = pages.GetAlternateLookup<ReadOnlySpan<char>>();
        var valid = names.GetAlternateLookup<ReadOnlySpan<char>>();
        if (byPath.Dictionary != pages || valid.Set != names ||
            pages.TryGetAlternateLookup<int>(out _) || names.TryGetAlternateLookup<int>(out _)) return false;

        const string request = "GET /home";
        long before = Allocated();
        for (int i = 0; i < 1000; i++)
        {
            var path = request.AsSpan(5);
            if (!valid.Contains(path) || !byPath.TryGetValue(path, out int id) || id != 1 ||
                byPath.ContainsKey(request.AsSpan(4)) || valid.Contains(request.AsSpan(4))) return false;
        }
        if (Allocated() != before) return false;

        ref readonly int home = ref pages.GetValueRefOrNullRef("home");
        if (Unsafe.IsNullRef(in home) || home != 1 ||
            !Unsafe.IsNullRef(in pages.GetValueRefOrNullRef("other"))) return false;

        return byPath[request.AsSpan(5)] == 1 &&
            valid.TryGetValue(request.AsSpan(5), out actual) && actual == "Home" &&
            ReferenceEquals(pages, pages.ToFrozenDictionary(pages.Comparer)) &&
            ReferenceEquals(names, names.ToFrozenSet(names.Comparer));
    }

    static bool Snapshots()
    {
        var pairs = new[] { KeyValuePair.Create("A", 1), KeyValuePair.Create("a", 2) };
        var pages = FrozenDictionary.Create(StringComparer.OrdinalIgnoreCase, pairs);
        pairs[0] = KeyValuePair.Create("B", 3);
        ImmutableArray<string> keys = pages.Keys;
        if (keys.Length != 1 || keys[0] != "A" || pages.Values[0] != 2 || pages["a"] != 2) return false;
        var words = new[] { "a", "bb", "ccc" };
        var lengths = words.ToFrozenDictionary(word => word, word => word.Length);
        var byLength = words.ToFrozenDictionary(word => word.Length);
        if (lengths["bb"] != 2 || byLength[3] != "ccc") return false;
        if (Catch.Run(() => new[] { "a", "b" }.ToFrozenDictionary(w => w.Length)) is not ArgumentException ||
            Catch.Run(() => _ = pages["missing"]) is not KeyNotFoundException ||
            Catch.Run(() => ((IDictionary<string, int>)pages).Clear()) is not NotSupportedException ||
            Catch.Run(() => ((IList<string>)keys)[0] = "x") is not NotSupportedException) return false;
        var copy = new KeyValuePair<string, int>[4];
        lengths.CopyTo(copy, 1);
        int visited = 0;
        foreach (var pair in lengths)
        {
            if (lengths.Keys[visited] != pair.Key || lengths.Values[visited] != pair.Value ||
                copy[++visited].Key != pair.Key) return false;
        }
        IDictionary raw = pages;
        var cursor = raw.GetEnumerator();
        return visited == 3 && raw.IsReadOnly && (int)raw["a"]! == 2 &&
            cursor.MoveNext() && (string)cursor.Key == "A" && (int)cursor.Value! == 2;
    }

    sealed class Collision : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => x == y;
        public int GetHashCode(int x) => -1;
    }

    // Enough collisions to force several resizes on the smallest board.
    const int Limit = 17;

    static IEnumerable<int> Numbers()
    {
        for (int i = 0; i < Limit; i++) yield return i;
    }

    static bool Sets()
    {
        var collision = new Collision();
        var set = Numbers().ToFrozenSet(collision);
        var map = Numbers().ToFrozenDictionary(n => n, n => n * 2, collision);
        for (int i = 0; i < Limit; i++)
            if (!set.Contains(i) || map[i] != i * 2) return false;
        if (set.Contains(-1) || map.ContainsKey(Limit) || !set.SetEquals(Numbers()) ||
            !set.IsProperSupersetOf(new[] { 1, 1, Limit - 1 }) || !set.Overlaps(new[] { -1, 1 })) return false;
        FrozenSet<int> primes = [2, 3, 2, 5];
        FrozenDictionary<int, int> squares = [KeyValuePair.Create(3, 9)];
        Span<int> copy = stackalloc int[3];
        primes.CopyTo(copy);
        if (primes.Items.Length != 3 || !primes.Contains(copy[2]) || squares[3] != 9 ||
            !primes.IsProperSubsetOf(new[] { 5, 2, 3, 2, 7 }) ||
            !primes.IsSubsetOf(new[] { 2, 2, 3, 5 }) || !primes.IsSupersetOf(new[] { 2, 2 }) ||
            !primes.SetEquals(new[] { 2, 5, 3, 2 }) || primes.IsProperSubsetOf(new[] { 2, 3, 5, 2 }))
            return false;
        object[] boxed = new object[3];
        ((ICollection)primes).CopyTo(boxed, 0);
        if (!primes.Contains((int)boxed[0])) return false;
        var nullable = new string?[] { null, "", null }.ToFrozenSet();
        return nullable.Count == 2 && nullable.Contains(null) &&
            Catch.Run(() => ((ISet<int>)primes).Add(7)) is NotSupportedException &&
            FrozenSet<int>.Empty.Count == 0 && FrozenDictionary<string, int>.Empty.Count == 0;
    }

    // A lambda first created in a round could be cached after the arena
    // reclaimed it. Build the selector once in the static constructor.
    static readonly Func<string, int> s_length = static word => word.Length;

    static bool Lifetime()
    {
        var arena = Arena.Create(1024);
        int total = 0;
        // SAFETY: only a scalar leaves each round. The snapshots share the
        // lifetime of their arrays and the objects stored in those arrays.
        unsafe
        {
            for (int i = 0; i < 16; i++)
            {
                using var scope = arena.OpenObjectScope();
                var words = new[] { new string('x', 3), "y" };
                var set = words.ToFrozenSet();
                var map = words.ToFrozenDictionary(s_length);
                if (set.Contains("xxx")) total += map[3].Length;
            }
            arena.Destroy();
        }
        return total == 48;
    }

    // CopyOut moves the keys, and with them their default hashes.
    static bool CopyKeys()
    {
        // Statics keep these, so make them outside the arena's scope.
        Func<object, object> same = static key => key;
        Func<object, int> once = static key => 1;
        var arena = Arena.Create(4096);
        FrozenDictionary<object, int> map;
        FrozenSet<object> set;
        // SAFETY: CopyOut copies everything the two results can reach.
        unsafe
        {
            FrozenDictionary<object, int> oldMap;
            FrozenSet<object> oldSet;
            using (arena.AllocateObjectsHere())
            {
                var keys = new object[9];
                for (int i = 0; i < keys.Length; i++) keys[i] = new object();
                oldMap = keys.ToFrozenDictionary(same, once);
                oldSet = keys.ToFrozenSet();
            }
            map = arena.CopyOut(oldMap)!;
            set = arena.CopyOut(oldSet)!;
            arena.Destroy();
        }
        int found = 0;
        foreach (var key in map.Keys) if (map.TryGetValue(key, out int one)) found += one;
        foreach (var key in set.Items) if (set.Contains(key)) found++;
        return found == 18;
    }

    public static int Main()
    {
        if (!CopyKeys()) return 5;
        if (!Lifetime()) return 4;
        if (!Routes()) return 1;
        if (!Snapshots()) return 2;
        if (!Sets()) return 3;
        Console.WriteLine("PASS frozen collections");
        return 0;
    }
}
