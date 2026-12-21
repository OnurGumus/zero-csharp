using System;

static class ConcurrencySpecs
{
    [Prove, NoAlloc]
    static bool StackRangeBounds(int length, int start, int count)
    {
        Prove.Assume(start >= 0 && count >= 0 && (long)start + count <= length);
        int end = WorkBounds.RangeEnd(length, start, count);
        return end == (long)start + count && end <= length && end - start == count;
    }

    [MustThrow(typeof(ArgumentOutOfRangeException))]
    static void StackRangeInvalidIndex(int length, int start, int count)
    {
        Prove.Assume(length >= 0 && (start < 0 || start > length || count < 0));
        _ = WorkBounds.RangeEnd(length, start, count);
    }

    [MustThrow(typeof(ArgumentException))]
    static void StackRangeTooLong(int length, int start, int count)
    {
        Prove.Assume(start >= 0 && start <= length && (long)start + count > length);
        _ = WorkBounds.RangeEnd(length, start, count);
    }

    [Prove, NoAlloc]
    static bool ChannelSlot(int head, int count, int capacity)
    {
        Prove.Assume(head >= 0 && head < capacity && count >= 0 && count < capacity);
        int slot = WorkBounds.Slot(head, count, capacity);
        long exact = (long)head + count;
        return slot >= 0 && slot < capacity
            && slot == (exact < capacity ? exact : exact - capacity)
            && (slot == head) == (count == 0);
    }

    // Popping the oldest value preserves the physical slot of every survivor.
    [Prove, NoAlloc]
    static bool ChannelPop(int head, int offset, int capacity)
    {
        Prove.Assume(head >= 0 && head < capacity && offset > 0 && offset < capacity);
        int next = WorkBounds.Next(head, capacity);
        return next >= 0 && next < capacity &&
            WorkBounds.Slot(next, offset - 1, capacity) == WorkBounds.Slot(head, offset, capacity);
    }

    [Prove, NoAlloc]
    static bool ParallelClaim(int start, int chunk, int end)
    {
        Prove.Assume(start < end && chunk > 0);
        int stop = WorkBounds.Stop(start, chunk, end);
        long length = (long)stop - start;
        return start < stop && stop <= end && length <= chunk && (stop == end || length == chunk);
    }
}

static class TemporarySpecs
{
    [Prove, NoAlloc]
    static bool TemporaryJoin(bool closed, bool canceled, bool haveError,
        bool previousCancellation, bool childCancellation)
    {
        bool start = TemporaryOutcome.CanStart(closed, canceled);
        bool replace = TemporaryOutcome.Replace(haveError, previousCancellation, childCancellation);
        bool cancellation = replace ? childCancellation : previousCancellation;
        return (start == !(closed || canceled)) &&
            (cancellation == (childCancellation && (!haveError || previousCancellation))) &&
            (!haveError || previousCancellation || !replace);
    }
}
