// Example: Growable arena allocator (lib/Arena.cs) in zero mode.
// Build: ./build.sh Arena

using System;

namespace ArenaSample;

public struct Point
{
    public int X;
    public int Y;
    public Point* Next;
}

public struct Entity
{
    public int Id;
    public Point Position;
    public Point Velocity;
}

public static class Program
{
    public static int Main()
    {
        // Guard pages, on in the SDK's Debug builds, change the numbers
        // Dump() prints, and the DebugChecks section at the end reads freed
        // memory on purpose: off, before the first arena. WithGuardPages
        // turns them on for its own part.
        Arena.PageProtection = PageProtection.None;
        Console.WriteLine("=== Growable Arena Demo ===");

        // The name is optional: Dump() and failure messages show it.
        Arena arena = Arena.Create(128, "demo");
        if (!arena.IsCreated)
        {
            Console.WriteLine("Arena.Create failed");
            return 1;
        }
        Console.WriteLine($"Initial block size: {(long)arena.CurrentBlockSize}");

        // Allocation is safe; reading and writing through the pointers needs unsafe.
        Point* p1 = arena.Alloc<Point>();
        Point* p2 = arena.Alloc<Point>();
        Point* p3 = arena.Alloc<Point>();

        unsafe
        {
            p1->X = 10; p1->Y = 20; p1->Next = p2;
            p2->X = 30; p2->Y = 40; p2->Next = p3;
            p3->X = 50; p3->Y = 60; p3->Next = null;

            Console.WriteLine();
            Console.WriteLine("Walking linked points p1 -> p2 -> p3:");
            int index = 1;
            for (Point* current = p1; current != null; current = current->Next)
            {
                Console.Write("  Point ");
                Console.Write(index++);
                Console.Write(": (");
                Console.Write(current->X);
                Console.Write(", ");
                Console.Write(current->Y);
                Console.WriteLine(")");
            }
        }

        // docs:alloc-and-use
        Entity* e = arena.Alloc<Entity>();
        int* squares = arena.AllocArray<int>(10);
        unsafe
        {
            e->Id = 1;
            e->Position.X = 100;
            for (int i = 0; i < 10; i++)
                squares[i] = i * i;
            Console.WriteLine($"squares[5] = {squares[5]}");
        }
        // docs:end
        Console.WriteLine($"Used: {(long)arena.Used} bytes | Blocks: {arena.BlockCount}");

        // Start over with a single 128-byte block to show the growth sequence.
        unsafe { arena.Reset(keepCapacity: false); } // SAFETY: p1..p3, e and squares are not used below.

        Console.WriteLine();
        Console.WriteLine("Normal blocks grow like Fibonacci: 128, 128, 256, 384, 640, 1024");
        Console.WriteLine($"  Block 1: {(long)arena.CurrentBlockSize}");
        while (arena.BlockCount < 6)
        {
            int before = arena.BlockCount;
            if (arena.AllocArray<byte>(100) == null)
                return 1;
            if (arena.BlockCount != before)
                Console.WriteLine($"  Block {arena.BlockCount}: {(long)arena.CurrentBlockSize}");
        }

        // A large allocation gets its own block and doesn't disturb the sequence.
        nuint nextBefore = arena.NextBlockSize;
        byte* big = arena.AllocArray<byte>(4096);
        Console.WriteLine();
        Console.WriteLine($"4096-byte allocation -> dedicated block of {(long)arena.CurrentBlockSize}");
        Console.WriteLine($"Next normal block: before {(long)nextBefore}, after {(long)arena.NextBlockSize}");

        // Alignment is per allocation, e.g. 64 bytes for SIMD-friendly buffers.
        float* weights = arena.AllocArray<float>(16, align: 64);
        Console.WriteLine($"64-byte aligned buffer, address % 64 = {(long)((nuint)weights % 64)}");

        // Bad requests return null instead of corrupting memory. (So does malloc
        // failure; that path is easiest to see with `ulimit -v`, not in a demo.)
        Console.Write("Bad alignment (3) returns null: ");
        Console.Write(arena.Alloc(16, align: 3) == null);
        Console.WriteLine();
        Console.Write("Negative count returns null: ");
        Console.Write(arena.AllocArray<int>(-1) == null);
        Console.WriteLine();

        // Reset keeps the capacity: all blocks merge into one, so the next round won't malloc.
        nuint capacity = arena.Capacity;
        unsafe { arena.Reset(); } // SAFETY: big and weights are not used below.
        Console.WriteLine();
        Console.Write("After Reset: blocks ");
        Console.Write(arena.BlockCount);
        Console.Write(", capacity kept: ");
        Console.Write(arena.Capacity == capacity);
        Console.WriteLine();
        Console.WriteLine($"Capacity: {(long)arena.Capacity} bytes, used: {(long)arena.Used}");

        Point* p4 = arena.Alloc<Point>();
        unsafe
        {
            p4->X = 999;
            Console.WriteLine($"New point X: {p4->X}");
        }

        // Save/Restore frees only what came after the mark: temporary work in
        // an arena that also holds data to keep.
        nuint usedBefore = arena.Used;
        Arena.Mark mark = arena.Save();
        int* scratch = arena.AllocArray<int>(4000);
        unsafe { scratch[3999] = 7; }
        Console.WriteLine();
        Console.WriteLine($"Scratch work: used {(long)arena.Used} bytes in {arena.BlockCount} blocks");
        unsafe { arena.Restore(mark); } // SAFETY: scratch is not used below.
        Console.Write("After Restore: used as before: ");
        Console.Write(arena.Used == usedBefore);
        Console.Write(", blocks ");
        Console.Write(arena.BlockCount);
        unsafe
        {
            Console.Write(", p4 intact: ");
            Console.Write(p4->X == 999);
        }
        Console.WriteLine();

        // OpenScope is Save and Restore as a using block: leaving the block, by
        // any path, frees what was allocated inside it.
        Arena.Scope temp;
        unsafe { temp = arena.OpenScope(); } // SAFETY: nothing from inside the block is used after it.
        using (temp)
        {
            arena.AllocArray<int>(100);
            Console.WriteLine($"Inside the scope: used {(long)arena.Used} bytes");
        }
        Console.Write("After the scope: used as before: ");
        Console.Write(arena.Used == usedBefore);
        Console.WriteLine();

        // Dump shows where the memory is. The peak is the most the arena ever
        // held at once: a first block of that size would have been enough.
        arena.Dump();

        // The newest allocation can grow in place, so a buffer built up step by
        // step doesn't leave its smaller copies behind.
        int* growing = arena.AllocArray<int>(4);
        nuint usedSmall = arena.Used;
        bool extended = arena.TryExtend(growing, 4 * sizeof(int), 8 * sizeof(int));
        Console.Write("Extend newest allocation in place: ");
        Console.Write(extended && arena.Used == usedSmall + 4 * sizeof(int));
        Console.WriteLine();
        arena.Alloc<Point>();
        Console.Write("Extend after another allocation: ");
        Console.Write(arena.TryExtend(growing, 8 * sizeof(int), 16 * sizeof(int)));
        Console.WriteLine();

        // docs:second-arena
        // Arenas are independent: one per lifetime. Here a second arena holds a
        // list for a while and is dropped without touching the first.
        Arena frame = Arena.Create(256);
        ArenaList<int> numbers = ArenaList<int>.Create(frame);
        for (int i = 0; i < 100; i++)
            numbers.Add(i);
        // docs:end
        Console.WriteLine();
        Console.WriteLine($"Second arena: list of {numbers.Count} ints, {(long)frame.Used} bytes used");
        usedBefore = arena.Used;
        unsafe { frame.Destroy(); } // SAFETY: numbers is not used below.
        Console.Write("First arena untouched: ");
        Console.Write(arena.Used == usedBefore);
        Console.WriteLine();

        unsafe { arena.Destroy(); } // SAFETY: nothing points into the arena after this.
        Console.WriteLine("Arena destroyed.");

        // docs:object-scope
        // Ordinary C# allocates with calloc and never frees. Inside
        // AllocateObjectsHere the same code allocates in the arena, so
        // resetting it frees everything the round created.
        Arena rounds = Arena.Create(4096);
        long heapBefore = System.GC.GetTotalAllocatedBytes();
        int total = 0;
        for (int round = 0; round < 1000; round++)
        {
            Arena.ObjectScope objects;
            // SAFETY: nothing created in the round is kept past the Reset.
            unsafe { objects = rounds.AllocateObjectsHere(); }
            using (objects)
            {
                int[] cells = new int[16];            // an array
                int offset = round;
                System.Func<int, int> shift = x => x + offset; // closure, delegate
                string text = Echo("ab") + Echo("cd"); // a new string
                total += shift(cells.Length) + text.Length;
            }
            unsafe { rounds.Reset(); } // SAFETY: see above.
        }
        long heapGrowth = System.GC.GetTotalAllocatedBytes() - heapBefore;
        // docs:end
        Console.WriteLine();
        Console.WriteLine($"Objects in an arena, 1000 rounds: heap growth {heapGrowth} bytes, arena blocks {rounds.BlockCount}");
        Console.Write("Every round ran: ");
        Console.Write(total == 1000 * (16 + 4) + 999 * 1000 / 2);
        Console.WriteLine();
        unsafe { rounds.Destroy(); } // SAFETY: nothing points into it.

        // docs:object-scope-free
        // OpenObjectScope also frees what the block created when it closes,
        // so objects live exactly as long as the using block. The arena can
        // hold longer-lived data too: only what came after the scope opened
        // is freed.
        Arena scoped = Arena.Create(4096);
        int* kept = scoped.Alloc<int>();       // lives past every scope
        unsafe { *kept = 42; } // SAFETY: kept points at an int in scoped.
        nuint usedOutside = scoped.Used;
        long heapBeforeFrames = System.GC.GetTotalAllocatedBytes();
        int frameTotal = 0;
        for (int round = 0; round < 1000; round++)
        {
            Arena.ObjectScope objects;
            // SAFETY: nothing created inside is used after the block.
            unsafe { objects = scoped.OpenObjectScope(); }
            using (objects)
            {
                int[] cells = new int[16];
                string text = Echo("ab") + Echo("cd");
                frameTotal += cells.Length + text.Length;
            }   // cells and text are freed here
        }
        long frameHeapGrowth = System.GC.GetTotalAllocatedBytes() - heapBeforeFrames;
        // docs:end
        Console.WriteLine($"Objects freed with their scope, 1000 rounds: heap growth {frameHeapGrowth} bytes, arena blocks {scoped.BlockCount}");
        Console.Write("Only the scopes' objects freed: ");
        bool keptIntact;
        unsafe { keptIntact = *kept == 42; } // SAFETY: kept is still allocated.
        Console.Write(frameTotal == 1000 * 20 && scoped.Used == usedOutside && keptIntact);
        Console.WriteLine();
        unsafe { scoped.Destroy(); } // SAFETY: nothing points into it.

        // The first use of Unit's cache comes from inside an object scope.
        // With DebugChecks on, Reset would stop the program if the cache
        // were in the arena: Lasting() put it outside.
        Arena.DebugChecks = true;
        Arena units = Arena.Create(4096, "units");
        Arena.DebugChecks = false;
        string firstUnit;
        Arena.ObjectScope unitScope;
        // SAFETY: only Unit's cache outlives the scope, and it's made with Lasting().
        unsafe { unitScope = units.AllocateObjectsHere(); }
        using (unitScope)
            firstUnit = Unit(1);
        unsafe { units.Reset(); } // SAFETY: see above.
        Console.Write("Cache made inside a scope outlives it: ");
        Console.Write(firstUnit == "KB" && Unit(2) == "MB");
        Console.WriteLine();
        unsafe { units.Destroy(); } // SAFETY: nothing points into it.

        // docs:max-capacity
        // A budget: past 64 KB of blocks, allocations fail as if memory had
        // run out, even on systems where malloc never says no.
        Arena request = Arena.Create(4096, "request", maxCapacity: 64 * 1024);
        int* small = request.AllocArray<int>(1000);      // fine
        int* huge = request.AllocArray<int>(100_000);    // null: over budget
        // docs:end
        Console.WriteLine();
        Console.WriteLine($"maxCapacity 65536: 4000 bytes {(small != null ? "allocated" : "refused")}, 400000 bytes {(huge != null ? "allocated" : "refused")}, capacity {request.Capacity}");
        unsafe { request.Destroy(); } // SAFETY: small isn't used after this.

        InBuffer();
        ObjectScopeEdges();
        bool lambdasKept = KeptLambdas();
        lambdasKept &= KeptOtherwise();
        WithGuardPages();
        CheckDiagnostics();
#if ZERO_DOTNET
        CheckHandles();
#endif

        // docs:debug-checks
        // Debugging aid: arenas created while DebugChecks is on fill freed memory
        // with 0xDD, so a stale pointer reads an obvious pattern instead of the
        // old value, and collections stop the program when used after a reset.
        Arena.DebugChecks = true;
        Arena debug = Arena.Create(256);
        int* stale = debug.AllocArray<int>(4);
        unsafe { stale[0] = 12345; }
        // docs:end
        Console.WriteLine();
        Console.Write("DebugChecks: pointer is live before Reset: ");
        Console.Write(debug.IsLive(stale));
        Console.WriteLine();
        // SAFETY: stale is read below on purpose. Its memory still belongs to the
        // arena's block, so the read is harmless; it shows what a bug would see.
        unsafe { debug.Reset(); }
        uint seen;
        unsafe { seen = (uint)stale[0]; }
        Console.WriteLine($"After Reset the stale pointer reads 0x{seen:X}, IsLive: {debug.IsLive(stale)}");
        unsafe { debug.Destroy(); } // SAFETY: stale is not used after this.
        Arena.DebugChecks = false;
        return lambdasKept ? 0 : 1; // where the output isn't compared, this is
    }

    static void CheckDiagnostics()
    {
        Arena.LeakChecks = true;
        Arena.Diagnostics = ArenaDiagnostics.Underruns;
        nuint alignment = Arena.PageProtection == PageProtection.Underruns ? 65536u : 16u;
        Arena frame = Arena.Create(256, "diagnostics");
        Arena other = Arena.Create(256, "second");
        Arena.Diagnostics = ArenaDiagnostics.Off;
        // Existing guarded arenas must still be able to obtain new pages.
        unsafe
        {
            byte* data = (byte*)frame.Alloc(17, align: alignment);
            if (data == null || ((nuint)data & (alignment - 1)) != 0)
                Environment.FailFast("guard page alignment");
            data[0] = data[16] = 1;
            frame.Reset(false);
            // docs:steady-loop
            using (frame.AssertNoGrowth())
            {
                using var temp = frame.OpenScope();
                frame.AllocArray<int>(8);
            }
            // docs:end
            using (frame.AssertNoGrowth())
            using (Arena.GuardHeapAllocations())
            using (Arena.GuardHeapAllocations())
            {
                using var temp = frame.OpenScope();
                frame.AllocArray<int>(8);
#if !ZERO_DOTNET
                using var objects = frame.OpenObjectScope();
                Opaque(new int[5]);
#endif
            }
            Arena.LeakChecks = false;
            frame.Destroy();
            other.Destroy();
        }
        Arena.AssertNoLeaks();
    }

#if ZERO_DOTNET
    static WeakReference? s_weak;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Hold(scoped ScratchScope scratch, bool fail)
    {
        var value = new object();
        s_weak = new WeakReference(value);
        scratch.RefList<object>().Add(value);
        if (fail)
            throw new InvalidOperationException();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference FailedName()
    {
        string name = new string('n', 32);
        var weak = new WeakReference(name);
        if (Arena.Create(nuint.MaxValue, name).IsCreated)
            Environment.FailFast("impossible block size");
        return weak;
    }

    // Compile the loops at their final tier before measuring allocations.
    // Switching tiers inside a check can charge JIT work to the test.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    static void CheckHandles()
    {
        WeakReference name = FailedName();
        for (int i = 0; i < 6; i++)
        {
            bool fail = i >= 3;
            try
            {
                if (i % 3 == 0)
                    Arena.Scratch<bool>(fail, Hold);
                else if (i % 3 == 1)
                    Arena.ScratchOnStack<bool>(2048, fail, Hold);
                else
                    unsafe { Arena.Scratch<bool>(new byte[2048], fail, Hold); }
                if (fail)
                    Environment.FailFast("missing scratch exception");
            }
            catch (InvalidOperationException) when (fail) { }
            GC.Collect();
            if (s_weak == null || s_weak.IsAlive || name.IsAlive)
                Environment.FailFast("an arena kept a GC handle after cleanup");
        }

        // This budget holds the list, with no space for a spare handle table.
        Arena tiny = Arena.Create(64, maxCapacity: 64);
        var list = RefList<string>.Create(tiny, 1);
        for (int round = 0; round < 2; round++)
        {
            using var check = round == 0 ? default : tiny.AssertNoGrowth();
            for (int i = 0; i < 1000; i++)
            {
                for (int n = 0; n < 4; n++)
                    if (!list.Add("item"))
                        Environment.FailFast("list unexpectedly full");
                if (list.Add("extra"))
                    Environment.FailFast("list exceeded capacity");
                list.Clear();
            }
        }
        unsafe { tiny.Destroy(); }

        Arena bounded = Arena.Create(1024, maxCapacity: 1024);
        var map = RefDict<int, string?>.Create(bounded, 4);
        // Warm up the same updates, including releasing and reusing a handle.
        for (int round = 0; round < 2; round++)
        {
            using var check = round == 0 ? default : bounded.AssertNoGrowth();
            for (int i = 0; i < 1000; i++)
            {
                if (!map.Set(1, "item") || !map.Set(1, null)
                    || !map.Set(1, "updated") || !map.Remove(1))
                    Environment.FailFast("map update failed");
            }
        }
        unsafe { bounded.Destroy(); }
    }
#endif

    // Correct code must run the same with guard pages on: what a scope frees
    // is taken away, and everything older stays readable. (On a system
    // without page protection the mode stays None, and this checks the
    // same things without it.) Guards.cs has the mistakes it catches.
    static void WithGuardPages()
    {
        // docs:guard-pages
        // Debugging aid: arenas created with page protection give freed
        // memory back to the system for good, so using it stops the program.
        Arena.PageProtection = PageProtection.UseAfterFree;
        Arena guarded = Arena.Create(256, "guarded");
        // docs:end

        // Data from before a scope survives it, at every nesting level, while
        // the arena grows by several blocks inside.
        bool intact = true;
        int* outer = guarded.AllocArray<int>(8);
        unsafe { for (int i = 0; i < 8; i++) outer[i] = 100 + i; }
        for (int round = 0; round < 50; round++)
        {
            Arena.Scope first;
            unsafe { first = guarded.OpenScope(); } // SAFETY: nothing from inside is used after it.
            using (first)
            {
                int* middle = guarded.AllocArray<int>(300);
                unsafe { middle[0] = round; middle[299] = -round; }
                Arena.Scope second;
                unsafe { second = guarded.OpenScope(); } // SAFETY: as above.
                using (second)
                {
                    byte* big = guarded.AllocArray<byte>(40_000);
                    unsafe { big[0] = 1; big[39_999] = 2; }
                }
                unsafe { intact &= middle[0] == round && middle[299] == -round; }
            }
            unsafe { for (int i = 0; i < 8; i++) intact &= outer[i] == 100 + i; }
        }

        // Objects: made and freed a thousand times, a list growing inside.
        long total = 0;
        for (int round = 0; round < 1000; round++)
        {
            Arena.ObjectScope objects;
            unsafe { objects = guarded.OpenObjectScope(); } // SAFETY: only total, a number, leaves.
            using (objects)
            {
                int[] cells = new int[16];
                cells[round % 16] = round;
                int offset = round;
                Func<int, int> shift = x => x + offset;
                string text = Opaque("round ") + round.ToString();
                var list = ArenaList<int>.Create(guarded);
                for (int i = 0; i < 40; i++)
                    list.Add(i);
                total += shift(cells[round % 16]) + text.Length + list.Get(39);
            }
        }
        unsafe { for (int i = 0; i < 8; i++) intact &= outer[i] == 100 + i; }

        // Reset, both ways, then use again.
        unsafe { guarded.Reset(); } // SAFETY: outer isn't used again.
        int* again = guarded.AllocArray<int>(2000);
        unsafe { again[1999] = 7; guarded.Reset(keepCapacity: false); } // SAFETY: nor is again.
        again = guarded.AllocArray<int>(10);
        unsafe { again[9] = 9; intact &= again[9] == 9; }

        // A budget still means the memory in use, not the pages given back.
        Arena budget = Arena.Create(4096, "budget", maxCapacity: 64 * 1024);
        bool withinBudget = true;
        for (int round = 0; round < 200; round++)
        {
            Arena.Scope temp;
            unsafe { temp = budget.OpenScope(); } // SAFETY: nothing from inside is used after it.
            using (temp)
                withinBudget &= budget.AllocArray<byte>(20_000) != null;
        }

        // A loop that keeps a little outside its scope on every pass: the
        // arena holds 16 bytes more a pass, and its blocks must not grow
        // faster than that (Save ends a block: the next isn't a size up).
        Arena kept = Arena.Create(4096, "kept");
        bool keptSmall = true;
        for (int round = 0; round < 200; round++)
        {
            Arena.Scope temp;
            unsafe { temp = kept.OpenScope(); } // SAFETY: nothing from inside is used after it.
            using (temp)
                kept.AllocArray<byte>(64);
            keptSmall &= kept.AllocArray<byte>(16) != null;
        }
        keptSmall &= kept.Capacity < 64 * 1024 * 1024;

        // Arena.Scratch, nested.
        int scratchSum = Arena.Scratch(static (scoped ScratchScope scratch) =>
        {
            Span<int> a = scratch.AllocSpan<int>(100);
            a[99] = 40;
            int inner = Arena.Scratch(static (scoped ScratchScope nested) =>
            {
                Span<int> b = nested.AllocSpan<int>(5000);
                b[4999] = 2;
                return b[4999];
            });
            return a[99] + inner;
        });

        // Turned off: arenas made from now on aren't guarded, and one made
        // while it was on still is, and still grows (a new block).
        Arena.PageProtection = PageProtection.None;
        byte* grown = guarded.AllocArray<byte>(4000);
        bool grewAfterOff = grown != null && Arena.PageProtection == PageProtection.None;
        unsafe { if (grown != null) { grown[3999] = 5; grewAfterOff &= grown[3999] == 5; } }

        unsafe { guarded.Destroy(); budget.Destroy(); kept.Destroy(); } // SAFETY: nothing of theirs is used again.

        Console.WriteLine();
        Console.WriteLine($"With guard pages: older data intact: {intact}, object rounds total {total}, budget kept: {withinBudget}, loop kept small: {keptSmall}, scratch {scratchSum}, grows after off: {grewAfterOff}");
    }

    static int Apply(Func<int, int> change, int value) => change(value);

    // docs:kept-lambda
    // This lambda captures nothing. The compiler makes it the first time,
    // here in a scope, and keeps it for later calls.
    static int Twice(Arena frame, int value)
    {
        Arena.ObjectScope objects;
        // SAFETY: only a number leaves the scope.
        unsafe { objects = frame.OpenObjectScope(); }
        using (objects)
            return Apply(static x => x * 2, value);
    }
    // docs:end

    static int Negate(int value) => -value;

    sealed class Rule
    {
        public int Next(int value) => value + 1;
    }

    static readonly Rule s_rule = new Rule();

    // The first call of each of these is inside a scope.
    static int InScope(Arena frame, int kind, int value)
    {
        Arena.ObjectScope objects;
        unsafe { objects = frame.OpenObjectScope(); } // SAFETY: only a number leaves the scope.
        using (objects)
        {
            if (kind == 0)
                return Apply(Negate, value);      // a static method, kept too
            if (kind == 1)
                return Apply(s_rule.Next, value); // made anew each time
            int[] numbers = { value, 1, 2 };
            return System.Linq.Enumerable.Count(System.Linq.Enumerable.Where(numbers, static x => x > 1));
        }
    }

    static bool KeptLambdas()
    {
        Arena.DebugChecks = true;
        Arena frame = Arena.Create(1024, "frame");
        Arena inner = Arena.Create(1024, "inner");
        Arena.DebugChecks = false;
        bool works = true;
        Arena.ObjectScope outer;
        unsafe { outer = frame.OpenObjectScope(); } // SAFETY: nothing made inside is kept.
        using (outer)
            works &= Twice(inner, 21) == 42 && InScope(inner, 0, 7) == -7;
        for (int kind = 0; kind < 3; kind++)
            works &= InScope(frame, kind, 5) == (kind == 0 ? -5 : kind == 1 ? 6 : 2);
        unsafe { frame.Reset(); } // SAFETY: as above.
        Opaque(new string('#', 600)); // over what was freed, if it went back to the heap

        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 100; i++)
        {
            works &= Twice(frame, i) == 2 * i;
            for (int kind = 0; kind < 3; kind++)
                works &= InScope(frame, kind, 5) == (kind == 0 ? -5 : kind == 1 ? 6 : 2);
        }
        long grew = GC.GetTotalAllocatedBytes() - before;
#if !ZERO_DOTNET // there every object is on the heap, and the guard stops
        // The one a scope makes first, although the heap is guarded.
        using (Arena.GuardHeapAllocations())
        {
            Arena.ObjectScope guarded;
            unsafe { guarded = frame.OpenObjectScope(); } // SAFETY: nothing made inside is kept.
            using (guarded)
                works &= Apply(static x => x - 1, 3) == 2;
        }
#endif
        unsafe { frame.Destroy(); inner.Destroy(); } // SAFETY: as above.
        Console.WriteLine($"Lambdas first run in a scope work after it: {works}, heap growth {grew}");
#if ZERO_DOTNET // every object is on the heap there
        return works;
#else
        return works && grew == 0;
#endif
    }

    static Func<int, int>? s_change;

    static int ApplyTo<T>(T value) => Apply(static x => x + typeof(T).ToString().Length, 1);

    // Its ToString runs with the memory for formatting set for new objects.
    sealed class Shown
    {
        public override string ToString() => Apply(static x => x * 7, 6) == 42 ? "shown" : "wrong";
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int Keep(Arena frame, int kind)
    {
        Arena.ObjectScope objects;
        unsafe { objects = frame.OpenObjectScope(); } // SAFETY: s_change gets a lambda the compiler keeps.
        using (objects)
        {
            switch (kind)
            {
                case 0: // the program's field holds the same object as the compiler's
                    return Apply(s_change = static x => x * 3, 2);
                case 1: // a delegate that isn't kept, and then one to the same method that is
                    return Apply(new Func<int, int>(Negate), 2) + Apply(Negate, 2);
                case 2: // code shared by the instantiations of a generic method
                    return ApplyTo("text") + ApplyTo(new int[1]) + ApplyTo(1);
                case 3: // an array of constants
                    ReadOnlySpan<string> names = ["one", "two", "three"];
                    int length = 0;
                    foreach (string name in names)
                        length += name.Length;
                    return length;
                case 4:
                    return $"{new Shown()} {new Shown()}".Length;
                case 5: // two in one expression, whose code ends in one place
                    return Apply(kind == 5 ? static x => x + 100 : static x => x - 100, 1)
                        + Apply(kind == 0 ? static x => x + 200 : static x => x - 200, 1);
                case 6: // delegate types that name the method's own type parameter
                    return Same("four").Length + SameByMethod("four").Length + SameByLocal("four").Length;
                case 8: // a delegate that nothing uses is kept all the same
                    _ = (Func<int, int>)Halve;
                    for (int left = kind; ;) // the compiler's check goes back to the start of the loop
                    {
                        if (--left == 0)
                            return kind;
                        _ = (Func<int, int>)Third;
                    }
                default:
                    try
                    {
                        return Apply(static x => x + 9, kind);
                    }
                    finally
                    {
                        Opaque(new int[kind]);
                    }
            }
        }
    }

    static int Halve(int value) => value / 2;
    static int Third(int value) => value / 3;

    // A static constructor's own objects are never in an arena, but it can
    // open a scope itself.
    static class MadeInScope
    {
        public static readonly int Sum;

        static MadeInScope()
        {
            Arena frame = Arena.Create(1024, "constructor");
            for (int i = 0; i < 3; i++)
            {
                Arena.ObjectScope objects;
                unsafe { objects = frame.OpenObjectScope(); } // SAFETY: only numbers leave the scope.
                using (objects)
                    Sum += Apply(static x => x * 2, i) + Apply(Fifth, 10);
            }
            unsafe { frame.Destroy(); } // SAFETY: nothing from it is used after this.
        }

        public static int Fifth(int value) => value / 5;
        public static int Again() => Apply(Fifth, 20);
    }

#nullable enable
    static T ApplyAny<T>(Func<T, T> change, T value) => change(value);
    static T Id<T>(T value) => value;
    static T Same<T>(T value) => ApplyAny<T>(static x => x, value);
    static T SameByMethod<T>(T value) => ApplyAny<T>(Id<T>, value);
    static T SameByLocal<T>(T value)
    {
        static T Local(T x) => x;
        return ApplyAny<T>(Local, value);
    }
#nullable restore

    static bool KeptOtherwise()
    {
        Arena.DebugChecks = true;
        Arena frame = Arena.Create(2048, "kept");
        Arena.DebugChecks = false;
        bool works = true;
        int[] first = new int[9];
        for (int round = 0; round < 20; round++)
        {
            for (int kind = 0; kind < 9; kind++)
            {
                int result = Keep(frame, kind);
                if (round == 0)
                    first[kind] = result;
                works &= result == first[kind];
            }
            works &= s_change!(5) == 15 && Apply(Halve, 8) == 4 && Apply(Third, 9) == 3;
        }
        works &= first[0] == 6 && first[1] == -4 && first[3] == 11 && first[4] == 11 && first[5] == -98 && first[6] == 12 && first[7] == 16;
        works &= MadeInScope.Sum == 12 && MadeInScope.Again() == 4;
        unsafe { frame.Destroy(); } // SAFETY: nothing from it is used after this.
        Console.WriteLine($"What else the compiler keeps, first made in a scope: {works}");
        return works;
    }

    static int[]? s_kept;

    // What object scopes must allow: keeping an object in a static from an
    // arena that is never freed, and disposing a scope twice.
    static void ObjectScopeEdges()
    {
        Arena.DebugChecks = true;
        Arena forever = Arena.Create(1024, "forever");
        Arena frame = Arena.Create(1024, "frame");
        Arena.DebugChecks = false;

        Arena.ObjectScope first;
        unsafe { first = forever.AllocateObjectsHere(); } // SAFETY: never freed.
        s_kept = new int[4];
        first.Dispose();

        Arena.ObjectScope second;
        unsafe { second = frame.AllocateObjectsHere(); } // SAFETY: freed below.
        first.Dispose(); // again: must leave the newer scope in place
        nuint before = frame.Used;
        Opaque(new int[4]);
        bool stillInFrame = frame.Used > before;
        second.Dispose();
        unsafe { frame.Reset(); } // SAFETY: nothing from frame is kept.

        Console.WriteLine();
        Console.WriteLine($"Static kept from a scope on a lasting arena: {s_kept.Length == 4}, a second Dispose left the newer scope: {stillInFrame}");

        // `using (copied)` disposes a copy of the variable: its own Dispose
        // afterwards, the scope's second, does nothing either. It frees
        // nothing allocated since, and leaves a newer scope in place.
        Arena other = Arena.Create(1024, "other");
        Arena.ObjectScope copied;
        unsafe { copied = frame.OpenObjectScope(); } // SAFETY: nothing made inside is kept.
        using (copied)
            Opaque(new int[4]);
        unsafe { frame.Alloc(64); } // SAFETY: only counted.
        nuint used = frame.Used;
        Arena.ObjectScope newer;
        unsafe { newer = other.AllocateObjectsHere(); } // SAFETY: freed below.
        copied.Dispose();
        nuint otherBefore = other.Used;
        Opaque(new int[4]);
        bool newerKept = other.Used > otherBefore;
        newer.Dispose();
        Console.WriteLine($"Dispose after using: kept what came after: {frame.Used == used}, left the newer scope: {newerKept}");
        // The same with the newer scope on the same arena, opened after the
        // first one closed: the stale copy's Dispose leaves it open, and
        // frees none of its objects.
        Arena.ObjectScope first2;
        unsafe { first2 = frame.OpenObjectScope(); } // SAFETY: nothing made inside is kept.
        using (first2)
            Opaque(new int[4]);
        Arena.ObjectScope second2;
        unsafe { second2 = frame.OpenObjectScope(); } // SAFETY: nothing made inside is kept.
        int[] inSecond = new int[4];
        nuint usedInSecond = frame.Used;
        first2.Dispose();
        nuint beforeNext = frame.Used;
        Opaque(new int[4]);
        bool secondOpen = frame.Used > beforeNext && beforeNext == usedInSecond;
        second2.Dispose();
        Console.WriteLine($"Dispose after using, newer scope on the same arena: left it open with its objects: {secondOpen && inSecond.Length == 4}");
        unsafe { frame.Reset(); other.Destroy(); } // SAFETY: nothing from them is kept.

        // F#'s printf scope inside an object scope: what doesn't fit in its
        // small buffer goes to the object scope's arena, as it would without.
        Arena.ObjectScope printing;
        unsafe { printing = frame.OpenObjectScope(); } // SAFETY: nothing made inside is kept.
        bool overflowInArena;
        using (printing)
        {
            nuint usedBefore = frame.Used;
            Arena.FormatScope format;
            unsafe { format = Arena.OpenFormatScope(); } // SAFETY: nothing made inside is kept.
            using (format)
            {
                string text = new string('z', 3000);
                overflowInArena = text.Length == 3000 && frame.Used >= usedBefore + 6000;
            }
        }
        Console.WriteLine($"Text too big for printf's buffer went to the object scope's arena: {overflowInArena}");
        unsafe { frame.Destroy(); } // SAFETY: as above.

        // zerocore's own caches (the default comparers, the encodings) made for
        // the first time inside a scope: they come from static constructors, so
        // they live outside it, and DebugChecks finds no static pointing in.
        Arena.DebugChecks = true;
        Arena checkedFrame = Arena.Create(1024, "checked");
        Arena.DebugChecks = false;
        bool cachesWork;
        Arena.ObjectScope third;
        unsafe { third = checkedFrame.OpenObjectScope(); } // SAFETY: nothing made inside is kept.
        using (third)
        {
            cachesWork = SameByDefault(new Point { X = 1, Y = 2 }, new Point { X = 1, Y = 2 })
                && OrderByDefault("a", "b") < 0
                && System.Text.Encoding.UTF8.GetByteCount("\u00e9") == 2;
        }
        unsafe { checkedFrame.Destroy(); } // SAFETY: as above.
        Console.WriteLine($"Comparers and encodings first made inside a scope: {cachesWork}");

        // The same for lib/'s own code: Regex.Create runs a C# lambda, which
        // the compiler caches in a static the first time. Made in a static
        // constructor instead, it lives outside the scope, and DebugChecks
        // finds no static pointing in. (scripts/static-stores checks lib/
        // and zerocore for caches like it.)
        Arena.DebugChecks = true;
        Arena libFrame = Arena.Create(1024, "lib caches");
        Arena patterns = Arena.Create(4096);
        Arena.DebugChecks = false;
        bool libWorks;
        Arena.ObjectScope fourth;
        unsafe { fourth = libFrame.OpenObjectScope(); } // SAFETY: nothing made inside is kept.
        using (fourth)
            libWorks = Regex.Create(patterns, "a+b").IsMatch("caab");
        unsafe { libFrame.Destroy(); patterns.Destroy(); } // SAFETY: as above.
        Console.WriteLine($"lib's caches first made inside a scope: {libWorks}");
    }

    // Shared generic code, where the compiler can't tell T: it reads Default itself.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static bool SameByDefault<T>(T a, T b) => System.Collections.Generic.EqualityComparer<T>.Default.Equals(a, b);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int OrderByDefault<T>(T a, T b) => System.Collections.Generic.Comparer<T>.Default.Compare(a, b);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static object Opaque(object value) => value;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static string Opaque(string value) => value;

    static void InBuffer()
    {
        // docs:from-buffer
        // An arena in memory you provide: here 1 KB of stack. It never calls
        // malloc and never grows; when the buffer is full, allocations fail.
        Span<byte> memory = stackalloc byte[1024];
        Arena local;
        // SAFETY: local isn't used after this method returns.
        unsafe { local = Arena.FromBuffer(memory, "local"); }
        Point* p = local.Alloc<Point>();
        // docs:end
        unsafe { p->X = 3; } // SAFETY: p points at a Point in the buffer.
        Console.WriteLine($"FromBuffer 1024: capacity {local.Capacity}, 2000 bytes {(local.Alloc(2000) != null ? "allocated" : "refused")}");
        local.Dump();

        // A fixed buffer must reject overflow without consuming space.
        nuint used = local.Used;
        if (local.AllocArray<int>(1 << 30) != null || local.Used != used)
            Environment.FailFast("Arena accepted an oversized array");
        // One byte past the cursor plus the largest native size wraps back
        // to the cursor. Nothing is dereferenced through this address.
        byte* past = (byte*)(p + 1) + 1;
        if (local.TryExtend(past, ~(nuint)0, ~(nuint)0) || local.Used != used)
            Environment.FailFast("Arena accepted a wrapped end");

        unsafe { local.Reset(); } // SAFETY: p is no longer used.
        byte* first = (byte*)local.Alloc(200, 1);
        if (first == null || local.TryExtend(first - 1, 201, 201) ||
            local.TryExtend(first, 200, local.Capacity + 1) || local.Used != 200 ||
            !local.TryExtend(first, 200, local.Capacity) || local.Used != local.Capacity)
            Environment.FailFast("Arena extended past a block boundary or rejected an exact fit");
        unsafe { local.Destroy(); } // Release the name handle on .NET.
    }

    // Returns its argument, out of the compiler's sight, so that `+` in Main
    // builds a new string at run time instead of joining two literals.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static string Echo(string text) => text;

    // docs:lasting
    // A cache a static fills the first time it's needed. That first time
    // may be inside an object scope, whose arena frees what it made;
    // Lasting() makes the cache with calloc instead, for the whole program.
    static string[]? s_units;

    static string Unit(int power)
    {
        if (s_units == null)
            using (System.Runtime.ObjectAllocator.Lasting())
                s_units = new string[] { "B", "KB", "MB", "GB" };
        return s_units[power];
    }
    // docs:end
}
