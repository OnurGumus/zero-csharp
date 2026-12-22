// Test: fibers and async methods in many different orders. The scheduler runs
// what is ready first come, first served, so the other tests only ever see
// one order. FiberTestHooks.RandomOrder (lib/Fibers.cs) picks at random
// instead, from a seed, and each check here runs again for every seed. What
// is checked holds in any order: nothing lost, nothing twice, never two
// inside a lock. The library also stops the program if a fiber is on two of
// its lists, or if none can ever run again.
//
// Only built with ZERO_TEST_HOOKS=1: without it the hook isn't in lib/, and
// this prints that it did nothing. Exit code = number of failed checks.
// Build: ZERO_TEST_HOOKS=1 ./build.sh FiberOrder
// Usage: FiberOrder [seeds [first]]          300 seeds from 1
//        FiberOrder 1 <seed> trace           one seed, naming each check first
// A check that fails prints its seed. If the program was stopped or crashed,
// run it with the same numbers and trace: the last line is the check and seed.

#if ZERO_TEST_HOOKS
using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace FiberOrderSample;

// What was received or done, from any fiber.
public sealed class Log
{
    public readonly int[] Seen = new int[64];
    public int Count;
    public bool Ok = true;

    public void Add(int value)
    {
        Count++;
        if ((uint)value < (uint)Seen.Length)
            Seen[value]++;
        else
            Ok = false;
    }

    // Each of 0 to count - 1, once.
    public bool Once(int count)
    {
        if (!Ok || Count != count)
            return false;
        for (int i = 0; i < Seen.Length; i++)
            if (Seen[i] != (i < count ? 1 : 0))
                return false;
        return true;
    }
}

public sealed class Round
{
    public readonly Log Log = new Log();
    public FiberChannel<int> Channel = new FiberChannel<int>(0);
    public Channel<int> Async = System.Threading.Channels.Channel.CreateUnbounded<int>();
    public CancellationTokenSource Cancel = new CancellationTokenSource();
    public SemaphoreSlim Gate = new SemaphoreSlim(1);
    public System.Threading.Lock Lock = new System.Threading.Lock();
    public TaskCompletionSource<int> Source = new TaskCompletionSource<int>();
    public Pipe? Pipe;
    public int Senders, Each, Inside, Most, Total, Limit;
}

public static class Program
{
    static int s_failures;
    static bool s_trace;

    // What the test itself chooses: sizes, and where fibers yield.
    static SeededRandom s_random;

    static void MaybeYield()
    {
        for (int i = s_random.Next(3); i > 0; i--)
            Fiber.Yield();
    }

    static async Task MaybeYieldAsync()
    {
        for (int i = s_random.Next(3); i > 0; i--)
            await Task.Yield();
    }

    static void Check(string name, Func<bool> check, int seeds, int first)
    {
        int failed = 0;
        for (int seed = first; seed < first + seeds; seed++)
        {
            if (s_trace)
                Out.Line($"{name}, seed {seed}");
            s_random = new SeededRandom((ulong)seed);
            FiberTestHooks.RandomOrder(~(ulong)seed); // other numbers than s_random's
            bool ok = check();
            FiberTestHooks.RandomOrder(0);
            if (!ok && failed++ < 3)
                Out.Line($"  failed: {name}, seed {seed}");
        }
        if (failed != 0)
            s_failures++;
        Out.Line($"{(failed == 0 ? "PASS" : "FAIL")} {name}");
    }

    // Several senders and receivers on one channel, then Close: each value
    // arrives once, and a receiver sees each sender's in the order sent.
    static bool Channels()
    {
        var round = new Round { Channel = new FiberChannel<int>(s_random.Next(4)), Senders = s_random.Next(1, 4), Each = s_random.Next(1, 9) };
        int receivers = s_random.Next(1, 4), all = round.Senders * round.Each;
        for (int i = 0; i < receivers; i++)
            Fiber.Spawn(round, static r =>
            {
                Span<int> last = stackalloc int[4];
                last.Fill(-1);
                while (r.Channel.Receive(out int value))
                {
                    r.Log.Add(value);
                    int sender = value / r.Each;
                    r.Log.Ok &= value > last[sender];
                    last[sender] = value;
                    MaybeYield();
                }
            });
        for (int i = round.Senders - 1; i >= 0; i--)
            Fiber.Spawn((round, i), static s =>
            {
                for (int k = 0; k < s.round.Each; k++)
                {
                    MaybeYield();
                    s.round.Channel.Send(s.i * s.round.Each + k);
                }
                if (--s.round.Senders == 0)
                    s.round.Channel.Close();
            });
        Fiber.Run();
        return round.Log.Once(all);
    }

    // Receivers that give up when a token is canceled: a value goes to one
    // of them or stays for the last receiver, which has no token.
    static bool CanceledReceives()
    {
        var round = new Round { Channel = new FiberChannel<int>(s_random.Next(3)), Each = s_random.Next(1, 17) };
        for (int i = s_random.Next(1, 4); i > 0; i--)
            Fiber.Spawn(round, static r =>
            {
                while (r.Channel.Receive(out int value, r.Cancel.Token))
                {
                    r.Log.Add(value);
                    MaybeYield();
                }
            });
        Fiber.Spawn(round, static r =>
        {
            for (int k = 0; k < r.Each; k++)
            {
                r.Channel.Send(k);
                MaybeYield();
            }
            r.Channel.Close();
        });
        Fiber.Spawn(round, static r =>
        {
            for (int i = s_random.Next(6); i > 0; i--)
                Fiber.Yield();
            r.Cancel.Cancel();
            while (r.Channel.Receive(out int value))
                r.Log.Add(value);
        });
        Fiber.Run();
        return round.Log.Once(round.Each);
    }

    // Bytes through a small pipe, in pieces of any size, arrive in order.
    static bool Pipes()
    {
        Arena arena = Arena.Create(1024);
        var round = new Round { Pipe = new Pipe(arena, s_random.Next(1, 8)), Each = s_random.Next(1, 60) };
        Fiber.Spawn(round, static r =>
        {
            Span<byte> piece = stackalloc byte[16];
            for (int at = 0; at < r.Each;)
            {
                int n = Math.Min(s_random.Next(1, 17), r.Each - at);
                for (int i = 0; i < n; i++)
                    piece[i] = (byte)(at + i);
                r.Log.Ok &= r.Pipe!.Write(piece.Slice(0, n));
                at += n;
                MaybeYield();
            }
            r.Pipe!.Close();
        });
        Fiber.Spawn(round, static r =>
        {
            Span<byte> piece = stackalloc byte[16];
            int n;
            while ((n = r.Pipe!.Read(piece.Slice(0, s_random.Next(1, 17)))) > 0)
            {
                for (int i = 0; i < n; i++)
                    r.Log.Ok &= piece[i] == (byte)r.Total++;
                MaybeYield();
            }
        });
        Fiber.Run();
        unsafe { arena.Destroy(); } // SAFETY: both fibers have ended, and nothing else has the pipe
        return round.Log.Ok && round.Total == round.Each;
    }

    // Several fibers at each end of a pipe: their pieces may mix, but every
    // byte arrives once, and Close wakes every reader that waits.
    static bool SharedPipes()
    {
        Arena arena = Arena.Create(1024);
        var round = new Round { Pipe = new Pipe(arena, s_random.Next(1, 8)), Senders = s_random.Next(1, 4), Each = s_random.Next(1, 17) };
        int all = round.Senders * round.Each;
        for (int i = s_random.Next(1, 4); i > 0; i--)
            Fiber.Spawn(round, static r =>
            {
                Span<byte> piece = stackalloc byte[4];
                int n;
                while ((n = r.Pipe!.Read(piece.Slice(0, s_random.Next(1, 5)))) > 0)
                {
                    for (int k = 0; k < n; k++)
                        r.Log.Add(piece[k]);
                    MaybeYield();
                }
            });
        for (int i = round.Senders - 1; i >= 0; i--)
            Fiber.Spawn((round, i), static s =>
            {
                Span<byte> piece = stackalloc byte[16];
                for (int k = 0; k < s.round.Each; k++)
                    piece[k] = (byte)(s.i * s.round.Each + k);
                MaybeYield();
                s.round.Log.Ok &= s.round.Pipe!.Write(piece.Slice(0, s.round.Each));
                if (--s.round.Senders == 0)
                    s.round.Pipe!.Close();
            });
        Fiber.Run();
        unsafe { arena.Destroy(); } // SAFETY: as in Pipes
        return round.Log.Once(all);
    }

    static void Enter(Round r)
    {
        r.Inside++;
        r.Most = Math.Max(r.Most, r.Inside);
        r.Total++;
    }

    // A semaphore, waited for by fibers and async methods, some of which give
    // up when a token is canceled: never too many inside, and every count
    // comes back.
    static bool Semaphores()
    {
        int limit = s_random.Next(1, 3);
        var round = new Round { Gate = new SemaphoreSlim(limit), Limit = limit };
        for (int i = s_random.Next(1, 4); i > 0; i--)
        {
            Fiber.Spawn(round, static r =>
            {
                MaybeYield();
                r.Gate.Wait();
                Enter(r);
                MaybeYield();
                r.Inside--;
                r.Gate.Release();
            });
            _ = EnterAsync(round, i % 2 == 0);
        }
        Fiber.Spawn(round, static r => { MaybeYield(); r.Cancel.Cancel(); });
        Fiber.Run();
        return round.Most <= limit && round.Inside == 0 && round.Gate.CurrentCount == limit;
    }

    static async Task EnterAsync(Round r, bool canGiveUp)
    {
        await MaybeYieldAsync();
        Task wait = r.Gate.WaitAsync(canGiveUp ? r.Cancel.Token : default);
        await wait.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (wait.IsCanceled)
            return;
        Enter(r);
        await MaybeYieldAsync();
        r.Inside--;
        r.Gate.Release();
    }

    // Lock, and lock on an object, held across yields and taken twice.
    static bool Locks()
    {
        var round = new Round();
        int fibers = s_random.Next(2, 5);
        for (int i = 0; i < fibers; i++)
            Fiber.Spawn(round, static r =>
            {
                MaybeYield();
                lock (r.Lock)
                {
                    Enter(r);
                    MaybeYield();
                    lock (r.Lock)
                        MaybeYield();
                    r.Inside--;
                }
                lock (r.Log)
                {
                    Enter(r);
                    MaybeYield();
                    lock (r.Log)
                        MaybeYield();
                    r.Inside--;
                }
            });
        // The two locks don't keep each other out: up to one in each.
        Fiber.Run();
        return round.Most <= 2 && round.Inside == 0 && round.Total == fibers * 2;
    }

    // Many wait for one task, blocking or with await: each gets its result.
    static bool Waiters()
    {
        var round = new Round();
        int each = s_random.Next(1, 5);
        for (int i = 0; i < each; i++)
        {
            Fiber.Spawn(round, static r => { MaybeYield(); int value = r.Source.Task.Result; r.Total += value; });
            _ = AddAsync(round);
        }
        Fiber.Spawn(round, static r => { MaybeYield(); r.Source.SetResult(7); });
        Fiber.Run();
        return round.Total == each * 2 * 7;
    }

    static async Task AddAsync(Round r)
    {
        await MaybeYieldAsync();
        int value = await r.Source.Task; // not in the +=, which reads Total first
        r.Total += value;
        await MaybeYieldAsync();
    }

    // Async methods that block (Result) instead of awaiting, while the one
    // they wait for is itself an async method that is ready to go on.
    static bool BlockingInAsync()
    {
        var round = new Round { Each = s_random.Next(1, 5) };
        for (int i = 0; i < round.Each; i++)
            _ = BlockAsync(round);
        _ = CompleteAsync(round);
        Fiber.Run();
        return round.Total == round.Each * 7;
    }

    static async Task BlockAsync(Round r)
    {
        await Task.Yield(); // leaves Main, which has yet to start CompleteAsync
        await MaybeYieldAsync();
        int value = r.Source.Task.Result;
        r.Total += value;
        await MaybeYieldAsync();
    }

    static async Task CompleteAsync(Round r)
    {
        await MaybeYieldAsync();
        r.Source.SetResult(7);
    }

    // Task.Run, WhenAll and WhenAny over methods that end in any order.
    static bool Tasks()
    {
        var round = new Round { Each = s_random.Next(1, 7) };
        Task<int> all = AllAsync(round);
        Fiber.Run();
        return all.IsCompletedSuccessfully && all.Result == round.Each * (round.Each - 1) / 2 && round.Log.Once(round.Each);
    }

    static async Task<int> AllAsync(Round r)
    {
        var tasks = new Task<int>[r.Each];
        for (int i = 0; i < tasks.Length; i++)
        {
            int number = i;
            tasks[i] = i % 2 == 0
                ? NumberAsync(r, number)
                : Task.Run(() => { MaybeYield(); r.Log.Add(number); return number; });
        }
        Task<int> any = await Task.WhenAny(tasks);
        r.Log.Ok &= any.IsCompleted;
        int sum = 0;
        foreach (int number in await Task.WhenAll(tasks))
            sum += number;
        return sum;
    }

    static async Task<int> NumberAsync(Round r, int number)
    {
        await MaybeYieldAsync();
        r.Log.Add(number);
        return number;
    }

    // System.Threading.Channels, with every way to read, and reads that are
    // canceled: each value arrives once.
    static bool AsyncChannels()
    {
        int capacity = s_random.Next(4);
        var round = new Round
        {
            Async = capacity == 0 ? Channel.CreateUnbounded<int>() : Channel.CreateBounded<int>(capacity),
            Senders = s_random.Next(1, 4),
            Each = s_random.Next(1, 9),
        };
        int all = round.Senders * round.Each;
        _ = ReadCanceledAsync(round);
        _ = ReadWhenReadyAsync(round);
        _ = ReadAllAsync(round);
        Fiber.Spawn(round, static r =>
        {
            while (r.Async.Reader.Read(out int value))
            {
                r.Log.Add(value);
                MaybeYield();
            }
        });
        for (int i = round.Senders - 1; i >= 0; i--)
            _ = WriteAsync(round, i);
        Fiber.Spawn(round, static r => { MaybeYield(); MaybeYield(); r.Cancel.Cancel(); });
        Fiber.Run();
        return round.Log.Once(all) && round.Async.Reader.Completion.IsCompleted;
    }

    static async Task WriteAsync(Round r, int sender)
    {
        for (int k = 0; k < r.Each; k++)
        {
            await MaybeYieldAsync();
            await r.Async.Writer.WriteAsync(sender * r.Each + k);
        }
        if (--r.Senders == 0)
            r.Async.Writer.Complete();
    }

    static async Task ReadCanceledAsync(Round r)
    {
        while (true)
        {
            Task<int> read = r.Async.Reader.ReadAsync(r.Cancel.Token).AsTask();
            await ((Task)read).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (!read.IsCompletedSuccessfully)
                return; // canceled, or closed and empty
            r.Log.Add(read.Result);
        }
    }

    static async Task ReadWhenReadyAsync(Round r)
    {
        while (await r.Async.Reader.WaitToReadAsync())
            while (r.Async.Reader.TryRead(out int value))
            {
                r.Log.Add(value);
                await MaybeYieldAsync();
            }
    }

    static async Task ReadAllAsync(Round r)
    {
        await foreach (int value in r.Async.Reader.ReadAllAsync())
        {
            r.Log.Add(value);
            await MaybeYieldAsync();
        }
    }

    // Each fiber's Arena.Scratch memory and Catch.Run stay its own while
    // others run inside theirs.
    static bool OwnState()
    {
        var round = new Round();
        int fibers = s_random.Next(2, 6);
        for (int i = 0; i < fibers; i++)
            Fiber.Spawn((round, i), static s => Arena.Scratch(s, Fill));
        for (int i = 0; i < fibers; i++)
            Fiber.Spawn((round, i), static s =>
            {
                var error = Catch.Run(() =>
                {
                    MaybeYield();
                    throw new InvalidOperationException(s.i.ToString());
                });
                s.round.Log.Ok &= error is InvalidOperationException && error.Message == s.i.ToString();
            });
        Fiber.Run();
        return round.Log.Once(fibers);
    }

    static void Fill(scoped ScratchScope scratch, (Round round, int i) s)
    {
        Span<int> outer = scratch.AllocSpan<int>(100);
        outer.Fill(s.i);
        MaybeYield();
        Arena.Scratch(s.i, static (scoped ScratchScope inner, int i) =>
        {
            Span<int> own = inner.AllocSpan<int>(200);
            own.Fill(-i);
            MaybeYield();
            foreach (int value in own)
                if (value != -i)
                    Environment.FailFast("an inner Scratch buffer was overwritten");
        });
        foreach (int value in outer)
            s.round.Log.Ok &= value == s.i;
        s.round.Log.Add(s.i);
    }

    // Sleeps and delays that a token ends early, in any order with others.
    static bool CanceledSleeps()
    {
        var round = new Round { Each = s_random.Next(1, 5) };
        for (int i = 0; i < round.Each; i++)
        {
            Fiber.Spawn(round, static r => { MaybeYield(); r.Log.Ok &= !Fiber.Sleep(60_000, r.Cancel.Token); r.Total++; });
            _ = DelayAsync(round);
        }
        Fiber.Spawn(round, static r => { MaybeYield(); r.Cancel.Cancel(); });
        Fiber.Run();
        return round.Log.Ok && round.Total == round.Each * 2;
    }

    static async Task DelayAsync(Round r)
    {
        await MaybeYieldAsync();
        Task delay = Task.Delay(60_000, r.Cancel.Token);
        await delay.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        r.Log.Ok &= delay.IsCanceled;
        r.Total++;
    }

    // A mistake that the usual order hides: the reader takes it for granted
    // that the writer, spawned before it, has already run.
    static bool Hidden()
    {
        var round = new Round();
        Fiber.Spawn(round, static r => r.Total = 1);
        Fiber.Spawn(round, static r => r.Log.Ok = r.Total == 1);
        Fiber.Run();
        return round.Log.Ok;
    }

    static void FindsHidden()
    {
        bool usual = Hidden();
        int found = 0;
        for (ulong seed = 1; seed <= 50; seed++)
        {
            FiberTestHooks.RandomOrder(seed);
            if (!Hidden())
                found++;
        }
        FiberTestHooks.RandomOrder(0);
        bool ok = usual && found is > 0 and < 50;
        if (!ok)
            s_failures++;
        Out.Line($"{(ok ? "PASS" : "FAIL")} A mistake the usual order hides is found");
    }

    public static int Main(string[] args)
    {
        int seeds = args.Length > 0 ? int.Parse(args[0]) : 300;
        int first = args.Length > 1 ? int.Parse(args[1]) : 1;
        s_trace = args.Length > 2;
        Check("Channels", Channels, seeds, first);
        Check("Receives given up", CanceledReceives, seeds, first);
        Check("Pipes", Pipes, seeds, first);
        Check("Pipes with many readers and writers", SharedPipes, seeds, first);
        Check("Semaphores", Semaphores, seeds, first);
        Check("Locks", Locks, seeds, first);
        Check("Waiters on one task", Waiters, seeds, first);
        Check("Async methods that block", BlockingInAsync, seeds, first);
        Check("Task.Run, WhenAll, WhenAny", Tasks, seeds, first);
        Check("System.Threading.Channels", AsyncChannels, seeds, first);
        Check("Scratch and Catch.Run", OwnState, seeds, first);
        Check("Sleeps and delays given up", CanceledSleeps, seeds, first);
        FindsHidden();
        return s_failures;
    }
}
#else
namespace FiberOrderSample;

public static class Program
{
    public static int Main()
    {
        Out.Line("FiberOrder needs ZERO_TEST_HOOKS=1: nothing checked");
        return 0;
    }
}
#endif
