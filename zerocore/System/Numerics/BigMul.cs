namespace System;

public partial struct Int64
{
    public static Int128 BigMul(long left, long right) => Math.BigMul(left, right);
}

public partial struct UInt64
{
    public static UInt128 BigMul(ulong left, ulong right) => Math.BigMul(left, right);
}

public static partial class Math
{
    public static long BigMul(int a, int b) => (long)a * b;
    public static ulong BigMul(uint a, uint b) => (ulong)a * b;
    public static UInt128 BigMul(ulong a, ulong b) => UInt128.Multiply64(a, b);
    public static Int128 BigMul(long a, long b)
    {
        UInt128 product = UInt128.Multiply64((ulong)a, (ulong)b);
        ulong high = product.Upper;
        if (a < 0) high -= (ulong)b;
        if (b < 0) high -= (ulong)a;
        return new(high, product.Lower);
    }
    public static ulong BigMul(ulong a, ulong b, out ulong low)
    {
        UInt128 product = BigMul(a, b);
        low = product.Lower;
        return product.Upper;
    }
    public static long BigMul(long a, long b, out long low)
    {
        Int128 product = BigMul(a, b);
        low = (long)product.Bits.Lower;
        return (long)product.Bits.Upper;
    }
}
