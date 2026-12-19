// Test: the RP2350's second core (lib/Multicore.cs) sharing data with the
// first, on the chip itself: a real Pico 2 (./build.sh --pico2 Cores, then
// ./run.sh --pico2 --board Cores). QEMU's board has one core. Exit code =
// number of failed checks. No wiring.
//
// Both cores at once, for a while:
//   - add 1 to a counter with Interlocked, 100 000 times each, and to a plain
//     counter the same way: the first must end at 200 000; the second, the
//     control, must lose some (or the cores never really overlapped);
//   - increment a shared long 100 000 times each, then use Interlocked.Add
//     to change both halves of another long (arm/bare-metal.c);
//   - change a pair of numbers inside a CriticalSection, and check it there;
//   - core 1 sends 0 to 9999 through a RingBuffer, core 0 takes them.
// Then static constructors between the cores: core 1 touching a type whose
// constructor core 0 is still running must wait for it (and see it done),
// and two constructors needing each other, one on each core, must not wait
// for each other for ever. Then Fiber.Sleep: 100 ms on the timer's alarm.
//
//   Cores print      core 1 printing must stop the program, saying so
//   Cores allocate   so must core 1 allocating

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Hardware;
using Rp2350;

namespace CoresSample;

// A constructor core 0 runs slowly while core 1 asks for the type. No
// allocating: core 1 may not.
static class Slow
{
    public static int Value;

    static Slow()
    {
        Interlocked.Increment(ref Program.s_slowRuns);
        Volatile.Write(ref Program.s_slowStarted, 1);
        while (Volatile.Read(ref Program.s_core1Asked) == 0) { }
        Program.Wait(2000);   // core 1 meanwhile at the type's statics
        Value = 42;
    }
}

// A needs B and B needs A, each started on its own core at once: as in
// .NET, one goes on with the other's statics as they are so far (0).
static class A
{
    public static int X;

    static A()
    {
        Interlocked.Increment(ref Program.s_cycleRuns);
        Volatile.Write(ref Program.s_aStarted, 1);
        while (Volatile.Read(ref Program.s_bStarted) == 0) { }
        X = 1 + B.Y;
    }
}

static class B
{
    public static int Y;

    static B()
    {
        Interlocked.Increment(ref Program.s_cycleRuns);
        Volatile.Write(ref Program.s_bStarted, 1);
        while (Volatile.Read(ref Program.s_aStarted) == 0) { }
        Y = 1 + A.X;
    }
}

public static class Program
{
    const int Rounds = 100_000;
    const int Messages = 10_000;
    static readonly RingBuffer<int> s_ring = new(64);
    static readonly CriticalSection s_lock = new();
    static int s_atomic, s_plain, s_torn, s_core1Number = -1, s_core1Done, s_go;
    static int s_ready;
    static long s_increments, s_wide;
    static int s_left, s_right;
    static int s_failures;
    internal static int s_slowRuns, s_slowStarted, s_core1Asked, s_core1SawSlow;
    internal static int s_cycleRuns, s_aStarted, s_bStarted, s_core1SawY;

    internal static void Wait(int microseconds)
    {
        long end = Stopwatch.GetTimestamp() + microseconds * Stopwatch.Frequency / 1_000_000;
        while (Stopwatch.GetTimestamp() < end) { }
    }

    static void Check(string what, bool ok)
    {
        Console.Write(ok ? "ok   " : "FAIL ");
        Console.WriteLine(what);
        if (!ok)
            s_failures++;
    }

    // The control, on both cores at once, released together and alone in
    // its loop: mixed into Work, the 64-bit lock lined the cores up behind
    // it, and on a real Pico 2 they never met at the plain counter.
    static void Counters()
    {
        while (Volatile.Read(ref s_go) == 0) { }
        for (int i = 0; i < Rounds; i++)
            Volatile.Write(ref s_plain, Volatile.Read(ref s_plain) + 1);

        // Start together again, with no other lock pacing the increments.
        Interlocked.Increment(ref s_ready);
        while (Volatile.Read(ref s_ready) != 2) { }
        for (int i = 0; i < Rounds; i++)
            Interlocked.Increment(ref s_increments);
    }

    // What both cores do, a round at a time.
    static void Work(int i)
    {
        Interlocked.Increment(ref s_atomic);
        Interlocked.Add(ref s_wide, 0x1_0000_0001L);
        if ((i & 15) == 0)
        {
            using (s_lock.EnterScope())
            {
                if (s_left != s_right)
                    s_torn++;
                s_left++;
                s_right++;
            }
        }
    }

    [UnmanagedCallersOnly]
    static void Core1Main()
    {
        Volatile.Write(ref s_core1Number, Multicore.CurrentCore);
        Counters();
        int sent = 0;
        for (int i = 0; i < Rounds; i++)
        {
            Work(i);
            if (sent < Messages && s_ring.TryWrite(sent))
                sent++;
        }
        while (sent < Messages)
            if (s_ring.TryWrite(sent))
                sent++;
        while (Volatile.Read(ref s_slowStarted) == 0) { }
        Volatile.Write(ref s_core1Asked, 1);
        Volatile.Write(ref s_core1SawSlow, Slow.Value);
        Volatile.Write(ref s_core1SawY, B.Y);
        Volatile.Write(ref s_core1Done, 1);
    }

    [UnmanagedCallersOnly]
    static void Core1Prints() => Console.WriteLine("from core 1");

    [UnmanagedCallersOnly]
    static void Core1Allocates() => s_kept = new int[Volatile.Read(ref s_size)];

    static int[]? s_kept;
    static int s_size = 10;

    // Core 1 breaking its rules: the program must stop with a message.
    static int BreakRule(bool print)
    {
        unsafe
        {
            // SAFETY: static [UnmanagedCallersOnly] methods.
            if (print)
                Multicore.LaunchCore1(&Core1Prints);
            else
                Multicore.LaunchCore1(&Core1Allocates);
        }
        Fiber.Sleep(1000);
        Console.WriteLine("not stopped");
        return 0;
    }

    public static int Main(string[] args)
    {
        if (args.Length > 0 && (args[0] == "print" || args[0] == "allocate"))
            return BreakRule(args[0] == "print");
        // Core 1 mustn't allocate, and the ring and the lock it uses are made
        // by this class's static constructor: touching a static here runs
        // it on core 0 first. (Core 1 getting there first stopped the
        // program on a real Pico 2.)
        Volatile.Write(ref s_core1Done, 0);
        unsafe { Multicore.LaunchCore1(&Core1Main); } // SAFETY: a static [UnmanagedCallersOnly] method.
        Volatile.Write(ref s_go, 1);
        Counters();
        int expected = 0, wrong = 0;
        for (int i = 0; i < Rounds; i++)
        {
            Work(i);
            if (s_ring.TryRead(out int n))
            {
                if (n != expected)
                    wrong++;
                expected++;
            }
        }
        while (expected < Messages)
        {
            if (s_ring.TryRead(out int n))
            {
                if (n != expected)
                    wrong++;
                expected++;
            }
        }
        int sawSlow = Slow.Value;
        int x = A.X;
        while (Volatile.Read(ref s_core1Done) == 0) { }

        Check("core 1 says it is core 1, core 0 core 0", s_core1Number == 1 && Multicore.CurrentCore == 0);
        Check("Interlocked between the cores: 200000", s_atomic == 2 * Rounds);
        Console.Write("plain read-add-write: ");
        Console.WriteLine(s_plain);
        Check("the control lost some (the cores really overlapped)", s_plain < 2 * Rounds);
        Check("64-bit Increment between the cores: 200000", Volatile.Read(ref s_increments) == 2L * Rounds);
        Check("64-bit Add between the cores", s_wide == 2L * Rounds * 0x1_0000_0001L);
        Check("the pair, inside the CriticalSection: never half changed", s_torn == 0 && s_left == 2 * (Rounds / 16) && s_left == s_right);
        Check("10000 numbers from core 1, each once, in order", wrong == 0);
        Exception? second = Catch.Run(() =>
        {
            unsafe { Multicore.LaunchCore1(&Core1Main); } // SAFETY: as above.
        });
        Check("a second launch is refused", second is InvalidOperationException);
        Check("core 1 waited for core 0's constructor, which ran once", s_core1SawSlow == 42 && sawSlow == 42 && s_slowRuns == 1);
        Console.Write("A.X, B.Y after the cycle: ");
        Console.Write(x);
        Console.Write(", ");
        Console.WriteLine(s_core1SawY);
        Check("two constructors needing each other, one per core: both done, once each",
            s_cycleRuns == 2 && (x == 2 && s_core1SawY == 1 || x == 1 && s_core1SawY == 2 || x == 1 && s_core1SawY == 1));

        // No fiber running: Fiber.Sleep is usleep, on the timer's alarm.
        long start = Stopwatch.GetTimestamp();
        Fiber.Sleep(100);
        long ms = (Stopwatch.GetTimestamp() - start) * 1000 / Stopwatch.Frequency;
        Check("Fiber.Sleep(100) on the alarm: 100 to 101 ms", ms >= 100 && ms <= 101);

        Console.WriteLine(s_failures == 0 ? "PASS" : "FAILED");
        return s_failures;
    }
}
