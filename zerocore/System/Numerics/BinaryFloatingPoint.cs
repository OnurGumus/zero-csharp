using System.Numerics;

namespace System;

public partial struct Decimal : ISignedNumber<decimal>
{
    static decimal ISignedNumber<decimal>.NegativeOne => -1m;
}

public partial struct Half : IBinaryNumber<Half>, ISignedNumber<Half>
{
    public int CompareTo(object? obj) => obj == null ? 1 :
        obj is Half other ? CompareTo(other) : throw new ArgumentException();
    public static bool IsPositive(Half value) => !IsNegative(value);
    public static bool IsInteger(Half value) => IsFinite(value) && Math.Truncate((float)value) == (float)value;
    public static bool IsEvenInteger(Half value) => IsInteger(value) && (float)value % 2 == 0;
    public static bool IsOddInteger(Half value) => IsInteger(value) && (float)value % 2 != 0;
    public static Half Log2(Half value) => (Half)Math.Log2((float)value);
    public static bool IsPow2(Half value)
    {
        if (IsNegative(value) || !IsFinite(value)) return false;
        // A subnormal has no implicit leading one.
        uint fraction = (uint)value._value & FractionMask;
        return IsNormal(value) ? fraction == 0 : BitOperations.IsPow2(fraction);
    }
    static Half IBitwiseOperators<Half, Half, Half>.operator &(Half x, Half y) =>
        new Half((ushort)(x._value & y._value));
    static Half IBitwiseOperators<Half, Half, Half>.operator |(Half x, Half y) =>
        new Half((ushort)(x._value | y._value));
    static Half IBitwiseOperators<Half, Half, Half>.operator ^(Half x, Half y) =>
        new Half((ushort)(x._value ^ y._value));
    static Half IBitwiseOperators<Half, Half, Half>.operator ~(Half x) =>
        new Half((ushort)(~x._value));
}

public partial struct Single : IBinaryNumber<float>, ISignedNumber<float>
{
    static float ISignedNumber<float>.NegativeOne => -1;
    static float IIncrementOperators<float>.operator ++(float value) => value + 1;
    static float IDecrementOperators<float>.operator --(float value) => value - 1;
    public static bool IsPositive(float value) => !IsNegative(value);
    public static bool IsInteger(float value) => IsFinite(value) && Math.Truncate(value) == value;
    public static bool IsEvenInteger(float value) => IsInteger(value) && value % 2 == 0;
    public static bool IsOddInteger(float value) => IsInteger(value) && value % 2 != 0;
    public static float Log2(float value) => (float)Math.Log2(value);
    public static bool IsPow2(float value)
    {
        if (IsNegative(value) || !IsFinite(value)) return false;
        // A subnormal has no implicit leading one.
        uint fraction = Bits(value) & 0x007fffffu;
        return IsNormal(value) ? fraction == 0 : BitOperations.IsPow2(fraction);
    }
    static float IBitwiseOperators<float, float, float>.operator &(float x, float y) =>
        BitConverter.Int32BitsToSingle((int)(Bits(x) & Bits(y)));
    static float IBitwiseOperators<float, float, float>.operator |(float x, float y) =>
        BitConverter.Int32BitsToSingle((int)(Bits(x) | Bits(y)));
    static float IBitwiseOperators<float, float, float>.operator ^(float x, float y) =>
        BitConverter.Int32BitsToSingle((int)(Bits(x) ^ Bits(y)));
    static float IBitwiseOperators<float, float, float>.operator ~(float x) =>
        BitConverter.Int32BitsToSingle((int)(~Bits(x)));
}

public partial struct Double : IBinaryNumber<double>, ISignedNumber<double>
{
    static double ISignedNumber<double>.NegativeOne => -1;
    static double IIncrementOperators<double>.operator ++(double value) => value + 1;
    static double IDecrementOperators<double>.operator --(double value) => value - 1;
    public static bool IsPositive(double value) => !IsNegative(value);
    public static bool IsInteger(double value) => IsFinite(value) && Math.Truncate(value) == value;
    public static bool IsEvenInteger(double value) => IsInteger(value) && value % 2 == 0;
    public static bool IsOddInteger(double value) => IsInteger(value) && value % 2 != 0;
    public static double Log2(double value) => (double)Math.Log2(value);
    public static bool IsPow2(double value)
    {
        if (IsNegative(value) || !IsFinite(value)) return false;
        // A subnormal has no implicit leading one.
        ulong fraction = Bits(value) & 0x000fffffffffffffUL;
        return IsNormal(value) ? fraction == 0 : BitOperations.IsPow2(fraction);
    }
    static double IBitwiseOperators<double, double, double>.operator &(double x, double y) =>
        BitConverter.Int64BitsToDouble((long)(Bits(x) & Bits(y)));
    static double IBitwiseOperators<double, double, double>.operator |(double x, double y) =>
        BitConverter.Int64BitsToDouble((long)(Bits(x) | Bits(y)));
    static double IBitwiseOperators<double, double, double>.operator ^(double x, double y) =>
        BitConverter.Int64BitsToDouble((long)(Bits(x) ^ Bits(y)));
    static double IBitwiseOperators<double, double, double>.operator ~(double x) =>
        BitConverter.Int64BitsToDouble((long)(~Bits(x)));
}
