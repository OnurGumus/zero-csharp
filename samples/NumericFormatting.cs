using System;
using System.Globalization;
using System.Numerics;

namespace NumericFormattingSample;

public static class Program
{
    static bool Magnitudes<T>(T x, T y, T larger, T smaller) where T : INumberBase<T> =>
        T.MaxMagnitude(x, y) == larger && T.MinMagnitude(x, y) == smaller &&
        T.MaxMagnitudeNumber(y, x) == larger && T.MinMagnitudeNumber(y, x) == smaller;

    static bool NaNs<T>(T nan, T value) where T : INumberBase<T> =>
        T.IsNaN(T.MinMagnitude(value, nan)) && T.IsNaN(T.MaxMagnitude(nan, value)) &&
        T.MinMagnitudeNumber(nan, value) == value && T.MaxMagnitudeNumber(value, nan) == value;

    static bool Format<T>(T value, string format, IFormatProvider provider,
        string text, ReadOnlySpan<byte> expected) where T : INumberBase<T>
    {
        Span<char> chars = stackalloc char[text.Length];
        Span<byte> bytes = stackalloc byte[expected.Length];
        if (!value.TryFormat(chars, out int n, format, provider) || n != chars.Length ||
            !chars.SequenceEqual(text.AsSpan())) return false;
        if (!value.TryFormat(bytes, out n, format, provider) || n != bytes.Length ||
            !bytes.SequenceEqual(expected)) return false;
        return !value.TryFormat(chars.Slice(1), out n, format, provider) && n == 0 &&
            !value.TryFormat(bytes.Slice(1), out n, format, provider) && n == 0;
    }

    public static int Main()
    {
        if (!Magnitudes(long.MinValue, long.MaxValue, long.MinValue, long.MaxValue) ||
            !Magnitudes(-7, 7, 7, -7) || !Magnitudes(1u, 3u, 3u, 1u) ||
            !Magnitudes('b', 'a', 'b', 'a') || !Magnitudes(3.5m, -3.5m, 3.5m, -3.5m)) return 1;
        Half signal = BitConverter.UInt16BitsToHalf(0x7C01);
        if (!double.IsNegative(double.MinMagnitude(0.0, -0.0)) ||
            float.IsNegative(float.MaxMagnitude(-0f, 0f)) ||
            !NaNs(Half.NaN, Half.One) || !NaNs(double.NaN, -3.0) || !NaNs(float.NaN, 4f) ||
            BitConverter.HalfToUInt16Bits(Half.MinMagnitude(signal, Half.One)) != 0x7E01 ||
            BitConverter.HalfToUInt16Bits(Half.MaxMagnitudeNumber(signal, Half.NaN)) != 0x7C01) return 2;

        BigInteger big = BigInteger.Parse("123456789012345678901234567890");
        if (!Magnitudes(-big, big, big, -big) ||
            !Magnitudes(big, -big - 1, -big - 1, big)) return 3;

        var symbols = new NumberFormatInfo { NegativeSign = "−", NumberDecimalSeparator = "," };
        if (!Format(-42, "D4", symbols, "−0042", "−0042"u8) ||
            !Format('é', "X", symbols, "é", "é"u8) ||
            !Format(12.5, "F2", symbols, "12,50", "12,50"u8)) return 4;
        if (!Format(-big, "G", symbols, "−123456789012345678901234567890",
            "−123456789012345678901234567890"u8) ||
            !Format((BigInteger)(-17), "B", symbols, "101111", "101111"u8) ||
            !Format((BigInteger)255, "X", symbols, "0FF", "0FF"u8) ||
            big.ToString("E2", symbols) != "1,23E+029") return 5;

        Span<byte> output = stackalloc byte[150];
        if (!42.TryFormat(output, out int count, "D150", symbols) || count != 150 ||
            output[0] != '0' || output[148] != '4' || output[149] != '2') return 6;
        Console.WriteLine("PASS numeric formatting");
        return 0;
    }
}
