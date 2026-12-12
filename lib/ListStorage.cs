using System;

// Shared by ArenaList<T> and scripts/prove/specs/List.cs.
internal static class ListStorage
{
    // The caller supplies a live list and a nonnegative item count. Return
    // the current capacity if there is room, or -1 if Count cannot represent
    // the result. Only commit next after growth and the write succeed.
    internal static int AppendCapacity(int count, int capacity, int length, out int next)
    {
        if (length > int.MaxValue - count)
        {
            next = count;
            return -1;
        }
        next = count + length;
        if (next <= capacity)
            return capacity;

        int doubled = capacity > int.MaxValue / 2 ? int.MaxValue : capacity * 2;
        return next > doubled ? next : doubled;
    }

    internal static bool InRange(int index, int count) => (uint)index < (uint)count;

    internal static void Copy<T>(ReadOnlySpan<T> source, Span<T> destination, int count)
        where T : unmanaged
        => source.Slice(0, count).CopyTo(destination);
}
