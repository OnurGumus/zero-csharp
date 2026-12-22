// Catch.Run inside an interrupt, on the Pico 2 and the Uno R4. Blink
// checks the other direction: a throw must not reach Main's Catch.Run.
using System;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text;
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
    static string s_text = "ab";
    // The first use of Encoding.ASCII allocates: not in a handler.
    static readonly Encoding s_ascii = Encoding.ASCII;
    static readonly int[] s_values = [1, 2, 3];

    static readonly object[] s_strings = new string[1];
    static readonly object s_object = s_values;

    // Make the delegates before enabling interrupts. Even the first Run
    // happens inside a handler, where malloc may already be busy.
    static readonly Action Bounds = () => s_values[s_index]++;
    // Simulate core 0 changing its allocator during a core 1 callback.
    // Main initialized the key. With no allocator installed, the context
    // is just a marker and is never dereferenced. Neither Lazy nor the
    // public catch may put the old setting back after the failed check.
    static readonly Lazy<int> s_lazy = new(() =>
    {
        unsafe { ObjectAllocator.Set(null, (void*)1); }
        return s_values[s_index];
    });
    static readonly Action ReadLazy = () => _ = s_lazy.Value;
    static readonly Action Null = () => s_missing![0]++;
    static readonly Action ThrowNull = () => throw null!;
    static readonly Action Register = () => RegisterIndex.Offset(s_index, 0, 3, 4);
    static readonly Action Overflow = () => s_values[0] = checked(int.MaxValue + s_index);
    static readonly Action Convert = () => s_values[0] = checked((int)(s_index * 1e9));
    static readonly Action NotANumber = () => s_values[0] = checked((int)(s_index * double.NaN));
    static readonly Action Divide = () => s_values[0] /= s_index - 3;
    static readonly Action Store = () => s_strings[0] = s_object;
    static readonly Action Cast = () => s_values[0] = ((string)s_object).Length;
    static readonly Action Range = () => s_values[0] = s_missing![0..1].Length;
    static readonly Action Copy = () => new ReadOnlySpan<int>(s_values).CopyTo(default);

    static readonly Action Parse = () => s_values[0] = char.Parse(s_text);
    static readonly Action ParseNull = () => s_values[0] = char.Parse(null!);
    static readonly Action TooSmall = () =>
        s_values[0] = s_ascii.GetBytes(s_text, default(Span<byte>));

    // Use the same exception again on the next interrupt, including
    // when the timer takes over from the interrupt line.
    static string? CheckFailures()
    {
        Exception? bounds = Catch.Run(Bounds);
        if (bounds is not IndexOutOfRangeException) return "array bounds";
        if (s_first != null && s_first != bounds) return "exception reuse";
        s_first = bounds;
        if (Catch.Run(ReadLazy) != bounds) return "internal mark with public catch";
        Exception? missing = Catch.Run(Null);
        if (missing is not NullReferenceException) return "null";
        if (Catch.Run(ThrowNull) != missing) return "throw null";
        if (Catch.Run(Register) is not ArgumentOutOfRangeException
            { Message: "ArgumentOutOfRangeException" }) return "register";
        if (Catch.Run(Overflow) is not OverflowException) return "overflow";
        if (Catch.Run(Convert) is not OverflowException) return "checked double";
        if (Catch.Run(NotANumber) is not OverflowException) return "checked NaN";
        if (Catch.Run(Divide) is not DivideByZeroException) return "division";
        if (Catch.Run(Store) is not ArrayTypeMismatchException) return "store";
        if (Catch.Run(Cast) is not InvalidCastException) return "cast";
        if (Catch.Run(Range) is not ArgumentNullException) return "range";
        if (Catch.Run(Copy) is not ArgumentException
            { Message: "ArgumentException" }) return "copy";
        if (Catch.Run(Parse) is not FormatException) return "char.Parse";
        if (Catch.Run(ParseNull) is not ArgumentNullException) return "null text";
        if (Catch.Run(TooSmall) is not ArgumentException
            { Message: "ArgumentException" }) return "encoding";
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

    [UnmanagedCallersOnly]
    static void WithoutPublicCatch() => ReadLazy();

    public static int Main(string[] args)
    {
        // Force the field initializers to run before enabling the line.
        s_index = s_values.Length;
        // Different from the setting captured when the Lazy was made.
        unsafe { ObjectAllocator.Set(null, (void*)2); }
        if (args.Length != 0 && args[0] == "lazy")
        {
            // Only Lazy's internal mark is on the handler's chain.
            Catch.Run(static () =>
            {
                unsafe { Interrupts.Attach(Line.Test, &WithoutPublicCatch); }
                Interrupts.SetPending(Line.Test);
            });
            return 1;
        }
        unsafe { Interrupts.Attach(Line.Test, &OnInterrupt); }
        Interrupts.SetPending(Line.Test);
        for (int i = 0; i < 100000 && Volatile.Read(ref s_calls) == 0; i++) { }
        Interrupts.Detach(Line.Test);
        if (Volatile.Read(ref s_calls) != 1)
            return 1;

        unsafe
        {
            ObjectAllocator.Get(out _, out void* context);
            if (context != (void*)1) s_failure ??= "restored another core's allocator";
            ObjectAllocator.Set(null, null);
        }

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
