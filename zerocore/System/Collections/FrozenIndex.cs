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
    private HeldBuffer<T> _heldKeys;
    private HeldBuffer<int> _heldSlots;
    private HeldBuffer<TValue> _heldValues;
    private readonly bool _hasValues;
    private readonly T[] _keys => _heldKeys.Items;
    private readonly int[] _slots => _heldSlots.Items;
    internal readonly TValue[]? Values => _hasValues ? _heldValues.Items : null;
    private int _count;

    internal FrozenBuilder(IEqualityComparer<T> comparer, int capacity, bool values)
    {
        _home = CollectionHome.Here();
        _comparer = comparer;
        _heldKeys = new(0, _home);
        _heldSlots = new(0, _home);
        _heldValues = new(0, _home);
        _hasValues = values;
        _count = 0;
        if (capacity > 0) Resize(capacity);
    }

    private void Resize(int capacity)
    {
        var heldKeys = new HeldBuffer<T>(capacity, _home);
        var heldSlots = new HeldBuffer<int>(CollectionBounds.FrozenSize(capacity), _home);
        var heldValues = new HeldBuffer<TValue>(_hasValues ? capacity : 0, _home);
        var keys = heldKeys.Items;
        var slots = heldSlots.Items;
        var values = _hasValues ? heldValues.Items : null;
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
        _heldKeys.Free();
        _heldSlots.Free();
        _heldValues.Free();
        _heldKeys = heldKeys;
        _heldSlots = heldSlots;
        _heldValues = heldValues;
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
        _heldValues.Release();
        return new FrozenIndex<T>(_comparer, _heldKeys.Release(), _heldSlots.Release());
    }
}
