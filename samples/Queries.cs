// Example: LINQ-style queries (lib/Seq.cs) and tuples, and proof that they
// allocate nothing while they run. Exit code = number of failed checks.
// Build: ./build.sh Queries
//
// Without a garbage collector, memory a query allocates is never given back.
// So the checks at the end run every query a thousand times and compare
// GC.GetTotalAllocatedBytes() before and after: the operators and `static`
// lambdas must not allocate at all. A lambda that captures a parameter of a
// method allocates on every call of that method, which the last checks show,
// unless the call runs in an arena's object scope.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq; // .NET's LINQ beside this library's: see DotNetLinqStillWorks
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Threading.Tasks;

namespace QueriesSample;

// A struct test on chars, for ScratchText's Where.
struct IsLetterO : ISeqPredicate<char>
{
    public readonly bool Invoke(char c) => c == 'o';
}

// A struct test on bits, for BitArray's Where.
struct IsSet : ISeqPredicate<bool>
{
    public readonly bool Invoke(bool bit) => bit;
}

// docs:struct-operators
// The test and the conversion as structs: the compiler puts their Invoke
// inside the query's loop, as if the loop were written by hand. A field
// holds what a lambda would capture, so nothing is allocated for it.
public struct Above : ISeqPredicate<int>
{
    public int Limit;
    public bool Invoke(int x) => x > Limit;
}

public struct Square : ISeqSelector<int, long>
{
    public long Invoke(int x) => (long)x * x;
}
// docs:end

// A ref struct can be an operator too, and hold a span.
public ref struct In : ISeqPredicate<int>
{
    public ReadOnlySpan<int> Allowed;
    public bool Invoke(int x)
    {
        foreach (int allowed in Allowed)
        {
            if (allowed == x)
                return true;
        }
        return false;
    }
}

// A key whose CompareTo answers int.MinValue for "smaller", as it may.
public struct Steep : IComparable<Steep>
{
    public int Value;
    public int CompareTo(Steep other) => Value < other.Value ? int.MinValue : Value > other.Value ? 1 : 0;
}

public struct Customer
{
    public int Id;
    public int Region;
}

public struct Order
{
    public int Id;
    public int Customer;
    public int Amount;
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

    // Counts its calls, so the checks can see which items a query read.
    static int s_selectorCalls;
    static readonly Func<int, int> s_times10 = static x =>
    {
        s_selectorCalls++;
        return x * 10;
    };

    static readonly Func<KeyValuePair<int, int>, int> s_valueTimes10 = static p => s_times10(p.Value);

    static readonly Func<bool, int> s_bitTimes10 = static b => s_times10(b ? 1 : 0);

    // Whether a query gave `expected` with `calls` selector calls; resets the count.
    static bool Selected(int result, int expected, int calls)
    {
        bool ok = result == expected && s_selectorCalls == calls;
        if (!ok)
            Console.WriteLine($"  got {result} with {s_selectorCalls} calls");
        s_selectorCalls = 0;
        return ok;
    }

    static readonly long[] s_longs = { 1, 2, 4 };
    static readonly double[] s_doubles = { 0.1, 0.2, 0.3, 1e16, -1e16 };
    static readonly string?[] s_letters = { "b", null, "a", "c", "a" };
    static readonly Steep[] s_steep = { new() { Value = 5 }, new() { Value = 1 }, new() { Value = 3 } };
    static readonly double[] s_signedZeros = { -0.0, -0.0, 0.0 };
    static readonly double[] s_negativeZeros = { -0.0, -0.0 };
    static readonly int[] s_repeats = { 5, 3, 8, 3, 9, 5, 7, 8 };
    static readonly int[] s_changing = { 1, 2 };
    static readonly Order[] s_sales =
    {
        new Order { Id = 1, Customer = 7, Amount = 120 },
        new Order { Id = 2, Customer = 3, Amount = 40 },
        new Order { Id = 3, Customer = 7, Amount = 300 },
        new Order { Id = 4, Customer = 5, Amount = 75 },
        new Order { Id = 5, Customer = 3, Amount = 210 },
        new Order { Id = 6, Customer = 5, Amount = 75 },
    };
    static readonly (double Value, int Position)[] s_numbered =
        { (1, 0), (double.NaN, 1), (-0.0, 2), (0.0, 3), (-1, 4), (double.NaN, 5), (0.0, 6), (-0.0, 7) };
    static readonly Customer[] s_customers =
    {
        new Customer { Id = 3, Region = 1 },
        new Customer { Id = 5, Region = 2 },
        new Customer { Id = 9, Region = 1 },
        new Customer { Id = 7, Region = 2 },
        new Customer { Id = 3, Region = 3 },
    };
    static int s_joinLog;
    static int s_joinCalls;

    // Notes a call (1 an inner key, 2 an outer key, 3 a result) and gives value.
    static int Logged(int call, int value)
    {
        s_joinLog = s_joinLog * 10 + call;
        s_joinCalls++;
        return value;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static Customer[] NoCustomers() => [];
    static int s_keyCalls;
    static int s_thenCalls;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int[] NoNumbers() => [];
    static readonly double[] s_zeros = { 0.0, -0.0, double.NaN, 1, double.NaN, 1 };

    // Whether a query gives exactly these items.
    static bool Listed<TSource>(Query<int, TSource> query, params ReadOnlySpan<int> expected)
        where TSource : ISeqSource<int>, allows ref struct
    {
        int i = 0;
        foreach (int item in query)
        {
            if (i >= expected.Length || item != expected[i])
                return false;
            i++;
        }
        return i == expected.Length;
    }

    static readonly Order[] s_orders =
    {
        new Order { Id = 1, Customer = 7, Amount = 120 },
        new Order { Id = 2, Customer = 3, Amount = 40 },
        new Order { Id = 3, Customer = 7, Amount = 300 },
        new Order { Id = 4, Customer = 5, Amount = 75 },
        new Order { Id = 5, Customer = 3, Amount = 210 },
    };

    // docs:tuples
    // A tuple return: two results without an out parameter or a new type.
    static (int Count, int Total) Totals(ReadOnlySpan<Order> orders, int customer)
    {
        int count = 0, total = 0;
        foreach (Order order in orders)
        {
            if (order.Customer == customer)
            {
                count++;
                total += order.Amount;
            }
        }
        return (count, total);
    }
    // docs:end

    // docs:capture-method
    // The trap: the lambda captures `limit`, so every call of CountAbove
    // allocates a closure to hold `limit`, and a delegate, never freed.
    static int CountAbove(int[] numbers, int limit)
        => numbers.AsQuery().Where(x => x > limit).Count();
    // docs:end

    static long CollectionQueries(Dictionary<int, int> byId, HashSet<int> set)
        => byId.AsQuery().Where(static p => p.Key > 2).Select(static p => (long)p.Value * p.Value).Sum() + set.AsQuery().Max();

    // Code written for .NET's own LINQ must still build and answer as
    // there, on .NET and in zero mode (zerocore/System/Linq): none of this
    // library's Where, Select or AsParallel may win over Enumerable's on an
    // array, a string or a .NET collection, or the query would be a Query,
    // with no OrderBy or ToList(). PLINQ is .NET's only.
    static bool DotNetLinqStillWorks()
    {
        var list = new List<int> { 3, 1, 2 };
        int[] array = { 5, 4, 6 };
        var dict = new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 };
        var set = new HashSet<int> { 1, 2, 3 };
        List<int> sorted = list.Where(x => x > 1).OrderBy(x => x).ToList();
        int[] doubled = array.Select(x => x * 2).ToArray();
        IEnumerable<char> letters = "a1b".Where(char.IsLetter);
        int[] values = dict.Select(p => p.Value).ToArray();
        IEnumerable<int> big = from x in array where x > 4 select x;
        bool linq = sorted.SequenceEqual(new[] { 2, 3 }) && doubled.Length == 3 && letters.Count() == 2
            && values.Sum() == 3 && big.ToArray().Length == 2 && set.Where(x => x > 1).Distinct().Count() == 2;
#if ZERO_DOTNET
        List<int> fromParallel = list.AsParallel().Where(x => x > 1).ToList();
        int parallelSum = array.AsParallel().Select(x => x).Sum();
        linq = linq && fromParallel.Count == 2 && parallelSum == 15;
#endif
        return linq;
    }

    static long ListQueries(List<int> items)
        => items.AsQuery().Where(static x => x > 2).Select(static x => (long)x * x).Sum() + items.AsQuery().Max();

    // ParallelCollection's lambdas, made before Main. It runs inside an
    // object scope: a lambda written there, which captures nothing, would be
    // made the first time it runs, in the scope's arena, and cached in a
    // static field the compiler adds, which the arena's Reset then leaves
    // pointing at freed memory (Arena.DebugChecks stops the program for it).
    static readonly Func<KeyValuePair<int, string>, bool> s_isEven = static p => p.Value == "even";
    static readonly Func<KeyValuePair<int, string>, long> s_keyAsLong = static p => p.Key;
    static readonly Func<KeyValuePair<int, string>, int> s_key = static p => p.Key;
    static readonly Func<int, bool> s_isThird = static x => x % 3 == 0;
    static readonly Func<int, int> s_negate = static x => -x;

    // AsParallel over a collection that can only be enumerated: the threads
    // pull batches of items in turn. 4096 items, two threads' worth, where
    // there are threads to share them out; elsewhere (the microcontrollers)
    // the query runs in one piece anyway, and 256 items fit.
    static bool ParallelCollection(int kind, int[] many)
    {
        int n = Parallel.ProcessorCount > 1 ? 4096 : 256;
        int sum = many.AsSpan(0, n).AsQuery().Sum();
        int min = many.AsSpan(0, n).AsQuery().Min();
        switch (kind)
        {
            case 0:
                Dictionary<int, string> names = new(n);
                for (int i = 0; i < n; i++)
                    names.Add(i, i % 2 == 0 ? "even" : "odd");
                return names.AsQuery().AsParallel().Where(s_isEven).Count() == n / 2
                    && names.AsQuery().AsParallel().Select(s_keyAsLong).Sum() == (long)n * (n - 1) / 2
                    && names.AsQuery().AsParallel().Select(s_key).Max() == n - 1;
            case 1:
                Dictionary<int, int> values = new(n);
                for (int i = 0; i < n; i++)
                    values.Add(i, many[i]);
                return values.Keys.AsQuery().AsParallel().Sum() == n * (n - 1) / 2
                    && values.Values.AsQuery().AsParallel().Sum() == sum && values.Values.AsQuery().AsParallel().Min() == min;
            case 2:
                HashSet<int> set = new();
                for (int i = 0; i < n; i++)
                    set.Add(i);
                return set.AsQuery().AsParallel().Where(s_isThird).Count() == (n + 2) / 3
                    && set.AsQuery().AsParallel().Max() == n - 1;
            case 3:
                // Wrapped around its array: the oldest items are at the end.
                Queue<int> queue = new(n);
                for (int i = 0; i < 100; i++)
                    queue.Enqueue(0);
                for (int i = 0; i < 100; i++)
                    queue.Dequeue();
                for (int i = 0; i < n; i++)
                    queue.Enqueue(many[i]);
                return queue.AsQuery().AsParallel().Sum() == sum && queue.AsQuery().AsParallel().Count() == n;
            default:
                Stack<int> stack = new(n);
                for (int i = 0; i < n; i++)
                    stack.Push(many[i]);
                return stack.AsQuery().AsParallel().Select(s_negate).Max() == -min && stack.AsQuery().AsParallel().Sum() == sum;
        }
    }

    static long ParallelPositives(int[] items)
        => items.AsQuery().AsParallel().Where(static x => x > 0).Select(static x => (long)x).Sum();

    // Every query the sample runs, so the allocation check can repeat them.
    // Returns a checksum of the results.
    static int RunQueries(int[] numbers, int threshold, Arena scratch)
    {
        int checksum = 0;

        // docs:operators
        // Operators chain like LINQ's. `static` lambdas are allocated once,
        // the first time they run, and reused after that.
        int evenSquares = numbers.AsQuery()
                                 .Where(static x => x % 2 == 0)
                                 .Select(static x => x * x)
                                 .Sum();
        int big = numbers.AsQuery().Where(static x => x > 4).Count();
        // docs:end
        checksum += evenSquares + big;

        // docs:state
        // A value from outside goes in as state, not as a capture.
        int above = numbers.AsQuery().Where(threshold, static (t, x) => x > t).Count();
        // docs:end
        checksum += above;

        // docs:query-syntax
        // Query syntax: the compiler turns this into Where and Select calls.
        // Its lambdas can't be marked static, but these capture nothing.
        var largeOrders = from order in s_orders.AsQuery()
                          where order.Amount > 100
                          select order.Id;
        foreach (int id in largeOrders)
            checksum += id;
        // docs:end

        // docs:tuple-select
        // A tuple where LINQ would use an anonymous type.
        foreach (var (customer, amount) in s_orders.AsQuery()
                     .Select(static o => (o.Customer, o.Amount))
                     .Where(static p => p.Amount < 100))
        {
            checksum += customer * amount;
        }
        // docs:end

        // docs:struct-query
        long squares = numbers.AsQuery()
                              .Where(new Above { Limit = threshold })
                              .Select<Square, long>(new())
                              .Sum();
        // docs:end
        checksum += (int)squares;
        checksum += Seq.Range(1, 10).Skip(2).Take(3).Sum();
        checksum += Seq.Range(1, 5).Aggregate(1, static (product, x) => product * x);

        // GroupBy builds its groups in an arena; resetting it frees them.
        foreach (Group<int, Order> group in s_orders.GroupBy(scratch, static o => o.Customer).AsQuery())
            checksum += group.Key * group.Items.Count;
        unsafe { scratch.Reset(); } // SAFETY: the groups aren't used after this.
        return checksum;
    }

    // Gives back its big array, which the List<T> checks read too.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int[] CheckAsParallel(int[] numbers, int threshold)
    {
        // AsParallel: chunks on every processor, combined in order; each
        // answer must be the one-piece query's (these sums don't overflow).
        // A chunk is at least 2048 items: 8 chunks of ints, 3 of longs and
        // doubles (160 KB in all, so the Pico 2's 520 KB holds them).
        int[] many = new int[8 * 2048];
        long[] manyLongs = new long[3 * 2048];
        double[] manyDoubles = new double[manyLongs.Length];
        for (int i = 0; i < many.Length; i++)
            many[i] = (i * 7919 % 1000 - 500) * Opaque(1);
        for (int i = 0; i < manyLongs.Length; i++)
        {
            manyLongs[i] = many[i] * 3_000_000_000L;
            manyDoubles[i] = many[i];
        }
        Check("parallel Sum", many.AsQuery().AsParallel().Sum() == many.AsQuery().Sum()
            && manyLongs.AsQuery().AsParallel().Sum() == manyLongs.AsQuery().Sum()
            && manyDoubles.AsQuery().AsParallel().Sum() == manyDoubles.AsQuery().Sum());
        // docs:parallel
        // Each processor runs the query over a chunk of `many`; the chunks'
        // sums are then added in order.
        long threes = many.AsQuery().AsParallel()
                          .Where(static x => x % 3 == 0)
                          .Select(static x => (long)x * x)
                          .Sum();
        // docs:end
        Check("parallel Where, Select, Sum",
            threes == many.AsQuery().Where(static x => x % 3 == 0).Select(static x => (long)x * x).Sum());
        Check("parallel struct operators",
            many.AsQuery().AsParallel().Where(new Above { Limit = threshold }).Select<Square, long>(new()).Sum()
            == many.AsQuery().Where(new Above { Limit = threshold }).Select<Square, long>(new()).Sum());
        Check("parallel Count", many.AsQuery().AsParallel().Count() == many.Length
            && many.AsQuery().AsParallel().Where(static x => x > 400).Count() == many.AsQuery().Where(static x => x > 400).Count());
        Check("parallel Min, Max", many.AsQuery().AsParallel().Min() == -500 && many.AsQuery().AsParallel().Max() == 499
            && manyLongs.AsQuery().AsParallel().Where(static x => x > 0).Min() == 3_000_000_000L
            && many.AsQuery().AsParallel().Select(static x => -x).Max() == 500);
        Check("parallel Where and Select with state", many.AsQuery().AsParallel().Where(threshold, static (t, x) => x > t * 100).Count()
                == many.AsQuery().Where(threshold, static (t, x) => x > t * 100).Count()
            && many.AsQuery().AsParallel().Select(threshold, static (t, x) => (long)x * t).Sum() == many.AsQuery().Sum() * (long)threshold
            && numbers.AsQuery().AsParallel().Where(7, static (min, x) => x >= min).Select(2, static (k, x) => x * k).Sum() == 2 * (8 + 9 + 7));
        Check("parallel over a few items, in one piece", numbers.AsQuery().AsParallel().Sum() == 39);
        // Each collection is made in an arena's object scope, and freed
        // by its Reset, so the Pico 2 holds one at a time.
        Arena collections = Arena.Create((nuint)(Parallel.ProcessorCount > 1 ? 128 * 1024 : 16 * 1024));
        bool collectionsOk = true;
        for (int kind = 0; kind < 5; kind++)
        {
            Arena.ObjectScope objects;
            // SAFETY: nothing made inside is kept past the Reset.
            unsafe { objects = collections.AllocateObjectsHere(); }
            using (objects)
                collectionsOk &= ParallelCollection(kind, many);
            unsafe { collections.Reset(); } // SAFETY: see above.
        }
        Check("Dictionary, Keys, Values, HashSet, Queue, Stack AsParallel", collectionsOk);
        BitArray thirds = new(4 * 2048);
        for (int i = 0; i < thirds.Length; i += 3)
            thirds[i] = true;
        Check("BitArray AsParallel", thirds.AsQuery().AsParallel().Where(static b => b).Count() == 2731
            && thirds.AsQuery().AsParallel().Count() == 8192 && thirds.AsQuery().AsParallel().Select(static b => b ? 1 : 0).Sum() == 2731);
        Dictionary<string, int> ages = new() { ["Ada"] = 36, ["Grace"] = 85 };
        Check("a few items of a collection, in one piece", ages.AsQuery().AsParallel().Select(static p => p.Value).Sum() == 121
            && new HashSet<long>().AsQuery().AsParallel().Sum() == 0 && new Queue<int>().AsQuery().AsParallel().Count() == 0);
        long parallelSum = ParallelPositives(many); // allocates the lambdas
        long beforeParallel = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 100; i++)
            parallelSum += ParallelPositives(many);
        long parallelAllocated = GC.GetTotalAllocatedBytes() - beforeParallel;
        if (parallelAllocated != 0)
            Console.WriteLine($"  allocated {parallelAllocated} bytes");
        Check("parallel queries allocate nothing", parallelAllocated == 0
            && parallelSum == 101 * many.AsQuery().Where(static x => x > 0).Select(static x => (long)x).Sum());
        Section("AsParallel");
        return many;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void CheckLists(int[] numbers, int threshold, int[] six, int[] many)
    {

        // A List<T> is read with its enumerator, as .NET reads it: the
        // shortcuts and vectors of a span, and (Guards) a change to the list
        // while a query runs stops it, as on .NET.
        List<int> sixItems = new();
        foreach (int x in six)
            sixItems.Add(x);
        Check("List Where, Select, Sum", sixItems.AsQuery().Where(static x => x % 2 == 0).Select(static x => x * x).Sum() == 4 + 16 + 36);
        Check("List with state and structs", sixItems.AsQuery().Where(threshold, static (t, x) => x > t).Count() == 2
            && sixItems.AsQuery().Where(new Above { Limit = threshold }).Select<Square, long>(new()).Sum() == 25 + 36);
        Check("List counts", sixItems.AsQuery().Count() == 6 && sixItems.AsQuery().Skip(Opaque(4)).Count() == 2
            && sixItems.AsQuery().Skip(100).Count() == 0 && sixItems.AsQuery().Skip(2).Take(3).Count() == 3);
        Check("List Select, Count", Selected(sixItems.AsQuery().Select(s_times10).Count(), 6, 6));
        Check("List Select, Skip", Selected(sixItems.AsQuery().Select(s_times10).Skip(4).Sum(), 110, 2));
        Check("List Skip then read", sixItems.AsQuery().Skip(Opaque(4)).TryFirst(out int fifthItem) && fifthItem == 5);
        // The list copies `many` (64 KB) where there are threads for it; on
        // the microcontrollers, the part that fits beside it.
        ReadOnlySpan<int> listed = many.AsSpan(0, Parallel.ProcessorCount > 1 ? many.Length : 1024);
        List<int> manyItems = new(listed.Length);
        foreach (int x in listed)
            manyItems.Add(x);
        Check("List Sum, Min, Max in vectors", manyItems.AsQuery().Sum() == listed.AsQuery().Sum()
            && manyItems.AsQuery().Min() == listed.AsQuery().Min()
            && manyItems.AsQuery().Max() == listed.AsQuery().Max()
            && manyItems.AsQuery().Skip(1).Sum() == listed.AsQuery().Skip(1).Sum());
        Check("List AsParallel", manyItems.AsQuery().AsParallel().Sum() == listed.AsQuery().Sum()
            && manyItems.AsQuery().AsParallel().Where(static x => x > 400).Count() == listed.AsQuery().Where(static x => x > 400).Count()
            && manyItems.AsQuery().AsParallel().Min() == listed.AsQuery().Min()
            && manyItems.AsQuery().AsParallel().Select(static x => -x).Max() == -listed.AsQuery().Min()
            && manyItems.AsQuery().AsParallel().Where(new Above { Limit = threshold }).Select<Square, long>(new()).Sum()
                == listed.AsQuery().Where(new Above { Limit = threshold }).Select<Square, long>(new()).Sum()
            && sixItems.AsQuery().AsParallel().Sum() == 21);
        List<string> names = new() { "Ada", "Grace", "Barbara", "Joan" };
        Check("List of strings", names.AsQuery().Where(static s => s.Length > 3).Count() == 3
            && names.AsQuery().Select(static s => s.Length).Sum() == 19);
        List<int> none = new();
        Check("empty List", none.AsQuery().Count() == 0 && !none.AsQuery().TryFirst(out _) && none.AsQuery().Sum() == 0);
        int listTotal = 0;
        foreach (int x in from item in sixItems.AsQuery() where item > 3 select item * 2)
            listTotal += x;
        Check("List in query syntax", listTotal == 8 + 10 + 12);
        long listChecksum = ListQueries(sixItems); // allocates the lambdas
        long beforeList = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 1000; i++)
            listChecksum += ListQueries(sixItems);
        Check("List queries allocate nothing", GC.GetTotalAllocatedBytes() == beforeList
            && listChecksum == 1001 * ListQueries(sixItems));
        Section("List<T>");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void CheckCollections(int[] numbers, int threshold, int[] six)
    {

        // A Dictionary (and its Keys and Values), a HashSet, a Queue and a
        // Stack are read with their enumerators. Count is the collection's,
        // and as on .NET 11 (whose counts these are), Skip over a Select of
        // one still runs the selector for the items it skips.
        Dictionary<int, int> byId = new();
        HashSet<int> sixSet = new();
        Queue<int> sixQueue = new();
        Stack<int> sixStack = new();
        foreach (int x in six)
        {
            byId[x] = x;
            sixSet.Add(x);
            sixQueue.Enqueue(x);
            sixStack.Push(7 - x); // 1 on top
        }
        Check("Dictionary Where, Select, Sum", byId.AsQuery().Where(static p => p.Key % 2 == 0).Select(static p => p.Value * p.Value).Sum() == 4 + 16 + 36);
        Check("collections with state and structs", sixSet.AsQuery().Where(threshold, static (t, x) => x > t).Count() == 2
            && sixQueue.AsQuery().Where(new Above { Limit = threshold }).Select<Square, long>(new()).Sum() == 25 + 36
            && byId.Values.AsQuery().Select(threshold, static (t, x) => x * t).Sum() == 21 * threshold);
        Check("collection counts", byId.AsQuery().Count() == 6 && byId.Keys.AsQuery().Skip(Opaque(4)).Count() == 2
            && sixStack.AsQuery().Skip(100).Count() == 0 && sixQueue.AsQuery().Skip(2).Take(3).Count() == 3);
        Check("Dictionary Select, Count", Selected(byId.AsQuery().Select(s_valueTimes10).Count(), 6, 6));
        Check("Dictionary Select, Skip", Selected(byId.AsQuery().Select(s_valueTimes10).Skip(4).Sum(), 110, 6));
        Check("Keys Select, Skip", Selected(byId.Keys.AsQuery().Select(s_times10).Skip(4).Sum(), 110, 6));
        Check("Values Select, Count", Selected(byId.Values.AsQuery().Select(s_times10).Count(), 6, 6));
        Check("HashSet Select, Skip", Selected(sixSet.AsQuery().Select(s_times10).Skip(4).Sum(), 110, 6));
        Check("Queue Select, Count", Selected(sixQueue.AsQuery().Select(s_times10).Count(), 6, 6));
        Check("Stack Select, Take", Selected(sixStack.AsQuery().Select(s_times10).Take(2).Sum(), 30, 2));
        Check("Stack newest first, Queue oldest first", sixStack.AsQuery().TryFirst(out int top) && top == 1
            && sixQueue.AsQuery().Skip(5).TryFirst(out int newest) && newest == 6);
        Dictionary<string, int> born = new() { ["Ada"] = 1815, ["Grace"] = 1906, ["Joan"] = 1937 };
        Check("Dictionary of strings, Min, Max", born.AsQuery().Where(static p => p.Key.Length > 3).Select(static p => p.Value).Min() == 1906
            && born.Values.AsQuery().Max() == 1937 && born.Keys.AsQuery().Select(static k => k.Length).Sum() == 12);
        Check("empty collections", new HashSet<int>().AsQuery().Count() == 0 && !new Queue<long>().AsQuery().TryFirst(out _)
            && new Dictionary<int, int>().Values.AsQuery().Sum() == 0);
        int fromSet = 0;
        foreach (int x in from item in sixSet.AsQuery() where item > 3 select item * 2)
            fromSet += x;
        Check("HashSet in query syntax", fromSet == 8 + 10 + 12);
        long collectionChecksum = CollectionQueries(byId, sixSet); // allocates the lambdas
        long beforeCollections = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 1000; i++)
            collectionChecksum += CollectionQueries(byId, sixSet);
        Check("collection queries allocate nothing", GC.GetTotalAllocatedBytes() == beforeCollections
            && collectionChecksum == 1001 * CollectionQueries(byId, sixSet));
        // A BitArray is read by index: .NET's LINQ reads it through
        // Cast<bool>(), whose counts these are.
        BitArray oddBits = new(6);
        for (int i = 1; i < 6; i += 2)
            oddBits[i] = true;
        Check("BitArray Where, Count, Skip", oddBits.AsQuery().Where(static b => b).Count() == 3
            && oddBits.AsQuery().Count() == 6 && oddBits.AsQuery().Skip(Opaque(4)).Count() == 2
            && new BitArray(0).AsQuery().Count() == 0 && oddBits.AsQuery().Skip(1).TryFirst(out bool second) && second);
        Check("BitArray Select, Skip, Count", Selected(oddBits.Select(s_bitTimes10).Skip(4).Sum(), 10, 2)
            && Selected(oddBits.Select(s_bitTimes10).Count(), 6, 6));
        Check("BitArray Where and Select with state and structs", oddBits.Where(static b => !b).Count() == 3
            && oddBits.Where(true, static (want, b) => b == want).Count() == 3
            && oddBits.Select(threshold, static (t, b) => b ? t : 0).Sum() == 3 * threshold
            && oddBits.Where(new IsSet()).Count() == 3);
        string hello = "Hello, World";
        Check("string AsQuery, Where, Select, AsParallel", hello.AsQuery().Count() == 12
            && hello.AsQuery().Where(static c => char.IsUpper(c)).Count() == 2 && hello.AsQuery().Select(static c => (int)c).Max() == 'r'
            && hello.AsQuery().Where(',', static (comma, c) => c == comma).Count() == 1
            && hello.AsQuery().Select(1, static (k, c) => c == 'l' ? k : 0).Sum() == 3 && hello.AsQuery().Where(new IsLetterO()).Count() == 2
            && hello.AsQuery().AsParallel().Where(static c => c == 'o').Count() == 2 && "".AsQuery().Count() == 0);
        Section(".NET collections");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void CheckAggregates(int[] numbers, Arena arena)
    {

        // The answers are .NET 11's LINQ on the same items.
        ArenaList<KeyValuePair<int, int>> counts = s_orders.AsQuery().CountBy(arena, static o => o.Customer);
        Check("CountBy", counts.Count == 3 && counts.Get(0).Key == 7 && counts.Get(0).Value == 2
            && counts.Get(1).Key == 3 && counts.Get(1).Value == 2 && counts.Get(2).Key == 5 && counts.Get(2).Value == 1);
        ArenaList<KeyValuePair<int, int>> totals = s_orders.AsQuery().AggregateBy(arena, static o => o.Customer, 0, static (sum, o) => sum + o.Amount);
        Check("AggregateBy", totals.Count == 3 && totals.Get(0).Value == 420 && totals.Get(1).Value == 250 && totals.Get(2).Value == 75);
        totals = s_orders.AsQuery().AggregateBy(arena, static o => o.Customer, static key => key * 1000, static (sum, o) => sum + o.Amount);
        Check("AggregateBy with a seed per key", totals.Count == 3 && totals.Get(0).Value == 7420
            && totals.Get(1).Value == 3250 && totals.Get(2).Key == 5 && totals.Get(2).Value == 5075);
        Check("Average", numbers.AsQuery().Average() == 4.875 && numbers.AsQuery().Where(static x => x > 2).Average() == 6
            && s_longs.AsQuery().Average() == 2.3333333333333335 && s_doubles.AsQuery().Average() == 0);
        Check("Sum, Min, Max, Average of a selector", s_orders.AsQuery().Sum(static o => o.Amount) == 745
            && s_orders.AsQuery().Sum(static o => (long)o.Amount * int.MaxValue) == 1599875317015
            && s_orders.AsQuery().Sum(static o => o.Amount / 3.0) == 248.33333333333334
            && s_orders.AsQuery().Min(static o => o.Amount) == 40 && s_orders.AsQuery().Max(static o => o.Amount) == 300
            && s_orders.AsQuery().Min(static o => -(long)o.Amount) == -300
            && s_orders.AsQuery().Average(static o => o.Amount) == 149
            && s_orders.AsQuery().Average(static o => o.Amount / 7.0) == 21.285714285714285);
        Check("NaN in Min and Max of a selector", s_orders.AsQuery().Max(static o => o.Id == 1 ? double.NaN : o.Amount) == 300
            && double.IsNaN(s_orders.AsQuery().Min(static o => o.Id == 4 ? double.NaN : o.Amount)));
        Check("MinBy, MaxBy: the first on a tie", s_orders.AsQuery().MinBy(static o => o.Customer).Id == 2
            && s_orders.AsQuery().MaxBy(static o => o.Customer).Id == 1);
        Check("MinBy, MaxBy leave out null keys", s_letters.AsQuery().MinBy(static s => s) == "a"
            && s_letters.AsQuery().MaxBy(static s => s) == "c"
            && s_letters.AsQuery().MaxBy(static s => (string?)null) == "b"
            && s_letters.AsQuery().Take(0).MinBy(static s => s!.Length) == null);
        Check("Count and LongCount", numbers.AsQuery().Count(static x => x > 4) == 4
            && numbers.AsQuery().LongCount() == 8 && numbers.AsQuery().LongCount(static x => x % 2 == 0) == 3);
        Check("Aggregate without a seed, and with a result", Seq.Range(1, 5).Aggregate(static (a, b) => a * b) == 120
            && numbers.AsQuery().Aggregate(0, static (a, x) => a + x, static a => a * 2) == 78);
        Check("MinBy, MaxBy with a comparer that answers int.MinValue",
            s_steep.AsQuery().MinBy(static k => k).Value == 1 && s_steep.AsQuery().MaxBy(static k => k).Value == 5);
        ArenaList<KeyValuePair<double, int>> zeros = s_signedZeros.AsQuery().CountBy(arena, static x => x);
        ArenaList<KeyValuePair<double, double>> seeded = s_signedZeros.AsQuery().AggregateBy(arena, static x => x, static k => 1 / k, static (s, x) => s);
        Check("CountBy and AggregateBy keep a key as it first came", zeros.Count == 1 && 1 / zeros.Get(0).Key < 0
            && zeros.Get(0).Value == 3 && 1 / seeded.Get(0).Key < 0 && seeded.Get(0).Value == double.NegativeInfinity);
        Check("Average of -0.0s: 0.0 over a span, -0.0 one by one", 1 / s_negativeZeros.AsQuery().Average() > 0
            && 1 / s_negativeZeros.AsQuery().Where(static x => true).Average() < 0
            && 1 / s_negativeZeros.AsQuery().Average(static x => x) < 0);
        Section("aggregates");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void CheckDistinct(int[] numbers, Arena arena)
    {

        Check("Distinct", Listed(s_repeats.AsQuery().Distinct(arena), 5, 3, 8, 9, 7)
            && Listed(s_repeats.AsQuery().Where(static x => x > 4).Distinct(arena).Take(2), 5, 8));
        var distinct = s_repeats.AsQuery().Distinct(arena);
        var distinctBy = s_orders.AsQuery().DistinctBy(arena, static o => o.Customer);
        Check("a Distinct query run twice gives the same items twice", distinct.Sum() == 32 && distinct.Sum() == 32
            && distinctBy.Sum(static o => o.Amount) == 235 && distinctBy.Sum(static o => o.Amount) == 235);
        ArenaList<double> oneOfEach = s_zeros.AsQuery().Distinct(arena).ToList(arena);
        Check("Distinct: 0 and -0 are one, NaNs are one", oneOfEach.Count == 3 && 1 / oneOfEach.Get(0) > 0
            && double.IsNaN(oneOfEach.Get(1)) && oneOfEach.Get(2) == 1);
        Check("DistinctBy", Listed(s_orders.AsQuery().DistinctBy(arena, static o => o.Customer).Select(static o => o.Id), 1, 2, 4)
            && s_orders.AsQuery().DistinctBy(arena, static o => o.Amount > 100).Count() == 2);
        Check("ToHashSet", s_repeats.AsQuery().ToHashSet(arena).Count == 5);
        Dict<int, Order> ordersById = s_orders.AsQuery().ToDictionary(arena, static o => o.Id);
        ordersById.TryGet(3, out Order third);
        s_orders.AsQuery().ToDictionary(arena, static o => o.Id, static o => o.Amount).TryGet(5, out int fifthAmount);
        s_orders.AsQuery().CountBy(arena, static o => o.Customer).AsQuery().ToDictionary(arena).TryGet(3, out int customerThrees);
        s_orders.AsQuery().Select(static o => (o.Id, o.Customer)).ToDictionary(arena).TryGet(4, out int fourthCustomer);
        Check("ToDictionary", ordersById.Count == 5 && third.Amount == 300 && fifthAmount == 210 && customerThrees == 2 && fourthCustomer == 5);
        ArenaLookup<int, Order> lookup = s_orders.AsQuery().ToLookup(arena, static o => o.Customer);
        Check("ToLookup", lookup.Count == 3 && lookup[7].Count == 2 && lookup[9].Count == 0
            && lookup.Contains(5) && !lookup.Contains(4) && lookup.AsQuery().Skip(2).TryFirst(out Group<int, Order> third3) && third3.Key == 5
            && lookup[3].Get(0).Id == 2 && lookup[3].Get(1).Id == 5
            && s_orders.AsQuery().ToLookup(arena, static o => o.Customer, static o => o.Amount)[7].AsQuery().Sum() == 420);
        ArenaList<Group<int, int>> amounts = s_orders.AsQuery().GroupBy(arena, static o => o.Customer, static o => o.Amount);
        int lookupKeys = 0;
        foreach (Group<int, Order> group in lookup)
            lookupKeys = lookupKeys * 10 + group.Key;
        Check("a lookup's groups by foreach, keys in first-seen order", lookupKeys == 735);
        Check("a lookup of no items is made, or reports it isn't", Seq.Range(0, 0).ToLookup(arena, static x => x).IsCreated
            && !Seq.Range(0, 0).ToLookup(Arena.Create(512, maxCapacity: 512), static x => x).IsCreated);
        Check("GroupBy with an element selector", amounts.Count == 3 && amounts.Get(0).Items.Get(1) == 300
            && amounts.Get(1).Items.AsQuery().Sum() == 250 && amounts.Get(2).Items.Get(0) == 75);
        Check("GroupBy compares keys as .NET", s_zeros.AsQuery().GroupBy(arena, static x => x).Count == 3);
        Section("distinct and lookups");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void CheckOrdering(Arena arena)
    {
        // The answers are .NET 11's on the same items.
        Check("OrderBy, OrderByDescending: stable", Listed(s_sales.AsQuery().OrderBy(arena, static o => o.Customer).Select(static o => o.Id), 2, 5, 4, 6, 1, 3)
            && Listed(s_sales.AsQuery().OrderByDescending(arena, static o => o.Customer).Select(static o => o.Id), 1, 3, 4, 6, 2, 5));
        Check("ThenBy, ThenByDescending", Listed(s_sales.AsQuery().OrderBy(arena, static o => o.Customer).ThenByDescending(static o => o.Amount).Select(static o => o.Id), 5, 2, 4, 6, 3, 1)
            && Listed(s_sales.AsQuery().OrderByDescending(arena, static o => o.Amount > 100).ThenBy(static o => o.Amount).ThenByDescending(static o => o.Id).Select(static o => o.Id), 1, 5, 3, 2, 6, 4));
        Check("Order, OrderDescending", Listed(s_repeats.AsQuery().Order(arena), 3, 3, 5, 5, 7, 8, 8, 9)
            && Listed(s_repeats.AsQuery().OrderDescending(arena), 9, 8, 8, 7, 5, 5, 3, 3));
        Check("doubles: NaN first, 0 and -0 equal and stable", Listed(s_numbered.AsQuery().OrderBy(arena, static p => p.Value).Select(static p => p.Position), 1, 5, 4, 2, 3, 6, 7, 0)
            && Listed(s_numbered.AsQuery().OrderByDescending(arena, static p => p.Value).Select(static p => p.Position), 0, 2, 3, 6, 7, 4, 1, 5));
        Check("Take, Skip, Where after ordering", Listed(s_sales.AsQuery().OrderBy(arena, static o => o.Amount).Take(2).Select(static o => o.Id), 2, 4)
            && Listed(s_sales.AsQuery().OrderBy(arena, static o => o.Amount).Skip(4).Select(static o => o.Id), 5, 3)
            && s_repeats.AsQuery().Order(arena).Where(static x => x > 4).Sum() == 42);
        // Read, not counted (Count takes the source's count without sorting):
        // no items, and no memory taken, so even a full arena gives none.
        Check("an empty ordered query, in a full arena too", !NoNumbers().AsQuery().Order(arena).TryFirst(out _)
            && !NoNumbers().AsQuery().OrderBy(Arena.Create(64, maxCapacity: 64), static x => x).TryFirst(out _));
        var ordered = s_repeats.AsQuery().OrderDescending(arena);
        Check("an ordered query run twice gives the same items twice", Listed(ordered, 9, 8, 8, 7, 5, 5, 3, 3) && Listed(ordered, 9, 8, 8, 7, 5, 5, 3, 3));
        s_keyCalls = 0;
        s_thenCalls = 0;
        s_sales.AsQuery().OrderBy(arena, static o => { s_keyCalls++; return o.Customer; }).ThenBy(static o => { s_thenCalls++; return o.Amount; }).ToList(arena);
        int sortCalls = s_keyCalls * 10 + s_thenCalls;
        s_keyCalls = 0;
        int ordersCounted = s_sales.AsQuery().OrderBy(arena, static o => { s_keyCalls++; return o.Customer; }).Count();
        Check("each key selector runs once per item; Count runs none", sortCalls == 66 && ordersCounted == 6 && s_keyCalls == 0);
        int predicates = 0;
        var filtered = Seq.Range(1, 6).Where(x => { predicates++; return x % 2 == 0; })
            .OrderBy(arena, static x => { s_keyCalls++; return x; });
        Check("probing a filtered ordering leaves it untouched", !filtered.TryGetCount(out _)
            && !filtered.Take(2).TryGetCount(out _) && filtered.Take(0).Count() == 0 && predicates == 0);
        Check("count filtered top items without keys", filtered.Take(2).Count() == 2
            && filtered.Take(9).Count() == 3 && predicates == 12 && s_keyCalls == 0);
        Check("count filtered ordering without keys", filtered.Count() == 3
            && predicates == 18 && s_keyCalls == 0);
        // OrderBy(...).Take(n) puts only n in order (TopSource).
        Check("the top ones", Listed(s_sales.AsQuery().OrderByDescending(arena, static o => o.Amount).Take(3).Select(static o => o.Id), 3, 5, 1)
            && Listed(s_sales.AsQuery().OrderBy(arena, static o => o.Customer).ThenByDescending(static o => o.Amount).Take(3).Select(static o => o.Id), 5, 2, 4)
            && Listed(s_sales.AsQuery().OrderBy(arena, static o => o.Amount).Take(5).Skip(3).Select(static o => o.Id), 1, 5));
        Check("the top ones of a query with no span, with equal keys", Listed(s_sales.AsQuery().Where(static o => o.Id != 2).OrderBy(arena, static o => o.Amount).Take(2).Select(static o => o.Id), 4, 6)
            && Listed(Seq.Range(0, 50).OrderBy(arena, static x => x % 3).Take(5), 0, 3, 6, 9, 12)
            && Listed(Seq.Range(0, 50).OrderByDescending(arena, static x => x % 3).Take(4), 2, 5, 8, 11));
        s_keyCalls = 0;
        bool none = !s_sales.AsQuery().OrderBy(arena, static o => { s_keyCalls++; return o.Customer; }).Take(0).TryFirst(out _);
        int topCounted = s_sales.AsQuery().OrderBy(arena, static o => { s_keyCalls++; return o.Customer; }).Take(3).Count();
        int noneCalls = s_keyCalls;
        s_sales.AsQuery().OrderBy(arena, static o => { s_keyCalls++; return o.Customer; }).Take(1).TryFirst(out Order firstByCustomer);
        Check("the top ones: keys once per item; Take(0) and Count run none", none && topCounted == 3 && noneCalls == 0
            && s_keyCalls == 6 && firstByCustomer.Id == 2);
        // As .NET's, the items are copied before any key is computed, so a key
        // selector that changes the source doesn't change what comes out.
        s_changing[0] = 1;
        s_changing[1] = 2;
        Check("the top ones are the items before any key ran", Listed(s_changing.AsQuery().OrderBy(arena, static x => { s_changing[0] = 100; return x; }).Take(1), 1));
        var started = Seq.Range(1, 3).Order(arena);
        started.TryFirst(out _);
        Check("Take on an ordered query that has started goes on from there", Listed(started.Take(1), 2));

        // docs:sort-in-loop
        Arena sorting = Arena.Create(1024);
        int top = 0;
        for (int round = 0; round < 1000; round++)
        {
            // Each run copies the items into the arena: reset it after.
            top += s_sales.AsQuery()
                .OrderByDescending(sorting, static o => o.Amount)
                .Take(1).Select(static o => o.Amount).Sum();
            unsafe { sorting.Reset(); } // SAFETY: nothing from it is kept
        }
        // docs:end
        Check("a sort in a loop, its arena reset each run, keeps nothing", top == 300 * 1000 && sorting.Used == 0);
        Section("ordering");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void CheckJoins(Arena arena)
    {
        // The answers are .NET 11's on the same items.
        Check("Join: each match, in the outer then the inner order", Listed(s_sales.AsQuery().Join(arena, s_customers.AsQuery(),
                static o => o.Customer, static c => c.Id, static (o, c) => o.Id * 10 + c.Region), 12, 21, 23, 32, 42, 51, 53, 62)
            && Listed(s_customers.AsQuery().Join(arena, s_sales.AsQuery(),
                static c => c.Id, static o => o.Customer, static (c, o) => c.Region * 10 + o.Id), 12, 15, 24, 26, 21, 23, 32, 35));
        Check("GroupJoin: every outer item, with its matches or none", Listed(s_customers.AsQuery().GroupJoin(arena, s_sales.AsQuery(),
                static c => c.Id, static o => o.Customer, static (c, orders) => orders.Count * 1000 + orders.AsQuery().Sum(static o => o.Amount)),
            2250, 2150, 0, 2420, 2250));
        Check("GroupJoin's matches by foreach", Listed(s_customers.AsQuery().GroupJoin(arena, s_sales.AsQuery(),
                static c => c.Id, static o => o.Customer, static (c, orders) =>
                {
                    int ids = 0;
                    foreach (Order o in orders)
                        ids = ids * 10 + o.Id;
                    return ids;
                }), 25, 46, 0, 13, 25));
        s_joinLog = 0;
        s_sales.AsQuery().Take(2).Join(arena, s_customers.AsQuery().Take(2),
            static o => Logged(2, o.Customer), static c => Logged(1, c.Id), static (o, c) => Logged(3, 0)).Count();
        int joinOrder = s_joinLog;
        s_joinLog = 0;
        int noneJoined = s_sales.AsQuery().Join(arena, NoCustomers().AsQuery(), static o => Logged(2, o.Customer), static c => c.Id, static (o, c) => 1).Count();
        Check("inner keys first, then each outer key and its results; no inner items, no outer keys",
            joinOrder == 11223 && noneJoined == 0 && s_joinLog == 0);
        var joined = s_sales.AsQuery().Join(arena, s_customers.AsQuery(), static o => o.Customer, static c => c.Id, static (o, c) => o.Amount);
        Check("Where and Take after a Join; a Join run twice", Listed(joined.Where(static v => v > 50).Take(3), 120, 300, 75)
            && Listed(joined, 120, 40, 40, 300, 75, 210, 210, 75) && Listed(joined, 120, 40, 40, 300, 75, 210, 210, 75));
        s_joinCalls = 0;
        int noOuter = s_sales.AsQuery().Take(0).Join(arena, s_customers.AsQuery(), static o => o.Customer, static c => Logged(1, c.Id), static (o, c) => 1).Count()
            + s_sales.AsQuery().Take(0).GroupJoin(arena, s_customers.AsQuery(), static o => o.Customer, static c => Logged(1, c.Id), static (o, cs) => 1).Count();
        Check("no outer items: no lookup made, no inner key selector run, as .NET", noOuter == 0 && s_joinCalls == 0);
        s_joinCalls = 0;
        int groupsCounted = s_customers.AsQuery().GroupJoin(arena, s_sales.AsQuery(),
            static c => Logged(2, c.Id), static o => Logged(1, o.Customer), static (c, orders) => Logged(3, 0)).Count();
        Check("GroupJoin's Count runs every selector, as .NET's", groupsCounted == 5 && s_joinCalls == 6 + 5 + 5);
        Section("joins");
    }

    // The bigger sections are methods of their own, not inlined: their
    // queries are structs on the stack, and in Main they would all take room
    // in its frame for as long as Main runs (too much for the 16 KB shadow
    // stack of the microcontrollers and RISC-V).
    public static int Main()
    {
        int[] numbers = { 5, 3, 8, 1, 9, 2, 7, 4 };
        int threshold = Opaque(4);

        Check("Where, Select, Sum", numbers.AsQuery().Where(static x => x % 2 == 0).Select(static x => x * x).Sum() == 64 + 4 + 16);
        Check("Count", numbers.AsQuery().Where(static x => x > 4).Count() == 4);
        Check("Where with state", numbers.AsQuery().Where(threshold, static (t, x) => x > t).Count() == 4);
        Check("Any, All", numbers.AsQuery().Any(static x => x == 9) && !numbers.AsQuery().All(static x => x > 1));
        Check("TryFirst", numbers.AsQuery().Where(static x => x > 7).TryFirst(out int first) && first == 8);
        Check("empty TryFirst", !numbers.AsQuery().Where(static x => x > 100).TryFirst(out _));
        Check("Skip, Take", Seq.Range(1, 10).Skip(2).Take(3).Sum() == 3 + 4 + 5);
        Check("Aggregate", Seq.Range(1, 5).Aggregate(1, static (product, x) => product * x) == 120);
        Section("operators");

        // Count, Skip and Take over a span, list or range don't read the
        // items they don't need. The selector still runs as often as on
        // .NET 11, whose counts these are.
        int[] six = { 1, 2, 3, 4, 5, 6 };
        ArenaList<int> sixList = ArenaList<int>.Create(Arena.Create(256));
        foreach (int x in six)
            sixList.Add(x);
        Check("Select, Count", Selected(six.AsQuery().Select(s_times10).Count(), 6, 6));
        Check("Select, Skip", Selected(six.AsQuery().Select(s_times10).Skip(2).Sum(), 180, 4));
        Check("Select, Skip, Take, Count", Selected(six.AsQuery().Select(s_times10).Skip(2).Take(2).Count(), 2, 2));
        Check("list Select, Skip", Selected(sixList.AsQuery().Select(s_times10).Skip(4).Sum(), 110, 2));
        Check("Range Select, Skip", Selected(Seq.Range(1, 6).Select(s_times10).Skip(3).Sum(), 150, 3));
        Check("Where, Select, Skip", Selected(six.AsQuery().Where(static x => x > 1).Select(s_times10).Skip(2).Sum(), 150, 5));
        Check("Select, Take, Skip", Selected(six.AsQuery().Select(s_times10).Take(2).Skip(1).Sum(), 20, 1));
        Check("counts", six.AsQuery().Count() == 6 && six.AsQuery().Skip(Opaque(4)).Count() == 2
            && six.AsQuery().Skip(100).Count() == 0 && six.AsQuery().Skip(-3).Count() == 6
            && six.AsQuery().Take(-1).Count() == 0 && six.AsQuery().Skip(1).Take(3).Count() == 3
            && Seq.Range(5, Opaque(7)).Skip(2).Count() == 5);
        Check("Skip then read", six.AsQuery().Skip(Opaque(4)).TryFirst(out int fifth) && fifth == 5);
        Check("Range up to int.MaxValue", Seq.Range(int.MaxValue - 1, 2).Skip(1).TryFirst(out int last)
            && last == int.MaxValue && Seq.Range(int.MaxValue, 1).Count() == 1);
        Check("Range from int.MinValue", Seq.Range(int.MinValue, 2).TryFirst(out int lowest) && lowest == int.MinValue);
        ArenaList<int> kept = six.AsQuery().Skip(2).ToList(Arena.Create(256));
        Check("ToList of a known count", kept.Count == 4 && kept.Get(0) == 3 && kept.Get(3) == 6);
        Check("long Sum", new long[] { long.MaxValue - 1, 1 }.AsQuery().Sum() == long.MaxValue);
        Section("shortcuts");

        Check("struct Where, Select", numbers.AsQuery().Where(new Above { Limit = threshold }).Select<Square, long>(new()).Sum() == 25 + 64 + 81 + 49);
        Check("struct Where then lambda Select", numbers.AsQuery().Where(new Above { Limit = 7 }).Select(static x => -x).Sum() == -17);
        Check("lambda Where then struct Select", numbers.AsQuery().Where(static x => x < 3).Select<Square, long>(new()).Sum() == 1 + 4);
        Check("ref struct operator", numbers.AsQuery().Where(new In { Allowed = [2, 9, 100] }).Count() == 2);
        Check("struct Select, Skip runs it only for what's read",
            six.AsQuery().Select<Square, long>(new()).Skip(4).Sum() == 25 + 36);
        Check("struct operators in query syntax's place", numbers.AsQuery().Where(new Above { Limit = 100 }).TryFirst(out _) == false);
        Section("struct operators");

        // Sum straight over a span adds in vector lanes where .NET would:
        // [int.MaxValue, 1, 0 ..., -1 at 9] throws added one by one, not in
        // 4 or 8 lanes (1 and -1 share lane 1 in both), once the span is 4
        // vectors long.
        bool intLanes = AdvSimd.Arm64.IsSupported || Sse2.IsSupported || Avx2.IsSupported;
        int[] lanes = new int[32];
        lanes[0] = int.MaxValue;
        lanes[1] = Opaque(1);
        lanes[9] = -1;
        // Where it goes item by item (no vectors, after Skip, or short) it
        // throws: Guards' sum-one-by-one and sum-short check that.
        Check("Sum in lanes, as .NET", !intLanes || lanes.AsQuery().Sum() == int.MaxValue);
        // Longs: in lanes only with AVX2, 4 to a vector (1 and -1 in lane 1).
        long[] longLanes = new long[16];
        longLanes[0] = long.MaxValue;
        longLanes[1] = Opaque(1);
        longLanes[5] = -1;
        Check("long Sum in lanes, as .NET", !Avx2.IsSupported || longLanes.AsQuery().Sum() == long.MaxValue);
        int[] ramp = new int[1000];
        for (int i = 0; i < ramp.Length; i++)
            ramp[i] = Opaque(i + 1);
        Check("Sum of 1 to 1000", ramp.AsQuery().Sum() == 500500 && ramp.AsQuery().Skip(Opaque(0)).Sum() == 500500);
        bool same = true;
        for (int n = 0; n <= 40; n++)
        {
            int[] ints = new int[n];
            long[] longs = new long[n];
            for (int i = 0; i < n; i++)
            {
                ints[i] = (i * 7919 % 1000 - 500) * Opaque(1000);
                longs[i] = ints[i] * 1_000_000_007L;
            }
            // Skip(0) goes item by item; straight over the span, in vectors.
            same &= ints.AsQuery().Sum() == ints.AsQuery().Skip(0).Sum();
            same &= longs.AsQuery().Sum() == longs.AsQuery().Skip(0).Sum();
            if (n > 3)
            {
                ints[n / 2] = int.MinValue;
                longs[n - 1] = long.MaxValue;
            }
            if (n > 0)
            {
                same &= ints.AsQuery().Min() == ints.AsQuery().Skip(0).Min();
                same &= ints.AsQuery().Max() == ints.AsQuery().Skip(0).Max();
                same &= longs.AsQuery().Min() == longs.AsQuery().Skip(0).Min();
                same &= longs.AsQuery().Max() == longs.AsQuery().Skip(0).Max();
            }
        }
        Check("Min, Max and Sum in vectors as one by one", same);
        Check("Min, Max", numbers.AsQuery().Min() == 1 && numbers.AsQuery().Max() == 9
            && numbers.AsQuery().Where(static x => x > 4).Min() == 5 && Seq.Range(-3, 5).Max() == 1);
        double[] withNaN = { 1, double.NaN, -5 };
        Check("Min with NaN, as .NET", double.IsNaN(withNaN.AsQuery().Min()));
        Check("Max with NaN, as .NET", withNaN.AsQuery().Max() == 1 && double.IsNaN(new double[] { double.NaN, double.NaN }.AsQuery().Max()));
        Section("Sum, Min and Max in vectors");
        int[] many = CheckAsParallel(numbers, threshold);
        CheckLists(numbers, threshold, six, many);
        CheckCollections(numbers, threshold, six);

        int ids = 0;
        foreach (int id in from order in s_orders.AsQuery() where order.Amount > 100 select order.Id)
            ids = ids * 10 + id;
        Check("where and select", ids == 135);
        Check(".NET's own LINQ still works", DotNetLinqStillWorks());
        Section("query syntax");

        var (count, total) = Totals(s_orders, Opaque(7));
        Check("tuple return and deconstruction", count == 2 && total == 420);
        (int, int, int, int) four = (1, 2, 3, 4);
        Check("four elements", four.Item1 + four.Item4 == 5);
        int small = 0;
        foreach (var (customer, amount) in s_orders.AsQuery().Select(static o => (o.Customer, o.Amount)).Where(static p => p.Amount < 100))
            small += customer * amount;
        Check("tuples in a query", small == 3 * 40 + 5 * 75);
        Section("tuples");

        Arena arena = Arena.Create(1024);
        ArenaList<int> odd = numbers.AsQuery().Where(static x => x % 2 == 1).ToList(arena);
        Check("ToList", odd.Count == 5 && odd.Get(0) == 5 && odd.Get(4) == 7);
        Section("keeping results");

        // docs:group-by
        ArenaList<Group<int, Order>> byCustomer =
            s_orders.GroupBy(arena, static o => o.Customer);
        foreach (Group<int, Order> group in byCustomer.AsQuery())
        {
            int sum = group.Items.AsQuery().Select(static o => o.Amount).Sum();
            Console.WriteLine($"customer {group.Key}: total {sum}, "
                + $"count {group.Items.Count}");
        }
        // docs:end
        Check("one group per customer", byCustomer.Count == 3);
        Check("in order of first appearance", byCustomer.Get(0).Key == 7 && byCustomer.Get(2).Key == 5);
        Check("items keep their order", byCustomer.Get(1).Items.Get(0).Id == 2 && byCustomer.Get(1).Items.Get(1).Id == 5);
        Section("grouping");
        CheckAggregates(numbers, arena);
        CheckDistinct(numbers, arena);

        CheckOrdering(arena);
        CheckJoins(arena);

        // docs:allocation-check
        Arena scratch = Arena.Create(1024);
        int expected = RunQueries(numbers, threshold, scratch); // allocates the lambdas
        long before = GC.GetTotalAllocatedBytes();
        int checksum = 0;
        for (int i = 0; i < 1000; i++)
            checksum += RunQueries(numbers, threshold, scratch);
        long allocated = GC.GetTotalAllocatedBytes() - before;
        // docs:end
        Check("same answers every time", checksum == expected * 1000);
        Check("a thousand runs allocate nothing", allocated == 0);

        // docs:capture
        before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 1000; i++)
            checksum += CountAbove(numbers, threshold);
        long captured = GC.GetTotalAllocatedBytes() - before;
        // docs:end
        // At least 16 bytes a call: a closure and a delegate, on any target.
        Check("a capturing lambda allocates on every call", captured >= 16 * 1000);

        // docs:capture-in-scope
        // In an arena's object scope the closure and delegate go into the
        // arena, and each Reset frees them. With DebugChecks on, each Reset
        // also checks that no static field points into the arena: the
        // lambdas the compiler caches in static fields all ran before, so
        // none does.
        Arena.DebugChecks = true;
        Arena frame = Arena.Create(4096, "frame");
        Arena.DebugChecks = false;
        before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 1000; i++)
        {
            Arena.ObjectScope objects;
            // SAFETY: nothing created inside is kept past the Reset.
            unsafe { objects = frame.AllocateObjectsHere(); }
            using (objects)
                checksum += CountAbove(numbers, threshold);
            unsafe { frame.Reset(); } // SAFETY: see above.
        }
        long scoped = GC.GetTotalAllocatedBytes() - before;
        // docs:end
        Check("the same lambda in an object scope leaves nothing behind", scoped == 0);
        Section("allocation");

        Console.WriteLine();
        if (s_failures == 0)
            Console.WriteLine("All checks passed.");
        else
            Console.WriteLine($"{s_failures} checks FAILED.");
        return s_failures;
    }
}
