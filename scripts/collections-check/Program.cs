// Compares zerocore's List<T>, Dictionary<TKey, TValue>, HashSet<T>,
// Queue<T> and Stack<T> (built here in namespace ZeroCollections) with
// .NET's: random sequences of operations, right and wrong, on both. After
// each one: its result or its exception (type and message), Count, Capacity,
// and the items in enumeration order; an enumerator taken before an operation
// must give the same answer after it (the version rules); and Sort must leave
// items that compare equal in .NET's order.
//
// Usage: dotnet run -- [iterations] [seed]

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Frozen;
using BclImmutable = System.Collections.Immutable;
using NetAtomic = System.Collections.Immutable.ImmutableInterlocked;
using ZeroAtomic = ZeroCollections.ImmutableInterlocked;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

static class Program
{
    static Random s_random = new Random(1);
    static int s_failures;
    static long s_checks;

    static int Main(string[] args)
    {
        int iterations = args.Length > 0 ? int.Parse(args[0]) : 2000;
        int seed = args.Length > 1 ? int.Parse(args[1]) : 12345;
        s_random = new Random(seed);
        for (int i = 0; i < iterations && s_failures < 20; i++)
        {
            Run("List<int>", new List<int>(), new ZeroCollections.List<int>(), ListOp, Int);
            Run("List<string>", new List<string>(), new ZeroCollections.List<string>(), ListOp, Str);
            Run("List<Pair>", new List<Pair>(), new ZeroCollections.List<Pair>(), ListOp, PairValue);
            Run("List<double>", new List<double>(), new ZeroCollections.List<double>(), ListOp, Dbl);
            Run("Dictionary<string,int>", new Dictionary<string, int>(), new ZeroCollections.Dictionary<string, int>(), DictOp, Str);
            Run("Dictionary<int,string>", new Dictionary<int, string>(), new ZeroCollections.Dictionary<int, string>(), DictOp, Int);
            Run("HashSet<int>", new HashSet<int>(), new ZeroCollections.HashSet<int>(), SetOp, Int);
            Run("HashSet<string>", new HashSet<string>(), new ZeroCollections.HashSet<string>(), SetOp, Str);
            Run("Queue<int>", new Queue<int>(), new ZeroCollections.Queue<int>(), QueueOp, Int);
            Run("Stack<string>", new Stack<string>(), new ZeroCollections.Stack<string>(), StackOp, Str);
        }
        AlternateKeys(iterations, EqualityComparer<string>.Default);
        AlternateKeys(iterations, StringComparer.OrdinalIgnoreCase);
        AlternateKeys(iterations, StringComparer.InvariantCulture);
        Frozen(iterations);
        Immutable(iterations, EqualityComparer<int>.Default);
        Immutable(iterations, new FewHashes());
        Sequences(iterations);
        BuilderLoops();
        BuilderSnapshots(iterations);
        SortedSnapshots(iterations);
        SortedComparers();
        AtomicSnapshots(iterations);
        for (int i = 0; i < iterations && s_failures < 20; i++)
        {
            int size = s_random.Next(256);
            PairedSort<int>(size, Int);
            PairedSort<double>(size, Dbl);
        }
        Console.WriteLine($"{s_checks} checks, {s_failures} failures");
        return s_failures == 0 ? 0 : 1;
    }

    static void PairedSort<T>(int count, Func<object> next)
    {
        var keys = new T[count];
        var rows = new int[count];
        for (int i = 0; i < count; i++)
        {
            keys[i] = (T)next();
            rows[i] = i;
        }
        var actual = (T[])keys.Clone();
        var positions = (int[])rows.Clone();
        Array.Sort(keys, rows);
        ZeroCollections.ArraySortHelper.SortPairs<T, int>(actual, positions);
        s_checks++;
        if (!keys.AsSpan().SequenceEqual(actual) || !rows.AsSpan().SequenceEqual(positions))
            Fail($"Paired sort of {count} {typeof(T).Name} keys");
    }

    static void AtomicSnapshots(int iterations)
    {
        var map = BclImmutable.ImmutableDictionary<int, int>.Empty;
        var copy = ZeroCollections.ImmutableDictionary<int, int>.Empty;
        var queue = BclImmutable.ImmutableQueue<int>.Empty;
        var fifo = ZeroCollections.ImmutableQueue<int>.Empty;
        var stack = BclImmutable.ImmutableStack<int>.Empty;
        var lifo = ZeroCollections.ImmutableStack<int>.Empty;

        static bool EqualMaps(BclImmutable.ImmutableDictionary<int, int> a,
            ZeroCollections.ImmutableDictionary<int, int> b)
        {
            if (a.Count != b.Count) return false;
            foreach (var pair in a)
                if (!b.TryGetValue(pair.Key, out int n) || n != pair.Value) return false;
            return true;
        }

        for (int i = 0; i < iterations && s_failures < 20; i++)
        {
            var saved = (map, copy);
            int key = s_random.Next(8), n = s_random.Next(5), old = s_random.Next(5);
            int op = s_random.Next(8);
            bool same;
            switch (op)
            {
                case 0:
                    same = NetAtomic.TryAdd(ref map, key, n) == ZeroAtomic.TryAdd(ref copy, key, n);
                    break;
                case 1:
                    same = NetAtomic.TryUpdate(ref map, key, n, old) == ZeroAtomic.TryUpdate(ref copy, key, n, old);
                    break;
                case 2:
                    same = NetAtomic.GetOrAdd(ref map, key, static (k, v) => k + v, n) ==
                        ZeroAtomic.GetOrAdd(ref copy, key, static (k, v) => k + v, n);
                    break;
                case 3:
                    same = NetAtomic.AddOrUpdate(ref map, key, n, static (_, v) => v + 1) ==
                        ZeroAtomic.AddOrUpdate(ref copy, key, n, static (_, v) => v + 1);
                    break;
                case 4:
                    same = NetAtomic.Update(ref map, static (m, k) => m.Remove(k), key) ==
                        ZeroAtomic.Update(ref copy, static (m, k) => m.Remove(k), key);
                    break;
                case 5:
                    same = NetAtomic.TryRemove(ref map, key, out int a) ==
                        ZeroAtomic.TryRemove(ref copy, key, out int b) && a == b;
                    break;
                case 6:
                    NetAtomic.Push(ref stack, n);
                    ZeroAtomic.Push(ref lifo, n);
                    NetAtomic.Enqueue(ref queue, n);
                    ZeroAtomic.Enqueue(ref fifo, n);
                    same = true;
                    break;
                default:
                    same = NetAtomic.TryDequeue(ref queue, out int first) ==
                        ZeroAtomic.TryDequeue(ref fifo, out int head) && first == head &&
                        NetAtomic.TryPop(ref stack, out int last) ==
                        ZeroAtomic.TryPop(ref lifo, out int top) && last == top;
                    break;
            }
            s_checks++;
            if (!same || !EqualMaps(map, copy) || !EqualMaps(saved.map, saved.copy) ||
                (saved.map == map) != (saved.copy == copy) ||
                !System.Linq.Enumerable.SequenceEqual(queue, fifo) ||
                !System.Linq.Enumerable.SequenceEqual(stack, lifo))
                Fail($"ImmutableInterlocked step {i}, operation {op}, key {key}");
        }

        BclImmutable.ImmutableArray<int> expected = default;
        ZeroCollections.ImmutableArray<int> actual = default;
        var empty = BclImmutable.ImmutableArray<int>.Empty;
        var zeroEmpty = ZeroCollections.ImmutableArray<int>.Empty;
        s_checks++;
        if (NetAtomic.InterlockedInitialize(ref expected, default) !=
                ZeroAtomic.InterlockedInitialize(ref actual, default) ||
            NetAtomic.InterlockedInitialize(ref expected, empty) !=
                ZeroAtomic.InterlockedInitialize(ref actual, zeroEmpty) ||
            NetAtomic.Update(ref expected, static a => a.Add(1)) !=
                ZeroAtomic.Update(ref actual, static a => a.Add(1)) ||
            NetAtomic.InterlockedCompareExchange(ref expected, default, empty)[0] !=
                ZeroAtomic.InterlockedCompareExchange(ref actual, default, zeroEmpty)[0] ||
            !System.Linq.Enumerable.SequenceEqual(expected, actual))
            Fail("ImmutableInterlocked default, empty and stale snapshots");

        // Equal values can have different representations. Check both the
        // conditional update and the value returned to the caller.
        var comparer = StringComparer.OrdinalIgnoreCase;
        var names = BclImmutable.ImmutableDictionary.Create<int, string>(null, comparer).Add(1, "Tea");
        var other = ZeroCollections.ImmutableDictionary.Create<int, string>(null, comparer).Add(1, "Tea");
        s_checks++;
        if (NetAtomic.TryUpdate(ref names, 1, "coffee", "tea") !=
                ZeroAtomic.TryUpdate(ref other, 1, "coffee", "tea") ||
            NetAtomic.AddOrUpdate(ref names, 1, "", static (_, _) => "TEA") !=
                ZeroAtomic.AddOrUpdate(ref other, 1, "", static (_, _) => "TEA") ||
            names[1] != other[1])
            Fail("ImmutableInterlocked value comparer");

        BclImmutable.ImmutableDictionary<int, string> missing = null;
        ZeroCollections.ImmutableDictionary<int, string> absent = null;
        s_checks++;
        if (Outcome(() => NetAtomic.TryAdd(ref missing, 0, "")) !=
                Outcome(() => ZeroAtomic.TryAdd(ref absent, 0, "")) ||
            Outcome(() => NetAtomic.GetOrAdd(ref names, 1, (Func<int, string>)null)) !=
                Outcome(() => ZeroAtomic.GetOrAdd(ref other, 1, (Func<int, string>)null)) ||
            Outcome(() => NetAtomic.AddOrUpdate(ref names, 1, "", null)) !=
                Outcome(() => ZeroAtomic.AddOrUpdate(ref other, 1, "", null)) ||
            Outcome(() => NetAtomic.Update(ref expected, null)) !=
                Outcome(() => ZeroAtomic.Update(ref actual, null)))
            Fail("ImmutableInterlocked null argument checks");

        // A null reference is valid for the general Update overload.
        object reference = null, observed = null;
        var value = new object();
        s_checks++;
        if (NetAtomic.Update(ref reference, _ => value) != ZeroAtomic.Update(ref observed, _ => value) ||
            reference != observed ||
            NetAtomic.Update(ref reference, _ => null) != ZeroAtomic.Update(ref observed, _ => null) ||
            reference != observed)
            Fail("ImmutableInterlocked nullable reference");
    }

    static void SortedComparers()
    {
        // Equal keys need not be identical, and value equality is independent
        // of key ordering. Check the spelling visible through each snapshot.
        var ignoreCase = StringComparer.OrdinalIgnoreCase;
        var map = BclImmutable.ImmutableSortedDictionary.Create<string, string>(ignoreCase, ignoreCase)
            .Add("Tea", "small");
        var copy = ZeroCollections.ImmutableSortedDictionary.Create<string, string>(ignoreCase, ignoreCase)
            .Add("Tea", "small");
        var same = copy.Add("tea", "SMALL");
        var changed = copy.SetItem("TEA", "large");
        var expected = map.SetItem("TEA", "large");
        var set = BclImmutable.ImmutableSortedSet.Create<string>(ignoreCase, "Tea", "Soup");
        var members = ZeroCollections.ImmutableSortedSet.Create<string>(ignoreCase, "Tea", "Soup");
        s_checks++;
        if (same != copy || !System.Linq.Enumerable.SequenceEqual(map, same) ||
            !System.Linq.Enumerable.SequenceEqual(expected, changed) ||
            !changed.TryGetKey("tea", out var stored) || stored != "TEA" ||
            !copy.TryGetKey("tea", out stored) || stored != "Tea" ||
            changed.TryGetKey("missing", out stored) || stored != "missing" ||
            !members.TryGetValue("tea", out stored) || stored != "Tea" ||
            !System.Linq.Enumerable.SequenceEqual(set.Intersect(new[] { "TEA" }), members.Intersect(new[] { "TEA" })))
            Fail("Immutable sorted collection key or value comparer");

        // Rebuilding under a comparer that merges conflicting keys must fail
        // without partially replacing the builder's previous contents.
        var before = ZeroCollections.ImmutableSortedDictionary.Create<string, int>(StringComparer.Ordinal)
            .Add("tea", 1).Add("Tea", 2);
        var builder = before.ToBuilder();
        bool rejected = false;
        try { builder.KeyComparer = ignoreCase; }
        catch (ArgumentException) { rejected = true; }
        s_checks++;
        if (!rejected || builder.ToImmutable() != before || builder["tea"] != 1 || builder["Tea"] != 2)
            Fail("Immutable sorted dictionary failed comparer change");
    }

    static void SortedSnapshots(int iterations)
    {
        var ascending = Comparer<int>.Default;
        var descending = Comparer<int>.Create((a, b) => b.CompareTo(a));
        var map = BclImmutable.ImmutableSortedDictionary<int, int>.Empty;
        var actual = ZeroCollections.ImmutableSortedDictionary<int, int>.Empty;
        var set = BclImmutable.ImmutableSortedSet<int>.Empty;
        var members = ZeroCollections.ImmutableSortedSet<int>.Empty;
        var saved = (map, actual, set, members);

        static bool Same<T>(IEnumerable<T> expected, IEnumerable<T> observed) =>
            System.Linq.Enumerable.SequenceEqual(expected, observed);

        for (int i = 0; i < iterations; i++)
        {
            if (i % 41 == 0) saved = (map, actual, set, members);
            if (i % 41 == 38) (map, actual, set, members) = saved;
            int key = s_random.Next(-96, 97);
            int[] other = { key, -key, key, i % 11 };
            int op = s_random.Next(12);
            switch (op)
            {
                case 0:
                    var comparer = set.KeyComparer == ascending ? descending : ascending;
                    map = map.WithComparers(comparer);
                    actual = actual.WithComparers(comparer);
                    set = set.WithComparer(comparer);
                    members = members.WithComparer(comparer);
                    break;
                case 1:
                    var edits = actual.ToBuilder();
                    var changes = members.ToBuilder();
                    edits[key] = i;
                    changes.UnionWith(other);
                    actual = edits.ToImmutable();
                    members = changes.ToImmutable();
                    edits.Clear();
                    changes.Clear();
                    map = map.SetItem(key, i);
                    set = set.Union(other);
                    break;
                case 2:
                    set = set.SymmetricExcept(other);
                    members = members.SymmetricExcept(other);
                    break;
                case 3:
                case 4:
                case 5:
                    map = map.Remove(key);
                    actual = actual.Remove(key);
                    set = set.Remove(key);
                    members = members.Remove(key);
                    break;
                default:
                    map = map.SetItem(key, i);
                    actual = actual.SetItem(key, i);
                    set = set.Add(key);
                    members = members.Add(key);
                    break;
            }

            int rank = members.IndexOf(key);
            s_checks++;
            if (!Same(map, actual) || !Same(set, members) ||
                !Same(saved.map, saved.actual) || !Same(saved.set, saved.members) ||
                !Same(map.Keys, actual.Keys) || !Same(map.Values, actual.Values) ||
                !Same(set.Reverse(), members.Reverse()) || set.IndexOf(key) != rank ||
                set.Min != members.Min || set.Max != members.Max ||
                (rank >= 0 && members.ItemRef(rank) != key) ||
                (map.ContainsKey(key) && map[key] != actual.ValueRef(key)) ||
                !Same(set.Intersect(other), members.Intersect(other)) ||
                !Same(set.Except(other), members.Except(other)) ||
                set.IsProperSupersetOf(other) != members.IsProperSupersetOf(other) ||
                set.IsSubsetOf(other) != members.IsSubsetOf(other) ||
                set.IsProperSubsetOf(other) != members.IsProperSubsetOf(other) ||
                set.SetEquals(other) != members.SetEquals(other))
            {
                Fail($"Immutable sorted collections at step {i}, op {op}, key {key}, rank {rank}");
                return;
            }
        }
    }

    // What a loop over a builder does after each kind of edit.
    static void BuilderLoops()
    {
        var other = EqualityComparer<int>.Create((a, b) => a == b, x => x & 7);
        var down = Comparer<int>.Create((a, b) => b.CompareTo(a));
        KeyValuePair<int, int>[] fine = { new(5, 5) }, bad = { new(5, 5), new(1, 9) };
        var both = new (string, Action<dynamic, bool>)[]
        {
            ("Clear", (b, _) => b.Clear()),
            ("Remove", (b, _) => b.Remove(1)),
            ("Remove missing", (b, _) => b.Remove(9)),
            ("ToImmutable", (b, _) => b.ToImmutable()),
            ("same KeyComparer", (b, _) => b.KeyComparer = b.KeyComparer),
            ("KeyComparer", (b, sorted) => { if (sorted) b.KeyComparer = down; else b.KeyComparer = other; }),
        };
        var maps = new (string, Action<dynamic, bool>)[]
        {
            ("set", (b, _) => b[1] = 7), ("set same", (b, _) => b[1] = 1), ("set new", (b, _) => b[4] = 4),
            ("Add", (b, _) => b.Add(4, 4)), ("Add same", (b, _) => b.Add(1, 1)), ("Add bad", (b, _) => b.Add(1, 7)),
            ("AddRange", (b, _) => b.AddRange(fine)), ("AddRange none", (b, _) => b.AddRange(new KeyValuePair<int, int>[0])),
            ("AddRange bad", (b, _) => b.AddRange(bad)), ("AddRange self", (b, _) => b.AddRange(b)),
            ("RemoveRange", (b, _) => b.RemoveRange(new[] { 1, 9 })), ("RemoveRange Keys", (b, _) => b.RemoveRange(b.Keys)),
            ("ValueComparer", (b, _) => b.ValueComparer = other), ("same ValueComparer", (b, _) => b.ValueComparer = b.ValueComparer),
        };
        var sets = new (string, Action<dynamic, bool>)[]
        {
            ("Add", (b, _) => b.Add(4)), ("Add same", (b, _) => b.Add(1)),
            ("UnionWith", (b, _) => b.UnionWith(new[] { 1, 6 })), ("UnionWith none", (b, _) => b.UnionWith(new int[0])),
            ("UnionWith self", (b, _) => b.UnionWith(b)), ("ExceptWith self", (b, _) => b.ExceptWith(b)),
            ("IntersectWith self", (b, _) => b.IntersectWith(b)), ("SymmetricExceptWith self", (b, _) => b.SymmetricExceptWith(b)),
            ("SymmetricExceptWith", (b, _) => b.SymmetricExceptWith(new[] { 1, 8 })),
        };
        static string Try(Func<object> f) { try { return f()?.ToString(); } catch (Exception e) { return e.GetType().Name; } }
        static string Loop<T>(IEnumerable<T> b, Action<dynamic, bool> edit, bool sorted, bool own)
        {
            // The builder's own enumerator, or the interface's.
            IEnumerator Start() => own ? (IEnumerator)((dynamic)b).GetEnumerator() : b.GetEnumerator();
            IEnumerator open = Start(), fresh = Start();
            open.MoveNext();
            var keys = (b as IDictionary<int, int>) == null ? null : ((IEnumerable<int>)((dynamic)b).Keys).GetEnumerator();
            string text = Try(() => { edit(b, sorted); return "edited"; }) + " " + Try(() => open.MoveNext()) + " " +
                Try(() => fresh.MoveNext()) + " " + (keys == null ? "" : Try(() => keys.MoveNext()));
            open.Reset();
            return text + " " + open.MoveNext() + " " + System.Linq.Enumerable.Count(b);
        }
        void Same<T>(string name, bool sorted, Func<IEnumerable<T>> net, Func<IEnumerable<T>> zero, (string, Action<dynamic, bool>)[] more)
        {
            foreach (bool own in new[] { true, false })
            foreach (var (what, edit) in System.Linq.Enumerable.Concat(both, more))
            {
                string expected = Loop(net(), edit, sorted, own), actual = Loop(zero(), edit, sorted, own);
                s_checks++;
                if (expected != actual) Fail($"A loop over the {name} builder ({(own ? "own" : "interface")}) after {what}: [{expected}] vs [{actual}]");
            }
        }
        static IEnumerable<KeyValuePair<int, int>> Map(IDictionary<int, int> b) { b[1] = 1; b[2] = 2; b[3] = 3; return b; }
        static IEnumerable<int> Set(ISet<int> b) { b.Add(1); b.Add(2); b.Add(3); return b; }
        Same("dictionary", false, () => Map(BclImmutable.ImmutableDictionary.CreateBuilder<int, int>()),
            () => Map(ZeroCollections.ImmutableDictionary.CreateBuilder<int, int>()), maps);
        Same("sorted dictionary", true, () => Map(BclImmutable.ImmutableSortedDictionary.CreateBuilder<int, int>()),
            () => Map(ZeroCollections.ImmutableSortedDictionary.CreateBuilder<int, int>()), maps);
        Same("set", false, () => Set(BclImmutable.ImmutableHashSet.CreateBuilder<int>()),
            () => Set(ZeroCollections.ImmutableHashSet.CreateBuilder<int>()), sets);
        Same("sorted set", true, () => Set(BclImmutable.ImmutableSortedSet.CreateBuilder<int>()),
            () => Set(ZeroCollections.ImmutableSortedSet.CreateBuilder<int>()), sets);
    }

    // Builders change their own nodes in place. Nothing published before
    // may change: not a snapshot, nor an enumeration already started.
    static void BuilderSnapshots(int iterations)
    {
        var collide = EqualityComparer<int>.Create((a, b) => a == b, x => x & 7);
        var map = ZeroCollections.ImmutableDictionary.CreateBuilder<int, int>(collide);
        var sorted = ZeroCollections.ImmutableSortedDictionary.CreateBuilder<int, int>();
        var set = ZeroCollections.ImmutableHashSet.CreateBuilder<int>(collide);
        var ordered = ZeroCollections.ImmutableSortedSet.CreateBuilder<int>();
        var list = ZeroCollections.ImmutableList.CreateBuilder<int>();
        var model = new SortedDictionary<int, int>();
        var items = new List<int>();
        var saved = new Queue<(Func<bool> Same, IEnumerator<KeyValuePair<int, int>> Open, int Left)>();

        for (int i = 0; i < iterations; i++)
        {
            int key = s_random.Next(200), op = s_random.Next(16);
            if (op < 10)
            {
                map[key] = i;
                sorted[key] = i;
                bool added = !model.ContainsKey(key);
                if (set.Add(key) != added || ordered.Add(key) != added) Fail("Builder Add result");
                model[key] = i;
                int at = s_random.Next(items.Count + 1);
                list.Insert(at, i);
                items.Insert(at, i);
                if (items.Count > 300) { list.Clear(); items.Clear(); }
            }
            else if (op < 13)
            {
                bool removed = model.Remove(key);
                if (map.Remove(key) != removed || sorted.Remove(key) != removed ||
                    set.Remove(key) != removed || ordered.Remove(key) != removed) Fail("Builder Remove result");
                if (items.Count > 0)
                {
                    int at = s_random.Next(items.Count);
                    list.RemoveAt(at);
                    items.RemoveAt(at);
                }
            }
            else if (op == 13 && items.Count > 0)
            {
                int at = s_random.Next(items.Count);
                list[at] = -i;
                items[at] = -i;
            }
            else if (op == 14)
            {
                int[] more = { key, key + 1, key };
                set.UnionWith(more);
                ordered.UnionWith(more);
                foreach (int k in more) { map[k] = k; sorted[k] = k; model[k] = k; }
            }
            else
            {
                // Publish, and keep the expected contents beside it.
                var pairs = new List<KeyValuePair<int, int>>(model).ToArray();
                var keys = new List<int>(model.Keys).ToArray();
                var values = items.ToArray();
                var (a, b, c, d, e) = (map.ToImmutable(), sorted.ToImmutable(), set.ToImmutable(),
                    ordered.ToImmutable(), list.ToImmutable());
                var open = (IEnumerator<KeyValuePair<int, int>>)a.GetEnumerator();
                if (pairs.Length > 0) open.MoveNext();
                saved.Enqueue((() =>
                {
                    if (a.Count != pairs.Length || c.Count != keys.Length ||
                        !System.Linq.Enumerable.SequenceEqual(b, pairs) ||
                        !System.Linq.Enumerable.SequenceEqual(d, keys) ||
                        !System.Linq.Enumerable.SequenceEqual(e, values)) return false;
                    foreach (var pair in pairs)
                        if (!a.TryGetValue(pair.Key, out int v) || v != pair.Value || !c.Contains(pair.Key)) return false;
                    return true;
                }, open, Math.Max(pairs.Length - 1, 0)));
                if (saved.Count > 6)
                {
                    var old = saved.Dequeue();
                    s_checks++;
                    if (!old.Same()) Fail("Builder changed a published version");
                    int left = 0;
                    while (old.Open.MoveNext()) left++;
                    if (left != old.Left) Fail("Builder changed an open enumeration");
                }
            }
            s_checks++;
            if (map.Count != model.Count || set.Count != model.Count || ordered.Count != model.Count ||
                sorted.Count != model.Count || list.Count != items.Count ||
                model.ContainsKey(key) != map.ContainsKey(key) || model.ContainsKey(key) != set.Contains(key) ||
                (model.TryGetValue(key, out int now) && (map[key] != now || sorted[key] != now)))
                Fail("Builder contents");
        }
    }

    static void Sequences(int iterations)
    {
        var list = System.Collections.Immutable.ImmutableList<int>.Empty;
        var actual = ZeroCollections.ImmutableList<int>.Empty;
        var queue = System.Collections.Immutable.ImmutableQueue<int>.Empty;
        var waiting = ZeroCollections.ImmutableQueue<int>.Empty;
        var stack = System.Collections.Immutable.ImmutableStack<int>.Empty;
        var history = ZeroCollections.ImmutableStack<int>.Empty;
        var saved = (list, actual, queue, waiting, stack, history);

        static bool Same(IEnumerable<int> expected, IEnumerable<int> observed) =>
            System.Linq.Enumerable.SequenceEqual(expected, observed);

        for (int i = 0; i < iterations; i++)
        {
            if (i % 37 == 0) saved = (list, actual, queue, waiting, stack, history);
            if (i % 37 == 34) (list, actual, queue, waiting, stack, history) = saved;
            int key = s_random.Next(-12, 13);
            int index = s_random.Next(list.Count + 1);
            int count = s_random.Next(list.Count - index + 1);
            int op = s_random.Next(10);
            switch (op)
            {
                case 0:
                    list = list.Insert(index, key);
                    actual = actual.Insert(index, key);
                    break;
                case 1:
                    list = list.RemoveRange(index, count);
                    actual = actual.RemoveRange(index, count);
                    break;
                case 2:
                    list = list.Reverse(index, count);
                    actual = actual.Reverse(index, count);
                    break;
                case 3:
                    list = list.Sort(index, count, null);
                    actual = actual.Sort(index, count, null);
                    break;
                case 4:
                    list = list.InsertRange(index, saved.list.GetRange(0, Math.Min(9, saved.list.Count)));
                    actual = actual.InsertRange(index, saved.actual.GetRange(0, Math.Min(9, saved.actual.Count)));
                    break;
                case 5:
                    list = list.RemoveAll(x => x == key);
                    actual = actual.RemoveAll(x => x == key);
                    break;
                case 6 when count > 0:
                    list = list.SetItem(index, key);
                    actual = actual.SetItem(index, key);
                    break;
                case 7:
                    var edits = actual.ToBuilder();
                    edits.InsertRange(index, saved.actual.GetRange(0, Math.Min(4, saved.actual.Count)));
                    actual = edits.ToImmutable();
                    edits.Clear();
                    list = list.InsertRange(index, saved.list.GetRange(0, Math.Min(4, saved.list.Count)));
                    break;
                default:
                    int[] more = { key, 0, key, -key };
                    list = list.AddRange(more);
                    actual = actual.AddRange(more);
                    break;
            }
            if (list.Count > 256)
            {
                list = list.GetRange(31, 80);
                actual = actual.GetRange(31, 80);
            }

            bool ok = true;
            if (queue.IsEmpty || s_random.Next(2) == 0)
            {
                queue = queue.Enqueue(key);
                waiting = waiting.Enqueue(key);
                stack = stack.Push(key);
                history = history.Push(key);
            }
            else
            {
                queue = queue.Dequeue(out int a);
                waiting = waiting.Dequeue(out int b);
                stack = stack.Pop(out int c);
                history = history.Pop(out int d);
                ok = a == b && c == d;
            }
            // Equal keys may have different valid hits in the sorted range.
            var sorted = actual.Sort();
            int hit = sorted.BinarySearch(key);
            int expected = list.Sort().BinarySearch(key);
            ok &= expected < 0 ? hit == expected : hit >= 0 && sorted[hit] == key;
            s_checks++;
            if (!ok || list.Count != actual.Count || list.IndexOf(key) != actual.IndexOf(key) ||
                !Same(list, actual) || !Same(stack, history) || !Same(queue, waiting) ||
                !Same(saved.list, saved.actual) || !Same(saved.stack, saved.history) ||
                !Same(saved.queue, saved.waiting))
            {
                Fail($"Immutable sequences at step {i}, op {op}, key {key}, index {index}, count {count}");
                return;
            }
        }
    }

    sealed class FewHashes : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => x == y;
        public int GetHashCode(int key) => key % 5;
    }

    // Branch from older versions some of the time. Verify both branches,
    // including the entries whose hashes collide across AVL rotations.
    static void Immutable(int iterations, IEqualityComparer<int> comparer)
    {
        var map = System.Collections.Immutable.ImmutableDictionary.Create<int, int>(comparer);
        var actual = ZeroCollections.ImmutableDictionary.Create<int, int>(comparer);
        var set = System.Collections.Immutable.ImmutableHashSet.Create(comparer);
        var members = ZeroCollections.ImmutableHashSet.Create(comparer);
        var array = System.Collections.Immutable.ImmutableArray<int>.Empty;
        var items = ZeroCollections.ImmutableArray<int>.Empty;
        var saved = (map, actual, set, members, array, items);

        for (int i = 0; i < iterations; i++)
        {
            if (i % 29 == 0) saved = (map, actual, set, members, array, items);
            if (i % 29 == 26) (map, actual, set, members, array, items) = saved;
            int key = s_random.Next(-96, 97);
            if (s_random.Next(3) == 0)
            {
                map = map.Remove(key);
                actual = actual.Remove(key);
                set = set.Remove(key);
                members = members.Remove(key);
            }
            else
            {
                map = map.SetItem(key, i);
                actual = actual.SetItem(key, i);
                set = set.Add(key);
                members = members.Add(key);
            }
            int[] other = { key, key, -key, i % 9 };
            if (i % 11 == 0)
            {
                set = set.SymmetricExcept(other);
                members = members.SymmetricExcept(other);
            }
            int index = s_random.Next(items.Length + 1);
            if (i % 5 == 0)
            {
                array = array.InsertRange(index, other);
                items = items.InsertRange(index, other);
            }
            else if (i % 5 == 1)
            {
                array = array.RemoveRange(other);
                items = items.RemoveRange(other);
            }
            else if (i % 5 == 2 && index < items.Length)
            {
                array = array.SetItem(index, key);
                items = items.SetItem(index, key);
            }
            else if (i % 5 == 3)
            {
                array = array.Sort();
                items = items.Sort();
            }
            else
            {
                int count = s_random.Next(items.Length - index + 1);
                array = array.RemoveRange(index, count);
                items = items.RemoveRange(index, count);
            }

            if (i % 29 == 27)
            {
                // Publish a snapshot and reuse the builder. The subsequent
                // clear must leave both the snapshot and its parent intact.
                var editMap = actual.ToBuilder();
                var editSet = members.ToBuilder();
                var editArray = items.ToBuilder();
                editMap[key] = -i;
                editSet.UnionWith(other);
                editArray.AddRange(other);
                actual = editMap.ToImmutable();
                members = editSet.ToImmutable();
                items = editArray.ToImmutable();
                editMap.Clear();
                editSet.Clear();
                editArray.Clear();
                map = map.SetItem(key, -i);
                set = set.Union(other);
                array = array.AddRange(other);
            }

            static bool Matches(System.Collections.Immutable.ImmutableDictionary<int, int> expected,
                ZeroCollections.ImmutableDictionary<int, int> observed)
            {
                if (expected.Count != observed.Count) return false;
                foreach (var pair in expected)
                    if (!observed.TryGetValue(pair.Key, out int value) || value != pair.Value) return false;
                return true;
            }
            s_checks++;
            if (!Matches(map, actual) || !Matches(saved.map, saved.actual) ||
                !set.SetEquals(members) || !saved.set.SetEquals(saved.members) ||
                !items.AsSpan().SequenceEqual(array.AsSpan()) ||
                !saved.items.AsSpan().SequenceEqual(saved.array.AsSpan()) ||
                set.IsProperSupersetOf(other) != members.IsProperSupersetOf(other) ||
                set.IsProperSubsetOf(other) != members.IsProperSubsetOf(other) ||
                set.SetEquals(other) != members.SetEquals(other) ||
                !set.Intersect(other).SetEquals(members.Intersect(other)))
            {
                Fail($"Immutable collections, {comparer}, operation {i}, key {key}");
                return;
            }
        }
    }

    static void Frozen(int iterations)
    {
        for (int round = 0; round < iterations; round++)
        {
            var comparer = (round & 1) == 0 ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            string Word() => (s_random.Next(2) == 0 ? "é" : "É") + s_random.Next(110);
            var keys = new string[s_random.Next(200)];
            var pairs = new KeyValuePair<string, int>[keys.Length];
            for (int i = 0; i < keys.Length; i++)
                pairs[i] = KeyValuePair.Create(keys[i] = Word(), i);
            var expected = pairs.ToFrozenDictionary(comparer);
            var map = ZeroCollections.FrozenDictionary.ToFrozenDictionary(pairs, comparer);
            var names = keys.ToFrozenSet(comparer);
            var set = ZeroCollections.FrozenSet.Create(comparer, keys);
            var spanMap = map.GetAlternateLookup<ReadOnlySpan<char>>();
            var spanSet = set.GetAlternateLookup<ReadOnlySpan<char>>();
            var other = new string[s_random.Next(150)];
            for (int i = 0; i < other.Length; i++) other[i] = Word();
            bool ok = map.Count == expected.Count && names.Count == set.Count &&
                set.IsSubsetOf(other) == names.IsSubsetOf(other) &&
                set.IsSupersetOf(other) == names.IsSupersetOf(other) &&
                set.IsProperSubsetOf(other) == names.IsProperSubsetOf(other) &&
                set.IsProperSupersetOf(other) == names.IsProperSupersetOf(other) &&
                set.SetEquals(other) == names.SetEquals(other) && set.Overlaps(other) == names.Overlaps(other);
            foreach (var pair in expected)
                ok &= map.TryGetValue(pair.Key, out int v) && v == pair.Value && set.Contains(pair.Key);
            foreach (string key in other)
            {
                var slice = ("#" + key).AsSpan(1);
                ok &= expected.TryGetValue(key, out int a) == spanMap.TryGetValue(slice, out int b) &&
                    a == b && names.TryGetValue(key, out var x) == spanSet.TryGetValue(slice, out var y) && x == y;
            }
            s_checks++;
            if (!ok) { Fail($"Frozen collections at round {round} with {comparer}"); return; }
        }
    }

    // Keep the same views across growth, deletion and slot reuse.
    static void AlternateKeys(int iterations, IEqualityComparer<string> comparer)
    {
        var map = new Dictionary<string, int>(comparer);
        var copy = new ZeroCollections.Dictionary<string, int>(comparer);
        var set = new HashSet<string>(comparer);
        var other = new ZeroCollections.HashSet<string>(comparer);
        var keys = map.GetAlternateLookup<ReadOnlySpan<char>>();
        var alt = copy.GetAlternateLookup<ReadOnlySpan<char>>();
        var names = set.GetAlternateLookup<ReadOnlySpan<char>>();
        var items = other.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int i = 0; i < iterations; i++)
        {
            int n = s_random.Next(64);
            string key = n == 0 ? "" : (s_random.Next(2) == 0 ? "Å" : "å") + n;
            var token = ("#" + key).AsSpan(1);
            bool ok = true;
            switch (s_random.Next(10))
            {
                case 0:
                    map[key] = copy[key] = i;
                    ok = set.Add(key) == other.Add(key);
                    break;
                case 1:
                    keys[token] = alt[token] = i;
                    ok = names.Add(token) == items.Add(token);
                    break;
                case 2:
                    ok = keys.TryAdd(token, i) == alt.TryAdd(token, i) &&
                        names.Add(token) == items.Add(token);
                    break;
                case 3:
                    ok = keys.Remove(token, out var a, out int b) == alt.Remove(token, out var c, out int d) &&
                        a == c && b == d && names.Remove(token) == items.Remove(token);
                    break;
                case 4:
                    ok = map.Remove(key) == copy.Remove(key) && set.Remove(key) == other.Remove(key);
                    break;
                case 5:
                    map.TrimExcess(); copy.TrimExcess(); set.TrimExcess(); other.TrimExcess();
                    break;
                case 6:
                    ok = keys.ContainsKey(token) == alt.ContainsKey(token) && names.Contains(token) == items.Contains(token);
                    break;
                case 7:
                    ok = keys.Remove(token) == alt.Remove(token);
                    break;
                case 8:
                    ref int original = ref CollectionsMarshal.GetValueRefOrAddDefault(keys, token, out bool existed);
                    ref int slot = ref ZeroCollections.CollectionsMarshal.GetValueRefOrAddDefault(alt, token, out bool found);
                    ok = existed == found && original == slot;
                    original++;
                    slot++;
                    break;
                case 9:
                    ref int expected = ref CollectionsMarshal.GetValueRefOrNullRef(keys, token);
                    ref int actual = ref ZeroCollections.CollectionsMarshal.GetValueRefOrNullRef(alt, token);
                    ok = Unsafe.IsNullRef(ref expected) == Unsafe.IsNullRef(ref actual);
                    if (ok && !Unsafe.IsNullRef(ref actual))
                    {
                        ok = expected == actual;
                        expected = actual = i;
                    }
                    break;
            }
            s_checks++;
            if (!ok || map.Count != copy.Count || set.Count != other.Count ||
                keys.TryGetValue(token, out var k, out var v) != alt.TryGetValue(token, out var x, out var y) ||
                k != x || v != y ||
                names.TryGetValue(token, out var s) != items.TryGetValue(token, out var t) || s != t ||
                map.ContainsKey(key) != copy.ContainsKey(key) || set.Contains(key) != other.Contains(key))
            {
                Fail($"Alternate key '{key}' with {comparer} at step {i}");
                return;
            }
        }
    }

    // A struct that sorts by Key alone, so Sort's order of equal keys shows.
    public readonly struct Pair : IComparable<Pair>
    {
        public readonly int Key, Tag;
        public Pair(int key, int tag) { Key = key; Tag = tag; }
        public int CompareTo(Pair other) => Key.CompareTo(other.Key);
        public override string ToString() => Key + ":" + Tag;
    }

    static object Int() => s_random.Next(4) == 0 ? s_random.Next(-3, 3) : s_random.Next(40);
    static object Str() => s_random.Next(12) == 0 ? null : ((char)('a' + s_random.Next(12))).ToString() + (s_random.Next(3) == 0 ? "x" : "");
    static object PairValue() => new Pair(s_random.Next(6), s_random.Next(1000));
    static object Dbl()
    {
        switch (s_random.Next(8))
        {
            case 0: return double.NaN;
            case 1: return -0.0;
            case 2: return 0.0;
            case 3: return BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8000000000123));
            default: return (double)s_random.Next(-5, 5);
        }
    }

    static string Show(object value)
    {
        if (value == null) return "null";
        if (value is double d) return BitConverter.DoubleToInt64Bits(d).ToString("X");
        if (value is string s) return "\"" + s + "\"";
        if (value is bool b) return b ? "true" : "false";
        if (value is IEnumerable e && value is not string)
        {
            var sb = new StringBuilder("[");
            foreach (object item in e) sb.Append(Show(item)).Append(',');
            return sb.Append(']').ToString();
        }
        var t = value.GetType();
        if (t.IsGenericType && t.Name.StartsWith("KeyValuePair"))
            return "(" + Show(t.GetProperty("Key").GetValue(value)) + "=" + Show(t.GetProperty("Value").GetValue(value)) + ")";
        return value.ToString();
    }

    static string Outcome(Func<object> f)
    {
        try
        {
            object r = f();
            return "ok " + Show(r);
        }
        catch (Exception e)
        {
            return e.GetType().Name + ": " + e.Message;
        }
    }

    static string State(dynamic c)
    {
        string capacity = Outcome(() => (object)c.Capacity);
        return $"count {c.Count} capacity {capacity} items {Show((IEnumerable)c)}";
    }

    delegate object Op(dynamic c, int op, object[] args, Func<object> value);

    static void Run(string name, object netCollection, object zeroCollection, Op op, Func<object> value)
    {
        dynamic net = netCollection, zero = zeroCollection;
        var log = new StringBuilder();
        int steps = s_random.Next(1, 60);
        for (int step = 0; step < steps; step++)
        {
            int code = s_random.Next(64);
            int seed = s_random.Next();
            var args = new object[6];
            for (int k = 0; k < args.Length; k++)
                args[k] = s_random.Next(3) == 0 ? s_random.Next(-2, 12) : s_random.Next(0, 8);

            // An enumerator from before the operation, sometimes.
            bool probe = s_random.Next(5) == 0;
            IEnumerator netEnum = null, zeroEnum = null;
            string netFirst = "", zeroFirst = "";
            if (probe)
            {
                netEnum = ((IEnumerable)net).GetEnumerator();
                zeroEnum = ((IEnumerable)zero).GetEnumerator();
                netFirst = Outcome(() => netEnum.MoveNext());
                zeroFirst = Outcome(() => zeroEnum.MoveNext());
            }

            var rn = new Random(seed);
            var rz = new Random(seed);
            log.Append($"[{code} {seed}] ");
            string a = Outcome(() => op((object)net, code, args, (Func<object>)(() => WithRandom(rn, value))));
            string b = Outcome(() => op((object)zero, code, args, (Func<object>)(() => WithRandom(rz, value))));
            s_checks++;
            if (a != b)
            {
                Fail($"{name} step {step} op {code}: .NET {a} / zero {b}\n  before: {log}");
                return;
            }
            string sa = State(net), sb = State(zero);
            log.Append($"<{Outcome(() => (object)net.Count)}/{Outcome(() => (object)net.Capacity)}> ");
            s_checks++;
            if (sa != sb)
            {
                Fail($"{name} step {step} op {code} state:\n  .NET {sa}\n  zero {sb}\n  ops: {log}");
                return;
            }
            if (probe)
            {
                string na = netFirst + " / " + Outcome(() => netEnum.MoveNext()) + " / " + Outcome(() => netEnum.Current);
                string nb = zeroFirst + " / " + Outcome(() => zeroEnum.MoveNext()) + " / " + Outcome(() => zeroEnum.Current);
                s_checks++;
                if (na != nb)
                {
                    Fail($"{name} step {step} op {code} enumerator across it: .NET {na} / zero {nb}\n  ops: {log}");
                    return;
                }
            }
        }
    }

    static object WithRandom(Random r, Func<object> value)
    {
        Random saved = s_random;
        s_random = r;
        try { return value(); }
        finally { s_random = saved; }
    }

    static void Fail(string what)
    {
        s_failures++;
        Console.WriteLine("FAIL " + what);
    }

    static int I(object o) => (int)o;

    // ---- List ----

    static object ListOp(dynamic l, int op, object[] a, Func<object> v)
    {
        bool isZero = ((object)l).GetType().Namespace == "ZeroCollections";
        switch (op % 40)
        {
            case 0: case 1: case 2: case 3: case 4: case 5: l.Add((dynamic)v()); return null;
            case 6: l.Insert(I(a[0]), (dynamic)v()); return null;
            case 7: return l.Remove((dynamic)v());
            case 8: l.RemoveAt(I(a[0])); return null;
            case 9: l.RemoveRange(I(a[0]), I(a[1])); return null;
            case 10: return l[I(a[0])];
            case 11: l[I(a[0])] = (dynamic)v(); return null;
            case 12: return l.IndexOf((dynamic)v());
            case 13: return l.IndexOf((dynamic)v(), I(a[0]));
            case 14: return l.IndexOf((dynamic)v(), I(a[0]), I(a[1]));
            case 15: return l.LastIndexOf((dynamic)v());
            case 16: return l.LastIndexOf((dynamic)v(), I(a[0]), I(a[1]));
            case 17: return l.Contains((dynamic)v());
            case 18: l.Sort(); return null;
            case 19: l.Reverse(I(a[0]), I(a[1])); return null;
            case 20: l.Clear(); return null;
            case 21: return l.GetRange(I(a[0]), I(a[1]));
            case 22: return l.ToArray();
            case 23: l.Capacity = I(a[0]); return null;
            case 24: l.TrimExcess(); return null;
            case 25: return l.EnsureCapacity(I(a[0]) * 3);
            case 26: { var items = Items(l, v, a); l.AddRange(items); return null; }
            case 27: { var items = Items(l, v, a); l.InsertRange(I(a[0]), items); return null; }
            case 28: return l.BinarySearch((dynamic)v());
            case 29: l.Sort(I(a[0]), I(a[1]), null); return null;
            case 30: { object probe = v(); return RemoveAll(l, probe); }
            case 31: { object probe = v(); return FindIndex(l, probe, I(a[0]), I(a[1])); }
            case 32: { object probe = v(); return FindLastIndex(l, probe, I(a[0]) - 1, I(a[1])); }
            case 33: { var dest = MakeArray(l, I(a[0])); l.CopyTo(dest, I(a[1])); return dest; }
            case 34: l.Reverse(); return null;
            case 35: { object probe = v(); return l.LastIndexOf((dynamic)probe, I(a[0])); }
            case 36: SortByComparison(l); return null;
            case 37: { l.AddRange(l); return null; }
            case 38: { l.InsertRange(I(a[0]), l); return null; }
            default: return isZero ? ZeroNew(l, a, v) : NetNew(l, a, v);
        }
    }

    // A collection of a few values: a List (an ICollection) or a lazy sequence.
    static IEnumerable<T> Items<T>(List<T> l, Func<object> v, object[] a) => MakeItems<T>(v, a);
    static IEnumerable<T> Items<T>(ZeroCollections.List<T> l, Func<object> v, object[] a) => MakeItems<T>(v, a);
    static IEnumerable<T> MakeItems<T>(Func<object> v, object[] a)
    {
        int n = I(a[2]) % 6;
        var items = new T[Math.Max(n, 0)];
        for (int i = 0; i < items.Length; i++) items[i] = (T)v();
        if (I(a[3]) % 2 == 0) return items;
        return Lazy(items);
    }
    static IEnumerable<T> Lazy<T>(T[] items) { foreach (T item in items) yield return item; }

    static T[] MakeArray<T>(List<T> l, int n) => new T[Math.Max(n, 0) + 2];
    static T[] MakeArray<T>(ZeroCollections.List<T> l, int n) => new T[Math.Max(n, 0) + 2];

    static int RemoveAll<T>(List<T> l, object probe) => l.RemoveAll(x => EqualityComparer<T>.Default.Equals(x, (T)probe) || x?.GetHashCode() % 3 == 0);
    static int RemoveAll<T>(ZeroCollections.List<T> l, object probe) => l.RemoveAll(x => EqualityComparer<T>.Default.Equals(x, (T)probe) || x?.GetHashCode() % 3 == 0);
    static int FindIndex<T>(List<T> l, object probe, int s, int c) => l.FindIndex(s, c, x => EqualityComparer<T>.Default.Equals(x, (T)probe));
    static int FindIndex<T>(ZeroCollections.List<T> l, object probe, int s, int c) => l.FindIndex(s, c, x => EqualityComparer<T>.Default.Equals(x, (T)probe));
    static int FindLastIndex<T>(List<T> l, object probe, int s, int c) => l.FindLastIndex(s, c, x => EqualityComparer<T>.Default.Equals(x, (T)probe));
    static int FindLastIndex<T>(ZeroCollections.List<T> l, object probe, int s, int c) => l.FindLastIndex(s, c, x => EqualityComparer<T>.Default.Equals(x, (T)probe));

    // Sorting by a key that has many ties: strings by their first letter,
    // numbers by their value mod 3.
    static int TieKey(object x) => x == null ? -1 : x is string s ? (s.Length > 0 ? s[0] : 0) : x is Pair p ? p.Key % 2 : x is double d ? (double.IsNaN(d) ? 9 : (int)Math.Abs(d) % 2) : ((int)x % 3 + 3) % 3;
    static void SortByComparison<T>(List<T> l) => l.Sort((x, y) => TieKey(x).CompareTo(TieKey(y)));
    static void SortByComparison<T>(ZeroCollections.List<T> l) => l.Sort((x, y) => TieKey(x).CompareTo(TieKey(y)));

    // Replaces the list's contents through a constructor, as a new list.
    static object NetNew<T>(List<T> l, object[] a, Func<object> v)
    {
        var copy = I(a[4]) % 3 == 0 ? new List<T>(MakeItems<T>(v, a)) : I(a[4]) % 3 == 1 ? new List<T>(I(a[0])) : new List<T>(l);
        return Show(copy) + " cap " + copy.Capacity;
    }
    static object ZeroNew<T>(ZeroCollections.List<T> l, object[] a, Func<object> v)
    {
        var copy = I(a[4]) % 3 == 0 ? new ZeroCollections.List<T>(MakeItems<T>(v, a)) : I(a[4]) % 3 == 1 ? new ZeroCollections.List<T>(I(a[0])) : new ZeroCollections.List<T>(l);
        return Show(copy) + " cap " + copy.Capacity;
    }

    // ---- Dictionary ----

    static object DictOp(dynamic d, int op, object[] a, Func<object> v)
    {
        switch (op % 24)
        {
            case 0: case 1: case 2: case 3: d.Add((dynamic)v(), Val(d, a)); return null;
            case 4: case 5: d[(dynamic)v()] = Val(d, a); return null;
            case 6: return d[(dynamic)v()];
            case 7: case 8: case 9: return d.Remove((dynamic)v());
            case 10: return d.TryAdd((dynamic)v(), Val(d, a));
            case 11: return d.ContainsKey((dynamic)v());
            case 12: return d.ContainsValue(Val(d, a));
            case 13: return TryGet(d, (dynamic)v());
            case 14: d.Clear(); return null;
            case 15: return d.EnsureCapacity(I(a[0]) * 5);
            case 16: d.TrimExcess(); return null;
            case 17: return Show((IEnumerable)d.Keys) + Show((IEnumerable)d.Values);
            case 18: return RemoveOut(d, (dynamic)v());
            case 19: d.TrimExcess(I(a[0]) * 2); return null;
            case 20: return Copy(d);
            default: return d.Count;
        }
    }

    static string TryGet<TK, TV>(Dictionary<TK, TV> d, TK k) => d.TryGetValue(k, out TV v) + " " + Show(v);
    static string TryGet<TK, TV>(ZeroCollections.Dictionary<TK, TV> d, TK k) => d.TryGetValue(k, out TV v) + " " + Show(v);
    static string RemoveOut<TK, TV>(Dictionary<TK, TV> d, TK k) => d.Remove(k, out TV v) + " " + Show(v);
    static string RemoveOut<TK, TV>(ZeroCollections.Dictionary<TK, TV> d, TK k) => d.Remove(k, out TV v) + " " + Show(v);
    static string TryDequeue<T>(Queue<T> q) => q.TryDequeue(out T v) + " " + Show(v);
    static string TryDequeue<T>(ZeroCollections.Queue<T> q) => q.TryDequeue(out T v) + " " + Show(v);
    static string TryPop<T>(Stack<T> s) => s.TryPop(out T v) + " " + Show(v);
    static string TryPop<T>(ZeroCollections.Stack<T> s) => s.TryPop(out T v) + " " + Show(v);

    static dynamic Val(dynamic d, object[] a)
    {
        Type valueType = ((object)d).GetType().GetGenericArguments()[1];
        if (valueType == typeof(int)) return I(a[5]);
        return I(a[5]) % 5 == 0 ? null : "v" + I(a[5]);
    }

    static string Copy<TK, TV>(Dictionary<TK, TV> d) { var c = new Dictionary<TK, TV>(d); c.Remove(default(TK) ?? c.Keys.GetEnumerator().Current); return Show(c) + " cap " + c.Capacity; }
    static string Copy<TK, TV>(ZeroCollections.Dictionary<TK, TV> d) { var c = new ZeroCollections.Dictionary<TK, TV>(d); c.Remove(default(TK) ?? c.Keys.GetEnumerator().Current); return Show(c) + " cap " + c.Capacity; }

    // ---- HashSet ----

    static object SetOp(dynamic s, int op, object[] a, Func<object> v)
    {
        switch (op % 24)
        {
            case 0: case 1: case 2: case 3: case 4: return s.Add((dynamic)v());
            case 5: case 6: case 7: return s.Remove((dynamic)v());
            case 8: return s.Contains((dynamic)v());
            case 9: SetWith(s, "union", v, a); return null;
            case 10: SetWith(s, "intersect", v, a); return null;
            case 11: SetWith(s, "except", v, a); return null;
            case 12: SetWith(s, "symmetric", v, a); return null;
            case 13: return SetWith(s, "subset", v, a);
            case 14: return SetWith(s, "superset", v, a);
            case 15: return SetWith(s, "propersubset", v, a);
            case 16: return SetWith(s, "propersuperset", v, a);
            case 17: return SetWith(s, "overlaps", v, a);
            case 18: return SetWith(s, "equals", v, a);
            case 19: s.Clear(); return null;
            case 20: s.TrimExcess(); return null;
            case 21: return s.EnsureCapacity(I(a[0]) * 4);
            case 22: return RemoveWhere(s);
            default: return CopySet(s, a);
        }
    }

    static object SetWith<T>(HashSet<T> s, string what, Func<object> v, object[] a) => SetWithCore(s, what, Other<T>(v, a, s), new Wrap<T>(s));
    static object SetWith<T>(ZeroCollections.HashSet<T> s, string what, Func<object> v, object[] a) => SetWithCore(s, what, OtherZero<T>(v, a, s), new Wrap<T>(s));

    // other: a lazy sequence with repeats, a List, the set itself, or a set of the same kind.
    static IEnumerable<T> Other<T>(Func<object> v, object[] a, HashSet<T> self)
    {
        int kind = I(a[3]) % 4;
        if (kind == 2) return self;
        var items = (T[])MakeItems<T>(v, new object[] { 0, 0, I(a[2]) + 2, 0 });
        if (kind == 3) return new HashSet<T>(items);
        return kind == 0 ? Lazy(items) : new List<T>(items);
    }
    static IEnumerable<T> OtherZero<T>(Func<object> v, object[] a, ZeroCollections.HashSet<T> self)
    {
        int kind = I(a[3]) % 4;
        if (kind == 2) return self;
        var items = (T[])MakeItems<T>(v, new object[] { 0, 0, I(a[2]) + 2, 0 });
        if (kind == 3) return new ZeroCollections.HashSet<T>(items);
        return kind == 0 ? Lazy(items) : new List<T>(items);
    }

    sealed class Wrap<T>
    {
        readonly HashSet<T> _net;
        readonly ZeroCollections.HashSet<T> _zero;
        public Wrap(HashSet<T> s) => _net = s;
        public Wrap(ZeroCollections.HashSet<T> s) => _zero = s;
        public object Do(string what, IEnumerable<T> other) => what switch
        {
            "union" => Void(() => { if (_net != null) _net.UnionWith(other); else _zero.UnionWith(other); }),
            "intersect" => Void(() => { if (_net != null) _net.IntersectWith(other); else _zero.IntersectWith(other); }),
            "except" => Void(() => { if (_net != null) _net.ExceptWith(other); else _zero.ExceptWith(other); }),
            "symmetric" => Void(() => { if (_net != null) _net.SymmetricExceptWith(other); else _zero.SymmetricExceptWith(other); }),
            "subset" => _net != null ? _net.IsSubsetOf(other) : _zero.IsSubsetOf(other),
            "superset" => _net != null ? _net.IsSupersetOf(other) : _zero.IsSupersetOf(other),
            "propersubset" => _net != null ? _net.IsProperSubsetOf(other) : _zero.IsProperSubsetOf(other),
            "propersuperset" => _net != null ? _net.IsProperSupersetOf(other) : _zero.IsProperSupersetOf(other),
            "overlaps" => _net != null ? _net.Overlaps(other) : _zero.Overlaps(other),
            _ => _net != null ? _net.SetEquals(other) : _zero.SetEquals(other),
        };
        static object Void(Action a) { a(); return null; }
    }

    static object SetWithCore<T>(object set, string what, IEnumerable<T> other, Wrap<T> wrap) => wrap.Do(what, other);

    static int RemoveWhere<T>(HashSet<T> s) => s.RemoveWhere(x => x?.GetHashCode() % 3 == 0);
    static int RemoveWhere<T>(ZeroCollections.HashSet<T> s) => s.RemoveWhere(x => x?.GetHashCode() % 3 == 0);

    // A copy made by the constructor, then added to, shows whether it kept the gaps.
    static string CopySet<T>(HashSet<T> s, object[] a)
    {
        var c = I(a[4]) % 2 == 0 ? new HashSet<T>(s) : new HashSet<T>((IEnumerable<T>)new List<T>(s));
        foreach (T item in (T[])MakeItems<T>(() => s.Count > 0 ? (object)default(T) : default(T), new object[] { 0, 0, 3, 0 })) c.Add(item);
        return Show(c) + " cap " + c.Capacity;
    }
    static string CopySet<T>(ZeroCollections.HashSet<T> s, object[] a)
    {
        var c = I(a[4]) % 2 == 0 ? new ZeroCollections.HashSet<T>(s) : new ZeroCollections.HashSet<T>((IEnumerable<T>)new List<T>(s));
        foreach (T item in (T[])MakeItems<T>(() => s.Count > 0 ? (object)default(T) : default(T), new object[] { 0, 0, 3, 0 })) c.Add(item);
        return Show(c) + " cap " + c.Capacity;
    }

    // ---- Queue and Stack ----

    static object QueueOp(dynamic q, int op, object[] a, Func<object> v)
    {
        switch (op % 16)
        {
            case 0: case 1: case 2: case 3: case 4: case 5: q.Enqueue((dynamic)v()); return null;
            case 6: case 7: case 8: return q.Dequeue();
            case 9: return q.Peek();
            case 10: return TryDequeue(q);
            case 11: return q.Contains((dynamic)v());
            case 12: q.Clear(); return null;
            case 13: q.TrimExcess(); return null;
            case 14: return q.EnsureCapacity(I(a[0]) * 3);
            default: return q.ToArray();
        }
    }

    static object StackOp(dynamic s, int op, object[] a, Func<object> v)
    {
        switch (op % 16)
        {
            case 0: case 1: case 2: case 3: case 4: case 5: s.Push((dynamic)v()); return null;
            case 6: case 7: case 8: return s.Pop();
            case 9: return s.Peek();
            case 10: return TryPop(s);
            case 11: return s.Contains((dynamic)v());
            case 12: s.Clear(); return null;
            case 13: s.TrimExcess(); return null;
            case 14: return s.EnsureCapacity(I(a[0]) * 3);
            default: return s.ToArray();
        }
    }
}
