#nullable enable annotations
using System;
using System.Globalization;
using System.Numerics;

namespace NumericParsingSample;

public static class Program
{
    static T Bytes<T>(ReadOnlySpan<byte> text) where T : IUtf8SpanParsable<T> =>
        T.Parse(text, CultureInfo.InvariantCulture);

    static TTo ClampTo<TTo, TFrom>(TFrom value)
        where TTo : INumberBase<TTo> where TFrom : INumberBase<TFrom>
        => TTo.CreateSaturating(value);

    static T Checked<T, U>(U value) where T : INumberBase<T> where U : INumberBase<U> =>
        T.CreateChecked(value);
    static T Truncate<T, U>(U value) where T : INumberBase<T> where U : INumberBase<U> =>
        T.CreateTruncating(value);

    static bool Styled<T>(T expected, NumberStyles style) where T : INumberBase<T> =>
        T.Parse("42", style, null) == expected && T.Parse("42".AsSpan(), style, null) == expected &&
        T.Parse("42"u8, style, null) == expected &&
        T.TryParse("42", style, null, out var x) && x == expected &&
        T.TryParse("42".AsSpan(), style, null, out x) && x == expected &&
        T.TryParse("42"u8, style, null, out x) && x == expected;

    static bool Prefix<T>(string text, NumberStyles style, T expected, int length) where T : INumberBase<T> =>
        T.TryParsePartial(text, style, CultureInfo.InvariantCulture, out var x, out int n) &&
        n == length && x == expected &&
        T.TryParsePartial(text.AsSpan(), style, CultureInfo.InvariantCulture, out x, out n) &&
        n == length && x == expected;

    static bool Format<T>(T value) where T : INumberBase<T>
    {
        Span<byte> output = stackalloc byte[3];
        return T.MaxMagnitude(value, T.One) == value &&
            value.TryFormat(output, out int count, "D2", CultureInfo.InvariantCulture) &&
            count == 3 && output.SequenceEqual("-02"u8);
    }

    public static int Main()
    {
        if (Checked<Units, int>(42).Value != 42 || ClampTo<Units, int>(300).Value != 127 ||
            Truncate<Units, int>(255).Value != -1 || Checked<Units, Units>(Units.One) != Units.One)
            return 1;
        var negative = new Units(-2);
        if (int.CreateChecked(negative) != -2 || byte.CreateSaturating(negative) != 0 ||
            byte.CreateTruncating(negative) != 254 || BigInteger.CreateChecked(negative) != -2)
            return 2;
        if (!Styled(new Units(66), NumberStyles.HexNumber) || !Styled(42m, NumberStyles.Number) ||
            !Styled(66, NumberStyles.HexNumber) || !Styled(new BigInteger(42), NumberStyles.Integer))
            return 3;
        if (!Prefix(" -42 ,", NumberStyles.Integer, -42, 5) ||
            !Prefix("1.5e+2x", NumberStyles.Float, 150d, 6) ||
            !Prefix("12e+", NumberStyles.Float, 12f, 2) ||
            !Prefix("FF!", NumberStyles.HexNumber, BigInteger.MinusOne, 2)) return 4;
        if (byte.TryParsePartial("256x", NumberStyles.Integer, null, out var b, out int used) ||
            b != 0 || used != 0 || int.TryParsePartial("1.5", NumberStyles.Number, CultureInfo.InvariantCulture, out _, out used) ||
            used != 0) return 5;
        if (!decimal.TryParsePartial("¤12.5!"u8, NumberStyles.Currency, CultureInfo.InvariantCulture,
            out var price, out used) || price != 12.5m || used != 6) return 6;
        if (BigInteger.Parse("0FF", NumberStyles.HexNumber) != 255 ||
            BigInteger.Parse("10111"u8, NumberStyles.BinaryNumber) != -9 ||
            BigInteger.Parse("123.45e12", NumberStyles.Float, CultureInfo.InvariantCulture) != 123450000000000L)
            return 7;
        if (Bytes<char>("é"u8) != 'é' || Bytes<Units>("42"u8).Value != 42) return 8;
        var symbols = new NumberFormatInfo { NegativeSign = "−", PositiveInfinitySymbol = "∞" };
        if (!int.TryParsePartial("−12x"u8, NumberStyles.Integer, symbols, out int signed, out used) ||
            signed != -12 || used != 5) return 9;
        if (!double.TryParsePartial("∞"u8, NumberStyles.Float, symbols, out double inf, out used) ||
            !double.IsPositiveInfinity(inf) || used != 3) return 10;
        if (!Format(negative)) return 11;
        Console.WriteLine("PASS numeric parsing");
        return 0;
    }
}

// A small user-defined number. The core library has no special case for it.
// Only its hooks know how to convert its signed byte to and from other types.
readonly struct Units(sbyte value) : INumberBase<Units>
{
    public sbyte Value { get; } = value;
    public static Units Zero => new(0);
    public static Units One => new(1);
    public static Units AdditiveIdentity => Zero;
    public static Units MultiplicativeIdentity => One;
    public static int Radix => 2;
    public static Units operator +(Units x, Units y) => new((sbyte)(x.Value + y.Value));
    public static Units operator -(Units x, Units y) => new((sbyte)(x.Value - y.Value));
    public static Units operator *(Units x, Units y) => new((sbyte)(x.Value * y.Value));
    public static Units operator /(Units x, Units y) => new((sbyte)(x.Value / y.Value));
    public static Units operator +(Units x) => x;
    public static Units operator -(Units x) => new((sbyte)-x.Value);
    public static Units operator ++(Units x) => x + One;
    public static Units operator --(Units x) => x - One;
    public static bool operator ==(Units x, Units y) => x.Value == y.Value;
    public static bool operator !=(Units x, Units y) => x.Value != y.Value;
    public bool Equals(Units other) => this == other;
    public override bool Equals(object? obj) => obj is Units other && Equals(other);
    public override int GetHashCode() => Value;
    public static Units Abs(Units x) => new(checked((sbyte)Math.Abs((int)x.Value)));
    public static bool IsCanonical(Units x) => true;
    public static bool IsComplexNumber(Units x) => false;
    public static bool IsImaginaryNumber(Units x) => false;
    public static bool IsFinite(Units x) => true;
    public static bool IsInfinity(Units x) => false;
    public static bool IsInteger(Units x) => true;
    public static bool IsNaN(Units x) => false;
    public static bool IsNegativeInfinity(Units x) => false;
    public static bool IsPositiveInfinity(Units x) => false;
    public static bool IsRealNumber(Units x) => true;
    public static bool IsSubnormal(Units x) => false;
    public static bool IsNormal(Units x) => x != Zero;
    public static bool IsZero(Units x) => x == Zero;
    public static bool IsNegative(Units x) => x.Value < 0;
    public static bool IsPositive(Units x) => x.Value >= 0;
    public static bool IsEvenInteger(Units x) => (x.Value & 1) == 0;
    public static bool IsOddInteger(Units x) => !IsEvenInteger(x);
    public static Units MaxMagnitude(Units x, Units y) =>
        Math.Abs((int)x.Value) == Math.Abs((int)y.Value) ? (x.Value > y.Value ? x : y) :
        Math.Abs((int)x.Value) > Math.Abs((int)y.Value) ? x : y;
    public static Units MinMagnitude(Units x, Units y) => MaxMagnitude(x, y) == x ? y : x;
    public static Units MaxMagnitudeNumber(Units x, Units y) => MaxMagnitude(x, y);
    public static Units MinMagnitudeNumber(Units x, Units y) => MinMagnitude(x, y);

    public string ToString(string? format, IFormatProvider? provider) => Value.ToString(format, provider);
    public bool TryFormat(Span<char> dest, out int written, ReadOnlySpan<char> format, IFormatProvider? provider) =>
        Value.TryFormat(dest, out written, format, provider);
    public static Units Parse(string s, IFormatProvider? p) => new(sbyte.Parse(s, p));
    public static Units Parse(ReadOnlySpan<char> s, IFormatProvider? p) => new(sbyte.Parse(s, p));
    public static Units Parse(string s, NumberStyles style, IFormatProvider? p) => new(sbyte.Parse(s, style, p));
    public static Units Parse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider? p) => new(sbyte.Parse(s, style, p));
    public static bool TryParse(string? s, IFormatProvider? p, out Units x) =>
        TryParse(s, NumberStyles.Integer, p, out x);
    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? p, out Units x) =>
        TryParse(s, NumberStyles.Integer, p, out x);
    public static bool TryParse(string? s, NumberStyles style, IFormatProvider? p, out Units x)
    {
        bool ok = sbyte.TryParse(s, style, p, out var n);
        x = new Units(n);
        return ok;
    }
    public static bool TryParse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider? p, out Units x)
    {
        bool ok = sbyte.TryParse(s, style, p, out var n);
        x = new Units(n);
        return ok;
    }

    static bool INumberBase<Units>.TryConvertFromChecked<T>(T value, out Units result)
    {
        if (typeof(T) != typeof(int)) { result = default; return false; }
        result = new Units(sbyte.CreateChecked(value));
        return true;
    }

    static bool INumberBase<Units>.TryConvertToChecked<T>(Units value, out T result)
    {
        result = T.CreateChecked(value.Value);
        return true;
    }

    static bool INumberBase<Units>.TryConvertFromSaturating<T>(T value, out Units result)
    {
        if (typeof(T) != typeof(int)) { result = default; return false; }
        result = new Units(sbyte.CreateSaturating(value));
        return true;
    }

    static bool INumberBase<Units>.TryConvertToSaturating<T>(Units value, out T result)
    {
        result = T.CreateSaturating(value.Value);
        return true;
    }

    static bool INumberBase<Units>.TryConvertFromTruncating<T>(T value, out Units result)
    {
        if (typeof(T) != typeof(int)) { result = default; return false; }
        result = new Units(sbyte.CreateTruncating(value));
        return true;
    }

    static bool INumberBase<Units>.TryConvertToTruncating<T>(Units value, out T result)
    {
        result = T.CreateTruncating(value.Value);
        return true;
    }
}
