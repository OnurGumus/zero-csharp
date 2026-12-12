// The signed-seed sequence comes from .NET (dotnet/test.sh --bcl-types
// RandomApi). Dice.cs separately checks the original xoshiro sequence.
using System;

namespace RandomApiSample;

public static class Program
{
    static void Sequence(int seed)
    {
        var random = new Random(seed);
        Random alias = random;
        Console.WriteLine($"{seed}: {random.Next()} {alias.Next(100)} {random.Next(int.MinValue, int.MaxValue)}");
        Console.WriteLine($"{random.NextInt64()} {random.NextInt64(1234567890123L)} {random.NextInt64(long.MinValue, long.MaxValue)}");
        Console.WriteLine($"{(int)(random.NextDouble() * 1000000)} {(int)(random.NextSingle() * 1000000)}");
        byte[] bytes = new byte[8];
        random.NextBytes(bytes);
        random.Shuffle(bytes);
        foreach (byte b in bytes)
            Console.Write($" {b}");
        Console.WriteLine();
    }

    public static int Main()
    {
        Sequence(42);
        Sequence(-42);
        Sequence(int.MinValue);

        var first = new Random();
        var second = new Random();
        bool same = true;
        for (int i = 0; i < 8; i++)
            same &= first.Next() == second.Next();
        if (same || !ReferenceEquals(Random.Shared, Random.Shared))
            return 1;
        Random shared = Random.Shared;
        if (shared.Next(0) != 0 || shared.NextInt64(7, 7) != 7 || shared.Next(1, 7) is < 1 or > 6)
            return 2;
#if !ZERO_DOTNET_BCL
        var legacy = new Random(42UL);
        var replay = new SeededRandom(42);
        if (legacy.NextUInt64() != replay.NextUInt64() || legacy.Next(1, 7) != replay.Next(1, 7))
            return 3;
#endif
        return 0;
    }
}
