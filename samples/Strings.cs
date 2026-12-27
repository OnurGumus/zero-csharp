// Example: string support in zero mode. The core library (zerocore) has ==, +,
// string switch and static string fields; lib/Str.cs, lib/StrBuilder.cs and
// lib/Out.cs add span operations, parsing, $"..." formatting and arena strings.
// Exit code = number of failed checks.
// Build: ./build.sh Strings

using System;
using System.Runtime.InteropServices;

namespace StringsSample;

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;
    static int s_one = 1; // read at run time, so the compiler can't fold the comparisons

    static void End(string section)
    {
        Console.WriteLine($"{(s_sectionFailures == 0 ? "PASS" : "FAIL")} {section} ({s_sectionChecks} checks)");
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
            Console.WriteLine($"  failed: {name}");
        }
    }

    static void Expect(string name, ReadOnlySpan<char> got, ReadOnlySpan<char> want)
    {
        s_sectionChecks++;
        if (!got.SequenceEqual(want))
        {
            s_sectionFailures++;
            Console.WriteLine($"  failed: {name}: got \"{got}\", want \"{want}\"");
        }
    }

    // Where a span's chars are, as a number: enough to compare two of them.
    static nint Address(ReadOnlySpan<char> span)
    {
        unsafe { fixed (char* p = span) return (nint)p; } // SAFETY: the address is only compared.
    }

    static bool Parses(string text, long want) => Str.TryParse(text, out long value) && value == want;

    static bool Rejects(string text) => !Str.TryParse(text, out long _);

    // Exact: Str.TryParse rounds correctly, like the C# compiler does for literals.
    static bool ParsesDouble(string text, double want) => Str.TryParse(text, out double got) && got == want;

    // NaN is the only value that is neither <= 0 nor > 0.
    static bool IsNaN(double x) => !(x <= 0) && !(x > 0);

    static bool RejectsDouble(string text) => !Str.TryParse(text, out double _);

    static int Classify(string? word)
    {
        switch (word)
        {
            case "alpha": return 1;
            case "beta": return 2;
            case "gamma": return 3;
            case "delta": return 4;
            case "epsilon": return 5;
            case "zeta": return 6;
            case "eta": return 7;
            default: return 0;
        }
    }

    // Static fields of reference types need the core library to allocate their
    // storage at startup (zerocore/Runtime/Startup.cs).
    static string? s_label = "initial";
    static string[] s_words = { "zero", "one" };

    // The arena every string in this sample is built in. A static, so the
    // helper methods can reach it; an Arena is a handle, cheap to pass or store.
    static Arena s_arena;

    public static int Main()
    {
        // ---- before the arena exists: allocating calls fail cleanly ----
        Check("Str.Format returns null", Str.Format(s_arena, $"x={1}") is null);
        Check("StrBuilder not created", !StrBuilder.Create(s_arena).IsCreated);
        Check("default StrBuilder rejects Append", !default(StrBuilder).Append("x"));
        Check("span operations still work", "abc".SequenceEqual("abc"));
        End("no arena: allocating calls fail cleanly");

        s_arena = Arena.Create(1 << 16);
        if (!s_arena.IsCreated)
        {
            Console.WriteLine("Arena.Create failed");
            return 1;
        }

        // ---- read-only operations: no allocation ----
        Check("Length via span", "hello".AsSpan().Length == 5);
        Check("equal", "abc".SequenceEqual("abc"));
        Check("different char", !"abc".SequenceEqual("abd"));
        Check("different length", !"abc".SequenceEqual("ab"));

        // new string(...) and a span's ToString, as in .NET: strings on the
        // heap, never freed (here rather than in SmallBuilders, which must
        // fit in a Commodore 64).
        char[] letters = { 'z', 'e', 'r', 'o' };
        ReadOnlySpan<char> middle = letters.AsSpan(1, 2);
        Check("new string(span)", new string(middle) == "er");
        Check("new string(char[])", new string(letters) == "zero" && new string((char[]?)null) == "");
        Check("new string(char[], start, length)", new string(letters, 2, 2) == "ro");
        Check("new string(char, count)", new string('-', 3) == "---" && new string('x', 0) == "");
        Check("span ToString", middle.ToString() == "er" && letters.AsSpan().ToString() == "zero");
        Check("other span ToString", new ReadOnlySpan<int>(new[] { 1, 2 }).ToString() == "System.ReadOnlySpan[2]");
        Check("null acts as empty", ((string?)null).SequenceEqual(""));
        Check("StartsWith", "hello world".StartsWith("hello"));
        Check("StartsWith empty", "hello".StartsWith(""));
        Check("StartsWith longer", !"hi".StartsWith("hello"));
        Check("EndsWith", "hello world".EndsWith("world"));
        Check("IndexOf char", "hello".IndexOf('l') == 2);
        Check("LastIndexOf char", "hello".LastIndexOf('l') == 3);
        Check("IndexOf string", "hello".IndexOf("lo") == 3);
        Check("IndexOf missing", "hello".IndexOf("xyz") == -1);
        Check("IndexOf empty", "hello".IndexOf("") == 0);
        Check("Contains", "hello".Contains("ell") && !"hello".Contains('z'));
        Expect("AsSpan(start)", "hello world".AsSpan(6), "world");
        Expect("AsSpan(start, length)", "hello world".AsSpan(0, 5), "hello");
        Check("Compare less", Str.Compare("abc", "abd") < 0);
        Check("Compare greater", Str.Compare("b", "a") > 0);
        Check("Compare prefix", Str.Compare("ab", "abc") < 0);
        Check("Compare equal", Str.Compare("abc", "abc") == 0);

        End("spans: compare, search, slice");

        Expect("Trim", "  hi \t\n".AsSpan().Trim(), "hi");
        Expect("TrimStart", "  hi \t\n".AsSpan().TrimStart(), "hi \t\n");
        Expect("TrimEnd", "  hi \t\n".AsSpan().TrimEnd(), "  hi");
        Check("Trim all whitespace", "   ".AsSpan().Trim().Length == 0);
        Expect("Split keeps empty parts", Join("a,b,,c"), "a|b||c");
        Expect("Split without separator", Join("abc"), "abc");
        Expect("Split empty string", Join(""), "");
        Expect("Split trailing separator", Join("a,"), "a|");
        // docs:split
        int parts = 0;
        ReadOnlySpan<char> csv = "x,y,z";
        foreach (Range part in csv.Split(',')) // no allocation
            if (!csv[part].IsEmpty)
                parts++;
        Check("Split count", parts == 3);
        // docs:end

        End("spans: trim and split");

        ReadOnlySpan<char> hello = "hello world";
        Check("IndexOfAny 2", hello.IndexOfAny('w', 'o') == 4 && hello.IndexOfAny('x', 'y') == -1);
        Check("IndexOfAny 3", hello.IndexOfAny('z', 'w', 'd') == 6);
        Check("IndexOfAny span", hello.IndexOfAny("dw") == 6 && hello.IndexOfAny("") == -1);
        Check("LastIndexOfAny 2", hello.LastIndexOfAny('o', 'l') == 9);
        Check("LastIndexOfAny 3", hello.LastIndexOfAny('h', 'e', 'x') == 1);
        Check("LastIndexOfAny span", hello.LastIndexOfAny("he") == 1 && hello.LastIndexOfAny("") == -1);
        Check("ContainsAny", hello.ContainsAny('x', 'w') && !hello.ContainsAny("xyz"));
        Check("IndexOfAnyExcept 1", hello.IndexOfAnyExcept('h') == 1 && "aaa".AsSpan().IndexOfAnyExcept('a') == -1);
        Check("IndexOfAnyExcept 2", " \t x".AsSpan().IndexOfAnyExcept(' ', '\t') == 3);
        Check("IndexOfAnyExcept 3", "abcabc".AsSpan().IndexOfAnyExcept('a', 'b', 'c') == -1);
        Check("IndexOfAnyExcept none", "xyz".AsSpan().IndexOfAnyExcept("") == 0 && "".AsSpan().IndexOfAnyExcept("") == -1);
        Check("LastIndexOfAnyExcept", "abc  ".AsSpan().LastIndexOfAnyExcept(' ') == 2 && "xyz".AsSpan().LastIndexOfAnyExcept("") == 2);
        Check("ContainsAnyExcept", !"aaa".AsSpan().ContainsAnyExcept('a') && "aab".AsSpan().ContainsAnyExcept("a"));
        ReadOnlySpan<char> mixed = "abc123";
        Check("IndexOfAnyInRange", mixed.IndexOfAnyInRange('0', '9') == 3 && mixed.LastIndexOfAnyInRange('a', 'z') == 2);
        Check("IndexOfAnyExceptInRange", mixed.IndexOfAnyExceptInRange('a', 'z') == 3 && mixed.LastIndexOfAnyExceptInRange('0', '9') == 2);
        Check("backwards range", mixed.IndexOfAnyInRange('9', '0') == -1 && mixed.IndexOfAnyExceptInRange('9', '0') == 0);
        Check("ContainsAnyInRange", !mixed.ContainsAnyInRange('A', 'Z') && mixed.ContainsAnyExceptInRange('a', 'c'));
        Span<int> numbers = new int[] { 5, 3, 8, 3 };
        Check("int span IndexOfAny", numbers.IndexOfAny(8, 3) == 1 && numbers.IndexOfAnyInRange(6, 10) == 2);
        Check("int span Count", numbers.Count(3) == 2 && numbers.LastIndexOfAnyExcept(3) == 2);
        Check("CountAny repeated values", "banana".AsSpan().CountAny("aab") == 4
            && numbers.CountAny(new int[] { 3, 8, 3 }) == 3);
        Check("CountAny separate values", "banana".AsSpan().CountAny('a', 'b') == 4
            && numbers.CountAny(3, 8) == 3 && numbers.CountAny(3) == numbers.Count(3));
        Check("CountAny empty", "banana".AsSpan().CountAny("") == 0 && "".AsSpan().CountAny("a") == 0);
        Check("Count char", "banana".AsSpan().Count('a') == 3);
        Check("Count span", "banana".AsSpan().Count("an") == 2 && "aaaa".AsSpan().Count("aa") == 2 && "abc".AsSpan().Count("") == 0);
        Check("CommonPrefixLength", hello.CommonPrefixLength("help") == 3 && "".AsSpan().CommonPrefixLength("x") == 0
            && "abc".AsSpan().CommonPrefixLength("abc") == 3);
        Check("StartsWith/EndsWith char", hello.StartsWith('h') && hello.EndsWith('d') && !"".AsSpan().StartsWith('h'));
        char[] dashes = { 'a', '-', 'b', '-', 'c' };
        dashes.AsSpan().Replace('-', '+');
        Expect("Replace in place", dashes, "a+b+c");
        Span<char> replaced = stackalloc char[6];
        "x.y.z".AsSpan().Replace(replaced, '.', '/');
        Expect("Replace into destination", replaced.Slice(0, 5), "x/y/z");
        ((ReadOnlySpan<char>)dashes).Replace(dashes, '+', '*');
        Expect("Replace onto itself", dashes, "a*b*c");
        Check("IsWhiteSpace", " \t\n".AsSpan().IsWhiteSpace() && "".AsSpan().IsWhiteSpace() && !" x ".AsSpan().IsWhiteSpace());
        Expect("Trim char", "xxhixx".AsSpan().Trim('x'), "hi");
        Expect("TrimStart char", "xxhixx".AsSpan().TrimStart('x'), "hixx");
        Expect("TrimEnd char", "xxhixx".AsSpan().TrimEnd('x'), "xxhi");
        Expect("Trim only that char", "xxxx".AsSpan().Trim('x'), "");
        Expect("Trim chars", "-=-hi=-".AsSpan().Trim("-="), "hi");
        Expect("TrimStart chars", "-=-hi=-".AsSpan().TrimStart("=-"), "hi=-");
        Expect("TrimEnd chars", "-=-hi=-".AsSpan().TrimEnd("=-"), "-=-hi");
        Expect("Trim no chars trims whitespace", " \thi ".AsSpan().Trim(""), "hi");
        char[] padded = { 'x', 'x', 'h', 'i', 'x' };
        Span<char> inner = padded.AsSpan().Trim('x');
        inner[0] = 'H';
        Expect("Span Trim stays writable", padded, "xxHix");
        char[] spaced = { ' ', 'a', '\t' };
        Span<char> word = spaced.AsSpan().Trim();
        Check("Span Trim whitespace", word.Length == 1 && word[0] == 'a'
            && spaced.AsSpan().TrimStart().Length == 2 && spaced.AsSpan().TrimEnd().Length == 2);
        ReadOnlySpan<int> zeros = new int[] { 0, 0, 7, 0 };
        Check("Trim any T", zeros.Trim(0).Length == 1 && zeros.Trim(0)[0] == 7
            && zeros.TrimStart(0).Length == 2 && zeros.TrimEnd(0).Length == 3);
        Check("Trim a set of T", zeros.Trim(new int[] { 0, 7 }).Length == 0 && zeros.Trim(new int[0]).Length == 4);
        Span<int> writable = new int[] { 1, 5, 1 };
        writable.Trim(1)[0] = 6;
        Check("Span<T> Trim stays writable", writable[1] == 6 && writable.TrimEnd(new int[] { 1 }).Length == 2);

        End("spans: search any, count, replace, trim chars");

        // The generic single-value searches, for any T (lib/Str.cs has the
        // char and byte ones, which C# picks for those).
        ReadOnlySpan<int> ints = new int[] { 4, 7, 1, 7, 9 };
        Check("IndexOf<int>", ints.IndexOf(7) == 1 && ints.IndexOf(5) == -1);
        Check("LastIndexOf<int>", ints.LastIndexOf(7) == 3 && ints.LastIndexOf(5) == -1);
        Check("Contains<int>", ints.Contains(9) && !ints.Contains(0));
        Check("IndexOf<int> span", ints.IndexOf(new int[] { 7, 9 }) == 3 && ints.IndexOf(new int[] { 7, 8 }) == -1
            && ints.IndexOf(ReadOnlySpan<int>.Empty) == 0 && ints.IndexOf(new int[6]) == -1);
        Check("LastIndexOf<int> span", ints.LastIndexOf(new int[] { 7 }) == 3 && ints.LastIndexOf(ReadOnlySpan<int>.Empty) == 5
            && ReadOnlySpan<int>.Empty.LastIndexOf(ReadOnlySpan<int>.Empty) == 0);
        Check("StartsWith/EndsWith<int> span", ints.StartsWith(new int[] { 4, 7 }) && !ints.StartsWith(new int[] { 7 })
            && ints.EndsWith(new int[] { 7, 9 }) && ints.EndsWith(ReadOnlySpan<int>.Empty) && !ints.EndsWith(new int[6]));
        Span<int> mutableInts = new int[] { 3, 1, 3 };
        Check("Span<int> twins", mutableInts.IndexOf(3) == 0 && mutableInts.LastIndexOf(3) == 2 && mutableInts.Contains(1)
            && mutableInts.IndexOf(new int[] { 1, 3 }) == 1 && mutableInts.LastIndexOf(new int[] { 3 }) == 2
            && mutableInts.StartsWith(new int[] { 3, 1 }) && mutableInts.EndsWith(new int[] { 1, 3 }));
        ReadOnlySpan<string?> maybeNames = new string?[] { "a", null, "b" };
        Check("IndexOf<string>, null too", maybeNames.IndexOf("b") == 2 && maybeNames.IndexOf((string?)null) == 1 && maybeNames.Contains("a")
            && maybeNames.IndexOf(new string?[] { null, "b" }) == 1);
        Check("SequenceCompareTo<int>", ints.SequenceCompareTo(new int[] { 4, 7, 2 }) == -1
            && ints.SequenceCompareTo(new int[] { 4, 7 }) == 1 && ints.SequenceCompareTo(ints) == 0
            && new int[] { 1 }.AsSpan().SequenceCompareTo(new int[] { 1, 2, 3 }) == -1);
        Check("SequenceCompareTo<char>: differences", "a".AsSpan().SequenceCompareTo("c") == -2
            && "ab".AsSpan().SequenceCompareTo("abcd") == -2 && "abcd".AsSpan().SequenceCompareTo("ab") == 2);
        Check("SequenceCompareTo<byte>: differences", new byte[] { 1 }.AsSpan().SequenceCompareTo(new byte[] { 5 }) == -4
            && new byte[] { 1 }.AsSpan().SequenceCompareTo(new byte[] { 1, 2, 3 }) == -2);
        Check("SequenceCompareTo<string>: null first", new string?[] { null }.AsSpan().SequenceCompareTo(new string?[] { "a" }) == -1
            && new string?[] { "a" }.AsSpan().SequenceCompareTo(new string?[] { null }) == 1);
        // SequenceCompareTo's answers are CompareTo's: as .NET's, the small
        // integer types and char answer with the difference, others -1, 0 or 1.
        int small = s_one;
        Check("CompareTo: differences for the small types",
            ((byte)small).CompareTo((byte)5) == -4 && ((sbyte)small).CompareTo((sbyte)-5) == 6
            && ((short)small).CompareTo((short)5) == -4 && ((ushort)small).CompareTo((ushort)5) == -4
            && ((char)(small + 'a')).CompareTo('a') == 1 && 'a'.CompareTo((char)(small + 'c')) == -3
            && small.CompareTo(5) == -1);
        Check("char LastIndexOf span", "abcabc".AsSpan().LastIndexOf("bc") == 4 && "abc".AsSpan().LastIndexOf("") == 3);

        End("spans: generic search");

        // MemoryMarshal: a span's bytes seen as other types, in place.
        // .NET 11 marks these unsafe: the types' bytes are taken on trust.
        unsafe
        {
            // SAFETY: int, long, short and byte have no references, and every
            // read and write stays inside its span; the C strings below are
            // zero-terminated and on the stack while used.
            byte[] raw = { 1, 0, 0, 0, 2, 0, 0, 0, 3 };
            Span<int> asInts = MemoryMarshal.Cast<byte, int>(raw.AsSpan());
            Check("Cast<byte, int>: whole ints only", asInts.Length == 2 && asInts[0] == MemoryMarshal.Read<int>(raw));
            asInts[1] = 0x01020304;
            Check("Cast: the same memory", MemoryMarshal.Read<int>(raw.AsSpan(4)) == 0x01020304);
            Check("Cast lengths, as .NET's", MemoryMarshal.Cast<int, byte>(new int[3]).Length == 12
                && MemoryMarshal.Cast<int, long>(new int[3]).Length == 1
                && MemoryMarshal.Cast<long, short>((ReadOnlySpan<long>)new long[3]).Length == 12);
            Span<short> shorts = stackalloc short[3];
            Check("AsBytes", MemoryMarshal.AsBytes(shorts).Length == 6 && MemoryMarshal.AsBytes((ReadOnlySpan<short>)shorts).Length == 6);
            Span<byte> buffer = stackalloc byte[11];
            MemoryMarshal.Write(buffer.Slice(1), 0x1122334455667788L);
            Check("Write and Read, unaligned", MemoryMarshal.Read<long>(buffer.Slice(1)) == 0x1122334455667788L);
            Check("TryRead", MemoryMarshal.TryRead(buffer.Slice(3), out long whole) && whole == MemoryMarshal.Read<long>(buffer.Slice(3))
                && !MemoryMarshal.TryRead(buffer.Slice(4), out long missing) && missing == 0);
            Check("TryWrite", MemoryMarshal.TryWrite(buffer.Slice(7), 5) && MemoryMarshal.Read<int>(buffer.Slice(7)) == 5
                && !MemoryMarshal.TryWrite(buffer.Slice(8), 5));
            Span<byte> four = stackalloc byte[4];
            MemoryMarshal.AsRef<int>(four) = 42;
            Check("AsRef", MemoryMarshal.Read<int>(four) == 42 && MemoryMarshal.AsRef<int>((ReadOnlySpan<byte>)four) == 42);
            {
                byte* narrow = stackalloc byte[3];
                narrow[0] = (byte)'h';
                narrow[1] = (byte)'i';
                narrow[2] = 0;
                char* wide = stackalloc char[2];
                wide[0] = 'x';
                wide[1] = '\0';
                Check("CreateReadOnlySpanFromNullTerminated", MemoryMarshal.CreateReadOnlySpanFromNullTerminated(narrow).Length == 2
                    && MemoryMarshal.CreateReadOnlySpanFromNullTerminated(wide).Length == 1
                    && MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)null).IsEmpty);
            }
        }

        End("spans: MemoryMarshal");

        const string fields = "a,,b, c, , d ,e";
        Expect("Split", SplitOn(fields, 10, ','), "7:a||b| c| | d |e");
        Expect("Split RemoveEmptyEntries", SplitOn(fields, 10, ',', StringSplitOptions.RemoveEmptyEntries), "6:a|b| c| | d |e");
        Expect("Split TrimEntries", SplitOn(fields, 10, ',', StringSplitOptions.TrimEntries), "7:a||b|c||d|e");
        Expect("Split both options", SplitOn(fields, 10, ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), "5:a|b|c|d|e");
        Expect("Split last slot takes the rest", SplitOn("a,b,c,d", 3, ','), "3:a|b|c,d");
        Expect("Split rest skips empty parts", SplitOn("a,,b,,,c,,d", 3, ',', StringSplitOptions.RemoveEmptyEntries), "3:a|b|c,,d");
        Expect("Split one slot", SplitOn(" x , y ", 1, ',', StringSplitOptions.TrimEntries), "1:x , y");
        Expect("Split no slots", SplitOn("a,b", 0, ','), "0:");
        Expect("Split empty source", SplitOn("", 4, ','), "1:");
        Expect("Split empty source, no empty parts", SplitOn("", 4, ',', StringSplitOptions.RemoveEmptyEntries), "0:");
        Expect("Split all separators, no empty parts", SplitOn(",,,", 4, ',', StringSplitOptions.RemoveEmptyEntries), "0:");
        Span<Range> ranges = stackalloc Range[8];
        int count = "a::b::::c".AsSpan().Split(ranges, "::");
        Expect("Split on a string", Parts("a::b::::c", ranges, count), "4:a|b||c");
        count = " ab ".AsSpan().Split(ranges, "", StringSplitOptions.TrimEntries);
        Expect("Split on an empty string", Parts(" ab ", ranges, count), "1:ab");
        count = "a,b;c".AsSpan().SplitAny(ranges, ",;");
        Expect("SplitAny", Parts("a,b;c", ranges, count), "3:a|b|c");
        count = "a b\tc  d".AsSpan().SplitAny(ranges, "");
        Expect("SplitAny whitespace", Parts("a b\tc  d", ranges, count), "5:a|b|c||d");
        count = "a b\tc  d".AsSpan().SplitAny(ranges, "", StringSplitOptions.RemoveEmptyEntries);
        Expect("SplitAny whitespace, no empty parts", Parts("a b\tc  d", ranges, count), "4:a|b|c|d");

        Expect("EnumerateLines", Lines("a\r\nb\rc\nd\fe\u0085f\u2028g\u2029h"), "8:a|b|c|d|e|f|g|h");
        Expect("EnumerateLines empty", Lines(""), "1:");
        Expect("EnumerateLines trailing newline", Lines("a\n"), "2:a|");
        Expect("EnumerateLines blank lines", Lines("\r\n\r\n"), "3:||");
        Expect("EnumerateRunes", Runes("a\U0001F389b"), "97|127881|98");
        Expect("EnumerateRunes lone surrogates", Runes("x\uD800y\uDC00\uD800"), "120|65533|121|65533|65533");

        End("spans: split into ranges, lines, runes");

        // ---- string's own search members, as .NET 11's ----
        const string world = "hello world";
        System.Text.Rune smile = new System.Text.Rune(0x1F600);
        const string smiles = "a\U0001F600b\U0001F600";
        Check("Empty", string.Empty == "" && string.Empty.Length == 0);
        Check("IsNullOrWhiteSpace", string.IsNullOrWhiteSpace(null) && string.IsNullOrWhiteSpace("")
            && string.IsNullOrWhiteSpace(" \t\n") && !string.IsNullOrWhiteSpace(" x "));
        Check("Contains string", world.Contains("o w") && !world.Contains("xyz") && world.Contains(""));
        Check("Contains char", world.Contains('w') && !world.Contains('z'));
        Check("Contains Rune", world.Contains(new System.Text.Rune('w')) && smiles.Contains(smile) && !world.Contains(smile));
        Check("Contains Rune ignoring case", world.Contains(new System.Text.Rune('W'), StringComparison.OrdinalIgnoreCase));
        Check("StartsWith/EndsWith string", world.StartsWith("hel") && !world.StartsWith("world") && world.StartsWith("")
            && world.EndsWith("rld") && !world.EndsWith("hello"));
        Check("StartsWith/EndsWith char", world.StartsWith('h') && world.EndsWith('d') && !"".StartsWith('h') && !"".EndsWith('\0'));
        Check("StartsWith/EndsWith char ignoring case", "Hello".StartsWith('h', StringComparison.OrdinalIgnoreCase)
            && !"Hello".StartsWith('h', StringComparison.Ordinal) && "Hello".EndsWith('O', StringComparison.OrdinalIgnoreCase));
        Check("StartsWith/EndsWith Rune", "\U0001F600x".StartsWith(smile) && smiles.EndsWith(smile) && !"x".EndsWith(smile)
            && "Ab".StartsWith(new System.Text.Rune('a'), StringComparison.OrdinalIgnoreCase));
        Check("IndexOf char", world.IndexOf('o') == 4 && world.IndexOf('o', 5) == 7 && world.IndexOf('o', 11) == -1);
        Check("IndexOf char in a range", world.IndexOf('o', 5, 2) == -1 && world.IndexOf('o', 5, 3) == 7);
        Check("IndexOf char ignoring case", world.IndexOf('O', 0, StringComparison.OrdinalIgnoreCase) == 4
            && world.IndexOf('O', 5, 6, StringComparison.OrdinalIgnoreCase) == 7);
        Check("IndexOf string", world.IndexOf("o w") == 4 && world.IndexOf("o", 5) == 7 && world.IndexOf("o", 0, 4) == -1);
        Check("IndexOf empty string", world.IndexOf("") == 0 && world.IndexOf("", 3) == 3);
        Check("IndexOf Rune", smiles.IndexOf(smile) == 1 && smiles.IndexOf(smile, 2) == 4 && smiles.IndexOf(smile, 2, 2) == -1);
        Check("IndexOf Rune ignoring case", smiles.IndexOf(new System.Text.Rune('B'), StringComparison.OrdinalIgnoreCase) == 3);
        char[] wr = { 'w', 'r' };
        Check("IndexOfAny", world.IndexOfAny(wr) == 6 && world.IndexOfAny(wr, 7) == 8 && world.IndexOfAny(wr, 7, 1) == -1
            && world.IndexOfAny(new char[0]) == -1);
        Check("LastIndexOf char", world.LastIndexOf('o') == 7 && world.LastIndexOf('o', 6) == 4);
        Check("LastIndexOf char in a range", world.LastIndexOf('o', 6, 2) == -1 && world.LastIndexOf('o', 7, 1) == 7
            && "".LastIndexOf('x', 5, 3) == -1);
        Check("LastIndexOf char ignoring case", world.LastIndexOf('O', StringComparison.OrdinalIgnoreCase) == 7
            && world.LastIndexOf('L', 5, StringComparison.OrdinalIgnoreCase) == 3);
        Check("LastIndexOf string", world.LastIndexOf("o") == 7 && world.LastIndexOf("o", 6) == 4 && world.LastIndexOf("l", 10, 3) == 9);
        Check("LastIndexOf empty string", world.LastIndexOf("") == 11);
        Check("LastIndexOf Rune", smiles.LastIndexOf(smile) == 4 && smiles.LastIndexOf(smile, 3) == 1);
        Check("LastIndexOfAny", world.LastIndexOfAny(new[] { 'h', 'e' }) == 1 && world.LastIndexOfAny(new[] { 'h', 'e' }, 0) == 0
            && world.LastIndexOfAny(new[] { 'd' }, 9) == -1);
        char[] copied = new char[5];
        "hello".CopyTo(1, copied, 0, 3);
        Expect("CopyTo array", copied.AsSpan(0, 3), "ell");
        Span<char> into = stackalloc char[5];
        "hi".CopyTo(into);
        Expect("CopyTo span", into.Slice(0, 2), "hi");
        Check("TryCopyTo", !"toolong".TryCopyTo(into) && "abc".TryCopyTo(into) && into.Slice(0, 3).SequenceEqual("abc"));
        Check("ToCharArray", new string("abc".ToCharArray()) == "abc" && new string("hello".ToCharArray(1, 3)) == "ell"
            && "abc".ToCharArray(3, 0).Length == 0 && "".ToCharArray().Length == 0);

        End("string: search, copy");

        // ---- string's members that make a new string, as .NET 11's ----
        const string hi = "hi";
        Check("Trim", "  hi \t".Trim() == "hi" && "  hi".TrimStart() == "hi" && "hi  ".TrimEnd() == "hi");
        Check("Trim changes nothing: same string", ReferenceEquals(hi.Trim(), hi) && ReferenceEquals(hi.Trim('x'), hi));
        Check("Trim everything: string.Empty", ReferenceEquals("   ".Trim(), string.Empty));
        Check("Trim chars", "xxhixx".Trim('x') == "hi" && "xyhiyx".Trim('x', 'y') == "hi" && " hi ".Trim(new char[0]) == "hi"
            && "xxhi".TrimStart('x') == "hi" && "hixy".TrimEnd('y', 'x') == "hi");
        Check("Trim Rune", "\U0001F600a\U0001F600".Trim(smile) == "a" && "\U0001F600a".TrimStart(smile) == "a"
            && "a\U0001F600".TrimEnd(smile) == "a");
        Check("Insert", "held".Insert(2, "llo wor") == "hello world" && "".Insert(0, "x") == "x" && ReferenceEquals(hi.Insert(1, ""), hi));
        Check("Remove", "hello".Remove(1, 3) == "ho" && "hello".Remove(2) == "he" && ReferenceEquals("hello".Remove(0, 5), string.Empty)
            && ReferenceEquals(hi.Remove(1, 0), hi));
        Check("PadLeft/PadRight", "7".PadLeft(3) == "  7" && "7".PadLeft(3, '0') == "007" && "7".PadRight(3, '.') == "7.."
            && ReferenceEquals(hi.PadLeft(2), hi));
        Check("Replace char", "a-b-c".Replace('-', '+') == "a+b+c" && ReferenceEquals(hi.Replace('x', 'y'), hi));
        Check("Replace string", "aaa".Replace("aa", "b") == "ba" && "banana".Replace("an", "") == "ba"
            && "banana".Replace("a", null) == "bnn" && ReferenceEquals(hi.Replace("xyz", "q"), hi));
        Check("Replace ignoring case", "Hello hello".Replace("HELLO", "bye", StringComparison.OrdinalIgnoreCase) == "bye bye"
            && "Hello hello".Replace("hello", "bye", false, System.Globalization.CultureInfo.InvariantCulture) == "Hello bye");
        Check("Replace Rune", "a\U0001F600b".Replace(smile, new System.Text.Rune('x')) == "axb"
            && ReferenceEquals(hi.Replace(smile, new System.Text.Rune('x')), hi));
        Check("TrimEnd Rune, all of it", "\U0001F600".TrimEnd(smile) == "" && "\U0001F600\U0001F600".TrimEnd(smile) == ""
            && "\U0001F600\U0001F600".Trim(smile) == "");
        ReadOnlySpan<string> items = new[] { "a", null!, "b" };
        int itemParts = 0;
        foreach (Range r in items.Split((string)null!))
            itemParts++;
        Check("Split on a null separator", itemParts == 2);
        Check("ReplaceLineEndings", "a\r\nb\rc\nd\u2028e".ReplaceLineEndings("|") == "a|b|c|d|e"
            && ReferenceEquals(world.ReplaceLineEndings("|"), world));
        Check("Split", string.Join("|", "a,,b".Split(',')) == "a||b" && "a,,b".Split(',').Length == 3);
        Check("Split options", string.Join("|", "a,,b".Split(',', StringSplitOptions.RemoveEmptyEntries)) == "a|b"
            && string.Join("|", "a, b ,c".Split(',', StringSplitOptions.TrimEntries)) == "a|b|c");
        Check("Split with a count", string.Join("|", "a,b,c".Split(',', 2)) == "a|b,c"
            && string.Join("|", "a,,b,,c".Split(',', 2, StringSplitOptions.RemoveEmptyEntries)) == "a|b,,c"
            && "a,b".Split(',', 1)[0] == "a,b" && "abc".Split(',', 0).Length == 0);
        Check("Split on whitespace", string.Join("|", "a b\tc".Split()) == "a|b|c");
        Check("Split on strings", string.Join("|", "a::b::c".Split("::")) == "a|b|c"
            && string.Join("|", "a::b:c".Split(new[] { "::", ":" }, StringSplitOptions.None)) == "a|b|c"
            && "abc".Split("")[0] == "abc");
        Check("Split empty", "".Split(',').Length == 1 && "".Split(',')[0] == "" && "".Split(',', StringSplitOptions.RemoveEmptyEntries).Length == 0);
        Check("Join", string.Join(", ", "a", "b", "c") == "a, b, c" && string.Join('-', new[] { "x", null, "y" }) == "x--y"
            && string.Join(",", new[] { "a", "b", "c" }, 1, 2) == "b,c");
        Check("Join enumerables and objects", string.Join("+", new System.Collections.Generic.List<string> { "1", "2" }) == "1+2"
            && string.Join(",", 1, 2, 3) == "1,2,3" && string.Join(";", new System.Collections.Generic.List<int> { 4, 5 }) == "4;5");
        Check("Concat", string.Concat((object?)null) == "" && string.Concat(1, "a", 'b') == "1ab"
            && string.Concat("ab".AsSpan(), "cd".AsSpan()) == "abcd"
            && string.Concat(new System.Collections.Generic.List<string> { "x", "y" }) == "xy");
        Check("Substring of nothing: string.Empty", ReferenceEquals("abc".Substring(1, 0), string.Empty));

        End("string: trim, split, replace, join");

        Check("123", Parses("123", 123));
        Check("-42", Parses("-42", -42));
        Check("+7", Parses("+7", 7));
        Check("long.MaxValue", Parses("9223372036854775807", 9223372036854775807));
        Check("long.MinValue", Parses("-9223372036854775808", -9223372036854775807 - 1));
        Check("overflow", Rejects("9223372036854775808"));
        Check("empty", Rejects(""));
        Check("sign only", Rejects("-"));
        Check("trailing junk", Rejects("12a"));
        Check("whitespace", Rejects(" 1"));

        End("parse");

        int parsedInt;
        ulong parsedULong;
        double parsedDouble;
        Check("int max", Str.TryParse("2147483647", out parsedInt) && parsedInt == 2147483647);
        Check("int min", Str.TryParse("-2147483648", out parsedInt) && parsedInt == -2147483647 - 1);
        Check("int overflow", !Str.TryParse("2147483648", out parsedInt));
        Check("ulong max", Str.TryParse("18446744073709551615", out parsedULong) && parsedULong == 18446744073709551615UL);
        Check("ulong overflow", !Str.TryParse("18446744073709551616", out parsedULong));
        Check("ulong negative", !Str.TryParse("-1", out parsedULong));
        Check("hex", Str.TryParseHex("ff", out parsedULong) && parsedULong == 255);
        Check("hex 0x", Str.TryParseHex("0xFF", out parsedULong) && parsedULong == 255);
        Check("hex max", Str.TryParseHex("FFFFFFFFFFFFFFFF", out parsedULong) && parsedULong == 18446744073709551615UL);
        Check("hex leading zeros", Str.TryParseHex("00000000000000000001", out parsedULong) && parsedULong == 1);
        Check("hex overflow", !Str.TryParseHex("10000000000000000", out parsedULong));
        Check("hex rejects", !Str.TryParseHex("0x", out parsedULong) && !Str.TryParseHex("fg", out parsedULong));
        End("parse: int, ulong, hex");

        Check("3.14", ParsesDouble("3.14", 3.14));
        Check("-0.5", ParsesDouble("-0.5", -0.5));
        Check("1e3", ParsesDouble("1e3", 1000));
        Check("1.5E-3", ParsesDouble("1.5E-3", 0.0015));
        Check(".5 and 5.", ParsesDouble(".5", 0.5) && ParsesDouble("5.", 5));
        Check("0.1 exact", Str.TryParse("0.1", out parsedDouble) && parsedDouble == 0.1);
        Check("123456.789 exact", Str.TryParse("123456.789", out parsedDouble) && parsedDouble == 123456.789);
        Check("1e22 exact", Str.TryParse("1e22", out parsedDouble) && parsedDouble == 1e22);
        Check("long mantissa", ParsesDouble("3.14159265358979323846264338", 3.14159265358979323846264338));
        Check("double max", ParsesDouble("1.7976931348623157e308", 1.7976931348623157e308));
        Check("tiny", ParsesDouble("2.2250738585072014e-308", 2.2250738585072014e-308));
        Check("denormal", Str.TryParse("4.9e-324", out parsedDouble) && parsedDouble > 0);
        Check("overflow to Infinity", Str.TryParse("1e400", out parsedDouble) && parsedDouble > 1e308);
        Check("underflow to 0", Str.TryParse("-1e-400", out parsedDouble) && parsedDouble == 0);
        Check("NaN", Str.TryParse("NaN", out parsedDouble) && IsNaN(parsedDouble));
        Check("Infinity", Str.TryParse("-Infinity", out parsedDouble) && parsedDouble < -1e308);
        Check("round trip with Format", ParsesDouble(Str.Format(s_arena, $"{-1234.5678:F4}")!, -1234.5678));
        Check("rejects", RejectsDouble("") && RejectsDouble(".") && RejectsDouble("e5") && RejectsDouble("1e")
            && RejectsDouble("1e+") && RejectsDouble("--1") && RejectsDouble("1.2.3") && RejectsDouble(" 1"));
        End("parse: double");

        // ---- the core library's string operators ----
        string? foo = "foo", bar = "bar", none = null;
        Check("==", foo == "foo" && !(foo == bar));
        Check("!=", foo != bar && !(foo != "foo"));
        Check("null ==", none == null && none != foo && foo != none);
        Check("Equals", foo.Equals("foo") && string.Equals(foo, "foo") && !foo.Equals(none));
        Check("IsNullOrEmpty", string.IsNullOrEmpty(none) && string.IsNullOrEmpty("") && !string.IsNullOrEmpty(foo));
        Check("+", foo + bar == "foobar");
        Check("+ with null", foo + none == "foo" && none + none == "");
        Check("+ seven operands", foo + "," + bar + "," + foo + "," + bar == "foo,bar,foo,bar");
        string built = "";
        for (int i = 0; i < 3; i++)
            built += "ab";
        Check("+= in a loop", built == "ababab");
        Check("$ with string holes", $"{foo}-{bar}" == "foo-bar");
        Check("switch", Classify("alpha") == 1 && Classify("eta") == 7 && Classify("omega") == 0 && Classify(none) == 0);
        End("core library: ==, +, switch");

        // ---- StringComparer, as .NET 11's ----
        StringComparer ordinal = StringComparer.Ordinal, ignoreCase = StringComparer.OrdinalIgnoreCase;
        string hashProbe = new string(new[] { 'a', '\0', 'c' });
        Check("Ordinal", ordinal.Compare("a", "B") > 0 && ordinal.Equals("a", "a") && !ordinal.Equals("a", "A")
            && ordinal.GetHashCode(hashProbe) == "a\0c".GetHashCode()
            && hashProbe.GetHashCode(StringComparison.Ordinal) == hashProbe.GetHashCode());
        Check("OrdinalIgnoreCase", ignoreCase.Equals("Hello", "HELLO") && ignoreCase.Compare("a", "B") < 0
            && ignoreCase.GetHashCode("abc") == ignoreCase.GetHashCode("ABC"));
        Check("null first", ordinal.Compare(null, "a") < 0 && ordinal.Compare("a", null) > 0 && ordinal.Equals(null, null)
            && !ignoreCase.Equals("a", null));
        Check("InvariantCulture", StringComparer.InvariantCulture.Equals("x", "x")
            && StringComparer.InvariantCultureIgnoreCase.Equals("x", "X") && !StringComparer.InvariantCulture.Equals("x", "X"));
        Check("FromComparison", ReferenceEquals(StringComparer.FromComparison(StringComparison.Ordinal), ordinal)
            && ReferenceEquals(StringComparer.FromComparison(StringComparison.OrdinalIgnoreCase), ignoreCase));
        Check("comparers equal when they compare alike", StringComparer.CurrentCulture.Equals(StringComparer.InvariantCulture)
            && StringComparer.Create(System.Globalization.CultureInfo.InvariantCulture, true).Equals(StringComparer.InvariantCultureIgnoreCase)
            && !ordinal.Equals(ignoreCase));
        Check("IsWellKnownOrdinalComparer", StringComparer.IsWellKnownOrdinalComparer(ignoreCase, out bool ignoring) && ignoring
            && StringComparer.IsWellKnownOrdinalComparer(System.Collections.Generic.EqualityComparer<string?>.Default, out bool notIgnoring) && !notIgnoring
            && !StringComparer.IsWellKnownOrdinalComparer(StringComparer.InvariantCulture, out _));
        Check("IsWellKnownCultureAwareComparer", StringComparer.IsWellKnownCultureAwareComparer(StringComparer.InvariantCultureIgnoreCase,
                out System.Globalization.CompareInfo? compareInfo, out System.Globalization.CompareOptions compareOptions)
            && compareOptions == System.Globalization.CompareOptions.IgnoreCase && compareInfo.Name == ""
            && !StringComparer.IsWellKnownCultureAwareComparer(ordinal, out _, out _));
        Check("non-generic", ((System.Collections.IComparer)ordinal).Compare("a", "b") < 0
            && ((System.Collections.IEqualityComparer)ignoreCase).Equals("A", "a"));
        var byName = new System.Collections.Generic.Dictionary<string, int>(ignoreCase);
        byName["Key"] = 1;
        Check("Dictionary ignoring case", byName.ContainsKey("KEY") && byName["key"] == 1);
        var names = new System.Collections.Generic.List<string> { "b", "C", "a" };
        names.Sort(ordinal);
        Check("List.Sort ordinal", names[0] == "C" && names[1] == "a" && names[2] == "b");
        names.Sort(ignoreCase);
        Check("List.Sort ignoring case", names[0] == "a" && names[1] == "b" && names[2] == "C");

        End("StringComparer");

        Check("preinitialized static string", s_label == "initial");
        s_label = Str.Format(s_arena, $"changed {1}");
        Check("assign static string", s_label == "changed 1");
        Check("static string array", s_words.Length == 2 && s_words[1] == "one");
        s_words[0] = "nil";
        Check("store into static array", s_words[0] == "nil");
        End("core library: static string fields");

        // ---- formatting: $"..." into new arena strings ----
        long min = -9223372036854775807 - 1;
        ulong max = 18446744073709551615UL;
        uint big = 4000000000;
        Expect("int", Str.Format(s_arena, $"x={42}"), "x=42");
        Expect("negative", Str.Format(s_arena, $"{-7}"), "-7");
        Expect("long.MinValue", Str.Format(s_arena, $"{min}"), "-9223372036854775808");
        Expect("ulong.MaxValue", Str.Format(s_arena, $"{max}"), "18446744073709551615");
        Expect("uint", Str.Format(s_arena, $"{big}"), "4000000000");
        Expect("hex", Str.Format(s_arena, $"{255:X}"), "FF");
        Expect("hex lower padded", Str.Format(s_arena, $"{255:x4}"), "00ff");
        Expect("min digits", Str.Format(s_arena, $"{7:D3}"), "007");
        Expect("min digits negative", Str.Format(s_arena, $"{-7:D3}"), "-007");

        End("format: integers");

        double zero = 0;
        Expect("F2", Str.Format(s_arena, $"{3.14159:F2}"), "3.14");
        // 2.5 is exact in binary: a tie, so the even digit, as in .NET.
        Expect("F0 rounds a tie to even", Str.Format(s_arena, $"{2.5:F0}"), "2");
        Expect("F0 rounds a tie to even, up", Str.Format(s_arena, $"{3.5:F0}"), "4");
        Expect("F2 rounding", Str.Format(s_arena, $"{123456.789:F2}"), "123456.79");
        Expect("float F3", Str.Format(s_arena, $"{1.5f:F3}"), "1.500");
        Expect("default trims zeros", Str.Format(s_arena, $"{0.1}"), "0.1");
        Expect("default whole number", Str.Format(s_arena, $"{1.0}"), "1");
        Expect("default negative", Str.Format(s_arena, $"{-2.25}"), "-2.25");
        Expect("default small", Str.Format(s_arena, $"{0.0001}"), "0.0001");
        Expect("default smaller: scientific", Str.Format(s_arena, $"{0.000001}"), "1E-06");
        Expect("default round-trips", Str.Format(s_arena, $"{0.1 + 0.2}"), "0.30000000000000004");
        Expect("huge F2 stays fixed", Str.Format(s_arena, $"{1e20:F2}"), "100000000000000000000.00");
        Expect("N2", Str.Format(s_arena, $"{1234567.891:N2}"), "1,234,567.89");
        Expect("E3", Str.Format(s_arena, $"{1234.56:E3}"), "1.235E+003");
        Expect("NaN", Str.Format(s_arena, $"{zero / zero}"), "NaN");
        Expect("Infinity", Str.Format(s_arena, $"{1 / zero}"), "Infinity");
        Expect("-Infinity", Str.Format(s_arena, $"{-1 / zero}"), "-Infinity");

        End("format: doubles");

        string name = "bob";
        string? nothing = null;
        ReadOnlySpan<char> span = "world".AsSpan();
        Expect("string", Str.Format(s_arena, $"hi {name}!"), "hi bob!");
        Expect("null string", Str.Format(s_arena, $"[{nothing}]"), "[]");
        Expect("span", Str.Format(s_arena, $"hello {span}"), "hello world");
        Expect("char", Str.Format(s_arena, $"{'c'}"), "c");
        Expect("bool", Str.Format(s_arena, $"{true}/{false}"), "True/False");
        Expect("decimal", Str.Format(s_arena, $"{2.675m:F2} {1.50m}"), "2.68 1.50");
        Expect("int hex is 32 bits", Str.Format(s_arena, $"{-1:X}"), "FFFFFFFF");
        Expect("sbyte hex is 8 bits", Str.Format(s_arena, $"{(sbyte)-1:X}"), "FF");
        Expect("right-align", Str.Format(s_arena, $"[{42,5}]"), "[   42]");
        Expect("left-align", Str.Format(s_arena, $"[{42,-5}]"), "[42   ]");
        Expect("align string", Str.Format(s_arena, $"[{"ab",4}]"), "[  ab]");
        Expect("align + format", Str.Format(s_arena, $"[{3.5,6:F1}]"), "[   3.5]");
        Expect("too long for width", Str.Format(s_arena, $"[{"toolong",3}]"), "[toolong]");

        End("format: other values and alignment");

        // ---- arena strings are real strings ----
        // docs:real-string
        string? s = Str.Format(s_arena, $"n={5}");
        Check("Length", s!.Length == 3);
        Check("indexer", s[0] == 'n' && s[2] == '5');
        unsafe
        {
            // SAFETY: s has Length chars plus a terminator.
            fixed (char* p = s)
                Check("null-terminated like a literal", p[3] == '\0');
        }
        // docs:end
        Expect("Concat 2", Str.Concat(s_arena, "ab", "cd"), "abcd");
        Expect("Concat 3", Str.Concat(s_arena, "a", "b", "c"), "abc");
        Expect("Concat with slice", Str.Concat(s_arena, "hello world".AsSpan(0, 5), "!"), "hello!");
        Expect("ToArenaString", Str.ToArenaString(s_arena, "xyz"), "xyz");
        Check("ToArenaString copies", !ReferenceEquals(Str.ToArenaString(s_arena, name), name));

        // docs:restore
        // Temporary strings: free them with Restore and keep the rest.
        nuint usedBefore = s_arena.Used;
        Arena.Mark mark = s_arena.Save();
        bool temporaryOk;
        {   // temporary can't be named after this block, so not after the Restore
            var temporary = Str.Format(s_arena, $"{name} has {name.Length} letters");
            temporaryOk = temporary?.EndsWith("3 letters") == true;
        }
        unsafe { s_arena.Restore(mark); } // SAFETY: nothing from the block was kept.
        // docs:end
        Check("Save/Restore frees temporary strings", temporaryOk && s_arena.Used == usedBefore);
        Check("earlier strings survive Restore", s == "n=5");

        usedBefore = s_arena.Used;
        // docs:scratch
        // Or build in scratch memory and copy only the result out: the
        // draft goes when the callback returns, the copy stays in s_arena.
        string? kept = Arena.Scratch(ref s_arena,
            static (scoped ScratchScope scratch, scoped ref Arena keep) =>
            {
                ScratchText draft = scratch.Text();
                for (int i = 0; i < 50; i++)
                    draft.Append($"{i} ");
                return draft.ToArenaString(keep);
            });
        // docs:end
        Check("scratch: result copied out", kept!.StartsWith("0 1 2 ") && kept!.EndsWith("48 49 "));
        Check("scratch: only the result is kept", s_arena.Used - usedBefore == (nuint)(System.Runtime.CompilerServices.RuntimeHelpers.OffsetToStringData + (kept.Length + 1) * 2));

        End("arena strings");

        // ---- StrBuilder ----
        // docs:builder-append
        StrBuilder sb = StrBuilder.Create(s_arena, 16);
        for (int i = 0; i < 200; i++)
            sb.Append($"{i},");
        Check("grows past capacity: 690 chars", sb.Length == 690);
        Check("contents start", sb.AsSpan().StartsWith("0,1,2,3,"));
        Check("contents end", sb.AsSpan().EndsWith("198,199,"));
        // docs:end
        sb.Clear();
        sb.Append("sum");
        sb.Append('=');
        sb.Append(-12);
        Expect("Append span, char, long", sb.AsSpan(), "sum=-12");
        StrBuilder copy = sb;
        copy.Append("!");
        Expect("copies share contents", sb.AsSpan(), "sum=-12!");
        Expect("ToArenaString", sb.ToArenaString(), "sum=-12!");
        sb.Clear();
        Check("Clear", sb.Length == 0 && sb.IsCreated);

        // docs:builder-edit
        StrBuilder text = StrBuilder.Create(s_arena);
        text.Append("the cat sat on the mat");
        text.Replace("at", "og");           // "the cog sog on the mog"
        text.Insert(0, "Look: ");           // "Look: the cog sog on the mog"
        text.Remove(10, 4);                 // "Look: the sog on the mog"
        text[6] = 'T';                      // "Look: The sog on the mog"
        // docs:end
        Expect("Replace, Insert, Remove, indexer", text.AsSpan(),
            "Look: The sog on the mog");

        // The expected results come from .NET's StringBuilder.
        StrBuilder edit = StrBuilder.Create(s_arena, 16);
        edit.Append("world");
        edit.Insert(0, "hello ");
        edit.Insert(5, ',');
        edit.Insert(12, "!");
        Expect("Insert at the start, middle and end", edit.AsSpan(), "hello, world!");
        edit.Clear();
        edit.Append("x=");
        edit.Insert(2, -42);
        Expect("Insert a number", edit.AsSpan(), "x=-42");
        edit.Clear();
        edit.Append("hello, world");
        edit.Remove(5, 7);
        Expect("Remove", edit.AsSpan(), "hello");
        edit.Clear();
        edit.Append("a-b-c");
        // Something allocated after the buffer, so it can't grow in place.
        s_arena.AllocArray<byte>(8);
        edit.Replace("-", "=========>");     // 23 chars: past the 16 it has
        Expect("Replace that grows into a new buffer", edit.AsSpan(), "a=========>b=========>c");
        edit.Replace("=========>", "-");
        Expect("Replace that shrinks", edit.AsSpan(), "a-b-c");
        edit.Clear();
        edit.Append("aaaa");
        edit.Replace("aa", "a");
        Expect("Replace left to right, without overlaps", edit.AsSpan(), "aa");
        edit.Clear();
        edit.Append("one two two two");
        edit.Replace("two", "2", 4, 7);
        Expect("Replace within a range", edit.AsSpan(), "one 2 2 two");
        edit.Replace('o', '0');
        Expect("Replace a char", edit.AsSpan(), "0ne 2 2 tw0");
        Check("Replace with no match", edit.Replace("xyz", "!") && edit.AsSpan().SequenceEqual("0ne 2 2 tw0"));
        StrBuilder many = StrBuilder.Create(s_arena, 16);
        for (int i = 0; i < 100; i++)
            many.Append('a');
        nint before = Address(many.AsSpan());
        many.Replace("a", "bcd");
        bool allBcd = many.Length == 300;
        for (int i = 0; allBcd && i < 300; i += 3)
            allBcd = many.AsSpan().Slice(i, 3).SequenceEqual("bcd");
        // (Not with per-allocation protection: nothing grows in place.)
        bool guarded = Arena.PageProtection is PageProtection.Overruns or PageProtection.Underruns;
        Check("Replace that grows in place", allBcd && (Address(many.AsSpan()) == before || guarded));
        edit.Clear();
        edit.Append("abc");
        edit.Insert(1, edit.AsSpan());
        Expect("Insert the builder's own text", edit.AsSpan(), "aabcbc");
        edit.Clear();
        edit.Append("x-y");
        edit.Replace("-", edit.AsSpan());
        Expect("Replace with the builder's own text", edit.AsSpan(), "xx-yy");
        Check("Insert into a not-created builder", !default(StrBuilder).Insert(0, "x"));

        Arena capped = Arena.Create(128, maxCapacity: 128);
        nuint used = capped.Used;
        Check("Oversized capacity leaves the arena untouched",
            !StrBuilder.Create(capped, int.MaxValue).IsCreated && capped.Used == used);
        StrBuilder bounded = StrBuilder.Create(capped, 16);
        used = capped.Used;
        Check("Append fits exactly without allocating", bounded.Append("0123456789abcdef") &&
            bounded.Length == 16 && capped.Used == used);
        nint original = Address(bounded.AsSpan());
        Check("Failed growth preserves the text",
            !bounded.Append(stackalloc char[80]) && !bounded.Insert(1, stackalloc char[80]) &&
            !bounded.Replace("a", stackalloc char[80]) && bounded.AsSpan().SequenceEqual("0123456789abcdef")
            && Address(bounded.AsSpan()) == original && capped.Used == used);
        unsafe { capped.Destroy(); } // SAFETY: bounded is no longer used.

        StrBuilder self = StrBuilder.Create(s_arena, 16);
        self.Append("0123456789");
        s_arena.Alloc<int>(); // force the append to move the buffer
        original = Address(self.AsSpan());
        Check("Append the builder's own text across a move", self.Append(self.AsSpan()) &&
            Address(self.AsSpan()) != original && self.AsSpan().SequenceEqual("01234567890123456789"));

        End("StrBuilder");

        // ---- Out: $"..." straight to stdout ----
        Console.WriteLine();
        // docs:table
        Console.WriteLine($"{"item",-8}|{"qty",5}|{"price",9}");
        Console.WriteLine($"{"apple",-8}|{3,5}|{1.25,9:F2}");
        Console.WriteLine($"{"melon",-8}|{12,5}|{0.5,9:F2}");
        // docs:end
        Console.WriteLine($"UTF-8: héllo wörld, 世界, 🎉 ({"🎉".Length} UTF-16 chars)");
        Console.WriteLine();
        Console.WriteLine($"failures: {s_failures}");
        return s_failures;
    }

    static bool ReferenceEquals(string? a, string? b) => (object?)a == (object?)b;

    // Split into at most `slots` ranges, as "count:part|part|...".
    static string? SplitOn(string text, int slots, char separator, StringSplitOptions options = StringSplitOptions.None)
    {
        Span<Range> ranges = stackalloc Range[slots];
        int count = text.AsSpan().Split(ranges, separator, options);
        return Parts(text, ranges, count);
    }

    static string? Parts(ReadOnlySpan<char> source, ReadOnlySpan<Range> ranges, int count)
    {
        StrBuilder sb = StrBuilder.Create(s_arena);
        sb.Append(count);
        sb.Append(':');
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
                sb.Append('|');
            sb.Append(source[ranges[i]]);
        }
        return sb.ToArenaString();
    }

    static string? Lines(string text)
    {
        StrBuilder sb = StrBuilder.Create(s_arena);
        int count = 0;
        foreach (ReadOnlySpan<char> line in text.AsSpan().EnumerateLines())
        {
            if (count++ > 0)
                sb.Append('|');
            sb.Append(line);
        }
        StrBuilder result = StrBuilder.Create(s_arena);
        result.Append(count);
        result.Append(':');
        result.Append(sb.AsSpan());
        return result.ToArenaString();
    }

    static string? Runes(string text)
    {
        StrBuilder sb = StrBuilder.Create(s_arena);
        bool first = true;
        foreach (System.Text.Rune rune in text.AsSpan().EnumerateRunes())
        {
            if (!first)
                sb.Append('|');
            sb.Append(rune.Value);
            first = false;
        }
        return sb.ToArenaString();
    }

    // Split, joined with '|', as a new arena string.
    static string? Join(string text)
    {
        StrBuilder sb = StrBuilder.Create(s_arena);
        bool first = true;
        ReadOnlySpan<char> chars = text;
        foreach (Range part in chars.Split(','))
        {
            if (!first)
                sb.Append('|');
            sb.Append(chars[part]);
            first = false;
        }
        return sb.ToArenaString();
    }
}
