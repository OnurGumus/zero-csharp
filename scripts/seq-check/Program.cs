// See check-seq.sh. Prints each difference from .NET, then a summary; the
// exit code is the number of differences (at most 20 are looked for).

using System;
using System.Linq;

static class Program
{
    static Random s_random = new Random(1);
    static int s_failures;
    static long s_checks;

    static int Main(string[] args)
    {
        int iterations = args.Length > 0 ? int.Parse(args[0]) : 20000;
        s_random = new Random(args.Length > 1 ? int.Parse(args[1]) : 12345);
        Console.WriteLine($"Vector<int>.Count = {System.Numerics.Vector<int>.Count}, accelerated: {System.Numerics.Vector.IsHardwareAccelerated}");
        foreach (int count in new[] { 0, int.MaxValue - 1, int.MaxValue })
            Compare("Count", new[] { count }, () => checked(count + 1), () => Seq.IncrementCount(count));
        for (int i = 0; i < iterations && s_failures < 20; i++)
        {
            int length = s_random.Next(0, 4) == 0 ? s_random.Next(0, 300) : s_random.Next(0, 70);
            int[] ints = new int[length];
            long[] longs = new long[length];
            int kind = s_random.Next(4);
            for (int k = 0; k < length; k++)
            {
                ints[k] = Int(kind);
                longs[k] = Long(kind);
            }
            Compare("Sum int", ints, () => ints.Sum(), () => SeqSimd.SumInts(ints));
            Compare("Sum long", longs, () => longs.Sum(), () => SeqSimd.SumLongs(longs));
            Compare("Min int", ints, () => ints.Min(), () => SeqSimd.MinInts(ints));
            Compare("Max int", ints, () => ints.Max(), () => SeqSimd.MaxInts(ints));
            Compare("Min long", longs, () => longs.Min(), () => SeqSimd.MinLongs(longs));
            Compare("Max long", longs, () => longs.Max(), () => SeqSimd.MaxLongs(longs));
        }
        Console.WriteLine($"{s_checks} checks, {s_failures} differences");
        return s_failures;
    }

    // 0: anything; 1: near the ends, so sums overflow; 2: small; 3: a few huge among zeros.
    static int Int(int kind) => kind switch
    {
        0 => s_random.Next(int.MinValue, int.MaxValue),
        1 => s_random.Next(2) == 0 ? int.MaxValue - s_random.Next(3) : int.MinValue + s_random.Next(3),
        2 => s_random.Next(-3, 4),
        _ => s_random.Next(8) == 0 ? (s_random.Next(2) == 0 ? int.MaxValue : int.MinValue) : s_random.Next(-2, 3),
    };

    static long Long(int kind) => kind switch
    {
        0 => s_random.NextInt64(long.MinValue, long.MaxValue),
        1 => s_random.Next(2) == 0 ? long.MaxValue - s_random.Next(3) : long.MinValue + s_random.Next(3),
        2 => s_random.Next(-3, 4),
        _ => s_random.Next(8) == 0 ? (s_random.Next(2) == 0 ? long.MaxValue : long.MinValue) : s_random.Next(-2, 3),
    };

    static void Compare<T, TItem>(string name, TItem[] items, Func<T> net, Func<T> zero)
    {
        s_checks++;
        string expected = Run(net), actual = Run(zero);
        if (expected != actual)
        {
            s_failures++;
            Console.WriteLine($"{name} of {items.Length}: .NET {expected}, Seq {actual}");
            Console.WriteLine("  [" + string.Join(", ", items) + "]");
        }
    }

    static string Run<T>(Func<T> f)
    {
        try { return f().ToString(); }
        catch (Exception e) { return e.GetType().Name + ": " + e.Message; }
    }
}
