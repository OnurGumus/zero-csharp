static class StrBuilderSpecs
{
    const int Limit = int.MaxValue / 2;

    [Prove, NoAlloc]
    static bool BuilderInitialCapacity(int requested)
    {
        int capacity = StrBounds.InitialCapacity(requested);
        if (requested > Limit)
            return capacity == -1;
        return capacity == (requested < 16 ? 16 : requested);
    }

    [Prove, NoAlloc]
    static bool BuilderObjectSize(int length, int capacity)
    {
        Prove.Assume(0 <= length && length <= capacity && capacity <= Limit);
        ulong header = (ulong)sizeof(nint) + sizeof(int);
        ulong bytes = (ulong)StrBounds.ObjectSize(capacity);
        // The .NET path reserves an additional word before the object.
        return bytes == header + 2UL * ((ulong)capacity + 1)
            && header + 2UL * (ulong)length + 2 <= bytes
            && bytes + (ulong)sizeof(nint) <= (ulong)~(nuint)0;
    }

    [Prove, NoAlloc]
    static bool BuilderAppend(int length, int capacity, int extra)
    {
        Prove.Assume(0 <= length && length <= capacity && capacity <= Limit && extra >= 0);
        long needed = (long)length + extra;
        if (StrBounds.HasRoom(length, capacity, extra))
            return length + extra == needed && needed <= capacity;
        int target = StrBounds.AppendCapacity(length, capacity, extra);
        if (needed > Limit)
            return target == -1;
        long doubled = 2L * capacity;
        return needed > capacity && needed <= target && target <= Limit
            && target == (doubled <= Limit && doubled >= needed ? doubled : needed);
    }

    [Prove, NoAlloc]
    static bool BuilderEditCapacity(int capacity, int needed)
    {
        Prove.Assume(0 <= capacity && capacity <= Limit && 0 <= needed && needed <= Limit);
        int target = StrBounds.EditCapacity(capacity, needed);
        if (needed <= capacity)
            return target == capacity;
        long doubled = 2L * capacity;
        long expected = doubled > Limit ? Limit : doubled;
        return target >= needed && target <= Limit && target == (needed > expected ? needed : expected);
    }

    [Prove, NoAlloc]
    static bool BuilderRange(int length, int start, int count)
    {
        Prove.Assume(0 <= length && length <= Limit);
        return StrBounds.ValidRange(length, start, count) ==
            (start >= 0 && count >= 0 && (long)start + count <= length);
    }

    [Prove, NoAlloc]
    static bool BuilderSplice(int length, int start, int removed, int inserted)
    {
        Prove.Assume(0 <= length && length <= Limit && inserted >= 0);
        Prove.Assume(StrBounds.ValidRange(length, start, removed));
        int result = StrBounds.EditLength(length, 1, removed, inserted);
        long exact = (long)length - removed + inserted;
        if (exact > Limit)
            return result == -1;
        int tail = length - start - removed;
        return result == exact && tail >= 0 && start + removed + tail == length
            && start + inserted + tail == result;
    }

    [Prove, NoAlloc]
    static bool BuilderReplace(int length, int matches, int removed, int inserted)
    {
        Prove.Assume(0 <= length && length <= Limit && matches > 0 && removed > 0 && inserted >= 0);
        // Widen before subtraction to check the implementation's int delta.
        int delta = inserted - removed;
        if (delta != (long)inserted - removed)
            return false;
        long exact = length + (long)matches * delta;
        int result = StrBounds.EditLength(length, matches, removed, inserted);
        return exact < 0 || exact > Limit ? result == -1 : result == exact;
    }
}
