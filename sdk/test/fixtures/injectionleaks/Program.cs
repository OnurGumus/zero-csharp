// Each case does the same round many times. After a warm-up the heap must
// not grow at all: a scope gives back everything it made.
//
//   injectionleaks CASE ROUNDS
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;

interface IClock { int Hour { get; } }
sealed class FixedClock : IClock { public int Hour => 9; }
interface IDb { int Rows { get; } }
sealed class Db : IDb, IDisposable
{
    public static int s_open;
    readonly List<string> _rows = new();
    public Db(IClock clock)
    {
        System.Threading.Interlocked.Increment(ref s_open);
        for (int i = 0; i < 40; i++) _rows.Add("row " + i + " at " + clock.Hour);
    }
    public int Rows => _rows.Count;
    public void Dispose() => System.Threading.Interlocked.Decrement(ref s_open);
}
sealed class Audit(IDb db) : IDisposable { public int Rows => db.Rows; public void Dispose() { } }
sealed class Orders
{
    readonly IDb _db;
    readonly Audit _audit;
    readonly int _hours;
    // foreach over an IEnumerable<T> makes an enumerator. Here it belongs to
    // the scope. In a method called from plain code nobody would free it.
    public Orders(IDb db, Audit audit, IEnumerable<IClock> clocks)
    {
        (_db, _audit) = (db, audit);
        foreach (var clock in clocks) _hours += clock.Hour;
    }
    public int Total => _db.Rows + _audit.Rows + _hours;
}
// The compiler keeps this lambda, and the one in the factory below, in a
// hidden static: made in the first scope, used by all of them.
sealed class Doubles { readonly Func<int, int> _twice = x => x * 2; public int Of(int x) => _twice(x); }
sealed class Asks(Func<int> ask) { public int Now => ask(); }
sealed class Fails { public Fails(IDb db) => throw new InvalidOperationException("no luck with " + db.Rows); }

interface INowhere { }
sealed class TwoWays { public TwoWays(IClock clock) { } public TwoWays(IDb db) { } }
sealed class Captive(IDb db) { public IDb Db => db; }
sealed class NeedsMissing(IDb db, INowhere nowhere) { public override string ToString() => db.Rows + " " + nowhere; }
sealed class Chicken(Egg egg) { public override string ToString() => "" + egg; }
sealed class Egg(Chicken chicken) { public override string ToString() => "" + chicken; }
sealed class BadClose(IDb db) : IDisposable
{
    public void Dispose() => throw new InvalidOperationException("can't close with " + db.Rows);
}

// A file that isn't closed shows up soon: a process may only have so many.
sealed class Page : IDisposable
{
    readonly FileStream _file = new("injectionleaks.txt", FileMode.OpenOrCreate, FileAccess.Read, FileShare.ReadWrite);
    public Page() => System.Threading.Interlocked.Increment(ref Db.s_open);
    public void Dispose() { _file.Dispose(); System.Threading.Interlocked.Decrement(ref Db.s_open); }
}
sealed class PageFails { public PageFails(Page page) => throw new InvalidOperationException("no luck with a page"); }

// Singletons for a provider that several threads fill at once.
sealed class Table<T>
{
    readonly List<string> _rows = new();
    public Table() { for (int i = 0; i < 20; i++) _rows.Add("row " + i); }
    public int Sum { get { int sum = 0; foreach (string row in _rows) sum += row.Length; return sum; } }
}

sealed class SlowClose(IDb db) : IDisposable
{
    public void Dispose()
    {
        for (int i = 0; i < 5; i++) Fiber.Yield();
        if (db.Rows != 40) Environment.FailFast("a closed scope's memory was used again");
    }
}

static class Program
{
    [ScopeSafe("made once, before any scope opens", nameof(Main))]
    static ServiceProvider s_provider;
    static long s_sum;

    static void Serve()
    {
        using var scope = s_provider.CreateScope();
        s_sum += scope.ServiceProvider.GetRequiredService<Orders>().Total;
        s_sum += scope.ServiceProvider.GetRequiredService<Audit>().Rows;
    }

    // A handler's own objects and a caught exception need an owner in plain
    // code. The server gives each request an object scope: so does this.
    static void Guarded(Arena arena, CatchAction<int> body, string expected)
    {
        Arena.ObjectScope objects;
        unsafe { objects = arena.OpenObjectScope(); } // SAFETY: nothing inside is kept
        using (objects)
        {
            int state = 0;
            var error = Catch.Run(ref state, body);
            Fiber.Run(); // the last of a fiber is over before its object goes
            if (error == null || !error.Message.StartsWith(expected, StringComparison.Ordinal))
                Environment.FailFast("expected another error: " + error?.Message);
        }
    }

    static readonly CatchAction<int> s_throwing = static (ref int _) =>
    {
        using var scope = s_provider.CreateScope();
        var orders = scope.ServiceProvider.GetRequiredService<Orders>();
        throw new InvalidOperationException("total " + orders.Total);
    };

    static readonly CatchAction<int> s_failing = static (ref int _) =>
    {
        using var scope = s_provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<Fails>();
    };

    static readonly CatchAction<int> s_badClose = static (ref int _) =>
    {
        using var scope = s_provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<BadClose>();
    };

    static readonly CatchAction<int> s_ambiguous = static (ref int _) =>
    {
        using var scope = s_provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<TwoWays>();
    };

    static ServiceProvider s_strict;
    static readonly CatchAction<int> s_captive = static (ref int _) =>
    {
        using var scope = s_strict.CreateScope();
        scope.ServiceProvider.GetRequiredService<Captive>();
    };

    static readonly CatchAction<int> s_missing = static (ref int _) =>
    {
        using var scope = s_provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<NeedsMissing>();
    };

    static readonly CatchAction<int> s_cycle = static (ref int _) =>
    {
        using var scope = s_provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<Chicken>();
    };

    static readonly CatchAction<int> s_file = static (ref int _) =>
    {
        using var scope = s_provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<Page>();
        throw new InvalidOperationException("after the page");
    };

    static readonly CatchAction<int> s_fileFails = static (ref int _) =>
    {
        using var scope = s_provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<PageFails>();
    };

    // A static of its own: C# would keep the lambda in one too, but make it
    // inside the round's object scope.
    static readonly Func<int> s_failingValue = static () =>
    {
        using var scope = s_provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<Fails>();
        return 1;
    };

    // The scope's memory goes before the outer Catch.Run looks at locks.
    static readonly CatchAction<int> s_lazy = static (ref int _) => s_sum += new Lazy<int>(s_failingValue).Value;

    // Every thread closes the same scope. One of them may.
    static void Race()
    {
        var scope = s_provider.CreateScope();
        if (scope.ServiceProvider.GetRequiredService<Orders>().Total != 89) Environment.FailFast("wrong total");
        Parallel.For(0, 8, _ =>
        {
            scope.Dispose();
            using var other = s_provider.CreateScope();
            if (other.ServiceProvider.GetRequiredService<Orders>().Total != 89)
                Environment.FailFast("two scopes in one memory");
        });
    }

    static readonly Action<ServiceScope> s_close = static scope => scope.Dispose();

    // Another fiber is closing the scope, and waits, when the code that
    // opened it throws. The memory has to stay until it's done.
    static readonly CatchAction<int> s_handedOver = static (ref int _) =>
    {
        var scope = s_provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<Orders>();
        scope.ServiceProvider.GetRequiredService<SlowClose>();
        Fiber.Spawn(scope, s_close);
        Fiber.Yield();
        throw new InvalidOperationException("while it closes");
    };

    // Everything a provider makes for itself is in its arena.
    static void Home()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IClock, FixedClock>();
        services.AddSingleton<Table<int>>();
        services.AddSingleton<Table<long>>();
        services.AddSingleton<Table<string>>();
        services.AddScoped<IDb, Db>();
        services.AddTransient<Audit>();
        services.AddScoped<Orders>();
        using var provider = services.BuildServiceProvider();
        Parallel.For(0, 8, i =>
        {
            using var scope = provider.CreateScope();
            var inner = scope.ServiceProvider;
            int sum = (i & 1) == 0 ? inner.GetRequiredService<Table<int>>().Sum + inner.GetRequiredService<Table<long>>().Sum
                : inner.GetRequiredService<Table<string>>().Sum + inner.GetRequiredService<Table<long>>().Sum;
            if (sum != 220 || inner.GetRequiredService<Orders>().Total != 89)
                Environment.FailFast("the provider's memory was mixed up");
        });
    }

    // A scope handed out of the object scope it was opened in, whose memory
    // is gone when the exception with the scope's text is copied.
    static void Outlives(Arena arena, int round, Action fail)
    {
        s_round = round;
        Arena.ObjectScope caught, objects;
        unsafe { caught = arena.OpenObjectScope(); } // SAFETY: nothing inside is kept
        using (caught)
        {
            Exception error = Catch.Run(fail);
            unsafe
            {
                // SAFETY: nothing in it is in use, and then only this round's strings.
                s_hands.Reset();
                objects = s_hands.OpenObjectScope();
            }
            using (objects)
                for (int i = 0; i < 40; i++) s_sum += ("overwritten " + i).Length; // what the ended scope had
            if (error.Message != s_texts[round & 1]) Environment.FailFast("wrong text: " + error.Message);
        }
    }

    static int s_round;
    static readonly string[] s_texts = { "text 0", "text 1" };
    static readonly Arena s_hands = Arena.Create();
    static readonly Action s_outlives = static () =>
    {
        ServiceScope scope = HandOut();
        throw new InvalidOperationException(scope.ServiceProvider.GetRequiredService<RoundText>().Text);
    };

    // A scope whose closing waits, on the thread of the Catch.Run that takes
    // it: neither can wait for the other.
    static ServiceScope s_open;
    static bool s_goOn, s_closed, s_fiberCloses;
    static readonly Action s_yields = static () => { Fiber.Yield(); Fiber.Yield(); };
    static readonly Action<int> s_dispose = static _ => s_open.Dispose();
    // A new fiber's objects go to the heap, so it needs an arena too.
    static readonly Action<int> s_catches = static _ =>
    {
        Arena.ObjectScope objects;
        unsafe { objects = s_hands.OpenObjectScope(); } // SAFETY: nothing inside is kept
        using (objects)
        {
            Exception error = Catch.Run(s_openThenFail);
            while (!s_closed) Fiber.Yield(); // then the scope's memory is gone
            CheckText(error);
        }
    };

    static void CheckText(Exception error)
    {
        using (var next = s_provider.CreateScope())
            for (int i = 0; i < 4; i++) s_sum += next.ServiceProvider.GetRequiredService<Orders>().Total;
        if (error.Message != s_texts[s_round & 1]) Environment.FailFast("wrong text: " + error.Message);
    }

    sealed class SlowToClose : IDisposable
    {
        // In a fiber it waits for s_goOn. Outside, it lets the fibers run.
        public void Dispose()
        {
            if (s_fiberCloses) while (!s_goOn) Fiber.Yield();
            else
            {
                s_goOn = true;
                Task.Run(s_yields).Wait();
            }
        }
    }

    static string OpenSlow()
    {
        s_open = s_provider.CreateScope();
        s_open.ServiceProvider.GetRequiredService<SlowToClose>();
        return s_open.ServiceProvider.GetRequiredService<RoundText>().Text;
    }

    static readonly Action s_failMeanwhile = static () =>
    {
        string text = OpenSlow();
        Fiber.Spawn(0, s_dispose);
        Task.Run(s_yields).Wait();
        throw new InvalidOperationException(text);
    };

    static readonly Action s_openThenFail = static () =>
    {
        string text = OpenSlow();
        while (!s_goOn) Fiber.Yield();
        throw new InvalidOperationException(text);
    };

    static void Suspended(Arena arena, int round, bool fiberCloses)
    {
        s_round = round;
        s_goOn = s_closed = false;
        s_fiberCloses = fiberCloses;
        Arena.ObjectScope objects;
        unsafe { objects = arena.OpenObjectScope(); } // SAFETY: nothing inside is kept
        using (objects)
        {
            if (fiberCloses)
            {
                Exception error = Catch.Run(s_failMeanwhile);
                s_goOn = true;
                Fiber.Run();
                CheckText(error);
            }
            else
            {
                Fiber.Spawn(0, s_catches);
                Task.Run(s_yields).Wait();
                s_open.Dispose();
                s_closed = true;
                Fiber.Run();
            }
        }
    }

    // An exception's data in the request's arena, however deep it is.
    sealed class Node { public Node Next; public List<string> Texts; }
    sealed class NodeException(Node node) : Exception("deep") { public Node Node => node; }

    static readonly Action s_deep = static () =>
    {
        using var scope = s_provider.CreateScope();
        var node = new Node { Texts = new() { scope.ServiceProvider.GetRequiredService<RoundText>().Text } };
        for (int i = 0; i < 6; i++) node = new Node { Next = node };
        throw new NodeException(node);
    };

    static void Deep(Arena arena, int round)
    {
        s_round = round;
        Arena.ObjectScope objects;
        unsafe { objects = arena.OpenObjectScope(); } // SAFETY: nothing inside is kept
        using (objects)
        {
            var node = ((NodeException)Catch.Run(s_deep)).Node;
            while (node.Next != null) node = node.Next;
            CheckText(new Exception(node.Texts[0]));
        }
    }

    static readonly Func<int> s_outlivesValue = static () => { s_outlives(); return 0; };
    static readonly Action s_lazyOutlives = static () => s_sum += new Lazy<int>(s_outlivesValue).Value;

    static ServiceScope HandOut()
    {
        Arena.ObjectScope objects;
        unsafe { objects = s_hands.OpenObjectScope(); } // SAFETY: the DI scope has memory of its own
        using (objects) return s_provider.CreateScope();
    }

    sealed class RoundText { public string Text { get; } = "text " + (s_round & 1); }

    static void EachInArena(Arena arena, int count, Action round)
    {
        for (int i = 0; i < count; i++)
        {
            Arena.ObjectScope objects;
            unsafe { objects = arena.OpenObjectScope(); } // SAFETY: the workers are done before it closes
            using (objects) round();
        }
    }

    // A provider lives where it's built: here an object scope takes it all.
    static void Rebuild()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IClock, FixedClock>();
        services.AddScoped<IDb, Db>();
        services.AddTransient<Audit>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        if (scope.ServiceProvider.GetRequiredService<Audit>().Rows != 40) Environment.FailFast("wrong rows");
    }

    static async Task<int> Handle(bool fail)
    {
        using var scope = s_provider.CreateScope();
        var orders = scope.ServiceProvider.GetRequiredService<Orders>();
        await Task.Yield();
        if (fail) throw new InvalidOperationException("total " + orders.Total);
        return orders.Total;
    }

    static readonly CatchAction<int> s_async = static (ref int _) =>
    {
        var good = Handle(false);
        var bad = Handle(true);
        if (good.GetAwaiter().GetResult() != 89) Environment.FailFast("wrong total");
        bad.GetAwaiter().GetResult();
    };

    // One scope used from every thread at once.
    // Rounds that start threads count each thread's part as one.
    static bool Threaded(string kind, int rounds, Arena arena)
    {
        if (kind == "shared") EachInArena(arena, rounds / 80, ShareOne);
        else if (kind == "race") EachInArena(arena, rounds / 8, Race);
        else if (kind == "home") EachInArena(arena, rounds / 8, Home);
        else if (kind == "writer") Writer(arena, rounds);
        else return false;
        return true;
    }

    // On its own: a closure is made where its block starts, and in
    // EachInArena that would be before the object scope opens.
    static void ShareOne()
    {
        using var scope = s_provider.CreateScope();
        var services = scope.ServiceProvider;
        Parallel.For(0, 8, _ =>
        {
            for (int i = 0; i < 10; i++)
                if (services.GetRequiredService<Audit>().Rows != 40 || services.GetRequiredService<Orders>().Total != 89)
                    Environment.FailFast("a scope's memory was mixed up");
        });
    }

    // In the scope's memory, and long: copying it takes a while.
    sealed class LongText { public readonly string Text = new string('x', 20000); }
    sealed class Latest { public object Value; public string Text; public int Turn; }
    sealed class Reports(Latest latest, string message) : Exception(message) { public Latest Latest => latest; }

    // An exception that leaves a scope points at an object on the heap, which
    // another thread keeps writing to: none of its writes may be undone.
    static void Writer(Arena arena, int rounds)
    {
        var latest = new Latest();
        int stop = 0, lost = 0, turns = 0;
        var writer = Task.RunOnThread(() =>
        {
            object[] values = [new(), new()];
            for (int i = 0; System.Threading.Volatile.Read(ref stop) == 0; i ^= 1)
            {
                // The field has the scope's text, which is about to be
                // replaced with a copy: this one comes at any moment then.
                if (System.Threading.Volatile.Read(ref latest.Turn) == 1)
                {
                    for (int k = ++turns * 37 % 20000; k > 0; k--) System.Threading.Volatile.Read(ref stop);
                    System.Threading.Volatile.Write(ref latest.Text, "the writer's");
                    System.Threading.Volatile.Write(ref latest.Turn, 2);
                }
                System.Threading.Volatile.Write(ref latest.Value, values[i]);
                for (int k = 0; k < 20; k++)
                    if (!ReferenceEquals(System.Threading.Volatile.Read(ref latest.Value), values[i])) lost++;
            }
        });
        // Made here: the compiler keeps a lambda's delegate for the next round.
        Action report = () =>
        {
            using var scope = s_provider.CreateScope();
            string total = "total " + scope.ServiceProvider.GetRequiredService<Orders>().Total;
            System.Threading.Volatile.Write(ref latest.Text, scope.ServiceProvider.GetRequiredService<LongText>().Text);
            System.Threading.Volatile.Write(ref latest.Turn, 1);
            throw new Reports(latest, total);
        };
        for (int i = 0; i < rounds; i++)
        {
            Arena.ObjectScope objects;
            unsafe { objects = arena.OpenObjectScope(); } // SAFETY: nothing of a round is kept
            using (objects)
            {
                var error = Catch.Run(report);
                if (error?.Message != "total 89") Environment.FailFast("wrong error");
                while (System.Threading.Volatile.Read(ref latest.Turn) != 2) { }
                if (latest.Text != "the writer's") Environment.FailFast("another thread's text was replaced");
            }
        }
        System.Threading.Volatile.Write(ref stop, 1);
        writer.Wait();
        if (lost != 0) Environment.FailFast("another thread's writes were undone: " + lost);
    }

    static void Rounds(string kind, int rounds, Arena arena)
    {
        for (int i = 0; i < rounds; i++)
        {
            if (kind == "plain") Serve();
            else if (kind == "keptlambda")
            {
                using var scope = s_provider.CreateScope();
                int now = scope.ServiceProvider.GetRequiredService<Asks>().Now;
                if (scope.ServiceProvider.GetRequiredService<Doubles>().Of(i) + now != i * 2 + 7)
                    Environment.FailFast("a kept lambda answered something else");
            }
            else if (kind == "throws") Guarded(arena, s_throwing, "total 89");
            else if (kind == "constructor") Guarded(arena, s_failing, "no luck with 40");
            else if (kind == "dispose") Guarded(arena, s_badClose, "can't close with 40");
            else if (kind == "missing") Guarded(arena, s_missing, "Unable to resolve service for type 'INowhere' while attempting to activate 'NeedsMissing'.");
            else if (kind == "ambiguous") Guarded(arena, s_ambiguous, "Unable to activate type 'TwoWays'.");
            else if (kind == "captive") Guarded(arena, s_captive, "Cannot consume scoped service 'IDb' from singleton 'Captive'.");
            else if (kind == "cycle") Guarded(arena, s_cycle, "A circular dependency was detected for the service of type 'Chicken'.");
            else if (kind == "file") Guarded(arena, s_file, "after the page");
            else if (kind == "filefails") Guarded(arena, s_fileFails, "no luck with a page");
            else if (kind == "handed") Guarded(arena, s_handedOver, "while it closes");
            else if (kind == "lazy") Guarded(arena, s_lazy, "no luck with 40");
            else if (kind == "rebuild")
            {
                Arena.ObjectScope objects;
                unsafe { objects = arena.OpenObjectScope(); } // SAFETY: nothing of a round is kept
                using (objects) Rebuild();
            }
            else if (kind == "outlives") Outlives(arena, i, s_outlives);
            else if (kind == "deep") Deep(arena, i);
            else if (kind == "fibercloses") Suspended(arena, i, fiberCloses: true);
            else if (kind == "fibercatches") Suspended(arena, i, fiberCloses: false);
            else if (kind == "lazyoutlives") Outlives(arena, i, s_lazyOutlives);
            else if (kind == "async") Guarded(arena, s_async, "total 89");
            else if (kind == "nested")
            {
                using var outer = s_provider.CreateScope();
                var factory = outer.ServiceProvider.GetRequiredService<IServiceScopeFactory>();
                using var inner = factory.CreateScope();
                s_sum += inner.ServiceProvider.GetRequiredService<Orders>().Total
                    - outer.ServiceProvider.GetRequiredService<Orders>().Total;
            }
        }
    }

    static int Main(string[] args)
    {
        string kind = args[0];
        int rounds = int.Parse(args[1]);
        var services = new ServiceCollection();
        services.AddSingleton<IClock, FixedClock>();
        services.AddScoped<IDb, Db>();
        services.AddTransient<Audit>();
        services.AddScoped<Orders>();
        services.AddScoped<LongText>();
        services.AddScoped<Doubles>();
        services.AddScoped<Asks>(_ => new Asks(() => 7));
        services.AddScoped<Fails>();
        services.AddScoped<BadClose>();
        services.AddScoped<NeedsMissing>();
        services.AddScoped<Chicken>();
        services.AddScoped<Egg>();
        services.AddScoped<Page>();
        services.AddScoped<SlowClose>();
        services.AddScoped<PageFails>();
        services.AddScoped<RoundText>();
        services.AddScoped<TwoWays>();
        services.AddScoped<SlowToClose>();
        services.AddSingleton<Captive>();
        s_provider = services.BuildServiceProvider();
        s_strict = services.BuildServiceProvider(validateScopes: true);
        var arena = Arena.Create();

        if (kind == "threads")
            Parallel.For(0, 8, _ => { for (int i = 0; i < 500; i++) Serve(); });
        else if (kind == "fibers") Fibers(200);
        else if (!Threaded(kind, 800, arena)) Rounds(kind, 500, arena);
        long before = GC.GetTotalAllocatedBytes();
        long start = Clock.Monotonic;
        if (kind == "threads")
            Parallel.For(0, 8, _ => { for (int i = 0; i < rounds / 8; i++) Serve(); });
        else if (kind == "fibers") Fibers(rounds);
        else if (!Threaded(kind, rounds, arena)) Rounds(kind, rounds, arena);
        long elapsed = Clock.Monotonic - start;
        long grown = GC.GetTotalAllocatedBytes() - before;
        s_provider.Dispose();
        Console.WriteLine(kind + ": " + rounds + " rounds, heap grew " + grown + " bytes, "
            + Db.s_open + " left open, " + elapsed / rounds + " ns each");
        // Each new worker thread sets up storage, which is counted, and frees
        // it when it ends: there the test looks at the process's peak memory.
        return Db.s_open == 0 && (grown == 0 || kind is "threads" or "shared" or "race" or "home" or "writer") ? 0 : 1;
    }

    // Eight scopes open at once on one thread, each waiting in between.
    static void Fibers(int rounds)
    {
        for (int f = 0; f < 8; f++)
            Fiber.Spawn(rounds / 8, static each =>
            {
                for (int i = 0; i < each; i++)
                {
                    using var scope = s_provider.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<IDb>();
                    Fiber.Yield();
                    var orders = scope.ServiceProvider.GetRequiredService<Orders>();
                    Fiber.Yield();
                    if (orders.Total != 89 || db.Rows != 40) Environment.FailFast("scopes mixed up");
                }
            });
        Fiber.Run();
    }
}
