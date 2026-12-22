#nullable enable annotations
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace ImmutableSortedCollectionsSample;

public static class Program
{
    sealed class Descending : IComparer<int>
    {
        public int Compare(int x, int y) => y.CompareTo(x);
    }

    static bool Sets()
    {
        ImmutableSortedSet<int> tickets = [7, 1, 3, 3];
        if (tickets.Count != 3 || tickets.Min != 1 || tickets.Max != 7 ||
            tickets.ItemRef(1) != 3 || tickets.IndexOf(4) != ~2) return false;

        var later = tickets.Add(4).Remove(3);
        int order = 0;
        foreach (int ticket in later.Reverse()) order = order * 10 + ticket;
        if (order != 741 || tickets[1] != 3 || tickets != tickets.Add(7))
            return false;

        var descending = tickets.WithComparer(new Descending());
        if (descending.Min != 7 || descending[2] != 1 ||
            descending.IndexOf(4) != ~1) return false;
        IImmutableSet<int> set = descending;
        var changed = set.SymmetricExcept(new[] { 3, 5, 5 });
        System.Collections.IList untyped = tickets;
        if (untyped.Contains("1") || untyped.IndexOf("1") != -1 ||
            untyped.Contains(null) || untyped.IndexOf(1) != 0) return false;
        return changed.SetEquals(new[] { 1, 5, 7 }) &&
            tickets.IsProperSubsetOf(new[] { 1, 3, 3, 5, 7 }) &&
            Catch.Run(() => ((IList<int>)tickets).RemoveAt(1))
                is NotSupportedException;
    }

    static bool Dictionaries()
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var prices = ImmutableSortedDictionary.Create<string, int>(comparer)
            .Add("Tea", 2).Add("Coffee", 3);
        var next = prices.SetItem("TEA", 4);
        if (prices.ValueRef("tea") != 2 || next["Tea"] != 4 ||
            !next.TryGetKey("tea", out var key) || key != "TEA" ||
            prices != prices.Add("tea", 2)) return false;

        int order = 0;
        foreach (var entry in next) order = 10 * order + entry.Value;
        if (order != 34) return false;
        foreach (var value in next.Values) order = 10 * order + value;
        if (order != 3434) return false;

        var words = new[] { "abc", "a", "ab" };
        var lengths = words.ToImmutableSortedDictionary(
            word => word.Length, word => word);
        IImmutableDictionary<int, string> saved = lengths;
        var more = saved.Add(4, "abcd").Remove(1);
        var entries = new DictionaryEntry[3];
        ((ICollection)lengths).CopyTo(entries, 0);
        return (int)entries[0].Key == 1 && (int)entries[2].Key == 3 &&
            more[4] == "abcd" && saved[1] == "a" &&
            Catch.Run(() => prices.Add("tea", 8)) is ArgumentException &&
            Catch.Run(() => prices.ValueRef("soda")) is KeyNotFoundException;
    }

    static bool Builders()
    {
        var tickets = ImmutableSortedSet.CreateBuilder<int>();
        var prices = ImmutableSortedDictionary.CreateBuilder<int, int>();
        var arena = Arena.Create(1024);
        // SAFETY: only numbers cross the scope. Both builders must keep
        // their nodes in the storage where the builder was created.
        unsafe
        {
            using (arena.OpenObjectScope())
            {
                foreach (var id in new[] { 4, 2, 3 })
                {
                    tickets.Add(id);
                    prices.Add(id, 10 * id);
                }
            }
            arena.Destroy();
        }
        var saved = tickets.ToImmutable();
        var original = prices.ToImmutable();
        tickets.KeyComparer = new Descending();
        prices[2] = 25;
        if (tickets[0] != 4 || saved[0] != 2 || prices.ValueRef(2) != 25 ||
            original[2] != 20) return false;
        var iterator = tickets.GetEnumerator();
        tickets.Remove(3);
        return saved.Contains(3) &&
            Catch.Run(() => iterator.MoveNext()) is InvalidOperationException;
    }

    // Which of several equal items or keys stays.
    static bool Equals()
    {
        var any = StringComparer.OrdinalIgnoreCase;
        var words = ImmutableSortedSet.Create(any, "tea", "TEA");
        KeyValuePair<string, int>[] pairs = [new("a", 1), new("A", 2)];
        var map = ImmutableSortedDictionary.Create<string, int>(any)
            .SetItems(pairs);
        IDictionary<string, int> view = map;
        return words.Count == 1 && words[0] == "tea" &&
            map.Count == 1 && map["a"] == 2 && view.Keys.Contains("A") &&
            Catch.Run(() => ImmutableSortedDictionary.CreateRange(any, pairs))
                is ArgumentException;
    }

    static bool Loops()
    {
        var builder = ImmutableSortedSet.Create(1, 2).ToBuilder();
        // Of the two interfaces, .NET stops only the older one's loop.
        IEnumerable<int> typed = builder;
        IEnumerable untyped = builder;
        var old = typed.GetEnumerator();
        var live = untyped.GetEnumerator();
        builder.Add(3);
        int count = 0;
        while (old.MoveNext()) count++;
        return count == 2 && builder.Count == 3 &&
            Catch.Run(() => live.MoveNext()) is InvalidOperationException;
    }

    public static int Main()
    {
        if (!Builders()) return 1;
        if (!Sets()) return 2;
        if (!Dictionaries()) return 3;
        if (!Equals()) return 4;
        if (!Loops()) return 5;
        Console.WriteLine("PASS immutable sorted collections");
        return 0;
    }
}
