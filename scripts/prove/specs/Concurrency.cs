using System;
using System.Threading;

static class ConcurrencySpecs
{
    // The list's exclusive claim is a CAS from zero to an even thread
    // identity. Keep both claims held until we can inspect the outcome.
    sealed class ListClaims
    {
        public nint Busy;
        // The checker cannot pass a shared field by ref to a worker
        // helper. Inline the CAS loop, using the same state transition.
        public int Set()
        {
            nint seen = Volatile.Read(ref Busy);
            while (true)
            {
                nint next = ListStorage.NextSetter(seen);
                if (next == 0) return 0;
                nint old = Interlocked.CompareExchange(ref Busy, next, seen);
                if (old == seen) return 1;
                seen = old;
            }
        }
        public int Add() => Interlocked.CompareExchange(ref Busy, 2, 0) == 0 ? 1 : 0;
    }

    [ConcurrentProve]
    static bool ParallelSetClaims()
    {
        var list = new ListClaims();
        var (a, b) = Prove.Concurrent(list.Set, list.Set);
        return a == 1 && b == 1 && list.Busy == 3;
    }

    [ConcurrentProve]
    static bool SetExcludesGrowth()
    {
        var list = new ListClaims();
        var (set, add) = Prove.Concurrent(list.Set, list.Add);
        return set == 1 && add == 0 && list.Busy == 1 ||
               set == 0 && add == 1 && list.Busy == 2;
    }

    // Model reference identity with integer snapshot IDs. Zero means no
    // snapshot yet. The concurrency checker models Interlocked on int fields.
    sealed class Publication
    {
        public int Id;

        public int First() => Interlocked.CompareExchange(ref Id, 1, 0);
        public int Second() => Interlocked.CompareExchange(ref Id, 2, 0);

        public int Advance()
        {
            int before = Interlocked.CompareExchange(ref Id, 0, 0);
            int observed = Interlocked.CompareExchange(ref Id, before + 1, before);
            if (observed == before) return before + 1;
            // Each of two writers publishes once. Only the other writer
            // could have changed Id, so one retry covers every schedule.
            int next = observed + 1;
            return Interlocked.CompareExchange(ref Id, next, observed) == observed ? next : -1;
        }
    }

    [ConcurrentProve]
    static bool ImmutableInitializeOnce()
    {
        var location = new Publication();
        var (a, b) = Prove.Concurrent(location.First, location.Second);
        return (a == 0 && b == 1 && location.Id == 1)
            || (b == 0 && a == 2 && location.Id == 2);
    }

    [ConcurrentProve]
    static bool ImmutableUpdateRetry()
    {
        var location = new Publication();
        var (a, b) = Prove.Concurrent(location.Advance, location.Advance);
        return location.Id == 2 && ((a == 1 && b == 2) || (a == 2 && b == 1));
    }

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
