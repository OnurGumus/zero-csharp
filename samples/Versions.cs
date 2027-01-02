using System;

namespace VersionsSample;

public static class Program
{
    static T FromBytes<T>(ReadOnlySpan<byte> text) where T : IUtf8SpanParsable<T> =>
        T.Parse(text, null);

    static bool Errors()
    {
        try { Version.Parse((string)null!); return false; }
        catch (ArgumentNullException e) { if (e.ParamName != "input") return false; }

        try { Version.Parse("x.2.3.4.5"); return false; }
        catch (ArgumentException e) { if (e.ParamName != "input") return false; }

        try { Version.Parse("1.bad"); return false; }
        catch (FormatException e)
        {
            if (e.Message != "The input string '1.bad' was not in a correct format.") return false;
        }

        try { Version.Parse("1.2147483648"u8); return false; }
        catch (OverflowException) { }

        try { _ = new Version("1.2.-1"); return false; }
        catch (ArgumentOutOfRangeException e) { if (e.ParamName != "build") return false; }

        try { _ = new Version(0, 0, 1, -1); return false; }
        catch (ArgumentOutOfRangeException e) { if (e.ParamName != "revision") return false; }

        try { new Version(0, 1).ToString(3); return false; }
        catch (ArgumentException e) { if (e.ParamName != "fieldCount") return false; }

        try { new Version().CompareTo("1.0"); return false; }
        catch (ArgumentException e) { return e.ParamName == "version"; }
    }

    public static int Main()
    {
        var a = new Version("1.2");
        var b = Version.Parse("1.2.0".AsSpan());
        var c = FromBytes<Version>("1.2.0.0"u8);
        if (new Version().ToString() != "0.0" || a.Build != -1 || b.Revision != -1 ||
            a.MajorRevision != -1 || a.MinorRevision != -1) return 1;
        if (!(a < b && b < c && c > a && a <= b && c >= b && a > null) ||
            a.CompareTo((object)b) != -1 || a.Equals(c) || a.GetHashCode() != 0x102FFFFF)
            return 2;
        var copy = (Version)((ICloneable)b).Clone();
        if (copy != b || ReferenceEquals(copy, b) || !copy.Equals((object)b)) return 3;
        if (!Version.TryParse(" +01. 02 .+0. -0 ", out var parsed) || parsed != c ||
            !Version.TryParse("1.2"u8, out var utf8) || utf8 != a ||
            Version.TryParse((string?)null, out var absent) || absent is not null ||
            Version.TryParse("1.2.-1".AsSpan(), out var negative) || negative is not null ||
            Version.TryParse("1.2.3.4.5"u8, out _)) return 4;

        var v = new Version(1, 2, 3, 0x1234FFFF);
        if (v.MajorRevision != 0x1234 || v.MinorRevision != -1 ||
            v.ToString(0) != "" || v.ToString(1) != "1" || v.ToString(3) != "1.2.3")
            return 5;
        Span<char> text = stackalloc char[43];
        Span<byte> bytes = stackalloc byte[43];
        var max = new Version(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue);
        if (!max.TryFormat(text, out int n) || n != 43 || Version.Parse(text) != max ||
            !max.TryFormat(bytes, out n) || n != 43 || Version.Parse(bytes) != max)
            return 6;
        if (max.TryFormat(text.Slice(0, 42), out n) || n != 0 ||
            max.TryFormat(bytes.Slice(0, 42), out n) || n != 0 ||
            !v.TryFormat(bytes, 2, out n) || !bytes.Slice(0, n).SequenceEqual("1.2"u8))
            return 7;
        if (!Errors()) return 8;
        Console.WriteLine("PASS versions");
        return 0;
    }
}
