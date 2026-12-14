// Test: .NET's LINQ to Objects in zero mode (zerocore/System/Linq): the
// operators of System.Linq.Enumerable over arrays, lists, dictionaries and
// iterators, with `using System.Linq;` as any .NET program has it, and query
// syntax. It prints what each query gives, and how often and in what order
// the lambdas ran (deferred execution, OrderBy's keys, First and Last of an
// OrderBy, Last of a list), so the output is .NET 11's own: dotnet/test.sh
// runs this same file against the real System.Linq. LinqErrors has the
// exceptions.
// Build: ./build.sh Linq

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace LinqSample;

sealed class Person
{
    public string Name;
    public string City;
    public int Age;

    public Person(string name, string city, int age)
    {
        Name = name;
        City = city;
        Age = age;
    }

    public override string ToString() => Name;
}

sealed class Alias : IEquatable<Alias>
{
    public bool Equals(Alias? other) => false;
    public override bool Equals(object? other) => other is Alias || other is string s && s == "alias";
    public override int GetHashCode() => "alias".GetHashCode();
}

interface ISink<in T> { string Accept(T value); }

sealed class Recursive : ISink<ISink<Recursive>>, ISink<object>
{
    public string Accept(ISink<Recursive> value) => "first";
    public string Accept(object value) => "fallback";
}

interface IMap<in T, out TResult>
{
    TResult Map(T value);
}

sealed class TextMap : IMap<object, string>
{
    public string Map(object value) => value.ToString() ?? "";
}

sealed class Both : IMap<object, string>, IMap<string, object>
{
    string IMap<object, string>.Map(object value) => "variant";
    object IMap<string, object>.Map(string value) => "exact";
}

public static class Program
{
    static readonly StringBuilder s_log = new StringBuilder();

    static string Join<T>(IEnumerable<T> items)
    {
        var text = new StringBuilder();
        foreach (T item in items)
        {
            if (text.Length > 0)
                text.Append(' ');
            text.Append(item == null ? "null" : item.ToString()); // no boxing: zero mode can't box a T?
        }
        return text.ToString();
    }

    static void Show<T>(string name, IEnumerable<T> items) => Console.WriteLine($"{name}: {Join(items)}");

    static string Sign(double zero) => double.IsNegative(zero) ? "-0" : "+0";

    static void Show(string name, string? value) => Console.WriteLine($"{name}: {value ?? "null"}");

    // Zero mode can't box a T?: printed without.
    static void Show<T>(string name, T? value) where T : struct => Show(name, value.HasValue ? value.GetValueOrDefault().ToString() : "null");

    static void Show(string name, object? value) => Console.WriteLine($"{name}: {(value == null ? "null" : value.ToString())}");

    // Notes that a lambda ran, with what.
    static T Log<T>(string what, T value)
    {
        if (s_log.Length > 0)
            s_log.Append(' ');
        s_log.Append(what).Append(value);
        return value;
    }

    static void ShowLog(string name)
    {
        Console.WriteLine($"{name} ran: {s_log.ToString()}");
        s_log.Clear();
    }

    static readonly Person[] s_people =
    [
        new Person("Ada", "London", 36),
        new Person("Bob", "Paris", 25),
        new Person("Cem", "London", 25),
        new Person("Dee", "Rome", 41),
        new Person("Eve", "Paris", 36),
        new Person("Fay", "London", 25),
    ];

    public static int Main()
    {
        Filtering();
        Ordering();
        Elements();
        Quantifiers();
        Arithmetic();
        Partitioning();
        Sets();
        Combining();
        Grouping();
        Conversion();
        Deferred();
        QuerySyntax();
        Binding();
        return 0;
    }

    static IEnumerable<int> Numbers(int count)
    {
        for (int i = 1; i <= count; i++)
            yield return i;
    }

    static void Filtering()
    {
        int[] numbers = [5, 3, 8, 1, 9, 2];
        Show("Where", numbers.Where(x => x > 3));
        Show("Where with index", numbers.Where((x, i) => i % 2 == 0));
        Show("Select", numbers.Select(x => x * 10));
        Show("Select with index", numbers.Select((x, i) => $"{i}:{x}"));
        Show("SelectMany", new[] { "ab", "cde" }.SelectMany(s => s));
        Show("SelectMany with index", new[] { "ab", "cd" }.SelectMany((s, i) => s.Select(c => $"{c}{i}")));
        Show("SelectMany with result", s_people.Take(2).SelectMany(p => new[] { 1, 2 }, (p, n) => p.Name + n));
        object?[] mixed = [1, "two", 3, null, "four", 5L];
        Show("OfType<string>", mixed.OfType<string>());
        Show("OfType<int>", mixed.OfType<int>());
        Show("Cast<int>", new object[] { 1, 2, 3 }.Cast<int>());
        List<string> names = ["x", "y"];
        Show("Cast to its own type is the same", ReferenceEquals(names.Cast<string>(), names));
        List<object> objects = ["p", "q"];
        Show("Cast<string> from objects", objects.Cast<string>());
        // Only arrays vary through ICollection<T> and IList<T> (zero mode
        // stopped here, taking them for variant).
        Show("a List<string> is an ICollection<object>", (object)names is ICollection<object>);
        Show("a List<string> is an IList<object>", (object)names is IList<object>);
        Show("a List from an iterator", new List<int>(Numbers(3)).Count);
        IEnumerable<object> sequence = names;
        Show("Count through IEnumerable<object>", sequence.Count());
        Show("Current through IEnumerator<object>", sequence.First());
        IReadOnlyList<object> list = names;
        Show("Index through IReadOnlyList<object>", list[1]);
        IEnumerable<IEnumerable<object>[]> arrays = new List<IEnumerable<string>[]> { new IEnumerable<string>[2] };
        Show("Array of variant interfaces", arrays.First().Length);
        IEnumerable<Func<object>> functions = new List<Func<string>> { () => "result" };
        Show("Variant delegate argument", functions.First()());
        IReadOnlyList<IList<object>> lists = new List<string[]> { new string[] { "a" } };
        Show("Array as list argument", lists.Count);
        Show("Read through IList<object>", lists[0][0]);
        lists[0][0] = "b";
        Show("Write through IList<object>", lists[0][0]);
        Show("Search for unrelated object", lists[0].IndexOf(new object()));
        IEnumerable<ISink<Recursive>> sinks = new List<Recursive> { new Recursive() };
        Show("Recursive conversion", sinks.First().Accept(new Recursive()));
        Func<string> text = () => "stored";
        IList<Func<object>> delegates = new Func<object>[1];
        delegates[0] = text;
        Show("Store variant delegate", delegates[0]());
        ICollection<Func<object>> source = new Func<string>[] { text };
        Func<object>[] destination = new Func<object>[1];
        source.CopyTo(destination, 0);
        Show("Copy variant delegate", destination[0]());
        IList<IEnumerable<object>> sequences = new IEnumerable<object>[1];
        Show("Search before storing", sequences.IndexOf(names));
        sequences[0] = names;
        Show("Contains variant sequence", sequences.Contains(names));
        IList<object> boxed = new object[1];
        boxed[0] = 42;
        Show("Boxed array item", boxed[0]);
        IList<object> aliases = new Alias[] { new Alias() };
        Show("Search by object equality", aliases.IndexOf("alias"));
        Show("Contains by object equality", aliases.Contains(new Alias()));
        Show("Both variance directions", Map(new TextMap()));
        Show("Exact before variant", Map(new Both()));
        Show("Cast<object> of a List<string>", names.Cast<object>().Count());
        Show("AsEnumerable", numbers.AsEnumerable().Where(x => x < 3));
        Show("Index", "abc".Index());
        Show("Where over an iterator", Numbers(10).Where(x => x % 3 == 0));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static object Map(IMap<string, object> map) => map.Map("value");

    static void Ordering()
    {
        Show("OrderBy age", s_people.OrderBy(p => p.Age));
        Show("OrderByDescending age", s_people.OrderByDescending(p => p.Age));
        Show("OrderBy city ThenBy age", s_people.OrderBy(p => p.City).ThenBy(p => p.Age));
        Show("OrderBy city ThenByDescending name", s_people.OrderBy(p => p.City).ThenByDescending(p => p.Name));
        Show("OrderByDescending age ThenBy city ThenByDescending name",
            s_people.OrderByDescending(p => p.Age).ThenBy(p => p.City).ThenByDescending(p => p.Name));
        Show("Order", new[] { 3, 1, 2, 1 }.Order());
        Show("OrderDescending", new[] { 3, 1, 2, 1 }.OrderDescending());
        string[] words = ["pear", "Apple", "banana", "apple", "Cherry"];
        Show("Order strings", words.Order());
        Show("Order strings, ordinal", words.Order(StringComparer.Ordinal));
        Show("OrderBy length, stable", words.OrderBy(w => w.Length));
        Show("OrderByDescending length, stable", words.OrderByDescending(w => w.Length));
        var counts = new Dictionary<string, int> { ["b"] = 2, ["a"] = 3, ["c"] = 2 };
        Show("pairs by value desc then key", counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key));
        double[] doubles = [2.5, double.NaN, -1, 0];
        Show("Order doubles", doubles.Order());
        int?[] nullables = [3, null, 1];
        Show("Order nullables", nullables.Order());

        // Keys: all of the first level's, then all of the next's, once each.
        var sorted = s_people.Take(4).OrderBy(p => Log("city ", p.City)).ThenBy(p => Log("age ", p.Age));
        ShowLog("making it");
        Show("sorted", sorted);
        ShowLog("reading it");
        Show("again", sorted);
        ShowLog("reading it again");
        Show("Count of an OrderBy", sorted.Count());
        ShowLog("Count");
        Show("First of an OrderBy", sorted.First());
        ShowLog("First");
        Show("Last of an OrderBy", sorted.Last());
        ShowLog("Last");
        Show("First with a test", sorted.First(p => Log("test ", p.Name) != "Ada"));
        ShowLog("First with a test");
        Show("Last with a test", sorted.Last(p => Log("test ", p.Name) != "Dee"));
        ShowLog("Last with a test");
        Show("LastOrDefault with a test", sorted.LastOrDefault(p => p.Age > 100));
        ShowLog("LastOrDefault with a test");
        Show("ElementAt of an OrderBy", sorted.ElementAt(2));
        ShowLog("ElementAt");
        Show("Any of an OrderBy over an iterator", Numbers(3).OrderBy(x => Log("key ", x)).Any());
        ShowLog("Any");
        Show("Take of an OrderBy", s_people.OrderBy(p => p.Name).Take(2));
        Show("Skip of an OrderBy", s_people.OrderBy(p => p.Name).Skip(4));

        var part = s_people.OrderBy(p => p.City).ThenByDescending(p => p.Age).Skip(1).Take(4);
        Show("ordered slice", part);
        Show("ordered slice again", part.Skip(1).Take(2));
        Show("ordered slice range", part.Take(1..3));
        Show("ordered slice element", part.ElementAt(2));
        Show("ordered slice past end", part.ElementAtOrDefault(4));
        Show("ordered slice overflow", part.Skip(int.MaxValue).Take(int.MaxValue).Count());
        Show("ordered slice count", sorted.Skip(1).Take(2).Count());
        Show("ordered contains", sorted.Contains(s_people[1]));
        Show("ordered missing", sorted.Contains(s_people[5]));
        Show("key log length after count and contains", s_log.Length);
        s_log.Clear();

        // A full sort would make many more comparisons on these 256 keys.
        int comparisons = 0;
        var byValue = Enumerable.Range(0, 256).OrderBy(x => x, Comparer<int>.Create((x, y) =>
        {
            comparisons++;
            return x.CompareTo(y);
        }));
        Show("one item", byValue.Take(1));
        Show("minimum comparisons", comparisons);
        comparisons = 0;
        Show("middle", byValue.ElementAt(127));
        Show("selected without sorting all", comparisons < 1024);
        comparisons = 0;
        Show("middle slice", byValue.Skip(125).Take(5));
        Show("slice without sorting all", comparisons < 1024);

        // Undo the swaps from repeatedly choosing the smallest remaining
        // key as the middle pivot. This drives the depth-limited fallback.
        int[] skewed = Enumerable.Range(0, 256).ToArray();
        for (int i = skewed.Length - 2; i >= 0; i--)
        {
            int mid = (i + skewed.Length - 1) / 2;
            (skewed[i], skewed[mid]) = (skewed[mid], skewed[i]);
        }
        Show("bad pivots", skewed.Order().Skip(32).Take(128).SequenceEqual(Enumerable.Range(32, 128)));
    }

    static void Elements()
    {
        List<int> list = [4, 7, 2, 9, 7];
        IEnumerable<int> seq = Numbers(5);
        IEnumerable<int> none = Numbers(0);
        Show("First", list.First());
        Show("First > 5", list.First(x => x > 5));
        Show("FirstOrDefault empty", none.FirstOrDefault());
        Show("FirstOrDefault empty, -1", none.FirstOrDefault(-1));
        Show("FirstOrDefault > 100, -1", list.FirstOrDefault(x => x > 100, -1));
        Show("Last", seq.Last());
        Show("Last of a list", list.Last());
        Show("Last == 7 of a list", list.Last(x => Log("", x) == 7));
        ShowLog("Last of a list with a test");
        Show("Last == 7 of an iterator", list.Select(x => x).Last(x => Log("", x) == 7));
        ShowLog("Last of an iterator with a test");
        Show("LastOrDefault empty", none.LastOrDefault());
        Show("LastOrDefault empty, 42", none.LastOrDefault(42));
        Show("Single", new[] { 5 }.Single());
        Show("Single == 9", list.Single(x => x == 9));
        Show("SingleOrDefault empty", none.SingleOrDefault());
        Show("SingleOrDefault == 3, 33", list.SingleOrDefault(x => x == 3, 33));
        Show("Single == 9 tested", list.Single(x => Log("", x) == 9));
        ShowLog("Single with a test");
        Show("ElementAt 2", seq.ElementAt(2));
        Show("ElementAt ^1", seq.ElementAt(^1));
        Show("ElementAt ^2 of a list", list.ElementAt(^2));
        Show("ElementAtOrDefault 10", seq.ElementAtOrDefault(10));
        Show("ElementAtOrDefault -1", list.ElementAtOrDefault(-1));
        Show("ElementAtOrDefault ^9", seq.ElementAtOrDefault(^9));
        string[] strings = ["a", "b"];
        Show("FirstOrDefault of strings, none", strings.FirstOrDefault(s => s == "z") ?? "null");
    }

    static void Quantifiers()
    {
        int[] numbers = [1, 2, 3, 4];
        Show("Any", numbers.Any());
        Show("Any empty", Numbers(0).Any());
        Show("Any > 3", numbers.Any(x => x > 3));
        Show("All > 0", numbers.All(x => x > 0));
        Show("All of empty", Numbers(0).All(x => x > 100));
        Show("Contains 3", Numbers(4).Contains(3));
        Show("Contains A, ignoring case", new[] { "a", "b" }.Contains("A", StringComparer.OrdinalIgnoreCase));
        Show("SequenceEqual", numbers.SequenceEqual(Numbers(4)));
        Show("SequenceEqual shorter", numbers.SequenceEqual(Numbers(3)));
        Show("SequenceEqual ignoring case", new[] { "a", "B" }.SequenceEqual(new List<string> { "A", "b" }, StringComparer.OrdinalIgnoreCase));
        Show("Count", Numbers(7).Count());
        Show("Count even", numbers.Count(x => x % 2 == 0));
        Show("LongCount", Numbers(3).LongCount());
        Show("LongCount odd", numbers.LongCount(x => x % 2 == 1));
        Show("TryGetNonEnumeratedCount of a list", new List<int> { 1, 2 }.TryGetNonEnumeratedCount(out int c1) + " " + c1);
        Show("TryGetNonEnumeratedCount of an iterator", Numbers(2).TryGetNonEnumeratedCount(out int c2) + " " + c2);
        Show("TryGetNonEnumeratedCount of an iterator's OrderBy", Numbers(2).OrderBy(x => x).TryGetNonEnumeratedCount(out int c3) + " " + c3);
    }

    static void Arithmetic()
    {
        int[] ints = [3, -1, 7, 2];
        Show("Sum int", ints.Sum());
        Show("Sum long", new long[] { 5_000_000_000, 1 }.Sum());
        Show("Sum float", new float[] { 0.1f, 0.2f, 0.3f }.Sum());
        Show("Sum double", new double[] { 0.1, 0.2, 0.3 }.Sum());
        Show("Sum decimal", new decimal[] { 0.1m, 0.2m, 0.3m }.Sum());
        Show("Sum int?", new int?[] { 1, null, 2 }.Sum());
        Show("Sum double? of nulls", new double?[] { null }.Sum());
        Show("Sum with selector", s_people.Sum(p => p.Age));
        Show("Sum empty", Numbers(0).Sum());
        Show("Min int", ints.Min());
        Show("Max int", ints.Max());
        Show("Min double with NaN", new double[] { 1, double.NaN, -5 }.Min());
        Show("Max double with NaN", new double[] { 1, double.NaN, -5 }.Max());
        Show("Max double all NaN", new double[] { double.NaN, double.NaN }.Max());
        Show("Min float", new float[] { 2.5f, -0.5f }.Min());
        Show("Min decimal", new decimal[] { 2.5m, -0.5m }.Min());
        Show("Min int?", new int?[] { null, 4, 2, null }.Min());
        Show("Max int? of nulls", new int?[] { null, null }.Max());
        Show("Min long?, empty", new long?[0].Min());
        Show("Min of strings", new[] { "pear", "apple", "fig" }.Min());
        Show("Max of strings", new[] { "pear", "apple", null, "fig" }.Max());
        Show("Min of no strings", new string[0].Min() ?? "null");
        Show("Min with comparer", new[] { "pear", "Apple", "fig" }.Min(StringComparer.Ordinal));
        Show("Max with selector", s_people.Max(p => p.Age));
        Show("Min with selector to string", s_people.Min(p => p.City));
        Show("MinBy age", s_people.MinBy(p => p.Age));
        Show("MaxBy age", s_people.MaxBy(p => p.Age));
        Show("MaxBy name length then first", s_people.MaxBy(p => p.Name.Length));
        Show("MinBy of nothing", Array.Empty<Person>().MinBy(p => p.Age)?.Name ?? "null");
        Show("Average int", ints.Average());
        Show("Average long", new long[] { 1, 2 }.Average());
        Show("Average float", new float[] { 1, 2, 4 }.Average());
        Show("Average double", new double[] { 1.5, 2.5 }.Average());
        Show("Average decimal", new decimal[] { 1, 2, 2 }.Average());
        Show("Average int?", new int?[] { 1, null, 4 }.Average());
        Show("Average int? of nulls", new int?[] { null }.Average());
        Show("Average with selector", s_people.Average(p => p.Age));
        // .NET sums an array or a List<T> from 0, and anything else from its
        // first item: a lone -0 averages to +0 or -0.
        Show("Average of -0, an array", Sign(new double[] { -0.0 }.Average()));
        Show("Average of -0, a List<float>", Sign(new List<float> { -0f }.Average()));
        Show("Average of -0, an iterator", Sign(Numbers(1).Select(x => -0.0).Average()));
        Show("Average of null, -0 float?", Sign(new float?[] { null, -0f }.Average().GetValueOrDefault()));
        Show("Average of null, -0 double?", Sign(new double?[] { null, -0.0 }.Average().GetValueOrDefault()));
        Show("Aggregate", Numbers(5).Aggregate((a, b) => a * b));
        Show("Aggregate with seed", Numbers(4).Aggregate("0", (acc, x) => acc + "-" + x));
        Show("Aggregate with result", Numbers(4).Aggregate(0, (acc, x) => acc + x, acc => acc * 100));
        Show("CountBy city", s_people.CountBy(p => p.City));
        Show("AggregateBy city ages", s_people.AggregateBy(p => p.City, 0, (sum, p) => sum + p.Age));
        Show("AggregateBy with seed selector", s_people.AggregateBy(p => p.Age, age => $"{age}:", (s, p) => s + p.Name));
    }

    static void Partitioning()
    {
        int[] numbers = [1, 2, 3, 4, 5, 6];
        IEnumerable<int> seq = Numbers(6);
        Show("Take 2", seq.Take(2));
        Show("Take 0", seq.Take(0));
        Show("Take 10", numbers.Take(10));
        Show("Skip 4", seq.Skip(4));
        Show("Skip -1", seq.Skip(-1));
        Show("TakeLast 2", seq.TakeLast(2));
        Show("TakeLast 9", seq.TakeLast(9));
        Show("SkipLast 2", seq.SkipLast(2));
        Show("SkipLast 0", seq.SkipLast(0));
        Show("TakeWhile < 4", seq.TakeWhile(x => x < 4));
        Show("TakeWhile index < 2", seq.TakeWhile((x, i) => i < 2));
        Show("SkipWhile < 4", seq.SkipWhile(x => x < 4));
        Show("SkipWhile index < 5", seq.SkipWhile((x, i) => i < 5));
        Show("Take 2..4", seq.Take(2..4));
        Show("Take ^3..", seq.Take(^3..));
        Show("Take ..^2", seq.Take(..^2));
        Show("Take ^4..^1", seq.Take(^4..^1));
        Show("Take 1..^1", seq.Take(1..^1));
        Show("Take ^2..5", seq.Take(^2..5));
        Show("Take ^2..^3", seq.Take(^2..^3));
        Show("Take 3..^5", seq.Take(3..^5));
        Show("Take ^4..4 of an array", numbers.Take(^4..4));
        Show("Chunk 4", seq.Chunk(4).Select(c => "[" + Join(c) + "]"));
        Show("Chunk 3", numbers.Chunk(3).Select(c => c.Length));
        Show("Chunk 10", seq.Chunk(10).Select(c => c.Length));
        Show("Take 2 reads", Numbers(5).Select(x => Log("", x)).Take(2).Count());
        ShowLog("Take 2");
    }

    static void Sets()
    {
        int[] a = [1, 2, 2, 3, 4, 4, 5];
        int[] b = [4, 5, 6, 4];
        Show("Distinct", a.Distinct());
        Show("Distinct ignoring case", new[] { "a", "A", "b", "B", "a" }.Distinct(StringComparer.OrdinalIgnoreCase));
        Show("DistinctBy city", s_people.DistinctBy(p => p.City));
        Show("Union", a.Union(b));
        Show("UnionBy last digit", new[] { 11, 22 }.UnionBy(new[] { 31, 43 }, x => x % 10));
        Show("Intersect", a.Intersect(b));
        Show("IntersectBy age", s_people.IntersectBy(new[] { 25, 41 }, p => p.Age));
        Show("Except", a.Except(b));
        Show("ExceptBy city", s_people.ExceptBy(new[] { "London" }, p => p.City));
        Show("Distinct with nulls", new[] { "x", null, "x", null }.Distinct());
    }

    static void Combining()
    {
        int[] numbers = [1, 2, 3];
        Show("Concat", numbers.Concat(Numbers(2)));
        Show("Zip", numbers.Zip(new[] { "a", "b" }));
        Show("Zip with selector", numbers.Zip(new[] { 10, 20, 30, 40 }, (x, y) => x * y));
        Show("Zip three", numbers.Zip(new[] { 'a', 'b', 'c' }, new[] { true, false }));
        Show("Reverse", Numbers(4).Reverse());
        Show("Append", numbers.Append(4));
        Show("Prepend", numbers.Prepend(0));
        Show("Append Prepend Append", numbers.Append(4).Prepend(0).Append(5));
        Show("DefaultIfEmpty", Numbers(0).DefaultIfEmpty());
        Show("DefaultIfEmpty 7", Numbers(0).DefaultIfEmpty(7));
        Show("DefaultIfEmpty not empty", numbers.DefaultIfEmpty(7));
    }

    static void Grouping()
    {
        foreach (IGrouping<string, Person> g in s_people.GroupBy(p => p.City))
            Console.WriteLine($"GroupBy city: {g.Key} = {Join(g)} ({g.Count()})");
        foreach (IGrouping<int, string> g in s_people.GroupBy(p => p.Age, p => p.Name))
            Console.WriteLine($"GroupBy age, names: {g.Key} = {Join(g)}");
        Show("GroupBy with result", s_people.GroupBy(p => p.City, (city, ps) => $"{city}:{ps.Count()}"));
        Show("GroupBy with element and result", s_people.GroupBy(p => p.Age, p => p.Name[0], (age, cs) => $"{age}:{string.Concat(cs)}"));
        Show("GroupBy ignoring case", new[] { "a", "B", "A", "b", "c" }.GroupBy(s => s, StringComparer.OrdinalIgnoreCase).Select(g => g.Key + "=" + g.Count()));
        Show("GroupBy null keys", new[] { "x", null, "y", null }.GroupBy(s => s).Select(g => (g.Key ?? "null") + "=" + g.Count()));
        Show("GroupBy of nothing", Numbers(0).GroupBy(x => x).Count());

        ILookup<string, string> byCity = s_people.ToLookup(p => p.City, p => p.Name);
        Show("ToLookup count", byCity.Count);
        Show("ToLookup Paris", byCity["Paris"]);
        Show("ToLookup Oslo", byCity["Oslo"].Count());
        Show("ToLookup contains Rome", byCity.Contains("Rome"));
        Show("ToLookup contains Oslo", byCity.Contains("Oslo"));
        Show("ToLookup keys", byCity.Select(g => g.Key));
        ILookup<int, Person> byAge = s_people.ToLookup(p => p.Age);
        Show("ToLookup by age 25", byAge[25]);
        var lookup = (Lookup<string, string>)byCity;
        Show("Lookup ApplyResultSelector", lookup.ApplyResultSelector((k, v) => k + v.Count()));
        IGrouping<string, Person> london = s_people.GroupBy(p => p.City).First();
        var asList = (IList<Person>)london;
        Show("a group is a list", asList.Count + " " + asList[1] + " " + asList.IndexOf(s_people[5]) + " " + asList.IsReadOnly);

        var cities = new[] { ("London", "UK"), ("Paris", "France"), ("Berlin", "Germany"), ("London", "Canada") };
        Show("Join", s_people.Join(cities, p => p.City, c => c.Item1, (p, c) => p.Name + "/" + c.Item2));
        Show("GroupJoin", cities.GroupJoin(s_people, c => c.Item1, p => p.City, (c, ps) => c.Item2 + ":" + ps.Count()));
        Show("LeftJoin", s_people.LeftJoin(cities, p => p.City, c => c.Item1, (p, c) => p.Name + "/" + (c.Item2 ?? "-")));
        Show("RightJoin", s_people.RightJoin(cities, p => p.City, c => c.Item1, (p, c) => (p?.Name ?? "-") + "/" + c.Item2));
        Show("Join ignoring case", new[] { "A", "b" }.Join(new[] { "a", "B", "a" }, x => x, y => y, (x, y) => x + y, StringComparer.OrdinalIgnoreCase));
        Show("Join null keys", new[] { "x", null }.Join(new[] { null, "x" }, x => x, y => y, (x, y) => $"{x ?? "null"}{y ?? "null"}"));
        Show("Join of no outer items, keys", Numbers(0).Join(Numbers(3), x => Log("o", x), y => Log("i", y), (x, y) => x).Count());
        ShowLog("Join of nothing");
    }

    static void Conversion()
    {
        IEnumerable<int> seq = Numbers(4);
        List<int> list = seq.ToList();
        Show("ToList", list.Count + ": " + Join(list));
        int[] array = seq.ToArray();
        Show("ToArray", array.Length + ": " + Join(array));
        Show("ToArray of a list", new List<string> { "a", "b" }.ToArray().Length);
        Dictionary<string, Person> byName = s_people.ToDictionary(p => p.Name);
        Show("ToDictionary", byName["Eve"].City + " " + byName.Count);
        Dictionary<string, int> ages = s_people.ToDictionary(p => p.Name, p => p.Age);
        Show("ToDictionary with element", Join(ages));
        Dictionary<string, int> folded = new[] { "a", "B" }.ToDictionary(s => s, s => s.Length, StringComparer.OrdinalIgnoreCase);
        Show("ToDictionary ignoring case", folded.ContainsKey("A") + " " + folded.ContainsKey("b"));
        Show("ToDictionary of pairs", Join(ages.Where(p => p.Value > 30).ToDictionary()));
        Show("ToDictionary of tuples", Join(new[] { (1, "one"), (2, "two") }.ToDictionary()));
        HashSet<int> set = new[] { 3, 1, 3, 2 }.ToHashSet();
        Show("ToHashSet", set.Count + ": " + Join(set));
        Show("ToHashSet ignoring case", new[] { "a", "A" }.ToHashSet(StringComparer.OrdinalIgnoreCase).Count);
        Show("Range", Enumerable.Range(5, 4));
        Show("Range empty", Enumerable.Range(int.MaxValue, 0).Count());
        Show("Range at the top", Enumerable.Range(int.MaxValue - 1, 2));
        Show("Repeat", Enumerable.Repeat("ab", 3));
        Show("Empty", Enumerable.Empty<int>().Count());
    }

    static void Deferred()
    {
        var list = new List<int> { 1, 2, 3 };
        IEnumerable<int> query = list.Where(x => Log("w", x) % 2 == 1).Select(x => Log("s", x) * 10);
        ShowLog("making a query");
        list.Add(5);
        Show("read after the list changed", query);
        ShowLog("reading it");
        Show("Count", query.Count());
        ShowLog("Count");
        Show("First", query.First());
        ShowLog("First");
        Show("Any", query.Any());
        ShowLog("Any");
        Show("ToList then Count", query.ToList().Count);
        ShowLog("ToList");

        // Two enumerators of one query, read in turns.
        IEnumerable<int> twice = Numbers(3).Select(x => Log("x", x));
        using (IEnumerator<int> e1 = twice.GetEnumerator())
        using (IEnumerator<int> e2 = twice.GetEnumerator())
        {
            e1.MoveNext();
            e2.MoveNext();
            e1.MoveNext();
            Show("two enumerators", e1.Current + " " + e2.Current);
        }
        ShowLog("two enumerators");

        IEnumerable<int> distinct = new[] { 3, 1, 3 }.Distinct().OrderBy(x => Log("k", x));
        Show("Distinct then OrderBy", distinct);
        ShowLog("Distinct then OrderBy");
        IEnumerable<IGrouping<int, int>> groups = Numbers(4).GroupBy(x => Log("g", x % 2));
        ShowLog("making a GroupBy");
        Show("GroupBy keys", groups.Select(g => g.Key));
        ShowLog("reading it");
        Show("SequenceEqual stops at the first difference", Numbers(5).Select(x => Log("a", x)).SequenceEqual(new[] { 1, 2, 9, 4, 5 }));
        ShowLog("SequenceEqual");
        Show("Zip stops at the shorter", Numbers(5).Select(x => Log("a", x)).Zip(Numbers(2)).Count());
        ShowLog("Zip");
    }

    static void QuerySyntax()
    {
        var adults =
            from p in s_people
            where p.Age > 30
            orderby p.City, p.Name descending
            select p.Name + "@" + p.City;
        Show("where orderby select", adults);

        var lets =
            from p in s_people
            let initial = p.Name[0]
            where initial != 'B'
            select $"{initial}{p.Age}";
        Show("let", lets);

        var byCity =
            from p in s_people
            group p.Name by p.City into g
            orderby g.Count() descending, g.Key
            select $"{g.Key}:{string.Join(",", g)}";
        Show("group by into", byCity);

        var countries = new[] { (City: "London", Country: "UK"), (City: "Paris", Country: "France") };
        var joined =
            from p in s_people
            join c in countries on p.City equals c.City
            select p.Name + "/" + c.Country;
        Show("join", joined);

        var grouped =
            from c in countries
            join p in s_people on c.City equals p.City into ps
            select c.Country + ":" + ps.Count();
        Show("join into", grouped);

        var pairs =
            from x in Numbers(3)
            from y in Numbers(x)
            where x != y
            select $"{x}{y}";
        Show("from from", pairs);

        var counted =
            from w in new[] { "a", "bb", "cc", "d" }
            group w by w.Length;
        foreach (var g in counted)
            Console.WriteLine($"group by: {g.Key} = {Join(g)}");
    }

    // What C# binds to for arrays, strings and lists with System.Linq in
    // scope, as on .NET.
    static void Binding()
    {
        int[] array = [3, 1, 2];
        IEnumerable<int> reversed = array.Reverse();
        Show("array.Reverse() is a query, not in place", Join(reversed) + " / " + Join(array));
        Show("array.Contains", array.Contains(2));
        Show("array.Where", array.Where(x => x > 1));
        Show("array.Select", array.Select(x => x + 1));
        Show("array.Count()", array.Count());
        Show("array.First()", array.First());
        Show("array.Sum()", array.Sum());
        Show("string.Where", "a1b2".Where(char.IsDigit));
        Show("string.Reverse", string.Concat("abc".Reverse()));
        Show("string.Count()", "hello".Count(c => c == 'l'));
        Show("string.Distinct", "banana".Distinct());
        var list = new List<int> { 4, 5 };
        Show("list.Select", list.Select(x => x * 2));
        Show("list.Count()", list.Count());
        var dict = new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 };
        Show("dictionary.Where", dict.Where(p => p.Value > 1));
        Show("dictionary.Keys.Order", dict.Keys.OrderDescending());
        Show("dictionary.Values.Sum", dict.Values.Sum());
        var set = new HashSet<int> { 5, 6 };
        Show("set.Max", set.Max());
        var queue = new Queue<int>(new[] { 7, 8 });
        Show("queue.Last", queue.Last());
        var stack = new Stack<int>(new[] { 7, 8 });
        Show("stack.First", stack.First());
    }
}
