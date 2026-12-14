using System.Diagnostics.Contracts;

namespace System.IO.Pipelines;

internal static class PipeBounds
{
    // Validate before adding. A wrapped cursor could publish unwritten bytes.
    [Pure, NoAlloc, NoLock]
    internal static int WrittenEnd(int used, int count, int capacity)
    {
        Contract.Requires(used >= 0 && used <= capacity);
        Contract.Ensures(Contract.Result<int>() ==
            (count >= 0 && (long)used + count <= capacity ? used + count : -1));
        return (uint)count <= (uint)(capacity - used) ? used + count : -1;
    }

    // All offsets are relative to the beginning of the outstanding read.
    // Newly flushed bytes may have arrived since that snapshot.
    [Pure, NoAlloc, NoLock]
    internal static bool ValidAdvance(long consumed, long examined, long previous, long snapshot)
    {
        Contract.Requires(previous >= 0 && previous <= snapshot);
        Contract.Ensures(Contract.Result<bool>() == (0 <= consumed && consumed <= examined &&
            previous <= examined && examined <= snapshot));
        return consumed >= 0 && examined >= consumed && examined >= previous && examined <= snapshot;
    }

    internal const int Reader = 1;
    internal const int Writer = 2;

    // A reader can hold a snapshot while a writer owns the tail's free
    // space. Returning either lease must leave the other one intact.
    [Pure, NoAlloc, NoLock]
    internal static int Lease(int owners, int side, bool acquire)
    {
        Contract.Requires((uint)owners <= 3 && (side == Reader || side == Writer));
        Contract.Ensures((uint)Contract.Result<int>() <= 3);
        Contract.Ensures((Contract.Result<int>() & side) == (acquire ? side : 0));
        Contract.Ensures((Contract.Result<int>() & (3 - side)) == (owners & (3 - side)));
        return acquire ? owners | side : owners & ~side;
    }

    // After advancing a reader, only the tail might still be reserved.
    [Pure, NoAlloc, NoLock]
    internal static bool CanRecycle(int owners, bool tail, int start, int end, long take)
    {
        Contract.Requires((uint)owners <= 3 && start >= 0 && start <= end && take >= 0);
        Contract.Ensures(Contract.Result<bool>() == ((owners & Reader) == 0 &&
            (!tail || (owners & Writer) == 0) && take >= end - start));
        return (owners & Reader) == 0 && (!tail || (owners & Writer) == 0) && take >= end - start;
    }
}
