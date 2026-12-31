// Example: Generic ArenaList<T> and Dict<K,V> (lib/List.cs, lib/Dict.cs) in --stdlib:zero,
// and their versions for references: RefList<T>, StrDict<TValue> (string keys
// compared by text) and RefDict<TKey, TValue> (lib/RefList.cs, StrDict.cs, RefDict.cs).
// Build: ./build.sh Collections
//
// All of them take their memory from the Arena. ArenaList and Dict work with any
// unmanaged element type.

using System;
using System.Collections.Generic;

namespace CollectionsSample;

public struct Point
{
    public int X;
    public int Y;
}

// docs:descending
// A comparer as a struct: Sort is compiled for it; Compare is a direct call.
public struct Descending : IComparer<int>
{
    public int Compare(int a, int b) => b.CompareTo(a);
}
// docs:end

// docs:modulo
// A comparer with state: keys that leave the same remainder are one key.
public struct Modulo : IEqualityComparer<int>
{
    public int By;
    public bool Equals(int a, int b) => a % By == b % By;
    public int GetHashCode(int value) => value % By;
}
// docs:end

// The 500-key check's map and what it found, passed to Arena.Scratch by ref.
// A value on the heap (on .NET, the GC's), for StrDict's references.
public sealed class Box
{
    public int N;
}

public struct SquareWork
{
    public StrDict<long> Map;
    public int Removed;
    public int OddFound;
}

public static class Program
{
    struct Collisions : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => x == y;
        public int GetHashCode(int key) => -1;
    }

    static long AllocatedBytes()
    {
#if ZERO_DOTNET
        return GC.GetAllocatedBytesForCurrentThread();
#else
        return GC.GetTotalAllocatedBytes();
#endif
    }

    static void CheckChains()
    {
        Arena arena = Arena.Create(4096);
        if (!arena.IsCreated || Dict<int, int>.Create(arena, int.MaxValue).IsCreated ||
            StrDict<int>.Create(arena, int.MaxValue).IsCreated || arena.Used != 0)
            Environment.FailFast("Oversized dictionary consumed arena space");

        // Every key goes into one chain, even through two resizes.
        var map = Dict<int, int, Collisions>.Create(arena, 8);
        for (int i = 0; i < 32; i++)
            if (!map.TryAdd(i, i + 1))
                Environment.FailFast("Failed to insert colliding keys");
        for (int i = 0; i < 32; i++)
            if (!map.TryGet(i, out int value) || value != i + 1)
                Environment.FailFast("Rehash lost a colliding key");

        nuint used = arena.Used;
        long allocated = AllocatedBytes();
        if (!map.Set(0, 100) || map.TryAdd(0, -1) || !map.TryGet(0, out int updated) ||
            updated != 100 || map.ContainsKey(-1) || map.Count != 32)
            Environment.FailFast("Updating a full chain changed its keys");

        // Remove the head, an interior entry and the tail. Reusing the
        // tail slot first puts a low index in front of higher ones.
        if (!map.Remove(31) || !map.Remove(15) || !map.Remove(0) || map.Remove(15) ||
            !map.TryAdd(32, 33) || !map.TryAdd(33, 34) || !map.TryAdd(34, 35) || map.Count != 32)
            Environment.FailFast("Dictionary failed to reuse freed entries");
        for (int i = 0; i < 35; i++)
        {
            bool expected = i != 31 && i != 15 && i != 0;
            if (map.TryGet(i, out int value) != expected || (expected && value != i + 1))
                Environment.FailFast("Removal changed another key");
        }
        if (arena.Used != used || AllocatedBytes() != allocated)
            Environment.FailFast("Dictionary allocated during lookup, update or slot reuse");

        // These keys share their low three bits under the string hash.
        var text = StrDict<int>.Create(arena, 8);
        if (!text.Set("a", 1) || !text.Set("i", 2) || !text.Set("q", 3) ||
            !text.Remove("i") || !text.Set("y", 4))
            Environment.FailFast("String dictionary failed to reuse a slot");
        used = arena.Used;
        if (!text.Set("q", 5) || text.ContainsKey("i") || text.Count != 3 ||
            !text.TryGet("a", out int a) || a != 1 || !text.TryGet("q", out int q) || q != 5 ||
            !text.TryGet("y", out int y) || y != 4 || arena.Used != used)
            Environment.FailFast("String dictionary lost a key or copied an existing key");
        unsafe { arena.Destroy(); } // SAFETY: neither map is used again.
    }

    // The order foreach gives after adds and removes: .NET's Dictionary and
    // HashSet give these same lines (an add after a Remove takes its place).
    static void PrintOrder()
    {
        Arena order = Arena.Create(4096);
        Dict<int, int> map = Dict<int, int>.Create(order, 8);
        ArenaHashSet<int> set = ArenaHashSet<int>.Create(order, 8);
        StrDict<int> named = StrDict<int>.Create(order, 8);
        Span<char> name = stackalloc char[4];
        foreach (int k in (ReadOnlySpan<int>)[5, 3, 9, 1])
        {
            map.Set(k, k * 10);
            set.Add(k);
            named.Set(Name(k, name), k);
        }
        map.Remove(3);
        set.Remove(3);
        named.Remove("3");
        map.Set(7, 70);
        set.Add(7);
        named.Set("7", 7);
        foreach (int k in (ReadOnlySpan<int>)[5, 9])
        {
            map.Remove(k);
            set.Remove(k);
            named.Remove(Name(k, name));
        }
        foreach (int k in (ReadOnlySpan<int>)[2, 4, 6])
        {
            map.Set(k, k * 10);
            set.Add(k);
            named.Set(Name(k, name), k);
        }
        map.Set(1, 11);
        named.Set("1", 11);
        for (int k = 100; k < 140; k++) // past the first capacity: the table grows
        {
            map.Set(k, k);
            set.Add(k);
        }

        Console.Write("Dict order:");
        int shown = 0;
        foreach (var pair in map)
        {
            if (shown++ < 12)
                Console.Write($" {pair.Key}={pair.Value}");
        }
        Console.WriteLine();
        Console.Write("ArenaHashSet order:");
        shown = 0;
        foreach (int item in set)
        {
            if (shown++ < 12)
                Console.Write($" {item}");
        }
        Console.WriteLine();
        Console.Write("StrDict order:");
        foreach (var pair in named)
            Console.Write($" {pair.Key}={pair.Value}");
        Console.WriteLine();

        // A query made before a Clear reads only what was added since: the
        // entries it would have read are gone.
        var before = map.AsQuery();
        map.Clear();
        map.Set(8, 80);
        int seen = 0;
        foreach (var pair in before)
            seen++;
        Console.WriteLine($"A query from before a Clear sees {seen} item, as many as the map holds: {map.Count}");

        // A query made before an add reads the new item too, and its Count
        // agrees with its foreach, as a query over a .NET Dictionary.
        var pairs = map.AsQuery();
        var items = set.AsQuery();
        var names = named.AsQuery();
        var keys = map.Keys.AsQuery();
        map.Set(9, 90);
        set.Add(9);
        named.Set("9", 9);
        int read = 0;
        foreach (var pair in pairs)
            read++;
        foreach (int item in items)
            read++;
        foreach (var pair in names)
            read++;
        foreach (int key in keys)
            read++;
        int counted = pairs.Count() + items.Count() + names.Count() + keys.Count();
        int filtered = pairs.Where(static _ => true).Count() + items.Where(static _ => true).Count()
            + names.Where(static _ => true).Count() + keys.Where(static _ => true).Count();
        Console.WriteLine($"Queries made before an add: foreach reads {read}, Count says {counted}, Where-Count {filtered}");
        unsafe { order.Destroy(); } // SAFETY: nothing from it is used after this.
    }

    static ReadOnlySpan<char> Name(int k, Span<char> buffer)
    {
        k.TryFormat(buffer, out int written);
        return buffer.Slice(0, written);
    }

    public static int Main()
    {
        // The destination can have a more specific element type.
        object[] strings = new string[2];
        new System.Collections.ObjectModel.Collection<object> { "copied" }.CopyTo(strings, 1);
        if (strings[0] != null || (string)strings[1] != "copied") return 99;

        Arena arena = Arena.Create(64 * 1024);
        if (!arena.IsCreated)
            return 1;

        Console.WriteLine("=== Collections Demo ===");
        Console.WriteLine();

        Console.WriteLine("--- ArenaList<int> ---");
        var numbers = ArenaList<int>.Create(arena, 0); // capacity is clamped to a minimum of 4
        for (int i = 1; i <= 10; i++)
            numbers.Add(i * 10);
        Console.WriteLine($"Count: {numbers.Count} | Capacity: {numbers.Capacity}");
        PrintList(numbers);

        numbers.RemoveAt(5);
        Console.WriteLine("After RemoveAt(5):");
        PrintList(numbers);

        // ArenaList is a handle: the callee's Adds are visible to the caller.
        AddMore(numbers, 3);
        Console.WriteLine($"After AddMore(numbers, 3) in another method, Count: {numbers.Count}");

        ArenaList<int> notCreated = default;
        Console.Write("Add on default(List) returns ");
        Console.Write(notCreated.Add(1));
        Console.WriteLine();
        Console.WriteLine();

        Console.WriteLine("--- ArenaList AddRange ---");
        var ranged = ArenaList<int>.Create(arena, 4);
        ranged.Add(1);
        int* first = ranged.GetPtr(0);
        nuint usedBeforeGrowth = arena.Used;
        bool grew = ranged.AddRange(stackalloc int[] { 2, 3, 4, 5, 6 });
        // With a guard per allocation each buffer has to move.
        bool guarded = Arena.PageProtection is PageProtection.Overruns or PageProtection.Underruns;
        if (!grew || ranged.Capacity != 8 || (!guarded &&
            (ranged.GetPtr(0) != first || arena.Used != usedBeforeGrowth + 4 * sizeof(int))))
            Environment.FailFast("ArenaList failed to extend its last buffer");
        Console.WriteLine($"AddRange grows to fit: {grew}, Count {ranged.Count}, last {ranged.Get(5)}");
        arena.Alloc<int>(); // so the next growth can't extend the buffer in place
        Span<int> own;
        unsafe { own = ranged.AsSpan(); } // SAFETY: growing leaves the old buffer allocated.
        first = ranged.GetPtr(0);
        bool doubled = ranged.AddRange(own);
        if (!doubled || ranged.Count != 12 || ranged.Capacity != 16 || ranged.GetPtr(0) == first)
            Environment.FailFast("ArenaList failed to move its buffer");
        for (int i = 0; i < ranged.Count; i++)
            if (ranged.Get(i) != 1 + i % 6)
                Environment.FailFast("ArenaList lost an item during self-append");
        Console.WriteLine($"AddRange of its own items: {doubled}, Count {ranged.Count}, [6] {ranged.Get(6)}, [11] {ranged.Get(11)}");
        Console.WriteLine($"AddRange of nothing: {ranged.AddRange(default)}, Count {ranged.Count}");
        Console.WriteLine($"AddRange on default(List): {notCreated.AddRange(stackalloc int[] { 1 })}");
        Arena capped = Arena.Create(64, maxCapacity: 64);
        var full = ArenaList<int>.Create(capped, 4);
        usedBeforeGrowth = capped.Used;
        if (!full.Add(1) || !full.AddRange(stackalloc int[] { 2, 3, 4 }) ||
            full.Count != 4 || full.Capacity != 4 || capped.Used != usedBeforeGrowth)
            Environment.FailFast("ArenaList allocated while filling its existing buffer");
        Span<int> tooMany = stackalloc int[20];
        first = full.GetPtr(0);
        if (full.AddRange(tooMany) || full.Count != 4 || full.Capacity != 4 ||
            full.GetPtr(0) != first || capped.Used != usedBeforeGrowth)
            Environment.FailFast("ArenaList changed its buffer after failed growth");
        for (int i = 0; i < full.Count; i++)
            if (full.Get(i) != i + 1)
                Environment.FailFast("ArenaList lost an item after failed growth");
        full.Clear();
        bool added = full.AddRange(tooMany);
        if (!full.IsCreated || added || full.Count != 0 || full.Capacity != 4 || capped.Used != usedBeforeGrowth)
            Environment.FailFast("ArenaList changed after failed growth");
        Console.WriteLine($"AddRange past a full arena: {added}, Count {full.Count}");
        unsafe { capped.Destroy(); } // SAFETY: full is no longer used.
        Console.WriteLine();

        Console.WriteLine("--- ArenaList<Point> ---");
        var points = ArenaList<Point>.Create(arena);
        points.Add(new Point { X = 1, Y = 2 });
        points.Add(new Point { X = 10, Y = 20 });
        points.Add(new Point { X = 100, Y = 200 });
        for (int i = 0; i < points.Count; i++)
        {
            Point p = points.Get(i);
            Console.Write("[");
            Console.Write(i);
            Console.Write("] (");
            Console.Write(p.X);
            Console.Write(", ");
            Console.Write(p.Y);
            Console.WriteLine(")");
        }
        Console.WriteLine();

        Console.WriteLine("--- Dict<int, int> ---");
        // docs:dict
        var scores = Dict<int, int>.Create(arena);
        scores.Set(1, 100);
        scores.Set(2, 250);
        scores.Set(3, 175);
        scores.Set(-42, 999);
        // docs:end
        Console.WriteLine($"Count: {scores.Count}");

        // docs:dict-lookup
        if (scores.TryGet(2, out int value))
            Console.WriteLine($"scores[2] = {value}");
        if (scores.TryGet(-42, out value))
            Console.WriteLine($"scores[-42] = {value}");
        if (!scores.TryGet(99, out value))
            Console.WriteLine("scores[99] not found");
        // docs:end

        // Growth: 1000 inserts into a map created with capacity 8.
        var squares = Dict<int, long>.Create(arena, 8);
        for (int i = 0; i < 1000; i++)
            squares.Set(i, (long)i * i);
        int found = 0;
        for (int i = 0; i < 1000; i++)
        {
            if (squares.TryGet(i, out long sq) && sq == (long)i * i)
                found++;
        }
        Console.WriteLine($"1000 inserts after growth, found: {found}");

        Dict<int, int> notCreatedMap = default;
        Console.Write("Lookup in default(Dict) misses instead of crashing: ");
        Console.Write(!notCreatedMap.ContainsKey(1));
        Console.WriteLine();
        Console.WriteLine();

        Console.WriteLine("--- Dict<Point, int> ---");
        var pointIds = Dict<Point, int>.Create(arena);
        pointIds.Set(new Point { X = 0, Y = 0 }, 1);
        pointIds.Set(new Point { X = 10, Y = 10 }, 2);
        pointIds.Set(new Point { X = 5, Y = 5 }, 3);
        if (pointIds.TryGet(new Point { X = 10, Y = 10 }, out value))
            Console.WriteLine($"ID for (10, 10): {value}");

        Console.WriteLine();

        Console.WriteLine("--- Sort, Remove, foreach ---");
        var unsorted = ArenaList<int>.Create(arena);
        int[] values = { 42, 7, 19, 3, 88, 7, 61 };
        foreach (int v in values)
            unsorted.Add(v);
        unsorted.Sort(&Ascending); // any comparison: pass a static method's address
        Console.Write("Ascending:  ");
        PrintList(unsorted);
        unsorted.Sort(&ByLastDigit);
        Console.Write("By last digit, then value: ");
        PrintList(unsorted);
        // docs:sort-comparers
        unsorted.Sort();                  // by int's IComparable<int>
        Console.Write("Sort():     ");
        PrintList(unsorted);
        unsorted.Sort(new Descending());  // by a struct: an IComparer<int>
        Console.Write("Descending: ");
        PrintList(unsorted);

        Span<int> span = values;          // spans sort in place too
        span.Sort();
        Console.WriteLine($"BinarySearch(19): {span.BinarySearch(19)}, "
            + $"(20) would go at {~span.BinarySearch(20)}");
        // docs:end
        span.Reverse();
        Console.WriteLine($"Reversed: {span[0]} ... {span[^1]}");
        span.Sort((a, b) => a % 10 - b % 10);
        Console.WriteLine($"By a lambda, last digit first: {span[0]}, then {span[1]}");

        Console.WriteLine($"Remove(3): {scores.Remove(3)}, again: {scores.Remove(3)}, Count: {scores.Count}");
        long total = 0;
        int pairs = 0;
        foreach (var pair in scores) // in the order they were added, as on .NET
        {
            total += pair.Value;
            pairs++;
        }
        Console.WriteLine($"foreach over scores: {pairs} pairs, values sum to {total}");
        for (int i = 0; i < 1000; i += 2)
            squares.Remove(i);
        int odd = 0;
        foreach (var pair in squares)
        {
            if (pair.Key % 2 == 1 && pair.Value == (long)pair.Key * pair.Key)
                odd++;
        }
        Console.WriteLine($"After removing the 500 even keys: Count {squares.Count}, odd keys intact: {odd}");
        CheckChains();
        PrintOrder();
        Console.WriteLine();

        // A separate arena, so the byte count printed at the end stays the same.
        Arena more = Arena.Create(64 * 1024);

        Console.WriteLine("--- Dict with a comparer ---");
        // docs:dict-comparer
        // As in .NET, 0.0 and -0.0 are one key; by raw bytes, they're two.
        var byValue = Dict<double, int>.Create(more);
        var byBytes =
            Dict<double, int, ByteEqualityComparer<double>>.Create(more);
        byBytes.Set(0.0, 1);
        byBytes.Set(-0.0, 2);
        byValue.Set(0.0, 1);
        byValue.Set(-0.0, 2);
        Console.WriteLine($"By bytes: {byBytes.Count} keys; by value: {byValue.Count}");

        var lastDigit =
            Dict<int, int, Modulo>.Create(more, comparer: new Modulo { By = 10 });
        lastDigit.Set(13, 1);
        lastDigit.Set(23, 2);  // the same key as 13
        lastDigit.TryGet(3, out int atThree);
        Console.WriteLine($"Modulo 10: {lastDigit.Count} key, [3] = {atThree}");
        // docs:end
        Console.WriteLine($"TryAdd: {lastDigit.TryAdd(4, 9)}, again: {lastDigit.TryAdd(14, 9)}");
        // Point implements nothing: compared by its bytes, without boxing.
        long allocated = GC.GetTotalAllocatedBytes();
        int hits = 0;
        for (int i = 0; i < 100; i++)
            if (pointIds.TryGet(new Point { X = 10, Y = 10 }, out _))
                hits++;
        Console.WriteLine($"100 lookups by a struct key: {hits} found, {GC.GetTotalAllocatedBytes() - allocated} bytes allocated");
        Console.WriteLine();

        Console.WriteLine("--- ArenaHashSet<int> ---");
        // docs:hashset
        var seen = ArenaHashSet<int>.Create(more);
        int duplicates = 0;
        foreach (int id in new[] { 3, 1, 4, 1, 5, 9, 2, 6, 5, 3, 5 })
        {
            if (!seen.Add(id))
                duplicates++;
        }
        Console.WriteLine($"{seen.Count} distinct, {duplicates} duplicates");

        var odds = ArenaHashSet<int>.Create(more);
        for (int i = 1; i < 10; i += 2)
            odds.Add(i);
        var both = seen.Clone(more);
        both.IntersectWith(odds);      // in seen and odds: 1, 3, 5, 9
        var evens = seen.Clone(more);
        evens.ExceptWith(odds);        // in seen, not odds: 2, 4, 6
        // docs:end
        Console.WriteLine($"Intersect: {both.Count} items summing to {Sum(both)}; except: {evens.Count} summing to {Sum(evens)}");
        odds.UnionWith(seen);
        Console.WriteLine($"Union: {odds.Count} items summing to {Sum(odds)}");
        var thousand = ArenaHashSet<int>.Create(more);
        var everyThird = ArenaHashSet<int>.Create(more);
        for (int i = 0; i < 1000; i++)
        {
            thousand.Add(i);
            if (i % 3 == 0)
                everyThird.Add(i);
        }
        thousand.IntersectWith(everyThird);
        int multiples = 0;
        foreach (int item in thousand)
            if (item % 3 == 0)
                multiples++;
        Console.WriteLine($"1000 intersected with every third: {thousand.Count} left, multiples of 3: {multiples}");
        evens.ExceptWith(evens);
        Console.WriteLine($"ExceptWith itself: {evens.Count}");
        Console.WriteLine();

        Console.WriteLine("--- Queue, Stack, PriorityQueue ---");
        // docs:queue
        var queue = ArenaQueue<int>.Create(more);
        for (int i = 1; i <= 40; i++)
            queue.Enqueue(i);
        int expected = 1;
        bool inOrder = true;
        for (int i = 0; i < 30; i++)   // past half: the rest move to the front
        {
            queue.TryDequeue(out int item);
            inOrder &= item == expected++;
        }
        for (int i = 41; i <= 50; i++)
            queue.Enqueue(i);
        queue.TryPeek(out int front);
        while (queue.TryDequeue(out int item))
            inOrder &= item == expected++;
        // docs:end
        Console.WriteLine($"Queue: front was {front}, 50 out in order: {inOrder && expected == 51}, empty: {!queue.TryDequeue(out _)}");

        var stack = ArenaStack<int>.Create(more);
        for (int i = 1; i <= 5; i++)
            stack.Push(i);
        Console.Write("Stack, top first:");
        foreach (int item in stack)
            Console.Write($" {item}");
        stack.TryPop(out int top);
        stack.TryPeek(out int next);
        Console.WriteLine($"; popped {top}, then {next} on top");

        // docs:priority-queue
        var tasks = ArenaPriorityQueue<char, int>.Create(more);
        tasks.Enqueue('c', 3);
        tasks.Enqueue('a', 1);
        tasks.Enqueue('d', 4);
        tasks.Enqueue('b', 2);
        Console.Write("By priority:");
        while (tasks.TryDequeue(out char task, out int priority))
            Console.Write($" {task}{priority}");
        Console.WriteLine();
        // docs:end

        var largestFirst =
            ArenaPriorityQueue<int, int, Descending>.Create(more);
        uint seed = 12345;
        for (int i = 0; i < 200; i++)
        {
            seed = seed * 1664525 + 1013904223;
            int priority = (int)(seed >> 16) % 1000;
            largestFirst.Enqueue(i, priority);
        }
        int previous = int.MaxValue, dequeued = 0;
        bool descending = true;
        while (largestFirst.TryDequeue(out _, out int priority))
        {
            descending &= priority <= previous;
            previous = priority;
            dequeued++;
        }
        Console.WriteLine($"200 random priorities, largest first: {descending && dequeued == 200}");
        Console.WriteLine();

        // Collections are handles, so `var b = a` shares contents. Clone makes a
        // real copy, in any arena: here one that outlives the original's.
        // ArenaList<T> takes only unmanaged types; RefList<T> holds references.
        Console.WriteLine("--- RefList<string> ---");
        var names = RefList<string?>.Create(arena, 0);
        string[] words = { "delta", "alpha", "charlie", "bravo" };
        foreach (string word in words)
            names.Add(Str.Format(arena, $"{word}:{word.Length}")); // strings built in the arena
        names.Add(null);
        names.Sort(&ByName);
        Console.Write("Sorted (null first): ");
        PrintNames(names);
        names.RemoveAt(0);
        names.Set(0, "ALPHA");
        Console.Write("RemoveAt(0), Set(0): ");
        PrintNames(names);
        var codes = RefList<string?>.Create(arena, 0);
        codes.Add("b");
        codes.Add("C");
        codes.Add("a");
        codes.Sort(); // string's CompareTo: by UTF-16 code unit, so "C" first
        Console.Write("Sort(): ");
        PrintNames(codes);
        RefList<string> noNames = default;
        Console.WriteLine($"default(RefList): Count {noNames.Count}, Add returns {noNames.Add("x")}");
        Console.WriteLine();

        // Keys compared by their text; each new key is copied into the map.
        Console.WriteLine("--- StrDict ---");
        var counts = StrDict<int>.Create(arena, 0);
        Span<char> wordBuffer = stackalloc char[8]; // every word is read into this buffer
        // docs:word-counts
        const string sentence = "the cat and the hat and the bat";
        foreach (Range r in sentence.AsSpan().Split(' ')) // no allocation
        {
            ReadOnlySpan<char> w = sentence.AsSpan()[r];
            for (int i = 0; i < w.Length; i++)
                wordBuffer[i] = w[i];
            ReadOnlySpan<char> key = wordBuffer.Slice(0, w.Length);
            counts.TryGet(key, out int n);
            counts.Set(key, n + 1);
        }
        // docs:end
        Console.WriteLine($"Word counts: {counts.Count} distinct, the = {Count(counts, "the")}, and = {Count(counts, "and")}, bat = {Count(counts, "bat")}, dog = {Count(counts, "dog")}");

        // Keys formatted into scratch text, cleared for each one: the map
        // copies each new key into its own arena.
        var squareWork = new SquareWork { Map = StrDict<long>.Create(arena, 0) };
        Arena.Scratch(ref squareWork, static (scoped ScratchScope scratch, scoped ref SquareWork work) =>
        {
            ScratchText key = scratch.Text();
            for (int i = 0; i < 500; i++)
            {
                key.Clear();
                key.Append($"key{i}");
                work.Map.Set(key.AsSpan(), (long)i * i);
            }
            for (int i = 0; i < 500; i += 2)
            {
                key.Clear();
                key.Append($"key{i}");
                if (work.Map.Remove(key.AsSpan()))
                    work.Removed++;
            }
            for (int i = 1; i < 500; i += 2)
            {
                key.Clear();
                key.Append($"key{i}");
                if (work.Map.TryGet(key.AsSpan(), out long square) && square == (long)i * i)
                    work.OddFound++;
            }
        });
        StrDict<long> squareMap = squareWork.Map;
        int removed = squareWork.Removed;
        int oddFound = squareWork.OddFound;
        long squareSum = 0;
        int squarePairs = 0;
        foreach (var pair in squareMap)
        {
            squareSum += pair.Value;
            squarePairs++;
        }
        Console.WriteLine($"500 keys, {removed} even ones removed: Count {squareMap.Count}, odd keys intact: {oddFound}, foreach: {squarePairs} pairs summing to {squareSum}");
        Console.WriteLine($"key0 gone: {!squareMap.ContainsKey("key0")}, key499 = {(squareMap.TryGet("key499", out long last) ? last : -1)}");

        // docs:labels
        var labels = StrDict<string>.Create(arena); // values can be references too
        labels.Set("ok", "fine");
        labels.Set("ok", Str.Format(arena, $"fine x{2}")!);
        // docs:end
        Console.WriteLine($"StrDict<string>: ok = {(labels.TryGet("ok", out string? label) ? label : "missing")}, Count {labels.Count}");
        // Values made with new (on .NET in the GC's heap, which moves and
        // frees what it sees nothing refer to): the map must keep them, across
        // growing, removing, cloning and collections.
        Arena boxArena = Arena.Create(16384); // its boxArena: Arena used below stays
        var boxes = StrDict<Box>.Create(boxArena, 8);
        var texts = StrDict<string>.Create(boxArena, 8);
        for (int i = 0; i < 60; i++)
        {
            boxes.Set(Str.Format(boxArena, $"b{i}"), new Box { N = i });
            texts.Set(Str.Format(boxArena, $"n{i}"), (i * 7).ToString());
        }
        for (int i = 0; i < 60; i += 3)
        {
            boxes.Remove(Str.Format(boxArena, $"b{i}"));
            texts.Remove(Str.Format(boxArena, $"n{i}"));
        }
#if ZERO_DOTNET
        for (int round = 0; round < 3; round++)
        {
            for (int i = 0; i < 2000; i++)
                _ = new byte[100];
            GC.Collect(2, GCCollectionMode.Forced, true, true);
        }
#endif
        StrDict<Box> boxCopy = boxes.Clone(boxArena);
        long boxSum = 0, textSum = 0;
        int boxesRight = 0;
        for (int i = 0; i < 60; i++)
        {
            if (boxes.TryGet(Str.Format(boxArena, $"b{i}"), out Box? box) && box.N == i)
                boxesRight++;
            if (texts.TryGet(Str.Format(boxArena, $"n{i}"), out string? text))
                textSum += long.Parse(text);
        }
        foreach (var pair in boxCopy)
            boxSum += pair.Value.N;
        Console.WriteLine($"StrDict<Box> and <string> of new values: {boxesRight} boxes found, clone sums {boxSum}, texts sum {textSum}");
        if (boxesRight != 40 || boxSum != 1200 || textSum != 8400)
            return 1; // also for the runs that check only the exit code
        unsafe { boxArena.Destroy(); } // SAFETY: nothing from it is used after this
        StrDict<int> noCounts = default;
        Console.WriteLine($"default(StrDict): Count {noCounts.Count}, Set returns {noCounts.Set("x", 1)}, found: {noCounts.ContainsKey("x")}");
        Console.WriteLine();

        // Unmanaged keys, reference values.
        Console.WriteLine("--- RefDict<int, string> ---");
        // docs:refdict
        var byId = RefDict<int, string?>.Create(arena);
        byId.Set(7, "seven");
        byId.Set(3, Str.Format(arena, $"three is {3}"));
        byId.Set(9, null);
        // docs:end
        bool nineFound = byId.TryGet(9, out string? nine);
        bool fourFound = byId.TryGet(4, out string? four);
        Console.WriteLine($"3 = {(byId.TryGet(3, out string? three) ? three : "missing")}, 9 found: {nineFound} and null: {nine is null}, 4 found: {fourFound} and null: {four is null}");
        Console.WriteLine($"Remove(7): {byId.Remove(7)}, again: {byId.Remove(7)}, Count: {byId.Count}");
        int ids = 0;
        foreach (var pair in byId)
            ids += pair.Key;
        Console.WriteLine($"foreach: keys sum to {ids}");
        Console.WriteLine();

        Console.WriteLine("--- Clone ---");
        // docs:clone
        Arena keep = Arena.Create(4096);
        StrDict<int> countsCopy = counts.Clone(keep); // keys are copied into keep too
        ArenaList<int> snapshot = numbers.Clone(keep);
        Dict<int, int> scoresCopy = scores.Clone(keep);
        // docs:end
        numbers.Set(0, -1);
        scores.Set(2, 0);
        Console.WriteLine($"Original changed: numbers[0] = {numbers.Get(0)}, scores[2] = {(scores.TryGet(2, out value) ? value : -1)}");
        Console.WriteLine($"Clones unchanged: snapshot[0] = {snapshot.Get(0)}, scoresCopy[2] = {(scoresCopy.TryGet(2, out value) ? value : -1)}");
        Console.WriteLine($"Clone capacity fits its {snapshot.Count} items: {snapshot.Capacity}");
        Console.Write("Clone of default(List) is not created: ");
        Console.Write(!notCreated.Clone(keep).IsCreated);
        Console.WriteLine();

        Console.WriteLine();
        Console.WriteLine($"Arena used: {(long)arena.Used} bytes");

        unsafe { arena.Destroy(); } // SAFETY: only the clones, which live in `keep`, are used after this.

        snapshot.Add(1234); // the clone grows in its own arena
        countsCopy.Set("dog", 1);
        Console.WriteLine($"StrDict clone, keys copied: the = {Count(countsCopy, "the")}, dog = {Count(countsCopy, "dog")}, Count {countsCopy.Count}");
        Console.WriteLine($"After destroying the first arena, clones still work: {snapshot.Count} items, last = {snapshot.Get(snapshot.Count - 1)}, scoresCopy[-42] = {(scoresCopy.TryGet(-42, out value) ? value : -1)}");
        unsafe { keep.Destroy(); } // SAFETY: the clones are not used after this.
        Console.WriteLine("Done!");
        return 0;
    }

    static void AddMore(ArenaList<int> list, int n)
    {
        for (int i = 0; i < n; i++)
            list.Add(1000 + i);
    }

    static int Ascending(int a, int b) => a < b ? -1 : a > b ? 1 : 0;

    static int ByLastDigit(int a, int b) => a % 10 != b % 10 ? a % 10 - b % 10 : Ascending(a, b);

    static int ByName(string? a, string? b) => Str.Compare(a, b);

    static int Sum(ArenaHashSet<int> set)
    {
        int total = 0;
        foreach (int item in set)
            total += item;
        return total;
    }

    static int Count(StrDict<int> counts, string word) => counts.TryGet(word, out int n) ? n : 0;

    static void PrintNames(RefList<string?> names)
    {
        Console.Write("[");
        bool first = true;
        foreach (string? name in names)
        {
            if (!first)
                Console.Write(", ");
            Console.Write(name is null ? "null" : name);
            first = false;
        }
        Console.WriteLine($"] ({names.Count} items)");
    }

    static void PrintList(ArenaList<int> list)
    {
        Console.Write("[");
        for (int i = 0; i < list.Count; i++)
        {
            if (i > 0)
                Console.Write(", ");
            Console.Write(list.Get(i));
        }
        Console.WriteLine("]");
    }
}
