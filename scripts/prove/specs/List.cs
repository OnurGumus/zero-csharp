using System;

static class ListSpecs
{
    [MustThrow(typeof(InvalidOperationException))]
    static void ParallelRejectsChange(int count, int position, int newCount, int newPosition)
    {
        Prove.Assume(count != newCount || position != newPosition);
        ListStorage.CheckUnchanged(count, position, newCount, newPosition);
    }

    [Prove, NoAlloc]
    static bool ParallelAcceptsUnchanged(int count, int position)
    {
        ListStorage.CheckUnchanged(count, position, count, position);
        return true;
    }

    [Prove, NoAlloc]
    static bool ListAppendCapacity(int count, int capacity, int length)
    {
        Prove.Assume(count >= 0 && count <= capacity && length >= 0);
        long total = (long)count + length;
        if (ListStorage.HasRoom(count, capacity, length))
            return total <= capacity && count + length == total;
        if (total <= capacity)
            return false;

        int target = ListStorage.GrowthCapacity(count, capacity, length);
        if (total > int.MaxValue)
            return target == -1;

        long expected = 2L * capacity;
        if (expected > int.MaxValue)
            expected = int.MaxValue;
        return target >= total && target == (total > expected ? total : expected);
    }

    [Prove, NoAlloc]
    static bool ListAddIndex(int count, int capacity)
    {
        Prove.Assume(count >= 0 && count <= capacity);
        bool fits = !ListStorage.IsFull(count, capacity);
        int target = fits ? capacity : ListStorage.GrowthCapacity(count, capacity, 1);
        if (count == int.MaxValue)
            return target == -1;
        return fits == (count < capacity) && ListStorage.InRange(count, target)
            && count + 1 <= target;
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
        Prove.Assume(!ListStorage.HasRoom(count, capacity, length));
        int target = ListStorage.GrowthCapacity(count, capacity, length);
        bool ok = Arena.TryArrayBytes(target, elementSize, out nuint bytes);
        if ((long)count + length > int.MaxValue)
            return !ok;
        ulong exact = (ulong)(uint)target * elementSize;
        return count + length <= target && ok == (exact <= (ulong)~(nuint)0)
            && (!ok || (ulong)bytes == exact);
    }

    [Prove, NoAlloc, SeparateInputs]
    static bool ListCopy(ReadOnlySpan<int> source, Span<int> destination, int index)
    {
        Prove.Assume(source.Length <= destination.Length);
        Prove.Assume(index >= 0 && index < destination.Length);
        int expected = index < source.Length ? source[index] : destination[index];
        ListStorage.Copy(source, destination);
        return destination[index] == expected;
    }
}
