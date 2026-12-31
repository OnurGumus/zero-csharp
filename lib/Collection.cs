// Collection<T>, the growable list .NET's ProcessStartInfo.ArgumentList is:
// enough of it for that, and to be used as an IList<T>, on the heap.

using System.Collections;
using System.Collections.Generic;

namespace System.Collections.ObjectModel;

/// <summary>A growable list of items, in the order added.</summary>
public class Collection<T> : IList<T>, IReadOnlyList<T>
{
    T[] _items = new T[4];
    int _count;

    /// <summary>How many items it has.</summary>
    public int Count => _count;

    /// <summary>The item at index.</summary>
    public T this[int index]
    {
        get => (uint)index < (uint)_count ? _items[index] : throw new ArgumentOutOfRangeException(nameof(index));
        set
        {
            if ((uint)index >= (uint)_count)
                throw new ArgumentOutOfRangeException(nameof(index));
            _items[index] = value;
        }
    }

    /// <summary>Adds item at the end.</summary>
    public void Add(T item) => Insert(_count, item);

    /// <summary>Puts item at index, moving the rest up.</summary>
    public void Insert(int index, T item)
    {
        if ((uint)index > (uint)_count)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (_count == _items.Length)
        {
            // Doubling stops at Array.MaxLength (0x7FFFFFC7), as List's does.
            T[] bigger = new T[_items.Length > 0x7FFFFFC7 / 2 ? 0x7FFFFFC7 : _items.Length * 2];
            new ReadOnlySpan<T>(_items, 0, _count).CopyTo(bigger);
            _items = bigger;
        }
        new ReadOnlySpan<T>(_items, index, _count - index).CopyTo(new Span<T>(_items, index + 1, _count - index));
        _items[index] = item;
        _count++;
    }

    /// <summary>Removes the item at index, moving the rest down.</summary>
    public void RemoveAt(int index)
    {
        if ((uint)index >= (uint)_count)
            throw new ArgumentOutOfRangeException(nameof(index));
        _count--;
        new ReadOnlySpan<T>(_items, index + 1, _count - index).CopyTo(new Span<T>(_items, index, _count - index));
        _items[_count] = default!;
    }

    /// <summary>Removes the first item equal to item: false if there's none.</summary>
    public bool Remove(T item)
    {
        int index = IndexOf(item);
        if (index < 0)
            return false;
        RemoveAt(index);
        return true;
    }

    /// <summary>The index of the first item equal to item, or -1.</summary>
    public int IndexOf(T item)
    {
        for (int i = 0; i < _count; i++)
            if (EqualityComparer<T>.Default.Equals(_items[i], item))
                return i;
        return -1;
    }

    /// <summary>Whether an item equals item.</summary>
    public bool Contains(T item) => IndexOf(item) >= 0;

    /// <summary>Removes every item.</summary>
    public void Clear()
    {
        new Span<T>(_items, 0, _count).Clear();
        _count = 0;
    }

    /// <summary>Copies the items into array, the first to index.</summary>
    public void CopyTo(T[] array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        if (array.Length - index < _count)
            throw new ArgumentException("Destination array was not long enough. Check the destination index, length, and the array's lower bounds.", "destinationArray");
#if ZERO_DOTNET
        Array.Copy(_items, 0, array, index, _count);
#else
        ArrayTypeCheck.CopyInto(new ReadOnlySpan<T>(_items, 0, _count), array, index);
#endif
    }

    bool ICollection<T>.IsReadOnly => false;

    /// <summary>The items, in order.</summary>
    public IEnumerator<T> GetEnumerator()
    {
        for (int i = 0; i < _count; i++)
            yield return _items[i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
