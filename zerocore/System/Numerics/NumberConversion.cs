using System.Runtime.CompilerServices;

namespace System.Numerics;

internal enum Conversion { Checked, Saturating, Truncating }

// Closed generic calls let the compiler discard cases for other source types.
// Every reinterpretation below is guarded by an exact type comparison.
internal static class NumberConversion
{
    private static bool Signed<T>() => typeof(T) == typeof(int) || typeof(T) == typeof(long) ||
        typeof(T) == typeof(short) || typeof(T) == typeof(sbyte) || typeof(T) == typeof(nint);

    private static long ReadSigned<T>(T value)
    {
        if (typeof(T) == typeof(int)) return Unsafe.As<T, int>(ref value);
        if (typeof(T) == typeof(long)) return Unsafe.As<T, long>(ref value);
        if (typeof(T) == typeof(short)) return Unsafe.As<T, short>(ref value);
        if (typeof(T) == typeof(sbyte)) return Unsafe.As<T, sbyte>(ref value);
        if (typeof(T) == typeof(nint)) return Unsafe.As<T, nint>(ref value);
        throw new NotSupportedException();
    }

    private static ulong ReadUnsigned<T>(T value)
    {
        if (typeof(T) == typeof(uint)) return Unsafe.As<T, uint>(ref value);
        if (typeof(T) == typeof(ulong)) return Unsafe.As<T, ulong>(ref value);
        if (typeof(T) == typeof(ushort)) return Unsafe.As<T, ushort>(ref value);
        if (typeof(T) == typeof(char)) return Unsafe.As<T, char>(ref value);
        if (typeof(T) == typeof(byte)) return Unsafe.As<T, byte>(ref value);
        if (typeof(T) == typeof(nuint)) return Unsafe.As<T, nuint>(ref value);
        throw new NotSupportedException();
    }

    private static bool Floating<T>() => typeof(T) == typeof(double) ||
        typeof(T) == typeof(float) || typeof(T) == typeof(Half);

    private static ulong Outside(Conversion mode, ulong limit) =>
        mode == Conversion.Checked ? throw new OverflowException() : limit;

    // The native float and double casts to small types go through int.
    // Half and decimal saturate at the destination width instead. A user's own
    // integer gets the source as it is: it may take a float but no double.
    internal static TInteger Native<TFloat, TInteger>(TFloat value)
        where TFloat : INumberBase<TFloat> where TInteger : IBinaryInteger<TInteger> =>
        typeof(TInteger) == typeof(sbyte) || typeof(TInteger) == typeof(byte) ||
        typeof(TInteger) == typeof(short) || typeof(TInteger) == typeof(ushort) ||
        typeof(TInteger) == typeof(char)
            ? TInteger.CreateTruncating(int.CreateSaturating(value))
            : TInteger.CreateSaturating(value);

    // Return the low bits for the final unchecked cast. Only integer sources
    // wrap in truncating mode. Fractions always truncate toward zero first.
    internal static ulong Integer<T>(T value, long min, ulong max, Conversion mode)
    {
        if (typeof(T) == typeof(BigInteger))
            return Unsafe.As<T, BigInteger>(ref value).IntegerBits(min, max, mode);
        if (typeof(T) == typeof(decimal))
        {
            decimal d = decimal.Truncate(Unsafe.As<T, decimal>(ref value));
            if (d < min) return Outside(mode, unchecked((ulong)min));
            if (d > max) return Outside(mode, max);
            return d < 0 ? unchecked((ulong)(long)d) : (ulong)d;
        }
        if (Floating<T>())
        {
            double d = Math.Truncate(Double(value));
            if (double.IsNaN(d)) return Outside(mode, 0);
            if (d < min) return Outside(mode, unchecked((ulong)min));
            // The exclusive power-of-two bound stays exact even for ulong.
            if (d >= (double)max + 1) return Outside(mode, max);
            return d < 0 ? unchecked((ulong)(long)d) : (ulong)d;
        }
        if (Signed<T>())
        {
            long n = ReadSigned(value);
            if (mode == Conversion.Truncating) return unchecked((ulong)n);
            ulong result = NumberBounds.Saturate(n, min, max);
            if (mode == Conversion.Checked && result != unchecked((ulong)n))
                throw new OverflowException();
            return result;
        }
        ulong u = ReadUnsigned(value);
        return mode != Conversion.Truncating && u > max ? Outside(mode, max) : u;
    }

    internal static double Double<T>(T value)
    {
        if (typeof(T) == typeof(double)) return Unsafe.As<T, double>(ref value);
        if (typeof(T) == typeof(float)) return Unsafe.As<T, float>(ref value);
        if (typeof(T) == typeof(Half)) return (double)Unsafe.As<T, Half>(ref value);
        if (typeof(T) == typeof(decimal)) return (double)Unsafe.As<T, decimal>(ref value);
        if (typeof(T) == typeof(BigInteger)) return Unsafe.As<T, BigInteger>(ref value).AsDouble();
        if (Signed<T>()) return ReadSigned(value);
        return ReadUnsigned(value);
    }

    internal static float Single<T>(T value)
    {
        // Avoid rounding large integers twice via double.
        if (typeof(T) == typeof(long)) return Unsafe.As<T, long>(ref value);
        if (typeof(T) == typeof(ulong)) return Unsafe.As<T, ulong>(ref value);
        if (typeof(T) == typeof(nint)) return Unsafe.As<T, nint>(ref value);
        if (typeof(T) == typeof(nuint)) return Unsafe.As<T, nuint>(ref value);
        if (typeof(T) == typeof(decimal)) return (float)Unsafe.As<T, decimal>(ref value);
        if (typeof(T) == typeof(BigInteger)) return Unsafe.As<T, BigInteger>(ref value).AsSingle();
        return (float)Double(value);
    }

    internal static Half HalfValue<T>(T value)
    {
        double d = Double(value);
        if (typeof(T) == typeof(decimal))
        {
            // Rounding to double may have hit the middle between two halves
            // (always a multiple of 2^-25): step off it, to where the value was.
            double scaled = d * 33554432;
            if (Math.Abs(d) < 65536 && scaled == Math.Truncate(scaled))
            {
                decimal exact = Unsafe.As<T, decimal>(ref value), rounded = (decimal)(long)scaled / 33554432;
                if (exact > rounded) d = double.BitIncrement(d);
                else if (exact < rounded) d = double.BitDecrement(d);
            }
        }
        return (Half)d;
    }

    internal static decimal DecimalValue<T>(T value, Conversion mode)
    {
        if (typeof(T) == typeof(decimal)) return Unsafe.As<T, decimal>(ref value);
        if (typeof(T) == typeof(BigInteger)) return Unsafe.As<T, BigInteger>(ref value).AsDecimal(mode);
        if (Floating<T>())
        {
            double d = Double(value);
            if (mode != Conversion.Checked)
            {
                if (double.IsNaN(d)) return 0.0m;
                if (d >= (double)decimal.MaxValue) return decimal.MaxValue;
                if (d <= (double)decimal.MinValue) return decimal.MinValue;
            }
            return (decimal)d;
        }
        if (Signed<T>()) return ReadSigned(value);
        return ReadUnsigned(value);
    }

    internal static BigInteger Big<T>(T value, Conversion mode)
    {
        if (typeof(T) == typeof(BigInteger)) return Unsafe.As<T, BigInteger>(ref value);
        if (typeof(T) == typeof(decimal))
        {
            Span<int> bits = stackalloc int[4];
            decimal.GetBits(decimal.Truncate(Unsafe.As<T, decimal>(ref value)), bits);
            BigInteger n = ((ulong)(uint)bits[1] << 32) | (uint)bits[0];
            if (bits[2] != 0) n += (BigInteger)(uint)bits[2] << 64;
            return bits[3] < 0 ? -n : n;
        }
        if (Floating<T>())
        {
            double d = Double(value);
            if (mode != Conversion.Checked && double.IsNaN(d)) return BigInteger.Zero;
            if (!double.IsFinite(d)) throw new OverflowException();
            ulong bits = (ulong)BitConverter.DoubleToInt64Bits(d);
            int exponent = (int)((bits >> 52) & 2047) - 1023;
            if (exponent < 0) return BigInteger.Zero;
            BigInteger n = ((bits & 0xfffffffffffffUL) | (1UL << 52));
            n <<= exponent - 52;
            return d < 0 ? -n : n;
        }
        if (Signed<T>()) return new BigInteger(ReadSigned(value));
        return new BigInteger(ReadUnsigned(value));
    }
}
