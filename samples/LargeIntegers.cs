using System;
using System.Numerics;

namespace LargeIntegersSample;

public static class Program
{
    static T Logical<T>(T value, int count) where T : IShiftOperators<T, int, T>
        => value >>> count;

    static T Mask<T>(T value, T mask) where T : IBitwiseOperators<T, T, T>
        => value & ~mask;

    sealed class Refuses : IFormatProvider
    {
        public object? GetFormat(Type? type) => throw new InvalidOperationException();
    }

    static bool Binary<T>(T value) where T : IBinaryInteger<T>, ISignedNumber<T>
    {
        Span<byte> data = stackalloc byte[8];
        return value.GetByteCount() == IntPtr.Size && value.GetShortestBitLength() == 1 &&
            value.TryWriteBigEndian(data, out int n) && n == IntPtr.Size &&
            T.ReadBigEndian(data.Slice(0, n), false) == T.NegativeOne &&
            T.PopCount(value) == T.CreateChecked(32) &&
            T.Log10(T.CreateChecked(10000000000L)) == T.CreateChecked(10);
    }

    static bool SignedRange<T>(T high) where T : INumber<T>
    {
        T low = T.CopySign(high, -T.One);
        return T.IsNegative(low) && low == -high &&
            T.CopySign(low, T.Zero) == high && T.CopySign(T.Zero, low) == T.Zero &&
            T.MinNative(high, low) == low && T.MaxNative(low, high) == high &&
            T.ClampNative(low - T.One, low, high) == low &&
            T.ClampNative(T.One, low, high) == T.One &&
            T.ClampNative(high + T.One, low, high) == high;
    }

    public static int Main()
    {
        var n = BigInteger.Parse("123456789012345678901234567890");
        if ((n * n).ToString() != "15241578753238836750495351562536198787501905199875019052100") return 1;
        if (BigInteger.GreatestCommonDivisor(-n, 90) != 90 ||
            BigInteger.ModPow(-3, 5, 10) != -3 ||
            Math.Abs(BigInteger.Log10(BigInteger.Pow(10, 100)) - 100) > 1e-10 ||
            Math.Abs(BigInteger.Log(256, 2) - 8) > 1e-10) return 30;
        var q = BigInteger.DivRem(-n, 1234567, out var r);
        if (q.ToString() != "-100000072100052632948422" || r != -64616) return 2;
        if (q * 1234567 + r != -n || n * n / n != n || (n - n).Sign != 0) return 3;
        if (BigInteger.Pow(2, 130).ToString() != "1361129467683753853853498429727072845824") return 4;
        if ((long)new BigInteger(long.MinValue) != long.MinValue || BigInteger.TryParse("1x", out _)) return 5;
        // SAFETY: n predates the arena. Only a boolean leaves each round.
        var scratch = Arena.Create();
        nuint before = scratch.Used;
        bool valid = true;
        for (int i = 1; i <= 20; i++)
        {
            unsafe
            {
                using var round = Temporary.Open(scratch);
                var product = n * i;
                valid &= (product - i) / i == n - 1 &&
                    BigInteger.IsNegative(BigInteger.CopySign(product, -n));
            }
            valid &= scratch.Used == before;
        }
        unsafe { scratch.Destroy(); } // SAFETY: all rounds have closed.
        if (!valid) return 6;
        if (!BigInteger.TryParse(" \t-42 \0\0", out var parsed) || parsed != -42 ||
            BigInteger.TryParse("\u00a01", out _) || BigInteger.TryParse("123\0 ", out _)) return 7;
        var high = BigInteger.One << 130;
        var low = BigInteger.One << 65;
        const string combined = "1361129467683753853890391917874491949056";
        if ((high ^ low).ToString() != combined ||
            (high | low) != high + low || Mask(-low, high) != -low - high)
            return 8;
        if (~n != -n - 1 || ((-high - 1) >> 130) != -2 ||
            (high << -65) != low || (low >> -65) != high) return 9;
        int width = IntPtr.Size * 8;
        var top = BigInteger.One << (width - 1);
        if (Logical(BigInteger.MinusOne, 1) != top - 1 ||
            Logical(BigInteger.MinusOne, width) != -1 ||
            Logical((sbyte)-1, 9) != 127 || Logical((short)-1, 16) != -1)
            return 10;
        if (byte.CreateTruncating(-high - 1) != 255 ||
            long.CreateSaturating(high) != long.MaxValue ||
            BigInteger.CreateChecked(-12.75) != -12) return 11;
        if (decimal.CreateChecked(BigInteger.CreateChecked(decimal.MaxValue)) !=
            decimal.MaxValue || double.CreateChecked(high) != Math.Pow(2, 130))
            return 12;
        if (new BigInteger(new byte[0]) != 0 || BigInteger.Zero.GetByteCount() != 1 ||
            BigInteger.MinusOne.GetBitLength() != 0 || (-high).GetBitLength() != 130)
            return 13;
        var signed = new BigInteger(-129).ToByteArray();
        if (signed.Length != 2 || signed[0] != 127 || signed[1] != 255 ||
            new BigInteger(signed) != -129) return 14;
        var bytes = high.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (bytes.Length != 17 || bytes[0] != 4 ||
            new BigInteger(bytes, true, true) != high) return 15;
        Span<byte> buffer = stackalloc byte[3];
        buffer.Fill(42);
        if (new BigInteger(128).TryWriteBytes(buffer.Slice(0, 1), out int count) ||
            count != 0 || buffer[0] != 42) return 16;
        if (!new BigInteger(128).TryWriteBytes(buffer, out count, false, true) ||
            count != 2 || buffer[0] != 0 || buffer[1] != 128 || buffer[2] != 42)
            return 17;
        if (new BigInteger(buffer.Slice(1, 1), true) != 128 ||
            new BigInteger(buffer.Slice(1, 1), false) != -128) return 18;
        if (!Binary(BigInteger.MinusOne) ||
            BigInteger.RotateRight(BigInteger.One, 1) != 2147483648L ||
            BigInteger.RotateLeft(-4294967295L, 1) != -8589934589L ||
            BigInteger.TrailingZeroCount(BigInteger.One << 65) != 65) return 19;
        if (!SignedRange(high) || BigInteger.CopySign(-n, 0) != n ||
            BigInteger.IsNegative(BigInteger.CopySign(0, -n))) return 20;
        // Just above the middle of two floats: rounding to a double first
        // would land on it, and then on the lower one.
        var middle = BigInteger.Parse("18014399583223809");
        if ((float)middle != 18014400656965632f ||
            float.CreateChecked(-middle) != -18014400656965632f ||
            float.CreateSaturating(middle) != 18014400656965632f ||
            float.CreateTruncating(middle) != 18014400656965632f ||
            (float)(middle - 1) != 18014398509481984f) return 21;
        // The minus sign of Swedish, and a hyphen for it.
        var format = new System.Globalization.NumberFormatInfo { NegativeSign = "\u2212" };
        if (BigInteger.Parse("\u221235", format) != -35 || BigInteger.Parse("-35", format) != -35 ||
            BigInteger.TryParse("- 35", format, out _)) return 22;
        // The text of a long number, and nothing else beside it.
        var googol = BigInteger.Parse(new string('7', 3000));
        long allocated = GC.GetTotalAllocatedBytes();
        string digits = googol.ToString();
        long used = GC.GetTotalAllocatedBytes() - allocated;
        if (digits.Length != 3000 || digits[0] != '7' || digits[2999] != '7') return 23;
#if !ZERO_DOTNET
        if (used > 2 * 3000 + 100) return 24;
#endif
        // A style no decimal has is refused before the provider is asked.
        if (Catch.Run(static () => decimal.Parse("1", System.Globalization.NumberStyles.HexNumber, new Refuses()))
                is not ArgumentException ||
            Catch.Run(static () => decimal.TryParse("1", System.Globalization.NumberStyles.HexNumber, new Refuses(), out _))
                is not ArgumentException) return 25;
        Console.WriteLine("PASS large integers");
        return 0;
    }
}
