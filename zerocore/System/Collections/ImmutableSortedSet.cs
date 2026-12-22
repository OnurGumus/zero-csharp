#nullable enable annotations
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace System.Collections.Immutable;

public static class ImmutableSortedSet
{
    public static ImmutableSortedSet<T> Create<T>() => ImmutableSortedSet<T>.Empty;
    public static ImmutableSortedSet<T> Create<T>(IComparer<T>? comparer) =>
        Create<T>().WithComparer(comparer);
    public static ImmutableSortedSet<T> Create<T>(T item) => Create<T>().Add(item);
    public static ImmutableSortedSet<T> Create<T>(IComparer<T>? comparer, T item) =>
        Create(comparer).Add(item);
    public static ImmutableSortedSet<T> Create<T>(params T[] items) => CreateRange(items);
    public static ImmutableSortedSet<T> Create<T>(IComparer<T>? comparer, params T[] items) =>
        CreateRange(comparer, items);
    public static ImmutableSortedSet<T> Create<T>(params ReadOnlySpan<T> items) => Create(null, items);
    public static ImmutableSortedSet<T> Create<T>(IComparer<T>? comparer, params ReadOnlySpan<T> items)
    {
        var set = Create(comparer);
        var buffer = new HeldBuffer<T>(items.Length, CollectionHome.Here()) { Count = items.Length };
        items.CopyTo(buffer.Items);
        return set.Fill(buffer);
    }

    public static ImmutableSortedSet<T> CreateRange<T>(IEnumerable<T> items) => items.ToImmutableSortedSet();
    public static ImmutableSortedSet<T> CreateRange<T>(IComparer<T>? comparer, IEnumerable<T> items) =>
        items.ToImmutableSortedSet(comparer);

    public static ImmutableSortedSet<T>.Builder CreateBuilder<T>(IComparer<T>? comparer = null) =>
        Create(comparer).ToBuilder();

    public static ImmutableSortedSet<T> ToImmutableSortedSet<T>(this IEnumerable<T> source,
        IComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source is ImmutableSortedSet<T> set) return set.WithComparer(comparer);
        return Create(comparer).Union(source);
    }

    public static ImmutableSortedSet<T> ToImmutableSortedSet<T>(this ImmutableSortedSet<T>.Builder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ToImmutable();
    }
}

[CollectionBuilder(typeof(ImmutableSortedSet), nameof(ImmutableSortedSet.Create))]
public sealed class ImmutableSortedSet<T> :
    IImmutableSet<T>, ISet<T>, IReadOnlySet<T>, IRankedSet<T>, IReadOnlyList<T>, IList<T>, IList
{
    private ImmutableTree<T, byte>? _root;
    public IComparer<T> KeyComparer { get; }
    public static readonly ImmutableSortedSet<T> Empty = new(null, Comparer<T>.Default);
    private ImmutableSortedSet(ImmutableTree<T, byte>? root, IComparer<T> comparer)
    {
        _root = root;
        KeyComparer = comparer;
    }

    public int Count => _root?.Count ?? 0;
    public bool IsEmpty => _root == null;
    public ImmutableSortedSet<T> Clear() => IsEmpty ? this : Empty.WithComparer(KeyComparer);
    public ImmutableSortedSet<T> WithComparer(IComparer<T>? comparer)
    {
        comparer ??= Comparer<T>.Default;
        if (KeyComparer == comparer) return this;
        var result = new ImmutableSortedSet<T>(null, comparer);
        return IsEmpty ? result : result.Union(this);
    }

    public T? Min => IsEmpty ? default : this[0];
    public T? Max => IsEmpty ? default : this[Count - 1];
    public T this[int index] => ItemRef(index);

    public ref readonly T ItemRef(int index)
    {
        if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
        return ref _root!.At(index).Key;
    }

    // A miss encodes the insertion position, which Put accepts directly.
    public int IndexOf(T item) => _root == null ? ~0 : _root.Search(0, Count, item, KeyComparer);
    public bool Contains(T item) => IndexOf(item) >= 0;
    public bool TryGetValue(T equalValue, out T actualValue)
    {
        int rank = IndexOf(equalValue);
        actualValue = rank < 0 ? equalValue : _root!.At(rank).Key;
        return rank >= 0;
    }

    // An edit from a builder or a bulk operation can change this object,
    // until Freeze publishes it.
    private bool _edit;
    private ImmutableSortedSet<T> With(ImmutableTree<T, byte> root, bool edit)
    {
        if (!edit || !_edit) return new(root, KeyComparer) { _edit = edit };
        _root = root;
        return this;
    }
    internal ImmutableSortedSet<T> Freeze()
    {
        if (_edit) _edit = false;
        _root?.Freeze();
        return this;
    }

    public ImmutableSortedSet<T> Add(T item) => Add(item, false);
    internal ImmutableSortedSet<T> Add(T item, bool edit)
    {
        int rank = IndexOf(item);
        return rank >= 0 ? this :
            With(ImmutableTree<T, byte>.Put(_root, rank, item, 0, 0, edit), edit);
    }
    public ImmutableSortedSet<T> Remove(T item)
    {
        int rank = IndexOf(item);
        return rank < 0 ? this : Count == 1 ? Clear() : new(_root!.Remove(rank), KeyComparer);
    }
    public ImmutableSortedSet<T> Union(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other is Builder builder) other = builder.ToImmutable();
        if (other is ImmutableSortedSet<T> set && set.KeyComparer == KeyComparer)
        {
            if (set.IsEmpty) return this;
            if (IsEmpty) return set;
            if (set.Count > Count) return set.Union(this);
        }
        // Many items for the size of this set: sort them all, as .NET does.
        // That decides which of several equal items stays.
        if (IsEmpty || (other is ICollection<T> known && 3 * ((long)Count + known.Count) > 20L * Count))
        {
            var buffer = new HeldBuffer<T>(0, CollectionHome.Here());
            if (!IsEmpty) buffer.AddRange(this);
            buffer.AddRange(other);
            return Fill(buffer);
        }
        var result = this;
        foreach (var item in other) result = result.Add(item, edit: true);
        return result.Freeze();
    }

    // The items of buffer, which it frees: the first one of each equal run.
    internal ImmutableSortedSet<T> Fill(HeldBuffer<T> buffer)
    {
        if (buffer.Count == 0) return this;
        var items = new Span<T>(buffer.Items, 0, buffer.Count);
        ArraySortHelper.Sort(items, KeyComparer);
        int kept = 1;
        for (int i = 1; i < items.Length; i++)
            if (KeyComparer.Compare(items[i], items[i - 1]) != 0) items[kept++] = items[i];
        var root = ImmutableTree<T, byte>.FromSpan(items.Slice(0, kept));
        buffer.Free();
        return new(root, KeyComparer);
    }
    public ImmutableSortedSet<T> Except(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var result = this;
        foreach (var item in other) result = result.Remove(item);
        return result;
    }
    public ImmutableSortedSet<T> Intersect(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var result = Clear();
        foreach (var item in other) if (Contains(item)) result = result.Add(item, edit: true);
        return result.Freeze();
    }
    public ImmutableSortedSet<T> SymmetricExcept(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var result = this;
        foreach (var item in other.ToImmutableSortedSet(KeyComparer))
            result = Contains(item) ? result.Remove(item) : result.Add(item);
        return result;
    }

    public bool IsSubsetOf(IEnumerable<T> other) => ImmutableSetRelations.Compare(this, other, false, false);
    public bool IsProperSubsetOf(IEnumerable<T> other) => ImmutableSetRelations.Compare(this, other, false, true);
    public bool IsProperSupersetOf(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        // ImmutableSortedSet in .NET 11 counts every matching input here,
        // including repeats. SetEquals and IsProperSubsetOf count distinct hits.
        int count = 0;
        foreach (T item in other)
        {
            if (count == Count || !Contains(item)) return false;
            count++;
        }
        return count < Count;
    }
    public bool SetEquals(IEnumerable<T> other) => ImmutableSetRelations.Compare(this, other, true, false);
    public bool IsSupersetOf(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        foreach (T item in other) if (!Contains(item)) return false;
        return true;
    }
    public bool Overlaps(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Count != 0)
            foreach (T item in other) if (Contains(item)) return true;
        return false;
    }

    IImmutableSet<T> IImmutableSet<T>.Clear() =>
        Clear();
    IImmutableSet<T> IImmutableSet<T>.Add(T value) =>
        Add(value);
    IImmutableSet<T> IImmutableSet<T>.Remove(T value) =>
        Remove(value);
    IImmutableSet<T> IImmutableSet<T>.Union(IEnumerable<T> other) =>
        Union(other);
    IImmutableSet<T> IImmutableSet<T>.Except(IEnumerable<T> other) =>
        Except(other);
    IImmutableSet<T> IImmutableSet<T>.SymmetricExcept(IEnumerable<T> other) =>
        SymmetricExcept(other);
    IImmutableSet<T> IImmutableSet<T>.Intersect(IEnumerable<T> other) =>
        Intersect(other);
    bool ICollection<T>.IsReadOnly => true;
    T IList<T>.this[int index] { get => this[index]; set => throw new NotSupportedException(); }
    void IList<T>.Insert(int index, T item) => throw new NotSupportedException();
    void IList<T>.RemoveAt(int index) => throw new NotSupportedException();
    bool IList.IsFixedSize => true;
    bool IList.IsReadOnly => true;
    object? IList.this[int index] { get => this[index]; set => throw new NotSupportedException(); }
    private static bool Compatible(object? value) => value is T || (value == null && default(T) is null);
    bool IList.Contains(object? value) => Compatible(value) && Contains((T)value!);
    int IList.IndexOf(object? value) => Compatible(value) ? IndexOf((T)value!) : -1;
    int IList.Add(object? value) => throw new NotSupportedException();
    void IList.Insert(int index, object? value) => throw new NotSupportedException();
    void IList.RemoveAt(int index) => throw new NotSupportedException();
    void IList.Remove(object? value) => throw new NotSupportedException();
    void IList.Clear() => throw new NotSupportedException();
    bool ICollection.IsSynchronized => true;
    object ICollection.SyncRoot => this;
    void ICollection.CopyTo(Array array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        if (array is T[] typed) { ((ICollection<T>)this).CopyTo(typed, index); return; }
        if ((uint)index > (uint)array.Length) throw new ArgumentOutOfRangeException(nameof(index));
        if (array.Length - index < Count) throw new ArgumentException();
        if (array is not object[] objects) throw new InvalidCastException();
        foreach (var item in this) objects[index++] = item!;
    }
    bool ISet<T>.Add(T item) => throw new NotSupportedException();
    void ICollection<T>.Add(T item) => throw new NotSupportedException();
    void ICollection<T>.Clear() => throw new NotSupportedException();
    bool ICollection<T>.Remove(T item) => throw new NotSupportedException();
    void ISet<T>.ExceptWith(IEnumerable<T> other) => throw new NotSupportedException();
    void ISet<T>.IntersectWith(IEnumerable<T> other) => throw new NotSupportedException();
    void ISet<T>.SymmetricExceptWith(IEnumerable<T> other) => throw new NotSupportedException();
    void ISet<T>.UnionWith(IEnumerable<T> other) => throw new NotSupportedException();

    void ICollection<T>.CopyTo(T[] array, int arrayIndex)
    {
        ArgumentNullException.ThrowIfNull(array);
        if ((uint)arrayIndex > (uint)array.Length || Count > array.Length - arrayIndex)
            throw new ArgumentOutOfRangeException(nameof(arrayIndex));
        _root?.CopyKeys(array, arrayIndex);
    }

    public IEnumerable<T> Reverse() => new ReverseView(this);
    private sealed class ReverseView : IEnumerable<T>
    {
        private readonly ImmutableSortedSet<T> _source;
        internal ReverseView(ImmutableSortedSet<T> source) => _source = source;
        public IEnumerator<T> GetEnumerator() => new Enumerator(_source, null, true);
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public Enumerator GetEnumerator() => new(this);
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator : IEnumerator<T>
    {
        private readonly ImmutableSortedSet<T> _source;
        private readonly Builder? _builder;
        private readonly int _version;
        private readonly bool _reverse;
        private ImmutableTree<T, byte>.Cursor _cursor;

        internal Enumerator(ImmutableSortedSet<T> source, Builder? builder = null, bool reverse = false)
        {
            _source = source;
            _builder = builder;
            _version = builder?._version ?? 0;
            _reverse = reverse;
            _cursor = new(source._root, reverse);
        }
        public T Current => _cursor.Current.Key;
        object? IEnumerator.Current => Current;
        public bool MoveNext()
        {
            if (_builder != null && _builder._version != _version)
                throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
            return _cursor.MoveNext();
        }
        // Back to the items the loop started with, as in .NET.
        public void Reset() => this = new(_source, _builder, _reverse);
        public void Dispose() { }
    }

    public Builder ToBuilder() => new(this);

    public sealed class Builder : ISet<T>, IReadOnlyCollection<T>, ICollection, IHasCollectionHome
    {
        private CollectionHome _home = CollectionHome.Here();
        void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
        private ImmutableSortedSet<T> _value;
        internal Builder(ImmutableSortedSet<T> value) => _value = value;
        public ImmutableSortedSet<T> ToImmutable() => _value.Freeze();
        public int Count => _value.Count;
        public T? Min => _value.Min;
        public T? Max => _value.Max;
        public T this[int index] => _value[index];
        public ref readonly T ItemRef(int index) => ref _value.ItemRef(index);
        public int IndexOf(T item) => _value.IndexOf(item);
        public IEnumerable<T> Reverse() => ToImmutable().Reverse();
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;
        void ICollection.CopyTo(Array array, int index) => ((ICollection)ToImmutable()).CopyTo(array, index);

        internal int _version;
        private void Update(ImmutableSortedSet<T> next)
        {
            _value = next;
            _version++;
        }
        public Enumerator GetEnumerator() => new(ToImmutable(), this);
        // Only a loop over the builder itself stops after an edit, as in .NET.
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => ToImmutable().GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        bool ICollection<T>.IsReadOnly => false;
        void ICollection<T>.CopyTo(T[] array, int arrayIndex) =>
            ((ICollection<T>)ToImmutable()).CopyTo(array, arrayIndex);

        public void Clear() { using (_home.Enter()) Update(ToImmutable().Clear()); }

        public IComparer<T> KeyComparer
        {
            get => _value.KeyComparer;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (value == KeyComparer) return;
                using (_home.Enter()) Update(ToImmutable().WithComparer(value));
            }
        }
        public bool Contains(T item) => _value.Contains(item);
        public bool TryGetValue(T equalValue, out T actualValue) => _value.TryGetValue(equalValue, out actualValue);
        void ICollection<T>.Add(T item) => Add(item);
        public bool Add(T item)
        {
            int before = Count;
            using (_home.Enter()) Update(_value.Add(item, edit: true));
            return Count != before;
        }
        public bool Remove(T item)
        {
            int before = Count;
            using (_home.Enter()) Update(ToImmutable().Remove(item));
            return Count != before;
        }
        public bool IsSubsetOf(IEnumerable<T> other) => ToImmutable().IsSubsetOf(other);
        public bool IsProperSubsetOf(IEnumerable<T> other) => ToImmutable().IsProperSubsetOf(other);
        public bool IsSupersetOf(IEnumerable<T> other) => ToImmutable().IsSupersetOf(other);
        public bool IsProperSupersetOf(IEnumerable<T> other) => ToImmutable().IsProperSupersetOf(other);
        public bool Overlaps(IEnumerable<T> other) => ToImmutable().Overlaps(other);
        public bool SetEquals(IEnumerable<T> other) => ToImmutable().SetEquals(other);
        public void UnionWith(IEnumerable<T> other)
        {
            ArgumentNullException.ThrowIfNull(other);
            foreach (T item in other) Add(item);
        }
        public void ExceptWith(IEnumerable<T> other)
        {
            ArgumentNullException.ThrowIfNull(other);
            if (other is Builder builder) other = builder.ToImmutable();
            foreach (T item in other) Remove(item);
        }
        public void SymmetricExceptWith(IEnumerable<T> other)
        {
            using (_home.Enter()) Update(ToImmutable().SymmetricExcept(other));
        }
        public void IntersectWith(IEnumerable<T> other)
        {
            using (_home.Enter()) Update(ToImmutable().Intersect(other));
        }
    }
}
