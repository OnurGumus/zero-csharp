namespace ZeroScript;

// These checks run before the corresponding arithmetic. A checked overflow
// would terminate a zero-mode host. See dotnet/Script.Proofs.
internal static class Bounds
{
    // Return the new cursor, or -1 without consuming anything.
    internal static int Reserve(int used, int count, int limit)
    {
        if (used < 0 || count < 0 || used > limit || count > limit - used)
            return -1;
        return used + count;
    }

    // Both the current and the next frame need a complete row of locals.
    internal static int NextFrame(int current, int slots, int capacity)
    {
        if (slots <= 0 || slots > capacity) return -1;
        return Reserve(current, slots, capacity - slots);
    }

    internal static bool CanCall(int depth, int limit, int capacity)
        => depth >= 0 && depth < limit && limit <= capacity;

    internal static bool Permitted(uint required, uint granted)
        => (required & granted) == required;

    internal static int Slice(int remaining, int requested)
    {
        if (remaining <= 0 || requested <= 0)
            return 0;
        return requested < remaining ? requested : remaining;
    }

    // The array header at start holds its length, followed by its elements.
    internal static int Element(int start, int length, int index, int used)
    {
        if (start < 0 || start >= used || index < 0 || index >= length ||
            length > used - start - 1)
            return -1;
        return start + 1 + index;
    }
}
