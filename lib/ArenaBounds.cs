// Allocation arithmetic shared with scripts/prove/specs/Arena.cs.
// These helpers compare addresses without reading the memory they name.
public partial struct Arena
{
    // The core library's nuint has no MaxValue.
    static nuint MaxSize => ~(nuint)0;

    // .NET borrowed handles occupy the two low bits that are clear
    // in a state address. Never truncate a sequence number on overflow.
    static nuint BorrowHandle(ulong sequence) =>
        sequence > (MaxSize >> 2) ? 0 : ((nuint)sequence << 2) | 3;

    static bool IsBorrowHandle(nuint handle) => (handle & 3) == 3;

    static bool ValidAlign(nuint align)
        => align != 0 && (align & (align - 1)) == 0;

    static byte* AlignUp(byte* p, nuint align)
        => (byte*)(((nuint)p + (align - 1)) & ~(align - 1));

    // AlignUp can wrap below the cursor before we compare with the end.
    static bool Fits(byte* cursor, byte* start, byte* end, nuint size)
        => start >= cursor && start <= end && size <= (nuint)(end - start);

    static bool TryPaddedSize(nuint size, nuint align, out nuint needed)
    {
        needed = 0;
        if (size > MaxSize - align)
            return false;
        needed = size + align - 1;
        return true;
    }

    // A guarded block ends on a page boundary. When align divides
    // the page size, its last whole alignment unit ends there too.
    static nuint GuardedBlockSize(nuint padded, nuint align)
        => padded & ~(align - 1);

    static bool TryBlockBytes(nuint size, nuint header, nuint capacity, nuint limit, out nuint bytes)
    {
        bytes = 0;
        if (size > MaxSize - header || size > (limit == 0 ? MaxSize : limit) - capacity)
            return false;
        bytes = header + size;
        return true;
    }

    internal static bool TryArrayBytes(int count, uint elementSize, out nuint bytes)
    {
        // The product of two 32-bit values fits in 64 bits, even on a
        // 32-bit target. Reject any loss when narrowing to a native size.
        ulong total = (ulong)(uint)count * elementSize;
        bytes = (nuint)total;
        return count >= 0 && (ulong)bytes == total;
    }

    static bool CanExtend(byte* allocation, nuint oldSize, nuint newSize,
        byte* start, byte* cursor, byte* end)
        => allocation != null && newSize >= oldSize &&
           allocation >= start && allocation <= cursor && allocation + oldSize == cursor &&
           newSize <= (nuint)(end - allocation);
}
