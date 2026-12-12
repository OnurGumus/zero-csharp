// Test: ArenaList<T> in an arena, and spans over arrays, sized for a small machine. Collections.cs
// checks more and doesn't fit in a Commodore 64 (./build.sh --c64).
// It runs on every target. Exit code = number of failed checks.
// Build: ./build.sh SmallLists

using System;

namespace SmallListsSample;

public struct Item
{
    public int Id;
    public short Weight;
}

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    static void End(string section)
    {
        Console.Write(s_sectionFailures == 0 ? "PASS " : "FAIL ");
        Console.Write(section);
        Console.Write(" (");
        Console.Write(s_sectionChecks);
        Console.WriteLine(" checks)");
        s_failures += s_sectionFailures;
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_sectionFailures++;
            Console.Write("  failed: ");
            Console.WriteLine(name);
        }
    }

    static int Descending(int a, int b) => b - a;

    static int ByWeight(Item a, Item b) => a.Weight - b.Weight;

    static int Sum(ReadOnlySpan<int> values)
    {
        int sum = 0;
        foreach (int value in values)
            sum += value;
        return sum;
    }

    public static int Main()
    {
        Arena arena = Arena.Create(1024);
        ArenaList<int> list = ArenaList<int>.Create(arena, 4);
        for (int i = 0; i < 20; i++)
            list.Add((i * 7) % 20);
        Check("Add past the first capacity", list.Count == 20 && list.Capacity >= 20 && list.Get(3) == 1);
        list.Set(0, 99);
        Check("Set, Get", list.Get(0) == 99);
        Check("RemoveAt", list.RemoveAt(0) && list.Count == 19 && list.Get(0) == 7);
        unsafe { list.Sort(&Descending); } // SAFETY: a static method's address.
        Check("Sort", list.Get(0) == 19 && list.Get(18) == 1);
        Span<int> view;
        unsafe { view = list.AsSpan(); } // SAFETY: used before the list grows or is cleared.
        Check("AsSpan", view.Length == 19 && Sum(view) == 190);
        list.Clear();
        Check("Clear", list.Count == 0 && !list.RemoveAt(0));

        ArenaList<Item> items = ArenaList<Item>.Create(arena);
        items.Add(new Item { Id = 1, Weight = 30 });
        items.Add(new Item { Id = 2, Weight = -5 });
        items.Add(new Item { Id = 3, Weight = 12 });
        unsafe { items.Sort(&ByWeight); } // SAFETY: a static method's address.
        Check("list of structs, sorted by a field", items.Get(0).Id == 2 && items.Get(1).Id == 3 && items.Get(2).Id == 1);
        ArenaList<int> none = default;
        Check("a list that wasn't created", none.Count == 0 && !none.Add(1));
        ArenaList<int> ranged = ArenaList<int>.Create(arena, 4);
        nuint used = arena.Used;
        Check("fill without allocating", ranged.Add(1) && ranged.AddRange(stackalloc int[] { 2, 3, 4 })
            && ranged.Count == 4 && ranged.Capacity == 4 && arena.Used == used);
        Check("AddRange grows to fit", ranged.AddRange(stackalloc int[] { 5, 6 })
            && ranged.Count == 6 && ranged.Capacity == 8 && ranged.Get(5) == 6);
        End("List");

        int[] numbers = [1, 2, 3, 4, 5];
        numbers.AsSpan()[0] = 10;
        Check("AsSpan writes through to the array", numbers[0] == 10 && numbers.AsSpan().Length == 5);
        Check("AsSpan(start), AsSpan(start, length)",
            Sum(numbers.AsSpan(3)) == 9 && Sum(numbers.AsSpan(1, 2)) == 5);
        Check("AsSpan(range)", Sum(numbers.AsSpan(1..^1)) == 9 && numbers.AsSpan(^2..).Length == 2);
        int[]? missing = null;
        Check("a null array is an empty span", missing.AsSpan().IsEmpty && missing.AsSpan(0, 0).IsEmpty);
        int[] copy = numbers.AsSpan(1, 3).ToArray();
        copy[0] = 0;
        Check("ToArray copies", copy.Length == 3 && copy[2] == 4 && numbers[1] == 2);
        ReadOnlySpan<int> readOnly = numbers;
        Check("ReadOnlySpan.ToArray", Sum(readOnly.ToArray()) == 24);
        Check("an empty span gives Array.Empty",
            (object)Span<int>.Empty.ToArray() == Array.Empty<int>() && Array.Empty<int>().Length == 0);
        End("Array");

        Console.WriteLine();
        if (s_failures == 0)
            Console.WriteLine("All checks passed.");
        else
        {
            Console.Write(s_failures);
            Console.WriteLine(" checks FAILED.");
        }
        return s_failures;
    }
}
