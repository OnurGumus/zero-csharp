// Test: a routine with a native version for some targets and C# for the rest,
// picked when the program is built (docs/how-to/libraries/write-c-and-assembly.md). The
// C64 and the X16 run samples/native/SmallNativeSource/sum-6502.s, the Pico 2
// and the Uno R4 sum-arm.S, and every other target the C#, which doesn't link
// the import there: zn_sum_bytes is defined nowhere else. The same output on
// every target compares the two. build.sh checks that the native builds have
// the routine in them.
// Exit code = 0, or 1 if the sums are wrong.
// Build: ./build.sh SmallNativeSource

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace SmallNativeSourceSample;

// docs:switch
static class Bytes
{
    // True only in the builds that compile a ZeroNativeSource
    // with Feature="Samples.Bytes.NativeSum".
    [FeatureSwitchDefinition("Samples.Bytes.NativeSum")]
    static bool HasNativeSum => false;

    [DllImport("libc", EntryPoint = "zn_sum_bytes")]
    static unsafe extern int NativeSum(byte* bytes, int count);

    public static int Sum(ReadOnlySpan<byte> bytes)
    {
        if (HasNativeSum)
        {
            unsafe
            {
                // SAFETY: the routine reads count bytes of the span.
                fixed (byte* p = bytes)
                    return NativeSum(p, bytes.Length);
            }
        }
        int sum = 0;
        foreach (byte b in bytes)
            sum += b;
        return sum;
    }
}
// docs:end

public static class Program
{
    // Read when the program runs, so the sums aren't worked out while
    // it is built. More than 256 bytes, and a sum over 65535: the 6502
    // routine moves to the next page and needs the third byte of its sum.
    static int s_count = 600;

    public static int Main()
    {
        byte[] counting = new byte[s_count];
        for (int i = 0; i < counting.Length; i++)
            counting[i] = (byte)i;
        int first = Bytes.Sum(counting);
        int second = Bytes.Sum("zero"u8);
        Console.Write("sum of 600 bytes counting from 0: ");
        Console.WriteLine(first);
        Console.Write("sum of \"zero\": ");
        Console.WriteLine(second);
        return first == 69108 && second == 448 ? 0 : 1;
    }
}
