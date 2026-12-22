// Test: the leak report (built with --feature Zero.LeakReport=true; in a
// project, <ZeroLeakReport>true</ZeroLeakReport>, on in Debug builds). When
// Main returns, the program lists on stderr what it left behind more than
// once from the same place: arenas never destroyed, object scopes never
// disposed, NativeMemory blocks never freed, each with where it was made.
// What it kept once on purpose (an arena for the whole program, a buffer)
// isn't listed.
//
// And while it runs, the growth watch: an arena that goes back, after each
// pass of a loop, to a higher level than before (something allocated
// outside the scope each time) gets a line on stderr with where it was
// restored, after 1024 Restores and then each time the count doubles.
// Build: ./build.sh Leaks

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Numerics;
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

    // Text and numbers too long for the stack, refused halfway: a throw
    // skips the code that frees their buffers, so Catch.Run does it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool RefuseNumbers()
    {
        byte[] text = new byte[200];
        text.AsSpan().Fill((byte)'1');
        BigInteger large = BigInteger.Pow(10, 200);
        return Catch.Run(() => Read<char>(text)) is FormatException &&
            Catch.Run(() => large.ToString("Z")) is FormatException &&
            Catch.Run(() => int.TryParsePartial(text, (NumberStyles)(-1),
                null, out _, out _)) is ArgumentException;
    }

    // The same for the arrays collections fill while they run the caller's
    // code: a comparer, a condition, a sequence. The report doesn't list
    // managed arrays, so look at the most memory the program ever used:
    // kept, the arrays of these passes would be over 200 MB.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool RefuseItems()
    {
        var numbers = Enumerable.Range(0, 100000).ToImmutableArray();
        var list = numbers.ToImmutableList();
        var set = numbers.ToHashSet();
        var immutable = numbers.ToImmutableHashSet();
        var frozen = numbers.ToFrozenSet();
        long before = 0;
        for (int i = 0; i < 100; i++)
        {
            if (!(Fails(() => numbers.RemoveAll(Refuse)) &&
                Fails(() => numbers.Sort(static (a, b) => Fail())) &&
                Fails(() => Broken(50000).ToImmutableArray()) &&
                Fails(() => list.Sort(static (a, b) => Fail())) &&
                Fails(() => immutable.SetEquals(Broken(60))) &&
                Fails(() => frozen.SetEquals(Broken(60))) &&
                Fails(() => numbers.ToFrozenDictionary(n => n / 2)) &&
                Fails(() => set.IntersectWith(Broken(60))) &&
                Fails(() => set.IsSubsetOf(Broken(60)))))
                return false;
            if (i == 0) before = PeakMemory();
        }
        return PeakMemory() - before < 50_000_000;
    }

    static bool Fails(Action action) =>
        Catch.Run(action) is InvalidOperationException or ArgumentException;
    static bool Refuse(int number) => number > 50 && Fail() == 0;
    static int Fail() => throw new InvalidOperationException();
    static IEnumerable<int> Broken(int count)
    {
        for (int i = 0; i < count; i++) yield return i;
        Fail();
    }

    // The most memory the program has had, in bytes; 0 on Windows.
    static long PeakMemory()
    {
        if (OperatingSystem.IsWindows()) return 0;
        Span<long> usage = stackalloc long[18]; // struct rusage, 64-bit
        // SAFETY: rusage is 144 bytes, and ru_maxrss the long at 32.
        unsafe
        {
            fixed (long* start = usage)
                if (getrusage(0, start) != 0) return 0;
        }
        bool apple = OperatingSystem.IsMacOS() || OperatingSystem.IsIOS();
        return usage[4] * (apple ? 1 : 1024);
    }

    [DllImport("libc")]
    static extern unsafe int getrusage(int who, long* usage);

    static T Read<T>(byte[] text) where T : INumberBase<T> =>
        T.Parse(text, NumberStyles.Integer, null);

    public static int Main()
    {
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
        for (int i = 0; i < 3; i++)
            if (!RefuseNumbers())
                return 1;
        if (!RefuseItems())
            return 2;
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
        return 0;
    }
}
