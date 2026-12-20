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
        Console.WriteLine("PASS generic numbers");
        return 0;
    }
}
