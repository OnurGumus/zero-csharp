#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

static class Program
{
    // docs:pause
    static bool Pause(int milliseconds, CancellationToken stop)
    {
        using var scope = Temporary.Open();
        return Fiber.Sleep(milliseconds, stop);
    }
    // docs:end

    // docs:news
    static void PrintNews(string name, int limit, CancellationToken stop)
    {
        using var scope = Temporary.Open();
        long start = Environment.TickCount64;
        string page = name + " page";
        for (int part = 0; part < 5; part++)
        {
            long left = limit - (Environment.TickCount64 - start);
            if (left <= 0 || !Fiber.Sleep(left < 10 ? left : 10, stop) ||
                Environment.TickCount64 - start >= limit)
            {
                Console.WriteLine("gave up");
                return;
            }
        }
        Console.WriteLine(page);
    }
    // docs:end

    // docs:load
    static async Task<int> Load(int limit)
    {
        if (limit <= 0) return 0;
        long start = Environment.TickCount64;
        string page = "news page".ToUpperInvariant();
        await Temporary.Delay(limit < 50 ? limit : 50);
        if (Environment.TickCount64 - start >= limit) return 0;
        return page.Length;
    }
    // docs:end

    // docs:request
    static async Task<int> ReadPages()
    {
        var load = new Temporary.AsyncHandler(Load);
        int first = await load.RunAsync(20);
        int second = await load.RunAsync(2000);
        return first + second;
    }
    // docs:end

    // docs:work
    static int Work(CancellationToken stop)
    {
        using var scope = Temporary.Open();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(5));
        int steps = 0;
        while (!stop.IsCancellationRequested && timer.WaitForNextTick())
            if (!stop.IsCancellationRequested) steps++;
        return steps;
    }
    // docs:end

    // docs:cook
    static void Cook(string name, int milliseconds)
    {
        using var scope = Temporary.Open();
        string label = name + " for table 4";
        Fiber.Sleep(milliseconds);
        Console.WriteLine(label + ": ready");
    }
    // docs:end

    // docs:meal
    static void Meal()
    {
        Fiber.Spawn(30, static ms => Cook("tea", ms));
        Fiber.Spawn(10, static ms => Cook("toast", ms));
        Fiber.Run();
    }
    // docs:end

#if REJECT
    static object? saved;
    static void BadDelay(CancellationToken token)
    {
        using var scope = Temporary.Open();
        _ = Task.Delay(50, token);
    }

    static void BadWait(Task task, CancellationToken token)
    {
        using var scope = Temporary.Open();
        _ = task.WaitAsync(token);
    }

    static void BadRace(Task[] tasks)
    {
        using var scope = Temporary.Open();
        _ = Task.WhenAny(tasks);
    }

    static void BadSource()
    {
        using var scope = Temporary.Open();
        using var source = new CancellationTokenSource(10);
    }

    static void BadRegister(CancellationToken token, Action callback)
    {
        using var scope = Temporary.Open();
        token.Register(callback);
    }

    static void BadOuter(PeriodicTimer timer)
    {
        using var scope = Temporary.Open();
        timer.WaitForNextTick();
    }

    static void BadAsync()
    {
        using var scope = Temporary.Open();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(5));
        _ = timer.WaitForNextTickAsync();
    }

    static void BadProvider(TimeProvider clock)
    {
        using var scope = Temporary.Open();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), clock);
    }

    static void BadSave()
    {
        using var scope = Temporary.Open();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(5));
        saved = timer;
    }

    static string BadAfter()
    {
        using var scope = Temporary.Open();
        string result = "value".ToUpperInvariant();
        Fiber.Sleep(1);
        return result;
    }
#endif

    static int status;
    static void Round(CancellationToken stop)
    {
        if (!Pause(1, stop)) { status = 1; return; }
        PrintNews("news", 1, stop);
        PrintNews("news", 2000, stop);
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 100; i++)
            if (!Pause(0, stop)) { status = 2; return; }
        if (GC.GetTotalAllocatedBytes() != before) status = 3;
    }

    static void Interrupted(CancellationToken stop)
    {
        if (Pause(10_000, stop) || Pause(1, stop) || Work(stop) != 0)
            status = 4;
        PrintNews("news", 2000, stop);
    }

    static void Count(CancellationToken stop)
    {
        int count = Work(stop);
        if (count <= 0 || !stop.IsCancellationRequested) status = 5;
    }

    static int Main()
    {
        using var source = new CancellationTokenSource();
        bool notified = false;
        using var older = source.Token.Register(() => notified = true);
        Fiber.Spawn(source.Token, Round);
        Fiber.Run();
        // Walk the callback list after every temporary arena is gone.
        source.Cancel();
        if (!notified) return 11;
        if (status != 0) return status;

        using var cancel = new CancellationTokenSource();
        Fiber.Spawn(cancel.Token, Interrupted);
        Fiber.Spawn(cancel.Token, Count);
        Fiber.Spawn(cancel, static s => { Fiber.Sleep(20); s.Cancel(); });
        Fiber.Run();
        if (status != 0) return status;

        Meal();
        if (ReadPages().Result != 9) return 6;
        var load = new Temporary.AsyncHandler(Load);
        if (load.RunAsync(0).Result != 0 || load.RunAsync(1).Result != 0)
            return 7;
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 100; i++)
            if (load.RunAsync(1).Result != 0) return 8;
        if (load.Outstanding != 0 || load.Completed != 102) return 9;
        if (GC.GetTotalAllocatedBytes() != before) return 10;
        Console.WriteLine("waits passed");
        return 0;
    }
}
