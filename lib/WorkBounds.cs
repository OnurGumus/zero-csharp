using System;

// Shared with scripts/prove/specs/Concurrency.cs. Both counters can reach
// int.MaxValue even though the resulting index must stay in range.
internal static class WorkBounds
{
    // Validate a stack batch before taking the lock or removing any items.
    internal static int RangeEnd(int length, int startIndex, int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if ((uint)startIndex > (uint)length) throw new ArgumentOutOfRangeException(nameof(startIndex));
        if (count > length - startIndex) throw new ArgumentException();
        return startIndex + count;
    }

    // The slot at offset from head, with head and offset in [0, capacity).
    internal static int Slot(int head, int offset, int capacity)
    {
        int remaining = capacity - head;
        return offset < remaining ? head + offset : offset - remaining;
    }

    internal static int Next(int head, int capacity) => head + 1 == capacity ? 0 : head + 1;

    // The exclusive end of a worker's claim, even for a range spanning zero.
    internal static int Stop(int start, int chunk, int end)
    {
        long stop = (long)start + chunk;
        return stop < end ? (int)stop : end;
    }
}
