// Example: a null dereference, or an integer division by zero, inside
// Catch.Run (lib/Catch.cs) comes back to it as an exception, as a catch
// block gets one in .NET.
// Exit code = number of failed checks.
// Build: ./build.sh Faults
//
// On Linux, macOS, Android and Windows the compiled code doesn't check a
// reference for null: the processor faults on the access (and on x64 on a
// division by zero), and the handler the first Catch.Run sets makes the fault
// a throw (zerocore/Runtime/Faults.cs). Elsewhere the compiled code checks
// first, and the check throws. Either way this prints the same.
//
// Not on UEFI, where nothing faults at address 0 (memory there reads).

using System;
using System.Runtime.CompilerServices;

namespace FaultsSample;

// Bigger than the 64 KB under which a null reference's field faults by
// itself: the compiler checks the reference before touching it, or copies it
// with memmove, which faults instead.
public struct Big
{
    public fixed long Words[9000];
    public int Tail;
}

public class Box
{
    public int Value;
    public Big Big;
    public int Far;
    public virtual int Get() => Value;
}

public interface IThing
{
    int Get();
}

public static class Program
{
    static int s_failed;
    static int s_sink;
    static long s_longSink;
    static Big s_big;
    static int s_after;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "ok   " : "FAIL ") + what);
        if (!ok)
            s_failed++;
    }

    // Opaque to the compiler, so the faults happen when the program runs.
    [MethodImpl(MethodImplOptions.NoInlining)] static string? NoText() => null;
    [MethodImpl(MethodImplOptions.NoInlining)] static Box? NoBox() => null;
    [MethodImpl(MethodImplOptions.NoInlining)] static IThing? NoThing() => null;
    [MethodImpl(MethodImplOptions.NoInlining)] static int[]? NoNumbers() => null;
    [MethodImpl(MethodImplOptions.NoInlining)] static Action? NoAction() => null;
    [MethodImpl(MethodImplOptions.NoInlining)] static int Opaque(int value) => value;
    [MethodImpl(MethodImplOptions.NoInlining)] static long OpaqueLong(long value) => value;

    // A fault three calls down: nothing after it, at any level, runs.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Deep(int level)
    {
        if (level == 0)
            return NoText()!.Length;
        int result = Deep(level - 1);
        s_after++;
        return result;
    }

    // Generic code divides with the same instruction.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static T Divide<T>(T x, T y) where T : System.Numerics.INumber<T> => x / y;

    static bool DivisionThrows<T>() where T : System.Numerics.ISignedNumber<T>, System.Numerics.INumber<T>, System.Numerics.IMinMaxValue<T>
    {
        T n = T.MinValue;
        return Catch.Run(ref n, static (ref T x) => x = Divide(x, T.NegativeOne)) is OverflowException &&
            Catch.Run(ref n, static (ref T x) => x = Divide(x, T.Zero)) is DivideByZeroException;
    }

    static bool IsNull(Exception? e) => e is NullReferenceException;

    static int Main()
    {
        // docs:catch-null
        Exception? e = Catch.Run(static () => { s_sink = NoText()!.Length; });
        // e is a NullReferenceException: the fault came back as one
        // docs:end
        Check(e is NullReferenceException, "string.Length of null throws NullReferenceException");

        Check(IsNull(Catch.Run(static () => { s_sink = NoNumbers()![0]; })), "and so does an element of a null array");
        Check(IsNull(Catch.Run(static () => { NoNumbers()![3] = 1; })), "and a store into one");
        Check(IsNull(Catch.Run(static () => { s_sink = NoNumbers()!.Length; })), "and its Length");
        Check(IsNull(Catch.Run(static () => { s_sink = NoBox()!.Value; })), "and a field of a null object");
        Check(IsNull(Catch.Run(static () => { s_sink = NoBox()!.Far; })), "and a field more than 64 KB into it");
        Check(IsNull(Catch.Run(static () => { s_big = NoBox()!.Big; })), "and a 72 KB struct copied out of it");
        Check(IsNull(Catch.Run(static () => { s_sink = NoBox()!.Get(); })), "and a virtual call on it");
        Check(IsNull(Catch.Run(static () => { s_sink = NoThing()!.Get(); })), "and an interface call");
        Check(IsNull(Catch.Run(static () => { NoAction()!(); })), "and a call of a null delegate");

        s_after = 0;
        e = Catch.Run(static () => { s_sink = Deep(3); });
        Check(IsNull(e) && s_after == 0, "a fault three calls down comes back, skipping the rest of each call");

        e = Catch.Run(static () => { s_sink = Opaque(7) / Opaque(0); });
        Check(e is DivideByZeroException, "an int divided by zero throws DivideByZeroException");
        e = Catch.Run(static () => { s_sink = Opaque(7) % Opaque(0); });
        Check(e is DivideByZeroException, "and so does its remainder");
        e = Catch.Run(static () => { s_longSink = OpaqueLong(7) / OpaqueLong(0); });
        Check(e is DivideByZeroException, "and a long divided by zero");
        e = Catch.Run(static () => { s_sink = (int)((uint)Opaque(7) / (uint)Opaque(0)); });
        Check(e is DivideByZeroException, "and a uint");
        e = Catch.Run(static () => { s_sink = Opaque(int.MinValue) / Opaque(-1); });
        Check(e is OverflowException, "int.MinValue / -1 throws OverflowException");
        e = Catch.Run(static () => { s_longSink = OpaqueLong(long.MinValue) / OpaqueLong(-1); });
        Check(e is OverflowException, "and so does long.MinValue / -1");
        e = Catch.Run(static () => { s_sink = Opaque(int.MinValue) / Opaque(1); });
        Check(e == null && s_sink == int.MinValue, "int.MinValue / 1 is no fault");
        Check(DivisionThrows<int>() && DivisionThrows<long>() && DivisionThrows<nint>(), "generic division throws both too");

        // Each fault is caught in turn: none leaves the next one uncaught.
        int caught = 0;
        for (int i = 0; i < 200; i++)
        {
            if (IsNull(Catch.Run(static () => { s_sink = NoText()!.Length; })))
                caught++;
            if (Catch.Run(static () => { s_sink = Opaque(1) / Opaque(0); }) is DivideByZeroException)
                caught++;
        }
        Check(caught == 400, "400 faults in a row are each caught");
        // Their handlers are over: a failed check, which ends the program
        // inside one, throws again.
        e = Catch.Run(static () => { int[] two = new int[2]; s_sink = two[Opaque(5)]; });
        Check(e is IndexOutOfRangeException, "after them, a failed check still throws");

        // On another thread, that thread's Catch.Run catches it.
        bool there = System.Threading.Tasks.Task.RunOnThread(
            static () => IsNull(Catch.Run(static () => { s_sink = NoText()!.Length; }))).Result;
        Check(there, "a fault on another thread comes back to that thread's Catch.Run");

        Exception? inner = null;
        e = Catch.Run(() => { inner = Catch.Run(static () => { s_sink = NoBox()!.Value; }); });
        Check(IsNull(inner) && e == null, "an inner Catch.Run keeps its fault from the outer");

        return s_failed;
    }
}
