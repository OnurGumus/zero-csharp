using System.Collections;
using System.Collections.Generic;

namespace System;

/// <summary>A fixed-size view. Slices keep the same backing array.</summary>
public readonly struct ArraySegment<T> : IList<T>, IReadOnlyList<T>, IEquatable<ArraySegment<T>>
{
    public static ArraySegment<T> Empty => new(System.Array.Empty<T>());
    public T[]? Array { get; }
    public int Offset { get; }
    public int Count { get; }

    public ArraySegment(T[] array) : this(array, 0, array?.Length ?? 0) { }

    public ArraySegment(T[] array, int offset, int count)
    {
        if (array == null) throw new ArgumentNullException(nameof(array));
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (offset > array.Length - count) throw new ArgumentException("Invalid offset or count.");
        Array = array;
        Offset = offset;
        Count = count;
    }

    public static implicit operator ArraySegment<T>(T[]? array) => array == null ? default : new(array);
    public static implicit operator Span<T>(ArraySegment<T> segment) =>
        new(segment.Array, segment.Offset, segment.Count);
    public static implicit operator ReadOnlySpan<T>(ArraySegment<T> segment) =>
        new(segment.Array, segment.Offset, segment.Count);
    public static implicit operator Memory<T>(ArraySegment<T> segment) =>
        new(segment.Array, segment.Offset, segment.Count);
    public static implicit operator ReadOnlyMemory<T>(ArraySegment<T> segment) =>
        new(segment.Array, segment.Offset, segment.Count);

    private T[] Backing => Array ?? throw new InvalidOperationException("The underlying array is null.");
    public T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
            return Array![Offset + index];
        }
        set
        {
            if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
            Array![Offset + index] = value;
        }
    }

    // Through an interface, a segment without an array says so first.
    T IList<T>.this[int index]
    {
        get { _ = Backing; return this[index]; }
        set { _ = Backing; var segment = this; segment[index] = value; }
    }
    T IReadOnlyList<T>.this[int index] { get { _ = Backing; return this[index]; } }

    public ArraySegment<T> Slice(int index) => Slice(index, unchecked(Count - index));
    public ArraySegment<T> Slice(int index, int count)
    {
        T[] array = Backing;
        if (!CollectionBounds.Fits(Count, index, count))
            throw new ArgumentOutOfRangeException(nameof(index));
        return new(array, Offset + index, count);
    }

    public void CopyTo(T[] destination) => CopyTo(destination, 0);
    public void CopyTo(T[] destination, int destinationIndex)
    {
        _ = Backing;
        if (destination == null) throw new ArgumentNullException(nameof(destination));
        ArgumentOutOfRangeException.ThrowIfNegative(destinationIndex);
        if (Count > destination.Length - destinationIndex)
            throw new ArgumentException("Destination array was not long enough.");
        ((ReadOnlySpan<T>)this).CopyTo(new Span<T>(destination, destinationIndex, Count));
    }
    public void CopyTo(ArraySegment<T> destination)
    {
        _ = Backing;
        _ = destination.Backing;
        ((ReadOnlySpan<T>)this).CopyTo(destination);
    }
    public T[] ToArray()
    {
        _ = Backing;
        return Count == 0 ? System.Array.Empty<T>() : ((ReadOnlySpan<T>)this).ToArray();
    }

    public bool Equals(ArraySegment<T> other) =>
        Array == other.Array && Offset == other.Offset && Count == other.Count;
    public override bool Equals(object? obj) => obj is ArraySegment<T> other && Equals(other);
    public override int GetHashCode() => Array == null ? 0 : HashCode.Combine(Array, Offset, Count);
    public static bool operator ==(ArraySegment<T> a, ArraySegment<T> b) => a.Equals(b);
    public static bool operator !=(ArraySegment<T> a, ArraySegment<T> b) => !a.Equals(b);

    int IList<T>.IndexOf(T item) => Find(item);
    private int Find(T item)
    {
        _ = Backing;
        for (int i = 0; i < Count; i++)
            if (EqualityComparer<T>.Default.Equals(this[i], item)) return i;
        return -1;
    }
    bool ICollection<T>.Contains(T item) => Find(item) >= 0;
    bool ICollection<T>.IsReadOnly => true;
    void ICollection<T>.Add(T item) => throw new NotSupportedException();
    void ICollection<T>.Clear() => throw new NotSupportedException();
    bool ICollection<T>.Remove(T item) => throw new NotSupportedException();
    void IList<T>.Insert(int index, T item) => throw new NotSupportedException();
    void IList<T>.RemoveAt(int index) => throw new NotSupportedException();

    public Enumerator GetEnumerator() => new(Backing, Offset, Count);
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public struct Enumerator : IEnumerator<T>
    {
        private readonly T[] _array;
        private readonly int _start, _end;
        private int _index;
        internal Enumerator(T[] array, int start, int count)
        {
            _array = array;
            _start = start;
            _end = start + count;
            _index = start - 1;
        }
        public T Current => _index >= _start && _index < _end
            ? _array[_index] : throw new InvalidOperationException();
        object? IEnumerator.Current => Current;
        public bool MoveNext() => _index < _end && ++_index < _end;
        void IEnumerator.Reset() => _index = _start - 1;
        public void Dispose() { }
    }
}
