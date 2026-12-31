#nullable enable annotations
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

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

        object? IList.this[int index]
        {
            get => GetItem(index);
            set => SetItem(index, value);
        }

        int IList.Add(object? value) => throw new NotSupportedException("Collection was of a fixed size.");
        void IList.Clear() => ClearItems();
        bool IList.Contains(object? value) => IndexOfItem(value) >= 0;
        int IList.IndexOf(object? value) => IndexOfItem(value);
        void IList.Insert(int index, object? value) => throw new NotSupportedException("Collection was of a fixed size.");
        void IList.Remove(object? value) => throw new NotSupportedException("Collection was of a fixed size.");
        void IList.RemoveAt(int index) => throw new NotSupportedException("Collection was of a fixed size.");

        // Each element type's own (Array<T>).
        internal abstract IEnumerator GetItemEnumerator();
        internal abstract object? GetItem(int index);
        internal abstract void SetItem(int index, object? value);
        internal abstract int IndexOfItem(object? value);
        internal abstract void ClearItems();
        internal abstract void CopyItemsTo(Array destination, int index);

        /// <summary>A shallow copy with the same runtime element type.</summary>
        public unsafe object Clone()
        {
            var copy = Unsafe.As<Array>(Runtime.RuntimeExports.RhpNewArray(m_pEEType, Length));
            SpanHelpers.Memmove(ref copy.Data, ref Data, (nuint)Length * m_pEEType->ComponentSize);
            return copy;
        }

        public static int IndexOf<T>(T[] array, T value)
        {
            if (array == null)
                throw new ArgumentNullException(nameof(array));
            var comparer = EqualityComparer<T>.Default;
            for (int i = 0; i < array.Length; i++)
                if (comparer.Equals(array[i], value)) return i;
            return -1;
        }

        public static TOutput[] ConvertAll<TInput, TOutput>(TInput[] array, Converter<TInput, TOutput> converter)
        {
            if (array == null)
                throw new ArgumentNullException(nameof(array));
            if (converter == null)
                throw new ArgumentNullException(nameof(converter));
            var result = new TOutput[array.Length];
            for (int i = 0; i < array.Length; i++)
                result[i] = converter(array[i]);
            return result;
        }

        // Sorting only permutes existing elements, even for a covariant array.
        public static void Sort<T>(T[] array)
        {
            if (array == null)
                throw new ArgumentNullException(nameof(array));
            ArraySortHelper.Sort(ArrayTypeCheck.Own(array, 0, array.Length), Comparer<T>.Default);
        }

        /// <summary>Permutes the corresponding items together with their keys.</summary>
        public static void Sort<TKey, TValue>(TKey[] keys, TValue[]? items)
        {
            if (keys == null)
                throw new ArgumentNullException(nameof(keys));
            if (items == null || ReferenceEquals(keys, items))
            {
                Sort(keys);
                return;
            }
            if (items.Length < keys.Length)
                throw new ArgumentException("The items array is shorter than the keys array.");
            if (keys.Length < 2) return;
            ArraySortHelper.SortPairs(ArrayTypeCheck.Own(keys, 0, keys.Length),
                ArrayTypeCheck.Own(items, 0, keys.Length));
        }

        /// <summary>Sorts the array in place with the supplied comparison.</summary>
        public static void Sort<T>(T[] array, Comparison<T> comparison)
        {
            if (array == null) throw new ArgumentNullException(nameof(array));
            if (comparison == null) throw new ArgumentNullException(nameof(comparison));
            if (array.Length > 1)
                ComparisonSortCall<T>.Run(array, comparison);
        }

        // Use the same recovery mark as List.Sort. Keep the arguments
        // on the stack so nested and concurrent comparisons are independent.
        private sealed unsafe class ComparisonSortCall<T> : ICallUnderMark
        {
            private static readonly ComparisonSortCall<T> Instance = new();

            internal static void Run(T[] array, Comparison<T> comparison)
            {
                var args = (array, comparison);
                Exception? error = CollectionMemory.CallUnderMark(Instance, Unsafe.AsPointer(ref args));
                if (error is IndexOutOfRangeException)
                    throw new ArgumentException("Unable to sort because the IComparer.Compare() method returns inconsistent results.");
                if (error != null)
                    throw new InvalidOperationException("Failed to compare two elements in the array.", error);
            }

            void ICallUnderMark.Call(void* state)
            {
                var (items, compare) = Unsafe.AsRef<(T[], Comparison<T>)>(state);
                ArraySortHelper.Sort(ArrayTypeCheck.Own(items, 0, items.Length), compare);
            }
        }

        /// <summary>Reverses the elements in place.</summary>
        public static void Reverse<T>(T[] array)
        {
            if (array == null)
                throw new ArgumentNullException(nameof(array));
            ReverseRange(array, 0, array.Length);
        }

        /// <summary>Reverses length elements starting at index.</summary>
        public static void Reverse<T>(T[] array, int index, int length)
        {
            if (array == null)
                throw new ArgumentNullException(nameof(array));
            CheckReverseRange(array.Length, index, length);
            ReverseRange(array, index, length);
        }

        /// <summary>Reverses the elements in place.</summary>
        public static void Reverse(Array array)
        {
            if (array == null)
                throw new ArgumentNullException(nameof(array));
            ReverseBytes(array, 0, array.Length);
        }

        /// <summary>Reverses length elements starting at index.</summary>
        public static void Reverse(Array array, int index, int length)
        {
            if (array == null)
                throw new ArgumentNullException(nameof(array));
            CheckReverseRange(array.Length, index, length);
            ReverseBytes(array, index, length);
        }

        private static void CheckReverseRange(int arrayLength, int index, int length)
        {
            if (index < 0)
                throw new ArgumentOutOfRangeException(nameof(index), "Non-negative number required.");
            if (length < 0)
                throw new ArgumentOutOfRangeException(nameof(length), "Non-negative number required.");
            if (arrayLength - index < length)
                throw new ArgumentException("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");
        }

        private static void ReverseRange<T>(T[] array, int index, int length)
        {
            // A read-only view accepts covariant arrays. Writing through the
            // reference is safe here because both values came from this array.
            ref T data = ref MemoryMarshal.GetReference(new ReadOnlySpan<T>(array));
            SwapEnds(ref data, index, length);
        }

        private static void SwapEnds<T>(ref T data, int index, int length)
        {
            for (int i = index, j = index + length - 1; i < j; i++, j--)
            {
                ref T left = ref Unsafe.Add(ref data, i);
                ref T right = ref Unsafe.Add(ref data, j);
                T item = left;
                left = right;
                right = item;
            }
        }

        // Dispatch by element size. Virtual dispatch through Array<T>
        // would root a reversal for every array type and exclude pointer arrays.
        private static unsafe void ReverseBytes(Array array, int index, int length)
        {
            if (length < 2)
                return;
            if (array.m_pEEType->ElementType->IsByRefOrPointer)
                throw new NotSupportedException("Specified type is not supported");

            nuint size = array.m_pEEType->ComponentSize;
            // Keep reference reads and writes pointer-sized.
            if (size == (nuint)sizeof(nint))
            {
                SwapEnds(ref Unsafe.As<byte, nint>(ref array.Data), index, length);
                return;
            }
            byte* left = (byte*)Unsafe.AsPointer(ref array.Data) + (nuint)(uint)index * size;
            byte* right = left + (nuint)(uint)(length - 1) * size;
            while (left < right)
            {
                for (nuint i = 0; i < size; i++)
                {
                    byte item = left[i];
                    left[i] = right[i];
                    right[i] = item;
                }
                left += size;
                right -= size;
            }
        }

        // The length is padded to pointer size, as in GetArrayDataReference.
        private unsafe ref byte Data =>
            ref Unsafe.AddByteOffset(ref Unsafe.As<RawData>(this).Data, (nint)sizeof(nint));

        /// <summary>Sets every element to its default value (0, false, null).</summary>
        public static void Clear(Array array)
        {
            if (array == null)
                throw new ArgumentNullException(nameof(array));
            ClearBytes(array, 0, array._length);
        }

        /// <summary>Sets <paramref name="length"/> elements from <paramref name="index"/> to their default value.</summary>
        public static void Clear(Array array, int index, int length)
        {
            if (array == null)
                throw new ArgumentNullException(nameof(array));
            // .NET throws IndexOutOfRangeException for each of these.
            if (index < 0 || length < 0 || (uint)index + (uint)length > (uint)array._length)
                throw new IndexOutOfRangeException();
            ClearBytes(array, index, length);
        }

        // Zeroes the elements' bytes: an element's size is in the array's
        // method table, and zero bytes are every type's default (no garbage
        // collector to tell about cleared references). Not through the
        // element type's own code (ClearItems): calling that virtual method
        // would compile it for every array type in the program.
        private static void ClearBytes(Array array, int index, int length)
        {
            unsafe
            {
                nuint size = array.m_pEEType->ComponentSize;
                SpanHelpers.ClearWithoutReferences(ref Unsafe.AddByteOffset(ref array.Data, (nint)((nuint)(uint)index * size)),
                    (nuint)(uint)length * size);
            }
        }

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

        internal override object? GetItem(int index) => Items[index];

        internal override void SetItem(int index, object? value) => Items[index] = (T)value!;

        // As .NET's Array.IndexOf(Array, object): equal by T's equality, without
        // boxing each element.
        internal override int IndexOfItem(object? value)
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

        internal override void ClearItems() => ArrayTypeCheck.Own(Items, 0, Length).Clear();

        // As .NET's Array.Copy into destination at index, with its checks.
        internal override void CopyItemsTo(Array destination, int index)
        {
            if (destination == null)
                throw new ArgumentNullException("destinationArray");
            ArgumentOutOfRangeException.ThrowIfLessThan(index, 0, "destinationIndex");
            // Between two arrays of reference types either way round, as
            // .NET: a string[] into an object[] too, each element cast on the
            // way. (Not .NET's boxing or unboxing between an array of structs
            // and an object[]: that throws here.)
            bool references = RuntimeHelpers.IsReferenceOrContainsReferences<T>() && default(T) == null;
            if (destination is not T[] && !(references && destination is object[]))
                throw new ArrayTypeMismatchException("Source array type cannot be assigned to destination array type.");
            if ((uint)(index + Length) > (uint)destination.Length)
                throw new ArgumentException("Destination array was not long enough. Check the destination index, length, and the array's lower bounds.", "destinationArray");
            if (destination is T[] typed)
            {
                ArrayTypeCheck.CopyInto(new ReadOnlySpan<T>(Items), typed, index);
                return;
            }
            T[] items = Items;
            object[] target = Unsafe.As<object[]>(destination);
            for (int i = 0; i < items.Length; i++)
                System.Runtime.TypeCast.StoreCast(target, index + i, items[i]);
        }

        int ICollection<T>.Count => Length;
        int IReadOnlyCollection<T>.Count => Length;
        bool ICollection<T>.IsReadOnly => true;

        T IList<T>.this[int index]
        {
            get => Items[index];
            set
            {
                // Through IList<object> the caller can supply a non-string to
                // a string[]. Keep the store check even for sealed T.
                if (VariantReferenceElements)
                    Runtime.TypeCast.StoreInterfaceElement(Unsafe.As<object[]>(this), index, value);
                else
                    Items[index] = value;
            }
        }

        T IReadOnlyList<T>.this[int index] => Items[index];

        private static unsafe bool VariantReferenceElements
            => Runtime.InterfaceDispatch.VariantDispatch && !Internal.Runtime.MethodTable.Of<T>()->IsValueType;

        int IList<T>.IndexOf(T item)
        {
            // Reference arrays use object equality even when the caller
            // searches for an object that cannot be stored in this array.
            if (VariantReferenceElements)
            {
                object[] references = Unsafe.As<object[]>(this);
                for (int i = 0; i < references.Length; i++)
                    if (object.Equals(references[i], item))
                        return i;
                return -1;
            }
            T[] items = Items;
            EqualityComparer<T> comparer = EqualityComparer<T>.Default;
            for (int i = 0; i < items.Length; i++)
                if (comparer.Equals(items[i], item))
                    return i;
            return -1;
        }

        bool ICollection<T>.Contains(T item) => ((IList<T>)this).IndexOf(item) >= 0;

        unsafe void ICollection<T>.CopyTo(T[] array, int arrayIndex)
        {
            if (array == null)
                throw new ArgumentNullException("destinationArray");
            if (arrayIndex < 0)
                throw new ArgumentOutOfRangeException("destinationIndex", "Non-negative number required.");
            if (array.Length - arrayIndex < Length)
                throw new ArgumentException("Destination array was not long enough. Check the destination index, length, and the array's lower bounds.", "destinationArray");
            // The destination may have a different element type through a
            // widened ICollection<T>. Check each element, including variance.
            if (VariantReferenceElements && m_pEEType != array.m_pEEType)
            {
                Runtime.TypeCast.CopyInterfaceElements(Unsafe.As<object[]>(this), Unsafe.As<object[]>(array), arrayIndex);
                return;
            }
            ArrayTypeCheck.CopyInto(new ReadOnlySpan<T>(Items), array, arrayIndex);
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

        object? IEnumerator.Current => Current;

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
