using System;
using System.Runtime.InteropServices;
using System.Threading;
using Hardware;

enum Line { Test = 26 }

static class Program
{
    static readonly int[] values = [42];
    static int index, flags;

    [UnmanagedCallersOnly]
    static void Interrupt()
    {
        try { values[index]++; }
        catch (IndexOutOfRangeException) { flags |= 1; }
        try { throw null!; }
        catch (NullReferenceException) { flags |= 2; }
        finally { Volatile.Write(ref flags, flags | 4); }
    }

    static int Main()
    {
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
