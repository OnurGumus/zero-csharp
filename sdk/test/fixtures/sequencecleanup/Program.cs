using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

sealed class Rows : IEnumerable<string>, IEnumerator<string>
{
    int step;
    public int Disposals;
    public string Current => "row";
    object IEnumerator.Current => Current;
    public IEnumerator<string> GetEnumerator() => this;
    IEnumerator IEnumerable.GetEnumerator() => this;
    public bool MoveNext() => step++ == 0 ? true : throw new FormatException();
    public void Reset() => step = 0;
    public bool FailOnDispose;
    public void Dispose()
    {
        Disposals++;
        if (FailOnDispose) throw new InvalidOperationException();
    }
}

static class Program
{
    static bool Once(Action<IEnumerable<string>> consume)
    {
        var rows = new Rows();
        try { consume(rows); }
        catch (FormatException) { return rows.Disposals == 1; }
        return false;
    }

    static int Main()
    {
        if (!Once(s => string.Join(",", s))) return 1;
        if (!Once(s => string.Concat(s))) return 2;
        if (!Once(s => new List<string>(s))) return 3;
        if (!Once(s => new List<string>().AddRange(s))) return 4;
        if (!Once(s => new HashSet<string>(s))) return 5;
        if (!Once(s => s.ToList())) return 6;
        if (!Once(s => s.ToArray())) return 7;
        if (!Once(s => s.Count())) return 8;
        if (!Once(s => s.Select(x => x.Length).ToList())) return 9;
        if (!Once(s => s.Count(x => throw new FormatException()))) return 10;
        if (!Once(s => s.Any(x => throw new FormatException()))) return 20;
        var first = new Rows();
        if (first.First() != "row" || first.Disposals != 1) return 11;
        // The inner Dispose throws. It must not run twice, and the
        // outer loop must still dispose its enumerator.
        var outer = new Rows();
        var inner = new Rows { FailOnDispose = true };
        try { outer.Count(x => inner.Count() != 0); return 12; }
        catch (InvalidOperationException) { }
        if (outer.Disposals != 1 || inner.Disposals != 1) return 13;
        outer = new Rows();
        inner = new Rows { FailOnDispose = true };
        try { outer.Zip(inner, (x, y) => x).Count(); return 14; }
        catch (InvalidOperationException) { }
        if (outer.Disposals != 1 || inner.Disposals != 1) return 15;
        outer = new Rows();
        inner = new Rows { FailOnDispose = true };
        try { outer.SelectMany(_ => inner).Count(); return 16; }
        catch (InvalidOperationException) { }
        if (outer.Disposals != 1 || inner.Disposals != 1) return 17;
        // Early success also runs the iterator's nested finally blocks.
        outer = new Rows();
        var middle = new Rows { FailOnDispose = true };
        inner = new Rows { FailOnDispose = true };
        try { outer.Zip(middle, inner).First(); return 18; }
        catch (InvalidOperationException) { }
        if (outer.Disposals != 1 || middle.Disposals != 1 || inner.Disposals != 1) return 19;
        Console.WriteLine("PASS");
        return 0;
    }
}
