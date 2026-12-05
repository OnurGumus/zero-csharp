// Saving power on the RP2350: sleeping with the chip's clocks stopped, until
// a time or until a pin changes. Only for programs built with ./build.sh
// --pico2, run on the chip (in QEMU, Sleep just waits and SleepUntilPin
// throws).
//
//   Power.Sleep(TimeSpan.FromSeconds(10));        // only the timer runs
//   Pin button = Pin.Open(15, PinMode.InputPullUp);
//   Power.SleepUntilPin(15, PinEventTypes.Falling); // everything stops
//
// Fiber.Sleep already stops the core while it waits (wfi), but the clocks
// keep running, and on the Pico 2 they draw most of the power: the PLL that
// makes 150 MHz, and every peripheral's clock.
//
//   Sleep          the system clock drops to the 12 MHz crystal and the PLLs
//                  stop; while the core sleeps, every clock but the timer's
//                  stops too. Only the time wakes it: pin handlers and
//                  ticks wait until it's over.
//   SleepUntilPin  "dormant": the crystal stops too, and with it every
//                  clock; a change on the pin starts it again. The least
//                  power the chip can draw and still keep its memory. The
//                  clocks the program reads stand still meanwhile: Stopwatch,
//                  DateTime and Environment.TickCount go on after waking as
//                  if no time had passed (as Stopwatch on Linux does across a
//                  suspend), and so do timers and Fiber.Sleep.
//
// Both come back with the clocks as they were. Not while core 1 runs (the
// clocks would change under it). Other things to know:
//
//   - Output still being sent on a UART is sent first.
//   - A byte arriving on a UART while asleep is lost.
//   - A pin's edge is all it takes to wake from dormant, a glitch's too: a
//     line from a board on another supply (the Debug Probe's UART on GP1)
//     glitched as the Pico's current dropped and woke it at once.
//   - The console over USB (UsbSerial) loses the host: USB stops too.
//   - The Debug Probe loses the chip while it is dormant; it finds it again
//     once it wakes.
//
// Checked on a real Pico 2 (samples/Power.cs): Sleep wakes on time and runs
// from the 12 MHz crystal meanwhile, dormant waits for the pin, and the
// clocks come back at 150 MHz. The current drawn has not been measured yet,
// nor whether the peripherals' clocks really stop during Sleep: put a USB
// power meter between the supply and the board before counting on it for a
// battery.
//
// The registers and the order are the pico-extras's pico_sleep library's
// (sleep_goto_sleep_for, sleep_goto_dormant_until_pin); the code is in
// arm/rp2350.c.

using System;
using System.Device.Gpio;
using System.Runtime.InteropServices;

namespace Rp2350;

/// <summary>Sleeping with the RP2350's clocks stopped, to draw less power.</summary>
public static class Power
{
    [DllImport("libc")] static safe extern int zero_power_sleep(ulong microseconds);
    [DllImport("libc")] static safe extern int zero_power_dormant(int pin, int edges);

    /// <summary>
    /// Sleeps for <paramref name="duration"/> with every clock but the
    /// timer's stopped. Only the time wakes it: interrupts that come
    /// meanwhile are handled once it's over.
    /// </summary>
    public static void Sleep(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration), "A time to sleep can't be negative.");
        ulong microseconds = (ulong)(duration.Ticks / 10);
        if (zero_power_sleep(microseconds) != 0)
            throw new InvalidOperationException("Power.Sleep is only for core 0, before core 1 has been started.");
    }

    /// <summary>
    /// Stops every clock, the crystal's too, until pin
    /// <paramref name="pinNumber"/> changes as <paramref name="eventTypes"/>
    /// says; returns the change that woke it. The pin must be readable: a
    /// Pin.Open input, or a peripheral's input. The program's clocks don't
    /// count the time asleep: Stopwatch goes on from where it stopped.
    /// </summary>
    public static PinEventTypes SleepUntilPin(int pinNumber, PinEventTypes eventTypes)
    {
        if ((uint)pinNumber >= 48)
            throw new ArgumentOutOfRangeException(nameof(pinNumber), "The RP2350's pins are GPIO 0 to 47.");
        if ((eventTypes & (PinEventTypes.Rising | PinEventTypes.Falling)) == PinEventTypes.None
            || (eventTypes & ~(PinEventTypes.Rising | PinEventTypes.Falling)) != PinEventTypes.None)
            throw new ArgumentException("Wake on Rising, Falling, or both.", nameof(eventTypes));
        int result = zero_power_dormant(pinNumber, (int)eventTypes);
        if (result == -2)
            throw new PlatformNotSupportedException("Only on the RP2350 itself: QEMU's board has no pins to wake on.");
        if (result == -3)
            throw new InvalidOperationException("The pin's input is off: open it first (Pin.Open), or no change could wake the chip.");
        if (result < 0)
            throw new InvalidOperationException("Power.SleepUntilPin is only for core 0, before core 1 has been started.");
        return (PinEventTypes)result;
    }
}
