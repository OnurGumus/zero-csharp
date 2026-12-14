// Test: saving power on the RP2350 (lib/Power.cs), on a real Pico 2
// (./build.sh --pico2 Power, then ./run.sh --pico2 --board Power). QEMU has
// no RP2350, so the QEMU build of this program isn't run. Exit code = number
// of failed checks.
//
// Wiring: a push button from GP15 (pin 20) to ground (pin 18), pressed when
// the program asks. Power.Sleep is checked by the time it took, by the
// processor's cycle counter (it counts while the core sleeps too, at the
// speed of the clock: 12 MHz shows the PLL was off), and by the clock being
// 150 MHz again afterwards; SysTick's ticks, running meanwhile, must neither
// wake it nor be lost for good. Power.SleepUntilPin goes dormant until the
// button is pressed; Stopwatch stands still meanwhile.
//
// Not the console's RX pin (GP1) for waking: with the Debug Probe on its own
// USB supply, the line glitched the moment the Pico went dormant and woke it
// at once (seen on a real board).

using System;
using System.Device.Gpio;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Rp2350;

namespace PowerSample;

public static class Program
{
    const int Button = 15;
    static int s_failures;
    static int s_ticks;

    [UnmanagedCallersOnly]
    static void OnTick() => Interlocked.Increment(ref s_ticks);

    static void Check(string what, bool ok)
    {
        Console.Write(ok ? "ok   " : "FAIL ");
        Console.WriteLine(what);
        if (!ok)
            s_failures++;
    }

    static void Wait(int microseconds)
    {
        long end = Stopwatch.GetTimestamp() + microseconds * 1000L;
        while (Stopwatch.GetTimestamp() < end) { }
    }

    // The processor's cycle counter (DWT CYCCNT).
    static uint Cycles() => Board.Read(0xE0001004);

    static bool At150Megahertz()
    {
        uint before = Cycles();
        Wait(100_000);
        uint megahertz = (Cycles() - before + 50_000) / 100_000;
        Console.Write("clock: ");
        Console.Write(megahertz);
        Console.WriteLine(" MHz");
        return megahertz >= 149 && megahertz <= 151;
    }

    public static int Main()
    {
        Board.Write(0xE000EDFC, Board.Read(0xE000EDFC) | (1u << 24)); // DEMCR.TRCENA
        Board.Write(0xE0001000, Board.Read(0xE0001000) | 1u);         // DWT_CTRL.CYCCNTENA
        // Installed over the Debug Probe, core 1 may still be held halted at
        // first, and TIMER0 pauses while a core is (DBGPAUSE): the timer stood
        // still under the cycle counter and the clock read 240 MHz. Fiber.Sleep
        // runs on that timer, so it is over only once the timer runs.
        Fiber.Sleep(500);
        Check("the processor runs at 150 MHz before sleeping", At150Megahertz());

        // Ticks running: they mustn't wake the sleep (it would spin instead
        // of sleeping), and must come back after it.
        unsafe { Board.StartTicks(1000, &OnTick); } // SAFETY: a static [UnmanagedCallersOnly] method.
        Fiber.Sleep(10);
        long start = Stopwatch.GetTimestamp();
        uint cycles = Cycles();
        int ticks = Volatile.Read(ref s_ticks);
        Power.Sleep(TimeSpan.FromMilliseconds(1500));
        ticks = Volatile.Read(ref s_ticks) - ticks;
        cycles = Cycles() - cycles;
        long milliseconds = (Stopwatch.GetTimestamp() - start) / 1_000_000;
        int before = Volatile.Read(ref s_ticks);
        Fiber.Sleep(20);
        int after = Volatile.Read(ref s_ticks) - before;
        Board.StopTicks();
        Console.Write("Sleep(1500 ms) took ");
        Console.Write(milliseconds);
        Console.Write(" ms and ");
        Console.Write(cycles);
        Console.WriteLine(" processor cycles");
        Check("Power.Sleep slept for the time asked", milliseconds >= 1500 && milliseconds <= 1510);
        // 1.5 s at 12 MHz is 18 million; at 150 MHz it would be 225 million.
        Check("it ran from the 12 MHz crystal meanwhile", cycles >= 17_000_000u && cycles <= 20_000_000u);
        Check("the processor runs at 150 MHz again", At150Megahertz());
        Console.Write("ticks during the sleep: ");
        Console.Write(ticks);
        Console.Write(", in 20 ms after it: ");
        Console.WriteLine(after);
        Check("ticks waited for the sleep, and ran again after it", ticks <= 1 && after >= 15);
        Power.Sleep(TimeSpan.Zero);
        Check("Power.Sleep(0) returns", true);
        Exception? refused = Catch.Run(static () => Power.Sleep(TimeSpan.FromMilliseconds(-1)));
        Check("a negative time is refused", refused is ArgumentOutOfRangeException);

        // The button's pin still isolated, as after a reset: no press could
        // reach the wake logic.
        refused = Catch.Run(static () => Power.SleepUntilPin(Button, PinEventTypes.Falling));
        Check("a pin not set up can't wake it", refused is InvalidOperationException);
        refused = Catch.Run(static () => Power.SleepUntilPin(Button, PinEventTypes.None));
        Check("it needs an edge to wake on", refused is ArgumentException);

        Pin button = Pin.Open(Button, PinMode.InputPullUp);
        Wait(1000);
        Check("the button reads High until pressed", button.Read() == PinValue.High);
        Console.WriteLine("dormant: press the button to wake the board");
        start = Stopwatch.GetTimestamp();
        PinEventTypes woke = Power.SleepUntilPin(Button, PinEventTypes.Falling);
        milliseconds = (Stopwatch.GetTimestamp() - start) / 1_000_000;
        Console.Write("woken after ");
        Console.Write(milliseconds);
        Console.WriteLine(" ms");
        Check("the press woke it", woke == PinEventTypes.Falling);
        Check("Stopwatch stood still while it was dormant", milliseconds < 50);
        Check("the processor runs at 150 MHz after waking", At150Megahertz());

        Console.WriteLine(s_failures == 0 ? "PASS" : "FAILED");
        return s_failures;
    }
}
