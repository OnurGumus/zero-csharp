// Test: decimal past arithmetic, against .NET 11's answers: rounding with
// every MidpointRounding (and Math.Round on double, which .NET 11 rounds from
// the exact binary value), Math's and Convert's decimal overloads, the
// conversions to and from double and float (exact, as .NET 11's), and the
// static members (GetBits, Clamp, CopySign, the Is* tests, OLE currency).
// Every expected value is what .NET 11 gives; scripts/decimal-fuzz compares
// the code with .NET's over millions of values, and this checks it compiled
// into a program, on each target.
// Exit code = number of failed checks.
// Build: ./build.sh Decimals

using System;
using System.Runtime.CompilerServices;

namespace DecimalsSample;

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    static void Section(string section)
    {
        Console.WriteLine($"{(s_sectionFailures == 0 ? "PASS" : "FAIL")} {section} ({s_sectionChecks} checks)");
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_failures++;
            s_sectionFailures++;
            Console.WriteLine($"  FAIL: {name}");
        }
    }

    static void Is(string name, string actual, string expected) =>
        Check($"{name}: \"{actual}\", not \"{expected}\"", actual == expected);

    // The bits of a decimal, sign and scale included: 1.5m and 1.50m differ.
    static string Bits(decimal d)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(d, bits);
        return $"{bits[0]:x8} {bits[1]:x8} {bits[2]:x8} {bits[3]:x8}";
    }

    static string Bits(double d) => BitConverter.DoubleToUInt64Bits(d).ToString("X16");
    static string Bits(float f) => BitConverter.SingleToUInt32Bits(f).ToString("X8");

    // Through a static the compiler can't see through, so nothing is
    // computed at build time.
    static bool s_never;
    [MethodImpl(MethodImplOptions.NoInlining)] static decimal M(decimal d) => s_never ? 0 : d;
    [MethodImpl(MethodImplOptions.NoInlining)] static double D(double d) => s_never ? 0 : d;
    [MethodImpl(MethodImplOptions.NoInlining)] static float F(float f) => s_never ? 0 : f;

    public static int Main()
    {
        s_never = false;

        // docs:rounding
        // 2.675 as a double is really 2.67499999999999982236431605997...
        Check("double", Math.Round(2.675, 2) == 2.67);
        // As a decimal it is exactly 2.675: a tie, to the even digit.
        Check("decimal tie", Math.Round(2.675m, 2) == 2.68m);
        Check("decimal tie, even", Math.Round(2.665m, 2) == 2.66m);
        Check("away from zero",
            Math.Round(2.665m, 2, MidpointRounding.AwayFromZero) == 2.67m);
        Check("down", decimal.Round(-2.341m, 2,
            MidpointRounding.ToNegativeInfinity) == -2.35m);
        Check("to an integer", Math.Round(2.5m) == 2m
            && Math.Round(2.5m, MidpointRounding.AwayFromZero) == 3m);
        // docs:end

        Is("ToEven keeps the scale asked", decimal.Round(M(1.20000m), 2).ToString(), "1.20");
        Is("fewer places than asked", decimal.Round(M(1.5m), 4).ToString(), "1.5");
        Is("ToZero", decimal.Round(M(-2.349m), 2, MidpointRounding.ToZero).ToString(), "-2.34");
        Is("ToPositiveInfinity", decimal.Round(M(2.341m), 2, MidpointRounding.ToPositiveInfinity).ToString(), "2.35");
        Is("ToPositiveInfinity, negative", decimal.Round(M(-2.349m), 2, MidpointRounding.ToPositiveInfinity).ToString(), "-2.34");
        Is("negative zero result", Bits(decimal.Round(M(-0.4m), MidpointRounding.ToEven)), "00000000 00000000 00000000 80000000");
        Is("Floor", Math.Floor(M(-1.5m)).ToString(), "-2");
        Is("Ceiling", Math.Ceiling(M(-1.5m)).ToString(), "-1");
        Is("Truncate", Math.Truncate(M(-1.9m)).ToString(), "-1");
        Is("double ToZero, from the exact value", Math.Round(D(75.38), 9, MidpointRounding.ToZero).ToString("R"), "75.379999999");
        Is("double tie", Math.Round(D(0.125), 2).ToString("R"), "0.12");
        Is("double tie away", Math.Round(D(0.125), 2, MidpointRounding.AwayFromZero).ToString("R"), "0.13");
        Is("double AwayFromZero, integer", Math.Round(D(-2.5), MidpointRounding.AwayFromZero).ToString("R"), "-3");
        Is("double, many digits", Math.Round(D(0.1), 30, MidpointRounding.ToZero).ToString("R"), "0.1");
        Is("double, tiny", Math.Round(D(1e-300), 5, MidpointRounding.ToPositiveInfinity).ToString("R"), "1E-05");
        Is("double, negative tiny", Bits(Math.Round(D(-1e-300), 5)), "8000000000000000");
        Is("double, large", Math.Round(D(1e17), 3).ToString("R"), "1E+17");
        Check("double, NaN", double.IsNaN(Math.Round(D(double.NaN), 2)));
        Is("float", MathF.Round(F(1.005f), 2).ToString("R"), "1");
        Is("float up", MathF.Round(F(2.675f), 2, MidpointRounding.ToPositiveInfinity).ToString("R"), "2.68");
        Section("rounding");

        // docs:conversions
        // A double becomes its exact value, to 28 places at most. (Not
        // (decimal)1.23: the compiler converts a constant itself.)
        double rate = 1.23;
        Check("from double",
            (decimal)rate == 1.2299999999999999822364316060m);
        Check("to double", (double)0.1m == 0.1);
        Check("Convert rounds", Convert.ToInt32(2.5m) == 2
            && Convert.ToInt32(3.5m) == 4);
        Check("a cast truncates", (int)3.9m == 3);
        // docs:end

        Is("from float", Bits((decimal)F(0.1f)), Bits(0.100000001490116119384765625m));
        Is("from double, 28 places", Bits((decimal)D(1.0 / 3)), Bits(0.3333333333333333148296162562m));
        Is("from a large double", Bits((decimal)D(1e20)), Bits(100000000000000000000m));
        Is("from a tiny double", Bits((decimal)D(1e-30)), Bits(0m));
        Is("from -0.0", Bits((decimal)D(-0.0)), Bits(0m));
        Is("from 2^-30", Bits((decimal)D(9.313225746154785e-10)), Bits(0.0000000009313225746154785156m));
        Is("to double, correctly rounded", Bits((double)M(0.00000000000000000000774m)), Bits(7.74E-21));
        Is("to double, 1/3", Bits((double)M(1m / 3m)), Bits(1.0 / 3));
        Is("to float", Bits((float)M(1m / 3m)), Bits(1f / 3));
        Is("to double, MaxValue", Bits((double)M(decimal.MaxValue)), Bits(7.922816251426434E+28));
        Is("Convert.ToInt64", Convert.ToInt64(M(-2.5m)).ToString(), "-2");
        Is("Convert.ToByte", Convert.ToByte(M(254.5m)).ToString(), "254");
        Is("Convert.ToDecimal(string)", Convert.ToDecimal("1,234.5").ToString(), "1234.5");
        Is("Convert.ToDecimal(null)", Convert.ToDecimal((string?)null).ToString(), "0");
        Is("Convert.ToDecimal(double)", Convert.ToDecimal(D(0.5)).ToString(), "0.5");
        Check("Convert.ToBoolean", !Convert.ToBoolean(M(0.0m)) && Convert.ToBoolean(M(-0.1m)));
        Is("Convert.ToString", Convert.ToString(M(1.50m)), "1.50");
        Is("decimal.ToInt32 truncates", decimal.ToInt32(M(-3.9m)).ToString(), "-3");
        Is("decimal.ToDouble", decimal.ToDouble(M(2.5m)).ToString("R"), "2.5");
        Section("conversions");

        int[] parts = decimal.GetBits(M(-1.50m));
        Check("GetBits", parts.Length == 4 && parts[0] == 150 && parts[1] == 0 && parts[2] == 0 && parts[3] == unchecked((int)0x80020000));
        Is("from the bits", new decimal(decimal.GetBits(M(-1.50m))).ToString(), "-1.50");
        Is("from a span", new decimal(new ReadOnlySpan<int>(new[] { 5, 0, 0, 0x10000 })).ToString(), "0.5");
        Span<int> three = stackalloc int[3];
        Check("TryGetBits, too short", !decimal.TryGetBits(M(1m), three, out int written) && written == 0);
        Span<int> four = stackalloc int[4];
        Check("TryGetBits", decimal.TryGetBits(M(7m), four, out written) && written == 4 && four[0] == 7);
        Is("Min of equals is the second", decimal.Min(M(1.0m), M(1.00m)).ToString(), "1.00");
        Is("Max of equals is the first", decimal.Max(M(1.0m), M(1.00m)).ToString(), "1.0");
        Is("Math.Max", Math.Max(M(1.5m), M(2m)).ToString(), "2");
        Is("Clamp", Math.Clamp(M(5m), 1m, 3.0m).ToString(), "3.0");
        Is("CopySign", decimal.CopySign(M(1.50m), -1m).ToString(), "-1.50");
        Is("MaxMagnitude", decimal.MaxMagnitude(M(-3m), 2m).ToString(), "-3");
        Is("MaxMagnitude, equal", decimal.MaxMagnitude(M(-2m), 2m).ToString(), "2");
        Is("MinMagnitude, equal", decimal.MinMagnitude(M(2m), -2m).ToString(), "-2");
        Check("IsInteger", decimal.IsInteger(M(2.00m)) && !decimal.IsInteger(M(2.5m)));
        Check("IsEvenInteger", decimal.IsEvenInteger(M(4.0m)) && !decimal.IsEvenInteger(M(3m)));
        Check("IsOddInteger", decimal.IsOddInteger(M(-3m)) && !decimal.IsOddInteger(M(3.5m)));
        Check("IsCanonical", decimal.IsCanonical(M(1.5m)) && !decimal.IsCanonical(M(1.50m)) && decimal.IsCanonical(M(7m)));
        Check("IsNegative", decimal.IsNegative(M(-0.5m)) && decimal.IsPositive(M(0m)));
        Check("Equals", decimal.Equals(M(1.0m), 1.000m));
        Is("Math.Abs", Math.Abs(M(-2.50m)).ToString(), "2.50");
        Is("Math.Sign", Math.Sign(M(-0.01m)).ToString(), "-1");
        Is("ToOACurrency", decimal.ToOACurrency(M(12.34565m)).ToString(), "123456");
        Is("ToOACurrency, negative", decimal.ToOACurrency(M(-1.5m)).ToString(), "-15000");
        Is("FromOACurrency", decimal.FromOACurrency(129500).ToString(), "12.95");
        Is("FromOACurrency(0)", decimal.FromOACurrency(0).ToString(), "0.0000");
        Is("1 - 1.000", Bits(M(1m) - 1.000m), "00000000 00000000 00000000 00030000");
        Is("1.000 - 1", Bits(M(1.000m) - 1m), "00000000 00000000 00000000 80030000");
        Span<byte> utf8 = stackalloc byte[16];
        Check("TryFormat to UTF-8", M(1234.5m).TryFormat(utf8, out written, "N2")
            && written == 8 && utf8[0] == (byte)'1' && utf8[1] == (byte)',' && utf8[7] == (byte)'0');
        Check("TryFormat to UTF-8, too small", !M(1234.5m).TryFormat(utf8.Slice(0, 3), out written) && written == 0);
        Section("members");

        Console.WriteLine(s_failures == 0 ? "\nAll checks passed." : $"\n{s_failures} checks failed.");
        return s_failures;
    }
}
