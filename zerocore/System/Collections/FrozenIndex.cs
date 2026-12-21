// Build once. Slots are one-based indexes into dense arrays. There is
// always an empty slot, so even a table of colliding keys has a stop.
#nullable enable annotations
using System.Collections.Generic;

namespace System.Collections.Frozen;

internal static class FrozenTable
{
    internal const string Unsupported =
        "The collection, in conjunction with its comparer, does not support the specified alternate key type.";

    internal static int Capacity<T>(IEnumerable<T> source) =>
        source is ICollection<T> collection ? collection.Count : 0;
}

internal readonly struct FrozenIndex<T>
{
    internal readonly IEqualityComparer<T> Comparer;
    internal readonly T[] Items;
    private readonly int[] _slots;

    internal FrozenIndex(IEqualityComparer<T> comparer, T[] items, int[] slots)
    {
        Comparer = comparer;
        Items = items;
        _slots = slots;
    }

    // Arena.CopyOut gives an object a new address, and with it a new
    // default hash. Put every copied item in the slot it is looked up in.
    internal void Rehash()
    {
        new Span<int>(_slots).Clear();
        for (int i = 0; i < Items.Length; i++)
        {
            int hash = Items[i] is null ? 0 : Comparer.GetHashCode(Items[i]);
            int pos = (int)((uint)hash % (uint)_slots.Length);
            while (_slots[pos] != 0) pos = CollectionBounds.NextFrozenSlot(pos, _slots.Length);
            _slots[pos] = i + 1;
        }
    }

    internal int Find(T item)
    {
        if (_slots.Length == 0) return -1;
        int hash = item is null ? 0 : Comparer.GetHashCode(item);
        return Find(item, hash);
    }

    // A miss also tells the builder where to insert.
    internal int Find(T item, int hash)
    {
        int pos = (int)((uint)hash % (uint)_slots.Length);
        while (_slots[pos] != 0)
        {
            int index = _slots[pos] - 1;
            if (Comparer.Equals(Items[index], item)) return index;
            pos = CollectionBounds.NextFrozenSlot(pos, _slots.Length);
        }
        return ~pos;
    }

    internal int FindAlternate<TAlternate>(TAlternate item, IAlternateEqualityComparer<TAlternate, T> comparer)
        where TAlternate : allows ref struct
    {
        if (_slots.Length == 0) return -1;
        int pos = (int)((uint)comparer.GetHashCode(item) % (uint)_slots.Length);
        while (_slots[pos] != 0)
        {
            int index = _slots[pos] - 1;
            if (comparer.Equals(item, Items[index])) return index;
            pos = CollectionBounds.NextFrozenSlot(pos, _slots.Length);
        }
        return -1;
    }
}

// A set uses the same builder without a value array. No mutable collection
// or scratch copy remains attached to the published table.
internal struct FrozenBuilder<T, TValue>
{
    private readonly CollectionHome _home;
    private readonly IEqualityComparer<T> _comparer;
    private T[] _keys;
    private int[] _slots;
    internal TValue[]? Values;
    private int _count;

    internal FrozenBuilder(IEqualityComparer<T> comparer, int capacity, bool values)
    {
        _home = CollectionHome.Here();
        _comparer = comparer;
        _keys = Array.Empty<T>();
        _slots = Array.Empty<int>();
        Values = values ? Array.Empty<TValue>() : null;
        _count = 0;
        if (capacity > 0) Resize(capacity);
    }

    private void Resize(int capacity)
    {
        var keys = CollectionMemory.NewArray<T>(capacity, _home);
        var slots = CollectionMemory.NewArray<int>(CollectionBounds.FrozenSize(capacity), _home);
        var values = Values == null ? null : CollectionMemory.NewArray<TValue>(capacity, _home);
        for (int i = 0; i < _count; i++)
        {
            T key = _keys[i];
            keys[i] = key;
            if (values != null) values[i] = Values![i];
            int hash = key is null ? 0 : _comparer.GetHashCode(key);
            int pos = (int)((uint)hash % (uint)slots.Length);
            while (slots[pos] != 0) pos = CollectionBounds.NextFrozenSlot(pos, slots.Length);
            slots[pos] = i + 1;
        }
        if (_keys.Length != 0)
        {
            CollectionMemory.Free(_keys, _home);
            CollectionMemory.Free(_slots, _home);
            if (Values != null) CollectionMemory.Free(Values, _home);
        }
        _keys = keys;
        _slots = slots;
        Values = values;
    }

    internal void Add(T key, TValue value, bool rejectDuplicate = false)
    {
        if (Values != null && key is null) throw new ArgumentNullException(nameof(key));
        int hash = key is null ? 0 : _comparer.GetHashCode(key);
        if (_keys.Length == 0) Resize(4);
        int index = new FrozenIndex<T>(_comparer, _keys, _slots).Find(key, hash);
        if (index >= 0)
        {
            if (rejectDuplicate)
                throw new ArgumentException("An item with the same key has already been added. Key: " + key);
            if (Values != null) Values[index] = value;
            return;
        }
        int pos = ~index;
        if (_count == _keys.Length)
        {
            if (_count >= HashHelpers.MaxPrimeArrayLength) throw new OutOfMemoryException();
            Resize(_count > HashHelpers.MaxPrimeArrayLength / 2 ? HashHelpers.MaxPrimeArrayLength : _count * 2);
            pos = (int)((uint)hash % (uint)_slots.Length);
            while (_slots[pos] != 0) pos = CollectionBounds.NextFrozenSlot(pos, _slots.Length);
        }
        _keys[_count] = key;
        if (Values != null) Values[_count] = value;
        _slots[pos] = ++_count;
    }

    internal FrozenIndex<T> Finish()
    {
        if (_count != _keys.Length) Resize(_count);
        return new FrozenIndex<T>(_comparer, _keys, _slots);
    }
}
