#nullable enable
using System;

static class Program
{
    // docs:write
    static void PrintValues()
    {
        using var scope = Temporary.Open();
        Console.WriteLine("Hello, {0}!", "world");
        Console.WriteLine($"[{42,5}] [{3.14159:F2}] [{true}]");
        Console.Write(1.5m);
        Console.Write(' ');
        Console.Write(0.1f);
        Console.Write(' ');
        Console.WriteLine(ulong.MaxValue);
    }
    // docs:end

    // docs:format
    static void PrintFormats(int count, double sum)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(count.ToString("N0"));
        Console.WriteLine(sum.ToString("F2"));
        string row = string.Format("[{0,5}][{0,-5}][{1,8:F2}]", 42, 3.14159);
        Console.WriteLine(row);
    }
    // docs:end

    // docs:scale
    static bool KeepsScale(decimal price)
    {
        using var scope = Temporary.Open();
        return price.ToString() == "1234.50";
    }
    // docs:end

    // docs:letter
    static void PrintLetter(Arena work, decimal amount)
    {
        using var scope = Temporary.Open(work);
        StrBuilder letter = StrBuilder.Create(work);
        letter.Append("Dear Ada,\n");
        letter.Append($"You owe {amount:F2}.");
        Console.WriteLine(letter.AsSpan());
    }
    // docs:end

    // docs:edit
    static void Edit(Arena work)
    {
        using var scope = Temporary.Open(work);
        StrBuilder text = StrBuilder.Create(work);
        text.Append("the cat sat on the mat");
        text.Replace("at", "og");
        text.Insert(0, "Look: ");
        text.Remove(10, 4);
        text[6] = 'T';
        Console.WriteLine(text.AsSpan());
    }
    // docs:end

    // docs:hex
    static bool CheckHex(Arena work)
    {
        using var scope = Temporary.Open(work);
        string? hex = Str.Format(work,
            $"{Hex.Of(255, 4)}|{Hex.Of(-1)}|{Hex.Of((sbyte)-2)}|"
            + $"{Hex.Of(171).Lower}|{Hex.Of(10, 4),6}");
        return hex == "00FF|FFFFFFFF|FE|ab|  000A";
    }
    // docs:end

    // docs:line
    static void PrintLine(Arena work, int count, string item)
    {
        using var scope = Temporary.Open(work);
        string? line = Str.Format(work, $"{count} x {item}");
        if (line != null) Console.WriteLine(line);
    }
    // docs:end

    // docs:draft
    static int DraftLength(Arena work)
    {
        using var scope = Temporary.Open(work);
        StrBuilder draft = StrBuilder.Create(work);
        for (int i = 0; i < 50; i++)
        {
            draft.Append(i);
            draft.Append(' ');
        }
        string? text = draft.ToArenaString(work);
        return text == null ? 0 : text.Length;
    }
    // docs:end

    static void Is(string actual, string expected)
    {
        // Any difference adds an unexpected line to the output.
        if (actual != expected) Console.WriteLine(actual);
    }

    static void CheckFormats()
    {
        using var scope = Temporary.Open();
        // insert: Formats.cs
    }

#if REJECT
    static string? saved;
    static void BadSave(Arena work)
    {
        using var scope = Temporary.Open(work);
        saved = Str.Format(work, $"{42}");
    }

    static string BadReturn(int number)
    {
        using var scope = Temporary.Open();
        return string.Format("{0}", number);
    }

    static StrBuilder BadDraft(Arena work)
    {
        using var scope = Temporary.Open(work);
        return StrBuilder.Create(work);
    }

    static void BadWrong(Arena work, Arena other)
    {
        using var scope = Temporary.Open(work);
        StrBuilder.Create(other);
    }

    static void BadCopy(Arena work, Arena other)
    {
        using var scope = Temporary.Open(work);
        var draft = StrBuilder.Create(work);
        draft.ToArenaString(other);
    }

    static void BadOlder(Arena work, StrBuilder outside, bool useOutside)
    {
        using var scope = Temporary.Open(work);
        var draft = useOutside ? outside : StrBuilder.Create(work);
        draft.Append('!');
    }

    static void BadArray(object[] args)
    {
        using var scope = Temporary.Open();
        Console.WriteLine("{0}", args);
    }

    static void BadObject(object value)
    {
        using var scope = Temporary.Open();
        Console.WriteLine("{0}", value);
    }

    static void BadCustom(IFormatProvider provider, int value)
    {
        using var scope = Temporary.Open();
        string.Format(provider, "{0}", value);
    }

    static void BadHandler(Arena work, Arena other)
    {
        using var scope = Temporary.Open(work);
        Console.WriteLine(Str.Format(other, $"{42}")!);
    }

    static void BadReuse(Arena work)
    {
        using var scope = Temporary.Open(work);
        var handler = new StrBuilder.InterpolatedHandler(3, 0, work);
        handler.AppendLiteral("one");
        var text = Str.Format(work, ref handler);
        handler.AppendLiteral("two");
        Console.WriteLine(text!);
    }

    static void BadLate(Arena work)
    {
        StrBuilder draft;
        using (var scope = Temporary.Open(work))
            draft = StrBuilder.Create(work);
        draft.Append('!');
    }

    static ReadOnlySpan<char> BadView(Arena work)
    {
        using var scope = Temporary.Open(work);
        var draft = StrBuilder.Create(work);
        return draft.AsSpan();
    }
#endif

    static int Main()
    {
        Arena work = Arena.Create(4096);
        var kept = StrBuilder.Create(work);
        kept.Append("kept");
        nuint used = work.Used;
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            if (!KeepsScale(1234.50m)) return 4;
            CheckFormats();
            PrintValues();
            PrintFormats(1234567, 0.1 + 0.2);
            PrintLine(work, 3, "apple");
            PrintLine(work, 12, "melon");
            PrintLetter(work, 12.5m);
            Edit(work);
            if (!CheckHex(work) || DraftLength(work) != 140) return 1;
            if (work.Used != used || kept.Length != 4 || kept[0] != 'k') return 2;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before) return 3;
        unsafe { work.Destroy(); } // SAFETY: all uses of kept have finished.
        return 0;
    }
}
