// Catch.Run inside an interrupt, on the Pico 2 and the Uno R4. Blink
// checks the other direction: a throw must not reach Main's Catch.Run.
using System;
using System.Runtime.InteropServices;
using System.Threading;
using Hardware;

namespace InterruptCatchesSample;

enum Line { Test = 26 }

public static class Program
{
    static int s_calls;
    static string? s_failure;
    static Exception? s_first;
    static int s_index;
    static int[]? s_missing = null;
    static readonly int[] s_values = [1, 2, 3];

    static readonly object[] s_strings = new string[1];
    static readonly object s_object = s_values;

    // Make the delegates before enabling interrupts. Even the first Run
    // happens inside a handler, where malloc may already be busy.
    static readonly Action Bounds = () => s_values[s_index]++;
    static readonly Action Null = () => s_missing![0]++;
    static readonly Action ThrowNull = () => throw null!;
    static readonly Action Register = () => RegisterIndex.Offset(s_index, 0, 3, 4);
    static readonly Action Overflow = () => s_values[0] = checked(int.MaxValue + s_index);
    static readonly Action Divide = () => s_values[0] /= s_index - 3;
    static readonly Action Store = () => s_strings[0] = s_object;
    static readonly Action Cast = () => s_values[0] = ((string)s_object).Length;
    static readonly Action Range = () => s_values[0] = s_missing![0..1].Length;
    static readonly Action Copy = () => new ReadOnlySpan<int>(s_values).CopyTo(default);

    // Use the same exception again on the next interrupt, including
    // when the timer takes over from the interrupt line.
    static string? CheckFailures()
    {
        Exception? bounds = Catch.Run(Bounds);
        if (bounds is not IndexOutOfRangeException) return "array bounds";
        if (s_first != null && s_first != bounds) return "exception reuse";
        s_first = bounds;
        Exception? missing = Catch.Run(Null);
        if (missing is not NullReferenceException) return "null";
        if (Catch.Run(ThrowNull) != missing) return "throw null";
        if (Catch.Run(Register) is not ArgumentOutOfRangeException
            { Message: "ArgumentOutOfRangeException" }) return "register";
        if (Catch.Run(Overflow) is not OverflowException) return "overflow";
        if (Catch.Run(Divide) is not DivideByZeroException) return "division";
        if (Catch.Run(Store) is not ArrayTypeMismatchException) return "store";
        if (Catch.Run(Cast) is not InvalidCastException) return "cast";
        if (Catch.Run(Range) is not ArgumentNullException) return "range";
        if (Catch.Run(Copy) is not ArgumentException
            { Message: "ArgumentException" }) return "copy";
        return null;
    }

    [UnmanagedCallersOnly]
    static void OnInterrupt()
    {
        long before = GC.GetTotalAllocatedBytes();
        s_failure ??= CheckFailures();
        if (GC.GetTotalAllocatedBytes() != before)
            s_failure = "allocation in handler";
        Interlocked.Increment(ref s_calls);
    }

    public static int Main()
    {
        // Force the field initializers to run before enabling the line.
        s_index = s_values.Length;
        unsafe { Interrupts.Attach(Line.Test, &OnInterrupt); }
        Interrupts.SetPending(Line.Test);
        for (int i = 0; i < 100000 && Volatile.Read(ref s_calls) == 0; i++) { }
        Interrupts.Detach(Line.Test);
        if (Volatile.Read(ref s_calls) != 1)
            return 1;

        // The second handler must leave the interrupted mark usable.
        Exception? outer = Catch.Run(static () =>
        {
            unsafe { if (!Board.StartTicks(100, &OnInterrupt)) return; }
            while (Volatile.Read(ref s_calls) < 3)
                Board.WaitForInterrupt();
            Board.StopTicks();
            Register();
        });
        if (outer is not ArgumentOutOfRangeException ||
            outer.Message != "no such register in the set (Parameter 'n')")
            s_failure ??= "interrupted catch or message";
        Console.WriteLine(s_failure ?? "PASS");
        return s_failure == null ? 0 : 1;
    }
}
