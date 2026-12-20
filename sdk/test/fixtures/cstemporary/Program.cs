#nullable enable
using System.Collections.Generic;
using System;
using System.Runtime.CompilerServices;

static class Program
{
#if LEAK || (NATIVE_LEAK && BFLAT)
    static int[]? s_cache;
#endif
    sealed class Config
    {
#if OUTER
        public int[]? Saved;
#endif
        public int Count = 16;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int[] Receive(int count) => new int[count];

#if LEAK || (NATIVE_LEAK && BFLAT)
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Remember(int[] value) => s_cache = value;

#endif
    // docs:temporary
    static int CountDishes()
    {
        using var scope = Temporary.Open();
        var order = new List<string> { "Soup", "Bread" };
        return order.Count;
    }
    // docs:end

    static int CountItems([Borrowed] List<string> order) => order.Count;

    [NoEscape, CheckOwnership]
    static int CountLunch()
    {
#if LATE
        List<string> order;
        {
            using var scope = Temporary.Open();
            order = new List<string> { "Soup", "Bread" };
        }
#else
        using var scope = Temporary.Open();
        var order = new List<string> { "Soup", "Bread" };
#endif
        return CountItems(order);
    }

#if CAPTURE
    static Func<int>? s_read;
#endif

#if START_TASK
    static void StartTask(Action work)
    {
        using var scope = Temporary.Open();
        System.Threading.Tasks.Task.Run(work);
    }
#elif START_FIBER
    static void StartFiber(Action<int> work)
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(42, work);
    }
#endif

    static int Main()
    {
        var config = new Config();
        if (CountDishes() != 2 || CountLunch() != 2) return 1;
        if (Temporary.Run(static () => Receive(8).Length) != 8) return 1;
        if (Temporary.Run(static () => Receive(4)).Length != 4) return 1;
#if UNPAIRED
        var unpaired = Temporary.Open();
        unpaired.Dispose();
#endif
        int total = 0;
#if CARRY
        var previous = new int[1];
#endif
        for (int i = 0; i < 1000; ++i)
        {
            using var round = Temporary.Open();
            var cells = Receive(config.Count);
#if LEAK || (NATIVE_LEAK && BFLAT)
            Remember(cells);
#elif CARRY
            total += previous.Length;
            previous = cells;
#elif OUTER
            config.Saved = cells;
#elif OPAQUE
            Console.WriteLine(cells.Length);
#elif CAPTURE
            s_read = () => cells.Length;
#endif
            total += cells.Length;
        }
        return total == 1000 * config.Count ? 0 : 1;
    }
}
