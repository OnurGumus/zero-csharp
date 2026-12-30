using System;
using System.Threading;
using System.Runtime.CompilerServices;

// Shared by ArenaList<T> and scripts/prove/specs/List.cs.
internal static class ListStorage
{
    // Busy is zero, an even thread identity, or 2 * setters - 1.
    // Only the plain element store holds this claim: it cannot call
    // user code or throw, so there is no claim to unwind on a throw.
    internal static nint NextSetter(nint seen) =>
        seen == 0 ? 1 : (seen & 1) != 0 ? seen + 2 : 0;

    internal static bool TryClaimElement(ref nint busy)
    {
        nint seen = Volatile.Read(ref busy);
        while (true)
        {
            nint next = NextSetter(seen);
            if (next == 0) return false;
            nint old = Interlocked.CompareExchange(ref busy, next, seen);
            if (old == seen) return true;
            seen = old;
        }
    }

    internal static void ReleaseElement(ref nint busy)
    {
        nint seen = Volatile.Read(ref busy);
        while (true)
        {
            nint next = seen == 1 ? 0 : seen - 2;
            nint old = Interlocked.CompareExchange(ref busy, next, seen);
            if (old == seen) return;
            seen = old;
        }
    }

    // Check after all chunks finish. For queues the second value is the
    // head offset, for lists it is the capacity of the backing buffer.
    internal static void CheckUnchanged(int count, int position, int newCount, int newPosition)
    {
        if (count != newCount || position != newPosition)
            throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
    }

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
