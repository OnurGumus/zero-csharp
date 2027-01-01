namespace System;

internal static class CollectionBounds
{
    internal static bool Fits(int count, int start, int length) =>
        (uint)start <= (uint)count && (uint)length <= (uint)(count - start);

    // A miss encodes the insertion position as its bitwise complement.
    internal static int OffsetRank(int offset, int rank) =>
        rank < 0 ? rank - offset : rank + offset;

    // A hit is included at the start and skipped at the exclusive end.
    internal static int SetBoundary(int rank, bool after) =>
        rank < 0 ? ~rank : after ? rank + 1 : rank;

    internal static int ReverseRank(int count, int position) => count - 1 - position;

    // Keep at least one empty slot so a failed linear probe terminates.
    internal static int FrozenSize(int capacity) => capacity == 0 ? 0 :
        capacity > (int.MaxValue - 1) / 3 * 2 ? int.MaxValue : capacity + capacity / 2 + 1;

    internal static int NextFrozenSlot(int position, int length) =>
        position == length - 1 ? 0 : position + 1;

    // Check for a child before multiplying. Even an almost full Int32
    // index space can have leaves whose index times four would overflow.
    internal static int FirstChild(int index, int count) =>
        index <= ((count - 2) >> 2) ? 4 * index + 1 : -1;
}
