using System.Numerics;

namespace System;

public readonly partial struct UInt128
{
    internal readonly ulong Lower, Upper;
    public UInt128(ulong upper, ulong lower) { Lower = lower; Upper = upper; }
    internal bool Negative => (long)Upper < 0;
    public static UInt128 MinValue => default;
    public static UInt128 MaxValue => new(ulong.MaxValue, ulong.MaxValue);
    public static UInt128 One => new(0, 1);
    public static UInt128 Abs(UInt128 value) => value;
    public static bool IsNegative(UInt128 value) => false;
    public static bool IsPositive(UInt128 value) => true;
    public static int Sign(UInt128 value) => value == Zero ? 0 : 1;
    public static UInt128 MaxMagnitude(UInt128 x, UInt128 y) => Max(x, y);
    public static UInt128 MinMagnitude(UInt128 x, UInt128 y) => Min(x, y);
    public int CompareTo(UInt128 other) => Upper != other.Upper ?
        Upper.CompareTo(other.Upper) : Lower.CompareTo(other.Lower);
    public static bool operator ==(UInt128 x, UInt128 y) => x.Lower == y.Lower && x.Upper == y.Upper;
    public override int GetHashCode() => Lower.GetHashCode() ^ Upper.GetHashCode();

    public static UInt128 operator +(UInt128 x, UInt128 y)
    {
        ulong lo = x.Lower + y.Lower;
        return new(x.Upper + y.Upper + (lo < x.Lower ? 1UL : 0), lo);
    }
    public static UInt128 operator checked +(UInt128 x, UInt128 y)
    {
        UInt128 z = x + y;
        return z < x ? throw new OverflowException() : z;
    }
    public static UInt128 operator -(UInt128 x, UInt128 y) =>
        new(x.Upper - y.Upper - (x.Lower < y.Lower ? 1UL : 0), x.Lower - y.Lower);
    public static UInt128 operator checked -(UInt128 x, UInt128 y) =>
        x < y ? throw new OverflowException() : x - y;

    // Each partial product and the two cross-term carries fit in 64 bits.
    internal static UInt128 Multiply64(ulong x, ulong y)
    {
        ulong a = (uint)x, b = x >> 32, c = (uint)y, d = y >> 32;
        ulong low = a * c;
        ulong cross = b * c + (low >> 32);
        ulong middle = a * d + (uint)cross;
        return new(b * d + (cross >> 32) + (middle >> 32), (middle << 32) | (uint)low);
    }
    public static UInt128 operator *(UInt128 x, UInt128 y)
    {
        UInt128 p = Multiply64(x.Lower, y.Lower);
        return new(p.Upper + x.Lower * y.Upper + x.Upper * y.Lower, p.Lower);
    }
    public static UInt128 BigMul(UInt128 left, UInt128 right, out UInt128 lower)
    {
        UInt128 low = Multiply64(left.Lower, right.Lower);
        UInt128 a = Multiply64(left.Upper, right.Lower) + low.Upper;
        UInt128 b = Multiply64(left.Lower, right.Upper) + a.Lower;
        lower = new(b.Lower, low.Lower);
        return Multiply64(left.Upper, right.Upper) + a.Upper + b.Upper;
    }
    public static UInt128 operator checked *(UInt128 x, UInt128 y) =>
        BigMul(x, y, out var low) == Zero ? low : throw new OverflowException();

    public static (UInt128 Quotient, UInt128 Remainder) DivRem(UInt128 left, UInt128 right)
    {
        if (right == Zero) throw new DivideByZeroException();
        if (left.Upper == 0 && right.Upper == 0)
            return (left.Lower / right.Lower, left.Lower % right.Lower);
        if (left < right) return (Zero, left);
        int shift = Leading(right) - Leading(left);
        right <<= shift;
        UInt128 quotient = Zero;
        for (; shift >= 0; shift--, right >>= 1)
        {
            if (left < right) continue;
            left -= right;
            quotient |= One << shift;
        }
        return (quotient, left);
    }
    public static UInt128 operator &(UInt128 x, UInt128 y) => new(x.Upper & y.Upper, x.Lower & y.Lower);
    public static UInt128 operator |(UInt128 x, UInt128 y) => new(x.Upper | y.Upper, x.Lower | y.Lower);
    public static UInt128 operator ^(UInt128 x, UInt128 y) => new(x.Upper ^ y.Upper, x.Lower ^ y.Lower);
    public static UInt128 operator ~(UInt128 x) => new(~x.Upper, ~x.Lower);
    public static UInt128 operator <<(UInt128 x, int count)
    {
        count &= 127;
        if (count == 0) return x;
        if (count >= 64) return new(x.Lower << (count - 64), 0);
        return new((x.Upper << count) | (x.Lower >> (64 - count)), x.Lower << count);
    }
    public static UInt128 operator >>(UInt128 x, int count)
    {
        count &= 127;
        if (count == 0) return x;
        if (count >= 64) return new(0, x.Upper >> (count - 64));
        return new(x.Upper >> count, (x.Lower >> count) | (x.Upper << (64 - count)));
    }
    public static UInt128 operator >>>(UInt128 x, int count) => x >> count;
    internal static int Leading(UInt128 x) => x.Upper == 0 ?
        64 + BitOperations.LeadingZeroCount(x.Lower) : BitOperations.LeadingZeroCount(x.Upper);
    public static UInt128 LeadingZeroCount(UInt128 value) => (uint)Leading(value);
    public static UInt128 TrailingZeroCount(UInt128 value) => (uint)(value.Lower == 0 ?
        64 + BitOperations.TrailingZeroCount(value.Upper) : BitOperations.TrailingZeroCount(value.Lower));
    public static UInt128 PopCount(UInt128 value) =>
        (uint)(BitOperations.PopCount(value.Lower) + BitOperations.PopCount(value.Upper));
    public static UInt128 Log2(UInt128 value) => value == Zero ? Zero : (uint)(127 - Leading(value));
    public int GetShortestBitLength() => 128 - Leading(this);

    internal static bool Read(ReadOnlySpan<byte> source, bool unsigned, bool big, bool signed, out UInt128 bits)
    {
        bits = default;
        int n = source.Length;
        if (n <= 8)
        {
            if (!BinaryIntegerBytes.TryRead(source, unsigned, big, 8, !unsigned && signed, out ulong small))
                return false;
            bool negative = !unsigned && (long)small < 0;
            if (negative && !signed) return false;
            bits = new(negative ? ulong.MaxValue : 0, small);
            return true;
        }
        var high = big ? source.Slice(0, n - 8) : source.Slice(8);
        var low = big ? source.Slice(n - 8) : source.Slice(0, 8);
        if (!BinaryIntegerBytes.TryRead(high, unsigned, big, 8, signed, out ulong upper)) return false;
        BinaryIntegerBytes.TryRead(low, true, big, 8, false, out ulong lower);
        bits = new(upper, lower);
        return true;
    }
    internal bool Write(Span<byte> destination, bool big, out int written)
    {
        written = 0;
        if (destination.Length < 16) return false;
        BinaryIntegerBytes.TryWrite(Upper, 8, big, destination.Slice(big ? 0 : 8), out _);
        BinaryIntegerBytes.TryWrite(Lower, 8, big, destination.Slice(big ? 8 : 0), out _);
        written = 16;
        return true;
    }
    internal BigInteger AsBig(bool signed)
    {
        Span<byte> bytes = stackalloc byte[16];
        Write(bytes, false, out _);
        return new BigInteger(bytes, !signed);
    }
}
