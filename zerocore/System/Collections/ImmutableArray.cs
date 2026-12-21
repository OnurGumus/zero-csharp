#nullable enable annotations
using System.Collections.Generic;

namespace System.Collections.Immutable;

/// <summary>A read-only array view, used for the keys, values and items of frozen collections.</summary>
public readonly struct ImmutableArray<T> : IReadOnlyList<T>, IList<T>, ICollection, IEquatable<ImmutableArray<T>>
{
    private readonly T[] _items;
    internal ImmutableArray(T[] items) => _items = items;

    public static readonly ImmutableArray<T> Empty = new(Array.Empty<T>());
    public bool IsDefault => _items == null;
    public bool IsDefaultOrEmpty => _items == null || _items.Length == 0;
    public bool IsEmpty => Length == 0;
    public int Length => _items.Length;
    public T this[int index] => _items[index];
    public ref readonly T ItemRef(int index) => ref _items[index];
    public ReadOnlySpan<T> AsSpan() => new(_items);
    public ReadOnlySpan<T> AsSpan(int start, int length) => new(_items, start, length);
    public T[] ToArray() => AsSpan().ToArray();
    public void CopyTo(T[] destination) => CopyTo(destination, 0);
    public void CopyTo(T[] destination, int destinationIndex)
    {
        ArgumentNullException.ThrowIfNull(destination);
        AsSpan().CopyTo(new Span<T>(destination).Slice(destinationIndex));
    }
    public void CopyTo(Span<T> destination) => AsSpan().CopyTo(destination);
    public bool Contains(T item) => IndexOf(item) >= 0;
    public int IndexOf(T item)
    {
        var comparer = EqualityComparer<T>.Default;
        for (int i = 0; i < Length; i++)
            if (comparer.Equals(_items[i], item)) return i;
        return -1;
    }

    public bool Equals(ImmutableArray<T> other) => _items == other._items;
    public override bool Equals(object? obj) => obj is ImmutableArray<T> other && Equals(other);
    public override int GetHashCode() => _items == null ? 0 : _items.GetHashCode();
    public static bool operator ==(ImmutableArray<T> left, ImmutableArray<T> right) => left.Equals(right);
    public static bool operator !=(ImmutableArray<T> left, ImmutableArray<T> right) => !left.Equals(right);

    public Enumerator GetEnumerator() => new(_items);
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator : IEnumerator<T>
    {
        private readonly T[] _items;
        private int _index;
        internal Enumerator(T[] items) { _items = items; _index = -1; }
        public T Current => _items[_index];
        object? IEnumerator.Current => Current;
        public bool MoveNext()
        {
            if (_index < _items.Length) _index++;
            return _index < _items.Length;
        }
        void IEnumerator.Reset() => _index = -1;
        public void Dispose() { }
    }

    int IReadOnlyCollection<T>.Count => Length;
    int ICollection<T>.Count => Length;
    int ICollection.Count => Length;
    bool ICollection.IsSynchronized => true;
    object ICollection.SyncRoot => throw new NotSupportedException();
    void ICollection.CopyTo(Array array, int index) => CopyItemsTo(array, index);

    internal void CopyItemsTo(Array array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        // Array.Copy in zerocore does not box a value-type array.
        if (array is object[] objects && array.GetType() == typeof(object[]))
        {
            if ((uint)index > (uint)array.Length) throw new ArgumentOutOfRangeException(nameof(index));
            if (array.Length - index < Length) throw new ArgumentException();
            for (int i = 0; i < Length; i++) objects[index + i] = _items[i]!;
            return;
        }
        ((Array)_items).CopyItemsTo(array, index);
    }
    bool ICollection<T>.IsReadOnly => true;
    T IList<T>.this[int index] { get => this[index]; set => throw new NotSupportedException(); }
    void IList<T>.Insert(int index, T item) => throw new NotSupportedException();
    void IList<T>.RemoveAt(int index) => throw new NotSupportedException();
    void ICollection<T>.Add(T item) => throw new NotSupportedException();
    void ICollection<T>.Clear() => throw new NotSupportedException();
    bool ICollection<T>.Remove(T item) => throw new NotSupportedException();
}
