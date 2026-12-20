namespace System.Numerics;

internal static class NumberBounds
{
    // Input digits run most significant first, storage groups least first.
    internal static int DigitGroup(int length, int index, int perGroup) =>
        (length - 1 - index) / perGroup;

    // IEEE magnitudes are ordered by their unsigned representation.
    internal static ulong FloatStep(ulong bits, ulong sign, ulong infinity, bool up)
    {
        ulong magnitude = bits & (sign - 1);
        if (magnitude > infinity) return bits;
        if (magnitude == 0) return (up ? 0UL : sign) | 1;
        if (up == ((bits & sign) == 0))
            return magnitude == infinity ? bits : bits + 1;
        return bits - 1;
    }

    // (output - skip) modulo words, without overflowing output + words.
    internal static int RotationSource(int output, int skip, int words) =>
        output >= skip ? output - skip : words - (skip - output);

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
