using System.Numerics;
using System.Numerics.Tensors;

namespace System;

public partial struct Decimal : IFloatingPoint<decimal>
{
    public static TInteger ConvertToInteger<TInteger>(decimal value) where TInteger : IBinaryInteger<TInteger> =>
        TInteger.CreateSaturating(value);
    public static TInteger ConvertToIntegerNative<TInteger>(decimal value) where TInteger : IBinaryInteger<TInteger> =>
        TInteger.CreateSaturating(value);

    static decimal IFloatingPointConstants<decimal>.E => 2.7182818284590452353602874714m;
    static decimal IFloatingPointConstants<decimal>.Pi => 3.1415926535897932384626433833m;
    static decimal IFloatingPointConstants<decimal>.Tau => 6.2831853071795864769252867666m;

    int IFloatingPoint<decimal>.GetExponentByteCount() => 1;
    int IFloatingPoint<decimal>.GetExponentShortestBitLength() => 7;
    int IFloatingPoint<decimal>.GetSignificandBitLength() => 96;
    int IFloatingPoint<decimal>.GetSignificandByteCount() => 12;
    bool IFloatingPoint<decimal>.TryWriteExponentBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)(95 - Scale)), 1, true, destination, out bytesWritten);
    bool IFloatingPoint<decimal>.TryWriteExponentLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)(95 - Scale)), 1, false, destination, out bytesWritten);
    bool IFloatingPoint<decimal>.TryWriteSignificandBigEndian(Span<byte> destination, out int bytesWritten) =>
        WriteSignificand(destination, true, out bytesWritten);
    bool IFloatingPoint<decimal>.TryWriteSignificandLittleEndian(Span<byte> destination, out int bytesWritten) =>
        WriteSignificand(destination, false, out bytesWritten);

    // The decimal significand is the unscaled 96-bit magnitude.
    private bool WriteSignificand(Span<byte> destination, bool bigEndian, out int written)
    {
        if (destination.Length < 12) { written = 0; return false; }
        BinaryIntegerBytes.TryWrite(_hi32, 4, bigEndian, destination.Slice(bigEndian ? 0 : 8), out _);
        BinaryIntegerBytes.TryWrite(_lo64, 8, bigEndian, destination.Slice(bigEndian ? 4 : 0), out _);
        written = 12;
        return true;
    }
}

public partial struct Half : IFloatingPointIeee754<Half>
{
    public static int Sign(Half value) => Math.Sign((float)value);
    public static Half MaxNumber(Half x, Half y) => IsNaN(y) ? x : IsNaN(x) ? y : Max(x, y);
    public static Half MinNumber(Half x, Half y) => IsNaN(y) ? x : IsNaN(x) ? y : Min(x, y);
    public static bool IsRealNumber(Half value) => !IsNaN(value);
    public static Half MultiplyAddEstimate(Half left, Half right, Half addend) =>
        (Half)((float)left * (float)right + (float)addend);
    public static Half ReciprocalEstimate(Half x) => One / x;
    public static Half ReciprocalSqrtEstimate(Half x) => One / Sqrt(x);
    public static TInteger ConvertToInteger<TInteger>(Half value) where TInteger : IBinaryInteger<TInteger> =>
        TInteger.CreateSaturating(value);
    public static TInteger ConvertToIntegerNative<TInteger>(Half value) where TInteger : IBinaryInteger<TInteger> =>
        TInteger.CreateSaturating(value);

    int IFloatingPoint<Half>.GetExponentByteCount() => 1;
    int IFloatingPoint<Half>.GetExponentShortestBitLength() => FloatingBits.ExponentLength(FloatingBits.Binary16.Exponent(_value));
    int IFloatingPoint<Half>.GetSignificandBitLength() => 11;
    int IFloatingPoint<Half>.GetSignificandByteCount() => 2;
    bool IFloatingPoint<Half>.TryWriteExponentBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)(FloatingBits.Binary16.Exponent(_value))), 1, true, destination, out bytesWritten);
    bool IFloatingPoint<Half>.TryWriteExponentLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)(FloatingBits.Binary16.Exponent(_value))), 1, false, destination, out bytesWritten);
    bool IFloatingPoint<Half>.TryWriteSignificandBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(FloatingBits.Binary16.Significand(_value), 2, true, destination, out bytesWritten);
    bool IFloatingPoint<Half>.TryWriteSignificandLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(FloatingBits.Binary16.Significand(_value), 2, false, destination, out bytesWritten);

    public static int ILogB(Half x) => FloatingBits.Binary16.ILogB(x._value);
    public static Half BitIncrement(Half x) =>
        new Half((ushort)FloatingBits.Binary16.Step(x._value, true));
    public static Half BitDecrement(Half x) =>
        new Half((ushort)FloatingBits.Binary16.Step(x._value, false));
    public static Half ScaleB(Half x, int n) =>
        new Half((ushort)FloatingBits.Binary16.ScaleB(x._value, n));
    public static Half FusedMultiplyAdd(Half left, Half right, Half addend) =>
        new Half((ushort)FloatingBits.Binary16.FusedMultiplyAdd(left._value, right._value, addend._value));

    public static Half Round(Half x) => (Half)MathF.Round((float)x);
    public static Half Round(Half x, int digits) => (Half)MathF.Round((float)x, digits);
    public static Half Round(Half x, MidpointRounding mode) => (Half)MathF.Round((float)x, mode);
    public static Half Round(Half x, int digits, MidpointRounding mode) =>
        (Half)MathF.Round((float)x, digits, mode);
    public static Half Ceiling(Half x) => (Half)MathF.Ceiling((float)x);
    public static Half Floor(Half x) => (Half)MathF.Floor((float)x);
    public static Half Truncate(Half x) => (Half)MathF.Truncate((float)x);
    public static Half CopySign(Half value, Half sign) =>
        new Half((ushort)((value._value & ~SignMask) | (sign._value & SignMask)));
    public static Half Ieee754Remainder(Half left, Half right) =>
        (Half)MathF.IEEERemainder((float)left, (float)right);

    public static Half Exp(Half x) => (Half)MathF.Exp((float)x);
    public static Half Log(Half x) => (Half)MathF.Log((float)x);
    public static Half Log10(Half x) => (Half)MathF.Log10((float)x);
    public static Half Sqrt(Half x) => (Half)MathF.Sqrt((float)x);
    public static Half Cbrt(Half x) => (Half)MathF.Cbrt((float)x);
    public static Half Acosh(Half x) => (Half)MathF.Acosh((float)x);
    public static Half Asinh(Half x) => (Half)MathF.Asinh((float)x);
    public static Half Atanh(Half x) => (Half)MathF.Atanh((float)x);
    public static Half Cosh(Half x) => (Half)MathF.Cosh((float)x);
    public static Half Sinh(Half x) => (Half)MathF.Sinh((float)x);
    public static Half Tanh(Half x) => (Half)MathF.Tanh((float)x);
    public static Half Acos(Half x) => (Half)MathF.Acos((float)x);
    public static Half Asin(Half x) => (Half)MathF.Asin((float)x);
    public static Half Atan(Half x) => (Half)MathF.Atan((float)x);
    public static Half Cos(Half x) => (Half)MathF.Cos((float)x);
    public static Half Sin(Half x) => (Half)MathF.Sin((float)x);
    public static Half Tan(Half x) => (Half)MathF.Tan((float)x);
    public static Half Log(Half x, Half newBase) => (Half)MathF.Log((float)x, (float)newBase);
    public static Half Pow(Half x, Half y) => (Half)MathF.Pow((float)x, (float)y);
    public static Half Atan2(Half y, Half x) => (Half)MathF.Atan2((float)y, (float)x);
    public static Half Hypot(Half x, Half y) => (Half)ScalarF.Hypot((float)x, (float)y);

    public static Half Exp2(Half x) => (Half)ScalarF.Exp2((float)x);
    public static Half Exp10(Half x) => (Half)ScalarF.Exp10((float)x);
    public static Half RootN(Half x, int n) => (Half)ScalarF.RootN((float)x, n);
    public static Half AcosPi(Half x) => (Half)ScalarF.AcosPi((float)x);
    public static Half AsinPi(Half x) => (Half)ScalarF.AsinPi((float)x);
    public static Half AtanPi(Half x) => (Half)ScalarF.AtanPi((float)x);
    public static Half Atan2Pi(Half y, Half x) => (Half)ScalarF.Atan2Pi((float)y, (float)x);
    public static Half SinPi(Half x) => (Half)ScalarF.SinPi((float)x);
    public static Half CosPi(Half x) => (Half)ScalarF.CosPi((float)x);
    public static Half TanPi(Half x) => (Half)ScalarF.TanPi((float)x);
    public static Half DegreesToRadians(Half degrees) => (Half)ScalarF.DegreesToRadians((float)degrees);
    public static Half RadiansToDegrees(Half radians) => (Half)ScalarF.RadiansToDegrees((float)radians);
    // Round once to Half after the addition or subtraction near zero.
    public static Half Lerp(Half value1, Half value2, Half amount) =>
        (Half)float.Lerp((float)value1, (float)value2, (float)amount);
    public static Half ExpM1(Half x) => (Half)float.ExpM1((float)x);
    public static Half Exp2M1(Half x) => (Half)float.Exp2M1((float)x);
    public static Half Exp10M1(Half x) => (Half)float.Exp10M1((float)x);
    public static Half LogP1(Half x) => (Half)float.LogP1((float)x);
    public static Half Log2P1(Half x) => (Half)float.Log2P1((float)x);
    public static Half Log10P1(Half x) => (Half)float.Log10P1((float)x);
    public static (Half Sin, Half Cos) SinCos(Half x) => (Sin(x), Cos(x));
    public static (Half SinPi, Half CosPi) SinCosPi(Half x) => (SinPi(x), CosPi(x));
}

public partial struct Single : IFloatingPointIeee754<float>
{
    public static int Sign(float value) => MathF.Sign(value);
    public static float MaxNumber(float x, float y) => IsNaN(y) ? x : IsNaN(x) ? y : Max(x, y);
    public static float MinNumber(float x, float y) => IsNaN(y) ? x : IsNaN(x) ? y : Min(x, y);
    public static bool IsRealNumber(float value) => !IsNaN(value);
    public static float MultiplyAddEstimate(float left, float right, float addend) => left * right + addend;
    public static float ReciprocalEstimate(float x) => 1 / x;
    public static float ReciprocalSqrtEstimate(float x) => 1 / Sqrt(x);
    public static TInteger ConvertToInteger<TInteger>(float value) where TInteger : IBinaryInteger<TInteger> =>
        TInteger.CreateSaturating(value);
    public static TInteger ConvertToIntegerNative<TInteger>(float value) where TInteger : IBinaryInteger<TInteger> =>
        NumberConversion.Native<float, TInteger>(value);

    static float IFloatingPointConstants<float>.E => E;
    static float IFloatingPointConstants<float>.Pi => Pi;
    static float IFloatingPointConstants<float>.Tau => Tau;
    static float IFloatingPointIeee754<float>.Epsilon => Epsilon;
    static float IFloatingPointIeee754<float>.NaN => NaN;
    static float IFloatingPointIeee754<float>.NegativeInfinity => NegativeInfinity;
    static float IFloatingPointIeee754<float>.NegativeZero => NegativeZero;
    static float IFloatingPointIeee754<float>.PositiveInfinity => PositiveInfinity;

    int IFloatingPoint<float>.GetExponentByteCount() => 1;
    int IFloatingPoint<float>.GetExponentShortestBitLength() => FloatingBits.ExponentLength(FloatingBits.Binary32.Exponent(Bits(this)));
    int IFloatingPoint<float>.GetSignificandBitLength() => 24;
    int IFloatingPoint<float>.GetSignificandByteCount() => 4;
    bool IFloatingPoint<float>.TryWriteExponentBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)(FloatingBits.Binary32.Exponent(Bits(this)))), 1, true, destination, out bytesWritten);
    bool IFloatingPoint<float>.TryWriteExponentLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)(FloatingBits.Binary32.Exponent(Bits(this)))), 1, false, destination, out bytesWritten);
    bool IFloatingPoint<float>.TryWriteSignificandBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(FloatingBits.Binary32.Significand(Bits(this)), 4, true, destination, out bytesWritten);
    bool IFloatingPoint<float>.TryWriteSignificandLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(FloatingBits.Binary32.Significand(Bits(this)), 4, false, destination, out bytesWritten);

    public static int ILogB(float x) => FloatingBits.Binary32.ILogB(Bits(x));
    public static float BitIncrement(float x) =>
        BitConverter.UInt32BitsToSingle((uint)FloatingBits.Binary32.Step(Bits(x), true));
    public static float BitDecrement(float x) =>
        BitConverter.UInt32BitsToSingle((uint)FloatingBits.Binary32.Step(Bits(x), false));
    public static float ScaleB(float x, int n) =>
        BitConverter.UInt32BitsToSingle((uint)FloatingBits.Binary32.ScaleB(Bits(x), n));
    public static float FusedMultiplyAdd(float left, float right, float addend) =>
        BitConverter.UInt32BitsToSingle((uint)FloatingBits.Binary32.FusedMultiplyAdd(Bits(left), Bits(right), Bits(addend)));

    public static float Round(float x) => MathF.Round(x);
    public static float Round(float x, int digits) => MathF.Round(x, digits);
    public static float Round(float x, MidpointRounding mode) => MathF.Round(x, mode);
    public static float Round(float x, int digits, MidpointRounding mode) => MathF.Round(x, digits, mode);
    public static float Ceiling(float x) => MathF.Ceiling(x);
    public static float Floor(float x) => MathF.Floor(x);
    public static float Truncate(float x) => MathF.Truncate(x);
    public static float CopySign(float value, float sign) => MathF.CopySign(value, sign);
    public static float Ieee754Remainder(float left, float right) => MathF.IEEERemainder(left, right);

    public static float Exp(float x) => MathF.Exp(x);
    public static float Log(float x) => MathF.Log(x);
    public static float Log10(float x) => MathF.Log10(x);
    public static float Sqrt(float x) => MathF.Sqrt(x);
    public static float Cbrt(float x) => MathF.Cbrt(x);
    public static float Acosh(float x) => MathF.Acosh(x);
    public static float Asinh(float x) => MathF.Asinh(x);
    public static float Atanh(float x) => MathF.Atanh(x);
    public static float Cosh(float x) => MathF.Cosh(x);
    public static float Sinh(float x) => MathF.Sinh(x);
    public static float Tanh(float x) => MathF.Tanh(x);
    public static float Acos(float x) => MathF.Acos(x);
    public static float Asin(float x) => MathF.Asin(x);
    public static float Atan(float x) => MathF.Atan(x);
    public static float Cos(float x) => MathF.Cos(x);
    public static float Sin(float x) => MathF.Sin(x);
    public static float Tan(float x) => MathF.Tan(x);
    public static float Log(float x, float newBase) => MathF.Log(x, newBase);
    public static float Pow(float x, float y) => MathF.Pow(x, y);
    public static float Atan2(float y, float x) => MathF.Atan2(y, x);
    public static float Hypot(float x, float y) => ScalarF.Hypot(x, y);

    public static float Exp2(float x) => ScalarF.Exp2(x);
    public static float Exp10(float x) => ScalarF.Exp10(x);
    public static float RootN(float x, int n) => ScalarF.RootN(x, n);
    public static float AcosPi(float x) => ScalarF.AcosPi(x);
    public static float AsinPi(float x) => ScalarF.AsinPi(x);
    public static float AtanPi(float x) => ScalarF.AtanPi(x);
    public static float Atan2Pi(float y, float x) => ScalarF.Atan2Pi(y, x);
    public static float SinPi(float x) => ScalarF.SinPi(x);
    public static float CosPi(float x) => ScalarF.CosPi(x);
    public static float TanPi(float x) => ScalarF.TanPi(x);
    public static float DegreesToRadians(float degrees) => ScalarF.DegreesToRadians(degrees);
    public static float RadiansToDegrees(float radians) => ScalarF.RadiansToDegrees(radians);
    public static float Lerp(float value1, float value2, float amount) =>
        FusedMultiplyAdd(value1, 1 - amount, value2 * amount);
    public static float ExpM1(float x) => Exp(x) - 1;
    public static float Exp2M1(float x) => Exp2(x) - 1;
    public static float Exp10M1(float x) => Exp10(x) - 1;
    public static float LogP1(float x) => Log(x + 1);
    public static float Log2P1(float x) => Log2(x + 1);
    public static float Log10P1(float x) => Log10(x + 1);
    public static (float Sin, float Cos) SinCos(float x) => (Sin(x), Cos(x));
    public static (float SinPi, float CosPi) SinCosPi(float x) => (SinPi(x), CosPi(x));
}

public partial struct Double : IFloatingPointIeee754<double>
{
    public static int Sign(double value) => Math.Sign(value);
    public static double MaxNumber(double x, double y) => IsNaN(y) ? x : IsNaN(x) ? y : Max(x, y);
    public static double MinNumber(double x, double y) => IsNaN(y) ? x : IsNaN(x) ? y : Min(x, y);
    public static bool IsRealNumber(double value) => !IsNaN(value);
    public static double MultiplyAddEstimate(double left, double right, double addend) => left * right + addend;
    public static double ReciprocalEstimate(double x) => 1 / x;
    public static double ReciprocalSqrtEstimate(double x) => 1 / Sqrt(x);
    public static TInteger ConvertToInteger<TInteger>(double value) where TInteger : IBinaryInteger<TInteger> =>
        TInteger.CreateSaturating(value);
    public static TInteger ConvertToIntegerNative<TInteger>(double value) where TInteger : IBinaryInteger<TInteger> =>
        NumberConversion.Native<double, TInteger>(value);

    static double IFloatingPointConstants<double>.E => E;
    static double IFloatingPointConstants<double>.Pi => Pi;
    static double IFloatingPointConstants<double>.Tau => Tau;
    static double IFloatingPointIeee754<double>.Epsilon => Epsilon;
    static double IFloatingPointIeee754<double>.NaN => NaN;
    static double IFloatingPointIeee754<double>.NegativeInfinity => NegativeInfinity;
    static double IFloatingPointIeee754<double>.NegativeZero => NegativeZero;
    static double IFloatingPointIeee754<double>.PositiveInfinity => PositiveInfinity;

    int IFloatingPoint<double>.GetExponentByteCount() => 2;
    int IFloatingPoint<double>.GetExponentShortestBitLength() => FloatingBits.ExponentLength(FloatingBits.Binary64.Exponent(Bits(this)));
    int IFloatingPoint<double>.GetSignificandBitLength() => 53;
    int IFloatingPoint<double>.GetSignificandByteCount() => 8;
    bool IFloatingPoint<double>.TryWriteExponentBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)(FloatingBits.Binary64.Exponent(Bits(this)))), 2, true, destination, out bytesWritten);
    bool IFloatingPoint<double>.TryWriteExponentLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)(FloatingBits.Binary64.Exponent(Bits(this)))), 2, false, destination, out bytesWritten);
    bool IFloatingPoint<double>.TryWriteSignificandBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(FloatingBits.Binary64.Significand(Bits(this)), 8, true, destination, out bytesWritten);
    bool IFloatingPoint<double>.TryWriteSignificandLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(FloatingBits.Binary64.Significand(Bits(this)), 8, false, destination, out bytesWritten);

    public static int ILogB(double x) => FloatingBits.Binary64.ILogB(Bits(x));
    public static double BitIncrement(double x) =>
        BitConverter.UInt64BitsToDouble(FloatingBits.Binary64.Step(Bits(x), true));
    public static double BitDecrement(double x) =>
        BitConverter.UInt64BitsToDouble(FloatingBits.Binary64.Step(Bits(x), false));
    public static double ScaleB(double x, int n) =>
        BitConverter.UInt64BitsToDouble(FloatingBits.Binary64.ScaleB(Bits(x), n));
    public static double FusedMultiplyAdd(double left, double right, double addend) =>
        BitConverter.UInt64BitsToDouble(FloatingBits.Binary64.FusedMultiplyAdd(Bits(left), Bits(right), Bits(addend)));

    public static double Round(double x) => Math.Round(x);
    public static double Round(double x, int digits) => Math.Round(x, digits);
    public static double Round(double x, MidpointRounding mode) => Math.Round(x, mode);
    public static double Round(double x, int digits, MidpointRounding mode) => Math.Round(x, digits, mode);
    public static double Ceiling(double x) => Math.Ceiling(x);
    public static double Floor(double x) => Math.Floor(x);
    public static double Truncate(double x) => Math.Truncate(x);
    public static double CopySign(double value, double sign) => Math.CopySign(value, sign);
    public static double Ieee754Remainder(double left, double right) => Math.IEEERemainder(left, right);

    public static double Exp(double x) => Math.Exp(x);
    public static double Log(double x) => Math.Log(x);
    public static double Log10(double x) => Math.Log10(x);
    public static double Sqrt(double x) => Math.Sqrt(x);
    public static double Cbrt(double x) => Math.Cbrt(x);
    public static double Acosh(double x) => Math.Acosh(x);
    public static double Asinh(double x) => Math.Asinh(x);
    public static double Atanh(double x) => Math.Atanh(x);
    public static double Cosh(double x) => Math.Cosh(x);
    public static double Sinh(double x) => Math.Sinh(x);
    public static double Tanh(double x) => Math.Tanh(x);
    public static double Acos(double x) => Math.Acos(x);
    public static double Asin(double x) => Math.Asin(x);
    public static double Atan(double x) => Math.Atan(x);
    public static double Cos(double x) => Math.Cos(x);
    public static double Sin(double x) => Math.Sin(x);
    public static double Tan(double x) => Math.Tan(x);
    public static double Log(double x, double newBase) => Math.Log(x, newBase);
    public static double Pow(double x, double y) => Math.Pow(x, y);
    public static double Atan2(double y, double x) => Math.Atan2(y, x);
    public static double Hypot(double x, double y) => Complex.Hypot(x, y);

    public static double Exp2(double x) => Math.Pow(2, x);
    public static double Exp10(double x) => Math.Pow(10, x);
    public static double AcosPi(double x) => Acos(x) / Pi;
    public static double AsinPi(double x) => Asin(x) / Pi;
    public static double AtanPi(double x) => Atan(x) / Pi;
    public static double Atan2Pi(double y, double x) => Atan2(y, x) / Pi;
    public static double Lerp(double value1, double value2, double amount) =>
        FusedMultiplyAdd(value1, 1 - amount, value2 * amount);
    public static double ExpM1(double x) => Exp(x) - 1;
    public static double Exp2M1(double x) => Exp2(x) - 1;
    public static double Exp10M1(double x) => Exp10(x) - 1;
    public static double LogP1(double x) => Log(x + 1);
    public static double Log2P1(double x) => Log2(x + 1);
    public static double Log10P1(double x) => Log10(x + 1);
    public static (double Sin, double Cos) SinCos(double x) => (Sin(x), Cos(x));

    public static double DegreesToRadians(double degrees) => degrees * (Pi / 180);
    public static double RadiansToDegrees(double radians) => radians * (180 / Pi);

    public static double RootN(double x, int n)
    {
        if (n == 0) return NaN;
        bool odd = (n & 1) != 0;
        if (!odd && x < 0) return NaN;
        double magnitude = Math.Abs(x);
        double root = n == 2 ? Math.Sqrt(magnitude) :
            n == 3 ? Math.Cbrt(magnitude) : Math.Pow(magnitude, 1.0 / n);
        return odd ? CopySign(root, x) : root;
    }

    // Reduce in half-turns before multiplying by Pi. Integer and half-integer
    // arguments reach exact zeros even when x is too large to retain a fraction.
    public static (double SinPi, double CosPi) SinCosPi(double x)
    {
        if (!IsFinite(x)) return (NaN, NaN);
        double r = Math.Abs(x) % 2;
        bool odd = r >= 1;
        if (odd) r -= 1;
        if (r == 0) return (CopySign(0, x), odd ? -1 : 1);
        bool reflect = r > 0.5;
        if (reflect) r = 1 - r;
        double angle = (r > 0.25 ? 0.5 - r : r) * Pi;
        double s = Math.Sin(angle), c = Math.Cos(angle);
        if (r > 0.25) (s, c) = (c, s);
        return (odd != IsNegative(x) ? -s : s, r == 0.5 ? 0 : odd != reflect ? -c : c);
    }

    public static double SinPi(double x) => SinCosPi(x).SinPi;
    public static double CosPi(double x) => SinCosPi(x).CosPi;
    public static double TanPi(double x)
    {
        double r = Math.Abs(x) % 1;
        if (r == 0.25 || r == 0.75) return CopySign(1, r == 0.25 ? x : -x);
        var pair = SinCosPi(x);
        return pair.SinPi / pair.CosPi;
    }
}
