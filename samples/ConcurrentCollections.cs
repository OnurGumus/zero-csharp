using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ConcurrentCollectionsSample;

public static class Program
{
    // After each add there must be an item available, even if a different
    // worker already took ours. Check identity as well as the final count.
    static bool Exchange(IProducerConsumerCollection<int> items, int[] visits)
    {
        Array.Clear(visits);
        Parallel.For(0, visits.Length, i =>
        {
            if (items.TryAdd(i) && items.TryTake(out int value) &&
                (uint)value < (uint)visits.Length)
                Interlocked.Increment(ref visits[value]);
        });
        foreach (int n in visits) if (n != 1) return false;
        return items.Count == 0;
    }

    static bool Batches()
    {
        var stack = new ConcurrentStack<int>(new[] { 7, 8 });
        int[] data = { 0, 1, 2, 3 };
        stack.PushRange(data, 1, 2);
        var snapshot = stack.GetEnumerator();
        stack.PushRange(data, data.Length, 0);
        if (Catch.Run(() => stack.PushRange(data, 1, int.MaxValue)) is not ArgumentException ||
            Catch.Run(() => stack.TryPopRange(data, -1, 1)) is not ArgumentOutOfRangeException ||
            stack.Count != 4 || !stack.TryPeek(out int top) || top != 2) return false;
        if (stack.TryPopRange(data, 1, 2) != 2 || data[0] != 0 || data[1] != 2 ||
            data[2] != 1 || data[3] != 3 || stack.TryPopRange(data) != 2 ||
            data[0] != 8 || data[1] != 7 || data[2] != 1 || !stack.IsEmpty) return false;
        if (!snapshot.MoveNext() || snapshot.Current != 2) return false;
        snapshot.Dispose();

        // Each pair must stay together even if another worker pops it.
        int[] visits = new int[32];
        Parallel.For(0, 8, worker =>
        {
            int[] pair = new int[2];
            for (int i = worker; i < visits.Length; i += 8)
            {
                pair[0] = i;
                pair[1] = ~i;
                stack.PushRange(pair);
                if (stack.TryPopRange(pair) == 2 && pair[0] == ~pair[1] &&
                    (uint)pair[1] < (uint)visits.Length)
                    Interlocked.Increment(ref visits[pair[1]]);
            }
        });
        foreach (int n in visits) if (n != 1) return false;
        return stack.IsEmpty;
    }

    static bool Factories()
    {
        var map = new ConcurrentDictionary<string, int>(-1, 0, StringComparer.OrdinalIgnoreCase);
        IDictionary<string, int> view = map;
        view.Add("one", 1);
        if (!map.Comparer.Equals("one", "ONE") || map.TryRemove(new("ONE", 2)) ||
            !view.Contains(new("one", 1)) || !map.TryRemove(new("ONE", 1))) return false;
        if (Catch.Run(() => new ConcurrentDictionary<int, int>(0, 1)) is not ArgumentOutOfRangeException ||
            Catch.Run(() => new ConcurrentDictionary<int, int>(1, -1)) is not ArgumentOutOfRangeException)
            return false;

        // The argument can be a span. The factory must consume it synchronously.
        ReadOnlySpan<char> text = "four";
        if (map.GetOrAdd("k", static (_, s) => s.Length, text) != 4 ||
            map.GetOrAdd("K", static (_, _) => -1, text) != 4) return false;

        // Force a stale comparison without relying on thread timing.
        int calls = 0;
        int result = map.AddOrUpdate("k", static (_, n) => n, (key, old, n) =>
        {
            if (++calls == 1) map[key] = 10;
            return old + n;
        }, 2);
        return calls == 2 && result == 12 && map["K"] == 12 && view.Remove("k");
    }

    static bool Contention()
    {
        var map = new ConcurrentDictionary<int, int>(4, 1);
        int winners = 0;
        Parallel.For(0, 512, i =>
        {
            map.AddOrUpdate(i % 4, static (_, n) => n, static (_, old, n) => old + n, 2);
        });
        for (int i = 0; i < 4; i++) if (map[i] != 256) return false;
        Parallel.For(0, 64, i =>
        {
            if (map.TryRemove(new(i % 4, 256))) Interlocked.Increment(ref winners);
        });
        return winners == 4 && map.IsEmpty;
    }

    public static int Main()
    {
        var counts = new ConcurrentDictionary<int, int>();
        var queue = new ConcurrentQueue<int>();
        Parallel.For(0, 256, i =>
        {
            counts.AddOrUpdate(i % 4, 1, static (_, n) => n + 1);
            queue.Enqueue(i);
        });
        if (counts.Count != 4 || queue.Count != 256) return 1;
        var keys = counts.Keys;
        var values = counts.Values;
        if (!keys.IsReadOnly || !values.IsReadOnly ||
            Catch.Run(() => keys.Clear()) is not NotSupportedException ||
            Catch.Run(() => values.Add(0)) is not NotSupportedException ||
            Catch.Run(() => values.Remove(64)) is not NotSupportedException) return 6;
        for (int i = 0; i < 4; i++)
            if (!counts.TryRemove(i, out int n) || n != 64) return 2;
        if (keys.Count != 4 || !keys.Contains(3) ||
            values.Count != 4 || !values.Contains(64)) return 7;
        bool[] seen = new bool[256];
        while (queue.TryDequeue(out int index))
        {
            if (seen[index]) return 3;
            seen[index] = true;
        }
        foreach (bool present in seen) if (!present) return 4;
        if (!queue.IsEmpty || !counts.IsEmpty) return 5;
        var bag = new ConcurrentBag<int>();
        // All workers have joined before the next collection reuses the counters.
        int[] visits = new int[256];
        if (!Exchange(queue, visits) || !Exchange(new ConcurrentStack<int>(), visits) ||
            !Exchange(bag, visits)) return 8;
        bag.Add(42);
        object[] copy = new object[2];
        ((ICollection)bag).CopyTo(copy, 1);
        if (!bag.TryPeek(out int only) || only != 42 || (int)copy[1] != 42 ||
            !bag.TryTake(out only) || only != 42 || !bag.IsEmpty) return 9;
        if (!Batches()) return 10;
        if (!Factories()) return 11;
        if (!Contention()) return 12;
        Console.WriteLine("PASS concurrent collections");
        return 0;
    }
}
