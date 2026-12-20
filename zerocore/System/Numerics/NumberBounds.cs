namespace System.Numerics;

internal static class NumberBounds
{
    internal static int ByteIndex(int index, int length, bool bigEndian) =>
        bigEndian ? length - 1 - index : index;

    // Extract the word starting 'bits' positions into the low word.
    // Both shift loops call this only for a nonzero sub-word shift.
    internal static uint ShiftPair(uint low, uint high, int bits) =>
        (low >> bits) | (high << (32 - bits));

    // Negative results are sign extended for the caller's narrowing cast.
    internal static ulong Saturate(long value, long min, ulong max) =>
        value < min ? unchecked((ulong)min) :
        value >= 0 && (ulong)value > max ? max : unchecked((ulong)value);
}
