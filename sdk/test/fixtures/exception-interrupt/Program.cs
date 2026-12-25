using System;
using System.Runtime.InteropServices;
using System.Threading;
using Hardware;

enum Line { Test = 26 }

static class Program
{
    static readonly int[] values = [42];
    static int index, flags;
    static bool resume;

    [UnmanagedCallersOnly]
    static void Interrupt()
    {
        if (resume)
        {
            // A finally alone must report the original interrupt fault.
            try { values[index]++; }
            finally { Volatile.Write(ref flags, 4); }
            return;
        }
        try { values[index]++; }
        catch (IndexOutOfRangeException) { flags |= 1; }
        try { throw null!; }
        catch (NullReferenceException) { flags |= 2; }
        finally { Volatile.Write(ref flags, flags | 4); }
    }

    static int Main(string[] args)
    {
        resume = args.Length != 0;
        index = values.Length;
        // SAFETY: the callback is static and has no managed arguments.
        unsafe { Interrupts.Attach(Line.Test, &Interrupt); }
        Interrupts.SetPending(Line.Test);
        for (int i = 0; i < 100000 && Volatile.Read(ref flags) == 0; i++) { }
        Interrupts.Detach(Line.Test);
        if (flags != 7) return 1;
        Console.WriteLine("PASS");
        return 0;
    }
}
