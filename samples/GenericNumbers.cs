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

    public static int Main()
    {
        if (Sum(Parse<int>("41"), Bytes<int>("1"u8)) != 42) return 1;
        if (Sum(Span<decimal>("1.5"), Bytes<decimal>("0.5"u8)) != 2m) return 2;
        if (Span<DateOnly>("2026-12-20").Day != 20) return 3;
        if (ClampSum(-12, 4, 15) != 15 || ClampSum(-1.5, 1.0, 5.0) != 2.5) return 4;
        Console.WriteLine("PASS generic numbers");
        return 0;
    }
}
