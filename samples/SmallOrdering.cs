// Test: Seq's OrderBy, OrderByDescending and OrderBy(...).Take(n),
// sized for a small machine. Queries.cs checks more and doesn't fit in a
// Commodore 64 (./build.sh --c64). The answers are .NET 11's.
// It runs on every target but the Commander X16, where it hasn't been
// tried yet (it isn't in CX16_SAMPLES). Exit code = number of failed checks.
// Build: ./build.sh SmallOrdering

using System;

namespace SmallOrderingSample;

public struct Entry
{
    public ushort Id;
    public int Count;

    public Entry(ushort id, int count)
    {
        Id = id;
        Count = count;
    }
}

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;
    static int s_keyCalls;

    // Read through a static, so the queries run in the program, not at build time.
    static readonly Entry[] s_entries =
    [
        new(5, 2), new(3, 4), new(9, 2), new(1, 4),
        new(7, 1), new(2, 4), new(8, 1), new(4, 3),
    ];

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

    // The IDs in order, as the digits of one number (every ID is one digit).
    static long Ids<TSource>(Query<Entry, TSource> query) where TSource : ISeqSource<Entry>, allows ref struct
    {
        long ids = 0;
        foreach (Entry entry in query)
            ids = ids * 10 + entry.Id;
        return ids;
    }

    static int Main()
    {
        Arena arena = Arena.Create(1024);
        ReadOnlySpan<Entry> entries = s_entries;
        // Share one delegate across the queries on the C64.
        Func<Entry, int> byCount = static e => e.Count;

        // All of them, through Take: a plain OrderBy's foreach is one more
        // copy of the loop, more than a C64 has room for here (Queries.cs
        // checks it on the other targets).
        Check("OrderBy, stable", Ids(entries.AsQuery().OrderBy(arena, byCount).Take(8)) == 78594312);
        Check("OrderByDescending, stable", Ids(entries.AsQuery().OrderByDescending(arena, byCount).Take(8)) == 31245978);
        End("ordering");

        Check("the top three", Ids(entries.AsQuery().OrderByDescending(arena, byCount).Take(3)) == 312);
        Check("the bottom three", Ids(entries.AsQuery().OrderBy(arena, byCount).Take(3)) == 785);
        Check("Take(0), Take(-1)", Ids(entries.AsQuery().OrderBy(arena, byCount).Take(0)) == 0
            && Ids(entries.AsQuery().OrderBy(arena, byCount).Take(-1)) == 0);
        Check("Take more than there are", Ids(entries.AsQuery().OrderBy(arena, byCount).Take(20)) == 78594312);
        Check("Take, then Count", entries.AsQuery().OrderBy(arena, byCount).Take(3).Count() == 3
            && entries.AsQuery().OrderBy(arena, byCount).Take(20).Count() == 8);
        var top = entries.AsQuery().OrderByDescending(arena, byCount).Take(2);
        Check("a top query run twice gives the same items twice", Ids(top) == 31 && Ids(top) == 31);
        s_keyCalls = 0;
        long first = Ids(entries.AsQuery().OrderBy(arena, static e => { s_keyCalls++; return e.Count; }).Take(1));
        Check("each key selector runs once per item", first == 7 && s_keyCalls == 8);
        End("top items");

        // SAFETY: the queries and their buffers are no longer used.
        unsafe { arena.Destroy(); }
        return s_failures;
    }
}
