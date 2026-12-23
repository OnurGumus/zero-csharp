namespace System.Numerics;

public readonly partial struct BigInteger
{
    public static bool IsPositive(BigInteger value) => value.Sign >= 0;
    public static bool IsInteger(BigInteger value) => true;
    public static bool IsEvenInteger(BigInteger value) => value.IsEven;
    public static bool IsOddInteger(BigInteger value) => !value.IsEven;
    public bool IsPowerOfTwo => Sign > 0 && PopCount(this).IsOne;
    public static bool IsPow2(BigInteger value) => value.IsPowerOfTwo;

    public static (BigInteger Quotient, BigInteger Remainder) DivRem(BigInteger left, BigInteger right)
    {
        var quotient = DivRem(left, right, out var remainder);
        return (quotient, remainder);
    }

    public static BigInteger Log2(BigInteger value)
    {
        if (value.Sign < 0) throw new ArgumentOutOfRangeException(nameof(value));
        return value.IsZero ? Zero : value.GetBitLength() - 1;
    }

    internal static BigInteger IntegerLog10(BigInteger value)
    {
        if (value.Sign < 0) throw new ArgumentOutOfRangeException(nameof(value));
        if (value.IsZero) return Zero;
        long exponent = 9L * (value._length - 1);
        for (uint top = value.Digit(value._length - 1); top >= 10; top /= 10) exponent++;
        return exponent;
    }

    // Bit counts use the magnitude's complete 32-bit words, even for zero.
    public static BigInteger LeadingZeroCount(BigInteger value)
    {
        if (value.Sign < 0) return Zero;
        long bits = value.GetBitLength();
        return bits == 0 ? 32 : (int)(-bits & 31);
    }

    public static BigInteger TrailingZeroCount(BigInteger value)
    {
        if (value.IsZero) return 32;
        int n = value._length;
        Span<uint> words = n <= 64 ? stackalloc uint[n] : new uint[n];
        value.WriteWords(words);
        int i = 0;
        while (words[i] == 0) i++;
        return 32L * i + BitOperations.TrailingZeroCount(words[i]);
    }

    public static BigInteger PopCount(BigInteger value)
    {
        int n = value._length;
        Span<uint> words = n <= 64 ? stackalloc uint[n] : new uint[n];
        Abs(value).WriteWords(words);
        while (n > 0 && words[n - 1] == 0) n--;
        if (value.Sign < 0) NegateWords(words.Slice(0, n));
        long count = 0;
        for (int i = 0; i < n; i++) count += BitOperations.PopCount(words[i]);
        return count;
    }

    public static BigInteger RotateLeft(BigInteger value, int rotateAmount) =>
        value.Rotate(rotateAmount);
    public static BigInteger RotateRight(BigInteger value, int rotateAmount) =>
        value.Rotate(-(long)rotateAmount);

    private BigInteger Rotate(long count)
    {
        if (IsZero || count == 0) return this;
        int size = checked(_length + 1);
        Span<uint> words = size <= 64 ? stackalloc uint[size] : new uint[size];
        // Positive inputs rotate as unsigned. Negative inputs need a sign bit.
        long bits = WriteAndMeasure(words) + (Sign < 0 ? 1 : 0);
        int n = (int)((bits + 31) / 32);
        count %= 32L * n;
        if (count == 0) return this;
        if (count < 0) count += 32L * n;
        int skip = (int)(count / 32);
        int shift = (int)(count & 31);
        Span<uint> result = n <= 64 ? stackalloc uint[n] : new uint[n];
        for (int i = 0; i < n; i++)
        {
            int j = NumberBounds.RotationSource(i, skip, n);
            result[i] = shift == 0 ? words[j] :
                NumberBounds.ShiftPair(words[j == 0 ? n - 1 : j - 1], words[j], 32 - shift);
        }
        return FromWords(result, Sign < 0 && (result[n - 1] >> 31) != 0);
    }

    // IBinaryInteger writes whole native words. ToByteArray stays minimal.
    internal int BinaryByteCount(long bits)
    {
        if (IsZero) return IntPtr.Size;
        int width = IntPtr.Size * 8;
        return checked((int)((bits + (Sign < 0 ? 1 : 0) + width - 1) / width * IntPtr.Size));
    }

    internal bool WriteBinary(Span<byte> destination, bool bigEndian, out int written)
    {
        int size = checked(_length + 2);
        Span<uint> words = size <= 64 ? stackalloc uint[size] : new uint[size];
        int count = BinaryByteCount(WriteAndMeasure(words));
        if (destination.Length < count) { written = 0; return false; }
        WriteBytes(words, destination.Slice(0, count), bigEndian);
        written = count;
        return true;
    }
}
