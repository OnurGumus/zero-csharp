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

#if LOCAL_PATH_LEAK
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
#elif ARENA_YIELD
    static void Suspend(Arena arena)
    {
        using var round = Temporary.Open(arena);
        Fiber.Yield();
    }
#endif

    static int Worker()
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
            FactorialDigits(arena, 20) != 19 || arena.Used != before || !CheckNumbers(3))
            result = -1;
        // SAFETY: the calls returned only scalars and closed their rounds.
        unsafe { arena.Destroy(); }
        return result;
    }

    static int Main()
    {
        int fiber = 0;
        Fiber.Spawn(0, _ => fiber = Worker());
        var task = Task.Run(Worker);
        Fiber.Run();
        return fiber == 3 && task.Result == 3 ? 0 : 1;
    }
}
