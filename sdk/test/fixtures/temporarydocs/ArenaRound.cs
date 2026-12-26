using System;
using System.Numerics;
using System.Threading.Tasks;

static class Program
{
    [NoEscape]
    // docs:round
    static int CountDistinct(Arena arena, byte[] input)
    {
        using var round = Temporary.Open(arena);
        var seen = new bool[256];
        int count = 0;
        foreach (byte value in input)
        {
            if (seen[value]) continue;
            seen[value] = true;
            count++;
        }
        return count;
    }
    // docs:end

    [NoEscape]
    // docs:factorial
    static int FactorialDigits(Arena arena, int n)
    {
        using var round = Temporary.Open(arena);
        BigInteger product = BigInteger.One;
        for (int i = 2; i <= n; i++)
            product *= i;
        return product.ToString().Length;
    }
    // docs:end

    static int LocalPathLength(Arena arena, string text)
    {
        using var round = Temporary.Open(arena);
        var uri = new Uri(text);
        if (!uri.IsFile || uri.IsUnc) return -1;
#if LOCAL_PATH_LEAK
        saved = uri.LocalPath;
#endif
        return uri.LocalPath.Length;
    }

    // A value of a built-in type is a copy, so it may leave the round.
    static int NumberItem(int item)
    {
        using var round = Temporary.Open();
        var items = new System.Collections.Generic.List<int>();
        items.Add(item);
        return items[0];
    }

    static bool BoolItem(bool item)
    {
        using var round = Temporary.Open();
        var items = new System.Collections.Generic.List<bool>();
        items.Add(item);
        return items[0];
    }

    static char CharItem(char item)
    {
        using var round = Temporary.Open();
        var items = new System.Collections.Generic.List<char>();
        items.Add(item);
        return items[0];
    }

    static bool CheckItems() =>
        NumberItem(-7) == -7 && BoolItem(true) && !BoolItem(false) && CharItem('é') == 'é';

    static bool CheckNumbers(int factor)
    {
        using var round = Temporary.Open();
        var n = BigInteger.Parse("12345678901234567890123");
        var m = n * new BigInteger(factor) + 1;
        return m > n && m.IsEven && (int)(m % 10) == 0 &&
            BigInteger.Pow(2, 100) == (BigInteger.One << 100) &&
            BigInteger.IsNegative(BigInteger.CopySign(m, -n)) &&
            m.ToByteArray().Length > 8 && m.Sign == 1;
    }

#if LIST_RETURN
    static string Leak()
    {
        using var round = Temporary.Open();
        var words = new System.Collections.Generic.List<string> { "a" };
        return words[0];
    }
#elif LIST_STRUCT
    // A BigInteger can hold an array, so it isn't a plain number.
    static BigInteger Leak(BigInteger item)
    {
        using var round = Temporary.Open();
        var items = new System.Collections.Generic.List<BigInteger>();
        items.Add(item);
        return items[0];
    }
#elif LIST_GENERIC
    static T Leak<T>(T item)
    {
        using var round = Temporary.Open();
        var items = new System.Collections.Generic.List<T>();
        items.Add(item);
        return items[0];
    }
#elif LOCAL_PATH_LEAK
    static string saved;
#elif BIGINT_LEAK
    static BigInteger saved;
    static void Leak(BigInteger a, BigInteger b)
    {
        using var round = Temporary.Open();
        saved = a + b;
    }
#elif BIGINT_ARRAY
    static void Leak(BigInteger[] output)
    {
        using var round = Temporary.Open();
        output[0] = new BigInteger(42);
    }
#elif BIGINT_RETURN
    static BigInteger Leak(BigInteger a)
    {
        using var round = Temporary.Open();
        return BigInteger.CopySign(-a, a);
    }
#elif BIGINT_TEXT
    static string saved;
    static void Leak(BigInteger n)
    {
        using var round = Temporary.Open();
        var copy = n;
        saved = copy.ToString();
    }
#elif BIGINT_PROVIDER
    static void Parse(IFormatProvider provider)
    {
        using var round = Temporary.Open();
        _ = BigInteger.Parse("42", provider);
    }
#elif ARENA_LEAK
    static int[] saved;
    static void Leak(Arena arena)
    {
        using var round = Temporary.Open(arena);
        saved = new int[2];
    }
#elif ARENA_TASK
    static void Start(Arena arena, Action work)
    {
        using var round = Temporary.Open(arena);
        Task.Run(work);
    }
#elif ARENA_FIBER
    static void Start(Arena arena, Action<int> work)
    {
        using var round = Temporary.Open(arena);
        Fiber.Spawn(1, work);
    }
#endif

#if ARENA_YIELD_LEAK
    static int[] saved;
#endif
    static int AcrossYield(Arena arena, int marker)
    {
        using var round = Temporary.Open(arena);
        var values = new int[1];
        values[0] = marker;
        Fiber.Yield();
#if ARENA_YIELD_LEAK
        saved = values;
#endif
        return values[0];
    }

    static int Worker(int marker)
    {
        var arena = Arena.Create(4096);
        nuint before = arena.Used;
        int result = CountDistinct(arena, [0, 255, 0, 42]);
        if (CountDistinct(arena, [42, 42]) != 1 || arena.Used != before) result = -1;
#if !ZERO_DOTNET
        if (arena.PeakUsed == before) result = -1;
#endif
        if (LocalPathLength(arena, "file:///a%20b") != 4 || arena.Used != before)
            result = -1;
        if (FactorialDigits(arena, 100) != 158 || arena.Used != before ||
            FactorialDigits(arena, 20) != 19 || arena.Used != before || !CheckNumbers(3) || !CheckItems())
            result = -1;
        if (marker != 0 && (AcrossYield(arena, marker) != marker || arena.Used != before))
            result = -1;
        // SAFETY: the calls returned only scalars and closed their rounds.
        unsafe { arena.Destroy(); }
        return result;
    }

    static int Main()
    {
        int first = 0, second = 0;
        Fiber.Spawn(1, n => first = Worker(n));
        Fiber.Spawn(2, n => second = Worker(n));
        var task = Task.Run(() => Worker(0));
        Fiber.Run();
        return first == 3 && second == 3 && task.Result == 3 ? 0 : 1;
    }
}
