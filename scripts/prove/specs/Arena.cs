// Compiled with lib/ArenaBounds.cs. Addresses are symbolic native integers.
// The allocator supplies a live, contiguous block and a cursor inside it.
public partial struct Arena
{
    [Prove, NoAlloc]
    static bool ArenaBorrowHandle(ulong sequence, nuint address)
    {
        // Aligned states and poisoned headers must never resolve as loans.
        if (address % 4 == 0 && IsBorrowHandle(address)) return false;
        if (IsBorrowHandle(unchecked((nuint)0xDDDDDDDDDDDDDDDDUL))) return false;
        nuint handle = BorrowHandle(sequence);
        if (sequence > (ulong)MaxSize / 4) return handle == 0;
        // Recovering the original sequence also rules out collisions.
        return handle != 0 && IsBorrowHandle(handle) && (ulong)handle / 4 == sequence;
    }

    [Prove, NoAlloc]
    static bool ArenaAlignment(nuint cursor, nuint align)
    {
        // A power of two is its own lowest set bit.
        bool powerOfTwo = align != 0 && (align & (0 - align)) == align;
        if (ValidAlign(align) != powerOfTwo)
            return false;
        if (!powerOfTwo || cursor > MaxSize - (align - 1))
            return true;
        nuint p = (nuint)AlignUp((byte*)cursor, align);
        return p >= cursor && p - cursor < align && (p & (align - 1)) == 0;
    }

    [Prove, NoAlloc]
    static bool ArenaBlockFits(nuint cursor, nuint end, nuint size, nuint align)
    {
        Prove.Assume(cursor <= end && ValidAlign(align));
        byte* p = AlignUp((byte*)cursor, align);
        nuint start = (nuint)p;
        nuint next = start + size;
        bool fits = Fits((byte*)cursor, p, (byte*)end, size);
        // Even near the address limit, only the first aligned address can be accepted.
        if (fits && ((start & (align - 1)) != 0 || start - cursor >= align))
            return false;
        return fits == (start >= cursor && next >= start && next <= end);
    }

    [Prove, NoAlloc]
    static bool ArenaFreshBlock(nuint cursor, nuint capacity, nuint size, nuint align)
    {
        Prove.Assume(ValidAlign(align) && capacity <= MaxSize - cursor);
        if (!TryPaddedSize(size, align, out nuint needed))
            return size + align < size;
        if (needed < size || needed - size != align - 1)
            return false;
        if (capacity < needed)
            return true;
        byte* p = AlignUp((byte*)cursor, align);
        return Fits((byte*)cursor, p, (byte*)(cursor + capacity), size);
    }

    [Prove, NoAlloc]
    static bool ArenaGuardedBlock(nuint end, nuint capacity, nuint size, nuint align)
    {
        Prove.Assume(ValidAlign(align) && (end & (align - 1)) == 0 && capacity <= end);
        if (!TryPaddedSize(size, align, out nuint padded))
            return true;
        nuint needed = GuardedBlockSize(padded, align);
        byte* start = (byte*)(end - capacity);
        return needed >= size && needed - size < align &&
            (capacity >= needed) == Fits(start, AlignUp(start, align), (byte*)end, size);
    }

    [Prove, NoAlloc]
    static bool ArenaBlockBytes(nuint size, nuint header, nuint capacity, nuint limit)
    {
        Prove.Assume(limit == 0 || capacity <= limit);
        bool ok = TryBlockBytes(size, header, capacity, limit, out nuint bytes);
        nuint next = capacity + size;
        bool fits = size + header >= size && next >= capacity && (limit == 0 || next <= limit);
        return ok == fits && (!ok || bytes == size + header);
    }

    [Prove, NoAlloc]
    static bool ArenaArrayBytes(int count, uint elementSize)
    {
        Prove.Assume(elementSize > 0);
        bool ok = TryArrayBytes(count, elementSize, out nuint bytes);
        ulong exact = (ulong)(uint)count * elementSize;
        return ok == (count >= 0 && exact <= (ulong)MaxSize) && (!ok || (ulong)bytes == exact);
    }

    [Prove, NoAlloc]
    static bool ArenaExtend(nuint allocation, nuint oldSize, nuint newSize,
        nuint start, nuint cursor, nuint end)
    {
        Prove.Assume(start <= cursor && cursor <= end);
        nuint next = allocation + newSize;
        return CanExtend((byte*)allocation, oldSize, newSize, (byte*)start, (byte*)cursor, (byte*)end) ==
            (allocation != 0 && start <= allocation && allocation <= cursor && allocation + oldSize == cursor &&
             newSize >= oldSize && next >= cursor && next <= end);
    }

    // Negative control. Alignment alone can wrap below the cursor.
    [ProveFails("returns false")]
    static bool ArenaUncheckedAlignment(nuint cursor)
        => (nuint)AlignUp((byte*)cursor, 16) >= cursor;
}
