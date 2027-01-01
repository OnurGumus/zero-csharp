using System;
using System.Globalization;
using System.Numerics;

namespace GenericNumbersSample;

public static class Program
{
    static T Parse<T>(string text) where T : IParsable<T> => T.Parse(text, CultureInfo.InvariantCulture);
    static T Span<T>(ReadOnlySpan<char> text) where T : ISpanParsable<T> => T.Parse(text, CultureInfo.InvariantCulture);
    static T Bytes<T>(ReadOnlySpan<byte> text) where T : IUtf8SpanParsable<T> => T.Parse(text, CultureInfo.InvariantCulture);
    static T Sum<T>(T a, T b) where T : IAdditionOperators<T, T, T>, IAdditiveIdentity<T, T> =>
        T.AdditiveIdentity + a + b;

    static T ClampSum<T>(T a, T b, T max) where T : INumber<T> =>
        T.Clamp(T.Abs(a) + b, T.Zero, max);

    static T Clamp<T>(T x, T min, T max) where T : INumber<T> => T.Clamp(x, min, max);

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

    static bool Limits<T>(T min, T max) where T : IBinaryInteger<T>, IMinMaxValue<T> =>
        min == T.MinValue && max == T.MaxValue && min == T.Zero && max == T.AllBitsSet;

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

    static bool Floating<T>(T x, int sigBytes, int precision, int exponent)
        where T : IFloatingPoint<T>
    {
        if (T.Round(x) != T.CreateChecked(2) || T.Floor(-x) != T.CreateChecked(-3) ||
            T.Round(x, 0, MidpointRounding.AwayFromZero) != T.CreateChecked(3) ||
            T.Truncate(-x) != T.Ceiling(-x) || T.ConvertToInteger<int>(-x) != -2 ||
            T.ConvertToIntegerNative<int>(x) != 2 || T.Pi + T.Pi != T.Tau) return false;
        byte[] buffer = new byte[14];
        int n = x.WriteExponentBigEndian(buffer, 1);
        if (n != x.GetExponentByteCount() || buffer[n] != exponent ||
            x.GetSignificandByteCount() != sigBytes || x.GetSignificandBitLength() != precision)
            return false;
        if (x.TryWriteSignificandBigEndian(new Span<byte>(buffer, 0, sigBytes - 1), out n) ||
            n != 0 || buffer[0] != 0 || buffer[x.GetExponentByteCount()] != exponent) return false;
        if (x.WriteSignificandLittleEndian(buffer, 1) != sigBytes) return false;
        Span<byte> big = stackalloc byte[12];
        if (!x.TryWriteSignificandBigEndian(big, out n) || n != sigBytes) return false;
        for (int i = 0; i < n; i++)
            if (big[i] != buffer[n - i]) return false;
        return precision == 96 ? buffer[1] == 25 : buffer[(precision + 7) / 8] != 0;
    }

    static bool Ieee<T>(int smallest) where T : IFloatingPointIeee754<T>
    {
        T one = T.One, two = one + one, three = two + one;
        if (!T.IsNegative(T.NegativeZero) || T.IsFinite(T.PositiveInfinity) ||
            !T.IsNaN(T.NaN) || !T.IsSubnormal(T.Epsilon) || T.IsNormal(T.Epsilon) ||
            T.IsRealNumber(T.NaN) || T.MaxNumber(one, T.NaN) != one) return false;
        // Native instructions can pick different operands for NaN and tied zeros.
        if (T.MaxNative(-one, two) != two || T.MinNative(-one, two) != -one ||
            T.ClampNative(-one, one, two) != one || T.ClampNative(three, one, two) != two ||
            !T.IsNaN(T.MaxNative(T.NaN, T.NaN)) ||
            !T.IsNegative(T.MinNative(T.NegativeZero, T.NegativeZero))) return false;
        if (T.BitIncrement(T.NegativeZero) != T.Epsilon ||
            !T.IsNegative(T.BitIncrement(-T.Epsilon)) ||
            T.BitDecrement(T.Zero) != -T.Epsilon || T.ILogB(T.Epsilon) != smallest ||
            T.ScaleB(one, smallest) != T.Epsilon || T.ScaleB(one, int.MinValue) != T.Zero ||
            T.ILogB(T.Zero) != int.MinValue || T.ILogB(T.NaN) != int.MaxValue) return false;
        if (T.Sqrt(two * two) != two || T.RootN(-T.CreateChecked(8), 3) != -two ||
            T.Hypot(three, two * two) != T.CreateChecked(5) ||
            T.FusedMultiplyAdd(two, three, -one) != T.CreateChecked(5) ||
            T.Ieee754Remainder(three, two) != -one || T.Lerp(one, three, one / two) != two)
            return false;
        var pair = T.SinCosPi(one / two);
        return pair.SinPi == one && pair.CosPi == T.Zero && T.TanPi(one / two) == T.PositiveInfinity &&
            T.Log2(T.Exp2(three)) == three && T.Pow(two, three) == T.CreateChecked(8) &&
            T.Cosh(T.Zero) == one && T.SinPi(one) == T.Zero;
    }

    static bool Narrow<T>(T x, byte native) where T : IFloatingPoint<T> =>
        T.ConvertToInteger<byte>(x) == 0 && T.ConvertToIntegerNative<byte>(x) == native;

    // The same helpers, called on the types themselves.
    static bool Direct()
    {
        if (int.Max(3, -7) != 3 || int.Min(3, -7) != -7 || int.Clamp(12, 0, 9) != 9 ||
            byte.Max(3, 7) != 7 || sbyte.Min(-3, 7) != -3 || short.Clamp(-5, -2, 2) != -2 ||
            ushort.Max(1, 2) != 2 || uint.Min(1, uint.MaxValue) != 1 ||
            long.Max(long.MinValue, -1) != -1 || ulong.Clamp(5, 6, 7) != 6 ||
            nint.Clamp(5, 1, 3) != 3 || nuint.Max(5, 1) != 5) return false;
        if (int.Sign(int.MinValue) != -1 || long.Sign(long.MaxValue) != 1 || nint.Sign(-5) != -1 ||
            sbyte.Sign(0) != 0 || short.Sign(-1) != -1 || byte.Sign(200) != 1 || ulong.Sign(0) != 0 ||
            !int.IsNegative(-1) || sbyte.IsNegative(1) || !nint.IsNegative(-1)) return false;
        if (int.CopySign(5, -1) != -5 || int.CopySign(-5, 0) != 5 || short.CopySign(0, -1) != 0 ||
            long.CopySign(long.MinValue, -1) != long.MinValue || nint.CopySign(5, -2) != -5 ||
            Catch.Run(() => sbyte.CopySign(sbyte.MinValue, 1)) is not OverflowException) return false;
        if (int.Log10(0) != 0 || int.Log10(int.MaxValue) != 9 || byte.Log10(99) != 1 ||
            uint.Log10(1000) != 3 || ulong.Log10(ulong.MaxValue) != 19 ||
            long.Log10(9999999999) != 9 || nuint.Log10(10) != 1 ||
            Catch.Run(() => short.Log10(-1)) is not ArgumentOutOfRangeException) return false;
        return int.BigMul(int.MinValue, int.MinValue) == 1L << 62 &&
            uint.BigMul(uint.MaxValue, uint.MaxValue) == 18446744065119617025;
    }

    static bool DirectFloating()
    {
        if (double.Max(1, double.NaN) is not double.NaN || double.MaxNumber(1, double.NaN) != 1 ||
            float.MinNumber(float.NaN, 2) != 2 || !Half.IsNaN(Half.MaxNumber(Half.NaN, Half.NaN)) ||
            !double.IsNegative(double.Min(0, -0d)) || float.Max(1, 2) != 2 ||
            double.IsNegative(double.MaxNumber(-0d, 0)) || float.Clamp(5, 1, 3) != 3 ||
            Half.Clamp((Half)5f, Half.One, (Half)2f) != (Half)2f) return false;
        if (double.Abs(-1.5) != 1.5 || float.Abs(-0f) != 0 || double.Sign(-2) != -1 ||
            float.Sign(0.5f) != 1 || Half.Sign(Half.NegativeZero) != 0 ||
            Catch.Run(() => double.Sign(double.NaN)) is not ArithmeticException ||
            double.IsRealNumber(double.NaN) || !float.IsRealNumber(1)) return false;
        // Any estimate is close enough; how close depends on the processor.
        if (double.Abs(double.ReciprocalEstimate(4) - 0.25) > 0.01 ||
            float.Abs(float.ReciprocalSqrtEstimate(4) - 0.5f) > 0.01f ||
            double.MultiplyAddEstimate(2, 3, 4) != 10 || float.MultiplyAddEstimate(2, 3, 4) != 10 ||
            Half.MultiplyAddEstimate((Half)2f, (Half)3f, Half.One) != (Half)7f ||
            Half.MultiplicativeIdentity != Half.One) return false;
        return double.ConvertToInteger<byte>(300.7) == 255 &&
            double.ConvertToIntegerNative<byte>(300.7) == 44 &&
            float.ConvertToIntegerNative<sbyte>(300.7f) == 44 &&
            Half.ConvertToIntegerNative<sbyte>((Half)300.7f) == 127 &&
            decimal.ConvertToIntegerNative<sbyte>(-300.7m) == -128 &&
            double.ConvertToIntegerNative<ulong>(3.5) == 3 &&
            decimal.ConvertToInteger<int>(-3.5m) == -3;
    }

    public static int Main()
    {
        if (Sum(Parse<int>("41"), Bytes<int>("1"u8)) != 42) return 1;
        if (Sum(Span<decimal>("1.5"), Bytes<decimal>("0.5"u8)) != 2m) return 2;
        if (Span<DateOnly>("2026-12-20").Day != 20 ||
            Parse<TimeOnly>("09:45") != new TimeOnly(9, 45) ||
            Span<TimeOnly>("17:30:12") != new TimeOnly(17, 30, 12)) return 3;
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
        if (!Floating(2.5m, 12, 96, 94) || !Floating((Half)2.5f, 2, 11, 1) ||
            !Floating(2.5f, 4, 24, 1) || !Floating(2.5d, 8, 53, 1)) return 12;
        if (!Ieee<Half>(-24) || !Ieee<float>(-149) || !Ieee<double>(-1074)) return 13;
        // A separately rounded product would lose the low bit and give zero.
        double delta = double.ScaleB(1, -27);
        if (double.FusedMultiplyAdd(1 + delta, 1 - delta, -1) != -delta * delta) return 14;
        if (!Narrow(-3.5d, 253) || !Narrow(-3.5f, 253) ||
            !Narrow((Half)(-3.5f), 0) || !Narrow(-3.5m, 0)) return 15;
        Half small = (Half)0.0001f;
        if (Half.LogP1(small) == Half.Zero || Half.ExpM1(small) == Half.Zero) return 16;
        if (!Limits(nuint.MinValue, nuint.MaxValue)) return 17;
        // Unlike Math.Clamp, T.Clamp looks at NaN bounds and the sign of zero.
        if (!double.IsNaN(Clamp(5d, 0, double.NaN)) || !float.IsNaN(Clamp(5f, float.NaN, 6)) ||
            !Half.IsNaN(Clamp(Half.One, Half.Zero, Half.NaN)) ||
            !double.IsPositive(Clamp(-0d, 0d, 1)) || !float.IsNegative(Clamp(0f, -1, -0f)))
            return 18;
        // Just above the middle of two halves, and too close to it for a double.
        if (Half.CreateChecked(2049.0000000000001m) != (Half)2050f ||
            Half.CreateChecked(2049m) != (Half)2048f ||
            Half.CreateChecked(-2050.9999999999999m) != (Half)(-2050f)) return 19;
        // Zero with the scale that converting a double gives it.
        if (decimal.CreateSaturating(double.NaN).ToString(CultureInfo.InvariantCulture) != "0.0") return 20;
        if (!Direct()) return 21;
        if (!DirectFloating()) return 22;
        Console.WriteLine("PASS generic numbers");
        return 0;
    }
}
