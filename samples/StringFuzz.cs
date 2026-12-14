// Test: string's and the spans' text operations on random inputs, against
// .NET. The same seeded generator makes the same inputs everywhere; each
// section prints one digest of every result it got. tests/expected holds
// what .NET printed (dotnet/test.sh runs this on .NET too), so a different
// digest on any target is a difference from .NET.
//
// To find the case: "StringFuzz verbose <section>" prints every input and
// result of one section, on each side, to diff.
// Build: ./build.sh StringFuzz

using System;
using System.Collections.Generic;

namespace StringFuzzSample;

public static class Program
{
    const int Cases = 300;

    static ulong s_random = 0x9E3779B97F4A7C15;
    static ulong s_digest;
    static string? s_verbose; // the section to print, or null

    // xorshift64*: the same numbers on every target.
    static uint Next()
    {
        s_random ^= s_random >> 12;
        s_random ^= s_random << 25;
        s_random ^= s_random >> 27;
        return (uint)((s_random * 0x2545F4914F6CDD1DUL) >> 32);
    }

    static int Below(int n) => n <= 0 ? 0 : (int)(Next() % (uint)n);

    static bool Chance(int percent) => Below(100) < percent;

    // Few chars, so that searches and splits find things: letters in both
    // cases, separators, whitespace and line ends, non-ASCII, and the halves
    // of a surrogate pair, which appear alone as well as together.
    static readonly char[] Alphabet =
    {
        'a', 'b', 'A', 'B', 'x', ' ', '\t', '\r', '\n', ',', ';', ':', 'é', 'É',
        '\u0085', '\u2028', ' ', '\uD83D', '\uDE00', '0',
    };

    static string Text(int max)
    {
        int length = Below(max + 1);
        char[] chars = new char[length];
        for (int i = 0; i < length; i++)
        {
            if (i + 1 < length && Chance(8))
            {
                chars[i++] = '\uD83D';
                chars[i] = '\uDE00';
                continue;
            }
            chars[i] = Alphabet[Below(Alphabet.Length)];
        }
        return new string(chars);
    }

    static char Char() => Alphabet[Below(Alphabet.Length)];

    // One or two chars (drawn in this order on every target).
    static char[] Chars()
    {
        if (Chance(50))
            return new[] { Char() };
        char first = Char();
        return new[] { first, Char() };
    }

    static string Piece() => Chance(10) ? "" : Text(3);

    static StringSplitOptions Options() => (StringSplitOptions)Below(4);

    static readonly System.Text.Rune Smile = new System.Text.Rune(0x1F600);

    // ---- the digest (FNV-1a over everything a case produced) ----

    static void Mix(int value)
    {
        for (int i = 0; i < 4; i++)
        {
            s_digest ^= (byte)(value >> (8 * i));
            s_digest *= 0x100000001B3UL;
        }
        if (s_verbose != null)
            Console.Write(" " + value.ToString());
    }

    static void Mix(bool value) => Mix(value ? 1 : 0);

    static void Mix(ReadOnlySpan<char> text) => Mix(text.ToString());

    static void Mix(string text)
    {
        if (text == null)
        {
            Mix(-1);
            return;
        }
        Mix(text.Length);
        foreach (char c in text)
        {
            s_digest ^= c;
            s_digest *= 0x100000001B3UL;
        }
        if (s_verbose != null)
            Console.Write(" \"" + Show(text) + "\"");
    }

    static void Mix(string[] parts)
    {
        Mix(parts.Length);
        foreach (string part in parts)
            Mix(part);
    }

    static void Mix(Range range, int length)
    {
        Mix(range.Start.GetOffset(length));
        Mix(range.End.GetOffset(length));
    }

    static string Show(string text)
    {
        System.Text.StringBuilder shown = new System.Text.StringBuilder();
        foreach (char c in text)
        {
            if (c >= ' ' && c < 0x7F && c != '"' && c != '\\')
                shown.Append(c);
            else
                shown.Append("\\u").Append(((int)c).ToString("X4"));
        }
        return shown.ToString();
    }

    // Starts a case: in verbose mode, a line naming it and its input.
    static void Case(int i, string input)
    {
        if (s_verbose != null)
        {
            Console.WriteLine();
            Console.Write(i.ToString() + " \"" + Show(input) + "\":");
        }
    }

    delegate void Body(int i);

    // Runs a section's cases in an arena reset after each, so the strings
    // they make don't pile up, and prints its digest.
    static void Section(string name, Body body)
    {
        if (s_verbose != null && s_verbose != name)
            return;
        s_digest = 0xCBF29CE484222325UL;
        Arena arena = Arena.Create(1 << 16);
        for (int i = 0; i < Cases; i++)
        {
            Arena.ObjectScope objects;
            // SAFETY: nothing a case makes is kept past the Reset.
            unsafe { objects = arena.AllocateObjectsHere(); }
            using (objects)
                body(i);
            unsafe { arena.Reset(); } // SAFETY: see above.
        }
        unsafe { arena.Destroy(); } // SAFETY: nothing points into it any more.
        if (s_verbose != null)
            Console.WriteLine();
        Console.WriteLine(name + " " + s_digest.ToString("x16"));
    }

    public static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "verbose")
            s_verbose = args[1];

        Section("trim", i =>
        {
            string s = Text(8);
            Case(i, s);
            char c = Char();
            char[] set = Chars();
            Mix(s.Trim()); Mix(s.TrimStart()); Mix(s.TrimEnd());
            Mix(s.Trim(c)); Mix(s.TrimStart(c)); Mix(s.TrimEnd(c));
            Mix(s.Trim(set)); Mix(s.TrimStart(set)); Mix(s.TrimEnd(set));
            Mix(s.Trim(Smile)); Mix(s.TrimStart(Smile)); Mix(s.TrimEnd(Smile));
            ReadOnlySpan<char> span = s;
            Mix(span.Trim()); Mix(span.Trim(c)); Mix(span.TrimStart(set)); Mix(span.TrimEnd(set));
            Mix(span.Trim(ReadOnlySpan<char>.Empty));
        });

        Section("search", i =>
        {
            string s = Text(10);
            Case(i, s);
            char c = Char();
            string value = Text(2);
            int start = Below(s.Length + 1);
            int count = Below(s.Length - start + 1);
            Mix(s.IndexOf(c)); Mix(s.IndexOf(c, start)); Mix(s.IndexOf(c, start, count));
            Mix(s.IndexOf(value)); Mix(s.IndexOf(value, start)); Mix(s.IndexOf(value, start, count));
            Mix(s.IndexOf(value, StringComparison.OrdinalIgnoreCase));
            Mix(s.IndexOf(c, start, count, StringComparison.OrdinalIgnoreCase));
            Mix(s.IndexOfAny(Chars())); Mix(s.IndexOfAny(Chars(), start, count));
            Mix(s.Contains(value)); Mix(s.Contains(c));
            Mix(s.StartsWith(value)); Mix(s.EndsWith(value)); Mix(s.StartsWith(c)); Mix(s.EndsWith(c));
            Mix(s.StartsWith(value, StringComparison.OrdinalIgnoreCase));
            Mix(s.IndexOf(Smile)); Mix(s.LastIndexOf(Smile)); Mix(s.Contains(Smile));
            Mix(s.LastIndexOf(c)); Mix(s.LastIndexOf(value)); Mix(s.LastIndexOfAny(Chars()));
            if (s.Length > 0)
            {
                // LastIndexOf searches the count chars that end at startIndex.
                int last = Below(s.Length);
                int back = Below(last + 2);
                Mix(s.LastIndexOf(c, last)); Mix(s.LastIndexOf(c, last, back));
                Mix(s.LastIndexOf(value, last, back)); Mix(s.LastIndexOfAny(Chars(), last, back));
                Mix(s.LastIndexOf(c, last, back, StringComparison.OrdinalIgnoreCase));
                Mix(s.LastIndexOf(value, last, back, StringComparison.OrdinalIgnoreCase));
            }
        });

        Section("split", i =>
        {
            string s = Text(10);
            Case(i, s);
            char c = Char();
            StringSplitOptions options = Options();
            int count = Below(5);
            Mix(s.Split(c)); Mix(s.Split(c, options)); Mix(s.Split(c, count, options));
            Mix(s.Split(Chars(), count, options)); Mix(s.Split());
            Mix(s.Split(Text(2), options)); Mix(s.Split(Text(2), count, options));
            Mix(s.Split(new[] { Text(2), Chance(20) ? null! : Text(1), Text(2) }, count, options));
            Mix(s.Split(Smile, options));
        });

        Section("span split", i =>
        {
            string s = Text(10);
            Case(i, s);
            ReadOnlySpan<char> span = s;
            char c = Char();
            foreach (Range r in span.Split(c))
                Mix(r, span.Length);
            foreach (Range r in span.Split(Text(2).AsSpan()))
                Mix(r, span.Length);
            foreach (Range r in span.SplitAny(Chars()))
                Mix(r, span.Length);
            foreach (Range r in span.SplitAny(ReadOnlySpan<char>.Empty))
                Mix(r, span.Length);
            Span<Range> ranges = stackalloc Range[6];
            Span<Range> some = ranges.Slice(0, Below(7));
            int n = span.Split(some, c, Options());
            Mix(n);
            for (int k = 0; k < n; k++)
                Mix(some[k], span.Length);
            n = span.Split(some, Text(2).AsSpan(), Options());
            Mix(n);
            for (int k = 0; k < n; k++)
                Mix(some[k], span.Length);
            n = span.SplitAny(some, Chance(25) ? ReadOnlySpan<char>.Empty : Chars(), Options());
            Mix(n);
            for (int k = 0; k < n; k++)
                Mix(some[k], span.Length);
        });

        Section("replace", i =>
        {
            string s = Text(10);
            Case(i, s);
            string old = Text(2);
            if (old.Length == 0)
                old = "a";
            Mix(s.Replace(Char(), Char()));
            Mix(s.Replace(old, Text(3))); Mix(s.Replace(old, null));
            Mix(s.Replace(old, Text(2), StringComparison.OrdinalIgnoreCase));
            Mix(s.Replace(Smile, new System.Text.Rune('q'))); Mix(s.Replace(new System.Text.Rune('a'), Smile));
            Mix(s.ReplaceLineEndings("|")); Mix(s.ReplaceLineEndings("\r\n")); Mix(s.ReplaceLineEndings("\n"));
            int at = Below(s.Length + 1);
            Mix(s.Insert(at, Text(3)));
            Mix(s.Remove(at)); Mix(s.Remove(at, Below(s.Length - at + 1)));
            Mix(s.PadLeft(Below(14))); Mix(s.PadRight(Below(14), Char()));
            Mix(s.Substring(at, Below(s.Length - at + 1)));
        });

        Section("join", i =>
        {
            string?[] parts = new string?[Below(5)];
            for (int k = 0; k < parts.Length; k++)
                parts[k] = Chance(15) ? null : Piece();
            string? separator = Chance(15) ? null : Text(2);
            Case(i, separator ?? "(null)");
            Mix(string.Join(separator, parts)); Mix(string.Join(Char(), parts));
            int start = Below(parts.Length + 1);
            Mix(string.Join(separator, parts, start, Below(parts.Length - start + 1)));
            Mix(string.Join(separator, new List<string?>(parts)));
            Mix(string.Join(separator, new object?[] { Below(100), null, Piece(), 'z' }));
            Mix(string.Join(separator, new List<int> { Below(9), Below(9) }));
            Mix(string.Concat(parts)); Mix(string.Concat(new List<string?>(parts)));
            Mix(string.Concat(Piece().AsSpan(), Piece().AsSpan(), Piece().AsSpan()));
            Mix(string.Concat(Below(50), Piece()));
        });

        Section("span search", i =>
        {
            string s = Text(10);
            Case(i, s);
            ReadOnlySpan<char> span = s;
            char a = Char(), b = Char();
            Mix(span.IndexOfAny(a, b)); Mix(span.LastIndexOfAny(a, b)); Mix(span.IndexOfAny(Chars()));
            Mix(span.IndexOfAnyExcept(a)); Mix(span.IndexOfAnyExcept(Chars())); Mix(span.LastIndexOfAnyExcept(a, b));
            Mix(span.IndexOfAnyInRange('a', 'z')); Mix(span.LastIndexOfAnyExceptInRange(' ', '~'));
            Mix(span.Count(a)); Mix(span.Count(Text(2).AsSpan()));
            Mix(span.CommonPrefixLength(Text(10).AsSpan()));
            Mix(span.StartsWith(a)); Mix(span.EndsWith(b)); Mix(span.IsWhiteSpace());
            foreach (ReadOnlySpan<char> line in span.EnumerateLines())
                Mix(line);
            foreach (System.Text.Rune rune in span.EnumerateRunes())
                Mix(rune.Value);
            char[] buffer = s.ToCharArray();
            buffer.AsSpan().Replace(a, b);
            Mix(new string(buffer));
        });

        return 0;
    }
}
