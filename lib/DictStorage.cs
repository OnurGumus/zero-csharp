using System.Runtime.CompilerServices;

// Dict and StrDict store one-based bucket heads and zero-based entry links.
// A zeroed bucket is empty. An active entry's chain ends at -1.
internal static class DictStorage
{
    internal const int MaxCapacity = 1 << 30;

    internal static int InitialCapacity(int requested)
    {
        if (requested > MaxCapacity)
            return 0;
        int capacity = 8;
        while (capacity < requested)
            capacity *= 2;
        return capacity;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Grow(int capacity)
        => capacity >= MaxCapacity ? 0 : capacity * 2;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Bucket(uint hash, int capacity) => (int)hash & (capacity - 1);

    internal static int Head(int bucket) => bucket - 1;

    // Insert and rehash both push an entry in front of the current chain.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Prepend(ref int bucket, int index)
    {
        int next = Head(bucket);
        bucket = index + 1;
        return next;
    }

    // The link to the removed entry is either a bucket or the previous Next.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Unlink(ref int link, bool atHead, int successor)
        => link = atHead ? successor + 1 : successor;

    // This encoding is its own inverse. Free links are always <= -2.
    internal static int FreeLink(int index) => -3 - index;
}
