using System;
using System.Numerics;

namespace LargeIntegersSample;

public static class Program
{
    public static int Main()
    {
        var n = BigInteger.Parse("123456789012345678901234567890");
        if ((n * n).ToString() != "15241578753238836750495351562536198787501905199875019052100") return 1;
        var q = BigInteger.DivRem(-n, 1234567, out var r);
        if (q.ToString() != "-100000072100052632948422" || r != -64616) return 2;
        if (q * 1234567 + r != -n || n * n / n != n || (n - n).Sign != 0) return 3;
        if (BigInteger.Pow(2, 130).ToString() != "1361129467683753853853498429727072845824") return 4;
        if ((long)new BigInteger(long.MinValue) != long.MinValue || BigInteger.TryParse("1x", out _)) return 5;
        // The SDK cannot yet check BigInteger operators in Temporary.Open().
        // SAFETY: n predates the arena. Only a boolean leaves each round.
        var scratch = Arena.Create();
        nuint before = scratch.Used;
        bool valid = true;
        for (int i = 1; i <= 20; i++)
        {
            Arena.ObjectScope round;
            unsafe { round = scratch.OpenObjectScope(); }
            using (round)
                valid &= (n * i - i) / i == n - 1;
            valid &= scratch.Used == before;
        }
        unsafe { scratch.Destroy(); } // SAFETY: all rounds have closed.
        if (!valid) return 6;
        if (!BigInteger.TryParse(" \t-42 \0\0", out var parsed) || parsed != -42 ||
            BigInteger.TryParse("\u00a01", out _) || BigInteger.TryParse("123\0 ", out _)) return 7;
        Console.WriteLine("PASS large integers");
        return 0;
    }
}
