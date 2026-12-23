#nullable enable annotations
using System;
using System.Collections.Immutable;
using System.Threading;
using System.Threading.Tasks;

namespace ImmutableUpdatesSample;

public static class Program
{
    static bool Arrays()
    {
        ImmutableArray<int> current = default;
        var first = ImmutableArray.Create(1);
        if (!ImmutableInterlocked.InterlockedInitialize(ref current, first) ||
            ImmutableInterlocked.InterlockedInitialize(ref current, default))
            return false;

        // Equal contents are not enough. Only the same backing array matches.
        var other = ImmutableArray.Create(1);
        var second = first.Add(2);
        if (ImmutableInterlocked.InterlockedCompareExchange(
            ref current, second, other) != first || current != first)
            return false;
        if (ImmutableInterlocked.InterlockedExchange(ref current, second)
            != first || current != second) return false;

        int calls = 0;
        bool changed = ImmutableInterlocked.Update(ref current, items =>
        {
            // Force a competing write before the first attempt can publish.
            if (++calls == 1)
                ImmutableInterlocked.InterlockedExchange(
                    ref current, items.Add(3));
            return items.Add(4);
        });
        ReadOnlySpan<int> more = new[] { 5, 6 };
        return changed && calls == 2 && current[2] == 3 && current[3] == 4 &&
            ImmutableInterlocked.Update(ref current,
                static (items, tail) => items.AddRange(tail), more) &&
            current.Length == 6 && current[5] == 6 && first.Length == 1 &&
            !ImmutableInterlocked.Update(ref current, static items => items);
    }

    static bool References()
    {
        var initial = ImmutableList<int>.Empty;
        var current = initial;
        int calls = 0;
        if (!ImmutableInterlocked.Update(ref current, items =>
        {
            if (++calls == 1) current = items.Add(1);
            return items.Add(2);
        })) return false;
        return calls == 2 && initial.IsEmpty && current[0] == 1 &&
            ImmutableInterlocked.Update(ref current,
                static (items, n) => items.Add(n), 3) && current[2] == 3 &&
            !ImmutableInterlocked.Update(ref current, static list => list);
    }

    static bool Dictionaries()
    {
        var counts = ImmutableDictionary<string, int>.Empty;
        int calls = 0;
        int winner = ImmutableInterlocked.GetOrAdd(ref counts, "tea", key =>
        {
            calls++;
            ImmutableInterlocked.TryAdd(ref counts, key, 4);
            return 1;
        });
        if (calls != 1 || winner != 4 ||
            ImmutableInterlocked.GetOrAdd(ref counts, "tea", 0) != 4)
            return false;
        ReadOnlySpan<char> word = "soup";
        if (ImmutableInterlocked.GetOrAdd(ref counts, "soup",
            static (_, text) => text.Length, word) != 4) return false;

        var before = counts;
        calls = 0;
        int total = ImmutableInterlocked.AddOrUpdate(ref counts, "tea",
            static _ => 1, (key, old) =>
            {
                if (++calls == 1)
                    ImmutableInterlocked.TryUpdate(ref counts, key, 9, old);
                return old + 1;
            });
        if (calls != 2 || total != 10 || before["tea"] != 4 ||
            !ImmutableInterlocked.TryRemove(ref counts, "tea", out int n) ||
            n != 10 || ImmutableInterlocked.TryRemove(ref counts, "tea", out n)
            || n != 0) return false;

        var ignoreCase = StringComparer.OrdinalIgnoreCase;
        var names = ImmutableDictionary.Create<string, string>(
            ignoreCase, ignoreCase).Add("A", "Tea");
        return !ImmutableInterlocked.TryUpdate(ref names, "a", "X", "tea") &&
            ImmutableInterlocked.AddOrUpdate(ref names, "A", "X",
                static (_, _) => "TEA") == "Tea" &&
            Catch.Run(() => ImmutableInterlocked.Update(ref counts, null!))
                is ArgumentNullException;
    }

    static bool Workers()
    {
        // Small single-processor targets run the same operations serially.
#if ZERO_DOTNET
        const int count = 64;
#else
        int count = Parallel.ProcessorCount > 1 ? 64 : 8;
#endif
        var counts = ImmutableDictionary<int, int>.Empty;
        var queue = ImmutableQueue<int>.Empty;
        var stack = ImmutableStack<int>.Empty;
        ImmutableArray<int> first = default;
        int winners = 0;
        Parallel.For(0, count, i =>
        {
            if (ImmutableInterlocked.InterlockedInitialize(
                ref first, ImmutableArray.Create(i)))
                Interlocked.Increment(ref winners);
            ImmutableInterlocked.AddOrUpdate(ref counts, 0, 1,
                static (_, old) => old + 1);
            ImmutableInterlocked.Enqueue(ref queue, i);
            ImmutableInterlocked.Push(ref stack, i);
        });
        if (winners != 1 || (uint)first[0] >= count || counts[0] != count)
            return false;

        var popped = new int[count];
        var dequeued = new int[count];
        Parallel.For(0, count, i =>
        {
            if (ImmutableInterlocked.TryPop(ref stack, out int x))
                Interlocked.Increment(ref popped[x]);
            if (ImmutableInterlocked.TryDequeue(ref queue, out int y))
                Interlocked.Increment(ref dequeued[y]);
        });
        for (int i = 0; i < count; i++)
            if (popped[i] != 1 || dequeued[i] != 1) return false;
        return !ImmutableInterlocked.TryPop(ref stack, out int a) && a == 0 &&
            !ImmutableInterlocked.TryDequeue(ref queue, out int b) && b == 0;
    }

    public static int Main()
    {
        if (!Arrays()) return 1;
        if (!References()) return 2;
        if (!Dictionaries()) return 3;
        if (!Workers()) return 4;
        Console.WriteLine("PASS immutable updates");
        return 0;
    }
}
