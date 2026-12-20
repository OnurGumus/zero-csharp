using System;
using System.Numerics;

namespace GenericNumbersSample;

public static class Program
{
    static T Parse<T>(string text) where T : IParsable<T> => T.Parse(text, null);
    static T Span<T>(ReadOnlySpan<char> text) where T : ISpanParsable<T> => T.Parse(text, null);
    static T Bytes<T>(ReadOnlySpan<byte> text) where T : IUtf8SpanParsable<T> => T.Parse(text, null);
    static T Sum<T>(T a, T b) where T : IAdditionOperators<T, T, T>, IAdditiveIdentity<T, T> =>
        T.AdditiveIdentity + a + b;

    static T ClampSum<T>(T a, T b, T max) where T : INumber<T> =>
        T.Clamp(T.Abs(a) + b, T.Zero, max);

    static TTo ClampTo<TTo, TFrom>(TFrom value)
        where TTo : INumberBase<TTo> where TFrom : INumberBase<TFrom>
        => TTo.CreateSaturating(value);

    static bool Binary<T>(T x, int size) where T : IBinaryInteger<T>
    {
        byte[] bytes = new byte[size + 1];
        if (x.GetByteCount() != size || x.GetShortestBitLength() != 4 ||
            !T.IsPow2(x) || T.Log2(x) != T.CreateChecked(3) ||
            T.Log10(T.CreateChecked(100)) != T.CreateChecked(2) ||
            T.LeadingZeroCount(x) != T.CreateChecked(size * 8 - 4) ||
            T.TrailingZeroCount(x) != T.CreateChecked(3) || T.PopCount(x) != T.One ||
            T.RotateLeft(x, -4) != T.RotateRight(T.One, 1) ||
            T.PopCount(T.AllBitsSet) != T.CreateChecked(size * 8)) return false;
        if (x.WriteBigEndian(bytes, 1) != size || bytes[size] != 8 ||
            T.ReadBigEndian(bytes, 1, false) != x ||
            x.WriteLittleEndian(bytes, 1) != size || bytes[1] != 8 ||
            T.ReadLittleEndian(bytes, 1, true) != x) return false;
        if (x.TryWriteBigEndian(new Span<byte>(bytes, 0, size - 1), out int n) || n != 0)
            return false;
        if (!T.IsEvenInteger(x++) || !T.IsOddInteger(x)) return false;
        return --x == T.CreateChecked(8);
    }

    static bool Signed<T>() where T : ISignedNumber<T> =>
        T.IsNegative(T.NegativeOne) && T.NegativeOne + T.One == T.Zero;

    static bool Unsigned<T>() where T : IBinaryInteger<T>, IUnsignedNumber<T> =>
        !T.TryReadBigEndian(new byte[] { 255 }, false, out _) &&
        T.ReadLittleEndian(new byte[] { 255 }, true) == T.CreateChecked(255);

    static bool Power<T>(T value) where T : IBinaryNumber<T> =>
        T.IsPow2(value & T.AllBitsSet) && T.Log2(value) == T.One + T.One;

    static bool Division<T>(T x, T y) where T : IBinaryInteger<T>
    {
        var pair = T.DivRem(x, y, DivisionRounding.Floor);
        return pair.Quotient == -y && pair.Remainder == y - T.One &&
            T.Divide(x, y, DivisionRounding.Ceiling) == T.One - y &&
            T.Remainder(x, y, DivisionRounding.Truncate) == -T.One &&
            T.Divide(x, -y, DivisionRounding.AwayFromZero) == y &&
            T.Remainder(x, -y, DivisionRounding.Euclidean) == y - T.One;
    }

    public static int Main()
    {
        if (Sum(Parse<int>("41"), Bytes<int>("1"u8)) != 42) return 1;
        if (Sum(Span<decimal>("1.5"), Bytes<decimal>("0.5"u8)) != 2m) return 2;
        if (Span<DateOnly>("2026-12-20").Day != 20) return 3;
        if (ClampSum(-12, 4, 15) != 15 || ClampSum(-1.5, 1.0, 5.0) != 2.5) return 4;
        if (ClampTo<byte, int>(-1) != 0 || ClampTo<byte, int>(256) != 255 ||
            byte.CreateTruncating(-1) != 255 || int.CreateChecked(3.5) != 3)
            return 5;
        if (long.CreateSaturating(ulong.MaxValue) != long.MaxValue ||
            uint.CreateTruncating(-2L) != uint.MaxValue - 1 ||
            int.CreateSaturating(double.NaN) != 0) return 6;
        if (decimal.CreateChecked(ulong.MaxValue) != 18446744073709551615m ||
            float.CreateChecked(-42) != -42f ||
            Half.CreateChecked(1) != Half.One ||
            byte.CreateTruncating(256.5m) != 255) return 7;
        if (!Binary((byte)8, 1) || !Binary((sbyte)8, 1) || !Binary((char)8, 2) ||
            !Binary((short)8, 2) || !Binary((ushort)8, 2) || !Binary(8, 4) ||
            !Binary(8u, 4) || !Binary(8L, 8) || !Binary(8UL, 8) ||
            !Binary((nint)8, IntPtr.Size) || !Binary((nuint)8, IntPtr.Size)) return 8;
        if (!Signed<int>() || !Signed<decimal>() || !Signed<double>() ||
            !Unsigned<uint>() || !Unsigned<byte>() || !Unsigned<char>()) return 9;
        if (!Power(4f) || !Power(4d) || !Power((Half)4f) ||
            !float.IsPow2(float.Epsilon) || double.IsPow2(-4d)) return 10;
        if (!Division(-7, 3) || !Division(-7L, 3L)) return 11;
        Console.WriteLine("PASS generic numbers");
        return 0;
    }
}
