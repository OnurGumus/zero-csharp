#nullable enable annotations
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace ImmutableCollectionsSample;

public static class Program
{
    static bool Arrays()
    {
        int[] input = { 3, 1, 3 };
        var original = input.ToImmutableArray();
        input[0] = 9;
        var next = original.Insert(1, 5).Remove(3).SetItem(0, 4);
        if (original[0] != 3 || next.Length != 3 || next[0] != 4 ||
            next.LastIndexOf(3) != 2 || next.Sort().BinarySearch(3) != 1)
            return false;

        ImmutableArray<int> more = [7, 8];
        var all = next.AddRange(more).RemoveRange(1, 2);
        if (all.Length != 3 || all[1] != 7 || all.Slice(1, 2)[1] != 8)
            return false;
        var builder = original.ToBuilder();
        builder[1] = 2;
        var first = builder.ToImmutable();
        builder[1] = 7;
        var second = builder.MoveToImmutable();
        builder.Add(42);
        var last = builder.DrainToImmutable();
        return first[1] == 2 && second[1] == 7 && original[1] == 1 &&
            last[0] == 42 && builder.Capacity == 0 &&
            Catch.Run(() => ImmutableArray.CreateBuilder<int>(2)
                .MoveToImmutable()) is InvalidOperationException;
    }

    static bool Maps()
    {
        var names = new[] { "Soup", "Tea" };
        var menu = names.ToImmutableDictionary(
            name => name, name => name.Length, StringComparer.OrdinalIgnoreCase);
        var updated = menu.SetItem("SOUP", 5).Remove("tea");
        if (!updated.TryGetKey("soup", out var key) || key != "SOUP" ||
            updated.Count != 1 || updated["Soup"] != 5 || menu["Tea"] != 3 ||
            menu != menu.Add("soup", 4) || menu != menu.Remove("Pie"))
            return false;

        ImmutableDictionary<int, int> scores = [
            KeyValuePair.Create(1, 2), KeyValuePair.Create(1, 3)
        ];
        IImmutableDictionary<int, int> old = scores;
        var next = old.Add(2, 4).SetItem(1, 6);
        int total = 0;
        foreach (var pair in next) total += pair.Value;
        return total == 10 && old[1] == 3 &&
            Catch.Run(() => menu.Add("tea", 5)) is ArgumentException &&
            Catch.Run(() => ((IDictionary<int, int>)scores).Clear())
                is NotSupportedException;
    }

    // An edit stops a loop over the builder, even one that changes nothing.
    static bool BuilderEdits()
    {
        var map = ImmutableDictionary.CreateBuilder<int, int>();
        map[1] = 1;
        map[2] = 2;
        bool Stops(Action edit)
        {
            var loop = map.GetEnumerator();
            loop.MoveNext();
            int key = loop.Current.Key;
            edit();
            if (loop.Current.Key != key ||
                Catch.Run(() => loop.MoveNext()) is not InvalidOperationException)
                return false;
            loop.Reset();
            return loop.MoveNext();
        }
        if (!Stops(() => map[1] = 1) || !Stops(() => map.Remove(9)) ||
            !Stops(() => map.AddRange(map)) || map.Count != 2) return false;
        var keys = map.Keys.GetEnumerator();
        map.KeyComparer = map.KeyComparer;
        map.ValueComparer = new Collision();
        if (!keys.MoveNext()) return false;
        map[3] = 3;
        if (Catch.Run(() => keys.MoveNext()) is not InvalidOperationException)
            return false;
        // All or nothing.
        KeyValuePair<int, int>[] bad = [new(5, 5), new(1, 9)];
        if (Catch.Run(() => map.AddRange(bad)) is not ArgumentException ||
            map.Count != 3) return false;

        var set = ImmutableHashSet.CreateBuilder<int>();
        set.Add(1);
        set.Add(2);
        var items = set.GetEnumerator();
        set.UnionWith(set);
        if (set.Count != 2 ||
            Catch.Run(() => items.MoveNext()) is not InvalidOperationException)
            return false;
        items = set.GetEnumerator();
        set.ToImmutable();
        if (!items.MoveNext()) return false;
        set.Clear();
        return Catch.Run(() => items.MoveNext()) is InvalidOperationException;
    }

    sealed class Collision : IEqualityComparer<int>
    {
        public bool Equals(int a, int b) => a == b;
        public int GetHashCode(int x) => 0;
    }

    static bool Sets()
    {
        ImmutableHashSet<int> numbers = [1, 2, 2, 3];
        var changed = numbers.SymmetricExcept(new[] { 2, 4, 4 });
        if (!changed.SetEquals(new[] { 1, 3, 4 }) ||
            numbers.IsProperSupersetOf(new[] { 1, 1, 2 }) ||
            !numbers.IsProperSubsetOf(new[] { 3, 3, 2, 1, 5 })) return false;
        var words = new string?[] { null, "a", null }.ToImmutableHashSet();
        if (words.Count != 2 || !words.Contains(null) ||
            words.TryGetValue("b", out var missing) || missing != "b")
            return false;

        var set = ImmutableHashSet.Create<int>(new Collision());
        for (int i = 0; i < 10; i++) set = set.Add(i);
        var remaining = set.Remove(5).Remove(1).Remove(7);
        int sum = 0;
        foreach (int x in remaining) sum += x;
        return sum == 32 && remaining.Count == 7 && set.Count == 10 &&
            set.Contains(5) && !remaining.Contains(5);
    }

    // A loop over an array's builder sees each edit, and doesn't fail.
    static bool LiveArray()
    {
        var array = ImmutableArray.CreateBuilder<int>();
        array.Add(1);
        array.Add(2);
        int total = 0;
        foreach (int item in array)
        {
            if (item == 1) array.Add(3);
            total = total * 10 + item;
        }
        if (total != 123) return false;
        // A query over the builder is read before the builder changes.
        array.InsertRange(1, Odd(array));
        if (array.Count != 5 || array[1] != 1 || array[2] != 3 || array[3] != 2) return false;
        array.RemoveRange(Odd(array));
        if (array.Count != 1 || array[0] != 2) return false;
#if !ZERO_DOTNET
        // .NET adds its own new items for ever, and mixes them up in InsertRange.
        array.Add(5);
        array.AddRange((IEnumerable<int>)array);
        array.InsertRange(1, (IEnumerable<int>)array);
        if (array.Count != 8 || array[1] != 2 || array[4] != 5 || array[5] != 5 || array[6] != 2) return false;
#endif
        foreach (int item in array) array.Clear();
        return array.Count == 0;
    }

    static IEnumerable<int> Odd(ImmutableArray<int>.Builder items)
    {
        for (int i = 0; i < items.Count; i++)
        {
            int item = items[i];
            if (item % 2 != 0) yield return item;
        }
    }

    static bool Lifetime()
    {
        var map = ImmutableDictionary.CreateBuilder<int, int>();
        var set = ImmutableHashSet.CreateBuilder<int>();
        var array = ImmutableArray.CreateBuilder<int>(0);
        var arena = Arena.Create(1024);
        // SAFETY: only integers cross the scope. The builders were created
        // outside it, so their own storage must survive its disposal.
        unsafe
        {
            using (arena.OpenObjectScope())
            {
                map.Add(1, 2);
                set.Add(1);
                array.Add(3);
            }
            arena.Destroy();
        }
        var before = map.ToImmutable();
        var first = set.ToImmutable();
        map[1] = 4;
        set.Remove(1);
        return before[1] == 2 && map[1] == 4 && first.Contains(1) &&
            set.Count == 0 && array.ToImmutable()[0] == 3;
    }

    static bool CopyKeys()
    {
        var arena = Arena.Create(1024);
        ImmutableDictionary<object, int> copy;
        // SAFETY: copy the whole dictionary before freeing its keys.
        unsafe
        {
            ImmutableDictionary<object, int> source;
            using (arena.AllocateObjectsHere())
                source = ImmutableDictionary<object, int>.Empty
                    .Add(new object(), 1).Add(new object(), 2);
            copy = arena.CopyOut(source)!;
            arena.Destroy();
        }
        int sum = 0;
        foreach (var pair in copy)
        {
            if (!copy.TryGetValue(pair.Key, out int value)) return false;
            sum += value;
        }
        return sum == 3;
    }

    // A bulk build keeps one node per item. A version per item would take
    // more than ten times as much.
    static bool BulkMemory()
    {
        const int count = 500;
        var arena = Arena.Create(4096);
        bool small = true;
        // SAFETY: only a bool leaves each scope.
        unsafe
        {
            for (int kind = 0; kind < 5; kind++)
            {
                nuint before = arena.Used;
                using (arena.AllocateObjectsHere())
                {
                    var map = ImmutableDictionary.CreateBuilder<int, int>();
                    var sorted = ImmutableSortedDictionary.CreateBuilder<int, int>();
                    var list = ImmutableList.CreateBuilder<int>();
                    var source = new int[count];
                    for (int i = 0; i < count; i++)
                    {
                        source[i] = i * 7 % count;
                        if (kind == 0) map[source[i]] = i;
                        if (kind == 1) sorted[source[i]] = i;
                        if (kind == 2) list.Add(i);
                    }
                    int made = kind switch
                    {
                        0 => map.ToImmutable().Count,
                        1 => sorted.ToImmutable().Count,
                        2 => list.ToImmutable().Count,
                        3 => source.ToImmutableHashSet().Count,
                        _ => source.ToImmutableSortedSet().Count
                    };
                    small &= made == count;
                }
                small &= arena.Used - before < count * 96;
            }
            arena.Destroy();
        }
        return small;
    }

    // An array that was never initialized: AsSpan is empty, the rest refuses.
    static bool Uninitialized()
    {
        ImmutableArray<int> none = default;
        var one = ImmutableArray.Create(1);
        var target = new int[2];
        return none.AsSpan().IsEmpty && none.Clear().Length == 0 &&
            one.AddRange(none, 1).Length == 1 &&
            Catch.Run(() => _ = none.Length) is NullReferenceException &&
            Catch.Run(() => _ = none[0]) is NullReferenceException &&
            Catch.Run(() => _ = none.ItemRef(0)) is NullReferenceException &&
            Catch.Run(() => none.Slice(1, 0)) is NullReferenceException &&
            Catch.Run(() => none.GetEnumerator()) is NullReferenceException &&
            Catch.Run(() => none.IndexOf(1)) is NullReferenceException &&
            Catch.Run(() => none.Add(1)) is NullReferenceException &&
            Catch.Run(() => none.ToArray()) is NullReferenceException &&
            Catch.Run(() => none.CopyTo(target)) is NullReferenceException &&
            Catch.Run(() => none.CopyTo(target, 1)) is NullReferenceException &&
            Catch.Run(() => none.CopyTo(target.AsSpan())) is NullReferenceException &&
            Catch.Run(() => none.CopyTo(0, target, 0, 0)) is NullReferenceException &&
            Catch.Run(() => none.LastIndexOf(1, 0, 0)) is NullReferenceException &&
            Catch.Run(() => one.AddRange(none)) is NullReferenceException &&
            Catch.Run(() => one.Clear().InsertRange(0, none)) is NullReferenceException &&
            Catch.Run(() => one.ToBuilder().AddRange(none)) is NullReferenceException &&
            Catch.Run(() => one.RemoveRange(none)) is ArgumentNullException &&
            Catch.Run(() => ImmutableArray.CreateRange<int>(none)) is InvalidOperationException;
    }

    // The views and searches of a map follow its own comparers.
    static bool Views()
    {
        var any = StringComparer.OrdinalIgnoreCase;
        var menu = ImmutableDictionary.Create<string, string>(any, any)
            .Add("Tea", "small");
        IDictionary<string, string> map = menu, edits = menu.ToBuilder();
        // A builder's keys are a copy, compared as strings are.
        var keys = edits.Keys;
        edits.Add("Soup", "big");
        if (!map.Keys.Contains("TEA") || !map.Values.Contains("SMALL") ||
            keys.Count != 1 || keys.Contains("TEA") || !keys.Contains("Tea") ||
            menu.SetItem("Tea", "SMALL") != menu) return false;
        // Looking for a null key is up to the comparer; storing one isn't.
        var plain = ImmutableDictionary.CreateBuilder<string, int>();
        plain["a"] = 1;
        return !plain.ContainsKey(null!) && !plain.Remove(null!) &&
            Catch.Run(() => menu.ToBuilder().ContainsKey(null!))
                is ArgumentNullException &&
            Catch.Run(() => plain.GetValueOrDefault(null!, 1))
                is ArgumentNullException &&
            Catch.Run(() => plain[null!] = 2) is ArgumentNullException;
    }

    static bool ArrayBuilders()
    {
        var grown = ImmutableArray.CreateBuilder<int>(0);
        grown.Insert(0, 3);
        if (grown.MoveToImmutable()[0] != 3) return false;
        // The condition sees the builder as it was, until all are asked.
        ImmutableArray<int> start = [1, 1, 2, 1, 2];
        var builder = start.ToBuilder();
        builder.RemoveAll(x => x == builder[0]);
        if (builder.Count != 2 || builder[0] != 2) return false;
        builder = start.ToBuilder();
        Catch.Run(() => builder.RemoveAll(x => x == 2 ? throw new Exception() : x > 0));
        return builder.Count == 5 &&
            Catch.Run(() => builder[5] = 1) is IndexOutOfRangeException;
    }

    // An edit that finds nothing to do lets a loop over a list go on.
    static bool ListEdits()
    {
        var list = ImmutableList.Create(1, 2, 3).ToBuilder();
        bool Goes(Action edit)
        {
            var loop = list.GetEnumerator();
            loop.MoveNext();
            edit();
            return Catch.Run(() => loop.MoveNext()) == null;
        }
        return Goes(() => list.Remove(9)) && Goes(() => list.RemoveRange([9])) &&
            !Goes(() => list[0] = 1) && !Goes(() => list.Add(4)) &&
            list.Count == 4;
    }

    // A collection that shows whatever the builder holds at the moment.
    private sealed class LiveView(ImmutableArray<int>.Builder source) : ICollection<int>
    {
        public int Count => source.Count;
        public bool IsReadOnly => true;
        public bool Contains(int item) => source.Contains(item);
        public void CopyTo(int[] array, int index) => source.CopyTo(array, index);
        public IEnumerator<int> GetEnumerator() => source.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public void Add(int item) => throw new NotSupportedException();
        public bool Remove(int item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
    }

    // Every item is read before the first is removed.
    private static bool RemovesItsOwnView()
    {
        var builder = ImmutableArray.CreateBuilder<int>();
        builder.AddRange(1, 2, 3, 4);
        builder.RemoveRange(new LiveView(builder));
        return builder.Count == 0;
    }

    private static IEnumerable<int> Broken()
    {
        yield return 7;
        yield return 8;
        throw new InvalidOperationException();
    }

    // A sequence that throws halfway, and arrays never initialized.
    private static bool Failures()
    {
        var array = ImmutableArray.CreateBuilder<int>();
        array.Add(1);
        // What AddRange had read stays. InsertRange reads everything first.
        if (Catch.Run(() => array.AddRange(Broken())) is not InvalidOperationException) return false;
        if (Catch.Run(() => array.InsertRange(0, Broken())) is not InvalidOperationException) return false;
        if (!array.ToImmutable().AsSpan().SequenceEqual(new[] { 1, 7, 8 })) return false;
        IEnumerable<int> none = default(ImmutableArray<int>);
        var list = ImmutableList.Create(1);
        return Catch.Run(() => ImmutableList.CreateRange(none)) is InvalidOperationException &&
            Catch.Run(() => list.AddRange(none)) is InvalidOperationException &&
            Catch.Run(() => array.InsertRange(0, (IEnumerable<int>)null!)) is ArgumentNullException { ParamName: "items" } &&
            Catch.Run(() => ImmutableSortedSet.CreateRange((IEnumerable<int>)null!)) is ArgumentNullException { ParamName: "other" };
    }

    public static int Main()
    {
        if (!BulkMemory()) return 6;
        if (!Lifetime()) return 1;
        if (!Arrays()) return 2;
        if (!Maps()) return 3;
        if (!Sets()) return 4;
        if (!BuilderEdits()) return 7;
        if (!CopyKeys()) return 5;
        if (!LiveArray()) return 8;
        if (!Uninitialized()) return 9;
        if (!Views()) return 10;
        if (!ArrayBuilders()) return 11;
        if (!ListEdits()) return 12;
        if (!RemovesItsOwnView()) return 13;
        if (!Failures()) return 14;
        Console.WriteLine("PASS immutable collections");
        return 0;
    }
}
