// Test: the leak report (built with --feature Zero.LeakReport=true; in a
// project, <ZeroLeakReport>true</ZeroLeakReport>, on in Debug builds). When
// Main returns, the program lists on stderr what it left behind more than
// once from the same place: arenas never destroyed, object scopes never
// disposed, NativeMemory blocks never freed, each with where it was made.
// What it kept once on purpose (an arena for the whole program, a buffer)
// isn't listed. Nor is what lib/ and zerocore held when they ran out of
// memory inside a Catch.Run: they must give it back.
//
// And while it runs, the growth watch: an arena that goes back, after each
// pass of a loop, to a higher level than before (something allocated
// outside the scope each time) gets a line on stderr with where it was
// restored, after 1024 Restores and then each time the count doubles.
// Build: ./build.sh Leaks

using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace LeaksSample;

public static class Program
{
    // Kept until the program ends, on purpose: not reported.
    static Arena s_forever;
    static nint s_buffer;

    // A request handler that forgets to destroy its arena: one lost per call.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void HandleRequest(int number)
    {
        Arena arena = Arena.Create(name: "request");
        arena.Alloc(64);
    }

    // One that does it right.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void HandleRequestRight(int number)
    {
        Arena arena = Arena.Create(name: "request");
        arena.Alloc(64);
        unsafe { arena.Destroy(); } // SAFETY: nothing points into it
    }

    // Native blocks: one lost per call (grown by Realloc first, which keeps
    // it listed at its new address and size).
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Parse()
    {
        unsafe
        {
            // SAFETY: 40 bytes, the first written.
            byte* block = (byte*)NativeMemory.Alloc(16);
            block = (byte*)NativeMemory.Realloc(block, 40);
            block[0] = 1;
        }
    }

    // Freed: not listed, aligned or not.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ParseRight()
    {
        unsafe
        {
            // SAFETY: each block freed once, by its own kind of free.
            void* block = NativeMemory.AllocZeroed(16);
            NativeMemory.Free(block);
            void* aligned = NativeMemory.AlignedAlloc(100, 64);
            aligned = NativeMemory.AlignedRealloc(aligned, 200, 64);
            NativeMemory.AlignedFree(aligned);
        }
    }

    // Blocks from Marshal, lost too: listed where the program called it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Interop()
    {
        nint block = Marshal.AllocHGlobal(24);
    }

    // A string each, kept by two different functions: once per place, so
    // not reported. (Not the same code: the linker would fold them.)
    [MethodImpl(MethodImplOptions.NoInlining)]
    static nint KeepName() => Marshal.StringToCoTaskMemUTF8("name");

    [MethodImpl(MethodImplOptions.NoInlining)]
    static nint KeepTitle() => Marshal.StringToCoTaskMemUTF8("a title");

    // One scope each, left open by two different functions: once per place,
    // so not reported.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void OpenHere(Arena arena)
    {
        // SAFETY: the arena lives until the program ends.
        unsafe { arena.OpenObjectScope(); }
    }

    // Not the same code as OpenHere: the linker would fold the two into
    // one function, at one address, and the report would see one place.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void OpenThere(Arena arena)
    {
        arena.Alloc(1);
        // SAFETY: as above.
        unsafe { arena.OpenObjectScope(); }
    }

    // An object scope left open: the objects made after it go on into its
    // arena, and nothing puts the previous allocator back.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void OpenAndForget(Arena arena)
    {
        // SAFETY: the arena lives until the program ends.
        unsafe { arena.AllocateObjectsHere(); }
    }

    // A loop whose scopes free what each pass made, but for 16 bytes
    // allocated outside them each time: the arena's level after the scopes
    // rises pass after pass. Nested scopes, so the level falls on every
    // pass (back from the inner scope's level to the outer's) while it
    // leaks: the watch compares the lowest level of each 64 Restores.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Grow(Arena frame, int passes)
    {
        for (int i = 0; i < passes; i++)
        {
            // SAFETY: nothing made inside a scope is used after it.
            unsafe
            {
                using (frame.OpenScope())
                {
                    frame.Alloc(32);
                    using (frame.OpenScope())
                        frame.Alloc(32);
                }
            }
            frame.Alloc(16); // outside the scopes: kept until Destroy
        }
    }

    // The same loop without the 16 bytes: the level stays, no line.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Steady(Arena frame, int passes)
    {
        for (int i = 0; i < passes; i++)
        {
            // SAFETY: as above.
            unsafe
            {
                using (frame.OpenScope())
                {
                    frame.Alloc(32);
                    using (frame.OpenScope())
                        frame.Alloc(32);
                }
            }
        }
    }

    // What a Catch.Run callback below works on.
    struct Job
    {
        public Arena Memory;
        public string Path;
        public CompareInfo Rules;
        public string Text;
        public int What;
    }

    // Calls that hold native memory (a path too long for the stack) when
    // making their result or their exception runs out of memory: the throw
    // jumps over what would free it, and the Catch.Run does it instead.
    static int PathsOutOfMemory()
    {
        var job = new Job
        {
            Memory = Arena.Create(64, throwOnOutOfMemory: true, maxCapacity: 64),
            // In directories that don't exist: deleting a file that's only
            // missing itself is no error.
            Path = string.Join('/', new string('x', 200), new string('y', 200), new string('z', 200)),
        };
        int wrong = 0;
        for (int i = 0; i < 3 * 6; i++)
        {
            job.What = i % 6;
            Exception? error = Catch.Run(ref job, static (ref Job j) =>
            {
                Arena.ObjectScope scope;
                unsafe { scope = j.Memory.OpenObjectScope(); } // SAFETY: nothing made inside is kept
                using (scope)
                {
#if ZERO_TEST_HOOKS
                    // Not even a record to say what to free can be made.
                    CatchTestHooks.FailRecordAllocation = true;
#endif
                    switch (j.What)
                    {
                        case 0: global::Path.GetFullPath(j.Path); break;
                        case 1: File.Delete(j.Path); break;
                        case 2: Directory.Delete(j.Path); break;
                        case 3: Directory.SetCurrentDirectory(j.Path); break;
                        case 4: Directory.Move(j.Path, j.Path); break;
                        default: File.Copy(j.Path, j.Path); break;
                    }
                }
            });
#if ZERO_TEST_HOOKS
            CatchTestHooks.FailRecordAllocation = false;
#endif
            if (error is not OutOfMemoryException)
            {
                Console.WriteLine($"call {job.What} didn't run out of memory: {error?.Message ?? "no exception"}");
                wrong++;
            }
            unsafe { job.Memory.Reset(); } // SAFETY: as above
        }
        unsafe { job.Memory.Destroy(); } // SAFETY: as above
        return wrong;
    }

    // Reads whose text, lines or bytes don't fit in the arena: what holds the
    // file meanwhile must go back too.
    static int ReadsOutOfMemory()
    {
        // Linux's files in /proc say their length is 0, so reading all their
        // bytes goes on to the end instead.
        int calls = OperatingSystem.IsLinux() ? 4 : 3;
        const string name = "Leaks.tmp";
        File.WriteAllText(name, string.Concat("short\n", new string('l', 5000), "\nlast"));
        var job = new Job { Memory = Arena.Create(256, throwOnOutOfMemory: true, maxCapacity: 256), Path = name };
        int wrong = 0;
        for (int i = 0; i < 3 * calls; i++)
        {
            job.What = i % calls;
            Exception? error = Catch.Run(ref job, static (ref Job j) =>
            {
                Arena.ObjectScope scope;
                unsafe { scope = j.Memory.OpenObjectScope(); } // SAFETY: nothing made inside is kept
                using (scope)
                {
                    switch (j.What)
                    {
                        case 0: File.ReadAllText(j.Path); break;
                        case 1: File.ReadAllLines(j.Path); break;
                        case 2: File.ReadAllBytes(j.Path); break;
                        default: File.ReadAllBytes("/proc/self/status"); break;
                    }
                }
            });
            if (error is not OutOfMemoryException)
            {
                Console.WriteLine($"read {job.What} didn't run out of memory: {error?.Message ?? "no exception"}");
                wrong++;
            }
            unsafe { job.Memory.Reset(); } // SAFETY: as above
        }
        unsafe { job.Memory.Destroy(); } // SAFETY: as above
        File.Delete(name);
        return wrong;
    }

    // Comparing and searching by a culture's rules when the system has no
    // more memory: Linux can be told to give the program only so much. Each
    // limit stops the work at another point.
    static int ComparingOutOfMemory()
    {
        if (!OperatingSystem.IsLinux())
            return 0;
        var job = new Job { Rules = CultureInfo.GetCultureInfo("fr-FR").CompareInfo, Text = new string('a', 1_000_000) };
        job.Rules.Compare("a", "b"); // makes the tables, which stay
        int thrown = 0;
        for (int i = 0; i < 3 * 3 * 8; i++)
        {
            job.What = i % 3;
            Limit((ulong)(i / 9 + 1) * 8 * 1024 * 1024);
            Exception? error = Catch.Run(ref job, static (ref Job j) =>
            {
                switch (j.What)
                {
                    case 0: j.Rules.Compare(j.Text, j.Text); break;
                    case 1: j.Rules.GetHashCode(j.Text, CompareOptions.None); break;
                    default: j.Rules.IndexOf(j.Text, "é", CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreSymbols); break;
                }
            });
            Limit(0);
            if (error is OutOfMemoryException)
                thrown++;
        }
        return thrown > 0 ? 0 : 1;
    }

    [DllImport("libc")] static unsafe extern int getrlimit(int resource, ulong* limits);
    [DllImport("libc")] static unsafe extern int setrlimit(int resource, ulong* limits);

    // Lets the program have more bytes than now, or with 0 as many as it likes.
    static void Limit(ulong more)
    {
        ulong kilobytes = 0;
        if (more != 0)
        {
            string status = File.ReadAllText("/proc/self/status");
            for (int i = status.IndexOf("VmSize:", StringComparison.Ordinal) + 7; status[i] != 'k'; i++)
                if (char.IsAsciiDigit(status[i]))
                    kilobytes = kilobytes * 10 + (ulong)(status[i] - '0');
        }
        unsafe
        {
            // SAFETY: RLIMIT_AS (9) is two numbers, the limit now and the
            // most it can be raised to.
            ulong* limits = stackalloc ulong[2];
            getrlimit(9, limits);
            limits[0] = more == 0 ? limits[1] : kilobytes * 1024 + more;
            setrlimit(9, limits);
        }
    }

    public static int Main()
    {
        int wrong = PathsOutOfMemory() + ReadsOutOfMemory() + ComparingOutOfMemory();
        s_forever = Arena.Create(name: "forever");
        unsafe { s_buffer = (nint)NativeMemory.Alloc(256); } // SAFETY: kept until the end
        Arena kept = Arena.Create(name: "kept by Main");
        kept.Alloc(8);

        for (int i = 0; i < 3; i++)
            HandleRequest(i);
        for (int i = 0; i < 5; i++)
            HandleRequestRight(i);
        for (int i = 0; i < 4; i++)
            Parse();
        for (int i = 0; i < 4; i++)
            ParseRight();
        for (int i = 0; i < 2; i++)
            Interop();
        nint name = KeepName(), title = KeepTitle();

        // 600 passes, 1200 Restores: one line from Grow (past 1024, not
        // yet 2048), none from Steady. Both arenas destroyed after.
        Arena frame = Arena.Create(name: "frame");
        Grow(frame, 600);
        Arena steady = Arena.Create(name: "steady");
        Steady(steady, 600);
        unsafe { frame.Destroy(); steady.Destroy(); } // SAFETY: nothing points into them

        // Start above zero. The first round is the baseline, so 16 rounds
        // have only 15 rises. Reset breaks the streak before it can warn.
        Arena reused = Arena.Create(name: "reused");
        reused.Alloc(16);
        Grow(reused, 512);
        unsafe { reused.Reset(); } // SAFETY: Grow keeps no references
        Grow(reused, 512);
        unsafe { reused.Destroy(); } // SAFETY: nothing points into it

        // A scope disposed, then four left open: two from one place
        // (OpenAndForget), reported, and one each from OpenHere and
        // OpenThere, not reported.
        unsafe { using (s_forever.OpenObjectScope()) { } } // SAFETY: nothing made inside
        Console.WriteLine("Done: the report follows on stderr.");
        OpenAndForget(s_forever);
        OpenAndForget(s_forever);
        OpenHere(s_forever);
        OpenThere(s_forever);
        return wrong;
    }
}
