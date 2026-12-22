#nullable enable annotations
using System.Runtime;

namespace System.Collections.Generic
{
    // An array a collection fills while it runs the caller's code: a comparer,
    // a lambda, the sequence it reads. If that throws, the innermost Catch.Run
    // mark frees the array (Runtime/HeldMemory.cs). End with Free or Release.
    internal struct HeldBuffer<T>
    {
        internal T[] Items;
        internal int Count;     // of Items, added with Add and AddRange
        private readonly CollectionHome _home;
        private nint _hold;

        internal HeldBuffer(int length, CollectionHome home)
        {
            _home = home;
            _hold = 0;
            Count = 0;
            Items = Array.Empty<T>();
            if (length != 0) Take(CollectionMemory.NewArray<T>(length, home));
        }

        // Holds an array that something else made in home, and Release gives back.
        internal HeldBuffer(T[] items, CollectionHome home)
        {
            _home = home;
            _hold = 0;
            Count = 0;
            Items = items;
            if (items.Length != 0) Take(items);
        }

        private void Take(T[] items)
        {
            Items = items;
            if (_home.IsHeap) _hold = HeldMemory.Hold(items);
        }

        // The items of a sequence.
        internal static HeldBuffer<T> Read(IEnumerable<T> items, CollectionHome home)
        {
            var buffer = new HeldBuffer<T>(0, home);
            buffer.AddRange(items);
            return buffer;
        }

        internal void Add(T item)
        {
            if (Count == Items.Length) Reserve(Math.Max(8, checked(Count + 1)));
            Items[Count++] = item;
        }

        internal void AddRange(IEnumerable<T> items)
        {
            if (items is ICollection<T> known)
            {
                int count = known.Count;
                if (count == 0) return;
                if (count > Items.Length - Count) Reserve(checked(Count + count));
                known.CopyTo(Items, Count);
                Count += count;
            }
            else foreach (T item in items) Add(item);
        }

        // An array of at least length items: exactly that many the first
        // time, and then at least twice as many as before.
        private void Reserve(int length)
        {
            int room = Items.Length > int.MaxValue / 2 ? length : Math.Max(length, Items.Length * 2);
            var larger = new HeldBuffer<T>(room, _home) { Count = Count };
            Used.CopyTo(larger.Items);
            Free();
            this = larger;
        }

        internal readonly ReadOnlySpan<T> Used => new(Items, 0, Count);

        // The array is the caller's now.
        internal T[] Release()
        {
            HeldMemory.Release(_hold);
            _hold = 0;
            return Items;
        }

        internal void Free()
        {
            Release();
            if (Items.Length != 0) CollectionMemory.Free(Items, _home);
        }
    }
}
