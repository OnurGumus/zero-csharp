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
        private readonly CollectionHome _home;
        private nint _hold;

        internal HeldBuffer(int length, CollectionHome home)
        {
            _home = home;
            _hold = 0;
            Items = Array.Empty<T>();
            if (length != 0) Take(CollectionMemory.NewArray<T>(length, home));
        }

        // Holds an array that something else made in home, and Release gives back.
        internal HeldBuffer(T[] items, CollectionHome home)
        {
            _home = home;
            _hold = 0;
            Items = items;
            if (items.Length != 0) Take(items);
        }

        private void Take(T[] items)
        {
            Items = items;
            if (_home.IsHeap) _hold = HeldMemory.Hold(items);
        }

        // Room for one more item than count, keeping those there are.
        internal void Reserve(int count)
        {
            if (count < Items.Length) return;
            var larger = new HeldBuffer<T>(Math.Max(8, count <= int.MaxValue / 2 ? count * 2 : int.MaxValue), _home);
            new ReadOnlySpan<T>(Items).CopyTo(larger.Items);
            Free();
            this = larger;
        }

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
