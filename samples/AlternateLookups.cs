#nullable enable annotations
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace AlternateLookupsSample;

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

    static bool Headers()
    {
        var headers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var counts = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        var values = headers.GetAlternateLookup<ReadOnlySpan<char>>();
        var seen = names.GetAlternateLookup<ReadOnlySpan<char>>();
        var hits = counts.GetAlternateLookup<ReadOnlySpan<char>>();
        const string line = "Host: example.org";
        var name = line.AsSpan(0, 4);
        if (!values.TryAdd(name, 1) || !seen.Add(name) || !hits.TryAdd(name, 2)) return false;

        ReadOnlySpan<char> lower = "host";
        if (values.TryAdd(lower, 3) || seen.Add(lower) || hits.TryAdd(lower, 4)) return false;
        if (!values.TryGetValue(lower, out var key, out int value) || key != "Host" || value != 1 ||
            !seen.TryGetValue(lower, out var original) || original != "Host" ||
            !hits.TryGetValue(lower, out var stored, out int n) || stored != "Host" || n != 2)
            return false;

        // Each pass probes slices of existing text, including a miss.
        long before = Allocated();
        for (int i = 0; i < 1000; i++)
        {
            var token = line.AsSpan(0, 4);
            if (!seen.Contains(token) || !values.TryGetValue(token, out int size) ||
                size != 1 || hits[token] != 2 || hits.ContainsKey(line.AsSpan(6)) ||
                values.ContainsKey(line.AsSpan(6)) || seen.Contains(line.AsSpan(6))) return false;
        }
        if (Allocated() != before) return false;

        values[lower] = 5;
        hits[lower] = 6;
        return values.Remove(lower, out key, out value) && key == "Host" && value == 5 &&
            hits.TryRemove(lower, out stored, out n) && stored == "Host" && n == 6 &&
            seen.Remove(lower) && headers.Count == 0 && names.Count == 0 && counts.IsEmpty;
    }

    // Every key shares one bucket. Creation is needed only on insertion.
    sealed class Letters : IEqualityComparer<string>, IAlternateEqualityComparer<char, string>
    {
        public int Created, Probes;
        public bool Equals(string? x, string? y) => x == y;
        public int GetHashCode(string value) => -1;
        public int GetHashCode(char alternate)
        {
            Probes++;
            return -1;
        }
        public bool Equals(char alternate, string? other) =>
            other != null && other.Length == 1 && other[0] == alternate;
        public string Create(char alternate)
        {
            Created++;
            return alternate.ToString();
        }
    }

    static bool Collisions()
    {
        var comparer = new Letters();
        var map = new Dictionary<string, int>(comparer);
        var set = new HashSet<string>(comparer);
        if (map.TryGetAlternateLookup<int>(out _) || set.TryGetAlternateLookup<int>(out _) ||
            Catch.Run(() => map.GetAlternateLookup<int>()) is not InvalidOperationException ||
            !map.TryGetAlternateLookup<char>(out var keys) || keys.Dictionary != map ||
            !set.TryGetAlternateLookup<char>(out var items) || items.Set != set) return false;
        for (char c = 'a'; c <= 'z'; c++)
            if (!keys.TryAdd(c, c) || !items.Add(c)) return false;
        keys['r'] = 42;
        if (keys['r'] != 42 || map["r"] != 42 || !set.Contains("r") || items.Add('r') ||
            !keys.Remove('r') || !items.Remove('r') || keys.ContainsKey('r') ||
            items.Contains('r') || comparer.Created != 52) return false;
        if (!keys.TryAdd('R', 7) || !items.Add('R') || comparer.Created != 54) return false;
        for (char c = 'a'; c <= 'z'; c++)
            if (c != 'r' && (keys[c] != c || !items.Contains(c))) return false;
        return map["R"] == 7 && set.Contains("R");
    }

    static bool CountWords()
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var keys = counts.GetAlternateLookup<ReadOnlySpan<char>>();
        const string line = "red RED blue";
        if (!Unsafe.IsNullRef(ref CollectionsMarshal.GetValueRefOrNullRef(keys, line.AsSpan())) ||
            counts.Count != 0) return false;

        ref int first = ref CollectionsMarshal.GetValueRefOrAddDefault(keys, line.AsSpan(0, 3), out bool hadRed);
        if (hadRed || first != 0) return false;
        first++;
        long before = Allocated();
        for (int i = 0; i < 1000; i++)
        {
            var word = line.AsSpan(4, 3);
            CollectionsMarshal.GetValueRefOrAddDefault(keys, word, out bool found)++;
            if (!found || !Unsafe.IsNullRef(ref CollectionsMarshal.GetValueRefOrNullRef(keys, line.AsSpan(8))))
                return false;
            ref int count = ref CollectionsMarshal.GetValueRefOrNullRef(keys, word);
            if (Unsafe.IsNullRef(ref count)) return false;
            count++;
        }
        return Allocated() == before && counts.Count == 1 && counts["red"] == 2001;
    }

    static bool ValueSlots()
    {
        var comparer = new Letters();
        var map = new Dictionary<string, int>(comparer);
        var keys = map.GetAlternateLookup<char>();
        // Reacquire the reference each time. Growth may free the old array.
        for (char c = 'a'; c <= 'z'; c++)
        {
            ref int slot = ref CollectionsMarshal.GetValueRefOrAddDefault(keys, c, out bool found);
            if (found || slot != 0) return false;
            slot = c;
        }
        if (comparer.Probes != 26 || comparer.Created != 26) return false;
        if (!map.Remove("m")) return false;
        ref int reused = ref CollectionsMarshal.GetValueRefOrAddDefault(keys, 'M', out bool existed);
        if (existed || reused != 0) return false;
        reused = 42;
        CollectionsMarshal.GetValueRefOrAddDefault(keys, 'M', out existed)++;
        if (!existed || comparer.Probes != 28 || comparer.Created != 27 || map["M"] != 43)
            return false;
        for (char c = 'a'; c <= 'z'; c++)
            if (c != 'm' && map[c.ToString()] != c) return false;
        return true;
    }

    static bool Lifetime()
    {
        var map = new Dictionary<string, int>();
        var set = new HashSet<string>();
        var keys = map.GetAlternateLookup<ReadOnlySpan<char>>();
        var items = set.GetAlternateLookup<ReadOnlySpan<char>>();
        if (map.TryGetAlternateLookup<string>(out _) || set.TryGetAlternateLookup<string>(out _))
            return false;
        var scratch = Arena.Create();
        // SAFETY: both collections predate the round. They create stored
        // strings in their own allocator. The input stays in the round.
        bool localUpdated;
        unsafe
        {
            using (scratch.OpenObjectScope())
            {
                var input = new string("!naïve 𝄞".AsSpan());
                CollectionsMarshal.GetValueRefOrAddDefault(keys, input.AsSpan(1), out _) = 17;
                var local = new Dictionary<string, int>();
                var localKeys = local.GetAlternateLookup<ReadOnlySpan<char>>();
                CollectionsMarshal.GetValueRefOrAddDefault(localKeys, input.AsSpan(1), out _)++;
                localUpdated = local["naïve 𝄞"] == 1;
                items.Add(input.AsSpan(1));
            }
            scratch.Destroy();
        }
        return localUpdated && map["naïve 𝄞"] == 17 && set.Contains("naïve 𝄞") &&
            keys.TryAdd(default, 0) && map.ContainsKey("") && items.Add(default) && set.Contains("");
    }

    static bool CompetingWriters()
    {
        var map = new ConcurrentDictionary<string, int>();
        if (map.TryGetAlternateLookup<int>(out _) ||
            !map.TryGetAlternateLookup<ReadOnlySpan<char>>(out var lookup) ||
            lookup.Dictionary != map) return false;
        int winners = 0;
        Parallel.For(0, 128, i =>
        {
            bool added = (i & 1) == 0 ? map.TryAdd("id", i) : lookup.TryAdd("#id".AsSpan(1), i);
            if (added) Interlocked.Increment(ref winners);
        });
        return winners == 1 && map.Count == 1 && lookup.TryRemove("id", out int value) &&
            value >= 0 && value < 128 && map.IsEmpty;
    }

    public static int Main()
    {
        if (!Headers()) return 1;
        if (!Collisions()) return 2;
        if (!Lifetime()) return 3;
        if (!CompetingWriters()) return 4;
        if (!CountWords()) return 5;
        if (!ValueSlots()) return 6;
        Console.WriteLine("PASS alternate lookups");
        return 0;
    }
}
