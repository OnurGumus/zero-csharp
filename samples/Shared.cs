// Test: sharing data with interrupt handlers (lib/RingBuffer.cs,
// lib/CriticalSection.cs) on the microcontrollers: ./build.sh --pico2
// Shared, ./run.sh --pico2 Shared (also --r4). test.sh runs it with QEMU
// taking one instruction at a time, so that the ticks' handler comes in
// between any two instructions of the main program. Exit code = number of
// failed checks.
//
//   Shared reenter   entering a critical section inside itself must stop
//                    the program
//   Shared control   also reads the pair without the lock, which must see
//                    it half changed when QEMU takes one instruction at a
//                    time (ARM_QEMU_OPTIONS="-accel tcg,one-insn-per-tb=on")
//   Shared overflow  runs off the shadow stack inside the critical section,
//                    with interrupts held off: it must still stop the
//                    program, saying so (arm/runtime.c)

using System;
using System.Runtime.InteropServices;
using System.Threading;
using Hardware;

namespace SharedSample;

enum Line
{
    Test = 26,
}

public static class Program
{
    static readonly RingBuffer<int> s_ring = new(16);
    // docs:lock
    static readonly CriticalSection s_lock = new();
    // docs:end

    // As in Guards' shadow-overflow: sixteen references passed on and used
    // after each call, so they live on the shadow stack.
    struct SixteenRefs
    {
        public string A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P;
    }

    static string s_word = "deep";

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int Deeper(int depth, SixteenRefs refs)
    {
        SixteenRefs next = refs;
        next.A = refs.P;
        next.P = refs.A;
        int below = Deeper(depth + 1, next);
        return below + refs.A.Length + refs.H.Length + refs.P.Length;
    }
    static int s_next, s_ticks, s_torn, s_tornUnlocked, s_handled;
    static int s_left, s_right;    // always equal, outside the lock
    static int s_failures;

    static void Check(string what, bool ok)
    {
        if (!ok)
        {
            Console.Write("  FAIL: ");
            Console.WriteLine(what);
            s_failures++;
        }
    }

    // The writer: the next number, if there is room.
    [UnmanagedCallersOnly]
    static void Produce()
    {
        if (s_ring.TryWrite(s_next))
            s_next++;
    }

    // docs:pair-handler
    // A reader of the pair, inside the lock: never sees one changed without
    // the other.
    [UnmanagedCallersOnly]
    static void ReadPair()
    {
        s_ticks++;
        using (s_lock.EnterScope())
        {
            if (s_left != s_right)
                s_torn++;
        }
    }
    // docs:end

    // The control: the same, without the lock.
    [UnmanagedCallersOnly]
    static void ReadPairUnlocked()
    {
        s_ticks++;
        if (Volatile.Read(ref s_left) != Volatile.Read(ref s_right))
            s_tornUnlocked++;
    }

    [UnmanagedCallersOnly]
    static void OnTest() => Interlocked.Increment(ref s_handled);

    static int Reenter()
    {
        using (s_lock.EnterScope())
        using (s_lock.EnterScope())
            Console.WriteLine("not stopped");
        return 0;
    }

    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "reenter")
            return Reenter();
        if (args.Length > 0 && args[0] == "overflow")
        {
            SixteenRefs refs = default;
            refs.A = refs.H = refs.P = s_word;
            using (s_lock.EnterScope())
                return Deeper(0, refs);
        }

        // Spans in and out, on one side.
        var buffer = new RingBuffer<byte>(8);
        Check("TryWrite(span): as many as fit", buffer.TryWrite([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]) == 8 && buffer.Count == 8);
        Span<byte> five = stackalloc byte[5];
        Check("TryRead(span): oldest first", buffer.TryRead(five) == 5 && five[0] == 1 && five[4] == 5 && buffer.Count == 3);
        Check("wraps around", buffer.TryWrite([11, 12, 13]) == 3 && buffer.TryRead(out byte b) && b == 6);

        // A handler writing, the program reading: every number, in order.
        unsafe { Board.StartTicks(2000, &Produce); } // SAFETY: a static [UnmanagedCallersOnly] method.
        int expected = 0, wrong = 0;
        while (expected < 300)
        {
            if (s_ring.TryRead(out int n))
            {
                if (n != expected)
                    wrong++;
                expected++;
            }
        }
        Board.StopTicks();
        Check("300 numbers from the handler, each once, in order", wrong == 0);

        // A handler reading a pair inside the lock while the program changes
        // it inside the lock.
        unsafe { Board.StartTicks(2000, &ReadPair); } // SAFETY: as above.
        // 200 ticks: enough for some to come while the lock is free between
        // two scopes, and many to wait for one to end.
        for (int i = 0; i < 3000 || Volatile.Read(ref s_ticks) < 200; i++)
        {
            // docs:pair-program
            using (s_lock.EnterScope())
            {
                s_left = i;
                s_right = i;
            }
            // docs:end
        }
        Board.StopTicks();
        Check("the handler never saw the pair half changed", s_torn == 0 && s_ticks >= 200);

        // Without the lock it does, when interrupts can come between any
        // two instructions (test.sh's run with "control", one instruction
        // at a time): the control that shows the test above could fail.
        if (args.Length > 0 && args[0] == "control")
        {
            s_ticks = 0;
            unsafe { Board.StartTicks(2000, &ReadPairUnlocked); } // SAFETY: as above.
            // Until a tick has landed between the two writes (an instruction
            // or two of the loop's dozen: with only 20 ticks, 1 run in 25
            // saw none), or 2000 ticks have come.
            for (int i = 0; Volatile.Read(ref s_tornUnlocked) == 0 && Volatile.Read(ref s_ticks) < 2000; i++)
            {
                Volatile.Write(ref s_left, i);
                Volatile.Write(ref s_right, i);
            }
            Board.StopTicks();
            Console.WriteLine(s_tornUnlocked > 0 ? "without the lock: seen half changed" : "without the lock: never seen half changed");
        }

        // Inside, an interrupt waits until the scope ends.
        unsafe { Interrupts.Attach(Line.Test, &OnTest); } // SAFETY: as above.
        using (s_lock.EnterScope())
        {
            Interrupts.SetPending(Line.Test);
            for (int i = 0; i < 1000; i++) { }
            Check("inside: the raised interrupt waits", Volatile.Read(ref s_handled) == 0 && s_lock.IsHeldByCurrentCore);
        }
        Check("after: it was handled", Volatile.Read(ref s_handled) == 1 && !s_lock.IsHeldByCurrentCore);
        Interrupts.Detach(Line.Test);

        Console.WriteLine(s_failures == 0 ? "PASS" : "FAILED");
        return s_failures;
    }
}
