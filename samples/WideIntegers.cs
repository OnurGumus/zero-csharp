using System;
using System.Globalization;
using System.Numerics;

namespace WideIntegersSample;

public static class Program
{
    private static bool Binary<T>(T value) where T : IBinaryInteger<T>
    {
        Span<byte> bytes = stackalloc byte[16];
        if (value.GetByteCount() != 16 || !value.TryWriteBigEndian(bytes, out int count) ||
            count != 16 || !T.TryReadBigEndian(bytes, false, out T? copy) || copy != value) return false;
        return T.RotateRight(T.RotateLeft(value, 71), 71) == value &&
            value * T.CreateChecked(17) / T.CreateChecked(17) == value;
    }

    static bool Prefix<T>() where T : struct, IBinaryInteger<T> =>
        T.TryParsePartial("123abc", NumberStyles.Integer, null, out var x, out int n) &&
        x == T.CreateChecked(123) && n == 3 &&
        T.TryParsePartial("FF!".AsSpan(), NumberStyles.HexNumber, null, out x, out n) &&
        x == T.CreateChecked(255) && n == 2 &&
        T.TryParsePartial("  42!"u8, NumberStyles.Integer, null, out x, out n) &&
        x == T.CreateChecked(42) && n == 4 &&
        !T.TryParsePartial("340282366920938463463374607431768211456!"u8,
            NumberStyles.Integer, null, out x, out n) && x == T.Zero && n == 0;

    public static int Main()
    {
        Int128 x = Int128.Parse("-123456789012345678901234567890");
        UInt128 y = UInt128.Parse("123456789012345678901234567890"u8);
        if (!Binary(x) || !Binary(y) || (Int128)y != -x) return 1;
        if (x.ToString() != "-123456789012345678901234567890" ||
            y.ToString("x") != "18ee90ff6c373e0ee4e3f0ad2") return 2;
        if (Int128.Parse("FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF", NumberStyles.HexNumber) != -1 ||
            UInt128.TryParse("340282366920938463463374607431768211456", out _)) return 3;
        if (UInt128.CreateSaturating(-1) != 0 || long.CreateSaturating(x) != long.MinValue ||
            ulong.CreateTruncating(y) != (ulong)y || (BigInteger)y != BigInteger.Parse(y.ToString())) return 4;
        if (long.BigMul(long.MinValue, -1) != (Int128.One << 63) ||
            ulong.BigMul(ulong.MaxValue, ulong.MaxValue) != new UInt128(ulong.MaxValue - 1, 1) ||
            Math.BigMul(-3L, 5L, out long low) != -1 || low != -15) return 5;
        try { _ = checked(x * x); return 6; }
        catch (OverflowException) { }
        try { _ = checked((int)y); return 6; }
        catch (OverflowException) { }
        try { _ = Int128.MinValue / -1; return 6; }
        catch (OverflowException) { }
        Span<byte> text = stackalloc byte[40];
        if (!Int128.MinValue.TryFormat(text, out int n) || n != 40 ||
            Int128.Parse(text) != Int128.MinValue) return 7;
        if (!Prefix<Int128>() || !Prefix<UInt128>()) return 8;
        try { UInt128.CreateChecked(-0.5); return 9; }
        catch (OverflowException) { }
        if (UInt128.CreateSaturating(-0.5) != 0 || UInt128.CreateTruncating(-0.5) != 0 ||
            UInt128.CreateChecked(-0.0) != 0 || Int128.CreateChecked(-0.5) != 0) return 9;
        Console.WriteLine("PASS wide integers");
        return 0;
    }
}
