#nullable enable annotations
using System;

static class Program
{
    // docs:find
    static void FindDate(Regex date, string line)
    {
        RegexMatch m = date.Match(line);
        if (!m.Success) return;
        Console.Write("found ");
        Console.Write(m.Value);
        Console.Write(" at ");
        Console.WriteLine(m.Index);
        Console.Write("year ");
        Console.WriteLine(m.Groups[1].Value);
        Console.Write("day ");
        Console.WriteLine(m.Groups[3].Value);
    }
    // docs:end

    // docs:year
    static int YearOf(Regex date, string line)
    {
        RegexMatch m = date.Match(line);
        if (m.Success && int.TryParse(m.Groups[1].Value, out int year))
            return year;
        return 0;
    }
    // docs:end

    // docs:sum
    static int Sum(Regex numbers, string line)
    {
        int total = 0;
        foreach (RegexMatch number in numbers.Matches(line))
        {
            Str.TryParse(number.Value, out int value);
            total += value;
        }
        return total;
    }
    // docs:end

    // docs:named
    static void PrintMonth(Arena work, Regex stamp, string line)
    {
        using var scope = Temporary.Open(work);
        string? text = stamp.Replace(work, line, "${month}/${year}");
        if (text != null) Console.WriteLine(text);
    }
    // docs:end

    // docs:replace
    static void PrintTurned(Arena work, Regex date, string line)
    {
        using var scope = Temporary.Open(work);
        string? turned = date.Replace(work, line, "$3/$2/$1");
        if (turned != null) Console.WriteLine(turned);
    }
    // docs:end

    // docs:evaluator
    static void Doubled(RegexMatch match, StrBuilder output)
    {
        Str.TryParse(match.Value, out long number);
        output.Append(2 * number);
    }

    static void PrintDoubled(StrBuilder output, Regex numbers, string line)
    {
        output.Clear();
        // SAFETY: Doubled uses the match and builder only during the call.
        unsafe
        {
            if (numbers.Replace(output, line, &Doubled))
                Console.WriteLine(output.AsSpan());
        }
    }
    // docs:end

    // docs:split
    static int Fields(Regex comma, string line)
    {
        int fields = 0;
        foreach (ReadOnlySpan<char> field in comma.Split(line))
            fields++;
        return fields;
    }
    // docs:end

    // docs:try
    static bool TestPattern(Arena work, string pattern, string line)
    {
        Arena.Scope scope;
        // SAFETY: only a bool leaves the scope.
        unsafe { scope = work.OpenScope(); }
        using (scope)
        {
            if (Regex.TryCreate(work, pattern, RegexOptions.None,
                    out Regex re, out string? error, out int position))
                return re.IsMatch(line);
            Console.Write(error);
            Console.Write(" at ");
            Console.WriteLine(position);
            return false;
        }
    }
    // docs:end

    static bool Pooled(Regex date, string line)
    {
        using var scope = Temporary.Open();
        return date.Replace(scope.Arena, line, "today") == "today";
    }

    static bool Borrowed(Arena work, Regex date, string line)
    {
        using var scope = Temporary.Open(work);
        return date.Replace(scope.Arena, line, "today") == "today";
    }

#if REJECT
    static string? BadScopeReturn(Regex date, string line)
    {
        using var scope = Temporary.Open();
        return date.Replace(scope.Arena, line, "today");
    }

    static string? saved;
    static void BadSave(Arena work, Regex date, string line)
    {
        using var scope = Temporary.Open(work);
        saved = date.Replace(work, line, "today");
    }

    static string? BadReturn(Arena work, Regex date, string line)
    {
        using var scope = Temporary.Open(work);
        return date.Replace(work, line, "today");
    }

    static void BadOther(Arena work, Arena other, Regex date, string line)
    {
        using var scope = Temporary.Open(work);
        Console.WriteLine(date.Replace(other, line, "today"));
    }

    static void BadPool(Arena work, Regex date, string line)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(date.Replace(work, line, "today"));
    }

    static void BadBuilder(Arena work, Regex date, StrBuilder output)
    {
        using var scope = Temporary.Open(work);
        date.Replace(output, "2026-11-24", "today");
    }

    static unsafe void BadCallback(Arena work, Regex date, string line)
    {
        using var scope = Temporary.Open(work);
        Console.WriteLine(date.Replace(work, line, &Doubled));
    }
#endif

    static int Main()
    {
        // docs:date
        Arena work = Arena.Create(64 * 1024);
        Regex date = Regex.Create(work, @"(\d{4})-(\d\d)-(\d\d)");
        // docs:end
        // docs:setup
        Regex numbers = Regex.Create(work, @"\d+");
        Regex stamp = Regex.Create(work, @"(?<year>\d{4})-(?<month>\d\d)");
        Regex comma = Regex.Create(work, @"\s*,\s*");
        Regex hello = Regex.Create(work, "hello", RegexOptions.IgnoreCase);
        Regex nested = Regex.Create(work, "(a+)+b");
        // docs:end
        // docs:builder
        StrBuilder output = StrBuilder.Create(work);
        // docs:end
        nuint used = work.Used;
        long before = 0;
        for (int i = 0; i <= 10; i++)
        {
            // docs:run
            const string line = "released on 2026-11-24, at last";
            FindDate(date, line);
            // docs:end
            if (YearOf(date, line) != 2026 || YearOf(date, "no date") != 0)
                return 1;
            Console.WriteLine(Sum(numbers, "10 20 30"));
            // docs:group
            RegexMatch m = stamp.Match("since 2026-11");
            if (m.Success) Console.WriteLine(m.Groups["year"].Value);
            // docs:end
            PrintMonth(work, stamp, "2026-11");
            if (!Pooled(date, "2026-11-24") || !Borrowed(work, date, "2026-11-24"))
                return 6;
            if (work.Used != used) return 2;
            // docs:lines
            PrintTurned(work, date, "on 2026-11-25 and 2025-01-02");
            PrintTurned(work, date, "no date");
            // docs:end
            PrintDoubled(output, numbers, "3 apples, 12 pears");
            Console.WriteLine(Fields(comma, "a , b,c,,d"));
            // docs:options
            Console.WriteLine(hello.Match("Say HeLLo").Index); // 4
            // docs:end
            if (!TestPattern(work, "abc", "abc") ||
                TestPattern(work, "(abc", "abc")) return 3;
            // docs:linear
            string aaa = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            Console.WriteLine(nested.IsMatch(aaa)); // False
            // docs:end
            if (work.Used != used) return 4;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before) return 5;
        unsafe { work.Destroy(); } // SAFETY: all matches and output are done.
        return 0;
    }
}
