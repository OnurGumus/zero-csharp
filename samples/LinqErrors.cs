// Test: what .NET's LINQ (zerocore/System/Linq) throws, caught with
// Catch.Run: each exception's type and message, as .NET 11's, printed so that
// dotnet/test.sh can run this same file against the real System.Linq. Also
// when it throws: a missing argument at once, a bad item only when the query
// is read. Not on WebAssembly: Catch.Run can't jump back there.
// Build: ./build.sh LinqErrors

using System;
using System.Collections.Generic;
using System.Linq;

namespace LinqErrorsSample;

public static class Program
{
    static readonly int[] s_numbers = [1, 2, 3];
    static readonly int[] s_none = [];
    static readonly IEnumerable<int>? s_nullSource = null;
    static readonly Func<int, bool>? s_nullPredicate = null;
    static readonly Func<int, int>? s_nullSelector = null;

    static IEnumerable<int> Numbers(int count)
    {
        for (int i = 1; i <= count; i++)
            yield return i;
    }

    // Yields NaN, then throws: Min stops at the NaN without reading on.
    static IEnumerable<float> NaNThenThrow()
    {
        yield return 5f;
        yield return float.NaN;
        throw new FormatException("read past the NaN");
    }

    static IEnumerable<double?> NullableNaNThenThrow()
    {
        yield return null;
        yield return double.NaN;
        throw new FormatException("read past the NaN");
    }

    static readonly IComparer<int> s_failing = Comparer<int>.Create((a, b) => throw new FormatException("the comparer failed"));

    // The exception's type, by name (zero mode has no reflection).
    static string Kind(Exception e) =>
        e is ArgumentNullException ? "ArgumentNullException"
        : e is ArgumentOutOfRangeException ? "ArgumentOutOfRangeException"
        : e is ArgumentException ? "ArgumentException"
        : e is ObjectDisposedException ? "ObjectDisposedException"
        : e is InvalidOperationException ? "InvalidOperationException"
        : e is OverflowException ? "OverflowException"
        : e is DivideByZeroException ? "DivideByZeroException"
        : e is NotSupportedException ? "NotSupportedException"
        : e is InvalidCastException ? "InvalidCastException"
        : e is FormatException ? "FormatException"
        : "Exception";

    static void Try(string name, Action body)
    {
        Exception? e = Catch.Run(body);
        Console.WriteLine(e == null ? $"{name}: no exception"
            : $"{name}: {Kind(e)}: {e.Message}{(e.InnerException != null ? " <- " + Kind(e.InnerException) : "")}");
    }

    public static int Main()
    {
        Try("Where, null source", () => s_nullSource!.Where(x => x > 0));
        Try("Where, null predicate", () => s_numbers.Where(s_nullPredicate!));
        Try("Select, null selector", () => s_numbers.Select(s_nullSelector!));
        Try("SelectMany, null selector", () => s_numbers.SelectMany((Func<int, IEnumerable<int>>)null!));
        Try("OrderBy, null key selector", () => s_numbers.OrderBy((Func<int, int>)null!));
        Try("ThenBy, null key selector", () => s_numbers.Order().ThenBy((Func<int, int>)null!));
        Try("GroupBy, null element selector", () => s_numbers.GroupBy(x => x, (Func<int, int>)null!));
        Try("Join, null inner", () => s_numbers.Join((int[])null!, x => x, y => y, (x, y) => x));
        Try("Join, null result selector", () => s_numbers.Join(s_numbers, x => x, y => y, (Func<int, int, int>)null!));
        Try("Zip, null second", () => s_numbers.Zip((int[])null!));
        Try("Concat, null first", () => s_nullSource!.Concat(s_numbers));
        Try("Aggregate, null func", () => s_numbers.Aggregate((Func<int, int, int>)null!));
        Try("ToDictionary, null key selector", () => s_numbers.ToDictionary((Func<int, int>)null!));
        Try("Sum, null source", () => s_nullSource!.Sum());
        Try("Count, null source", () => s_nullSource!.Count());
        Try("First, null source", () => s_nullSource!.First());
        Try("Contains, null source", () => s_nullSource!.Contains(1));
        Try("SequenceEqual, null second", () => s_numbers.SequenceEqual(null));
        Try("Cast, null source", () => ((System.Collections.IEnumerable)null!).Cast<int>());
        Try("MinBy, null key selector", () => s_numbers.MinBy((Func<int, int>)null!));
        Try("Reverse, null array", () => ((int[])null!).Reverse());

        Try("First of nothing", () => s_none.First());
        Try("First of an empty iterator", () => Numbers(0).First());
        Try("First with no match", () => s_numbers.First(x => x > 5));
        Try("Last of nothing", () => Numbers(0).Last());
        Try("Last with no match", () => s_numbers.Last(x => x > 5));
        Try("Single of nothing", () => s_none.Single());
        Try("Single of many", () => s_numbers.Single());
        Try("Single of many, an iterator", () => Numbers(2).Single());
        Try("Single with no match", () => s_numbers.Single(x => x > 5));
        Try("Single with two matches", () => s_numbers.Single(x => x > 1));
        Try("SingleOrDefault of many", () => s_numbers.SingleOrDefault());
        Try("SingleOrDefault with two matches", () => s_numbers.SingleOrDefault(x => x > 1));
        Try("ElementAt 5 of an iterator", () => Numbers(3).ElementAt(5));
        Try("ElementAt -1 of an iterator", () => Numbers(3).ElementAt(-1));
        Try("ElementAt 5 of a list", () => new List<int> { 1 }.ElementAt(5));
        Try("ElementAt ^5 of an iterator", () => Numbers(3).ElementAt(^5));
        Try("Min of nothing", () => s_none.Min());
        Try("Max of no doubles", () => Numbers(0).Select(x => (double)x).Max());
        Try("Min of no decimals", () => new decimal[0].Min());
        Try("MaxBy of no ints", () => s_none.MaxBy(x => x));
        Try("Min of no strings", () => new string[0].Min());
        Try("Min of no int?", () => new int?[0].Min());
        Try("Average of nothing", () => s_none.Average());
        Try("Average of no floats", () => new float[0].Average());
        Try("Aggregate of nothing", () => s_none.Aggregate((a, b) => a + b));
        Try("an OrderBy's First of nothing", () => s_none.OrderBy(x => x).First());
        Try("an OrderBy's Last of nothing", () => s_none.OrderBy(x => x).Last());

        Try("Sum past int.MaxValue", () => new[] { int.MaxValue, 1 }.Sum());
        Try("Sum past long.MinValue", () => new[] { long.MinValue, -1 }.Sum());
        Try("Sum of int? past int.MaxValue", () => new int?[] { int.MaxValue, null, 1 }.Sum());
        Try("Average past long.MaxValue", () => new[] { long.MaxValue, 1 }.Average());
        Try("Sum of floats past float.MaxValue", () => Console.WriteLine(new[] { float.MaxValue, float.MaxValue }.Sum()));

        Try("Chunk 0", () => s_numbers.Chunk(0));
        Try("Range, negative count", () => Enumerable.Range(0, -1));
        Try("Range past int.MaxValue", () => Enumerable.Range(int.MaxValue, 2));
        Try("Repeat, negative count", () => Enumerable.Repeat("x", -1));
        Try("ToDictionary, a key twice", () => new[] { "a", "b", "a" }.ToDictionary(s => s));
        Try("ToDictionary, a null key", () => new[] { "a", null! }.ToDictionary(s => s));
        Try("CountBy, a null key", () => new[] { "a", null! }.CountBy(s => s).ToList());
        Try("a group can't change", () => ((IList<int>)s_numbers.GroupBy(x => x).First()).Add(4));
        Try("a group's item past its end", () => Console.WriteLine(((IList<int>)s_numbers.GroupBy(x => 0).First())[3]));
        Try("a group copied to a short array", () => ((IList<int>)s_numbers.GroupBy(x => 0).First()).CopyTo(new int[4], 2));
        Try("a group copied before an array", () => ((IList<int>)s_numbers.GroupBy(x => 0).First()).CopyTo(new int[4], -1));
        Try("a group copied to no array", () => ((IList<int>)s_numbers.GroupBy(x => 0).First()).CopyTo(null!, 0));

        // Arguments are checked when the query is made; the items only when
        // it is read.
        IEnumerable<int>? divided = null;
        Try("making a query that will throw for 0", () => divided = new[] { 1, 0 }.Select(x => x == 0 ? throw new ArgumentException("zero") : 10 / x));
        Try("reading it", () => divided!.ToList());
        Try("reading it again", () => divided!.Count());
        IEnumerable<int>? first = null;
        Try("Min stops at NaN", () => Console.WriteLine(NaNThenThrow().Min()));
        Try("Min of double? stops at NaN", () => Console.WriteLine(NullableNaNThenThrow().Min().GetValueOrDefault()));
        Try("Min with selector stops at NaN", () => Console.WriteLine(NaNThenThrow().Min(x => (double)x)));
        Try("Max goes on past NaN", () => Console.WriteLine(NaNThenThrow().Max()));

        // A comparer's throw comes out wrapped where .NET's sort wraps it
        // (not where it goes through the items once); a key selector's as it
        // is.
        Try("an OrderBy whose comparer throws, read", () => Numbers(3).OrderBy(x => x, s_failing).ToList());
        Try("its First", () => Numbers(3).OrderBy(x => x, s_failing).First());
        Try("its Any", () => Numbers(3).OrderBy(x => x, s_failing).Any());
        Try("its Last", () => Numbers(3).OrderBy(x => x, s_failing).Last());
        Try("its ElementAt", () => Numbers(3).OrderBy(x => x, s_failing).ElementAt(1));
        Try("its Take", () => Numbers(3).OrderBy(x => x, s_failing).Take(2).ToList());
        Try("its Skip", () => Numbers(3).OrderBy(x => x, s_failing).Skip(1).ToArray());
        Try("its Skip and Take", () => Numbers(3).OrderBy(x => x, s_failing).Skip(1).Take(1).ToArray());
        Try("its Contains", () => Numbers(3).OrderBy(x => x, s_failing).Contains(2));
        Try("its Contains with comparer", () => Numbers(3).OrderBy(x => x, s_failing).Contains(2, null));
        var tail = NaNThenThrow().Order().Skip(int.MaxValue);
        Try("max skip FirstOrDefault", () => tail.FirstOrDefault());
        Try("max skip Any", () => tail.Any());
        Try("skip past max", () => tail.Skip(1).FirstOrDefault());
        var max = new[] { 3, 2, 1 }.OrderBy(x => x).ThenBy(x => x == 2 ? throw new FormatException("unused key") : x);
        Try("ordered tail Last", () => Console.WriteLine(max.Skip(1).Last()));
        Try("ordered tail LastOrDefault", () => Console.WriteLine(max.Skip(1).Take(2).LastOrDefault()));
        Try("ordered prefix Last", () => max.Take(2).Last());
        Try("a ThenBy whose comparer throws, read", () => Numbers(3).OrderBy(x => 0).ThenBy(x => x, s_failing).ToList());
        Try("its First with a test", () => Numbers(3).OrderBy(x => 0).ThenBy(x => x, s_failing).First(x => x > 0));
        Try("an OrderBy whose key selector throws, read", () => Numbers(3).OrderBy<int, int>(x => throw new FormatException("no key")).ToList());
        Try("its First", () => Numbers(3).OrderBy<int, int>(x => throw new FormatException("no key")).First());

        Try("making a First that has nothing", () => first = s_none.Where(x => x > 0));
        Try("asking for it", () => first!.First());
        return 0;
    }
}
