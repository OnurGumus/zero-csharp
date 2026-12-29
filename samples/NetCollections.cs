// Test: .NET's collections in zero mode (zerocore/System/Collections/Generic):
// List<T>, Dictionary<TKey, TValue>, HashSet<T>, Queue<T> and Stack<T>, for
// items of any type, written as for .NET (initializers, collection
// expressions, foreach, deconstruction). What only .NET's algorithms give is
// checked too: the order Sort leaves equal items in, a dictionary's order
// after removals, capacities. The output is what .NET 11 prints;
// scripts/collections-check compares the collections with .NET's over random
// operations, and this checks them compiled into a program, on each target.
// Exit code = number of failed checks.
// Build: ./build.sh NetCollections

using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace NetCollectionsSample;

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
            Console.WriteLine($"  FAIL: {name}");
        }
    }

    static void Same(string name, string expected, string actual) =>
        Check($"{name}: expected {expected}, got {actual}", expected == actual);

    static string Join<T>(IEnumerable<T> items)
    {
        var text = new System.Text.StringBuilder();
        foreach (T item in items)
        {
            if (text.Length > 0)
                text.Append(' ');
            object? o = item;
            text.Append(o == null ? "null" : o.ToString());
        }
        return text.ToString();
    }

    // Reference tuples compare through object and IComparable even when
    // a type also implements the generic interfaces.
    sealed class Entry : IComparable, IComparable<Entry>, IEquatable<Entry>
    {
        readonly int id;
        public Entry(int value) => id = value;
        public int CompareTo(object? other) => id.CompareTo(((Entry)other!).id);
        public int CompareTo(Entry? other) => 0;
        public bool Equals(Entry? other) => true;
    }

    static bool PairedOrder()
    {
        int[] keys = new int[97], rows = new int[97];
        for (int i = 0; i < keys.Length; i++)
        {
            rows[i] = i;
            keys[i] = (i * 37) % 13;
        }
        Array.Sort(keys, rows);
#if !ZERO_DOTNET
        long before = GC.GetTotalAllocatedBytes();
#endif
        for (int pass = 0; pass < 10; pass++)
        {
            Array.Reverse(keys);
            Array.Reverse(rows);
            Array.Sort(keys, rows);
        }
#if !ZERO_DOTNET
        if (GC.GetTotalAllocatedBytes() != before) return false;
#endif
        var seen = new bool[keys.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            if (i > 0 && keys[i - 1] > keys[i]) return false;
            if (seen[rows[i]] || keys[i] != (rows[i] * 37) % 13) return false;
            seen[rows[i]] = true;
        }
        return true;
    }

    static void Arrays()
    {
        object[] strings = new string[] { "a", "b" };
        var copy = (object[])strings.Clone();
        Check("clone keeps the runtime type", copy is string[] && copy != strings && copy[0] == strings[0]);
        int[] keys = [2, 1, 2, -1];
        var original = (int[])keys.Clone();
        string[] values = ["a", "b", "c", "d", "extra"];
        Array.Sort(keys, values);
        Check("paired sort", keys[0] == -1 && values[0] == "d" && keys[1] == 1 && values[1] == "b"
            && keys[2] == 2 && keys[3] == 2 && values[2] == "a" && values[3] == "c" && values[4] == "extra");
        Check("repeated in-place paired sort", PairedOrder());
        Check("clone is independent", original[0] == 2 && original[3] == -1);
        Check("index of", Array.IndexOf(keys, 2) == 2 && Array.IndexOf(keys, 3) == -1);
        Array.Sort(original);
        Array.Sort(keys, (a, b) => b.CompareTo(a));
        var doubled = Array.ConvertAll(keys, n => 2 * n);
        Check("sort and convert", original[0] == -1 && doubled[0] == 4 && doubled[3] == -2);
        var pair = new Tuple<string, int>("x", 1);
        var equal = new Tuple<string, int>("x", 1);
        Check("reference pairs", pair != equal && pair.Equals(equal) && pair.GetHashCode() == equal.GetHashCode()
            && pair.ToString() == "(x, 1)" && ((IComparable)pair).CompareTo(new Tuple<string, int>("x", 2)) < 0);
        var first = new Tuple<Entry, int>(new Entry(1), 0);
        var second = new Tuple<Entry, int>(new Entry(2), 0);
        Check("object equality and comparison", !first.Equals(second) && ((IComparable)first).CompareTo(second) < 0);
        var lower = new Tuple<string, string>("one", "two");
        var upper = new Tuple<string, string>("ONE", "TWO");
        var ignoreCase = StringComparer.OrdinalIgnoreCase;
        Check("structural pair comparers",
            ((IStructuralEquatable)lower).Equals(upper, ignoreCase)
            && ((IStructuralComparable)lower).CompareTo(upper, ignoreCase) == 0
            && ((IStructuralEquatable)lower).GetHashCode(ignoreCase)
                == ((IStructuralEquatable)upper).GetHashCode(ignoreCase));
        Check("binary scaling", Math.ILogB(double.Epsilon) == -1074 && Math.ScaleB(double.Epsilon, 1074) == 1);
        Section("arrays, tuples and scaling");
    }

    public static int Main()
    {
        Arrays();
        Lists();
        Dictionaries();
        Sets();
        QueuesAndStacks();
        Memory();
        OrdinaryCode();
        NearMaxLength();
        return s_failures;
    }

    readonly record struct Person(string Name, int Age);

    // A comparer that, the first time it compares two items, runs Action:
    // something that changes the collection it compares for.
    sealed class ActingComparer : IEqualityComparer<int>
    {
        public Action? Action;

        public bool Equals(int x, int y)
        {
            Action? action = Action;
            Action = null;
            action?.Invoke();
            return x == y;
        }

        public int GetHashCode(int x) => x % 2; // every odd item in one chain
    }

    // A value whose first Equals makes its dictionary grow.
    sealed class GrowingValue
    {
        public Dictionary<int, GrowingValue>? Owner;

        public override bool Equals(object? other)
        {
            Dictionary<int, GrowingValue>? owner = Owner;
            Owner = null;
            owner?.EnsureCapacity(50);
            return ReferenceEquals(this, other);
        }

        public override int GetHashCode() => 0;
    }

    // 40 items it adds to set as its enumeration starts, then 1. (A
    // collection: an iterator method's object, cast to ICollection<T> by
    // IntersectWith, would stop the program, as casts that need generic
    // variance do in zero mode.)
    sealed class AddingWhileEnumerated : ICollection<int>
    {
        private readonly HashSet<int> _set;

        public AddingWhileEnumerated(HashSet<int> set) => _set = set;

        public int Count => 41;
        public bool IsReadOnly => true;
        public IEnumerator<int> GetEnumerator() => Items(_set);
        IEnumerator IEnumerable.GetEnumerator() => Items(_set);
        public void Add(int item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Contains(int item) => throw new NotSupportedException();
        public void CopyTo(int[] array, int index) => throw new NotSupportedException();
        public bool Remove(int item) => throw new NotSupportedException();

        static IEnumerator<int> Items(HashSet<int> set)
        {
            for (int i = 100; i < 140; i++)
                set.Add(i);
            for (int i = 100; i < 140; i++)
                yield return i;
            yield return 1;
        }
    }

    static void Lists()
    {
        var names = new List<string> { "Grace", "Ada", "Barbara" };
        names.Add("Alan");
        names.Insert(0, "Edsger");
        names.Sort();
        Same("sorted", "Ada Alan Barbara Edsger Grace", Join(names));
        Same("BinarySearch", "2 -1", names.BinarySearch("Barbara") + " " + names.BinarySearch("Aa"));
        names.RemoveAll(n => n.StartsWith("A"));
        Same("RemoveAll", "Barbara Edsger Grace", Join(names));
        Same("Find, FindIndex", "Edsger 2", names.Find(n => n.Length == 6) + " " + names.FindIndex(n => n == "Grace"));

        List<int> numbers = [5, 3, 8, 1];
        numbers.AddRange([9, 2]);
        numbers.Reverse();
        Same("collection expression, AddRange, Reverse", "2 9 1 8 3 5", Join(numbers));
        Same("capacity grows 4, 8", "6 8", numbers.Count + " " + numbers.Capacity);
        numbers.Sort((a, b) => b.CompareTo(a));
        Same("Sort(Comparison)", "9 8 5 3 2 1", Join(numbers));
        Same("GetRange, IndexOf, Contains", "5 3 2 3 True", Join(numbers.GetRange(2, 3)) + " " + numbers.IndexOf(3) + " " + numbers.Contains(1));
        Same("ConvertAll, ToArray", "18 16 10 6 4 2 6", Join(numbers.ConvertAll(n => n * 2)) + " " + numbers.ToArray().Length);

        // Equal keys: the order Sort leaves them in is .NET's (it isn't stable).
        var people = new List<Person>();
        string[] given = { "a", "b", "c", "d", "e", "f", "g", "h", "i", "j", "k", "l", "m", "n", "o", "p", "q", "r" };
        for (int i = 0; i < given.Length; i++)
            people.Add(new Person(given[i], i % 3));
        people.Sort((x, y) => x.Age.CompareTo(y.Age));
        var order = new System.Text.StringBuilder();
        foreach (Person p in people)
            order.Append(p.Name);
        Same("Sort of equal keys", "apdgjmbehqknoifclr", order.ToString());

        // A span over a list's own items, added to it: the list grows, and
        // its old array (which the span is over) must last until the copy.
        var doubled = new List<int> { 1, 2, 3, 4 };
        doubled.AddRange(CollectionsMarshal.AsSpan(doubled));
        var inserted = new List<int> { 1, 2, 3, 4 };
        inserted.InsertRange(1, CollectionsMarshal.AsSpan(inserted));
        Same("AddRange, InsertRange of its own span", "1 2 3 4 1 2 3 4 / 1 1 2 3 4 2 3 4", Join(doubled) + " / " + Join(inserted));

        // A comparison that adds to the full list it sorts: the list moves to
        // a bigger array, and the sort goes on in the old one, which must not
        // be freed under it (Windows' page heap catches that).
        var growing = new List<int> { 4, 3, 2, 1 };
        growing.Sort((a, b) =>
        {
            if (growing.Count == growing.Capacity)
                growing.Add(0);
            return a.CompareTo(b);
        });
        Same("Sort whose comparison adds", "4 3 2 1 0", Join(growing));

        int total = 0;
        foreach (int n in numbers)
            total += n;
        Same("foreach", "28", total.ToString());
        numbers.Clear();
        Same("Clear keeps the array", "0 8", numbers.Count + " " + numbers.Capacity);
        numbers.TrimExcess();
        Same("TrimExcess", "0", numbers.Capacity.ToString());
        // An empty list has no array yet: spans over it are empty.
        var none = new List<int>();
        none.Sort();
        none.Clear();
        Check("an empty List's span, Sort and Clear", System.Runtime.InteropServices.CollectionsMarshal.AsSpan(none).Length == 0
            && none.Count == 0);
        Section("List<T>");
    }

    static void Dictionaries()
    {
        var ages = new Dictionary<string, int>
        {
            ["Ada"] = 36,
            ["Grace"] = 85,
        };
        ages.Add("Alan", 41);
        ages["Ada"] = 37;
        Check("TryGetValue", ages.TryGetValue("Grace", out int grace) && grace == 85);
        Check("missing", !ages.ContainsKey("Linus") && !ages.TryGetValue("Linus", out _));
        Check("TryAdd", !ages.TryAdd("Ada", 1) && ages.TryAdd("Linus", 54));

        var text = new System.Text.StringBuilder();
        foreach (var (name, age) in ages)
            text.Append(name).Append('=').Append(age).Append(' ');
        Same("order added", "Ada=37 Grace=85 Alan=41 Linus=54 ", text.ToString());

        // A removed key's place goes to the next key added, as in .NET.
        ages.Remove("Grace");
        ages.Remove("Ada");
        ages["Barbara"] = 92;
        ages["Edsger"] = 72;
        ages["Niklaus"] = 89;
        Same("order after removals", "Barbara Edsger Alan Linus Niklaus", Join(ages.Keys));
        Same("Values", "92 72 41 54 89", Join(ages.Values));
        Same("Count, Capacity", "5 7", ages.Count + " " + ages.Capacity);
        Same("Keys, Values Reset", "41 True Barbara", ResetValues(ages) + " " + ResetKeys(ages));
        Same("KeyValuePair", "[Alan, 41]", new KeyValuePair<string, int>("Alan", 41).ToString());

        var counts = new Dictionary<char, int>();
        foreach (char c in "mississippi")
            counts[c] = counts.TryGetValue(c, out int n) ? n + 1 : 1;
        Same("counting", "[m, 1] [i, 4] [s, 4] [p, 2]", Join(counts));
        Same("EnsureCapacity, TrimExcess", "17 7", counts.EnsureCapacity(12) + " " + Trimmed(counts));
        // A comparer that changes the dictionary it compares for: the method
        // that called it reads on in the arrays it had, as .NET's does.
        var growing = new ActingComparer();
        var lookedUp = new Dictionary<int, int>(growing) { [1] = 10, [2] = 20, [3] = 30 };
        growing.Action = () => lookedUp.EnsureCapacity(50);
        Same("TryGetValue whose comparer grows it", "True 30", lookedUp.TryGetValue(3, out int thirty) + " " + thirty);
        var added = new Dictionary<int, int>(growing) { [1] = 1, [2] = 2, [4] = 4 };
        growing.Action = () => { for (int i = 1000; i < 1010; i++) added[i] = i; };
        added.Add(3, 3); // into the new entries, but linked into the old buckets
        Same("Add whose comparer grows it", "14 False / 1 2 4 1000 1001 1002 1003 1004 1005 1006 1007 1008 1009 3", added.Count + " " + added.ContainsKey(3) + " / " + Join(added.Keys));
        var removed = new Dictionary<int, int>(growing) { [1] = 1, [2] = 2, [3] = 3 };
        growing.Action = () => { for (int i = 1000; i < 1010; i++) removed[i] = i; };
        bool wasRemoved = removed.Remove(3); // from the old arrays only
        Same("Remove whose comparer grows it", "True 12 True / 1 2 3 1000 1001 1002 1003 1004 1005 1006 1007 1008 1009", wasRemoved + " " + removed.Count + " " + removed.ContainsKey(3) + " / " + Join(removed.Keys));
        var values = new Dictionary<int, GrowingValue>();
        var a = new GrowingValue();
        var b = new GrowingValue();
        values[1] = a;
        values[2] = b;
        a.Owner = values;
        Same("ContainsValue whose Equals grows it", "True 59", values.ContainsValue(b) + " " + values.Capacity);

        // docs:collections-marshal
        // A value changed in place, without a second lookup.
        var wordCounts = new Dictionary<string, int>();
        foreach (string word in new[] { "a", "b", "a", "c", "a" })
            CollectionsMarshal.GetValueRefOrAddDefault(wordCounts, word, out _)++;
        // docs:end
        CollectionsMarshal.GetValueRefOrAddDefault(wordCounts, "b", out bool hadB) += 5;
        CollectionsMarshal.GetValueRefOrAddDefault(wordCounts, "d", out bool hadD);
        ref int a10 = ref CollectionsMarshal.GetValueRefOrNullRef(wordCounts, "a");
        a10 *= 10;
        bool noZ = System.Runtime.CompilerServices.Unsafe.IsNullRef(ref CollectionsMarshal.GetValueRefOrNullRef(wordCounts, "z"));
        Same("GetValueRefOrAddDefault, GetValueRefOrNullRef", "a=30 b=6 c=1 d=0 / True False True",
            "a=" + wordCounts["a"] + " b=" + wordCounts["b"] + " c=" + wordCounts["c"] + " d=" + wordCounts["d"] + " / " + hadB + " " + hadD + " " + noZ);
        Section("Dictionary<TKey, TValue>");
    }

    // Non-generic, as for an IEnumerable: the third value again after Reset.
    static object? ResetValues(Dictionary<string, int> d)
    {
        IEnumerator e = ((IEnumerable)d.Values).GetEnumerator();
        e.MoveNext();
        e.MoveNext();
        e.MoveNext();
        e.Reset();
        e.MoveNext();
        e.MoveNext();
        e.MoveNext();
        return e.Current;
    }

    // Run to the end, Reset: the first key again.
    static string ResetKeys(Dictionary<string, int> d)
    {
        IEnumerator e = ((IEnumerable)d.Keys).GetEnumerator();
        while (e.MoveNext()) { }
        e.Reset();
        return e.MoveNext() + " " + e.Current;
    }

    static int Trimmed<TKey, TValue>(Dictionary<TKey, TValue> d) where TKey : notnull
    {
        d.TrimExcess();
        return d.Capacity;
    }

    static void Sets()
    {
        var seen = new HashSet<string>();
        int repeats = 0;
        foreach (string word in new[] { "the", "cat", "and", "the", "hat", "and", "the", "bat" })
            if (!seen.Add(word))
                repeats++;
        Same("Add", "the cat and hat bat / 3", Join(seen) + " / " + repeats);

        var odds = new HashSet<int> { 1, 3, 5, 7, 9 };
        var small = new HashSet<int>(new[] { 1, 2, 3, 4, 5 });
        var union = new HashSet<int>(odds);
        union.UnionWith(small);
        var both = new HashSet<int>(odds);
        both.IntersectWith(small);
        var either = new HashSet<int>(odds);
        either.SymmetricExceptWith(small);
        Same("UnionWith", "1 3 5 7 9 2 4", Join(union));
        Same("IntersectWith", "1 3 5", Join(both));
        Same("SymmetricExceptWith", "2 4 7 9", Join(either));
        either.Add(11);
        Same("Add after removals", "2 4 11 7 9", Join(either));
        Check("IsSubsetOf, Overlaps, SetEquals", both.IsSubsetOf(odds) && odds.Overlaps(small) && !odds.SetEquals(small));
        int removed = union.RemoveWhere(n => n == 2 || n == 4);
        union.Add(4); // into the place 4 left
        Same("RemoveWhere", "2 1 3 5 7 9 4", removed + " " + Join(union));
        // A predicate or comparer that moves the set to new arrays: the
        // method that called it reads on in the ones it had, as .NET's does.
        var moved = new HashSet<int> { 1, 2, 3 };
        int movedRemoved = moved.RemoveWhere(x => { moved.EnsureCapacity(100); return x == 2; });
        var trimmed = new HashSet<int>(50) { 1, 2, 3 };
        int trimmedRemoved = trimmed.RemoveWhere(x => { trimmed.TrimExcess(); return x == 3; });
        Same("RemoveWhere whose predicate grows or trims it", "1 / 1 3 / 1 / 1 2", movedRemoved + " / " + Join(moved) + " / " + trimmedRemoved + " / " + Join(trimmed));
        var growing = new ActingComparer();
        var grown = new HashSet<int>(growing) { 1, 2, 4 };
        growing.Action = () => { for (int i = 1000; i < 1010; i++) grown.Add(i); };
        bool grownAdded = grown.Add(3); // into the new entries, linked into the old buckets
        Same("Add whose comparer grows it", "True 14 False / 1 2 4 1000 1001 1002 1003 1004 1005 1006 1007 1008 1009 3", grownAdded + " " + grown.Count + " " + grown.Contains(3) + " / " + Join(grown));
        var shrunk = new HashSet<int>(50, growing) { 1, 2, 3 };
        growing.Action = () => shrunk.TrimExcess();
        Same("Contains whose comparer trims it", "True True 2 3", shrunk.Contains(3) + " " + shrunk.Remove(1) + " " + Join(shrunk));
        var source = new HashSet<int>(growing);
        for (int i = 0; i < 20; i++)
            source.Add(i);
        for (int i = 4; i < 20; i++)
            source.Remove(i);
        growing.Action = () => source.EnsureCapacity(200);
        var copy = new HashSet<int>(source, growing); // copied item by item: the comparer runs
        Same("a copy whose comparer grows the source", "0 1 2 3 / 4 True", Join(copy) + " / " + source.Count + " " + source.Contains(3));
        // other adds to the set while a set operation looks its items up:
        // the indexes past those it marks are ignored, as .NET's are.
        var subset = new HashSet<int> { 1, 2, 3 };
        var superset = new HashSet<int> { 1, 2, 3 };
        var equal = new HashSet<int> { 1, 2, 3 };
        var intersected = new HashSet<int> { 1, 2, 3 };
        intersected.IntersectWith(new AddingWhileEnumerated(intersected));
        Same("set operations whose other adds to the set", "False True False 41",
            subset.IsSubsetOf(new AddingWhileEnumerated(subset)) + " " + superset.IsProperSupersetOf(new AddingWhileEnumerated(superset)) + " "
            + equal.SetEquals(new AddingWhileEnumerated(equal)) + " " + intersected.Count);
        Section("HashSet<T>");
    }

    static void QueuesAndStacks()
    {
        var queue = new Queue<int>();
        for (int i = 1; i <= 5; i++)
            queue.Enqueue(i);
        queue.Dequeue();
        queue.Dequeue();
        queue.Enqueue(6);
        queue.Enqueue(7); // wraps around the array's end
        Same("Queue order", "3 4 5 6 7", Join(queue));
        Same("Queue capacity", "8", queue.Capacity.ToString());
        Check("Peek, TryDequeue", queue.Peek() == 3 && queue.TryDequeue(out int front) && front == 3);
        Same("Queue ToArray", "4 5 6 7", Join(queue.ToArray()));

        var stack = new Stack<string>(new[] { "a", "b", "c" });
        stack.Push("d");
        Same("Stack order, top first", "d c b a", Join(stack));
        Check("Pop, Peek", stack.Pop() == "d" && stack.Peek() == "c");
        Same("Stack ToArray", "c b a", Join(stack.ToArray()));
        Check("TryPop on empty", !new Stack<int>().TryPop(out _));
        Section("Queue<T>, Stack<T>");
    }

    // Where a collection's arrays come from: where it was made. A list made
    // on the heap and grown inside an arena scope takes nothing from the arena
    // (it would point into freed memory after the arena is reset).
    static void Memory()
    {
        var kept = new List<string>();
        Arena frame = Arena.Create(4096);
        nuint before = frame.Used;
        Arena.ObjectScope objects;
        unsafe { objects = frame.AllocateObjectsHere(); } // SAFETY: nothing made here is kept
        using (objects)
        {
            for (int i = 0; i < 100; i++)
                kept.Add("x"); // the list grows: its arrays still come from the heap
        }
        Check("a heap list growing in an arena scope takes nothing from the arena", frame.Used == before);
        unsafe { frame.Reset(); } // SAFETY: nothing from frame is kept
        Same("still usable after the arena is reset", "100 128", kept.Count + " " + kept.Capacity);

        // The same for a BitArray made longer inside the scope.
        var bits = new BitArray(8);
        bits[3] = true;
        unsafe { objects = frame.AllocateObjectsHere(); } // SAFETY: nothing made here is kept
        using (objects)
            bits.Length = 256;
        Check("a heap BitArray made longer in an arena scope takes nothing from the arena", frame.Used == before);
        unsafe { frame.Reset(); } // SAFETY: nothing from frame is kept
        unsafe { frame.AllocSpan<int>(64).Fill(-1); } // SAFETY: the arena's memory, used again
        bits[200] = true;
        Same("still its own bits after the arena is reset", "True True False", bits[3] + " " + bits[200] + " " + bits[100]);
        unsafe { frame.Destroy(); } // SAFETY: done with it
        Section("memory");
    }

    // Code written for .NET, unchanged, in an object scope: the dictionary,
    // the list and the strings go into the arena, and the end of the scope
    // frees them. The one result to keep is copied out first.
    static void OrdinaryCode()
    {
        Arena requests = Arena.Create(4096, "requests");
        Arena keep = Arena.Create(4096, "keep");
        string[] lines = { "a b a c", "x y x x", "b b c c" };
        nuint empty = requests.Used;
        bool emptiedEachTime = true;
        List<string>? kept = null;
        for (int round = 0; round < 300; round++)
        {
            string line = lines[round % lines.Length];
            // Only the latest round's result is kept.
            unsafe { keep.Reset(); } // SAFETY: the last round's copy isn't used again
            // docs:object-scope-dotnet
            Arena.ObjectScope objects;
            // SAFETY: nothing made in the block is used after it; the
            // result is copied out into `keep` first.
            unsafe { objects = requests.OpenObjectScope(); }
            using (objects)
            {
                // Code written for .NET, as it is.
                var counts = new Dictionary<string, int>();
                foreach (string word in line.Split(' '))
                {
                    counts.TryGetValue(word, out int n);
                    counts[word] = n + 1;
                }
                var repeated = new List<string>();
                foreach (KeyValuePair<string, int> pair in counts)
                    if (pair.Value > 1)
                        repeated.Add($"{pair.Key} x{pair.Value}");

                // Keep the list: copy it, and its strings, into `keep`.
                Arena.ObjectScope into;
                // SAFETY: keep isn't reset while `kept` is in use.
                unsafe { into = keep.AllocateObjectsHere(); }
                using (into)
                    kept = requests.CopyOut(repeated);
            }   // counts, repeated and the strings are freed here
            // docs:end
            emptiedEachTime &= requests.Used == empty;
        }
        Check("each round gives back everything it made", emptiedEachTime);
        Same("the copy outlives the scope", "b x2 c x2", Join(kept!));
        unsafe { requests.Destroy(); } // SAFETY: nothing from it is used
        Same("and its arena", "b x2 c x2", Join(kept!));
        Section("ordinary code in an object scope");
    }

    // Doubling stops at Array.MaxLength (0x7FFFFFC7): a StringBuilder of
    // 0x3FFFFFF0 characters asked for one more grows to it, where twice its
    // length would be more than an array can hold. It asks for 6 GB in all
    // (none of it written), which only Linux and macOS give lazily: 32-bit
    // targets haven't the address space, UEFI (1 GB in QEMU) and Windows
    // (commit charge, page heap in CI) and Android may refuse it. Those pass
    // it by.
    static void NearMaxLength()
    {
        bool grew = true;
        if (IntPtr.Size == 8 && (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()))
        {
            var builder = new System.Text.StringBuilder(Opaque(0x3FFFFFF0));
            grew = builder.EnsureCapacity(0x3FFFFFF1) >= 0x3FFFFFF1;
        }
        Check("a StringBuilder past half of Array.MaxLength grows (64-bit Linux and macOS)", grew);
        Section("growing near Array.MaxLength");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int Opaque(int value) => value;
}
