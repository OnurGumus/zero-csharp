// Example: queries over the arena collections (lib/Seq.cs, lib/SeqParallel.cs):
// AsQuery, Where, Select and AsParallel over ArenaList, ArenaQueue, ArenaStack,
// ArenaPriorityQueue, ArenaLinkedList, Dict and StrDict (and their Keys and
// Values), ArenaHashSet, Pool (and its Handles) and RefList. Queries.cs has the
// operators themselves, over spans and .NET's collections. Exit code = number
// of failed checks.
// Build: ./build.sh CollectionQueries

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CollectionQueriesSample;

// Largest first, for an ArenaPriorityQueue with its own order.
struct Descending : System.Collections.Generic.IComparer<int>
{
    public readonly int Compare(int x, int y) => y.CompareTo(x);
}

// A struct test, as in Queries: its Invoke goes inside the query's loop.
public struct Above : ISeqPredicate<int>
{
    public int Limit;
    public bool Invoke(int x) => x > Limit;
}

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    static void Section(string section)
    {
        Console.WriteLine($"{(s_sectionFailures == 0 ? "PASS" : "FAIL")} {section} ({s_sectionChecks} checks)");
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_failures++;
            s_sectionFailures++;
            Console.WriteLine($"  failed: {name}");
        }
    }

    // Keeps the compiler from computing a value at build time.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int Opaque(int value) => value;

    static long TableQueries(Dict<int, int> scores, ArenaHashSet<int> picked)
        => scores.Where(static p => p.Key > 2).Select(static p => (long)p.Value).Sum() + picked.AsQuery().Max();

    static long LineQueries(ArenaQueue<int> line, ArenaStack<int> pile)
        => line.Where(static x => x > 2).Select(static x => (long)x).Sum() + pile.AsQuery().Max();

    public static int Main()
    {
        int threshold = Opaque(4);
        int[] six = { 1, 2, 3, 4, 5, 6 };
        ArenaList<int> sixList = ArenaList<int>.Create(Arena.Create(256));
        foreach (int x in six)
            sixList.Add(x);

        // A Dict and an ArenaHashSet are read slot by slot, as their foreach
        // reads them; Count is theirs, without reading the slots.
        Arena tables = Arena.Create(4096);
        Dict<int, int> scores = Dict<int, int>.Create(tables);
        ArenaHashSet<int> picked = ArenaHashSet<int>.Create(tables);
        foreach (int x in six)
        {
            scores.Set(x, x * 10);
            picked.Add(x);
        }
        int inForeachOrder = 0;
        foreach (Dict<int, int>.Pair pair in scores)
            inForeachOrder = inForeachOrder * 10 + pair.Key;
        int inQueryOrder = 0;
        foreach (Dict<int, int>.Pair pair in scores.AsQuery())
            inQueryOrder = inQueryOrder * 10 + pair.Key;
        Check("Dict AsQuery in foreach order", inQueryOrder == inForeachOrder && scores.AsQuery().Count() == 6);
        Check("Dict Where, Select, Sum", scores.Where(static p => p.Key > 3).Select(static p => p.Value).Sum() == 150
            && scores.Where(threshold, static (t, p) => p.Key > t).Count() == 2
            && scores.Select(2, static (k, p) => p.Key * k).Sum() == 42
            && scores.AsQuery().Skip(Opaque(4)).Count() == 2);
        int scoreKeys = 0, scoreKeysForeach = 0, scoreValues = 0, scoreValuesForeach = 0;
        foreach (int k in scores.Keys)
            scoreKeysForeach = scoreKeysForeach * 10 + k;
        foreach (int k in scores.Keys.AsQuery())
            scoreKeys = scoreKeys * 10 + k;
        foreach (int value in scores.Values)
            scoreValuesForeach = scoreValuesForeach * 100 + value;
        foreach (int value in scores.Values.AsQuery())
            scoreValues = scoreValues * 100 + value;
        Check("Dict Keys and Values", scoreKeys == scoreKeysForeach && scoreValues == scoreValuesForeach
            && scores.Keys.Count == 6 && scores.Values.Count == 6
            && scores.Keys.Where(static k => k > 4).Sum() == 11 && scores.Values.Select(static v => v / 10).Max() == 6
            && scores.Keys.Where(threshold, static (t, k) => k > t).Count() == 2 && scores.Values.Select(2, static (k, v) => v * k).Min() == 20
            && scores.Keys.Where(new Above { Limit = threshold }).Count() == 2 && default(Dict<int, int>).Values.AsQuery().Count() == 0);
        Check("ArenaHashSet Where, Select, Min", picked.Where(new Above { Limit = threshold }).Count() == 2
            && picked.Select(static x => -x).Min() == -6 && picked.AsQuery().Count() == 6 && picked.Where(static x => x > 9).Count() == 0);
        var scoresByBytes = Dict<int, int, ByteEqualityComparer<int>>.Create(tables);
        scoresByBytes.Set(3, 30);
        var pickedByBytes = ArenaHashSet<int, ByteEqualityComparer<int>>.Create(tables);
        pickedByBytes.Add(4);
        Check("Dict and ArenaHashSet with a comparer, and not created",
            scoresByBytes.Keys.AsQuery().Max() == 3 && scoresByBytes.Values.AsQuery().Sum() == 30 &&
            scoresByBytes.Select(static p => p.Value).Sum() == 30 && pickedByBytes.AsQuery().Max() == 4
            && default(Dict<int, int>).AsQuery().Count() == 0 && !default(ArenaHashSet<int>).AsQuery().TryFirst(out _));
        int fromPicked = 0;
        foreach (int x in from item in picked where item > 3 select item * 2)
            fromPicked += x;
        Check("ArenaHashSet in query syntax", fromPicked == 8 + 10 + 12);
        long tableChecksum = TableQueries(scores, picked); // allocates the lambdas
        long beforeTables = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 1000; i++)
            tableChecksum += TableQueries(scores, picked);
        Check("Dict and ArenaHashSet queries allocate nothing", GC.GetTotalAllocatedBytes() == beforeTables
            && tableChecksum == 1001 * TableQueries(scores, picked));
        // An ArenaQueue (oldest first) and an ArenaStack (newest first), in
        // their foreach order.
        ArenaQueue<int> line = ArenaQueue<int>.Create(tables);
        ArenaStack<int> pile = ArenaStack<int>.Create(tables);
        line.Enqueue(100); // dequeued below: the queue starts past it
        foreach (int x in six)
        {
            line.Enqueue(x);
            pile.Push(x);
        }
        line.TryDequeue(out _);
        int queueOrder = 0, stackOrder = 0;
        foreach (int x in line.AsQuery())
            queueOrder = queueOrder * 10 + x;
        foreach (int x in pile.AsQuery())
            stackOrder = stackOrder * 10 + x;
        Check("ArenaQueue oldest first, ArenaStack newest first", queueOrder == 123456 && stackOrder == 654321);
        Check("ArenaQueue and ArenaStack counts, Skip, Sum, Min, Max", line.AsQuery().Count() == 6 && pile.AsQuery().Skip(Opaque(4)).Count() == 2
            && line.AsQuery().Skip(4).TryFirst(out int fifthInLine) && fifthInLine == 5
            && pile.AsQuery().Skip(4).TryFirst(out int fifthInPile) && fifthInPile == 2
            && line.AsQuery().Sum() == 21 && line.AsQuery().Min() == 1 && pile.AsQuery().Max() == 6);
        Check("ArenaQueue and ArenaStack Where, Select", line.Where(static x => x % 2 == 0).Select(static x => x * x).Sum() == 4 + 16 + 36
            && pile.Where(threshold, static (t, x) => x > t).Count() == 2 && pile.Select(3, static (k, x) => x * k).Sum() == 63
            && line.Where(new Above { Limit = threshold }).Count() == 2
            && default(ArenaQueue<int>).AsQuery().Count() == 0 && !default(ArenaStack<int>).AsQuery().TryFirst(out _));
        // An ArenaPriorityQueue's elements with their priorities, in heap
        // order (.NET's UnorderedItems): the root, the smallest, first.
        var jobs = ArenaPriorityQueue<int, int>.Create(tables);
        var urgentFirst = ArenaPriorityQueue<int, int, Descending>.Create(tables);
        foreach (int x in six)
        {
            jobs.Enqueue(x, 10 - x);
            urgentFirst.Enqueue(x, x);
        }
        Check("ArenaPriorityQueue AsQuery", jobs.AsQuery().Count() == 6
            && jobs.AsQuery().Select(static j => j.Element).Sum() == 21
            && jobs.AsQuery().Where(static j => j.Priority < 6).Count() == 2
            && jobs.AsQuery().TryFirst(out var root) && root.Element == 6 && root.Priority == 4
            && urgentFirst.AsQuery().TryFirst(out var mostUrgent) && mostUrgent.Priority == 6
            && default(ArenaPriorityQueue<int, int>).AsQuery().Count() == 0);
        Check("ArenaPriorityQueue Where and Select", jobs.Where(static j => j.Priority < 6).Select(static j => j.Element).Sum() == 5 + 6
            && jobs.Where(threshold, static (t, j) => j.Element > t).Count() == 2
            && urgentFirst.Select(10, static (k, j) => j.Element * k).Sum() == 210
            && jobs.Select(static j => j.Priority).Min() == 4);
        // An ArenaLinkedList, first to last: built out of order, so its
        // order isn't the order its nodes sit in.
        ArenaLinkedList<int> chain = ArenaLinkedList<int>.Create(tables);
        var three = chain.AddLast(3);
        chain.AddFirst(1);
        chain.AddBefore(three, 2);
        var gone = chain.AddLast(100);
        chain.AddLast(4);
        chain.Remove(gone);
        chain.AddAfter(three, 99);
        int chainOrder = 0, chainForeach = 0;
        foreach (int x in chain.AsQuery())
            chainOrder = chainOrder * 100 + x;
        foreach (int x in chain)
            chainForeach = chainForeach * 100 + x;
        Check("ArenaLinkedList first to last", chainOrder == chainForeach && chainOrder == 102039904
            && chain.AsQuery().Count() == 5 && chain.AsQuery().Skip(Opaque(3)).TryFirst(out int fourth) && fourth == 99
            && chain.Where(static x => x < 50).Sum() == 10 && chain.Select(static x => x * 2).Max() == 198
            && chain.Where(threshold, static (t, x) => x > t).Count() == 1 && chain.Select(2, static (k, x) => x * k).Min() == 2
            && chain.Where(new Above { Limit = threshold }).Count() == 1
            && default(ArenaLinkedList<int>).AsQuery().Count() == 0);
        // A Pool: its items, or through Handles their handles, in the order
        // its foreach gives the handles.
        Pool<int> bag = Pool<int>.Create(tables);
        Handle<int> removed = default;
        foreach (int x in six)
        {
            Handle<int> added = bag.Add(x * 10);
            if (x == 2)
                removed = added;
        }
        bag.Remove(removed); // a hole
        int bagForeach = 0, bagQuery = 0;
        foreach (Handle<int> handle in bag)
            bagForeach = bagForeach * 100 + bag[handle];
        foreach (int x in bag.AsQuery())
            bagQuery = bagQuery * 100 + x;
        Check("Pool items and handles in foreach order", bagQuery == bagForeach && bag.AsQuery().Count() == 5
            && bag.Handles.AsQuery().Count() == 5 && bag.Handles.AsQuery().TryFirst(out Handle<int> firstHandle) && bag[firstHandle] == 10
            && !bag.Handles.AsQuery().Where(removed, static (gone, h) => h == gone).TryFirst(out _));
        Check("Pool Where and Select", bag.Where(static x => x > 30).Sum() == 150 && bag.Select(static x => x / 10).Max() == 6
            && bag.Where(threshold, static (t, x) => x > t * 10).Count() == 2 && bag.Select(2, static (k, x) => x * k).Min() == 20
            && bag.Where(new Above { Limit = 45 }).Count() == 2 && default(Pool<int>).AsQuery().Count() == 0);
        Check("ArenaList Where and Select", sixList.Where(static x => x > 4).Sum() == 11 && sixList.Select(static x => x * x).Max() == 36
            && sixList.Where(threshold, static (t, x) => x <= t).Count() == 4 && sixList.Select(2, static (k, x) => x * k).Min() == 2
            && sixList.Where(new Above { Limit = threshold }).Count() == 2);
        // A StrDict: string keys, read slot by slot as its foreach reads them.
        StrDict<int> lifespans = StrDict<int>.Create(tables);
        lifespans.Set("Ada", 36);
        lifespans.Set("Grace", 85);
        lifespans.Set("Joan", 61);
        int lifespansForeach = 0, lifespansQuery = 0;
        foreach (StrDict<int>.Pair pair in lifespans)
            lifespansForeach = lifespansForeach * 100 + pair.Value;
        foreach (StrDict<int>.Pair pair in lifespans.AsQuery())
            lifespansQuery = lifespansQuery * 100 + pair.Value;
        Check("StrDict AsQuery, Where, Select", lifespansQuery == lifespansForeach && lifespans.AsQuery().Count() == 3
            && lifespans.Where(static p => p.Key.Length > 3).Select(static p => p.Value).Sum() == 146
            && lifespans.Select(static p => p.Key.Length).Max() == 5 && lifespans.Where(50, static (min, p) => p.Value > min).Count() == 2
            && lifespans.Select(2, static (k, p) => p.Value * k).Min() == 72 && default(StrDict<int>).AsQuery().Count() == 0);
        string keysForeach = "", keysQuery = "";
        foreach (string name in lifespans.Keys)
            keysForeach += name;
        foreach (string name in lifespans.Keys.AsQuery())
            keysQuery += name;
        int valuesForeach = 0;
        foreach (int years in lifespans.Values)
            valuesForeach = valuesForeach * 100 + years;
        Check("StrDict Keys and Values", keysQuery == keysForeach && keysQuery.Length == 12 && lifespans.Keys.Count == 3
            && lifespans.Values.AsQuery().Select(static v => v).Aggregate(0, static (all, v) => all * 100 + v) == valuesForeach
            && lifespans.Keys.Where(static k => k.Length == 4).Count() == 1 && lifespans.Keys.Select(static k => k.Length).Sum() == 12
            && lifespans.Values.Where(50, static (min, v) => v > min).Count() == 2 && lifespans.Values.Select(2, static (k, v) => v * k).Max() == 170
            && lifespans.Values.Where(new Above { Limit = 60 }).Count() == 2 && default(StrDict<int>).Keys.AsQuery().Count() == 0);
        // A RefList: references, read in order with Get.
        RefList<string> poets = RefList<string>.Create(tables);
        poets.Add("Rumi");
        poets.Add("Hafez");
        poets.Add("Yunus");
        poets.Add("Ovid");
        string poetOrder = "";
        foreach (string poet in poets.AsQuery())
            poetOrder += poet[0];
        Check("RefList AsQuery, Where, Select", poetOrder == "RHYO" && poets.AsQuery().Count() == 4
            && poets.AsQuery().Skip(Opaque(2)).TryFirst(out string? third) && third == "Yunus"
            && poets.Where(static p => p.Length == 4).Count() == 2 && poets.Select(static p => p.Length).Sum() == 18
            && poets.Where('u', static (u, p) => p.Contains(u)).Count() == 2
            && poets.Select(10, static (k, p) => p.Length * k).Max() == 50
            && default(RefList<string>).AsQuery().Count() == 0);
        long lineChecksum = LineQueries(line, pile); // allocates the lambdas
        long beforeLine = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 1000; i++)
            lineChecksum += LineQueries(line, pile);
        Check("ArenaQueue and ArenaStack queries allocate nothing", GC.GetTotalAllocatedBytes() == beforeLine
            && lineChecksum == 1001 * LineQueries(line, pile));
        Section("AsQuery, Where and Select");

        // AsParallel: chunks on every processor, combined in order; each
        // answer must be the one-piece query's (these sums don't overflow).
        int[] many = new int[8 * 2048];
        for (int i = 0; i < many.Length; i++)
            many[i] = (i * 7919 % 1000 - 500) * Opaque(1);
        ArenaList<int> manyInArena = ArenaList<int>.Create(Arena.Create((nuint)(many.Length * sizeof(int) + 1024)), many.Length);
        foreach (int x in many)
            manyInArena.Add(x);
        Check("ArenaList AsParallel", manyInArena.AsParallel().Sum() == many.AsQuery().Sum()
            && manyInArena.AsParallel().Where(static x => x < -400).Count() == many.AsQuery().Where(static x => x < -400).Count()
            && manyInArena.AsParallel().Max() == 499);
        // A grown list keeps its old buffer readable until the check
        // after the last chunk, even when the predicate adds to it.
        ArenaList<int> growing = ArenaList<int>.Create(Arena.Create(1024), 4);
        foreach (int x in six)
            growing.Add(x);
        Exception? changed = Catch.Run(() =>
            growing.AsParallel().Where(x => { growing.Add(x); return true; }).Count());
        Check("ArenaList AsParallel rejects growth after reading the original items",
            changed is InvalidOperationException && growing.Count == 12);
        Arena collections = Arena.Create(128 * 1024);
        // A Dict and an ArenaHashSet are cut into ranges of their table's
        // slots: 3000 items in 4096 slots, two chunks' worth.
        int firstSum = many.AsSpan(0, 3000).AsQuery().Sum();
        Dict<int, int> byIndex = Dict<int, int>.Create(collections, capacity: 4096);
        for (int i = 0; i < 3000; i++)
            byIndex.Set(i, many[i]);
        bool dictOk = byIndex.AsParallel().Select(static p => p.Value).Sum() == firstSum
            && byIndex.AsParallel().Where(static p => p.Key % 2 == 0).Count() == 1500
            && byIndex.AsParallel().Select(static p => p.Key).Max() == 2999
            && byIndex.Keys.AsParallel().Max() == 2999 && byIndex.Values.AsParallel().Sum() == firstSum;
        unsafe { collections.Reset(); } // SAFETY: byIndex isn't used after this.
        ArenaHashSet<int> indexes = ArenaHashSet<int>.Create(collections, capacity: 4096);
        for (int i = 0; i < 3000; i++)
            indexes.Add(i);
        bool setOk = indexes.AsParallel().Where(static x => x % 3 == 0).Count() == 1000 && indexes.AsParallel().Max() == 2999;
        unsafe { collections.Reset(); } // SAFETY: indexes isn't used after this.
        var byBytes = Dict<int, int, ByteEqualityComparer<int>>.Create(collections);
        byBytes.Set(1, 10);
        byBytes.Set(2, 20);
        var setByBytes = ArenaHashSet<int, ByteEqualityComparer<int>>.Create(collections);
        setByBytes.Add(5);
        setByBytes.Add(7);
        Check("Dict and ArenaHashSet AsParallel", dictOk && setOk
            && byBytes.AsParallel().Select(static p => p.Value).Sum() == 30 && setByBytes.AsParallel().Min() == 5
            && default(Dict<int, int>).AsParallel().Count() == 0);
        unsafe { collections.Reset(); } // SAFETY: byBytes and setByBytes aren't used after this.
        // An ArenaQueue and an ArenaStack are cut into chunks as a span is.
        ArenaQueue<int> waiting = ArenaQueue<int>.Create(collections, 4096);
        ArenaStack<int> piled = ArenaStack<int>.Create(collections, 4096);
        for (int i = 0; i < 100; i++)
            waiting.Enqueue(1000); // dequeued below: the queue starts past them
        for (int i = 0; i < 4096; i++)
        {
            waiting.Enqueue(many[i]);
            piled.Push(many[i]);
        }
        for (int i = 0; i < 100; i++)
            waiting.TryDequeue(out _);
        int firstMany = many.AsSpan(0, 4096).AsQuery().Sum();
        Check("ArenaQueue and ArenaStack AsParallel", waiting.AsParallel().Sum() == firstMany
            && waiting.AsParallel().Max() == 499 && waiting.AsParallel().Count() == 4096
            && piled.AsParallel().Where(static x => x < 0).Count() == many.AsSpan(0, 4096).AsQuery().Where(static x => x < 0).Count()
            && piled.AsParallel().Sum() == firstMany && default(ArenaStack<int>).AsParallel().Count() == 0);
        unsafe { collections.Reset(); } // SAFETY: waiting and piled aren't used after this.
        var weighted = ArenaPriorityQueue<int, int>.Create(collections, 4096);
        for (int i = 0; i < 4096; i++)
            weighted.Enqueue(many[i], i);
        Check("ArenaPriorityQueue AsParallel", weighted.AsParallel().Select(static j => j.Element).Sum() == firstMany
            && weighted.AsParallel().Count() == 4096 && weighted.AsParallel().Select(static j => j.Priority).Max() == 4095
            && weighted.AsParallel().Where(static j => j.Priority < 100).Count() == 100);
        unsafe { collections.Reset(); } // SAFETY: weighted isn't used after this.
        // A StrDict is cut into ranges of its slots. Its keys are copied
        // into its arena, so only where there are threads to share them out
        // does it get the 3000 that make two chunks.
        int keyCount = Parallel.ProcessorCount > 1 ? 3000 : 100;
        int keySlots = Parallel.ProcessorCount > 1 ? 4096 : 256;
        Arena wordsArena = Arena.Create((nuint)(keyCount * 64 + keySlots * 32 + 4096));
        StrDict<int> words = StrDict<int>.Create(wordsArena, capacity: keySlots);
        Span<char> key = stackalloc char[8];
        for (int i = 0; i < keyCount; i++)
        {
            i.TryFormat(key, out int written);
            words.Set(key.Slice(0, written), many[i]);
        }
        Check("StrDict AsParallel", words.AsParallel().Select(static p => p.Value).Sum() == many.AsSpan(0, keyCount).AsQuery().Sum()
            && words.AsParallel().Count() == keyCount && words.AsParallel().Where(static p => p.Key.Length == 1).Count() == 10);
        Check("StrDict Keys and Values AsParallel", words.Keys.AsParallel().Where(static k => k.Length == 1).Count() == 10
            && words.Values.AsParallel().Sum() == many.AsSpan(0, keyCount).AsQuery().Sum() && words.Keys.AsParallel().Count() == keyCount);
        // A Pool is cut into ranges of its slots, its first 100 removed.
        Pool<int> lots = Pool<int>.Create(collections, 256);
        for (int i = 0; i < 4096; i++)
        {
            Handle<int> added = lots.Add(many[i]);
            if (i < 100)
                lots.Remove(added);
        }
        int lotsSum = many.AsSpan(100, 3996).AsQuery().Sum();
        Check("Pool AsParallel", lots.AsParallel().Sum() == lotsSum && lots.AsParallel().Max() == 499
            && lots.Handles.AsParallel().Count() == 3996);
        // A RefList is cut into chunks by index.
        RefList<string> shortAndLong = RefList<string>.Create(collections, 4096);
        for (int i = 0; i < 4096; i++)
            shortAndLong.Add(i % 4 == 0 ? "long word" : "word");
        Check("RefList AsParallel", shortAndLong.AsParallel().Where(static w => w.Length > 4).Count() == 1024
            && shortAndLong.AsParallel().Select(static w => w.Length).Sum() == 1024 * 9 + 3072 * 4
            && shortAndLong.AsParallel().Count() == 4096);
        unsafe { collections.Reset(); } // SAFETY: lots and shortAndLong aren't used after this.
        // An ArenaLinkedList is cut into ranges of its pool's slots. Its
        // nodes take 36 bytes each, so only where there are threads to share
        // them out does it get the 4096 that make two chunks.
        int nodeCount = Parallel.ProcessorCount > 1 ? 4096 : 256;
        Arena nodesArena = Arena.Create((nuint)(nodeCount * 48 + 4096));
        ArenaLinkedList<int> linked = ArenaLinkedList<int>.Create(nodesArena);
        for (int i = 0; i < nodeCount; i++)
            linked.AddLast(many[i]);
        for (int i = 0; i < 100; i++)
            linked.RemoveFirst(); // holes at the start of the pool
        int linkedSum = many.AsSpan(100, nodeCount - 100).AsQuery().Sum();
        Check("ArenaLinkedList AsParallel", linked.AsParallel().Sum() == linkedSum
            && linked.AsParallel().Count() == nodeCount - 100
            && linked.AsParallel().Where(static x => x > 0).Count() == many.AsSpan(100, nodeCount - 100).AsQuery().Where(static x => x > 0).Count());
        Section("AsParallel");

        Console.WriteLine();
        if (s_failures == 0)
            Console.WriteLine("All checks passed.");
        else
            Console.WriteLine($"{s_failures} checks FAILED.");
        return s_failures;
    }
}
