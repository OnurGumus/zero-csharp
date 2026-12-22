#nullable enable annotations
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace System.Collections.Immutable;

public interface IImmutableList<T> : IReadOnlyList<T>
{
    IImmutableList<T> Clear();
    IImmutableList<T> Add(T value);
    IImmutableList<T> AddRange(IEnumerable<T> items);
    IImmutableList<T> Insert(int index, T item);
    IImmutableList<T> InsertRange(int index, IEnumerable<T> items);
    IImmutableList<T> Remove(T value, IEqualityComparer<T>? equalityComparer);
    IImmutableList<T> RemoveAll(Predicate<T> match);
    IImmutableList<T> RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? equalityComparer);
    IImmutableList<T> RemoveRange(int index, int count);
    IImmutableList<T> RemoveAt(int index);
    IImmutableList<T> SetItem(int index, T value);
    IImmutableList<T> Replace(T oldValue, T newValue, IEqualityComparer<T>? equalityComparer);
    int IndexOf(T item, int index, int count, IEqualityComparer<T>? equalityComparer);
    int LastIndexOf(T item, int index, int count, IEqualityComparer<T>? equalityComparer);
}

public static class ImmutableArray
{
    public static ImmutableArray<T> Create<T>() => ImmutableArray<T>.Empty;
    public static ImmutableArray<T> Create<T>(T item) => new(new T[] { item });
    public static ImmutableArray<T> Create<T>(params T[]? items) =>
        items == null ? Create<T>() : Create<T>(new ReadOnlySpan<T>(items));
    public static ImmutableArray<T> Create<T>(params ReadOnlySpan<T> items) =>
        items.Length == 0 ? Create<T>() : new(items.ToArray());
    public static ImmutableArray<T> Create<T>(Span<T> items) => Create<T>((ReadOnlySpan<T>)items);
    public static ImmutableArray<T> Create<T>(T[] items, int start, int length)
    {
        ArgumentNullException.ThrowIfNull(items);
        return Create<T>(new ReadOnlySpan<T>(items, start, length));
    }
    public static ImmutableArray<T> Create<T>(ImmutableArray<T> items, int start, int length) =>
        items.Slice(start, length);

    public static ImmutableArray<T> CreateRange<T>(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items is ImmutableArray<T> existing)
            return existing.IsDefault ? throw new InvalidOperationException() : existing;
        if (items is ICollection<T> collection)
        {
            if (collection.Count == 0) return Create<T>();
            var copy = new HeldBuffer<T>(collection.Count, CollectionHome.Here());
            collection.CopyTo(copy.Items, 0);
            return new(copy.Release());
        }
        var read = HeldBuffer<T>.Read(items, CollectionHome.Here());
        if (read.Count == read.Items.Length) return read.Count == 0 ? Create<T>() : new(read.Release());
        var result = Create(read.Used);
        read.Free();
        return result;
    }

    public static ImmutableArray<T>.Builder CreateBuilder<T>(int initialCapacity = 8) => new(initialCapacity);
    public static ImmutableArray<T> ToImmutableArray<T>(this IEnumerable<T> items) =>
        items is ImmutableArray<T> existing ? existing : CreateRange(items);
    public static ImmutableArray<T> ToImmutableArray<T>(this ReadOnlySpan<T> items) => Create<T>(items);
    public static ImmutableArray<T> ToImmutableArray<T>(this Span<T> items) => Create<T>(items);
    public static ImmutableArray<T> ToImmutableArray<T>(this ImmutableArray<T>.Builder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ToImmutable();
    }

    public static int BinarySearch<T>(this ImmutableArray<T> array, T value, IComparer<T>? comparer = null) =>
        BinarySearch(array, 0, array.Length, value, comparer);

    public static int BinarySearch<T>(this ImmutableArray<T> array, int index, int length,
        T value, IComparer<T>? comparer = null)
    {
        if (!CollectionBounds.Fits(array.Length, index, length)) throw new ArgumentOutOfRangeException();
        comparer ??= Comparer<T>.Default;
        // Array.BinarySearch's probes: they decide which of several equal items it finds.
        int last = index + length - 1;
        while (index <= last)
        {
            int mid = index + ((last - index) >> 1);
            int order = comparer.Compare(array[mid], value);
            if (order == 0) return mid;
            if (order < 0) index = mid + 1;
            else last = mid - 1;
        }
        return ~index;
    }
}

public readonly partial struct ImmutableArray<T> : IImmutableList<T>
{
    public bool Contains(T item, IEqualityComparer<T>? equalityComparer) =>
        IndexOf(item, 0, Length, equalityComparer) >= 0;
    public int IndexOf(T item, int startIndex, IEqualityComparer<T>? equalityComparer = null) =>
        IndexOf(item, startIndex, Length - startIndex, equalityComparer);

    public int IndexOf(T item, int startIndex, int count, IEqualityComparer<T>? equalityComparer = null)
    {
        if ((uint)startIndex > (uint)Length) throw new ArgumentOutOfRangeException(nameof(startIndex));
        if ((uint)count > (uint)(Length - startIndex)) throw new ArgumentOutOfRangeException(nameof(count));
        equalityComparer ??= EqualityComparer<T>.Default;
        for (int i = startIndex; i < startIndex + count; i++)
            if (equalityComparer.Equals(_items[i], item)) return i;
        return -1;
    }

    public int LastIndexOf(T item) => IsEmpty ? -1 : LastIndexOf(item, Length - 1);
    public int LastIndexOf(T item, int startIndex) =>
        IsEmpty && startIndex == 0 ? -1 : LastIndexOf(item, startIndex, startIndex + 1);
    public int LastIndexOf(T item, int startIndex, int count, IEqualityComparer<T>? equalityComparer = null)
    {
        int length = Length;
        if (startIndex == 0 && count == 0) return -1;
        if ((uint)startIndex >= (uint)length) throw new ArgumentOutOfRangeException(nameof(startIndex));
        if ((uint)count > (uint)(startIndex + 1)) throw new ArgumentOutOfRangeException(nameof(count));
        equalityComparer ??= EqualityComparer<T>.Default;
        for (int i = startIndex; i > startIndex - count; i--)
            if (equalityComparer.Equals(_items[i], item)) return i;
        return -1;
    }

    public void CopyTo(int sourceIndex, T[] destination, int destinationIndex, int length)
    {
        var source = Initialized;
        ArgumentNullException.ThrowIfNull(destination);
        source.Slice(sourceIndex, length).CopyTo(new Span<T>(destination, destinationIndex, length));
    }

    public ImmutableArray<T> Slice(int start, int length) =>
        start == 0 && length == Length ? this : ImmutableArray.Create(_items, start, length);
    public ImmutableArray<T> Clear() => Empty;
    public ImmutableArray<T> Add(T item) => Insert(Length, item);
    public ImmutableArray<T> Insert(int index, T item)
    {
        var result = Splice(index, 0, 1);
        result._items[index] = item;
        return result;
    }
    public ImmutableArray<T> SetItem(int index, T item)
    {
        if ((uint)index >= (uint)Length) throw new ArgumentOutOfRangeException(nameof(index));
        var result = ToArray();
        result[index] = item;
        return new(result);
    }
    public ImmutableArray<T> Replace(T oldValue, T newValue, IEqualityComparer<T>? equalityComparer = null)
    {
        int index = IndexOf(oldValue, 0, Length, equalityComparer);
        if (index < 0) throw new ArgumentException("Cannot find the old value", nameof(oldValue));
        return SetItem(index, newValue);
    }

    public ImmutableArray<T> AddRange(IEnumerable<T> items) => InsertRange(Length, items);
    public ImmutableArray<T> AddRange(ImmutableArray<T> items) => InsertRange(Length, items);
    public ImmutableArray<T> AddRange(params T[] items) => InsertRange(Length, items);
    public ImmutableArray<T> AddRange(params ReadOnlySpan<T> items) => InsertRange(Length, items);
    public ImmutableArray<T> AddRange(T[] items, int length)
    {
        ArgumentNullException.ThrowIfNull(items);
        return AddRange(new ReadOnlySpan<T>(items, 0, length));
    }
    public ImmutableArray<T> AddRange(ImmutableArray<T> items, int length) =>
        AddRange(items.IsDefault ? default : items.AsSpan(0, length));
    public ImmutableArray<T> InsertRange(int index, IEnumerable<T> items)
    {
        if ((uint)index > (uint)Length) throw new ArgumentOutOfRangeException(nameof(index));
        return InsertRange(index, ImmutableArray.CreateRange(items));
    }
    public ImmutableArray<T> InsertRange(int index, ImmutableArray<T> items) =>
        IsEmpty && index == 0 && !items.IsDefault ? items : InsertRange(index, items.Initialized);
    public ImmutableArray<T> InsertRange(int index, params T[] items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return InsertRange(index, new ReadOnlySpan<T>(items));
    }
    public ImmutableArray<T> InsertRange(int index, params ReadOnlySpan<T> items)
    {
        var result = Splice(index, 0, items.Length);
        items.CopyTo(new Span<T>(result._items, index, items.Length));
        return result;
    }

    public ImmutableArray<T> Remove(T item, IEqualityComparer<T>? equalityComparer = null)
    {
        int index = IndexOf(item, 0, Length, equalityComparer);
        return index < 0 ? this : RemoveAt(index);
    }
    public ImmutableArray<T> RemoveAt(int index)
    {
        if ((uint)index >= (uint)Length) throw new ArgumentOutOfRangeException(nameof(index));
        return Splice(index, 1, 0);
    }
    public ImmutableArray<T> RemoveRange(int index, int length) => Splice(index, length, 0);

    // Copy the unchanged prefix and suffix directly into their final places.
    private ImmutableArray<T> Splice(int index, int length, int added)
    {
        if ((uint)index > (uint)Length) throw new ArgumentOutOfRangeException(nameof(index));
        if ((uint)length > (uint)(Length - index)) throw new ArgumentOutOfRangeException(nameof(length));
        if (length == 0 && added == 0) return this;
        int size = checked(Length - length + added);
        if (size == 0) return Empty;
        var result = new T[size];
        CopyTo(0, result, 0, index);
        CopyTo(index + length, result, index + added, Length - index - length);
        return new(result);
    }

    public ImmutableArray<T> RemoveRange(ImmutableArray<T> items, IEqualityComparer<T>? equalityComparer = null) =>
        RemoveRange(items._items, equalityComparer);
    public ImmutableArray<T> RemoveRange(T[] items, IEqualityComparer<T>? equalityComparer = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        return RemoveRange(new ReadOnlySpan<T>(items), equalityComparer);
    }
    public ImmutableArray<T> RemoveRange(ReadOnlySpan<T> items, IEqualityComparer<T>? equalityComparer = null)
    {
        var builder = ToBuilder();
        var held = builder.Hold();
        foreach (var item in items) builder.Remove(item, equalityComparer);
        held.Release();
        return FinishRemoval(builder);
    }
    public ImmutableArray<T> RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? equalityComparer = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        var builder = ToBuilder();
        var held = builder.Hold();
        foreach (var item in items) builder.Remove(item, equalityComparer);
        held.Release();
        return FinishRemoval(builder);
    }
    public ImmutableArray<T> RemoveAll(Predicate<T> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        var builder = ToBuilder();
        var held = builder.Hold();
        builder.RemoveAll(match);
        held.Release();
        return FinishRemoval(builder);
    }
    private ImmutableArray<T> FinishRemoval(Builder builder)
    {
        if (builder.Count != Length) return builder.DrainToImmutable();
        builder.Clear();
        builder.Capacity = 0;
        return this;
    }

    public ImmutableArray<T> Sort() => Sort(0, Length, null);
    public ImmutableArray<T> Sort(IComparer<T>? comparer) => Sort(0, Length, comparer);
    public ImmutableArray<T> Sort(int index, int count, IComparer<T>? comparer)
    {
        if ((uint)index > (uint)Length) throw new ArgumentOutOfRangeException(nameof(index));
        if ((uint)count > (uint)(Length - index)) throw new ArgumentOutOfRangeException(nameof(count));
        comparer ??= Comparer<T>.Default;
        for (int i = index + 1; i < index + count; i++)
        {
            if (comparer.Compare(_items[i - 1], _items[i]) <= 0) continue;
            var held = new HeldBuffer<T>(ToArray(), CollectionHome.Here());
            ArraySortHelper.Sort(new Span<T>(held.Items, index, count), comparer);
            return new(held.Release());
        }
        return this;
    }
    public ImmutableArray<T> Sort(Comparison<T> comparison)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        for (int i = 1; i < Length; i++)
        {
            if (comparison(_items[i - 1], _items[i]) <= 0) continue;
            var held = new HeldBuffer<T>(ToArray(), CollectionHome.Here());
            ArraySortHelper.Sort(new Span<T>(held.Items), comparison);
            return new(held.Release());
        }
        return this;
    }

    IImmutableList<T> IImmutableList<T>.Clear() =>
        Clear();
    IImmutableList<T> IImmutableList<T>.Add(T value) =>
        Boxed.Add(value);
    IImmutableList<T> IImmutableList<T>.AddRange(IEnumerable<T> items) =>
        Boxed.AddRange(items);
    IImmutableList<T> IImmutableList<T>.Insert(int index, T item) =>
        Boxed.Insert(index, item);
    IImmutableList<T> IImmutableList<T>.InsertRange(int index, IEnumerable<T> items) =>
        Boxed.InsertRange(index, items);
    IImmutableList<T> IImmutableList<T>.Remove(T value, IEqualityComparer<T>? equalityComparer) =>
        Boxed.Remove(value, equalityComparer);
    IImmutableList<T> IImmutableList<T>.RemoveAll(Predicate<T> match) =>
        Boxed.RemoveAll(match);
    IImmutableList<T> IImmutableList<T>.RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? equalityComparer) =>
        Boxed.RemoveRange(items, equalityComparer);
    IImmutableList<T> IImmutableList<T>.RemoveRange(int index, int count) =>
        Boxed.RemoveRange(index, count);
    IImmutableList<T> IImmutableList<T>.RemoveAt(int index) =>
        Boxed.RemoveAt(index);
    IImmutableList<T> IImmutableList<T>.SetItem(int index, T value) =>
        Boxed.SetItem(index, value);
    IImmutableList<T> IImmutableList<T>.Replace(T oldValue, T newValue, IEqualityComparer<T>? equalityComparer) =>
        Boxed.Replace(oldValue, newValue, equalityComparer);
    int IImmutableList<T>.IndexOf(T item, int index, int count, IEqualityComparer<T>? equalityComparer) =>
        Boxed.IndexOf(item, index, count, equalityComparer);
    int IImmutableList<T>.LastIndexOf(T item, int index, int count, IEqualityComparer<T>? equalityComparer) =>
        Boxed.LastIndexOf(item, index, count, equalityComparer);

    public Builder ToBuilder()
    {
        var builder = new Builder(IsEmpty ? 8 : Length);
        builder.AddRange(this);
        return builder;
    }

    public sealed class Builder : IList<T>, IReadOnlyList<T>
    {
        private readonly List<T> _list;
        internal Builder(int initialCapacity) => _list = new List<T>(initialCapacity);
        public int Capacity { get => _list.Capacity; set => _list.Capacity = value; }
        public int Count
        {
            get => _list.Count;
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
                if (value < Count) _list.RemoveRange(value, Count - value);
                EnsureCapacity(value);
                while (Count < value) _list.Add(default!);
            }
        }
        public T this[int index]
        {
            get => (uint)index < (uint)Count ? _list[index] : throw new IndexOutOfRangeException();
            set
            {
                if ((uint)index >= (uint)Count) throw new IndexOutOfRangeException();
                _list[index] = value;
            }
        }
        bool ICollection<T>.IsReadOnly => false;
        public ImmutableArray<T> ToImmutable() => Count == 0 ? Empty : new(ToArray());
        public ImmutableArray<T> MoveToImmutable()
        {
            if (Count != Capacity)
                throw new InvalidOperationException("MoveToImmutable can only be performed when Count equals Capacity.");
            return new(_list.DetachItems());
        }
        public ImmutableArray<T> DrainToImmutable()
        {
            if (Count == Capacity) return MoveToImmutable();
            var result = ToImmutable();
            Clear();
            Capacity = 0;
            return result;
        }
        public T[] ToArray() => _list.ToArray();
        public void CopyTo(T[] array) => _list.CopyTo(array);
        public void CopyTo(T[] array, int index) => _list.CopyTo(array, index);
        public void CopyTo(int sourceIndex, T[] destination, int destinationIndex, int length) =>
            _list.CopyTo(sourceIndex, destination, destinationIndex, length);
        public void CopyTo(Span<T> destination) => _list.CopyTo(destination);
        public void Clear() => _list.Clear();
        private void EnsureCapacity(int size)
        {
            if (size > Capacity)
                Capacity = Capacity <= int.MaxValue / 2 ? Math.Max(size, Capacity * 2) : size;
        }
        public void Add(T item)
        {
            EnsureCapacity(checked(Count + 1));
            _list.Add(item);
        }
        // For edits that run the caller's code but never grow the builder.
        internal HeldBuffer<T> Hold() => new(_list.Items, CollectionHome.Here());
        // Grow before List does: it grows by other steps, and MoveToImmutable
        // works only if the capacity is what .NET's would be.
        public void AddRange(IEnumerable<T> items)
        {
            ArgumentNullException.ThrowIfNull(items);
            if (items is ICollection<T> known)
            {
                EnsureCapacity(checked(Count + known.Count));
                _list.AddRange(items);
            }
            else
            {
                var read = Settle(items);
                for (int i = 0; i < read.Count; i++) Add(read.Items[i]);
                read.Free();
            }
        }
        public void AddRange(ImmutableArray<T> items) => AddRange(items.Initialized);
        public void AddRange(Builder items)
        {
            ArgumentNullException.ThrowIfNull(items);
            EnsureCapacity(checked(Count + items.Count));
            _list.AddRange(items._list);
        }
        public void AddRange(params T[] items)
        {
            ArgumentNullException.ThrowIfNull(items);
            AddRange(new ReadOnlySpan<T>(items));
        }
        public void AddRange(params ReadOnlySpan<T> items)
        {
            EnsureCapacity(checked(Count + items.Length));
            _list.AddRange(items);
        }
        public void AddRange(T[] items, int length)
        {
            ArgumentNullException.ThrowIfNull(items);
            AddRange(new ReadOnlySpan<T>(items, 0, length));
        }
        public void AddRange(ImmutableArray<T> items, int length) =>
            AddRange(items.IsDefault ? default : items.AsSpan(0, length));
        public void Insert(int index, T item)
        {
            CheckIndex(index);
            EnsureCapacity(checked(Count + 1));
            _list.Insert(index, item);
        }
        private void CheckIndex(int index)
        {
            if ((uint)index > (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
        }
        private void CheckRange(int index, int length)
        {
            CheckIndex(index);
            if ((uint)length > (uint)(Count - index)) throw new ArgumentOutOfRangeException(nameof(length));
        }
        public void InsertRange(int index, IEnumerable<T> items)
        {
            CheckIndex(index);
            if (items is null or ICollection<T>)
            {
                if (items is ICollection<T> known) EnsureCapacity(checked(Count + known.Count));
                // List knows how to insert itself.
                _list.InsertRange(index, items is Builder builder ? builder._list : items!);
                return;
            }
            var read = Settle(items);
            EnsureCapacity(checked(Count + read.Count));
            _list.InsertRange(index, read.Used);
            read.Free();
        }
        // A query over this builder would meet the edits made while it is read.
        private static HeldBuffer<T> Settle(IEnumerable<T> items) =>
            HeldBuffer<T>.Read(items, CollectionHome.Here());
        public void InsertRange(int index, ImmutableArray<T> items)
        {
            CheckIndex(index);
            var added = items.Initialized;
            EnsureCapacity(checked(Count + added.Length));
            _list.InsertRange(index, added);
        }
        public int IndexOf(T item) => _list.IndexOf(item);
        public int IndexOf(T item, int startIndex, IEqualityComparer<T>? equalityComparer = null) =>
            IndexOf(item, startIndex, Count - startIndex, equalityComparer);
        public int IndexOf(T item, int startIndex, int count, IEqualityComparer<T>? equalityComparer = null)
        {
            if (!CollectionBounds.Fits(Count, startIndex, count)) throw new ArgumentOutOfRangeException();
            equalityComparer ??= EqualityComparer<T>.Default;
            for (int i = startIndex; i < startIndex + count; i++)
                if (equalityComparer.Equals(_list[i], item)) return i;
            return -1;
        }
        public bool Contains(T item) => _list.Contains(item);
        public bool Remove(T item) => _list.Remove(item);
        public bool Remove(T item, IEqualityComparer<T>? equalityComparer)
        {
            int index = IndexOf(item, 0, Count, equalityComparer);
            if (index < 0) return false;
            RemoveAt(index);
            return true;
        }
        public void RemoveAt(int index) => _list.RemoveAt(index);
        public void RemoveAll(Predicate<T> match)
        {
            ArgumentNullException.ThrowIfNull(match);
            // Ask about every item before moving any: match may read this
            // builder, or throw.
            var held = new HeldBuffer<bool>(Count, CollectionHome.Here());
            for (int i = 0; i < Count; i++) held.Add(match(_list[i]));
            int kept = 0;
            while (kept < Count && !held.Items[kept]) kept++;
            if (kept < Count)
            {
                for (int i = kept; i < Count; i++)
                    if (!held.Items[i]) _list[kept++] = _list[i];
                _list.RemoveRange(kept, Count - kept);
            }
            held.Free();
        }
        public void RemoveRange(int index, int length)
        {
            CheckRange(index, length);
            _list.RemoveRange(index, length);
        }
        public void RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? equalityComparer = null)
        {
            ArgumentNullException.ThrowIfNull(items);
            if (ReferenceEquals(items, this)) { Clear(); return; }
            if (items is ICollection<T>)
            {
                foreach (var item in items) Remove(item, equalityComparer);
                return;
            }
            var read = Settle(items);
            for (int i = 0; i < read.Count; i++) Remove(read.Items[i], equalityComparer);
            read.Free();
        }
        public void Replace(T oldValue, T newValue, IEqualityComparer<T>? equalityComparer = null)
        {
            int index = IndexOf(oldValue, 0, Count, equalityComparer);
            if (index >= 0) this[index] = newValue;
        }
        public void Reverse() => _list.Reverse();
        public void Sort() => _list.Sort();
        public void Sort(IComparer<T>? comparer) => _list.Sort(comparer);
        public void Sort(int index, int count, IComparer<T>? comparer)
        {
            CheckRange(index, count);
            _list.Sort(index, count, comparer);
        }
        public void Sort(Comparison<T> comparison) => _list.Sort(comparison);
        // Sees every edit of the builder, as in .NET: it isn't List's, which
        // stops after one.
        public IEnumerator<T> GetEnumerator()
        {
            for (int i = 0; i < _list.Count; i++) yield return _list[i];
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
