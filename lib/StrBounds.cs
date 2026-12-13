using System.Runtime.CompilerServices;

// Shared by Str, StrBuilder and scripts/prove/specs/StrBuilder.cs.
internal static class StrBounds
{
    internal const int MaxLength = int.MaxValue / 2;

    // As for arena strings, leave space for a UTF-16 terminator and the
    // object header on every target. Reject an oversized request before
    // allocating even the builder header.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int InitialCapacity(int requested)
        => requested > MaxLength ? -1 : requested < 16 ? 16 : requested;

    // Only called with 0 <= capacity <= MaxLength.
    internal static nuint ObjectSize(int capacity)
        => (nuint)RuntimeHelpers.OffsetToStringData + (nuint)(capacity + 1) * sizeof(char);

    internal static bool HasRoom(int length, int capacity, int extra)
        => extra <= capacity - length;

    // Append falls back to the exact length when doubling would be too large.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int AppendCapacity(int length, int capacity, int extra)
    {
        if (extra > MaxLength - length)
            return -1;
        int needed = length + extra;
        int doubled = capacity * 2;
        return doubled > MaxLength || doubled < needed ? needed : doubled;
    }

    // Edits keep the current capacity when possible, including when a
    // reference into the builder forces a copy to a new buffer.
    internal static int EditCapacity(int capacity, int needed)
    {
        if (needed <= capacity)
            return capacity;
        int doubled = capacity * 2;
        if (doubled > MaxLength)
            return MaxLength;
        return doubled < needed ? needed : doubled;
    }

    internal static bool ValidRange(int length, int start, int count)
        => start >= 0 && count >= 0 && start <= length - count;

    internal static int EditLength(int length, int matches, int removed, int inserted)
    {
        long result = length + (long)matches * (inserted - removed);
        return (ulong)result > MaxLength ? -1 : (int)result;
    }
}
