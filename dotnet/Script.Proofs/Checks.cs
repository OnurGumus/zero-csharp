using System;
using ZeroScript;

[AttributeUsage(AttributeTargets.Method)]
sealed class ProveAttribute : Attribute;

static class Checks
{
    // Independent 64-bit specifications over all signed 32-bit inputs.
    [Prove]
    static bool Reservation(int used, int count, int limit)
    {
        long next = (long)used + count;
        bool fits = used >= 0 && count >= 0 && next <= limit;
        return Bounds.Reserve(used, count, limit) == (fits ? next : -1L);
    }

    [Prove]
    static bool ArrayReservation(int used, int length, int limit)
    {
        int first = Bounds.Reserve(used, 1, limit);
        int end = Bounds.Reserve(first, length, limit);
        long next = (long)used + 1 + length;
        bool fits = used >= 0 && length >= 0 && next <= limit;
        return fits ? first == (long)used + 1 && end == next : end == -1;
    }

    [Prove]
    static bool FrameRoundTrip(int current, int slots, int capacity)
    {
        int next = Bounds.NextFrame(current, slots, capacity);
        long end = (long)current + slots + slots;
        if (current < 0 || slots <= 0 || end > capacity)
            return next == -1;
        return next == (long)current + slots && next - slots == current &&
               (long)next + slots <= capacity;
    }

    [Prove]
    static bool CallStackIndex(int depth, int limit, int capacity)
    {
        bool allowed = Bounds.CanCall(depth, limit, capacity);
        if (depth < 0 || limit > capacity || (long)depth + 1 > limit)
            return !allowed;
        return allowed && depth < capacity && depth + 1 == (long)depth + 1;
    }

    [Prove]
    static bool FuelSlice(int remaining, int requested)
    {
        int steps = Bounds.Slice(remaining, requested);
        if (remaining <= 0 || requested <= 0)
            return steps == 0;
        return steps > 0 && steps <= requested && steps <= remaining &&
               (steps == requested || steps == remaining) &&
               remaining - steps == (long)remaining - steps;
    }

    [Prove]
    static bool ElementAddress(int start, int length, int index, int used)
    {
        long first = (long)start + 1;
        bool valid = start >= 0 && first + length <= used &&
                     index >= 0 && index < length;
        return Bounds.Element(start, length, index, used) ==
               (valid ? first + index : -1L);
    }
}
