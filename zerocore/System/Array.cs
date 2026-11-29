using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace System
{
    // T[] derives from this. The length is the first field after the method table.
    // Arrays are untyped collections (ICollection, IList) as in .NET: fixed in
    // size, read and written through the element type's own code in Array<T>.
    public abstract class Array : ICollection, IList
    {
        private int _length;

        public int Length => _length;

        IEnumerator IEnumerable.GetEnumerator() => GetItemEnumerator();
        int ICollection.Count => _length;
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;
        void ICollection.CopyTo(Array array, int index) => CopyItemsTo(array, index);
        bool IList.IsFixedSize => true;
        bool IList.IsReadOnly => false;

        object IList.this[int index]
        {
            get => GetItem(index);
            set => SetItem(index, value);
        }

        int IList.Add(object value) => throw new NotSupportedException("Collection was of a fixed size.");
        void IList.Clear() => ClearItems();
        bool IList.Contains(object value) => IndexOfItem(value) >= 0;
        int IList.IndexOf(object value) => IndexOfItem(value);
        void IList.Insert(int index, object value) => throw new NotSupportedException("Collection was of a fixed size.");
        void IList.Remove(object value) => throw new NotSupportedException("Collection was of a fixed size.");
        void IList.RemoveAt(int index) => throw new NotSupportedException("Collection was of a fixed size.");

        // Each element type's own (Array<T>).
        internal abstract IEnumerator GetItemEnumerator();
        internal abstract object GetItem(int index);
        internal abstract void SetItem(int index, object value);
        internal abstract int IndexOfItem(object value);
        internal abstract void ClearItems();
        internal abstract void CopyItemsTo(Array destination, int index);

        /// <summary>An empty T[]: the same one every time, so asking for it allocates nothing.</summary>
        public static T[] Empty<T>() => EmptyArray<T>.Value;
    }

    internal static class EmptyArray<T>
    {
        internal static readonly T[] Value = new T[0];
    }

    // The compiler makes every T[] derive from this, with its interfaces: so an
    // array is an IEnumerable<T>, IList<T> and IReadOnlyList<T>, as in .NET
    // (F#'s seq functions take arrays this way, and new List<T>(array) copies
    // it in one go). An array's size is fixed: Add, Insert, Remove and Clear
    // through the interfaces throw NotSupportedException, and IsReadOnly is
    // true, as .NET's arrays answer. A program that never uses an array through
    // an interface pays for none of this code.
    public class Array<T> : Array, IList<T>, IReadOnlyList<T>
    {
        public IEnumerator<T> GetEnumerator() => new ArrayEnumerator<T>(Unsafe.As<T[]>(this));

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private T[] Items => Unsafe.As<T[]>(this);

        internal override IEnumerator GetItemEnumerator() => GetEnumerator();

        internal override object GetItem(int index) => Items[index];

        internal override void SetItem(int index, object value) => Items[index] = (T)value;

        // As .NET's Array.IndexOf(Array, object): equal by T's equality, without
        // boxing each element.
        internal override int IndexOfItem(object value)
        {
            T[] items = Items;
            if (value == null)
            {
                for (int i = 0; i < items.Length; i++)
                    if (items[i] == null)
                        return i;
                return -1;
            }
            if (value is not T item)
                return -1;
            EqualityComparer<T> comparer = EqualityComparer<T>.Default;
            for (int i = 0; i < items.Length; i++)
                if (comparer.Equals(items[i], item))
                    return i;
            return -1;
        }

        internal override void ClearItems() => new Span<T>(Items).Clear();

        // As .NET's Array.Copy into destination at index, with its checks.
        internal override void CopyItemsTo(Array destination, int index)
        {
            if (destination == null)
                throw new ArgumentNullException("destinationArray");
            ArgumentOutOfRangeException.ThrowIfLessThan(index, 0, "destinationIndex");
            if (destination is not T[] typed)
                throw new ArrayTypeMismatchException("Source array type cannot be assigned to destination array type.");
            if ((uint)(index + Length) > (uint)typed.Length)
                throw new ArgumentException("Destination array was not long enough. Check the destination index, length, and the array's lower bounds.", "destinationArray");
            new ReadOnlySpan<T>(Items).CopyTo(new Span<T>(typed, index, Length));
        }

        int ICollection<T>.Count => Length;
        int IReadOnlyCollection<T>.Count => Length;
        bool ICollection<T>.IsReadOnly => true;

        T IList<T>.this[int index]
        {
            get => Items[index];
            set => Items[index] = value;
        }

        T IReadOnlyList<T>.this[int index] => Items[index];

        int IList<T>.IndexOf(T item)
        {
            T[] items = Items;
            EqualityComparer<T> comparer = EqualityComparer<T>.Default;
            for (int i = 0; i < items.Length; i++)
                if (comparer.Equals(items[i], item))
                    return i;
            return -1;
        }

        bool ICollection<T>.Contains(T item) => ((IList<T>)this).IndexOf(item) >= 0;

        void ICollection<T>.CopyTo(T[] array, int arrayIndex)
        {
            if (array == null)
                throw new ArgumentNullException("destinationArray");
            if (arrayIndex < 0)
                throw new ArgumentOutOfRangeException("destinationIndex", "Non-negative number required.");
            if (array.Length - arrayIndex < Length)
                throw new ArgumentException("Destination array was not long enough. Check the destination index, length, and the array's lower bounds.", "destinationArray");
            new ReadOnlySpan<T>(Items).CopyTo(new Span<T>(array, arrayIndex, Length));
        }

        void ICollection<T>.Add(T item) => throw new NotSupportedException("Collection was of a fixed size.");
        void ICollection<T>.Clear() => throw new NotSupportedException("Collection was of a fixed size.");
        bool ICollection<T>.Remove(T item) => throw new NotSupportedException("Collection was of a fixed size.");
        void IList<T>.Insert(int index, T item) => throw new NotSupportedException("Collection was of a fixed size.");
        void IList<T>.RemoveAt(int index) => throw new NotSupportedException("Collection was of a fixed size.");
    }

    internal sealed class ArrayEnumerator<T> : IEnumerator<T>
    {
        private readonly T[] _array;
        private int _index = -1;

        public ArrayEnumerator(T[] array) => _array = array;

        public T Current => _array[_index];

        object IEnumerator.Current => Current;

        public bool MoveNext()
        {
            if (_index < _array.Length)
                _index++;
            return _index < _array.Length;
        }

        public void Reset() => _index = -1;

        public void Dispose() { }
    }
}
