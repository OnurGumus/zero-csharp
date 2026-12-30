// ZERO028: an arena, ArenaList or Dict shared between threads. Each line
// marked "warns" must get the warning, and no other line.
using Microsoft.Extensions.DependencyInjection;
using System.Threading;
using System.Threading.Tasks;

static class Program
{
    static readonly Arena s_arena = Arena.Create(4096);
    static readonly ArenaList<int> s_seen = ArenaList<int>.Create(s_arena);

    static void Main()
    {
        UsedBeforeWait();
        WaitsFirst();
        AddsInParallel();
        ReadsInParallel();
        AddsUnderLock();
        AddsThroughHelper();
        AddsThroughStrDict();
        AddsToStatic();
    }

    sealed class Clock { }

    static void Resolve(ServiceProvider provider)
    {
        var work = Task.RunOnThread(() => { provider.GetRequiredService<Clock>(); });
        provider.GetRequiredService<Clock>();
        provider.CreateScope().Dispose();
        work.Wait();
    }

    static void ResolveByType(ServiceProvider provider)
    {
        var work = Task.RunOnThread(() => { provider.GetService(typeof(Clock)); });
        provider.GetRequiredService(typeof(Clock));
        work.Wait();
        using var scratch = Temporary.Open();
    }

    static void CloseWhileResolvingByType(ServiceProvider provider)
    {
        var work = Task.RunOnThread(() => { provider.GetRequiredService(typeof(Clock)); });
        provider.Dispose(); // warns
        work.Wait();
    }

    static void TwoWorkers(ServiceProvider provider)
    {
        var first = Task.RunOnThread(() => { provider.GetRequiredService<Clock>(); });
        var second = Task.RunOnThread(() => { provider.GetService<Clock>(); });
        first.Wait();
        second.Wait();
    }

    static void WorkerCloses(ServiceProvider provider)
    {
        var work = Task.RunOnThread(() => provider.Dispose());
        provider.GetRequiredService<Clock>(); // warns
        work.Wait();
    }

    static void Close(ServiceProvider provider)
    {
        var work = Task.RunOnThread(() => { provider.GetRequiredService<Clock>(); });
        provider.Dispose(); // warns
        work.Wait();
    }

    static void CloseScope(ServiceScope scope)
    {
        var work = Task.RunOnThread(() => { scope.ServiceProvider.GetRequiredService<Clock>(); });
        scope.Dispose(); // warns
        work.Wait();
    }

    static void InArena(Arena arena)
    {
        Arena.ObjectScope objects;
        unsafe { objects = arena.AllocateObjectsHere(); }
        using var lifetime = objects;
        var provider = new ServiceCollection().BuildServiceProvider();
        var work = Task.RunOnThread(() => { provider.GetRequiredService<Clock>(); });
        provider.GetRequiredService<Clock>(); // warns
        work.Wait();
        provider.Dispose();
    }

    static void UsedBeforeWait()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        list.Add(2); // warns
        t.Wait();
    }

    static void WaitsFirst()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        Task t = Task.RunOnThread(() => { list.Add(1); });
        t.Wait();
        list.Add(2);
    }

    static void AddsInParallel()
    {
        Dict<int, int> squares = Dict<int, int>.Create(s_arena);
        Parallel.For(0, 100, squares, static (map, i) => map.Set(i, i * i)); // warns
    }

    static void ReadsInParallel()
    {
        ArenaList<int> list = ArenaList<int>.Create(s_arena);
        list.Add(7);
        long[] sums = new long[100];
        Parallel.For(0, 100, (list, sums), static (s, i) => s.sums[i] = s.list.Get(0) + i);
    }

    sealed class Guarded
    {
        public ArenaList<int> List = ArenaList<int>.Create(s_arena);
        public readonly Lock Gate = new();
    }

    static void AddsUnderLock()
    {
        var g = new Guarded();
        Parallel.For(0, 100, g, static (g, i) =>
        {
            lock (g.Gate)
                g.List.Add(i);
        });
    }

    static void AddsThroughHelper()
    {
        Arena arena = Arena.Create(4096);
        Parallel.For(0, 100, arena, static (a, i) => Keep(a, i)); // warns
    }

    static void Keep(Arena a, int i) => ArenaList<int>.Create(a).Add(i);

    // StrDict grows into its arena in lib/'s code, which the check follows.
    static void AddsThroughStrDict()
    {
        StrDict<int> names = StrDict<int>.Create(s_arena);
        Parallel.For(0, 100, names, static (d, i) => d.Set("n", i)); // warns
    }

    static void AddsToStatic()
    {
        Parallel.For(0, 100, 0, static (_, i) => s_seen.Add(i)); // warns
    }
}
