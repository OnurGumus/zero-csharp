using System;
using System.Runtime.CompilerServices;

// Shared by ArenaList<T> and scripts/prove/specs/List.cs.
internal static class ListStorage
{
    // A live list has 0 <= count <= capacity. Check free slots without
    // adding length to count until the sum is known to fit.
    internal static bool IsFull(int count, int capacity) => count == capacity;

    internal static bool HasRoom(int count, int capacity, int length)
        => length <= capacity - count;

    // Called only when the current buffer is too small. On count overflow
    // return -1, which Arena.TryArrayBytes rejects before any allocation.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int GrowthCapacity(int count, int capacity, int length)
    {
        if (length > int.MaxValue - count)
            return -1;
        int next = count + length;
        int doubled = capacity > int.MaxValue / 2 ? int.MaxValue : capacity * 2;
        return next > doubled ? next : doubled;
    }

    internal static bool InRange(int index, int count) => (uint)index < (uint)count;

    // The source spans only the live items, excluding spare capacity.
    internal static void Copy<T>(ReadOnlySpan<T> source, Span<T> destination)
        where T : unmanaged
        => source.CopyTo(destination);
}
