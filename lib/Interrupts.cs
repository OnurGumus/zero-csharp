// The chip's interrupts on a Cortex-M microcontroller: a C# method the
// processor calls when a peripheral raises its line. Only for programs built
// with ./build.sh --pico2 or --r4 (arm/runtime.c has zero_irq_attach).
//
//   unsafe { Interrupts.Attach(Interrupt.IoIrqBank0, &OnPins); } // and enables it
//   ...
//   [UnmanagedCallersOnly]
//   static void OnPins() { ... }      // clear what raised it, or it comes again
//
// The lines are numbered by the chip (Rp2350.Interrupt). The processor's
// interrupt controller (NVIC) is Arm's, the same on every Cortex-M, at the
// same addresses.
//
// A handler runs between any two instructions of the rest of the program, as
// Board.StartTicks's does, with the same rules: short; no allocating, no
// printing, no arena the main program uses; share data through static fields
// with Volatile and Interlocked. Handlers don't interrupt each other (they all
// have the same priority, as the ticks): there is one shadow stack for them
// (arm/runtime.c), so there are no priorities to set. A program that sets
// them anyway, through the NVIC's registers, is stopped the first time one
// C# handler comes in the middle of another.
//
// A line enabled without a handler stops the program when it is raised.
//
// Once a program has a handler (here, or Board.StartTicks), each static
// constructor runs with interrupts held off, so that no handler finds one
// half done (zerocore/Runtime/Startup.cs). Keep static setup short, and
// never wait in it for something a handler does (a flag it sets,
// UsbSerial.IsConnected): it would wait forever. Wait in Main.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Hardware;

public static class Interrupts
{
    [DllImport("libc")] static unsafe extern int zero_irq_attach(int irq, delegate* unmanaged<void> handler);
    [DllImport("libc")] static safe extern int zero_irq_enable(int irq);
    [DllImport("libc")] static safe extern void zero_irq_disable(int irq);

    // The NVIC's registers: a bit per line, 32 lines a word.
    const nuint SetEnable = 0xE000E100;
    const nuint SetPendingRegister = 0xE000E200, ClearPendingRegister = 0xE000E280, Active = 0xE000E300;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Line<T>(T line) where T : unmanaged, Enum
    {
        // Rp2350.Interrupt and its like are ints.
        if (Unsafe.SizeOf<T>() != sizeof(int))
            throw new ArgumentException("An interrupt's enumeration must be an int.", nameof(line));
        int n;
        // SAFETY: T is an unmanaged enum of an int's size (checked above).
        // .NET marks Unsafe.As unsafe; zerocore's isn't, which is why only
        // the .NET target saw this.
        unsafe { n = Unsafe.As<T, int>(ref line); }
        if ((uint)n >= 256)
            throw new ArgumentOutOfRangeException(nameof(line), "No such interrupt.");
        return n;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static nuint Word(nuint register, int n) => register + (nuint)(n >> 5) * 4;

    /// <summary>
    /// Has the processor call <paramref name="handler"/> when <paramref name="line"/>
    /// is raised, and enables the line. The handler is a static method marked
    /// [UnmanagedCallersOnly], with no parameters; it must clear the cause in
    /// the peripheral, or the interrupt comes again as soon as it returns.
    /// A throw can reach only a Catch.Run inside the handler. Without
    /// one the program ends. Failed runtime checks use shared exceptions.
    /// </summary>
    public static unsafe void Attach<T>(T line, delegate* unmanaged<void> handler) where T : unmanaged, Enum
    {
        int n = Line(line);
        if (handler == null)
            throw new ArgumentNullException(nameof(handler));
        int result;
#if !ZERO_DOTNET
        System.Runtime.CatchFrames.PrepareInterrupts();
#endif
        // SAFETY: the caller passes a static [UnmanagedCallersOnly] method,
        // which lives as long as the program.
        unsafe { result = zero_irq_attach(n, handler); }
        if (result != 0)
            throw new ArgumentOutOfRangeException(nameof(line), "No such interrupt on this chip.");
        Enable(line);
    }

    /// <summary>Disables <paramref name="line"/> and forgets its handler.</summary>
    public static void Detach<T>(T line) where T : unmanaged, Enum
    {
        Disable(line);
        // SAFETY: null puts back the handler that stops the program.
        unsafe { zero_irq_attach(Line(line), null); }
    }

    /// <summary>Lets <paramref name="line"/> interrupt the processor.</summary>
    public static void Enable<T>(T line) where T : unmanaged, Enum
    {
        // In C: the first enable moves the vector table to RAM, so that a
        // line without a handler stops the program, saying so.
        if (zero_irq_enable(Line(line)) != 0)
            throw new ArgumentOutOfRangeException(nameof(line), "No such interrupt on this chip.");
    }

    /// <summary>
    /// Stops <paramref name="line"/> interrupting the processor; a raise
    /// meanwhile stays pending, and is handled once enabled again. When this
    /// returns, the handler won't be called (but may still be running, if
    /// called from another handler).
    /// </summary>
    public static void Disable<T>(T line) where T : unmanaged, Enum
    {
        // In C: Arm says the write takes effect only after a dsb and an isb,
        // which C# has no way to ask for.
        zero_irq_disable(Line(line));
    }

    /// <summary>Whether <paramref name="line"/> is enabled.</summary>
    public static bool IsEnabled<T>(T line) where T : unmanaged, Enum
    {
        int n = Line(line);
        return (Board.Read(Word(SetEnable, n)) & (1u << (n & 31))) != 0;
    }

    /// <summary>Raises <paramref name="line"/> as its peripheral would: the
    /// handler runs at once if the line is enabled, or when it is.</summary>
    public static void SetPending<T>(T line) where T : unmanaged, Enum
    {
        int n = Line(line);
        Board.Write(Word(SetPendingRegister, n), 1u << (n & 31));
    }

    /// <summary>Forgets a raise of <paramref name="line"/> not yet handled.</summary>
    public static void ClearPending<T>(T line) where T : unmanaged, Enum
    {
        int n = Line(line);
        Board.Write(Word(ClearPendingRegister, n), 1u << (n & 31));
    }

    /// <summary>Whether <paramref name="line"/> has been raised and not yet handled.</summary>
    public static bool IsPending<T>(T line) where T : unmanaged, Enum
    {
        int n = Line(line);
        return (Board.Read(Word(SetPendingRegister, n)) & (1u << (n & 31))) != 0;
    }

    /// <summary>Whether <paramref name="line"/>'s handler is running now.</summary>
    public static bool IsActive<T>(T line) where T : unmanaged, Enum
    {
        int n = Line(line);
        return (Board.Read(Word(Active, n)) & (1u << (n & 31))) != 0;
    }
}
