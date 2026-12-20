namespace System.Numerics;

public readonly partial struct BigInteger
{
    public static BigInteger CreateChecked<T>(T value) where T : INumberBase<T> =>
        NumberConversion.Big(value, Conversion.Checked);
    public static BigInteger CreateSaturating<T>(T value) where T : INumberBase<T> =>
        NumberConversion.Big(value, Conversion.Saturating);
    public static BigInteger CreateTruncating<T>(T value) where T : INumberBase<T> =>
        NumberConversion.Big(value, Conversion.Truncating);

    internal ulong IntegerBits(long min, ulong max, Conversion mode)
    {
        ulong limit = Sign < 0 ? unchecked(0UL - (ulong)min) : max;
        ulong magnitude = 0;
        for (int i = _length - 1; i >= 0; i--)
        {
            uint digit = Digit(i);
            if (mode != Conversion.Truncating &&
                (digit > limit || magnitude > (limit - digit) / Radix))
            {
                if (mode == Conversion.Checked) throw new OverflowException();
                return Sign < 0 ? unchecked((ulong)min) : max;
            }
            magnitude = unchecked(magnitude * Radix + digit);
        }
        return Sign < 0 ? unchecked(0UL - magnitude) : magnitude;
    }

    internal decimal AsDecimal(Conversion mode)
    {
        // A decimal has a 96-bit significand, at most four base-10^9 digits.
        if (_length <= 4)
        {
            Span<uint> words = stackalloc uint[5];
            Abs(this).WriteWords(words);
            if (words[3] == 0)
                return new decimal((int)words[0], (int)words[1], (int)words[2], Sign < 0, 0);
        }
        if (mode == Conversion.Checked) throw new OverflowException();
        return Sign < 0 ? decimal.MinValue : decimal.MaxValue;
    }

    internal double AsDouble()
    {
        if (IsZero) return 0;
        if (_length > 35) return Sign < 0 ? double.NegativeInfinity : double.PositiveInfinity;
        Span<uint> words = stackalloc uint[35];
        Abs(this).WriteWords(words);
        int top = _length - 1;
        while (words[top] == 0) top--;
        int exponent = 32 * top + BitOperations.Log2(words[top]);
        if (exponent < 64)
        {
            double small = ((ulong)words[1] << 32) | words[0];
            return Sign < 0 ? -small : small;
        }
        if (exponent > 1023) return Sign < 0 ? double.NegativeInfinity : double.PositiveInfinity;

        // Keep the leading 53 bits, rounding ties to the even significand.
        int discarded = exponent - 52;
        int word = discarded / 32;
        int shift = discarded & 31;
        ulong significand = (((ulong)words[word + 1] << 32) | words[word]) >> shift;
        if (shift != 0) significand |= (ulong)words[word + 2] << (64 - shift);
        int guard = discarded - 1;
        uint mask = 1u << (guard & 31);
        if ((words[guard / 32] & mask) != 0)
        {
            uint sticky = words[guard / 32] & (mask - 1);
            for (int i = 0; i < guard / 32; i++) sticky |= words[i];
            if (sticky != 0 || (significand & 1) != 0) significand++;
        }
        // Addition carries a rounded-up significand into the exponent.
        ulong bits = ((ulong)(exponent + 1022) << 52) + significand;
        double result = BitConverter.Int64BitsToDouble((long)bits);
        return Sign < 0 ? -result : result;
    }
}
