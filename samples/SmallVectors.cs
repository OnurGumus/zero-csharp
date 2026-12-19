// Test: Vector64, Vector128 and Vector256, sized for a small machine. On a
// target with no SIMD instructions (a Commodore 64, DOS, WebAssembly, the
// microcontrollers) each operation runs its C# body, element by element; on
// arm64 and x64 the compiler turns it into instructions. Vectors.cs prints
// every operation for every element type; this checks a few of each kind
// where that sample doesn't fit. It runs on every target.
// Exit code = number of failed checks.
// Build: ./build.sh SmallVectors

using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace SmallVectorsSample;

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    static void End(string section)
    {
        Console.Write(s_sectionFailures == 0 ? "PASS " : "FAIL ");
        Console.Write(section);
        Console.Write(" (");
        Console.Write(s_sectionChecks);
        Console.WriteLine(" checks)");
        s_failures += s_sectionFailures;
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_sectionFailures++;
            Console.Write("  failed: ");
            Console.WriteLine(name);
        }
    }

    // Hide a value from the optimizer, which would otherwise do the
    // arithmetic at build time. (Always false: see SmallIntegers.cs.)
    static bool s_never;
    [MethodImpl(MethodImplOptions.NoInlining)] static int I(int value) => s_never ? 0 : value;
    [MethodImpl(MethodImplOptions.NoInlining)] static double D(double value) => s_never ? 0 : value;
    [MethodImpl(MethodImplOptions.NoInlining)] static float F(float value) => s_never ? 0 : value;

    public static int Main()
    {
        Vector128<int> a = Vector128.Create(I(1), I(-2), I(30), I(-400));
        Vector128<int> b = Vector128.Create(I(5), I(6), I(-7), I(8));
        Check("add", a + b == Vector128.Create(6, 4, 23, -392));
        Check("multiply", a * b == Vector128.Create(5, -12, -210, -3200));
        Check("divide", a / b == Vector128.Create(0, 0, -4, -50));
        Check("min, max", Vector128.Min(a, b) == Vector128.Create(1, -2, -7, -400)
            && Vector128.Max(a, b) == Vector128.Create(5, 6, 30, 8));
        Check("abs, negate", Vector128.Abs(a) == Vector128.Create(1, 2, 30, 400)
            && -a == Vector128.Create(-1, 2, -30, 400));
        Check("bitwise", (a & b) == Vector128.Create(1, 6, 24, 0)
            && (a ^ b) == Vector128.Create(4, -8, -25, -392)
            && ~a == Vector128.Create(-2, 1, -31, 399));
        Check("shifts", (a << I(2)) == Vector128.Create(4, -8, 120, -1600)
            && (a >> I(1)) == Vector128.Create(0, -1, 15, -200)
            && (a >>> I(28)) == Vector128.Create(0, 15, 0, 15));
        Check("compare", Vector128.GreaterThan(a, b) == Vector128.Create(0, 0, -1, 0)
            && Vector128.LessThanAny(a, b) && !Vector128.LessThanAll(a, b));
        Check("sum, dot", Vector128.Sum(a) == -371 && Vector128.Dot(a, b) == -3417);
        Check("sign bits", Vector128.ExtractMostSignificantBits(a) == 10u);
        Check("select", Vector128.ConditionalSelect(Vector128.LessThan(a, b), a, b)
            == Vector128.Create(1, -2, -7, -400));
        Check("elements", a.GetElement(2) == 30 && a.WithElement(3, 9)[3] == 9
            && a.ToScalar() == 1 && a.GetUpper() == Vector64.Create(30, -400));
        End("Vector128<int>");

        Vector128<double> d = Vector128.Create(D(16), D(-2.5));
        Vector128<double> e = Vector128.Create(D(4), D(0.5));
        Check("add, divide", d + e == Vector128.Create(20, -2.0) && d / e == Vector128.Create(4, -5.0));
        Check("sqrt", Vector128.Sqrt(Vector128.Abs(d)) == Vector128.Create(4, Math.Sqrt(2.5)));
        Check("floor, round", Vector128.Floor(d) == Vector128.Create(16, -3.0)
            && Vector128.Round(d) == Vector128.Create(16, -2.0));
        Check("convert", Vector128.ConvertToInt64(d) == Vector128.Create(16L, -2L));
        Vector128<double> zeros = Vector128.Create(D(0), D(-0.0));
        Vector128<double> swapped = Vector128.Create(D(-0.0), D(0));
        Check("max of zeros", Vector128.ExtractMostSignificantBits(Vector128.Max(zeros, swapped)) == 0u
            && Vector128.ExtractMostSignificantBits(Vector128.Min(zeros, swapped)) == 3u);
        End("Vector128<double>");

        Vector128<float> f = Vector128.Create(F(1.5f), F(float.NaN), F(-3e9f), F(7));
        Check("convert saturates", Vector128.ConvertToInt32(f) == Vector128.Create(1, 0, int.MinValue, 7));
#pragma warning disable CS1718 // Test the equality operator with identical operands.
        Check("NaN", !(f == f) && f.Equals(f));
#pragma warning restore CS1718
        End("Vector128<float>");

        Vector256<int> w = Vector256.Create(a, b);
        Check("halves", w.GetLower() == a && w.GetUpper() == b);
        Check("add, sum", Vector256.Sum(w + w) == 2 * (Vector128.Sum(a) + Vector128.Sum(b)));
        Check("sign bits", Vector256.ExtractMostSignificantBits(w) == (10u | (4u << 4)));
        Vector64<byte> s = Vector64.Create((byte)I(200), 1, 2, 3, 4, 5, 6, 255);
        Check("Vector64<byte>", (s + s).GetElement(0) == 144 && Vector64.Sum(s) == 220);
        End("Vector256, Vector64");

        Console.WriteLine();
        if (s_failures == 0)
            Console.WriteLine("All checks passed.");
        else
        {
            Console.Write(s_failures);
            Console.WriteLine(" checks FAILED.");
        }
        return s_failures;
    }
}
