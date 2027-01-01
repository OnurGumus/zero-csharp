using System;
using System.Collections.Generic;
using System.Linq;

namespace OrderedCollectionsSample;

public static class Program
{
    static bool Goes<T>(IEnumerable<T> items, Action edit)
    {
        var loop = items.GetEnumerator();
        loop.MoveNext();
        edit();
        try
        {
            loop.MoveNext();
            return true;
        }
        catch (InvalidOperationException) { return false; }
    }

    static bool Edits()
    {
        var set = new SortedSet<int> { 1, 2 };
        var map = new SortedDictionary<int, int> { [1] = 1, [2] = 2 };
        if (!Goes(map, () => map.TryAdd(1, 9))) return false;
        // Any other edit stops a loop, even one that changes nothing.
        if (Goes(set, () => set.Remove(9)) || Goes(set, () => set.Add(1)) ||
            Goes(map, () => map.Remove(9)) || Goes(map, () => map[1] = 5) ||
            Goes(map.Keys, () => map.Add(3, 3)))
            return false;
        var list = new LinkedList<int>();
        list.AddLast(1);
        try
        {
            map.Add(1, 2);
            return false;
        }
        catch (ArgumentException) { }
        return map[1] == 5 && !Goes(list, () => list.Clear());
    }

    // Which of several equal items stays.
    static bool Equal()
    {
        var any = StringComparer.OrdinalIgnoreCase;
        var words = new SortedSet<string>(any) { "A" };
        words.IntersectWith(["a"]);
        string kept = words.Min!;
        words.UnionWith(new SortedSet<string>(any) { "a", "b" });
        return kept == "a" && words.Count == 2 && words.Min == "a";
    }

    static bool RejectsCurrent(System.Collections.IEnumerator loop)
    {
        try
        {
            _ = loop.Current;
            return false;
        }
        catch (InvalidOperationException) { return true; }
    }

    static bool Views()
    {
        var all = new SortedSet<int> { 0, 2, 4, 6 };
        var view = all.GetViewBetween(1, 4);
        var middle = view.GetViewBetween(2, 3);
        System.Collections.IEnumerator loop = view.GetEnumerator();
        if (!RejectsCurrent(loop) || !loop.MoveNext() || loop.Current is not 2) return false;
        while (loop.MoveNext()) { }
        if (!RejectsCurrent(loop)) return false;
        loop.Reset();
        if (!RejectsCurrent(loop)) return false;
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 10; i++) all.UnionWith(view);
#if !ZERO_DOTNET
        if (GC.GetTotalAllocatedBytes() != before) return false;
        // .NET can invalidate the source enumerator on an overlapping edit.
        view.UnionWith(middle);
        view.ExceptWith(middle);
        if (all.Contains(2) || view.Count != 1) return false;
        all.Add(2);
#endif
        all.Add(1);
        middle.Add(3);
        if (view.Min != 1 || view.Max != 4 || view.Count != 4 || !all.Contains(3) ||
            view.Contains(6) || view.Remove(6) || !view.Reverse().SequenceEqual([4, 3, 2, 1])) return false;
        try
        {
            view.Add(5);
            return false;
        }
        catch (ArgumentOutOfRangeException) { }
        if (view.RemoveWhere(x => x % 2 == 0) != 2 || middle.Count != 1) return false;
        view.Clear();
        if (middle.Count != 0 || !all.SetEquals([0, 6])) return false;
        var heap = new PriorityQueue<string, int>();
        var pairs = heap.UnorderedItems;
        heap.Enqueue("a", 9);
        heap.Enqueue("b", 3);
        return heap.Remove("B", out var word, out int priority, StringComparer.OrdinalIgnoreCase) &&
            word == "b" && priority == 3 && pairs.Count == 1 && pairs.First().Element == "a" &&
            !heap.Remove("b", out _, out _);
    }

    static bool Room()
    {
        var heap = new PriorityQueue<int, int>(1);
        heap.Enqueue(1, 1);
        heap.Enqueue(2, 2);
        return heap.EnsureCapacity(0) == 5 &&
            new PriorityQueue<int, int>([(1, 1), (2, 2)]).EnsureCapacity(0) == 2;
    }

    // Two sets in the same order are compared as they are, without a copy.
    private static bool Compares()
    {
        var one = new SortedSet<int>(Enumerable.Range(0, 5000));
        var two = new SortedSet<int>(Enumerable.Range(0, 5000));
        long before = GC.GetTotalAllocatedBytes();
        bool right = one.SetEquals(two) && one.IsSubsetOf(two) &&
            !one.IsProperSubsetOf(two) && !one.IsProperSupersetOf(two);
#if ZERO_DOTNET
        return right; // .NET's own sets allocate a little
#else
        return right && GC.GetTotalAllocatedBytes() == before;
#endif
    }

    [System.Runtime.CompilerServices.InlineArray(64)]
    private struct Block { private long _first; }

    // Adding beside another list's node fails before a new node is made: it
    // costs no more than Remove, which fails the same way and makes none.
    private static bool RefusesForeignNode()
    {
        var list = new LinkedList<Block>();
        var other = new LinkedList<Block>().AddLast(default(Block));
        long remove = CostOfFailure(() => list.Remove(other));
        long after = CostOfFailure(() => list.AddAfter(other, default(Block)));
        long before = CostOfFailure(() => list.AddBefore(other, default(Block)));
        if (remove < 0 || after < 0 || before < 0 || list.Count != 0) return false;
#if ZERO_DOTNET
        return true; // counted in whole blocks there
#else
        return after < remove + 256 && before < remove + 256; // a node is over 512
#endif
    }

    // The bytes allocated until the call failed, or -1 if it didn't.
    private static long CostOfFailure(Action call)
    {
        long start = GC.GetTotalAllocatedBytes();
        try
        {
            call();
            return -1;
        }
        catch (InvalidOperationException) { return GC.GetTotalAllocatedBytes() - start; }
    }

    public static int Main()
    {
        var heap = new PriorityQueue<int, int>();
        var set = new SortedSet<int>();
        var map = new SortedDictionary<int, int>();
        for (int i = 0; i < 101; i++)
        {
            int key = i * 47 % 101;
            heap.Enqueue(i, key);
            if (!set.Add(key) || set.Add(key)) return 1;
            map.Add(key, i);
        }
        int expected = 0;
        foreach (var item in map)
        {
            if (item.Key != expected++ || !heap.TryDequeue(out int n, out int priority) ||
                n != item.Value || priority != item.Key || !set.Remove(item.Key)) return 2;
        }
        if (expected != 101 || heap.Count != 0 || set.Count != 0) return 3;
        var list = new LinkedList<int>();
        var tail = list.AddLast(3);
        var head = list.AddFirst(1);
        var middle = list.AddBefore(tail, 2);
        if (middle.Previous != head || head.Next != middle || middle.Next != tail) return 4;
        list.Remove(middle);
        if (middle.List != null || tail.Previous != head || head.Next != tail) return 5;
        list.AddAfter(head, middle);
        int total = 0;
        foreach (int x in list) total = total * 10 + x;
        if (total != 123) return 6;
        set.UnionWith(new int[] { 1, 2, 3 });
        set.SymmetricExceptWith(new int[] { 1, 1, 4 });
        if (!set.SetEquals(new int[] { 4, 3, 2 })) return 7;
        var keys = map.Keys;
        map.Remove(0);
        if (keys.Count != 100 || keys.Contains(0)) return 8;
        if (!Edits()) return 9;
        if (!Views()) return 19;
        if (!Equal()) return 10;
        if (!Room()) return 11;
        if (!Compares()) return 12;
        if (!RefusesForeignNode()) return 13;
        Console.WriteLine("PASS ordered collections");
        return 0;
    }
}
