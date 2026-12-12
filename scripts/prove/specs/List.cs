using System;

static class ListSpecs
{
    [Prove, NoAlloc]
    static bool ListAppendCapacity(int count, int capacity, int length)
    {
        Prove.Assume(count >= 0 && count <= capacity && length >= 0);
        int target = ListStorage.AppendCapacity(count, capacity, length, out int next);
        long total = (long)count + length;
        if (total > int.MaxValue)
            return target == -1 && next == count;
        if (next != total || next < count || next > target)
            return false;
        if (total <= capacity)
            return target == capacity;

        long expected = 2L * capacity;
        if (expected > int.MaxValue)
            expected = int.MaxValue;
        return target > capacity && target == (total > expected ? total : expected);
    }

    [Prove, NoAlloc]
    static bool ListAddIndex(int count, int capacity)
    {
        Prove.Assume(count >= 0 && count <= capacity);
        int target = ListStorage.AppendCapacity(count, capacity, 1, out int next);
        if (count == int.MaxValue)
            return target == -1 && next == count;
        return next == count + 1 && ListStorage.InRange(count, target)
            && (target == capacity) == (count < capacity);
    }

    [Prove, NoAlloc]
    static bool ListIndex(int index, int count, int capacity)
    {
        Prove.Assume(count >= 0 && count <= capacity);
        bool valid = ListStorage.InRange(index, count);
        return valid == (index >= 0 && index < count) && (!valid || index < capacity);
    }

    [Prove, NoAlloc]
    static bool ListGrowthBytes(int count, int capacity, int length, uint elementSize)
    {
        Prove.Assume(count >= 0 && count <= capacity && length >= 0 && elementSize > 0);
        int target = ListStorage.AppendCapacity(count, capacity, length, out int next);
        if (target <= capacity)
            return true;
        ulong exact = (ulong)(uint)target * elementSize;
        if (!Arena.TryArrayBytes(target, elementSize, out nuint bytes))
            return exact > (ulong)~(nuint)0;
        return next <= target && (ulong)bytes == exact && exact <= (ulong)~(nuint)0;
    }

    [Prove, NoAlloc, SeparateInputs]
    static bool ListCopy(ReadOnlySpan<int> source, Span<int> destination, int count, int index)
    {
        Prove.Assume(count >= 0 && count <= source.Length && count <= destination.Length);
        Prove.Assume(index >= 0 && index < destination.Length);
        int expected = index < count ? source[index] : destination[index];
        ListStorage.Copy(source, destination, count);
        return destination[index] == expected;
    }
}
