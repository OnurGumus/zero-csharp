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

    // Include the length header. Check the string cap independently of
    // the space remaining in the shared array and string heap.
    internal static int StringEnd(int used, int left, int right, int cap, int limit)
    {
        int length = Reserve(left, right, cap);
        return Reserve(Reserve(used, 1, limit), length, limit);
    }

    // Called only after StringEnd successfully reserved the complete row.
    internal static int StringStart(int end, int length) => end - length - 1;

    // An older reference stays put. A local row moves to the checkpoint.
    // Neither kind may straddle the boundary of the scope.
    internal static int PromotionEnd(int mark, int start, int length, int used)
    {
        if (mark < 0 || mark > used) return -1;
        int limit = start < mark ? mark : used;
        if (start < 0 || start >= limit || length < 0 || length >= limit - start)
            return -1;
        return start < mark ? mark : mark + 1 + length;
    }

    // Field readers and input copies cannot be split across Step calls.
    internal static int AfterCharge(int remaining, int cost)
        => cost > 0 && cost <= remaining ? remaining - cost : -1;

    // Replace the arguments with one result. A zero-argument call needs
    // a free slot even though it does not consume an operand.
    internal static int CallResultSlot(int height, int arity, int limit)
    {
        if (arity < 0 || height < arity || height > limit) return -1;
        int first = height - arity;
        return first < limit ? first : -1;
    }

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
