using System.Numerics;

namespace System;

public readonly partial struct Int128
{
    internal readonly UInt128 Bits;
    public Int128(ulong upper, ulong lower) => Bits = new(upper, lower);
    internal Int128(UInt128 bits) => Bits = bits;
    public static Int128 MinValue => new(1UL << 63, 0);
    public static Int128 MaxValue => new(long.MaxValue, ulong.MaxValue);
    public static Int128 NegativeOne => new(UInt128.MaxValue);
    public static Int128 One => new(UInt128.One);
    public static Int128 Abs(Int128 value) => value.Bits.Negative ? checked(-value) : value;
    public static bool IsNegative(Int128 value) => value.Bits.Negative;
    public static bool IsPositive(Int128 value) => !value.Bits.Negative;
    public static int Sign(Int128 value) => IsNegative(value) ? -1 : value == Zero ? 0 : 1;
    public static Int128 CopySign(Int128 value, Int128 sign) =>
        IsNegative(value) == IsNegative(sign) ? value : checked(-value);
    private UInt128 Magnitude => Bits.Negative ? -Bits : Bits;
    public static Int128 MaxMagnitude(Int128 x, Int128 y) =>
        x.Magnitude == y.Magnitude ? Max(x, y) : x.Magnitude > y.Magnitude ? x : y;
    public static Int128 MinMagnitude(Int128 x, Int128 y) =>
        x.Magnitude == y.Magnitude ? Min(x, y) : x.Magnitude < y.Magnitude ? x : y;
    public int CompareTo(Int128 other) => Bits.Upper != other.Bits.Upper ?
        ((long)Bits.Upper).CompareTo((long)other.Bits.Upper) : Bits.Lower.CompareTo(other.Bits.Lower);
    public static bool operator ==(Int128 x, Int128 y) => x.Bits == y.Bits;
    public override int GetHashCode() => Bits.GetHashCode();

    public static Int128 operator +(Int128 x, Int128 y) => new(x.Bits + y.Bits);
    public static Int128 operator -(Int128 x, Int128 y) => new(x.Bits - y.Bits);
    public static Int128 operator *(Int128 x, Int128 y) => new(x.Bits * y.Bits);
    public static Int128 operator checked +(Int128 x, Int128 y)
    {
        Int128 sum = x + y;
        if (IsNegative(x) == IsNegative(y) && IsNegative(x) != IsNegative(sum)) throw new OverflowException();
        return sum;
    }
    public static Int128 operator checked -(Int128 x, Int128 y)
    {
        Int128 diff = x - y;
        if (IsNegative(x) != IsNegative(y) && IsNegative(x) != IsNegative(diff)) throw new OverflowException();
        return diff;
    }
    public static Int128 BigMul(Int128 left, Int128 right, out Int128 lower)
    {
        UInt128 high = UInt128.BigMul(left.Bits, right.Bits, out var low);
        if (IsNegative(left)) high -= right.Bits;
        if (IsNegative(right)) high -= left.Bits;
        lower = new(low);
        return new(high);
    }
    public static Int128 operator checked *(Int128 x, Int128 y)
    {
        Int128 high = BigMul(x, y, out var low);
        return high == (IsNegative(low) ? NegativeOne : Zero) ? low : throw new OverflowException();
    }
    public static (Int128 Quotient, Int128 Remainder) DivRem(Int128 left, Int128 right)
    {
        if (left == MinValue && right == NegativeOne) throw new OverflowException();
        var (q, r) = UInt128.DivRem(left.Magnitude, right.Magnitude);
        return (new Int128(IsNegative(left) != IsNegative(right) ? -q : q),
            new Int128(IsNegative(left) ? -r : r));
    }
    public static Int128 operator &(Int128 x, Int128 y) => new(x.Bits & y.Bits);
    public static Int128 operator |(Int128 x, Int128 y) => new(x.Bits | y.Bits);
    public static Int128 operator ^(Int128 x, Int128 y) => new(x.Bits ^ y.Bits);
    public static Int128 operator ~(Int128 x) => new(~x.Bits);
    public static Int128 operator <<(Int128 x, int count) => new(x.Bits << count);
    public static Int128 operator >>>(Int128 x, int count) => new(x.Bits >> count);
    public static Int128 operator >>(Int128 x, int count) =>
        IsNegative(x) ? ~(~x >>> count) : x >>> count;
    public static Int128 LeadingZeroCount(Int128 value) => new(UInt128.LeadingZeroCount(value.Bits));
    public static Int128 TrailingZeroCount(Int128 value) => new(UInt128.TrailingZeroCount(value.Bits));
    public static Int128 PopCount(Int128 value) => new(UInt128.PopCount(value.Bits));
    public static Int128 Log2(Int128 value) => IsNegative(value) ?
        throw new ArgumentOutOfRangeException(nameof(value)) : new(UInt128.Log2(value.Bits));
    public int GetShortestBitLength() => IsNegative(this) ?
        129 - UInt128.Leading(~Bits) : 128 - UInt128.Leading(Bits);
}
