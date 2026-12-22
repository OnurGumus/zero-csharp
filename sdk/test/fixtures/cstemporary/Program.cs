#nullable enable
using System.Collections.Generic;
using System;
using System.Runtime.CompilerServices;

static class Program
{
#if LEAK || (NATIVE_LEAK && BFLAT)
    static int[]? s_cache;
#endif
    sealed class Config
    {
#if OUTER
        public int[]? Saved;
#endif
        public int Count = 16;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int[] Receive(int count) => new int[count];

#if LEAK || (NATIVE_LEAK && BFLAT)
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Remember(int[] value) => s_cache = value;

#endif
    // docs:temporary
    static int CountDishes()
    {
        using var scope = Temporary.Open();
        var order = new List<string> { "Soup", "Bread" };
        return order.Count;
    }
    // docs:end

    static int CountItems([Borrowed] List<string> order) => order.Count;

    // An if, an early return and a value that only one branch makes.
    static int Width(string row, bool trim)
    {
        using var scope = Temporary.Open();
        string text = trim ? row.Trim() : row;
        if (text == "") return 0;
        if (text.Length > 100) text = text.Substring(0, 100);
        return text.Length;
    }

#if BRANCH_FIELD
    static string? s_text;
    static void SaveOnOnePath(string row, bool trim)
    {
        using var scope = Temporary.Open();
        s_text = trim ? row.Trim() : row;
    }
#elif BRANCH_LATE
    static string LateOnOnePath(string row, bool trim)
    {
        using var scope = Temporary.Open();
        string text = row;
        if (trim) text = row.Trim();
        return text;
    }
#elif BRANCH_CARRY
    static void CarryOnOnePath(string[] rows)
    {
        string last = "none";
        foreach (string row in rows)
        {
            using var scope = Temporary.Open();
            if (row.Length > 3) last = row.Trim();
            Console.WriteLine(last);
        }
    }
#elif BRANCH_LIST
    static readonly List<int> s_numbers = new();
    static void GrowOnOnePath(bool shared)
    {
        using var scope = Temporary.Open();
        var numbers = shared ? s_numbers : new List<int>();
        numbers.Add(1);
    }
#elif FINALLY_FIELD
    static string? s_text;
    static void SaveInFinally(string row)
    {
        using var scope = Temporary.Open();
        string text = "none";
        try { text = row.Trim(); }
        finally { s_text = text; }
    }
#elif INNER_LOOP
    static void LoopInside(string row)
    {
        using var scope = Temporary.Open();
        for (int i = 0; i < 3; i++) Console.WriteLine(row.Trim());
    }
#endif

#if SAVE_FIELD
    static string? s_item;
#elif SAVE_ARRAY
    static string[]? s_parts;
#elif SAVE_HELPER
    static string? s_saved;
    static string First(string row) => row.Split(',')[0].Trim();
    static void SaveFirst(string row)
    {
        using var scope = Temporary.Open();
        string first = First(row);
        Console.WriteLine($"First: {first}");
        s_saved = first;
    }
#elif COMPOSITE
    static void Format(string row, object[] values)
    {
        using var scope = Temporary.Open();
        Console.Write(row.Trim(), values);
    }
#elif CUSTOM_FORMAT
    static void PrintCustom(ISpanFormattable value)
    {
        using var scope = Temporary.Open();
        Console.WriteLine($"Item: {value}");
    }
#elif LATE_VIEW
    static ReadOnlySpan<char> LateView(string row)
    {
        using var scope = Temporary.Open();
        return row.Trim().AsSpan();
    }
#elif LATE_TEXT
    static string LateText(string source)
    {
        using var scope = Temporary.Open();
        return source.Trim().ToUpper();
    }
#endif

    static int ItemLength(string row)
    {
        using var scope = Temporary.Open();
        var fields = row.Trim().Replace(';', ',').Split(',');
#if SAVE_FIELD
        s_item = fields[0];
#elif SAVE_ARRAY
        s_parts = fields;
#endif
        string item = fields[0].Substring(1).Replace("_", " ").ToUpper();
        return item.Length;
    }

    static void PrintSummary(string row)
    {
        using var scope = Temporary.Open();
        string[] parts = row.TrimStart(' ', '\t').TrimEnd(' ', '\t').Split(":", 2);
        Console.Write(parts[0].Substring(0, 5).ToLowerInvariant());
        Console.Write(':');
        Console.WriteLine(parts[1].Split(',').Length);
        Console.WriteLine(1.5m);
        Console.WriteLine($"Price: {1.5m:F2}");
    }

    [NoEscape, CheckOwnership]
    static int CountLunch()
    {
#if LATE
        List<string> order;
        {
            using var scope = Temporary.Open();
            order = new List<string> { "Soup", "Bread" };
        }
#else
        using var scope = Temporary.Open();
        var order = new List<string> { "Soup", "Bread" };
#endif
        return CountItems(order);
    }

#if CAPTURE
    static Func<int>? s_read;
#endif

#if START_TASK
    static void StartTask(Action work)
    {
        using var scope = Temporary.Open();
        System.Threading.Tasks.Task.Run(work);
    }
#elif START_FIBER
    static void StartFiber(Action<int> work)
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(42, work);
    }
#endif

    static int Main()
    {
        var config = new Config();
        const string row = " #green_tea; 2 ";
        PrintSummary("\t FRUIT:apple,pear,plum \t");
        if (ItemLength(row) != 9) return 1;
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 1000; i++)
            if (ItemLength(row) != 9) return 1;
        if (GC.GetTotalAllocatedBytes() != before) return 1;
        if (Width("  ab ", true) != 2 || Width("  ab ", false) != 5 || Width(" ", true) != 0) return 1;
        if (CountDishes() != 2 || CountLunch() != 2) return 1;
        if (Temporary.Run(static () => Receive(8).Length) != 8) return 1;
        if (Temporary.Run(static () => Receive(4)).Length != 4) return 1;
#if UNPAIRED
        var unpaired = Temporary.Open();
        unpaired.Dispose();
#endif
        int total = 0;
#if CARRY
        var previous = new int[1];
#endif
        for (int i = 0; i < 1000; ++i)
        {
            using var round = Temporary.Open();
            var cells = Receive(config.Count);
#if LEAK || (NATIVE_LEAK && BFLAT)
            Remember(cells);
#elif CARRY
            total += previous.Length;
            previous = cells;
#elif OUTER
            config.Saved = cells;
#elif OPAQUE
            Console.WriteLine((object)cells);
#elif CAPTURE
            s_read = () => cells.Length;
#endif
            total += cells.Length;
        }
        return total == 1000 * config.Count ? 0 : 1;
    }
}
