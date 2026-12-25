using System;
using System.Collections;
using System.Numerics.Tensors;

static class Program
{
    // docs:sieve
    static int CountPrimes(BitArray primes)
    {
        primes.SetAll(true);
        if (primes.Length > 0) primes[0] = false;
        if (primes.Length > 1) primes[1] = false;
        int count = 0;
        for (int i = 2; i < primes.Length; i++)
        {
            if (!primes[i]) continue;
            count++;
            for (long j = (long)i * i; j < primes.Length; j += i)
                primes[(int)j] = false;
        }
        return count;
    }
    // docs:end

    // docs:bits
    static int CountBelow(int limit)
    {
        using var scope = Temporary.Open();
        return CountPrimes(new BitArray(limit));
    }
    // docs:end

    // docs:copy
    static bool CheckCopy(int[] numbers, string text)
    {
        using var scope = Temporary.Open();
        int[] copy = numbers[1..3];
        copy[0] = 0;
        return numbers[1] == 20 && copy[1] == 30 && text[6..] == "world";
    }
    // docs:end

    // docs:similarity
    static bool CloserToKitten(float[] cat)
    {
        using var scope = Temporary.Open();
        float[] kitten = { 0.8f, 0.2f, 0.5f };
        float[] car = { -0.1f, 0.9f, -0.3f };
        float close = TensorPrimitives.CosineSimilarity(cat, kitten);
        float far = TensorPrimitives.CosineSimilarity(cat, car);
        return close > far;
    }
    // docs:end

    // docs:highest
    static float Highest(float[] scores)
    {
        using var scope = Temporary.Open();
        var p = new float[scores.Length];
        TensorPrimitives.SoftMax(scores, p);
        return TensorPrimitives.Max(p);
    }
    // docs:end

#if REJECT
    static BitArray BadBits(int n)
    {
        using var scope = Temporary.Open();
        return new BitArray(n, true);
    }

    static int[] BadCopy(int[] numbers)
    {
        using var scope = Temporary.Open();
        return numbers[1..3];
    }

    static ReadOnlySpan<float> BadSpan(int n)
    {
        using var scope = Temporary.Open();
        return new float[n];
    }

    static string[] BadStrings(string[] values)
    {
        using var scope = Temporary.Open();
        return values[1..3];
    }
#endif

    static int Main()
    {
        var primes = new BitArray(100);
        int[] numbers = { 10, 20, 30, 40, 50 };
        float[] cat = { 0.9f, 0.1f, 0.4f };
        float[] car = { -0.1f, 0.9f, -0.3f };
        float[] scores = { 1000, 1001, 1002 };
        var equal = new float[1024];
        if (CountBelow(50_000) != 5133) return 6;
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            if (CountPrimes(primes) != 25 || primes[0] || primes[1] ||
                !primes[97] || primes[91] ||
                CountBelow(0) != 0 || CountBelow(2) != 0 ||
                CountBelow(3) != 1 || CountBelow(100) != 25) return 1;
            if (!CheckCopy(numbers, "hello world") || numbers[1] != 20 ||
                CheckCopy(numbers, "hello there")) return 2;
            if (!CloserToKitten(cat) || CloserToKitten(car)) return 3;
            float best = Highest(scores);
            if (!(best > 0.6652f && best < 0.6653f) || scores[0] != 1000 ||
                Highest(equal) != 1f / 1024) return 4;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
            if (GC.GetTotalAllocatedBytes() != before) return 5;
        }
        Console.WriteLine("arrays passed");
        return 0;
    }
}
