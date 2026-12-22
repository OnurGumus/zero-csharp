namespace System.Numerics;

public readonly partial struct BigInteger :
    IBitwiseOperators<BigInteger, BigInteger, BigInteger>,
    IShiftOperators<BigInteger, int, BigInteger>
{
    public static BigInteger operator ~(BigInteger value) => -value - One;
    public static BigInteger operator &(BigInteger a, BigInteger b) => Bitwise(a, b, '&');
    public static BigInteger operator |(BigInteger a, BigInteger b) => Bitwise(a, b, '|');
    public static BigInteger operator ^(BigInteger a, BigInteger b) => Bitwise(a, b, '^');

    private static BigInteger Bitwise(BigInteger a, BigInteger b, char op)
    {
        // Each base-10^9 digit fits in 30 bits. The extra word holds the sign.
        int size = checked(Math.Max(a._length, b._length) + 1);
        Span<uint> left = size <= 64 ? stackalloc uint[size] : new uint[size];
        Span<uint> right = size <= 64 ? stackalloc uint[size] : new uint[size];
        a.WriteWords(left);
        b.WriteWords(right);
        for (int i = 0; i < size; i++)
            left[i] = op == '&' ? left[i] & right[i] :
                op == '|' ? left[i] | right[i] : left[i] ^ right[i];
        return FromWords(left, left[size - 1] != 0);
    }

    public static BigInteger operator <<(BigInteger value, int shift) =>
        Shift(value, shift, false);
    public static BigInteger operator >>(BigInteger value, int shift) =>
        Shift(value, -(long)shift, false);
    public static BigInteger operator >>>(BigInteger value, int shift) =>
        Shift(value, -(long)shift, true);

    // A signed count in a wider type also handles a shift of int.MinValue.
    private static BigInteger Shift(BigInteger value, long count, bool logical)
    {
        if (count == 0 || value.IsZero) return value;
        bool negative = value.Sign < 0;
        if (count > 0)
        {
            if (count >= int.MaxValue) throw new OverflowException();
            int skip = (int)count / 32;
            int size = checked(value._length + skip + 1);
            Span<uint> output = size <= 64 ? stackalloc uint[size] : new uint[size];
            output.Slice(0, skip).Clear();
            Span<uint> high = output.Slice(skip);
            value.WriteWords(high);
            int bits = (int)count & 31;
            if (bits != 0)
            {
                for (int i = high.Length - 1; i > 0; i--)
                    high[i] = NumberBounds.ShiftPair(high[i - 1], high[i], 32 - bits);
                high[0] <<= bits;
            }
            return FromWords(output, negative);
        }

        int capacity = checked(value._length + 2);
        Span<uint> words = capacity <= 64 ? stackalloc uint[capacity] : new uint[capacity];
        value.WriteWords(words);
        int length = words.Length;
        uint fill = negative ? uint.MaxValue : 0;
        while (length > 1 && words[length - 1] == fill &&
            (words[length - 2] >> 31) == (fill >> 31)) length--;

        // .NET's >>> uses the shortest signed representation in native words.
        // Dropping whole native words preserves the sign of the remaining words.
        if (IntPtr.Size == 8 && (length & 1) != 0) length++;
        long distance = -count;
        int drop = (int)(distance / 32);
        if (drop >= length) return negative ? MinusOne : Zero;
        words = words.Slice(drop, length - drop);
        int rest = (int)(distance & 31);
        if (rest != 0)
        {
            for (int i = 0; i < words.Length; i++)
            {
                uint upper = i + 1 < words.Length ? words[i + 1] : logical ? 0 : fill;
                words[i] = NumberBounds.ShiftPair(words[i], upper, rest);
            }
        }
        return FromWords(words, negative && (!logical || distance % (IntPtr.Size * 8) == 0));
    }

    // Horner conversion between decimal digits and little-endian 32-bit
    // words. Each intermediate is below 10^9 * 2^32 and fits in a ulong.
    private void WriteWords(Span<uint> words)
    {
        int used = 0;
        for (int i = _length - 1; i >= 0; i--)
        {
            ulong carry = Digit(i);
            for (int j = 0; j < used; j++)
            {
                ulong n = (ulong)words[j] * Radix + carry;
                words[j] = (uint)n;
                carry = n >> 32;
            }
            if (carry != 0) words[used++] = (uint)carry;
        }
        words.Slice(used).Clear();
        if (Sign < 0) NegateWords(words);
    }

    private static BigInteger FromWords(Span<uint> words, bool negative)
    {
        if (negative) NegateWords(words);
        int length = words.Length;
        while (length > 0 && words[length - 1] == 0) length--;
        if (length == 0) return Zero;
        // One decimal digit group holds more than 29 bits.
        uint[] digits = new uint[checked((int)((32L * length + 28) / 29))];
        int used = 0;
        for (int i = length - 1; i >= 0; i--)
        {
            ulong carry = words[i];
            for (int j = 0; j < used; j++)
            {
                ulong n = ((ulong)digits[j] << 32) | carry;
                digits[j] = (uint)(n % Radix);
                carry = n / Radix;
            }
            while (carry != 0)
            {
                digits[used++] = (uint)(carry % Radix);
                carry /= Radix;
            }
        }
        return new BigInteger(negative ? -1 : 1, digits);
    }

    private static void NegateWords(Span<uint> words)
    {
        uint carry = 1;
        for (int i = 0; i < words.Length; i++)
        {
            words[i] = unchecked(~words[i] + carry);
            if (words[i] != 0) carry = 0;
        }
    }
}
