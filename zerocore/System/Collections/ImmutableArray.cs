#nullable enable annotations
using System.Collections.Generic;
using Internal.Runtime.CompilerHelpers;

namespace System.Collections.Immutable;

/// <summary>An array whose edits return a new snapshot.</summary>
[System.Runtime.CompilerServices.CollectionBuilder(typeof(ImmutableArray), nameof(ImmutableArray.Create))]
public readonly partial struct ImmutableArray<T> : IReadOnlyList<T>, IList<T>, ICollection, IEquatable<ImmutableArray<T>>
{
    private readonly T[] _items;
    internal ImmutableArray(T[] items) => _items = items;

    public static readonly ImmutableArray<T> Empty = new(Array.Empty<T>());
    public bool IsDefault => _items == null;
    public bool IsDefaultOrEmpty => _items == null || _items.Length == 0;
    public bool IsEmpty => Length == 0;
    public int Length => Items.Length;
    public T this[int index] => _items[index];
    public ref readonly T ItemRef(int index) => ref _items[index];
    public ReadOnlySpan<T> AsSpan() => new(_items);
    public ReadOnlySpan<T> AsSpan(int start, int length) => new(_items, start, length);
    // AsSpan is empty for an array that was never initialized; copying it throws.
    private ReadOnlySpan<T> Initialized => new(Items);
    // Tested here, and not left to the processor: on UEFI address 0 can be
    // read, or the fault ends the program.
    private T[] Items
    {
        get
        {
            if (_items == null) ThrowHelpers.Fail(RuntimeFailure.NullReference, "NullReferenceException");
            return _items;
        }
    }
    public T[] ToArray() => Initialized.ToArray();
    public void CopyTo(T[] destination) => CopyTo(destination, 0);
    public void CopyTo(T[] destination, int destinationIndex)
    {
        var source = Initialized;
        ArgumentNullException.ThrowIfNull(destination);
        if (destinationIndex < 0) throw new ArgumentOutOfRangeException(nameof(destinationIndex));
        if (source.Length > destination.Length - destinationIndex)
            throw new ArgumentException("Destination array was not long enough.", nameof(destination));
        source.CopyTo(new Span<T>(destination, destinationIndex, source.Length));
    }
    public void CopyTo(Span<T> destination) => Initialized.CopyTo(destination);
    public bool Contains(T item) => IndexOf(item) >= 0;
    public int IndexOf(T item) => IndexOf(item, 0, Length, null);

    public bool Equals(ImmutableArray<T> other) => _items == other._items;
    public override bool Equals(object? obj) => obj is ImmutableArray<T> other && Equals(other);
    public override int GetHashCode() => _items == null ? 0 : _items.GetHashCode();
    public static bool operator ==(ImmutableArray<T> left, ImmutableArray<T> right) => left.Equals(right);
    public static bool operator !=(ImmutableArray<T> left, ImmutableArray<T> right) => !left.Equals(right);

    public Enumerator GetEnumerator() => new(Items);
    // Through an interface, an array that was never initialized is an invalid
    // operation, and not a null reference.
    private ImmutableArray<T> Boxed => _items == null
        ? throw new InvalidOperationException("This operation cannot be performed on a default instance of ImmutableArray<T>.")
        : this;
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => Boxed.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => Boxed.GetEnumerator();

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

    int IReadOnlyCollection<T>.Count => Boxed.Length;
    int ICollection<T>.Count => Boxed.Length;
    int ICollection.Count => Boxed.Length;
    bool ICollection.IsSynchronized => true;
    object ICollection.SyncRoot => throw new NotSupportedException();
    void ICollection.CopyTo(Array array, int index) => Boxed.CopyItemsTo(array, index);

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
    T IReadOnlyList<T>.this[int index] => Boxed[index];
    T IList<T>.this[int index] { get => Boxed[index]; set => throw new NotSupportedException(); }
    void IList<T>.Insert(int index, T item) => throw new NotSupportedException();
    void IList<T>.RemoveAt(int index) => throw new NotSupportedException();
    void ICollection<T>.Add(T item) => throw new NotSupportedException();
    void ICollection<T>.Clear() => throw new NotSupportedException();
    bool ICollection<T>.Remove(T item) => throw new NotSupportedException();
}
