// Example: Parallel.For (lib/Threads.cs), loops whose iterations run on all
// processors. Exit code = number of failed checks.
// Build: ./build.sh Threads
//
// Where there are no threads (WebAssembly, DOS) the same loops run on one
// thread and give the same answers, which is what the checks look at.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ThreadsSample;

// docs:thread-static
// Each thread has its own copy of a [ThreadStatic] field, starting at the
// default value.
public static class PerThread
{
    [ThreadStatic] public static int Index;
    [ThreadStatic] public static string? Name;
}
// docs:end

public static class Configured
{
    [ThreadStatic] public static int Value;
    public static int ConstructorRuns;

    static Configured() => ConstructorRuns++;
}

public sealed class Clobbered
{
    public int Count;
}

// docs:lock
// A plain counter and an array filled in turn, shared by every thread of
// a Parallel.For: `lock` lets one thread at a time in.
public sealed class Shared
{
    public readonly object Gate = new();
    public readonly Lock Gate2 = new();
    public int Count;
    public int[] Items = new int[2000];
    public int Added;
}
// docs:end

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    // Only the main thread allocates here. Leave the scope before creating
    // each Parallel.For delegate, which the compiler caches in a static.
    static Arena s_data;
    static T TestData<T>(Func<T> create)
    {
        // SAFETY: all workers join before Main destroys the shared data.
        unsafe
        {
            using var objects = s_data.AllocateObjectsHere();
            return create();
        }
    }

    sealed class Reads
    {
        public string? Long, Short; // two variables' values, read before
        public string? LongName, ShortName;
        public int Rounds, Wrong;
    }

    // Threads reading two variables over and over must each get the value
    // they asked for. (Windows' getenv once kept the value in one buffer for
    // every thread: a value of one could be read with another's in it.)
    // Where there are no threads it's one thread taking turns.
    static bool NoTornValues()
    {
        var reads = TestData(static () =>
        {
            var reads = new Reads
            {
                LongName = "PATH",
                ShortName = OperatingSystem.IsWindows() ? "SystemRoot" : "HOME",
                Rounds = Parallel.ProcessorCount > 1 ? 3000 : 20,
            };
            reads.Long = Environment.GetEnvironmentVariable(reads.LongName);
            reads.Short = Environment.GetEnvironmentVariable(reads.ShortName);
            return reads;
        });
        Parallel.For(0, 8, reads, static (r, part) =>
        {
            string? name = part % 2 == 0 ? r.LongName : r.ShortName;
            string? expected = part % 2 == 0 ? r.Long : r.Short;
            // The values go into an arena, emptied after each read.
            Arena arena = Arena.Create(4096);
            Arena.ObjectScope objects;
            // SAFETY: no value read outlives the round it was read in.
            unsafe { objects = arena.AllocateObjectsHere(); }
            using (objects)
            {
                Arena.Mark mark = arena.Save();
                for (int i = 0; i < r.Rounds; i++)
                {
                    if (Environment.GetEnvironmentVariable(name!) != expected)
                        Interlocked.Increment(ref r.Wrong);
                    unsafe { arena.Restore(mark); } // SAFETY: see above.
                }
            }
            unsafe { arena.Destroy(); } // SAFETY: see above.
        });
        if (reads.Wrong != 0)
            Console.WriteLine($"  {reads.Wrong} of {8 * reads.Rounds} reads gave another value");
        return reads.Wrong == 0;
    }

    class Many<T> { }

    // Several threads ask at once for the Type of a type nobody asked for yet.
    static bool OneType<T>()
    {
        var found = new Type[4];
        var tasks = new Task[found.Length];
        int ready = 0;
        for (int i = 0; i < found.Length; i++)
        {
            int n = i;
            tasks[n] = Task.RunOnThread(() =>
            {
                var many = new Many<T>();
                Interlocked.Increment(ref ready);
                // Not for ever: without threads, the others come later.
                for (int spins = 0; spins < 100_000 && Volatile.Read(ref ready) < found.Length; spins++) { }
                found[n] = many.GetType();
            });
        }
        foreach (Task task in tasks) task.Wait();
        foreach (Type type in found)
            if (!ReferenceEquals(type, found[0]) || type == typeof(T)) return false;
        return true;
    }

    sealed class Slots
    {
        public Arena Memory;
        public readonly Whole?[] Items = new Whole?[Parallel.ProcessorCount > 1 ? 20000 : 20];
        public int Wrong;
    }

    sealed class Whole(int number)
    {
        readonly int _a = number, _b = number, _c = number, _d = number, _e = number, _f = number;
        public bool Is(int n) => _a == n && _b == n && _c == n && _d == n && _e == n && _f == n;
    }

    // One thread makes objects, another reads each as soon as it is there: it
    // must find it whole. (On arm64 a store can overtake those before it.)
    // One processor takes turns, perhaps with little memory: once is enough.
    static bool ObjectsAreWhole()
    {
        var slots = TestData(static () => new Slots());
        for (int round = 0; round < (Parallel.ProcessorCount > 1 ? 100 : 1); round++)
        {
            slots.Memory = Arena.Create(Parallel.ProcessorCount > 1 ? 1u << 20 : 4096u);
            Array.Clear(slots.Items);
            Parallel.For(0, 2, slots, static (s, part) =>
            {
                if (part == 0)
                {
                    // SAFETY: the arena goes after both parts have ended.
                    Arena.ObjectScope objects;
                    unsafe { objects = s.Memory.AllocateObjectsHere(); }
                    using (objects)
                        for (int i = 0; i < s.Items.Length; i++)
                            s.Items[i] = new Whole(i + 1);
                    return;
                }
                for (int i = 0; i < s.Items.Length; i++)
                {
                    Whole? seen;
                    while ((seen = Volatile.Read(ref s.Items[i])) == null) { }
                    if (!seen.Is(i + 1))
                        s.Wrong++;
                }
            });
            Array.Clear(slots.Items);
            unsafe { slots.Memory.Destroy(); } // SAFETY: see above.
        }
        if (slots.Wrong != 0)
            Console.WriteLine($"  {slots.Wrong} objects weren't whole");
        return slots.Wrong == 0;
    }

    static void Section(string section)
    {
        Console.WriteLine($"{(s_sectionFailures == 0 ? "PASS" : "FAIL")} {section} ({s_sectionChecks} checks)");
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_failures++;
            s_sectionFailures++;
            Console.WriteLine($"  failed: {name}");
        }
    }

    // What the iterations share. Each writes only its own element.
    struct Squares
    {
        public long[] Results;
    }

    struct Counter
    {
        public int[] Hits; // one int, counted with Interlocked
    }

    sealed class KeyUse
    {
        public int Set; // workers that set the key, counted with Interlocked
    }

#if !ZERO_DOTNET
    // C's thread keys, where zerocore keeps a thread's [ThreadStatic] fields
    // and lib/ its scratch arena: a key's destructor frees them when the
    // thread ends. (Windows' runtime once dropped the destructors, and each
    // ended thread leaked its memory.)
    [DllImport("libc")]
    static unsafe extern int pthread_key_create(nuint* key, delegate* unmanaged<void*, void> destructor);

    [DllImport("libc")]
    static unsafe extern int pthread_setspecific(nuint key, void* value);

    [DllImport("libc")]
    static unsafe extern void* pthread_getspecific(nuint key);

    static nuint s_key;
    static int s_keyDestroyed;

    [UnmanagedCallersOnly]
    static void KeyDestroyed(void* value) => Interlocked.Increment(ref s_keyDestroyed);

    // Each worker that runs an iteration sets the key once; the destructor
    // must have run for each by the time Parallel.For has joined them. (No
    // workers where there are no threads: then neither count moves.)
    static bool KeyDestructorsRun()
    {
        nuint key = 0;
        unsafe
        {
            // SAFETY: key is a local; KeyDestroyed has a destructor's signature.
            if (pthread_key_create(&key, &KeyDestroyed) != 0)
                return false;
            // This thread has it set already: only the workers count.
            pthread_setspecific(key, (void*)1);
        }
        s_key = key;
        var use = TestData(static () => new KeyUse());
        Action<KeyUse, int> run = static (u, i) =>
        {
            SlowSquare(i);
            unsafe
            {
                // SAFETY: a key from pthread_key_create; the value is a marker, never followed.
                if (pthread_getspecific(s_key) == null)
                {
                    pthread_setspecific(s_key, (void*)1);
                    // First access allocates this worker's thread-static
                    // storage. The main thread's guard must let it through.
                    PerThread.Index = i;
                    // Each short-lived worker also acquires the allocator
                    // record and printf buffer, both released at thread exit.
                    using var format = Arena.OpenFormatScope();
                    Interlocked.Increment(ref u.Set);
                }
            }
        };
        using (Arena.GuardHeapAllocations())
            Parallel.For(0, 2000, use, run);
        return Volatile.Read(ref s_keyDestroyed) == use.Set;
    }
#else
    // The keys lib/ uses on .NET (dotnet/ZeroCompat/Shims.cs) are an object of
    // each thread's, whose finalizer calls the destructors once the thread
    // has ended. (The system's own keys would call them on a thread .NET is
    // done with, and .NET stops the program for that on Linux.)
    const int KeyThreads = 50;

#if !ZERO_DOTNET_BCL // there the keys are inside ZeroCompat.dll
    static nuint s_key;
    static readonly int[] s_keyDestroyed = new int[KeyThreads + 3]; // by the key's value

    [UnmanagedCallersOnly]
    static void KeyDestroyed(void* value) => Interlocked.Increment(ref s_keyDestroyed[(int)value]);

    static void SetKey(int value)
    {
        // SAFETY: s_key is made; the value is a number, never followed.
        unsafe { System.Runtime.Platform.pthread_setspecific(s_key, (void*)value); }
    }

    static int GetKey()
    {
        // SAFETY: as SetKey
        unsafe { return (int)System.Runtime.Platform.pthread_getspecific(s_key); }
    }

    static bool s_fiberKept;
#endif

    // Not inlined: no reference to the threads may be left on this stack.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void RunThreads(int count, Action<int> body)
    {
        for (int i = 1; i <= count; i++)
        {
            int value = i;
            var thread = new System.Threading.Thread(() => body(value));
            thread.Start();
            thread.Join();
        }
    }

    static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    static void UseScratch(int value)
        => Arena.Scratch(value, static (scratch, v) => scratch.AllocSpan<int>(256).Fill(v));

    // lib/'s own use of a key: each thread gets a scratch arena, which goes
    // with it. Making one isn't a heap allocation of the program's.
    static void UseScratchOnThreads()
    {
        UseScratch(0); // warmed up
        using (Arena.GuardHeapAllocations()) { }
        RunThreads(KeyThreads, static value =>
        {
            using (Arena.GuardHeapAllocations())
                UseScratch(value);
        });
        for (int round = 0; round < 5; round++)
            Collect();
    }

#if ZERO_DOTNET_BCL
    static bool KeyDestructorsRun()
    {
        UseScratchOnThreads();
        return true; // or it had crashed
    }
#else
    // Each ended thread's destructor runs once, and a collection leaves the
    // values of a running thread and of a waiting fiber alone.
    static bool KeyDestructorsRun()
    {
        UseScratchOnThreads();
        unsafe
        {
            // SAFETY: key is a local; KeyDestroyed has a destructor's signature.
            nuint key = 0;
            delegate* unmanaged<void*, void> destructor = &KeyDestroyed;
            if (System.Runtime.Platform.pthread_key_create(&key, (void*)destructor) != 0)
                return false;
            s_key = key;
        }
        const int Live = KeyThreads + 1;
        SetKey(Live);
        RunThreads(KeyThreads, static value => SetKey(value));
        Fiber.Spawn(0, static _ =>
        {
            Fiber.Yield();
            Collect();
            s_fiberKept = GetKey() == Live;
        });
        Fiber.Run();

        // The collector may need a few rounds to find every thread's object.
        for (int round = 0; round < 50 && Array.IndexOf(s_keyDestroyed, 0, 1, KeyThreads) >= 0; round++)
        {
            Collect();
            System.Threading.Thread.Sleep(10);
        }
        Collect();
        // Parallel.For's workers free theirs before it returns.
        var use = TestData(static () => new KeyUse());
        Parallel.For(0, 2000, use, static (u, i) =>
        {
            SlowSquare(i);
            if (GetKey() == 0)
            {
                SetKey(KeyThreads + 2);
                Interlocked.Increment(ref u.Set);
            }
        });
        bool once = s_keyDestroyed[KeyThreads + 2] == use.Set;
        for (int i = 1; i <= KeyThreads; i++)
            once &= s_keyDestroyed[i] == 1;
        bool kept = s_fiberKept && GetKey() == Live && s_keyDestroyed[Live] == 0;
        SetKey(0);
        return once && kept;
    }
#endif
#endif

    struct Parts
    {
        public int Count;
        public int PerPart;
        public long[] Sums;
    }

    // Some work worth spreading: the sum of i*i, computed the slow way.
    static long SlowSquare(int i)
    {
        long sum = 0;
        for (int k = 0; k < i; k++)
            sum += 2 * k + 1;
        return sum;
    }

    public static int Main()
    {
        Arena.LeakChecks = true;
        s_data = Arena.Create(4096, "thread test data", throwOnOutOfMemory: true);
        Check("at least one processor", Parallel.ProcessorCount >= 1);

        bool debug = Arena.DebugChecks;
        Arena.DebugChecks = true;
        var storage = Arena.Create(16384);
        var items = ArenaList<int>.Create(storage, 2000);
        for (int i = 0; i < 2000; i++) items.Add(0);
        Parallel.For(0, 2000, i => items.Set(i, i + 1));
        bool complete = true;
        for (int i = 0; i < 2000; i++) complete &= items.Get(i) == i + 1;
        Check("parallel stores to separate list items", complete);
        unsafe { storage.Destroy(); } // SAFETY: all setters have joined.
        Arena.DebugChecks = debug;

        // docs:parallel-for
        // Each iteration writes its own element, so no two threads touch the
        // same memory. The lambda is static: what it needs comes as state.
        var squares = new Squares { Results = TestData(static () => new long[2000]) };
        Parallel.For(0, 2000, squares,
            static (s, i) => s.Results[i] = SlowSquare(i));
        // docs:end
        bool allRight = true;
        for (int i = 0; i < 2000; i++)
            allRight &= squares.Results[i] == (long)i * i;
        Check("every iteration ran once, with its own index", allRight);

        // docs:interlocked
        // A total that every iteration adds to needs Interlocked.
        var counter = new Counter { Hits = TestData(static () => new int[1]) };
        Parallel.For(0, 100000, counter,
            static (c, i) => Interlocked.Increment(ref c.Hits[0]));
        // docs:end
        Check("Interlocked counts every iteration", counter.Hits[0] == 100000);

        Parallel.For(5, 5, counter, static (c, i) => c.Hits[0] = -1);
        Check("an empty range runs nothing", counter.Hits[0] == 100000);

        // A prime length leaves a partial chunk at the end on every processor count.
        var last = TestData(static () => new int[1031]);
        Parallel.For(int.MaxValue - last.Length, int.MaxValue, last, static (hits, i) =>
        {
            int index = i - (int.MaxValue - hits.Length);
            if ((uint)index >= (uint)hits.Length)
                Environment.FailFast("Parallel.For ran an index outside the requested range");
            Interlocked.Increment(ref hits[index]);
        });
        bool lastOnce = true;
        foreach (int hit in last)
            lastOnce &= hit == 1;
        Check("every index near int.MaxValue runs exactly once", lastOnce);
        // Let the workers race the first access to the shared generator.
        var generators = TestData(static () => new Random[2000]);
        Parallel.For(0, generators.Length, generators, static (results, i) =>
        {
            Random shared = Random.Shared;
            if (shared.Next(1, 7) is >= 1 and <= 6)
                results[i] = shared;
        });
        bool valid = true;
        foreach (Random generator in generators)
            valid &= ReferenceEquals(generator, Random.Shared);
        Check("Random.Shared across workers", valid);
        Section("Parallel.For");

        // docs:parallel
        int[] values = new int[100];
        ParallelLoopResult loop = Parallel.For(0, values.Length, i => values[i] = i);
        int total = 0;
        Parallel.ForEach(values, n => Interlocked.Add(ref total, n));
        var options = new ParallelOptions { MaxDegreeOfParallelism = 1 };
        Parallel.Invoke(options, () => total++, () => total += 2);
        // docs:end
        Check("For, ForEach and Invoke", loop.IsCompleted && loop.LowestBreakIteration == null && total == 4953);
        int count = 0;
        var queue = new System.Collections.Generic.Queue<int>();
        for (int i = 0; i < 513; i++)
            queue.Enqueue(i);
        var each = Parallel.ForEach(queue, options, n => count += n);
        Check("non-indexed sequence", each.IsCompleted && count == 512 * 513 / 2);
        int[] visits = new int[queue.Count];
        Parallel.ForEach(queue, n => Interlocked.Increment(ref visits[n]));
        bool once = true;
        foreach (int visit in visits)
            once &= visit == 1;
        Check("each stream element visited once", once);
        Check("empty range", Parallel.For(7, -2, options, i => count = 0).IsCompleted && count != 0);
        Section("Parallel overloads");

        // docs:arena-per-part
        // Arenas aren't thread-safe, so split the work into one part per
        // processor and give each part an arena of its own. Inside it,
        // AllocateObjectsHere sends that thread's ordinary allocations to the
        // part's arena too: the setting belongs to the thread that makes it.
        var sums = TestData(static () => new long[Parallel.ProcessorCount]);
        var parts = new Parts { Count = sums.Length, PerPart = 500, Sums = sums };
        Action<Parts, int> sumPart = static (p, part) =>
        {
            Arena arena = Arena.Create(4096);
            Arena.ObjectScope objects;
            // SAFETY: nothing allocated in the part outlives it.
            unsafe { objects = arena.AllocateObjectsHere(); }
            using (objects)
            {
                long sum = 0;
                for (int i = 0; i < p.PerPart; i++)
                {
                    int[] scratch = new int[8]; // goes into this part's arena
                    scratch[i % 8] = i;
                    sum += scratch[i % 8];
                }
                p.Sums[part] = sum;
            }
            unsafe { arena.Destroy(); } // SAFETY: see above.
        };
        long heapBefore = GC.GetTotalAllocatedBytes(); // after creating the lambda
        Parallel.For(0, parts.Count, parts, sumPart);
        long heapGrowth = GC.GetTotalAllocatedBytes() - heapBefore;
        // docs:end
        bool partsRight = true;
        for (int part = 0; part < parts.Count; part++)
            partsRight &= parts.Sums[part] == 499 * 500 / 2;
        Check("every part summed its own range", partsRight);
        Check("workers' allocations went to their arenas", heapGrowth == 0);
        Section("an arena per part");

        PerThread.Index = 5;
        PerThread.Name = "main";
        Check("a thread reads back its own values", PerThread.Index == 5 && PerThread.Name == "main");
        // docs:thread-static-loop
        // Each iteration stores its index, works, and finds it unchanged: no
        // other thread writes this thread's copy. A plain static would be
        // overwritten by the other threads now and then.
        var clobbered = TestData(static () => new Clobbered());
        Parallel.For(0, 2000, clobbered, static (c, i) =>
        {
            PerThread.Index = i;
            SlowSquare(i);
            if (PerThread.Index != i)
                Interlocked.Increment(ref c.Count);
        });
        // docs:end
        Check("no thread sees another's copy", clobbered.Count == 0);
        Check("a field the loop didn't touch keeps this thread's value", PerThread.Name == "main");
        Check("a type with a static constructor",
            Configured.Value == 0 && Configured.ConstructorRuns == 1);
        Configured.Value = 3;
        Check("then its own copy", Configured.Value == 3 && Configured.ConstructorRuns == 1);
        Check("a thread's key destructors run when it ends", KeyDestructorsRun());
        Check("threads reading variables at once each get their own", NoTornValues());
        Section("[ThreadStatic]");

        Check("another thread finds a new object whole", ObjectsAreWhole());
        Section("objects from another thread");

        var shared = TestData(static () => new Shared());
        // docs:lock-loop
        Parallel.For(0, 20000, shared, static (s, i) =>
        {
            lock (s.Gate)
            {
                s.Count++;
                if (i % 10 == 0)
                    s.Items[s.Added++] = i;
            }
        });
        // docs:end
        Check("lock: every increment counted", shared.Count == 20000);
        long itemSum = 0;
        foreach (int item in shared.Items)
            itemSum += item;
        Check("lock: every item added once", shared.Added == 2000 && itemSum == 10L * 1999 * 2000 / 2);
        shared.Count = 0;
        Parallel.For(0, 20000, shared, static (s, i) =>
        {
            lock (s.Gate2)
                s.Count++;
        });
        Check("Lock: every increment counted", shared.Count == 20000);
        bool nested;
        lock (shared.Gate)
        {
            lock (shared.Gate)
                nested = Monitor.IsEntered(shared.Gate);
            nested &= Monitor.IsEntered(shared.Gate);
        }
        Check("taken twice, left twice", nested && !Monitor.IsEntered(shared.Gate));
        Check("TryEnter when free", Monitor.TryEnter(shared.Gate, 0) && shared.Gate2.TryEnter());
        Monitor.Exit(shared.Gate);
        shared.Gate2.Exit();
        Check("left", !Monitor.IsEntered(shared.Gate) && !shared.Gate2.IsHeldByCurrentThread);
        // Another thread can't take what this one holds; this one can take
        // it again (Parallel.For's calling thread runs iterations too).
        var held = TestData(static () => new Shared());
        Monitor.Enter(held.Gate);
        held.Gate2.Enter();
        Parallel.For(0, 64, held, static (h, i) =>
        {
            bool mine = PerThread.Name == "main";
            bool took = Monitor.TryEnter(h.Gate, 1);
            if (took)
                Monitor.Exit(h.Gate);
            bool took2 = h.Gate2.TryEnter(1);
            if (took2)
                h.Gate2.Exit();
            if (took != mine || took2 != mine)
                Interlocked.Increment(ref h.Count);
        });
        Monitor.Exit(held.Gate);
        held.Gate2.Exit();
        Check("only the holding thread takes it", held.Count == 0);
        Check("left again", !Monitor.IsEntered(held.Gate) && !held.Gate2.IsHeldByCurrentThread);
        Section("lock");
        Check("one Type per type", OneType<int>() && OneType<long>() && OneType<string>() && OneType<Many<int>>() &&
            OneType<Many<string>>() && OneType<byte>() && OneType<double>() && OneType<char>());
        Section("types");

        // SAFETY: every Parallel.For has returned and no test data is used again.
        unsafe { s_data.Destroy(); }
        Arena.AssertNoLeaks();

        Console.WriteLine();
        if (s_failures == 0)
            Console.WriteLine("All checks passed.");
        else
            Console.WriteLine($"{s_failures} checks FAILED.");
        return s_failures;
    }
}
