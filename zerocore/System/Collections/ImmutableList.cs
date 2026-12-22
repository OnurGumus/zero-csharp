#nullable enable annotations
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace System.Collections.Immutable;

public static class ImmutableList
{
    public static ImmutableList<T> Create<T>() => ImmutableList<T>.Empty;
    public static ImmutableList<T> Create<T>(T item) => Create<T>().Add(item);
    public static ImmutableList<T> Create<T>(params T[] items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return Create<T>(new ReadOnlySpan<T>(items));
    }
    public static ImmutableList<T> Create<T>(params ReadOnlySpan<T> items) =>
        ImmutableList<T>.From(ImmutableTree<T, byte>.FromSpan(items));

    public static ImmutableList<T> CreateRange<T>(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items is ImmutableList<T> list) return list;
        if (items is ImmutableList<T>.Builder builder) return builder.ToImmutable();
        if (items is T[] array) return Create<T>(array);
        if (items is ImmutableArray<T> immutable)
            return immutable.IsDefault ? throw new InvalidOperationException() : Create<T>(immutable.AsSpan());

        return Finish(HeldBuffer<T>.Read(items, CollectionHome.Here()));
    }

    // Frees the buffer.
    internal static ImmutableList<T> Finish<T>(HeldBuffer<T> buffer)
    {
        var result = Create<T>(buffer.Used);
        buffer.Free();
        return result;
    }

    public static ImmutableList<T>.Builder CreateBuilder<T>() => Create<T>().ToBuilder();
    public static ImmutableList<T> ToImmutableList<T>(this IEnumerable<T> source) => CreateRange(source);
    public static ImmutableList<T> ToImmutableList<T>(this ImmutableList<T>.Builder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ToImmutable();
    }

    private static IImmutableList<T> Checked<T>(IImmutableList<T> list) =>
        list ?? throw new ArgumentNullException(nameof(list));
    public static IImmutableList<T> Replace<T>(this IImmutableList<T> list, T oldValue, T newValue) =>
        Checked(list).Replace(oldValue, newValue, null);
    public static IImmutableList<T> Remove<T>(this IImmutableList<T> list, T value) =>
        Checked(list).Remove(value, null);
    public static IImmutableList<T> RemoveRange<T>(this IImmutableList<T> list, IEnumerable<T> items) =>
        Checked(list).RemoveRange(items, null);
    public static int IndexOf<T>(this IImmutableList<T> list, T item, IEqualityComparer<T>? equalityComparer = null) =>
        Checked(list).IndexOf(item, 0, list.Count, equalityComparer);
    public static int IndexOf<T>(this IImmutableList<T> list, T item, int index) =>
        Checked(list).IndexOf(item, index, list.Count - index, null);
    public static int IndexOf<T>(this IImmutableList<T> list, T item, int index, int count) =>
        Checked(list).IndexOf(item, index, count, null);
    public static int LastIndexOf<T>(this IImmutableList<T> list, T item, IEqualityComparer<T>? equalityComparer = null) =>
        Checked(list).Count == 0 ? -1 : list.LastIndexOf(item, list.Count - 1, list.Count, equalityComparer);
    public static int LastIndexOf<T>(this IImmutableList<T> list, T item, int index) =>
        Checked(list).Count == 0 && index == 0 ? -1 : list.LastIndexOf(item, index, index + 1, null);
    public static int LastIndexOf<T>(this IImmutableList<T> list, T item, int index, int count) =>
        Checked(list).LastIndexOf(item, index, count, null);
}

// Store each item in the key field and address nodes only by position.
// No hash or equality comparison is involved in a positional edit.
[CollectionBuilder(typeof(ImmutableList), nameof(ImmutableList.Create))]
public sealed class ImmutableList<T> : IImmutableList<T>, IList<T>, IList
{
    private ImmutableTree<T, byte>? _root;
    private ImmutableList(ImmutableTree<T, byte>? root) => _root = root;
    public static readonly ImmutableList<T> Empty = new(null);
    internal static ImmutableList<T> From(ImmutableTree<T, byte>? root) =>
        root == null ? Empty : new(root);

    public int Count => _root?.Count ?? 0;
    public bool IsEmpty => _root == null;
    public T this[int index] => ItemRef(index);
    public ref readonly T ItemRef(int index)
    {
        CheckIndex(index);
        return ref _root!.At(index).Key;
    }

    private void CheckIndex(int index)
    {
        if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
    }

    private void CheckRange(int index, int count)
    {
        if ((uint)index > (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
        if ((uint)count > (uint)(Count - index)) throw new ArgumentOutOfRangeException(nameof(count));
    }

    // An edit from a builder or a bulk operation can change this object,
    // until Freeze publishes it.
    private bool _edit;
    private ImmutableList<T> With(ImmutableTree<T, byte> root, bool edit)
    {
        if (!edit || !_edit) return new(root) { _edit = edit };
        _root = root;
        return this;
    }
    internal ImmutableList<T> Freeze()
    {
        if (_edit) _edit = false;
        _root?.Freeze();
        return this;
    }

    public ImmutableList<T> Clear() => Empty;
    public ImmutableList<T> Add(T value) => Insert(Count, value);
    public ImmutableList<T> Insert(int index, T item) => Insert(index, item, false);
    internal ImmutableList<T> Insert(int index, T item, bool edit)
    {
        if ((uint)index > (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
        return With(ImmutableTree<T, byte>.Put(_root, ~index, item, 0, 0, edit), edit);
    }
    public ImmutableList<T> SetItem(int index, T value) => SetItem(index, value, false);
    internal ImmutableList<T> SetItem(int index, T value, bool edit)
    {
        CheckIndex(index);
        return With(ImmutableTree<T, byte>.Put(_root, index, value, 0, 0, edit), edit);
    }
    public ImmutableList<T> Replace(T oldValue, T newValue, IEqualityComparer<T>? equalityComparer = null)
    {
        int index = IndexOf(oldValue, 0, Count, equalityComparer);
        if (index < 0) throw new ArgumentException("Cannot find the old value", nameof(oldValue));
        return SetItem(index, newValue);
    }
    public ImmutableList<T> AddRange(IEnumerable<T> items) => InsertRange(Count, items);
    public ImmutableList<T> InsertRange(int index, IEnumerable<T> items)
    {
        CheckRange(index, 0);
        var added = ImmutableList.CreateRange(items);
        if (added.IsEmpty) return this;
        if (IsEmpty) return added;
        ImmutableTree<T, byte>.Split(_root, index, out var before, out var after);
        return Combine(before, added._root, after);
    }

    private static ImmutableList<T> Combine(ImmutableTree<T, byte>? before,
        ImmutableTree<T, byte>? middle, ImmutableTree<T, byte>? after) =>
        From(ImmutableTree<T, byte>.Concat(ImmutableTree<T, byte>.Concat(before, middle), after));

    public ImmutableList<T> RemoveAt(int index)
    {
        CheckIndex(index);
        return From(_root!.Remove(index));
    }
    public ImmutableList<T> Remove(T value, IEqualityComparer<T>? equalityComparer = null)
    {
        int index = IndexOf(value, 0, Count, equalityComparer);
        return index < 0 ? this : RemoveAt(index);
    }
    public ImmutableList<T> RemoveRange(int index, int count)
    {
        CheckRange(index, count);
        if (count == 0) return this;
        ImmutableTree<T, byte>.Split(_root, index, out var before, out var rest);
        ImmutableTree<T, byte>.Split(rest, count, out _, out var after);
        return From(ImmutableTree<T, byte>.Concat(before, after));
    }
    public ImmutableList<T> RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? equalityComparer = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        var result = this;
        foreach (T item in items) result = result.Remove(item, equalityComparer);
        return result;
    }
    public ImmutableList<T> RemoveAll(Predicate<T> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        var result = this;
        int index = 0;
        foreach (T item in this)
        {
            if (match(item)) result = result.RemoveAt(index);
            else index++;
        }
        return result;
    }

    public ImmutableList<T> GetRange(int index, int count)
    {
        CheckRange(index, count);
        if (count == 0) return Empty;
        ImmutableTree<T, byte>.Split(_root, index, out _, out var rest);
        ImmutableTree<T, byte>.Split(rest, count, out var range, out _);
        return From(range);
    }

    public ImmutableList<T> Reverse() => Reverse(0, Count);
    public ImmutableList<T> Reverse(int index, int count)
    {
        CheckRange(index, count);
        if (count <= 1) return this;
        ImmutableTree<T, byte>.Split(_root, index, out var before, out var rest);
        ImmutableTree<T, byte>.Split(rest, count, out var range, out var after);
        return Combine(before, range!.Reverse(), after);
    }

    public ImmutableList<T> Sort() => Sort(0, Count, null);
    public ImmutableList<T> Sort(IComparer<T>? comparer) => Sort(0, Count, comparer);
    public ImmutableList<T> Sort(Comparison<T> comparison)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        return SortRange(0, Count, null, comparison);
    }
    public ImmutableList<T> Sort(int index, int count, IComparer<T>? comparer)
    {
        CheckRange(index, count);
        return SortRange(index, count, comparer, null);
    }
    private ImmutableList<T> SortRange(int index, int count, IComparer<T>? comparer, Comparison<T>? comparison)
    {
        if (count == 0) return this;
        ImmutableTree<T, byte>.Split(_root, index, out var before, out var rest);
        ImmutableTree<T, byte>.Split(rest, count, out var range, out var after);
        var held = new HeldBuffer<T>(count, CollectionHome.Here());
        var items = held.Items;
        range!.CopyKeys(items, 0);
        if (comparison == null) ArraySortHelper.Sort(new Span<T>(items), comparer);
        else ArraySortHelper.Sort(new Span<T>(items), comparison);
        var sorted = ImmutableTree<T, byte>.FromSpan(items);
        held.Free();
        return Combine(before, sorted, after);
    }

    public bool Contains(T value) => IndexOf(value) >= 0;
    public int IndexOf(T item) => IndexOf(item, 0, Count, null);
    public int IndexOf(T item, int index, int count, IEqualityComparer<T>? equalityComparer)
    {
        CheckRange(index, count);
        equalityComparer ??= EqualityComparer<T>.Default;
        for (int i = index; i < index + count; i++)
            if (equalityComparer.Equals(this[i], item)) return i;
        return -1;
    }
    public int LastIndexOf(T item, int index, int count, IEqualityComparer<T>? equalityComparer)
    {
        if (index == 0 && count == 0) return -1;
        CheckBackward(index, count);
        equalityComparer ??= EqualityComparer<T>.Default;
        for (int i = index; i > index - count; i--)
            if (equalityComparer.Equals(this[i], item)) return i;
        return -1;
    }
    private void CheckBackward(int startIndex, int count)
    {
        if ((uint)startIndex >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(startIndex));
        if ((uint)count > (uint)(startIndex + 1)) throw new ArgumentOutOfRangeException(nameof(count));
    }

    public int BinarySearch(T item, IComparer<T>? comparer = null) => BinarySearch(0, Count, item, comparer);
    public int BinarySearch(int index, int count, T item, IComparer<T>? comparer)
    {
        if (index < 0) throw new ArgumentOutOfRangeException(nameof(index));
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (index >= Count || count == 0) return ~index;
        // .NET clips an oversized search interval at the end of the list.
        int end = index + Math.Min(count, Count - index);
        return _root!.Search(index, end, item, comparer ?? Comparer<T>.Default);
    }

    public void ForEach(Action<T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        foreach (var item in this) action(item);
    }
    public bool Exists(Predicate<T> match) => FindIndex(match) >= 0;
    public bool TrueForAll(Predicate<T> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        foreach (var item in this) if (!match(item)) return false;
        return true;
    }
    public T? Find(Predicate<T> match)
    {
        int index = FindIndex(match);
        return index < 0 ? default : this[index];
    }
    public T? FindLast(Predicate<T> match)
    {
        int index = FindLastIndex(match);
        return index < 0 ? default : this[index];
    }
    public ImmutableList<T> FindAll(Predicate<T> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        var result = new HeldBuffer<T>(0, CollectionHome.Here());
        foreach (T item in this) if (match(item)) result.Add(item);
        return ImmutableList.Finish(result);
    }
    public ImmutableList<TResult> ConvertAll<TResult>(Func<T, TResult> converter)
    {
        ArgumentNullException.ThrowIfNull(converter);
        var result = new HeldBuffer<TResult>(Count, CollectionHome.Here());
        foreach (T item in this) result.Add(converter(item));
        return ImmutableList.Finish(result);
    }
    public int FindIndex(Predicate<T> match) => FindIndex(0, Count, match);
    public int FindIndex(int startIndex, Predicate<T> match) => FindIndex(startIndex, Count - startIndex, match);
    public int FindIndex(int startIndex, int count, Predicate<T> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        CheckRange(startIndex, count);
        for (int i = startIndex; i < startIndex + count; i++)
            if (match(this[i])) return i;
        return -1;
    }
    public int FindLastIndex(Predicate<T> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        return IsEmpty ? -1 : FindLastIndex(Count - 1, Count, match);
    }
    public int FindLastIndex(int startIndex, Predicate<T> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        return IsEmpty && startIndex == 0 ? -1 : FindLastIndex(startIndex, startIndex + 1, match);
    }
    public int FindLastIndex(int startIndex, int count, Predicate<T> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        if (IsEmpty && startIndex == 0 && count == 0) return -1;
        CheckBackward(startIndex, count);
        for (int i = startIndex; i > startIndex - count; i--)
            if (match(this[i])) return i;
        return -1;
    }

    public void CopyTo(T[] array) => CopyTo(array, 0);
    public void CopyTo(T[] array, int arrayIndex) => CopyTo(0, array, arrayIndex, Count);
    public void CopyTo(int index, T[] array, int arrayIndex, int count)
    {
        ArgumentNullException.ThrowIfNull(array);
        CheckRange(index, count);
        if ((uint)arrayIndex > (uint)array.Length || count > array.Length - arrayIndex)
            throw new ArgumentOutOfRangeException(nameof(arrayIndex));
        if (count == Count) _root?.CopyKeys(array, arrayIndex);
        else for (int i = 0; i < count; i++) array[arrayIndex + i] = this[index + i];
    }
    void ICollection.CopyTo(Array array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        if (array is T[] typed) { CopyTo(typed, index); return; }
        if ((uint)index > (uint)array.Length) throw new ArgumentOutOfRangeException(nameof(index));
        if (array is not object[] objects || Count > array.Length - index) throw new ArgumentException();
        foreach (var item in this) objects[index++] = item!;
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

    private static bool Compatible(object? value) => value is T || (value == null && default(T) is null);
    bool ICollection<T>.IsReadOnly => true;
    T IList<T>.this[int index] { get => this[index]; set => throw new NotSupportedException(); }
    void IList<T>.Insert(int index, T item) => throw new NotSupportedException();
    void IList<T>.RemoveAt(int index) => throw new NotSupportedException();
    void ICollection<T>.Add(T item) => throw new NotSupportedException();
    void ICollection<T>.Clear() => throw new NotSupportedException();
    bool ICollection<T>.Remove(T item) => throw new NotSupportedException();
    bool ICollection.IsSynchronized => true;
    object ICollection.SyncRoot => this;
    bool IList.IsFixedSize => true;
    bool IList.IsReadOnly => true;
    bool IList.Contains(object? value) => Compatible(value) && Contains((T)value!);
    int IList.IndexOf(object? value) => Compatible(value) ? IndexOf((T)value!) : -1;
    object? IList.this[int index] { get => this[index]; set => throw new NotSupportedException(); }
    int IList.Add(object? value) => throw new NotSupportedException();
    void IList.Clear() => throw new NotSupportedException();
    void IList.Insert(int index, object? value) => throw new NotSupportedException();
    void IList.Remove(object? value) => throw new NotSupportedException();
    void IList.RemoveAt(int index) => throw new NotSupportedException();

    public Enumerator GetEnumerator() => new(this, null);
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator : IEnumerator<T>
    {
        private readonly ImmutableList<T> _list;
        private readonly Builder? _builder;
        private readonly int _version;
        private int _index;
        internal Enumerator(ImmutableList<T> list, Builder? builder)
        {
            _list = list;
            _builder = builder;
            _version = builder?._version ?? 0;
            _index = -1;
        }
        public T Current => (uint)_index < (uint)_list.Count
            ? _list[_index] : throw new InvalidOperationException();
        object? IEnumerator.Current => Current;
        public bool MoveNext()
        {
            if (_builder != null && _version != _builder._version)
                throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
            if (_index < _list.Count) _index++;
            return _index < _list.Count;
        }
        // Back to the items the loop started with, as in .NET.
        public void Reset() => this = new(_list, _builder);
        public void Dispose() { }
    }

    public Builder ToBuilder() => new(this);

    public sealed class Builder : IList<T>, IReadOnlyList<T>, IList, IHasCollectionHome
    {
        private CollectionHome _home = CollectionHome.Here();
        void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
        private ImmutableList<T> _value;
        internal int _version;
        internal Builder(ImmutableList<T> value) => _value = value;
        public ImmutableList<T> ToImmutable() => _value.Freeze();
        private void Update(ImmutableList<T> next)
        {
            _value = next;
            _version++;
        }

        public int Count => _value.Count;
        public T this[int index]
        {
            get => _value[index];
            set { using (_home.Enter()) Update(_value.SetItem(index, value, edit: true)); }
        }
        public ref readonly T ItemRef(int index) => ref _value.ItemRef(index);
        public Enumerator GetEnumerator() => new(ToImmutable(), this);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public void Clear() => Update(Empty);
        public bool Remove(T item) => Remove(item, null);
        public bool Remove(T item, IEqualityComparer<T>? equalityComparer)
        {
            // A loop over the builder goes on if nothing was removed.
            int index = _value.IndexOf(item, 0, Count, equalityComparer);
            if (index < 0) return false;
            RemoveAt(index);
            return true;
        }
        public int RemoveAll(Predicate<T> match)
        {
            int before = Count;
            using (_home.Enter()) Update(ToImmutable().RemoveAll(match));
            return before - Count;
        }
        public void Add(T item)
        {
            using (_home.Enter()) Update(_value.Insert(Count, item, edit: true));
        }
        public void Insert(int index, T item)
        {
            using (_home.Enter()) Update(_value.Insert(index, item, edit: true));
        }
        public void RemoveAt(int index)
        {
            using (_home.Enter()) Update(ToImmutable().RemoveAt(index));
        }
        public void AddRange(IEnumerable<T> items) => InsertRange(Count, items);
        public void InsertRange(int index, IEnumerable<T> items)
        {
            _value.CheckRange(index, 0);
            ArgumentNullException.ThrowIfNull(items);
            using (_home.Enter())
            {
                // Unlike an immutable edit, a builder can outlive the list
                // passed to it. Keep incoming nodes in the builder's home.
                if (items is ImmutableList<T> || items is Builder)
                    items = ImmutableList.Finish(HeldBuffer<T>.Read(items, CollectionHome.Here()));
                Update(ToImmutable().InsertRange(index, items));
            }
        }
        public void RemoveRange(int index, int count)
        {
            using (_home.Enter())
            {
                var next = ToImmutable().RemoveRange(index, count);
                if (count != 0) Update(next);
            }
        }
        public void RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? equalityComparer = null)
        {
            ArgumentNullException.ThrowIfNull(items);
            foreach (T item in items) Remove(item, equalityComparer);
        }
        public void Replace(T oldValue, T newValue, IEqualityComparer<T>? equalityComparer = null)
        {
            using (_home.Enter()) Update(ToImmutable().Replace(oldValue, newValue, equalityComparer));
        }
        public void Reverse()
        {
            using (_home.Enter()) Update(ToImmutable().Reverse());
        }
        public void Reverse(int index, int count)
        {
            using (_home.Enter()) Update(ToImmutable().Reverse(index, count));
        }
        public void Sort()
        {
            using (_home.Enter()) Update(ToImmutable().Sort());
        }
        public void Sort(Comparison<T> comparison)
        {
            using (_home.Enter()) Update(ToImmutable().Sort(comparison));
        }
        public void Sort(IComparer<T>? comparer)
        {
            using (_home.Enter()) Update(ToImmutable().Sort(comparer));
        }
        public void Sort(int index, int count, IComparer<T>? comparer)
        {
            using (_home.Enter()) Update(ToImmutable().Sort(index, count, comparer));
        }

        public int IndexOf(T item, int index) => _value.IndexOf(item, index, Count - index, null);
        public int IndexOf(T item, int index, int count) => _value.IndexOf(item, index, count, null);
        public int LastIndexOf(T item) => ToImmutable().LastIndexOf(item);
        public int LastIndexOf(T item, int index) =>
            Count == 0 && index == 0 ? -1 : ToImmutable().LastIndexOf(item, index, index + 1, null);
        public int LastIndexOf(T item, int index, int count) => ToImmutable().LastIndexOf(item, index, count, null);
        public bool Contains(T value) =>
            _value.Contains(value);
        public int IndexOf(T item) =>
            _value.IndexOf(item);
        public int IndexOf(T item, int index, int count, IEqualityComparer<T>? equalityComparer) =>
            _value.IndexOf(item, index, count, equalityComparer);
        public int LastIndexOf(T item, int index, int count, IEqualityComparer<T>? equalityComparer) =>
            ToImmutable().LastIndexOf(item, index, count, equalityComparer);
        public int BinarySearch(T item, IComparer<T>? comparer = null) =>
            ToImmutable().BinarySearch(item, comparer);
        public int BinarySearch(int index, int count, T item, IComparer<T>? comparer) =>
            ToImmutable().BinarySearch(index, count, item, comparer);
        public void ForEach(Action<T> action) =>
            ToImmutable().ForEach(action);
        public bool Exists(Predicate<T> match) =>
            ToImmutable().Exists(match);
        public bool TrueForAll(Predicate<T> match) =>
            ToImmutable().TrueForAll(match);
        public T? Find(Predicate<T> match) =>
            ToImmutable().Find(match);
        public T? FindLast(Predicate<T> match) =>
            ToImmutable().FindLast(match);
        public ImmutableList<T> FindAll(Predicate<T> match) =>
            ToImmutable().FindAll(match);
        public ImmutableList<TResult> ConvertAll<TResult>(Func<T, TResult> converter) =>
            ToImmutable().ConvertAll<TResult>(converter);
        public int FindIndex(Predicate<T> match) =>
            ToImmutable().FindIndex(match);
        public int FindIndex(int startIndex, Predicate<T> match) =>
            ToImmutable().FindIndex(startIndex, match);
        public int FindIndex(int startIndex, int count, Predicate<T> match) =>
            ToImmutable().FindIndex(startIndex, count, match);
        public int FindLastIndex(Predicate<T> match) =>
            ToImmutable().FindLastIndex(match);
        public int FindLastIndex(int startIndex, Predicate<T> match) =>
            ToImmutable().FindLastIndex(startIndex, match);
        public int FindLastIndex(int startIndex, int count, Predicate<T> match) =>
            ToImmutable().FindLastIndex(startIndex, count, match);
        public void CopyTo(T[] array) =>
            ToImmutable().CopyTo(array);
        public void CopyTo(T[] array, int arrayIndex) =>
            ToImmutable().CopyTo(array, arrayIndex);
        public void CopyTo(int index, T[] array, int arrayIndex, int count) =>
            ToImmutable().CopyTo(index, array, arrayIndex, count);

        bool ICollection<T>.IsReadOnly => false;
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;
        void ICollection.CopyTo(Array array, int index) => ((ICollection)ToImmutable()).CopyTo(array, index);
        bool IList.IsFixedSize => false;
        bool IList.IsReadOnly => false;
        bool IList.Contains(object? value) => Compatible(value) && Contains((T)value!);
        int IList.IndexOf(object? value) => Compatible(value) ? IndexOf((T)value!) : -1;
        object? IList.this[int index] { get => this[index]; set => this[index] = (T)value!; }
        int IList.Add(object? value) { Add((T)value!); return Count - 1; }
        void IList.Insert(int index, object? value) => Insert(index, (T)value!);
        void IList.Remove(object? value) { if (Compatible(value)) Remove((T)value!); }
    }
}
