using System;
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

#if ARENA_LEAK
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
        // SAFETY: both calls returned only numbers and closed their rounds.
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
