// ArenaHashSet<T>: a set of unmanaged values, backed by an Arena.
//
//   var seen = ArenaHashSet<int>.Create(arena);
//   if (!seen.Add(id)) Console.WriteLine($"duplicate: {id}");
//
// A Dict without values underneath, so it behaves like one: a handle whose
// copies share contents, default(ArenaHashSet) is "not created", and items are
// compared as .NET's HashSet compares them (EqualityComparer<T>.Default).
// ArenaHashSet<T, TComparer> takes a comparer of your own, as
// Dict<TKey, TValue, TComparer> does; ByteEqualityComparer<T> compares raw bytes.

using System;
using System.Collections.Generic;

public struct ArenaHashSet<T, TComparer>
    where T : unmanaged
    where TComparer : unmanaged, IEqualityComparer<T>
{
    Dict<T, byte, TComparer> _map;

    /// <summary>Returns a new set in <paramref name="arena"/>, or a not-created set if it is out of memory.</summary>
    public static ArenaHashSet<T, TComparer> Create(Arena arena, int capacity = 32, TComparer comparer = default)
        => new ArenaHashSet<T, TComparer> { _map = Dict<T, byte, TComparer>.Create(arena, capacity, comparer) };

    public bool IsCreated => _map.IsCreated;

    public int Count => _map.Count;

    /// <summary>
    /// Adds the item. Returns true if it was added; false if it was already in
    /// the set, or the set isn't created or the arena is full (Count tells which).
    /// </summary>
    public bool Add(T item) => _map.TryAdd(item, 0);

    public bool Contains(T item) => _map.ContainsKey(item);

    /// <summary>Removes the item. Returns false if it wasn't in the set.</summary>
    public bool Remove(T item) => _map.Remove(item);

    public void Clear() => _map.Clear();

    /// <summary>Adds every item of <paramref name="other"/>. Returns false if the arena filled up first.</summary>
    public bool UnionWith(ArenaHashSet<T, TComparer> other)
    {
        foreach (T item in other)
        {
            if (!_map.TryAdd(item, 0) && !_map.ContainsKey(item))
                return false;
        }
        return true;
    }

    /// <summary>Keeps only the items that are also in <paramref name="other"/>.</summary>
    public void IntersectWith(ArenaHashSet<T, TComparer> other)
    {
        unsafe { _map.RemoveWhere(other, &IsMissingFrom); }
    }

    /// <summary>Removes every item that is in <paramref name="other"/>.</summary>
    public void ExceptWith(ArenaHashSet<T, TComparer> other)
    {
        // Removing while looping over the same table would skip items.
        if (_map.SameAs(other._map))
        {
            Clear();
            return;
        }
        foreach (T item in other)
            _map.Remove(item);
    }

    static bool IsMissingFrom(ArenaHashSet<T, TComparer> other, T item) => !other.Contains(item);

    /// <summary>For foreach: every item, in the order .NET's HashSet gives (the order they were added; an add after a Remove takes its place). Don't Add during the loop.</summary>
    public Enumerator GetEnumerator() => new Enumerator(_map.GetEnumerator());

    internal Dict<T, byte, TComparer> Map => _map; // for AsParallel

    public struct Enumerator
    {
        Dict<T, byte, TComparer>.Enumerator _inner;

        internal Enumerator(Dict<T, byte, TComparer>.Enumerator inner) => _inner = inner;

        public bool MoveNext() => _inner.MoveNext();

        public T Current => _inner.Current.Key;
    }

    /// <summary>
    /// Returns an independent copy in <paramref name="target"/>, or a not-created
    /// set if this one isn't created or the target is out of memory.
    /// </summary>
    public ArenaHashSet<T, TComparer> Clone(Arena target) => new ArenaHashSet<T, TComparer> { _map = _map.Clone(target) };
}

// ArenaHashSet<T>: a set whose items are compared by EqualityComparer<T>.Default.
public struct ArenaHashSet<T> where T : unmanaged
{
    ArenaHashSet<T, DefaultEqualityComparer<T>> _set;

    /// <summary>Returns a new set in <paramref name="arena"/>, or a not-created set if it is out of memory.</summary>
    public static ArenaHashSet<T> Create(Arena arena, int capacity = 32)
        => new ArenaHashSet<T> { _set = ArenaHashSet<T, DefaultEqualityComparer<T>>.Create(arena, capacity) };

    public bool IsCreated => _set.IsCreated;

    public int Count => _set.Count;

    /// <summary>
    /// Adds the item. Returns true if it was added; false if it was already in
    /// the set, or the set isn't created or the arena is full (Count tells which).
    /// </summary>
    public bool Add(T item) => _set.Add(item);

    public bool Contains(T item) => _set.Contains(item);

    /// <summary>Removes the item. Returns false if it wasn't in the set.</summary>
    public bool Remove(T item) => _set.Remove(item);

    public void Clear() => _set.Clear();

    /// <summary>Adds every item of <paramref name="other"/>. Returns false if the arena filled up first.</summary>
    public bool UnionWith(ArenaHashSet<T> other) => _set.UnionWith(other._set);

    /// <summary>Keeps only the items that are also in <paramref name="other"/>.</summary>
    public void IntersectWith(ArenaHashSet<T> other) => _set.IntersectWith(other._set);

    /// <summary>Removes every item that is in <paramref name="other"/>.</summary>
    public void ExceptWith(ArenaHashSet<T> other) => _set.ExceptWith(other._set);

    /// <summary>For foreach: every item, in the order .NET's HashSet gives (the order they were added; an add after a Remove takes its place). Don't Add during the loop.</summary>
    public ArenaHashSet<T, DefaultEqualityComparer<T>>.Enumerator GetEnumerator() => _set.GetEnumerator();

    internal ArenaHashSet<T, DefaultEqualityComparer<T>> Set => _set; // for AsParallel

    /// <summary>
    /// Returns an independent copy in <paramref name="target"/>, or a not-created
    /// set if this one isn't created or the target is out of memory.
    /// </summary>
    public ArenaHashSet<T> Clone(Arena target) => new ArenaHashSet<T> { _set = _set.Clone(target) };
}
