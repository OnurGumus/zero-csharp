namespace System.Numerics;

internal static class NumberBounds
{
    internal static T ClampNative<T>(T value, T min, T max) where T : INumber<T> =>
        min > max ? throw new ArgumentException() : T.MinNative(T.MaxNative(value, min), max);

    // Compare negative magnitudes so that MinValue is representable.
    internal static bool PreferSigned(long x, long y, bool max)
    {
        long a = x > 0 ? -x : x;
        long b = y > 0 ? -y : y;
        return a == b ? (x >= y) == max : (a < b) == max;
    }

    // Compare the unsigned magnitudes and return an original operand,
    // preserving the sign of zero and every bit of a selected NaN.
    internal static bool PreferFloat(ulong x, ulong y, ulong sign, ulong infinity, bool max, bool number)
    {
        ulong a = x & (sign - 1), b = y & (sign - 1);
        if (a > infinity) return !number || b > infinity;
        if (b > infinity) return number;
        return a == b ? ((x & sign) == 0) == max : (a > b) == max;
    }

    // Zero has one digit too, so its logarithm is 0, as in .NET.
    internal static int Log10(uint value)
    {
        int digits = 0;
        for (; value >= 10; value /= 10) digits++;
        return digits;
    }

    // Leaves the slow 64-bit divisions as soon as the rest fits 32 bits.
    internal static int Log10(ulong value)
    {
        int digits = 0;
        for (; value > uint.MaxValue; value /= 10) digits++;
        return digits + Log10((uint)value);
    }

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
