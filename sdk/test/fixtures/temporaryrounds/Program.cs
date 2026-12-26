#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

static class Program
{
    // docs:ticks
    static int ThreeTicks()
    {
        using var scope = Temporary.Open();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10));
        int ticks = 0;
        while (ticks < 3 && timer.WaitForNextTick()) ticks++;
        return ticks;
    }
    // docs:end

    // docs:delays
    static async Task<int> CountPauses(int count)
    {
        int done = 0;
        while (done < count)
        {
            await Temporary.Delay(10);
            done++;
        }
        return done;
    }
    // docs:end

    // docs:events
    sealed class FiveTicks : IDisposable
    {
        readonly System.Timers.Timer timer = new(20);
        int ticks;

        public FiveTicks()
        {
            timer.Elapsed += (_, _) =>
            {
                if (++ticks == 5) timer.Stop();
            };
        }

        public int Run()
        {
            ticks = 0;
            timer.Start();
            Fiber.Run();
            return ticks;
        }

        public void Dispose() => timer.Dispose();
    }
    // docs:end

    // docs:counter
    static void AddFive(FiberChannel<int> total)
    {
        for (int i = 0; i < 5; i++)
        {
            total.Receive(out int n);
            Fiber.Sleep(1);
            total.Send(n + 1);
        }
    }

    static int AddTen()
    {
        using var scope = Temporary.Open();
        var total = new FiberChannel<int>(1);
        total.Send(0);
        var add = new Action<FiberChannel<int>>(AddFive);
        Fiber.Spawn(total, add);
        Fiber.Spawn(total, add);
        Fiber.Run();
        total.Receive(out int result);
        return result;
    }
    // docs:end

    // docs:hits
    static readonly Action<int[], int> addHit =
        static (hits, _) => Interlocked.Increment(ref hits[0]);

    static int CountHits(int[] hits)
    {
        hits[0] = 0;
        Parallel.For(0, 100_000, hits, addHit);
        return hits[0];
    }
    // docs:end

#if REJECT
    static object? saved;
    static void BadSave(FiberChannel<int> channel) => saved = channel;

    static void Publish()
    {
        using var scope = Temporary.Open();
        var data = new FiberChannel<int>(1);
        Fiber.Spawn(data, new Action<FiberChannel<int>>(BadSave));
        Fiber.Run();
    }

    static void BadOuter(FiberChannel<int> channel)
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(channel, new Action<FiberChannel<int>>(AddFive));
        Fiber.Run();
    }

    static async Task<int> BadLoop(int n)
    {
        while (n > 0)
        {
            await Temporary.Delay(1);
            saved = new System.Collections.Generic.List<int>();
            n--;
        }
        return n;
    }

    static async Task<int> BadWait(int n)
    {
        while (n > 0)
        {
            await Task.Delay(1);
            n--;
        }
        return n;
    }

    static void Reject()
    {
        _ = new Temporary.AsyncHandler(BadLoop);
        _ = new Temporary.AsyncHandler(BadWait);
    }
#endif

    static int Main()
    {
        var pauses = new Temporary.AsyncHandler(CountPauses);
        using var events = new FiveTicks();
        var hits = new int[1];
        long before = 0;
        for (int i = 0; i <= 10; i++)
        {
            if (ThreeTicks() != 3) return 1;
            if (pauses.RunAsync(3).Result != 3 || pauses.Outstanding != 0) return 2;
            if (events.Run() != 5) return 3;
            if (AddTen() != 10 || Fiber.Count != 0) return 4;
            if (CountHits(hits) != 100_000) return 5;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
            if (GC.GetTotalAllocatedBytes() != before) return 6;
        }
        Console.WriteLine("rounds passed");
        return 0;
    }
}
