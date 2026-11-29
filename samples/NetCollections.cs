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
using System.Collections.Generic;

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
            object o = item;
            text.Append(o == null ? "null" : o.ToString());
        }
        return text.ToString();
    }

    public static int Main()
    {
        Lists();
        Dictionaries();
        Sets();
        QueuesAndStacks();
        Memory();
        return s_failures;
    }

    readonly record struct Person(string Name, int Age);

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

        int total = 0;
        foreach (int n in numbers)
            total += n;
        Same("foreach", "28", total.ToString());
        numbers.Clear();
        Same("Clear keeps the array", "0 8", numbers.Count + " " + numbers.Capacity);
        numbers.TrimExcess();
        Same("TrimExcess", "0", numbers.Capacity.ToString());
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
        Same("KeyValuePair", "[Alan, 41]", new KeyValuePair<string, int>("Alan", 41).ToString());

        var counts = new Dictionary<char, int>();
        foreach (char c in "mississippi")
            counts[c] = counts.TryGetValue(c, out int n) ? n + 1 : 1;
        Same("counting", "[m, 1] [i, 4] [s, 4] [p, 2]", Join(counts));
        Same("EnsureCapacity, TrimExcess", "17 7", counts.EnsureCapacity(12) + " " + Trimmed(counts));
        Section("Dictionary<TKey, TValue>");
    }

    static int Trimmed<TKey, TValue>(Dictionary<TKey, TValue> d)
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
        unsafe { frame.Destroy(); } // SAFETY: done with it
        Section("memory");
    }
}
