#nullable enable
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

static class Program
{
    // docs:fetch
    static async Task<int> Fetch(int id)
    {
        if (id < 0) throw new IOException("bad id");
        await Temporary.Delay(1);
        if (id == 0) throw new IOException("no reply");
        return id;
    }

    static bool Attempt(int id)
    {
        var error = Catch.Run(() =>
        {
            var handler = new Temporary.AsyncHandler(
                new Func<int, Task<int>>(Fetch));
            _ = handler.RunAsync(id).Result;
        });
        return error == null;
    }

    static bool TryFetch(int id)
    {
        using var scope = Temporary.Open();
        return Attempt(id);
    }
    // docs:end

    // docs:page
    static async Task<int> PageLength(int page)
    {
        string name = page == 1 ? "news" : "weather";
        await Temporary.Delay(page == 1 ? 3 : 1);
        string text = name + " page";
        return text.Length;
    }
    // docs:end

    // docs:both
    static async Task<int> ReadPage(int page, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        return await PageLength(page);
    }

    static async Task<int> Both(Temporary.Group group, int first)
    {
        var news = group.Run(first);
        var weather = group.Run(first + 1);
        int a = await news;
        int b = await weather;
        return a + b;
    }
    // docs:end

    static int ReadNow(int id, CancellationToken stop)
    {
        using var scope = Temporary.Open();
        var handler = new Temporary.AsyncHandler(
            new Func<int, Task<int>>(Fetch));
        int first = handler.RunAsync(id, stop).Result;
        int second = handler.RunAsync(id + 1, stop).Result;
        return first + second;
    }

    static bool CheckFaults()
    {
        using var stop = new CancellationTokenSource();
        var early = Catch.Run(() => { _ = ReadNow(-1, stop.Token); });
        var late = Catch.Run(() => { _ = ReadNow(0, stop.Token); });
        if (ReadNow(7, stop.Token) != 15) return false;
        stop.Cancel();
        var canceled = Catch.Run(() => { _ = ReadNow(1, stop.Token); });
        return early is IOException && early.Message == "bad id" &&
            late is IOException && late.Message == "no reply" &&
            canceled is OperationCanceledException;
    }

#if REJECT
    static object? saved;
    static ValueTask<int> pending;

    static void BadDrop()
    {
        using var scope = Temporary.Open();
        var handler = new Temporary.AsyncHandler(new Func<int, Task<int>>(Fetch));
        _ = handler.RunAsync(2);
    }

    static void BadPending()
    {
        using var scope = Temporary.Open();
        var handler = new Temporary.AsyncHandler(new Func<int, Task<int>>(Fetch));
        pending = handler.RunAsync(2);
    }

    static int BadBranch(bool skip)
    {
        using var scope = Temporary.Open();
        var handler = new Temporary.AsyncHandler(new Func<int, Task<int>>(Fetch));
        var task = handler.RunAsync(2);
        return skip ? 0 : task.Result;
    }

    static int BadTwice()
    {
        using var scope = Temporary.Open();
        var handler = new Temporary.AsyncHandler(new Func<int, Task<int>>(Fetch));
        var task = handler.RunAsync(2);
        return task.Result + task.Result;
    }

    static int BadOuter(Temporary.AsyncHandler handler)
    {
        using var scope = Temporary.Open();
        return handler.RunAsync(1).Result;
    }

    static void BadSave()
    {
        using var scope = Temporary.Open();
        saved = new Temporary.AsyncHandler(new Func<int, Task<int>>(Fetch));
    }

    static async Task<int> BadBody(int n)
    {
        await Task.Yield();
        saved = new IOException("escaped");
        return n;
    }

    static int UnsafeRequest()
    {
        using var scope = Temporary.Open();
        var handler = new Temporary.AsyncHandler(new Func<int, Task<int>>(BadBody));
        return handler.RunAsync(1).Result;
    }
#endif

    static int Main()
    {
        if (!CheckFaults()) return 6;
        Fiber.Spawn(0, static _ => { if (!CheckFaults()) Environment.Exit(7); });
        Fiber.Run();
        var one = new Temporary.AsyncHandler(PageLength);
        var pair = new Temporary.AsyncHandler(Both, ReadPage);
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            if (!TryFetch(1) || TryFetch(0) || TryFetch(-1)) return 1;
            if (one.RunAsync(1).Result != 9) return 2;
            if (pair.RunAsync(1).Result != 21) return 3;
            if (one.Outstanding != 0 || pair.Outstanding != 0 ||
                pair.ChildrenCompleted != 2 * (i + 1)) return 4;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
            if (GC.GetTotalAllocatedBytes() != before) return 5;
        }
        Console.WriteLine("requests passed");
        return 0;
    }
}
