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
        if (items is ImmutableArray<T> existing) return existing;
        if (items is ICollection<T> collection)
        {
            if (collection.Count == 0) return Create<T>();
            var result = new T[collection.Count];
            collection.CopyTo(result, 0);
            return new(result);
        }
        var builder = CreateBuilder<T>();
        builder.AddRange(items);
        return builder.DrainToImmutable();
    }

    public static ImmutableArray<T>.Builder CreateBuilder<T>(int initialCapacity = 8) => new(initialCapacity);
    public static ImmutableArray<T> ToImmutableArray<T>(this IEnumerable<T> items) => CreateRange(items);
    public static ImmutableArray<T> ToImmutableArray<T>(this ReadOnlySpan<T> items) => Create<T>(items);
    public static ImmutableArray<T> ToImmutableArray<T>(this Span<T> items) => Create<T>(items);
    public static ImmutableArray<T> ToImmutableArray<T>(this ImmutableArray<T>.Builder builder) =>
        builder.ToImmutable();

    public static int BinarySearch<T>(this ImmutableArray<T> array, T value, IComparer<T>? comparer = null) =>
        BinarySearch(array, 0, array.Length, value, comparer);

    public static int BinarySearch<T>(this ImmutableArray<T> array, int index, int length,
        T value, IComparer<T>? comparer = null)
    {
        if (!CollectionBounds.Fits(array.Length, index, length)) throw new ArgumentOutOfRangeException();
        comparer ??= Comparer<T>.Default;
        int end = index + length;
        while (index < end)
        {
            int mid = index + ((end - index) >> 1);
            int order = comparer.Compare(array[mid], value);
            if (order == 0) return mid;
            if (order < 0) index = mid + 1;
            else end = mid;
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
    public int LastIndexOf(T item, int startIndex) => LastIndexOf(item, startIndex, startIndex + 1);
    public int LastIndexOf(T item, int startIndex, int count, IEqualityComparer<T>? equalityComparer = null)
    {
        if (startIndex == 0 && count == 0) return -1;
        if ((uint)startIndex >= (uint)Length) throw new ArgumentOutOfRangeException(nameof(startIndex));
        if ((uint)count > (uint)(startIndex + 1)) throw new ArgumentOutOfRangeException(nameof(count));
        equalityComparer ??= EqualityComparer<T>.Default;
        for (int i = startIndex; i > startIndex - count; i--)
            if (equalityComparer.Equals(_items[i], item)) return i;
        return -1;
    }

    public void CopyTo(int sourceIndex, T[] destination, int destinationIndex, int length)
    {
        ArgumentNullException.ThrowIfNull(destination);
        AsSpan(sourceIndex, length).CopyTo(new Span<T>(destination, destinationIndex, length));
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
    public ImmutableArray<T> AddRange(T[] items, int length) => AddRange(new ReadOnlySpan<T>(items, 0, length));
    public ImmutableArray<T> AddRange(ImmutableArray<T> items, int length) => AddRange(items.AsSpan(0, length));
    public ImmutableArray<T> InsertRange(int index, IEnumerable<T> items)
    {
        if ((uint)index > (uint)Length) throw new ArgumentOutOfRangeException(nameof(index));
        return InsertRange(index, ImmutableArray.CreateRange(items));
    }
    public ImmutableArray<T> InsertRange(int index, ImmutableArray<T> items) =>
        IsEmpty && index == 0 ? items : InsertRange(index, items.AsSpan());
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
        RemoveRange(items.AsSpan(), equalityComparer);
    public ImmutableArray<T> RemoveRange(T[] items, IEqualityComparer<T>? equalityComparer = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        return RemoveRange(new ReadOnlySpan<T>(items), equalityComparer);
    }
    public ImmutableArray<T> RemoveRange(ReadOnlySpan<T> items, IEqualityComparer<T>? equalityComparer = null)
    {
        var builder = ToBuilder();
        foreach (var item in items) builder.Remove(item, equalityComparer);
        return FinishRemoval(builder);
    }
    public ImmutableArray<T> RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? equalityComparer = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        var builder = ToBuilder();
        builder.RemoveRange(items, equalityComparer);
        return FinishRemoval(builder);
    }
    public ImmutableArray<T> RemoveAll(Predicate<T> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        var builder = ToBuilder();
        builder.RemoveAll(match);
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
            var result = ToArray();
            ArraySortHelper.Sort(new Span<T>(result, index, count), comparer);
            return new(result);
        }
        return this;
    }
    public ImmutableArray<T> Sort(Comparison<T> comparison)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        for (int i = 1; i < Length; i++)
        {
            if (comparison(_items[i - 1], _items[i]) <= 0) continue;
            var result = ToArray();
            ArraySortHelper.Sort(new Span<T>(result), comparison);
            return new(result);
        }
        return this;
    }

    IImmutableList<T> IImmutableList<T>.Clear() =>
        Clear();
    IImmutableList<T> IImmutableList<T>.Add(T value) =>
        Add(value);
    IImmutableList<T> IImmutableList<T>.AddRange(IEnumerable<T> items) =>
        AddRange(items);
    IImmutableList<T> IImmutableList<T>.Insert(int index, T item) =>
        Insert(index, item);
    IImmutableList<T> IImmutableList<T>.InsertRange(int index, IEnumerable<T> items) =>
        InsertRange(index, items);
    IImmutableList<T> IImmutableList<T>.Remove(T value, IEqualityComparer<T>? equalityComparer) =>
        Remove(value, equalityComparer);
    IImmutableList<T> IImmutableList<T>.RemoveAll(Predicate<T> match) =>
        RemoveAll(match);
    IImmutableList<T> IImmutableList<T>.RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? equalityComparer) =>
        RemoveRange(items, equalityComparer);
    IImmutableList<T> IImmutableList<T>.RemoveRange(int index, int count) =>
        RemoveRange(index, count);
    IImmutableList<T> IImmutableList<T>.RemoveAt(int index) =>
        RemoveAt(index);
    IImmutableList<T> IImmutableList<T>.SetItem(int index, T value) =>
        SetItem(index, value);
    IImmutableList<T> IImmutableList<T>.Replace(T oldValue, T newValue, IEqualityComparer<T>? equalityComparer) =>
        Replace(oldValue, newValue, equalityComparer);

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
        public T this[int index] { get => _list[index]; set => _list[index] = value; }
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
        public void AddRange(IEnumerable<T> items) => _list.AddRange(items);
        public void AddRange(ImmutableArray<T> items) => AddRange(items.AsSpan());
        public void AddRange(Builder items) => _list.AddRange(items._list);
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
        public void AddRange(T[] items, int length) => AddRange(new ReadOnlySpan<T>(items, 0, length));
        public void AddRange(ImmutableArray<T> items, int length) => AddRange(items.AsSpan(0, length));
        public void Insert(int index, T item) => _list.Insert(index, item);
        public void InsertRange(int index, IEnumerable<T> items) =>
            // List knows how to insert itself.
            _list.InsertRange(index, items is Builder builder ? builder._list : Settled(items));
        // A query over this builder would meet the edits made while it is read.
        private static IEnumerable<T> Settled(IEnumerable<T> items) =>
            items is null or ICollection<T> ? items! : new List<T>(items);
        public void InsertRange(int index, ImmutableArray<T> items) => _list.InsertRange(index, items.AsSpan());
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
        public void RemoveAll(Predicate<T> match) => _list.RemoveAll(match);
        public void RemoveRange(int index, int length) => _list.RemoveRange(index, length);
        public void RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? equalityComparer = null)
        {
            ArgumentNullException.ThrowIfNull(items);
            if (ReferenceEquals(items, this)) { Clear(); return; }
            foreach (var item in Settled(items)) Remove(item, equalityComparer);
        }
        public void Replace(T oldValue, T newValue, IEqualityComparer<T>? equalityComparer = null)
        {
            int index = IndexOf(oldValue, 0, Count, equalityComparer);
            if (index >= 0) this[index] = newValue;
        }
        public void Reverse() => _list.Reverse();
        public void Sort() => _list.Sort();
        public void Sort(IComparer<T>? comparer) => _list.Sort(comparer);
        public void Sort(int index, int count, IComparer<T>? comparer) => _list.Sort(index, count, comparer);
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
