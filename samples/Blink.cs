// Example: a microcontroller's "hello world": the board's LED blinking, from
// a C# method the timer interrupt calls (lib/Board.cs). For the Pico 2 and the
// Uno R4 only: ./build.sh --pico2 Blink, then ./run.sh --pico2 Blink, or
// ./run.sh --pico2 --board Blink on a real Pico 2.
//
// It also checks itself, as the tests do: that the handler ran as often as
// asked, that the LED followed, and that a hardware register reads back.
// "Blink throw" throws from the handler while Main is inside a Catch.Run,
// which must stop the program (test.sh checks that it does). "Blink fail"
// and "Blink misaligned" fail an index or alignment check there, which must
// stop it without making the exception (malloc may be the code it interrupted).

using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace BlinkSample;

public static class Program
{
    // Changed by the interrupt handler, read by Main.
    static int s_ticks;
    static int s_toggles;

    // docs:handler
    // 20 times a second; every fifth tick turns the LED over: two blinks
    // a second.
    [UnmanagedCallersOnly]
    static void OnTick()
    {
        s_ticks++;
        if (s_ticks % 5 == 0)
        {
            Board.Led(!Board.LedIsOn);
            s_toggles++;
        }
    }
    // docs:end

    // For the second test, a handler that keeps references of its own on
    // its stack, through a few calls, as one that does real work would.
    [UnmanagedCallersOnly]
    static void OnBusyTick()
    {
        s_ticks++;
        s_spilled += Spill(s_others[0], s_others[1], 40);
    }

    static int s_spilled;
    static readonly string[] s_others = { "one", "two" };

    static int Spill(string x, string y, int depth) =>
        depth == 0 ? x.Length : Spill(y, x, depth - 1) + y.Length;

    // For the third test: a flag the handler sets, and a byte beside it.
    static int s_flag;
    static byte s_small;

    [UnmanagedCallersOnly]
    static void OnFlagTick()
    {
        s_flag = 1;
        s_small = 1;
    }

    // For the fourth: a counter the handler and Main both add to.
    static int s_shared;
    static int s_handlerAdds;

    [UnmanagedCallersOnly]
    static void OnAddingTick()
    {
        Interlocked.Increment(ref s_shared);
        s_handlerAdds++;
    }

    static int s_failures;
    static readonly string[] s_words = { "alpha", "beta", "gamma" };

    struct Three
    {
        public string A, B, C;
    }

    // Passes three references down, rotated one more place at each level,
    // and checks after each call that its own are still the ones it got.
    // They are in a struct passed by ref, so they live on the stack managed
    // code keeps references on, and are read back from there.
    static bool Rotate(ref Three mine, int depth)
    {
        Three next = new Three { A = mine.B, B = mine.C, C = mine.A };
        bool ok = depth == 0 || Rotate(ref next, depth - 1);
        int r = 12 - depth; // how far this level's are rotated
        return ok && Rotated(in mine, r) && Rotated(in next, r + 1);
    }

    static bool Rotated(in Three three, int r) =>
        (object)three.A == s_words[r % 3] && (object)three.B == s_words[(r + 1) % 3]
        && (object)three.C == s_words[(r + 2) % 3];

    static void Check(string what, bool ok)
    {
        if (!ok)
        {
            Console.Write("  FAIL: ");
            Console.WriteLine(what);
            s_failures++;
        }
    }

    [UnmanagedCallersOnly]
    static void OnThrowingTick() => throw new InvalidOperationException("thrown in an interrupt handler");

    // Read by the failing handler: a static, so the build can't see the
    // index is out of range.
    static readonly int[] s_three = [1, 2, 3];
    static int s_index = 3;

    [UnmanagedCallersOnly]
    static void OnFailingTick() => s_shared += s_three[s_index];

    [UnmanagedCallersOnly]
    static void OnMisalignedTick()
    {
        unsafe
        {
            // SAFETY: all four bytes are inside the local. Interlocked must
            // reject the address before attempting the unaligned access.
            long storage = 0;
            Interlocked.Increment(ref *(int*)((byte*)&storage + 1));
        }
    }

    // A throw in an interrupt handler ends the program, also when the code
    // it interrupted is inside a Catch.Run: jumping from the handler into
    // that code would leave the processor in the interrupt for good.
    // "Blink atomic": two counters that the handler and Main both add to,
    // one with Interlocked, one with a read, an addition and a write. The
    // second loses additions whenever the handler comes between its read
    // and its write, and so shows that the test could catch the first
    // losing any. QEMU normally lets interrupts in only between blocks of
    // instructions, never there: test.sh runs this one instruction at a
    // time (ARM_QEMU_OPTIONS), where they come in anywhere, as on a chip.
    static int s_plain;

    [UnmanagedCallersOnly]
    static void OnBothTick()
    {
        Interlocked.Increment(ref s_shared);
        Volatile.Write(ref s_plain, Volatile.Read(ref s_plain) + 1);
        s_handlerAdds++;
    }

    static int AtomicUnderInterrupts()
    {
        unsafe { Board.StartTicks(1000, &OnBothTick); }
        int mainAdds = 0;
        while (Volatile.Read(ref s_handlerAdds) < 300)
        {
            Interlocked.Add(ref s_shared, 3);
            Volatile.Write(ref s_plain, Volatile.Read(ref s_plain) + 3);
            mainAdds += 3;
        }
        Board.StopTicks();
        int expected = mainAdds + s_handlerAdds;
        Console.WriteLine(s_shared == expected ? "Interlocked: no addition lost" : "Interlocked: additions LOST");
        Console.WriteLine(s_plain == expected ? "read, add, write: no addition lost" : "read, add, write: additions lost");
        return s_shared == expected ? 0 : 1;
    }

    // "Blink order": Main writes four words of data, then a flag with
    // Volatile.Write; the handler reads the flag with Volatile.Read, then the
    // data. Release and acquire mean data written before the flag is there
    // whenever the flag is: the handler never finds older data than the flag
    // says. Run one instruction at a time (test.sh), so the handler comes in
    // between any two of Main's stores. It can only fail if the compiler
    // moves the data stores after the flag's; on one core the processor
    // doesn't reorder what its own interrupts see. The build's IR shows the
    // orderings themselves (test.sh checks for them).
    const nuint SysTickReloadRegister = 0xE000E014;
    static readonly int[] s_data = new int[4];
    static int s_ready;
    static int s_seen, s_stale;

    [UnmanagedCallersOnly]
    static void OnConsumerTick()
    {
        int ready = Volatile.Read(ref s_ready);
        if (ready == 0)
            return;
        int[] data = s_data;
        if (data[0] < ready || data[1] < ready || data[2] < ready || data[3] < ready)
            s_stale++;
        s_seen++;
    }

    static int ProducerConsumer()
    {
        int[] data = s_data;
        unsafe { Board.StartTicks(1000, &OnConsumerTick); }
        for (int n = 1; Volatile.Read(ref s_seen) < 300; n++)
        {
            data[0] = n;
            data[1] = n;
            data[2] = n;
            data[3] = n;
            Volatile.Write(ref s_ready, n);
        }
        // What a driver does before the register write that starts DMA on a
        // buffer: a full barrier (a fence in the IR, dmb on the chip).
        data[0] = 0;
        Interlocked.MemoryBarrier();
        Board.Write(SysTickReloadRegister, (uint)data[0] + 1);
        Board.StopTicks();
        Console.WriteLine(s_stale == 0
            ? "300 handler runs, data never older than the flag"
            : "a handler run found data OLDER than the flag");
        return s_stale == 0 ? 0 : 1;
    }

    static int ThrowInHandler(string mode)
    {
        Exception? caught = Catch.Run(ref mode, static (ref string test) =>
        {
            unsafe
            {
                if (test == "misaligned")
                    Board.StartTicks(20, &OnMisalignedTick);
                else if (test == "fail")
                    Board.StartTicks(20, &OnFailingTick);
                else
                    Board.StartTicks(20, &OnThrowingTick);
            }
            while (true)
                Board.WaitForInterrupt();
        });
        Console.WriteLine(caught == null ? "returned" : "caught, which must not happen");
        return 0;
    }

    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] is "throw" or "fail" or "misaligned")
            return ThrowInHandler(args[0]);
        if (args.Length > 0 && args[0] == "atomic")
            return AtomicUnderInterrupts();
        if (args.Length > 0 && args[0] == "order")
            return ProducerConsumer();
        Console.WriteLine("Blinking for 2.5 seconds...");
        Board.Led(false);

        // docs:blink
        unsafe { Check("the timer starts", Board.StartTicks(20, &OnTick)); }
        while (s_ticks < 50)
            Board.WaitForInterrupt();
        Board.StopTicks();
        // docs:end

        Check("50 ticks", s_ticks == 50);
        Check("10 toggles", s_toggles == 10);
        Check("the LED is off after an even number", !Board.LedIsOn);
        Board.Led(true);
        Check("the LED turns on", Board.LedIsOn);
        Board.Led(false);

        // docs:registers
        // SysTick's control register, the same on every Cortex-M: stopped now,
        // so its enable bit reads 0; its reload register reads back a value.
        const nuint SysTickControl = 0xE000E010, SysTickReload = 0xE000E014;
        Check("SysTick stopped", (Board.Read(SysTickControl) & 1) == 0);
        Board.Write(SysTickReload, 12345);
        Check("a register reads back", Board.Read(SysTickReload) == 12345);
        // docs:end

        Console.WriteLine($"{s_ticks} ticks, {s_toggles} toggles");

        // The handler also interrupts C# code in the middle of its work.
        // Managed code keeps the references in its locals on a stack of its
        // own; the handler's must be another one, or these would be
        // overwritten. 1000 ticks a second, while the main program recurses.
        s_ticks = 0;
        int rounds = 0;
        bool intact = true;
        unsafe { Check("the fast timer starts", Board.StartTicks(1000, &OnBusyTick)); }
        while (s_ticks < 200)
        {
            Three first = new Three { A = s_words[0], B = s_words[1], C = s_words[2] };
            intact &= Rotate(ref first, depth: 12);
            rounds++;
        }
        Board.StopTicks();
        Check("the handler did its work", s_spilled > 0);
        Board.Led(false);
        Check("references intact under interrupts", intact);
        Check("interrupted many times", rounds > 200);
        Console.WriteLine(intact
            ? "200 ticks during C# work, references intact"
            : "200 ticks during C# work, references OVERWRITTEN");

        // Waiting for the handler with nothing but a loop: Volatile.Read
        // reads the variable again each time round. (A plain read, the
        // compiler does once, before the loop, which then never ends: this
        // test fails by running out of time.)
        unsafe { Check("the timer starts a third time", Board.StartTicks(1000, &OnFlagTick)); }
        int spins = 0;
        while (Volatile.Read(ref s_flag) == 0)
            spins++;
        while (Volatile.Read(ref s_small) == 0)
            spins++;
        Board.StopTicks();
        Check("Volatile.Read saw the handler's writes", spins > 0 && s_flag == 1);

        // Both sides adding to one counter, and what Interlocked's other
        // operations return. ("Blink atomic" is the test that an interrupt
        // can't make an addition go missing.)
        unsafe { Check("the timer starts a fourth time", Board.StartTicks(1000, &OnAddingTick)); }
        int mainAdds = 0;
        while (Volatile.Read(ref s_handlerAdds) < 20)
        {
            Interlocked.Add(ref s_shared, 3);
            mainAdds += 3;
        }
        Board.StopTicks();
        Check("no addition lost", s_shared == mainAdds + s_handlerAdds);
        Check("Exchange returns the old value", Interlocked.Exchange(ref s_shared, 7) == mainAdds + s_handlerAdds);
        Check("CompareExchange stores on a match", Interlocked.CompareExchange(ref s_shared, 9, 7) == 7 && s_shared == 9);
        Check("CompareExchange leaves a mismatch", Interlocked.CompareExchange(ref s_shared, 1, 7) == 9 && s_shared == 9);
        // Add, Increment and Decrement return the new value (the processor's
        // instruction gives the old one).
        Check("Add returns the sum", Interlocked.Add(ref s_shared, 5) == 14 && s_shared == 14);
        Check("Increment returns the new value", Interlocked.Increment(ref s_shared) == 15);
        Check("Decrement returns the new value", Interlocked.Decrement(ref s_shared) == 14);

        // 64 bits: interrupts held off around each, as no Cortex-M has a
        // 64-bit atomic instruction. Values with both halves in use.
        long big = 0x1_0000_0000L;
        Check("64-bit Add returns the sum", Interlocked.Add(ref big, 0xFFFF_FFFFL) == 0x1_FFFF_FFFFL);
        Check("64-bit Increment carries", Interlocked.Increment(ref big) == 0x2_0000_0000L);
        Check("64-bit Exchange returns the old value", Interlocked.Exchange(ref big, -1L) == 0x2_0000_0000L && big == -1L);
        Check("64-bit CompareExchange stores on a match", Interlocked.CompareExchange(ref big, 3L, -1L) == -1L && big == 3L);
        Check("64-bit CompareExchange leaves a mismatch", Interlocked.CompareExchange(ref big, 4L, -1L) == 3L && big == 3L);
        Volatile.Write(ref big, 0x7FFF_FFFF_0000_0001L);
        Check("64-bit Volatile reads back", Volatile.Read(ref big) == 0x7FFF_FFFF_0000_0001L);
        Console.WriteLine(s_failures == 0 ? "PASS" : "FAILED");
        return s_failures;
    }
}
