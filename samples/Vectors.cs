// Vector64, Vector128 and Vector256: each operation for each element type,
// printed. tests/expected/Vectors.txt is what .NET 11 prints for this file, and
// every target has to print the same, whether the compiler turned an operation
// into a SIMD instruction (arm64, x64) or ran its C# body (WebAssembly, DOS,
// microcontrollers; Vector256 on arm64). The inputs are in static fields, so
// nothing is worked out while compiling, and their float values are exact, so
// the order of a sum doesn't change it.
// Build: ./build.sh Vectors

using System;
using System.Runtime.Intrinsics;

namespace VectorsSample;

public static class Program
{
    static int s_seed = 5;

    // -11..11, and 1..7 (never 0: the divisors).
    static int A(int i) => (i * s_seed + 7) % 23 - 11;
    static int B(int i) => (i * 3 + s_seed) % 7 + 1;

    public static int Main()
    {
        const int n = 32;
        var bytes = new byte[n]; var bytesB = new byte[n];
        var sbytes = new sbyte[n]; var sbytesB = new sbyte[n];
        var shorts = new short[n]; var shortsB = new short[n];
        var ushorts = new ushort[n]; var ushortsB = new ushort[n];
        var ints = new int[n]; var intsB = new int[n];
        var uints = new uint[n]; var uintsB = new uint[n];
        var longs = new long[n]; var longsB = new long[n];
        var ulongs = new ulong[n]; var ulongsB = new ulong[n];
        var floats = new float[n]; var floatsB = new float[n];
        var doubles = new double[n]; var doublesB = new double[n];
        for (int i = 0; i < n; i++)
        {
            bytes[i] = (byte)(A(i) * 11 + 128); bytesB[i] = (byte)B(i);
            sbytes[i] = (sbyte)(A(i) * 11); sbytesB[i] = (sbyte)B(i);
            shorts[i] = (short)(A(i) * 2900); shortsB[i] = (short)B(i);
            ushorts[i] = (ushort)(A(i) * 2900 + 32768); ushortsB[i] = (ushort)B(i);
            ints[i] = A(i) * 190_000_000; intsB[i] = B(i);
            uints[i] = (uint)(A(i) + 11) * 390_000_000u; uintsB[i] = (uint)B(i);
            longs[i] = A(i) * 800_000_000_000_000_000L; longsB[i] = B(i);
            ulongs[i] = (ulong)(A(i) + 11) * 1_600_000_000_000_000_000UL / 2; ulongsB[i] = (ulong)B(i);
            floats[i] = A(i) * 0.5f; floatsB[i] = B(i) * 0.25f;
            doubles[i] = A(i) * 0.75; doublesB[i] = B(i) * 0.5;
        }

        Ops128("byte", bytes, bytesB, true);
        Ops128("sbyte", sbytes, sbytesB, true);
        Ops128("short", shorts, shortsB, true);
        Ops128("ushort", ushorts, ushortsB, true);
        Ops128("int", ints, intsB, true);
        Ops128("uint", uints, uintsB, true);
        Ops128("long", longs, longsB, true);
        Ops128("ulong", ulongs, ulongsB, true);
        Ops128("float", floats, floatsB, false);
        Ops128("double", doubles, doublesB, false);

        Ops64("byte", bytes, bytesB, true);
        Ops64("short", shorts, shortsB, true);
        Ops64("int", ints, intsB, true);
        Ops64("float", floats, floatsB, false);
        Ops64("double", doubles, doublesB, false);

        Ops256("byte", bytes, bytesB, true);
        Ops256("int", ints, intsB, true);
        Ops256("long", longs, longsB, true);
        Ops256("float", floats, floatsB, false);
        Ops256("double", doubles, doublesB, false);

        Rounding();
        Conversions();
        SignedZerosAndNaN();
        ScaleAddOnSpans();
        return 0;
    }

    // The strings each line makes are freed when it's printed, so the sample
    // fits a microcontroller's or a DOS program's heap.
    static readonly Arena s_lines = Arena.Create(16 * 1024);

    static void Print(string what, string? vector)
    {
        Console.Write("  ");
        Console.Write(what);
        Console.Write(" ");
        Console.WriteLine(vector);
    }

    static void P<T>(string what, Vector64<T> v) where T : struct
    {
        Arena.ObjectScope strings;
        // SAFETY: the string made inside is printed, then not used again.
        unsafe { strings = s_lines.OpenObjectScope(); }
        using (strings)
            Print(what, v.ToString());
    }

    static void P<T>(string what, Vector128<T> v) where T : struct
    {
        Arena.ObjectScope strings;
        // SAFETY: the string made inside is printed, then not used again.
        unsafe { strings = s_lines.OpenObjectScope(); }
        using (strings)
            Print(what, v.ToString());
    }

    static void P<T>(string what, Vector256<T> v) where T : struct
    {
        Arena.ObjectScope strings;
        // SAFETY: the string made inside is printed, then not used again.
        unsafe { strings = s_lines.OpenObjectScope(); }
        using (strings)
            Print(what, v.ToString());
    }

    static void S(string what, string? value) => Print(what, value);
    static void S(string what, bool value) => S(what, value ? "true" : "false");

    static void Ops128<T>(string name, T[] a, T[] b, bool integer) where T : struct
    {
        Console.WriteLine("Vector128<" + name + "> Count " + Vector128<T>.Count + " " + (Vector128<T>.IsSupported ? "supported" : "unsupported"));
        Vector128<T> x = Vector128.Create(a);
        Vector128<T> y = Vector128.Create((ReadOnlySpan<T>)b);
        T s = b[1];
        P("x", x);
        P("y", y);
        P("x + y", x + y);
        P("x - y", x - y);
        P("x * y", x * y);
        P("x / y", x / y);
        P("x * s", x * s);
        P("s * x", s * x);
        P("x / s", x / s);
        P("-x", -x);
        P("+x", +x);
        P("x & y", x & y);
        P("x | y", x | y);
        P("x ^ y", x ^ y);
        P("~x", ~x);
        P("AndNot", Vector128.AndNot(x, y));
        P("Add", Vector128.Add(x, y));
        P("Subtract", Vector128.Subtract(x, y));
        P("Multiply", Vector128.Multiply(x, y));
        P("Multiply s", Vector128.Multiply(x, s));
        P("Divide", Vector128.Divide(x, y));
        P("Divide s", Vector128.Divide(x, s));
        P("Negate", Vector128.Negate(x));
        P("OnesComplement", Vector128.OnesComplement(x));
        P("Min", Vector128.Min(x, y));
        P("Max", Vector128.Max(x, y));
        P("Abs", Vector128.Abs(x));
        P("Sqrt", Vector128.Sqrt(Vector128.Max(x, Vector128<T>.Zero)));
        P("Equals", Vector128.Equals(x, y));
        P("LessThan", Vector128.LessThan(x, y));
        P("LessThanOrEqual", Vector128.LessThanOrEqual(x, y));
        P("GreaterThan", Vector128.GreaterThan(x, y));
        P("GreaterThanOrEqual", Vector128.GreaterThanOrEqual(x, y));
        S("EqualsAll x x", Vector128.EqualsAll(x, x));
        S("EqualsAll x y", Vector128.EqualsAll(x, y));
        S("EqualsAny", Vector128.EqualsAny(x, y));
        S("LessThanAll", Vector128.LessThanAll(x, y));
        S("LessThanAny", Vector128.LessThanAny(x, y));
        S("LessThanOrEqualAll", Vector128.LessThanOrEqualAll(x, x));
        S("LessThanOrEqualAny", Vector128.LessThanOrEqualAny(x, y));
        S("GreaterThanAll", Vector128.GreaterThanAll(x, y));
        S("GreaterThanAny", Vector128.GreaterThanAny(x, y));
        S("GreaterThanOrEqualAll", Vector128.GreaterThanOrEqualAll(x, y));
        S("GreaterThanOrEqualAny", Vector128.GreaterThanOrEqualAny(x, y));
#pragma warning disable CS1718 // Test the equality operator with identical operands.
        S("x == x", x == x);
#pragma warning restore CS1718
        S("x == y", x == y);
        S("x != y", x != y);
        S("x.Equals(y)", x.Equals(y));
        S("x.Equals((object)x)", x.Equals((object)x));
        S("Sum", Vector128.Sum(x).ToString());
        S("Dot", Vector128.Dot(x, y).ToString());
        S("ExtractMostSignificantBits", Vector128.ExtractMostSignificantBits(x).ToString());
        P("ConditionalSelect", Vector128.ConditionalSelect(Vector128.GreaterThan(x, y), x, y));
        S("GetElement(1)", x.GetElement(1).ToString());
        S("x[1]", x[1].ToString());
        S("ToScalar", x.ToScalar().ToString());
        P("WithElement(0)", x.WithElement(0, s));
        P("Create(s)", Vector128.Create(s));
        P("CreateScalar", Vector128.CreateScalar(s));
        P("Create(a, 1)", Vector128.Create(a, 1));
        Vector128<T> loaded;
        // SAFETY: a has 32 elements, so 2 + Count of them are there to read.
        unsafe { loaded = Vector128.LoadUnsafe(ref a[0], 2); }
        P("LoadUnsafe(a, 2)", loaded);
        P("Zero", Vector128<T>.Zero);
        P("One", Vector128<T>.One);
        P("AllBitsSet", Vector128<T>.AllBitsSet);
        P("Indices", Vector128<T>.Indices);
        P("GetLower", x.GetLower());
        P("GetUpper", x.GetUpper());
        P("WithLower", x.WithLower(y.GetUpper()));
        P("WithUpper", x.WithUpper(y.GetLower()));
        P("ToVector256", x.ToVector256());
        P("AsByte", x.AsByte());
        P("AsInt32", x.AsInt32());
        P("AsUInt64", x.AsUInt64());
        if (integer)
        {
            P("x << 3", x << 3);
            P("x >> 2", x >> 2);
            P("x >>> 2", x >>> 2);
            P("x << 67", x << 67);
        }
        var copy = new T[Vector128<T>.Count + 1];
        x.CopyTo(copy, 1);
        P("CopyTo(copy, 1)", Vector128.Create(copy, 1));
        Span<T> span = copy;
        y.CopyTo(span);
        P("CopyTo(span)", Vector128.Create(copy));
        S("TryCopyTo(short)", x.TryCopyTo(new T[1]));
        // SAFETY: copy has Count + 1 elements: room for Count from index 1.
        unsafe { y.StoreUnsafe(ref copy[0], 1); }
        P("StoreUnsafe(copy, 1)", Vector128.Create(copy, 1));
    }

    static void Ops64<T>(string name, T[] a, T[] b, bool integer) where T : struct
    {
        Console.WriteLine("Vector64<" + name + "> Count " + Vector64<T>.Count);
        Vector64<T> x = Vector64.Create(a);
        Vector64<T> y = Vector64.Create((ReadOnlySpan<T>)b);
        T s = b[1];
        P("x", x);
        P("y", y);
        P("x + y", x + y);
        P("x - y", x - y);
        P("x * y", x * y);
        P("x / y", x / y);
        P("x * s", x * s);
        P("-x", -x);
        P("x & y", x & y);
        P("x | y", x | y);
        P("x ^ y", x ^ y);
        P("~x", ~x);
        P("Min", Vector64.Min(x, y));
        P("Max", Vector64.Max(x, y));
        P("Abs", Vector64.Abs(x));
        P("Sqrt", Vector64.Sqrt(Vector64.Max(x, Vector64<T>.Zero)));
        P("GreaterThan", Vector64.GreaterThan(x, y));
        S("LessThanAny", Vector64.LessThanAny(x, y));
        S("x == y", x == y);
        S("x.Equals(x)", x.Equals(x));
        S("Sum", Vector64.Sum(x).ToString());
        S("Dot", Vector64.Dot(x, y).ToString());
        S("ExtractMostSignificantBits", Vector64.ExtractMostSignificantBits(x).ToString());
        P("ConditionalSelect", Vector64.ConditionalSelect(Vector64.LessThan(x, y), x, y));
        P("WithElement(0)", x.WithElement(0, s));
        P("CreateScalar", Vector64.CreateScalar(s));
        P("One", Vector64<T>.One);
        P("Indices", Vector64<T>.Indices);
        P("ToVector128", x.ToVector128());
        if (integer)
        {
            P("x << 3", x << 3);
            P("x >> 2", x >> 2);
            P("x >>> 2", x >>> 2);
        }
    }

    static void Ops256<T>(string name, T[] a, T[] b, bool integer) where T : struct
    {
        Console.WriteLine("Vector256<" + name + "> Count " + Vector256<T>.Count);
        Vector256<T> x = Vector256.Create(a);
        Vector256<T> y = Vector256.Create((ReadOnlySpan<T>)b);
        T s = b[1];
        P("x", x);
        P("y", y);
        P("x + y", x + y);
        P("x - y", x - y);
        P("x * y", x * y);
        P("x / y", x / y);
        P("x / s", x / s);
        P("-x", -x);
        P("x & y", x & y);
        P("x | y", x | y);
        P("x ^ y", x ^ y);
        P("~x", ~x);
        P("Min", Vector256.Min(x, y));
        P("Max", Vector256.Max(x, y));
        P("Abs", Vector256.Abs(x));
        P("Sqrt", Vector256.Sqrt(Vector256.Max(x, Vector256<T>.Zero)));
        P("LessThanOrEqual", Vector256.LessThanOrEqual(x, y));
        S("GreaterThanAll", Vector256.GreaterThanAll(x, y));
        S("x != y", x != y);
        S("x.Equals(x)", x.Equals(x));
        S("Sum", Vector256.Sum(x).ToString());
        S("Dot", Vector256.Dot(x, y).ToString());
        S("ExtractMostSignificantBits", Vector256.ExtractMostSignificantBits(x).ToString());
        P("ConditionalSelect", Vector256.ConditionalSelect(Vector256.GreaterThan(x, y), x, y));
        P("WithElement(3)", x.WithElement(3, s));
        P("GetUpper", x.GetUpper());
        P("Create(lower, upper)", Vector256.Create(y.GetLower(), x.GetUpper()));
        P("One", Vector256<T>.One);
        P("Indices", Vector256<T>.Indices);
        if (integer)
        {
            P("x << 3", x << 3);
            P("x >> 2", x >> 2);
            P("x >>> 2", x >>> 2);
        }
    }

    static float[] s_round = { 2.5f, -2.5f, 1.7f, -1.2f, 0.5f, -0.5f, 3.5f, 1e9f };
    static double[] s_roundD = { 2.5, -2.5, 1.7, -1.2, 0.5, -0.5, 3.5, 1e17 };

    static void Rounding()
    {
        Console.WriteLine("Rounding");
        var f = Vector128.Create(s_round);
        var f2 = Vector128.Create(s_round, 4);
        var d = Vector128.Create(s_roundD);
        var d256 = Vector256.Create(s_roundD, 4);
        P("float", f);
        P("Floor", Vector128.Floor(f));
        P("Ceiling", Vector128.Ceiling(f));
        P("Round", Vector128.Round(f));
        P("Round AwayFromZero", Vector128.Round(f, MidpointRounding.AwayFromZero));
        P("Truncate", Vector128.Truncate(f));
        P("float 4..7", f2);
        P("Round", Vector128.Round(f2));
        P("Floor", Vector128.Floor(f2));
        P("double", d);
        P("Floor", Vector128.Floor(d));
        P("Ceiling", Vector128.Ceiling(d));
        P("Round", Vector128.Round(d));
        P("Round ToZero", Vector128.Round(d, MidpointRounding.ToZero));
        P("Truncate", Vector128.Truncate(d));
        P("double 4..7", d256);
        P("Round", Vector256.Round(d256));
        P("Round AwayFromZero", Vector256.Round(d256, MidpointRounding.AwayFromZero));
        P("Vector64 Floor", Vector64.Floor(Vector64.Create(s_round)));
    }

    static float[] s_convF = { float.NaN, 3e9f, -3e9f, -1.5f, 3.99f, -0.0f, 5e9f, 16777217f };
    static double[] s_convD = { double.NaN, 1e19, -1e19, -1.5, 2e19, 3.99 };
    static long[] s_convL = { long.MaxValue, long.MinValue, 9007199254740993L, -3 };
    static ulong[] s_convU = { ulong.MaxValue, 9007199254740993UL, 3, 0 };
    static int[] s_convI = { int.MaxValue, int.MinValue, 16777217, -3 };
    static uint[] s_convUI = { uint.MaxValue, 16777217u, 3, 0 };

    static void Conversions()
    {
        Console.WriteLine("Conversions");
        var f = Vector128.Create(s_convF);
        var f2 = Vector128.Create(s_convF, 4);
        P("float", f);
        P("ConvertToInt32", Vector128.ConvertToInt32(f));
        P("ConvertToUInt32", Vector128.ConvertToUInt32(f));
        P("float 4..7", f2);
        P("ConvertToInt32", Vector128.ConvertToInt32(f2));
        P("ConvertToUInt32", Vector128.ConvertToUInt32(f2));
        for (int i = 0; i < 6; i += 2)
        {
            var d = Vector128.Create(s_convD, i);
            P("double", d);
            P("ConvertToInt64", Vector128.ConvertToInt64(d));
            P("ConvertToUInt64", Vector128.ConvertToUInt64(d));
        }
        P("ConvertToDouble long", Vector128.ConvertToDouble(Vector128.Create(s_convL)));
        P("ConvertToDouble long", Vector128.ConvertToDouble(Vector128.Create(s_convL, 2)));
        P("ConvertToDouble ulong", Vector128.ConvertToDouble(Vector128.Create(s_convU)));
        P("ConvertToDouble ulong", Vector128.ConvertToDouble(Vector128.Create(s_convU, 2)));
        P("ConvertToSingle int", Vector128.ConvertToSingle(Vector128.Create(s_convI)));
        P("ConvertToSingle uint", Vector128.ConvertToSingle(Vector128.Create(s_convUI)));
        P("Vector256 ConvertToInt32", Vector256.ConvertToInt32(Vector256.Create(s_convF)));
        P("Vector64 ConvertToInt32", Vector64.ConvertToInt32(Vector64.Create(s_convF, 2)));
    }

    static double[] s_zeros = { 0.0, -0.0, -0.0, 0.0, double.NaN, 1.0, 2.0, double.NaN };

    // docs:portable
    // y = a * x + y, four floats at a time; the last few one by one.
    static void ScaleAdd(float a, ReadOnlySpan<float> x, Span<float> y)
    {
        int i = 0;
        for (; i + Vector128<float>.Count <= x.Length; i += 4)
        {
            Vector128<float> xs = Vector128.Create(x[i..]);
            Vector128<float> ys = Vector128.Create((ReadOnlySpan<float>)y[i..]);
            (a * xs + ys).CopyTo(y[i..]);
        }
        for (; i < x.Length; i++)
            y[i] = a * x[i] + y[i];
    }
    // docs:end

    static void ScaleAddOnSpans()
    {
        Console.WriteLine("ScaleAdd over 10 floats");
        // docs:portable-call
        float[] x = new float[10], y = new float[10];
        for (int i = 0; i < x.Length; i++)
        {
            x[i] = i;
            y[i] = 100 - i;
        }
        ScaleAdd(2, x, y);
        // docs:end
        Console.Write(" ");
        foreach (float value in y)
        {
            Console.Write(" ");
            Console.Write(value);
        }
        Console.WriteLine();
    }

    static void SignedZerosAndNaN()
    {
        Console.WriteLine("Signed zeros and NaN");
        var a = Vector128.Create(s_zeros);
        var b = Vector128.Create(s_zeros, 2);
        var c = Vector128.Create(s_zeros, 4);
        var e = Vector128.Create(s_zeros, 6);
        P("Max(+0 -0, -0 +0)", Vector128.Max(a, b));
        P("Min(+0 -0, -0 +0)", Vector128.Min(a, b));
        P("Max(NaN 1, 2 NaN)", Vector128.Max(c, e));
        P("Min(NaN 1, 2 NaN)", Vector128.Min(c, e));
        P("-(+0 -0)", -a);
        P("Abs(+0 -0)", Vector128.Abs(a));
        P("Equals(+0 -0, -0 +0)", Vector128.Equals(a, b).AsInt64());
        S("+0 -0 == -0 +0", a == b);
#pragma warning disable CS1718 // Test the equality operator with identical operands.
        S("NaN 1 == NaN 1", c == c);
#pragma warning restore CS1718
        S("NaN 1 .Equals NaN 1", c.Equals(c));
        S("ExtractMostSignificantBits(+0 -0)", Vector128.ExtractMostSignificantBits(a).ToString());
        var f = Vector128.Create(0.0f, -0.0f, float.NaN, -1f);
        P("float Max with 0", Vector128.Max(f, Vector128<float>.Zero));
        P("float Min with -0", Vector128.Min(f, Vector128.Create(-0.0f)));
        S("Math.Max(0.0, -0.0)", (1 / Math.Max(0.0, -0.0)).ToString());
        S("Math.Min(0.0, -0.0)", (1 / Math.Min(0.0, -0.0)).ToString());
        S("Math.Max(-0.0, 0.0)", (1 / Math.Max(-0.0, 0.0)).ToString());
        S("Math.Min(-0.0, 0.0)", (1 / Math.Min(-0.0, 0.0)).ToString());
        S("MathF.Max(0f, -0f)", (1 / MathF.Max(0f, -0f)).ToString());
        S("MathF.Min(0f, -0f)", (1 / MathF.Min(0f, -0f)).ToString());

        // Float elements shift their bits, as .NET does.
        var g = Vector128.Create(s_shifted);
        P("float << 1", g << 1);
        P("float >> 1", g >> 1);
        P("float >>> 1", g >>> 1);
        P("double << 1", Vector128.Create((double)s_shifted[0]) << 1);
        P("double >>> 63", Vector128.Create((double)s_shifted[1]) >>> 63);

        // Sum and Dot of a Vector128 add its halves' sums, as .NET does, so a
        // float sum is the same on every processor: 2^25 + 1 rounds to 2^25.
        var h = Vector128.Create(s_rounding);
        S("Sum(2^25 1 -2^25 1)", Vector128.Sum(h).ToString());
        S("Dot(2^25 1 -2^25 1, 1)", Vector128.Dot(h, Vector128<float>.One).ToString());
        S("Vector256 Sum", Vector256.Sum(Vector256.Create(h, h)).ToString());
    }

    static float[] s_shifted = { 1f, -2f, 0.5f, float.NaN };
    static float[] s_rounding = { 33554432f, 1f, -33554432f, 1f };
}
