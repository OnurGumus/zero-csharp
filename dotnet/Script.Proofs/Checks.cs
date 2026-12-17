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
    static bool StringReservation(int used, int left, int right, int cap, int limit)
    {
        int end = Bounds.StringEnd(used, left, right, cap, limit);
        long length = (long)left + right;
        long next = (long)used + 1 + length;
        if (used < 0 || left < 0 || right < 0 || length > cap || next > limit)
            return end == -1;
        return end == next && left + right == length &&
               Bounds.StringStart(end, left + right) == used;
    }

    [Prove]
    static bool StringCopy(int end, int length, int pos)
    {
        // A successful reservation has one header plus length payload words.
        if (length < 0 || length >= end || pos <= 0 || pos > length) return true;
        int start = Bounds.StringStart(end, length);
        int address = start + pos;
        return start >= 0 && address > start && address < end &&
               address == (long)end - length - 1 + pos;
    }

    [Prove]
    static bool ScopeResult(int mark, int start, int length, int used)
    {
        int end = Bounds.PromotionEnd(mark, start, length, used);
        long past = (long)start + 1 + length;
        if (mark < 0 || mark > used || start < 0 || length < 0 ||
            past > used || (start < mark && past > mark))
            return end == -1;
        if (start < mark) return end == mark;
        return end == (long)mark + 1 + length && end <= used;
    }

    [Prove]
    static bool ScopeCopy(int mark, int start, int length, int used, int pos)
    {
        int end = Bounds.PromotionEnd(mark, start, length, used);
        if (end < 0 || start <= mark || pos < 0 || pos > length) return true;
        int source = start + pos, destination = mark + pos;
        return destination >= mark && destination < end && source < used &&
               destination < source && source == (long)start + pos &&
               destination == (long)mark + pos && pos + 1 == (long)pos + 1;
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
    static bool InputCharge(int fuel, int cost)
    {
        int balance = Bounds.AfterCharge(fuel, cost);
        long expected = (long)fuel - cost;
        if (cost <= 0 || expected < 0) return balance == -1;
        return balance == expected && balance >= 0 && balance < fuel;
    }

    [Prove]
    static bool HostResumeSlot(int height, int arity, int limit)
    {
        int first = Bounds.CallResultSlot(height, arity, limit);
        long retained = (long)height - arity;
        if (arity < 0 || retained < 0 || height > limit || retained + 1 > limit)
            return first == -1;
        return first == retained && first >= 0 && first + 1 == retained + 1 &&
               first + 1 <= limit && (long)first + arity == height;
    }

    [Prove]
    static bool HostPermissions(uint required, uint granted)
    {
        // Denial is equivalent to at least one missing permission bit.
        return Bounds.Permitted(required, granted) == ((required & ~granted) == 0);
    }

    [Prove]
    static bool HostCharge(int remaining, int requested, int debt)
    {
        int slice = Bounds.Slice(remaining, requested);
        int paid = Bounds.Slice(debt, slice);
        if (debt <= 0 || remaining <= 0 || requested <= 0) return paid == 0;
        long available = remaining < requested ? remaining : requested;
        long cost = debt < available ? debt : available;
        return paid == cost && debt - paid == (long)debt - cost &&
               slice - paid == available - cost &&
               remaining - paid == (long)remaining - cost &&
               (debt - paid == 0) == (debt <= remaining && debt <= requested);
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
