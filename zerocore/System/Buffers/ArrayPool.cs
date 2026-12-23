using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;

namespace System.Buffers;

// Unlike .NET's, Return ignores an array of a size that no pool lends, and an
// array rented in an arena, or longer than 1 MB, is as long as was asked for.
public abstract class ArrayPool<T>
{
    public static ArrayPool<T> Shared { get; } = new Pool(1048576, 8);
    public static ArrayPool<T> Create() => new Pool(1048576, 50);
    public static ArrayPool<T> Create(int maxArrayLength, int maxArraysPerBucket) =>
        new Pool(maxArrayLength, maxArraysPerBucket);
    public abstract T[] Rent(int minimumLength);
    public abstract void Return(T[] array, bool clearArray = false);

    // Each slot owns a single buffer. Remembering its identity lets Return
    // reject foreign storage without ever saving a scoped array in Shared.
    private sealed class Pool : ArrayPool<T>, IHasCollectionHome
    {
        private struct Slot
        {
            internal T[]? Array;
            internal int Busy;
        }
        private readonly Slot[] _slots;
        private readonly int _width;

        // Heap arrays lent beyond the slots: too long for a bucket, or lent
        // while its bucket was busy. No garbage collector takes them back,
        // so Return frees them. A record stays for the next such loan.
        private sealed class Loan
        {
            internal T[]? Array;
            internal Loan? Next;
        }
        private CollectionHome _home = CollectionHome.Here();
        void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
        private Loan? _loans;
        private int _busy;

        // The record holding this array, or null. Null finds a free one.
        private Loan? Find(T[]? array)
        {
            Loan? loan = _loans;
            while (loan != null && loan.Array != array) loan = loan.Next;
            return loan;
        }

        private T[] Lend(int length)
        {
            // An allocation can throw: outside the lock, and holding nothing.
            var held = new HeldBuffer<T>(length, CollectionHome.Here());
            T[] array = held.Items;
            Lock();
            Loan? loan = Find(null);
            if (loan != null) loan.Array = array;
            Volatile.Write(ref _busy, 0);
            if (loan != null) return held.Release();
            using (_home.Enter()) loan = new Loan { Array = array };
            held.Release();
            Lock();
            loan.Next = _loans;
            _loans = loan;
            Volatile.Write(ref _busy, 0);
            return array;
        }

        private void Drop(T[] array)
        {
            Lock();
            Loan? loan = Find(array);
            if (loan != null) loan.Array = null;
            Volatile.Write(ref _busy, 0);
            if (loan != null) System.Runtime.ObjectAllocator.FreeFromHeap(array);
        }

        private void Lock()
        {
            while (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) { }
        }
        internal Pool(int maximum, int width)
        {
            if (maximum <= 0 || width <= 0) throw new ArgumentOutOfRangeException();
            int buckets = 1;
            while (buckets < 27 && (16 << (buckets - 1)) < maximum) buckets++;
            _width = width;
            _slots = new Slot[checked(buckets * width)];
        }

        private int Bucket(int length, out int size)
        {
            size = 16;
            int start = 0;
            while (size < length && start < _slots.Length)
            {
                start += _width;
                if (start < _slots.Length) size <<= 1;
            }
            return start;
        }

        public override T[] Rent(int minimumLength)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(minimumLength);
            if (minimumLength == 0) return Array.Empty<T>();
            // In an arena, use its own bulk reclamation. No cross-scope reuse.
            if (!CollectionHome.Here().IsHeap) return new T[minimumLength];
            int start = Bucket(minimumLength, out int size);
            if (start == _slots.Length) return Lend(minimumLength);
            for (int i = start; i < start + _width; i++)
            {
                ref Slot slot = ref _slots[i];
                if (Interlocked.CompareExchange(ref slot.Busy, 1, 0) != 0) continue;
                if (slot.Array != null) return slot.Array;
                // Give the slot back before allocating, which can throw.
                Volatile.Write(ref slot.Busy, 0);
                var array = new T[size];
                if (Interlocked.CompareExchange(ref slot.Busy, 1, 0) == 0)
                {
                    if (slot.Array == null) slot.Array = array;
                    else
                    {
                        System.Runtime.ObjectAllocator.FreeFromHeap(array);
                        array = slot.Array;
                    }
                    return array;
                }
                System.Runtime.ObjectAllocator.FreeFromHeap(array);
            }
            return Lend(size);
        }

        public override void Return(T[] array, bool clearArray = false)
        {
            if (array == null) throw new ArgumentNullException(nameof(array));
            // References are always cleared, unlike in .NET: they may point into
            // an arena that is gone when the array is rented again.
            if (clearArray || RuntimeHelpers.IsReferenceOrContainsReferences<T>())
                Array.Clear(array);
            int start = Bucket(array.Length, out _);
            if (start == _slots.Length)
            {
                Drop(array);
                return;
            }
            for (int i = start; i < start + _width; i++)
            {
                ref Slot slot = ref _slots[i];
                if (slot.Array != array) continue;
                Interlocked.Exchange(ref slot.Busy, 0);
                return;
            }
            Drop(array);
        }
    }
}
