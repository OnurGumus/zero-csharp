using System;
using System.Threading.Tasks;

static class Program
{
    static int CountPrimes(int limit)
    {
        int count = 0;
        for (int n = 2; n < limit; n++)
        {
            bool prime = true;
            for (int d = 2; d <= n / d && prime; d++)
                prime = n % d != 0;
            if (prime) count++;
        }
        return count;
    }

    // docs:primes
    static int PrimesBelow(int limit)
    {
        using (Temporary.Open())
        {
            int n = limit;
            var primes = Task.RunOnThread(() => CountPrimes(n));
            return primes.Result;
        }
    }
    // docs:end

    // docs:answer
    static int GetAnswer()
    {
        using (Temporary.Open())
        {
            var source = new ThreadCompletionSource<int>();
            var worker = Task.RunOnThread(() => source.SetResult(42));
            worker.Wait();
            return source.Task.Result;
        }
    }
    // docs:end

#if REJECT
    static int saved;
    static Task<int> kept;

    static int BadKeep(int limit)
    {
        using (Temporary.Open())
        {
            int n = limit;
            var worker = Task.RunOnThread(() => CountPrimes(n));
            int answer = worker.Result;
            kept = worker;
            return answer;
        }
    }

    static void BadDrop(int limit)
    {
        using (Temporary.Open())
        {
            int n = limit;
            _ = Task.RunOnThread(() => CountPrimes(n));
        }
    }

    static int BadSkip(int limit, bool skip)
    {
        using (Temporary.Open())
        {
            int n = limit;
            var task = Task.RunOnThread(() => CountPrimes(n));
            return skip ? 0 : task.Result;
        }
    }

    static int BadOther(int limit, Task<int> other)
    {
        using (Temporary.Open())
        {
            int n = limit;
            var worker = Task.RunOnThread(() => CountPrimes(n));
            int answer = other.Result;
            return worker.Result + answer;
        }
    }

    static int BadStore(int limit)
    {
        using (Temporary.Open())
        {
            int n = limit;
            return Task.RunOnThread(() => saved = n).Result;
        }
    }

    static int BadWorker()
    {
        using (Temporary.Open())
        {
            var source = new ThreadCompletionSource<int>();
            _ = Task.RunOnThread(() => source.SetResult(42));
            return source.Task.Result;
        }
    }

    static void BadSource()
    {
        using (Temporary.Open())
        {
            var source = new ThreadCompletionSource<int>();
            Task.RunOnThread(() => source.SetResult(42)).Wait();
        }
    }

    static int BadPublish()
    {
        using (Temporary.Open())
        {
            var source = new ThreadCompletionSource<int>();
            Task.RunOnThread(() => { source.SetResult(42); saved++; }).Wait();
            return source.Task.Result;
        }
    }
#endif

    static void Repeat()
    {
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            if (PrimesBelow(1000) != 168 || GetAnswer() != 42)
                throw new Exception("wrong result");
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before) throw new Exception("heap grew");
    }

    static void Main()
    {
        if (PrimesBelow(3_000_000) != 216816) throw new Exception("wrong count");
        Repeat();
        Fiber.Spawn(0, static _ => Repeat());
        Fiber.Run();
        Console.WriteLine("threads passed");
    }
}
